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
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Gaeco.ExcelImporter.Api.Services;

/// <summary>
/// Service for processing Excel files.
/// </summary>
public partial class ExcelProcessingService : IExcelProcessingService
{
    /// <summary>
    /// The format gaeco stores dates in, the ISO 8601 date. Excel stores a date as a serial number
    /// and only its cell style makes it look like one, so the reader writes every date cell out in
    /// this format. A date with a time of day keeps only the date, as gaeco has no type for both.
    /// </summary>
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// The format gaeco stores times of day in, the ISO 8601 time. Excel stores a time as the
    /// fraction of a day, shown as a time by a cell style that shows no date.
    /// </summary>
    private const string TimeFormat = "HH:mm:ss";

    // Excel's built-in number formats that show a date (m/d/yyyy, d-mmm-yy, d-mmm, mmm-yy,
    // m/d/yyyy h:mm).
    private static readonly HashSet<uint> BuiltInDateFormatIds = [14, 15, 16, 17, 22];

    // Excel's built-in number formats that show a time of day only (h:mm AM/PM, h:mm:ss AM/PM,
    // h:mm, h:mm:ss). mm:ss, [h]:mm:ss and mmss.0 are left out, as they show a duration.
    private static readonly HashSet<uint> BuiltInTimeFormatIds = [18, 19, 20, 21];

    // Excel serial numbers FromOADate accepts: 01.01.0100 to 31.12.9999.
    private const double MinOADate = -657435.0;
    private const double MaxOADate = 2958465.99999999;

    // A workbook in the 1904 date system counts its serial numbers from 01.01.1904, 1462 days
    // later than the 1900 system FromOADate assumes.
    private const double Date1904Offset = 1462.0;

    // The number of columns of a worksheet, A to XFD.
    private const int MaxColumns = 16_384;

    /// <summary>
    /// The most characters one part of the workbook may unpack to, about 1 GiB of XML. An .xlsx is a
    /// zip archive, and a small upload can unpack to many gigabytes; the shared strings are held in
    /// memory whole. A real worksheet within the upload limit stays far below it.
    /// </summary>
    internal long MaxCharactersInPart { get; init; } = 1L << 30;

    /// <summary>
    /// What a cell style shows its number as.
    /// </summary>
    private enum NumberKind
    {
        /// <summary>A number, or anything else that is neither a date nor a time.</summary>
        Number,

        /// <summary>A date, possibly with a time of day.</summary>
        Date,

        /// <summary>A time of day without a date.</summary>
        Time,
    }

    /// <summary>
    /// Processes an Excel file and extracts its data rows.
    /// </summary>
    /// <param name="file">The Excel file to process.</param>
    /// <returns>
    /// The data rows, read from the file while they are enumerated. Each enumeration reads the
    /// worksheet again.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when the file is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the file is not an Excel file or is empty.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the Excel file is invalid.</exception>
    /// <exception cref="FileFormatException">
    /// Thrown when a part of the file is damaged or too large: here for the workbook, while the rows
    /// are enumerated for the worksheet.
    /// </exception>
    /// <inheritdoc />
    public Task<IEnumerable<ImportRow>> ProcessExcelFileAsync(IFormFile file, string? sheetName = null)
    {
        ValidateExcelFile(file);

        // Reading is synchronous throughout - the Task-returning signature is the interface's, kept
        // so the implementation can become asynchronous without changing every caller.
        try
        {
            return Task.FromResult(RejectingMalformed(ExtractRows(file, ReadWorkbook(file, sheetName))));
        }
        catch (Exception exception) when (IsMalformed(exception))
        {
            throw Malformed(exception);
        }
    }

    /// <summary>
    /// Reads everything but the rows, so a file that is no workbook is rejected before the import
    /// starts rather than halfway through it.
    /// </summary>
    private WorkbookValues ReadWorkbook(IFormFile file, string? sheetName)
    {
        using var stream = file.OpenReadStream();
        using var document = Open(stream);
        var workbookPart = document.WorkbookPart ?? throw new InvalidOperationException("No workbook part in Excel file");

        var sheets = workbookPart.Workbook.Sheets?.Cast<Sheet>().ToList() ?? [];
        if (sheets.Count == 0)
            throw new InvalidOperationException("The Excel file contains no worksheets");

        var sheet = string.IsNullOrWhiteSpace(sheetName)
            ? sheets[0]
            : sheets.FirstOrDefault(candidate => string.Equals(candidate.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase))
              ?? throw new InvalidOperationException($"The Excel file has no worksheet '{sheetName}'.");

        // Resolved here as well, so a sheet that points at no worksheet is rejected up front too.
        _ = (WorksheetPart)workbookPart.GetPartById(sheet.Id!);

        return new WorkbookValues(
            sheet.Id!.Value!,
            ReadSharedStrings(workbookPart.SharedStringTablePart),
            GetStyleKinds(workbookPart.WorkbookStylesPart?.Stylesheet),
            workbookPart.Workbook.WorkbookProperties?.Date1904?.Value ?? false);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetSheetNames(IFormFile file)
    {
        ValidateExcelFile(file);

        try
        {
            using var stream = file.OpenReadStream();
            using var document = Open(stream);

            return document.WorkbookPart?.Workbook.Sheets?.Cast<Sheet>()
                .Select(sheet => sheet.Name?.Value ?? string.Empty)
                .ToList() ?? [];
        }
        catch (Exception exception) when (IsMalformed(exception))
        {
            throw Malformed(exception);
        }
    }

    private SpreadsheetDocument Open(Stream stream) =>
        SpreadsheetDocument.Open(stream, false, new OpenSettings { MaxCharactersInPart = MaxCharactersInPart });

    /// <summary>
    /// Passes the rows on, turning a part that turns out malformed or too large while they are read
    /// into the <see cref="FileFormatException"/> the up-front checks throw.
    /// </summary>
    private static IEnumerable<ImportRow> RejectingMalformed(IEnumerable<ImportRow> rows)
    {
        using var enumerator = rows.GetEnumerator();

        while (true)
        {
            try
            {
                if (!enumerator.MoveNext())
                    yield break;
            }
            catch (Exception exception) when (IsMalformed(exception))
            {
                throw Malformed(exception);
            }

            yield return enumerator.Current;
        }
    }

    /// <summary>
    /// Whether reading failed on the file's content: a damaged archive, XML that does not parse or
    /// exceeds <see cref="MaxCharactersInPart"/>, or a package the SDK rejects.
    /// </summary>
    private static bool IsMalformed(Exception exception) =>
        exception is XmlException or InvalidDataException or OpenXmlPackageException;

    private static FileFormatException Malformed(Exception exception) =>
        new($"The Excel file could not be read: {exception.Message}", exception);

    /// <summary>
    /// What a cell needs from its workbook to be read: the shared strings its text may point to,
    /// which of the cell styles show a date or a time, and the date system its serial numbers count in.
    /// </summary>
    /// <param name="WorksheetPartId">The relationship ID of the first worksheet, the one the rows are read from.</param>
    /// <param name="SharedStrings">The workbook's shared strings, indexed by their shared string ID.</param>
    /// <param name="StyleKinds">For each cell style index, what the style shows its number as.</param>
    /// <param name="Date1904">Whether the workbook counts its dates from 1904 instead of 1900.</param>
    private sealed record WorkbookValues(
        string WorksheetPartId, string[] SharedStrings, NumberKind[] StyleKinds, bool Date1904);

    /// <summary>
    /// Reads the workbook's shared strings into an array indexed by shared string ID.
    /// </summary>
    /// <param name="part">The shared string table. Can be null for a workbook without one.</param>
    /// <remarks>
    /// Streamed element by element rather than loaded as a document, which would hold every string
    /// as a tree of objects. An item's text is all of its text elements, rich text runs and phonetic
    /// hints included, as the item's inner text would be. The array also turns resolving a cell into
    /// an index, where the table's DOM is a linked list walked from the front.
    /// </remarks>
    private static string[] ReadSharedStrings(SharedStringTablePart? part)
    {
        if (part is null)
            return [];

        var strings = new List<string>();
        var text = new StringBuilder();
        var inItem = false;
        using var reader = OpenXmlReader.Create(part);

        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem))
            {
                if (reader.IsStartElement)
                {
                    inItem = true;
                    text.Clear();
                }
                else
                {
                    inItem = false;
                    strings.Add(text.ToString());
                }
            }
            else if (inItem && reader.IsStartElement && reader.ElementType == typeof(Text))
            {
                text.Append(reader.GetText());
            }
        }

        return [.. strings];
    }

    /// <summary>
    /// Determines for each cell style of the workbook whether it shows its number as a date or a time.
    /// </summary>
    /// <param name="stylesheet">The workbook's stylesheet. Can be null for a workbook without styles.</param>
    /// <returns>An array indexed by cell style index, holding what the style's number format shows.</returns>
    private static NumberKind[] GetStyleKinds(Stylesheet? stylesheet)
    {
        var cellFormats = stylesheet?.CellFormats?.Elements<CellFormat>().ToList();
        if (cellFormats == null || cellFormats.Count == 0)
            return [];

        var customFormats = stylesheet!.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.NumberFormatId?.Value != null)
            .GroupBy(f => f.NumberFormatId!.Value)
            .ToDictionary(g => g.Key, g => g.First().FormatCode?.Value ?? string.Empty)
            ?? [];

        return cellFormats
            .Select(f => f.NumberFormatId?.Value is uint id ? GetNumberKind(id, customFormats) : NumberKind.Number)
            .ToArray();
    }

    /// <summary>
    /// Determines what a number format shows its number as.
    /// </summary>
    /// <param name="numberFormatId">The ID of the number format.</param>
    /// <param name="customFormats">The workbook's own number formats, keyed by their ID.</param>
    /// <returns>Date or Time for one of Excel's built-in date or time formats or a custom format showing one, otherwise Number.</returns>
    private static NumberKind GetNumberKind(uint numberFormatId, Dictionary<uint, string> customFormats)
    {
        if (customFormats.TryGetValue(numberFormatId, out var formatCode))
            return GetNumberKind(formatCode);

        if (BuiltInDateFormatIds.Contains(numberFormatId))
            return NumberKind.Date;

        return BuiltInTimeFormatIds.Contains(numberFormatId) ? NumberKind.Time : NumberKind.Number;
    }

    /// <summary>
    /// Determines what a custom number format code shows its number as.
    /// </summary>
    /// <param name="formatCode">The format code, such as dd/mm/yyyy, hh:mm or #,##0.00.</param>
    /// <returns>Date if the code shows a day or a year, Time if it shows an hour but no date, otherwise Number.</returns>
    /// <remarks>
    /// Literal text, escaped and padding characters and bracketed sections (colours, locales,
    /// elapsed time) are removed first, as a d, y or h in them is shown as is. A month alone does
    /// not count, since m also stands for minutes in a time format.
    /// </remarks>
    private static NumberKind GetNumberKind(string formatCode)
    {
        var code = FormatCodeLiterals().Replace(formatCode, string.Empty);
        if (code.IndexOfAny(['d', 'D', 'y', 'Y']) >= 0)
            return NumberKind.Date;

        return code.IndexOfAny(['h', 'H']) >= 0 ? NumberKind.Time : NumberKind.Number;
    }

    [GeneratedRegex(@"""[^""]*""|\\.|[_*].|\[[^\]]*\]")]
    private static partial Regex FormatCodeLiterals();

    /// <summary>
    /// Validates that the provided file is a valid Excel file (.xlsx) and is not empty.
    /// </summary>
    /// <param name="file">The uploaded file to validate. Must be a non-null .xlsx file with content. Throws exceptions if the file is missing, not an Excel file, or empty.</param>
    /// <exception cref="ArgumentNullException">Thrown if the file is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the file is not a .xlsx or is empty.</exception>
    /// <remarks>
    /// This method is called before any Excel processing to ensure the file is suitable for reading. It checks the file extension and size, and provides clear error messages for invalid input.
    /// </remarks>
    private void ValidateExcelFile(IFormFile file)
    {
        if (file == null)
            throw new ArgumentNullException(nameof(file));

        var ext = Path.GetExtension(file.FileName);
        if (!ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only .xlsx files are supported", nameof(file));

        if (file.Length == 0)
            throw new ArgumentException("Uploaded file is empty", nameof(file));
    }

    /// <summary>
    /// Reads the <see cref="ImportRow"/> objects of the first worksheet, one row at a time.
    /// </summary>
    /// <param name="file">The Excel file, opened anew for every enumeration.</param>
    /// <param name="workbook">What the cells need from their workbook to be read.</param>
    /// <returns>The data rows, each keyed by the column headers.</returns>
    /// <remarks>
    /// The first row holds the headers and determines the keys; every further row becomes an ImportRow. Handles missing or empty cells gracefully; a row whose cells are all empty is skipped.
    /// The worksheet is read element by element: neither the document nor a row is loaded as a tree
    /// of objects, only the text of each cell is taken.
    /// </remarks>
    private IEnumerable<ImportRow> ExtractRows(IFormFile file, WorkbookValues workbook)
    {
        using var stream = file.OpenReadStream();
        using var document = Open(stream);
        var worksheetPart = (WorksheetPart)document.WorkbookPart!.GetPartById(workbook.WorksheetPartId);
        using var reader = OpenXmlReader.Create(worksheetPart);

        string[]? headers = null;
        var row = new List<RawCell>();
        var cells = new Dictionary<int, RawCell>();

        while (reader.Read())
        {
            if (!reader.IsStartElement || reader.ElementType != typeof(Row))
                continue;

            ReadRow(reader, row);
            MapCellsByColumnIndex(row, cells);

            if (headers is null)
            {
                // By column like the data rows, so a blank header cell Excel leaves out does not
                // move the headers after it one column to the left.
                headers = new string[cells.Count == 0 ? 0 : cells.Keys.Max() + 1];
                for (var i = 0; i < headers.Length; i++)
                    headers[i] = cells.TryGetValue(i, out var header) ? GetCellValue(header, workbook) : string.Empty;
                continue;
            }

            // Keyed without regard to case, as the import checks the mapping's identifying columns
            // against the headers: a column named GebaeudeNummer in the file and Gebaeudenummer in
            // the mapping passes that check, so it has to find the values too.
            var data = new Dictionary<string, object?>(headers.Length, StringComparer.OrdinalIgnoreCase);
            var empty = true;
            for (int i = 0; i < headers.Length; i++)
            {
                var value = cells.TryGetValue(i, out var cell) ? GetCellValue(cell, workbook) : null;
                data[headers[i]] = value;
                empty &= string.IsNullOrWhiteSpace(value);
            }

            // Skip rows that are entirely empty.
            if (empty)
                continue;

            yield return new ImportRow { Data = data! };
        }
    }

    /// <summary>
    /// A cell as the worksheet holds it: its type, style and text, not yet resolved.
    /// </summary>
    /// <param name="Reference">The <c>r</c> attribute, such as <c>B7</c>.</param>
    /// <param name="Type">The <c>t</c> attribute: <c>s</c>, <c>inlineStr</c>, <c>d</c>, <c>n</c> and so on; none for a number.</param>
    /// <param name="Style">The <c>s</c> attribute, the index of the cell style.</param>
    /// <param name="Value">The text of the value element, or of the inline string.</param>
    private readonly record struct RawCell(string? Reference, string? Type, uint? Style, string? Value);

    /// <summary>
    /// Reads the cells of the row the reader is at, in their order, and leaves the reader at the
    /// row's end.
    /// </summary>
    private static void ReadRow(OpenXmlReader reader, List<RawCell> cells)
    {
        cells.Clear();

        while (reader.Read())
        {
            if (reader.ElementType == typeof(Row) && reader.IsEndElement)
                return;
            if (!reader.IsStartElement || reader.ElementType != typeof(Cell))
                continue;

            string? reference = null, type = null;
            uint? style = null;
            foreach (var attribute in reader.Attributes)
            {
                switch (attribute.LocalName)
                {
                    case "r":
                        reference = attribute.Value;
                        break;
                    case "t":
                        type = attribute.Value;
                        break;
                    case "s" when uint.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index):
                        style = index;
                        break;
                }
            }

            // Only the value is read, not the whole inner text: a formula cell holds the formula next
            // to its last calculated value. An inline string is the one value kept outside the value
            // element, as text elements under the cell's inline string.
            string? value = null;
            StringBuilder? inline = null;
            while (reader.Read())
            {
                if (reader.ElementType == typeof(Cell) && reader.IsEndElement)
                    break;
                if (!reader.IsStartElement)
                    continue;

                if (reader.ElementType == typeof(CellValue))
                    value = reader.GetText();
                else if (reader.ElementType == typeof(Text))
                    (inline ??= new StringBuilder()).Append(reader.GetText());
            }

            cells.Add(new RawCell(reference, type, style, type == InlineStringType ? inline?.ToString() : value));
        }
    }

    private const string SharedStringType = "s";
    private const string InlineStringType = "inlineStr";
    private const string DateType = "d";
    private const string NumberType = "n";

    /// <summary>
    /// Gets the value of a cell, resolving a shared string reference and dates if necessary.
    /// </summary>
    /// <param name="cell">The cell to extract the value from.</param>
    /// <param name="workbook">What the cell needs from its workbook to be read.</param>
    /// <returns>The cell value as a string.</returns>
    /// <remarks>
    /// A shared string index is resolved against the workbook's shared string table. A number in a cell styled as a date is Excel's serial number for it and is written out as a date in <see cref="DateFormat"/>, as is a cell holding an ISO 8601 date. A number in a cell styled as a time only is written out in <see cref="TimeFormat"/>. A formula cell yields its last calculated value, not its formula. Otherwise it returns the cell's value directly.
    /// </remarks>
    private static string GetCellValue(RawCell cell, WorkbookValues workbook)
    {
        var value = cell.Value ?? string.Empty;

        if (cell.Type == SharedStringType
            && int.TryParse(value, out int index)
            && index >= 0 && index < workbook.SharedStrings.Length)
        {
            return workbook.SharedStrings[index];
        }

        if (cell.Type == DateType
            && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var isoDate))
        {
            return isoDate.ToString(DateFormat, CultureInfo.InvariantCulture);
        }

        if (cell.Type is null or NumberType
            && cell.Style is uint styleIndex
            && styleIndex < workbook.StyleKinds.Length && workbook.StyleKinds[styleIndex] is var kind
            && kind != NumberKind.Number
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
        {
            // Only the date depends on the date system; a time is the fraction of a day in both.
            if (workbook.Date1904 && kind == NumberKind.Date)
                serial += Date1904Offset;

            if (serial is >= MinOADate and <= MaxOADate)
                return DateTime.FromOADate(serial)
                    .ToString(kind == NumberKind.Date ? DateFormat : TimeFormat, CultureInfo.InvariantCulture);
        }

        return value;
    }

    /// <summary>
    /// Places the cells of a row by zero-based column index.
    /// </summary>
    /// <remarks>
    /// A cell without a reference is in the column after the cell before it, as the format defines;
    /// writers other than Excel often leave the references out.
    /// </remarks>
    /// <exception cref="FileFormatException">A cell lies beyond the last column a worksheet can have.</exception>
    private static void MapCellsByColumnIndex(List<RawCell> row, Dictionary<int, RawCell> cells)
    {
        cells.Clear();
        var columnIndex = -1;
        foreach (var cell in row)
        {
            columnIndex = string.IsNullOrEmpty(cell.Reference) ? columnIndex + 1 : GetColumnIndexFromReference(cell.Reference);

            if (columnIndex >= MaxColumns)
                throw new FileFormatException("The worksheet has a cell beyond column XFD, the last one a worksheet can have.");

            // A reference without a column cannot be placed.
            if (columnIndex >= 0)
                cells[columnIndex] = cell;
        }
    }

    /// <summary>
    /// The zero-based column index of a cell reference such as <c>AB12</c>: -1 without a column, and
    /// <see cref="MaxColumns"/> for any column beyond the last.
    /// </summary>
    private static int GetColumnIndexFromReference(string cellReference)
    {
        int columnIndex = 0;
        foreach (char c in cellReference)
        {
            if (!char.IsAsciiLetter(c))
                break;

            columnIndex = columnIndex * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
            if (columnIndex > MaxColumns)
                return MaxColumns;
        }
        return columnIndex - 1;
    }
}