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

        private static void Expect(string name, ReminderBatch actual, params TaskItem[] expected)
        {
            checks++;
            if (actual.Count == expected.Length && new HashSet<TaskItem>(actual.Scheduled.Concat(actual.Overdue)).SetEquals(expected)) return;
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
            string alert = TaskCardTray.ReminderText(new ReminderBatch { Scheduled = { meeting } });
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
            foreach (var task in tasks) task.Title = "定时交稿";
            Expect("no early alerts", reminders.Collect(tasks, Statuses, Day.AddHours(22)));
            var wake = Day.AddDays(1).AddMinutes(10);
            Expect("resume catches up at most 30 minutes across midnight",
                reminders.Collect(tasks, Statuses, wake, ReminderOptions.Scheduled), cutoff, midnight);
            Expect("no duplicates after wake", reminders.Collect(tasks, Statuses, wake.AddSeconds(1), ReminderOptions.Scheduled));
        }

        private static void MissedTick()
        {
            var reminders = new TaskReminders();
            var missed = Due("13:02");
            var removed = Due("13:01");
            var completed = Due("13:01");
            missed.Title = removed.Title = completed.Title = "交稿";
            Expect("before a brief sleep", reminders.Collect(new[] { missed, removed, completed }, Statuses,
                Day.AddHours(13).AddSeconds(55)));
            completed.State = WorkState.Done;
            var importedPast = Due("12:56");
            importedPast.Title = "交稿";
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

        private static TaskItem Parse(string source)
        {
            string warning;
            return QuickTaskParser.Parse(source, Day.AddDays(-1).AddHours(8), out warning);
        }

        private static void Periods()
        {
            string[] sources = { "明早取快递", "明天上午核对合同", "明天中午取餐", "明天下午整理会议纪要",
                "明天傍晚散步", "明晚读书", "明天提交计划", "明天下午茶订位", "明天上午或下午取快递" };
            int[] hours = { 12, 12, 14, 18, 20, 22, 33, 33, 33 };
            for (int i = 0; i < sources.Length; i++)
            {
                var reminders = new TaskReminders();
                var item = Parse(sources[i]);
                var tasks = new[] { item };
                var at = Day.AddHours(hours[i]);
                Expect("not early: " + sources[i], reminders.Collect(tasks, Statuses, at.AddSeconds(-1)));
                var batch = reminders.Collect(tasks, Statuses, at);
                Check(batch.Count == 1 && batch.Overdue.SingleOrDefault() == item &&
                    item.DueTime == null && !item.ReminderEnabled && item.DueDate == Day, "period: " + sources[i]);
                Expect("only once: " + sources[i], reminders.Collect(tasks, Statuses, at.AddSeconds(30)));
            }
            var pickup = Parse("明早取快递");
            var noon = Day.AddHours(12);
            var board = new[] { pickup };
            var awake = new TaskReminders();
            Expect("start of morning", awake.Collect(board, Statuses, Day.AddHours(7)));
            Expect("wake within two hours", awake.Collect(board, Statuses, noon.AddHours(2)), pickup);
            Expect("no stale follow-up", new TaskReminders().Collect(board, Statuses, noon.AddHours(2).AddSeconds(1)));
            var child = Parse("明早取快递");
            pickup.Steps.Add(child);
            child.StatusId = Statuses.Add("无需处理", "#BBBBBB", WorkState.Done).Id;
            Expect("custom completion and parent rollup", new TaskReminders().Collect(board, Statuses, noon));
            child.StatusId = null;
            child.State = WorkState.Waiting;
            pickup.Expanded = false;
            pickup.DueDate = null;
            Expect("unfinished child on collapsed undated parent", new TaskReminders().Collect(board, Statuses, noon), child);
            child.State = WorkState.Done;
            Expect("completed and undated stay silent", new TaskReminders().Collect(board, Statuses, noon));
            var last = new TaskItem { Title = "汇总", DueDate = DateTime.MaxValue.Date };
            Expect("latest calendar day has no following day", new TaskReminders().Collect(new[]{last}, Statuses, DateTime.MaxValue));
        }

        private static void LevelsAndDeadlines()
        {
            var meeting = Parse("明天下午开会");
            var task = Parse("明天12:45前提交会议材料");
            var late = Parse("明天12:15交稿");
            var tasks = new[] { meeting, task, late };
            var at = Day.AddHours(12).AddMinutes(45);
            for (int bits = 0; bits <= 7; bits++)
            {
                var level = (ReminderOptions)bits;
                var batch = new TaskReminders().Collect(tasks, Statuses, at, level);
                Check(batch.Scheduled.Contains(meeting) == ((bits & 1) != 0) &&
                    batch.Scheduled.Contains(task) == ((bits & 2) != 0) &&
                    batch.Overdue.Contains(late) == ((bits & 4) != 0) && !batch.Scheduled.Contains(late),
                    "independent meeting, timed and overdue levels " + level);
            }
            var reminders = new TaskReminders();
            var both = reminders.Collect(tasks, Statuses, at);
            string text = TaskCardTray.ReminderText(both);
            Check(text.Contains("仍未完成") && text.Contains(meeting.Title) && text.Contains(task.Title)
                && !text.Contains(late.SourceText), "mixed banner distinguishes pending work and omits source");
            Expect("no repeat at meeting start", reminders.Collect(tasks, Statuses, at.AddMinutes(15)));
            Expect("only ordinary work receives a follow-up", reminders.Collect(tasks, Statuses, at.AddMinutes(30)), task);
            Expect("no post-meeting follow-up", reminders.Collect(tasks, Statuses, at.AddMinutes(45)));
            var missed = new TaskReminders();
            missed.Collect(tasks, Statuses, Day.AddHours(8));
            var wake = missed.Collect(tasks, Statuses, at.AddMinutes(30));
            Check(wake.Scheduled.Count == 0 && wake.Overdue.Count == 2 && !wake.Overdue.Contains(meeting),
                "when waking late skip the meeting and collapse missed alerts");
            task.State = WorkState.Done;
            late.ReminderEnabled = false;
            Expect("completed or disabled timed work", new TaskReminders().Collect(tasks, Statuses, at.AddMinutes(30)));
            var talk = new TaskItem { Title = "数字资源与开放教育", SourceText = "讲座题目：数字资源与开放教育",
                ReminderEnabled = true, ReminderLeadMinutes = 15, DueDate = Day, DueTime = "13:00" };
            Expect("recognize a title without an event keyword", new TaskReminders().Collect(new[]{talk},
                Statuses, at, ReminderOptions.Meetings), talk);
            Expect("no late talk reminder", new TaskReminders().Collect(new[]{talk}, Statuses, at.AddMinutes(45)));
            var midnight = Parse("明天23:45完成校对");
            var cross = new TaskReminders();
            Expect("before midnight", cross.Collect(new[]{midnight}, Statuses, Day.AddDays(1).AddMinutes(-15)), midnight);
            Check(cross.Collect(new[]{midnight}, Statuses, Day.AddDays(1).AddMinutes(15)).Overdue.Contains(midnight),
                "next day overdue independent of initial delivery");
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
                var pickup = Parse("明早取快递");
                pickup.CreatedDate = Day.AddDays(-1);
                var noon = Day.AddHours(12);
                store.Save(new List<TaskItem> { pickup });
                string saved = File.ReadAllText(file);
                Expect("persist overdue", new TaskReminders(store).Collect(new[]{pickup}, Statuses, noon), pickup);
                Expect("no replay after restart", new TaskReminders(reopened).Collect(reopened.Load(), Statuses, noon));
                Check(saved == File.ReadAllText(file), "no artificial time or delivery state in synced item");
                pickup.DueDate = Day.AddDays(1);
                Expect("new date re-arms follow-up", new TaskReminders(reopened).Collect(new[]{pickup}, Statuses, noon.AddDays(1)), pickup);
                var layout = new WindowLayout(100, 50, 400, 600);
                store.SaveWindowLayout(layout);
                Check(reopened.LoadWindowLayout().MutedReminders == 0, "legacy layout enables three levels");
                layout.MutedReminders = (int)(ReminderOptions.Scheduled | ReminderOptions.Overdue);
                Check(!layout.Matches(reopened.LoadWindowLayout()), "settings-only change is saved");
                store.SaveWindowLayout(layout);
                Check(reopened.LoadWindowLayout().Matches(layout) && saved == File.ReadAllText(file), "local levels survive restart");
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
            Periods();
            LevelsAndDeadlines();
            SaveAndReload();
            Console.WriteLine("{0}/{1} reminder checks passed", checks - failures, checks);
            return failures == 0 ? 0 : 1;
        }
    }
}
