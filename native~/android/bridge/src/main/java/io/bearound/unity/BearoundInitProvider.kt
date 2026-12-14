package io.bearound.unity

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.net.Uri
import android.os.SystemClock
import android.util.Log
import io.bearound.sdk.BeAroundSDK

/**
 * Process-start wiring.
 *
 * Android starts the app process without any Activity when a background scan, a boot
 * receiver or a push wakes it up. The Unity runtime is not loaded in that process, so the
 * SDK would have no listener and its events would be lost. Providers are created before
 * `Application.onCreate` in every process start, which makes this the earliest hook an
 * AAR can have without an Application class.
 */
class BearoundInitProvider : ContentProvider() {

  override fun onCreate(): Boolean {
    BearoundUnity.logLaunch("provider_created")
    val context = context?.applicationContext ?: return false
    try {
      BearoundUnity.init(context)
      val started = SystemClock.elapsedRealtime()
      val sdk = BeAroundSDK.getInstance(context)
      BearoundUnity.logLaunch("sdk_first_access", " tookMs=${SystemClock.elapsedRealtime() - started}")
      if (sdk.listener == null) {
        sdk.listener = BearoundUnityBridge
        BearoundUnity.logLaunch("listener_set")
      }
    } catch (t: Throwable) {
      // Never take the host down at process start.
      Log.w("BearoundUnity", "Process-start wiring failed", t)
    }
    return true
  }

  override fun query(
    uri: Uri,
    projection: Array<out String>?,
    selection: String?,
    selectionArgs: Array<out String>?,
    sortOrder: String?
  ): Cursor? = null

  override fun getType(uri: Uri): String? = null

  override fun insert(uri: Uri, values: ContentValues?): Uri? = null

  override fun delete(uri: Uri, selection: String?, selectionArgs: Array<out String>?): Int = 0

  override fun update(
    uri: Uri,
    values: ContentValues?,
    selection: String?,
    selectionArgs: Array<out String>?
  ): Int = 0
}
