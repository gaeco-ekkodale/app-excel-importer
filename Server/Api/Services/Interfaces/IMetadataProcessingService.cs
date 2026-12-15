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

namespace Gaeco.ExcelImporter.Api.Services.Interfaces;

using global::Guideline.Model.Mapping.Model;

/// <summary>
/// Interface for turning the rows of an uploaded Excel file into metadata nodes.
/// </summary>
public interface IMetadataProcessingService
{
    /// <summary>
    /// Resolves every mapping of the uploaded mapping document against the guidelines the importer
    /// has consumed, producing the lookup structure used to build metadata nodes.
    /// </summary>
    /// <param name="mappingDocument">
    /// The uploaded mapping document. Its mappings reference their target classification and
    /// properties by guideline ID, guideline version and identifier rather than by object reference.
    /// </param>
    /// <param name="resolver">Resolver over the guidelines the mapping document targets.</param>
    /// <returns>
    /// The mappings that fully resolved, together with a message per reference that did not. A
    /// document whose references all fail resolves to an empty mapping list; the caller decides
    /// whether that is an error, since only it knows whether the referenced guideline is merely not
    /// consumed yet.
    /// </returns>
    ResolvedMappingDocument ResolveMappings(IMappingDocument mappingDocument, IGuidelineResolver resolver);

    /// <summary>
    /// Generates the metadata nodes for a single Excel row using the resolved mappings.
    /// </summary>
    /// <param name="importRow">One data row of the uploaded Excel file, holding its cell values keyed by column header.</param>
    /// <param name="resolvedMappings">The mappings as produced by <see cref="ResolveMappings"/>.</param>
    /// <returns>
    /// A list of <see cref="Node"/> objects, each a classification instance created from this row. Each node carries the identifier read from the mapping's identifying column, the target classification and the mapped property values.</returns>
    /// <remarks>
    /// A mapping whose identifying column is empty in this row produces no node either - without an
    /// identifier the receiver could not tell such rows apart.
    /// <para/>
    /// Mappings that match no populated column of this row produce no node, so a row is not
    /// padded with empty instances.
    /// </remarks>
    List<Node> GenerateMetadataNodes(ImportRow importRow, ResolvedMappingDocument resolvedMappings);
}
