//******************************************************************************************************
//  MisoConfigRow.cs - Gbtc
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

using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Status of a MISO configuration row, maintained by the tool.
    /// </summary>
    public static class RowStatus
    {
        /// <summary>Source device is in the MISO device group and source measurement exists.</summary>
        public const string Active = "Active";

        /// <summary>Source device is no longer a member of the MISO device group.</summary>
        public const string RemovedFromGroup = "Removed from group";

        /// <summary>Source device is in the MISO device group, but source measurement no longer exists.</summary>
        public const string SourceMissing = "Source missing";
    }

    /// <summary>
    /// Represents one row of the MISO configuration workbook, i.e., one source phasor, or the frequency or ROCOF of a device.
    /// </summary>
    /// <remarks>
    /// Name parts are kept as entered so invalid values can be reported and written back for correction; numeric
    /// parts are parsed during validation.
    /// </remarks>
    public sealed class MisoConfigRow
    {
        /// <summary>Source device acronym (row key, part 1).</summary>
        public string SourceDevice { get; set; }

        /// <summary>Source phasor label, or <see cref="MisoNaming.FrequencyKey"/> / <see cref="MisoNaming.RocofKey"/> (row key, part 2).</summary>
        public string SourcePhasor { get; set; }

        /// <summary>Include measurement in output stream (Y/N), defaulted from MISO requirements.</summary>
        public bool Include { get; set; }

        /// <summary>MISO PMU ID code, i.e., IEEE C37.118 IDCODE for the PMU, as entered.</summary>
        public string MisoIDCode { get; set; }

        /// <summary>Station name characters 1-4: MISO EMS model control area (tool maintained from configuration).</summary>
        public string StnControlArea { get; set; }

        /// <summary>Station name characters 5-14: MISO EMS model station name, exactly 10 characters.</summary>
        public string StnEmsStation { get; set; }

        /// <summary>Station name characters 15-16: device ID within station, 1 to 99, as entered.</summary>
        public string StnDeviceID { get; set; }

        /// <summary>Signal name character 1: measurement location identifier.</summary>
        public string SigLocation { get; set; }

        /// <summary>Signal name characters 2-4: nominal voltage in kV, 1 to 999, as entered.</summary>
        public string SigNominalKV { get; set; }

        /// <summary>Signal name characters 5-13: MISO EMS model device name, exactly 9 characters.</summary>
        public string SigEmsDevice { get; set; }

        /// <summary>Signal name character 14: device sequence number, 1 to 9, as entered.</summary>
        public string SigSequence { get; set; }

        /// <summary>Signal name characters 15-16: measurement type identifier derived from source, e.g., VA, I1, FR (tool maintained).</summary>
        public string SigType { get; set; }

        /// <summary>Row status (tool maintained).</summary>
        public string Status { get; set; }

        /// <summary>User notes, preserved by the tool.</summary>
        public string Notes { get; set; }

        /// <summary>Validated 16-character MISO PMU station name (not persisted, set by validation).</summary>
        public string StationName { get; set; }

        /// <summary>Validated 16-character MISO signal name (not persisted, set by validation).</summary>
        public string SignalName { get; set; }

        /// <summary>Flag that determines if Include value was defined in file (not persisted).</summary>
        public bool IncludeDefined { get; set; } = true;

        /// <summary>
        /// Flag that determines if <see cref="SigNominalKV"/> follows the device's first row (not persisted as a value: workbook
        /// writes an editable formula, so a value typed over it overrides the device's first row).
        /// </summary>
        public bool SigNominalKVFollows { get; set; }

        /// <summary>Row number in the file this row was read from, if any.</summary>
        public int LineNumber { get; set; }

        /// <summary>Source device record for active rows (not persisted).</summary>
        public Device Device { get; set; }

        /// <summary>Source phasor record for active phasor rows (not persisted).</summary>
        public Phasor Phasor { get; set; }

        /// <summary>Gets flag that determines if row is active.</summary>
        public bool IsActive => Status == RowStatus.Active;

        /// <summary>Gets flag that determines if row is for device frequency or ROCOF, rather than a phasor.</summary>
        public bool IsFrequencyRow => MisoNaming.IsFrequencyKey(SourcePhasor);

        /// <summary>Gets a short description of the row for messages.</summary>
        public string Description => LineNumber > 0 ? $"row {LineNumber} ({SourceDevice} / {SourcePhasor})" : $"{SourceDevice} / {SourcePhasor}";
    }
}
