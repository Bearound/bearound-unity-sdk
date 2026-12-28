using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BearoundSDK.Internal;
using UnityEngine;

namespace BearoundSDK
{
    /// <summary>Entry point of the BeAround SDK. Call from the Unity main thread.</summary>
    public static class Bearound
    {
        public static event Action<bool> OnScanningStateChanged;
        public static event Action<BearoundError> OnError;
        public static event Action<IReadOnlyList<BearoundBeacon>> OnBeaconsUpdated;

        internal static event Action<int> OnSyncStarted;
        internal static event Action<(int Count, bool Success)> OnSyncCompleted;
        internal static event Action<int> OnBackgroundDetection;
        internal static event Action<bool> OnBeaconRegionChanged;
        internal static event Action<bool> OnActiveScanChanged;
        internal static event Action<bool> OnBluetoothZoneChanged;
        internal static event Action<(bool Active, long NextScanMs)> OnBluetoothModeChanged;

        internal static string NativeSdkVersion => BearoundRuntime.NativeSdkVersion;

        /// <summary>True only in an Android or iOS player.</summary>
        public static bool IsSupported
        {
            get
            {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static Task Configure(BearoundConfig config)
        {
            if (config == null) throw new ArgumentException("config is required.", nameof(config));
            return BearoundRuntime.Call("configure", config.ToArgs());
        }

        public static Task StartScanning() => BearoundRuntime.Call("startScanning", null);

        public static Task StopScanning() => BearoundRuntime.Call("stopScanning", null);

        public static Task<bool> IsScanning() => ReadIsScanning(BearoundRuntime.Call("isScanning", null));

        static async Task<bool> ReadIsScanning(Task<IDictionary<string, object>> call)
        {
            return MiniJson.GetBool(await call, "isScanning");
        }

        /// <summary>
        /// Asks for the permissions beacon detection needs while the app is in use and returns the resulting
        /// state. The task completes right away when there is nothing to ask, and otherwise when the person
        /// answers. A request left unanswered completes with the state at that moment after five minutes, and on
        /// iOS also when the app returns from the background. Calls made while a request is on screen share it.
        /// </summary>
        public static Task<BearoundPermissions> RequestForegroundPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return AndroidPermissions.RequestForeground();
#else
            return ReadPermissions(BearoundRuntime.Call("requestForegroundPermissions", null));
#endif
        }

        /// <summary>Reads the current permission state without showing any dialog.</summary>
        public static Task<BearoundPermissions> CheckPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return AndroidPermissions.Check();
#else
            return ReadPermissions(BearoundRuntime.Call("checkPermissions", null));
#endif
        }

        static async Task<BearoundPermissions> ReadPermissions(Task<IDictionary<string, object>> call)
        {
            return BearoundPermissions.FromMap(await call);
        }

        internal static void RaiseScanning(bool value) => Raise(OnScanningStateChanged, value);
        internal static void RaiseError(BearoundError value) => Raise(OnError, value);
        internal static void RaiseBeacons(IReadOnlyList<BearoundBeacon> value) => Raise(OnBeaconsUpdated, value);
        internal static void RaiseSyncStarted(int value) => Raise(OnSyncStarted, value);
        internal static void RaiseSyncCompleted(int count, bool success) => Raise(OnSyncCompleted, (count, success));
        internal static void RaiseBackgroundDetection(int value) => Raise(OnBackgroundDetection, value);
        internal static void RaiseBeaconRegion(bool value) => Raise(OnBeaconRegionChanged, value);
        internal static void RaiseActiveScan(bool value) => Raise(OnActiveScanChanged, value);

        internal static void RaiseBluetoothZone(bool entered) => Raise(OnBluetoothZoneChanged, entered);
        internal static void RaiseBluetoothMode(bool active, long nextScanMs) => Raise(OnBluetoothModeChanged, (active, nextScanMs));

        internal static void ClearEvents()
        {
            OnScanningStateChanged = null;
            OnError = null;
            OnBeaconsUpdated = null;
            OnSyncStarted = null;
            OnSyncCompleted = null;
            OnBackgroundDetection = null;
            OnBeaconRegionChanged = null;
            OnActiveScanChanged = null;
            OnBluetoothZoneChanged = null;
            OnBluetoothModeChanged = null;
        }

        // A throwing handler must not stop the other handlers or the drain loop.
        static void Raise<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            foreach (var handler in handlers.GetInvocationList())
            {
                try { ((Action<T>)handler)(value); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
    }
}
