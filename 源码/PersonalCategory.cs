using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskCard
{
    // The current board is the example set. No extra file, cached titles or
    // training pass: edits, removals and a board switch take effect immediately.
    internal static class PersonalCategory
    {
        private static readonly Regex Separator = new Regex(@"[^a-z0-9\u4e00-\u9fff]+");
        private static readonly Regex Prefix = new Regex(
            @"\G(?:提醒我|帮我|记得|别忘了|今天|明天|后天|早上|上午|中午|下午|晚上|今晚|明早|准备|整理|提交|更新|处理|检查|完成|购买|买|拿|带|去)");
        private static readonly HashSet<int> Ignore = CommonPairs();

        private static HashSet<int> CommonPairs()
        {
            var set = new HashSet<int>();
            foreach (string word in ("提醒 记得 今天 明天 后天 上午 下午 晚上 准备 整理 提交 更新 处理 检查 完成 " +
                "资料 材料 文件 东西 一下 相关 工作 任务").Split(' '))
                set.Add((word[0] << 16) | word[1]);
            return set;
        }

        private static string Key(string value, bool title)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 512) return "";
            try { value = value.Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { return ""; }
            value = Separator.Replace(value.ToLowerInvariant(), "");
            int start = 0;
            while (title && value.Length - start > 2)
            {
                var prefix = Prefix.Match(value, start);
                if (!prefix.Success || value.Length - start - prefix.Length < 2) break;
                start += prefix.Length;
            }
            if (value.Length - start < 2) return "";
            for (int i = start; i < value.Length; i++)
                if (value[i] < '0' || value[i] > '9') return value.Substring(start);
            return "";
        }

        private static void Pairs(string text, HashSet<int> output)
        {
            output.Clear();
            for (int i = 1; i < text.Length; i++)
            {
                char a = text[i - 1], b = text[i];
                if (a >= '0' && a <= '9' && b >= '0' && b <= '9') continue;
                int pair = (a << 16) | b;
                if (!Ignore.Contains(pair)) output.Add(pair);
            }
        }

        private sealed class Example
        {
            internal string Id;
            internal long Feedback;
        }

        private sealed class Votes
        {
            private double first, second;
            internal void Add(double score)
            {
                if (score > first) { second = first; first = score; }
                else if (score > second) second = score;
            }
            internal double Score { get { return first + 0.20 * second; } }
        }

        internal static string Predict(IEnumerable<TaskItem> items, CategoryColorProfile choices, string title)
        {
            string query = Key(title, true);
            if (query.Length == 0 || choices == null) return null;
            var valid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string named = null;
            int longest = 0;
            foreach (var category in choices.Options())
            {
                valid[category.Id] = category.Id;
                if (!category.IsCustom) continue;
                string name = Key(category.Name, false);
                if (name.Length == 0 || name.Length < longest || !query.Contains(name)) continue;
                named = name.Length == longest ? null : category.Id;
                longest = name.Length;
            }
            if (items == null) return named;
            var terms = new HashSet<int>();
            Pairs(query, terms);
            if (terms.Count == 0) return named;

            // A recurring task gets one vote. The last explicit correction wins
            // regardless of board order. Equal, conflicting labels abstain.
            var examples = new Dictionary<string, Example>(StringComparer.Ordinal);
            foreach (TaskItem task in items)
            {
                if (task == null || task.CategoryFeedback < 0) continue;
                string id;
                if (!valid.TryGetValue(CategoryColorProfile.RawCategoryId(task), out id)) continue;
                // Before feedback was tracked, capture fell back silently to work.
                if (task.CategoryFeedback == 0 && id == "work" && !String.IsNullOrWhiteSpace(task.SourceText))
                    continue;
                string key = Key(task.Title, true);
                if (key.Length == 0) continue;
                Example existing;
                if (!examples.TryGetValue(key, out existing) || task.CategoryFeedback > existing.Feedback)
                    examples[key] = new Example { Id = id, Feedback = task.CategoryFeedback };
                else if (existing.Feedback == task.CategoryFeedback && existing.Id != id)
                    existing.Id = null;
            }

            Example exact;
            if (examples.TryGetValue(query, out exact) && (exact.Id == null || exact.Feedback > 0))
                return exact.Id;
            if (longest != 0) return named;
            if (exact != null) return exact.Id;

            var byCategory = new Dictionary<string, Votes>();
            var neighbor = new HashSet<int>();
            foreach (var row in examples)
            {
                Example example = row.Value;
                if (example.Id == null) continue;
                Pairs(row.Key, neighbor);
                int common = 0;
                foreach (int pair in neighbor)
                    if (terms.Contains(pair)) common++;
                if (common == 0) continue;
                double score = 2.0 * common / (terms.Count + neighbor.Count);
                if (query.Contains(row.Key) || row.Key.Contains(query)) score = Math.Max(score, 0.80);
                else if (common < 2 || score < 0.45) continue;
                Votes votes;
                if (!byCategory.TryGetValue(example.Id, out votes))
                    byCategory[example.Id] = votes = new Votes();
                votes.Add(example.Feedback > 0 ? score : 0.80 * score);
            }

            string best = null;
            double first = 0, second = 0;
            foreach (var entry in byCategory)
            {
                double score = entry.Value.Score;
                if (score > first) { second = first; first = score; best = entry.Key; }
                else if (score > second) second = score;
            }
            return first + 1e-9 >= 0.60 && first - second + 1e-9 >= 0.12 ? best : null;
        }
    }
}
