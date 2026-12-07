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
        /// <summary>Source device is in the MISO device group and source phasor exists.</summary>
        public const string Active = "Active";

        /// <summary>Source device is no longer a member of the MISO device group.</summary>
        public const string RemovedFromGroup = "Removed from group";

        /// <summary>Source device is in the MISO device group, but source phasor no longer exists.</summary>
        public const string SourceMissing = "Source missing";
    }

    /// <summary>
    /// Represents one row of the MISO configuration CSV file, i.e., one source phasor.
    /// </summary>
    public sealed class MisoConfigRow
    {
        /// <summary>Entergy source device acronym (row key, part 1).</summary>
        public string SourceDevice { get; set; }

        /// <summary>Entergy source phasor label (row key, part 2).</summary>
        public string SourcePhasor { get; set; }

        /// <summary>MISO measurement type identifier derived from source phasor, e.g., VA or I1 (tool maintained).</summary>
        public string Type { get; set; }

        /// <summary>Include phasor in output stream (Y/N), defaulted from MISO requirements.</summary>
        public bool Include { get; set; }

        /// <summary>MISO PMU ID code, i.e., IEEE C37.118 IDCODE for the PMU.</summary>
        public string MisoIDCode { get; set; }

        /// <summary>MISO 16-character PMU station name.</summary>
        public string MisoStationName { get; set; }

        /// <summary>MISO 16-character channel (signal) name.</summary>
        public string MisoSignalName { get; set; }

        /// <summary>Row status (tool maintained).</summary>
        public string Status { get; set; }

        /// <summary>Flag that determines if Include value was defined in CSV file (not persisted).</summary>
        public bool IncludeDefined { get; set; } = true;

        /// <summary>Line number in the CSV file this row was read from, if any.</summary>
        public int LineNumber { get; set; }

        /// <summary>Source device record for active rows (not persisted).</summary>
        public Device Device { get; set; }

        /// <summary>Source phasor record for active rows (not persisted).</summary>
        public Phasor Phasor { get; set; }

        /// <summary>Gets flag that determines if row is active.</summary>
        public bool IsActive => Status == RowStatus.Active;

        /// <summary>Gets a short description of the row for messages.</summary>
        public string Description => LineNumber > 0 ?
            $"line {LineNumber} ({SourceDevice} / {SourcePhasor})" :
            $"{SourceDevice} / {SourcePhasor}";
    }
}
