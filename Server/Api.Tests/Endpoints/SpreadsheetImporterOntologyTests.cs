// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Endpoints.Import;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.ExcelImporter.Api.Tests.Endpoints;

/// <summary>
/// The precondition on the ontology projection, against the real catalog: an upload is rejected
/// with 409 until the projection holds an ontology.
/// </summary>
public sealed class SpreadsheetImporterOntologyTests : IAsyncLifetime
{
    private static readonly Guid Ontology = new("00000000-0000-0000-0000-0000000000a1");

    private readonly IGuidelineSource _guidelineSource = Substitute.For<IGuidelineSource>();
    private readonly IExcelProcessingService _excelService = Substitute.For<IExcelProcessingService>();
    private ProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await ProjectionDatabase.CreateAsync();
        _guidelineSource.HasGuidelinesAsync(Arg.Any<CancellationToken>()).Returns(true);
        // The first step after the preconditions; a 400 with this message shows they passed.
        _excelService.ProcessExcelFileAsync(Arg.Any<IFormFile>()).ThrowsAsync(new InvalidOperationException("Not an Excel file."));
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task ImportAsync_WithoutAnOntology_AnswersConflict()
    {
        // Act
        var statusCode = await ImportAsync();

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, statusCode);
    }

    [Fact]
    public async Task ImportAsync_WithAnOntology_PassesThePrecondition()
    {
        // Arrange
        await _database.ApplyAsync(new OntologyUpserted { OntologyId = Ontology, Name = "IBPDI" });

        // Act
        var statusCode = await ImportAsync();

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, statusCode);
    }

    [Fact]
    public async Task ImportAsync_AfterTheLastOntologyWasDeleted_AnswersConflict()
    {
        // Arrange
        await _database.ApplyAsync(
            new OntologyUpserted { OntologyId = Ontology, Name = "IBPDI" },
            new OntologyDeleted { OntologyId = Ontology });

        // Act
        var statusCode = await ImportAsync();

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, statusCode);
    }

    private Task<int?> ImportAsync() => _database.InScopeAsync(async services =>
    {
        var importer = new SpreadsheetImporter(
            Substitute.For<IImportProcessingService>(),
            Substitute.For<IImportDeliveryService>(),
            _excelService,
            Substitute.For<IMappingFileService>(),
            _guidelineSource,
            services.GetRequiredService<IOntologyCatalog>(),
            services.GetRequiredService<ExcelImporterDbContext>(),
            new MemoryTrim(NullLogger<MemoryTrim>.Instance),
            NullLogger<SpreadsheetImporter>.Instance);

        var result = await importer.ImportAsync(
            new ImportSource { Id = Guid.NewGuid(), UseCaseId = Guid.NewGuid() },
            Substitute.For<IFormFile>(),
            Substitute.For<IFormFile>(),
            isNewSource: true,
            actor: ImportActor.None,
            TestContext.Current.CancellationToken);

        return (result as IStatusCodeHttpResult)?.StatusCode;
    });
}
