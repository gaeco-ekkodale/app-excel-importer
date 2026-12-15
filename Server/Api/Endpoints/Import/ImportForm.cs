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

using Gaeco.ExcelImporter.Api.Endpoints;
using Microsoft.AspNetCore.Http;
using System.Diagnostics;

/// <summary>
/// Reads the multipart form of the two upload endpoints, and answers a request missing one of its
/// fields the way the MVC controller did: with a validation problem naming every missing field.
/// </summary>
/// <remarks>
/// Read by hand rather than bound to a request DTO, so the error answers stay exactly what the
/// client already handles: <c>application/problem+json</c> with <c>"The {field} field is
/// required."</c> per missing field, as MVC derived it from the non-nullable action parameters.
/// </remarks>
internal static class ImportForm
{
    /// <summary>
    /// Largest accepted request body. An .xlsx is a zip, and every row it holds is expanded into
    /// import rows and then into models that are all held in memory at once - so the request size
    /// is a fraction of what an import actually costs, and a gigabyte would let a single upload
    /// exhaust the process. 128 MB still covers a spreadsheet far larger than the hundred-thousand
    /// row files this is used for.
    /// </summary>
    public const int MaxUploadBytes = 128 * 1024 * 1024;

    public const string ExcelFileField = "excelFile";
    public const string MappingFileField = "mappingFile";
    public const string UseCaseIdField = "useCaseId";
    public const string ImportSourceIdField = "importSourceId";
    public const string KeepMissingField = "keepMissing";
    public const string SheetField = "sheet";

    private static readonly MultipartFormField ExcelFile = new(ExcelFileField, IsFile: true,
        "Excel file (.xlsx) holding the data. The first row carries the column headers, every further row becomes one set of instances.");

    private static readonly MultipartFormField MappingFile = new(MappingFileField, IsFile: true,
        "Mapping document (.mapping) assigning the Excel column headers to properties of guideline classifications.");

    private static readonly MultipartFormField KeptMappingFile = new(MappingFileField, IsFile: true,
        "Mapping document (.mapping); without one, the mapping kept from the spreadsheet's last import is applied.");

    private static readonly MultipartFormField Sheet = new(SheetField, IsFile: false,
        "The worksheet to read; without one, the one read last time if the file has it, else the first.");

    /// <summary>The form of a first upload, for the OpenAPI document.</summary>
    public static readonly MultipartFormDocumentation UploadForm = new(
    [
        ExcelFile,
        MappingFile,
        new(UseCaseIdField, IsFile: false, "The use case this import belongs to, as a GUID."),
        Sheet,
    ]);

    /// <summary>The form of a replacement, for the OpenAPI document.</summary>
    public static readonly MultipartFormDocumentation ReplaceForm = new(
    [
        ExcelFile,
        KeptMappingFile,
        Sheet,
        new(KeepMissingField, IsFile: false, "\"true\" keeps what the spreadsheet brought in before and the new file no longer has, instead of deleting it."),
    ]);

    /// <summary>The form of a check, for the OpenAPI document.</summary>
    public static readonly MultipartFormDocumentation CheckForm = new(
    [
        ExcelFile,
        KeptMappingFile,
        Sheet,
        new(UseCaseIdField, IsFile: false, "The use case the files would go into, as a GUID; not needed with importSourceId."),
        new(ImportSourceIdField, IsFile: false, "The spreadsheet the files would update; none for a new spreadsheet."),
    ]);

    /// <summary>The first value of the form field <paramref name="name"/>, or <c>null</c> when it is missing or blank.</summary>
    public static string? OptionalValue(IFormCollection form, string name)
    {
        var value = form[name].FirstOrDefault();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>The uploaded file under <paramref name="name"/>, or <c>null</c> when there is none.</summary>
    public static IFormFile? OptionalFile(IFormCollection form, string name)
    {
        var file = form.Files.GetFile(name);
        return file is null || (file.Length == 0 && string.IsNullOrEmpty(file.FileName)) ? null : file;
    }

    /// <summary>Whether the form field <paramref name="name"/> says "true".</summary>
    public static bool Flag(IFormCollection form, string name) =>
        bool.TryParse(form[name].FirstOrDefault(), out var value) && value;

    /// <summary>
    /// Reads the request form. A request that is not a form reads as an empty one, so every field
    /// is reported as missing - which is what model binding did with it.
    /// </summary>
    /// <returns>The form, or the validation problem to answer with when the body cannot be read as one.</returns>
    public static async Task<(IFormCollection? Form, IResult? Problem)> ReadAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        if (!httpContext.Request.HasFormContentType)
            return (FormCollection.Empty, null);

        try
        {
            return (await httpContext.Request.ReadFormAsync(cancellationToken), null);
        }
        // What a malformed multipart body or one over the size limit raises. MVC's form value
        // provider turned the same two into a 400 rather than letting them surface as a server fault.
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            var errors = new Dictionary<string, string[]>
            {
                [string.Empty] = [$"Failed to read the request form. {exception.Message}"],
            };

            return (null, ValidationProblem(httpContext, errors));
        }
    }

    /// <summary>
    /// The uploaded file under <paramref name="name"/>, matched case-insensitively; or <c>null</c>,
    /// with an error recorded, when there is none.
    /// </summary>
    /// <remarks>
    /// A part without a file name and without content is no file, exactly as MVC's form file
    /// binder skipped it.
    /// </remarks>
    public static IFormFile? RequiredFile(IFormCollection form, string name, IDictionary<string, string[]> errors)
    {
        var file = form.Files.GetFile(name);

        if (file is null || (file.Length == 0 && string.IsNullOrEmpty(file.FileName)))
        {
            errors[name] = [Required(name)];
            return null;
        }

        return file;
    }

    /// <summary>
    /// The first value of the form field <paramref name="name"/>; or <c>null</c>, with an error
    /// recorded, when it is missing, empty or whitespace.
    /// </summary>
    public static string? RequiredValue(IFormCollection form, string name, IDictionary<string, string[]> errors)
    {
        var values = form[name];
        var value = values.Count > 0 ? values[0] : null;

        if (string.IsNullOrWhiteSpace(value))
        {
            errors[name] = [Required(name)];
            return null;
        }

        return value;
    }

    /// <summary>
    /// A 400 validation problem in the shape the <c>[ApiController]</c> filter answered with,
    /// including the trace ID it added.
    /// </summary>
    public static IResult ValidationProblem(HttpContext httpContext, IDictionary<string, string[]> errors)
        => Results.ValidationProblem(
            errors,
            extensions: new Dictionary<string, object?>
            {
                ["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier,
            });

    private static string Required(string name) => $"The {name} field is required.";
}
