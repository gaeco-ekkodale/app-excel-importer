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
/// Interface for reading the mapping document uploaded alongside the Excel file.
/// </summary>
public interface IMappingFileService
{
    /// <summary>
    /// Parses an uploaded mapping document (<c>.mapping</c>).
    /// </summary>
    /// <param name="file">The uploaded mapping document.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="ArgumentNullException">The file is null.</exception>
    /// <exception cref="ArgumentException">The file is empty.</exception>
    /// <exception cref="InvalidOperationException">The content is not a readable mapping document.</exception>
    /// <remarks>
    /// The mapping document replaces the guideline file that used to be uploaded here: its mappings
    /// reference their targets by guideline ID, version and identifier, which are resolved against the
    /// guidelines consumed from the GuidelineService.
    /// </remarks>
    Task<IMappingDocument> ParseMappingDocumentAsync(IFormFile file);

    /// <summary>Parses a mapping document kept from an earlier upload.</summary>
    /// <param name="content">The document as it was uploaded.</param>
    /// <exception cref="InvalidOperationException">The content is not a readable mapping document.</exception>
    IMappingDocument ParseMappingDocument(byte[] content);
}
