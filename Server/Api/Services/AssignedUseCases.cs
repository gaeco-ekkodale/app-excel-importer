// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Services;

using Confluent.Kafka;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.Graph.Contracts;
using Microsoft.Extensions.Options;

/// <summary>
/// The use cases the app is assigned to in the PlatformConfig Server. The event router rejects what
/// the app sends for any other use case.
/// </summary>
public interface IAssignedUseCases
{
    /// <summary>The ids of the use cases the app is assigned to; empty if none is.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="KafkaException">The broker did not answer.</exception>
    Task<IReadOnlySet<Guid>> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IAssignedUseCases"/> from the broker's metadata, asked with the app's own login.
/// </summary>
/// <remarks>
/// An assignment is a Kafka ACL: Read for the app's client on the state topic of the use case
/// (<see cref="GraphTopics.Current"/>). The broker leaves out of the metadata every topic the client
/// has no right on, so the state topics in it are the assigned use cases. A broker without login
/// shows every topic.
/// <para/>
/// Asked only when a request needs it and kept for <see cref="CacheDuration"/>, so an idle service
/// asks nothing. Each query has its own admin client, disposed right after: a client kept open would
/// renew its token and keep its connection in the background.
/// </remarks>
public sealed class AssignedUseCases : IAssignedUseCases, IDisposable
{
    /// <summary>How long an answer of the broker is used before it is asked again.</summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(10);

    private readonly AdminClientConfig _config;
    private readonly KafkaConnectionLog _connection;
    private readonly ILogger<AssignedUseCases> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Answer? _answer;

    /// <summary>Initializes a new instance of the <see cref="AssignedUseCases"/> class.</summary>
    /// <param name="kafkaOptions">Broker address and login, the ones the producer uses.</param>
    /// <param name="logger">The logger instance.</param>
    public AssignedUseCases(IOptions<KafkaOptions> kafkaOptions, ILogger<AssignedUseCases> logger)
    {
        var options = kafkaOptions.Value;
        _config = new AdminClientConfig { BootstrapServers = options.Address };
        options.ApplyLogin(_config);
        _logger = logger;
        _connection = new KafkaConnectionLog(logger, $"{options.ClientId} assigned use cases");
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> GetAsync(CancellationToken cancellationToken = default)
    {
        if (Fresh(_answer) is { } cached)
            return cached;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Another request may have asked meanwhile.
            if (Fresh(_answer) is { } answered)
                return answered;

            var useCases = await Task.Run(Query, cancellationToken);
            _answer = new Answer(useCases, Environment.TickCount64);
            return useCases;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The use cases of the state topics among <paramref name="topics"/>.</summary>
    internal static IReadOnlySet<Guid> Of(IEnumerable<string> topics)
    {
        var useCases = new HashSet<Guid>();
        foreach (var topic in topics)
        {
            if (GraphTopics.TryParseCurrent(topic, out var useCaseId))
                useCases.Add(useCaseId);
        }
        return useCases;
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private static IReadOnlySet<Guid>? Fresh(Answer? answer) =>
        answer is not null && Environment.TickCount64 - answer.At < CacheDuration.TotalMilliseconds ? answer.UseCases : null;

    private IReadOnlySet<Guid> Query()
    {
        using var admin = new AdminClientBuilder(_config)
            .SetLogHandler(_connection.OnLog)
            .SetErrorHandler(_connection.OnError)
            .Build();
        var metadata = admin.GetMetadata(MetadataTimeout);
        _connection.Reachable();

        var useCases = Of(metadata.Topics
            .Where(topic => topic.Error.Code != ErrorCode.TopicAuthorizationFailed)
            .Select(topic => topic.Topic));
        _logger.LogDebug("The app is assigned to {Count} use case(s).", useCases.Count);
        return useCases;
    }

    private sealed record Answer(IReadOnlySet<Guid> UseCases, long At);
}
