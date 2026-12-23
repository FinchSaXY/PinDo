package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import java.time.LocalDate;

public final class CardDraftTest {
    private static long feedback(JsonObject task) {
        check(task.has("CategoryFeedback"));
        return task.get("CategoryFeedback").getAsLong();
    }

    private static void categoryFeedback() {
        TaskData data = TaskData.empty();
        JsonObject legacy = data.addTask(null, "旧标题", null, 0);
        String id = legacy.get("Id").getAsString();
        CardDraft rename = new CardDraft(data,id,null,"work","all");
        rename.setStatus("doing");
        rename.finish("带麦片", null, 0, "");
        rename.commit(data);
        check(!new Profiles(data).find(id).has("CategoryFeedback"));

        CardDraft plain = new CardDraft(data,null,null,null,"all");
        plain.finish("普通新建",null,0,"");
        plain.commit(data);
        check(feedback(new Profiles(data).find(plain.id)) == -1);
        CardDraft retitled = new CardDraft(data,plain.id,null,"work","all");
        retitled.finish("改个名字",null,0,"");
        retitled.commit(data);
        check(feedback(new Profiles(data).find(plain.id)) == -1);
        CardDraft byDefault = new CardDraft(data,null,null,null,"all");
        NoticeDraft.fill(byDefault,NoticeParser.parse("记得带东西"));
        byDefault.commit(data);
        check(feedback(new Profiles(data).find(byDefault.id)) == -1);

        long started = System.currentTimeMillis();
        CardDraft correct = new CardDraft(data,id,null,null,"all");
        String custom = correct.profiles().addCategory("早餐","#FAEADB").id;
        correct.setCategory(custom);
        correct.finish("带麦片",null,0,"");
        check(!new Profiles(data).find(id).has("CategoryFeedback"));
        correct.commit(data);
        long marked = feedback(new Profiles(data).find(id));
        check(marked >= started && marked <= System.currentTimeMillis());
        CardDraft edit = new CardDraft(data,id,null,null,"all");
        edit.setStatus("done");
        edit.finish("带麦片",null,1,"修改备注");
        edit.commit(data);
        check(feedback(new Profiles(data).find(id)) == marked);

        NoticeParser.Result reminder = NoticeParser.parse("明晚6点提醒我带麦片");
        CardDraft learned = new CardDraft(data,null,null,null,"all");
        NoticeDraft.fill(learned,reminder);
        check(custom.equals(learned.board.categoryId(learned.task())));
        check(learned.categoryOrigin().label.equals("个性化建议"));
        learned.commit(data);
        check(feedback(new Profiles(data).find(learned.id)) == -1);

        CardDraft explicit = new CardDraft(data,null,null,"research","all");
        NoticeDraft.fill(explicit,reminder);
        check(explicit.board.categoryId(explicit.task()).equals("research"));
        explicit.commit(data);
        check(feedback(new Profiles(data).find(explicit.id)) >= started);

        // The learned card is already the only active task above the completed one.
        Profiles live = new Profiles(data);
        JsonObject suggested = live.find(learned.id), original = live.find(id);
        BoardModel group = new BoardModel(data,"all",custom,false);
        check(group.rows().size() == 2 && group.rows().get(0).task == suggested && group.rows().get(1).task == original);
        check(!data.isDone(suggested) && data.isDone(original));
        check(!BoardModel.move(data,learned.id,id,false));
        check(feedback(suggested) == -1);

        // Reopening the higher priority task puts it first and makes this a real move.
        data.setDone(original,false);
        check(new BoardModel(data,"all",custom,false).rows().get(0).task == original);
        check(BoardModel.move(data,learned.id,id,false));
        check(new BoardModel(data,"all",custom,false).rows().get(0).task == suggested);
        check(feedback(new Profiles(data).find(learned.id)) == -1);
        check(BoardModel.moveToCategory(data,learned.id,"work"));
        check(feedback(new Profiles(data).find(learned.id)) >= started);
        check(BoardModel.move(data,plain.id,id,false));
        check(custom.equals(data.categoryId(new Profiles(data).find(plain.id))));
        check(feedback(new Profiles(data).find(plain.id)) >= started);
        check(feedback(new Profiles(data).find(id)) == marked);
    }

    private static void captureCategories() {
        TaskData data = TaskData.empty();
        NoticeParser.Result study = NoticeParser.parse("明早九点精读论文");
        CardDraft research = new CardDraft(data, null, null, null, "all");
        NoticeDraft.fill(research, study);
        check("research".equals(research.board.categoryId(research.task())));
        CardDraft personal = new CardDraft(data, null, null, null, "all");
        NoticeDraft.fill(personal, NoticeParser.parse("今晚6点提醒我带麦片", LocalDate.of(2026, 12, 21)));
        personal.commit(data);
        JsonObject saved = data.tasks.get(0).getAsJsonObject();
        check("personal".equals(data.categoryId(saved)));
        check(feedback(saved) == -1);
        check("带麦片".equals(NoticeDraft.text(saved, "Title")));
        check("18:00".equals(NoticeDraft.text(saved, "DueTime")) && NoticeDraft.enabled(saved));
        CardDraft manual = new CardDraft(data, null, null, "work", "all");
        NoticeDraft.fill(manual, study);
        check("work".equals(manual.board.categoryId(manual.task())));
        CardDraft unknown = new CardDraft(data, null, null, null, "all");
        NoticeDraft.fill(unknown, NoticeParser.parse("记得带东西"));
        check("work".equals(unknown.board.categoryId(unknown.task())));
        JsonArray removed = new JsonArray();
        removed.add("research");
        data.colors.add("RemovedCategories", removed);
        CardDraft missing = new CardDraft(data, null, null, null, "all");
        NoticeDraft.fill(missing, study);
        check("work".equals(missing.board.categoryId(missing.task())));
        check(missing.board.colors.equals(data.colors));
    }

    public static void main(String[] args) {
        categoryFeedback();
        captureCategories();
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
        check(feedback(update) > 0);
        check(!TaskData.children(update).get(0).getAsJsonObject().has("CategoryFeedback"));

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
        System.out.println("PASS category feedback and history, draft editing, cancel, nested changes, fields, deletion and stale protection");
    }
    private static void check(boolean value) { if (!value) throw new AssertionError(); }
}
