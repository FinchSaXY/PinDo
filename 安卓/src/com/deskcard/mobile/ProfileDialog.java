package com.deskcard.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.text.Editable;
import android.text.InputFilter;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;

import java.util.List;
import java.util.function.Consumer;

/** A settings session owns its draft, including changes of task state triggered by editing a profile. */
final class ProfileDialog {
    private static final int FILL = 0xfff1fbfa, INK = 0xff183c43, MUTED = 0xff47686c;
    private static final int ACCENT = 0xff21756f, PALE = 0xffdbf2ef, OUTLINE = 0xffbadbd7;
    private static final int RED = 0xff9a3949, BLUSH = 0xfffbe9eb;
    private static final int WRAP = ViewGroup.LayoutParams.WRAP_CONTENT;
    private static final int FULL = ViewGroup.LayoutParams.MATCH_PARENT;
    private static final String[] KINDS = {"待开始", "进行中", "已完成", "等待"};
    private static final String[] SWATCHES = {
        "#FAEADB", "#FAE5BC", "#FCF1C9", "#CDE9D9", "#D4EFEC", "#BCE7E1",
        "#E2F0FB", "#D0E5FB", "#EEE5FB", "#F6DFEE", "#F8C4C9", "#E7EDF1"
    };

    private final Activity owner;
    private final boolean categories;
    private final String noun;
    private final TaskData original;
    private final TaskData draft;
    private final Profiles profiles;
    private final Consumer<Consumer<TaskData>> save;
    private final LinearLayout list;
    private boolean changed;

    private ProfileDialog(Activity owner, TaskData data, boolean categories, Consumer<Consumer<TaskData>> save) {
        this.owner = owner;
        this.categories = categories;
        this.noun = categories ? "分类" : "状态";
        this.original = data;
        this.draft = data.copy();
        this.profiles = new Profiles(draft);
        this.save = save;
        this.list = panel(true);
    }

    static AlertDialog show(Activity owner, TaskData data, boolean categories, Consumer<Consumer<TaskData>> save) {
        return new ProfileDialog(owner, data, categories, save).show();
    }

    private AlertDialog show() {
        String title = categories ? "分类设置" : "状态管理";
        LinearLayout body = body(title);
        AlertDialog window = dialog(body, title);
        Button add = button("＋ 新增" + noun, PALE, ACCENT);
        add.setOnClickListener(v -> edit(null));
        body.addView(add, new LinearLayout.LayoutParams(FULL, WRAP));
        TextView hint = text(categories ? "点分类修改名称和卡片底色，箭头调整顺序。"
            : "点状态修改名称和标题底色，内置状态的基础进度固定。", 12, MUTED);
        hint.setPadding(0, dp(10), 0, dp(4));
        body.addView(hint);
        ScrollView scroll = new ScrollView(owner);
        scroll.addView(list);
        body.addView(scroll, new LinearLayout.LayoutParams(FULL, WRAP, 1));
        render();
        actions(body, window, "保存", () -> {
            if (changed) save.accept(this::commit);
            window.dismiss();
        });
        window.show();
        return window;
    }

    private void commit(TaskData target) {
        if (!original.tasks.equals(target.tasks) || !original.colors.equals(target.colors)
                || !original.statuses.equals(target.statuses)) {
            throw new IllegalStateException("任务列表已更新，请重新打开设置。");
        }
        for (int i = target.tasks.size() - 1; i >= 0; i--) target.tasks.remove(i);
        target.tasks.addAll(draft.tasks);
        target.colors.entrySet().clear();
        draft.colors.entrySet().forEach(item -> target.colors.add(item.getKey(), item.getValue()));
        target.statuses.entrySet().clear();
        draft.statuses.entrySet().forEach(item -> target.statuses.add(item.getKey(), item.getValue()));
    }

    private void render() {
        list.removeAllViews();
        List<Profiles.Option> options = categories ? profiles.categories() : profiles.statuses();
        if (options.isEmpty()) list.addView(text("暂无" + noun, 14, MUTED));
        for (int i = 0; i < options.size(); i++) {
            Profiles.Option option = options.get(i);
            LinearLayout row = panel(false);
            row.setBackground(shape(Color.WHITE, OUTLINE, 11));
            row.setPadding(dp(7), dp(4), dp(4), dp(4));
            LinearLayout.LayoutParams slot = new LinearLayout.LayoutParams(FULL, WRAP);
            slot.topMargin = dp(6);
            list.addView(row, slot);

            LinearLayout info = panel(true);
            info.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
            info.setMinimumHeight(dp(46));
            info.setFocusable(true);
            info.setOnClickListener(v -> edit(option));
            info.setContentDescription("编辑" + noun + " " + option.name);
            int fill = Color.parseColor(option.hex);
            TextView name = text(option.name, 15, ink(fill));
            name.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
            name.setPadding(dp(8), dp(3), dp(8), dp(3));
            name.setBackground(shape(fill, OUTLINE, 6));
            info.addView(name);
            String caption = categories ? profiles.categoryCount(option.id) + " 项任务" : "基础进度  " + KINDS[option.kind];
            info.addView(text(caption, 12, MUTED));
            row.addView(info, weighted());
            if (categories || option.custom) {
                for (int direction : new int[]{-1, 1}) {
                    int dest = i + direction;
                    Button arrow = button(direction < 0 ? "↑" : "↓", Color.WHITE, ACCENT);
                    arrow.setContentDescription((direction < 0 ? "上移" : "下移") + option.name);
                    arrow.setEnabled(dest >= 0 && dest < options.size() && (categories || options.get(dest).custom));
                    arrow.setAlpha(arrow.isEnabled() ? 1f : .25f);
                    arrow.setOnClickListener(v -> {
                        profiles.move(categories, option.id, direction);
                        changed = true;
                        render();
                    });
                    row.addView(arrow, new LinearLayout.LayoutParams(dp(38), dp(44)));
                }
            }
            Button edit = button("编辑", PALE, ACCENT);
            edit.setOnClickListener(v -> edit(option));
            edit.setContentDescription("编辑" + noun + " " + option.name);
            row.addView(edit, new LinearLayout.LayoutParams(dp(51), WRAP));
        }
    }

    private void edit(Profiles.Option option) {
        boolean adding = option == null;
        String title = (adding ? "新增" : "编辑") + noun;
        LinearLayout body = body(title);
        AlertDialog editor = dialog(body, title);
        ScrollView scroll = new ScrollView(owner);
        LinearLayout form = panel(true);
        scroll.addView(form);
        body.addView(scroll, new LinearLayout.LayoutParams(FULL, WRAP, 1));
        EditText name = input(form, noun + "名称", adding ? "" : option.name, 12);
        Spinner progress = new Spinner(owner);
        if (!categories) {
            progress.setContentDescription("基础进度");
            form.addView(text("基础进度", 13, MUTED));
            ArrayAdapter<String> choices = new ArrayAdapter<>(owner, android.R.layout.simple_spinner_item, KINDS);
            choices.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
            progress.setAdapter(choices);
            progress.setSelection(adding ? 1 : option.kind);
            progress.setEnabled(adding || option.custom);
            form.addView(progress, new LinearLayout.LayoutParams(FULL, dp(46)));
        }
        EditText hex = input(form, categories ? "卡片底色" : "名称文字底色",
            adding ? (categories ? "#E2F0FB" : "#D0E5FB") : option.hex, 7);
        hex.setHint("#RRGGBB");
        for (int n = 0; n < SWATCHES.length; n += 6) {
            LinearLayout swatches = panel(false);
            form.addView(swatches);
            for (int j = n; j < n + 6; j++) {
                String value = SWATCHES[j];
                Button swatch = button("", Color.parseColor(value), INK);
                swatch.setContentDescription("选择颜色 " + value);
                swatch.setBackground(shape(Color.parseColor(value), OUTLINE, 7));
                swatch.setOnClickListener(v -> hex.setText(value));
                LinearLayout.LayoutParams slot = new LinearLayout.LayoutParams(0, dp(37), 1);
                slot.setMargins(dp(2), dp(3), dp(2), dp(3));
                swatches.addView(swatch, slot);
            }
        }
        TextView preview = text("", 15, INK);
        preview.setPadding(dp(10), dp(6), dp(10), dp(6));
        preview.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        LinearLayout.LayoutParams previewSlot = new LinearLayout.LayoutParams(WRAP, WRAP);
        previewSlot.setMargins(0, dp(10), 0, dp(8));
        form.addView(preview, previewSlot);
        TextWatcher watcher = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence text, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence text, int start, int before, int count) { }
            @Override public void afterTextChanged(Editable text) {
                String label = name.getText().toString().trim();
                String code = hex.getText().toString().trim();
                int color = code.matches("#[0-9a-fA-F]{6}") ? Color.parseColor(code) : Color.WHITE;
                preview.setText(label.isEmpty() ? noun + "预览" : label);
                preview.setTextColor(ink(color));
                preview.setBackground(shape(color, OUTLINE, 7));
            }
        };
        watcher.afterTextChanged(name.getText());
        name.addTextChangedListener(watcher);
        hex.addTextChangedListener(watcher);
        if (!adding) {
            Button delete = button("删除" + noun, BLUSH, RED);
            delete.setOnClickListener(v -> confirmRemove(editor, option));
            form.addView(delete);
        }
        actions(body, editor, "确定", () -> {
            String label = name.getText().toString().trim();
            String code = hex.getText().toString().trim();
            if (!code.matches("#[0-9a-fA-F]{6}")) {
                hex.setError("请填写 #RRGGBB 格式的颜色。");
                hex.requestFocus();
                return;
            }
            try {
                int kind = categories ? 1 : progress.getSelectedItemPosition();
                if (!adding) profiles.update(categories, option.id, label, code, kind);
                else if (categories) profiles.addCategory(label, code);
                else profiles.addStatus(label, code, kind);
                changed = true;
                render();
                editor.dismiss();
            } catch (IllegalArgumentException error) {
                name.setError(error.getMessage());
                name.requestFocus();
            }
        });
        showChild(list, editor);
    }

    private void confirmRemove(AlertDialog editor, Profiles.Option option) {
        String message = categories
            ? "保存设置后，这个分类及其中的 " + profiles.categoryCount(option.id)
                + " 项任务和所有子任务都会删除。开启同步后，其他设备也会同步删除。"
            : "保存设置后，任务和子任务将保留，使用对应的基础进度。";
        AlertDialog confirm = new AlertDialog.Builder(owner).setTitle("删除「" + option.name + "」？")
            .setMessage(message).setNegativeButton("取消", null)
            .setPositiveButton("确认删除", (d, which) -> {
                profiles.remove(categories, option.id);
                changed = true;
                render();
                editor.dismiss();
            }).create();
        showChild(editor.getWindow().getDecorView(), confirm);
    }

    // A rotation or Activity destruction can close the settings window while a child is open.
    private static void showChild(View parent, AlertDialog child) {
        View.OnAttachStateChangeListener observer = new View.OnAttachStateChangeListener() {
            @Override public void onViewAttachedToWindow(View view) { }
            @Override public void onViewDetachedFromWindow(View view) { child.dismiss(); }
        };
        parent.addOnAttachStateChangeListener(observer);
        child.setOnDismissListener(d -> parent.removeOnAttachStateChangeListener(observer));
        child.show();
    }

    private int dp(int value) {
        return Math.round(owner.getResources().getDisplayMetrics().density * value);
    }

    private LinearLayout.LayoutParams weighted() {
        return new LinearLayout.LayoutParams(0, WRAP, 1);
    }

    private LinearLayout panel(boolean vertical) {
        LinearLayout panel = new LinearLayout(owner);
        panel.setOrientation(vertical ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);
        if (!vertical) panel.setGravity(Gravity.CENTER_VERTICAL);
        return panel;
    }

    private LinearLayout body(String title) {
        LinearLayout body = panel(true);
        body.setPadding(dp(18), dp(18), dp(18), dp(15));
        body.setBackground(shape(FILL, OUTLINE, 18));
        TextView heading = text(title, 19, INK);
        heading.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        heading.setPadding(0, 0, 0, dp(13));
        body.addView(heading);
        return body;
    }

    private AlertDialog dialog(LinearLayout body, String title) {
        AlertDialog dialog = new AlertDialog.Builder(owner).setView(body).create();
        dialog.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        dialog.getWindow().setTitle(title);
        return dialog;
    }

    private void actions(LinearLayout body, AlertDialog dialog, String accept, Runnable commit) {
        LinearLayout actions = panel(false);
        actions.setPadding(0, dp(14), 0, 0);
        Button cancel = button("取消", PALE, ACCENT);
        cancel.setOnClickListener(v -> dialog.dismiss());
        actions.addView(cancel, weighted());
        actions.addView(new View(owner), new LinearLayout.LayoutParams(dp(10), 0));
        Button confirm = button(accept, ACCENT, Color.WHITE);
        confirm.setOnClickListener(v -> commit.run());
        actions.addView(confirm, weighted());
        body.addView(actions);
    }

    private EditText input(LinearLayout parent, String field, String value, int length) {
        parent.addView(text(field, 13, MUTED));
        EditText input = new EditText(owner);
        input.setContentDescription(field);
        input.setTextColor(INK);
        input.setSingleLine();
        input.setTextSize(16);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(length)});
        input.setBackgroundTintList(ColorStateList.valueOf(ACCENT));
        input.setText(value);
        input.setSelectAllOnFocus(true);
        parent.addView(input, new LinearLayout.LayoutParams(FULL, dp(47)));
        return input;
    }

    private TextView text(String label, int size, int color) {
        TextView text = new TextView(owner);
        text.setText(label);
        text.setTextSize(size);
        text.setTextColor(color);
        return text;
    }

    private GradientDrawable shape(int color, int border, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setCornerRadius(dp(radius));
        shape.setColor(color);
        shape.setStroke(dp(1), border);
        return shape;
    }

    private Button button(String title, int fill, int foreground) {
        Button button = new Button(owner);
        button.setText(title);
        button.setTextSize(14);
        button.setTextColor(foreground);
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setMinimumHeight(dp(42));
        button.setMinHeight(dp(42));
        button.setPadding(dp(5), dp(3), dp(5), dp(3));
        button.setStateListAnimator(null);
        button.setBackground(new RippleDrawable(ColorStateList.valueOf(0x2821756f),
            shape(fill, fill, 9), shape(Color.WHITE, Color.WHITE, 9)));
        return button;
    }

    private static int ink(int color) {
        return Color.luminance(color) < .18 ? Color.WHITE : INK;
    }
}
