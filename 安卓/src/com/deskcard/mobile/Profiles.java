package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;
import java.util.regex.Pattern;

import static com.deskcard.mobile.TaskData.array;
import static com.deskcard.mobile.TaskData.children;
import static com.deskcard.mobile.TaskData.contains;
import static com.deskcard.mobile.TaskData.integer;
import static com.deskcard.mobile.TaskData.string;

/** Desktop category and workflow definitions. The task and profile fields stay in their original JSON objects. */
final class Profiles {
    static final class Option {
        final String id, name, hex;
        final int kind;
        final boolean custom;

        Option(String id, String name, String hex, int kind, boolean custom) {
            this.id = id;
            this.name = name;
            this.hex = hex;
            this.kind = kind;
            this.custom = custom;
        }

        @Override public String toString() { return name; }
    }

    private static final String[] CATEGORY_KEYS = {"Personal", "Work", "Research"};
    private static final Option[] CATEGORIES = {
        new Option("personal", "个人", "#FAEADB", 0, false),
        new Option("work", "工作", "#E2F0FB", 1, false),
        new Option("research", "科研", "#EEE5FB", 2, false)
    };
    // Indexed by WorkState. The desktop displays Waiting before Done.
    private static final Option[] STATES = {
        new Option("todo", "待开始", "#E7EDF1", 0, false),
        new Option("doing", "进行中", "#D0E5FB", 1, false),
        new Option("done", "已完成", "#CDE9D9", 2, false),
        new Option("waiting", "等待", "#FAE5BC", 3, false)
    };
    private static final Pattern HEX = Pattern.compile("#[0-9a-fA-F]{6}");
    private static final Pattern CUSTOM_ID = Pattern.compile("[0-9a-fA-F]{32}");
    private final TaskData data;
    private final List<Option> categories = new ArrayList<>();
    private final List<Option> statuses = new ArrayList<>();

    Profiles(TaskData data) {
        this.data = data;
        for (Option builtin : CATEGORIES) {
            if (contains(data.colors, "RemovedCategories", builtin.id)) continue;
            String key = CATEGORY_KEYS[builtin.kind];
            categories.add(option(builtin, data.colors, key + "Name", key));
        }
        addCustomEntries(true);
        if (data.colors.has("CategoryOrder")) {
            JsonArray order = array(data.colors, "CategoryOrder");
            categories.sort((a, b) -> Integer.compare(position(order, a.id), position(order, b.id)));
        }
        for (int code : new int[]{0, 1, 3, 2}) {
            Option builtin = STATES[code];
            if (contains(data.statuses, "RemovedBuiltIns", builtin.id)) continue;
            JsonObject entry = TaskData.find(data.statuses, "Statuses", builtin.id);
            statuses.add(option(builtin, entry, "Name", "Hex"));
        }
        addCustomEntries(false);
    }

    List<Option> categories() { return new ArrayList<>(categories); }
    List<Option> statuses() { return new ArrayList<>(statuses); }

    private void addCustomEntries(boolean category) {
        JsonArray entries = category ? array(data.colors, "Categories") : array(data.statuses, "Statuses");
        List<Option> list = category ? categories : statuses;
        for (JsonElement value : entries) {
            if (!value.isJsonObject()) continue;
            JsonObject entry = value.getAsJsonObject();
            String id = string(entry, "Id");
            if (id == null || !CUSTOM_ID.matcher(id).matches() || lookup(list, id) != null) continue;
            if (category && contains(data.colors, "RemovedCategories", id)) continue;
            String name = validName(string(entry, "Name"));
            if (name == null || usedName(list, id, name)) continue;
            int kind = category ? 1 : integer(entry, "Kind", 0, 3, -1);
            if (kind < 0) continue;
            Option preset = category ? CATEGORIES[1] : STATES[kind];
            list.add(new Option(id.toLowerCase(Locale.ROOT), name,
                color(string(entry, "Hex"), preset.hex), kind, true));
        }
    }

    private static Option option(Option preset, JsonObject object, String nameKey, String colorKey) {
        String name = validName(string(object, nameKey));
        return new Option(preset.id, name == null ? preset.name : name,
                color(string(object, colorKey), preset.hex), preset.kind, false);
    }

    private static String color(String value, String fallback) {
        return value != null && HEX.matcher(value).matches() ? value.toUpperCase(Locale.ROOT) : fallback;
    }

    private static String validName(String text) {
        String name = text == null ? "" : text.trim();
        if (name.isEmpty() || name.length() > 12) return null;
        for (int i = 0; i < name.length(); i++) if (Character.isISOControl(name.charAt(i))) return null;
        return name;
    }

    private static boolean usedName(List<Option> options, String id, String name) {
        for (Option option : options) {
            if (!option.id.equalsIgnoreCase(id) && option.name.equalsIgnoreCase(name)) return true;
        }
        return false;
    }

    private static int position(JsonArray ids, String id) {
        int index = 0;
        for (JsonElement value : ids) {
            if (value.isJsonPrimitive() && id.equalsIgnoreCase(value.getAsString())) return index;
            index++;
        }
        return Integer.MAX_VALUE;
    }

    private static Option lookup(List<Option> choices, String id) {
        for (Option option : choices) if (option.id.equalsIgnoreCase(id)) return option;
        return null;
    }

    Option category(JsonObject task) {
        Option option = lookup(categories, data.categoryId(task));
        return option == null ? (categories.isEmpty() ? CATEGORIES[1] : categories.get(0)) : option;
    }

    Option status(JsonObject task) {
        if (children(task).size() == 0) {
            Option custom = lookup(statuses, string(task, "StatusId"));
            if (custom != null) return custom;
        }
        int kind = data.summarizeState(task, null);
        Option result = lookup(statuses, STATES[kind].id);
        if (result != null) return result;
        if (kind == 2) return STATES[2];
        return new Option("", "无状态", STATES[0].hex, kind, false);
    }

    void setCategory(JsonObject task, String id) {
        // Mirror Windows' recovery for a retained task whose last category disappeared.
        if (categories.isEmpty() && "work".equals(id)) {
            removeReference("RemovedCategories", id);
            categories.add(CATEGORIES[1]);
        }
        Option option = require(true, id);
        applyCategory(task, option);
    }

    private static void applyCategory(JsonObject task, Option option) {
        task.addProperty("Category", option.kind);
        if (option.custom) task.addProperty("CategoryId", option.id);
        else task.remove("CategoryId");
        for (JsonElement child : children(task)) applyCategory(child.getAsJsonObject(), option);
    }

    void setStatus(JsonObject task, String id) {
        if (children(task).size() != 0) return;
        Option option = lookup(statuses, id);
        if (option == null && "done".equals(id)) option = STATES[2];
        if (option == null && ("todo".equals(id) || "".equals(id))) option = STATES[0];
        if (option == null) throw new IllegalArgumentException("找不到该状态。");
        Map<JsonObject, Integer> previous = data.completionStates();
        task.addProperty("State", option.kind);
        if (option.custom) task.addProperty("StatusId", option.id);
        else task.remove("StatusId");
        data.refreshCompletionDates(previous);
    }

    JsonObject find(String id) {
        return find(data.tasks, id, false);
    }

    void removeTask(String id) {
        Map<JsonObject, Integer> previous = data.completionStates();
        if (find(data.tasks, id, true) == null) throw new IllegalArgumentException("找不到该任务。");
        data.refreshCompletionDates(previous);
    }

    private static JsonObject find(JsonArray siblings, String id, boolean remove) {
        if (id == null) return null;
        for (int i = 0; i < siblings.size(); i++) {
            JsonObject task = siblings.get(i).getAsJsonObject();
            if (id.equalsIgnoreCase(string(task, "Id"))) {
                if (remove) siblings.remove(i);
                return task;
            }
            JsonObject found = find(children(task), id, remove);
            if (found != null) return found;
        }
        return null;
    }

    private Option require(boolean category, String id) {
        Option result = lookup(category ? categories : statuses, id);
        if (result == null) throw new IllegalArgumentException(category ? "找不到该分类。" : "找不到该状态。");
        return result;
    }

    Option addCategory(String name, String hex) {
        return write(true, null, name, hex, 1);
    }

    Option addStatus(String name, String hex, int kind) {
        return write(false, null, name, hex, kind);
    }

    void update(boolean category, String id, String name, String hex, int kind) {
        write(category, require(category, id), name, hex, kind);
    }

    private Option write(boolean category, Option existing, String name, String hex, int kind) {
        List<Option> options = category ? categories : statuses;
        String id = existing == null ? UUID.randomUUID().toString().replace("-", "") : existing.id;
        String label = validName(name);
        if (label == null) throw new IllegalArgumentException("请输入 1 至 12 个字符的名称，不含换行。");
        if (usedName(options, id, label)) throw new IllegalArgumentException("该名称已被使用。");
        if (category) kind = existing == null ? 1 : existing.kind;
        if (kind < 0 || kind > 3) throw new IllegalArgumentException("请选择基础进度。");
        if (existing != null && !existing.custom && kind != existing.kind) {
            throw new IllegalArgumentException("内置状态的基础进度固定。");
        }
        String normalized = color(hex, null);
        if (normalized == null && (hex != null || !category)) throw new IllegalArgumentException("请填写 #RRGGBB 格式的颜色。");
        Option result = new Option(id, label, normalized == null ? CATEGORIES[kind].hex : normalized, kind,
            existing == null || existing.custom);
        Map<JsonObject, Integer> previous = category ? null : data.completionStates();
        if (existing == null) options.add(result);
        else options.set(options.indexOf(existing), result);
        if (category) {
            if (result.custom) {
                JsonObject entry = TaskData.find(data.colors, "Categories", id);
                if (entry == null) {
                    entry = new JsonObject();
                    entry.addProperty("Id", id);
                    listForEdit(data.colors, "Categories").add(entry);
                }
                entry.addProperty("Name", label);
                optional(entry, "Hex", normalized);
            } else {
                String key = CATEGORY_KEYS[kind];
                optional(data.colors, key + "Name", CATEGORIES[kind].name.equals(label) ? null : label);
                optional(data.colors, key, normalized);
            }
        } else {
            saveStatuses();
            if (existing != null && existing.kind != result.kind) updateAssigned(data.tasks, result, false);
            data.refreshCompletionDates(previous);
        }
        return result;
    }

    // Custom status edits also update the stored State used if another device later removes the status.
    private static void updateAssigned(JsonArray siblings, Option option, boolean remove) {
        for (JsonElement value : siblings) {
            JsonObject task = value.getAsJsonObject();
            if (option.id.equalsIgnoreCase(string(task, "StatusId"))) {
                task.addProperty("State", option.kind);
                if (remove) task.remove("StatusId");
            }
            updateAssigned(children(task), option, remove);
        }
    }

    private void saveStatuses() {
        JsonArray values = new JsonArray();
        for (Option option : statuses) {
            JsonObject record = TaskData.find(data.statuses, "Statuses", option.id);
            if (record == null) record = new JsonObject();
            record.addProperty("Id", option.id);
            record.addProperty("Kind", option.kind);
            record.addProperty("Name", option.name);
            record.addProperty("Hex", option.hex);
            values.add(record);
        }
        data.statuses.add("Statuses", values);
    }

    private static void optional(JsonObject object, String key, String value) {
        if (value == null) object.remove(key);
        else object.addProperty(key, value);
    }

    private static JsonArray listForEdit(JsonObject object, String key) {
        JsonArray array = array(object, key);
        object.add(key, array);
        return array;
    }

    void move(boolean category, String id, int direction) {
        List<Option> options = category ? categories : statuses;
        Option item = require(category, id);
        int source = options.indexOf(item);
        int target = source + direction;
        if (target < 0 || target >= options.size() || Math.abs(direction) != 1) return;
        if (!category && (!item.custom || !options.get(target).custom)) return;
        Collections.swap(options, source, target);
        if (category) {
            JsonArray order = new JsonArray();
            for (Option option : categories) order.add(option.id);
            data.colors.add("CategoryOrder", order);
        } else {
            saveStatuses();
        }
    }

    int categoryCount(String id) {
        int count = 0;
        for (JsonElement value : data.tasks) {
            if (category(value.getAsJsonObject()).id.equalsIgnoreCase(id)) count++;
        }
        return count;
    }

    private void removeReference(String key, String id) {
        JsonArray existing = array(data.colors, key);
        for (int i = existing.size() - 1; i >= 0; i--) {
            JsonElement item = existing.get(i);
            if (item.isJsonPrimitive() && id.equalsIgnoreCase(item.getAsString())) existing.remove(i);
        }
        if (existing.size() == 0) data.colors.remove(key);
    }

    void remove(boolean category, String id) {
        Option option = require(category, id);
        if (category) {
            for (int i = data.tasks.size() - 1; i >= 0; i--) {
                if (category(data.tasks.get(i).getAsJsonObject()).id.equals(option.id)) data.tasks.remove(i);
            }
            categories.remove(option);
            listForEdit(data.colors, "RemovedCategories").add(option.id);
            if (option.custom) {
                JsonArray custom = array(data.colors, "Categories");
                custom.remove(TaskData.find(data.colors, "Categories", option.id));
            } else {
                String key = CATEGORY_KEYS[option.kind];
                data.colors.remove(key);
                data.colors.remove(key + "Name");
            }
            removeReference("PinnedCategories", option.id);
            removeReference("CategoryOrder", option.id);
        } else {
            Map<JsonObject,Integer> previous = data.completionStates();
            statuses.remove(option);
            if (!option.custom) listForEdit(data.statuses, "RemovedBuiltIns").add(option.id);
            saveStatuses();
            updateAssigned(data.tasks, option, true);
            data.refreshCompletionDates(previous);
        }
    }
}
