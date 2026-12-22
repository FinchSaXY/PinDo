using System;
using System.Runtime.Serialization;

namespace DeskCard
{
    [DataContract]
    internal sealed class WindowLayout
    {
        private const double MaximumSize = 100000;

        [DataMember(IsRequired = true)]
        internal double Left { get; private set; }

        [DataMember(IsRequired = true)]
        internal double Top { get; private set; }

        [DataMember(IsRequired = true)]
        internal double Width { get; private set; }

        [DataMember(IsRequired = true)]
        internal double Height { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        internal double? RestoreTop { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        internal double? RestoreHeight { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        internal string BoardTitle { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        internal int? BackgroundTransparency { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        internal bool DisableRightClick { get; set; }

        // Local to this board and computer. Older layouts have no muted categories.
        [DataMember(EmitDefaultValue = false)]
        internal int MutedReminders { get; set; }

        internal WindowLayout(double left, double top, double width, double height)
            : this(left, top, width, height, null, null)
        {
        }

        internal WindowLayout(double left, double top, double width, double height, double? restoreTop, double? restoreHeight,
            string boardTitle = null)
            : this(left, top, width, height, restoreTop, restoreHeight, boardTitle, null)
        {
        }

        internal WindowLayout(double left, double top, double width, double height, double? restoreTop, double? restoreHeight,
            string boardTitle, int? backgroundTransparency)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            RestoreTop = restoreTop;
            RestoreHeight = restoreHeight;
            BoardTitle = boardTitle;
            BackgroundTransparency = backgroundTransparency;
        }

        internal bool IsValid
        {
            get
            {
                return IsFinite(Left) && IsFinite(Top) &&
                    Width >= 1 && Width <= MaximumSize && Height >= 1 && Height <= MaximumSize;
            }
        }

        internal bool HasVerticalRestore
        {
            get
            {
                return RestoreTop.HasValue && IsFinite(RestoreTop.Value) &&
                    RestoreHeight.HasValue && RestoreHeight.Value >= 1 && RestoreHeight.Value <= MaximumSize;
            }
        }

        internal bool Matches(WindowLayout other)
        {
            return other != null && Left == other.Left && Top == other.Top && Width == other.Width &&
                Height == other.Height && RestoreTop == other.RestoreTop && RestoreHeight == other.RestoreHeight &&
                String.Equals(BoardTitle, other.BoardTitle, StringComparison.Ordinal) &&
                BackgroundTransparency == other.BackgroundTransparency && DisableRightClick == other.DisableRightClick &&
                MutedReminders == other.MutedReminders;
        }

        private static bool IsFinite(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }
    }
}
