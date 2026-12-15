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
/// <c>GET api/import</c>: lists the spreadsheets the importer knows, most recently imported first.
/// The optional query parameter <c>useCaseId</c> shows only the spreadsheets feeding one use case.
/// </summary>
public sealed class ListSpreadsheetsEndpoint(ExcelImporterDbContext dbContext,
    IImportRights rights)
    : EndpointWithoutRequest<IReadOnlyList<ImportSourceSummary>>
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get("api/import");
        Tags("Upload");
        Description(builder => builder
            .Produces<IReadOnlyList<ImportSourceSummary>>(StatusCodes.Status200OK, "application/json"),
            clearDefaults: true);
        Summary(summary =>
        {
            summary.Summary = "Lists the spreadsheets the importer knows, most recently imported first.";
            summary.Params["useCaseId"] = "Optional filter, to show only the spreadsheets feeding one use case.";
        });
    }

    /// <inheritdoc />
    public override async Task HandleAsync(CancellationToken ct)
    {
        var useCaseFilter = Query<string>("useCaseId", isRequired: false);

        var query = dbContext.ImportSources.AsNoTracking();

        // A filter that is no GUID names no use case, so nothing matches it.
        if (!string.IsNullOrWhiteSpace(useCaseFilter))
        {
            query = Guid.TryParse(useCaseFilter, out var useCaseId)
                ? query.Where(source => source.UseCaseId == useCaseId)
                : query.Where(_ => false);
        }

        // The counts per spreadsheet in one query each, rather than per row: what it last sent.
        var nodeCounts = await dbContext.SentNodes
            .Where(node => query.Any(source => source.Id == node.ImportSourceId))
            .GroupBy(node => node.ImportSourceId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.Key, entry => entry.Count, ct);
        var relationCounts = await dbContext.SentRelations
            .Where(relation => query.Any(source => source.Id == relation.ImportSourceId))
            .GroupBy(relation => relation.ImportSourceId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.Key, entry => entry.Count, ct);

        // The latest batch of each, picked here: a spreadsheet has a batch per upload, not thousands.
        var latestBatches = (await dbContext.ImportBatches
                .AsNoTracking()
                .Where(batch => query.Any(source => source.Id == batch.ImportSourceId))
                .ToListAsync(ct))
            .GroupBy(batch => batch.ImportSourceId)
            .ToDictionary(group => group.Key, group => BatchReport.Of(group.MaxBy(batch => batch.StartedAt)!));

        var rows = await query
            .OrderByDescending(source => source.UpdatedAt)
            .Select(source => new
            {
                source.Id,
                source.UseCaseId,
                source.FileName,
                source.MappingFileName,
                source.CreatedAt,
                source.UpdatedAt,
                HasMapping = source.MappingDocument != null,
                source.SheetName,
            })
            .ToListAsync(ct);

        // Only the spreadsheets of use cases the caller may import into.
        var permitted = await rights.ImportableAsync(User, [.. rows.Select(source => source.UseCaseId).Distinct()], ct);

        var sources = rows
            .Where(source => permitted.Contains(source.UseCaseId))
            .Select(source => new ImportSourceSummary(
                source.Id,
                source.UseCaseId.ToString("D"),
                source.FileName,
                source.MappingFileName,
                source.CreatedAt,
                source.UpdatedAt,
                source.HasMapping,
                source.SheetName,
                nodeCounts.GetValueOrDefault(source.Id),
                relationCounts.GetValueOrDefault(source.Id),
                latestBatches.GetValueOrDefault(source.Id)))
            .ToList();

        await Send.OkAsync(sources, ct);
    }
}
