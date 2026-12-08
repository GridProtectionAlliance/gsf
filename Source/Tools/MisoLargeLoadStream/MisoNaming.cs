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
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// MISO BPM-033 large load PMU naming rules, proxy value generation and validation.
    /// </summary>
    /// <remarks>
    /// PMU station name (16 characters), BPM-033 8.9.1: control area (4) + EMS station name (10) + device ID (2).
    /// Channel name (16 characters), BPM-033 8.9.2: location (1) + nominal kV (3) + EMS device name (9) + device sequence (1) + measurement type (2).
    /// Unused characters are populated with underscores.
    /// </remarks>
    public static class MisoNaming
    {
        /// <summary>Length of MISO PMU station and channel names.</summary>
        public const int NameLength = 16;

        /// <summary>Length of station name control area part.</summary>
        public const int ControlAreaLength = 4;

        /// <summary>Length of station name EMS station part.</summary>
        public const int EmsStationLength = 10;

        /// <summary>Length of signal name EMS device part.</summary>
        public const int EmsDeviceLength = 9;

        /// <summary>Padding character for unused positions.</summary>
        public const char PadChar = '_';

        /// <summary>Default MISO control area when none is configured.</summary>
        public const string DefaultControlArea = "MISO";

        /// <summary>Default measurement location identifier for proxy names, i.e., phasor on bus side including loads.</summary>
        public const string DefaultLocation = "B";

        /// <summary>Measurement location identifier for frequency and ROCOF, i.e., non-phasor analog.</summary>
        public const string AnalogLocation = "A";

        /// <summary>Valid measurement location identifiers for phasors.</summary>
        public const string PhasorLocations = "BLTGRCS";

        /// <summary>Required EMS device name for frequency and ROCOF.</summary>
        public static readonly string FrequencyDeviceName = "FREQ".PadRight(EmsDeviceLength, PadChar);

        /// <summary>Source key, in place of phasor label, for device frequency row.</summary>
        public const string FrequencyKey = "[FREQ]";

        /// <summary>Source key, in place of phasor label, for device ROCOF (dF/dt) row.</summary>
        public const string RocofKey = "[DFDT]";

        /// <summary>Measurement type identifier for frequency.</summary>
        public const string FrequencyType = "FR";

        /// <summary>Measurement type identifier for ROCOF.</summary>
        public const string RocofType = "DF";

        /// <summary>
        /// Phasor measurement types required by MISO, in MISO defined output order.
        /// </summary>
        public static readonly string[] RequiredTypes = ["VA", "VB", "VC", "V1", "IA", "IB", "IC", "I1"];

        // Name order used for sorting: frequency, ROCOF, then required phasor types, as in BPM-033 example
        private static readonly string[] s_typeOrder = [FrequencyType, RocofType, .. RequiredTypes];

        private static readonly Regex s_partCharacters = new($"^[A-Z0-9{PadChar}]*$", RegexOptions.Compiled);

        // Legacy full name patterns, used to split names from older CSV configuration files
        private static readonly Regex s_legacyStationName = new($"^([A-Z0-9{PadChar}]{{4}})([A-Z0-9{PadChar}]{{10}})([0-9]{{2}})$", RegexOptions.Compiled);
        private static readonly Regex s_legacySignalName = new($"^([A-Z])([0-9]{{3}})([A-Z0-9{PadChar}]{{9}})([0-9])([A-Z][A-Z0-9])$", RegexOptions.Compiled);

        /// <summary>
        /// Determines if source key is the frequency or ROCOF key, rather than a phasor label.
        /// </summary>
        public static bool IsFrequencyKey(string sourceKey)
        {
            return string.Equals(sourceKey, FrequencyKey, StringComparison.OrdinalIgnoreCase) || string.Equals(sourceKey, RocofKey, StringComparison.OrdinalIgnoreCase);
        }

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
        /// Gets MISO measurement type identifier for frequency or ROCOF source key.
        /// </summary>
        public static string GetFrequencyTypeCode(string sourceKey)
        {
            return string.Equals(sourceKey, RocofKey, StringComparison.OrdinalIgnoreCase) ? RocofType : FrequencyType;
        }

        /// <summary>
        /// Determines if phasor measurement type is required by MISO.
        /// </summary>
        public static bool IsRequiredType(string typeCode)
        {
            return RequiredTypes.Contains(typeCode, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the MISO defined sort order for a measurement type: frequency, ROCOF, then phasors.
        /// </summary>
        public static int GetTypeSortOrder(string typeCode)
        {
            int index = Array.FindIndex(s_typeOrder, type => type.Equals(typeCode, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? s_typeOrder.Length : index;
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
        /// Validates a fixed length text name part, e.g., EMS station or device name.
        /// </summary>
        /// <param name="value">Part value, already trimmed and upper-cased.</param>
        /// <param name="length">Required length.</param>
        /// <param name="column">Column name for messages.</param>
        /// <returns>Error message, or <c>null</c> if part is valid.</returns>
        public static string CheckTextPart(string value, int length, string column)
        {
            if (string.IsNullOrEmpty(value))
                return $"{column} is blank - enter exactly {length} characters using A-Z, 0-9 and {PadChar} (pad unused characters with {PadChar}).";

            if (value.IndexOf(' ') >= 0)
                return $"{column} \"{value}\" contains spaces - use underscores ({PadChar}) instead, e.g., \"{value.Replace(' ', PadChar)}\".";

            if (!s_partCharacters.IsMatch(value))
            {
                string invalid = new string(value.Where(c => c is not (>= 'A' and <= 'Z' or >= '0' and <= '9' or PadChar)).Distinct().ToArray());
                return $"{column} \"{value}\" contains invalid character(s) \"{invalid}\" - use only A-Z, 0-9 and {PadChar}.";
            }

            if (value.Length < length)
                return $"{column} \"{value}\" is {value.Length} characters - must be exactly {length}, pad unused characters with {PadChar}, e.g., \"{value.PadRight(length, PadChar)}\".";

            if (value.Length > length)
                return $"{column} \"{value}\" is {value.Length} characters - must be exactly {length}.";

            return null;
        }

        /// <summary>
        /// Validates a numeric name part, e.g., device ID or nominal voltage.
        /// </summary>
        /// <param name="value">Part value as entered.</param>
        /// <param name="minimum">Minimum value.</param>
        /// <param name="maximum">Maximum value.</param>
        /// <param name="column">Column name for messages.</param>
        /// <param name="number">Parsed value, if valid.</param>
        /// <param name="roundingHint">Optional hint added when value is not a whole number.</param>
        /// <returns>Error message, or <c>null</c> if part is valid.</returns>
        public static string CheckNumberPart(string value, int minimum, int maximum, string column, out int number, string roundingHint = null)
        {
            number = 0;

            if (string.IsNullOrWhiteSpace(value))
                return $"{column} is blank - enter a whole number from {minimum} to {maximum}.";

            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
                return $"{column} \"{value}\" is not a number - enter a whole number from {minimum} to {maximum}.";

            if (parsed != decimal.Truncate(parsed))
                return $"{column} \"{value}\" is not a whole number{(roundingHint is null ? "" : $" - {roundingHint}, e.g., {Math.Round(parsed, MidpointRounding.AwayFromZero):0}")}.";

            if (parsed < minimum || parsed > maximum)
                return $"{column} \"{value}\" is out of range - enter a whole number from {minimum} to {maximum}.";

            number = (int)parsed;
            return null;
        }

        /// <summary>
        /// Validates configured MISO control area.
        /// </summary>
        /// <returns>Error message, or <c>null</c> if control area is valid.</returns>
        public static string CheckControlArea(string controlArea)
        {
            return CheckTextPart(controlArea, ControlAreaLength, "MisoControlArea configuration setting");
        }

        /// <summary>
        /// Builds a full name from parts as the workbook formula does, for cached formula values; validity is not checked.
        /// </summary>
        public static string FormatStationName(MisoConfigRow row)
        {
            if (string.IsNullOrEmpty(row.StnEmsStation))
                return string.Empty;

            return $"{row.StnControlArea}{row.StnEmsStation}{FormatNumber(row.StnDeviceID, "00")}";
        }

        /// <summary>
        /// Builds a full signal name from parts as the workbook formula does, for cached formula values; validity is not checked.
        /// </summary>
        public static string FormatSignalName(MisoConfigRow row)
        {
            if (string.IsNullOrEmpty(row.SigLocation))
                return string.Empty;

            return $"{row.SigLocation}{FormatNumber(row.SigNominalKV, "000")}{row.SigEmsDevice}{row.SigSequence}{row.SigType}";
        }

        /// <summary>
        /// Formats a numeric part value with leading zeros, e.g., 69 as 069, matching Excel TEXT function behavior.
        /// </summary>
        public static string FormatNumber(string value, string format)
        {
            return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number) ? number.ToString(format, CultureInfo.InvariantCulture) : value ?? string.Empty;
        }

        /// <summary>
        /// Generates proxy EMS station name part from source device acronym.
        /// </summary>
        public static string ProxyEmsStation(string deviceAcronym)
        {
            return ToSegment(deviceAcronym, EmsStationLength);
        }

        /// <summary>
        /// Generates proxy EMS device name part from source device acronym.
        /// </summary>
        public static string ProxyEmsDevice(string deviceAcronym)
        {
            return ToSegment(deviceAcronym, EmsDeviceLength);
        }

        /// <summary>
        /// Splits a legacy 16-character station name into control area, EMS station and device ID parts.
        /// </summary>
        public static bool TrySplitStationName(string stationName, out string controlArea, out string emsStation, out string deviceID)
        {
            Match match = s_legacyStationName.Match((stationName ?? string.Empty).Trim().ToUpperInvariant());

            controlArea = match.Success ? match.Groups[1].Value : null;
            emsStation = match.Success ? match.Groups[2].Value : null;
            deviceID = match.Success ? match.Groups[3].Value : null;

            return match.Success;
        }

        /// <summary>
        /// Splits a legacy 16-character signal name into location, nominal kV, EMS device and sequence parts.
        /// </summary>
        public static bool TrySplitSignalName(string signalName, out string location, out string nominalKV, out string emsDevice, out string sequence)
        {
            Match match = s_legacySignalName.Match((signalName ?? string.Empty).Trim().ToUpperInvariant());

            location = match.Success ? match.Groups[1].Value : null;
            nominalKV = match.Success ? match.Groups[2].Value : null;
            emsDevice = match.Success ? match.Groups[3].Value : null;
            sequence = match.Success ? match.Groups[4].Value : null;

            return match.Success;
        }

        /// <summary>
        /// Gets the distinct values of a field across a set of rows, case-insensitive.
        /// </summary>
        internal static string[] DistinctValues(IEnumerable<MisoConfigRow> rows, Func<MisoConfigRow, string> selector)
        {
            return [.. rows.Select(row => selector(row) ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }
}
