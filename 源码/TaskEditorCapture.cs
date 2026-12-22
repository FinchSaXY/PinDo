using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace DeskCard
{
    public sealed partial class TaskEditor
    {
        private TextBox clockInput, contactInput, locationInput, sourceInput;
        private CheckBox reminderInput;
        private TextBlock reminderHint;
        private ComboBox leadPicker;
        private readonly List<int> leadOptions = new List<int> { 0, 5, 10, 15, 30, 60 };
        private int SelectedLead { get { return leadOptions[Math.Max(0, leadPicker.SelectedIndex)]; } }

        private TextBox DetailInput(string label, string value, int limit)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                MaxLength = limit,
                MinHeight = 32,
                Padding = new Thickness(8, 5, 8, 5),
                Background = Surface, Foreground = Ink, BorderBrush = Outline,
                Template = CreateTextBoxTemplate()
            };
            AutomationProperties.SetName(box, label);
            return box;
        }

        private void AddCaptureFields(Panel panel, TaskItem preview, string warning, bool fromText)
        {
            if (!String.IsNullOrEmpty(warning))
                panel.Children.Add(new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap,
                    Foreground = warning.Contains("估算") && !warning.Contains("已过") ? Accent : Error,
                    FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });

            clockInput = DetailInput("任务时刻", preview == null ? null : preview.DueTime, 5);
            clockInput.Width = 79;
            dueDateInput.Cleared += clockInput.Clear;
            clockInput.TextAlignment = TextAlignment.Center;
            clockInput.ToolTip = "24 小时制，如 13:00。留空只设日期。";
            var clock = new Grid { Margin = new Thickness(0, 0, 14, 0) };
            var hint = new TextBlock { Text = "HH:mm", IsHitTestVisible = false, Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            clock.Children.Add(clockInput);
            clock.Children.Add(hint);
            bool hasTime = FieldText(clockInput) != null;
            hint.Visibility = hasTime ? Visibility.Collapsed : Visibility.Visible;
            reminderInput = new CheckBox
            {
                Content = "提醒", Foreground = Ink, VerticalAlignment = VerticalAlignment.Center,
                Template = CreateTodayTemplate(), FontSize = 12, Opacity = hasTime ? 1 : 0.55,
                Cursor = Cursors.Hand, IsEnabled = hasTime, IsChecked = hasTime && (fromText || preview.ReminderEnabled),
                ToolTip = "PinDo 运行时通过 Windows 通知提醒，缩到角落也有效。"
            };
            AutomationProperties.SetName(reminderInput, "启用提醒");
            int lead = original != null ? TaskReminders.Lead(original) :
                fromText && preview != null && preview.ReminderEnabled ? TaskReminders.Lead(preview) : TaskReminders.DefaultLead(titleInput.Text);
            if (!leadOptions.Contains(lead)) { leadOptions.Add(lead); leadOptions.Sort(); }
            leadPicker = CreateColorPicker("提醒时间", leadOptions.ConvertAll(minutes =>
                new ColorPickerOption(TaskReminders.LeadLabel(minutes), Selected.Color)), leadOptions.IndexOf(lead));
            leadPicker.Margin = new Thickness(12, 0, 0, 0);
            leadPicker.IsEnabled = reminderInput.IsChecked == true;
            leadPicker.ToolTip = "提醒时间不会改变任务的实际时刻。";
            reminderInput.Checked += delegate { leadPicker.IsEnabled = true; };
            reminderInput.Unchecked += delegate { leadPicker.IsEnabled = false; };
            // Suggest while typing a new title. A manual choice always takes priority.
            if (original == null)
            {
                bool suggested = true, updating = false;
                leadPicker.SelectionChanged += delegate { if (!updating) suggested = false; };
                titleInput.TextChanged += delegate
                {
                    if (!suggested) return;
                    updating = true;
                    leadPicker.SelectedIndex = leadOptions.IndexOf(TaskReminders.DefaultLead(titleInput.Text));
                    updating = false;
                };
            }
            clockInput.TextChanged += delegate
            {
                bool entered = FieldText(clockInput) != null;
                hint.Visibility = entered ? Visibility.Collapsed : Visibility.Visible;
                if (entered != reminderInput.IsEnabled) reminderInput.IsChecked = entered;
                reminderInput.IsEnabled = entered;
                reminderInput.Opacity = entered ? 1 : 0.55;
            };
            var timing = new DockPanel();
            DockPanel.SetDock(clock, Dock.Left);
            DockPanel.SetDock(reminderInput, Dock.Left);
            timing.Children.Add(clock);
            timing.Children.Add(reminderInput);
            timing.Children.Add(leadPicker);
            panel.Children.Add(CreateField("时刻与提醒（选填）", timing));
            reminderHint = new TextBlock { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(reminderHint);
            dueDateInput.DateChanged += RefreshReminderHint;
            titleInput.TextChanged += delegate { RefreshReminderHint(); };
            clockInput.TextChanged += delegate { RefreshReminderHint(); };
            reminderInput.Checked += delegate { RefreshReminderHint(); };
            reminderInput.Unchecked += delegate { RefreshReminderHint(); };
            leadPicker.SelectionChanged += delegate { RefreshReminderHint(); };
            RefreshReminderHint();

            locationInput = DetailInput("地点", preview == null ? null : preview.Location, 256);
            var location = CreateField("地点（选填）", locationInput);
            if (!fromText && (preview == null || (String.IsNullOrEmpty(preview.SourceText)
                && String.IsNullOrEmpty(preview.ContactName))))
            {
                panel.Children.Add(location);
                return;
            }
            contactInput = DetailInput("相关人", preview.ContactName, 64);
            var pair = new DockPanel();
            var contact = CreateField("相关人", contactInput);
            contact.Width = 102;
            contact.Margin = new Thickness(12, 14, 0, 0);
            DockPanel.SetDock(contact, Dock.Right);
            pair.Children.Add(contact);
            pair.Children.Add(location);
            panel.Children.Add(pair);

            sourceInput = DetailInput("消息原文", preview.SourceText, QuickTaskParser.MaxLength);
            sourceInput.TextChanged += delegate { RefreshReminderHint(); };
            RefreshReminderHint();
            sourceInput.TextWrapping = TextWrapping.Wrap;
            sourceInput.AcceptsReturn = true;
            sourceInput.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sourceInput.MinHeight = 52;
            sourceInput.MaxHeight = 88;
            sourceInput.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    Save(sender, e);
                }
            };
            const string label = "消息原文（可清空，开启同步后随任务同步）";
            if (original == null)
            {
                panel.Children.Add(CreateField(label, sourceInput));
                return;
            }

            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 5) };
            var reparse = CreateButton("重新识别", Selected, Accent, Hover);
            reparse.FontSize = 12;
            reparse.MinHeight = 26;
            reparse.Padding = new Thickness(7, 2, 7, 2);
            reparse.ToolTip = "选中一句只识别这一句，未选中时识别整段。\n“明天”等相对时间按今天计算，保存后生效。";
            AutomationProperties.SetName(reparse, "重新识别");
            DockPanel.SetDock(reparse, Dock.Right);
            row.Children.Add(reparse);
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var feedback = new TextBlock { FontSize = 12, Foreground = Accent, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };
            reparse.IsEnabled = FieldText(sourceInput) != null;
            sourceInput.TextChanged += delegate
            {
                reparse.IsEnabled = FieldText(sourceInput) != null;
                feedback.Visibility = Visibility.Collapsed;
            };
            reparse.Click += delegate { ReparseSource(feedback); };
            panel.Children.Add(row);
            panel.Children.Add(sourceInput);
            panel.Children.Add(feedback);
        }

        // The task checkbox controls a saved clock. A date-only follow-up is
        // governed by this board's local preferences and leaves the clock blank.
        private void RefreshReminderHint()
        {
            reminderHint.Visibility = Visibility.Collapsed;
            DateTime? day;
            if (!dueDateInput.ReadDate(out day) || !day.HasValue || FieldText(titleInput) == null) return;
            string clock = FieldText(clockInput);
            if (clock != null)
            {
                DateTime parsed;
                if (reminderInput.IsChecked != true || !DateTime.TryParseExact(clock.Replace('：', ':'), "H:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return;
                clock = parsed.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            Window board = Owner;
            while (board is TaskEditor) board = board.Owner;
            var options = board is TaskCardWindow ? ((TaskCardWindow)board).LocalReminders : ReminderOptions.All;
            var draft = new TaskItem { Title = titleInput.Text.Trim(), DueDate = day, DueTime = clock,
                SourceText = FieldText(sourceInput), ReminderEnabled = clock != null, ReminderLeadMinutes = SelectedLead };
            var plan = new TaskReminders.Plan(draft, options);
            string hint = clock != null && !plan.Start.HasValue ? "本机已关闭此类定时提醒。" : "";
            if (plan.FollowUp.HasValue) hint += plan.FollowUpLabel;
            if (hint.Length == 0) return;
            reminderHint.Text = hint;
            reminderHint.Visibility = Visibility.Visible;
        }

        private void ReparseSource(TextBlock feedback)
        {
            bool selection = sourceInput.SelectionLength > 0;
            string text = selection ? sourceInput.SelectedText : sourceInput.Text;
            feedback.Visibility = Visibility.Visible;
            feedback.Foreground = Error;
            if (String.IsNullOrWhiteSpace(text) || text.Length > QuickTaskParser.MaxLength)
            {
                feedback.Text = "请选中一段有效的通知文字。";
                return;
            }

            string warning;
            TaskItem parsed;
            try { parsed = QuickTaskParser.Parse(text, DateTime.Now, out warning); }
            catch (ArgumentException)
            {
                feedback.Text = "未能识别，请改选任务所在的句子。";
                return;
            }

            // Only update controls. Save creates a replacement with the original ID and metadata.
            var fields = new List<string>();
            // On uncertain input the parser can return the whole fragment as a fallback
            // title, including a bare clock such as "13:00". Keep the useful title instead.
            bool fallback = warning.Length != 0 && parsed.Title == text.Normalize(System.Text.NormalizationForm.FormKC).Trim();
            if (!fallback && !String.IsNullOrWhiteSpace(parsed.Title) && !warning.Contains("未识别到任务内容"))
            {
                titleInput.Text = parsed.Title;
                fields.Add("名称");
            }
            if (!String.IsNullOrWhiteSpace(parsed.Location))
            {
                locationInput.Text = parsed.Location;
                fields.Add("地点");
            }
            bool hasClock = FieldText(clockInput) != null;
            bool uncertain = warning.Contains("估算") || warning.Contains("是上午还是下午");
            if (parsed.DueDate.HasValue && !String.IsNullOrEmpty(parsed.DueTime) && (!hasClock || !uncertain))
            {
                dueDateInput.SetDate(parsed.DueDate);
                clockInput.Text = parsed.DueTime;
                reminderInput.IsChecked = parsed.ReminderEnabled && !uncertain;
                leadPicker.SelectedIndex = leadOptions.IndexOf(TaskReminders.Lead(parsed));
                fields.Add(uncertain ? "建议时间" : "时间和提醒");
                if (uncertain) warning += " 请确认时刻后手动开启提醒。";
            }
            else if (parsed.DueDate.HasValue && !hasClock)
            {
                dueDateInput.SetDate(parsed.DueDate);
                fields.Add("日期");
            }
            else if (parsed.DueDate.HasValue || !String.IsNullOrEmpty(parsed.DueTime))
            {
                // A new day combined with an unrelated old clock would schedule a false alarm.
                warning += " 已保留原时间和提醒。";
            }
            feedback.Foreground = String.IsNullOrWhiteSpace(warning) ? Accent : Error;
            feedback.Text = (fields.Count == 0 ? "没有可更新的字段。" :
                (selection ? "已按选中文字更新" : "已按原文更新") + String.Join("、", fields) + "，保存后生效。")
                + warning.Trim();
        }

        private static string FieldText(TextBox input)
        {
            return input == null || String.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim();
        }

        private bool TryReadClock(DateTime? date, out string clock)
        {
            clock = FieldText(clockInput);
            if (clock == null) return true;
            DateTime parsed;
            if (date.HasValue && DateTime.TryParseExact(clock.Replace('：', ':'), "H:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
            {
                clock = parsed.ToString("HH:mm", CultureInfo.InvariantCulture);
                return true;
            }
            AppDialog.Notice(this, "请核对截止时间", date.HasValue
                ? "请用 24 小时制，例如 15:30。" : "请先选择到期日，或清空时刻。");
            clockInput.Focus();
            clockInput.SelectAll();
            return false;
        }
    }
}
