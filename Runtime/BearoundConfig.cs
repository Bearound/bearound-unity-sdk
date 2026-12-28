using System;
using System.Collections.Generic;
using BearoundSDK.Internal;

namespace BearoundSDK
{
    /// <summary>Settings passed to <see cref="Bearound.Configure"/>.</summary>
    public sealed class BearoundConfig
    {
        /// <summary>Required business token.</summary>
        public string BusinessToken;

        /// <summary>Optional. The native default applies when null.</summary>
        public BearoundScanPrecision? ScanPrecision;

        // The test player exercises native queue limits without changing the public defaults.
        internal int? MaxQueuedPayloads { get; set; }

        internal Dictionary<string, object> ToArgs()
        {
            if (string.IsNullOrWhiteSpace(BusinessToken))
                throw new ArgumentException("BusinessToken is required.", nameof(BusinessToken));

            var args = new Dictionary<string, object> { { "businessToken", BusinessToken } };
            if (ScanPrecision.HasValue)
            {
                switch (ScanPrecision.Value)
                {
                    case BearoundScanPrecision.High: args["scanPrecision"] = "high"; break;
                    case BearoundScanPrecision.Medium: args["scanPrecision"] = "medium"; break;
                    default: args["scanPrecision"] = "low"; break;
                }
            }
            if (MaxQueuedPayloads.HasValue) args["maxQueuedPayloads"] = MaxQueuedPayloads.Value;
            return args;
        }
    }
}
