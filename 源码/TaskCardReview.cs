using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private void AddReviewTab(int count)
        {
            bool active = filter == ViewFilter.Review;
            string label = "待确认  " + count;
            var tab = Button(Text(label, 11, active ? Brushes.White : Paint("#8A4214"), FontWeights.SemiBold),
                label, active ? Paint("#99501F") : Paint("#FFE2BD"), active ? Paint("#814118") : Paint("#FFD4A0"), 8);
            tab.Padding = new Thickness(7, 0, 7, 0);
            tab.MinHeight = 27;
            tab.Margin = new Thickness(1);
            tab.ToolTip = "查看所有分类的自动更新，可逐项修改或批量处理";
            tab.Click += delegate { SelectFilter(active ? ViewFilter.All : ViewFilter.Review); Render(true); };
            filterStrip.Children.Add(tab);
        }

        private Grid CreateReviewActions()
        {
            var actions = Columns(Star, Auto, Auto);
            actions.Margin = new Thickness(1, 12, 1, 10);
            actions.Visibility = Visibility.Collapsed;
            var hint = Text("点击任务标题可修改", 12, colors.Muted);
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            Place(actions, hint, 0);

            var reject = Button(Text("全部拒绝", 12, Paint("#97374B"), FontWeights.SemiBold),
                "全部拒绝", Paint("#FFF4F5"), Paint("#FBE2E7"), 8, outline: Paint("#E2BAC1"));
            reject.Height = 30;
            reject.Padding = new Thickness(11, 0, 11, 0);
            reject.ToolTip = "移除自动新增的任务，撤销自动修改。手动编辑过的任务留待确认。";
            reject.Click += delegate { ReviewAll(true); };
            Place(actions, reject, 1);

            var accept = ActionButton("一键确认", null, true);
            accept.Margin = new Thickness(8, 0, 0, 0);
            accept.ToolTip = "按当前内容确认所有待确认任务，包括你手动修改的部分";
            accept.Click += delegate { ReviewAll(false); };
            Place(actions, accept, 2);
            return actions;
        }

        private static string ReviewSummary(TaskItem item, DailyReview review, WorkflowStatus status)
        {
            if (review.CanUndo(item))
                return String.Join(Environment.NewLine, item.Reviews.Select(r => r.Summary()));
            string summary = review.Date + "   " + status.Name + "   ·   已手动编辑";
            return String.IsNullOrWhiteSpace(item.CompletionNote) ? summary : summary + Environment.NewLine + item.CompletionNote;
        }

        private void EnsureReviewReady()
        {
            if (unsaved || store.HasPendingSync || ConflictCount > 0)
                throw new InvalidOperationException("请先保存或处理同步冲突。");
        }

        private void ReviewAll(bool undo)
        {
            if (filter != ViewFilter.Review) return;
            try
            {
                EnsureReviewReady();
                int remaining = store.ReviewAllDaily(items, undo, statuses);
                RequestSync();
                Render(true);
                if (remaining > 0)
                    AppDialog.Notice(this, "待确认", "已保留 " + remaining + " 项手动编辑过的任务。",
                        "这些任务仍在待确认列表中。可以点击标题调整内容，再一键确认。");
            }
            catch (Exception error) { AppDialog.Notice(this, "待确认", "批量操作未完成。", error.Message); }
        }

        private Button ReviewBadge(TaskItem item, DailyReview review)
        {
            string label = review.Added ? "新增" : "修改";
            var badge = Button(Text(label, 10, Brushes.White, FontWeights.SemiBold), label + " · " + item.Title,
                Paint(review.Added ? "#147366" : "#92501D"), Paint(review.Added ? "#105B52" : "#793D13"), 5);
            badge.Padding = new Thickness(5, 0, 5, 0);
            badge.Height = 20;
            badge.ToolTip = review.Summary() + "\n点击查看并决定是否保留";
            badge.Click += delegate
            {
                bool canUndo = review.CanUndo(item);
                string detail = CategoryOf(item).Name + "   ·   " + review.Summary();
                if (item.Reviews.Count > 1)
                    detail += "\n\n这项任务有 " + item.Reviews.Count + " 次更新，先处理最新一次。";
                if (!canUndo) detail += "\n\n这项任务后来有编辑。为避免丢失改动，请在任务中手动调整。";
                else if (review.Added) detail += "\n\n撤销新增会移除这张自动创建的卡片。";
                bool? keep = AppDialog.Review(this, "自动" + label, item.Title, detail, "撤销" + label, canUndo);
                if (!keep.HasValue) return;
                try
                {
                    EnsureReviewReady();
                    store.ReviewDaily(items, item.Id, !keep.Value, statuses);
                    RequestSync();
                    Render();
                }
                catch (Exception error) { AppDialog.Notice(this, "待确认", "这次操作没有完成。", error.Message); }
            };
            return badge;
        }
    }
}
