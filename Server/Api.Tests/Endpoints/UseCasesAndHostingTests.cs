// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Messaging;
using FastEndpoints.Testing;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using System.Net;
using System.Text.Json;

namespace Gaeco.ExcelImporter.Api.Tests.Endpoints;

/// <summary>
/// <c>api/usecases</c>, and what every endpoint shares: the bearer token guard, CORS and the
/// OpenAPI document.
/// </summary>
public sealed class UseCasesAndHostingTests(ExcelImporterApp app) : TestBase<ExcelImporterApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UseCases_AreListedOrderedByName()
    {
        // Prefixed, so other rows in the shared database sort around them rather than between them.
        var prefix = Guid.NewGuid().ToString("N");
        var alphaId = Guid.NewGuid();
        using (var scope = app.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IUseCaseProjector>();
            await projector.ApplyAsync(new UseCaseUpserted { UseCaseId = Guid.NewGuid(), Name = $"{prefix} Zeta" }, Ct);
            await projector.ApplyAsync(new UseCaseUpserted { UseCaseId = alphaId, Name = $"{prefix} Alpha", Description = "First" }, Ct);
        }

        var response = await app.Authenticated.GetAsync("api/usecases", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var ours = body.RootElement.EnumerateArray()
            .Where(useCase => useCase.GetProperty("name").GetString()!.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();
        Assert.Equal([$"{prefix} Alpha", $"{prefix} Zeta"], ours.Select(useCase => useCase.GetProperty("name").GetString()));
        Assert.Equal(["id", "name", "description"], ours[0].EnumerateObject().Select(property => property.Name));
        Assert.Equal(alphaId.ToString("D"), ours[0].GetProperty("id").GetString());
        Assert.Equal("First", ours[0].GetProperty("description").GetString());
        Assert.Equal(string.Empty, ours[1].GetProperty("description").GetString());
    }

    [Theory]
    [InlineData("GET", "api/usecases")]
    [InlineData("GET", "api/import")]
    [InlineData("POST", "api/import/upload")]
    [InlineData("PUT", "api/import/6f1c1b8e-6d55-4f63-9df0-9a2f2a3b8c11")]
    [InlineData("DELETE", "api/import/6f1c1b8e-6d55-4f63-9df0-9a2f2a3b8c11")]
    public async Task Endpoints_WithoutAToken_AnswerUnauthorized(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await app.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProgressHub_IsReachableWithoutAToken()
    {
        // A browser cannot put the bearer token on a web socket handshake.
        var response = await app.Client.PostAsync("hubs/progress/negotiate?negotiateVersion=1", null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cors_AnswersAPreflightFromAnyOrigin()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "api/import/upload");
        request.Headers.Add("Origin", "https://host.example.com");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        var response = await app.Client.SendAsync(request, Ct);

        Assert.True(response.IsSuccessStatusCode, $"Preflight answered {response.StatusCode}.");
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task OpenApiDocument_IsServedUnderThePathSwaggerUsed()
    {
        var response = await app.Client.GetAsync("swagger/v1/swagger.json", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var paths = document.RootElement.GetProperty("paths").EnumerateObject().Select(path => path.Name).ToList();
        Assert.Contains("/api/import/upload", paths);
        Assert.Contains("/api/import", paths);
        Assert.Contains("/api/import/{id}", paths);
        Assert.Contains("/api/usecases", paths);

        // The upload form is read by hand, so it is documented separately (MultipartFormOperationProcessor).
        var form = document.RootElement.GetProperty("paths").GetProperty("/api/import/upload").GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Equal(
            ["excelFile", "mappingFile", "useCaseId", "sheet"],
            form.GetProperty("properties").EnumerateObject().Select(property => property.Name));
        Assert.Equal("binary", form.GetProperty("properties").GetProperty("excelFile").GetProperty("format").GetString());
    }

    [Fact]
    public async Task TheStart_InitializesTheProducer_WithoutAnImport()
    {
        var producer = app.Services.GetRequiredService<IGraphEventProducer>();

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!producer.ReceivedCalls().Any(call => call.GetMethodInfo().Name == nameof(IGraphEventProducer.InitializeAsync)))
        {
            Assert.True(DateTime.UtcNow < deadline, "The producer was not initialized at the start.");
            await Task.Delay(50, Ct);
        }
    }
}
