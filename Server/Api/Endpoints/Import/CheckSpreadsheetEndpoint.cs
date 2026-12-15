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
/// <c>POST api/import/check</c>: works out what importing the files would do, without changing
/// anything - the check a user looks at before starting the import.
/// </summary>
/// <remarks>
/// Multipart form fields: <c>excelFile</c>, <c>mappingFile</c>, and either <c>importSourceId</c>
/// (the spreadsheet the files would update) or <c>useCaseId</c> (for a new spreadsheet). The files
/// go through the same reading and mapping as an import; what an import would deliver is compared
/// with what the use case and the spreadsheet hold, and nothing is delivered or recorded.
/// </remarks>
public sealed class CheckSpreadsheetEndpoint(
    SpreadsheetImporter importer,
    IImportRights rights,
    IAssignedUseCases assigned,
    ExcelImporterDbContext dbContext,
    ILogger<CheckSpreadsheetEndpoint> logger)
    : EndpointWithoutRequest
{
    /// <inheritdoc />
    public override void Configure()
    {
        Post("api/import/check");
        // The form is read by hand (see ImportForm), as for the upload.
        MaxRequestBodySize(ImportForm.MaxUploadBytes);
        Options(builder => builder.WithMetadata(
            new RequestFormLimitsAttribute { MultipartBodyLengthLimit = ImportForm.MaxUploadBytes },
            ImportForm.CheckForm));
        Tags("Upload");
        Description(builder => builder
            .Produces<ImportCheck>(StatusCodes.Status200OK, "application/json")
            .Produces<string>(StatusCodes.Status400BadRequest, "application/json")
            .ProducesValidationProblem()
            .Produces<string>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<string>(StatusCodes.Status404NotFound, "application/json")
            .Produces<string>(StatusCodes.Status409Conflict, "application/json")
            .Produces<string>(StatusCodes.Status503ServiceUnavailable, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Works out what importing the files would do, without changing anything.";
            summary.Responses[StatusCodes.Status200OK] = "What the import would find, add, update and remove.";
            summary.Responses[StatusCodes.Status400BadRequest] = "A file or the use case is missing, or a file is invalid.";
            summary.Responses[StatusCodes.Status403Forbidden] = "The caller may not write in the use case, or the app is not assigned to it.";
            summary.Responses[StatusCodes.Status404NotFound] = "No spreadsheet is known under the given ID, or the use case does not exist.";
            summary.Responses[StatusCodes.Status409Conflict] = "The importer has not consumed a guideline or an ontology yet.";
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
        var mappingFile = ImportForm.OptionalFile(form!, ImportForm.MappingFileField);
        var sheet = ImportForm.OptionalValue(form!, ImportForm.SheetField);
        var sourceField = form![ImportForm.ImportSourceIdField].FirstOrDefault();
        var useCaseId = string.IsNullOrWhiteSpace(sourceField)
            ? ImportForm.RequiredValue(form, ImportForm.UseCaseIdField, errors)
            : null;

        Guid? sourceId = null;
        if (!string.IsNullOrWhiteSpace(sourceField))
        {
            if (Guid.TryParse(sourceField, out var parsed))
                sourceId = parsed;
            else
                errors[ImportForm.ImportSourceIdField] = ["The importSourceId field must be a GUID."];
        }

        // Without a spreadsheet to keep one, the mapping has to come with the files.
        if (sourceId is null && mappingFile is null)
            errors[ImportForm.MappingFileField] = ["The mappingFile field is required."];

        if (errors.Count > 0)
        {
            await Send.ResultAsync(ImportForm.ValidationProblem(HttpContext, errors));
            return;
        }

        if (sourceId is { } id)
        {
            var source = await dbContext.ImportSources.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.Id == id, ct);

            if (source is null)
            {
                logger.LogWarning("No import source {ImportSourceId}.", id);
                await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"No spreadsheet is known under ID {id}."));
                return;
            }

            if (await UseCaseAssignment.RefusalAsync(assigned, source.UseCaseId, logger, ct) is { } sourceRefusal)
            {
                await Send.ResultAsync(sourceRefusal);
                return;
            }

            var sourcePermission = await rights.InUseCaseAsync(User, source.UseCaseId, ct);
            if (!sourcePermission.MayImport)
            {
                await Send.ResultAsync(SpreadsheetImporter.Forbidden());
                return;
            }

            await Send.ResultAsync(await importer.CheckAsync(source.UseCaseId, source, excelFile, mappingFile, sheet, ct, sourcePermission));
            return;
        }

        // An id that is no GUID names no use case.
        if (!Guid.TryParse(useCaseId, out var parsedUseCaseId))
        {
            logger.LogWarning("Rejected a check for use case {UseCaseId}: it does not exist.", useCaseId);
            await Send.ResultAsync(SpreadsheetImporter.Message(StatusCodes.Status404NotFound, $"Use case {useCaseId} does not exist."));
            return;
        }

        if (await UseCaseAssignment.RefusalAsync(assigned, parsedUseCaseId, logger, ct) is { } refusal)
        {
            await Send.ResultAsync(refusal);
            return;
        }

        var permission = await rights.InUseCaseAsync(User, parsedUseCaseId, ct);
        if (!permission.MayImport)
        {
            await Send.ResultAsync(SpreadsheetImporter.Forbidden());
            return;
        }

        await Send.ResultAsync(await importer.CheckAsync(parsedUseCaseId, null, excelFile, mappingFile, sheet, ct, permission));
    }
}
