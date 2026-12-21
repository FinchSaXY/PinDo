package com.deskcard.mobile;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.lang.reflect.Method;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.util.Map;
import java.util.TreeMap;

/** Merge local device documents offline, without starting a server or publishing anything. */
public final class DesktopSnapshotTest {
    public static void main(String[] args) throws Exception {
        if (args.length == 0) throw new IllegalArgumentException("Select a desktop document first");
        Class<?> records = Class.forName(DriveSync.class.getName() + "$Records");
        java.lang.reflect.Constructor<?> ctor = records.getDeclaredConstructor();
        ctor.setAccessible(true);
        Object combined = ctor.newInstance();
        Method read = records.getDeclaredMethod("read", JsonObject.class);
        Method heads = records.getDeclaredMethod("heads");
        Method encode = DriveSync.class.getDeclaredMethod("encode", Map.class);
        read.setAccessible(true);
        heads.setAccessible(true);
        encode.setAccessible(true);
        JsonObject desktop = null;
        for (String path : args) {
            try (InputStream input = Files.newInputStream(Paths.get(path))) {
                JsonObject current = TaskData.readJson(input).getAsJsonObject();
                if (desktop == null) desktop = current;
                read.invoke(combined, current);
            }
        }
        JsonObject document = (JsonObject) encode.invoke(null, heads.invoke(combined));
        if (document.get("version").getAsInt() != 1) throw new AssertionError("Unknown document");
        Map<String, JsonElement> shown = new TreeMap<>();
        int tasks = 0;
        for (Map.Entry<String, JsonElement> record : document.getAsJsonObject("records").entrySet()) {
            // Use the same winner selection as the Android client after merging.
            JsonElement selected = null;
            for (JsonElement revision : record.getValue().getAsJsonArray()) {
                selected = revision.getAsJsonObject().get("value");
                if (!selected.isJsonNull()) break;
            }
            if (selected == null) throw new AssertionError("Missing version");
            shown.put(record.getKey(), selected);
            if (record.getKey().startsWith("task:") && !selected.isJsonNull()) tasks++;
        }
        Method rebuild = DriveSync.class.getDeclaredMethod("materialize", Map.class);
        rebuild.setAccessible(true);
        JsonObject snapshot = (JsonObject) rebuild.invoke(null, shown);
        TaskData model = TaskData.fromSnapshot(snapshot.deepCopy());
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        JsonObject state = new JsonObject();
        state.add("document", document);
        model.writeStored(bytes, state);
        TaskData.Stored restored = TaskData.readStored(new ByteArrayInputStream(bytes.toByteArray()));
        if (restored.invalidSyncState || !DriveSync.equivalent(state, restored.syncState)
                || !DriveSync.equivalent(snapshot, restored.data.snapshot())) {
            throw new AssertionError("Task contents changed during storage");
        }
        int displayed = 0;
        for (JsonElement item : restored.data.displayRoots()) {
            displayed += visit(restored.data, item.getAsJsonObject());
        }
        if (displayed != tasks) throw new AssertionError("Missing tasks after display ordering");
        JsonElement colors = desktop.getAsJsonObject("records").get("colors");
        if (colors != null && !DriveSync.equivalent(colors.getAsJsonArray().get(0).getAsJsonObject().get("value"),
                restored.data.colors)) throw new AssertionError("Another device changed the desktop appearance");
        BoardModel board = new BoardModel(restored.data, "all", null, true);
        for (BoardModel.Tab tab : board.tabs()) new BoardModel(restored.data, tab.filter, null, true);
        System.out.println("PASS board appearance and filters after merging " + args.length + " device file(s)");
        System.out.println("PASS offline Android storage and display of " + tasks + " tasks and subtasks");
    }

    private static int visit(TaskData model, JsonObject task) {
        model.statusName(task);
        model.categoryName(task);
        model.isDone(task);
        int count = 1;
        for (JsonElement child : TaskData.children(task)) count += visit(model, child.getAsJsonObject());
        return count;
    }
}
