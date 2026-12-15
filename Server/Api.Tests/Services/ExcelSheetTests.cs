// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Gaeco.ExcelImporter.Api.Services;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// Choosing the worksheet of a workbook with several.
/// </summary>
public class ExcelSheetTests
{
    private readonly ExcelProcessingService _service = new();

    [Fact]
    public void GetSheetNames_ListsTheWorksheetsInOrder() =>
        Assert.Equal(["Portfolio", "Notes"], _service.GetSheetNames(Workbook()));

    [Fact]
    public async Task ProcessExcelFileAsync_ReadsTheFirstSheet_WithoutAName()
    {
        var rows = (await _service.ProcessExcelFileAsync(Workbook())).ToList();

        Assert.Equal("B-1", Assert.Single(rows).Data["ID"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_ReadsTheNamedSheet_WithoutRegardToCase()
    {
        var rows = (await _service.ProcessExcelFileAsync(Workbook(), "notes")).ToList();

        Assert.Equal("Call the owner", Assert.Single(rows).Data["Note"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_RejectsASheetTheFileDoesNotHave() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ProcessExcelFileAsync(Workbook(), "Buildings"));

    /// <summary>A workbook of two sheets, each a header and one row, with inline strings.</summary>
    private static IFormFile Workbook()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var sheets = workbookPart.Workbook.AppendChild(new Sheets());

            AddSheet(workbookPart, sheets, 1, "Portfolio", "ID", "B-1");
            AddSheet(workbookPart, sheets, 2, "Notes", "Note", "Call the owner");
        }

        var bytes = stream.ToArray();
        var file = Substitute.For<IFormFile>();
        file.OpenReadStream().Returns(_ => new MemoryStream(bytes));
        file.FileName.Returns("portfolio.xlsx");
        file.Length.Returns(bytes.Length);
        return file;
    }

    private static void AddSheet(WorkbookPart workbookPart, Sheets sheets, uint id, string name, string header, string value)
    {
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        worksheetPart.Worksheet = new Worksheet(new SheetData(
            new Row(Text("A1", header)) { RowIndex = 1 },
            new Row(Text("A2", value)) { RowIndex = 2 }));
        sheets.Append(new Sheet { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = id, Name = name });
    }

    private static Cell Text(string reference, string text) =>
        new(new InlineString(new Text(text))) { CellReference = reference, DataType = CellValues.InlineString };
}
