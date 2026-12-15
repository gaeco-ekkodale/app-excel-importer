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
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// <c>DELETE api/import/{id}</c>: withdraws everything a spreadsheet sent and removes it.
/// </summary>
/// <remarks>
/// One snapshot batch without events: the router replaces everything the spreadsheet sent with
/// nothing, and archives a node once no other source asserts it any more. The spreadsheet is removed
/// once the batch is committed; if sending fails or its outcome is unknown it stays, so that the
/// removal can be tried again.
/// </remarks>
public sealed class DeleteSpreadsheetEndpoint(
    IImportDeliveryService deliveryService,
    ExcelImporterDbContext dbContext,
    ILogger<DeleteSpreadsheetEndpoint> logger,
    IImportRights rights,
    IAssignedUseCases assigned)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Delete("api/import/{id:guid}");
        Tags("Upload");
        Description(builder => builder
            .Produces<WithdrawalSummary>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Withdraws everything a spreadsheet sent, as an empty batch, and removes it.";
            summary.Responses[StatusCodes.Status200OK] = "The empty batch was sent and the spreadsheet removed, or nothing of it had reached the event router and it was removed at once.";
            summary.Responses[StatusCodes.Status403Forbidden] = "The caller may not write in the use case, or the app is not assigned to it.";
            summary.Responses[StatusCodes.Status404NotFound] = "No spreadsheet is known under that ID.";
            summary.Responses[StatusCodes.Status503ServiceUnavailable] = "The batch could not be sent, the spreadsheet stays; or Kafka did not answer which use cases the app is assigned to.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");

        var source = await dbContext.ImportSources.FirstOrDefaultAsync(candidate => candidate.Id == id, ct);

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

        WithdrawalResult withdrawal;
        try
        {
            withdrawal = await deliveryService.WithdrawAllAsync(
                source.UseCaseId, source.Id, source.FileName, ImportActor.From(User), ct);
        }
        catch (UseCaseDeletedException)
        {
            // Its use case was deleted, and the spreadsheet with it.
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"No spreadsheet is known under ID {id}; its use case was deleted."));
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Withdrawing {FileName} ({ImportSourceId}) failed.", source.FileName, source.Id);
            await Send.ResultAsync(SpreadsheetImporter.Message(
                StatusCodes.Status503ServiceUnavailable,
                $"The removal of {source.FileName} could not be sent to the event router. The spreadsheet stays; try again."));
            return;
        }

        // Not known whether the removal reached the router: the spreadsheet stays, so that removing it again settles it.
        if (withdrawal.Batch?.Status == ImportBatchStatus.Unknown)
        {
            logger.LogWarning("The removal of {FileName} ({ImportSourceId}) may or may not have reached the event router.", source.FileName, source.Id);
            await Send.ResultAsync(SpreadsheetImporter.Message(
                StatusCodes.Status503ServiceUnavailable,
                $"It is not known whether the removal of {source.FileName} reached the event router. The spreadsheet stays; remove it again."));
            return;
        }

        // Not the request token: the batch is committed, and the spreadsheet has to go with it.
        dbContext.ImportSources.Remove(source);
        await dbContext.SaveChangesAsync(CancellationToken.None);

        logger.LogInformation(
            withdrawal.Batch is null
                ? "Removed {FileName} ({ImportSourceId}) with {Count} node(s); nothing of it had reached the event router."
                : "Removed {FileName} ({ImportSourceId}) with {Count} node(s), withdrawn by an empty batch.",
            source.FileName, source.Id, withdrawal.WithdrawnNodeCount);

        await Send.ResultAsync(Results.Json(
            new WithdrawalSummary(source.Id, source.FileName, withdrawal.WithdrawnNodeCount, withdrawal.Batch)));
    }
}
