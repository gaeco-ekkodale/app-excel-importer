// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Endpoints.UseCases;

using Gaeco.ExcelImporter.Api.Services;
using FastEndpoints;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.Http;

/// <summary>How many use cases the app is assigned to.</summary>
/// <param name="Count">The use cases of the use case projection the app is assigned to; 0 if none.</param>
public sealed record UseCaseAssignmentDto(int Count);

/// <summary>
/// <c>GET api/usecases/assigned</c>: how many use cases the app is assigned to, whatever the caller's
/// rights, so the client can tell an app without a use case from a caller without rights when
/// <c>GET api/usecases</c> lists none.
/// </summary>
public sealed class GetAssignmentEndpoint(
    IUseCaseCatalog useCaseCatalog,
    IAssignedUseCases assigned,
    ILogger<GetAssignmentEndpoint> logger)
    : EndpointWithoutRequest<UseCaseAssignmentDto>
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get("api/usecases/assigned");
        Tags("UseCases");
        Description(builder => builder
            .Produces<UseCaseAssignmentDto>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "How many use cases the app is assigned to, whatever the caller's rights.";
            summary.Responses[StatusCodes.Status200OK] = "The number of known use cases the app is assigned to; 0 if none.";
            summary.Responses[StatusCodes.Status503ServiceUnavailable] = "Kafka did not answer which use cases the app is assigned to.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var (assignedIds, problem) = await UseCaseAssignment.GetAsync(assigned, logger, ct);
        if (problem is not null)
        {
            await Send.ResultAsync(problem);
            return;
        }

        var useCases = await useCaseCatalog.GetUseCasesAsync(ct);
        await Send.OkAsync(new UseCaseAssignmentDto(useCases.Count(useCase => assignedIds!.Contains(useCase.UseCaseId))), ct);
    }
}
