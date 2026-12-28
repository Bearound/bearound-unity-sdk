using System.Collections.Generic;
using BearoundSDK.Internal;

namespace BearoundSDK
{
    /// <summary>State of the permissions the SDK uses, as reported by the operating system.</summary>
    public sealed class BearoundPermissions
    {
        /// <summary>True when beacon detection can start on this device with the current permissions.</summary>
        public bool CanScan { get; }

        /// <summary>True when Bluetooth scanning is allowed (always true on OS versions that have no such permission).</summary>
        public bool Bluetooth { get; }

        /// <summary>True when Bluetooth advertising is allowed (always true on OS versions that have no such permission).</summary>
        public bool BluetoothAdvertise { get; }

        /// <summary>True when location is granted, precise or approximate.</summary>
        public bool Location { get; }

        /// <summary>True when nearby Wi-Fi devices access is granted (always true on OS versions that have no such permission).</summary>
        public bool NearbyWifiDevices { get; }

        /// <summary>
        /// True when notifications are allowed (always true on OS versions that have no such permission).
        /// On iOS it is also false when the system does not report the setting within two seconds.
        /// </summary>
        public bool Notifications { get; }

        internal BearoundPermissions(bool canScan, bool bluetooth, bool bluetoothAdvertise, bool location,
            bool nearbyWifiDevices, bool notifications)
        {
            CanScan = canScan;
            Bluetooth = bluetooth;
            BluetoothAdvertise = bluetoothAdvertise;
            Location = location;
            NearbyWifiDevices = nearbyWifiDevices;
            Notifications = notifications;
        }

        internal static BearoundPermissions FromMap(IDictionary<string, object> map)
        {
            return new BearoundPermissions(
                MiniJson.GetBool(map, "canScan"),
                MiniJson.GetBool(map, "bluetooth"),
                MiniJson.GetBool(map, "bluetoothAdvertise"),
                MiniJson.GetBool(map, "location"),
                MiniJson.GetBool(map, "nearbyWifiDevices"),
                MiniJson.GetBool(map, "notifications"));
        }

        public override string ToString()
        {
            return "canScan=" + CanScan + " bluetooth=" + Bluetooth + " bluetoothAdvertise=" + BluetoothAdvertise +
                   " location=" + Location + " nearbyWifiDevices=" + NearbyWifiDevices + " notifications=" + Notifications;
        }
    }
}
