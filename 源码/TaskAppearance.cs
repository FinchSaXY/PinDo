using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;

namespace DeskCard
{
    internal static class TaskAppearance
    {
        private const double MinimumTextContrast = 4.5;
        private static readonly Color DarkNameInk = Color.FromRgb(0x10, 0x23, 0x26);
        private static readonly double DarkNameInkLuminance = RelativeLuminance(DarkNameInk);

        internal static Color CategoryFill(TaskCategory category)
        {
            switch (category)
            {
                case TaskCategory.Personal: return Color.FromRgb(0xFA, 0xEA, 0xDB);
                case TaskCategory.Research: return Color.FromRgb(0xEE, 0xE5, 0xFB);
                default: return Color.FromRgb(0xE2, 0xF0, 0xFB);
            }
        }

        internal static Color PriorityFill(Priority priority)
        {
            switch (priority)
            {
                case Priority.Urgent: return Color.FromRgb(0xF8, 0xC4, 0xC9);
                case Priority.Medium: return Color.FromRgb(0xF6, 0xDB, 0xA4);
                default: return Color.FromRgb(0xD9, 0xE6, 0xEF);
            }
        }

        internal static string PriorityName(Priority priority)
        {
            switch (priority)
            {
                case Priority.Urgent: return "紧急";
                case Priority.Medium: return "中等";
                default: return "普通";
            }
        }

        internal static Color StateAccent(WorkState state)
        {
            switch (state)
            {
                case WorkState.Doing: return Color.FromRgb(0x1F, 0x7F, 0xAC);
                case WorkState.Waiting: return Color.FromRgb(0xA5, 0x69, 0x19);
                case WorkState.Done: return Color.FromRgb(0x2F, 0x7D, 0x5C);
                default: return Color.FromRgb(0x68, 0x7E, 0x8B);
            }
        }

        internal static Color StateSurface(WorkState state)
        {
            switch (state)
            {
                case WorkState.Doing: return Color.FromRgb(0xD0, 0xE5, 0xFB);
                case WorkState.Waiting: return Color.FromRgb(0xFA, 0xE5, 0xBC);
                case WorkState.Done: return Color.FromRgb(0xCD, 0xE9, 0xD9);
                default: return Color.FromRgb(0xE7, 0xED, 0xF1);
            }
        }

        internal static bool TryParseNameColor(string value, out Color color)
        {
            color = default(Color);
            if (value == null || value.Length != 7 || value[0] != '#')
                return false;

            int rgb = 0;
            for (int index = 1; index < value.Length; index++)
            {
                int digit = "0123456789ABCDEF".IndexOf(char.ToUpperInvariant(value[index]));
                if (digit < 0)
                    return false;
                rgb = (rgb << 4) | digit;
            }

            color = Color.FromRgb((byte)(rgb >> 16), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }

        internal static string NameColorHex(Color color)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }

        internal static Color NameFill(TaskCategory category, string overrideHex)
        {
            Color color;
            return TryParseNameColor(overrideHex, out color) ? color : CategoryFill(category);
        }

        internal static Color NameInk(Color background)
        {
            double luminance = RelativeLuminance(background);
            double whiteContrast = 1.05 / (luminance + .05);
            double darkContrast = (luminance + .05) / (DarkNameInkLuminance + .05);

            if (whiteContrast >= MinimumTextContrast && whiteContrast > darkContrast)
                return Colors.White;
            return darkContrast >= MinimumTextContrast ? DarkNameInk : Colors.Black;
        }

        private static double RelativeLuminance(Color color)
        {
            return .2126 * LinearChannel(color.R) + .7152 * LinearChannel(color.G) + .0722 * LinearChannel(color.B);
        }

        private static double LinearChannel(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
        }

        internal static WorkState RollupState(IEnumerable<WorkState> states)
        {
            bool completed = false;
            bool waiting = false;
            bool pending = false;
            foreach (WorkState state in states)
            {
                switch (state)
                {
                    case WorkState.Doing: return WorkState.Doing;
                    case WorkState.Done: completed = true; break;
                    case WorkState.Waiting: waiting = true; break;
                    default: pending = true; break;
                }
            }

            if (waiting)
                return WorkState.Waiting;
            if (!completed)
                return WorkState.Todo;
            return pending ? WorkState.Doing : WorkState.Done;
        }
    }
}
