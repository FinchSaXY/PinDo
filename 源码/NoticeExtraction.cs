using System;
using System.Text.RegularExpressions;

namespace DeskCard
{
    internal static partial class QuickTaskParser
    {
        // Use the model to choose spans, retaining the source offsets for removal.
        // Never turn an incomplete date (e.g. just the day) into a different month.
        private static Match ReadField(NoticeFieldModel.Result fields, int index, Regex syntax, Match original, DateTime today)
        {
            string value = NormalizeNotice(fields.Single(index, 1.0), today);
            if (!original.Success || value.Length == 0) return Match.Empty;
            Match span = syntax.Match(value);
            bool interval = index == 2 && span.Success && Regex.IsMatch(value.Substring(span.Length),
                @"^ *[-~—–至] *\d{1,2}([点时]|:\d\d)");
            if (!span.Success || span.Index != 0 || (!interval && span.Length != value.Length) ||
                span.Value != original.Value.Trim()) return Match.Empty;
            return span;
        }

        // An explicit single time interval can have one start time. Keep separate
        // appointments, options and registration windows on the ambiguity path.
        private static bool StartsInterval(string text, Match clock, Match selected)
        {
            Match end = clock.NextMatch();
            if (!selected.Success || !end.Success || end.NextMatch().Success ||
                clock.Groups["approx"].Success || end.Groups["approx"].Success) return false;
            int index = clock.Index + clock.Length;
            if (!Regex.IsMatch(text.Substring(index, end.Index - index), @"^ *[-~～—–至] *$")) return false;
            string leftWarning, rightWarning;
            var startTime = ReadClock(selected, out leftWarning);
            // "下午1:30-3:30" shares a single period word. Do not interpret
            // a reversed range as overnight or silently invent a second date.
            if (!end.Groups["period"].Success && selected.Groups["period"].Success &&
                Num(end.Groups["hour"].Value) < 12)
                end = Times.Match(selected.Groups["period"].Value + end.Value.Trim());
            var endTime = ReadClock(end, out rightWarning);
            return startTime.HasValue && endTime.HasValue && leftWarning == "" &&
                rightWarning == "" && startTime.Value < endTime.Value;
        }

        private static readonly Regex DateInVenue = new Regex(
            @"\d+月|\d+日|\d{4}年|\d{4}[-/.]\d{1,2}[-/.]\d{1,2}|星期|周[一二三四五六日天]|今[天晚]|明[天早晚]|后天|\d天后|\d+/\d+");

        // Keep the text and offsets intact. Only exclude number-like spans from
        // the calendar scan when the model has identified a single venue.
        private static string CalendarText(string text, NoticeFieldModel.Result fields)
        {
            var place = fields.Single(3, 0.30);
            if (place.Length < 3 || DateInVenue.IsMatch(place) || Times.IsMatch(place) ||
                !Regex.IsMatch(place, @"[路街巷楼室厅馆园城校区座幢门层学村镇厦店院]") ||
                !Regex.IsMatch(place, @"\d+号|\d+-\d+")) return text;
            int start = text.IndexOf(place, StringComparison.Ordinal);
            if (start < 0 || start != text.LastIndexOf(place, StringComparison.Ordinal)) return text;
            return text.Substring(0,start) + Regex.Replace(place, @"\d", "_") + text.Substring(start + place.Length);
        }

        private static readonly Regex Heading = new Regex(
            @"^(?:各位[^,;:。]{0,10}[,:] *)?(?:[^,;:。]{0,14}?关于(?:召开|举办|举行|开展|组织)?(?<name>[^,;:。]{3,100}?)的通知" +
            @"|(?:会议|培训|讲座|活动)?(?:主题|名称|题目) *: *(?<name>[^,;:。]{3,100}?)(?=[,;。]| +(?:会议|培训|讲座|活动)?(?:时间|地点))" +
            @"|(?<name>[^,;:。]{2,90}?(?:培训|会议|讲座|研讨会|例会|报告会))时间 *:)");

        private static string NoticeTitle(NoticeFieldModel.Result fields, string text, TaskItem item)
        {
            if (Regex.IsMatch(text, @"取消|推迟|改期|延期|暂缓|延后|\?|不再|无需|不能|不要|不必|不参加|不出席|勿参加"))
                return "";
            // A dated bulletin with a recognised start time gives more evidence
            // than a terse instruction. A missing field is preferable to a guess.
            bool structured = fields.Single(1, 1.0) != "" && fields.Single(2, 1.0) != "";
            string place = fields.Single(3, structured && fields.Values[3].Length >= 3 ? 0.05 : 0.65);
            string title = fields.Single(0, structured && fields.Values[0].Length >= 4 ? 0.05 :
                structured || place.Length > 0 ? 0.35 : 0.55);
            if (place.Length >= 2 && place.Length <= 256 && !DateInVenue.IsMatch(place) && !Times.IsMatch(place) &&
                !Regex.IsMatch(place, @"[,;。!?]|https?://|密码|会议号") && !title.Contains(place))
                item.Location = place;
            if (title == "" && fields.Spans[0] <= 1 && structured)
                title = Heading.Match(text).Groups["name"].Value.Trim();
            if ((text.Length < 14 && String.IsNullOrEmpty(item.Location)) ||
                title.Length < 2 || title.Length > 120 || !String.IsNullOrEmpty(item.ContactName) ||
                Regex.IsMatch(title, @"^[,;:、。.!? ]|[,;:、。!? ]$") || Days.IsMatch(title) || Times.IsMatch(title))
                return "";
            int pos = text.IndexOf(title, StringComparison.Ordinal);
            if (pos < 0) return "";
            string outside = text.Remove(pos, title.Length);
            if (OtherRequest.IsMatch(outside) || Regex.IsMatch(outside, @"是否|能否")) return "";
            if (MeetingChange.IsMatch(text) && TaskReminders.DefaultLead(title) > 0) return "";
            return title;
        }
    }
}
