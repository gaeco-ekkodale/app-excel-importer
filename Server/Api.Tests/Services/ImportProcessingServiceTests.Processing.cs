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
using NSubstitute;
using Gaeco.ExcelImporter.Api.Models.GraphData;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.Ontology.Projection;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

using global::Guideline.Model.Mapping.Model;

public partial class ImportProcessingServiceTests
{
    private const string Portfolio = "https://ibpdi.datacat.org/class/Portfolio";
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string HasBuilding = "https://ibpdi.datacat.org/class/hasBuilding";

    #region ProcessGraphDataModelsAsync_SuccessScenarios Tests

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithValidInput_ReturnsGraphDataModels()
    {
        // Arrange
        var importRows = new List<ImportRow>
        {
            new() { Data = new Dictionary<string, object> { { "BuildingId", "1000000001" } } },
        };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        var resolvedMappings = new ResolvedMappingDocument(
            [Mapping(Portfolio), Mapping(Building)], []);
        var ontologyRelations = new List<OntologyRelation>
        {
            new([Portfolio], HasBuilding, null, [Building], Guid.Empty),
        };

        var nodes = new List<Node>
        {
            NodeOf("Westfund", Portfolio),
            NodeOf("1000000001", Building),
        };

        var relations = new List<NodeRelation>
        {
            new()
            {
                Subject = new NodeRef { Id = "Westfund", ClassificationIdentifier = Portfolio },
                PropertyUri = HasBuilding,
                Object = new NodeRef { Id = "1000000001", ClassificationIdentifier = Building },
            },
        };

        _ontologyCatalog.GetRelationsOfClassesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(ontologyRelations);
        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns(nodes);
        _graphService.GenerateRelationsFromMetadata(
                Arg.Any<List<Node>>(),
                Arg.Is<RelationRules>(rules => rules.StartingAt(Portfolio).Single().Predicate == HasBuilding))
            .Returns(relations);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, result.ImportedRowCount);
        Assert.Equal(
            [new SourceNodeKey(Portfolio, "Westfund"), new SourceNodeKey(Building, "1000000001")],
            result.Import.Nodes.Select(node => node.Key));
        Assert.Equal([new ImportRelation(0, HasBuilding, 1)], result.Import.Relations);

        _metadataService.Received(1).ResolveMappings(mappingDocument, resolver);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithTheSameNodeInSeveralRows_SendsItOnce()
    {
        // The portfolio is named in every row of the file, but it is one instance. The dedup keys on
        // the node's identity, which is what the receiver matches on too.
        // Arrange
        var importRows = new List<ImportRow> { new(), new() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument([], []));
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>())
            .Returns([NodeOf("Westfund", Portfolio), NodeOf("Westfund", Portfolio)]);
        _graphService.GenerateRelationsFromMetadata(Arg.Any<List<Node>>(), Arg.Any<RelationRules>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, result.ImportedRowCount);
        Assert.Equal(new SourceNodeKey(Portfolio, "Westfund"), Assert.Single(result.Import.Nodes).Key);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithTwoNodesSharingAnIdentifier_KeepsBoth()
    {
        // A building and its address share the building's number and must not collapse into one.
        // Arrange
        var importRows = new List<ImportRow> { new() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument([], []));
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>())
            .Returns([NodeOf("1000000001", Building), NodeOf("1000000001", "https://ibpdi.datacat.org/class/Address")]);
        _graphService.GenerateRelationsFromMetadata(Arg.Any<List<Node>>(), Arg.Any<RelationRules>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, result.ImportedRowCount);
        Assert.Equal(2, result.Import.Nodes.Count);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_WithARowThatProducesNoNodes_EmitsNoModel()
    {
        // Arrange
        var importRows = new List<ImportRow> { new() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument([], []));
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert - the row still counts as processed.
        Assert.Empty(result.Import.Nodes);
        Assert.Equal(0, result.ImportedRowCount);
        Assert.Equal(1, result.ProcessedRowCount);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_ReadsTheRowsInASinglePass()
    {
        // The rows come straight from the file, which is read again on every enumeration.
        // Arrange
        var enumerations = 0;
        IEnumerable<ImportRow> Rows()
        {
            enumerations++;
            yield return new ImportRow();
            yield return new ImportRow();
        }

        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(new ResolvedMappingDocument([], []));
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>())
            .Returns(_ => [NodeOf("Westfund", Portfolio)]);
        _graphService.GenerateRelationsFromMetadata(Arg.Any<List<Node>>(), Arg.Any<RelationRules>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            Rows(), mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, enumerations);
        Assert.Equal(2, result.ProcessedRowCount);
        Assert.Equal(2, result.ImportedRowCount);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_ReportsUnresolvedMappingReferences()
    {
        // Arrange
        var importRows = new List<ImportRow> { new() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        var resolvedMappings = new ResolvedMappingDocument([], ["Classification 'X' could not be resolved."]);

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert: a row without a single node produces no model, and the reason is carried out.
        Assert.Empty(result.Import.Nodes);
        Assert.Equal(resolvedMappings.UnresolvedReferences, result.UnresolvedReferences);
    }

    [Theory]
    [InlineData("ID", false)]      // declared and present
    [InlineData("id", false)]      // header casing must not matter
    [InlineData("Nummer", true)]   // declared but absent - a typo nothing else would catch
    public async Task ProcessGraphDataModelsAsync_ReportsAnIdentifyingColumnMissingFromTheFile(
        string declaredColumn, bool expectReported)
    {
        // Arrange
        var importRows = new List<ImportRow>
        {
            new() { Data = new Dictionary<string, object> { { "ID", "4711" }, { "Name", "Alpha" } } },
        };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();

        var resolvedMappings = new ResolvedMappingDocument(
            [new ResolvedClassificationMapping("SourceClassA", "ClassA",
                new Dictionary<string, string> { { "Name", "prop-1" } }, declaredColumn)],
            []);

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        if (expectReported)
        {
            var reference = Assert.Single(result.UnresolvedReferences);
            Assert.Contains(declaredColumn, reference);
            Assert.Contains("SourceClassA", reference);
        }
        else
        {
            Assert.Empty(result.UnresolvedReferences);
        }
    }

    private static Node NodeOf(string id, string classificationIdentifier) =>
        new() { Id = id, ClassificationIdentifier = classificationIdentifier };

    #endregion
}
