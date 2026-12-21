using System;
using System.IO;

namespace DeskCard
{
    internal static class QuickCaptureTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 21, 9, 10, 0);
        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                Console.Error.WriteLine("FAIL " + name);
                throw new InvalidOperationException(name);
            }
        }

        private static TaskItem Case(string text, DateTime? date, string time, bool warn)
        {
            string warning;
            var result = QuickTaskParser.Parse(text, Now, out warning);
            Check(result.DueDate == date && result.DueTime == time, "date/time: " + text);
            Check(!String.IsNullOrEmpty(warning) == warn, "warning: " + text);
            Check(result.SourceText == text && !String.IsNullOrWhiteSpace(result.Title)
                && result.Title.Length <= 120, "original/title: " + text);
            return result;
        }

        private static void Reject(string input)
        {
            string warning;
            try { QuickTaskParser.Parse(input, Now, out warning); }
            catch (ArgumentException) { return; }
            Check(false, "rejected empty or oversized input");
        }

        [STAThread]
        public static void Main()
        {
            var monday = Now.Date;
            var task = Case("王老师，麻烦您这周五下午三点之前把年度总结整理好发给李老师，比较着急，谢谢！",
                monday.AddDays(4), "15:00", false);
            Check(task.ContactName == "李老师" && task.Priority == Priority.Urgent
                && task.Title == "整理并发送年度总结给李老师", "title, contact and priority");
            var grant = Case("明天下午三点前把项目申报书发给张老师，比较紧急。", monday.AddDays(1), "15:00", false);
            Check(grant.Title == "发送项目申报书" && grant.ContactName == "张老师"
                && grant.Priority == Priority.Urgent, "send document, contact and priority");
            var report = Case("麻烦您在明天 15:30 前把日报发送给王经理，谢谢！", monday.AddDays(1), "15:30", false);
            Check(report.Title == "发送日报" && report.ContactName == "王经理", "polite request with spaces");
            var receipt = Case("请把电子发票转发给小李，不用着急。", null, null, false);
            Check(receipt.Title == "转发电子发票" && receipt.ContactName == "小李" &&
                receipt.Priority == Priority.Normal, "negated priority and forwarding");
            Check(Case("联系张老师，确认周会地点", null, null, false).Title == "联系张老师,确认周会地点",
                "action is not a salutation");
            Check(Case("把合同发给张老师和李老师", null, null, false).Title.Contains("李老师"),
                "preserve additional recipients");
            Check(Case("请你把合同签字后发给王经理", null, null, false).Title == "把合同签字后发给王经理",
                "preserve action before sending");
            Check(Case("明天前往前台取文件", monday.AddDays(1), null, false).Title == "前往前台取文件",
                "do not strip part of verb");
            var plan = Case("整理紧急预案", null, null, false);
            Check(plan.Title == "整理紧急预案" && plan.Priority == Priority.Normal, "preserve subject");
            Check(Case("整理合同，暂时不紧急。", null, null, false).Priority == Priority.Normal,
                "negated priority");
            Case("明早七点一刻取件", monday.AddDays(1), "07:15", false);
            Case("今晚八点半提醒我备份文件", monday, "20:30", false);
            Case("下周一上午十点半开会", monday.AddDays(7), "10:30", false);
            Case("后天 14：05 交表", monday.AddDays(2), "14:05", false);
            Case("明天上午 09:05 去3号楼取快递", monday.AddDays(1), "09:05", false);
            Case("今天下午三点到五点面试", null, null, true);
            Case("周三 9:00 或周四 16:00 见面", null, null, true);
            Case("明天晚上十二点截稿", monday.AddDays(1), null, true);
            Case("明天 16:75 开会", monday.AddDays(1), null, true);
            Case("提交申请，截止 2027年2月29日", null, null, true);
            Case("2028年2月29日下午三点一刻提交", new DateTime(2028, 2, 29), "15:15", false);
            Case("3号会议室讨论三点意见", null, null, false);
            Case("请给我一点时间核对资料", null, null, false);
            Case("2027-01-01 08:00 出发", new DateTime(2027, 1, 1), "08:00", false);
            Case("2027.01.02交稿", new DateTime(2027, 1, 2), null, false);
            Case("半小时后出发", monday, "09:40", false);
            Case("半个小时后接电话", monday, "09:40", false);
            Case("明天下午三点", monday.AddDays(1), "15:00", true);
            Case("明天下班前发给我", monday.AddDays(1), null, true);
            Case("周五开会，周四发材料", null, null, true);
            Case("周五点名", null, null, true);
            Case("2月30日提交", null, null, true);
            Case("今天 25:00 交材料", monday, null, true);
            Case("15:00 校对", null, "15:00", true);
            Case("明天三点见", monday.AddDays(1), "03:00", true);
            Check(Case("不着急，核对清单", null, null, false).Priority == Priority.Normal, "negated urgency");
            Case(new string('字', 200), null, null, true);
            var longTask = Case(new string('字', 118) + "🎯核对", null, null, true);
            Check(longTask.Title == new string('字', 118) + "…", "do not split surrogate pairs");
            Reject("  \t\n");
            Reject(new string('字', QuickTaskParser.MaxLength + 1));
            string note;
            var midnight = QuickTaskParser.Parse("二十分钟后关灯", Now.Date.AddMinutes(1435), out note);
            Check(midnight.DueDate == monday.AddDays(1) && midnight.DueTime == "00:15", "midnight");
            var root = Path.Combine(Path.GetTempPath(), "PinDoPreview-" + Guid.NewGuid().ToString("N"));
            string file = DataLocation.DefaultTaskFile(root);
            Check(file == Path.Combine(root, "PinDo-Preview-Data", "tasks.json"), "isolated storage");
            try
            {
                DataLocation.Prepare(file, null);
                var store = new TaskStore(file, Path.Combine(root, "sync"));
                var list = store.Load();
                list.Add(task);
                list.Add(new TaskItem { Title = "普通任务" });
                store.Save(list);
                var saved = store.Load();
                Check(saved[0].DueTime == task.DueTime && saved[0].ContactName == task.ContactName
                    && saved[0].SourceText == task.SourceText && saved[0].CompletionNote == null, "round trip");
                Check(saved[1].DueTime == null && saved[1].SourceText == null, "ordinary task");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            Console.WriteLine("PASS quick capture parsing, date rollover and isolated task storage");
        }
    }
}
