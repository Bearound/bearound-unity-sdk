package io.bearound.unity

import android.util.Log
import io.bearound.sdk.interfaces.BeAroundSDKListener
import io.bearound.sdk.models.Beacon
import io.bearound.sdk.models.BeaconMetadata
import io.bearound.sdk.models.NotificationContent
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * Process-wide listener of the native SDK and the only place the sink is ever called.
 *
 * The SDK keeps detecting while the Unity runtime is not running (process woken by a
 * background scan, activity destroyed), so the listener cannot belong to the runtime.
 * Events go to the current sink or into a small bounded buffer until a session connects.
 *
 * Every sink call runs on the single `bearound-unity-delivery` thread. Backlog and live
 * messages are posted to it while holding [lock], so their order is the posting order.
 */
object BearoundUnityBridge : BeAroundSDKListener {

  const val EVENT_BEACONS = "beacons"
  const val EVENT_SYNC_LIFECYCLE = "syncLifecycle"
  const val EVENT_BACKGROUND_DETECTION = "backgroundDetection"
  const val EVENT_SCANNING = "scanning"
  const val EVENT_ERROR = "error"
  const val EVENT_BEACON_REGION = "beaconRegion"
  const val EVENT_ACTIVE_SCAN = "activeScan"
  const val EVENT_BLUETOOTH_STATE = "bluetoothState"

  private const val TAG = "BearoundUnity"
  private const val MAX_BUFFERED_EVENTS = 50
  private const val DELIVERY_THREAD = "bearound-unity-delivery"
  private const val DRAIN_TIMEOUT_SECONDS = 10L

  private val delivery = Executors.newSingleThreadExecutor { task ->
    Thread(task, DELIVERY_THREAD).apply { isDaemon = true }
  }

  private val lock = Any()
  private var sessionId: String? = null
  private var callback: BearoundUnityCallback? = null
  private val buffer = ArrayDeque<Pair<String, JSONObject>>()

  /**
   * Connects a session (both arguments set) or ends the current one (both null). Returns
   * immediately when connecting. When ending, it returns after any in-flight sink call.
   */
  fun setSink(newSessionId: String?, newCallback: BearoundUnityCallback?) {
    if (newSessionId == null || newCallback == null) {
      synchronized(lock) {
        sessionId = null
        callback = null
      }
      awaitInFlightCall()
      return
    }
    synchronized(lock) {
      sessionId = newSessionId
      callback = newCallback
      val backlog = buffer.toList()
      buffer.clear()
      backlog.forEach { (name, payload) -> post { deliverEvent(name, payload) } }
    }
  }

  fun emitEvent(name: String, payload: JSONObject) {
    synchronized(lock) {
      if (callback == null) {
        if (buffer.size >= MAX_BUFFERED_EVENTS) buffer.removeFirst()
        buffer.addLast(name to payload)
      } else {
        post { deliverEvent(name, payload) }
      }
    }
  }

  /** Responses are never buffered: one for a session that is not connected is dropped. */
  fun emitResponse(targetSessionId: String, requestId: String, action: String, envelopeJson: String) {
    synchronized(lock) {
      if (callback == null || sessionId != targetSessionId) {
        Log.d(TAG, "Dropped response $requestId ($action): session $targetSessionId is not connected")
        return
      }
      post {
        val target = synchronized(lock) { if (sessionId == targetSessionId) callback else null }
        if (target == null) {
          Log.d(TAG, "Dropped response $requestId ($action): session $targetSessionId ended")
        } else {
          call(target, targetSessionId, "response", requestId, action, envelopeJson)
        }
      }
    }
  }

  // Runs on the delivery thread. The sink is read at delivery time so an event carries the
  // session connected when it is delivered; with no sink left it returns to the buffer.
  private fun deliverEvent(name: String, payload: JSONObject) {
    val target: BearoundUnityCallback?
    val session: String?
    synchronized(lock) {
      target = callback
      session = sessionId
      if (target == null) {
        if (buffer.size >= MAX_BUFFERED_EVENTS) buffer.removeFirst()
        buffer.addLast(name to payload)
      }
    }
    if (target != null && session != null) {
      call(target, session, "event", "", name, payload.toString())
    }
  }

  private fun call(
    target: BearoundUnityCallback,
    session: String,
    kind: String,
    requestId: String,
    name: String,
    json: String
  ) {
    try {
      target.onMessage(session, kind, requestId, name, json)
    } catch (_: Throwable) {
      // The receiver is best effort: a failure there must never reach the SDK or the host.
    }
  }

  private fun post(task: () -> Unit) {
    try {
      delivery.execute {
        try {
          task()
        } catch (_: Throwable) {
        }
      }
    } catch (_: Throwable) {
    }
  }

  // Everything posted before the no-op has finished when it completes, including a call
  // that was already running when the sink was cleared.
  private fun awaitInFlightCall() {
    if (Thread.currentThread().name == DELIVERY_THREAD) return
    try {
      delivery.submit {}.get(DRAIN_TIMEOUT_SECONDS, TimeUnit.SECONDS)
    } catch (_: Throwable) {
    }
  }

  // BeAroundSDKListener
  //
  // Every callback below is invoked on a thread owned by the SDK. An exception escaping
  // one of them would be an uncaught exception in the host app, so each body runs inside
  // `safely`: a failure to build or deliver an event drops that event and nothing else.

  private inline fun safely(block: () -> Unit) {
    try {
      block()
    } catch (_: Throwable) {
    }
  }

  // org.json refuses NaN and infinities with an exception. The SDK derives distance from
  // a ratio of signal strengths, which is not finite for a beacon reporting a transmit
  // power of zero, so every floating-point value is checked before it goes into JSON.
  private fun finite(value: Double, fallback: Double): Double =
    if (value.isNaN() || value.isInfinite()) fallback else value

  override fun onBeaconsUpdated(beacons: List<Beacon>) {
    safely {
      val array = JSONArray()
      beacons.forEach { array.put(mapBeacon(it)) }
      emitEvent(EVENT_BEACONS, JSONObject().put("beacons", array))
    }
  }

  override fun onError(error: Exception) {
    safely {
      emitEvent(EVENT_ERROR, JSONObject().put("message", error.message ?: "Unknown error"))
    }
  }

  override fun onScanningStateChanged(isScanning: Boolean) {
    safely {
      emitEvent(EVENT_SCANNING, JSONObject().put("isScanning", isScanning))
    }
  }

  override fun onSyncStarted(beaconCount: Int) {
    safely {
      emitEvent(
        EVENT_SYNC_LIFECYCLE,
        JSONObject().put("type", "started").put("beaconCount", beaconCount)
      )
    }
  }

  override fun onSyncCompleted(beaconCount: Int, success: Boolean, error: Exception?) {
    safely {
      val payload = JSONObject()
        .put("type", "completed")
        .put("beaconCount", beaconCount)
        .put("success", success)
      error?.message?.let { payload.put("error", it) }
      emitEvent(EVENT_SYNC_LIFECYCLE, payload)
    }
  }

  override fun onBeaconDetectedInBackground(beaconCount: Int) {
    safely {
      emitEvent(EVENT_BACKGROUND_DETECTION, JSONObject().put("beaconCount", beaconCount))
    }
  }

  override fun onProvideNotificationContent(beacons: List<Beacon>): NotificationContent? = null

  override fun onEnterBeaconRegion() {
    safely {
      emitEvent(EVENT_BEACON_REGION, JSONObject().put("type", "enter"))
    }
  }

  override fun onExitBeaconRegion() {
    safely {
      emitEvent(EVENT_BEACON_REGION, JSONObject().put("type", "exit"))
    }
  }

  override fun onActiveScanStateChanged(isActive: Boolean) {
    safely {
      emitEvent(EVENT_ACTIVE_SCAN, JSONObject().put("isActive", isActive))
    }
  }

  private fun mapBeacon(beacon: Beacon): JSONObject {
    val map = JSONObject()
      .put("uuid", beacon.uuid.toString())
      .put("major", beacon.major)
      .put("minor", beacon.minor)
      .put("rssi", beacon.rssi)
      .put("proximity", beacon.proximity.toApiString())
      .put("accuracy", finite(beacon.accuracy, -1.0))
      .put("timestamp", beacon.timestamp.time)
      .put("isStale", beacon.isStale)
      .put("alreadySynced", beacon.alreadySynced)

    beacon.metadata?.let { map.put("metadata", mapMetadata(it)) }
    beacon.txPower?.let { map.put("txPower", it) }
    beacon.rssiRaw?.let { map.put("rssiRaw", it) }
    beacon.rssiSamples?.let { stats ->
      map.put(
        "rssiSamples",
        JSONObject()
          .put("count", stats.count)
          .put("min", stats.min)
          .put("max", stats.max)
          .put("avg", finite(stats.avg, 0.0))
          .put("stdDev", finite(stats.stdDev, 0.0))
          .put("firstSeen", stats.firstSeen)
          .put("lastSeen", stats.lastSeen)
      )
    }
    beacon.syncedAt?.let { map.put("syncedAt", it.time) }
    return map
  }

  private fun mapMetadata(metadata: BeaconMetadata): JSONObject {
    val map = JSONObject()
      .put("firmwareVersion", metadata.firmwareVersion)
      .put("batteryLevel", metadata.batteryLevel)
      .put("movements", metadata.movements)
      .put("temperature", metadata.temperature)
    metadata.txPower?.let { map.put("txPower", it) }
    metadata.rssiFromBLE?.let { map.put("rssiFromBLE", it) }
    metadata.isConnectable?.let { map.put("isConnectable", it) }
    return map
  }
}
