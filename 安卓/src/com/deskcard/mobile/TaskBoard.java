package com.deskcard.mobile;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.res.Resources;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.text.InputFilter;
import android.text.TextUtils;
import android.view.DragEvent;
import android.view.Gravity;
import android.view.View;
import android.util.TypedValue;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.PopupMenu;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.time.LocalDate;
import java.time.format.DateTimeFormatter;
import java.time.temporal.ChronoUnit;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Objects;

import static com.deskcard.mobile.TaskData.array;
import static com.deskcard.mobile.TaskData.children;
import static com.deskcard.mobile.TaskData.integer;
import static com.deskcard.mobile.TaskData.string;

/** A mobile rendering of the desktop board. The task model and cloud session are owned by the activity. */
final class TaskBoard extends BoardViews {
    private static final String QUICK_ADD = "粘贴/快速添加";
    private static final String[] PRIORITIES = {"普通","中等","紧急"};
    private static final int[] PRIORITY_COLORS = {0xffd9e6ef,0xfff6dba4,0xfff8c4c9};
    private static final String[] PALETTE = {"#D5EFF1","#DDEADB","#E0E8FB","#EBDFF6","#FBE6D6","#FAE1E5","#E5E9EE"};
    private static final String[] COLORS = {"薄荷青","鼠尾草绿","晴空蓝","淡藤紫","杏仁橙","樱花粉","雾灰"};
    private static final DateTimeFormatter DATE = DateTimeFormatter.ofPattern("M月d日 · EEEE",Locale.CHINA);
    private static final DateTimeFormatter SHORT = DateTimeFormatter.ofPattern("M月d日",Locale.CHINA);

    private final TextView title, date, cloud, count, sync, settings, background, feedback, retry;
    private final LinearLayout content;
    private final ScrollView scroll;
    private TextView add;
    private TaskData data;
    private Profiles profiles;
    private BoardModel model;
    private boolean ready, allCategories = true;
    private String category, filter = "all";
    private LocalDate today = LocalDate.now();
    private List<String> pins = new ArrayList<>();
    private AlertDialog modal;
    private PopupMenu popup;
    private BoardModel.Row moving;
    private boolean disposed;

    TaskBoard(MainActivity owner) {
        super(owner);
        setPadding(dp(12),dp(11),dp(12),dp(5));
        setClipToOutline(true);
        background(PALETTE[0]);
        LinearLayout header = line();
        View logo = boardLogo();
        logo.setContentDescription("PinDo");
        header.addView(logo, margins(dp(40),dp(40),0,0,0,9,0));
        LinearLayout heading = stack();
        title = label("桌面任务",22,INK,true);
        title.setSingleLine(true);
        title.setAutoSizeTextTypeUniformWithConfiguration(16,22,1,TypedValue.COMPLEX_UNIT_SP);
        title.setEllipsize(TextUtils.TruncateAt.END);
        title.setTooltipText("点击修改看板名称");
        date = label(today.format(DATE),12,MUTED,false);
        date.setSingleLine(true);
        date.setAutoSizeTextTypeUniformWithConfiguration(10,12,1,TypedValue.COMPLEX_UNIT_SP);
        heading.addView(title);
        heading.addView(date,margins(WRAP,WRAP,0,0,3,0,0));
        heading.setOnClickListener(v -> rename());
        header.addView(heading,flex());
        background = pill("Pin",12,GREEN,0xffc4e6e1,33,7,true);
        background.setMinWidth(dp(38));
        background.setContentDescription("Pin，看板背景颜色与电脑透明度");
        background.setTooltipText("设置看板颜色和电脑背景透明度");
        background.setOnClickListener(v -> appearance());
        settings = pill("设置",12,GREEN,PAPER,33,7,true);
        settings.setOnClickListener(this::settingsMenu);
        sync = pill("同步",12,GREEN,0,33,6,true);
        sync.setOnClickListener(v -> owner.showSyncSettings());
        header.addView(background,margins(WRAP,WRAP,0,3,0,4,0));
        header.addView(settings);
        header.addView(sync,margins(WRAP,WRAP,0,2,0,0,0));
        addView(header,margins(MATCH,WRAP,0,0,2,0,11));

        feedback = label("",13,MUTED,false);
        addView(feedback,margins(MATCH,WRAP,0,4,0,4,5));
        retry = pill("重试读取",13,WHITE,GREEN,36,14,true);
        retry.setOnClickListener(v -> owner.retryRead());
        addView(retry,margins(WRAP,WRAP,0,0,0,0,5));

        scroll = new ScrollView(owner);
        scroll.setVerticalScrollBarEnabled(false);
        scroll.setFillViewport(true);
        content = stack();
        scroll.addView(content,new ScrollView.LayoutParams(MATCH,WRAP));
        addView(scroll,new LayoutParams(MATCH,0,1));
        LinearLayout footer = line();
        cloud = label("",11,MUTED,false);
        cloud.setMaxLines(2);
        cloud.setEllipsize(TextUtils.TruncateAt.END);
        cloud.setMinHeight(dp(38));
        cloud.setOnClickListener(v -> owner.showSyncSettings());
        footer.addView(cloud,flex());
        TextView paste = pill(QUICK_ADD,12,GREEN,PAPER,40,8,true);
        paste.setAutoSizeTextTypeUniformWithConfiguration(10,12,1,TypedValue.COMPLEX_UNIT_SP);
        paste.setOnClickListener(v -> {
            if (ready) owner.pasteTask();
            else toast("请等看板加载完成后再添加");
        });
        paste.setOnLongClickListener(v -> {
            if (ready) owner.quickTask();
            else toast("请等看板加载完成后再添加");
            return true;
        });
        footer.addView(paste,margins(WRAP,WRAP,0,5,0,0,0));
        setOnDragListener((v,event) -> {
            if (disposed || event.getLocalState() != null) return false;
            switch (event.getAction()) {
                case DragEvent.ACTION_DRAG_STARTED:
                    // Rejecting STARTED would also lose DROP if loading finishes mid-drag.
                    return TextCapture.accepts(event.getClipDescription());
                case DragEvent.ACTION_DRAG_ENTERED:
                case DragEvent.ACTION_DRAG_LOCATION:
                    String hint = ready ? "松开识别" : "请稍候…";
                    if (!hint.contentEquals(paste.getText())) paste.setText(hint);
                    return true;
                case DragEvent.ACTION_DROP:
                    if (!ready) {
                        toast("请等看板加载完成后再拖入");
                        return false;
                    }
                    return owner.receiveText(TextCapture.clip(event.getClipData()));
                case DragEvent.ACTION_DRAG_EXITED:
                case DragEvent.ACTION_DRAG_ENDED:
                    paste.setText(QUICK_ADD);
                    return true;
                default:
                    return true;
            }
        });
        count = label("",12,MUTED,false);
        footer.addView(count,margins(WRAP,WRAP,0,8,0,0,0));
        addView(footer,margins(MATCH,WRAP,0,3,0,3,0));
    }

    private View boardLogo() {
        // This app compiles without a generated R class. Resource-free test
        // contexts can still open the board with the native checklist glyph.
        int id = getResources().getIdentifier("pindo_board", "drawable", owner.getPackageName());
        if (id != 0) {
            try {
                Drawable icon = owner.getDrawable(id);
                if (icon != null) {
                    ImageView logo = new ImageView(owner);
                    logo.setImageDrawable(icon);
                    return logo;
                }
            } catch (Resources.NotFoundException unavailable) {
                // The board remains usable even when the logo cannot be decoded.
            }
        }
        Mark fallback = new Mark("logo",GREEN);
        fallback.setBackground(rounded(TINT,12,0xffa4d5cf));
        return fallback;
    }

    private void background(String hex) {
        int end = color(hex,0xffd5eff1);
        int start = end == 0xffd5eff1 ? 0xfff1fbfa : mix(end,WHITE,2f/3);
        GradientDrawable gradient = new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                new int[]{start,end});
        gradient.setCornerRadius(dp(23));
        gradient.setStroke(Math.max(1,dp(1)),0xff9ecac8);
        setBackground(gradient);
    }

    void refreshDate() {
        if (!today.equals(LocalDate.now())) {
            today = LocalDate.now();
            date.setText(today.format(DATE));
            rebuild(false);
        }
    }

    void update(TaskData current, boolean idle, boolean connected, String cloudText,
                boolean warning, String message, boolean failed) {
        ready = idle && current != null;
        background.setEnabled(ready);
        sync.setEnabled(connected);
        settings.setEnabled(idle);
        cloud.setEnabled(connected);
        cloud.setText(cloudText);
        cloud.setTextColor(warning ? RED : MUTED);
        dot(cloud,warning ? 0xffbc5e39 : 0xff2f7255);
        sync.setTextColor(warning ? RED : GREEN);
        // Local commits are quick. Keep the board stationary instead of flashing progress rows.
        feedback.setVisibility(message != null && (idle || current == null || failed) ? VISIBLE : GONE);
        feedback.setText(message);
        feedback.setTextColor(failed ? RED : MUTED);
        retry.setVisibility(current == null && idle ? VISIBLE : GONE);
        if (current != data) {
            data = current;
            if (data != null) {
                List<String> nextPins = BoardModel.pinned(data);
                if (!pins.equals(nextPins)) {
                    pins = nextPins;
                    if (pins.contains(category)) category = null;
                    allCategories = pins.isEmpty() && category == null;
                }
                String name = string(data.colors,"BoardTitle");
                title.setText(name == null || name.trim().isEmpty() ? "桌面任务" : name);
                background(string(data.colors,"BoardColor"));
                profiles = new Profiles(data);
                if (category != null && profiles.categories().stream().noneMatch(c -> category.equals(c.id))) {
                    category = null;
                    allCategories = pins.isEmpty();
                }
            }
            rebuild(false);
        }
        if (add != null) add.setEnabled(ready);
    }

    private void rebuild(boolean reset) {
        content.removeAllViews();
        if (data == null) return;
        model = new BoardModel(data,filter,category,allCategories);
        if (model.tabs().stream().noneMatch(t -> filter.equals(t.filter))) filter = "all";
        count.setText("已完成  " + model.completed() + " / " + model.total());
        Wrap tabs = new Wrap(owner,dp(2));
        tabs.setBackground(rounded(0xadd8edea,12,LINE));
        tabs.setPadding(dp(5),dp(5),dp(5),dp(5));
        for (BoardModel.Tab tab : model.tabs()) {
            boolean selected = filter.equals(tab.filter);
            boolean review = "review".equals(tab.filter);
            int fill = review ? (selected ? 0xff99501f : 0xffffe2bd) : (selected ? PAPER : 0);
            TextView chip = pill(tab.label + " " + tab.count,12,
                review ? (selected ? WHITE : 0xff8a4214) : (selected ? INK : MUTED),fill,32,7,selected || review);
            if (tab.hex != null) dot(chip,color(tab.hex,WHITE));
            chip.setSelected(selected);
            chip.setOnClickListener(view -> {
                filter = review && selected ? "all" : tab.filter;
                rebuild(true);
            });
            tabs.addView(chip);
        }
        content.addView(tabs,new LayoutParams(MATCH,WRAP));
        if ("review".equals(filter)) reviewBar();
        else categoryBar();
        if (model.rows().isEmpty()) {
            TextView empty = label(data.tasks.size()==0 ? "还没有任务" : "这里暂时没有任务",15,MUTED,false);
            empty.setGravity(Gravity.CENTER);
            content.addView(empty,margins(MATCH,WRAP,0,0,40,0,10));
            if (data.tasks.size() != 0 && (!allCategories || !"all".equals(filter))) {
                TextView resetView = pill("查看全部任务",13,GREEN,PAPER,36,16,true);
                resetView.setOnClickListener(v -> {
                    category = null;
                    allCategories = true;
                    filter = "all";
                    rebuild(true);
                });
                LayoutParams p = new LayoutParams(WRAP,WRAP);
                p.gravity = Gravity.CENTER_HORIZONTAL;
                content.addView(resetView,p);
            }
        } else {
            List<LinearLayout> parents = new ArrayList<>();
            for (BoardModel.Row row : model.rows()) appendRow(parents,row);
        }
        if (reset) scroll.scrollTo(0,0);
    }

    private void categoryBar() {
        LinearLayout bar = line();
        Wrap choices = new Wrap(owner,dp(2));
        categoryChip(choices,null);
        for (Profiles.Option opt : profiles.categories()) categoryChip(choices,opt);
        bar.addView(choices,flex());
        add = pill("添加任务",13,WHITE,GREEN,36,10,true);
        add.setCompoundDrawablesWithIntrinsicBounds(new PlusIcon(dp(14)),null,null,null);
        add.setCompoundDrawablePadding(dp(4));
        add.setOnClickListener(view -> {
            if (profiles.categories().isEmpty()) { owner.editProfile(true); return; }
            String preferred = allCategories ? null : category != null ? category :
                    pins.isEmpty() ? null : pins.get(pins.size()-1);
            owner.taskEditor(null,null,preferred,filter);
        });
        add.setEnabled(ready);
        bar.addView(add,margins(WRAP,WRAP,0,6,0,0,0));
        content.addView(bar,margins(MATCH,WRAP,0,0,10,0,8));
    }

    private void categoryChip(Wrap choices, Profiles.Option categoryOption) {
        String id = categoryOption == null ? null : categoryOption.id;
        boolean pinned = id != null && pins.contains(id);
        boolean selected = id == null ? allCategories : !allCategories && (pinned || id.equals(category));
        TextView chip = pill((categoryOption==null ? "全部" : categoryOption.name) + (pinned ? " •" : ""),
                12,INK,selected ? 0xffc6e8e3 : 0,32,7,true);
        chip.setSelected(selected);
        if (id != null) {
            dot(chip,color(categoryOption.hex,WHITE));
            chip.setTooltipText(pinned ? "长按取消固定" : "长按固定分类");
            chip.setOnLongClickListener(v -> {
                if (!ready) return false;
                if (id.equals(category)) category = null;
                owner.mutate(next -> BoardModel.togglePin(next,id));
                return true;
            });
            dropTarget(chip,null,id);
        }
        chip.setOnClickListener(v -> {
            category = id;
            allCategories = id == null;
            rebuild(true);
        });
        choices.addView(chip);
    }

    private void reviewBar() {
        LinearLayout bar = line();
        TextView hint = label("点标题可修改",12,MUTED,false);
        bar.addView(hint,flex());
        TextView reject = pill("全部拒绝",12,RED,0xfffff4f5,35,10,true);
        surface(reject,0xfffff4f5,8,0xffe2bac1);
        reject.setOnClickListener(v -> review(null,true));
        bar.addView(reject);
        TextView confirm = pill("一键确认",12,WHITE,GREEN,35,10,true);
        confirm.setOnClickListener(v -> review(null,false));
        bar.addView(confirm,margins(WRAP,WRAP,0,7,0,0,0));
        content.addView(bar,margins(MATCH,WRAP,0,2,10,0,9));
    }

    private void appendRow(List<LinearLayout> parents, BoardModel.Row row) {
        Profiles.Option group = profiles.category(row.task);
        for (Profiles.Option option : profiles.categories())
            if (option.id.equals(row.categoryId)) group = option;
        if (row.heading) {
            TextView name = label(group.name + "  ≡",12,MUTED,true);
            dot(name,color(group.hex,WHITE));
            name.setOnClickListener(v -> owner.editProfile(true));
            dropTarget(name,null,group.id);
            content.addView(name,margins(MATCH,dp(26),0,4,0,0,1));
        }
        boolean child = row.depth > 0;
        LinearLayout parent = child ? parents.get(row.depth-1) : content;
        if (child && parent.getChildCount() == 2) {
            View divider = new View(owner);
            divider.setBackgroundColor(0x5094b7b8);
            parent.addView(divider,margins(MATCH,Math.max(1,dp(1)),0,9,3,2,4));
        }
        int fill = color(group.hex,0xffe2f0fb);
        String manual = string(row.task,"NameColor");
        if (manual != null) fill = color(manual,fill);
        else if (child) fill = mix(fill,ink(fill) == WHITE ? Color.BLACK : WHITE,
                ink(fill) == WHITE ? .125f : .25f);
        LinearLayout frame = stack();
        frame.setBackground(rounded(fill,child ? 8 : 12,child ? 0 : LINE));
        frame.setPadding(dp(child ? 1 : 4),dp(child ? 1 : 4),dp(child ? 3 : 8),dp(child ? 3 : 6));
        frame.setMinimumHeight(dp(child ? 46 : 60));
        parent.addView(frame,margins(MATCH,WRAP,0,child && row.depth<=4 ? 12 : 0,0,0,child ? 2 : 7));
        while (parents.size() > row.depth) parents.remove(parents.size()-1);
        parents.add(frame);
        String id = string(row.task,"Id");
        String name = string(row.task,"Title");
        int foreground = ink(fill);
        Profiles.Option state = profiles.status(row.task);
        boolean done = state.kind == 2;
        boolean hasChildren = children(row.task).size() > 0;
        int stateColor = color(state.hex,WHITE);
        LinearLayout main = line();
        frame.addView(main);
        Mark control = new Mark(hasChildren ? (row.expanded ? "open" : "closed") :
                (done ? "done" : "box"),hasChildren ? foreground : (foreground == WHITE ? WHITE : 0xff80a6aa));
        control.setContentDescription((hasChildren ? (row.expanded ? "收起子任务" : "展开子任务") :
                (done ? "取消完成" : "标记完成")) + " " + name);
        main.addView(control,new LayoutParams(dp(34),dp(36)));
        control.setOnClickListener(v -> {
            if (!hasChildren) setStatus(id,done ? "todo" : "done");
            else if (row.hasVisibleChildren && !"review".equals(filter))
                owner.mutate(next -> new Profiles(next).find(id).addProperty("Expanded",!row.expanded));
        });
        if (row.reviewLabel != null) {
            TextView review = pill(row.reviewLabel,10,WHITE,"新增".equals(row.reviewLabel) ? 0xff147366 : 0xff92501d,22,4,true);
            review.setOnClickListener(v -> review(row,false));
            main.addView(review,margins(WRAP,WRAP,0,0,0,4,0));
        }
        TextView task = label(name,child ? 13 : 15,ink(stateColor),!child);
        task.setPadding(dp(5),dp(3),dp(5),dp(3));
        task.setMaxLines(3);
        task.setEllipsize(TextUtils.TruncateAt.END);
        if (done) task.setPaintFlags(task.getPaintFlags() | Paint.STRIKE_THRU_TEXT_FLAG);
        surface(task,stateColor,5,outline(stateColor,fill));
        LinearLayout editing = line();
        editing.addView(task,new LayoutParams(WRAP,WRAP));
        editing.setMinimumHeight(dp(36));
        editing.setOnClickListener(v -> edit(row));
        editing.setOnLongClickListener(v -> beginDrag(v,row));
        main.addView(editing,flex());
        TextView stateLabel = pill(state.name,12,ink(stateColor),stateColor,28,8,false);
        surface(stateLabel,stateColor,7,outline(stateColor,fill));
        stateLabel.setMinWidth(dp(61));
        stateLabel.setMaxWidth(dp(92));
        stateLabel.setContentDescription(name+" · "+state.name);
        if (!hasChildren) {
            stateLabel.setOnClickListener(v -> cycle(id,state));
            stateLabel.setOnLongClickListener(v -> { chooseStatus(id); return true; });
        } else stateLabel.setOnClickListener(v -> toast("状态随子任务自动更新"));
        main.addView(stateLabel,margins(WRAP,WRAP,0,5,0,0,0));
        details(frame,row,group,done,foreground,hasChildren);
        if ("review".equals(filter) && row.reviewSummary != null) {
            TextView text = label(row.reviewSummary,12,foreground,false);
            text.setLineSpacing(dp(2),1);
            text.setOnClickListener(v -> review(row,false));
            frame.addView(text,margins(MATCH,WRAP,0,34,4,2,3));
        }
        dropTarget(main,row,null);
    }

    private void details(LinearLayout frame, BoardModel.Row row, Profiles.Option group,
                         boolean done, int foreground, boolean hasChildren) {
        JsonObject item = row.task;
        String raw = TaskData.dueDate(item);
        String meta = row.depth == 0 ? group.name : "";
        LocalDate due = raw == null ? null : LocalDate.parse(raw);
        long days = due == null ? 0 : ChronoUnit.DAYS.between(today,due);
        if (due != null) meta += (meta.isEmpty() ? "" : " · ") + (days == 0 ? "今天" :
                (days < 0 && !done ? "逾期 " : "") + due.format(SHORT));
        String time = NoticeDraft.text(item, "DueTime");
        if (due != null && !time.isEmpty()) meta += " " + time;
        String place = NoticeDraft.text(item, "Location");
        if (!place.isEmpty()) {
            TextView venue = label(place,12,foreground,false);
            venue.setMaxLines(2);
            venue.setEllipsize(TextUtils.TruncateAt.END);
            frame.addView(venue,margins(MATCH,WRAP,0,0,3,0,0));
        }
        if (hasChildren) {
            int complete = 0;
            for (JsonElement step : children(item)) if (data.isDone(step.getAsJsonObject())) complete++;
            meta += (meta.isEmpty() ? "" : " · ") + complete + "/" + children(item).size() + " 子任务";
        }
        LinearLayout detail = line();
        if (!meta.isEmpty()) {
            TextView text = label(meta,11,foreground,false);
            text.setMaxWidth(dp(hasChildren ? 145 : 122));
            text.setMaxLines(2);
            text.setEllipsize(TextUtils.TruncateAt.END);
            detail.addView(text,margins(WRAP,WRAP,0,0,0,6,0));
        }
        int p = integer(item,"Priority",0,2,0);
        TextView priority = pill(PRIORITIES[p],10.5f,0xff102326,PRIORITY_COLORS[p],18,5,true);
        priority.setBackground(rounded(PRIORITY_COLORS[p],4,0));
        detail.addView(priority);
        if (due != null && !done) {
            long total = days;
            String created = string(item,"CreatedDate");
            if (created != null) {
                try { total = ChronoUnit.DAYS.between(LocalDate.parse(created),due); }
                catch (java.time.DateTimeException ignored) { }
            }
            float left = days <= 0 ? 0 : total <= 0 ? 1 : Math.min(1f,(float)days/total);
            int tone = days <= 2 ? 0xffaa3f4e : days <= 5 ? 0xffab671f : 0xff308477;
            LinearLayout progress = line();
            progress.setBackground(rounded(0xaaffffff,3,tone));
            View bar = new View(owner);
            bar.setBackground(rounded(tone,3,0));
            progress.setWeightSum(1);
            progress.addView(bar,new LayoutParams(0,MATCH,left));
            detail.addView(progress,margins(0,dp(5),1,6,0,5,0));
            String value = days < 0 ? "已逾期 "+(-days)+" 天" : days == 0 ? "今天到期" : "还剩 "+days+" 天";
            int badge = mix(tone,WHITE,.83f);
            TextView remain = pill(value,10.5f,0xff183c43,badge,18,4,true);
            remain.setBackground(rounded(badge,4,0));
            detail.addView(remain);
        } else {
            // A plain View with WRAP_CONTENT takes the full available scroll height.
            detail.addView(new View(owner),new LayoutParams(0,0,1));
        }
        TextView more = pill("•••",11,foreground,0,23,4,true);
        more.setContentDescription(string(item,"Title")+" 的任务操作");
        more.setOnClickListener(v -> rowMenu(v,row));
        detail.addView(more,margins(WRAP,WRAP,0,3,0,0,0));
        detail.setOnClickListener(v -> edit(row));
        frame.addView(detail,margins(MATCH,WRAP,0,34,0,0,0));
        String note = string(item,"CompletionNote");
        if (done && note != null && !note.trim().isEmpty() && !"review".equals(filter)) {
            TextView text = label(note.trim(),12,foreground,false);
            text.setOnClickListener(v -> edit(row));
            frame.addView(text,margins(MATCH,WRAP,0,34,3,2,3));
        }
        if (done && array(item,"CompletionImages").size()>0) {
            Wrap previews = new Wrap(owner,dp(5));
            for (JsonElement img : array(item,"CompletionImages")) {
                if (!img.isJsonObject()) continue;
                String png = string(img.getAsJsonObject(),"Png");
                if (png == null) continue;
                ImageView icon = new ImageView(owner);
                icon.setContentDescription("查看完成图片");
                icon.setScaleType(ImageView.ScaleType.CENTER_CROP);
                icon.setBackground(rounded(PAPER,6,LINE));
                icon.setClipToOutline(true);
                icon.setOnClickListener(v -> showPicture(png));
                LinearLayout box = line();
                box.addView(icon,new LayoutParams(dp(74),dp(54)));
                previews.addView(box);
                CardImages.preview(png,220,bitmap -> {
                    if (bitmap != null && !disposed) icon.setImageBitmap(bitmap);
                });
            }
            frame.addView(previews,margins(MATCH,WRAP,0,34,4,0,3));
        }
    }

    private void showPicture(String png) {
        ImageView image = new ImageView(owner);
        image.setAdjustViewBounds(true);
        image.setMaxHeight((int)(getResources().getDisplayMetrics().heightPixels*.72));
        show(new AlertDialog.Builder(owner).setView(image).setPositiveButton("关闭",null));
        CardImages.preview(png,1600,bitmap -> {
            if (bitmap != null && !disposed) image.setImageBitmap(bitmap);
        });
    }

    private void setStatus(String id, String state) {
        owner.mutate(next -> {
            Profiles p = new Profiles(next);
            p.setStatus(p.find(id),state);
        });
    }

    private void cycle(String id, Profiles.Option current) {
        List<Profiles.Option> options = profiles.statuses();
        if (options.isEmpty()) { toast("请在设置中添加状态"); return; }
        int index = -1;
        for (int i=0; i<options.size(); i++) if (current.id.equals(options.get(i).id)) index=i;
        setStatus(id,options.get((index+1)%options.size()).id);
    }

    private void chooseStatus(String id) {
        List<Profiles.Option> options = profiles.statuses();
        String[] names = new String[options.size()];
        for (int i=0; i<names.length; i++) names[i]=options.get(i).name;
        show(new AlertDialog.Builder(owner).setTitle("选择状态")
                .setItems(names,(d,i) -> setStatus(id,options.get(i).id)).setNegativeButton("取消",null));
    }

    private void review(BoardModel.Row row, boolean rejectAll) {
        if (!ready) return;
        if (owner.hasConflicts()) { toast("请先在电脑上处理同步冲突"); return; }
        if (row == null && !rejectAll) {
            owner.mutate(next -> BoardModel.review(next,null,false));
            return;
        }
        if (row == null) {
            show(new AlertDialog.Builder(owner).setTitle("全部拒绝？")
                    .setMessage("将移除自动新增的任务并撤销自动修改。后续手动编辑过的任务会保留，等待确认。")
                    .setPositiveButton("全部拒绝",(d,which) -> owner.mutate(next -> {
                        int remaining = BoardModel.review(next,null,true);
                        if (remaining > 0) post(() -> toast("已保留 "+remaining+" 项手动编辑过的任务"));
                    })).setNegativeButton("取消",null));
            return;
        }
        String id = string(row.task,"Id");
        AlertDialog.Builder b = new AlertDialog.Builder(owner).setTitle(string(row.task,"Title"))
                .setMessage(row.reviewSummary).setPositiveButton("确认",(d,which) ->
                    owner.mutate(next -> BoardModel.review(next,id,false)))
                .setNeutralButton("编辑",(d,which) -> edit(row));
        if (row.canUndo) b.setNegativeButton("拒绝",(d,which) -> owner.mutate(next -> BoardModel.review(next,id,true)));
        show(b);
    }

    private void edit(BoardModel.Row row) {
        owner.taskEditor(string(row.task,"Id"),row.parentId,row.categoryId,filter);
    }

    private void rowMenu(View anchor, BoardModel.Row row) {
        if (!ready) return;
        String id = string(row.task,"Id");
        PopupMenu menu = menu(anchor);
        action(menu,"编辑任务",() -> edit(row));
        action(menu,"添加子任务",() -> owner.taskEditor(null,id,row.categoryId,"all"));
        if (children(row.task).size()==0) action(menu,"选择状态",() -> chooseStatus(id));
        if (row.reviewLabel != null) action(menu,"处理待确认更新",() -> review(row,false));
        action(menu,"删除任务",() -> show(new AlertDialog.Builder(owner).setTitle("删除任务？")
                .setMessage("将删除「"+string(row.task,"Title")+"」及其子任务。开启同步后，其他设备也会删除。")
                .setPositiveButton("删除",(d,i) -> owner.mutate(next -> new Profiles(next).removeTask(id)))
                .setNegativeButton("取消",null)));
        menu.show();
    }

    private boolean beginDrag(View view, BoardModel.Row row) {
        if (!ready || "review".equals(filter)) return false;
        moving = row;
        if (!view.startDragAndDrop(ClipData.newPlainText("移动任务",""),new DragShadowBuilder(view),row,0)) {
            moving = null;
            return false;
        }
        return true;
    }

    private void dropTarget(View target, BoardModel.Row row, String toCategory) {
        target.setOnDragListener((view,event) -> {
            if (!(event.getLocalState() instanceof BoardModel.Row)) return false;
            BoardModel.Row from = (BoardModel.Row)event.getLocalState();
            if (event.getAction()==DragEvent.ACTION_DRAG_ENDED) {
                view.setAlpha(1f);
                if (moving != null) { moving = null; post(owner::resumeSync); }
                return true;
            }
            if (moving != from) return false;
            boolean valid = row == null ? from.parentId == null : row != from && Objects.equals(from.parentId,row.parentId);
            switch (event.getAction()) {
                case DragEvent.ACTION_DRAG_STARTED: return true;
                case DragEvent.ACTION_DRAG_ENTERED: if (valid) view.setAlpha(.48f); break;
                case DragEvent.ACTION_DRAG_EXITED: view.setAlpha(1f); break;
                case DragEvent.ACTION_DRAG_LOCATION:
                    int[] loc = new int[2], base = new int[2];
                    view.getLocationInWindow(loc);
                    scroll.getLocationInWindow(base);
                    float y = loc[1]+event.getY()-base[1];
                    if (y < dp(38)) scroll.scrollBy(0,-dp(6));
                    if (y > scroll.getHeight()-dp(38)) scroll.scrollBy(0,dp(6));
                    break;
                case DragEvent.ACTION_DROP:
                    if (!valid) return false;
                    String id = string(from.task,"Id");
                    boolean after = event.getY() > view.getHeight()/2f;
                    owner.mutate(next -> {
                        if (row == null) BoardModel.moveToCategory(next,id,toCategory);
                        else BoardModel.move(next,id,string(row.task,"Id"),after);
                    });
                    return true;
            }
            return true;
        });
    }

    private void rename() {
        if (!ready) return;
        EditText field = new EditText(owner);
        field.setSingleLine();
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(60)});
        field.setText(title.getText());
        field.selectAll();
        LinearLayout panel = stack();
        panel.setPadding(dp(20),dp(10),dp(20),0);
        panel.addView(field);
        show(new AlertDialog.Builder(owner).setTitle("修改看板名称").setView(panel)
                .setPositiveButton("保存",(d,i) -> {
                    String next = field.getText().toString().trim();
                    if (next.isEmpty()) { toast("看板名称不能为空"); return; }
                    owner.mutate(copy -> copy.colors.addProperty("BoardTitle",next));
                }).setNegativeButton("取消",null));
    }

    private void appearance() {
        if (!ready) return;
        LinearLayout panel = stack();
        panel.setPadding(dp(20),dp(12),dp(20),dp(6));
        String[] chosen = {string(data.colors,"BoardColor")};
        if (chosen[0] == null) chosen[0] = PALETTE[0];
        Wrap swatches = new Wrap(owner,dp(7));
        TextView[] buttons = new TextView[PALETTE.length];
        Runnable highlight = () -> {
            for (int k=0; k<buttons.length; k++) {
                boolean selected = PALETTE[k].equalsIgnoreCase(chosen[0]);
                buttons[k].setText(selected ? "✓" : "");
                buttons[k].setSelected(selected);
                surface(buttons[k],Color.parseColor(PALETTE[k]),11,selected ? GREEN : LINE);
            }
        };
        for (int i=0; i<PALETTE.length; i++) {
            final int pos = i;
            TextView swatch = pill("",19,GREEN,0,40,0,true);
            swatch.setWidth(dp(40));
            swatch.setContentDescription(COLORS[i]);
            swatch.setOnClickListener(v -> { chosen[0]=PALETTE[pos]; highlight.run(); background(chosen[0]); });
            buttons[i]=swatch;
            swatches.addView(swatch);
        }
        highlight.run();
        panel.addView(swatches);
        int value = integer(data.colors,"BackgroundTransparency",20,85,50);
        SeekBar bar = new SeekBar(owner);
        TextView percent = label("电脑背景透明度  "+value+"%",14,INK,true);
        panel.addView(percent,margins(MATCH,WRAP,0,0,22,0,6));
        bar.setMax(65);
        bar.setProgress(value-20);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            @Override public void onProgressChanged(SeekBar b,int v,boolean user){ percent.setText("电脑背景透明度  "+(v+20)+"%"); }
            @Override public void onStartTrackingTouch(SeekBar b) { }
            @Override public void onStopTrackingTouch(SeekBar b) { }
        });
        panel.addView(bar,new LayoutParams(MATCH,dp(42)));
        panel.addView(label("颜色同步到所有设备。透明度在电脑进入背景模式后生效。",13,MUTED,false));
        show(new AlertDialog.Builder(owner).setTitle("看板背景").setView(panel)
                .setPositiveButton("保存",(d,i) -> {
                    int transparency = bar.getProgress()+20;
                    owner.mutate(copy -> {
                        copy.colors.addProperty("BoardColor",chosen[0]);
                        copy.colors.addProperty("BackgroundTransparency",transparency);
                    });
                }).setNegativeButton("取消",null));
    }

    private void settingsMenu(View anchor) {
        PopupMenu menu = menu(anchor);
        if (ready) {
            action(menu,QUICK_ADD,owner::pasteTask);
            action(menu,"分类设置",() -> owner.editProfile(true));
            action(menu,"状态管理",() -> owner.editProfile(false));
            action(menu,"看板名称",this::rename);
            action(menu,"背景颜色与透明度",this::appearance);
        }
        action(menu,"坚果云同步",owner::showSyncSettings);
        action(menu,ReminderReceiver.enabled(owner) ? "手机提醒 · 已开启" : "手机提醒 · 未开启",owner::phoneReminders);
        action(menu,"导入备份",() -> owner.transfer(true));
        if (ready) action(menu,"导出备份",() -> owner.transfer(false));
        action(menu,"操作提示",() -> show(new AlertDialog.Builder(owner).setTitle("操作提示")
                .setMessage("分屏时，如果对方应用支持跨应用拖放，按住选中的文字拖到看板任意位置，看到「松开识别」后松手。\n\n"
                        + "也可以分享文字给 PinDo，或先复制再点「" + QUICK_ADD + "」。核对预览后点「添加」。\n\n"
                        + "没有可识别的文字时，直接输入一句话就能添加。长按「" + QUICK_ADD + "」可跳过剪贴板。\n\n"
                        + "点看板名称可修改标题。长按分类可以固定或取消固定。\n\n点任务标题编辑，长按标题可拖动排序。点右侧状态切换，长按可直接选择。父任务的状态由子任务决定。\n\n点任务右下角的更多按钮可添加子任务。")
                .setPositiveButton("知道了",null)));
        menu.show();
    }

    private void action(PopupMenu menu,String label,Runnable run) {
        menu.getMenu().add(label).setOnMenuItemClickListener(item -> { run.run(); return true; });
    }

    private PopupMenu menu(View anchor) {
        popup = new PopupMenu(owner,anchor);
        popup.setOnDismissListener(menu -> {
            if (popup == menu) popup = null;
            if (!disposed) owner.resumeSync();
        });
        return popup;
    }

    private void show(AlertDialog.Builder builder) {
        if (disposed || modal != null) return;
        modal = builder.create();
        modal.setOnDismissListener(dialog -> {
            modal = null;
            if (!disposed) {
                if (data != null) background(string(data.colors,"BoardColor"));
                owner.resumeSync();
            }
        });
        modal.show();
    }

    // A pinned group remains visible even when it hasn't been selected.
    String selectedCategory() { return allCategories ? null : category; }

    boolean interacting() { return modal != null || moving != null || popup != null; }

    void dispose() {
        disposed = true;
        if (modal != null) modal.dismiss();
        if (popup != null) popup.dismiss();
    }

    private void toast(String value) { Toast.makeText(owner,value,Toast.LENGTH_SHORT).show(); }

    private static final class PlusIcon extends android.graphics.drawable.Drawable {
        private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final int size;
        PlusIcon(int size) { this.size=size; pen.setColor(WHITE); pen.setStrokeWidth(size*.115f); pen.setStrokeCap(Paint.Cap.ROUND); }
        @Override public int getIntrinsicWidth() { return size; }
        @Override public int getIntrinsicHeight() { return size; }
        @Override public void setAlpha(int alpha) { pen.setAlpha(alpha); }
        @Override public void setColorFilter(android.graphics.ColorFilter filter) { pen.setColorFilter(filter); }
        @Override public int getOpacity() { return android.graphics.PixelFormat.TRANSLUCENT; }
        @Override public void draw(android.graphics.Canvas canvas) {
            float x = getBounds().exactCenterX(), y = getBounds().exactCenterY();
            canvas.drawLine(x-size*.4f,y,x+size*.4f,y,pen);
            canvas.drawLine(x,y-size*.4f,x,y+size*.4f,pen);
        }
    }
}
