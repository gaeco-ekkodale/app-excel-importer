// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Hubs;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// What the progress hub sends: every stream the service consumes or sends, and only when it changed.
/// </summary>
public class ProgressBroadcastWorkerTests
{
    private readonly IGuidelineProjectionProgress _guidelines = Substitute.For<IGuidelineProjectionProgress>();
    private readonly IOntologyProjectionProgress _ontologies = Substitute.For<IOntologyProjectionProgress>();
    private readonly IAccessProjectionProgress _accessRights = Substitute.For<IAccessProjectionProgress>();
    private readonly IUseCaseProjectionProgress _useCases = Substitute.For<IUseCaseProjectionProgress>();
    private readonly GraphEventSendProgressTracker _imports = new();
    private readonly IClientProxy _clients = Substitute.For<IClientProxy>();
    private readonly List<IReadOnlyList<ConsumptionProgressDto>> _sent = [];

    public ProgressBroadcastWorkerTests()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress());
        _ontologies.Current.Returns(new OntologyProjectionProgress());
        _accessRights.Current.Returns(new AccessProjectionProgress());
        _useCases.Current.Returns(new UseCaseProjectionProgress());
        _clients.SendCoreAsync(ProgressHub.ProgressChangedEvent, Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lock (_sent)
                    _sent.Add((IReadOnlyList<ConsumptionProgressDto>)call.Arg<object?[]>()[0]!);
                return Task.CompletedTask;
            });
    }

    [Fact]
    public void Snapshot_MapsEveryStream()
    {
        var importSource = Guid.NewGuid();
        _guidelines.Current.Returns(Guidelines(position: 40, pending: 5));
        _ontologies.Current.Returns(Ontologies(pending: 1, rebuilding: true));
        _accessRights.Current.Returns(Access(rightsPosition: 2, userGroupsPosition: 4, pending: 3));
        _useCases.Current.Returns(UseCases(position: 7));
        var send = _imports.Begin(importSource, 10);
        send.Acknowledge();

        var snapshot = Progress().Snapshot();

        Assert.Equal(
            [
                new ConsumptionProgressDto("guidelines", 5, 40, null, false),
                new ConsumptionProgressDto("ontologies", 1, 0, null, false, Rereading: true),
                // Its read position over both topics, as applied.
                new ConsumptionProgressDto("accessRights", 3, 6, null, false),
                new ConsumptionProgressDto("useCases", 0, 7, null, false),
                new ConsumptionProgressDto("imports", 9, 1, importSource.ToString(), false),
            ],
            snapshot);
    }

    [Fact]
    public async Task ExecuteAsync_SendsWhenAStreamReportsAChange()
    {
        await using var worker = await StartAsync();

        // Changed, but not reported: nothing is sent, nothing is compared on a timer.
        _accessRights.Current.Returns(Access(rightsPosition: 2, userGroupsPosition: 5, rebuilding: true));
        _useCases.Current.Returns(UseCases(position: 9));
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);
        Assert.Empty(Sent());

        var importSource = Guid.NewGuid();
        _imports.Begin(importSource, 2);
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        // The projections' state goes out with the import's change.
        var sent = Assert.Single(Sent());
        Assert.Equal(new ConsumptionProgressDto("accessRights", 0, 7, null, false, Rereading: true), sent[2]);
        Assert.Equal(new ConsumptionProgressDto("useCases", 0, 9, null, false), sent[3]);
        Assert.Equal(new ConsumptionProgressDto("imports", 2, 0, importSource.ToString(), false), sent[4]);
    }

    [Theory]
    [InlineData("guidelines")]
    [InlineData("ontologies")]
    [InlineData("accessRights")]
    [InlineData("useCases")]
    public async Task ExecuteAsync_AProjectionReportsAChange_SendsOneMessage(string source)
    {
        await using var worker = await StartAsync();

        switch (source)
        {
            case "guidelines":
                _guidelines.Current.Returns(Guidelines(position: 3));
                _guidelines.Changed += Raise.Event();
                break;
            case "ontologies":
                _ontologies.Current.Returns(Ontologies(position: 3));
                _ontologies.Changed += Raise.Event();
                break;
            case "accessRights":
                _accessRights.Current.Returns(Access(rightsPosition: 3, userGroupsPosition: 0));
                _accessRights.Changed += Raise.Event();
                break;
            case "useCases":
                _useCases.Current.Returns(UseCases(position: 3));
                _useCases.Changed += Raise.Event();
                break;
        }
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        var sent = Assert.Single(Sent());
        Assert.Equal(new ConsumptionProgressDto(source, 0, 3, null, false), Assert.Single(sent, s => s.Source == source));
    }

    [Fact]
    public async Task ExecuteAsync_ReportedWithoutVisibleChange_SendsNothing()
    {
        await using var worker = await StartAsync();

        // Nothing is being sent: reported, but a lost broker is not shown while idle.
        _imports.Retrying();
        await Task.Delay(ProgressBroadcastWorker.Interval * 2, TestContext.Current.CancellationToken);

        Assert.Empty(Sent());
    }

    [Fact]
    public async Task ExecuteAsync_ManyChanges_SendsAtMostOncePerInterval_AndTheLastState()
    {
        await using var worker = await StartAsync();

        var importSource = Guid.NewGuid();
        using var send = _imports.Begin(importSource, 1000);
        var started = DateTime.UtcNow;
        for (var i = 0; i < 1000; i++)
        {
            send.Acknowledge();
            if (i % 100 == 0)
                await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        var elapsed = DateTime.UtcNow - started;
        await WaitUntilAsync(() => Sent().LastOrDefault()?[4].Applied == 1000);

        // The first change goes out at once, then at most one message per interval.
        Assert.True(Sent().Count <= 2 + (int)(elapsed / ProgressBroadcastWorker.Interval), $"{Sent().Count} messages in {elapsed}.");
        Assert.Equal(new ConsumptionProgressDto("imports", 0, 1000, importSource.ToString(), false), Sent()[^1][4]);
    }

    private async Task<RunningWorker> StartAsync()
    {
        var hub = Substitute.For<IHubContext<ProgressHub>>();
        hub.Clients.All.Returns(_clients);
        var worker = new ProgressBroadcastWorker(Progress(), hub, NullLogger<ProgressBroadcastWorker>.Instance);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        // The worker takes its first snapshot and subscribes on a thread of its own.
        await Task.Delay(ProgressBroadcastWorker.Interval, TestContext.Current.CancellationToken);
        return new RunningWorker(worker);
    }

    private sealed class RunningWorker(ProgressBroadcastWorker worker) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await worker.StopAsync(CancellationToken.None);
    }

    private ConsumptionProgress Progress() => new(_guidelines, _ontologies, _accessRights, _useCases, _imports);

    private static GuidelineProjectionProgress Guidelines(long position = 0, long pending = 0, bool rebuilding = false) => new()
    {
        Topics = new Dictionary<string, GuidelineTopicProgress>
        {
            [GuidelineTopics.Guidelines] = new() { Position = position, Pending = pending, Rebuilding = rebuilding, CaughtUp = pending == 0 && !rebuilding },
        },
    };

    private static OntologyProjectionProgress Ontologies(long position = 0, long pending = 0, bool rebuilding = false) => new()
    {
        Topics = new Dictionary<string, OntologyTopicProgress>
        {
            [OntologyTopics.Ontologies] = new() { Position = position, Pending = pending, Rebuilding = rebuilding, CaughtUp = pending == 0 && !rebuilding },
        },
    };

    // The pending messages and the rebuild on the rights topic.
    private static AccessProjectionProgress Access(long rightsPosition, long userGroupsPosition, long pending = 0, bool rebuilding = false) => new()
    {
        Topics = new Dictionary<string, AccessTopicProgress>
        {
            [AccessTopics.ClassificationRights] = new() { Position = rightsPosition, Pending = pending, Rebuilding = rebuilding, CaughtUp = pending == 0 && !rebuilding },
            [AccessTopics.UserGroups] = new() { Position = userGroupsPosition, CaughtUp = true },
        },
    };

    private static UseCaseProjectionProgress UseCases(long position) => new()
    {
        Topics = new Dictionary<string, UseCaseTopicProgress>
        {
            [UseCaseTopics.UseCases] = new() { Position = position, CaughtUp = true },
        },
    };

    private List<IReadOnlyList<ConsumptionProgressDto>> Sent()
    {
        lock (_sent)
            return [.. _sent];
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not become true in time.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
