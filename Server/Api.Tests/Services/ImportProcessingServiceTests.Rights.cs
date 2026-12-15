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
/// What the caller may not write is left out of the mapping, and reported where it belongs.
/// </summary>
public partial class ImportProcessingServiceTests
{
    [Fact]
    public async Task ProcessGraphDataModelsAsync_LeavesOutWhatTheCallerMayNotWrite()
    {
        // Arrange
        var importRows = new List<ImportRow>
        {
            new() { Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "ID", "4711" }, { "Name", "Alpha" }, { "Area", "120" } } },
        };
        var mappingDocument = new MappingDocument();
        var resolver = Substitute.For<IGuidelineResolver>();
        var resolvedMappings = new ResolvedMappingDocument(
            [
                new ResolvedClassificationMapping("Buildings", "ClassA", new Dictionary<string, string> { { "Name", "name" }, { "Area", "area" } }, "ID"),
                new ResolvedClassificationMapping("Owners", "ClassB", new Dictionary<string, string> { { "Name", "owner" } }, "ID"),
            ],
            []);

        _metadataService.ResolveMappings(mappingDocument, resolver).Returns(resolvedMappings);
        _metadataService.GenerateMetadataNodes(Arg.Any<ImportRow>(), Arg.Any<ResolvedMappingDocument>()).Returns([]);

        // Act: the caller may write the name of ClassA, nothing else.
        var result = await _importProcessingService.ProcessGraphDataModelsAsync(
            importRows, mappingDocument, resolver, TestContext.Current.CancellationToken,
            (classification, property) => classification == "ClassA" && property == "name");

        // Assert
        var mapping = Assert.Single(result.Mappings);
        Assert.Equal("Buildings", mapping.SourceClassification);
        Assert.Equal(1, mapping.ColumnCount);
        Assert.Contains(result.Issues, issue => issue.Kind == MappingIssueKind.NoWriteRight && issue.Column == "Area");
        Assert.Contains(result.Issues, issue => issue.Kind == MappingIssueKind.NoWriteRightOnClassification && issue.SourceClassification == "Owners");
        _metadataService.Received().GenerateMetadataNodes(
            Arg.Any<ImportRow>(),
            Arg.Is<ResolvedMappingDocument>(document => document.Mappings.Count == 1 && document.Mappings[0].TargetPropertyIdentifiers.Count == 1));
    }
}
