using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskCard
{
    // Linear-chain CRF, tag order O, B-title, I-title, B-date, I-date,
    // B-time, I-time, B-place, I-place. All learned parameters are embedded.
    internal static partial class NoticeFieldModel
    {
        private const int Count = 9, Unit = 2048;
        private static readonly Dictionary<string, short[]> weights;
        private static readonly short[,] edges = new short[Count, Count];

        static NoticeFieldModel()
        {
            using (var memory = new MemoryStream(Convert.FromBase64String(Encoded)))
            using (var zip = new GZipStream(memory, CompressionMode.Decompress))
            using (var input = new BinaryReader(zip, Encoding.UTF8))
            {
                int n = input.ReadInt32();
                weights = new Dictionary<string, short[]>(n, StringComparer.Ordinal);
                for (int a = 0; a < Count; a++)
                    for (int b = 0; b < Count; b++) edges[a, b] = input.ReadInt16();
                for (int i = 0; i < n; i++)
                {
                    string key = Encoding.UTF8.GetString(input.ReadBytes(input.ReadByte()));
                    var row = new short[Count];
                    for (int y = 0; y < Count; y++) row[y] = input.ReadInt16();
                    weights.Add(key, row);
                }
            }
        }

        internal sealed class Result
        {
            internal readonly string[] Values = { "", "", "", "" };
            // The margin is a Viterbi score difference, not a probability.
            internal readonly double[] Margins = new double[4];
            internal readonly int[] Spans = new int[4];

            internal string Single(int index, double minMargin)
            {
                return Spans[index] == 1 && Margins[index] >= minMargin ? Values[index].Trim() : "";
            }
        }

        private static char Token(char c)
        {
            if (c >= '0' && c <= '9') return '0';
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) return 'a';
            if (c == ' ') return '_';
            return c == ':' ? '：' : c;
        }

        private static char Shape(char c)
        {
            if (c == '0') return 'D';
            if (c == 'a') return 'L';
            if ("零〇一二三四五六七八九十两".IndexOf(c) >= 0) return 'N';
            if ("年月日号时点分周上下早晚午半天".IndexOf(c) >= 0) return c;
            return c >= '\u4e00' && c <= '\u9fff' ? 'H' : c;
        }

        private static void Add(int[,] scores, int i, string key)
        {
            short[] row;
            if (weights.TryGetValue(key, out row))
                for (int y = 0; y < Count; y++) scores[i, y] += row[y];
        }

        private static readonly string[] Keys = BuildKeys();
        private static string[] BuildKeys()
        {
            var list = new List<string>();
            foreach (var prefix in new [] { "w", "s" })
                for (int d = 1; d <= 3; d++)
                    for (int k = d == 3 ? -3 : -2; k <= 3 - d; k++)
                        list.Add(prefix + d + (k + 3));
            return list.ToArray();
        }

        private static int[,] Emissions(string text)
        {
            int n = text.Length;
            var tokens = ("^^^" + text + "$$$").ToCharArray();
            var shapes = new char[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
            {
                tokens[i] = Token(tokens[i]);
                shapes[i] = Shape(tokens[i]);
            }
            var scores = new int[n, Count];
            for (int i = 0; i < n; i++)
            {
                Add(scores, i, "bias");
                foreach (string key in Keys)
                {
                    var buffer = key[0] == 'w' ? tokens : shapes;
                    Add(scores, i, key + new string(buffer, i + (key[2] - '0'), key[1] - '0'));
                }
            }
            return scores;
        }

        internal static Result Predict(string source)
        {
            var result = new Result();
            if (String.IsNullOrWhiteSpace(source) || source.Length > 4096) return result;
            string text = Regex.Replace(source.Normalize(NormalizationForm.FormKC), @"\s+", " ").Trim();
            int n = text.Length;
            if (n == 0 || n > 4096) return result;
            var emissions = Emissions(text);
            var best = new long[n, Count];
            var prev = new int[n, Count];
            for (int y = 0; y < Count; y++) best[0, y] = emissions[0, y];
            for (int i = 1; i < n; i++)
            {
                for (int y = 0; y < Count; y++)
                {
                    long score = long.MinValue;
                    for (int a = 0; a < Count; a++)
                    {
                        long next = best[i - 1, a] + edges[a, y];
                        if (next > score) { score = next; prev[i, y] = a; }
                    }
                    best[i, y] = score + emissions[i, y];
                }
            }
            var tags = new int[n];
            for (int y = 1; y < Count; y++)
                if (best[n - 1, y] > best[n - 1, tags[n - 1]]) tags[n - 1] = y;
            for (int i = n - 1; i > 0; i--) tags[i - 1] = prev[i, tags[i]];

            // Best competing path at each position, for conservative extraction.
            var gaps = new double[n];
            var tail = new long[Count];
            var temp = new long[Count];
            long optimum = best[n - 1, tags[n - 1]];
            for (int i = n - 1; i >= 0; i--)
            {
                long alternative = long.MinValue;
                for (int y = 0; y < Count; y++)
                {
                    if (y != tags[i]) alternative = Math.Max(alternative, best[i, y] + tail[y]);
                    long m = long.MinValue;
                    for (int b = 0; b < Count; b++) m = Math.Max(m, tail[b] + edges[y, b] + emissions[i, b]);
                    temp[y] = m;
                }
                gaps[i] = (optimum - alternative) / (double)Unit;
                var swap = temp; temp = tail; tail = swap;
            }

            for (int i = 0; i < n;)
            {
                if (tags[i] == 0) { i++; continue; }
                int start = i, field = (tags[i] - 1) / 2;
                double margin = gaps[i++];
                while (i < n && tags[i] == field * 2 + 2) margin = Math.Min(margin, gaps[i++]);
                if (result.Spans[field]++ != 0) result.Values[field] += "|";
                result.Values[field] += text.Substring(start, i - start);
                result.Margins[field] = margin;
            }
            return result;
        }
    }
}
