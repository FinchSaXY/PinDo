package com.deskcard.mobile;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;

import java.util.function.Consumer;

public final class SyncJob extends JobService {
    private static final int ID = 0x44435331;
    private static final long INTERVAL = 15 * 60_000L;
    private Consumer<Boolean> completion;

    // Older versions persisted this job for every synced account, even without reminders.
    static boolean cancelIfRemindersOff(Context context) {
        try {
            if (ReminderReceiver.enabled(context)) return false;
            schedule(context, false);
        } catch (RuntimeException ignored) {
            // Skip background access if the preference or scheduler is unavailable.
        }
        return true;
    }

    static boolean schedule(Context context, boolean syncEnabled) {
        JobScheduler scheduler = context.getSystemService(JobScheduler.class);
        if (scheduler == null) return false;
        if (!syncEnabled || !ReminderReceiver.enabled(context)) {
            scheduler.cancel(ID);
        } else if (scheduler.getPendingJob(ID) == null) {
            JobInfo periodic = new JobInfo.Builder(ID, new ComponentName(context, SyncJob.class))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                .setPeriodic(INTERVAL)
                .setPersisted(true)
                .build();
            return scheduler.schedule(periodic) == JobScheduler.RESULT_SUCCESS;
        }
        return true;
    }

    @Override
    public boolean onStartJob(JobParameters parameters) {
        if (cancelIfRemindersOff(this)) return false;
        completion = retry -> {
            completion = null;
            jobFinished(parameters, retry);
        };
        MainActivity.backgroundSync(getApplicationContext(), completion);
        return true;
    }

    @Override
    public boolean onStopJob(JobParameters parameters) {
        MainActivity.cancelBackgroundSync(completion);
        completion = null;
        return ReminderReceiver.enabled(this);
    }
}
