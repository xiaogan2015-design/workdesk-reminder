using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private string ReportFormats
        {
            get
            {
                return state.Appearance.SeparateExportImages
                    ? "Markdown 和图片压缩包 (*.zip)|*.zip|Markdown（独立图片） (*.md)|*.md|网页（内嵌图片） (*.html)|*.html"
                    : "Markdown（内嵌图片） (*.md)|*.md|网页（内嵌图片） (*.html)|*.html|Markdown 和图片压缩包 (*.zip)|*.zip";
            }
        }
        private const string DefaultFontChoice = "系统默认字体";
        private enum DeskPage { Desk, Archive, Summary, Settings, Help, Planning, Memo }
        private static readonly string[] Weekdays = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
        private DeskPage page;
        private StackPanel archiveRows;
        private TextBlock archiveCount;
        private ComboBox archiveMonthPicker;
        private bool updatingArchiveMonths;
        private WrapPanel archivePager;
        private TextBlock archiveRange;
        private Button archivePrevious;
        private Button archiveNext;
        private WorkItem[] archiveMonthItems = new WorkItem[0];
        private int archivePageSize = 30;
        private int archivePageIndex;
        private Border archiveSettingsCard;
        private DateTime summaryDate;
        private DateTime summaryAnchor;
        private bool summaryWeekly;
        private ReportKind summaryKind;
        private string savedSummary;
        private SummaryEditor summaryInput;
        private StackPanel historyRows;
        private DatePicker summaryPicker;
        private Button fullScreenButton;
        private Button selectExportButton;
        private Grid summaryLayout;
        private bool summaryFullScreen;
        private WindowState windowedState;
        private WindowStyle windowedStyle;
        private ResizeMode windowedResizeMode;
        private GridLength sidebarWidth;

        private void InitializePages()
        {
            var desk = Element<Button>("DeskNav");
            var archive = Element<Button>("ArchiveNav");
            var summary = Element<Button>("SummaryNav");
            var planning = Element<Button>("PlanningNav");
            var memo = Element<Button>("MemoNav");
            var settings = Element<Button>("SettingsNav");
            AutomationProperties.SetName(desk, "工作台");
            AutomationProperties.SetName(archive, "事项归档");
            AutomationProperties.SetName(summary, "工作总结");
            AutomationProperties.SetName(planning, "工作规划");
            AutomationProperties.SetName(memo, "备忘录");
            AutomationProperties.SetName(settings, "设置");
            desk.Click += delegate { OpenWorkbench(false); };
            archive.Click += delegate { OpenArchive(); };
            summary.Click += delegate { if (page != DeskPage.Summary) OpenSummary(DateTime.Today, FirstEnabledSummaryKind()); };
            planning.Click += delegate { OpenPlanning(); };
            memo.Click += delegate { OpenMemos(); };
            settings.Click += delegate { OpenSettings(); };
            Element<Button>("HelpButton").Click += delegate { OpenHelp(); };
            Element<Button>("TodaySummary").Click += delegate { OpenSummary(DateTime.Today, false); };
            Element<Button>("OpenFocus").Click += delegate { OpenPlanning(); };
            Element<Button>("OpenSettings").Click += delegate { OpenSettings(); };
            Element<Button>("CopyPlan").Click += delegate { ExportPlan(true); };
            Element<Button>("ExportPlan").Click += delegate { ExportPlan(false); };
            var taskSearch = Element<TextBox>("TaskSearchInput");
            Element<Button>("SearchTasks").Click += delegate { OpenTaskSearch(taskSearch.Text); };
            taskSearch.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                OpenTaskSearch(taskSearch.Text);
            };
            Element<Grid>("TaskToolbar").SizeChanged += delegate { SizeTaskToolbar(); };
            Element<Button>("CopyPlan").SizeChanged += delegate { SizeTaskToolbar(); };
            Element<Button>("ExportPlan").SizeChanged += delegate { SizeTaskToolbar(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control || (page != DeskPage.Desk && page != DeskPage.Archive)) return;
                e.Handled = true;
                OpenTaskSearch(page == DeskPage.Desk ? taskSearch.Text : null);
            };
            var pageScroll = Element<ScrollViewer>("PageScroll");
            pageScroll.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e) {
                if (!ReferenceEquals(e.OriginalSource, pageScroll) || e.ViewportHeightChange == 0) return;
                SizeTaskList();
                if (page == DeskPage.Summary) SizeSummaryLayout();
                if (page == DeskPage.Memo) SizeMemoLayout();
            };
            pageScroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) { ContinueScrollAtEdge(pageScroll, e); };
            Element<ItemsControl>("TaskRows").LayoutUpdated += delegate { SizeTaskList(); };
            Element<DockPanel>("PageHeader").SizeChanged += delegate {
                if (page == DeskPage.Summary) SizeSummaryLayout();
                if (page == DeskPage.Memo) SizeMemoLayout();
            };
        }

        private void SizeTaskList()
        {
            if (page != DeskPage.Desk) return;
            var list = Element<ItemsControl>("TaskRows");
            var content = Element<StackPanel>("PageContent");
            var card = Element<Border>("TaskCard");
            var viewport = Element<ScrollViewer>("PageScroll").ViewportHeight;
            if (viewport <= 0 || !list.IsVisible) return;
            double top = list.TranslatePoint(new Point(), content).Y + content.Margin.Top;
            double height = Math.Max(210, viewport - top - content.Margin.Bottom - card.Padding.Bottom - card.BorderThickness.Bottom);
            if (Math.Abs(list.Height - height) > 1) list.Height = height;
        }

        private static void ContinueScrollAtEdge(ScrollViewer page, MouseWheelEventArgs e)
        {
            DependencyObject node = e.OriginalSource as DependencyObject;
            while (node != null && !ReferenceEquals(node, page))
            {
                var inner = node as ScrollViewer;
                if (inner != null)
                {
                    bool canScroll = e.Delta < 0 ? inner.VerticalOffset < inner.ScrollableHeight - 0.5 : inner.VerticalOffset > 0.5;
                    if (!canScroll)
                    {
                        page.ScrollToVerticalOffset(page.VerticalOffset - e.Delta / 3.0);
                        e.Handled = true;
                    }
                    return;
                }
                var text = node as FrameworkContentElement;
                node = text != null ? text.Parent : (node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node));
            }
        }

        private void RefreshSideCards(DateTime today)
        {
            RefreshFocusPreview(today);
            Element<Border>("TodaySummaryCard").Visibility = state.Settings.DailyEnabled ? Visibility.Visible : Visibility.Collapsed;
            bool dailySaved = state.FindSummary(today, false) != null;
            Element<TextBlock>("SummaryStatus").Text = dailySaved ? "今日日报已保存。" : "今日日报尚未记录。";
            Element<Button>("TodaySummary").Content = dailySaved ? "查看今日日报  →" : "写今日日报  →";
            var settings = state.Settings;
            string daily = settings.DailyEnabled ? "日报  每天 " + Ui.Clock(settings.DailyMinute) : "日报  已关闭";
            string weekly = settings.WeeklyEnabled ? "周报  " + Weekdays[(int)settings.WeeklyDay] + " " + Ui.Clock(settings.WeeklyMinute) : "周报  已关闭";
            string monthly = settings.MonthlyEnabled ? "\n月报  月末 " + Ui.Clock(settings.DailyMinute) : "";
            string custom = settings.CustomEnabled ? "\n自定义总结  每 " + settings.CustomDays + " 天 " + Ui.Clock(settings.DailyMinute) : "";
            Element<TextBlock>("ScheduleStatus").Text = daily + "\n" + weekly + monthly + custom;
        }

        private ReportKind FirstEnabledSummaryKind()
        {
            if (state.Settings.DailyEnabled) return ReportKind.Daily;
            if (state.Settings.WeeklyEnabled) return ReportKind.Weekly;
            if (state.Settings.MonthlyEnabled) return ReportKind.Monthly;
            return ReportKind.Custom;
        }

        internal bool OpenWorkbench(bool pending)
        {
            if (taskEditor != null || !CanLeaveEditor()) return false;
            if (pending) filter = TaskFilter.Pending;
            if (page != DeskPage.Desk) SetPage(DeskPage.Desk, "工作台", null);
            RefreshDashboard();
            return true;
        }

        internal bool OpenSummary(DateTime date, bool weekly)
        {
            return OpenSummary(date, weekly ? ReportKind.Weekly : ReportKind.Daily);
        }

        internal bool OpenSummary(DateTime date, ReportKind kind, bool keepCalendar = false)
        {
            if (taskEditor != null) return false;
            DateTime period = state.ReportStart(date, kind);
            if (page == DeskPage.Summary && summaryDate == period && summaryKind == kind)
            {
                summaryAnchor = date.Date;
                if (!keepCalendar)
                {
                    calendarMonth = new DateTime(date.Year, date.Month, 1);
                    RefreshReportCalendar();
                }
                return true;
            }
            try
            {
                var record = state.FindSummary(period, kind);
                if (record != null && String.IsNullOrWhiteSpace(record.Text))
                    throw new System.IO.InvalidDataException("总结正文无效。");
            }
            catch (Exception ex) { Banner("无法读取这篇总结：" + ex.Message); return false; }
            if (!CanLeaveEditor()) return false;
            if (page != DeskPage.Summary || !keepCalendar) calendarMonth = new DateTime(date.Year, date.Month, 1);
            summaryDate = period;
            summaryAnchor = date.Date;
            summaryKind = kind;
            summaryWeekly = kind == ReportKind.Weekly;
            SetPage(DeskPage.Summary, "工作总结", BuildSummaryPage());
            return true;
        }

        private void OpenArchive()
        {
            if (page == DeskPage.Archive || !CanLeaveEditor()) return;
            var content = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 13) };
            var settings = Ui.Button("归档设置", delegate { OpenSettings(true); });
            DockPanel.SetDock(settings, Dock.Right);
            header.Children.Add(settings);
            var search = Ui.Button("搜索事项", delegate { OpenTaskSearch(); }, "Quiet");
            search.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(search, Dock.Right);
            header.Children.Add(search);
            archiveCount = Ui.Text("", "SectionTitle");
            archiveCount.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(archiveCount);
            content.Children.Add(header);
            archiveMonthPicker = new ComboBox { Width = 132, HorizontalAlignment = HorizontalAlignment.Left, MaxDropDownHeight = 270 };
            Ui.Label(content, "归档月份", archiveMonthPicker);
            archiveMonthPicker.SelectionChanged += delegate {
                if (updatingArchiveMonths) return;
                archivePageIndex = 0;
                RenderArchivedMonth();
                Element<ScrollViewer>("PageScroll").ScrollToTop();
            };
            archiveRows = new StackPanel();
            archiveRows.Margin = new Thickness(0, 10, 0, 0);
            content.Children.Add(archiveRows);
            content.Children.Add(BuildArchivePager());
            RefreshArchivedTasks();
            SetPage(DeskPage.Archive, "事项归档", Ui.Card(content));
        }

        private WrapPanel BuildArchivePager()
        {
            archivePager = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            archiveRange = Ui.Text("", "Hint");
            archiveRange.VerticalAlignment = VerticalAlignment.Center;
            archiveRange.Margin = new Thickness(0, 0, 14, 0);
            archivePager.Children.Add(archiveRange);
            archivePrevious = Ui.Button("上一页", delegate { ShowArchivePage(archivePageIndex - 1); }, "Quiet");
            archiveNext = Ui.Button("下一页", delegate { ShowArchivePage(archivePageIndex + 1); }, "Quiet");
            archivePrevious.Margin = new Thickness(0, 0, 6, 0);
            archiveNext.Margin = new Thickness(0, 0, 14, 0);
            archivePager.Children.Add(archivePrevious);
            archivePager.Children.Add(archiveNext);
            var pageSize = new ComboBox { ItemsSource = new[] { 30, 50, 100 }, SelectedItem = archivePageSize,
                Width = 80, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(pageSize, "每页条数");
            var sizeLabel = Ui.Text("每页", "Hint");
            sizeLabel.VerticalAlignment = VerticalAlignment.Center;
            sizeLabel.Margin = new Thickness(0, 0, 6, 0);
            archivePager.Children.Add(sizeLabel);
            archivePager.Children.Add(pageSize);
            pageSize.SelectionChanged += delegate {
                if (pageSize.SelectedItem == null) return;
                archivePageSize = (int)pageSize.SelectedItem;
                ShowArchivePage(0);
            };
            return archivePager;
        }

        private void ShowArchivePage(int index)
        {
            archivePageIndex = index;
            RenderArchivePage();
            Element<ScrollViewer>("PageScroll").ScrollToTop();
        }

        private void ShowArchivedTask(WorkItem item, string status)
        {
            var dialog = new Window {
                Owner = this, Title = "归档事项详情", ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(690, SystemParameters.WorkArea.Width),
                Height = Math.Min(540, SystemParameters.WorkArea.Height)
            };
            dialog.SetResourceReference(FontFamilyProperty, "InterfaceFont");
            dialog.SetResourceReference(ForegroundProperty, "Ink");
            dialog.SetResourceReference(BackgroundProperty, "Canvas");

            var panel = new DockPanel();
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var title = Ui.Text(item.Title, "SectionTitle");
            title.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(title);
            var metadata = Ui.Text(status + "  ·  " + TaskCaption(item) + "\n归档于 " +
                item.ArchivedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Chinese), "Hint");
            metadata.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(metadata);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var close = Ui.Button("关闭", delegate { dialog.Close(); }, "Quiet");
            close.IsCancel = true;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, 10, 0, 0);
            DockPanel.SetDock(close, Dock.Bottom);
            panel.Children.Add(close);
            var feedback = Ui.Text("", "Hint");
            feedback.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(feedback, Dock.Bottom);
            panel.Children.Add(feedback);

            var details = new SummaryEditor(new WorkSummary {
                Text = String.IsNullOrWhiteSpace(item.Notes) ? "此事项没有详情。" : item.Notes, Images = item.Images
            }, message => feedback.Text = message, readOnly: true) { Style = Ui.Style("SummarySurface"), MinHeight = 0 };
            AutomationProperties.SetName(details, "事项详情");
            panel.Children.Add(details);
            var card = Ui.Card(panel);
            card.Margin = new Thickness(13);
            dialog.Content = card;
            dialog.ShowDialog();
        }

        private void OpenTaskSearch(string phrase = null)
        {
            if (taskEditor != null) return;
            var dialog = new TaskSearchDialog(this, store, state, TaskCaption, phrase);
            if (dialog.ShowDialog() == true && OpenWorkbench(false)) EditTask(dialog.SelectedTaskId);
        }

        private void RefreshArchivedTasks()
        {
            string selected = archiveMonthPicker.SelectedItem as string;
            var months = state.ArchiveMonthKeys().ToArray();
            updatingArchiveMonths = true;
            archiveMonthPicker.ItemsSource = months;
            archiveMonthPicker.IsEnabled = months.Length != 0;
            archiveMonthPicker.SelectedItem = months.Contains(selected) ? selected : months.FirstOrDefault();
            updatingArchiveMonths = false;
            if (!Equals(selected, archiveMonthPicker.SelectedItem)) archivePageIndex = 0;
            RenderArchivedMonth();
        }

        private void RenderArchivedMonth()
        {
            string month = archiveMonthPicker.SelectedItem as string;
            archiveCount.Text = "已归档";
            archiveMonthItems = new WorkItem[0];
            string emptyMessage = "暂无归档事项。可在归档设置中启用自动归档。";
            try
            {
                if (month != null)
                {
                    archiveMonthItems = state.ArchivedTasksIn(month).ToArray();
                    archiveCount.Text += " · " + archiveMonthItems.Length.ToString(Chinese) + " 项";
                }
            }
            catch (Exception ex) { emptyMessage = "无法读取该月归档。\n" + ex.Message; }
            RenderArchivePage(emptyMessage);
        }

        private void RenderArchivePage(string emptyMessage = null)
        {
            archiveRows.Children.Clear();
            int count = archiveMonthItems.Length;
            archivePager.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (count == 0)
            {
                archiveRows.Children.Add(Ui.Text(emptyMessage ?? "暂无归档事项。", "Hint"));
                return;
            }
            int lastPage = (count - 1) / archivePageSize;
            archivePageIndex = Math.Max(0, Math.Min(archivePageIndex, lastPage));
            int start = archivePageIndex * archivePageSize;
            int end = Math.Min(start + archivePageSize, count);
            string range = start + 1 == end ? end.ToString(Chinese) : String.Format(Chinese, "{0}–{1}", start + 1, end);
            archiveRange.Text = String.Format(Chinese, "第 {0} 条，共 {1} 条", range, count);
            archivePrevious.IsEnabled = archivePageIndex > 0;
            archiveNext.IsEnabled = archivePageIndex < lastPage;
            var now = DateTimeOffset.Now;
            for (int i = start; i < end; i++)
                archiveRows.Children.Add(TaskRow(archiveMonthItems[i], now));
        }

        internal void RefreshTaskViews()
        {
            if (page == DeskPage.Archive) RefreshArchivedTasks();
            if (page == DeskPage.Desk && IsVisible && WindowState != WindowState.Minimized) RefreshDashboard();
            if (page == DeskPage.Planning) RefreshPlanning(DateTimeOffset.Now);
        }

        private void OpenSettings(bool showArchiveSettings = false)
        {
            if (page == DeskPage.Settings || !CanLeaveEditor()) return;
            SetPage(DeskPage.Settings, "设置", BuildSettingsPage());
            if (showArchiveSettings)
            {
                UpdateLayout();
                archiveSettingsCard.BringIntoView();
            }
        }

        private void SetPage(DeskPage next, string title, UIElement content)
        {
            if (next != DeskPage.Summary && summaryFullScreen) SetSummaryFullScreen(false);
            page = next;
            UpdateWorkspaceAction();
            Element<TextBlock>("PageTitle").Text = title;
            Element<Button>("DeskNav").Style = Ui.Style(next == DeskPage.Desk ? "ActiveNav" : "Nav");
            Element<Button>("ArchiveNav").Style = Ui.Style(next == DeskPage.Archive ? "ActiveNav" : "Nav");
            Element<Button>("SummaryNav").Style = Ui.Style(next == DeskPage.Summary ? "ActiveNav" : "Nav");
            Element<Button>("PlanningNav").Style = Ui.Style(next == DeskPage.Planning ? "ActiveNav" : "Nav");
            Element<Button>("MemoNav").Style = Ui.Style(next == DeskPage.Memo ? "ActiveNav" : "Nav");
            Element<Button>("SettingsNav").Style = Ui.Style(next == DeskPage.Settings ? "ActiveNav" : "Nav");
            Element<Button>("HelpButton").Style = next == DeskPage.Help ? Ui.Style("Quiet") : (Style)TryFindResource(typeof(Button));
            Element<StackPanel>("Dashboard").Visibility = next == DeskPage.Desk ? Visibility.Visible : Visibility.Collapsed;
            var other = Element<ContentControl>("OtherPage");
            other.Content = content;
            other.Visibility = content == null ? Visibility.Collapsed : Visibility.Visible;
            Element<ScrollViewer>("PageScroll").ScrollToTop();
            if (!store.Recovered) Banner("");
            if (next == DeskPage.Summary) SizeSummaryLayout();
            if (next == DeskPage.Memo) SizeMemoLayout();
        }

        private void SetSummaryFullScreen(bool active)
        {
            if (summaryFullScreen == active || page != DeskPage.Summary) return;
            summaryFullScreen = active;
            if (active)
            {
                windowedState = WindowState;
                windowedStyle = WindowStyle;
                windowedResizeMode = ResizeMode;
                sidebarWidth = shell.ColumnDefinitions[0].Width;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
                shell.ColumnDefinitions[0].Width = new GridLength(0);
            }
            else
            {
                WindowStyle = windowedStyle;
                ResizeMode = windowedResizeMode;
                WindowState = windowedState;
                shell.ColumnDefinitions[0].Width = sidebarWidth;
            }
            var visibility = active ? Visibility.Collapsed : Visibility.Visible;
            Element<Border>("Sidebar").Visibility = visibility;
            Element<DockPanel>("PageHeader").Visibility = visibility;
            Element<ScrollViewer>("PageScroll").ScrollToTop();
            SizeSummaryLayout();
        }

        private void SizeSummaryLayout()
        {
            fullScreenButton.Content = summaryFullScreen ? "退出全屏" : "全屏";
            summaryLayout.ColumnDefinitions[2].Width = summaryFullScreen ? new GridLength(295) : new GridLength(1, GridUnitType.Star);
            var margin = Element<StackPanel>("PageContent").Margin;
            var header = Element<DockPanel>("PageHeader");
            double headerHeight = summaryFullScreen ? 0 : header.ActualHeight + header.Margin.Top + header.Margin.Bottom;
            var viewport = Element<ScrollViewer>("PageScroll").ViewportHeight;
            double minimum = 570 + Math.Max(0, state.Appearance.InterfaceSize - AppearanceSettings.DefaultSize) * 10;
            summaryLayout.Height = Math.Max(minimum, viewport - margin.Top - margin.Bottom - headerHeight);
        }

        internal bool HasUnsavedSummary
        {
            get { return page == DeskPage.Summary && summaryInput.ReadMarkdown() != savedSummary; }
        }

        internal bool CanLeaveEditor()
        {
            if (page == DeskPage.Memo) return SaveMemo();
            if (!HasUnsavedSummary) return true;
            var dialog = new SummaryLeaveDialog(this);
            if (dialog.ShowDialog() != true) return false;
            return dialog.Choice == SummaryDeparture.Discard || (dialog.Choice == SummaryDeparture.Save && SaveSummary());
        }

        private UIElement BuildSummaryPage()
        {
            summaryLayout = new Grid();
            summaryLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.15, GridUnitType.Star) });
            summaryLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            summaryLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 181, MaxWidth = 340 });
            var form = new DockPanel();
            var editorHeader = new StackPanel();
            var tabBar = new DockPanel { Margin = new Thickness(0, 0, 0, 15) };
            fullScreenButton = Ui.Button("全屏", delegate { SetSummaryFullScreen(!summaryFullScreen); });
            fullScreenButton.ToolTip = "F11 切换全屏 · Esc 退出全屏";
            DockPanel.SetDock(fullScreenButton, Dock.Right);
            tabBar.Children.Add(fullScreenButton);
            var tabs = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (ReportKind kind in Enum.GetValues(typeof(ReportKind)))
            {
                if (kind == ReportKind.Daily && !state.Settings.DailyEnabled ||
                    kind == ReportKind.Weekly && !state.Settings.WeeklyEnabled ||
                    kind == ReportKind.Monthly && !state.Settings.MonthlyEnabled ||
                    kind == ReportKind.Custom && !state.Settings.CustomEnabled) continue;
                var tab = Ui.Button(ReportName(kind), delegate { OpenSummary(summaryAnchor, kind, true); }, summaryKind == kind ? "Quiet" : null);
                tab.Margin = new Thickness(0, 0, 7, 0);
                tabs.Children.Add(tab);
            }
            tabBar.Children.Add(tabs);
            editorHeader.Children.Add(tabBar);

            var existing = state.FindSummary(summaryDate, summaryKind);
            var period = Ui.Text(MarkdownExport.SummaryTitle(summaryKind, summaryDate, existing == null ? state.Settings.CustomDays : existing.SpanDays), "SectionTitle");
            period.TextWrapping = TextWrapping.Wrap;
            editorHeader.Children.Add(period);
            var date = new DatePicker {
                SelectedDate = summaryAnchor, Width = 154, HorizontalAlignment = HorizontalAlignment.Left,
                DisplayDateStart = new DateTime(1900, 1, 1), DisplayDateEnd = new DateTime(9998, 12, 31)
            };
            summaryPicker = date;
            bool restoringDate = false;
            date.SelectedDateChanged += delegate {
                if (restoringDate) return;
                if (!date.SelectedDate.HasValue || !OpenSummary(date.SelectedDate.Value, summaryKind))
                {
                    restoringDate = true;
                    date.SelectedDate = summaryAnchor;
                    restoringDate = false;
                }
            };
            Ui.Label(editorHeader, summaryKind == ReportKind.Daily ? "总结日期" : summaryKind == ReportKind.Weekly ? "选择周内任一天" : "选择周期内任一天", date);

            var prior = state.FindSummary(summaryDate, summaryKind);
            summaryInput = new SummaryEditor(prior, Banner, summaryLive) { Style = Ui.Style("SummarySurface") };
            savedSummary = summaryInput.ReadMarkdown();
            if (summaryKind == ReportKind.Daily && summaryDate == DateTime.Today && String.IsNullOrWhiteSpace(savedSummary))
            {
                var items = state.DailyPrefillItems(summaryDate).ToArray();
                var completed = MarkdownExport.CompletedItems(items);
                if (completed.Length > 0)
                    summaryInput.ReplaceMarkdown(completed, MarkdownExport.TaskImages(items).ToList());
            }
            var bodyHeader = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
            if (summaryKind == ReportKind.Daily && summaryDate == DateTime.Today)
            {
                var editor = summaryInput;
                var fill = Ui.Button("填入今日完成", delegate {
                    if (summaryKind != ReportKind.Daily || summaryDate != DateTime.Today || editor.Visibility != Visibility.Visible ||
                        !String.IsNullOrWhiteSpace(editor.ReadMarkdown())) return;
                    var items = state.CompletedOn(summaryDate).ToArray();
                    string completed = MarkdownExport.CompletedItems(items);
                    if (completed.Length == 0) { Banner("今天还没有完成的事项。"); return; }
                    editor.Focus();
                    editor.ReplaceMarkdown(completed, MarkdownExport.TaskImages(items).ToList());
                    Banner("已填入今日完成事项。");
                }, "Quiet");
                fill.Padding = new Thickness(9, 5, 9, 5);
                fill.ToolTip = "日报正文为空时填入今天完成的全部事项";
                ToolTipService.SetShowOnDisabled(fill, true);
                Action updateFill = delegate {
                    fill.IsEnabled = editor.Visibility == Visibility.Visible && String.IsNullOrWhiteSpace(editor.ReadMarkdown());
                };
                editor.TextChanged += delegate { updateFill(); };
                editor.IsVisibleChanged += delegate { updateFill(); };
                updateFill();
                DockPanel.SetDock(fill, Dock.Right);
                bodyHeader.Children.Add(fill);
            }
            bodyHeader.Children.Add(new TextBlock { Text = "总结正文", FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            editorHeader.Children.Add(bodyHeader);
            AutomationProperties.SetName(summaryInput, "总结正文");
            DockPanel.SetDock(editorHeader, Dock.Top);
            form.Children.Add(editorHeader);
            var actions = new WrapPanel { Margin = new Thickness(0, 11, 0, 0) };
            var save = Ui.Button("保存总结", delegate { SaveSummary(); }, "Primary");
            var copy = Ui.Button("复制 Markdown", delegate {
                var images = new List<SummaryImage>();
                string text = summaryInput.ReadMarkdown(images);
                if (String.IsNullOrWhiteSpace(text)) { Banner("请先填写总结正文或粘贴图片。"); return; }
                try
                {
                    CopyMarkdown(MarkdownExport.WithEmbeddedImages(MarkdownExport.Summary(summaryKind, summaryDate, text, state.Settings.CustomDays), images),
                        images.Count == 0 ? "已复制 Markdown。" : "已复制带图 Markdown。请在支持内嵌图片的工具中预览。");
                }
                catch (Exception ex) { Banner("复制失败：" + ex.Message); }
            });
            var export = Ui.Button("导出当前篇", delegate {
                var images = new List<SummaryImage>();
                string text = summaryInput.ReadMarkdown(images);
                if (String.IsNullOrWhiteSpace(text)) { Banner("请先填写总结正文或粘贴图片。"); return; }
                string markdown = MarkdownExport.Summary(summaryKind, summaryDate, text, state.Settings.CustomDays);
                ExportFile(SummaryFilename(), ReportFormats, dialog => MarkdownExport.WriteWithImages(store, dialog.FileName, markdown, images, state.Appearance.SeparateExportImages));
            });
            export.ToolTip = "将当前编辑的工作总结导出为 Markdown、网页或压缩包";
            foreach (var button in new[] { save, copy, export })
            {
                button.Margin = new Thickness(0, 0, 6, 5);
                actions.Children.Add(button);
            }
            DockPanel.SetDock(actions, Dock.Bottom);
            form.Children.Add(actions);
            form.Children.Add(BuildSummaryPaper(summaryInput));
            form.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    SaveSummary();
                }
            };
            summaryLayout.Children.Add(WorkspacePanel(form));

            var history = new DockPanel();
            var calendar = BuildReportCalendar();
            DockPanel.SetDock(calendar, Dock.Top);
            history.Children.Add(calendar);
            var historyHeader = new StackPanel();
            historyHeader.Children.Add(Ui.Text(ReportName(summaryKind) + "历史", "SectionTitle"));
            selectExportButton = Ui.Button("勾选导出", delegate { ExportSelectedSummaries(); });
            selectExportButton.HorizontalAlignment = HorizontalAlignment.Left;
            selectExportButton.Padding = new Thickness(9, 5, 9, 5);
            selectExportButton.Margin = new Thickness(0, 7, 5, 0);
            var moreExport = Ui.Button("更多导出功能", delegate {
                new DeskPrompt(this, "更多导出功能", "请到「设置 → 导入与导出」选择「导出事项」或「导出工作总结」，可按时间范围导出。").ShowDialog();
            });
            moreExport.Padding = selectExportButton.Padding;
            moreExport.Margin = new Thickness(0, 7, 0, 0);
            var exportActions = new WrapPanel();
            exportActions.Children.Add(selectExportButton);
            exportActions.Children.Add(moreExport);
            historyHeader.Children.Add(exportActions);
            DockPanel.SetDock(historyHeader, Dock.Top);
            history.Children.Add(historyHeader);
            historyRows = new StackPanel();
            history.Children.Add(new ScrollViewer { Content = historyRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 9, 0, 0) });
            var historyCard = WorkspacePanel(history, true);
            Grid.SetColumn(historyCard, 2);
            summaryLayout.Children.Add(historyCard);
            RefreshReportCalendar();
            return summaryLayout;
        }

        private void ExportSelectedSummaries()
        {
            var dialog = new SummaryExportDialog(this, CalendarReports());
            if (dialog.ShowDialog() != true) return;
            ExportSummaries(dialog.SelectedReports, ReportName(summaryKind));
        }

        private void ExportSummaries(WorkSummary[] reports, string name)
        {
            ExportFile(name + "-" + WorkState.PeriodKey(DateTime.Today, false), ReportFormats,
                file => MarkdownExport.WriteSummaries(store, file.FileName, reports, state.Appearance.SeparateExportImages));
        }

        private static string ReportName(ReportKind kind) { return kind == ReportKind.Weekly ? "周报" : kind == ReportKind.Monthly ? "月报" : kind == ReportKind.Custom ? "自定义总结" : "日报"; }
        private string SummaryFilename() { return ReportName(summaryKind) + "-" + WorkState.PeriodKey(summaryDate, false); }

        private bool SaveSummary()
        {
            var images = new List<SummaryImage>();
            string value = summaryInput.ReadMarkdown(images);
            bool clear = String.IsNullOrWhiteSpace(value);
            if (clear && state.FindSummary(summaryDate, summaryKind) == null)
            {
                Banner("请先填写总结正文或粘贴图片。");
                summaryInput.Focus();
                return false;
            }
            if (value.Length > 40000) { Banner("总结正文最多可保存 40000 个字符。"); return false; }
            var next = state.Copy();
            next.SetSummary(summaryDate, summaryKind, value, DateTime.UtcNow, images);
            if (!Commit(next)) return false;
            savedSummary = value;
            Banner(ReportName(summaryKind) + (clear ? "已清除。" : "已保存。"));
            RefreshReportCalendar();
            return true;
        }

        private void RefreshHistory(WorkSummary[] reports)
        {
            selectExportButton.IsEnabled = reports.Length != 0;
            historyRows.Children.Clear();
            foreach (var summary in reports)
            {
                DateTime date = DateTime.ParseExact(summary.Period, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool selected = date == summaryDate;
                var button = Ui.Button(summary.Period, delegate { OpenSummary(date, summaryKind, true); }, selected ? "Primary" : null);
                button.Padding = new Thickness(13, 8, 13, 8);
                button.Margin = new Thickness(0, 0, 4, 6);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                if (selected) AutomationProperties.SetItemStatus(button, "正在查看");
                button.ToolTip = "查看总结";
                button.ToolTipOpening += delegate {
                    try
                    {
                        string preview = SummaryImage.Reference.Replace(summary.Text, "[截图]");
                        button.ToolTip = preview.Length <= 180 ? preview : preview.Substring(0, 180) + "…";
                    }
                    catch (Exception) { button.ToolTip = "无法读取总结预览。"; }
                };
                historyRows.Children.Add(button);
            }
            if (reports.Length == 0) historyRows.Children.Add(Ui.Text("这段时间没有已保存的" + ReportName(summaryKind) + "。", "Hint"));
        }

        private TextBox workspaceShortcutBox;
        private TextBox memoShortcutBox;

        internal bool IsRecordingWorkspaceShortcut
        {
            get { return IsActive && workspaceShortcutBox != null &&
                (workspaceShortcutBox.IsKeyboardFocused || memoShortcutBox.IsKeyboardFocused); }
        }

        private Border BuildWorkspaceShortcutCard()
        {
            var content = new StackPanel();
            content.Children.Add(Ui.Text("全局快捷键", "SectionTitle"));
            content.Children.Add(Ui.Text("点击输入框录入组合键。组合键也会传给当前应用。", "Hint"));
            int shortcut = state.WorkspaceShortcut;
            int memoShortcut = WorkspaceShortcut.MemoBinding(state);
            var workspaceInput = ShortcutInput(shortcut, chord => shortcut = chord);
            var memoInput = ShortcutInput(memoShortcut, chord => memoShortcut = chord);
            workspaceShortcutBox = workspaceInput;
            memoShortcutBox = memoInput;
            Ui.Label(content, "显示主窗口或收回托盘", workspaceInput);
            Ui.Label(content, "直接打开备忘录", memoInput);
            content.Children.Add(Ui.Text("自定义时可使用 Ctrl、Alt 或 Shift 加字母、数字或 F1–F12。", "Hint"));
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(Ui.Button("恢复默认快捷键", delegate {
                shortcut = 0;
                memoShortcut = WorkspaceShortcut.CtrlAlt;
                workspaceInput.Text = WorkspaceShortcut.Describe(shortcut);
                memoInput.Text = WorkspaceShortcut.Describe(memoShortcut);
            }, "Quiet"));
            buttons.Children.Add(Ui.Button("保存快捷键", delegate {
                if (shortcut == memoShortcut)
                {
                    Banner("请为主窗口和备忘录设置不同的快捷键。");
                    return;
                }
                var next = state.Copy();
                next.WorkspaceShortcut = shortcut;
                next.MemoShortcut = memoShortcut == WorkspaceShortcut.CtrlAlt ? null : (int?)memoShortcut;
                if (Commit(next)) Banner("全局快捷键已保存。");
            }));
            content.Children.Add(buttons);
            var card = Ui.Card(content);
            card.Margin = new Thickness(0, 12, 0, 0);
            return card;
        }

        private static TextBox ShortcutInput(int initial, Action<int> record)
        {
            var input = new TextBox { IsReadOnly = true, Width = 200, HorizontalAlignment = HorizontalAlignment.Left,
                Text = WorkspaceShortcut.Describe(initial) };
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                int chord = WorkspaceShortcut.Chord(KeyInterop.VirtualKeyFromKey(key), Keyboard.Modifiers);
                if (chord == 0) return;
                e.Handled = true;
                record(chord);
                input.Text = WorkspaceShortcut.Describe(chord);
            };
            return input;
        }

        private UIElement BuildSettingsPage()
        {
            var panels = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
            panels.Children.Add(BuildThemeCard());
            panels.Children.Add(BuildWorkspaceShortcutCard());
            var transfer = BuildImportExportCard();
            transfer.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(transfer);
            var typography = BuildAppearanceCard();
            typography.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(typography);
            var taskDefaults = BuildTaskDefaultsCard();
            taskDefaults.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(taskDefaults);
            var focusSettings = BuildFocusSettingsCard();
            focusSettings.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(focusSettings);
            var taskGroups = BuildTaskGroupsCard();
            taskGroups.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(taskGroups);
            archiveSettingsCard = BuildArchiveSettingsCard();
            archiveSettingsCard.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(archiveSettingsCard);
            var schedules = new StackPanel();
            schedules.Children.Add(Ui.Text("工作总结周期与提醒", "SectionTitle"));
            var settings = state.Settings;
            schedules.Children.Add(Ui.Text("至少开启一种工作总结周期；新安装默认开启日报和周报。", "Hint"));
            var daily = new CheckBox { Content = "显示日报并每天提醒", IsChecked = settings.DailyEnabled, Style = Ui.Style("FormToggle") };
            var weekly = new CheckBox { Content = "显示周报并提醒", IsChecked = settings.WeeklyEnabled, Style = Ui.Style("FormToggle") };
            var monthly = new CheckBox { Content = "显示月报并在每月最后一天提醒", IsChecked = settings.MonthlyEnabled, Style = Ui.Style("FormToggle") };
            var custom = new CheckBox { Content = "显示自定义周期总结并在周期末提醒", IsChecked = settings.CustomEnabled, Style = Ui.Style("FormToggle") };
            var customDays = new TextBox { Text = settings.CustomDays > 0 ? settings.CustomDays.ToString(CultureInfo.InvariantCulture) : "10", Width = 75, HorizontalAlignment = HorizontalAlignment.Left };
            var dailyTime = TimeBox(settings.DailyMinute);
            var weeklyTime = TimeBox(settings.WeeklyMinute);
            var weekday = new ComboBox { ItemsSource = Weekdays, SelectedIndex = (int)settings.WeeklyDay, Width = 122, HorizontalAlignment = HorizontalAlignment.Left };
            var dailyPanel = new StackPanel();
            dailyPanel.Children.Add(daily);
            Ui.Label(dailyPanel, "日报时间（24 小时制）", dailyTime);
            var weeklyPanel = new StackPanel();
            weeklyPanel.Children.Add(weekly);
            var weeklyFields = new WrapPanel();
            var weekdayField = new StackPanel { Margin = new Thickness(0, 0, 15, 0) };
            var weeklyTimeField = new StackPanel();
            Ui.Label(weekdayField, "周报星期", weekday);
            Ui.Label(weeklyTimeField, "周报时间（24 小时制）", weeklyTime);
            weeklyFields.Children.Add(weekdayField);
            weeklyFields.Children.Add(weeklyTimeField);
            weeklyPanel.Children.Add(weeklyFields);
            var customPanel = new StackPanel();
            customPanel.Children.Add(custom);
            Ui.Label(customPanel, "每隔多少天写一篇（2–3650 天）", customDays);
            customPanel.Children.Add(Ui.Text(String.IsNullOrEmpty(settings.CustomStart)
                ? "首次启用当天为周期起点。" : "周期起点：" + settings.CustomStart, "Hint"));
            schedules.Children.Add(Ui.FormGroup(dailyPanel));
            schedules.Children.Add(Ui.FormGroup(weeklyPanel));
            schedules.Children.Add(Ui.FormGroup(monthly));
            schedules.Children.Add(Ui.FormGroup(customPanel));
            var save = Ui.Button("保存工作总结设置", delegate {
                if (daily.IsChecked != true && weekly.IsChecked != true && monthly.IsChecked != true && custom.IsChecked != true)
                {
                    new DeskPrompt(this, "需要保留工作总结周期", "日报、周报、月报和自定义周期不能全部关闭。请至少开启一种，再保存设置。").ShowDialog();
                    return;
                }
                TimeSpan dayClock, weekClock;
                int days;
                bool validDaily = Ui.TryTime(dailyTime.Text, out dayClock);
                bool validWeekly = Ui.TryTime(weeklyTime.Text, out weekClock);
                if ((daily.IsChecked == true && !validDaily) || (weekly.IsChecked == true && (!validWeekly || weekday.SelectedIndex < 0)))
                {
                    Banner("请输入有效的提醒时间，例如 17:00，并选择周报星期。");
                    return;
                }
                if (custom.IsChecked == true && (!Int32.TryParse(customDays.Text, out days) || days < 2 || days > 3650))
                {
                    Banner("自定义周期请输入 2 到 3650 天。");
                    return;
                }
                if (!Int32.TryParse(customDays.Text, out days) || days < 2 || days > 3650) days = settings.CustomDays > 0 ? settings.CustomDays : 10;
                var next = state.Copy();
                next.Settings = new ReminderSettings {
                    DailyEnabled = daily.IsChecked == true,
                    DailyMinute = validDaily ? (int)dayClock.TotalMinutes : state.Settings.DailyMinute,
                    WeeklyEnabled = weekly.IsChecked == true,
                    WeeklyMinute = validWeekly ? (int)weekClock.TotalMinutes : state.Settings.WeeklyMinute,
                    WeeklyDay = weekday.SelectedIndex >= 0 ? (DayOfWeek)weekday.SelectedIndex : state.Settings.WeeklyDay,
                    MonthlyEnabled = monthly.IsChecked == true,
                    CustomEnabled = custom.IsChecked == true,
                    CustomDays = days,
                    CustomStart = custom.IsChecked == true && String.IsNullOrEmpty(settings.CustomStart) ? WorkState.PeriodKey(DateTime.Today, false) : settings.CustomStart
                };
                if (Commit(next)) Banner("工作总结设置已保存。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 15, 0, 0);
            schedules.Children.Add(save);
            var reminderCard = Ui.Card(schedules);
            reminderCard.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(reminderCard);
            var storage = BuildDataStorageCard();
            storage.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(storage);

            var local = new StackPanel();
            local.Children.Add(Ui.Text("启动与托盘", "SectionTitle"));
            var startup = new CheckBox { Content = "登录 Windows 后启动待办笔记", Margin = new Thickness(0, 11, 0, 0), Style = Ui.Style("FormToggle") };
            try { startup.IsChecked = StartupRegistration.Enabled; }
            catch (Exception ex) { startup.IsEnabled = false; startup.ToolTip = ex.Message; }
            bool reverting = false;
            RoutedEventHandler changeStartup = delegate {
                if (reverting) return;
                bool enabled = startup.IsChecked == true;
                try { StartupRegistration.SetEnabled(enabled); Banner(enabled ? "登录启动已开启。" : "登录启动已关闭。"); }
                catch (Exception ex)
                {
                    reverting = true;
                    startup.IsChecked = !enabled;
                    reverting = false;
                    Banner("无法更改登录启动：" + ex.Message);
                }
            };
            startup.Checked += changeStartup;
            startup.Unchecked += changeStartup;
            local.Children.Add(startup);
            var hint = Ui.Text("关闭窗口后，待办笔记会留在系统托盘。", "Hint");
            hint.Margin = new Thickness(0, 9, 0, 8);
            local.Children.Add(hint);
            var trayCard = Ui.Card(local);
            trayCard.Margin = new Thickness(0, 12, 0, 0);
            panels.Children.Add(trayCard);
            return panels;
        }

        private Border BuildTaskDefaultsCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("新建事项", "SectionTitle"));
            var field = new StackPanel();
            var deadline = TimeBox(state.DefaultTaskDeadlineMinute);
            Ui.Label(field, "默认截止时间（24 小时制）", deadline);
            var hint = Ui.Text("当天已到这个时间时，默认截止日期为次日。", "Hint");
            hint.Margin = new Thickness(0, 6, 0, 0);
            field.Children.Add(hint);
            panel.Children.Add(Ui.FormGroup(field));
            var save = Ui.Button("保存默认时间", delegate {
                TimeSpan time;
                if (!Ui.TryTime(deadline.Text, out time))
                {
                    Banner("请输入有效的截止时间，例如 18:00。");
                    deadline.Focus();
                    return;
                }
                var next = state.Copy();
                next.NewTaskDeadlineMinute = (int)time.TotalMinutes;
                if (!Commit(next)) return;
                deadline.Text = Ui.Clock(next.DefaultTaskDeadlineMinute);
                Banner("新建事项的默认截止时间已保存。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 13, 0, 0);
            panel.Children.Add(save);
            return Ui.Card(panel);
        }

        private Border BuildFocusSettingsCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("今日重点", "SectionTitle"));
            var limitBox = new TextBox { Text = state.FocusLimit.ToString(CultureInfo.InvariantCulture),
                Width = 82, MaxLength = 2, HorizontalAlignment = HorizontalAlignment.Left };
            Ui.Label(panel, "最多选择几项（1–20）", limitBox);
            AutomationProperties.SetName(limitBox, "今日重点最多数量");
            var hint = Ui.Text("默认最多 3 项。调低数量前，请先从工作规划中移出多余的今日重点。", "Hint");
            hint.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(hint);
            var save = Ui.Button("保存今日重点设置", delegate {
                int limit;
                if (!Int32.TryParse(limitBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out limit) ||
                    limit < 1 || limit > WorkState.MaxFocusLimit)
                {
                    Banner("今日重点最多数量请输入 1 到 " + WorkState.MaxFocusLimit + " 之间的整数。");
                    limitBox.Focus();
                    return;
                }
                int selected = state.FocusItems(DateTime.Today).Length;
                if (limit < selected)
                {
                    Banner("今天已有 " + selected + " 项重点，请先移出多余事项再调低上限。");
                    return;
                }
                var next = state.Copy();
                next.TodayFocusLimit = limit == WorkState.DefaultFocusLimit ? (int?)null : limit;
                if (Commit(next)) Banner("今日重点最多数量已保存为 " + limit + " 项。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 13, 0, 0);
            panel.Children.Add(save);
            return Ui.Card(panel);
        }

        private Border BuildArchiveSettingsCard()
        {
            var content = new StackPanel();
            content.Children.Add(Ui.Text("事项自动归档", "SectionTitle"));
            var hint = Ui.Text("分别设置保留天数。0 表示关闭，1 天按 24 小时计算。归档后可在「事项归档」中查看或恢复。", "Hint");
            hint.Margin = new Thickness(0, 5, 0, 0);
            content.Children.Add(hint);

            var completed = new TextBox { Text = state.Archiving.CompletedDays.ToString(CultureInfo.InvariantCulture), Width = 82, MaxLength = 4,
                HorizontalAlignment = HorizontalAlignment.Left };
            var overdue = new TextBox { Text = state.Archiving.OverdueDays.ToString(CultureInfo.InvariantCulture), Width = 82, MaxLength = 4,
                HorizontalAlignment = HorizontalAlignment.Left };
            var completedField = new StackPanel { Margin = new Thickness(0, 0, 26, 0) };
            Ui.Label(completedField, "完成后归档（天）", completed);
            var overdueField = new StackPanel();
            Ui.Label(overdueField, "逾期后归档（天）", overdue);
            var fields = new WrapPanel();
            fields.Children.Add(completedField);
            fields.Children.Add(overdueField);
            content.Children.Add(Ui.FormGroup(fields));

            var save = Ui.Button("保存归档设置", delegate {
                int completedDays, overdueDays;
                if (!Int32.TryParse(completed.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out completedDays) ||
                    !Int32.TryParse(overdue.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out overdueDays) ||
                    !ArchiveSettings.IsValidDayCount(completedDays) || !ArchiveSettings.IsValidDayCount(overdueDays))
                {
                    Banner("请输入 0 到 " + ArchiveSettings.MaxDays + " 之间的整数天数。");
                    return;
                }
                var next = state.Copy();
                next.Archiving = new ArchiveSettings { CompletedDays = completedDays, OverdueDays = overdueDays };
                next.ArchiveAgedTasks(DateTime.UtcNow);
                if (Commit(next)) Banner("归档设置已保存，符合条件的事项已移至「事项归档」。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 13, 0, 0);
            content.Children.Add(save);
            return Ui.Card(content);
        }

        private Border BuildAppearanceCard()
        {
            var content = new StackPanel();
            content.Children.Add(Ui.Text("字体与字号", "SectionTitle"));
            var appearance = state.Appearance;
            var fonts = new[] { DefaultFontChoice }.Concat(Ui.InstalledFonts()).ToArray();
            var interfaceFont = FontChoice(fonts, appearance.InterfaceFont);
            var editorFont = FontChoice(fonts, appearance.EditorFont);
            var interfaceSize = SizeChoice(appearance.InterfaceSize, AppearanceSettings.MaxInterfaceSize);
            var editorSize = SizeChoice(appearance.EditorSize, AppearanceSettings.MaxEditorSize);
            content.Children.Add(AppearanceGroup("界面字体", "界面字号", interfaceFont, interfaceSize));
            content.Children.Add(AppearanceGroup("编辑框字体", "编辑框字号", editorFont, editorSize));
            var save = Ui.Button("保存字体设置", delegate {
                var next = state.Copy();
                next.Appearance = state.Appearance.Copy();
                next.Appearance.InterfaceFont = interfaceFont.SelectedIndex > 0 ? (string)interfaceFont.SelectedItem : null;
                next.Appearance.InterfaceSize = (int)interfaceSize.SelectedItem;
                next.Appearance.EditorFont = editorFont.SelectedIndex > 0 ? (string)editorFont.SelectedItem : null;
                next.Appearance.EditorSize = (int)editorSize.SelectedItem;
                if (!Commit(next)) return;
                Ui.ApplyTypography(state.Appearance);
                UpdateTaskTableHeading();
                UpdateWorkspaceColumns();
                SizeTaskToolbar();
                RefreshDashboard();
                Banner("字体和字号已保存并应用。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 13, 0, 0);
            content.Children.Add(save);
            return Ui.Card(content);
        }

        private static Border AppearanceGroup(string fontLabel, string sizeLabel, ComboBox font, ComboBox size)
        {
            var fields = new WrapPanel();
            var fontField = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            var sizeField = new StackPanel();
            Ui.Label(fontField, fontLabel, font);
            Ui.Label(sizeField, sizeLabel, size);
            fields.Children.Add(fontField);
            fields.Children.Add(sizeField);
            return Ui.FormGroup(fields);
        }

        private static ComboBox FontChoice(string[] fonts, string selected)
        {
            int index = Array.FindIndex(fonts, name => String.Equals(name, selected, StringComparison.CurrentCultureIgnoreCase));
            return new ComboBox { Width = 215, ItemsSource = fonts, SelectedIndex = Math.Max(0, index), MaxDropDownHeight = 285 };
        }

        private static ComboBox SizeChoice(int selected, int maximum)
        {
            return new ComboBox {
                Width = 75, ItemsSource = Enumerable.Range(AppearanceSettings.MinSize, maximum - AppearanceSettings.MinSize + 1).ToArray(),
                SelectedItem = selected, MaxDropDownHeight = 285
            };
        }

        private static TextBox TimeBox(int minute)
        {
            return new TextBox { Text = Ui.Clock(minute), MaxLength = 5, Width = 79, HorizontalAlignment = HorizontalAlignment.Left };
        }

        private void CopyMarkdown(string data, string message = "已复制 Markdown。")
        {
            try { Clipboard.SetText(data, TextDataFormat.UnicodeText); Banner(message); }
            catch (Exception ex) { Banner("复制失败：" + ex.Message); }
        }

        private void ExportPlan(bool copy)
        {
            var now = DateTimeOffset.Now;
            try
            {
                var markdown = MarkdownExport.Plan(state, now);
                var images = MarkdownExport.TaskImages(state.Tasks.Concat(state.ArchivedTasks())).ToArray();
                if (copy) CopyMarkdown(MarkdownExport.WithEmbeddedImages(markdown, images));
                else ExportFile("事项清单-" + WorkState.PeriodKey(now.Date, false), ReportFormats,
                    dialog => MarkdownExport.WriteWithImages(store, dialog.FileName, markdown, images, state.Appearance.SeparateExportImages));
            }
            catch (Exception ex) { Banner("无法读取事项清单：" + ex.Message); }
        }

        private void ExportBackup()
        {
            ExportFile("待办笔记备份-" + WorkState.PeriodKey(DateTime.Today, false),
                "完整数据备份 (*.json)|*.json|" + ReportFormats, dialog => {
                    if (System.IO.Path.GetExtension(dialog.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase)) store.BackUp(dialog.FileName, state);
                    else MarkdownExport.WriteWithImages(store, dialog.FileName, MarkdownExport.Archive(state, DateTimeOffset.Now),
                        MarkdownExport.ReportImages(state.Summaries).Concat(MarkdownExport.TaskImages(state.Tasks.Concat(state.ArchivedTasks())))
                            .Concat(MarkdownExport.MemoImages(state.Memos)),
                        state.Appearance.SeparateExportImages);
                });
        }

        private void ExportFile(string filename, string formats, Action<SaveFileDialog> write)
        {
            var dialog = new SaveFileDialog { Title = "保存到本机", FileName = filename, Filter = formats, AddExtension = true };
            try
            {
                if (dialog.ShowDialog(this) != true) return;
                write(dialog);
                string extension = System.IO.Path.GetExtension(dialog.FileName).ToLowerInvariant();
                string message = extension == ".zip" ? "压缩包已导出。解压后打开其中的 Markdown。" :
                    extension == ".html" ? "网页已导出。可以用浏览器打开。" : "文件已导出。";
                Banner(message + "\n" + dialog.FileName);
            }
            catch (Exception ex) { Banner("导出失败：" + ex.Message); }
        }
    }
}
