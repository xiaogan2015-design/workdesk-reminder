using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private readonly HashSet<Tuple<TaskFilter, string>> collapsedSubtasks = new HashSet<Tuple<TaskFilter, string>>();
        private string subtaskToReveal;

        private void AppendDashboardRows(List<DashboardRow> rows, IEnumerable<WorkItem> items, DateTimeOffset now, bool grouped,
            ILookup<string, WorkItem> activeChildren)
        {
            var list = items as WorkItem[] ?? items.ToArray();
            var visibleParents = new HashSet<string>(list.Where(item => item.ParentId == null).Select(item => item.Id));
            var children = list.Where(item => item.ParentId != null && visibleParents.Contains(item.ParentId)).ToLookup(item => item.ParentId);
            bool showBranches = list.Any(item => activeChildren[item.Id].Any());
            foreach (var item in list)
            {
                if (item.ParentId != null && visibleParents.Contains(item.ParentId)) continue;
                var allChildren = activeChildren[item.Id];
                var visibleChildren = children[item.Id];
                if (filter == TaskFilter.Suspended && item.Suspended)
                    visibleChildren = visibleChildren.Concat(allChildren.Where(child => child.CompletedUtc.HasValue)
                        .OrderByDescending(child => child.CompletedUtc));
                bool hasVisibleChildren = visibleChildren.Any();
                var key = Tuple.Create(filter, item.Id);
                bool expanded = hasVisibleChildren && !collapsedSubtasks.Contains(key);
                rows.Add(new DashboardRow("task:" + item.Id, entry => {
                    string note = null;
                    if (allChildren.Any())
                        note = allChildren.Count(child => child.CompletedUtc.HasValue).ToString(Chinese) + "/" +
                            allChildren.Count().ToString(Chinese) + " 子事项";
                    else if (item.ParentId != null)
                    {
                        var parent = FindParentForDisplay(item.ParentId);
                        if (parent != null) note = "所属父事项：" + parent.Title;
                    }
                    var toggle = hasVisibleChildren ? CreateSubtaskToggle(item, key, expanded) : null;
                    var row = TaskRow(item, now, null, true, grouped, subtaskToggle: toggle, relationship: note, showBranches: showBranches);
                    return FrameDashboardTask(row, grouped, entry.LastInGroup);
                }));
                if (!expanded) continue;
                foreach (var child in visibleChildren)
                    rows.Add(new DashboardRow("task:" + child.Id, entry =>
                        FrameDashboardTask(TaskRow(child, now, null, true, grouped, nested: true, showBranches: showBranches),
                            grouped, entry.LastInGroup)));
            }
        }

        private static Border FrameDashboardTask(Border row, bool grouped, bool last)
        {
            if (!grouped) return row;
            if (last) row.BorderThickness = new Thickness(0);
            return TaskGroupBorder(row, false, last);
        }

        private WorkItem FindParentForDisplay(string id)
        {
            try { return state.FindTask(id); }
            catch (Exception) { return null; }
        }

        private Button CreateSubtaskToggle(WorkItem parent, Tuple<TaskFilter, string> key, bool expanded)
        {
            string label = (expanded ? "折叠子事项：" : "展开子事项：") + parent.Title;
            var button = TaskRowButton(expanded ? "M 4,6 L 8,10 L 12,6" : "M 6,4 L 10,8 L 6,12", label, null);
            button.Click += delegate {
                if (!collapsedSubtasks.Add(key)) collapsedSubtasks.Remove(key);
                bool keepFocus = button.IsKeyboardFocusWithin;
                RenderRows(DateTimeOffset.Now, keepFocus ? "task:" + parent.Id : null,
                    (expanded ? "展开子事项：" : "折叠子事项：") + parent.Title);
            };
            return button;
        }

        private static Button RowDeleteButton(string label, RoutedEventHandler click)
        {
            var button = TaskRowButton("M 4,4 L 12,12 M 12,4 L 4,12", label, click);
            button.Foreground = Ui.Color("#A12F49");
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
                    if (parent == null || (!parent.CompletedUtc.HasValue && !parent.Suspended)) return true;
                    heading = "请先将父事项恢复为待办";
                    message = "「" + parent.Title + "」" + (parent.Suspended ? "已挂起" : "已完成") +
                        "。将它恢复为待办后，再恢复此子事项。";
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
