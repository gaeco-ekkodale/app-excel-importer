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

namespace Gaeco.ExcelImporter.Api.Services.Interfaces;

/// <summary>
/// Interface for processing Excel files.
/// </summary>
public interface IExcelProcessingService
{
    /// <summary>
    /// Processes an uploaded Excel file (.xlsx) and extracts its data rows.
    /// </summary>
    /// <param name="file">The Excel file to process. Must be a valid .xlsx spreadsheet whose first row holds the column headers and whose further rows hold the data.</param>
    /// <returns>
    /// A collection of <see cref="ImportRow"/> objects, one per data row. The Data dictionary of each row holds its cell values keyed by column header.
    /// The rows are read from the file while the collection is enumerated, so only the workbook itself is checked before this returns.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown if the file is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the file is not a valid Excel file or is empty.</exception>
    /// <exception cref="InvalidOperationException">Thrown if the Excel file structure is invalid or cannot be processed (e.g., missing worksheet, header, or data rows).</exception>
    /// <exception cref="FileFormatException">Thrown if a part of the file is damaged or unpacks to too much, by the enumeration for the worksheet.</exception>
    /// <remarks>
    /// The reader is deliberately ignorant of what a row means - that is decided by the mapping
    /// document further down the pipeline. It:
    /// 1. Validates the file type and content
    /// 2. Reads the first worksheet using OpenXML
    /// 3. Uses the header row to determine the keys
    /// 4. Parses each data row into an ImportRow, keyed by those headers
    /// 5. Skips rows whose cells are all empty
    /// </remarks>
    /// <param name="sheetName">The worksheet to read, by name and without regard to case; the first when none.</param>
    Task<IEnumerable<ImportRow>> ProcessExcelFileAsync(IFormFile file, string? sheetName = null);

    /// <summary>The names of the worksheets of an uploaded Excel file, in their order.</summary>
    /// <param name="file">The Excel file.</param>
    /// <exception cref="ArgumentException">Thrown if the file is not a valid Excel file or is empty.</exception>
    /// <exception cref="FileFormatException">Thrown if the workbook part is damaged or unpacks to too much.</exception>
    IReadOnlyList<string> GetSheetNames(IFormFile file);
}