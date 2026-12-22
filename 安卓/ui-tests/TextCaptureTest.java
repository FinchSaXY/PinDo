package com.deskcard.mobile;

import android.app.Dialog;
import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Intent;
import android.net.Uri;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.view.inputmethod.EditorInfo;
import android.widget.EditText;
import android.widget.TextView;
import com.google.gson.JsonObject;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.lang.reflect.Field;
import java.nio.file.Files;
import java.util.function.BooleanSupplier;
import org.junit.Before;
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
@Config(sdk = {33,35}, manifest = Config.NONE, qualifiers = "w360dp-h740dp", shadows=StartupTest.AndroidRename.class)
@LooperMode(LooperMode.Mode.PAUSED)
public final class TextCaptureTest {
    static final String TEXT = "明天上午10点在行政楼301室召开工作例会";
    @Before public void reset() throws Exception {
        Field session = MainActivity.class.getDeclaredField("sharedSession");
        session.setAccessible(true);
        session.set(null,null);
    }

    static void waitFor(BooleanSupplier condition) throws InterruptedException {
        for (int i=0; i<200; ++i) {
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            if (condition.getAsBoolean()) return;
            Thread.sleep(20);
        }
        fail("timed out");
    }

    static View find(View root, String text) {
        if (text.equals(root.getContentDescription()) ||
                (!text.equals("名称") && root instanceof TextView && text.contentEquals(((TextView) root).getText()))) return root;
        if (root instanceof ViewGroup) {
            ViewGroup group=(ViewGroup) root;
            for(int i=0; i<group.getChildCount(); ++i) {
                View child=find(group.getChildAt(i),text);
                if(child!=null)return child;
            }
        }
        return null;
    }

    static View preview() throws InterruptedException {
        waitFor(() -> ShadowDialog.getLatestDialog()!=null && ShadowDialog.getLatestDialog().isShowing());
        return ShadowDialog.getLatestDialog().getWindow().getDecorView();
    }

    @Test public void invalidInput() {
        assertNull(TextCapture.read(new Intent(Intent.ACTION_VIEW).setType("text/plain").putExtra(Intent.EXTRA_TEXT,TEXT)));
        assertNull(TextCapture.read(new Intent(Intent.ACTION_SEND).setType("image/png").putExtra(Intent.EXTRA_TEXT,TEXT)));
        assertNull(TextCapture.read(new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,TEXT).putExtra(Intent.EXTRA_STREAM, Uri.parse("content://invalid/1"))));
        assertNull(TextCapture.read(new Intent(Intent.ACTION_PROCESS_TEXT).setType("text/plain").putExtra(Intent.EXTRA_PROCESS_TEXT,"a".repeat(4097))));
        assertNull(TextCapture.clip(ClipData.newRawUri("ref",Uri.parse("content://invalid/1"))));
        assertEquals(TEXT,TextCapture.clip(ClipData.newPlainText("msg",TEXT)));
        ClipData two = ClipData.newPlainText("msg",TEXT);
        two.addItem(new ClipData.Item("second"));
        assertNull(TextCapture.clip(two));
    }

    @Test public void alertTimeAndDeduplication() {
        TaskData board = TaskData.empty();
        JsonObject task=board.addTask(null,"工作例会","2029-05-08",0);
        NoticeDraft.apply(task,"2029-05-08","10:00","A201","",true,15);
        long at=java.time.LocalDateTime.parse("2029-05-08T09:45").atZone(java.time.ZoneId.systemDefault()).toInstant().toEpochMilli();
        ReminderReceiver.Plan before=new ReminderReceiver.Plan(board,java.util.Collections.emptyMap(),at-1);
        assertEquals(at,before.next);
        assertTrue(before.alerts.isEmpty());
        ReminderReceiver.Plan alert=new ReminderReceiver.Plan(board,before.seen,at);
        assertEquals(1,alert.alerts.size());
        assertTrue(new ReminderReceiver.Plan(board,alert.seen,at+900000L).alerts.isEmpty());
        board.setDone(task,true);
        assertTrue(new ReminderReceiver.Plan(board,java.util.Collections.emptyMap(),at).alerts.isEmpty());
    }

    @Test public void phoneReminderChoicesPersistOnlyWhenSaved() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            Shadows.shadowOf(app.getApplication()).grantPermissions(android.Manifest.permission.POST_NOTIFICATIONS);
            Shadows.shadowOf(app.getSystemService(android.app.NotificationManager.class)).setNotificationsEnabled(true);
            assertEquals(0,ReminderReceiver.levels(app));
            app.getSharedPreferences("phone_reminders",0).edit().putBoolean("phone_alerts",true).commit();
            assertEquals(ReminderReceiver.ALL,ReminderReceiver.levels(app));
            app.phoneReminders();
            View panel=preview();
            find(panel,"仅会议").performClick();
            find(panel,"保存").performClick();
            waitFor(() -> ReminderReceiver.levels(app)==ReminderReceiver.MEETINGS);
            app.phoneReminders();
            panel=preview();
            assertTrue(((android.widget.CheckBox)find(panel,"会议与活动")).isChecked());
            assertFalse(((android.widget.CheckBox)find(panel,"普通任务定时提醒")).isChecked());
            assertFalse(((android.widget.CheckBox)find(panel,"未完成超时提醒")).isChecked());
            find(panel,"全部关闭").performClick();
            find(panel,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertEquals(ReminderReceiver.MEETINGS,ReminderReceiver.levels(app));
            app.phoneReminders();
            panel=preview();
            find(panel,"全部开启").performClick();
            find(panel,"普通任务定时提醒").performClick();
            find(panel,"保存").performClick();
            waitFor(() -> ReminderReceiver.levels(app)==(ReminderReceiver.MEETINGS|ReminderReceiver.OVERDUE));
            app.phoneReminders();
            panel=preview();
            find(panel,"全部关闭").performClick();
            find(panel,"保存").performClick();
            waitFor(() -> !ReminderReceiver.enabled(app));
        }
    }

    @Test public void processTextAndPersist() throws Exception {
        Intent in = new Intent(Intent.ACTION_PROCESS_TEXT).setType("text/plain")
            .putExtra(Intent.EXTRA_PROCESS_TEXT,TEXT).putExtra(Intent.EXTRA_PROCESS_TEXT_READONLY,false);
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class,in)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            File data = new File(app.getFilesDir(),"task-data.zip");
            TaskData existing = TaskData.empty();
            existing.addTask(null,"保留旧任务",null,0);
            try (FileOutputStream out=new FileOutputStream(data)){existing.writeStored(out,null);}
            byte[] before=Files.readAllBytes(data.toPath());
            activity.setup();
            View sheet=preview();
            assertArrayEquals(before, Files.readAllBytes(data.toPath()));
            assertArrayEquals(before, Files.readAllBytes(new File(app.getFilesDir(),"before-0.5.0.zip").toPath()));
            assertEquals(TEXT, ((EditText)find(sheet,"消息原文")).getText().toString());
            assertEquals("10:00",((EditText)find(sheet,"时刻")).getText().toString());
            assertEquals("工作例会", ((EditText)find(sheet,"名称")).getText().toString());
            assertEquals("行政楼301室",((EditText)find(sheet,"地点")).getText().toString());
            assertNotNull(find(sheet,"进行中"));
            assertNotNull(find(sheet,"提前 15 分钟"));
            View submit=find(sheet,"添加");
            submit.performClick();
            submit.performClick();
            waitFor(app::isFinishing);
            assertEquals(Activity.RESULT_CANCELED,Shadows.shadowOf(app).getResultCode());
            assertNull(Shadows.shadowOf(app).getResultIntent());
            try(FileInputStream input=new FileInputStream(data)) {
                TaskData after=TaskData.readStored(input).data;
                assertEquals(2, after.tasks.size());
                JsonObject fresh=after.tasks.get(0).getAsJsonObject();
                assertEquals(TEXT, fresh.get("SourceText").getAsString());
                assertEquals("行政楼301室", fresh.get("Location").getAsString());
                assertEquals(1, fresh.get("State").getAsInt());
                assertEquals(15, fresh.get("ReminderLeadMinutes").getAsInt());
                assertTrue(fresh.get("ReminderEnabled").getAsBoolean());
                assertEquals(existing.tasks.get(0),after.tasks.get(1));
                assertTrue(NoticeDraft.duplicate(after,TEXT));
            }
        }
    }

    @Test public void shareAndCancel() throws Exception {
        Intent in = new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,TEXT);
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class,in)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            View sheet=preview();
            assertEquals(TEXT, ((EditText)find(sheet,"消息原文")).getText().toString());
            find(sheet,"取消").performClick();
            waitFor(app::isFinishing);
            assertFalse(new File(app.getFilesDir(),"task-data.zip").exists());
        }
    }

    @Test public void pasteEntireAnnouncement() throws Exception {
        String sentence="现定于明天13:00开展我校教师发展培训。";
        String source="关于举办教师发展培训的通知\n各位老师：\n根据工作安排，"+sentence
                +"\n一、日程\n12:45前签到\n13:00培训正式开始\n15:00结束\n二、地点安排\n大学生活动中心101厅\n三、其他\n有特殊情况不能参加的老师请提前请假。";
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            app.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("msg",source));
            find(app.getWindow().getDecorView(),"粘贴/快速添加").performClick();
            View sheet=preview();
            assertEquals("教师发展培训", ((EditText)find(sheet,"名称")).getText().toString());
            assertEquals("13:00",((EditText)find(sheet,"时刻")).getText().toString());
            assertEquals("大学生活动中心101厅",((EditText)find(sheet,"地点")).getText().toString());
            assertNotNull(find(sheet,"提前 15 分钟"));
            assertNotNull(find(sheet,"识别依据"));
            assertEquals(source,((EditText)find(sheet,"消息原文")).getText().toString());
            assertFalse(new File(app.getFilesDir(),"task-data.zip").exists());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
        }
    }

    @Test public void pasteUnheadedScheduleAndSaveOnce() throws Exception {
        String name = "2026年网络安全专题培训“数据保护与实践”";
        String location = "东校区图书馆北楼2层报告厅";
        String source = "信息中心各位同事：根据学院年度计划，现定于2026年12月23日（周三）13:00开展我校"
                + name.replace("专题","专\n题") + "。届时将邀请行业专家作专题辅导。"
                + "一、时间安排1.12:45前，各组完成签到、入场2.13:00培训正式开始，主持人开场3.15:00左右，课程结束"
                + "二、地点安排" + location + "三、学习纪律 请假人员不参加，请于12月22日16:00前向主管请假。"
                + "四、材料要求 结束后两天内完成线上测验。" + "请按要求完成练习。".repeat(320);
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            app.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("msg",source));
            find(app.getWindow().getDecorView(),"粘贴/快速添加").performClick();
            View sheet=preview();
            assertEquals(name, ((EditText)find(sheet,"名称")).getText().toString());
            assertEquals("13:00",((EditText)find(sheet,"时刻")).getText().toString());
            assertEquals(location,((EditText)find(sheet,"地点")).getText().toString());
            assertEquals(source,((EditText)find(sheet,"消息原文")).getText().toString());
            assertNotNull(find(sheet,"提前 15 分钟"));
            File store = new File(app.getFilesDir(),"task-data.zip");
            assertFalse(store.exists());
            find(sheet,"添加").performClick();
            waitFor(() -> app.available() && store.isFile());
            try (FileInputStream input=new FileInputStream(store)) {
                TaskData after=TaskData.readStored(input).data;
                assertEquals(1, after.tasks.size());
                JsonObject actual=after.tasks.get(0).getAsJsonObject();
                assertEquals(source,actual.get("SourceText").getAsString());
                assertEquals(name,actual.get("Title").getAsString());
                assertEquals(location,actual.get("Location").getAsString());
                assertEquals("2026-12-23",TaskData.dueDate(actual));
                assertEquals("13:00",actual.get("DueTime").getAsString());
                assertEquals(15,NoticeDraft.lead(actual));
                assertTrue(NoticeDraft.enabled(actual));
                assertEquals(1,actual.get("State").getAsInt());
            }
        }
    }

    @Test public void pasteOnlyOnRequest() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            app.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("msg",TEXT));
            View paste=find(app.getWindow().getDecorView(),"粘贴/快速添加");
            assertFalse(new File(app.getFilesDir(),"task-data.zip").exists());
            paste.performClick();
            View sheet=preview();
            assertEquals(TEXT, ((EditText)find(sheet,"消息原文")).getText().toString());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertFalse(app.isFinishing());
        }
    }

    @Test @Config(qualifiers="w320dp-h620dp")
    public void unusableClipboardOpensBlankFocusedInputAndCancelDoesNotWrite() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            ClipboardManager clipboard=app.getSystemService(ClipboardManager.class);
            View button=find(app.getWindow().getDecorView(),"粘贴/快速添加");
            for (ClipData clip : new ClipData[]{
                    null, ClipData.newRawUri("image",Uri.parse("content://example/image")),
                    ClipData.newPlainText("spaces","  \n "),
                    ClipData.newPlainText("code","123456"),
                    ClipData.newPlainText("no title","你好，谢谢！"),
                    ClipData.newPlainText("link","https://example.org/notes"),
                    ClipData.newPlainText("time","明晚6点提醒我"),
                    ClipData.newPlainText("too long","a".repeat(4097)),
                    // NFKC expands each ligature, exceeding the parser's normalized length limit.
                    ClipData.newPlainText("parse failure","ﬃ".repeat(1500))}) {
                if (clip == null) clipboard.clearPrimaryClip(); else clipboard.setPrimaryClip(clip);
                button.performClick();
                View sheet=preview();
                EditText input=(EditText)find(sheet,"快速添加任务");
                assertNotNull(input);
                assertTrue(input.hasFocus());
                assertEquals("",input.getText().toString());
                input.setText("取消这次输入");
                find(sheet,"取消").performClick();
                Shadows.shadowOf(Looper.getMainLooper()).idle();
                assertFalse(new File(app.getFilesDir(),"task-data.zip").exists());
            }
        }
    }

    @Test public void pasteShowsSuggestionAndRespectsManualCorrection() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            ClipboardManager clipboard=app.getSystemService(ClipboardManager.class);
            View paste=find(app.getWindow().getDecorView(),"粘贴/快速添加");
            clipboard.setPrimaryClip(ClipData.newPlainText("msg","记得带东西"));
            paste.performClick();
            View sheet=preview();
            assertNotNull(find(sheet,"分类（默认分类）"));
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            clipboard.setPrimaryClip(ClipData.newPlainText("msg","今晚6点提醒我带麦片"));
            paste.performClick();
            sheet=preview();
            assertEquals("带麦片", ((EditText)find(sheet,"名称")).getText().toString());
            assertEquals("18:00", ((EditText)find(sheet,"时刻")).getText().toString());
            assertTrue(find(sheet,"个人").isSelected());
            assertNotNull(find(sheet,"分类（模型建议）"));
            find(sheet,"科研").performClick();
            assertNotNull(find(sheet,"分类（手动选择）"));
            find(sheet,"添加").performClick();
            File store=new File(app.getFilesDir(),"task-data.zip");
            waitFor(() -> app.available() && store.isFile());
            try(FileInputStream input=new FileInputStream(store)) {
                TaskData data=TaskData.readStored(input).data;
                assertEquals(1,data.tasks.size());
                assertEquals("research",data.categoryId(data.tasks.get(0).getAsJsonObject()));
                assertTrue(data.tasks.get(0).getAsJsonObject().get("CategoryFeedback").getAsLong()>0);
            }
            clipboard.setPrimaryClip(ClipData.newPlainText("msg","明早9点提醒我带麦片"));
            paste.performClick();
            sheet=preview();
            assertTrue(find(sheet,"科研").isSelected());
            assertNotNull(find(sheet,"分类（个性化建议）"));
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
        }
    }

    private static String breakfastHistory(MainActivity app) throws Exception {
        TaskData data=TaskData.empty();
        Profiles profiles=new Profiles(data);
        String breakfast=profiles.addCategory("早餐","#FAEADB").id;
        JsonObject previous=data.addTask(null,"带麦片",null,0);
        profiles.setCategory(previous,breakfast);
        previous.addProperty("CategoryFeedback",System.currentTimeMillis());
        try (FileOutputStream out=new FileOutputStream(new File(app.getFilesDir(),"task-data.zip"))) {
            data.writeStored(out,null);
        }
        return breakfast;
    }

    @Test public void coldShareUsesStoredCustomCategoryBeforeShowingPreview() throws Exception {
        Intent in = new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,"明晚6点带麦片");
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class,in)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            breakfastHistory(app);
            activity.setup();
            View sheet=preview();
            assertTrue(find(sheet,"早餐").isSelected());
            assertNotNull(find(sheet,"分类（个性化建议）"));
            find(sheet,"取消").performClick();
            waitFor(app::isFinishing);
        }
    }

    @Test public void droppedAndTypedTextUseStoredCustomCategoryWithoutTrainingOnSuggestion() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            String breakfast=breakfastHistory(app);
            activity.setup();
            waitFor(app::available);
            assertTrue(app.receiveText("明晚6点带麦片"));
            View sheet=preview();
            assertTrue(find(sheet,"早餐").isSelected());
            assertNotNull(find(sheet,"分类（个性化建议）"));
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            app.quickTask();
            View entry=preview();
            Dialog prompt=ShadowDialog.getLatestDialog();
            ((EditText)find(entry,"快速添加任务")).setText("明天上午8点带麦片");
            find(entry,"添加").performClick();
            waitFor(() -> !prompt.isShowing() && app.available());
            try(FileInputStream input=app.openFileInput("task-data.zip")) {
                TaskData data=TaskData.readStored(input).data;
                assertEquals(2,data.tasks.size());
                JsonObject fresh=data.tasks.get(0).getAsJsonObject();
                assertEquals(breakfast,data.categoryId(fresh));
                assertEquals(-1L,fresh.get("CategoryFeedback").getAsLong());
            }
        }
    }

    @Test public void typedReminderSavesOnceFromKeyboardAndRejectsDuplicates() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            app.getSystemService(ClipboardManager.class).clearPrimaryClip();
            View button=find(app.getWindow().getDecorView(),"粘贴/快速添加");
            File store=new File(app.getFilesDir(),"task-data.zip");
            String text="明晚6点提醒我带麦片";
            button.performClick();
            View sheet=preview();
            Dialog prompt=ShadowDialog.getLatestDialog();
            EditText input=(EditText)find(sheet,"快速添加任务");
            View add=find(sheet,"添加");
            for (String invalid : new String[]{"  ","明晚6点","明天6点带麦片","明天上午9点或下午3点带麦片"}) {
                input.setText(invalid);
                input.setError(null);
                add.performClick();
                waitFor(() -> input.getError()!=null && add.isEnabled());
                assertTrue(prompt.isShowing());
                assertFalse(store.exists());
            }
            input.setText(text);
            input.onEditorAction(EditorInfo.IME_ACTION_DONE);
            add.performClick();
            waitFor(() -> !prompt.isShowing() && app.available() && store.isFile());
            try (FileInputStream stream=new FileInputStream(store)) {
                TaskData saved=TaskData.readStored(stream).data;
                assertEquals(1,saved.tasks.size());
                JsonObject item=saved.tasks.get(0).getAsJsonObject();
                assertEquals("带麦片",NoticeDraft.text(item,"Title"));
                assertEquals(text,NoticeDraft.text(item,"SourceText"));
                assertEquals(java.time.LocalDate.now().plusDays(1).toString(),TaskData.dueDate(item));
                assertEquals("18:00",NoticeDraft.text(item,"DueTime"));
                assertTrue(NoticeDraft.enabled(item));
                assertEquals("personal",saved.categoryId(item));
                assertEquals(-1L,item.get("CategoryFeedback").getAsLong());
            }
            byte[] savedBytes=Files.readAllBytes(store.toPath());
            button.performClick();
            View duplicate=preview();
            EditText again=(EditText)find(duplicate,"快速添加任务");
            again.setText(text);
            find(duplicate,"添加").performClick();
            waitFor(() -> again.getError()!=null);
            assertTrue(again.getError().toString().contains("相同"));
            find(duplicate,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertArrayEquals(savedBytes,Files.readAllBytes(store.toPath()));
        }
    }

    @Test public void ordinaryNewCardInPinnedGroupOnlyTrainsAfterExplicitSelection() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            View root=app.getWindow().getDecorView();
            find(root,"科研").performLongClick();
            waitFor(() -> app.available() && find(root,"科研 •") != null);
            for (boolean explicit : new boolean[]{false,true}) {
                if (explicit) find(root,"科研 •").performClick();
                find(root,"添加任务").performClick();
                View editor=preview();
                assertTrue(find(editor,"科研").isSelected());
                ((EditText)find(editor,"名称")).setText(explicit ? "手动选中" : "固定后默认选中");
                find(editor,"添加").performClick();
                waitFor(app::available);
                try(FileInputStream input=app.openFileInput("task-data.zip")) {
                    TaskData data=TaskData.readStored(input).data;
                    JsonObject item=data.tasks.get(0).getAsJsonObject();
                    assertEquals("research",data.categoryId(item));
                    long mark=item.get("CategoryFeedback").getAsLong();
                    if (explicit) assertTrue(mark>0); else assertEquals(-1L,mark);
                }
            }
        }
    }

    @Test public void selectedCategoryWinsForPasteAndTypedUntimedTask() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            View root=app.getWindow().getDecorView();
            find(root,"科研").performClick();
            app.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("msg","买牛奶"));
            View button=find(root,"粘贴/快速添加");
            button.performClick();
            View sheet=preview();
            assertEquals("买牛奶",((EditText)find(sheet,"名称")).getText().toString());
            assertTrue(find(sheet,"科研").isSelected());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            File store=new File(app.getFilesDir(),"task-data.zip");
            assertFalse(store.exists());
            assertTrue(button.performLongClick());
            View entry=preview();
            Dialog prompt=ShadowDialog.getLatestDialog();
            EditText input=(EditText)find(entry,"快速添加任务");
            assertEquals("",input.getText().toString());
            input.setText("带麦片");
            View add=find(entry,"添加");
            add.performClick();
            add.performClick();
            waitFor(() -> !prompt.isShowing() && app.available() && store.isFile());
            try (FileInputStream stream=new FileInputStream(store)) {
                TaskData saved=TaskData.readStored(stream).data;
                assertEquals(1,saved.tasks.size());
                JsonObject item=saved.tasks.get(0).getAsJsonObject();
                assertEquals("带麦片",NoticeDraft.text(item,"Title"));
                assertNull(TaskData.dueDate(item));
                assertFalse(NoticeDraft.enabled(item));
                assertEquals("research",saved.categoryId(item));
                assertTrue(item.get("CategoryFeedback").getAsLong()>0);
            }
        }
    }

    static android.view.DragEvent drag(int action, ClipData data) {
        android.view.DragEvent event = org.robolectric.shadow.api.Shadow.newInstanceOf(android.view.DragEvent.class);
        org.robolectric.util.ReflectionHelpers.setField(event, "mAction",action);
        org.robolectric.util.ReflectionHelpers.setField(event, "mClipDescription",data.getDescription());
        org.robolectric.util.ReflectionHelpers.setField(event, "mClipData",data);
        return event;
    }

    @Test public void htmlLabelRequiresInlineSafeText() {
        String[] type = {"text/html"};
        ClipData rich = new ClipData("rich",type,new ClipData.Item(TEXT,"<p>do not read markup</p>"));
        assertTrue(TextCapture.accepts(rich.getDescription()));
        assertEquals(TEXT,TextCapture.clip(rich));
        assertEquals(TEXT,TextCapture.clip(new ClipData("text",new String[]{"TEXT/PLAIN; charset=UTF-8"},
                new ClipData.Item(TEXT))));
        assertNull(TextCapture.clip(new ClipData("rich",type,new ClipData.Item(TEXT,null,null,
                Uri.parse("content://invalid/1")))));
        assertNull(TextCapture.clip(new ClipData("rich",type,new ClipData.Item(TEXT,null,new Intent(),null))));
        assertNull(TextCapture.clip(new ClipData("rich",type,new ClipData.Item(" ","<p>not plain</p>"))));
        assertNull(TextCapture.clip(new ClipData("rich",type,new ClipData.Item("x".repeat(4097)))));
        assertNull(TextCapture.clip(new ClipData("rich",new String[]{"text/uri-list"},new ClipData.Item(TEXT))));
        assertNull(TextCapture.read(new Intent(Intent.ACTION_SEND).setType("text/html").putExtra(Intent.EXTRA_TEXT,TEXT)));
    }

    @Test @Config(qualifiers = "w320dp-h270dp")
    public void dropAfterBoardFinishesLoading() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            TaskBoard board=org.robolectric.util.ReflectionHelpers.getField(app,"board");
            ClipData text=ClipData.newPlainText("msg",TEXT);
            board.update(null,false,false,"",false,"正在读取本机任务…",false);
            assertTrue("accept drag metadata before loading finishes",
                board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_STARTED,text)));
            board.update(TaskData.empty(),true,false,"",false,null,false);
            assertTrue(board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DROP,text)));
            board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_ENDED,text));
            View sheet=preview();
            assertEquals(TEXT,((EditText)find(sheet,"消息原文")).getText().toString());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertFalse(app.isFinishing());
        }
    }

    @Test @Config(qualifiers = "w320dp-h270dp")
    public void dropRichTextOnCompactBoard() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            TaskBoard board=org.robolectric.util.ReflectionHelpers.getField(app,"board");
            ClipData text=new ClipData("rich",new String[]{"text/html"},new ClipData.Item(TEXT,"<p>ignored</p>"));
            assertTrue(board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_STARTED,text)));
            board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_ENTERED,text));
            board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_LOCATION,text));
            assertNotNull(find(board,"松开识别"));
            assertTrue(board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DROP,text)));
            board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_ENDED,text));
            assertNotNull(find(board,"粘贴/快速添加"));
            View sheet=preview();
            assertEquals(TEXT, ((EditText)find(sheet,"消息原文")).getText().toString());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertFalse(app.isFinishing());
        }
    }

    @Test public void receiveDrop() throws Exception {
        try(ActivityController<MainActivity> activity=Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app=activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            waitFor(app::available);
            TaskBoard board=org.robolectric.util.ReflectionHelpers.getField(app,"board");
            ClipData text=ClipData.newPlainText("msg",TEXT);
            assertTrue(board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_STARTED,text)));
            assertTrue(board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DROP,text)));
            board.dispatchDragEvent(drag(android.view.DragEvent.ACTION_DRAG_ENDED,text));
            View sheet=preview();
            assertEquals(TEXT, ((EditText)find(sheet,"消息原文")).getText().toString());
            find(sheet,"取消").performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertFalse(app.isFinishing());
        }
    }
}
