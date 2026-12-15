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
using FastEndpoints;
using Microsoft.AspNetCore.Http;

/// <summary>
/// <c>GET api/import/batches/{batchId}</c>: a batch and whether its transaction was committed, with
/// the reasons if it failed.
/// </summary>
/// <remarks>
/// Whether the event router applied it is shown in the router; the importer gets no answer from it.
/// </remarks>
public sealed class GetBatchEndpoint(IImportBatchService batches, IImportRights rights)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get("api/import/batches/{batchId:guid}");
        Tags("Upload");
        Description(builder => builder
            .Produces<BatchReport>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "A batch sent to the event router, and whether its transaction was committed.";
            summary.Responses[StatusCodes.Status200OK] = "The batch: sending, sent or failed, with the reasons of a failure.";
            summary.Responses[StatusCodes.Status404NotFound] = "No batch is known under that ID.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var batchId = Route<Guid>("batchId");
        var batch = await batches.FindAsync(batchId, ct);

        if (batch is null)
        {
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"No batch is known under ID {batchId}."));
            return;
        }

        if (!await rights.MayImportAsync(User, batch.UseCaseId, ct))
        {
            await Send.ResultAsync(SpreadsheetImporter.Forbidden());
            return;
        }

        await Send.ResultAsync(Results.Json(batch));
    }
}
