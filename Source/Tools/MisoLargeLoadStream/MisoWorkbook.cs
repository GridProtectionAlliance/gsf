//******************************************************************************************************
//  MisoWorkbook.cs - Gbtc
//
//  Copyright © 2026, Grid Protection Alliance.  All Rights Reserved.
//
//  Licensed to the Grid Protection Alliance (GPA) under one or more contributor license agreements. See
//  the NOTICE file distributed with this work for additional information regarding copyright ownership.
//  The GPA licenses this file to you under the MIT License (MIT), the "License"; you may
//  not use this file except in compliance with the License. You may obtain a copy of the License at:
//
//      http://opensource.org/licenses/MIT
//
//  Unless agreed to in writing, the subject software distributed under the License is distributed on an
//  "AS-IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. Refer to the
//  License for the specific language governing permissions and limitations.
//
//  Code Modification History:
//  ----------------------------------------------------------------------------------------------------
//  12/08/2026 - J. Ritchie Carroll
//       Generated original version of source code.
//
//******************************************************************************************************

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Reads and writes the MISO configuration Excel workbook.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tool owns the workbook layout: the data sheet is regenerated whenever rows change, carrying forward
    /// user entered values and notes. Row 1 holds column group bands, row 2 instructions, row 3 column names,
    /// which are used to map columns on read, and data starts on row 4.
    /// </para>
    /// <para>
    /// User columns are unlocked; tool maintained and computed columns are locked by sheet protection without a
    /// password, so they cannot be edited by accident. Full station and signal names are Excel formulas over the
    /// name parts for live feedback while editing - the tool ignores them on read and rebuilds names from parts.
    /// Data validation and conditional formatting give immediate feedback in Excel, but pasted values bypass Excel
    /// validation, so the tool's own validation remains authoritative.
    /// </para>
    /// </remarks>
    public static class MisoWorkbook
    {
        /// <summary>Name of the worksheet holding MISO configuration rows.</summary>
        public const string DataSheetName = "MISO Signals";

        private const string InstructionsSheetName = "Instructions";
        private const uint BandRow = 1;
        private const uint InstructionsRow = 2;
        private const uint HeaderRow = 3;
        private const uint FirstDataRow = 4;

        private enum ColumnKind { Tool, User, Computed }

        // Cell format indexes, matching order of cell formats created by CreateStylesheet
        private static class Style
        {
            public const uint Default = 0;
            public const uint Band = 1;
            public const uint HeaderUser = 2;
            public const uint HeaderTool = 3;
            public const uint HeaderComputed = 4;
            public const uint InstructionsUser = 5;
            public const uint InstructionsTool = 6;
            public const uint InstructionsComputed = 7;
            public const uint DataTool = 8;
            public const uint DataToolMono = 9;
            public const uint DataComputedMono = 10;
            public const uint DataUserCenter = 11;
            public const uint DataUserMono = 12;
            public const uint DataUserNumber2 = 13;
            public const uint DataUserNumber3 = 14;
            public const uint DataUserText = 15;
            public const uint Title = 16;
            public const uint Text = 17;
            public const uint Heading = 18;
        }

        private sealed class ColumnDefinition
        {
            public string Name;
            public ColumnKind Kind;
            public double Width;
            public string Instructions;
            public uint DataStyle;
            public bool Numeric;
            public Func<MisoConfigRow, string> Get;
            public Action<MisoConfigRow, string> Set;
            public Func<uint, string> Formula;  // Formula for computed column, given row number
            public string Letter;
        }

        private static readonly ColumnDefinition[] s_columns = DefineColumns();

        private static ColumnDefinition[] DefineColumns()
        {
            ColumnDefinition[] columns =
            [
                new() { Name = nameof(MisoConfigRow.SourceDevice), Kind = ColumnKind.Tool, Width = 22, DataStyle = Style.DataTool,
                    Instructions = "openHistorian source device\n(tool maintained)",
                    Get = row => row.SourceDevice, Set = (row, value) => row.SourceDevice = value },

                new() { Name = nameof(MisoConfigRow.SourcePhasor), Kind = ColumnKind.Tool, Width = 24, DataStyle = Style.DataTool,
                    Instructions = $"Source phasor label, or\n{MisoNaming.FrequencyKey} / {MisoNaming.RocofKey} for\nfrequency / ROCOF\n(tool maintained)",
                    Get = row => row.SourcePhasor, Set = (row, value) => row.SourcePhasor = value },

                new() { Name = nameof(MisoConfigRow.Include), Kind = ColumnKind.User, Width = 9, DataStyle = Style.DataUserCenter,
                    Instructions = $"Y or N\n\n{MisoNaming.FrequencyKey} / {MisoNaming.RocofKey}\nare always Y",
                    Get = row => row.Include ? "Y" : "N", Set = (row, value) => { row.Include = LegacyCsvFile.ParseInclude(value); row.IncludeDefined = value.Trim().Length > 0; } },

                new() { Name = nameof(MisoConfigRow.MisoIDCode), Kind = ColumnKind.User, Width = 12, DataStyle = Style.DataUserCenter, Numeric = true,
                    Instructions = "MISO assigned PMU\nID code\nnumber 1-65535\nsame on all rows\nof a device",
                    Get = row => row.MisoIDCode, Set = (row, value) => row.MisoIDCode = value },

                new() { Name = nameof(MisoConfigRow.StnControlArea), Kind = ColumnKind.Tool, Width = 11, DataStyle = Style.DataToolMono,
                    Instructions = "Characters 1-4\nMISO control area\n(tool maintained from\nMisoControlArea\nconfig setting)",
                    Get = row => row.StnControlArea, Set = (row, value) => row.StnControlArea = value },

                new() { Name = nameof(MisoConfigRow.StnEmsStation), Kind = ColumnKind.User, Width = 15, DataStyle = Style.DataUserMono,
                    Instructions = "Characters 5-14\nMISO EMS station name\nEXACTLY 10 characters\nA-Z 0-9 _, no spaces\npad with _",
                    Get = row => row.StnEmsStation, Set = (row, value) => row.StnEmsStation = value },

                new() { Name = nameof(MisoConfigRow.StnDeviceID), Kind = ColumnKind.User, Width = 11, DataStyle = Style.DataUserNumber2, Numeric = true,
                    Instructions = "Characters 15-16\nPMU device ID\nwithin station\nnumber 1-99\n(shown as 01-99)",
                    Get = row => row.StnDeviceID, Set = (row, value) => row.StnDeviceID = value },

                new() { Name = "MisoStationName", Kind = ColumnKind.Computed, Width = 21, DataStyle = Style.DataComputedMono,
                    Instructions = "16 characters\n= StnControlArea\n+ StnEmsStation\n+ StnDeviceID\n(computed)",
                    Get = MisoNaming.FormatStationName, Formula = row => $"IF(F{row}=\"\",\"\",E{row}&F{row}&IF(G{row}=\"\",\"\",TEXT(G{row},\"00\")))" },

                new() { Name = nameof(MisoConfigRow.SigLocation), Kind = ColumnKind.User, Width = 10, DataStyle = Style.DataUserMono,
                    Instructions = $"Character 1\nlocation: {string.Join(" ", MisoNaming.PhasorLocations.ToCharArray())}\n(B = bus side incl. loads)\n{MisoNaming.AnalogLocation} for {MisoNaming.FrequencyKey} / {MisoNaming.RocofKey}",
                    Get = row => row.SigLocation, Set = (row, value) => row.SigLocation = value },

                new() { Name = nameof(MisoConfigRow.SigNominalKV), Kind = ColumnKind.User, Width = 12, DataStyle = Style.DataUserNumber3, Numeric = true,
                    Instructions = "Characters 2-4\nnominal kV, rounded\nto whole number\nnumber 1-999\n(shown as 001-999)",
                    Get = row => row.SigNominalKV, Set = (row, value) => row.SigNominalKV = value },

                new() { Name = nameof(MisoConfigRow.SigEmsDevice), Kind = ColumnKind.User, Width = 15, DataStyle = Style.DataUserMono,
                    Instructions = $"Characters 5-13\nMISO EMS device name\nEXACTLY 9 characters\nA-Z 0-9 _, no spaces\npad with _\n({MisoNaming.FrequencyDeviceName} for freq/ROCOF)",
                    Get = row => row.SigEmsDevice, Set = (row, value) => row.SigEmsDevice = value },

                new() { Name = nameof(MisoConfigRow.SigSequence), Kind = ColumnKind.User, Width = 11, DataStyle = Style.DataUserMono, Numeric = true,
                    Instructions = "Character 14\ndevice sequence\nnumber 1-9",
                    Get = row => row.SigSequence, Set = (row, value) => row.SigSequence = value },

                new() { Name = nameof(MisoConfigRow.SigType), Kind = ColumnKind.Tool, Width = 9, DataStyle = Style.DataToolMono,
                    Instructions = "Characters 15-16\nmeasurement type\n(tool maintained\nfrom source)",
                    Get = row => row.SigType, Set = (row, value) => row.SigType = value.Trim().ToUpperInvariant() },

                new() { Name = "MisoSignalName", Kind = ColumnKind.Computed, Width = 21, DataStyle = Style.DataComputedMono,
                    Instructions = "16 characters\n= SigLocation\n+ SigNominalKV + SigEmsDevice\n+ SigSequence + SigType\n(computed)",
                    Get = MisoNaming.FormatSignalName, Formula = row => $"IF(I{row}=\"\",\"\",I{row}&IF(J{row}=\"\",\"\",TEXT(J{row},\"000\"))&K{row}&L{row}&M{row})" },

                new() { Name = nameof(MisoConfigRow.Status), Kind = ColumnKind.Tool, Width = 18, DataStyle = Style.DataTool,
                    Instructions = "Row status\n(tool maintained)",
                    Get = row => row.Status, Set = (row, value) => row.Status = value },

                new() { Name = nameof(MisoConfigRow.Notes), Kind = ColumnKind.User, Width = 40, DataStyle = Style.DataUserText,
                    Instructions = "Your notes\n(kept by the tool)",
                    Get = row => row.Notes, Set = (row, value) => row.Notes = value }
            ];

            for (int i = 0; i < columns.Length; i++)
                columns[i].Letter = ((char)('A' + i)).ToString();

            return columns;
        }

        // Column group bands for row 1: first column, last column, caption
        private static readonly (string first, string last, string caption)[] s_bands =
        [
            ("A", "B", "Source (tool maintained)"),
            ("C", "D", "Selection"),
            ("E", "H", "PMU Station Name - BPM-033 8.9.1 (16 characters)"),
            ("I", "N", "PMU Signal Name - BPM-033 8.9.2 (16 characters)"),
            ("O", "P", "Status / Notes")
        ];

        private static string LastColumn => s_columns[s_columns.Length - 1].Letter;

        #region [ Read ]

        /// <summary>
        /// Reads MISO configuration rows from workbook.
        /// </summary>
        /// <param name="fileName">Workbook file name.</param>
        /// <returns>Rows read from workbook; empty list if file does not exist.</returns>
        /// <exception cref="InvalidDataException">Workbook format is invalid.</exception>
        public static List<MisoConfigRow> Read(string fileName)
        {
            List<MisoConfigRow> rows = [];

            if (!File.Exists(fileName))
                return rows;

            using MemoryStream stream = new(ReadAllBytes(fileName));
            using SpreadsheetDocument document = OpenDocument(stream, fileName);

            WorkbookPart workbookPart = document.WorkbookPart ?? throw new InvalidDataException($"MISO configuration workbook \"{fileName}\" has no workbook part.");
            Sheet[] sheets = [.. workbookPart.Workbook.Sheets?.Elements<Sheet>() ?? []];
            Sheet sheet = sheets.FirstOrDefault(item => string.Equals(item.Name?.Value, DataSheetName, StringComparison.OrdinalIgnoreCase)) ?? sheets.FirstOrDefault() ??
                throw new InvalidDataException($"MISO configuration workbook \"{fileName}\" has no worksheets.");

            WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id!);
            string[] sharedStrings = [.. workbookPart.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(item => item.InnerText) ?? []];
            SheetData sheetData = worksheetPart.Worksheet.GetFirstChild<SheetData>();

            // Load cell values by row number and column index
            SortedDictionary<uint, Dictionary<int, string>> values = [];
            uint nextRowIndex = 1;

            foreach (Row row in sheetData?.Elements<Row>() ?? [])
            {
                uint rowIndex = row.RowIndex?.Value ?? nextRowIndex;
                nextRowIndex = rowIndex + 1;

                Dictionary<int, string> cells = [];
                int nextColumnIndex = 0;

                foreach (Cell cell in row.Elements<Cell>())
                {
                    int columnIndex = cell.CellReference?.Value is { } reference ? GetColumnIndex(reference) : nextColumnIndex;
                    nextColumnIndex = columnIndex + 1;
                    cells[columnIndex] = GetCellValue(cell, sharedStrings);
                }

                values[rowIndex] = cells;
            }

            // Column names row is mapped by name, so a moved column is still read correctly
            KeyValuePair<uint, Dictionary<int, string>> header = values.Take(10).FirstOrDefault(item => item.Value.Values.Any(value => value.Trim() == nameof(MisoConfigRow.SourceDevice)));

            if (header.Value is null)
                throw new InvalidDataException($"MISO configuration workbook \"{fileName}\" sheet \"{sheet.Name}\" has no column header row - expected a \"{nameof(MisoConfigRow.SourceDevice)}\" column within the first 10 rows.");

            Dictionary<string, int> columnIndexes = new(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<int, string> cell in header.Value)
            {
                string name = cell.Value.Trim();

                if (name.Length > 0 && !columnIndexes.ContainsKey(name))
                    columnIndexes[name] = cell.Key;
            }

            string[] missingColumns = [.. s_columns.Where(column => column.Set is not null && !columnIndexes.ContainsKey(column.Name)).Select(column => column.Name)];

            if (missingColumns.Length > 0)
                throw new InvalidDataException($"MISO configuration workbook \"{fileName}\" sheet \"{sheet.Name}\" is missing required column(s): {string.Join(", ", missingColumns)}");

            foreach (KeyValuePair<uint, Dictionary<int, string>> item in values.Where(item => item.Key > header.Key))
            {
                MisoConfigRow row = new() { LineNumber = (int)item.Key };

                foreach (ColumnDefinition column in s_columns.Where(column => column.Set is not null))
                    column.Set(row, item.Value.TryGetValue(columnIndexes[column.Name], out string value) ? value.Trim() : string.Empty);

                // Skip rows without a key, e.g., blank rows
                if (string.IsNullOrEmpty(row.SourceDevice) && string.IsNullOrEmpty(row.SourcePhasor))
                    continue;

                rows.Add(row);
            }

            return rows;
        }

        private static SpreadsheetDocument OpenDocument(Stream stream, string fileName)
        {
            try
            {
                return SpreadsheetDocument.Open(stream, false);
            }
            catch (Exception ex) when (ex is OpenXmlPackageException or FileFormatException or InvalidDataException)
            {
                throw new InvalidDataException($"Failed to open MISO configuration workbook \"{fileName}\" - it does not appear to be a valid Excel .xlsx workbook: {ex.Message}", ex);
            }
        }

        private static byte[] ReadAllBytes(string fileName)
        {
            try
            {
                // Allow reading while workbook is open in Excel
                using FileStream stream = new(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using MemoryStream buffer = new();

                stream.CopyTo(buffer);
                return buffer.ToArray();
            }
            catch (IOException ex)
            {
                throw new IOException($"Failed to read MISO configuration workbook \"{fileName}\": {ex.Message}", ex);
            }
        }

        private static string GetCellValue(Cell cell, string[] sharedStrings)
        {
            CellValues? dataType = cell.DataType?.Value;

            if (dataType == CellValues.InlineString)
                return cell.InlineString?.InnerText ?? string.Empty;

            string text = cell.CellValue?.Text ?? string.Empty;

            if (dataType == CellValues.SharedString)
                return int.TryParse(text, out int index) && index >= 0 && index < sharedStrings.Length ? sharedStrings[index] : string.Empty;

            if (dataType == CellValues.Boolean)
                return text == "1" ? "TRUE" : "FALSE";

            if (dataType is not null && dataType != CellValues.Number)
                return text;

            // Numbers are formatted without exponent or trailing zeros, e.g., 69 rather than 69.0
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                return number == Math.Floor(number) && Math.Abs(number) < 1E15 ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString("R", CultureInfo.InvariantCulture);

            return text;
        }

        private static int GetColumnIndex(string cellReference)
        {
            int index = 0;

            foreach (char c in cellReference)
            {
                if (c is < 'A' or > 'Z')
                    break;

                index = index * 26 + (c - 'A' + 1);
            }

            return index - 1;
        }

        #endregion

        #region [ Write ]

        /// <summary>
        /// Writes MISO configuration rows to workbook, regenerating its layout.
        /// </summary>
        /// <param name="fileName">Workbook file name.</param>
        /// <param name="rows">Rows to write.</param>
        /// <exception cref="IOException">File could not be written, e.g., it is open in Excel.</exception>
        public static void Write(string fileName, IReadOnlyList<MisoConfigRow> rows)
        {
            byte[] content;

            using (MemoryStream stream = new())
            {
                using (SpreadsheetDocument document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
                    BuildWorkbook(document, rows);

                content = stream.ToArray();
            }

            // Write to a temporary file first so a failure does not truncate user's existing workbook
            string tempFileName = $"{fileName}.tmp";

            try
            {
                File.WriteAllBytes(tempFileName, content);

                if (File.Exists(fileName))
                    File.Replace(tempFileName, fileName, null);
                else
                    File.Move(tempFileName, fileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    if (File.Exists(tempFileName))
                        File.Delete(tempFileName);
                }
                catch
                {
                    // Cleanup failure is not critical
                }

                throw new IOException($"Failed to write MISO configuration workbook \"{fileName}\" - if it is open in Excel, close it and run again: {ex.Message}", ex);
            }
        }

        private static void BuildWorkbook(SpreadsheetDocument document, IReadOnlyList<MisoConfigRow> rows)
        {
            WorkbookPart workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            WorkbookStylesPart stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = CreateStylesheet();

            WorksheetPart dataPart = workbookPart.AddNewPart<WorksheetPart>();
            dataPart.Worksheet = CreateDataWorksheet(rows, out string filterRange);

            WorksheetPart instructionsPart = workbookPart.AddNewPart<WorksheetPart>();
            instructionsPart.Worksheet = CreateInstructionsWorksheet();

            workbookPart.Workbook.Append(
                new Sheets(
                    new Sheet { Name = DataSheetName, SheetId = 1, Id = workbookPart.GetIdOfPart(dataPart) },
                    new Sheet { Name = InstructionsSheetName, SheetId = 2, Id = workbookPart.GetIdOfPart(instructionsPart) }),
                new DefinedNames(
                    new DefinedName($"'{DataSheetName}'!{filterRange}") { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }),
                // Formulas are recalculated when opened, so computed names are current even if cached values were not
                new CalculationProperties { CalculationId = 191029, FullCalculationOnLoad = true });

            workbookPart.Workbook.Save();
        }

        private static Worksheet CreateDataWorksheet(IReadOnlyList<MisoConfigRow> rows, out string filterRange)
        {
            uint lastRow = FirstDataRow + (uint)Math.Max(rows.Count, 1) - 1;
            SheetData sheetData = new();

            // Row 1: column group bands
            Row bandRow = new() { RowIndex = BandRow, Height = 20, CustomHeight = true };

            foreach (ColumnDefinition column in s_columns)
            {
                string caption = s_bands.FirstOrDefault(band => band.first == column.Letter).caption;
                bandRow.Append(caption is null ? StyledCell(column.Letter, BandRow, Style.Band) : TextCell(column.Letter, BandRow, caption, Style.Band));
            }

            sheetData.Append(bandRow);

            // Row 2: instructions
            Row instructionsRow = new() { RowIndex = InstructionsRow, Height = 82, CustomHeight = true };

            foreach (ColumnDefinition column in s_columns)
            {
                uint style = column.Kind switch
                {
                    ColumnKind.User => Style.InstructionsUser,
                    ColumnKind.Computed => Style.InstructionsComputed,
                    _ => Style.InstructionsTool
                };

                instructionsRow.Append(TextCell(column.Letter, InstructionsRow, column.Instructions, style));
            }

            sheetData.Append(instructionsRow);

            // Row 3: column names, used to map columns on read
            Row headerRow = new() { RowIndex = HeaderRow, Height = 18, CustomHeight = true };

            foreach (ColumnDefinition column in s_columns)
            {
                uint style = column.Kind switch
                {
                    ColumnKind.User => Style.HeaderUser,
                    ColumnKind.Computed => Style.HeaderComputed,
                    _ => Style.HeaderTool
                };

                headerRow.Append(TextCell(column.Letter, HeaderRow, column.Name, style));
            }

            sheetData.Append(headerRow);

            // Data rows
            for (int i = 0; i < rows.Count; i++)
            {
                MisoConfigRow row = rows[i];
                uint rowIndex = FirstDataRow + (uint)i;
                Row dataRow = new() { RowIndex = rowIndex };

                // Validation messages that follow refer to the workbook row
                row.LineNumber = (int)rowIndex;

                foreach (ColumnDefinition column in s_columns)
                {
                    string value = column.Get(row) ?? string.Empty;

                    if (column.Formula is not null)
                        dataRow.Append(FormulaCell(column.Letter, rowIndex, column.Formula(rowIndex), value, column.DataStyle));
                    else if (column.Numeric && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number))
                        dataRow.Append(NumberCell(column.Letter, rowIndex, number, column.DataStyle));
                    else
                        dataRow.Append(TextCell(column.Letter, rowIndex, value, column.DataStyle));
                }

                sheetData.Append(dataRow);
            }

            filterRange = $"$A${HeaderRow}:${LastColumn}${lastRow}";

            Worksheet worksheet = new(
                new SheetViews(
                    new SheetView(
                        // Freeze band, instruction and header rows, plus source key columns
                        new Pane { HorizontalSplit = 2, VerticalSplit = HeaderRow, TopLeftCell = $"C{FirstDataRow}", ActivePane = PaneValues.BottomRight, State = PaneStateValues.Frozen },
                        new Selection { Pane = PaneValues.BottomRight, ActiveCell = $"C{FirstDataRow}", SequenceOfReferences = new ListValue<StringValue> { InnerText = $"C{FirstDataRow}" } })
                    { WorkbookViewId = 0, ZoomScale = 100 }),
                new SheetFormatProperties { DefaultRowHeight = 15 },
                new Columns(s_columns.Select((column, index) => new DocumentFormat.OpenXml.Spreadsheet.Column { Min = (uint)index + 1, Max = (uint)index + 1, Width = column.Width, CustomWidth = true })),
                sheetData,
                // No password: protection prevents accidental edits of tool maintained and computed columns, but can be removed deliberately
                new SheetProtection { Sheet = true, Objects = true, Scenarios = true, FormatColumns = false, FormatRows = false, AutoFilter = false, Sort = false },
                new AutoFilter { Reference = $"A{HeaderRow}:{LastColumn}{lastRow}" },
                new MergeCells(s_bands.Where(band => band.first != band.last).Select(band => new MergeCell { Reference = $"{band.first}{BandRow}:{band.last}{BandRow}" })));

            if (rows.Count > 0)
            {
                foreach (ConditionalFormatting formatting in CreateConditionalFormatting(lastRow))
                    worksheet.Append(formatting);

                worksheet.Append(CreateDataValidations(lastRow));
            }

            worksheet.Append(new PageMargins { Left = 0.5, Right = 0.5, Top = 0.75, Bottom = 0.75, Header = 0.3, Footer = 0.3 });

            return worksheet;
        }

        // Highlights invalid name parts of included rows - formulas are relative to first data row
        private static IEnumerable<ConditionalFormatting> CreateConditionalFormatting(uint lastRow)
        {
            uint r = FirstDataRow;
            int priority = 1;

            string wholeNumber(string cell, int minimum, int maximum) => $"IF(ISNUMBER({cell}),OR({cell}<{minimum},{cell}>{maximum},{cell}<>INT({cell})),TRUE)";
            string fixedText(string cell, int length) => $"OR(LEN({cell})<>{length},ISNUMBER(SEARCH(\" \",{cell})))";

            (string column, string formula)[] rules =
            [
                ("D", $"AND($C{r}=\"Y\",{wholeNumber($"D{r}", 1, ushort.MaxValue)})"),
                ("F", $"AND($C{r}=\"Y\",{fixedText($"F{r}", MisoNaming.EmsStationLength)})"),
                ("G", $"AND($C{r}=\"Y\",{wholeNumber($"G{r}", 1, 99)})"),
                ("H", $"AND($C{r}=\"Y\",LEN(H{r})<>{MisoNaming.NameLength})"),
                ("I", $"AND($C{r}=\"Y\",OR(LEN(I{r})<>1,ISERROR(SEARCH(I{r},\"{MisoNaming.PhasorLocations}{MisoNaming.AnalogLocation}\"))))"),
                ("J", $"AND($C{r}=\"Y\",{wholeNumber($"J{r}", 1, 999)})"),
                ("K", $"AND($C{r}=\"Y\",{fixedText($"K{r}", MisoNaming.EmsDeviceLength)})"),
                ("L", $"AND($C{r}=\"Y\",{wholeNumber($"L{r}", 1, 9)})"),
                ("N", $"AND($C{r}=\"Y\",LEN(N{r})<>{MisoNaming.NameLength})")
            ];

            foreach ((string column, string formula) in rules)
            {
                yield return new ConditionalFormatting(
                    new ConditionalFormattingRule(new Formula(formula)) { Type = ConditionalFormatValues.Expression, FormatId = 0, Priority = priority++ })
                {
                    SequenceOfReferences = new ListValue<StringValue> { InnerText = $"{column}{r}:{column}{lastRow}" }
                };
            }
        }

        // Validates typed input in Excel - formulas are relative to first data row
        private static DataValidations CreateDataValidations(uint lastRow)
        {
            uint r = FirstDataRow;

            DataValidation list(string column, string items, string title, string prompt) => Validation(column, lastRow, DataValidationValues.List, null, $"\"{items}\"", null, title, prompt);
            DataValidation whole(string column, int minimum, int maximum, string title, string prompt) => Validation(column, lastRow, DataValidationValues.Whole, DataValidationOperatorValues.Between, minimum.ToString(), maximum.ToString(), title, prompt);
            DataValidation text(string column, int length, string title, string prompt) => Validation(column, lastRow, DataValidationValues.Custom, null, $"AND(LEN({column}{r})={length},ISERROR(SEARCH(\" \",{column}{r})))", null, title, prompt);

            DataValidation[] validations =
            [
                list("C", "Y,N", "Include", "Y to include this measurement in the MISO output stream, N to exclude it."),
                whole("D", 1, ushort.MaxValue, "MISO ID code", "MISO assigned PMU ID code, 1 to 65535. Use the same value on all rows of a device."),
                text("F", MisoNaming.EmsStationLength, "EMS station name", $"MISO EMS model station name: exactly {MisoNaming.EmsStationLength} characters, A-Z, 0-9 and _ only, no spaces. Pad unused characters with _."),
                whole("G", 1, 99, "Device ID", "PMU device ID within the station, 1 to 99 (shown as 01 to 99). Use the same value on all rows of a device."),
                list("I", string.Join(",", $"{MisoNaming.PhasorLocations}{MisoNaming.AnalogLocation}".ToCharArray()), "Location", "B bus side incl. loads, L line, T transformer, G generator, R reactor, C capacitor, S SVC; A for frequency and ROCOF rows."),
                whole("J", 1, 999, "Nominal kV", "Nominal voltage at the measurement location in kV, rounded to a whole number, 1 to 999 (shown as 001 to 999)."),
                text("K", MisoNaming.EmsDeviceLength, "EMS device name", $"MISO EMS model device name: exactly {MisoNaming.EmsDeviceLength} characters, A-Z, 0-9 and _ only, no spaces. Pad with _. Use {MisoNaming.FrequencyDeviceName} for frequency and ROCOF."),
                whole("L", 1, 9, "Device sequence", "Distinguishes multiple devices of the same type at a location: 1 = first device, 2 = second device, etc.")
            ];

            return new DataValidations(validations) { Count = (uint)validations.Length };
        }

        private static DataValidation Validation(string column, uint lastRow, DataValidationValues type, DataValidationOperatorValues? operation, string formula1, string formula2, string title, string prompt)
        {
            DataValidation validation = new()
            {
                Type = type,
                AllowBlank = true,
                ShowInputMessage = true,
                ShowErrorMessage = true,
                ErrorTitle = title,
                Error = prompt,
                PromptTitle = title,
                Prompt = prompt,
                SequenceOfReferences = new ListValue<StringValue> { InnerText = $"{column}{FirstDataRow}:{column}{lastRow}" }
            };

            if (operation is not null)
                validation.Operator = operation.Value;

            validation.Append(new Formula1(formula1));

            if (formula2 is not null)
                validation.Append(new Formula2(formula2));

            return validation;
        }

        private static Worksheet CreateInstructionsWorksheet()
        {
            (uint style, string text)[] lines =
            [
                (Style.Title, "MISO Large Load PMU Output Stream Configuration"),
                (Style.Text, ""),
                (Style.Heading, "How this workbook is used"),
                (Style.Text, "• Select the large load devices to send to MISO in the openHistorian web interface Device Groups page, then run MisoLargeLoadStream.exe."),
                (Style.Text, "• The tool adds a row for the frequency, ROCOF and each phasor of every selected device, pre-filled with proxy values. Replace proxies with MISO assigned values."),
                (Style.Text, "• Each run validates every included row against MISO BPM-033 and rebuilds the disabled draft output stream. Any error stops the run before the draft is changed - correct the reported rows and run again."),
                (Style.Text, "• Run the tool with -publish to make the draft the live output stream."),
                (Style.Text, "• The tool regenerates this workbook when rows change, keeping the values you entered in the user columns and your Notes. Close the workbook in Excel before running the tool."),
                (Style.Text, ""),
                (Style.Heading, "Column colors"),
                (Style.Text, "• Yellow headers: columns you edit (unlocked)."),
                (Style.Text, "• Gray headers: tool maintained columns (locked)."),
                (Style.Text, "• Blue headers: computed full 16-character names (locked formulas, for review)."),
                (Style.Text, "• Red cells: value does not meet MISO naming requirements for an included row."),
                (Style.Text, "• The sheet is protected without a password only to prevent accidental edits: Review > Unprotect Sheet removes it."),
                (Style.Text, ""),
                (Style.Heading, "PMU station name (BPM-033 8.9.1) - 16 characters"),
                (Style.Text, $"• Characters 1-4, StnControlArea: MISO EMS model control area, set by the MisoControlArea setting in MisoLargeLoadStream.exe.config (default {MisoNaming.DefaultControlArea})."),
                (Style.Text, $"• Characters 5-14, StnEmsStation: MISO EMS model station name, exactly {MisoNaming.EmsStationLength} characters (A-Z, 0-9, _), unused characters padded with _."),
                (Style.Text, "• Characters 15-16, StnDeviceID: uniquely identifies each PMU at the station, e.g., PMU 1 = 01, PMU 2 = 02."),
                (Style.Text, "• Example: MISO + LLSUB01___ + 01 = MISOLLSUB01___01"),
                (Style.Text, ""),
                (Style.Heading, "PMU signal name (BPM-033 8.9.2) - 16 characters"),
                (Style.Text, $"• Character 1, SigLocation: B bus side including loads, L line, T transformer, G generator, R reactor, C capacitor, S static VAR compensator; {MisoNaming.AnalogLocation} non-phasor analog (frequency, ROCOF)."),
                (Style.Text, "• Characters 2-4, SigNominalKV: nominal voltage at the measurement location, right justified, e.g., 069, 161, 345; round decimals, e.g., 13.8 kV = 014."),
                (Style.Text, $"• Characters 5-13, SigEmsDevice: MISO EMS model device name, exactly {MisoNaming.EmsDeviceLength} characters (A-Z, 0-9, _), unused characters padded with _; {MisoNaming.FrequencyDeviceName} for frequency and ROCOF."),
                (Style.Text, "• Character 14, SigSequence: distinguishes multiple devices of the same type at a location, 1 = first device, 2 = second device, etc."),
                (Style.Text, $"• Characters 15-16, SigType (from source): VA, VB, VC, V1 voltage phasors; IA, IB, IC, I1 current phasors; {MisoNaming.FrequencyType} frequency; {MisoNaming.RocofType} ROCOF."),
                (Style.Text, "• Example: B + 345 + LOAD_L1__ + 1 + VA = B345LOAD_L1__1VA"),
                (Style.Text, ""),
                (Style.Heading, "Notes"),
                (Style.Text, $"• IEEE C37.118 sends frequency and ROCOF in fixed fields that carry no channel name, so the {MisoNaming.FrequencyKey} and {MisoNaming.RocofKey} signal names are validated and listed here for the MISO signal list, but are not sent in the stream."),
                (Style.Text, "• Text parts are converted to upper case; spaces, invalid characters and wrong lengths are errors."),
                (Style.Text, "• Numeric parts are entered as numbers - the tool adds leading zeros, so Excel removing them does not matter.")
            ];

            SheetData sheetData = new();

            for (int i = 0; i < lines.Length; i++)
            {
                uint rowIndex = (uint)i + 1;
                sheetData.Append(new Row(TextCell("A", rowIndex, lines[i].text, lines[i].style)) { RowIndex = rowIndex });
            }

            return new Worksheet(
                new SheetViews(new SheetView { WorkbookViewId = 0, ShowGridLines = false }),
                new SheetFormatProperties { DefaultRowHeight = 15 },
                new Columns(new DocumentFormat.OpenXml.Spreadsheet.Column { Min = 1, Max = 1, Width = 160, CustomWidth = true }),
                sheetData,
                new PageMargins { Left = 0.5, Right = 0.5, Top = 0.75, Bottom = 0.75, Header = 0.3, Footer = 0.3 });
        }

        private static Cell StyledCell(string column, uint row, uint style) => new() { CellReference = $"{column}{row}", StyleIndex = style };

        private static Cell TextCell(string column, uint row, string text, uint style)
        {
            if (string.IsNullOrEmpty(text))
                return StyledCell(column, row, style);

            return new Cell(new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))
            {
                CellReference = $"{column}{row}",
                DataType = CellValues.InlineString,
                StyleIndex = style
            };
        }

        private static Cell NumberCell(string column, uint row, decimal number, uint style) => new(new CellValue(number.ToString(CultureInfo.InvariantCulture)))
        {
            CellReference = $"{column}{row}",
            DataType = CellValues.Number,
            StyleIndex = style
        };

        private static Cell FormulaCell(string column, uint row, string formula, string cachedValue, uint style) => new(new CellFormula(formula), new CellValue(cachedValue))
        {
            CellReference = $"{column}{row}",
            DataType = CellValues.String,
            StyleIndex = style
        };

        private static Stylesheet CreateStylesheet()
        {
            static Font font(double size = 11, bool bold = false, bool italic = false, string color = null, string name = "Calibri")
            {
                Font result = new();

                if (bold)
                    result.Append(new Bold());

                if (italic)
                    result.Append(new Italic());

                result.Append(new FontSize { Val = size });
                result.Append(color is null ? new Color { Theme = 1 } : new Color { Rgb = $"FF{color}" });
                result.Append(new FontName { Val = name });
                result.Append(new FontFamilyNumbering { Val = name == "Consolas" ? 3 : 2 });

                return result;
            }

            static Fill solid(string color) => new(new PatternFill(new ForegroundColor { Rgb = $"FF{color}" }, new BackgroundColor { Indexed = 64 }) { PatternType = PatternValues.Solid });

            static BorderPropertiesType edge<T>() where T : BorderPropertiesType, new() => new T { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFBFBFBF" } };

            // Fonts: 0 default, 1 bold, 2 instructions, 3 band, 4 monospace for name parts, 5 title
            Fonts fonts = new(font(), font(bold: true), font(9, italic: true, color: "404040"), font(bold: true, color: "FFFFFF"), font(name: "Consolas"), font(14, bold: true, color: "1F4E78")) { Count = 6 };

            // Fills: 0 none, 1 gray125 (both required), 2 band, 3 user, 4 tool, 5 computed
            Fills fills = new(
                new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                solid("1F4E78"), solid("FFF2CC"), solid("E7E6E6"), solid("DDEBF7")) { Count = 6 };

            // Borders: 0 none, 1 thin
            Borders borders = new(
                new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder()),
                new Border(edge<LeftBorder>(), edge<RightBorder>(), edge<TopBorder>(), edge<BottomBorder>(), new DiagonalBorder())) { Count = 2 };

            NumberingFormats numberingFormats = new(
                new NumberingFormat { NumberFormatId = 164, FormatCode = "00" },
                new NumberingFormat { NumberFormatId = 165, FormatCode = "000" }) { Count = 2 };

            static CellFormat format(uint fontId, uint fillId, uint borderId, bool locked = true, uint numberFormatId = 0, HorizontalAlignmentValues? horizontal = null, bool wrap = false, VerticalAlignmentValues? vertical = null)
            {
                CellFormat result = new()
                {
                    FontId = fontId, FillId = fillId, BorderId = borderId, NumberFormatId = numberFormatId, FormatId = 0,
                    ApplyFont = true, ApplyFill = fillId > 0, ApplyBorder = borderId > 0, ApplyNumberFormat = numberFormatId > 0
                };

                if (horizontal is not null || wrap || vertical is not null)
                {
                    Alignment alignment = new() { WrapText = wrap };

                    if (horizontal is not null)
                        alignment.Horizontal = horizontal.Value;

                    if (vertical is not null)
                        alignment.Vertical = vertical.Value;

                    result.Append(alignment);
                    result.ApplyAlignment = true;
                }

                if (!locked)
                {
                    result.Append(new Protection { Locked = false });
                    result.ApplyProtection = true;
                }

                return result;
            }

            CellFormat[] cellFormats =
            [
                format(0, 0, 0),                                                                                    // Default
                format(3, 2, 1, horizontal: HorizontalAlignmentValues.Center, vertical: VerticalAlignmentValues.Center), // Band
                format(1, 3, 1, horizontal: HorizontalAlignmentValues.Center),                                      // HeaderUser
                format(1, 4, 1, horizontal: HorizontalAlignmentValues.Center),                                      // HeaderTool
                format(1, 5, 1, horizontal: HorizontalAlignmentValues.Center),                                      // HeaderComputed
                format(2, 3, 1, wrap: true, vertical: VerticalAlignmentValues.Top),                                 // InstructionsUser
                format(2, 4, 1, wrap: true, vertical: VerticalAlignmentValues.Top),                                 // InstructionsTool
                format(2, 5, 1, wrap: true, vertical: VerticalAlignmentValues.Top),                                 // InstructionsComputed
                format(0, 4, 1),                                                                                    // DataTool
                format(4, 4, 1, horizontal: HorizontalAlignmentValues.Center),                                      // DataToolMono
                format(4, 5, 1),                                                                                    // DataComputedMono
                format(0, 0, 1, false, horizontal: HorizontalAlignmentValues.Center),                               // DataUserCenter
                format(4, 0, 1, false),                                                                             // DataUserMono
                format(4, 0, 1, false, 164, HorizontalAlignmentValues.Center),                                      // DataUserNumber2
                format(4, 0, 1, false, 165, HorizontalAlignmentValues.Center),                                      // DataUserNumber3
                format(0, 0, 1, false),                                                                             // DataUserText
                format(5, 0, 0),                                                                                    // Title
                format(0, 0, 0, wrap: true, vertical: VerticalAlignmentValues.Top),                                 // Text
                format(1, 0, 0)                                                                                     // Heading
            ];

            // Differential format 0: invalid value highlight for conditional formatting
            DifferentialFormats differentialFormats = new(
                new DifferentialFormat(
                    new Font(new Color { Rgb = "FF9C0006" }),
                    new Fill(new PatternFill(new BackgroundColor { Rgb = "FFFFC7CE" }) { PatternType = PatternValues.Solid })))
            { Count = 1 };

            return new Stylesheet(
                numberingFormats,
                fonts,
                fills,
                borders,
                new CellStyleFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1 },
                new CellFormats(cellFormats) { Count = (uint)cellFormats.Length },
                new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 },
                differentialFormats);
        }

        #endregion
    }
}
