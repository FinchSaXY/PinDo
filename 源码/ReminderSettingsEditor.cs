using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed class ReminderSettingsEditor : Window
    {
        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly Brush Hover = TaskEditor.Brush(0xE0F3F1);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);

        private readonly CheckBox meetings, scheduled, overdue;
        private readonly UniformGrid presets = new UniformGrid { Columns = 3 };
        internal ReminderOptions Result { get; private set; }

        internal ReminderSettingsEditor(Window owner, ReminderOptions options)
        {
            Result = options;
            Title = "提醒设置";
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = Math.Min(434, SystemParameters.WorkArea.Width);
            MaxHeight = Math.Max(1, SystemParameters.WorkArea.Height - 16);
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new DockPanel { Margin = new Thickness(21, 17, 21, 19) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                BorderThickness = new Thickness(1), BorderBrush = Outline, CornerRadius = new CornerRadius(22),
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                Child = panel
            };

            var header = new DockPanel { Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            var close = TaskEditor.CreateButton("×", Brushes.Transparent, Ink, Hover);
            close.Width = close.Height = close.MinHeight = 30;
            close.MinWidth = 0;
            close.FontSize = 22;
            close.Padding = new Thickness(0, 0, 0, 2);
            AutomationProperties.SetName(close, "关闭");
            close.Click += delegate { DialogResult = false; };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var actions = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var save = TaskEditor.CreateButton("保存", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            save.IsDefault = true;
            save.Click += delegate { Result = Selection; DialogResult = true; };
            DockPanel.SetDock(save, Dock.Right);
            actions.Children.Add(save);
            var cancel = TaskEditor.CreateButton("取消", Surface, Ink, Hover);
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right);
            actions.Children.Add(cancel);
            actions.Children.Add(Hint("未设日期不自动提醒。"));
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(actions);

            var body = new StackPanel();
            panel.Children.Add(new ScrollViewer
            {
                Content = body, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            body.Children.Add(Hint("仅对本机当前看板生效。请保持 PinDo 运行。"));
            presets.Margin = new Thickness(-3, 13, -3, 11);
            AddPreset("全部开启", ReminderOptions.All);
            AddPreset("仅会议", ReminderOptions.Meetings);
            AddPreset("全部关闭", ReminderOptions.None);
            body.Children.Add(presets);

            var list = new StackPanel();
            body.Children.Add(new Border
            {
                Background = Surface, BorderBrush = Outline, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 0, 14, 14), Child = list
            });
            meetings = AddOption(list, "会议与活动", "会议、讲座和培训按原设置提醒一次，开始后不再提醒。");
            scheduled = AddOption(list, "普通任务定时提醒", "按每项任务的设置，提前或到点提醒。");
            overdue = AddOption(list, "普通任务超时提醒",
                "定时任务超时 30 分钟后，仍未完成就提醒一次。\n只设日期的次日 09:00 提醒，写了时段的按下表提醒。");
            var periods = new UniformGrid { Columns = 5, Margin = new Thickness(25, 8, 0, 0) };
            foreach (string label in new[] { "早上/上午", "中午", "下午", "傍晚", "晚上" })
                periods.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Muted, TextAlignment = TextAlignment.Center });
            foreach (string time in new[] { "12:00", "14:00", "18:00", "20:00", "22:00" })
                periods.Children.Add(new TextBlock { Text = time, Foreground = Accent, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center });
            list.Children.Add(periods);

            Apply(options);
            Loaded += delegate { meetings.Focus(); };
        }

        private static TextBlock Hint(string label)
        {
            return new TextBlock { Text = label, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
                FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        }

        private CheckBox AddOption(StackPanel list, string title, string detail)
        {
            if (list.Children.Count > 0)
                list.Children.Add(new Border { Background = Hover, Height = 1, Margin = new Thickness(0, 12, 0, 0) });
            var check = new CheckBox
            {
                Content = title, Foreground = Ink, FontWeight = FontWeights.SemiBold, FontSize = 14,
                Cursor = Cursors.Hand, Template = TaskEditor.CreateTodayTemplate(), Margin = new Thickness(0, 12, 0, 0)
            };
            AutomationProperties.SetName(check, title);
            AutomationProperties.SetHelpText(check, detail);
            check.Click += delegate { HighlightPreset(); };
            list.Children.Add(check);
            var hint = Hint(detail);
            hint.Margin = new Thickness(25, 4, 0, 0);
            list.Children.Add(hint);
            return check;
        }

        private void AddPreset(string title, ReminderOptions value)
        {
            var button = TaskEditor.CreateButton(title, Surface, Accent, Hover);
            button.Margin = new Thickness(3, 0, 3, 0);
            button.MinHeight = 33;
            button.Tag = value;
            button.Click += delegate { Apply(value); };
            presets.Children.Add(button);
        }

        private ReminderOptions Selection
        {
            get
            {
                return (meetings.IsChecked == true ? ReminderOptions.Meetings : ReminderOptions.None)
                    | (scheduled.IsChecked == true ? ReminderOptions.Scheduled : ReminderOptions.None)
                    | (overdue.IsChecked == true ? ReminderOptions.Overdue : ReminderOptions.None);
            }
        }

        private void Apply(ReminderOptions value)
        {
            meetings.IsChecked = (value & ReminderOptions.Meetings) != 0;
            scheduled.IsChecked = (value & ReminderOptions.Scheduled) != 0;
            overdue.IsChecked = (value & ReminderOptions.Overdue) != 0;
            HighlightPreset();
        }

        private void HighlightPreset()
        {
            foreach (Button button in presets.Children)
            {
                bool active = (ReminderOptions)button.Tag == Selection;
                button.Background = active ? TaskEditor.Brush(0xD4EFEC) : Surface;
                button.BorderBrush = active ? Accent : Brushes.Transparent;
            }
        }
    }
}
