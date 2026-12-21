using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskCard
{
    internal static class BackgroundTransparency
    {
        internal const int Minimum = 20;
        internal const int ReferencePercent = 50;
        internal const int Default = ReferencePercent;
        internal const int Maximum = 85;

        internal static int Clamp(int value)
        {
            return Math.Max(Minimum, Math.Min(Maximum, value));
        }

        internal static byte Alpha(byte defaultAlpha, int transparency, int minimumAlpha = 0)
        {
            int adjustment = Clamp(transparency) - ReferencePercent;
            double distance = adjustment > 0 ? defaultAlpha - minimumAlpha : Byte.MaxValue - defaultAlpha;
            return (byte)Math.Round(defaultAlpha - adjustment * distance / ReferencePercent);
        }
    }

    internal sealed class BackgroundTransparencyDialog : Window
    {
        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly Brush Hover = TaskEditor.Brush(0xE0F3F1);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private readonly Slider slider;

        internal int Value { get { return (int)Math.Round(slider.Value); } }

        internal BackgroundTransparencyDialog(Window owner, int transparency)
        {
            Title = "背景透明度";
            Owner = owner;
            Topmost = owner.Topmost;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 360;
            FontFamily = owner.FontFamily;
            FontSize = 13;
            Foreground = Ink;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 19) };
            Content = new Border
            {
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(21),
                Child = panel
            };

            var header = new DockPanel();
            var close = TaskEditor.CreateButton("×", Brushes.Transparent, Ink, Hover);
            close.Width = close.Height = close.MinHeight = 29;
            close.MinWidth = 0;
            close.FontSize = 21;
            close.Padding = new Thickness(0, 0, 0, 2);
            close.Click += delegate { DialogResult = false; };
            AutomationProperties.SetName(close, "关闭");
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock
            {
                Text = Title,
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(header);
            panel.Children.Add(new TextBlock
            {
                Text = "向右拖动，背景模式下的卡片更透明。",
                Foreground = Muted,
                Margin = new Thickness(0, 7, 0, 12),
                TextWrapping = TextWrapping.Wrap
            });

            var setting = new DockPanel();
            var amount = new TextBlock
            {
                Foreground = Accent,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badge = new Border
            {
                Width = 51,
                Height = 29,
                CornerRadius = new CornerRadius(8),
                Background = Hover,
                Margin = new Thickness(12, 0, 0, 0),
                Child = amount
            };
            DockPanel.SetDock(badge, Dock.Right);
            setting.Children.Add(badge);
            slider = new Slider
            {
                Minimum = BackgroundTransparency.Minimum,
                Maximum = BackgroundTransparency.Maximum,
                Value = BackgroundTransparency.Clamp(transparency),
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                TickFrequency = 1,
                SmallChange = 1,
                LargeChange = 5,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(slider, Title);
            AutomationProperties.SetHelpText(slider, "数值越大，背景越透明。");
            amount.Text = Value.ToString(CultureInfo.InvariantCulture) + "%";
            slider.ValueChanged += delegate { amount.Text = Value.ToString(CultureInfo.InvariantCulture) + "%"; };
            setting.Children.Add(slider);
            panel.Children.Add(new Border
            {
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8, 9, 8),
                Child = setting
            });

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 15, 0, 0)
            };
            var cancel = TaskEditor.CreateButton("取消", Surface, Ink, Hover);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);
            var save = TaskEditor.CreateButton("保存", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            save.IsDefault = true;
            save.Click += delegate { DialogResult = true; };
            buttons.Children.Add(save);
            panel.Children.Add(buttons);
            Loaded += delegate { slider.Focus(); };
        }
    }
}
