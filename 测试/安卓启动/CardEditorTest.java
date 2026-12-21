package com.deskcard.mobile;

import android.app.AlertDialog;
import android.app.Dialog;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;
import android.widget.TextView;

import com.google.gson.JsonObject;

import java.time.LocalDate;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;

import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.Shadows;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.shadows.ShadowDialog;

import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = {33, 35}, manifest = Config.NONE, qualifiers = "w360dp-h740dp")
@LooperMode(LooperMode.Mode.PAUSED)
public final class CardEditorTest {
    private static void settle() {
        Shadows.shadowOf(Looper.getMainLooper()).idle();
    }

    private static View match(View view, String label) {
        if (label.equals(view.getContentDescription())
                || (view instanceof TextView && label.equals(((TextView) view).getText().toString()))) return view;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); ++i) {
                View candidate = match(group.getChildAt(i), label);
                if (candidate != null) return candidate;
            }
        }
        return null;
    }

    private static View control(Dialog dialog, String label) {
        View hit = match(dialog.getWindow().getDecorView(), label);
        assertNotNull("Missing editor control " + label, hit);
        return hit;
    }

    private static void tap(Dialog dialog, String label) {
        View selected = control(dialog, label);
        while (!selected.isClickable() && selected.getParent() instanceof View) {
            selected = (View) selected.getParent();
        }
        assertTrue("Click failed " + label, selected.performClick());
        settle();
    }

    private static void set(Dialog dialog, String name, String value) {
        EditText view = findInput(dialog.getWindow().getDecorView(), name);
        assertNotNull("Missing text box " + name, view);
        view.setText(value);
        settle();
    }

    private static EditText findInput(View view, String name) {
        if (view instanceof EditText && name.equals(view.getContentDescription())) return (EditText) view;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); ++i) {
                EditText found = findInput(group.getChildAt(i), name);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static Dialog current() {
        settle();
        Dialog dialog = ShadowDialog.getLatestDialog();
        assertNotNull("Expected a visible dialog", dialog);
        assertTrue(dialog.isShowing());
        return dialog;
    }

    @Test public void editorCreatesNestedTasksAndKeepsChangesIsolatedUntilSave() throws Exception {
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            TaskData data = TaskData.empty();
            AtomicReference<TaskData> saved = new AtomicReference<>();
            AtomicBoolean closed = new AtomicBoolean();
            CardEditor editor = new CardEditor(app, data, null, null, "work", "all", mutation -> {
                TaskData copy = data.copy();
                mutation.accept(copy);
                saved.set(copy);
            }, () -> closed.set(true));
            editor.show();
            Dialog parent = current();
            control(parent, "添加任务");
            set(parent, "名称", "新项目");
            set(parent, "完成备注", "保留这段说明");
            tap(parent, "＋ 新分类");
            Dialog category = current();
            set(category, "分类名称", "会议");
            tap(category, "浅黄");
            tap(category, "添加");
            assertTrue(control(parent, "会议").isSelected());
            tap(parent, "紧急");
            tap(parent, "明天");
            tap(parent, "＋ 添加子任务");
            Dialog child = current();
            control(child, "添加子任务");
            set(child, "名称", "核对名单");
            tap(child, "已完成");
            tap(child, "添加");
            assertFalse(child.isShowing());
            assertTrue(parent.isShowing());
            control(parent, "已完成  ·  1/1 个子任务完成");
            control(parent, "核对名单");
            assertFalse(closed.get());
            assertNull(saved.get());
            assertEquals(0, data.tasks.size());
            tap(parent, "添加");
            assertTrue(closed.get());
            TaskData result = saved.get();
            assertNotNull(result);
            assertEquals(1, result.tasks.size());
            JsonObject task = result.tasks.get(0).getAsJsonObject();
            assertEquals("会议", result.categoryName(task));
            assertEquals("新项目", task.get("Title").getAsString());
            assertEquals("保留这段说明", task.get("CompletionNote").getAsString());
            assertEquals(2, task.get("Priority").getAsInt());
            assertEquals(LocalDate.now().plusDays(1).toString(), TaskData.dueDate(task));
            assertTrue(result.isDone(task));
            assertTrue(task.has("CompletedDate"));
            JsonObject step = TaskData.children(task).get(0).getAsJsonObject();
            assertEquals("会议", result.categoryName(step));
            assertTrue(result.isDone(step));
            assertEquals(0, data.tasks.size());
        }
    }

    @Test public void nestedDeletionCanBeCancelledAndRootDeletionRequiresConfirmation() throws Exception {
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            TaskData data = TaskData.empty();
            JsonObject task = data.addTask(null, "主任务", null, 0);
            data.addTask(task, "子项甲", null, 1);
            String id = task.get("Id").getAsString();
            CardEditor editor = new CardEditor(app, data, id, null, null, "all",
                mutation -> fail("Cancelled parent must not save"), () -> {});
            editor.show();
            Dialog parent = current();
            tap(parent, "子项甲");
            Dialog child = current();
            tap(child, "删除");
            Dialog confirmation = current();
            assertTrue(confirmation instanceof AlertDialog);
            tap(confirmation, "确认删除");
            assertFalse(child.isShowing());
            assertNull(match(parent.getWindow().getDecorView(), "子项甲"));
            tap(parent, "取消");
            assertEquals(1, TaskData.children(task).size());
            TaskData result = data.copy();
            editor = new CardEditor(app, data, id, null, null, "all",
                mutation -> mutation.accept(result), () -> {});
            editor.show();
            parent = current();
            tap(parent, "删除");
            tap(current(), "取消");
            assertEquals(1, result.tasks.size());
            tap(parent, "删除");
            tap(current(), "确认删除");
            assertEquals(0, result.tasks.size());
            assertEquals(1, data.tasks.size());
        }
    }
}
