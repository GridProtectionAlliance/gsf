//******************************************************************************************************
//  MisoConfiguration.cs - Gbtc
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
using System.Linq;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Represents a set of included MISO output rows for a single source device.
    /// </summary>
    public sealed class MisoOutputDevice
    {
        /// <summary>Source device.</summary>
        public Device Device { get; set; }

        /// <summary>MISO PMU ID code.</summary>
        public ushort IDCode { get; set; }

        /// <summary>MISO PMU station name.</summary>
        public string StationName { get; set; }

        /// <summary>Included phasor rows, in MISO output order.</summary>
        public List<MisoConfigRow> Phasors { get; set; }
    }

    /// <summary>
    /// Merges MISO configuration file rows with the current device group selection and validates results.
    /// </summary>
    public sealed class MisoConfiguration
    {
        private static readonly StringComparer s_comparer = StringComparer.OrdinalIgnoreCase;

        private MisoConfiguration(List<MisoConfigRow> rows) => Rows = rows;

        /// <summary>All configuration rows, in file order.</summary>
        public List<MisoConfigRow> Rows { get; }

        /// <summary>Changes applied to configuration file rows during merge.</summary>
        public List<string> Changes { get; } = new();

        /// <summary>Validation errors - any error prevents output stream update.</summary>
        public List<string> Errors { get; } = new();

        /// <summary>Validation warnings.</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>Devices to include in output stream, available after successful validation.</summary>
        public List<MisoOutputDevice> OutputDevices { get; } = new();

        /// <summary>Gets flag that determines if file rows were changed by merge.</summary>
        public bool IsModified => Changes.Count > 0;

        /// <summary>
        /// Merges existing configuration rows with current device group selection, adding new rows with proxy values
        /// for newly selected devices and phasors, and updating tool maintained fields of existing rows.
        /// </summary>
        /// <param name="existingRows">Rows read from existing configuration file.</param>
        /// <param name="groupDevices">Devices currently selected in MISO device group.</param>
        /// <param name="phasors">Phasors for selected devices, keyed by device ID.</param>
        public static MisoConfiguration Merge(List<MisoConfigRow> existingRows, IReadOnlyCollection<Device> groupDevices, ILookup<int, Phasor> phasors)
        {
            MisoConfiguration configuration = new(new List<MisoConfigRow>());
            List<MisoConfigRow> rows = configuration.Rows;
            List<string> changes = configuration.Changes;

            Dictionary<string, Device> devices = groupDevices.ToDictionary(device => device.Acronym.Trim(), s_comparer);
            HashSet<string> rowKeys = new(s_comparer);

            // Update tool maintained fields of existing rows
            foreach (MisoConfigRow row in existingRows)
            {
                string key = $"{row.SourceDevice}\0{row.SourcePhasor}";

                if (!rowKeys.Add(key))
                {
                    changes.Add($"Removed duplicate row for {row.Description}");
                    continue;
                }

                string originalStatus = row.Status;
                string originalType = row.Type;

                if (devices.TryGetValue(row.SourceDevice, out Device device))
                {
                    Phasor phasor = phasors[device.ID].FirstOrDefault(record => s_comparer.Equals(record.Label.Trim(), row.SourcePhasor));

                    if (phasor is null)
                    {
                        row.Status = RowStatus.SourceMissing;
                    }
                    else
                    {
                        row.Status = RowStatus.Active;
                        row.Device = device;
                        row.Phasor = phasor;
                        row.SourceDevice = device.Acronym.Trim();
                        row.SourcePhasor = phasor.Label.Trim();
                        row.Type = MisoNaming.GetTypeCode(phasor);
                    }
                }
                else
                {
                    row.Status = RowStatus.RemovedFromGroup;
                }

                if (!row.IncludeDefined)
                {
                    row.Include = MisoNaming.IsRequiredType(row.Type);
                    row.IncludeDefined = true;
                    changes.Add($"Defaulted Include to {(row.Include ? "Y" : "N")} for {row.Description}");
                }

                if (!s_comparer.Equals(originalStatus, row.Status))
                    changes.Add($"Status changed to \"{row.Status}\" for {row.Description}");

                if (!s_comparer.Equals(originalType, row.Type))
                    changes.Add($"Type changed to \"{row.Type}\" for {row.Description}");

                rows.Add(row);
            }

            // Add rows for newly selected devices and phasors
            foreach (Device device in groupDevices)
            {
                foreach (Phasor phasor in phasors[device.ID])
                {
                    string label = phasor.Label.Trim();

                    if (!rowKeys.Add($"{device.Acronym.Trim()}\0{label}"))
                        continue;

                    string type = MisoNaming.GetTypeCode(phasor);

                    rows.Add(new MisoConfigRow
                    {
                        SourceDevice = device.Acronym.Trim(),
                        SourcePhasor = label,
                        Type = type,
                        Include = MisoNaming.IsRequiredType(type),
                        MisoIDCode = string.Empty,
                        MisoStationName = string.Empty,
                        MisoSignalName = string.Empty,
                        Status = RowStatus.Active,
                        Device = device,
                        Phasor = phasor
                    });

                    changes.Add($"Added row for {device.Acronym.Trim()} / {label} ({type})");
                }
            }

            configuration.AssignProxyValues(phasors);
            configuration.SortRows();

            return configuration;
        }

        // Assigns proxy values to any blank MISO fields of active rows
        private void AssignProxyValues(ILookup<int, Phasor> phasors)
        {
            HashSet<string> usedStationNames = new(Rows.Select(row => row.MisoStationName).Where(name => !string.IsNullOrWhiteSpace(name)), s_comparer);
            HashSet<string> usedIDCodes = new(Rows.Select(row => row.MisoIDCode).Where(code => !string.IsNullOrWhiteSpace(code)), s_comparer);

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer).ToArray())
            {
                Device device = deviceRows.First().Device;

                // All rows for a source device, regardless of status, share station name and ID code
                MisoConfigRow[] allDeviceRows = Rows.Where(row => s_comparer.Equals(row.SourceDevice, deviceRows.Key)).ToArray();

                string stationName = allDeviceRows.Select(row => row.MisoStationName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));

                if (stationName is null)
                {
                    stationName = MisoNaming.ProxyStationName(device.Acronym, usedStationNames);
                    usedStationNames.Add(stationName);
                }

                string idCode = allDeviceRows.Select(row => row.MisoIDCode).FirstOrDefault(code => !string.IsNullOrWhiteSpace(code));

                if (idCode is null)
                {
                    // Proxy ID code is unique database device ID - source device ID codes are typically all 1
                    int proxyIDCode = device.ID;

                    while (usedIDCodes.Contains(proxyIDCode.ToString()) && proxyIDCode < ushort.MaxValue)
                        proxyIDCode++;

                    idCode = proxyIDCode.ToString();
                    usedIDCodes.Add(idCode);
                }

                // Nominal voltage for proxy names is phasor base kV, or largest voltage base kV defined for device
                int deviceBaseKV = phasors[device.ID].Select(phasor => phasor.BaseKV).DefaultIfEmpty(0).Max();
                HashSet<string> usedSignalNames = new(deviceRows.Select(row => row.MisoSignalName).Where(name => !string.IsNullOrWhiteSpace(name)), s_comparer);

                foreach (MisoConfigRow row in deviceRows.OrderBy(row => MisoNaming.GetTypeSortOrder(row.Type)).ThenBy(row => row.Phasor.SourceIndex))
                {
                    if (string.IsNullOrWhiteSpace(row.MisoStationName))
                    {
                        row.MisoStationName = stationName;
                        LogProxy(row, "station name");
                    }

                    if (string.IsNullOrWhiteSpace(row.MisoIDCode))
                    {
                        row.MisoIDCode = idCode;
                        LogProxy(row, "ID code");
                    }

                    if (!string.IsNullOrWhiteSpace(row.MisoSignalName))
                        continue;

                    int baseKV = row.Phasor.BaseKV > 0 ? row.Phasor.BaseKV : deviceBaseKV;
                    string signalName;
                    int sequence = 1;

                    // Device sequence number distinguishes multiple phasors of same type on a device
                    do
                    {
                        signalName = MisoNaming.ProxySignalName(device.Acronym, baseKV, sequence++, row.Type);
                    }
                    while (usedSignalNames.Contains(signalName) && sequence <= 9);

                    usedSignalNames.Add(signalName);
                    row.MisoSignalName = signalName;
                    LogProxy(row, "signal name");
                }
            }
        }

        private void LogProxy(MisoConfigRow row, string field)
        {
            // Proxy values for brand-new rows are already covered by "Added row" change message
            if (row.LineNumber > 0)
                Changes.Add($"Assigned proxy {field} for {row.Description}");
        }

        // Active rows first, grouped by device in MISO output order, then rows needing attention
        private void SortRows()
        {
            static int statusOrder(MisoConfigRow row) => row.Status switch
            {
                RowStatus.Active => 0,
                RowStatus.SourceMissing => 1,
                _ => 2
            };

            List<MisoConfigRow> sorted = Rows
                .OrderBy(statusOrder)
                .ThenBy(row => row.SourceDevice, s_comparer)
                .ThenBy(row => MisoNaming.GetTypeSortOrder(row.Type))
                .ThenBy(row => row.Phasor?.SourceIndex ?? int.MaxValue)
                .ThenBy(row => row.SourcePhasor, s_comparer)
                .ToList();

            Rows.Clear();
            Rows.AddRange(sorted);
        }

        /// <summary>
        /// Validates configuration against MISO requirements, populating <see cref="Errors"/>, <see cref="Warnings"/>
        /// and, when there are no errors, <see cref="OutputDevices"/>.
        /// </summary>
        public void Validate()
        {
            Errors.Clear();
            Warnings.Clear();
            OutputDevices.Clear();

            Dictionary<string, string> stationNames = new(s_comparer);  // Station name -> source device
            Dictionary<ushort, string> idCodes = new();                 // ID code -> source device

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer))
            {
                string sourceDevice = deviceRows.Key;
                Device device = deviceRows.First().Device;
                MisoConfigRow[] includedRows = deviceRows.Where(row => row.Include).ToArray();

                if (includedRows.Length == 0)
                {
                    Warnings.Add($"Device \"{sourceDevice}\" has no included phasors - device will not be added to output stream.");
                    continue;
                }

                int errorCount = Errors.Count;

                // Station name and ID code must be consistent across all rows of a device
                string[] deviceStationNames = deviceRows.Select(row => row.MisoStationName).Distinct(s_comparer).ToArray();
                string[] deviceIDCodes = deviceRows.Select(row => row.MisoIDCode).Distinct(s_comparer).ToArray();

                if (deviceStationNames.Length > 1)
                    Errors.Add($"Device \"{sourceDevice}\" rows define different MISO station names ({string.Join(", ", deviceStationNames)}) - all rows for a device must use the same station name.");

                if (deviceIDCodes.Length > 1)
                    Errors.Add($"Device \"{sourceDevice}\" rows define different MISO ID codes ({string.Join(", ", deviceIDCodes)}) - all rows for a device must use the same ID code.");

                string stationName = deviceStationNames[0];

                if (!MisoNaming.IsValidStationName(stationName))
                    Errors.Add($"Device \"{sourceDevice}\" MISO station name \"{stationName}\" is invalid - must be exactly {MisoNaming.NameLength} characters using only A-Z, 0-9 and underscores.");
                else if (!char.IsDigit(stationName[14]) || !char.IsDigit(stationName[15]))
                    Warnings.Add($"Device \"{sourceDevice}\" MISO station name \"{stationName}\" does not end with a two-digit device ID, e.g., 01.");

                if (stationNames.TryGetValue(stationName, out string otherDevice))
                    Errors.Add($"Device \"{sourceDevice}\" MISO station name \"{stationName}\" is already used by device \"{otherDevice}\" - station names must be unique.");
                else
                    stationNames[stationName] = sourceDevice;

                if (!ushort.TryParse(deviceIDCodes[0], out ushort idCode) || idCode == 0)
                {
                    Errors.Add($"Device \"{sourceDevice}\" MISO ID code \"{deviceIDCodes[0]}\" is invalid - must be a number from 1 to {ushort.MaxValue}.");
                }
                else if (idCodes.TryGetValue(idCode, out otherDevice))
                {
                    Errors.Add($"Device \"{sourceDevice}\" MISO ID code {idCode} is already used by device \"{otherDevice}\" - ID codes must be unique.");
                }
                else
                {
                    idCodes[idCode] = sourceDevice;
                }

                // Validate included phasor channel names
                HashSet<string> signalNames = new(s_comparer);

                foreach (MisoConfigRow row in includedRows)
                {
                    if (!MisoNaming.IsValidSignalName(row.MisoSignalName))
                    {
                        Errors.Add($"Row {row.Description}: MISO signal name \"{row.MisoSignalName}\" is invalid - expected {MisoNaming.NameLength} characters: location (B, L, T, G, R, C or S), 3-digit kV, 9-character device name, 1-digit sequence and 2-character type, e.g., B345LOAD_L1__1VA.");
                        continue;
                    }

                    string signalType = row.MisoSignalName.Substring(14, 2);

                    if (!s_comparer.Equals(signalType, row.Type))
                        Errors.Add($"Row {row.Description}: MISO signal name \"{row.MisoSignalName}\" type \"{signalType}\" does not match source phasor type \"{row.Type}\".");

                    if (!signalNames.Add(row.MisoSignalName))
                        Errors.Add($"Row {row.Description}: MISO signal name \"{row.MisoSignalName}\" is duplicated for device \"{sourceDevice}\".");

                    if (!MisoNaming.IsRequiredType(row.Type))
                        Warnings.Add($"Row {row.Description}: phasor type \"{row.Type}\" is not requested by MISO but is marked for inclusion.");
                }

                // Check for MISO required phasor types
                foreach (string requiredType in MisoNaming.RequiredTypes)
                {
                    int count = includedRows.Count(row => s_comparer.Equals(row.Type, requiredType));

                    if (count == 0)
                        Warnings.Add($"Device \"{sourceDevice}\" does not include MISO required phasor type \"{requiredType}\".");
                    else if (count > 1)
                        Warnings.Add($"Device \"{sourceDevice}\" includes {count} phasors of type \"{requiredType}\" - verify device sequence numbers in MISO signal names.");
                }

                if (Errors.Count > errorCount)
                    continue;

                OutputDevices.Add(new MisoOutputDevice
                {
                    Device = device,
                    IDCode = idCode,
                    StationName = stationName,
                    Phasors = includedRows
                        .OrderBy(row => MisoNaming.GetTypeSortOrder(row.Type))
                        .ThenBy(row => row.MisoSignalName.Substring(13, 1))
                        .ThenBy(row => row.Phasor.SourceIndex)
                        .ToList()
                });
            }

            int sourceMissing = Rows.Count(row => row.Status == RowStatus.SourceMissing);
            int removed = Rows.Where(row => row.Status == RowStatus.RemovedFromGroup).Select(row => row.SourceDevice).Distinct(s_comparer).Count();

            if (sourceMissing > 0)
                Warnings.Add($"{sourceMissing:N0} row(s) reference source phasors that no longer exist (Status = \"{RowStatus.SourceMissing}\") - these are excluded from output stream.");

            if (removed > 0)
                Warnings.Add($"{removed:N0} device(s) in configuration file are no longer in MISO device group (Status = \"{RowStatus.RemovedFromGroup}\") - these are excluded from output stream.");
        }

        /// <summary>
        /// Gets counts of active values that still appear to be tool generated proxies.
        /// </summary>
        public (int stationNames, int idCodes, int signalNames) GetProxyCounts()
        {
            int stationNames = 0, idCodes = 0;

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer))
            {
                MisoConfigRow row = deviceRows.First();

                if ((row.MisoStationName ?? string.Empty).StartsWith(MisoNaming.ToSegment(row.Device.Acronym, MisoNaming.NameLength - 2), StringComparison.OrdinalIgnoreCase))
                    stationNames++;

                if (row.MisoIDCode == row.Device.ID.ToString())
                    idCodes++;
            }

            int signalNames = Rows.Count(row => row.IsActive && row.Include &&
                (row.MisoSignalName ?? string.Empty).Length == MisoNaming.NameLength &&
                row.MisoSignalName[0] == MisoNaming.DefaultLocation &&
                row.MisoSignalName.Substring(4, 9).Equals(MisoNaming.ToSegment(row.Device.Acronym, 9), StringComparison.OrdinalIgnoreCase));

            return (stationNames, idCodes, signalNames);
        }
    }
}
