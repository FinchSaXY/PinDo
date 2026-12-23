using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskCard
{
    internal static class TaskOrdering
    {
        internal static IEnumerable<TaskItem> InDisplayOrder(IEnumerable<TaskItem> tasks, StatusProfile statuses)
        {
            // Completion only changes the view. Stable ordering keeps each section's original ranks.
            return InRankOrder(tasks).OrderBy(item => statuses.DisplayStatus(item).Kind == WorkState.Done);
        }

        private static IEnumerable<TaskItem> InRankOrder(IEnumerable<TaskItem> tasks)
        {
            var byRank = tasks.ToLookup(item => item.ManualOrder.HasValue);
            var automatic = byRank[false].OrderByDescending(item => item.Priority)
                .ThenBy(item => item.DueDate ?? DateTime.MaxValue);
            var manual = byRank[true].OrderBy(item => item.ManualOrder.Value);
            return automatic.Concat(manual);
        }

        internal static bool MoveRoot(List<TaskItem> items, CategoryColorProfile categories, StatusProfile statuses,
            TaskItem moving, TaskItem target, string destinationId, bool after)
        {
            if (items == null || categories == null || statuses == null || moving == null || !items.Contains(moving) ||
                categories.IsRemoved(moving) || moving == target || string.IsNullOrWhiteSpace(destinationId))
                return false;

            string requestedId = destinationId.Trim();
            var destination = categories.Options().FirstOrDefault(category =>
                string.Equals(category.Id, requestedId, StringComparison.OrdinalIgnoreCase));
            if (destination == null)
                return false;

            var group = InRankOrder(items.Where(item => !categories.IsRemoved(item) &&
                categories.Resolve(item.Category, item.CategoryId).Id == destination.Id)).ToList();
            if (target != null && !group.Contains(target))
                return false;
            bool changesCategory = categories.Resolve(moving.Category, moving.CategoryId).Id != destination.Id;
            if (changesCategory) group.Add(moving);

            // Reorder only the slots for this section. Reopening a completed card should
            // restore its position even if the user dragged other cards meanwhile.
            bool done = statuses.DisplayStatus(moving).Kind == WorkState.Done;
            var slots = new List<int>();
            var peers = new List<TaskItem>();
            for (int i = 0; i < group.Count; i++)
            {
                if ((statuses.DisplayStatus(group[i]).Kind == WorkState.Done) != done) continue;
                slots.Add(i);
                peers.Add(group[i]);
            }
            int targetIndex = target == null ? peers.Count : peers.IndexOf(target);
            // A drop across the divider stays on the moving card's side.
            if (targetIndex < 0) targetIndex = done ? 0 : peers.Count;
            else if (target != null && after) targetIndex++;
            if (!MoveAt(peers, moving, targetIndex) && !changesCategory)
                return false;
            for (int i = 0; i < slots.Count; i++)
                group[slots[i]] = peers[i];

            if (changesCategory)
            {
                ApplyCategory(moving, destination);
                moving.CategoryFeedback = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }

            for (int index = 0; index < group.Count; index++)
                group[index].ManualOrder = index;

            return true;
        }

        internal static bool MoveStep(TaskItem parent, TaskItem moving, TaskItem target, bool after)
        {
            if (parent == null || parent.Steps == null || moving == null ||
                target == null || !parent.Steps.Contains(moving))
                return false;

            int targetIndex = parent.Steps.IndexOf(target);
            return targetIndex >= 0 && MoveAt(parent.Steps, moving, targetIndex + (after ? 1 : 0));
        }

        private static bool MoveAt(List<TaskItem> list, TaskItem moving, int targetIndex)
        {
            int source = list.IndexOf(moving);
            if (source >= 0)
            {
                if (source < targetIndex)
                    targetIndex--;
                if (source == targetIndex)
                    return false;

                list.RemoveAt(source);
            }

            list.Insert(targetIndex, moving);
            return true;
        }

        internal static void ApplyCategory(TaskItem item, CategoryDefinition destination)
        {
            foreach (TaskItem task in item.SelfAndDescendants())
            {
                task.Category = destination.BaseCategory;
                task.CategoryId = destination.IsCustom ? destination.Id : null;
            }
        }
    }
}
