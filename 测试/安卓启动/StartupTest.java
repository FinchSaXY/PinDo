package com.deskcard.mobile;

import android.app.AlertDialog;
import android.app.job.JobInfo;
import android.app.job.JobScheduler;
import com.sun.net.httpserver.HttpServer;
import java.net.InetSocketAddress;
import java.io.File;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import android.util.AtomicFile;
import org.robolectric.annotation.Implements;
import org.robolectric.annotation.Implementation;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicReference;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.function.BooleanSupplier;
import java.util.function.Consumer;
import android.os.Build;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.widget.TextView;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.Shadows;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.shadows.ShadowAlertDialog;

import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = {33,35}, manifest = Config.NONE)
@LooperMode(LooperMode.Mode.PAUSED)
public final class StartupTest {
    @Before public void startFreshProcess() throws Exception {
        // Robolectric can reuse the app class loader across fixtures. A cold launch
        // must not inherit a previous simulated phone's offline board and edits.
        Field session = MainActivity.class.getDeclaredField("sharedSession");
        session.setAccessible(true);
        session.set(null, null);
    }

    private static TextView text(View root, String label) {
        if (root instanceof TextView && label.equals(((TextView) root).getText().toString())) {
            return (TextView) root;
        }
        if (root instanceof ViewGroup) {
            ViewGroup g = (ViewGroup) root;
            for (int i = 0; i < g.getChildCount(); i++) {
                TextView hit = text(g.getChildAt(i), label);
                if (hit != null) return hit;
            }
        }
        return null;
    }

    private static void waitForReady(View root) throws Exception {
        TextView sync = text(root, "同步");
        TextView task = text(root, "添加任务");
        assertNotNull("No sync button", sync);
        for (int i = 0; i < 250 && (!sync.isEnabled() || task == null || !task.isEnabled()); i++) {
            Thread.sleep(20);
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            task = text(root, "添加任务");
        }
        assertNotNull("No local task screen", task);
        Shadows.shadowOf(Looper.getMainLooper()).idle();
        assertTrue("Sync settings did not become available", sync.isEnabled());
        assertTrue("Local task loading failed", task.isEnabled());
    }

    @Test public void diagnosticCanReopenTasks() throws Exception {
        Context context = RuntimeEnvironment.getApplication();
        assertEquals("com.deskcard.mobile.TaskApplication", context.getClass().getName());
        SharedPreferences prefs = context.getSharedPreferences("local_diagnostic", Context.MODE_PRIVATE);
        assertTrue(prefs.edit().putString("last_error", "Synthetic test error").commit());
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            View root = app.getWindow().getDecorView();
            assertNotNull(text(root, "上次运行意外中断"));
            text(root, "继续打开任务").performClick();
            waitForReady(app.getWindow().getDecorView());
            assertFalse("Diagnostic should be acknowledged", prefs.contains("last_error"));
        }
    }

    @Test public void backgroundSyncRequiresRemindersAndSync() {
        Context context = RuntimeEnvironment.getApplication();
        JobScheduler scheduler = context.getSystemService(JobScheduler.class);
        int id = 0x44435331;
        assertFalse(ReminderReceiver.enabled(context));
        // Simulate the unconditional persisted job left by an older app version.
        JobInfo old = new JobInfo.Builder(id, new ComponentName(context, SyncJob.class))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPeriodic(900_000L).setPersisted(true).build();
        assertEquals(JobScheduler.RESULT_SUCCESS, scheduler.schedule(old));
        SyncJob.cancelIfRemindersOff(context);
        assertNull(scheduler.getPendingJob(id));
        assertTrue(SyncJob.schedule(context, true));
        assertNull(scheduler.getPendingJob(id));
        ReminderReceiver.setLevels(context, ReminderReceiver.MEETINGS);
        assertTrue(SyncJob.schedule(context, false));
        assertNull(scheduler.getPendingJob(id));
        assertTrue(SyncJob.schedule(context, true));
        assertTrue(SyncJob.schedule(context, true));
        assertEquals(1, scheduler.getAllPendingJobs().size());
        JobInfo job = scheduler.getPendingJob(id);
        assertEquals(SyncJob.class.getName(), job.getService().getClassName());
        assertTrue(job.isPersisted() && job.isPeriodic());
        assertEquals(900_000L, job.getIntervalMillis());
        assertEquals(JobInfo.NETWORK_TYPE_ANY, job.getNetworkType());
        assertTrue(SyncJob.schedule(context, false));
        assertNull(scheduler.getPendingJob(job.getId()));
        assertTrue(SyncJob.schedule(context, true));
        assertNotNull(scheduler.getPendingJob(id));
        ReminderReceiver.setLevels(context, 0);
        assertTrue(SyncJob.schedule(context, true));
        assertNull(scheduler.getPendingJob(id));
    }

    private static Field field(Object target, String name) throws Exception {
        Field field = target.getClass().getDeclaredField(name);
        field.setAccessible(true);
        return field;
    }

    private static void waitUntilSynced(Object session, BooleanSupplier assertion) throws Exception {
        for (int attempt = 0; attempt < 500; ++attempt) {
            Thread.sleep(20);
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertNull(field(session, "syncFailure").get(session));
            assertFalse(String.valueOf(field(session, "feedback").get(session)), field(session, "error").getBoolean(session));
            if (assertion.getAsBoolean() && !field(session, "syncRunning").getBoolean(session)) return;
        }
        fail("Local WebDAV sync did not complete");
    }

    // Android's rename(2) can atomically replace an existing regular file.
    // Windows' java.io.File.renameTo cannot. Preserve Android's file semantics
    // in this test only, leaving the actual AtomicFile read/write paths intact.
    @Implements(AtomicFile.class)
    public static final class AndroidRename {
        @Implementation protected static void rename(File from, File to) throws IOException {
            Files.move(from.toPath(), to.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        }
    }

    @Config(shadows = AndroidRename.class)
    @Test public void resumeDownloadAndAutomaticUpload() throws Exception {
        String other = "55555555-5555-4555-a555-555555555555";
        String folder = "/dav/DeskCardSync-v1/";
        Map<String, String> docs = new ConcurrentHashMap<>();
        AtomicInteger listings = new AtomicInteger();
        AtomicInteger reads = new AtomicInteger();
        AtomicInteger listingFailure = new AtomicInteger();
        CountDownLatch putInFlight = new CountDownLatch(1);
        CountDownLatch acknowledgePut = new CountDownLatch(1);
        HttpServer server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        server.createContext("/", exchange -> {
            try {
                String method = exchange.getRequestMethod();
                String path = exchange.getRequestURI().getPath();
                byte[] request = exchange.getRequestBody().readAllBytes();
                if (method.equals("PROPFIND")) {
                    listings.incrementAndGet();
                    if (listingFailure.get() != 0) {
                        exchange.sendResponseHeaders(listingFailure.get(), -1);
                        return;
                    }
                    StringBuilder xml = new StringBuilder("<D:multistatus xmlns:D=\"DAV:\">");
                    for (String file : docs.keySet())
                        xml.append("<D:response><D:href>").append(file).append("</D:href>")
                            .append("<D:propstat><D:prop><D:getetag>\"")
                            .append(Integer.toHexString(docs.get(file).hashCode()))
                            .append("\"</D:getetag><D:getcontentlength>")
                            .append(docs.get(file).getBytes(StandardCharsets.UTF_8).length)
                            .append("</D:getcontentlength></D:prop><D:status>HTTP/1.1 200 OK</D:status>")
                            .append("</D:propstat></D:response>");
                    byte[] body = xml.append("</D:multistatus>").toString().getBytes(StandardCharsets.UTF_8);
                    exchange.sendResponseHeaders(207, body.length);
                    exchange.getResponseBody().write(body);
                } else if (method.equals("PUT") && path.startsWith(folder)) {
                    docs.put(path, new String(request, StandardCharsets.UTF_8));
                    if (docs.get(path).contains("手机新增测试") && putInFlight.getCount() != 0) {
                        putInFlight.countDown();
                        try {
                            if (!acknowledgePut.await(15, TimeUnit.SECONDS)) throw new IOException("PUT timeout");
                        } catch (InterruptedException failure) {
                            throw new IOException(failure);
                        }
                    }
                    exchange.getResponseHeaders().set("ETag", "\"" + Integer.toHexString(docs.get(path).hashCode()) + "\"");
                    exchange.sendResponseHeaders(201, -1);
                } else if (method.equals("GET") && docs.containsKey(path)) {
                    reads.incrementAndGet();
                    byte[] body = docs.get(path).getBytes(StandardCharsets.UTF_8);
                    exchange.sendResponseHeaders(200, body.length);
                    exchange.getResponseBody().write(body);
                } else exchange.sendResponseHeaders(404, -1);
            } finally { exchange.close(); }
        });
        server.start();
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            View root = app.getWindow().getDecorView();
            waitForReady(root);
            activity.pause().stop();
            Object session = field(app, "session").get(app);
            SyncAccount account = new SyncAccount("fixture@example.invalid", "fixture-password", null, true);
            DriveSync drive = new DriveSync(new URL("http://127.0.0.1:" + server.getAddress().getPort() + "/dav/"),
                account.email, account.password);
            TaskData posted = TaskData.empty();
            posted.colors.addProperty("BoardTitle","测试看板");
            posted.colors.addProperty("Work","#FFF0CB");
            posted.colors.addProperty("BackgroundTransparency",77);
            posted.colors.addProperty("BoardColor","#EBDFF6");
            posted.colors.add("PinnedCategories",new com.google.gson.JsonArray());
            posted.colors.getAsJsonArray("PinnedCategories").add("work");
            posted.addTask(null, "电脑测试任务", null, 0);
            DriveSync.Result first = drive.pull(posted.snapshot(), null, null, other);
            drive.publish(other, first.document);
            field(session, "networkDrive").set(session, drive);
            field(session, "networkAccount").set(session, account);
            field(session, "account").set(session, account);
            String phonePath = folder + account.device + ".json";
            try {
                activity.restart().start().resume().visible();
                waitUntilSynced(session, () -> docs.containsKey(phonePath));
                TaskData data = (TaskData) field(session, "data").get(session);
                assertTrue("Resume did not apply remote data", data.tasks.toString().contains("电脑测试任务"));
                assertNotNull("Missing desktop board name", text(root,"测试看板"));
                assertNotNull("Missing remote task",text(root,"电脑测试任务"));
                assertTrue(BoardModel.pinned(data).contains("work"));
                Method change = session.getClass().getDeclaredMethod("change", Consumer.class);
                change.setAccessible(true);
                change.invoke(session, (Consumer<TaskData>) next -> next.addTask(null, "手机新增测试", null, 1));
                try {
                    for (int i = 0; i < 500 && putInFlight.getCount() != 0; i++) {
                        Thread.sleep(10);
                        Shadows.shadowOf(Looper.getMainLooper()).idle();
                    }
                    assertEquals(0, putInFlight.getCount());
                    change.invoke(session, (Consumer<TaskData>) next -> next.addTask(null, "上传中继续编辑", null, 1));
                    for (int i = 0; i < 500 && field(session, "operation").get(session) != null; i++) {
                        Thread.sleep(10);
                        Shadows.shadowOf(Looper.getMainLooper()).idle();
                    }
                    assertTrue(((TaskData)field(session, "data").get(session)).tasks.toString().contains("上传中继续编辑"));
                } finally { acknowledgePut.countDown(); }
                waitUntilSynced(session, () -> docs.get(phonePath).contains("上传中继续编辑"));
                assertTrue(docs.get(phonePath).contains("手机新增测试"));
                assertTrue(docs.get(phonePath).contains("电脑测试任务"));
                assertTrue(docs.get(phonePath).contains("BackgroundTransparency"));
                assertTrue(docs.get(phonePath).contains("#FFF0CB"));
                assertTrue(docs.get(phonePath).contains("PinnedCategories"));
                assertEquals(2, docs.size());
                assertTrue(field(session, "lastSync").getLong(session) > 0L);

                // Simulate a process death immediately after the upload. Only the saved
                // checkpoint is available to the fresh client, not the previous in-memory cache.
                TaskData.Stored saved;
                try (java.io.InputStream in = ((AtomicFile)field(session, "storage").get(session)).openRead()) {
                    saved = TaskData.readStored(in);
                }
                assertTrue(saved.data.tasks.toString().contains("上传中继续编辑"));
                com.google.gson.JsonObject state = saved.syncState.getAsJsonObject("accounts")
                        .getAsJsonObject(account.accountId);
                DriveSync cold = new DriveSync(new URL("http://127.0.0.1:" + server.getAddress().getPort() + "/dav/"),
                        account.email, account.password);
                int priorReads = reads.get();
                DriveSync.Result restored = cold.pull(saved.data.snapshot(), state.getAsJsonObject("baseline"),
                        state.getAsJsonObject("document"), account.device, true, state.getAsJsonObject("verifiedFiles"));
                assertFalse(restored.needsPublish);
                assertEquals("Cold launch must reuse the just-uploaded version", priorReads, reads.get());

                int before = listings.get();
                Shadows.shadowOf(Looper.getMainLooper()).idleFor(5, TimeUnit.MINUTES);
                assertFalse("Idle foreground must not poll", field(session, "syncRunning").getBoolean(session));
                assertEquals(before, listings.get());
                text(root, "同步").performClick();
                Shadows.shadowOf(Looper.getMainLooper()).idle();
                AlertDialog dialog = ShadowAlertDialog.getLatestAlertDialog();
                TextView now = text(dialog.getWindow().getDecorView(), "立即同步");
                now.performClick();
                waitUntilSynced(session, () -> listings.get() == before + 1);
                int cachedReads = reads.get();
                now.performClick();
                waitUntilSynced(session, () -> listings.get() == before + 2);
                assertEquals("Manual check must reuse unchanged versions", cachedReads, reads.get());
                dialog.dismiss();
                Shadows.shadowOf(Looper.getMainLooper()).idle();
                Shadows.shadowOf(app.getApplication()).grantPermissions(android.Manifest.permission.POST_NOTIFICATIONS);
                Shadows.shadowOf(app.getSystemService(android.app.NotificationManager.class))
                        .setNotificationsEnabled(true);
                JobScheduler scheduler = app.getApplication().getSystemService(JobScheduler.class);
                assertNull(scheduler.getPendingJob(0x44435331));
                for (String preset : new String[] { "仅会议", "全部关闭" }) {
                    app.phoneReminders();
                    AlertDialog reminders = ShadowAlertDialog.getLatestAlertDialog();
                    text(reminders.getWindow().getDecorView(), preset).performClick();
                    reminders.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
                    Shadows.shadowOf(Looper.getMainLooper()).idle();
                    assertEquals("仅会议".equals(preset), scheduler.getPendingJob(0x44435331) != null);
                }
                for (int status : new int[]{401, 403, 507, 503}) {
                    listingFailure.set(status);
                    AtomicReference<Boolean> retry = new AtomicReference<>();
                    MainActivity.backgroundSync(app, retry::set);
                    for (int i = 0; i < 500 && retry.get() == null; i++) {
                        Thread.sleep(10);
                        Shadows.shadowOf(Looper.getMainLooper()).idle();
                    }
                    assertEquals("Background retry for HTTP " + status, Boolean.valueOf(status == 503), retry.get());
                }
            } finally { field(session, "account").set(session, null); }
        } finally { server.stop(0); }
    }

    @Test public void freshInstallLaunchAndSyncDialog() throws Exception {
        System.out.println("Cold launch on Android API " + Build.VERSION.SDK_INT);
        try (ActivityController<MainActivity> activity = Robolectric.buildActivity(MainActivity.class)) {
            MainActivity app = activity.get();
            app.setTheme(android.R.style.Theme_Material_Light_NoActionBar);
            activity.setup();
            View root = app.getWindow().getDecorView();
            waitForReady(root);
            TextView sync = text(root, "同步");
            sync.performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            AlertDialog dialog = ShadowAlertDialog.getLatestAlertDialog();
            assertNotNull("No sync dialog", dialog);
            assertTrue(dialog.isShowing());
            assertNotNull(text(dialog.getWindow().getDecorView(), "立即同步"));
            dialog.dismiss();
            activity.pause().stop().restart().start().resume().visible();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertTrue("Sync became disabled on resume", sync.isEnabled());
        }
    }
}

