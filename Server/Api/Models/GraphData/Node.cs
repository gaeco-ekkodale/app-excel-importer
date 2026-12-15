// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Models.GraphData;

/// <summary>
/// One node of a <see cref="GraphDataModel"/>: an instance of a guideline classification with its
/// property values, built from one row of the uploaded Excel file.
/// </summary>
/// <remarks>
/// Wire contract shared with the InstanceService (<c>InstanceService.Models.Node</c>). Property
/// names must stay identical on both sides.
/// </remarks>
public class Node
{
    /// <summary>
    /// Identifier of the node within its classification and use case: the value of the column the
    /// mapping declares as <c>SourceIdentifierParameter</c> for this classification.
    /// </summary>
    /// <remarks>
    /// Stable across imports on purpose - it is what lets the receiver tell "the same row again"
    /// from "a new row", and therefore update instead of duplicating. It is not unique on its own:
    /// one column commonly identifies several classifications of the same row (a building and its
    /// address share the building's number), so it only identifies together with
    /// <see cref="ClassificationIdentifier"/> and the model's use case.
    /// </remarks>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// <c>Identifier</c> of the guideline classification this node is an instance of - for IBPDI
    /// data a datacat class URI such as <c>https://ibpdi.datacat.org/class/Building</c>.
    /// </summary>
    /// <remarks>
    /// The same value identifies the class in the ontology, which is how the receiver resolves both
    /// the classification and the relations allowed for it from what it already holds.
    /// </remarks>
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// The node's property values, keyed by the guideline property's <c>Identifier</c>.
    /// </summary>
    /// <remarks>
    /// Keyed by identifier rather than by property name: names are not unique across
    /// classifications and can be edited, whereas the identifier is what every service indexes the
    /// guideline by. It also removes a resolution step here - the mapping document already names
    /// the target property by identifier, so the name never has to be read at all.
    /// </remarks>
    public Dictionary<string, string> Properties { get; set; } = [];
}
