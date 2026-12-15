// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Messaging;

using Gaeco.ExcelImporter.Api.Options;
using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Microsoft.Extensions.Options;
using System.Text;

/// <summary>
/// Sends batches to the importer's inbox, <see cref="GraphTopics.Inbox"/> of its module.
/// </summary>
public interface IGraphEventProducer
{
    /// <summary>
    /// Creates the producer and initializes its transactions, unless that is done already. This aborts
    /// a transaction a crashed importer left open, which <c>read_committed</c> readers of the inbox
    /// cannot read past.
    /// </summary>
    /// <exception cref="KafkaException">The broker did not answer.</exception>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends one batch as one Kafka transaction: <paramref name="events"/> in the order given, then
    /// <paramref name="completed"/>, then commits. On a failure or cancellation before the commit the
    /// transaction is aborted, and readers with <c>read_committed</c> see nothing of it. A commit that
    /// fails for now is requested again.
    /// </summary>
    /// <param name="events">
    /// The events of the batch, each with the batch's <c>BatchId</c>, <c>UseCaseId</c> and
    /// <c>Source</c>. Enumerated once, while they are sent, so they need not all exist at once.
    /// </param>
    /// <param name="completed">The <see cref="BatchCompleted"/> that ends the batch.</param>
    /// <param name="send">Counts the events the broker acknowledged, for the progress shown to users.</param>
    /// <param name="cancellationToken">Aborts the batch while its events go out.</param>
    /// <returns>The number of events sent, without <paramref name="completed"/>.</returns>
    /// <exception cref="BatchOutcomeUnknownException">
    /// The commit was requested, and neither it nor the abort was confirmed: the batch may be on the inbox.
    /// </exception>
    Task<int> SendBatchAsync(
        IAsyncEnumerable<InboxEvent> events,
        BatchCompleted completed,
        GraphEventSend? send = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IGraphEventProducer"/> over a transactional Confluent producer with the fixed
/// <c>transactional.id</c> <c>app-excel-importer.import</c> (<see cref="TransactionalIdPurpose"/>).
/// </summary>
/// <remarks>
/// One batch at a time: a transactional producer has at most one transaction open, and the router
/// cannot read past an open one in the inbox anyway. <see cref="GraphEventProducerStart"/>
/// initializes the producer when the service starts; if that fails, the first batch does. A producer
/// that failed for good (fenced, or a transaction it could not abort) is replaced for the next batch;
/// initializing the new one completes or aborts what the old one left open.
/// <para/>
/// Before the commit is requested a batch cannot reach the inbox, so any failure up to then is
/// certain. After it, a retriable error requests the commit again, as it may be under way; an error
/// that requires an abort aborts. A fatal error, a commit that still fails after
/// <see cref="MaxCommitAttempts"/> or an abort that fails leave the outcome unknown:
/// <see cref="BatchOutcomeUnknownException"/>.
/// </remarks>
public sealed class GraphEventProducer : IGraphEventProducer, IDisposable
{
    /// <summary>The purpose part of the <c>transactional.id</c>.</summary>
    public const string TransactionalIdPurpose = "import";

    /// <summary>
    /// How long a batch may stay open before the broker aborts it: Kafka's default
    /// <c>transaction.max.timeout.ms</c>, the longest the broker allows.
    /// </summary>
    public static readonly TimeSpan TransactionTimeout = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How many messages are in flight at once: enqueued and not yet acknowledged. Each holds its
    /// serialized body twice, here and in librdkafka's queue, so this bounds the memory of sending.
    /// Enough to keep the broker busy; more sends no faster.
    /// </summary>
    internal const int MaxInFlight = 5_000;

    /// <summary>
    /// The most librdkafka's local queue holds, in KiB. Its default of 1 GiB would let the queue
    /// grow that far in native memory; <see cref="MaxInFlight"/> messages take a few MiB, and a
    /// single message may take up to <see cref="KafkaOptions.MessageMaxBytes"/>.
    /// </summary>
    private const int QueueBufferingMaxKbytes = 64 * 1024;

    /// <summary>The most messages librdkafka's local queue holds, its default being 100,000.</summary>
    private const int QueueBufferingMaxMessages = 2 * MaxInFlight;

    /// <summary>How often the commit of a batch is requested while it fails with a retriable error.</summary>
    internal const int MaxCommitAttempts = 5;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long one commit may take. Every event is acknowledged before it, so only the end of the
    /// transaction is left.
    /// </summary>
    private static readonly TimeSpan CommitTimeout = RequestTimeout;

    private readonly ProducerConfig _config;
    private readonly Func<ProducerConfig, IProducer<string, byte[]>> _build;
    private readonly string _clientId;
    private readonly GraphEventSendProgressTracker? _progress;
    private readonly ILogger<GraphEventProducer> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IProducer<string, byte[]>? _producer;

    /// <summary>The connection state of the producers, kept while they are created anew.</summary>
    private readonly KafkaConnectionLog _connection;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphEventProducer"/> class.
    /// </summary>
    /// <param name="kafkaOptions">Broker settings, the same ones the consumers are built from.</param>
    /// <param name="progress">Told when the broker cannot be reached.</param>
    /// <param name="logger">The logger instance.</param>
    public GraphEventProducer(
        IOptions<KafkaOptions> kafkaOptions,
        GraphEventSendProgressTracker progress,
        ILogger<GraphEventProducer> logger)
        : this(ConfigFor(kafkaOptions.Value), kafkaOptions.Value.ClientId ?? string.Empty, logger, progress)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphEventProducer"/> class with the given
    /// settings, e.g. for a test broker without login.
    /// </summary>
    /// <param name="config">The producer settings, with the <c>transactional.id</c>.</param>
    /// <param name="clientId">The Keycloak client id: <c>ce_source</c>, the module of the inbox and the message key.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="progress">Told when the broker cannot be reached.</param>
    /// <param name="build">Builds the Confluent producer; a real one if omitted.</param>
    internal GraphEventProducer(
        ProducerConfig config,
        string clientId,
        ILogger<GraphEventProducer> logger,
        GraphEventSendProgressTracker? progress = null,
        Func<ProducerConfig, IProducer<string, byte[]>>? build = null)
    {
        _config = config;
        _clientId = clientId;
        _logger = logger;
        _progress = progress;
        _connection = new KafkaConnectionLog(logger, config.TransactionalId ?? $"{clientId} graph event producer");
        _build = build ?? (settings => new ProducerBuilder<string, byte[]>(settings)
            .SetLogHandler(_connection.OnLog)
            .SetErrorHandler(OnError)
            .Build());
        Topic = GraphTopics.Inbox(clientId);
    }

    /// <summary>The importer's inbox. The PlatformConfig Server creates it; the producer never does.</summary>
    public string Topic { get; }

    /// <summary>The pause before a commit that failed with a retriable error is requested again.</summary>
    internal TimeSpan CommitRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The producer settings, with the login of <paramref name="options"/>.</summary>
    internal static ProducerConfig ConfigFor(KafkaOptions options)
    {
        var config = new ProducerConfig
        {
            BootstrapServers = options.Address,
            TransactionalId = options.TransactionalId(TransactionalIdPurpose),
            TransactionTimeoutMs = (int)TransactionTimeout.TotalMilliseconds,
            AllowAutoCreateTopics = false,
            CompressionType = CompressionType.Zstd,
            MessageMaxBytes = KafkaOptions.MessageMaxBytes,
            QueueBufferingMaxKbytes = QueueBufferingMaxKbytes,
            QueueBufferingMaxMessages = QueueBufferingMaxMessages,
        };
        options.ApplyLogin(config);
        return config;
    }

    /// <summary>
    /// An error librdkafka reports outside a delivery, e.g. a lost broker connection. It keeps
    /// retrying by itself; a delivery fails only once <c>message.timeout.ms</c> has passed. Logged as
    /// the state of the connection, not per error.
    /// </summary>
    internal void OnError(IClient client, Error error)
    {
        _connection.OnError(client, error);
        _progress?.Retrying();
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(Producer, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> SendBatchAsync(
        IAsyncEnumerable<InboxEvent> events,
        BatchCompleted completed,
        GraphEventSend? send = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(completed);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var producer = await Task.Run(Producer, cancellationToken);
            try
            {
                producer.BeginTransaction();
            }
            catch (KafkaException)
            {
                Drop(producer);
                throw;
            }

            int sent;
            try
            {
                sent = await ProduceAllAsync(producer, events, send, cancellationToken);

                // Not cancelled from here on: every event is out, and the batch is whole.
                await producer.ProduceAsync(Topic, BuildMessage(completed), CancellationToken.None);
                _connection.Reachable();
                send?.Acknowledge();
            }
            catch (Exception exception)
            {
                await AbortAsync(producer, exception);
                throw;
            }

            await CommitAsync(producer, completed, sent);

            _logger.LogInformation("Sent batch {BatchId} of source {Source} for use case {UseCaseId}: {Count} event(s) to {Topic}.",
                completed.BatchId, completed.Source, completed.UseCaseId, sent, Topic);
            return sent;
        }
        catch (BatchOutcomeUnknownException exception)
        {
            _logger.LogError(exception, "Batch {BatchId} of source {Source} may or may not be on {Topic}.",
                completed.BatchId, completed.Source, Topic);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Batch {BatchId} of source {Source} was not sent to {Topic}.",
                completed.BatchId, completed.Source, Topic);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The producer, with its transactions initialized.</summary>
    private IProducer<string, byte[]> Producer()
    {
        if (_producer is { } producer)
            return producer;

        producer = _build(_config);
        try
        {
            producer.InitTransactions(RequestTimeout);
            _connection.Reachable();
        }
        catch
        {
            producer.Dispose();
            throw;
        }

        _logger.LogInformation("Graph event producer {TransactionalId} is ready for {Topic}.", _config.TransactionalId, Topic);
        return _producer = producer;
    }

    /// <summary>
    /// Commits the open transaction. A retriable error requests the commit again, as it may be under
    /// way; an error that requires an abort aborts.
    /// </summary>
    /// <param name="producer">The producer with the open transaction.</param>
    /// <param name="completed">The end of the batch, for the log.</param>
    /// <param name="sent">The events of the batch, for <see cref="BatchOutcomeUnknownException.Sent"/>.</param>
    /// <exception cref="BatchOutcomeUnknownException">Neither the commit nor the abort was confirmed.</exception>
    private async Task CommitAsync(IProducer<string, byte[]> producer, BatchCompleted completed, int sent)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Task.Run(() => producer.CommitTransaction(CommitTimeout), CancellationToken.None);
                _connection.Reachable();
                return;
            }
            catch (KafkaRetriableException exception) when (attempt < MaxCommitAttempts)
            {
                _logger.LogWarning(exception, "Committing batch {BatchId} failed for now (attempt {Attempt} of {MaxAttempts}); requesting it again.",
                    completed.BatchId, attempt, MaxCommitAttempts);
                await Task.Delay(CommitRetryDelay, CancellationToken.None);
            }
            catch (KafkaException exception) when (RequiresAbort(exception))
            {
                if (await TryAbortAsync(producer) is not { } abortFailure)
                    throw;

                Drop(producer);
                throw new BatchOutcomeUnknownException(
                    $"Committing failed ({exception.Message}), and so did aborting ({abortFailure.Message}).", sent, abortFailure);
            }
            catch (Exception exception)
            {
                Drop(producer);
                throw new BatchOutcomeUnknownException($"Committing was not confirmed: {exception.Message}", sent, exception);
            }
        }
    }

    /// <summary>
    /// Whether a commit failed in a way the abort recovers from: it says so, or it is neither
    /// retriable nor fatal.
    /// </summary>
    private static bool RequiresAbort(KafkaException exception) =>
        exception is KafkaTxnRequiresAbortException
        || (exception is not KafkaRetriableException && !exception.Error.IsFatal);

    /// <summary>
    /// Aborts the open transaction before its commit was requested; a producer that cannot is
    /// replaced for the next batch.
    /// </summary>
    private async Task AbortAsync(IProducer<string, byte[]> producer, Exception cause)
    {
        if (cause is not KafkaException { Error.IsFatal: true } && await TryAbortAsync(producer) is null)
            return;

        Drop(producer);
    }

    /// <summary>Aborts the open transaction.</summary>
    /// <returns>Why the abort failed; none once it succeeded.</returns>
    private async Task<KafkaException?> TryAbortAsync(IProducer<string, byte[]> producer)
    {
        try
        {
            await Task.Run(() => producer.AbortTransaction(RequestTimeout), CancellationToken.None);
            return null;
        }
        catch (KafkaException exception)
        {
            _logger.LogWarning(exception, "Aborting the batch failed; the next batch starts a new producer.");
            return exception;
        }
    }

    /// <summary>Disposes a failed producer; the next batch creates and initializes a new one.</summary>
    private void Drop(IProducer<string, byte[]> producer)
    {
        _producer = null;
        producer.Dispose();
    }

    /// <summary>
    /// Produces <paramref name="events"/> in order and waits until the broker acknowledged them all.
    /// </summary>
    /// <returns>How many there were.</returns>
    private async Task<int> ProduceAllAsync(
        IProducer<string, byte[]> producer, IAsyncEnumerable<InboxEvent> events, GraphEventSend? send, CancellationToken cancellationToken)
    {
        var delivered = 0;
        var inFlight = new Queue<Task<DeliveryResult<string, byte[]>>>(MaxInFlight);

        // ProduceAsync only enqueues, and librdkafka sends what is enqueued in bulk. A window of
        // MaxInFlight messages slides along: the oldest is awaited before another is enqueued, so
        // the queue never fills up and the broker always has the next ones.
        await foreach (var inboxEvent in events.WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var message = BuildMessage(inboxEvent);
            if (message.Value.Length > GraphJson.MaxMessageBytes)
            {
                throw new EventTooLargeException(
                    $"{GraphEventTypes.Of(inboxEvent)} {message.Key} has {message.Value.Length} bytes; the event router takes at most {GraphJson.MaxMessageBytes}.");
            }

            var delivery = producer.ProduceAsync(Topic, message, cancellationToken);

            // Large messages can outgrow the queue's size in bytes. The message was not enqueued,
            // so once everything before it is delivered it is tried once more, and goes next as it
            // would have anyway.
            if (IsQueueFull(delivery))
            {
                delivered += await DeliverAll(inFlight, send);
                delivery = producer.ProduceAsync(Topic, message, cancellationToken);
            }

            inFlight.Enqueue(delivery);

            // What has come back already is counted without waiting, so the progress moves.
            while (inFlight.Count > 0 && (inFlight.Count >= MaxInFlight || inFlight.Peek().IsCompleted))
                delivered += await DeliverOldest(inFlight, send);
        }

        return delivered + await DeliverAll(inFlight, send);
    }

    /// <summary>Whether a produce failed at once because the local queue was full.</summary>
    private static bool IsQueueFull(Task delivery) =>
        delivery.IsFaulted
        && delivery.Exception?.InnerException is ProduceException<string, byte[]> { Error.Code: ErrorCode.Local_QueueFull };

    /// <summary>
    /// Waits for the oldest message in flight. A failure is thrown once the rest are done, so that
    /// nothing of the batch is still on its way when the transaction is aborted.
    /// </summary>
    /// <returns>1, the message delivered.</returns>
    private async Task<int> DeliverOldest(
        Queue<Task<DeliveryResult<string, byte[]>>> inFlight, GraphEventSend? send)
    {
        var oldest = inFlight.Dequeue();
        await ((Task)oldest).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (!oldest.IsCompletedSuccessfully)
        {
            await ((Task)Task.WhenAll(inFlight)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            inFlight.Clear();
            await oldest;
        }

        _connection.Reachable();
        send?.Acknowledge();
        return 1;
    }

    /// <summary>Waits for every message in flight, in order.</summary>
    /// <returns>How many there were.</returns>
    private async Task<int> DeliverAll(
        Queue<Task<DeliveryResult<string, byte[]>>> inFlight, GraphEventSend? send)
    {
        var delivered = 0;
        while (inFlight.Count > 0)
            delivered += await DeliverOldest(inFlight, send);
        return delivered;
    }

    /// <summary>The Kafka message of one inbox event: its key, its JSON body and the CloudEvents headers.</summary>
    private Message<string, byte[]> BuildMessage(InboxEvent inboxEvent)
    {
        var headers = new Headers();
        foreach (var (name, value) in GraphHeaders.Create(GraphEventTypes.Of(inboxEvent), _clientId))
            headers.Add(name, Encoding.UTF8.GetBytes(value));

        return new Message<string, byte[]>
        {
            Key = GraphKeys.ForInbox(_clientId, inboxEvent),
            Value = GraphJson.SerializeToUtf8Bytes(inboxEvent),
            Headers = headers,
        };
    }

    /// <summary>
    /// Disposes the producer. A transaction still open is aborted by the broker once it times out,
    /// or at once by the next producer with the same <c>transactional.id</c>.
    /// </summary>
    public void Dispose()
    {
        _producer?.Dispose();
        _producer = null;
    }
}
