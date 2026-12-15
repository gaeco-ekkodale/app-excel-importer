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
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// <c>POST api/import/upload</c>: uploads a new spreadsheet together with its mapping document and
/// sends the whole file as one batch to the event router.
/// </summary>
/// <remarks>
/// Multipart form fields: <c>excelFile</c> (.xlsx; the first row carries the column headers, every
/// further row becomes one set of instances), <c>mappingFile</c> (.mapping; assigns the Excel column
/// headers to properties of guideline classifications) and <c>useCaseId</c> (the use case this import
/// belongs to). Answers 200 with an <see cref="ImportSummary"/> including the ID to address this
/// spreadsheet by later; 400 when a field is missing or invalid or no mapping resolved; 403 when the
/// caller may not write in the use case or the app is not assigned to it; 404 when the use case does
/// not exist; 409 when the importer has not consumed a guideline or an ontology yet, or the use case
/// was deleted during the import; 500 on an unexpected error; 503 when Kafka did not answer which use
/// cases the app is assigned to.
/// </remarks>
public sealed class UploadSpreadsheetEndpoint(SpreadsheetImporter importer, ILogger<UploadSpreadsheetEndpoint> logger,
    IImportRights rights, IAssignedUseCases assigned)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Post("api/import/upload");
        // The form is read by hand (see ImportForm), so neither FastEndpoints' form binding nor
        // accepts metadata is declared: both would answer a request that is not a form with 415,
        // where the controller answered 400 naming the missing fields.
        MaxRequestBodySize(ImportForm.MaxUploadBytes);
        Options(builder => builder.WithMetadata(
            // Honoured by endpoint routing through IFormOptionsMetadata; MVC is not involved.
            new RequestFormLimitsAttribute { MultipartBodyLengthLimit = ImportForm.MaxUploadBytes },
            ImportForm.UploadForm));
        Tags("Upload");
        Description(builder => builder
            .Produces<ImportSummary>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status400BadRequest, "application/json")
            .ProducesValidationProblem()
            .Produces<string>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json")
            .Produces<string>(StatusCodes.Status409Conflict, "application/json")
            .Produces<string>(StatusCodes.Status500InternalServerError, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Uploads a new spreadsheet with its mapping document and sends the whole file as one batch to the event router.";
            summary.Responses[StatusCodes.Status200OK] = "The batch was sent; the event router applies it as a whole or rejects it. Check unresolvedReferences for mappings that were skipped.";
            summary.Responses[StatusCodes.Status400BadRequest] = "A file is missing or invalid, the use case ID is missing, or no mapping resolved.";
            summary.Responses[StatusCodes.Status403Forbidden] = "The caller may not write in the use case, or the app is not assigned to it.";
            summary.Responses[StatusCodes.Status404NotFound] = "The use case does not exist; it may have been deleted.";
            summary.Responses[StatusCodes.Status409Conflict] = "The importer has not consumed a guideline or an ontology yet, so nothing can be mapped; or the use case was deleted during the import.";
            summary.Responses[StatusCodes.Status500InternalServerError] = "An unexpected error occurred during processing.";
            summary.Responses[StatusCodes.Status503ServiceUnavailable] = "Kafka did not answer which use cases the app is assigned to.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var (form, problem) = await ImportForm.ReadAsync(HttpContext, ct);

        if (problem is not null)
        {
            await Send.ResultAsync(problem);
            return;
        }

        var errors = new Dictionary<string, string[]>();
        var excelFile = ImportForm.RequiredFile(form!, ImportForm.ExcelFileField, errors);
        var mappingFile = ImportForm.RequiredFile(form!, ImportForm.MappingFileField, errors);
        var useCaseId = ImportForm.RequiredValue(form!, ImportForm.UseCaseIdField, errors);

        if (errors.Count > 0)
        {
            await Send.ResultAsync(ImportForm.ValidationProblem(HttpContext, errors));
            return;
        }

        // Validated as a GUID because that is what the access rights carry: a use case ID that does
        // not parse would produce data nothing can ever be scoped to.
        if (!Guid.TryParse(useCaseId, out var parsedUseCaseId))
        {
            logger.LogWarning("Missing or malformed use case ID {UseCaseId}.", useCaseId);
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status400BadRequest, "useCaseId must be provided as a GUID."));
            return;
        }

        var source = new ImportSource
        {
            Id = Guid.NewGuid(),
            UseCaseId = parsedUseCaseId,
            FileName = excelFile?.FileName ?? string.Empty,
            MappingFileName = mappingFile?.FileName ?? string.Empty,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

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
            source, excelFile, mappingFile, isNewSource: true, ImportActor.From(User), ct,
            sheet: ImportForm.OptionalValue(form!, ImportForm.SheetField),
            permission: permission));
    }
}
