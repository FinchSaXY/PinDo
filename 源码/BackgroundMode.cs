using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private const string BackgroundButtonLabel = "Pin";
        private const string RestorePinHint = "双击「" + BackgroundButtonLabel + "」";
        private const int ExtendedStyle = -20;
        private const int ExtendedTopmost = 0x00000008;
        private const int ExtendedToolWindow = 0x00000080;
        private const int ExtendedTransparent = 0x00000020;
        private const int ExtendedNoActivate = 0x08000000;
        private const int BackgroundStyle = ExtendedTransparent | ExtendedNoActivate;
        private const uint KeepBounds = 0x0001 | 0x0002;
        private const uint KeepZOrder = 0x0004;
        private const uint NoActivate = 0x0010;
        private const uint FrameChanged = 0x0020;
        private const uint ShowPositionedWindow = 0x0040;
        private const uint NoOwnerZOrder = 0x0200;
        private const uint PositionFlags = KeepBounds | NoActivate | NoOwnerZOrder;
        private const int DestroyMessage = 0x0002;
        private const int MouseActivateMessage = 0x0021;
        private const int LeftButtonDoubleClickMessage = 0x0203;
        private const int HotKeyMessage = 0x0312;
        private const int DpiChangedMessage = 0x02E0;
        private const int BackgroundHotKey = 0x4B43;
        private const uint AltControlNoRepeat = 0x0001 | 0x0002 | 0x4000;
        private const uint KeyB = 0x42;
        private const int DoNotActivate = 3;
        private const int NoActivateAndDiscardClick = 4;
        private const int HideWindow = 0;
        private const int ShowWithoutActivating = 8;
        private const int DoubleClickClassStyle = 0x0008;
        private const int PopupWindowStyle = unchecked((int)0x80000000);
        private const uint PreviousWindow = 3;
        private static readonly IntPtr TopmostWindow = new IntPtr(-1);
        private static readonly IntPtr NotTopmostWindow = new IntPtr(-2);
        private static readonly IntPtr BottomWindow = new IntPtr(1);

        private HwndSource backgroundSource;
        private HwndSource recoveryButtonSource;
        private Int32Rect recoveryButtonBounds;
        private Button hiddenRecoveryAnchor;
        private double recoveryAnchorOpacity;
        private bool backgroundHotKeyRegistered;
        private bool topmostBeforeBackground;
        private int styleBeforeBackground;

        private bool IsBackgroundMode { get; set; }

        private string BackgroundRecoveryHint
        {
            get
            {
                if (hiddenRecoveryAnchor != null)
                    return RestorePinHint + (backgroundHotKeyRegistered ? "恢复 · Ctrl+Alt+B" : "或重开程序恢复");
                return backgroundHotKeyRegistered ? "Ctrl+Alt+B 或重开程序恢复" : "重新打开程序可恢复操作";
            }
        }

        private void InitializeBackgroundMode()
        {
            SourceInitialized += delegate
            {
                backgroundSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                if (backgroundSource != null)
                    backgroundSource.AddHook(BackgroundWindowProcedure);
            };
            Closed += delegate
            {
                CloseRecoveryButton();
                if (backgroundSource != null && !backgroundSource.IsDisposed)
                {
                    ReleaseBackgroundHotKey(backgroundSource.Handle);
                    backgroundSource.RemoveHook(BackgroundWindowProcedure);
                }
                backgroundSource = null;
            };
        }

        private void ToggleBackgroundMode()
        {
            if (IsBackgroundMode)
            {
                Reveal();
                return;
            }
            if (collapsed || backgroundSource == null || backgroundSource.IsDisposed)
                return;

            IntPtr handle = backgroundSource.Handle;
            topmostBeforeBackground = Topmost;
            IntPtr backgroundOrder = topmostBeforeBackground ? TopmostWindow : BottomWindow;
            if (!ChangeBackgroundStyle(handle, BackgroundStyle, backgroundOrder, topmostBeforeBackground,
                out styleBeforeBackground))
                return;

            IsBackgroundMode = true;
            backgroundHotKeyRegistered = RegisterHotKey(handle, BackgroundHotKey, AltControlNoRepeat, KeyB);
            if (IsMouseCaptureWithin)
                Mouse.Capture(null);
            if (IsKeyboardFocusWithin)
                Keyboard.ClearFocus();
            ApplyBackgroundAppearance();

            // Let Windows choose the next foreground window, then redisplay the card without activation.
            if (GetForegroundWindow() == handle)
            {
                ShowWindow(handle, HideWindow);
                if (!PositionWindow(handle, backgroundOrder, ShowPositionedWindow))
                {
                    ShowWindow(handle, ShowWithoutActivating);
                    PositionWindow(handle, backgroundOrder, 0);
                }
            }

            LocationChanged += RefreshRecoveryButton;
            LayoutUpdated += RefreshRecoveryButton;
            RefreshRecoveryButton(this, EventArgs.Empty);
        }

        private void ExitBackgroundMode()
        {
            if (!IsBackgroundMode || backgroundSource == null || backgroundSource.IsDisposed)
                return;

            IntPtr handle = backgroundSource.Handle;
            int ignored;
            IntPtr restoredOrder = topmostBeforeBackground ? TopmostWindow : IntPtr.Zero;
            if (!ChangeBackgroundStyle(handle, styleBeforeBackground, restoredOrder, topmostBeforeBackground, out ignored))
                return;

            ReleaseBackgroundHotKey(handle);
            IsBackgroundMode = false;
            CloseRecoveryButton();
            Topmost = topmostBeforeBackground;
            ApplyBackgroundAppearance();
        }

        private void RefreshRecoveryButton(object sender, EventArgs args)
        {
            if (!IsBackgroundMode || backgroundButton == null || !backgroundButton.IsVisible ||
                backgroundButton.ActualWidth <= 0 || backgroundButton.ActualHeight <= 0 ||
                PresentationSource.FromVisual(backgroundButton) != backgroundSource)
                return;

            // PointToScreen supplies device pixels, including the current monitor's DPI.
            Point first = backgroundButton.PointToScreen(new Point());
            Point last = backgroundButton.PointToScreen(new Point(backgroundButton.ActualWidth, backgroundButton.ActualHeight));
            int left = (int)Math.Round(first.X);
            int top = (int)Math.Round(first.Y);
            var bounds = new Int32Rect(left, top, Math.Max(1, (int)Math.Round(last.X) - left),
                Math.Max(1, (int)Math.Round(last.Y) - top));
            try
            {
                bool created = recoveryButtonSource == null;
                if (created)
                    CreateRecoveryButton(bounds);
                if (created || bounds != recoveryButtonBounds)
                {
                    recoveryButtonBounds = bounds;
                    if (!PositionRecoveryButton(bounds, created))
                    {
                        AbandonRecoveryButton();
                        return;
                    }
                }
            }
            catch (Win32Exception)
            {
                AbandonRecoveryButton();
                return;
            }
            catch (InvalidOperationException)
            {
                AbandonRecoveryButton();
                return;
            }

            if (hiddenRecoveryAnchor != backgroundButton)
            {
                RestoreRecoveryAnchor();
                hiddenRecoveryAnchor = backgroundButton;
                recoveryAnchorOpacity = hiddenRecoveryAnchor.Opacity;
                hiddenRecoveryAnchor.Opacity = 0;
                RenderSaveState();
            }
        }

        private bool PositionRecoveryButton(Int32Rect bounds, bool created)
        {
            IntPtr handle = recoveryButtonSource.Handle;
            IntPtr after = IntPtr.Zero;
            uint flags = NoActivate | NoOwnerZOrder | ShowPositionedWindow;
            if (!created)
                flags |= KeepZOrder;
            else if (topmostBeforeBackground)
                after = TopmostWindow;
            else
            {
                // Keep the owned button just above the card and below unrelated windows.
                IntPtr previous = GetWindow(backgroundSource.Handle, PreviousWindow);
                if (previous == handle)
                    flags |= KeepZOrder;
                else if (previous != IntPtr.Zero && (GetWindowLong(previous, ExtendedStyle) & ExtendedTopmost) == 0)
                    after = previous;
            }
            return SetWindowPos(handle, after, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
        }

        private void CreateRecoveryButton(Int32Rect bounds)
        {
            var options = new HwndSourceParameters(BackgroundButtonLabel + " 恢复", bounds.Width, bounds.Height)
            {
                PositionX = bounds.X,
                PositionY = bounds.Y,
                ParentWindow = backgroundSource.Handle,
                WindowStyle = PopupWindowStyle,
                ExtendedWindowStyle = ExtendedToolWindow | ExtendedNoActivate |
                    (topmostBeforeBackground ? ExtendedTopmost : 0),
                WindowClassStyle = DoubleClickClassStyle,
                UsesPerPixelOpacity = true,
                HwndSourceHook = RecoveryButtonProcedure
            };
            recoveryButtonSource = new HwndSource(options);
            var label = new TextBlock
            {
                Text = BackgroundButtonLabel,
                FontFamily = FontFamily,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Paint("#11665D"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(label, RestorePinHint + "恢复操作");
            recoveryButtonSource.RootVisual = new Border
            {
                Child = label,
                Background = Paint("#D4EFEC"),
                BorderBrush = Paint("#99C8C2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Cursor = Cursors.Hand,
                ToolTip = new ToolTip
                {
                    Content = backgroundHotKeyRegistered
                        ? RestorePinHint + "或按 Ctrl+Alt+B 恢复。也可重新打开程序。"
                        : RestorePinHint + "或重新打开程序恢复。",
                    IsHitTestVisible = false
                }
            };
        }

        private IntPtr RecoveryButtonProcedure(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (IsBackgroundMode && message == DpiChangedMessage)
                RefreshRecoveryButtonAfterDpiChange();

            if (message == MouseActivateMessage)
            {
                handled = true;
                return new IntPtr(DoNotActivate);
            }
            if (message == LeftButtonDoubleClickMessage && IsBackgroundMode)
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (IsBackgroundMode && recoveryButtonSource != null && recoveryButtonSource.Handle == handle)
                        Reveal();
                }));
            }
            return IntPtr.Zero;
        }

        private void RefreshRecoveryButtonAfterDpiChange()
        {
            recoveryButtonBounds = Int32Rect.Empty;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                RefreshRecoveryButton(this, EventArgs.Empty);
            }));
        }

        private void CloseRecoveryButton()
        {
            LocationChanged -= RefreshRecoveryButton;
            LayoutUpdated -= RefreshRecoveryButton;
            if (recoveryButtonSource != null)
            {
                recoveryButtonSource.Dispose();
                recoveryButtonSource = null;
            }
            recoveryButtonBounds = Int32Rect.Empty;
            RestoreRecoveryAnchor();
        }

        private void RestoreRecoveryAnchor()
        {
            if (hiddenRecoveryAnchor != null)
            {
                hiddenRecoveryAnchor.Opacity = recoveryAnchorOpacity;
                hiddenRecoveryAnchor = null;
            }
        }

        private void AbandonRecoveryButton()
        {
            CloseRecoveryButton();
            RenderSaveState();
        }

        private IntPtr BackgroundWindowProcedure(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == DestroyMessage)
                ReleaseBackgroundHotKey(handle);

            if (IsBackgroundMode && message == DpiChangedMessage)
                RefreshRecoveryButtonAfterDpiChange();

            if (IsBackgroundMode && message == MouseActivateMessage)
            {
                handled = true;
                return new IntPtr(NoActivateAndDiscardClick);
            }

            if (IsBackgroundMode && backgroundHotKeyRegistered && message == HotKeyMessage && wParam.ToInt64() == BackgroundHotKey)
            {
                handled = true;
                Reveal();
            }

            return IntPtr.Zero;
        }

        private void ReleaseBackgroundHotKey(IntPtr handle)
        {
            if (backgroundHotKeyRegistered)
            {
                UnregisterHotKey(handle, BackgroundHotKey);
                backgroundHotKeyRegistered = false;
            }
        }

        private static bool ChangeBackgroundStyle(IntPtr handle, int bits, IntPtr after, bool topmost, out int previousBits)
        {
            SetLastError(0);
            int style = GetWindowLong(handle, ExtendedStyle);
            previousBits = style & BackgroundStyle;
            if (style == 0 && Marshal.GetLastWin32Error() != 0)
                return false;

            int updated = (style & ~BackgroundStyle) | bits;
            if (updated != style && !WriteExtendedStyle(handle, updated))
                return false;
            if (PositionWindow(handle, after, FrameChanged) &&
                ((GetWindowLong(handle, ExtendedStyle) & ExtendedTopmost) != 0) == topmost)
                return true;

            if (updated != style)
                WriteExtendedStyle(handle, style);
            PositionWindow(handle, (style & ExtendedTopmost) != 0, FrameChanged);
            return false;
        }

        private static bool PositionWindow(IntPtr handle, bool topmost, uint flags)
        {
            return PositionWindow(handle, topmost ? TopmostWindow : NotTopmostWindow, flags);
        }

        private static bool PositionWindow(IntPtr handle, IntPtr after, uint flags)
        {
            // Reposition without activating the board or moving any owned windows.
            return SetWindowPos(handle, after, 0, 0, 0, 0, PositionFlags | flags);
        }

        private static bool WriteExtendedStyle(IntPtr handle, int style)
        {
            SetLastError(0);
            return SetWindowLong(handle, ExtendedStyle, style) != 0 || Marshal.GetLastWin32Error() == 0;
        }

        [DllImport("kernel32.dll")]
        private static extern void SetLastError(uint error);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true, SetLastError = true)]
        private static extern int GetWindowLong(IntPtr handle, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true, SetLastError = true)]
        private static extern int SetWindowLong(IntPtr handle, int index, int value);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr handle, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr handle, uint command);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr handle, int command);
    }
}
