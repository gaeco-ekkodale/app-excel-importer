// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Gaeco.ExcelImporter.Api.Tests.Migrations;

/// <summary>
/// The migration to importer-wide node identities, on a database that holds a record in two use
/// cases.
/// </summary>
public sealed class SharedNodeIdentitiesMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARecordOfTwoUseCases_KeepsOneIdentity()
    {
        var server = await TestPostgres.ConnectionStringAsync();
        var name = $"test_{Guid.NewGuid():N}";
        await ExecuteAsync(server, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            await using var db = new ExcelImporterDbContext(
                new DbContextOptionsBuilder<ExcelImporterDbContext>().UseNpgsql(connectionString).Options);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261113202016_InitialCreate", cancellationToken: Ct);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO node_identities ("Id", "UseCaseId", "ClassificationIdentifier", "SourceId", "NodeId") VALUES
                    (gen_random_uuid(), gen_random_uuid(), 'Portfolio', 'Westfund', gen_random_uuid()),
                    (gen_random_uuid(), gen_random_uuid(), 'Portfolio', 'Westfund', gen_random_uuid()),
                    (gen_random_uuid(), gen_random_uuid(), 'Portfolio', 'ekkodale', gen_random_uuid());
                """,
                Ct);

            await db.Database.MigrateAsync(Ct);

            Assert.Equal(1, await db.NodeIdentities.CountAsync(node => node.SourceId == "Westfund", Ct));
            Assert.Equal(1, await db.NodeIdentities.CountAsync(node => node.SourceId == "ekkodale", Ct));
        }
        finally
        {
            await TestPostgres.DropDatabaseAsync(connectionString);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
