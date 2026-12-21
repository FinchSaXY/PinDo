using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace DeskCard
{
    internal static class DailyUpdateTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 15);

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static string Batch(params object[] changes)
        {
            return new JavaScriptSerializer().Serialize(new { Date = "2026-12-15", Changes = changes });
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Verify(false);
                Verify(true);
                VerifyStaging();
                VerifyReview();
                Console.WriteLine("PASS daily updates, live and offline, replay, invalid batches, note and ID preservation");
                if (args.Length == 1) VerifyDelivery(args[0]);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message);
                Console.Error.WriteLine(ex.StackTrace);
                return 1;
            }
        }

        private static void VerifyReview()
        {
            string dir = Path.Combine(Path.GetTempPath(), "DeskCardTest-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new TaskStore(Path.Combine(dir, "tasks.json"), Path.Combine(dir, "sync"));
                var colors = new CategoryColorProfile();
                var statuses = new StatusProfile();
                var existing = new TaskItem { Title = "校对", State = WorkState.Doing, CompletionNote = "原文", DueDate = Today };
                store.Save(new List<TaskItem> { existing });
                var live = store.Load();
                string changes = Batch(new { existing.Id, existing.Title, Before = "进行中", Status = "已完成", Note = "定稿" },
                    new { Title = "新想法", Category = "个人", Status = "进行中", Note = "待完善" });
                Require(store.ApplyDailyUpdate(live, colors, statuses, changes, Today), "未应用待审核任务");
                live = store.Load();
                var created = live.First();
                var updated = live.Last();
                Require(DailyReview.Latest(created).Added && DailyReview.Latest(created).CanUndo(created) &&
                    !DailyReview.Latest(updated).Added && DailyReview.Latest(updated).CanUndo(updated) &&
                    DailyReview.Latest(updated).Summary().Contains("进行中 → 已完成"), "重启后标记或撤销失效");
                store.ReviewDaily(live, updated.Id, true, statuses);
                Require(live.Last().State == WorkState.Doing && live.Last().CompletionNote == "原文" &&
                    live.Last().DueDate == Today && !live.Last().CompletedDate.HasValue &&
                    DailyReview.Latest(live.Last()) == null, "撤销修改误伤原始内容");
                store.ReviewDaily(live, created.Id, true, statuses);
                Require(live.Count == 1 && live[0].Id == existing.Id &&
                    !store.ApplyDailyUpdate(live, colors, statuses, changes, Today), "撤销新增后被当日重复添加");
                Require(store.ApplyDailyUpdate(live, colors, statuses, Batch(new { Title = "另一项", Category = "工作",
                    Status = "待开始", Note = "初稿" }), Today), "新任务未添加");
                live[0].CompletionNote += "\n手写备注";
                store.Save(live);
                Require(!DailyReview.Latest(live[0]).CanUndo(live[0]), "允许误删后续人工编辑");
                store.ReviewDaily(live, live[0].Id, false, statuses);
                Require(DailyReview.Latest(store.Load()[0]) == null && live[0].CompletionNote.Contains("手写备注"), "保留时丢失手写备注");
                Console.WriteLine("PASS review tags, accept, undo update, undo addition, reject replay and protect later edits");
            }
            finally { Cleanup(dir); }
        }

        private static void Cleanup(string dir)
        {
            var info = new DirectoryInfo(dir);
            Require(info.Parent.FullName.TrimEnd('\\') == Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') &&
                info.Name.StartsWith("DeskCardTest-", StringComparison.Ordinal), "Unexpected test path");
            // Windows can hold the last child executable mapped briefly after exit.
            for (int i = 0; Directory.Exists(dir); i++)
            {
                try { Directory.Delete(dir, true); return; }
                catch (IOException) { if (i >= 20) throw; }
                catch (UnauthorizedAccessException) { if (i >= 20) throw; }
                Thread.Sleep(100);
            }
        }

        private static void VerifyStaging()
        {
            string dir = Path.Combine(Path.GetTempPath(), "DeskCardTest-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "tasks.json");
            var store = new TaskStore(path, Path.Combine(dir, "sync"));
            var task = new TaskItem { Title = "后台测试", State = WorkState.Doing };
            var tasks = new List<TaskItem> { task };
            store.Save(tasks);
            var original = File.ReadAllBytes(path);
            DateTime yesterday = DateTime.Today.AddDays(-1);
            string json = Batch(new { task.Id, task.Title, Before = "进行中", Status = "等待", Note = "已提交" })
                .Replace("2026-12-15", yesterday.ToString("yyyy-MM-dd"));
            string file = store.StageDaily(json, yesterday);
            Require(File.Exists(file) && store.StageDaily(json, yesterday) == file &&
                original.SequenceEqual(File.ReadAllBytes(path)), "暂存不应改动正式任务");
            task.CompletionNote = "手写新备注";
            store.Save(tasks);
            var colors = new CategoryColorProfile();
            var statuses = new StatusProfile();
            Require(store.ConsumeDaily(tasks, colors, statuses) && !File.Exists(file) &&
                tasks[0].State == WorkState.Waiting && tasks[0].CompletionNote.StartsWith("手写新备注") &&
                tasks[0].CompletionNote.Contains(yesterday.ToString("yyyy-MM-dd")) &&
                !store.ConsumeDaily(tasks, colors, statuses), "跨日合并失败");
            string other = Batch(new { task.Id, task.Title, Before = "等待", Status = "进行中" })
                .Replace("2026-12-15", DateTime.Today.ToString("yyyy-MM-dd"));
            string conflict = store.StageDaily(other, DateTime.Today);
            tasks[0].State = WorkState.Done;
            store.Save(tasks);
            Require(!store.ConsumeDaily(tasks, colors, statuses) && File.Exists(conflict + ".conflict") &&
                store.Load()[0].State == WorkState.Done, "不应覆盖用户新状态");
            Cleanup(dir);
            Console.WriteLine("PASS background staging, next-day merge, newer user edits and conflicts");
        }

        // Run the actual command against an unshown window, in an isolated copy
        // of the application. Never target the installed program's data path.
        private static void VerifyDelivery(string binary)
        {
            string root = Path.Combine(Path.GetTempPath(), "DeskCardTest-" + Guid.NewGuid().ToString("N"));
            string path = DataLocation.DefaultTaskFile(root);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string exe = Path.Combine(root, "Test.exe");
            File.Copy(binary, exe);
            var store = new TaskStore(path, Path.Combine(root, "sync"));
            var item = new TaskItem { Title = "测试", CompletionNote = "原文" };
            store.Save(new List<TaskItem> { item });
            var live = store.Load();
            var window = new TaskCardWindow(store, live);
            string key;
            using (var hash = SHA256.Create())
                key = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace('/', '_');
            string json = Batch(new { item.Id, item.Title, Before = "待开始", Status = "进行中", Note = "测试更新" })
                .Replace("2026-12-15", DateTime.Today.ToString("yyyy-MM-dd"));
            using (var instance = new Mutex(true, "Local\\DeskCard-" + key))
            using (var receiver = new DailyUpdate(window, key))
            {
                foreach (int expected in new[] { DailyUpdate.Changed, DailyUpdate.Unchanged })
                {
                    var options = new ProcessStartInfo(exe, "--daily") { UseShellExecute = false, RedirectStandardInput = true };
                    using (var sender = Process.Start(options))
                    {
                        var bytes = Encoding.UTF8.GetBytes(json);
                        sender.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        sender.StandardInput.BaseStream.Close();
                        var timer = Stopwatch.StartNew();
                        while (!sender.HasExited && timer.Elapsed.TotalSeconds < 20)
                        {
                            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
                            Thread.Sleep(10);
                        }
                        Require(sender.HasExited && sender.ExitCode == expected, "跨进程更新未生效");
                    }
                    Require(live[0].State == WorkState.Doing && live[0].CompletionNote.Contains("测试更新") &&
                        live[0].CompletionNote == store.Load()[0].CompletionNote, "窗口与磁盘数据不一致");
                }
                instance.ReleaseMutex();
            }
            Cleanup(root);
            Console.WriteLine("PASS inter-process updates, disk and window agree, replay ignored");
        }

        private static void Verify(bool running)
        {
            string temp = Path.GetFullPath(Path.GetTempPath());
            string dir = Path.Combine(temp, "DeskCardTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "tasks.json");
                var store = new TaskStore(path, Path.Combine(dir, "sync"));
                var colors = new CategoryColorProfile();
                var outing = colors.Add("外出", "#EEE5FB");
                var statuses = new StatusProfile();
                store.SaveCategoryColors(colors);
                store.SaveStatuses(statuses);
                var task = new TaskItem { Title = "核实资料", State = WorkState.Doing, CompletionNote = "手写原文" };
                var parent = new TaskItem { Title = "筹备会议", Steps = { new TaskItem { Title = "约场地" } } };
                store.Save(new List<TaskItem> { task, parent });
                var live = running ? store.Load() : null;
                Func<string, bool> apply = json => store.ApplyDailyUpdate(live, colors, statuses, json, Today);

                var progress = new { task.Id, task.Title, Before = "进行中", Status = "进行中", Note = "收到初稿" };
                var added = new { Title = "验证策略", Category = "外出", Status = "进行中", Note = "整理样本" };
                string batch = Batch(progress, added);
                Require(apply(batch), "未应用更新");
                var saved = store.Load();
                var updated = saved.Single(t => t.Id == task.Id);
                var lines = updated.CompletionNote.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Require(lines.Length == 2 && lines[0] == "手写原文" && lines[1].StartsWith("2026-12-15")
                    && lines[1].Contains("收到初稿") && !updated.CompletedDate.HasValue, "阶段备注或原文有误");
                var created = saved.Single(t => t.Title == added.Title);
                Require(saved.Count == 3 && created.CategoryId == outing.Id && created.State == WorkState.Doing
                    && created.CreatedDate == Today && created.CompletionNote.Contains("整理样本"), "新增任务有误");
                Require(!running || live.Any(t => t.Id == created.Id), "窗口列表没有新增任务");

                // Use a distinct file time so even a byte-identical rewrite is observable.
                // true requires a validation error, false requires a no-op, null permits either.
                Action<string, bool?> unchanged = (json, expectError) =>
                {
                    File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                    DateTime stamp = File.GetLastWriteTimeUtc(path);
                    byte[] before = File.ReadAllBytes(path);
                    string view = running ? store.CaptureSyncSnapshot(live, colors, statuses) : null;
                    bool rejected = false;
                    try { Require(!apply(json), "意外提交 " + json); }
                    catch (InvalidDataException) { rejected = true; }
                    Require(!expectError.HasValue || rejected == expectError.Value, "拒绝或重放行为不符 " + json);
                    Require(stamp == File.GetLastWriteTimeUtc(path) && before.SequenceEqual(File.ReadAllBytes(path)),
                        "无效请求或重放改写了文件 " + json);
                    Require(!running || view == store.CaptureSyncSnapshot(live, colors, statuses),
                        "无效请求或重放改动了窗口列表 " + json);
                };
                const bool NoOp = false, Invalid = true;
                bool? Refuse = null;
                unchanged(batch, NoOp);
                unchanged(Batch(new { task.Id, task.Title, Before = "进行中", Status = "进行中" }), NoOp);
                unchanged(Batch(new { task.Title, Category = "工作", Status = "等待", Note = "重复标题" }), Refuse);
                var done = new { task.Id, task.Title, Before = "进行中", Status = "已完成", Note = "核对完毕" };
                unchanged(Batch(done).Replace("2026-12-15", "2026-12-14"), Invalid);
                unchanged(Batch(done, new { Id = Guid.NewGuid().ToString("D"), Title = "不存在", Before = "等待", Status = "进行中" }), Invalid);
                unchanged(Batch(done, new { Title = "错误分类", Category = "未知", Status = "待开始" }), Invalid);
                unchanged(Batch(new { task.Id, task.Title, Before = "等待", Status = "已完成" }), Invalid);
                unchanged(Batch(new { parent.Id, parent.Title, Before = "待开始", Status = "已完成" }), Refuse);

                Require(apply(Batch(done)), "未提交完成状态");
                var finished = store.Load().Single(t => t.Id == task.Id);
                Require(finished.State == WorkState.Done && finished.CompletedDate == Today
                    && finished.CompletionNote.StartsWith(updated.CompletionNote) && finished.CompletionNote.Contains("核对完毕"),
                    "完成日期或备注有误");
                Require(!running || live.Single(t => t.Id == task.Id).CompletedDate == Today, "窗口未显示完成日期");
                unchanged(Batch(done), NoOp);
                unchanged(Batch(new { task.Id, task.Title, Before = "已完成", Status = "进行中" }), Refuse);
            }
            finally
            {
                Cleanup(dir);
            }
        }
    }
}
