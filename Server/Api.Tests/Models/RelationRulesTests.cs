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
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;

namespace Gaeco.ExcelImporter.Api.Tests.Models;

/// <summary>
/// The rules of an import, built from the relations the ontology projection returns.
/// </summary>
public sealed class RelationRulesTests : IAsyncLifetime
{
    private const string Ont = "https://example.org/ontology/";
    private const string Thing = Ont + "Thing";
    private const string Portfolio = Ont + "Portfolio";
    private const string Building = Ont + "Building";
    private const string Site = Ont + "Site";
    private const string Address = Ont + "Address";
    private const string Room = Ont + "Room";
    private const string Product = Ont + "Product";
    private const string SpatialElement = Ont + "SpatialElement";
    private const string Storey = Ont + "Storey";
    private const string Space = Ont + "Space";
    private const string HasBuilding = Ont + "hasBuilding";
    private const string HasAddress = Ont + "hasAddress";
    private const string Contains = Ont + "contains";
    private const string RelatesTo = Ont + "relatesTo";
    private const string Aggregates = Ont + "aggregates";
    private const string ContainsElement = Ont + "containsElement";

    private static readonly Guid O1 = new("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid O2 = new("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid HierarchyOntology = new("00000000-0000-0000-0000-0000000000ff");

    private ProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await ProjectionDatabase.CreateAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Build_FromTheCatalog_KeepsOnlyTheClassificationsOfTheImport()
    {
        // Arrange: one predicate with several subjects and objects; Room is not part of the import.
        await _database.ApplyAsync(Ontology(O1,
            new OntologyRelationContent { Subjects = [Building, Site], PredicateUri = Contains, Objects = [Address, Room] }));
        var classifications = Classifications(Building, Address);

        // Act
        var rules = await BuildAsync(classifications);

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(Contains, rule.Predicate);
        Assert.Equal([Address], rule.Objects);
        Assert.Empty(rules.StartingAt(Site));
        Assert.Empty(rules.StartingAt(Room));
    }

    [Fact]
    public async Task Build_FromTheCatalog_MergesAPredicateDeclaredByTwoOntologies()
    {
        // Arrange
        await _database.ApplyAsync(
            Ontology(O1, new OntologyRelationContent { Subjects = [Portfolio], PredicateUri = HasBuilding, Objects = [Building] }),
            Ontology(O2, new OntologyRelationContent { Subjects = [Portfolio], PredicateUri = HasBuilding, Objects = [Site, Building] }));

        // Act
        var rules = await BuildAsync(Classifications(Portfolio, Building, Site));

        // Assert
        var rule = Assert.Single(rules.StartingAt(Portfolio));
        Assert.Equal(HasBuilding, rule.Predicate);
        Assert.Equal([Building, Site], rule.Objects);
    }

    [Fact]
    public async Task Build_FromTheCatalog_OrdersTheRulesOfASubjectByPredicate()
    {
        // Arrange
        await _database.ApplyAsync(Ontology(O1,
            new OntologyRelationContent { Subjects = [Building], PredicateUri = HasAddress, Objects = [Address] },
            new OntologyRelationContent { Subjects = [Building], PredicateUri = Contains, Objects = [Site] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Address, Site));

        // Assert
        Assert.Equal([Contains, HasAddress], rules.StartingAt(Building).Select(rule => rule.Predicate));
    }

    [Fact]
    public async Task Build_FromTheCatalog_AppliesARelationDeclaredForASuperclass()
    {
        // Arrange: the relation is declared for the superclass only.
        await _database.ApplyAsync(
            Hierarchy((Building, Thing)),
            Ontology(O1, new OntologyRelationContent { Subjects = [Thing], PredicateUri = HasAddress, Objects = [Address] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Address));

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(HasAddress, rule.Predicate);
        Assert.Equal([Address], rule.Objects);
    }

    [Fact]
    public async Task Build_FromTheCatalog_PrefersARelationDeclaredForTheClassesOverAnInheritedOne()
    {
        // Arrange: everything may contain everything, but a building has its address.
        await _database.ApplyAsync(
            Hierarchy((Building, Thing), (Address, Thing)),
            Ontology(O1,
                new OntologyRelationContent { Subjects = [Thing], PredicateUri = Contains, Objects = [Thing] },
                new OntologyRelationContent { Subjects = [Building], PredicateUri = HasAddress, Objects = [Address] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Address));

        // Assert: between building and address only the declared relation, and only its way round;
        // the inherited one between nodes of one classification.
        var fromBuilding = rules.StartingAt(Building);
        Assert.Equal([Contains, HasAddress], fromBuilding.Select(rule => rule.Predicate));
        Assert.Equal([Building], fromBuilding[0].Objects);
        Assert.Equal([Address], fromBuilding[1].Objects);
        var fromAddress = Assert.Single(rules.StartingAt(Address));
        Assert.Equal(Contains, fromAddress.Predicate);
        Assert.Equal([Address], fromAddress.Objects);
        Assert.Empty(rules.Undirected);
    }

    [Fact]
    public void Build_WithRelationsOfTwoSuperclasses_KeepsTheOneOfTheNearer()
    {
        // Arrange: a room is a site, which is a thing.
        OntologyRelation[] relations =
        [
            new([Building], Contains, null, [Site], O1),
            new([Building], RelatesTo, null, [Thing], O1),
        ];

        // Act
        var rules = RelationRules.Build(
            relations,
            Classifications(Building, Room),
            classification => classification switch
            {
                Room => [Site, Thing],
                Site => [Thing],
                _ => [],
            });

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(Contains, rule.Predicate);
        Assert.Equal([Room], rule.Objects);
    }

    [Fact]
    public async Task Build_FromTheCatalog_WithRelationsOfTwoParents_KeepsTheNarrower()
    {
        // Arrange: a building is a site and a thing, neither of them nearer than the other.
        await _database.ApplyAsync(
            Hierarchy((Building, Site), (Building, Thing)),
            Ontology(O1,
                new OntologyRelationContent { Subjects = [Site], PredicateUri = Contains, Objects = [Address, Room] },
                new OntologyRelationContent { Subjects = [Thing], PredicateUri = RelatesTo, Objects = [Room] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Room));

        // Assert: equally near, so the relation allowing fewer pairs.
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(RelatesTo, rule.Predicate);
    }

    [Fact]
    public async Task Build_FromTheCatalog_WithAParentThatIsAlsoAGrandparent_KeepsTheRelationOfTheOtherParent()
    {
        // Arrange: a room is a site and a thing, and a site is a thing as well.
        await _database.ApplyAsync(
            Hierarchy((Room, Site), (Room, Thing), (Site, Thing)),
            Ontology(O1,
                new OntologyRelationContent { Subjects = [Building], PredicateUri = Contains, Objects = [Site] },
                new OntologyRelationContent { Subjects = [Building], PredicateUri = RelatesTo, Objects = [Thing] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Room));

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(Contains, rule.Predicate);
    }

    [Fact]
    public async Task Build_FromTheCatalog_WithACycleInTheHierarchy_TreatsItsClassesAsEquallyNear()
    {
        // Arrange: a building is a site; a site and a thing are each other's superclass.
        await _database.ApplyAsync(
            Hierarchy((Building, Site), (Site, Thing), (Thing, Site)),
            Ontology(O1,
                new OntologyRelationContent { Subjects = [Site], PredicateUri = Contains, Objects = [Address, Room] },
                new OntologyRelationContent { Subjects = [Thing], PredicateUri = RelatesTo, Objects = [Room] }));

        // Act
        var rules = await BuildAsync(Classifications(Building, Room));

        // Assert: were the site nearer, its relation would win; as near, the narrower does.
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(RelatesTo, rule.Predicate);
    }

    [Fact]
    public void Build_WithTwoRelationsEquallySpecific_KeepsTheFirstByIri()
    {
        // Act
        var rules = RelationRules.Build(
            [
                new OntologyRelation([Building], RelatesTo, null, [Room], O1),
                new OntologyRelation([Building], Contains, null, [Room], O1),
            ],
            Classifications(Building, Room));

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(Contains, rule.Predicate);
    }

    [Fact]
    public void Build_WithTwoRelationsEquallyClose_KeepsTheNarrower()
    {
        // Act: both name the classes themselves, but contains allows more pairs.
        var rules = RelationRules.Build(
            [
                new OntologyRelation([Building], Contains, null, [Room, Site], O1),
                new OntologyRelation([Building], RelatesTo, null, [Room], O1),
            ],
            Classifications(Building, Room));

        // Assert
        var rule = Assert.Single(rules.StartingAt(Building));
        Assert.Equal(RelatesTo, rule.Predicate);
    }

    [Fact]
    public void Build_WithAGenericRelationTheOtherWayRound_KeepsOnlyTheCloserDirection()
    {
        // Arrange: a storey aggregates spaces; any spatial element contains any product, which would
        // let a space contain a storey as well.
        OntologyRelation[] relations =
        [
            new([Storey], Aggregates, null, [Space], O1),
            new([SpatialElement], ContainsElement, null, [Product], O1),
        ];

        // Act
        var rules = RelationRules.Build(
            relations,
            Classifications(Storey, Space),
            classification => classification switch
            {
                Storey or Space => [SpatialElement, Product],
                SpatialElement => [Product],
                _ => [],
            });

        // Assert
        Assert.Contains(rules.StartingAt(Storey), rule => rule.Predicate == Aggregates && rule.Objects.SequenceEqual([Space]));
        Assert.DoesNotContain(rules.StartingAt(Space), rule => rule.Objects.Contains(Storey));
        Assert.Empty(rules.Undirected);
    }

    [Fact]
    public void Build_WithARelationAllowedBothWaysEqually_LeavesTheDirectionToTheImport()
    {
        // Act: buildings and storeys are subjects and objects of aggregates alike.
        var rules = RelationRules.Build(
            [new OntologyRelation([Building, Storey], Aggregates, null, [Building, Space, Storey], O1)],
            Classifications(Building, Storey));

        // Assert: one rule for the pair, from the classification first in ordinal order.
        Assert.Equal([new UndirectedRelation(Building, Aggregates, Storey)], rules.Undirected);
        Assert.True(rules.IsUndirected(Building, Storey));
        Assert.Contains(rules.StartingAt(Building), rule => rule.Predicate == Aggregates && rule.Objects.Contains(Storey));
        Assert.DoesNotContain(rules.StartingAt(Storey), rule => rule.Objects.Contains(Building));
    }

    [Fact]
    public void Build_WithAnObjectOutsideTheImport_SkipsTheRelation()
    {
        // Act
        var rules = RelationRules.Build(
            [new OntologyRelation([Building], HasAddress, null, [Address], O1)],
            Classifications(Building));

        // Assert
        Assert.Empty(rules.StartingAt(Building));
    }

    /// <summary>Builds the rules as an import does: with the relations of the superclasses as well.</summary>
    private Task<RelationRules> BuildAsync(IReadOnlySet<string> classifications) =>
        _database.ReadAsync(async catalog =>
        {
            var hierarchy = await catalog.GetClassHierarchyAsync(TestContext.Current.CancellationToken);
            var classes = classifications.Concat(classifications.SelectMany(hierarchy.GetSuperClasses)).ToHashSet(StringComparer.Ordinal);
            return RelationRules.Build(
                await catalog.GetRelationsOfClassesAsync(classes, TestContext.Current.CancellationToken),
                classifications,
                hierarchy.GetSuperClasses);
        });

    private static OntologyUpserted Hierarchy(params (string Class, string Parent)[] subClassOf) => new()
    {
        OntologyId = HierarchyOntology,
        Name = "Hierarchy",
        Classes =
        [
            .. subClassOf
                .GroupBy(edge => edge.Class)
                .Select(edges => new OntologyClassContent { Uri = edges.Key, SubClassOf = [.. edges.Select(edge => edge.Parent)] }),
        ],
    };

    private static HashSet<string> Classifications(params string[] classifications) =>
        new(classifications, StringComparer.Ordinal);

    private static OntologyUpserted Ontology(Guid id, params OntologyRelationContent[] relations) => new()
    {
        OntologyId = id,
        Name = id.ToString("D"),
        Relations = relations,
    };
}
