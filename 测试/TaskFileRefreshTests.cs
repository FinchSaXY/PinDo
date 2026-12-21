using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace DeskCard
{
    internal static class TaskFileRefreshTests
    {
        private static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        private static void Conflict(Action save)
        {
            try { save(); }
            catch (IOException ex) { if (ex.Message == TaskStore.FileChanged) return; throw; }
            throw new InvalidOperationException("Stale write allowed");
        }

        [STAThread]
        private static int Main()
        {
            var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "CardRefresh-" + Guid.NewGuid().ToString("N")));
            try
            {
                root.Create();
                Test(root.FullName);
                Console.WriteLine("PASS live refresh, invalid edits, stale saves, cloud, daily and conflict copies");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                if (root.Parent.FullName.TrimEnd('\\') == Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') &&
                    root.Name.StartsWith("CardRefresh-") && root.Exists) root.Delete(true);
            }
        }

        private static void Test(string root)
        {
            var file = Path.Combine(root, "tasks.json");
            string sync = Path.Combine(root, "sync");
            var local = new TaskStore(file, sync);
            var other = new TaskStore(file, sync);
            var colors = new CategoryColorProfile();
            var statuses = new StatusProfile();
            local.Save(new List<TaskItem> { new TaskItem { Title = "原始" } });
            var live = local.Load();
            string original = File.ReadAllText(file);
            DateTime stamp = File.GetLastWriteTimeUtc(file);
            File.WriteAllText(file, original.Replace("原始", "修改"));
            File.SetLastWriteTimeUtc(file, stamp);
            Conflict(() => local.Save(live));
            Conflict(() => local.CommitSync(new string('a', 64), new SyncCheckpoint(), new SyncedTasks()));
            Require(!local.HasPendingSync, "Stale sync was journaled");
            Require(!local.RefreshTaskFile(live, colors) && local.RefreshTaskFile(live, colors)
                && live.Single().Title == "修改", "Did not debounce and refresh");

            File.WriteAllText(file, "[{");
            Require(!local.RefreshTaskFile(live, colors), "Transient write accepted");
            try { Require(!local.RefreshTaskFile(live, colors), "Truncated file accepted"); }
            catch (InvalidDataException) { }
            Require(live.Single().Title == "修改", "Invalid content damaged live list");
            string row = original.Substring(1, original.Length - 2);
            File.WriteAllText(file, "[" + row + "," + row + "]");
            Require(!local.RefreshTaskFile(live, colors) && !local.RefreshTaskFile(live, colors), "Duplicate IDs accepted");
            // Windows editors commonly save UTF-8 with a byte-order mark.
            File.WriteAllText(file, original.Replace("原始", "他人编辑"), new System.Text.UTF8Encoding(true));
            live[0].Title = "我的编辑";
            Conflict(() => local.Save(live));
            string copy = null;
            Require(!local.RefreshTaskFile(live, colors) && !local.RefreshTaskFile(live, colors, name => false)
                && live[0].Title == "我的编辑", "Cancel lost edits");
            Require(local.RefreshTaskFile(live, colors, name => { copy = name; return true; })
                && File.ReadAllText(copy).Contains("我的编辑") && live[0].Title == "他人编辑", "Conflict copy lost");

            // Drive the real dispatcher timer on a window that is never shown.
            var window = new TaskCardWindow(local, live);
            window.InitializeFileRefresh();
            try
            {
                string json = "{\"Date\":\"2026-12-15\",\"Changes\":[{\"Title\":\"新增\",\"Category\":\"个人\",\"Status\":\"进行中\"}]}";
                Require(other.ApplyDailyUpdate(null, colors, statuses, json, new DateTime(2026, 12, 15)), "Offline update failed");
                Conflict(() => local.Save(live));
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                var deadline = DateTime.UtcNow.AddSeconds(6);
                timer.Tick += delegate { if (live.Count == 2 || DateTime.UtcNow > deadline) frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
                Require(live.Count == 2 && DailyReview.Latest(live[0]) != null, "Timer did not load review");
                local.Save(live);
                Require(!local.RefreshTaskFile(live, colors) && !local.RefreshTaskFile(live, colors), "Self write reloaded");
            }
            finally { window.StopFileRefresh(); }
        }
    }
}
