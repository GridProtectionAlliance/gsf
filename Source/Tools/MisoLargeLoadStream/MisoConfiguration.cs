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
    /// Merges MISO configuration rows with the current device group selection and validates results.
    /// </summary>
    public sealed class MisoConfiguration
    {
        private static readonly StringComparer s_comparer = StringComparer.OrdinalIgnoreCase;

        private MisoConfiguration(List<MisoConfigRow> rows)
        {
            Rows = rows;
        }

        /// <summary>All configuration rows, in output order.</summary>
        public List<MisoConfigRow> Rows { get; }

        /// <summary>Changes applied to configuration rows during merge.</summary>
        public List<string> Changes { get; } = [];

        /// <summary>Validation errors - any error prevents output stream update.</summary>
        public List<string> Errors { get; } = [];

        /// <summary>Validation warnings.</summary>
        public List<string> Warnings { get; } = [];

        /// <summary>Devices to include in output stream, available after successful validation.</summary>
        public List<MisoOutputDevice> OutputDevices { get; } = [];

        /// <summary>Gets flag that determines if rows were changed by merge.</summary>
        public bool IsModified => Changes.Count > 0;

        /// <summary>
        /// Merges existing configuration rows with current device group selection, adding new rows with proxy values
        /// for newly selected devices and measurements, and updating tool maintained fields of existing rows.
        /// </summary>
        /// <param name="existingRows">Rows read from existing configuration.</param>
        /// <param name="groupDevices">Devices currently selected in MISO device group.</param>
        /// <param name="phasors">Phasors for selected devices, keyed by device ID.</param>
        /// <param name="signalTypes">Measurement signal type acronyms for selected devices, keyed by device ID.</param>
        /// <param name="controlArea">Configured default MISO control area, i.e., station name characters 1-4, for devices without one.</param>
        public static MisoConfiguration Merge(List<MisoConfigRow> existingRows, IReadOnlyCollection<Device> groupDevices, ILookup<int, Phasor> phasors, ILookup<int, string> signalTypes, string controlArea)
        {
            MisoConfiguration configuration = new([]);
            List<MisoConfigRow> rows = configuration.Rows;
            List<string> changes = configuration.Changes;

            Dictionary<string, Device> devices = groupDevices.ToDictionary(device => device.Acronym.Trim(), s_comparer);
            HashSet<string> rowKeys = new(s_comparer);

            // Update tool maintained fields of existing rows
            foreach (MisoConfigRow row in existingRows)
            {
                if (!rowKeys.Add($"{row.SourceDevice}\0{row.SourcePhasor}"))
                {
                    changes.Add($"Removed duplicate {row.Description}");
                    continue;
                }

                NormalizeParts(row, changes);

                string originalStatus = row.Status;
                string originalType = row.SigType;

                if (devices.TryGetValue(row.SourceDevice, out Device device))
                {
                    if (row.IsFrequencyRow)
                    {
                        row.SourcePhasor = row.SourcePhasor.ToUpperInvariant();
                        row.SigType = MisoNaming.GetFrequencyTypeCode(row.SourcePhasor);
                        row.Status = HasFrequencyMeasurement(signalTypes, device, row.SourcePhasor) ? RowStatus.Active : RowStatus.SourceMissing;
                        row.Device = device;
                        row.SourceDevice = device.Acronym.Trim();
                    }
                    else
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
                            row.SigType = MisoNaming.GetTypeCode(phasor);
                        }
                    }
                }
                else
                {
                    row.Status = RowStatus.RemovedFromGroup;
                }

                if (row.IsFrequencyRow)
                {
                    // IEEE C37.118 always carries frequency and ROCOF, so these rows are always included
                    if (!row.Include || !row.IncludeDefined)
                        changes.Add($"Set Include to Y for {row.Description} - frequency and ROCOF are always sent");

                    row.Include = true;
                    row.IncludeDefined = true;
                }
                else if (!row.IncludeDefined)
                {
                    row.Include = MisoNaming.IsRequiredType(row.SigType);
                    row.IncludeDefined = true;
                    changes.Add($"Defaulted Include to {(row.Include ? "Y" : "N")} for {row.Description}");
                }

                if (!s_comparer.Equals(originalStatus, row.Status))
                    changes.Add($"Status changed to \"{row.Status}\" for {row.Description}");

                if (!s_comparer.Equals(originalType, row.SigType))
                    changes.Add($"SigType changed to \"{row.SigType}\" for {row.Description}");

                rows.Add(row);
            }

            // Add rows for newly selected devices and measurements
            foreach (Device device in groupDevices)
            {
                string acronym = device.Acronym.Trim();

                foreach (string key in new[] { MisoNaming.FrequencyKey, MisoNaming.RocofKey })
                {
                    if (!rowKeys.Add($"{acronym}\0{key}"))
                        continue;

                    bool exists = HasFrequencyMeasurement(signalTypes, device, key);
                    rows.Add(NewRow(device, key, MisoNaming.GetFrequencyTypeCode(key), true, exists ? RowStatus.Active : RowStatus.SourceMissing));
                    changes.Add($"Added row for {acronym} / {key}");
                }

                foreach (Phasor phasor in phasors[device.ID])
                {
                    string label = phasor.Label.Trim();

                    if (!rowKeys.Add($"{acronym}\0{label}"))
                        continue;

                    string type = MisoNaming.GetTypeCode(phasor);
                    MisoConfigRow row = NewRow(device, label, type, MisoNaming.IsRequiredType(type), RowStatus.Active);
                    row.Phasor = phasor;

                    rows.Add(row);
                    changes.Add($"Added row for {acronym} / {label} ({type})");
                }
            }

            configuration.AssignProxyValues(phasors, controlArea);
            configuration.SortRows();

            return configuration;
        }

        private static MisoConfigRow NewRow(Device device, string sourceKey, string type, bool include, string status) => new()
        {
            SourceDevice = device.Acronym.Trim(),
            SourcePhasor = sourceKey,
            Include = include,
            MisoIDCode = string.Empty,
            StnControlArea = string.Empty,
            StnEmsStation = string.Empty,
            StnDeviceID = string.Empty,
            SigLocation = string.Empty,
            SigNominalKV = string.Empty,
            SigEmsDevice = string.Empty,
            SigSequence = string.Empty,
            SigType = type,
            Status = status,
            Notes = string.Empty,
            Device = device
        };

        private static bool HasFrequencyMeasurement(ILookup<int, string> signalTypes, Device device, string sourceKey)
        {
            string signalType = string.Equals(sourceKey, MisoNaming.RocofKey, StringComparison.OrdinalIgnoreCase) ? "DFDT" : "FREQ";
            return signalTypes[device.ID].Contains(signalType, s_comparer);
        }

        // Trims all parts and upper-cases text parts - MISO names are upper-case, so case is corrected rather than rejected
        private static void NormalizeParts(MisoConfigRow row, List<string> changes)
        {
            row.MisoIDCode = (row.MisoIDCode ?? string.Empty).Trim();
            row.StnDeviceID = (row.StnDeviceID ?? string.Empty).Trim();
            row.SigNominalKV = (row.SigNominalKV ?? string.Empty).Trim();
            row.SigSequence = (row.SigSequence ?? string.Empty).Trim();
            row.Notes ??= string.Empty;

            List<string> upperCased = [];

            row.StnControlArea = ToUpper(row.StnControlArea, nameof(MisoConfigRow.StnControlArea), upperCased);
            row.StnEmsStation = ToUpper(row.StnEmsStation, nameof(MisoConfigRow.StnEmsStation), upperCased);
            row.SigLocation = ToUpper(row.SigLocation, nameof(MisoConfigRow.SigLocation), upperCased);
            row.SigEmsDevice = ToUpper(row.SigEmsDevice, nameof(MisoConfigRow.SigEmsDevice), upperCased);

            if (upperCased.Count > 0)
                changes.Add($"Converted {string.Join(", ", upperCased)} to upper case for {row.Description}");
        }

        // Only trims surrounding whitespace - embedded spaces are kept so validation can report them
        private static string ToUpper(string value, string column, List<string> upperCased)
        {
            value = (value ?? string.Empty).Trim();
            string upper = value.ToUpperInvariant();

            if (!string.Equals(value, upper, StringComparison.Ordinal))
                upperCased.Add(column);

            return upper;
        }

        // Assigns proxy values to any blank MISO fields of active rows, and the configured default control area where none is defined
        private void AssignProxyValues(ILookup<int, Phasor> phasors, string defaultControlArea)
        {
            HashSet<string> usedStations = new(Rows.Where(row => !string.IsNullOrEmpty(row.StnEmsStation) && !string.IsNullOrEmpty(row.StnDeviceID)).Select(StationKey), s_comparer);
            HashSet<string> usedIDCodes = new(Rows.Select(row => row.MisoIDCode).Where(code => !string.IsNullOrEmpty(code)), s_comparer);

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer).ToArray())
            {
                Device device = deviceRows.First().Device;

                // All rows for a source device, regardless of status, share ID code and station name parts
                MisoConfigRow[] allDeviceRows = [.. Rows.Where(row => s_comparer.Equals(row.SourceDevice, deviceRows.Key))];

                string idCode = allDeviceRows.Select(row => row.MisoIDCode).FirstOrDefault(code => !string.IsNullOrEmpty(code));

                if (idCode is null)
                {
                    // Proxy ID code is unique database device ID - source device ID codes are typically all 1
                    int proxyIDCode = device.ID;

                    while (usedIDCodes.Contains(proxyIDCode.ToString()) && proxyIDCode < ushort.MaxValue)
                        proxyIDCode++;

                    idCode = proxyIDCode.ToString();
                    usedIDCodes.Add(idCode);
                }

                // Control area defaults to configured value, but can be changed per device, e.g., for a device in a different MISO control area
                string controlArea = allDeviceRows.Select(row => row.StnControlArea).FirstOrDefault(area => !string.IsNullOrEmpty(area)) ?? defaultControlArea;
                string emsStation = allDeviceRows.Select(row => row.StnEmsStation).FirstOrDefault(name => !string.IsNullOrEmpty(name)) ?? MisoNaming.ProxyEmsStation(device.Acronym);
                string deviceID = allDeviceRows.Select(row => row.StnDeviceID).FirstOrDefault(id => !string.IsNullOrEmpty(id));

                if (deviceID is null)
                {
                    // Device ID distinguishes PMUs at the same station
                    for (int id = 1; id < 100; id++)
                    {
                        deviceID = id.ToString("00");

                        if (usedStations.Add($"{controlArea}|{emsStation}|{deviceID}"))
                            break;
                    }
                }

                // Nominal voltage for proxy names is phasor base kV, or largest base kV defined for device
                int deviceBaseKV = phasors[device.ID].Select(phasor => phasor.BaseKV).DefaultIfEmpty(0).Max();
                HashSet<string> usedSignalNames = new(deviceRows.Where(row => IsSignalComplete(row)).Select(MisoNaming.FormatSignalName), s_comparer);
                string firstNominalKV = null;
                bool firstRow = true;

                // Rows are visited in workbook order, so first row here is device's first row in workbook
                foreach (MisoConfigRow row in deviceRows.OrderBy(row => MisoNaming.GetTypeSortOrder(row.SigType)).ThenBy(row => row.Phasor?.SourceIndex ?? 0))
                {
                    List<string> proxies = [];

                    if (string.IsNullOrEmpty(row.StnControlArea))
                    {
                        row.StnControlArea = controlArea;

                        // Brand-new rows are already covered by "Added row" change message
                        if (row.LineNumber > 0)
                            Changes.Add($"Defaulted StnControlArea to \"{controlArea}\" for {row.Description}");
                    }

                    row.MisoIDCode = AssignIfBlank(row.MisoIDCode, idCode, nameof(MisoConfigRow.MisoIDCode), proxies);
                    row.StnEmsStation = AssignIfBlank(row.StnEmsStation, emsStation, nameof(MisoConfigRow.StnEmsStation), proxies);
                    row.StnDeviceID = AssignIfBlank(row.StnDeviceID, deviceID, nameof(MisoConfigRow.StnDeviceID), proxies);

                    int baseKV = row.Phasor?.BaseKV > 0 ? row.Phasor.BaseKV : deviceBaseKV;

                    row.SigLocation = AssignIfBlank(row.SigLocation, row.IsFrequencyRow ? MisoNaming.AnalogLocation : MisoNaming.DefaultLocation, nameof(MisoConfigRow.SigLocation), proxies);
                    row.SigEmsDevice = AssignIfBlank(row.SigEmsDevice, row.IsFrequencyRow ? MisoNaming.FrequencyDeviceName : MisoNaming.ProxyEmsDevice(device.Acronym), nameof(MisoConfigRow.SigEmsDevice), proxies);

                    // Nominal voltage is left blank when unknown so validation asks for it, rather than proxying an invalid 000. Blank
                    // nominal voltage on other rows follows device's first row, since it is usually the same for all device measurements,
                    // but it can differ per row: a value entered on a row is kept, and only blank rows are filled
                    if (firstRow)
                    {
                        firstRow = false;
                        row.SigNominalKVFollows = false;

                        if (baseKV > 0)
                            row.SigNominalKV = AssignIfBlank(row.SigNominalKV, baseKV.ToString(), nameof(MisoConfigRow.SigNominalKV), proxies);

                        firstNominalKV = row.SigNominalKV;
                    }
                    else if (string.IsNullOrEmpty(row.SigNominalKV))
                    {
                        if (row.Phasor?.BaseKV > 0 && row.Phasor.BaseKV.ToString() != firstNominalKV)
                        {
                            // Phasor specific base kV that differs from device's first row is a better proxy
                            row.SigNominalKVFollows = false;
                            row.SigNominalKV = AssignIfBlank(row.SigNominalKV, row.Phasor.BaseKV.ToString(), nameof(MisoConfigRow.SigNominalKV), proxies);
                        }
                        else
                        {
                            // Follows device's first row in workbook, even while it is blank, so entering it there fills this row
                            row.SigNominalKVFollows = true;

                            if (!string.IsNullOrEmpty(firstNominalKV))
                            {
                                row.SigNominalKV = firstNominalKV;

                                if (row.LineNumber > 0)
                                    Changes.Add($"Filled blank SigNominalKV with {firstNominalKV} from device's first row for {row.Description}");
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(row.SigSequence))
                    {
                        // Device sequence number distinguishes multiple measurements of same type on a device
                        for (int sequence = 1; sequence <= 9; sequence++)
                        {
                            row.SigSequence = sequence.ToString();

                            if (!usedSignalNames.Contains(MisoNaming.FormatSignalName(row)))
                                break;
                        }

                        proxies.Add(nameof(MisoConfigRow.SigSequence));
                    }

                    if (IsSignalComplete(row))
                        usedSignalNames.Add(MisoNaming.FormatSignalName(row));

                    // Proxy values for brand-new rows are already covered by "Added row" change message
                    if (proxies.Count > 0 && row.LineNumber > 0)
                        Changes.Add($"Assigned proxy {string.Join(", ", proxies)} for {row.Description}");
                }
            }
        }

        private static string StationKey(MisoConfigRow row) => $"{row.StnControlArea}|{row.StnEmsStation}|{MisoNaming.FormatNumber(row.StnDeviceID, "00")}";

        private static bool IsSignalComplete(MisoConfigRow row) =>
            !string.IsNullOrEmpty(row.SigLocation) && !string.IsNullOrEmpty(row.SigNominalKV) && !string.IsNullOrEmpty(row.SigEmsDevice) && !string.IsNullOrEmpty(row.SigSequence);

        private static string AssignIfBlank(string value, string proxy, string column, List<string> proxies)
        {
            if (!string.IsNullOrEmpty(value))
                return value;

            proxies.Add(column);
            return proxy;
        }

        // Active rows first, grouped by device in MISO output order, then rows needing attention
        private void SortRows()
        {
            static int statusOrder(MisoConfigRow row)
            {
                return row.Status switch
                {
                    RowStatus.Active => 0,
                    RowStatus.SourceMissing => 1,
                    _ => 2
                };
            }

            List<MisoConfigRow> sorted =
            [
                .. Rows.OrderBy(statusOrder)
                    .ThenBy(row => row.SourceDevice, s_comparer)
                    .ThenBy(row => MisoNaming.GetTypeSortOrder(row.SigType))
                    .ThenBy(row => row.Phasor?.SourceIndex ?? int.MaxValue)
                    .ThenBy(row => row.SourcePhasor, s_comparer)
            ];

            Rows.Clear();
            Rows.AddRange(sorted);
        }

        /// <summary>
        /// Validates configuration against MISO BPM-033 requirements, populating <see cref="Errors"/>, <see cref="Warnings"/>
        /// and, when there are no errors, <see cref="OutputDevices"/>.
        /// </summary>
        public void Validate()
        {
            Errors.Clear();
            Warnings.Clear();
            OutputDevices.Clear();

            Dictionary<string, string> stationNames = new(s_comparer);  // Station name -> source device
            Dictionary<int, string> idCodes = new();                    // ID code -> source device

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer))
            {
                string sourceDevice = deviceRows.Key;
                MisoConfigRow[] rows = [.. deviceRows];
                MisoConfigRow[] includedPhasors = [.. rows.Where(row => row.Include && !row.IsFrequencyRow)];

                if (includedPhasors.Length == 0)
                {
                    Warnings.Add($"Device \"{sourceDevice}\" has no included phasors - device will not be added to output stream.");
                    continue;
                }

                int errorCount = Errors.Count;
                string devicePrefix = $"Device \"{sourceDevice}\" ({rows[0].Description})";

                // ID code and station name parts must be consistent across all rows of a device
                foreach ((string column, Func<MisoConfigRow, string> selector) in new (string, Func<MisoConfigRow, string>)[]
                {
                    (nameof(MisoConfigRow.MisoIDCode), row => row.MisoIDCode),
                    (nameof(MisoConfigRow.StnControlArea), row => row.StnControlArea),
                    (nameof(MisoConfigRow.StnEmsStation), row => row.StnEmsStation),
                    (nameof(MisoConfigRow.StnDeviceID), row => MisoNaming.FormatNumber(row.StnDeviceID, "00"))
                })
                {
                    string[] values = MisoNaming.DistinctValues(rows, selector);

                    if (values.Length > 1)
                        Errors.Add($"Device \"{sourceDevice}\": rows define different {column} values ({string.Join(", ", values.Select(value => $"\"{value}\""))}) - all rows for a device must use the same value.");
                }

                // Station name: control area + EMS station + device ID
                MisoConfigRow first = rows[0];
                string controlAreaError = MisoNaming.CheckTextPart(first.StnControlArea, MisoNaming.ControlAreaLength, nameof(MisoConfigRow.StnControlArea));
                string stationError = MisoNaming.CheckTextPart(first.StnEmsStation, MisoNaming.EmsStationLength, nameof(MisoConfigRow.StnEmsStation));
                string deviceIDError = MisoNaming.CheckNumberPart(first.StnDeviceID, 1, 99, nameof(MisoConfigRow.StnDeviceID), out int deviceID);
                string stationName = null;

                if (controlAreaError is not null)
                    Errors.Add($"{devicePrefix}: {controlAreaError}");

                if (stationError is not null)
                    Errors.Add($"{devicePrefix}: {stationError}");

                if (deviceIDError is not null)
                    Errors.Add($"{devicePrefix}: {deviceIDError}");

                if (controlAreaError is null && stationError is null && deviceIDError is null)
                {
                    stationName = $"{first.StnControlArea}{first.StnEmsStation}{deviceID:00}";

                    if (stationNames.TryGetValue(stationName, out string otherDevice))
                        Errors.Add($"{devicePrefix}: MISO station name \"{stationName}\" is already used by device \"{otherDevice}\" - use a different StnDeviceID, StnEmsStation or StnControlArea.");
                    else
                        stationNames[stationName] = sourceDevice;
                }

                string idCodeError = MisoNaming.CheckNumberPart(first.MisoIDCode, 1, ushort.MaxValue, nameof(MisoConfigRow.MisoIDCode), out int idCode);

                if (idCodeError is not null)
                    Errors.Add($"{devicePrefix}: {idCodeError}");
                else if (idCodes.TryGetValue(idCode, out string otherDevice))
                    Errors.Add($"{devicePrefix}: MisoIDCode {idCode} is already used by device \"{otherDevice}\" - ID codes must be unique.");
                else
                    idCodes[idCode] = sourceDevice;

                // Validate signal name parts of included rows, including frequency and ROCOF
                HashSet<string> signalNames = new(s_comparer);

                foreach (MisoConfigRow row in rows.Where(row => row.Include))
                {
                    string signalName = ValidateSignalName(row);

                    if (signalName is not null && !signalNames.Add(signalName))
                        Errors.Add($"{RowPrefix(row)}: MISO signal name \"{signalName}\" is duplicated for device \"{sourceDevice}\" - use a different SigSequence or SigEmsDevice.");

                    row.SignalName = signalName;
                }

                // Check for MISO required phasor types
                foreach (string requiredType in MisoNaming.RequiredTypes)
                {
                    int count = includedPhasors.Count(row => s_comparer.Equals(row.SigType, requiredType));

                    if (count == 0)
                        Warnings.Add($"Device \"{sourceDevice}\" does not include MISO required phasor type \"{requiredType}\".");
                    else if (count > 1)
                        Warnings.Add($"Device \"{sourceDevice}\" includes {count} phasors of type \"{requiredType}\" - verify device sequence numbers in signal names.");
                }

                if (Errors.Count > errorCount)
                    continue;

                foreach (MisoConfigRow row in rows)
                    row.StationName = stationName;

                OutputDevices.Add(new MisoOutputDevice
                {
                    Device = first.Device,
                    IDCode = (ushort)idCode,
                    StationName = stationName,
                    Phasors = [.. includedPhasors.OrderBy(row => MisoNaming.GetTypeSortOrder(row.SigType)).ThenBy(row => row.SigSequence).ThenBy(row => row.Phasor.SourceIndex)]
                });
            }

            int sourceMissing = Rows.Count(row => row.Status == RowStatus.SourceMissing);
            int removed = Rows.Where(row => row.Status == RowStatus.RemovedFromGroup).Select(row => row.SourceDevice).Distinct(s_comparer).Count();

            if (sourceMissing > 0)
                Warnings.Add($"{sourceMissing:N0} row(s) reference source measurements that do not exist (Status = \"{RowStatus.SourceMissing}\") - these are excluded from output stream.");

            if (removed > 0)
                Warnings.Add($"{removed:N0} device(s) in configuration are no longer in MISO device group (Status = \"{RowStatus.RemovedFromGroup}\") - these are excluded from output stream.");
        }

        // Validates signal name parts of an included row, returning full signal name when all parts are valid
        private string ValidateSignalName(MisoConfigRow row)
        {
            List<string> errors = [];
            string location = row.SigLocation ?? string.Empty;

            if (row.IsFrequencyRow)
            {
                if (location != MisoNaming.AnalogLocation)
                    errors.Add($"SigLocation \"{location}\" is invalid for frequency and ROCOF - must be {MisoNaming.AnalogLocation} (non-phasor analog).");
            }
            else if (location.Length != 1 || MisoNaming.PhasorLocations.IndexOf(location[0]) < 0)
            {
                errors.Add(location.Length == 0 ?
                    $"SigLocation is blank - enter one of {string.Join(", ", MisoNaming.PhasorLocations.ToCharArray())} (B = bus side including loads)." :
                    $"SigLocation \"{location}\" is invalid for a phasor - use one of {string.Join(", ", MisoNaming.PhasorLocations.ToCharArray())}.");
            }

            string error = MisoNaming.CheckNumberPart(row.SigNominalKV, 1, 999, nameof(MisoConfigRow.SigNominalKV), out int nominalKV, "round to the nearest whole kV");

            if (error is not null)
                errors.Add(error);

            error = MisoNaming.CheckTextPart(row.SigEmsDevice, MisoNaming.EmsDeviceLength, nameof(MisoConfigRow.SigEmsDevice));

            if (error is not null)
                errors.Add(error);
            else if (row.IsFrequencyRow && row.SigEmsDevice != MisoNaming.FrequencyDeviceName)
                errors.Add($"SigEmsDevice \"{row.SigEmsDevice}\" is invalid for frequency and ROCOF - must be \"{MisoNaming.FrequencyDeviceName}\".");

            error = MisoNaming.CheckNumberPart(row.SigSequence, 1, 9, nameof(MisoConfigRow.SigSequence), out int sequence);

            if (error is not null)
                errors.Add(error);

            if (!row.IsFrequencyRow && !MisoNaming.IsRequiredType(row.SigType))
                errors.Add($"SigType \"{row.SigType}\" is not a MISO requested phasor type ({string.Join(", ", MisoNaming.RequiredTypes)}) - set Include to N.");

            foreach (string message in errors)
                Errors.Add($"{RowPrefix(row)}: {message}");

            return errors.Count == 0 ? $"{location}{nominalKV:000}{row.SigEmsDevice}{sequence}{row.SigType}" : null;
        }

        private static string RowPrefix(MisoConfigRow row) => row.LineNumber > 0 ? $"Row {row.LineNumber} ({row.SourceDevice} / {row.SourcePhasor})" : $"{row.SourceDevice} / {row.SourcePhasor}";

        /// <summary>
        /// Gets counts of active values that still appear to be tool generated proxies.
        /// </summary>
        public (int stationNames, int idCodes, int signalNames) GetProxyCounts()
        {
            int stationNames = 0, idCodes = 0;

            foreach (IGrouping<string, MisoConfigRow> deviceRows in Rows.Where(row => row.IsActive).GroupBy(row => row.SourceDevice, s_comparer))
            {
                MisoConfigRow row = deviceRows.First();

                if (s_comparer.Equals(row.StnEmsStation, MisoNaming.ProxyEmsStation(row.Device.Acronym)))
                    stationNames++;

                if (row.MisoIDCode == row.Device.ID.ToString())
                    idCodes++;
            }

            int signalNames = Rows.Count(row => row.IsActive && row.Include && !row.IsFrequencyRow && s_comparer.Equals(row.SigEmsDevice, MisoNaming.ProxyEmsDevice(row.Device.Acronym)));

            return (stationNames, idCodes, signalNames);
        }
    }
}
