using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkDesk
{
    internal sealed class TaskGroupPicker : StackPanel
    {
        private readonly List<string> groups;
        private readonly Func<string, bool> deleteGroup;
        private readonly Button pick;
        private readonly TextBlock selection = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Border dropdown;
        private readonly TextBox search = new TextBox { MaxLength = WorkItem.MaxGroupNameLength };
        private readonly StackPanel choices = new StackPanel();
        private readonly Button create;
        private readonly TextBlock createHint = Ui.Text("保存事项时同时创建分组。", "Hint");
        private string draft;

        internal string GroupName { get; private set; }

        internal TaskGroupPicker(List<string> groups, string current, Func<string, bool> deleteGroup)
        {
            this.groups = groups;
            this.deleteGroup = deleteGroup;
            GroupName = groups.Find(name => String.Equals(name, current, StringComparison.OrdinalIgnoreCase));
            pick = Ui.Button("", delegate { SetOpen(dropdown.Visibility != Visibility.Visible); });
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(pick, "选择事项分组");
            var field = new DockPanel();
            var arrow = new TextBlock { Text = "▾", Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(arrow, Dock.Right);
            field.Children.Add(arrow);
            field.Children.Add(selection);
            pick.Content = field;
            Children.Add(pick);
            UpdateSelection();

            var panel = new StackPanel();
            var query = new Grid();
            AutomationProperties.SetName(search, "搜索或新建分组");
            query.Children.Add(search);
            var placeholder = Ui.Text("搜索或新建分组", "Hint");
            placeholder.Margin = new Thickness(11, 0, 6, 0);
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            placeholder.IsHitTestVisible = false;
            query.Children.Add(placeholder);
            panel.Children.Add(query);
            var options = new ScrollViewer { Content = choices, MaxHeight = 154, Margin = new Thickness(0, 5, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            panel.Children.Add(options);
            create = Ui.Button("", delegate { CreateGroup(); }, "Quiet");
            create.HorizontalContentAlignment = HorizontalAlignment.Left;
            create.Margin = new Thickness(0, 4, 0, 0);
            AutomationProperties.SetName(create, "临时新建分组");
            panel.Children.Add(create);
            createHint.Margin = new Thickness(3, 4, 0, 0);
            panel.Children.Add(createHint);
            dropdown = new Border { Padding = new Thickness(7), Margin = new Thickness(0, 5, 0, 0), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, Child = panel };
            dropdown.SetResourceReference(Border.BackgroundProperty, "Surface");
            dropdown.SetResourceReference(Border.BorderBrushProperty, "FocusLine");
            Children.Add(dropdown);

            search.TextChanged += delegate {
                placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateChoices();
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (dropdown.Visibility != Visibility.Visible) return;
                if (e.Key == Key.Escape)
                {
                    SetOpen(false);
                    e.Handled = true;
                }
                else if (Keyboard.FocusedElement == search && (e.Key == Key.Enter || e.Key == Key.Down))
                {
                    var selectionButtons = choices.Children.OfType<Border>()
                        .Select(row => ((DockPanel)row.Child).Children.OfType<Button>().Last()).ToArray();
                    var option = selectionButtons.FirstOrDefault(button =>
                        String.Equals((string)button.Tag, search.Text.Trim(), StringComparison.OrdinalIgnoreCase)) ?? selectionButtons.FirstOrDefault();
                    if (e.Key == Key.Down) (option ?? create).Focus();
                    else if (option != null) SelectGroup((string)option.Tag);
                    else if (create.IsVisible) CreateGroup();
                    e.Handled = true;
                }
            };
        }

        private void SetOpen(bool open)
        {
            dropdown.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(pick, open ? "已展开" : "已折叠");
            if (open)
            {
                search.Clear();
                UpdateChoices();
                search.Focus();
            }
            else pick.Focus();
        }

        private void UpdateChoices()
        {
            string query = search.Text.Trim();
            var names = draft == null ? groups : groups.Concat(new[] { draft });
            choices.Children.Clear();
            foreach (string name in new[] { (string)null }.Concat(names))
            {
                string label = name ?? WorkItem.UngroupedLabel;
                if (label.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool selected = String.Equals(name, GroupName, StringComparison.OrdinalIgnoreCase);
                var option = Ui.Button("", delegate { SelectGroup(name); });
                option.Tag = name;
                option.Content = new TextBlock { Text = selected ? label + "  ✓" : label, TextTrimming = TextTrimming.CharacterEllipsis };
                option.HorizontalContentAlignment = HorizontalAlignment.Left;
                option.Background = Brushes.Transparent;
                option.BorderThickness = new Thickness(0);
                option.Padding = new Thickness(12, 7, 4, 7);
                if (selected) option.SetResourceReference(Button.ForegroundProperty, "AccentInk");
                option.ToolTip = label;
                AutomationProperties.SetName(option, "分组选项：" + label);
                AutomationProperties.SetItemStatus(option, selected ? "已选中" : "");
                var row = new DockPanel();
                if (name != null && !String.Equals(name, draft, StringComparison.OrdinalIgnoreCase))
                {
                    var remove = GroupDeleteButton(name, delegate {
                        if (!deleteGroup(name)) return;
                        groups.Remove(name);
                        if (String.Equals(GroupName, name, StringComparison.OrdinalIgnoreCase))
                        {
                            GroupName = null;
                            UpdateSelection();
                        }
                        UpdateChoices();
                        search.Focus();
                    });
                    remove.Margin = new Thickness(0, 0, 5, 0);
                    remove.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                }
                row.Children.Add(option);
                var outline = new Border { Child = row, CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 5) };
                outline.SetResourceReference(Border.BackgroundProperty, selected ? "AccentSoft" : "Surface");
                outline.SetResourceReference(Border.BorderBrushProperty, "FieldLine");
                choices.Children.Add(outline);
            }
            string candidate = WorkItem.NormalizeGroupName(query);
            create.Visibility = candidate != null && !names.Contains(candidate, StringComparer.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
            create.Content = "＋ 新建分组";
            create.ToolTip = candidate == null ? null : "新建分组「" + candidate + "」";
            createHint.Visibility = create.Visibility;
        }

        private void CreateGroup()
        {
            draft = WorkItem.NormalizeGroupName(search.Text);
            if (draft != null) SelectGroup(draft);
        }

        private void SelectGroup(string name)
        {
            GroupName = name;
            UpdateSelection();
            SetOpen(false);
        }

        private void UpdateSelection()
        {
            selection.Text = GroupName ?? WorkItem.UngroupedLabel;
            pick.ToolTip = selection.Text;
            AutomationProperties.SetHelpText(pick, "当前分组：" + selection.Text);
        }

        internal static Button GroupDeleteButton(string name, Action remove)
        {
            var button = Ui.Button("×", delegate { remove(); });
            button.Width = 30;
            button.Height = 30;
            button.Padding = new Thickness(0);
            button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(0);
            button.Foreground = Ui.Color("#B43C4D");
            button.ToolTip = "删除分组「" + name + "」";
            AutomationProperties.SetName(button, "删除分组：" + name);
            return button;
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly HashSet<string> collapsedTaskGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string[] visibleTaskGroups = new string[0];

        internal bool DeleteTaskGroup(Window owner, string name)
        {
            var prompt = new DeskPrompt(owner, "删除分组？", "删除「" + name +
                "」后，该组中的事项（含已归档）会自动转到「未分组」。确认后立即生效。", confirm: "删除分组");
            if (prompt.ShowDialog() != true) return false;
            try
            {
                var next = state.Copy();
                if (!next.RemoveTaskGroup(name)) return false;
                if (!Commit(next, true))
                {
                    new DeskPrompt(owner, "无法删除分组", "请检查数据文件的访问权限和磁盘空间。").ShowDialog();
                    return false;
                }
            }
            catch (Exception ex)
            {
                new DeskPrompt(owner, "无法删除分组", "读取事项归档失败。", ex.Message).ShowDialog();
                return false;
            }
            collapsedTaskGroups.Remove(name);
            RefreshTaskViews();
            Banner("已删除分组「" + name + "」，该组事项已转到「未分组」。");
            return true;
        }

        private Border BuildTaskGroupsCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("事项分组", "SectionTitle"));
            var nameBox = new TextBox { MaxLength = WorkItem.MaxGroupNameLength };
            var field = new DockPanel();
            var rows = new StackPanel();
            var status = Ui.Text("", "Hint");
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(0, 6, 0, 0);
            Action render = null;
            render = delegate {
                rows.Children.Clear();
                var names = state.TaskGroupNames();
                var counts = state.Tasks.Concat(state.ArchivedTasks())
                    .Where(task => task.GroupName != null)
                    .GroupBy(task => task.GroupName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < names.Count; i++)
                {
                    string name = names[i];
                    var row = new DockPanel();
                    var remove = TaskGroupPicker.GroupDeleteButton(name, delegate {
                        if (!DeleteTaskGroup(this, name)) return;
                        render();
                        status.Text = "已删除「" + name + "」。";
                        nameBox.Focus();
                    });
                    remove.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    int count;
                    counts.TryGetValue(name, out count);
                    var countLabel = Ui.Text(count + " 项", "Hint");
                    countLabel.VerticalAlignment = VerticalAlignment.Center;
                    countLabel.Margin = new Thickness(0, 0, 14, 0);
                    DockPanel.SetDock(countLabel, Dock.Right);
                    row.Children.Add(countLabel);
                    var label = Ui.Text(name);
                    label.FontWeight = FontWeights.SemiBold;
                    label.Margin = new Thickness(0, 0, 8, 0);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.ToolTip = name;
                    row.Children.Add(label);
                    var item = new Border { Child = row, Padding = new Thickness(13, 8, 9, 8),
                        MinHeight = 48, BorderThickness = new Thickness(0, 0, 0, i == names.Count - 1 ? 0 : 1) };
                    item.SetResourceReference(Border.BackgroundProperty, i % 2 == 0 ? "Surface" : "FieldSurface");
                    item.SetResourceReference(Border.BorderBrushProperty, "Line");
                    rows.Children.Add(item);
                }
            };
            Action addGroup = delegate {
                string name = WorkItem.NormalizeGroupName(nameBox.Text);
                if (name == null) { status.Text = "请输入有效的分组名称。"; return; }
                var names = state.TaskGroupNames();
                if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) { status.Text = "已有同名分组。"; return; }
                var next = state.Copy();
                names.Add(name);
                next.TaskGroups = names;
                if (!Commit(next, true)) { status.Text = "分组未保存。请检查数据文件后重试。"; return; }
                nameBox.Clear();
                render();
                status.Text = "已新增「" + name + "」。";
                nameBox.Focus();
            };
            var add = Ui.Button("新增分组", delegate { addGroup(); }, "Primary");
            add.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(add, Dock.Right);
            field.Children.Add(add);
            AutomationProperties.SetName(nameBox, "新分组名称");
            field.Children.Add(nameBox);
            nameBox.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                addGroup();
            };
            Ui.Label(panel, "新分组名称", field);
            panel.Children.Add(status);
            var list = new Border { Child = new ScrollViewer { Content = rows, MaxHeight = 240,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 0) };
            list.SetResourceReference(Border.BorderBrushProperty, "Line");
            panel.Children.Add(list);
            var note = Ui.Text("删除分组后，其中的事项会转到「未分组」。", "Hint");
            note.Margin = new Thickness(0, 9, 0, 0);
            panel.Children.Add(note);
            render();
            return Ui.Card(panel);
        }

        private bool GroupTaskRows
        {
            get { return state.Appearance.GroupTaskRows ?? ((state.TaskGroups != null && state.TaskGroups.Count != 0) ||
                state.Tasks.Any(task => task.GroupName != null)); }
        }

        private void InitializeTaskGroupViews()
        {
            Element<Button>("FlatTasks").Click += delegate { SetTaskGroupView(false); };
            Element<Button>("GroupedTasks").Click += delegate { SetTaskGroupView(true); };
            Element<Button>("ToggleTaskGroups").Click += delegate {
                bool expand = visibleTaskGroups.All(collapsedTaskGroups.Contains);
                if (expand) collapsedTaskGroups.ExceptWith(visibleTaskGroups);
                else collapsedTaskGroups.UnionWith(visibleTaskGroups);
                RenderRows(DateTimeOffset.Now);
            };
        }

        private void SetTaskGroupView(bool grouped)
        {
            if (GroupTaskRows == grouped) return;
            var next = state.Copy();
            next.Appearance = state.Appearance.Copy();
            next.Appearance.GroupTaskRows = grouped;
            if (!Commit(next)) return;
            Element<ScrollViewer>("TaskListScroll").ScrollToTop();
            RenderRows(DateTimeOffset.Now);
        }

        private void UpdateTaskGroupViews(bool showGroups)
        {
            var flat = Element<Button>("FlatTasks");
            var grouped = Element<Button>("GroupedTasks");
            var normal = (Style)TryFindResource(typeof(Button));
            flat.Style = showGroups ? normal : Ui.Style("Quiet");
            grouped.Style = showGroups ? Ui.Style("Quiet") : normal;
            AutomationProperties.SetItemStatus(flat, showGroups ? "未选中" : "已选中");
            AutomationProperties.SetItemStatus(grouped, showGroups ? "已选中" : "未选中");
            var toggle = Element<Button>("ToggleTaskGroups");
            toggle.Visibility = showGroups ? Visibility.Visible : Visibility.Collapsed;
            bool lines = state.Appearance.Layout == WorkspaceStyle.Lines;
            foreach (var button in new[] { flat, grouped, toggle })
            {
                button.Padding = lines ? new Thickness(10, 7, 10, 7) : new Thickness(10, 5, 10, 5);
                button.SetResourceReference(FontSizeProperty, lines ? "BodySize" : "SmallSize");
            }
            UpdateToggleTaskGroups();
            SizeTaskGroupToolbar();
        }

        private void UpdateToggleTaskGroups()
        {
            var toggle = Element<Button>("ToggleTaskGroups");
            toggle.IsEnabled = visibleTaskGroups.Length != 0;
            toggle.Content = toggle.IsEnabled && visibleTaskGroups.All(collapsedTaskGroups.Contains) ? "全部展开" : "全部折叠";
        }

        private void SizeTaskGroupToolbar()
        {
            var bar = Element<Grid>("TaskFilterBar");
            if (bar.ActualWidth <= 0) return;
            var filters = Element<WrapPanel>("Filters");
            var views = Element<WrapPanel>("TaskGroupViews");
            var unconstrained = new Size(Double.PositiveInfinity, Double.PositiveInfinity);
            filters.Measure(unconstrained);
            views.Measure(unconstrained);
            bool wrap = filters.DesiredSize.Width + views.DesiredSize.Width + 8 > bar.ActualWidth;
            Grid.SetColumnSpan(filters, wrap ? 2 : 1);
            Grid.SetColumn(views, wrap ? 0 : 1);
            Grid.SetColumnSpan(views, wrap ? 2 : 1);
            Grid.SetRow(views, wrap ? 1 : 0);
            views.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }

        private Border TaskGroupSection(string key, IEnumerable<WorkItem> items, DateTimeOffset now, ILookup<string, WorkItem> activeChildren)
        {
            string name = key.Length == 0 ? WorkItem.UngroupedLabel : key;
            var section = new StackPanel();
            var rows = new StackPanel();
            var header = new Button { Style = Ui.Style("Quiet") };
            header.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            header.Padding = new Thickness(11, 7, 11, 7);
            AutomationProperties.SetName(header, "分组：" + name);
            var line = new DockPanel();
            var arrow = new TextBlock { Width = 17 };
            var count = Ui.Text(items.Count().ToString(Chinese) + " 项", "Hint");
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(arrow);
            line.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name });
            header.Content = line;
            section.Children.Add(header);
            section.Children.Add(rows);
            Action updateSection = delegate {
                bool expanded = !collapsedTaskGroups.Contains(key);
                arrow.Text = expanded ? "▾" : "▸";
                rows.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetItemStatus(header, (expanded ? "已展开，" : "已折叠，") + count.Text);
                if (expanded && rows.Children.Count == 0)
                {
                    AppendDashboardRows(rows, items, now, true, activeChildren);
                    ((Border)rows.Children[rows.Children.Count - 1]).BorderThickness = new Thickness(0);
                }
            };
            header.Click += delegate {
                if (!collapsedTaskGroups.Add(key)) collapsedTaskGroups.Remove(key);
                updateSection();
                UpdateToggleTaskGroups();
            };
            updateSection();
            var border = new Border { Child = section, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 8) };
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            return border;
        }
    }
}
