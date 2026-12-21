using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskCard
{
    internal sealed class BoardTransferDialog : Window
    {
        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);

        internal string ImportPath { get; private set; }
        internal bool BackupRequested { get; private set; }
        internal bool BrowseRequested { get; private set; }

        internal BoardTransferDialog(Window owner, int rootCount, int stepCount, string candidateFile,
            string blockReason, string backupFolder)
        {
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            Title = "备份与迁移";
            Width = Math.Min(452, Math.Max(1, SystemParameters.WorkArea.Width - 16));
            MaxHeight = Math.Max(1, SystemParameters.WorkArea.Height - 16);
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new DockPanel { Margin = new Thickness(20, 16, 20, 18) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                CornerRadius = new CornerRadius(22), BorderBrush = Outline, BorderThickness = new Thickness(1),
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                Child = panel
            };

            var header = new DockPanel { Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
            {
                if (args.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            var close = TaskEditor.CreateButton("×", Brushes.Transparent, Ink, TaskEditor.Brush(0xD4EFEC));
            close.MinWidth = 0;
            close.Width = close.Height = 33;
            close.FontSize = 22;
            close.Padding = new Thickness(0, 0, 0, 2);
            close.ToolTip = "取消";
            close.IsCancel = true;
            AutomationProperties.SetName(close, "取消");
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock { Text = Title, FontSize = 22, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var body = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });

            bool hasTasks = rootCount > 0 || stepCount > 0;
            bool found = !String.IsNullOrWhiteSpace(candidateFile);
            bool allowed = String.IsNullOrWhiteSpace(blockReason);
            var backup = Section(body, "当前看板");
            Note(backup, hasTasks ? String.Format("{0} 项任务，{1} 项子任务", rootCount, stepCount)
                                  : allowed ? "看板还是空的，可以从旧版或备份中导入任务。" : "当前没有任务。", Muted);
            if (!String.IsNullOrWhiteSpace(backupFolder)) Note(backup, backupFolder, Muted);
            var controls = new WrapPanel();
            backup.Children.Add(controls);
            AddAction(controls, "立即备份", hasTasks, hasTasks, delegate
            {
                BackupRequested = true;
                DialogResult = true;
            });
            AddAction(controls, "打开备份目录", false, true, delegate
            {
                BrowseRequested = true;
                DialogResult = true;
            });

            var import = Section(body, "导入历史任务");
            if (!allowed)
                Note(import, blockReason, TaskEditor.Brush(0x9A3949));
            else
            {
                if (found) Note(import, "已找到旧版清单", Accent);
                Note(import, found ? candidateFile : "选择旧版 PinDo 程序或备份中的 tasks.json 文件。", Muted);
                Note(import, "选择后先预览，确认后才导入。所选程序不会运行。", Muted);
            }
            var actions = new WrapPanel();
            import.Children.Add(actions);
            if (found)
                AddAction(actions, "预览旧版清单", true, allowed, delegate { SelectSource(candidateFile); });
            AddAction(actions, found ? "选择其他文件" : "选择程序或任务文件", !found, allowed, ChooseFile);
        }

        private static StackPanel Section(Panel body, string title)
        {
            var group = new StackPanel();
            group.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new Border { Background = Surface, BorderBrush = Outline, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 12, 0, 0),
                Padding = new Thickness(14, 12, 12, 14), Child = group });
            return group;
        }

        private static void Note(Panel section, string text, Brush color)
        {
            section.Children.Add(new TextBlock { Text = text, Foreground = color, TextWrapping = TextWrapping.Wrap,
                LineHeight = 20, Margin = new Thickness(0, 5, 0, 0) });
        }

        private static void AddAction(Panel panel, string label, bool primary, bool enabled, Action action)
        {
            var button = primary ? TaskEditor.CreateButton(label, Accent, Brushes.White, TaskEditor.Brush(0x1C6762))
                : TaskEditor.CreateButton(label, TaskEditor.Brush(0xE0F3F1), Accent, TaskEditor.Brush(0xC5E9E4));
            button.Padding = new Thickness(13, 7, 13, 7);
            button.Margin = new Thickness(0, 10, 8, 0);
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1 : .48;
            if (enabled) button.Click += delegate { action(); };
            panel.Children.Add(button);
        }

        private void ChooseFile()
        {
            var picker = new OpenFileDialog
            {
                Title = "选择旧版程序或 tasks.json",
                Filter = "PinDo 程序和任务文件|PinDo*.exe;桌面任务卡片.exe;tasks.json|任务文件|tasks.json|PinDo 程序|PinDo*.exe;桌面任务卡片.exe",
                CheckFileExists = true, CheckPathExists = true, Multiselect = false, AddExtension = false,
                RestoreDirectory = true
            };
            if (picker.ShowDialog(this) != true) return;
            string name = Path.GetFileName(picker.FileName);
            if (!name.Equals("tasks.json", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("桌面任务卡片.exe", StringComparison.OrdinalIgnoreCase) &&
                !(name.StartsWith("PinDo", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            {
                AppDialog.Notice(this, "无法识别文件", "请选择旧版 PinDo 程序、桌面任务卡片.exe 或 tasks.json。");
                return;
            }
            SelectSource(picker.FileName);
        }

        private void SelectSource(string path)
        {
            ImportPath = path;
            DialogResult = true;
        }
    }
}
