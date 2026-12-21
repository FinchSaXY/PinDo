using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private static IEnumerable<Button> WalkTransferButtons(DependencyObject node)
        {
            var b = node as Button;
            if (b != null) yield return b;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                foreach (var found in WalkTransferButtons(child)) yield return found;
        }

        [STAThread]
        internal static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var temp = Path.Combine(args[0], "TransferUI-" + Guid.NewGuid().ToString("N"));
            var profile = Path.Combine(temp, "profile");
            var legacyFile = Path.Combine(temp, "previous", "桌面任务卡片数据", "tasks.json");
            var targetFile = DataLocation.DefaultTaskFile(Path.Combine(temp, "new"));
            Directory.CreateDirectory(Path.GetDirectoryName(legacyFile));
            Directory.CreateDirectory(Path.GetDirectoryName(targetFile));
            var legacy = new TaskStore(legacyFile, Path.Combine(temp,"legacyState"));
            var todo = new TaskItem {Title = "示例任务", Steps = {new TaskItem { Title = "准备材料",
                DueDate = DateTime.Today.AddDays(1), DueTime = "13:00", ReminderEnabled = true }}};
            legacy.Save(new List<TaskItem> {todo});
            legacy.SaveWindowLayout(new WindowLayout(1, 1, 400, 620, null, null, "示例板", 65));
            new BoardTransfer(legacyFile, profile).Remember();
            var destination = new TaskStore(targetFile, Path.Combine(temp, "newState"));
            var board = new TaskCardWindow(destination, destination.Load()) { ShowActivated=false, Opacity=0 };
            var upgrade = new BoardTransfer(targetFile, profile);
            board.EnableBoardTransfer(upgrade);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string failure = null;
            var loop = new DispatcherFrame();
            int phase = 0;
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            tick.Tick += delegate
            {
                var dialog = board.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible);
                if (watch.ElapsedMilliseconds > 6500)
                {
                    failure = "Timed out at step " + phase;
                    tick.Stop();
                    if(dialog != null) dialog.Close();
                    loop.Continue=false;
                    return;
                }
                if (phase==2 && dialog == null)
                {
                    phase++;
                    board.Dispatcher.BeginInvoke(new Action(board.EditBackupSettings));
                    return;
                }
                if (phase==5 && dialog == null)
                {
                    tick.Stop();
                    loop.Continue=false;
                    return;
                }
                if(dialog == null) return;
                var controls=WalkTransferButtons(dialog).ToList();
                string name = phase==0 ? "备份并导入" : phase==3 ? "立即备份" : "确定";
                if(phase==3 && controls.Any(b => b.IsEnabled && (b.Content as string ?? "").Contains("选择程序"))) failure="import not locked";
                var chosen=controls.FirstOrDefault(b => b.IsEnabled && (b.Content as string)==name);
                if(chosen==null)
                {
                    failure="Incorrect dialog: " + dialog.Title;
                    tick.Stop();
                    dialog.Close();
                    loop.Continue=false;
                    return;
                }
                phase++;
                chosen.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(dialog.IsVisible && name=="确定") dialog.Close();
            };
            try
            {
                board.Show();
                tick.Start();
                Dispatcher.PushFrame(loop);
                if(failure!=null || phase!=5) throw new Exception(failure ?? "wrong step");
                var current=destination.Load().Single();
                if(board.items.Count!=1 || current.Id!=todo.Id || current.Steps.Single().Id!=todo.Steps[0].Id ||
                    !current.Steps[0].ReminderEnabled || current.Steps[0].DueTime!="13:00" || board.boardTitle!="示例板")
                    throw new Exception("lost data");
                if(Directory.GetDirectories(upgrade.Backups).Length<2 || upgrade.BackupForVersion(BoardTransfer.Version)!=null)
                    throw new Exception("backup count");
                Console.WriteLine("PASS auto-discovery dialog, confirmation, hot reload, title, reminders, manual backup and protection");
                return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e); return 1;}
            finally{tick.Stop(); board.Close();app.Shutdown();}
        }
    }
}
