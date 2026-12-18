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
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using FastEndpoints.Testing;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection.Testing;
using global::Guideline.Model.Mapping.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Gaeco.ExcelImporter.Api.Tests.Endpoints;

/// <summary>
/// The HTTP contract of <c>api/import</c> as the client relies on it - routes, status codes and
/// response bodies - which the move from the MVC controller to FastEndpoints had to keep.
/// </summary>
/// <remarks>
/// One class, so the tests arranging the shared substitutes never run in parallel with each other.
/// </remarks>
public sealed class ImportEndpointsTests(ExcelImporterApp app) : TestBase<ExcelImporterApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected override ValueTask SetupAsync()
    {
        app.ResetSubstitutes();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Upload_WithoutAnyField_AnswersAValidationProblemNamingEveryField()
    {
        using var form = new MultipartFormDataContent { { new StringContent("x"), "unrelated" } };

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var body = await ReadJson(response);
        Assert.Equal("One or more validation errors occurred.", body.RootElement.GetProperty("title").GetString());
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.True(body.RootElement.TryGetProperty("traceId", out _));

        var errors = body.RootElement.GetProperty("errors");
        Assert.Equal("The excelFile field is required.", errors.GetProperty("excelFile")[0].GetString());
        Assert.Equal("The mappingFile field is required.", errors.GetProperty("mappingFile")[0].GetString());
        Assert.Equal("The useCaseId field is required.", errors.GetProperty("useCaseId")[0].GetString());
    }

    [Fact]
    public async Task Upload_WithoutAFormBody_AnswersAValidationProblem()
    {
        var response = await app.Authenticated.PostAsync("api/import/upload", content: null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(3, body.RootElement.GetProperty("errors").EnumerateObject().Count());
    }

    [Fact]
    public async Task Upload_WithAMalformedUseCaseId_AnswersTheMessageAsAJsonString()
    {
        using var form = Form(useCaseId: "not-a-guid");

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertJsonString(response, "useCaseId must be provided as a GUID.");
    }

    [Fact]
    public async Task Upload_BeforeAGuidelineWasConsumed_AnswersConflict()
    {
        app.GuidelineSource.HasGuidelinesAsync(Arg.Any<CancellationToken>()).Returns(false);
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertJsonString(response, "No guideline has been consumed yet. Upload a guideline to the GuidelineService first.");
    }

    [Fact]
    public async Task Upload_BeforeAnOntologyWasConsumed_AnswersConflict()
    {
        ArrangeConsumedGuidelineAndOntology();
        app.OntologyCatalog.GetVersionAsync(Arg.Any<CancellationToken>()).Returns(new OntologyProjectionVersion(0, null));
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertJsonString(response, "No ontology has been consumed yet. Upload an ontology to the OntologyService first.");
    }

    [Fact]
    public async Task Upload_WithAnUnreadableFile_AnswersTheReadersMessage()
    {
        ArrangeConsumedGuidelineAndOntology();
        app.ExcelService.ProcessExcelFileAsync(Arg.Any<IFormFile>()).ThrowsAsync(new InvalidOperationException("Not an Excel file."));
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertJsonString(response, "Not an Excel file.");
    }

    [Theory]
    [InlineData("api/import/upload")]
    [InlineData("api/import/check")]
    public async Task Upload_WithAWorksheetThatTurnsOutMalformedWhileItsRowsAreRead_AnswersBadRequest(string path)
    {
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        app.ImportService
            .ProcessGraphDataModelsAsync(Arg.Any<IEnumerable<ImportRow>>(), Arg.Any<IMappingDocument>(), Arg.Any<IGuidelineResolver>(), Arg.Any<CancellationToken>(), Arg.Any<Func<string, string, bool>?>())
            .ThrowsAsync(new FileFormatException("The Excel file could not be read: unexpected end of file."));
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync(path, form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertJsonString(response, "The Excel file could not be read: unexpected end of file.");
    }

    [Fact]
    public async Task Upload_WhenNothingWasMapped_AnswersTheRowCountAndUnresolvedReferences()
    {
        ArrangeImport(rows: 2, models: 0, unresolved: ["Building.Height"]);
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.StartsWith("Processed 2 row(s), none of which produced any nodes.", body.RootElement.GetProperty("message").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("processedRowCount").GetInt32());
        Assert.Equal("Building.Height", body.RootElement.GetProperty("unresolvedReferences")[0].GetString());
    }

    [Fact]
    public async Task Upload_DeliversTheRowsAndAnswersTheSummary()
    {
        var useCaseId = Guid.NewGuid();
        ArrangeImport(rows: 3, models: 2, unresolved: ["Building.Height"]);
        var batch = Batch(useCaseId);
        Deliver(useCaseId)
            .Returns(Result(nodes: 4, relations: 1, added: 4, events: 5, batch: batch));
        // Braced: any spelling of the GUID is taken.
        using var form = Form(useCaseId: useCaseId.ToString("B"));

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJson(response);
        var root = body.RootElement;
        Assert.Equal(
            ["importSourceId", "fileName", "processedRowCount", "importedRowCount", "nodeCount", "relationCount",
             "withdrawnNodeCount", "publishedEventCount", "unresolvedReferences", "removedRelationCount",
             "unchangedNodeCount", "unchangedRelationCount", "addedNodeCount", "updatedNodeCount",
             "addedRelationCount", "batch"],
            root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("portfolio.xlsx", root.GetProperty("fileName").GetString());
        Assert.Equal(3, root.GetProperty("processedRowCount").GetInt32());
        Assert.Equal(2, root.GetProperty("importedRowCount").GetInt32());
        Assert.Equal(4, root.GetProperty("nodeCount").GetInt32());
        Assert.Equal(1, root.GetProperty("relationCount").GetInt32());
        Assert.Equal(0, root.GetProperty("withdrawnNodeCount").GetInt32());
        Assert.Equal(5, root.GetProperty("publishedEventCount").GetInt32());
        Assert.Equal(4, root.GetProperty("addedNodeCount").GetInt32());
        Assert.Equal("Building.Height", root.GetProperty("unresolvedReferences")[0].GetString());
        Assert.Equal(batch.BatchId, root.GetProperty("batch").GetProperty("batchId").GetGuid());
        Assert.Equal("sent", root.GetProperty("batch").GetProperty("status").GetString());

        // The batch is attributed to the token's sub.
        await app.DeliveryService.Received(1).DeliverAsync(
            useCaseId, Arg.Any<Guid>(), "portfolio.xlsx", Arg.Any<CollapsedImport>(),
            Arg.Is<ImportActor?>(actor => actor!.Sub == TestAuthHandler.Sub),
            false, Arg.Any<Func<string, string, bool>?>(), Arg.Any<CancellationToken>());

        var stored = await WithDb(db => db.ImportSources.AsNoTracking()
            .SingleAsync(source => source.Id == root.GetProperty("importSourceId").GetGuid(), Ct));
        Assert.Equal(useCaseId, stored.UseCaseId);
        Assert.Equal("portfolio.xlsx", stored.FileName);
        Assert.Equal("portfolio.mapping", stored.MappingFileName);
    }

    [Fact]
    public async Task Upload_WhenTheDeliveryFails_AnswersAnUnexpectedErrorAndForgetsTheSource()
    {
        var useCaseId = Guid.NewGuid();
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        Deliver(useCaseId)
            .ThrowsAsync(new InvalidOperationException("Broker down."));
        using var form = Form(useCaseId: useCaseId.ToString("D"));

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await AssertJsonString(response, "An unexpected error occurred.");
        Assert.False(await WithDb(db => db.ImportSources.AnyAsync(source => source.UseCaseId == useCaseId, Ct)));
    }

    [Fact]
    public async Task Upload_WithAnUnknownOutcome_AnswersTheBatchWithItsReason_AndKeepsTheSource()
    {
        var useCaseId = Guid.NewGuid();
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        Deliver(useCaseId)
            .Returns(Result(nodes: 1, relations: 0, batch: Batch(useCaseId, status: ImportBatchStatus.Unknown, reasons: ["Import the file again."])));
        using var form = Form(useCaseId: useCaseId.ToString("D"));

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        // The client shows the reason; the spreadsheet stays, so that importing it again settles it.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal("unknown", body.RootElement.GetProperty("batch").GetProperty("status").GetString());
        Assert.Equal("Import the file again.", body.RootElement.GetProperty("batch").GetProperty("reasons")[0].GetString());
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(
            source => source.Id == body.RootElement.GetProperty("importSourceId").GetGuid(), Ct)));
    }

    [Fact]
    public async Task Replace_WithAnUnknownOutcome_DoesNotRecordTheNewFile()
    {
        var source = await Seed(Guid.NewGuid(), "old.xlsx", DateTimeOffset.UtcNow.AddDays(-1));
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        Deliver(source.UseCaseId, source.Id)
            .Returns(Result(nodes: 1, relations: 0, batch: Batch(source.UseCaseId, sourceId: source.Id, status: ImportBatchStatus.Unknown)));
        using var form = Form(excelName: "renamed.xlsx");

        var response = await app.Authenticated.PutAsync($"api/import/{source.Id}", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await WithDb(db => db.ImportSources.AsNoTracking().SingleAsync(candidate => candidate.Id == source.Id, Ct));
        Assert.Equal("old.xlsx", stored.FileName);
    }

    [Fact]
    public async Task Replace_WithoutFiles_AnswersAValidationProblem()
    {
        using var form = new MultipartFormDataContent { { new StringContent("x"), "unrelated" } };

        var response = await app.Authenticated.PutAsync($"api/import/{Guid.NewGuid()}", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(["excelFile", "mappingFile"], body.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name));
    }

    [Fact]
    public async Task Replace_AnUnknownSpreadsheet_AnswersNotFound()
    {
        var id = Guid.NewGuid();
        using var form = Form();

        var response = await app.Authenticated.PutAsync($"api/import/{id}", form, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertJsonString(response, $"No spreadsheet is known under ID {id}.");
    }

    [Fact]
    public async Task Replace_DeliversIntoTheExistingSourceAndRecordsTheNewFile()
    {
        var source = await Seed(Guid.NewGuid(), "old.xlsx", DateTimeOffset.UtcNow.AddDays(-1));
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        Deliver(source.UseCaseId, source.Id)
            .Returns(Result(nodes: 1, relations: 0, withdrawn: 2, batch: Batch(source.UseCaseId, sourceId: source.Id)));
        using var form = Form(excelName: "renamed.xlsx");

        var response = await app.Authenticated.PutAsync($"api/import/{source.Id}", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(source.Id, body.RootElement.GetProperty("importSourceId").GetGuid());
        Assert.Equal("renamed.xlsx", body.RootElement.GetProperty("fileName").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("withdrawnNodeCount").GetInt32());

        var stored = await WithDb(db => db.ImportSources.AsNoTracking().SingleAsync(candidate => candidate.Id == source.Id, Ct));
        Assert.Equal("renamed.xlsx", stored.FileName);
        Assert.True(stored.UpdatedAt > source.UpdatedAt);
    }

    [Fact]
    public async Task List_FiltersByUseCase_MostRecentlyImportedFirst()
    {
        var useCaseId = Guid.NewGuid();
        var older = await Seed(useCaseId, "older.xlsx", DateTimeOffset.UtcNow.AddHours(-2));
        var newer = await Seed(useCaseId, "newer.xlsx", DateTimeOffset.UtcNow.AddHours(-1));
        await Seed(Guid.NewGuid(), "elsewhere.xlsx", DateTimeOffset.UtcNow);

        var response = await app.Authenticated.GetAsync($"api/import?useCaseId={useCaseId}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        var entries = body.RootElement.EnumerateArray().ToList();
        Assert.Equal([newer.Id, older.Id], entries.Select(entry => entry.GetProperty("id").GetGuid()));
        Assert.Equal(
            ["id", "useCaseId", "fileName", "mappingFileName", "createdAt", "updatedAt", "hasMapping", "sheetName", "nodeCount", "relationCount", "batch"],
            entries[0].EnumerateObject().Select(property => property.Name));
        Assert.Equal(useCaseId.ToString("D"), entries[0].GetProperty("useCaseId").GetString());
    }

    [Fact]
    public async Task List_WithoutFilter_ListsEverySpreadsheet()
    {
        var first = await Seed(Guid.NewGuid(), "a.xlsx", DateTimeOffset.UtcNow);
        var second = await Seed(Guid.NewGuid(), "b.xlsx", DateTimeOffset.UtcNow);

        var response = await app.Authenticated.GetAsync("api/import", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        var ids = body.RootElement.EnumerateArray().Select(entry => entry.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(first.Id, ids);
        Assert.Contains(second.Id, ids);
    }

    [Fact]
    public async Task List_FilteredByAUseCaseIdThatIsNoGuid_ListsNothing()
    {
        await Seed(Guid.NewGuid(), "a.xlsx", DateTimeOffset.UtcNow);

        var response = await app.Authenticated.GetAsync("api/import?useCaseId=not-a-guid", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Empty(body.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Delete_AnUnknownSpreadsheet_AnswersNotFound()
    {
        var id = Guid.NewGuid();

        var response = await app.Authenticated.DeleteAsync($"api/import/{id}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertJsonString(response, $"No spreadsheet is known under ID {id}.");
    }

    [Fact]
    public async Task Delete_SendsTheEmptyBatch_AndRemovesTheSpreadsheet()
    {
        var source = await Seed(Guid.NewGuid(), "gone.xlsx", DateTimeOffset.UtcNow);
        var batch = Batch(source.UseCaseId, sourceId: source.Id);
        app.DeliveryService
            .WithdrawAllAsync(source.UseCaseId, source.Id, "gone.xlsx", Arg.Any<ImportActor?>(), Arg.Any<CancellationToken>())
            .Returns(new WithdrawalResult(batch, 7));

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(["importSourceId", "fileName", "withdrawnNodeCount", "batch"], body.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(source.Id, body.RootElement.GetProperty("importSourceId").GetGuid());
        Assert.Equal("gone.xlsx", body.RootElement.GetProperty("fileName").GetString());
        Assert.Equal(7, body.RootElement.GetProperty("withdrawnNodeCount").GetInt32());
        Assert.Equal(batch.BatchId, body.RootElement.GetProperty("batch").GetProperty("batchId").GetGuid());
        Assert.False(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task Delete_OfASpreadsheetThatNeverReachedTheGraph_RemovesItAtOnce()
    {
        var source = await Seed(Guid.NewGuid(), "rejected.xlsx", DateTimeOffset.UtcNow);
        app.DeliveryService
            .WithdrawAllAsync(source.UseCaseId, source.Id, "rejected.xlsx", Arg.Any<ImportActor?>(), Arg.Any<CancellationToken>())
            .Returns(new WithdrawalResult(null, 0));

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task Delete_WhenTheBatchCannotBeSent_Is503_AndKeepsTheSpreadsheet()
    {
        var source = await Seed(Guid.NewGuid(), "busy.xlsx", DateTimeOffset.UtcNow);
        app.DeliveryService
            .WithdrawAllAsync(source.UseCaseId, source.Id, "busy.xlsx", Arg.Any<ImportActor?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Broker down."));

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task Delete_WithAnUnknownOutcome_Is503_AndKeepsTheSpreadsheet()
    {
        var source = await Seed(Guid.NewGuid(), "maybe.xlsx", DateTimeOffset.UtcNow);
        app.DeliveryService
            .WithdrawAllAsync(source.UseCaseId, source.Id, "maybe.xlsx", Arg.Any<ImportActor?>(), Arg.Any<CancellationToken>())
            .Returns(new WithdrawalResult(Batch(source.UseCaseId, sourceId: source.Id, status: ImportBatchStatus.Unknown), 3));

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertJsonString(response, "It is not known whether the removal of maybe.xlsx reached the event router. The spreadsheet stays; remove it again.");
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task Batch_AnswersItsStatusAndReasons()
    {
        var useCaseId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        await WithDb(async db =>
        {
            db.ImportBatches.Add(new ImportBatch
            {
                Id = batchId,
                ImportSourceId = Guid.NewGuid(),
                UseCaseId = useCaseId,
                Status = ImportBatchStatus.Failed,
                FileName = "portfolio.xlsx",
                Reasons = ["Sending the batch failed: Broker down."],
                StartedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync(Ct);
        });

        var response = await app.Authenticated.GetAsync($"api/import/batches/{batchId}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal("failed", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("Sending the batch failed: Broker down.", body.RootElement.GetProperty("reasons")[0].GetString());
    }

    [Fact]
    public async Task Batch_Unknown_Is404()
    {
        var response = await app.Authenticated.GetAsync($"api/import/batches/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("DELETE", "api/import/not-a-guid")]
    [InlineData("PUT", "api/import/not-a-guid")]
    public async Task Routes_WithAnIdThatIsNoGuid_AnswerNotFound(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await app.Authenticated.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "api/import/upload")]
    [InlineData("PUT", "api/import/{id:guid}")]
    public void UploadEndpoints_AcceptMultipartBodiesUpTo128MB(string method, string pattern)
    {
        var endpoint = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText?.TrimStart('/') == pattern
                && candidate.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        Assert.Equal(128L * 1024 * 1024, endpoint.Metadata.GetMetadata<IFormOptionsMetadata>()?.MultipartBodyLengthLimit);
    }

    [Fact]
    public async Task Check_OfAnUpdate_AnswersWhatWouldChange_WithoutDeliveringOrRecording()
    {
        var useCaseId = Guid.NewGuid();
        var source = await Seed(useCaseId, "portfolio.xlsx", DateTimeOffset.UtcNow.AddDays(-1));
        ArrangeImport(rows: 3, models: 2, unresolved: []);
        app.DeliveryService
            .PreviewAsync(useCaseId, source.Id, Arg.Any<CollapsedImport>(), Arg.Any<Func<string, string, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(new DeliveryPreview(Added: 1, Updated: 2, RemovedCount: 1, Removed: [new SourceNodeKey("Building", "B-104")], RelationsAdded: 0, RelationsRemoved: 0, Unchanged: 4));
        using var form = Form(excelName: "renamed.xlsx");
        form.Add(new StringContent(source.Id.ToString()), "importSourceId");

        var response = await app.Authenticated.PostAsync("api/import/check", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        var root = body.RootElement;
        Assert.Equal(3, root.GetProperty("processedRowCount").GetInt32());
        Assert.Equal(2, root.GetProperty("importedRowCount").GetInt32());
        Assert.Equal(1, root.GetProperty("addedCount").GetInt32());
        Assert.Equal(2, root.GetProperty("updatedCount").GetInt32());
        Assert.Equal(1, root.GetProperty("removedCount").GetInt32());
        Assert.Equal(4, root.GetProperty("unchangedCount").GetInt32());
        Assert.False(root.TryGetProperty("keptCount", out _));
        Assert.Equal("B-104", root.GetProperty("removed")[0].GetProperty("sourceId").GetString());

        await app.DeliveryService.DidNotReceiveWithAnyArgs().DeliverAsync(default!, default, default!, default!, default, default, default, default);
        var stored = await WithDb(db => db.ImportSources.AsNoTracking().SingleAsync(candidate => candidate.Id == source.Id, Ct));
        Assert.Equal("portfolio.xlsx", stored.FileName);
    }

    [Fact]
    public async Task Check_WithoutUseCaseOrSpreadsheet_AnswersAValidationProblem()
    {
        using var form = Form();

        var response = await app.Authenticated.PostAsync("api/import/check", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Check_OfAnUnknownSpreadsheet_Is404()
    {
        using var form = Form();
        form.Add(new StringContent(Guid.NewGuid().ToString()), "importSourceId");

        var response = await app.Authenticated.PostAsync("api/import/check", form, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Check_IntoAUseCaseIdThatIsNoGuid_Is404()
    {
        using var form = Form(useCaseId: "not-a-guid");

        var response = await app.Authenticated.PostAsync("api/import/check", form, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertJsonString(response, "Use case not-a-guid does not exist.");
    }

    [Fact]
    public async Task Replace_KeepingMissing_TellsTheDeliveryToKeepThem()
    {
        var useCaseId = Guid.NewGuid();
        var source = await Seed(useCaseId, "portfolio.xlsx", DateTimeOffset.UtcNow.AddDays(-1));
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        Deliver(useCaseId, source.Id, keepMissing: true)
            .Returns(Result(nodes: 1, relations: 0));
        using var form = Form();
        form.Add(new StringContent("true"), "keepMissing");

        var response = await app.Authenticated.PutAsync($"api/import/{source.Id}", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Deliver(useCaseId, source.Id, keepMissing: true, received: true);
    }

    [Fact]
    public async Task Replace_WithoutAMapping_AppliesTheOneKeptFromLastTime()
    {
        var useCaseId = Guid.NewGuid();
        var source = await Seed(useCaseId, "portfolio.xlsx", DateTimeOffset.UtcNow.AddDays(-1));
        await WithDb(async db =>
        {
            var stored = await db.ImportSources.SingleAsync(candidate => candidate.Id == source.Id, Ct);
            stored.MappingDocument = [1, 2, 3];
            return await db.SaveChangesAsync(Ct);
        });
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        app.MappingFileService.ParseMappingDocument(Arg.Any<byte[]>()).Returns(Substitute.For<IMappingDocument>());
        Deliver(useCaseId, source.Id)
            .Returns(Result(nodes: 1, relations: 0));
        using var form = new MultipartFormDataContent();
        form.Add(File("xlsx-bytes"), "excelFile", "portfolio.xlsx");

        var response = await app.Authenticated.PutAsync($"api/import/{source.Id}", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        app.MappingFileService.Received(1).ParseMappingDocument(Arg.Is<byte[]>(content => content.SequenceEqual(new byte[] { 1, 2, 3 })));
        await app.MappingFileService.DidNotReceiveWithAnyArgs().ParseMappingDocumentAsync(default!);
    }

    [Fact]
    public async Task Replace_WithoutAMapping_AndNoneKept_AnswersAValidationProblem()
    {
        var source = await Seed(Guid.NewGuid(), "portfolio.xlsx", DateTimeOffset.UtcNow);
        using var form = new MultipartFormDataContent();
        form.Add(File("xlsx-bytes"), "excelFile", "portfolio.xlsx");

        var response = await app.Authenticated.PutAsync($"api/import/{source.Id}", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Removal_AnswersWhatWouldBeDeleted_WithoutDeleting()
    {
        var source = await Seed(Guid.NewGuid(), "certificates.xlsx", DateTimeOffset.UtcNow);
        app.DeliveryService
            .PreviewWithdrawAllAsync(source.UseCaseId, source.Id, Arg.Any<CancellationToken>())
            .Returns(new RemovalPreview(new Dictionary<string, int> { ["Address"] = 2, ["Certificate"] = 5 }, RelationsRemoved: 1));

        var response = await app.Authenticated.GetAsync($"api/import/{source.Id}/removal", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        var root = body.RootElement;
        Assert.Equal(7, root.GetProperty("removedCount").GetInt32());
        Assert.Equal("Certificate", root.GetProperty("removedByClassification")[0].GetProperty("classificationIdentifier").GetString());
        Assert.False(root.TryGetProperty("keptCount", out _));
        Assert.Equal(1, root.GetProperty("relationsRemovedCount").GetInt32());
        await app.DeliveryService.DidNotReceiveWithAnyArgs().WithdrawAllAsync(default!, default, default!, default, default);
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task Upload_IntoAUseCaseTheCallerMayNotWriteTo_Is403_AndDeliversNothing()
    {
        app.Rights.Permission = ImportPermission.Of([]);
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        using var form = Form(useCaseId: Guid.NewGuid().ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await app.DeliveryService.DidNotReceiveWithAnyArgs().DeliverAsync(default!, default, default!, default!, default, default, default, default);
    }

    [Fact]
    public async Task Delete_InAUseCaseTheCallerMayNotWriteTo_Is403_AndKeepsTheSpreadsheet()
    {
        var source = await Seed(Guid.NewGuid(), "portfolio.xlsx", DateTimeOffset.UtcNow);
        app.Rights.Permission = ImportPermission.Of([]);

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task UseCases_TheAppIsNotAssignedTo_AreNotListed()
    {
        var assignedId = Guid.NewGuid();
        var unassignedId = Guid.NewGuid();
        using (var scope = app.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IUseCaseProjector>();
            await projector.ApplyAsync(new UseCaseUpserted { UseCaseId = assignedId, Name = "Assigned" }, Ct);
            await projector.ApplyAsync(new UseCaseUpserted { UseCaseId = unassignedId, Name = "Not assigned" }, Ct);
        }
        app.Assigned.Unassigned = new HashSet<Guid> { unassignedId };

        var listed = await app.Authenticated.GetAsync("api/usecases", Ct);
        var assigned = await app.Authenticated.GetAsync("api/usecases/assigned", Ct);

        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var list = await ReadJson(listed);
        var ids = list.RootElement.EnumerateArray().Select(useCase => useCase.GetProperty("id").GetString()).ToList();
        Assert.Contains(assignedId.ToString("D"), ids);
        Assert.DoesNotContain(unassignedId.ToString("D"), ids);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        using var count = await ReadJson(assigned);
        Assert.True(count.RootElement.GetProperty("count").GetInt32() >= 1);
    }

    [Fact]
    public async Task Upload_IntoAUseCaseTheAppIsNotAssignedTo_Is403_AndReadsNothing()
    {
        var useCaseId = Guid.NewGuid();
        app.Assigned.Unassigned = new HashSet<Guid> { useCaseId };
        ArrangeImport(rows: 1, models: 1, unresolved: []);
        using var form = Form(useCaseId: useCaseId.ToString());

        var response = await app.Authenticated.PostAsync("api/import/upload", form, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("not assigned", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await app.ExcelService.DidNotReceiveWithAnyArgs().ProcessExcelFileAsync(default!);
        await app.DeliveryService.DidNotReceiveWithAnyArgs().DeliverAsync(default!, default, default!, default!, default, default, default, default);
    }

    [Fact]
    public async Task Delete_InAUseCaseTheAppIsNotAssignedTo_Is403_AndKeepsTheSpreadsheet()
    {
        var source = await Seed(Guid.NewGuid(), "portfolio.xlsx", DateTimeOffset.UtcNow);
        app.Assigned.Unassigned = new HashSet<Guid> { source.UseCaseId };

        var response = await app.Authenticated.DeleteAsync($"api/import/{source.Id}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await app.DeliveryService.DidNotReceiveWithAnyArgs().WithdrawAllAsync(default!, default, default!, default, default);
        Assert.True(await WithDb(db => db.ImportSources.AnyAsync(candidate => candidate.Id == source.Id, Ct)));
    }

    [Fact]
    public async Task TheSentFile_IsWrittenWithArrays_AndReplacesTheOneBefore_InPostgreSql()
    {
        // The set-based statements of a whole file, through the endpoint.
        var useCaseId = Guid.NewGuid();
        var source = await Seed(useCaseId, "portfolio.xlsx", DateTimeOffset.UtcNow);
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportBatchService>.Instance;
        var building = Guid.NewGuid();
        var address = Guid.NewGuid();

        async Task<BatchReport> Send(CollapsedImport delivery, bool keepMissing = false)
        {
            var batchId = Guid.NewGuid();
            await WithDb(async db =>
            {
                await new ImportBatchService(db, logger).StartAsync(
                    new ImportBatch { Id = batchId, ImportSourceId = source.Id, UseCaseId = useCaseId, StartedAt = DateTimeOffset.UtcNow },
                    Ct);
                return 0;
            });
            return await WithDb(db => new ImportBatchService(db, logger).CompleteAsync(batchId, delivery, keepMissing, Ct));
        }

        await Send(SentFile(building, address, "LINDENHOF", withAddress: true));
        var status = await Send(SentFile(building, address, "LINDENHOF II", withAddress: false));
        var nodes = await WithDb(db => new ImportBatchService(db, logger).SentNodesAsync(source.Id).ToListAsync(Ct).AsTask());
        var relations = await WithDb(db => new ImportBatchService(db, logger).SentRelationsAsync(source.Id).ToListAsync(Ct).AsTask());

        Assert.Equal(ImportBatchStatus.Sent, status.Status);
        Assert.Equal("""{"Name":"LINDENHOF II"}""", Assert.Single(nodes).ValuesJson);
        Assert.Empty(relations);

        // Keeping what the file no longer has replaces only the nodes it has again, and adds to the relations.
        await Send(SentFile(building, address, "LINDENHOF", withAddress: true));
        var kept = SentFile(building, address, "LINDENHOF III", withAddress: false);
        kept.Nodes[0].SentBefore = true;
        await Send(kept, keepMissing: true);
        nodes = await WithDb(db => new ImportBatchService(db, logger).SentNodesAsync(source.Id).ToListAsync(Ct).AsTask());
        relations = await WithDb(db => new ImportBatchService(db, logger).SentRelationsAsync(source.Id).ToListAsync(Ct).AsTask());

        Assert.Equal(
            [("Address", """{"Street":"Hauptstr. 1"}"""), ("Building", """{"Name":"LINDENHOF III"}""")],
            nodes.Select(node => (node.ClassificationIdentifier, node.ValuesJson)).Order());
        Assert.Equal([new RelationKey(address, "hasAddress", building)], relations);
    }

    /// <summary>A file of a building and, if asked for, its address, with their GUIDs.</summary>
    private static CollapsedImport SentFile(Guid building, Guid address, string name, bool withAddress)
    {
        var model = new GraphDataModel
        {
            Nodes = [new Node { Id = "B-1", ClassificationIdentifier = "Building", Properties = new() { ["Name"] = name } }],
        };
        if (withAddress)
        {
            model.Nodes.Add(new Node { Id = "B-1", ClassificationIdentifier = "Address", Properties = new() { ["Street"] = "Hauptstr. 1" } });
            model.Relations.Add(new NodeRelation
            {
                Subject = new NodeRef { Id = "B-1", ClassificationIdentifier = "Address" },
                PropertyUri = "hasAddress",
                Object = new NodeRef { Id = "B-1", ClassificationIdentifier = "Building" },
            });
        }

        var file = CollapsedImport.From([model]);
        file.Nodes[0].NodeId = building;
        if (withAddress)
            file.Nodes[1].NodeId = address;
        return file;
    }

    [Fact]
    public async Task Identities_AreAssignedOnce_InPostgreSql()
    {
        var key = new SourceNodeKey("https://ibpdi.datacat.org/class/Building", $"B-{Guid.NewGuid():N}");
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportIdentityService>.Instance;

        var first = await WithDb(db => new ImportIdentityService(db, logger).AssignIdentities([key], Ct));
        var second = await WithDb(db => new ImportIdentityService(db, logger).AssignIdentities([key], Ct));

        Assert.Equal(first[key], second[key]);
    }

    [Fact]
    public async Task Removal_OfAnUnknownSpreadsheet_Is404()
    {
        var response = await app.Authenticated.GetAsync($"api/import/{Guid.NewGuid()}/removal", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>The delivery of a file into a use case, as arranged on or received by the substitute.</summary>
    private Task<ImportDeliveryResult> Deliver(Guid useCaseId, Guid? sourceId = null, bool keepMissing = false, bool received = false)
    {
        var service = received ? app.DeliveryService.Received(1) : app.DeliveryService;
        return service.DeliverAsync(
            Arg.Is(useCaseId),
            sourceId is { } id ? Arg.Is(id) : Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CollapsedImport>(),
            Arg.Any<ImportActor?>(),
            Arg.Is(keepMissing),
            Arg.Any<Func<string, string, bool>?>(),
            Arg.Any<CancellationToken>());
    }

    private static ImportDeliveryResult Result(
        int nodes, int relations, int added = 0, int withdrawn = 0, int events = 0, BatchReport? batch = null) =>
        new(nodes, relations, added, 0, nodes - added, withdrawn, 0, 0, relations, events, batch);

    private static BatchReport Batch(
        Guid useCaseId, Guid? sourceId = null, string status = ImportBatchStatus.Sent, IReadOnlyList<string>? reasons = null) =>
        new(Guid.NewGuid(), sourceId ?? Guid.NewGuid(), useCaseId, ImportBatchKind.Delivery, status,
            "portfolio.xlsx", reasons ?? [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    private void ArrangeConsumedGuidelineAndOntology()
    {
        app.GuidelineSource.HasGuidelinesAsync(Arg.Any<CancellationToken>()).Returns(true);
        app.GuidelineSource.CreateResolverAsync(Arg.Any<IMappingDocument>(), Arg.Any<CancellationToken>())
            .Returns(Substitute.For<IGuidelineResolver>());
        app.OntologyCatalog.GetVersionAsync(Arg.Any<CancellationToken>())
            .Returns(new OntologyProjectionVersion(1, DateTimeOffset.UtcNow));
    }

    private void ArrangeImport(int rows, int models, IReadOnlyList<string> unresolved)
    {
        ArrangeConsumedGuidelineAndOntology();
        app.ExcelService.ProcessExcelFileAsync(Arg.Any<IFormFile>())
            .Returns(Enumerable.Range(0, rows).Select(_ => new ImportRow()).ToList());
        app.MappingFileService.ParseMappingDocumentAsync(Arg.Any<IFormFile>()).Returns(Substitute.For<IMappingDocument>());
        app.ImportService
            .ProcessGraphDataModelsAsync(Arg.Any<IEnumerable<ImportRow>>(), Arg.Any<IMappingDocument>(), Arg.Any<IGuidelineResolver>(), Arg.Any<CancellationToken>(), Arg.Any<Func<string, string, bool>?>())
            .Returns(new ImportProcessingResult(
                CollapsedImport.From(Enumerable.Range(0, models).Select(index => new GraphDataModel
                {
                    Nodes = [new Node { Id = $"B-{index}", ClassificationIdentifier = "Building" }],
                })),
                unresolved,
                rows));
    }

    private static MultipartFormDataContent Form(string? useCaseId = null, string excelName = "portfolio.xlsx")
    {
        var form = new MultipartFormDataContent();
        form.Add(File("xlsx-bytes"), "excelFile", excelName);
        form.Add(File("mapping-bytes"), "mappingFile", "portfolio.mapping");
        if (useCaseId is not null)
            form.Add(new StringContent(useCaseId), "useCaseId");
        return form;
    }

    private static ByteArrayContent File(string content)
    {
        var file = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return file;
    }

    private async Task<ImportSource> Seed(Guid useCaseId, string fileName, DateTimeOffset updatedAt)
    {
        var source = new ImportSource
        {
            Id = Guid.NewGuid(),
            UseCaseId = useCaseId,
            FileName = fileName,
            MappingFileName = "portfolio.mapping",
            CreatedAt = updatedAt,
            UpdatedAt = updatedAt,
        };

        await WithDb(async db =>
        {
            db.ImportSources.Add(source);
            await db.SaveChangesAsync(Ct);
            return source;
        });

        return source;
    }

    private async Task<T> WithDb<T>(Func<ExcelImporterDbContext, Task<T>> action)
    {
        using var scope = app.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>());
    }

    private static async Task<JsonDocument> ReadJson(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

    /// <summary>A plain message is sent as a JSON string, which is what the client shows.</summary>
    private static async Task AssertJsonString(HttpResponseMessage response, string expected)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(JsonSerializer.Serialize(expected), await response.Content.ReadAsStringAsync(Ct));
    }
}
