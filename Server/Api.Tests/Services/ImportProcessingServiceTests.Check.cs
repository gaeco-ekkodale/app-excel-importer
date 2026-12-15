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
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using global::Guideline.Model.Mapping.Model;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// What the processing reports beside the models: the columns a mapping does not find, and the
/// rows that give no instance of it.
/// </summary>
public partial class ImportProcessingServiceTests
{
    [Fact]
    public async Task ProcessGraphDataModelsAsync_ReportsAColumnTheFileDoesNotHave_WithTheClosestOne()
    {
        // Arrange
        var importRows = new List<ImportRow>
        {
            new() { Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "ID", "4711" }, { "Construction year", "1998" } } },
        };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();
        var resolvedMappings = new ResolvedMappingDocument(
            [new ResolvedClassificationMapping("Buildings", "ClassA",
                new Dictionary<string, string> { { "Constructionyear", "prop-year" }, { "Owner", "prop-owner" } }, "ID")],
            []);

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        Assert.Collection(
            result.Issues.OrderBy(issue => issue.Column),
            issue =>
            {
                Assert.Equal(MappingIssueKind.ColumnMissing, issue.Kind);
                Assert.Equal("Buildings", issue.SourceClassification);
                Assert.Equal("Constructionyear", issue.Column);
                Assert.Equal("Construction year", issue.ClosestColumn);
            },
            issue =>
            {
                Assert.Equal("Owner", issue.Column);
                Assert.Null(issue.ClosestColumn);
            });
        Assert.Equal(2, result.UnresolvedReferences.Count);

        var mapping = Assert.Single(result.Mappings);
        Assert.Equal(2, mapping.ColumnCount);
        Assert.Equal(0, mapping.ColumnsFound);
    }

    [Fact]
    public async Task ProcessGraphDataModelsAsync_CountsTheRowsWithoutAnIdentifier()
    {
        // Arrange
        var importRows = new List<ImportRow>
        {
            new() { Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "ID", "4711" }, { "Name", "Alpha" } } },
            new() { Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "ID", " " }, { "Name", "Beta" } } },
            new() { Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "Name", "Gamma" } } },
        };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();
        var resolvedMappings = new ResolvedMappingDocument(
            [new ResolvedClassificationMapping("Buildings", "ClassA", new Dictionary<string, string> { { "Name", "prop-1" } }, "ID")],
            []);

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken);

        // Assert
        var mapping = Assert.Single(result.Mappings);
        Assert.Equal("Buildings", mapping.SourceClassification);
        Assert.Equal("ID", mapping.IdentifierColumn);
        Assert.Equal(2, mapping.RowsWithoutIdentifier);
        Assert.Equal(1, mapping.ColumnsFound);
        Assert.Empty(result.Issues);
    }
}
