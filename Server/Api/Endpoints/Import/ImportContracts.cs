// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Endpoints.Import;

using Gaeco.ExcelImporter.Api.Services;

/// <summary>
/// What an import produced. Deliberately a summary rather than the events themselves: those are
/// addressed to the event router, and serializing a large import a second time into the HTTP
/// response only to have the browser count the entries wastes the bulk of the request.
/// </summary>
/// <remarks>
/// The counts are against what the spreadsheet last sent; the batch carries the whole file. Whether
/// the event router applied it is shown in the router.
/// </remarks>
/// <param name="ImportSourceId">The spreadsheet this import belongs to. Address it by this to replace the file later.</param>
/// <param name="FileName">The name the file was uploaded under.</param>
/// <param name="ProcessedRowCount">Number of data rows read from the uploaded file.</param>
/// <param name="ImportedRowCount">Number of those rows that produced any nodes. Rows the mapping matched nothing in are read but not imported, so this can be lower than <paramref name="ProcessedRowCount"/> - which is the only trace those rows leave.</param>
/// <param name="NodeCount">Distinct nodes of the file, after rows naming the same thing were collapsed. Lower than the imported row count whenever rows repeat a portfolio or an address.</param>
/// <param name="RelationCount">Distinct relations of the file between those nodes.</param>
/// <param name="WithdrawnNodeCount">Nodes this spreadsheet sent before and the batch no longer has: the router withdraws them.</param>
/// <param name="PublishedEventCount">The events of the batch, without <c>BatchCompleted</c>.</param>
/// <param name="UnresolvedReferences">Mapping references that could not be resolved. The import still succeeded without them.</param>
/// <param name="RemovedRelationCount">Relations this spreadsheet sent before and the batch no longer has: withdrawn.</param>
/// <param name="UnchangedNodeCount">Nodes the spreadsheet sent before with the same values.</param>
/// <param name="UnchangedRelationCount">Relations the spreadsheet sent before already.</param>
/// <param name="AddedNodeCount">Nodes the spreadsheet did not send before.</param>
/// <param name="UpdatedNodeCount">Nodes it sent before with changed or emptied cells.</param>
/// <param name="AddedRelationCount">Relations the spreadsheet did not send before.</param>
/// <param name="Batch">The batch sent to the event router.</param>
public sealed record ImportSummary(
    Guid ImportSourceId,
    string FileName,
    int ProcessedRowCount,
    int ImportedRowCount,
    int NodeCount,
    int RelationCount,
    int WithdrawnNodeCount,
    int PublishedEventCount,
    IReadOnlyList<string> UnresolvedReferences,
    int RemovedRelationCount,
    int UnchangedNodeCount,
    int UnchangedRelationCount,
    int AddedNodeCount,
    int UpdatedNodeCount,
    int AddedRelationCount,
    BatchReport? Batch);

/// <summary>
/// What an import of the files would do, worked out without changing anything, against what the
/// spreadsheet last sent.
/// </summary>
/// <param name="ProcessedRowCount">Data rows read from the file.</param>
/// <param name="ImportedRowCount">Rows that give at least one instance.</param>
/// <param name="Mappings">What each mapping that resolved finds in the file.</param>
/// <param name="Issues">The parts of the mapping that cannot be used, by mapping and column.</param>
/// <param name="AddedCount">Instances the spreadsheet did not bring in before; all of them for a new one.</param>
/// <param name="UpdatedCount">Instances it brought in before whose values the file changes.</param>
/// <param name="RemovedCount">Instances the updated spreadsheet brought in before and the file no longer has; withdrawn unless kept, as the batch replaces what the spreadsheet sent.</param>
/// <param name="RelationCount">Relations between the instances of the file.</param>
/// <param name="Removed">The first of the removed instances, by class and the value of their ID column.</param>
/// <param name="RelationsAddedCount">Relations the spreadsheet did not bring in before.</param>
/// <param name="RelationsRemovedCount">Relations it brought in before that the file no longer gives; withdrawn unless kept, as the batch replaces what the spreadsheet sent.</param>
/// <param name="Sheets">The worksheets of the file.</param>
/// <param name="Sheet">The worksheet read.</param>
/// <param name="MappingFileName">The mapping applied: the one uploaded, or the one kept from the last import.</param>
/// <param name="UnchangedCount">Instances it brought in before that the file gives with the same values; not counted as updated.</param>
public sealed record ImportCheck(
    int ProcessedRowCount,
    int ImportedRowCount,
    IReadOnlyList<CheckedMapping> Mappings,
    IReadOnlyList<CheckIssue> Issues,
    int AddedCount,
    int UpdatedCount,
    int RemovedCount,
    int RelationCount,
    IReadOnlyList<CheckedNode> Removed,
    int RelationsAddedCount,
    int RelationsRemovedCount,
    IReadOnlyList<string> Sheets,
    string Sheet,
    string MappingFileName,
    int UnchangedCount);

/// <summary>What one mapping finds in the file.</summary>
/// <param name="SourceClassification">The source classification of the mapping.</param>
/// <param name="ClassificationIdentifier">The classification its rows become.</param>
/// <param name="IdentifierColumn">The column identifying a row.</param>
/// <param name="ColumnCount">The columns of the mapping whose property resolved.</param>
/// <param name="ColumnsFound">How many of those the file has.</param>
/// <param name="InstanceCount">The distinct instances it gives.</param>
/// <param name="RowsWithoutIdentifier">Rows without a value in the identifying column, which give no instance of it.</param>
public sealed record CheckedMapping(
    string SourceClassification,
    string ClassificationIdentifier,
    string IdentifierColumn,
    int ColumnCount,
    int ColumnsFound,
    int InstanceCount,
    int RowsWithoutIdentifier);

/// <summary>A part of the mapping that cannot be used.</summary>
/// <param name="Kind">What went wrong, the name of a <see cref="Models.MappingIssueKind"/>.</param>
/// <param name="SourceClassification">The source classification of the mapping it concerns.</param>
/// <param name="Column">The column it concerns, if one.</param>
/// <param name="ClosestColumn">For a column the file does not have, the column of the file most like it, if one is close.</param>
/// <param name="Message">The sentence the import reports for it.</param>
public sealed record CheckIssue(string Kind, string SourceClassification, string? Column, string? ClosestColumn, string Message);

/// <summary>An instance, as the file names it.</summary>
/// <param name="ClassificationIdentifier">Its classification.</param>
/// <param name="SourceId">The value of its ID column.</param>
public sealed record CheckedNode(string ClassificationIdentifier, string SourceId);

/// <summary>
/// One spreadsheet feeding a use case.
/// </summary>
/// <param name="Id">Its identity. Stable across replacements, which is what makes it addressable.</param>
/// <param name="UseCaseId">The use case its rows are imported into.</param>
/// <param name="FileName">The name of the file last uploaded for it.</param>
/// <param name="MappingFileName">The mapping document last used.</param>
/// <param name="CreatedAt">When it was first uploaded.</param>
/// <param name="UpdatedAt">When its file was last replaced.</param>
/// <param name="HasMapping">Whether its mapping document is kept, so that an update needs only the new file.</param>
/// <param name="SheetName">The worksheet last read; an update reads it again if the file has it.</param>
/// <param name="NodeCount">The nodes it last sent.</param>
/// <param name="RelationCount">The relations it last sent.</param>
/// <param name="Batch">Its latest batch: sending, sent or failed.</param>
public sealed record ImportSourceSummary(
    Guid Id,
    string UseCaseId,
    string FileName,
    string MappingFileName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool HasMapping,
    string? SheetName,
    int NodeCount,
    int RelationCount,
    BatchReport? Batch);

/// <summary>
/// What removing a spreadsheet would withdraw, worked out without withdrawing anything.
/// </summary>
/// <remarks>
/// The event router archives a withdrawn node only when no other source asserts it any more.
/// </remarks>
/// <param name="ImportSourceId">The spreadsheet.</param>
/// <param name="FileName">What it is called.</param>
/// <param name="RemovedCount">Nodes it last sent, which it would withdraw.</param>
/// <param name="RemovedByClassification">Those nodes, counted per classification.</param>
/// <param name="RelationsRemovedCount">Relations it last sent, which it would withdraw.</param>
public sealed record RemovalCheck(
    Guid ImportSourceId,
    string FileName,
    int RemovedCount,
    IReadOnlyList<ClassificationCount> RemovedByClassification,
    int RelationsRemovedCount);

/// <summary>How many nodes of a classification.</summary>
/// <param name="ClassificationIdentifier">The classification.</param>
/// <param name="Count">How many.</param>
public sealed record ClassificationCount(string ClassificationIdentifier, int Count);

/// <summary>
/// What removing a spreadsheet sent.
/// </summary>
/// <param name="ImportSourceId">The spreadsheet.</param>
/// <param name="FileName">What it is called.</param>
/// <param name="WithdrawnNodeCount">How many nodes it withdraws.</param>
/// <param name="Batch">
/// The empty batch withdrawing it; the spreadsheet is removed once it is sent. None when nothing of
/// it had reached the event router; it was removed at once.
/// </param>
public sealed record WithdrawalSummary(Guid ImportSourceId, string FileName, int WithdrawnNodeCount, BatchReport? Batch);
