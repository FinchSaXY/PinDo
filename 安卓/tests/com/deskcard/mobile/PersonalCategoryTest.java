package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import java.util.Locale;
import java.util.Objects;

/** Pure JVM tests with synthetic boards. No storage or global learning state. */
public final class PersonalCategoryTest {
    private static final long EARLIER = 1_780_000_000_000L;
    private static final long LATER = EARLIER + (1L << 32);
    private static int checked;

    private static void expect(TaskData data, String title, String expected) {
        JsonObject before = data.snapshot().deepCopy();
        String result = PersonalCategory.predict(data, title);
        if (!Objects.equals(expected, result))
            throw new AssertionError(title + " -> " + result + ", expected " + expected);
        if (!before.equals(data.snapshot())) throw new AssertionError("Predict changed the board");
        checked++;
    }

    private static JsonObject sample(TaskData data, String title, String category, long feedback) {
        JsonObject task = data.addTask(null, title, null, 0);
        new Profiles(data).setCategory(task, category);
        task.addProperty("CategoryFeedback", feedback);
        return task;
    }

    private static void customCategories() {
        TaskData data = TaskData.empty();
        Profiles profiles = new Profiles(data);
        String id = profiles.addCategory("社团编辑", null).id;
        expect(data, "准备社团编辑资料", id);
        JsonObject legacy = sample(data, "整理霜桥周刊", id, 0);
        legacy.remove("CategoryFeedback");
        legacy.addProperty("CategoryId", id.toUpperCase(Locale.ROOT));
        expect(data, "校对霜桥周刊", id);
        profiles.update(true, id, "校园出版", null, 1);
        expect(data, "准备社团编辑资料", null);
        expect(data, "准备校园出版资料", id);
        expect(data, "校对霜桥周刊", id);
        profiles.remove(true, id);
        expect(data, "校对霜桥周刊", null);
        expect(data, "准备校园出版资料", null);

        // A sync conflict may leave an orphan with Category = 1. It is not a work sample.
        data.tasks.add(legacy);
        expect(data, "整理霜桥周刊", null);
        legacy.addProperty("CategoryId", "00000000000000000000000000000001");
        expect(data, "整理霜桥周刊", null);
    }

    private static void corrections() {
        TaskData data = TaskData.empty();
        String id = new Profiles(data).addCategory("早餐配送", null).id;
        expect(data, "买麦片", null);
        sample(data, "带麦片", id, EARLIER);
        expect(data, "买麦片", id);
        JsonObject newest = sample(data, "带麦片", "research", LATER);
        expect(data, "带麦片", "research");
        sample(data, "带麦片", "work", EARLIER + 1);
        sample(data, "带麦片", "personal", -1);
        expect(data, "带麦片", "research");
        // A cancelled edit touches the temporary copy only.
        TaskData draft = data.copy();
        sample(draft, "带麦片", "personal", LATER + 1);
        expect(draft, "带麦片", "personal");
        expect(data, "带麦片", "research");
        new Profiles(data).removeTask(TaskData.string(newest, "Id"));
        expect(data, "带麦片", "work");
        expect(TaskData.empty(), "带麦片", null);
    }

    private static void ignoreUnusableSamples() {
        TaskData data = TaskData.empty();
        JsonObject automatic = sample(data, "整理霜桥周刊", "work", -1);
        automatic.addProperty("SourceText", "采购贡茶礼盒");
        expect(data, "整理霜桥周刊", null);
        automatic.addProperty("CategoryFeedback", 0);
        expect(data, "整理霜桥周刊", null);
        automatic.remove("SourceText");
        expect(data, "校对霜桥周刊", "work");
        automatic.addProperty("CategoryFeedback", EARLIER);
        automatic.addProperty("SourceText", "采购贡茶礼盒");
        expect(data, "整理霜桥周刊", "work");
        expect(data, "采购贡茶礼盒", null);
        automatic.remove("SourceText");
        automatic.remove("CategoryFeedback");
        JsonObject child = data.addTask(automatic, "核对溪岸清单", null, 0);
        child.addProperty("CategoryFeedback", LATER);
        expect(data, "核对溪岸清单", null);
        sample(data, "整理霜桥周刊", "research", 0);
        expect(data, "整理霜桥周刊", null);
        JsonArray removed = new JsonArray();
        removed.add("work");
        data.colors.add("RemovedCategories", removed);
        expect(data, "整理霜桥周刊", "research");
        expect(data, "整理蓝山画报", null);
        expect(data, null, null);
        expect(data, "   \u3000", null);
    }

    private static void similarityAndTies() {
        TaskData data = TaskData.empty();
        sample(data, "今天记得购买ＡＢ文具", "personal", EARLIER);
        expect(data, "帮我拿 ab 文具！", "personal");
        sample(data, "文具采购", "work", EARLIER);
        expect(data, "组装文具包", null); // one shared pair without containment
        sample(data, "资料", "personal", EARLIER);
        expect(data, "整理资料", null);
        sample(data, "12345", "research", EARLIER);
        expect(data, "１２３４５", null);
        sample(data, "校对霜桥周刊", "personal", EARLIER);
        sample(data, "核对霜桥周刊", "work", EARLIER);
        expect(data, "霜桥周刊", null);
        sample(data, "带麦片", "research", LATER);
        sample(data, "买麦片", "work", LATER);
        expect(data, "麦片", null);
        Profiles profiles = new Profiles(data);
        String shortId = profiles.addCategory("烘焙", null).id;
        String longId = profiles.addCategory("烘焙课程", null).id;
        profiles.addCategory("插花", null);
        expect(data, "安排烘焙", shortId);
        expect(data, "安排插花和烘焙", null);
        expect(data, "安排烘焙课程", longId);
        sample(data, "安排烘焙课程", "work", 0);
        expect(data, "安排烘焙课程", longId);
        sample(data, "安排烘焙课程", "personal", EARLIER);
        expect(data, "安排烘焙课程", "personal");
        String generic = profiles.addCategory("资料", null).id;
        expect(data, "整理资料", generic);
    }

    private static void voteThresholds() {
        TaskData data = TaskData.empty();
        String query = "甲乙丙丁戊";
        sample(data, "甲乙丙己庚", "research", EARLIER);
        sample(data, "甲乙丙己庚", "research", LATER);
        expect(data, query, null); // One distinct match scores 0.50 despite duplication.
        sample(data, "甲乙丙辛壬", "research", EARLIER);
        expect(data, query, "research"); // 0.50 + 0.20 * 0.50 reaches the minimum.
        sample(data, "甲乙丙癸子", "personal", EARLIER);
        expect(data, query, null); // 0.60 - 0.50 is too close.
        expect(data, new String(new char[512]).replace('\0', '去') + "甲乙丙己庚", null);
    }

    private static void normalization() {
        TaskData data = TaskData.empty();
        JsonObject task = sample(data, "编撰图书", "work", 0);
        task.addProperty("SourceText", "\u3000\u0085\u00a0");
        expect(data, "编撰图书", "work");
        task.addProperty("CategoryId", "\u3000RESEARCH\u00a0");
        expect(data, "编撰图书", "research");
        sample(data, "\u0130A", "personal", EARLIER);
        expect(data, "ia", null);
        sample(data, "文具\ud800", "work", EARLIER);
        expect(data, "文具", null);
        expect(data, "\udc00编撰图书", null);
        expect(data, "编撰📚图书", "research");
    }

    public static void main(String[] args) {
        customCategories();
        corrections();
        ignoreUnusableSamples();
        similarityAndTies();
        voteThresholds();
        normalization();
        System.out.println("PASS Android personal category, " + checked + " checks");
    }
}
