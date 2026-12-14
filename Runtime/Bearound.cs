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

        internal static void RaiseScanning(bool value) => Raise(OnScanningStateChanged, value);
        internal static void RaiseError(BearoundError value) => Raise(OnError, value);
        internal static void RaiseBeacons(IReadOnlyList<BearoundBeacon> value) => Raise(OnBeaconsUpdated, value);

        internal static void ClearEvents()
        {
            OnScanningStateChanged = null;
            OnError = null;
            OnBeaconsUpdated = null;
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
