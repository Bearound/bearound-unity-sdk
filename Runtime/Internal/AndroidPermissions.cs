#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Android;

namespace BearoundSDK.Internal
{
    /// <summary>Android runtime permissions. Requests go through the Unity API; results always come from the system.</summary>
    internal static class AndroidPermissions
    {
        const string BluetoothScan = "android.permission.BLUETOOTH_SCAN";
        const string BluetoothAdvertise = "android.permission.BLUETOOTH_ADVERTISE";
        const string FineLocation = "android.permission.ACCESS_FINE_LOCATION";
        const string CoarseLocation = "android.permission.ACCESS_COARSE_LOCATION";
        const string NearbyWifiDevices = "android.permission.NEARBY_WIFI_DEVICES";
        const string PostNotifications = "android.permission.POST_NOTIFICATIONS";

        // Longest a request may stay open. Unity only reports results when the Activity routes them back to it.
        const long DeadlineSeconds = 300;

        // Callbacks arrive on a thread Unity owns: they only record, Tick completes the task on the main thread.
        sealed class Request
        {
            public readonly TaskCompletionSource<BearoundPermissions> Completion = new TaskCompletionSource<BearoundPermissions>();
            public readonly HashSet<string> Awaiting;
            public bool Dismissed;
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            // Strong reference so the callbacks object lives until the request ends.
            public PermissionCallbacks Callbacks;

            public Request(IEnumerable<string> permissions) { Awaiting = new HashSet<string>(permissions); }

            public void Answer(string permission)
            {
                lock (this) Awaiting.Remove(permission);
            }

            public void Dismiss()
            {
                lock (this) Dismissed = true;
            }

            public bool IsDone()
            {
                lock (this) return Dismissed || Awaiting.Count == 0;
            }
        }

        static Request s_request;
        static int s_apiLevel;

        static int ApiLevel
        {
            get
            {
                if (s_apiLevel == 0)
                {
                    using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                        s_apiLevel = version.GetStatic<int>("SDK_INT");
                }
                return s_apiLevel;
            }
        }

        public static Task<BearoundPermissions> Check()
        {
            BearoundRuntime.EnsureMainThread();
            if (BearoundRuntime.IsClosed) return Faulted(new BearoundException("SESSION_CLOSED", "The BeAround session is closed."));
            return Task.FromResult(Read());
        }

        public static Task<BearoundPermissions> RequestForeground()
        {
            BearoundRuntime.EnsureMainThread();
            if (BearoundRuntime.IsClosed) return Faulted(new BearoundException("SESSION_CLOSED", "The BeAround session is closed."));
            if (s_request != null) return s_request.Completion.Task;

            var missing = new List<string>();
            foreach (var permission in Required())
                if (!Permission.HasUserAuthorizedPermission(permission)) missing.Add(permission);
            if (missing.Count == 0) return Task.FromResult(Read());
            // Fine alone can be ignored on Android 12 and newer, so a missing fine always travels with coarse.
            if (ApiLevel >= 31 && missing.Contains(FineLocation) && !missing.Contains(CoarseLocation))
                missing.Add(CoarseLocation);

            var request = new Request(missing);
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += request.Answer;
            callbacks.PermissionDenied += request.Answer;
            callbacks.PermissionRequestDismissed += _ => request.Dismiss();
            request.Callbacks = callbacks;
            s_request = request;
            try
            {
                Permission.RequestUserPermissions(missing.ToArray(), callbacks);
            }
            catch (Exception e)
            {
                s_request = null;
                return Faulted(new BearoundException("NATIVE_ERROR", e.Message));
            }
            return request.Completion.Task;
        }

        // Called by the dispatcher every frame, on the main thread.
        public static void Tick()
        {
            var request = s_request;
            if (request == null) return;
            if (!request.IsDone() && request.Clock.Elapsed.TotalSeconds < DeadlineSeconds) return;
            s_request = null;
            try { request.Completion.TrySetResult(Read()); }
            catch (Exception e) { request.Completion.TrySetException(e); }
        }

        // Fails a request that is still open. Idempotent.
        public static void Abort()
        {
            var request = s_request;
            s_request = null;
            request?.Completion.TrySetException(new BearoundException("SESSION_CLOSED",
                "The BeAround session was closed before the call completed."));
        }

        static IEnumerable<string> Required()
        {
            int api = ApiLevel;
            if (api >= 31)
            {
                yield return BluetoothScan;
                yield return BluetoothAdvertise;
            }
            // Always both: Android 12 and newer ignores a fine-only request.
            yield return FineLocation;
            yield return CoarseLocation;
            if (api >= 33)
            {
                yield return NearbyWifiDevices;
                yield return PostNotifications;
            }
        }

        static BearoundPermissions Read()
        {
            int api = ApiLevel;
            bool bluetooth = api < 31 || Permission.HasUserAuthorizedPermission(BluetoothScan);
            bool advertise = api < 31 || Permission.HasUserAuthorizedPermission(BluetoothAdvertise);
            bool location = Permission.HasUserAuthorizedPermission(FineLocation) ||
                            Permission.HasUserAuthorizedPermission(CoarseLocation);
            bool wifi = api < 33 || Permission.HasUserAuthorizedPermission(NearbyWifiDevices);
            bool notifications = api < 33 || Permission.HasUserAuthorizedPermission(PostNotifications);
            // BLE scan results need precise location from Android 10, and the Bluetooth permission from Android 12.
            bool canScan = api >= 31 ? bluetooth
                : api >= 29 ? Permission.HasUserAuthorizedPermission(FineLocation)
                : location;
            return new BearoundPermissions(canScan, bluetooth, advertise, location, wifi, notifications);
        }

        static Task<BearoundPermissions> Faulted(Exception e)
        {
            var tcs = new TaskCompletionSource<BearoundPermissions>();
            tcs.SetException(e);
            return tcs.Task;
        }
    }
}
#endif
