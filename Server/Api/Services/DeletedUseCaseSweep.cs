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
using Gaeco.UseCase.Projection.Entities;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Forgets the spreadsheets and batches of use cases the UseCase projection no longer holds, e.g. what
/// an import left behind that went ahead unguarded (<see cref="UseCaseGuard"/>) or an older version
/// wrote after the deletion. A use case counts as gone when two sweeps in a row, with the projection
/// caught up, did not find it. Node identities stay, as with <see cref="UseCaseDeletedCleanup"/>.
/// </summary>
public sealed class DeletedUseCaseSweep(
    IServiceScopeFactory scopes,
    IUseCaseProjectionProgress progress,
    ILogger<DeletedUseCaseSweep> logger) : BackgroundService
{
    /// <summary>The time between two sweeps.</summary>
    internal static TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(2);

    // Not found by the last sweep.
    private HashSet<Guid> _missing = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);
                if (progress.Current.CaughtUp)
                    await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Sweeping the data of deleted use cases failed; trying again later.");
            }
        }
    }

    /// <summary>One sweep, over the use cases <paramref name="among"/> if given; returns the use cases whose data it forgot.</summary>
    internal async Task<IReadOnlyList<Guid>> SweepAsync(CancellationToken cancellationToken, IReadOnlySet<Guid>? among = null)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>();

        var known = (await db.Set<ProjectedUseCase>().AsNoTracking().Select(u => u.UseCaseId).ToListAsync(cancellationToken))
            .ToHashSet();
        var held = await db.ImportSources.Select(s => s.UseCaseId)
            .Union(db.ImportBatches.Select(b => b.UseCaseId))
            .ToListAsync(cancellationToken);
        var missing = held.Where(id => !known.Contains(id) && (among is null || among.Contains(id))).ToHashSet();

        var gone = missing.Where(_missing.Contains).Order().ToList();
        foreach (var useCaseId in gone)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var (spreadsheets, relations) = await UseCaseDeletedCleanup.ForgetAsync(db, useCaseId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogWarning(
                "Use case {UseCaseId} no longer exists; forgot {Spreadsheets} spreadsheet(s) and {Relations} sent relation(s) left of it.",
                useCaseId, spreadsheets, relations);
        }
        _missing = [.. missing.Except(gone)];
        return gone;
    }
}
