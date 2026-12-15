// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Messaging;

namespace Gaeco.ExcelImporter.Api.Tests.Messaging;

/// <summary>
/// The progress of sending graph events, as the clients see it.
/// </summary>
public class GraphEventSendProgressTrackerTests
{
    private static readonly Guid First = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Second = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly GraphEventSendProgressTracker _tracker = new();

    [Fact]
    public void EveryChangeOfTheStream_RaisesChanged_AfterIt()
    {
        var seen = new List<GraphEventSendProgress>();
        _tracker.Changed += (_, _) => seen.Add(_tracker.Current);

        var send = _tracker.Begin(First, 2);
        _tracker.Retrying();
        _tracker.Retrying();
        send.Acknowledge();
        send.Dispose();
        send.Dispose();

        Assert.Equal(
            [
                new GraphEventSendProgress { Pending = 2, ImportSourceId = First },
                new GraphEventSendProgress { Pending = 2, ImportSourceId = First, Retrying = true },
                new GraphEventSendProgress { Pending = 1, Sent = 1, ImportSourceId = First },
                new GraphEventSendProgress { Sent = 1, ImportSourceId = First },
            ],
            seen);
    }

    [Fact]
    public void Current_BeforeAnySend_IsIdle()
    {
        Assert.Equal(new GraphEventSendProgress(), _tracker.Current);
        Assert.True(_tracker.Current.Idle);
    }

    [Fact]
    public void Acknowledge_MovesAnEventFromPendingToSent()
    {
        using var send = _tracker.Begin(First, 3);

        send.Acknowledge();

        Assert.Equal(new GraphEventSendProgress { Pending = 2, Sent = 1, ImportSourceId = First }, _tracker.Current);
    }

    [Fact]
    public void Dispose_KeepsWhatWasSentAsTheLastBatch()
    {
        var send = _tracker.Begin(First, 2);
        send.Acknowledge();
        send.Acknowledge();

        send.Dispose();

        Assert.Equal(new GraphEventSendProgress { Sent = 2, ImportSourceId = First }, _tracker.Current);
    }

    [Fact]
    public void Dispose_BeforeEverythingWasSent_DropsTheRestFromPending()
    {
        // A failed delivery: what did not go out is not waited for any more.
        var send = _tracker.Begin(First, 5);
        send.Acknowledge();

        send.Dispose();

        Assert.Equal(new GraphEventSendProgress { Sent = 1, ImportSourceId = First }, _tracker.Current);
    }

    [Fact]
    public void Begin_WhileAnotherSendRuns_AddsUpBothAndNamesTheLatest()
    {
        var first = _tracker.Begin(First, 4);
        first.Acknowledge();
        using var second = _tracker.Begin(Second, 2);
        second.Acknowledge();

        Assert.Equal(new GraphEventSendProgress { Pending = 4, Sent = 2, ImportSourceId = Second }, _tracker.Current);

        // The first one's events still count as sent until the producer is idle.
        first.Acknowledge();
        first.Acknowledge();
        first.Acknowledge();
        first.Dispose();

        Assert.Equal(new GraphEventSendProgress { Pending = 1, Sent = 5, ImportSourceId = Second }, _tracker.Current);
    }

    [Fact]
    public void Begin_AfterBeingIdle_StartsCountingAgain()
    {
        using (var send = _tracker.Begin(First, 1))
            send.Acknowledge();

        using var next = _tracker.Begin(Second, 2);

        Assert.Equal(new GraphEventSendProgress { Pending = 2, ImportSourceId = Second }, _tracker.Current);
    }

    [Fact]
    public void Retrying_WhileSending_LastsUntilTheNextAcknowledgement()
    {
        using var send = _tracker.Begin(First, 2);

        _tracker.Retrying();
        Assert.True(_tracker.Current.Retrying);

        send.Acknowledge();
        Assert.False(_tracker.Current.Retrying);
    }

    [Fact]
    public void Retrying_WhileIdle_IsNotShown()
    {
        // librdkafka also reports a dropped idle connection; nobody waits for anything then.
        _tracker.Retrying();
        Assert.False(_tracker.Current.Retrying);

        using var send = _tracker.Begin(First, 1);
        Assert.False(_tracker.Current.Retrying);
    }

    [Fact]
    public void Retrying_EndsWithTheLastSend()
    {
        var send = _tracker.Begin(First, 2);
        _tracker.Retrying();

        send.Dispose();

        Assert.False(_tracker.Current.Retrying);
    }
}
