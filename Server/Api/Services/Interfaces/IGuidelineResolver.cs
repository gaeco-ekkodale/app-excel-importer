// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Services.Interfaces;

/// <summary>
/// Resolves the target references of a mapping document against the consumed guidelines. A
/// mapping addresses a guideline by its domain identifier and version, a classification by its
/// identifier and a classification property by its identifier within that classification.
/// </summary>
/// <remarks>
/// All comparisons are exact and ordinal. Only the classification's own classification properties
/// are searched, not those of its parents.
/// </remarks>
public interface IGuidelineResolver
{
    /// <summary>
    /// Looks up a classification.
    /// </summary>
    /// <param name="domainIdentifier">The domain identifier of the guideline.</param>
    /// <param name="domainVersion">The domain version of the guideline.</param>
    /// <param name="classificationIdentifier">The classification identifier.</param>
    /// <returns>The classification identifier, or <c>null</c> if no such classification is held.</returns>
    string? ResolveClassification(string? domainIdentifier, string? domainVersion, string? classificationIdentifier);

    /// <summary>
    /// Looks up a classification property.
    /// </summary>
    /// <param name="domainIdentifier">The domain identifier of the guideline.</param>
    /// <param name="domainVersion">The domain version of the guideline.</param>
    /// <param name="classificationIdentifier">The classification identifier.</param>
    /// <param name="classificationPropertyIdentifier">The classification property identifier.</param>
    /// <param name="propertyIdentifier">
    /// The identifier of the property assigned to it - the key its values are stored under - or
    /// <c>null</c> if it has none.
    /// </param>
    /// <returns>Whether the classification property exists.</returns>
    bool TryResolveProperty(
        string? domainIdentifier,
        string? domainVersion,
        string? classificationIdentifier,
        string? classificationPropertyIdentifier,
        out string? propertyIdentifier);
}
