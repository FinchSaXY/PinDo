package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

import java.time.LocalDate;
import java.util.HashMap;
import java.util.Map;

/** An editor owns its snapshot. A nested editor commits only to its parent's snapshot. */
final class CardDraft {
    final TaskData board;
    final String id;
    final boolean added;
    final boolean step;
    private final TaskData source;
    private final String initialCategory;
    enum CategoryOrigin {
        DEFAULT("默认分类"), SUGGESTED("模型建议"), HISTORY("个性化建议"), MANUAL("手动选择");
        final String label;
        CategoryOrigin(String label) { this.label = label; }
    }
    private CategoryOrigin categoryOrigin = CategoryOrigin.DEFAULT;

    CardDraft(TaskData source, String taskId, String parentId, String categoryId, String filter) {
        this(source, taskId, parentId, categoryId, filter, true);
    }

    CardDraft(TaskData source, String taskId, String parentId, String categoryId, String filter,
              boolean explicitCategory) {
        this.source = source;
        board = source.copy();
        added = taskId == null;
        step = parentId != null;
        Profiles profiles = profiles();
        JsonObject parent = step ? profiles.find(parentId) : null;
        if (step && parent == null) throw new IllegalArgumentException("上级任务不存在");
        if (added) {
            JsonObject item = board.addTask(parent, "新任务", "today".equals(filter) ? LocalDate.now().toString() : null,
                    "urgent".equals(filter) ? 2 : 0);
            item.addProperty("Title", "");
            id = item.get("Id").getAsString();
            if (step) {
                parent.addProperty("Expanded", true);
            } else {
                // Keep new root tasks ahead of older peers, just like the desktop list.
                for (int i = board.tasks.size() - 1; i > 0; --i) board.tasks.set(i, board.tasks.get(i - 1));
                board.tasks.set(0, item);
                for (Profiles.Option status : profiles.statuses()) {
                    if ("doing".equals(status.id)) { profiles.setStatus(item, status.id); break; }
                }
                if (categoryId != null) for (Profiles.Option option : profiles.categories()) {
                    if (categoryId.equals(option.id)) {
                        profiles.setCategory(item, option.id);
                        if (explicitCategory) categoryOrigin = CategoryOrigin.MANUAL;
                        break;
                    }
                }
            }
            if (filter != null && filter.startsWith("s:")) for (Profiles.Option option : profiles.statuses()) {
                if (filter.substring(2).equals(option.id)) { profiles.setStatus(item, option.id); break; }
            }
        } else {
            id = taskId;
        }
        JsonObject item = task();
        initialCategory = profiles.category(item).id;
        if (step) profiles.setCategory(item, profiles.category(parent).id);
    }

    Profiles profiles() { return new Profiles(board); }

    JsonObject task() {
        JsonObject result = profiles().find(id);
        if (result == null) throw new IllegalStateException("任务不存在");
        return result;
    }

    void setStatus(String value) { profiles().setStatus(task(), value); }
    void setCategory(String value) {
        profiles().setCategory(task(), value);
        categoryOrigin = CategoryOrigin.MANUAL;
    }

    CategoryOrigin categoryOrigin() { return categoryOrigin; }

    boolean basedOn(TaskData data) { return source == data; }

    void suggestCategory(String title, String modelId) {
        if (!added || step || categoryOrigin != CategoryOrigin.DEFAULT) return;
        // Consult the saved list, never the draft containing this suggestion.
        if (!applySuggestion(PersonalCategory.predict(source,title),CategoryOrigin.HISTORY))
            applySuggestion(modelId,CategoryOrigin.SUGGESTED);
    }

    private boolean applySuggestion(String id, CategoryOrigin origin) {
        if (id == null) return false;
        Profiles choices = profiles();
        for (Profiles.Option option : choices.categories()) {
            if (id.equals(option.id) && (!option.custom || origin == CategoryOrigin.HISTORY)) {
                choices.setCategory(task(), id);
                categoryOrigin = origin;
                return true;
            }
        }
        return false;
    }
    void remove() { profiles().removeTask(id); }
    boolean alreadyCaptured(String original) { return NoticeDraft.duplicate(source, original); }

    void finish(String title, String due, int priority, String note) {
        JsonObject item = task();
        board.editTask(item, title, due, priority);
        if (!item.has("CreatedDate") || item.get("CreatedDate").isJsonNull()) {
            item.addProperty("CreatedDate", LocalDate.now().toString());
        }
        if (note.trim().isEmpty()) item.remove("CompletionNote");
        else item.addProperty("CompletionNote", note);
        String category = profiles().category(item).id;
        if (!initialCategory.equals(category)) item.remove("ManualOrder");
        profiles().setCategory(item, category);
    }

    void commit(TaskData next) {
        // Refuse a stale edit after a racing change. Never overwrite a newer sync result.
        if (source != next && (!source.tasks.equals(next.tasks) || !source.colors.equals(next.colors)
                || !source.statuses.equals(next.statuses))) {
            throw new IllegalStateException("列表已更新，请重新编辑");
        }
        // Only a deliberate category choice is feedback. Preserve older tasks'
        // original evidence across unrelated edits, and never mark inherited steps.
        boolean manual = categoryOrigin == CategoryOrigin.MANUAL;
        if (!step && (added || manual)) {
            JsonObject saved = profiles().find(id);
            if (saved != null) saved.addProperty("CategoryFeedback", manual ? System.currentTimeMillis() : -1L);
        }
        // Only the final transition matters. Trying another status, or adding then
        // removing a child in the dialog, must not reset an old completion date.
        Map<String, JsonElement> oldDates = new HashMap<>();
        source.completionStates().forEach((task, state) -> {
            if (state == 2) oldDates.put(task.get("Id").getAsString(), task.get("CompletedDate"));
        });
        board.completionStates().forEach((task, state) -> {
            String taskId = task.get("Id").getAsString();
            if (state != 2 || !oldDates.containsKey(taskId)) return;
            JsonElement date = oldDates.get(taskId);
            if (date == null) task.remove("CompletedDate");
            else task.add("CompletedDate", date);
        });
        JsonArray tasks = next.tasks;
        for (int i = tasks.size() - 1; i >= 0; --i) tasks.remove(i);
        tasks.addAll(board.tasks);
        next.colors.entrySet().clear();
        board.colors.entrySet().forEach(entry -> next.colors.add(entry.getKey(), entry.getValue()));
    }
}
