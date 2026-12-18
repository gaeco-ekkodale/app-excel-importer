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
using Gaeco.ExcelImporter.Api.Models.GraphData;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Graph.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// Every upload is a snapshot batch of the whole file; removing a spreadsheet is an empty one. What
/// the spreadsheet last sent is kept for the counts, for keeping missing rows and for the values the
/// caller may not write. On PostgreSQL, with the real identity and batch services and a producer that
/// records the batches it commits.
/// </summary>
public sealed class ImportDeliveryServiceTests : IAsyncLifetime
{
    private static readonly Guid UseCaseId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    private const string Portfolio = "https://ibpdi.datacat.org/class/Portfolio";
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string HasAddress = "https://ibpdi.datacat.org/class/hasAddress";
    private const string BuildingName = "https://ibpdi.datacat.org/class/Building/Name";
    private const string GrossFloorArea = "https://ibpdi.datacat.org/class/Building/GrossFloorArea";
    private const string Street = "https://ibpdi.datacat.org/class/Address/Street";

    private static readonly Guid SourceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly ImportActor Actor = new("sub-1");

    private readonly RecordingProducer _producer = new();
    private ProjectionDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await ProjectionDatabase.CreateAsync(services =>
        {
            services.AddScoped<IImportIdentityService, ImportIdentityService>();
            services.AddScoped<IImportBatchService, ImportBatchService>();
            services.AddSingleton<IGraphEventProducer>(_producer);
            services.AddSingleton<GraphEventSendProgressTracker>();
            services.AddScoped<ImportDeliveryService>();
        });

        await InScope(async services =>
        {
            var db = services.GetRequiredService<ExcelImporterDbContext>();
            db.ImportSources.Add(new ImportSource { Id = SourceId, UseCaseId = UseCaseId, FileName = "portfolio.xlsx" });
            return await db.SaveChangesAsync(Ct);
        });
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    // ---- The batch ----

    [Fact]
    public async Task AnUpload_IsOneSnapshotBatch_OfEveryNodeAndRelation_EndingWithBatchCompleted()
    {
        var result = await Deliver(BuildingWithAddress());

        var events = _producer.Sent;
        var batchId = result.Batch!.BatchId.ToString("D");

        Assert.Equal(
            [typeof(NodeUpserted), typeof(NodeUpserted), typeof(RelationUpserted), typeof(BatchCompleted)],
            events.Select(sent => sent.GetType()));
        Assert.Equal(BatchMode.Snapshot, Assert.IsType<BatchCompleted>(events[^1]).Mode);
        Assert.Equal([batchId], _producer.Attempts);
        Assert.Equal(3, result.EventCount);
        Assert.Equal(ImportBatchStatus.Sent, result.Batch.Status);
        Assert.Equal(ImportBatchStatus.Sent, (await FindBatch(result.Batch.BatchId))!.Status);

        // Every event carries the fields of the batch; a snapshot never carries BasedOn or Status.
        Assert.All(events, sent =>
        {
            Assert.Equal(batchId, sent.BatchId);
            Assert.Equal(SourceId.ToString("D"), sent.Source);
            Assert.Equal(UseCaseId, sent.UseCaseId);
            Assert.Equal("sub-1", sent.Actor);
            Assert.Null(sent.BasedOn);
        });
        Assert.All(events.OfType<NodeUpserted>(), node => Assert.Null(node.Status));
    }

    [Fact]
    public async Task AnUploadWithoutAUser_LeavesTheActorOut()
    {
        await InScope(services => services.GetRequiredService<ImportDeliveryService>().DeliverAsync(
            UseCaseId, SourceId, "portfolio.xlsx", CollapsedImport.From([BuildingWithAddress()]), cancellationToken: Ct));

        Assert.All(_producer.Sent, sent => Assert.Null(sent.Actor));
    }

    [Fact]
    public async Task EveryNode_IsUpsertedWithAllItsValues_UnderItsGuid()
    {
        var result = await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"), (GrossFloorArea, "4200"))));

        var upserted = Assert.IsType<NodeUpserted>(Assert.Single(Contents()));
        Assert.Equal(await GuidOf(Building, "B-1"), Guid.Parse(upserted.NodeId));
        Assert.Equal(Building, upserted.Classification);
        Assert.Equal(new Dictionary<string, string?> { [BuildingName] = "LINDENHOF", [GrossFloorArea] = "4200" }, upserted.Values);
        Assert.Equal(1, result.AddedNodeCount);
    }

    [Fact]
    public async Task TheRelations_AreUpserted_BetweenTheGuids()
    {
        await Deliver(BuildingWithAddress());

        var relation = Assert.Single(Contents().OfType<RelationUpserted>());
        Assert.Equal((await GuidOf(Address, "B-1")).ToString("D"), relation.Subject);
        Assert.Equal(HasAddress, relation.Predicate);
        Assert.Equal((await GuidOf(Building, "B-1")).ToString("D"), relation.Object);
    }

    [Fact]
    public async Task TheSameNodeAcrossRows_IsUpsertedOnce_WithTheLastRowWinning()
    {
        var result = await Deliver(
            Model(Node("Westfund", Portfolio), Node("B-1", Building, (BuildingName, "LINDENHOF"))),
            Model(Node("Westfund", Portfolio), Node("B-1", Building, (GrossFloorArea, "4200"))),
            Model(Node("Westfund", Portfolio), Node("B-1", Building, (BuildingName, "LINDENHOF II"))));

        Assert.Equal(2, result.NodeCount);
        var building = Contents().OfType<NodeUpserted>().Single(node => node.Classification == Building);
        Assert.Equal("LINDENHOF II", building.Values![BuildingName]);
        Assert.Equal("4200", building.Values[GrossFloorArea]);
    }

    // ---- Again: the whole file, compared only for the counts ----

    [Fact]
    public async Task AnUnchangedFile_IsSentInFullAgain()
    {
        await Deliver(BuildingWithAddress());

        var result = await Deliver(BuildingWithAddress());

        Assert.Equal(4, _producer.Sent.Count);
        Assert.Equal((0, 0, 2, 0), (result.AddedNodeCount, result.UpdatedNodeCount, result.UnchangedNodeCount, result.WithdrawnNodeCount));
        Assert.Equal((0, 1), (result.AddedRelationCount, result.UnchangedRelationCount));
    }

    [Fact]
    public async Task AChangedCell_SendsTheNodeWithAllItsValues()
    {
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"), (GrossFloorArea, "4200"))));

        var result = await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF II"), (GrossFloorArea, "4200"))));

        var upserted = Assert.IsType<NodeUpserted>(Assert.Single(Contents()));
        Assert.Equal(new Dictionary<string, string?> { [BuildingName] = "LINDENHOF II", [GrossFloorArea] = "4200" }, upserted.Values);
        Assert.Equal((0, 1), (result.AddedNodeCount, result.UpdatedNodeCount));
    }

    [Fact]
    public async Task AnEmptiedCell_IsLeftOut_SoTheSnapshotWithdrawsIt()
    {
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"), (GrossFloorArea, "4200"))));

        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"))));

        var upserted = Assert.IsType<NodeUpserted>(Assert.Single(Contents()));
        Assert.Equal(new Dictionary<string, string?> { [BuildingName] = "LINDENHOF" }, upserted.Values);
    }

    [Fact]
    public async Task ARemovedRow_IsNotSent_AndCountedAsWithdrawn()
    {
        await Deliver(BuildingWithAddress());

        var result = await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"))));

        var upserted = Assert.IsType<NodeUpserted>(Assert.Single(Contents()));
        Assert.Equal(await GuidOf(Building, "B-1"), Guid.Parse(upserted.NodeId));
        Assert.IsType<BatchCompleted>(_producer.Sent[^1]);
        Assert.Equal((1, 1), (result.WithdrawnNodeCount, result.WithdrawnRelationCount));
        Assert.Equal([new SourceNodeKey(Building, "B-1")], await SentKeys());
    }

    [Fact]
    public async Task KeepingMissing_SendsWhatTheFileNoLongerHas_AsItWasLastSent()
    {
        await Deliver(BuildingWithAddress());

        var result = await DeliverWith(keepMissing: true, models: Model(Node("B-1", Building, (BuildingName, "LINDENHOF II"))));

        var contents = Contents();
        var address = contents.OfType<NodeUpserted>().Single(node => node.Classification == Address);
        Assert.Equal(new Dictionary<string, string?> { [Street] = "Hauptstr. 1" }, address.Values);
        Assert.Equal(await GuidOf(Address, "B-1"), Guid.Parse(address.NodeId));
        Assert.Single(contents.OfType<RelationUpserted>());
        Assert.Equal((0, 0), (result.WithdrawnNodeCount, result.WithdrawnRelationCount));
        Assert.Equal(2, (await SentKeys()).Count);
    }

    [Fact]
    public async Task ACellTheCallerMayNotWrite_IsSentWithTheValueLastSent()
    {
        // The rights filter took GrossFloorArea out of the file; the value last sent stays.
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"), (GrossFloorArea, "4200"))));

        await DeliverWith(
            mayWrite: (_, property) => property != GrossFloorArea,
            models: Model(Node("B-1", Building, (BuildingName, "LINDENHOF II"))));

        var upserted = Assert.IsType<NodeUpserted>(Assert.Single(Contents()));
        Assert.Equal(new Dictionary<string, string?> { [BuildingName] = "LINDENHOF II", [GrossFloorArea] = "4200" }, upserted.Values);
    }

    [Fact]
    public async Task ANodeThatComesBack_KeepsItsGuid()
    {
        await Deliver(BuildingWithAddress());
        var before = await GuidOf(Address, "B-1");
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"))));

        await Deliver(BuildingWithAddress());

        var address = Contents().OfType<NodeUpserted>().Single(node => node.Classification == Address);
        Assert.Equal(before, Guid.Parse(address.NodeId));
    }

    // ---- Other use cases ----

    [Fact]
    public async Task TheSameRecords_InAnotherUseCase_AreTheSameNodes()
    {
        await Deliver(BuildingWithAddress());
        var sentHere = NodeIds();
        var (otherUseCase, otherSource) = await AddSpreadsheet();

        await DeliverInto(otherUseCase, otherSource, BuildingWithAddress());

        Assert.Equal(sentHere, NodeIds());
        Assert.All(_producer.Sent, sent =>
        {
            Assert.Equal(otherUseCase, sent.UseCaseId);
            Assert.Equal(otherSource.ToString("D"), sent.Source);
        });
    }

    [Fact]
    public async Task AfterTheUseCaseIsDeleted_ItsRecordsKeepTheirGuids()
    {
        await Deliver(BuildingWithAddress());
        var sentBefore = NodeIds();
        await InScope(services => UseCaseDeletedCleanup.ForgetAsync(
            services.GetRequiredService<ExcelImporterDbContext>(), UseCaseId, Ct));
        var (otherUseCase, otherSource) = await AddSpreadsheet();

        var result = await DeliverInto(otherUseCase, otherSource, BuildingWithAddress());

        Assert.Equal(sentBefore, NodeIds());
        Assert.Equal(2, result.AddedNodeCount);
    }

    [Fact]
    public async Task TwoUploadsInARow_AreTwoBatches()
    {
        var first = await Deliver(BuildingWithAddress());
        var second = await Deliver(BuildingWithAddress());

        Assert.NotEqual(first.Batch!.BatchId, second.Batch!.BatchId);
        Assert.Equal(2, (await Batches()).Count(batch => batch.Status == ImportBatchStatus.Sent));
    }

    // ---- Sending fails ----

    [Fact]
    public async Task SendingFails_FailsTheBatch_KeepsWhatWasSentBefore_AndTheRetryIsANewBatch()
    {
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"))));
        _producer.FailOn = sent => sent is RelationUpserted;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Deliver(BuildingWithAddress()));

        var failed = (await Batches()).Single(candidate => candidate.Status != ImportBatchStatus.Sent);
        Assert.Equal(ImportBatchStatus.Failed, failed.Status);
        Assert.Contains("Broker down.", Assert.Single(failed.Reasons));
        Assert.Empty(_producer.Sent);
        Assert.Equal([new SourceNodeKey(Building, "B-1")], await SentKeys());

        _producer.FailOn = null;
        var retry = await Deliver(BuildingWithAddress());

        Assert.Equal(ImportBatchStatus.Sent, retry.Batch!.Status);
        Assert.NotEqual(failed.Id, retry.Batch.BatchId);
        Assert.Equal(retry.Batch.BatchId.ToString("D"), Assert.IsType<BatchCompleted>(_producer.Sent[^1]).BatchId);
    }

    [Fact]
    public async Task SendingBatchCompletedFails_FailsTheBatch()
    {
        _producer.FailOn = sent => sent is BatchCompleted;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Deliver(BuildingWithAddress()));

        Assert.Equal(ImportBatchStatus.Failed, Assert.Single(await Batches()).Status);
        Assert.Empty(await SentKeys());
    }

    // ---- The outcome is unknown ----

    [Fact]
    public async Task AnUnknownOutcome_MarksTheBatchUnknown_SaysToImportAgain_AndKeepsWhatWasSentBefore()
    {
        await Deliver(Model(Node("B-1", Building, (BuildingName, "LINDENHOF"))));
        UnknownOn(sent => sent is BatchCompleted);

        var result = await Deliver(BuildingWithAddress());

        Assert.Equal(ImportBatchStatus.Unknown, result.Batch!.Status);
        Assert.Equal(2, result.EventCount);
        var stored = (await FindBatch(result.Batch.BatchId))!;
        Assert.Equal(ImportBatchStatus.Unknown, stored.Status);
        Assert.NotNull(stored.ClosedAt);
        var reason = Assert.Single(stored.Reasons);
        Assert.Contains("not known whether this import reached the event router", reason);
        Assert.Contains("Import the file again", reason);
        Assert.Equal([new SourceNodeKey(Building, "B-1")], await SentKeys());

        // Importing again settles it.
        _producer.FailOn = null;
        var retry = await Deliver(BuildingWithAddress());
        Assert.Equal(ImportBatchStatus.Sent, retry.Batch!.Status);
        Assert.Equal(2, (await SentKeys()).Count);
    }

    [Fact]
    public async Task Removing_ASpreadsheetWhoseOnlyBatchIsUnknown_SendsTheRemoval()
    {
        // It may be in the graph.
        UnknownOn(sent => sent is BatchCompleted);
        await Deliver(BuildingWithAddress());
        _producer.FailOn = null;
        _producer.Sent.Clear();

        var withdrawal = await Withdraw();

        Assert.Equal(ImportBatchStatus.Sent, withdrawal.Batch!.Status);
        Assert.IsType<BatchCompleted>(Assert.Single(_producer.Sent));
    }

    [Fact]
    public async Task ARemovalWithAnUnknownOutcome_IsMarkedUnknown_AndSaysToRemoveAgain()
    {
        await Deliver(BuildingWithAddress());
        UnknownOn(sent => sent is BatchCompleted);

        var withdrawal = await Withdraw();

        Assert.Equal(ImportBatchStatus.Unknown, withdrawal.Batch!.Status);
        Assert.Contains("Remove the spreadsheet again", Assert.Single(withdrawal.Batch.Reasons));
        Assert.Equal(2, (await SentKeys()).Count);
    }

    // ---- Removing a spreadsheet ----

    [Fact]
    public async Task Removing_IsAnEmptySnapshotBatch()
    {
        await Deliver(BuildingWithAddress());
        _producer.Sent.Clear();

        var withdrawal = await Withdraw();

        var completed = Assert.IsType<BatchCompleted>(Assert.Single(_producer.Sent));
        Assert.Equal(BatchMode.Snapshot, completed.Mode);
        Assert.Equal(withdrawal.Batch!.BatchId.ToString("D"), completed.BatchId);
        Assert.Equal(SourceId.ToString("D"), completed.Source);
        Assert.Equal((ImportBatchKind.Withdrawal, ImportBatchStatus.Sent), (withdrawal.Batch.Kind, withdrawal.Batch.Status));
        Assert.Equal(2, withdrawal.WithdrawnNodeCount);
    }

    [Fact]
    public async Task Removing_ASpreadsheetWhoseOnlyBatchFailed_SendsNothing()
    {
        _producer.FailOn = sent => sent is NodeUpserted;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Deliver(BuildingWithAddress()));
        _producer.FailOn = null;
        _producer.Sent.Clear();

        var withdrawal = await Withdraw();

        Assert.Null(withdrawal.Batch);
        Assert.Empty(_producer.Sent);
    }

    // ---- Previews ----

    [Fact]
    public async Task ThePreview_CountsAgainstTheLastSentFile()
    {
        await Deliver(BuildingWithAddress());

        var preview = await Preview(SourceId,
            Model(Node("B-1", Building, (BuildingName, "LINDENHOF II"))),
            Model(Node("B-2", Building, (BuildingName, "Neu"))));

        Assert.Equal(1, preview.Added);
        Assert.Equal(1, preview.Updated);
        Assert.Equal(0, preview.Unchanged);
        Assert.Equal(1, preview.RemovedCount);
        Assert.Equal([new SourceNodeKey(Address, "B-1")], preview.Removed);
        Assert.Equal(0, preview.RelationsAdded);
        Assert.Equal(1, preview.RelationsRemoved);
    }

    [Fact]
    public async Task ThePreview_OfANewSpreadsheet_CountsEverythingAsAdded()
    {
        await Deliver(BuildingWithAddress());

        var preview = await Preview(null, BuildingWithAddress());

        Assert.Equal((2, 0, 0, 1), (preview.Added, preview.Updated, preview.Unchanged, preview.RelationsAdded));
    }

    [Fact]
    public async Task ThePreview_OfAnUnchangedFile_CountsItUnchanged()
    {
        await Deliver(BuildingWithAddress());

        var preview = await Preview(SourceId, BuildingWithAddress());

        Assert.Equal((0, 0, 2, 0, 0), (preview.Added, preview.Updated, preview.Unchanged, preview.RelationsAdded, preview.RelationsRemoved));
    }

    [Fact]
    public async Task TheRemovalPreview_CountsTheSentNodesPerClassification()
    {
        await Deliver(BuildingWithAddress());

        var preview = await InScope(services => services.GetRequiredService<ImportDeliveryService>()
            .PreviewWithdrawAllAsync(UseCaseId, SourceId, Ct));

        Assert.Equal(1, preview.RemovedByClassification[Building]);
        Assert.Equal(1, preview.RemovedByClassification[Address]);
        Assert.Equal(1, preview.RelationsRemoved);
    }

    // ---- Helpers ----

    /// <summary>The batch reaching an event this matches is committed, but not confirmed.</summary>
    private void UnknownOn(Func<InboxEvent, bool> match)
    {
        _producer.FailOn = match;
        _producer.FailWith = () => new BatchOutcomeUnknownException(
            "Committing was not confirmed: Timed out.", 2, new InvalidOperationException("Timed out."));
    }

    private static GraphDataModel BuildingWithAddress()
    {
        var building = Node("B-1", Building, (BuildingName, "LINDENHOF"));
        var address = Node("B-1", Address, (Street, "Hauptstr. 1"));
        return Model([building, address], Relation(address, HasAddress, building));
    }

    private Task<ImportDeliveryResult> Deliver(params GraphDataModel[] models) => DeliverWith(models: models);

    private async Task<ImportDeliveryResult> DeliverWith(
        bool keepMissing = false, Func<string, string, bool>? mayWrite = null, params GraphDataModel[] models)
    {
        _producer.Sent.Clear();
        return await InScope(services => services.GetRequiredService<ImportDeliveryService>().DeliverAsync(
            UseCaseId, SourceId, "portfolio.xlsx", CollapsedImport.From(models), Actor, keepMissing, mayWrite, Ct));
    }

    /// <summary>A spreadsheet of a new use case.</summary>
    private async Task<(Guid UseCase, Guid Source)> AddSpreadsheet()
    {
        var spreadsheet = new ImportSource { Id = Guid.NewGuid(), UseCaseId = Guid.NewGuid(), FileName = "portfolio-2.xlsx" };
        await InScope(services =>
        {
            var db = services.GetRequiredService<ExcelImporterDbContext>();
            db.ImportSources.Add(spreadsheet);
            return db.SaveChangesAsync(Ct);
        });
        return (spreadsheet.UseCaseId, spreadsheet.Id);
    }

    private async Task<ImportDeliveryResult> DeliverInto(Guid useCaseId, Guid sourceId, params GraphDataModel[] models)
    {
        _producer.Sent.Clear();
        return await InScope(services => services.GetRequiredService<ImportDeliveryService>().DeliverAsync(
            useCaseId, sourceId, "portfolio-2.xlsx", CollapsedImport.From(models), Actor, cancellationToken: Ct));
    }

    /// <summary>The GUID of every node the last upload sent, by classification.</summary>
    private Dictionary<string, string> NodeIds() =>
        _producer.Sent.OfType<NodeUpserted>().ToDictionary(node => node.Classification, node => node.NodeId);

    private Task<WithdrawalResult> Withdraw() =>
        InScope(services => services.GetRequiredService<ImportDeliveryService>()
            .WithdrawAllAsync(UseCaseId, SourceId, "portfolio.xlsx", Actor, Ct));

    private Task<DeliveryPreview> Preview(Guid? sourceId, params GraphDataModel[] models) =>
        InScope(services => services.GetRequiredService<ImportDeliveryService>()
            .PreviewAsync(UseCaseId, sourceId, CollapsedImport.From(models), cancellationToken: Ct));

    /// <summary>The nodes the spreadsheet last sent.</summary>
    private Task<List<SourceNodeKey>> SentKeys() =>
        InScope(async services => await services.GetRequiredService<IImportBatchService>().SentNodesAsync(SourceId)
            .Select(node => node.Key)
            .ToListAsync(Ct));

    private Task<BatchReport?> FindBatch(Guid batchId) =>
        InScope(services => services.GetRequiredService<IImportBatchService>().FindAsync(batchId, Ct));

    private Task<List<ImportBatch>> Batches() =>
        InScope(services => services.GetRequiredService<ExcelImporterDbContext>().ImportBatches.AsNoTracking().ToListAsync(Ct));

    private Task<Guid> GuidOf(string classification, string sourceId) =>
        InScope(services => services.GetRequiredService<ExcelImporterDbContext>().NodeIdentities
            .Where(identity => identity.ClassificationIdentifier == classification
                               && identity.SourceId == sourceId)
            .Select(identity => identity.NodeId)
            .SingleAsync(Ct));

    /// <summary>What the last upload sent before <c>BatchCompleted</c>.</summary>
    private List<InboxEvent> Contents() => [.. _producer.Sent.Where(sent => sent is not BatchCompleted)];

    private Task<T> InScope<T>(Func<IServiceProvider, Task<T>> action) => _database.InScopeAsync(action);

    private static Node Node(string id, string classification, params (string Key, string Value)[] properties) =>
        new()
        {
            Id = id,
            ClassificationIdentifier = classification,
            Properties = properties.ToDictionary(p => p.Key, p => p.Value),
        };

    private static NodeRelation Relation(Node subject, string propertyUri, Node theObject) =>
        new()
        {
            Subject = new NodeRef { Id = subject.Id, ClassificationIdentifier = subject.ClassificationIdentifier },
            PropertyUri = propertyUri,
            Object = new NodeRef { Id = theObject.Id, ClassificationIdentifier = theObject.ClassificationIdentifier },
        };

    private static GraphDataModel Model(params Node[] nodes) =>
        new() { UseCaseId = UseCaseId.ToString("D"), Nodes = [.. nodes], Relations = [] };

    private static GraphDataModel Model(List<Node> nodes, params NodeRelation[] relations) =>
        new() { UseCaseId = UseCaseId.ToString("D"), Nodes = nodes, Relations = [.. relations] };
}

/// <summary>
/// A producer that records the batches it commits, and can fail on an event: a failed batch is
/// aborted, so nothing of it is recorded.
/// </summary>
internal sealed class RecordingProducer : IGraphEventProducer
{
    /// <summary>The events of the committed batches, each batch ending with its <c>BatchCompleted</c>.</summary>
    public List<InboxEvent> Sent { get; } = [];

    /// <summary>The <c>BatchId</c> of every batch begun, committed or not.</summary>
    public List<string?> Attempts { get; } = [];

    /// <summary>Fails the batch when it reaches an event this matches.</summary>
    public Func<InboxEvent, bool>? FailOn { get; set; }

    /// <summary>What <see cref="FailOn"/> throws; "Broker down." if none.</summary>
    public Func<Exception>? FailWith { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task<int> SendBatchAsync(
        IAsyncEnumerable<InboxEvent> events, BatchCompleted completed, GraphEventSend? send = null, CancellationToken cancellationToken = default)
    {
        Attempts.Add(completed.BatchId);
        List<InboxEvent> batch = [];
        await foreach (var inboxEvent in events.WithCancellation(cancellationToken))
        {
            Check(inboxEvent);
            batch.Add(inboxEvent);
            send?.Acknowledge();
        }

        Check(completed);
        Sent.AddRange([.. batch, completed]);
        return batch.Count;
    }

    private void Check(InboxEvent inboxEvent)
    {
        if (FailOn?.Invoke(inboxEvent) == true)
            throw FailWith?.Invoke() ?? new InvalidOperationException("Broker down.");
    }
}
