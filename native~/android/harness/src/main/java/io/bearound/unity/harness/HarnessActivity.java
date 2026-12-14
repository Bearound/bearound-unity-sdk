package io.bearound.unity.harness;

import android.app.Activity;
import android.os.Bundle;
import android.util.Log;
import android.widget.TextView;

import io.bearound.unity.BearoundUnity;
import io.bearound.unity.BearoundUnityCallback;

/** Drives the bridge through its static entry points, the way the Unity runtime does. */
public class HarnessActivity extends Activity {

    private static final String TAG = "BearoundHarness";

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        TextView view = new TextView(this);
        view.setText("Bearound bridge harness: see logcat, tag " + TAG);
        setContentView(view);

        BearoundUnityCallback callback = new BearoundUnityCallback() {
            @Override
            public void onMessage(String sessionId, String kind, String requestId, String name, String json) {
                Log.i(TAG, "msg session=" + sessionId + " kind=" + kind + " requestId=" + requestId
                        + " name=" + name + " json=" + json
                        + " thread=" + Thread.currentThread().getName());
            }
        };

        BearoundUnity.setSink("s1", callback);
        BearoundUnity.invoke("s1", "r1", "handshake", "{\"protocolVersion\":1}");
        BearoundUnity.invoke("s1", "r2", "configure", "{\"businessToken\":\"unity-bridge-smoke\"}");
        BearoundUnity.invoke("s1", "r3", "startScanning", "{}");
        BearoundUnity.invoke("s1", "r4", "isScanning", "{}");
        BearoundUnity.invoke("s1", "r5", "nope", "{}");
        BearoundUnity.invoke("s1", "r6", "configure", "{}");
        BearoundUnity.invoke("s1", "r8", "handshake", "{}");
        BearoundUnity.invoke("stale", "r7", "isScanning", "{}");
    }
}
