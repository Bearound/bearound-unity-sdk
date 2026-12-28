#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.Android;

namespace BearoundProof
{
    internal static class AndroidProof
    {
        // Reads the native retry queue snapshot. Each entry is one stored batch, including empty batches.
        // The native SDK consumer rules preserve its public API and Companion for these JNI calls.
        internal static int[] RetrySizes()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var sdkClass = new AndroidJavaClass("io.bearound.sdk.BeAroundSDK"))
                using (var companion = sdkClass.GetStatic<AndroidJavaObject>("Companion"))
                using (var sdk = companion.Call<AndroidJavaObject>("getInstance", activity))
                using (var batches = sdk.Call<AndroidJavaObject>("getPendingBatches"))
                {
                    if (batches == null) return null;
                    int count = batches.Call<int>("size");
                    if (count == 0) return Array.Empty<int>();
                    var sizes = new int[count];
                    for (int index = 0; index < count; index++)
                    {
                        using (var batch = batches.Call<AndroidJavaObject>("get", index))
                        {
                            if (batch == null) return null;
                            sizes[index] = batch.Call<int>("size");
                        }
                    }
                    return sizes;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static int RetryCount()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var sdkClass = new AndroidJavaClass("io.bearound.sdk.BeAroundSDK"))
                using (var companion = sdkClass.GetStatic<AndroidJavaObject>("Companion"))
                using (var sdk = companion.Call<AndroidJavaObject>("getInstance", activity))
                    return sdk.Call<int>("getPendingBatchCount");
            }
            catch (Exception)
            {
                return -1;
            }
        }

        internal static (long Start, long End) NativeWakeWindow()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var lifecycle = new AndroidJavaClass("io.bearound.unity.proof.ProofLifecycleProvider"))
                {
                    var window = lifecycle.CallStatic<long[]>("nativeWakeWindow", activity);
                    return window != null && window.Length == 2 ? (window[0], window[1]) : (0L, 0L);
                }
            }
            catch (Exception)
            {
                return (0L, 0L);
            }
        }

        internal static bool? InBeaconRegion()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var sdkClass = new AndroidJavaClass("io.bearound.sdk.BeAroundSDK"))
                using (var companion = sdkClass.GetStatic<AndroidJavaObject>("Companion"))
                using (var sdk = companion.Call<AndroidJavaObject>("getInstance", activity))
                    return sdk.Call<bool>("isInBeaconRegion");
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static bool? BluetoothEnabled()
        {
            try
            {
                int api;
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    api = version.GetStatic<int>("SDK_INT");
                string permission = api >= 31 ? "android.permission.BLUETOOTH_CONNECT" : "android.permission.BLUETOOTH";
                if (!Permission.HasUserAuthorizedPermission(permission)) return null;

                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var manager = activity.Call<AndroidJavaObject>("getSystemService", "bluetooth"))
                {
                    if (manager == null) return null;
                    using (var adapter = manager.Call<AndroidJavaObject>("getAdapter"))
                        return adapter == null ? (bool?)null : adapter.Call<bool>("isEnabled");
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static bool IsDarkMode()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var resources = activity.Call<AndroidJavaObject>("getResources"))
                using (var configuration = resources.Call<AndroidJavaObject>("getConfiguration"))
                    return (configuration.Get<int>("uiMode") & 0x30) == 0x20;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static string LocationLabel()
        {
            try
            {
                bool foreground = Permission.HasUserAuthorizedPermission("android.permission.ACCESS_FINE_LOCATION") ||
                                  Permission.HasUserAuthorizedPermission("android.permission.ACCESS_COARSE_LOCATION");
                int api;
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    api = version.GetStatic<int>("SDK_INT");

                if (!foreground) return api >= 31 ? "Negada (opcional)" : "Negada";
                return api < 29 || Permission.HasUserAuthorizedPermission("android.permission.ACCESS_BACKGROUND_LOCATION")
                    ? "Sempre" : "Durante o uso";
            }
            catch (Exception)
            {
                return "Indisponível";
            }
        }
    }
}
#endif
