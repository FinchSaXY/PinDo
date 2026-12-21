using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DeskCard
{
    internal static class CheckFields
    {
        internal static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            if (args.Length > 0)
            {
                int count = 0, diffs = 0;
                foreach (string line in File.ReadLines(args[0]))
                {
                    string[] row = line.Split('\t');
                    var r = NoticeFieldModel.Predict(row[1]);
                    for (int i = 0; i < 4; i++)
                    {
                        if (row[6+i] != r.Values[i])
                        {
                            if (diffs++ < 3) Console.WriteLine("Mismatch: " + row[6+i] + " -> " + r.Values[i]);
                        }
                    }
                    count++;
                }
                Console.WriteLine("{0} Python vs C# field predictions, {1} differences", count*4, diffs);
                if (diffs > 0) return 1;
            }
            string example;
            while ((example = Console.ReadLine()) != null && example.Length > 0)
            {
                var r = NoticeFieldModel.Predict(example);
                Console.WriteLine(String.Join(" | ", r.Values.Select((v,i) => v + " " + r.Margins[i].ToString("0.00", CultureInfo.InvariantCulture))));
            }
            return 0;
        }
    }
}
