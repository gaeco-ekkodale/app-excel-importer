// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Endpoints.Import;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using FastEndpoints.Testing;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Endpoints;

/// <summary>
/// A <c>UseCaseDeleted</c> takes this service's own data of the use case along, applied through the
/// projection as the consumer applies it, on PostgreSQL, and keeps the node identities, which belong
/// to no use case; an import into a deleted use case writes nothing of the use case, also when the
/// deletion arrives while it runs.
/// </summary>
public sealed class UseCaseDeletedTests(ExcelImporterApp app) : TestBase<ExcelImporterApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADeletedUseCase_TakesItsSpreadsheetsSentStateAndBatchesAlong_AndKeepsTheNodeIdentities()
    {
        var deleted = Guid.NewGuid();
        var kept = Guid.NewGuid();
        await Apply(new UseCaseUpserted { UseCaseId = deleted, Name = "Deleted" });
        await Apply(new UseCaseUpserted { UseCaseId = kept, Name = "Kept" });
        var gone = await SeedSpreadsheet(deleted);
        var stays = await SeedSpreadsheet(kept);

        await Apply(new UseCaseDeleted { UseCaseId = deleted });

        await WithDb(async db =>
        {
            Assert.False(await db.ImportSources.AnyAsync(source => source.Id == gone.Source, Ct));
            Assert.False(await db.SentNodes.AnyAsync(node => node.ImportSourceId == gone.Source, Ct));
            Assert.False(await db.SentRelations.AnyAsync(relation => relation.ImportSourceId == gone.Source, Ct));
            Assert.False(await db.ImportBatches.AnyAsync(batch => batch.UseCaseId == deleted, Ct));

            Assert.Equal(2, await Identities(db, deleted));

            Assert.True(await db.ImportSources.AnyAsync(source => source.Id == stays.Source, Ct));
            Assert.Equal(2, await Identities(db, kept));
            Assert.Equal(2, await db.SentNodes.CountAsync(node => node.ImportSourceId == stays.Source, Ct));
            Assert.Equal(1, await db.SentRelations.CountAsync(relation => relation.ImportSourceId == stays.Source, Ct));
        });
    }

    [Fact]
    public async Task ADeletedUseCaseDeliveredAgain_ChangesNothing()
    {
        var useCase = Guid.NewGuid();
        await Apply(new UseCaseUpserted { UseCaseId = useCase, Name = "Twice" });
        await SeedSpreadsheet(useCase);
        await Apply(new UseCaseDeleted { UseCaseId = useCase });

        await Apply(new UseCaseDeleted { UseCaseId = useCase });

        await WithDb(async db =>
            Assert.False(await db.ImportSources.AnyAsync(source => source.UseCaseId == useCase, Ct)));
    }

    /// <summary>The UseCase projection as caught up, or not.</summary>
    private sealed class Progress(bool caughtUp) : IUseCaseProjectionProgress
    {
        public UseCaseProjectionProgress Current { get; } = new()
        {
            Topics = new Dictionary<string, UseCaseTopicProgress>
            {
                [UseCaseTopics.UseCases] = new() { CaughtUp = caughtUp, Pending = caughtUp ? 0 : 1 },
            },
        };

        // Never changes.
        public event EventHandler? Changed { add { } remove { } }
    }

    [Fact]
    public async Task AnImportIntoADeletedUseCase_IsRefusedWith404_AndRecordsNothing()
    {
        var useCase = Guid.NewGuid();
        await Apply(new UseCaseUpserted { UseCaseId = useCase, Name = "Deleted" });
        await Apply(new UseCaseDeleted { UseCaseId = useCase });

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>();
        var importer = new SpreadsheetImporter(
            Substitute.For<IImportProcessingService>(),
            Substitute.For<IImportDeliveryService>(),
            Substitute.For<IExcelProcessingService>(),
            Substitute.For<IMappingFileService>(),
            Substitute.For<IGuidelineSource>(),
            Substitute.For<IOntologyCatalog>(),
            db,
            new MemoryTrim(NullLogger<MemoryTrim>.Instance),
            NullLogger<SpreadsheetImporter>.Instance,
            new UseCaseGuard(db, new Progress(caughtUp: true)));

        var result = await importer.ImportAsync(
            new ImportSource { Id = Guid.NewGuid(), UseCaseId = useCase },
            Substitute.For<IFormFile>(),
            Substitute.For<IFormFile>(),
            isNewSource: true,
            ImportActor.None,
            Ct);

        Assert.Equal(StatusCodes.Status404NotFound, (result as IStatusCodeHttpResult)?.StatusCode);
        Assert.False(await db.ImportSources.AnyAsync(source => source.UseCaseId == useCase, Ct));
    }

    [Fact]
    public async Task ADeletion_WaitsForAnImportHoldingTheUseCase_AndRemovesWhatItWrote()
    {
        var useCase = Guid.NewGuid();
        await Apply(new UseCaseUpserted { UseCaseId = useCase, Name = "Racing" });

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>();
        var guard = new UseCaseGuard(db, new Progress(caughtUp: true));
        var source = new ImportSource { Id = Guid.NewGuid(), UseCaseId = useCase, FileName = "racing.xlsx" };
        Task deletion;
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            await guard.HoldAsync(source.UseCaseId, Ct);
            db.ImportSources.Add(source);
            await db.SaveChangesAsync(Ct);

            // The deletion arrives while the import writes: it waits for the import's transaction.
            deletion = Task.Run(() => Apply(new UseCaseDeleted { UseCaseId = useCase }), Ct);
            await Task.Delay(500, Ct);
            Assert.False(deletion.IsCompleted);
            await transaction.CommitAsync(Ct);
        }
        await deletion.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        await WithDb(async check =>
            Assert.False(await check.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task AfterTheDeletion_AnImportStartsNoBatch_AndABatchStartedBeforeIsNotCompleted()
    {
        var useCase = Guid.NewGuid();
        var useCaseId = useCase;
        await Apply(new UseCaseUpserted { UseCaseId = useCase, Name = "Deleted meanwhile" });
        var (sourceId, startedBatch) = await SeedSpreadsheet(useCase);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>();
        // Not caught up: the use case was seen before, so its absence is a deletion all the same.
        var guard = new UseCaseGuard(db, new Progress(caughtUp: false));
        await guard.EnsureExistsAsync(useCaseId, Ct);
        var batches = new ImportBatchService(db, NullLogger<ImportBatchService>.Instance, guard);

        await Apply(new UseCaseDeleted { UseCaseId = useCase });

        var batch = new ImportBatch { Id = Guid.NewGuid(), ImportSourceId = sourceId, UseCaseId = useCaseId, StartedAt = DateTimeOffset.UtcNow };
        await Assert.ThrowsAsync<UseCaseDeletedException>(() => batches.StartAsync(batch, Ct));
        await Assert.ThrowsAsync<UseCaseDeletedException>(() => batches.CompleteAsync(startedBatch, null, cancellationToken: Ct));

        await WithDb(async check =>
        {
            Assert.False(await check.ImportBatches.AnyAsync(candidate => candidate.UseCaseId == useCaseId, Ct));
            Assert.False(await check.ImportSources.AnyAsync(candidate => candidate.UseCaseId == useCaseId, Ct));
        });
    }

    [Fact]
    public async Task TheSweep_ForgetsWhatIsLeftOfAUseCaseTheProjectionNoLongerHolds_OnTheSecondSweep()
    {
        var known = Guid.NewGuid();
        await Apply(new UseCaseUpserted { UseCaseId = known, Name = "Known" });
        var stays = await SeedSpreadsheet(known);
        // Left of a use case deleted without its data, e.g. by an import that went ahead meanwhile.
        var missing = Guid.NewGuid();
        var left = await SeedSpreadsheet(missing);
        var sweep = new DeletedUseCaseSweep(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new Progress(caughtUp: true), NullLogger<DeletedUseCaseSweep>.Instance);

        // Only these two: the tests share the database.
        HashSet<Guid> among = [known, missing];
        Assert.Empty(await sweep.SweepAsync(Ct, among));
        await WithDb(async db => Assert.True(await db.ImportSources.AnyAsync(source => source.Id == left.Source, Ct)));

        Assert.Equal([missing], await sweep.SweepAsync(Ct, among));
        await WithDb(async db =>
        {
            Assert.False(await db.ImportSources.AnyAsync(source => source.Id == left.Source, Ct));
            Assert.False(await db.ImportBatches.AnyAsync(batch => batch.UseCaseId == missing, Ct));
            Assert.Equal(2, await Identities(db, missing));
            Assert.True(await db.ImportSources.AnyAsync(source => source.Id == stays.Source, Ct));
            Assert.Equal(2, await db.SentNodes.CountAsync(node => node.ImportSourceId == stays.Source, Ct));
        });
    }

    /// <summary>
    /// A spreadsheet of the use case that sent its building and address, related, with a batch. Their
    /// source ids end with the use case's, as the tests share the database and the identities are
    /// importer wide.
    /// </summary>
    private async Task<(Guid Source, Guid Batch)> SeedSpreadsheet(Guid useCaseId)
    {
        var now = DateTimeOffset.UtcNow;
        var source = new ImportSource
        {
            Id = Guid.NewGuid(),
            UseCaseId = useCaseId,
            FileName = "portfolio.xlsx",
            MappingFileName = "portfolio.mapping",
            MappingDocument = [1, 2, 3],
            CreatedAt = now,
            UpdatedAt = now,
        };
        NodeIdentity Node(string classification, string sourceId) => new()
        {
            Id = Guid.NewGuid(),
            ClassificationIdentifier = classification,
            SourceId = sourceId,
            NodeId = Guid.NewGuid(),
        };
        SentNode Sent(NodeIdentity node) => new()
        {
            ImportSourceId = source.Id,
            NodeId = node.NodeId,
            ClassificationIdentifier = node.ClassificationIdentifier,
            SourceId = node.SourceId,
        };
        var building = Node("Building", $"B-1-{useCaseId:N}");
        var address = Node("Address", $"A-1-{useCaseId:N}");
        var batch = new ImportBatch
        {
            Id = Guid.NewGuid(),
            ImportSourceId = source.Id,
            UseCaseId = useCaseId,
            FileName = source.FileName,
            StartedAt = now,
        };

        await WithDb(async db =>
        {
            db.ImportSources.Add(source);
            db.NodeIdentities.AddRange(building, address);
            db.SentNodes.AddRange(Sent(building), Sent(address));
            db.SentRelations.Add(new SentRelation
            {
                ImportSourceId = source.Id,
                SubjectNodeId = building.NodeId,
                PropertyUri = "https://example.org/hasAddress",
                ObjectNodeId = address.NodeId,
            });
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync(Ct);
        });

        return (source.Id, batch.Id);
    }

    /// <summary>The node identities <see cref="SeedSpreadsheet"/> wrote for the use case.</summary>
    private static Task<int> Identities(ExcelImporterDbContext db, Guid useCaseId)
    {
        var suffix = $"-{useCaseId:N}";
        return db.NodeIdentities.CountAsync(node => node.SourceId.EndsWith(suffix), Ct);
    }

    private async Task Apply(UseCaseEvent useCaseEvent)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Ct);
    }

    private async Task WithDb(Func<ExcelImporterDbContext, Task> action)
    {
        using var scope = app.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>());
    }
}
