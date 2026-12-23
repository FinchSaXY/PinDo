using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskCard
{
    internal static partial class QuickTaskParser
    {
        internal const int MaxLength = 4096;
        private const string Number = @"(?:[0-9]{1,2}|[一二两三四五六七八九]?十[一二三四五六七八九]?|[零〇]?[零〇一二两三四五六七八九])";
        private const string Year = @"(?:[0-9]{4}|[零〇一二三四五六七八九]{4})";
        // Never read the tail of a longer numeral, e.g. 二十 in 一百二十天后.
        private const string NumberStart = @"(?<![\d零〇一二两三四五六七八九十百千万])";
        // With an explicit month, keep 一号楼 out but accept 一号去取件 and 一号线上开会.
        private const string CalendarUnit = @"(?:日|号(?!楼|线(?![上下])|柜|(?:储物|寄存|快递|更衣)柜|教室|会议室|实验室|车厢|房(?![租贷东])|电池|铺|公路|库(?!存)))";
        private const string OptionalCalendarUnit = @"(?: *" + CalendarUnit + @"|(?! *[日号]))";
        // Require the day marker for Chinese numerals: 三月十点 specifies a clock.
        private const string CalendarDate = NumberStart + @"(?<![.第])(?<!\d:)(?:(?<year>" + Year + @") *年 *)?" +
            @"(?<month>" + Number + @") *月 *(?<day>" + Number + @") *" + CalendarUnit;
        private static readonly Regex Days = new Regex(
            CalendarDate +
            @"|(?<![\d.第])(?<!\d:)(?:(?<year>" + Year + @")[-/年])?(?<month>[0-9]{1,2})[月/-](?<day>[0-9]{1,2})(?!\d| *[页岁杯])" + OptionalCalendarUnit +
            @"|(?<!\d)(?<year>[0-9]{4})\.(?<month>[0-9]{1,2})\.(?<day>[0-9]{1,2})(?!\d)" + OptionalCalendarUnit +
            // A street can precede a house number. Do not block a date ending in 日.
            @"|(?<!\d)(?:(?<monthShift>下|上|本|这)个?月 *)?(?<day>[0-9]{1,2})" +
            @"(?:日|(?<!(?:[路街巷村弄园区]|[大街]道|[0-9零〇一二两三四五六七八九十] *节) *[0-9]{1,2})号" +
            @"(?! *(?:楼|线|门|房(?![租贷东])|窗口|教室|会议室|实验室|厅|桌|站|馆|机|店|座|柜|(?:储物|寄存|快递|更衣)柜|车|电池|球衣|小票|顾客|" +
            @"铺|公路|库(?!存)|" + Number + @"[楼层室座])))" +
            // 补上 / 上星期二 keeps the first 上 in the verb.
            @"|(?:(?<week>下下|(?<!补)上上|上|下|本|这)个?)?(?:周|星期|礼拜)(?<dow>[一二三四五六日天])" +
            // Exclude weekly counts and statistics without suppressing 周一共同 or 周三笔试.
            @"(?!次|份|笔(?!试|记)|(?<=一)共(?!同|享|进)|(?<=日)(?:均(?!可)|报[里中]))" +
            @"|" + NumberStart + @"(?<after>" + Number + @")天后|(?:大后天|后天|明天|今天)(?!出版社)|[今明](?=[早晚])");
        private static readonly Regex NonSchedule = new Regex(
            @"《[^《》]*》|[A-Za-z]\d{4}[-./]\d{1,2}[-./]\d{1,2}[A-Za-z]" +
            // A code may itself look like a date. Stop at the last numeric part.
            @"|(?:编号|代码|卷宗号|档案号|工单号|序列号|型号) *(?:[为是:=] *)?(?:[A-Za-z]{1,8}[-/]?)?\d{1,4}(?:[-/]\d{1,2}){1,2}(?!\d)" +
            @"|(?<!\d)(?<!\d[-./])\d{1,2}[-/]\d{1,2} *(?:英寸|毫米|厘米|螺口|车位|室(?![内外])|[盒瓶箱岁杯]|处(?![理置]))" +
            @"|(?:(?:进度|比分|比例) *(?:卡在|[为是:=])? *\d{1,2}[-/]\d{1,2}" +
            @"|[减降缩调增][到至为](?:原来|原先|原有)的 *\d{1,2}/\d{1,2})(?!\d|[日号]|[-./]\d)");
        private static readonly Regex Times = new Regex(
            // A period word can immediately follow the last digit of a calendar date.
            // Counts like “一点资料” only exclude a bare hour, never “下午一点”.
            @"(?:(?<period>凌晨|早上?|上午|中午|下午|傍晚|晚上?)|(?<!\d)" +
            @"(?! *(?:一点 *(?:资料|材料)|[一二两三四五六七八九十1-9]点 *改进措施))" +
            @"(?!(?<=[带看买吃读加喝留查找做写学拿])一点(?!半|前|后|钟|分|左右|[0-9零〇一二三四五六七八九十])))" +
            @" *(?:(?<approx>大概|大约|约莫) *)?(?<hour>" + Number +
            @")(?::(?<minute>[0-9]{2})(?!\d)|[点时](?!间|候|时间|意见|建议|要求|问题|注意|说明|内容|钟后)" +
            @"(?:(?<part>半|一刻|三刻)|(?<minute>" + Number + @")分|(?<minute>[0-9]{1,2}|[一二三四五]?十[一二三四五六七八九]?|[零〇][一二三四五六七八九])|钟)?)(?<approx>左右|前后)?");
        private static readonly Regex BroadPeriod = new Regex(@"早上|上午|中午|下午(?!茶)|傍晚|晚上|(?<=[今明])[早晚]");
        private static readonly Regex UnclearTime = new Regex(@"下班|周末|月底|稍后|凌晨|待定|(?<!\d)\d{4}([-./])\d{1,2}\1\d{3,4}:");
        private static readonly Regex Relative = new Regex(@"(?<!\d)(半|" + Number + @")(?:个)?(小时|分钟)后");
        private const string NotUrgent = @"不(?:用|要|必|太|算|需要)?(?:着急|紧急|加急|急)|别着急";
        private static readonly Regex Contact = new Regex(
            @"(?:给|通知|联系|交至|找|约|向)\s*([\u4e00-\u9fff]{1,3}?(?:老师|同学|经理|主任|教授|先生|女士|总(?!结|部|表))|[老小][\u4e00-\u9fff])");

        private static readonly Regex SendRequest = new Regex(
            @"^(?:把|将) *([^,;。!?]+?) *(发送|转发|发|提交|寄送|交|寄)给 *([\u4e00-\u9fff]+)$");

        private static readonly Regex NamedMeeting = new Regex(
            @"(?:召开|举行|举办|参加|出席|进行|开个|开一次) *(?<name>[^,;。.!?:、()]{1,48}?(?:会议|会)) *(?=$|[,;。.!(])");
        private static readonly Regex MeetingChange = new Regex(@"取消|推迟|改期|延期|暂缓|延后|截止|最迟|\?");
        private static readonly Regex OtherRequest = new Regex(@"筹备|准备|整理|联系|确认|撰写|起草|提交|报送|报名|发送|携带");

        // Fallback for low-confidence titles. Keep the full task
        // if it concerns preparing for, changing or reporting on the meeting.
        private static string MeetingTitle(string title)
        {
            Match meeting = NamedMeeting.Match(title);
            if (!meeting.Success || meeting.NextMatch().Success || MeetingChange.IsMatch(title)) return title;
            string before = title.Substring(0, meeting.Index);
            string after = title.Substring(meeting.Index + meeting.Length);
            if (Regex.IsMatch(before, @"是否|能否|不再|无需|不能|不要|不必|[勿不前] *$") ||
                OtherRequest.IsMatch(before) || OtherRequest.IsMatch(after))
                return title;
            return meeting.Groups["name"].Value.Trim();
        }

        private static string TaskTitle(string s, string contact, bool removedDate)
        {
            // Strip a salutation, but do not strip an instruction such as “联系张老师，…”.
            string title = Regex.Replace(s, @"^(?!通知|联系|交给|发给|请|给|找|约|问|向)[\u4e00-\u9fff]{1,3}(?:老师|主任|先生|女士|同学|经理|教授)[,: ]+", "");
            title = Regex.Replace(title, @"^(?:您好|你好|麻烦[您你]?|请(?!假|示|款|求)[您你]?|您|帮忙|帮我|记得|提醒我|务必|尽快|[ ,:])+", "");
            if (removedDate)
            {
                title = Regex.Replace(title, @"^(?:在|于)? *(?:之前|以前|前(?!台|往|期|端|沿))[ ,:]*", "");
                title = Regex.Replace(title, @"^的(?=.+)", "");
            }

            char[] end = { '!', '。', ',', '.', ' ', ';' };
            title = Regex.Replace(title.TrimEnd(end), @"(?:谢谢您?|辛苦了)$", "").TrimEnd(end);
            title = Regex.Replace(title, @"[,; ]+(?:比较|非常|有点|特别|暂时|很)?(?:紧急|着急|加急|重要|" + NotUrgent + @")$", "");
            title = Regex.Replace(title, @"^把(.+)整理好发给", "整理并发送$1给");
            // Only collapse a single, explicit recipient stored in the contact field.
            // Additional people, instructions, and unrecognised names stay in the title.
            if (!String.IsNullOrEmpty(contact))
            {
                var send = SendRequest.Match(title);
                if (send.Success && send.Groups[3].Value == contact &&
                    !Regex.IsMatch(send.Groups[1].Value, @"(?:后|好|完|并|再|确认|签字)$"))
                {
                    string action = send.Groups[2].Value;
                    if (action == "发") action = "发送";
                    if (action == "交") action = "提交";
                    return action + send.Groups[1].Value.Trim();
                }
            }
            return title.Trim();
        }

        private static int Num(string s)
        {
            int n;
            if (s == "") return 0;
            if (Int32.TryParse(s, out n)) return n;
            s = s.Replace('两','二').Replace('〇','零');
            n = s.IndexOf('十');
            if (n >= 0) return (n == 0 ? 1 : Num(s.Substring(0,n))) * 10 + Num(s.Substring(n+1));
            n = 0;
            foreach (char c in s) n = n * 10 + "零一二三四五六七八九".IndexOf(c);
            return n;
        }

        private static DateTime? Day(Match d, DateTime today)
        {
            var g = d.Groups;
            if (g["day"].Success)
            {
                int y = g["year"].Success ? Num(g["year"].Value) : today.Year;
                int m = g["month"].Success ? Num(g["month"].Value) : today.Month;
                if (g["monthShift"].Success)
                {
                    string shift = g["monthShift"].Value;
                    DateTime month = today.AddMonths(shift == "下" ? 1 : shift == "上" ? -1 : 0);
                    y = month.Year;
                    m = month.Month;
                }
                int v = Num(g["day"].Value);
                if (y < 1 || m < 1 || m > 12 || v < 1 || v > DateTime.DaysInMonth(y,m)) return null;
                return new DateTime(y,m,v);
            }
            int offset = 0;
            if (g["dow"].Success)
            {
                offset = "一二三四五六日".IndexOf(g["dow"].Value.Replace('天','日')[0]) - ((int)today.DayOfWeek + 6) % 7;
                string week = g["week"].Value;
                if (week == "下下") offset += 14;
                if (week == "上上") offset -= 14;
                if (week == "上") offset -= 7;
                if (week == "下" || (week == "" && offset < 0)) offset += 7;
            }
            else if (g["after"].Success) offset = Num(g["after"].Value);
            else if (d.Value.StartsWith("明")) offset = 1;
            else if (d.Value == "后天") offset = 2;
            else if (d.Value == "大后天") offset = 3;
            return today.AddDays(offset);
        }

        private static readonly Regex MeetingWork = new Regex(
            @"(?:处理|核对|更新|修改|安排|通知|筹划|(?<![研开])发)[^,;。:]{0,8}(?:会议|开会|例会|培训|讲座)" +
            @"|参会名单|(?:会议|培训|讲座)(?:邀请|通知(?! *:)|名单|记录|PPT)", RegexOptions.IgnoreCase);

        private static bool CanEstimateEventTime(string text, string heading)
        {
            // “开会，请带好材料” describes attendance. “提交会议材料” is work.
            string context = heading.Length == 0 ? text : heading + " " + text;
            var note = Regex.Match(context, @"[,;。] *请?(?:携带|带好|带上)");
            if (note.Success) context = context.Substring(0, note.Index);
            if (MeetingWork.IsMatch(context) && !Regex.IsMatch(context, @"参加|出席|召开|举行|举办")) return false;
            return !MeetingChange.IsMatch(context) && !OtherRequest.IsMatch(context) &&
                !Regex.IsMatch(context, @"是否|能否|不再|无需|不能|不要|不必|不参加|不出席|勿参加") &&
                TaskReminders.IsEvent(context, context);
        }

        // Keep offsets into the unmodified title. 明天看《后天》 has one date.
        private static string ScheduleText(string text)
        {
            return NonSchedule.Replace(text, match => new string('_', match.Length));
        }

        // The title carries the selected task's period. Other lines in the source
        // may refer to sign-in, a different activity or an unrelated deadline.
        internal static string TaskPeriod(string title)
        {
            var period = BroadPeriod.Match(ScheduleText(title ?? ""));
            return period.Success && !period.NextMatch().Success ? period.Value : "";
        }

        internal static bool IsMeetingTask(TaskItem task)
        {
            string title = task.Title ?? "";
            if (CanEstimateEventTime(title, "")) return true;
            if (MeetingWork.IsMatch(title) || OtherRequest.IsMatch(title)) return false;
            // A talk may be saved under its topic, e.g. “数字资源与开放教育”.
            return TaskReminders.IsEvent(title, task.SourceText) ||
                (task.ReminderLeadMinutes > 0 && !String.IsNullOrEmpty(task.SourceText) &&
                    Regex.IsMatch(task.SourceText, @"(?:会议|培训|讲座|报告|上课|授课|活动)(?:时间|主题|题目)|(?:召开|举办|举行)[^，。；,;\n]{1,50}(?:会|讲座|培训|工作坊)")) ||
                Regex.IsMatch(title, @"^(?:参加|出席).{0,30}会$");
        }

        private static string KeepPeriod(string title, string period)
        {
            if (period.Length == 0) return title;
            if (period.Length == 1) period += "上";
            return title.Contains(period) ? title : period + title;
        }

        private static int ApproximateHour(string period)
        {
            switch (period)
            {
                case "早": case "早上": return 8;
                case "上午": return 9;
                case "中午": return 12;
                case "下午": return 13;
                case "傍晚": return 18;
                default: return 19; // 晚、晚上
            }
        }

        private static TimeSpan? ReadClock(Match t, out string warning)
        {
            warning = "";
            var g = t.Groups;
            int h = Num(g["hour"].Value);
            string part = g["part"].Value, period = g["period"].Value;
            int m = part == "半" ? 30 : part == "一刻" ? 15 : part == "三刻" ? 45 : Num(g["minute"].Value);
            bool night = period == "晚" || period == "晚上";
            bool morning = period == "上午" || period == "早" || period == "早上" || period == "凌晨";
            if (h > 23 || m > 59)
            {
                warning = "时间无效，请核对";
                return null;
            }
            if ((night && h == 12) || (morning && h > 12))
            {
                warning = "时段和时刻可能有歧义，请确认日期和时间";
                return null;
            }
            if (((period == "下午" || period == "傍晚" || night) && h > 0 && h < 12) ||
                (period == "中午" && h > 0 && h < 6)) h += 12;
            if (period == "凌晨" && h == 12) h = 0;
            if (period == "" && h >= 1 && h < 12 && !t.Value.Contains(":"))
                warning = "请核对是上午还是下午";
            return new TimeSpan(h,m,0);
        }

        // Notices copied from PDFs may contain extra spaces or a redundant weekday.
        // If a stated weekday conflicts with the calendar, leave both dates for review.
        private static string NormalizeNotice(string source, DateTime today)
        {
            string value = Regex.Replace(source, @"(?<=\d) +(?=[年月日点时分:])|(?<=[年月日点时:]) +(?=\d)", "");
            value = Regex.Replace(value, @"(早上|上午|中午|下午|晚上|傍晚) *: *(?=\d)", "$1");
            // Only DDHH:mm has an unambiguous split. Leave DHH:mm / DDH:mm alone.
            value = Regex.Replace(value, @"(?<![\d.第])([0-9]{4}([-./])[0-9]{1,2}\2[0-9]{2})(?=(?:[01][0-9]|2[0-3]):[0-5][0-9](?!\d|:\d))", "$1 ");
            value = Regex.Replace(value, @"((?:周|星期|礼拜)[一二三四五六日天])(?=十[一二]?[点时])", "$1 ");
            value = Regex.Replace(value, @"(?<!\d)(\d{4}) *([./-]) *(\d{1,2}) *\2 *(\d{1,2})(?!\d)", "$1$2$3$2$4");
            value = Regex.Replace(value, @"(?<date>" + CalendarDate + @"|(?:\d{4}[-/])?\d{1,2}[-/]\d{1,2}|\d{4}\.\d{1,2}\.\d{1,2}) *\( *(?:本|这|下)?(?:周|星期)(?<weekday>[一二三四五六日天]) *\)",
                delegate(Match note) {
                    string dateText = note.Groups["date"].Value;
                    var match = Days.Match(dateText);
                    DateTime? day = match.Success ? Day(match, today) : null;
                    int stated = "日一二三四五六".IndexOf(note.Groups["weekday"].Value.Replace('天', '日')[0]);
                    return day.HasValue && (int)day.Value.DayOfWeek == stated ? dateText : note.Value;
                });
            return value;
        }

        private static readonly Regex DateWindow = new Regex(
            @"^(?<action>[^,;。:]{1,40}?)(?:起始|开始|开放)时间 *(?:为|:) *(?<start>[^,;。]{1,40})[,;] *" +
            @"截止时间(?:\([^()]{1,32}\))? *(?:为|:) *(?<end>[^,;。]{1,40})[。.]?$");

        internal static TaskItem Parse(string text, DateTime now, out string warning)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > MaxLength) throw new ArgumentException("text");
            var selected = NoticeFocus.Extract(text, now, out warning);
            return selected ?? ParseSingle(text, now, out warning);
        }

        private static TaskItem ParseSingle(string text, DateTime now, out string warning,
            string heading = "", bool work = false)
        {
            warning = "";
            var item = new TaskItem { SourceText = text, State = WorkState.Doing };
            string s = Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s+", " ").Trim();
            s = NormalizeNotice(s, now.Date);
            var window = DateWindow.Match(s);
            bool explicitDeadline = window.Success && Days.IsMatch(window.Groups["start"].Value) &&
                Days.IsMatch(window.Groups["end"].Value) &&
                !Days.IsMatch(window.Groups["action"].Value) && !Times.IsMatch(window.Groups["action"].Value);
            if (explicitDeadline)
                s = window.Groups["end"].Value + " " + window.Groups["action"].Value;
            if (!Regex.IsMatch(s, NotUrgent))
                item.Priority = Regex.IsMatch(s, "紧急(?!预案|联系|程度)|加急|着急|立刻|马上|务必") ? Priority.Urgent :
                    Regex.IsMatch(s, "(?<!不)重要|尽快|优先") ? Priority.Medium : Priority.Normal;
            var contact = Contact.Match(s);
            if (contact.Success) item.ContactName = contact.Groups[1].Value;
            var fields = NoticeFieldModel.Predict(text);
            string schedule = ScheduleText(s);
            var d = Days.Match(CalendarText(schedule, fields));
            var t = Times.Match(schedule);
            var r = Relative.Match(schedule);
            bool removedDate = false;
            bool overlap = d.Success && t.Success && t.Index < d.Index + d.Length && d.Index < t.Index + t.Length;
            bool many = overlap || d.NextMatch().Success || t.NextMatch().Success || r.NextMatch().Success || (r.Success && (d.Success || t.Success));
            string extractedTitle = "";
            string taskPeriod = "";
            bool estimatedEvent = false;
            Match calendar = d, clockSpan = t;
            if (!explicitDeadline && !overlap && !r.Success)
            {
                var dateField = ReadField(fields, 1, Days, d, now.Date);
                var timeField = ReadField(fields, 2, Times, t, now.Date);
                if (dateField.Success) calendar = dateField;
                if (timeField.Success) clockSpan = timeField;
                bool interval = !d.NextMatch().Success && dateField.Success && StartsInterval(s, t, timeField);
                // A conflicting weekday still allows a title and a location.
                // Never choose a date or reminder from that disagreement.
                bool singleNotice = fields.Spans[1] <= 1 && fields.Spans[2] <= 1 &&
                    !MeetingChange.IsMatch(s) && Regex.IsMatch(s,
                        @"\((?:本|这|下)?(?:星期|周)[一二三四五六日天]\)|(?:周|星期)[一二三四五六日天] *\((?:\d+月)?\d+日\)");
                if (!many || interval || singleNotice)
                {
                    extractedTitle = NoticeTitle(fields, s, item);
                    // A model title can still truncate a code at its date-like part.
                    // Keep the instruction if the protected text would be lost.
                    if (schedule != s && extractedTitle.Length != 0)
                        foreach (Match span in NonSchedule.Matches(s))
                            if (!extractedTitle.Contains(span.Value) && !(item.Location ?? "").Contains(span.Value))
                            {
                                extractedTitle = "";
                                break;
                            }
                    if (interval && extractedTitle.Length != 0) many = false;
                }
            }
            if (many)
            {
                string action;
                if (!overlap && TryNoticeDeadline(s, now, item, out action))
                {
                    extractedTitle = "";
                    item.Location = null;
                    s = action;
                    warning = "通知含多个时间，已选明确的截止时间，请核对。";
                }
                else warning = "有多个时间，请手动确认截止日期和时间";
            }
            else if (r.Success)
            {
                string n = r.Groups[1].Value;
                DateTime due = now.AddMinutes((n == "半" ? 0.5 : Num(n)) * (r.Groups[2].Value == "小时" ? 60 : 1));
                item.DueDate = due.Date;
                item.DueTime = due.ToString("HH:mm", CultureInfo.InvariantCulture);
                s = Relative.Replace(s, "", 1);
            }
            else
            {
                if (d.Success)
                {
                    item.DueDate = Day(calendar, now.Date);
                    if (!item.DueDate.HasValue) warning = "日期无效，请核对";
                }
                TimeSpan? clock = null;
                Match period = BroadPeriod.Match(schedule);
                bool approximateClock = false;
                if (period.Success && (period.NextMatch().Success ||
                    (t.Success && (period.Index < t.Index || period.Index >= t.Index + t.Length))))
                {
                    warning = "时段和时刻不够明确，请手动确认时间";
                }
                else if (t.Success)
                {
                    string clockWarning;
                    clock = ReadClock(clockSpan, out clockWarning);
                    approximateClock = t.Groups["approx"].Success && period.Success;
                    if (warning == "") warning = clockWarning;
                    if (!d.Success && clock.HasValue) warning = "请确认截止日期";
                }
                else if (warning == "")
                {
                    if (UnclearTime.IsMatch(schedule) || (period.Success && (!item.DueDate.HasValue || Regex.IsMatch(schedule, @"\d *:"))))
                        warning = "时间不明确，请核对";
                    else if (period.Success && !work && CanEstimateEventTime(s, heading))
                    {
                        clock = TimeSpan.FromHours(ApproximateHour(period.Value));
                        estimatedEvent = true;
                        t = period;
                    }
                    else if (period.Success)
                    {
                        // Keep a broad period in the instruction, without creating an alarm.
                        // Days removes just the first character of “明早” or “今晚”.
                        taskPeriod = period.Value;
                        if (MeetingWork.IsMatch(s)) extractedTitle = "";
                        if (taskPeriod.Length == 1) s = s.Insert(period.Index + 1, "上");
                    }
                }
                if (clock.HasValue && (!d.Success || item.DueDate.HasValue))
                    item.DueTime = clock.Value.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
                if (warning == "" && item.DueDate.HasValue)
                {
                    removedDate = true;
                    // Remove by original offsets: re-matching could join unrelated numbers.
                    int dateLength = d.Length;
                    if (t.Success && t.Index > d.Index)
                    {
                        // Also remove the separator inserted between a date and a clock.
                        if (t.Index == d.Index + dateLength + 1 && s[t.Index - 1] == ' ') dateLength++;
                        s = s.Remove(t.Index, t.Length);
                    }
                    s = s.Remove(d.Index, dateLength);
                    if (t.Success && t.Index < d.Index) s = s.Remove(t.Index, t.Length);
                    bool past = clock.HasValue ? item.DueDate.Value.Add(clock.Value) < now : item.DueDate.Value < now.Date;
                    if (estimatedEvent || approximateClock)
                        warning = "「" + t.Value.Trim() + "」按 " + item.DueTime + " 估算，" +
                            (past ? "该时间已过，请修改。" : "可修改。");
                    else if (past)
                        warning = clock.HasValue ? "截止时间已过，请核对" : "截止日期已过，请核对";
                }
            }

            string title = TaskTitle(s, item.ContactName, removedDate);
            if (extractedTitle.Length != 0)
                title = extractedTitle;
            else if (removedDate && !explicitDeadline) title = MeetingTitle(title);
            if (String.IsNullOrWhiteSpace(title))
            {
                title = Regex.Replace(text, @"\s+", " ").Trim();
                if (warning == "") warning = "未识别到任务内容，请填写标题";
            }
            if (taskPeriod.Length != 0) title = KeepPeriod(title, taskPeriod);
            if (title.Length > 120)
            {
                title = title.Substring(0, Char.IsHighSurrogate(title[118]) ? 118 : 119) + "…";
                warning += " 标题已缩短，请核对原文。";
            }
            item.Title = title;
            item.ReminderEnabled = item.DueDate.HasValue && !String.IsNullOrEmpty(item.DueTime);
            if (item.ReminderEnabled)
                item.ReminderLeadMinutes = estimatedEvent ? 15 : TaskReminders.DefaultLead(item.Title, extractedTitle == "" ? null : text);
            if (explicitDeadline && String.IsNullOrEmpty(warning))
                warning = "通知含起始和截止时间，已选截止时间，请核对。";
            return item;
        }
    }
}
