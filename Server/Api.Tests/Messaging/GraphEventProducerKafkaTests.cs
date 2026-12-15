// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.Graph.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.Kafka;

namespace Gaeco.ExcelImporter.Api.Tests.Messaging;

/// <summary>One Kafka broker for the tests that need a real one; they are skipped without Docker.</summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    public KafkaContainer? Kafka { get; private set; }

    /// <summary>Why the tests are skipped, or null.</summary>
    public string? SkipReason { get; private set; }

    public string Address => Kafka!.GetBootstrapAddress();

    public async ValueTask InitializeAsync()
    {
        try
        {
            Kafka = new KafkaBuilder("apache/kafka:3.7.2")
                .WithEnvironment("KAFKA_HEAP_OPTS", "-Xmx512m -Xms256m")
                .WithCreateParameterModifier(parameters => (parameters.HostConfig ??= new()).Memory = 1024L * 1024 * 1024)
                .Build();
            await Kafka.StartAsync();
        }
        catch (DockerUnavailableException exception)
        {
            SkipReason = $"Docker is not available: {exception.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Kafka is not null)
            await Kafka.DisposeAsync();
    }
}

/// <summary>
/// The producer against a real broker, with the settings it runs with: a batch is one transaction
/// that a <c>read_committed</c> reader sees whole, <c>BatchCompleted</c> last, or not at all.
/// </summary>
public sealed class GraphEventProducerKafkaTests(KafkaFixture kafka) : IClassFixture<KafkaFixture>
{
    private static readonly Guid UseCaseId = new("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    private const string Source = "11111111-1111-1111-1111-111111111111";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABatch_IsReadWhole_WithBatchCompletedLast()
    {
        Assert.SkipWhen(kafka.SkipReason is not null, kafka.SkipReason ?? string.Empty);
        var (producer, topic, clientId) = await InboxAsync();
        using var _ = producer;

        await producer.SendBatchAsync(Events("b-1", 3), Completed("b-1"), cancellationToken: Ct);

        var read = ReadAll(topic, IsolationLevel.ReadCommitted);
        Assert.Equal(
            [GraphEventTypes.NodeUpserted, GraphEventTypes.NodeUpserted, GraphEventTypes.NodeUpserted, GraphEventTypes.BatchCompleted],
            read.Select(message => Header(message, GraphHeaders.Type)));
        Assert.All(read, message =>
        {
            Assert.Equal(Source, message.Message.Key);
            Assert.Equal(clientId, Header(message, GraphHeaders.Source));
            Assert.Equal("b-1", GraphJson.DeserializeInbox(Header(message, GraphHeaders.Type), message.Message.Value)!.BatchId);
        });
        Assert.Equal(BatchMode.Snapshot, Assert.IsType<BatchCompleted>(
            GraphJson.DeserializeInbox(GraphEventTypes.BatchCompleted, read[^1].Message.Value)).Mode);
    }

    [Fact]
    public async Task AnAbortedBatch_IsInvisibleToAReadCommittedReader_AndTheRetryIsAnotherBatch()
    {
        Assert.SkipWhen(kafka.SkipReason is not null, kafka.SkipReason ?? string.Empty);
        var (producer, topic, _) = await InboxAsync();
        using var __ = producer;

        // The first attempt breaks off after two events went out; the second is a new batch.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            producer.SendBatchAsync(BreakingOff("b-1", 2), Completed("b-1"), cancellationToken: Ct));
        await producer.SendBatchAsync(Events("b-2", 2), Completed("b-2"), cancellationToken: Ct);

        var committed = ReadAll(topic, IsolationLevel.ReadCommitted);
        Assert.Equal(3, committed.Count);
        Assert.All(committed, message =>
            Assert.Equal("b-2", GraphJson.DeserializeInbox(Header(message, GraphHeaders.Type), message.Message.Value)!.BatchId));

        // The aborted events were written, and only a reader of uncommitted data sees them.
        var uncommitted = ReadAll(topic, IsolationLevel.ReadUncommitted);
        Assert.Equal(5, uncommitted.Count);
    }

    [Fact]
    public async Task TheStart_InitializesTheProducer_WhichAbortsWhatACrashedImporterLeftOpen()
    {
        Assert.SkipWhen(kafka.SkipReason is not null, kafka.SkipReason ?? string.Empty);
        var (producer, topic, clientId) = await InboxAsync();
        using var _ = producer;

        // A crashed importer left its transaction open; read_committed readers stop in front of it, also
        // for what another producer committed after it. The broker would abort it after two minutes.
        using var crashed = new ProducerBuilder<string, byte[]>(new ProducerConfig
        {
            BootstrapServers = kafka.Address,
            TransactionalId = $"{clientId}.{GraphEventProducer.TransactionalIdPurpose}",
            TransactionTimeoutMs = 120_000,
        }).Build();
        crashed.InitTransactions(TimeSpan.FromSeconds(30));
        crashed.BeginTransaction();
        await crashed.ProduceAsync(topic, new Message<string, byte[]> { Key = "left-open", Value = [] }, Ct);
        using (var other = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = kafka.Address }).Build())
            await other.ProduceAsync(topic, new Message<string, byte[]> { Key = "committed", Value = [] }, Ct);
        Assert.Null(FirstCommitted(topic, TimeSpan.FromSeconds(3)));

        // No batch is sent: only the initialization at the start ends the open transaction.
        var start = new GraphEventProducerStart(producer, NullLogger<GraphEventProducerStart>.Instance);
        await start.StartAsync(Ct);
        try
        {
            Assert.Equal("committed", FirstCommitted(topic, TimeSpan.FromSeconds(20))?.Message.Key);
        }
        finally
        {
            await start.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>A new inbox, as the PlatformConfig Server creates it, and a producer for a client of its own.</summary>
    private async Task<(GraphEventProducer Producer, string Topic, string ClientId)> InboxAsync()
    {
        var clientId = $"app-t{Guid.NewGuid():N}"[..20];
        var topic = GraphTopics.Inbox(clientId);
        using (var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.Address }).Build())
        {
            await admin.CreateTopicsAsync([new TopicSpecification
            {
                Name = topic,
                NumPartitions = GraphTopics.Partitions,
                ReplicationFactor = 1,
                Configs = GraphTopics.InboxConfigs.ToDictionary(),
            }]);
        }

        // The settings the service runs with, without the login.
        var config = GraphEventProducer.ConfigFor(new KafkaOptions { Address = kafka.Address });
        config.TransactionalId = $"{clientId}.{GraphEventProducer.TransactionalIdPurpose}";
        return (new GraphEventProducer(config, clientId, NullLogger<GraphEventProducer>.Instance), topic, clientId);
    }

    /// <summary>Everything a reader with <paramref name="isolation"/> gets from the topic, up to its end.</summary>
    private List<ConsumeResult<string, byte[]>> ReadAll(string topic, IsolationLevel isolation)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = kafka.Address,
            GroupId = $"test-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnablePartitionEof = true,
            IsolationLevel = isolation,
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));

        var read = new List<ConsumeResult<string, byte[]>>();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            var result = consumer.Consume(TimeSpan.FromSeconds(1));
            if (result is null)
                continue;
            if (result.IsPartitionEOF)
                break;
            read.Add(result);
        }

        return read;
    }

    /// <summary>The first message a <c>read_committed</c> reader gets within <paramref name="wait"/>, or null.</summary>
    private ConsumeResult<string, byte[]>? FirstCommitted(string topic, TimeSpan wait)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = kafka.Address,
            GroupId = $"test-{Guid.NewGuid():N}",
            IsolationLevel = IsolationLevel.ReadCommitted,
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));

        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (consumer.Consume(TimeSpan.FromMilliseconds(200)) is { } result)
                return result;
        }

        return null;
    }

    private static async IAsyncEnumerable<InboxEvent> Events(string batchId, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Yield();
            yield return Upserted(batchId, i);
        }
    }

    /// <summary>The events, then a failure once the broker has had time to store them.</summary>
    private static async IAsyncEnumerable<InboxEvent> BreakingOff(string batchId, int count)
    {
        await foreach (var inboxEvent in Events(batchId, count))
            yield return inboxEvent;
        await Task.Delay(TimeSpan.FromSeconds(1));
        throw new InvalidOperationException("The database is gone.");
    }

    private static NodeUpserted Upserted(string batchId, int i) => new()
    {
        UseCaseId = UseCaseId, Source = Source, BatchId = batchId,
        NodeId = $"0f3c5a41-0000-0000-0000-{i:D12}", Classification = "Building",
        Values = new Dictionary<string, string?> { ["Name"] = $"Haus {i}" },
    };

    private static BatchCompleted Completed(string batchId) => new()
    {
        UseCaseId = UseCaseId, Source = Source, BatchId = batchId, Mode = BatchMode.Snapshot,
    };

    private static string Header(ConsumeResult<string, byte[]> result, string name) =>
        Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(name));
}
