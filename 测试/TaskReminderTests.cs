using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeskCard
{
    internal static class TaskReminderTests
    {
        private static readonly DateTime Day = new DateTime(2026, 12, 21);
        private static readonly StatusProfile Statuses = new StatusProfile();
        private static int checks, failures;

        private static TaskItem Due(string time)
        {
            return new TaskItem { Title = "开会", DueDate = Day, DueTime = time, ReminderEnabled = true };
        }

        private static void Expect(string name, List<TaskItem> actual, params TaskItem[] expected)
        {
            checks++;
            if (actual.Count == expected.Length && new HashSet<TaskItem>(actual).SetEquals(expected)) return;
            Console.Error.WriteLine("FAIL " + name + ": got " + actual.Count + ", expected " + expected.Length);
            failures++;
        }

        private static void Check(bool condition, string name)
        {
            checks++;
            if (condition) return;
            Console.Error.WriteLine("FAIL " + name);
            failures++;
        }

        private static void LeadTimes()
        {
            foreach (string title in new[] { "年度协作大会", "2026年岗位技能培训“共绘项目蓝图”", "科研讲座", "工作例会", "开会", "项目评审会" })
                Check(TaskReminders.DefaultLead(title) == 15, "advance reminder: " + title);
            foreach (string title in new[] { null, "", "提交会议材料", "整理会议纪要", "培训报名", "在会议室领资料", "转发讲座通知", "报销差旅费" })
                Check(TaskReminders.DefaultLead(title) == 0, "on-time reminder: " + title);

            var meeting = Due("10:30");
            meeting.Location = "东楼3楼306室";
            meeting.ReminderLeadMinutes = 15;
            var ordinary = Due("10:30");
            var group = new[] { meeting, ordinary };
            var reminders = new TaskReminders();
            var at = Day.AddHours(10).AddMinutes(30);
            Expect("just before lead", reminders.Collect(group, Statuses, at.AddMinutes(-15).AddSeconds(-1)));
            Expect("exact lead", reminders.Collect(group, Statuses, at.AddMinutes(-15)), meeting);
            meeting.ReminderLeadMinutes = 5;
            Expect("changing lead alone cannot notify twice", reminders.Collect(group, Statuses, at.AddMinutes(-5)));
            Expect("old zero-offset meeting still notifies at the event time", reminders.Collect(group, Statuses, at), ordinary);

            var lastMinute = Due("10:30");
            lastMinute.ReminderLeadMinutes = 15;
            Expect("new event inside lead window", new TaskReminders().Collect(new[] { lastMinute }, Statuses, at.AddMinutes(-2)), lastMinute);
            Expect("no past meeting on startup", new TaskReminders().Collect(new[] { lastMinute }, Statuses, at.AddMinutes(1)));
            lastMinute.State = WorkState.Done;
            Expect("completed before lead", new TaskReminders().Collect(new[] { lastMinute }, Statuses, at.AddMinutes(-15)));
            lastMinute.State = WorkState.Doing;
            lastMinute.ReminderEnabled = false;
            Expect("disabled lead", new TaskReminders().Collect(new[] { lastMinute }, Statuses, at.AddMinutes(-15)));

            meeting.DueDate = Day.AddDays(1);
            meeting.DueTime = "00:05";
            meeting.ReminderLeadMinutes = 15;
            var midnight = Day.AddDays(1);
            Expect("prior day", reminders.Collect(group, Statuses, midnight.AddMinutes(-10)), meeting);
            Expect("no second reminder at next-day start", reminders.Collect(group, Statuses, midnight.AddMinutes(5)));
            meeting.Title = new string('长', 115);
            string alert = TaskCardTray.ReminderText(new List<TaskItem> { meeting });
            Check(alert.Contains("00:05") && !alert.Contains("23:50") && alert.Contains(meeting.Location)
                && alert.Length <= 104, "actual start and location remain visible on a long title");

            var extreme = Due("00:05");
            extreme.DueDate = DateTime.MinValue;
            extreme.ReminderLeadMinutes = 15;
            Expect("no underflow on earliest date", new TaskReminders().Collect(new[] { extreme }, Statuses, DateTime.MinValue), extreme);
            extreme.ReminderLeadMinutes = Int32.MaxValue;
            Expect("invalid offsets default to on-time", new TaskReminders().Collect(new[] { extreme }, Statuses, DateTime.MinValue));
        }

        private static void FirstMinuteAndEdits()
        {
            var reminders = new TaskReminders();
            var now = Day.AddHours(13).AddSeconds(25);
            var past = Due("12:59");
            var meeting = Due("13:00");
            var second = Due("13:00");
            var future = Due("13:01");
            var tasks = new[] { past, meeting, second, future };
            Expect("startup only delivers this minute, even with equal titles",
                reminders.Collect(tasks, Statuses, now), meeting, second);
            var reloaded = Due("13:00");
            reloaded.Id = meeting.Id;
            reloaded.Title = "例会";
            tasks[1] = reloaded;
            Expect("same appointment after reload", reminders.Collect(tasks, Statuses, now.AddSeconds(5)));
            reloaded.DueTime = "13:01";
            Expect("changing time re-arms only when due", reminders.Collect(tasks, Statuses, now.AddSeconds(15)));
            Expect("next minute", reminders.Collect(tasks, Statuses, now.AddMinutes(1)), reloaded, future);
            reloaded.DueTime = "13:00";
            Expect("clock rollback does not replay", reminders.Collect(tasks, Statuses, now));
            reloaded.DueDate = Day.AddDays(1);
            Expect("rescheduling to another date", reminders.Collect(tasks, Statuses, now.AddDays(1)), reloaded);
        }

        private static void SleepAndMidnight()
        {
            var reminders = new TaskReminders();
            var tooOld = Due("23:39");
            var cutoff = Due("23:40");
            var midnight = Due("00:00");
            midnight.DueDate = Day.AddDays(1);
            var tasks = new[] { tooOld, cutoff, midnight };
            Expect("no early alerts", reminders.Collect(tasks, Statuses, Day.AddHours(22)));
            var wake = Day.AddDays(1).AddMinutes(10);
            Expect("resume catches up at most 30 minutes across midnight",
                reminders.Collect(tasks, Statuses, wake), cutoff, midnight);
            Expect("no duplicates after wake", reminders.Collect(tasks, Statuses, wake.AddSeconds(1)));
        }

        private static void MissedTick()
        {
            var reminders = new TaskReminders();
            var missed = Due("13:02");
            var removed = Due("13:01");
            var completed = Due("13:01");
            Expect("before a brief sleep", reminders.Collect(new[] { missed, removed, completed }, Statuses,
                Day.AddHours(13).AddSeconds(55)));
            completed.State = WorkState.Done;
            var importedPast = Due("12:56");
            Expect("resume uses live tasks and the last check, not a rolling 30-minute replay",
                reminders.Collect(new[] { missed, importedPast, completed }, Statuses,
                    Day.AddHours(13).AddMinutes(4)), missed);
        }

        private static void Eligibility()
        {
            var reminders = new TaskReminders();
            var disabled = Due("09:00");
            disabled.ReminderEnabled = false;
            var undated = Due("09:00");
            undated.DueDate = null;
            var finished = Due("09:00");
            finished.State = WorkState.Done;
            var custom = Due("09:00");
            custom.StatusId = Statuses.Add("已归档", "#AABBCC", WorkState.Done).Id;
            var completeParent = Due("09:00");
            completeParent.Steps.Add(custom);
            var activeParent = Due("09:00");
            activeParent.State = WorkState.Done;
            activeParent.Expanded = false;
            var waiting = Due("09:00");
            waiting.State = WorkState.Waiting;
            activeParent.Steps.Add(waiting);
            activeParent.Steps.Add(finished);
            var tasks = new[] { disabled, undated, completeParent, activeParent,
                Due(null), Due(""), Due("9:00"), Due("09:60"), Due("24:00"), Due("09:00:00") };
            var now = Day.AddHours(9);
            Expect("opt-in, valid time, custom statuses, rollup and collapsed subtasks",
                reminders.Collect(tasks, Statuses, now), activeParent, waiting);
            disabled.ReminderEnabled = true;
            Expect("enabled within the due minute", reminders.Collect(tasks, Statuses, now.AddSeconds(50)), disabled);
        }

        private static void SaveAndReload()
        {
            string root = Path.Combine(Path.GetTempPath(), "PinDoReminder-" + Guid.NewGuid().ToString("N"));
            try
            {
                string file = DataLocation.DefaultTaskFile(root);
                DataLocation.Prepare(file, null);
                var store = new TaskStore(file, Path.Combine(root, "sync"));
                var a = Due("13:00");
                a.SourceText = "不要在通知里显示这段原文";
                var b = Due("13:00");
                b.Title = "交报告";
                a.Steps.Add(b);
                var silent = Due("13:00");
                silent.ReminderEnabled = false;
                store.Save(new List<TaskItem> { a, silent });
                var loaded = store.Load();
                var due = new TaskReminders().Collect(loaded, Statuses, Day.AddHours(13));
                Expect("save and reload", due, loaded[0], loaded[0].Steps.Single());
                string body = TaskCardTray.ReminderText(due);
                checks++;
                if (!body.Contains("13:00") || !body.Contains(a.Title) || !body.Contains(b.Title)
                    || body.Contains(a.SourceText))
                {
                    Console.Error.WriteLine("FAIL group simultaneous alerts by time/title only");
                    failures++;
                }
                Check(!File.ReadAllText(file).Contains("\"ReminderLeadMinutes\""), "legacy zero lead stays omitted");
                var meeting = Due("14:00");
                meeting.ReminderLeadMinutes = 15;
                meeting.Location = "副楼三层报告厅";
                store.Save(new List<TaskItem> { meeting });
                var board = store.Load();
                string unchanged = File.ReadAllText(file);
                Check(board.Single().ReminderLeadMinutes == 15 && board.Single().DueTime == "14:00", "save advance offset separately");
                var at = Day.AddHours(14);
                Expect("lead reminder issued locally", new TaskReminders(store).Collect(board, Statuses, at.AddMinutes(-15)), board[0]);
                var reopened = new TaskStore(file, Path.Combine(root, "sync"));
                Expect("restart before start does not replay", new TaskReminders(reopened).Collect(reopened.Load(), Statuses, at.AddMinutes(-10)));
                Expect("restart at start does not replay", new TaskReminders(reopened).Collect(reopened.Load(), Statuses, at));
                Check(unchanged == File.ReadAllText(file), "reminder history does not mutate tasks");
                var another = new TaskStore(file, Path.Combine(root, "other"));
                Expect("local history not shared with another device", new TaskReminders(another).Collect(board, Statuses, at.AddMinutes(-5)), board[0]);
                board[0].DueTime = "14:30";
                Expect("rescheduled after restart", new TaskReminders(reopened).Collect(board, Statuses, at.AddMinutes(15)), board[0]);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        public static int Main()
        {
            FirstMinuteAndEdits();
            SleepAndMidnight();
            MissedTick();
            Eligibility();
            LeadTimes();
            SaveAndReload();
            Console.WriteLine("{0}/{1} reminder checks passed", checks - failures, checks);
            return failures == 0 ? 0 : 1;
        }
    }
}
