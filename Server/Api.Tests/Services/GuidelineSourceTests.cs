// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using global::Guideline.Model.Mapping.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mapping = global::Guideline.Model.Mapping.Model.Mapping;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// <see cref="GuidelineSource"/> against the guideline projection as the consumer fills it.
/// </summary>
public sealed class GuidelineSourceTests : IAsyncLifetime
{
    private static readonly Guid G1 = new("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid G2 = new("00000000-0000-0000-0000-0000000000b2");

    private ProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await ProjectionDatabase.CreateAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task HasGuidelinesAsync_WithoutAnyEvent_IsFalse()
    {
        Assert.False(await HasGuidelinesAsync());
    }

    [Fact]
    public async Task HasGuidelinesAsync_WithOnlyClassifications_IsFalse()
    {
        // Arrange
        await _database.ApplyAsync(Classification(G1, "ClassA"));

        // Act & Assert
        Assert.False(await HasGuidelinesAsync());
    }

    [Fact]
    public async Task HasGuidelinesAsync_AfterTheLastGuidelineWasDeleted_IsFalse()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), new GuidelineDeleted { GuidelineId = G1 });

        // Act & Assert
        Assert.False(await HasGuidelinesAsync());
    }

    [Fact]
    public async Task HasGuidelinesAsync_WithAHeader_IsTrue()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1));

        // Act & Assert
        Assert.True(await HasGuidelinesAsync());
    }

    [Fact]
    public async Task CreateResolverAsync_ResolvesClassificationAndProperty()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "ClassA", Property("prop-1")));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "ClassA"));

        // Assert
        Assert.Equal("ClassA", resolver.ResolveClassification("domain-a", "1.0", "ClassA"));
        Assert.True(resolver.TryResolveProperty("domain-a", "1.0", "ClassA", "prop-1", out var propertyIdentifier));
        Assert.Equal("prop-1", propertyIdentifier);
        Assert.False(resolver.TryResolveProperty("domain-a", "1.0", "ClassA", "missing", out _));
    }

    [Fact]
    public async Task CreateResolverAsync_WithoutClassificationProperties_ResolvesTheClassification()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "Empty"));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Empty"));

        // Assert
        Assert.Equal("Empty", resolver.ResolveClassification("domain-a", "1.0", "Empty"));
    }

    [Fact]
    public async Task CreateResolverAsync_WithClassificationsBeforeTheHeader_ResolvesThemOnceItArrives()
    {
        // Arrange
        await _database.ApplyAsync(Classification(G1, "ClassA"));
        var beforeHeader = await CreateResolverAsync(("domain-a", "1.0", "ClassA"));

        // Act
        await _database.ApplyAsync(Header(G1));
        var afterHeader = await CreateResolverAsync(("domain-a", "1.0", "ClassA"));

        // Assert
        Assert.Null(beforeHeader.ResolveClassification("domain-a", "1.0", "ClassA"));
        Assert.Equal("ClassA", afterHeader.ResolveClassification("domain-a", "1.0", "ClassA"));
    }

    [Fact]
    public async Task CreateResolverAsync_IsExact()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "ClassA", Property("prop-1")));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "classa"), ("DOMAIN-A", "1.0", "ClassA"), ("domain-a", "1.0", "ClassA"));

        // Assert
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "classa"));
        Assert.Null(resolver.ResolveClassification("DOMAIN-A", "1.0", "ClassA"));
        Assert.False(resolver.TryResolveProperty("domain-a", "1.0", "ClassA", "PROP-1", out _));
    }

    [Fact]
    public async Task CreateResolverAsync_WithASharedProperty_ReturnsTheAssignedPropertyIdentifier()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "Address", Property("Address/Country", "Country")));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Address"));

        // Assert
        Assert.True(resolver.TryResolveProperty("domain-a", "1.0", "Address", "Address/Country", out var propertyIdentifier));
        Assert.Equal("Country", propertyIdentifier);
    }

    [Fact]
    public async Task CreateResolverAsync_WithoutAnAssignedProperty_FindsTheClassificationPropertyWithoutAnIdentifier()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "Address", Property("Address/Country", null)));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Address"));

        // Assert
        Assert.True(resolver.TryResolveProperty("domain-a", "1.0", "Address", "Address/Country", out var propertyIdentifier));
        Assert.Null(propertyIdentifier);
    }

    [Fact]
    public async Task CreateResolverAsync_WithARepeatedIdentifier_KeepsTheFirst()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1),
            Classification(G1, "IfcWall", Property("IsExternal", "first"), Property("IsExternal", "second")));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "IfcWall"));

        // Assert
        resolver.TryResolveProperty("domain-a", "1.0", "IfcWall", "IsExternal", out var propertyIdentifier);
        Assert.Equal("first", propertyIdentifier);
    }

    [Fact]
    public async Task CreateResolverAsync_KeepsGuidelinesApart()
    {
        // Arrange - the same classification identifier in two guidelines.
        await _database.ApplyAsync(
            Header(G1, "domain-a"), Classification(G1, "Site", Property("Area", "AreaA")),
            Header(G2, "domain-b"), Classification(G2, "Site", Property("Area", "AreaB")));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Site"), ("domain-b", "1.0", "Site"));

        // Assert
        resolver.TryResolveProperty("domain-a", "1.0", "Site", "Area", out var fromA);
        resolver.TryResolveProperty("domain-b", "1.0", "Site", "Area", out var fromB);
        Assert.Equal(("AreaA", "AreaB"), (fromA, fromB));
    }

    [Fact]
    public async Task CreateResolverAsync_WithCollidingDomainVersion_UsesTheMostRecentlyUpdatedGuideline()
    {
        // Arrange - the delays keep two events from landing on the same timestamp.
        await _database.ApplyAsync(Header(G1), Classification(G1, "FromFirst"));
        await Task.Delay(20, TestContext.Current.CancellationToken);
        await _database.ApplyAsync(Header(G2), Classification(G2, "FromSecond"));
        var beforeUpdate = await CreateResolverAsync(("domain-a", "1.0", "FromFirst"), ("domain-a", "1.0", "FromSecond"));

        // Act - a later header of the first guideline makes it the most recently updated.
        await Task.Delay(20, TestContext.Current.CancellationToken);
        await _database.ApplyAsync(Header(G1) with { Name = "g-1 again" });
        var afterUpdate = await CreateResolverAsync(("domain-a", "1.0", "FromFirst"), ("domain-a", "1.0", "FromSecond"));

        // Assert
        Assert.Equal("FromSecond", beforeUpdate.ResolveClassification("domain-a", "1.0", "FromSecond"));
        Assert.Null(beforeUpdate.ResolveClassification("domain-a", "1.0", "FromFirst"));
        Assert.Equal("FromFirst", afterUpdate.ResolveClassification("domain-a", "1.0", "FromFirst"));
        Assert.Null(afterUpdate.ResolveClassification("domain-a", "1.0", "FromSecond"));
    }

    [Fact]
    public async Task CreateResolverAsync_SkipsAGuidelineWithoutDomainVersion()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1, version: null), Classification(G1, "ClassA"));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "ClassA"), ("domain-a", "", "ClassA"));

        // Assert
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "ClassA"));
        Assert.Null(resolver.ResolveClassification("domain-a", "", "ClassA"));
    }

    [Fact]
    public async Task CreateResolverAsync_SkipsReferencedOnlyAndDeletedClassifications()
    {
        // Arrange
        await _database.ApplyAsync(
            Header(G1),
            Classification(G1, "Gone"),
            Classification(G1, "Kept"),
            Classification(G1, "Parent"),
            new ClassificationDeleted { GuidelineId = G1, ClassificationIdentifier = "Gone" },
            new ClassificationUpserted
            {
                GuidelineId = G1,
                Classification = new ClassificationContent { Identifier = "Parent", ReferencedOnly = true },
            });

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Gone"), ("domain-a", "1.0", "Kept"), ("domain-a", "1.0", "Parent"));

        // Assert
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "Gone"));
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "Parent"));
        Assert.Equal("Kept", resolver.ResolveClassification("domain-a", "1.0", "Kept"));
    }

    [Fact]
    public async Task CreateResolverAsync_AfterTheGuidelineWasDeleted_ResolvesNothing()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "ClassA"), new GuidelineDeleted { GuidelineId = G1 });

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "ClassA"));

        // Assert
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "ClassA"));
    }

    [Fact]
    public async Task CreateResolverAsync_LoadsOnlyTheReferencedClassifications()
    {
        // Arrange
        await _database.ApplyAsync(Header(G1), Classification(G1, "Mapped"), Classification(G1, "NotMapped"));

        // Act
        var resolver = await CreateResolverAsync(("domain-a", "1.0", "Mapped"));

        // Assert
        Assert.Equal("Mapped", resolver.ResolveClassification("domain-a", "1.0", "Mapped"));
        Assert.Null(resolver.ResolveClassification("domain-a", "1.0", "NotMapped"));
    }

    private Task<bool> HasGuidelinesAsync() =>
        _database.InScopeAsync(services => CreateSource(services).HasGuidelinesAsync(TestContext.Current.CancellationToken));

    /// <summary>A resolver for a mapping document with one mapping per (domain, version, classification) target.</summary>
    private Task<IGuidelineResolver> CreateResolverAsync(params (string Domain, string Version, string Classification)[] targets)
    {
        var document = new MappingDocument();
        foreach (var (domain, version, classification) in targets)
        {
            document.Mappings.Add(new Mapping
            {
                ClassificationMap = new ClassificationMapping
                {
                    TargetGuidelineId = domain,
                    TargetGuidelineVersion = version,
                    TargetClassificationIdentifier = classification,
                },
            });
        }

        return _database.InScopeAsync(services =>
            CreateSource(services).CreateResolverAsync(document, TestContext.Current.CancellationToken));
    }

    private static GuidelineSource CreateSource(IServiceProvider services) =>
        new(services.GetRequiredService<IGuidelineQueries>(), NullLogger<GuidelineSource>.Instance);

    private static GuidelineUpserted Header(Guid guidelineId, string domain = "domain-a", string? version = "1.0") =>
        new()
        {
            GuidelineId = guidelineId,
            Name = guidelineId.ToString("D"),
            Domain = new GuidelineElement { Identifier = domain, Version = version },
        };

    private static ClassificationUpserted Classification(
        Guid guidelineId, string identifier, params ClassificationPropertyContent[] properties) =>
        new()
        {
            GuidelineId = guidelineId,
            Classification = new ClassificationContent { Identifier = identifier, Properties = properties },
        };

    private static ClassificationPropertyContent Property(string identifier) => Property(identifier, identifier);

    private static ClassificationPropertyContent Property(string identifier, string? propertyIdentifier) =>
        new()
        {
            Identifier = identifier,
            Property = propertyIdentifier is null ? null : new PropertyContent { Identifier = propertyIdentifier },
        };
}
