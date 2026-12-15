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

using System.Collections.Generic;

/// <summary>
/// One data row of the uploaded Excel file, keyed by the column headers of the first row.
/// </summary>
/// <remarks>
/// The importer makes no assumption about what a row represents - that is entirely decided by the
/// mapping document, which assigns the column headers to properties of a guideline classification.
/// </remarks>
public class ImportRow
{
    /// <summary>
    /// The row's cell values, keyed by the column header they were read under.
    /// </summary>
    public Dictionary<string, object> Data { get; set; } = new Dictionary<string, object>();
}
