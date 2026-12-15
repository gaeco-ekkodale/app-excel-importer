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

/// <summary>
/// One use case as offered to the client.
/// </summary>
/// <param name="Id">The use case ID, which an import is stamped with.</param>
/// <param name="Name">Title of the use case.</param>
/// <param name="Description">Description of the use case; empty if it has none.</param>
public sealed record UseCaseDto(string Id, string Name, string Description);

/// <summary>
/// <c>GET api/usecases</c>: lists the use cases the caller may import into, ordered by name, so the
/// client can offer them for selection instead of asking for a hand-typed ID: those of the use case
/// projection the app is assigned to (<see cref="IAssignedUseCases"/>) and in which the caller may
/// write. Empty if there are none.
/// </summary>
public sealed class ListUseCasesEndpoint(
    IUseCaseCatalog useCaseCatalog,
    IAssignedUseCases assigned,
    IImportRights rights,
    ILogger<ListUseCasesEndpoint> logger)
    : EndpointWithoutRequest<IReadOnlyList<UseCaseDto>>
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get("api/usecases");
        Tags("UseCases");
        Description(builder => builder
            .Produces<IReadOnlyList<UseCaseDto>>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Lists the use cases the caller may import into, ordered by name.";
            summary.Responses[StatusCodes.Status200OK] = "Returns the use cases the app is assigned to and the caller may write in. Empty if there are none.";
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

        var useCases = (await useCaseCatalog.GetUseCasesAsync(ct))
            .Where(useCase => assignedIds!.Contains(useCase.UseCaseId))
            .ToList();
        var importable = await rights.ImportableAsync(User, [.. useCases.Select(useCase => useCase.UseCaseId)], ct);
        var permitted = useCases
            .Where(useCase => importable.Contains(useCase.UseCaseId))
            .Select(useCase => new UseCaseDto(useCase.UseCaseId.ToString("D"), useCase.Name, useCase.Description ?? string.Empty))
            .ToList();

        await Send.OkAsync(permitted, ct);
    }
}
