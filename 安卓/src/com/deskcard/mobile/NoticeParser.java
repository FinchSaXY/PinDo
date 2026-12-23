package com.deskcard.mobile;

import java.time.DateTimeException;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.regex.MatchResult;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Offline preview of one plain-text task. The caller owns persistence and confirmation. */
final class NoticeParser {
    private static final DateTimeFormatter CLOCK = DateTimeFormatter.ofPattern("HH:mm", Locale.ROOT);
    private static final String NUMBER = "(?:[0-9]{1,2}|[一二两三四五六七八九]?十[一二三四五六七八九]?|[零〇]?[零〇一二两三四五六七八九])";
    private static final String NUMBER_START = "(?<![0-9零〇一二两三四五六七八九十百千万])";
    private static final String YEAR = "(?:[0-9]{4}|[零〇一二三四五六七八九]{4})";
    // Protect 五月一号楼 while allowing 五月一号线上开会 and 五月一号二楼集合.
    private static final String ITEM = "楼|柜|(?:储物|寄存|快递|更衣)柜|教室|会议室|实验室|房(?![租贷东])|电池|公路|库(?!存)|铺";
    private static final String CALENDAR_UNIT = "(?:日|号(?!" + ITEM + "|线(?![上下])|车厢))";
    // A bare 号 can mark a street number, room, route or item instead of a day.
    private static final String DAY_UNIT = "(?:日|(?<!(?:[路街巷弄园区村]|[大街]道|[0-9零〇一二两三四五六七八九十] ?节) ?[0-9]{1,2})号" +
            "(?! *(?:" + ITEM + "|线|门|窗口|厅|桌|站|馆|机|店|座|车|球衣|小票|顾客|" + NUMBER + "[楼层室座])))";
    private static final Pattern DOTTED_DATE = Pattern.compile("(?<![0-9])([0-9]{4})\\.([0-9]{1,2})\\.([0-9]{1,2})(?![0-9])");
    private static final Pattern NON_TEMPORAL = Pattern.compile(
            "《[^《》]*》|(?:大后天|后天|明天|今天)出版社" +
            "|(?:周|星期|礼拜)(?:[一二三四五六](?:次|份|笔(?!试|记(?!录)))|一共(?!同|享|进)|日(?:均(?!可)|报[里中]))" +
            "|(?<=[A-Za-z])[0-9]{4}[-./][0-9]{1,2}[-./][0-9]{1,2}(?=[A-Za-z])" +
            // A label protects only the adjacent identifier, never the rest of the clause.
            "|(?:编号|代码|卷宗号|档案号|工单号|序列号|型号) *(?:[为是:=] *)?(?:[A-Za-z]{1,8}[-/]?)?[0-9]{1,4}(?:[-./][0-9]{1,2}){1,2}(?![0-9])" +
            "|(?<![0-9])(?<![0-9][-./])[0-9]{1,2}[-/][0-9]{1,2} *(?:英寸|毫米|厘米|螺口|车位|室(?![内外])|[盒瓶箱岁杯]|处(?!理|置))" +
            "|(?:进度|比分|比例) *(?:卡在|[为是:=])? *[0-9]{1,2}[-/][0-9]{1,2}(?![0-9日号]|[-./][0-9])" +
            "|[减降缩调增][到至为]原[来先有]的 *[0-9]{1,2}/[0-9]{1,2}(?![0-9日号]|[-./][0-9])");
    static final Pattern DATE = Pattern.compile(
            "(?<![0-9.第])(?<![0-9]:)(?:(" + YEAR + ")[-/年])?([0-9]{1,2})[月/-]([0-9]{1,2})(?![0-9]| *页)" +
            "(?: *" + CALENDAR_UNIT + "|(?! *[日号]))" +
            "|(?<![0-9])(?:([下上本这])个?月 *)?([0-9]{1,2})" + DAY_UNIT +
            // In 补上上星期二 the first 上 completes the verb 补上.
            "|(?:(下下|(?<!补)上上|上|下|本|这)个?)?(?:周|星期|礼拜)([一二三四五六日天])" +
            "|" + NUMBER_START + "(" + NUMBER + ")天后|大后天|后天|明天|今天|[今明](?=[早晚])" +
            // Require both units here so that e.g. 三月十点 is not March 10.
            "|" + NUMBER_START + "(?<![.第])(?<![0-9]:)(?:(" + YEAR + ") *年 *)?(" + NUMBER + ") *月 *(" + NUMBER + ") *" + CALENDAR_UNIT);
    private static final Pattern WEEK_NOTE = Pattern.compile("^ *\\( *[本这]?(?:周|星期)([一二三四五六日天]) *\\)");
    private static final Pattern ADDRESS = Pattern.compile("(?:[路街巷弄园区村道] *[0-9]+(?:-[0-9]+)?号|[0-9]+(?:-[0-9]+)?号(?:[0-9]+)?[楼座室])");
    private static final Pattern HEADING = Pattern.compile(
            "^(?:各位(?:老师|同事|同学|同志|党员) *[,!: ]+)?(?:关于(?:举办|开展|召开|举行|组织) *" +
            "([^,。;:!?]{4,120}?)的通知|(?:(?:会议|讲座|培训|活动|报告)?(?:主题|名称|题目|标题) *: *)?" +
            "([^,。;:!?]{4,120}?))(?= *[,;。]* *(?:活动|会议|培训|讲座|报告|上课|授课)?(?:时间|日期|地点) *:)");
    static final Pattern TIME = Pattern.compile(
            // "查一点资料" is a quantity. An explicit period still allows "下午一点材料截止".
            "(?:(凌晨|早上?|上午|中午|下午|傍晚|晚上?)|(?<![0-9])(?! *(?:一点 *(?:资料|材料)|[一二两三四五六七八九十1-9]点 *改进措施))" +
            "(?!(?<=[带看买吃读加喝留查找做写学拿])一点(?!半|前|后|钟|分|左右|[一三]刻|[0-9零〇一二三四五六七八九十])))" +
            " *(?:大概|大约|约莫)? *(" + NUMBER +
            ")(?::([0-9]{2})(?![0-9])时?|[点时](?!间|候|时间|意见|建议|要求|问题|注意|说明|内容|钟后)" +
            "(?:(半|一刻|三刻)|(" + NUMBER + ")分|([0-9]{1,2}|[一二三四五]?十[一二三四五六七八九]?|[零〇][一二三四五六七八九])|钟)?)(?:左右|前后)?");
    static final Pattern PERIOD = Pattern.compile("早上|上午|中午|下午(?!茶)|傍晚|晚上|(?<=[今明])[早晚]");
    private static final Pattern UNCERTAIN = Pattern.compile("待定|下班|月底|周末|稍后|[0-9] *:");
    private static final Pattern ESTIMATE = Pattern.compile("大概|大约|约莫|左右|前后");
    private static final Pattern RELATIVE = Pattern.compile("(?<![0-9])(半|" + NUMBER + ")(?:个)?(小时|分钟)后");
    private static final Pattern CANCEL = Pattern.compile("取消|推迟|改期|延期|暂缓|延后|\\?|是否|能否|不再|无需|不能|不要|不必|不参加|不出席|勿参加");
    private static final Pattern ACTION = Pattern.compile("筹备|准备|整理|联系|确认|撰写|起草|提交|报送|报名|发送|携带");
    private static final Pattern EVENT = Pattern.compile("会议(?!室)|开个?会|(?<!无需|不能|不要|不必)参会(?=$|[ ,;。.!，；！])|大会|例会|周会|晨会|早会|班会|组会|年会|支委会|院务会|校务会|教研会|家长会|座谈|研讨|报告会|交流会|分享会|宣讲会|动员会|答辩|说明会|启动会|评审会|协调会|讨论会|见面会|推进会|碰头会|汇报会|工作会|进度会|培训|讲座|党课|公开课|研修班|工作坊|论坛");
    private static final Pattern EVENT_TASK = Pattern.compile(
            "(?:处理|核对|更新|修改|安排|通知|筹划|(?<![研开])发)[^,;。:]{0,8}(?:会议|开会|例会|培训|讲座)" +
            "|(?:会议|培训|讲座)(?:邀请|通知(?! *:)|名单|记录|PPT)|参会名单", Pattern.CASE_INSENSITIVE);
    private static final Pattern ATTEND = Pattern.compile("参加|出席|召开|举行|举办");
    private static final Pattern EVENT_CONTEXT = Pattern.compile("(?:会议|讲座|培训)(?:主题|名称|题目|时间|地点)|召开[^，。；,;]{1,50}会");
    private static final Pattern EVENT_PROGRAM = Pattern.compile(
            "(?:会议|培训|讲座|报告|上课|授课|活动)(?:时间|主题|题目)|(?:召开|举办|举行)[^，。；,;\\n]{1,50}(?:会|讲座|培训|工作坊)");
    private static final Pattern OTHER = Pattern.compile("取消|延期|改期|截止|之前|会前|会后|报名|提交|上交|交付|填报|报送|上传|发送|转发|打印|整理|预约|预订|准备|撰写|起草|制作|材料(?!科学)|资料|纪要|记录表|发言稿|申请表|回执|请假|总结报告");
    private static final Pattern MEETING = Pattern.compile("(?:召开|举行|举办|参加|出席|进行|开个|开一次) *([^,;。.!?:、()]{1,48}?会) *(?=$|[,;。.!(])");

    static final class Result {
        final String source, title, date, time, location, warning, evidence;
        final String categoryId;
        final boolean reminderEnabled, hasTitle;
        final int leadMinutes;

        private Result(String source, String title, LocalDate date, LocalTime time, String location, String warning) {
            this(source,title,date,time,location,warning,false);
        }

        private Result(String source, String title, LocalDate date, LocalTime time, String location,
                       String warning, boolean estimatedEvent) {
            this.source = source;
            this.categoryId = TaskCategoryModel.predict(source);
            this.evidence = "";
            hasTitle = !title.isEmpty();
            String candidate = hasTitle ? title : NoticeFieldModel.normalize(source);
            if (candidate.length() > 120) {
                candidate = candidate.substring(0, Character.isHighSurrogate(candidate.charAt(118)) ? 118 : 119) + "…";
                warning += " 标题已缩短，请核对原文。";
            }
            this.title = candidate;
            this.date = date == null ? "" : date.toString();
            this.time = time == null || date == null ? "" : time.format(CLOCK);
            this.location = location;
            this.warning = warning.trim();
            reminderEnabled = !this.time.isEmpty() && !CANCEL.matcher(source).find();
            leadMinutes = !reminderEnabled ? 0 : estimatedEvent ? 15 : OTHER.matcher(candidate).find() ? 0 :
                    EVENT_CONTEXT.matcher(source).find() ? 15 : defaultLead(candidate);
        }

        // Keep the complete, unmodified message for review and duplicate detection.
        // Only the selected instruction determines whether this reminder is actionable.
        Result(String source, Result selected, String name, String venue, String note, boolean event, boolean conflict) {
            this.source = source;
            this.categoryId = TaskCategoryModel.predict(source);
            this.title = name;
            this.hasTitle = !name.isEmpty();
            this.date = conflict ? "" : selected.date;
            this.time = conflict ? "" : selected.time;
            this.location = venue;
            this.evidence = selected.source;
            this.warning = (note + " " + selected.warning).trim();
            this.reminderEnabled = !conflict && selected.reminderEnabled;
            this.leadMinutes = reminderEnabled && (event || defaultLead(name) == 15) ? 15 : 0;
        }
    }

    static int defaultLead(String title) {
        return title != null && EVENT.matcher(title).find() && !OTHER.matcher(title).find()
                && !CANCEL.matcher(title).find() ? 15 : 0;
    }

    private static boolean estimateEvent(String title) {
        String main = title.split("[,;。] *请?(?:携带|带好|带上)",2)[0];
        return !ACTION.matcher(main).find() && !OTHER.matcher(main).find() && !CANCEL.matcher(main).find()
                && (!EVENT_TASK.matcher(main).find() || ATTEND.matcher(main).find())
                && (EVENT.matcher(main).find() || EVENT_CONTEXT.matcher(main).find());
    }

    // A short extracted title can lack the word 讲座. Explicit work in the title
    // still wins over a meeting mentioned elsewhere in the source.
    static boolean reminderEvent(String title, String source, int lead) {
        if (estimateEvent(title)) return true;
        if (ACTION.matcher(title).find() || EVENT_TASK.matcher(title).find()) return false;
        return !OTHER.matcher(title).find() && (EVENT.matcher(title).find() || EVENT_CONTEXT.matcher(source).find())
                || lead > 0 && EVENT_PROGRAM.matcher(source).find()
                || title.matches("(?:参加|出席).{0,30}会");
    }

    // A concise model title or a separate heading can omit the only time cue.
    static String keepPeriod(String title, String source) {
        List<MatchResult> periods = matches(PERIOD,timingText(source));
        if (periods.size() != 1) return title;
        String word = periods.get(0).group();
        if (word.length() == 1) word += "上";
        return title.contains(word) ? title : word + title;
    }

    private static int number(String s) {
        if (s == null || s.isEmpty()) return 0;
        if (s.charAt(0) >= '0' && s.charAt(0) <= '9') return Integer.parseInt(s);
        int ten = s.indexOf('十');
        if (ten >= 0) return (ten == 0 ? 1 : number(s.substring(0, ten))) * 10 + number(s.substring(ten+1));
        s = s.replace('两','二').replace('〇','零');
        int n = 0;
        for (int j = 0; j < s.length(); j++) n = n * 10 + "零一二三四五六七八九".indexOf(s.charAt(j));
        return n;
    }

    private static int weekday(String name) {
        return 1 + "一二三四五六日".indexOf(name.replace("天", "日"));
    }

    // The two calendar formats capture (optional year, month, day) in consecutive groups.
    private static int calendarYearGroup(MatchResult d) {
        return d.group(2) != null ? 1 : d.group(10) != null ? 9 : 0;
    }

    private static LocalDate day(MatchResult d, LocalDate today) {
        try {
            int first = calendarYearGroup(d);
            if (first != 0) {
                int year = d.group(first) == null ? today.getYear() : number(d.group(first));
                if (year <= 0) return null;
                return LocalDate.of(year, number(d.group(first+1)), number(d.group(first+2)));
            }
            if (d.group(5) != null) {
                int shift = "下".equals(d.group(4)) ? 1 : "上".equals(d.group(4)) ? -1 : 0;
                return today.plusMonths(shift).withDayOfMonth(number(d.group(5)));
            }
            if (d.group(7) != null) {
                String week = d.group(6);
                int offset = weekday(d.group(7)) - today.getDayOfWeek().getValue();
                int shift = "下下".equals(week) ? 2 : "上上".equals(week) ? -2 : "上".equals(week) ? -1 :
                        "下".equals(week) || week == null && offset < 0 ? 1 : 0;
                return today.plusDays(offset + 7*shift);
            }
            if (d.group(8) != null) return today.plusDays(number(d.group(8)));
            return today.plusDays(d.group().startsWith("明") ? 1 : d.group().equals("后天") ? 2 : d.group().equals("大后天") ? 3 : 0);
        } catch (DateTimeException e) { return null; }
    }

    static LocalTime time(MatchResult t) {
        String period = t.group(1) == null ? "" : t.group(1);
        int hour = number(t.group(2));
        int minute = t.group(4) == null ? number(t.group(3)) + number(t.group(5)) + number(t.group(6)) :
                t.group(4).equals("半") ? 30 : t.group(4).equals("一刻") ? 15 : 45;
        boolean night = period.startsWith("晚");
        boolean morning = period.equals("凌晨") || period.startsWith("早") || period.equals("上午");
        if (hour > 23 || minute > 59 || night && hour == 12 || morning && hour > 12) return null;
        if ((period.equals("下午") || period.equals("傍晚") || night) && hour > 0 && hour < 12 ||
                period.equals("中午") && hour > 0 && hour < 6) hour += 12;
        if (period.equals("凌晨") && hour == 12) hour = 0;
        return LocalTime.of(hour, minute);
    }

    private static int approximateHour(String period) {
        switch (period) {
            case "早": case "早上": return 8;
            case "上午": return 9;
            case "中午": return 12;
            case "下午": return 13;
            case "傍晚": return 18;
            default: return 19;
        }
    }

    private static List<MatchResult> matches(Pattern pattern, String s) {
        List<MatchResult> result = new ArrayList<>(3);
        Matcher m = pattern.matcher(s);
        while (result.size() < 3 && m.find()) result.add(m.toMatchResult());
        return result;
    }

    // Keep all offsets intact so stripping a later date preserves titles, identifiers and ratios.
    private static String timingText(String text) {
        Matcher ignored = NON_TEMPORAL.matcher(text);
        if (ignored.find()) {
            StringBuilder masked = new StringBuilder(text);
            do {
                for (int i = ignored.start(); i < ignored.end(); i++) masked.setCharAt(i,'#');
            } while (ignored.find());
            text = masked.toString();
        }
        // Only a full calendar date may contain dots. 12.25 alone may be a price.
        return text.indexOf('.') < 0 ? text : DOTTED_DATE.matcher(text).replaceAll("$1/$2/$3");
    }

    // NoticeFocus only needs the text used for date and clock matching.
    static String normalizeDates(String text, LocalDate today) {
        return timingText(compactDates(text,today));
    }

    private static String compactDates(String text, LocalDate today) {
        String compact = text.replaceAll("(?<=\\d) +(?=[年月日点时分:])|(?<=[年月日点时:]) +(?=\\d)", "")
                // Four digits before the colon give an unambiguous DD + HH.
                .replaceAll("(?<![0-9.第])([0-9]{4}([-./])[0-9]{1,2}\\2[0-9]{2})(?=(?:[01][0-9]|2[0-3]):[0-5][0-9](?![0-9]|:[0-9]))", "$1 ")
                .replaceAll("((?:周|星期|礼拜)[一二三四五六日天])(?=十[一二]?[点时])", "$1 ")
                .replaceAll("(?<!\\d)(\\d{4}) *([./-]) *(\\d{1,2}) *\\2 *(\\d{1,2})(?!\\d)", "$1$2$3$2$4");
        if (compact.indexOf('(') < 0) return compact;
        Matcher d = DATE.matcher(timingText(compact));
        StringBuffer output = new StringBuffer();
        int cursor = 0;
        while (d.find()) {
            if (d.start() < cursor || calendarYearGroup(d) == 0) continue;
            LocalDate date = day(d, today);
            Matcher note = WEEK_NOTE.matcher(compact).region(d.end(), compact.length());
            if (date != null && note.find() && weekday(note.group(1)) == date.getDayOfWeek().getValue()) {
                output.append(compact, cursor, d.end());
                cursor = note.end();
            }
        }
        return output.append(compact, cursor, compact.length()).toString();
    }

    private static String cleanTitle(String text) {
        String title = text.trim()
                .replaceFirst("^(?:您好|你好|麻烦[您你]?|请(?!假|示|款|求)[您你]?|您|帮忙|帮我|记得|提醒我|务必|尽快|[ ,:])++", "")
                .replaceFirst("^(?:在|于)? *(?:之前|以前|前(?!台|往|期|端|沿))[ ,:]*", "")
                .replaceFirst("^的(?=.+)", "").replaceFirst("[!,;。 .]+$", "")
                .replaceFirst("[,; ]*(谢谢您?|辛苦了)$", "").trim();
        Matcher named = MEETING.matcher(title);
        if (!ACTION.matcher(title).find() && !CANCEL.matcher(title).find() && named.find()) {
            String name = named.group(1);
            if (!named.find()) return name.trim();
        }
        return title;
    }

    private static String without(String s, MatchResult m) {
        return m == null ? s : s.substring(0,m.start()) + s.substring(m.end());
    }

    // Retain the full instruction if the model would drop another action, a
    // cancellation or a deadline. The editable source always remains untouched.
    private static String chooseTitle(NoticeFieldModel.Result fields, String s, String location, boolean clear) {
        String title = fields.single(0, !location.isEmpty() || fields.single(2,1).length() > 0 ? 0.35 : 0.55);
        if (clear && title.isEmpty() && fields.values[0].trim().length() >= 4) title = fields.single(0,0.05);
        if (title.isEmpty()) {
            Matcher header = HEADING.matcher(s);
            if (header.find()) title = (header.group(1) != null ? header.group(1) : header.group(2)).trim();
        }
        String timing = timingText(title);
        if (title.length() < 2 || title.length() > 120 || s.length() < 14 && location.isEmpty() ||
                CANCEL.matcher(s).find() || DATE.matcher(timing).find() || TIME.matcher(timing).find() ||
                title.matches("^[,;:、。.!? ].*|.*[,;:、。!? ]$")) return "";
        int pos = s.indexOf(title);
        if (pos < 0 || ACTION.matcher(s.substring(0,pos) + s.substring(pos + title.length())).find()) return "";
        if (s.length() <= 120 && location.isEmpty()) {
            Matcher object = NON_TEMPORAL.matcher(s);
            while (object.find()) if (!title.contains(object.group())) return "";
        }
        int end=pos+title.length();
        if (end<s.length() && s.charAt(end)=='”' && title.lastIndexOf('“')>title.lastIndexOf('”')) title += "”";
        return title;
    }

    private static String chooseLocation(NoticeFieldModel.Result fields, String s, boolean structured) {
        if (CANCEL.matcher(s).find()) return "";
        String place = fields.single(3, structured ? 0.5 : 1.0);
        if (structured && place.isEmpty() && fields.values[3].trim().length() >= 3) place = fields.single(3,0.05);
        if (place.length() < 2 || place.length() > 256 || TIME.matcher(place).find() ||
                place.matches(".*(?:[,;。!?]|https?://|密码|会议号).*") || fields.values[0].contains(place)) return "";
        if (DATE.matcher(timingText(maskAddress(place,place))).find()) return "";
        return place;
    }

    // Replace only street numbers inside a single detected venue. Keep offsets
    // stable so that stripping a date cannot damage the original venue or title.
    private static String maskAddress(String text, String place) {
        if (place.isEmpty() || place.matches(".*(?:[0-9][年月日时点:]|上午|下午|中午|晚上).*")) return text;
        int at = text.indexOf(place);
        if (at < 0 || text.lastIndexOf(place) != at) return text;
        Matcher address = ADDRESS.matcher(place);
        StringBuilder masked = new StringBuilder(text);
        while (address.find()) {
            for (int i = address.start(); i < address.end(); i++)
                if (Character.isDigit(place.charAt(i))) masked.setCharAt(at+i,'#');
        }
        return masked.toString();
    }

    private static Result deadline(String source, String text, LocalDate today) {
        Result result = null;
        for (String clause : text.split("[,;。!?]| (?=[\\u4e00-\\u9fff]{1,16}截[止至])")) {
            List<MatchResult> days = matches(DATE,timingText(clause));
            if (days.isEmpty()) continue;
            if (days.size() > 1) return null;
            MatchResult d = days.get(0);
            String before = clause.substring(0,d.start()).trim();
            String after = clause.substring(d.end()).trim();
            List<MatchResult> clocks = matches(TIME,timingText(after));
            if (clocks.size() > 1 || !clocks.isEmpty() && clocks.get(0).start() > 0) return null;
            if (!clocks.isEmpty()) after = after.substring(clocks.get(0).end()).trim();
            String action = after.replaceFirst("^(?:截止|(?:之前|以前|前)(?!台|往|期|端|沿|后|夕|[一二两三四五六七八九十0-9]))", "");
            if (action.equals(after) && !before.matches(".*(?:截[止至](?:日期|时间)?|最迟) *(?:为|于|到|至|在)? *:?")) continue;
            LocalDate date = day(d,today);
            LocalTime time = clocks.isEmpty() ? null : time(clocks.get(0));
            if (result != null || date == null || date.isBefore(today) || !clocks.isEmpty() && time == null ||
                    TIME.matcher(timingText(before)).find()) return null;
            String title = !action.trim().isEmpty() && before.matches("(?:请|务必|最迟|在|于| )*") ? action : text;
            result = new Result(source, cleanTitle(title), date, time, "", "有多个时间，已选明确的截止时间，请核对。");
        }
        return result;
    }

    static Result parse(String source) { return parseAt(source, LocalDateTime.now()); }
    static Result parse(String source, LocalDate today) { return parseAt(source, today.atStartOfDay()); }

    static Result parseAt(String source, LocalDateTime now) {
        if (source == null || source.length() > 4096 || source.indexOf('\0') >= 0)
            throw new IllegalArgumentException("请选择不超过 4096 个字符的纯文字。");
        String normalized = NoticeFieldModel.normalize(source);
        if (normalized.isEmpty() || normalized.length() > 4096)
            throw new IllegalArgumentException("请选择不超过 4096 个字符的纯文字。");
        Result focus = NoticeFocus.extract(source, now);
        return focus != null ? focus : parseSingle(source, now);
    }

    static Result parseSingle(String source, LocalDateTime now) {
        return parseSingle(source, now, "", false);
    }

    static Result parseSingle(String source, LocalDateTime now, String heading, boolean work) {
        LocalDate today = now.toLocalDate();
        String normalized = NoticeFieldModel.normalize(source);
        String s = compactDates(normalized,today);
        NoticeFieldModel.Result fields = NoticeFieldModel.predict(source);
        boolean structured = !fields.single(1,1).isEmpty() && !fields.single(2,1).isEmpty();
        String location = chooseLocation(fields,s,structured);
        String timing = timingText(s);
        List<MatchResult> days = matches(DATE,maskAddress(timing,location)), clocks = matches(TIME,timing), relative = matches(RELATIVE,timing);
        if (!relative.isEmpty()) {
            if (relative.size() > 1 || !days.isEmpty() || !clocks.isEmpty())
                return new Result(source,s,null,null,"","有多个时间，请核对日期和时刻。");
            MatchResult r = relative.get(0);
            int unit = r.group(2).equals("小时") ? 3600 : 60;
            LocalDateTime due = now.plusSeconds(r.group(1).equals("半") ? unit/2 : number(r.group(1))*unit);
            return new Result(source, cleanTitle(without(s,r)), due.toLocalDate(), due.toLocalTime(), "", "");
        }
        if (days.size() > 1) {
            Result explicit = deadline(source,s,today);
            if (explicit != null) return explicit;
        }
        MatchResult d = days.isEmpty() ? null : days.get(0);
        MatchResult t = clocks.isEmpty() ? null : clocks.get(0);
        LocalDate date = d == null ? null : day(d,today);
        LocalTime clock = t == null ? null : time(t);
        boolean interval = false;
        if (clocks.size() == 2 && clock != null && date != null) {
            MatchResult end = clocks.get(1);
            LocalTime finish = time(end);
            if (finish != null && finish.getHour() > 0 && finish.getHour() < 12 &&
                    end.group(1) == null && t.group(1) != null && clock.getHour() >= 12)
                finish = finish.plusHours(12);
            interval = finish != null && finish.isAfter(clock) && fields.single(2,1).equals(t.group().trim()) &&
                    s.substring(t.end(),end.start()).matches(" *[-~—–至] *") && !s.contains("截止");
        }
        boolean clear = structured && date != null && clock != null && days.size() == 1 && (clocks.size() == 1 || interval);
        if (!clear && fields.margins[3] < 0.5) location = "";
        String title = chooseTitle(fields,s,location,clear);
        boolean conflict = d != null && t != null && t.start() < d.end() && t.end() > d.start();
        if (days.size() > 1 || clocks.size() > 1 && !interval || conflict) {
            boolean one = fields.spans[1] <= 1 && fields.spans[2] <= 1 && s.matches(".*\\([本这]?(?:星期|周)[一二三四五六日天]\\).*");
            return new Result(source, one && !title.isEmpty() ? title : s, null, null, one ? location : "",
                    "日期、星期或时刻有冲突，请核对。");
        }
        String warning = "";
        List<MatchResult> periods = matches(PERIOD,timing);
        MatchResult period = periods.isEmpty() ? null : periods.get(0);
        boolean estimatedEvent = false;
        if (d != null && date == null) warning = "日期无效，请核对。";
        else if (period != null && (periods.size() > 1 || t != null && (period.start() < t.start() || period.end() > t.end()))) {
            warning = "时段和时刻有冲突，请核对。";
            clock = null;
        } else if (t != null) {
            if (clock == null) warning = "时刻无效，请核对。";
            else if (d == null) warning = "请补充日期并核对时刻。";
            else if (ESTIMATE.matcher(t.group()).find()) warning = "时刻为估算值，请核对。";
            else if (t.group(1) == null && clock.getHour() > 0 && clock.getHour() < 12 && !t.group().contains(":"))
                warning = "请核对是上午还是下午。";
        } else if (UNCERTAIN.matcher(timing).find() || period != null && d == null) {
            warning = "时刻不明确，请核对。";
        } else if (period != null) {
            String context = heading.isEmpty() ? s : heading + " " + s;
            if (!work && estimateEvent(context)) {
                estimatedEvent = true;
                clock = LocalTime.of(approximateHour(period.group()), 0);
                warning = "时刻按 " + clock.format(CLOCK) + " 估算，请核对。";
                t = period;
            } else {
                // Retain the object of "发会议通知" even if the model only extracted "会议".
                if (EVENT_TASK.matcher(s).find()) title = "";
                if (!title.isEmpty()) title = keepPeriod(title,s);
                else if (period.group().length() == 1) {
                    // The date token consumes only 今/明 in 今晚 and 明早.
                    s = s.substring(0,period.end()) + "上" + s.substring(period.end());
                }
            }
        }
        if (date != null && (clock == null ? date.isBefore(today) : date.atTime(clock).isBefore(now)))
            warning = "该时间已过，请核对。";
        if (title.isEmpty()) {
            String candidate = s;
            if (date != null) {
                if (interval) candidate = candidate.substring(0,t.end()) + candidate.substring(clocks.get(1).end());
                if (clock != null && t.start() > d.start()) {
                    // Remove the separator between adjacent fields, including a space added by normalizeDates.
                    int start = candidate.substring(d.end(), t.start()).trim().isEmpty() ? d.end() : t.start();
                    candidate = candidate.substring(0,start) + candidate.substring(t.end());
                }
                candidate = without(candidate,d);
                if (clock != null && t.start() < d.start()) candidate = without(candidate,t);
            }
            title = cleanTitle(candidate);
            if (title.isEmpty()) warning = "未识别到任务内容，请填写名称。";
        }
        return new Result(source,title,date,clock,location,warning,estimatedEvent);
    }
}
