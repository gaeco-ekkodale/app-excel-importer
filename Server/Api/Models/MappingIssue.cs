// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Models;

/// <summary>What part of a mapping could not be used.</summary>
public enum MappingIssueKind
{
    /// <summary>The classification is not in the guideline version the mapping names; nothing of the mapping is imported.</summary>
    ClassificationNotFound,

    /// <summary>None of the properties of the mapping resolved; nothing of the mapping is imported.</summary>
    NoPropertyResolved,

    /// <summary>The mapping names no identifying column; nothing of the mapping is imported.</summary>
    NoIdentifierColumn,

    /// <summary>A property is not in the classification; its column is not imported.</summary>
    PropertyNotFound,

    /// <summary>A property has no assigned property to store values under; its column is not imported.</summary>
    PropertyNotAssigned,

    /// <summary>The identifying column is not a column of the file; nothing of the mapping is imported.</summary>
    IdentifierColumnMissing,

    /// <summary>A column of the mapping is not a column of the file; its property stays empty.</summary>
    ColumnMissing,

    /// <summary>The caller may not write the property of a column; the column is not imported.</summary>
    NoWriteRight,

    /// <summary>The caller may write no property of the classification; nothing of the mapping is imported.</summary>
    NoWriteRightOnClassification,

    /// <summary>
    /// The ontologies allow the relation between two classifications both ways and the rows do not
    /// tell which is the whole; the relations between them are not imported.
    /// </summary>
    RelationDirectionUnclear,
}

/// <summary>
/// A part of a mapping that could not be used, by the mapping and column it concerns, so it can be
/// shown where it belongs rather than as one list of sentences.
/// </summary>
/// <param name="Kind">What went wrong.</param>
/// <param name="SourceClassification">The source classification of the mapping it concerns.</param>
/// <param name="Message">The sentence the upload response has always carried for it.</param>
/// <param name="Column">The column of the file it concerns, if one.</param>
/// <param name="ClosestColumn">For a column the file does not have, the column of the file most like it, if one is close.</param>
public sealed record MappingIssue(
    MappingIssueKind Kind,
    string SourceClassification,
    string Message,
    string? Column = null,
    string? ClosestColumn = null);
