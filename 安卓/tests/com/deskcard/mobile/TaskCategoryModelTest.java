package com.deskcard.mobile;

import java.time.LocalDate;
import java.util.Objects;

/** Standalone JVM checks. Run together with NoticeParserTest. */
public final class TaskCategoryModelTest {
    private static void expect(String expected, String text) {
        String actual = TaskCategoryModel.predict(text);
        if (!Objects.equals(expected, actual))
            throw new AssertionError(text + " -> " + actual + ", expected " + expected);
    }

    public static void main(String[] args) {
        expect("personal", "明天下午去超市买菜");
        expect("research", "周末整理论文和参考文献");
        expect("research", "ZOTERO");
        expect("work", "核对客户报价单");
        expect(null, "到时候再提醒我一下");
        expect(null, "明天三点之前弄好，急");
        expect(null, "论1文");
        expect(null, null);
        expect(null, "  ");
        expect(null, "💡");
        expect(null, "核对客户报价单" + "x".repeat(4096));

        LocalDate today = LocalDate.of(2026, 12, 21);
        NoticeParser.Result item = NoticeParser.parse("今晚6点提醒我带麦片", today);
        if (!"personal".equals(item.categoryId) || !"带麦片".equals(item.title)
                || !today.toString().equals(item.date) || !"18:00".equals(item.time)
                || !item.reminderEnabled || item.leadMinutes != 0)
            throw new AssertionError(item.title + " -> " + item.categoryId + " " + item.date + " " + item.time);
        if (NoticeParser.parse("到时候再提醒我一下", today).categoryId != null)
            throw new AssertionError("An uncertain prediction must not turn into a work suggestion");
        String notice = "关于召开部门工作例会的通知\n请大家明天下午准时到场。\n会议时间：3:00\n地点：行政楼大会议室";
        NoticeParser.Result meeting = NoticeParser.parse(notice, today);
        if (meeting.evidence.isEmpty() || !"work".equals(meeting.categoryId))
            throw new AssertionError("Multi-line notices should use the full source for classification");
        System.out.println("Task category checks passed.");
    }
}
