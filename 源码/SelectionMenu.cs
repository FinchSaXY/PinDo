using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DeskCard
{
    // Chat clients with opaque text controls may not expose a UIA selection.
    // Track geometry only, including the system's double-click settings.
    internal sealed class SelectionGesture
    {
        private Drawing.Point start, end;
        private IntPtr source;
        private bool down, ready, pending, click, twice;
        private int at, pressed, first;
        internal bool PendingDrag { get { return pending && !twice; } }
        internal bool PendingDoubleClick { get { return pending && twice; } }

        internal void Clear() { down = ready = pending = click = twice = false; source = IntPtr.Zero; }

        internal bool Button(int flags, IntPtr window, Drawing.Point p, int now)
        {
            if (window == IntPtr.Zero) { Clear(); return false; }
            if ((flags & 1) != 0)
            {
                var size = Forms.SystemInformation.DoubleClickSize;
                bool again = click && source == window &&
                    unchecked((uint)(now - first)) <= Forms.SystemInformation.DoubleClickTime &&
                    Math.Abs(start.X - p.X) <= size.Width / 2 && Math.Abs(start.Y - p.Y) <= size.Height / 2;
                Clear();
                twice = again;
                first = now;
                start = p;
                source = window;
                down = true;
            }
            if (source != window) { Clear(); return false; }
            if ((flags & 2) != 0 && down)
            {
                down = false;
                end = p;
                at = now;
                click = Math.Abs(start.X - p.X) < 5 && Math.Abs(start.Y - p.Y) < 5;
                twice &= click;
                ready = !click || twice;
            }
            if ((flags & 4) != 0)
            {
                bool multi = Math.Abs(end.Y - start.Y) > 12;
                click = false;
                pending = ready && unchecked((uint)(now - at)) <= 12000 && (twice || (
                    p.Y >= Math.Min(start.Y, end.Y) - 32 && p.Y <= Math.Max(start.Y, end.Y) + 32 &&
                    (multi || (p.X >= Math.Min(start.X, end.X) - 32 && p.X <= Math.Max(start.X, end.X) + 32))));
                pressed = now;
                ready = false;
            }
            if ((flags & 8) == 0 || !pending) return false;
            Clear();
            return unchecked((uint)(now - pressed)) < 2000;
        }
    }

    internal sealed partial class TaskCardWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceRegistration
        {
            public ushort Page, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterRawInputDevices(ref DeviceRegistration devices, uint count, uint size);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint header);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Drawing.Point pt);

        private readonly SelectionGesture gesture = new SelectionGesture();
        private readonly DispatcherTimer offerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private MenuItem rightClickMenu;
        private HwndSource offer;
        private IntPtr mousePacket;
        private SelectionCopy offeredCopy;
        private volatile SelectionCopy pendingOffer;
        private Drawing.Point offerPoint;
        private Drawing.Rectangle offerMenu;
        private TextBlock offerCaption;
        private Drawing.Rectangle offerBounds;
        private int menuClickedAt, chosenAt;
        private uint copiedSequence;
        private bool menuClicked;
        private bool disableRightClick;
        private int offerTime;

        private void SetSelectionMouse(bool enable)
        {
            rightPress = null;
            pendingOffer = null;
            HideOffer();
            gesture.Clear();
            if (!enable && mousePacket == IntPtr.Zero) return;
            var device = new DeviceRegistration { Page = 1, Usage = 2, Flags = enable ? 0x100u : 1u,
                Target = enable ? captureSource.Handle : IntPtr.Zero };
            // INPUTSINK only; never suppress, hook or synthesize the other program's clicks.
            bool registered = RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf(typeof(DeviceRegistration)));
            if (enable && registered)
            {
                if (mousePacket == IntPtr.Zero) mousePacket = Marshal.AllocHGlobal(96);
                rightClickMenu.Header = "划词右键：已开启";
            }
            else
            {
                if (mousePacket != IntPtr.Zero) Marshal.FreeHGlobal(mousePacket);
                mousePacket = IntPtr.Zero;
                rightClickMenu.Header = enable ? "划词右键：不可用，点击重试" : "划词右键：已关闭";
            }
        }

        private void SwitchSelectionMouse()
        {
            disableRightClick = mousePacket != IntPtr.Zero;
            SetSelectionMouse(!disableRightClick);
            if (items.Count == 0) Render();
            ScheduleWindowLayoutSave();
        }

        private void SelectionMouseInput(IntPtr raw)
        {
            if (mousePacket == IntPtr.Zero) return;
            uint size = 96, header = (uint)(8 + 2 * IntPtr.Size);
            uint read = GetRawInputData(raw, 0x10000003, mousePacket, ref size, header);
            if (read == UInt32.MaxValue || read < header + 8 || Marshal.ReadInt32(mousePacket) != 0) return;
            int flags = Marshal.ReadInt16(mousePacket, (int)header + 4) & 15;
            if (flags == 0) return;
            SelectionMouseButton(flags, GetForegroundWindow(), Forms.Control.MousePosition, Environment.TickCount);
        }

        private void SelectionMouseButton(int flags, IntPtr active, Drawing.Point point, int tick)
        {
            if ((flags & 5) != 0) rightPress = null;
            // If the user has clicked elsewhere while a slow provider is responding,
            // don't issue Ctrl+C on a new selection in the same chat window.
            // A matching WM_INPUT can follow our own button-down message.
            if ((flags & 4) != 0 || ((flags & 1) != 0 && unchecked((uint)(tick - chosenAt)) > 65))
                pendingOffer = null;
            if (offer != null && (flags & 5) != 0)
            {
                // An open native menu may have mouse capture. The first click still counts
                // only if it hits our own visible top-level button.
                if ((flags & 1) != 0 && WindowFromPoint(point) == offer.Handle)
                {
                    ChooseOffer();
                    return;
                }
                // The user can choose the source app's own Copy command first.
                // Keep only its sequence number until they explicitly click PinDo.
                if (!menuClicked && copiedSequence == 0 && (flags & 1) != 0 && offeredCopy.Active &&
                    (offerMenu.IsEmpty || offerMenu.Contains(point)))
                {
                    menuClickedAt = tick;
                    menuClicked = true;
                    return;
                }
                HideOffer();
            }
            if (offer != null || captureSource == null || active == captureSource.Handle || !IsEnabled || capturing)
            {
                rightPress = null;
                gesture.Clear();
                return;
            }
            bool recognized = gesture.Button(flags, active, point, tick);
            if ((flags & 4) != 0 && active != IntPtr.Zero)
                BeginSelectionCheck(active,point,tick,gesture.PendingDrag);
            if ((flags & 8) != 0 && rightPress != null)
                FinishSelectionCheck(rightPress,active,point,tick,recognized);
        }

        private bool PositionOffer(bool opening)
        {
            // Read the DPI from the offer's monitor, not the one hosting the board.
            double scale = offer.CompositionTarget.TransformToDevice.M11;
            Drawing.Rectangle avoid;
            var menu = SelectionPlacement.FindMenu(offeredCopy.Window, offerPoint, scale, offeredCopy.IsChat,
                out avoid, offer.Handle);
            if (!opening && avoid.IsEmpty) return true; // Keep the last position during animation gaps.
            offerMenu = menu; // Only a strictly matched menu is eligible for the Copy command.
            var area = Forms.Screen.FromPoint(offerPoint).WorkingArea;
            var box = SelectionPlacement.Bounds(offerPoint, area, scale, avoid, offeredCopy.IsChat);
            if (box.IsEmpty) return false;
            if (!opening && box == offerBounds) return true;
            offerBounds = box;
            return SetWindowPos(offer.Handle, TopmostWindow, box.Left, box.Top, box.Width, box.Height,
                NoActivate | ShowPositionedWindow);
        }

        private void ShowOffer(IntPtr active, Drawing.Point p, SelectionCopy source = null)
        {
            HideOffer();
            HideCaptureResult();
            offeredCopy = source ?? new SelectionCopy(active);
            offerPoint = p;
            copiedSequence = 0;
            menuClicked = false;
            offerMenu = Drawing.Rectangle.Empty;
            var area = Forms.Screen.FromPoint(p).WorkingArea;
            double scale = captureSource.CompositionTarget.TransformToDevice.M11;
            // This initial rectangle only chooses a monitor for the hidden HWND.
            var box = SelectionPlacement.Bounds(p, area, scale, Drawing.Rectangle.Empty);
            try
            {
                var options = new HwndSourceParameters("添加到 PinDo", box.Width, box.Height) {
                    PositionX = box.X, PositionY = box.Y, WindowStyle = PopupWindowStyle,
                    ExtendedWindowStyle = ExtendedNoActivate | ExtendedToolWindow | ExtendedTopmost,
                    UsesPerPixelOpacity = true, HwndSourceHook = OfferProcedure
                };
                offer = new HwndSource(options);
                const string label = "＋  添加到 PinDo";
                offerCaption = new TextBlock { Text = label, Foreground = Paint("#126F68"),
                    FontFamily = FontFamily, FontSize = 13, FontWeight = FontWeights.SemiBold };
                var button = new Border { Background = Paint("#FCFEFD"), CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1), BorderBrush = Paint("#C6DCD7"), Padding = new Thickness(6, 0, 6, 0),
                    Child = new Viewbox { Child = offerCaption, StretchDirection = StretchDirection.DownOnly }, Cursor = Cursors.Hand };
                AutomationProperties.SetName(button, "将选中文字直接保存到 PinDo");
                button.MouseEnter += delegate { button.Background = Paint("#DEF4EF"); };
                button.MouseLeave += delegate { button.Background = Paint("#FCFEFD"); };
                offer.RootVisual = button;
                offerTime = Environment.TickCount;
                if (!PositionOffer(true)) { HideOffer(); return; }
                offerTimer.Interval = TimeSpan.FromMilliseconds(45);
                offerTimer.Start();
            }
            catch (System.ComponentModel.Win32Exception) { HideOffer(); }
            catch (InvalidOperationException) { HideOffer(); }
        }

        private IntPtr OfferProcedure(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == MouseActivateMessage) { handled = true; return new IntPtr(DoNotActivate); }
            if (message == 0x0201 && offer != null && hwnd == offer.Handle)
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(delegate { if (offer != null && offer.Handle == hwnd) ChooseOffer(); }));
            }
            return IntPtr.Zero;
        }

        private void CheckOffer(object sender, EventArgs e)
        {
            if (offer == null) return;
            int now = Environment.TickCount;
            uint age = unchecked((uint)(now - offerTime));
            if (!offeredCopy.Active || age >= 6500u || capturing || !IsEnabled) { HideOffer(); return; }
            if (age >= 225 && offerTimer.Interval.TotalMilliseconds < 120)
                offerTimer.Interval = TimeSpan.FromMilliseconds(120);
            if (copiedSequence != 0)
            {
                if (offeredCopy.FreshSequence() != copiedSequence) HideOffer();
                return;
            }
            if (menuClicked)
            {
                copiedSequence = offeredCopy.FreshSequence();
                if (copiedSequence != 0)
                {
                    offerTime = now;
                    offerCaption.Text = "＋  添加已复制文字";
                    AutomationProperties.SetName(offer.RootVisual, "将刚复制的文字添加到 PinDo");
                }
                else if (unchecked((uint)(now - menuClickedAt)) > 950) HideOffer();
                return;
            }
            // Some apps resize or flip a menu after the first visible frame.
            // Keep tracking briefly even after the first match; stop on a click.
            if (age < 950 && !PositionOffer(false)) HideOffer();
        }

        private void HideOffer()
        {
            offerTimer.Stop();
            var old = offer;
            offer = null;
            offeredCopy = null;
            offerCaption = null;
            if (old != null) old.Dispose();
        }

        private void ChooseOffer()
        {
            if (offer == null) return;
            SelectionCopy source = offeredCopy;
            var point = offerPoint;
            var menu = offerMenu;
            double scale = offer.CompositionTarget.TransformToDevice.M11;
            bool nativeFirst = menuClicked;
            uint chosen = copiedSequence != 0 ? copiedSequence : menuClicked ? source.FreshSequence() : 0;
            HideOffer();
            gesture.Clear();
            // Raw input can enter from a native message loop without WPF's
            // synchronization context. Start all async UI work on the dispatcher.
            if (source.Active)
            {
                pendingOffer = source;
                chosenAt = Environment.TickCount;
                Dispatcher.BeginInvoke(new Action(() => RunTrayAction(() => ReadOffer(source, point, menu, scale, chosen, nativeFirst))));
            }
        }
    }
}
