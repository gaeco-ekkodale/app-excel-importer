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

/// <summary>The use case of an import does not exist: it was deleted before the import or while it ran.</summary>
public sealed class UseCaseDeletedException(Guid? useCaseId)
    : Exception(useCaseId is null ? "The use case was deleted." : $"Use case {useCaseId:D} does not exist; it may have been deleted.")
{
    /// <summary>The use case, if known.</summary>
    public Guid? UseCaseId { get; } = useCaseId;
}

/// <summary>Keeps imports out of deleted use cases.</summary>
/// <remarks>
/// <para>
/// What an import writes for a use case is written in a transaction that first takes a share lock on
/// the use case's row in the UseCase projection (<see cref="HoldAsync"/>). The projection deletes that
/// row before <see cref="UseCaseDeletedCleanup"/> runs, in the same transaction: a deletion waits until
/// the import's write committed, and its cleanup then removes it; a write after the deletion finds no
/// row and fails with <see cref="UseCaseDeletedException"/>.
/// </para>
/// <para>
/// A use case the projection does not hold counts as deleted if this guard saw it before or the
/// projection caught up; otherwise it may not have arrived yet, and the import goes ahead unguarded.
/// Scoped: one guard per request.
/// </para>
/// </remarks>
public sealed class UseCaseGuard(ExcelImporterDbContext dbContext, IUseCaseProjectionProgress progress)
{
    /// <summary>How long a use case created a moment ago may take to arrive.</summary>
    internal static TimeSpan ArrivalWait { get; set; } = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    // The use cases seen in the projection: gone later, they were deleted.
    private readonly HashSet<Guid> _seen = [];

    /// <summary>
    /// Fails with <see cref="UseCaseDeletedException"/> if the use case does not exist, after waiting
    /// <see cref="ArrivalWait"/> for one that may just be arriving.
    /// </summary>
    public async Task EnsureExistsAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        var waited = TimeSpan.Zero;
        while (!await dbContext.Set<ProjectedUseCase>().AsNoTracking().AnyAsync(u => u.UseCaseId == useCaseId, cancellationToken))
        {
            if (!progress.Current.CaughtUp)
                return;
            if (waited >= ArrivalWait)
                throw new UseCaseDeletedException(useCaseId);
            await Task.Delay(Poll, cancellationToken);
            waited += Poll;
        }
        _seen.Add(useCaseId);
    }

    /// <summary>
    /// In the current transaction, locks the use case's projection row until the transaction ends, so
    /// it cannot be deleted meanwhile; fails with <see cref="UseCaseDeletedException"/> if it is gone.
    /// </summary>
    public async Task HoldAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The use case is held in a transaction.");

        var entity = dbContext.Model.FindEntityType(typeof(ProjectedUseCase))!;
        var table = entity.GetTableName();
        var column = entity.FindProperty(nameof(ProjectedUseCase.UseCaseId))!.GetColumnName();
        // The names come from the model, the id is a uuid parameter.
        var sql = $"SELECT 1 AS \"Value\" FROM \"{table}\" WHERE \"{column}\" = {{0}} FOR SHARE";
        var held = await dbContext.Database.SqlQueryRaw<int>(sql, useCaseId).ToListAsync(cancellationToken);
        if (held.Count > 0)
            _seen.Add(useCaseId);
        else if (_seen.Contains(useCaseId) || progress.Current.CaughtUp)
            throw new UseCaseDeletedException(useCaseId);
    }
}
