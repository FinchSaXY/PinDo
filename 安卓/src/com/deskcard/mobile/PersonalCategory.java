package com.deskcard.mobile;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

import java.text.Normalizer;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.regex.Pattern;

/** Read-only suggestions based on the current board. No cache, cross-board state or implicit defaults. */
final class PersonalCategory {
    private static final String[] BUILT_INS = {"personal", "work", "research"};
    private static final Pattern SEPARATORS = Pattern.compile("[^A-Za-z0-9\u4e00-\u9fff]+");
    private static final Pattern PREFIX = Pattern.compile(
            "^(?:(?:提醒我|帮我|记得|别忘了|今天|明天|后天|早上|上午|中午|下午|晚上|今晚|明早|准备|整理|提交|更新|处理|检查|完成|购买|买|拿|带|去)(?=..))+");
    private static final Pattern DIGITS = Pattern.compile("[0-9]+");
    private static final Set<String> COMMON = new HashSet<>(Arrays.asList(
            "提醒 记得 今天 明天 后天 上午 下午 晚上 准备 整理 提交 更新 处理 检查 完成 资料 材料 文件 东西 一下 相关 工作 任务".split(" ")));
    private static final double EPS = 1e-9;

    private static String key(String text, boolean title) {
        if (text == null || text.length() > 512) return "";
        // Match .NET Normalize's rejection of unpaired UTF-16 surrogates.
        for (int i = 0; i < text.length(); i++) {
            char c = text.charAt(i);
            if (!Character.isSurrogate(c)) continue;
            i++;
            if (i == text.length() || !Character.isSurrogatePair(c, text.charAt(i))) return "";
        }
        String normalized = Normalizer.normalize(text, Normalizer.Form.NFKC);
        // Filter first so Unicode casing cannot introduce new ASCII letters (e.g. İ).
        String key = SEPARATORS.matcher(normalized).replaceAll("").toLowerCase(Locale.ROOT);
        if (title) key = PREFIX.matcher(key).replaceFirst("");
        return key.length() < 2 || DIGITS.matcher(key).matches() ? "" : key;
    }

    // .NET Trim and IsNullOrWhiteSpace also cover Unicode spaces and next-line.
    private static boolean space(char c) {
        return (c >= '\t' && c <= '\r') || c == '\u0085' || Character.isSpaceChar(c);
    }

    private static String trim(String value) {
        if (value == null) return "";
        int start = 0, end = value.length();
        while (start < end && space(value.charAt(start))) start++;
        while (end > start && space(value.charAt(end - 1))) end--;
        return value.substring(start, end);
    }

    // TaskData.categoryId recovers deleted categories for display. Never teach that fallback.
    private static String storedId(JsonObject item) {
        String id = trim(TaskData.string(item, "CategoryId"));
        if (!id.isEmpty()) return id.toLowerCase(Locale.ROOT);
        int code = TaskData.integer(item, "Category", 0, 2, -1);
        return code < 0 ? null : BUILT_INS[code];
    }

    private static long feedback(JsonObject item) {
        JsonElement value = item.get("CategoryFeedback");
        if (value == null || value.isJsonNull()) return 0;
        if (!value.isJsonPrimitive() || !value.getAsJsonPrimitive().isNumber()) return -1;
        try { return value.getAsBigDecimal().longValueExact(); }
        catch (ArithmeticException | NumberFormatException invalid) { return -1; }
    }

    private static final class Sample {
        String id;
        final long time;

        Sample(String id, long time) {
            this.id = id;
            this.time = time;
        }
    }

    private static Map<String, Sample> samples(TaskData board, Set<String> available) {
        Map<String, Sample> result = new HashMap<>();
        for (JsonElement value : board.tasks) {
            if (!value.isJsonObject()) continue;
            JsonObject item = value.getAsJsonObject();
            long time = feedback(item);
            if (time < 0) continue;
            String id = storedId(item);
            if (!available.contains(id)) continue;
            if (time == 0 && "work".equals(id) && !trim(TaskData.string(item, "SourceText")).isEmpty()) continue;
            String title = key(TaskData.string(item, "Title"), true);
            if (title.isEmpty()) continue;
            Sample previous = result.get(title);
            if (previous == null || time > previous.time) result.put(title, new Sample(id, time));
            else if (time == previous.time && !id.equals(previous.id)) previous.id = null;
        }
        return result;
    }

    private static void pairs(String key, Set<String> result) {
        result.clear();
        for (int i = 1; i < key.length(); i++) {
            if (Character.isDigit(key.charAt(i - 1)) && Character.isDigit(key.charAt(i))) continue;
            String pair = key.substring(i - 1, i + 1);
            if (!COMMON.contains(pair)) result.add(pair);
        }
    }

    private static final class Votes {
        double first, second;

        void add(double score) {
            if (score > first) {
                second = first;
                first = score;
            } else if (score > second) second = score;
        }

        double total() { return first + 0.20 * second; }
    }

    static String predict(TaskData board, String title) {
        String query = key(title, true);
        if (board == null || query.isEmpty()) return null;
        List<Profiles.Option> options = new Profiles(board).categories();
        Set<String> available = new HashSet<>();
        String named = null;
        int longest = 0;
        for (Profiles.Option option : options) {
            available.add(option.id);
            if (!option.custom) continue;
            String name = key(option.name, false);
            if (name.isEmpty() || !query.contains(name)) continue;
            if (name.length() > longest) {
                longest = name.length();
                named = option.id;
            } else if (name.length() == longest) named = null;
        }
        Set<String> target = new HashSet<>();
        pairs(query, target);
        if (target.isEmpty()) return named;
        Map<String, Sample> history = samples(board, available);
        Sample exact = history.get(query);
        if (exact != null && (exact.time > 0 || exact.id == null)) return exact.id;
        if (longest != 0) return named;
        if (exact != null) return exact.id;

        // Score distinct titles once, retaining only the two best matches per category.
        Map<String, Votes> scores = new HashMap<>();
        Set<String> seen = new HashSet<>();
        for (Map.Entry<String, Sample> entry : history.entrySet()) {
            Sample sample = entry.getValue();
            if (sample.id == null) continue;
            String candidate = entry.getKey();
            pairs(candidate, seen);
            int shared = 0;
            for (String pair : seen) if (target.contains(pair)) shared++;
            if (shared == 0) continue;
            boolean contains = candidate.contains(query) || query.contains(candidate);
            if (!contains && shared == 1) continue;
            double score = 2.0 * shared / (seen.size() + target.size());
            if (contains) score = Math.max(0.80, score);
            if (score + EPS < 0.45) continue;
            scores.computeIfAbsent(sample.id, ignored -> new Votes()).add(score * (sample.time > 0 ? 1 : 0.8));
        }
        Votes top = new Votes();
        String winner = null;
        for (Map.Entry<String, Votes> entry : scores.entrySet()) {
            double score = entry.getValue().total();
            if (score > top.first) winner = entry.getKey();
            top.add(score);
        }
        return top.first + EPS >= 0.60 && top.first - top.second + EPS >= 0.12 ? winner : null;
    }
}
