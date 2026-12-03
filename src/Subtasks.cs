using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private readonly HashSet<Tuple<TaskFilter, string>> collapsedSubtasks = new HashSet<Tuple<TaskFilter, string>>();
        private string subtaskToReveal;

        private void AppendDashboardRows(Panel rows, IEnumerable<WorkItem> items, DateTimeOffset now, bool grouped,
            ILookup<string, WorkItem> activeChildren)
        {
            var list = items.ToArray();
            var visibleParents = new HashSet<string>(list.Where(item => item.ParentId == null).Select(item => item.Id));
            var children = list.Where(item => item.ParentId != null && visibleParents.Contains(item.ParentId)).ToLookup(item => item.ParentId);
            bool showBranches = list.Any(item => activeChildren[item.Id].Any());
            foreach (var item in list)
            {
                if (item.ParentId != null && visibleParents.Contains(item.ParentId)) continue;
                var visibleChildren = children[item.Id].ToArray();
                var childRows = visibleChildren.Select(child => TaskRow(child, now, null, true, grouped, nested: true, showBranches: showBranches)).ToArray();
                var allChildren = activeChildren[item.Id];
                string note = null;
                Button toggle = null;
                if (allChildren.Any())
                {
                    note = allChildren.Count(child => child.CompletedUtc.HasValue).ToString(Chinese) + "/" +
                        allChildren.Count().ToString(Chinese) + " 子事项";
                    if (childRows.Length != 0) toggle = CreateSubtaskToggle(item, childRows);
                }
                else if (item.ParentId != null)
                {
                    var parent = FindParentForDisplay(item.ParentId);
                    if (parent != null) note = "所属父事项：" + parent.Title;
                }
                var row = TaskRow(item, now, null, true, grouped, subtaskToggle: toggle, relationship: note, showBranches: showBranches);
                rows.Children.Add(row);
                BringNewSubtaskIntoView(item, row);
                for (int i = 0; i < childRows.Length; i++)
                {
                    rows.Children.Add(childRows[i]);
                    BringNewSubtaskIntoView(visibleChildren[i], childRows[i]);
                }
            }
        }

        private WorkItem FindParentForDisplay(string id)
        {
            try { return state.FindTask(id); }
            catch (Exception) { return null; }
        }

        private void BringNewSubtaskIntoView(WorkItem item, Border row)
        {
            if (item.Id != subtaskToReveal) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(row.BringIntoView));
        }

        private Button CreateSubtaskToggle(WorkItem parent, Border[] rows)
        {
            var button = TaskRowButton("M 4,6 L 8,10 L 12,6", "", null);
            var icon = (Path)((Grid)button.Content).Children[0];
            var down = icon.Data;
            var right = Geometry.Parse("M 6,4 L 10,8 L 6,12");
            var key = Tuple.Create(filter, parent.Id);
            Action update = delegate {
                bool expanded = !collapsedSubtasks.Contains(key);
                icon.Data = expanded ? down : right;
                var label = (expanded ? "折叠子事项：" : "展开子事项：") + parent.Title;
                AutomationProperties.SetName(button, label);
                button.ToolTip = label;
                foreach (var row in rows) row.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            };
            button.Click += delegate {
                if (!collapsedSubtasks.Add(key)) collapsedSubtasks.Remove(key);
                update();
            };
            update();
            return button;
        }

        private static Button TaskRowButton(string geometry, string label, RoutedEventHandler click)
        {
            var icon = new Path { Data = Geometry.Parse(geometry), StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            var box = new Grid { Width = 16, Height = 16, IsHitTestVisible = false };
            box.Children.Add(icon);
            var button = new Button { Content = box, Style = Ui.Style("Quiet"), Padding = new Thickness(0),
                MinWidth = 0, MinHeight = 0, Width = 28, Height = 28,
                Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = label };
            icon.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { Source = button });
            AutomationProperties.SetName(button, label);
            if (click != null) button.Click += click;
            return button;
        }

        internal bool ConfirmTaskDeletion(Window owner, WorkItem item)
        {
            string message = "「" + item.Title + "」将从事项清单移除。此操作无法撤销。";
            if (state.HasTaskChildren(item.Id)) message += "\n子事项会保留并转为普通事项。";
            return new DeskPrompt(owner, "删除事项？", message, confirm: "删除事项").ShowDialog() == true;
        }

        internal bool CheckTaskCompletion(Window owner, WorkItem item, DateTime? finished, Action reset = null)
        {
            if (item.CompletedUtc.HasValue == finished.HasValue) return true;
            string heading;
            string message;
            try
            {
                if (finished.HasValue)
                {
                    int archived;
                    int pending = state.UnfinishedTaskChildren(item.Id, out archived);
                    if (pending == 0) return true;
                    heading = "还有 " + pending.ToString(Chinese) + " 项子事项未完成";
                    message = "请先完成全部子事项，再将「" + item.Title + "」标记为已完成。";
                    if (archived > 0) message += "\n其中 " + archived.ToString(Chinese) + " 项需要先从「事项归档」恢复。";
                }
                else
                {
                    var parent = state.FindTask(item.ParentId);
                    if (parent == null || !parent.CompletedUtc.HasValue) return true;
                    heading = "请先将父事项恢复为待办";
                    message = "「" + parent.Title + "」已完成。将它恢复为待办后，再恢复此子事项。";
                    if (parent.ArchivedUtc.HasValue) message += "\n父事项可在「事项归档」中恢复到工作台。";
                }
            }
            catch (Exception ex)
            {
                if (reset != null) reset();
                new DeskPrompt(owner, "无法检查父子事项", "请先检查归档数据是否可以读取。", ex.Message).ShowDialog();
                return false;
            }
            if (reset != null) reset();
            new DeskPrompt(owner, heading, message).ShowDialog();
            return false;
        }
    }
}
