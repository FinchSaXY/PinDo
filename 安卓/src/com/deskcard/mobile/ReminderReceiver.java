package com.deskcard.mobile;

import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.time.DateTimeException;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.util.HashMap;
import java.util.Map;

public final class ReminderReceiver extends BroadcastReceiver {
    private static final String CHANNEL = "task_alerts";
    private static final String ENABLED = "phone_alerts";

    @Override public void onReceive(Context context, Intent intent) {
        PendingResult pending = goAsync();
        MainActivity.refreshAlerts(context, pending::finish);
    }

    private static SharedPreferences prefs(Context context) {
        return context.getSharedPreferences("phone_reminders", Context.MODE_PRIVATE);
    }

    static boolean enabled(Context context) { return prefs(context).getBoolean(ENABLED, false); }
    static void enable(Context context, boolean value) {
        prefs(context).edit().putBoolean(ENABLED, value).apply();
        MainActivity.refreshAlerts(context, () -> {});
    }

    static final class Plan {
        final TaskData data;
        final Map<String,Long> seen = new HashMap<>();
        final Map<String,JsonObject> alerts = new HashMap<>();
        long next = Long.MAX_VALUE;

        Plan(TaskData data, Map<String,?> previous, long now) {
            this.data = data;
            scan(data.tasks, previous, now);
        }

        void scan(JsonArray tasks, Map<String,?> previous, long now) {
            for (JsonElement entry : tasks) {
                JsonObject item = entry.getAsJsonObject();
                scan(TaskData.children(item), previous, now);
                if (!NoticeDraft.enabled(item) || data.isDone(item)) continue;
                String date = TaskData.dueDate(item);
                String clock = NoticeDraft.text(item, "DueTime");
                if (date == null || !clock.matches("[0-9]{2}:[0-9]{2}")) continue;
                long start;
                try {
                    start = LocalDateTime.parse(date + "T" + clock).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli();
                } catch (DateTimeException invalid) { continue; }
                String id = NoticeDraft.text(item, "Id");
                if (now > start + 30 * 60_000L) continue;
                if (Long.valueOf(start).equals(previous.get(id))) { seen.put(id,start); continue; }
                long when = start - NoticeDraft.lead(item) * 60_000L;
                if (when > now) next = Math.min(next, when);
                else {
                    seen.put(id, start);
                    alerts.put(id, item);
                }
            }
        }
    }

    // Called on the same serial worker as file commits and alarm delivery. One
    // alarm at a time, never task text in a broadcast or a notification intent.
    static void update(Context context, TaskData data) {
        try {
            AlarmManager alarm = context.getSystemService(AlarmManager.class);
            NotificationManager notifications = context.getSystemService(NotificationManager.class);
            if (alarm == null || notifications == null) return;
            PendingIntent trigger = PendingIntent.getBroadcast(context, 1, new Intent(context, ReminderReceiver.class),
                    PendingIntent.FLAG_IMMUTABLE);
            if (!enabled(context) || !notifications.areNotificationsEnabled()) {
                alarm.cancel(trigger);
                return;
            }
            SharedPreferences marks = context.getSharedPreferences("delivered_reminders", Context.MODE_PRIVATE);
            Plan plan = new Plan(data, marks.getAll(), System.currentTimeMillis());
            if (plan.next == Long.MAX_VALUE) alarm.cancel(trigger);
            else alarm.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, plan.next, trigger);

            if (!plan.alerts.isEmpty()) {
                notifications.createNotificationChannel(new NotificationChannel(
                        CHANNEL, "任务提醒", NotificationManager.IMPORTANCE_HIGH));
                if (notifications.getNotificationChannel(CHANNEL).getImportance() == NotificationManager.IMPORTANCE_NONE)
                    return;
                Intent open = new Intent(context, MainActivity.class).setAction(Intent.ACTION_MAIN)
                    .addCategory(Intent.CATEGORY_LAUNCHER).setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED);
                PendingIntent show = PendingIntent.getActivity(context, 0, open, PendingIntent.FLAG_IMMUTABLE);
                int icon = context.getResources().getIdentifier("ic_alarm", "drawable", context.getPackageName());
                if (icon == 0) icon = android.R.drawable.ic_popup_reminder;
                for (Map.Entry<String,JsonObject> alert : plan.alerts.entrySet()) {
                    JsonObject item = alert.getValue();
                    String place = NoticeDraft.text(item,"Location");
                    String body = TaskData.dueDate(item) + " " + NoticeDraft.text(item,"DueTime")
                            + (place.isEmpty() ? "" : " · " + place);
                    notifications.notify(alert.getKey(), 1, new Notification.Builder(context, CHANNEL)
                        .setSmallIcon(icon).setContentTitle(NoticeDraft.text(item,"Title"))
                        .setContentText(body).setStyle(new Notification.BigTextStyle().bigText(body))
                        .setVisibility(Notification.VISIBILITY_PRIVATE).setAutoCancel(true)
                        .setContentIntent(show).setCategory(Notification.CATEGORY_REMINDER).build());
                }
            }
            SharedPreferences.Editor change = marks.edit().clear();
            for (Map.Entry<String,Long> mark : plan.seen.entrySet()) change.putLong(mark.getKey(), mark.getValue());
            change.commit();
        } catch (RuntimeException ignored) {
            // Notification or device policy failures never fail an already committed task.
        }
    }
}
