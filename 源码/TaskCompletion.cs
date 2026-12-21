using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskCard
{
    internal static class TaskCompletion
    {
        internal static HashSet<TaskItem> Capture(IEnumerable<TaskItem> items, StatusProfile statuses)
        {
            return new HashSet<TaskItem>(items.SelectMany(item => item.SelfAndDescendants())
                .Where(item => statuses.DisplayStatus(item).Kind == WorkState.Done));
        }

        internal static bool Refresh(IEnumerable<TaskItem> items, StatusProfile statuses,
            HashSet<TaskItem> wasComplete, DateTime today, TaskItem skipSubtree = null)
        {
            bool changed = false;
            foreach (TaskItem item in items)
            {
                if (item == skipSubtree)
                    continue;

                changed |= Refresh(item.Steps, statuses, wasComplete, today, skipSubtree);
                changed |= UpdateDate(item, wasComplete.Contains(item), statuses, today);
            }
            return changed;
        }

        internal static bool UpdateDate(TaskItem item, bool wasComplete, StatusProfile statuses, DateTime today)
        {
            DateTime? date = null;
            if (statuses.DisplayStatus(item).Kind == WorkState.Done)
                date = wasComplete ? item.CompletedDate : today.Date;

            if (date == item.CompletedDate)
                return false;

            item.CompletedDate = date;
            return true;
        }

        internal static DateTime? EffectiveDate(TaskItem item)
        {
            DateTime? latest = null;
            foreach (TaskItem task in item.SelfAndDescendants())
            {
                DateTime? date = task.CompletedDate;
                if (date.HasValue && (!latest.HasValue || date.Value.Date > latest.Value))
                    latest = date.Value.Date;
            }
            return latest;
        }

        internal static bool VisibleInActiveViews(TaskItem item, StatusProfile statuses, DateTime today)
        {
            return statuses.DisplayStatus(item).Kind != WorkState.Done || EffectiveDate(item) == today.Date;
        }
    }
}
