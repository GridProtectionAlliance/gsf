//******************************************************************************************************
//  LegacyCsvFile.cs - Gbtc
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
    /// Reads MISO configuration from the CSV file used by earlier versions of the tool, so it can be imported
    /// into the MISO configuration workbook.
    /// </summary>
    /// <remarks>
    /// Earlier versions kept full 16-character station and signal names; these are split into their naming
    /// parts when they match the MISO format, otherwise parts are left blank for proxy assignment.
    /// </remarks>
    public static class LegacyCsvFile
    {
        private const string SourceDevice = "SourceDevice";
        private const string SourcePhasor = "SourcePhasor";
        private const string Type = "Type";
        private const string Include = "Include";
        private const string MisoIDCode = "MisoIDCode";
        private const string MisoStationName = "MisoStationName";
        private const string MisoSignalName = "MisoSignalName";
        private const string Status = "Status";

        private static readonly string[] s_requiredColumns = [SourceDevice, SourcePhasor, Type, Include, MisoIDCode, MisoStationName, MisoSignalName];

        /// <summary>
        /// Reads MISO configuration rows from legacy CSV file.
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
                if (string.IsNullOrWhiteSpace(lines[i]))
                    continue;

                List<string> fields = ParseLine(lines[i]);

                // First non-empty line is header row - columns are mapped by name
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
                    string[] missingColumns = [.. s_requiredColumns.Where(column => !indexes.ContainsKey(column))];

                    if (missingColumns.Length > 0)
                        throw new InvalidDataException($"Legacy MISO configuration file \"{fileName}\" header is missing required column(s): {string.Join(", ", missingColumns)}");

                    continue;
                }

                string getField(string column)
                {
                    return columnIndexes.TryGetValue(column, out int index) && index < fields.Count ? fields[index].Trim() : string.Empty;
                }

                string include = getField(Include);

                MisoConfigRow row = new()
                {
                    SourceDevice = getField(SourceDevice),
                    SourcePhasor = getField(SourcePhasor),
                    SigType = getField(Type).ToUpperInvariant(),
                    Include = ParseInclude(include),
                    IncludeDefined = include.Length > 0,
                    MisoIDCode = getField(MisoIDCode),
                    Status = getField(Status),
                    Notes = string.Empty,
                    LineNumber = i + 1
                };

                // Skip rows without a key, e.g., blank rows from spreadsheet editing
                if (row.SourceDevice.Length == 0 && row.SourcePhasor.Length == 0)
                    continue;

                if (MisoNaming.TrySplitStationName(getField(MisoStationName), out string controlArea, out string emsStation, out string deviceID))
                {
                    row.StnControlArea = controlArea;
                    row.StnEmsStation = emsStation;
                    row.StnDeviceID = deviceID;
                }

                if (MisoNaming.TrySplitSignalName(getField(MisoSignalName), out string location, out string nominalKV, out string emsDevice, out string sequence))
                {
                    row.SigLocation = location;
                    row.SigNominalKV = nominalKV;
                    row.SigEmsDevice = emsDevice;
                    row.SigSequence = sequence;
                }

                rows.Add(row);
            }

            return rows;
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
                throw new IOException($"Failed to read legacy MISO configuration file \"{fileName}\": {ex.Message}", ex);
            }
        }

        internal static bool ParseInclude(string value)
        {
            value = (value ?? string.Empty).Trim();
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
    }
}
