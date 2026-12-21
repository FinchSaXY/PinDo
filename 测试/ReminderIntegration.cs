using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskCard
{
    // Run explicitly on an interactive Windows desktop. One synthetic local notification.
    internal sealed partial class TaskCardWindow
    {
        [STAThread]
        public static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "PinDo-Timer-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            TaskCardWindow window = null;
            try
            {
                string file = DataLocation.DefaultTaskFile(root);
                DataLocation.Prepare(file, null);
                var store = new TaskStore(file, Path.Combine(root, "sync"));
                window = new TaskCardWindow(store, store.Load()) { Opacity = 0, ShowActivated = false };
                window.Show();
                window.CollapseToCorner();
                var tray = (Forms.NotifyIcon)typeof(TaskCardTray).GetField("notifyIcon",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window.trayIcon);
                int shown = 0;
                tray.BalloonTipShown += delegate { shown++; };
                DateTime now = DateTime.Now;
                DateTime at = now.Date.AddMinutes(now.Hour * 60 + now.Minute + 1);
                var sample = new TaskItem
                {
                    Title = "测试 · 到点提醒（无需操作）", DueDate = at.Date,
                    DueTime = at.ToString("HH:mm", CultureInfo.InvariantCulture), ReminderEnabled = true
                };
                window.items.Add(sample);
                store.Save(window.items);
                window.items.Clear();
                window.items.AddRange(store.Load());
                Console.WriteLine("Waiting for Windows notification at " + sample.DueTime);
                DateTime? tick = null;
                var frame = new DispatcherFrame();
                window.reminderTimer.Tick += delegate { if (!tick.HasValue) tick = DateTime.Now; };
                var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                stop.Tick += delegate
                {
                    if (DateTime.Now > at.AddSeconds(12) || (shown > 0 && DateTime.Now > at.AddSeconds(3)))
                        frame.Continue = false;
                };
                stop.Start();
                Dispatcher.PushFrame(frame);
                stop.Stop();
                if (!tick.HasValue || tick.Value < at || tick.Value > at.AddSeconds(3))
                    throw new Exception("Unexpected timer tick " + tick);
                if (window.reminders.Collect(window.items, window.statuses, DateTime.Now).Count != 0)
                    throw new Exception("Reminder not delivered on timer tick");
                Console.WriteLine("PASS collapsed board, saved task, timer tick at " +
                    tick.Value.ToString("HH:mm:ss.fff") + ", Windows BalloonTipShown events: " + shown);
                return shown == 1 ? 0 : 2;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                if (window != null) window.Close();
                app.Shutdown();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
