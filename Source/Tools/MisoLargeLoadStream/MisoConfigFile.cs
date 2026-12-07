//******************************************************************************************************
//  MisoConfigFile.cs - Gbtc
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
//  12/07/2026 - J. Ritchie Carroll
//       Generated original version of source code.
//
//******************************************************************************************************

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Reads and writes the MISO configuration CSV file.
    /// </summary>
    public static class MisoConfigFile
    {
        private static readonly string[] s_columns =
        {
            nameof(MisoConfigRow.SourceDevice),
            nameof(MisoConfigRow.SourcePhasor),
            nameof(MisoConfigRow.Type),
            nameof(MisoConfigRow.Include),
            nameof(MisoConfigRow.MisoIDCode),
            nameof(MisoConfigRow.MisoStationName),
            nameof(MisoConfigRow.MisoSignalName),
            nameof(MisoConfigRow.Status)
        };

        /// <summary>
        /// Reads MISO configuration rows from CSV file.
        /// </summary>
        /// <param name="fileName">CSV file name.</param>
        /// <returns>Rows read from file; empty list if file does not exist.</returns>
        /// <exception cref="InvalidDataException">File format is invalid.</exception>
        public static List<MisoConfigRow> Read(string fileName)
        {
            List<MisoConfigRow> rows = [];

            if (!File.Exists(fileName))
                return rows;

            string[] lines = ReadAllLines(fileName);
            Dictionary<string, int> columnIndexes = null;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;

                if (string.IsNullOrWhiteSpace(lines[i]))
                    continue;

                List<string> fields = ParseLine(lines[i]);

                // First non-empty line is header row - columns are mapped by name so user can reorder them
                if (columnIndexes is null)
                {
                    columnIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                    for (int j = 0; j < fields.Count; j++)
                    {
                        string column = fields[j].Trim();

                        if (column.Length > 0 && !columnIndexes.ContainsKey(column))
                            columnIndexes[column] = j;
                    }

                    Dictionary<string, int> indexes = columnIndexes;
                    string[] missingColumns = [.. s_columns.Where(column => column != nameof(MisoConfigRow.Status) && !indexes.ContainsKey(column))];

                    if (missingColumns.Length > 0)
                        throw new InvalidDataException($"MISO configuration file \"{fileName}\" header is missing required column(s): {string.Join(", ", missingColumns)}");

                    continue;
                }

                string getField(string column)
                {
                    return columnIndexes.TryGetValue(column, out int index) && index < fields.Count ? fields[index].Trim() : string.Empty;
                }

                string include = getField(nameof(MisoConfigRow.Include));

                MisoConfigRow row = new()
                {
                    SourceDevice = getField(nameof(MisoConfigRow.SourceDevice)),
                    SourcePhasor = getField(nameof(MisoConfigRow.SourcePhasor)),
                    Type = getField(nameof(MisoConfigRow.Type)).ToUpperInvariant(),
                    Include = ParseInclude(include),
                    IncludeDefined = include.Length > 0,
                    MisoIDCode = getField(nameof(MisoConfigRow.MisoIDCode)),
                    MisoStationName = getField(nameof(MisoConfigRow.MisoStationName)).ToUpperInvariant(),
                    MisoSignalName = getField(nameof(MisoConfigRow.MisoSignalName)).ToUpperInvariant(),
                    Status = getField(nameof(MisoConfigRow.Status)),
                    LineNumber = lineNumber
                };

                // Skip rows without a key, e.g., blank rows from spreadsheet editing
                if (row.SourceDevice.Length == 0 && row.SourcePhasor.Length == 0)
                    continue;

                rows.Add(row);
            }

            return rows;
        }

        /// <summary>
        /// Writes MISO configuration rows to CSV file.
        /// </summary>
        /// <param name="fileName">CSV file name.</param>
        /// <param name="rows">Rows to write.</param>
        /// <exception cref="IOException">File could not be written, e.g., it is open in another application.</exception>
        public static void Write(string fileName, IEnumerable<MisoConfigRow> rows)
        {
            StringBuilder content = new();

            content.AppendLine(string.Join(",", s_columns));

            foreach (MisoConfigRow row in rows)
            {
                content.AppendLine(string.Join(",", new[]
                {
                    Quote(row.SourceDevice),
                    Quote(row.SourcePhasor),
                    Quote(row.Type),
                    row.Include ? "Y" : "N",
                    Quote(row.MisoIDCode),
                    Quote(row.MisoStationName),
                    Quote(row.MisoSignalName),
                    Quote(row.Status)
                }));
            }

            // Write to a temporary file first so a failure does not truncate user's existing file
            string tempFileName = $"{fileName}.tmp";

            try
            {
                File.WriteAllText(tempFileName, content.ToString(), new UTF8Encoding(false));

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

                throw new IOException($"Failed to write MISO configuration file \"{fileName}\" - if file is open in another application, e.g., Excel, close it and run again: {ex.Message}", ex);
            }
        }

        private static string[] ReadAllLines(string fileName)
        {
            try
            {
                // Allow reading while file is open in another application, e.g., Excel
                using FileStream stream = new(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using StreamReader reader = new(stream, Encoding.UTF8, true);

                List<string> lines = [];

                while (reader.ReadLine() is { } line)
                    lines.Add(line);

                return [.. lines];
            }
            catch (IOException ex)
            {
                throw new IOException($"Failed to read MISO configuration file \"{fileName}\": {ex.Message}", ex);
            }
        }

        private static bool ParseInclude(string value)
        {
            return value.Length > 0 && (char.ToUpperInvariant(value[0]) == 'Y' || char.ToUpperInvariant(value[0]) == 'T' || value == "1");
        }

        // Parses a CSV line with RFC-4180 style quoting
        private static List<string> ParseLine(string line)
        {
            List<string> fields = [];
            StringBuilder field = new();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else switch (c)
                {
                    case '"':
                        inQuotes = true;
                        break;
                    case ',':
                        fields.Add(field.ToString());
                        field.Clear();
                        break;
                    default:
                        field.Append(c);
                        break;
                }
            }

            fields.Add(field.ToString());

            return fields;
        }

        private static string Quote(string value)
        {
            value ??= string.Empty;

            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 && value.Trim().Length == value.Length)
                return value;

            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
    }
}
