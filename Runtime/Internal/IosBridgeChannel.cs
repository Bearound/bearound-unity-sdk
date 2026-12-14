#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using UnityEngine.Scripting;

namespace BearoundSDK.Internal
{
    internal sealed class IosBridgeChannel : IBridgeChannel
    {
        delegate void SinkCallback(IntPtr sessionId, IntPtr kind, IntPtr requestId, IntPtr name, IntPtr json);

        [DllImport("__Internal")]
        static extern void bearound_unity_invoke(string sessionId, string requestId, string action, string argsJson);

        [DllImport("__Internal")]
        static extern void bearound_unity_set_sink(string sessionId, SinkCallback callback);

        // Strong references: the native side keeps the function pointer.
        static readonly SinkCallback s_callback = OnMessage;
        static BridgeSink s_sink;

        public void SetSink(string sessionId, BridgeSink sink)
        {
            if (sink == null)
            {
                bearound_unity_set_sink(null, null);
                s_sink = null;
                return;
            }
            s_sink = sink;
            bearound_unity_set_sink(sessionId, s_callback);
        }

        public void Invoke(string sessionId, string requestId, string action, string argsJson)
        {
            bearound_unity_invoke(sessionId, requestId, action, argsJson);
        }

        // Called on a native thread. Strings are only valid during the call, so copy them first.
        [AOT.MonoPInvokeCallback(typeof(SinkCallback))]
        [Preserve]
        static void OnMessage(IntPtr sessionId, IntPtr kind, IntPtr requestId, IntPtr name, IntPtr json)
        {
            try
            {
                var sink = s_sink;
                if (sink == null) return;
                sink(Marshal.PtrToStringUTF8(sessionId), Marshal.PtrToStringUTF8(kind),
                     Marshal.PtrToStringUTF8(requestId), Marshal.PtrToStringUTF8(name), Marshal.PtrToStringUTF8(json));
            }
            catch (Exception) { }
        }
    }
}
#endif
