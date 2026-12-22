using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskCard
{
    internal static partial class QuickTaskParser
    {
        // Select one primary instruction before running the field model. The
        // original text is retained literally, including its line breaks.
        private static class NoticeFocus
        {
            private static readonly Regex Header = new Regex(
                @"^(?:【[^】\n]{1,18}】 *)?关于 *(?:组织开展|组织举办|组织召开|举办|召开|开展|举行|组织)? *([^。;\n]{3,90}?)的通知");
            private static readonly Regex Subject = new Regex(
                @"^(?:会议|培训|活动|报告|讲座)?(?:名称|主题|题目|标题) *: *([^,;。\n]{2,80}?)(?= +(?:会议|培训|活动|报告|讲座)?(?:时间|日期|地点) *:|[,;。]|$)");
            private static readonly Regex Place = new Regex(
                @"(?:^|[,\s])(?:(?:会议|开会|活动|培训|上课|讲座|授课|举办|报告|参会|答辩|论坛|研讨|集合)?(?:地点|会场|地址)|(?:另设)?[主分]会场(?=[ :在]))(?:安排)? *(?:[:为]|在|设在)? *");
            private static readonly Regex PlaceNoise = new Regex(
                @"待定|另行|另见|待通知|详见|根据|\?|请|签到|入场|联系人|密码|会议号|https?://|不得|要求|参加|如下|^(?:\d+\.|[一二三四五六七八九]、)");
            private static readonly Regex Change = new Regex(
                @"取消|推迟|改期|延期|暂缓|延后|不再举办|暂停|变更|改为|调整为|是否|能否|\?");
            private static readonly Regex Excused = new Regex(@"(?:无需|不必|不要|请勿|不)(?:参加|出席|参会|到场)");
            private static readonly Regex AbsenceRule = new Regex(
                @"(?:请假(?:的)?(?:人员|者|师生|老师|员工|学员|党员)|如果|如|若|因故|因事) *" + Excused);
            private static readonly Regex Side = new Regex(
                @"签到|报到|入场|散会|离场|结束|茶歇|午餐|咨询|值班时间|办公时间|联系方式|交通|乘车|退场|闭幕|请假");
            private static readonly Regex Start = new Regex(
                @"开始|开场|开幕|开课|开讲|开会|正式授课|正式上课|(?:培训|报告|讲座|会议|上课|活动)时间|定于|举行|举办|召开|开展|参加|出席");
            private static readonly Regex Work = new Regex(
                @"提交|报送|交回|上交|反馈|填写|填报|上报|上传|发送|递交|报备|收集|申请|报名|申报|汇总|交付|领取|缴纳|完成|登记|报销|回执");
            private static readonly Regex Deadline = new Regex(@"截至|截止|最迟|之前|以前|前(?:[ ,]|(?=[\u4e00-\u9fff])|$)");
            private static readonly Regex TimeHeader = new Regex(
                @"^(?:(?:会议|活动|培训|讲座|报告|上课|授课|举办|参会|开始|报名|提交|报送|材料报送)?(?:截[止至])?(?:时间|日期)(?:安排)?|截[止至]) *[:为]? *");
            private static readonly Regex MainClause = new Regex(
                @"(?:^|[, :])((?:现|兹)?定于|将于|拟于|决定于|请(?:各单位|大家|各部门)?(?:务必)?于)");
            private static readonly Regex Section = new Regex(
                @"(?:[一二三四五六七八九十]{1,3}、|\([一二三四五六七八九十]\)) *(?=[\u4e00-\u9fff])");
            private static readonly Regex ListItem = new Regex(
                @"(?<![0-9.])(?:[1-9][.、]|\([1-9]\)) *(?=(?:上午|下午|晚上)?\d{1,2}[:点时])");
            private static readonly Regex Clauses = new Regex(
                @"[;。!\n\u2028\u2029]+|,(?= *(?:上午|中午|下午|晚上)?[0-9]{1,2}[:时点])");
            private static readonly Regex Invitation = new Regex(
                @"(?:定于|将于|拟于)[^;。!?]{4,180}(?=[;。!?]|$)");

            // A visual line break inside an invitation may split a date, clock
            // or event name. Keep real agenda lines and separate events apart.
            private static string RejoinInvitation(string text)
            {
                if (!text.Contains("\n")) return text;
                return Invitation.Replace(text, delegate(Match match)
                {
                    string raw = match.Value;
                    if (!raw.Contains("\n") || Section.IsMatch(raw) || Place.IsMatch(raw) ||
                        Side.IsMatch(raw) || ListItem.IsMatch(raw)) return raw;
                    string one = Regex.Replace(raw, @" *\n+ *", "");
                    var clock = Times.Match(one);
                    return Days.IsMatch(one) && clock.Success && !clock.NextMatch().Success ? one : raw;
                });
            }

            private sealed class Candidate
            {
                internal readonly string Text, DateText;
                internal readonly TimeSpan? Clock;
                internal readonly bool Starts, Action;
                internal readonly int Score;

                internal Candidate(string text, string day, TimeSpan? clock, bool starts, bool action, bool primary)
                {
                    Text = text;
                    DateText = day;
                    Clock = clock;
                    Starts = starts;
                    Action = action;
                    int rank = Math.Max(-400,Math.Min(400,NoticeSentenceModel.Score(text)));
                    Score = rank + (primary ? 1800 : 0) + (clock.HasValue ? 1100 : 0) + (day.Length > 0 ? 230 : 0);
                }
            }

            private static string Venue(string text)
            {
                int end = text.IndexOfAny(new [] {',',';','。','!'});
                var place = (end < 0 ? text : text.Substring(0,end)).Trim();
                place = Regex.Replace(place, @"^(?:设在|位于|在) *", "");
                place = Regex.Replace(place, @"[ (]*(?:请|要求|参会人员|联系人|联系电话|备注|注意事项).*", "").Trim();
                return place.Length < 2 || place.Length > 80 || PlaceNoise.IsMatch(place) ||
                    Times.IsMatch(place) || DateInVenue.IsMatch(place) ? "" : place;
            }

            private static string SubjectName(string heading, string title, bool action)
            {
                if (heading.Length == 0) return title;
                if (!action && title.Length >= 5 && heading.EndsWith(title,StringComparison.Ordinal) &&
                    Regex.IsMatch(title, @"年|培训|讲座|大会|会议|工作坊|论坛")) return title;
                return heading;
            }

            private static string Scope(Candidate best, string commonDay, string commonPeriod, bool heading)
            {
                string text = best.Text;
                if (best.DateText.Length == 0)
                {
                    var first = Times.Match(text);
                    if (commonPeriod.Length != 0 && first.Success && !first.Groups["period"].Success)
                        text = text.Insert(first.Index,commonPeriod);
                    text = commonDay + " " + text;
                }
                if (heading && best.Clock.HasValue)
                {
                    // A standalone time label may contain a single class interval.
                    var first = Times.Match(text);
                    if (first.Success && StartsInterval(text,first,first))
                    {
                        var last = first.NextMatch();
                        text = text.Remove(first.Index + first.Length, last.Index + last.Length - first.Index - first.Length);
                    }
                }
                return text;
            }

            private static bool Conflicting(Candidate best, List<Candidate> choices, bool manyDays, bool namedEvent)
            {
                if ((best.DateText.Length == 0 && manyDays) || (best.Action && namedEvent)) return true;
                foreach (var other in choices)
                {
                    if (other == best || other.Action != best.Action) continue;
                    if (other.DateText != "" && best.DateText != "" && other.DateText != best.DateText &&
                        (other.Starts || other.Action || namedEvent)) return true;
                    if (other.Clock.HasValue && best.Clock.HasValue && other.Clock != best.Clock &&
                        ((other.Starts && best.Starts) || other.Action || other.Score >= best.Score - 350)) return true;
                }
                return false;
            }

            internal static TaskItem Extract(string source, DateTime now, out string warning)
            {
                warning = "";
                if (source.Length < 36 || (source.IndexOf('\n') < 0 && source.IndexOf('\r') < 0 &&
                    !(source.Length >= 70 && (source.Contains("通知") || source.Contains("。") || Section.IsMatch(source)))))
                    return null;
                string text = Regex.Replace(source.Normalize(NormalizationForm.FormKC),@"[\u200b\u2060\ufeff\u00ad]","");
                text = Regex.Replace(text,@"[\r\n\u0085\u2028\u2029]+","\n");
                text = RejoinInvitation(Regex.Replace(text,@"[\p{Zs}\t]+"," ").Trim());
                string heading = "";
                var header = Header.Match(text);
                if (header.Success)
                {
                    heading = header.Groups[1].Value.Trim();
                    text = text.Substring(header.Length);
                }
                else
                {
                    string first = text.Split(new [] {'\n'},2)[0].Trim();
                    if (first.Length >= 4 && first.Length <= 48 && !Regex.IsMatch(first,@"[,:。!?]") &&
                        TaskReminders.DefaultLead(first) == 15 && !Days.IsMatch(first) && !Times.IsMatch(first))
                        heading = first;
                }
                bool changed = Change.IsMatch(text) || Change.IsMatch(heading);
                text = ListItem.Replace(Section.Replace(text,"\n"),"\n");
                string[] parts = Clauses.Split(text);
                if (parts.Length < 2 && heading.Length == 0) return null;
                var lines = new List<string>();
                string location = "";
                bool severalPlaces = false, nextPlace = false;
                foreach (string part in parts)
                {
                    string line = Regex.Replace(part.Trim(),@"^(?:\([0-9]{1,2}\)|[0-9]{1,2}[、.](?!\d{4})) *","");
                    if (line == "") continue;
                    var subject = Subject.Match(line);
                    if (subject.Success && heading == "") heading = subject.Groups[1].Value.Trim();
                    var label = Place.Match(line);
                    if (label.Success || nextPlace)
                    {
                        string value = label.Success ? line.Substring(label.Index + label.Length).Trim() : line;
                        nextPlace = value.Length == 0;
                        string venue = Venue(value);
                        if (venue.Length != 0)
                        {
                            if (location != "" && venue != location) severalPlaces = true;
                            location = venue;
                        }
                        if (label.Success) line = line.Substring(0,label.Index).Trim();
                        else if (venue != "") continue;
                    }
                    if (line.Length != 0) lines.Add(line);
                }

                bool action = Work.IsMatch(heading);
                bool isEvent = !action && (TaskReminders.DefaultLead(heading) == 15 || Start.IsMatch(text));
                if (!action && Excused.IsMatch(AbsenceRule.Replace(text,""))) changed = true;
                var choices = new List<Candidate>();
                string commonDay = "", commonPeriod = "";
                bool manyDays = false, secondary = false;
                foreach (string raw in lines)
                {
                    string line = raw;
                    if (action && Excused.IsMatch(line) && !Deadline.IsMatch(line)) continue;
                    var main = MainClause.Match(line);
                    if (main.Success && main.Groups[1].Index > 0 && !Days.IsMatch(line.Substring(0,main.Groups[1].Index)))
                        line = line.Substring(main.Groups[1].Index);
                    // "14:00开会，请提前签到" announces one start, not a sign-in time.
                    int comma = line.IndexOf(',');
                    if (comma > 0 && Side.IsMatch(line.Substring(comma+1)) &&
                        Times.IsMatch(line.Substring(0,comma)) && !Times.IsMatch(line.Substring(comma+1)))
                        line = line.Substring(0,comma).Trim();

                    string normal = NormalizeNotice(line,now.Date);
                    var d = Days.Match(normal);
                    var t = Times.Match(normal);
                    if (!d.Success && !t.Success) continue;
                    bool work = Work.IsMatch(line) || Deadline.IsMatch(line);
                    bool start = Start.IsMatch(line) || TaskReminders.DefaultLead(line) == 15;
                    if (Side.IsMatch(line) && (!start || Regex.IsMatch(line,@"结束|签到|入场|报到|请假")))
                    {
                        secondary = true;
                        continue;
                    }
                    if (d.Success && !work)
                    {
                        if (d.NextMatch().Success || (commonDay != "" && commonDay != d.Value)) manyDays = true;
                        commonDay = d.Value;
                        var period = BroadPeriod.Match(normal);
                        if (!t.Success && period.Success)
                        {
                            if (commonPeriod != "" && commonPeriod != period.Value) manyDays = true;
                            commonPeriod = period.Value;
                        }
                    }
                    bool primary = action ? work : isEvent ? !work && (start || TimeHeader.IsMatch(line)) : work || start;
                    string ignored;
                    var time = t.Success ? ReadClock(t,out ignored) : null;
                    choices.Add(new Candidate(line,d.Value,time,start,work,primary));
                }

                if (choices.Count == 0)
                {
                    if ((!secondary || !isEvent || heading == "") && !changed) return null;
                    string ignored;
                    var empty = ParseSingle(heading != "" ? heading : source,now,out ignored);
                    empty.SourceText = source;
                    if (heading != "") empty.Title = heading;
                    empty.Location = severalPlaces || location.Length == 0 ? null : location;
                    warning = changed ? "通知可能已变更，请核对后再设置提醒。" : "未找到明确的开始时间，请核对日程。";
                    ClearSchedule(empty);
                    return empty;
                }
                if (heading == "" && !secondary && location == "" && !changed)
                {
                    // A pair of bare labels (meeting time + sign-up deadline)
                    // contains no event name. Preserve the explicit deadline.
                    if (choices.TrueForAll(c => TimeHeader.IsMatch(c.Text))) return null;
                    if (choices.Count == 1)
                    {
                        var only = choices[0];
                        if ((!only.Action && !only.Starts) || only.Text.EndsWith(",", StringComparison.Ordinal))
                            return null;
                    }
                }

                Candidate best = choices[0];
                foreach (var c in choices) if (c.Score > best.Score) best = c;
                // Repeating the same start in an agenda is common. Preserve
                // the announcement's date and name rather than "正式开始".
                if (best.Clock.HasValue && best.DateText == "")
                    foreach (var c in choices)
                        if (c.DateText != "" && c.Clock == best.Clock && c.Action == best.Action && c.Starts)
                        {
                            best = c;
                            break;
                        }
                bool conflict = Conflicting(best,choices,manyDays,isEvent && heading != "");
                if (best.DateText == "" && best.Action && commonDay != "") conflict = true;
                string scope = Scope(best, best.Action ? "" : commonDay,commonPeriod,heading != "").Trim();
                // Normalizing a 4096-character source may expand compatibility
                // characters. Fall back rather than parsing an overlong fragment.
                if (scope.Length == 0 || scope.Length > MaxLength) return null;
                // A separate heading can be the only evidence that “时间：明天下午” is a meeting.
                var selected = ParseSingle(scope,now,out warning,heading,action || best.Action);
                selected.SourceText = source;
                string inline = selected.Location ?? "";
                if (inline == selected.Title) inline = "";
                selected.Title = SubjectName(heading,selected.Title,best.Action);
                if (heading.Length != 0 && selected.DueDate.HasValue && selected.DueTime == null && warning == "")
                    selected.Title = KeepPeriod(selected.Title, BroadPeriod.Match(scope).Value);
                if (heading.Length > 0 && warning == "未识别到任务内容，请填写标题") warning = "";
                if (location == "") location = inline;
                else if (inline != "" && !location.Contains(inline) && !inline.Contains(location)) severalPlaces = true;
                selected.Location = location == "" || severalPlaces ? null : location;
                if (changed || conflict)
                {
                    ClearSchedule(selected);
                    warning = changed ? "通知可能已变更，请核对后再设置提醒。" : "有多个活动或开始时间，请核对后再设置提醒。";
                }
                else if (!selected.DueDate.HasValue)
                {
                    if (selected.DueTime != null) warning = "请补充活动日期，开始时间为 " + selected.DueTime + "。";
                    ClearSchedule(selected);
                }
                else if (selected.ReminderEnabled)
                {
                    bool meeting = !best.Action && (isEvent || best.Starts);
                    selected.ReminderLeadMinutes = meeting ? 15 : TaskReminders.DefaultLead(selected.Title);
                }
                if (severalPlaces) warning = (warning + " 有多个地点，请选择实际会场。").Trim();
                return selected;
            }

            private static void ClearSchedule(TaskItem task)
            {
                task.DueDate = null;
                task.DueTime = null;
                task.ReminderEnabled = false;
                task.ReminderLeadMinutes = 0;
            }
        }
    }
}
