// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// What a caller may import: the properties one of their groups may write in the use case.
/// </summary>
public class ImportRightsTests
{
    private const string Building = "https://ibpdi.datacat.org/class/Building";

    private static readonly Guid UseCase = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    private static readonly Guid Planners = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Others = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IAccessCatalog _catalog = Substitute.For<IAccessCatalog>();

    // Never connected to: these tests read through the substituted catalog.
    private readonly ExcelImporterDbContext _unconnected = new(
        new DbContextOptionsBuilder<ExcelImporterDbContext>().UseNpgsql("Host=unused").Options);

    [Fact]
    public async Task InUseCase_MayWriteWhatAGroupMayWrite_AndNotWhatItMayOnlyRead()
    {
        Answer(_catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()), [Planners]);
        Answer(_catalog.GetEffectiveRightsAsync(UseCase, Arg.Any<IEnumerable<Guid>>(), Arg.Any<CancellationToken>()),
        [
            new ClassificationPropertyRight(Building, "Name", AccessRights.Write),
            new ClassificationPropertyRight(Building, "Area", AccessRights.Read),
        ]);

        var permission = await new ImportRights(_catalog, _unconnected).InUseCaseAsync(User("/Planners"), UseCase, Ct);

        Assert.True(permission.MayImport);
        Assert.True(permission.MayWrite(Building, "Name"));
        Assert.False(permission.MayWrite(Building, "Area"));
        await _catalog.Received(1).ResolveUserGroupIdsAsync(
            Arg.Is<IEnumerable<string>>(claims => claims.SequenceEqual(new[] { "/Planners" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InUseCase_WithoutAKnownGroup_PermitsNothing()
    {
        Answer(_catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()), []);

        var permission = await new ImportRights(_catalog, _unconnected).InUseCaseAsync(User(), UseCase, Ct);

        Assert.False(permission.MayImport);
    }

    [Fact]
    public async Task InUseCase_WithOnlyReadRights_PermitsNothing()
    {
        Answer(_catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()), [Planners]);
        Answer(_catalog.GetEffectiveRightsAsync(UseCase, Arg.Any<IEnumerable<Guid>>(), Arg.Any<CancellationToken>()),
            [new ClassificationPropertyRight(Building, "Name", AccessRights.Read)]);

        var permission = await new ImportRights(_catalog, _unconnected).InUseCaseAsync(User("/Planners"), UseCase, Ct);

        Assert.False(permission.MayImport);
    }

    [Fact]
    public async Task Importable_WithoutAKnownGroup_IsNone()
    {
        Answer(_catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()), []);

        var importable = await new ImportRights(_catalog, _unconnected).ImportableAsync(User(), [UseCase], Ct);

        Assert.Empty(importable);
    }

    [Fact]
    public async Task Importable_AreTheUseCasesWhereAGroupOfTheCallerMayWriteAProperty()
    {
        await using var database = await ProjectionDatabase.CreateAsync(services =>
            services.AddAccessProjection<ExcelImporterDbContext>(o =>
            {
                o.ConsumerGroup = "excel-importer-tests";
                o.BootstrapServers = "unused:9092";
            }).AddAccessProjector<ExcelImporterDbContext>());
        var writable = Guid.NewGuid();
        var readOnly = Guid.NewGuid();
        var othersOnly = Guid.NewGuid();
        var withoutRights = Guid.NewGuid();
        await database.InScopeAsync(async services =>
        {
            var projector = services.GetRequiredService<IAccessProjector>();
            await projector.ApplyAsync(new UserGroupUpserted { UserGroupId = Planners, Name = "Planners", Path = "/Planners" }, Ct);
            await projector.ApplyAsync(new UserGroupUpserted { UserGroupId = Others, Name = "Others", Path = "/Others" }, Ct);
            await projector.ApplyAsync(Rights(writable, Planners, ("Area", AccessRights.Read), ("Name", AccessRights.Write)), Ct);
            await projector.ApplyAsync(Rights(readOnly, Planners, ("Area", AccessRights.Read), ("Name", AccessRights.Read)), Ct);
            await projector.ApplyAsync(Rights(othersOnly, Others, ("Name", AccessRights.Write)), Ct);
            return true;
        });

        var (importable, mayImport, mayImportReadOnly) = await database.InScopeAsync(async services =>
        {
            var rights = new ImportRights(services.GetRequiredService<IAccessCatalog>(), services.GetRequiredService<ExcelImporterDbContext>());
            var user = User("/Planners");
            return (
                await rights.ImportableAsync(user, [writable, readOnly, othersOnly, withoutRights], Ct),
                await rights.MayImportAsync(user, writable, Ct),
                await rights.MayImportAsync(user, readOnly, Ct));
        });

        Assert.Equal([writable], importable);
        Assert.True(mayImport);
        Assert.False(mayImportReadOnly);
    }

    private static ClassificationRightsUpserted Rights(Guid useCase, Guid group, params (string Property, string Right)[] properties) => new()
    {
        UseCaseId = useCase,
        UserGroupId = group,
        ClassificationIdentifier = Building,
        Properties = [.. properties.Select(p => new PropertyRightContent { PropertyIdentifier = p.Property, Right = p.Right })],
    };

    private static ClaimsPrincipal User(params string[] groups) =>
        new(new ClaimsIdentity(groups.Select(group => new Claim("groups", group)), "test"));

    /// <summary>Answers a call with a value of whatever type it returns.</summary>
    private static void Answer<T>(Task<T> call, T value) => call.Returns(Task.FromResult(value));
}
