// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Benchmarks;

using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

/// <summary>
/// Writes a room list the size of a real building import: every row a space, every fifth row a new
/// storey, every 500th a new building, every 5,000th a new site. 48,000 rows give 57,706 nodes and
/// 172,992 relations. Text is kept in the shared string table, as Excel saves it.
/// </summary>
internal static class WorkbookGenerator
{
    public static void Write(string path, int rows)
    {
        var strings = new Dictionary<string, int>(StringComparer.Ordinal);
        int Shared(string text)
        {
            if (!strings.TryGetValue(text, out var index))
                strings[text] = index = strings.Count;
            return index;
        }

        using var document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var workbookPart = document.AddWorkbookPart();
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();

        using (var writer = OpenXmlWriter.Create(worksheetPart))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteStartElement(new SheetData());

            WriteRow(writer, 1, BenchModel.Columns.Select(column => (object)column.Header).ToArray(), Shared);
            for (var row = 0; row < rows; row++)
                WriteRow(writer, row + 2, Values(row), Shared);

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
        using (var writer = OpenXmlWriter.Create(sharedStringPart))
        {
            writer.WriteStartElement(new SharedStringTable());
            foreach (var text in strings.OrderBy(entry => entry.Value).Select(entry => entry.Key))
                writer.WriteElement(new SharedStringItem(new Text(text)));
            writer.WriteEndElement();
        }

        workbookPart.Workbook = new Workbook(new Sheets(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1,
            Name = "Rooms",
        }));
        workbookPart.Workbook.Save();
    }

    private static void WriteRow(OpenXmlWriter writer, int rowIndex, object[] values, Func<string, int> shared)
    {
        writer.WriteStartElement(new Row(), [new OpenXmlAttribute("r", string.Empty, rowIndex.ToString(CultureInfo.InvariantCulture))]);

        for (var column = 0; column < values.Length; column++)
        {
            var reference = ColumnName(column) + rowIndex.ToString(CultureInfo.InvariantCulture);
            writer.WriteElement(values[column] switch
            {
                string text => new Cell
                {
                    CellReference = reference,
                    DataType = CellValues.SharedString,
                    CellValue = new CellValue(shared(text)),
                },
                double number => new Cell { CellReference = reference, CellValue = new CellValue(number) },
                _ => throw new ArgumentOutOfRangeException(nameof(values)),
            });
        }

        writer.WriteEndElement();
    }

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (index++; index > 0; index = (index - 1) / 26)
            name = (char)('A' + ((index - 1) % 26)) + name;
        return name;
    }

    /// <summary>The cells of a data row, in the order of <see cref="BenchModel.Columns"/>.</summary>
    private static object[] Values(int row)
    {
        var site = row / 5_000;
        var building = row / 500;
        var storey = row / 5;
        var level = storey % 100;
        var siteId = $"SITE-{site:D3}";
        var buildingId = $"B-{building:D5}";
        var storeyId = $"{buildingId}-L{level:D2}";
        var spaceId = $"{storeyId}-R{row % 5:D3}";

        return
        [
            siteId, $"Campus {site}", Cities[site % Cities.Length],
            buildingId, $"Building {building} {Cities[building % Cities.Length]}", 1950d + building % 70, 1000d + building * 3.5,
            $"Hauptstrasse {building % 400 + 1}",
            storeyId, $"Level {level}", level * 3.2, 3.2, Uses[storey % Uses.Length],
            spaceId, $"Room {row % 5} on level {level}", $"{level:D2}.{row % 5:D3}", 10d + row % 97 * 1.25,
            (10d + row % 97 * 1.25) * 3.1, Uses[row % Uses.Length], 2.95 + row % 7 * 0.05, 14d + row % 31,
            Finishes[row % Finishes.Length], Finishes[(row + 1) % Finishes.Length], Finishes[(row + 2) % Finishes.Length],
            (double)(row % 12), $"Checked on site visit {row % 365 + 1} by team {row % 17}",
            Convert.ToBase64String(BitConverter.GetBytes((long)row * 2_654_435_761L)).TrimEnd('=') + $"{row:x6}",
        ];
    }

    private static readonly string[] Cities = ["Berlin", "Hamburg", "Munich", "Cologne", "Frankfurt", "Stuttgart", "Leipzig"];
    private static readonly string[] Uses = ["Office", "Meeting", "Storage", "Corridor", "Kitchen", "Sanitary", "Technical"];
    private static readonly string[] Finishes = ["Carpet", "Parquet", "Tiles", "Concrete", "Linoleum", "Plaster", "Paint"];
}
