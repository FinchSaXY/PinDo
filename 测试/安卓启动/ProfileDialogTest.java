package com.deskcard.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;
import android.widget.Spinner;
import android.widget.TextView;

import com.google.gson.JsonObject;

import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.Shadows;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.shadows.ShadowAlertDialog;

import java.util.function.Predicate;

import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = {33, 35}, manifest = Config.NONE)
@LooperMode(LooperMode.Mode.PAUSED)
public final class ProfileDialogTest {
    private static void idle() { Shadows.shadowOf(Looper.getMainLooper()).idle(); }

    private static View find(View root, Predicate<View> check) {
        if (check.test(root)) return root;
        if (root instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) root;
            for (int i = 0; i < group.getChildCount(); i++) {
                View match = find(group.getChildAt(i), check);
                if (match != null) return match;
            }
        }
        return null;
    }

    private static View view(AlertDialog dialog, String key, Class<? extends View> type) {
        idle();
        View result = find(dialog.getWindow().getDecorView(), value -> type.isInstance(value)
                && (key.equals(value.getContentDescription())
                || (value instanceof TextView && key.equals(((TextView) value).getText().toString()))));
        assertNotNull(key, result);
        return result;
    }

    private static void click(AlertDialog dialog, String label) {
        View action = view(dialog, label, View.class);
        assertTrue(label + " disabled", action.isEnabled());
        assertTrue(label, action.performClick());
        idle();
    }

    @Test public void categoryOrderColorsAndDeleteConfirmation() {
        try (ActivityController<Activity> host = Robolectric.buildActivity(Activity.class).setup()) {
            TaskData source = TaskData.empty();
            source.addTask(null, "样例", null, 1);
            source.colors.addProperty("BoardTitle", "项目进度");
            TaskData next = source.copy();
            AlertDialog manager = ProfileDialog.show(host.get(), source, true, change -> change.accept(next));
            click(manager, "上移工作");
            click(manager, "＋ 新增分类");
            AlertDialog editor = ShadowAlertDialog.getLatestAlertDialog();
            EditText name = (EditText) view(editor, "分类名称", EditText.class);
            name.setText("工作");
            click(editor, "确定");
            assertTrue("Duplicate should stay editable", editor.isShowing());
            name.setText("课程");
            click(editor, "选择颜色 #CDE9D9");
            click(editor, "确定");
            assertFalse(editor.isShowing());
            assertFalse(source.colors.has("Categories"));
            click(manager, "保存");
            assertFalse(manager.isShowing());
            Profiles p = new Profiles(next);
            assertEquals("work", p.categories().get(0).id);
            assertEquals("课程", p.categories().get(3).name);
            assertEquals("#CDE9D9", p.categories().get(3).hex);
            assertEquals("项目进度", next.colors.get("BoardTitle").getAsString());

            TaskData after = next.copy();
            manager = ProfileDialog.show(host.get(), next, true, change -> change.accept(after));
            click(manager, "编辑分类 工作");
            editor = ShadowAlertDialog.getLatestAlertDialog();
            click(editor, "删除分类");
            AlertDialog ask = ShadowAlertDialog.getLatestAlertDialog();
            ask.getButton(AlertDialog.BUTTON_NEGATIVE).performClick();
            idle();
            assertTrue(editor.isShowing());
            click(editor, "删除分类");
            ask = ShadowAlertDialog.getLatestAlertDialog();
            ask.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            idle();
            assertEquals(1, after.tasks.size());
            click(manager, "保存");
            assertEquals(0, after.tasks.size());
            assertEquals(1, next.tasks.size());

            manager = ProfileDialog.show(host.get(), next, true, change -> fail("Unexpected save during teardown"));
            click(manager, "编辑分类 工作");
            editor = ShadowAlertDialog.getLatestAlertDialog();
            click(editor, "删除分类");
            ask = ShadowAlertDialog.getLatestAlertDialog();
            manager.dismiss();
            idle();
            assertFalse("Editor should close with owner", editor.isShowing());
            assertFalse("Delete confirmation should close with editor", ask.isShowing());
        }
    }

    @Test public void customStatusGroupAndDialogCancel() {
        try (ActivityController<Activity> host = Robolectric.buildActivity(Activity.class).setup()) {
            TaskData source = TaskData.empty();
            TaskData next = source.copy();
            AlertDialog manager = ProfileDialog.show(host.get(), source, false, change -> change.accept(next));
            click(manager, "编辑状态 待开始");
            AlertDialog editor = ShadowAlertDialog.getLatestAlertDialog();
            assertFalse(view(editor, "基础进度", Spinner.class).isEnabled());
            ((EditText) view(editor, "状态名称", EditText.class)).setText("准备中");
            click(editor, "确定");
            click(manager, "取消");
            assertEquals("待开始", new Profiles(next).statuses().get(0).name);

            manager = ProfileDialog.show(host.get(), source, false, change -> change.accept(next));
            click(manager, "＋ 新增状态");
            editor = ShadowAlertDialog.getLatestAlertDialog();
            ((EditText) view(editor, "状态名称", EditText.class)).setText("已归档");
            ((Spinner) view(editor, "基础进度", Spinner.class)).setSelection(2);
            ((EditText) view(editor, "名称文字底色", EditText.class)).setText("#AFE8F1");
            click(editor, "确定");
            click(manager, "保存");
            Profiles p = new Profiles(next);
            Profiles.Option added = p.statuses().get(4);
            assertEquals("#AFE8F1", added.hex);
            assertEquals("已归档", added.name);
            JsonObject task = next.addTask(null, "测试", null, 1);
            p.setStatus(task, added.id);
            assertTrue(next.isDone(task));
        }
    }
}
