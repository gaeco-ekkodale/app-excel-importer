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
/// The change event sent to the other gaeco services: nodes, their values, and the relations
/// between them.
/// </summary>
/// <remarks>
/// Wire contract shared with the InstanceService (<c>InstanceService.Models.GraphDataModel</c>),
/// which deserializes this from the <c>*.gaecoImport</c> Kafka topic. Property names must stay
/// identical on both sides.
/// <para/>
/// It carries identifiers, not copies: every receiving service already holds the guidelines,
/// ontologies, access rights and use cases, so a node names its classification and a relation names
/// its ontology property, and the receiver looks the rest up.
/// <para/>
/// A node is identified by <see cref="UseCaseId"/> + <see cref="Node.ClassificationIdentifier"/> +
/// <see cref="Node.Id"/>. That is what makes an import repeatable: the same Excel row sent twice
/// resolves to the same instance and updates it instead of creating a second one.
/// </remarks>
public class GraphDataModel
{
    /// <summary>
    /// The use case this import belongs to. Part of the nodes' identity, so the same identifier can
    /// be used independently in two use cases.
    /// </summary>
    public string UseCaseId { get; set; } = string.Empty;

    /// <summary>
    /// The nodes to create or update.
    /// </summary>
    public List<Node> Nodes { get; set; } = [];

    /// <summary>
    /// The relations between the nodes, as an explicit list rather than a serialized graph.
    /// </summary>
    public List<NodeRelation> Relations { get; set; } = [];
}
