using System.Collections.Concurrent;

namespace BearoundSDK.Internal
{
    /// <summary>Used in the Editor and on every platform without a native bridge.</summary>
    internal sealed class StubBridgeChannel : IBridgeChannel
    {
        struct Pending { public string Session, RequestId, Action; }

        readonly ConcurrentQueue<Pending> _pending = new ConcurrentQueue<Pending>();
        volatile BridgeSink _sink;
        volatile string _session;

        public void SetSink(string sessionId, BridgeSink sink)
        {
            _session = sessionId;
            _sink = sink;
        }

        public void Invoke(string sessionId, string requestId, string action, string argsJson)
        {
            _pending.Enqueue(new Pending { Session = sessionId, RequestId = requestId, Action = action });
        }

        /// <summary>Answers queued requests. Called by the dispatcher on the next frame.</summary>
        public void Pump()
        {
            while (_pending.TryDequeue(out var p))
            {
                var sink = _sink;
                if (sink == null || p.Session != _session) continue;
                string json;
                switch (p.Action)
                {
                    case "handshake":
                        json = "{\"ok\":true,\"result\":{\"status\":\"reached\",\"protocolVersion\":" + BearoundRuntime.ProtocolVersion +
                               ",\"bridgeVersion\":\"stub\",\"nativeSdkVersion\":\"none\",\"platform\":\"editor\"}}";
                        break;
                    case "isScanning":
                        json = "{\"ok\":true,\"result\":{\"status\":\"reached\",\"isScanning\":false}}";
                        break;
                    default:
                        json = "{\"ok\":true,\"result\":{\"status\":\"accepted\"}}";
                        break;
                }
                sink(p.Session, "response", p.RequestId, p.Action, json);
            }
        }
    }
}
