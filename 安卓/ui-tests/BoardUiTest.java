package com.deskcard.mobile;

import android.app.AlertDialog;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;
import android.widget.SeekBar;
import android.widget.TextView;
import java.io.InputStream;
import java.time.LocalDate;
import java.util.Collections;
import java.util.function.Predicate;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.Shadows;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.shadows.ShadowAlertDialog;

import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = {33,35}, manifest = Config.NONE, qualifiers = "w320dp-h620dp",
        shadows = StartupTest.AndroidRename.class)
@LooperMode(LooperMode.Mode.PAUSED)
public class BoardUiTest {
    private static View find(View root, Predicate<View> match) {
        if (root.getVisibility() != View.VISIBLE) return null;
        if (match.test(root)) return root;
        if (root instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) root;
            for (int i = 0; i < group.getChildCount(); i++) {
                View hit = find(group.getChildAt(i), match);
                if (hit != null) return hit;
            }
        }
        return null;
    }

    private static View text(View root, String name) {
        return find(root, v -> v instanceof TextView && name.contentEquals(((TextView) v).getText()));
    }

    private static View require(View root, String label) {
        View result = text(root, label);
        assertNotNull(label, result);
        return result;
    }

    private static void tap(View root, String label) {
        View target = require(root,label);
        while (!target.isClickable() && target.getParent() instanceof View) target = (View) target.getParent();
        assertTrue(label, target.isEnabled() && target.performClick());
        idle();
    }

    private static void idle() {
        Shadows.shadowOf(Looper.getMainLooper()).idle();
    }

    private static void ready(View root) throws Exception {
        for (int i=0; i<250; i++) {
            idle();
            View add = text(root,"添加任务");
            if (add != null && add.isEnabled()) return;
            Thread.sleep(20);
        }
        fail("看板未完成加载或保存");
    }

    private static TaskData stored(MainActivity owner) throws Exception {
        ready(owner.getWindow().getDecorView());
        try (InputStream stream = owner.openFileInput("task-data.zip")) {
            return TaskData.readStored(stream).data;
        }
    }

    private static View dialog() {
        AlertDialog d = ShadowAlertDialog.getLatestAlertDialog();
        assertTrue(d.isShowing());
        return d.getWindow().getDecorView();
    }

    private static void checkWidth(View root, String... labels) {
        int[] point = new int[2];
        for (String label : labels) {
            View view = require(root,label);
            view.getLocationInWindow(point);
            assertTrue(label + " width=" + view.getWidth(), view.getWidth() > 0);
            assertTrue(label + " x=" + point[0], point[0] >= 0 && point[0]+view.getWidth() <= root.getWidth());
        }
    }

    @Test public void narrowBoardPersistsAppearanceAndPinsAndFiltersRows() throws Exception {
        // A previous Robolectric fixture can leave a session pointing to its deleted files directory.
        org.robolectric.util.ReflectionHelpers.setStaticField(MainActivity.class, "sharedSession", null);
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            View root = app.getWindow().getDecorView();
            ready(root);
            assertNotNull(find(root, v -> "PinDo".contentEquals(String.valueOf(v.getContentDescription()))));
            app.mutate(next -> {
                Profiles profiles = new Profiles(next);
                profiles.setCategory(next.addTask(null,"工作任务",LocalDate.now().toString(),2), "work");
                profiles.setCategory(next.addTask(null,"个人任务",null,0), "personal");
            });
            ready(root);
            tap(root,"桌面任务");
            String title = "窄屏上的超长看板名称";
            ((EditText) find(dialog(), v -> v instanceof EditText)).setText(title);
            tap(dialog(),"保存");
            assertEquals(title, TaskData.string(stored(app).colors,"BoardTitle"));

            tap(root,"Pin");
            View swatch = find(dialog(), v -> "淡藤紫".equals(v.getContentDescription()));
            assertNotNull(swatch);
            assertTrue(swatch.performClick());
            assertTrue(swatch.isSelected());
            ((SeekBar) find(dialog(),v -> v instanceof SeekBar)).setProgress(45);
            tap(dialog(),"保存");
            TaskData saved = stored(app);
            assertEquals("#EBDFF6",TaskData.string(saved.colors,"BoardColor"));
            assertEquals(65,saved.colors.get("BackgroundTransparency").getAsInt());

            assertEquals(320, Math.round(root.getWidth()/app.getResources().getDisplayMetrics().density));
            checkWidth(root,title,"Pin","设置","同步","添加任务","粘贴/快速添加","工作","个人","今天 1","紧急 1","工作任务","个人任务");
            // Both single-line cards must fit above the footer, including the one without a due date.
            int[] work = new int[2], personal = new int[2];
            require(root,"工作任务").getLocationInWindow(work);
            require(root,"个人任务").getLocationInWindow(personal);
            float gap = Math.abs(work[1]-personal[1]) / app.getResources().getDisplayMetrics().density;
            assertTrue("两张卡片间距 " + gap + "dp", gap > 0 && gap < 150);
            tap(root,"今天 1");
            require(root,"工作任务");
            assertNull(text(root,"个人任务"));
            tap(root,"紧急 1");
            assertTrue(require(root,"紧急 1").isSelected());
            assertNull(text(root,"个人任务"));
            tap(root,"全部 2");
            tap(root,"个人");
            require(root,"个人任务");
            assertNull(text(root,"工作任务"));
            tap(root,"全部");
            assertTrue(require(root,"工作").performLongClick());
            assertEquals(Collections.singletonList("work"),BoardModel.pinned(stored(app)));
            require(root,"工作任务");
            assertNull(text(root,"个人任务"));
            tap(root,"个人");
            require(root,"工作任务");
            require(root,"个人任务");
            assertTrue(require(root,"工作 •").performLongClick());
            assertTrue(BoardModel.pinned(stored(app)).isEmpty());
            assertNull(text(root,"工作任务"));
            require(root,"个人任务");
        }
    }
}
