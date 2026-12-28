using System.Collections.Generic;
using BearoundSDK.Internal;

namespace BearoundSDK
{
    /// <summary>A detected beacon.</summary>
    public sealed class BearoundBeacon
    {
        public string Uuid { get; }
        public int Major { get; }
        public int Minor { get; }
        public int Rssi { get; }
        public string Proximity { get; }
        public double Accuracy { get; }
        /// <summary>Detection time in milliseconds since the Unix epoch.</summary>
        public long TimestampMs { get; }
        /// <summary>Android only. Null on iOS.</summary>
        public bool? IsStale { get; }
        public bool AlreadySynced { get; }
        /// <summary>iOS only. Empty on Android.</summary>
        public IReadOnlyList<string> DiscoverySources { get; }

        internal bool HasMetadata { get; }
        internal bool HasTxPower { get; }
        internal int? BatteryLevel { get; }
        internal int? Temperature { get; }
        internal int? Movements { get; }
        internal string FirmwareVersion { get; }
        internal long? SyncedAtMs { get; }

        internal BearoundBeacon(IDictionary<string, object> o)
        {
            Uuid = MiniJson.GetString(o, "uuid");
            Major = (int)MiniJson.GetLong(o, "major");
            Minor = (int)MiniJson.GetLong(o, "minor");
            Rssi = (int)MiniJson.GetLong(o, "rssi");
            Proximity = MiniJson.GetString(o, "proximity");
            Accuracy = MiniJson.GetDouble(o, "accuracy");
            TimestampMs = MiniJson.GetLong(o, "timestamp");
            IsStale = MiniJson.GetBoolOrNull(o, "isStale");
            AlreadySynced = MiniJson.GetBool(o, "alreadySynced");
            DiscoverySources = MiniJson.GetStringList(o, "discoverySources");
            var metadata = o.TryGetValue("metadata", out var rawMetadata) ? rawMetadata as IDictionary<string, object> : null;
            HasMetadata = metadata != null;
            BatteryLevel = (int?)ReadOptionalLong(metadata, "batteryLevel");
            Temperature = (int?)ReadOptionalLong(metadata, "temperature");
            Movements = (int?)ReadOptionalLong(metadata, "movements");
            FirmwareVersion = metadata != null && metadata.TryGetValue("firmwareVersion", out var firmware) ? firmware as string : null;
            SyncedAtMs = ReadOptionalLong(o, "syncedAt");
            HasTxPower = o.TryGetValue("txPower", out var txPower) && txPower != null;
        }

        static long? ReadOptionalLong(IDictionary<string, object> values, string key)
        {
            if (values == null || !values.TryGetValue(key, out var value)) return null;
            if (value is long integer) return integer;
            if (value is double number) return (long)number;
            return null;
        }

        public override string ToString() => $"{Uuid}/{Major}/{Minor} rssi={Rssi} {Proximity}";
    }
}
