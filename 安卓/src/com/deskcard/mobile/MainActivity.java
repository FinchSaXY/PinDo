package com.deskcard.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.ClipboardManager;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.util.AtomicFile;
import android.util.Patterns;
import android.view.KeyEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

import java.io.File;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.OutputStreamWriter;
import java.nio.charset.StandardCharsets;
import java.text.DateFormat;
import java.time.LocalDate;
import java.util.Date;
import java.util.Map;
import java.util.StringJoiner;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

public final class MainActivity extends Activity {
    private static final int IMPORT = 1;
    private static final int EXPORT = 2;
    private static final int EXPORT_CONFLICTS = 3;
    private static final long DATE_REFRESH_INTERVAL = 2 * 60_000L;
    private static final int BACKGROUND = 0xFFE7F4F3;
    private static final int PAPER = Color.WHITE;
    private static final int INK = 0xFF183C43;
    private static final int MUTED = 0xFF47686C;
    private static final int GREEN = 0xFF21756F;
    private static final int OUTLINE = 0xFFAACFCB;
    private static final int ERROR = 0xFF9A2519;
    private static Session sharedSession;

    private Session session;
    private TaskBoard board;
    private CardEditor editor;
    private enum Capture { CLIPBOARD, SELECTION, INPUT }
    private Capture pendingCapture;
    private String captureCategory, pendingSource;
    private AlertDialog quickPrompt;
    private NoticeDraft prepared;
    private boolean externalCapture, savingCapture;
    private AlertDialog profilePrompt;
    private static final int EDIT_IMAGE = 2218;
    private int requestedLevels;

    private AlertDialog replacementPrompt;
    private AlertDialog syncPrompt;
    private AlertDialog accountSwitchPrompt;
    private TextView syncStatus;
    private Button syncNow;
    private Button exportConflicts;
    private boolean resumed;
    // Keep today's heading current across midnight without contacting the cloud.
    private final Runnable refreshDate = new Runnable() {
        @Override public void run() {
            if (board != null) board.refreshDate();
            Session.MAIN.postDelayed(this, DATE_REFRESH_INTERVAL);
        }
    };

    @Override
    protected void onCreate(Bundle savedState) {
        super.onCreate(savedState);
        if (savedState != null) requestedLevels = savedState.getInt("requestedLevels");
        Intent incoming = getIntent();
        externalCapture = incoming != null && TextCapture.accepts(incoming.getAction());
        if (externalCapture) {
            // Never send a replacement back to the source selection, even for editable text.
            setResult(RESULT_CANCELED);
            if ((savedState != null && savedState.getBoolean("captureSubmitted"))
                    || (incoming.getFlags() & Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY) != 0) {
                finish();
                return;
            }
            String original = TextCapture.read(incoming);
            if (original == null) {
                Toast.makeText(this, "请选取 1 至 4096 个字符的纯文字", Toast.LENGTH_LONG).show();
                finish();
                return;
            }
            requestPreview(original, Capture.SELECTION);
        }
        String lastError = TaskApplication.previousError(this);
        if (lastError != null) {
            showLastError(lastError);
            return;
        }
        openTasks();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        if (externalCapture) out.putBoolean("captureSubmitted", savingCapture);
        out.putInt("requestedLevels",requestedLevels);
        super.onSaveInstanceState(out);
    }

    private boolean capturing() {
        return editor != null || pendingCapture != null || quickPrompt != null || savingCapture;
    }

    void pasteTask() {
        if (!available() || capturing()) return;
        String text = null;
        try {
            ClipboardManager clipboard = getSystemService(ClipboardManager.class);
            if (clipboard != null) text = TextCapture.clip(clipboard.getPrimaryClip());
        } catch (RuntimeException denied) { /* Foreground clipboard access may be disabled. */ }
        if (text == null) quickTask();
        else requestPreview(text, Capture.CLIPBOARD);
    }

    boolean receiveText(String text) {
        if (text == null) {
            Toast.makeText(this, "请选择一段不超过 4096 字符的纯文字", Toast.LENGTH_SHORT).show();
            return false;
        }
        if (!available() || capturing()) return false;
        requestPreview(text, Capture.SELECTION);
        return true;
    }

    private void prepareText(String text, String category, boolean clipboard, Consumer<NoticeDraft> done) {
        TaskData saved = session.data;
        Session.IO.execute(() -> {
            NoticeDraft draft = null;
            try {
                NoticeParser.Result result = NoticeParser.parse(text);
                if (!clipboard || TextCapture.canPreview(result)) draft = new NoticeDraft(saved,category,result);
            } catch (RuntimeException | LinkageError invalid) { /* Let the caller offer a retry. */ }
            NoticeDraft value = draft;
            Session.MAIN.post(() -> {
                if (!isFinishing() && !isDestroyed()) done.accept(value);
            });
        });
    }

    private void requestPreview(String text, Capture from) {
        pendingCapture = from;
        captureCategory = externalCapture ? null : board.selectedCategory();
        pendingSource = text;
        tryOpenCapture();
    }

    private void failedCapture() {
        if (isDestroyed() || isFinishing()) return;
        pendingCapture = null;
        pendingSource = null;
        prepared = null;
        Toast.makeText(this, "这段文字暂时无法识别，请缩短后重试", Toast.LENGTH_LONG).show();
        if (externalCapture) finish();
        if (session != null) session.pumpSync();
    }

    private void tryOpenCapture() {
        if (!resumed || session == null || pendingCapture == null
                || !available() || editor != null || quickPrompt != null
                || session.owner != this || isDestroyed() || isFinishing()) return;
        Capture from = pendingCapture;
        // A cold share arrives before the board loads. Build its suggestion once
        // the saved list is available, and rebuild if another activity replaced it.
        if (prepared != null && !prepared.draft.basedOn(session.data)) {
            pendingSource = prepared.result.source;
            prepared = null;
        }
        if (pendingSource != null) {
            String text = pendingSource;
            pendingSource = null;
            prepareText(text,captureCategory,from == Capture.CLIPBOARD,notice -> {
                if (notice != null) prepared = notice;
                else if (from == Capture.CLIPBOARD) pendingCapture = Capture.INPUT;
                else { failedCapture(); return; }
                tryOpenCapture();
            });
            return;
        }
        if (prepared == null && from != Capture.INPUT) return;
        NoticeDraft notice = prepared;
        prepared = null;
        pendingCapture = null;
        if (from == Capture.INPUT) {
            showQuickTask(captureCategory);
            return;
        }
        try {
            editor = new CardEditor(this, notice.draft, mutation -> {
                if (savingCapture) return;
                savingCapture = true;
                session.change(mutation, ok -> {
                    if (isDestroyed() || isFinishing()) return;
                    if (ok) {
                        Toast.makeText(this, "已添加到 PinDo", Toast.LENGTH_SHORT).show();
                        if (externalCapture) finish();
                    }
                    savingCapture = false;
                });
            }, () -> {
                editor = null;
                if (externalCapture && !savingCapture && !isChangingConfigurations()) finish();
                session.pumpSync();
            }, notice.result);
            editor.show();
        } catch (IllegalArgumentException invalid) {
            editor = null;
            if (from == Capture.CLIPBOARD) showQuickTask(captureCategory);
            else failedCapture();
        }
    }

    void quickTask() {
        if (available() && !capturing()) showQuickTask(board.selectedCategory());
    }

    private void showQuickTask(String category) {
        EditText input = new EditText(this);
        input.setContentDescription("快速添加任务");
        input.setHint("例如，明晚6点提醒我带麦片");
        input.setTextSize(16);
        input.setSingleLine(true);
        input.setImeOptions(EditorInfo.IME_ACTION_DONE);
        LinearLayout fields = new LinearLayout(this);
        fields.setPadding(dp(20),dp(8),dp(20),0);
        fields.addView(input, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        AlertDialog dialog = new AlertDialog.Builder(this)
                .setTitle("快速添加").setView(fields)
                .setNegativeButton("取消",null).setPositiveButton("添加",null).create();
        quickPrompt = dialog;
        dialog.setOnDismissListener(d -> {
            quickPrompt = null;
            session.pumpSync();
        });
        dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE);
        dialog.show();
        input.requestFocus();
        Button submit = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
        submit.setOnClickListener(v -> {
            if (!submit.isEnabled() || !dialog.isShowing()) return;
            String text = input.getText().toString().trim();
            if (text.isEmpty() || text.length() > TextCapture.LIMIT) {
                input.setError("请输入 1 至 4096 个字符的任务");
                return;
            }
            submit.setEnabled(false);
            prepareText(text,category,false,notice -> {
                if (!dialog.isShowing()) return;
                submit.setEnabled(true);
                if (!text.equals(input.getText().toString().trim())) return;
                if (notice == null || !TextCapture.hasTask(notice.result)) input.setError("请写清要做的事");
                else if (!notice.result.warning.isEmpty()) input.setError(notice.result.warning);
                else if (!available() || session.owner != this || !notice.draft.basedOn(session.data))
                    input.setError("看板已更新，请重试");
                else if (notice.draft.alreadyCaptured(notice.result.source)) input.setError("已有相同的未完成任务");
                else saveQuickTask(dialog,input,notice);
            });
        });
        input.setOnEditorActionListener((v,action,event) -> {
            if (action == EditorInfo.IME_ACTION_DONE || event != null
                    && event.getKeyCode() == KeyEvent.KEYCODE_ENTER && event.getAction() == KeyEvent.ACTION_DOWN) {
                submit.performClick();
                return true;
            }
            return false;
        });
    }

    private void saveQuickTask(AlertDialog dialog, EditText input, NoticeDraft notice) {
        CardDraft draft = notice.draft;
        NoticeParser.Result result = notice.result;
        // Keep the original text on screen until the atomic write succeeds.
        dialog.setCancelable(false);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(false);
        dialog.getButton(AlertDialog.BUTTON_NEGATIVE).setEnabled(false);
        input.setEnabled(false);
        session.change(draft::commit, ok -> {
            if (isDestroyed() || isFinishing() || !dialog.isShowing()) return;
            if (ok) {
                dialog.dismiss();
                String message = "已添加到" + (draft.categoryOrigin() == CardDraft.CategoryOrigin.DEFAULT ? "默认分类" : "")
                        + "「" + draft.profiles().category(draft.task()).name + "」";
                if (draft.categoryOrigin() == CardDraft.CategoryOrigin.HISTORY)
                    message += "（" + draft.categoryOrigin().label + "）";
                int level = NoticeParser.reminderEvent(result.title,result.source,result.leadMinutes)
                        ? ReminderReceiver.MEETINGS : ReminderReceiver.TIMED;
                if (result.reminderEnabled && (ReminderReceiver.levels(this) & level) == 0)
                    message += "，此类手机提醒未开启";
                Toast.makeText(this,message,Toast.LENGTH_SHORT).show();
                return;
            }
            dialog.setCancelable(true);
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(true);
            dialog.getButton(AlertDialog.BUTTON_NEGATIVE).setEnabled(true);
            input.setEnabled(true);
            input.requestFocus();
            input.setError("保存失败，请检查存储空间后重试");
        });
    }

    private void openTasks() {
        session = getSession(getApplicationContext());
        buildScreen();
        session.owner = this;
        render();
        if (resumed) enterForeground();
    }

    private void enterForeground() {
        refreshDate.run();
        session.requestSync();
    }

    private void showLastError(String report) {
        // This screen is deliberately independent of task parsing and cloud configuration.
        LinearLayout panel = new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setPadding(dp(22), dp(58), dp(22), dp(36));
        panel.addView(label("上次运行意外中断", 21, INK));
        TextView hint = label("可长按复制下方记录，帮助定位问题。记录只保存在本机，未包含账号、密码或任务内容。", 15, MUTED);
        hint.setPadding(0, dp(12), 0, dp(16));
        panel.addView(hint);
        Button retry = new Button(this);
        retry.setText("继续打开任务");
        retry.setOnClickListener(view -> {
            retry.setEnabled(false);
            TaskApplication.clearError(this);
            openTasks();
        });
        panel.addView(retry);
        TextView diagnostic = label(report, 13, INK);
        diagnostic.setPadding(0, dp(16), 0, 0);
        diagnostic.setTextIsSelectable(true);
        panel.addView(diagnostic);
        ScrollView scroll = new ScrollView(this);
        scroll.addView(panel);
        setContentView(scroll);
    }

    private static Session getSession(Context context) {
        if (sharedSession == null) {
            sharedSession = new Session(context);
            sharedSession.load();
            sharedSession.loadAccount();
        }
        return sharedSession;
    }

    static void backgroundSync(Context context, Consumer<Boolean> completion) {
        getSession(context).requestBackgroundSync(completion);
    }

    static void cancelBackgroundSync(Consumer<Boolean> completion) {
        if (sharedSession != null) sharedSession.cancelBackgroundSync(completion);
    }

    static void refreshAlerts(Context context, Runnable done) {
        Context app = context.getApplicationContext();
        Session.IO.execute(() -> {
            AtomicFile storage = new AtomicFile(new File(app.getFilesDir(), "task-data.zip"));
            try (InputStream input = storage.openRead()) {
                ReminderReceiver.update(app, TaskData.readStored(input).data);
            } catch (IOException | RuntimeException ignored) {
                // First run or unreadable board. Never replace data when refreshing alarms.
            } finally { done.run(); }
        });
    }

    void phoneReminders() {
        LinearLayout fields = new LinearLayout(this);
        fields.setOrientation(LinearLayout.VERTICAL);
        fields.setPadding(dp(20),dp(12),dp(20),dp(4));
        LinearLayout presets = new LinearLayout(this);
        fields.addView(presets);
        int current = ReminderReceiver.levels(this);
        CheckBox meetings = reminderChoice(fields,"会议与活动", "按原提醒时间通知一次，开始后不再催。",
                (current & ReminderReceiver.MEETINGS) != 0);
        CheckBox timed = reminderChoice(fields,"普通任务定时提醒", "按任务设置提前或到点提醒。",
                (current & ReminderReceiver.TIMED) != 0);
        CheckBox overdue = reminderChoice(fields,"未完成超时提醒", "上午任务中午检查，下午任务 18:00 检查。有时刻的任务到点 30 分钟后检查，只有日期的次日 09:00 检查。未完成才提醒一次。",
                (current & ReminderReceiver.OVERDUE) != 0);
        java.util.function.IntConsumer select = levels -> {
            meetings.setChecked((levels & ReminderReceiver.MEETINGS) != 0);
            timed.setChecked((levels & ReminderReceiver.TIMED) != 0);
            overdue.setChecked((levels & ReminderReceiver.OVERDUE) != 0);
        };
        reminderPreset(presets,"全部开启",() -> select.accept(ReminderReceiver.ALL));
        reminderPreset(presets,"仅会议",() -> select.accept(ReminderReceiver.MEETINGS));
        reminderPreset(presets,"全部关闭",() -> select.accept(0));
        TextView hint = label("提醒仅在本机生效。同时开启手机提醒和自动同步后，手机会在后台检查任务更新。系统省电设置可能延迟通知。",12,MUTED);
        hint.setPadding(0,dp(12),0,0);
        fields.addView(hint);
        ScrollView form = new ScrollView(this);
        form.addView(fields);
        new AlertDialog.Builder(this).setTitle("手机提醒").setView(form)
            .setNegativeButton("取消", null)
            .setPositiveButton("保存", (dialog,which) -> {
                requestedLevels = (meetings.isChecked() ? ReminderReceiver.MEETINGS : 0)
                        | (timed.isChecked() ? ReminderReceiver.TIMED : 0)
                        | (overdue.isChecked() ? ReminderReceiver.OVERDUE : 0);
                if (requestedLevels != 0 && Build.VERSION.SDK_INT >= 33 &&
                        checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)
                                != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                    requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, 303);
                } else savePhoneReminders(requestedLevels);
            }).show();
    }

    private void reminderPreset(LinearLayout row, String title, Runnable pick) {
        Button preset = button(title,false);
        LinearLayout.LayoutParams size = new LinearLayout.LayoutParams(0,ViewGroup.LayoutParams.WRAP_CONTENT,1);
        if (row.getChildCount() > 0) size.leftMargin = dp(4);
        preset.setTextSize(13);
        preset.setPadding(dp(2),dp(4),dp(2),dp(4));
        row.addView(preset,size);
        preset.setOnClickListener(view -> pick.run());
    }

    private CheckBox reminderChoice(LinearLayout fields, String title, String hint, boolean checked) {
        CheckBox choice = new CheckBox(this);
        choice.setText(title);
        choice.setTextSize(16);
        choice.setTextColor(INK);
        choice.setMinHeight(dp(48));
        choice.setChecked(checked);
        fields.addView(choice);
        TextView detail = label(hint,13,MUTED);
        detail.setPadding(dp(32),0,0,dp(4));
        fields.addView(detail);
        return choice;
    }

    private void savePhoneReminders(int levels) {
        if (levels != 0 && !getSystemService(android.app.NotificationManager.class).areNotificationsEnabled()) {
            Toast.makeText(this, "请先在系统设置中允许 PinDo 通知", Toast.LENGTH_LONG).show();
            return;
        }
        ReminderReceiver.setLevels(this,levels);
        if (session != null) session.scheduleBackground();
        Toast.makeText(this, levels == 0 ? "已关闭手机提醒" : "已保存手机提醒", Toast.LENGTH_SHORT).show();
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request == 303) savePhoneReminders(results.length > 0 &&
            results[0] == android.content.pm.PackageManager.PERMISSION_GRANTED ? requestedLevels : 0);
    }

    @Override
    protected void onResume() {
        super.onResume();
        resumed = true;
        if (session == null) return;
        session.owner = this;
        render();
        showReplacementPrompt();
        enterForeground();
    }

    @Override
    protected void onPause() {
        resumed = false;
        if (session != null) Session.MAIN.removeCallbacks(refreshDate);
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        if (session != null && session.owner == this) {
            session.owner = null;
        }
        if (replacementPrompt != null) {
            replacementPrompt.dismiss();
        }
        if (editor != null) editor.dismiss();
        if (quickPrompt != null) quickPrompt.dismiss();
        if (profilePrompt != null) profilePrompt.dismiss();
        if (board != null) board.dispose();
        if (syncPrompt != null) {
            syncPrompt.dismiss();
        }
        if (accountSwitchPrompt != null) {
            accountSwitchPrompt.dismiss();
        }
        super.onDestroy();
    }

    private void buildScreen() {
        LinearLayout screen = new LinearLayout(this);
        screen.setOrientation(LinearLayout.VERTICAL);
        screen.setBackgroundColor(BACKGROUND);
        screen.setPadding(dp(6), dp(6), dp(6), dp(6));
        board = new TaskBoard(this);
        screen.addView(board, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        setContentView(screen);
        applyInsets(screen);
        screen.requestApplyInsets();
    }

    @SuppressWarnings("deprecation")
    private void applyInsets(View screen) {
        if (Build.VERSION.SDK_INT < 30) {
            getWindow().setStatusBarColor(BACKGROUND);
            getWindow().setNavigationBarColor(BACKGROUND);
            getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
            return;
        }
        if (Build.VERSION.SDK_INT < 35) {
            getWindow().setDecorFitsSystemWindows(false);
            getWindow().setStatusBarColor(Color.TRANSPARENT);
            getWindow().setNavigationBarColor(Color.TRANSPARENT);
        }
        // PhoneWindow has no decor on a cold launch until its content is installed.
        // Obtain the controller from the attached view when insets actually arrive.
        screen.setOnApplyWindowInsetsListener((view, insets) -> {
            WindowInsetsController controller = view.getWindowInsetsController();
            if (controller != null) {
                int appearance = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                    | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                if ((controller.getSystemBarsAppearance() & appearance) != appearance) {
                    controller.setSystemBarsAppearance(appearance, appearance);
                }
            }
            Insets safe = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            view.setPadding(dp(6) + safe.left, dp(6) + safe.top,
                dp(6) + safe.right, dp(6) + safe.bottom);
            return insets;
        });
    }

    private void render() {
        if (board == null || session == null) return;
        boolean ready = session.operation == null && session.importCandidate == null;
        board.update(session.data, ready, session.accountLoaded, session.cloudSummary(),
                session.accountFailure != null || (session.syncEnabled() &&
                (session.syncFailure != null || session.conflictCount() > 0)),
                session.operation == null ? session.feedback : session.operation,
                session.operation == null && session.error);
        renderSyncSettings();
        showReplacementPrompt();
        tryOpenCapture();
    }

    void taskEditor(String taskId, String parentId, String category, String filter) {
        if (!available() || capturing()) return;
        // An ordinary new card may start in the last pinned group. That
        // preference alone does not count as an explicit category selection.
        boolean explicit = category != null && category.equals(board.selectedCategory());
        CardDraft draft = new CardDraft(session.data,taskId,parentId,category,filter,explicit);
        editor = new CardEditor(this, draft, this::mutate, () -> {
            editor = null;
            session.pumpSync();
        }, null);
        editor.show();
    }

    void editProfile(boolean categories) {
        if (!available() || profilePrompt != null) return;
        profilePrompt = ProfileDialog.show(this, session.data, categories, this::mutate);
        profilePrompt.setOnDismissListener(dialog -> {
            profilePrompt = null;
            session.pumpSync();
        });
    }

    boolean pickEditorImage() {
        try {
            Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            intent.setType("image/*");
            intent.addCategory(Intent.CATEGORY_OPENABLE);
            startActivityForResult(intent, EDIT_IMAGE);
            return true;
        } catch (ActivityNotFoundException | SecurityException failure) {
            return false;
        }
    }

    boolean available() {
        return session.data != null && session.operation == null && session.importCandidate == null;
    }

    void mutate(Consumer<TaskData> change) {
        if (available()) session.change(change);
    }

    boolean hasConflicts() { return session.conflictCount() != 0; }
    void resumeSync() { if (session.owner == this) session.pumpSync(); }
    void retryRead() { if (session.operation == null) session.load(); }
    void transfer(boolean importing) {
        if (session.operation != null || session.importCandidate != null) return;
        if (importing) chooseDocument(IMPORT);
        else if (session.data != null) session.exportPickerOpen = chooseDocument(EXPORT);
    }

    private boolean chooseDocument(int request) {
        boolean importing = request == IMPORT;
        Intent intent = new Intent(importing ? Intent.ACTION_OPEN_DOCUMENT : Intent.ACTION_CREATE_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType(importing ? "*/*" : request == EXPORT_CONFLICTS ? "application/json" : "application/zip");
        if (!importing) {
            intent.putExtra(Intent.EXTRA_TITLE, request == EXPORT_CONFLICTS
                ? "PinDo-冲突版本-" + LocalDate.now() + ".json"
                : "PinDo-" + LocalDate.now() + ".zip");
        }
        try {
            startActivityForResult(intent, request);
            return true;
        } catch (ActivityNotFoundException | SecurityException failure) {
            session.setFeedback("无法打开系统文件选择器。", true);
            return false;
        }
    }

    @Override
    protected void onActivityResult(int request, int result, Intent intent) {
        super.onActivityResult(request, result, intent);
        if (request == EDIT_IMAGE) {
            if (editor != null) editor.onImage(result == RESULT_OK && intent != null ? intent.getData() : null);
            return;
        }
        if (request == EXPORT) {
            session.exportPickerOpen = false;
        }
        if ((request == IMPORT || request == EXPORT || request == EXPORT_CONFLICTS)
            && result == RESULT_OK && intent != null
            && intent.getData() != null) {
            session.receiveDocument(request, intent.getData());
        } else if (request == EXPORT) {
            render();
            session.pumpSync();
        } else if (request == EXPORT_CONFLICTS) {
            session.conflictExport = null;
        }
    }

    void showSyncSettings() {
        if (syncPrompt != null || !session.accountLoaded) return;
        SyncAccount account = session.account;
        LinearLayout fields = new LinearLayout(this);
        fields.setOrientation(LinearLayout.VERTICAL);
        fields.setPadding(dp(24), dp(8), dp(24), dp(8));

        CheckBox enabled = new CheckBox(this);
        enabled.setText("自动同步");
        enabled.setChecked(account == null || account.enabled);
        fields.addView(enabled);

        EditText email = new EditText(this);
        email.setSingleLine();
        email.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
        if (account != null) email.setText(account.email);
        addField(fields, "坚果云邮箱", email);

        EditText password = new EditText(this);
        password.setSingleLine();
        password.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
        password.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        if (account != null) password.setHint("留空保留当前应用密码");
        addField(fields, "坚果云应用密码", password);
        TextView hint = label("请使用与电脑相同的坚果云账号。保存后会自动合并两端任务，删除操作也会同步。应用密码可在坚果云「账户信息 → 安全选项」生成。", 13, MUTED);
        fields.addView(hint);
        if (account != null) {
            fields.addView(label("更换账号会合并本机与新账号上的任务。", 13, MUTED));
        }

        syncStatus = label("", 14, MUTED);
        syncStatus.setPadding(0, dp(12), 0, dp(8));
        syncStatus.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        fields.addView(syncStatus);

        syncNow = button("立即同步", false);
        syncNow.setOnClickListener(view -> session.requestSync());
        fields.addView(syncNow);
        exportConflicts = button("导出冲突版本", false);
        exportConflicts.setOnClickListener(view -> {
            if (session.prepareConflictExport() && !chooseDocument(EXPORT_CONFLICTS)) session.conflictExport = null;
        });
        LinearLayout.LayoutParams conflictLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        conflictLayout.topMargin = dp(8);
        fields.addView(exportConflicts, conflictLayout);

        ScrollView form = new ScrollView(this);
        form.addView(fields);
        AlertDialog dialog = new AlertDialog.Builder(this)
            .setTitle("坚果云同步")
            .setView(form)
            .setNegativeButton("关闭", null)
            .setPositiveButton("保存", null)
            .create();
        syncPrompt = dialog;
        dialog.setOnDismissListener(ignore -> {
            syncPrompt = null;
            syncStatus = null;
            syncNow = null;
            exportConflicts = null;
        });
        dialog.setOnShowListener(ignore -> {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
                String enteredEmail = email.getText().toString().trim();
                String enteredPassword = password.getText().toString().trim();
                if (account == null && !enabled.isChecked() && enteredEmail.isEmpty() && enteredPassword.isEmpty()) {
                    dialog.dismiss();
                    return;
                }
                if (!Patterns.EMAIL_ADDRESS.matcher(enteredEmail).matches()) {
                    email.setError("请输入坚果云账号的邮箱");
                    email.requestFocus();
                    return;
                }
                if (enteredPassword.isEmpty() && account != null && enteredEmail.equalsIgnoreCase(account.email)) {
                    enteredPassword = account.password;
                }
                if (enteredPassword.isEmpty()) {
                    password.setError("请输入在坚果云生成的应用密码");
                    password.requestFocus();
                    return;
                }
                SyncAccount next = new SyncAccount(enteredEmail, enteredPassword, account, enabled.isChecked());
                Runnable saveAccount = () -> session.configureSync(next, saved -> {
                    if (saved && syncPrompt == dialog) dialog.dismiss();
                });
                if (account == null || account.accountId.equals(next.accountId)) {
                    saveAccount.run();
                    return;
                }
                accountSwitchPrompt = new AlertDialog.Builder(this)
                    .setTitle("切换坚果云账号？")
                    .setMessage("启用同步后，本机现有任务会上传到 " + enteredEmail + "，并和该账号里的云端任务合并。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("确认切换", (prompt, which) -> saveAccount.run())
                    .create();
                accountSwitchPrompt.setOnDismissListener(prompt -> accountSwitchPrompt = null);
                accountSwitchPrompt.show();
            });
            renderSyncSettings();
        });
        dialog.show();
    }

    private void renderSyncSettings() {
        if (syncStatus == null) return;
        syncStatus.setText(session.syncStatusText());
        syncNow.setEnabled(session.syncEnabled() && session.data != null && !session.syncRunning
            && !session.accountSaving);
        exportConflicts.setVisibility(session.conflictCount() > 0 ? View.VISIBLE : View.GONE);
        Button save = syncPrompt.getButton(AlertDialog.BUTTON_POSITIVE);
        if (save != null) save.setEnabled(!session.accountSaving);
    }

    private void showReplacementPrompt() {
        if (!resumed || session.owner != this || replacementPrompt != null || session.importCandidate == null
            || session.operation != null || session.exportPickerOpen) {
            return;
        }
        boolean recover = session.data == null;
        String message = recover ? "本机任务文件无法读取。替换会使用此备份恢复任务和任务配置。"
            : "导入会替换本机的全部任务、子任务和任务配置。";
        if (session.syncEnabled()) message += "\n保存后，任务改动也会同步到已连接的设备。";
        if (session.feedback != null) {
            message = session.feedback + "\n\n" + message;
        }
        AlertDialog.Builder prompt = new AlertDialog.Builder(this)
            .setTitle("替换本机任务？")
            .setMessage(message)
            .setNegativeButton("取消", (dialog, which) -> session.cancelImport())
            .setPositiveButton("替换", (dialog, which) -> session.confirmImport())
            .setOnCancelListener(dialog -> session.cancelImport());
        if (!recover) {
            prompt.setNeutralButton("先导出", (dialog, which) -> session.exportPickerOpen = chooseDocument(EXPORT));
        }
        replacementPrompt = prompt.create();
        replacementPrompt.setOnDismissListener(dialog -> {
            replacementPrompt = null;
            showReplacementPrompt();
            session.pumpSync();
        });
        replacementPrompt.show();
    }



    private void addField(LinearLayout fields, String name, View input) {
        input.setId(View.generateViewId());
        input.setMinimumHeight(dp(48));
        TextView caption = label(name, 14, MUTED);
        caption.setPadding(0, dp(10), 0, dp(2));
        caption.setLabelFor(input.getId());
        fields.addView(caption);
        fields.addView(input, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
    }



    private TextView label(String text, int scale, int color) {
        TextView label = new TextView(this);
        label.setText(text);
        label.setTextSize(scale);
        label.setTextColor(color);
        return label;
    }

    private Button button(String text, boolean primary) {
        Button button = new Button(this);
        button.setText(text);
        button.setAllCaps(false);
        button.setTextSize(15);
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setMinHeight(dp(48));
        button.setMinimumHeight(dp(48));
        button.setPadding(dp(8), dp(6), dp(8), dp(6));
        button.setStateListAnimator(null);
        button.setTextColor(new ColorStateList(
            new int[][]{new int[]{-android.R.attr.state_enabled}, new int[0]},
            new int[]{MUTED, primary ? Color.WHITE : GREEN}));
        button.setBackground(feedbackDrawable(primary ? GREEN : PAPER, primary ? GREEN : OUTLINE, 12, true));
        return button;
    }

    private GradientDrawable shape(int color, int border, int radius) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color);
        drawable.setCornerRadius(dp(radius));
        if (border != Color.TRANSPARENT) {
            drawable.setStroke(dp(1), border);
        }
        return drawable;
    }

    private RippleDrawable feedbackDrawable(int color, int border, int radius, boolean disableFill) {
        GradientDrawable background = shape(color, border, radius);
        if (disableFill) {
            StateListDrawable states = new StateListDrawable();
            states.addState(new int[]{-android.R.attr.state_enabled}, shape(0xFFE7EDE7, OUTLINE, radius));
            states.addState(new int[0], background);
            return new RippleDrawable(ColorStateList.valueOf(0x28245841), states, shape(Color.WHITE, 0, radius));
        }
        return new RippleDrawable(ColorStateList.valueOf(0x28245841), background, shape(Color.WHITE, 0, radius));
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private static String string(JsonObject object, String key) {
        JsonElement value = object.get(key);
        return value != null && value.isJsonPrimitive() ? value.getAsString() : "";
    }



    private interface Read<T> {
        T run() throws IOException;
    }

    private static final class Session {
        private static final String LOAD_FAILURE = "无法读取本机任务。原有文件仍保留，可以重试读取或导入备份。";
        private static final ExecutorService IO = Executors.newSingleThreadExecutor();
        private static final ExecutorService NETWORK = Executors.newSingleThreadExecutor();
        private static final Handler MAIN = new Handler(Looper.getMainLooper());
        private final Context context;
        private final AtomicFile storage;
        private MainActivity owner;
        private TaskData data;
        private TaskData importCandidate;
        private String operation;
        private String feedback;
        private boolean error;
        private boolean exportPickerOpen;
        private int pendingRequest;
        private Uri pendingUri;
        private SyncAccount account;
        private JsonObject syncState;
        private String accountFailure;
        private String syncFailure;
        private boolean accountLoaded;
        private boolean accountSaving;
        private boolean syncRunning;
        private boolean syncRequested;
        private boolean backgroundScheduled = true;
        private boolean invalidSyncState;
        private long lastSync;
        private int conflicts;
        private Consumer<Boolean> backgroundCompletion;
        private JsonObject conflictExport;
        // Accessed only by NETWORK so WebDAV can reuse cached device documents between syncs.
        private SyncAccount networkAccount;
        private DriveSync networkDrive;

        Session(Context context) {
            this.context = context;
            storage = new AtomicFile(new File(context.getFilesDir(), "task-data.zip"));
        }

        void load() {
            run("正在读取本机任务…", LOAD_FAILURE, () -> {
                File base = storage.getBaseFile();
                File backup = new File(base.getPath() + ".bak");
                try (InputStream stream = storage.openRead()) {
                    TaskData.Stored loaded = TaskData.readStored(stream);
                    backupPreUpgrade(base);
                    ReminderReceiver.update(context, loaded.data);
                    return loaded;
                } catch (FileNotFoundException failure) {
                    if (base.exists() || backup.exists()) {
                        throw failure;
                    }
                    TaskData.Stored empty = new TaskData.Stored();
                    empty.data = TaskData.empty();
                    return empty;
                }
            }, loaded -> {
                data = loaded.data;
                syncState = loaded.syncState;
                invalidSyncState = loaded.invalidSyncState;
                readConflictCount();
            });
        }

        // One private, byte-identical recovery copy before the first 0.5 write.
        // Never mix this with a user-exported archive or a cloud snapshot.
        private void backupPreUpgrade(File base) throws IOException {
            AtomicFile snapshot = new AtomicFile(new File(context.getFilesDir(), "before-0.5.0.zip"));
            if (snapshot.getBaseFile().isFile()) return;
            FileOutputStream out = snapshot.startWrite();
            try (InputStream input = new java.io.FileInputStream(base)) {
                byte[] buffer = new byte[16384];
                int n;
                while ((n = input.read(buffer)) != -1) out.write(buffer, 0, n);
                out.getFD().sync();
            } catch (IOException | RuntimeException failure) {
                snapshot.failWrite(out);
                throw failure;
            }
            snapshot.finishWrite(out);
            if (!snapshot.getBaseFile().isFile() || snapshot.getBaseFile().length() != base.length())
                throw new IOException("Backup incomplete");
        }

        private void loadAccount() {
            IO.execute(() -> {
                try {
                    SyncAccount saved = SyncAccount.load(context);
                    long syncedAt = saved == null ? 0 : context.getSharedPreferences("sync_history", Context.MODE_PRIVATE)
                        .getLong(saved.historyKey(), 0);
                    MAIN.post(() -> {
                        account = saved;
                        accountLoaded = true;
                        lastSync = syncedAt;
                        readConflictCount();
                        scheduleBackground();
                        changed();
                        if ((owner != null && owner.resumed) || backgroundCompletion != null) requestSync();
                    });
                } catch (IOException | RuntimeException failure) {
                    MAIN.post(() -> {
                        accountLoaded = true;
                        accountFailure = "无法读取已保存的账号，请重新填写邮箱和应用密码。";
                        scheduleBackground();
                        changed();
                        finishBackground(false);
                    });
                }
            });
        }

        void configureSync(SyncAccount next, Consumer<Boolean> done) {
            if (accountSaving) return;
            accountSaving = true;
            accountFailure = null;
            changed();
            IO.execute(() -> {
                try {
                    SyncAccount.store(context, next);
                    long syncedAt = context.getSharedPreferences("sync_history", Context.MODE_PRIVATE)
                        .getLong(next.historyKey(), 0);
                    MAIN.post(() -> {
                        lastSync = syncedAt;
                        account = next;
                        accountSaving = false;
                        syncFailure = null;
                        readConflictCount();
                        scheduleBackground();
                        changed();
                        done.accept(true);
                        if (next.enabled) queueSync();
                        else {
                            syncRequested = false;
                            finishBackground(false);
                        }
                    });
                } catch (IOException | RuntimeException failure) {
                    MAIN.post(() -> {
                        accountSaving = false;
                        accountFailure = "无法保存加密的同步设置。";
                        changed();
                        done.accept(false);
                        pumpSync();
                    });
                }
            });
        }

        private void scheduleBackground() {
            try {
                backgroundScheduled = SyncJob.schedule(context, syncEnabled());
            } catch (RuntimeException failure) {
                backgroundScheduled = false;
            }
        }

        boolean syncEnabled() {
            return account != null && account.enabled;
        }

        String cloudSummary() {
            if (!accountLoaded) return "正在读取同步设置…";
            if (accountFailure != null) return "账号设置异常，点此查看";
            if (accountSaving) return "正在保存同步设置…";
            if (account == null) return "连接坚果云，同步电脑上的任务";
            if (!syncEnabled()) return "仅在本机保存 · 点此开启同步";
            if (syncRunning) return "正在与坚果云同步…";
            if (syncFailure != null) return "同步未完成 · 点此查看原因";
            if (conflicts > 0) return "有 " + conflicts + " 项冲突 · 请在电脑上处理";
            if (lastSync == 0 || syncRequested) return "等待与坚果云同步";
            return "坚果云 · 上次同步 " + DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                .format(new Date(lastSync));
        }

        String syncStatusText() {
            StringJoiner status = new StringJoiner("\n");
            if (accountFailure != null) status.add(accountFailure);
            if (accountSaving) status.add("正在保存同步设置…");
            if (!syncEnabled()) return status.add("同步未启用").toString();
            if (syncRunning) status.add("正在同步…");
            else if (syncFailure != null) status.add(syncFailure);
            if (data == null) status.add("等待读取本机任务");
            if (lastSync > 0) {
                status.add("上次成功同步 " + DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
                    .format(new Date(lastSync)));
            } else status.add("还没有成功同步记录");
            status.add("打开应用、回到前台或保存改动时检查更新。");
            if (!ReminderReceiver.enabled(context)) status.add("未开启手机提醒，后台不检查更新。");
            else if (backgroundScheduled) status.add("已开启手机提醒，系统会在后台检查更新。");
            else status.add("系统暂时无法安排后台检查，请打开应用同步。");
            if (conflictCount() > 0) {
                status.add("有 " + conflictCount() + " 项同步冲突，可在电脑上查看和处理。");
            }
            return status.toString();
        }

        int conflictCount() {
            return conflicts;
        }

        private JsonObject documentFor(SyncAccount selected) {
            return stateFor(selected, "document");
        }

        private JsonObject stateFor(SyncAccount selected, String key) {
            JsonObject accounts = accountsFor(selected);
            JsonElement entry = accounts == null ? null : accounts.get(selected.accountId);
            if (entry == null || !entry.isJsonObject()) return null;
            JsonElement value = entry.getAsJsonObject().get(key);
            return value != null && value.isJsonObject() ? value.getAsJsonObject() : null;
        }

        private JsonObject accountsFor(SyncAccount selected) {
            if (invalidSyncState || syncState == null || selected == null
                || !selected.device.equals(string(syncState, "device"))) return null;
            JsonElement value = syncState.get("accounts");
            return value != null && value.isJsonObject() ? value.getAsJsonObject() : null;
        }

        private void readConflictCount() {
            JsonObject document = documentFor(account);
            conflicts = 0;
            if (document == null || !document.has("records") || !document.get("records").isJsonObject()) return;
            for (Map.Entry<String, JsonElement> record : document.getAsJsonObject("records").entrySet()) {
                if (DriveSync.hasConflict(record.getKey(), record.getValue())) conflicts++;
            }
        }

        boolean prepareConflictExport() {
            JsonObject document = documentFor(account);
            if (conflictCount() == 0 || document == null) return false;
            JsonObject records = new JsonObject();
            for (Map.Entry<String, JsonElement> record : document.getAsJsonObject("records").entrySet()) {
                if (DriveSync.hasConflict(record.getKey(), record.getValue())) {
                    records.add(record.getKey(), record.getValue());
                }
            }
            conflictExport = new JsonObject();
            conflictExport.addProperty("version", 1);
            conflictExport.add("records", records);
            return true;
        }

        void requestBackgroundSync(Consumer<Boolean> completion) {
            backgroundCompletion = completion;
            if (accountLoaded) requestSync();
        }

        void cancelBackgroundSync(Consumer<Boolean> completion) {
            if (backgroundCompletion == completion) backgroundCompletion = null;
        }

        private void finishBackground(boolean retry) {
            Consumer<Boolean> completion = backgroundCompletion;
            if (completion != null) {
                MAIN.post(() -> {
                    if (backgroundCompletion != completion) return;
                    backgroundCompletion = null;
                    completion.accept(retry);
                });
            }
        }

        void requestSync() {
            if (!accountLoaded || accountSaving) return;
            if (!syncEnabled()) {
                finishBackground(false);
                return;
            }
            if (!syncRunning) queueSync();
        }

        private void queueSync() {
            if (!syncEnabled()) return;
            syncRequested = true;
            pumpSync();
        }

        void pumpSync() {
            if (syncRunning || !syncRequested || !syncEnabled() || accountSaving || !canApplySync()) return;
            if (data == null) {
                syncRequested = false;
                finishBackground(true);
                return;
            }
            TaskData start = data;
            SyncAccount selected = account;
            JsonObject baseline = stateFor(selected, "baseline");
            JsonObject document = documentFor(selected);
            JsonObject verifiedFiles = stateFor(selected, "verifiedFiles");
            boolean sameAccount = accountsFor(selected) != null
                && selected.accountId.equals(string(syncState, "activeAccount"));
            syncRunning = true;
            syncRequested = false;
            syncFailure = null;
            changed();
            NETWORK.execute(() -> {
                try {
                    if (networkAccount != selected) {
                        networkDrive = new DriveSync(selected.email, selected.password);
                        networkAccount = selected;
                    }
                    DriveSync drive = networkDrive;
                    DriveSync.Result result = drive.pull(start.snapshot(), baseline, document, selected.device,
                            sameAccount, verifiedFiles);
                    TaskData merged = TaskData.fromSnapshot(result.snapshot);
                    MAIN.post(() -> applySync(selected, drive, start, result, merged));
                } catch (IOException | RuntimeException failure) {
                    MAIN.post(() -> failSync(selected, failure));
                }
            });
        }

        private boolean canApplySync() {
            return operation == null && importCandidate == null && !exportPickerOpen
                && (owner == null || (!owner.capturing() && owner.profilePrompt == null
                    && (owner.board == null || !owner.board.interacting())));
        }

        private void applySync(SyncAccount selected, DriveSync drive, TaskData start,
                               DriveSync.Result result, TaskData merged) {
            if (account != selected || accountSaving || data != start || !canApplySync()) {
                syncRunning = false;
                changed();
                requestSync();
                return;
            }
            JsonObject entry = new JsonObject();
            entry.add("baseline", merged.snapshot());
            entry.add("document", result.document);
            entry.add("verifiedFiles", result.verifiedFiles);
            JsonObject accounts = new JsonObject();
            JsonObject previousAccounts = accountsFor(selected);
            if (previousAccounts != null) {
                for (Map.Entry<String, JsonElement> previous : previousAccounts.entrySet()) {
                    accounts.add(previous.getKey(), previous.getValue());
                }
            }
            accounts.add(selected.accountId, entry);
            JsonObject nextState = new JsonObject();
            nextState.addProperty("device", selected.device);
            nextState.addProperty("activeAccount", selected.accountId);
            nextState.add("accounts", accounts);
            boolean taskChanged = !DriveSync.equivalent(start.snapshot(), entry.get("baseline"));
            boolean stateChanged = invalidSyncState || !DriveSync.equivalent(nextState, syncState);
            if (taskChanged || stateChanged) {
                run("正在保存同步结果…", "无法保存同步结果，请检查可用存储空间。", () -> save(merged, nextState),
                    saved -> {
                        if (taskChanged) data = saved;
                        syncState = nextState;
                        invalidSyncState = false;
                        if (account == selected) conflicts = result.conflicts;
                        else readConflictCount();
                        publishSync(selected, drive, result);
                    }, () -> {
                        syncFailure = "无法保存同步结果，请检查可用存储空间。";
                        finishSync(true);
                    });
            } else {
                publishSync(selected, drive, result);
            }
        }

        private void publishSync(SyncAccount selected, DriveSync drive, DriveSync.Result result) {
            if (account != selected || accountSaving) {
                syncRunning = false;
                changed();
                requestSync();
                return;
            }
            if (!result.needsPublish) {
                synced(selected);
                return;
            }
            TaskData publishedData = data;
            JsonObject checkpoint = syncState;
            NETWORK.execute(() -> {
                try {
                    DriveSync.UploadReceipt receipt = drive.publish(selected.device, result.document);
                    MAIN.post(() -> rememberUpload(selected, publishedData, checkpoint, receipt));
                } catch (IOException | RuntimeException failure) {
                    MAIN.post(() -> failSync(selected, failure));
                }
            });
        }

        private void rememberUpload(SyncAccount selected, TaskData publishedData, JsonObject checkpoint,
                                    DriveSync.UploadReceipt receipt) {
            // The PUT may have overlapped an edit, import or account change. Never rewrite a
            // different snapshot just to save a cache hint. The next pull can verify it instead.
            if (receipt == null || account != selected || accountSaving || data != publishedData
                    || syncState != checkpoint || syncRequested || !canApplySync()) {
                synced(selected);
                return;
            }
            // Later edits use this same serial writer and therefore commit after this checkpoint.
            // Keep the UI editable and avoid re-running reminder delivery for a metadata-only save.
            IO.execute(() -> {
                try {
                    JsonObject updated = checkpoint.deepCopy();
                    JsonObject entry = updated.getAsJsonObject("accounts").getAsJsonObject(selected.accountId);
                    receipt.record(entry.getAsJsonObject("verifiedFiles"));
                    writeStored(publishedData, updated);
                    MAIN.post(() -> {
                        if (data == publishedData && syncState == checkpoint && operation == null) syncState = updated;
                        synced(selected);
                    });
                } catch (IOException | RuntimeException unavailable) {
                    // The task merge was already committed before publishing. Only the hint is optional.
                    MAIN.post(() -> synced(selected));
                }
            });
        }

        private void synced(SyncAccount selected) {
            if (account == selected) {
                lastSync = System.currentTimeMillis();
                context.getSharedPreferences("sync_history", Context.MODE_PRIVATE).edit()
                    .putLong(selected.historyKey(), lastSync).apply();
            }
            finishSync(false);
        }

        private void failSync(SyncAccount selected, Exception failure) {
            if (account == selected) {
                syncFailure = failure instanceof DriveSync.ServerException ? failure.getMessage()
                    : "同步未完成。请检查网络后重试，本机任务仍可使用。";
            }
            finishSync(!(failure instanceof DriveSync.ServerException)
                    || ((DriveSync.ServerException) failure).retryInBackground());
        }

        private void finishSync(boolean retry) {
            syncRunning = false;
            changed();
            if (!syncRequested) finishBackground(retry);
            pumpSync();
        }

        void change(Consumer<TaskData> change) {
            change(change, ignored -> {});
        }

        void change(Consumer<TaskData> change, Consumer<Boolean> done) {
            if (data == null || operation != null || importCandidate != null) {
                done.accept(false);
                return;
            }
            TaskData current = data;
            run("正在保存任务…", "无法保存任务。请检查可用存储空间后重试。", () -> {
                TaskData next = current.copy();
                change.accept(next);
                return save(next, invalidSyncState ? null : syncState);
            }, saved -> {
                data = saved;
                done.accept(true);
                queueSync();
            }, () -> done.accept(false));
        }

        void receiveDocument(int request, Uri uri) {
            pendingRequest = request;
            pendingUri = uri;
            dispatchDocument();
        }

        private void dispatchDocument() {
            if (pendingUri == null || operation != null) {
                return;
            }
            Uri uri = pendingUri;
            int request = pendingRequest;
            pendingUri = null;
            if (request == IMPORT && importCandidate == null) {
                boolean needsConfirmation = data == null || data.tasks.size() > 0;
                run("正在读取任务备份…", "无法导入。请选择有效的任务备份 ZIP 或 tasks.json。", () -> {
                    try (InputStream stream = context.getContentResolver().openInputStream(uri)) {
                        if (stream == null) {
                            throw new IOException("Document is unavailable");
                        }
                        return TaskData.read(stream);
                    }
                }, incoming -> {
                    if (needsConfirmation) {
                        importCandidate = incoming;
                    } else {
                        storeImport(incoming);
                    }
                });
            } else if (request == EXPORT && data != null) {
                TaskData snapshot = data;
                run("正在导出任务备份…", "无法导出。请检查目标位置是否可写。", () -> {
                    try (OutputStream stream = context.getContentResolver().openOutputStream(uri, "w")) {
                        if (stream == null) {
                            throw new IOException("Document is unavailable");
                        }
                        snapshot.write(stream);
                    }
                    return null;
                }, ignored -> feedback = "任务备份已导出。");
            } else if (request == EXPORT_CONFLICTS && conflictExport != null) {
                JsonObject export = conflictExport;
                conflictExport = null;
                run("正在导出冲突版本…", "无法导出。请检查目标位置是否可写。", () -> {
                    OutputStream stream = context.getContentResolver().openOutputStream(uri, "w");
                    if (stream == null) throw new IOException("Document is unavailable");
                    try (OutputStreamWriter writer = new OutputStreamWriter(stream, StandardCharsets.UTF_8)) {
                        writer.write(export.toString());
                    }
                    return null;
                }, ignored -> feedback = "冲突版本已导出。");
            }
        }

        void cancelImport() {
            importCandidate = null;
            if (data == null) {
                setFeedback(LOAD_FAILURE, true);
            } else {
                changed();
            }
            pumpSync();
        }

        void confirmImport() {
            TaskData incoming = importCandidate;
            importCandidate = null;
            if (incoming != null) {
                storeImport(incoming);
            }
        }

        private void storeImport(TaskData incoming) {
            run("正在保存导入的任务…", "无法保存导入的任务。请检查可用存储空间后重试。",
                () -> save(incoming, invalidSyncState ? null : syncState), saved -> {
                    data = saved;
                    feedback = "任务已导入。";
                    queueSync();
                });
        }

        private TaskData save(TaskData next, JsonObject state) throws IOException {
            writeStored(next, state);
            ReminderReceiver.update(context, next);
            return next;
        }

        private void writeStored(TaskData next, JsonObject state) throws IOException {
            FileOutputStream stream = storage.startWrite();
            try {
                next.writeStored(stream, state);
                stream.getFD().sync();
                storage.finishWrite(stream);
            } catch (IOException | RuntimeException failure) {
                storage.failWrite(stream);
                throw failure;
            }
            File base = storage.getBaseFile();
            if (!base.isFile() || new File(base.getPath() + ".new").exists()
                || new File(base.getPath() + ".bak").exists()) {
                throw new IOException("Task data was not committed");
            }
        }

        private <T> void run(String progress, String failureMessage, Read<T> work, Consumer<T> done) {
            run(progress, failureMessage, work, done, () -> {});
        }

        private <T> void run(String progress, String failureMessage, Read<T> work, Consumer<T> done,
                             Runnable onFailure) {
            operation = progress;
            feedback = null;
            error = false;
            changed();
            IO.execute(() -> {
                try {
                    T result = work.run();
                    MAIN.post(() -> {
                        operation = null;
                        done.accept(result);
                        changed();
                        dispatchDocument();
                        pumpSync();
                    });
                } catch (IOException | RuntimeException failure) {
                    MAIN.post(() -> {
                        operation = null;
                        setFeedback(failureMessage, true);
                        onFailure.run();
                        dispatchDocument();
                        pumpSync();
                    });
                }
            });
        }

        void setFeedback(String message, boolean failed) {
            feedback = message;
            error = failed;
            changed();
        }

        private void changed() {
            if (owner != null) {
                owner.render();
            }
        }
    }
}
