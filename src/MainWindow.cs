using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkDesk
{
    internal sealed partial class MainWindow : Window
    {
        private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        private StateStore store;
        private readonly Grid shell;
        private WorkState state;
        private TaskFilter filter;
        private TaskEditor taskEditor;
        private long clockMinute;
        private bool dashboardDirty;
        private DateTimeOffset dashboardRenderedAt;
        private long dashboardNextChangeUtcTicks;

        public MainWindow(StateStore store, WorkState state)
        {
            this.store = store;
            this.state = state;
            Title = "待办笔记 · WorkDesk";
            Ui.ApplyTypography(state.Appearance);
            SetResourceReference(FontFamilyProperty, "InterfaceFont");
            SetResourceReference(ForegroundProperty, "Ink");
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
            UseLayoutRounding = true;
            Width = Math.Min(1100, SystemParameters.WorkArea.Width);
            Height = Math.Min(745, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(840, SystemParameters.WorkArea.Width);
            MinHeight = Math.Min(530, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            shell = (Grid)Program.LoadXaml("Shell.xaml");
            Content = shell;

            Element<Button>("NewTask").Click += delegate { EditTask(null); };
            var taskList = TaskListScroll;
            taskList.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ClickCount != 2 || page != DeskPage.Desk || taskEditor != null || state.Appearance.DisableDoubleClickCreate) return;
                var rows = Element<ItemsControl>("TaskRows");
                if (taskList.ScrollableHeight > 0) return;
                var last = rows.ItemContainerGenerator.ContainerFromIndex(rows.Items.Count - 1) as FrameworkElement;
                var point = e.GetPosition(taskList);
                if (point.X < 0 || point.X >= taskList.ViewportWidth || point.Y < 0 || point.Y >= taskList.ViewportHeight ||
                    last == null || point.Y <= last.TranslatePoint(new Point(0, last.ActualHeight), taskList).Y) return;
                e.Handled = true;
                EditTask(null);
            };
            Element<Button>("PendingShortcut").Click += delegate { SelectTaskFilter(TaskFilter.Pending, true); };
            Element<Button>("OverdueShortcut").Click += delegate { SelectTaskFilter(TaskFilter.Overdue, true); };
            Element<Button>("CompletedShortcut").Click += delegate { SelectTaskFilter(TaskFilter.Completed, true); };
            InitializeTaskGroupViews();
            InitializePages();
            ApplyWorkspaceAppearance();
            SizeChanged += delegate { UpdateWorkspaceColumns(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (page == DeskPage.Summary && (e.Key == Key.F11 || (e.Key == Key.Escape && summaryFullScreen && !summaryPicker.IsDropDownOpen)))
                {
                    e.Handled = true;
                    SetSummaryFullScreen(!summaryFullScreen);
                }
                else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && page == DeskPage.Desk && taskEditor == null)
                {
                    e.Handled = true;
                    EditTask(null);
                }
            };
            Activated += delegate { RefreshClock(DateTimeOffset.Now); };
            RefreshDashboard();
            if (store.Recovered) Banner("已从上一份有效备份恢复。下次保存将修复主数据文件。");
        }

        internal WorkState State { get { return state; } }
        internal T Element<T>(string name) where T : FrameworkElement { return (T)shell.FindName(name); }
        internal ScrollViewer TaskListScroll
        {
            get
            {
                var rows = Element<ItemsControl>("TaskRows");
                rows.ApplyTemplate();
                return (ScrollViewer)rows.Template.FindName("TaskListScroll", rows);
            }
        }

        internal void ShowWorkspace()
        {
            if (taskEditor != null) { taskEditor.Activate(); return; }
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = summaryFullScreen ? WindowState.Maximized : WindowState.Normal;
            Activate();
            RefreshClock(DateTimeOffset.Now);
        }

        internal void RefreshClock(DateTimeOffset now)
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            if (page == DeskPage.Desk)
            {
                if (dashboardDirty || now.Date != dashboardRenderedAt.Date || now.Offset != dashboardRenderedAt.Offset ||
                    now < dashboardRenderedAt || now.UtcTicks >= dashboardNextChangeUtcTicks) RefreshDashboard(now);
                return;
            }
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (clockMinute == minute) return;
            clockMinute = minute;
            Element<TextBlock>("DateLabel").Text = now.ToString("M月d日 dddd", Chinese);
            if (page == DeskPage.Planning && planningDay != now.Date) RefreshPlanning(now);
        }

        internal void Banner(string message)
        {
            Element<TextBlock>("BannerMessage").Text = message;
            Element<Border>("Banner").Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal bool Commit(WorkState next, bool background = false)
        {
            try
            {
                store.Save(next);
                state = next;
                dashboardDirty = true;
                return true;
            }
            catch (Exception ex)
            {
                var message = "保存失败。请检查数据文件的访问权限和磁盘空间。";
                Banner(message);
                if (!background)
                    new DeskPrompt(this, "无法保存", message, ex.Message + "\n" + store.FilePath).ShowDialog();
                return false;
            }
        }

        internal void RefreshDashboard()
        {
            RefreshDashboard(DateTimeOffset.Now);
        }

        private void RefreshDashboard(DateTimeOffset now)
        {
            var active = state.Tasks.Where(t => !t.ArchivedUtc.HasValue);
            int pending = 0;
            int overdue = 0;
            int finished = 0;
            long nextChange = Int64.MaxValue;
            foreach (var item in active)
            {
                if (item.Suspended) continue;
                if (item.CompletedUtc.HasValue)
                {
                    if (item.CompletedUtc.Value.ToLocalTime().Date == now.Date) finished++;
                    continue;
                }
                pending++;
                if (item.IsOverdue(now.UtcDateTime)) overdue++;
                else if (item.DueUtc.HasValue)
                {
                    long due = item.DueUtc.Value.Ticks;
                    long reminder = due - item.LeadMinutes * TimeSpan.TicksPerMinute;
                    long change = reminder > now.UtcTicks ? Math.Min(reminder, due) : due;
                    nextChange = Math.Min(nextChange, change);
                }
            }
            Element<TextBlock>("DateLabel").Text = now.ToString("M月d日 dddd", Chinese);
            Element<TextBlock>("PendingCount").Text = pending.ToString(Chinese);
            Element<TextBlock>("OverdueCount").Text = overdue.ToString(Chinese);
            Element<TextBlock>("CompletedCount").Text = finished.ToString(Chinese);
            Element<TextBlock>("HeroStatus").Text = pending == 0 ? "当前没有待处理的事项" :
                String.Format(Chinese, "{0} 项待处理，{1} 项已逾期", pending, overdue);
            RefreshSideCards(now.Date);
            RenderFilters();
            RenderRows(now);
            dashboardRenderedAt = now;
            dashboardNextChangeUtcTicks = nextChange;
            dashboardDirty = false;
        }

        private void RenderFilters()
        {
            var labels = new[] { "全部待办", "今日到期", "已逾期", "今日完成", "已完成", "已挂起" };
            var filters = Element<WrapPanel>("Filters");
            if (filters.Children.Count == 0)
            {
                for (int i = 0; i < labels.Length; i++)
                {
                    var choice = (TaskFilter)i;
                    var button = Ui.Button(labels[i], delegate { SelectTaskFilter(choice, false); });
                    button.Margin = new Thickness(0, 0, 6, 4);
                    filters.Children.Add(button);
                }
            }
            for (int i = 0; i < labels.Length; i++)
            {
                var button = (Button)filters.Children[i];
                bool lines = state.Appearance.Layout == WorkspaceStyle.Lines;
                button.Padding = lines ? new Thickness(15, 7, 15, 7) : new Thickness(10, 5, 10, 5);
                button.SetResourceReference(FontSizeProperty, lines ? "BodySize" : "SmallSize");
                button.Style = i == (int)filter ? Ui.Style("Quiet") : (Style)TryFindResource(typeof(Button));
                AutomationProperties.SetItemStatus(button, i == (int)filter ? "已选中" : "未选中");
            }
        }

        private void SelectTaskFilter(TaskFilter choice, bool jumpToList)
        {
            filter = choice;
            RefreshDashboard();
            TaskListScroll.ScrollToTop();
            if (!jumpToList) return;
            var card = Element<Border>("TaskCard");
            var pageScroll = Element<ScrollViewer>("PageScroll");
            pageScroll.UpdateLayout();
            double top = card.TranslatePoint(new Point(0, 0), pageScroll).Y + pageScroll.VerticalOffset;
            pageScroll.ScrollToVerticalOffset(Math.Max(0, top - 12));
            ((Button)Element<WrapPanel>("Filters").Children[(int)choice]).Focus();
        }

        private sealed class DashboardRow
        {
            internal readonly string Key;
            internal bool LastInGroup;
            private readonly Func<DashboardRow, FrameworkElement> create;

            internal DashboardRow(string key, Func<DashboardRow, FrameworkElement> create)
            {
                Key = key;
                this.create = create;
            }

            public FrameworkElement View { get { return create(this); } }
        }

        private void RenderRows(DateTimeOffset now, string focusKey = null, string focusName = null)
        {
            var control = Element<ItemsControl>("TaskRows");
            var rows = new List<DashboardRow>();
            var items = state.FilterTasks(filter, now, useManualOrder: true).ToArray();
            var activeChildren = state.Tasks.Where(item => item.ParentId != null && !item.ArchivedUtc.HasValue).ToLookup(item => item.ParentId);
            var groups = GroupTaskRows ? items.ToLookup(item => item.GroupName ?? "", StringComparer.OrdinalIgnoreCase) : null;
            visibleTaskGroups = groups == null ? new string[0] :
                state.TaskGroupNames().Concat(new[] { "" }).Where(groups.Contains).ToArray();
            UpdateTaskGroupViews(groups != null);
            if (items.Length == 0)
            {
                string message = filter == TaskFilter.Pending ? "没有待办事项。点击「新建事项」来添加。" : "这个筛选下暂时没有事项。";
                rows.Add(new DashboardRow(null, _ => {
                    var empty = Ui.Text(message, "Hint");
                    empty.Margin = new Thickness(0, 15, 0, 16);
                    return empty;
                }));
            }
            else if (groups != null)
            {
                foreach (string name in visibleTaskGroups)
                {
                    string key = name;
                    bool expanded = !collapsedTaskGroups.Contains(key);
                    var group = groups[key];
                    rows.Add(new DashboardRow("group:" + key, _ => TaskGroupHeader(key, group.Count(), expanded)));
                    if (!expanded) continue;
                    AppendDashboardRows(rows, group, now, true, activeChildren);
                    rows[rows.Count - 1].LastInGroup = true;
                }
            }
            else AppendDashboardRows(rows, items, now, false, activeChildren);
            control.ItemsSource = rows;
            if (subtaskToReveal != null) RevealDashboardRow(control, rows, "task:" + subtaskToReveal, null);
            else if (focusKey != null) RevealDashboardRow(control, rows, focusKey, focusName);
        }

        private void RevealDashboardRow(ItemsControl control, List<DashboardRow> rows, string key, string focusName)
        {
            int index = rows.FindIndex(row => row.Key == key);
            if (index < 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (!ReferenceEquals(control.ItemsSource, rows) || !control.IsVisible) return;
                control.UpdateLayout();
                var presenter = (ItemsPresenter)TaskListScroll.Content;
                var panel = (VirtualizingStackPanel)VisualTreeHelper.GetChild(presenter, 0);
                panel.BringIndexIntoViewPublic(index);
                var container = control.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (container == null) return;
                container.BringIntoView();
                if (focusName != null) FocusDashboardButton(container, focusName);
            }));
        }

        private static bool FocusDashboardButton(DependencyObject node, string name)
        {
            var button = node as Button;
            if (button != null && AutomationProperties.GetName(button) == name) return button.Focus();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (FocusDashboardButton(VisualTreeHelper.GetChild(node, i), name)) return true;
            return false;
        }

        private Border TaskRow(WorkItem item, DateTimeOffset now, StackPanel actions = null, bool dashboard = false, bool insideGroup = false,
            bool nested = false, Button subtaskToggle = null, string relationship = null, bool showBranches = false, bool singleLine = false,
            bool planning = false)
        {
            StatusTone tone = item.Suspended ? StatusTone.Suspended : item.CompletedUtc.HasValue ? StatusTone.Completed :
                item.IsOverdue(now.UtcDateTime) ? StatusTone.Overdue :
                item.WithinReminderWindow(now.UtcDateTime) ? StatusTone.Upcoming : StatusTone.Pending;
            var row = new DockPanel { LastChildFill = true };
            bool archived = item.ArchivedUtc.HasValue;
            var style = state.Appearance.Layout;
            bool outlineRow = dashboard && style == WorkspaceStyle.Lines;
            var table = dashboard || singleLine ? TaskTableGrid() : null;
            if (singleLine) table.ColumnDefinitions[4].Width = GridLength.Auto;
            DockPanel branch = null;
            if (showBranches)
            {
                branch = new DockPanel();
                branch.Children.Add(subtaskToggle == null ? (UIElement)new Border { Width = nested ? 56 : 32 } : subtaskToggle);
            }
            if (!archived && !item.Suspended)
            {
                var check = new CheckBox {
                    IsChecked = item.CompletedUtc.HasValue, Style = Ui.Style("TaskCompletion"),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, table == null || branch != null ? 6 : 0, 0)
                };
                AutomationProperties.SetName(check, (item.CompletedUtc.HasValue ? "恢复待办：" : "标记完成：") + item.Title);
                bool resetting = false;
                RoutedEventHandler completionChanged = delegate {
                    if (resetting) return;
                    ToggleCompletion(item.Id, check.IsChecked == true, delegate {
                        resetting = true;
                        check.IsChecked = item.CompletedUtc.HasValue;
                        resetting = false;
                    });
                };
                check.Checked += completionChanged;
                check.Unchecked += completionChanged;
                if (table == null) row.Children.Add(check);
                else if (branch != null) branch.Children.Add(check);
                else AddTaskCell(table, check, 0);
            }

            if (!dashboard)
            {
                var action = archived ? Ui.Button("恢复", delegate { RestoreTask(item.Id); }) : Ui.Button("编辑", delegate { EditTask(item.Id); });
                action.Margin = new Thickness(8, 0, 0, 0);
                action.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(action, (archived ? "恢复归档事项：" : "编辑事项：") + item.Title);
                FrameworkElement trailing = action;
                if (actions != null)
                {
                    actions.Children.Add(action);
                    trailing = actions;
                }
                if (table == null)
                {
                    DockPanel.SetDock(trailing, Dock.Right);
                    row.Children.Add(trailing);
                }
                else AddTaskCell(table, trailing, 4);
            }

            if (singleLine && relationship == null)
            {
                var children = state.Tasks.Where(child => child.ParentId == item.Id && !child.ArchivedUtc.HasValue).ToArray();
                if (children.Length != 0)
                    relationship = children.Count(child => child.CompletedUtc.HasValue).ToString(Chinese) + "/" +
                        children.Length.ToString(Chinese) + " 子事项";
                else if (item.ParentId != null)
                {
                    var parent = FindParentForDisplay(item.ParentId);
                    if (parent != null) relationship = "所属父事项：" + parent.Title;
                }
            }
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Ui.Text(item.Title);
            title.TextWrapping = dashboard || actions != null ? TextWrapping.NoWrap : TextWrapping.Wrap;
            if (dashboard || actions != null)
            {
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.ToolTip = item.Title;
            }
            title.FontWeight = FontWeights.SemiBold;
            if (outlineRow) title.SetResourceReference(TextBlock.FontSizeProperty, "LargeBodySize");
            details.Children.Add(title);
            string groupName = insideGroup ? null : item.GroupName;
            if (relationship != null || groupName != null)
            {
                string text = relationship == null ? groupName : groupName == null ? relationship : relationship + " · " + groupName;
                string hint = groupName == null ? text : relationship == null ? "分组：" + groupName : relationship + " · 分组：" + groupName;
                if (dashboard || singleLine)
                {
                    var inline = new Run("  ·  " + text) { FontWeight = FontWeights.Normal };
                    inline.SetResourceReference(TextElement.FontSizeProperty, "SmallSize");
                    inline.SetResourceReference(TextElement.ForegroundProperty, relationship == null ? "AccentInk" : "Muted");
                    title.Inlines.Add(inline);
                    title.ToolTip = item.Title + " · " + hint;
                }
                else
                {
                    var label = Ui.Text(text, "Hint");
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.ToolTip = hint;
                    label.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
                    details.Children.Add(label);
                }
            }
            var metadata = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var status = new TextBlock { Text = tone.Label, Foreground = tone.Text, FontWeight = FontWeights.SemiBold };
            status.SetResourceReference(TextBlock.FontSizeProperty, "CaptionSize");
            var badge = new Border {
                Background = tone.Badge, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 7, 0), Child = status, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var timing = Ui.Text(TaskCaption(item, dashboard), "Hint");
            timing.VerticalAlignment = VerticalAlignment.Center;
            timing.TextWrapping = TextWrapping.NoWrap;
            timing.TextTrimming = TextTrimming.CharacterEllipsis;
            timing.ToolTip = timing.Text;
            if (outlineRow)
            {
                badge.CornerRadius = new CornerRadius(12);
                badge.Padding = new Thickness(9, 3, 9, 3);
                status.SetResourceReference(TextBlock.FontSizeProperty, "BodySize");
                timing.SetResourceReference(TextBlock.FontSizeProperty, "BodySize");
            }
            if (table == null)
            {
                metadata.Children.Add(badge);
                metadata.Children.Add(timing);
                details.Children.Add(metadata);
            }
            else
            {
                AddTaskCell(table, badge, 2);
                AddTaskCell(table, timing, 3);
            }
            if (archived)
            {
                var when = Ui.Text("归档于 " + item.ArchivedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Chinese), "Hint");
                when.Margin = new Thickness(10, 0, 0, 0);
                when.VerticalAlignment = VerticalAlignment.Center;
                metadata.Children.Add(when);
            }
            if (!String.IsNullOrWhiteSpace(item.Notes) && (!(dashboard || planning) || !state.Appearance.HideTaskNotes))
            {
                string detail = SummaryImage.Reference.Replace(item.Notes, "[图片]");
                var notes = Ui.Text(detail.Replace('\n', ' ').Replace('\r', ' '), "Hint");
                notes.TextWrapping = TextWrapping.NoWrap;
                notes.TextTrimming = TextTrimming.CharacterEllipsis;
                notes.ToolTip = detail;
                notes.Margin = new Thickness(0, 3, 0, 0);
                details.Children.Add(notes);
            }
            bool outlined = !insideGroup && (outlineRow || dashboard && style == WorkspaceStyle.Cards);
            bool flat = insideGroup || !outlined && (style == WorkspaceStyle.Lines || dashboard && style == WorkspaceStyle.Compact);
            var card = flat ? new Border {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = insideGroup && outlineRow ? new Thickness(12, 8, 10, 8) :
                    table == null ? new Thickness(10, 9, 10, 9) : new Thickness(8, 5, 8, 5)
            } : outlined ? Ui.Card(null) : tone.Card(new Thickness(12, 10, 10, 10));
            if (outlined)
            {
                card.Padding = new Thickness(12, 10, 10, 10);
                card.CornerRadius = new CornerRadius(9);
                if (dashboard && style == WorkspaceStyle.Cards)
                    card.Background = tone.Card(new Thickness()).Background;
            }
            if (flat) card.SetResourceReference(Border.BorderBrushProperty, "Line");
            else card.Margin = new Thickness(0, 0, 0, 8);
            if (table == null)
            {
                row.Children.Add(details);
                card.Child = row;
            }
            else
            {
                details.Margin = new Thickness(0, 0, 7, 0);
                if (branch != null)
                {
                    branch.Children.Add(details);
                    Grid.SetColumnSpan(branch, 2);
                    AddTaskCell(table, branch, 0);
                }
                else AddTaskCell(table, details, 1);
                card.Child = table;
            }
            AutomationProperties.SetItemStatus(card, tone.Label);
            if (dashboard)
            {
                var rowActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                if (item.ParentId == null && item.IsPending)
                {
                    RoutedEventHandler addChild = delegate { EditTask(null, item.Id); };
                    rowActions.Children.Add(TaskRowButton("M 3,8 H 13 M 8,3 V 13", "新建子事项：" + item.Title, addChild));
                    var edit = new MenuItem { Header = "编辑事项" };
                    edit.Click += delegate { EditTask(item.Id); };
                    var add = new MenuItem { Header = "新建子事项" };
                    add.Click += addChild;
                    card.ContextMenu = new ContextMenu { Items = { edit, add } };
                }
                var delete = RowDeleteButton("删除事项：" + item.Title, delegate {
                    if (ConfirmTaskDeletion(this, item)) PersistTask(item.Id, null, false);
                });
                rowActions.Children.Add(delete);
                AddTaskCell(table, rowActions, 4);
                WirePendingTaskDrag(card, item, nested);
            }
            if (dashboard || archived)
            {
                card.Focusable = true;
                card.Cursor = Cursors.Hand;
                if (flat) card.Background = Brushes.Transparent;
                AutomationProperties.SetName(card, (archived ? "查看归档事项：" : "编辑事项：") + item.Title);
                if (archived) card.ToolTip = "查看完整事项详情";
                Action open = delegate {
                    if (archived) ShowArchivedTask(item, tone.Label);
                    else EditTask(item.Id);
                };
                card.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                    if (e.Handled || IsTaskRowButton(card, e.OriginalSource as DependencyObject)) return;
                    e.Handled = true;
                    open();
                };
                card.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.OriginalSource != card || (e.Key != Key.Enter && e.Key != Key.Space)) return;
                    e.Handled = true;
                    open();
                };
            }
            return card;
        }

        private static string TaskCaption(WorkItem item) { return TaskCaption(item, false); }

        private static string TaskCaption(WorkItem item, bool dashboard)
        {
            var deadline = item.DueUtc.HasValue ? item.DueUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Chinese) : null;
            if (item.CompletedUtc.HasValue)
                return "完成于 " + item.CompletedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", Chinese) +
                    (dashboard || deadline == null ? "" : "  ·  原定 " + deadline);
            if (deadline == null) return "无截止时间";
            return "截止 " + deadline;
        }

        private void ToggleCompletion(string id, bool completed, Action reset)
        {
            var next = state.Copy();
            var item = next.Tasks.Find(t => t.Id == id);
            if (item == null || item.Suspended) { reset(); return; }
            DateTime? finished = completed ? (DateTime?)DateTime.UtcNow : null;
            if (!CheckTaskCompletion(this, item, finished, reset)) return;
            item.SetCompletion(finished);
            if (Commit(next)) Banner(completed ? "已记录完成时间。" : "已恢复为待办。");
            RefreshTaskViews();
        }

        private void RestoreTask(string id)
        {
            var next = state.Copy();
            try { if (!next.RestoreArchivedTask(id, archiveMonthPicker.SelectedItem as string)) return; }
            catch (Exception ex) { Banner("无法读取归档事项：" + ex.Message); return; }
            if (!Commit(next)) return;
            RefreshArchivedTasks();
            Banner("事项已恢复到工作台。");
        }

        private void EditTask(string id, string parentId = null)
        {
            if (taskEditor != null) return;
            var item = id == null ? null : state.Tasks.Find(t => t.Id == id);
            if (id != null && item == null) return;
            var parent = FindParentForDisplay(parentId ?? (item == null ? null : item.ParentId));
            if (parentId != null && (parent == null || parent.ParentId != null || !parent.IsPending)) return;
            var now = DateTime.Now;
            var initialDeadline = item == null ? state.NextTaskDeadline(now) : now.AddHours(1);
            var editor = new TaskEditor(this, item, initialDeadline, (result, focus) => PersistTask(id, result, focus), parent);
            taskEditor = editor;
            try { editor.ShowDialog(); }
            finally { taskEditor = null; }
            if (editor.CreateSubtask) EditTask(null, id);
        }

        private bool PersistTask(string id, WorkItem result, bool todayFocus)
        {
            var next = state.Copy();
            try
            {
                if (result == null)
                {
                    if (next.Tasks.RemoveAll(t => t.Id == id) == 0) return false;
                    next.UpdateTaskChildren(id, child => child.ParentId = null);
                }
                else if (id == null)
                {
                    if (result.ParentId != null)
                    {
                        var parent = next.Tasks.Find(task => task.Id == result.ParentId);
                        if (parent == null || parent.ParentId != null || !parent.IsPending) return false;
                        result.GroupName = parent.GroupName;
                    }
                    result.CreatedUtc = DateTime.UtcNow;
                    next.Tasks.Add(result);
                }
                else
                {
                    var current = next.Tasks.Find(t => t.Id == id);
                    if (current == null) return false;
                    if (current.ParentId == null && current.GroupName != result.GroupName)
                        next.UpdateTaskChildren(id, child => child.GroupName = result.GroupName);
                    current.Title = result.Title;
                    current.Notes = result.Notes;
                    current.Images = result.Images;
                    if (current.ParentId == null) current.GroupName = result.GroupName;
                    current.SetSchedule(result.DueUtc, result.LeadMinutes);
                    current.SetCompletion(result.CompletedUtc);
                    next.SetTaskSuspended(current, result.Suspended);
                    current.Quadrant = result.Quadrant;
                }
            }
            catch (Exception ex)
            {
                new DeskPrompt(taskEditor ?? (Window)this, "无法更新子事项", "请检查归档数据是否可以读取。", ex.Message).ShowDialog();
                return false;
            }
            var day = DateTime.Today;
            var focusIds = next.FocusItems(day).Select(item => item.Id).ToList();
            string taskId = result == null ? id : result.Id;
            if (result == null || result.Suspended || !todayFocus) focusIds.Remove(taskId);
            else if (!focusIds.Contains(taskId))
            {
                if (focusIds.Count >= next.FocusLimit) return false;
                focusIds.Add(taskId);
            }
            next.SetFocus(day, focusIds);
            if (!Commit(next, true)) return false;
            if (result != null) collapsedTaskGroups.Remove(result.GroupName ?? "");
            if (result == null) collapsedSubtasks.RemoveWhere(key => key.Item2 == id);
            if (id == null && result != null && result.ParentId != null && page == DeskPage.Desk)
            {
                filter = result.Suspended ? TaskFilter.Suspended :
                    result.CompletedUtc.HasValue ? TaskFilter.Completed : TaskFilter.Pending;
                collapsedSubtasks.Remove(Tuple.Create(filter, result.ParentId));
                subtaskToReveal = result.Id;
            }
            Banner(result == null ? "已删除事项。" : "事项已保存。");
            RefreshTaskViews();
            subtaskToReveal = null;
            return true;
        }
    }
}
