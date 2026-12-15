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

/// <summary>
/// One mapping from the uploaded mapping document whose target references were successfully
/// resolved against the consumed guidelines.
/// </summary>
/// <param name="SourceClassificationName">The source-side classification name from the mapping document.</param>
/// <param name="TargetClassificationIdentifier">The identifier of the guideline classification the mapping points at.</param>
/// <param name="TargetPropertyIdentifiers">
/// The mapped classification property identifiers, keyed by the Excel column header the value is
/// read from.
/// <para/>
/// Identifiers rather than names: the identifier is what every receiving service indexes the
/// guideline by, and what the InstanceService matches access rights against - a property name
/// never matches there. It also removes a resolution step, because the mapping document already
/// names the target property by identifier.
/// </param>
/// <param name="SourceIdentifierParameter">
/// The Excel column header whose value identifies one instance of
/// <paramref name="TargetClassificationIdentifier"/>, taken verbatim from the mapping document. Never empty:
/// a mapping without one cannot be upserted and is rejected while resolving.
/// <para/>
/// Unlike every other reference here this one is not resolved against the guideline, and must not
/// be: an identifying column exists to identify rows, not to describe the thing, so it usually has
/// no counterpart in the guideline at all.
/// </param>
public sealed record ResolvedClassificationMapping(
    string SourceClassificationName,
    string TargetClassificationIdentifier,
    IReadOnlyDictionary<string, string> TargetPropertyIdentifiers,
    string SourceIdentifierParameter);

/// <summary>
/// The result of resolving an uploaded mapping document against the consumed guidelines.
/// </summary>
/// <param name="Mappings">The mappings that fully resolved and will be applied to every Excel row.</param>
/// <param name="UnresolvedReferences">
/// References that could not be resolved, one message per reference. Reported back on the upload
/// response rather than swallowed: an unresolved target means the affected columns are silently
/// missing from the import, which is exactly the kind of failure that otherwise only surfaces once
/// the data is already in the graph.
/// </param>
public sealed record ResolvedMappingDocument(
    IReadOnlyList<ResolvedClassificationMapping> Mappings,
    IReadOnlyList<string> UnresolvedReferences)
{
    /// <summary>The same references by mapping and column, for showing each where it belongs.</summary>
    public IReadOnlyList<MappingIssue> Issues { get; init; } = [];
}
