using System;
using System.Globalization;
using System.IO;

namespace DeskCard
{
    // Compare final title and location with human labels, after all safety
    // checks and legacy fallback logic. No user's task file is opened.
    internal static class CheckNotices
    {
        public static int Main(string[] args)
        {
            DateTime anchor = new DateTime(2026, 1, 5, 9, 0, 0);
            int total = 0, title = 0, place = 0, known = 0, empty = 0, missing = 0;
            int same = 0, wrong = 0;
            foreach (string line in File.ReadLines(args[0]))
            {
                string[] row = line.Split('\t');
                var prediction = NoticeFieldModel.Predict(row[1]);
                for (int i = 0; i < 4; i++)
                {
                    if (prediction.Values[i] == row[6+i]) same++;
                    else wrong++;
                }
                if (row[0] != "test") continue;
                string warning;
                var item = QuickTaskParser.Parse(row[1], anchor, out warning);
                if (item.SourceText != row[1] || item.State != WorkState.Doing ||
                    item.ReminderEnabled && (!item.DueDate.HasValue || String.IsNullOrEmpty(item.DueTime)) ||
                    String.IsNullOrWhiteSpace(item.Title))
                    throw new InvalidDataException("incomplete result");
                total++;
                if (item.Title == row[2]) title++;
                if (row[5].Length == 0)
                {
                    missing++;
                    if (String.IsNullOrEmpty(item.Location)) empty++;
                }
                else
                {
                    known++;
                    if (item.Location == row[5]) place++;
                }
            }
            Console.WriteLine("Python / C# exact field matches {0}/{1}", same, same + wrong);
            Console.WriteLine("Windows parser, reference {0}, test titles {1}/{2}, places {3}/{4}, no venue {5}/{6}",
                anchor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), title, total, place, known, empty, missing);
            return total == 0 || wrong != 0 ? 1 : 0;
        }
    }
}
