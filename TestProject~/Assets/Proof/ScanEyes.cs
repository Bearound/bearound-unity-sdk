using System;
using System.Collections.Generic;
using BearoundSDK;

namespace BearoundProof
{
    // Source totals count distinct beacon identities in this diagnostic session.
    // Zone transitions are separate native events, never inferred from permissions.
    internal sealed class ScanEyes
    {
        internal sealed class Source
        {
            internal readonly string Name;
            internal bool? Inside;
            internal int Entries, Now;
            internal string Entered, Exited;
            internal readonly HashSet<(string, int, int)> Seen = new HashSet<(string, int, int)>();

            internal Source(string name) => Name = name;

            internal bool Transition(bool entered, DateTime time)
            {
                if (Inside == entered) return false;
                Inside = entered;
                if (entered)
                {
                    Entries++;
                    Entered = time.ToString("HH:mm:ss");
                }
                else Exited = time.ToString("HH:mm:ss");
                return true;
            }

            internal void ClearHistory()
            {
                Seen.Clear();
                Entries = 0;
                Entered = Exited = null;
            }
        }

        internal readonly Source Location = new Source("Location");
        internal readonly Source Bluetooth = new Source("Bluetooth");
        internal int Shared { get; private set; }
        internal int Union => Location.Seen.Count + Bluetooth.Seen.Count - Shared;

        internal void Observe(IReadOnlyList<BearoundBeacon> beacons, bool android)
        {
            Location.Now = Bluetooth.Now = 0;
            foreach (var b in beacons)
            {
                // Android delivers BLE observations, including iBeacon frames.
                // A frame type or a location grant does not imply CoreLocation.
                if (b.IsStale == true) continue;
                bool location = false, bluetooth = android;
                for (int i = 0; i < b.DiscoverySources.Count; i++)
                {
                    var source = b.DiscoverySources[i];
                    location |= !android && source == "coreLocation";
                    bluetooth |= source == "serviceUUID" || source == "name";
                }
                var key = (b.Uuid, b.Major, b.Minor);
                if (location)
                {
                    Location.Now++;
                    if (Location.Seen.Add(key) && Bluetooth.Seen.Contains(key)) Shared++;
                }
                if (bluetooth)
                {
                    Bluetooth.Now++;
                    if (Bluetooth.Seen.Add(key) && Location.Seen.Contains(key)) Shared++;
                }
            }
        }

        internal void Clear()
        {
            Location.ClearHistory();
            Bluetooth.ClearHistory();
            Shared = 0;
        }

        internal void Stop()
        {
            Location.Now = Bluetooth.Now = 0;
            Location.Inside = Bluetooth.Inside = null;
        }
    }
}
