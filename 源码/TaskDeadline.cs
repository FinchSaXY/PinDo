using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskCard
{
    internal enum DeadlineTone { Normal, Soon, Urgent, Completed }

    internal sealed class TaskDeadline
    {
        public readonly int DaysRemaining;
        public readonly int DaysTotal;
        public readonly double FractionRemaining;
        public readonly DeadlineTone Tone;
        public readonly string Label;

        private TaskDeadline(int daysRemaining, int daysTotal, double fractionRemaining, DeadlineTone tone, string label)
        {
            DaysRemaining = daysRemaining;
            DaysTotal = daysTotal;
            FractionRemaining = fractionRemaining;
            Tone = tone;
            Label = label;
        }

        internal static TaskDeadline Calculate(DateTime? started, DateTime due, DateTime currentDate, bool completed)
        {
            DateTime dueDay = due.Date;
            int remaining = (dueDay - currentDate.Date).Days;
            int total = Math.Max(0, (dueDay - (started ?? currentDate).Date).Days);
            double fraction = remaining <= 0 ? 0 : total == 0 ? 1 : Math.Min(1, (double)remaining / total);
            if (completed)
                return new TaskDeadline(remaining, total, fraction, DeadlineTone.Completed, "已完成");

            if (remaining < 0)
                return new TaskDeadline(remaining, total, fraction, DeadlineTone.Urgent, "已逾期 " + -remaining + " 天");
            if (remaining == 0)
                return new TaskDeadline(remaining, total, fraction, DeadlineTone.Urgent, "今天到期");

            DeadlineTone tone = remaining <= 2 ? DeadlineTone.Urgent :
                remaining <= 5 ? DeadlineTone.Soon : DeadlineTone.Normal;
            return new TaskDeadline(remaining, total, fraction, tone, "还剩 " + remaining + " 天");
        }
    }

    internal sealed partial class TaskCardWindow
    {
        private static readonly ControlTemplate DeadlineTrackTemplate = CreateDeadlineTrackTemplate();

        private FrameworkElement CreateTaskDetailsRow(TaskItem item, bool completed, StackPanel metadata, Brush cardInk)
        {
            bool showNote = completed && !String.IsNullOrWhiteSpace(item.CompletionNote);
            var screenshots = completed && item.CompletionImages != null
                ? item.CompletionImages.Where(image => image != null).Select(image => image.GetPreview())
                    .Where(preview => preview != null).ToArray()
                : Array.Empty<BitmapSource>();
            var row = Columns(Auto, Auto, Star, Auto);
            row.Margin = new Thickness(28, 0, 3, item.DueDate.HasValue || showNote || screenshots.Length > 0 ? 3 : 1);
            if (metadata.Children.Count > 0)
            {
                metadata.MaxWidth = 134;
                metadata.ClipToBounds = true;
                metadata.Margin = new Thickness(4, 0, 7, 0);
                metadata.VerticalAlignment = VerticalAlignment.Center;
                Place(row, metadata, 0);
            }

            Color priorityFill = TaskAppearance.PriorityFill(item.Priority);
            var priority = Surface(FrozenBrush(priorityFill), 4, null);
            priority.Child = Text(TaskAppearance.PriorityName(item.Priority), 10,
                FrozenBrush(TaskAppearance.NameInk(priorityFill)), FontWeights.SemiBold);
            priority.Padding = new Thickness(5, 0, 5, 0);
            priority.Margin = new Thickness(0, 0, 7, 0);
            priority.VerticalAlignment = VerticalAlignment.Center;
            priority.ToolTip = "优先级";
            Place(row, priority, 1);

            if (showNote)
            {
                var note = Text(item.CompletionNote, 11, cardInk);
                note.TextWrapping = TextWrapping.Wrap;
                AutomationProperties.SetName(note, "完成备注：" + item.CompletionNote);
                Place(row, note, 2);
                Grid.SetColumnSpan(note, 2);
            }
            else if (screenshots.Length == 0 && item.DueDate.HasValue)
                AddCountdown(row, item, item.DueDate.Value, completed);

            if (screenshots.Length > 0)
            {
                var images = new StackPanel();
                foreach (BitmapSource preview in screenshots)
                {
                    var image = new Image
                    {
                        Source = preview,
                        MaxHeight = 220,
                        Stretch = Stretch.Uniform,
                        StretchDirection = StretchDirection.DownOnly,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(4, 5, 0, 0)
                    };
                    AutomationProperties.SetName(image, "完成备注截图");
                    images.Children.Add(image);
                }
                row.RowDefinitions.Add(new RowDefinition { Height = Auto });
                row.RowDefinitions.Add(new RowDefinition { Height = Auto });
                Grid.SetRow(images, 1);
                Grid.SetColumnSpan(images, 4);
                row.Children.Add(images);
            }
            return row;
        }

        private void AddCountdown(Grid row, TaskItem item, DateTime dueDate, bool completed)
        {
            TaskDeadline deadline = TaskDeadline.Calculate(item.CreatedDate, dueDate, today, completed);
            Brush accent;
            Brush track;
            switch (deadline.Tone)
            {
                case DeadlineTone.Soon:
                    accent = TaskEditor.Brush(0xA96220);
                    track = TaskEditor.Brush(0xFBE7BC);
                    break;
                case DeadlineTone.Urgent:
                    accent = TaskEditor.Brush(0xAE4050);
                    track = TaskEditor.Brush(0xF9DADE);
                    break;
                case DeadlineTone.Completed:
                    accent = TaskEditor.Brush(0x507568);
                    track = TaskEditor.Brush(0xDFEEE7);
                    break;
                default:
                    accent = TaskEditor.Brush(0x327F78);
                    track = TaskEditor.Brush(0xDDEEEB);
                    break;
            }

            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 100 * deadline.FractionRemaining,
                Height = 5,
                Foreground = accent,
                BorderBrush = accent,
                Background = track,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = false,
                Template = DeadlineTrackTemplate
            };
            string clock = String.IsNullOrEmpty(item.DueTime) ? "" : " " + item.DueTime;
            string details = "到期日 " + dueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + clock + " · " + deadline.Label;
            if (!completed)
            {
                var plan = new TaskReminders.Plan(item, reminderOptions);
                if (plan.Start.HasValue) details += " · " + TaskReminders.LeadLabel(TaskReminders.Lead(item));
                else if (clock != "") details += " · 本机无定时提醒";
                if (plan.FollowUp.HasValue) details += "\n" + plan.FollowUpLabel;
            }
            if (!completed && deadline.DaysRemaining > 0 && deadline.DaysTotal > 0)
                details += String.Format(Chinese, " · 剩余 {0:P0}（{1}/{2} 天）",
                    deadline.FractionRemaining, deadline.DaysRemaining, deadline.DaysTotal);
            AutomationProperties.SetName(bar, item.Title + "：到期倒计时");
            AutomationProperties.SetHelpText(bar, details);

            var label = Text(deadline.Label + clock, 10, TaskEditor.Brush(0x28473F), FontWeights.SemiBold);
            var badge = Surface(track, 4, null);
            badge.Child = label;
            badge.Padding = new Thickness(5, 0, 5, 0);
            badge.Margin = new Thickness(7, 0, 0, 0);

            bar.ToolTip = badge.ToolTip = details;
            Place(row, bar, 2);
            Place(row, badge, 3);
        }

        private static ControlTemplate CreateDeadlineTrackTemplate()
        {
            var root = new FrameworkElementFactory(typeof(Grid));
            var track = new FrameworkElementFactory(typeof(Border), "PART_Track");
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(2.5));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(0.75));
            track.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            track.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            root.AppendChild(track);

            var indicator = new FrameworkElementFactory(typeof(Border), "PART_Indicator");
            indicator.SetValue(Border.CornerRadiusProperty, new CornerRadius(2.5));
            indicator.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            indicator.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            root.AppendChild(indicator);
            return new ControlTemplate(typeof(ProgressBar)) { VisualTree = root };
        }
    }
}
