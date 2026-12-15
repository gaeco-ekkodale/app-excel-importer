// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Options;

using System.ComponentModel.DataAnnotations;
using Npgsql;

/// <summary>
/// Connection settings for the PostgreSQL database holding the importer's projections of the
/// guideline, ontology and use case topics, the read positions of the consumers filling them, and
/// the importer's own record of what it has delivered.
/// </summary>
/// <remarks>
/// Has to survive a restart: the delivered node GUIDs are recoverable from nowhere else.
/// </remarks>
public class PostgresOptions
{
    /// <summary>
    /// Name of the configuration section holding these options.
    /// </summary>
    public const string SectionName = "Postgres";

    /// <summary>
    /// Database server host.
    /// </summary>
    [Required]
    public string Host { get; set; } = "localhost";

    /// <summary>
    /// Database server port.
    /// </summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 5432;

    /// <summary>
    /// Name of the database.
    /// </summary>
    [Required]
    public string Database { get; set; } = "postgres";

    /// <summary>
    /// Username for the database connection.
    /// </summary>
    [Required]
    public string User { get; set; } = string.Empty;

    /// <summary>
    /// Password for the database connection.
    /// </summary>
    [Required]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Builds the Npgsql connection string from the configured parts.
    /// </summary>
    /// <remarks>
    /// Assembled by the builder rather than interpolated, so a value carrying a semicolon, a quote
    /// or an equals sign is escaped instead of splitting the string. Generated passwords contain
    /// those routinely, and interpolating one either broke the connection or let part of the value
    /// be read as a further Npgsql option.
    /// <para/>
    /// GSS encryption is switched off: Npgsql 10 tries it first, and the .NET 10 runtime image has
    /// no libgssapi_krb5, so every start logged an error before falling back. The platform's
    /// databases do not use Kerberos.
    /// </remarks>
    public string ToConnectionString() =>
        new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = Database,
            Username = User,
            Password = Password,
            GssEncryptionMode = GssEncryptionMode.Disable,
        }.ConnectionString;
}
