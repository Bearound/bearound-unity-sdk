package io.bearound.unity

import android.content.Context
import android.os.Build
import android.os.Looper
import android.os.Process
import android.os.SystemClock
import android.util.Log
import io.bearound.sdk.BeAroundSDK
import io.bearound.sdk.models.MaxQueuedPayloads
import io.bearound.sdk.models.ScanPrecision
import org.json.JSONException
import org.json.JSONObject
import java.util.Locale
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors

/**
 * Static entry points the Unity runtime calls through JNI (protocol version 1).
 *
 * `invoke` returns immediately; the action runs on `bearound-unity-invoke` and its single
 * response goes out through [BearoundUnityBridge].
 */
object BearoundUnity {

  private const val TAG = "BearoundUnity"
  private const val TECHNOLOGY = "unity"
  private const val PREFS = "io.bearound.unity"
  private const val KEY_CONFIG_SIGNATURE = "configSignature"
  private const val BRIDGE_VERSION = "0.1.0"
  private const val PROTOCOL_VERSION = 1

  private const val INVALID_ARGUMENT = "INVALID_ARGUMENT"
  private const val UNKNOWN_ACTION = "UNKNOWN_ACTION"
  private const val PROTOCOL_MISMATCH = "PROTOCOL_MISMATCH"
  private const val NATIVE_ERROR = "NATIVE_ERROR"

  private class ActionError(val code: String, message: String) : Exception(message)

  private val worker = Executors.newSingleThreadExecutor { task ->
    Thread(task, "bearound-unity-invoke").apply { isDaemon = true }
  }

  @Volatile
  private var appContext: Context? = null

  /** Called by [BearoundInitProvider] at process start. */
  @JvmStatic
  fun init(context: Context) {
    if (appContext == null) appContext = context.applicationContext
  }

  @JvmStatic
  fun invoke(sessionId: String, requestId: String, action: String, argsJson: String) {
    try {
      worker.execute { run(sessionId, requestId, action, argsJson) }
    } catch (t: Throwable) {
      respond(sessionId, requestId, action, failure(NATIVE_ERROR, t.message ?: "Bridge unavailable"))
    }
  }

  @JvmStatic
  fun setSink(sessionId: String?, callback: BearoundUnityCallback?) {
    try {
      BearoundUnityBridge.setSink(sessionId, callback)
      if (sessionId != null && callback != null) logLaunch("sink_attached", " session=$sessionId")
    } catch (_: Throwable) {
    }
  }

  internal fun logLaunch(step: String, extra: String = "") {
    try {
      val started = if (Build.VERSION.SDK_INT >= 24) Process.getStartElapsedRealtime() else 0L
      val uptime = SystemClock.elapsedRealtime() - started
      val thread = if (Looper.getMainLooper().thread === Thread.currentThread()) "main" else "other"
      Log.i(TAG, "launch $step uptimeMs=$uptime thread=$thread$extra")
    } catch (_: Throwable) {
    }
  }

  // Actions

  private fun run(sessionId: String, requestId: String, action: String, argsJson: String) {
    val envelope = try {
      success(dispatch(action, argsJson))
    } catch (e: ActionError) {
      failure(e.code, e.message ?: e.code)
    } catch (t: Throwable) {
      failure(NATIVE_ERROR, t.message ?: t.javaClass.simpleName)
    }
    respond(sessionId, requestId, action, envelope)
  }

  private fun dispatch(action: String, argsJson: String): JSONObject {
    if (action !in ACTIONS) throw ActionError(UNKNOWN_ACTION, "Unknown action: $action")
    val args = try {
      JSONObject(argsJson)
    } catch (_: JSONException) {
      throw ActionError(INVALID_ARGUMENT, "Arguments are not a valid JSON object")
    }
    val context = appContext ?: throw ActionError(NATIVE_ERROR, "Bridge not initialized")
    return when (action) {
      "handshake" -> handshake(args)
      "configure" -> configure(context, args)
      "startScanning" -> {
        val sdk = sdk(context)
        sdk.listener = BearoundUnityBridge
        sdk.startScanning()
        status("accepted")
      }
      "stopScanning" -> {
        sdk(context).stopScanning()
        status("accepted")
      }
      else -> status("reached").put("isScanning", sdk(context).isScanning)
    }
  }

  private fun handshake(args: JSONObject): JSONObject {
    val requested = args.opt("protocolVersion") as? Number
      ?: throw ActionError(INVALID_ARGUMENT, "protocolVersion is required")
    if (requested.toDouble() != PROTOCOL_VERSION.toDouble()) {
      throw ActionError(PROTOCOL_MISMATCH, "Protocol version $requested is not supported")
    }
    return status("reached")
      .put("protocolVersion", PROTOCOL_VERSION)
      .put("bridgeVersion", BRIDGE_VERSION)
      .put("nativeSdkVersion", io.bearound.sdk.BuildConfig.SDK_VERSION)
      .put("platform", "android")
  }

  private fun configure(context: Context, config: JSONObject): JSONObject {
    val businessToken = (if (config.isNull("businessToken")) "" else config.optString("businessToken", "")).trim()
    if (businessToken.isEmpty()) throw ActionError(INVALID_ARGUMENT, "Business token is required")

    val precision = mapScanPrecision(config.optString("scanPrecision", "high"))
    val maxQueued = mapMaxQueuedPayloads(config.optInt("maxQueuedPayloads", 100))
    val periodicEnabled = config.optBoolean("periodicReconciliationEnabled", true)
    val periodicInterval = config.optLong("periodicReconciliationIntervalMs", 20L * 60L * 1000L)
    val periodicScanDuration = config.optLong("periodicScanDurationMs", 12_000L)
    val heartbeat = config.optLong("presenceHeartbeatIntervalMs", 5L * 60L * 1000L)
    val collectAdvertisingId = config.optBoolean("collectAdvertisingId", true)
    val collectLocation = config.optBoolean("collectLocation", true)
    val collectWifi = config.optBoolean("collectWifi", true)
    val adaptiveSampling = config.optBoolean("adaptiveSamplingEnabled", true)
    // Absent or null means "follow collectLocation / collectWifi", the SDK's own default.
    val collectMotionSensors: Boolean? =
      if (config.has("collectMotionSensors") && !config.isNull("collectMotionSensors")) {
        config.optBoolean("collectMotionSensors")
      } else {
        null
      }

    // An app calls configure() on every launch. When the SDK is already scanning with this
    // exact configuration (it restores itself when Android restarts the process), stopping
    // and restarting it would switch the scanner off and flush an empty sync in the middle
    // of a background wake-up. The scan is only cycled when something changed.
    val signature = listOf(
      businessToken, precision.name, maxQueued.name, periodicEnabled, periodicInterval,
      periodicScanDuration, heartbeat, collectAdvertisingId, collectLocation, collectWifi,
      adaptiveSampling, collectMotionSensors
    ).joinToString("|").hashCode().toString()
    val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
    val unchanged = prefs.getString(KEY_CONFIG_SIGNATURE, null) == signature

    val sdk = sdk(context)
    val restart = sdk.isScanning && !unchanged
    if (restart) sdk.stopScanning()

    sdk.listener = BearoundUnityBridge

    // Validation and clamping live in the native SDK (single source of truth).
    sdk.configure(
      businessToken = businessToken,
      scanPrecision = precision,
      maxQueuedPayloads = maxQueued,
      technology = TECHNOLOGY,
      periodicReconciliationEnabled = periodicEnabled,
      periodicReconciliationIntervalMillis = periodicInterval,
      periodicScanDurationMillis = periodicScanDuration,
      presenceHeartbeatIntervalMillis = heartbeat,
      collectAdvertisingId = collectAdvertisingId,
      collectLocation = collectLocation,
      collectWifi = collectWifi,
      adaptiveSamplingEnabled = adaptiveSampling,
      collectMotionSensors = collectMotionSensors
    )
    prefs.edit().putString(KEY_CONFIG_SIGNATURE, signature).apply()

    if (restart) sdk.startScanning()
    return status("accepted")
  }

  private fun mapScanPrecision(value: String): ScanPrecision = when (value.lowercase(Locale.US)) {
    "high" -> ScanPrecision.HIGH
    "low" -> ScanPrecision.LOW
    else -> ScanPrecision.MEDIUM
  }

  private fun mapMaxQueuedPayloads(value: Int): MaxQueuedPayloads = when (value) {
    50 -> MaxQueuedPayloads.SMALL
    200 -> MaxQueuedPayloads.LARGE
    500 -> MaxQueuedPayloads.XLARGE
    else -> MaxQueuedPayloads.MEDIUM
  }

  // BeAroundSDK.getInstance() must run on the main Looper. A failure inside the posted
  // runnable would be an uncaught main-thread crash, so it is captured and rethrown on
  // the calling thread, where it becomes a NATIVE_ERROR response.
  private fun sdk(context: Context): BeAroundSDK {
    if (Looper.myLooper() == Looper.getMainLooper()) return BeAroundSDK.getInstance(context)
    var instance: BeAroundSDK? = null
    var failure: Throwable? = null
    val done = CountDownLatch(1)
    android.os.Handler(Looper.getMainLooper()).post {
      try {
        instance = BeAroundSDK.getInstance(context)
      } catch (t: Throwable) {
        failure = t
      } finally {
        done.countDown()
      }
    }
    done.await()
    failure?.let { throw RuntimeException("BeAroundSDK.getInstance failed", it) }
    return instance!!
  }

  // Responses

  private fun status(value: String): JSONObject = JSONObject().put("status", value)

  private fun success(result: JSONObject): String =
    JSONObject().put("ok", true).put("result", result).toString()

  private fun failure(code: String, message: String): String =
    JSONObject()
      .put("ok", false)
      .put("error", JSONObject().put("code", code).put("message", message))
      .toString()

  private fun respond(sessionId: String, requestId: String, action: String, envelope: String) {
    try {
      BearoundUnityBridge.emitResponse(sessionId, requestId, action, envelope)
    } catch (_: Throwable) {
    }
  }

  private val ACTIONS = setOf("handshake", "configure", "startScanning", "stopScanning", "isScanning")
}
