using System;
using System.Diagnostics;
using System.Windows.Automation;

namespace DeskCard
{
    // This double never calls user32, reads the real clipboard or generates keyboard input.
    internal sealed class FakeCopy : SelectionCopy
    {
        internal uint Current = 10, Sender;
        internal bool Focused = true, Ready = true, SendSucceeded = true, OriginApproved = true;
        internal int Reads, Requests;
        internal string Text;
        internal Action DuringRead, DuringReady, OnSend;
        internal Func<AutomationElement> TestControl, TestFocus;
        internal bool NativeCopy, MenuOpen, TestOwnedMenu;
        internal bool NativeNoEffect;
        internal override bool SameMenu(System.Drawing.Point p, System.Drawing.Rectangle expected, double scale)
        {
            return MenuOpen && !expected.IsEmpty;
        }
        internal int NativeChecks, Dismissals;
        internal override bool InvokeCopyMenu(System.Drawing.Point p, System.Drawing.Rectangle menu, double scale, Func<bool> allowed)
        {
            NativeChecks++;
            if (TestOwnedMenu)
                return SelectionMenuCopy.TryInvoke(this, p, menu, scale, allowed);
            if (NativeNoEffect) return true;
            if (!NativeCopy || !allowed() || !Active) return false;
            Current++;
            return true;
        }
        internal override bool DismissChatMenu(System.Drawing.Point p, double scale)
        {
            if (!MenuOpen) return false;
            Dismissals++;
            MenuOpen = false;
            Ready = true;
            return true;
        }
        internal override AutomationElement ElementAt(System.Drawing.Point p)
        {
            if (TestOwnedMenu) return base.ElementAt(p);
            return TestControl == null ? null : TestControl();
        }
        internal override AutomationElement FocusedControl { get { return TestFocus == null ? null : TestFocus(); } }
        protected override bool SafeOrigin(System.Drawing.Point point) { return OriginApproved; }

        internal FakeCopy(IntPtr hwnd, string appName) : base(hwnd, TestProcessId(), 10, appName)
        {
            Sender = ProcessId;
        }

        private static uint TestProcessId()
        {
            using (var process = Process.GetCurrentProcess()) return (uint)process.Id;
        }

        internal override bool Active { get { return Focused && Window != IntPtr.Zero; } }
        protected override uint Sequence { get { return Current; } }
        protected override uint Writer { get { return Sender; } }

        protected override string ReadUnicode(uint expected)
        {
            Reads++;
            if (Current != expected) throw new InvalidOperationException("Read reached the wrong clipboard revision");
            if (DuringRead != null) DuringRead();
            return Text;
        }

        protected override bool ReadyForCopy()
        {
            if (DuringReady != null) DuringReady();
            return Ready;
        }

        protected override bool SendCopy()
        {
            Requests++;
            if (OnSend != null) OnSend();
            return SendSucceeded;
        }
    }

    internal static class SelectionCopyTests
    {
        private static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("SelectionCopy: " + label);
        }

        internal static void Run()
        {
            var hwnd = new IntPtr(17);
            var copy = new FakeCopy(hwnd, "WeChat") { Text = "旧内容" };
            var expired = new FakeCopy(hwnd, "Weixin");
            Check(!expired.CancelMenuLookup() && !expired.ClaimMenuCopy(), "expired menu cannot dispatch late");
            var sent = new FakeCopy(hwnd, "Weixin");
            Check(sent.ClaimMenuCopy() && sent.CancelMenuLookup() && !sent.ClaimMenuCopy(), "single atomic command");
            Check(copy.FreshSequence() == 0 && copy.ReadFresh(10) == null && copy.ReadFresh(0) == null,
                "ignore existing clipboard");
            copy.Current = 11;
            copy.Sender = 0;
            Check(copy.ReadFresh(11) == null, "no owner");
            copy.Sender = copy.ProcessId + 1;
            Check(copy.ReadFresh(11) == null, "unrelated owner");
            copy.Sender = copy.ProcessId;
            copy.Focused = false;
            Check(copy.ReadFresh(11) == null, "focus lost");
            copy.Focused = true;
            uint revision = copy.FreshSequence();
            Check(revision == 11 && copy.Reads == 0, "source checks must not read text");
            copy.Current++;
            Check(copy.ReadFresh(revision) == null && copy.Reads == 0, "replaced before click");

            copy.Text = "明天下午开会";
            Check(copy.ReadFresh(12) == copy.Text && copy.Reads == 1 && copy.Requests == 0, "manual copy");
            copy.StartWaiting();
            Check(copy.ReadFresh(12) == null && copy.Reads == 1, "reset baseline when waiting");
            copy.Current++;
            foreach (string invalid in new[] { null, "", "  \t\r\n" })
            {
                copy.Text = invalid;
                Check(copy.ReadFresh(13) == null, "unavailable or blank Unicode text");
            }
            copy.Text = "重试";
            Check(copy.ReadFresh(13) == copy.Text, "retry after clipboard busy");
            copy.DuringRead = () => copy.Current++;
            Check(copy.ReadFresh(13) == null, "replaced during read");
            copy.DuringRead = () => copy.Sender = 0;
            Check(copy.ReadFresh(14) == null, "owner changed during read");
            copy.Sender = copy.ProcessId;
            copy.DuringRead = () => copy.Focused = false;
            Check(copy.ReadFresh(14) == null, "lost focus during read");

            foreach (string name in new[] { "cmd", "WindowsTerminal", "WeChatHelper", "OtherWeixin", "", null })
            {
                var other = new FakeCopy(hwnd, name);
                Check(!other.IsChat && !other.RequestChatCopy() && other.Requests == 0, "unsafe target " + name);
            }
            var chat = new FakeCopy(hwnd, "WEIXIN") { Ready = false };
            Check(SelectionCopy.PasswordStyle("Edit", 0x20) && SelectionCopy.PasswordStyle("RichEdit20W", 0x20) &&
                !SelectionCopy.PasswordStyle("QtQWindow", 0x20) && !SelectionCopy.PasswordStyle("Edit", 0),
                "native password controls only");
            var blocked = new FakeCopy(hwnd, "Weixin") { OriginApproved = false };
            Check(!blocked.RequestChatCopy() && blocked.Requests == 0, "unverified pointer cannot request copy");
            blocked.OriginApproved = true;
            blocked.BlockCopy();
            Check(!blocked.RequestChatCopy() && blocked.Requests == 0, "password or foreign UIA control vetoes fallback");
            Check(chat.IsChat && !chat.RequestChatCopy() && chat.Requests == 0, "keys held or menu open");
            chat.Ready = true;
            chat.Focused = false;
            Check(!chat.RequestChatCopy() && chat.Requests == 0, "inactive chat");
            chat.Focused = true;
            chat.DuringReady = () => chat.Focused = false;
            Check(!chat.RequestChatCopy() && chat.Requests == 0, "focus changed before shortcut");
            chat.DuringReady = null;
            chat.Focused = true;
            chat.Current = 0;
            Check(!chat.RequestChatCopy() && chat.Requests == 0, "missing sequence");
            chat.StartWaiting();
            chat.Current = 15;
            Check(chat.FreshSequence() == 0, "missing baseline");
            chat.SendSucceeded = false;
            Check(!chat.RequestChatCopy() && chat.Requests == 1 && chat.Reads == 0, "shortcut failed");
            chat.SendSucceeded = true;
            chat.Current++;
            Check(chat.RequestChatCopy() && chat.FreshSequence() == 0 && chat.Reads == 0, "no change after copy");
            chat.Current++;
            chat.Text = "复制成功";
            Check(chat.ReadFresh(17) == chat.Text && chat.Requests == 2, "delayed clipboard update");

            var fast = new FakeCopy(hwnd, "wechat") { Current = UInt32.MaxValue, Text = "同一段文字" };
            fast.OnSend = () => fast.Current = 1;
            Check(fast.RequestChatCopy() && fast.ReadFresh(1) == fast.Text && fast.Requests == 1,
                "synchronous update across sequence wrap");
            Console.WriteLine("PASS simulated copy, source, freshness, race, shortcut and focus guards");
        }
    }
}
