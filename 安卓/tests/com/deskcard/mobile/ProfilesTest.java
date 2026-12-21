package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;
import java.time.LocalDate;
import java.util.List;

public final class ProfilesTest {
    static void check(boolean result, String message) {
        if (!result) throw new AssertionError(message);
    }

    static void invalid(Runnable action) {
        try { action.run(); }
        catch (IllegalArgumentException expected) { return; }
        throw new AssertionError("Invalid setting accepted");
    }

    public static void main(String[] args) throws Exception {
        TaskData data = TaskData.empty();
        data.colors.addProperty("BoardTitle", "项目看板");
        data.statuses.addProperty("Future", true);
        JsonArray pins = new JsonArray();
        pins.add("work");
        data.colors.add("PinnedCategories", pins);
        check(data.snapshot().getAsJsonObject("colors").has("PinnedCategories"), "Pinned categories not synced");
        TaskData remote = TaskData.fromSnapshot(data.snapshot().deepCopy());
        remote.colors.getAsJsonArray("PinnedCategories").add("research");
        check(remote.snapshot().getAsJsonObject("colors").getAsJsonArray("PinnedCategories").size() == 2, "Cloud pins lost");

        Profiles p = new Profiles(data);
        List<Profiles.Option> statuses = p.statuses();
        check(statuses.size() == 4 && statuses.get(2).id.equals("waiting") && statuses.get(3).kind == 2, "Status order");
        JsonObject parent = data.addTask(null, "父任务", null, 1);
        JsonObject one = data.addTask(parent, "子任务甲", null, 1);
        JsonObject two = data.addTask(parent, "子任务乙", null, 1);
        Profiles.Option custom = p.addCategory("课题", "#A1b2C3");
        check(custom.id.matches("[0-9a-f]{32}") && custom.custom && custom.hex.equals("#A1B2C3"), "Category format");
        p.setCategory(parent, custom.id);
        check(p.category(two).id.equals(custom.id) && p.category(one).id.equals(custom.id), "Category cascade");
        p.move(true, custom.id, -1);
        check(p.categories().get(2).id.equals(custom.id), "Category move");
        p.update(true, "work", "专业", "#111111", 1);
        check("专业".equals(data.colors.get("WorkName").getAsString()), "Builtin rename");
        invalid(() -> p.addCategory("  专业  ", null));
        invalid(() -> p.addCategory("ABCDEFGHIJKLM", null));
        invalid(() -> p.addCategory("坏颜色", "ff0000"));
        invalid(() -> p.update(false, "waiting", "等待", "#FFFFFF", 0));

        Profiles.Option finished = p.addStatus("已归档", "#332211", 2);
        p.setStatus(one, finished.id);
        check("已归档".equals(p.status(one).name) && p.status(parent).id.equals("doing"), "Custom rollup");
        p.setStatus(two, "done");
        check(data.isDone(parent) && parent.get("CompletedDate").getAsString().equals(LocalDate.now().toString()), "Completion date");
        p.update(false, finished.id, "推进中", "#123456", 1);
        check(!data.isDone(parent) && !parent.has("CompletedDate") && !one.has("CompletedDate"), "Reclassification");
        p.remove(false, finished.id);
        check(p.status(one).id.equals("doing") && !one.has("StatusId"), "Removed custom state fallback");
        p.remove(false, "doing");
        check(p.status(one).name.equals("无状态"), "Removed builtin fallback");
        p.remove(false, "done");
        check(p.status(two).kind == 2 && p.status(two).id.equals("done"), "Removed done must still be usable");

        p.removeTask(one.get("Id").getAsString());
        check(p.find(one.get("Id").getAsString()) == null && data.isDone(parent), "Deletion must refresh rollup");
        p.remove(true, "work");
        check(!data.colors.has("PinnedCategories"), "Dangling pin");
        p.remove(true, custom.id);
        check(data.tasks.size() == 0 && p.categories().size() == 2, "Deletion did not cascade");
        check(data.colors.has("BoardTitle") && data.statuses.has("Future"), "Unrelated settings lost");
        check(data.colors.has("RemovedCategories") && data.statuses.has("RemovedBuiltIns"), "Tombstones missing");
        p.remove(true, "personal");
        p.remove(true, "research");
        JsonObject orphan = data.addTask(null, "恢复默认分类", null, 1);
        p.setCategory(orphan, p.category(orphan).id);
        check("work".equals(p.category(orphan).id) && new Profiles(data).categories().size() == 1,
            "Missing all categories must not cause a new task to disappear on desktop");
        System.out.println("PASS Android category/status CRUD, sync settings, validation, deletes and inherited completion");
    }
}
