using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    public sealed partial class TaskEditor : Window
    {
        private static readonly SolidColorBrush Ink = Brush(0x183C43);
        private static readonly SolidColorBrush Muted = Brush(0x47686C);
        private static readonly SolidColorBrush Accent = Brush(0x21756F);
        private static readonly SolidColorBrush Surface = Brush(0xFAFEFD);
        private static readonly SolidColorBrush Hover = Brush(0xE0F3F1);
        private static readonly SolidColorBrush Selected = Brush(0xD4EFEC);
        private static readonly SolidColorBrush Outline = Brush(0xAACFCB);
        private static readonly SolidColorBrush Error = Brush(0xA84F5E);

        private readonly TaskItem original;
        private CategoryColorProfile categoryColors;
        private readonly StatusProfile statuses;
        private readonly Func<Window, Tuple<CategoryColorProfile, string>> addCategory;
        private readonly bool isStep;
        private readonly List<TaskItem> subtasks;
        private readonly TextBox titleInput;
        private readonly Border titlePreview;
        private readonly TextBlock titleError;
        private readonly Button cardColorButton;
        private readonly Border cardColorSwatch;
        private readonly StackPanel customColorField;
        private readonly TextBox customColorInput;
        private readonly TextBlock customColorError;
        private readonly TaskCategory stepCategory;
        private readonly string stepCategoryId;
        private readonly ContentControl categorySelector;
        private bool categoryChosen;
        private readonly TextBlock categoryCaption;
        private List<CategoryDefinition> categoryChoices;
        private RadioButton[] categoryOptions;
        private ComboBox categoryPicker;
        private readonly RadioButton[] priorityOptions;
        private readonly RadioButton[] stateOptions;
        private readonly List<WorkflowStatus> statusChoices;
        private readonly ComboBox statusPicker;
        private readonly StackPanel stateField;
        private readonly StackPanel summaryField;
        private readonly TextBlock summaryText;
        private readonly StackPanel subtaskList;
        private readonly TextBox completionNoteInput;
        private readonly List<TaskNoteImage> completionImages;
        private readonly WrapPanel completionImagePreviews;
        private readonly DueDateInput dueDateInput;
        private string cardColorOverride;
        private bool addedSubtask;

        public TaskItem Result { get; private set; }
        public bool Deleted { get; private set; }

        public TaskEditor(Window owner, TaskItem item, bool isStep, DateTime? defaultDueDate, Priority defaultPriority, TaskCategory defaultCategory)
            : this(owner, item, isStep, defaultDueDate, defaultPriority, defaultCategory, new CategoryColorProfile())
        {
        }

        public TaskEditor(Window owner, TaskItem item, bool isStep, DateTime? defaultDueDate, Priority defaultPriority,
            TaskCategory defaultCategory, CategoryColorProfile categoryColors)
            : this(owner, item, isStep, defaultDueDate, defaultPriority, defaultCategory, categoryColors, new StatusProfile())
        {
        }

        public TaskEditor(Window owner, TaskItem item, bool isStep, DateTime? defaultDueDate, Priority defaultPriority,
            TaskCategory defaultCategory, CategoryColorProfile categoryColors, StatusProfile statuses)
            : this(owner, item, isStep, defaultDueDate, defaultPriority, defaultCategory, categoryColors, statuses, null, null)
        {
        }

        public TaskEditor(Window owner, TaskItem item, bool isStep, DateTime? defaultDueDate, Priority defaultPriority,
            TaskCategory defaultCategory, CategoryColorProfile categoryColors, StatusProfile statuses, string defaultCategoryId,
            Func<Window, Tuple<CategoryColorProfile, string>> addCategory, TaskItem draft = null, string warning = null,
            string categoryOrigin = null)
        {
            TaskItem preview = item ?? draft;
            original = item;
            subtasks = item == null ? new List<TaskItem>() : new List<TaskItem>(item.Steps);
            completionImages = item == null || item.CompletionImages == null
                ? new List<TaskNoteImage>() : new List<TaskNoteImage>(item.CompletionImages);
            this.categoryColors = categoryColors ?? new CategoryColorProfile();
            this.statuses = statuses ?? new StatusProfile();
            this.addCategory = addCategory;
            this.isStep = isStep;
            categoryChosen = item == null && categoryOrigin == CategorySelection.ManualOrigin;
            stepCategory = defaultCategory;
            stepCategoryId = defaultCategoryId;
            Color savedColor;
            if (item != null && TaskAppearance.TryParseNameColor(item.NameColor, out savedColor))
                cardColorOverride = TaskAppearance.NameColorHex(savedColor);
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = 382;
            MaxHeight = Math.Max(1, SystemParameters.WorkArea.Height - 16);
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                CornerRadius = new CornerRadius(22),
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                Child = new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Focusable = false,
                    Content = panel
                }
            };

            Title = (item == null ? "添加" : "编辑") + (isStep ? "子任务" : "任务");
            if (draft != null) Title = "从文字添加任务";
            var heading = new TextBlock
            {
                Text = Title,
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var header = new DockPanel { Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
            {
                if (args.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
            var close = CreateButton("×", Brushes.Transparent, Ink, Hover);
            close.Width = close.Height = 33;
            close.MinWidth = 0;
            close.FontSize = 22;
            close.Padding = new Thickness(0, 0, 0, 2);
            close.ToolTip = "关闭";
            AutomationProperties.SetName(close, "关闭");
            close.Click += delegate { DialogResult = false; };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(heading);
            panel.Children.Add(header);

            titleInput = new TextBox
            {
                Text = preview == null ? String.Empty : preview.Title,
                MaxLength = 120,
                FontSize = 16,
                MinHeight = 38,
                Padding = new Thickness(11, 7, 11, 7),
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CaretBrush = Ink,
                SelectionBrush = Brush(0x83CDC4),
                Template = CreateTextBoxTemplate()
            };
            AutomationProperties.SetName(titleInput, "名称");
            AutomationProperties.SetHelpText(titleInput, "文字底色随状态更新，外层卡片底色按分类或手动设置");
            titlePreview = new Border
            {
                Child = titleInput,
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(12)
            };
            AutomationProperties.SetName(titlePreview, "卡片底色预览");
            titleError = new TextBlock
            {
                Text = "请输入名称",
                Foreground = Error,
                Margin = new Thickness(0, 5, 0, 0),
                Visibility = Visibility.Collapsed
            };
            titleInput.TextChanged += delegate
            {
                if (titleError.Visibility == Visibility.Visible)
                {
                    titleError.Visibility = Visibility.Collapsed;
                    UpdateTitleColors();
                }
            };

            var titleField = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            var titleLabelRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            cardColorSwatch = CreateColorSwatch(Surface);
            var colorLabel = new StackPanel { Orientation = Orientation.Horizontal };
            colorLabel.Children.Add(cardColorSwatch);
            colorLabel.Children.Add(new TextBlock
            {
                Text = "卡片颜色 ▾",
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            cardColorButton = CreateButton("卡片颜色", Selected, Ink, Hover);
            cardColorButton.Content = colorLabel;
            cardColorButton.MinWidth = 0;
            cardColorButton.MinHeight = 22;
            cardColorButton.Padding = new Thickness(8, 1, 8, 1);
            AutomationProperties.SetName(cardColorButton, "卡片颜色");
            AutomationProperties.SetHelpText(cardColorButton, "更改卡片外层底色");
            DockPanel.SetDock(cardColorButton, Dock.Right);
            titleLabelRow.Children.Add(cardColorButton);
            titleLabelRow.Children.Add(new TextBlock
            {
                Text = "名称",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleField.Children.Add(titleLabelRow);
            titleField.Children.Add(titlePreview);
            titleField.Children.Add(titleError);

            customColorField = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            var customRow = new DockPanel();
            var dismissColor = CreateButton("×", Surface, Ink, Hover);
            dismissColor.MinWidth = 28;
            dismissColor.MinHeight = 28;
            dismissColor.Padding = new Thickness(0);
            dismissColor.Margin = new Thickness(5, 0, 0, 0);
            AutomationProperties.SetName(dismissColor, "关闭自定义颜色");
            dismissColor.Click += delegate { CloseCustomColor(); };
            DockPanel.SetDock(dismissColor, Dock.Right);
            customRow.Children.Add(dismissColor);
            var applyColor = CreateButton("应用", Selected, Accent, Hover);
            applyColor.MinWidth = 51;
            applyColor.MinHeight = 28;
            applyColor.Padding = new Thickness(7, 2, 7, 2);
            applyColor.Margin = new Thickness(5, 0, 0, 0);
            AutomationProperties.SetName(applyColor, "应用颜色");
            applyColor.Click += delegate { ApplyCustomColor(); };
            DockPanel.SetDock(applyColor, Dock.Right);
            customRow.Children.Add(applyColor);
            customRow.Children.Add(new TextBlock
            {
                Text = "卡片底色",
                FontSize = 12,
                Foreground = Muted,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            customColorInput = new TextBox
            {
                MaxLength = 12,
                FontFamily = new FontFamily("Consolas"),
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = CreateTextBoxTemplate()
            };
            AutomationProperties.SetName(customColorInput, "自定义颜色值");
            AutomationProperties.SetHelpText(customColorInput, "输入卡片底色 #RRGGBB，例如 #5A405F");
            customRow.Children.Add(customColorInput);
            customColorField.Children.Add(customRow);
            customColorError = new TextBlock
            {
                Text = "请输入六位卡片颜色值，例如 #5A405F",
                Foreground = Error,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            };
            customColorField.Children.Add(customColorError);
            customColorInput.TextChanged += delegate
            {
                customColorError.Visibility = Visibility.Collapsed;
                customColorInput.BorderBrush = Outline;
            };
            customColorInput.PreviewKeyDown += HandleCustomColorKey;
            titleField.Children.Add(customColorField);
            var colorMenu = CreateCardColorMenu();
            cardColorButton.ContextMenu = colorMenu;
            cardColorButton.Click += delegate { colorMenu.IsOpen = true; };

            panel.Children.Add(titleField);
            if (!isStep)
            {
                categorySelector = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var field = CreateField(draft == null || categoryOrigin == null ? "分类" :
                    "分类（" + categoryOrigin + " · " + this.categoryColors.Resolve(defaultCategory, defaultCategoryId).Name + "）",
                    CreateCategoryField());
                if (draft != null) categoryCaption = (TextBlock)field.Children[0];
                panel.Children.Add(field);
                RebuildCategorySelector(this.categoryColors.Resolve(item == null ? defaultCategory : item.Category,
                    item == null ? defaultCategoryId : item.CategoryId));
            }
            panel.Children.Add(CreateChoiceField("优先级", "priority", new[] { "普通", "中等", "紧急" },
                (int)(item == null ? defaultPriority : item.Priority), out priorityOptions));
            for (int index = 0; index < priorityOptions.Length; index++)
            {
                Color priorityFill = TaskAppearance.PriorityFill((Priority)index);
                Brush fill = Brush(priorityFill);
                Brush ink = Brush(TaskAppearance.NameInk(priorityFill));
                priorityOptions[index].Background = fill;
                priorityOptions[index].Foreground = ink;
                priorityOptions[index].Template = CreateChoiceTemplate(fill, ink);
            }
            statusChoices = this.statuses.Options();
            WorkflowStatus initialStatus = this.statuses.Resolve(item == null ? InitialState : item.State,
                item == null ? null : item.StatusId);
            int initialStatusIndex = statusChoices.FindIndex(status => status.Id == initialStatus.Id);
            if (initialStatusIndex < 0)
            {
                statusChoices.Insert(0, initialStatus);
                initialStatusIndex = 0;
            }
            if (statusChoices.Exists(status => status.IsCustom))
            {
                statusPicker = CreateColorPicker("状态", statusChoices.ConvertAll(status =>
                    new ColorPickerOption(status.Name, status.Fill)), initialStatusIndex);
                stateField = CreateField("状态", statusPicker);
                statusPicker.SelectionChanged += delegate { UpdateTitleColors(); };
            }
            else
            {
                stateField = CreateChoiceField("状态", "state", statusChoices.ConvertAll(status => status.Name).ToArray(),
                    initialStatusIndex, out stateOptions);
                for (int index = 0; index < stateOptions.Length; index++)
                {
                    Color fill = statusChoices[index].Fill;
                    stateOptions[index].Template = CreateChoiceTemplate(Brush(fill), Brush(TaskAppearance.NameInk(fill)));
                    stateOptions[index].Checked += delegate { UpdateTitleColors(); };
                }
            }
            panel.Children.Add(stateField);
            summaryText = new TextBlock
            {
                Foreground = Ink,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            summaryField = CreateField("状态", new Border
            {
                MinHeight = 36,
                Background = Selected,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 5, 10, 5),
                Child = summaryText
            });
            panel.Children.Add(summaryField);

            dueDateInput = new DueDateInput(item == null ? defaultDueDate : item.DueDate);
            panel.Children.Add(CreateField("到期日", dueDateInput));
            AddCaptureFields(panel, preview, warning, draft != null);
            const string completionNoteHint = "Ctrl+V 粘贴截图，Ctrl+Enter 换行，Enter 确认";
            completionNoteInput = new TextBox
            {
                Text = item == null ? String.Empty : item.CompletionNote ?? String.Empty,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MinHeight = 56,
                MaxHeight = 132,
                Padding = new Thickness(10, 5, 10, 5),
                VerticalContentAlignment = VerticalAlignment.Top,
                Foreground = Ink,
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                ToolTip = completionNoteHint,
                Template = CreateTextBoxTemplate()
            };
            AutomationProperties.SetName(completionNoteInput, "完成备注");
            AutomationProperties.SetHelpText(completionNoteInput, completionNoteHint);
            completionNoteInput.InputBindings.Add(new KeyBinding(EditingCommands.EnterParagraphBreak, Key.Enter, ModifierKeys.Control));
            completionNoteInput.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    args.Handled = true;
                    Save(sender, args);
                }
            };
            CommandManager.AddPreviewCanExecuteHandler(completionNoteInput, CanPasteCompletionNote);
            CommandManager.AddPreviewExecutedHandler(completionNoteInput, PasteCompletionNote);
            completionImagePreviews = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            foreach (TaskNoteImage image in completionImages)
                ShowCompletionImage(image);

            var completionNote = new StackPanel();
            completionNote.Children.Add(completionNoteInput);
            completionNote.Children.Add(new TextBlock
            {
                Text = "Ctrl+V 粘贴截图 · Ctrl+Enter 换行",
                FontSize = 11,
                Foreground = Muted,
                Margin = new Thickness(0, 4, 0, 0)
            });
            completionNote.Children.Add(completionImagePreviews);
            panel.Children.Add(CreateField("完成备注（选填）", completionNote));

            subtaskList = new StackPanel();
            var subtaskControls = new StackPanel();
            subtaskControls.Children.Add(subtaskList);
            var addSubtask = CreateButton("添加子任务", Selected, Accent, Hover);
            addSubtask.HorizontalAlignment = HorizontalAlignment.Left;
            addSubtask.MinHeight = 31;
            addSubtask.Click += delegate { EditSubtask(null); };
            subtaskControls.Children.Add(addSubtask);
            panel.Children.Add(CreateField("子任务", subtaskControls));
            panel.Children.Add(CreateFooter());

            RefreshSubtasks();
            Loaded += delegate
            {
                titleInput.Focus();
                titleInput.SelectAll();
            };
        }

        private WorkflowStatus SubtaskSummary()
        {
            WorkState state = TaskAppearance.RollupState(subtasks.Select(task => statuses.DisplayStatus(task).Kind));
            return statuses.Resolve(state, null);
        }

        private void EditSubtask(TaskItem task)
        {
            CategoryDefinition category = SelectedCategory;
            var editor = new TaskEditor(this, task, true, null, Priority.Normal, category.BaseCategory,
                categoryColors, statuses, category.Id, null);
            if (editor.ShowDialog() != true)
                return;

            if (editor.Deleted)
                subtasks.Remove(task);
            else if (task == null)
            {
                subtasks.Add(editor.Result);
                addedSubtask = true;
            }
            else
            {
                subtasks[subtasks.IndexOf(task)] = editor.Result;
                addedSubtask |= editor.addedSubtask;
            }
            RefreshSubtasks();
        }

        private void RefreshSubtasks()
        {
            subtaskList.Children.Clear();
            bool hasSubtasks = subtasks.Count > 0;
            stateField.Visibility = hasSubtasks ? Visibility.Collapsed : Visibility.Visible;
            summaryField.Visibility = hasSubtasks ? Visibility.Visible : Visibility.Collapsed;
            int completed = 0;
            foreach (TaskItem task in subtasks)
            {
                WorkflowStatus taskStatus = statuses.DisplayStatus(task);
                if (taskStatus.Kind == WorkState.Done)
                    completed++;

                var edit = CreateButton(task.Title, Surface, Ink, Hover);
                edit.Content = new TextBlock { Text = task.Title, TextTrimming = TextTrimming.CharacterEllipsis };
                edit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                edit.MinHeight = 30;
                edit.Padding = new Thickness(10, 3, 10, 3);
                edit.Margin = new Thickness(0, 0, 0, 5);
                edit.ToolTip = task.Title;
                AutomationProperties.SetName(edit, "编辑子任务：" + task.Title);
                edit.Click += delegate { EditSubtask(task); };
                subtaskList.Children.Add(edit);
            }
            if (hasSubtasks)
                summaryText.Text = SubtaskSummary().Name + " · " + completed + "/" + subtasks.Count + " 个子任务完成";
            UpdateTitleColors();
        }

        private CategoryDefinition SelectedCategory
        {
            get
            {
                if (isStep)
                    return categoryColors.Resolve(stepCategory, stepCategoryId);
                int index = categoryPicker == null ? SelectedIndex(categoryOptions) : categoryPicker.SelectedIndex;
                return categoryChoices[Math.Max(index, 0)];
            }
        }

        private FrameworkElement CreateCategoryField()
        {
            var row = new DockPanel();
            var add = CreateButton("＋", Selected, Accent, Hover);
            add.MinWidth = add.MinHeight = 36;
            add.FontSize = 17;
            add.Padding = new Thickness(0);
            add.Margin = new Thickness(6, 0, 0, 0);
            add.IsEnabled = addCategory != null;
            add.Opacity = add.IsEnabled ? 1 : .5;
            add.ToolTip = "新增分类";
            AutomationProperties.SetName(add, "新增分类");
            add.Click += AddCategory;
            DockPanel.SetDock(add, Dock.Right);
            row.Children.Add(add);
            row.Children.Add(categorySelector);
            return row;
        }

        private void AddCategory(object sender, RoutedEventArgs args)
        {
            if (addCategory == null)
                return;
            CategoryDefinition previous = SelectedCategory;
            Tuple<CategoryColorProfile, string> added = addCategory(this);
            if (added == null || added.Item1 == null)
                return;

            categoryColors = added.Item1;
            RebuildCategorySelector(categoryColors.Resolve(previous.BaseCategory, added.Item2));
            CategoryChosen();
        }

        private void CategoryChosen()
        {
            categoryChosen = true;
            if (categoryCaption != null)
                categoryCaption.Text = "分类（" + CategorySelection.ManualOrigin + " · " + SelectedCategory.Name + "）";
            UpdateTitleColors();
        }

        private void RebuildCategorySelector(CategoryDefinition selected)
        {
            categoryChoices = new List<CategoryDefinition>(categoryColors.Options());
            int selectedIndex = categoryChoices.FindIndex(category => category.Id == selected.Id);
            categoryOptions = null;
            categoryPicker = null;
            if (categoryChoices.Exists(category => category.IsCustom))
            {
                categoryPicker = CreateColorPicker("分类", categoryChoices.ConvertAll(category =>
                    new ColorPickerOption(category.Name, category.Fill)), selectedIndex);
                categoryPicker.SelectionChanged += delegate { CategoryChosen(); };
                categorySelector.Content = categoryPicker;
            }
            else
            {
                categorySelector.Content = CreateChoiceRow("分类", "category",
                    categoryChoices.ConvertAll(category => category.Name).ToArray(), selectedIndex, out categoryOptions);
                for (int index = 0; index < categoryOptions.Length; index++)
                {
                    RadioButton option = categoryOptions[index];
                    Color fill = categoryChoices[index].Fill;
                    option.Template = CreateChoiceTemplate(Brush(fill), Brush(TaskAppearance.NameInk(fill)));
                    option.ToolTip = categoryChoices[index].Name;
                    option.Checked += delegate { CategoryChosen(); };
                    option.Click += delegate { if (!categoryChosen) CategoryChosen(); };
                }
            }
        }

        private WorkState InitialState { get { return isStep ? WorkState.Todo : WorkState.Doing; } }

        private WorkflowStatus SelectedStatus
        {
            get
            {
                int index = statusPicker == null ? SelectedIndex(stateOptions) : statusPicker.SelectedIndex;
                return statusChoices[Math.Max(index, 0)];
            }
        }

        private static ComboBox CreateColorPicker(string accessibleName, List<ColorPickerOption> options, int selected)
        {
            var badge = new FrameworkElementFactory(typeof(Border));
            badge.SetBinding(Border.BackgroundProperty, new Binding("Background"));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            badge.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 4));
            badge.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            label.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground"));
            label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            badge.AppendChild(label);

            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding("Name")));
            var picker = new ComboBox
            {
                MinHeight = 36,
                MaxDropDownHeight = 255,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                BorderBrush = Outline,
                Background = Surface,
                Foreground = Ink,
                ItemContainerStyle = itemStyle,
                ItemTemplate = new DataTemplate(typeof(ColorPickerOption)) { VisualTree = badge },
                ItemsSource = options,
                SelectedIndex = Math.Max(selected, 0)
            };
            AutomationProperties.SetName(picker, accessibleName);
            TextSearch.SetTextPath(picker, "Name");
            return picker;
        }

        private sealed class ColorPickerOption
        {
            public string Name { get; private set; }
            public Brush Background { get; private set; }
            public Brush Foreground { get; private set; }

            public ColorPickerOption(string name, Color fill)
            {
                Name = name;
                Background = Brush(fill);
                Foreground = Brush(TaskAppearance.NameInk(fill));
            }
        }

        private void UpdateTitleColors()
        {
            Color cardFill = CurrentCardFill();
            Brush cardBrush = Brush(cardFill);
            titlePreview.Background = cardBrush;
            cardColorSwatch.Background = cardBrush;
            cardColorButton.ToolTip = (cardColorOverride == null ? "卡片底色按分类 · " : "手动设置的卡片底色 · ") +
                TaskAppearance.NameColorHex(cardFill);

            WorkflowStatus previewStatus = subtasks.Count > 0 ? SubtaskSummary() : SelectedStatus;
            Brush inkBrush = Brush(TaskAppearance.NameInk(previewStatus.Fill));
            titleInput.Background = Brush(previewStatus.Fill);
            titleInput.Foreground = inkBrush;
            titleInput.CaretBrush = inkBrush;
            titleInput.BorderBrush = titleError.Visibility == Visibility.Visible ? Error : Outline;
        }

        private Color CurrentCardFill()
        {
            CategoryDefinition category = SelectedCategory;
            return categoryColors.NameFill(category.BaseCategory, category.Id, cardColorOverride);
        }

        private ContextMenu CreateCardColorMenu()
        {
            var menu = new ContextMenu
            {
                Placement = PlacementMode.Bottom,
                PlacementTarget = cardColorButton,
                Background = Surface,
                Foreground = Ink,
                BorderBrush = Outline,
                FontFamily = FontFamily,
                FontSize = 13,
                Padding = new Thickness(2)
            };
            var automatic = new MenuItem { Header = "自动（按分类）", IsCheckable = true };
            automatic.Click += delegate { SetCardColor(null); };
            menu.Opened += delegate { automatic.IsChecked = cardColorOverride == null; };
            menu.Items.Add(automatic);
            menu.Items.Add(new Separator());
            AddCommonColorOptions(menu, SetCardColor);
            menu.Items.Add(new Separator());
            var custom = new MenuItem { Header = "自定义颜色…" };
            custom.Click += delegate
            {
                customColorInput.Text = TaskAppearance.NameColorHex(CurrentCardFill());
                customColorField.Visibility = Visibility.Visible;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    customColorInput.Focus();
                    customColorInput.SelectAll();
                }));
            };
            menu.Items.Add(custom);
            return menu;
        }

        internal static void AddCommonColorOptions(ContextMenu menu, Action<string> select)
        {
            AddColorOption(menu, "浅红", 0xFBE4EA, select);
            AddColorOption(menu, "浅橙", 0xFAEADB, select);
            AddColorOption(menu, "浅黄", 0xFFF0CB, select);
            AddColorOption(menu, "浅绿", 0xE2F2DF, select);
            AddColorOption(menu, "浅蓝", 0xE2F0FB, select);
            AddColorOption(menu, "浅紫", 0xEEE5FB, select);
        }

        private static void AddColorOption(ContextMenu menu, string label, int rgb, Action<string> select)
        {
            var brush = Brush(rgb);
            string hex = TaskAppearance.NameColorHex(brush.Color);
            var option = new MenuItem { Header = label, Icon = CreateColorSwatch(brush), ToolTip = hex };
            option.Click += delegate { select(hex); };
            menu.Items.Add(option);
        }

        private static Border CreateColorSwatch(Brush fill)
        {
            return new Border
            {
                Width = 13,
                Height = 13,
                Background = fill,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private void HandleCustomColorKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ApplyCustomColor();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseCustomColor();
            }
        }

        private bool ApplyCustomColor()
        {
            Color color;
            if (!TaskAppearance.TryParseNameColor(customColorInput.Text, out color))
            {
                customColorError.Visibility = Visibility.Visible;
                customColorInput.BorderBrush = Error;
                customColorInput.Focus();
                return false;
            }

            SetCardColor(TaskAppearance.NameColorHex(color));
            return true;
        }

        private void SetCardColor(string value)
        {
            cardColorOverride = value;
            CloseCustomColor();
            UpdateTitleColors();
        }

        private void CloseCustomColor()
        {
            if (customColorField.Visibility == Visibility.Visible)
            {
                customColorField.Visibility = Visibility.Collapsed;
                customColorError.Visibility = Visibility.Collapsed;
                customColorInput.BorderBrush = Outline;
                cardColorButton.Focus();
            }
        }

        private FrameworkElement CreateFooter()
        {
            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 20, 0, 0) };
            if (original != null)
            {
                var remove = CreateButton("删除", Brushes.Transparent, Error, Brush(0xFAE8E9));
                remove.MinWidth = 53;
                remove.Click += ConfirmDelete;
                row.Children.Add(remove);
            }
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(actions, Dock.Right);
            var cancel = CreateButton("取消", Surface, Ink, Hover);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(cancel);

            var save = CreateButton(original == null ? "添加" : "保存", Accent, Brushes.White, Brush(0x1C6762));
            save.IsDefault = true;
            save.Click += Save;
            actions.Children.Add(save);
            row.Children.Add(actions);
            return row;
        }

        private void Save(object sender, RoutedEventArgs args)
        {
            if (customColorField.Visibility == Visibility.Visible && !ApplyCustomColor())
                return;

            string title = titleInput.Text.Trim();
            if (title.Length == 0)
            {
                titleError.Visibility = Visibility.Visible;
                UpdateTitleColors();
                titleInput.Focus();
                return;
            }

            DateTime? dueDate;
            if (!dueDateInput.TryGetDate(out dueDate))
                return;

            string clock;
            if (!TryReadClock(dueDate, out clock)) return;

            bool hasSubtasks = subtasks.Count > 0;
            CategoryDefinition category = SelectedCategory;
            WorkflowStatus status = SelectedStatus;
            DateTime today = DateTime.Today;
            string completionNote = completionNoteInput.Text;
            Result = new TaskItem
            {
                Title = title,
                Category = category.BaseCategory,
                CategoryId = category.IsCustom ? category.Id : null,
                CategoryFeedback = !isStep && categoryChosen ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() :
                    original == null ? -1 : original.CategoryFeedback,
                NameColor = cardColorOverride,
                Priority = (Priority)SelectedIndex(priorityOptions),
                State = hasSubtasks ? (original == null ? InitialState : original.State) : status.Kind,
                StatusId = hasSubtasks ? (original == null ? null : original.StatusId) : status.IsCustom ? status.Id : null,
                DueDate = dueDate,
                DueTime = clock,
                ReminderEnabled = clock != null && reminderInput.IsChecked == true,
                ReminderLeadMinutes = clock == null ? 0 : SelectedLead,
                SourceText = FieldText(sourceInput),
                ContactName = FieldText(contactInput),
                Location = FieldText(locationInput),
                CreatedDate = (original == null ? null : original.CreatedDate) ?? today,
                ManualOrder = original == null ? null : original.ManualOrder,
                CompletedDate = original == null ? null : original.CompletedDate,
                CompletionNote = string.IsNullOrWhiteSpace(completionNote) ? null : completionNote,
                CompletionImages = completionImages.Count == 0 ? null : completionImages,
                Steps = subtasks,
                Expanded = original == null || original.Expanded || addedSubtask
            };
            if (original != null)
            {
                Result.Id = original.Id;
                Result.Reviews = original.Reviews;
                Result.ExtensionData = original.ExtensionData;
            }
            bool wasComplete = original != null && statuses.DisplayStatus(original).Kind == WorkState.Done;
            TaskCompletion.UpdateDate(Result, wasComplete, statuses, today);
            DialogResult = true;
        }

        private void ConfirmDelete(object sender, RoutedEventArgs args)
        {
            string kind = isStep ? "子任务" : "任务";
            if (AppDialog.Confirm(this, "删除" + kind, "删除「" + original.Title + "」？", "确认删除",
                original.Steps.Count > 0 ? "下属的子任务也会一起删除。" : null))
            {
                Deleted = true;
                DialogResult = true;
            }
        }

        private static StackPanel CreateField(string label, FrameworkElement control)
        {
            var field = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            field.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Muted,
                Margin = new Thickness(0, 0, 0, 6)
            });
            field.Children.Add(control);
            return field;
        }

        private static StackPanel CreateChoiceField(string label, string name, string[] choices, int selected, out RadioButton[] options)
        {
            return CreateField(label, CreateChoiceRow(label, name, choices, selected, out options));
        }

        private static UniformGrid CreateChoiceRow(string label, string name, string[] choices, int selected, out RadioButton[] options)
        {
            var row = new UniformGrid { Columns = choices.Length };
            var template = CreateChoiceTemplate();
            options = new RadioButton[choices.Length];
            for (int index = 0; index < choices.Length; index++)
            {
                var option = new RadioButton
                {
                    GroupName = name,
                    Content = choices[index],
                    IsChecked = index == selected || (index == 0 && (selected < 0 || selected >= choices.Length)),
                    Margin = new Thickness(0, 0, index == choices.Length - 1 ? 0 : 6, 0),
                    MinHeight = 36,
                    Padding = new Thickness(7, 3, 7, 3),
                    Background = Surface,
                    BorderBrush = Outline,
                    Foreground = Muted,
                    Cursor = Cursors.Hand,
                    Template = template
                };
                AutomationProperties.SetName(option, label + " " + choices[index]);
                options[index] = option;
                row.Children.Add(option);
            }
            return row;
        }

        private static int SelectedIndex(RadioButton[] options)
        {
            for (int index = 0; index < options.Length; index++)
            {
                if (options[index].IsChecked == true)
                    return index;
            }
            return 0;
        }

        internal static Button CreateButton(string text, Brush background, Brush foreground, Brush hovered)
        {
            var button = new Button
            {
                Content = text,
                Background = background,
                Foreground = foreground,
                BorderBrush = Brushes.Transparent,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(13, 4, 13, 4),
                MinWidth = 67,
                MinHeight = 37,
                Cursor = Cursors.Hand,
                Template = CreateButtonTemplate(hovered)
            };
            return button;
        }

        private static ControlTemplate CreateButtonTemplate(Brush hovered)
        {
            var border = CreateChrome(9);
            border.AppendChild(CreateContentPresenter(true));
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            template.Triggers.Add(ChromeTrigger(Control.IsMouseOverProperty, true, Border.BackgroundProperty, hovered));
            template.Triggers.Add(ChromeTrigger(Control.IsKeyboardFocusedProperty, true, Border.BorderBrushProperty, Ink));
            return template;
        }

        private static ControlTemplate CreateChoiceTemplate(Brush selectedFill = null, Brush selectedInk = null)
        {
            var border = CreateChrome(8);
            border.AppendChild(CreateContentPresenter(true));
            var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = border };
            template.Triggers.Add(ChromeTrigger(Control.IsMouseOverProperty, true, Border.BackgroundProperty, Hover));
            var selected = ChromeTrigger(ToggleButton.IsCheckedProperty, true, Border.BackgroundProperty, selectedFill ?? Selected);
            selected.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Chrome"));
            selected.Setters.Add(new Setter(TextElement.ForegroundProperty, selectedInk ?? Ink, "Chrome"));
            template.Triggers.Add(selected);
            template.Triggers.Add(ChromeTrigger(Control.IsKeyboardFocusedProperty, true, Border.BorderBrushProperty, Ink));
            return template;
        }

        internal static ControlTemplate CreateTextBoxTemplate()
        {
            var border = CreateChrome(10);
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var content = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            border.AppendChild(content);
            var template = new ControlTemplate(typeof(TextBox)) { VisualTree = border };
            template.Triggers.Add(ChromeTrigger(Control.IsKeyboardFocusedProperty, true, Border.BorderThicknessProperty, new Thickness(2)));
            return template;
        }

        internal static ControlTemplate CreateTodayTemplate()
        {
            var row = new FrameworkElementFactory(typeof(StackPanel));
            row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            row.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var box = new FrameworkElementFactory(typeof(Border), "Chrome");
            box.SetValue(FrameworkElement.WidthProperty, 17.0);
            box.SetValue(FrameworkElement.HeightProperty, 17.0);
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            box.SetValue(Border.BackgroundProperty, Surface);
            box.SetValue(Border.BorderBrushProperty, Outline);
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            var mark = new FrameworkElementFactory(typeof(TextBlock), "Mark");
            mark.SetValue(TextBlock.TextProperty, "✓");
            mark.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe UI Symbol"));
            mark.SetValue(TextBlock.FontSizeProperty, 12.0);
            mark.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            mark.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
            box.AppendChild(mark);
            row.AppendChild(box);
            var content = CreateContentPresenter(false);
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            row.AppendChild(content);

            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = row };
            template.Triggers.Add(ChromeTrigger(Control.IsMouseOverProperty, true, Border.BorderBrushProperty, Accent));
            var checkedTrigger = ChromeTrigger(ToggleButton.IsCheckedProperty, true, Border.BackgroundProperty, Accent);
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Chrome"));
            checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Mark"));
            template.Triggers.Add(checkedTrigger);
            template.Triggers.Add(ChromeTrigger(Control.IsKeyboardFocusedProperty, true, Border.BorderBrushProperty, Ink));
            return template;
        }

        private static FrameworkElementFactory CreateChrome(double radius)
        {
            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            return border;
        }

        private static FrameworkElementFactory CreateContentPresenter(bool centered)
        {
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            if (centered)
                content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            return content;
        }

        private static Trigger ChromeTrigger(DependencyProperty property, object value, DependencyProperty styleProperty, object styleValue)
        {
            var trigger = new Trigger { Property = property, Value = value };
            trigger.Setters.Add(new Setter(styleProperty, styleValue, "Chrome"));
            return trigger;
        }

        internal static SolidColorBrush Brush(int rgb)
        {
            return Brush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }

        internal static SolidColorBrush Brush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
