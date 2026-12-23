using System;
using System.Globalization;

namespace DeskCard
{
    internal static class NoticeParsingTests
    {
        private static readonly DateTime Monday = new DateTime(2026, 12, 21, 9, 10, 0);
        private static int cases, failures;

        private static void Expect(string text, string date, string clock, bool warn, string title = null, bool? remind = null)
        {
            cases++;
            string warning;
            TaskItem task = QuickTaskParser.Parse(text, Monday, out warning);
            string day = task.DueDate.HasValue
                ? task.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            if (day == date && task.DueTime == clock && warn == !String.IsNullOrEmpty(warning)
                && task.SourceText == text && (title == null || task.Title == title)
                && (!remind.HasValue || remind.Value == task.ReminderEnabled)) return;
            Console.Error.WriteLine("FAIL {0} -> {1} {2} [{3}] {4} reminder={5}", text, day, task.DueTime, task.Title, warning, task.ReminderEnabled);
            failures++;
        }

        private static void CheckEvent(string source, string title, string place, DateTime start)
        {
            cases++;
            string warning;
            var task = QuickTaskParser.Parse(source, Monday, out warning);
            var tasks = new [] { task };
            var alarms = new TaskReminders();
            var states = new StatusProfile();
            if (warning == "" && task.Title == title && (task.Location ?? "") == place
                && task.SourceText == source && task.State == WorkState.Doing
                && task.DueDate == start.Date && task.DueTime == start.ToString("HH:mm")
                && task.ReminderEnabled && task.ReminderLeadMinutes == 15
                && alarms.Collect(tasks, states, start.AddMinutes(-16)).Count == 0
                && alarms.Collect(tasks, states, start.AddMinutes(-15)).Count == 1
                && alarms.Collect(tasks, states, start).Count == 0) return;
            Console.Error.WriteLine("FAIL event {0} => [{1}] [{2}] {3} {4} lead={5} {6}",
                source, task.Title, task.Location, task.DueDate, task.DueTime, task.ReminderLeadMinutes, warning);
            failures++;
        }

        public static int Main()
        {
            // The optional classifier belongs to the week prefix, never to the title.
            Expect("下个星期四开会", "2026-12-31", null, false, "开会", false);
            Expect("下个周四开会", "2026-12-31", null, false, "开会", false);
            Expect("下个礼拜四下午三点半开会", "2026-12-31", "15:30", false, "开会", true);
            Expect("下下个星期四开会", "2027-01-07", null, false, "开会", false);
            Expect("这个星期四开会", "2026-12-24", null, false, "开会", false);
            Expect("上个星期四开会", "2026-12-17", null, true, "开会", false);
            Expect("下周四开会", "2026-12-31", null, false, "开会", false);
            Expect("周四开会", "2026-12-24", null, false, "开会", false);
            CheckEvent("现定于12月30日（周三）14:20开展我校2026年岗位技能培训“共绘项目蓝图”",
                "2026年岗位技能培训“共绘项目蓝图”", "", new DateTime(2026,12,30,14,20,0));
            CheckEvent("定于2026/12/29上午9点45分，在东楼3楼306室进行年度协作大会",
                "年度协作大会", "东楼3楼306室", new DateTime(2026,12,29,9,45,0));
            CheckEvent("各位同事，明天上午九点半到图书馆三楼报告厅参加科研诚信宣讲会，请大家准时参加。",
                "科研诚信宣讲会", "图书馆三楼报告厅", new DateTime(2026,12,22,9,30,0));
            CheckEvent("讲座题目：数字资源与开放教育 讲座时间：2027年4月9日 14:30-16:00 讲座地点：图文信息中心南楼3楼308室",
                "数字资源与开放教育", "图文信息中心南楼3楼308室", new DateTime(2027,4,9,14,30,0));
            CheckEvent("各位老师：定于明天上午九点在报告厅召开院务会。",
                "院务会", "报告厅", new DateTime(2026,12,22,9,0,0));
            CheckEvent("关于举办全校档案业务专题讲座的通知 时间：12月23日（本周三）14点10分 地点：钟楼第二会议室",
                "全校档案业务专题讲座", "钟楼第二会议室", new DateTime(2026,12,23,14,10,0));
            CheckEvent("定于2026年12月23日下午1:30-3:30在学术厅召开项目研讨会。",
                "项目研讨会","学术厅", new DateTime(2026,12,23,13,30,0));
            CheckEvent("定于2026年12月23日（周三）上午9:30在西华路56-1号联合大厦三楼会议室召开教学研讨会。",
                "教学研讨会","西华路56-1号联合大厦三楼会议室",new DateTime(2026,12,23,9,30,0));
            CheckEvent("学术交流会，时间：2026年12月23日上午：8:30—12:00，地点：信息中心三楼报告厅",
                "学术交流会","信息中心三楼报告厅",new DateTime(2026,12,23,8,30,0));
            Expect("明天上午10:00-09:00在东楼306室召开工作例会", null,null,true,null,false);
            Expect("12月23日（本周四）上午9:00在东楼召开工作例会", null,null,true,null,false);
            Expect("活动主题：数字资源与开放教育 时间：2027年4月9日 14:30-16:00 地点：图文信息中心南楼3楼308室",
                "2027-04-09", "14:30", false, "数字资源与开放教育", true);
            // A numeric date can touch the period word. A meeting venue is not its title.
            Expect("定于2026/12/29上午9点45分，在东楼3楼306室进行年度协作大会",
                "2026-12-29", "09:45", false, "年度协作大会", true);
            Expect("各位同事大家好，定于2026/12/29上午9点45分，在东楼3楼306室进行年度协作大会，讨论有关工作。谢谢！",
                "2026-12-29", "09:45", false, "年度协作大会", true);
            Expect("定于 2026 / 12 / 29 （周二） 上午 9 点 45 分，\r\n在东楼 3 楼 306 室进行 年度协作大会。",
                "2026-12-29", "09:45", false, "年度协作大会", true);
            Expect("明天下午两点半在3号楼201会议室召开项目进度会，请大家准时出席。",
                "2026-12-22", "14:30", false, "项目进度会", true);
            Expect("2026-12-23下午3:05，线上举行学术研讨会", "2026-12-23", "15:05", false, "学术研讨会", true);
            Expect("请于2026.12.23晚上七点一刻参加年终总结会议。", "2026-12-23", "19:15", false, "年终总结会议", true);
            Expect("定于12月23日上午在东楼306室召开年度协作大会，议题另发。",
                "2026-12-23", "09:00", true, "年度协作大会", true);
            Expect("定于2026/12/29在东楼3楼306室召开工作例会。", "2026-12-29", null, false, "工作例会", false);
            Expect("明天上午10点在东楼306室进行材料归档", "2026-12-22", "10:00", false, "材料归档");
            Expect("明天整理召开年度协作大会的资料", "2026-12-22", null, false, "整理召开年度协作大会的资料");
            Expect("请准备明天召开项目会议的发言稿", "2026-12-22", null, false, "准备召开项目会议的发言稿");
            Expect("明天取消召开年度协作大会", "2026-12-22", null, false, "取消召开年度协作大会");
            Expect("明天不参加项目会议", "2026-12-22", null, false, "不参加项目会议");
            Expect("明天开发者大会", "2026-12-22", null, false, "开发者大会");
            Expect("明天召开年度协作大会，会后提交纪要。", "2026-12-22", null, false, "召开年度协作大会,会后提交纪要");
            Expect("明天召开年度协作大会，参加座谈会。", "2026-12-22", null, false, "召开年度协作大会,参加座谈会");
            Expect("明天上午10点到东楼3楼306室领取会议材料", "2026-12-22", "10:00", false, "领取会议材料");
            string warning;
            var conflict = QuickTaskParser.Parse("请于12月23日（周五）下午两点到南楼305室参加教学研讨会", Monday, out warning);
            cases++;
            if (conflict.Title != "教学研讨会" || conflict.Location != "南楼305室" || warning == "" ||
                conflict.ReminderEnabled || conflict.DueDate.HasValue || conflict.DueTime != null)
            {
                failures++;
                Console.Error.WriteLine("FAIL conflicting weekday keeps only unambiguous fields");
            }
            var pickup = QuickTaskParser.Parse("明天上午10点到东楼3楼306室领取会议材料", Monday, out warning);
            cases++;
            if (pickup.Location != "东楼3楼306室" || pickup.ReminderLeadMinutes != 0 || !pickup.ReminderEnabled)
            {
                failures++;
                Console.Error.WriteLine("FAIL pickup keeps location and reminds at time");
            }
            Expect("明天上午10点参加线上工作会议（腾讯会议）", "2026-12-22", "10:00", false, "线上工作会议");
            Expect("明天上午10点参加线上工作会议（已取消）", "2026-12-22", "10:00", false, "参加线上工作会议(已取消)");
            Expect("明天上午10点召开工作例会，下午三点举行专题研讨会", null, null, true, null, false);
            Expect("定于2026/12/25上午10点30分召开项目会议，请于2026/12/24下午4点15分前提交报名表。",
                "2026-12-24", "16:15", true, "提交报名表", true);
            Expect("请于2026/12/22下午3点20分前提交申请", "2026-12-22", "15:20", false, "提交申请", true);
            Expect("定于2026/12/22（周五）上午10点30分召开项目会议", null, null, true, null, false);
            // Only events get a clock from a broad period. Keep the period visible for ordinary work.
            Expect("明天下午开会", "2026-12-22", "13:00", true, "开会", true);
            Expect("明天下午开个会", "2026-12-22", "13:00", true, "开个会", true);
            Expect("明天下午参会", "2026-12-22", "13:00", true, "参会", true);
            CheckEvent("明天下午三点开个会", "开个会", "", Monday.Date.AddDays(1).AddHours(15));
            Expect("明天上午收集参会名单", "2026-12-22", null, false, "上午收集参会名单", false);
            Expect("会议通知：明天下午开会", "2026-12-22", "13:00", true, null, true);
            Expect("明天下午研发例会", "2026-12-22", "13:00", true, "研发例会", true);
            Expect("明天 上午 核对合同", "2026-12-22", null, false, "上午 核对合同", false);
            Expect("后天中午聚餐", "2026-12-23", null, false, "中午聚餐", false);
            Expect("周五晚上值班", "2026-12-25", null, false, "晚上值班", false);
            Expect("明早取快递", "2026-12-22", null, false, "早上取快递", false);
            Expect("今晚读书", "2026-12-21", null, false, "晚上读书", false);
            Expect("明天下午交材料", "2026-12-22", null, false, "下午交材料", false);
            Expect("明天下午提交会议材料", "2026-12-22", null, false, "下午提交会议材料", false);
            Expect("明天下午整理会议纪要", "2026-12-22", null, false, "下午整理会议纪要", false);
            Expect("明天下午准备开会", "2026-12-22", null, false, "下午准备开会", false);
            Expect("明天下午确认会议时间", "2026-12-22", null, false, "下午确认会议时间", false);
            Expect("明天下午安排会议", "2026-12-22", null, false, "下午安排会议", false);
            Expect("明天上午收集院务会参会名单", "2026-12-22", null, false, "上午收集院务会参会名单", false);
            Expect("明天下午参加材料科学讲座", "2026-12-22", "13:00", true, "参加材料科学讲座", true);
            Expect("明天下午处理会议通知", "2026-12-22", null, false, "下午处理会议通知", false);
            Expect("明天下午给张老师发会议邀请", "2026-12-22", null, false, "下午给张老师发会议邀请", false);
            Expect("明天上午参加讲座", "2026-12-22", "09:00", true, "参加讲座", true);
            Expect("明天带一点水果", "2026-12-22", null, false, "带一点水果", false);
            Expect("明天下午一点半交资料", "2026-12-22", "13:30", false, "交资料", true);
            Expect("明天下午三点前交材料", "2026-12-22", "15:00", false, "交材料", true);
            Expect("半小时后交材料", "2026-12-21", "09:40", false, "交材料", true);
            Expect("明天查一点资料", "2026-12-22", null, false, "查一点资料", false);
            Expect("明天补充一点材料", "2026-12-22", null, false, "补充一点材料", false);
            Expect("明天整理三点改进措施", "2026-12-22", null, false, "整理三点改进措施", false);
            Expect("明天下午一点材料截止", "2026-12-22", "13:00", false, "材料截止", true);
            Expect("明天下午三点开会", "2026-12-22", "15:00", false, "开会");
            Expect("明天下午大概三点开会", "2026-12-22", "15:00", true, "开会");
            Expect("明天下午三点左右开会", "2026-12-22", "15:00", true, "开会");
            Expect("明天下午两三点开会", "2026-12-22", null, true);
            Expect("明天下午 15:3 开会", "2026-12-22", null, true);
            Expect("明天下午确认15:00的会议", "2026-12-22", null, true);
            Expect("明天下午 3 点 30 分开会", "2026-12-22", "15:30", false, "开会");
            Expect("明天下午 3 点一起出发", "2026-12-22", "15:00", false, "一起出发");
            Expect("明天傍晚散步", "2026-12-22", null, false, "傍晚散步", false);
            Expect("今天早上取快递", "2026-12-21", null, false, "早上取快递", false);
            Expect("明天下午的例会", "2026-12-22", "13:00", true, "例会");
            Expect("明天下午三点或上午开会", "2026-12-22", null, true);
            Expect("明天下午三点半开会", "2026-12-22", "15:30", false, "开会");
            Expect("明天下午三点十分开会", "2026-12-22", "15:10", false, "开会");
            Expect("明天下午三点十五开会", "2026-12-22", "15:15", false, "开会");
            Expect("明天上午10点整理两点建议", "2026-12-22", "10:00", false, "整理两点建议");
            Expect("明天上午10点提交", "2026-12-22", "10:00", false, "提交");
            Expect("明天开会", "2026-12-22", null, false, "开会");
            Expect("下午开会", null, null, true);
            Expect("明天上午或下午开会", "2026-12-22", null, true);
            Expect("明天下午下班前提交", "2026-12-22", null, true);
            Expect("明天下午茶订位", "2026-12-22", null, false, "下午茶订位");
            Expect("明天晚上十二点交稿", "2026-12-22", null, true);
            Expect("明天下午 25:00 开会", "2026-12-22", null, true);

            // Do not swallow the first word after a clock or turn a count into a clock.
            Expect("明天下午三点一起开会", "2026-12-22", "15:00", false, "一起开会");
            Expect("明天下午三点一刻出发", "2026-12-22", "15:15", false, "出发");
            Expect("明天下午三点零五分出发", "2026-12-22", "15:05", false, "出发");
            Expect("明天整理三点内容", "2026-12-22", null, false, "整理三点内容");
            Expect("今天核对12-24页", "2026-12-21", null, false, "核对12-24页");
            Expect("下月25号交材料", "2027-01-25", null, false, "交材料");
            Expect("下个月 5 日寄合同", "2027-01-05", null, false, "寄合同");
            Expect("上月31日交稿", null, null, true);
            Expect("上周五开会", "2026-12-18", null, true);

            // A parenthesized weekday must agree with the adjacent calendar date.
            Expect("请于12月24日（周四）17:00前提交报名表", "2026-12-24", "17:00", false, "提交报名表");
            Expect("请于12月24日（周五）17:00前提交报名表", null, null, true);

            // A single explicit deadline wins over the event date. Keep the raw message for review.
            Expect("周五上午九点开会，请于周四下午五点前提交报名表。", "2026-12-24", "17:00", true, "提交报名表");
            Expect("请在明天 12:00 之前交回执，周五 9:00 召开年会。", "2026-12-22", "12:00", true, "交回执");
            Expect("会议时间：12月28日 9:00\r\n报名截止时间：12月24日（星期四）17:00", "2026-12-24", "17:00", true);
            Expect("申报截止日期为2026年12月23日，答辩时间为12月30日14:00。", "2026-12-23", null, true);
            Expect("周五举办讲座，报名截至周三 16:00。", "2026-12-23", "16:00", true);
            Expect("周五举办讲座，报名周四17:00截止。", "2026-12-24", "17:00", true);

            // Never guess between deadlines, reuse an unrelated time or take a range's start.
            Expect("周五开会，周四交材料", null, null, true);
            Expect("周四前提交初稿，周五前提交终稿", null, null, true);
            Expect("校内截止：周三12:00；系统截止：周四17:00", null, null, true);
            Expect("会议周五，报名截止：周三或周四", null, null, true);
            Expect("会议周五，报名截止：周四 15:00 至 17:00", null, null, true);
            Expect("会议周五，报名截止：周四 25:00", null, null, true);
            Expect("会议周五，报名截止：12月24日（周五）17:00", null, null, true);
            Console.WriteLine("{0}/{1} notice parsing cases passed", cases - failures, cases);
            return failures == 0 ? 0 : 1;
        }
    }
}
