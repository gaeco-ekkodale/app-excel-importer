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
/// One relation between two nodes of a <see cref="GraphDataModel"/>.
/// </summary>
/// <remarks>
/// Wire contract shared with the InstanceService (<c>InstanceService.Models.NodeRelation</c>).
/// <para/>
/// An explicit triple rather than a line of serialized turtle. The turtle form forced every node
/// identifier to be a legal URI local name - which a building number or a portfolio name is not -
/// and left each receiver to recover the identifiers by parsing them back out.
/// </remarks>
public class NodeRelation
{
    /// <summary>The node the relation starts at.</summary>
    public NodeRef Subject { get; set; } = new();

    /// <summary>
    /// The ontology object property expressing the relation, as its full URI. That URI is the
    /// ontology's own identifier for it, so the receiver can check the relation against the
    /// ontology it already holds.
    /// </summary>
    public string PropertyUri { get; set; } = string.Empty;

    /// <summary>The node the relation points at.</summary>
    public NodeRef Object { get; set; } = new();
}

/// <summary>
/// A reference to a node of the same <see cref="GraphDataModel"/>, by the pair that identifies it.
/// </summary>
public class NodeRef
{
    /// <summary><see cref="Node.Id"/> of the referenced node.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary><see cref="Node.ClassificationIdentifier"/> of the referenced node.</summary>
    public string ClassificationIdentifier { get; set; } = string.Empty;
}
