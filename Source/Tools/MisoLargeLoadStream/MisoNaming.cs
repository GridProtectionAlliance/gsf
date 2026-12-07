//******************************************************************************************************
//  MisoNaming.cs - Gbtc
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
using System.Text;
using System.Text.RegularExpressions;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// MISO BPM-033 large load PMU naming rules, proxy name generation and validation.
    /// </summary>
    /// <remarks>
    /// PMU station name (16 characters): control area (4) + EMS station name (10) + device ID (2).
    /// Channel name (16 characters): location (1) + nominal kV (3) + EMS device name (9) + device sequence (1) + measurement type (2).
    /// </remarks>
    public static class MisoNaming
    {
        /// <summary>Length of MISO PMU station and channel names.</summary>
        public const int NameLength = 16;

        /// <summary>Padding character for unused positions.</summary>
        public const char PadChar = '_';

        /// <summary>Default measurement location identifier for proxy names, i.e., phasor on bus side including loads.</summary>
        public const char DefaultLocation = 'B';

        /// <summary>
        /// Phasor measurement types required by MISO, in MISO defined output order.
        /// </summary>
        public static readonly string[] RequiredTypes = ["VA", "VB", "VC", "V1", "IA", "IB", "IC", "I1"];

        private static readonly Regex s_stationNamePattern = new($"^[A-Z0-9{PadChar}]{{{NameLength}}}$", RegexOptions.Compiled);

        // Location (B, L, T, G, R, C, S for phasors) + kV (3 digits) + EMS device name (9) + sequence (digit) + type (V/I + 1, 0, A, B, C, N)
        private static readonly Regex s_signalNamePattern = new($"^[BLTGRCS][0-9]{{3}}[A-Z0-9{PadChar}]{{9}}[0-9][VI][10ABCN]$", RegexOptions.Compiled);

        /// <summary>
        /// Gets MISO measurement type identifier for a source phasor, e.g., VA, IB, V1.
        /// </summary>
        /// <remarks>
        /// Types not defined by MISO, e.g., negative sequence, are returned with a non-MISO suffix, e.g., V2.
        /// </remarks>
        public static string GetTypeCode(Phasor phasor)
        {
            char type = char.ToUpperInvariant((phasor.Type ?? "V").Trim().FirstOrDefault());

            if (type != 'I')
                type = 'V';

            char phase = char.ToUpperInvariant((phasor.Phase ?? "+").Trim().FirstOrDefault());

            phase = phase switch
            {
                '+' => '1',
                '-' => '2',
                'A' or 'B' or 'C' or 'N' or '0' => phase,
                _ => '?'
            };

            return $"{type}{phase}";
        }

        /// <summary>
        /// Determines if measurement type is required by MISO.
        /// </summary>
        public static bool IsRequiredType(string typeCode)
        {
            return RequiredTypes.Contains(typeCode, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the MISO defined sort order for a measurement type.
        /// </summary>
        public static int GetTypeSortOrder(string typeCode)
        {
            int index = Array.FindIndex(RequiredTypes, type => type.Equals(typeCode, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? RequiredTypes.Length : index;
        }

        /// <summary>
        /// Converts text into an upper-case, fixed length MISO name segment using only A-Z, 0-9 and underscores.
        /// </summary>
        public static string ToSegment(string value, int length)
        {
            StringBuilder segment = new(length);

            foreach (char c in (value ?? string.Empty).Trim().ToUpperInvariant())
            {
                if (segment.Length == length)
                    break;

                segment.Append(c is >= 'A' and <= 'Z' or >= '0' and <= '9' ? c : PadChar);
            }

            return segment.ToString().PadRight(length, PadChar);
        }

        /// <summary>
        /// Formats nominal voltage in kV as a three-character, right-justified number, e.g., 069, 345.
        /// </summary>
        public static string FormatNominalVoltage(int baseKV)
        {
            return Math.Max(0, Math.Min(999, baseKV)).ToString("000");
        }

        /// <summary>
        /// Generates a proxy PMU station name from source device acronym: 14 characters of acronym + 2-digit device ID.
        /// </summary>
        /// <param name="deviceAcronym">Source device acronym.</param>
        /// <param name="usedStationNames">Station names already in use, proxy will not duplicate these.</param>
        public static string ProxyStationName(string deviceAcronym, ISet<string> usedStationNames)
        {
            string prefix = ToSegment(deviceAcronym, NameLength - 2);

            for (int deviceID = 1; deviceID < 100; deviceID++)
            {
                string stationName = $"{prefix}{deviceID:00}";

                if (!usedStationNames.Contains(stationName))
                    return stationName;
            }

            throw new InvalidOperationException($"Unable to generate unique proxy station name for device \"{deviceAcronym}\".");
        }

        /// <summary>
        /// Generates a proxy channel name: location + nominal kV + device name (from source device acronym) + sequence + type.
        /// </summary>
        public static string ProxySignalName(string deviceAcronym, int baseKV, int sequence, string typeCode)
        {
            return $"{DefaultLocation}{FormatNominalVoltage(baseKV)}{ToSegment(deviceAcronym, 9)}{Math.Max(1, Math.Min(9, sequence))}{typeCode}";
        }

        /// <summary>
        /// Determines if station name meets MISO naming format.
        /// </summary>
        public static bool IsValidStationName(string stationName)
        {
            return stationName is not null && s_stationNamePattern.IsMatch(stationName);
        }

        /// <summary>
        /// Determines if channel name meets MISO naming format.
        /// </summary>
        public static bool IsValidSignalName(string signalName)
        {
            return signalName is not null && s_signalNamePattern.IsMatch(signalName);
        }
    }
}
