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
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.Ontology.Projection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using global::Guideline.Model.Mapping.Model;

public partial class ImportProcessingServiceTests
{
    private readonly IGraphProcessingService _graphService;
    private readonly IMetadataProcessingService _metadataService;
    private readonly IOntologyCatalog _ontologyCatalog;
    private readonly IImportProcessingService _importProcessingService;

    public ImportProcessingServiceTests()
    {
        // Initialize mocks
        _graphService = Substitute.For<IGraphProcessingService>();
        _metadataService = Substitute.For<IMetadataProcessingService>();
        _ontologyCatalog = Substitute.For<IOntologyCatalog>();
        _ontologyCatalog.GetRelationsOfClassesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        _ontologyCatalog.GetClassHierarchyAsync(Arg.Any<CancellationToken>())
            .Returns(_ => ProjectionDatabase.HierarchyAsync());

        // Initialize the service to test
        _importProcessingService = new ImportProcessingService(
            _graphService,
            _metadataService,
            _ontologyCatalog
        );
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_RowsNull_ThrowsArgumentNullException()
    {
        // Arrange
        List<ImportRow> importRows = null!;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await _importProcessingService.ProcessGraphDataModelsAsync(
                importRows,
                new MappingDocument(),
                Substitute.For<IGuidelineResolver>(),
                TestContext.Current.CancellationToken));
        Assert.Equal("importRows", exception.ParamName);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_MappingDocumentNull_ThrowsArgumentNullException()
    {
        // Arrange
        var importRows = new List<ImportRow> { new ImportRow() };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await _importProcessingService.ProcessGraphDataModelsAsync(
                importRows,
                null!,
                Substitute.For<IGuidelineResolver>(),
                TestContext.Current.CancellationToken));
        Assert.Equal("mappingDocument", exception.ParamName);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_ResolverNull_ThrowsArgumentNullException()
    {
        // Arrange
        var importRows = new List<ImportRow> { new ImportRow() };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await _importProcessingService.ProcessGraphDataModelsAsync(
                importRows,
                new MappingDocument(),
                null!,
                TestContext.Current.CancellationToken));
        Assert.Equal("resolver", exception.ParamName);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_CatalogThrowsException_PropagatesException()
    {
        // Arrange
        var importRows = new List<ImportRow> { new ImportRow() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();
        _metadataService.ResolveMappings(mappingDocument, resolver)
            .Returns(new ResolvedMappingDocument([Mapping("ClassA")], []));
        _ontologyCatalog.GetRelationsOfClassesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Database unavailable"));

        // Act & Assert
        var actualException = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await _importProcessingService.ProcessGraphDataModelsAsync(
                importRows,
                mappingDocument,
                resolver,
                TestContext.Current.CancellationToken));
        Assert.Equal("Database unavailable", actualException.Message);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_ReadsTheRelationsOnceForTheDistinctClassificationsOfTheImport()
    {
        // Arrange: two rows, three mappings onto two classifications.
        var importRows = new List<ImportRow> { new(), new() };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();
        _metadataService.ResolveMappings(mappingDocument, resolver)
            .Returns(new ResolvedMappingDocument([Mapping("ClassA"), Mapping("ClassB"), Mapping("ClassA")], []));
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        await _ontologyCatalog.Received(1).GetRelationsOfClassesAsync(
            Arg.Is<IEnumerable<string>>(classes => classes.Order().SequenceEqual(new[] { "ClassA", "ClassB" })),
            Arg.Any<CancellationToken>());
    }

    private static ResolvedClassificationMapping Mapping(string targetClassificationIdentifier) =>
        new("Source", targetClassificationIdentifier, new Dictionary<string, string>(), "ID");
}
