using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskCard
{
    internal static partial class QuickTaskParser
    {
        // NormalizeNotice folds line breaks to spaces, including before a heading like “报名截止时间”.
        private static readonly Regex NoticeBreak = new Regex(@"[,;。!?]| (?=[\u4e00-\u9fff]{1,16}截[止至])");
        private static readonly Regex DeadlineLabel = new Regex(
            @"(?:截[止至](?:日期|时间)?|最迟) *(?:为|于|到|至|在)? *:? *$");
        private static readonly Regex DeadlineAfter = new Regex(
            @"^(?:截止|(?:之前|以前|前)(?!台|往|期|端|沿|后|夕|[一二两三四五六七八九十\d]))");

        private static bool TryNoticeDeadline(string s, DateTime now, TaskItem item, out string title)
        {
            title = null;
            if (!Days.Match(s).NextMatch().Success || Relative.IsMatch(s)) return false;

            DateTime? due = null;
            string clock = null, action = null;
            foreach (string clause in NoticeBreak.Split(s))
            {
                Match day = Days.Match(clause);
                if (!day.Success) continue;
                // Two dates in a clause can indicate a range, alternatives or a conflicting weekday.
                if (day.NextMatch().Success) return false;
                string before = clause.Substring(0, day.Index).Trim();
                string after = clause.Substring(day.Index + day.Length).Trim();
                Match time = Times.Match(after);
                if (time.Success && time.Index == 0) after = after.Substring(time.Length).Trim();
                Match suffix = DeadlineAfter.Match(after);
                if (!suffix.Success && !DeadlineLabel.IsMatch(before)) continue;

                // Never borrow a clock from another event or silently choose between deadlines.
                if (due.HasValue || Times.IsMatch(before) || (time.Success && (time.Index != 0 || time.NextMatch().Success))
                    || (!suffix.Success && after.TrimEnd('.').Length != 0)) return false;
                due = Day(day, now.Date);
                if (!due.HasValue || due.Value < now.Date) return false;
                if (time.Success)
                {
                    string warning;
                    var parsed = ReadClock(time, out warning);
                    if (!parsed.HasValue || !String.IsNullOrEmpty(warning) || due.Value.Add(parsed.Value) < now)
                        return false;
                    clock = parsed.Value.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
                }

                // Keep the topic in the original text unless the request stands on its own.
                if (suffix.Success && suffix.Value != "截止" &&
                    Regex.IsMatch(before, @"^(?:请|务必|最迟|在|于| )*$"))
                    action = after.Substring(suffix.Length).Trim();
            }

            if (!due.HasValue) return false;
            item.DueDate = due;
            item.DueTime = clock;
            title = String.IsNullOrEmpty(action) ? s : action;
            return true;
        }
    }
}
