//******************************************************************************************************
//  OutputStream.cs - Gbtc
//
//  Copyright © 2017, Grid Protection Alliance.  All Rights Reserved.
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
//  03/28/2017 - J. Ritchie Carroll
//       Generated original version of source code.
//
//******************************************************************************************************

using System;
using System.ComponentModel.DataAnnotations;
using GSF.Data.Model;

namespace MisoLargeLoadStream.Model
{
    public class OutputStream
    {
        public Guid NodeID { get; set; }

        [PrimaryKey(true)]
        public int ID { get; set; }

        [Required]
        [StringLength(200)]
        public string Acronym { get; set; }

        [StringLength(200)]
        public string Name { get; set; }

        public int Type { get; set; }

        public string ConnectionString { get; set; }

        public string DataChannel { get; set; }

        public string CommandChannel { get; set; }

        public int IDCode { get; set; }

        public bool AutoPublishConfigFrame { get; set; }

        public bool AutoStartDataChannel { get; set; }

        public int NominalFrequency { get; set; }

        public int FramesPerSecond { get; set; }

        public double LagTime { get; set; }

        public double LeadTime { get; set; }

        public bool UseLocalClockAsRealTime { get; set; }

        public bool AllowSortsByArrival { get; set; }

        public bool IgnoreBadTimeStamps { get; set; }

        public int TimeResolution { get; set; }

        public bool AllowPreemptivePublishing { get; set; }

        public bool PerformTimeReasonabilityCheck { get; set; }

        [Required]
        [StringLength(15)]
        public string DownsamplingMethod { get; set; }

        [Required]
        [StringLength(15)]
        public string DataFormat { get; set; }

        [Required]
        [StringLength(15)]
        public string CoordinateFormat { get; set; }

        public int CurrentScalingValue { get; set; }

        public int VoltageScalingValue { get; set; }

        public int AnalogScalingValue { get; set; }

        public int DigitalMaskValue { get; set; }

        public int LoadOrder { get; set; }

        public bool Enabled { get; set; }

        public DateTime CreatedOn { get; set; }

        [Required]
        [StringLength(200)]
        public string CreatedBy { get; set; }

        public DateTime UpdatedOn { get; set; }

        [Required]
        [StringLength(200)]
        public string UpdatedBy { get; set; }
    }
}
