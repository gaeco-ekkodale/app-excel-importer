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
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// <c>PUT api/import/{id}</c>: replaces the file of a spreadsheet the importer already knows, and
/// sends the whole file as one batch.
/// </summary>
/// <remarks>
/// Multipart form fields: <c>excelFile</c> (the new Excel file; it may be called something else than
/// before) and <c>mappingFile</c>. The batch replaces everything the spreadsheet sent before, so rows
/// that were in the previous file and are not in this one are withdrawn by the event router - unless
/// <c>keepMissing</c> is set, which sends them again as they were last sent.
/// <para/>
/// A withdrawal takes only this spreadsheet's claim and values; the event router archives the node
/// once no source asserts it any more.
/// </remarks>
public sealed class ReplaceSpreadsheetEndpoint(
    SpreadsheetImporter importer,
    IImportRights rights,
    IAssignedUseCases assigned,
    ExcelImporterDbContext dbContext,
    ILogger<ReplaceSpreadsheetEndpoint> logger)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Put("api/import/{id:guid}");
        // The form is read by hand (see ImportForm), so neither FastEndpoints' form binding nor
        // accepts metadata is declared: both would answer a request that is not a form with 415,
        // where the controller answered 400 naming the missing fields.
        MaxRequestBodySize(ImportForm.MaxUploadBytes);
        Options(builder => builder.WithMetadata(
            // Honoured by endpoint routing through IFormOptionsMetadata; MVC is not involved.
            new RequestFormLimitsAttribute { MultipartBodyLengthLimit = ImportForm.MaxUploadBytes },
            ImportForm.ReplaceForm));
        Tags("Upload");
        Description(builder => builder
            .Produces<ImportSummary>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status400BadRequest, "application/json")
            .ProducesValidationProblem()
            .Produces<string>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json")
            .Produces<string>(StatusCodes.Status409Conflict, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Replaces the file of a spreadsheet the importer already knows, and sends the whole new file as one batch to the event router.";
            summary.Responses[StatusCodes.Status200OK] = "The batch was sent; the event router applies it as a whole or rejects it.";
            summary.Responses[StatusCodes.Status400BadRequest] = "A file is missing or invalid, or no mapping resolved.";
            summary.Responses[StatusCodes.Status403Forbidden] = "The caller may not write in the use case, or the app is not assigned to it.";
            summary.Responses[StatusCodes.Status404NotFound] = "No spreadsheet is known under that ID, or its use case does not exist.";
            summary.Responses[StatusCodes.Status409Conflict] = "The importer has not consumed a guideline or an ontology yet, or the use case was deleted during the import.";
            summary.Responses[StatusCodes.Status503ServiceUnavailable] = "Kafka did not answer which use cases the app is assigned to.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");

        var (form, problem) = await ImportForm.ReadAsync(HttpContext, ct);

        if (problem is not null)
        {
            await Send.ResultAsync(problem);
            return;
        }

        var source = await dbContext.ImportSources.FirstOrDefaultAsync(candidate => candidate.Id == id, ct);

        // The mapping may be left out when the spreadsheet keeps the one of its last import.
        var errors = new Dictionary<string, string[]>();
        var excelFile = ImportForm.RequiredFile(form!, ImportForm.ExcelFileField, errors);
        var mappingFile = source?.MappingDocument is null
            ? ImportForm.RequiredFile(form!, ImportForm.MappingFileField, errors)
            : ImportForm.OptionalFile(form!, ImportForm.MappingFileField);

        if (errors.Count > 0)
        {
            await Send.ResultAsync(ImportForm.ValidationProblem(HttpContext, errors));
            return;
        }

        if (source is null)
        {
            logger.LogWarning("No import source {ImportSourceId}.", id);
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"No spreadsheet is known under ID {id}."));
            return;
        }

        // The use case is not taken from the request: it is what the source was created for, and
        // letting a replacement move it would orphan everything delivered under the old one. The
        // new file names are not set here either - the import records them once the delivery went out.
        if (await UseCaseAssignment.RefusalAsync(assigned, source.UseCaseId, logger, ct) is { } refusal)
        {
            await Send.ResultAsync(refusal);
            return;
        }

        var permission = await rights.InUseCaseAsync(User, source.UseCaseId, ct);
        if (!permission.MayImport)
        {
            await Send.ResultAsync(SpreadsheetImporter.Forbidden());
            return;
        }

        await Send.ResultAsync(await importer.ImportAsync(
            source, excelFile, mappingFile, isNewSource: false, ImportActor.From(User), ct, permission: permission,
            keepMissing: ImportForm.Flag(form!, ImportForm.KeepMissingField),
            sheet: ImportForm.OptionalValue(form!, ImportForm.SheetField)));
    }
}
