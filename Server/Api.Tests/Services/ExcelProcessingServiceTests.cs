// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using System.Text;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

public class ExcelProcessingServiceTests
{
    private readonly IExcelProcessingService _excelProcessingService;

    public ExcelProcessingServiceTests()
    {
        _excelProcessingService = new ExcelProcessingService();
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithNullFile_ThrowsArgumentNullException()
    {
        // Arrange
        IFormFile file = null;

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => _excelProcessingService.ProcessExcelFileAsync(file));
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithNonExcelFile_ThrowsArgumentException()
    {
        // Arrange
        var mockFile = CreateMockFormFile("Some content", "test.txt");

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => _excelProcessingService.ProcessExcelFileAsync(mockFile));
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithEmptyFile_ThrowsArgumentException()
    {
        // Arrange
        var mockFile = CreateMockFormFile(string.Empty, "test.xlsx");
        mockFile.Length.Returns(0);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => _excelProcessingService.ProcessExcelFileAsync(mockFile));
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithValidExcelFile_ReturnsOneRowPerDataRow()
    {
        // Arrange
        var excelBytes = CreateValidExcelFile();
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "test.xlsx");

        // Act
        var result = await _excelProcessingService.ProcessExcelFileAsync(mockFile);

        // Assert
        Assert.NotNull(result);
        Assert.NotEmpty(result);

        var rows = result.ToList();
        Assert.Equal(2, rows.Count);

        // Every cell is reachable under its column header - the reader gives no column a special
        // meaning, which is what lets an arbitrary Excel file be mapped.
        Assert.Equal(
            new[] { "Number", "Name", "Value" },
            rows[0].Data.Keys.ToArray());

        Assert.Equal("P001", rows[0].Data["Number"]);
        Assert.Equal("Alpha", rows[0].Data["Name"]);
        Assert.Equal("100", rows[0].Data["Value"]);

        Assert.Equal("P002", rows[1].Data["Number"]);
        Assert.Equal("Beta", rows[1].Data["Name"]);
        Assert.Equal("200", rows[1].Data["Value"]);

        // A mapping spelling the column in another case still reaches its values, as the check
        // for missing identifying columns already accepts it.
        Assert.Equal("P001", rows[0].Data["NUMBER"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithExcelFileWithOnlyHeaders_ReturnsEmptyCollection()
    {
        // Arrange
        var excelBytes = CreateExcelFileWithOnlyHeaders();
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "headers_only.xlsx");

        // Act
        var result = await _excelProcessingService.ProcessExcelFileAsync(mockFile);

        // Assert
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithInvalidExcelStructure_ThrowsInvalidOperationException()
    {
        // Arrange
        var excelBytes = CreateExcelFileWithNoSheets();
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "invalid.xlsx");

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _excelProcessingService.ProcessExcelFileAsync(mockFile));
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithDateCells_ReturnsDatesInIsoFormat()
    {
        // Arrange - 44926 is Excel's serial number for 31.12.2022, shown as a date only by the
        // cell's style: once in a built-in date format, once in a custom one.
        var excelBytes = CreateExcelFileWithNumberCells(date1904: false);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "dates.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert - a date with a time of day keeps only the date.
        Assert.Single(rows);
        Assert.Equal("2022-12-31", rows[0].Data["BuiltInDate"]);
        Assert.Equal("2022-12-31", rows[0].Data["CustomDate"]);
        Assert.Equal("2022-12-31", rows[0].Data["DateTime"]);
        Assert.Equal("2022-12-31", rows[0].Data["IsoDate"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithTimeCells_ReturnsTimesInIsoFormat()
    {
        // Arrange - 0.5 is noon and 0.75 is 18:00, as fractions of a day.
        var excelBytes = CreateExcelFileWithNumberCells(date1904: false);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "times.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert - once in a built-in time format, once in a custom one.
        Assert.Equal("12:00:00", rows[0].Data["Time"]);
        Assert.Equal("18:00:00", rows[0].Data["CustomTime"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithTimeCellsIn1904DateSystem_ReturnsSameTimes()
    {
        // Arrange - the date system shifts days, not the time of day.
        var excelBytes = CreateExcelFileWithNumberCells(date1904: true);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "times1904.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert
        Assert.Equal("12:00:00", rows[0].Data["Time"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithNumberCellsNotStyledAsDate_ReturnsNumbersUnchanged()
    {
        // Arrange
        var excelBytes = CreateExcelFileWithNumberCells(date1904: false);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "dates.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert - a plain number, a number in a custom number format and a duration are
        // neither dates nor times.
        Assert.Equal("14360", rows[0].Data["Plain"]);
        Assert.Equal("44926", rows[0].Data["Decimal"]);
        Assert.Equal("1.5", rows[0].Data["Duration"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithDateCellsIn1904DateSystem_ReturnsDatesInIsoFormat()
    {
        // Arrange - in the 1904 date system the same serial number is 1462 days later.
        var excelBytes = CreateExcelFileWithNumberCells(date1904: true);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "dates1904.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert
        Assert.Equal("2027-01-01", rows[0].Data["BuiltInDate"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithFormulaAndInlineCells_ReturnsCellValuesOnly()
    {
        // Arrange
        var excelBytes = CreateExcelFileWithFormulaCells();
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "formulas.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert - a formula cell yields its calculated value, never its formula.
        Assert.Single(rows);
        Assert.Equal("6", rows[0].Data["Sum"]);
        Assert.Equal("P001-A", rows[0].Data["Concat"]);
        Assert.Equal("2022-12-31", rows[0].Data["FormulaDate"]);
        Assert.Equal("1", rows[0].Data["FormulaBool"]);
        Assert.Equal("Inline", rows[0].Data["Inline"]);
        Assert.Equal(string.Empty, rows[0].Data["Uncalculated"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithRichText_ReadsAllTextOfAString()
    {
        // Arrange - a shared string and an inline string, each split into formatted runs.
        var excelBytes = CreateExcelFileWithRichText();
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "richtext.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert
        var row = Assert.Single(rows);
        Assert.Equal("Haus Nord", row.Data["Shared"]);
        Assert.Equal("Gebäude 7", row.Data["Inline"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithManyRows_ReadsEveryRowInOrder()
    {
        // Arrange - consecutive rows of shared strings, dates and gaps, with an empty row between
        // them: the worksheet is read row by row, and no row may be lost at a row boundary.
        var excelBytes = CreateExcelFileWithManyRows(dataRows: 5);
        var mockFile = CreateMockFormFileFromBytes(excelBytes, "many.xlsx");

        // Act
        var rows = (await _excelProcessingService.ProcessExcelFileAsync(mockFile)).ToList();

        // Assert - the empty row is skipped, every other one is there in file order.
        Assert.Equal(["P1", "P2", "P3", "P4", "P5"], rows.Select(row => row.Data["Number"]));
        Assert.All(rows, row => Assert.Equal("Alpha", row.Data["Name"]));
        Assert.All(rows, row => Assert.Equal("2022-12-31", row.Data["Built"]));

        // A cell the row leaves out reads as null under its header, and the cells after it stay
        // under their own columns.
        Assert.Null(rows[1].Data["Note"]);
        Assert.Equal("100", rows[1].Data["Value"]);
        Assert.Equal("note 1", rows[0].Data["Note"]);
        Assert.Equal("100", rows[0].Data["Value"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_EnumeratedTwice_ReadsTheSameRows()
    {
        // Arrange
        var mockFile = CreateMockFormFileFromBytes(CreateExcelFileWithManyRows(dataRows: 3), "twice.xlsx");
        var result = await _excelProcessingService.ProcessExcelFileAsync(mockFile);

        // Act
        var first = result.Select(row => row.Data["Number"]).ToList();
        var second = result.Select(row => row.Data["Number"]).ToList();

        // Assert
        Assert.Equal(["P1", "P2", "P3"], first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithABlankHeaderCellLeftOut_KeepsTheHeadersInTheirColumns()
    {
        // Arrange - Excel writes no cell for a blank one, so the header row skips column B.
        var excelBytes = CreateWorkbook((sheetData, strings) =>
        {
            sheetData.Append(new Row(
                CreateCellWithReference("Number", "A1", strings),
                CreateCellWithReference("Value", "C1", strings)) { RowIndex = 1 });
            sheetData.Append(new Row(
                CreateCellWithReference("P1", "A2", strings),
                CreateCellWithReference("unnamed", "B2", strings),
                CreateCellWithReference("100", "C2", strings)) { RowIndex = 2 });
        });

        // Act
        var row = Assert.Single(await _excelProcessingService.ProcessExcelFileAsync(CreateMockFormFileFromBytes(excelBytes, "gap.xlsx")));

        // Assert
        Assert.Equal("P1", row.Data["Number"]);
        Assert.Equal("100", row.Data["Value"]);
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithCellsWithoutReferences_ReadsThemInTheirOrder()
    {
        // Arrange - a cell without a reference is in the column after the one before it.
        var excelBytes = CreateWorkbook((sheetData, strings) =>
        {
            sheetData.Append(new Row(
                Unreferenced(CreateCellWithReference("Number", "A1", strings)),
                Unreferenced(CreateCellWithReference("Name", "B1", strings))) { RowIndex = 1 });
            sheetData.Append(new Row(
                Unreferenced(CreateCellWithReference("P1", "A2", strings)),
                Unreferenced(CreateCellWithReference("Alpha", "B2", strings))) { RowIndex = 2 });
        });

        // Act
        var row = Assert.Single(await _excelProcessingService.ProcessExcelFileAsync(CreateMockFormFileFromBytes(excelBytes, "unreferenced.xlsx")));

        // Assert
        Assert.Equal("P1", row.Data["Number"]);
        Assert.Equal("Alpha", row.Data["Name"]);

        static Cell Unreferenced(Cell cell)
        {
            cell.CellReference = null;
            return cell;
        }
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithACellBeyondTheLastColumn_ThrowsFileFormatExceptionWhileReading()
    {
        // Arrange
        var excelBytes = CreateWorkbook((sheetData, strings) =>
        {
            sheetData.Append(new Row(CreateCellWithReference("Number", "A1", strings)) { RowIndex = 1 });
            sheetData.Append(new Row(CreateCellWithReference("P1", "XFE2", strings)) { RowIndex = 2 });
        });
        var rows = await _excelProcessingService.ProcessExcelFileAsync(CreateMockFormFileFromBytes(excelBytes, "wide.xlsx"));

        // Act & Assert
        Assert.Throws<FileFormatException>(() => rows.ToList());
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithSharedStringsLargerThanAPartMayBe_ThrowsFileFormatException()
    {
        // Arrange
        var excelBytes = CreateWorkbook((sheetData, strings) =>
        {
            sheetData.Append(new Row(CreateCellWithReference("Number", "A1", strings)) { RowIndex = 1 });
            sheetData.Append(new Row(CreateCellWithReference(new string('x', 20_000), "A2", strings)) { RowIndex = 2 });
        });
        var service = new ExcelProcessingService { MaxCharactersInPart = 10_000 };

        // Act & Assert
        await Assert.ThrowsAsync<FileFormatException>(
            () => service.ProcessExcelFileAsync(CreateMockFormFileFromBytes(excelBytes, "bomb.xlsx")));
    }

    [Fact]
    public async Task ProcessExcelFileAsync_WithAWorksheetLargerThanAPartMayBe_ThrowsFileFormatExceptionWhileReading()
    {
        // Arrange - the text is inline, so only the worksheet is large.
        var excelBytes = CreateWorkbook((sheetData, strings) =>
        {
            sheetData.Append(new Row(CreateCellWithReference("Number", "A1", strings)) { RowIndex = 1 });
            sheetData.Append(new Row(new Cell
            {
                CellReference = "A2",
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(new string('x', 20_000))),
            }) { RowIndex = 2 });
        });
        var service = new ExcelProcessingService { MaxCharactersInPart = 10_000 };
        var rows = await service.ProcessExcelFileAsync(CreateMockFormFileFromBytes(excelBytes, "bomb.xlsx"));

        // Act & Assert
        Assert.Throws<FileFormatException>(() => rows.ToList());
    }

    [Fact]
    public void GetSheetNames_WithAWorkbookLargerThanAPartMayBe_ThrowsFileFormatException()
    {
        // Arrange
        var excelBytes = CreateWorkbook((sheetData, strings) =>
            sheetData.Append(new Row(CreateCellWithReference("Number", "A1", strings)) { RowIndex = 1 }));
        var service = new ExcelProcessingService { MaxCharactersInPart = 50 };

        // Act & Assert
        Assert.Throws<FileFormatException>(
            () => service.GetSheetNames(CreateMockFormFileFromBytes(excelBytes, "bomb.xlsx")));
    }

    /// <summary>A workbook of one worksheet, whose rows <paramref name="fill"/> appends.</summary>
    private static byte[] CreateWorkbook(Action<SheetData, SharedStringTablePart> fill)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());
            workbookPart.Workbook.AppendChild(new Sheets()).Append(
                new Sheet { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" });

            fill(worksheetPart.Worksheet.GetFirstChild<SheetData>()!, sharedStringPart);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private IFormFile CreateMockFormFile(string content, string fileName)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        var stream = new MemoryStream(bytes);
        var formFile = Substitute.For<IFormFile>();

        formFile.OpenReadStream().Returns(stream);
        formFile.FileName.Returns(fileName);
        formFile.Length.Returns(bytes.Length);

        return formFile;
    }

    private IFormFile CreateMockFormFileFromBytes(byte[] bytes, string fileName)
    {
        var formFile = Substitute.For<IFormFile>();

        // A new stream per call, as an uploaded file gives: the reader opens the file once for the
        // workbook and again for every enumeration of its rows.
        formFile.OpenReadStream().Returns(_ => new MemoryStream(bytes));
        formFile.FileName.Returns(fileName);
        formFile.Length.Returns(bytes.Length);

        return formFile;
    }

    private byte[] CreateExcelFileWithManyRows(int dataRows)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            // Cell styles by index: 0 General, 1 built-in m/d/yyyy (14).
            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = new Stylesheet(
                new Fonts(new Font()),
                new Fills(new Fill()),
                new Borders(new Border()),
                new CellFormats(
                    new CellFormat { NumberFormatId = 0 },
                    new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true }));

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" });

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>()!;

            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("Number", "A1", sharedStringPart),
                CreateCellWithReference("Name", "B1", sharedStringPart),
                CreateCellWithReference("Built", "C1", sharedStringPart),
                CreateCellWithReference("Note", "D1", sharedStringPart),
                CreateCellWithReference("Value", "E1", sharedStringPart));
            sheetData.Append(headerRow);

            uint rowIndex = 2;
            for (var i = 1; i <= dataRows; i++)
            {
                var row = new Row() { RowIndex = rowIndex };
                row.Append(
                    CreateCellWithReference($"P{i}", $"A{rowIndex}", sharedStringPart),
                    CreateCellWithReference("Alpha", $"B{rowIndex}", sharedStringPart),
                    CreateNumberCell("44926", $"C{rowIndex}", styleIndex: 1));

                // Every second row leaves the note out altogether.
                if (i % 2 == 1)
                    row.Append(CreateCellWithReference($"note {i}", $"D{rowIndex}", sharedStringPart));

                row.Append(CreateNumberCell("100", $"E{rowIndex}", styleIndex: 0));
                sheetData.Append(row);
                rowIndex++;

                // An empty row after the second one, its cells present but blank.
                if (i == 2)
                {
                    sheetData.Append(new Row(
                        new Cell { CellReference = $"A{rowIndex}", CellValue = new CellValue(string.Empty) },
                        new Cell { CellReference = $"B{rowIndex}", InlineString = new InlineString(new Text(" ")), DataType = CellValues.InlineString })
                    { RowIndex = rowIndex });
                    rowIndex++;
                }
            }

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private byte[] CreateValidExcelFile()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            var sheet = new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" };
            sheets.Append(sheet);

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>();

            // Header row
            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("Number", "A1", sharedStringPart),
                CreateCellWithReference("Name", "B1", sharedStringPart),
                CreateCellWithReference("Value", "C1", sharedStringPart)
            );
            sheetData.Append(headerRow);

            // Data rows
            var row1 = new Row() { RowIndex = 2 };
            row1.Append(
                CreateCellWithReference("P001", "A2", sharedStringPart),
                CreateCellWithReference("Alpha", "B2", sharedStringPart),
                CreateCellWithReference("100", "C2", sharedStringPart)
            );
            sheetData.Append(row1);

            var row2 = new Row() { RowIndex = 3 };
            row2.Append(
                CreateCellWithReference("P002", "A3", sharedStringPart),
                CreateCellWithReference("Beta", "B3", sharedStringPart),
                CreateCellWithReference("200", "C3", sharedStringPart)
            );
            sheetData.Append(row2);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private byte[] CreateExcelFileWithOnlyHeaders()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            var sheet = new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" };
            sheets.Append(sheet);

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>();

            // Header row only
            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("Number", "A1", sharedStringPart),
                CreateCellWithReference("Name", "B1", sharedStringPart),
                CreateCellWithReference("Value", "C1", sharedStringPart)
            );
            sheetData.Append(headerRow);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private byte[] CreateExcelFileWithNumberCells(bool date1904)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            if (date1904)
                workbookPart.Workbook.WorkbookProperties = new WorkbookProperties { Date1904 = true };

            // Cell styles by index: 0 General, 1 built-in m/d/yyyy (14), 2 custom dd/mm/yyyy,
            // 3 custom #,##0.00 "Tage", 4 built-in h:mm (20), 5 built-in m/d/yyyy h:mm (22),
            // 6 custom hh:mm, 7 built-in [h]:mm:ss (46).
            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = new Stylesheet(
                new NumberingFormats(
                    new NumberingFormat { NumberFormatId = 164, FormatCode = "dd/mm/yyyy" },
                    new NumberingFormat { NumberFormatId = 165, FormatCode = "#,##0.00 \"Tage\"" },
                    new NumberingFormat { NumberFormatId = 166, FormatCode = "hh:mm" }),
                new Fonts(new Font()),
                new Fills(new Fill()),
                new Borders(new Border()),
                new CellFormats(
                    new CellFormat { NumberFormatId = 0 },
                    new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 165, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 20, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 22, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 166, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 46, ApplyNumberFormat = true }));

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" });

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>();

            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("BuiltInDate", "A1", sharedStringPart),
                CreateCellWithReference("CustomDate", "B1", sharedStringPart),
                CreateCellWithReference("DateTime", "C1", sharedStringPart),
                CreateCellWithReference("IsoDate", "D1", sharedStringPart),
                CreateCellWithReference("Plain", "E1", sharedStringPart),
                CreateCellWithReference("Decimal", "F1", sharedStringPart),
                CreateCellWithReference("Time", "G1", sharedStringPart),
                CreateCellWithReference("CustomTime", "H1", sharedStringPart),
                CreateCellWithReference("Duration", "I1", sharedStringPart));
            sheetData.Append(headerRow);

            var dataRow = new Row() { RowIndex = 2 };
            dataRow.Append(
                CreateNumberCell("44926", "A2", styleIndex: 1),
                CreateNumberCell("44926", "B2", styleIndex: 2),
                CreateNumberCell("44926.75", "C2", styleIndex: 5),
                new Cell { CellReference = "D2", CellValue = new CellValue("2022-12-31T00:00:00"), DataType = CellValues.Date },
                CreateNumberCell("14360", "E2", styleIndex: 0),
                CreateNumberCell("44926", "F2", styleIndex: 3),
                CreateNumberCell("0.5", "G2", styleIndex: 4),
                CreateNumberCell("0.75", "H2", styleIndex: 6),
                CreateNumberCell("1.5", "I2", styleIndex: 7));
            sheetData.Append(dataRow);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private byte[] CreateExcelFileWithFormulaCells()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            // Cell styles by index: 0 General, 1 built-in m/d/yyyy (14).
            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = new Stylesheet(
                new Fonts(new Font()),
                new Fills(new Fill()),
                new Borders(new Border()),
                new CellFormats(
                    new CellFormat { NumberFormatId = 0 },
                    new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true }));

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" });

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>();

            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("Sum", "A1", sharedStringPart),
                CreateCellWithReference("Concat", "B1", sharedStringPart),
                CreateCellWithReference("FormulaDate", "C1", sharedStringPart),
                CreateCellWithReference("FormulaBool", "D1", sharedStringPart),
                CreateCellWithReference("Inline", "E1", sharedStringPart),
                CreateCellWithReference("Uncalculated", "F1", sharedStringPart));
            sheetData.Append(headerRow);

            var dataRow = new Row() { RowIndex = 2 };
            dataRow.Append(
                new Cell { CellReference = "A2", CellFormula = new CellFormula("SUM(1,2,3)"), CellValue = new CellValue("6") },
                new Cell { CellReference = "B2", CellFormula = new CellFormula("\"P001\"&\"-A\""), CellValue = new CellValue("P001-A"), DataType = CellValues.String },
                new Cell { CellReference = "C2", CellFormula = new CellFormula("DATE(2022,12,31)"), CellValue = new CellValue("44926"), StyleIndex = 1 },
                new Cell { CellReference = "D2", CellFormula = new CellFormula("1=1"), CellValue = new CellValue("1"), DataType = CellValues.Boolean },
                new Cell { CellReference = "E2", InlineString = new InlineString(new Text("Inline")), DataType = CellValues.InlineString },
                new Cell { CellReference = "F2", CellFormula = new CellFormula("NOW()") });
            sheetData.Append(dataRow);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private byte[] CreateExcelFileWithRichText()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
            sharedStringPart.SharedStringTable = new SharedStringTable();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            worksheetPart.Worksheet = new Worksheet(new SheetData());

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet() { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Sheet1" });

            var sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>()!;

            var headerRow = new Row() { RowIndex = 1 };
            headerRow.Append(
                CreateCellWithReference("Shared", "A1", sharedStringPart),
                CreateCellWithReference("Inline", "B1", sharedStringPart));
            sheetData.Append(headerRow);

            // Shared string 2: "Haus" in bold, then " Nord".
            sharedStringPart.SharedStringTable.AppendChild(new SharedStringItem(
                new Run(new RunProperties(new Bold()), new Text("Haus")),
                new Run(new Text(" Nord") { Space = SpaceProcessingModeValues.Preserve })));

            var dataRow = new Row() { RowIndex = 2 };
            dataRow.Append(
                new Cell { CellReference = "A2", CellValue = new CellValue("2"), DataType = CellValues.SharedString },
                new Cell
                {
                    CellReference = "B2",
                    DataType = CellValues.InlineString,
                    InlineString = new InlineString(
                        new Run(new Text("Gebäude")),
                        new Run(new Text(" 7") { Space = SpaceProcessingModeValues.Preserve })),
                });
            sheetData.Append(dataRow);

            sharedStringPart.SharedStringTable.Save();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static Cell CreateNumberCell(string value, string cellReference, uint styleIndex)
    {
        return new Cell
        {
            CellReference = cellReference,
            CellValue = new CellValue(value),
            StyleIndex = styleIndex
        };
    }

    private byte[] CreateExcelFileWithNoSheets()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static Cell CreateCellWithReference(string text, string cellReference, SharedStringTablePart sharedStringPart)
    {
        var sharedStringTable = sharedStringPart.SharedStringTable;
        int index = 0;

        // Check if string already exists in SharedStringTable
        foreach (var item in sharedStringTable.Elements<SharedStringItem>())
        {
            if (item.InnerText == text)
            {
                return new Cell
                {
                    CellReference = cellReference,
                    CellValue = new CellValue(index.ToString()),
                    DataType = CellValues.SharedString
                };
            }
            index++;
        }

        // Add new string to SharedStringTable
        sharedStringTable.AppendChild(new SharedStringItem(new Text(text)));

        return new Cell
        {
            CellReference = cellReference,
            CellValue = new CellValue(index.ToString()),
            DataType = CellValues.SharedString
        };
    }
}