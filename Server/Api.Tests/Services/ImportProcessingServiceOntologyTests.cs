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
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;
using global::Guideline.Model.Mapping.Model;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// The relations of an import, generated from the ontology projection as the consumer fills it.
/// </summary>
public sealed class ImportProcessingServiceOntologyTests : IAsyncLifetime
{
    private const string Ont = "https://example.org/ontology/";
    private const string Portfolio = Ont + "Portfolio";
    private const string Building = Ont + "Building";
    private const string Address = Ont + "Address";
    private const string HasBuilding = Ont + "hasBuilding";
    private const string HasAddress = Ont + "hasAddress";
    private const string Storey = Ont + "Storey";
    private const string Space = Ont + "Space";
    private const string Aggregates = Ont + "aggregates";

    private readonly IMetadataProcessingService _metadataService = Substitute.For<IMetadataProcessingService>();
    private ProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await ProjectionDatabase.CreateAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task ProcessGraphDataModelsAsync_GeneratesTheRelationsOfEveryRowFromTheProjection()
    {
        // Arrange: the relations come from two ontologies.
        await _database.ApplyAsync(
            new OntologyUpserted
            {
                OntologyId = new Guid("00000000-0000-0000-0000-0000000000a1"),
                Name = "Portfolio",
                Relations = [new OntologyRelationContent { Subjects = [Portfolio], PredicateUri = HasBuilding, Objects = [Building] }],
            },
            new OntologyUpserted
            {
                OntologyId = new Guid("00000000-0000-0000-0000-0000000000a2"),
                Name = "Address",
                Relations = [new OntologyRelationContent { Subjects = [Building], PredicateUri = HasAddress, Objects = [Address] }],
            });

        var first = new ImportRow();
        var second = new ImportRow();
        var mappingDocument = Substitute.For<IMappingDocument>();
        var resolver = Substitute.For<IGuidelineResolver>();
        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument(
            [Mapping(Portfolio), Mapping(Building), Mapping(Address)], []));
        _metadataService.GenerateMetadataNodes(first, Arg.Any<ResolvedMappingDocument>())
            .Returns([NodeOf("Westfund", Portfolio), NodeOf("B-1", Building), NodeOf("B-1", Address)]);
        _metadataService.GenerateMetadataNodes(second, Arg.Any<ResolvedMappingDocument>())
            .Returns([NodeOf("Westfund", Portfolio), NodeOf("B-2", Building)]);

        // Act
        var result = await _database.ReadAsync(catalog =>
            new ImportProcessingService(new GraphProcessingService(), _metadataService, catalog)
                .ProcessGraphDataModelsAsync([first, second], mappingDocument, resolver, TestContext.Current.CancellationToken));

        // Assert - the relations of each row, in the order of the rows.
        Assert.Equal(
            [("Westfund", HasBuilding, "B-1"), ("B-1", HasAddress, "B-1"), ("Westfund", HasBuilding, "B-2")],
            result.Import.Relations.Select(relation => (
                result.Import.Nodes[relation.Subject].Key.SourceId,
                relation.PropertyUri,
                result.Import.Nodes[relation.Object].Key.SourceId)));
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithARelationAllowedBothWays_MakesTheWholeTheSubject()
    {
        // Arrange: aggregates lists storeys and spaces on both sides; a storey has several spaces.
        await AggregatesBothWaysAsync();
        var rows = Rows([("S-1", "R-1"), ("S-1", "R-2"), ("S-2", "R-3")]);

        // Act
        var result = await ProcessAsync(rows);

        // Assert: from the storey, although space comes first in ordinal order.
        Assert.Equal(
            [("S-1", Aggregates, "R-1"), ("S-1", Aggregates, "R-2"), ("S-2", Aggregates, "R-3")],
            result.Import.Relations.Select(relation => (
                result.Import.Nodes[relation.Subject].Key.SourceId,
                relation.PropertyUri,
                result.Import.Nodes[relation.Object].Key.SourceId)));
        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithARelationAllowedBothWaysAndNoWholeInTheRows_LeavesItOutAndSaysSo()
    {
        // Arrange: every storey has one space and every space one storey.
        await AggregatesBothWaysAsync();
        var rows = Rows([("S-1", "R-1"), ("S-2", "R-2")]);

        // Act
        var result = await ProcessAsync(rows);

        // Assert
        Assert.Empty(result.Import.Relations);
        Assert.Equal(4, result.Import.Nodes.Count);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(MappingIssueKind.RelationDirectionUnclear, issue.Kind);
        Assert.Contains(issue.Message, result.UnresolvedReferences);
    }

    private Task AggregatesBothWaysAsync() => _database.ApplyAsync(new OntologyUpserted
    {
        OntologyId = new Guid("00000000-0000-0000-0000-0000000000a3"),
        Name = "Spatial",
        Relations = [new OntologyRelationContent { Subjects = [Space, Storey], PredicateUri = Aggregates, Objects = [Space, Storey] }],
    });

    /// <summary>One row per storey and space, with the mappings of both.</summary>
    private List<ImportRow> Rows(IEnumerable<(string Storey, string Space)> pairs)
    {
        var rows = new List<ImportRow>();
        foreach (var (storey, space) in pairs)
        {
            var row = new ImportRow { Data = new Dictionary<string, object> { ["ID"] = space } };
            _metadataService.GenerateMetadataNodes(row, Arg.Any<ResolvedMappingDocument>())
                .Returns([NodeOf(storey, Storey), NodeOf(space, Space)]);
            rows.Add(row);
        }
        return rows;
    }

    private Task<ImportProcessingResult> ProcessAsync(List<ImportRow> rows)
    {
        var mappingDocument = Substitute.For<IMappingDocument>();
        var resolver = Substitute.For<IGuidelineResolver>();
        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument(
            [Mapping(Storey), Mapping(Space)], []));

        return _database.ReadAsync(catalog =>
            new ImportProcessingService(new GraphProcessingService(), _metadataService, catalog)
                .ProcessGraphDataModelsAsync(rows, mappingDocument, resolver, TestContext.Current.CancellationToken));
    }

    private static Node NodeOf(string id, string classificationIdentifier) =>
        new() { Id = id, ClassificationIdentifier = classificationIdentifier };

    private static ResolvedClassificationMapping Mapping(string targetClassificationIdentifier) =>
        new("Source", targetClassificationIdentifier, new Dictionary<string, string>(), "ID");
}
