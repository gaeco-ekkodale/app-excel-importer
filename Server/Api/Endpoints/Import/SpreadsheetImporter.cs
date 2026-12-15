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

using DocumentFormat.OpenXml.Packaging;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Models;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Ontology.Projection;
using global::Guideline.Model.Mapping.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The body both upload endpoints share: read the two files, map the rows, deliver them.
/// </summary>
/// <remarks>
/// A spreadsheet is a resource here rather than a one-off action, following the shape the
/// OntologyService uses for its files: uploading creates one and gives it an ID, and re-uploading
/// addresses that ID rather than relying on the file being called the same thing. That is what lets
/// two spreadsheets covering different parts of one portfolio share a mapping document without
/// either being mistaken for the other, and it means renaming a file changes nothing.
/// </remarks>
/// <param name="importService">Service turning the Excel rows into per-row models.</param>
/// <param name="deliveryService">Service giving those models platform identities and publishing them.</param>
/// <param name="excelService">Service reading an Excel file into its data rows.</param>
/// <param name="mappingFileService">Service for reading the uploaded mapping document.</param>
/// <param name="guidelineSource">The guideline projection.</param>
/// <param name="ontologyCatalog">The ontology projection.</param>
/// <param name="dbContext">The importer's own state.</param>
/// <param name="memoryTrim">Gives the memory of an import back once it is over.</param>
/// <param name="logger">Logger for diagnostic and error information.</param>
/// <param name="useCaseGuard">Keeps the import out of a deleted use case; none checks nothing.</param>
public sealed class SpreadsheetImporter(
    IImportProcessingService importService,
    IImportDeliveryService deliveryService,
    IExcelProcessingService excelService,
    IMappingFileService mappingFileService,
    IGuidelineSource guidelineSource,
    IOntologyCatalog ontologyCatalog,
    ExcelImporterDbContext dbContext,
    MemoryTrim memoryTrim,
    ILogger<SpreadsheetImporter> logger,
    UseCaseGuard? useCaseGuard = null)
{
    /// <summary>
    /// Imports <paramref name="excelFile"/> into <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The spreadsheet the file belongs to. Recorded only once the delivery went out, if new.</param>
    /// <param name="excelFile">The Excel file.</param>
    /// <param name="mappingFile">The mapping document to apply to it.</param>
    /// <param name="isNewSource">Whether <paramref name="source"/> is a first upload rather than a replacement.</param>
    /// <param name="actor">The user the import is attributed to.</param>
    /// <param name="requestAborted">Aborts the import with the request.</param>
    /// <param name="keepMissing">Keeps what the spreadsheet delivered before and the file no longer has.</param>
    /// <param name="sheet">The worksheet to read; the one read last time, else the first, when none.</param>
    /// <returns>The response to send.</returns>
    public async Task<IResult> ImportAsync(
        ImportSource source,
        IFormFile? excelFile,
        IFormFile? mappingFile,
        bool isNewSource,
        ImportActor actor,
        CancellationToken requestAborted,
        bool keepMissing = false,
        string? sheet = null,
        ImportPermission? permission = null)
    {
        if (await MissingUseCaseAsync(source.UseCaseId, requestAborted) is { } missing)
            return missing;

        var (read, problem) = await ReadAsync(excelFile, mappingFile, source, sheet, requestAborted);
        if (problem is not null)
            return problem;

        try
        {
            var mayWrite = (permission ?? ImportPermission.Everything).MayWrite;
            var result = await importService.ProcessGraphDataModelsAsync(
                read!.Rows,
                read.Mapping,
                await guidelineSource.CreateResolverAsync(read.Mapping, requestAborted),
                requestAborted,
                mayWrite);

            var processedRowCount = result.ProcessedRowCount;
            var importedRowCount = result.ImportedRowCount;
            var unresolvedReferences = result.UnresolvedReferences;
            var import = result.Import;

            if (importedRowCount == 0)
            {
                logger.LogWarning(
                    "Upload produced nothing from {RowCount} processed row(s). Unresolved references: {Count}",
                    processedRowCount, unresolvedReferences.Count);

                // The processed row count separates the two ways this fails: zero rows means the
                // file itself carried no data, while rows that matched no mapping point at the
                // mapping document instead.
                return Results.Json(
                    new
                    {
                        message = $"Processed {processedRowCount} row(s), none of which produced any nodes. " +
                                  "Check that the mapping document targets a consumed guideline version and that the Excel columns match its source parameters.",
                        processedRowCount,
                        unresolvedReferences,
                    },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            // Written before delivering, because a delivered node records which source delivered it
            // and that source therefore has to exist first. Nothing is recorded for an upload that
            // was rejected above - a source row with nothing behind it would be a spreadsheet
            // someone could replace but that never delivered anything.
            if (isNewSource)
            {
                source.MappingDocument = read.MappingContent;
                source.SheetName = read.Sheet;
                await using var transaction = await dbContext.Database.BeginTransactionAsync(requestAborted);
                if (useCaseGuard is not null)
                    await useCaseGuard.HoldAsync(source.UseCaseId, requestAborted);
                dbContext.ImportSources.Add(source);
                await dbContext.SaveChangesAsync(requestAborted);
                await transaction.CommitAsync(requestAborted);
            }

            ImportDeliveryResult delivery;

            try
            {
                delivery = await deliveryService.DeliverAsync(
                    source.UseCaseId,
                    source.Id,
                    excelFile!.FileName,
                    import,
                    actor,
                    keepMissing,
                    mayWrite,
                    requestAborted);
            }
            // Forgotten: a batch that fails is aborted, so the spreadsheet has nothing in the graph.
            catch (Exception) when (isNewSource)
            {
                await ForgetFailedSource(source);
                throw;
            }

            if (delivery.Batch?.Status == ImportBatchStatus.Unknown)
            {
                // Not known whether it reached the router: the spreadsheet stays, so that importing
                // it again settles it, and nothing of the file is recorded. The client shows the reason.
                logger.LogWarning(
                    "Import of {FileName} ({ImportSourceId}) into use case {UseCaseId}: batch {BatchId} may or may not have reached the event router.",
                    excelFile!.FileName, source.Id, source.UseCaseId, delivery.Batch.BatchId);
            }
            else
            {
                // A replacement records its new file only now. Set before the delivery, the
                // delivery's own save would flush it, and a failed replacement would show up in the
                // list as the spreadsheet's current file. Not the request token: the batch is
                // committed, and an aborted request should not leave the list naming the previous file.
                if (!isNewSource)
                {
                    source.FileName = excelFile!.FileName;
                    source.MappingFileName = read.MappingFileName;
                    source.MappingDocument = read.MappingContent;
                    source.SheetName = read.Sheet;
                    source.UpdatedAt = DateTimeOffset.UtcNow;
                    await dbContext.SaveChangesAsync(CancellationToken.None);
                }

                logger.LogInformation(
                    "Imported {FileName} ({ImportSourceId}) into use case {UseCaseId}: {RowCount} row(s) gave " +
                    "{NodeCount} node(s) and {RelationCount} relation(s), {WithdrawnCount} withdrawn; " +
                    "{UnresolvedCount} unresolved mapping reference(s); batch {BatchId}.",
                    source.FileName, source.Id, source.UseCaseId, processedRowCount,
                    delivery.NodeCount, delivery.RelationCount, delivery.WithdrawnNodeCount,
                    unresolvedReferences.Count, delivery.Batch?.BatchId);
            }

            return Results.Json(new ImportSummary(
                source.Id,
                source.FileName,
                processedRowCount,
                importedRowCount,
                delivery.NodeCount,
                delivery.RelationCount,
                delivery.WithdrawnNodeCount,
                delivery.EventCount,
                unresolvedReferences,
                delivery.WithdrawnRelationCount,
                delivery.UnchangedNodeCount,
                delivery.UnchangedRelationCount,
                delivery.AddedNodeCount,
                delivery.UpdatedNodeCount,
                delivery.AddedRelationCount,
                delivery.Batch));
        }
        catch (UseCaseDeletedException)
        {
            // The cleanup of the use case removed what the import had written; the router refuses or withdraws its batch.
            logger.LogWarning("Use case {UseCaseId} was deleted while {FileName} was imported into it.", source.UseCaseId, excelFile?.FileName);
            return Message(StatusCodes.Status409Conflict, $"Use case {source.UseCaseId} was deleted during the import.");
        }
        catch (FileFormatException ex)
        {
            // The worksheet is read only while its rows are mapped, so a malformed one is noticed
            // here - before anything was recorded or delivered.
            logger.LogWarning(ex, "Rejected upload: {Message}", ex.Message);
            return Message(StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (EventTooLargeException ex)
        {
            logger.LogWarning("Rejected upload of {FileName}: {Message}", excelFile?.FileName, ex.Message);
            return Message(StatusCodes.Status400BadRequest, $"An element of the file is too large: {ex.Message}");
        }
        catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
        {
            logger.LogInformation("The client aborted the import of {FileName}.", excelFile?.FileName);
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error: {Message}", ex.Message);
            return Message(StatusCodes.Status500InternalServerError, "An unexpected error occurred.");
        }
        finally
        {
            memoryTrim.AfterLargeRequest();
        }
    }

    /// <summary>
    /// Works out what importing the files would do, without delivering or recording anything: which
    /// columns each mapping finds, what cannot be used, and what would be added, updated and removed.
    /// </summary>
    /// <param name="useCaseId">The use case the files would go into.</param>
    /// <param name="source">The spreadsheet they would update; none for a new one.</param>
    /// <param name="excelFile">The Excel file.</param>
    /// <param name="mappingFile">The mapping document to apply to it.</param>
    /// <param name="requestAborted">Aborts the check with the request.</param>
    /// <returns>The response to send.</returns>
    /// <param name="sheet">The worksheet to read; the one read last time, else the first, when none.</param>
    public async Task<IResult> CheckAsync(
        Guid useCaseId,
        ImportSource? source,
        IFormFile? excelFile,
        IFormFile? mappingFile,
        string? sheet,
        CancellationToken requestAborted,
        ImportPermission? permission = null)
    {
        if (await MissingUseCaseAsync(useCaseId, requestAborted) is { } missing)
            return missing;

        var (read, problem) = await ReadAsync(excelFile, mappingFile, source, sheet, requestAborted);
        if (problem is not null)
            return problem;

        try
        {
            var mayWrite = (permission ?? ImportPermission.Everything).MayWrite;
            var result = await importService.ProcessGraphDataModelsAsync(
                read!.Rows,
                read.Mapping,
                await guidelineSource.CreateResolverAsync(read.Mapping, requestAborted),
                requestAborted,
                mayWrite);

            var import = result.Import;
            var preview = await deliveryService.PreviewAsync(useCaseId, source?.Id, import, mayWrite, requestAborted);

            var instancesOf = import.CountByClassification();

            return Results.Json(new ImportCheck(
                result.ProcessedRowCount,
                result.ImportedRowCount,
                [.. result.Mappings.Select(mapping => new CheckedMapping(
                    mapping.SourceClassification,
                    mapping.ClassificationIdentifier,
                    mapping.IdentifierColumn,
                    mapping.ColumnCount,
                    mapping.ColumnsFound,
                    instancesOf.GetValueOrDefault(mapping.ClassificationIdentifier),
                    mapping.RowsWithoutIdentifier))],
                [.. result.Issues.Select(issue => new CheckIssue(
                    issue.Kind.ToString(), issue.SourceClassification, issue.Column, issue.ClosestColumn, issue.Message))],
                preview.Added,
                preview.Updated,
                preview.RemovedCount,
                import.Relations.Count,
                [.. preview.Removed.Select(key => new CheckedNode(key.ClassificationIdentifier, key.SourceId))],
                preview.RelationsAdded,
                preview.RelationsRemoved,
                read.Sheets,
                read.Sheet,
                read.MappingFileName,
                preview.Unchanged));
        }
        catch (FileFormatException ex)
        {
            // The worksheet is read only while its rows are mapped, so a malformed one is noticed here.
            logger.LogWarning(ex, "Rejected check: {Message}", ex.Message);
            return Message(StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
        {
            logger.LogInformation("The client aborted the check of {FileName}.", excelFile?.FileName);
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error: {Message}", ex.Message);
            return Message(StatusCodes.Status500InternalServerError, "An unexpected error occurred.");
        }
        finally
        {
            memoryTrim.AfterLargeRequest();
        }
    }

    /// <summary>The rows and the mapping of an upload, read and checked for being well-formed.</summary>
    /// <param name="Rows">The rows of the worksheet read.</param>
    /// <param name="Mapping">The mapping document.</param>
    /// <param name="MappingContent">The mapping document as uploaded, to keep with the spreadsheet.</param>
    /// <param name="MappingFileName">The name of the mapping document.</param>
    /// <param name="Sheets">The worksheets of the file.</param>
    /// <param name="Sheet">The worksheet read.</param>
    private sealed record ReadFiles(
        IEnumerable<ImportRow> Rows,
        IMappingDocument Mapping,
        byte[] MappingContent,
        string MappingFileName,
        IReadOnlyList<string> Sheets,
        string Sheet);

    /// <summary>
    /// Reads the two files, after checking there is a guideline and an ontology to resolve them
    /// against; or the response to send when that cannot be done. Without a mapping document, the
    /// one kept with <paramref name="source"/> is used; without a sheet, the one read last time if
    /// the file has it, else the first.
    /// </summary>
    private async Task<(ReadFiles? Read, IResult? Problem)> ReadAsync(
        IFormFile? excelFile, IFormFile? mappingFile, ImportSource? source, string? sheet, CancellationToken requestAborted)
    {
        if (excelFile is null || (mappingFile is null && source?.MappingDocument is null))
        {
            logger.LogWarning("One or more files are missing.");
            return (null, Message(StatusCodes.Status400BadRequest, "Both files (excelFile, mappingFile) must be provided."));
        }

        if (!await guidelineSource.HasGuidelinesAsync(requestAborted))
        {
            logger.LogWarning("No guideline has been consumed yet, rejecting upload.");
            return (null, Message(StatusCodes.Status409Conflict, "No guideline has been consumed yet. Upload a guideline to the GuidelineService first."));
        }

        if ((await ontologyCatalog.GetVersionAsync(requestAborted)).OntologyCount == 0)
        {
            logger.LogWarning("No ontology has been consumed yet, rejecting upload.");
            return (null, Message(StatusCodes.Status409Conflict, "No ontology has been consumed yet. Upload an ontology to the OntologyService first."));
        }

        // Only the two readers are wrapped here. They are the ones that reject malformed input by
        // throwing, and their exception types are far too common to catch around the whole import:
        // the same filter over the delivery turned a broker failure into a 400 carrying the
        // internal message.
        try
        {
            var sheets = excelService.GetSheetNames(excelFile);
            var chosen = sheet
                ?? sheets.FirstOrDefault(name => string.Equals(name, source?.SheetName, StringComparison.OrdinalIgnoreCase))
                ?? sheets.FirstOrDefault()
                ?? string.Empty;

            // Checks the workbook; its rows are read only while they are mapped, and not kept.
            var rows = await excelService.ProcessExcelFileAsync(excelFile, chosen.Length > 0 ? chosen : null);

            if (mappingFile is null)
            {
                var kept = source!.MappingDocument!;
                return (new ReadFiles(rows, mappingFileService.ParseMappingDocument(kept), kept, source.MappingFileName, sheets, chosen), null);
            }

            var mapping = await mappingFileService.ParseMappingDocumentAsync(mappingFile);
            using var content = new MemoryStream();
            await using (var stream = mappingFile.OpenReadStream())
                await stream.CopyToAsync(content, requestAborted);

            return (new ReadFiles(rows, mapping, content.ToArray(), mappingFile.FileName, sheets, chosen), null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
            or FileFormatException or OpenXmlPackageException)
        {
            // Raised by the Excel reader and the mapping document reader for malformed input, which
            // is the caller's problem rather than a server fault.
            logger.LogWarning(ex, "Rejected upload: {Message}", ex.Message);
            return (null, Message(StatusCodes.Status400BadRequest, ex.Message));
        }
    }

    /// <summary>404 when the use case does not exist (deleted, or never created); none when it does or cannot be told yet.</summary>
    private async Task<IResult?> MissingUseCaseAsync(Guid useCaseId, CancellationToken requestAborted)
    {
        if (useCaseGuard is null)
            return null;
        try
        {
            await useCaseGuard.EnsureExistsAsync(useCaseId, requestAborted);
            return null;
        }
        catch (UseCaseDeletedException exception)
        {
            logger.LogWarning("Rejected an import into use case {UseCaseId}: it does not exist.", useCaseId);
            return Message(StatusCodes.Status404NotFound, exception.Message);
        }
    }

    /// <summary>The answer when the caller may import nothing into the use case.</summary>
    internal static IResult Forbidden() =>
        Message(StatusCodes.Status403Forbidden, "You may not import into this use case: none of your user groups may write to it.");

    /// <summary>
    /// A plain message as the response body - serialized as a JSON string, which is what the
    /// controller's <c>BadRequest("...")</c> and friends sent under <c>[Produces("application/json")]</c>
    /// and what the client reads as the error message.
    /// </summary>
    internal static IResult Message(int statusCode, string message)
        => Results.Json(message, statusCode: statusCode);

    /// <summary>
    /// Removes a spreadsheet whose first upload failed before anything was delivered, so it does not
    /// stay in the list as a file that is there but delivered nothing - and a retry is not taken for
    /// a duplicate.
    /// </summary>
    /// <remarks>
    /// The node identities stay, so that a retry finds them under the same GUIDs.
    /// </remarks>
    private async Task ForgetFailedSource(ImportSource source)
    {
        try
        {
            // Not the request token: an aborted request is one of the failures this cleans up after.
            await dbContext.ImportSources
                .Where(candidate => candidate.Id == source.Id)
                .ExecuteDeleteAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not remove import source {ImportSourceId} after its upload failed.",
                source.Id);
        }
    }
}
