package com.deskcard.mobile;

import com.google.gson.Gson;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonNull;
import com.google.gson.JsonObject;
import com.google.gson.TypeAdapter;
import com.google.gson.stream.JsonReader;
import com.google.gson.stream.JsonToken;
import com.google.gson.stream.JsonWriter;

import java.io.FilterInputStream;
import java.io.FilterOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.io.OutputStreamWriter;
import java.io.PushbackInputStream;
import java.nio.charset.CodingErrorAction;
import java.nio.charset.StandardCharsets;
import java.time.LocalDate;
import java.time.format.DateTimeParseException;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.HashSet;
import java.util.IdentityHashMap;
import java.util.Iterator;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.UUID;
import java.util.regex.Pattern;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;
import java.util.zip.ZipOutputStream;

final class TaskData {
    private static final String TASKS = "tasks.json";
    private static final String COLORS = "tasks.colors.json";
    private static final String STATUSES = "tasks.statuses.json";
    private static final String SYNC_STATE = "deskcard-sync-state.json";
    private static final UUID EMPTY_ID = new UUID(0, 0);
    private static final Pattern DATE_FORMAT = Pattern.compile("[0-9]{4}-[0-9]{2}-[0-9]{2}");
    private static final TypeAdapter<JsonElement> JSON = new Gson().getAdapter(JsonElement.class);
    private static final int MAX_JSON_DEPTH = 128;
    private static final long AUTOMATIC_ORDER = Long.MIN_VALUE;
    private static final int TODO = 0;
    private static final int DOING = 1;
    private static final int DONE = 2;
    private static final int WAITING = 3;
    private static final int WORK = 1;
    private static final String[] STATUS_IDS = {"todo", "doing", "done", "waiting"};
    private static final String[] STATUS_NAMES = {"待开始", "进行中", "已完成", "等待"};
    private static final String[] CATEGORY_IDS = {"personal", "work", "research"};
    private static final String[] CATEGORY_NAMES = {"个人", "工作", "科研"};
    private static final String[] CATEGORY_NAME_KEYS = {"PersonalName", "WorkName", "ResearchName"};

    final JsonArray tasks;
    final JsonObject colors;
    final JsonObject statuses;

    private TaskData(JsonArray tasks, JsonObject colors, JsonObject statuses) {
        this.tasks = tasks;
        this.colors = colors;
        this.statuses = statuses;
    }

    static TaskData empty() {
        return new TaskData(new JsonArray(), new JsonObject(), new JsonObject());
    }

    TaskData copy() {
        return new TaskData(tasks.deepCopy(), colors.deepCopy(), statuses.deepCopy());
    }

    JsonArray displayRoots() {
        Map<String, ArrayList<JsonObject>> groups = new HashMap<>();
        ArrayList<String> categorySlots = new ArrayList<>(tasks.size());
        for (JsonElement element : tasks) {
            JsonObject task = element.getAsJsonObject();
            String category = categoryId(task).toLowerCase(Locale.ROOT);
            groups.computeIfAbsent(category, ignored -> new ArrayList<>()).add(task);
            categorySlots.add(category);
        }
        Map<String, Iterator<JsonObject>> ordered = new HashMap<>();
        for (Map.Entry<String, ArrayList<JsonObject>> group : groups.entrySet()) {
            group.getValue().sort(Comparator.comparingLong(TaskData::manualOrder));
            ordered.put(group.getKey(), group.getValue().iterator());
        }
        JsonArray display = new JsonArray();
        for (String category : categorySlots) {
            display.add(ordered.get(category).next());
        }
        return display;
    }

    private static long manualOrder(JsonObject task) {
        JsonElement rank = task.get("ManualOrder");
        if (rank == null || !rank.isJsonPrimitive() || !rank.getAsJsonPrimitive().isNumber()) {
            return AUTOMATIC_ORDER;
        }
        try {
            return rank.getAsBigDecimal().intValueExact();
        } catch (ArithmeticException | NumberFormatException error) {
            return AUTOMATIC_ORDER;
        }
    }

    JsonObject snapshot() {
        JsonObject snapshot = new JsonObject();
        snapshot.add("tasks", tasks);
        snapshot.add("colors", colors);
        snapshot.add("statuses", statuses);
        return snapshot;
    }

    static TaskData fromSnapshot(JsonObject snapshot) throws IOException {
        TaskData data = new TaskData(requireTasks(snapshot.get("tasks")),
            requireProfile(snapshot.get("colors")), requireProfile(snapshot.get("statuses")));
        validateDepth(data.tasks, 0);
        validateTasks(data.tasks);
        data.migrateIds();
        return data;
    }

    static final class Stored {
        TaskData data;
        JsonObject syncState;
        boolean invalidSyncState;
    }

    static TaskData read(InputStream source) throws IOException {
        return read(source, null);
    }

    static Stored readStored(InputStream source) throws IOException {
        Stored stored = new Stored();
        stored.data = read(source, stored);
        return stored;
    }

    private static TaskData read(InputStream source, Stored stored) throws IOException {
        PushbackInputStream input = new PushbackInputStream(source, 2);
        int first = input.read();
        int second = input.read();
        if (second >= 0) input.unread(second);
        if (first >= 0) input.unread(first);

        TaskData data;
        if (first == 'P' && second == 'K') {
            data = readZip(input, stored);
        } else {
            data = new TaskData(requireTasks(readJson(input)), new JsonObject(), new JsonObject());
        }
        validateTasks(data.tasks);
        data.migrateIds();
        return data;
    }

    private static TaskData readZip(InputStream input, Stored stored) throws IOException {
        Map<String, JsonElement> entries = new HashMap<>();
        String taskPath = null;
        try (ZipInputStream zip = new ZipInputStream(new FilterInputStream(input) {
            @Override public void close() { }
        })) {
            ZipEntry entry;
            while ((entry = zip.getNextEntry()) != null) {
                if (entry.isDirectory()) continue;
                String path = entry.getName().replace('\\', '/').toLowerCase(Locale.ROOT);
                while (path.startsWith("./")) path = path.substring(2);
                if (stored != null && SYNC_STATE.equals(path)) {
                    try {
                        JsonElement state = readJson(zip, MAX_JSON_DEPTH + 12);
                        if (stored.syncState != null || !state.isJsonObject()) {
                            stored.invalidSyncState = true;
                        } else {
                            stored.syncState = state.getAsJsonObject();
                        }
                    } catch (IOException failure) {
                        stored.invalidSyncState = true;
                    }
                    continue;
                }
                String name = path.substring(path.lastIndexOf('/') + 1);
                if (!(TASKS.equals(name) || COLORS.equals(name) || STATUSES.equals(name))) continue;
                if (entries.containsKey(path) || (TASKS.equals(name) && taskPath != null)) {
                    throw new IOException("压缩包内有重复的任务数据文件。");
                }
                entries.put(path, readJson(zip));
                if (TASKS.equals(name)) taskPath = path;
            }
        } catch (IllegalArgumentException error) {
            throw new IOException("压缩包无法读取。", error);
        }
        if (taskPath == null) throw new IOException("压缩包内找不到 tasks.json。");
        String folder = taskPath.substring(0, taskPath.length() - TASKS.length());
        return new TaskData(requireTasks(entries.get(taskPath)),
                requireProfile(entries.get(folder + COLORS)), requireProfile(entries.get(folder + STATUSES)));
    }

    static JsonElement readJson(InputStream input) throws IOException {
        return readJson(input, MAX_JSON_DEPTH);
    }

    private static JsonElement readJson(InputStream input, int maxDepth) throws IOException {
        JsonReader reader = new JsonReader(new InputStreamReader(input, StandardCharsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT)));
        try {
            JsonElement value = readJsonValue(reader, 0, maxDepth);
            if (reader.peek() != JsonToken.END_DOCUMENT) throw new IOException("JSON 数据后有多余内容。");
            return value;
        } catch (IllegalStateException error) {
            throw new IOException("无法读取 JSON 数据。", error);
        }
    }

    private static JsonElement readJsonValue(JsonReader reader, int depth, int maxDepth) throws IOException {
        if (depth > maxDepth) throw new IOException("任务文件嵌套过深。");
        switch (reader.peek()) {
            case BEGIN_OBJECT:
                JsonObject object = new JsonObject();
                reader.beginObject();
                while (reader.hasNext()) {
                    String name = reader.nextName();
                    if (object.has(name)) throw new IOException("JSON 数据含有重复字段。");
                    object.add(name, readJsonValue(reader, depth + 1, maxDepth));
                }
                reader.endObject();
                return object;
            case BEGIN_ARRAY:
                JsonArray array = new JsonArray();
                reader.beginArray();
                while (reader.hasNext()) array.add(readJsonValue(reader, depth + 1, maxDepth));
                reader.endArray();
                return array;
            default:
                return JSON.read(reader);
        }
    }

    private static void validateDepth(JsonElement element, int depth) throws IOException {
        if (depth > MAX_JSON_DEPTH) throw new IOException("任务文件嵌套过深。");
        if (element.isJsonArray()) {
            for (JsonElement child : element.getAsJsonArray()) validateDepth(child, depth + 1);
        } else if (element.isJsonObject()) {
            for (Map.Entry<String, JsonElement> child : element.getAsJsonObject().entrySet()) {
                validateDepth(child.getValue(), depth + 1);
            }
        }
    }

    private static JsonArray requireTasks(JsonElement value) throws IOException {
        if (value == null || !value.isJsonArray()) throw new IOException("任务文件应包含任务列表。");
        return value.getAsJsonArray();
    }

    private static JsonObject requireProfile(JsonElement value) throws IOException {
        if (value == null) return new JsonObject();
        if (!value.isJsonObject()) throw new IOException("分类或状态设置文件格式有误。");
        return value.getAsJsonObject();
    }

    private static void validateTasks(JsonArray items) throws IOException {
        for (JsonElement element : items) {
            if (!element.isJsonObject()) throw new IOException("任务列表包含无效的任务。");
            JsonObject item = element.getAsJsonObject();
            if (blank(string(item, "Title"))) throw new IOException("任务缺少名称。");
            validateEnum(item, "Priority", 2);
            validateEnum(item, "State", 3);
            validateEnum(item, "Category", 2);
            validateDate(item, "DueDate");
            validateDate(item, "CreatedDate");
            validateDate(item, "CompletedDate");
            JsonElement steps = item.get("Steps");
            if (steps == null) {
                item.add("Steps", new JsonArray());
            } else if (!steps.isJsonArray()) {
                throw new IOException("子任务列表无效。");
            }
            validateTasks(children(item));
        }
    }

    private static void validateEnum(JsonObject item, String key, int max) throws IOException {
        if (item.has(key) && integer(item, key, 0, max, -1) < 0) {
            throw new IOException("任务的优先级、状态或分类无效。");
        }
    }

    private static void validateDate(JsonObject task, String key) throws IOException {
        JsonElement value = task.get(key);
        if (value != null && !value.isJsonNull() && !validDate(string(task, key))) {
            throw new IOException("任务包含无效的日期。");
        }
    }

    void write(OutputStream output) throws IOException {
        writeStored(output, null);
    }

    void writeStored(OutputStream output, JsonObject syncState) throws IOException {
        validateDepth(tasks, 0);
        // Closing ZIP frees its deflater while the surrounding document stream stays caller-owned.
        try (ZipOutputStream zip = new ZipOutputStream(new FilterOutputStream(output) {
            @Override public void write(byte[] buffer, int offset, int length) throws IOException {
                out.write(buffer, offset, length);
            }
            @Override public void close() throws IOException { flush(); }
        })) {
            writeEntry(zip, TASKS, tasks);
            writeEntry(zip, COLORS, colors);
            writeEntry(zip, STATUSES, statuses);
            if (syncState != null) writeEntry(zip, SYNC_STATE, syncState);
        }
    }

    private static void writeEntry(ZipOutputStream zip, String name, JsonElement value) throws IOException {
        zip.putNextEntry(new ZipEntry(name));
        JsonWriter writer = new JsonWriter(new OutputStreamWriter(zip, StandardCharsets.UTF_8));
        writer.setSerializeNulls(true);
        JSON.write(writer, value);
        writer.flush();
        zip.closeEntry();
    }

    private void migrateIds() {
        Set<UUID> reserved = new HashSet<>();
        collectIds(tasks, reserved);
        migrateIds(tasks, reserved, new HashSet<UUID>());
    }

    private static void collectIds(JsonArray items, Set<UUID> ids) {
        for (JsonElement element : items) {
            JsonObject item = element.getAsJsonObject();
            UUID id = uuid(string(item, "Id"));
            if (id != null) ids.add(id);
            collectIds(children(item), ids);
        }
    }

    private static void migrateIds(JsonArray items, Set<UUID> reserved, Set<UUID> seen) {
        for (JsonElement element : items) {
            JsonObject item = element.getAsJsonObject();
            UUID id = uuid(string(item, "Id"));
            if (id == null || !seen.add(id)) id = newId(reserved);
            item.addProperty("Id", id.toString());
            migrateIds(children(item), reserved, seen);
        }
    }

    private static UUID uuid(String value) {
        if (value == null || value.length() != 36) return null;
        try {
            UUID id = UUID.fromString(value);
            return !EMPTY_ID.equals(id) && id.toString().equalsIgnoreCase(value) ? id : null;
        } catch (IllegalArgumentException error) {
            return null;
        }
    }

    private static UUID newId(Set<UUID> reserved) {
        UUID id;
        do { id = UUID.randomUUID(); } while (!reserved.add(id));
        return id;
    }

    static JsonArray children(JsonObject task) {
        return task.getAsJsonArray("Steps");
    }

    static String dueDate(JsonObject task) {
        String value = string(task, "DueDate");
        return validDate(value) ? value : null;
    }

    JsonObject addTask(JsonObject parentOrNull, String title, String dueDateOrNull, int priority) {
        JsonObject task = new JsonObject();
        editTask(task, title, dueDateOrNull, priority);
        Set<UUID> reserved = new HashSet<>();
        collectIds(tasks, reserved);
        task.addProperty("Id", newId(reserved).toString());
        task.addProperty("State", TODO);
        task.addProperty("Expanded", true);
        task.addProperty("CreatedDate", LocalDate.now().toString());
        task.add("Steps", new JsonArray());
        String category = parentOrNull == null ? defaultCategory() : categoryId(parentOrNull);
        int categoryKind = indexOf(CATEGORY_IDS, category);
        task.addProperty("Category", categoryKind < 0 ? WORK : categoryKind);
        if (categoryKind < 0) task.addProperty("CategoryId", category);

        Map<JsonObject, Integer> before = completionStates();
        (parentOrNull == null ? tasks : children(parentOrNull)).add(task);
        refreshCompletionDates(before);
        return task;
    }

    void editTask(JsonObject task, String title, String dueDateOrNull, int priority) {
        if (blank(title)) throw new IllegalArgumentException("请输入任务名称。");
        if (dueDateOrNull != null && !validDate(dueDateOrNull)) {
            throw new IllegalArgumentException("请选择有效的日期。");
        }
        if (priority < 0 || priority > 2) throw new IllegalArgumentException("请选择有效的优先级。");
        task.addProperty("Title", title.trim());
        task.addProperty("Priority", priority);
        if (dueDateOrNull == null) {
            task.add("DueDate", JsonNull.INSTANCE);
        } else {
            task.addProperty("DueDate", dueDateOrNull);
            if (string(task, "CreatedDate") == null) task.addProperty("CreatedDate", LocalDate.now().toString());
        }
    }

    boolean isDone(JsonObject task) {
        return summarizeState(task, null) == DONE;
    }

    void setDone(JsonObject task, boolean done) {
        Map<JsonObject, Integer> before = completionStates();
        setLeafStates(task, done);
        refreshCompletionDates(before);
    }

    private void setLeafStates(JsonObject task, boolean done) {
        JsonArray steps = children(task);
        if (steps.size() == 0) {
            if ((leafState(task) == DONE) != done) {
                task.addProperty("State", done ? DONE : TODO);
                task.remove("StatusId");
            }
        } else {
            for (JsonElement child : steps) setLeafStates(child.getAsJsonObject(), done);
        }
    }

    Map<JsonObject, Integer> completionStates() {
        Map<JsonObject, Integer> states = new IdentityHashMap<>();
        for (JsonElement task : tasks) summarizeState(task.getAsJsonObject(), states);
        return states;
    }

    void refreshCompletionDates(Map<JsonObject, Integer> before) {
        String today = LocalDate.now().toString();
        for (Map.Entry<JsonObject, Integer> entry : completionStates().entrySet()) {
            JsonObject task = entry.getKey();
            boolean wasDone = Integer.valueOf(DONE).equals(before.get(task));
            boolean nowDone = entry.getValue() == DONE;
            if (nowDone && !wasDone) task.addProperty("CompletedDate", today);
            if (!nowDone && wasDone) task.remove("CompletedDate");
        }
    }

    int summarizeState(JsonObject task, Map<JsonObject, Integer> states) {
        JsonArray steps = children(task);
        int result;
        if (steps.size() == 0) {
            result = leafState(task);
        } else {
            int childStates = 0;
            for (JsonElement child : steps) childStates |= 1 << summarizeState(child.getAsJsonObject(), states);
            if ((childStates & (1 << DOING)) != 0) result = DOING;
            else if ((childStates & (1 << WAITING)) != 0) result = WAITING;
            else if (childStates == (1 << DONE)) result = DONE;
            else result = (childStates & (1 << DONE)) != 0 ? DOING : TODO;
        }
        if (states != null) states.put(task, result);
        return result;
    }

    private int leafState(JsonObject task) {
        int fallback = integer(task, "State", TODO, WAITING, TODO);
        String id = string(task, "StatusId");
        int builtIn = indexOf(STATUS_IDS, id);
        if (builtIn >= 0 && !contains(statuses, "RemovedBuiltIns", id)) return builtIn;
        JsonObject selected = find(statuses, "Statuses", id);
        return integer(selected, "Kind", TODO, WAITING, fallback);
    }

    String statusName(JsonObject task) {
        String requested = children(task).size() == 0 ? string(task, "StatusId") : null;
        JsonObject named = find(statuses, "Statuses", requested);
        if (named != null && !contains(statuses, "RemovedBuiltIns", requested)) {
            String name = string(named, "Name");
            if (!blank(name)) return name;
        }
        int state = summarizeState(task, null);
        String id = STATUS_IDS[state];
        if (contains(statuses, "RemovedBuiltIns", id)) return state == DONE ? STATUS_NAMES[DONE] : "无状态";
        String override = string(find(statuses, "Statuses", id), "Name");
        return blank(override) ? STATUS_NAMES[state] : override;
    }

    String categoryName(JsonObject task) {
        String id = categoryId(task);
        int kind = indexOf(CATEGORY_IDS, id);
        if (kind < 0) return string(find(colors, "Categories", id), "Name");
        String override = string(colors, CATEGORY_NAME_KEYS[kind]);
        return blank(override) ? CATEGORY_NAMES[kind] : override;
    }

    String categoryId(JsonObject task) {
        String selected = string(task, "CategoryId");
        if (selected != null) selected = selected.trim();
        if (availableCategory(selected)) return selected;
        String fallback = CATEGORY_IDS[integer(task, "Category", 0, 2, WORK)];
        return availableCategory(fallback) ? fallback : defaultCategory();
    }

    private String defaultCategory() {
        if (availableCategory(CATEGORY_IDS[WORK])) return CATEGORY_IDS[WORK];
        for (JsonElement value : array(colors, "CategoryOrder")) {
            if (value.isJsonPrimitive() && value.getAsJsonPrimitive().isString()) {
                String id = value.getAsString();
                if (availableCategory(id)) return id;
            }
        }
        for (String id : CATEGORY_IDS) if (availableCategory(id)) return id;
        for (JsonElement value : array(colors, "Categories")) {
            if (!value.isJsonObject()) continue;
            String id = string(value.getAsJsonObject(), "Id");
            if (availableCategory(id)) return id;
        }
        return CATEGORY_IDS[WORK];
    }

    private boolean availableCategory(String id) {
        if (blank(id) || contains(colors, "RemovedCategories", id)) return false;
        return indexOf(CATEGORY_IDS, id) >= 0 || !blank(string(find(colors, "Categories", id), "Name"));
    }

    static boolean contains(JsonObject profile, String list, String id) {
        if (id == null) return false;
        for (JsonElement value : array(profile, list)) {
            if (value.isJsonPrimitive() && id.equalsIgnoreCase(value.getAsString())) return true;
        }
        return false;
    }

    static JsonObject find(JsonObject profile, String list, String id) {
        if (blank(id)) return null;
        for (JsonElement value : array(profile, list)) {
            if (!value.isJsonObject()) continue;
            JsonObject entry = value.getAsJsonObject();
            if (id.equalsIgnoreCase(string(entry, "Id"))) return entry;
        }
        return null;
    }

    static JsonArray array(JsonObject object, String key) {
        JsonElement value = object.get(key);
        return value != null && value.isJsonArray() ? value.getAsJsonArray() : new JsonArray();
    }

    static String string(JsonObject object, String key) {
        if (object == null) return null;
        JsonElement value = object.get(key);
        return value != null && value.isJsonPrimitive() && value.getAsJsonPrimitive().isString() ? value.getAsString() : null;
    }

    static int integer(JsonObject object, String key, int min, int max, int fallback) {
        if (object == null) return fallback;
        JsonElement value = object.get(key);
        if (value == null || !value.isJsonPrimitive() || !value.getAsJsonPrimitive().isNumber()) return fallback;
        try {
            int number = value.getAsBigDecimal().intValueExact();
            return number >= min && number <= max ? number : fallback;
        } catch (ArithmeticException | NumberFormatException error) {
            return fallback;
        }
    }

    private static int indexOf(String[] values, String key) {
        for (int index = 0; index < values.length; index++) {
            if (values[index].equalsIgnoreCase(key)) return index;
        }
        return -1;
    }

    private static boolean blank(String value) {
        if (value == null) return true;
        for (int i = 0; i < value.length(); i++) {
            char character = value.charAt(i);
            if (!Character.isWhitespace(character) && !Character.isSpaceChar(character)) return false;
        }
        return true;
    }

    private static boolean validDate(String value) {
        if (value == null || !DATE_FORMAT.matcher(value).matches()) return false;
        try {
            return LocalDate.parse(value).getYear() > 0;
        } catch (DateTimeParseException error) {
            return false;
        }
    }
}
