using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskCard
{
    internal static class TaskOrderingTests
    {
        private static readonly StatusProfile Statuses = new StatusProfile();
        private static readonly CategoryColorProfile Categories = new CategoryColorProfile();
        private static int checks, failures;

        private static void Check(bool pass, string message)
        {
            checks++;
            if (pass) return;
            Console.Error.WriteLine("FAIL " + message);
            failures++;
        }

        private static void Expect(IEnumerable<TaskItem> group, string names)
        {
            string actual = String.Join(" ", TaskOrdering.InDisplayOrder(group, Statuses).Select(item => item.Title));
            Check(actual == names, "expected " + names + ", got " + actual);
        }

        private static void MixedOrder()
        {
            var day = new DateTime(2026, 12, 23);
            var early = new TaskItem { Title = "A", DueDate = day, Priority = Priority.Urgent };
            var later = new TaskItem { Title = "B", DueDate = day.AddDays(1), Priority = Priority.Urgent };
            var plain = new TaskItem { Title = "C" };
            var waiting = new TaskItem { Title = "D", State = WorkState.Waiting, ManualOrder = 0 };
            var manual = new TaskItem { Title = "E", State = WorkState.Doing, ManualOrder = 1 };
            var group = new[] { manual, plain, later, waiting, early };
            Expect(group, "A B C D E");
            plain.State = WorkState.Done;
            Expect(group, "A B D E C");
            early.State = WorkState.Done;
            waiting.State = WorkState.Done;
            Expect(group, "B E A C D");
            early.State = plain.State = WorkState.Todo;
            waiting.State = WorkState.Waiting;
            Expect(group, "A B C D E");
            Check(!plain.ManualOrder.HasValue && waiting.ManualOrder == 0 && manual.ManualOrder == 1,
                "checking and reopening keep original ranks");
        }

        private static void EffectiveStatus()
        {
            var archived = Statuses.Add("已归档", "#669988", WorkState.Done);
            var child = new TaskItem { Title = "step", State = WorkState.Done };
            var parent = new TaskItem { Title = "P", Steps = { child }, Expanded = false };
            var custom = new TaskItem { Title = "C", StatusId = archived.Id, ManualOrder = 0 };
            var active = new TaskItem { Title = "A", ManualOrder = 1 };
            var group = new[] { parent, custom, active };
            Expect(group, "A P C");
            child.State = WorkState.Doing;
            Expect(group, "P A C");
        }

        private static void DragAndReopen()
        {
            var a = new TaskItem { Title = "A", ManualOrder = 0 };
            var b = new TaskItem { Title = "B", ManualOrder = 1, State = WorkState.Done };
            var c = new TaskItem { Title = "C", ManualOrder = 2 };
            var group = new List<TaskItem> { a, b, c };
            Expect(group, "A C B");
            Check(!TaskOrdering.MoveRoot(group, Categories, Statuses, c, b, "work", true),
                "dropping the last active task on a completed task is a no-op");
            Check(TaskOrdering.MoveRoot(group, Categories, Statuses, c, a, "work", false),
                "move active task above its peer");
            Expect(group, "C A B");
            b.State = WorkState.Todo;
            Expect(group, "C B A");

            b.State = WorkState.Done;
            Check(TaskOrdering.MoveRoot(group, Categories, Statuses, c, b, "work", false),
                "dropping on completed tasks moves to end of active group");
            Expect(group, "A C B");
            var external = new TaskItem { Title = "X", Category = TaskCategory.Personal, State = WorkState.Done };
            group.Add(external);
            Check(TaskOrdering.MoveRoot(group, Categories, Statuses, external, a, "work", false)
                && external.Category == TaskCategory.Work && external.CategoryFeedback > 0, "cross category");
            Expect(group, "A C X B");
        }

        public static int Main()
        {
            MixedOrder();
            EffectiveStatus();
            DragAndReopen();
            Console.WriteLine("{0}/{1} task ordering checks passed", checks - failures, checks);
            return failures == 0 ? 0 : 1;
        }
    }
}
