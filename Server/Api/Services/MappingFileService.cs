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
using global::Guideline.Model.Mapping.IO;
using global::Guideline.Model.Mapping.Model;

/// <summary>
/// Service for reading the mapping document uploaded alongside the Excel file.
/// </summary>
public class MappingFileService : IMappingFileService
{
    /// <summary>
    /// Largest accepted mapping document. The whole file is read into a string before it is parsed,
    /// so without a bound of its own it would only be limited by the endpoint's request size - far
    /// more than a document naming a spreadsheet's columns ever needs.
    /// </summary>
    private const long MaxMappingBytes = 8L * 1024 * 1024;

    /// <inheritdoc />
    public async Task<IMappingDocument> ParseMappingDocumentAsync(IFormFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Length == 0)
            throw new ArgumentException("Uploaded mapping document is empty", nameof(file));

        if (file.Length > MaxMappingBytes)
            throw new ArgumentException(
                $"Uploaded mapping document is larger than the {MaxMappingBytes / (1024 * 1024)} MB limit.",
                nameof(file));

        using var stream = file.OpenReadStream();
        using var reader = new StreamReader(stream);
        var content = await reader.ReadToEndAsync();

        // GetMappingDocumentFromString throws on malformed content and on a document whose required
        // target identifiers were nulled out, which is what the endpoint reports as a bad request.
        return new MappingDocumentReaderWriter().GetMappingDocumentFromString(content);
    }

    /// <inheritdoc />
    public IMappingDocument ParseMappingDocument(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        using var reader = new StreamReader(new MemoryStream(content));
        return new MappingDocumentReaderWriter().GetMappingDocumentFromString(reader.ReadToEnd());
    }
}
