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

/// <summary>
/// <see cref="IGuidelineResolver"/> over what <see cref="GuidelineSource"/> loaded for one mapping
/// document: one entry per domain identifier and version, each mapping classification identifiers
/// to their classification properties (classification property identifier to property identifier).
/// </summary>
/// <param name="guidelines">The guidelines, keyed by domain identifier and version.</param>
public sealed class GuidelineResolver(
    IReadOnlyDictionary<(string DomainIdentifier, string DomainVersion), IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>> guidelines)
    : IGuidelineResolver
{
    /// <summary>Resolves nothing.</summary>
    public static readonly GuidelineResolver Empty = new(
        new Dictionary<(string, string), IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>>());

    /// <inheritdoc />
    public string? ResolveClassification(string? domainIdentifier, string? domainVersion, string? classificationIdentifier) =>
        FindClassification(domainIdentifier, domainVersion, classificationIdentifier) is null
            ? null
            : classificationIdentifier;

    /// <inheritdoc />
    public bool TryResolveProperty(
        string? domainIdentifier,
        string? domainVersion,
        string? classificationIdentifier,
        string? classificationPropertyIdentifier,
        out string? propertyIdentifier)
    {
        propertyIdentifier = null;

        if (string.IsNullOrEmpty(classificationPropertyIdentifier))
            return false;

        var properties = FindClassification(domainIdentifier, domainVersion, classificationIdentifier);
        return properties is not null && properties.TryGetValue(classificationPropertyIdentifier, out propertyIdentifier);
    }

    private IReadOnlyDictionary<string, string?>? FindClassification(
        string? domainIdentifier, string? domainVersion, string? classificationIdentifier)
    {
        if (string.IsNullOrEmpty(domainIdentifier) || string.IsNullOrEmpty(domainVersion)
            || string.IsNullOrEmpty(classificationIdentifier))
            return null;

        if (!guidelines.TryGetValue((domainIdentifier, domainVersion), out var classifications)
            || !classifications.TryGetValue(classificationIdentifier, out var properties))
            return null;

        return properties;
    }
}
