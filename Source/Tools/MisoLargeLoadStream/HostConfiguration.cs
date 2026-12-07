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
using GSF.Configuration;
using Microsoft.Win32;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Locates the installed openHistorian host application and loads its database settings.
    /// </summary>
    public sealed class HostConfiguration
    {
        private const string RegistryKeyPath = @"SOFTWARE\Grid Protection Alliance\openHistorian";
        private const string RegistryValueName = "InstallPath";
        private const string HostExecutableName = "openHistorian.exe";

        private HostConfiguration(string installPath, string configFileName, Guid nodeID, string connectionString, string dataProviderString, string companyAcronym)
        {
            InstallPath = installPath;
            ConfigFileName = configFileName;
            NodeID = nodeID;
            ConnectionString = connectionString;
            DataProviderString = dataProviderString;
            CompanyAcronym = companyAcronym;
        }

        /// <summary>
        /// Gets the openHistorian installation path.
        /// </summary>
        public string InstallPath { get; }

        /// <summary>
        /// Gets the full path to the openHistorian host configuration file.
        /// </summary>
        public string ConfigFileName { get; }

        /// <summary>
        /// Gets the node ID of the openHistorian host.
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
        /// Locates openHistorian installation via registry and loads needed settings from its configuration file.
        /// </summary>
        /// <exception cref="InvalidOperationException">openHistorian is not properly installed.</exception>
        public static HostConfiguration Load()
        {
            string installPath = GetInstallPath();

            if (string.IsNullOrWhiteSpace(installPath))
                throw new InvalidOperationException($"openHistorian is not properly installed: registry value \"HKEY_LOCAL_MACHINE\\{RegistryKeyPath}\\{RegistryValueName}\" was not found.");

            string executableName = Path.Combine(installPath, HostExecutableName);
            string configFileName = $"{executableName}.config";

            if (!File.Exists(configFileName))
                throw new InvalidOperationException($"openHistorian is not properly installed: configuration file \"{configFileName}\" was not found.");

            // GSF configuration file API handles encrypted and environment based values
            CategorizedSettingsElementCollection systemSettings = ConfigurationFile.Open(configFileName).Settings["systemSettings"];

            string nodeIDSetting = systemSettings["NodeID"]?.Value;
            string connectionString = systemSettings["ConnectionString"]?.Value;
            string dataProviderString = systemSettings["DataProviderString"]?.Value;
            string companyAcronym = systemSettings["CompanyAcronym"]?.Value;

            if (!Guid.TryParse(nodeIDSetting, out Guid nodeID))
                throw new InvalidOperationException($"Failed to read valid \"NodeID\" from openHistorian configuration file \"{configFileName}\".");

            if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(dataProviderString))
                throw new InvalidOperationException($"Failed to read database settings from openHistorian configuration file \"{configFileName}\".");

            return new HostConfiguration(installPath, configFileName, nodeID, connectionString, dataProviderString, companyAcronym);
        }

        private static string GetInstallPath()
        {
            // Check 64-bit registry view first, then 32-bit view
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using RegistryKey key = baseKey.OpenSubKey(RegistryKeyPath);

                if (key?.GetValue(RegistryValueName) is string installPath && !string.IsNullOrWhiteSpace(installPath))
                    return installPath.Trim();
            }

            return null;
        }
    }
}
