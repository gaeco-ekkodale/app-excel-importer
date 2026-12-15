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

using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// What identifies a node inside this importer: the classification it is an instance of, and the
/// value of the column the mapping declares as its identifying one.
/// </summary>
/// <param name="ClassificationIdentifier">The target classification of the mapping that produced it.</param>
/// <param name="SourceId">The value of the identifying column for that classification.</param>
/// <remarks>
/// Both parts are needed. One column commonly identifies several classifications of the same row -
/// a building and its address are both named by the building number - so the identifier alone names
/// two different things.
/// </remarks>
public readonly record struct SourceNodeKey(string ClassificationIdentifier, string SourceId);

/// <summary>
/// A relation between two nodes, in platform terms.
/// </summary>
/// <param name="SubjectNodeId">The GUID of the node it starts at.</param>
/// <param name="PropertyUri">The ontology object property it expresses.</param>
/// <param name="ObjectNodeId">The GUID of the node it points at.</param>
public readonly record struct RelationKey(Guid SubjectNodeId, string PropertyUri, Guid ObjectNodeId);

/// <summary>
/// Turns spreadsheet identities into the platform-wide GUIDs the graph knows nodes by.
/// </summary>
public interface IImportIdentityService
{
    /// <summary>
    /// Gives every key a GUID: the one it already has, whichever spreadsheet or use case named it
    /// first, or a new one on first contact.
    /// </summary>
    /// <param name="keys">The nodes about to be delivered.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The GUID for every key handed in.</returns>
    Task<IReadOnlyDictionary<SourceNodeKey, Guid>> AssignIdentities(
        IReadOnlyCollection<SourceNodeKey> keys,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The mapping table the target architecture leaves with the source domain.
/// </summary>
/// <remarks>
/// The platform standardises the identifier and nothing else: a node is a GUID everywhere outside
/// this service, and the fact that it is called B-1 in a spreadsheet lives here and only here. That
/// is deliberate - a central index of every source system's identifiers would make whoever holds it
/// the master data hub, and every new source system would write its ID scheme into the core.
/// <para/>
/// The cost of that choice is also real and sits here: this table is the only thing that knows
/// B-1 is node <c>0f3c5a41-...</c>. Lose it, and the next import creates a second building.
/// <para/>
/// Not held per use case: the graph is one and a use case is only a view of it, so the same
/// building imported into two use cases is one node. Hence also not guarded by
/// <see cref="UseCaseGuard"/>: no identity belongs to a use case that could be deleted meanwhile.
/// Imports that name the same nodes at the same time, into any use cases, meet at the unique index
/// and retry.
/// </remarks>
public class ImportIdentityService(
    ExcelImporterDbContext dbContext,
    ILogger<ImportIdentityService> logger) : IImportIdentityService
{
    /// <summary>
    /// How often an assignment is tried when a concurrent import keeps writing the same nodes.
    /// </summary>
    private const int MaxAssignAttempts = 3;

    /// <summary>The PostgreSQL error code for a unique constraint violation.</summary>
    private const string UniqueViolation = "23505";

    /// <summary>The PostgreSQL error code for a deadlock, which aborts one of the transactions.</summary>
    private const string DeadlockDetected = "40P01";

    /// <summary>How many identities are written per save.</summary>
    private const int SaveChunkSize = 5_000;

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<SourceNodeKey, Guid>> AssignIdentities(
        IReadOnlyCollection<SourceNodeKey> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Count == 0)
            return new Dictionary<SourceNodeKey, Guid>();

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await TryAssignIdentities(keys, cancellationToken);
            }
            catch (Exception exception) when (attempt < MaxAssignAttempts && IsConcurrentWrite(exception))
            {
                // Another import, into this or any other use case, created one of these nodes
                // between the read and the write, or holds rows this one waits for while it waits
                // for this one's: the chunks of both insert their rows in the order of their own
                // files. Starting over picks up its GUIDs instead of minting second ones.
                logger.LogInformation(
                    "A concurrent import created some of the same nodes; retrying (attempt {Attempt}).",
                    attempt);

                DetachIdentityRows();
            }
        }
    }

    /// <summary>Whether a save failed because another import wrote the same nodes at the same time.</summary>
    /// <remarks>
    /// The PostgreSQL error is looked for down the whole chain: a unique violation arrives inside a
    /// <see cref="DbUpdateException"/>, a deadlock, which Npgsql counts as transient, additionally
    /// inside the <see cref="InvalidOperationException"/> of its execution strategy.
    /// </remarks>
    internal static bool IsConcurrentWrite(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: UniqueViolation or DeadlockDetected })
                return true;
        }

        return false;
    }

    private async Task<IReadOnlyDictionary<SourceNodeKey, Guid>> TryAssignIdentities(
        IReadOnlyCollection<SourceNodeKey> keys,
        CancellationToken cancellationToken)
    {
        var assigned = new Dictionary<SourceNodeKey, Guid>(keys.Count);
        var created = 0;

        // Looked up a chunk at a time, per classification by the unique index, rather than loading
        // the whole table: that holds the nodes of every spreadsheet. New rows are saved with their
        // chunk and let go of, so the change tracker never holds the whole import. One transaction
        // around them keeps the assignment all or nothing.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        foreach (var chunk in keys.Distinct().Chunk(SaveChunkSize))
        {
            foreach (var classification in chunk.GroupBy(key => key.ClassificationIdentifier, StringComparer.Ordinal))
            {
                var sourceIds = classification.Select(key => key.SourceId).ToList();
                var known = await dbContext.NodeIdentities
                    .AsNoTracking()
                    .Where(identity => identity.ClassificationIdentifier == classification.Key
                                       && sourceIds.Contains(identity.SourceId))
                    .Select(identity => new { identity.SourceId, identity.NodeId })
                    .ToDictionaryAsync(identity => identity.SourceId, identity => identity.NodeId, StringComparer.Ordinal, cancellationToken);

                foreach (var key in classification)
                {
                    if (!known.TryGetValue(key.SourceId, out var nodeId))
                    {
                        // First contact with this row, so this importer is the one that names it.
                        // Nothing derives the GUID from the source identifier: a derived ID would
                        // silently collide with another system that happened to use the same scheme.
                        nodeId = Guid.NewGuid();
                        dbContext.NodeIdentities.Add(new NodeIdentity
                        {
                            Id = Guid.NewGuid(),
                            ClassificationIdentifier = key.ClassificationIdentifier,
                            SourceId = key.SourceId,
                            NodeId = nodeId,
                        });
                        created++;
                    }

                    assigned[key] = nodeId;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            DetachIdentityRows();
        }

        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Resolved {Total} node identities: {Created} new, {Existing} already known.",
            assigned.Count, created, assigned.Count - created);

        return assigned;
    }

    /// <summary>
    /// Drops the identity rows from the change tracker: after each save, so the tracker does not
    /// grow with the import, and after a failed assignment, so the retry starts from what the
    /// database holds rather than sending the same conflicting insert again.
    /// </summary>
    /// <remarks>
    /// Only these rows, not the whole tracker: the request may still hold other entities with
    /// changes of its own, such as the import source it updates once the delivery went out.
    /// </remarks>
    private void DetachIdentityRows()
    {
        var entries = dbContext.ChangeTracker.Entries<NodeIdentity>().ToList();

        foreach (var entry in entries)
            entry.State = EntityState.Detached;
    }
}
