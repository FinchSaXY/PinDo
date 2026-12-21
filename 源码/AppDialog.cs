using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DeskCard
{
    internal sealed class AppDialog : Window
    {
        internal enum CloseChoice { Cancel, Minimize, Exit }

        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly Brush Hover = TaskEditor.Brush(0xE0F3F1);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private static readonly Brush Rose = TaskEditor.Brush(0x9A3949);
        private static readonly Brush RoseFill = TaskEditor.Brush(0xFAE8EC);
        private static readonly Brush RoseOutline = TaskEditor.Brush(0xE8BDC6);
        private bool choseMinimize;
        private bool keepReview;

        internal static bool? Review(Window owner, string title, string task, string detail, string undoLabel, bool canUndo)
        {
            var dialog = new AppDialog(owner, title, task, detail, undoLabel, false, true, canUndo);
            return dialog.ShowDialog() == true ? (bool?)dialog.keepReview : null;
        }

        internal static bool Confirm(Window owner, string title, string message, string confirmText, string detail = null)
        {
            return new AppDialog(owner, title, message, detail, confirmText).ShowDialog() == true;
        }

        internal static void Notice(Window owner, string title, string message, string detail = null)
        {
            new AppDialog(owner, title, message, detail, null).ShowDialog();
        }

        internal static CloseChoice ChooseClose(Window owner)
        {
            var dialog = new AppDialog(owner, "最小化或关闭",
                "最小化后，可以从右下角的小按钮或通知区域重新打开卡片。", null, "关闭程序", true);
            bool exit = dialog.ShowDialog() == true;
            return exit ? CloseChoice.Exit : dialog.choseMinimize ? CloseChoice.Minimize : CloseChoice.Cancel;
        }

        private AppDialog(Window owner, string title, string message, string detail, string confirmText,
            bool closeChoices = false, bool review = false, bool canUndo = true)
        {
            bool confirming = confirmText != null;
            Title = title;
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true;
            Width = 404;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new StackPanel { Margin = new Thickness(23, 20, 23, 21) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(22),
                Child = panel
            };
            panel.Children.Add(CreateHeader(confirming && !closeChoices && !review));
            var body = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            body.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (!String.IsNullOrWhiteSpace(detail))
            {
                body.Children.Add(new Border
                {
                    Background = Surface,
                    BorderBrush = Outline,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 9, 0, 0),
                    Child = new TextBlock
                    {
                        Text = detail,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Muted
                    }
                });
            }
            panel.Children.Add(new ScrollViewer
            {
                Content = body,
                MaxHeight = Math.Min(325, Math.Max(100, SystemParameters.WorkArea.Height - 150)),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            });

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            var dismiss = closeChoices
                ? TaskEditor.CreateButton("最小化", Accent, Brushes.White, TaskEditor.Brush(0x1C6762))
                : confirming
                    ? TaskEditor.CreateButton(review ? "稍后" : "取消", Surface, Ink, Hover)
                    : TaskEditor.CreateButton("确定", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            dismiss.MinWidth = 77;
            dismiss.IsCancel = !closeChoices;
            dismiss.IsDefault = true;
            if (closeChoices)
            {
                dismiss.Click += delegate { choseMinimize = true; DialogResult = false; };
                PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape)
                    {
                        e.Handled = true;
                        DialogResult = false;
                    }
                };
            }
            actions.Children.Add(dismiss);
            if (confirming)
            {
                dismiss.Margin = new Thickness(0, 0, 8, 0);
                var confirm = closeChoices
                    ? TaskEditor.CreateButton(confirmText, Surface, Ink, Hover)
                    : TaskEditor.CreateButton(confirmText, Rose, Brushes.White, TaskEditor.Brush(0x80303D));
                confirm.MinWidth = 94;
                confirm.IsEnabled = !review || canUndo;
                if (!confirm.IsEnabled) confirm.Opacity = .45;
                confirm.Click += delegate { DialogResult = true; };
                actions.Children.Add(confirm);
                if (review)
                {
                    var keep = TaskEditor.CreateButton("保留", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
                    keep.Margin = new Thickness(8, 0, 0, 0);
                    keep.MinWidth = 77;
                    keep.Click += delegate { keepReview = true; DialogResult = true; };
                    actions.Children.Add(keep);
                }
            }
            panel.Children.Add(actions);
            Loaded += delegate { dismiss.Focus(); };
        }

        private FrameworkElement CreateHeader(bool confirming)
        {
            var header = new DockPanel { Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
            {
                if (args.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
            var close = TaskEditor.CreateButton("×", Brushes.Transparent, Ink, Hover);
            close.Width = close.Height = close.MinHeight = 30;
            close.MinWidth = 0;
            close.FontSize = 22;
            close.Padding = new Thickness(0, 0, 0, 2);
            AutomationProperties.SetName(close, "关闭");
            close.ToolTip = "关闭";
            close.Click += delegate { DialogResult = false; };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);

            var icon = new Border
            {
                Width = 36,
                Height = 36,
                Background = confirming ? RoseFill : Hover,
                BorderBrush = confirming ? RoseOutline : Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new Path
                {
                    Data = Geometry.Parse(confirming
                        ? "M 9 2 L 17 16 L 1 16 Z M 9 6 L 9 10.5 M 9 13 L 9.01 13"
                        : "M 9 1.5 A 7.5 7.5 0 1 1 9 16.5 A 7.5 7.5 0 1 1 9 1.5 M 9 5 L 9.01 5 M 9 8 L 9 12.5"),
                    Width = 17,
                    Height = 17,
                    Stroke = confirming ? Rose : Accent,
                    StrokeThickness = 1.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            header.Children.Add(icon);
            header.Children.Add(new TextBlock
            {
                Text = Title,
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            return header;
        }
    }
}
