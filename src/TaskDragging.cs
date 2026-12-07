using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private const string PendingTaskDragFormat = "WorkDesk.PendingTask";
        private WorkItem draggingTask;
        private TaskDropAdorner taskDropMarker;
        private AdornerLayer taskDropLayer;
        private long lastTaskDragScroll;

        private bool CanDragInTaskFilter
        {
            get { return page == DeskPage.Desk && (filter == TaskFilter.Pending || filter == TaskFilter.Today); }
        }

        private static bool IsTaskRowButton(Border card, DependencyObject source)
        {
            while (source != null && source != card)
            {
                if (source is ButtonBase) return true;
                var text = source as FrameworkContentElement;
                source = text != null ? text.Parent :
                    (source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source));
            }
            return false;
        }

        private void WirePendingTaskDrag(Border card, WorkItem item, bool nested)
        {
            if (!CanDragInTaskFilter) return;
            card.AllowDrop = true;
            const string instructions = "拖到行的上沿或下沿可排序，拖到普通事项的中间可设为子事项。将子事项拖到普通事项的上沿或下沿可提出来。";
            card.ToolTip = instructions;
            AutomationProperties.SetHelpText(card, instructions);
            Point? pressed = null;
            bool dragged = false;
            card.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                dragged = false;
                pressed = IsTaskRowButton(card, e.OriginalSource as DependencyObject) ? (Point?)null : e.GetPosition(card);
            };
            card.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                pressed = null;
                if (dragged) e.Handled = true;
            };
            card.PreviewMouseMove += delegate(object sender, MouseEventArgs e) {
                if (e.LeftButton != MouseButtonState.Pressed) pressed = null;
                if (!pressed.HasValue || draggingTask != null || !CanDragInTaskFilter) return;
                Point position = e.GetPosition(card);
                if (Math.Abs(position.X - pressed.Value.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(position.Y - pressed.Value.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = null;
                dragged = true;
                draggingTask = item;
                lastTaskDragScroll = 0;
                e.Handled = true;
                try { DragDrop.DoDragDrop(card, new DataObject(PendingTaskDragFormat, item.Id), DragDropEffects.Move); }
                finally
                {
                    draggingTask = null;
                    ClearTaskDropMarker();
                }
            };
            card.DragEnter += delegate(object sender, DragEventArgs e) { UpdateTaskDrop(card, item, nested, e, false); };
            card.DragOver += delegate(object sender, DragEventArgs e) { UpdateTaskDrop(card, item, nested, e, false); };
            card.DragLeave += delegate {
                if (taskDropMarker != null && taskDropMarker.AdornedElement == card) ClearTaskDropMarker();
            };
            card.Drop += delegate(object sender, DragEventArgs e) { UpdateTaskDrop(card, item, nested, e, true); };
        }

        private void UpdateTaskDrop(Border card, WorkItem target, bool nested, DragEventArgs e, bool apply)
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (!CanDragInTaskFilter || draggingTask == null ||
                (e.Data.GetData(PendingTaskDragFormat, false) as string) != draggingTask.Id) return;
            if (!apply && ScrollPendingTaskDrag(e)) return;
            double position = e.GetPosition(card).Y / card.ActualHeight;
            var drop = position < 0.3 ? TaskDrop.Before : position > 0.7 ? TaskDrop.After : TaskDrop.Inside;
            if (!state.CanMovePendingTask(draggingTask, target, drop, nested, GroupTaskRows))
            {
                ClearTaskDropMarker();
                return;
            }
            if (!apply)
            {
                e.Effects = DragDropEffects.Move;
                ShowTaskDropMarker(card, drop);
                return;
            }

            ClearTaskDropMarker();
            var next = state.Copy();
            if (!next.MovePendingTask(draggingTask.Id, target.Id, drop, nested, GroupTaskRows, DateTimeOffset.Now) || !Commit(next)) return;
            string parentId = next.FindTask(draggingTask.Id).ParentId;
            if (parentId != null) collapsedSubtasks.Remove(Tuple.Create(filter, parentId));
            e.Effects = DragDropEffects.Move;
            RefreshTaskViews();
            Banner(drop == TaskDrop.Inside ? "已移为子事项。" :
                draggingTask.ParentId != null && parentId == null ? "已移为普通事项。" : "已保存事项顺序。");
        }

        private bool ScrollPendingTaskDrag(DragEventArgs e)
        {
            var scroll = TaskListScroll;
            double y = e.GetPosition(scroll).Y;
            bool up = y < 24 && scroll.VerticalOffset > 0;
            bool down = y > scroll.ActualHeight - 24 && scroll.VerticalOffset < scroll.ScrollableHeight;
            long now = DateTime.UtcNow.Ticks;
            if ((!up && !down) || now - lastTaskDragScroll < TimeSpan.TicksPerMillisecond * 120) return false;
            lastTaskDragScroll = now;
            ClearTaskDropMarker();
            if (up) scroll.LineUp();
            else scroll.LineDown();
            return true;
        }

        private void ShowTaskDropMarker(Border card, TaskDrop drop)
        {
            if (taskDropMarker != null && taskDropMarker.AdornedElement == card && taskDropMarker.Placement == drop) return;
            ClearTaskDropMarker();
            taskDropLayer = AdornerLayer.GetAdornerLayer(card);
            if (taskDropLayer == null) return;
            taskDropMarker = new TaskDropAdorner(card, drop, (Brush)card.FindResource("AccentInk"));
            taskDropLayer.Add(taskDropMarker);
        }

        private void ClearTaskDropMarker()
        {
            if (taskDropMarker == null) return;
            taskDropLayer.Remove(taskDropMarker);
            taskDropMarker = null;
            taskDropLayer = null;
        }

        private sealed class TaskDropAdorner : Adorner
        {
            internal readonly TaskDrop Placement;
            private readonly Pen pen;

            internal TaskDropAdorner(Border card, TaskDrop drop, Brush brush) : base(card)
            {
                Placement = drop;
                pen = new Pen(brush, 2);
                IsHitTestVisible = false;
            }

            protected override void OnRender(DrawingContext drawing)
            {
                Size size = AdornedElement.RenderSize;
                if (size.Width < 2 || size.Height < 2) return;
                if (Placement == TaskDrop.Inside)
                {
                    drawing.DrawRoundedRectangle(null, pen, new Rect(1, 1, size.Width - 2, size.Height - 2), 5, 5);
                    return;
                }
                double y = Placement == TaskDrop.Before ? 1 : size.Height - 1;
                drawing.DrawLine(pen, new Point(1, y), new Point(size.Width - 1, y));
            }
        }
    }
}
