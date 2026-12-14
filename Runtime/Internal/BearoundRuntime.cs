using System;
using System.Collections.Concurrent;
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
        const int MaxQueuedEvents = 256;

        struct Message
        {
            public string SessionId, Kind, RequestId, Name, Json;
        }

        static IBridgeChannel s_channel;
        static ConcurrentQueue<Message> s_queue = new ConcurrentQueue<Message>();
        // Events currently in the queue, and how many of the oldest ones are marked to be skipped.
        static int s_eventsQueued;
        static int s_eventsToSkip;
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            if (s_initialized) Shutdown();
            Application.quitting -= Shutdown;
            Application.unloading -= Shutdown;
            s_channel = null;
            s_queue = new ConcurrentQueue<Message>();
            s_eventsQueued = 0;
            s_eventsToSkip = 0;
            s_pending = new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
            s_sessionId = null;
            s_mainThreadId = 0;
            s_nextRequestId = 0;
            s_initialized = false;
            s_closed = false;
            s_failCode = null;
            s_failMessage = null;
            s_dispatcherObject = null;
            Bearound.ClearEvents();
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
                var queue = s_queue;
                if (queue == null) return;
                if (kind == "event")
                {
                    int queued = Interlocked.Increment(ref s_eventsQueued);
                    if (queued - Volatile.Read(ref s_eventsToSkip) > MaxQueuedEvents)
                        Interlocked.Increment(ref s_eventsToSkip);
                }
                queue.Enqueue(new Message { SessionId = sessionId, Kind = kind, RequestId = requestId, Name = name, Json = json });
            }
            catch (Exception)
            {
            }
        }

        // Called by the dispatcher every frame.
        internal static void Drain()
        {
            if (!s_initialized || s_closed) return;
            if (s_channel is StubBridgeChannel stub) stub.Pump();

            for (int i = 0; i < MaxMessagesPerFrame && !s_closed && s_queue.TryDequeue(out var message); i++)
            {
                try { Handle(message); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        static void Handle(Message m)
        {
            if (m.Kind == "event")
            {
                Interlocked.Decrement(ref s_eventsQueued);
                // The queue is bounded: skip credits mean the oldest events are dropped.
                int skip = Volatile.Read(ref s_eventsToSkip);
                while (skip > 0)
                {
                    if (Interlocked.CompareExchange(ref s_eventsToSkip, skip - 1, skip) == skip) return;
                    skip = Volatile.Read(ref s_eventsToSkip);
                }
            }

            if (m.SessionId != s_sessionId) return;

            if (m.Kind == "response") HandleResponse(m);
            else if (m.Kind == "event") HandleEvent(m);
        }

        static void HandleResponse(Message m)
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

        static void HandleEvent(Message m)
        {
            switch (m.Name)
            {
                case "scanning":
                    Bearound.RaiseScanning(MiniJson.GetBool(ParseObject(m.Json), "isScanning"));
                    break;
                case "error":
                    Bearound.RaiseError(new BearoundError(MiniJson.GetString(ParseObject(m.Json), "message")));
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

        // Public API entry: main thread only.
        internal static Task<IDictionary<string, object>> Call(string action, Dictionary<string, object> args)
        {
            if (s_mainThreadId == 0)
                throw new InvalidOperationException("The BeAround runtime is not initialized. It starts when the player starts.");
            if (Thread.CurrentThread.ManagedThreadId != s_mainThreadId)
                throw new InvalidOperationException("BeAround calls must be made from the Unity main thread.");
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
                long version = MiniJson.GetLong(result, "protocolVersion");
                if (version != ProtocolVersion)
                {
                    FailSession("PROTOCOL_MISMATCH", "Bridge protocol version " + version + " does not match " + ProtocolVersion + ".");
                    return;
                }
                Debug.Log(Tag + " handshake ok platform=" + MiniJson.GetString(result, "platform") +
                          " bridge=" + MiniJson.GetString(result, "bridgeVersion") +
                          " nativeSdk=" + MiniJson.GetString(result, "nativeSdkVersion"));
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
