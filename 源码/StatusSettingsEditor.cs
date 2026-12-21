using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed class StatusSettingsEditor : Window
    {
        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly Brush Hover = TaskEditor.Brush(0xDDF3EF);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);
        private static readonly WorkState[] Kinds =
            { WorkState.Todo, WorkState.Doing, WorkState.Waiting, WorkState.Done };
        private static readonly string[] KindNames = { "待开始", "进行中", "等待", "已完成" };

        private readonly StatusProfile draft;
        private readonly ComboBox picker;
        private readonly StackPanel statusFields;
        private readonly TextBlock emptyHint;
        private readonly TextBox name;
        private readonly ColorSwatchButton statusColor;
        private readonly ComboBox kind;
        private readonly Border preview;
        private readonly TextBlock previewTitle;
        private readonly TextBlock errorText;
        private readonly Button remove;
        private WorkflowStatus selected;
        private bool adding;
        private bool updatingSelection;

        internal StatusProfile Result { get; private set; }

        internal StatusSettingsEditor(Window owner, StatusProfile profile)
        {
            draft = profile.Copy();
            Title = "状态管理";
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = 434;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new StackPanel { Margin = new Thickness(23, 19, 23, 21) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = Outline,
                CornerRadius = new CornerRadius(22),
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                Child = panel
            };

            var heading = new DockPanel { Background = Brushes.Transparent };
            heading.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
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
            close.Click += delegate { DialogResult = false; };
            DockPanel.SetDock(close, Dock.Right);
            heading.Children.Add(close);
            heading.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(heading);

            var newButton = TaskEditor.CreateButton("＋ 新增状态", Hover, Accent, Surface);
            AutomationProperties.SetName(newButton, "新增状态");
            newButton.Margin = new Thickness(9, 0, 0, 0);
            newButton.Click += delegate { StartNewStatus(); };
            picker = MakeCombo("选择状态");
            picker.SelectionChanged += SelectStatus;
            panel.Children.Add(FieldWithAction(picker, newButton));

            emptyHint = new TextBlock
            {
                Text = "还没有状态。点「新增状态」即可添加。",
                Foreground = Muted,
                Margin = new Thickness(0, 14, 0, 0)
            };
            panel.Children.Add(emptyHint);
            statusFields = new StackPanel();
            panel.Children.Add(statusFields);

            name = MakeInput("状态名称");
            name.MaxLength = 12;
            statusFields.Children.Add(Field("名称", name));

            statusColor = new ColorSwatchButton(draft.Resolve(WorkState.Todo, null).Fill, "状态颜色")
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                MinWidth = 104
            };
            statusFields.Children.Add(Field("名称文字底色", statusColor));

            kind = MakeCombo("基础进度");
            AutomationProperties.SetHelpText(kind, "用于筛选和汇总子任务状态");
            for (int i = 0; i < Kinds.Length; i++)
                kind.Items.Add(new ComboBoxItem { Tag = Kinds[i], Content = KindNames[i] });
            statusFields.Children.Add(Field("基础进度", kind));

            previewTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold };
            preview = new Border
            {
                Padding = new Thickness(10, 4, 10, 4),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 13, 0, 0),
                Child = previewTitle
            };
            AutomationProperties.SetName(preview, "状态颜色预览");
            statusFields.Children.Add(preview);
            name.TextChanged += delegate { RefreshPreview(); };
            statusColor.ColorChanged += delegate { RefreshPreview(); };

            errorText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = TaskEditor.Brush(0xA84F5E),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(errorText);
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 15, 0, 0) };
            remove = TaskEditor.CreateButton("删除状态", Brushes.Transparent, TaskEditor.Brush(0xA84F5E),
                TaskEditor.Brush(0xFAE8E9));
            remove.ToolTip = "保存后，任务和子任务会保留，并显示该进度分组的默认状态。";
            remove.Click += delegate { RemoveSelectedStatus(); };
            AutomationProperties.SetName(remove, "删除状态");
            DockPanel.SetDock(remove, Dock.Left);
            footer.Children.Add(remove);
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var cancel = TaskEditor.CreateButton("取消", Surface, Ink, Hover);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            var save = TaskEditor.CreateButton("保存", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            save.IsDefault = true;
            save.Click += delegate
            {
                if (CommitCurrent())
                {
                    Result = draft;
                    DialogResult = true;
                }
            };
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(actions);
            panel.Children.Add(footer);

            ShowStatus(draft.Options().FirstOrDefault());
            Loaded += delegate
            {
                if (picker.IsEnabled)
                    picker.Focus();
                else
                    newButton.Focus();
            };
        }

        private void SelectStatus(object sender, SelectionChangedEventArgs args)
        {
            if (updatingSelection)
                return;
            var option = picker.SelectedItem as ComboBoxItem;
            if (option == null)
                return;
            string id = (string)option.Tag;
            bool discardEmptyAddition = adding && String.IsNullOrWhiteSpace(name.Text);
            if (!discardEmptyAddition && !CommitCurrent())
            {
                RefreshChoices();
                return;
            }
            foreach (var status in draft.Options())
                if (status.Id == id)
                {
                    ShowStatus(status);
                    return;
                }
        }

        private void StartNewStatus()
        {
            if (!CommitCurrent())
                return;
            selected = null;
            adding = true;
            remove.Visibility = Visibility.Collapsed;
            emptyHint.Visibility = Visibility.Collapsed;
            statusFields.Visibility = Visibility.Visible;
            RefreshChoices();
            statusColor.SelectedColor = draft.Resolve(WorkState.Doing, null).Fill;
            name.Text = "";
            SetKind(WorkState.Doing);
            kind.IsEnabled = true;
            RefreshPreview();
            name.Focus();
        }

        private void ShowStatus(WorkflowStatus status)
        {
            selected = status;
            adding = false;
            RefreshChoices();
            bool hasStatus = status != null;
            statusFields.Visibility = hasStatus ? Visibility.Visible : Visibility.Collapsed;
            remove.Visibility = statusFields.Visibility;
            emptyHint.Visibility = hasStatus ? Visibility.Collapsed : Visibility.Visible;
            errorText.Visibility = Visibility.Collapsed;
            if (!hasStatus)
                return;

            statusColor.SelectedColor = status.Fill;
            name.Text = status.Name;
            SetKind(status.Kind);
            kind.IsEnabled = status.IsCustom;
            RefreshPreview();
        }

        private void RemoveSelectedStatus()
        {
            if (selected == null)
                return;

            WorkState group = selected.Kind;
            draft.Remove(selected.Id);
            WorkflowStatus fallback = draft.Resolve(group, null);
            ShowStatus(fallback.Id.Length == 0 ? draft.Options().FirstOrDefault() : fallback);
            picker.Focus();
        }

        private void SetKind(WorkState value)
        {
            kind.SelectedIndex = Array.IndexOf(Kinds, value);
        }

        private void RefreshChoices()
        {
            updatingSelection = true;
            picker.Items.Clear();
            foreach (var status in draft.Options())
            {
                var option = new ComboBoxItem
                {
                    Content = status.Name,
                    Tag = status.Id
                };
                AutomationProperties.SetName(option, status.Name);
                picker.Items.Add(option);
                if (selected != null && status.Id == selected.Id)
                    picker.SelectedItem = option;
            }
            picker.IsEnabled = picker.Items.Count > 0;
            updatingSelection = false;
        }

        private bool CommitCurrent()
        {
            if (!adding && selected == null)
                return true;
            try
            {
                var group = (WorkState)((ComboBoxItem)kind.SelectedItem).Tag;
                string hex = TaskAppearance.NameColorHex(statusColor.SelectedColor);
                if (adding)
                    selected = draft.Add(name.Text, hex, group);
                else
                    draft.Update(selected.Id, name.Text, hex, group);
                adding = false;
                errorText.Visibility = Visibility.Collapsed;
                return true;
            }
            catch (ArgumentException error)
            {
                ShowError(error.Message);
                return false;
            }
            catch (InvalidOperationException error)
            {
                ShowError(error.Message);
                return false;
            }
        }

        private void ShowError(string message)
        {
            errorText.Text = message;
            errorText.Visibility = Visibility.Visible;
        }

        private void RefreshPreview()
        {
            Color color = statusColor.SelectedColor;
            preview.Background = TaskEditor.Brush(color);
            previewTitle.Foreground = TaskEditor.Brush(TaskAppearance.NameInk(color));
            previewTitle.Text = String.IsNullOrWhiteSpace(name.Text) ? "状态预览" : name.Text;
        }

        private static DockPanel FieldWithAction(FrameworkElement input, Button action)
        {
            var row = new DockPanel();
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
            row.Children.Add(input);
            return row;
        }

        private static StackPanel Field(string label, FrameworkElement control)
        {
            var field = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            field.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Muted,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 4)
            });
            field.Children.Add(control);
            return field;
        }

        private static TextBox MakeInput(string label)
        {
            var input = new TextBox
            {
                MinHeight = 37,
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4),
                Template = TaskEditor.CreateTextBoxTemplate(),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(input, label);
            return input;
        }

        private static ComboBox MakeCombo(string label)
        {
            var combo = new ComboBox
            {
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                MinHeight = 37,
                Padding = new Thickness(8, 4, 8, 4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(combo, label);
            return combo;
        }
    }
}
