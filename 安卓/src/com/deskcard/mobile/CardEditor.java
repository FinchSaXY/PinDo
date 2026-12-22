package com.deskcard.mobile;

import android.app.AlertDialog;
import android.app.DatePickerDialog;
import android.app.Dialog;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.net.Uri;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;

import java.time.LocalDate;
import java.util.List;
import java.util.Locale;
import java.util.function.Consumer;

/** The desktop task editor, with nested drafts and touch targets sized for a phone. */
final class CardEditor {
    private static final int INK = 0xFF183C43, MUTED = 0xFF47686C, ACCENT = 0xFF21756F;
    private static final int SURFACE = 0xFFFAFEFD, SOFT = 0xFFD4EFEC, LINE = 0xFFAACFCB;
    private static final int ERROR = 0xFFA84F5E, MATCH = ViewGroup.LayoutParams.MATCH_PARENT;
    private static final int WRAP = ViewGroup.LayoutParams.WRAP_CONTENT;
    private static final int[] PRIORITY = {0xFFD9E6EF, 0xFFF6DBA4, 0xFFF8C4C9};
    private static final String[] TONES = {"#FBE4EA", "#FAEADB", "#FFF0CB", "#E2F2DF", "#E2F0FB", "#EEE5FB"};

    private final MainActivity owner;
    private final Consumer<Consumer<TaskData>> save;
    private final Runnable onClose;
    private final Page root;
    private Page active, awaitingImage;

    CardEditor(MainActivity owner, TaskData data, String taskId, String parentId, String categoryId,
            String filter, Consumer<Consumer<TaskData>> save, Runnable onClose) {
        this(owner, new CardDraft(data, taskId, parentId, categoryId, filter), save, onClose, null);
    }

    CardEditor(MainActivity owner, CardDraft draft, Consumer<Consumer<TaskData>> save,
            Runnable onClose, NoticeParser.Result result) {
        this.owner = owner;
        this.save = save;
        this.onClose = onClose;
        root = new Page(null, draft, result);
    }

    void show() { root.show(); }

    void dismiss() {
        awaitingImage = null;
        for (Page page = active; page != null; page = page.parent) page.dialog.dismiss();
    }

    void onImage(Uri uri) {
        Page page = awaitingImage;
        awaitingImage = null;
        if (page == null || page != active || uri == null || !"content".equals(uri.getScheme())) return;
        page.loading(true);
        CardImages.read(owner.getApplicationContext().getContentResolver(), uri, png -> {
            if (!page.dialog.isShowing()) return;
            page.loading(false);
            if (png == null) {
                Toast.makeText(owner, "图片读取失败，请选择其他图片", Toast.LENGTH_SHORT).show();
                return;
            }
            JsonObject attachment = new JsonObject();
            attachment.addProperty("Png", png);
            JsonObject item = page.draft.task();
            if (!item.has("CompletionImages") || !item.get("CompletionImages").isJsonArray())
                item.add("CompletionImages", new JsonArray());
            item.getAsJsonArray("CompletionImages").add(attachment);
            page.drawImages();
        });
    }

    private int dp(int size) { return Math.round(size * owner.getResources().getDisplayMetrics().density); }

    private static String str(JsonObject item, String field) {
        JsonElement value = item.get(field);
        return value != null && value.isJsonPrimitive() ? value.getAsString() : "";
    }

    private static int color(String hex) {
        return hex != null && hex.matches("#[0-9a-fA-F]{6}") ? Color.parseColor(hex) : SURFACE;
    }

    private static int ink(int background) {
        double luminance = Color.luminance(background);
        return luminance < 0.18 ? Color.WHITE : luminance < 0.23 ? Color.BLACK : INK;
    }

    private GradientDrawable shape(int fill, int stroke, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setCornerRadius(dp(radius));
        shape.setColor(fill);
        if (stroke != 0) shape.setStroke(dp(1), stroke);
        return shape;
    }

    private LinearLayout column() {
        LinearLayout panel = new LinearLayout(owner);
        panel.setOrientation(LinearLayout.VERTICAL);
        return panel;
    }

    private LinearLayout row() {
        LinearLayout row = new LinearLayout(owner);
        row.setGravity(Gravity.CENTER_VERTICAL);
        return row;
    }

    private LinearLayout.LayoutParams stretch() { return new LinearLayout.LayoutParams(0, WRAP, 1); }

    private TextView text(String label, int size, int fg, boolean bold) {
        TextView view = new TextView(owner);
        view.setText(label);
        view.setTextSize(size);
        view.setTextColor(fg);
        if (bold) view.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return view;
    }

    private TextView action(String label, int fill, int fg, Runnable click) {
        TextView view = text(label, 14, fg, true);
        view.setMinHeight(dp(40));
        view.setMinWidth(dp(42));
        view.setSingleLine();
        view.setEllipsize(TextUtils.TruncateAt.END);
        view.setGravity(Gravity.CENTER);
        view.setPadding(dp(8), dp(4), dp(8), dp(4));
        view.setFocusable(true);
        view.setOnClickListener(v -> click.run());
        decorate(view, fill, 0);
        return view;
    }

    private void decorate(View view, int fill, int stroke) {
        view.setBackground(new RippleDrawable(ColorStateList.valueOf(0x2D21756F),
                shape(fill, stroke, 9), shape(Color.WHITE, 0, 9)));
    }

    private EditText input(String label, String value, boolean singleLine) {
        EditText input = new EditText(owner);
        input.setContentDescription(label);
        input.setTextColor(INK);
        input.setHintTextColor(MUTED);
        input.setTextSize(singleLine ? 16 : 14);
        input.setInputType(InputType.TYPE_CLASS_TEXT | (singleLine
                ? InputType.TYPE_TEXT_FLAG_CAP_SENTENCES : InputType.TYPE_TEXT_FLAG_MULTI_LINE));
        input.setSingleLine(singleLine);
        input.setPadding(dp(10), dp(8), dp(10), dp(8));
        input.setGravity(Gravity.START | (singleLine ? Gravity.CENTER_VERTICAL : Gravity.TOP));
        input.setMinHeight(dp(singleLine ? 44 : 74));
        if (!singleLine) input.setMaxLines(6);
        input.setBackground(shape(SURFACE, LINE, 9));
        input.setText(value);
        return input;
    }

    private LinearLayout caption(LinearLayout panel, String label) {
        return caption(panel, text(label, 13, MUTED, true));
    }

    private LinearLayout caption(LinearLayout panel, TextView label) {
        LinearLayout header = row();
        header.setPadding(0, dp(7), 0, dp(3));
        header.setMinimumHeight(dp(34));
        header.addView(label, stretch());
        panel.addView(header);
        return header;
    }

    private void spaced(LinearLayout line, View item, boolean expand) {
        LinearLayout.LayoutParams params = expand ? stretch() : new LinearLayout.LayoutParams(WRAP, WRAP);
        if (line.getChildCount() > 0) params.leftMargin = dp(5);
        line.addView(item, params);
    }

    private HorizontalScrollView scrollX(LinearLayout line) {
        HorizontalScrollView scroll = new HorizontalScrollView(owner);
        scroll.setHorizontalScrollBarEnabled(false);
        scroll.addView(line);
        return scroll;
    }

    private final class Page {
        final Page parent;
        final CardDraft draft;
        final Dialog dialog = new Dialog(owner);
        final String kind;
        final EditText title, note;
        final EditText clock, place, source;
        final TextView reminder;
        final TextView categoryCaption = text("分类", 13, MUTED, true);
        final boolean capture;
        int lead;
        boolean remind, automatic, committed;
        final LinearLayout fields = column(), preview = column(), categories = column(), states = column();
        final LinearLayout priorities = row(), shortcuts = row(), children = column(), images = row();
        final TextView tone, date, photo, submit;
        Dialog popup;
        int priority;
        String due;
        boolean busy;

        Page(Page parent, CardDraft draft) {
            this(parent, draft, null);
        }

        Page(Page parent, CardDraft draft, NoticeParser.Result result) {
            this.parent = parent;
            this.draft = draft;
            capture = result != null;
            kind = draft.step ? "子任务" : "任务";
            dialog.requestWindowFeature(Window.FEATURE_NO_TITLE);
            LinearLayout panel = column();
            GradientDrawable gradient = new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                    new int[]{0xFFF0FBF9, 0xFFDFF5F4});
            gradient.setCornerRadius(dp(22));
            gradient.setStroke(dp(1), LINE);
            panel.setBackground(gradient);
            panel.setPadding(dp(17), dp(12), dp(17), dp(13));
            LinearLayout header = row();
            header.addView(text(capture ? "从文字添加" : (draft.added ? "添加" : "编辑") + kind, 22, INK, true), stretch());
            TextView close = action("×", Color.TRANSPARENT, INK, dialog::dismiss);
            close.setTextSize(23);
            close.setContentDescription("关闭");
            header.addView(close);
            panel.addView(header);

            ScrollView scroll = new ScrollView(owner);
            scroll.addView(fields);
            scroll.setVerticalScrollBarEnabled(false);
            panel.addView(scroll, new LinearLayout.LayoutParams(MATCH, WRAP, 1));
            JsonObject task = draft.task();
            if (capture && !result.warning.isEmpty())
                fields.addView(text(result.warning, 13, ERROR, false));
            priority = task.has("Priority") ? task.get("Priority").getAsInt() : 0;
            due = TaskData.dueDate(task);
            tone = action("卡片底色", SOFT, ACCENT, this::pickTone);
            tone.setTextSize(13);
            caption(fields, "名称").addView(tone);
            title = input("名称", str(task, "Title"), true);
            title.setHint("输入" + kind + "名称");
            title.setFilters(new InputFilter[]{new InputFilter.LengthFilter(Math.max(120, title.length()))});
            preview.setPadding(dp(6), dp(6), dp(6), dp(6));
            preview.addView(title);
            fields.addView(preview);
            LinearLayout choices = column();
            if (!capture) fields.addView(choices);

            if (!draft.step) {
                caption(choices, categoryCaption)
                        .addView(action("＋ 新分类", Color.TRANSPARENT, ACCENT, this::newCategory));
                choices.addView(categories);
            }
            caption(choices, "优先级");
            choices.addView(priorities);
            caption(choices, "状态");
            choices.addView(states);

            caption(fields, "到期日");
            LinearLayout dates = row();
            date = action("", SURFACE, INK, this::pickDate);
            decorate(date, SURFACE, LINE);
            dates.addView(date, stretch());
            spaced(dates, action("清除", SOFT, ACCENT, this::clearDate), false);
            fields.addView(dates);
            shortcuts.setPadding(0, dp(5), 0, 0);
            fields.addView(scrollX(shortcuts));

            caption(fields, "时刻与提醒（选填）");
            LinearLayout timing = row();
            clock = input("时刻", str(task, "DueTime"), true);
            clock.setHint("14:30");
            clock.setInputType(InputType.TYPE_CLASS_DATETIME | InputType.TYPE_DATETIME_VARIATION_TIME);
            clock.setFilters(new InputFilter[]{new InputFilter.LengthFilter(5)});
            timing.addView(clock, new LinearLayout.LayoutParams(dp(88), WRAP));
            automatic = draft.added && !capture;
            lead = NoticeDraft.lead(task);
            remind = clock.length() == 0 || NoticeDraft.enabled(task);
            reminder = action("", SOFT, ACCENT, this::chooseReminder);
            reminder.setContentDescription("提醒时间");
            reminder.setTextSize(13);
            showReminder();
            spaced(timing, reminder, true);
            fields.addView(timing);
            if (capture && !ReminderReceiver.enabled(owner)) {
                fields.addView(text("可在设置中开启手机提醒。电脑提醒仍按任务设置同步。", 12, MUTED, false));
            }
            caption(fields, "地点（选填）");
            place = input("地点", str(task, "Location"), true);
            place.setHint("会议室或线上会场");
            place.setFilters(new InputFilter[]{new InputFilter.LengthFilter(Math.max(256, place.length()))});
            fields.addView(place);
            if (capture) fields.addView(choices);
            if (capture && !result.evidence.isEmpty()) {
                TextView basis = text("识别依据",13, MUTED,true);
                basis.setPadding(0,dp(12),0,dp(4));
                fields.addView(basis);
                TextView excerpt = text(result.evidence,13,ACCENT,false);
                excerpt.setMaxLines(3);
                excerpt.setEllipsize(TextUtils.TruncateAt.END);
                fields.addView(excerpt);
            }
            if (capture || !str(task, "SourceText").isEmpty()) {
                caption(fields, "消息原文（可清空，开启同步后随任务同步）");
                source = input("消息原文", str(task, "SourceText"), false);
                source.setFilters(new InputFilter[]{new InputFilter.LengthFilter(Math.max(TextCapture.LIMIT, source.length()))});
                fields.addView(source);
            } else source = null;

            photo = action("＋ 图片", Color.TRANSPARENT, ACCENT, () -> {
                if (busy) return;
                if (owner.pickEditorImage()) awaitingImage = this;
                else Toast.makeText(owner, "无法打开系统图片选择器", Toast.LENGTH_SHORT).show();
            });
            caption(fields, "完成备注（选填）").addView(photo);
            note = input("完成备注", str(task, "CompletionNote"), false);
            note.setHint("记录进展或完成情况");
            fields.addView(note);
            fields.addView(scrollX(images));
            caption(fields, "子任务").addView(action("＋ 添加子任务", SOFT, ACCENT, () -> editChild(null)));
            fields.addView(children);

            LinearLayout footer = row();
            footer.setPadding(0, dp(12), 0, 0);
            if (!draft.added) footer.addView(action("删除", Color.TRANSPARENT, ERROR, this::confirmDelete));
            footer.addView(new View(owner), new LinearLayout.LayoutParams(0, 1, 0.4f));
            spaced(footer, action("取消", SURFACE, INK, dialog::dismiss), true);
            submit = action(draft.added ? "添加" : "保存", ACCENT, Color.WHITE, this::commit);
            spaced(footer, submit, true);
            panel.addView(footer);

            dialog.setContentView(panel);
            dialog.setCanceledOnTouchOutside(false);
            dialog.setOnDismissListener(ignored -> {
                if (popup != null) popup.dismiss();
                if (awaitingImage == this) awaitingImage = null;
                if (active == this) active = parent;
                if (parent == null) onClose.run();
            });
            Window window = dialog.getWindow();
            window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
            window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
                    | WindowManager.LayoutParams.SOFT_INPUT_STATE_HIDDEN);
        }

        void show() {
            active = this;
            int width = Math.min(dp(448), owner.getResources().getDisplayMetrics().widthPixels - dp(20));
            dialog.getWindow().setLayout(width, WRAP);
            dialog.show();
            drawControls();
            drawPriority();
            drawChildren();
            drawImages();
            setDate(due);
        }

        void editChild(String childId) {
            if (busy) return;
            new Page(this, new CardDraft(draft.board, childId, draft.id, null, "all")).show();
        }

        void drawControls() {
            Profiles profiles = draft.profiles();
            JsonObject item = draft.task();
            Profiles.Option category = profiles.category(item);
            Profiles.Option status = profiles.status(item);
            if (capture) categoryCaption.setText("分类（" + draft.categoryOrigin().label + "）");
            if (!draft.step) drawChoices(categories, profiles.categories(), category.id, draft::setCategory);
            JsonArray steps = TaskData.children(item);
            if (steps.size() == 0) {
                List<Profiles.Option> choices = profiles.statuses();
                if (choices.stream().noneMatch(option -> status.id.equals(option.id))) choices.add(0, status);
                drawChoices(states, choices, status.id, draft::setStatus);
            } else {
                int completed = 0;
                for (JsonElement child : steps) if (draft.board.isDone(child.getAsJsonObject())) completed++;
                TextView summary = text(status.name + "  ·  " + completed + "/" + steps.size() + " 个子任务完成",
                        14, ink(color(status.hex)), false);
                summary.setPadding(dp(12), dp(11), dp(12), dp(11));
                summary.setBackground(shape(color(status.hex), LINE, 9));
                states.removeAllViews();
                states.addView(summary);
            }
            String manual = str(item, "NameColor");
            int fill = color(manual.isEmpty() ? category.hex : manual);
            decorate(tone, fill, LINE);
            tone.setTextColor(ink(fill));
            preview.setBackground(shape(fill, LINE, 13));
            title.setBackground(shape(color(status.hex), LINE, 8));
            title.setTextColor(ink(color(status.hex)));
            title.setHintTextColor(ink(color(status.hex)));
        }

        void drawChoices(LinearLayout container, List<Profiles.Option> options, String selected, Consumer<String> change) {
            container.removeAllViews();
            LinearLayout line = row();
            int chars = 0;
            for (Profiles.Option option : options) chars += option.name.length();
            boolean compact = options.size() <= 4 && chars <= 12
                    && owner.getResources().getConfiguration().fontScale <= 1.15f;
            container.addView(compact ? line : scrollX(line));
            for (Profiles.Option option : options) {
                TextView button = choice(option.name, color(option.hex), option.id.equals(selected), () -> {
                    change.accept(option.id);
                    drawControls();
                });
                spaced(line, button, compact);
                if (!compact && option.id.equals(selected)) {
                    HorizontalScrollView scroll = (HorizontalScrollView) line.getParent();
                    scroll.post(() -> scroll.scrollTo(Math.max(0, button.getRight() - scroll.getWidth()), 0));
                }
            }
        }

        TextView choice(String label, int fill, boolean selected, Runnable click) {
            TextView chip = action(label, fill, ink(fill), click);
            chip.setTextSize(13);
            chip.setMinWidth(dp(56));
            chip.setSelected(selected);
            chip.setPadding(dp(5), 0, dp(5), 0);
            chip.setTypeface(Typeface.DEFAULT, selected ? Typeface.BOLD : Typeface.NORMAL);
            GradientDrawable background = shape(fill, LINE, 9);
            if (selected) background.setStroke(dp(2), ACCENT);
            chip.setBackground(new RippleDrawable(ColorStateList.valueOf(0x3321756F), background, shape(Color.WHITE, 0, 9)));
            return chip;
        }

        void drawPriority() {
            priorities.removeAllViews();
            String[] names = {"普通", "中等", "紧急"};
            for (int i = 0; i < 3; i++) {
                int index = i;
                spaced(priorities, choice(names[i], PRIORITY[i], priority == i, () -> {
                    priority = index;
                    drawPriority();
                }), true);
            }
        }

        void setDate(String value) {
            due = value;
            date.setText(value == null ? "选择日期" : value);
            date.setContentDescription(value == null ? "选择到期日" : "到期日 " + value);
            shortcuts.removeAllViews();
            String[] labels = {"今天", "明天", "2天后", "3天后", "5天后", "本月底"};
            int[] offset = {0, 1, 2, 3, 5, -1};
            LocalDate today = LocalDate.now();
            for (int i = 0; i < labels.length; ++i) {
                String day = (offset[i] < 0 ? today.withDayOfMonth(today.lengthOfMonth()) : today.plusDays(offset[i])).toString();
                TextView chip = action(labels[i], day.equals(value) ? ACCENT : SOFT,
                    day.equals(value) ? Color.WHITE : ACCENT, () -> setDate(day));
                chip.setTextSize(12);
                spaced(shortcuts, chip, false);
            }
        }

        void clearDate() {
            setDate(null);
            clock.setText("");
        }

        void showReminder() {
            reminder.setText(!remind ? "关闭提醒" : automatic ? "自动提醒" :
                    lead == 0 ? "到点提醒" : "提前 " + lead + " 分钟");
        }

        void chooseReminder() {
            String[] labels = {"关闭提醒", "到点提醒", "提前 5 分钟", "提前 10 分钟",
                "提前 15 分钟", "提前 30 分钟", "提前 60 分钟"};
            int[] values = {-1, 0, 5, 10, 15, 30, 60};
            popup = new AlertDialog.Builder(owner).setTitle("提醒时间").setItems(labels, (d,i) -> {
                automatic = false;
                remind = values[i] >= 0;
                if (remind) lead = values[i];
                showReminder();
            }).show();
        }

        void pickDate() {
            LocalDate selected = due == null ? LocalDate.now() : LocalDate.parse(due);
            popup = new DatePickerDialog(owner, (picker, year, month, day) -> setDate(
                    LocalDate.of(year, month + 1, day).toString()), selected.getYear(), selected.getMonthValue() - 1,
                    selected.getDayOfMonth());
            popup.show();
        }

        void newCategory() {
            colorDialog(true, null, input("分类名称", "", true));
        }

        void pickTone() {
            colorDialog(false, str(draft.task(), "NameColor"), null);
        }

        void colorDialog(boolean newCategory, String current, EditText name) {
            LinearLayout panel = column();
            panel.setPadding(dp(22), dp(12), dp(22), 0);
            if (name != null) {
                name.setHint("分类名称（最多 12 字）");
                name.setFilters(new InputFilter[]{new InputFilter.LengthFilter(12)});
                panel.addView(name);
            }
            caption(panel, newCategory ? "分类底色" : "卡片底色");
            EditText value = input("颜色值", current == null || current.isEmpty() ? TONES[4] : current, true);
            value.setHint("#RRGGBB");
            String[] labels = {"浅红", "浅橙", "浅黄", "浅绿", "浅蓝", "浅紫"};
            for (int i = 0; i < TONES.length; i += 3) {
                LinearLayout line = row();
                line.setPadding(0, 0, 0, dp(5));
                for (int index = i; index < i + 3; index++) {
                    String hex = TONES[index];
                    spaced(line, action(labels[index], color(hex), INK, () -> value.setText(hex)), true);
                }
                panel.addView(line);
            }
            caption(panel, "自定义颜色");
            panel.addView(value);
            AlertDialog.Builder builder = new AlertDialog.Builder(owner)
                    .setTitle(newCategory ? "新增分类" : "选择卡片底色")
                    .setView(panel).setNegativeButton("取消", null)
                    .setPositiveButton(newCategory ? "添加" : "应用", null);
            if (!newCategory) builder.setNeutralButton("按分类", (d, w) -> {
                draft.task().remove("NameColor");
                drawControls();
            });
            AlertDialog colors = builder.create();
            colors.setOnShowListener(d -> colors.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
                String hex = value.getText().toString().trim().toUpperCase(Locale.ROOT);
                if (!hex.startsWith("#")) hex = "#" + hex;
                if (!hex.matches("#[A-F0-9]{6}")) {
                    value.setError("请输入 #RRGGBB 格式的颜色");
                    return;
                }
                if (newCategory) {
                    try {
                        draft.setCategory(draft.profiles().addCategory(name.getText().toString(), hex).id);
                    } catch (IllegalArgumentException invalid) {
                        name.setError(invalid.getMessage());
                        name.requestFocus();
                        return;
                    }
                } else draft.task().addProperty("NameColor", hex);
                drawControls();
                colors.dismiss();
            }));
            popup = colors;
            popup.show();
        }

        void drawChildren() {
            children.removeAllViews();
            Profiles profiles = draft.profiles();
            for (JsonElement element : TaskData.children(draft.task())) {
                JsonObject child = element.getAsJsonObject();
                Profiles.Option status = profiles.status(child);
                LinearLayout line = row();
                line.setPadding(dp(10), dp(6), dp(10), dp(6));
                line.setMinimumHeight(dp(44));
                TextView label = text(str(child, "Title"), 14, INK, false);
                label.setMaxLines(2);
                label.setEllipsize(TextUtils.TruncateAt.END);
                line.addView(label, stretch());
                TextView tag = text(status.name, 12, ink(color(status.hex)), false);
                tag.setPadding(dp(7), dp(3), dp(7), dp(3));
                tag.setBackground(shape(color(status.hex), LINE, 6));
                tag.setMaxWidth(dp(102));
                tag.setSingleLine();
                tag.setEllipsize(TextUtils.TruncateAt.END);
                spaced(line, tag, false);
                line.setOnClickListener(v -> editChild(str(child, "Id")));
                line.setFocusable(true);
                line.setContentDescription("编辑子任务 " + label.getText() + " " + status.name);
                decorate(line, SURFACE, LINE);
                LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(MATCH, WRAP);
                params.topMargin = dp(4);
                children.addView(line, params);
            }
        }

        void drawImages() {
            images.removeAllViews();
            JsonObject item = draft.task();
            if (!item.has("CompletionImages") || !item.get("CompletionImages").isJsonArray()) return;
            JsonArray attachments = item.getAsJsonArray("CompletionImages");
            for (int i = 0; i < attachments.size(); ++i) {
                int index = i;
                JsonElement value = attachments.get(i);
                String png = value.isJsonObject() ? str(value.getAsJsonObject(), "Png") : "";
                FrameLayout tile = new FrameLayout(owner);
                tile.setBackground(shape(SURFACE, LINE, 8));
                ImageView image = new ImageView(owner);
                image.setContentDescription("查看完成备注图片 " + (index + 1));
                tile.addView(image, new FrameLayout.LayoutParams(MATCH, MATCH));
                image.setOnClickListener(v -> viewImage(png));
                TextView remove = action("×", SURFACE, ERROR, () -> {
                    JsonArray list = draft.task().getAsJsonArray("CompletionImages");
                    list.remove(index);
                    if (list.size() == 0) draft.task().remove("CompletionImages");
                    drawImages();
                });
                remove.setContentDescription("移除图片 " + (index + 1));
                tile.addView(remove, new FrameLayout.LayoutParams(dp(36), dp(36), Gravity.TOP | Gravity.END));
                LinearLayout.LayoutParams layout = new LinearLayout.LayoutParams(dp(132), dp(88));
                layout.setMargins(0, dp(5), dp(6), 0);
                images.addView(tile, layout);
                CardImages.preview(png, 360, bitmap -> {
                    if (!dialog.isShowing() || tile.getParent() != images) return;
                    if (bitmap != null) image.setImageBitmap(bitmap);
                    else tile.addView(text("无法预览", 12, MUTED, false), new FrameLayout.LayoutParams(WRAP, WRAP, Gravity.CENTER));
                });
            }
        }

        void viewImage(String png) {
            ImageView enlarged = new ImageView(owner);
            enlarged.setAdjustViewBounds(true);
            enlarged.setContentDescription("完成备注图片");
            AlertDialog viewer = new AlertDialog.Builder(owner).setView(enlarged).setPositiveButton("关闭", null).create();
            popup = viewer;
            viewer.show();
            CardImages.preview(png, 1920, bitmap -> {
                if (!viewer.isShowing()) return;
                if (bitmap != null) enlarged.setImageBitmap(bitmap);
                else viewer.setMessage("图片无法预览");
            });
        }

        void loading(boolean loading) {
            busy = loading;
            photo.setEnabled(!busy);
            submit.setEnabled(!busy);
            photo.setText(busy ? "读取图片…" : "＋ 图片");
            submit.setAlpha(busy ? 0.5f : 1f);
        }

        void confirmDelete() {
            if (busy) return;
            String message = "删除「" + str(draft.task(), "Title") + "」？";
            if (TaskData.children(draft.task()).size() > 0) message += "\n下属的子任务也会一起删除。";
            popup = new AlertDialog.Builder(owner).setTitle("删除" + kind).setMessage(message)
                .setNegativeButton("取消", null)
                .setPositiveButton("确认删除", (d, w) -> { draft.remove(); accept(); })
                .show();
        }

        void commit() {
            if (busy || committed) return;
            if (title.getText().toString().trim().isEmpty()) {
                title.setError("请输入名称");
                title.requestFocus();
                return;
            }
            try {
                String titleText = title.getText().toString();
                String original = source == null ? "" : source.getText().toString();
                NoticeDraft.apply(draft.task(), due, clock.getText().toString(), place.getText().toString(),
                        original, remind, automatic ? NoticeParser.defaultLead(titleText) : lead);
                draft.finish(titleText, due, priority, note.getText().toString());
                if (capture && draft.alreadyCaptured(original)) {
                    popup = new AlertDialog.Builder(owner).setTitle("已有相同通知")
                        .setMessage("清单中有一条原文相同的未完成任务。还要再添加一条吗？")
                        .setNegativeButton("取消", null)
                        .setPositiveButton("仍然添加", (d,i) -> accept()).show();
                    return;
                }
                accept();
            } catch (IllegalArgumentException error) {
                Toast.makeText(owner, error.getMessage(), Toast.LENGTH_SHORT).show();
            }
        }

        void accept() {
            if (committed) return;
            committed = true;
            submit.setEnabled(false);
            if (parent == null) {
                save.accept(draft::commit);
            } else {
                draft.commit(parent.draft.board);
                parent.drawControls();
                parent.drawChildren();
            }
            dialog.dismiss();
        }
    }
}
