namespace BearoundSDK.Internal
{
    /// <summary>Delegate invoked on a native thread for every message coming from the bridge.</summary>
    internal delegate void BridgeSink(string sessionId, string kind, string requestId, string name, string json);

    /// <summary>One transport to the native bridge. See Documentation~/protocol.md.</summary>
    internal interface IBridgeChannel
    {
        /// <summary>Connects (or, with a null sink, disconnects) the session.</summary>
        void SetSink(string sessionId, BridgeSink sink);

        void Invoke(string sessionId, string requestId, string action, string argsJson);
    }
}
