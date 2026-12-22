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
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;
import java.util.regex.Matcher;

public final class ReminderReceiver extends BroadcastReceiver {
    private static final String CHANNEL = "task_alerts";
    private static final String ENABLED = "phone_alerts";
    private static final String LEVELS = "alert_types";
    static final int MEETINGS = 1, TIMED = 2, OVERDUE = 4, ALL = MEETINGS | TIMED | OVERDUE;

    @Override public void onReceive(Context context, Intent intent) {
        PendingResult pending = goAsync();
        MainActivity.refreshAlerts(context, pending::finish);
    }

    private static SharedPreferences prefs(Context context) {
        return context.getSharedPreferences("phone_reminders", Context.MODE_PRIVATE);
    }

    static int levels(Context context) {
        SharedPreferences options = prefs(context);
        return options.getBoolean(ENABLED, false) ? options.getInt(LEVELS, ALL) & ALL : 0;
    }

    static boolean enabled(Context context) { return levels(context) != 0; }
    static void setLevels(Context context, int levels) {
        prefs(context).edit().putBoolean(ENABLED, levels != 0).putInt(LEVELS, levels).apply();
        MainActivity.refreshAlerts(context, () -> {});
    }

    static final class Plan {
        private static final long MINUTE = 60_000L;
        final Map<String,Long> seen = new HashMap<>();
        final Map<String,JsonObject> alerts = new HashMap<>();
        final Set<String> overdue = new HashSet<>();
        long next = Long.MAX_VALUE;

        Plan(TaskData data, Map<String,?> previous, long now) {
            this(data,previous,now,ALL);
        }

        Plan(TaskData data, Map<String,?> previous, long now, int levels) {
            // Keep marks across edits, completion and temporary category mutes.
            for (Map.Entry<String,?> mark : previous.entrySet()) {
                Object at = mark.getValue();
                if (at instanceof Long && (Long) at >= now - 2 * 24 * 60 * MINUTE)
                    seen.put(mark.getKey(),(Long) at);
            }
            if (levels != 0) scan(data,data.tasks,now,levels);
        }

        private static LocalDateTime periodEnd(String title, LocalDate day) {
            Matcher period = NoticeParser.PERIOD.matcher(title);
            if (period.find()) {
                String word = period.group();
                if (!period.find()) {
                    switch (word) {
                        case "早": case "早上": case "上午": return day.atTime(12,0);
                        case "中午": return day.atTime(14,0);
                        case "下午": return day.atTime(18,0);
                        case "傍晚": return day.atTime(20,0);
                        case "晚": case "晚上": return day.atTime(22,0);
                    }
                }
            }
            return day.plusDays(1).atTime(9,0);
        }

        private boolean ready(String key, long token, long when, long until, long now) {
            if (now > until || Long.valueOf(token).equals(seen.get(key))) return false;
            if (when > now) {
                next = Math.min(next, when);
                return false;
            }
            seen.put(key,token);
            return true;
        }

        private void scan(TaskData data, JsonArray tasks, long now, int levels) {
            for (JsonElement entry : tasks) {
                JsonObject item = entry.getAsJsonObject();
                scan(data,TaskData.children(item),now,levels);
                String date = TaskData.dueDate(item);
                if (date == null || data.isDone(item)) continue;
                String title = NoticeDraft.text(item,"Title");
                int lead = NoticeDraft.lead(item);
                boolean meeting = NoticeParser.reminderEvent(title,NoticeDraft.text(item,"SourceText"),lead);
                String id = NoticeDraft.text(item,"Id");
                String clock = NoticeDraft.text(item, "DueTime");
                long check;
                try {
                    if (clock.isEmpty()) {
                        if (meeting || (levels & OVERDUE) == 0) continue;
                        check = periodEnd(title,LocalDate.parse(date)).atZone(ZoneId.systemDefault())
                                .toInstant().toEpochMilli();
                    } else {
                        if (!NoticeDraft.enabled(item) || !clock.matches("[0-9]{2}:[0-9]{2}")) continue;
                        long start = LocalDateTime.parse(date + "T" + clock).atZone(ZoneId.systemDefault())
                                .toInstant().toEpochMilli();
                        check = start + 30 * MINUTE;
                        // Preserve legacy id/start marks. Never replay a meeting after its start minute.
                        if ((levels & (meeting ? MEETINGS : TIMED)) != 0 &&
                                ready(id,start,start - lead * MINUTE,
                                        meeting ? start + MINUTE - 1 : check,now))
                            alerts.put(id,item);
                    }
                } catch (DateTimeException invalid) { continue; }
                if (!meeting && (levels & OVERDUE) != 0 &&
                        ready("overdue:" + id,check,check,check + 120 * MINUTE,now)) {
                    // A delayed alarm may reach both stages at once. Show just the overdue one.
                    overdue.add(id);
                    alerts.put(id,item);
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
            int levels = levels(context);
            if (levels == 0 || !notifications.areNotificationsEnabled()) {
                alarm.cancel(trigger);
                return;
            }
            SharedPreferences marks = context.getSharedPreferences("delivered_reminders", Context.MODE_PRIVATE);
            Plan plan = new Plan(data, marks.getAll(), System.currentTimeMillis(),levels);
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
                    String body = (plan.overdue.contains(alert.getKey()) ? "仍未完成 · " : "")
                            + (TaskData.dueDate(item) + " " + NoticeDraft.text(item,"DueTime")).trim()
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
