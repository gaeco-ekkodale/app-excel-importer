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

using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.Guideline.Projection;
using global::Guideline.Model.Mapping.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// <see cref="IGuidelineSource"/> over the guideline projection's tables (<see cref="IGuidelineQueries"/>).
/// </summary>
/// <remarks>
/// A mapping document addresses a guideline by its domain identifier and version, which the
/// projection's catalog has no lookup for, so the tables are queried directly. Three queries per
/// import, limited to the referenced guidelines and classifications; a large guideline is never
/// loaded as a whole.
/// </remarks>
public class GuidelineSource(IGuidelineQueries queries, ILogger<GuidelineSource> logger) : IGuidelineSource
{
    /// <inheritdoc />
    public Task<bool> HasGuidelinesAsync(CancellationToken cancellationToken = default) =>
        queries.Guidelines.AnyAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IGuidelineResolver> CreateResolverAsync(
        IMappingDocument mappingDocument, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mappingDocument);

        var targets = mappingDocument.Mappings
            .Select(mapping => mapping.ClassificationMap)
            .Where(map => !string.IsNullOrEmpty(map.TargetGuidelineId) && !string.IsNullOrEmpty(map.TargetGuidelineVersion)
                          && !string.IsNullOrEmpty(map.TargetClassificationIdentifier))
            .ToList();

        var referencedVersions = targets
            .Select(map => (map.TargetGuidelineId, map.TargetGuidelineVersion))
            .ToHashSet();
        var domainIdentifiers = referencedVersions.Select(version => version.TargetGuidelineId).Distinct().ToList();
        var classificationIdentifiers = targets.Select(map => map.TargetClassificationIdentifier).Distinct().ToList();

        var headers = await queries.Guidelines
            .Where(guideline => domainIdentifiers.Contains(guideline.DomainIdentifier!))
            .Select(guideline => new { guideline.GuidelineId, guideline.DomainIdentifier, guideline.DomainVersion, guideline.UpdatedAt })
            .ToListAsync(cancellationToken);

        // A guideline re-uploaded under a new GuidelineService ID keeps its domain identifier and
        // version, so two guidelines can claim the same mapping target. The most recently updated
        // one wins.
        var guidelineIdByVersion = new Dictionary<(string, string), Guid>();
        foreach (var group in headers
                     .Where(header => referencedVersions.Contains((header.DomainIdentifier!, header.DomainVersion!)))
                     .GroupBy(header => (header.DomainIdentifier!, header.DomainVersion!)))
        {
            if (group.Count() > 1)
            {
                logger.LogWarning(
                    "{Count} guidelines share domain {DomainIdentifier} version {DomainVersion}; using the most recently updated one",
                    group.Count(), group.Key.Item1, group.Key.Item2);
            }

            guidelineIdByVersion[group.Key] = group
                .OrderByDescending(header => header.UpdatedAt)
                .ThenBy(header => header.GuidelineId)
                .First().GuidelineId;
        }

        if (guidelineIdByVersion.Count == 0)
            return GuidelineResolver.Empty;

        var guidelineIds = guidelineIdByVersion.Values.ToList();

        // A classification without a single classification property is a mapping target all the
        // same, so classifications are read on their own.
        var classifications = await queries.Classifications
            .Where(classification => guidelineIds.Contains(classification.GuidelineId)
                                     && classificationIdentifiers.Contains(classification.Identifier))
            .Select(classification => new { classification.GuidelineId, classification.Identifier })
            .ToListAsync(cancellationToken);

        var properties = await queries.ClassificationProperties
            .Where(property => guidelineIds.Contains(property.GuidelineId)
                               && classificationIdentifiers.Contains(property.ClassificationIdentifier))
            .OrderBy(property => property.Position)
            .Select(property => new { property.GuidelineId, property.ClassificationIdentifier, property.Identifier, property.PropertyIdentifier })
            .ToListAsync(cancellationToken);

        var propertiesByClassification = classifications.ToDictionary(
            classification => (classification.GuidelineId, classification.Identifier),
            _ => new Dictionary<string, string?>(StringComparer.Ordinal));

        // In guideline order, so of several classification properties sharing an identifier the
        // first is kept. Those without an identifier cannot be named by a mapping.
        foreach (var property in properties)
        {
            if (!string.IsNullOrEmpty(property.Identifier)
                && propertiesByClassification.TryGetValue((property.GuidelineId, property.ClassificationIdentifier), out var byIdentifier))
            {
                byIdentifier.TryAdd(property.Identifier, property.PropertyIdentifier);
            }
        }

        return new GuidelineResolver(guidelineIdByVersion.ToDictionary(
            entry => entry.Key,
            entry => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>)propertiesByClassification
                .Where(classification => classification.Key.GuidelineId == entry.Value)
                .ToDictionary(
                    classification => classification.Key.Identifier,
                    classification => (IReadOnlyDictionary<string, string?>)classification.Value,
                    StringComparer.Ordinal)));
    }
}
