using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private const int SelectionKey = 0x4B44, PasteKey = 0x4B45;
        private HwndSource captureSource;
        private bool selectionRegistered, pasteRegistered, capturing;
        private Task<string> readingSelection;
        private Task<bool> invokingMenu;
        private MenuItem captureMenu;
        private readonly DispatcherTimer dragTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        private readonly Popup captureButton = new Popup { Placement = PlacementMode.MousePoint,
            HorizontalOffset = 12, VerticalOffset = 16, StaysOpen = true, AllowsTransparency = true };
        private IntPtr dragWindow;
        private System.Drawing.Point dragStart;
        private bool draggingText;
        private int popupTicks;

        private void InitializeQuickCapture(Button add)
        {
            var menu = new ContextMenu();
            var paste = AddMenuAction(menu, "从剪贴板添加", PasteTask);
            add.ContextMenu = menu;
            var action = Button(Text("＋ PinDo", 13, colors.Accent, FontWeights.SemiBold),
                "从选中文字添加任务", Paint("#F4FBFFFE"), Paint("#F0D5EEEB"), 9);
            action.Focusable = false;
            action.Padding = new Thickness(12, 7, 12, 7);
            action.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                captureButton.IsOpen = false;
                if (dragWindow == GetForegroundWindow()) RunTrayAction(ReadSelection);
            };
            captureButton.Child = action;
            dragTimer.Tick += DetectTextDrag;
            offerTimer.Tick += CheckOffer;
            SourceInitialized += delegate
            {
                captureSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                if (captureSource == null) return;
                captureSource.AddHook(CaptureMessage);
                SetSelectionMouse(!disableRightClick);
                selectionRegistered = RegisterHotKey(captureSource.Handle, SelectionKey, AltControlNoRepeat, 0x44);
                pasteRegistered = RegisterHotKey(captureSource.Handle, PasteKey, AltControlNoRepeat | 4u, 0x44);
                paste.InputGestureText = pasteRegistered ? "Ctrl+Alt+Shift+D" : "快捷键已占用";
                add.ToolTip = "选中文字后右击，点「添加到 PinDo」直接保存\n左键添加 · 右键从剪贴板添加并预览\n" +
                    (selectionRegistered ? "选中文字后按 Ctrl+Alt+D" : "Ctrl+Alt+D 不可用，请开启划词浮钮") +
                    (pasteRegistered ? "\n复制后按 Ctrl+Alt+Shift+D" : "\n剪贴板快捷键不可用，可用右键菜单");
            };
            Closed += delegate
            {
                SetSelectionMouse(false);
                HideCaptureResult();
                dragTimer.Stop();
                captureButton.IsOpen = false;
                if (captureSource != null && !captureSource.IsDisposed)
                {
                    ReleaseCaptureKeys(captureSource.Handle);
                    captureSource.RemoveHook(CaptureMessage);
                }
                captureSource = null;
            };
        }

        private void ReleaseCaptureKeys(IntPtr handle)
        {
            if (selectionRegistered) UnregisterHotKey(handle, SelectionKey);
            if (pasteRegistered) UnregisterHotKey(handle, PasteKey);
            selectionRegistered = pasteRegistered = false;
        }

        private IntPtr CaptureMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == DestroyMessage)
            {
                SetSelectionMouse(false);
                ReleaseCaptureKeys(hwnd);
            }
            if (message == 0x00FF) SelectionMouseInput(lParam);
            if (message != HotKeyMessage) return IntPtr.Zero;
            bool paste = pasteRegistered && wParam.ToInt64() == PasteKey;
            if (paste || (selectionRegistered && wParam.ToInt64() == SelectionKey))
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (captureSource == null || capturing) return;
                    captureButton.IsOpen = false;
                    if (paste) RunTrayAction(PasteTask);
                    else RunTrayAction(ReadSelection);
                }));
            }
            return IntPtr.Zero;
        }

        private void ToggleCaptureButton()
        {
            captureButton.IsOpen = draggingText = false;
            dragTimer.IsEnabled = !dragTimer.IsEnabled;
            captureMenu.Header = dragTimer.IsEnabled ? "划词浮钮：已开启（本次运行）" : "划词浮钮：关闭";
        }

        // Observe only mouse geometry while opted in. No document or clipboard read on drag.
        private void DetectTextDrag(object sender, EventArgs args)
        {
            IntPtr window = GetForegroundWindow();
            bool down = (Forms.Control.MouseButtons & Forms.MouseButtons.Left) != 0;
            if (captureButton.IsOpen)
            {
                if (window != dragWindow || --popupTicks <= 0 || (down && !captureButton.Child.IsMouseOver))
                    captureButton.IsOpen = false;
                return;
            }
            if (capturing || !IsEnabled || captureSource == null || window == IntPtr.Zero || window == captureSource.Handle || offer != null)
            {
                draggingText = false;
                return;
            }
            var cursor = Forms.Control.MousePosition;
            if (down && !draggingText)
            {
                draggingText = true;
                dragStart = cursor;
                dragWindow = window;
            }
            else if (!down && draggingText)
            {
                draggingText = false;
                if (dragWindow == window && (Math.Abs(cursor.X - dragStart.X) > 8 || Math.Abs(cursor.Y - dragStart.Y) > 8))
                {
                    popupTicks = 50;
                    captureButton.IsOpen = true;
                }
            }
        }

        private static string ReadSingleSelection(AutomationElement element, Func<bool> stillActive)
        {
            object pattern;
            if (element == null || element.Current.IsPassword || !stillActive() ||
                !element.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return null;
            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges == null || ranges.Length != 1 || !stillActive()) return null;
            string text = ranges[0].GetText(QuickTaskParser.MaxLength + 1);
            return stillActive() ? text : null;
        }

        private static string SelectedText(IntPtr target)
        {
            try
            {
                if (target == IntPtr.Zero || target != GetForegroundWindow()) return null;
                return ReadSingleSelection(AutomationElement.FocusedElement, () => target == GetForegroundWindow());
            }
            catch (ElementNotAvailableException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (COMException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static AutomationElement InspectControl(SelectionCopy source, Func<AutomationElement> query)
        {
            try
            {
                var element = query();
                if (element == null) return null;
                if (element.Current.ProcessId == source.ProcessId && !element.Current.IsPassword)
                    return element;
                source.BlockCopy();
            }
            catch (UnauthorizedAccessException) { source.BlockCopy(); }
            catch (COMException error)
            {
                if (error.ErrorCode == unchecked((int)0x80070005)) source.BlockCopy();
            }
            catch (Exception) { } // The menu's accessibility provider can disappear while closing.
            return null;
        }

        // Examine focus and the hit separately. A missing provider isn't evidence
        // of a different app, and must not bypass the other control's password check.
        private static string SelectionAt(SelectionCopy source, System.Drawing.Point point, Func<bool> allowed)
        {
            Func<bool> active = () => allowed() && !source.Blocked && source.Active;
            if (!active()) return null;
            var focus = InspectControl(source, () => source.FocusedControl);
            if (!active()) return null;
            var hit = InspectControl(source, () => source.ElementAt(point));
            if (!active()) return null;
            if (source.SelectionControl != null)
            {
                var selected = InspectControl(source, () => source.SelectionControl);
                if (!active() || !RangeContains(selected,point)) return null;
                return ReadSingleSelection(selected, active);
            }
            string value = ReadSingleSelection(hit, active);
            // A chat menu often returns focus to the user's unsent draft.
            if (!String.IsNullOrWhiteSpace(value) || source.IsChat || focus == null) return value;
            if (focus.Current.BoundingRectangle.Contains(new Point(point.X, point.Y)))
                return ReadSingleSelection(focus, active);
            return null;
        }

        private bool CanFinishOffer(SelectionCopy source)
        {
            return pendingOffer == source && captureSource != null && IsLoaded && IsEnabled && mousePacket != IntPtr.Zero && source.Active;
        }

        private async Task<bool> WaitWhileOwned(SelectionCopy source, Task operation, int timeout)
        {
            // A slow accessibility provider must not resume work if the user
            // switches away and comes back to the same chat during the wait.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!operation.IsCompleted && watch.ElapsedMilliseconds < timeout)
            {
                if (!CanFinishOffer(source))
                {
                    if (pendingOffer == source) pendingOffer = null;
                    return false;
                }
                await Task.WhenAny(operation, Task.Delay(40));
            }
            return operation.IsCompleted;
        }

        private async void ReadOffer(SelectionCopy source, System.Drawing.Point point,
            System.Drawing.Rectangle menu, double scale, uint chosen, bool nativeFirst)
        {
            if (capturing || !CanFinishOffer(source)) return;
            capturing = true;
            try
            {
                // The native menu can still be open after the user clicked PinDo.
                // Query its actual Copy command before trying a keyboard shortcut.
                await Task.Delay(50);
                if (!CanFinishOffer(source)) return;
                string text = null;
                bool requested = nativeFirst;
                bool recovering = false;
                bool shortcut = false;
                if (!nativeFirst && source.IsChat && (invokingMenu == null || invokingMenu.IsCompleted))
                {
                    source.StartWaiting();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var job = Task.Run(() => source.InvokeCopyMenu(point, menu, scale,
                        () => pendingOffer == source && watch.ElapsedMilliseconds < 2400));
                    invokingMenu = job;
                    if (await WaitWhileOwned(source, job, 2450))
                    {
                        try { requested = await job; }
                        catch (Exception) { requested = source.CancelMenuLookup(); }
                        // A Qt provider can report success without activating the row.
                        // Retry only after the call finished, the very same menu is
                        // still open and *no* clipboard change has occurred.
                        if (requested && source.Unchanged && source.SameMenu(point, menu, scale))
                        {
                            for (int i = 0; i < 10 && CanFinishOffer(source) && source.Unchanged; i++)
                                await Task.Delay(40);
                            if (!CanFinishOffer(source)) return;
                            if (source.Unchanged && source.SameMenu(point, menu, scale))
                            {
                                recovering = true;
                                requested = false;
                            }
                        }
                    }
                    else
                    {
                        // A slow invocation might have dispatched already. Never send two copies.
                        requested = source.CancelMenuLookup();
                    }
                }
                if (!requested && source.IsChat)
                {
                    // A held click or a Qt popup can retain capture after PinDo's
                    // button has closed. Only dismiss a verified source menu.
                    for (int i = 0; i < 18 && CanFinishOffer(source) &&
                        (Forms.Control.MouseButtons & Forms.MouseButtons.Left) != 0; i++) await Task.Delay(30);
                    if (!CanFinishOffer(source)) return;
                    if (recovering && (!source.Unchanged || !source.SameMenu(point, menu, scale))) requested = true;
                    if (!requested && source.DismissChatMenu(point, scale))
                    {
                        // A non-activating Qt tool window does not set GUI_INMENUMODE.
                        // Check the real popup as well as the native input state.
                        await Task.Delay(45);
                        for (int i = 0; i < 18 && CanFinishOffer(source) &&
                            (!source.ChatCopyReady || source.SameMenu(point, menu, scale)); i++)
                            await Task.Delay(30);
                    }
                    if (recovering && !source.Unchanged) requested = true;
                    if (!requested && source.SameMenu(point, menu, scale))
                    {
                        if (CanFinishOffer(source)) ShowCaptureResult("没有添加", "微信菜单仍开着，未读取文字。", null);
                        return;
                    }
                }
                if (!CanFinishOffer(source)) return;
                if (!requested && (readingSelection == null || readingSelection.IsCompleted))
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var lookup = Task.Run(() => SelectionAt(source, point,
                        () => pendingOffer == source && watch.ElapsedMilliseconds < 1000));
                    readingSelection = lookup;
                    if (await WaitWhileOwned(source, lookup, 1000))
                    {
                        try { text = await lookup; }
                        catch (Exception) { text = null; } // External UI Automation provider.
                    }
                }
                if (!CanFinishOffer(source)) return;
                if (!requested && String.IsNullOrWhiteSpace(text) && source.IsChat && !source.Blocked)
                {
                    // UIA can be absent, slow or stale in Weixin. The user's click
                    // still authorizes one Copy after independent native checks.
                    for (int i = 0; i < 14 && CanFinishOffer(source) && !source.ChatCopyReady; i++)
                        await Task.Delay(35);
                    if (CanFinishOffer(source))
                    {
                        if (recovering && !source.Unchanged) requested = true;
                        else requested = shortcut = source.RequestChatCopy(point);
                    }
                }
                if (requested)
                {
                    text = null; // A collapsed UIA range can return "" before Copy.
                    // Keep a manually chosen clipboard revision pinned. For an
                    // automatic Copy, allow the original app to publish text in
                    // stages. Wait one quiet tick and recheck ownership at read.
                    uint last = 0;
                    for (int i = 0; i < 52 && CanFinishOffer(source) && !source.Blocked; i++)
                    {
                        uint current = source.FreshSequence();
                        if (nativeFirst && chosen == 0) chosen = current;
                        if (current != 0 && current == (nativeFirst ? chosen : last))
                            text = source.ReadFresh(current);
                        if (text != null) break;
                        last = current;
                        await Task.Delay(35);
                    }
                }
                if (!CanFinishOffer(source)) return;
                if (source.IsChat && String.IsNullOrWhiteSpace(text))
                {
                    string message = source.Blocked ? "选区受保护或焦点已改变。" :
                        !requested ? "无法确认微信选区，请重新选中文字。" :
                        !source.Unchanged ? "微信没有返回可确认来源的文字。" :
                        shortcut ? "微信没有响应复制快捷键。" : "微信菜单没有返回选中文字。";
                    ShowCaptureResult("没有添加", message, null);
                    return;
                }
                RunTrayAction(() => SaveSelection(text));
            }
            finally { pendingOffer = null; capturing = false; }
        }

        private async void ReadSelection()
        {
            if (capturing) return;
            capturing = true;
            try
            {
                IntPtr target = GetForegroundWindow();
                string text = null;
                // A slow provider must not block the UI or spawn unbounded workers.
                if (readingSelection == null || readingSelection.IsCompleted)
                {
                    readingSelection = Task.Run(() => SelectedText(target));
                    if (await Task.WhenAny(readingSelection, Task.Delay(1500)) == readingSelection)
                    {
                        try { text = await readingSelection; }
                        catch (Exception) { text = null; } // Third-party UI Automation provider.
                    }
                }
                if (captureSource == null || !IsLoaded || target != GetForegroundWindow()) return;
                RunTrayAction(() => OpenCapture(text, "没有读到选中文字。请复制文字，再右击 PinDo 的「＋」选择「从剪贴板添加」。"));
            }
            finally { capturing = false; }
        }

        private void PasteTask()
        {
            if (capturing) return;
            string text = null;
            try { text = Clipboard.GetText(TextDataFormat.UnicodeText); }
            catch (ExternalException) { }
            OpenCapture(text, "剪贴板为空、正忙或没有文字。请重新复制一段文字。");
        }

        internal static string SuggestCategory(string text, string preferred, CategoryColorProfile choices)
        {
            if (!String.IsNullOrEmpty(preferred)) return preferred;
            string id = TaskCategoryModel.Predict(text);
            return id != null && choices.Options().Any(c => c.Id == id && !c.IsCustom) ? id : null;
        }

        internal static string CaptureCategory(TaskItem draft, IEnumerable<TaskItem> history, CategorySelection selection,
            CategoryColorProfile choices, out string origin)
        {
            // A pin keeps a category visible. Only a deliberate selection overrides a prediction.
            if (selection.TemporaryId != null)
            {
                origin = CategorySelection.ManualOrigin;
                return selection.TemporaryId;
            }
            string id = PersonalCategory.Predict(history, choices, draft.Title);
            if (id != null)
            {
                origin = "个性化建议";
                return id;
            }
            id = SuggestCategory(draft.SourceText, null, choices);
            origin = id != null ? "模型建议" :
                selection.PreferredId != null ? "沿用固定分类" : "默认分类";
            return id ?? selection.PreferredId;
        }

        private void OpenCapture(string text, string unavailable)
        {
            HideOffer();
            captureButton.IsOpen = false;
            Reveal();
            if (IsBackgroundMode) return;
            if (String.IsNullOrWhiteSpace(text) || text.Length > QuickTaskParser.MaxLength)
            {
                AppDialog.Notice(this, "从文字添加", text != null && text.Length > QuickTaskParser.MaxLength
                    ? "文字超过 " + QuickTaskParser.MaxLength + " 个字符，请选取较短的消息。" : unavailable);
                return;
            }
            string warning;
            TaskItem draft;
            try { draft = QuickTaskParser.Parse(text, DateTime.Now, out warning); }
            catch (ArgumentException)
            {
                AppDialog.Notice(this, "无法识别文字", "文字中含有无效字符，请重新选择。");
                return;
            }
            Edit(null, null, draft, warning);
        }
    }
}
