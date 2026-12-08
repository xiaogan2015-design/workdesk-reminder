using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private Grid memoLayout;
        private TextBox memoTitle;
        private TextBox memoBody;
        private StackPanel memoHistory;
        private ScrollViewer memoHistoryScroll;
        private DispatcherTimer memoSaveTimer;
        private Memo editingMemo;
        private bool loadingMemo;
        private bool memoSaveFailed;

        private void OpenMemos()
        {
            if (page == DeskPage.Memo || taskEditor != null || !CanLeaveEditor()) return;
            SetPage(DeskPage.Memo, "备忘录", BuildMemoPage());
            LoadMemo(state.Memos.OrderByDescending(memo => memo.UpdatedUtc).FirstOrDefault());
        }

        private UIElement BuildMemoPage()
        {
            if (memoSaveTimer == null)
            {
                memoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                memoSaveTimer.Tick += delegate { SaveMemo(); };
            }
            memoLayout = new Grid();
            memoLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            memoLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            memoLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 190, MaxWidth = 340 });

            memoTitle = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
            memoBody = new TextBox {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Ui.UseEditorFont(memoBody);
            AutomationProperties.SetName(memoTitle, "备忘录标题");
            AutomationProperties.SetName(memoBody, "备忘录正文");
            var titleRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            titleRow.Children.Add(memoTitle);
            var placeholder = Ui.Text("标题", "Hint");
            placeholder.Margin = new Thickness(11, 0, 0, 0);
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            placeholder.IsHitTestVisible = false;
            titleRow.Children.Add(placeholder);
            memoTitle.TextChanged += delegate {
                placeholder.Visibility = memoTitle.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                QueueMemoSave();
            };
            memoBody.TextChanged += delegate { QueueMemoSave(); };
            var editor = new DockPanel();
            DockPanel.SetDock(titleRow, Dock.Top);
            editor.Children.Add(titleRow);
            editor.Children.Add(memoBody);
            memoLayout.Children.Add(Ui.Card(editor));

            var history = new DockPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var add = Ui.Button("＋ 新建", delegate { if (SaveMemo()) LoadMemo(null); });
            AutomationProperties.SetName(add, "新建备忘录");
            DockPanel.SetDock(add, Dock.Right);
            header.Children.Add(add);
            var heading = Ui.Text("历史记录", "SectionTitle");
            heading.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(heading);
            DockPanel.SetDock(header, Dock.Top);
            history.Children.Add(header);
            memoHistory = new StackPanel();
            memoHistoryScroll = new ScrollViewer { Content = memoHistory, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            history.Children.Add(memoHistoryScroll);
            var historyCard = Ui.Card(history);
            Grid.SetColumn(historyCard, 2);
            memoLayout.Children.Add(historyCard);
            return memoLayout;
        }

        private void SizeMemoLayout()
        {
            var margin = Element<StackPanel>("PageContent").Margin;
            var header = Element<DockPanel>("PageHeader");
            double viewport = Element<ScrollViewer>("PageScroll").ViewportHeight;
            memoLayout.Height = Math.Max(345, viewport - margin.Top - margin.Bottom - header.ActualHeight - header.Margin.Bottom);
        }

        private void LoadMemo(Memo memo)
        {
            memoSaveTimer.Stop();
            loadingMemo = true;
            editingMemo = memo;
            memoTitle.Text = memo == null ? "" : memo.Title;
            memoBody.Text = memo == null ? "" : memo.Text;
            loadingMemo = false;
            RefreshMemoHistory();
            var body = memoBody;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (page != DeskPage.Memo || !ReferenceEquals(body, memoBody) || !ReferenceEquals(memo, editingMemo)) return;
                body.CaretIndex = body.Text.Length;
                body.Focus();
            }));
        }

        private void QueueMemoSave()
        {
            if (loadingMemo || page != DeskPage.Memo) return;
            memoSaveTimer.Stop();
            memoSaveTimer.Start();
        }

        internal bool SaveMemo()
        {
            if (page != DeskPage.Memo) return true;
            memoSaveTimer.Stop();
            string title = memoTitle.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            string text = memoBody.Text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (editingMemo == null ? title.Length == 0 && String.IsNullOrWhiteSpace(text) :
                editingMemo.Title == title && editingMemo.Text == text) return true;

            var memo = new Memo { Id = editingMemo == null ? Guid.NewGuid().ToString("N") : editingMemo.Id,
                Title = title, Text = text, UpdatedUtc = DateTime.UtcNow };
            var next = state.Copy();
            next.SetMemo(memo);
            if (!Commit(next, true))
            {
                memoSaveFailed = true;
                Banner("备忘录保存失败。内容仍在编辑框中，修改后会再尝试保存。");
                return false;
            }
            if (memoSaveFailed) Banner("");
            memoSaveFailed = false;
            editingMemo = memo;
            RefreshMemoHistory();
            memoHistoryScroll.ScrollToTop();
            return true;
        }

        private void RefreshMemoHistory()
        {
            memoHistory.Children.Clear();
            foreach (var memo in state.Memos.OrderByDescending(item => item.UpdatedUtc))
            {
                bool selected = editingMemo != null && editingMemo.Id == memo.Id;
                var row = Ui.Card(null);
                row.Margin = new Thickness(0, 0, 0, 8);
                row.Padding = new Thickness(0, 0, 5, 0);
                if (selected) row.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                var panel = new DockPanel();
                var delete = RowDeleteButton("删除备忘录：" + memo.DisplayTitle, delegate { DeleteMemo(memo); });
                DockPanel.SetDock(delete, Dock.Right);
                panel.Children.Add(delete);

                var label = new StackPanel();
                var title = Ui.Text(memo.DisplayTitle);
                title.FontWeight = FontWeights.SemiBold;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                label.Children.Add(title);
                label.Children.Add(Ui.Text(memo.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Chinese), "Hint"));
                var open = Ui.Button(memo.DisplayTitle, delegate {
                    if (selected || !SaveMemo()) return;
                    LoadMemo(state.Memos.Single(item => item.Id == memo.Id));
                }, "Quiet");
                open.Content = label;
                AutomationProperties.SetName(open, "打开备忘录：" + memo.DisplayTitle);
                AutomationProperties.SetItemStatus(open, selected ? "已选中" : "未选中");
                open.ToolTip = memo.DisplayTitle;
                open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                open.Padding = new Thickness(10, 7, 4, 7);
                panel.Children.Add(open);
                row.Child = panel;
                memoHistory.Children.Add(row);
            }
            if (memoHistory.Children.Count == 0) memoHistory.Children.Add(Ui.Text("暂无备忘录", "Hint"));
        }

        private void DeleteMemo(Memo memo)
        {
            if (new DeskPrompt(this, "删除备忘录？", "「" + memo.DisplayTitle + "」将从历史记录中删除。此操作无法撤销。",
                confirm: "删除备忘录").ShowDialog() != true) return;
            var next = state.Copy();
            next.RemoveMemo(memo.Id);
            if (!Commit(next)) return;
            if (editingMemo != null && editingMemo.Id == memo.Id)
            {
                memoSaveFailed = false;
                LoadMemo(state.Memos.OrderByDescending(item => item.UpdatedUtc).FirstOrDefault());
            }
            else RefreshMemoHistory();
        }
    }
}
