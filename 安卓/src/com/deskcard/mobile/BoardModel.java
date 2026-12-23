package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

import static com.deskcard.mobile.TaskData.array;
import static com.deskcard.mobile.TaskData.children;
import static com.deskcard.mobile.TaskData.integer;
import static com.deskcard.mobile.TaskData.string;

/** One presentation of a TaskData snapshot. Changes are made only to the detached
 * TaskData passed to move, togglePin or review, never to rows being displayed. */
final class BoardModel {
    private static final String PINS = "PinnedCategories";
    private static final int DONE = 2;
    private final String today = LocalDate.now().toString();
    private final Profiles profiles;
    private final List<Tab> tabs = new ArrayList<>();
    private final List<Row> rows = new ArrayList<>();
    private int total, completed, reviews;

    static final class Tab {
        final String filter, label, hex;
        final int count;

        Tab(String filter, String label, String hex, int count) {
            this.filter = filter;
            this.label = label;
            this.hex = hex;
            this.count = count;
        }
    }

    static final class Row {
        final JsonObject task;
        final String parentId, categoryId, reviewLabel, reviewSummary;
        final int depth;
        final boolean heading, expanded, hasVisibleChildren, canUndo;

        Row(Node node, String parentId, int depth, String categoryId, boolean heading,
            boolean expanded, boolean hasVisibleChildren) {
            this.task = node.task;
            this.parentId = parentId;
            this.depth = depth;
            this.categoryId = categoryId;
            this.heading = heading;
            this.expanded = expanded;
            this.hasVisibleChildren = hasVisibleChildren;
            JsonObject change = latest(task);
            reviewLabel = change == null ? null : bool(change, "Added", false) ? "新增" : "修改";
            canUndo = change != null && (parentId == null || !bool(change, "Added", false)) && BoardModel.canUndo(task);
            reviewSummary = change == null ? null : summary(task, change, canUndo, node.status.name);
        }
    }

    List<Tab> tabs() { return tabs; }
    List<Row> rows() { return rows; }
    int total() { return total; }
    int completed() { return completed; }
    int reviews() { return reviews; }

    BoardModel(TaskData data, String filter, String category, boolean showAll) {
        profiles = new Profiles(data);
        Set<String> selected = new HashSet<>(pinned(data));
        Map<String, List<Node>> groups = new LinkedHashMap<>();
        for (Profiles.Option option : profiles.categories()) groups.put(option.id, new ArrayList<>());
        if (groups.containsKey(category)) selected.add(category);
        List<Node> roots = new ArrayList<>();
        for (JsonElement item : data.tasks) {
            JsonObject task = item.getAsJsonObject();
            String group = profiles.category(task).id;
            boolean included = showAll || selected.isEmpty() || selected.contains(group);
            Node node = new Node(task, included);
            if (included) roots.add(node);
            groups.computeIfAbsent(group, key -> new ArrayList<>()).add(node);
        }
        if (reviews > 0) tabs.add(new Tab("review", "待确认", null, reviews));
        addTab(roots, "all", "全部", null);
        addTab(roots, "today", "今天", null);
        addTab(roots, "urgent", "紧急", null);
        boolean hasDone = false;
        for (Profiles.Option option : profiles.statuses()) {
            if (!option.custom && option.kind == DONE) {
                hasDone = true;
                addTab(roots, "done", "已完成", option.hex);
                if (option.name.equals("已完成")) continue;
            }
            addTab(roots, "s:" + option.id, option.name.equals("已完成") ? "状态：已完成" : option.name, option.hex);
        }
        if (!hasDone) addTab(roots, "done", "已完成", "#CDE9D9");
        String active = "all";
        for (Tab tab : tabs) if (tab.filter.equals(filter)) active = filter;
        int groupCount = 0;
        for (List<Node> group : groups.values()) {
            for (int i = group.size() - 1; i >= 0; --i) {
                Node node = group.get(i);
                if (!node.matches.contains(active) || (!node.included && !active.equals("review"))) group.remove(i);
            }
            if (!group.isEmpty()) groupCount++;
        }
        Comparator<Node> order = Comparator.comparing((Node node) -> node.status.kind == DONE)
            .thenComparing((a, b) -> baseOrder(a.task, b.task));
        for (Map.Entry<String, List<Node>> group : groups.entrySet()) {
            List<Node> nodes = group.getValue();
            nodes.sort(order);
            for (int i = 0; i < nodes.size(); i++)
                append(nodes.get(i), null, 0, group.getKey(), groupCount > 1 && i == 0, active, false);
        }
    }

    private void addTab(List<Node> roots, String filter, String label, String hex) {
        int count = 0;
        for (Node root : roots) if (root.matches.contains(filter)) count++;
        tabs.add(new Tab(filter, label, hex, count));
    }

    // The tab count is the number of matching root cards. Footer progress counts
    // leaves, including previously completed tasks not shown in the active tabs.
    private final class Node {
        final JsonObject task;
        final Profiles.Option status;
        final List<Node> steps = new ArrayList<>();
        final Set<String> matches = new HashSet<>();
        final boolean included;
        String lastCompletion;

        Node(JsonObject task, boolean included) {
            this.task = task;
            this.included = included;
            status = profiles.status(task);
            lastCompletion = string(task, "CompletedDate");
            if (latest(task) != null) {
                reviews++;
                matches.add("review");
            }
            for (JsonElement child : children(task)) {
                Node step = new Node(child.getAsJsonObject(), included);
                steps.add(step);
                matches.addAll(step.matches);
                if (step.lastCompletion != null && (lastCompletion == null || lastCompletion.compareTo(step.lastCompletion) < 0))
                    lastCompletion = step.lastCompletion;
            }
            if (included && steps.isEmpty()) {
                total++;
                if (status.kind == DONE) completed++;
            }
            if (status.kind == DONE) matches.add("done");
            if (status.kind == DONE && !today.equals(lastCompletion)) {
                matches.removeIf(key -> !key.equals("done") && !key.equals("review"));
            } else {
                matches.add("all");
                matches.add("s:" + status.id);
                if (ownMatch("today")) matches.add("today");
                if (ownMatch("urgent")) matches.add("urgent");
            }
        }

        boolean ownMatch(String filter) {
            switch (filter) {
                case "all": return true;
                case "today": return today.equals(string(task, "DueDate"));
                case "urgent": return integer(task, "Priority", 0, 2, 0) == 2;
                default: return filter.equals("s:" + status.id);
            }
        }
    }

    private void append(Node node, String parent, int depth, String group, boolean heading,
                        String filter, boolean showActiveChildren) {
        if (node.ownMatch(filter)) {
            boolean matchingStatus = false;
            if (filter.startsWith("s:"))
                for (Node child : node.steps) if (child.matches.contains(filter)) matchingStatus = true;
            if (!matchingStatus) showActiveChildren = true;
        }
        String childFilter = showActiveChildren ? "all" : filter;
        boolean visible = false;
        for (Node child : node.steps) if (child.matches.contains(childFilter)) visible = true;
        boolean expanded = filter.equals("review") || bool(node.task, "Expanded", true);
        rows.add(new Row(node, parent, depth, group, heading, expanded, visible));
        if (expanded && visible) {
            for (Node child : node.steps) if (child.matches.contains(childFilter))
                append(child, string(node.task, "Id"), depth + 1, group, false, filter, showActiveChildren);
        }
    }

    static List<String> pinned(TaskData data) {
        List<String> pins = new ArrayList<>();
        List<Profiles.Option> options = new Profiles(data).categories();
        for (JsonElement item : array(data.colors, PINS)) {
            if (!item.isJsonPrimitive() || !item.getAsJsonPrimitive().isString()) continue;
            for (Profiles.Option option : options) {
                if (option.id.equalsIgnoreCase(item.getAsString()) && !pins.contains(option.id)) pins.add(option.id);
            }
        }
        return pins;
    }

    static void togglePin(TaskData data, String id) {
        List<String> pins = pinned(data);
        if (!pins.remove(id)) {
            for (Profiles.Option option : new Profiles(data).categories())
                if (option.id.equals(id)) pins.add(id);
        }
        JsonArray json = new JsonArray();
        for (String pin : pins) json.add(pin);
        if (pins.isEmpty()) data.colors.remove(PINS);
        else data.colors.add(PINS, json);
    }

    // Completion is a temporary display grouping, never part of the stored rank.
    private static int baseOrder(JsonObject left, JsonObject right) {
        boolean manual = left.has("ManualOrder") && !left.get("ManualOrder").isJsonNull();
        boolean other = right.has("ManualOrder") && !right.get("ManualOrder").isJsonNull();
        if (manual != other) return manual ? 1 : -1;
        if (manual) return Integer.compare(integer(left, "ManualOrder", Integer.MIN_VALUE, Integer.MAX_VALUE, 0),
            integer(right, "ManualOrder", Integer.MIN_VALUE, Integer.MAX_VALUE, 0));
        int priority = Integer.compare(integer(right, "Priority", 0, 2, 0), integer(left, "Priority", 0, 2, 0));
        if (priority != 0) return priority;
        String first = TaskData.dueDate(left), second = TaskData.dueDate(right);
        return (first == null ? "9999-12-31" : first).compareTo(second == null ? "9999-12-31" : second);
    }

    static boolean move(TaskData data, String id, String targetId, boolean after) {
        if (id == null || targetId == null || id.equals(targetId)) return false;
        Profiles profiles = new Profiles(data);
        JsonObject moving = profiles.find(id), target = profiles.find(targetId);
        if (moving == null || target == null) return false;
        if (indexOf(data.tasks, moving) >= 0) {
            if (indexOf(data.tasks, target) < 0) return false;
            return place(data, profiles, moving, target, profiles.category(target).id, after);
        }
        return moveSiblings(data.tasks, moving, target, after);
    }

    static boolean moveToCategory(TaskData data, String id, String categoryId) {
        Profiles profiles = new Profiles(data);
        JsonObject moving = profiles.find(id);
        if (moving == null || indexOf(data.tasks, moving) < 0) return false;
        for (Profiles.Option group : profiles.categories()) if (group.id.equals(categoryId))
            return place(data, profiles, moving, null, categoryId, true);
        return false;
    }

    private static boolean place(TaskData data, Profiles profiles, JsonObject moving, JsonObject target,
                                 String category, boolean after) {
        List<JsonObject> cards = new ArrayList<>();
        for (JsonElement element : data.tasks) {
            JsonObject root = element.getAsJsonObject();
            if (profiles.category(root).id.equals(category)) cards.add(root);
        }
        cards.sort(BoardModel::baseOrder);

        // Reorder only the slots belonging to the moving card's completion group.
        // The other group's slots must survive a later change of status.
        boolean done = profiles.status(moving).kind == DONE;
        List<Integer> slots = new ArrayList<>();
        List<JsonObject> peers = new ArrayList<>();
        for (int i = 0; i < cards.size(); i++) {
            JsonObject card = cards.get(i);
            if (card != moving && (profiles.status(card).kind == DONE) != done) continue;
            slots.add(i);
            peers.add(card);
        }
        int before = peers.indexOf(moving);
        if (before >= 0) peers.remove(before);
        int dest = target == null ? peers.size() : peers.indexOf(target);
        // A drop across the divider stops at the nearest edge of this group.
        if (dest < 0) dest = done ? 0 : peers.size();
        else if (target != null && after) dest++;
        if (before == dest) return false;
        peers.add(dest, moving);
        if (before < 0) {
            profiles.setCategory(moving, category);
            moving.addProperty("CategoryFeedback", System.currentTimeMillis());
            slots.add(cards.size());
            cards.add(moving);
        }
        for (int i = 0; i < peers.size(); i++) cards.set(slots.get(i), peers.get(i));
        for (int i = 0; i < cards.size(); i++) cards.get(i).addProperty("ManualOrder", i);
        return true;
    }

    private static int indexOf(JsonArray tasks, JsonObject item) {
        for (int i = 0; i < tasks.size(); i++) if (tasks.get(i) == item) return i;
        return -1;
    }

    private static boolean moveSiblings(JsonArray tasks, JsonObject moving, JsonObject target, boolean after) {
        int from = indexOf(tasks, moving);
        if (from < 0) {
            for (JsonElement item : tasks) if (moveSiblings(children(item.getAsJsonObject()), moving, target, after)) return true;
            return false;
        }
        int to = indexOf(tasks, target);
        if (to < 0) return false;
        if (after) to++;
        if (from < to) to--;
        if (to == from) return false;
        int direction = from < to ? 1 : -1;
        for (int i = from; i != to; i += direction) tasks.set(i, tasks.get(i + direction));
        tasks.set(to, moving);
        return true;
    }

    private static boolean bool(JsonObject object, String field, boolean fallback) {
        JsonElement value = object.get(field);
        return value != null && value.isJsonPrimitive() && value.getAsJsonPrimitive().isBoolean()
                ? value.getAsBoolean() : fallback;
    }

    private static JsonObject latest(JsonObject task) {
        JsonArray changes = array(task, "Reviews");
        if (changes.size() == 0) return null;
        JsonElement latest = changes.get(changes.size() - 1);
        return latest.isJsonObject() ? latest.getAsJsonObject() : null;
    }

    private static String summary(JsonObject task, JsonObject latest, boolean reversible, String status) {
        if (!reversible) {
            String note = string(task, "CompletionNote");
            return string(latest, "Date") + "   " + status + "   ·   已手动编辑" + (note == null ? "" : "\n" + note);
        }
        StringBuilder text = new StringBuilder();
        for (JsonElement entry : array(task, "Reviews")) {
            if (!entry.isJsonObject()) continue;
            JsonObject update = entry.getAsJsonObject();
            String date = string(update, "Date"), before = string(update, "Before"), after = string(update, "After");
            if (text.length() > 0) text.append('\n');
            text.append(date).append("   ");
            if (!bool(update, "Added", false) && before != null && !before.equals(after)) text.append(before).append(" → ");
            text.append(after);
            String note = string(update, "Append");
            if (note != null) {
                note = note.trim();
                if (date != null && note.startsWith(date + " ")) note = note.substring(date.length() + 1);
                if (!note.isEmpty()) text.append('\n').append(note);
            }
        }
        return text.toString();
    }

    static boolean canUndo(JsonObject task) {
        JsonObject change = latest(task);
        if (change == null || integer(change, "State", 0, 3, -1) < 0
                || !string(task, "Title").equals(string(change, "Title"))) return false;
        if (bool(change, "Added", false)
                && (children(task).size() != 0 || array(task, "CompletionImages").size() != 0)) return false;
        String append = string(change, "Append"), note = string(task, "CompletionNote");
        if (append != null && (note == null || !note.endsWith(append))) return false;
        return ReviewSignature.matches(task, string(change, "Signature"));
    }

    /** id==null applies to every pending item, newest update first. Recheck
     * signatures against the draft to preserve manual edits made since review. */
    static int review(TaskData data, String id, boolean undo) {
        List<JsonObject> changes = new ArrayList<>();
        collectReviews(data.tasks, changes);
        for (JsonObject task : changes) {
            if (id != null && !id.equals(string(task, "Id"))) continue;
            JsonObject change;
            while ((change = latest(task)) != null) {
                boolean added = bool(change, "Added", false);
                if (undo) {
                    int root = indexOf(data.tasks, task);
                    if ((added && root < 0) || !canUndo(task)) break;
                    if (added) data.tasks.remove(root);
                    else undoChange(data, task, change);
                }
                JsonArray list = task.getAsJsonArray("Reviews");
                list.remove(list.size() - 1);
                if (list.size() == 0) task.remove("Reviews");
                if (id != null || added) break;
            }
        }
        changes.clear();
        collectReviews(data.tasks, changes);
        return changes.size();
    }

    private static void collectReviews(JsonArray tasks, List<JsonObject> result) {
        for (JsonElement entry : tasks) {
            JsonObject item = entry.getAsJsonObject();
            if (latest(item) != null) result.add(item);
            collectReviews(children(item), result);
        }
    }

    private static void undoChange(TaskData data, JsonObject task, JsonObject change) {
        Map<JsonObject, Integer> before = data.completionStates();
        task.addProperty("State", change.get("State").getAsInt());
        String statusId = string(change, "StatusId");
        if (statusId == null) task.remove("StatusId");
        else task.addProperty("StatusId", statusId);
        String append = string(change, "Append");
        if (append != null) {
            String note = string(task, "CompletionNote");
            String original = note.substring(0, note.length() - append.length());
            if (original.isEmpty()) task.remove("CompletionNote");
            else task.addProperty("CompletionNote", original);
        }
        data.refreshCompletionDates(before);
        String date = string(change, "CompletedDate");
        if (date == null) task.remove("CompletedDate");
        else task.addProperty("CompletedDate", date);
    }
}
