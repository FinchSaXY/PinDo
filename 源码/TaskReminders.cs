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
    internal sealed class TaskReminders
    {
        private static readonly TimeSpan MaxCatchUp = TimeSpan.FromMinutes(30);
        private readonly HashSet<Tuple<string, long>> delivered = new HashSet<Tuple<string, long>>();
        private readonly TaskStore store;
        private DateTime? lastCheck;

        internal TaskReminders(TaskStore store = null)
        {
            this.store = store;
            if (store == null) return;
            foreach (var mark in store.ReadReminderMarks())
                if (mark != null && !String.IsNullOrEmpty(mark.Id) && mark.StartTicks > 0)
                    delivered.Add(Tuple.Create(mark.Id, mark.StartTicks));
        }

        // Only suggest an offset for a new event. Work about an event is often
        // a separate deadline, e.g. submitting materials or writing minutes.
        private static readonly Regex EventTitle = new Regex(
            @"会议(?!室)|开会|大会|例会|周会|晨会|早会|班会|组会|年会|支委会|座谈|研讨|报告会|交流会|分享会|宣讲会|动员会|答辩|说明会|启动会|评审会|协调会|讨论会|见面会|推进会|碰头会|汇报会|工作会|进度会|培训|讲座|党课|公开课|研修班|工作坊|论坛");
        private static readonly Regex EventNotice = new Regex(@"(?:会议|讲座|培训)(?:主题|名称|题目|时间|地点)|召开[^，。；,;]{1,50}会");
        private static readonly Regex OtherTask = new Regex(
            @"取消|延期|改期|截止|之前|会前|会后|报名|提交|上交|交付|填报|报送|上传|发送|转发|打印|整理|预约|预订|准备|撰写|起草|制作|材料|资料|纪要|记录表|发言稿|申请表|回执|请假|总结报告");

        internal static int DefaultLead(string title, string notice = null)
        {
            if (String.IsNullOrWhiteSpace(title) || OtherTask.IsMatch(title)) return 0;
            return EventTitle.IsMatch(title) || (notice != null && EventNotice.IsMatch(notice)) ? 15 : 0;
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

        internal List<TaskItem> Collect(IEnumerable<TaskItem> items, StatusProfile statuses, DateTime now)
        {
            DateTime minute = now.Date.AddMinutes(now.Hour * 60 + now.Minute);
            DateTime from = minute;
            if (lastCheck.HasValue && lastCheck.Value < from) from = lastCheck.Value;
            if (now - from > MaxCatchUp) from = now - MaxCatchUp;
            lastCheck = now;

            var due = new List<TaskItem>();
            foreach (TaskItem item in items.SelectMany(root => root.SelfAndDescendants()))
            {
                TimeSpan clock;
                if (!item.ReminderEnabled || !item.DueDate.HasValue ||
                    !TimeSpan.TryParseExact(item.DueTime, @"hh\:mm", CultureInfo.InvariantCulture, out clock))
                    continue;

                DateTime at = item.DueDate.Value.Date.Add(clock);
                // Compare ticks so midnight and even a minimum calendar date are safe.
                // A newly added meeting already in its lead window should alert now.
                long alert = at.Ticks - Lead(item) * TimeSpan.TicksPerMinute;
                if (alert > now.Ticks || (alert < from.Ticks && at < minute)
                    || statuses.DisplayStatus(item).Kind == WorkState.Done)
                    continue;

                // Changing the lead or reloading the same appointment is not a new event.
                if (delivered.Add(Tuple.Create(item.Id, at.Ticks))) due.Add(item);
            }
            if (due.Count != 0)
            {
                long cutoff = now.Ticks - 2 * TimeSpan.TicksPerDay;
                delivered.RemoveWhere(mark => mark.Item2 < cutoff);
                if (store != null) store.SaveReminderMarks(delivered.Select(mark =>
                    new ReminderMark { Id = mark.Item1, StartTicks = mark.Item2 }).ToList());
            }
            return due;
        }
    }

    [DataContract]
    internal sealed class ReminderMark
    {
        [DataMember] internal string Id;
        [DataMember] internal long StartTicks;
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
