// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using System.Text;
using Confluent.Kafka;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.Graph.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Messaging;

/// <summary>
/// What the producer puts on the wire and how it brackets a batch, over a substitute for the
/// Confluent producer. <see cref="GraphEventProducerKafkaTests"/> runs it against a real broker.
/// </summary>
public class GraphEventProducerTests
{
    private const string ClientId = "app-excel-importer";
    private const string Inbox = "ekkodale.gaeco.graph.inbox.app-excel-importer";
    private static readonly Guid UseCaseId = new("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    private const string NodeId = "0f3c5a41-0000-0000-0000-000000000001";
    private const string OtherNodeId = "0f3c5a41-0000-0000-0000-000000000002";
    private const string BatchId = "7d0e3b1a-0000-0000-0000-000000000001";
    private const string Source = "11111111-1111-1111-1111-111111111111";

    private readonly IProducer<string, byte[]> _kafka = Substitute.For<IProducer<string, byte[]>>();
    private readonly List<Message<string, byte[]>> _produced = [];
    private int _built;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public GraphEventProducerTests()
    {
        _kafka.ProduceAsync(Arg.Any<string>(), Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var message = call.ArgAt<Message<string, byte[]>>(1);
                _produced.Add(message);
                return Task.FromResult(new DeliveryResult<string, byte[]>
                {
                    Message = message,
                    Status = PersistenceStatus.Persisted,
                });
            });
    }

    [Fact]
    public async Task SendBatchAsync_IsOneTransaction_WithBatchCompletedLast()
    {
        // Act
        var sent = await Producer().SendBatchAsync(
            new InboxEvent[] { Node(), Relation() }.ToAsyncEnumerable(), Completed(), cancellationToken: Ct);

        // Assert
        Assert.Equal(2, sent);
        Received.InOrder(() =>
        {
            _kafka.InitTransactions(Arg.Any<TimeSpan>());
            _kafka.BeginTransaction();
            _kafka.ProduceAsync(Inbox, Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>());
            _kafka.ProduceAsync(Inbox, Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>());
            _kafka.ProduceAsync(Inbox, Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>());
            _kafka.CommitTransaction(Arg.Any<TimeSpan>());
        });
        _kafka.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        Assert.Equal(
            [GraphEventTypes.NodeUpserted, GraphEventTypes.RelationUpserted, GraphEventTypes.BatchCompleted],
            _produced.Select(message => Header(message, GraphHeaders.Type)));
    }

    [Fact]
    public async Task SendBatchAsync_WritesTheCloudEventsHeaders_KeyedBySource_WithTheContractsBody()
    {
        // Arrange
        InboxEvent[] events = [Node(), Relation(), Completed()];

        // Act
        await Producer().SendBatchAsync(events[..2].ToAsyncEnumerable(), (BatchCompleted)events[2], cancellationToken: Ct);

        // Assert
        Assert.All(_produced, message =>
        {
            Assert.Equal(
                [GraphHeaders.SpecVersion, GraphHeaders.Type, GraphHeaders.Id, GraphHeaders.Source, GraphHeaders.Time, GraphHeaders.ContentType],
                message.Headers.Select(header => header.Key));
            Assert.Equal("1.0", Header(message, GraphHeaders.SpecVersion));
            Assert.Equal(ClientId, Header(message, GraphHeaders.Source));
            Assert.Equal("application/json", Header(message, GraphHeaders.ContentType));
            Assert.True(Guid.TryParseExact(Header(message, GraphHeaders.Id), "D", out _));
            Assert.True(DateTimeOffset.TryParseExact(
                Header(message, GraphHeaders.Time), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _));
            // The inbox key is the sub-source: the spreadsheet.
            Assert.Equal(Source, message.Key);
        });
        Assert.Equal(3, _produced.Select(message => Header(message, GraphHeaders.Id)).Distinct().Count());

        for (var i = 0; i < events.Length; i++)
        {
            var body = Encoding.UTF8.GetString(_produced[i].Value);
            Assert.Equal(GraphJson.Serialize(events[i]), body);
            Assert.DoesNotContain("EventId", body, StringComparison.Ordinal);
            // What the router reads back.
            Assert.Equal(body, GraphJson.Serialize(GraphJson.DeserializeInbox(Header(_produced[i], GraphHeaders.Type), _produced[i].Value)!));
        }
    }

    [Fact]
    public async Task SendBatchAsync_WritesPascalCase_LeavesNullsOut_AndKeepsANullValue()
    {
        // A null in Values means "explicitly empty" and has to survive serialization.
        await Producer().SendBatchAsync(
            new InboxEvent[] { Node() with { Values = new Dictionary<string, string?> { ["a"] = null } } }.ToAsyncEnumerable(),
            Completed(),
            cancellationToken: Ct);

        Assert.Equal(
            $$$"""{"UseCaseId":"{{{UseCaseId}}}","Source":"{{{Source}}}","BatchId":"{{{BatchId}}}","NodeId":"{{{NodeId}}}","Classification":"Building","Values":{"a":null}}""",
            Encoding.UTF8.GetString(_produced[0].Value));
    }

    [Fact]
    public async Task SendBatchAsync_KeepsTheOrder_AcrossMoreThanTheWindow()
    {
        // Arrange - more than two windows' worth, handed over lazily.
        var count = 2 * GraphEventProducer.MaxInFlight + 1;

        // Act
        var sent = await Producer().SendBatchAsync(Upserts(count), Completed(), cancellationToken: Ct);

        // Assert
        Assert.Equal(count, sent);
        Assert.Equal(
            Enumerable.Range(0, count).Select(i => (string?)$"{i}").Append(null),
            _produced.Select(message => NodeOf(message)?.NodeId));
    }

    [Fact]
    public async Task SendBatchAsync_WithAFullQueue_SendsTheEventOnceTheEventsBeforeItAreDelivered()
    {
        // Arrange - the third event finds the local queue full once.
        var calls = 0;
        _kafka.ProduceAsync(Arg.Any<string>(), Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (++calls == 3)
                {
                    return Task.FromException<DeliveryResult<string, byte[]>>(new ProduceException<string, byte[]>(
                        new Error(ErrorCode.Local_QueueFull), new DeliveryResult<string, byte[]>()));
                }

                var message = call.ArgAt<Message<string, byte[]>>(1);
                _produced.Add(message);
                return Task.FromResult(new DeliveryResult<string, byte[]> { Message = message });
            });

        // Act
        var sent = await Producer().SendBatchAsync(Upserts(5), Completed(), cancellationToken: Ct);

        // Assert - every event once, in order.
        Assert.Equal(5, sent);
        Assert.Equal(["0", "1", "2", "3", "4", null], _produced.Select(message => NodeOf(message)?.NodeId));
    }

    [Fact]
    public async Task SendBatchAsync_AcknowledgesEveryEventOnTheSend()
    {
        var progress = new GraphEventSendProgressTracker();
        using var send = progress.Begin(Guid.NewGuid(), 25_001);

        await Producer(progress).SendBatchAsync(Upserts(25_000), Completed(), send, Ct);

        Assert.Equal(25_001, send.Acknowledged);
        Assert.Equal(0, progress.Current.Pending);
    }

    [Fact]
    public async Task SendBatchAsync_WhenADeliveryFails_AbortsTheTransaction_AndAcknowledgesOnlyTheEventsBeforeIt()
    {
        // Arrange - the third event is rejected.
        var calls = 0;
        _kafka.ProduceAsync(Arg.Any<string>(), Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (++calls == 3)
                {
                    return Task.FromException<DeliveryResult<string, byte[]>>(new ProduceException<string, byte[]>(
                        new Error(ErrorCode.MsgSizeTooLarge), new DeliveryResult<string, byte[]>()));
                }

                return Task.FromResult(new DeliveryResult<string, byte[]> { Message = call.ArgAt<Message<string, byte[]>>(1) });
            });

        var progress = new GraphEventSendProgressTracker();
        using var send = progress.Begin(Guid.NewGuid(), 6);

        // Act
        await Assert.ThrowsAsync<ProduceException<string, byte[]>>(() =>
            Producer(progress).SendBatchAsync(Upserts(5), Completed(), send, Ct));

        // Assert
        Assert.Equal(2, send.Acknowledged);
        _kafka.Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task SendBatchAsync_WithAnEventLargerThanTheRouterTakes_AbortsBeforeSendingIt()
    {
        // Arrange - one value alone is over the limit of the event router.
        var large = new NodeUpserted
        {
            UseCaseId = UseCaseId, Source = Source, BatchId = BatchId, NodeId = OtherNodeId, Classification = "Building",
            Values = new Dictionary<string, string?> { ["https://ibpdi.datacat.org/class/Building/Name"] = new string('x', GraphJson.MaxMessageBytes) },
        };

        // Act
        await Assert.ThrowsAsync<EventTooLargeException>(() =>
            Producer().SendBatchAsync(new InboxEvent[] { Node(), large }.ToAsyncEnumerable(), Completed(), cancellationToken: Ct));

        // Assert
        Assert.Single(_produced);
        _kafka.Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task SendBatchAsync_WhenTheEventsCannotBeMade_AbortsWithoutBatchCompleted()
    {
        // Act - the events are read while they are sent, e.g. from the database.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Producer().SendBatchAsync(Failing(), Completed(), cancellationToken: Ct));

        // Assert
        Assert.DoesNotContain(_produced, message => Header(message, GraphHeaders.Type) == GraphEventTypes.BatchCompleted);
        _kafka.Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task SendBatchAsync_WhenCancelled_AbortsTheTransaction()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Producer().SendBatchAsync(CancelAfterOne(cancellation), Completed(), cancellationToken: cancellation.Token));

        _kafka.Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task SendBatchAsync_InitializesTheProducerOnce_AndReplacesItAfterAFatalError()
    {
        var producer = Producer();
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(1, _built);

        // Fenced by another producer with the same transactional.id: this producer is done for good,
        // and whether the commit went through is unknown.
        var fenced = true;
        _kafka.When(kafka => kafka.CommitTransaction(Arg.Any<TimeSpan>()))
            .Do(_ =>
            {
                if (fenced)
                    throw new KafkaException(new Error(ErrorCode.InvalidProducerEpoch, "Fenced.", isFatal: true));
            });
        var unknown = await Assert.ThrowsAsync<BatchOutcomeUnknownException>(() => producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct));
        Assert.True(Assert.IsType<KafkaException>(unknown.InnerException).Error.IsFatal);
        Assert.Equal(1, unknown.Sent);
        fenced = false;

        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(2, _built);
        _kafka.Received(2).InitTransactions(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
    }

    // ---- The commit ----

    [Fact]
    public async Task SendBatchAsync_WhenTheCommitFailsForNow_CommitsAgain_WithoutAborting()
    {
        // The first commit times out; the commit may be under way, so it is requested again.
        FailCommits(1, () => new KafkaRetriableException(new Error(ErrorCode.RequestTimedOut, "Timed out.")));
        var producer = Producer();

        var sent = await producer.SendBatchAsync(Upserts(2), Completed(), cancellationToken: Ct);

        Assert.Equal(2, sent);
        _kafka.Received(2).CommitTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.Received(1).BeginTransaction();

        // The same producer goes on.
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(1, _built);
    }

    [Fact]
    public async Task SendBatchAsync_WhenTheCommitKeepsFailingForNow_LeavesTheOutcomeUnknown_AndReplacesTheProducer()
    {
        FailCommits(GraphEventProducer.MaxCommitAttempts, () => new KafkaRetriableException(new Error(ErrorCode.RequestTimedOut, "Timed out.")));
        var producer = Producer();

        var unknown = await Assert.ThrowsAsync<BatchOutcomeUnknownException>(() =>
            producer.SendBatchAsync(Upserts(3), Completed(), cancellationToken: Ct));

        Assert.IsType<KafkaRetriableException>(unknown.InnerException);
        Assert.Equal(3, unknown.Sent);
        _kafka.Received(GraphEventProducer.MaxCommitAttempts).CommitTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());

        // A new producer completes or aborts what the old one left open.
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(2, _built);
    }

    [Fact]
    public async Task SendBatchAsync_WhenTheCommitRequiresAnAbort_Aborts_AndFailsForCertain()
    {
        FailCommits(1, () => new KafkaTxnRequiresAbortException(new Error(ErrorCode.InvalidTxnState, "Abort it.")));
        var producer = Producer();

        await Assert.ThrowsAsync<KafkaTxnRequiresAbortException>(() =>
            producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct));

        _kafka.Received(1).CommitTransaction(Arg.Any<TimeSpan>());
        _kafka.Received(1).AbortTransaction(Arg.Any<TimeSpan>());

        // Aborted: the producer is fine, and the batch can be sent again.
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(1, _built);
    }

    [Fact]
    public async Task SendBatchAsync_WhenTheCommitRequiresAnAbort_AndTheAbortFails_LeavesTheOutcomeUnknown()
    {
        FailCommits(1, () => new KafkaTxnRequiresAbortException(new Error(ErrorCode.InvalidTxnState, "Abort it.")));
        _kafka.When(kafka => kafka.AbortTransaction(Arg.Any<TimeSpan>()))
            .Do(_ => throw new KafkaException(new Error(ErrorCode.Local_TimedOut, "Timed out.")));
        var producer = Producer();

        var unknown = await Assert.ThrowsAsync<BatchOutcomeUnknownException>(() =>
            producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct));

        Assert.Equal(ErrorCode.Local_TimedOut, Assert.IsType<KafkaException>(unknown.InnerException).Error.Code);
        await producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct);
        Assert.Equal(2, _built);
    }

    [Fact]
    public async Task SendBatchAsync_WhenAFatalErrorComesBeforeTheCommit_FailsForCertain_AndReplacesTheProducer()
    {
        // Never asked to commit, the transaction cannot be on the inbox.
        _kafka.ProduceAsync(Arg.Any<string>(), Arg.Any<Message<string, byte[]>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DeliveryResult<string, byte[]>>(new ProduceException<string, byte[]>(
                new Error(ErrorCode.InvalidProducerEpoch, "Fenced.", isFatal: true), new DeliveryResult<string, byte[]>())));
        var producer = Producer();

        await Assert.ThrowsAsync<ProduceException<string, byte[]>>(() =>
            producer.SendBatchAsync(Upserts(1), Completed(), cancellationToken: Ct));

        _kafka.DidNotReceive().CommitTransaction(Arg.Any<TimeSpan>());
        _kafka.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        _kafka.Received(1).Dispose();
    }

    [Fact]
    public void ConfigFor_IsTransactional_WithTheFixedIdAndTheLongestTimeout_AndCreatesNoTopic()
    {
        var config = GraphEventProducer.ConfigFor(new KafkaOptions { Address = "broker:9092", ClientId = ClientId });

        Assert.Equal("app-excel-importer.import", config.TransactionalId);
        Assert.Equal(15 * 60 * 1000, config.TransactionTimeoutMs);
        Assert.False(config.AllowAutoCreateTopics);
    }

    [Fact]
    public void Topic_IsTheInboxOfTheModule()
    {
        Assert.Equal(Inbox, Producer().Topic);
    }

    [Fact]
    public void OnError_WhileSending_ShowsTheSendAsRetrying()
    {
        var progress = new GraphEventSendProgressTracker();
        using var send = progress.Begin(Guid.NewGuid(), 1);

        Producer(progress).OnError(null!, new Error(ErrorCode.Local_AllBrokersDown));

        Assert.True(progress.Current.Retrying);
    }

    private GraphEventProducer Producer(GraphEventSendProgressTracker? progress = null) =>
        new(new ProducerConfig { TransactionalId = "app-excel-importer.import" }, ClientId, NullLogger<GraphEventProducer>.Instance, progress,
            _ =>
            {
                _built++;
                return _kafka;
            })
        {
            CommitRetryDelay = TimeSpan.Zero,
        };

    /// <summary>The next <paramref name="count"/> commits throw what <paramref name="error"/> makes; the ones after succeed.</summary>
    private void FailCommits(int count, Func<Exception> error)
    {
        var failed = 0;
        _kafka.When(kafka => kafka.CommitTransaction(Arg.Any<TimeSpan>()))
            .Do(_ =>
            {
                if (failed++ < count)
                    throw error();
            });
    }

    private static NodeUpserted Node() => new()
    {
        UseCaseId = UseCaseId, Source = Source, BatchId = BatchId, NodeId = NodeId, Classification = "Building",
        Values = new Dictionary<string, string?> { ["https://ibpdi.datacat.org/class/Building/Name"] = "Haus Ä" },
    };

    private static RelationUpserted Relation() => new()
    {
        UseCaseId = UseCaseId, Source = Source, BatchId = BatchId,
        Subject = NodeId, Predicate = "https://ibpdi.datacat.org/class/hasAddress", Object = OtherNodeId,
    };

    private static BatchCompleted Completed() => new()
    {
        UseCaseId = UseCaseId, Source = Source, BatchId = BatchId, Mode = BatchMode.Snapshot,
    };

    private static IAsyncEnumerable<InboxEvent> Upserts(int count) =>
        Enumerable.Range(0, count)
            .Select(i => (InboxEvent)new NodeUpserted { UseCaseId = UseCaseId, Source = Source, BatchId = BatchId, NodeId = $"{i}", Classification = "Building" })
            .ToAsyncEnumerable();

    private static async IAsyncEnumerable<InboxEvent> Failing()
    {
        yield return Node();
        await Task.Yield();
        throw new InvalidOperationException("The database is gone.");
    }

    private static async IAsyncEnumerable<InboxEvent> CancelAfterOne(CancellationTokenSource cancellation)
    {
        yield return Node();
        await cancellation.CancelAsync();
        yield return Relation();
    }

    private static string Header(Message<string, byte[]> message, string name) =>
        Encoding.UTF8.GetString(message.Headers.GetLastBytes(name));

    private static NodeUpserted? NodeOf(Message<string, byte[]> message) =>
        GraphJson.DeserializeInbox(Header(message, GraphHeaders.Type), message.Value) as NodeUpserted;
}
