using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DeskCard
{
    internal static class BatchReviewTests
    {
        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static string Batch(params object[] changes)
        {
            return new JavaScriptSerializer().Serialize(new { Date = "2026-12-15", Changes = changes });
        }

        [STAThread]
        private static void Main()
        {
            var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ReviewTest-" + Guid.NewGuid().ToString("N")));
            try
            {
                root.Create();
                Verify(Path.Combine(root.FullName, "accept"), false);
                Verify(Path.Combine(root.FullName, "reject"), true);
                VerifyButtons(Path.Combine(root.FullName, "buttons"));
                Console.WriteLine("PASS bulk review, replay, manual edits, stale views and no-op writes");
                Console.WriteLine("PASS review actions hidden outside review, edits retained, both buttons return to all");
            }
            finally
            {
                if (root.Parent.FullName.TrimEnd('\\') == Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') &&
                    root.Name.StartsWith("ReviewTest-") && root.Exists) root.Delete(true);
            }
        }

        private static IEnumerable<Button> Buttons(DependencyObject root)
        {
            var element = root as UIElement;
            if (element != null && element.Visibility != Visibility.Visible) yield break;
            var button = root as Button;
            if (button != null) { yield return button; yield break; }
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var nested in Buttons(child)) yield return nested;
        }

        // Exercise the actual controls using an unshown window and isolated data.
        private static void VerifyButtons(string dir)
        {
            var store = new TaskStore(Path.Combine(dir, "tasks.json"), Path.Combine(dir, "sync"));
            var colors = new CategoryColorProfile();
            var statuses = new StatusProfile();
            var day = new DateTime(2026, 12, 15);
            var all = new List<TaskItem>();
            store.Save(all);
            Func<TaskCardWindow, string, Button> find = (w, name) =>
                Buttons((DependencyObject)w.Content).SingleOrDefault(b => AutomationProperties.GetName(b).StartsWith(name));
            Action<Button> click = b => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Action<TaskCardWindow> hidden = w => Require(find(w, "待确认") == null &&
                find(w, "一键确认") == null && find(w, "全部拒绝") == null, "无待确认时仍显示入口或按钮");
            hidden(new TaskCardWindow(store, all));
            foreach (bool undo in new[] { false, true })
            {
                string title = undo ? "可拒绝" : "可修改";
                Require(store.ApplyDailyUpdate(all, colors, statuses,
                    Batch(new { Title = title, Category = "工作", Status = "进行中" }), day), "准备数据失败");
                var window = new TaskCardWindow(store, all);
                Require(find(window, "一键确认") == null && find(window, "全部拒绝") == null, "一般视图显示了批量操作");
                click(find(window, "待确认"));
                Require(find(window, "一键确认") != null && find(window, "全部拒绝") != null, "进入待确认未显示操作");
                if (!undo)
                {
                    all[0].Title = "手动修改后";
                    all[0].CompletionNote = "手写备注";
                    store.Save(all);
                    click(find(window, "待确认"));
                    click(find(window, "待确认"));
                }
                click(find(window, undo ? "全部拒绝" : "一键确认"));
                hidden(window);
                var task = store.Load().Single();
                Require(task.Title == "手动修改后" && task.CompletionNote == "手写备注" && task.Reviews == null,
                    "批量操作没有保留用户编辑或没有拒绝新增");
            }
        }

        private static void Verify(string dir, bool undo)
        {
            string file = Path.Combine(dir, "tasks.json");
            var store = new TaskStore(file, Path.Combine(dir, "sync"));
            var statuses = new StatusProfile();
            var colors = new CategoryColorProfile();
            var day = new DateTime(2026, 12, 15);
            var task = new TaskItem { Title = "校对", State = WorkState.Doing, CompletionNote = "原始备注" };
            var step = new TaskItem { Title = "订场地" };
            var live = new List<TaskItem> { task, new TaskItem { Title = "会议", Steps = { step } } };
            foreach (var initial in new[] { new List<TaskItem>(), live })
            {
                store.Save(initial);
                File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                var stamp = File.GetLastWriteTimeUtc(file);
                Require(store.ReviewAllDaily(initial, undo, statuses) == 0 && File.GetLastWriteTimeUtc(file) == stamp,
                    "没有待确认项时不应写入");
            }

            Func<string, bool> apply = json => store.ApplyDailyUpdate(live, colors, statuses, json, day);
            string first = Batch(new { task.Id, task.Title, Before = "进行中", Status = "等待", Note = "送审" },
                new { Title = "归档", Category = "工作", Status = "待开始" });
            string second = Batch(new { task.Id, task.Title, Before = "等待", Status = "已完成", Note = "已核对" });
            Require(apply(first) && apply(second) &&
                apply(Batch(new { step.Id, step.Title, Before = "待开始", Status = "进行中", Note = "已联系" })) &&
                apply(Batch(new { step.Id, step.Title, Before = "进行中", Status = "等待", Note = "等回复" })), "构造测试失败");

            var stale = store.Load();
            Func<TaskItem> child = () => live.Single(t => t.Title == "会议").Steps.Single();
            child().CompletionNote = "我已换场地";
            store.Save(live);
            var bytes = File.ReadAllBytes(file);
            bool blocked = false;
            try { store.ReviewAllDaily(stale, undo, statuses); }
            catch (IOException) { blocked = true; }
            Require(blocked && bytes.SequenceEqual(File.ReadAllBytes(file)), "过期窗口不应覆盖新编辑");

            int remaining = store.ReviewAllDaily(live, undo, statuses);
            Require(remaining == (undo ? 1 : 0) && child().CompletionNote == "我已换场地" &&
                child().State == WorkState.Waiting && (undo ? child().Reviews.Count == 2 : DailyReview.Latest(child()) == null),
                "应按任务计数并保护手改子任务");
            var result = live.Single(t => t.Id == task.Id);
            Require(DailyReview.Latest(result) == null && live.Count == (undo ? 2 : 3), "批量处理遗漏任务");
            if (undo)
            {
                Require(result.State == WorkState.Doing && !result.CompletedDate.HasValue && result.CompletionNote == "原始备注" &&
                    !live.Any(t => t.Title == "归档"), "未逆序还原任务或删除自动新增项");
                Require(!apply(first) && !apply(second), "同日重放不应恢复被拒绝的内容");
            }
            else
            {
                Require(result.State == WorkState.Done && result.CompletedDate == day &&
                    result.CompletionNote.Contains("送审") && result.CompletionNote.Contains("已核对") &&
                    DailyReview.Latest(live.Single(t => t.Title == "归档")) == null, "一键确认不应丢失自动更新");
            }
            Require(store.CaptureSyncSnapshot(live, colors, statuses) == store.CaptureSyncSnapshot(store.Load(), colors, statuses),
                "磁盘与窗口不一致");
        }
    }
}
