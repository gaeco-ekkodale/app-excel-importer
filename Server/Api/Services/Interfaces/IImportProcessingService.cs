// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Models;
using global::Guideline.Model.Mapping.Model;

namespace Gaeco.ExcelImporter.Api.Services.Interfaces;

/// <summary>
/// The outcome of one import.
/// </summary>
/// <param name="Import">The distinct nodes and relations of the file, merged from its rows as they were read.</param>
/// <param name="UnresolvedReferences">
/// Mapping references that could not be resolved against the consumed guidelines. Surfaced on the
/// response so a partially applied mapping document is visible to whoever uploaded it.
/// </param>
/// <param name="ProcessedRowCount">How many data rows were read from the file, including those that produced no nodes.</param>
public sealed record ImportProcessingResult(
    CollapsedImport Import,
    IReadOnlyList<string> UnresolvedReferences,
    int ProcessedRowCount)
{
    /// <summary>The unresolved references by mapping and column.</summary>
    public IReadOnlyList<MappingIssue> Issues { get; init; } = [];

    /// <summary>What each mapping that resolved found in the file.</summary>
    public IReadOnlyList<MappingStatistics> Mappings { get; init; } = [];

    /// <summary>How many rows gave at least one node.</summary>
    public int ImportedRowCount => Import.RowCount;
}

/// <summary>
/// What one mapping that resolved found in the file.
/// </summary>
/// <param name="SourceClassification">The source classification of the mapping.</param>
/// <param name="ClassificationIdentifier">The classification its rows become.</param>
/// <param name="IdentifierColumn">The column identifying a row.</param>
/// <param name="ColumnCount">The columns whose property resolved.</param>
/// <param name="ColumnsFound">How many of those the file has.</param>
/// <param name="RowsWithoutIdentifier">Rows with a value somewhere but none in the identifying column, which give no instance.</param>
public sealed record MappingStatistics(
    string SourceClassification,
    string ClassificationIdentifier,
    string IdentifierColumn,
    int ColumnCount,
    int ColumnsFound,
    int RowsWithoutIdentifier);

/// <summary>
/// Interface for coordinating the import workflow.
/// </summary>
public interface IImportProcessingService
{
    /// <summary>
    /// Processes the rows of the uploaded Excel file against the uploaded mapping document into
    /// the distinct nodes and relations of the file.
    /// </summary>
    /// <param name="importRows">The data rows read from the Excel file. Enumerated once.</param>
    /// <param name="mappingDocument">The uploaded mapping document.</param>
    /// <param name="resolver">Resolver over the guidelines the importer has consumed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="mayWrite">
    /// Whether the caller may write a property of a classification; mappings and columns it may
    /// not write are left out. Everything when null.
    /// </param>
    /// <returns>
    /// The nodes and relations of all rows merged into one import, the mapping references that did
    /// not resolve, and what each mapping found in the file.
    /// </returns>
    /// <exception cref="ArgumentNullException">One of the required arguments is null.</exception>
    /// <remarks>
    /// This method coordinates the full workflow:
    /// 1. Resolves the mapping document against the consumed guidelines
    /// 2. Reads the relations the ontology projection allows between the mapped classifications, once
    /// 3. Generates the metadata nodes per row, reusing nodes that are identical across rows
    /// 4. Generates the relations between the nodes of each row
    /// 5. Turns the relations the ontologies allow both ways so the whole is the subject, as the rows
    ///    tell it, and leaves out and reports those whose whole the rows do not tell
    /// </remarks>
    Task<ImportProcessingResult> ProcessGraphDataModelsAsync(
        IEnumerable<ImportRow> importRows,
        IMappingDocument mappingDocument,
        IGuidelineResolver resolver,
        CancellationToken cancellationToken = default,
        Func<string, string, bool>? mayWrite = null);
}
