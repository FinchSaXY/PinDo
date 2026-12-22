using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskCard
{
    public sealed partial class TaskEditor
    {
        private static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
        }

        private static CheckBox FindReminder(DependencyObject root)
        {
            var toggle = root as CheckBox;
            if (toggle != null && AutomationProperties.GetName(toggle) == "启用提醒") return toggle;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                var result = FindReminder(child);
                if (result != null) return result;
            }
            return null;
        }

        private static Button FindReparse(DependencyObject root)
        {
            var button = root as Button;
            if (button != null && AutomationProperties.GetName(button) == "重新识别") return button;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                var found = FindReparse(child);
                if (found != null) return found;
            }
            return null;
        }

        private static void Reparse(TaskEditor editor)
        {
            var button = FindReparse(editor);
            Check(button != null && button.IsEnabled && button.IsVisible, "missing enabled reparse action");
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Result == null && editor.IsVisible, "reparse must not save or close the editor");
        }

        private static TaskItem Edit(TaskItem item, TaskItem draft, bool child, Action<TaskEditor, CheckBox> act,
            bool cancel = false, string categoryOrigin = null,
            Func<Window, Tuple<CategoryColorProfile, string>> addCategory = null)
        {
            var editor = new TaskEditor(null, item, child, draft == null ? DateTime.Today.AddDays(1) : draft.DueDate,
                Priority.Normal, TaskCategory.Work, null, null, null, addCategory, draft, null, categoryOrigin)
                { ShowActivated = false, Opacity = 0 };
            var toggle = FindReminder(editor);
            Check(editor.clockInput != null && toggle != null, "Missing time or reminder in " + editor.Title);
            Exception failure = null;
            editor.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                try
                {
                    act(editor, toggle);
                    if (cancel) editor.DialogResult = false;
                    else editor.Save(editor, new RoutedEventArgs());
                }
                catch (Exception e) { failure = e; }
                finally { if (editor.IsVisible) editor.DialogResult = false; }
            }));
            bool? saved = editor.ShowDialog();
            if (failure != null) throw failure;
            Check(saved == !cancel, "Save or cancel " + editor.Title);
            return editor.Result;
        }

        private static void CheckCategoryFeedback()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "feedback-fixture");
            var store = new TaskStore(Path.Combine(path, "tasks.json"), path);
            var choices = new CategoryColorProfile();
            var statuses = new StatusProfile();
            var fresh = Edit(null, null, false, (e, toggle) => e.titleInput.Text = "带麦片");
            var data = store.CaptureSyncSnapshot(new List<TaskItem> { fresh }, choices, statuses);
            Check(data.Contains("\"CategoryFeedback\":-1"), "default work is not an explicit choice");
            var suggested = Edit(null, fresh, false, (e, toggle) => { }, categoryOrigin: "个性化建议");
            Check(suggested.CategoryFeedback == -1, "an accepted suggestion cannot teach itself");
            var start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var selected = Edit(null, fresh, false, (e, toggle) => { }, categoryOrigin: "手动选择");
            Check(selected.CategoryFeedback >= start, "explicit board selection");
            var corrected = Edit(fresh, null, false, (e, toggle) =>
                e.categoryOptions[e.categoryChoices.FindIndex(c => c.Id == "personal")].IsChecked = true);
            Check(corrected.Category == TaskCategory.Personal && corrected.CategoryFeedback >= start &&
                corrected.CategoryFeedback <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "manual category correction");
            corrected.CategoryFeedback = 1700000000000L;
            var renamed = Edit(corrected, null, false, (e, toggle) => e.titleInput.Text = "带燕麦片");
            Check(renamed.CategoryFeedback == 1700000000000L, "title edit must preserve the feedback timestamp");
            var legacy = Edit(new TaskItem { Title = "旧任务" }, null, false, (e, toggle) => e.priorityOptions[1].IsChecked = true);
            Check(legacy.CategoryFeedback == 0 &&
                !store.CaptureSyncSnapshot(new List<TaskItem> { legacy }, choices, statuses).Contains("CategoryFeedback"),
                "legacy feedback stays absent");
            var child = Edit(null, null, true, (e, toggle) => e.titleInput.Text = "子任务");
            Check(child.CategoryFeedback == -1, "inherited categories are not votes");
            var custom = Edit(null, fresh, false, (e, toggle) => e.AddCategory(e, new RoutedEventArgs()),
                addCategory: owner => Tuple.Create(choices, choices.Add("自用", "#ABCDEF").Id));
            Check(custom.CategoryId != null && custom.CategoryFeedback >= start, "adding and applying a custom category");
            var chosen = Edit(null, fresh, false, (e, toggle) =>
            {
                e.AddCategory(e, new RoutedEventArgs());
                e.categoryPicker.SelectedIndex = e.categoryChoices.FindIndex(c => c.Id == "research");
            }, addCategory: owner => Tuple.Create(choices, choices.Add("新项目", "#ACBDEF").Id));
            Check(chosen.Category == TaskCategory.Research && chosen.CategoryFeedback >= start,
                "the final picker selection determines the feedback");
            var synced = store.CaptureSyncSnapshot(new List<TaskItem> { renamed, suggested }, choices, statuses);
            var copy = store.ParseSyncSnapshot(synced, choices).Items;
            Check(copy[0].CategoryFeedback == renamed.CategoryFeedback && copy[1].CategoryFeedback == -1,
                "timestamp and automatic marker survive sync");
            choices.Remove("personal");
            var removed = store.CaptureSyncSnapshot(copy, choices, statuses);
            var recovered = store.ParseSyncSnapshot(removed, choices).Items[0];
            Check(recovered.Category == TaskCategory.Work && recovered.CategoryFeedback == -1,
                "sync fallback after category removal is not a correction");
            Console.WriteLine("PASS category feedback for new, edited, inherited, custom, legacy and synchronized tasks");
        }

        private static void CheckLocationSync(TaskItem root, TaskItem step)
        {
            // Both devices run in memory. No user board, cloud account or network.
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "location-fixture");
            var store = new TaskStore(Path.Combine(path, "tasks.json"), path);
            var colors = new CategoryColorProfile();
            var status = new StatusProfile();
            var legacy = store.CaptureSyncSnapshot(new List<TaskItem> { new TaskItem { Title = "旧任务" } }, colors, status);
            Check(!legacy.Contains("\"Location\"") && store.ParseSyncSnapshot(legacy, colors).Items.Single().Location == null,
                "old task without a location");

            root.Steps.Add(step);
            var input = store.CaptureSyncSnapshot(new List<TaskItem> { root }, colors, status);
            string device = Guid.NewGuid().ToString("D");
            var outbound = DeskSync.Merge(input, null, null, device, new Dictionary<string, string>());
            var inbound = DeskSync.Merge("{\"tasks\":[],\"colors\":{},\"statuses\":{}}", null, null,
                Guid.NewGuid().ToString("D"), new Dictionary<string, string> { { device, outbound.Document } });
            var restored = store.ParseSyncSnapshot(inbound.Snapshot, colors).Items.Single();
            Check(restored.Location == root.Location && restored.Id == root.Id &&
                restored.Steps.Single().Location == step.Location && restored.Steps.Single().Id == step.Id,
                "sync preserves locations and stable IDs");
            Check(restored.ReminderLeadMinutes == 15 && restored.DueTime == root.DueTime &&
                restored.Steps.Single().ReminderLeadMinutes == 0, "sync preserves lead and actual time independently");
        }

        private static void CheckReparse()
        {
            const string sentence = "定于2098/12/29上午9点45分，在东楼3楼306室进行年度协作大会";
            var item = new TaskItem { Title = "旧标题", SourceText = sentence, State = WorkState.Todo,
                Category = TaskCategory.Research, Priority = Priority.Urgent, ContactName = "李老师",
                Location = "旧地址", DueDate = new DateTime(2098, 12, 15), DueTime = "08:35",
                ReminderEnabled = false, ReminderLeadMinutes = 30 };
            var changed = Edit(item, null, false, (e, toggle) =>
            {
                Check(e.titleInput.Text == item.Title && e.clockInput.Text == item.DueTime, "no automatic reparse");
                Reparse(e);
                Check(e.titleInput.Text == "年度协作大会" && e.locationInput.Text == "东楼3楼306室", "full text fields");
                Check(e.clockInput.Text == "09:45" && toggle.IsChecked == true && e.SelectedLead == 15,
                    "full text exact time and meeting reminder");
            });
            Check(changed.DueDate == new DateTime(2098,12,29) && changed.SourceText == sentence &&
                changed.Id == item.Id && changed.State == item.State && changed.Priority == item.Priority &&
                changed.Category == item.Category && changed.ContactName == item.ContactName, "edit in place, preserve metadata");
            string combined = "后天16:00前提交材料。\r\n" + sentence + "。";
            item.SourceText = combined;
            var selected = Edit(item, null, false, (e, toggle) =>
            {
                e.sourceInput.Focus();
                e.sourceInput.Select(combined.IndexOf(sentence, StringComparison.Ordinal), sentence.Length);
                Reparse(e);
            });
            Check(selected.SourceText == combined && selected.DueDate == changed.DueDate &&
                selected.Title == changed.Title && selected.DueTime == changed.DueTime, "selected sentence only, retain full source");
            var cancelled = Edit(item, null, false, (e, toggle) =>
            {
                e.sourceInput.Text = "明天提交采购计划";
                Reparse(e);
                DateTime? date;
                Check(e.titleInput.Text == "提交采购计划" && e.locationInput.Text == item.Location &&
                    e.dueDateInput.TryGetDate(out date) && date == item.DueDate && e.clockInput.Text == item.DueTime &&
                    toggle.IsChecked == false && e.SelectedLead == 30, "do not pair old clock with new date");
                e.sourceInput.Text = "明天下午开会";
                Reparse(e);
                Check(e.clockInput.Text == item.DueTime && toggle.IsChecked == false, "estimate cannot replace existing time");
                string accepted = e.titleInput.Text;
                e.sourceInput.Text = "13:00";
                Reparse(e);
                Check(e.titleInput.Text == accepted && e.clockInput.Text == item.DueTime,
                    "isolated time cannot become the title or borrow an old date");
                e.sourceInput.Clear();
                Check(!FindReparse(e).IsEnabled, "empty source disables recognition");
            }, true);
            Check(cancelled == null && item.Title == "旧标题" && item.SourceText == combined &&
                item.DueTime == "08:35" && !item.ReminderEnabled, "cancel leaves original untouched");
            item.DueTime = null;
            var dated = Edit(item, null, false, (e, toggle) =>
            {
                e.sourceInput.Text = "明天提交采购计划";
                Reparse(e);
            });
            Check(dated.DueDate == DateTime.Today.AddDays(1) && dated.DueTime == null &&
                !dated.ReminderEnabled, "date-only source without old time");
            item.DueDate = null;
            var estimated = Edit(item, null, false, (e, toggle) =>
            {
                e.sourceInput.Text = "明天下午开会";
                Reparse(e);
            });
            Check(estimated.DueDate == DateTime.Today.AddDays(1) && estimated.DueTime == "13:00" &&
                !estimated.ReminderEnabled, "estimated clock offered for review without a new alarm");
            var agenda = Edit(item, null, false, (e, toggle) =>
            {
                e.sourceInput.Text = "关于召开工作协调会的通知\r\n会议时间：后天10:00，请提前签到。\r\n请于明天16:00前报名。";
                Reparse(e);
            });
            Check(agenda.DueDate == DateTime.Today.AddDays(2) && agenda.DueTime == "10:00" &&
                agenda.Title == "工作协调会" && agenda.ReminderEnabled && agenda.ReminderLeadMinutes == 15,
                "whole notice uses event time instead of the registration deadline");
            Console.WriteLine("PASS reparse full notice, selection, preserved fields, date/time safety and cancel");
        }

        [STAThread]
        public static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                CheckCategoryFeedback();
                CheckReparse();
                var manual = Edit(null, null, false, (e, toggle) =>
                {
                    Check(!toggle.IsEnabled && toggle.IsChecked == false, "date only");
                    Check(e.SelectedStatus.Kind == WorkState.Doing && !e.leadPicker.IsEnabled, "new task starts in progress");
                    Check(e.leadPicker.ActualWidth > 135, "reminder choices fit editor width");
                    e.titleInput.Text = "开会";
                    Check(e.locationInput.ActualWidth > 72 && e.locationInput.Text == "", "manual location field");
                    e.locationInput.Text = " 东楼3楼306室 ";
                    e.clockInput.Text = "9：05";
                    Check(toggle.IsEnabled && toggle.IsChecked == true, "new time defaults to remind");
                    Check(e.leadPicker.IsEnabled && e.SelectedLead == 15, "suggest 15 for a new meeting");
                });
                Check(manual.DueTime == "09:05" && manual.ReminderEnabled, "save manual time");
                Check(manual.State == WorkState.Doing && manual.ReminderLeadMinutes == 15, "save meeting lead and state");
                Check(manual.Location == "东楼3楼306室", "save manual location");
                var silent = Edit(manual, null, false, (e, toggle) =>
                {
                    Check(toggle.IsChecked == true && e.clockInput.Text == "09:05", "reload reminder");
                    toggle.IsChecked = false;
                    Check(!e.leadPicker.IsEnabled && e.SelectedLead == 15, "disabling reminders retains lead choice");
                });
                Check(silent.DueTime == "09:05" && !silent.ReminderEnabled, "disable but retain time");
                Check(silent.ReminderLeadMinutes == 15, "retain disabled lead");
                Check(silent.Location == manual.Location, "edited reminder preserves location without source");
                var cleared = Edit(silent, null, false, (e, toggle) =>
                {
                    Check(toggle.IsChecked == false, "keep opt out");
                    e.clockInput.Clear();
                    Check(!toggle.IsEnabled, "empty time disables reminder");
                });
                Check(cleared.DueTime == null && !cleared.ReminderEnabled, "clear time");
                Check(cleared.ReminderLeadMinutes == 0, "clearing time removes lead");
                var step = Edit(null, null, true, (e, toggle) =>
                {
                    Check(e.SelectedStatus.Kind == WorkState.Todo, "subtasks keep previous default");
                    e.titleInput.Text = "查资料";
                    e.locationInput.Text = "图书馆阅览室";
                    e.clockInput.Text = "14:30";
                });
                Check(step.DueTime == "14:30" && step.ReminderEnabled, "step reminder");
                Check(step.State == WorkState.Todo && step.ReminderLeadMinutes == 0, "ordinary task reminder at event time");
                Check(step.Location == "图书馆阅览室", "subtask location");
                string note;
                var work = QuickTaskParser.Parse("明天下午整理会议纪要", DateTime.Now, out note);
                var dateOnly = Edit(null, work, false, (e, toggle) =>
                {
                    Check(e.clockInput.Text == "" && !toggle.IsEnabled && toggle.IsChecked == false &&
                        !e.leadPicker.IsEnabled, "ordinary period must not prefill a reminder");
                    Check(e.reminderHint.IsVisible && e.reminderHint.Text.Contains("18:00"), "show overdue time separately");
                    e.titleInput.Text = "早上取快递";
                    Check(e.reminderHint.Text.Contains("12:00"), "editing the period updates follow-up");
                    e.titleInput.Text = "下午整理会议纪要";
                });
                Check(dateOnly.DueDate == DateTime.Today.AddDays(1) && dateOnly.DueTime == null &&
                    !dateOnly.ReminderEnabled && dateOnly.ReminderLeadMinutes == 0 &&
                    dateOnly.Title == "下午整理会议纪要" && dateOnly.SourceText == work.SourceText,
                    "ordinary period survives save without a clock");
                var draft = QuickTaskParser.Parse("明天下午开会", DateTime.Now, out note);
                Check(note.Contains("13:00") && note.Contains("估"), "estimate explained");
                draft.Location = "第一会议室";
                var captured = Edit(null, draft, false, (e, toggle) =>
                {
                    Check(toggle.IsChecked == true && e.clockInput.Text == "13:00", "estimated reminder");
                    Check(!e.reminderHint.IsVisible, "no extra overdue hint for meetings");
                    Check(e.SelectedStatus.Kind == WorkState.Doing && e.SelectedLead == 15, "captured meeting defaults");
                    Check(e.locationInput.Text == draft.Location && e.locationInput.ActualWidth > 180, "location from draft");
                    e.locationInput.Text = "第二会议室";
                    e.clockInput.Text = "13:30";
                });
                Check(captured.DueTime == "13:30" && captured.ReminderEnabled
                    && captured.SourceText == "明天下午开会", "correct estimate without losing source");
                Check(captured.Location == "第二会议室", "edit captured location");
                var old = new TaskItem { Title = "历史例会", State = WorkState.Todo, DueDate = DateTime.Today,
                    DueTime = "14:35", ReminderEnabled = true };
                var preserved = Edit(old, null, false, (e, toggle) =>
                {
                    e.titleInput.Text = "历史培训";
                    Check(e.SelectedStatus.Kind == WorkState.Todo && e.SelectedLead == 0, "legacy lead and state retained");
                });
                Check(preserved.State == WorkState.Todo && preserved.ReminderLeadMinutes == 0 && preserved.DueTime == old.DueTime,
                    "legacy appointment after edit");
                var custom = Edit(null, null, false, (e, toggle) =>
                {
                    e.clockInput.Text = "16:00";
                    e.titleInput.Text = "讲座";
                    e.leadPicker.SelectedIndex = e.leadOptions.IndexOf(30);
                    e.titleInput.Text = "校内讲座";
                });
                Check(custom.ReminderLeadMinutes == 30 && custom.DueTime == "16:00", "manual override survives title changes");
                custom.ReminderLeadMinutes = 7;
                var odd = Edit(custom, null, false, (e, toggle) => Check(e.SelectedLead == 7, "preserve imported lead"));
                Check(odd.ReminderLeadMinutes == 7 && odd.DueTime == custom.DueTime, "unlisted lead round trip");
                var noSource = Edit(captured, null, false, (e, toggle) => e.sourceInput.Clear());
                Check(noSource.SourceText == null && noSource.Location == captured.Location, "location independent of source");
                var noPlace = Edit(noSource, null, false, (e, toggle) => e.locationInput.Clear());
                Check(noPlace.Location == null && noPlace.Id == captured.Id, "clear location without changing identity");
                CheckLocationSync(captured, step);
                var noDate = Edit(manual, null, false, (e, toggle) =>
                {
                    var clear = ((DockPanel)e.dueDateInput.Children[0]).Children.OfType<Button>().Single();
                    clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(e.clockInput.Text == "" && !toggle.IsEnabled, "clearing date must clear time and alert");
                });
                Check(!noDate.DueDate.HasValue && noDate.DueTime == null && !noDate.ReminderEnabled, "clear all");
                Console.WriteLine("PASS manual, step, estimate, opt out, clear and edit reminders");
                Console.WriteLine("PASS location input, source clearing, legacy data, task and subtask sync round trip");
                Console.WriteLine("PASS new tasks in progress, legacy state, suggested and manual advance reminders");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { app.Shutdown(); }
        }
    }
}
