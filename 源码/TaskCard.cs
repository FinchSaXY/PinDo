using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskCard
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool daily = args.Length == 1 && args[0] == "--daily";
            Application app = null;
            try
            {
                bool explicitData = args.Length == 2 && args[0] == "--data";
                string dataPath = explicitData
                    ? System.IO.Path.GetFullPath(args[1])
                    : DataLocation.DefaultTaskFile(AppDomain.CurrentDomain.BaseDirectory);

                string instanceKey;
                using (var hash = SHA256.Create())
                    instanceKey = Convert.ToBase64String(hash.ComputeHash(
                        Encoding.UTF8.GetBytes(dataPath.ToUpperInvariant()))).Replace('/', '_');

                bool newInstance;
                using (var activation = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DeskCard-Show-" + instanceKey))
                using (var instance = new Mutex(true, "Local\\DeskCard-" + instanceKey, out newInstance))
                {
                    if (daily)
                    {
                        try
                        {
                            if (newInstance && System.IO.File.Exists(dataPath))
                                BoardTransfer.ForProgram(dataPath).BackupForVersion(BoardTransfer.Version);
                            Environment.ExitCode = DailyUpdate.Submit(dataPath, instanceKey, newInstance);
                        }
                        finally { if (newInstance) instance.ReleaseMutex(); }
                        return;
                    }
                    app = new Application();
                    if (!newInstance)
                    {
                        activation.Set();
                        return;
                    }

                    try
                    {
                        BoardTransfer transfer = null;
                        if (!explicitData)
                        {
                            DataLocation.Prepare(dataPath, null);
                            transfer = BoardTransfer.ForProgram(dataPath);
                            transfer.BackupForVersion(BoardTransfer.Version);
                        }
                        var store = new TaskStore(dataPath);
                        var window = new TaskCardWindow(store, store.Load());
                        if (transfer != null) window.EnableBoardTransfer(transfer);
                        // Browser requests may open a draft only in the normal preview, never in a --data test process.
                        if (!explicitData) window.EnableBrowser();
                        var listener = ThreadPool.RegisterWaitForSingleObject(activation, delegate
                        {
                            window.Dispatcher.BeginInvoke(new Action(window.Reveal));
                        }, null, Timeout.Infinite, false);
                        try
                        {
                            using (var updates = new DailyUpdate(window, instanceKey))
                                app.Run(window);
                        }
                        finally
                        {
                            listener.Unregister(null);
                        }
                    }
                    finally
                    {
                        instance.ReleaseMutex();
                    }
                }
            }
            catch (Exception error)
            {
                if (daily) { Environment.ExitCode = DailyUpdate.Invalid; return; }
                if (app == null || !app.Dispatcher.HasShutdownStarted)
                    AppDialog.Notice(null, "无法打开卡片", AppBrand.Name + " 启动失败。", error.Message);
            }
        }
    }

    internal sealed partial class TaskCardWindow : Window
    {
        private enum ViewFilter { All, Today, Urgent, Status, Completed, Review }
        private enum CategoryDensity { Normal, Tight, Wrapped }

        [Flags]
        private enum ResizeSide { Left = 1, Right = 2, Bottom = 4, Top = 8 }

        private const double MinimumBoardWidth = 380;
        private const double MinimumBoardHeight = 320;
        private const string DefaultBoardTitle = "桌面任务 · 预览";
        private const string CategoryDragFormat = "DeskCard.CategoryId";
        private const string PinGeometry = "M 4 2 L 14 2 L 11 5 L 11 9 L 14 12 L 4 12 L 7 9 L 7 5 Z M 9 12 L 9 17";

        private static readonly Brush Clear = Brushes.Transparent;
        private static readonly Brush FocusOutline = Paint("#21756F");
        private static readonly Brush PinSelection = Paint("#91D7CD");
        private static readonly Brush PinSelectionInk = Paint("#134B46");
        private static readonly Brush Hover = Paint("#B8D5EEEB");
        private static readonly Brush RegularFrame = FrameBrush(236, 238);
        private static readonly Brush PassiveFrame = FrameBrush(102, 113);
        private static readonly Effect FrameShadow = MakeShadow(Color.FromRgb(44, 101, 106), 20, 2, .26);
        private static readonly Effect ContrastHalo = MakeShadow(Color.FromRgb(248, 255, 254), 4, 0, .96);
        private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        private readonly TaskStore store;
        private readonly List<TaskItem> items;
        private readonly BoardColors colors = new BoardColors();
        private CategoryColorProfile categoryColors;
        private StatusProfile statuses;
        private readonly Border frame;
        private readonly WrapPanel filterStrip;
        private readonly Grid categoryStrip;
        private readonly Grid reviewActions;
        private readonly WrapPanel categoryChips;
        private readonly ScrollViewer categoryScroll;
        private CategorySelection categorySelection;
        private readonly List<CategoryChip> categoryButtons = new List<CategoryChip>();
        private Button lastCategoryPress;
        private CategoryDensity? categoryDensity;
        private readonly StackPanel list;
        private readonly TextBlock dateText;
        private readonly TextBlock completionText;
        private readonly Button saveState;
        private readonly ScrollViewer scroll;
        private readonly DispatcherTimer dateTimer;
        private readonly TaskReminders reminders;
        private ReminderOptions reminderOptions = ReminderOptions.All;
        internal ReminderOptions LocalReminders { get { return reminderOptions; } }
        private readonly DispatcherTimer reminderTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly DispatcherTimer windowLayoutTimer;
        private readonly Grid board;
        private TaskCardTray trayIcon;
        private Button pinButton;
        private Button backgroundButton;
        private Button expandButton;
        private TextBlock launcherTitleLabel;
        private Button boardTitleButton;
        private TextBlock boardTitleLabel;
        private TextBox boardTitleInput;
        private string boardTitle = DefaultBoardTitle;
        private int backgroundTransparency = BackgroundTransparency.Default;
        private Rect boardBounds;
        private WindowLayout lastSavedLayout;
        private double? verticalRestoreTop;
        private double? verticalRestoreHeight;
        private bool boardWasTopmost;
        private bool collapsed;
        private DateTime today = DateTime.Today;
        private ViewFilter filter;
        private string filterStatusId;
        private bool unsaved;
        private string saveError;

        public TaskCardWindow(TaskStore store, List<TaskItem> items)
        {
            this.store = store;
            reminders = new TaskReminders(store);
            this.items = items;
            categoryColors = store.LoadCategoryColors();
            categorySelection = new CategorySelection(categoryColors.GetPinnedCategories());
            statuses = store.LoadStatuses();

            Title = AppBrand.Name;
            Icon = AppBrand.Large;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Foreground = colors.Ink;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            ShowInTaskbar = true;
            Activated += RestoreCollapsedBoard;
            AllowsTransparency = true;
            Background = Clear;
            UseLayoutRounding = true;
            RestoreInitialWindowLayout(store.LoadWindowLayout());
            boardTitle = categoryColors.BoardTitle ?? boardTitle;
            backgroundTransparency = categoryColors.SharedTransparency ?? backgroundTransparency;

            frame = Surface(BoardBackground(), 24, colors.FrameOutline);
            frame.Margin = new Thickness(8);
            frame.Padding = new Thickness(17, 15, 17, 10);
            frame.Effect = FrameShadow;
            board = new Grid();
            board.Children.Add(frame);
            Content = board;
            TextOptions.SetTextFormattingMode(board, TextFormattingMode.Display);

            var layout = new DockPanel { LastChildFill = true };
            frame.Child = layout;

            dateText = Text("", 12, colors.Muted);
            dateText.TextTrimming = TextTrimming.CharacterEllipsis;
            AddDocked(layout, Header(), Dock.Top);

            filterStrip = new WrapPanel { Orientation = Orientation.Horizontal };
            var filterFrame = Surface(colors.FilterSurface, 12, colors.Divider);
            filterFrame.Padding = new Thickness(3);
            filterFrame.Margin = new Thickness(0, 13, 0, 0);
            var filterScroll = new ScrollViewer
            {
                Content = filterStrip,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 87
            };
            filterScroll.Resources.Add(typeof(ScrollBar), ScrollBarStyle());
            filterFrame.Child = filterScroll;
            AddDocked(layout, filterFrame, Dock.Top);

            categoryStrip = Columns(Star, Auto);
            categoryStrip.Margin = new Thickness(0, 12, 0, 9);
            categoryChips = new WrapPanel { Orientation = Orientation.Horizontal };
            categoryScroll = new ScrollViewer
            {
                Content = categoryChips,
                MaxHeight = CategoryListHeight(Height),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            };
            categoryScroll.Resources.Add(typeof(ScrollBar), ScrollBarStyle());
            categoryScroll.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (e.WidthChanged)
                    UpdateCategoryDensity();
            };
            Place(categoryStrip, categoryScroll, 0);

            var categoryActions = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 0, 0, 0) };
            var addButton = ActionButton("添加任务", "+", true);
            addButton.Click += delegate { Edit(null, null); };
            InitializeQuickCapture(addButton);
            categoryActions.Children.Add(addButton);
            var moreLabel = Text("更多 ↓", 10, colors.Accent);
            var moreCategories = Button(moreLabel, "更多分类", Clear, Hover, 6);
            moreCategories.Height = 19;
            moreCategories.Visibility = Visibility.Collapsed;
            moreCategories.ToolTip = "继续查看分类，滚到底后可回到顶部";
            moreCategories.Click += delegate
            {
                if (categoryScroll.VerticalOffset >= categoryScroll.ScrollableHeight - 1)
                    categoryScroll.ScrollToTop();
                else
                    categoryScroll.PageDown();
            };
            categoryActions.Children.Add(moreCategories);
            categoryScroll.ScrollChanged += delegate
            {
                moreCategories.Visibility = categoryScroll.ScrollableHeight > 1 ? Visibility.Visible : Visibility.Collapsed;
                moreLabel.Text = categoryScroll.VerticalOffset >= categoryScroll.ScrollableHeight - 1 ? "顶部 ↑" : "更多 ↓";
            };
            Place(categoryStrip, categoryActions, 1);
            AddDocked(layout, categoryStrip, Dock.Top);
            reviewActions = CreateReviewActions();
            AddDocked(layout, reviewActions, Dock.Top);

            completionText = Text("", 11, colors.Muted);
            completionText.HorizontalAlignment = HorizontalAlignment.Right;
            completionText.TextTrimming = TextTrimming.CharacterEllipsis;
            completionText.ToolTip = "统计当前分类下没有子任务的条目，包含历史记录";
            var footer = Columns(Auto, Star);
            footer.Margin = new Thickness(0, 6, 0, 0);
            saveState = Button(null, "保存状态", Clear, Clear, 6);
            saveState.Padding = new Thickness(4, 4, 5, 4);
            saveState.Click += delegate { if (unsaved) Save(); else EditCloudSync(); };
            saveState.Focusable = false;
            ToolTipService.SetShowOnDisabled(saveState, true);
            Place(footer, saveState, 0);
            Place(footer, completionText, 1);
            AddDocked(layout, footer, Dock.Bottom);

            list = new StackPanel();
            scroll = new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            scroll.Resources.Add(typeof(ScrollBar), ScrollBarStyle());
            layout.Children.Add(scroll);
            AddResizeHandles();
            InitializeBackgroundMode();
            RebuildCategoryButtons();
            SizeChanged += delegate
            {
                if (!collapsed)
                {
                    categoryScroll.MaxHeight = CategoryListHeight(ActualHeight);
                    ScheduleWindowLayoutSave();
                }
            };
            LocationChanged += delegate { ScheduleWindowLayoutSave(); };

            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (!collapsed && !IsBackgroundMode && e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    Edit(null, null);
                }
            };
            windowLayoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            windowLayoutTimer.Tick += delegate
            {
                windowLayoutTimer.Stop();
                string ignored;
                SaveWindowLayout(out ignored);
            };
            Closing += HandleClosing;
            dateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            dateTimer.Tick += delegate { RefreshDate(); CheckDailyUpdates(); };
            reminderTimer.Tick += delegate { CheckReminders(); };
            Loaded += delegate
            {
                dateTimer.Start();
                RefreshDate();
                InitializeSync();
                InitializeFileRefresh();
                if (!SyncEnabled) CheckDailyUpdates();
                if (trayIcon == null)
                    trayIcon = new TaskCardTray(() => RunTrayAction(Reveal), () => RunTrayAction(CollapseToCorner),
                        () => RunTrayAction(Close), () => RunTrayAction(PasteTask));
                CheckReminders();
                reminderTimer.Start();
            };
            Closed += delegate
            {
                dateTimer.Stop();
                reminderTimer.Stop();
                StopFileRefresh();
                CloseSync();
                windowLayoutTimer.Stop();
                if (trayIcon != null)
                {
                    trayIcon.Dispose();
                    trayIcon = null;
                }
            };
            Render();
        }

        private Grid Header()
        {
            var header = Columns(Auto, Star, Auto, Auto, Auto, Auto, Auto);
            header.Background = Clear;
            header.Height = 51;
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed || e.ClickCount != 1)
                    return;

                double startTop = Top;
                DragMove();
                if (Math.Abs(Top - startTop) > 1)
                    ClearVerticalExpansion();
            };

            var logo = AppBrand.Mark(41);
            logo.Margin = new Thickness(0, 0, 11, 0);
            Place(header, logo, 0);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(CreateEditableBoardTitle());
            dateText.Margin = new Thickness(1, 2, 0, 0);
            text.Children.Add(dateText);
            Place(header, text, 1);

            pinButton = ChromeButton(PinGeometry, "窗口置顶");
            pinButton.Click += delegate
            {
                bool pinned = !Topmost;
                if (!PositionWindow(new WindowInteropHelper(this).Handle, pinned, 0))
                    return;
                Topmost = pinned;
            };
            RefreshPinAppearance();
            Place(header, pinButton, 2);
            backgroundButton = Button(Text(BackgroundButtonLabel, 11, colors.Accent, FontWeights.SemiBold), BackgroundButtonLabel + "，背景模式",
                colors.BackgroundButton, Hover, 7);
            backgroundButton.Height = 27;
            backgroundButton.MinWidth = 38;
            backgroundButton.Padding = new Thickness(8, 0, 8, 0);
            backgroundButton.Margin = new Thickness(3, 0, 3, 0);
            backgroundButton.ToolTip = "让鼠标穿过卡片，双击「" + BackgroundButtonLabel + "」恢复操作。置顶请点左侧图钉。";
            backgroundButton.Click += delegate { ToggleBackgroundMode(); };
            Place(header, backgroundButton, 3);
            var settingsButton = Button(Text("设置", 11, colors.Accent, FontWeights.SemiBold),
                "设置", colors.FilterSelection, Hover, 7);
            settingsButton.Height = 27;
            settingsButton.Margin = new Thickness(0, 0, 3, 0);
            settingsButton.Padding = new Thickness(6, 0, 6, 0);
            settingsButton.ToolTip = "分类、状态、提醒、背景、备份与迁移、坚果云同步";
            var settingsMenu = Dropdown(settingsButton);
            AddMenuAction(settingsMenu, "分类设置", EditCategoryColors);
            AddMenuAction(settingsMenu, "状态管理", EditStatuses);
            AddMenuAction(settingsMenu, "提醒设置", EditReminderSettings);
            AddBoardColorMenu(settingsMenu);
            AddMenuAction(settingsMenu, "背景透明度", EditBackgroundTransparency);
            AddMenuAction(settingsMenu, "坚果云同步", EditCloudSync);
            AddMenuAction(settingsMenu, "备份与迁移", EditBackupSettings);
            AddMenuAction(settingsMenu, "从剪贴板添加", PasteTask);
            rightClickMenu = AddMenuAction(settingsMenu, "划词右键：已关闭", SwitchSelectionMouse);
            rightClickMenu.ToolTip = "右击选中文字后点「添加到 PinDo」直接保存。微信中会尝试使用复制命令，可能更新剪贴板。保存的原文随任务同步。";
            captureMenu = AddMenuAction(settingsMenu, "划词浮钮：关闭", ToggleCaptureButton);
            StyleSettingsMenu(settingsMenu);
            Place(header, settingsButton, 4);
            var minimize = ChromeButton("M 3 3 L 13 13 M 7 13 L 13 13 L 13 7", "收起到右下角");
            minimize.Click += delegate { CollapseToCorner(); };
            Place(header, minimize, 5);
            var close = ChromeButton("M 3 3 L 13 13 M 13 3 L 3 13", "关闭");
            close.ToolTip = "最小化或关闭";
            close.Click += delegate { ChooseHowToClose(); };
            Place(header, close, 6);
            return header;
        }

        private Grid CreateEditableBoardTitle()
        {
            boardTitleLabel = Text(boardTitle, 24, colors.Ink, FontWeights.Bold);
            boardTitleLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            boardTitleButton = Button(boardTitleLabel, boardTitle, Clear, Hover, 5);
            boardTitleButton.HorizontalAlignment = HorizontalAlignment.Left;
            boardTitleButton.HorizontalContentAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetHelpText(boardTitleButton, "单击修改卡片标题");
            boardTitleButton.ToolTip = "单击修改标题 · " + boardTitle;

            boardTitleInput = new TextBox
            {
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = colors.Ink,
                Background = colors.FilterSelection,
                BorderBrush = FocusOutline,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2, 0, 2, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 60,
                Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetName(boardTitleInput, "卡片标题");
            boardTitleButton.Click += delegate
            {
                if (IsBackgroundMode || collapsed)
                    return;

                boardTitleInput.Text = boardTitle;
                boardTitleInput.Visibility = Visibility.Visible;
                boardTitleButton.Visibility = Visibility.Collapsed;
                boardTitleInput.Focus();
                boardTitleInput.SelectAll();
            };
            boardTitleInput.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape)
                    return;

                e.Handled = true;
                FinishBoardTitleEdit(e.Key == Key.Enter);
                boardTitleButton.Focus();
            };
            boardTitleInput.LostKeyboardFocus += delegate { FinishBoardTitleEdit(true); };

            var titleStrip = new Grid { Height = 32 };
            titleStrip.Children.Add(boardTitleButton);
            titleStrip.Children.Add(boardTitleInput);
            return titleStrip;
        }

        private void FinishBoardTitleEdit(bool commit)
        {
            if (boardTitleInput.Visibility != Visibility.Visible)
                return;

            string title = boardTitleInput.Text.Trim();
            boardTitleInput.Visibility = Visibility.Collapsed;
            boardTitleButton.Visibility = Visibility.Visible;
            if (!commit || title.Length == 0 || title == boardTitle)
                return;

            var updated = categoryColors.Copy();
            updated.BoardTitle = title;
            if (!SaveBoardAppearance(updated)) return;
            boardTitle = title;
            boardTitleLabel.Text = title;
            boardTitleButton.ToolTip = "单击修改标题 · " + title;
            AutomationProperties.SetName(boardTitleButton, title);
            UpdateLauncherTitle();
            ScheduleWindowLayoutSave();
        }

        private void UpdateLauncherTitle()
        {
            if (launcherTitleLabel == null)
                return;

            launcherTitleLabel.Text = boardTitle;
            expandButton.ToolTip = "展开「" + boardTitle + "」";
        }

        private void AddResizeHandles()
        {
            AddResizeHandle(ResizeSide.Top, HorizontalAlignment.Stretch, VerticalAlignment.Top,
                Double.NaN, 15, new Thickness(6, 0, 6, 0), Cursors.SizeNS,
                "拖动顶边调整高度，双击铺满或还原高度", null);
            AddResizeHandle(ResizeSide.Left, HorizontalAlignment.Left, VerticalAlignment.Stretch,
                12, Double.NaN, new Thickness(4, 17, 0, 22), Cursors.SizeWE, "拖动左边缘调整宽度", null);
            AddResizeHandle(ResizeSide.Right, HorizontalAlignment.Right, VerticalAlignment.Stretch,
                12, Double.NaN, new Thickness(0, 17, 4, 22), Cursors.SizeWE, "拖动右边缘调整宽度", null);
            AddResizeHandle(ResizeSide.Bottom, HorizontalAlignment.Stretch, VerticalAlignment.Bottom,
                Double.NaN, 13, new Thickness(24, 0, 24, 4), Cursors.SizeNS, "拖动底边调整高度", null);
            AddResizeHandle(ResizeSide.Left | ResizeSide.Bottom, HorizontalAlignment.Left, VerticalAlignment.Bottom,
                20, 20, new Thickness(4, 0, 0, 4), Cursors.SizeNESW, "拖动左下角调整大小", null);
            AddResizeHandle(ResizeSide.Right | ResizeSide.Bottom, HorizontalAlignment.Right, VerticalAlignment.Bottom,
                20, 20, new Thickness(0, 0, 4, 4), Cursors.SizeNWSE,
                "拖动右下角调整大小", "M 2 11 L 11 2 M 7 11 L 11 7");
        }

        private void AddResizeHandle(ResizeSide sides, HorizontalAlignment horizontal, VerticalAlignment vertical,
            double width, double height, Thickness margin, Cursor cursor, string label, string gripGeometry)
        {
            var visual = new FrameworkElementFactory(typeof(Border));
            visual.SetValue(Border.BackgroundProperty, sides == ResizeSide.Top ? Paint("#01000000") : Clear);
            if (gripGeometry != null)
            {
                var grip = new FrameworkElementFactory(typeof(Path));
                grip.SetValue(Path.DataProperty, Geometry.Parse(gripGeometry));
                grip.SetValue(Shape.StrokeProperty, Paint("#7BAAA9"));
                grip.SetValue(Shape.StrokeThicknessProperty, 1.2);
                grip.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
                grip.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
                grip.SetValue(Path.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                grip.SetValue(Path.VerticalAlignmentProperty, VerticalAlignment.Center);
                grip.SetValue(Path.MarginProperty, new Thickness(0, 0, 3, 3));
                visual.AppendChild(grip);
            }
            var handle = new Thumb
            {
                Width = width,
                Height = height,
                Margin = margin,
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical,
                Cursor = cursor,
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = visual },
                ToolTip = label
            };
            AutomationProperties.SetName(handle, label);
            if (sides == ResizeSide.Top)
            {
                handle.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (e.ClickCount != 2 || collapsed || IsBackgroundMode)
                        return;

                    e.Handled = true;
                    ToggleVerticalExpansion();
                };
            }

            var originalBounds = Rect.Empty;
            var workArea = Rect.Empty;
            var grabPosition = new Point();
            var grabScreenPosition = new Point();
            Matrix toDips = Matrix.Identity;
            handle.DragStarted += delegate(object sender, DragStartedEventArgs e)
            {
                var source = PresentationSource.FromVisual(handle);
                if (collapsed || IsBackgroundMode || source == null || source.CompositionTarget == null)
                    return;

                originalBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
                workArea = CurrentWorkArea();
                grabPosition = new Point(e.HorizontalOffset, e.VerticalOffset);
                grabScreenPosition = handle.PointToScreen(grabPosition);
                toDips = source.CompositionTarget.TransformFromDevice;
            };
            handle.DragDelta += delegate(object sender, DragDeltaEventArgs e)
            {
                if (originalBounds.IsEmpty || collapsed || IsBackgroundMode)
                    return;

                Point screenPosition = handle.PointToScreen(grabPosition + new Vector(e.HorizontalChange, e.VerticalChange));
                ResizeBoard(sides, originalBounds, workArea, toDips.Transform(screenPosition - grabScreenPosition));
            };
            handle.DragCompleted += delegate { originalBounds = Rect.Empty; };
            board.Children.Add(handle);
        }

        private void ResizeBoard(ResizeSide sides, Rect original, Rect workArea, Vector change)
        {
            double minimumWidth = Math.Min(MinimumBoardWidth, workArea.Width);
            double minimumHeight = Math.Min(MinimumBoardHeight, workArea.Height);
            if ((sides & ResizeSide.Left) != 0)
            {
                double width = LimitSize(original.Width - change.X, minimumWidth, original.Right - workArea.Left);
                Width = width;
                Left = original.Right - width;
            }
            else if ((sides & ResizeSide.Right) != 0)
            {
                Width = LimitSize(original.Width + change.X, minimumWidth, workArea.Right - original.Left);
            }

            if ((sides & ResizeSide.Top) != 0)
            {
                double height = LimitSize(original.Height - change.Y, minimumHeight, original.Bottom - workArea.Top);
                SetManualBoardHeight(original.Bottom - height, height);
            }
            else if ((sides & ResizeSide.Bottom) != 0)
            {
                double height = LimitSize(original.Height + change.Y, minimumHeight, workArea.Bottom - original.Top);
                SetManualBoardHeight(original.Top, height);
            }
        }

        private void SetManualBoardHeight(double top, double height)
        {
            if (top == Top && height == Height)
                return;

            ClearVerticalExpansion();
            Top = top;
            Height = height;
        }

        private void ToggleVerticalExpansion()
        {
            Rect workArea = CurrentWorkArea();
            Rect bounds = ExpandedWindowBounds();
            bool fillsHeight = Math.Abs(bounds.Top - workArea.Top) <= 1 &&
                Math.Abs(bounds.Height - workArea.Height) <= 1;
            if (fillsHeight)
            {
                if (!verticalRestoreHeight.HasValue)
                    return;

                double height = LimitSize(verticalRestoreHeight.Value,
                    Math.Min(MinimumBoardHeight, workArea.Height), workArea.Height);
                double top = LimitSize(verticalRestoreTop.Value, workArea.Top, workArea.Bottom - height);
                SetManualBoardHeight(top, height);
                return;
            }

            verticalRestoreTop = bounds.Top;
            verticalRestoreHeight = bounds.Height;
            Top = workArea.Top;
            Height = workArea.Height;
            ScheduleWindowLayoutSave();
        }

        private void ClearVerticalExpansion()
        {
            if (!verticalRestoreHeight.HasValue)
                return;

            verticalRestoreTop = null;
            verticalRestoreHeight = null;
            ScheduleWindowLayoutSave();
        }

        private static double LimitSize(double requested, double minimum, double maximum)
        {
            return Math.Max(minimum, Math.Min(requested, maximum));
        }

        private void RestoreInitialWindowLayout(WindowLayout saved)
        {
            Rect workArea = SystemParameters.WorkArea;
            if (saved == null)
            {
                Width = Math.Min(444, workArea.Width);
                Height = Math.Min(618, workArea.Height);
                Left = Math.Max(workArea.Left, workArea.Right - Width - 18);
                Top = Math.Min(workArea.Top + 18, workArea.Bottom - Height);
                return;
            }

            lastSavedLayout = saved;
            disableRightClick = saved.DisableRightClick;
            reminderOptions = ReminderOptions.All & ~(ReminderOptions)saved.MutedReminders;
            backgroundTransparency = BackgroundTransparency.Clamp(saved.BackgroundTransparency ?? BackgroundTransparency.Default);
            if (!String.IsNullOrWhiteSpace(saved.BoardTitle))
                boardTitle = saved.BoardTitle.Trim();
            if (saved.HasVerticalRestore)
            {
                verticalRestoreTop = saved.RestoreTop;
                verticalRestoreHeight = saved.RestoreHeight;
            }
            double virtualWidth = Math.Max(workArea.Width, SystemParameters.VirtualScreenWidth);
            double virtualHeight = Math.Max(workArea.Height, SystemParameters.VirtualScreenHeight);
            Width = Math.Min(saved.Width, virtualWidth);
            Height = Math.Min(saved.Height, virtualHeight);
            double virtualLeft = SystemParameters.VirtualScreenLeft;
            double virtualTop = SystemParameters.VirtualScreenTop;
            Left = LimitSize(saved.Left, virtualLeft, virtualLeft + virtualWidth - 1);
            Top = LimitSize(saved.Top, virtualTop, virtualTop + virtualHeight - 1);
            SourceInitialized += delegate { FitWindowToMonitor(); };
        }

        private void FitWindowToMonitor()
        {
            Rect workArea = CurrentWorkArea();
            Width = LimitSize(Width, Math.Min(MinimumBoardWidth, workArea.Width), workArea.Width);
            Left = LimitSize(Left, workArea.Left, workArea.Right - Width);
            if (verticalRestoreHeight.HasValue)
            {
                Top = workArea.Top;
                Height = workArea.Height;
            }
            else
            {
                Height = LimitSize(Height, Math.Min(MinimumBoardHeight, workArea.Height), workArea.Height);
                Top = LimitSize(Top, workArea.Top, workArea.Bottom - Height);
            }
        }

        private Rect ExpandedWindowBounds()
        {
            if (collapsed)
                return boardBounds;
            if (WindowState != WindowState.Normal && !RestoreBounds.IsEmpty)
                return RestoreBounds;
            return new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        }

        private void ScheduleWindowLayoutSave()
        {
            if (!IsLoaded || collapsed)
                return;
            windowLayoutTimer.Stop();
            windowLayoutTimer.Start();
        }

        private bool SaveWindowLayout(out string error)
        {
            error = null;
            Rect bounds = ExpandedWindowBounds();
            var layout = new WindowLayout(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                verticalRestoreTop, verticalRestoreHeight, boardTitle == DefaultBoardTitle ? null : boardTitle,
                backgroundTransparency == BackgroundTransparency.Default ? (int?)null : backgroundTransparency)
                { DisableRightClick = disableRightClick, MutedReminders = (int)(ReminderOptions.All & ~reminderOptions) };
            if (layout.Matches(lastSavedLayout))
                return true;

            try
            {
                store.SaveWindowLayout(layout);
                lastSavedLayout = layout;
                return true;
            }
            catch (Exception failure)
            {
                error = failure.Message;
                return false;
            }
        }

        private void ChooseHowToClose()
        {
            switch (AppDialog.ChooseClose(this))
            {
                case AppDialog.CloseChoice.Minimize:
                    CollapseToCorner();
                    break;
                case AppDialog.CloseChoice.Exit:
                    Close();
                    break;
            }
        }

        private void EditReminderSettings()
        {
            var editor = new ReminderSettingsEditor(this, reminderOptions);
            if (editor.ShowDialog() != true || editor.Result == reminderOptions) return;
            var previous = reminderOptions;
            reminderOptions = editor.Result;
            string error;
            if (!SaveWindowLayout(out error))
            {
                reminderOptions = previous;
                AppDialog.Notice(this, "提醒设置", "未能保存提醒设置，已保留原设置。", error);
                return;
            }
            Render();
            CheckReminders();
        }

        private void CheckReminders()
        {
            if (trayIcon == null) return;
            var now = DateTime.Now;
            // Aim for the next minute boundary. Reschedule on each tick to avoid clock drift.
            reminderTimer.Interval = TimeSpan.FromMilliseconds(60050 - now.Second * 1000 - now.Millisecond);
            trayIcon.Remind(reminders.Collect(items, statuses, now, reminderOptions));
        }

        private void RunTrayAction(Action action)
        {
            Window target = this;
            Window owned;
            while ((owned = target.OwnedWindows.Cast<Window>().LastOrDefault(window => window.IsVisible)) != null)
                target = owned;

            if (target == this)
                action();
            else
                target.Activate();
        }

        private void CollapseToCorner()
        {
            if (collapsed)
                return;
            ExitBackgroundMode();
            if (IsBackgroundMode)
                return;

            FinishBoardTitleEdit(true);
            Rect workArea = CurrentWorkArea();
            boardBounds = ExpandedWindowBounds();
            boardWasTopmost = Topmost;
            collapsed = true;

            if (expandButton == null)
            {
                var label = Columns(Auto, Star, Auto);
                label.Margin = new Thickness(9, 0, 9, 0);
                var icon = AppBrand.Mark(19);
                icon.Margin = new Thickness(0, 0, 7, 0);
                Place(label, icon, 0);
                launcherTitleLabel = Text(boardTitle, 12, colors.Ink, FontWeights.SemiBold);
                launcherTitleLabel.TextTrimming = TextTrimming.CharacterEllipsis;
                Place(label, launcherTitleLabel, 1);
                var chevron = DrawIcon("M 2 10 L 7 5 L 12 10", 9, colors.Accent);
                chevron.Margin = new Thickness(7, 0, 0, 0);
                Place(label, chevron, 2);
                expandButton = Button(label, "展开 " + AppBrand.Name, Paint("#F4FBFFFE"), Paint("#F0D5EEEB"), 13);
                expandButton.HorizontalAlignment = HorizontalAlignment.Stretch;
                expandButton.VerticalAlignment = VerticalAlignment.Stretch;
                expandButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                UpdateLauncherTitle();
                expandButton.Click += delegate { Reveal(); };
            }

            var flyout = Surface(Paint("#E7D6ECEC"), 15, colors.Outline);
            flyout.Padding = new Thickness(2);
            flyout.Margin = new Thickness(4);
            flyout.Child = expandButton;
            Content = flyout;
            Width = 140;
            Height = 46;
            Left = Math.Max(workArea.Left, workArea.Right - Width - 10);
            Top = Math.Max(workArea.Top, workArea.Bottom - Height - 10);
            Topmost = true;
            expandButton.Focus();
        }

        private void RestoreCollapsedBoard(object sender, EventArgs args)
        {
            if (!collapsed) return;
            // Allow Windows to finish restoring a minimized window before resizing it.
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (collapsed && IsActive && IsVisible && IsEnabled && WindowState == WindowState.Normal &&
                    !IsBackgroundMode && !OwnedWindows.Cast<Window>().Any(window => window.IsVisible))
                    Reveal();
            }));
        }

        internal void Reveal()
        {
            ExitBackgroundMode();
            if (IsBackgroundMode)
                return;

            if (collapsed)
            {
                collapsed = false;
                ((Border)Content).Child = null;
                Width = boardBounds.Width;
                Height = boardBounds.Height;
                Left = boardBounds.Left;
                Top = boardBounds.Top;
                Content = board;
                Topmost = boardWasTopmost;
            }
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
        }

        private Rect CurrentWorkArea()
        {
            var source = PresentationSource.FromVisual(this) as HwndSource;
            if (source == null)
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                if (handle != IntPtr.Zero)
                    source = HwndSource.FromHwnd(handle);
            }
            if (source == null || source.CompositionTarget == null)
                return SystemParameters.WorkArea;

            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr monitor = MonitorFromWindow(source.Handle, 2);
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                return SystemParameters.WorkArea;

            Matrix toDips = source.CompositionTarget.TransformFromDevice;
            return new Rect(toDips.Transform(new Point(info.Work.Left, info.Work.Top)),
                toDips.Transform(new Point(info.Work.Right, info.Work.Bottom)));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor, Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        private void Render(bool resetScroll = false)
        {
            dateText.Text = today.ToString("M月d日 · dddd", Chinese);
            RenderFilters();
            UpdateCategoryButtons();
            list.Children.Clear();

            var byCategory = items.Where(item => (filter == ViewFilter.Review || InCategory(item)) && Matches(item, filter, filterStatusId))
                .ToLookup(item => CategoryOf(item).Id);
            var groups = categoryColors.Options().Where(group => byCategory.Contains(group.Id)).ToList();
            for (int index = 0; index < groups.Count; index++)
            {
                CategoryDefinition group = groups[index];
                if (groups.Count > 1)
                    list.Children.Add(CategoryHeading(group, index == 0));

                var ordered = TaskOrdering.InDisplayOrder(byCategory[group.Id], statuses);
                foreach (TaskItem item in ordered)
                    list.Children.Add(TaskRow(item, null));
            }

            if (list.Children.Count == 0)
                list.Children.Add(EmptyState());

            if (resetScroll)
                scroll.ScrollToTop();

            var tasks = items.Where(InCategory)
                .SelectMany(item => item.SelfAndDescendants())
                .Where(item => item.Steps.Count == 0)
                .ToList();
            completionText.Text = tasks.Count == 0 ? "" :
                "已完成  " + tasks.Count(IsComplete) + " / " + tasks.Count;
            RenderSaveState();
        }

        private void RenderFilters()
        {
            filterStrip.Children.Clear();
            int reviews = items.SelectMany(t => t.SelfAndDescendants()).Count(t => DailyReview.Latest(t) != null);
            if (reviews > 0)
                AddReviewTab(reviews);
            else if (filter == ViewFilter.Review)
                SelectFilter(ViewFilter.All);
            bool reviewing = reviews > 0 && filter == ViewFilter.Review;
            reviewActions.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
            categoryStrip.Visibility = reviewing ? Visibility.Collapsed : Visibility.Visible;
            AddFilterTab(ViewFilter.All, "全部");
            AddFilterTab(ViewFilter.Today, "今天");
            AddFilterTab(ViewFilter.Urgent, "紧急");
            bool addedCompleted = false;
            foreach (WorkflowStatus status in statuses.Options())
            {
                if (!status.IsCustom && status.Kind == WorkState.Done)
                {
                    AddFilterTab(ViewFilter.Completed, "已完成", status);
                    addedCompleted = true;
                    if (status.Name != "已完成")
                        AddFilterTab(ViewFilter.Status, status.Name, status);
                }
                else
                    AddFilterTab(ViewFilter.Status, status.Name == "已完成" ? "状态：已完成" : status.Name, status);
            }
            if (!addedCompleted)
                AddFilterTab(ViewFilter.Completed, "已完成", statuses.CompletionFilterStatus);
        }

        private void AddFilterTab(ViewFilter selected, string name, WorkflowStatus status = null)
        {
            string statusId = selected == ViewFilter.Status ? status.Id : null;
            int count = items.Count(item => InCategory(item) && Matches(item, selected, statusId));
            bool isActive = filter == selected && filterStatusId == statusId;
            var cluster = new StackPanel { Orientation = Orientation.Horizontal };
            if (status != null)
            {
                var dot = CategorySwatch(status.Fill, 7);
                dot.Margin = new Thickness(0, 0, 4, 0);
                cluster.Children.Add(dot);
            }
            cluster.Children.Add(Text(name, 11, isActive ? colors.Ink : colors.Muted,
                isActive ? FontWeights.SemiBold : FontWeights.Normal));
            var countText = Text(count.ToString(Chinese), 10, isActive ? colors.Accent : colors.Subtle);
            countText.Margin = new Thickness(4, 0, 0, 0);
            cluster.Children.Add(countText);

            var tab = Button(cluster, name, isActive ? colors.FilterSelection : Clear, Hover, 8);
            tab.Padding = new Thickness(4, 0, 4, 0);
            tab.MinHeight = 27;
            tab.Margin = new Thickness(1);
            tab.ToolTip = (status != null ? "状态 · " : "") + name + " · " + count + " 张任务卡片";
            tab.Click += delegate { SelectFilter(selected, statusId); Render(true); };
            filterStrip.Children.Add(tab);
        }

        private void SelectFilter(ViewFilter selected, string statusId = null)
        {
            filter = selected;
            filterStatusId = statusId;
        }

        private Border CategoryHeading(CategoryDefinition group, bool first)
        {
            var heading = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = CategorySwatch(group.Fill, 7);
            dot.Margin = new Thickness(0, 0, 5, 0);
            heading.Children.Add(dot);
            var name = Text(group.Name, 11, colors.Muted, FontWeights.SemiBold);
            AutomationProperties.SetName(name, "分类分组：" + group.Name);
            heading.Children.Add(name);
            var grip = DrawIcon("M 1 2 L 7 2 M 1 5 L 7 5 M 1 8 L 7 8", 8, colors.Subtle);
            grip.Margin = new Thickness(6, 0, 0, 0);
            heading.Children.Add(grip);

            var handle = new Border
            {
                Name = "CategoryGroupHeading",
                Background = Clear,
                Child = heading,
                Margin = new Thickness(4, first ? 0 : 4, 0, 3),
                Cursor = Cursors.SizeAll,
                ToolTip = "拖动「" + group.Name + "」调整分类顺序"
            };
            AutomationProperties.SetHelpText(handle, "拖动分类分组可调整顺序");
            bool pressed = false;
            Point pressPoint = new Point();
            handle.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                pressPoint = e.GetPosition(this);
                pressed = handle.CaptureMouse();
                e.Handled = pressed;
            };
            handle.PreviewMouseLeftButtonUp += delegate
            {
                pressed = false;
                handle.ReleaseMouseCapture();
            };
            handle.LostMouseCapture += delegate { pressed = false; };
            handle.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!pressed || !PassedCategoryDragThreshold(e, pressPoint))
                    return;
                pressed = false;
                BeginCategoryDrag(handle, group.Id, e);
            };
            AttachCategoryDropTarget(handle, group.Id, Orientation.Vertical);
            AttachTaskCategoryTarget(handle, group.Id);
            return handle;
        }

        private static double CategoryListHeight(double height)
        {
            return Math.Max(62, height * .32);
        }

        private void RebuildCategoryButtons()
        {
            lastCategoryPress = null;
            categoryChips.Children.Clear();
            categoryButtons.Clear();
            categoryDensity = null;
            AddCategoryButton(null);
            foreach (CategoryDefinition option in categoryColors.Options())
                AddCategoryButton(option);
            UpdateCategoryDensity();
            UpdateCategoryButtons();
        }

        private void AddCategoryButton(CategoryDefinition option)
        {
            string id = option == null ? null : option.Id;
            string name = option == null ? "全部" : option.Name;
            var content = new StackPanel { Orientation = Orientation.Horizontal, UseLayoutRounding = true };
            TextOptions.SetTextFormattingMode(content, TextFormattingMode.Display);
            Border swatch = null;
            if (option != null)
            {
                swatch = CategorySwatch(option.Fill, 8);
                swatch.Margin = new Thickness(0, 0, 4, 0);
                content.Children.Add(swatch);
            }
            var label = Text(name, 11, colors.Ink, FontWeights.SemiBold);
            label.FontFamily = FontFamily;
            label.MaxWidth = 130;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            content.Children.Add(label);
            Path pin = null;
            if (option != null)
            {
                pin = DrawIcon("M 4 2 L 11 2 L 9 6 L 9 8 L 12 11 L 3 11 L 6 8 L 6 6 Z M 7.5 11 L 7.5 15",
                    9, colors.Accent);
                pin.Margin = new Thickness(3, 0, 0, 0);
                pin.Visibility = Visibility.Hidden;
                content.Children.Add(pin);
            }
            var tab = Button(content, option == null ? "全部分类" : option.Name, Clear, Hover, 7, true);
            tab.Padding = new Thickness(option == null ? 8 : 6, 0, option == null ? 8 : 6, 0);
            tab.Height = 28;
            tab.Margin = new Thickness(0, 0, 3, 3);

            bool pendingPress = false;
            bool clickedOnce = false;
            bool beforeAll = false;
            string beforeTemporary = null;
            Point pressPoint = new Point();
            tab.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                bool sameChip = lastCategoryPress == tab;
                lastCategoryPress = tab;
                if (id != null && sameChip && clickedOnce && e.ClickCount > 1 && e.ClickCount % 2 == 0)
                {
                    clickedOnce = pendingPress = false;
                    e.Handled = true;
                    ToggleCategoryPin(id, beforeAll, beforeTemporary);
                    return;
                }
                pendingPress = true;
                clickedOnce = false;
                beforeAll = categorySelection.ShowAll;
                beforeTemporary = categorySelection.TemporaryId;
                pressPoint = e.GetPosition(this);
            };
            tab.PreviewKeyDown += delegate
            {
                lastCategoryPress = null;
                clickedOnce = pendingPress = false;
            };
            tab.Click += delegate
            {
                clickedOnce = pendingPress;
                pendingPress = false;
                SelectCategory(id);
            };
            if (id != null)
            {
                tab.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
                {
                    if (!pendingPress || !PassedCategoryDragThreshold(e, pressPoint))
                        return;

                    clickedOnce = pendingPress = false;
                    lastCategoryPress = null;
                    BeginCategoryDrag(tab, id, e);
                };
                AttachCategoryDropTarget(tab, id, Orientation.Horizontal);
                AttachTaskCategoryTarget(tab, id);
            }
            content.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            categoryButtons.Add(new CategoryChip(id, name, tab, swatch, pin, Math.Ceiling(content.DesiredSize.Width)));
            categoryChips.Children.Add(tab);
        }

        private void UpdateCategoryDensity()
        {
            double width = categoryScroll.ActualWidth;
            if (width <= 0 || categoryButtons.Count == 0)
                return;

            // Use the strip's width before its scrollbar so returning to one line can remove the scrollbar.
            double normalWidth = categoryButtons.Sum(chip => chip.ContentWidth + (chip.Id == null ? 21 : 17));
            double tightWidth = categoryButtons.Sum(chip => chip.ContentWidth + (chip.Id == null ? 14 : 4));
            CategoryDensity density = normalWidth <= width ? CategoryDensity.Normal :
                tightWidth <= width ? CategoryDensity.Tight : CategoryDensity.Wrapped;
            if (categoryDensity == density)
                return;

            categoryDensity = density;
            bool compact = density != CategoryDensity.Normal;
            bool wrapped = density == CategoryDensity.Wrapped;
            foreach (CategoryChip chip in categoryButtons)
            {
                double horizontalPadding = chip.Id == null ? (compact ? 5 : 8) : (compact ? 3 : 6);
                chip.Button.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
                chip.Button.Height = wrapped ? 19 : 28;
                chip.Button.Margin = new Thickness(0, 0, compact ? 2 : 3, wrapped ? 1 : 3);
                if (chip.Swatch != null)
                {
                    chip.Swatch.Width = chip.Swatch.Height = compact ? 6 : 8;
                    chip.Swatch.Margin = new Thickness(0, 0, compact ? 3 : 4, 0);
                    chip.Pin.Width = chip.Pin.Height = compact ? 7 : 9;
                    chip.Pin.Margin = new Thickness(compact ? 2 : 3, 0, 0, 0);
                }
            }
        }

        private void UpdateCategoryButtons()
        {
            foreach (CategoryChip chip in categoryButtons)
            {
                bool fixedCategory = chip.Id != null && categorySelection.IsPinned(chip.Id);
                bool selected = chip.Id == null ? categorySelection.ShowAll :
                    fixedCategory || (!categorySelection.ShowAll && categorySelection.Includes(chip.Id));
                chip.Button.Background = selected ? colors.CategorySelection : Clear;
                if (chip.Pin != null)
                    chip.Pin.Visibility = fixedCategory ? Visibility.Visible : Visibility.Hidden;
                string hint = chip.Id == null ? "显示全部分类，保留已固定分类" :
                    chip.Name + (fixedCategory ? " · 已固定，双击取消固定" : " · 单击查看，双击固定") + " · 拖动排序";
                chip.Button.ToolTip = hint;
                AutomationProperties.SetHelpText(chip.Button, hint);
            }
        }

        private Border CategorySwatch(Color fill, int size)
        {
            var swatch = Surface(FrozenBrush(fill), 3, colors.Outline);
            swatch.Width = swatch.Height = size;
            swatch.VerticalAlignment = VerticalAlignment.Center;
            return swatch;
        }

        private void SelectCategory(string id)
        {
            if (filter == ViewFilter.Review) SelectFilter(ViewFilter.All);
            categorySelection.Select(id);
            Render(true);
        }

        private bool PassedCategoryDragThreshold(MouseEventArgs args, Point pressPoint)
        {
            if (args.LeftButton != MouseButtonState.Pressed)
                return false;
            Vector offset = args.GetPosition(this) - pressPoint;
            return Math.Abs(offset.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(offset.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }

        private static void BeginCategoryDrag(FrameworkElement source, string id, MouseEventArgs args)
        {
            source.ReleaseMouseCapture();
            args.Handled = true;
            try
            {
                DragDrop.DoDragDrop(source, new DataObject(CategoryDragFormat, id), DragDropEffects.Move);
            }
            finally
            {
                source.Opacity = 1;
            }
        }

        private void AttachCategoryDropTarget(FrameworkElement target, string id, Orientation orientation)
        {
            target.AllowDrop = true;
            target.PreviewDragOver += delegate(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(CategoryDragFormat, false))
                    return;
                bool allowed = CanDropCategory(e, id);
                target.Opacity = allowed ? .68 : 1;
                e.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            target.PreviewDragLeave += delegate { target.Opacity = 1; };
            target.PreviewDrop += delegate(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(CategoryDragFormat, false))
                    return;
                target.Opacity = 1;
                Point position = e.GetPosition(target);
                bool after = orientation == Orientation.Horizontal ? position.X >= target.ActualWidth / 2 :
                    position.Y >= target.ActualHeight / 2;
                bool moved = CanDropCategory(e, id) &&
                    ReorderCategory((string)e.Data.GetData(CategoryDragFormat, false), id, after);
                e.Effects = moved ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
        }

        private static bool CanDropCategory(DragEventArgs args, string targetId)
        {
            if (!args.Data.GetDataPresent(CategoryDragFormat, false))
                return false;
            var sourceId = args.Data.GetData(CategoryDragFormat, false) as string;
            return !String.IsNullOrEmpty(sourceId) && sourceId != targetId;
        }

        private bool ReorderCategory(string sourceId, string targetId, bool after)
        {
            var profile = categoryColors.Copy();
            return profile.MoveCategory(sourceId, targetId, after) && SaveCategoryProfile(this, profile);
        }

        private void ToggleCategoryPin(string id, bool beforeAll, string beforeTemporary)
        {
            var selection = new CategorySelection(categorySelection.PinnedIds);
            selection.RestoreView(beforeAll, beforeTemporary);
            selection.TogglePin(id);
            var profile = categoryColors.Copy();
            profile.SetPinnedCategories(selection.PinnedIds);
            try
            {
                store.SaveCategoryColors(profile);
                RequestSync();
            }
            catch (Exception error)
            {
                categorySelection.RestoreView(beforeAll, beforeTemporary);
                Render(true);
                AppDialog.Notice(this, "分类设置", "未能保存固定分类。", error.Message);
                return;
            }
            categoryColors = profile;
            categorySelection = selection;
            Render(true);
        }

        private sealed class CategoryChip
        {
            public readonly string Id;
            public readonly string Name;
            public readonly Button Button;
            public readonly Border Swatch;
            public readonly Path Pin;
            public readonly double ContentWidth;

            public CategoryChip(string id, string name, Button button, Border swatch, Path pin, double contentWidth)
            {
                Id = id;
                Name = name;
                Button = button;
                Swatch = swatch;
                Pin = pin;
                ContentWidth = contentWidth;
            }
        }

        private Border TaskRow(TaskItem item, TaskItem parent, bool includeActiveChildren = false)
        {
            bool isStep = parent != null;
            bool hasChildren = item.Steps.Count > 0;
            WorkflowStatus workStatus = statuses.DisplayStatus(item);
            bool done = workStatus.Kind == WorkState.Done;
            var appearance = CategoryAppearance(item, CategoryOf(parent ?? item), isStep);
            Brush cardInk = FrozenBrush(TaskAppearance.NameInk(appearance.Fill));
            var row = Columns(Auto, Auto, Star, Auto);

            List<TaskItem> visibleChildren = null;
            if (hasChildren)
            {
                includeActiveChildren |= filter != ViewFilter.Review && filter != ViewFilter.Completed && MatchesOwn(item, filter, filterStatusId) &&
                    (filter != ViewFilter.Status || !item.Steps.Any(step => Matches(step, filter, filterStatusId)));
                visibleChildren = item.Steps.Where(step => includeActiveChildren
                    ? TaskCompletion.VisibleInActiveViews(step, statuses, today)
                    : Matches(step, filter, filterStatusId)).ToList();
            }

            Button control;
            if (hasChildren)
            {
                var arrow = DrawIcon(item.Expanded || filter == ViewFilter.Review ? "M 2 5 L 7 10 L 12 5" : "M 5 2 L 10 7 L 5 12", 11, cardInk);
                string action = item.Expanded ? "收起子任务" : "展开子任务";
                control = Button(arrow, action + "：" + item.Title, Clear, Hover, 7);
                control.IsEnabled = visibleChildren.Count > 0 && filter != ViewFilter.Review;
                control.ToolTip = action;
                control.Click += delegate { item.Expanded = !item.Expanded; SaveAndRender(); };
            }
            else
            {
                var checkIcon = Surface(done ? colors.CheckFill : Clear, 5,
                    done ? colors.CheckDoneOutline : colors.CheckOutline);
                checkIcon.Width = 17;
                checkIcon.Height = 17;
                if (done)
                    checkIcon.Child = DrawIcon("M 2 7 L 6 11 L 13 3", 10, colors.Green);
                WorkflowStatus todo = statuses.Resolve(WorkState.Todo, null);
                string action = done ? (todo.Id.Length == 0 ? "取消完成" : "恢复" + todo.Name) : "标记完成";
                control = Button(checkIcon, action + "：" + item.Title, Clear, Hover, 7);
                control.ToolTip = action;
                control.Click += delegate { ChangeStatus(item, done ? todo : statuses.CompletionFilterStatus); };
            }
            control.Width = 28;
            control.Height = 29;
            Place(row, control, 0);
            var review = DailyReview.Latest(item);
            if (review != null) Place(row, ReviewBadge(item, review), 1);

            var metadata = Metadata(item, !isStep, cardInk);
            if (hasChildren)
                AddMeta(metadata, item.Steps.Count(IsComplete) + "/" + item.Steps.Count + " 子任务", cardInk);
            var edit = Button(NameLabel(item, workStatus, appearance.Fill, isStep), item.Title, Clear, Hover, 7);
            edit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            edit.Padding = new Thickness(4, isStep ? 4 : 3, 3, isStep ? 4 : 3);
            edit.ToolTip = "编辑 · " + item.Title +
                (String.IsNullOrWhiteSpace(item.Location) ? "" : "\n地点 · " + item.Location) +
                (String.IsNullOrEmpty(item.ContactName) ? "" : "\n相关人 · " + item.ContactName);
            edit.Click += delegate { Edit(item, parent); };
            Place(row, edit, 2);

            Color stateFill = workStatus.Fill;
            Color stateInk = TaskAppearance.NameInk(stateFill);
            Brush stateOutline = StatusOutline(stateFill, appearance.Fill, stateInk);
            var stateLabel = Text(workStatus.Name, 11, FrozenBrush(stateInk));
            stateLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            var state = Button(stateLabel, item.Title + "：" + workStatus.Name, FrozenBrush(stateFill),
                StatusHover(stateFill, stateInk), 7, outline: stateOutline);
            state.MinWidth = 64;
            state.MaxWidth = 120;
            state.Height = 24;
            state.Margin = new Thickness(6, 0, 0, 0);
            state.Padding = new Thickness(stateOutline == null ? 6 : 5, 0, stateOutline == null ? 6 : 5, 0);
            var options = statuses.Options();
            if (hasChildren || options.Count == 0)
            {
                state.IsEnabled = false;
                state.ToolTip = hasChildren ? "状态随子任务更新" : "可在「设置 → 状态管理」添加状态";
                ToolTipService.SetShowOnDisabled(state, true);
            }
            else
            {
                int currentIndex = options.FindIndex(option => option.Id == workStatus.Id);
                var nextStatus = options[(currentIndex + 1) % options.Count];
                state.ToolTip = "单击切换到「" + nextStatus.Name + "」";
                state.Click += delegate { ChangeStatus(item, nextStatus); };
            }
            Place(row, state, 3);

            var panel = new StackPanel();
            panel.Children.Add(row);
            if (!String.IsNullOrWhiteSpace(item.Location))
            {
                var location = Text("地点 · " + item.Location.Replace('\r', ' ').Replace('\n', ' '), 11, cardInk);
                location.Margin = new Thickness(32, 0, 5, 3);
                location.TextTrimming = TextTrimming.CharacterEllipsis;
                location.ToolTip = item.Location;
                panel.Children.Add(location);
            }
            panel.Children.Add(CreateTaskDetailsRow(item, done, metadata, cardInk));
            if (filter == ViewFilter.Review && review != null)
            {
                var summary = Text(ReviewSummary(item, review, workStatus), 12, cardInk);
                summary.TextWrapping = TextWrapping.Wrap;
                summary.Margin = new Thickness(29, 4, 6, 5);
                panel.Children.Add(summary);
            }
            if (hasChildren && (item.Expanded || filter == ViewFilter.Review) && visibleChildren.Count > 0)
            {
                panel.Children.Add(new Border { Height = 1, Background = colors.Divider, Margin = new Thickness(7, 3, 1, 3) });
                var children = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
                foreach (TaskItem child in visibleChildren)
                    children.Children.Add(TaskRow(child, item, includeActiveChildren));
                panel.Children.Add(children);
            }
            var frame = WorkItemFrame(appearance, panel, isStep);
            frame.Padding = isStep ? new Thickness(2, 0, 3, 0) : new Thickness(7, 4, 9, 4);
            frame.Margin = isStep ? new Thickness(0, 1, 0, 1) : new Thickness(0, 0, 0, 6);
            frame.MinHeight = isStep ? 29 : 55;
            AttachTaskCardDrag(frame, item, parent);
            return frame;
        }

        private Border NameLabel(TaskItem item, WorkflowStatus status, Color cardFill, bool isStep)
        {
            Color fill = status.Fill;
            Color ink = TaskAppearance.NameInk(fill);
            var title = Text(item.Title, isStep ? 12 : 14, FrozenBrush(ink),
                isStep ? FontWeights.Normal : FontWeights.SemiBold);
            title.Effect = null;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            if (status.Kind == WorkState.Done)
                title.TextDecorations = TextDecorations.Strikethrough;

            Brush outline = StatusOutline(fill, cardFill, ink);
            var label = Surface(FrozenBrush(fill), 5, outline);
            label.Name = "NameFill";
            label.Padding = outline == null ? new Thickness(5, 1, 5, 1) : new Thickness(4, 0, 4, 0);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.Child = title;
            return label;
        }

        private static Brush StatusOutline(Color fill, Color cardFill, Color ink)
        {
            int difference = Math.Abs(fill.R - cardFill.R) + Math.Abs(fill.G - cardFill.G) + Math.Abs(fill.B - cardFill.B);
            return difference > 54 ? null : FrozenBrush(Color.FromArgb(96, ink.R, ink.G, ink.B));
        }

        private static Brush StatusHover(Color fill, Color ink)
        {
            int target = ink.R >= 230 ? 0 : 255;
            return FrozenBrush(Color.FromRgb((byte)((9 * fill.R + target) / 10),
                (byte)((9 * fill.G + target) / 10), (byte)((9 * fill.B + target) / 10)));
        }

        private static CategorySurfaceColor CategoryAppearance(TaskItem item, CategoryDefinition itemCategory, bool isStep)
        {
            Color manual;
            bool hasManualColor = TaskAppearance.TryParseNameColor(item.NameColor, out manual);
            return new CategorySurfaceColor(hasManualColor ? manual : itemCategory.Fill, isStep, !hasManualColor);
        }

        private Border WorkItemFrame(CategorySurfaceColor appearance, UIElement body, bool isStep = false)
        {
            var frame = Surface(appearance.Brush(IsBackgroundMode, backgroundTransparency), isStep ? 7 : 12, isStep ? null : colors.Divider);
            frame.Name = "CategorySurface";
            frame.Tag = appearance;
            frame.Child = body;
            return frame;
        }

        private Border EmptyState()
        {
            var state = Surface(colors.TaskSurface, 12, colors.Outline);
            var content = new StackPanel { Margin = new Thickness(12, 25, 12, 25) };
            var title = Text("当前没有任务", 14, colors.Ink, FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(title);
            if (items.Count == 0 && filter == ViewFilter.All && categorySelection.ShowAll)
            {
                var hint = Text(disableRightClick ? "选中一段文字，按 Ctrl+Alt+D" :
                    "在其他窗口选中文字，右击后点「添加到 PinDo」", 12, colors.Muted);
                hint.TextWrapping = TextWrapping.Wrap;
                hint.TextAlignment = TextAlignment.Center;
                hint.Margin = new Thickness(5, 8, 5, 12);
                content.Children.Add(hint);
                var paste = ActionButton("从剪贴板添加", null, false);
                paste.HorizontalAlignment = HorizontalAlignment.Center;
                paste.Click += delegate { PasteTask(); };
                paste.ToolTip = "复制一条消息后点击，或按 Ctrl+Alt+Shift+D";
                content.Children.Add(paste);
                if (transfer != null && !store.HasStoredTasks)
                {
                    var import = ActionButton("从旧版导入", null, false);
                    import.HorizontalAlignment = HorizontalAlignment.Center;
                    import.Margin = new Thickness(0, 5, 0, 0);
                    import.Click += delegate { EditBackupSettings(); };
                    content.Children.Add(import);
                }
            }
            if (filter != ViewFilter.All || !categorySelection.ShowAll)
            {
                var reset = ActionButton("清除筛选", null, false);
                reset.HorizontalAlignment = HorizontalAlignment.Center;
                reset.Margin = new Thickness(0, 6, 0, 0);
                reset.Click += delegate { SelectFilter(ViewFilter.All); SelectCategory(null); };
                content.Children.Add(reset);
            }
            state.Child = content;
            return state;
        }

        private void Edit(TaskItem item, TaskItem parent, TaskItem draft = null, string warning = null)
        {
            string preferred = categorySelection.PreferredId;
            string categoryOrigin = item == null && parent == null && categorySelection.TemporaryId != null
                ? CategorySelection.ManualOrigin : null;
            if (draft != null && item == null && parent == null)
            {
                preferred = CaptureCategory(draft, items, categorySelection, categoryColors, out categoryOrigin);
            }
            if (item == null && parent == null && categoryColors.Options().Count == 0)
            {
                var addedCategory = AddCategory(this);
                if (addedCategory == null)
                    return;
                preferred = addedCategory.Item2;
                categoryOrigin = CategorySelection.ManualOrigin;
            }

            CategoryDefinition initialCategory = parent != null ? CategoryOf(parent) :
                categoryColors.Resolve(TaskCategory.Work, preferred);
            var editor = new TaskEditor(this, item, parent != null,
                draft != null ? draft.DueDate : filter == ViewFilter.Today ? today : (DateTime?)null,
                draft != null ? draft.Priority : filter == ViewFilter.Urgent ? Priority.Urgent : Priority.Normal,
                initialCategory.BaseCategory, categoryColors, statuses, initialCategory.Id, AddCategory, draft, warning, categoryOrigin);
            if (editor.ShowDialog() != true)
                return;

            CommitTaskEdit(item, parent, editor.Result, editor.Deleted);
        }

        private void CommitTaskEdit(TaskItem item, TaskItem parent, TaskItem edited, bool deleted)
        {
            var wasComplete = TaskCompletion.Capture(items, statuses);
            if (edited != null)
            {
                CategoryDefinition category = CategoryOf(edited);
                if (item != null && CategoryOf(item).Id != category.Id)
                    edited.ManualOrder = null;
                TaskOrdering.ApplyCategory(edited, category);
            }

            var siblings = parent == null ? items : parent.Steps;
            if (deleted)
                siblings.Remove(item);
            else if (item != null)
                siblings[siblings.IndexOf(item)] = edited;
            else if (parent != null)
                siblings.Add(edited);
            else
                siblings.Insert(0, edited);

            today = DateTime.Today;
            TaskCompletion.Refresh(items, statuses, wasComplete, today, edited);

            if (item == null && !deleted)
            {
                var added = parent ?? edited;
                if (!InCategory(added))
                    categorySelection.Reveal(CategoryOf(added).Id);
                if (!Matches(added, filter, filterStatusId))
                    SelectFilter(ViewFilter.All);
            }
            SaveAndRender();
            CheckReminders();
        }

        private void EditCategoryColors()
        {
            CategoryColorProfile draft = categoryColors;
            while (true)
            {
                var editor = new CategoryColorsEditor(this, draft, false, DeleteCategory);
                if (editor.ShowDialog() != true)
                    return;

                draft = editor.Result;
                if (SaveCategoryProfile(this, draft))
                    return;
            }
        }

        private Tuple<CategoryColorProfile, string> AddCategory(Window owner)
        {
            var editor = new CategoryColorsEditor(owner, categoryColors, true);
            if (editor.ShowDialog() != true || !SaveCategoryProfile(owner, editor.Result))
                return null;

            return Tuple.Create(categoryColors, editor.CreatedCategoryId);
        }

        private bool SaveCategoryProfile(Window owner, CategoryColorProfile profile)
        {
            profile.SetPinnedCategories(categorySelection.PinnedIds);
            try
            {
                store.SaveCategoryColors(profile);
                RequestSync();
            }
            catch (Exception error)
            {
                AppDialog.Notice(owner, "分类设置", "未能保存分类。", error.Message);
                return false;
            }

            categoryColors = profile;
            RebuildCategoryButtons();
            Render();
            return true;
        }

        private CategoryColorProfile DeleteCategory(Window owner, string id)
        {
            var definition = categoryColors.Options().FirstOrDefault(category => category.Id == id);
            if (definition == null)
                return null;

            var affected = new HashSet<TaskItem>(items.Where(item => CategoryOf(item).Id == id));
            int unfinished = affected.Count(item => !IsComplete(item));
            if (unfinished > 0)
            {
                string prompt = "「" + definition.Name + "」还有 " + unfinished + " 项未完成。";
                if (!AppDialog.Confirm(owner, "删除分类", prompt, "确认删除",
                    "删除后，该分类里的全部任务及其子任务都会移除。"))
                    return null;
            }

            var profile = categoryColors.Copy();
            if (!profile.Remove(id))
                return null;
            try
            {
                // Persist the deletion first so a locked task file cannot resurrect the deleted list.
                store.SaveCategoryColors(profile);
                RequestSync();
            }
            catch (Exception error)
            {
                AppDialog.Notice(owner, "分类设置", "未能删除分类。", error.Message);
                return null;
            }

            categoryColors = profile;
            var selection = new CategorySelection(profile.GetPinnedCategories());
            string temporary = categorySelection.TemporaryId == id ? null : categorySelection.TemporaryId;
            selection.RestoreView(categorySelection.ShowAll, temporary);
            categorySelection = selection;
            RebuildCategoryButtons();
            if (items.RemoveAll(affected.Contains) > 0)
                Save();
            Render(true);
            return profile;
        }

        private void EditStatuses()
        {
            StatusProfile draft = statuses;
            while (true)
            {
                var editor = new StatusSettingsEditor(this, draft);
                if (editor.ShowDialog() != true)
                    return;

                draft = editor.Result;
                try
                {
                    store.SaveStatuses(draft);
                    RequestSync();
                }
                catch (Exception error)
                {
                    AppDialog.Notice(this, "状态管理", "未能保存状态设置。", error.Message);
                    continue;
                }

                var wasComplete = TaskCompletion.Capture(items, statuses);
                statuses = draft;
                today = DateTime.Today;
                if (TaskCompletion.Refresh(items, statuses, wasComplete, today))
                    Save();
                if (filter == ViewFilter.Status && !statuses.Options().Any(status => status.Id == filterStatusId))
                    SelectFilter(ViewFilter.All);
                Render();
                return;
            }
        }

        private void ChangeStatus(TaskItem item, WorkflowStatus status)
        {
            var wasComplete = TaskCompletion.Capture(items, statuses);
            item.State = status.Kind;
            item.StatusId = status.IsCustom ? status.Id : null;
            today = DateTime.Today;
            TaskCompletion.Refresh(items, statuses, wasComplete, today);
            SaveAndRender();
        }

        private void SaveAndRender()
        {
            Save();
            Render();
        }

        private void Save()
        {
            try
            {
                store.Save(items);
                RememberDataFolder();
                unsaved = false;
                saveError = null;
                RequestSync();
            }
            catch (Exception error)
            {
                unsaved = true;
                saveError = error.Message;
            }
            RenderSaveState();
        }

        private void RenderSaveState()
        {
            bool retry = unsaved && !IsBackgroundMode;
            bool cloud = !retry && !IsBackgroundMode && (SyncEnabled || syncError != null);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var signal = new Ellipse { Width = 6, Height = 6, Fill = unsaved || (cloud && SyncWarning) ? colors.Coral : colors.Green,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            content.Children.Add(signal);
            string label = IsBackgroundMode ? BackgroundRecoveryHint : retry ? "保存失败 · 点此重试" :
                cloud ? SyncLabel : "自动保存到本机";
            content.Children.Add(Text(label, IsBackgroundMode ? 11 : 10, unsaved ? colors.Coral : colors.Subtle,
                IsBackgroundMode ? FontWeights.SemiBold : FontWeights.Normal));
            saveState.Content = content;
            saveState.Background = retry ? colors.ErrorSurface : Clear;
            saveState.IsEnabled = retry || cloud;
            saveState.Focusable = retry || cloud;
            saveState.Cursor = retry || cloud ? Cursors.Hand : Cursors.Arrow;
            saveState.ToolTip = IsBackgroundMode ? BackgroundRecoveryHint : retry ? saveError : cloud ? SyncStatus :
                "任务改动会自动保存在这台电脑上，关闭后重新打开还能看到。";
            AutomationProperties.SetName(saveState, label);
        }

        private void ApplyBackgroundAppearance()
        {
            colors.Apply(IsBackgroundMode);
            RefreshPinAppearance();
            frame.Background = BoardBackground();
            frame.Effect = IsBackgroundMode ? null : FrameShadow;
            scroll.VerticalScrollBarVisibility = IsBackgroundMode ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
            ApplyBoardEffects(board, IsBackgroundMode, backgroundTransparency);
            RenderSaveState();
        }

        private static Brush BackgroundFrame(int transparency)
        {
            return transparency == BackgroundTransparency.ReferencePercent ? PassiveFrame :
                FrameBrush(BackgroundTransparency.Alpha(102, transparency), BackgroundTransparency.Alpha(113, transparency));
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == TopmostProperty)
                RefreshPinAppearance();
        }

        private void RefreshPinAppearance()
        {
            if (pinButton == null)
                return;

            bool pinned = Topmost;
            string label = pinned ? "取消置顶" : "窗口置顶";
            pinButton.ToolTip = label;
            AutomationProperties.SetName(pinButton, label);
            AutomationProperties.SetItemStatus(pinButton, pinned ? "已置顶" : "未置顶");
            pinButton.Background = pinned ? PinSelection : Clear;
            var glyph = DrawIcon(PinGeometry, 13, pinned ? PinSelectionInk : colors.Muted);
            if (pinned)
                glyph.Fill = PinSelectionInk;
            pinButton.Content = glyph;
        }

        private void EditBackgroundTransparency()
        {
            var dialog = new BackgroundTransparencyDialog(this, backgroundTransparency);
            if (dialog.ShowDialog() != true || dialog.Value == backgroundTransparency)
                return;

            var updated = categoryColors.Copy();
            updated.SharedTransparency = dialog.Value;
            if (!SaveBoardAppearance(updated)) return;
            backgroundTransparency = dialog.Value;
            string error;
            if (!SaveWindowLayout(out error))
            {
                AppDialog.Notice(this, "背景透明度", "看板已保存，未能更新窗口布局。", error);
            }
        }

        private static void ApplyBoardEffects(DependencyObject root, bool passive, int transparency)
        {
            var plate = root as Border;
            if (plate != null && plate.Name == "NameFill")
                return;
            if (plate != null)
            {
                var surface = plate.Tag as CategorySurfaceColor;
                if (surface != null)
                    plate.Background = surface.Brush(passive, transparency);
            }

            var text = root as TextBlock;
            if (text != null)
                text.Effect = passive && !IsLightInk(text.Foreground) ? ContrastHalo : null;

            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var element = child as DependencyObject;
                if (element != null)
                    ApplyBoardEffects(element, passive, transparency);
            }
        }

        private void HandleClosing(object sender, CancelEventArgs e)
        {
            FinishBoardTitleEdit(true);
            if (unsaved)
                e.Cancel = !AppDialog.Confirm(this, "退出卡片", "这次改动还没保存。", "仍要退出",
                    "现在退出会丢失这次改动。");
            if (e.Cancel)
                return;

            windowLayoutTimer.Stop();
            string error;
            if (!SaveWindowLayout(out error))
                AppDialog.Notice(this, "窗口位置和大小", "未能保存这次窗口布局。", error);
        }

        private void RefreshDate()
        {
            if (today == DateTime.Today)
                return;
            today = DateTime.Today;
            Render();
        }

        private bool InCategory(TaskItem item)
        {
            return categorySelection.Includes(CategoryOf(item).Id);
        }

        private CategoryDefinition CategoryOf(TaskItem item)
        {
            return categoryColors.Resolve(item.Category, item.CategoryId);
        }

        private bool Matches(TaskItem item, ViewFilter selected, string statusId)
        {
            if (selected == ViewFilter.Review)
                return item.SelfAndDescendants().Any(t => DailyReview.Latest(t) != null);
            if (selected != ViewFilter.Completed && !TaskCompletion.VisibleInActiveViews(item, statuses, today))
                return false;

            return MatchesOwn(item, selected, statusId) ||
                item.Steps.Any(step => Matches(step, selected, statusId));
        }

        private bool MatchesOwn(TaskItem item, ViewFilter selected, string statusId)
        {
            switch (selected)
            {
                case ViewFilter.Today: return IsToday(item);
                case ViewFilter.Urgent: return item.Priority == Priority.Urgent;
                case ViewFilter.Status: return statuses.DisplayStatus(item).Id == statusId;
                case ViewFilter.Completed: return IsComplete(item);
                default: return true;
            }
        }

        private bool IsToday(TaskItem item)
        {
            return item.DueDate.HasValue && item.DueDate.Value.Date == today;
        }

        private bool IsComplete(TaskItem item)
        {
            return statuses.DisplayStatus(item).Kind == WorkState.Done;
        }

        private StackPanel Metadata(TaskItem item, bool displayCategory, Brush ink)
        {
            var tags = new StackPanel { Orientation = Orientation.Horizontal };
            if (displayCategory)
                AddMeta(tags, CategoryOf(item).Name, ink);
            if (IsToday(item))
                AddMeta(tags, "今天", ink);
            else if (item.DueDate.HasValue)
            {
                bool overdue = item.DueDate.Value.Date < today && !IsComplete(item);
                AddMeta(tags, (overdue ? "逾期 " : "") + item.DueDate.Value.ToString("M月d日", Chinese), ink);
            }
            return tags;
        }

        private void AddMeta(StackPanel tags, string value, Brush color)
        {
            if (tags.Children.Count > 0)
            {
                var dot = Text("·", 10, color);
                dot.Margin = new Thickness(5, 0, 5, 0);
                tags.Children.Add(dot);
            }
            tags.Children.Add(Text(value, 10, color));
        }

        private Button ActionButton(string label, string glyph, bool primary, Brush cardInk = null)
        {
            Brush foreground = primary ? colors.PrimaryInk : cardInk ?? colors.Accent;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph == "+")
            {
                var icon = DrawIcon("M 2 7 L 12 7 M 7 2 L 7 12", 11, foreground);
                icon.Margin = new Thickness(0, 0, 5, 0);
                content.Children.Add(icon);
            }
            content.Children.Add(Text(label, 12, foreground, FontWeights.SemiBold));
            var button = Button(content, label, primary ? colors.PrimaryFill : Clear,
                primary ? Paint("#1C6762") : Hover, 8);
            button.Padding = new Thickness(primary ? 11 : 6, 0, primary ? 11 : 6, 0);
            button.Height = primary ? 30 : 27;
            return button;
        }

        private Button ChromeButton(string path, string label)
        {
            var button = Button(DrawIcon(path, 13, colors.Muted), label, Clear, Hover, 7);
            button.Width = 28;
            button.Height = 29;
            button.Margin = new Thickness(2, 0, 0, 0);
            button.ToolTip = label;
            return button;
        }

        private static Path DrawIcon(string path, double size, Brush color)
        {
            return new Path
            {
                Data = Geometry.Parse(path),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Stroke = color,
                StrokeThickness = 1.45,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false
            };
        }

        private static Brush Paint(string hex)
        {
            return FrozenBrush(ReadColor(hex));
        }

        private static Brush FrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Color ReadColor(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static Brush FrameBrush(byte topAlpha, byte bottomAlpha)
        {
            var brush = new LinearGradientBrush(
                Color.FromArgb(topAlpha, 241, 251, 250), Color.FromArgb(bottomAlpha, 213, 239, 241), 66);
            brush.Freeze();
            return brush;
        }

        private static Effect MakeShadow(Color color, double blur, double depth, double opacity)
        {
            var shadow = new DropShadowEffect { Color = color, BlurRadius = blur, ShadowDepth = depth, Opacity = opacity };
            shadow.Freeze();
            return shadow;
        }

        private TextBlock Text(string value, double size, Brush color, FontWeight? weight = null)
        {
            return new TextBlock
            {
                Text = value,
                Foreground = color,
                FontSize = size,
                FontWeight = weight ?? FontWeights.Normal,
                Effect = IsBackgroundMode && !IsLightInk(color) ? ContrastHalo : null,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static bool IsLightInk(Brush ink)
        {
            var brush = ink as SolidColorBrush;
            return brush != null && brush.Color.R >= 230 && brush.Color.G >= 230 && brush.Color.B >= 230;
        }

        private ContextMenu Dropdown(Button button)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = button,
                Placement = PlacementMode.Bottom,
                FontFamily = FontFamily,
                FontSize = 13
            };
            button.ContextMenu = menu;
            button.Click += delegate { menu.IsOpen = true; };
            return menu;
        }

        private static MenuItem AddMenuAction(ContextMenu menu, string label, Action action)
        {
            var option = new MenuItem { Header = label };
            option.Click += delegate { action(); };
            menu.Items.Add(option);
            return option;
        }

        private static Border Surface(Brush background, double radius, Brush outline)
        {
            return new Border
            {
                Background = background,
                CornerRadius = new CornerRadius(radius),
                BorderBrush = outline,
                BorderThickness = outline == null ? new Thickness(0) : new Thickness(1)
            };
        }

        private static Button Button(UIElement content, string label, Brush background, Brush hover, double radius,
            bool reserveFocusBorder = false, Brush outline = null)
        {
            var border = new FrameworkElementFactory(typeof(Border), "Frame");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            if (reserveFocusBorder || outline != null)
                border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            if (outline != null)
                border.SetValue(Border.BorderBrushProperty, outline);
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,
                new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,
                new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "Frame"));
            template.Triggers.Add(over);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .84, "Frame"));
            template.Triggers.Add(pressed);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, FocusOutline, "Frame"));
            focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "Frame"));
            template.Triggers.Add(focused);
            var button = new Button
            {
                Content = content,
                Background = background,
                Template = template,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Padding = new Thickness(0)
            };
            AutomationProperties.SetName(button, label);
            return button;
        }

        private static Style ScrollBarStyle()
        {
            return (Style)XamlReader.Parse(@"
                <Style TargetType='ScrollBar'
                    xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                    <Setter Property='Width' Value='7'/>
                    <Setter Property='Margin' Value='3,1,0,6'/>
                    <Setter Property='Template'>
                        <Setter.Value>
                            <ControlTemplate TargetType='ScrollBar'>
                                <Track x:Name='PART_Track' IsDirectionReversed='True'>
                                    <Track.Resources>
                                        <Style TargetType='RepeatButton'>
                                            <Setter Property='Focusable' Value='False'/>
                                            <Setter Property='Template'>
                                                <Setter.Value>
                                                    <ControlTemplate TargetType='RepeatButton'>
                                                        <Border Background='Transparent'/>
                                                    </ControlTemplate>
                                                </Setter.Value>
                                            </Setter>
                                        </Style>
                                    </Track.Resources>
                                    <Track.DecreaseRepeatButton>
                                        <RepeatButton Command='ScrollBar.PageUpCommand'/>
                                    </Track.DecreaseRepeatButton>
                                    <Track.IncreaseRepeatButton>
                                        <RepeatButton Command='ScrollBar.PageDownCommand'/>
                                    </Track.IncreaseRepeatButton>
                                    <Track.Thumb>
                                        <Thumb>
                                            <Thumb.Template>
                                                <ControlTemplate TargetType='Thumb'>
                                                    <Border Width='5' HorizontalAlignment='Center'
                                                        Background='#A871A9A8' CornerRadius='3'/>
                                                </ControlTemplate>
                                            </Thumb.Template>
                                        </Thumb>
                                    </Track.Thumb>
                                </Track>
                            </ControlTemplate>
                        </Setter.Value>
                    </Setter>
                </Style>");
        }

        private sealed class CategorySurfaceColor
        {
            private readonly Brush normal;
            private readonly Brush passive;
            private readonly byte passiveAlpha;
            private readonly bool dark;

            public Color Fill { get; private set; }

            public CategorySurfaceColor(Color fill, bool isStep, bool tintStep)
            {
                dark = TaskAppearance.NameInk(fill).R >= 230;
                if (isStep && tintStep)
                    fill = Color.FromRgb(StepTint(fill.R, dark), StepTint(fill.G, dark), StepTint(fill.B, dark));
                Fill = fill;
                normal = FrozenBrush(Color.FromArgb(isStep ? (byte)235 : (byte)242, fill.R, fill.G, fill.B));
                passiveAlpha = dark ? (byte)215 : isStep ? (byte)151 : (byte)163;
                passive = FrozenBrush(Color.FromArgb(passiveAlpha, fill.R, fill.G, fill.B));
            }

            private static byte StepTint(byte channel, bool dark)
            {
                return (byte)(dark ? channel * 7 / 8 : channel + (255 - channel) / 4);
            }

            public Brush Brush(bool usePassive, int transparency)
            {
                if (!usePassive)
                    return normal;
                if (transparency == BackgroundTransparency.ReferencePercent)
                    return passive;

                // Keep some backing behind the light text on dark task cards.
                byte alpha = BackgroundTransparency.Alpha(passiveAlpha, transparency, dark ? 180 : 0);
                return FrozenBrush(Color.FromArgb(alpha, Fill.R, Fill.G, Fill.B));
            }
        }

        private sealed class BoardColors
        {
            private readonly List<Action<bool>> updates = new List<Action<bool>>();

            public readonly Brush Ink, Muted, Subtle, Accent, Coral, Green;
            public readonly Brush FrameOutline, Outline, Divider, TaskSurface;
            public readonly Brush FilterSurface, FilterSelection, CategorySelection;
            public readonly Brush BackgroundButton, PrimaryFill, PrimaryInk;
            public readonly Brush CheckFill, CheckOutline, CheckDoneOutline, ErrorSurface;

            public BoardColors()
            {
                Ink = Add("#183C43", "#091D21");
                Muted = Add("#47686C", "#163234");
                Subtle = Add("#527478", "#223D3F");
                Accent = Add("#21756F", "#12403B");
                Coral = Add("#A24758", "#6B2835");
                Green = Add("#2F7255", "#17432B");

                FrameOutline = Add("#C99CC8C7", "#4E9CC8C7");
                Outline = Add("#BAAACFCB", "#37AACFCB");
                Divider = Add("#86AACFCB", "#2CAACFCB");
                TaskSurface = Add("#C8FAFEFD", "#20FAFEFD");
                FilterSurface = Add("#A4D8EDEA", "#16D8EDEA");
                FilterSelection = Add("#FAFBFFFE", "#32FBFFFE");
                CategorySelection = Add("#B3C6E8E3", "#38D8EFEA");

                BackgroundButton = Add("#C4E6E1", "#42C4E6E1");
                PrimaryFill = Add("#21756F", "#40BEE6DF");
                PrimaryInk = Add("#FFFFFF", "#12403B");
                CheckFill = Add("#D4EFE0", "#31D4EFE0");
                CheckOutline = Add("#88AEB1", "#92638081");
                CheckDoneOutline = Add("#83BEA6", "#A85D8E76");
                ErrorSurface = Add("#A0F6DDE1", "#35F6DDE1");

            }

            private SolidColorBrush Add(string regular, string passive)
            {
                return Add(ReadColor(regular), ReadColor(passive));
            }

            private SolidColorBrush Add(Color regular, Color passive)
            {
                var brush = new SolidColorBrush(regular);
                updates.Add(usePassive => brush.Color = usePassive ? passive : regular);
                return brush;
            }

            public void Apply(bool passive)
            {
                foreach (var update in updates)
                    update(passive);
            }
        }

        private static readonly GridLength Auto = GridLength.Auto;
        private static readonly GridLength Star = new GridLength(1, GridUnitType.Star);

        private static Grid Columns(params GridLength[] widths)
        {
            var grid = new Grid();
            foreach (GridLength width in widths)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            return grid;
        }

        private static void Place(Grid grid, UIElement child, int column)
        {
            Grid.SetColumn(child, column);
            grid.Children.Add(child);
        }

        private static void AddDocked(DockPanel panel, UIElement child, Dock position)
        {
            DockPanel.SetDock(child, position);
            panel.Children.Add(child);
        }
    }
}
