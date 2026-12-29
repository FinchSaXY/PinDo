package com.deskcard.mobile;

import android.app.Application;
import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;

public final class TaskApplication extends Application {
    private static final String PREFS = "local_diagnostic";
    private static final String LAST_ERROR = "last_error";

    @Override public void onCreate() {
        super.onCreate();
        SyncJob.cancelIfRemindersOff(this);
        Thread.UncaughtExceptionHandler handler = Thread.getDefaultUncaughtExceptionHandler();
        if (handler == null) return;
        Thread.setDefaultUncaughtExceptionHandler((thread, error) -> {
            try {
                if (!(error instanceof OutOfMemoryError)) {
                    String version = getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
                    String report = CrashReport.describe(error, Build.VERSION.SDK_INT, version);
                    preferences(this).edit().putString(LAST_ERROR, report).commit();
                }
            } catch (Exception | LinkageError ignored) {
                // Always delegate to the platform, even if storage is unavailable.
            } finally {
                handler.uncaughtException(thread, error);
            }
        });
    }

    private static SharedPreferences preferences(Context context) {
        return context.getSharedPreferences(PREFS, MODE_PRIVATE);
    }

    static String previousError(Context context) {
        try { return preferences(context).getString(LAST_ERROR, null); }
        catch (RuntimeException unavailable) { return null; }
    }

    static void clearError(Context context) {
        preferences(context).edit().remove(LAST_ERROR).apply();
    }
}
