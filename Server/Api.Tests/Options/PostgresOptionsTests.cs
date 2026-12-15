// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Options;
using Npgsql;

namespace Gaeco.ExcelImporter.Api.Tests.Options;

public class PostgresOptionsTests
{
    private static PostgresOptions Options(string password = "pw", string database = "db") => new()
    {
        Host = "localhost",
        Port = 5432,
        Database = database,
        User = "importer",
        Password = password,
    };

    [Fact]
    public void ToConnectionString_CarriesEveryConfiguredPart()
    {
        var parsed = new NpgsqlConnectionStringBuilder(Options().ToConnectionString());

        Assert.Equal("localhost", parsed.Host);
        Assert.Equal(5432, parsed.Port);
        Assert.Equal("db", parsed.Database);
        Assert.Equal("importer", parsed.Username);
        Assert.Equal("pw", parsed.Password);
    }

    // Npgsql 10 tries GSS encryption first, which logs an error on every start in the .NET 10
    // runtime image (no libgssapi_krb5).
    [Fact]
    public void ToConnectionString_DisablesGssEncryption()
    {
        var parsed = new NpgsqlConnectionStringBuilder(Options().ToConnectionString());

        Assert.Equal(GssEncryptionMode.Disable, parsed.GssEncryptionMode);
    }

    // The string used to be interpolated, which broke on exactly these characters: a password
    // containing a semicolon ended the value and turned its remainder into further connection
    // options. Generated passwords carry them routinely.
    [Theory]
    [InlineData("pass;word")]
    [InlineData("pass'word")]
    [InlineData("pass\"word")]
    [InlineData("pass=word")]
    [InlineData("pass word")]
    [InlineData("a;b='c';d")]
    public void ToConnectionString_KeepsPasswordsWithDelimitersIntact(string password)
    {
        var parsed = new NpgsqlConnectionStringBuilder(Options(password: password).ToConnectionString());

        Assert.Equal(password, parsed.Password);
        Assert.Equal("db", parsed.Database);
    }

    [Fact]
    public void ToConnectionString_KeepsDatabaseNamesWithDelimitersIntact()
    {
        var parsed = new NpgsqlConnectionStringBuilder(Options(database: "my;db").ToConnectionString());

        Assert.Equal("my;db", parsed.Database);
        Assert.Equal("pw", parsed.Password);
    }
}
