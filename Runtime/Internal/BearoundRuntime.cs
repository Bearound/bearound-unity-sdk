using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace BearoundSDK.Internal
{
    /// <summary>Session, pending requests and event fan-out. Everything except the sink runs on the main thread.</summary>
    internal static class BearoundRuntime
    {
        public const int ProtocolVersion = 1;

        const string Tag = "[BearoundUnity]";
        const int MaxMessagesPerFrame = 64;

        static IBridgeChannel s_channel;
        static volatile BridgeMessageQueue s_queue = new BridgeMessageQueue();
        static Dictionary<string, TaskCompletionSource<IDictionary<string, object>>> s_pending =
            new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
        static string s_sessionId;
        static int s_mainThreadId;
        static long s_nextRequestId;
        static bool s_initialized;
        static bool s_closed;
        static string s_failCode;
        static string s_failMessage;
        static GameObject s_dispatcherObject;

        internal static string NativeSdkVersion { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            if (s_initialized) Shutdown();
            Application.quitting -= Shutdown;
            Application.unloading -= Shutdown;
            s_channel = null;
            s_queue = new BridgeMessageQueue();
            s_pending = new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
            s_sessionId = null;
            s_mainThreadId = 0;
            s_nextRequestId = 0;
            s_initialized = false;
            s_closed = false;
            s_failCode = null;
            s_failMessage = null;
            s_dispatcherObject = null;
            NativeSdkVersion = null;
            Bearound.ClearEvents();
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPermissions.Abort();
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            if (s_initialized) return;
            s_initialized = true;
            s_mainThreadId = Thread.CurrentThread.ManagedThreadId;
            s_sessionId = Guid.NewGuid().ToString("N");

            Application.quitting += Shutdown;
            Application.unloading += Shutdown;

            s_dispatcherObject = new GameObject("BearoundDispatcher") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(s_dispatcherObject);
            s_dispatcherObject.AddComponent<BearoundDispatcher>();

            try
            {
                s_channel = CreateChannel();
                s_channel.SetSink(s_sessionId, OnNativeMessage);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                s_failCode = "BRIDGE_UNAVAILABLE";
                s_failMessage = "The native bridge could not be loaded: " + e.Message;
                Debug.LogError(Tag + " " + s_failMessage);
                return;
            }

            Debug.Log(Tag + " launch unity_runtime_started session=" + s_sessionId);
            RunHandshake();
        }

        static IBridgeChannel CreateChannel()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidBridgeChannel();
#elif UNITY_IOS && !UNITY_EDITOR
            return new IosBridgeChannel();
#else
            return new StubBridgeChannel();
#endif
        }

        // Runs on a native thread: copy the strings and enqueue, nothing else.
        static void OnNativeMessage(string sessionId, string kind, string requestId, string name, string json)
        {
            try
            {
                s_queue.Enqueue(new BridgeMessage { SessionId = sessionId, Kind = kind, RequestId = requestId, Name = name, Json = json });
            }
            catch (Exception)
            {
            }
        }

        // Called by the dispatcher every frame.
        internal static void Drain()
        {
            if (!s_initialized || s_closed) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPermissions.Tick();
#endif
            if (s_channel is StubBridgeChannel stub) stub.Pump();

            for (int i = 0; i < MaxMessagesPerFrame && !s_closed && s_queue.TryDequeue(out var message); i++)
            {
                try { Handle(message); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        static void Handle(BridgeMessage m)
        {
            if (m.SessionId != s_sessionId) return;

            if (m.Kind == "response") HandleResponse(m);
            else if (m.Kind == "event") HandleEvent(m);
        }

        static void HandleResponse(BridgeMessage m)
        {
            if (m.RequestId == null || !s_pending.TryGetValue(m.RequestId, out var tcs)) return;
            s_pending.Remove(m.RequestId);

            try
            {
                var envelope = MiniJson.Parse(m.Json) as Dictionary<string, object>;
                if (envelope == null) throw new FormatException("Response is not an object");
                if (MiniJson.GetBool(envelope, "ok"))
                {
                    tcs.SetResult(envelope.TryGetValue("result", out var r) && r is Dictionary<string, object> d
                        ? d : new Dictionary<string, object>());
                }
                else
                {
                    var error = envelope.TryGetValue("error", out var e) ? e as Dictionary<string, object> : null;
                    tcs.SetException(new BearoundException(
                        error != null ? MiniJson.GetString(error, "code") : "NATIVE_ERROR",
                        error != null ? MiniJson.GetString(error, "message") : "Unknown native error"));
                }
            }
            catch (FormatException e)
            {
                tcs.TrySetException(new BearoundException("NATIVE_ERROR", "Malformed response: " + e.Message));
            }
        }

        internal static void HandleEvent(BridgeMessage m)
        {
            switch (m.Name)
            {
                case "scanning":
                    Bearound.RaiseScanning(MiniJson.GetBool(ParseObject(m.Json), "isScanning"));
                    break;
                case "error":
                    Bearound.RaiseError(new BearoundError(MiniJson.GetString(ParseObject(m.Json), "message")));
                    break;
                case "syncLifecycle":
                    var sync = ParseObject(m.Json);
                    switch (MiniJson.GetString(sync, "type"))
                    {
                        case "started":
                            Bearound.RaiseSyncStarted((int)MiniJson.GetLong(sync, "beaconCount"));
                            break;
                        case "completed":
                            Bearound.RaiseSyncCompleted((int)MiniJson.GetLong(sync, "beaconCount"), MiniJson.GetBool(sync, "success"));
                            break;
                    }
                    break;
                case "activeScan":
                    Bearound.RaiseActiveScan(MiniJson.GetBool(ParseObject(m.Json), "isActive"));
                    break;
                case "backgroundDetection":
                    Bearound.RaiseBackgroundDetection((int)MiniJson.GetLong(ParseObject(m.Json), "beaconCount"));
                    break;
                case "beaconRegion":
                    switch (MiniJson.GetString(ParseObject(m.Json), "type"))
                    {
                        case "enter": Bearound.RaiseBeaconRegion(true); break;
                        case "exit": Bearound.RaiseBeaconRegion(false); break;
                    }
                    break;
                case "bluetoothZone":
                    switch (MiniJson.GetString(ParseObject(m.Json), "type"))
                    {
                        case "enter": Bearound.RaiseBluetoothZone(true); break;
                        case "exit": Bearound.RaiseBluetoothZone(false); break;
                    }
                    break;
                case "bluetoothMode":
                    var mode = ParseObject(m.Json);
                    Bearound.RaiseBluetoothMode(MiniJson.GetBool(mode, "isActive"), MiniJson.GetLong(mode, "nextScanMs"));
                    break;
                case "beacons":
                    var payload = ParseObject(m.Json);
                    var list = new List<BearoundBeacon>();
                    if (payload.TryGetValue("beacons", out var raw) && raw is List<object> items)
                    {
                        foreach (var item in items)
                            if (item is Dictionary<string, object> b) list.Add(new BearoundBeacon(b));
                    }
                    Bearound.RaiseBeacons(list.AsReadOnly());
                    break;
            }
        }

        static Dictionary<string, object> ParseObject(string json)
        {
            return MiniJson.Parse(json) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        internal static bool IsClosed => s_closed;

        // Every public API entry: main thread only.
        internal static void EnsureMainThread()
        {
            if (s_mainThreadId == 0)
                throw new InvalidOperationException("The BeAround runtime is not initialized. It starts when the player starts.");
            if (Thread.CurrentThread.ManagedThreadId != s_mainThreadId)
                throw new InvalidOperationException("BeAround calls must be made from the Unity main thread.");
        }

        internal static Task<IDictionary<string, object>> Call(string action, Dictionary<string, object> args)
        {
            EnsureMainThread();
            return Send(action, args, false);
        }

        static Task<IDictionary<string, object>> Send(string action, Dictionary<string, object> args, bool ignoreFailure)
        {
            if (s_closed) return Faulted(new BearoundException("SESSION_CLOSED", "The BeAround session is closed."));
            if (!ignoreFailure && s_failCode != null) return Faulted(new BearoundException(s_failCode, s_failMessage));

            var tcs = new TaskCompletionSource<IDictionary<string, object>>();
            string id = (++s_nextRequestId).ToString(CultureInfo.InvariantCulture);
            s_pending[id] = tcs;
            try
            {
                s_channel.Invoke(s_sessionId, id, action, MiniJson.Serialize(args ?? new Dictionary<string, object>()));
            }
            catch (Exception e)
            {
                s_pending.Remove(id);
                tcs.TrySetException(new BearoundException("NATIVE_ERROR", e.Message));
            }
            return tcs.Task;
        }

        static Task<IDictionary<string, object>> Faulted(Exception e)
        {
            var tcs = new TaskCompletionSource<IDictionary<string, object>>();
            tcs.SetException(e);
            return tcs.Task;
        }

        static async void RunHandshake()
        {
            try
            {
                var result = await Send("handshake", new Dictionary<string, object> { { "protocolVersion", (long)ProtocolVersion } }, true);
                HandleHandshake(result);
            }
            catch (BearoundException e)
            {
                if (e.Code == "SESSION_CLOSED") return;
                if (e.Code == "PROTOCOL_MISMATCH") FailSession(e.Code, e.Message);
                else Debug.LogError(Tag + " handshake failed code=" + e.Code + " message=" + e.Message);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        internal static void HandleHandshake(IDictionary<string, object> result)
        {
            long version = MiniJson.GetLong(result, "protocolVersion");
            if (version != ProtocolVersion)
            {
                FailSession("PROTOCOL_MISMATCH", "Bridge protocol version " + version + " does not match " + ProtocolVersion + ".");
                return;
            }
            NativeSdkVersion = MiniJson.GetString(result, "nativeSdkVersion");
            Debug.Log(Tag + " handshake ok platform=" + MiniJson.GetString(result, "platform") +
                      " bridge=" + MiniJson.GetString(result, "bridgeVersion") +
                      " nativeSdk=" + MiniJson.GetString(result, "nativeSdkVersion"));
        }

        static void FailSession(string code, string message)
        {
            s_failCode = code;
            s_failMessage = message;
            Debug.LogError(Tag + " " + code + ": " + message);
        }

        internal static void OnDispatcherDestroyed()
        {
            s_dispatcherObject = null;
            Shutdown();
        }

        // Idempotent. Disconnects the sink first, then fails whatever is still pending.
        static void Shutdown()
        {
            if (!s_initialized || s_closed) return;
            s_closed = true;

            try { s_channel?.SetSink(null, null); }
            catch (Exception e) { Debug.LogException(e); }

            var pending = s_pending;
            s_pending = new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
            foreach (var tcs in pending.Values)
                tcs.TrySetException(new BearoundException("SESSION_CLOSED", "The BeAround session was closed before the call completed."));

#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPermissions.Abort();
#endif

            var go = s_dispatcherObject;
            s_dispatcherObject = null;
            if (go != null)
            {
#if UNITY_EDITOR
                UnityEngine.Object.DestroyImmediate(go);
#else
                UnityEngine.Object.Destroy(go);
#endif
            }
        }
    }
}
