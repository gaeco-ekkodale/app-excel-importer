// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Extensions.ServiceExtensions;

using Gaeco.ExcelImporter.Api.Options;
using Gaeco.ExcelImporter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

/// <summary>
/// Registers the database access.
/// </summary>
public static class DataAccessExtensions
{
    /// <summary>
    /// Adds the PostgreSQL-backed <see cref="ExcelImporterDbContext"/>. Expects
    /// <see cref="PostgresOptions"/> to be registered.
    /// </summary>
    public static void AddPostgres(this IServiceCollection services) =>
        services.AddDbContext<ExcelImporterDbContext>((provider, builder) =>
        {
            var postgresOptions = provider.GetRequiredService<IOptions<PostgresOptions>>().Value;
            builder.UseNpgsql(postgresOptions.ToConnectionString());
        });
}
