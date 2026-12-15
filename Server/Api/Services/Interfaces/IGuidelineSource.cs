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

using global::Guideline.Model.Mapping.Model;

/// <summary>
/// What an import reads of the guideline projection (<c>Gaeco.Guideline.Projection</c>): whether a
/// guideline has been consumed at all, and a resolver over the guidelines a mapping document targets.
/// </summary>
public interface IGuidelineSource
{
    /// <summary>
    /// Whether the header of at least one guideline has been consumed. Without one, no mapping
    /// document can resolve.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<bool> HasGuidelinesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads, once per import, what <paramref name="mappingDocument"/> references: its target
    /// guidelines by domain identifier and version, their classifications and those classifications'
    /// classification properties. Of several guidelines with the same domain identifier and version,
    /// the most recently updated one is used.
    /// </summary>
    /// <param name="mappingDocument">The uploaded mapping document.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A resolver over the loaded snapshot.</returns>
    Task<IGuidelineResolver> CreateResolverAsync(IMappingDocument mappingDocument, CancellationToken cancellationToken = default);
}
