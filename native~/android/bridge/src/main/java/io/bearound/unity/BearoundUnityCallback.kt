package io.bearound.unity

/** Receives every message the bridge sends to the Unity runtime. */
interface BearoundUnityCallback {
  fun onMessage(sessionId: String, kind: String, requestId: String, name: String, json: String)
}
