//******************************************************************************************************
//  HostConfiguration.cs - Gbtc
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
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GSF.Configuration;
using Microsoft.Win32;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Locates an installed GPA host application, e.g., openHistorian, openPDC or SIEGate, and loads its database settings.
    /// </summary>
    /// <remarks>
    /// Host applications follow the same conventions: install path in registry value
    /// <c>HKEY_LOCAL_MACHINE\SOFTWARE\Grid Protection Alliance\{host}\InstallPath</c>, service and configuration file
    /// named after the host, i.e., <c>{host}.exe.config</c>, and a <c>{host}Console.exe</c> remote console.
    /// </remarks>
    public sealed class HostConfiguration
    {
        private const string RegistryKeyBasePath = @"SOFTWARE\Grid Protection Alliance";
        private const string RegistryValueName = "InstallPath";

        private HostConfiguration(string name, string installPath, string configFileName, Guid nodeID, string connectionString, string dataProviderString, string companyAcronym, string webHostURL)
        {
            Name = name;
            InstallPath = installPath;
            ConfigFileName = configFileName;
            NodeID = nodeID;
            ConnectionString = connectionString;
            DataProviderString = dataProviderString;
            CompanyAcronym = companyAcronym;
            WebHostURL = webHostURL;
        }

        /// <summary>
        /// Gets the host application name, e.g., openHistorian, as registered - also its service name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the host application installation path.
        /// </summary>
        public string InstallPath { get; }

        /// <summary>
        /// Gets the full path to the host application configuration file.
        /// </summary>
        public string ConfigFileName { get; }

        /// <summary>
        /// Gets the node ID of the host application.
        /// </summary>
        public Guid NodeID { get; }

        /// <summary>
        /// Gets the configuration database connection string.
        /// </summary>
        public string ConnectionString { get; }

        /// <summary>
        /// Gets the configuration database data provider string.
        /// </summary>
        public string DataProviderString { get; }

        /// <summary>
        /// Gets the company acronym defined for the host, if any.
        /// </summary>
        public string CompanyAcronym { get; }

        /// <summary>
        /// Gets the host application web hosting URL, e.g., http://+:8180, if any.
        /// </summary>
        public string WebHostURL { get; }

        /// <summary>
        /// Gets the file name of the host application remote console, e.g., openHistorianConsole.exe.
        /// </summary>
        public string ConsoleExecutableName => $"{Name}Console.exe";

        /// <summary>
        /// Gets the full path to the host application remote console.
        /// </summary>
        public string ConsoleExecutablePath => Path.Combine(InstallPath, ConsoleExecutableName);

        /// <summary>
        /// Gets the local URL of the host application web interface Device Groups page, if host has a web interface.
        /// </summary>
        public string DeviceGroupsPageURL
        {
            get
            {
                if (string.IsNullOrWhiteSpace(WebHostURL))
                    return null;

                // Wildcard bindings, e.g., http://+:8180 or http://*:8180, are reached locally through localhost
                string baseURL = Regex.Replace(WebHostURL.Trim(), @"^(\w+://)[+*](?=[:/]|$)", "$1localhost").TrimEnd('/');
                return $"{baseURL}/DeviceGroups.cshtml";
            }
        }

        /// <summary>
        /// Locates host application installation via registry and loads needed settings from its configuration file.
        /// </summary>
        /// <param name="hostApplication">Host application name, e.g., openHistorian, openPDC or SIEGate.</param>
        /// <exception cref="InvalidOperationException">Host application is not properly installed.</exception>
        public static HostConfiguration Load(string hostApplication)
        {
            (string name, string installPath) = GetInstallPath(hostApplication);

            if (string.IsNullOrWhiteSpace(installPath))
                throw new InvalidOperationException($"{hostApplication} is not properly installed: registry value \"HKEY_LOCAL_MACHINE\\{RegistryKeyBasePath}\\{hostApplication}\\{RegistryValueName}\" was not found.");

            string executableName = Path.Combine(installPath, $"{name}.exe");
            string configFileName = $"{executableName}.config";

            // Configuration file is opened through its executable, so both must exist
            if (!File.Exists(executableName))
                throw new InvalidOperationException($"{name} is not properly installed: host executable \"{executableName}\" was not found.");

            if (!File.Exists(configFileName))
                throw new InvalidOperationException($"{name} is not properly installed: configuration file \"{configFileName}\" was not found.");

            // GSF configuration file API handles encrypted and environment based values
            CategorizedSettingsElementCollection systemSettings = ConfigurationFile.Open(configFileName).Settings["systemSettings"];

            string nodeIDSetting = systemSettings["NodeID"]?.Value;
            string connectionString = systemSettings["ConnectionString"]?.Value;
            string dataProviderString = systemSettings["DataProviderString"]?.Value;
            string companyAcronym = systemSettings["CompanyAcronym"]?.Value;
            string webHostURL = systemSettings["WebHostURL"]?.Value;

            if (!Guid.TryParse(nodeIDSetting, out Guid nodeID))
                throw new InvalidOperationException($"Failed to read valid \"NodeID\" from {name} configuration file \"{configFileName}\".");

            if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(dataProviderString))
                throw new InvalidOperationException($"Failed to read database settings from {name} configuration file \"{configFileName}\".");

            return new HostConfiguration(name, installPath, configFileName, nodeID, connectionString, dataProviderString, companyAcronym, webHostURL);
        }

        // Returns host name as registered, so casing matches installed file names, e.g., "openpdc" -> "openPDC"
        private static (string name, string installPath) GetInstallPath(string hostApplication)
        {
            // Check 64-bit registry view first, then 32-bit view
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using RegistryKey gpaKey = baseKey.OpenSubKey(RegistryKeyBasePath);
                string name = gpaKey?.GetSubKeyNames().FirstOrDefault(subKeyName => string.Equals(subKeyName, hostApplication, StringComparison.OrdinalIgnoreCase));

                if (name is null)
                    continue;

                using RegistryKey key = gpaKey.OpenSubKey(name);

                if (key?.GetValue(RegistryValueName) is string installPath && !string.IsNullOrWhiteSpace(installPath))
                    return (name, installPath.Trim());
            }

            return (hostApplication, null);
        }
    }
}
