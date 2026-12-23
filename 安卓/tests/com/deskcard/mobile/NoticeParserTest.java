package com.deskcard.mobile;

import java.io.BufferedReader;
import java.io.FileInputStream;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.time.LocalDate;
import java.time.LocalDateTime;

public final class NoticeParserTest {
    private static final LocalDate MONDAY = LocalDate.of(2026,12,21);
    private static int checked;
    private static void check(boolean ok, String reason) {
        if (!ok) throw new AssertionError(reason);
        checked++;
    }

    private static void event(String text, String title, String date, String time, String location, int lead) {
        NoticeParser.Result value = NoticeParser.parse(text, MONDAY);
        check(value.title.equals(title), text + " -> title " + value.title);
        check(value.date.equals(date), text + " -> date " + value.date);
        check(value.time.equals(time), text + " -> time " + value.time);
        check(value.location.equals(location), text + " -> place " + value.location);
        check(value.reminderEnabled == (!date.isEmpty() && !time.isEmpty()), text + " -> reminder");
        check(value.leadMinutes == lead, text + " -> lead " + value.leadMinutes);
        check(value.source.equals(text), "source");
    }

    private static void rejected(String input) {
        try {
            NoticeParser.parse(input);
            throw new AssertionError("invalid input accepted");
        } catch (IllegalArgumentException expected) { checked++; }
    }

    private static void calendarDates() {
        LocalDateTime now = LocalDateTime.of(2026,12,23,10,0);
        for (String[] entry : new String[][]{
                {"三月十日","2026-03-10"}, {"十一月二十日","2026-11-20"},
                {"二月二号","2026-02-02"}, {"三月10日","2026-03-10"},
                {"11月二十号","2026-11-20"}, {"十二 月 三十一 日","2026-12-31"},
                {"2028年二月二十九日","2028-02-29"}, {"二〇二七年五月四日","2027-05-04"},
                {"二零二四年二月二十九日","2024-02-29"}, {"二〇二七年5月4号","2027-05-04"}}) {
            String text = entry[0] + "寄合同";
            NoticeParser.Result r = NoticeParser.parseAt(text, now);
            check(r.date.equals(entry[1]) && r.time.isEmpty() && r.title.equals("寄合同"), text + " -> " + r.date);
            check(r.source.equals(text) && !r.reminderEnabled, text + " changed source or enabled reminder");
            check(r.warning.contains("已过") == LocalDate.parse(entry[1]).isBefore(now.toLocalDate()), text + " date warning");
        }
        event("十二月二十三日（周三）下午三点开会","开会","2026-12-23","15:00","",15);
        NoticeParser.Result conflict = NoticeParser.parseAt("十二月二十三日（周四）下午三点开会", now);
        check(!conflict.reminderEnabled && conflict.warning.contains("冲突"), "conflicting calendar date and weekday");
        for (String bad : new String[]{"十三月十日", "二月三十号", "2027年二月二十九日", "四月31日",
                "二〇二七年二月二十九日", "〇〇〇〇年一月一日"}) {
            NoticeParser.Result r = NoticeParser.parseAt(bad + "17:00寄合同", now);
            check(r.date.isEmpty() && !r.reminderEnabled && r.warning.contains("日期无效"), bad + " invalid date");
        }
        event("补上上星期二缺的两张车票。","补上缺的两张车票","2026-12-15","","",0);
        event("上上星期二缺的两张车票","缺的两张车票","2026-12-08","","",0);
        event("下周四十点开会","开会","2026-12-31","10:00","",15);
        for (String text : new String[]{"请把5号电池装进手电筒","乘12号线到地铁站","取17号柜里的包","开20号寄存柜","去8号储物柜拿球拍",
                "11号房少一套床单","快递寄到新民路18号二楼","新民路 18号取件","12号3楼领快递",
                "去五月一号楼", "去5月1号楼", "三月10号线换乘", "12月5号电池采购",
                "三月十点开会","三月十天行程","一个月两天","一百二十天后复查"}) {
            NoticeParser.Result r = NoticeParser.parseAt(text, now);
            check(r.date.isEmpty() && !r.reminderEnabled, text + " -> unexpected date " + r.date);
        }
        event("明天买5号电池","买5号电池","2026-12-22","","",0);
        event("五月一号线上开会","线上开会","2026-05-01","","",0);
        event("12月3号二楼集合","二楼集合","2026-12-03","","",0);
        event("5月1号 电池采购","电池采购","2026-05-01","","",0);
        event("18号八点到机场","到机场","2026-12-18","08:00","",0);
        event("我知道18号八点要到机场","我知道要到机场","2026-12-18","08:00","",0);
        event("中山路18日开放","中山路开放","2026-12-18","","",0);
        String glued = "申请截止2026-12-3017:00,系统里点提交。";
        NoticeParser.Result deadline = NoticeParser.parseAt(glued, now);
        check(deadline.date.equals("2026-12-30") && deadline.time.equals("17:00") && deadline.reminderEnabled
                && deadline.source.equals(glued), "unambiguous adjacent date and clock");
        check(deadline.title.equals("申请截止,系统里点提交"), "separator should not leak into title");
        for (String text : new String[]{"2026-12-317:00", "2026-12-3017:0", "2026-12-3024:00",
                "2026-12-3017:60", "2026-02-3017:00", "2026-12-3017:000", "2026-12-3017:00或18:00"}) {
            NoticeParser.Result r = NoticeParser.parseAt(text + "寄合同", now);
            check(!r.reminderEnabled && !r.warning.isEmpty(), text + " requires review");
        }
    }

    private static void nonDateContexts() {
        LocalDateTime now = LocalDateTime.of(2026,12,23,10,0);
        for (String text : new String[]{"给手柄备一节5号的", "买两节 7号的备用", "收回23号球衣",
                "保存9号小票", "请26号顾客签字", "借阅《今天的故事》", "订购B2024-11-09Z",
                "每周三次练习", "上周四份合同", "适合7-8岁儿童", "取2/3杯清水",
                "记录进度为7/12", "核对比分9-8", "把用量调为原先的1/2", "给明天出版社寄样书",
                "查编号SC-2024-03-22", "查故障代码09-14", "卷宗号为2019/01/13", "编号是06-04-25",
                "检查C2-06车位", "找15-09室", "在9号库", "走19号公路", "去8-11号铺",
                "买2/3英寸接头", "试3/8螺口", "备3-6盒备用", "本周日均出单量", "这周一共三人", "上周三笔记录"}) {
            NoticeParser.Result plain = NoticeParser.parseAt(text, now);
            check(plain.date.isEmpty() && !plain.reminderEnabled, text + " -> unexpected date " + plain.date);
            String dated = text + ",后天15:00再核对";
            NoticeParser.Result mixed = NoticeParser.parseAt(dated, now);
            check(mixed.date.equals("2026-12-25") && mixed.time.equals("15:00")
                    && mixed.reminderEnabled && mixed.source.equals(dated), dated + " lost real date");
        }
        event("明天看《后天》","看《后天》","2026-12-22","","",0);
        event("明天读《凌晨两点》","读《凌晨两点》","2026-12-22","","",0);
        event("订购B2024-11-09Z","订购B2024-11-09Z","","","",0);
        event("查编号SC-2024-03-22","查编号SC-2024-03-22","","","",0);
        event("周五核对工单编号AB-2028-04-06","核对工单编号AB-2028-04-06","2026-12-25","","",0);
        event("周日报到","报到","2026-12-27","","",0);
        event("周一共同确认","共同确认","2026-12-21","","",0);
        event("周三笔试","笔试","2026-12-23","","",0);
        event("周三笔记归档","笔记归档","2026-12-23","","",0);
        event("3/4处理报销","处理报销","2026-03-04","","",0);
        event("9号库存盘点","库存盘点","2026-12-09","","",0);
        check(NoticeParser.parseAt("每周一开会",now).date.equals("2026-12-28"), "weekday followed by an action");
        check(NoticeParser.parseAt("下个月8号房东交钥匙",now).date.equals("2027-01-08"), "landlord following a date");
        check(NoticeParser.parseAt("春节9号出发",now).date.equals("2026-12-09"), "节 without a quantity");
        check(NoticeParser.parseAt("改回原来的6/20",now).date.equals("2026-06-20"), "rescheduling a real date");
    }

    private static void trainingNotices() {
        String name = "2026年网络安全专题培训“数据保护与实践”";
        String place = "东校区图书馆北楼2层报告厅";
        String invite = "根据学院年度计划，现定于12月23日（周三）13:00开展我校" + name + "。";
        String agenda = "一、时间安排\n1.12:45前，各组完成签到、入场\n2.13:00培训正式开始，主持人开场\n"
                + "3.15:00左右，课程结束\n二、地点安排\n" + place;
        String note = "信息中心各位同事：\n" + invite + "\n本次课程将邀请行业专家作专题辅导，安排如下。\n"
                + agenda + "\n三、学习纪律\n如有特殊情况不能参加，请于12月22日16:00前向主管请假。\n"
                + "四、材料要求\n结束后两天内完成线上测验。";
        for (String separator : new String[]{"\n", "\r\n", " ", "", "\u2028"}) {
            event(note.replace("\n", separator),name,"2026-12-23","13:00",place,15);
            event(note.substring(note.indexOf("根据")).replace("\n", separator),
                    name,"2026-12-23","13:00",place,15);
        }
        event(note.replace("如有特殊情况不能参加","请假人员不参加"),name,"2026-12-23","13:00",place,15);
        event(note.replace("如有特殊情况不能参加","因故无法参会者"),name,"2026-12-23","13:00",place,15);
        event(note.replace("请于12月22日16:00前","请提前"),name,"2026-12-23","13:00",place,15);
        event(note.replace("12月23日","12月\n23日").replace("专题培训","专\n题培训"),
                name,"2026-12-23","13:00",place,15);
        event(note.replace("13:00","13:\u200b00").replace("专题培训","专\u200b题培训"),
                name,"2026-12-23","13:00",place,15);
        event(note.replace("我校","我校\n").replace("网络安全","网络\n安全"),
                name,"2026-12-23","13:00",place,15);
        event(note.replace("12月23日","12 月 23 日").replace("13:00","13 ： 00"),
                name,"2026-12-23","13:00",place,15);
        event(note + "按要求做好复习。".repeat(340),name,"2026-12-23","13:00",place,15);
        for (String separator : new String[]{"\n"," ",""}) {
            String program = "关于举办" + name + "的通知\n12月23日（星期三）\n" + agenda;
            event(program.replace("\n",separator),name,"2026-12-23","13:00",place,15);
            String undated = ("关于举办" + name + "的通知\n" + agenda).replace("\n",separator);
            NoticeParser.Result preview = NoticeParser.parse(undated, MONDAY);
            check(preview.title.equals(name) && preview.location.equals(place) && preview.source.equals(undated),
                    "keep heading and venue when a schedule has no date");
            check(preview.date.isEmpty() && preview.time.isEmpty() && !preview.reminderEnabled
                    && preview.warning.contains("13:00") && preview.warning.contains("日期"),
                    "an undated schedule must prompt for a date");
        }
        for (String unsafe : new String[]{note + "\n本次培训已取消。",note + "\n贵单位无需参加此次培训。",
                note + "\n你不参加本次培训。",note.replace("周三","周四"),
                note.replace("2.13:00","2.14:00")}) {
            NoticeParser.Result result = NoticeParser.parse(unsafe, MONDAY);
            check(!result.reminderEnabled && !result.warning.isEmpty(), "ambiguous training requires review");
        }
    }

    public static void main(String[] args) throws Exception {
        rejected("");
        rejected("　 \n");
        rejected(null);
        rejected("测试\u0000文本");
        rejected(new String(new char[4097]).replace('\0','a'));
        event("现定于12月23日（周三）13:00开展我校2026年网络安全专题培训“数据保护与实践”",
                "2026年网络安全专题培训“数据保护与实践”","2026-12-23","13:00","",15);
        event("定于2026/12/22上午10点30分，在东楼3楼302室进行项目研讨会",
                "项目研讨会","2026-12-22","10:30","东楼3楼302室",15);
        event("各位同事，明天上午九点半到图书馆三楼报告厅参加科研诚信宣讲会，请大家准时参加。",
                "科研诚信宣讲会","2026-12-22","09:30","图书馆三楼报告厅",15);
        event("讲座题目：数字资源与开放教育 讲座时间：2027年4月9日 14:30-16:00 讲座地点：图文信息中心南楼3楼308室",
                "数字资源与开放教育","2027-04-09","14:30","图文信息中心南楼3楼308室",15);
        event("明天下午三点半开会","开会","2026-12-22","15:30","",15);
        event("12月23日下午1:30-3:30在学术厅召开项目研讨会","项目研讨会","2026-12-23","13:30","学术厅",15);
        for (String address : new String[]{"中山路56-1号","科技园5号","中山路12号3楼"})
            event("12月23日13:00在" + address + "召开项目研讨会","项目研讨会","2026-12-23","13:00",address,15);
        event("现定于12月23日（本周三）13:00开展我校2026年网络安全专题培训“数据保护与实践”",
                "2026年网络安全专题培训“数据保护与实践”","2026-12-23","13:00","",15);
        event("关于举办网络安全专题培训的通知 时间：12月23日 14:00","网络安全专题培训","2026-12-23","14:00","",15);
        event("会议主题：数字资源与开放教育 会议时间：12月23日 14:30","数字资源与开放教育","2026-12-23","14:30","",15);
        event("各位老师，网络安全专题培训 培训时间：12月23日 14:00","网络安全专题培训","2026-12-23","14:00","",15);
        event("明天下午开会","开会","2026-12-22","13:00","",15);
        event("明天下午开个会","开个会","2026-12-22","13:00","",15);
        event("明天下午参会","参会","2026-12-22","13:00","",15);
        event("明天下午三点开个会","开个会","2026-12-22","15:00","",15);
        event("明天上午收集参会名单","上午收集参会名单","2026-12-22","","",0);
        event("明天下午研发例会","研发例会","2026-12-22","13:00","",15);
        event("会议通知：明天下午开会","会议通知:开会","2026-12-22","13:00","",15);
        event("明天下午交材料","下午交材料","2026-12-22","","",0);
        event("明天下午提交会议材料","下午提交会议材料","2026-12-22","","",0);
        event("后天中午聚餐","中午聚餐","2026-12-23","","",0);
        event("明天下午茶订位","下午茶订位","2026-12-22","","",0);
        event("明天上午参加讲座","参加讲座","2026-12-22","09:00","",15);
        event("明天上午整理会议纪要","上午整理会议纪要","2026-12-22","","",0);
        event("明天下午准备开会","下午准备开会","2026-12-22","","",0);
        event("明天下午确认会议时间","下午确认会议时间","2026-12-22","","",0);
        for (String work : new String[]{"安排会议","处理会议通知","给张老师发会议邀请","给李老师发一份会议通知",
                "更新培训名单","核对讲座PPT","整理会议记录"}) {
            event("明天下午" + work, "下午" + work, "2026-12-22","","",0);
        }
        event("明天下午参加院务会","院务会","2026-12-22","13:00","",15);
        event("明天下午召开院务会","院务会","2026-12-22","13:00","",15);
        event("明天下午按通知参加例会","例会","2026-12-22","13:00","",15);
        event("明天下午开会，请带好材料","开会,请带好材料","2026-12-22","13:00","",15);
        event("明天下午参加材料科学讲座","参加材料科学讲座","2026-12-22","13:00","",15);
        event("明天上午收集院务会参会名单","上午收集院务会参会名单","2026-12-22","","",0);
        event("明早取快递","早上取快递","2026-12-22","","",0);
        event("今晚读书","晚上读书","2026-12-21","","",0);
        event("明天查一点资料","查一点资料","2026-12-22","","",0);
        event("明天补充一点材料","补充一点材料","2026-12-22","","",0);
        for (String quantity : new String[]{"带一点水果","看一点书","买一点东西","喝一点水","做一点练习"}) {
            event("明天" + quantity,quantity,"2026-12-22","","",0);
        }
        event("明天一点半开会","开会","2026-12-22","01:30","",15);
        event("明天下午一点前交材料","交材料","2026-12-22","13:00","",0);
        event("明天整理三点改进措施","整理三点改进措施","2026-12-22","","",0);
        event("明天下午一点材料截止","材料截止","2026-12-22","13:00","",0);
        event("明天下午三点前交材料","交材料","2026-12-22","15:00","",0);
        event("明天下午三点前提交会议材料","提交会议材料","2026-12-22","15:00","",0);
        event("关于召开年度工作会议的通知\n各位同事：\n时间：明天下午\n地点：东楼201会议室",
                "年度工作会议","2026-12-22","13:00","东楼201会议室",15);
        event("关于提交会议材料的通知\n各位同事：\n请大家于明天下午提交会议材料。\n谢谢配合。",
                "下午提交会议材料","2026-12-22","","",0);
        event("下周二晚上七点一刻提交报告","提交报告","2026-12-29","19:15","",0);
        for (String weekday : new String[]{"下个星期四", "下个周四", "下个礼拜四", "下周四"}) {
            event(weekday + "开会","开会","2026-12-31","","",0);
            event(weekday + "下午三点开会","开会","2026-12-31","15:00","",15);
        }
        event("这个星期四开会","开会","2026-12-24","","",0);
        event("上个星期四开会","开会","2026-12-17","","",0);
        event("下下个星期四开会","开会","2027-01-07","","",0);
        event("周四开会","开会","2026-12-24","","",0);
        NoticeParser.Result sunday = NoticeParser.parse("下个星期一开会", MONDAY.plusDays(6));
        check(sunday.date.equals("2026-12-28") && sunday.title.equals("开会"), "next Monday on Sunday");
        NoticeParser.Result sameDay = NoticeParser.parse("下个星期四开会", LocalDate.of(2026,12,31));
        check(sameDay.date.equals("2027-01-07"), "next Thursday across New Year");
        check(!NoticeParser.DATE.matcher("个星期四").matches(),
                "a bare classifier must not become part of the weekday");
        event("今天提交材料","提交材料","2026-12-21","","",0);
        event("明天整理会议纪要","整理会议纪要","2026-12-22","","",0);
        event("明天上午10点到东楼3楼302室领取会议材料","领取会议材料","2026-12-22","10:00","东楼3楼302室",0);
        event("下个月 5 日寄合同","寄合同","2027-01-05","","",0);
        event("今天核对12-24页","核对12-24页","2026-12-21","","",0);
        event("核对发票金额 12.25 元","核对发票金额 12.25 元","","","",0);
        event("请于2026.12.23晚上七点一刻参加年终总结会议。","年终总结会议","2026-12-23","19:15","",15);
        event("周五上午九点开会，请于周四下午五点前提交报名表。","提交报名表","2026-12-24","17:00","",0);
        String[] ambiguous = {
            "定于2026/12/22（周五）上午10点30分召开项目会议", "明天下午三点或上午开会",
            "定于12月23日（本周五）下午1:30-3:30在学术厅召开项目研讨会",
            "明天上午10点召开工作例会，下午三点举行专题研讨会",
            "周四前提交初稿，周五前提交终稿", "2027-02-29 09:00开会", "明天 25:20 培训", "晚上七点开会"
        };
        for (String text : ambiguous) {
            NoticeParser.Result r = NoticeParser.parse(text, MONDAY);
            check(!r.warning.isEmpty() && !r.reminderEnabled, text + " requires review");
        }
        NoticeParser.Result relative = NoticeParser.parseAt("半小时后开会", LocalDateTime.of(2026,12,31,23,45));
        check(relative.date.equals("2027-01-01") && relative.time.equals("00:15"),"relative midnight");
        String longText = new String(new char[4096]).replace('\0','会');
        check(NoticeParser.parse(longText).title.length() <= 120, "title length limit");
        String bulletin = "关于组织云海大学2026年教师基本培训“课程设计”的通知\n\n各单位：\n"
                + "根据学校工作安排，现定于12月23日（周三）13:00开展我校2026年教师基本培训“课程设计”。\n"
                + "届时将邀请专家作“课程创新”专题报告。\n一、时间安排\n"
                + "1.12:50前，各会场完成签到、入场\n2.13:00培训正式开始，主持人开场\n3.15:00左右，培训结束\n"
                + "二、地点安排\n滨江校区教学楼裙楼1楼报告厅\n三、纪律要求\n有特殊情况不能参加的教师需要请假。\n"
                + "四、其他要求\n请各系在两周内组织补课和交流研讨。";
        for (String body : new String[]{bulletin, bulletin.replace("\n","\r\n"), bulletin.replace("\n"," ")})
            event(body, "2026年教师基本培训“课程设计”", "2026-12-23","13:00","滨江校区教学楼裙楼1楼报告厅",15);
        String agenda = "关于举办数据治理工作坊的通知\n各位同事：\n一、时间安排\n12月24日（周四）\n"
                + "上午8:30报到\n上午9:00正式开始\n11:30结束\n二、活动地点：综合楼B203室\n三、注意事项\n请提前到场。";
        event(agenda,"数据治理工作坊","2026-12-24","09:00","综合楼B203室",15);
        String meeting = "关于召开年度工作会议的通知\n各位同事：\n会议时间：12月25日 14:00—16:00\n"
                + "会议地点：东楼201会议室\n参会要求：请各部门于12月22日17:00前提交参会回执。";
        event(meeting,"年度工作会议","2026-12-25","14:00","东楼201会议室",15);
        String work = "关于报送年度总结的通知\n各单位：\n请于12月24日17:00前报送年度总结。\n"
                + "如有疑问请联系办公室，咨询时间为工作日9:00至16:00。";
        event(work,"报送年度总结","2026-12-24","17:00","",0);
        event("关于举办本科生学术论坛的通知\n请各位于12月25日参加本次论坛。\n"
                + "议程安排\n13:30签到，14:00正式开会，17:30散会。\n论坛地点：第一教学楼201室",
                "本科生学术论坛","2026-12-25","14:00","第一教学楼201室",15);
        event("公文写作培训\n各位老师，欢迎参加培训。\n授课日期\n12月22日（星期二）\n"
                + "8:30签到\n9:00正式授课\n11:30结束\n授课地点\n主楼301室",
                "公文写作培训","2026-12-22","09:00","主楼301室",15);
        event("根据有关工作安排，现定于12月23日（周三）13:00开展我校2026年网络安全专题培训“数据保护与实践”。",
                "2026年网络安全专题培训“数据保护与实践”","2026-12-23","13:00","",15);
        event("关于召开工作协调会的通知\n会议时间：后天10:00，请提前签到。\n请于明天16:00前报名。",
                "工作协调会","2026-12-23","10:00","",15);
        event("关于召开部门工作例会的通知\n请大家明天下午准时到场。\n会议时间：3:00\n地点：行政楼大会议室",
                "部门工作例会","2026-12-22","15:00","行政楼大会议室",15);
        event("关于提交经费预算的通知\n请在12月25日17:00前提交经费预算。\n下周二上午10点开评审会，提交人员无需参会。",
                "提交经费预算","2026-12-25","17:00","",0);
        event("关于组织年度技能培训的通知\n上课日期：12月28日\n09:40入场\n10:00 正式授课\n11:30结束\n地点：教学楼204室",
                "年度技能培训","2026-12-28","10:00","教学楼204室",15);
        NoticeParser.Result venues = NoticeParser.parse(meeting+"\n另设分会场：图书馆报告厅。",MONDAY);
        check(venues.location.isEmpty() && venues.warning.contains("地点"),"alternative rooms require review");
        for (String unsafe : new String[]{bulletin+"\n补充通知：本次培训已取消。", bulletin.replace("周三","周二"),
                "关于召开工作协调会的通知\n会议时间：明天10:00\n我处人员无需参加，请互相转告。",
                "关于召开工作协调会的通知\n会议时间待定。\n请于明天16:00前报名，详见附件。",
                "关于召开科研交流会的通知\n各位老师请于明天13:00签到，会议开始时间另行通知。",
                agenda.replace("周四","周五"),
                bulletin.replace("2.13:00","2.14:00"), agenda.replace("上午9:00正式开始",""),
                "各位老师请注意：\n12月23日9:00召开课程建设会议。\n12月24日15:00召开教材评审会议。\n请按时出席。"})
            check(!NoticeParser.parse(unsafe, MONDAY).reminderEnabled,"review required for inconsistent notice");
        trainingNotices();
        calendarDates();
        nonDateContexts();
        System.out.println("PASS Android notice parser, " + checked + " checks");
        if (args.length == 0) return;
        int matches = 0, all = 0, count = 0;
        int test = 0, titles = 0, locations = 0, named = 0, empty = 0, alerts = 0;
        try (BufferedReader input = new BufferedReader(new InputStreamReader(
                new FileInputStream(args[0]), StandardCharsets.UTF_8))) {
            String line;
            while ((line = input.readLine()) != null) {
                String[] row = line.split("\t", -1);
                NoticeFieldModel.Result detected = NoticeFieldModel.predict(row[1]);
                for (int f = 0; f < 4; f++) {
                    if (row[6 + f].equals(detected.values[f])) matches++;
                    all++;
                }
                NoticeParser.Result parsed = NoticeParser.parseAt(row[1], LocalDateTime.of(2026,1,5,9,0));
                check(parsed.source.equals(row[1]) && !parsed.title.isEmpty(), "incomplete preview");
                if (row[0].equals("test")) {
                    test++;
                    if (parsed.title.equals(row[2])) titles++;
                    if (!parsed.warning.isEmpty()) alerts++;
                    if (row[5].isEmpty()) {
                        if (parsed.location.isEmpty()) empty++;
                    } else {
                        named++;
                        if (parsed.location.equals(row[5])) locations++;
                    }
                }
                count++;
            }
        }
        System.out.println("Android / reference matched " + matches + "/" + all + " fields on " + count + " examples");
        System.out.println("Android parser: test titles " + titles + "/" + test + ", places " + locations + "/" + named +
                ", no venue " + empty + "/" + (test-named) + ", warnings incl. past dates " + alerts);
        check(all > 0 && matches == all, "model parity");
    }
}
