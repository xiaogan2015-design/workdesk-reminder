using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WorkDesk
{
    internal sealed class TaskSearchDialog : Window
    {
        private readonly StateStore store;
        private readonly WorkState state;
        private readonly Func<WorkItem, string> taskCaption;
        private readonly StackPanel controls = new StackPanel();
        private readonly TextBox query = new TextBox();
        private readonly ComboBox scope = new ComboBox {
            ItemsSource = new[] { "当前事项与归档", "当前、归档及自动备份", "仅指定的 JSON 备份" },
            SelectedIndex = 0
        };
        private readonly TextBlock selectedFile = Ui.Text("", "Hint");
        private readonly TextBlock status = Ui.Text("输入关键词，搜索事项标题、分组或事项详情。", "Hint");
        private readonly ListBox matches = new ListBox { DisplayMemberPath = "Label" };
        private readonly TextBox details = new TextBox {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 95
        };
        private readonly Button edit;
        private string backupPath;
        private CancellationTokenSource running;

        public string SelectedTaskId { get; private set; }

        public TaskSearchDialog(Window owner, StateStore store, WorkState state, Func<WorkItem, string> taskCaption, string initialQuery)
        {
            this.store = store;
            this.state = state;
            this.taskCaption = taskCaption;
            Owner = owner;
            Icon = owner.Icon;
            Title = "搜索事项";
            SetResourceReference(FontFamilyProperty, "InterfaceFont");
            Foreground = owner.Foreground;
            SetResourceReference(BackgroundProperty, "Canvas");
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = Math.Min(670, SystemParameters.WorkArea.Width);
            Height = Math.Min(560, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(460, Width);
            MinHeight = Math.Min(460, Height);
            UseLayoutRounding = true;

            var panel = new DockPanel();
            var heading = Ui.Text(Title, "SectionTitle");
            heading.Margin = new Thickness(0, 0, 0, 11);
            controls.Children.Add(heading);
            var inputRow = new DockPanel();
            var find = Ui.Button("搜索", Search, "Primary");
            find.IsDefault = true;
            find.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(find, Dock.Right);
            inputRow.Children.Add(find);
            AutomationProperties.SetName(query, "事项搜索关键词");
            inputRow.Children.Add(query);
            controls.Children.Add(inputRow);

            var sources = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            scope.MinWidth = 200;
            scope.Margin = new Thickness(0, 0, 7, 4);
            AutomationProperties.SetName(scope, "搜索范围");
            sources.Children.Add(scope);
            var scopeHelp = Ui.Button("？", delegate {
                new DeskPrompt(this, "搜索范围说明",
                    "当前事项与归档\n同时搜索应用中保存的待办、已完成和已归档的事项。\n\n" +
                    "当前、归档及自动备份\n再搜索自动备份，可以找到后来删除但仍保存在备份里的事项。同一事项在多处都匹配时，优先显示当前或归档记录。\n\n" +
                    "仅指定的 JSON 备份\n点击「选择备份…」后，只搜索选中的那份完整 JSON 备份。").ShowDialog();
            }, "Quiet");
            scopeHelp.Padding = new Thickness(8, 5, 8, 5);
            scopeHelp.MinWidth = 34;
            scopeHelp.Margin = new Thickness(0, 0, 7, 4);
            scopeHelp.ToolTip = "查看搜索范围说明";
            AutomationProperties.SetName(scopeHelp, "搜索范围说明");
            sources.Children.Add(scopeHelp);
            var choose = Ui.Button("选择备份…", ChooseBackup);
            choose.Margin = new Thickness(0, 0, 0, 4);
            sources.Children.Add(choose);
            controls.Children.Add(sources);
            selectedFile.TextTrimming = TextTrimming.CharacterEllipsis;
            selectedFile.Margin = new Thickness(0, 0, 0, 6);
            controls.Children.Add(selectedFile);
            scope.SelectionChanged += delegate { ShowBackupChoice(); };
            ShowBackupChoice();
            DockPanel.SetDock(controls, Dock.Top);
            panel.Children.Add(controls);

            status.Margin = new Thickness(0, 0, 0, 7);
            status.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(status, Dock.Top);
            panel.Children.Add(status);

            var footer = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            AutomationProperties.SetName(details, "事项详情");
            footer.Children.Add(details);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 9, 0, 0) };
            buttons.Children.Add(new Button { Content = "关闭", IsCancel = true, Margin = new Thickness(0, 0, 7, 0) });
            edit = Ui.Button("编辑当前事项", delegate { EditSelection(); }, "Quiet");
            edit.IsEnabled = false;
            buttons.Children.Add(edit);
            footer.Children.Add(buttons);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);

            AutomationProperties.SetName(matches, "事项搜索结果");
            matches.SetResourceReference(BorderBrushProperty, "FieldLine");
            matches.SetResourceReference(BackgroundProperty, "FieldSurface");
            matches.Resources[SystemColors.HighlightBrushKey] = AppearancePalette.Brush("AccentSoft");
            matches.Resources[SystemColors.HighlightTextBrushKey] = AppearancePalette.Brush("Ink");
            matches.SetResourceReference(FontSizeProperty, "BodySize");
            ScrollViewer.SetHorizontalScrollBarVisibility(matches, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetVirtualizationMode(matches, VirtualizationMode.Recycling);
            var row = new Style(typeof(ListBoxItem));
            row.Setters.Add(new Setter(ListBoxItem.PaddingProperty, new Thickness(9, 5, 9, 5)));
            matches.ItemContainerStyle = row;
            matches.SelectionChanged += delegate { ShowSelection(); };
            matches.MouseDoubleClick += delegate { EditSelection(); };
            panel.Children.Add(matches);

            var card = Ui.Card(panel);
            card.Margin = new Thickness(13);
            Content = card;
            Loaded += delegate {
                query.Text = initialQuery ?? "";
                query.Focus();
                query.SelectAll();
                if (!String.IsNullOrWhiteSpace(query.Text)) Search(this, new RoutedEventArgs());
            };
            Closed += delegate { if (running != null) running.Cancel(); };
        }

        private void ChooseBackup(object sender, RoutedEventArgs e)
        {
            var chooser = new OpenFileDialog { Title = "选择待办笔记备份", Filter = "完整 JSON 备份 (*.json)|*.json" };
            if (chooser.ShowDialog(this) != true) return;
            backupPath = chooser.FileName;
            scope.SelectedIndex = (int)TaskSearchScope.BackupFile;
            ShowBackupChoice();
            query.Focus();
        }

        private void ShowBackupChoice()
        {
            selectedFile.Visibility = scope.SelectedIndex == (int)TaskSearchScope.BackupFile ? Visibility.Visible : Visibility.Collapsed;
            selectedFile.Text = backupPath == null ? "请先选择一份完整 JSON 备份。" : Path.GetFileName(backupPath);
            selectedFile.ToolTip = backupPath;
        }

        private async void Search(object sender, RoutedEventArgs e)
        {
            if (running != null) return;
            string phrase = query.Text.Trim();
            if (phrase.Length == 0) { status.Text = "请输入事项标题、分组或事项详情中的关键词。"; query.Focus(); return; }
            var searchScope = (TaskSearchScope)scope.SelectedIndex;
            string file = backupPath;
            if (searchScope == TaskSearchScope.BackupFile && file == null) { status.Text = "请先选择一份完整 JSON 备份。"; return; }

            var search = new CancellationTokenSource();
            running = search;
            controls.IsEnabled = false;
            matches.ItemsSource = null;
            status.Text = "正在搜索…";
            status.ToolTip = null;
            try
            {
                var result = await Task.Run(() => TaskSearchResult.Find(store, state, phrase, searchScope, file, search.Token));
                if (search.IsCancellationRequested) return;
                matches.ItemsSource = result.Hits;
                status.Text = result.Hits.Count == 0 ? "没有找到匹配的事项。" : "找到 " + result.Hits.Count + " 条事项。";
                if (result.UnreadableSources.Count > 0)
                {
                    status.Text = searchScope == TaskSearchScope.BackupFile ? "无法读取所选文件，请选择待办笔记导出的完整 JSON 备份。" :
                        status.Text + " 有 " + result.UnreadableSources.Count + " 个来源无法读取。";
                    status.ToolTip = String.Join(Environment.NewLine, result.UnreadableSources);
                }
                if (result.Hits.Count > 0) matches.SelectedIndex = 0;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!search.IsCancellationRequested) status.Text = "搜索遇到问题。" + ex.Message;
            }
            finally
            {
                if (!search.IsCancellationRequested) controls.IsEnabled = true;
                running = null;
                search.Dispose();
            }
        }

        private void ShowSelection()
        {
            var hit = matches.SelectedItem as TaskSearchHit;
            edit.IsEnabled = hit != null && hit.CanEdit;
            if (hit == null) { details.Clear(); return; }
            details.Text = hit.Item.Title + Environment.NewLine + hit.Source + "　·　" +
                (hit.Item.Suspended ? StatusTone.Suspended.Label + "　·　" : "") + taskCaption(hit.Item);
            if (hit.Item.GroupName != null) details.Text += "　·　分组：" + hit.Item.GroupName;
            if (!String.IsNullOrWhiteSpace(hit.Item.Notes))
                details.Text += Environment.NewLine + SummaryImage.Reference.Replace(hit.Item.Notes, "[图片]");
            details.ScrollToHome();
        }

        private void EditSelection()
        {
            var hit = matches.SelectedItem as TaskSearchHit;
            if (hit == null || !hit.CanEdit) return;
            SelectedTaskId = hit.Item.Id;
            DialogResult = true;
        }
    }
}
