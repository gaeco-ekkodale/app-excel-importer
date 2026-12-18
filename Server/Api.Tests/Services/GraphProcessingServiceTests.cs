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
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.Ontology.Projection;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

public class GraphProcessingServiceTests
{
    private const string Portfolio = "https://ibpdi.datacat.org/class/Portfolio";
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string Site = "https://ibpdi.datacat.org/class/Site";
    private const string HasBuilding = "https://ibpdi.datacat.org/class/hasBuilding";
    private const string HasAddress = "https://ibpdi.datacat.org/class/hasAddress";
    private const string Contains = "https://ibpdi.datacat.org/class/contains";

    private readonly IGraphProcessingService _graphProcessingService = new GraphProcessingService();

    [Fact]
    public void GenerateRelationsFromMetadata_WithNoNodes_ReturnsEmptyList()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata([], Rules(Relation([Portfolio], HasBuilding, [Building])));

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithNoRules_ReturnsEmptyList()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio), NodeOf("1000000001", Building)], RelationRules.Empty);

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithMatchingClasses_ReferencesBothEndsByIdentity()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio), NodeOf("1000000001", Building)],
            Rules(Relation([Portfolio], HasBuilding, [Building])));

        // Assert
        var relation = Assert.Single(result);
        Assert.Equal("Westfund", relation.Subject.Id);
        Assert.Equal(Portfolio, relation.Subject.ClassificationIdentifier);
        Assert.Equal(HasBuilding, relation.PropertyUri);
        Assert.Equal("1000000001", relation.Object.Id);
        Assert.Equal(Building, relation.Object.ClassificationIdentifier);
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithTwoNodesSharingAnIdentifier_KeepsThemApart()
    {
        // A building and its address are identified by the same column, so only the classification
        // tells them apart - a relation has to name both ends fully for that to survive the wire.
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("1000000001", Building), NodeOf("1000000001", Address)],
            Rules(Relation([Building], HasAddress, [Address])));

        // Assert
        var relation = Assert.Single(result);
        Assert.Equal(Building, relation.Subject.ClassificationIdentifier);
        Assert.Equal(Address, relation.Object.ClassificationIdentifier);
        Assert.Equal(relation.Subject.Id, relation.Object.Id);
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithMultipleMatchingRules_GeneratesOnePerRule()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio), NodeOf("1000000001", Building), NodeOf("1000000001", Address)],
            Rules(Relation([Portfolio], HasBuilding, [Building]), Relation([Building], HasAddress, [Address])));

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Contains(result, relation => relation.PropertyUri == HasBuilding);
        Assert.Contains(result, relation => relation.PropertyUri == HasAddress);
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithSeveralObjectsOfOnePredicate_RelatesEveryObjectNodeOfTheRow()
    {
        // Act: the predicate allows two object classes, and the row has a node of each.
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio), NodeOf("S-1", Site), NodeOf("1000000001", Building)],
            Rules(Relation([Portfolio], HasBuilding, [Building, Site])));

        // Assert: objects in ordinal order of their classification.
        Assert.Equal(
            [("Westfund", HasBuilding, "1000000001"), ("Westfund", HasBuilding, "S-1")],
            result.Select(relation => (relation.Subject.Id, relation.PropertyUri, relation.Object.Id)));
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithSeveralNodesOfOneClassification_RelatesEverySubjectToTheFirstObject()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio), NodeOf("Other", Portfolio), NodeOf("B-1", Building), NodeOf("B-2", Building)],
            Rules(Relation([Portfolio], HasBuilding, [Building])));

        // Assert
        Assert.Equal(
            [("Westfund", "B-1"), ("Other", "B-1")],
            result.Select(relation => (relation.Subject.Id, relation.Object.Id)));
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithClassificationAsSubjectAndObject_NeverRelatesANodeToItself()
    {
        // Act: the predicate allows sites and buildings at both ends, as a domain and range do.
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("S-1", Site), NodeOf("1000000001", Building)],
            Rules(Relation([Building, Site], Contains, [Building, Site])));

        // Assert: one relation for the pair, from the classification first in ordinal order until the
        // import turns it.
        Assert.Equal(
            [("1000000001", Contains, "S-1")],
            result.Select(relation => (relation.Subject.Id, relation.PropertyUri, relation.Object.Id)));
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithSeveralNodesOfAClassificationRelatedToItself_RelatesTheOthersToTheFirst()
    {
        // Act
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("B-1", Building), NodeOf("B-2", Building)],
            Rules(Relation([Building], Contains, [Building])));

        // Assert
        var relation = Assert.Single(result);
        Assert.Equal(("B-2", "B-1"), (relation.Subject.Id, relation.Object.Id));
    }

    [Fact]
    public void GenerateRelationsFromMetadata_WithNoMatchingObjectClass_GeneratesNoRelations()
    {
        // Act: the rule's target classification is not among the nodes.
        var result = _graphProcessingService.GenerateRelationsFromMetadata(
            [NodeOf("Westfund", Portfolio)],
            Rules(Relation([Portfolio], HasBuilding, [Building])));

        // Assert
        Assert.Empty(result);
    }

    private static Node NodeOf(string id, string classificationIdentifier) =>
        new() { Id = id, ClassificationIdentifier = classificationIdentifier };

    /// <summary>The rules of the relations, for an import of the classifications the tests use.</summary>
    private static RelationRules Rules(params OntologyRelation[] relations) =>
        RelationRules.Build(relations, new HashSet<string>([Portfolio, Building, Address, Site], StringComparer.Ordinal));

    /// <summary>One relation of the ontology projection: which property may connect which classes.</summary>
    private static OntologyRelation Relation(string[] subjects, string predicate, string[] objects) =>
        new(subjects, predicate, null, objects, Guid.Empty);
}
