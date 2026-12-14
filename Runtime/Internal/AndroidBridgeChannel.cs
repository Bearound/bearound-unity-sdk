#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.Scripting;

namespace BearoundSDK.Internal
{
    internal sealed class AndroidBridgeChannel : IBridgeChannel
    {
        const string BridgeClass = "io.bearound.unity.BearoundUnity";
        const string CallbackInterface = "io.bearound.unity.BearoundUnityCallback";

        // Strong reference so the proxy is never collected while Java holds it.
        static SinkProxy s_proxy;
        readonly AndroidJavaClass _class = new AndroidJavaClass(BridgeClass);

        public void SetSink(string sessionId, BridgeSink sink)
        {
            if (sink == null)
            {
                DisconnectNative();
                s_proxy = null;
                return;
            }
            s_proxy = new SinkProxy(sink);
            _class.CallStatic("setSink", sessionId, s_proxy);
        }

        public void Invoke(string sessionId, string requestId, string action, string argsJson)
        {
            _class.CallStatic("invoke", sessionId, requestId, action, argsJson);
        }

        // Passes Java nulls for both arguments without relying on overload resolution.
        void DisconnectNative()
        {
            var method = AndroidJNI.GetStaticMethodID(_class.GetRawClass(), "setSink",
                "(Ljava/lang/String;Lio/bearound/unity/BearoundUnityCallback;)V");
            var args = new jvalue[2];
            AndroidJNI.CallStaticVoidMethod(_class.GetRawClass(), method, args);
        }

        sealed class SinkProxy : AndroidJavaProxy
        {
            readonly BridgeSink _sink;

            public SinkProxy(BridgeSink sink) : base(CallbackInterface)
            {
                _sink = sink;
            }

            // Called on a Java thread.
            [Preserve]
            public void onMessage(string sessionId, string kind, string requestId, string name, string json)
            {
                try { _sink(sessionId, kind, requestId, name, json); }
                catch (Exception) { }
            }
        }
    }
}
#endif
