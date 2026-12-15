// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Services;

using System.Security.Claims;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// What the caller may import into one use case: the properties of classifications one of their
/// groups may write.
/// </summary>
public sealed class ImportPermission
{
    // Null for everything.
    private readonly HashSet<(string Classification, string Property)>? _writable;

    private ImportPermission(HashSet<(string Classification, string Property)>? writable) => _writable = writable;

    /// <summary>Everything may be written; for running without the access rights.</summary>
    public static ImportPermission Everything { get; } = new(null);

    /// <summary>The properties the given rights let the caller write.</summary>
    public static ImportPermission Of(IEnumerable<ClassificationPropertyRight> rights) =>
        new([.. rights.Where(right => right.CanWrite).Select(right => (right.ClassificationIdentifier, right.PropertyIdentifier))]);

    /// <summary>Whether anything may be imported: at least one property may be written.</summary>
    public bool MayImport => _writable is null || _writable.Count > 0;

    /// <summary>Whether a value may be written to a property of a classification.</summary>
    public bool MayWrite(string classificationIdentifier, string propertyIdentifier) =>
        _writable is null || _writable.Contains((classificationIdentifier, propertyIdentifier));
}

/// <summary>
/// The access rights of the caller, from the access projection: the importer is where data enters
/// the graph, so it is where the rights to write it are checked.
/// </summary>
public interface IImportRights
{
    /// <summary>What the caller may import into a use case.</summary>
    /// <param name="user">The caller, with the <c>groups</c> claim of their token.</param>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<ImportPermission> InUseCaseAsync(ClaimsPrincipal user, Guid useCaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The use cases among <paramref name="useCaseIds"/> the caller may import into, as
    /// <see cref="ImportPermission.MayImport"/> decides, without loading the rights.
    /// </summary>
    /// <param name="user">The caller, with the <c>groups</c> claim of their token.</param>
    /// <param name="useCaseIds">The use cases to check.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlySet<Guid>> ImportableAsync(ClaimsPrincipal user, IReadOnlyCollection<Guid> useCaseIds, CancellationToken cancellationToken = default);
}

/// <summary>Shortcuts on <see cref="IImportRights"/>.</summary>
public static class ImportRightsExtensions
{
    /// <summary>Whether the caller may import into the use case at all, see <see cref="IImportRights.ImportableAsync"/>.</summary>
    public static async Task<bool> MayImportAsync(
        this IImportRights rights, ClaimsPrincipal user, Guid useCaseId, CancellationToken cancellationToken = default) =>
        (await rights.ImportableAsync(user, [useCaseId], cancellationToken)).Contains(useCaseId);
}

/// <inheritdoc />
public sealed class ImportRights(IAccessCatalog catalog, ExcelImporterDbContext db) : IImportRights
{
    // Written by the Keycloak group membership mapper, with full paths such as /Planners.
    private const string GroupsClaim = "groups";

    // The groups of the caller, resolved once per request.
    private IReadOnlyList<Guid>? _groups;

    /// <inheritdoc />
    public async Task<ImportPermission> InUseCaseAsync(
        ClaimsPrincipal user, Guid useCaseId, CancellationToken cancellationToken = default)
    {
        var groups = await GroupsAsync(user, cancellationToken);
        if (groups.Count == 0)
            return ImportPermission.Of([]);

        return ImportPermission.Of(await catalog.GetEffectiveRightsAsync(useCaseId, groups, cancellationToken));
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> ImportableAsync(
        ClaimsPrincipal user, IReadOnlyCollection<Guid> useCaseIds, CancellationToken cancellationToken = default)
    {
        var groups = await GroupsAsync(user, cancellationToken);
        if (groups.Count == 0 || useCaseIds.Count == 0)
            return new HashSet<Guid>();

        // One property the groups may write is enough, so the database stops at the first instead of
        // merging all rights of a use case (hundreds of thousands with an IFC guideline).
        var entity = db.Model.FindEntityType(typeof(ProjectedClassificationRights))
            ?? throw new InvalidOperationException($"{nameof(ProjectedClassificationRights)} is not mapped.");
        // Only the table name, from the model, goes into the SQL; the values are parameters.
        var table = db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        var sql = $"""
            SELECT u AS "Value" FROM unnest(@useCases) AS u
            WHERE EXISTS (
                SELECT 1 FROM {table} r
                WHERE r.use_case_id = u AND r.user_group_id = ANY(@groups)
                    AND EXISTS (SELECT 1 FROM jsonb_each_text(r.properties) AS p(key, value) WHERE p.value = @write))
            """;
        var importable = await db.Database.SqlQueryRaw<Guid>(sql,
            new NpgsqlParameter("useCases", useCaseIds.Distinct().ToArray()),
            new NpgsqlParameter("groups", groups.ToArray()),
            new NpgsqlParameter("write", NpgsqlDbType.Text) { Value = AccessRights.Write })
            .ToListAsync(cancellationToken);
        return importable.ToHashSet();
    }

    private async Task<IReadOnlyList<Guid>> GroupsAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        _groups ??= [.. await catalog.ResolveUserGroupIdsAsync(
            user.FindAll(GroupsClaim).Select(claim => claim.Value), cancellationToken)];
}
