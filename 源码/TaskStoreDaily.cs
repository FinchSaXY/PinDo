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
    public sealed partial class TaskStore
    {
        [DataContract]
        private sealed class DailyBatch
        {
            [DataMember(IsRequired = true)] public string Date { get; set; }
            [DataMember(IsRequired = true)] public List<DailyChange> Changes { get; set; }
        }

        [DataContract]
        private sealed class DailyChange
        {
            [DataMember] public string Id { get; set; }
            [DataMember(IsRequired = true)] public string Title { get; set; }
            [DataMember] public string Category { get; set; }
            [DataMember] public string Before { get; set; }
            [DataMember(IsRequired = true)] public string Status { get; set; }
            [DataMember] public string Note { get; set; }
        }

        // Validate and edit a fresh copy. Never replace a live list until the entire
        // batch is durable, and never save a stale view over a concurrent edit.
        internal bool ApplyDailyUpdate(List<TaskItem> live, CategoryColorProfile colors,
            StatusProfile statuses, string json, DateTime today, bool validateOnly = false)
        {
            DailyBatch batch;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                batch = (DailyBatch)new DataContractJsonSerializer(typeof(DailyBatch)).ReadObject(stream);
            if (batch == null || batch.Date != today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ||
                batch.Changes == null || batch.Changes.Count > 20)
                throw new InvalidDataException("请检查日期和更新条数。");
            if (batch.Changes.Count == 0) return false;

            lock (StorageLock)
            {
                if (HasPendingSync || !HasStoredTasks) throw new IOException("任务尚未就绪。");
                bool stored;
                var draft = ReadTasks(out stored);
                if (!stored || EnsureTaskIds(draft)) throw new InvalidDataException("任务标识不完整。");
                string original = EncodeSyncPart(serializer, draft);
                CheckLiveView(draft, live);

                var wasComplete = TaskCompletion.Capture(draft, statuses);
                var seen = new HashSet<string>();
                bool changed = false;
                foreach (var change in batch.Changes)
                {
                    if (change != null && File.Exists(DismissalPath(batch.Date, change.Title))) continue;
                    changed |= ApplyDailyChange(draft, colors, statuses, change, today.Date, batch.Date, seen);
                }
                if (!changed) return false;
                if (validateOnly) return true;
                TaskCompletion.Refresh(draft, statuses, wasComplete, today);
                foreach (var item in draft.SelectMany(t => t.SelfAndDescendants()).Where(t => seen.Contains(t.Id)))
                {
                    var review = DailyReview.Latest(item);
                    if (review != null && review.Signature == null) review.Signature = DailyReview.Digest(item);
                }
                if (HasPendingSync || original != EncodeSyncPart(serializer, ReadTasks(out stored)) || !stored)
                    throw new IOException("更新期间任务已被修改。");
                Save(draft);
                if (live != null)
                {
                    live.Clear();
                    live.AddRange(draft);
                }
                return true;
            }
        }

        private static bool ApplyDailyChange(List<TaskItem> draft, CategoryColorProfile colors, StatusProfile statuses,
            DailyChange change, DateTime day, string date, HashSet<string> seen)
        {
            if (change == null || String.IsNullOrWhiteSpace(change.Title) || change.Title.Length > 120 ||
                change.Title.Any(Char.IsControl)) throw new InvalidDataException("任务名称无效。");
            var next = statuses.Options().SingleOrDefault(s => s.Name == change.Status);
            if (next == null) throw new InvalidDataException("找不到指定状态。");
            string note = (change.Note ?? "").Trim();
            if (note.Length > 100 || note.Any(Char.IsControl))
                throw new InvalidDataException("备注请用一句话。");
            string line = date + " " + note;
            var all = draft.SelectMany(t => t.SelfAndDescendants());
            TaskItem item;
            bool changed = false;
            if (String.IsNullOrEmpty(change.Id))
            {
                var category = colors.Options().SingleOrDefault(c => c.Name == change.Category);
                if (category == null || !String.IsNullOrEmpty(change.Before))
                    throw new InvalidDataException("新任务分类或状态无效。");
                string title = change.Title.Trim();
                var matches = all.Where(t => String.Equals(t.Title.Trim(), title, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 0)
                {
                    item = matches[0];
                    if (matches.Count == 1 && draft.Contains(item) && item.CreatedDate == day &&
                        colors.Resolve(item.Category, item.CategoryId).Id == category.Id &&
                        statuses.DisplayStatus(item).Id == next.Id &&
                        (note.Length == 0 || ContainsDailyLine(item, line))) return false;
                    throw new InvalidDataException("同名任务已存在，请按原任务标识更新。");
                }
                item = new TaskItem { Title = title, CreatedDate = day };
                TaskOrdering.ApplyCategory(item, category);
                draft.Insert(0, item);
                changed = true;
            }
            else
            {
                item = all.SingleOrDefault(t => t.Id == change.Id);
                if (item == null || item.Title != change.Title || String.IsNullOrEmpty(change.Before) ||
                    (change.Category != null && colors.Resolve(item.Category, item.CategoryId).Name != change.Category))
                    throw new InvalidDataException("原任务不匹配。");
                var current = statuses.DisplayStatus(item);
                if (current.Id != next.Id && (current.Name != change.Before || item.Steps.Count != 0 ||
                    current.Kind == WorkState.Done))
                    throw new InvalidDataException("任务状态已变化或应由子任务决定。");
                changed = current.Id != next.Id;
            }
            if (!seen.Add(item.Id)) throw new InvalidDataException("请合并同一任务的更新。");
            bool append = note.Length != 0 && !ContainsDailyLine(item, line);
            if (!changed && !append) return false;
            var review = new DailyReview
            {
                Added = String.IsNullOrEmpty(change.Id), Date = date, Title = item.Title,
                Before = statuses.DisplayStatus(item).Name, After = next.Name,
                State = item.State, StatusId = item.StatusId, CompletedDate = item.CompletedDate,
                Append = append ? (String.IsNullOrEmpty(item.CompletionNote) ? "" : Environment.NewLine) + line : null
            };
            if (item.Reviews == null) item.Reviews = new List<DailyReview>();
            item.Reviews.Add(review);
            if (changed)
            {
                item.State = next.Kind;
                item.StatusId = next.IsCustom ? next.Id : null;
            }
            if (append) item.CompletionNote += review.Append;
            return true;
        }

        private static bool ContainsDailyLine(TaskItem task, string line)
        {
            return (task.CompletionNote ?? "").Split('\r', '\n').Contains(line);
        }

        private string DailyFolder { get { return Path.ChangeExtension(path, ".daily"); } }

        private string BatchPath(DateTime day, string json)
        {
            using (var sha = SHA256.Create())
            {
                string fingerprint = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(json))).Replace("-", "");
                return Path.Combine(DailyFolder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "-" + fingerprint + ".json");
            }
        }

        // Only the owner of the task file can commit. When the card is open
        // stage a small, already validated delta, never a second copy of the board.
        internal string StageDaily(string json, DateTime day)
        {
            if (!ApplyDailyUpdate(null, LoadCategoryColors(), LoadStatuses(), json, day, true)) return null;
            Directory.CreateDirectory(DailyFolder);
            string target = BatchPath(day, json);
            if (File.Exists(target)) return target;
            string temp = Path.Combine(DailyFolder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return target;
        }

        internal bool ConsumeDaily(List<TaskItem> live, CategoryColorProfile colors, StatusProfile statuses)
        {
            if (!Directory.Exists(DailyFolder)) return false;
            bool changed = false;
            foreach (string file in Directory.GetFiles(DailyFolder, "????-??-??-*.json").OrderBy(s => s))
            {
                var name = Path.GetFileName(file);
                DateTime day;
                if (name.Length != 80 || !DateTime.TryParseExact(name.Substring(0, 10), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || day > DateTime.Today) continue;
                try
                {
                    string json = File.ReadAllText(file, Encoding.UTF8);
                    if (BatchPath(day, json) != file) continue;
                    try { changed |= ApplyDailyUpdate(live, colors, statuses, json, day); }
                    catch (InvalidDataException) { File.Move(file, file + ".conflict"); continue; }
                    File.Delete(file);
                }
                catch (IOException) { break; }
                catch (UnauthorizedAccessException) { break; }
            }
            return changed;
        }
    }
}
