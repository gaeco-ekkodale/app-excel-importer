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

using System.Runtime.CompilerServices;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.Graph.Contracts;

/// <summary>
/// What an import sent. The counts compare it with what the spreadsheet last sent; the batch carries
/// every node and relation regardless.
/// </summary>
/// <param name="NodeCount">Distinct nodes of the file, after rows that name the same thing were collapsed.</param>
/// <param name="RelationCount">Distinct relations between them.</param>
/// <param name="AddedNodeCount">Nodes the spreadsheet did not send before.</param>
/// <param name="UpdatedNodeCount">Nodes it sent before with other values.</param>
/// <param name="UnchangedNodeCount">Nodes it sent before with the same values.</param>
/// <param name="WithdrawnNodeCount">Nodes it sent before and the batch no longer has; the router withdraws them.</param>
/// <param name="AddedRelationCount">Relations the spreadsheet did not send before.</param>
/// <param name="WithdrawnRelationCount">Relations it sent before and the batch no longer has.</param>
/// <param name="UnchangedRelationCount">Relations it sent before and sends again.</param>
/// <param name="EventCount">The events of the batch, without <c>BatchCompleted</c>.</param>
/// <param name="Batch">The batch that went out.</param>
public sealed record ImportDeliveryResult(
    int NodeCount,
    int RelationCount,
    int AddedNodeCount,
    int UpdatedNodeCount,
    int UnchangedNodeCount,
    int WithdrawnNodeCount,
    int AddedRelationCount,
    int WithdrawnRelationCount,
    int UnchangedRelationCount,
    int EventCount,
    BatchReport? Batch);

/// <summary>
/// What an import would change, against what the spreadsheet last sent.
/// </summary>
/// <param name="Added">Nodes the spreadsheet did not send before; all of them for a new spreadsheet.</param>
/// <param name="Updated">Nodes it sent before whose values the file changes.</param>
/// <param name="RemovedCount">Nodes it sent before and the file no longer has, which the router would withdraw.</param>
/// <param name="Removed">The first <see cref="ImportDeliveryService.RemovedListed"/> of them.</param>
/// <param name="RelationsAdded">Relations it did not send before.</param>
/// <param name="RelationsRemoved">Relations it sent before and the file no longer gives.</param>
/// <param name="Unchanged">Nodes it sent before with the same values.</param>
public sealed record DeliveryPreview(
    int Added,
    int Updated,
    int RemovedCount,
    IReadOnlyList<SourceNodeKey> Removed,
    int RelationsAdded,
    int RelationsRemoved,
    int Unchanged);

/// <summary>
/// What removing a spreadsheet would withdraw.
/// </summary>
/// <param name="RemovedByClassification">The nodes it last sent, counted per classification.</param>
/// <param name="RelationsRemoved">The relations it last sent.</param>
public sealed record RemovalPreview(IReadOnlyDictionary<string, int> RemovedByClassification, int RelationsRemoved);

/// <summary>
/// What removing a spreadsheet sent.
/// </summary>
/// <param name="Batch">The empty batch that withdraws it; none when nothing of it can have reached the router.</param>
/// <param name="WithdrawnNodeCount">The nodes it last sent.</param>
public sealed record WithdrawalResult(BatchReport? Batch, int WithdrawnNodeCount);

/// <summary>
/// Turns what an import produced into the batches the event router takes.
/// </summary>
public interface IImportDeliveryService
{
    /// <summary>
    /// Sends the whole file as one snapshot batch: the router replaces everything the spreadsheet
    /// sent before with it. Throws when the batch failed; a batch whose outcome is unknown comes back
    /// with <see cref="ImportBatchStatus.Unknown"/>.
    /// </summary>
    /// <param name="useCaseId">The use case being imported into.</param>
    /// <param name="importSourceId">The spreadsheet these rows came from.</param>
    /// <param name="fileName">The name of the file, for the batch.</param>
    /// <param name="import">
    /// The distinct nodes and relations of the spreadsheet's rows, identified by their source values.
    /// Given their GUIDs here, and the values last sent of properties the caller may not write.
    /// </param>
    /// <param name="actor">Who triggered the import.</param>
    /// <param name="keepMissing">Sends again what the spreadsheet last sent and the file no longer has, so that it stays.</param>
    /// <param name="mayWrite">
    /// Whether the caller may write a property. The file has no values for the others; their
    /// values last sent are sent again, so that they stay.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<ImportDeliveryResult> DeliverAsync(
        Guid useCaseId,
        Guid importSourceId,
        string fileName,
        CollapsedImport import,
        ImportActor? actor = null,
        bool keepMissing = false,
        Func<string, string, bool>? mayWrite = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What delivering <paramref name="import"/> would change against what the spreadsheet last
    /// sent, without sending or recording anything: the check before an import.
    /// </summary>
    /// <param name="useCaseId">The use case it would go into.</param>
    /// <param name="importSourceId">The spreadsheet it would update; none for a new one.</param>
    /// <param name="import">The distinct nodes and relations of the file.</param>
    /// <param name="mayWrite">Whether the caller may write a property.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DeliveryPreview> PreviewAsync(
        Guid useCaseId,
        Guid? importSourceId,
        CollapsedImport import,
        Func<string, string, bool>? mayWrite = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Withdraws everything a spreadsheet sent, as a snapshot batch without events: the router
    /// replaces what the spreadsheet sent with nothing. Throws when the batch failed; a batch whose
    /// outcome is unknown comes back with <see cref="ImportBatchStatus.Unknown"/>.
    /// </summary>
    /// <param name="useCaseId">The use case it delivered into.</param>
    /// <param name="importSourceId">The spreadsheet being withdrawn.</param>
    /// <param name="fileName">Its file name, for the batch.</param>
    /// <param name="actor">Who triggered it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<WithdrawalResult> WithdrawAllAsync(
        Guid useCaseId,
        Guid importSourceId,
        string fileName,
        ImportActor? actor = null,
        CancellationToken cancellationToken = default);

    /// <summary>What <see cref="WithdrawAllAsync"/> would withdraw, without withdrawing anything.</summary>
    /// <param name="useCaseId">The use case it delivered into.</param>
    /// <param name="importSourceId">The spreadsheet that would be removed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<RemovalPreview> PreviewWithdrawAllAsync(
        Guid useCaseId, Guid importSourceId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The step between the mapping and the wire.
/// </summary>
/// <remarks>
/// Everything upstream of here works in spreadsheet terms - a row, a column, the value that names
/// the row. Everything downstream works in platform terms - a GUID, a classification identifier, a
/// property identifier. This is where the two meet, and it is the only place in the service that
/// knows both.
/// <para/>
/// Every delivery is one snapshot batch of the whole file in one Kafka transaction: a
/// <c>NodeUpserted</c> with all values per node, a <c>RelationUpserted</c> per relation, and
/// <c>BatchCompleted</c> last. The router replaces everything the spreadsheet sent before with it.
/// An empty cell is left out of <c>Values</c>, so the spreadsheet withdraws its value. What the
/// spreadsheet last sent is kept only for the check, for keeping missing rows and for the values of
/// properties the caller may not write; it is read from the database as a stream, compared row by
/// row and never held.
/// </remarks>
public class ImportDeliveryService(
    IImportIdentityService identityService,
    IImportBatchService batches,
    IGraphEventProducer producer,
    GraphEventSendProgressTracker progress,
    ILogger<ImportDeliveryService> logger) : IImportDeliveryService
{
    /// <summary>How many of the nodes a check would withdraw it names; the rest are counted.</summary>
    public const int RemovedListed = 50;

    /// <summary>
    /// The <c>Source</c> of a spreadsheet's events: its id. The router keeps it as the effective
    /// source <c>excel-importer/{id}</c>.
    /// </summary>
    public static string SourceOf(Guid importSourceId) => importSourceId.ToString("D");

    /// <inheritdoc />
    public async Task<ImportDeliveryResult> DeliverAsync(
        Guid useCaseId,
        Guid importSourceId,
        string fileName,
        CollapsedImport import,
        ImportActor? actor = null,
        bool keepMissing = false,
        Func<string, string, bool>? mayWrite = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(import);

        var comparison = await CompareAsync(importSourceId, import, mayWrite, cancellationToken);

        await AssignIdentitiesAsync(import, cancellationToken);

        // With keepMissing, what the file no longer has is sent again as it was last sent.
        var nodeCount = import.Nodes.Count + (keepMissing ? comparison.Removed : 0);
        var relationCount = import.Relations.Count + (keepMissing ? comparison.RelationsRemoved : 0);

        var batch = NewBatch(useCaseId, importSourceId, fileName, ImportBatchKind.Delivery, actor);
        var events = new BatchEvents(batch, actor);
        var (report, sent) = await SendBatchAsync(
            batch,
            nodeCount + relationCount,
            events,
            Contents(events, importSourceId, import, keepMissing ? comparison : null, cancellationToken),
            import,
            keepMissing,
            cancellationToken);

        if (report.Status == ImportBatchStatus.Sent)
        {
            logger.LogInformation(
                "Import source {ImportSourceId}: sent {NodeCount} node(s) and {RelationCount} relation(s) in batch {BatchId}; " +
                "against the last delivery {Added} new, {Updated} changed, {Unchanged} unchanged and {Removed} no longer sent.",
                importSourceId, nodeCount, relationCount, batch.Id,
                comparison.Added, comparison.Updated, comparison.Unchanged, comparison.Removed);
        }

        // Kept nodes and relations count as sent again unchanged, as they were before.
        return keepMissing
            ? new ImportDeliveryResult(
                import.Nodes.Count,
                import.Relations.Count,
                comparison.Added,
                comparison.Updated,
                comparison.Unchanged + comparison.Removed,
                0,
                comparison.RelationsAdded,
                0,
                comparison.RelationsUnchanged + comparison.RelationsRemoved,
                sent,
                report)
            : new ImportDeliveryResult(
                import.Nodes.Count,
                import.Relations.Count,
                comparison.Added,
                comparison.Updated,
                comparison.Unchanged,
                comparison.Removed,
                comparison.RelationsAdded,
                comparison.RelationsRemoved,
                comparison.RelationsUnchanged,
                sent,
                report);
    }

    /// <inheritdoc />
    public async Task<DeliveryPreview> PreviewAsync(
        Guid useCaseId,
        Guid? importSourceId,
        CollapsedImport import,
        Func<string, string, bool>? mayWrite = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(import);

        var comparison = await CompareAsync(importSourceId, import, mayWrite, cancellationToken);

        return new DeliveryPreview(
            comparison.Added,
            comparison.Updated,
            comparison.Removed,
            comparison.RemovedListed,
            comparison.RelationsAdded,
            comparison.RelationsRemoved,
            comparison.Unchanged);
    }

    /// <inheritdoc />
    public async Task<WithdrawalResult> WithdrawAllAsync(
        Guid useCaseId,
        Guid importSourceId,
        string fileName,
        ImportActor? actor = null,
        CancellationToken cancellationToken = default)
    {

        // Nothing of it can be in the graph, e.g. its only upload failed: nothing to withdraw.
        if (!await batches.MayHaveReachedRouterAsync(importSourceId, cancellationToken))
            return new WithdrawalResult(null, 0);

        var sent = await batches.SummarizeSentAsync(importSourceId, cancellationToken);
        var batch = NewBatch(useCaseId, importSourceId, fileName, ImportBatchKind.Withdrawal, actor);
        var (report, _) = await SendBatchAsync(
            batch, 0, new BatchEvents(batch, actor), AsyncEnumerable.Empty<InboxEvent>(), null, false, cancellationToken);

        if (report.Status == ImportBatchStatus.Sent)
        {
            logger.LogInformation(
                "Withdrew import source {ImportSourceId} with its {NodeCount} node(s) and {RelationCount} relation(s) in the empty batch {BatchId}.",
                importSourceId, sent.NodeCount, sent.RelationCount, batch.Id);
        }

        return new WithdrawalResult(report, sent.NodeCount);
    }

    /// <inheritdoc />
    public async Task<RemovalPreview> PreviewWithdrawAllAsync(
        Guid useCaseId, Guid importSourceId, CancellationToken cancellationToken = default)
    {
        var sent = await batches.SummarizeSentAsync(importSourceId, cancellationToken);
        return new RemovalPreview(sent.NodesByClassification, sent.RelationCount);
    }

    /// <summary>
    /// GUIDs for the nodes the spreadsheet did not send before; the rest have theirs. A method of
    /// its own, so that the keys and GUIDs it looks up are let go of before the batch is sent.
    /// </summary>
    private async Task AssignIdentitiesAsync(CollapsedImport import, CancellationToken cancellationToken)
    {
        var unknown = import.Nodes.Where(node => !node.SentBefore).Select(node => node.Key).ToList();
        if (unknown.Count == 0)
            return;

        var identities = await identityService.AssignIdentities(unknown, cancellationToken);
        foreach (var node in import.Nodes.Where(node => !node.SentBefore))
            node.NodeId = identities[node.Key];
    }

    /// <summary>
    /// Compares the file with what the spreadsheet last sent, a node and a relation at a time. A
    /// node it sent before gets its GUID back and keeps the values last sent of properties the
    /// caller may not write, as the file has none for them.
    /// </summary>
    private async Task<Comparison> CompareAsync(
        Guid? importSourceId,
        CollapsedImport import,
        Func<string, string, bool>? mayWrite,
        CancellationToken cancellationToken)
    {
        var comparison = new Comparison();

        if (importSourceId is { } sourceId)
        {
            await foreach (var sent in batches.SentNodesAsync(sourceId).WithCancellation(cancellationToken))
            {
                if (!import.TryGetPosition(sent.Key, out var position))
                {
                    if (comparison.RemovedListed.Count < RemovedListed)
                        comparison.RemovedListed.Add(sent.Key);
                    comparison.Removed++;
                    continue;
                }

                var node = import.Nodes[position];
                node.NodeId = sent.NodeId;
                node.SentBefore = true;
                comparison.Positions[sent.NodeId] = position;

                var before = NodeValues.Deserialize(sent.ValuesJson);
                if (mayWrite is not null)
                {
                    foreach (var (property, value) in before)
                    {
                        if (!node.TryGetValue(property, out _) && !mayWrite(node.Key.ClassificationIdentifier, property))
                            node.Set(property, value);
                    }
                }

                if (node.HasValues(before))
                    comparison.Unchanged++;
                else
                    comparison.Updated++;
            }

            await foreach (var sent in batches.SentRelationsAsync(sourceId).WithCancellation(cancellationToken))
            {
                if (comparison.Has(import, sent))
                    comparison.RelationsUnchanged++;
                else
                    comparison.RelationsRemoved++;
            }
        }

        comparison.Added = import.Nodes.Count - comparison.Updated - comparison.Unchanged;
        comparison.RelationsAdded = import.Relations.Count - comparison.RelationsUnchanged;
        return comparison;
    }

    /// <summary>
    /// Records the batch as sending, then sends it in one Kafka transaction. A batch whose
    /// transaction was aborted is marked failed and thrown: nothing of it reaches the router. A batch
    /// whose commit was not confirmed is marked <see cref="ImportBatchStatus.Unknown"/> and returned,
    /// and what the spreadsheet last sent stays: sending it again settles it.
    /// </summary>
    /// <param name="eventCount">The events to send, for the progress.</param>
    /// <param name="delivered">What becomes the spreadsheet's last delivery once sent; none for a removal.</param>
    /// <returns>The batch, and the events sent without <c>BatchCompleted</c>.</returns>
    private async Task<(BatchReport Report, int Sent)> SendBatchAsync(
        ImportBatch batch,
        int eventCount,
        BatchEvents events,
        IAsyncEnumerable<InboxEvent> contents,
        CollapsedImport? delivered,
        bool keepMissing,
        CancellationToken cancellationToken)
    {
        await batches.StartAsync(batch, cancellationToken);

        int sent;
        using (var send = progress.Begin(batch.ImportSourceId, eventCount + 1L))
        {
            try
            {
                sent = await producer.SendBatchAsync(contents, events.Completed(), send, cancellationToken);
            }
            catch (BatchOutcomeUnknownException exception)
            {
                return (await MarkUnknownAsync(batch, exception), exception.Sent);
            }
            catch (Exception exception)
            {
                await FailAsync(batch, exception);
                throw;
            }
        }

        return (await batches.CompleteAsync(batch.Id, delivered, keepMissing, CancellationToken.None), sent);
    }

    /// <summary>Records why a batch failed; a failure to record it is only logged.</summary>
    private async Task FailAsync(ImportBatch batch, Exception cause)
    {
        try
        {
            await batches.FailAsync(batch.Id, $"Sending the batch failed: {cause.Message}", CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not mark batch {BatchId} as failed.", batch.Id);
        }
    }

    /// <summary>
    /// Records that the outcome of a batch is unknown, with what the user can do about it. A failure
    /// to record it is only logged; the batch is reported as unknown regardless.
    /// </summary>
    private async Task<BatchReport> MarkUnknownAsync(ImportBatch batch, BatchOutcomeUnknownException cause)
    {
        var reason = batch.Kind == ImportBatchKind.Withdrawal
            ? $"It is not known whether the removal reached the event router ({cause.Message}). Remove the spreadsheet again."
            : $"It is not known whether this import reached the event router ({cause.Message}). Import the file again; importing the same file twice does no harm.";

        try
        {
            if (await batches.MarkUnknownAsync(batch.Id, reason, CancellationToken.None) is { } report)
                return report;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not mark batch {BatchId} as unknown.", batch.Id);
        }

        return BatchReport.Of(batch) with { Status = ImportBatchStatus.Unknown, Reasons = [reason], ClosedAt = DateTimeOffset.UtcNow };
    }

    private static ImportBatch NewBatch(
        Guid useCaseId, Guid importSourceId, string fileName, string kind, ImportActor? actor) =>
        new()
        {
            Id = Guid.NewGuid(),
            ImportSourceId = importSourceId,
            UseCaseId = useCaseId,
            Kind = kind,
            Status = ImportBatchStatus.Sending,
            FileName = fileName,
            Actor = actor?.Sub,
            StartedAt = DateTimeOffset.UtcNow,
        };

    /// <summary>
    /// The events of a delivery, made one at a time as the producer takes them: the nodes of the
    /// file, then with <paramref name="kept"/> those it no longer has, then the relations likewise.
    /// What is sent again is read from the database once more rather than kept since the comparison.
    /// </summary>
    private async IAsyncEnumerable<InboxEvent> Contents(
        BatchEvents events,
        Guid importSourceId,
        CollapsedImport import,
        Comparison? kept,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var node in import.Nodes)
            yield return events.NodeUpserted(node.NodeId, node.Key.ClassificationIdentifier, node.ToDictionary());

        if (kept is not null)
        {
            await foreach (var sent in batches.SentNodesAsync(importSourceId).WithCancellation(cancellationToken))
            {
                if (!import.TryGetPosition(sent.Key, out _))
                {
                    yield return events.NodeUpserted(
                        sent.NodeId,
                        sent.ClassificationIdentifier,
                        NodeValues.Deserialize(sent.ValuesJson).ToDictionary(entry => entry.Key, entry => (string?)entry.Value, StringComparer.Ordinal));
                }
            }
        }

        foreach (var relation in import.Relations)
        {
            yield return events.RelationUpserted(new RelationKey(
                import.Nodes[relation.Subject].NodeId, relation.PropertyUri, import.Nodes[relation.Object].NodeId));
        }

        if (kept is not null)
        {
            await foreach (var sent in batches.SentRelationsAsync(importSourceId).WithCancellation(cancellationToken))
            {
                if (!kept.Has(import, sent))
                    yield return events.RelationUpserted(sent);
            }
        }
    }

    /// <summary>How a delivery compares with the last one of the spreadsheet: for the counts shown, not for what is sent.</summary>
    private sealed class Comparison
    {
        public int Added { get; set; }
        public int Updated { get; set; }
        public int Unchanged { get; set; }

        /// <summary>Nodes sent before that the file no longer has.</summary>
        public int Removed { get; set; }

        /// <summary>The first <see cref="RemovedListed"/> of them.</summary>
        public List<SourceNodeKey> RemovedListed { get; } = [];

        public int RelationsAdded { get; set; }
        public int RelationsRemoved { get; set; }
        public int RelationsUnchanged { get; set; }

        /// <summary>The position in the import of every node sent before, by its GUID.</summary>
        public Dictionary<Guid, int> Positions { get; } = [];

        /// <summary>Whether the import has a relation sent before.</summary>
        public bool Has(CollapsedImport import, RelationKey sent) =>
            Positions.TryGetValue(sent.SubjectNodeId, out var subject)
            && Positions.TryGetValue(sent.ObjectNodeId, out var target)
            && import.Contains(new ImportRelation(subject, sent.PropertyUri, target));
    }

    /// <summary>
    /// The inbox events of one snapshot batch, each with the fields every inbox body carries: the
    /// use case, the spreadsheet as <c>Source</c>, the user and the batch. No <c>BasedOn</c> and no
    /// <c>Status</c>: a snapshot states the source's full data.
    /// </summary>
    private sealed class BatchEvents(ImportBatch batch, ImportActor? actor)
    {
        private readonly Guid _useCaseId = batch.UseCaseId;
        private readonly string _batchId = batch.Id.ToString("D");
        private readonly string _source = SourceOf(batch.ImportSourceId);

        public NodeUpserted NodeUpserted(Guid nodeId, string classification, Dictionary<string, string?> values) =>
            new()
            {
                UseCaseId = _useCaseId,
                Source = _source,
                Actor = actor?.Sub,
                BatchId = _batchId,
                NodeId = nodeId.ToString("D"),
                Classification = classification,
                Values = values,
            };

        public RelationUpserted RelationUpserted(RelationKey relation) =>
            new()
            {
                UseCaseId = _useCaseId,
                Source = _source,
                Actor = actor?.Sub,
                BatchId = _batchId,
                Subject = relation.SubjectNodeId.ToString("D"),
                Predicate = relation.PropertyUri,
                Object = relation.ObjectNodeId.ToString("D"),
            };

        /// <summary>The last event of the batch.</summary>
        public BatchCompleted Completed() =>
            new()
            {
                UseCaseId = _useCaseId,
                Source = _source,
                Actor = actor?.Sub,
                BatchId = _batchId,
                Mode = BatchMode.Snapshot,
            };
    }
}
