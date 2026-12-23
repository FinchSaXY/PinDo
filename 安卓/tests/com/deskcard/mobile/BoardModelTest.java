package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.time.LocalDate;
import java.util.Arrays;
import java.util.List;

public final class BoardModelTest {
    private static final String TODAY = LocalDate.now().toString();
    private static final String YESTERDAY = LocalDate.now().minusDays(1).toString();

    public static void main(String[] args) {
        completionOrder();
        dragWithinCompletionGroups();
        dragAcrossCategories();
        filtersAndChildren();
        orderAndDrag();
        categorySelection();
        signedUpdates();
        signedNestedUpdates();
        customStatuses();
        System.out.println("PASS desktop filters, tree, active/completed views, pins, ordering, drag and signed review operations");
    }

    private static void check(boolean test) {
        if (!test) throw new AssertionError();
    }

    private static BoardModel show(TaskData data, String filter) {
        return new BoardModel(data, filter, null, true);
    }

    private static int count(BoardModel model, String filter) {
        for (BoardModel.Tab tab : model.tabs()) if (tab.filter.equals(filter)) return tab.count;
        return -1;
    }

    private static String id(JsonObject task) {
        return task.get("Id").getAsString();
    }

    private static void order(TaskData data, JsonObject... expected) {
        List<BoardModel.Row> rows = show(data, "all").rows();
        check(rows.size() == expected.length);
        for (int i = 0; i < expected.length; i++) {
            if (rows.get(i).task != expected[i])
                throw new AssertionError("Row " + i + ": expected " + expected[i].get("Title")
                    + ", got " + rows.get(i).task.get("Title"));
        }
    }

    private static void completionOrder() {
        TaskData data = TaskData.empty();
        JsonObject urgent = data.addTask(null, "紧急", null, 2);
        JsonObject manual = data.addTask(null, "手动第一项", null, 0);
        JsonObject next = data.addTask(null, "手动第二项", TODAY, 2);
        manual.addProperty("ManualOrder", 10);
        next.addProperty("ManualOrder", 20);
        JsonObject normal = data.addTask(null, "普通", null, 0);
        JsonObject dated = data.addTask(null, "有日期", TODAY, 0);
        JsonObject research = data.addTask(null, "科研", null, 0);
        research.addProperty("Category", 2);
        order(data, urgent, dated, normal, manual, next, research);
        String customDone = new Profiles(data).addStatus("已交付", "#F0F1FF", 2).id;
        new Profiles(data).setStatus(urgent, customDone);
        data.setDone(manual, true);
        JsonArray saved = data.tasks.deepCopy();
        order(data, dated, normal, next, urgent, manual, research);
        check(saved.equals(data.tasks));
        data.setDone(manual, false);
        data.setDone(urgent, false);
        order(data, urgent, dated, normal, manual, next, research);
        check(!urgent.has("ManualOrder") && manual.get("ManualOrder").getAsInt() == 10);

        JsonObject doneChild = data.addTask(urgent, "步骤一", null, 0);
        JsonObject openChild = data.addTask(urgent, "步骤二", null, 0);
        data.setDone(doneChild, true);
        order(data, urgent, doneChild, openChild, dated, normal, manual, next, research);
        data.setDone(openChild, true);
        order(data, dated, normal, manual, next, urgent, doneChild, openChild, research);
    }

    private static void dragWithinCompletionGroups() {
        TaskData data = TaskData.empty();
        JsonObject a = data.addTask(null, "A", null, 0);
        JsonObject b = data.addTask(null, "B", null, 0);
        JsonObject c = data.addTask(null, "C", null, 0);
        JsonObject d = data.addTask(null, "D", null, 0);
        data.setDone(b, true);
        data.setDone(d, true);
        JsonArray saved = data.tasks.deepCopy();
        check(!BoardModel.move(data, id(a), id(c), false));
        check(!BoardModel.move(data, id(c), id(d), true));
        check(!BoardModel.move(data, id(b), id(a), false));
        check(!BoardModel.moveToCategory(data, id(c), "work"));
        check(saved.equals(data.tasks));
        check(BoardModel.move(data, id(c), id(a), false));
        order(data, c, a, b, d);
        data.setDone(b, false);
        order(data, c, b, a, d);
        data.setDone(b, true);
        check(BoardModel.move(data, id(b), id(d), true));
        order(data, c, a, d, b);
        // Crossing the boundary stops at the last active / first completed slot.
        check(BoardModel.move(data, id(c), id(b), true));
        order(data, a, c, d, b);
        check(BoardModel.move(data, id(b), id(a), false));
        order(data, a, c, b, d);
        check(BoardModel.moveToCategory(data, id(b), "work"));
        order(data, a, c, d, b);
        data.setDone(b, false);
        data.setDone(d, false);
        order(data, a, d, c, b);
    }

    private static void dragAcrossCategories() {
        TaskData data = TaskData.empty();
        JsonObject first = data.addTask(null, "A", null, 0);
        JsonObject finished = data.addTask(null, "B", null, 0);
        JsonObject last = data.addTask(null, "C", null, 0);
        data.setDone(finished, true);
        JsonObject incoming = data.addTask(null, "D", null, 0);
        JsonObject other = data.addTask(null, "E", null, 0);
        JsonObject end = data.addTask(null, "F", null, 0);
        for (JsonObject item : Arrays.asList(incoming, other, end)) item.addProperty("Category", 2);
        data.setDone(other, true);
        check(BoardModel.move(data, id(incoming), id(finished), true));
        check(BoardModel.move(data, id(other), id(first), false));
        order(data, first, last, incoming, other, finished, end);
        check(!end.has("ManualOrder"));
        data.setDone(finished, false);
        data.setDone(other, false);
        order(data, first, other, last, incoming, finished, end);
        check(BoardModel.move(data, id(end), id(last), false));
        order(data, first, other, end, last, incoming, finished);
    }

    private static void filtersAndChildren() {
        TaskData data = TaskData.empty();
        JsonObject root = data.addTask(null, "项目", null, 0);
        JsonObject due = data.addTask(root, "当天紧急", TODAY, 2);
        JsonObject later = data.addTask(root, "等待", null, 0);
        later.addProperty("State", 3);
        JsonObject old = data.addTask(root, "昨天完成", YESTERDAY, 0);
        data.setDone(old, true);
        old.addProperty("CompletedDate", YESTERDAY);
        JsonObject today = data.addTask(null, "今天完成", TODAY, 0);
        data.setDone(today, true);
        JsonObject past = data.addTask(null, "归档", YESTERDAY, 2);
        data.setDone(past, true);
        past.addProperty("CompletedDate", YESTERDAY);
        BoardModel model = show(data, "all");
        check(model.total() == 5 && model.completed() == 3 && model.reviews() == 0);
        check(count(model, "all") == 2 && count(model, "today") == 2 && count(model, "urgent") == 1);
        check(count(model, "s:waiting") == 1 && count(model, "done") == 3);
        List<BoardModel.Row> rows = show(data, "urgent").rows();
        check(rows.size() == 2 && rows.get(0).task == root && rows.get(1).task == due);
        check(rows.get(1).depth == 1 && rows.get(1).parentId.equals(id(root)));
        check(show(data, "s:waiting").rows().get(1).task == later);
        rows = show(data, "done").rows();
        check(rows.size() == 4 && rows.get(0).task == root && rows.get(1).task == old
            && rows.get(2).task == past && rows.get(3).task == today);
        root.addProperty("Expanded", false);
        rows = show(data, "urgent").rows();
        check(rows.size() == 1 && rows.get(0).hasVisibleChildren && !rows.get(0).expanded);
        root.addProperty("Priority", 2);
        root.addProperty("Expanded", true);
        check(show(data, "urgent").rows().size() == 3);
    }

    private static void orderAndDrag() {
        TaskData data = TaskData.empty();
        JsonObject lower = data.addTask(null, "普通", null, 0);
        JsonObject urgent = data.addTask(null, "紧急", null, 2);
        JsonObject last = data.addTask(null, "手动", null, 2);
        last.addProperty("ManualOrder", 1);
        JsonObject due = data.addTask(null, "今天到期", TODAY, 2);
        List<BoardModel.Row> rows = show(data, "all").rows();
        check(rows.get(0).task == due && rows.get(1).task == urgent && rows.get(2).task == lower && rows.get(3).task == last);
        check(BoardModel.move(data, id(last), id(urgent), false));
        check(show(data, "all").rows().get(1).task == last);
        check(!BoardModel.move(data, id(last), id(urgent), false));
        JsonObject child = data.addTask(lower, "步骤一", null, 0);
        JsonObject second = data.addTask(lower, "步骤二", null, 0);
        JsonObject other = data.addTask(urgent, "另一个步骤", null, 0);
        check(!BoardModel.move(data, id(other), id(second), true));
        check(!BoardModel.move(data, id(lower), id(second), false));
        check(BoardModel.move(data, id(second), id(child), false));
        check(TaskData.children(lower).get(0) == second);
        check(BoardModel.moveToCategory(data, id(lower), "research"));
        check(child.get("Category").getAsInt() == 2 && lower.get("Category").getAsInt() == 2);
        check(BoardModel.move(data, id(urgent), id(lower), true));
        check(urgent.get("Category").getAsInt() == 2 && other.get("Category").getAsInt() == 2);
    }

    private static void categorySelection() {
        TaskData data = TaskData.empty();
        JsonObject work = data.addTask(null, "工作", null, 0);
        JsonObject personal = data.addTask(null, "个人", null, 0);
        personal.addProperty("Category", 0);
        JsonObject research = data.addTask(null, "科研", null, 0);
        research.addProperty("Category", 2);
        data.colors.add("CategoryOrder", JsonParser.parseString("[\"research\",\"work\",\"personal\"]"));
        BoardModel.togglePin(data, "work");
        check(BoardModel.pinned(data).equals(Arrays.asList("work")));
        BoardModel board = new BoardModel(data, "all", "research", false);
        check(board.rows().size() == 2 && board.rows().get(0).task == research && board.rows().get(1).task == work);
        check(board.rows().get(0).heading && board.rows().get(1).heading);
        board = new BoardModel(data, "all", null, false);
        check(board.rows().size() == 1 && !board.rows().get(0).heading);
        check(show(data, "all").rows().size() == 3);
        check(data.colors.getAsJsonArray("PinnedCategories").size() == 1);
        BoardModel.togglePin(data, "work");
        check(BoardModel.pinned(data).isEmpty());
    }

    // Fixtures signed by the desktop DailyReview.Digest implementation on .NET Framework.
    private static void signedUpdates() {
        TaskData data = TaskData.empty();
        JsonObject added = data.addTask(null, "校对/内容", null, 0);
        added.addProperty("Id", "11111111-1234-1234-1234-123456789abc");
        added.addProperty("CreatedDate", "2026-12-15");
        added.addProperty("State", 1);
        added.addProperty("CompletionNote", "2026-12-15 备注");
        addReview(added, true, 0, "2026-12-15 备注", "v7ZUOX9rEJlrAUfincK5W7/1qanyISoCeLyKztXlj4U=");
        check(BoardModel.canUndo(added));
        added.addProperty("Expanded", false);
        check(BoardModel.canUndo(added));
        JsonObject modified = data.addTask(null, "跟进", null, 0);
        modified.addProperty("Id", "44444444-1234-1234-1234-123456789abc");
        modified.remove("CreatedDate");
        modified.addProperty("State", 2);
        modified.addProperty("CompletedDate", "2026-12-15");
        modified.addProperty("CompletionNote", "原始备注\r\n2026-12-15 进展\r\n2026-12-15 完成");
        addReview(modified, false, 1, "\r\n2026-12-15 进展", "O+frwBjhXW1GyRh+lr02nN6kanauCDW8CHoQTNhWTiY=");
        addReview(modified, false, 3, "\r\n2026-12-15 完成", "GUWhVYy2lUQKqoZfchVg+xsff5Y0WFN10LKDMWwAMZk=");
        BoardModel review = new BoardModel(data, "review", "personal", false);
        check(review.rows().size() == 2 && review.reviews() == 2 && review.total() == 0);
        check(review.rows().get(0).reviewLabel.equals("新增"));
        check(review.rows().get(1).reviewSummary.contains("进展") && review.rows().get(1).canUndo);
        check(BoardModel.review(data, id(modified), true) == 2);
        check(modified.get("State").getAsInt() == 3 && !modified.has("CompletedDate") && BoardModel.canUndo(modified));
        added.addProperty("Title", "手动修改");
        check(!BoardModel.canUndo(added));
        check(BoardModel.review(data, null, true) == 1 && data.tasks.size() == 2);
        check(modified.get("State").getAsInt() == 1 && modified.get("CompletionNote").getAsString().equals("原始备注"));
        check(BoardModel.review(data, null, false) == 0 && data.tasks.size() == 2 && !added.has("Reviews"));
        added.addProperty("Title", "校对/内容");
        addReview(added, true, 0, "2026-12-15 备注", "v7ZUOX9rEJlrAUfincK5W7/1qanyISoCeLyKztXlj4U=");
        check(BoardModel.review(data, id(added), true) == 0 && data.tasks.size() == 1);
    }

    private static void signedNestedUpdates() {
        TaskData data = TaskData.empty();
        JsonObject parent = data.addTask(null, "主任务", null, 0);
        parent.addProperty("Id", "55555555-1234-1234-1234-123456789abc");
        parent.remove("CreatedDate");
        parent.addProperty("Expanded", false);
        JsonObject task = data.addTask(parent, "校对/内容", null, 0);
        task.addProperty("Id", "11111111-1234-1234-1234-123456789abc");
        task.addProperty("CreatedDate", "2026-12-15");
        task.addProperty("State", 1);
        task.addProperty("CompletionNote", "2026-12-15 备注");
        addReview(task, false, 0, "2026-12-15 备注", "v7ZUOX9rEJlrAUfincK5W7/1qanyISoCeLyKztXlj4U=");
        check(ReviewSignature.matches(parent, "b71Opx7BDGX3mNAjDFNPFcZ4xFtRKj71d9rpRy1Bnu8="));
        BoardModel review = show(data, "review");
        check(review.reviews() == 1 && review.rows().size() == 2 && review.rows().get(0).expanded);
        check(BoardModel.review(data, null, true) == 0);
        check(!task.has("CompletionNote") && task.get("State").getAsInt() == 0 && !task.has("Reviews"));

        JsonObject special = data.addTask(null, "检查🍎\"/内容\\\\<p>&+'", "2026-12-31", 2);
        special.addProperty("Id", "22222222-1234-1234-1234-123456789abc");
        special.remove("CreatedDate");
        special.addProperty("NameColor", "#FFE0E0");
        special.addProperty("ManualOrder", 0);
        special.addProperty("State", 2);
        special.addProperty("CompletedDate", "2026-12-15");
        special.addProperty("CompletionNote", "原始\r\n2026-12-15 备注");
        addReview(special, false, 1, "\r\n2026-12-15 备注", "cpMVUdU5oH3CRSMek4l11NjjLpjfA3nP6uJKRHLls4g=");
        check(BoardModel.canUndo(special));
        special.addProperty("Extra", "future metadata");
        check(!BoardModel.canUndo(special));
        check(BoardModel.review(data, null, true) == 1);
        check(BoardModel.review(data, null, false) == 0 && special.has("Extra"));
    }

    private static void customStatuses() {
        TaskData data = TaskData.empty();
        Profiles profiles = new Profiles(data);
        String custom = profiles.addStatus("已归档", "#F0F1FF", 2).id;
        JsonObject task = data.addTask(null, "文件", null, 1);
        new Profiles(data).setStatus(task, custom);
        BoardModel model = show(data, "s:" + custom);
        check(count(model, "done") == 1 && count(model, "s:" + custom) == 1 && model.completed() == 1);
        task.addProperty("CompletedDate", YESTERDAY);
        model = show(data, "s:" + custom);
        check(model.rows().isEmpty() && count(model, "done") == 1 && count(model, "s:" + custom) == 0);
    }

    private static void addReview(JsonObject task, boolean added, int prior, String append, String digest) {
        JsonObject update = new JsonObject();
        update.addProperty("Date", "2026-12-15");
        update.addProperty("Added", added);
        update.addProperty("State", prior);
        update.addProperty("Title", task.get("Title").getAsString());
        update.addProperty("Before", "待开始");
        update.addProperty("After", "进行中");
        update.addProperty("Append", append);
        update.addProperty("Signature", digest);
        if (!task.has("Reviews")) task.add("Reviews", new JsonArray());
        task.getAsJsonArray("Reviews").add(update);
    }
}
