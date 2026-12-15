// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Models;

namespace Gaeco.ExcelImporter.Api.Tests.Models;

/// <summary>
/// The column a mapping most likely meant, when the file does not have the one it names.
/// </summary>
public class ColumnNamesTests
{
    private static readonly string[] Columns = ["Building ID", "Construction year", "Gebäudename", "Energy_Class", "City"];

    [Theory]
    [InlineData("Constructionyear", "Construction year")]
    [InlineData("Construction Year", "Construction year")]
    [InlineData("Construction yaer", "Construction year")]
    [InlineData("Gebaeudename", "Gebäudename")]
    [InlineData("Energy-Class", "Energy_Class")]
    [InlineData("BuildingID", "Building ID")]
    public void Closest_FindsTheColumnMeant(string wanted, string expected) =>
        Assert.Equal(expected, ColumnNames.Closest(wanted, Columns));

    [Theory]
    [InlineData("Year of construction")]
    [InlineData("Owner")]
    [InlineData("")]
    public void Closest_IsNothing_WhenNoColumnIsClose(string wanted) =>
        Assert.Null(ColumnNames.Closest(wanted, Columns));
}
