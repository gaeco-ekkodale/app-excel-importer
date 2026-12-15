// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Domain.Models;

/// <summary>
/// One spreadsheet that feeds a use case - the unit an import replaces.
/// </summary>
/// <remarks>
/// The same shape the OntologyService uses for its files: the identity is a GUID this service
/// assigns, and the file name is an attribute of it. Uploading creates one; replacing keeps the ID
/// and may change the name. That is what lets two spreadsheets covering different parts of the same
/// portfolio live side by side under one mapping - neither of them is "the" import for the use
/// case, each is its own source.
/// <para/>
/// The spreadsheet itself is not kept. Nobody downloads an imported file back, and what this
/// service needs in order to import again is the record of what it last sent, not the
/// source it was delivered from. The mapping document is kept, so that an update needs only the new
/// file.
/// </remarks>
public class ImportSource
{
    /// <summary>The identity of this source. Assigned here, never taken from the upload.</summary>
    public Guid Id { get; set; }

    /// <summary>The use case its rows are imported into. Fixed when the source is created.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>
    /// The name of the file last uploaded for this source, including its extension. An attribute,
    /// not an identity: replacing the file may rename it.
    /// </summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The name of the mapping document last used, for diagnosing a surprising import.</summary>
    public string MappingFileName { get; set; } = string.Empty;

    /// <summary>
    /// The mapping document last used, as uploaded; an update without a mapping of its own uses
    /// it. None for a source imported before it was kept.
    /// </summary>
    public byte[]? MappingDocument { get; set; }

    /// <summary>The worksheet last read; an update without a sheet of its own reads it. None for the first.</summary>
    public string? SheetName { get; set; }

    /// <summary>When this source was first uploaded.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When its file was last replaced.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// The GUID a node is known by, for the name a spreadsheet gives it.
/// </summary>
/// <remarks>
/// This is the mapping table the target architecture leaves with the source domain: the platform
/// knows nodes only by GUID, and what a node is called in a spreadsheet is this service's business
/// alone. Without this table a second import would create a second set of nodes.
/// <para/>
/// Keyed by the source identity across the whole importer, not per <see cref="ImportSource"/> or
/// use case. Two spreadsheets that both mention building B-1 mean the same building, so they
/// resolve to the same GUID, whichever use case they are imported into: the graph is one, and a use
/// case is only a view of it. Kept once assigned, also when a use case is deleted: the event router
/// archives a node no source asserts any more, and a row that comes back restores it under the same
/// GUID.
/// </remarks>
public class NodeIdentity
{
    /// <summary>Surrogate key. The identity is the classification and source identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The classification of the node.</summary>
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// The value of the column the mapping declares as <c>SourceIdentifierParameter</c> for this
    /// classification - the building number, the address line, whatever names the row.
    /// </summary>
    public string SourceId { get; set; } = string.Empty;

    /// <summary>
    /// The platform-wide GUID this node is known by everywhere else. Assigned on first contact and
    /// never changed afterwards.
    /// </summary>
    public Guid NodeId { get; set; }
}

/// <summary>
/// A node as one spreadsheet last sent it in full: that the spreadsheet has it, and with which
/// values.
/// </summary>
/// <remarks>
/// Every upload sends the whole file; this is only what the check compares the next file with,
/// what an update keeps when it keeps missing rows, and where the values of properties the caller
/// may not write come from.
/// </remarks>
public class SentNode
{
    /// <summary>The spreadsheet.</summary>
    public Guid ImportSourceId { get; set; }

    /// <summary>The <see cref="NodeIdentity.NodeId"/> of the node.</summary>
    public Guid NodeId { get; set; }

    /// <summary>The classification of the node.</summary>
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The value of its identifying column.</summary>
    public string SourceId { get; set; } = string.Empty;

    /// <summary>
    /// The value of every property, as a JSON object from property identifier to value. One row per
    /// node rather than per property: a large spreadsheet has ten to twenty times more values than
    /// nodes.
    /// </summary>
    public string ValuesJson { get; set; } = "{}";
}

/// <summary>A relation one spreadsheet last sent.</summary>
public class SentRelation
{
    /// <summary>The spreadsheet.</summary>
    public Guid ImportSourceId { get; set; }

    /// <summary>The <see cref="NodeIdentity.NodeId"/> of the node it starts at.</summary>
    public Guid SubjectNodeId { get; set; }

    /// <summary>The ontology object property it expresses.</summary>
    public string PropertyUri { get; set; } = string.Empty;

    /// <summary>The <see cref="NodeIdentity.NodeId"/> of the node it points at.</summary>
    public Guid ObjectNodeId { get; set; }
}

/// <summary>
/// One batch sent to the event router: the delivery of a spreadsheet, or its removal. One batch is
/// one Kafka transaction.
/// </summary>
/// <remarks>
/// Not tied to the spreadsheet by a foreign key, so that the batch of a removal outlives the
/// spreadsheet it removed. Whether the router applied it is shown in the router, not here.
/// </remarks>
public class ImportBatch
{
    /// <summary>The batch ID, the <c>BatchId</c> of its events. New for every attempt.</summary>
    public Guid Id { get; set; }

    /// <summary>The spreadsheet.</summary>
    public Guid ImportSourceId { get; set; }

    /// <summary>The use case.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>One of <see cref="ImportBatchKind"/>.</summary>
    public string Kind { get; set; } = ImportBatchKind.Delivery;

    /// <summary>One of <see cref="ImportBatchStatus"/>.</summary>
    public string Status { get; set; } = ImportBatchStatus.Sending;

    /// <summary>The name of the file, for display.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The <c>sub</c> of the user who started it.</summary>
    public string? Actor { get; set; }

    /// <summary>Why sending it failed, or why its outcome is unknown.</summary>
    public List<string> Reasons { get; set; } = [];

    /// <summary>When it was started.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When it was committed, or failed, or its outcome became unknown.</summary>
    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>The values of <see cref="ImportBatch.Kind"/>.</summary>
public static class ImportBatchKind
{
    /// <summary>The upload or replacement of a spreadsheet: the whole file.</summary>
    public const string Delivery = "delivery";

    /// <summary>The removal of a spreadsheet: a batch without events.</summary>
    public const string Withdrawal = "withdrawal";
}

/// <summary>The values of <see cref="ImportBatch.Status"/>.</summary>
public static class ImportBatchStatus
{
    /// <summary>Its transaction is open and its events are going out.</summary>
    public const string Sending = "sending";

    /// <summary>Its transaction was committed, <c>BatchCompleted</c> last.</summary>
    public const string Sent = "sent";

    /// <summary>Its transaction was aborted; nothing of it reaches the router.</summary>
    public const string Failed = "failed";

    /// <summary>
    /// Its commit was requested and not confirmed, nor was an abort: it may reach the router or not.
    /// Sending the same snapshot again settles it.
    /// </summary>
    public const string Unknown = "unknown";
}
