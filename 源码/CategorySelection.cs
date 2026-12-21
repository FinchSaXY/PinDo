using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskCard
{
    internal sealed class CategorySelection
    {
        private static readonly StringComparer Comparison = StringComparer.OrdinalIgnoreCase;
        private readonly List<string> pins;

        internal bool ShowAll { get; private set; }
        internal string TemporaryId { get; private set; }
        internal IReadOnlyList<string> PinnedIds { get; private set; }

        internal string PreferredId
        {
            get { return ShowAll ? null : TemporaryId ?? pins.LastOrDefault(); }
        }

        internal CategorySelection(IEnumerable<string> pinnedIds)
        {
            pins = (pinnedIds ?? Enumerable.Empty<string>()).Select(NormalizeId)
                .Where(id => id != null).Distinct(Comparison).ToList();
            PinnedIds = pins.AsReadOnly();
            ShowAll = pins.Count == 0;
        }

        internal bool Includes(string id)
        {
            string normalized = NormalizeId(id);
            return normalized != null &&
                (ShowAll || Comparison.Equals(TemporaryId, normalized) || pins.Contains(normalized, Comparison));
        }

        internal bool IsPinned(string id)
        {
            return pins.Contains(NormalizeId(id), Comparison);
        }

        internal void Select(string id)
        {
            TemporaryId = NormalizeId(id);
            ShowAll = TemporaryId == null;
        }

        internal void RestoreView(bool showAll, string temporaryId)
        {
            TemporaryId = showAll ? null : NormalizeId(temporaryId);
            ShowAll = showAll || (TemporaryId == null && pins.Count == 0);
        }

        internal void TogglePin(string id)
        {
            string normalized = NormalizeId(id);
            if (normalized == null)
                return;

            int index = pins.FindIndex(value => Comparison.Equals(value, normalized));
            if (index < 0)
                pins.Add(normalized);
            else
                pins.RemoveAt(index);

            if (Comparison.Equals(TemporaryId, normalized))
                TemporaryId = null;
            ShowAll = TemporaryId == null && pins.Count == 0;
        }

        private static string NormalizeId(string id)
        {
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        }
    }
}
