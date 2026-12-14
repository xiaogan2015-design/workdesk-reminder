using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WorkDesk
{
    internal static class DesktopChecks
    {
        private static int assertions;

        [STAThread]
        public static int Main(string[] args)
        {
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WorkDesk.Desktop." + Guid.NewGuid().ToString("N"));
            var store = new StateStore(folder);
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Program.LoadTheme(app);
                Check(RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly,
                    "WorkDesk uses software rendering.");
                if (args.Contains("--groups")) CheckTaskGroupVisuals(store);
                else if (args.Contains("--memos")) CheckMemoPage(store);
                else if (args.Contains("--summary-escapes")) CheckDailySummaryPrefill(store, true);
                else if (args.Contains("--shortcut"))
                {
                    CheckShortcutGestures();
                    CheckGlobalShortcut(store);
                }
                else if (args.Contains("--appearance")) CheckWorkspaceAppearance(store);
                else if (args.Contains("--archive-pagination")) CheckArchivePagination(store);
                else if (args.Contains("--image-preview")) CheckOriginalImagePreview();
                else if (args.Contains("--task-editor-layout")) CheckTaskEditorLayout(store);
                else if (args.Contains("--task-filter-scroll")) CheckTaskShortcutsAndScrolling(store);
                else if (args.Contains("--subtasks"))
                {
                    CheckSubtasks(store);
                    CheckTaskDrops(store);
                }
                else if (args.Contains("--virtualization"))
                {
                    CheckDashboardVirtualization(store);
                    CheckDashboardRefreshOnRestore(store);
                }
                else Run(store);
                app.Shutdown();
                Console.WriteLine("Passed {0} desktop checks.", assertions);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    File.Delete(store.FilePath);
                    File.Delete(store.FilePath + ".bak");
                    File.Delete(store.FilePath + ".tmp");
                    if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                }
            }
        }

        private static void Run(StateStore store)
        {
            CheckShortcutGestures();
            CheckTaskEditorLayout(store);
            var window = new MainWindow(store, store.Load());
            window.Show();
            window.UpdateLayout();
            Check(new[] { "WindowClose", "WindowMinimize", "WindowMaximize" }.All(name => {
                var button = (Button)window.Template.FindName(name, window);
                return button.IsVisible && button.ActualWidth == 64 && button.ActualHeight == 40;
            }), "The main window has three wider caption buttons.");
            var maximizeCaption = (Button)window.Template.FindName("WindowMaximize", window);
            Click(maximizeCaption);
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            Check(window.WindowState == WindowState.Maximized, "The wider maximize button maximizes the window.");
            window.UpdateLayout();
            var caption = (FrameworkElement)window.Template.FindName("WindowCaption", window);
            var workArea = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).WorkingArea;
            Check(caption.PointToScreen(new Point()).Y >= workArea.Top,
                "The maximized caption is fully inside the visible work area.");
            Click(maximizeCaption);
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            Check(window.WindowState == WindowState.Normal, "The caption button restores the window.");
            Check(window.Title == "待办笔记 · WorkDesk" && Descendants<TextBlock>(window).Any(block => block.Text == "待办笔记"),
                "The window title and sidebar show the current app name.");
            var sidebar = window.Element<Border>("Sidebar");
            Check(Descendants<Button>(sidebar).Select(AutomationProperties.GetName).SequenceEqual(new[] { "工作台", "工作规划", "备忘录", "工作总结", "事项归档", "设置" }),
                "The sidebar places Memos between Planning and Reports.");
            var add = window.Element<Button>("NewTask");
            var rows = window.Element<ItemsControl>("TaskRows");
            Check(window.Element<TextBlock>("PendingCount").Text == "0", "An empty dashboard starts at zero.");
            WithEditor(add, editor => {
                editor.UpdateLayout();
                var close = (Button)editor.Template.FindName("WindowClose", editor);
                Check(close.ActualWidth == 64 && close.ActualHeight == 40 &&
                    ((Button)editor.Template.FindName("WindowMaximize", editor)).IsVisible &&
                    editor.ResizeMode == ResizeMode.CanResizeWithGrip,
                    "Task dialogs provide a resize grip and a maximize button.");
                editor.Width = 540;
                editor.Height = 600;
                editor.UpdateLayout();
                var detailEditor = Find<SummaryEditor>(editor, "事项详情（选填）");
                double narrowWidth = detailEditor.ActualWidth;
                double shortHeight = detailEditor.ActualHeight;
                editor.Width = 800;
                editor.Height = 1000;
                editor.UpdateLayout();
                Check(detailEditor.ActualWidth > narrowWidth + 200 && detailEditor.ActualHeight > shortHeight + 50,
                    "Resizing a task dialog widens and lengthens the detail editor. " +
                    narrowWidth + "/" + shortHeight + " -> " + detailEditor.ActualWidth + "/" + detailEditor.ActualHeight +
                    " window " + editor.ActualHeight);
                Check(Find<TextBox>(editor, "截止时间").Text == "18:00", "New tasks use the default 18:00 deadline.");
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
                Check(Descendants<TextBlock>(editor).Any(t => t.Text == "请输入事项标题。"), "Blank titles stay in the editor.");
                Find<TextBox>(editor, "事项标题").Text = "核对计划";
                SetBody(Find<SummaryEditor>(editor, "事项详情（选填）"), "两条说明\n续行");
                var date = Find<DatePicker>(editor, "截止日期");
                date.ApplyTemplate();
                Click((Button)date.Template.FindName("PART_Button", date));
                Check(date.IsDropDownOpen, "The redesigned date field opens its calendar.");
                date.IsDropDownOpen = false;
                Find<TextBox>(editor, "截止时间").Text = "25:99";
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
                Check(Descendants<TextBlock>(editor).Any(t => t.Text.StartsWith("请选择有效的截止")), "Invalid deadlines stay in the editor.");
                Descendants<CheckBox>(editor).Single(c => (string)c.Content == "设置截止时间").IsChecked = false;
                Find<CheckBox>(editor, "设为今日重点").IsChecked = true;
                Find<ComboBox>(editor, "四象限分类").SelectedIndex = (int)TaskQuadrant.Schedule;
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
            });
            Check(window.State.Tasks.Single().Title == "核对计划" && !window.State.Tasks[0].DueUtc.HasValue, "Save creates an unscheduled item.");
            Check(window.Element<TextBlock>("PendingCount").Text == "1" && rows.Items.Count == 1, "Saving refreshes the dashboard.");
            Check(((Border)DashboardView(rows, 0)).Margin.Bottom > 0 && AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == "待处理",
                "Pending items appear in separate cards with a textual status.");
            var savedTask = store.Load().Tasks.Single();
            Check(savedTask.Notes == "两条说明\n续行" && savedTask.CreatedUtc.HasValue &&
                savedTask.CreatedUtc.Value.ToLocalTime().Date == DateTime.Today, "Notes and the creation date are persisted.");
            Click(window.Element<Button>("CopyPlan"));
            var copiedPlan = ReadClipboardText();
            Check(copiedPlan.Contains("事项标识：" + window.State.Tasks.Single().Id) &&
                copiedPlan.Contains("四象限：重要不紧急") && copiedPlan.Contains("今日重点：是") &&
                copiedPlan.Contains("事项详情：两条说明\n    续行"),
                "Copy List includes the full task details and multiline notes.");
            Check(store.Load().FocusItems(DateTime.Today).Single().Title == "核对计划" &&
                store.Load().Tasks.Single().Quadrant == TaskQuadrant.Schedule,
                "Creating a task saves its focus membership and quadrant together.");
            WithEditor((Border)DashboardView(rows, 0), editor => {
                Check(Find<CheckBox>(editor, "设为今日重点").IsChecked == true &&
                    Find<ComboBox>(editor, "四象限分类").SelectedIndex == (int)TaskQuadrant.Schedule,
                    "Editing a task displays its saved planning settings.");
                Find<CheckBox>(editor, "设为今日重点").IsChecked = false;
                Find<ComboBox>(editor, "四象限分类").SelectedIndex = (int)TaskQuadrant.Delegate;
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
            });
            Check(store.Load().FocusItems(DateTime.Today).Length == 0 &&
                store.Load().Tasks.Single().Quadrant == TaskQuadrant.Delegate,
                "Editing can remove today's focus and update the quadrant.");

            var filters = window.Element<WrapPanel>("Filters");
            Click((Button)filters.Children[1]);
            Check(Descendants<CheckBox>(rows).Count() == 0, "An unscheduled item is absent from Today's due list.");
            Click((Button)filters.Children[0]);
            DateTime started = DateTime.UtcNow.AddSeconds(-1);
            Descendants<CheckBox>(rows).Single().IsChecked = true;
            Check(window.State.Tasks[0].CompletedUtc >= started && window.State.Tasks[0].CompletedUtc <= DateTime.UtcNow,
                "Completing an item records the current time.");
            Check(window.Element<TextBlock>("PendingCount").Text == "0" && window.Element<TextBlock>("CompletedCount").Text == "1",
                "Completing an item updates both counts.");
            Click((Button)filters.Children[(int)TaskFilter.Completed]);
            Check(AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == "已完成" &&
                Descendants<TextBlock>(rows).Any(block => block.Text == "已完成" && block.Foreground == StatusTone.Completed.Text),
                "Completed cards visibly use the green state label.");
            var prior = DateTime.Today.AddDays(-1);
            WithEditor((Border)DashboardView(rows, 0), editor => {
                Find<DatePicker>(editor, "完成日期").SelectedDate = prior;
                Find<TextBox>(editor, "完成时间").Text = "15:30";
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
            });
            Check(window.State.Tasks[0].CompletedUtc.Value.ToLocalTime() == prior.AddHours(15.5), "Editing records the manually selected time.");
            Check(window.Element<TextBlock>("CompletedCount").Text == "0", "Today's count uses the actual completion date.");
            Descendants<CheckBox>(rows).Single().IsChecked = false;
            Check(!window.State.Tasks[0].CompletedUtc.HasValue, "Unchecking a completed item restores the pending state.");
            window.Close();

            var reopened = new MainWindow(store, store.Load());
            reopened.Show();
            Check(reopened.Element<TextBlock>("PendingCount").Text == "1", "Opening a fresh window loads the saved pending state.");
            WithEditor(reopened.Element<Button>("NewTask"), editor => {
                Find<TextBox>(editor, "事项标题").Text = "临时事项";
                Click(Descendants<Button>(editor).Single(b => b.Content as string == "保存事项"));
            });
            CheckDeletePrompt(reopened, store, false);
            Check(reopened.State.Tasks.Count == 2 && store.Load().Tasks.Count == 2, "Canceling the delete prompt preserves the task.");
            CheckDeletePrompt(reopened, store, true);
            Check(reopened.State.Tasks.Single().Title == "核对计划" && store.Load().Tasks.Single().Title == "核对计划",
                "Explicit confirmation deletes only the selected task and saves the change.");
            reopened.Close();

            CheckSummariesAndReminders(store);
            CheckTaskDeadlineDefaults(store);
            CheckTaskShortcutsAndScrolling(store);
            CheckDashboardVirtualization(store);
            CheckDashboardRefreshOnRestore(store);
            CheckTaskArchiving(store);
            CheckArchivePagination(store);
            CheckOriginalImagePreview();
            CheckHelpPage(store);
            CheckDailySummaryPrefill(store);
            CheckSummaryFormatting(store);
            CheckPlanningAndCalendar(store);
            CheckFocusSettings(store);
            CheckTaskSearch(store);
            CheckWorkspaceAppearance(store);
            CheckHorizontalScrollbar();
            CheckTaskDetails(store);
            CheckContentTransfer(store);
            CheckTaskGroups(store);
            CheckSubtasks(store);
            CheckTaskDrops(store);
            CheckMemoPage(store);
        }

        private static void CheckShortcutGestures()
        {
            const int ctrl = 0xA2;
            var gesture = new WorkspaceShortcut();
            Check(!gesture.Process(0, ctrl, false, 0, ModifierKeys.None) &&
                !gesture.Process(0, ctrl, true, 50, ModifierKeys.Control) &&
                !gesture.Process(0, ctrl, false, 100, ModifierKeys.None) &&
                gesture.Process(0, ctrl, true, 150, ModifierKeys.Control),
                "Two short Ctrl taps trigger the default shortcut.");
            gesture.Process(0, ctrl, false, 200, ModifierKeys.None);
            Check(!gesture.Process(0, ctrl, true, 250, ModifierKeys.Control), "A third Ctrl tap does not trigger again.");
            gesture.Process(0, ctrl, false, 300, ModifierKeys.None);
            gesture.Process(0, 'C', false, 350, ModifierKeys.Control);
            Check(!gesture.Process(0, ctrl, true, 400, ModifierKeys.Control), "Ctrl+C invalidates the pending double Ctrl.");
            gesture.Process(0, ctrl, false, 420, ModifierKeys.None);
            Check(!gesture.Process(0, ctrl, true, 850, ModifierKeys.Control), "Holding Ctrl does not count as a tap.");

            int chord = WorkspaceShortcut.Chord('D', ModifierKeys.Control | ModifierKeys.Shift);
            Check(WorkspaceShortcut.Describe(chord) == "Ctrl + Shift + D", "The shortcut label retains the D key.");
            Check(!gesture.Process(chord, 'D', false, 900, ModifierKeys.Control), "The custom shortcut requires all configured modifiers.");
            gesture.Process(chord, 'D', true, 910, ModifierKeys.Control);
            Check(gesture.Process(chord, 'D', false, 920, ModifierKeys.Control | ModifierKeys.Shift) &&
                !gesture.Process(chord, 'D', false, 930, ModifierKeys.Control | ModifierKeys.Shift),
                "A custom shortcut fires once even when its key repeats.");

            Check(TapMemoGesture(gesture, 1000), "One Ctrl+Alt press opens the memo even when held briefly.");
            Check(!TapMemoGesture(gesture, 1700, 'D'), "Ctrl+Alt with a third key does not open the memo.");
        }

        private static bool TapMemoGesture(WorkspaceShortcut gesture, uint time, int thirdKey = 0)
        {
            int binding = WorkspaceShortcut.CtrlAlt;
            gesture.Process(binding, 0xA2, false, time, ModifierKeys.None);
            gesture.Process(binding, 0xA4, false, time + 10, ModifierKeys.Control);
            if (thirdKey != 0)
                gesture.Process(binding, thirdKey, false, time + 20, ModifierKeys.Control | ModifierKeys.Alt);
            gesture.Process(binding, 0xA4, true, time + 500, ModifierKeys.Control | ModifierKeys.Alt);
            return gesture.Process(binding, 0xA2, true, time + 510, ModifierKeys.Control);
        }

        private static void CheckGlobalShortcut(StateStore store)
        {
            var seed = store.Load();
            seed.SetMemo(new Memo { Id = Guid.NewGuid().ToString("N"), Title = "已有备忘录", Text = "保留内容",
                UpdatedUtc = DateTime.UtcNow });
            var window = new MainWindow(store, seed);
            var foreground = new Window { Title = "WorkDesk shortcut check", Width = 240, Height = 110 };
            foreground.Show();
            PumpShortcutInput();
            foreground.Activate();
            PumpShortcutInput();
            using (var host = new DesktopHost(Application.Current, window))
            {
                host.Start();
                TapKey(0xA2);
                TapKey(0xA2);
                for (int i = 0; i < 10 && !window.IsActive; i++) PumpShortcutInput();
                Check(window.IsVisible && window.IsActive, "The global shortcut opens and activates a workspace started in the tray. " +
                    "Visible: " + window.IsVisible + ", active: " + window.IsActive + ", foreground active: " + foreground.IsActive +
                    ", banner: " + window.Element<TextBlock>("BannerMessage").Text);
                TapKey(0xA2);
                TapKey(0xA2);
                Check(!window.IsVisible, "The same global shortcut hides the workspace without exiting.");

                TapCtrlAlt();
                var body = Find<SummaryEditor>(window, "备忘录正文");
                Check(window.IsActive && body.IsKeyboardFocused && body.ReadMarkdown() == "",
                    "The default memo shortcut opens a blank memo with focus in its body.");
                body.ReplaceMarkdown("快捷记录", null);
                TapCtrlAlt();
                Check(body.IsKeyboardFocused && body.ReadMarkdown() == "快捷记录",
                    "The memo shortcut retains the current editor and its contents.");

                Click(Find<Button>(window.Element<Border>("Sidebar"), "设置"));
                var input = Descendants<TextBox>(window).Single(box => box.Text == "双击 Ctrl");
                input.Focus();
                PumpShortcutInput();
                Check(input.IsKeyboardFocused, "The shortcut field accepts keyboard focus.");
                PressCtrlKey(0x79);
                Check(input.Text == "Ctrl + F10", "Settings records the pressed shortcut.");
                var memoInput = Descendants<TextBox>(window).Single(box => box.Text == WorkspaceShortcut.Describe(WorkspaceShortcut.CtrlAlt));
                var save = Descendants<Button>(window).Single(button => Equals(button.Content, "保存快捷键"));
                memoInput.Focus();
                PumpShortcutInput();
                PressCtrlKey(0x79);
                Click(save);
                Check(window.State.WorkspaceShortcut == 0 && !window.State.MemoShortcut.HasValue,
                    "Settings refuses duplicate global shortcuts.");
                PressCtrlKey(0x78);
                Click(save);
                var saved = store.Load();
                Check(saved.WorkspaceShortcut == WorkspaceShortcut.Chord(0x79, ModifierKeys.Control) &&
                    saved.MemoShortcut == WorkspaceShortcut.Chord(0x78, ModifierKeys.Control),
                    "Both shortcut choices persist in the saved state.");
                Check(saved.Memos.Count() == 2 && saved.Memos.Any(memo => memo.Text == "保留内容"),
                    "Quick entry saves a separate memo and preserves the previous record.");

                window.Close();
                foreground.Activate();
                TapKey(0xA2);
                TapKey(0xA2);
                Check(!window.IsVisible, "The default gesture stops firing after the custom shortcut is saved.");
                PressCtrlKey(0x79);
                Check(window.IsVisible && window.IsActive, "The saved custom shortcut takes effect immediately.");
                window.Close();
                PressCtrlKey(0x78);
                Check(window.IsVisible && Find<SummaryEditor>(window, "备忘录正文").IsKeyboardFocused,
                    "The saved memo shortcut takes effect immediately.");
            }
            foreground.Close();
            window.Close();
        }

        private static void TapCtrlAlt()
        {
            PressCtrlKey(0xA4);
        }

        private static void PressCtrlKey(byte key)
        {
            keybd_event(0xA2, 0, 0, UIntPtr.Zero);
            TapKey(key);
            keybd_event(0xA2, 0, 2, UIntPtr.Zero);
            PumpShortcutInput();
        }

        private static void TapKey(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero);
            PumpShortcutInput();
            keybd_event(key, 0, 2, UIntPtr.Zero);
            PumpShortcutInput();
        }

        private static void PumpShortcutInput()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        }

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte key, byte scanCode, uint flags, UIntPtr extraInfo);


        private static void CheckMemoPage(StateStore store)
        {
            var seed = new WorkState();
            var task = new WorkItem { Title = "参照事项" };
            seed.Tasks.Add(task);
            store.Save(seed);
            var window = new MainWindow(store, store.Load());
            window.Show();
            try
            {
                var taskDelete = Find<Button>(window.Element<ItemsControl>("TaskRows"), "删除事项：" + task.Title);
                window.Activate();
                Click(window.Element<Button>("MemoNav"));
                window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                var title = Find<TextBox>(window, "备忘录标题");
                var body = Find<SummaryEditor>(window, "备忘录正文");
                Check(title.Text == "" && body.ReadMarkdown() == "" && FocusManager.GetFocusedElement(window) == body &&
                    Descendants<TextBlock>(window).Any(label => label.Text == "标题" && label.IsVisible) &&
                    !Descendants<Button>(window).Any(button => button.Content as string == "保存备忘录"),
                    "The memo page starts with a title placeholder and focus in the body, with no save button.");
                var add = Find<Button>(window, "新建备忘录");
                Click(add);
                Check(!store.Load().Memos.Any(), "A blank new memo does not create a record.");
                body.ReplaceMarkdown("第一行\r\n第二行", null);
                var frame = new DispatcherFrame();
                var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                wait.Tick += delegate { frame.Continue = false; };
                wait.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { wait.Stop(); }
                var first = store.Load().Memos.Single();
                Check(first.Title == "" && first.Text == "第一行\n第二行" &&
                    Find<Button>(window, "打开备忘录：未命名备忘录").IsVisible,
                    "Typing in the body automatically saves an untitled memo and adds it to history.");

                Click(add);
                title.Text = "第二条记录";
                body.ReplaceMarkdown("还没有到自动保存时间", null);
                Click(Find<Button>(window, "打开备忘录：未命名备忘录"));
                Check(store.Load().Memos.Single(memo => memo.Title == "第二条记录").Text == "还没有到自动保存时间" &&
                    body.ReadMarkdown() == first.Text && !body.CanUndo,
                    "Selecting another memo flushes pending edits before switching.");
                title.Text = "第一条记录";
                Click(window.Element<Button>("SettingsNav"));
                Check(store.Load().Memos.Count() == 2 && store.Load().Memos.Single(memo => memo.Id == first.Id).Title == "第一条记录" &&
                    Descendants<Button>(window).Any(button => button.Content as string == "导入备忘录") &&
                    Descendants<Button>(window).Any(button => button.Content as string == "导出备忘录"),
                    "Navigation persists edits to the same memo and Settings exposes both transfer actions.");
                Click(window.Element<Button>("MemoNav"));
                Check(Descendants<Button>(window).Select(AutomationProperties.GetName)
                    .Where(name => name.StartsWith("打开备忘录：")).SequenceEqual(new[] { "打开备忘录：第一条记录", "打开备忘录：第二条记录" }),
                    "History opens with the last updated memo first.");
                var selectedMemo = Find<Button>(window, "打开备忘录：第一条记录");
                var otherMemo = Find<Button>(window, "打开备忘录：第二条记录");
                var selectedRow = (Border)((DockPanel)selectedMemo.Parent).Parent;
                var otherRow = (Border)((DockPanel)otherMemo.Parent).Parent;
                Check(selectedRow.Background == AppearancePalette.Brush("AccentSoft") && otherRow.Background == Brushes.Transparent &&
                    selectedMemo.Background == Brushes.Transparent && otherMemo.Background == Brushes.Transparent &&
                    Find<Button>(window, "删除备忘录：第二条记录").Background == Brushes.Transparent,
                    "Only the entire selected row has an accent background; unselected rows and row buttons use the list background.");
                otherMemo.ApplyTemplate();
                otherMemo.Focus();
                var historyItem = (Border)otherMemo.Template.FindName("HistoryItem", otherMemo);
                Check(historyItem.Background == Brushes.Transparent && historyItem.BorderThickness == new Thickness(0) && historyItem.Opacity == 1,
                    "Focusing a history row leaves its content opaque and does not add an inner border.");
                Click(otherMemo);
                Check(AutomationProperties.GetItemStatus(Find<Button>(window, "打开备忘录：第二条记录")) == "已选中" &&
                    AutomationProperties.GetItemStatus(Find<Button>(window, "打开备忘录：第一条记录")) == "未选中",
                    "Clicking another history row moves the selection to that row only.");
                Click(Find<Button>(window, "打开备忘录：第一条记录"));
                var delete = Find<Button>(window, "删除备忘录：第一条记录");
                Check(delete.Width == taskDelete.Width && delete.Height == taskDelete.Height && delete.Style == taskDelete.Style &&
                    ((SolidColorBrush)delete.Foreground).Color == ((SolidColorBrush)taskDelete.Foreground).Color,
                    "Memo row deletion uses the same size, style and burgundy color as task deletion.");
                foreach (bool confirm in new[] { false, true })
                {
                    window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                        var dialog = Application.Current.Windows.OfType<DeskPrompt>().Single(item => item.IsVisible);
                        if (!confirm) dialog.Close();
                        else Click(Descendants<Button>(dialog).Single(button => button.Content as string == "删除备忘录"));
                    }));
                    Click(delete);
                    Check(store.Load().Memos.Any(memo => memo.Id == first.Id) != confirm,
                        "A memo is removed only when its row deletion is confirmed.");
                }
                Check(Find<SummaryEditor>(window, "备忘录正文").ReadMarkdown() == "还没有到自动保存时间",
                    "Removing the selected memo loads the remaining history record.");
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.UpdateLayout();
                body = Find<SummaryEditor>(window, "备忘录正文");
                var remainingDelete = Find<Button>(window, "删除备忘录：第二条记录");
                Check(body.ActualWidth >= 200 && body.ActualHeight >= 200 &&
                    remainingDelete.TranslatePoint(new Point(), window).X > body.TranslatePoint(new Point(body.ActualWidth, 0), window).X,
                    "At minimum width the editor and the history row action fit in adjacent columns.");

                Click(window.Element<Button>("SettingsNav"));
                string archive = Path.Combine(store.DataDirectory, "memo-import.md");
                MarkdownExport.Write(store, archive, MarkdownExport.Memos(new[] {
                    new Memo { Id = first.Id, Title = "导入备忘录样例", Text = "来自 Markdown", UpdatedUtc = DateTime.UtcNow }
                }));
                foreach (bool confirm in new[] { false, true })
                {
                    window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                        var dialog = Application.Current.Windows.Cast<Window>().Single(item => item.Title == "确认导入备忘录");
                        if (!confirm) dialog.Close();
                        else Click(Descendants<Button>(dialog).Single(button => button.Content as string == "确认导入"));
                    }));
                    window.ImportMemoFile(archive);
                    Check(store.Load().Memos.Any(memo => memo.Id == first.Id && memo.Text == "来自 Markdown") == confirm,
                        "The memo import preview commits the exported note only after confirmation.");
                }
                window.ImportMemoFile(archive);
                Check(store.Load().Memos.Count() == 2, "Importing the same memo again skips it without a confirmation dialog.");

                Click(window.Element<Button>("MemoNav"));
                Click(Find<Button>(window, "新建备忘录"));
                body = Find<SummaryEditor>(window, "备忘录正文");
                var sample = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 12, 56, 209, 255 }, 4);
                string imageFile = Path.Combine(store.DataDirectory, "memo-sample.png");
                File.WriteAllBytes(imageFile, Convert.FromBase64String(SummaryImageCodec.Encode(sample)));
                body.InsertImageFile(imageFile);
                frame = new DispatcherFrame();
                wait.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { wait.Stop(); }
                var memoImage = store.Load().Memos.Single(memo => memo.Images != null);
                Check(memoImage.Title == "" && memoImage.Text.Trim() == memoImage.Images.Single().Marker,
                    "An inserted image with no title or text autosaves as its own memo.");
                Click(window.Element<Button>("SettingsNav"));
                Click(window.Element<Button>("MemoNav"));
                body = Find<SummaryEditor>(window, "备忘录正文");
                var inline = body.Document.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines.OfType<InlineUIContainer>()).Single();
                var imageFrame = (Border)inline.Child;
                var reopenedImage = (BitmapSource)((Image)imageFrame.Child).Source;
                var pixels = new byte[4];
                new FormatConvertedBitmap(reopenedImage, PixelFormats.Bgra32, null, 0)
                    .CopyPixels(new Int32Rect(0, 0, 1, 1), pixels, 4, 0);
                Check(pixels.SequenceEqual(new byte[] { 12, 56, 209, 255 }), "A reopened memo renders the original image pixels.");
                ((MenuItem)imageFrame.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(window.SaveMemo() && store.Load().Memos.Single(memo => memo.Id == memoImage.Id).Images == null,
                    "Removing an image drops its memo attachment.");
                body.Undo();
                Check(window.SaveMemo() && store.Load().Memos.Single(memo => memo.Id == memoImage.Id).Images.Count == 1,
                    "Undo restores the memo attachment to local storage.");
            }
            finally { window.Close(); }
        }

        private static void CheckTaskDrops(StateStore store)
        {
            var parent = new WorkItem { Title = "拖动父事项", DueUtc = DateTime.Today.ToUniversalTime() };
            var child = new WorkItem { Title = "折叠的子事项", ParentId = parent.Id };
            var task = new WorkItem { Title = "拖动普通事项", DueUtc = parent.DueUtc.Value.AddHours(1) };
            var state = new WorkState();
            state.Tasks.AddRange(new[] { child, task, parent });
            store.Save(state);
            var window = new MainWindow(store, store.Load());
            window.Show();
            try
            {
                var rows = window.Element<ItemsControl>("TaskRows");
                Click(Find<Button>(rows, "折叠子事项：拖动父事项"));
                var dragSource = typeof(MainWindow).GetField("draggingTask", BindingFlags.Instance | BindingFlags.NonPublic);
                var dragEvent = typeof(DragEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point) }, null);
                Func<string, string, double, DragDropEffects> drop = (source, target, fraction) => {
                    window.UpdateLayout();
                    var row = Find<Border>(rows, "编辑事项：" + target);
                    dragSource.SetValue(window, window.State.FindTask(source));
                    try
                    {
                        var args = (DragEventArgs)dragEvent.Invoke(new object[] {
                            new DataObject("WorkDesk.PendingTask", source), DragDropKeyStates.None, DragDropEffects.Move,
                            row, new Point(row.ActualWidth / 2, row.ActualHeight * fraction)
                        });
                        args.RoutedEvent = DragDrop.DropEvent;
                        row.RaiseEvent(args);
                        return args.Effects;
                    }
                    finally { dragSource.SetValue(window, null); }
                };
                Check(drop(parent.Id, task.Title, 0.9) == DragDropEffects.Move &&
                    store.Load().FilterTasks(TaskFilter.Pending, DateTimeOffset.Now, useManualOrder: true).First().Id == task.Id &&
                    !Descendants<Border>(rows).Any(row => AutomationProperties.GetName(row) == "编辑事项：" + child.Title),
                    "Dropping a collapsed parent after another row moves the branch and keeps it collapsed.");
                var filters = window.Element<WrapPanel>("Filters").Children.Cast<Button>().ToArray();
                Click(filters[(int)TaskFilter.Today]);
                Check(drop(task.Id, parent.Title, 0.5) == DragDropEffects.Move && store.Load().FindTask(task.Id).ParentId == parent.Id,
                    "Dropping in the middle of a Today row creates a child.");
                Check(drop(task.Id, parent.Title, 0.1) == DragDropEffects.Move && store.Load().FindTask(task.Id).ParentId == null,
                    "Dropping a child at the upper edge makes it a regular task ahead of its former parent.");
            }
            finally { window.Close(); }
        }

        private static void CheckSubtasks(StateStore store)
        {
            var parent = new WorkItem { Title = "准备季度复盘", GroupName = "团队协作", DueUtc = DateTime.UtcNow };
            var child = new WorkItem { Title = "收集项目进展", ParentId = parent.Id, GroupName = parent.GroupName, DueUtc = DateTime.Today.ToUniversalTime() };
            var done = new WorkItem { Title = "整理关键指标", ParentId = parent.Id, GroupName = parent.GroupName, CompletedUtc = DateTime.UtcNow };
            foreach (WorkspaceStyle layout in Enum.GetValues(typeof(WorkspaceStyle)))
            {
                var state = new WorkState { Appearance = new AppearanceSettings { Layout = layout, GroupTaskRows = layout == WorkspaceStyle.Lines } };
                state.Tasks.AddRange(new[] { child, parent, done });
                store.Save(state);
                var window = new MainWindow(store, store.Load());
                window.Show();
                var rows = window.Element<ItemsControl>("TaskRows");
                var parentRow = Find<Border>(rows, "编辑事项：准备季度复盘");
                var childRow = Find<Border>(rows, "编辑事项：收集项目进展");
                var toggle = Find<Button>(parentRow, "折叠子事项：准备季度复盘");
                string expectedMetadata = layout == WorkspaceStyle.Lines ? "1/2 子事项" : "1/2 子事项 · 团队协作";
                var parentTitle = Descendants<TextBlock>(parentRow).Single(text => text.FontWeight == FontWeights.SemiBold &&
                    text.Inlines.OfType<Run>().Any(run => run.Text == parent.Title));
                Check(parentRow.TranslatePoint(new Point(), rows).Y < childRow.TranslatePoint(new Point(), rows).Y &&
                    parentTitle.Inlines.OfType<Run>().Any(run => run.Text == "  ·  " + expectedMetadata) &&
                    parentTitle.TextWrapping == TextWrapping.NoWrap &&
                    !Descendants<Button>(childRow).Any(button => AutomationProperties.GetName(button).StartsWith("新建子事项：")),
                    "Each layout displays progress alongside the parent title and offers no nesting action on its child.");
                var childTitle = Descendants<TextBlock>(childRow).Single(text => text.Inlines.OfType<Run>().Any(run => run.Text == child.Title));
                Check(childTitle.TranslatePoint(new Point(), rows).X > parentTitle.TranslatePoint(new Point(), rows).X,
                    "The child title has an indent in each layout.");
                var addButton = Find<Button>(parentRow, "新建子事项：准备季度复盘");
                var removeButton = Find<Button>(childRow, "删除事项：收集项目进展");
                Check(toggle.TranslatePoint(new Point(), rows).X < Find<CheckBox>(parentRow, "标记完成：准备季度复盘").TranslatePoint(new Point(), rows).X &&
                    new[] { toggle, addButton, removeButton }.All(button => {
                        var icon = Descendants<System.Windows.Shapes.Path>(button).Single();
                        var bounds = icon.RenderedGeometry.Bounds;
                        double center = icon.TranslatePoint(new Point(0, bounds.Top + bounds.Height / 2), button).Y;
                        return Math.Abs(center - button.ActualHeight / 2) <= 1;
                    }), "Every layout places the toggle first and centers the geometry of each icon vertically.");
                Click(toggle);
                Check(!Descendants<Border>(rows).Any(row => AutomationProperties.GetName(row) == "编辑事项：收集项目进展"),
                    "Collapsing the branch removes its child from the realized list.");
                var filters = window.Element<WrapPanel>("Filters").Children.Cast<Button>().ToArray();
                Check(parentRow.AllowDrop && childRow.AllowDrop, "Both parent and child rows accept drops in Pending.");
                Click(filters[(int)TaskFilter.Today]);
                Check(Find<Border>(rows, "编辑事项：准备季度复盘").AllowDrop && Find<Border>(rows, "编辑事项：收集项目进展").AllowDrop,
                    "Both parent and child rows accept drops in Today.");
                Click(filters[(int)TaskFilter.Overdue]);
                Check(Find<Border>(rows, "编辑事项：收集项目进展").Visibility == Visibility.Visible &&
                    !Find<Border>(rows, "编辑事项：收集项目进展").AllowDrop,
                    "A collapsed branch in Pending does not carry over into the Overdue filter.");
                Click(Find<Button>(rows, "折叠子事项：准备季度复盘"));
                Check(!Descendants<Border>(rows).Any(row => AutomationProperties.GetName(row) == "编辑事项：收集项目进展"),
                    "The current date filter has an independent, working collapse button.");
                Click(filters[(int)TaskFilter.Completed]);
                var completedRow = Find<Border>(rows, "编辑事项：整理关键指标");
                Check(!completedRow.AllowDrop &&
                    Descendants<TextBlock>(completedRow).Any(text => text.Inlines.OfType<Run>().Any(run => run.Text.Contains("所属父事项：准备季度复盘"))) &&
                    !Descendants<Border>(rows).Any(row => AutomationProperties.GetName(row) == "编辑事项：准备季度复盘"),
                    "A completed child displays its pending parent's name without adding that parent to completed results.");
                if (layout == WorkspaceStyle.Cards || layout == WorkspaceStyle.Original)
                {
                    window.Width = window.MinWidth;
                    window.UpdateLayout();
                    Check(Grid.GetRow(window.Element<StackPanel>("RightColumn")) == 1,
                        "At minimum width the side cards move below to make room for the inline task labels.");
                }
                if (layout == WorkspaceStyle.Lines)
                {
                    Click(filters[(int)TaskFilter.Pending]);
                    for (int runIndex = 0; runIndex < 2; runIndex++)
                    {
                        var clickRow = Find<Border>(rows, "编辑事项：准备季度复盘");
                        var clickTitle = Descendants<TextBlock>(clickRow).Single(text => text.Inlines.OfType<Run>().Any(run => run.Text == parent.Title));
                        var clickedInline = clickTitle.Inlines.OfType<Run>().ElementAt(runIndex);
                        bool opened = false;
                        window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                            var editor = Application.Current.Windows.OfType<TaskEditor>().SingleOrDefault(item => item.IsVisible);
                            opened = editor != null && editor.Title == "编辑事项";
                            if (editor != null) editor.Close();
                        }));
                        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                            RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = clickedInline
                        };
                        clickRow.RaiseEvent(click);
                        Check(ReferenceEquals(click.OriginalSource, clickedInline) && opened,
                            "Clicking parent title or progress text opens its editor without crashing.");
                    }
                }
                window.Close();
            }

            var desk = new MainWindow(store, store.Load());
            desk.Show();
            var pendingRows = desk.Element<ItemsControl>("TaskRows");
            var doneAt = desk.State.FindTask(done.Id).CompletedUtc;
            var parentCheck = Find<CheckBox>(pendingRows, "标记完成：准备季度复盘");
            DismissSubtaskPrompt(desk, delegate { parentCheck.IsChecked = true; });
            Check(parentCheck.IsChecked == false && !store.Load().FindTask(parent.Id).CompletedUtc.HasValue,
                "The parent checkbox reverts and an incomplete parent is not saved.");
            var rootRow = Find<Border>(pendingRows, "编辑事项：准备季度复盘");
            WithEditor(rootRow, editor => {
                Descendants<CheckBox>(editor).Single(box => Equals(box.Content, "记录为已完成")).IsChecked = true;
                DismissSubtaskPrompt(editor, delegate { Click(Descendants<Button>(editor).Single(button => Equals(button.Content, "保存事项"))); });
                Check(editor.IsVisible && !store.Load().FindTask(parent.Id).CompletedUtc.HasValue,
                    "The task editor enforces the same completion rule.");
            });
            var deskFilters = desk.Element<WrapPanel>("Filters").Children.Cast<Button>().ToArray();
            WithEditor(Find<Border>(pendingRows, "编辑事项：" + parent.Title), editor => {
                Descendants<CheckBox>(editor).Single(box => Equals(box.Content, "挂起事项")).IsChecked = true;
                Click(Descendants<Button>(editor).Single(button => Equals(button.Content, "保存事项")));
            });
            Check(desk.Element<TextBlock>("PendingCount").Text == "0" &&
                Descendants<TextBlock>(pendingRows).Any(label => label.Text.StartsWith("没有待办事项。")) &&
                store.Load().Tasks.Count(item => item.Suspended) == 2, "Suspending the parent removes unfinished tasks from Pending.");
            Click(deskFilters[(int)TaskFilter.Suspended]);
            var doneRow = Find<Border>(pendingRows, "编辑事项：" + done.Title);
            Check(pendingRows.Items.Count == 3 && AutomationProperties.GetItemStatus(doneRow) == "已完成",
                "A completed child appears under its suspended parent with its completed status.");
            Click(Find<Button>(pendingRows, "折叠子事项：" + parent.Title));
            Check(pendingRows.Items.Count == 1, "Collapsing a suspended parent hides both its suspended and completed children.");
            Click(Find<Button>(pendingRows, "展开子事项：" + parent.Title));
            Click(deskFilters[(int)TaskFilter.Completed]);
            var doneCheck = Find<CheckBox>(pendingRows, "恢复待办：" + done.Title);
            DismissSubtaskPrompt(desk, delegate { doneCheck.IsChecked = false; }, "请先将父事项恢复为待办");
            Check(doneCheck.IsChecked == true && store.Load().FindTask(done.Id).CompletedUtc == doneAt,
                "The completed child keeps its completion time and cannot return to Pending under a suspended parent.");
            Click(deskFilters[(int)TaskFilter.Suspended]);
            WithEditor(Find<Border>(pendingRows, "编辑事项：" + child.Title), editor => {
                var suspension = Descendants<CheckBox>(editor).Single(box => Equals(box.Content, "挂起事项"));
                Check(suspension.IsChecked == true && !suspension.IsEnabled, "A child stays suspended while its parent is suspended.");
            });
            foreach (var task in new[] { parent, child })
            {
                WithEditor(Find<Border>(pendingRows, "编辑事项：" + task.Title), editor => {
                    Descendants<CheckBox>(editor).Single(box => Equals(box.Content, "挂起事项")).IsChecked = false;
                    Click(Descendants<Button>(editor).Single(button => Equals(button.Content, "保存事项")));
                });
                if (task.Id == parent.Id)
                    Check(pendingRows.Items.Count == 1 && !Descendants<Border>(pendingRows).Any(
                        row => AutomationProperties.GetName(row) == "编辑事项：" + done.Title),
                        "Resuming the parent removes its completed child from the suspended view.");
            }
            Click(deskFilters[(int)TaskFilter.Pending]);
            Check(desk.Element<TextBlock>("PendingCount").Text == "2" && store.Load().FindTask(done.Id).CompletedUtc.HasValue,
                "Resuming restores the pending count and preserves an existing completion.");
            bool openedFromEditor = false;
            rootRow = Find<Border>(pendingRows, "编辑事项：准备季度复盘");
            WithEditor(rootRow, editor => {
                editor.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    var childEditor = Application.Current.Windows.OfType<TaskEditor>().SingleOrDefault(item => item.IsVisible);
                    if (childEditor == null) return;
                    openedFromEditor = childEditor.Title == "新建子事项";
                    childEditor.Close();
                }));
                Click(Descendants<Button>(editor).Single(button => Equals(button.Content, "新建子事项")));
            });
            Check(openedFromEditor && store.Load().Tasks.Count == 3, "The edit window hands off to the child editor after saving, and cancel adds no row.");
            rootRow = Find<Border>(pendingRows, "编辑事项：准备季度复盘");
            WithEditor(Find<Button>(rootRow, "新建子事项：准备季度复盘"), editor => {
                Check(editor.Title == "新建子事项" && Descendants<TextBlock>(editor).Any(text => text.Text == "所属父事项：准备季度复盘"),
                    "The row action opens the child editor with the parent context.");
                Find<TextBox>(editor, "事项标题").Text = "整理会议纪要";
                Click(Descendants<Button>(editor).Single(button => Equals(button.Content, "保存事项")));
            });
            var created = store.Load().Tasks.Single(item => item.Title == "整理会议纪要");
            Check(created.ParentId == parent.Id && created.GroupName == parent.GroupName,
                "Saving a child persists its parent and inherited group.");
            Find<CheckBox>(pendingRows, "标记完成：整理会议纪要").IsChecked = true;
            Find<CheckBox>(pendingRows, "标记完成：收集项目进展").IsChecked = true;
            Find<CheckBox>(pendingRows, "标记完成：准备季度复盘").IsChecked = true;
            Check(store.Load().FindTask(parent.Id).CompletedUtc.HasValue, "The parent can complete after every child completes.");
            Click((Button)desk.Element<WrapPanel>("Filters").Children[(int)TaskFilter.Completed]);
            var completedChildCheck = Find<CheckBox>(pendingRows, "恢复待办：整理关键指标");
            DismissSubtaskPrompt(desk, delegate { completedChildCheck.IsChecked = false; }, "请先将父事项恢复为待办");
            Check(completedChildCheck.IsChecked == true && store.Load().FindTask(done.Id).CompletedUtc.HasValue,
                "A child cannot be reopened under a completed parent.");
            foreach (bool confirm in new[] { false, true })
            {
                var delete = Find<Button>(pendingRows, "删除事项：准备季度复盘");
                bool prompted = false;
                desk.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    var prompt = Application.Current.Windows.OfType<DeskPrompt>().SingleOrDefault(item => item.Owner == desk);
                    if (prompt == null) return;
                    prompted = Descendants<TextBlock>(prompt).Any(text => text.Text.Contains("子事项会保留"));
                    if (confirm) Click(Descendants<Button>(prompt).Single(button => Equals(button.Content, "删除事项")));
                    else prompt.Close();
                }));
                Click(delete);
                var saved = store.Load();
                Check(prompted && (saved.FindTask(parent.Id) == null) == confirm && saved.FindTask(done.Id).ParentId == (confirm ? null : parent.Id),
                    "Deleting from a row confirms first and detaches children only after confirmation.");
            }
            desk.Close();
        }

        private static void DismissSubtaskPrompt(Window owner, Action open, string expected = "还有 1 项子事项未完成")
        {
            string title = null;
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var prompt = Application.Current.Windows.OfType<DeskPrompt>().SingleOrDefault(window => window.Owner == owner);
                if (prompt == null) return;
                title = prompt.Title;
                prompt.Close();
            }));
            open();
            Check(title == expected, "The completion prompt explains the blocked state change.");
        }

        private static void CheckTaskGroups(StateStore store)
        {
            var state = new WorkState { Appearance = new AppearanceSettings { Palette = ThemeColor.SoftMist, Layout = WorkspaceStyle.Lines } };
            state.Tasks.AddRange(new[] {
                new WorkItem { Title = "交付核对", GroupName = "项目交付", DueUtc = DateTime.Today.AddHours(-2).ToUniversalTime() },
                new WorkItem { Title = "客户对齐", GroupName = "项目交付", DueUtc = DateTime.Today.AddHours(23).ToUniversalTime() },
                new WorkItem { Title = "内部讨论", GroupName = "团队协作" },
                new WorkItem { Title = "整理旧截图" },
                new WorkItem { Title = "旧会议纪要", GroupName = "团队协作", Notes = "原归档详情", ArchivedUtc = DateTime.UtcNow }
            });
            store.Save(state);
            var window = new MainWindow(store, store.Load()) { Width = 1100 };
            window.Show();
            window.UpdateLayout();
            var rows = window.Element<ItemsControl>("TaskRows");
            string[] groupNames = { "分组：项目交付", "分组：团队协作", "分组：未分组" };
            Check(Descendants<Button>(rows).Select(AutomationProperties.GetName).Where(name => name.StartsWith("分组：")).SequenceEqual(groupNames),
                "Workspaces with groups use the grouped view by default and put ungrouped items last.");
            var delivery = Find<Button>(rows, groupNames[0]);
            Check(AutomationProperties.GetItemStatus(delivery) == "已展开，2 项" &&
                Descendants<Border>(rows).Where(row => AutomationProperties.GetName(row).StartsWith("编辑事项："))
                    .Take(2).Select(AutomationProperties.GetName).SequenceEqual(new[] { "编辑事项：交付核对", "编辑事项：客户对齐" }),
                "Group headings show a count and tasks maintain their normal order inside the group.");
            Click(delivery);
            window.RefreshDashboard();
            Check(AutomationProperties.GetItemStatus(Find<Button>(rows, groupNames[0])) == "已折叠，2 项" &&
                !Descendants<Border>(rows).Any(row => AutomationProperties.GetName(row) == "编辑事项：交付核对"),
                "Collapsing one group survives a dashboard refresh.");
            Click(window.Element<Button>("ToggleTaskGroups"));
            Check(Descendants<Button>(rows).All(button => AutomationProperties.GetItemStatus(button).StartsWith("已折叠")) &&
                (string)window.Element<Button>("ToggleTaskGroups").Content == "全部展开", "All displayed groups can be collapsed at once.");
            Click(window.Element<Button>("ToggleTaskGroups"));
            Click(window.Element<WrapPanel>("Filters").Children.OfType<Button>().Single(button => (string)button.Content == "今日到期"));
            Check(Descendants<Button>(rows).Count(button => AutomationProperties.GetName(button).StartsWith("分组：")) == 1 &&
                AutomationProperties.GetItemStatus(Find<Button>(rows, groupNames[0])) == "已展开，1 项",
                "Only groups with matching tasks appear and show counts for the current filter.");
            Click(window.Element<WrapPanel>("Filters").Children.OfType<Button>().First());
            Click(window.Element<Button>("FlatTasks"));
            Check(store.Load().Appearance.GroupTaskRows == false && rows.Items.Count == 4 &&
                Descendants<TextBlock>(rows).Any(text => text.Inlines.OfType<Run>().Any(run => run.Text == "  ·  项目交付")),
                "Flat view shows group labels inline and saves the view preference.");
            Click(window.Element<Button>("GroupedTasks"));

            WithEditor(window.Element<Button>("NewTask"), editor => {
                Click(Find<Button>(editor, "选择事项分组"));
                var search = Find<TextBox>(editor, "搜索或新建分组");
                search.Text = "团队";
                editor.UpdateLayout();
                Check(Find<Button>(editor, "分组选项：团队协作").IsVisible &&
                    !Descendants<Button>(editor).Any(button => AutomationProperties.GetName(button) == "分组选项：项目交付"),
                    "Searching the group picker filters existing options.");
                search.Text = "团队协作";
                Check(Find<Button>(editor, "临时新建分组").Visibility == Visibility.Collapsed,
                    "An exact group match does not offer a duplicate group.");
                search.Text = "新客户";
                Check((string)Find<Button>(editor, "临时新建分组").Content == "＋ 新建分组",
                    "The picker uses a short create-group action label.");
                search.Text = "团队协作";
                Click(Find<Button>(editor, "分组选项：团队协作"));
                Check(Find<TaskGroupPicker>(editor, "分组（选填）").GroupName == "团队协作", "Selecting a search result fills the group field.");
                Click(Find<Button>(editor, "选择事项分组"));
                search.Text = "取消的分组";
                Click(Find<Button>(editor, "临时新建分组"));
                editor.Close();
            });
            Check(!store.Load().TaskGroupNames().Contains("取消的分组"), "Closing a draft never creates its proposed group.");
            WithEditor(window.Element<Button>("NewTask"), editor => {
                Find<TextBox>(editor, "事项标题").Text = "准备客户演示";
                Click(Find<Button>(editor, "选择事项分组"));
                Find<TextBox>(editor, "搜索或新建分组").Text = "客户演示";
                Click(Find<Button>(editor, "临时新建分组"));
                Check(!window.State.TaskGroupNames().Contains("客户演示"), "Creating a draft group leaves live state untouched until save.");
                Click(Descendants<Button>(editor).Single(button => button.Content as string == "保存事项"));
            });
            window.UpdateLayout();
            Check(store.Load().Tasks.Single(task => task.Title == "准备客户演示").GroupName == "客户演示" &&
                Find<Button>(rows, "分组：客户演示").IsVisible, "Saving the task creates its group and immediately shows it in the workbench.");
            WithEditor(Find<Border>(rows, "编辑事项：准备客户演示"), editor => {
                Check(Find<TaskGroupPicker>(editor, "分组（选填）").GroupName == "客户演示", "Editing an existing task restores its group selection.");
                Click(Find<Button>(editor, "选择事项分组"));
                Click(Find<Button>(editor, "分组选项：未分组"));
                Click(Descendants<Button>(editor).Single(button => button.Content as string == "保存事项"));
            });
            var saved = store.Load();
            Check(saved.Tasks.Single(task => task.Title == "准备客户演示").GroupName == null &&
                saved.TaskGroupNames().Contains("客户演示") && saved.Appearance.GroupTaskRows == true,
                "Removing a task from a group leaves the group available and persists the grouped view.");
            var searchResult = TaskSearchResult.Find(store, saved, "项目交付", TaskSearchScope.CurrentAndArchive, null,
                System.Threading.CancellationToken.None);
            Check(searchResult.Hits.Count == 2, "Task search finds matching group names.");

            WithEditor(Find<Border>(rows, "编辑事项：内部讨论"), editor => {
                var picker = Find<TaskGroupPicker>(editor, "分组（选填）");
                Find<TextBox>(editor, "事项标题").Text = "尚未保存的标题";
                Click(Find<Button>(editor, "选择事项分组"));
                Check(!Descendants<Button>(editor).Any(button => AutomationProperties.GetName(button) == "删除分组：未分组"),
                    "Only existing groups offer removal in the picker.");
                var remove = Find<Button>(editor, "删除分组：团队协作");
                editor.UpdateLayout();
                var option = Find<Button>(editor, "分组选项：团队协作");
                var choice = (Border)((DockPanel)option.Parent).Parent;
                Check(Math.Abs(remove.TranslatePoint(new Point(0, remove.ActualHeight / 2), editor).Y -
                    option.TranslatePoint(new Point(0, option.ActualHeight / 2), editor).Y) < 1,
                    "The group delete button is vertically centered inside its option row.");
                Check(remove.TranslatePoint(new Point(remove.ActualWidth, 0), choice).X <= choice.ActualWidth &&
                    remove.Foreground is SolidColorBrush && ((SolidColorBrush)remove.Foreground).Color.R > 140,
                    "The red delete button sits inside the group option outline.");
                CheckTaskGroupDeletePrompt(editor, remove, false);
                Check(picker.GroupName == "团队协作" && store.Load().ArchivedTasks().Single().GroupName == "团队协作",
                    "Canceling the group prompt preserves the selected group and archived records.");
                CheckTaskGroupDeletePrompt(editor, remove, true);
                Check(picker.GroupName == null && Find<TextBox>(editor, "事项标题").Text == "尚未保存的标题" &&
                    !Descendants<Button>(editor).Any(button => AutomationProperties.GetName(button) == "分组选项：团队协作"),
                    "Confirming the picker deletion updates its selection and keeps the task draft open.");
            });
            var afterDelete = store.Load();
            var archived = afterDelete.ArchivedTasks().Single();
            Check(afterDelete.Tasks.Single(task => task.Title == "内部讨论").GroupName == null &&
                archived.GroupName == null && archived.ArchivedUtc.HasValue && archived.Notes == "原归档详情" &&
                !afterDelete.TaskGroupNames().Contains("团队协作") && saved.ArchivedTasks().Single().GroupName == "团队协作",
                "Deleting a group immediately ungroups active and archived items, preserves their content and leaves the old archive snapshot readable.");

            Click(window.Element<Button>("SettingsNav"));
            window.UpdateLayout();
            var groupedRemove = Find<Button>(window, "删除分组：项目交付");
            var groupedRow = (DockPanel)groupedRemove.Parent;
            var groupedItem = (Border)groupedRow.Parent;
            double groupedCenter = groupedItem.ActualHeight / 2;
            Check(groupedRow.Children.OfType<TextBlock>().All(label =>
                    Math.Abs(label.TranslatePoint(new Point(0, label.ActualHeight / 2), groupedItem).Y - groupedCenter) < 3) &&
                Math.Abs(groupedRemove.TranslatePoint(new Point(0, groupedRemove.ActualHeight / 2), groupedItem).Y - groupedCenter) < 3,
                "Settings group names, counts and delete buttons share the row's vertical center.");
            var nameBox = Find<TextBox>(window, "新分组名称");
            var addGroup = Descendants<Button>(window).Single(button => button.Content as string == "新增分组");
            nameBox.Text = "  Settings-Team  ";
            Click(addGroup);
            Check(store.Load().TaskGroupNames().Contains("Settings-Team"), "Settings can save a new empty group.");
            nameBox.Text = "settings-team";
            Click(addGroup);
            Check(store.Load().TaskGroupNames().Count(name => String.Equals(name, "Settings-Team", StringComparison.OrdinalIgnoreCase)) == 1 &&
                Descendants<TextBlock>(window).Any(label => label.Text == "已有同名分组。"),
                "Settings prevents duplicate group names regardless of case.");
            CheckTaskGroupDeletePrompt(window, Find<Button>(window, "删除分组：Settings-Team"), true);
            Check(!store.Load().TaskGroupNames().Contains("Settings-Team") &&
                !Descendants<Button>(window).Any(button => AutomationProperties.GetName(button) == "删除分组：Settings-Team"),
                "Settings can remove a saved empty group and refreshes its list.");
            window.Close();
            foreach (WorkspaceStyle style in Enum.GetValues(typeof(WorkspaceStyle)))
            {
                saved = store.Load();
                saved.Appearance.Layout = style;
                var reopened = new MainWindow(store, saved) { Width = 848 };
                reopened.Show();
                reopened.UpdateLayout();
                var card = reopened.Element<Border>("TaskCard");
                var mode = reopened.Element<Button>("ToggleTaskGroups");
                Check(mode.IsVisible && mode.TranslatePoint(new Point(mode.ActualWidth, 0), card).X <= card.ActualWidth &&
                    Find<Border>(reopened.Element<ItemsControl>("TaskRows"), "编辑事项：内部讨论").IsVisible,
                    "The grouped controls and task rows fit the narrow workbench in layout " + style + ".");
                reopened.Close();
            }
        }

        private static void CheckTaskGroupVisuals(StateStore store)
        {
            var state = new WorkState { Appearance = new AppearanceSettings { Palette = ThemeColor.SoftMist, Layout = WorkspaceStyle.Lines } };
            state.Tasks.Add(new WorkItem { Title = "交付核对", GroupName = "项目交付" });
            state.TaskGroups = new List<string> { "项目交付", "团队协作" };
            store.Save(state);
            var window = new MainWindow(store, store.Load());
            window.Show();
            window.UpdateLayout();
            WithEditor(window.Element<Button>("NewTask"), editor => {
                Click(Find<Button>(editor, "选择事项分组"));
                var option = Find<Button>(editor, "分组选项：项目交付");
                var remove = Find<Button>(editor, "删除分组：项目交付");
                editor.UpdateLayout();
                var outline = (Border)((DockPanel)option.Parent).Parent;
                Check(remove.TranslatePoint(new Point(remove.ActualWidth, 0), outline).X <= outline.ActualWidth &&
                    Math.Abs(remove.TranslatePoint(new Point(0, remove.ActualHeight / 2), outline).Y -
                        option.TranslatePoint(new Point(0, option.ActualHeight / 2), outline).Y) < 1,
                    "The delete button is centered inside the group option outline.");
                Check(remove.Foreground is SolidColorBrush && ((SolidColorBrush)remove.Foreground).Color == Color.FromRgb(0xB4, 0x3C, 0x4D),
                    "The group delete button uses red text.");
                Find<TextBox>(editor, "搜索或新建分组").Text = "客户演示";
                Check((string)Find<Button>(editor, "临时新建分组").Content == "＋ 新建分组",
                    "The create action has the requested label.");
            });
            Click(window.Element<Button>("SettingsNav"));
            var settingsRemove = Find<Button>(window, "删除分组：项目交付");
            var item = (Border)((DockPanel)settingsRemove.Parent).Parent;
            Check(Descendants<TextBlock>(item).Any(label => label.Text == "项目交付" && label.FontWeight == FontWeights.SemiBold) &&
                Descendants<TextBlock>(item).Any(label => label.Text == "1 项"),
                "Settings show a bold group name and its item count in a compact row.");
            window.Close();
        }

        private static void CheckTaskGroupDeletePrompt(Window owner, Button remove, bool confirm)
        {
            Exception failure = null;
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var prompt = Application.Current.Windows.OfType<DeskPrompt>().SingleOrDefault();
                try
                {
                    Check(prompt != null && prompt.Owner == owner &&
                        Descendants<TextBlock>(prompt).Any(block => block.Text.Contains("未分组") && block.Text.Contains("已归档")),
                        "Group deletion uses an owned confirmation explaining what happens to the items.");
                    var cancel = Descendants<Button>(prompt).Single(button => button.Content as string == "取消");
                    Check(cancel.IsDefault && cancel.IsCancel, "The group deletion confirmation defaults to cancel.");
                    Click(confirm ? Descendants<Button>(prompt).Single(button => button.Content as string == "删除分组") : cancel);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (prompt != null && prompt.IsVisible) prompt.Close(); }
            }));
            Click(remove);
            if (failure != null) throw new InvalidOperationException("Group deletion prompt check failed.", failure);
        }

        private static void CheckContentTransfer(StateStore store)
        {
            store.Save(new WorkState());
            var window = new MainWindow(store, store.Load());
            window.Show();
            Click(window.Element<Button>("SettingsNav"));
            var embedded = Find<CheckBox>(window, "Markdown 图片使用内嵌编码");
            Check(embedded.IsChecked == true, "Embedded Markdown images are enabled by default.");
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var prompt = Application.Current.Windows.OfType<DeskPrompt>().Single();
                try
                {
                    var text = String.Join(" ", Descendants<TextBlock>(prompt).Select(label => label.Text));
                    Check(text.Contains("1.33") && text.Contains("ZIP") && text.Contains("复制到剪贴板"),
                        "The question-mark help explains file size, ZIP, relative images and clipboard behavior.");
                }
                catch (Exception ex) { failure = ex; }
                finally { prompt.Close(); }
            }));
            Click(Find<Button>(window, "了解两种图片导出方式"));
            if (failure != null) throw failure;
            embedded.IsChecked = false;
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存导出设置"));
            Check(store.Load().Appearance.SeparateExportImages, "The independent-image export preference persists.");
            var taskState = new WorkState();
            taskState.Tasks.Add(new WorkItem { Title = "导入事项示例", Notes = "完整详情", Quadrant = TaskQuadrant.DoNow });
            string taskFile = Path.Combine(store.DataDirectory, "import-tasks.md");
            MarkdownExport.Write(store, taskFile, MarkdownExport.Plan(taskState, DateTimeOffset.Now));
            RespondToImport(window, taskFile, true, false);
            Check(window.State.Tasks.Count == 0 && store.Load().Tasks.Count == 0, "Canceling the import preview keeps state and disk unchanged.");
            RespondToImport(window, taskFile, true, true);
            Check(window.State.Tasks.Single().Title == "导入事项示例" && store.Load().Tasks.Single().Quadrant == TaskQuadrant.DoNow,
                "Confirming task import saves the complete candidate state.");
            window.ImportContentFile(taskFile, true);
            Check(store.Load().Tasks.Count == 1 && window.Element<TextBlock>("BannerMessage").Text.Contains("重复跳过 1"),
                "Importing an existing task reports the duplicate without changing it.");
            string reportFile = Path.Combine(store.DataDirectory, "import-summary.md");
            MarkdownExport.Write(store, reportFile, MarkdownExport.Summary(false, DateTime.Today, "导入的日报正文"));
            RespondToImport(window, reportFile, false, true);
            Check(store.Load().FindSummary(DateTime.Today, false).Text == "导入的日报正文", "Confirmed summary import persists its date and text.");
            window.ImportContentFile(reportFile, false);
            Check(store.Load().Summaries.Count == 1 && window.Element<TextBlock>("BannerMessage").Text.Contains("重复跳过 1"),
                "Importing an existing report preserves its saved content.");
            window.Close();
            var reopened = new MainWindow(store, store.Load());
            reopened.Show();
            Click(reopened.Element<Button>("SettingsNav"));
            Check(Find<CheckBox>(reopened, "Markdown 图片使用内嵌编码").IsChecked == false,
                "The image export preference survives reopening the application.");
            reopened.Close();
        }

        private static void RespondToImport(MainWindow window, string file, bool tasks, bool confirm)
        {
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var preview = Application.Current.Windows.OfType<Window>().Single(dialog => dialog.Title == (tasks ? "确认导入事项" : "确认导入工作总结"));
                try { Click(Descendants<Button>(preview).Single(button => button.Content as string == (confirm ? "确认导入" : "取消"))); }
                catch (Exception ex) { failure = ex; }
                finally { if (preview.IsVisible) preview.Close(); }
            }));
            window.ImportContentFile(file, tasks);
            if (failure != null) throw failure;
        }

        private static void CheckHorizontalScrollbar()
        {
            var scroll = new ScrollViewer {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new Border { Width = 1200, Height = 50 }
            };
            var window = new Window { Width = 360, Height = 180, Content = scroll };
            window.Show();
            window.UpdateLayout();
            var bar = (ScrollBar)scroll.Template.FindName("PART_HorizontalScrollBar", scroll);
            bar.ApplyTemplate();
            var track = (Track)bar.Template.FindName("PART_Track", bar);
            track.Thumb.ApplyTemplate();
            var grip = (Border)track.Thumb.Template.FindName("Grip", track.Thumb);
            Check(bar.ActualHeight == 14 && grip.Margin == new Thickness(2, 5, 2, 5) && !track.IsDirectionReversed,
                "Horizontal scrollbars use the matching thin grip and correct direction.");
            ((RoutedCommand)track.IncreaseRepeatButton.Command).Execute(null, track.IncreaseRepeatButton);
            window.UpdateLayout();
            double beforeDrag = scroll.HorizontalOffset;
            Check(beforeDrag > 0, "Clicking the horizontal track scrolls right.");
            track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            track.Thumb.RaiseEvent(new DragDeltaEventArgs(25, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            track.Thumb.RaiseEvent(new DragCompletedEventArgs(25, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
            Check(scroll.HorizontalOffset > beforeDrag, "Dragging the horizontal thumb scrolls right.");
            window.Close();
        }

        private static void CheckTaskDetails(StateStore store)
        {
            var state = new WorkState();
            state.Tasks.Add(new WorkItem { Title = "图文详情事项" });
            store.Save(state);
            var window = new MainWindow(store, store.Load());
            window.Show();
            var rows = window.Element<ItemsControl>("TaskRows");
            WithEditor((Border)DashboardView(rows, 0), editor => {
                var details = Find<SummaryEditor>(editor, "事项详情（选填）");
                SetBody(details, "详情第一行\n详情第二行");
                details.CaretPosition = details.Document.ContentEnd;
                editor.UpdateLayout();
                editor.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Clipboard.SetImage(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
                    new byte[] { 160, 80, 40, 255, 20, 50, 200, 255 }, 8));
                for (int attempt = 0; attempt < 5 && !details.ReadMarkdown().Contains("workdesk-image:"); attempt++)
                {
                    if (attempt > 0) System.Threading.Thread.Sleep(100);
                    Click(Descendants<Button>(editor).Single(button => button.Content as string == "粘贴图片"));
                }
                Check(details.ReadMarkdown().Contains("workdesk-image:"),
                    "Task details accept clipboard images. " + String.Join(" ", Descendants<TextBlock>(editor).Select(label => label.Text)));
                Click(Descendants<Button>(editor).Single(button => button.Content as string == "保存事项"));
            });
            var task = store.Load().Tasks.Single();
            var attachment = task.Images.Single();
            byte[] png = attachment.ReadPng();
            Check(attachment.FileId != null && File.Exists(attachment.ImagePath) &&
                !File.ReadAllText(store.FilePath).Contains(Convert.ToBase64String(png)),
                "Task images are saved as separate PNG files.");
            WithEditor((Border)DashboardView(rows, 0), editor => {
                var details = Find<SummaryEditor>(editor, "事项详情（选填）");
                var images = new List<SummaryImage>();
                Check(details.ReadMarkdown(images) == task.Notes && images.Single().ReadPng().SequenceEqual(png),
                    "Reopening task details preserves both multiline text and image pixels.");
                SetBody(details, "取消的修改");
            });
            Check(store.Load().Tasks.Single().Notes == task.Notes, "Canceling task detail edits preserves saved content.");
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            Click(window.Element<Button>("CopyPlan"));
            Check(ReadClipboardText().Contains("data:image/png;base64," + Convert.ToBase64String(png)) &&
                ReadClipboardText().Contains("详情第二行"), "Copy List embeds complete task details and images.");
            Descendants<CheckBox>(rows).Single().IsChecked = true;
            window.OpenSummary(DateTime.Today, false);
            var summary = Find<SummaryEditor>(window, "总结正文");
            var summaryImages = new List<SummaryImage>();
            Check(summary.ReadMarkdown(summaryImages).Contains("详情第一行") &&
                summaryImages.Single().ReadPng().SequenceEqual(png), "Daily autofill includes task detail text and images.");
            SetBody(summary, "");
            Click(Descendants<Button>(window).Single(button => button.Content as string == "填入今日完成"));
            summaryImages.Clear();
            Check(summary.ReadMarkdown(summaryImages).Contains("详情第二行") && summaryImages.Count == 1,
                "Manual daily fill also restores task images.");
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存总结"));
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            Click(Descendants<Button>(window).Single(button => button.Content as string == "复制 Markdown"));
            Check(ReadClipboardText().Contains("data:image/png;base64," + Convert.ToBase64String(png)),
                "Copied daily summaries embed images inherited from task details.");
            window.Close();
            state = store.Load();
            var markdown = MarkdownExport.Plan(state, DateTimeOffset.Now);
            var imagesForExport = MarkdownExport.TaskImages(state.Tasks).ToArray();
            var markdownFile = Path.Combine(store.DataDirectory, "task-details.md");
            var htmlFile = Path.Combine(store.DataDirectory, "task-details.html");
            var zipFile = Path.Combine(store.DataDirectory, "task-details.zip");
            MarkdownExport.WriteWithImages(store, markdownFile, markdown, imagesForExport);
            MarkdownExport.WriteWithImages(store, htmlFile, markdown, imagesForExport);
            MarkdownExport.WriteWithImages(store, zipFile, markdown, imagesForExport);
            Check(File.ReadAllText(markdownFile).Contains("data:image/png;base64," + Convert.ToBase64String(png)) &&
                File.ReadAllText(htmlFile).Contains("<img alt=\"截图\" src=\"data:image/png;base64,"),
                "Markdown and HTML list exports embed task images.");
            using (var file = File.OpenRead(zipFile))
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Read))
            {
                var image = zip.Entries.Single(entry => entry.FullName.EndsWith(".png"));
                using (var reader = new StreamReader(zip.Entries.Single(entry => entry.FullName.EndsWith(".md")).Open()))
                    Check(reader.ReadToEnd().Contains("./" + image.FullName),
                        "ZIP Markdown references the PNG in the same archive.");
                using (var input = image.Open())
                using (var output = new MemoryStream())
                {
                    input.CopyTo(output);
                    Check(output.ToArray().SequenceEqual(png), "ZIP list exports preserve task image pixels.");
                }
            }
            state.Tasks.Single().ArchivedUtc = DateTime.UtcNow;
            store.Save(state);
            state = store.Load();
            Check(state.ArchivedTasks().Single().Images.Single().ReadPng().SequenceEqual(png),
                "Archived tasks retain image attachments.");
            var backup = new StateStore(Path.Combine(store.DataDirectory, "task-image-backup"));
            Directory.CreateDirectory(backup.DataDirectory);
            store.BackUp(backup.FilePath, state);
            var restored = backup.Load();
            Check(restored.Tasks.Single().Images.Single().ReadPng().SequenceEqual(png) &&
                restored.FindSummary(DateTime.Today, false).Images.Single().ReadPng().SequenceEqual(png),
                "A standalone JSON backup restores images in both tasks and summaries.");
            backup.Save(restored);
            WorkState moved;
            var relocated = backup.Relocate(Path.Combine(store.DataDirectory, "task-image-relocated"), restored, out moved);
            var movedTask = moved.ArchivedTasks().Single();
            Check(movedTask.Images.Single().ImagePath.StartsWith(relocated.DataDirectory, StringComparison.OrdinalIgnoreCase) &&
                movedTask.Images.Single().ReadPng().SequenceEqual(png),
                "Data directory migration rebinds and verifies archived task image files.");
        }

        private static void CheckWorkspaceAppearance(StateStore store)
        {
            var state = new WorkState { Appearance = new AppearanceSettings { InterfaceSize = 20, EditorSize = 26 } };
            state.Tasks.Add(new WorkItem { Title = "核对工作台布局", Notes = "备注必须随布局保留", DueUtc = DateTime.UtcNow.AddHours(-1) });
            store.Save(state);
            var window = new MainWindow(store, store.Load()) { Width = 840 };
            var sidebar = window.Element<Border>("Sidebar");
            var card = window.Element<Border>("TaskCard");
            var rightCards = window.Element<StackPanel>("RightColumn").Children.Cast<Border>().ToArray();
            var nav = window.Element<WrapPanel>("NavigationItems");
            var actions = new[] { "OpenFocus", "TodaySummary", "OpenSettings" }.Select(window.Element<Button>).ToArray();
            var rows = window.Element<ItemsControl>("TaskRows");
            var taskList = window.TaskListScroll;
            var heading = window.Element<ContentControl>("TaskTableHeading");
            var create = window.Element<Button>("NewTask");
            window.Show();
            window.UpdateLayout();
            var realizedRow = DashboardView(rows, 0);
            double belowRow = realizedRow.TranslatePoint(new Point(0, realizedRow.ActualHeight), taskList).Y + 10;
            Check(belowRow < taskList.ViewportHeight &&
                VisualTreeHelper.HitTest(taskList, new Point(20, belowRow)) != null,
                "The blank area below task rows remains an interactive surface.");
            using (var host = new DesktopHost(Application.Current, window))
            {
                var trayMenu = (System.Windows.Forms.ContextMenuStrip)typeof(DesktopHost)
                    .GetField("menu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(host);
                Check(trayMenu.Font.Size >= 16 && trayMenu.Font.Bold && trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                    .All(item => item.Height >= 46 && System.Windows.Forms.TextRenderer.MeasureText(item.Text, trayMenu.Font).Width < item.Width - 50),
                    "The tray menu uses larger text and fits both labels in taller menu items.");
                Click(window.Element<Button>("SettingsNav"));
                var palettes = Find<ComboBox>(window, "配色");
                var layouts = Find<ComboBox>(window, "布局样式");
                var showNotes = Find<CheckBox>(window, "事项列表显示事项详情");
                var doubleClickCreate = Descendants<CheckBox>(window).Single(box => box.Content as string == "双击清单空白处新建事项");
                Check(showNotes.IsChecked == true, "Existing appearance settings show workbench notes by default.");
                Check(doubleClickCreate.IsChecked == true, "Double-clicking list whitespace creates a task by default.");
                var apply = Descendants<Button>(window).Single(button => button.Content as string == "应用外观");
                var colors = new[] { "#6040CB", "#2657BB", "#0B746F", "#34586C", "#986047", "#2E66A2", "#454B4F" };
                var canvases = new[] { "#F5F5FB", "#F3F7FC", "#F3F8F6", "#F4F9FB", "#FAF8F5", "#FAFCFE", "#FFFFFF" };
                Check(palettes.Items.Count == colors.Length && layouts.Items.Count == 5 &&
                    (string)palettes.Items[(int)ThemeColor.NeutralGray] == "中性雾灰",
                    "Settings offers seven palettes, including neutral gray, and five layouts.");
                var icons = new System.Collections.Generic.HashSet<string>();
                for (int palette = 0; palette < colors.Length; palette++)
                {
                    for (int layout = 0; layout < layouts.Items.Count; layout++)
                    {
                        Click(window.Element<Button>("SettingsNav"));
                        palettes = Find<ComboBox>(window, "配色");
                        layouts = Find<ComboBox>(window, "布局样式");
                        showNotes = Find<CheckBox>(window, "事项列表显示事项详情");
                        doubleClickCreate = Descendants<CheckBox>(window).Single(box => box.Content as string == "双击清单空白处新建事项");
                        apply = Descendants<Button>(window).Single(button => button.Content as string == "应用外观");
                        palettes.SelectedIndex = palette;
                        layouts.SelectedIndex = layout;
                        showNotes.IsChecked = layout % 2 == 1;
                        doubleClickCreate.IsChecked = layout % 2 == 0;
                        Click(apply);
                        Click(window.Element<Button>("DeskNav"));
                        window.UpdateLayout();
                        Check(Descendants<Button>(rows).Count() == 2 && ((Border)DashboardView(rows, 0)).Focusable &&
                            AutomationProperties.GetName(DashboardView(rows, 0)) == "编辑事项：核对工作台布局",
                            "Every workbench layout offers a focusable row with two separate actions.");
                        var taskLine = (Grid)((Border)DashboardView(rows, 0)).Child;
                        Check(taskLine.ColumnDefinitions.Count == 5 &&
                            taskLine.Children.Cast<UIElement>().Select(Grid.GetColumn).OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2, 3, 4 }) &&
                            Descendants<TextBlock>(taskLine).Single(label => label.Text == "核对工作台布局").TextWrapping == TextWrapping.NoWrap &&
                            Descendants<TextBlock>(taskLine).Single(label => label.Text.StartsWith("截止 ")).TextWrapping == TextWrapping.NoWrap,
                            "Every workbench layout keeps title, status and time in one row.");
                        if (layout == (int)WorkspaceStyle.Original || layout == (int)WorkspaceStyle.TopNav ||
                            layout == (int)WorkspaceStyle.Cards)
                            Check(((Border)DashboardView(rows, 0)).Background == StatusTone.Overdue.Card(new Thickness()).Background,
                                "Colored task cards remain in the original and top-navigation layouts and appear in the card layout.");
                        bool top = layout == (int)WorkspaceStyle.TopNav;
                        bool compact = layout == (int)WorkspaceStyle.Compact;
                        var saved = store.Load().Appearance;
                        var noteLabels = Descendants<TextBlock>(rows).Where(label => label.Text == "备注必须随布局保留").ToArray();
                        Check(saved.HideTaskNotes == (showNotes.IsChecked != true) &&
                            saved.DisableDoubleClickCreate == (doubleClickCreate.IsChecked != true) &&
                            noteLabels.Length == (showNotes.IsChecked == true ? 1 : 0) &&
                            noteLabels.All(label => label.TextWrapping == TextWrapping.NoWrap &&
                                label.TextTrimming == TextTrimming.CharacterEllipsis) &&
                            store.Load().Tasks.Single().Notes == "备注必须随布局保留",
                            "Every layout persists note visibility and displays enabled notes as one truncated line.");
                        Check(((SolidColorBrush)((Grid)window.Content).Background).Color ==
                            (Color)ColorConverter.ConvertFromString(canvases[palette]),
                            "The main window uses the expected canvas for each palette and layout.");
                        Check(rightCards.All(rightCard => rightCard.Background == AppearancePalette.Brush("Surface") &&
                            rightCard.BorderBrush == rightCards[0].BorderBrush && rightCard.BorderThickness == rightCards[0].BorderThickness &&
                            rightCard.CornerRadius == rightCards[0].CornerRadius && rightCard.Padding == rightCards[0].Padding) &&
                            actions.All(action => action.Style == actions[0].Style && action.HorizontalAlignment == actions[0].HorizontalAlignment),
                            "The three workbench cards and their actions match in every palette and layout.");
                        Check(nav.Children.IndexOf(window.Element<Button>("PlanningNav")) == 1 &&
                            nav.Children.IndexOf(window.Element<Button>("MemoNav")) == 2 &&
                            nav.Children.IndexOf(window.Element<Button>("SummaryNav")) == 3,
                            "Memos sits between Work Planning and Reports in each layout.");
                        Check((int)saved.Palette == palette && (int)saved.Layout == layout && saved.EditorSize == 26 &&
                            AppearancePalette.Brush("Accent").Color == (Color)ColorConverter.ConvertFromString(colors[palette]) &&
                            Grid.GetRow(sidebar) == (top ? 0 : 1) && (heading.Visibility == Visibility.Visible) == compact,
                            "All combined settings apply independently and persist.");
                        if (palette == (int)ThemeColor.SoftMist)
                        {
                            var bitmap = new FormatConvertedBitmap((BitmapSource)window.Icon, PixelFormats.Bgra32, null, 0);
                            int stride = bitmap.PixelWidth * 4;
                            var pixels = new byte[stride * bitmap.PixelHeight];
                            bitmap.CopyPixels(pixels, stride, 0);
                            icons.Add(Convert.ToBase64String(pixels));
                        }
                    }
                }
                Check(icons.Count == 5, "Each layout provides a different application icon with the same palette.");
                Check(Grid.GetRow(window.Element<StackPanel>("RightColumn")) == 1,
                    "At the minimum width the compact table gains the full list width and supporting cards move below.");
                Click(window.Element<Button>("SettingsNav"));
                Find<ComboBox>(window, "布局样式").SelectedIndex = (int)WorkspaceStyle.TopNav;
                Click(Descendants<Button>(window).Single(button => button.Content as string == "应用外观"));
                Click(window.Element<Button>("DeskNav"));
                window.UpdateLayout();
                Check(card.BorderThickness == new Thickness(1) && window.Element<Border>("FocusCard").BorderThickness == new Thickness(0) &&
                    window.Element<Border>("TodaySummaryCard").BorderThickness == new Thickness(0) &&
                    ((Border)DashboardView(rows, 0)).BorderThickness == new Thickness(0),
                    "The task area is outlined while the right cards and task rows have no outline.");
                Check(create.IsVisible && ReferenceEquals(create.Parent, window.Element<DockPanel>("PageHeader")) &&
                    window.Element<Button>("SearchTasks").IsVisible && window.Element<Button>("CopyPlan").IsVisible,
                    "The top navigation layout still exposes the task entry points.");
                Check(ReferenceEquals(window.Element<Button>("HelpButton").Parent, window.Element<DockPanel>("TopNavActions")) &&
                    window.Element<UniformGrid>("MetricDividers").Visibility == Visibility.Visible,
                    "The top bar contains Help and the shared metrics band has column dividers.");
                Check(AppearancePalette.Brush("Canvas").Color == Color.FromRgb(242, 243, 244) &&
                    AppearancePalette.Brush("Surface").Color == Color.FromRgb(252, 252, 252) &&
                    ((SolidColorBrush)window.Element<Border>("MetricsBand").Background).Color == Color.FromRgb(226, 229, 231),
                    "Neutral gray retains its dialog canvas, card surface, and metrics colors.");
                Check((SolidColorBrush)window.Element<Button>("DeskNav").Foreground == AppearancePalette.Brush("NavStrong") &&
                    AppearancePalette.Brush("NavStrong").Color != Colors.White, "The active item on light navigation uses dark text.");
                Click(window.Element<Button>("PlanningNav"));
                Check(window.Element<TextBlock>("PageTitle").Text == "工作规划" &&
                    Descendants<TextBlock>(window).Any(label => label.Text == "四象限"),
                    "The planning page retains both planning sections in top navigation.");
                Click(window.Element<Button>("SummaryNav"));
                Click(Descendants<Button>(window).Single(button => button.Content as string == "全屏"));
                Check(sidebar.Visibility == Visibility.Collapsed, "Full-screen summaries hide the top navigation.");
                Click(Descendants<Button>(window).Single(button => button.Content as string == "退出全屏"));
                Check(sidebar.Visibility == Visibility.Visible && Grid.GetRow(sidebar) == 0, "Leaving full screen restores the top navigation.");
            }
            window.Close();
            var reopened = new MainWindow(store, store.Load());
            reopened.Show();
            Check(reopened.State.Appearance.HideTaskNotes &&
                !Descendants<TextBlock>(reopened.Element<ItemsControl>("TaskRows")).Any(label => label.Text == "备注必须随布局保留"),
                "A reopened window preserves hidden notes.");
            Check(Grid.GetRow(reopened.Element<Border>("Sidebar")) == 0 && reopened.State.Appearance.Palette == ThemeColor.NeutralGray,
                "A fresh window starts with the saved layout and palette.");
            reopened.Close();
            CheckOutlineWorkbench(store);
        }

        private static void CheckOutlineWorkbench(StateStore store)
        {
            var state = new WorkState { Appearance = new AppearanceSettings { Palette = ThemeColor.SoftMist, Layout = WorkspaceStyle.Lines } };
            state.Tasks.Add(new WorkItem { Title = "核对交付清单", DueUtc = DateTime.UtcNow.AddHours(-1) });
            var window = new MainWindow(store, state) { Width = 1180 };
            window.Show();
            window.UpdateLayout();
            var header = window.Element<Border>("HeroCard");
            Check(header.IsVisible && window.Element<TextBlock>("HeroTitle").Text == "工作台" &&
                header.IsAncestorOf(window.Element<Button>("NewTask")) && !window.Element<DockPanel>("PageHeader").IsVisible,
                "The outline workbench has one title band with its new-task action.");
            var row = (Border)DashboardView(window.Element<ItemsControl>("TaskRows"), 0);
            var cells = (Grid)row.Child;
            var check = Descendants<CheckBox>(cells).Single();
            Check(row.BorderThickness == new Thickness(1) && cells.ColumnDefinitions[0].ActualWidth >= check.DesiredSize.Width &&
                cells.Children.Cast<UIElement>().Select(Grid.GetColumn).OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2, 3, 4 }),
                "The outlined row fits its checkbox and aligns title, status, deadline and row actions.");
            var search = window.Element<Border>("TaskSearchBox");
            var copy = window.Element<Button>("CopyPlan");
            var export = window.Element<Button>("ExportPlan");
            var tools = window.Element<WrapPanel>("TaskTools");
            var title = window.Element<TextBlock>("TaskListTitle");
            Check(Grid.GetRow(tools) == 0 && search.TranslatePoint(new Point(), title).X >= title.ActualWidth &&
                search.ActualWidth > copy.ActualWidth && search.ActualHeight == copy.ActualHeight && copy.ActualHeight == export.ActualHeight &&
                search.TranslatePoint(new Point(search.ActualWidth, 0), copy).X < 0 &&
                copy.TranslatePoint(new Point(copy.ActualWidth, 0), export).X < 0,
                "The wider search field and two equal-height actions fit beside the title with visible gaps.");
            var input = window.Element<TextBox>("TaskSearchInput");
            var hint = Descendants<TextBlock>(search).Single(t => t.Text == "搜索事项");
            Check(hint.IsVisible, "The empty search field has a visible hint.");
            input.Focus();
            input.Text = "交付";
            Check(!hint.IsVisible && search.BorderBrush == AppearancePalette.Brush("FocusLine"),
                "Focus outlines the whole field and typing removes its hint.");
            string submitted = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var dialog = Application.Current.Windows.OfType<TaskSearchDialog>().Single();
                try { submitted = Find<TextBox>(dialog, "事项搜索关键词").Text; }
                finally { dialog.Close(); }
            }));
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input), 0, Key.Enter) {
                RoutedEvent = Keyboard.KeyDownEvent
            });
            Check(submitted == "交付", "Enter opens the results for the typed keyword.");
            input.Clear();
            Check(hint.IsVisible, "Clearing a query restores the hint.");
            window.Width = window.MinWidth;
            window.UpdateLayout();
            Check(Grid.GetRow(window.Element<StackPanel>("RightColumn")) == 1 &&
                export.TranslatePoint(new Point(export.ActualWidth, 0), window.Element<Grid>("TaskToolbar")).X <=
                window.Element<Grid>("TaskToolbar").ActualWidth + 1, "Narrow windows keep the export action inside the task card.");
            window.Close();
        }

        private static void CheckTaskSearch(StateStore store)
        {
            var state = new WorkState();
            state.Tasks.Add(new WorkItem { Title = "项目核对", Notes = "当前搜索样例" });
            state.Tasks.Add(new WorkItem { Title = "旧版核对", Notes = "归档搜索样例", ArchivedUtc = DateTime.UtcNow });
            store.Save(state);
            var window = new MainWindow(store, store.Load()) { Width = 1180 };
            window.Show();
            window.UpdateLayout();
            var tools = window.Element<WrapPanel>("TaskTools");
            Check(Grid.GetRow(tools) == 0 && tools.Children.Cast<FrameworkElement>().Select(child => child.Name)
                .SequenceEqual(new[] { "TaskSearchBox", "CopyPlan", "ExportPlan" }), "The original workbench places search, copy and export together beside the heading.");
            window.Element<TextBox>("TaskSearchInput").Text = "搜索样例";
            bool exercised = false;
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var dialog = Application.Current.Windows.OfType<TaskSearchDialog>().Single();
                exercised = true;
                try
                {
                    Check(Find<TextBox>(dialog, "事项搜索关键词").Text == "搜索样例",
                        "The workbench search passes the typed query through to the results window.");
                    var scopes = Find<ComboBox>(dialog, "搜索范围").Items.Cast<string>().ToArray();
                    bool explainedScopes = false;
                    dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                        var prompt = Application.Current.Windows.OfType<DeskPrompt>().SingleOrDefault();
                        if (prompt == null) return;
                        try
                        {
                            explainedScopes = prompt.Owner == dialog && Descendants<TextBlock>(prompt)
                                .Any(block => scopes.All(label => block.Text.Contains(label)));
                        }
                        finally { prompt.Close(); }
                    }));
                    Click(Find<Button>(dialog, "搜索范围说明"));
                    Check(explainedScopes && Find<TextBox>(dialog, "事项搜索关键词").Text == "搜索样例",
                        "The search help explains every scope and preserves the typed query.");
                    var results = Find<ListBox>(dialog, "事项搜索结果");
                    var frame = new DispatcherFrame();
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                    timer.Tick += delegate { if (results.Items.Count != 0 || DateTime.UtcNow >= deadline) frame.Continue = false; };
                    timer.Start();
                    try { Dispatcher.PushFrame(frame); }
                    finally { timer.Stop(); }

                    var details = Find<TextBox>(dialog, "事项详情");
                    var edit = Descendants<Button>(dialog).Single(button => button.Content as string == "编辑当前事项");
                    Check(results.Items.Count == 2 && details.Text.Contains("当前搜索样例") && edit.IsEnabled,
                        "The workbench search opens, displays matching notes and can edit a current task.");
                    results.SelectedIndex = 1;
                    Check(details.IsReadOnly && details.Text.Contains("归档搜索样例") && !edit.IsEnabled,
                        "An archived search result shows its full notes and cannot be edited.");
                }
                catch (Exception ex) { failure = ex; }
                finally { dialog.Close(); }
            }));
            Click(window.Element<Button>("SearchTasks"));
            window.Close();
            if (failure != null) throw new InvalidOperationException("Task search dialog check failed.", failure);
            Check(exercised, "The workbench button opens the search dialog.");
        }

        private static void CheckTaskDeadlineDefaults(StateStore store)
        {
            var state = new WorkState();
            var date = new DateTime(2026, 11, 30);
            var oldDeadline = date.AddHours(12).AddMinutes(47);
            state.Tasks.Add(new WorkItem { Title = "保留原截止时间", DueUtc = oldDeadline.ToUniversalTime() });
            store.Save(state);
            var legacy = store.Load();
            Check(legacy.NextTaskDeadline(date.AddHours(17)) == date.AddHours(18) &&
                legacy.NextTaskDeadline(date.AddHours(18)) == date.AddDays(1).AddHours(18),
                "Old data defaults to 18:00 and uses the next day at the deadline.");

            var window = new MainWindow(store, legacy);
            window.Show();
            Click(window.Element<Button>("SettingsNav"));
            var input = Find<TextBox>(window, "默认截止时间（24 小时制）");
            var save = Descendants<Button>(window).Single(button => button.Content as string == "保存默认时间");
            Check(input.Text == "18:00", "Settings displays the effective default.");
            input.Text = "25:00";
            Click(save);
            Check(store.Load().DefaultTaskDeadlineMinute == 18 * 60, "Invalid settings do not change the saved default.");
            input.Text = "00:00";
            Click(save);
            window.Close();

            var persisted = store.Load();
            Check(persisted.DefaultTaskDeadlineMinute == 0, "Midnight is saved and can be loaded.");
            var reopened = new MainWindow(store, persisted);
            reopened.Show();
            WithEditor(Find<Border>(reopened.Element<ItemsControl>("TaskRows"), "编辑事项：保留原截止时间"), editor => {
                Check(Find<TextBox>(editor, "截止时间").Text == "12:47" &&
                    Find<DatePicker>(editor, "截止日期").SelectedDate == oldDeadline.Date,
                    "Editing an existing task preserves its saved deadline.");
            });
            var expected = persisted.NextTaskDeadline(DateTime.Now);
            WithEditor(reopened.Element<Button>("NewTask"), editor => {
                Check(Find<TextBox>(editor, "截止时间").Text == "00:00" &&
                    Find<DatePicker>(editor, "截止日期").SelectedDate == expected.Date,
                    "New tasks use the configured cutoff after reopening the application.");
                Find<TextBox>(editor, "事项标题").Text = "使用默认时间";
                Click(Descendants<Button>(editor).Single(button => button.Content as string == "保存事项"));
            });
            Check(store.Load().Tasks.Single(task => task.Title == "使用默认时间").DueUtc.Value.ToLocalTime() == expected,
                "Saving a new task persists the displayed default deadline.");
            reopened.Close();
        }

        private static void CheckHelpPage(StateStore store)
        {
            var window = new MainWindow(store, store.Load());
            window.Show();
            var saved = File.ReadAllText(store.FilePath);
            Click(window.Element<Button>("HelpButton"));
            var page = window.Element<ContentControl>("OtherPage");
            var headings = Descendants<TextBlock>(page).Select(block => block.Text).ToArray();
            Check(window.Element<TextBlock>("PageTitle").Text == "帮助" && headings.Contains("十个待办处理技巧") &&
                headings.Contains("研发工作常用的六种清单状态") && headings.Contains("每日回顾清单"),
                "The Help button opens the guide, including the review checklist as text.");
            Check(!Descendants<CheckBox>(page).Any() && !Descendants<Button>(page).Any(), "The help article is read-only.");
            window.UpdateLayout();
            Check(window.Element<ScrollViewer>("PageScroll").ScrollableHeight > 0, "The help article can be scrolled.");
            Click(window.Element<Button>("DeskNav"));
            Check(File.ReadAllText(store.FilePath) == saved, "Opening and leaving the help article does not write to user data.");
            window.Close();
        }

        private static void CheckDailySummaryPrefill(StateStore store, bool escapesOnly = false)
        {
            const string fillLabel = "填入今日完成";
            var today = DateTime.Today;
            var state = new WorkState { DailyClearedOn = WorkState.PeriodKey(today, false) };
            state.Tasks.Add(new WorkItem {
                Title = "当天完成 [评审] v1.8.1",
                Notes = @"ascend_direct_transport.cpp FusionPool---develop *原文* _原文_ C:\repo",
                CompletedUtc = today.AddHours(9).ToUniversalTime()
            });
            state.Tasks.Add(new WorkItem { Title = "昨天完成", CompletedUtc = today.AddDays(-1).AddHours(9).ToUniversalTime() });
            state.Tasks.Add(new WorkItem { Title = "当天截止但未完成", DueUtc = today.AddHours(16).ToUniversalTime() });
            var summaryParent = new WorkItem { Title = "稍后完成", CompletedUtc = today.AddHours(10).ToUniversalTime() };
            state.Tasks.Add(summaryParent);
            state.Tasks.Add(new WorkItem { Title = "已完成的子项", ParentId = summaryParent.Id, CompletedUtc = today.AddHours(8).ToUniversalTime() });
            var otherDay = today.AddDays(-2);
            state.SetSummary(otherDay, false, "保留这份日报", DateTime.UtcNow);
            store.Save(state);

            var window = new MainWindow(store, store.Load());
            window.Show();
            Check(window.OpenSummary(today.AddDays(-1), false) && Find<SummaryEditor>(window, "总结正文").ReadMarkdown() == "" &&
                !Descendants<Button>(window).Any(button => button.Content as string == fillLabel),
                "A past daily report stays blank and does not offer today's completed tasks.");
            Check(window.OpenSummary(today, true) && Find<SummaryEditor>(window, "总结正文").ReadMarkdown() == "" &&
                !Descendants<Button>(window).Any(button => button.Content as string == fillLabel),
                "A weekly report stays blank and does not offer today's completed tasks.");
            window.OpenSummary(today, false);
            var editor = Find<SummaryEditor>(window, "总结正文");
            const string todayChecklist = @"- [x] 当天完成 \[评审\] v1.8.1" + "\n" +
                @"  ascend_direct_transport.cpp FusionPool---develop \*原文\* \_原文\_ C:\\repo" +
                "\n- [x] 稍后完成\n  - [x] 已完成的子项";
            Check(editor.ReadMarkdown() == todayChecklist,
                "A legacy clear flag no longer blocks today's completions, which appear in order.");
            var taskLines = editor.Document.Blocks.OfType<Paragraph>().Take(2).ToArray();
            Check(String.Concat(taskLines[0].Inlines.OfType<Run>().Select(run => run.Text)) == "当天完成 [评审] v1.8.1" &&
                String.Concat(taskLines[1].Inlines.OfType<Run>().Select(run => run.Text)) ==
                @"  ascend_direct_transport.cpp FusionPool---develop *原文* _原文_ C:\repo",
                "Live summary fill displays the original punctuation without interpreting it as formatting.");
            var taskBox = (CheckBox)taskLines[0].Inlines.OfType<InlineUIContainer>().Single().Child;
            taskBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(editor.ReadMarkdown() == "- [ ]" + todayChecklist.Substring(5),
                "Editing a checklist marker retains the escaped punctuation in the Markdown.");
            Descendants<RadioButton>(window).Single(button => (string)button.Content == "MD 编辑状态").IsChecked = true;
            Check(editor.ReadMarkdown() == "- [ ]" + todayChecklist.Substring(5),
                "Source mode displays the saved Markdown escapes after a live edit.");
            Descendants<RadioButton>(window).Single(button => (string)button.Content == "实时状态").IsChecked = true;
            var nestedLine = editor.Document.Blocks.OfType<Paragraph>().Last();
            Check(nestedLine.Margin.Left > 0 && nestedLine.Inlines.OfType<InlineUIContainer>().Any(icon => icon.Child is CheckBox),
                "The live summary indents a checked child beneath its parent.");
            Check(window.HasUnsavedSummary && store.Load().FindSummary(today, false) == null, "Prefilled text is an unsaved draft.");
            if (escapesOnly)
            {
                window.Close();
                return;
            }

            SetBody(editor, "我写的总结");
            var fill = Descendants<Button>(window).Single(button => button.Content as string == fillLabel);
            Click(fill);
            Check(!fill.IsEnabled && window.OpenSummary(today, false) && editor.ReadMarkdown() == "我写的总结",
                "The manual fill button leaves handwritten text intact.");
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存总结"));
            window.OpenSummary(today, true);
            window.OpenSummary(today, false);
            editor = Find<SummaryEditor>(window, "总结正文");
            Check(editor.ReadMarkdown() == "我写的总结", "A saved report stays intact on reload.");

            SetBody(editor, "");
            var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 160, 80, 40, 255 }, 4);
            editor.InsertImage(pixel);
            var imageInline = editor.Document.Blocks.OfType<Paragraph>().SelectMany(block => block.Inlines.OfType<InlineUIContainer>()).Single();
            var imageFigure = (Border)imageInline.Child;
            imageFigure.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
            });
            Check(editor.Selection.Start.CompareTo(imageInline.ElementStart) <= 0 &&
                editor.Selection.End.CompareTo(imageInline.ElementEnd) >= 0,
                "Clicking an embedded image selects it for copying.");
            ((MenuItem)imageFigure.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(Clipboard.ContainsImage() && Clipboard.GetImage().PixelWidth == 1,
                "Copy image puts the original bitmap on the clipboard.");
            string imageOnly = editor.ReadMarkdown();
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存总结"));
            window.OpenSummary(today, true);
            window.OpenSummary(today, false);
            editor = Find<SummaryEditor>(window, "总结正文");
            fill = Descendants<Button>(window).Single(button => button.Content as string == fillLabel);
            Click(fill);
            Check(!fill.IsEnabled && SummaryImage.Reference.IsMatch(imageOnly) && editor.ReadMarkdown() == imageOnly,
                "A report containing only an image is not considered blank.");
            var savedButtons = Descendants<Button>(window).ToArray();
            var period = WorkState.PeriodKey(today, false);
            Check(savedButtons.Any(button => button.Content as string == period) &&
                savedButtons.Any(button => AutomationProperties.GetName(button) == "打开日报 " + period),
                "The saved report appears in both history and the calendar.");
            SetBody(editor, " \n ");
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存总结"));
            var cleared = store.Load();
            Check(!window.HasUnsavedSummary && cleared.FindSummary(today, false) == null &&
                cleared.Summaries.Count == 1 && cleared.FindSummary(otherDay, false).Text == "保留这份日报",
                "Saving a cleared editor removes only its report from the persisted export collection.");
            Check(!Descendants<Button>(window).Any(button => button.Content as string == period ||
                AutomationProperties.GetName(button) == "打开日报 " + period),
                "Saving the deletion refreshes the history and the highlighted calendar day.");
            window.Close();

            var reloaded = new MainWindow(store, store.Load());
            reloaded.Show();
            reloaded.OpenSummary(today, false);
            reloaded.UpdateLayout();
            editor = Find<SummaryEditor>(reloaded, "总结正文");
            Check(editor.ReadMarkdown() == "" && !reloaded.HasUnsavedSummary,
                "A cleared daily report stays blank after restart even when there are completed tasks today.");
            fill = Descendants<Button>(reloaded).Single(button => button.Content as string == fillLabel);
            SetBody(editor, " \n ");
            Check(fill.IsEnabled, "A whitespace-only daily report enables manual fill.");
            Click(fill);
            Check(!fill.IsEnabled && editor.ReadMarkdown() == todayChecklist &&
                reloaded.HasUnsavedSummary && store.Load().FindSummary(today, false) == null,
                "Manual fill restores all of today's completions in a checked, unsaved Markdown draft.");
            Check(editor.IsLive && Descendants<CheckBox>(editor).Any(box =>
                AutomationProperties.GetName(box) == "总结任务复选框" && box.IsChecked == true),
                "The live summary displays a checked box for a completed task.");
            Check(editor.Undo() && String.IsNullOrWhiteSpace(editor.ReadMarkdown()), "Undo restores the blank draft after manual fill.");
            Check(fill.IsEnabled, "Undoing manual fill makes the button available again.");
            SetBody(editor, "");
            reloaded.OpenSummary(today, true);
            var weekly = Find<SummaryEditor>(reloaded, "总结正文");
            SetBody(weekly, "本周要清除的记录");
            Click(Descendants<Button>(reloaded).Single(button => button.Content as string == "保存总结"));
            SetBody(weekly, "");
            RespondToSummaryDialog(reloaded, delegate { Click(reloaded.Element<Button>("DeskNav")); }, "保存并离开");
            Check(store.Load().FindSummary(today, true) == null &&
                reloaded.Element<TextBlock>("PageTitle").Text == "工作台", "Save and leave also clears a blank weekly report.");
            var rows = reloaded.Element<ItemsControl>("TaskRows");
            Find<CheckBox>(rows, "标记完成：当天截止但未完成").IsChecked = true;
            reloaded.OpenSummary(today, false);
            editor = Find<SummaryEditor>(reloaded, "总结正文");
            Check(editor.ReadMarkdown() == "- [x] 当天截止但未完成" &&
                reloaded.HasUnsavedSummary && store.Load().FindSummary(today, false) == null,
                "Completing another task after clearing prefills only that task as a new draft.");
            SetBody(editor, "");
            Click(Descendants<Button>(reloaded).Single(button => button.Content as string == fillLabel));
            Click(Descendants<Button>(reloaded).Single(button => button.Content as string == "保存总结"));
            Check(store.Load().FindSummary(today, false).Text == editor.ReadMarkdown() &&
                editor.ReadMarkdown().Split('\n').Length == 5 && !reloaded.HasUnsavedSummary,
                "Saving a manually filled daily report persists the checked Markdown.");
            reloaded.Close();
        }

        private static void CheckSummaryFormatting(StateStore store)
        {
            var date = DateTime.Today.AddDays(-5);
            var window = new MainWindow(store, store.Load());
            window.Width = 1680;
            window.Show();
            window.OpenSummary(date, false);
            window.UpdateLayout();
            var editor = Find<SummaryEditor>(window, "总结正文");
            var live = Descendants<RadioButton>(window).Single(button => (string)button.Content == "实时状态");
            var source = Descendants<RadioButton>(window).Single(button => (string)button.Content == "MD 编辑状态");
            Check(live.IsChecked == true && !editor.IsReadOnly, "Summaries open in editable live mode.");
            var colors = Find<ComboBox>(window, "编辑纸色");
            var bold = Find<Button>(window, "粗体");
            double toolCenter = bold.TranslatePoint(new Point(0, bold.ActualHeight / 2), window).Y;
            Check(new FrameworkElement[] { colors, live, source }.All(control =>
                Math.Abs(control.TranslatePoint(new Point(0, control.ActualHeight / 2), window).Y - toolCenter) < 1.1),
                "The summary controls share the vertical center of the toolbar row.");
            window.Width = 880;
            window.UpdateLayout();
            Check(Math.Abs(live.TranslatePoint(new Point(0, live.ActualHeight / 2), window).Y -
                source.TranslatePoint(new Point(0, source.ActualHeight / 2), window).Y) < 1.1,
                "The edit mode options stay aligned when the toolbar wraps.");
            window.Width = 1680;
            window.UpdateLayout();
            Click(bold);
            Check(SummaryToolActive(window, "粗体"), "Live bold highlights immediately at the typing position.");
            Click(bold);
            Check(!SummaryToolActive(window, "粗体"), "Toggling the live typing format again clears its highlight.");
            source.IsChecked = true;
            colors.SelectedIndex = 1;
            Check(!window.HasUnsavedSummary, "Changing the paper color does not edit the Markdown.");

            SetBody(editor, "需要核对");
            var run = editor.Document.Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();
            editor.Selection.Select(run.ContentStart, run.ContentEnd);
            Click(bold);
            Check(editor.ReadMarkdown() == "**需要核对**" && SummaryToolActive(window, "粗体"),
                "Markdown bold highlights the selected, newly formatted content.");
            Click(bold);
            Check(editor.ReadMarkdown() == "需要核对" && !SummaryToolActive(window, "粗体"),
                "Removing Markdown bold clears its highlight.");
            SetBody(editor, "");
            Click(bold);
            Check(SummaryToolActive(window, "粗体"), "Markdown bold highlights immediately at the typing position.");
            editor.CaretPosition.InsertTextInRun("这周重点");
            Check(editor.ReadMarkdown() == "**这周重点**", "Without a selection the toolbar puts the caret between the delimiters.");

            SetBody(editor, "第一项\n第二项");
            editor.SelectAll();
            var list = Find<Button>(window, "项目符号");
            Click(list);
            Check(editor.ReadMarkdown() == "- 第一项\n- 第二项" && SummaryToolActive(window, "项目符号"),
                "Markdown bullet formatting is highlighted across the selected logical lines.");
            editor.SelectAll();
            Click(list);
            Check(editor.ReadMarkdown() == "第一项\n第二项", "Reapplying the list removes both prefixes.");

            const string sample = "- **粗体** *斜体* <u>下划线</u> ~~删除线~~\n后续";
            SetBody(editor, sample);
            editor.CaretPosition = editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 160, 80, 40, 255 }, 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixel));
            var filename = Path.Combine(Path.GetDirectoryName(store.FilePath), "summary-format-test.png");
            using (var output = File.Create(filename)) encoder.Save(output);
            editor.InsertImageFile(filename);
            var attachments = new List<SummaryImage>();
            string markdown = editor.ReadMarkdown(attachments);
            Check(attachments.Count == 1 && markdown.StartsWith(sample), "A locally inserted image uses the existing Markdown attachment representation.");
            var finalLine = editor.Document.Blocks.OfType<Paragraph>().Last();
            editor.Selection.Select(finalLine.ContentStart, finalLine.ContentEnd);
            Click(bold);
            markdown = editor.ReadMarkdown();
            Check(markdown.EndsWith("**后续" + attachments[0].Marker + "**"), "Applying a style to text and an image preserves the attachment marker.");

            live.IsChecked = true;
            var inlines = editor.Document.Blocks.OfType<Paragraph>().First().Inlines;
            var spans = inlines.OfType<Span>().ToArray();
            Check(editor.IsLive && !editor.IsReadOnly && spans.Length == 4 && spans[0].FontWeight == FontWeights.Bold &&
                spans[1].FontStyle == FontStyles.Italic && spans[2].TextDecorations == TextDecorations.Underline &&
                spans[3].TextDecorations == TextDecorations.Strikethrough &&
                editor.Document.Blocks.OfType<Paragraph>().Last().Inlines.OfType<Span>().Single().Inlines.OfType<InlineUIContainer>().Count() == 1 &&
                ((TextBlock)inlines.OfType<InlineUIContainer>().First().Child).Text.StartsWith("•"),
                "Live mode renders inline styles, bullets and the inserted image.");
            var inlineToolbarNames = new[] { "粗体", "斜体", "下划线", "删除线" };
            for (int index = 0; index < spans.Length; index++)
            {
                var formattedText = spans[index].Inlines.OfType<Run>().Single();
                editor.CaretPosition = formattedText.ContentStart.GetPositionAtOffset(1);
                Check(SummaryToolActive(window, inlineToolbarNames[index]) && SummaryToolActive(window, "项目符号") &&
                    inlineToolbarNames.Where((name, position) => position != index).All(name => !SummaryToolActive(window, name)),
                    "The live toolbar follows each inline format and its list prefix as the caret moves. " +
                    inlineToolbarNames[index] + " " + editor.ActiveFormatting());
            }
            source.IsChecked = true;
            Check(editor.ReadMarkdown() == markdown, "Switching modes preserves the original Markdown source.");
            live.IsChecked = true;

            var last = editor.Document.Blocks.OfType<Paragraph>().Last();
            editor.CaretPosition = last.ContentEnd.InsertParagraphBreak();
            editor.Selection.Text = "现场编辑";
            Click(Find<Button>(window, "标题"));
            Check(editor.ReadMarkdown().Split('\n').Last().StartsWith("## ") && SummaryToolActive(window, "标题") &&
                editor.Document.Blocks.OfType<Paragraph>().Last().FontSize > editor.Document.FontSize,
                "Heading formatting updates the editable document and Markdown.");
            Click(Find<Button>(window, "编号列表"));
            Check(editor.ReadMarkdown().EndsWith("1. 现场编辑") && SummaryToolActive(window, "编号列表") && !SummaryToolActive(window, "标题"),
                "Switching a heading to numbering updates both line format highlights.");
            Click(Find<Button>(window, "任务清单"));
            var taskBox = Find<CheckBox>(editor, "总结任务复选框");
            Check(editor.ReadMarkdown().EndsWith("- [ ] 现场编辑") && taskBox.IsChecked == false &&
                SummaryToolActive(window, "任务清单") && !SummaryToolActive(window, "编号列表"),
                "Checklist highlights the task format before the task is checked.");
            taskBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(editor.ReadMarkdown().EndsWith("- [x] 现场编辑") && Find<CheckBox>(editor, "总结任务复选框").IsChecked == true,
                "Clicking the live checklist updates the Markdown task.");
            Check(editor.Undo() && editor.ReadMarkdown().EndsWith("- [ ] 现场编辑"), "Undo restores the unchecked task.");
            var taskText = editor.Document.Blocks.OfType<Paragraph>().Last().Inlines.OfType<Run>().Single();
            editor.Selection.Select(taskText.ContentStart, taskText.ContentEnd);
            Click(bold);
            Check(editor.ReadMarkdown().EndsWith("- [ ] **现场编辑**"), "The live bold button updates the selected text and Markdown.");
            editor.InsertSummaryLink("查看", "https://example.com/report(a)");
            Check(editor.ReadMarkdown().EndsWith("[查看](https://example.com/report%28a%29)") &&
                editor.Document.Blocks.OfType<Paragraph>().Last().Inlines.OfType<Hyperlink>().Any(),
                "Inserting a link renders its text and writes an escaped Markdown destination.");
            var link = editor.Document.Blocks.OfType<Paragraph>().Last().Inlines.OfType<Hyperlink>().Single();
            editor.CaretPosition = link.Inlines.OfType<Run>().First(runItem => runItem.Text.Length != 0).ContentStart.GetPositionAtOffset(1);
            Check(SummaryToolActive(window, "链接") && SummaryToolActive(window, "任务清单"),
                "Live link highlighting follows the caret without clearing the current line format.");
            markdown = editor.ReadMarkdown();
            source.IsChecked = true;
            Check(editor.ReadMarkdown() == markdown, "Live text, formatting, links and images are available in MD edit mode.");
            var sourceLink = editor.Document.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines.OfType<Run>())
                .First(item => item.Text.Contains("[查看]"));
            editor.CaretPosition = sourceLink.ContentStart.GetPositionAtOffset(sourceLink.Text.IndexOf("[查看]", StringComparison.Ordinal) + 2);
            Check(SummaryToolActive(window, "链接") && SummaryToolActive(window, "任务清单"),
                "Markdown mode highlights the link and line format at the caret.");
            live.IsChecked = true;
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存总结"));
            var saved = store.Load().FindSummary(date, false);
            Check(saved.Text == markdown && saved.Images.Single().ReadPng().SequenceEqual(attachments[0].ReadPng()),
                "Saving from live mode keeps the Markdown and attachment pixels.");
            window.OpenSummary(date, true);
            window.OpenSummary(date, false);
            Check(Find<SummaryEditor>(window, "总结正文").ReadMarkdown() == markdown &&
                Find<ComboBox>(window, "编辑纸色").SelectedIndex == 1, "Reopening the report preserves Markdown and the session paper color.");
            window.Close();
        }

        private static bool SummaryToolActive(MainWindow window, string label)
        {
            var button = Find<Button>(window, label);
            return AutomationProperties.GetItemStatus(button) == "已应用" &&
                Equals(button.Background, window.FindResource("AccentSoft")) &&
                Equals(button.Foreground, window.FindResource("AccentInk"));
        }

        private static void CheckDeletePrompt(MainWindow window, StateStore store, bool confirm)
        {
            var rows = window.Element<ItemsControl>("TaskRows");
            WithEditor(Find<Border>(rows, "编辑事项：临时事项"), editor => {
                Exception failure = null;
                editor.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    var prompt = Application.Current.Windows.OfType<DeskPrompt>().SingleOrDefault();
                    try
                    {
                        Check(prompt != null && prompt.Owner == editor && prompt.WindowStyle == WindowStyle.None &&
                            Descendants<TextBlock>(prompt).Any(block => block.Text.Contains("临时事项")),
                            "Deletion uses an owned, themed prompt naming the task.");
                        var cancel = Descendants<Button>(prompt).Single(button => button.Content as string == "取消");
                        Check(cancel.IsCancel && cancel.IsDefault && store.Load().Tasks.Count == 2, "Deletion defaults to cancel and waits for confirmation.");
                        Click(confirm ? Descendants<Button>(prompt).Single(button => button.Content as string == "删除事项") : cancel);
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { if (prompt != null && prompt.IsVisible) prompt.Close(); }
                }));
                Click(Descendants<Button>(editor).Single(button => button.Content as string == "删除事项"));
                if (failure != null) throw new InvalidOperationException("Delete prompt check failed.", failure);
                Check(editor.IsVisible != confirm, "Cancel leaves the editor open and confirming closes it.");
            });
        }

        private static void CheckDashboardVirtualization(StateStore store)
        {
            foreach (WorkspaceStyle layout in Enum.GetValues(typeof(WorkspaceStyle)))
            {
                var state = new WorkState { Appearance = new AppearanceSettings { Layout = layout, GroupTaskRows = false } };
                for (int i = 0; i < 1000; i++)
                    state.Tasks.Add(new WorkItem { Title = "长清单 " + i, GroupName = "试用分组", Notes = i % 2 == 0 ? "详情" : null });
                var window = new MainWindow(store, state) { ShowActivated = false };
                window.Show();
                var scroll = window.TaskListScroll;
                var rows = window.Element<ItemsControl>("TaskRows");
                window.UpdateLayout();
                Check(rows.Items.Count == 1000 && DashboardViews(rows).Count() < 100 && DashboardView(rows, 999) == null,
                    "A long flat dashboard realizes only a small part of the list in every layout.");
                scroll.ScrollToEnd();
                window.UpdateLayout();
                Check(AutomationProperties.GetName(DashboardView(rows, 999)) == "编辑事项：长清单 999" &&
                    DashboardView(rows, 0) == null && DashboardViews(rows).Count() < 100,
                    "The end of the list materializes on demand and the scrolled-out top rows are released.");
                Click(window.Element<Button>("GroupedTasks"));
                window.UpdateLayout();
                Check(rows.Items.Count == 1001 && DashboardViews(rows).Count() < 100 && DashboardView(rows, 1000) == null,
                    "An expanded group with a thousand tasks is virtualized at the row level.");
                Click(Find<Button>(rows, "分组：试用分组"));
                Check(rows.Items.Count == 1, "Collapsing a large group removes the rows from the displayed list.");
                window.Close();
            }
        }

        private static void CheckDashboardRefreshOnRestore(StateStore store)
        {
            var now = new DateTimeOffset(DateTime.Today.AddHours(12));
            var state = new WorkState();
            state.Tasks.Add(new WorkItem { Title = "即将到期的事项", DueUtc = now.UtcDateTime.AddHours(2), LeadMinutes = 30 });
            state.Tasks.Add(new WorkItem { Title = "今天完成的事项", CompletedUtc = now.UtcDateTime });
            var window = new MainWindow(store, state) { ShowActivated = false };
            window.Show();
            window.RefreshClock(now);
            var rows = window.Element<ItemsControl>("TaskRows");
            var firstRow = DashboardView(rows, 0);
            window.RefreshClock(now.AddMinutes(1));
            window.Hide();
            window.RefreshClock(now.AddMinutes(89));
            window.Show();
            window.RefreshClock(now.AddMinutes(89));
            Check(ReferenceEquals(DashboardView(rows, 0), firstRow), "An unchanged dashboard keeps its rows across clock ticks and a tray round trip.");
            window.RefreshClock(now.AddMinutes(90));
            Check(AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == StatusTone.Upcoming.Label,
                "The dashboard updates at the start of the reminder window.");
            window.Hide();
            window.RefreshClock(now.AddHours(2));
            Check(AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == StatusTone.Upcoming.Label,
                "A hidden dashboard keeps its existing rows even when a deadline passes.");
            window.Show();
            window.RefreshClock(now.AddHours(2));
            Check(AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == StatusTone.Overdue.Label &&
                window.Element<TextBlock>("OverdueCount").Text == "1", "Restoring after a deadline updates the row and counter.");
            window.RefreshClock(now.AddDays(1));
            Check(window.Element<TextBlock>("CompletedCount").Text == "0", "Dashboard refresh still rolls over the local date.");
            var next = window.State.Copy();
            next.Tasks.Add(new WorkItem { Title = "后台更新" });
            window.Hide();
            Check(window.Commit(next, true), "The sample background change saves while the dashboard is hidden.");
            window.RefreshTaskViews();
            Check(rows.Items.Count == 1, "A background save leaves hidden dashboard rows alone.");
            window.Show();
            window.RefreshClock(now.AddDays(1));
            Check(rows.Items.Count == 2, "Restoring the dashboard displays the saved background change.");
            window.Close();
        }

        private static void CheckOriginalImagePreview()
        {
            const int width = 1800;
            const int height = 1200;
            var pixels = new byte[width * height * 4];
            byte[] firstPixel = { 12, 56, 209, 255 };
            firstPixel.CopyTo(pixels, 0);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            var image = new SummaryImage { Id = Guid.NewGuid().ToString("N"), Png = SummaryImageCodec.Encode(bitmap) };
            var body = new WorkSummary { Text = image.Marker, Images = new List<SummaryImage> { image } };
            var clickCount = typeof(MouseButtonEventArgs).GetProperty("ClickCount").GetSetMethod(true);
            foreach (var editor in new[] {
                new SummaryEditor(body, message => { throw new InvalidOperationException(message); }),
                new SummaryEditor(body, message => { throw new InvalidOperationException(message); }, live: true),
                new SummaryEditor(body, message => { throw new InvalidOperationException(message); }, readOnly: true)
            })
            {
                var host = new Window { Content = editor, Width = 420, Height = 360, ShowActivated = false };
                host.Show();
                try
                {
                    var figure = (Border)editor.Document.Blocks.OfType<Paragraph>().SelectMany(block =>
                        block.Inlines.OfType<InlineUIContainer>()).Single().Child;
                    Check(((BitmapSource)((Image)figure.Child).Source).PixelWidth < width, "The inline image stays a thumbnail.");
                    Exception failure = null;
                    host.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                        var preview = Application.Current.Windows.OfType<Window>().SingleOrDefault(candidate => candidate.Owner == host);
                        try
                        {
                            Check(preview != null && preview.IsVisible, "Double-click opens an original image window owned by its editor.");
                            var picture = Find<Image>(preview, "原图");
                            var source = new FormatConvertedBitmap((BitmapSource)picture.Source, PixelFormats.Bgra32, null, 0);
                            var actualPixel = new byte[4];
                            source.CopyPixels(new Int32Rect(0, 0, 1, 1), actualPixel, 4, 0);
                            var dpi = VisualTreeHelper.GetDpi(preview);
                            var scroll = (ScrollViewer)preview.Content;
                            Check(source.PixelWidth == width && source.PixelHeight == height && actualPixel.SequenceEqual(firstPixel) &&
                                Math.Abs(picture.Width * dpi.DpiScaleX - width) < 1 && Math.Abs(picture.Height * dpi.DpiScaleY - height) < 1 &&
                                scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto,
                                "The viewer displays the full saved bitmap at native pixel size with two-axis scrolling.");
                            preview.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(preview), 0, Key.Escape) {
                                RoutedEvent = UIElement.PreviewKeyDownEvent
                            });
                            Check(!preview.IsVisible, "Escape closes the original image window.");
                        }
                        catch (Exception ex) { failure = ex; }
                        finally { if (preview != null && preview.IsVisible) preview.Close(); }
                    }));
                    var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                        RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
                    };
                    clickCount.Invoke(click, new object[] { 2 });
                    figure.RaiseEvent(click);
                    host.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    if (failure != null) throw new InvalidOperationException("Original image preview failed.", failure);
                    Check(editor.ReadMarkdown() == body.Text, "Opening the original image preserves the attachment and document.");
                }
                finally { host.Close(); }
            }
        }

        private static void CheckArchivePagination(StateStore store)
        {
            var archiveStore = new StateStore(Path.Combine(Path.GetDirectoryName(store.FilePath), "pagination"));
            var earlier = new DateTime(2026, 10, 15, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
            var recent = earlier.AddMonths(1);
            var state = new WorkState();
            for (int i = 1; i <= 101; i++)
                state.Tasks.Add(new WorkItem { Title = "近期归档 " + i, ArchivedUtc = recent.AddMinutes(-i) });
            for (int i = 1; i <= 55; i++)
                state.Tasks.Add(new WorkItem { Title = "早期归档 " + i, ArchivedUtc = earlier.AddMinutes(-i) });
            var archived = state.Tasks.Single(item => item.Title == "近期归档 101");
            var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 12, 56, 209, 255 }, 4);
            var picture = new SummaryImage { Id = Guid.NewGuid().ToString("N"), Png = SummaryImageCodec.Encode(pixel) };
            archived.Notes = "第一行详情\n第二行详情\n" + picture.Marker;
            archived.Images = new List<SummaryImage> { picture };
            archiveStore.Save(state);

            var window = new MainWindow(archiveStore, archiveStore.Load()) { ShowActivated = false };
            window.Show();
            try
            {
                Click(window.Element<Button>("ArchiveNav"));
                var page = window.Element<ContentControl>("OtherPage");
                var previous = Descendants<Button>(page).Single(button => Equals(button.Content, "上一页"));
                var next = Descendants<Button>(page).Single(button => Equals(button.Content, "下一页"));
                var size = Find<ComboBox>(page, "每页条数");
                Func<int> rowCount = () => Descendants<Button>(page).Count(button =>
                    AutomationProperties.GetName(button).StartsWith("恢复归档事项："));
                Func<string, bool> hasText = text => Descendants<TextBlock>(page).Any(label => label.Text == text);
                Check(rowCount() == 30 && !previous.IsEnabled && next.IsEnabled && hasText("第 1–30 条，共 101 条"),
                    "The archive realizes only the first 30 rows and reports the selected month's total.");
                var scroll = window.Element<ScrollViewer>("PageScroll");
                scroll.ScrollToEnd();
                window.UpdateLayout();
                Click(next);
                window.UpdateLayout();
                Check(rowCount() == 30 && previous.IsEnabled && hasText("第 31–60 条，共 101 条") && scroll.VerticalOffset == 0,
                    "Next shows the next 30 rows and returns the scroll position to the top.");
                Click(previous);
                Check(hasText("近期归档 1") && !hasText("近期归档 31"), "Previous returns to the newest archive records.");

                size.SelectedItem = 50;
                Check(rowCount() == 50 && hasText("第 1–50 条，共 101 条"), "Selecting 50 rebuilds the first page at the new size.");
                size.SelectedItem = 100;
                Click(next);
                Check(rowCount() == 1 && !next.IsEnabled && hasText("第 101 条，共 101 条"),
                    "Selecting 100 leaves the last record alone on a second page.");
                var archivedRow = Find<Border>(page, "查看归档事项：" + archived.Title);
                foreach (bool keyboard in new[] { false, true })
                {
                    Exception failure = null;
                    window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                        var detailWindow = Application.Current.Windows.OfType<Window>().SingleOrDefault(candidate =>
                            candidate.Owner == window && candidate.Title == "归档事项详情" && candidate.IsVisible);
                        try
                        {
                            Check(detailWindow != null, "Mouse and keyboard can open an archived row.");
                            var details = Find<SummaryEditor>(detailWindow, "事项详情");
                            var figure = (Border)details.Document.Blocks.OfType<Paragraph>().Single()
                                .Inlines.OfType<InlineUIContainer>().Single().Child;
                            var image = (Image)figure.Child;
                            var renderedPixel = new byte[4];
                            var bitmap = new FormatConvertedBitmap((BitmapSource)image.Source, PixelFormats.Bgra32, null, 0);
                            bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), renderedPixel, 4, 0);
                            Check(details.IsReadOnly && details.ReadMarkdown() == archived.Notes &&
                                renderedPixel.SequenceEqual(new byte[] { 12, 56, 209, 255 }) &&
                                figure.ContextMenu.Items.OfType<MenuItem>().Select(entry => entry.Header)
                                    .SequenceEqual(new[] { "复制图片", "查看原图" }),
                                "Archived details show the complete notes and original image content in a read-only window.");
                        }
                        catch (Exception ex) { failure = ex; }
                        finally { if (detailWindow != null) detailWindow.Close(); }
                    }));
                    if (keyboard)
                        archivedRow.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(archivedRow), 0, Key.Enter) {
                            RoutedEvent = UIElement.KeyDownEvent
                        });
                    else
                        archivedRow.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                            RoutedEvent = UIElement.MouseLeftButtonUpEvent
                        });
                    window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    if (failure != null) throw new InvalidOperationException("Archive detail check failed.", failure);
                }
                Check(rowCount() == 1 && archiveStore.Load().FindTask(archived.Id).ArchivedUtc.HasValue,
                    "Closing the detail window preserves the archive page and the archived record.");
                Click(Find<Button>(page, "恢复归档事项：近期归档 101"));
                Check(rowCount() == 100 && !previous.IsEnabled && !next.IsEnabled && hasText("第 1–100 条，共 100 条"),
                    "Restoring the only item on the last page returns to the previous valid page.");

                size.SelectedItem = 30;
                Click(next);
                var months = Find<ComboBox>(page, "归档月份");
                months.SelectedItem = months.Items[1];
                Check(rowCount() == 30 && !previous.IsEnabled && hasText("第 1–30 条，共 55 条") && hasText("早期归档 1"),
                    "Changing the month returns to its first page and preserves the chosen size.");
            }
            finally { window.Close(); }
        }

        private static void CheckTaskArchiving(StateStore store)
        {
            var now = DateTimeOffset.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            var state = new WorkState { Settings = new ReminderSettings { DailyEnabled = false, WeeklyEnabled = false, MonthlyEnabled = true } };
            var oldDone = new WorkItem { Title = "旧已完成", CompletedUtc = now.UtcDateTime.AddDays(-8) };
            var oldOverdue = new WorkItem { Title = "旧已逾期", DueUtc = now.UtcDateTime.AddDays(-31) };
            var recentOverdue = new WorkItem { Title = "近期逾期", DueUtc = now.UtcDateTime.AddDays(-29) };
            state.Tasks.AddRange(new[] { oldDone, oldOverdue, recentOverdue, new WorkItem { Title = "未设置截止" } });
            store.Save(state);
            var app = Application.Current;
            var window = new MainWindow(store, store.Load());
            using (var host = new DesktopHost(app, window))
            {
                window.Show();
                Click(window.Element<Button>("ArchiveNav"));
                var page = window.Element<ContentControl>("OtherPage");
                Check(window.Element<TextBlock>("PageTitle").Text == "事项归档" &&
                    Descendants<TextBlock>(page).Any(block => block.Text.StartsWith("暂无归档事项")), "The sidebar opens an unconfigured archive.");
                Click(Descendants<Button>(page).Single(button => button.Content as string == "归档设置"));
                var complete = Find<TextBox>(page, "完成后归档（天）");
                var overdue = Find<TextBox>(page, "逾期后归档（天）");
                var save = Descendants<Button>(page).Single(button => button.Content as string == "保存归档设置");
                Check(complete.Text == "0" && overdue.Text == "0", "Both archived settings start disabled.");
                complete.Text = "7";
                overdue.Text = "4000";
                Click(save);
                Check(store.Load().Archiving.CompletedDays == 0 && store.Load().Tasks.All(item => !item.ArchivedUtc.HasValue),
                    "An invalid threshold never changes settings or tasks.");
                overdue.Text = "30";
                Click(save);
                Check(store.Load().FilterTasks(TaskFilter.Archived, now).Count() == 2, "Saving archive rules immediately groups existing matching tasks.");
                Click(window.Element<Button>("DeskNav"));
                Check(window.Element<TextBlock>("PendingCount").Text == "2" && window.Element<TextBlock>("OverdueCount").Text == "1",
                    "The dashboard no longer counts archived tasks.");
                Click(window.Element<Button>("ArchiveNav"));
                Check(Descendants<TextBlock>(page).Any(block => block.Text.StartsWith("归档于 ")) &&
                    !Descendants<CheckBox>(page).Any(), "Archive rows show their dates and keep completion read-only.");
                Click(Find<Button>(page, "恢复归档事项：旧已完成"));
                Check(store.Load().Tasks.Single(item => item.Id == oldDone.Id).CompletedUtc == oldDone.CompletedUtc,
                    "Restoring from the archive preserves the original completion time.");
                window.Close();
                host.Tick(now.AddDays(2));
                var archived = store.Load().FilterTasks(TaskFilter.Archived, now).ToArray();
                Check(!window.IsVisible && archived.Length == 2 &&
                    !app.Windows.OfType<ReminderPopup>().Any(), "The hidden window archives aged tasks, keeps a restored task, and skips archived reminders.");
                window.ShowWorkspace();
                var archivedMonth = WorkState.ArchiveMonthKey(archived.Single(item => item.Id == recentOverdue.Id));
                Find<ComboBox>(page, "归档月份").SelectedItem = archivedMonth;
                Check(Find<Button>(page, "恢复归档事项：近期逾期") != null, "Background archiving updates the open archive page.");
                Click(window.Element<Button>("DeskNav"));
                Click(window.Element<Button>("CompletedShortcut"));
                Check(Find<Border>(window.Element<ItemsControl>("TaskRows"), "编辑事项：旧已完成") != null,
                    "A restored completed task appears in the completed list.");
            }
            window.Close();
        }

        private static void CheckSummariesAndReminders(StateStore store)
        {
            var settings = new ReminderSettings {
                DailyEnabled = true, DailyMinute = 0, WeeklyEnabled = true, WeeklyMinute = 0, WeeklyDay = DateTime.Today.DayOfWeek
            };
            var state = store.Load();
            state.Settings = settings;
            state.Tasks[0].SetSchedule(DateTime.UtcNow.AddMinutes(-1), 0);
            var yesterday = DateTime.Today.AddDays(-1);
            state.SetSummary(yesterday, false, "昨天已存的记录", DateTime.UtcNow);
            store.Save(state);
            var app = Application.Current;
            var window = new MainWindow(store, store.Load());
            app.MainWindow = window;
            using (var host = new DesktopHost(app, window))
            {
                window.Show();
                Check(window.Icon != null && ReferenceEquals(window.Element<Image>("BrandIcon").Source, window.Icon),
                    "The sidebar uses the packaged window icon.");
                host.Start();
                window.Close();
                Check(!window.IsVisible && app.Windows.OfType<MainWindow>().Contains(window), "Closing leaves the window running in the tray.");
                app.Dispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(delegate { }));
                var popup = app.Windows.OfType<ReminderPopup>().Single();
                Check(popup.IsVisible && popup.ShowActivated == false && popup.Topmost, "Reminders open a visible non-activating popup while the main window is hidden.");
                var labels = Descendants<TextBlock>(popup).ToArray();
                Check(labels.Any(label => label.Text == "事项已逾期" && label.Foreground == StatusTone.Overdue.Text) &&
                    labels.Any(label => label.Text == "日报提醒" && label.Foreground == StatusTone.Pending.Text) &&
                    labels.Any(label => label.Text == "周报提醒" && label.Foreground == StatusTone.Weekly.Text),
                    "Overdue, daily, and weekly reminders display different labeled tones.");
                var displayed = store.Load();
                Check(displayed.Tasks[0].ReminderShown && displayed.LastDailyReminder != null && displayed.LastWeeklyReminder != null,
                    "The independent reminder markers are saved before the popup.");
                Click(Descendants<Button>(popup).Single(b => (string)b.Content == "打开事项"));
                Check(window.IsVisible && window.Element<TextBlock>("PageTitle").Text == "工作台", "The deadline popup reopens the workbench.");
                Check(popup.IsVisible, "Opening the tasks keeps simultaneous report reminders available.");
                Click(Descendants<Button>(popup).Single(b => (string)b.Content == "写日报"));
                Check(window.Element<TextBlock>("PageTitle").Text == "工作总结" &&
                    Find<DatePicker>(window, "总结日期").SelectedDate == DateTime.Today, "The daily popup opens today's editor.");
                window.UpdateLayout();
                var daily = Find<SummaryEditor>(window, "总结正文");
                daily.Focus();
                CheckSummaryResize(window, daily);
                var plain = "    已完成核对\n\n- 待同步";
                SetBody(daily, plain);
                Check(daily.ReadMarkdown() == plain, "The inline editor preserves Markdown indentation and paragraphs.");
                var pixels = new byte[640 * 360 * 4];
                new Random(41).NextBytes(pixels);
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 0;
                var picture = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgra32, null, pixels, 640 * 4);
                daily.CaretPosition = daily.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                daily.InsertImage(picture);
                var images = new List<SummaryImage>();
                string withImage = daily.ReadMarkdown(images);
                Check(images.Count == 1 && withImage == plain + images[0].Marker && images[0].IsValid(), "Pasting inserts an actual image at the caret.");
                Check(daily.Undo() && daily.ReadMarkdown() == plain, "An inline image can be undone with the text editor's Undo.");
                daily.Redo();
                Check(daily.ReadMarkdown() == withImage, "Redo restores the inline image and its attachment.");
                Check(window.HasUnsavedSummary, "New summary content is tracked as a draft.");
                RespondToSummaryDialog(window, delegate { Click(window.Element<Button>("SettingsNav")); }, null);
                Check(window.HasUnsavedSummary && ReferenceEquals(daily, Find<SummaryEditor>(window, "总结正文")),
                    "Closing the custom unsaved dialog keeps the same draft and editor.");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "全屏"));
                window.UpdateLayout();
                Check(window.WindowState == WindowState.Maximized && window.WindowStyle == WindowStyle.None &&
                    window.Element<Border>("Sidebar").Visibility == Visibility.Collapsed && daily.ActualHeight > daily.MinHeight,
                    "Full-screen mode maximizes the window and expands the editor.");
                Check(ReferenceEquals(daily, Find<SummaryEditor>(window, "总结正文")) && daily.ReadMarkdown() == withImage,
                    "Full-screen mode retains the open draft and image.");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "退出全屏"));
                Check(window.WindowState == WindowState.Normal && window.WindowStyle != WindowStyle.None, "Leaving full screen restores the original window.");
                window.Close();
                window.ShowWorkspace();
                Check(daily.ReadMarkdown() == withImage && window.HasUnsavedSummary, "Hiding to the tray preserves the unsaved summary and its image.");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存总结"));
                var savedDaily = store.Load().FindSummary(DateTime.Today, false);
                Check(!window.HasUnsavedSummary && savedDaily.Text == withImage && savedDaily.Images[0].Png == images[0].Png,
                    "The saved daily summary retains its formatting and original image data.");
                using (var stream = new MemoryStream(savedDaily.Images[0].ReadPng()))
                {
                    var image = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                    var sample = new byte[4];
                    new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), sample, 4, 0);
                    Check(sample.Take(3).SequenceEqual(pixels.Take(3)) && sample[3] == 255, "New screenshots retain color and become visible when saved.");
                }
                Click(Descendants<Button>(window).Single(b => b.Content as string == "全屏"));
                Click(Descendants<Button>(window).Single(b => b.Content as string == WorkState.PeriodKey(yesterday, false)));
                Check(window.WindowStyle == WindowStyle.None && Find<SummaryEditor>(window, "总结正文").ReadMarkdown() == "昨天已存的记录",
                    "History remains available when making an old report full-screen.");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "退出全屏"));
                Click(Descendants<Button>(popup).Single(b => (string)b.Content == "写周报"));
                Check(!popup.IsVisible && Find<DatePicker>(window, "选择周内任一天").SelectedDate == DateTime.Today,
                    "The weekly popup opens the corresponding week after the daily reminder.");
                SetBody(Find<SummaryEditor>(window, "总结正文"), "本周完成核对和发布");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存总结"));
                var sunday = WorkState.WeekStart(DateTime.Today).AddDays(6);
                Check(window.OpenSummary(sunday, true) && Find<SummaryEditor>(window, "总结正文").ReadMarkdown() == "本周完成核对和发布",
                    "A different day of the same week opens the existing weekly summary.");
                window.OpenSummary(DateTime.Today, false);
                var reopened = Find<SummaryEditor>(window, "总结正文");
                var inline = reopened.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<InlineUIContainer>())
                    .Single(item => item.Tag is SummaryImage);
                Check(inline.Tag is SummaryImage && ((Border)inline.Child).Child is Image, "Reopening the report restores the image inside the editor.");
                var remove = ((Border)inline.Child).ContextMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "移除图片");
                remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(reopened.ReadMarkdown() == plain && window.HasUnsavedSummary, "The image menu removes just that image.");
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存总结"));
                Check(store.Load().FindSummary(DateTime.Today, false).Images == null, "Saving after removal drops the unused image from the report.");
                CheckExportDialog(window, store.Load().Summaries);
                SetBody(reopened, "仅用于测试的未保存文本");
                RespondToSummaryDialog(window, delegate { Click(window.Element<Button>("SettingsNav")); }, "不保存并离开");
                Check(store.Load().FindSummary(DateTime.Today, false).Text == plain && window.Element<TextBlock>("PageTitle").Text == "设置",
                    "Discard leaves the summary and keeps its saved version.");
                window.UpdateLayout();
                var weekday = Find<ComboBox>(window, "周报星期");
                var dropdown = (ToggleButton)weekday.Template.FindName("DropDownToggle", weekday);
                dropdown.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                app.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                Check(weekday.IsDropDownOpen && ((Popup)weekday.Template.FindName("PART_Popup", weekday)).IsOpen,
                    "The redesigned weekday field opens its list.");
                weekday.IsDropDownOpen = false;
                var dailyToggle = Descendants<CheckBox>(window).Single(box => box.Content as string == "显示日报并每天提醒");
                var weeklyToggle = Descendants<CheckBox>(window).Single(box => box.Content as string == "显示周报并提醒");
                var monthlyToggle = Descendants<CheckBox>(window).Single(box => box.Content as string == "显示月报并在每月最后一天提醒");
                var customToggle = Descendants<CheckBox>(window).Single(box => box.Content as string == "显示自定义周期总结并在周期末提醒");
                dailyToggle.IsChecked = weeklyToggle.IsChecked = monthlyToggle.IsChecked = customToggle.IsChecked = false;
                bool warned = false;
                window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    var prompt = Application.Current.Windows.OfType<DeskPrompt>().Single();
                    warned = prompt.Title == "需要保留工作总结周期";
                    prompt.Close();
                }));
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存工作总结设置"));
                Check(warned, "Turning off every report period opens a warning dialog.");
                Check(store.Load().Settings.DailyEnabled && store.Load().Settings.WeeklyEnabled,
                    "Saving cannot turn off every report period.");
                dailyToggle.IsChecked = weeklyToggle.IsChecked = true;
                Find<TextBox>(window, "日报时间（24 小时制）").Text = "25:00";
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存工作总结设置"));
                Check(store.Load().Settings.DailyMinute == 0, "Invalid reminder settings are not written.");
                Find<TextBox>(window, "日报时间（24 小时制）").Text = "17:30";
                Click(Descendants<Button>(window).Single(b => b.Content as string == "保存工作总结设置"));
                Check(store.Load().Settings.DailyMinute == 1050, "Edited reminder settings are saved.");
                host.Tick(DateTimeOffset.Now);
                Check(!app.Windows.OfType<ReminderPopup>().Any(), "The same task and summary reminders are not duplicated.");
                CheckTypography(window, store);
                var draftToSave = Find<SummaryEditor>(window, "总结正文");
                SetBody(draftToSave, "保存后离开");
                RespondToSummaryDialog(window, delegate { Click(window.Element<Button>("SettingsNav")); }, "保存并离开");
                Check(store.Load().FindSummary(DateTime.Today, false).Text == "保存后离开" &&
                    window.Element<TextBlock>("PageTitle").Text == "设置", "Save and leave commits the draft before opening the destination.");
            }
            window.Close();
        }

        private static void RespondToSummaryDialog(MainWindow window, Action open, string action)
        {
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var dialog = Application.Current.Windows.OfType<SummaryLeaveDialog>().SingleOrDefault();
                try
                {
                    Check(dialog != null && dialog.IsVisible && dialog.WindowStyle == WindowStyle.None &&
                        Descendants<Button>(dialog).Any(button => button.Content as string == "继续编辑" && button.IsCancel),
                        "Leaving an unsaved report opens the styled confirmation with a safe cancel action.");
                    if (action != null) Click(Descendants<Button>(dialog).Single(button => button.Content as string == action));
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog != null && dialog.IsVisible) dialog.Close(); }
            }));
            open();
            if (failure != null) throw new InvalidOperationException("Summary confirmation check failed.", failure);
        }

        private static void CheckTypography(MainWindow window, StateStore store)
        {
            var interfaceFont = Find<ComboBox>(window, "界面字体");
            var editorFont = Find<ComboBox>(window, "编辑框字体");
            var ui = interfaceFont.Items.Cast<string>().First(name => name == "Segoe UI");
            var text = editorFont.Items.Cast<string>().First(name => name == "Consolas");
            interfaceFont.SelectedItem = ui;
            editorFont.SelectedItem = text;
            Find<ComboBox>(window, "界面字号").SelectedItem = 18;
            Find<ComboBox>(window, "编辑框字号").SelectedItem = 26;
            Click(Descendants<Button>(window).Single(button => button.Content as string == "保存字体设置"));
            var saved = store.Load().Appearance;
            Check(saved.InterfaceFont == ui && saved.EditorFont == text && saved.InterfaceSize == 18 && saved.EditorSize == 26,
                "Font preferences from the settings page persist on disk independently.");
            Check(window.FontFamily.Source.StartsWith(ui + ",") && window.Element<TextBlock>("PageTitle").FontSize == 30,
                "The saved interface typography applies immediately to the existing window.");
            Click(window.Element<Button>("SummaryNav"));
            var editor = Find<SummaryEditor>(window, "总结正文");
            Check(editor.FontSize == 26 && editor.Document.FontSize == 26 && editor.Document.FontFamily.Source.StartsWith(text + ","),
                "The report editor and its document use their separate saved typography.");
        }

        private static void CheckTaskShortcutsAndScrolling(StateStore store)
        {
            var state = new WorkState();
            var now = DateTime.UtcNow;
            state.Tasks.Add(new WorkItem { Title = "逾期示例", DueUtc = now.AddDays(-1) });
            state.Tasks.Add(new WorkItem { Title = "完成示例", CompletedUtc = now, DueUtc = now.AddHours(-2) });
            for (int i = 0; i < 30; i++) state.Tasks.Add(new WorkItem { Title = "滚动检查 " + i });
            var yearStart = new DateTime(DateTime.Today.Year, 1, 1);
            for (int i = 0; i < 36; i++) state.SetSummary(yearStart.AddDays(i), false, "历史示例 " + i, now);
            state.SetSummary(DateTime.Today, false, "今日示例", now);
            var window = new MainWindow(store, state);
            window.Show();
            window.UpdateLayout();
            var page = window.Element<ScrollViewer>("PageScroll");
            var list = window.TaskListScroll;
            var rows = window.Element<ItemsControl>("TaskRows");
            var tabs = window.Element<WrapPanel>("Filters");
            var metrics = window.Element<Border>("MetricsBand");
            double metricsTop = metrics.TranslatePoint(new Point(), page).Y;
            Check(tabs.Children.Count == 6 && ((Button)tabs.Children[(int)TaskFilter.CompletedToday]).Content as string == "今日完成" &&
                ((Button)tabs.Children[(int)TaskFilter.Suspended]).Content as string == "已挂起",
                "The task list offers Today Completed and Suspended filters.");
            state.Tasks.Add(new WorkItem { Title = "昨天完成示例", CompletedUtc = DateTime.Today.AddTicks(-1).ToUniversalTime() });
            Click((Button)tabs.Children[(int)TaskFilter.CompletedToday]);
            Check(rows.Items.Count == 1 && AutomationProperties.GetItemStatus(tabs.Children[(int)TaskFilter.CompletedToday]) == "已选中",
                "Today Completed shows only tasks completed on the current local date.");
            Check(Descendants<TextBlock>(rows).Any(label => label.Text.StartsWith("完成于 ")) &&
                !Descendants<TextBlock>(rows).Any(label => label.Text.Contains("原定")),
                "Today Completed shows the actual completion time without the original deadline.");
            state.Tasks.RemoveAt(state.Tasks.Count - 1);
            Click(window.Element<Button>("CompletedShortcut"));
            window.UpdateLayout();
            Check(AutomationProperties.GetItemStatus(tabs.Children[(int)TaskFilter.Completed]) == "已选中" && rows.Items.Count == 1 &&
                AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == "已完成" && page.VerticalOffset == 0,
                "The Today Completed card selects the existing Completed filter without scrolling the page.");
            Check(!Descendants<TextBlock>(rows).Any(label => label.Text.Contains("原定")),
                "Completed list also hides the original deadline.");
            Click(window.Element<Button>("OverdueShortcut"));
            window.UpdateLayout();
            Check(AutomationProperties.GetItemStatus(tabs.Children[2]) == "已选中" && rows.Items.Count == 1 &&
                AutomationProperties.GetItemStatus(DashboardView(rows, 0)) == "已逾期" && page.VerticalOffset == 0,
                "The Overdue card selects the overdue task filter without scrolling the page.");
            Click(window.Element<Button>("PendingShortcut"));
            window.UpdateLayout();
            Check(AutomationProperties.GetItemStatus(tabs.Children[0]) == "已选中" && rows.Items.Count == 31 &&
                page.VerticalOffset == 0 && metrics.TranslatePoint(new Point(), page).Y == metricsTop && list.ScrollableHeight > 0,
                "The Pending card selects a scrollable list of pending tasks and leaves the metrics in place.");
            list.ScrollToEnd();
            window.UpdateLayout();
            Click(window.Element<Button>("PendingShortcut"));
            window.UpdateLayout();
            Check(list.VerticalOffset == 0 && page.VerticalOffset == 0,
                "The Pending card resets the task list scroll position alone.");
            for (int i = 0; i < 30; i++)
                state.Tasks.Add(new WorkItem { Title = "已完成滚动示例 " + i, CompletedUtc = now });
            var card = window.Element<Border>("TaskCard");
            page.ScrollToVerticalOffset(Math.Min(12, page.ScrollableHeight));
            window.UpdateLayout();
            double pageOffset = page.VerticalOffset;
            double cardTop = card.TranslatePoint(new Point(), page).Y;
            double viewportWidth = page.ViewportWidth;
            Click((Button)tabs.Children[(int)TaskFilter.Today]);
            window.UpdateLayout();
            Check(AutomationProperties.GetItemStatus(tabs.Children[(int)TaskFilter.Today]) == "已选中" &&
                page.VerticalOffset == pageOffset && card.TranslatePoint(new Point(), page).Y == cardTop,
                "The Due Today filter leaves the workbench in place.");
            foreach (int index in new[] { (int)TaskFilter.Completed, 2, (int)TaskFilter.Completed, 2 })
            {
                Click((Button)tabs.Children[index]);
                window.UpdateLayout();
                Check(rows.Items.Count == (index == (int)TaskFilter.Completed ? 31 : 1) && (list.ScrollableHeight > 0) == (index == (int)TaskFilter.Completed),
                    "Completed has an inner scrollbar, while the short overdue list does not need one.");
                Check(page.VerticalOffset == pageOffset && card.TranslatePoint(new Point(), page).Y == cardTop &&
                    page.ViewportWidth == viewportWidth, "Switching between long and short filters keeps the workbench in place.");
            }
            double normalHeight = window.Height;
            double normalListHeight = list.ActualHeight;
            window.Height = normalHeight + 200;
            window.UpdateLayout();
            var content = window.Element<StackPanel>("PageContent");
            double cardBottom = card.TranslatePoint(new Point(0, card.ActualHeight), content).Y + content.Margin.Top;
            Check(list.ActualHeight > normalListHeight + 150 &&
                Math.Abs(cardBottom + content.Margin.Bottom - page.ViewportHeight) <= 2,
                "A taller window expands the task list to the bottom of the available workspace.");
            window.Height = normalHeight;
            window.UpdateLayout();
            Check(Math.Abs(list.ActualHeight - normalListHeight) <= 2,
                "Shrinking the window restores the available task list height.");
            Click((Button)tabs.Children[0]);
            window.UpdateLayout();
            var scrollbar = (ScrollBar)list.Template.FindName("PART_VerticalScrollBar", list);
            scrollbar.ApplyTemplate();
            var track = (Track)scrollbar.Template.FindName("PART_Track", scrollbar);
            track.Thumb.ApplyTemplate();
            var grip = (Border)track.Thumb.Template.FindName("Grip", track.Thumb);
            Check(scrollbar.ActualWidth == 14 && grip.Margin == new Thickness(5, 2, 5, 2) &&
                grip.Background == AppearancePalette.Brush("Accent") &&
                VisualTreeHelper.GetChildrenCount(track) == 3,
                "Vertical scrollbars show a theme-colored thin grip without arrow buttons.");
            list.ScrollToTop();
            window.UpdateLayout();
            ((System.Windows.Input.RoutedCommand)track.IncreaseRepeatButton.Command).Execute(null, track.IncreaseRepeatButton);
            window.UpdateLayout();
            Check(list.VerticalOffset > 0, "Clicking the new scrollbar track still scrolls by a page.");
            double beforeDrag = list.VerticalOffset;
            track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            track.Thumb.RaiseEvent(new DragDeltaEventArgs(0, 25) { RoutedEvent = Thumb.DragDeltaEvent });
            track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 25, false) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
            Check(list.VerticalOffset > beforeDrag, "Dragging the new scrollbar thumb moves the task list.");
            list.ScrollToEnd();
            page.ScrollToTop();
            window.UpdateLayout();
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            list.RaiseEvent(wheel);
            window.UpdateLayout();
            Check(list.VerticalOffset > 0 && page.VerticalOffset > 0 && wheel.Handled,
                "At the end of an inner list, the mouse wheel continues scrolling the page.");
            Click(window.Element<Button>("SummaryNav"));
            Click(Find<Button>(window.Element<ContentControl>("OtherPage"), "按年查看记录"));
            window.UpdateLayout();
            var history = Descendants<ScrollViewer>(window.Element<ContentControl>("OtherPage")).Single();
            history.ScrollToEnd();
            window.UpdateLayout();
            Check(history.ScrollableHeight > 0 && history.VerticalOffset > 0, "A long report history scrolls independently of the editor.");
            Click(window.Element<Button>("SettingsNav"));
            page.ScrollToEnd();
            window.UpdateLayout();
            Check(page.ScrollableHeight > 0 && page.VerticalOffset > 0, "Settings cards can scroll to the bottom at the default window size.");
            window.Close();
        }

        private static void CheckSummaryResize(MainWindow window, SummaryEditor editor)
        {
            var initialSize = new Size(window.Width, window.Height);
            window.Width = 880;
            window.Height = 595;
            window.UpdateLayout();
            double narrowWidth = editor.ActualWidth;
            double shortHeight = editor.ActualHeight;
            window.Width = 1350;
            window.Height = 860;
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            window.UpdateLayout();
            Check(editor.ActualWidth > narrowWidth + 200 && editor.ActualHeight > shortHeight + 100,
                "Dragging a window larger expands the same report editor in both directions.");
            window.Width = initialSize.Width;
            window.Height = initialSize.Height;
            window.UpdateLayout();
            double normalHeight = editor.ActualHeight;
            window.WindowState = WindowState.Maximized;
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            window.UpdateLayout();
            Check(editor.ActualHeight > normalHeight && window.WindowStyle != WindowStyle.None &&
                window.Element<Border>("Sidebar").IsVisible, "Native maximizing also grows the editor and leaves the normal navigation accessible.");
            window.WindowState = WindowState.Normal;
        }

        private static void CheckExportDialog(MainWindow window, IEnumerable<WorkSummary> reports)
        {
            var fourth = new WorkSummary { Period = WorkState.PeriodKey(DateTime.Today.AddDays(-2), false) };
            var dialog = new SummaryExportDialog(window, reports.Concat(new[] { fourth }));
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                try
                {
                    var boxes = Descendants<CheckBox>(dialog).ToArray();
                    var export = Descendants<Button>(dialog).Single(button => button.Content as string == "导出所选总结");
                    Check(boxes.Length == 4 && !export.IsEnabled, "Export opens with all saved reports across both types unselected.");
                    Check(Descendants<ScrollViewer>(dialog).Single().ScrollableHeight == 0,
                        "Four reports fit above the export actions without scrolling.");
                    Click(Descendants<Button>(dialog).Single(button => button.Content as string == "全选"));
                    Check(boxes.All(box => box.IsChecked == true) && export.IsEnabled, "All saved reports can be selected.");
                    Click(Descendants<Button>(dialog).Single(button => button.Content as string == "清空勾选"));
                    Check(boxes.All(box => box.IsChecked == false) && !export.IsEnabled, "Clearing selection prevents an empty export.");
                    boxes[0].IsChecked = true;
                    boxes[3].IsChecked = true;
                    Click(export);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }));
            bool accepted = dialog.ShowDialog() == true;
            if (failure != null) throw new InvalidOperationException("Selected export dialog check failed.", failure);
            Check(accepted && dialog.SelectedReports.Length == 2 && dialog.SelectedReports.Any(report => report.Weekly),
                "The selected export dialog returns the two checked reports.");

            var many = Enumerable.Range(0, 40).Select(i => new WorkSummary { Period = WorkState.PeriodKey(DateTime.Today.AddDays(-i), false) });
            var longDialog = new SummaryExportDialog(window, many);
            try
            {
                longDialog.Show();
                longDialog.UpdateLayout();
                var list = Descendants<ScrollViewer>(longDialog).Single();
                list.ScrollToEnd();
                longDialog.UpdateLayout();
                Check(longDialog.ActualHeight <= longDialog.MaxHeight && list.VerticalOffset > 0 &&
                    Descendants<Button>(longDialog).Single(button => button.Content as string == "导出所选总结").IsVisible,
                    "Long export lists scroll inside the height limit while the export action stays visible.");
            }
            finally { longDialog.Close(); }
        }

        private static void CheckContentExportRange(MainWindow window)
        {
            var today = new DateTime(2026, 12, 4);
            var dialog = new ContentExportDialog(window, false, today);
            Exception failure = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                try
                {
                    Find<ComboBox>(dialog, "时间范围").SelectedIndex = 4;
                    Find<ComboBox>(dialog, "总结类型").SelectedIndex = 3;
                    var export = Descendants<Button>(dialog).Single(button => button.Content as string == "继续导出");
                    var start = Find<TextBox>(dialog, "开始日期（YYYY-MM-DD）");
                    start.Text = "2026-12-05";
                    Click(export);
                    Check(dialog.IsVisible, "An inverted custom range keeps the export form open.");
                    start.Text = "2026-12-01";
                    Click(export);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }));
            bool accepted = dialog.ShowDialog() == true;
            if (failure != null) throw new InvalidOperationException("Content export range check failed.", failure);
            var first = new DateTime(2026, 12, 1);
            Check(accepted && dialog.Kind == ReportKind.Monthly && dialog.Includes(first) && dialog.Includes(today) &&
                !dialog.Includes(first.AddDays(-1)) && !dialog.Includes(today.AddDays(1)) && !dialog.Includes(null) &&
                dialog.IncludesReport(new WorkSummary { Period = WorkState.PeriodKey(first, false) }),
                "A custom export includes both endpoints and skips tasks with unknown creation dates.");
        }

        private static void SetBody(SummaryEditor editor, string text)
        {
            new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text = text;
        }

        private static void CheckTaskEditorLayout(StateStore store)
        {
            var window = new MainWindow(store, store.Load());
            window.Show();
            try
            {
                WithEditor(window.Element<Button>("NewTask"), editor => {
                    editor.Height = editor.MinHeight;
                    editor.UpdateLayout();
                    var layout = (DockPanel)((Border)editor.Content).Child;
                    var scroll = layout.Children.OfType<ScrollViewer>().Single();
                    var title = Find<TextBox>(editor, "事项标题");
                    var save = Descendants<Button>(editor).Single(button => Equals(button.Content, "保存事项"));
                    var savePosition = save.TranslatePoint(new Point(), editor);
                    Check(scroll.ScrollableHeight > 0 &&
                        savePosition.Y >= scroll.TranslatePoint(new Point(0, scroll.ActualHeight), editor).Y &&
                        savePosition.Y + save.ActualHeight <= editor.ActualHeight,
                        "A short task editor scrolls its form and shows Save below it.");
                    scroll.ScrollToBottom();
                    editor.UpdateLayout();
                    Check(scroll.VerticalOffset > 0 && save.TranslatePoint(new Point(), editor) == savePosition,
                        "Scrolling the task form leaves Save in place.");

                    title.Text = "窗口缩放草稿";
                    var handle = new System.Windows.Interop.WindowInteropHelper(editor).Handle;
                    var workArea = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                    var dpi = VisualTreeHelper.GetDpi(editor);
                    editor.Top += (workArea.Bottom - editor.PointToScreen(new Point()).Y - 80) / dpi.DpiScaleY;
                    editor.Height = workArea.Height / dpi.DpiScaleY + 200;
                    SendMessage(handle, 0x007E, IntPtr.Zero, IntPtr.Zero); // WM_DISPLAYCHANGE
                    editor.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    editor.UpdateLayout();
                    var origin = editor.PointToScreen(new Point());
                    var end = editor.PointToScreen(new Point(editor.ActualWidth, editor.ActualHeight));
                    Check(origin.X >= workArea.Left - 1 && origin.Y >= workArea.Top - 1 &&
                        end.X <= workArea.Right + 1 && end.Y <= workArea.Bottom + 1 &&
                        editor.Height <= workArea.Height / dpi.DpiScaleY,
                        "The editor shrinks and moves inside the current work area after a display change.");
                    Check(title.Text == "窗口缩放草稿", "Fitting the editor to the screen preserves the draft.");
                });
            }
            finally { window.Close(); }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        private static void WithEditor(FrameworkElement button, Action<TaskEditor> steps)
        {
            Exception failure = null;
            button.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var editor = Application.Current.Windows.OfType<TaskEditor>().SingleOrDefault();
                try
                {
                    Check(editor != null && editor.IsVisible, "The task button opens a modal editor.");
                    steps(editor);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (editor != null && editor.IsVisible) editor.Close(); }
            }));
            if (button is Button) Click((Button)button);
            else button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            if (failure != null) throw new InvalidOperationException("Task editor check failed.", failure);
        }

        private static T Find<T>(DependencyObject root, string label) where T : DependencyObject
        {
            return Descendants<T>(root).Single(element => AutomationProperties.GetName(element) == label);
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            var rows = root as ItemsControl;
            var children = rows != null && rows.Name == "TaskRows"
                ? DashboardViews(rows)
                : LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>();
            foreach (var child in children)
            {
                var match = child as T;
                if (match != null) yield return match;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }

        private static IEnumerable<DependencyObject> DashboardViews(ItemsControl rows)
        {
            rows.UpdateLayout();
            return Enumerable.Range(0, rows.Items.Count).Select(index => RealizedDashboardView(rows, index)).Where(view => view != null);
        }

        private static FrameworkElement DashboardView(ItemsControl rows, int index)
        {
            rows.UpdateLayout();
            return RealizedDashboardView(rows, index);
        }

        private static FrameworkElement RealizedDashboardView(ItemsControl rows, int index)
        {
            var container = rows.ItemContainerGenerator.ContainerFromIndex(index) as ContentPresenter;
            if (container == null || VisualTreeHelper.GetChildrenCount(container) == 0) return null;
            return ((ContentPresenter)VisualTreeHelper.GetChild(container, 0)).Content as FrameworkElement;
        }

        private static string ReadClipboardText()
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return Clipboard.GetText(); }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    if (ex.ErrorCode != unchecked((int)0x800401D0) || attempt >= 4) throw;
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        private static void CheckFocusSettings(StateStore store)
        {
            var state = new WorkState();
            for (int i = 1; i <= 5; i++) state.Tasks.Add(new WorkItem { Title = "重点 " + i });
            state.Tasks[0].GroupName = "示例组";
            state.Tasks.Add(new WorkItem { Title = "已完成子事项", ParentId = state.Tasks[0].Id,
                GroupName = "示例组", CompletedUtc = DateTime.UtcNow });
            store.Save(state);
            var window = new MainWindow(store, store.Load());
            window.Show();
            Click(window.Element<Button>("SettingsNav"));
            var limitBox = Find<TextBox>(window, "今日重点最多数量");
            var save = Descendants<Button>(window).Single(button => button.Content as string == "保存今日重点设置");
            Check(limitBox.Text == "3", "Settings show the default focus limit of three.");
            limitBox.Text = "21";
            Click(save);
            Check(store.Load().FocusLimit == 3, "Settings reject a focus limit outside 1–20.");
            limitBox.Text = "4";
            Click(save);
            Check(store.Load().FocusLimit == 4, "Settings save a higher focus limit.");

            Click(window.Element<Button>("PlanningNav"));
            var page = window.Element<ContentControl>("OtherPage");
            for (int i = 0; i < 4; i++) Click(Descendants<Button>(page).First(button => button.Content as string == "加入今日重点"));
            Check(store.Load().FocusItems(DateTime.Today).Length == 4 &&
                Descendants<TextBlock>(page).Any(label => label.Text == "今日重点 · 4/4") &&
                !Descendants<Button>(page).First(button => button.Content as string == "加入今日重点").IsEnabled,
                "The planner uses the configured limit and blocks the next selection.");
            window.UpdateLayout();
            var focusCheck = Find<CheckBox>(((StackPanel)page.Content).Children[0], "标记完成：重点 1");
            var focusGrid = (Grid)focusCheck.Parent;
            var focusDetails = focusGrid.Children.OfType<StackPanel>().Single(child => Grid.GetColumn(child) == 1);
            var focusTitle = (TextBlock)focusDetails.Children[0];
            var focusBadge = focusGrid.Children.OfType<Border>().Single(child => Grid.GetColumn(child) == 2);
            var focusTime = focusGrid.Children.OfType<TextBlock>().Single(child => Grid.GetColumn(child) == 3);
            Check(focusTitle.Inlines.OfType<Run>().Any(run => run.Text.Contains("1/1 子事项") && run.Text.Contains("示例组")) &&
                Math.Abs(focusTitle.TranslatePoint(new Point(0, focusTitle.ActualHeight / 2), focusGrid).Y -
                    focusBadge.TranslatePoint(new Point(0, focusBadge.ActualHeight / 2), focusGrid).Y) < 8 &&
                Math.Abs(focusTime.TranslatePoint(new Point(0, focusTime.ActualHeight / 2), focusGrid).Y -
                    focusBadge.TranslatePoint(new Point(0, focusBadge.ActualHeight / 2), focusGrid).Y) < 8,
                "A focus task puts its title, subtask progress, group, status and time on one row.");
            WithEditor(window.Element<Button>("NewTask"), editor => {
                Check(!Find<CheckBox>(editor, "设为今日重点").IsEnabled,
                    "The task editor uses the configured focus limit.");
            });

            Click(window.Element<Button>("SettingsNav"));
            limitBox = Find<TextBox>(window, "今日重点最多数量");
            save = Descendants<Button>(window).Single(button => button.Content as string == "保存今日重点设置");
            limitBox.Text = "2";
            Click(save);
            Check(store.Load().FocusLimit == 4 && store.Load().FocusItems(DateTime.Today).Length == 4,
                "Lowering the limit below today's selections leaves the saved focus untouched.");
            Click(window.Element<Button>("PlanningNav"));
            Click(Find<Button>(page, "移出重点：重点 4"));
            Click(Find<Button>(page, "移出重点：重点 3"));
            Click(window.Element<Button>("SettingsNav"));
            limitBox = Find<TextBox>(window, "今日重点最多数量");
            save = Descendants<Button>(window).Single(button => button.Content as string == "保存今日重点设置");
            limitBox.Text = "2";
            Click(save);
            Check(store.Load().FocusLimit == 2 && store.Load().FocusItems(DateTime.Today).Length == 2,
                "A lower limit saves after excess focus items are removed.");
            window.Close();

            var reopened = new MainWindow(store, store.Load());
            reopened.Show();
            Click(reopened.Element<Button>("PlanningNav"));
            Check(Descendants<TextBlock>(reopened.Element<ContentControl>("OtherPage"))
                    .Any(label => label.Text == "今日重点 · 2/2"),
                "The configured focus limit remains visible after reopening.");
            reopened.Close();
        }

        private static void CheckPlanningAndCalendar(StateStore store)
        {
            var today = DateTime.Today;
            var first = new DateTime(today.Year, today.Month, 1);
            var other = first == today ? first.AddDays(1) : first;
            var anotherMonth = first.AddMonths(first.Month == 12 ? -1 : 1);
            var state = new WorkState { Appearance = new AppearanceSettings { Palette = ThemeColor.SkyBlue, Layout = WorkspaceStyle.TopNav } };
            foreach (var name in new[] { "整理发布记录", "补充验收清单", "评审反馈", "下周安排" })
                state.Tasks.Add(new WorkItem { Title = name, Notes = name == "整理发布记录" ? "规划中的详情" : "" });
            state.SetSummary(today, false, "今日记录", DateTime.UtcNow);
            state.SetSummary(other, false, "另一篇日报", DateTime.UtcNow);
            state.SetSummary(anotherMonth, false, "另一个月的日报", DateTime.UtcNow);
            state.SetSummary(today, true, "本周记录", DateTime.UtcNow);
            store.Save(state);

            var window = new MainWindow(store, store.Load());
            window.Show();
            Click(window.Element<Button>("OpenFocus"));
            var page = window.Element<ContentControl>("OtherPage");
            var picker = Find<ComboBox>(page, "选择待办事项");
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var selectedLabel = VisualText(picker).Single(label => label.Text == "整理发布记录");
            Check(picker.Items.Cast<string>().SequenceEqual(state.Tasks.Select(task => task.Title)) &&
                selectedLabel.TextTrimming == TextTrimming.CharacterEllipsis,
                "The picker displays task names in the collapsed field and in its options.");
            picker.IsDropDownOpen = true;
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var popup = (Popup)picker.Template.FindName("PART_Popup", picker);
            if (popup.Child != null) popup.Child.UpdateLayout();
            Check(popup.IsOpen && VisualText(popup.Child).Any(label => label.Text == "下周安排"),
                "The themed popup renders the actual task names.");
            picker.IsDropDownOpen = false;
            for (int i = 0; i < 3; i++) Click(Descendants<Button>(page).First(button => button.Content as string == "加入今日重点"));
            Check(Descendants<TextBlock>(page).Count(label => label.Text == "规划中的详情") == 2,
                "Focus and quadrant rows show task details when the appearance setting is enabled.");
            Check(store.Load().FocusItems(today).Select(item => item.Title).SequenceEqual(new[] { "整理发布记录", "补充验收清单", "评审反馈" }) &&
                !Descendants<Button>(page).First(button => button.Content as string == "加入今日重点").IsEnabled,
                "The planner saves three ordered focus tasks and disables the fourth selection.");
            WithEditor(window.Element<Button>("NewTask"), editor => {
                Check(!Find<CheckBox>(editor, "设为今日重点").IsEnabled,
                    "A new task cannot exceed the three-item focus limit.");
            });
            Check(Find<Button>(((StackPanel)page.Content).Children[0], "编辑事项：补充验收清单").Parent == Find<Button>(page, "移出重点：补充验收清单").Parent &&
                ((StackPanel)Find<Button>(page, "上移：补充验收清单").Parent).Orientation == Orientation.Horizontal,
                "Focus row actions share one horizontal group with Edit.");
            Click(Find<Button>(page, "上移：补充验收清单"));
            Check(store.Load().FocusItems(today).First().Title == "补充验收清单", "Focus order is saved when moved.");
            var completion = Find<CheckBox>(((StackPanel)page.Content).Children[0], "标记完成：补充验收清单");
            completion.ApplyTemplate();
            var mark = (UIElement)completion.Template.FindName("Check", completion);
            Check(completion.Focusable && completion.IsTabStop && mark.Visibility == Visibility.Collapsed,
                "The task checkbox has an unchecked appearance and remains keyboard-focusable.");
            completion.IsChecked = true;
            var completed = Find<CheckBox>(page, "恢复待办：补充验收清单");
            completed.ApplyTemplate();
            Check(((UIElement)completed.Template.FindName("Check", completed)).Visibility == Visibility.Visible &&
                store.Load().FocusItems(today).First().CompletedUtc.HasValue,
                "The custom checkmark reflects persisted completion and the focused task stays visible.");
            Click(Find<Button>(page, "移出重点：评审反馈"));
            Check(((StackPanel)page.Content).Children.Count == 2 &&
                !Descendants<Button>(page).Any(button => button.Content as string == "四象限" || button.Content as string == "今日重点"),
                "Planning shows focus above quadrants on one page without view tabs.");
            Check(Grid.GetColumn(Find<Button>(page, "重要且紧急")) > Grid.GetColumn(Find<Button>(page, "重要不紧急")) &&
                Grid.GetRow(Find<Button>(page, "重要且紧急")) < Grid.GetRow(Find<Button>(page, "紧急不重要")),
                "The matrix increases urgency to the right and importance upward.");
            var importance = Find<Grid>(page, "重要程度，向上越高");
            var urgency = Find<Grid>(page, "紧急程度，向右越高");
            Check(Grid.GetColumn(importance) == 1 && Grid.GetRow(urgency) == 2 &&
                importance.Children.OfType<System.Windows.Shapes.Path>().Single().Fill != null &&
                urgency.Children.OfType<System.Windows.Shapes.Path>().Single().Fill != null,
                "The two filled arrowheads sit on the center axes and their directions are accessible.");
            Check(Find<Button>(page, "编辑事项：下周安排").Parent == Find<ComboBox>(page, "分类：下周安排").Parent,
                "Quadrant assignment shares the task row with Edit.");
            var quadrantRow = (Grid)((StackPanel)Find<Button>(page, "编辑事项：下周安排").Parent).Parent;
            Check(quadrantRow.ColumnDefinitions.Count == 5 &&
                quadrantRow.Children.OfType<StackPanel>().Any(column => Grid.GetColumn(column) == 1 &&
                    Descendants<TextBlock>(column).Any(label => label.Text == "下周安排")) &&
                Grid.GetColumn((StackPanel)Find<ComboBox>(quadrantRow, "分类：下周安排").Parent) == 4,
                "Quadrant rows keep the title, status, time and actions on one line.");
            Find<ComboBox>(page, "分类：下周安排").SelectedIndex = (int)TaskQuadrant.Schedule;
            Click(Find<Button>(page, "重要不紧急"));
            Check(store.Load().Tasks.Single(item => item.Quadrant == TaskQuadrant.Schedule).Title == "下周安排" &&
                Descendants<ComboBox>(page).Count() == 2, "A task is moved and shown by its saved quadrant.");
            Click(Descendants<Button>(page).Last(button => button.Content as string == "加入今日重点"));
            Check(store.Load().FocusItems(today).Last().Title == "下周安排", "Quadrant results can become today's focus.");
            Click(window.Element<Button>("SettingsNav"));
            var showPlanningNotes = Find<CheckBox>(window, "事项列表显示事项详情");
            showPlanningNotes.IsChecked = false;
            Click(Descendants<Button>(window).Single(button => button.Content as string == "应用外观"));
            Click(window.Element<Button>("PlanningNav"));
            Check(store.Load().Appearance.HideTaskNotes &&
                !Descendants<TextBlock>(page).Any(label => label.Text == "规划中的详情"),
                "Disabling task details hides them in both focus and quadrant rows.");
            Click(window.Element<Button>("DeskNav"));
            Check(Descendants<TextBlock>(window.Element<StackPanel>("FocusPreview")).Any(label => label.Text.Contains("下周安排")) &&
                store.Load().FocusItems(today.AddDays(1)).Length == 0, "The workbench previews the current date focus only.");

            window.OpenSummary(today, false);
            var anotherKey = WorkState.PeriodKey(anotherMonth, false);
            Check(!Descendants<Button>(page).Any(button => button.Content as string == anotherKey),
                "Monthly history omits reports outside the displayed month.");
            Click(Find<Button>(page, "按年查看记录"));
            Check(Descendants<Button>(page).Any(button => button.Content as string == anotherKey),
                "Yearly history includes other months from the displayed year.");
            Click(Find<Button>(page, "下一年"));
            Check(!Descendants<Button>(page).Single(button => button.Content as string == "勾选导出").IsEnabled,
                "A displayed year without saved reports disables selected export.");
            Click(Find<Button>(page, "上一年"));
            Click(Find<Button>(page, "查看 " + today.Month + "月，已记录 2 篇"));
            var selectedExport = Descendants<Button>(page).Single(button => button.Content as string == "勾选导出");
            bool monthlySelection = false;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                var dialog = Application.Current.Windows.OfType<SummaryExportDialog>().SingleOrDefault();
                if (dialog == null) return;
                try
                {
                    var choices = Descendants<CheckBox>(dialog).Select(box => (WorkSummary)box.Tag).ToArray();
                    monthlySelection = choices.Length == 2 && choices.All(report => report.EffectiveKind == ReportKind.Daily && report.Period != anotherKey);
                }
                finally { dialog.Close(); }
            }));
            Click(selectedExport);
            Check(monthlySelection, "Selected export lists only the current report type and displayed month.");
            var key = WorkState.PeriodKey(other, false);
            var todayKey = WorkState.PeriodKey(today, false);
            var accent = AppearancePalette.Brush("Accent");
            var surface = AppearancePalette.Brush("Surface");
            var currentDay = Find<Button>(page, "打开日报 " + todayKey);
            var recordedDay = Find<Button>(page, "打开日报 " + key);
            var currentHistory = Descendants<Button>(page).Single(button => button.Content as string == todayKey);
            var recordedHistory = Descendants<Button>(page).Single(button => button.Content as string == key);
            Check(currentDay.Background == accent && currentHistory.Background == accent &&
                recordedDay.Background == surface && recordedHistory.Background == surface &&
                Descendants<System.Windows.Shapes.Ellipse>(recordedDay).Single().Visibility == Visibility.Visible &&
                Find<Button>(page, "按月查看记录").Background == accent,
                "The current report and calendar mode use the accent fill, while other saved dates have only a dot.");
            SetBody(Find<SummaryEditor>(page, "总结正文"), "我的未保存内容");
            RespondToSummaryDialog(window, delegate { Click(Find<Button>(page, "打开日报 " + key)); }, null);
            Check(Find<SummaryEditor>(page, "总结正文").ReadMarkdown() == "我的未保存内容", "Canceling a calendar jump preserves a draft.");
            RespondToSummaryDialog(window, delegate { Click(Find<Button>(page, "打开日报 " + key)); }, "不保存并离开");
            Check(Find<SummaryEditor>(page, "总结正文").ReadMarkdown() == "另一篇日报", "A highlighted calendar day opens its saved daily report.");
            Check(Find<Button>(page, "打开日报 " + key).Background == accent && Find<Button>(page, "打开日报 " + todayKey).Background == surface,
                "The selected fill follows the report when switching dates.");
            var blank = first.AddDays(2) == today ? first.AddDays(3) : first.AddDays(2);
            window.OpenSummary(blank, false);
            var blankCell = Find<Border>(page, WorkState.PeriodKey(blank, false));
            Check(blankCell.Background == accent && Descendants<System.Windows.Shapes.Ellipse>(blankCell).Single().Visibility == Visibility.Hidden,
                "A blank report date is still selected without implying that a report was saved.");
            window.OpenSummary(WorkState.WeekStart(today), true);
            Check(Find<Button>(page, "打开周报 " + WorkState.PeriodKey(today, true)) != null &&
                !Descendants<Button>(page).Any(button => AutomationProperties.GetName(button).StartsWith("打开日报 ")),
                "Weekly calendars highlight saved reports at their Monday dates only.");
            Click(window.Element<Button>("SettingsNav"));
            Check(Descendants<Button>(page).Any(button => button.Content as string == "导出事项") &&
                Descendants<Button>(page).Any(button => button.Content as string == "导出工作总结"),
                "Import and export settings exposes both range export actions.");
            CheckContentExportRange(window);
            Check(Find<TextBox>(page, "数据目录").Text == store.DataDirectory &&
                Find<TextBox>(page, "自动备份目录").Text == store.BackupDirectory, "Settings displays both effective folders.");
            Check(Descendants<Button>(page).Any(button => button.Content as string == "导出换机包") &&
                Descendants<Button>(page).Any(button => button.Content as string == "从换机包恢复"),
                "Settings exposes transfer package export and restore.");
            var schedule = Find<ComboBox>(page, "自动备份频率");
            Check(schedule.Items.Cast<string>().SequenceEqual(new[] { "关闭", "每周", "每月", "自定义天数" }),
                "Settings offers weekly, monthly and custom backups.");
            schedule.SelectedIndex = (int)BackupCadence.Custom;
            var interval = Find<TextBox>(page, "间隔天数");
            var saveBackup = Descendants<Button>(page).Single(button => button.Content as string == "保存备份设置");
            interval.Text = "0";
            Click(saveBackup);
            Check(store.Load().Backup == null, "Invalid backup intervals do not change saved settings.");
            interval.Text = "9";
            Click(saveBackup);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!store.LatestAutomaticBackup().HasValue && DateTime.UtcNow < deadline)
            {
                window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                System.Threading.Thread.Sleep(15);
            }
            Check(store.Load().Backup.Days == 9 && store.LatestAutomaticBackup() == today,
                "Saving a custom cadence persists the setting and runs a background backup.");
            window.Close();
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            assertions++;
        }

        private static IEnumerable<TextBlock> VisualText(DependencyObject root)
        {
            if (root == null) yield break;
            var label = root as TextBlock;
            if (label != null) yield return label;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var text in VisualText(VisualTreeHelper.GetChild(root, i))) yield return text;
        }
    }
}
