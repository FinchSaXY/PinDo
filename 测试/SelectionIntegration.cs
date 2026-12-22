using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Security.Principal;
using System.Reflection;
using Drawing = System.Drawing;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private const string SampleText = "明天下午三点前把项目申报书发给张老师，比较紧急。";
        private static void AssertCheck(bool condition, string info)
        {
            if (!condition) throw new InvalidOperationException(info);
        }

        private static bool Gesture(IntPtr window, int time, int distance, int x)
        {
            var g = new SelectionGesture();
            var a = new Drawing.Point(30, 100);
            var b = new Drawing.Point(30 + distance, 100);
            var c = new Drawing.Point(x, 100);
            var host = new IntPtr(22);
            g.Button(1, host, a, 0);
            g.Button(2, host, b, 100);
            g.Button(4, window, c, time);
            bool result = g.Button(8, window, c, time + 10);
            AssertCheck(!g.Button(8, window, c, time + 20), "Duplicate click");
            return result;
        }

        private static void UnitChecks()
        {
            var normal = new IntPtr(22);
            var other = new IntPtr(23);
            Func<IntPtr,int,int,bool> doubleClick = delegate(IntPtr target, int delay, int distance)
            {
                var g = new SelectionGesture();
                var point = new Drawing.Point(120, 80);
                var next = new Drawing.Point(point.X+distance, point.Y);
                var selected = new Drawing.Point(point.X+150, point.Y+46);
                int first = Int32.MaxValue-30;
                int second = unchecked(first+delay);
                g.Button(1, normal, point, first);
                g.Button(2, normal, point, unchecked(first+10));
                AssertCheck(!g.Button(1, target, next, second), "no button on second press");
                AssertCheck(!g.Button(2, target, next, unchecked(second+20)), "no button on selection");
                g.Button(4, target, selected, unchecked(second+80));
                bool show=g.Button(8,target,selected,unchecked(second+100));
                AssertCheck(!g.Button(8,target,selected,unchecked(second+110)), "duplicate right release");
                return show;
            };
            int interval = System.Windows.Forms.SystemInformation.DoubleClickTime;
            AssertCheck(doubleClick(normal, Math.Min(55,interval), 0), "double click then right-click elsewhere within paragraph");
            AssertCheck(!doubleClick(normal, interval+1, 0), "slow individual clicks");
            AssertCheck(!doubleClick(other, 60, 0), "double click split between windows");
            AssertCheck(!doubleClick(normal, 60, 120), "unrelated individual clicks");
            AssertCheck(Gesture(normal, 130, 180, 100), "drag and right-click");
            AssertCheck(!Gesture(normal, 130, 0, 30), "mere click");
            AssertCheck(!Gesture(normal, 130, 180, 300), "wrong point");
            AssertCheck(!Gesture(normal, 12200, 180, 100), "stale");
            AssertCheck(!Gesture(new IntPtr(23), 130, 180, 100), "wrong foreground");
            var area = new Drawing.Rectangle(-1920, 0, 1920, 1040);
            foreach (var scale in new double[] {1.0, 1.5, 2.0})
                foreach (int x in new int[] {-1920, -500, -1})
                    foreach (int y in new int[] {0, 600, 1039})
                        AssertCheck(area.Contains(SelectionPlacement.Bounds(new Drawing.Point(x,y), area,scale,Drawing.Rectangle.Empty)), "multi-monitor");
            SelectionPlacementTests.Run();
            SelectionCopyTests.Run();
            SelectionMenuCopyTests.Run();
            var choices = new CategoryColorProfile();
            AssertCheck(SuggestCategory("去菜市场买菜", "work", choices) == "work", "manual selection has priority");
            AssertCheck(SuggestCategory("嗯", null, choices) == null, "abstain");
            AssertCheck(SuggestCategory("写论文并整理参考文献", null, choices) == "research", "model integration");
            var x1 = new WindowLayout(0, 0, 444, 618);
            var x2 = new WindowLayout(0, 0, 444, 618) { DisableRightClick = true };
            AssertCheck(!x1.Matches(x2), "opt-out persisted");
            Console.WriteLine("PASS gesture, safety gates, placement over 27 monitor and DPI cases, category preference");

            string note;
            DateTime reference = new DateTime(2025, 1, 1);
            // Adapted from the public notices linked in docs/preview-0.5.md. No contact details.
            var a = QuickTaskParser.Parse("请于 2021 年 5 月 24 日（周一）17点前提交培训报名表", new DateTime(2021,5,20), out note);
            AssertCheck(a.DueDate == new DateTime(2021,5,24) && a.DueTime == "17:00" && String.IsNullOrEmpty(note), "date & weekday: " + note);
            var b = QuickTaskParser.Parse("项目网上填报起始时间为2025年2月10日9:00，截止时间（含申报单位网上审核提交）为2025年2月27日16:30。", reference, out note);
            AssertCheck(b.DueDate == new DateTime(2025,2,27) && b.DueTime == "16:30" && b.Title == "项目网上填报" && note.Contains("截止"), "opening/closing " + b.Title + note);
            var c = QuickTaskParser.Parse("提交培训记录，培训系统关闭时间：2026年11月24日23时55分", reference, out note);
            AssertCheck(c.DueDate == new DateTime(2026,11,24) && c.DueTime == "23:55", "system closing");
            var d = QuickTaskParser.Parse("2025年2月27日（周一）提交材料", reference, out note);
            AssertCheck(d.DueDate == null && note.Length > 0, "weekday contradiction");
            var e = QuickTaskParser.Parse("下周一报到，周三参加考试", reference,out note);
            AssertCheck(e.DueDate == null && note.Length > 0, "conflicting dates");
            Console.WriteLine("PASS public notices, annotated weekday, spaced dates, deadline, ambiguity");
        }

        private static void PipeChecks()
        {
            string name = "PinDo-Test-" + Guid.NewGuid().ToString("N");
            string last = null;
            using (var listener = new BrowserSelection(name, value => { last = value; return true; }))
            {
                foreach (string message in new [] { SampleText, " ", "a\0b", new string('字',4097), new string('字',4096) })
                {
                    using (var stream = new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification))
                    {
                        stream.Connect(2000);
                        var owner = (SecurityIdentifier)stream.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
                        AssertCheck(owner == WindowsIdentity.GetCurrent().User, "pipe owner");
                        var payload = Encoding.UTF8.GetBytes(message);
                        byte[] header = BitConverter.GetBytes(payload.Length);
                        stream.Write(header,0,4);
                        stream.Write(payload,0,payload.Length);
                        byte[] ack = new byte[1];
                        Task<int> read = stream.ReadAsync(ack,0,1);
                        bool accepted = message == SampleText || message.Length == 4096;
                        AssertCheck(read.Wait(3000) && read.Result == 1 && ack[0] == (accepted ? 1 : 0), "ACK " + message.Length);
                        if (accepted) AssertCheck(last == message, "pipe integration");
                    }
                }
            }
            Console.WriteLine("PASS browser IPC, SID, payload, length, invalid and empty rejection, subsequent connection");
        }

        private static T InspectField<T>(object source, string field) where T : class
        {
            return (T)source.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(source);
        }

        private void UiChecks()
        {
            AssertCheck(((TextBlock)backgroundButton.Content).Text == "Pin", "Pin button label");
            AssertCheck(AutomationProperties.GetName(backgroundButton).Contains("Pin"), "accessible Pin name");
            AssertCheck(mousePacket != IntPtr.Zero && captureSource != null, "raw registration");
            AssertCheck(!dragTimer.IsEnabled && !captureButton.IsOpen, "no prompt or capture on drag alone");
            SwitchSelectionMouse();
            AssertCheck(mousePacket == IntPtr.Zero, "disconnect raw input");
            SwitchSelectionMouse();
            var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            ShowOffer(captureSource.Handle, new Drawing.Point(area.Right - 40, area.Bottom - 40));
            AssertCheck(offer != null && offer.RootVisual != null, "companion window");
            HideOffer();
            foreach (bool save in new [] {false,true})
            {
                Exception failure = null;
                bool shown = false;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    TaskEditor dialog = OwnedWindows.OfType<TaskEditor>().SingleOrDefault();
                    try
                    {
                        AssertCheck(dialog != null && dialog.IsVisible, "open draft");
                        shown = true;
                        AssertCheck(InspectField<TextBox>(dialog, "titleInput").Text == "发送项目申报书", "preview title");
                        AssertCheck(InspectField<TextBox>(dialog, "contactInput").Text == "张老师", "preview contact");
                        AssertCheck(InspectField<TextBox>(dialog, "clockInput").Text == "15:00", "preview time");
                        if (save)
                        {
                            InspectField<TextBox>(dialog, "sourceInput").Clear();
                            var saveMethod = typeof(TaskEditor).GetMethod("Save", BindingFlags.NonPublic | BindingFlags.Instance);
                            saveMethod.Invoke(dialog, new object[] { dialog, new RoutedEventArgs() });
                        }
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { if (dialog != null && dialog.IsVisible) dialog.DialogResult = false; }
                }));
                OpenCapture(SampleText,"");
                if (failure != null) throw failure;
                AssertCheck(shown && items.Count == (save ? 1 : 0), "cancel before save");
            }
            var first = store.Load().Single();
            AssertCheck(first.ContactName == "张老师" && first.DueTime == "15:00" && first.Priority == Priority.Urgent &&
                first.SourceText == null && first.DueDate == DateTime.Today.AddDays(1), "saved model");
            Console.WriteLine("PASS WPF startup, raw registration, companion, editor fields, cancel, confirm and reload");
        }


        private static void PumpUntil(Func<bool> done, string reason)
        {
            var frame = new DispatcherFrame();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            timer.Tick += delegate
            {
                if (done() || watch.ElapsedMilliseconds > 7000) frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            AssertCheck(done(), reason);
        }

        private const string Meeting = "定于2026/12/29上午9点45分，在东楼3楼306室进行年度协作大会";

        private void CheckOneClick(string expected, string reason)
        {
            int oldCount = items.Count;
            bool dialogShown = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            timer.Tick += delegate
            {
                Window dialog = OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible);
                if (dialog != null) { dialogShown = true; dialog.Close(); }
            };
            timer.Start();
            try
            {
                ChooseOffer();
                ChooseOffer(); // WM_INPUT and WPF must not add twice.
                PumpUntil(() => pendingOffer == null && !capturing, reason);
                AssertCheck(!dialogShown && offer == null && captureResult != null && captureResult.IsOpen, reason + " no editor");
                var reloaded = store.Load();
                AssertCheck(!unsaved && reloaded.Count == oldCount + (expected == null ? 0 : 1)
                    && items.Count == reloaded.Count, reason + " count after reload");
                if (expected != null)
                    AssertCheck(reloaded.Single(x => x.Id == items[0].Id).SourceText == expected, reason + " original");
            }
            finally { timer.Stop(); HideCaptureResult(); }
        }

        private void CopySaveCheck()
        {
            var hwnd = captureSource.Handle;
            var copy = new FakeCopy(hwnd, "WeChat") { Text = Meeting, NativeCopy = true };
            ShowOffer(hwnd, new Drawing.Point(180, 240), copy);
            CheckOneClick(Meeting, "one-click meeting");
            var saved = store.Load().Single(item => item.Id == items[0].Id);
            AssertCheck(saved.Title == "年度协作大会" && saved.DueDate == new DateTime(2026,12,29)
                && saved.CategoryFeedback == -1
                && saved.DueTime == "09:45" && saved.ReminderEnabled && saved.State == WorkState.Doing
                && saved.Location == "东楼3楼306室" && saved.ReminderLeadMinutes == 15
                && saved.CreatedDate == DateTime.Today && saved.Category == TaskCategory.Work
                && copy.NativeChecks == 1 && copy.Requests == 0 && copy.Reads == 1,
                "one native copy, exact meeting fields and reminder after reload");
            Console.WriteLine("PASS one-click Weixin menu to persisted meeting, location, 09:45, lead=15, Doing and source");
            // The integration path uses the system clock. Pin the year here so
            // Wednesday remains correct. The parser suite covers omitted years.
            string training = "现定于2026年12月30日（周三）14:20开展我校2026年岗位技能培训“共绘项目蓝图”";
            var second = new FakeCopy(hwnd, "WeChat") { Text = training, NativeCopy = true };
            ShowOffer(hwnd, new Drawing.Point(180, 240), second);
            CheckOneClick(training, "one-click training");
            var lesson = store.Load().Single(item => item.Id == items[0].Id);
            AssertCheck(lesson.Title == "2026年岗位技能培训“共绘项目蓝图”" && lesson.DueTime == "14:20"
                && lesson.DueDate == new DateTime(2026,12,30) && lesson.SourceText == training
                && String.IsNullOrEmpty(lesson.Location) && lesson.State == WorkState.Doing && lesson.ReminderEnabled
                && lesson.ReminderLeadMinutes == 15 && second.NativeChecks == 1 && second.Reads == 1,
                "one click to persisted training with advance reminder");
            Console.WriteLine("PASS training saved once at 14:20, correct title and lead=15, no invented location");
            var noDay = new FakeCopy(hwnd, "WeChat") { Text = "上午10点30分整理会议材料", NativeCopy = true };
            ShowOffer(hwnd, new Drawing.Point(180, 240), noDay);
            CheckOneClick(noDay.Text, "clock with no date");
            AssertCheck(items[0].DueTime == null && !items[0].ReminderEnabled, "no reminder without a date");
        }

        // Real native accessibility invocation on a controlled menu. Its callback
        // advances only our in-memory sequence, never the user's clipboard.
        private void MenuControlCheck()
        {
            using (var popup = new System.Windows.Forms.ContextMenuStrip())
            {
                int commands = 0;
                var first = popup.Items.Add("复制");
                popup.Items.Add("翻译");
                popup.Items.Add("搜一搜");
                popup.Items.Add("引用");
                var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                // Simulate a menu resolving after the initial two checks, then
                // flipping up while the same PinDo offer is still on screen.
                var probe = new FakeCopy(captureSource.Handle, "Weixin");
                var click = new Drawing.Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
                ShowOffer(probe.Window, click, probe);
                for (int n = 0; n < 3; n++) CheckOffer(null, EventArgs.Empty);
                popup.Show(click);
                CheckOffer(null, EventArgs.Empty);
                AssertCheck(offer != null, "offer survives delayed popup");
                var top = offer.RootVisual.PointToScreen(new Point(0,0));
                AssertCheck(top.Y + offerBounds.Height < popup.Top, "button above downward popup");
                popup.Location = new Drawing.Point(click.X, click.Y - popup.Height);
                CheckOffer(null, EventArgs.Empty);
                top = offer.RootVisual.PointToScreen(new Point(0,0));
                AssertCheck(top.Y > popup.Bottom, "button follows popup when it flips above the click");
                AssertCheck(probe.Reads == 0 && probe.Requests == 0 && commands == 0, "layout cannot copy");
                HideOffer();
                popup.Close();
                Console.WriteLine("PASS late popup and live direction change without clipboard access");
                popup.Show(new Drawing.Point(area.Left + 125, area.Top + 160));
                var source = new FakeCopy(popup.Handle, "Weixin") { Text = Meeting, TestOwnedMenu = true };
                first.Click += delegate { commands++; source.Current++; };
                var pos = popup.PointToScreen(new Drawing.Point(first.Bounds.Left + 12, first.Bounds.Top + first.Height / 2));
                var anchor = new Drawing.Point(pos.X - 12, pos.Y - 21);
                Drawing.Rectangle bounds = popup.Bounds;
                var check = Task.Run(() => SelectionMenuCopy.IsSelectionMenu(source,bounds,1,() => true));
                PumpUntil(() => check.IsCompleted, "check menu metadata");
                AssertCheck(check.Result && commands==0 && source.Reads==0, "selection menu without invoking Copy or reading text");
                popup.Items[1].Text = "转发";
                check = Task.Run(() => SelectionMenuCopy.IsSelectionMenu(source,bounds,1,() => true));
                PumpUntil(() => check.IsCompleted, "reject ordinary message menu");
                AssertCheck(!check.Result && commands==0 && source.Reads==0, "a Copy row alone is not a selection");
                popup.Items[1].Text = "翻译";
                ShowOffer(popup.Handle, anchor, source);
                offerMenu = Drawing.Rectangle.Empty;
                CheckOneClick(Meeting, "Windows native menu");
                AssertCheck(commands == 1 && source.Reads == 1 && source.Requests == 0, "invoke only the Copy command");
                Console.WriteLine("PASS Windows menu Copy invoked once, directly saved, no editor or real clipboard");
            }
        }

        private void CopyPathChecks()
        {
            var hwnd = captureSource.Handle;
            var p = new Drawing.Point(180, 240);
            var copy = new FakeCopy(hwnd, "WeChat") { Text = SampleText };
            ShowOffer(hwnd, p, copy);
            offerMenu = new Drawing.Rectangle(180, 240, 158, 181);
            SelectionMouseButton(1, hwnd, new Drawing.Point(225, 260), Environment.TickCount);
            AssertCheck(menuClicked && offer != null && copy.Reads == 0, "retain offer after native click");
            copy.Current++;
            CheckOffer(null, EventArgs.Empty);
            AssertCheck(copiedSequence == copy.Current && copy.Reads == 0 && items.Count == 1,
                "ordinary Copy alone must never add to PinDo");
            CheckOneClick(SampleText, "native copy then PinDo");
            AssertCheck(copy.Reads == 1 && copy.Requests == 0 && copy.NativeChecks == 0, "no redundant copy");
            ShowOffer(hwnd, p, copy);
            copy.Focused = false;
            CheckOffer(null, EventArgs.Empty);
            AssertCheck(offer == null && copy.Reads == 1, "focus switch cancels");
            copy.Focused = true;
            ShowOffer(hwnd, p, copy);
            offerTime = unchecked(Environment.TickCount - 10001);
            CheckOffer(null, EventArgs.Empty);
            AssertCheck(offer == null && copy.Reads == 1, "timeout cancels");
            ShowOffer(hwnd, p, copy);
            ChooseOffer();
            SelectionMouseButton(1, hwnd, p, chosenAt + 4);
            AssertCheck(pendingOffer == copy, "late WM_INPUT for the same click");
            SelectionMouseButton(1, hwnd, p, chosenAt + 150);
            AssertCheck(pendingOffer == null && copy.Reads == 1, "further clicks cancel pending requests");
            var other = new FakeCopy(hwnd, "Weixin") { Text = Meeting, NativeCopy = true };
            other.Sender++;
            ShowOffer(hwnd, p, other);
            CheckOneClick(null, "other application's clipboard ignored");
            AssertCheck(other.Reads == 0, "never read other app");
            Console.WriteLine("PASS isolated ordinary Copy, no stale or foreign tasks, cancellation and timeout");
            var ignored = new FakeCopy(hwnd, "Weixin") { NativeNoEffect = true, MenuOpen = true,
                Text = Meeting, Ready = false };
            ignored.OnSend = () => ignored.Current++;
            ShowOffer(hwnd, p, ignored);
            offerMenu = new Drawing.Rectangle(180,240,162,181);
            CheckOneClick(Meeting, "Weixin accepts menu request but leaves Copy open, recover once");
            AssertCheck(ignored.Requests == 1 && ignored.Reads == 1 && ignored.Dismissals == 1,
                "unresponsive native action with no clipboard revision");

            foreach (var mode in new [] { "empty", "provider failed", "focus unavailable", "provider timeout" })
            {
                var inaccessible = new FakeCopy(hwnd, "Weixin") { Text = SampleText };
                if (mode == "provider failed") inaccessible.TestControl = () => { throw new ElementNotAvailableException(); };
                if (mode == "focus unavailable") inaccessible.TestFocus = () => { throw new InvalidOperationException(); };
                if (mode == "provider timeout") inaccessible.TestControl = () => { Thread.Sleep(1300); return null; };
                inaccessible.OnSend = () => inaccessible.Current++;
                ShowOffer(hwnd, p, inaccessible);
                CheckOneClick(SampleText, mode);
                AssertCheck(inaccessible.Requests == 1 && inaccessible.Reads == 1, "guarded single shortcut " + mode);
            }
            var staged = new FakeCopy(hwnd, "WeChat") { Text = null, NativeCopy = true };
            var delayed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1150) };
            delayed.Tick += delegate
            {
                delayed.Stop();
                staged.Text = Meeting;
                staged.Current++;
            };
            ShowOffer(hwnd, p, staged);
            delayed.Start();
            try { CheckOneClick(Meeting, "staged clipboard with delayed text"); }
            finally { delayed.Stop(); }
            AssertCheck(staged.Requests == 0 && staged.NativeChecks == 1, "single Copy despite delayed data");
            Console.WriteLine("PASS absent, failed and slow UIA, single controlled copy, staged text and no editor");
        }

        // Exercise the real Windows UIA provider in a controlled text box; no injected mouse
        // or keyboard events and no clipboard use. Only our test HWND can be a text source.
        private void ProviderCheck()
        {
            var field = new TextBox { Text = SampleText, FontSize = 13, Padding = new Thickness(6) };
            var source = new Window { ShowInTaskbar = false, Title = "PinDo 测试选区", Width = 480, Height = 90,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = field };
            try
            {
                source.Show();
                source.Activate();
                field.Focus();
                field.SelectAll();
                IntPtr owner = new WindowInteropHelper(source).Handle;
                var provider = Task.Run(delegate
                {
                    var root = AutomationElement.FromHandle(owner);
                    var edit = root.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                    AssertCheck(edit != null && edit.Current.ProcessId == System.Diagnostics.Process.GetCurrentProcess().Id, "test-owned edit");
                    var value = ReadSingleSelection(edit, () => edit.Current.ProcessId == System.Diagnostics.Process.GetCurrentProcess().Id);
                    AssertCheck(value == SampleText, "read test selection");
                    AssertCheck(ReadSingleSelection(edit, () => false) == null, "stale selection rejected");
                });
                PumpUntil(() => provider.IsCompleted, "UIA provider");
                provider.GetAwaiter().GetResult();
                Console.WriteLine("PASS UIA source control and stale selection suppression");
                var p = field.PointToScreen(new Point(10, 12));
                var start = new Drawing.Point((int)p.X, (int)p.Y);
                var end = new Drawing.Point(start.X + 240, start.Y);
                Func<AutomationElement> testField = () => AutomationElement.FromHandle(owner).FindFirst(
                    TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                var direct = new FakeCopy(owner, "Weixin") { TestControl = testField };
                var visible = Task.Run(() => SelectedControlAt(direct,start,()=>true)!=null &&
                    SelectedControlAt(direct,new Drawing.Point(start.X+450,start.Y),()=>true)==null &&
                    SelectedControlAt(direct,start,()=>false)==null);
                PumpUntil(() => visible.IsCompleted, "hit and stale checks");
                AssertCheck(visible.Result && direct.Reads==0 && direct.Requests==0, "range hit without a clipboard read");
                ShowOffer(owner, end, direct);
                CheckOneClick(SampleText, "direct UIA from clicked control");
                AssertCheck(direct.Requests == 0 && direct.Reads == 0, "UIA success needs no clipboard");
                field.Select(0, 0);
                var collapsed = Task.Run(() => SelectedControlAt(direct,start,()=>true)==null);
                PumpUntil(() => collapsed.IsCompleted, "caret check");
                AssertCheck(collapsed.Result, "caret is not selected text");
                var chat = new FakeCopy(owner, "Weixin") { Text = SampleText, TestControl = testField,
                    MenuOpen = true, Ready = false };
                chat.OnSend = () => chat.Current++;
                ShowOffer(owner, end, chat);
                CheckOneClick(SampleText, "chat when menu stays open");
                AssertCheck(chat.Dismissals == 1 && chat.Requests == 1 && chat.Reads == 1, "release menu, copy once");
                Console.WriteLine("PASS simulated chat menu still open, release, copy and persist");
                var unavailable = new FakeCopy(owner, "WeChat") { Text = "irrelevant", SendSucceeded = false, TestControl = testField };
                ShowOffer(owner, end, unavailable);
                CheckOneClick(null, "failed copy must not save a task");
                AssertCheck(unavailable.Reads == 0 && unavailable.Requests == 1, "no stale reads or repeated keystrokes");
                unavailable.Current++;
                CheckOffer(null, EventArgs.Empty);
                AssertCheck(unavailable.Reads == 0, "later copies must be ignored");
                var pwd = new PasswordBox();
                source.Content = pwd;
                source.UpdateLayout();
                Func<AutomationElement> password = () => AutomationElement.FromHandle(owner).FindFirst(
                    TreeScope.Descendants, new PropertyCondition(AutomationElement.IsPasswordProperty, true));
                var protectedChat = new FakeCopy(owner, "Weixin") { Text = "not eligible", TestFocus = password };
                var guarded = Task.Run(() => SelectedControlAt(protectedChat,start,()=>true)==null && protectedChat.Blocked);
                PumpUntil(() => guarded.IsCompleted, "protected selection check");
                AssertCheck(guarded.Result, "no prompt on password range");
                ShowOffer(owner, end, protectedChat);
                CheckOneClick(null, "password focus blocks a copy even with an unavailable hit");
                AssertCheck(protectedChat.Requests == 0 && protectedChat.Reads == 0, "password must not be copied");
                source.Content = field;
                source.UpdateLayout();
                source.Activate();
                field.Focus();
                field.SelectAll();
                if (GetForegroundWindow() != owner || !field.IsKeyboardFocused)
                {
                    AssertCheck(SelectedText(owner) == null, "not foreground");
                    Console.WriteLine("PASS inactive window refused. No foreground gesture simulation for this run.");
                    return;
                }
                int ticks = Environment.TickCount;
                gesture.Clear();
                SelectionMouseButton(4, owner, start, ticks);
                SelectionMouseButton(8, owner, start, ticks+40);
                PumpUntil(() => offer != null, "Ctrl+A / previous selection without a drag");
                CheckOneClick(SampleText, "previous selection saved once");
                ticks = Environment.TickCount;
                SelectionMouseButton(1, owner, start, ticks);
                SelectionMouseButton(2, owner, start, ticks+20);
                SelectionMouseButton(1, owner, start, ticks+60);
                SelectionMouseButton(2, owner, start, ticks+80);
                AssertCheck(offer==null, "double click alone must stay quiet");
                SelectionMouseButton(4, owner, end, ticks+150);
                SelectionMouseButton(8, owner, end, ticks+180);
                PumpUntil(() => offer != null, "double-click selection action visible");
                CheckOneClick(SampleText, "double-click then add");
                Console.WriteLine("PASS existing selection, double-click, right-click then save exactly once");
                ticks = Environment.TickCount;
                SelectionMouseButton(1, owner, start, ticks);
                SelectionMouseButton(2, owner, end, ticks+140);
                SelectionMouseButton(4, owner, end, ticks+200);
                SelectionMouseButton(8, owner, end, ticks+250);
                PumpUntil(() => offer != null, "selection action visible");
                CheckOneClick(SampleText, "real UIA gesture");
            }
            finally { source.Close(); }
            Console.WriteLine("PASS real Windows UI Automation to one-click save via simulated gesture");
        }

        private void NativeCheck(string executable)
        {
            int previous = items.Count;
            EnableBrowser();
            AssertCheck(browser != null, "browser test pipe");
            var settings = new System.Diagnostics.ProcessStartInfo(executable, "chrome-extension://kehnghaoaapglhfndnkfbiggoekialkm/")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
            };
            bool shown = false;
            var inspect = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            inspect.Tick += delegate
            {
                var editor = OwnedWindows.OfType<TaskEditor>().FirstOrDefault(w => w.IsVisible);
                if (editor == null) return;
                shown = InspectField<TextBox>(editor, "sourceInput").Text == SampleText;
                editor.Close();
            };
            inspect.Start();
            try
            {
                using (var process = System.Diagnostics.Process.Start(settings))
                {
                    byte[] json = Encoding.UTF8.GetBytes("{\"text\":\"" + SampleText + "\"}");
                    var writer = new BinaryWriter(process.StandardInput.BaseStream);
                    writer.Write(json.Length);
                    writer.Write(json);
                    writer.Flush();
                    PumpUntil(() => shown && process.HasExited, "native message preview");
                    var reader = new BinaryReader(process.StandardOutput.BaseStream);
                    var reply = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
                    AssertCheck(reply.Contains("accepted") && items.Count == previous, "browser preview canceled");
                }
            }
            finally { inspect.Stop(); }
            Console.WriteLine("PASS native messaging executable to real draft and cancel");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                UnitChecks();
                PipeChecks();
                if (args.Length > 0)
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var temp = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temp);
                    var store = new TaskStore(Path.Combine(temp, "tasks.json"), Path.Combine(temp,"sync"));
                    var window = new TaskCardWindow(store, store.Load()) { Opacity = 0, ShowActivated = false };
                    window.Show();
                    try
                    {
                        window.UiChecks();
                        // UiChecks verified real input registration. From here
                        // gestures are delivered explicitly by the test driver.
                        // Physical clicks in other apps must not cancel a test
                        // or make this hidden test board offer to add real text.
                        window.captureSource.RemoveHook(window.CaptureMessage);
                        window.CopyPathChecks();
                        bool providerOnly = args.Length > 1 && args[1] == "--provider-only";
                        if (providerOnly || args.Length > 2) window.ProviderCheck();
                        if (!providerOnly && args.Length > 1) window.NativeCheck(args[1]);
                        window.CopySaveCheck();
                        if (args.Contains("--native-menu")) window.MenuControlCheck();
                    }
                    finally
                    {
                        if (window.captureSource != null && !window.captureSource.IsDisposed)
                            window.captureSource.AddHook(window.CaptureMessage);
                        window.Close();
                        app.Shutdown();
                    }
                }
                return 0;
            }
            catch (Exception e)
            {
                while (e != null)
                {
                    Console.Error.WriteLine(e.GetType().Name + ": " + e.Message);
                    try { Console.Error.WriteLine(e.StackTrace); } catch (Exception) { }
                    e = e.InnerException;
                }
                return 1;
            }
        }
    }
}
