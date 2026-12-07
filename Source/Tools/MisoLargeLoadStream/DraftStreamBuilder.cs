//******************************************************************************************************
//  DraftStreamBuilder.cs - Gbtc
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
using System.Data;
using System.Linq;
using GSF;
using GSF.Data;
using GSF.Data.Model;
using MisoLargeLoadStream.Model;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Database operations for the MISO device group and draft IEEE C37.118 output stream.
    /// </summary>
    public sealed class DraftStreamBuilder
    {
        /// <summary>Access ID that identifies a device record as a device group.</summary>
        public const int DeviceGroupAccessID = -99999;

        /// <summary>Default TCP port for draft output stream.</summary>
        public const int DefaultTcpPort = 4712;

        private const int FramesPerSecond = 60;     // MISO required reporting rate
        private const int IeeeC37_118Type = 0;      // OutputStream.Type for IEEE C37.118
        private const double DefaultLagTime = 0.5D;
        private const double DefaultLeadTime = 5.0D;

        // 1 ms sorting resolution (PhasorDataConcentratorBase default). The 330000 tick (33 ms) database default is
        // 30 fps slack, which at 60 fps drops frames when timestamps are aligned instead of rounded. Unused while
        // RoundToNearestTimestamp is enabled, but keeps 60 fps output intact if someone turns rounding off.
        private const int DefaultTimeResolution = 10000;

        private readonly AdoDataConnection m_connection;
        private readonly Guid m_nodeID;
        private readonly string m_userID;
        private readonly Action<string> m_log;
        private int? m_virtualProtocolID;

        /// <summary>
        /// Creates a new <see cref="DraftStreamBuilder"/>.
        /// </summary>
        public DraftStreamBuilder(AdoDataConnection connection, Guid nodeID, string userID, Action<string> log)
        {
            m_connection = connection;
            m_nodeID = nodeID;
            m_userID = userID;
            m_log = log;
        }

        private int VirtualProtocolID
        {
            get { return m_virtualProtocolID ??= m_connection.ExecuteScalar<int?>("SELECT ID FROM Protocol WHERE Acronym = {0}", "VirtualInput") ?? throw new InvalidOperationException("Failed to find \"VirtualInput\" protocol in configuration database - cannot manage device groups."); }
        }

        /// <summary>
        /// Gets the MISO device group, creating it if it does not exist.
        /// </summary>
        /// <param name="acronym">Device group acronym.</param>
        /// <param name="name">Device group name.</param>
        /// <param name="companyAcronym">Host company acronym, if any.</param>
        /// <param name="dryRun">Flag that determines if database should not be modified.</param>
        /// <returns>Tuple of device group, or <c>null</c> during dry run if group does not exist, and flag that indicates if group was created.</returns>
        public (Device group, bool created) EnsureDeviceGroup(string acronym, string name, string companyAcronym, bool dryRun)
        {
            TableOperations<Device> deviceTable = new(m_connection);
            Device group = deviceTable.QueryRecordWhere("NodeID = {0} AND Acronym = {1}", m_nodeID, acronym);

            if (group is not null)
            {
                if (group.ProtocolID != VirtualProtocolID || group.AccessID != DeviceGroupAccessID)
                    throw new InvalidOperationException($"A device with acronym \"{acronym}\" already exists in the configuration database but it is not a device group.");

                return (group, false);
            }

            if (dryRun)
                return (null, true);

            int? companyID = string.IsNullOrWhiteSpace(companyAcronym) ? null :
                m_connection.ExecuteScalar<int?>("SELECT ID FROM Company WHERE Acronym = {0}", companyAcronym);

            // Field values match those used by device group web page in openHistorian
            group = new Device
            {
                NodeID = m_nodeID,
                UniqueID = Guid.NewGuid(),
                Acronym = acronym,
                Name = name,
                CompanyID = companyID,
                AccessID = DeviceGroupAccessID,
                ProtocolID = VirtualProtocolID,
                InterconnectionID = 1,
                ConnectionString = "deviceIDs=",
                FramesPerSecond = 30,
                DataLossInterval = 5.0D,
                AllowedParsingExceptions = 10,
                ParsingExceptionWindow = 5.0D,
                DelayedConnectionInterval = 5.0D,
                AllowUseOfCachedConfiguration = true,
                AutoStartDataParsingSequence = true,
                MeasurementReportingInterval = 100000,
                Enabled = true,
                CreatedOn = DateTime.UtcNow,
                CreatedBy = m_userID,
                UpdatedOn = DateTime.UtcNow,
                UpdatedBy = m_userID
            };

            deviceTable.AddNewRecord(group);

            return (deviceTable.QueryRecordWhere("NodeID = {0} AND Acronym = {1}", m_nodeID, acronym) ??
                throw new InvalidOperationException($"Failed to lookup newly created device group \"{acronym}\"."), true);
        }

        /// <summary>
        /// Gets the devices selected in the device group.
        /// </summary>
        public List<Device> GetGroupDevices(Device group)
        {
            List<Device> devices = [];

            if (group is null)
                return devices;

            Dictionary<string, string> settings = (group.ConnectionString ?? string.Empty).ParseKeyValuePairs();

            if (!settings.TryGetValue("deviceIDs", out string deviceIDs) || string.IsNullOrWhiteSpace(deviceIDs))
                return devices;

            TableOperations<Device> deviceTable = new(m_connection);

            foreach (string value in deviceIDs.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()).Distinct())
            {
                if (!int.TryParse(value, out int deviceID))
                {
                    m_log($"WARNING: Device group \"{group.Acronym}\" contains invalid device ID \"{value}\" - skipped.");
                    continue;
                }

                Device device = deviceTable.QueryRecordWhere("NodeID = {0} AND ID = {1}", m_nodeID, deviceID);

                if (device is null)
                {
                    m_log($"WARNING: Device group \"{group.Acronym}\" references device ID {deviceID} which no longer exists - skipped.");
                    continue;
                }

                if (device.AccessID == DeviceGroupAccessID && device.ProtocolID == VirtualProtocolID)
                {
                    m_log($"WARNING: Device group \"{group.Acronym}\" contains another device group \"{device.Acronym}\" - skipped.");
                    continue;
                }

                // UI should prevent this, but we check anyway
                if (device.IsConcentrator)
                {
                    m_log($"WARNING: Device group \"{group.Acronym}\" contains concentrator \"{device.Acronym}\" - only stand-alone devices are supported, skipped.");
                    continue;
                }

                devices.Add(device);
            }

            return [.. devices.OrderBy(device => device.Acronym, StringComparer.OrdinalIgnoreCase)];
        }

        /// <summary>
        /// Gets phasors defined for devices, keyed by device ID, ordered by source index.
        /// </summary>
        public ILookup<int, Phasor> GetPhasors(IEnumerable<Device> devices)
        {
            TableOperations<Phasor> phasorTable = new(m_connection);

            return devices
                .SelectMany(device => phasorTable.QueryRecordsWhere("DeviceID = {0}", device.ID))
                .OrderBy(phasor => phasor.SourceIndex)
                .ToLookup(phasor => phasor.DeviceID);
        }

        /// <summary>
        /// Gets existing output stream with specified acronym, if any.
        /// </summary>
        public OutputStream GetOutputStream(string acronym)
        {
            return new TableOperations<OutputStream>(m_connection).QueryRecordWhere("NodeID = {0} AND Acronym = {1}", m_nodeID, acronym);
        }

        /// <summary>
        /// Creates or updates the draft output stream, rebuilding all of its devices, phasors and measurements
        /// from the validated MISO configuration.
        /// </summary>
        /// <param name="acronym">Draft output stream acronym.</param>
        /// <param name="outputDevices">Validated MISO output devices.</param>
        /// <returns>Draft output stream record.</returns>
        public OutputStream BuildDraftStream(string acronym, IList<MisoOutputDevice> outputDevices)
        {
            TableOperations<OutputStream> outputStreamTable = new(m_connection);
            OutputStream outputStream = GetOutputStream(acronym);

            if (outputStream is null)
            {
                // Initial settings - user can adjust these later, tool will preserve them
                outputStream = new OutputStream
                {
                    NodeID = m_nodeID,
                    Acronym = acronym,
                    Name = acronym,
                    CommandChannel = $"port={DefaultTcpPort}; interface=0.0.0.0",
                    IDCode = 1,
                    AutoPublishConfigFrame = false,
                    AutoStartDataChannel = true,
                    NominalFrequency = 60,
                    LagTime = DefaultLagTime,
                    LeadTime = DefaultLeadTime,
                    UseLocalClockAsRealTime = false,
                    AllowSortsByArrival = true,
                    IgnoreBadTimeStamps = false,
                    TimeResolution = DefaultTimeResolution,
                    AllowPreemptivePublishing = true,
                    PerformTimeReasonabilityCheck = true,
                    DownsamplingMethod = "LastReceived",
                    DataFormat = "FloatingPoint",
                    CoordinateFormat = "Polar",
                    CurrentScalingValue = 2423,
                    VoltageScalingValue = 2725785,
                    AnalogScalingValue = 1373291,
                    DigitalMaskValue = -65536,
                    Enabled = false,
                    CreatedOn = DateTime.UtcNow,
                    CreatedBy = m_userID
                };

                ApplyRequiredSettings(outputStream);
                outputStreamTable.AddNewRecord(outputStream);

                outputStream = GetOutputStream(acronym) ??
                    throw new InvalidOperationException($"Failed to lookup newly created output stream \"{acronym}\".");

                m_log($"Created draft output stream \"{acronym}\" (disabled, TCP port {DefaultTcpPort}).");
            }
            else
            {
                if (outputStream.Enabled)
                    throw new InvalidOperationException($"Output stream \"{acronym}\" is enabled - the tool only updates a disabled draft output stream. Disable it, or rename it if it is now live, then run again.");

                ApplyRequiredSettings(outputStream);
                outputStreamTable.UpdateRecord(outputStream);

                m_log($"Updating existing draft output stream \"{acronym}\" (stream level settings preserved).");
            }

            // Remove all existing draft stream content - it is fully rebuilt from MISO configuration
            int adapterID = outputStream.ID;

            m_connection.ExecuteNonQuery("DELETE FROM OutputStreamMeasurement WHERE AdapterID = {0}", adapterID);
            m_connection.ExecuteNonQuery("DELETE FROM OutputStreamDevicePhasor WHERE OutputStreamDeviceID IN (SELECT ID FROM OutputStreamDevice WHERE AdapterID = {0})", adapterID);
            m_connection.ExecuteNonQuery("DELETE FROM OutputStreamDeviceAnalog WHERE OutputStreamDeviceID IN (SELECT ID FROM OutputStreamDevice WHERE AdapterID = {0})", adapterID);
            m_connection.ExecuteNonQuery("DELETE FROM OutputStreamDeviceDigital WHERE OutputStreamDeviceID IN (SELECT ID FROM OutputStreamDevice WHERE AdapterID = {0})", adapterID);
            m_connection.ExecuteNonQuery("DELETE FROM OutputStreamDevice WHERE AdapterID = {0}", adapterID);

            Dictionary<string, int> signalTypes = GetSignalTypeIDs();
            TableOperations<Measurement> measurementTable = new(m_connection);
            TableOperations<OutputStreamDevice> outputStreamDeviceTable = new(m_connection);
            TableOperations<OutputStreamDevicePhasor> outputStreamDevicePhasorTable = new(m_connection);
            TableOperations<OutputStreamMeasurement> outputStreamMeasurementTable = new(m_connection);

            int deviceLoadOrder = 0;

            foreach (MisoOutputDevice outputDevice in outputDevices)
            {
                Device device = outputDevice.Device;
                string stationName = outputDevice.StationName;
                Measurement[] measurements = [.. measurementTable.QueryRecordsWhere("DeviceID = {0}", device.ID)];

                outputStreamDeviceTable.AddNewRecord(new OutputStreamDevice
                {
                    NodeID = m_nodeID,
                    AdapterID = adapterID,
                    IDCode = outputDevice.IDCode,
                    Acronym = stationName,
                    Name = string.IsNullOrWhiteSpace(device.Name) ? device.Acronym : device.Name,
                    LoadOrder = ++deviceLoadOrder,
                    Enabled = true,
                    CreatedOn = DateTime.UtcNow,
                    CreatedBy = m_userID,
                    UpdatedOn = DateTime.UtcNow,
                    UpdatedBy = m_userID
                });

                OutputStreamDevice outputStreamDevice = outputStreamDeviceTable.QueryRecordWhere("AdapterID = {0} AND Acronym = {1}", adapterID, stationName) ??
                    throw new InvalidOperationException($"Failed to lookup newly created output stream device \"{stationName}\".");

                // Status flags, frequency and dF/dt map to standard IEEE C37.118 STAT, FREQ and ROCOF fields
                AddOutputMeasurement(outputStreamMeasurementTable, adapterID, device, $"{stationName}-SF", FindMeasurement(measurements, signalTypes["FLAG"]), "status flags");
                AddOutputMeasurement(outputStreamMeasurementTable, adapterID, device, $"{stationName}-FQ", FindMeasurement(measurements, signalTypes["FREQ"]), "frequency");
                AddOutputMeasurement(outputStreamMeasurementTable, adapterID, device, $"{stationName}-DF", FindMeasurement(measurements, signalTypes["DFDT"]), "dF/dt");

                int phasorIndex = 0;

                foreach (MisoConfigRow row in outputDevice.Phasors)
                {
                    Phasor phasor = row.Phasor;
                    bool isVoltage = row.Type.StartsWith("V", StringComparison.OrdinalIgnoreCase);

                    outputStreamDevicePhasorTable.AddNewRecord(new OutputStreamDevicePhasor
                    {
                        NodeID = m_nodeID,
                        OutputStreamDeviceID = outputStreamDevice.ID,
                        Label = row.MisoSignalName,
                        Type = isVoltage ? "V" : "I",
                        Phase = phasor.Phase,
                        LoadOrder = ++phasorIndex,
                        CreatedOn = DateTime.UtcNow,
                        CreatedBy = m_userID,
                        UpdatedOn = DateTime.UtcNow,
                        UpdatedBy = m_userID
                    });

                    int magnitudeType = signalTypes[isVoltage ? "VPHM" : "IPHM"];
                    int angleType = signalTypes[isVoltage ? "VPHA" : "IPHA"];

                    AddOutputMeasurement(outputStreamMeasurementTable, adapterID, device, $"{stationName}-PA{phasorIndex}", FindMeasurement(measurements, angleType, phasor.SourceIndex), $"{phasor.Label} angle");
                    AddOutputMeasurement(outputStreamMeasurementTable, adapterID, device, $"{stationName}-PM{phasorIndex}", FindMeasurement(measurements, magnitudeType, phasor.SourceIndex), $"{phasor.Label} magnitude");
                }

                m_log($"    {stationName} (ID {outputDevice.IDCode}) <- {device.Acronym}: {string.Join(", ", outputDevice.Phasors.Select(row => row.MisoSignalName))}");
            }

            // Track update by user with timestamp
            outputStream.UpdatedOn = DateTime.UtcNow;
            outputStream.UpdatedBy = m_userID;
            outputStreamTable.UpdateRecord(outputStream);

            return outputStream;
        }

        // Settings required for MISO, reapplied on every run
        private static void ApplyRequiredSettings(OutputStream outputStream)
        {
            outputStream.Type = IeeeC37_118Type;
            outputStream.FramesPerSecond = FramesPerSecond;

            // TCP only - with no data channel, data is published over TCP command channel
            outputStream.DataChannel = null;

            if (string.IsNullOrWhiteSpace(outputStream.CommandChannel))
                outputStream.CommandChannel = $"port={DefaultTcpPort}; interface=0.0.0.0";

            Dictionary<string, string> settings = (outputStream.ConnectionString ?? string.Empty).ParseKeyValuePairs();

            foreach (string key in settings.Keys.Where(key =>
                key.Equals("addPhaseLabelSuffix", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("replaceWithSpaceChar", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("RoundToNearestTimestamp", StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                settings.Remove(key);
            }

            // MISO labels must be used exactly as defined, so no phase suffixes or space replacements
            settings["addPhaseLabelSuffix"] = "false";

            // Round incoming timestamps to nearest frame so slightly offset device timestamps align to 60 fps output frames
            settings["RoundToNearestTimestamp"] = "True";

            outputStream.ConnectionString = settings.JoinKeyValuePairs();

            outputStream.UpdatedOn = DateTime.UtcNow;
            outputStream.UpdatedBy ??= outputStream.CreatedBy;
        }

        private Dictionary<string, int> GetSignalTypeIDs()
        {
            Dictionary<string, int> signalTypes = new(StringComparer.OrdinalIgnoreCase);

            foreach (DataRow row in m_connection.RetrieveData("SELECT ID, Acronym FROM SignalType").Rows)
                signalTypes[row["Acronym"].ToString().Trim()] = Convert.ToInt32(row["ID"]);

            foreach (string required in new[] { "FLAG", "FREQ", "DFDT", "VPHM", "VPHA", "IPHM", "IPHA" })
            {
                if (!signalTypes.ContainsKey(required))
                    throw new InvalidOperationException($"Failed to find signal type \"{required}\" in configuration database.");
            }

            return signalTypes;
        }

        private static Measurement FindMeasurement(IEnumerable<Measurement> measurements, int signalTypeID, int? phasorSourceIndex = null)
        {
            return measurements.FirstOrDefault(measurement => measurement.SignalTypeID == signalTypeID && (phasorSourceIndex is null || measurement.PhasorSourceIndex == phasorSourceIndex));
        }

        private void AddOutputMeasurement(TableOperations<OutputStreamMeasurement> outputStreamMeasurementTable, int adapterID, Device device, string signalReference, Measurement measurement, string description)
        {
            if (measurement is null)
            {
                m_log($"WARNING: Failed to find {description} measurement for device \"{device.Acronym}\" - \"{signalReference}\" will not be mapped.");
                return;
            }

            outputStreamMeasurementTable.AddNewRecord(new OutputStreamMeasurement
            {
                NodeID = m_nodeID,
                AdapterID = adapterID,
                HistorianID = measurement.HistorianID,
                PointID = measurement.PointID,
                SignalReference = signalReference,
                CreatedOn = DateTime.UtcNow,
                CreatedBy = m_userID,
                UpdatedOn = DateTime.UtcNow,
                UpdatedBy = m_userID
            });
        }
    }
}
