using System;
using System.Collections.Generic;

namespace DeskCard
{
    internal static class PersonalCategoryTests
    {
        private static int count;

        private static void Expect(string expected, CategoryColorProfile choices, string title, params TaskItem[] history)
        {
            string id = PersonalCategory.Predict(history, choices, title);
            if (id != expected)
                throw new InvalidOperationException(title + ": expected " + (expected ?? "abstain") + ", got " + (id ?? "abstain"));
            count++;
        }

        private static TaskItem Sample(string title, string id, long feedback)
        {
            var task = new TaskItem { Title = title, CategoryFeedback = feedback };
            if (id == "personal") task.Category = TaskCategory.Personal;
            else if (id == "research") task.Category = TaskCategory.Research;
            else if (id != "work") task.CategoryId = id;
            return task;
        }

        [STAThread]
        public static void Main()
        {
            var choices = new CategoryColorProfile();
            var weekly = choices.Add("编辑部", "#D5EFF1");
            var supplies = choices.Add("补给", "#FAEADB");
            string custom = weekly.Id;
            string supply = supplies.Id;
            var old = Sample("整理霜桥周刊", custom, 0);
            old.State = WorkState.Done;
            Expect(custom, choices, "校对霜桥周刊", old);
            Expect(custom, choices, "更新编辑部排班");
            Expect(null, choices, "整理北岸简报", old);
            Expect(null, choices, "准备资料", Sample("准备资料", custom, 0));
            Expect(null, choices, "202612", Sample("202612", custom, 7));
            Expect(null, choices, null, old);
            Expect(null, choices, "  ", old);
            Expect(null, choices, "霜桥周刊", Sample("霜桥周刊", "missing", 12));
            Expect(custom, choices, "校对霜桥周刊", Sample("整理霜桥周刊", custom.ToUpperInvariant(), 0));
            var oldAuto = Sample("带麦片", "work", 0);
            oldAuto.SourceText = "今晚6点提醒我带麦片";
            Expect(null, choices, "买麦片", oldAuto);
            Expect(null, choices, "买麦片", Sample("带麦片", "personal", -1));
            var corrected = Sample("带麦片", supply, 1810000000001L);
            Expect(supply, choices, "买麦片", oldAuto, corrected);
            Expect(supply, choices, "买一袋燕麦片", corrected);
            Expect(supply, choices, "买麦片", corrected, Sample("带麦片", "personal", -1));
            var changedAgain = Sample("明早拿麦片", "research", 1810000000002L);
            Expect("research", choices, "带麦片", changedAgain, corrected);
            Expect("research", choices, "带麦片", corrected, changedAgain);
            Expect(null, choices, "带麦片", corrected, Sample("买麦片", "work", corrected.CategoryFeedback));
            Expect(null, choices, "带麦片", Sample("带麦片", "work", 0), Sample("拿麦片", "personal", 0));
            Expect(supply, choices, "整理编辑部资料", Sample("编辑部资料", supply, 9));
            Expect(custom, choices, "整理编辑部资料", Sample("编辑部资料", "work", 0));
            Expect(custom, choices, "更新ＱＭＴ周刊", Sample("qmt周刊", custom, 0));
            var first = Sample("星河资料册", custom, 0);
            Expect(null, choices, "星河资料包", first, first, first);
            Expect(custom, choices, "星河资料包", first, Sample("星河资料单", custom, 0));
            Expect(null, choices, "星河资料包", first, Sample("星河资料单", "work", 0));
            Expect(null, choices, "带麦片", old);
            old.Steps.Add(corrected);
            Expect(null, choices, "带麦片", old);
            choices.Update(custom, "出版社", "#FAEADB");
            Expect(custom, choices, "校对霜桥周刊", old);
            Expect(custom, choices, "整理出版社资料");
            Expect(null, choices, "整理编辑部资料");
            choices.Remove(custom);
            Expect(null, choices, "整理霜桥周刊", old);
            Expect(null, choices, "联系出版社");
            Expect(null, new CategoryColorProfile(), "带麦片", corrected);
            Console.WriteLine("PASS {0} personal category checks", count);
        }
    }
}
