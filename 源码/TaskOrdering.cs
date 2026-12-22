using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskCard
{
    internal static class TaskOrdering
    {
        internal static IEnumerable<TaskItem> InDisplayOrder(IEnumerable<TaskItem> tasks, StatusProfile statuses)
        {
            var byRank = tasks.ToLookup(item => item.ManualOrder.HasValue);
            var automatic = byRank[false].OrderByDescending(item => item.Priority)
                .ThenBy(item => statuses.DisplayStatus(item).Kind == WorkState.Done)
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

            var group = InDisplayOrder(items.Where(item => !categories.IsRemoved(item) &&
                categories.Resolve(item.Category, item.CategoryId).Id == destination.Id), statuses).ToList();

            int targetIndex = target == null ? group.Count : group.IndexOf(target);
            if (targetIndex < 0)
                return false;
            if (target != null && after)
                targetIndex++;

            bool changesCategory = categories.Resolve(moving.Category, moving.CategoryId).Id != destination.Id;
            if (!MoveAt(group, moving, targetIndex))
                return false;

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
