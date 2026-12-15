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

using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.UseCase.Projection;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Forgets what this service holds for a deleted use case: its spreadsheets with their mappings,
/// what the spreadsheets last sent and their batches. Sends no events: every module that holds data
/// of the use case cleans up its own on the same <c>UseCaseDeleted</c>, the graph included.
/// </summary>
/// <remarks>
/// Runs inside the transaction of the use case projection, so the cleanup commits with the
/// projection's checkpoint or not at all. The projection deleted the use case's row before, which
/// waits for an import holding it (<see cref="UseCaseGuard"/>), so what that import wrote is removed
/// too. Set-based, as a use case can hold hundreds of thousands of relations. Also raised by the
/// sweep at the end of a rebuild, for every use case the topic no longer has.
/// <para/>
/// The node identities stay: they belong to no use case (<see cref="ImportIdentityService"/>), and a
/// spreadsheet of another use case, or a later one, that names the same node has to get its GUID.
/// </remarks>
public sealed class UseCaseDeletedCleanup(
    ExcelImporterDbContext dbContext,
    ILogger<UseCaseDeletedCleanup> logger) : IUseCaseProjectionHandler
{
    /// <inheritdoc />
    public async Task OnBatchAppliedAsync(UseCaseChanges changes, CancellationToken cancellationToken)
    {
        foreach (var change in changes.DeletedUseCases)
        {
            var (spreadsheets, relations) = await ForgetAsync(dbContext, change.UseCaseId, cancellationToken);
            logger.LogInformation(
                "Use case {UseCaseId} was deleted; forgot {Spreadsheets} spreadsheet(s) and {Relations} sent relation(s).",
                change.UseCaseId, spreadsheets, relations);
        }
    }

    /// <summary>Deletes what the service holds for the use case; returns the spreadsheets and sent relations deleted.</summary>
    public static async Task<(int Spreadsheets, int Relations)> ForgetAsync(
        ExcelImporterDbContext dbContext, Guid useCaseId, CancellationToken cancellationToken)
    {
        var sources = dbContext.ImportSources.Where(source => source.UseCaseId == useCaseId).Select(source => source.Id);

        // What the spreadsheets sent would go with them by the foreign keys; deleted first and
        // explicitly, so that the counts are logged and nothing depends on the database cascading.
        var relations = await dbContext.SentRelations
            .Where(relation => sources.Contains(relation.ImportSourceId))
            .ExecuteDeleteAsync(cancellationToken);
        await dbContext.SentNodes
            .Where(node => sources.Contains(node.ImportSourceId))
            .ExecuteDeleteAsync(cancellationToken);
        await dbContext.ImportBatches
            .Where(batch => batch.UseCaseId == useCaseId)
            .ExecuteDeleteAsync(cancellationToken);
        var spreadsheets = await dbContext.ImportSources
            .Where(source => source.UseCaseId == useCaseId)
            .ExecuteDeleteAsync(cancellationToken);
        return (spreadsheets, relations);
    }
}
