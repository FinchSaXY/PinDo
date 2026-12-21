package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.UUID;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

public final class TaskDataTest {
    private static final String ID = "20bd8ac5-2ffe-41cb-8067-febb99d4c498";
    private static final String CATEGORY = "20bd8ac52ffe41cb8067febb99d4c498";
    private static final String STATUS = "0029eca3514948bd9753fe8c476821c6";
    private static final String TASKS = "[{\"Title\":\"示例\",\"Id\":\"" + ID.toUpperCase(java.util.Locale.ROOT) +
            "\",\"CategoryId\":\"" + CATEGORY + "\",\"DueDate\":\"2024-02-29\",\"Steps\":[" +
            "{\"Title\":\"甲\",\"Id\":\"" + ID + "\",\"CompletionNote\":\"备忘\",\"CompletionImages\":[{\"Png\":\"dGVzdA==\"}]," +
            "\"ManualOrder\":7,\"Extra\":{\"Large\":900719925474099312345,\"Empty\":null}}," +
            "{\"Title\":\"乙\",\"StatusId\":\"" + STATUS + "\",\"CompletedDate\":\"2024-04-18\"}]}]";
    private static final String COLORS = "{\"Categories\":[{\"Id\":\"" + CATEGORY + "\",\"Name\":\"课题\",\"Hex\":\"#AEC6DF\"}],\"Future\":null}";
    private static final String STATUSES = "{\"Statuses\":[{\"Id\":\"" + STATUS + "\",\"Name\":\"已归档\",\"Kind\":2},{\"Id\":\"done\",\"Name\":\"已结束\",\"Kind\":2}],\"Future\":[1,2]}";

    public static void main(String[] args) throws IOException {
        preservesAnEditedWindowsArchive();
        tracksInheritedCompletionDates();
        validatesInputBeforeReturningData();
        rejectsDuplicateObjectKeys();
        preservesKnownIdsAcrossRollingEdits();
        rejectsExportsItCouldNotReopen();
        displaysManualRootOrderWithinCategorySlots();
        System.out.println("PASS 7 Android data checks");
    }

    private static void displaysManualRootOrderWithinCategorySlots() throws IOException {
        TaskData data = TaskData.read(bundle("", "["
            + "{\"Title\":\"A\",\"Category\":1,\"ManualOrder\":3,\"Steps\":["
            + "{\"Title\":\"X\",\"ManualOrder\":2},{\"Title\":\"Y\",\"ManualOrder\":1}]},"
            + "{\"Title\":\"B\",\"Category\":0,\"ManualOrder\":3},"
            + "{\"Title\":\"C\",\"Category\":1},"
            + "{\"Title\":\"D\",\"Category\":0,\"ManualOrder\":-5},"
            + "{\"Title\":\"E\",\"Category\":1,\"ManualOrder\":1},"
            + "{\"Title\":\"F\",\"Category\":1,\"ManualOrder\":1},"
            + "{\"Title\":\"G\",\"Category\":1},"
            + "{\"Title\":\"H\",\"Category\":0,\"ManualOrder\":null}]", "{}", "{}"));
        JsonArray display = data.displayRoots();
        equal(8, display.size());
        for (int i = 0; i < display.size(); i++) {
            equal("CHGDEFAB".substring(i, i + 1), display.get(i).getAsJsonObject().get("Title").getAsString());
            equal("ABCDEFGH".substring(i, i + 1), data.tasks.get(i).getAsJsonObject().get("Title").getAsString());
        }
        JsonArray steps = TaskData.children(display.get(6).getAsJsonObject());
        equal("X", steps.get(0).getAsJsonObject().get("Title").getAsString());
        equal("Y", steps.get(1).getAsJsonObject().get("Title").getAsString());
    }

    private static void preservesAnEditedWindowsArchive() throws IOException {
        TaskData initial = TaskData.read(bundle("桌面任务卡片数据/", TASKS, COLORS, STATUSES));
        JsonObject root = initial.tasks.get(0).getAsJsonObject();
        JsonObject first = TaskData.children(root).get(0).getAsJsonObject();
        JsonObject second = TaskData.children(root).get(1).getAsJsonObject();
        String firstId = first.get("Id").getAsString();
        equal(ID, root.get("Id").getAsString());
        check(!ID.equals(firstId), "duplicate descendant ID");
        equal(firstId, UUID.fromString(firstId).toString());
        check(!firstId.equals(second.get("Id").getAsString()), "missing descendant ID");
        equal("课题", initial.categoryName(root));
        equal("已归档", initial.statusName(second));
        equal("进行中", initial.statusName(root));

        TaskData changed = initial.copy();
        JsonObject changedFirst = TaskData.children(changed.tasks.get(0).getAsJsonObject()).get(0).getAsJsonObject();
        changed.editTask(changedFirst, " 新标题 ", "2025-01-31", 2);
        equal("甲", first.get("Title").getAsString());
        ByteArrayOutputStream output = new ByteArrayOutputStream() {
            @Override public void close() { throw new AssertionError("writer closed the caller's stream"); }
        };
        changed.write(output);
        TaskData restored = TaskData.read(new ByteArrayInputStream(output.toByteArray()) {
            @Override public void close() { throw new AssertionError("reader closed the caller's stream"); }
        });
        JsonObject edited = TaskData.children(restored.tasks.get(0).getAsJsonObject()).get(0).getAsJsonObject();
        equal(firstId, edited.get("Id").getAsString());
        equal("新标题", edited.get("Title").getAsString());
        equal("2025-01-31", edited.get("DueDate").getAsString());
        equal(2, edited.get("Priority").getAsInt());
        equal(7, edited.get("ManualOrder").getAsInt());
        equal("备忘", edited.get("CompletionNote").getAsString());
        equal("dGVzdA==", edited.getAsJsonArray("CompletionImages").get(0).getAsJsonObject().get("Png").getAsString());
        equal("900719925474099312345", edited.getAsJsonObject("Extra").get("Large").getAsString());
        check(edited.getAsJsonObject("Extra").get("Empty").isJsonNull(), "unknown null was omitted");
        equal(initial.colors, restored.colors);
        equal(initial.statuses, restored.statuses);
    }

    private static void tracksInheritedCompletionDates() throws IOException {
        TaskData data = TaskData.read(bundle("", TASKS, COLORS, STATUSES));
        JsonObject root = data.tasks.get(0).getAsJsonObject();
        JsonObject first = TaskData.children(root).get(0).getAsJsonObject();
        JsonObject second = TaskData.children(root).get(1).getAsJsonObject();
        check(!data.isDone(root), "unfinished child should keep parent open");
        data.setDone(first, true);
        check(data.isDone(root), "parent must roll up from completed children");
        equal(2, first.get("State").getAsInt());
        check(root.get("CompletedDate").getAsString().matches("[0-9]{4}-[0-9]{2}-[0-9]{2}"), "missing completion date");
        equal("已结束", data.statusName(root));
        equal("2024-04-18", second.get("CompletedDate").getAsString());
        equal(STATUS, second.get("StatusId").getAsString());
        data.setDone(first, false);
        check(!data.isDone(root), "reopened child should reopen parent");
        check(!root.has("CompletedDate"), "reopened parent retained a completion date");
        check(!first.has("CompletedDate"), "reopened task retained a completion date");
        equal("备忘", first.get("CompletionNote").getAsString());
        data.setDone(root, true);
        check(data.isDone(first), "completing the parent should also complete its child");
    }

    private static void validatesInputBeforeReturningData() throws IOException {
        reject("{}");
        reject("[{\"Title\":\" \"}]");
        reject("[{\"Title\":\"x\",\"DueDate\":\"2025-02-29\"}]");
        reject("[{\"Title\":\"x\",\"Steps\":[false]}]");
        reject("[{\"Title\":\"x\",\"Priority\":0.5}]");
        reject("[{\"Title\":\"x\",\"State\":4}]");
        reject("[] []");
        reject("[{'Title':'x'}]");
        try {
            TaskData.read(bundle("", "[]", "[]", "{}"));
            throw new AssertionError("accepted a non-object category profile");
        } catch (IOException expected) { }
    }

    private static void rejectsDuplicateObjectKeys() throws IOException {
        reject("[{\"Title\":\"父任务\",\"Steps\":[{\"Title\":\"丢失的子任务\"}],\"Steps\":[]}]");
        reject("[{\"Title\":\"任务\",\"Extra\":{\"note\":null,\"n\\u006fte\":1}}]");
        try {
            TaskData.read(bundle("", "[]", "{\"WorkName\":\"工作\",\"WorkName\":\"项目\"}", "{}"));
            throw new AssertionError("accepted a duplicate category setting");
        } catch (IOException expected) { }
    }

    private static void preservesKnownIdsAcrossRollingEdits() throws IOException {
        TaskData data = TaskData.empty();
        JsonObject task = data.addTask(null, "根任务", null, 1);
        JsonObject child = data.addTask(task, "子任务", "2024-02-29", 0);
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        data.write(output);
        TaskData restored = TaskData.read(new ByteArrayInputStream(output.toByteArray()));
        JsonObject root = restored.tasks.get(0).getAsJsonObject();
        equal("工作", restored.categoryName(root));
        equal("待开始", restored.statusName(root));
        equal(task.get("Id"), root.get("Id"));
        equal(child.get("Id"), TaskData.children(root).get(0).getAsJsonObject().get("Id"));
        check(!task.get("Id").equals(child.get("Id")), "new tasks share an ID");
        TaskData raw = TaskData.read(input("\ufeff[{\"Title\":\"旧任务\",\"Id\":\"00000000-0000-0000-0000-000000000000\"}]"));
        check(!"00000000-0000-0000-0000-000000000000".equals(raw.tasks.get(0).getAsJsonObject().get("Id").getAsString()), "zero UUID retained");
    }

    private static void rejectsExportsItCouldNotReopen() throws IOException {
        TaskData data = TaskData.empty();
        JsonObject parent = null;
        for (int depth = 0; depth < 65; depth++) {
            parent = data.addTask(parent, "任务", null, 0);
        }
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        try {
            data.write(output);
            throw new AssertionError("wrote a task tree beyond the readable depth");
        } catch (IOException expected) {
            equal(0, output.size());
        }
    }

    private static ByteArrayInputStream input(String value) {
        return new ByteArrayInputStream(value.getBytes(StandardCharsets.UTF_8));
    }

    private static ByteArrayInputStream bundle(String folder, String tasks, String colors, String statuses) throws IOException {
        ByteArrayOutputStream result = new ByteArrayOutputStream();
        try (ZipOutputStream zip = new ZipOutputStream(result)) {
            entry(zip, folder + "tasks.statuses.json", statuses);
            entry(zip, folder + "tasks.json", tasks);
            entry(zip, folder + "tasks.colors.json", colors);
            entry(zip, folder + "tasks.window.json", "{}");
        }
        return new ByteArrayInputStream(result.toByteArray());
    }

    private static void entry(ZipOutputStream zip, String path, String contents) throws IOException {
        zip.putNextEntry(new ZipEntry(path));
        zip.write(contents.getBytes(StandardCharsets.UTF_8));
        zip.closeEntry();
    }

    private static void reject(String value) throws IOException {
        try {
            TaskData.read(input(value));
            throw new AssertionError("accepted invalid tasks: " + value);
        } catch (IOException expected) { }
    }

    private static void check(boolean expected, String message) {
        if (!expected) throw new AssertionError(message);
    }

    private static void equal(Object expected, Object actual) {
        check(expected.equals(actual), "expected " + expected + ", got " + actual);
    }
}
