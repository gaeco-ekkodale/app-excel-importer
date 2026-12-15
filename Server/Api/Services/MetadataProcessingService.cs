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

namespace Gaeco.ExcelImporter.Api.Services;

using global::Guideline.Model.Mapping.Enums;
using global::Guideline.Model.Mapping.Model;

/// <summary>
/// Service for turning the rows of an uploaded Excel file into metadata nodes.
/// </summary>
public class MetadataProcessingService(ILogger<MetadataProcessingService> logger) : IMetadataProcessingService
{
    /// <inheritdoc />
    public ResolvedMappingDocument ResolveMappings(IMappingDocument mappingDocument, IGuidelineResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(mappingDocument);
        ArgumentNullException.ThrowIfNull(resolver);

        var resolved = new List<ResolvedClassificationMapping>();
        var unresolved = new List<string>();
        var issues = new List<MappingIssue>();

        foreach (var mapping in mappingDocument.Mappings)
        {
            var classificationMap = mapping.ClassificationMap;
            var source = classificationMap.SourceClassificationName ?? string.Empty;

            void Report(MappingIssueKind kind, string message, string? column = null)
            {
                unresolved.Add(message);
                issues.Add(new MappingIssue(kind, source, message, column));
            }

            // Mappings are not filtered by SourceApplication: the document is uploaded for this
            // specific import, so everything in it is meant to be applied. A non-Excel entry is
            // still worth pointing out, because it usually means the wrong document was picked.
            if (mapping.SourceApplication is not (SourceSystems.Excel or SourceSystems.None))
            {
                logger.LogWarning(
                    "Mapping {MappingId} declares source application {SourceApplication}, not Excel. It is applied anyway.",
                    mapping.ID, mapping.SourceApplication);
            }

            var classificationIdentifier = resolver.ResolveClassification(
                classificationMap.TargetGuidelineId,
                classificationMap.TargetGuidelineVersion,
                classificationMap.TargetClassificationIdentifier);

            if (classificationIdentifier is null)
            {
                Report(
                    MappingIssueKind.ClassificationNotFound,
                    $"Classification '{classificationMap.TargetClassificationIdentifier}' of guideline " +
                    $"'{classificationMap.TargetGuidelineId}' version '{classificationMap.TargetGuidelineVersion}' " +
                    $"(source classification '{classificationMap.SourceClassificationName}') could not be resolved.");
                continue;
            }

            var properties = ResolveProperties(mapping, classificationMap, resolver, (kind, message, column) => Report(kind, message, column));
            if (properties.Count == 0)
            {
                Report(
                    MappingIssueKind.NoPropertyResolved,
                    $"Mapping for source classification '{classificationMap.SourceClassificationName}' resolved to " +
                    $"classification '{classificationIdentifier}', but none of its parameter mappings resolved.");
                continue;
            }

            // Taken verbatim, not resolved: the identifying column names a row, not a guideline
            // element. Whether it exists in the uploaded file is checked against the actual headers
            // once those are known.
            var identifierParameter = classificationMap.SourceIdentifierParameter?.Trim() ?? string.Empty;

            if (identifierParameter.Length == 0)
            {
                // Rejected rather than imported anyway: without an identifier every import would
                // create a second set of instances, which is exactly what nobody would notice.
                Report(
                    MappingIssueKind.NoIdentifierColumn,
                    $"Mapping for source classification '{classificationMap.SourceClassificationName}' " +
                    $"(classification '{classificationIdentifier}') declares no identifying column, so its " +
                    "rows cannot be matched to existing instances. Set SourceIdentifierParameter in the mapping document.");
                continue;
            }

            resolved.Add(new ResolvedClassificationMapping(
                classificationMap.SourceClassificationName, classificationIdentifier, properties, identifierParameter));
        }

        logger.LogInformation(
            "Resolved {ResolvedCount} of {TotalCount} mappings; {UnresolvedCount} reference(s) could not be resolved",
            resolved.Count, mappingDocument.Mappings.Count, unresolved.Count);

        return new ResolvedMappingDocument(resolved, unresolved) { Issues = issues };
    }

    /// <inheritdoc />
    public List<Node> GenerateMetadataNodes(ImportRow importRow, ResolvedMappingDocument resolvedMappings)
    {
        ArgumentNullException.ThrowIfNull(importRow);
        ArgumentNullException.ThrowIfNull(resolvedMappings);

        var nodes = new List<Node>();

        foreach (var mapping in resolvedMappings.Mappings)
        {
            var identifier = ReadCell(importRow, mapping.SourceIdentifierParameter);

            // Without a value in the identifying column this row has no identity for that
            // classification. Skipped rather than sent: every such row would carry the same empty
            // identifier, so the receiver would collapse them all into a single instance.
            if (string.IsNullOrWhiteSpace(identifier))
            {
                // Debug, not Warning: this fires once per row per mapping, so a single blank column
                // in a 50k-row file would emit 50k warnings (and export every one of them). The
                // import-wide version of this problem - a mapping naming a column the file does not
                // have at all - is reported once by FindMissingIdentifierColumns instead.
                logger.LogDebug(
                    "Row has no value in the identifying column '{IdentifierColumn}' of source classification " +
                    "'{SourceClassification}'. No node created for it.",
                    mapping.SourceIdentifierParameter, mapping.SourceClassificationName);
                continue;
            }

            var node = CreateNode(mapping, importRow, identifier);

            // No property was populated for this row, so the mapping matched nothing here.
            if (node.Properties.Count > 0)
                nodes.Add(node);
        }

        return nodes;
    }

    /// <summary>
    /// Reads one cell of a row as text, treating an absent column and an empty cell alike.
    /// </summary>
    private static string? ReadCell(ImportRow importRow, string column) =>
        importRow.Data.TryGetValue(column, out var raw) ? raw?.ToString() : null;

    /// <summary>
    /// Resolves the parameter mappings of a single mapping, collecting a message for every target
    /// property that does not exist in the resolved classification.
    /// </summary>
    /// <param name="mapping">The mapping whose parameter mappings are resolved.</param>
    /// <param name="classificationMap">The mapping's classification map, holding the guideline reference.</param>
    /// <param name="resolver">Resolver over the consumed guidelines.</param>
    /// <param name="report">Collects every unresolved reference, with its kind and column.</param>
    /// <returns>The resolved property identifiers, keyed by the Excel column header.</returns>
    private static Dictionary<string, string> ResolveProperties(
        IMapping mapping,
        IClassificationMapping classificationMap,
        IGuidelineResolver resolver,
        Action<MappingIssueKind, string, string?> report)
    {
        var properties = new Dictionary<string, string>();

        foreach (var parameterMapping in mapping.ParameterMappings)
        {
            var exists = resolver.TryResolveProperty(
                classificationMap.TargetGuidelineId,
                classificationMap.TargetGuidelineVersion,
                classificationMap.TargetClassificationIdentifier,
                parameterMapping.TargetPropertyIdentifier,
                out var targetIdentifier);

            if (!exists)
            {
                report(
                    MappingIssueKind.PropertyNotFound,
                    $"Property '{parameterMapping.TargetPropertyIdentifier}' of classification " +
                    $"'{classificationMap.TargetClassificationIdentifier}' (source parameter " +
                    $"'{parameterMapping.SourceParameter}') could not be resolved.",
                    parameterMapping.SourceParameter);
                continue;
            }

            // The identifier of the assigned property, not of the classification property the
            // mapping names. The two are usually the same string, but a property shared by several
            // classifications carries its own unnamespaced identifier - Address/Country is assigned
            // the property 'Country'. The receivers key both the stored values and the access
            // rights by the assigned property, so storing the classification property's identifier
            // would put exactly those shared properties out of reach.
            if (string.IsNullOrEmpty(targetIdentifier))
            {
                report(
                    MappingIssueKind.PropertyNotAssigned,
                    $"Property '{parameterMapping.TargetPropertyIdentifier}' of classification " +
                    $"'{classificationMap.TargetClassificationIdentifier}' (source parameter " +
                    $"'{parameterMapping.SourceParameter}') has no assigned property to store values under.",
                    parameterMapping.SourceParameter);
                continue;
            }

            properties[parameterMapping.SourceParameter] = targetIdentifier;
        }

        return properties;
    }

    /// <summary>
    /// Creates a <see cref="Node"/> for one resolved mapping, filling its properties from the
    /// row's data dictionary.
    /// </summary>
    /// <param name="mapping">The resolved mapping defining the node's class type and properties.</param>
    /// <param name="importRow">The <see cref="ImportRow"/> whose data is used to populate the node.</param>
    /// <returns>A node with a unique ID, the target class type and the mapped property values.</returns>
    /// <remarks>
    /// Columns that are absent or empty in this row are skipped rather than written as empty
    /// strings, so a node only carries properties the row actually supplied.
    /// </remarks>
    private static Node CreateNode(ResolvedClassificationMapping mapping, ImportRow importRow, string identifier)
    {
        var node = new Node
        {
            Id = identifier.Trim(),
            ClassificationIdentifier = mapping.TargetClassificationIdentifier,
            Properties = [],
        };

        foreach (var (sourceParameter, propertyIdentifier) in mapping.TargetPropertyIdentifiers)
        {
            var propertyValue = ReadCell(importRow, sourceParameter);
            if (string.IsNullOrWhiteSpace(propertyValue))
                continue;

            node.Properties[propertyIdentifier] = propertyValue;
        }

        return node;
    }
}
