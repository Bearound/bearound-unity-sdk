package io.bearound.unity.proof;

import android.app.Activity;
import android.app.ActivityManager;
import android.app.Application;
import android.app.ApplicationStartInfo;
import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Process;
import android.os.SystemClock;
import java.util.List;

/** Proof-only observation before Application.onCreate and the first Activity. */
public final class ProofLifecycleProvider extends ContentProvider {
    private static volatile long providerUptime;
    private static volatile long providerWall;
    private static volatile long providerElapsed;
    private static volatile long firstActivityUptime;
    private static volatile long firstActivityWall;
    private static volatile long firstActivityElapsed;
    private static volatile boolean registered;

    @Override public boolean onCreate() {
        try {
            Context context = getContext();
            if (context == null || !(context.getApplicationContext() instanceof Application)) return false;
            Application application = (Application) context.getApplicationContext();
            providerUptime = SystemClock.uptimeMillis();
            providerWall = System.currentTimeMillis();
            providerElapsed = SystemClock.elapsedRealtime();
            application.registerActivityLifecycleCallbacks(new Application.ActivityLifecycleCallbacks() {
                @Override public void onActivityPreCreated(Activity activity, Bundle state) {
                    if (firstActivityUptime == 0) {
                        firstActivityWall = System.currentTimeMillis();
                        firstActivityElapsed = SystemClock.elapsedRealtime();
                        firstActivityUptime = SystemClock.uptimeMillis();
                    }
                }
                @Override public void onActivityCreated(Activity activity, Bundle state) {}
                @Override public void onActivityStarted(Activity activity) {}
                @Override public void onActivityResumed(Activity activity) {}
                @Override public void onActivityPaused(Activity activity) {}
                @Override public void onActivityStopped(Activity activity) {}
                @Override public void onActivitySaveInstanceState(Activity activity, Bundle state) {}
                @Override public void onActivityDestroyed(Activity activity) {}
            });
            registered = true;
            return true;
        } catch (Throwable ignored) {
            return false;
        }
    }

    /** Returns a conservative Unix-ms interval observed without an Activity, or two zeros. */
    public static long[] nativeWakeWindow(Context context) {
        if (Build.VERSION.SDK_INT < 36 || !registered || firstActivityUptime <= providerUptime) return new long[] {0, 0};
        try {
            ActivityManager manager = (ActivityManager) context.getSystemService(Context.ACTIVITY_SERVICE);
            if (manager == null) return new long[] {0, 0};
            List<ApplicationStartInfo> starts = manager.getHistoricalProcessStartReasons(0);
            boolean backgroundStart = false;
            boolean observedActivityLaunch = false;
            int pid = Process.myPid();
            String processName = Application.getProcessName();
            for (ApplicationStartInfo start : starts) {
                if (start.getPid() != pid || !processName.equals(start.getProcessName())) continue;
                int component = start.getStartComponent();
                if (component == ApplicationStartInfo.START_COMPONENT_ACTIVITY) {
                    Long launch = start.getStartupTimestamps().get(ApplicationStartInfo.START_TIMESTAMP_LAUNCH);
                    if (launch == null) continue;
                    long launchUptime = launch / 1000000L;
                    // A launch already in progress before this provider belongs to ordinary startup.
                    // Require a later warm/hot launch before the first Activity callback we observed.
                    if (launchUptime < providerUptime || launchUptime > firstActivityUptime) continue;
                    int type = start.getStartType();
                    if (type == ApplicationStartInfo.START_TYPE_COLD) return new long[] {0, 0};
                    if (type == ApplicationStartInfo.START_TYPE_WARM || type == ApplicationStartInfo.START_TYPE_HOT) {
                        observedActivityLaunch = true;
                    }
                } else if (start.getStartType() == ApplicationStartInfo.START_TYPE_COLD &&
                    (component == ApplicationStartInfo.START_COMPONENT_BROADCAST ||
                     component == ApplicationStartInfo.START_COMPONENT_SERVICE ||
                     component == ApplicationStartInfo.START_COMPONENT_CONTENT_PROVIDER)) {
                    backgroundStart = true;
                }
            }
            if (!backgroundStart || !observedActivityLaunch) return new long[] {0, 0};
            long elapsedWindow = firstActivityElapsed - providerElapsed;
            long wallWindow = firstActivityWall - providerWall;
            // Elapsed realtime includes sleep. Reject clock corrections before assigning state timestamps.
            if (wallWindow <= 0 || Math.abs(wallWindow - elapsedWindow) > 1000L) return new long[] {0, 0};
            return new long[] {providerWall, firstActivityWall};
        } catch (Throwable ignored) {
            return new long[] {0, 0};
        }
    }

    @Override public Cursor query(Uri uri, String[] projection, String selection, String[] args, String order) { return null; }
    @Override public String getType(Uri uri) { return null; }
    @Override public Uri insert(Uri uri, ContentValues values) { return null; }
    @Override public int delete(Uri uri, String selection, String[] args) { return 0; }
    @Override public int update(Uri uri, ContentValues values, String selection, String[] args) { return 0; }
}
