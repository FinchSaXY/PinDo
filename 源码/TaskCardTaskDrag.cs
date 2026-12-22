using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private const string TaskCardDragFormat = "DeskCard.TaskCard";
        private TaskCardDragSession activeTaskCardDrag;
        private TaskDropAdorner taskDropMarker;
        private AdornerLayer taskDropLayer;

        private void AttachTaskCardDrag(FrameworkElement frame, TaskItem item, TaskItem parent)
        {
            bool pressed = false;
            Point pressPoint = new Point();
            frame.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var source = e.OriginalSource as DependencyObject;
                pressed = !IsBackgroundMode && activeTaskCardDrag == null &&
                    ReferenceEquals(WorkItemAncestor(source), frame);
                if (!pressed)
                    return;

                pressPoint = e.GetPosition(this);
                if (!HasCardButton(source, frame))
                    pressed = frame.CaptureMouse();
            };
            frame.PreviewMouseLeftButtonUp += delegate
            {
                pressed = false;
                if (frame.IsMouseCaptured)
                    frame.ReleaseMouseCapture();
            };
            frame.LostMouseCapture += delegate { pressed = false; };
            frame.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!pressed || !PassedCategoryDragThreshold(e, pressPoint))
                    return;

                pressed = false;
                if (frame.IsMouseCaptureWithin)
                    Mouse.Capture(null);
                e.Handled = true;
                BeginTaskCardDrag(frame, item, parent);
            };
            AttachTaskDropTarget(frame, item, parent, null);
        }

        private void AttachTaskCategoryTarget(FrameworkElement target, string categoryId)
        {
            if (!String.IsNullOrEmpty(categoryId))
                AttachTaskDropTarget(target, null, null, categoryId);
        }

        private void BeginTaskCardDrag(FrameworkElement source, TaskItem item, TaskItem parent)
        {
            var session = new TaskCardDragSession(item, parent);
            activeTaskCardDrag = session;
            DragDropEffects result;
            try
            {
                result = DragDrop.DoDragDrop(source, new DataObject(TaskCardDragFormat, session.Token),
                    DragDropEffects.Move);
            }
            finally
            {
                activeTaskCardDrag = null;
                ClearTaskDropMarker();
            }

            TaskCardDrop drop = session.Drop;
            if (result == DragDropEffects.Move && drop != null)
                CommitTaskCardDrop(item, parent, drop.Target, drop.Parent, drop.CategoryId, drop.After);
        }

        private void AttachTaskDropTarget(FrameworkElement element, TaskItem target, TaskItem parent, string categoryId)
        {
            element.AllowDrop = true;
            DragEventHandler position = delegate(object sender, DragEventArgs e)
            {
                TaskCardDragSession session = GetActiveTaskCardDrag(e);
                if (session == null || !HandlesTaskDrop(e, element, session, parent))
                    return;

                bool canDrop = CanPlaceTaskCard(session, target, parent);
                if (canDrop)
                    ShowTaskDropMarker(element, target == null ? (bool?)null : TaskDropAfter(element, e));
                else
                    ClearTaskDropMarker();
                e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            element.AddHandler(PreviewDragEnterEvent, position, true);
            element.AddHandler(PreviewDragOverEvent, position, true);
            element.PreviewDragLeave += delegate
            {
                if (taskDropMarker != null && ReferenceEquals(taskDropMarker.AdornedElement, element))
                    ClearTaskDropMarker();
            };
            element.AddHandler(PreviewDropEvent, new DragEventHandler(delegate(object sender, DragEventArgs e)
            {
                TaskCardDragSession session = GetActiveTaskCardDrag(e);
                if (session == null || !HandlesTaskDrop(e, element, session, parent))
                    return;

                ClearTaskDropMarker();
                bool canDrop = CanPlaceTaskCard(session, target, parent);
                session.Drop = canDrop
                    ? new TaskCardDrop(target, parent, categoryId, target == null || TaskDropAfter(element, e))
                    : null;
                e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            }), true);
        }

        private TaskCardDragSession GetActiveTaskCardDrag(DragEventArgs e)
        {
            TaskCardDragSession session = activeTaskCardDrag;
            if (session == null || !e.Data.GetDataPresent(TaskCardDragFormat, false))
                return null;
            return String.Equals(e.Data.GetData(TaskCardDragFormat, false) as string, session.Token,
                StringComparison.Ordinal) ? session : null;
        }

        private static bool CanPlaceTaskCard(TaskCardDragSession session, TaskItem target, TaskItem parent)
        {
            return !ReferenceEquals(session.Moving, target) && ReferenceEquals(session.Parent, parent) &&
                (session.Parent == null || target != null);
        }

        private static bool HandlesTaskDrop(DragEventArgs e, FrameworkElement element, TaskCardDragSession session,
            TaskItem targetParent)
        {
            // A child needs its own drop handler. A root card can target the enclosing root.
            if (session.Parent == null)
                return targetParent == null;

            Border nearest = WorkItemAncestor(e.OriginalSource as DependencyObject);
            return nearest == null || ReferenceEquals(nearest, element);
        }

        private static bool TaskDropAfter(FrameworkElement target, DragEventArgs e)
        {
            return e.GetPosition(target).Y >= target.ActualHeight / 2;
        }

        private static Border WorkItemAncestor(DependencyObject source)
        {
            while (source != null)
            {
                var border = source as Border;
                if (border != null && border.Name == "CategorySurface")
                    return border;

                source = TaskDragParent(source);
            }
            return null;
        }

        private static bool HasCardButton(DependencyObject source, FrameworkElement frame)
        {
            while (source != null && !ReferenceEquals(source, frame))
            {
                if (source is ButtonBase)
                    return true;
                source = TaskDragParent(source);
            }
            return false;
        }

        private static DependencyObject TaskDragParent(DependencyObject source)
        {
            DependencyObject parent = source is Visual ? VisualTreeHelper.GetParent(source) : null;
            return parent ?? LogicalTreeHelper.GetParent(source);
        }

        private bool CommitTaskCardDrop(TaskItem moving, TaskItem movingParent, TaskItem target, TaskItem targetParent,
            string destinationId, bool after)
        {
            if (moving == null || ReferenceEquals(moving, target) || !ReferenceEquals(movingParent, targetParent))
                return false;

            if (movingParent != null)
            {
                if (target == null || !TaskOrdering.MoveStep(movingParent, moving, target, after))
                    return false;
                SaveAndRender();
                return true;
            }

            if (!items.Contains(moving) || (target != null && !items.Contains(target)))
                return false;

            string id = target == null ? destinationId : CategoryOf(target).Id;
            CategoryDefinition destination = categoryColors.Options().FirstOrDefault(category => category.Id == id);
            if (destination == null)
                return false;

            bool changingCategory = CategoryOf(moving).Id != destination.Id;
            if (changingCategory && !AppDialog.Confirm(this, "更改分类",
                "将「" + moving.Title + "」移动到「" + destination.Name + "」？", "确认移动",
                moving.Steps.Count > 0 ? "所有子任务也会改用「" + destination.Name + "」分类。" : null))
                return false;

            if (!TaskOrdering.MoveRoot(items, categoryColors, statuses, moving, target, destination.Id, after))
                return false;
            if (changingCategory && !InCategory(moving))
                categorySelection.Reveal(destination.Id);
            SaveAndRender();
            return true;
        }

        private void ShowTaskDropMarker(FrameworkElement target, bool? after)
        {
            if (taskDropMarker == null || !ReferenceEquals(taskDropMarker.AdornedElement, target))
            {
                ClearTaskDropMarker();
                taskDropLayer = AdornerLayer.GetAdornerLayer(target);
                if (taskDropLayer == null)
                    return;
                taskDropMarker = new TaskDropAdorner(target);
                taskDropLayer.Add(taskDropMarker);
            }
            taskDropMarker.SetPosition(after);
        }

        private void ClearTaskDropMarker()
        {
            if (taskDropMarker != null)
                taskDropLayer.Remove(taskDropMarker);
            taskDropMarker = null;
            taskDropLayer = null;
        }

        private sealed class TaskCardDragSession
        {
            public readonly string Token = Guid.NewGuid().ToString("N");
            public readonly TaskItem Moving;
            public readonly TaskItem Parent;
            public TaskCardDrop Drop;

            public TaskCardDragSession(TaskItem moving, TaskItem parent)
            {
                Moving = moving;
                Parent = parent;
            }
        }

        private sealed class TaskCardDrop
        {
            public readonly TaskItem Target;
            public readonly TaskItem Parent;
            public readonly string CategoryId;
            public readonly bool After;

            public TaskCardDrop(TaskItem target, TaskItem parent, string categoryId, bool after)
            {
                Target = target;
                Parent = parent;
                CategoryId = categoryId;
                After = after;
            }
        }

        private sealed class TaskDropAdorner : Adorner
        {
            private static readonly Pen Edge = CreatePen(Brushes.White, 3.5);
            private static readonly Pen Mark = CreatePen(TaskEditor.Brush(0x21756F), 2);
            private bool? after;

            public TaskDropAdorner(UIElement target) : base(target)
            {
                IsHitTestVisible = false;
            }

            public void SetPosition(bool? value)
            {
                if (after != value)
                {
                    after = value;
                    InvalidateVisual();
                }
            }

            protected override void OnRender(DrawingContext drawing)
            {
                double width = AdornedElement.RenderSize.Width;
                double height = AdornedElement.RenderSize.Height;
                if (width < 5 || height < 5)
                    return;

                if (after.HasValue)
                {
                    double y = after.Value ? height - 2 : 2;
                    var begin = new Point(4, y);
                    var end = new Point(width - 4, y);
                    drawing.DrawLine(Edge, begin, end);
                    drawing.DrawLine(Mark, begin, end);
                }
                else
                {
                    var bounds = new Rect(2, 2, width - 4, height - 4);
                    drawing.DrawRoundedRectangle(null, Edge, bounds, 7, 7);
                    drawing.DrawRoundedRectangle(null, Mark, bounds, 7, 7);
                }
            }

            private static Pen CreatePen(Brush brush, double thickness)
            {
                var pen = new Pen(brush, thickness)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                pen.Freeze();
                return pen;
            }
        }
    }
}
