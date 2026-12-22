package com.deskcard.mobile;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

/** Windows-compatible optional fields. Preserve untouched legacy extension data. */
final class NoticeDraft {
    final CardDraft draft;
    final NoticeParser.Result result;

    NoticeDraft(TaskData source, String selectedCategory, NoticeParser.Result result) {
        this.result = result;
        draft = new CardDraft(source,null,null,selectedCategory,"all");
        fill(draft,result);
    }

    static String text(JsonObject item, String field) {
        JsonElement value = item.get(field);
        return value != null && value.isJsonPrimitive() ? value.getAsString() : "";
    }

    static void fill(CardDraft draft, NoticeParser.Result result) {
        String due = result.date.isEmpty() ? null : result.date;
        draft.suggestCategory(result.title, result.categoryId);
        draft.finish(result.title, due, 0, "");
        apply(draft.task(), due, due == null ? "" : result.time, result.location,
            result.source, result.reminderEnabled, result.leadMinutes);
    }

    static int lead(JsonObject item) {
        try {
            int value = Integer.parseInt(text(item, "ReminderLeadMinutes"));
            return Math.max(0, Math.min(1440, value));
        } catch (NumberFormatException missing) { return 0; }
    }

    static boolean enabled(JsonObject item) {
        return Boolean.parseBoolean(text(item, "ReminderEnabled"));
    }

    static void set(JsonObject task, String field, String value) {
        if (value == null || value.trim().isEmpty()) task.remove(field);
        else task.addProperty(field, value);
    }

    static void apply(JsonObject item, String due, String time, String place,
                      String source, boolean enabled, int lead) {
        String clock = time.trim().replace('：', ':');
        if (!clock.isEmpty()) {
            if (due == null) throw new IllegalArgumentException("请先选择到期日，或清空时刻");
            if (!clock.matches("(?:[01]?[0-9]|2[0-3]):[0-5][0-9]"))
                throw new IllegalArgumentException("请使用 24 小时制，例如 14:30");
            if (clock.length() == 4) clock = "0" + clock;
        }
        set(item, "DueTime", clock);
        set(item, "Location", place.trim());
        set(item, "SourceText", source);
        if (enabled && !clock.isEmpty()) item.addProperty("ReminderEnabled", true);
        else item.remove("ReminderEnabled");
        if (lead > 0 && lead <= 1440 && !clock.isEmpty()) item.addProperty("ReminderLeadMinutes", lead);
        else item.remove("ReminderLeadMinutes");
    }

    static boolean duplicate(TaskData data, String source) {
        if (source.trim().isEmpty()) return false;
        for (JsonElement value : data.tasks) {
            JsonObject item = value.getAsJsonObject();
            if (text(item, "SourceText").trim().equals(source.trim()) && !data.isDone(item)) return true;
        }
        return false;
    }
}
