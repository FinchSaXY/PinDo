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

    static boolean schedule(Context context, boolean enabled) {
        JobScheduler scheduler = context.getSystemService(JobScheduler.class);
        if (scheduler == null) return false;
        if (!enabled) {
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
        return true;
    }
}
