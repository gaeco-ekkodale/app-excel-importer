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

using System.Text.Json;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>A node as one spreadsheet last sent it.</summary>
/// <param name="NodeId">Its GUID.</param>
/// <param name="ClassificationIdentifier">Its classification.</param>
/// <param name="SourceId">The value of its identifying column.</param>
/// <param name="ValuesJson">Its values, as stored (see <see cref="NodeValues"/>).</param>
public readonly record struct SentNodeRow(Guid NodeId, string ClassificationIdentifier, string SourceId, string ValuesJson)
{
    /// <summary>Its spreadsheet identity.</summary>
    public SourceNodeKey Key => new(ClassificationIdentifier, SourceId);
}

/// <summary>What one spreadsheet last sent, counted.</summary>
/// <param name="NodesByClassification">The nodes, per classification.</param>
/// <param name="RelationCount">The relations.</param>
public sealed record SentSummary(IReadOnlyDictionary<string, int> NodesByClassification, int RelationCount)
{
    /// <summary>The nodes.</summary>
    public int NodeCount => NodesByClassification.Values.Sum();
}

/// <summary>
/// A batch as the client sees it: in the upload response, the list and <c>api/import/batches/{batchId}</c>.
/// </summary>
/// <param name="BatchId">The batch.</param>
/// <param name="ImportSourceId">The spreadsheet.</param>
/// <param name="UseCaseId">The use case.</param>
/// <param name="Kind">One of <see cref="ImportBatchKind"/>.</param>
/// <param name="Status">One of <see cref="ImportBatchStatus"/>.</param>
/// <param name="FileName">The name of the file.</param>
/// <param name="Reasons">Why sending it failed, or why its outcome is unknown.</param>
/// <param name="StartedAt">When it was started.</param>
/// <param name="ClosedAt">When it was committed, or failed, or its outcome became unknown.</param>
public sealed record BatchReport(
    Guid BatchId,
    Guid ImportSourceId,
    Guid UseCaseId,
    string Kind,
    string Status,
    string FileName,
    IReadOnlyList<string> Reasons,
    DateTimeOffset StartedAt,
    DateTimeOffset? ClosedAt)
{
    /// <summary>The status of <paramref name="batch"/>.</summary>
    public static BatchReport Of(ImportBatch batch) =>
        new(batch.Id, batch.ImportSourceId, batch.UseCaseId, batch.Kind, batch.Status, batch.FileName,
            batch.Reasons, batch.StartedAt, batch.ClosedAt);
}

/// <summary>
/// The batches sent for the spreadsheets, and what each spreadsheet last sent.
/// </summary>
/// <remarks>
/// Whether the event router applied a batch is shown in the router, not here: the importer gets no
/// answer from it. What a spreadsheet last sent is what its next check is compared with. It is
/// read as a stream and never held as a whole: a large spreadsheet sent hundreds of thousands of rows.
/// </remarks>
public interface IImportBatchService
{
    /// <summary>The nodes the spreadsheet last sent, read one at a time.</summary>
    IAsyncEnumerable<SentNodeRow> SentNodesAsync(Guid importSourceId);

    /// <summary>The relations the spreadsheet last sent, read one at a time.</summary>
    IAsyncEnumerable<RelationKey> SentRelationsAsync(Guid importSourceId);

    /// <summary>What the spreadsheet last sent, counted in the database.</summary>
    Task<SentSummary> SummarizeSentAsync(Guid importSourceId, CancellationToken cancellationToken = default);

    /// <summary>Whether anything of the spreadsheet may have reached the router: any batch that did not fail.</summary>
    Task<bool> MayHaveReachedRouterAsync(Guid importSourceId, CancellationToken cancellationToken = default);

    /// <summary>Records a batch as <see cref="ImportBatchStatus.Sending"/>.</summary>
    Task StartAsync(ImportBatch batch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a batch <see cref="ImportBatchStatus.Sent"/>; for a delivery, <paramref name="delivered"/>
    /// becomes what the spreadsheet last sent.
    /// </summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="delivered">The nodes and relations of the file, with their GUIDs; none for a removal.</param>
    /// <param name="keepMissing">Keeps what the spreadsheet sent before and the file no longer has, as the batch sent it again.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<BatchReport> CompleteAsync(
        Guid batchId, CollapsedImport? delivered, bool keepMissing = false, CancellationToken cancellationToken = default);

    /// <summary>Marks a batch whose transaction was aborted <see cref="ImportBatchStatus.Failed"/>.</summary>
    Task<BatchReport?> FailAsync(Guid batchId, string reason, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a batch whose commit was neither confirmed nor aborted <see cref="ImportBatchStatus.Unknown"/>.
    /// What the spreadsheet last sent stays as it was.
    /// </summary>
    Task<BatchReport?> MarkUnknownAsync(Guid batchId, string reason, CancellationToken cancellationToken = default);

    /// <summary>A batch, if known.</summary>
    Task<BatchReport?> FindAsync(Guid batchId, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IImportBatchService"/> over the importer's database.</summary>
/// <remarks>With a <see cref="UseCaseGuard"/>, a batch is started and completed only while its use case exists.</remarks>
public sealed class ImportBatchService(
    ExcelImporterDbContext dbContext,
    ILogger<ImportBatchService> logger,
    UseCaseGuard? useCaseGuard = null) : IImportBatchService
{
    /// <summary>How many rows are written per statement.</summary>
    private const int ChunkSize = 5_000;

    /// <inheritdoc />
    public IAsyncEnumerable<SentNodeRow> SentNodesAsync(Guid importSourceId) =>
        dbContext.SentNodes
            .AsNoTracking()
            .Where(node => node.ImportSourceId == importSourceId)
            .Select(node => new SentNodeRow(node.NodeId, node.ClassificationIdentifier, node.SourceId, node.ValuesJson))
            .AsAsyncEnumerable();

    /// <inheritdoc />
    public IAsyncEnumerable<RelationKey> SentRelationsAsync(Guid importSourceId) =>
        dbContext.SentRelations
            .AsNoTracking()
            .Where(relation => relation.ImportSourceId == importSourceId)
            .Select(relation => new RelationKey(relation.SubjectNodeId, relation.PropertyUri, relation.ObjectNodeId))
            .AsAsyncEnumerable();

    /// <inheritdoc />
    public async Task<SentSummary> SummarizeSentAsync(Guid importSourceId, CancellationToken cancellationToken = default)
    {
        var nodes = await dbContext.SentNodes
            .Where(node => node.ImportSourceId == importSourceId)
            .GroupBy(node => node.ClassificationIdentifier)
            .Select(group => new { Classification = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Classification, group => group.Count, StringComparer.Ordinal, cancellationToken);
        var relations = await dbContext.SentRelations.CountAsync(
            relation => relation.ImportSourceId == importSourceId, cancellationToken);

        return new SentSummary(nodes, relations);
    }

    /// <inheritdoc />
    public Task<bool> MayHaveReachedRouterAsync(Guid importSourceId, CancellationToken cancellationToken = default) =>
        dbContext.ImportBatches.AnyAsync(
            batch => batch.ImportSourceId == importSourceId && batch.Status != ImportBatchStatus.Failed,
            cancellationToken);

    /// <inheritdoc />
    public async Task StartAsync(ImportBatch batch, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (useCaseGuard is not null)
            await useCaseGuard.HoldAsync(batch.UseCaseId, cancellationToken);
        dbContext.ImportBatches.Add(batch);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        dbContext.Entry(batch).State = EntityState.Detached;
    }

    /// <inheritdoc />
    public async Task<BatchReport> CompleteAsync(
        Guid batchId, CollapsedImport? delivered, bool keepMissing = false, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Only the cleanup of a deleted use case removes a batch.
        var batch = await dbContext.ImportBatches.FirstOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken)
            ?? throw new UseCaseDeletedException(null);
        if (useCaseGuard is not null)
            await useCaseGuard.HoldAsync(batch.UseCaseId, cancellationToken);

        if (delivered is not null
            && await dbContext.ImportSources.AnyAsync(source => source.Id == batch.ImportSourceId, cancellationToken))
        {
            await Replace(batch.ImportSourceId, delivered, keepMissing, cancellationToken);
        }

        batch.Status = ImportBatchStatus.Sent;
        batch.ClosedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return BatchReport.Of(batch);
    }

    /// <inheritdoc />
    public Task<BatchReport?> FailAsync(Guid batchId, string reason, CancellationToken cancellationToken = default) =>
        CloseAsync(batchId, ImportBatchStatus.Failed, reason, cancellationToken);

    /// <inheritdoc />
    public Task<BatchReport?> MarkUnknownAsync(Guid batchId, string reason, CancellationToken cancellationToken = default) =>
        CloseAsync(batchId, ImportBatchStatus.Unknown, reason, cancellationToken);

    /// <summary>Closes a batch still sending with <paramref name="status"/> and the reason.</summary>
    private async Task<BatchReport?> CloseAsync(Guid batchId, string status, string reason, CancellationToken cancellationToken)
    {
        var batch = await dbContext.ImportBatches.FirstOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken);
        if (batch is null || batch.Status != ImportBatchStatus.Sending)
            return null;

        batch.Status = status;
        batch.Reasons = [reason];
        batch.ClosedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogWarning("Batch {BatchId} of import source {ImportSourceId} is {Status}: {Reason}",
            batch.Id, batch.ImportSourceId, status, reason);

        return BatchReport.Of(batch);
    }

    /// <inheritdoc />
    public async Task<BatchReport?> FindAsync(Guid batchId, CancellationToken cancellationToken = default)
    {
        var batch = await dbContext.ImportBatches.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken);
        return batch is null ? null : BatchReport.Of(batch);
    }

    /// <summary>
    /// Replaces what the spreadsheet last sent with <paramref name="delivered"/>; with
    /// <paramref name="keepMissing"/>, what the file no longer has stays.
    /// </summary>
    private async Task Replace(Guid sourceId, CollapsedImport delivered, bool keepMissing, CancellationToken cancellationToken)
    {
        if (keepMissing)
        {
            // Only the nodes the file has again are replaced; the relations are added to.
            foreach (var chunk in delivered.Nodes.Where(node => node.SentBefore).Select(node => node.NodeId).Chunk(ChunkSize))
            {
                await dbContext.SentNodes
                    .Where(node => node.ImportSourceId == sourceId && chunk.Contains(node.NodeId))
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }
        else
        {
            await dbContext.SentRelations.Where(relation => relation.ImportSourceId == sourceId).ExecuteDeleteAsync(cancellationToken);
            await dbContext.SentNodes.Where(node => node.ImportSourceId == sourceId).ExecuteDeleteAsync(cancellationToken);
        }

        // Made while they are written, so only one chunk of rows and value texts exists at once.
        var nodes = delivered.Nodes.Select(node => new SentNode
        {
            ImportSourceId = sourceId,
            NodeId = node.NodeId,
            ClassificationIdentifier = node.Key.ClassificationIdentifier,
            SourceId = node.Key.SourceId,
            ValuesJson = NodeValues.Serialize(node),
        });
        var relations = delivered.Relations.Select(relation => new SentRelation
        {
            ImportSourceId = sourceId,
            SubjectNodeId = delivered.Nodes[relation.Subject].NodeId,
            PropertyUri = relation.PropertyUri,
            ObjectNodeId = delivered.Nodes[relation.Object].NodeId,
        });

        await InsertSetBased(sourceId, nodes, relations, cancellationToken);
    }

    /// <summary>
    /// The rows as arrays, a chunk per statement: a large spreadsheet has hundreds of thousands,
    /// which tracked entities would take minutes over. A relation already stored (kept from the
    /// last file) stays as it is.
    /// </summary>
    private async Task InsertSetBased(
        Guid sourceId, IEnumerable<SentNode> nodes, IEnumerable<SentRelation> relations, CancellationToken cancellationToken)
    {
        foreach (var chunk in nodes.Chunk(ChunkSize))
        {
            await dbContext.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO sent_nodes ("ImportSourceId", "NodeId", "ClassificationIdentifier", "SourceId", "ValuesJson")
                SELECT @source, given.node, given.classification, given.source_id, given.payload
                FROM unnest(@nodes, @classifications, @sources, @payloads) AS given(node, classification, source_id, payload)
                """,
                [
                    new NpgsqlParameter("source", sourceId),
                    new NpgsqlParameter("nodes", chunk.Select(node => node.NodeId).ToArray()),
                    new NpgsqlParameter("classifications", chunk.Select(node => node.ClassificationIdentifier).ToArray()),
                    new NpgsqlParameter("sources", chunk.Select(node => node.SourceId).ToArray()),
                    new NpgsqlParameter("payloads", chunk.Select(node => node.ValuesJson).ToArray()),
                ],
                cancellationToken);
        }

        foreach (var chunk in relations.Chunk(ChunkSize))
        {
            await dbContext.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO sent_relations ("ImportSourceId", "SubjectNodeId", "PropertyUri", "ObjectNodeId")
                SELECT @source, given.subject, given.property, given.object
                FROM unnest(@subjects, @properties, @objects) AS given(subject, property, object)
                ON CONFLICT DO NOTHING
                """,
                [
                    new NpgsqlParameter("source", sourceId),
                    new NpgsqlParameter("subjects", chunk.Select(relation => relation.SubjectNodeId).ToArray()),
                    new NpgsqlParameter("properties", chunk.Select(relation => relation.PropertyUri).ToArray()),
                    new NpgsqlParameter("objects", chunk.Select(relation => relation.ObjectNodeId).ToArray()),
                ],
                cancellationToken);
        }
    }
}

/// <summary>The values of a node as the JSON object they are kept in.</summary>
public static class NodeValues
{
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    /// <summary>The values of a node as JSON, ordered by property, so the same values give the same text.</summary>
    public static string Serialize(ImportNode node)
    {
        var ordered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (property, value) in node.Values)
            ordered[property] = value;
        return JsonSerializer.Serialize(ordered);
    }

    /// <summary>The values as JSON, ordered by property, so the same values give the same text.</summary>
    public static string Serialize(IReadOnlyDictionary<string, string> values)
    {
        var ordered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (property, value) in values)
            ordered[property] = value;
        return JsonSerializer.Serialize(ordered);
    }

    /// <summary>The values of the JSON text.</summary>
    public static IReadOnlyDictionary<string, string> Deserialize(string? json) =>
        string.IsNullOrEmpty(json)
            ? None
            : JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? None;
}
