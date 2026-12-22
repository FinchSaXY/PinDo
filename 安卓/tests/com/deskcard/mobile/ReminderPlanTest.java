package com.deskcard.mobile;

import com.google.gson.JsonObject;
import com.deskcard.mobile.ReminderReceiver.Plan;
import java.time.LocalDate;
import java.time.ZoneId;
import java.util.Collections;
import static com.deskcard.mobile.ReminderReceiver.*;

public final class ReminderPlanTest {
    private static final String DAY = "2029-05-08";
    private static final long MINUTE = 60_000L;
    private static int checks;

    private static long at(int hour, int minute) {
        return LocalDate.parse(DAY).atStartOfDay().plusHours(hour).plusMinutes(minute)
                .atZone(ZoneId.systemDefault()).toInstant().toEpochMilli();
    }

    private static void check(boolean ok, String label) {
        checks++;
        if (!ok) throw new AssertionError(label);
    }

    private static Plan plan(TaskData board, long now, int levels) {
        return new Plan(board, Collections.emptyMap(), now, levels);
    }

    private static void only(Plan plan, JsonObject task, boolean overdue, String label) {
        String id = task.get("Id").getAsString();
        check(plan.alerts.size() == 1 && plan.alerts.containsKey(id)
                && plan.overdue.contains(id) == overdue, label);
    }

    private static void period(String title, int hour) {
        TaskData board = TaskData.empty();
        JsonObject task = board.addTask(null, title, DAY, 0);
        String original = task.toString();
        long when = at(hour, 0);
        Plan before = plan(board, when - 1, ALL);
        check(before.alerts.isEmpty() && before.next == when, "next check " + title);
        Plan due = new Plan(board, before.seen, when);
        only(due, task, true, title);
        check(new Plan(board, due.seen, when + MINUTE).alerts.isEmpty(), "deduplicate " + title);
        check(original.equals(task.toString()), "no invented task time " + title);
    }

    private static void dateOnly() {
        for (String title : new String[]{"明早取快递", "早上取快递", "上午寄信"}) period(title, 12);
        period("中午取餐", 14);
        period("下午整理会议纪要", 18);
        period("傍晚散步", 20);
        period("晚上读书", 22);
        period("今晚读书", 22);
        for (String title : new String[]{"买牛奶", "下午茶订位", "上午或下午寄信"}) period(title, 24 + 9);

        TaskData board = TaskData.empty();
        JsonObject parent = board.addTask(null, "整理物品", null, 0);
        JsonObject step = board.addTask(parent, "早上取快递", DAY, 0);
        parent.addProperty("Expanded", false);
        long noon = at(12, 0);
        check(plan(board, noon, TIMED | MEETINGS).next == Long.MAX_VALUE, "no alarm when overdue muted");
        only(plan(board, noon + 120 * MINUTE, OVERDUE), step, true, "catch up within two hours");
        check(plan(board, noon + 120 * MINUTE + 1, ALL).alerts.isEmpty(), "no stale reminder");
        Plan seen = plan(board, noon, ALL);
        board.editTask(step, "下午取快递", DAY, 0);
        only(new Plan(board, seen.seen, at(18, 0)), step, true, "rescheduled period");
        board.setDone(step, true);
        Plan complete = plan(board, at(18, 0), ALL);
        check(complete.alerts.isEmpty() && complete.next == Long.MAX_VALUE, "finished step and undated parent");
    }

    private static void timed() {
        TaskData board = TaskData.empty();
        JsonObject task = board.addTask(null, "提交会议材料", DAY, 0);
        NoticeDraft.apply(task, DAY, "23:45", "", "明天召开工作会议，请提前提交会议材料。", true, 10);
        long first = at(23, 35), late = at(24, 15);
        check(plan(board, first, MEETINGS).alerts.isEmpty(), "meeting materials are ordinary work");
        Plan normal = plan(board, first, ALL);
        only(normal, task, false, "advance reminder");
        check(normal.next == late, "overdue across midnight");
        Plan start = new Plan(board, normal.seen, at(23, 45));
        check(start.alerts.isEmpty() && start.next == late, "no repeat at deadline");
        Plan overdue = new Plan(board, start.seen, late);
        only(overdue, task, true, "separate overdue reminder");
        check(new Plan(board, overdue.seen, late + 1).alerts.isEmpty(), "no repeat after refresh");
        only(plan(board, late, ALL), task, true, "coalesced after sleep");
        check(plan(board, first, OVERDUE).next == late, "overdue alone can wake");
        only(plan(board, late, OVERDUE), task, true, "timed category muted");
        only(plan(board, first, TIMED), task, false, "ordinary timed alone");
        check(plan(board, first, 0).alerts.isEmpty() && plan(board, first, 0).next == Long.MAX_VALUE, "all muted");
        board.setDone(task, true);
        check(new Plan(board, normal.seen, late).alerts.isEmpty(), "completed after first alert");
        board.setDone(task, false);
        task.addProperty("ReminderEnabled", false);
        check(plan(board, first, ALL).next == Long.MAX_VALUE && plan(board, late, ALL).alerts.isEmpty(), "task muted");
    }

    private static void meeting(String title, String source) {
        TaskData board = TaskData.empty();
        JsonObject task = board.addTask(null, title, DAY, 0);
        NoticeDraft.apply(task, DAY, "10:00", "", source, true, 15);
        long start = at(10, 0);
        Plan alert = plan(board, start - 15 * MINUTE, MEETINGS);
        only(alert, task, false, title);
        for (int offset : new int[]{-10, 0, 1, 30, 60}) {
            alert = new Plan(board, alert.seen, start + offset * MINUTE);
            check(alert.alerts.isEmpty() && alert.next == Long.MAX_VALUE, "meeting must not repeat " + title);
        }
        check(plan(board, start, TIMED | OVERDUE).alerts.isEmpty(), "meeting category muted " + title);
        check(plan(board, start + MINUTE, ALL).alerts.isEmpty(), "no late meeting on startup " + title);
    }

    public static void main(String[] args) {
        dateOnly();
        timed();
        meeting("工作例会", "明天召开工作例会");
        meeting("教师培训", "培训时间：明天10:00");
        meeting("参会", "");
        meeting("开个会", "明天上午十点开个会");
        meeting("下午开个会", "");
        meeting("本校科研诚信与实践", "关于举办本校科研诚信与实践专题培训的通知");
        meeting("科研诚信与实践", "讲座主题：科研诚信与实践 讲座时间：明天10:00");
        System.out.println("PASS " + checks + " Android reminder plan checks");
    }
}
