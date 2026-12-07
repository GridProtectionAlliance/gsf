//******************************************************************************************************
//  Program.cs - Gbtc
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
using System.Text.RegularExpressions;
using GSF.ComponentModel.DataAnnotations;
using GSF.Console;
using GSF.Data;
using GSF.Identity;
using GSF.IO;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Creates / updates a disabled draft IEEE C37.118 output stream that meets MISO BPM-033 large load PMU
    /// requirements, based on devices selected in an openHistorian device group and a local MISO CSV configuration.
    /// </summary>
    internal static class Program
    {
        private const string DefaultOutputName = "MISO_LL_OUTPUT_DRAFT";
        private const string DefaultGroupName = "MISO_LARGE_LOADS";
        private const string DefaultGroupDescription = "MISO Large Loads";
        private const string DefaultCsvFileName = "MisoLargeLoads.csv";
        private const string DefaultUserID = "AUTOGEN";

        private static int Main()
        {
            Arguments args = new(Environment.CommandLine, true);

            // Pause before exit when started without arguments, e.g., double-clicked from Explorer
            bool pause = Environment.GetCommandLineArgs().Length <= 1 || args.Exists("pause");
            int result;

            try
            {
                result = Execute(args);
            }
            catch (Exception ex)
            {
                WriteLine();
                WriteLine($"ERROR: {ex.Message}", ConsoleColor.Red);
                result = 1;
            }

            if (pause && !Console.IsInputRedirected)
            {
                WriteLine();
                Console.Write("Press any key to exit...");
                Console.ReadKey(true);
                Console.WriteLine();
            }

            return result;
        }

        private static int Execute(Arguments args)
        {
            if (args.Exists("?") || args.Exists("help"))
            {
                ShowUsage();
                return 0;
            }

            string outputName = (args.TryGetValue("output", out string setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultOutputName).Trim().ToUpperInvariant();
            string groupName = (args.TryGetValue("group", out setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultGroupName).Trim().ToUpperInvariant();
            string csvFileName = FilePath.GetAbsolutePath(args.TryGetValue("csv", out setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultCsvFileName);
            bool dryRun = args.Exists("dryrun");

            if (!Regex.IsMatch(outputName, AcronymValidationAttribute.ValidationPattern))
                throw new ArgumentException($"Output stream name \"{outputName}\" is invalid - use only A-Z, 0-9, underscores or dashes.");

            if (!Regex.IsMatch(groupName, AcronymValidationAttribute.ValidationPattern))
                throw new ArgumentException($"Device group name \"{groupName}\" is invalid - use only A-Z, 0-9, underscores or dashes.");

            WriteLine("MISO Large Load Output Stream Tool", ConsoleColor.White);
            WriteLine();

            if (dryRun)
                WriteLine("DRY RUN: no changes will be written to the CSV file or the database.", ConsoleColor.Cyan);

            HostConfiguration host = HostConfiguration.Load();

            WriteLine($"openHistorian config: {host.ConfigFileName}");
            WriteLine($"MISO CSV config:      {csvFileName}");
            WriteLine($"Device group:         {groupName}");
            WriteLine($"Draft output stream:  {outputName}");
            WriteLine();

            using AdoDataConnection connection = new(host.ConnectionString, host.DataProviderString);
            DraftStreamBuilder builder = new(connection, host.NodeID, UserInfo.CurrentUserID ?? DefaultUserID, message => WriteLine(message, message.StartsWith("WARNING") ? ConsoleColor.Yellow : null));

            // Make sure device group used for MISO device selection exists
            (Device group, bool created) = builder.EnsureDeviceGroup(groupName, DefaultGroupDescription, host.CompanyAcronym, dryRun);

            if (created)
            {
                WriteLine(dryRun ?
                    $"Device group \"{groupName}\" does not exist - it would be created." :
                    $"Created device group \"{groupName}\".", ConsoleColor.Green);

                WriteLine();
                WriteLine("Select the large load devices to send to MISO using the openHistorian web interface");
                WriteLine("Device Groups page, e.g., http://localhost:8180/DeviceGroups.cshtml, then run this tool again.");
                return 0;
            }

            List<Device> devices = builder.GetGroupDevices(group);
            ILookup<int, Phasor> phasors = builder.GetPhasors(devices);

            WriteLine($"Device group \"{groupName}\" has {devices.Count:N0} selected device(s){(devices.Count > 0 ? $": {string.Join(", ", devices.Select(device => device.Acronym))}" : ".")}");

            // Merge device group selection into MISO configuration
            List<MisoConfigRow> existingRows = MisoConfigFile.Read(csvFileName);
            bool csvExists = File.Exists(csvFileName);

            if (devices.Count == 0 && existingRows.Count == 0)
            {
                WriteLine();
                WriteLine("No devices selected - select the large load devices to send to MISO using the openHistorian web interface");
                WriteLine("Device Groups page, e.g., http://localhost:8180/DeviceGroups.cshtml, then run this tool again.");
                return 0;
            }

            MisoConfiguration configuration = MisoConfiguration.Merge(existingRows, devices, phasors);

            WriteLine();

            if (configuration.IsModified || !csvExists)
            {
                WriteLine($"MISO CSV configuration changes ({configuration.Changes.Count:N0}):");

                foreach (string change in configuration.Changes)
                    WriteLine($"    {change}");

                if (!dryRun)
                {
                    MisoConfigFile.Write(csvFileName, configuration.Rows);
                    WriteLine($"{(csvExists ? "Updated" : "Created")} MISO CSV configuration file with {configuration.Rows.Count:N0} row(s).", ConsoleColor.Green);
                }
            }
            else
            {
                WriteLine("MISO CSV configuration is current with device group selection.");
            }

            // Validate MISO configuration
            configuration.Validate();

            if (configuration.Warnings.Count > 0)
            {
                WriteLine();

                foreach (string warning in configuration.Warnings)
                    WriteLine($"WARNING: {warning}", ConsoleColor.Yellow);
            }

            if (configuration.Errors.Count > 0)
            {
                WriteLine();

                foreach (string error in configuration.Errors)
                    WriteLine($"ERROR: {error}", ConsoleColor.Red);

                WriteLine();
                WriteLine($"Draft output stream \"{outputName}\" was NOT updated - correct the {configuration.Errors.Count:N0} error(s) in the MISO CSV configuration file and run again.", ConsoleColor.Red);
                return 1;
            }

            WriteLine();

            OutputStream existing = builder.GetOutputStream(outputName);

            // When there is nothing to output, an existing draft is emptied, but a new one is not created
            if (configuration.OutputDevices.Count == 0 && existing is null)
            {
                WriteLine($"No devices to output - draft output stream \"{outputName}\" was not created.", ConsoleColor.Yellow);
                return 0;
            }

            if (dryRun)
            {
                if (existing?.Enabled ?? false)
                    WriteLine($"ERROR: Output stream \"{outputName}\" is enabled - the tool would not update it.", ConsoleColor.Red);
                else
                    WriteLine($"Draft output stream \"{outputName}\" would be {(existing is null ? "created" : "rebuilt")} with:");

                foreach (MisoOutputDevice outputDevice in configuration.OutputDevices)
                    WriteLine($"    {outputDevice.StationName} (ID {outputDevice.IDCode}) <- {outputDevice.Device.Acronym}: {string.Join(", ", outputDevice.Phasors.Select(row => row.MisoSignalName))}");

                return existing?.Enabled ?? false ? 1 : 0;
            }

            OutputStream outputStream = builder.BuildDraftStream(outputName, configuration.OutputDevices);

            WriteLine();
            WriteLine($"Draft output stream \"{outputName}\" updated with {configuration.OutputDevices.Count:N0} device(s) and {configuration.OutputDevices.Sum(device => device.Phasors.Count):N0} phasor(s).", ConsoleColor.Green);

            (int stationNames, int idCodes, int signalNames) = configuration.GetProxyCounts();

            if (stationNames + idCodes + signalNames > 0)
            {
                WriteLine();
                WriteLine("Values that still appear to be tool generated proxies - replace with MISO assigned values in the CSV file as they become known:", ConsoleColor.Yellow);
                WriteLine($"    Station names: {stationNames:N0}, ID codes: {idCodes:N0}, signal names: {signalNames:N0}", ConsoleColor.Yellow);
            }

            WriteLine();
            WriteLine($"Draft output stream \"{outputName}\" is disabled (TCP command channel: {outputStream.CommandChannel}).");
            WriteLine("When ready, rename it (e.g., MISO_LL_OUTPUT_LIVE) then enable and initialize it in openHistorian;");
            WriteLine("running this tool again will create a new draft and will not modify the renamed stream.");

            return 0;
        }

        private static void ShowUsage()
        {
            WriteLine("Creates / updates a disabled draft IEEE C37.118 output stream for MISO large load PMU requirements.");
            WriteLine();
            WriteLine("Usage:");
            WriteLine("    MisoLargeLoadStream [-output=NAME] [-csv=FILE] [-group=NAME] [-dryrun] [-pause]");
            WriteLine();
            WriteLine($"    -output    Draft output stream name, defaults to {DefaultOutputName}");
            WriteLine($"    -csv       MISO CSV configuration file, defaults to {DefaultCsvFileName} in tool folder");
            WriteLine($"    -group     Device group used to select devices, defaults to {DefaultGroupName}");
            WriteLine("    -dryrun    Report changes without writing CSV file or database");
            WriteLine("    -pause     Wait for a key press before exiting (automatic when run without arguments)");
        }

        private static void WriteLine(string message = "", ConsoleColor? color = null)
        {
            if (color is null)
            {
                Console.WriteLine(message);
                return;
            }

            ConsoleColor originalColor = Console.ForegroundColor;
            Console.ForegroundColor = color.Value;
            Console.WriteLine(message);
            Console.ForegroundColor = originalColor;
        }
    }
}
