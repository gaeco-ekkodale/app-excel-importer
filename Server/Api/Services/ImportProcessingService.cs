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
using Gaeco.ExcelImporter.Api.Models.GraphData;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.Ontology.Projection;
using global::Guideline.Model.Mapping.Model;

namespace Gaeco.ExcelImporter.Api.Services;

public class ImportProcessingService : IImportProcessingService
{
    private readonly IGraphProcessingService _graphService;
    private readonly IMetadataProcessingService _metadataService;
    private readonly IOntologyCatalog _ontologyCatalog;

    /// <summary>
    /// Initializes a new instance of the ImportProcessingService class.
    /// </summary>
    public ImportProcessingService(
        IGraphProcessingService graphService,
        IMetadataProcessingService metadataService,
        IOntologyCatalog ontologyCatalog)
    {
        _graphService = graphService;
        _metadataService = metadataService;
        _ontologyCatalog = ontologyCatalog;
    }

    /// <inheritdoc />
    public async Task<ImportProcessingResult> ProcessGraphDataModelsAsync(
        IEnumerable<ImportRow> importRows,
        IMappingDocument mappingDocument,
        IGuidelineResolver resolver,
        CancellationToken cancellationToken = default,
        Func<string, string, bool>? mayWrite = null)
    {
        ArgumentNullException.ThrowIfNull(importRows);
        ArgumentNullException.ThrowIfNull(mappingDocument);
        ArgumentNullException.ThrowIfNull(resolver);

        var resolvedMappings = _metadataService.ResolveMappings(mappingDocument, resolver);
        if (mayWrite is not null)
            resolvedMappings = WithoutUnwritable(resolvedMappings, mayWrite);

        // Every node of the import has the target classification of one of the mappings, so these
        // are all the classifications the rules can concern.
        var classifications = resolvedMappings.Mappings
            .Select(mapping => mapping.TargetClassificationIdentifier)
            .ToHashSet(StringComparer.Ordinal);
        // A relation may be declared for a superclass, so the relations of those are read as well.
        var hierarchy = await _ontologyCatalog.GetClassHierarchyAsync(cancellationToken);
        var classesWithSuperClasses = classifications
            .Concat(classifications.SelectMany(hierarchy.GetSuperClasses))
            .ToHashSet(StringComparer.Ordinal);
        var rules = RelationRules.Build(
            await _ontologyCatalog.GetRelationsOfClassesAsync(classesWithSuperClasses, cancellationToken),
            classifications,
            hierarchy.GetSuperClasses);

        var import = new CollapsedImport();

        // Every row is keyed by the same header row, so the first one carries the full column set.
        IReadOnlyCollection<string> headers = [];
        var processedRowCount = 0;
        var withoutIdentifier = new int[resolvedMappings.Mappings.Count];

        // A single pass: the rows are read from the file as they are needed and merged into the
        // import at once, so no row and no per-row model is kept.
        foreach (var importRow in importRows)
        {
            if (processedRowCount == 0)
                headers = importRow.Data.Keys;

            processedRowCount++;

            for (var index = 0; index < withoutIdentifier.Length; index++)
            {
                var column = resolvedMappings.Mappings[index].SourceIdentifierParameter;
                if (!importRow.Data.TryGetValue(column, out var value) || string.IsNullOrWhiteSpace(value?.ToString()))
                    withoutIdentifier[index]++;
            }

            var rowNodes = _metadataService.GenerateMetadataNodes(importRow, resolvedMappings);

            // Rows that repeat a value collapse onto one node: the portfolio named in every row is
            // one instance, not one per row. Keyed by the node's identity, which is also how the
            // receiver matches it - so the same collapsing happens across imports, not just within
            // one.
            var deduplicatedNodes = rowNodes
                .GroupBy(node => (node.ClassificationIdentifier, node.Id))
                .Select(group => group.Last())
                .ToList();

            // A row that matched no mapping produces no nodes at all, and is not counted as imported.
            if (deduplicatedNodes.Count == 0)
                continue;

            import.Add(deduplicatedNodes, _graphService.GenerateRelationsFromMetadata(deduplicatedNodes, rules));
        }

        var unoriented = import.OrientWholes(rules);

        var columns = new HashSet<string>(headers, StringComparer.OrdinalIgnoreCase);
        var issues = resolvedMappings.Issues
            .Concat(FindMissingIdentifierColumns(headers, resolvedMappings))
            .Concat(FindMissingColumns(headers, resolvedMappings))
            .Concat(unoriented.Select(relations => UnclearDirection(relations, resolvedMappings)))
            .ToList();
        var unresolvedReferences = resolvedMappings.UnresolvedReferences
            .Concat(issues.Skip(resolvedMappings.Issues.Count).Select(issue => issue.Message))
            .ToList();

        var statistics = resolvedMappings.Mappings
            .Select((mapping, index) => new MappingStatistics(
                mapping.SourceClassificationName,
                mapping.TargetClassificationIdentifier,
                mapping.SourceIdentifierParameter,
                mapping.TargetPropertyIdentifiers.Count,
                mapping.TargetPropertyIdentifiers.Keys.Count(columns.Contains),
                withoutIdentifier[index]))
            .ToList();

        return new ImportProcessingResult(import, unresolvedReferences, processedRowCount) { Issues = issues, Mappings = statistics };
    }

    /// <summary>
    /// Reports identifying columns a mapping declares that the uploaded file does not have.
    /// </summary>
    /// <remarks>
    /// The identifying column is the one reference in a mapping document that is not resolved
    /// against a guideline, so a typo in it cannot be caught at resolution time - it would only
    /// surface as rows that never match an existing instance, long after the data is in the graph.
    /// Comparing it against the actual headers is the only check available, and it is worth doing
    /// once per import rather than per row.
    /// </remarks>
    private static IEnumerable<MappingIssue> FindMissingIdentifierColumns(
        IReadOnlyCollection<string> headers,
        ResolvedMappingDocument resolvedMappings)
    {
        var columns = new HashSet<string>(headers, StringComparer.OrdinalIgnoreCase);

        return resolvedMappings.Mappings
            .Where(mapping => mapping.SourceIdentifierParameter.Length > 0
                              && !columns.Contains(mapping.SourceIdentifierParameter))
            .Select(mapping => new MappingIssue(
                MappingIssueKind.IdentifierColumnMissing,
                mapping.SourceClassificationName,
                $"Identifying column '{mapping.SourceIdentifierParameter}' of source classification " +
                $"'{mapping.SourceClassificationName}' is not a column of the uploaded file.",
                mapping.SourceIdentifierParameter,
                ColumnNames.Closest(mapping.SourceIdentifierParameter, headers)));
    }

    /// <summary>
    /// Leaves out the columns whose property the caller may not write, and the mappings of which
    /// they may write nothing, each reported where it belongs.
    /// </summary>
    private static ResolvedMappingDocument WithoutUnwritable(
        ResolvedMappingDocument resolvedMappings, Func<string, string, bool> mayWrite)
    {
        var mappings = new List<ResolvedClassificationMapping>();
        var issues = new List<MappingIssue>();

        foreach (var mapping in resolvedMappings.Mappings)
        {
            var classification = mapping.TargetClassificationIdentifier;
            var writable = mapping.TargetPropertyIdentifiers
                .Where(entry => mayWrite(classification, entry.Value))
                .ToDictionary(entry => entry.Key, entry => entry.Value);

            if (writable.Count == 0)
            {
                issues.Add(new MappingIssue(
                    MappingIssueKind.NoWriteRightOnClassification,
                    mapping.SourceClassificationName,
                    $"You may not write any property of classification '{classification}' in this use case, so nothing " +
                    $"of source classification '{mapping.SourceClassificationName}' is imported."));
                continue;
            }

            foreach (var (column, property) in mapping.TargetPropertyIdentifiers.Where(entry => !writable.ContainsKey(entry.Key)))
            {
                issues.Add(new MappingIssue(
                    MappingIssueKind.NoWriteRight,
                    mapping.SourceClassificationName,
                    $"You may not write property '{property}' of classification '{classification}' in this use case, " +
                    $"so column '{column}' is not imported.",
                    column));
            }

            mappings.Add(writable.Count == mapping.TargetPropertyIdentifiers.Count ? mapping : mapping with { TargetPropertyIdentifiers = writable });
        }

        return new ResolvedMappingDocument(mappings, [.. resolvedMappings.UnresolvedReferences, .. issues.Select(issue => issue.Message)])
        {
            Issues = [.. resolvedMappings.Issues, .. issues],
        };
    }

    /// <summary>
    /// Reports relations left out because the ontologies allow them both ways and the rows do not
    /// tell which end is the whole. Concerns the mapping that comes first of the two classifications.
    /// </summary>
    private static MappingIssue UnclearDirection(UnorientedRelations relations, ResolvedMappingDocument resolvedMappings)
    {
        var source = resolvedMappings.Mappings
            .FirstOrDefault(mapping => mapping.TargetClassificationIdentifier == relations.First
                                       || mapping.TargetClassificationIdentifier == relations.Second)
            ?.SourceClassificationName ?? relations.First;
        var reason = relations.Several
            ? "instances of both relate to several of the other"
            : "every instance of either relates to just one of the other";

        return new MappingIssue(
            MappingIssueKind.RelationDirectionUnclear,
            source,
            $"{relations.Count} relation(s) '{relations.PropertyUri}' between classifications '{relations.First}' and " +
            $"'{relations.Second}' are not imported: the ontologies allow them both ways, and the file does not tell " +
            $"which is the whole - {reason}.");
    }

    /// <summary>
    /// Reports columns a mapping reads a property from that the uploaded file does not have.
    /// </summary>
    /// <remarks>
    /// Not an error: the rest of the row is imported, and the property is left as it is. But a
    /// misspelled column would otherwise leave the property empty in every instance without a word.
    /// </remarks>
    private static IEnumerable<MappingIssue> FindMissingColumns(
        IReadOnlyCollection<string> headers,
        ResolvedMappingDocument resolvedMappings)
    {
        if (headers.Count == 0)
            yield break;

        var columns = new HashSet<string>(headers, StringComparer.OrdinalIgnoreCase);

        foreach (var mapping in resolvedMappings.Mappings)
        {
            foreach (var column in mapping.TargetPropertyIdentifiers.Keys.Where(column => !columns.Contains(column)))
            {
                yield return new MappingIssue(
                    MappingIssueKind.ColumnMissing,
                    mapping.SourceClassificationName,
                    $"Column '{column}' of source classification '{mapping.SourceClassificationName}' is not a " +
                    "column of the uploaded file; its property is left as it is.",
                    column,
                    ColumnNames.Closest(column, headers));
            }
        }
    }
}
