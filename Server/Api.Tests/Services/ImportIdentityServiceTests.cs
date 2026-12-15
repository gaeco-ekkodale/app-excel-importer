// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// The mapping table from spreadsheet identities to node GUIDs, on a real database.
/// </summary>
public class ImportIdentityServiceTests : IAsyncLifetime
{
    private static readonly Guid UseCaseId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    private const string Building = "https://ibpdi.datacat.org/class/Building";

    // More than one save's worth, so the import is written in several chunks.
    private const int NodeCount = 6_000;

    private static readonly Guid ImportSourceId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private ProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await ProjectionDatabase.CreateAsync();
        await InContext(async db =>
        {
            db.ImportSources.Add(new ImportSource
            {
                Id = ImportSourceId,
                UseCaseId = UseCaseId,
                FileName = "portfolio.xlsx",
                MappingFileName = "portfolio.mapping",
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task AssignIdentities_WritesEveryNodeOnceAndLeavesNoneTracked()
    {
        // Arrange
        var nodes = Keys();

        // Act
        var (assigned, tracked) = await InContext(async db =>
        {
            var result = await Service(db).AssignIdentities(nodes, TestContext.Current.CancellationToken);
            return (result, db.ChangeTracker.Entries().Count());
        });

        // Assert
        Assert.Equal(NodeCount, assigned.Count);
        Assert.Equal(NodeCount, assigned.Values.Distinct().Count());
        Assert.Equal(0, tracked);

        var rows = await InContext(db => db.NodeIdentities.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(NodeCount, rows);
    }

    [Fact]
    public async Task AssignIdentities_Again_KeepsTheGuids()
    {
        // Arrange
        var first = await InContext(db => Service(db).AssignIdentities(
            Keys(), TestContext.Current.CancellationToken));

        // Act
        var second = await InContext(db => Service(db).AssignIdentities(
            Keys(), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(NodeCount, await InContext(db => db.NodeIdentities.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task AssignIdentities_OfAnotherClassification_GivesAnotherGuid()
    {
        // Arrange - one column names both the building and its address.
        var building = new SourceNodeKey(Building, "B-1");
        var address = new SourceNodeKey("https://ibpdi.datacat.org/class/Address", "B-1");

        // Act
        var assigned = await InContext(db => Service(db).AssignIdentities([building, address], TestContext.Current.CancellationToken));

        // Assert
        Assert.NotEqual(assigned[building], assigned[address]);
    }

    [Fact]
    public async Task AssignIdentities_FromTwoImportsAtOnce_GivesEveryNodeOneGuid()
    {
        // Arrange - e.g. two imports into different use cases that name the same buildings, in
        // opposite order, so that each holds rows the other waits for.
        var keys = Keys();
        List<SourceNodeKey> reversed = [.. Enumerable.Reverse(keys)];

        // Act
        var assignments = await Task.WhenAll(
            Task.Run(() => InContext(db => Service(db).AssignIdentities(keys, TestContext.Current.CancellationToken))),
            Task.Run(() => InContext(db => Service(db).AssignIdentities(reversed, TestContext.Current.CancellationToken))));

        // Assert
        Assert.Equal(NodeCount, assignments[0].Count);
        Assert.All(keys, key => Assert.Equal(assignments[0][key], assignments[1][key]));
        Assert.Equal(NodeCount, await InContext(db => db.NodeIdentities.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task AssignIdentities_LeavesOtherTrackedChangesOfTheRequestAlone()
    {
        // Act - the import source is changed in the same context, and saved only afterwards, as a
        // replacement does once its delivery went out.
        var fileName = await InContext(async db =>
        {
            var source = await db.ImportSources.SingleAsync(TestContext.Current.CancellationToken);
            await Service(db).AssignIdentities(Keys(), TestContext.Current.CancellationToken);

            source.FileName = "portfolio-2.xlsx";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            return (await db.ImportSources.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).FileName;
        });

        // Assert
        Assert.Equal("portfolio-2.xlsx", fileName);
    }

    [Theory]
    [InlineData("23505", true)]
    [InlineData("40P01", true)]
    [InlineData("23503", false)]
    public void IsConcurrentWrite_RetriesOnlyWhatAnotherImportCaused(string sqlState, bool retried)
    {
        // Arrange: a unique violation or a deadlock is another import writing the same nodes; a
        // foreign key violation is not.
        var exception = new DbUpdateException("save failed", new PostgresException("failed", "ERROR", "ERROR", sqlState));

        // Act & Assert
        Assert.Equal(retried, ImportIdentityService.IsConcurrentWrite(exception));
    }

    [Fact]
    public void IsConcurrentWrite_RetriesADeadlock_WrappedByTheExecutionStrategy()
    {
        // Arrange: Npgsql counts a deadlock as transient, and its execution strategy wraps it once more.
        var exception = new InvalidOperationException(
            "An exception has been raised that is likely due to a transient failure.",
            new DbUpdateException("save failed", new PostgresException("failed", "ERROR", "ERROR", "40P01")));

        // Act & Assert
        Assert.True(ImportIdentityService.IsConcurrentWrite(exception));
    }

    private static List<SourceNodeKey> Keys() =>
        [.. Enumerable.Range(0, NodeCount).Select(i => new SourceNodeKey(Building, $"B-{i}"))];

    private static ImportIdentityService Service(ExcelImporterDbContext db) =>
        new(db, NullLogger<ImportIdentityService>.Instance);

    private Task<T> InContext<T>(Func<ExcelImporterDbContext, Task<T>> action) =>
        _database.InScopeAsync(services => action(services.GetRequiredService<ExcelImporterDbContext>()));
}
