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
using Gaeco.ExcelImporter.Api.Services.Interfaces;

namespace Gaeco.ExcelImporter.Api.Services;

/// <summary>
/// Derives the relations of a <see cref="GraphDataModel"/> from the ontology.
/// </summary>
public class GraphProcessingService : IGraphProcessingService
{
    /// <inheritdoc />
    public List<NodeRelation> GenerateRelationsFromMetadata(List<Node> nodes, RelationRules rules)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(rules);

        var generatedRelations = new List<NodeRelation>();

        // Several nodes of one classification: the first one is the target.
        var nodesByClassification = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var node in nodes)
            nodesByClassification.TryAdd(node.ClassificationIdentifier, node);

        foreach (var subject in nodes)
        {
            foreach (var rule in rules.StartingAt(subject.ClassificationIdentifier))
            {
                foreach (var objectClassification in rule.Objects)
                {
                    if (!nodesByClassification.TryGetValue(objectClassification, out var targetObject))
                        continue;

                    // A classification may be both subject and object of a predicate, but a row
                    // never relates a node to itself.
                    if (IsSameNode(subject, targetObject))
                        continue;

                    generatedRelations.Add(new NodeRelation
                    {
                        Subject = new NodeRef
                        {
                            Id = subject.Id,
                            ClassificationIdentifier = subject.ClassificationIdentifier,
                        },
                        PropertyUri = rule.Predicate,
                        Object = new NodeRef
                        {
                            Id = targetObject.Id,
                            ClassificationIdentifier = targetObject.ClassificationIdentifier,
                        },
                    });
                }
            }
        }

        return generatedRelations;
    }

    private static bool IsSameNode(Node left, Node right) =>
        string.Equals(left.ClassificationIdentifier, right.ClassificationIdentifier, StringComparison.Ordinal)
        && string.Equals(left.Id, right.Id, StringComparison.Ordinal);
}
