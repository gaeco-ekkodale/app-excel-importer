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

/// <summary>
/// Derives the relations of a <see cref="GraphDataModel"/> from the ontology.
/// </summary>
public interface IGraphProcessingService
{
    /// <summary>
    /// Builds the relations the ontology permits between the nodes created from one Excel row.
    /// </summary>
    /// <param name="nodes">The <see cref="Node"/> objects created from a single Excel row.</param>
    /// <param name="rules">The relations the ontologies allow between the classifications of the import.</param>
    /// <returns>One relation per permitted pairing, referencing the nodes by their identity.</returns>
    /// <remarks>
    /// For each node this checks which rules start at its classification and creates a relation
    /// whenever a node of an object classification is among the same row's nodes; with several
    /// such nodes, the first one. A node is never related to itself. The rules give each pair of
    /// classifications one direction; a pair the ontologies allow both ways equally comes in the
    /// ordinal order of the classifications until <see cref="Services.CollapsedImport.OrientWholes"/>
    /// turns it.
    /// </remarks>
    List<NodeRelation> GenerateRelationsFromMetadata(List<Node> nodes, RelationRules rules);
}
