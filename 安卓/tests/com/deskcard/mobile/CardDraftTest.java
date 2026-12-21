package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import java.time.LocalDate;

public final class CardDraftTest {
    public static void main(String[] args) {
        TaskData initial = TaskData.empty();
        JsonObject existing = initial.addTask(null, "原任务", null, 0);
        String id = existing.get("Id").getAsString();
        existing.addProperty("ManualOrder", 4);
        existing.addProperty("Unknown", "keep me");
        existing.add("Reviews", new JsonArray());
        JsonObject image = new JsonObject();
        image.addProperty("Png", "dGVzdA==");
        JsonArray images = new JsonArray();
        images.add(image);
        existing.add("CompletionImages", images);

        CardDraft cancelled = new CardDraft(initial, id, null, null, "all");
        cancelled.setCategory("research");
        cancelled.finish("不应显示", null, 1, "");
        check(initial.tasks.get(0).getAsJsonObject().get("Title").getAsString().equals("原任务"));

        CardDraft editor = new CardDraft(initial, id, null, null, "all");
        editor.setCategory("personal");
        CardDraft child = new CardDraft(editor.board, null, id, null, "today");
        check(TaskData.dueDate(child.task()).equals(LocalDate.now().toString()));
        child.setStatus("done");
        child.finish("子任务", null, 2, "已完成");
        child.commit(editor.board);
        check(TaskData.children(existing).size() == 0);
        editor.finish("修改", "2028-01-11", 2, " 备注保留空格 ");
        TaskData saved = initial.copy();
        editor.commit(saved);
        JsonObject update = saved.tasks.get(0).getAsJsonObject();
        check(saved.isDone(update) && update.has("CompletedDate"));
        check(saved.categoryName(update).equals("个人"));
        check(update.get("Id").getAsString().equals(id) && update.has("Reviews"));
        check(update.get("Unknown").getAsString().equals("keep me"));
        check(update.get("CompletionImages").equals(images) && !update.has("ManualOrder"));
        check(update.get("CompletionNote").getAsString().equals(" 备注保留空格 "));
        check(TaskData.children(update).get(0).getAsJsonObject().get("Category").getAsInt() == 0);

        CardDraft deletion = new CardDraft(saved, child.id, id, null, "all");
        deletion.remove();
        TaskData result = saved.copy();
        deletion.commit(result);
        check(TaskData.children(result.tasks.get(0).getAsJsonObject()).size() == 0);
        check(!result.tasks.get(0).getAsJsonObject().has("CompletedDate"));

        CardDraft fresh = new CardDraft(result, null, null, "research", "urgent");
        check(fresh.task().get("Priority").getAsInt() == 2);
        fresh.finish("最新", null, 2, "");
        TaskData added = result.copy();
        fresh.commit(added);
        check(added.tasks.get(0).getAsJsonObject().get("Id").getAsString().equals(fresh.id));
        check(added.tasks.size() == 2);
        TaskData completed = TaskData.empty();
        JsonObject old = completed.addTask(null, "过去已完成", null, 0);
        completed.setDone(old, true);
        old.addProperty("CompletedDate", "2021-03-01");
        CardDraft revisited = new CardDraft(completed, old.get("Id").getAsString(), null, null, "all");
        revisited.setStatus("doing");
        revisited.setStatus("done");
        TaskData retained = completed.copy();
        revisited.commit(retained);
        check(retained.tasks.get(0).getAsJsonObject().get("CompletedDate").getAsString().equals("2021-03-01"));
        TaskData stale = result.copy();
        stale.addTask(null, "另一端已更新", null, 0);
        try {
            fresh.commit(stale);
            throw new AssertionError("stale edits should be rejected");
        } catch (IllegalStateException expected) {
            check(stale.tasks.size() == 2);
        }
        System.out.println("PASS draft editing, cancel, nested changes, fields, deletion and stale protection");
    }
    private static void check(boolean value) { if (!value) throw new AssertionError(); }
}
