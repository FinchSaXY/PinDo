using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace DeskCard
{
    [Flags]
    internal enum ReminderOptions
    {
        None = 0, Meetings = 1, Scheduled = 2, Overdue = 4,
        All = Meetings | Scheduled | Overdue
    }

    internal sealed class ReminderBatch
    {
        internal readonly List<TaskItem> Scheduled = new List<TaskItem>();
        internal readonly List<TaskItem> Overdue = new List<TaskItem>();
        internal int Count { get { return Scheduled.Count + Overdue.Count; } }
    }

    internal sealed class TaskReminders
    {
        private static readonly TimeSpan MaxCatchUp = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan OverdueCatchUp = TimeSpan.FromHours(2);
        private readonly HashSet<Tuple<string, long, bool>> delivered = new HashSet<Tuple<string, long, bool>>();
        private readonly TaskStore store;
        private DateTime? lastCheck;

        internal TaskReminders(TaskStore store = null)
        {
            this.store = store;
            if (store == null) return;
            foreach (var mark in store.ReadReminderMarks())
                if (mark != null && !String.IsNullOrEmpty(mark.Id) && mark.StartTicks > 0)
                    delivered.Add(Tuple.Create(mark.Id, mark.StartTicks, mark.Overdue));
        }

        // Only suggest an offset for a new event. Work about an event is often
        // a separate deadline, e.g. submitting materials or writing minutes.
        private static readonly Regex EventTitle = new Regex(
            @"会议(?!室)|开个?会|(?<!无需|不能|不要|不必)参会(?=$|[ ,;。.!，；！])|大会|例会|周会|晨会|早会|班会|组会|年会|院务会|校务会|教研会|家长会|支委会|座谈|研讨|报告会|交流会|分享会|宣讲会|动员会|答辩|说明会|启动会|评审会|协调会|讨论会|见面会|推进会|碰头会|汇报会|工作会|进度会|培训|讲座|党课|公开课|研修班|工作坊|论坛");
        private static readonly Regex EventNotice = new Regex(@"(?:会议|讲座|培训)(?:主题|名称|题目|时间|地点)|召开[^，。；,;]{1,50}会");
        private static readonly Regex OtherTask = new Regex(
            @"取消|延期|改期|截止|之前|会前|会后|报名|提交|上交|交付|填报|报送|上传|发送|转发|打印|整理|预约|预订|准备|撰写|起草|制作|材料(?!科学)|资料|纪要|记录表|发言稿|申请表|回执|请假|总结报告");

        internal static bool IsEvent(string title, string notice = null)
        {
            if (String.IsNullOrWhiteSpace(title) || OtherTask.IsMatch(title)) return false;
            return EventTitle.IsMatch(title) || (notice != null && EventNotice.IsMatch(notice));
        }

        internal static int DefaultLead(string title, string notice = null)
        {
            return IsEvent(title, notice) ? 15 : 0;
        }

        internal static int Lead(TaskItem item)
        {
            int value = item.ReminderLeadMinutes;
            return value >= 0 && value <= 1440 ? value : 0;
        }

        internal static string LeadLabel(int minutes)
        {
            return minutes == 0 ? "到点提醒" : "提前 " + minutes + " 分钟提醒";
        }

        private static TimeSpan EndOfPeriod(string title)
        {
            switch (QuickTaskParser.TaskPeriod(title))
            {
                case "早": case "早上": case "上午": return TimeSpan.FromHours(12);
                case "中午": return TimeSpan.FromHours(14);
                case "下午": return TimeSpan.FromHours(18);
                case "傍晚": return TimeSpan.FromHours(20);
                case "晚": case "晚上": return TimeSpan.FromHours(22);
                default: return TimeSpan.FromDays(1) + TimeSpan.FromHours(9);
            }
        }

        // Neither a period boundary nor a follow-up changes the actual deadline.
        internal sealed class Plan
        {
            internal readonly bool Meeting;
            internal readonly DateTime? Start, FollowUp;

            internal Plan(TaskItem item, ReminderOptions options)
            {
                if (!item.DueDate.HasValue || options == ReminderOptions.None) return;
                DateTime day = item.DueDate.Value.Date;
                bool timed = !String.IsNullOrEmpty(item.DueTime);
                TimeSpan clock = TimeSpan.Zero;
                if (timed && (!item.ReminderEnabled ||
                    !TimeSpan.TryParseExact(item.DueTime, @"hh\:mm", CultureInfo.InvariantCulture, out clock))) return;

                Meeting = QuickTaskParser.IsMeetingTask(item);
                if (timed && (options & (Meeting ? ReminderOptions.Meetings : ReminderOptions.Scheduled)) != 0)
                    Start = day.Add(clock);
                if (Meeting || (options & ReminderOptions.Overdue) == 0) return;
                var offset = timed ? clock + TimeSpan.FromMinutes(30) : EndOfPeriod(item.Title);
                if (DateTime.MaxValue - day >= offset) FollowUp = day.Add(offset);
            }

            internal string FollowUpLabel
            {
                get { return FollowUp.HasValue ? FollowUp.Value.ToString("M月d日 HH:mm", CultureInfo.InvariantCulture) + " 未完成时提醒" : ""; }
            }
        }

        internal ReminderBatch Collect(IEnumerable<TaskItem> items, StatusProfile statuses, DateTime now,
            ReminderOptions options = ReminderOptions.All)
        {
            DateTime minute = now.Date.AddMinutes(now.Hour * 60 + now.Minute);
            DateTime from = minute;
            if (lastCheck.HasValue && lastCheck.Value < from) from = lastCheck.Value;
            if (now - from > MaxCatchUp) from = now - MaxCatchUp;
            long followFrom = now.Ticks - OverdueCatchUp.Ticks;
            if (lastCheck.HasValue) followFrom = Math.Max(followFrom, Math.Min(minute.Ticks, lastCheck.Value.Ticks));
            lastCheck = now;

            var due = new ReminderBatch();
            if (options == ReminderOptions.None) return due;
            foreach (TaskItem item in items.SelectMany(root => root.SelfAndDescendants()))
            {
                // At most one day of lead time, and at most the following morning for date-only tasks.
                if (!item.DueDate.HasValue || Math.Abs((item.DueDate.Value.Date - now.Date).Days) > 1) continue;
                var plan = new Plan(item, options);
                if (plan.FollowUp.HasValue && plan.FollowUp.Value <= now)
                {
                    // On waking, show just the outstanding work, not a stale on-time notification too.
                    long check = plan.FollowUp.Value.Ticks;
                    if (check >= followFrom && statuses.DisplayStatus(item).Kind != WorkState.Done &&
                        delivered.Add(Tuple.Create(item.Id, check, true))) due.Overdue.Add(item);
                    continue;
                }

                if (!plan.Start.HasValue) continue;
                DateTime at = plan.Start.Value;
                // Compare ticks so midnight and even a minimum calendar date are safe.
                // A newly added meeting already in its lead window should alert now.
                long alert = at.Ticks - Lead(item) * TimeSpan.TicksPerMinute;
                if (alert > now.Ticks || (at < minute && (plan.Meeting || alert < from.Ticks))
                    || statuses.DisplayStatus(item).Kind == WorkState.Done)
                    continue;

                // Changing the lead or reloading the same appointment is not a new event.
                if (delivered.Add(Tuple.Create(item.Id, at.Ticks, false))) due.Scheduled.Add(item);
            }
            if (due.Count != 0)
            {
                long cutoff = now.Ticks - 2 * TimeSpan.TicksPerDay;
                delivered.RemoveWhere(mark => mark.Item2 < cutoff);
                if (store != null) store.SaveReminderMarks(delivered.Select(mark =>
                    new ReminderMark { Id = mark.Item1, StartTicks = mark.Item2, Overdue = mark.Item3 }).ToList());
            }
            return due;
        }
    }

    [DataContract]
    internal sealed class ReminderMark
    {
        [DataMember] internal string Id;
        [DataMember] internal long StartTicks;
        [DataMember(EmitDefaultValue = false)] internal bool Overdue;
    }

    // Per-board and per-device. Never write delivery records into tasks or cloud snapshots.
    public sealed partial class TaskStore
    {
        private static readonly DataContractJsonSerializer ReminderCodec =
            new DataContractJsonSerializer(typeof(List<ReminderMark>));
        private string ReminderFile { get { return Path.Combine(syncDirectory, "reminders.json"); } }

        internal List<ReminderMark> ReadReminderMarks()
        {
            try { return ReadSyncFile<List<ReminderMark>>(ReminderFile, ReminderCodec) ?? new List<ReminderMark>(); }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            catch (XmlException) { }
            return new List<ReminderMark>();
        }

        internal void SaveReminderMarks(List<ReminderMark> marks)
        {
            // If the local cache is read-only, the current session still deduplicates.
            try { WriteAtomically(ReminderFile, ReminderCodec, marks, "无法保存本机提醒记录。"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
        }
    }
}
