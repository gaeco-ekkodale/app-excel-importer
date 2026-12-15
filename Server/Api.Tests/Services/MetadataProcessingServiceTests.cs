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
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

using global::Guideline.Model.Mapping.Enums;
using global::Guideline.Model.Mapping.Model;
using Microsoft.Extensions.Logging;
using Mapping = global::Guideline.Model.Mapping.Model.Mapping;

public class MetadataProcessingServiceTests
{
    private const string GuidelineId = "test-guideline";
    private const string GuidelineVersion = "1.0";

    private readonly MetadataProcessingService _service;

    public MetadataProcessingServiceTests()
    {
        ILogger<MetadataProcessingService> _logger = Substitute.For<ILogger<MetadataProcessingService>>();
        _service = new MetadataProcessingService(_logger);
    }

    #region ResolveMappings Tests

    [Fact]
    public void ResolveMappings_WithEmptyDocument_ReturnsNoMappings()
    {
        // Arrange
        var resolver = CreateResolver(CreateGuideline());

        // Act
        var result = _service.ResolveMappings(new MappingDocument(), resolver);

        // Assert
        Assert.NotNull(result);
        Assert.Empty(result.Mappings);
        Assert.Empty(result.UnresolvedReferences);
    }

    [Fact]
    public void ResolveMappings_CarriesTheIdentifyingColumnVerbatim()
    {
        // The identifying column names a row, not a guideline element, so it is passed through
        // untouched - resolving it against the guideline would be wrong, not just unnecessary.
        // Arrange
        var resolver = CreateResolver(CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") })));

        var mapping = CreateMapping("SourceClass", "TestClassification", ("SourceParam", "prop-1"));
        mapping.ClassificationMap.SourceIdentifierParameter = "  ID  ";

        // Act
        var result = _service.ResolveMappings(CreateDocument(mapping), resolver);

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        Assert.Equal("ID", Assert.Single(result.Mappings).SourceIdentifierParameter);
    }

    [Fact]
    public void ResolveMappings_WithoutAnIdentifyingColumn_RejectsTheMapping()
    {
        // Without one, every import would create a second set of instances - which is exactly the
        // kind of failure nobody notices, so it is refused rather than warned about.
        // Arrange
        var resolver = CreateResolver(CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") })));

        var mapping = CreateMapping("SourceClass", "TestClassification", ("SourceParam", "prop-1"));
        mapping.ClassificationMap.SourceIdentifierParameter = string.Empty;

        // Act
        var result = _service.ResolveMappings(CreateDocument(mapping), resolver);

        // Assert
        Assert.Empty(result.Mappings);
        Assert.Contains(result.UnresolvedReferences, message => message.Contains("no identifying column"));
    }

    [Fact]
    public void ResolveMappings_WithSharedProperty_KeysValuesByTheAssignedProperty()
    {
        // A property used by more than one classification carries its own unnamespaced identifier:
        // Address/Country is an assignment of the property Country. The mapping names the
        // classification property, but values must be stored under the assigned one, because that
        // is what the receiving services key both their stored values and their access rights by.
        // Arrange
        var guideline = new TestGuideline(GuidelineId, GuidelineVersion,
            ("Address", [("https://ibpdi.org/ontology/2.0/Address/Country", "https://ibpdi.org/ontology/2.0/Country")]));

        var document = CreateDocument(CreateMapping(
            "SourceAddress", "Address", ("Land", "https://ibpdi.org/ontology/2.0/Address/Country")));

        // Act
        var result = _service.ResolveMappings(document, CreateResolver(guideline));

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        var property = Assert.Single(Assert.Single(result.Mappings).TargetPropertyIdentifiers);
        Assert.Equal("Land", property.Key);
        Assert.Equal("https://ibpdi.org/ontology/2.0/Country", property.Value);
    }

    [Fact]
    public void ResolveMappings_WithAClassificationPropertyWithoutAnAssignment_ReportsIt()
    {
        // Nothing to store values under, so the mapping is reported rather than silently dropping
        // the column.
        // Arrange
        var guideline = new TestGuideline(GuidelineId, GuidelineVersion,
            ("Address", [("https://ibpdi.org/ontology/2.0/Address/Country", null)]));

        var document = CreateDocument(CreateMapping(
            "SourceAddress", "Address", ("Land", "https://ibpdi.org/ontology/2.0/Address/Country")));

        // Act
        var result = _service.ResolveMappings(document, CreateResolver(guideline));

        // Assert
        Assert.Empty(result.Mappings);
        Assert.Contains(result.UnresolvedReferences, message => message.Contains("no assigned property"));
    }

    [Fact]
    public void ResolveMappings_WithSingleMapping_ResolvesClassificationAndProperty()
    {
        // Arrange
        var guideline = CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") }));
        var resolver = CreateResolver(guideline);

        var document = CreateDocument(
            CreateMapping("SourceClass", "TestClassification", ("SourceParam", "prop-1")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        var mapping = Assert.Single(result.Mappings);
        Assert.Equal("SourceClass", mapping.SourceClassificationName);
        Assert.Equal("TestClassification", mapping.TargetClassificationIdentifier);
        var property = Assert.Single(mapping.TargetPropertyIdentifiers);
        Assert.Equal("SourceParam", property.Key);
        Assert.Equal("prop-1", property.Value);
    }

    [Fact]
    public void ResolveMappings_WithMultipleMappings_ResolvesAll()
    {
        // Arrange
        var guideline = CreateGuideline(
            ("TestClassification1", "C1", new[] { ("prop-1", "TestParameter1") }),
            ("TestClassification2", "C2", new[] { ("prop-2", "TestParameter2") }));
        var resolver = CreateResolver(guideline);

        var document = CreateDocument(
            CreateMapping("SourceClass1", "TestClassification1", ("SourceParam1", "prop-1")),
            CreateMapping("SourceClass2", "TestClassification2", ("SourceParam2", "prop-2")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        Assert.Equal(2, result.Mappings.Count);
        Assert.Contains(result.Mappings, m => m.TargetClassificationIdentifier == "TestClassification1");
        Assert.Contains(result.Mappings, m => m.TargetClassificationIdentifier == "TestClassification2");
    }

    [Fact]
    public void ResolveMappings_WithMultipleParametersPerMapping_ResolvesEachParameter()
    {
        // Arrange
        var guideline = CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter1"), ("prop-2", "TestParameter2") }));
        var resolver = CreateResolver(guideline);

        var document = CreateDocument(
            CreateMapping("SourceClass", "TestClassification",
                ("SourceParam1", "prop-1"), ("SourceParam2", "prop-2")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        var mapping = Assert.Single(result.Mappings);
        Assert.Equal(2, mapping.TargetPropertyIdentifiers.Count);
        Assert.True(mapping.TargetPropertyIdentifiers.ContainsKey("SourceParam1"));
        Assert.True(mapping.TargetPropertyIdentifiers.ContainsKey("SourceParam2"));
    }

    [Fact]
    public void ResolveMappings_WithUnknownClassification_ReportsItAsUnresolved()
    {
        // The guideline version the document targets is not the one that was consumed, which is the
        // case this has to surface rather than silently importing nothing.
        // Arrange
        var resolver = CreateResolver(CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") })));

        var document = CreateDocument(
            CreateMapping("SourceClass", "MissingClassification", ("SourceParam", "prop-1")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.Mappings);
        var message = Assert.Single(result.UnresolvedReferences);
        Assert.Contains("MissingClassification", message);
    }

    [Fact]
    public void ResolveMappings_WithUnknownProperty_ReportsItAndKeepsTheResolvedOnes()
    {
        // Arrange
        var resolver = CreateResolver(CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") })));

        var document = CreateDocument(
            CreateMapping("SourceClass", "TestClassification",
                ("SourceParam1", "prop-1"), ("SourceParam2", "missing-prop")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        var mapping = Assert.Single(result.Mappings);
        Assert.Equal(new[] { "SourceParam1" }, mapping.TargetPropertyIdentifiers.Keys);
        var message = Assert.Single(result.UnresolvedReferences);
        Assert.Contains("missing-prop", message);
    }

    [Fact]
    public void ResolveMappings_WhenNoParameterResolves_DropsTheMapping()
    {
        // A classification without a single usable property would only produce nodes with no values.
        // Arrange
        var resolver = CreateResolver(CreateGuideline(
            ("TestClassification", "C1", new[] { ("prop-1", "TestParameter") })));

        var document = CreateDocument(
            CreateMapping("SourceClass", "TestClassification", ("SourceParam", "missing-prop")));

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.Mappings);
        Assert.Equal(2, result.UnresolvedReferences.Count);
    }

    [Fact]
    public void ResolveMappings_WithSameSourceClassificationInTwoGuidelines_KeepsBoth()
    {
        // The old lookup was keyed by source classification name, which silently dropped the second
        // mapping. Both have to survive, because they target different guidelines.
        // Arrange
        var guidelineA = CreateGuideline(("ClassificationA", "CA", new[] { ("prop-a", "ParameterA") }));
        var guidelineB = CreateGuideline(("ClassificationB", "CB", new[] { ("prop-b", "ParameterB") })) with
        {
            DomainIdentifier = "other-guideline",
        };

        var resolver = CreateResolver(guidelineA, guidelineB);

        var mappingA = CreateMapping("SourceClass", "ClassificationA", ("SourceParamA", "prop-a"));
        var mappingB = CreateMapping("SourceClass", "ClassificationB", ("SourceParamB", "prop-b"));
        mappingB.ClassificationMap.TargetGuidelineId = "other-guideline";

        var document = CreateDocument(mappingA, mappingB);

        // Act
        var result = _service.ResolveMappings(document, resolver);

        // Assert
        Assert.Empty(result.UnresolvedReferences);
        Assert.Equal(2, result.Mappings.Count);
    }

    #endregion ResolveMappings Tests

    #region GenerateMetadataNodes Tests

    [Fact]
    public void GenerateMetadataNodes_WithEmptyMappings_ReturnsEmptyList()
    {
        // Arrange
        var importRow = CreateRow(("Property1", "Value1"), ("Property2", 42));
        var mappings = new ResolvedMappingDocument([], []);

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void GenerateMetadataNodes_WithSingleMapping_ReturnsCorrectNode()
    {
        // Arrange
        var importRow = CreateRow(("Property1", "Value1"), ("Property2", 42));
        var mappings = CreateResolvedMappings(
            ("TestClass", "C1", new[] { ("Property1", "TargetProperty") }));

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        Assert.NotNull(result);
        var node = Assert.Single(result);
        Assert.Equal("TestClass", node.ClassificationIdentifier);
        Assert.Equal("ROW-1", node.Id);
        Assert.Single(node.Properties);
        Assert.Equal("Value1", node.Properties["TargetProperty"]);
    }

    [Fact]
    public void GenerateMetadataNodes_WithMultipleMappings_ReturnsCorrectNodes()
    {
        // Arrange
        var importRow = CreateRow(("Property1", "Value1"), ("Property2", 42));
        var mappings = CreateResolvedMappings(
            ("TestClass1", "C1", new[] { ("Property1", "TargetProperty1") }),
            ("TestClass2", "C2", new[] { ("Property2", "TargetProperty2") }));

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        Assert.Equal(2, result.Count);

        Assert.Contains(result, node => node.ClassificationIdentifier == "TestClass1" &&
                                      node.Properties.ContainsKey("TargetProperty1") &&
                                      node.Properties["TargetProperty1"] == "Value1");

        Assert.Contains(result, node => node.ClassificationIdentifier == "TestClass2" &&
                                      node.Properties.ContainsKey("TargetProperty2") &&
                                      node.Properties["TargetProperty2"] == "42");
    }

    [Fact]
    public void GenerateMetadataNodes_WithNullRowData_SkipsNullValues()
    {
        // Arrange
        var importRow = CreateRow(("Property1", null), ("Property2", "Value2"));
        var mappings = CreateResolvedMappings(
            ("TestClass", "C1", new[] { ("Property1", "TargetProperty1"), ("Property2", "TargetProperty2") }));

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        var node = Assert.Single(result);
        Assert.Equal("TestClass", node.ClassificationIdentifier);
        Assert.Single(node.Properties);
        Assert.Equal("Value2", node.Properties["TargetProperty2"]);
        Assert.False(node.Properties.ContainsKey("TargetProperty1"));
    }

    [Fact]
    public void GenerateMetadataNodes_WithMissingRowData_OmitsTheProperty()
    {
        // Arrange
        var importRow = CreateRow(("Property1", "Value1")); // Property2 is missing
        var mappings = CreateResolvedMappings(
            ("TestClass", "C1", new[] { ("Property1", "TargetProperty1"), ("Property2", "TargetProperty2") }));

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        var node = Assert.Single(result);
        Assert.Single(node.Properties);
        Assert.Equal("Value1", node.Properties["TargetProperty1"]);
    }

    [Fact]
    public void GenerateMetadataNodes_WithNoMatchingColumn_ProducesNoNode()
    {
        // Arrange
        var importRow = CreateRow(("Property1", "Value1"));
        var mappings = CreateResolvedMappings(
            ("TestClass", "C1", new[] { ("OtherProperty", "TargetProperty") }));

        // Act
        var result = _service.GenerateMetadataNodes(importRow, mappings);

        // Assert
        Assert.Empty(result);
    }

    #endregion GenerateMetadataNodes Tests

    #region Helpers

    private const string IdentifierColumn = "RowId";

    private static ImportRow CreateRow(params (string Key, object? Value)[] data)
    {
        // Every row carries the identifying column the resolved mappings declare - without a value
        // there the row has no identity and produces no node at all.
        var cells = new Dictionary<string, object?> { { IdentifierColumn, "ROW-1" } };
        foreach (var (key, value) in data)
            cells[key] = value;

        return new ImportRow { Data = cells.ToDictionary(entry => entry.Key, entry => entry.Value!) };
    }

    /// <summary>
    /// What the resolver holds of one guideline: its domain identifier and version, and per
    /// classification its (classification property identifier, property identifier) pairs.
    /// </summary>
    private sealed record TestGuideline(
        string DomainIdentifier,
        string DomainVersion,
        params (string Identifier, (string Identifier, string? PropertyIdentifier)[] Properties)[] Classifications);

    /// <summary>
    /// Builds a guideline whose domain carries the given classifications, each with the given
    /// (identifier, name) properties. Code and name are not stored; they only keep the tests readable.
    /// </summary>
    private static TestGuideline CreateGuideline(
        params (string Identifier, string Code, (string Identifier, string Name)[] Properties)[] classifications) =>
        new(GuidelineId, GuidelineVersion, classifications
            // Classification property and assigned property carry the same identifier here, which
            // is the common case: a property used by a single classification. Where the two
            // differ, see the shared-property test.
            .Select(c => (c.Identifier, c.Properties.Select(p => (p.Identifier, (string?)p.Identifier)).ToArray()))
            .ToArray());

    /// <summary>
    /// A real <see cref="GuidelineResolver"/> over the given guidelines, as <see cref="GuidelineSource"/>
    /// builds it.
    /// </summary>
    private static IGuidelineResolver CreateResolver(params TestGuideline[] guidelines) =>
        new GuidelineResolver(guidelines.ToDictionary(
            guideline => (guideline.DomainIdentifier, guideline.DomainVersion),
            guideline => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>)guideline.Classifications.ToDictionary(
                classification => classification.Identifier,
                classification => (IReadOnlyDictionary<string, string?>)classification.Properties.ToDictionary(
                    property => property.Identifier, property => property.PropertyIdentifier))));

    private static IMappingDocument CreateDocument(params IMapping[] mappings)
    {
        var document = new MappingDocument();
        foreach (var mapping in mappings)
            document.Mappings.Add(mapping);

        return document;
    }

    private static IMapping CreateMapping(
        string sourceClassificationName,
        string targetClassificationIdentifier,
        params (string SourceParameter, string TargetPropertyIdentifier)[] parameters)
    {
        var mapping = new Mapping
        {
            SourceApplication = SourceSystems.Excel,
            ClassificationMap = new ClassificationMapping
            {
                SourceClassificationName = sourceClassificationName,
                TargetGuidelineId = GuidelineId,
                TargetGuidelineVersion = GuidelineVersion,
                TargetClassificationIdentifier = targetClassificationIdentifier,
                SourceIdentifierParameter = IdentifierColumn
            }
        };

        foreach (var (sourceParameter, targetPropertyIdentifier) in parameters)
        {
            mapping.ParameterMappings.Add(new ParameterMapping
            {
                SourceParameter = sourceParameter,
                TargetPropertyIdentifier = targetPropertyIdentifier
            });
        }

        return mapping;
    }

    /// <summary>
    /// Builds resolved mappings directly, for the node-generation tests that do not exercise
    /// resolution itself.
    /// </summary>
    private static ResolvedMappingDocument CreateResolvedMappings(
        params (string ClassType, string Code, (string SourceParameter, string PropertyName)[] Properties)[] mappings)
    {
        var resolved = new List<ResolvedClassificationMapping>();

        foreach (var (classType, code, properties) in mappings)
        {
            var targetPropertyNames = properties.ToDictionary(
                entry => entry.SourceParameter, entry => entry.PropertyName);

            resolved.Add(new ResolvedClassificationMapping(
                $"Source{classType}", classType, targetPropertyNames, IdentifierColumn));
        }

        return new ResolvedMappingDocument(resolved, []);
    }

    #endregion Helpers
}
