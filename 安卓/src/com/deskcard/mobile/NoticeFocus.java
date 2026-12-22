package com.deskcard.mobile;

import java.text.Normalizer;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Select one instruction before field extraction; never schedule each agenda item. */
final class NoticeFocus {
    private static final Pattern HEADING = Pattern.compile(
            "^(?:【[^】\\n]{1,18}】 *)?关于 *(?:组织开展|组织举办|组织召开|举办|召开|开展|举行|组织)? *([^。;\\n]{3,90}?)的通知");
    private static final Pattern SUBJECT = Pattern.compile(
            "^(?:会议|培训|活动|报告|讲座)?(?:名称|主题|题目|标题) *: *([^,;。\\n]{2,80})");
    private static final Pattern PLACE = Pattern.compile(
            "(?:^|[,\\s])(?:(?:会议|开会|活动|培训|上课|讲座|授课|举办|报告|参会|答辩|论坛|研讨|集合)?(?:地点|会场|地址)|(?:另设)?[主分]会场(?=[ :在]))(?:安排)? *(?:[:为]|在|设在)? *");
    private static final Pattern PLACE_NOISE = Pattern.compile(
            "待定|另行|另见|待通知|详见|根据|[?？]|请|签到|入场|联系人|密码|会议号|https?://|不得|要求|参加|如下|^(?:\\d+\\.|[一二三四五六七八九]、)");
    private static final Pattern CHANGE = Pattern.compile(
            "取消|推迟|改期|延期|暂缓|延后|不再举办|暂停|变更|改为|调整为|是否|能否|\\?");
    private static final Pattern EXCUSED = Pattern.compile(
            "(?:无需|不必|不要|请勿|不)(?:参加|出席|参会|到场)");
    private static final Pattern ABSENCE_RULE = Pattern.compile(
            "(?:请假(?:的)?(?:人员|者|师生|老师|员工|学员|党员)|如果|如|若|因故|因事) *" + EXCUSED.pattern());
    private static final Pattern SIDE = Pattern.compile(
            "签到|报到|入场|散会|离场|结束|茶歇|午餐|咨询|值班|办公时间|联系方式|交通|乘车|退场|闭幕|请假");
    private static final Pattern START = Pattern.compile(
            "开始|开场|开幕|开课|开讲|开会|正式授课|正式上课|(?:培训|报告|讲座|会议|上课|活动)时间|定于|举行|举办|召开|开展|参加|出席");
    private static final Pattern WORK = Pattern.compile(
            "提交|报送|交回|上交|反馈|填写|填报|上报|上传|发送|递交|报备|收集|申请|报名|申报|汇总|交付|领取|缴纳|完成|登记|报销|回执");
    private static final Pattern DEADLINE = Pattern.compile("截至|截止|最迟|之前|以前|前(?:[ ,]|(?=[\\u4e00-\\u9fff])|$)");
    private static final Pattern TIME_HEADER = Pattern.compile(
            "^(?:(?:会议|活动|培训|讲座|报告|上课|授课|举办|参会|开始|报名|提交|报送|材料报送|截止)?(?:时间|日期)(?:安排)?|截[止至](?:日期|时间)?) *[:为]? *");
    private static final Pattern MAIN_CLAUSE = Pattern.compile(
            "(?:^|[, :])((?:现|兹)?定于|将于|拟于|决定于|请(?:各单位|大家|各部门)?(?:务必)?于)");
    private static final Pattern SECTION = Pattern.compile(
            "(?:[一二三四五六七八九十]{1,3}、|\\([一二三四五六七八九十]\\)) *(?=[\\u4e00-\\u9fff])");
    private static final Pattern LIST = Pattern.compile("(?<![0-9.])(?:[1-9][.、]|\\([1-9]\\)) *(?=(?:上午|下午|晚上)?\\d{1,2}[:点时])");
    private static final Pattern ANNOUNCEMENT = Pattern.compile(
            "(?:定于|将于|拟于)[^;。!?]{4,180}(?=[;。!?])");

    // Rejoin visual wraps inside a dated invitation, never across a schedule section
    // or into a second start time. Only this analysis copy is modified.
    private static String rejoinInvitation(String text) {
        if (text.indexOf('\n') < 0) return text;
        Matcher sentences = ANNOUNCEMENT.matcher(text);
        StringBuffer joined = new StringBuffer();
        while (sentences.find()) {
            String raw = sentences.group();
            if (raw.indexOf('\n') < 0 || SECTION.matcher(raw).find() || PLACE.matcher(raw).find()
                    || SIDE.matcher(raw).find() || LIST.matcher(raw).find()) continue;
            String one = raw.replaceAll(" *\\n+ *", "");
            Matcher clocks = NoticeParser.TIME.matcher(one);
            if (!NoticeParser.DATE.matcher(one).find() || !clocks.find() || clocks.find()) continue;
            sentences.appendReplacement(joined, Matcher.quoteReplacement(one));
        }
        return sentences.appendTail(joined).toString();
    }

    private static final class Candidate {
        final String line, day;
        final LocalTime clock;
        final boolean start, work;
        final int score;

        Candidate(String line, String day, LocalTime clock, boolean start, boolean work, boolean primary) {
            this.line = line;
            this.day = day;
            this.clock = clock;
            this.start = start;
            this.work = work;
            // Model ranks clauses of the same purpose. Explicit timing and the
            // subject of a named notice take precedence over supporting deadlines.
            int rank = NoticeSentenceModel.score(line);
            score = Math.max(-400, Math.min(400, rank)) + (primary ? 1800 : 0)
                    + (clock != null ? 1100 : 0) + (!day.isEmpty() ? 230 : 0);
        }
    }

    private static String venue(String line) {
        String value = line.split("[,;。!]",2)[0].trim()
                .replaceFirst("^(?:设在|位于|在) *", "")
                .replaceFirst("[ (]*(?:请|要求|参会人员|联系人|联系电话|备注|注意事项).*", "").trim();
        return value.length()<2 || value.length()>80 || PLACE_NOISE.matcher(value).find()
                || NoticeParser.TIME.matcher(value).find() ? "" : value;
    }

    private static String title(String heading, NoticeParser.Result selected, boolean work) {
        String name = selected.title;
        if (!heading.isEmpty()) {
            // Prefer a shorter subject actually present in both the announcement and its title.
            if (!work && name.length() >= 5 && heading.endsWith(name)
                    && name.matches(".*(?:年|培训|讲座|大会|会议|工作坊|论坛).*")) return name;
            if (!selected.date.isEmpty() && selected.time.isEmpty() && selected.warning.isEmpty())
                return NoticeParser.keepPeriod(heading,selected.source);
            return heading;
        }
        return name;
    }

    static NoticeParser.Result extract(String source, LocalDateTime now) {
        // Short commands and existing single-sentence templates stay on the original path.
        if (source.length() < 36 || source.indexOf('\n')<0 && source.indexOf('\r')<0
                && !(source.length()>=70 && (source.contains("通知") || source.contains("。")))) return null;
        String text = Normalizer.normalize(source, Normalizer.Form.NFKC)
                .replaceAll("[\\u200b\\u2060\\ufeff\\u00ad]", "")
                .replaceAll("[\\r\\n\\u0085\\u2028\\u2029]+", "\n")
                .replaceAll("[\\p{Z}\\t]+"," ").trim();
        text = rejoinInvitation(text);
        Matcher header = HEADING.matcher(text);
        String heading = "";
        if (header.find()) {
            heading=header.group(1).trim();
            text=text.substring(header.end());
        } else {
            String first=text.split("\\n",2)[0].trim();
            if(first.length()>=4 && first.length()<=48 && !first.matches(".*[,:。!?].*")
                    && NoticeParser.defaultLead(first)==15 && !NoticeParser.DATE.matcher(first).find()
                    && !NoticeParser.TIME.matcher(first).find()) heading=first;
        }
        boolean changed = CHANGE.matcher(text).find() || CHANGE.matcher(heading).find();
        text = SECTION.matcher(text).replaceAll("\n");
        text = LIST.matcher(text).replaceAll("\n");
        String[] parts = text.split("[;。!\\n\\u2028\\u2029]+|,(?= *(?:上午|中午|下午|晚上)?[0-9]{1,2}[:时点])");
        if (parts.length < 2 && heading.isEmpty()) return null;
        List<String> lines = new ArrayList<>();
        String location = "";
        boolean severalPlaces = false, nextPlace = false;
        for (String part : parts) {
            String line = part.trim().replaceFirst("^(?:\\([0-9]{1,2}\\)|[0-9]{1,2}[、.](?!\\d{4})) *","");
            if (line.isEmpty()) continue;
            Matcher subject = SUBJECT.matcher(line);
            if (subject.find() && heading.isEmpty()) heading = subject.group(1).trim();
            Matcher label = PLACE.matcher(line);
            boolean hasPlace = label.find();
            if (hasPlace || nextPlace) {
                String raw = hasPlace ? line.substring(label.end()) : line;
                nextPlace = raw.isEmpty();
                String found = venue(raw);
                if (!found.isEmpty()) {
                    if (!location.isEmpty() && !found.equals(location)) severalPlaces = true;
                    location = found;
                }
                if (hasPlace) line = line.substring(0,label.start()).trim();
                else if (!found.isEmpty()) continue;
            }
            if (!line.isEmpty()) lines.add(line);
        }
        boolean action = WORK.matcher(heading).find();
        boolean event = !action && (NoticeParser.defaultLead(heading)==15 || START.matcher(text).find());
        // Instructions for absentees do not excuse everyone else. Keep checking
        // the rest of the notice for direct instructions not to attend.
        if (!action && EXCUSED.matcher(ABSENCE_RULE.matcher(text).replaceAll("")).find()) changed=true;
        List<Candidate> choices = new ArrayList<>();
        String commonDay = "", commonPeriod = "";
        boolean manyDays = false, secondary = false;
        for (String line : lines) {
            if (action && EXCUSED.matcher(line).find() && !DEADLINE.matcher(line).find()) continue;
            Matcher main = MAIN_CLAUSE.matcher(line);
            if (main.find() && main.start(1)>0 && !NoticeParser.DATE.matcher(line.substring(0,main.start(1))).find())
                line=line.substring(main.start(1));
            // A trailing attendance instruction does not change the announced start.
            int comma=line.indexOf(',');
            if (comma>0 && SIDE.matcher(line.substring(comma+1)).find()
                    && NoticeParser.TIME.matcher(line.substring(0,comma)).find()
                    && !NoticeParser.TIME.matcher(line.substring(comma+1)).find())
                line=line.substring(0,comma).trim();
            String normal=NoticeParser.normalizeDates(line,now.toLocalDate());
            Matcher d = NoticeParser.DATE.matcher(normal);
            Matcher t = NoticeParser.TIME.matcher(normal);
            String day = d.find() ? d.group() : "";
            boolean timed = t.find();
            if (day.isEmpty() && !timed) continue;
            boolean work = WORK.matcher(line).find() || DEADLINE.matcher(line).find();
            boolean start = START.matcher(line).find() || NoticeParser.defaultLead(line)==15;
            if (SIDE.matcher(line).find() && !(start && !line.contains("结束") && !line.contains("签到")
                    && !line.contains("入场") && !line.contains("报到"))) {
                secondary = true;
                continue;
            }
            if (!day.isEmpty() && !work) {
                if (d.find() || !commonDay.isEmpty() && !commonDay.equals(day)) manyDays = true;
                commonDay=day;
                Matcher period=NoticeParser.PERIOD.matcher(normal);
                if (!timed && period.find()) {
                    if (!commonPeriod.isEmpty() && !commonPeriod.equals(period.group())) manyDays=true;
                    commonPeriod=period.group();
                }
            }
            boolean primary = action ? work : event ? !work && (start || TIME_HEADER.matcher(line).find()) : work || start;
            choices.add(new Candidate(line,day,timed ? NoticeParser.time(t) : null,start,work,primary));
        }
        if (choices.isEmpty() && secondary && event && !heading.isEmpty()) {
            NoticeParser.Result empty = NoticeParser.parseSingle(heading,now);
            return new NoticeParser.Result(source,empty,heading,severalPlaces ? "" : location,
                    "未找到明确的开始时间，请核对日程。",true,true);
        }
        if (choices.isEmpty() || heading.isEmpty() && !secondary && location.isEmpty() &&
                choices.size()==1 && !choices.get(0).work && !choices.get(0).start) return null;
        Candidate best=choices.get(0);
        for (Candidate c : choices) if (c.score > best.score) best=c;
        boolean undated = best.day.isEmpty() && commonDay.isEmpty() && !heading.isEmpty()
                && best.start && !best.work && best.clock != null;
        if (!undated && best.day.isEmpty() && (commonDay.isEmpty() || best.work)) return null;
        boolean conflict = best.day.isEmpty() && manyDays || best.work && event && !heading.isEmpty();
        for (Candidate c : choices) {
            if (c==best || c.work!=best.work) continue;
            if (!c.day.isEmpty() && !best.day.isEmpty() && !c.day.equals(best.day)
                    && (c.start || c.work || !heading.isEmpty())) conflict=true;
            if (best.clock!=null && c.clock!=null && !best.clock.equals(c.clock)
                    && (c.start && best.start || c.work || c.score>=best.score-350)) conflict=true;
        }
        String scope = best.line;
        if (best.day.isEmpty() && !undated) {
            Matcher clock=NoticeParser.TIME.matcher(scope);
            if (!commonPeriod.isEmpty() && clock.find() && clock.group(1)==null)
                scope=scope.substring(0,clock.start())+commonPeriod+scope.substring(clock.start());
            scope = commonDay + " " + scope;
        }
        if (best.clock != null && !heading.isEmpty()) {
            // Date + time labels with a range can lack a title in the same sentence.
            // Retain the start only for an unambiguously increasing interval.
            Matcher clocks=NoticeParser.TIME.matcher(scope);
            if (clocks.find()) {
                int end=clocks.end();
                if (clocks.find() && scope.substring(end,clocks.start()).matches(" *[-~—–至] *")) {
                    LocalTime finish=NoticeParser.time(clocks);
                    int last=clocks.end();
                    if (finish!=null && finish.isAfter(best.clock) && !clocks.find())
                        scope=scope.substring(0,end)+scope.substring(last);
                }
            }
        }
        // The heading may be the only event cue in a notice with a separate "时间：明天下午".
        NoticeParser.Result selected = NoticeParser.parseSingle(scope,now,heading,action || best.work);
        if (heading.isEmpty() && selected.title.equals(scope) && selected.title.length()>90) return null;
        String name = title(heading,selected,best.work);
        String inline = selected.location.equals(selected.title) ? "" : selected.location;
        if (location.isEmpty()) location=inline;
        else if (!inline.isEmpty() && !location.contains(inline) && !inline.contains(location)) severalPlaces=true;
        String note = changed ? "通知可能已变更，请核对后再设置提醒。" :
                conflict ? "有多个活动或开始时间，请核对后再设置提醒。" :
                undated ? String.format(Locale.ROOT,"日程中的开始时刻为 %02d:%02d。",
                        best.clock.getHour(),best.clock.getMinute()) : "";
        if (severalPlaces) {
            note += " 有多个地点，请选择实际会场。";
            location = "";
        }
        return new NoticeParser.Result(source,selected,name,location,note,
                !best.work && (event || best.start),changed || conflict);
    }
}
