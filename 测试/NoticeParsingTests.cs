using System;
using System.Globalization;

namespace DeskCard
{
    internal static class NoticeParsingTests
    {
        private static readonly DateTime Monday = new DateTime(2026, 12, 21, 9, 10, 0);
        private static int cases, failures;

        private static void Expect(string text, string date, string clock, bool warn, string title = null, bool? remind = null, DateTime? now = null)
        {
            cases++;
            string warning;
            TaskItem task = QuickTaskParser.Parse(text, now ?? Monday, out warning);
            string day = task.DueDate.HasValue
                ? task.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            if (day == date && task.DueTime == clock && warn == !String.IsNullOrEmpty(warning)
                && task.SourceText == text && (title == null || task.Title == title)
                && (!remind.HasValue || remind.Value == task.ReminderEnabled)) return;
            Console.Error.WriteLine("FAIL {0} -> {1} {2} [{3}] {4} reminder={5}", text, day, task.DueTime, task.Title, warning, task.ReminderEnabled);
            failures++;
        }

        private static void CalendarCase(string text, string date, string clock = null, bool warn = false, string title = null)
        {
            Expect(text, date, clock, warn, title, date != null && clock != null, new DateTime(2026, 12, 23, 10, 0, 0));
        }

        private static void CheckCalendarDates()
        {
            // A missing year means this year, even for dates that have passed.
            CalendarCase("请会务组三月十日换一版海报。", "2026-03-10", warn: true, title: "会务组换一版海报");
            CalendarCase("十一月二十日接待参观团,订十副耳机。", "2026-11-20", warn: true);
            CalendarCase("记得二月二号把闲置桌椅挂二手平台。", "2026-02-02", warn: true);
            CalendarCase("十二月三十一日晚上八点出发", "2026-12-31", "20:00", title: "出发");
            CalendarCase("2028年二月29日交表", "2028-02-29", title: "交表");
            CalendarCase("二〇二七年五月四日交表", "2027-05-04", title: "交表");
            CalendarCase("二零二四年二月二十九日归档", "2024-02-29", warn: true, title: "归档");
            CalendarCase("二〇二七年5月4日（周二）上午九点出发", "2027-05-04", "09:00", title: "出发");
            CalendarCase("2027年三月十号开会", "2027-03-10", title: "开会");
            CalendarCase("12月二十四号取件", "2026-12-24", title: "取件");
            CalendarCase("十二 月 二十四 日（星期四）09:30出发", "2026-12-24", "09:30", title: "出发");
            CalendarCase("十二月二十四日（周五）09:30出发", null, warn: true);
            foreach (string invalid in new[] { "二月三十日", "十三月二十日", "三月零号", "2027年2月二十九日",
                "二〇二七年二月二十九日", "〇〇〇〇年五月四日" })
                CalendarCase(invalid + "交表", null, warn: true);
            CalendarCase("三月十点开会", null, "10:00", true);

            CalendarCase("补上上星期二缺的两张车票。", "2026-12-15", warn: true, title: "补上缺的两张车票");
            CalendarCase("上上星期二开会", "2026-12-08", warn: true, title: "开会");
            CalendarCase("上上个周二开会", "2026-12-08", warn: true, title: "开会");
            CalendarCase("下个周五四点一刻,实验班补测,别跑错楼。", "2027-01-01", "04:15", true);
            CalendarCase("下礼拜六八点,公园西门租双人车。", "2027-01-02", "08:00", true);
            CalendarCase("周四十点半参会", "2026-12-24", "10:30", true);
            CalendarCase("等五天后再把第二版问卷发出去。", "2026-12-28");
            CalendarCase("十五天后登录采购网确认验收。", "2027-01-07");
            CalendarCase("设个提醒,14天后续借教材。", "2027-01-06");
            CalendarCase("30天后关闭这个测试账号。", "2027-01-22");
            CalendarCase("一百二十天后回访", null);

            foreach (string text in new[] { "买5号电池", "乘12号线", "到17号柜取件", "开20号寄存柜", "去8号储物柜拿球拍", "去11号房", "到新民路18号二楼取件",
                "去新民路 18号", "去长江大道18号", "这个周转箱放回车上", "去五月一号楼", "去5月1号楼", "12月5号电池" })
                CalendarCase(text, null, title: text);
            CalendarCase("五月一号去取件", "2026-05-01", warn: true, title: "去取件");
            CalendarCase("五月一号线上开会", "2026-05-01", warn: true, title: "线上开会");
            CalendarCase("12月25号二楼集合", "2026-12-25", title: "二楼集合");
            CalendarCase("12月25号 电池采购", "2026-12-25", title: "电池采购");
            CalendarCase("明天去新民路18号二楼取件", "2026-12-24");
            CalendarCase("25号买5号电池", "2026-12-25", title: "买5号电池");
            CalendarCase("我知道18号八点到机场", "2026-12-18", "08:00", true);
            CalendarCase("新民路25日封路", "2026-12-25", title: "新民路封路");
            CalendarCase("2026-12-3017:00交稿", "2026-12-30", "17:00", title: "交稿");
            CalendarCase("申请截止2026-12-3017:00,系统里点提交。", "2026-12-30", "17:00", title: "申请截止,系统里点提交");
            CalendarCase("2026/12/3017:00交稿", "2026-12-30", "17:00");
            CalendarCase("2026.12.3017:00交稿", "2026-12-30", "17:00");
            // A three-digit run cannot distinguish 3 + 17 from 31 + 7.
            CalendarCase("2026-12-317:00交稿", null, warn: true);
            CalendarCase("2026-12-3025:00交稿", null, warn: true);
            CalendarCase("2026-02-3017:00交稿", null, warn: true);
        }

        private static void CheckNonDateContexts()
        {
            foreach (string text in new[] {
                "备两节5号电池和四节7号的", "洗3号球衣", "核对26号小票", "给8号顾客退款",
                "借《明天会更好》", "电影《后天》已归档", "读《明天上午九点》", "查物料号X2026-07-03Q",
                "每周一次体检", "这周五份记录", "拼图适合2-5岁", "倒1/2杯水", "上传进度9/16",
                "进度卡在4/12", "更新最终比分8-5", "面团减到原来的2/3", "联系明天出版社",
                "存档编号AB-2027-02-05", "核对代码为07-14", "卷宗号为2025/10/13", "编号是09-20-02",
                "查A2-18车位", "搬到08-05室", "绕开21号公路", "清点9号库", "订5/8英寸管", "找3/8螺口配件",
                "采购4-7盒纸巾", "在1/3处做记号", "统计上周日均销量", "本周一共几场", "下周三笔支出", "查本周日报里的数据"
            }) CalendarCase(text, null, title: text);

            // Ignore only the non-date span and preserve it when removing the actual date.
            CalendarCase("明天看《后天》", "2026-12-24", title: "看《后天》");
            CalendarCase("《明天会更好》周五排练", "2026-12-25", title: "《明天会更好》排练");
            CalendarCase("明天上午读《下午三点》", "2026-12-24", title: "上午读《下午三点》");
            cases++;
            if (QuickTaskParser.TaskPeriod("上午读《下午三点》") != "上午")
            {
                failures++;
                Console.Error.WriteLine("FAIL book title changed the follow-up period");
            }
            CalendarCase("每周一开会", "2026-12-28");
            CalendarCase("这周五交五份记录", "2026-12-25", title: "交五份记录");
            CalendarCase("比分8-5,周五录入", "2026-12-25", title: "比分8-5,录入");
            CalendarCase("上传进度9/16,明天继续", "2026-12-24", title: "上传进度9/16,继续");
            CalendarCase("两节7号的明天送", "2026-12-24", title: "两节7号的送");
            CalendarCase("下个月5号房东收租", "2027-01-05", title: "房东收租");
            CalendarCase("把日期改回原来的6/20", "2026-06-20", warn: true);
            CalendarCase("编号AB-2025-07-11周五修复", "2026-12-25", title: "编号AB-2025-07-11修复");
            CalendarCase("周五处理工单编号AB-2025-07-11", "2026-12-25", title: "处理工单编号AB-2025-07-11");
            CalendarCase("代码03-09,12月24日复查", "2026-12-24", title: "代码03-09,复查");
            CalendarCase("这周日报到", "2026-12-27", title: "报到");
            CalendarCase("周一共同整理", "2026-12-28", title: "共同整理");
            CalendarCase("周三笔试", "2026-12-23", title: "笔试");
            CalendarCase("12/25处理", "2026-12-25", title: "处理");
            CalendarCase("12-25室内训练", "2026-12-25", title: "室内训练");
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
            CheckCalendarDates();
            CheckNonDateContexts();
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
