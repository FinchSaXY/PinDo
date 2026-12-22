using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private Popup captureResult;
        private DispatcherTimer resultTimer;

        // Only a deliberate click on the selection companion uses this route.
        // Pasting, keyboard shortcuts and browser input retain the preview editor.
        private void SaveSelection(string text)
        {
            if (String.IsNullOrWhiteSpace(text))
            {
                ShowCaptureResult("没有添加", "未读到选区。可复制后按 Ctrl+Alt+Shift+D。", null);
                return;
            }
            if (text.Length > QuickTaskParser.MaxLength)
            {
                ShowCaptureResult("没有添加", "请选取不超过 " + QuickTaskParser.MaxLength + " 个字符的内容。", null);
                return;
            }
            if (categoryColors.Options().Count == 0)
            {
                ShowCaptureResult("没有添加", "请先在 PinDo 里创建一个分类。", null);
                return;
            }
            TaskItem item;
            string warning;
            var now = DateTime.Now;
            try { item = QuickTaskParser.Parse(text, now, out warning); }
            catch (ArgumentException)
            {
                ShowCaptureResult("没有添加", "选中文字包含无法处理的字符。", null);
                return;
            }
            string origin;
            var id = CaptureCategory(item, items, categorySelection, categoryColors, out origin);
            var category = categoryColors.Resolve(TaskCategory.Work, id);
            TaskOrdering.ApplyCategory(item, category);
            item.CategoryFeedback = origin == CategorySelection.ManualOrigin
                ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : -1;
            item.State = WorkState.Doing;
            item.CreatedDate = now.Date;
            // An undated clock cannot be saved in the editor. Keep it in the
            // original message until a day is known, with no invented reminder.
            if (!item.DueDate.HasValue) item.DueTime = null;
            CommitTaskEdit(null, null, item, false);
            if (unsaved)
            {
                ShowCaptureResult("尚未保存", "请在 PinDo 中点击「保存失败」重试。", null);
                return;
            }

            string when = item.DueDate.HasValue ? item.DueDate.Value.ToString("M月d日") : "";
            if (!String.IsNullOrEmpty(item.DueTime)) when += " " + item.DueTime;
            var plan = new TaskReminders.Plan(item, reminderOptions);
            if (plan.Start.HasValue) when += " · " + TaskReminders.LeadLabel(TaskReminders.Lead(item));
            else if (item.ReminderEnabled) when += " · 本机无定时提醒";
            if (plan.FollowUp.HasValue) when += "\n" + plan.FollowUpLabel;
            if (!String.IsNullOrWhiteSpace(item.Location))
                when = String.IsNullOrWhiteSpace(when) ? item.Location : when + "\n" + item.Location;
            string detail = String.IsNullOrEmpty(warning) ? when : (when + "  " + warning).Trim();
            detail = origin + " · " + category.Name + (detail.Length == 0 ? "" : "\n" + detail);
            ShowCaptureResult("已添加  " + item.Title, detail, item.Id);
        }

        private void HideCaptureResult()
        {
            if (resultTimer != null) resultTimer.Stop();
            resultTimer = null;
            if (captureResult != null) captureResult.IsOpen = false;
            captureResult = null;
        }

        private void ShowCaptureResult(string heading, string detail, string taskId)
        {
            HideCaptureResult();
            var labels = new StackPanel { MaxWidth = 320 };
            labels.Children.Add(new TextBlock { Text = heading, Foreground = Paint("#F9FFFE"),
                FontFamily = FontFamily, FontSize = 13, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis });
            if (!String.IsNullOrWhiteSpace(detail))
                labels.Children.Add(new TextBlock { Text = detail, FontFamily = FontFamily, FontSize = 12,
                    Foreground = Paint("#D4EEE9"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(labels);
            if (taskId != null)
                row.Children.Add(new TextBlock { Text = "编辑", Foreground = Paint("#A4F4DD"),
                    VerticalAlignment = VerticalAlignment.Center, FontFamily = FontFamily, FontSize = 12,
                    Margin = new Thickness(16, 0, 0, 0) });
            var card = new Border { Background = Paint("#174747"), Padding = new Thickness(13, 9, 13, 9),
                CornerRadius = new CornerRadius(8), Child = row, Cursor = Cursors.Hand };
            bool pressed = false;
            card.MouseLeftButtonDown += delegate { pressed = true; };
            card.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!pressed) return;
                e.Handled = true;
                HideCaptureResult();
                if (taskId == null) return;
                RunTrayAction(delegate
                {
                    var current = items.FirstOrDefault(x => x.Id == taskId);
                    if (current == null) return;
                    Reveal();
                    if (!IsBackgroundMode) Edit(current, null);
                });
            };
            // This popup does not activate the card or move focus out of the source.
            captureResult = new Popup { Child = card, Placement = PlacementMode.MousePoint,
                HorizontalOffset = 10, VerticalOffset = 20, AllowsTransparency = true, StaysOpen = true };
            if (!offerMenu.IsEmpty && captureSource != null && !captureSource.IsDisposed)
            {
                var area = System.Windows.Forms.Screen.FromPoint(offerPoint).WorkingArea;
                double scale = captureSource.CompositionTarget.TransformToDevice.M11;
                card.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
                var size = new System.Drawing.Size((int)Math.Ceiling(card.DesiredSize.Width * scale),
                    (int)Math.Ceiling(card.DesiredSize.Height * scale));
                var box = SelectionPlacement.Feedback(offerMenu, area, scale, size);
                captureResult.Placement = PlacementMode.Absolute;
                captureResult.HorizontalOffset = box.X / scale;
                captureResult.VerticalOffset = box.Y / scale;
            }
            captureResult.IsOpen = true;
            resultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            resultTimer.Tick += delegate { HideCaptureResult(); };
            resultTimer.Start();
        }
    }
}
