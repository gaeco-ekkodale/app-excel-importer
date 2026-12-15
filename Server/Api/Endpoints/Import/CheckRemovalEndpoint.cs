// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Endpoints.Import;

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Infrastructure;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// <c>GET api/import/{id}/removal</c>: what removing a spreadsheet would withdraw, without withdrawing
/// anything - what the dialog that asks before removing shows.
/// </summary>
public sealed class CheckRemovalEndpoint(
    IImportDeliveryService deliveryService,
    IImportRights rights,
    IAssignedUseCases assigned,
    ExcelImporterDbContext dbContext,
    ILogger<CheckRemovalEndpoint> logger)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get("api/import/{id:guid}/removal");
        Tags("Upload");
        Description(builder => builder
            .Produces<RemovalCheck>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "What removing a spreadsheet would withdraw, without withdrawing anything.";
            summary.Responses[StatusCodes.Status200OK] = "The nodes and relations the spreadsheet asserts, which it would withdraw.";
            summary.Responses[StatusCodes.Status403Forbidden] = "The caller may not write in the use case, or the app is not assigned to it.";
            summary.Responses[StatusCodes.Status404NotFound] = "No spreadsheet is known under that ID.";
            summary.Responses[StatusCodes.Status503ServiceUnavailable] = "Kafka did not answer which use cases the app is assigned to.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");

        var source = await dbContext.ImportSources.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.Id == id, ct);

        if (source is null)
        {
            logger.LogWarning("No import source {ImportSourceId}.", id);
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"No spreadsheet is known under ID {id}."));
            return;
        }

        if (await UseCaseAssignment.RefusalAsync(assigned, source.UseCaseId, logger, ct) is { } refusal)
        {
            await Send.ResultAsync(refusal);
            return;
        }

        if (!await rights.MayImportAsync(User, source.UseCaseId, ct))
        {
            await Send.ResultAsync(SpreadsheetImporter.Forbidden());
            return;
        }

        var preview = await deliveryService.PreviewWithdrawAllAsync(source.UseCaseId, source.Id, ct);

        await Send.ResultAsync(Results.Json(new RemovalCheck(
            source.Id,
            source.FileName,
            preview.RemovedByClassification.Values.Sum(),
            [.. preview.RemovedByClassification
                .OrderByDescending(entry => entry.Value)
                .Select(entry => new ClassificationCount(entry.Key, entry.Value))],
            preview.RelationsRemoved)));
    }
}
