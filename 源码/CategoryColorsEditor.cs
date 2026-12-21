using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed class CategoryColorsEditor : Window
    {
        private static readonly SolidColorBrush Ink = TaskEditor.Brush(0x183C43);
        private static readonly SolidColorBrush Muted = TaskEditor.Brush(0x47686C);
        private static readonly SolidColorBrush Accent = TaskEditor.Brush(0x21756F);
        private static readonly SolidColorBrush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly SolidColorBrush Hover = TaskEditor.Brush(0xE0F3F1);
        private static readonly SolidColorBrush Selected = TaskEditor.Brush(0xD4EFEC);
        private static readonly SolidColorBrush Outline = TaskEditor.Brush(0xAACFCB);
        private static readonly SolidColorBrush Error = TaskEditor.Brush(0xA84F5E);
        private CategoryColorProfile draft;
        private readonly bool addOnly;
        private readonly Func<Window, string, CategoryColorProfile> deleteCategory;
        private readonly StackPanel categoryRows;
        private readonly List<CategoryRow> rows = new List<CategoryRow>();
        private readonly TextBlock empty;
        private readonly TextBlock validation;
        private TextBox invalidInput;

        internal CategoryColorProfile Result { get; private set; }
        internal string CreatedCategoryId { get; private set; }

        internal CategoryColorsEditor(Window owner, CategoryColorProfile colors)
            : this(owner, colors, false)
        {
        }

        internal CategoryColorsEditor(Window owner, CategoryColorProfile colors, bool addOnly,
            Func<Window, string, CategoryColorProfile> deleteCategory = null)
        {
            draft = colors == null ? new CategoryColorProfile() : colors.Copy();
            this.addOnly = addOnly;
            this.deleteCategory = deleteCategory;
            Title = addOnly ? "新增分类" : "分类设置";
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            Width = 416;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new StackPanel { Margin = new Thickness(22, 19, 22, 20) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(22),
                Child = panel
            };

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
            close.Click += delegate { DialogResult = false; };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock
            {
                Text = Title,
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(header);
            var tools = new DockPanel { Margin = new Thickness(0, 6, 0, 11) };
            if (!addOnly)
            {
                var add = TaskEditor.CreateButton("＋ 新增分类", Selected, Accent, Hover);
                AutomationProperties.SetName(add, "新增分类");
                add.MinHeight = 29;
                add.Padding = new Thickness(9, 2, 9, 2);
                add.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(add, Dock.Right);
                add.Click += delegate { AddRow(null, true); };
                tools.Children.Add(add);
            }
            tools.Children.Add(new TextBlock
            {
                Text = addOnly ? "填写名称，点色块选择卡片默认色。" : "点色块修改分类的默认卡片颜色。",
                FontSize = 12,
                Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(tools);

            validation = new TextBlock
            {
                Foreground = Error,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap
            };
            categoryRows = new StackPanel();
            empty = new TextBlock
            {
                Text = "暂无分类",
                Foreground = Muted,
                Margin = new Thickness(0, 10, 0, 13),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            categoryRows.Children.Add(empty);
            panel.Children.Add(new ScrollViewer
            {
                Content = categoryRows,
                MaxHeight = Math.Min(340, Math.Max(100, SystemParameters.WorkArea.Height - 150)),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            if (addOnly)
                AddRow(null, false);
            else
                foreach (var definition in draft.Options())
                    AddRow(definition, false);
            panel.Children.Add(validation);
            panel.Children.Add(CreateActions());
            Loaded += delegate { if (rows.Count > 0) rows[0].Name.Focus(); };
        }

        private void AddRow(CategoryDefinition definition, bool focus)
        {
            string categoryName = definition == null ? "新分类" : definition.Name;
            Color fill = definition == null ? TaskAppearance.CategoryFill(TaskCategory.Work) : definition.Fill;
            var name = Input(categoryName + "名称", definition == null ? "" : definition.Name);
            name.ToolTip = "分类名称";
            name.TextChanged += delegate { ClearValidation(name); };

            var swatch = new ColorSwatchButton(fill, categoryName + "颜色")
            {
                Width = 88,
                Height = 31,
                Margin = new Thickness(8, 0, 0, 0)
            };
            var entry = new CategoryRow
            {
                Definition = definition,
                Name = name,
                ColorOverride = definition == null ? null : definition.ColorOverride
            };
            swatch.ColorChanged += delegate { entry.ColorOverride = TaskAppearance.NameColorHex(swatch.SelectedColor); };

            var row = new DockPanel();
            if (!addOnly)
            {
                var remove = TaskEditor.CreateButton("删除", Brushes.Transparent, Error, Hover);
                remove.MinWidth = 49;
                remove.MinHeight = 31;
                remove.Padding = new Thickness(6, 2, 6, 2);
                remove.Margin = new Thickness(5, 0, 0, 0);
                AutomationProperties.SetName(remove, "删除" + categoryName);
                remove.ToolTip = definition == null ? "移除这条新增记录" : "删除分类及其任务和子任务";
                remove.IsEnabled = definition == null || deleteCategory != null;
                remove.Click += delegate { DeleteRow(entry); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
            }
            DockPanel.SetDock(swatch, Dock.Right);
            row.Children.Add(swatch);
            row.Children.Add(WithPlaceholder(name, "分类名称", 9));

            entry.Surface = new Border
            {
                Child = row,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 7, 7, 7),
                Margin = new Thickness(0, 0, 0, 8)
            };
            rows.Add(entry);
            categoryRows.Children.Add(entry.Surface);
            empty.Visibility = Visibility.Collapsed;
            if (focus)
            {
                entry.Surface.BringIntoView();
                name.Focus();
            }
        }

        private void DeleteRow(CategoryRow row)
        {
            if (row.Definition != null)
            {
                CategoryColorProfile updated = deleteCategory(this, row.Definition.Id);
                if (updated == null)
                    return;
                draft = updated.Copy();
            }
            ClearValidation(row.Name);
            rows.Remove(row);
            categoryRows.Children.Remove(row.Surface);
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private FrameworkElement CreateActions()
        {
            var actions = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 9, 0, 0)
            };
            var cancel = TaskEditor.CreateButton("取消", Surface, Ink, Hover);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(cancel);
            var save = TaskEditor.CreateButton(addOnly ? "添加" : "保存",
                Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            save.IsDefault = true;
            save.Click += Save;
            actions.Children.Add(save);
            return actions;
        }

        private void Save(object sender, RoutedEventArgs args)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var changes = new List<CategoryRow>();
            foreach (CategoryRow row in rows)
            {
                row.NameValue = row.Name.Text.Trim();
                if (!addOnly && row.Definition == null && row.NameValue.Length == 0 && row.ColorOverride == null)
                    continue;
                if (row.NameValue.Length == 0)
                {
                    ShowValidation(row.Name, "请输入分类名称。");
                    return;
                }
                if (!names.Add(row.NameValue))
                {
                    ShowValidation(row.Name, "这个分类名称已被使用。");
                    return;
                }
                changes.Add(row);
            }

            var updated = draft.Copy();
            CategoryRow editing = null;
            string lastAdded = null;
            try
            {
                // Move renamed entries aside in the copy so two names can be exchanged in one save.
                foreach (CategoryRow row in changes)
                {
                    editing = row;
                    if (row.Definition != null && !String.Equals(row.Definition.Name, row.NameValue,
                        StringComparison.OrdinalIgnoreCase))
                        updated.Update(row.Definition.Id, Guid.NewGuid().ToString("N").Substring(0, 12), row.ColorOverride);
                }
                foreach (CategoryRow row in changes)
                {
                    editing = row;
                    if (row.Definition == null)
                        lastAdded = updated.Add(row.NameValue, row.ColorOverride).Id;
                    else
                        updated.Update(row.Definition.Id, row.NameValue, row.ColorOverride);
                }
            }
            catch (ArgumentException error)
            {
                ShowValidation(editing.Name, error.Message);
                return;
            }

            CreatedCategoryId = lastAdded;
            Result = updated;
            DialogResult = true;
        }

        private void ShowValidation(TextBox input, string message)
        {
            invalidInput = input;
            input.BorderBrush = Error;
            validation.Text = message;
            validation.Visibility = Visibility.Visible;
            input.BringIntoView();
            input.Focus();
        }

        private void ClearValidation(TextBox input)
        {
            if (invalidInput != input)
                return;
            invalidInput = null;
            input.BorderBrush = Outline;
            validation.Visibility = Visibility.Collapsed;
        }

        private static TextBox Input(string label, string value)
        {
            var input = new TextBox
            {
                Text = value,
                MaxLength = 12,
                MinHeight = 31,
                Padding = new Thickness(7, 1, 7, 1),
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                Template = TaskEditor.CreateTextBoxTemplate()
            };
            AutomationProperties.SetName(input, label);
            return input;
        }

        private static Grid WithPlaceholder(TextBox input, string value, int left)
        {
            var label = new TextBlock
            {
                Text = value,
                FontFamily = input.FontFamily,
                FontSize = 12,
                Foreground = Muted,
                Margin = new Thickness(left, 0, 0, 0),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            Action refresh = delegate
            {
                label.Visibility = String.IsNullOrWhiteSpace(input.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            input.TextChanged += delegate { refresh(); };
            refresh();
            var group = new Grid();
            group.Children.Add(input);
            group.Children.Add(label);
            return group;
        }

        private sealed class CategoryRow
        {
            public CategoryDefinition Definition;
            public TextBox Name;
            public Border Surface;
            public string NameValue;
            public string ColorOverride;
        }
    }
}
