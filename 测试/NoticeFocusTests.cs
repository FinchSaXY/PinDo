using System;
using System.Globalization;
namespace DeskCard
{
    internal static class NoticeFocusTests
    {
        private static readonly DateTime Now = new DateTime(2026,12,21,9,10,0);
        private static int total, failed;

        static void Expect(string label, string text, string title, string date, string time, string place, int lead)
        {
            total++;
            string warning;
            var task = QuickTaskParser.Parse(text,Now,out warning);
            if (task.SourceText == text && task.Title == title && task.State == WorkState.Doing &&
                (task.Location ?? "") == place && task.DueDate.HasValue &&
                task.DueDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) == date &&
                task.DueTime == time && task.ReminderEnabled == (time != null) && task.ReminderLeadMinutes == lead)
            {
                if (time == null) return;
                var at = task.DueDate.Value.Add(TimeSpan.ParseExact(time,@"hh\:mm",CultureInfo.InvariantCulture));
                var alarms = new TaskReminders();
                var state = new StatusProfile();
                if (alarms.Collect(new[]{task},state,at.AddMinutes(-lead-1)).Count == 0 &&
                    alarms.Collect(new[]{task},state,at.AddMinutes(-lead)).Count == 1 &&
                    alarms.Collect(new[]{task},state,at).Count == 0) return;
            }
            failed++;
            Console.Error.WriteLine("FAIL {0} [{1}] {2} {3} [{4}] lead={5} {6}",label,
                task.Title,task.DueDate,task.DueTime,task.Location,task.ReminderLeadMinutes,warning);
        }

        static void Review(string label, string text)
        {
            total++;
            string warning;
            var task=QuickTaskParser.Parse(text,Now,out warning);
            if (task.SourceText == text && task.State == WorkState.Doing && !task.ReminderEnabled &&
                task.ReminderLeadMinutes == 0 && !String.IsNullOrEmpty(warning)) return;
            Console.Error.WriteLine("FAIL {0} must not schedule unchecked time [{1}] {2}", label, task.Title, warning);
            failed++;
        }

        static void MissingDay()
        {
            total++;
            const string text = "关于召开工作协调会的通知\n时间安排\n1.13:00入场。\n2.13:30正式开会。\n3.15:00结束。\n会议地点：科技楼216室";
            string warning;
            var task = QuickTaskParser.Parse(text,Now,out warning);
            if (task.SourceText == text && task.Title == "工作协调会" && task.Location == "科技楼216室" &&
                !task.DueDate.HasValue && !task.ReminderEnabled && warning.Contains("13:30")) return;
            Console.Error.WriteLine("FAIL missing date [{0}] [{1}] {2}",task.Title,task.Location,warning);
            failed++;
        }

        public static int Main()
        {
            const string title = "2026年网络安全专题培训“数据保护与实践”";
            const string site = "创意中心南楼3层报告厅";
            const string notice = "信息中心各位同事：\n根据学院年度计划，现定于12月30日（周三）14:20开展我校" + title + "。\n" +
                "本次课程将邀请行业专家作专题辅导，安排如下。\n" +
                "一、时间安排\n1.14:05前，各组完成签到、入场\n2.14:20培训正式开始，主持人开场\n3.16:20左右，课程结束\n" +
                "二、地点安排\n" + site + "\n三、学习纪律\n如有特殊情况不能参加，请于12月29日16:00前向主管请假。\n" +
                "四、材料要求\n结束后两天内完成线上测验。";
            Expect("no heading",notice,title,"2026-12-30","14:20",site,15);
            Expect("single line",notice.Replace("\n"," "),title,"2026-12-30","14:20",site,15);
            Expect("stripped newlines",notice.Replace("\n",""),title,"2026-12-30","14:20",site,15);
            Expect("CRLF",notice.Replace("\n","\r\n"),title,"2026-12-30","14:20",site,15);
            Expect("wrapped date",notice.Replace("12月30","12月\n30"),title,"2026-12-30","14:20",site,15);
            Expect("wrapped clock and title",notice.Replace("14:20开展","14:\r\n20开展").Replace("安全专题","安全\n专题"),title,"2026-12-30","14:20",site,15);
            Expect("invisible separators",notice.Replace("定于","定\u200b于").Replace("月30","月\u206030").Replace("14:20","14:\ufeff20"),title,"2026-12-30","14:20",site,15);
            Expect("conditional absence",notice.Replace("如有特殊情况不能参加","因故无法参会者"),title,"2026-12-30","14:20",site,15);
            Expect("attendance only",notice.Replace("如有特殊情况不能参加","请假人员不参加"),title,"2026-12-30","14:20",site,15);
            Expect("agenda with date", "关于召开项目预算协调会的通知\n请于12月22日（周二）参加本次会议。\n" +
                "13:15前签到，13:30正式开会，15:00结束。\n二、会议地点\n行政楼东区215室",
                "项目预算协调会","2026-12-22","13:30","行政楼东区215室",15);
            Expect("separate room", "采购系统操作培训\n请大家准时参加。\n培训日期\n12月28日（星期一）\n" +
                "09:45 入场\n10:00 正式授课\n11:30 结束\n地点\n综合楼南厅",
                "采购系统操作培训","2026-12-28","10:00","综合楼南厅",15);
            Expect("single work instruction", "各位新同事，门禁卡已办好。\n" +
                "请于12月25日上午10点30分到综合服务中心2号窗口领取门禁卡。\n携带本人有效证件，不可代领。",
                "领取门禁卡","2026-12-25","10:30","综合服务中心2号窗口",0);
            Expect("secondary deadline", "关于召开工作协调会的通知\n会议时间：后天10:00，请提前签到。\n请于明天16:00前报名。",
                "工作协调会","2026-12-23","10:00","",15);
            Expect("work", "关于提交季度采购计划的通知\n各位老师请认真核对材料。\n请于12月24日17时30分前提交季度采购计划。\n采购中心将于12月28日上午10点集中审核，无需参会。",
                "提交季度采购计划","2026-12-24","17:30","",0);
            Expect("no invented time","关于报送年末设备清册的通知\n请核查设备编号，统一报送清册。\n截止日期：2026年12月29日\n资产管理部\n2026年12月21日",
                "报送年末设备清册","2026-12-29",null,"",0);
            Expect("estimated start", "关于召开年度工作会议的通知\n各位同事请准时参加。\n时间：明天下午\n地点：综合楼201室",
                "年度工作会议","2026-12-22","13:00","综合楼201室",15);
            Expect("ordinary work with period", "关于提交会议材料的通知\n请认真核对附件，统一使用指定模板。\n请于明天下午提交会议材料。",
                "下午提交会议材料","2026-12-22",null,"",0);
            Expect("event with period", "明天下午开会", "开会","2026-12-22","13:00","",15);
            Expect("named meeting", "明天下午参加院务会", "院务会","2026-12-22","13:00","",15);
            Expect("materials for attendees", "明天下午开会，请带好材料", "开会,请带好材料","2026-12-22","13:00","",15);
            Expect("ordinary deadline", "明天下午三点前交材料", "交材料","2026-12-22","15:00","",0);
            Review("cancel",notice + "\n重要更新：本次培训已取消。");
            Review("deferred",notice + "\n培训延期，具体日期另行通知。");
            Review("do not attend",notice + "\n贵单位无需参加此次培训。");
            Review("direct instruction followed by leave",notice + "\n贵单位无需参加此次培训，无需请假。");
            MissingDay();
            Review("inconsistent weekday",notice.Replace("周三","周四"));
            Review("conflicting start",notice.Replace("14:20培训正式开始","14:00培训正式开始"));
            Review("check-in only","关于召开科研交流会的通知\n各位老师请于明天13:00签到，会议开始时间另行通知。");
            Console.WriteLine("{0}/{1} long notice checks",total-failed,total);
            return failed == 0 ? 0 : 1;
        }
    }
}
