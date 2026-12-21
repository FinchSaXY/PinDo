using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace DeskCard
{
    // Keep only the change, never a second copy of a user's notes or images.
    [DataContract]
    internal sealed class DailyReview
    {
        [DataMember] public string Date, Title, Before, After, Signature;
        [DataMember] public bool Added;
        [DataMember] public WorkState State;
        [DataMember(EmitDefaultValue = false)] public string StatusId, Append;
        [DataMember(EmitDefaultValue = false)] public DateTime? CompletedDate;

        internal static DailyReview Latest(TaskItem item)
        {
            return item.Reviews == null ? null : item.Reviews.LastOrDefault();
        }

        internal static string Digest(TaskItem item)
        {
            var reviews = item.Reviews;
            bool expanded = item.Expanded;
            try
            {
                item.Reviews = null;
                item.Expanded = true;
                var codec = new DataContractJsonSerializer(typeof(TaskItem), new DataContractJsonSerializerSettings
                {
                    DateTimeFormat = new DateTimeFormat("yyyy-MM-dd", CultureInfo.InvariantCulture)
                });
                using (var stream = new MemoryStream())
                using (var sha = SHA256.Create())
                {
                    codec.WriteObject(stream, item);
                    return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
                }
            }
            finally { item.Expanded = expanded; item.Reviews = reviews; }
        }

        internal bool CanUndo(TaskItem item)
        {
            return Signature == Digest(item) && (!Added || (item.Steps.Count == 0 &&
                (item.CompletionImages == null || item.CompletionImages.Count == 0))) &&
                (Append == null || (item.CompletionNote ?? "").EndsWith(Append, StringComparison.Ordinal));
        }

        internal string Summary()
        {
            string status = Added || Before == After ? After : Before + " → " + After;
            string note = (Append ?? "").TrimStart();
            if (note.StartsWith(Date + " ", StringComparison.Ordinal)) note = note.Substring(Date.Length + 1);
            return Date + "   " + status + (note.Length == 0 ? "" : Environment.NewLine + note);
        }
    }

    public sealed partial class TaskStore
    {
        private void CheckLiveView(List<TaskItem> draft, List<TaskItem> live)
        {
            if (live == null) return;
            var expansion = live.SelectMany(t => t.SelfAndDescendants()).ToDictionary(t => t.Id, t => t.Expanded);
            foreach (var item in draft.SelectMany(t => t.SelfAndDescendants()))
                if (expansion.ContainsKey(item.Id)) item.Expanded = expansion[item.Id];
            if (EncodeSyncPart(serializer, draft) != EncodeSyncPart(serializer, live))
                throw new IOException("当前卡片有其他改动。");
        }

        private string DismissalPath(string date, string title)
        {
            DateTime day;
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                throw new InvalidDataException("无法确认变更日期。");
            return Path.ChangeExtension(BatchPath(day, (title ?? "").Trim().ToUpperInvariant()), ".dismissed");
        }

        internal void ReviewDaily(List<TaskItem> live, string id, bool undo, StatusProfile statuses)
        {
            if (String.IsNullOrEmpty(id)) throw new ArgumentException("未指定任务。", "id");
            ApplyReviewSelection(live, id, undo, statuses);
        }

        internal int ReviewAllDaily(List<TaskItem> live, bool undo, StatusProfile statuses)
        {
            return ApplyReviewSelection(live, null, undo, statuses);
        }

        // Work on a single detached snapshot. Commit once even when multiple
        // days or several levels of subtasks are waiting for review.
        private int ApplyReviewSelection(List<TaskItem> live, string id, bool undo, StatusProfile statuses)
        {
            lock (StorageLock)
            {
                if (HasPendingSync || !HasStoredTasks) throw new IOException("请等同步结束后重试。");
                bool stored;
                var draft = ReadTasks(out stored);
                if (!stored) throw new IOException("找不到任务文件。");
                CheckLiveView(draft, live);
                var targets = draft.SelectMany(t => t.SelfAndDescendants())
                    .Where(t => (id == null || t.Id == id) && DailyReview.Latest(t) != null).ToList();
                if (id != null && targets.Count != 1) throw new InvalidDataException("这项更新已处理。");
                var dismissed = new List<DailyReview>();
                int remaining = 0;
                bool changed = false;
                foreach (var item in targets)
                {
                    DailyReview review;
                    while ((review = DailyReview.Latest(item)) != null)
                    {
                        if (undo)
                        {
                            if (!review.CanUndo(item) || (review.Added && !draft.Contains(item)))
                            {
                                if (id != null) throw new InvalidDataException("这项任务后来有编辑，已保留你的改动。");
                                break;
                            }
                            UndoReview(draft, item, review, statuses);
                            dismissed.Add(review);
                        }
                        changed = true;
                        item.Reviews.RemoveAt(item.Reviews.Count - 1);
                        if (item.Reviews.Count == 0) item.Reviews = null;
                        if (id != null || review.Added) break;
                    }
                    if (DailyReview.Latest(item) != null) remaining++;
                }
                if (!changed) return remaining;
                var created = new List<string>();
                try
                {
                    if (dismissed.Count > 0) Directory.CreateDirectory(DailyFolder);
                    foreach (var review in dismissed)
                    {
                        string marker = DismissalPath(review.Date, review.Title);
                        if (File.Exists(marker)) continue;
                        using (var output = new FileStream(marker, FileMode.CreateNew, FileAccess.Write))
                        {
                            created.Add(marker);
                            byte[] title = Encoding.UTF8.GetBytes(review.Title);
                            output.Write(title, 0, title.Length);
                        }
                    }
                    Save(draft);
                }
                catch
                {
                    foreach (string marker in created) File.Delete(marker);
                    throw;
                }
                live.Clear();
                live.AddRange(draft);
                return remaining;
            }
        }

        private static void UndoReview(List<TaskItem> draft, TaskItem item, DailyReview review, StatusProfile statuses)
        {
            if (review.Added)
            {
                draft.Remove(item);
                return;
            }
            var wasComplete = TaskCompletion.Capture(draft, statuses);
            item.State = review.State;
            item.StatusId = review.StatusId;
            item.CompletedDate = review.CompletedDate;
            if (review.Append != null)
            {
                item.CompletionNote = item.CompletionNote.Substring(0, item.CompletionNote.Length - review.Append.Length);
                if (item.CompletionNote.Length == 0) item.CompletionNote = null;
            }
            TaskCompletion.Refresh(draft, statuses, wasComplete, DateTime.Today, item);
        }
    }
}
