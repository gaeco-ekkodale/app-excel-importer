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
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(TestPostgres))]

namespace Gaeco.ExcelImporter.Api.Tests.TestData;

/// <summary>
/// The PostgreSQL 18 server of the test run: one container, started on first use and removed after
/// the last test. Needs a Docker engine.
/// </summary>
/// <remarks>
/// <see cref="CreateDatabaseAsync"/> gives every caller a database of its own, copied from a
/// template the service's migration ran on once.
/// </remarks>
public sealed class TestPostgres : IAsyncDisposable
{
    private const string Template = "excel_importer_template";
    private const long MemoryLimit = 512L * 1024 * 1024;

    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static PostgreSqlContainer? _container;
    private static bool _templateReady;

    /// <summary>The connection string of the server's default database.</summary>
    public static async Task<string> ConnectionStringAsync()
    {
        await Lock.WaitAsync();
        try
        {
            return (await StartAsync()).GetConnectionString();
        }
        finally
        {
            Lock.Release();
        }
    }

    /// <summary>Creates a database with the service's schema; returns its connection string.</summary>
    public static async Task<string> CreateDatabaseAsync()
    {
        var name = $"test_{Guid.NewGuid():N}";
        string server;
        await Lock.WaitAsync();
        try
        {
            server = (await StartAsync()).GetConnectionString();
            if (!_templateReady)
            {
                await ExecuteAsync(server, $"CREATE DATABASE {Template}");
                // No pooled connection may stay on the template, or it cannot be copied.
                var template = new NpgsqlConnectionStringBuilder(server) { Database = Template, Pooling = false }.ConnectionString;
                await using (var db = new ExcelImporterDbContext(new DbContextOptionsBuilder<ExcelImporterDbContext>().UseNpgsql(template).Options))
                    await db.Database.MigrateAsync();
                _templateReady = true;
            }
        }
        finally
        {
            Lock.Release();
        }

        await ExecuteAsync(server, $"CREATE DATABASE {name} TEMPLATE {Template}");
        return new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
    }

    /// <summary>Drops a database of <see cref="CreateDatabaseAsync"/>.</summary>
    public static async Task DropDatabaseAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        await using (var connection = new NpgsqlConnection(connectionString))
            NpgsqlConnection.ClearPool(connection);
        await ExecuteAsync(new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString,
            $"DROP DATABASE IF EXISTS {builder.Database} WITH (FORCE)");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            _container = null;
            _templateReady = false;
        }
    }

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        if (_container is null)
        {
            var container = new PostgreSqlBuilder("postgres:18")
                .WithCreateParameterModifier(parameters => (parameters.HostConfig ??= new()).Memory = MemoryLimit)
                .Build();
            await container.StartAsync();
            _container = container;
        }
        return _container;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
