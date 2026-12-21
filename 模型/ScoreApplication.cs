using System;
using System.Globalization;
using System.Text;

namespace DeskCard
{
    // Read public validation sentences, never a user board. Evaluate the same
    // path as a saved selection, including clearing a clock without a date.
    internal static class ScoreApplication
    {
        internal static int Main()
        {
            Console.OutputEncoding = Console.InputEncoding = new UTF8Encoding(false);
            var anchor = new DateTime(2026, 1, 5, 9, 0, 0);
            string text;
            while ((text = Console.ReadLine()) != null)
            {
                string warning;
                var task = QuickTaskParser.Parse(text, anchor, out warning);
                string date = task.DueDate.HasValue ? task.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
                string clock = date == "" ? "" : task.DueTime;
                var raw = NoticeFieldModel.Predict(text);
                Console.WriteLine(String.Join("\t", task.Title, date, clock, task.Location ?? "",
                    String.Join("\t", raw.Values), warning));
            }
            return 0;
        }
    }
}
