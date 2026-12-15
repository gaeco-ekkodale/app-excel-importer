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

/// <summary>
/// How far the service is in sending the graph events of imports, e.g. to tell users that an
/// import is still going out.
/// </summary>
public interface IGraphEventSendProgress
{
    /// <summary>The latest state, made on every read.</summary>
    GraphEventSendProgress Current { get; }

    /// <summary>
    /// Raised after <see cref="Current"/> changed, on the thread that changed it: a handler returns at
    /// once and does not throw, e.g. it only wakes up whoever sends the progress.
    /// </summary>
    event EventHandler? Changed;
}

/// <summary>A state of the graph event producer.</summary>
public sealed record GraphEventSendProgress
{
    /// <summary>Events of the running imports the broker has not acknowledged yet; 0 when idle.</summary>
    public long Pending { get; init; }

    /// <summary>
    /// Events the broker acknowledged since the producer was last idle. With <see cref="Pending"/> it
    /// gives the share done; once idle it stays as the size of the last batch until the next one.
    /// </summary>
    public long Sent { get; init; }

    /// <summary>The import source being sent or sent last, or <c>null</c>.</summary>
    public Guid? ImportSourceId { get; init; }

    /// <summary>True while the broker cannot be reached and the producer keeps retrying.</summary>
    public bool Retrying { get; init; }

    /// <summary>True when nothing is pending.</summary>
    public bool Idle => Pending == 0;
}

/// <summary>
/// Keeps <see cref="GraphEventSendProgress"/> over all imports sent at the same time. Every import
/// registers its events with <see cref="Begin"/>, the producer counts the acknowledged ones on the
/// returned <see cref="GraphEventSend"/>.
/// </summary>
public sealed class GraphEventSendProgressTracker : IGraphEventSendProgress
{
    private readonly Lock _lock = new();
    private readonly List<GraphEventSend> _running = [];
    private long _sentByFinished;
    private Guid? _importSourceId;
    private volatile bool _retrying;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public GraphEventSendProgress Current
    {
        get
        {
            lock (_lock)
            {
                long pending = 0;
                var sent = _sentByFinished;
                foreach (var send in _running)
                {
                    var acknowledged = send.Acknowledged;
                    pending += Math.Max(0, send.Count - acknowledged);
                    sent += acknowledged;
                }

                return new GraphEventSendProgress
                {
                    Pending = pending,
                    Sent = sent,
                    ImportSourceId = _importSourceId,
                    Retrying = _retrying && _running.Count > 0,
                };
            }
        }
    }

    /// <summary>
    /// Starts counting the <paramref name="count"/> events of an import. Dispose the result once the
    /// producer is done with them, whether they all went out or not.
    /// </summary>
    public GraphEventSend Begin(Guid importSourceId, long count)
    {
        var send = new GraphEventSend(this, count);
        lock (_lock)
        {
            if (_running.Count == 0)
            {
                _sentByFinished = 0;
                _retrying = false;
            }

            _running.Add(send);
            _importSourceId = importSourceId;
        }

        OnChanged();
        return send;
    }

    /// <summary>The producer lost the broker and retries; cleared by the next acknowledgement.</summary>
    public void Retrying()
    {
        if (_retrying)
            return;
        _retrying = true;
        OnChanged();
    }

    internal void Acknowledged()
    {
        if (_retrying)
            _retrying = false;
        OnChanged();
    }

    internal void End(GraphEventSend send)
    {
        lock (_lock)
        {
            if (!_running.Remove(send))
                return;

            // What did not go out is no longer pending.
            _sentByFinished += send.Acknowledged;
            if (_running.Count == 0)
                _retrying = false;
        }

        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>The events of one import as the producer sends them.</summary>
public sealed class GraphEventSend : IDisposable
{
    private readonly GraphEventSendProgressTracker _tracker;
    private long _acknowledged;

    internal GraphEventSend(GraphEventSendProgressTracker tracker, long count)
    {
        _tracker = tracker;
        Count = count;
    }

    /// <summary>How many events the import sends.</summary>
    public long Count { get; }

    /// <summary>How many of them the broker acknowledged so far.</summary>
    public long Acknowledged => Interlocked.Read(ref _acknowledged);

    /// <summary>The broker acknowledged one more event.</summary>
    public void Acknowledge()
    {
        Interlocked.Increment(ref _acknowledged);
        _tracker.Acknowledged();
    }

    /// <summary>Stops counting; whatever was not acknowledged is no longer pending.</summary>
    public void Dispose() => _tracker.End(this);
}
