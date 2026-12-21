using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace DeskCard
{
    // One right-click only. Keeping a sequence number does not read the clipboard.
    internal class SelectionCopy
    {
        internal readonly IntPtr Window;
        internal readonly uint ProcessId;
        internal readonly bool IsChat;
        internal AutomationElement SelectionControl;
        private uint before;
        private int menuCommand; // 0 searching, 1 dispatched, 2 cancelled
        private volatile bool blocked;
        internal void BlockCopy() { blocked = true; }
        internal bool Blocked { get { return blocked; } }

        internal bool ClaimMenuCopy() { return Interlocked.CompareExchange(ref menuCommand, 1, 0) == 0; }
        internal bool CancelMenuLookup() { return Interlocked.CompareExchange(ref menuCommand, 2, 0) == 1; }

        internal SelectionCopy(IntPtr window)
        {
            Window = window;
            ProcessId = ProcessOf(window);
            before = GetClipboardSequenceNumber();
            if (ProcessId == 0) return;
            try
            {
                using (var process = Process.GetProcessById((int)ProcessId))
                    IsChat = ChatProcess(process.ProcessName);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // For deterministic tests with no system clipboard or input.
        protected SelectionCopy(IntPtr window, uint pid, uint initial, string name)
        {
            Window = window;
            ProcessId = pid;
            before = initial;
            IsChat = ChatProcess(name);
        }

        private static bool ChatProcess(string name)
        {
            return String.Equals(name, "Weixin", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "WeChat", StringComparison.OrdinalIgnoreCase);
        }

        private static uint ProcessOf(IntPtr hwnd)
        {
            uint pid;
            return hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out pid) != 0 ? pid : 0;
        }

        internal virtual bool Active
        {
            get { return ProcessId != 0 && Window == GetForegroundWindow() && ProcessOf(Window) == ProcessId; }
        }

        internal virtual AutomationElement ElementAt(System.Drawing.Point p)
        {
            return AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
        }
        internal virtual AutomationElement FocusedControl { get { return AutomationElement.FocusedElement; } }

        internal virtual bool InvokeCopyMenu(System.Drawing.Point point, System.Drawing.Rectangle menu,
            double scale, Func<bool> allowed)
        {
            return SelectionMenuCopy.TryInvoke(this, point, menu, scale, allowed);
        }

        protected virtual uint Sequence { get { return GetClipboardSequenceNumber(); } }
        protected virtual uint Writer { get { return ProcessOf(GetClipboardOwner()); } }
        internal void StartWaiting() { before = Sequence; }
        internal bool Unchanged { get { return before != 0 && before == Sequence; } }
        internal virtual bool SameMenu(System.Drawing.Point point, System.Drawing.Rectangle expected, double scale)
        {
            return IsChat && Active && !expected.IsEmpty &&
                SelectionPlacement.FindMenu(Window, point, scale, true) == expected;
        }

        internal uint FreshSequence()
        {
            uint current = Sequence;
            return current != 0 && before != 0 && current != before && Active && Writer == ProcessId ? current : 0;
        }

        internal string ReadFresh(uint expected)
        {
            if (expected == 0 || FreshSequence() != expected) return null;
            string value = ReadUnicode(expected);
            return FreshSequence() == expected && !String.IsNullOrWhiteSpace(value) ? value : null;
        }

        protected virtual string ReadUnicode(uint expected)
        {
            // Check again with the clipboard locked. Never clear, replace or restore it.
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                const uint unicodeText = 13;
                if (FreshSequence() != expected || !IsClipboardFormatAvailable(unicodeText)) return null;
                IntPtr data = GetClipboardData(unicodeText);
                if (data == IntPtr.Zero) return null;
                int limit = (int)Math.Min((ulong)QuickTaskParser.MaxLength + 1, GlobalSize(data).ToUInt64() / 2);
                if (limit == 0) return null;
                IntPtr chars = GlobalLock(data);
                if (chars == IntPtr.Zero) return null;
                try
                {
                    int n = 0;
                    while (n < limit && Marshal.ReadInt16(chars, n * 2) != 0) n++;
                    return Marshal.PtrToStringUni(chars, n);
                }
                finally { GlobalUnlock(data); }
            }
            finally { CloseClipboard(); }
        }

        // Only the visibly labelled WeChat action can request the normal Copy shortcut.
        // Never send a shortcut to arbitrary apps (e.g. Ctrl+C interrupts a terminal).
        internal bool RequestChatCopy(System.Drawing.Point point = default(System.Drawing.Point))
        {
            if (!ChatCopyReady || !SafeOrigin(point)) return false;
            StartWaiting();
            return before != 0 && !blocked && Active && SendCopy();
        }

        internal bool ChatCopyReady { get { return IsChat && !blocked && Active && ReadyForCopy(); } }

        internal static bool PasswordStyle(string name, int style)
        {
            const int esPassword = 0x20;
            return (style & esPassword) != 0 && (String.Equals(name, "Edit", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase));
        }

        // Weixin may expose no UI Automation document at all. Independently
        // verify the hit HWND and keyboard focus before asking Windows to copy.
        // A known password / foreign UIA control always vetoes this fallback.
        private bool OwnedControl(IntPtr handle)
        {
            const uint root = 2; // GA_ROOT
            if (handle == IntPtr.Zero || ProcessOf(handle) != ProcessId || GetAncestor(handle, root) != Window) return false;
            var name = new System.Text.StringBuilder(256);
            return GetClassName(handle, name, name.Capacity) != 0 && !PasswordStyle(name.ToString(), GetWindowLong(handle, -16));
        }

        protected virtual bool SafeOrigin(System.Drawing.Point point)
        {
            var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            return GetGUIThreadInfo(0, ref info) && info.Active == Window &&
                (info.Focus == IntPtr.Zero || OwnedControl(info.Focus)) &&
                OwnedControl(WindowFromPoint(point)) && KeysReleased();
        }

        private static bool KeysReleased()
        {
            // Mouse buttons, Shift, Ctrl, Alt, Win, Esc and C must all be up.
            foreach (int key in new [] { 1, 2, 16, 17, 18, 27, 91, 92, 67 })
                if (GetAsyncKeyState(key) < 0) return false;
            return true;
        }

        internal virtual bool DismissChatMenu(System.Drawing.Point point, double scale)
        {
            if (!IsChat || !Active || !KeysReleased()) return false;
            var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (!GetGUIThreadInfo(0, ref info) || info.Active != Window || (info.Flags & 2) != 0 ||
                (info.Focus != IntPtr.Zero && ProcessOf(info.Focus) != ProcessId) ||
                (info.Capture != IntPtr.Zero && ProcessOf(info.Capture) != ProcessId) ||
                (info.MenuOwner != IntPtr.Zero && ProcessOf(info.MenuOwner) != ProcessId)) return false;
            // A chat popup can keep the selection while consuming Ctrl+C. Dismiss
            // only an actual source menu, never send Esc to a bare chat or dialog.
            bool native = (info.Flags & 0x1c) != 0;
            if (!native && SelectionPlacement.FindMenu(Window, point, scale, true).IsEmpty &&
                !SelectionPlacement.CapturedMenu(Window, info.Capture, point, scale)) return false;
            var keys = new [] { Key(27, false), Key(27, true) };
            return Active && KeysReleased() && SendInput(2, keys, Marshal.SizeOf(typeof(Input))) == 2;
        }

        protected virtual bool ReadyForCopy()
        {
            var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (!GetGUIThreadInfo(0, ref info) || info.Active != Window || info.Capture != IntPtr.Zero ||
                info.MenuOwner != IntPtr.Zero || (info.Flags & 0x1e) != 0 ||
                (info.Focus != IntPtr.Zero && ProcessOf(info.Focus) != ProcessId)) return false;
            return KeysReleased();
        }

        protected virtual bool SendCopy()
        {
            var keys = new [] { Key(17, false), Key(67, false), Key(67, true), Key(17, true) };
            return SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Input))) == keys.Length;
        }

        private static Input Key(ushort code, bool up)
        {
            return new Input { Kind = 1, Value = new InputValue { Key = new Keyboard { Code = code, Flags = up ? 2u : 0u } } };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Input { public uint Kind; public InputValue Value; }
        [StructLayout(LayoutKind.Explicit)]
        private struct InputValue
        {
            [FieldOffset(0)] public Keyboard Key;
            [FieldOffset(0)] public Mouse Padding; // INPUT uses the larger union size on both x86 and x64.
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Keyboard { public ushort Code, Scan; public uint Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Mouse { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(System.Drawing.Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flag);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(
            IntPtr hwnd, System.Text.StringBuilder name, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    }
}
