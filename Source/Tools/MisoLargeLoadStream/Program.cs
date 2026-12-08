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
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GSF;
using GSF.ComponentModel.DataAnnotations;
using GSF.Configuration;
using GSF.Console;
using GSF.Data;
using GSF.Identity;
using GSF.IO;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Creates / updates a disabled draft IEEE C37.118 output stream that meets MISO BPM-033 large load PMU
    /// requirements, based on devices selected in a host application device group, e.g., in openHistorian, openPDC or SIEGate,
    /// and a local MISO configuration workbook.
    /// </summary>
    internal static class Program
    {
        private const string DefaultHostApplication = "openHistorian";
        private const string DefaultOutputName = "MISO_LLOUT_DRAFT";
        private const string DraftSuffix = "_DRAFT";
        private const string LiveSuffix = "_LIVE";
        private const string ArchiveSuffix = "_ARCHIVE";
        private const string DefaultGroupName = "MISO_LARGE_LOADS";
        private const string DefaultGroupDescription = "MISO Large Loads";
        private const string DefaultConfigFileName = "MisoLargeLoads.xlsx";
        private const string SettingsCategory = "applicationSettings";
        private const string ControlAreaSetting = "MisoControlArea";
        private const string FramesPerSecondSetting = "DraftFramesPerSecond";
        private const string CommandChannelSetting = "DraftCommandChannel";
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

            string hostApplication = (args.TryGetValue("host", out string setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultHostApplication).Trim();
            string outputName = (args.TryGetValue("output", out setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultOutputName).Trim().ToUpperInvariant();
            string groupName = (args.TryGetValue("group", out setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultGroupName).Trim().ToUpperInvariant();
            string configFileName = FilePath.GetAbsolutePath(args.TryGetValue("config", out setting) && !string.IsNullOrWhiteSpace(setting) ? setting : DefaultConfigFileName);
            bool dryRun = args.Exists("dryrun");
            bool publish = args.Exists("publish");

            // Host name is used in registry key, file and service names, so it is a simple name, not a path
            if (!Regex.IsMatch(hostApplication, @"^[A-Za-z][A-Za-z0-9_.-]*$"))
                throw new ArgumentException($"Host application \"{hostApplication}\" is invalid - use the host application name, e.g., openHistorian, openPDC or SIEGate.");

            if (!Regex.IsMatch(outputName, AcronymValidationAttribute.ValidationPattern))
                throw new ArgumentException($"Output stream name \"{outputName}\" is invalid - use only A-Z, 0-9, underscores or dashes.");

            if (!Regex.IsMatch(groupName, AcronymValidationAttribute.ValidationPattern))
                throw new ArgumentException($"Device group name \"{groupName}\" is invalid - use only A-Z, 0-9, underscores or dashes.");

            if (!string.Equals(Path.GetExtension(configFileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"MISO configuration file \"{configFileName}\" must be an Excel .xlsx workbook.");

            // Tool settings: default control area for new devices, and draft output stream frame rate and TCP command channel
            (string controlArea, int framesPerSecond, string commandChannel) = LoadSettings();

            // Published names derive from draft name, e.g., MISO_LLOUT_DRAFT -> MISO_LLOUT_LIVE -> MISO_LLOUT_ARCHIVE_yyyyMMdd_HHmmss
            string baseName = outputName.EndsWith(DraftSuffix, StringComparison.Ordinal) && outputName.Length > DraftSuffix.Length ? outputName.Substring(0, outputName.Length - DraftSuffix.Length) : outputName;
            string liveName = $"{baseName}{LiveSuffix}";
            string archiveBaseName = $"{baseName}{ArchiveSuffix}";

            WriteLine("MISO Large Load Output Stream Tool", ConsoleColor.White);
            WriteLine();

            if (dryRun)
                WriteLine($"DRY RUN: no changes will be written to {(publish ? "the database" : "the MISO workbook or the database")}.", ConsoleColor.Cyan);

            HostConfiguration host = HostConfiguration.Load(hostApplication);

            WriteLine($"Host application:     {host.Name}");
            WriteLine($"Host config:          {host.ConfigFileName}");

            if (!publish)
            {
                WriteLine($"MISO workbook:        {configFileName}");
                WriteLine($"Default control area: {controlArea}");
                WriteLine($"Device group:         {groupName}");
            }

            WriteLine($"Draft output stream:  {outputName}");

            if (!publish)
            {
                WriteLine($"Draft frame rate:     {framesPerSecond} fps");
                WriteLine($"Draft TCP channel:    {(commandChannel.Length > 0 ? commandChannel : "(kept from existing draft or live stream)")}");
            }

            WriteLine($"Live output stream:   {liveName}");
            WriteLine();

            if (!publish && framesPerSecond != DraftStreamBuilder.DefaultFramesPerSecond)
            {
                WriteLine($"WARNING: \"{FramesPerSecondSetting}\" is {framesPerSecond} fps - MISO BPM-033 requires {DraftStreamBuilder.DefaultFramesPerSecond} fps.", ConsoleColor.Yellow);
                WriteLine();
            }

            using AdoDataConnection connection = new(host.ConnectionString, host.DataProviderString);

            DraftStreamBuilder builder = new(connection, host.NodeID, UserInfo.CurrentUserID ?? DefaultUserID, message => WriteLine(message, message.StartsWith("WARNING") ? ConsoleColor.Yellow : null))
            {
                FramesPerSecond = framesPerSecond,
                CommandChannel = commandChannel
            };

            // Publish existing draft as-is, i.e., what was last generated and reviewed, without rebuilding it
            if (publish)
                return Publish(builder, host, outputName, liveName, archiveBaseName, dryRun);

            // Make sure device group used for MISO device selection exists
            (Device group, bool created) = builder.EnsureDeviceGroup(groupName, DefaultGroupDescription, host.CompanyAcronym, dryRun);

            if (created)
            {
                WriteLine(dryRun ?
                    $"Device group \"{groupName}\" does not exist - it would be created." :
                    $"Created device group \"{groupName}\".", ConsoleColor.Green);

                WriteLine();
                WriteSelectDevicesHint(host, "Select");
                return 0;
            }

            List<Device> devices = builder.GetGroupDevices(group);
            ILookup<int, Phasor> phasors = builder.GetPhasors(devices);

            WriteLine($"Device group \"{groupName}\" has {devices.Count:N0} selected device(s){(devices.Count > 0 ? $": {string.Join(", ", devices.Select(device => device.Acronym))}" : ".")}");

            // Merge device group selection into MISO configuration workbook
            bool workbookExists = File.Exists(configFileName);
            List<MisoConfigRow> existingRows = MisoWorkbook.Read(configFileName, out bool layoutCurrent);

            if (devices.Count == 0 && existingRows.Count == 0)
            {
                WriteLine();
                WriteSelectDevicesHint(host, "No devices selected - select");
                return 0;
            }

            MisoConfiguration configuration = MisoConfiguration.Merge(existingRows, devices, phasors, builder.GetMeasurementSignalTypes(devices), controlArea);

            WriteLine();

            if (configuration.IsModified || !workbookExists || !layoutCurrent)
            {
                if (configuration.IsModified || !workbookExists)
                {
                    WriteLine($"MISO workbook changes ({configuration.Changes.Count:N0}):");

                    foreach (string change in configuration.Changes)
                        WriteLine($"    {change}");
                }

                // Workbooks from earlier tool versions, or with device rows no longer following each device's first row, are rewritten
                // so columns, protection, validation and formulas match this version
                if (workbookExists && !layoutCurrent)
                    WriteLine("MISO workbook layout is out of date - updating layout, values are kept.");

                if (!dryRun)
                {
                    MisoWorkbook.Write(configFileName, configuration.Rows, host.Name);
                    WriteLine($"{(workbookExists ? "Updated" : "Created")} MISO workbook with {configuration.Rows.Count:N0} row(s).", ConsoleColor.Green);
                }
            }
            else
            {
                WriteLine("MISO workbook is current with device group selection.");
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
                WriteLine($"Draft output stream \"{outputName}\" was NOT updated - correct the {configuration.Errors.Count:N0} error(s) in the MISO workbook and run again.", ConsoleColor.Red);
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
                    WriteLine($"    {outputDevice.StationName} (ID {outputDevice.IDCode}) <- {outputDevice.Device.Acronym}: {string.Join(", ", outputDevice.Phasors.Select(row => row.SignalName))}");

                return existing?.Enabled ?? false ? 1 : 0;
            }

            // A newly created draft inherits stream level settings from current live stream, if any
            OutputStream outputStream = builder.BuildDraftStream(outputName, configuration.OutputDevices, builder.GetOutputStream(liveName));

            WriteLine();
            WriteLine($"Draft output stream \"{outputName}\" updated with {configuration.OutputDevices.Count:N0} device(s) and {configuration.OutputDevices.Sum(device => device.Phasors.Count):N0} phasor(s).", ConsoleColor.Green);

            (int stationNames, int idCodes, int signalNames) = configuration.GetProxyCounts();

            if (stationNames + idCodes + signalNames > 0)
            {
                WriteLine();
                WriteLine("Values that still appear to be tool generated proxies - replace with MISO assigned values in the MISO workbook as they become known:", ConsoleColor.Yellow);
                WriteLine($"    EMS station names: {stationNames:N0}, ID codes: {idCodes:N0}, EMS device names: {signalNames:N0}", ConsoleColor.Yellow);
            }

            WriteLine();
            WriteLine($"Draft output stream \"{outputName}\" is disabled (TCP command channel: {outputStream.CommandChannel}).");
            WriteLine($"When ready, run this tool with -publish to make it the live output stream \"{liveName}\";");
            WriteLine("any existing live output stream will be archived and disabled.");

            return 0;
        }

        private static int Publish(DraftStreamBuilder builder, HostConfiguration host, string draftName, string liveName, string archiveBaseName, bool dryRun)
        {
            OutputStream draft = builder.GetOutputStream(draftName);

            if (draft is null)
            {
                WriteLine($"ERROR: Draft output stream \"{draftName}\" does not exist - run this tool without -publish to create it.", ConsoleColor.Red);
                return 1;
            }

            if (draft.Enabled)
            {
                WriteLine($"ERROR: Draft output stream \"{draftName}\" is enabled - disable it, then run again.", ConsoleColor.Red);
                return 1;
            }

            (int draftDevices, int draftPhasors) = builder.GetOutputStreamContentCounts(draft.ID);

            if (draftDevices == 0)
            {
                WriteLine($"ERROR: Draft output stream \"{draftName}\" has no devices - nothing to publish.", ConsoleColor.Red);
                return 1;
            }

            OutputStream live = builder.GetOutputStream(liveName);
            string archiveName = null;

            WriteLine("Publish steps:", ConsoleColor.White);

            if (live is null)
            {
                WriteLine($"    1) No existing live output stream \"{liveName}\" - nothing to archive.");
            }
            else
            {
                (int liveDevices, int livePhasors) = builder.GetOutputStreamContentCounts(live.ID);
                archiveName = builder.GetUniqueOutputStreamAcronym($"{archiveBaseName}_{DateTime.Now:yyyyMMdd_HHmmss}");

                WriteLine($"    1) Archive live output stream \"{liveName}\" ({(live.Enabled ? "enabled" : "disabled")}, {liveDevices:N0} device(s), {livePhasors:N0} phasor(s)):");
                WriteLine($"       rename to \"{archiveName}\" and disable");
            }

            WriteLine($"    2) Publish draft output stream \"{draftName}\" ({draftDevices:N0} device(s), {draftPhasors:N0} phasor(s), TCP command channel: {draft.CommandChannel}):");
            WriteLine($"       rename to \"{liveName}\" and enable");
            WriteLine($"    3) Initialize \"{liveName}\" in {host.Name}");

            // A changed listening port would break the MISO connection, e.g., firewall rules
            if (live is not null && !string.Equals(NormalizeSettings(live.CommandChannel), NormalizeSettings(draft.CommandChannel), StringComparison.OrdinalIgnoreCase))
            {
                WriteLine();
                WriteLine($"WARNING: TCP command channel changes from \"{live.CommandChannel}\" to \"{draft.CommandChannel}\" - make sure MISO can connect to the new endpoint.", ConsoleColor.Yellow);
            }

            WriteLine();

            if (dryRun)
            {
                WriteLine("DRY RUN: nothing was published.", ConsoleColor.Cyan);
                return 0;
            }

            if (!Confirm($"Are you sure you want to publish \"{draftName}\" as the live MISO output stream \"{liveName}\"? [y/N] "))
            {
                WriteLine("Publish canceled - no changes were made.", ConsoleColor.Yellow);
                return 1;
            }

            WriteLine();

            builder.PublishDraftStream(draft, liveName, live, archiveName);

            if (archiveName is not null)
                WriteLine($"Archived previous live output stream as \"{archiveName}\" (disabled).", ConsoleColor.Green);

            WriteLine($"Published draft output stream \"{draftName}\" as \"{liveName}\" (enabled).", ConsoleColor.Green);
            WriteLine();

            // Runtime ID is stable across rename and, unlike the acronym, cannot match the archived adapter
            // that the service is still running under the live name
            int? runtimeID = builder.GetOutputStreamRuntimeID(draft.ID);
            bool initialized = false;

            if (runtimeID is null)
                WriteLine($"WARNING: Failed to find runtime ID for \"{liveName}\" - skipped adapter initialization.", ConsoleColor.Yellow);
            else
                initialized = ServiceConsole.InitializeAdapter(host.ConsoleExecutablePath, host.Name, runtimeID.Value, liveName, WriteLine);

            WriteLine();

            if (initialized)
            {
                WriteLine($"Live output stream \"{liveName}\" was initialized in {host.Name}.", ConsoleColor.Green);
            }
            else
            {
                WriteLine($"WARNING: Initialization of \"{liveName}\" was not confirmed. The database changes are published; to apply them", ConsoleColor.Yellow);
                WriteLine($"         now, run \"Initialize {runtimeID?.ToString() ?? liveName}\" in {host.ConsoleExecutableName}, or restart the {host.Name} service.", ConsoleColor.Yellow);
            }

            WriteLine();
            WriteLine($"Run this tool again without -publish to create a new draft for future changes - it will copy stream settings from \"{liveName}\".");

            return 0;
        }

        private static string NormalizeSettings(string settings)
        {
            return (settings ?? string.Empty).ParseKeyValuePairs().JoinKeyValuePairs();
        }

        private static bool Confirm(string prompt)
        {
            Console.Write(prompt);
            string response = Console.ReadLine()?.Trim();
            return string.Equals(response, "Y", StringComparison.OrdinalIgnoreCase) || string.Equals(response, "YES", StringComparison.OrdinalIgnoreCase);
        }

        private static void WriteSelectDevicesHint(HostConfiguration host, string prefix)
        {
            string pageURL = host.DeviceGroupsPageURL;

            WriteLine($"{prefix} the large load devices to send to MISO using the {host.Name} web interface Device Groups page{(pageURL is null ? "," : $", e.g., {pageURL},")}");
            WriteLine("then run this tool again.");
        }

        private static void ShowUsage()
        {
            WriteLine("Creates / updates a disabled draft IEEE C37.118 output stream for MISO large load PMU requirements.");
            WriteLine();
            WriteLine("Usage:");
            WriteLine("    MisoLargeLoadStream [-host=NAME] [-output=NAME] [-config=FILE] [-group=NAME] [-dryrun] [-pause]");
            WriteLine("    MisoLargeLoadStream -publish [-host=NAME] [-output=NAME] [-dryrun] [-pause]");
            WriteLine();
            WriteLine($"    -host      Host application, e.g., openHistorian, openPDC or SIEGate, defaults to {DefaultHostApplication}");
            WriteLine($"    -output    Draft output stream name, defaults to {DefaultOutputName}");
            WriteLine($"    -config    MISO configuration workbook (.xlsx), defaults to {DefaultConfigFileName} in tool folder");
            WriteLine($"    -group     Device group used to select devices, defaults to {DefaultGroupName}");
            WriteLine( "    -publish   After confirmation, publishes existing draft as-is: renames any live output stream (draft name with");
            WriteLine($"               \"{LiveSuffix}\" in place of \"{DraftSuffix}\") to a dated \"{ArchiveSuffix}\" name and disables it, then renames the");
            WriteLine( "               draft to the live name, enables it and initializes it in the host application");
            WriteLine( "    -dryrun    Report changes without writing workbook or database");
            WriteLine( "    -pause     Wait for a key press before exiting (automatic when run without arguments)");
            WriteLine();
            WriteLine($"Station name characters 1-4 (StnControlArea) default to the \"{ControlAreaSetting}\" setting in MisoLargeLoadStream.exe.config,");
            WriteLine($"itself defaulting to {MisoNaming.DefaultControlArea}; change StnControlArea in the workbook for a device in a different control area.");
            WriteLine();
            WriteLine($"Draft frame rate and TCP command channel come from the \"{FramesPerSecondSetting}\" (default {DraftStreamBuilder.DefaultFramesPerSecond}) and");
            WriteLine($"\"{CommandChannelSetting}\" (default \"{DraftStreamBuilder.DefaultCommandChannel}\") settings, applied to the draft on every run.");
        }

        // Loads tool settings from categorized settings in MisoLargeLoadStream.exe.config, using defaults for missing settings
        private static (string controlArea, int framesPerSecond, string commandChannel) LoadSettings()
        {
            ConfigurationFile configFile = ConfigurationFile.Current;
            CategorizedSettingsElementCollection settings = configFile.Settings[SettingsCategory];
            string configFileName = configFile.Configuration.FilePath;

            settings.Add(ControlAreaSetting, MisoNaming.DefaultControlArea, "Default MISO PMU station name characters 1-4 for new devices, i.e., MISO EMS model control area: exactly 4 characters using A-Z, 0-9 and underscores, e.g., MISO or EES_ (BPM-033 8.9.1). Can be changed per device in the MISO workbook.", false, SettingScope.Application);
            settings.Add(FramesPerSecondSetting, DraftStreamBuilder.DefaultFramesPerSecond, "Draft output stream frame rate, applied on every run. MISO BPM-033 requires 60 frames per second.", false, SettingScope.Application);
            settings.Add(CommandChannelSetting, DraftStreamBuilder.DefaultCommandChannel, "Draft output stream TCP command channel, applied on every run, e.g., to change the TCP port MISO connects to; data is published over this channel. Must include port; interface=0.0.0.0 listens on all IPv4 interfaces. Leave empty to keep the command channel of an existing draft, or copy it from the live stream.", false, SettingScope.Application);

            // Station name characters 1-4, MISO EMS model control area, e.g., MISO or EES_
            string controlArea = settings[ControlAreaSetting].Value.Trim().ToUpperInvariant();
            string controlAreaError = MisoNaming.CheckControlArea(controlArea);

            if (controlAreaError is not null)
                throw new ConfigurationErrorsException($"{controlAreaError} Correct the \"{ControlAreaSetting}\" setting in \"{configFileName}\".");

            string setting = settings[FramesPerSecondSetting].Value.Trim();

            if (!int.TryParse(setting, NumberStyles.Integer, CultureInfo.InvariantCulture, out int framesPerSecond) || framesPerSecond < 1 || framesPerSecond > 240)
                throw new ConfigurationErrorsException($"\"{FramesPerSecondSetting}\" setting \"{setting}\" is not a whole number from 1 to 240. Correct it in \"{configFileName}\".");

            // Empty command channel means existing draft, or live, command channel is kept
            string commandChannel = settings[CommandChannelSetting].Value.Trim();

            if (commandChannel.Length > 0)
            {
                Dictionary<string, string> channelSettings = commandChannel.ParseKeyValuePairs();

                if (!channelSettings.TryGetValue("port", out string port) || !ushort.TryParse(port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort portNumber) || portNumber < 1)
                    throw new ConfigurationErrorsException($"\"{CommandChannelSetting}\" setting \"{commandChannel}\" must define a TCP port from 1 to 65535, e.g., \"{DraftStreamBuilder.DefaultCommandChannel}\". Correct it in \"{configFileName}\".");
            }

            return (controlArea, framesPerSecond, commandChannel);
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
