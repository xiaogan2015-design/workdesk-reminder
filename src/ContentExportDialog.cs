using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace WorkDesk
{
    internal sealed class ContentExportDialog : Window
    {
        private DateTime? first;
        private DateTime? last;
        public ReportKind? Kind { get; private set; }

        public ContentExportDialog(Window owner, bool tasks, DateTime today)
        {
            Owner = owner;
            Title = tasks ? "导出事项" : "导出工作总结";
            Width = 435;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Icon = owner.Icon;
            SetResourceReference(FontFamilyProperty, "InterfaceFont");
            SetResourceReference(BackgroundProperty, "Canvas");
            Foreground = owner.Foreground;

            var panel = new StackPanel();
            panel.Children.Add(Ui.Text(Title, "SectionTitle"));
            var kinds = new ComboBox { ItemsSource = new[] { "全部类型", "日报", "周报", "月报", "自定义总结" }, SelectedIndex = 0 };
            if (!tasks) Ui.Label(panel, "总结类型", kinds);
            var range = new ComboBox { ItemsSource = new[] { "最近一周", "最近一个月", "最近一年", "所有", "指定时间段" }, SelectedIndex = 0 };
            Ui.Label(panel, "时间范围", range);
            var hint = Ui.Text(tasks ? "按本地创建日期筛选。没有创建时间的旧事项可选择「所有」导出。" :
                "按总结的周期首日筛选。", "Hint");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(hint);
            var dates = new StackPanel { Visibility = Visibility.Collapsed };
            var start = new TextBox { Text = WorkState.PeriodKey(today.AddDays(-6), false) };
            var end = new TextBox { Text = WorkState.PeriodKey(today, false) };
            Ui.Label(dates, "开始日期（YYYY-MM-DD）", start);
            Ui.Label(dates, "结束日期（含当天）", end);
            var error = Ui.Text("", "Hint");
            dates.Children.Add(error);
            start.TextChanged += delegate { error.Text = ""; };
            end.TextChanged += delegate { error.Text = ""; };
            panel.Children.Add(dates);
            range.SelectionChanged += delegate { dates.Visibility = range.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed; };

            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            actions.Children.Add(new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var export = Ui.Button("继续导出", delegate {
                switch (range.SelectedIndex)
                {
                    case 0: first = today.AddDays(-6); last = today; break;
                    case 1: first = today.AddMonths(-1).AddDays(1); last = today; break;
                    case 2: first = today.AddYears(-1).AddDays(1); last = today; break;
                    case 3: first = last = null; break;
                    case 4:
                        DateTime from, through;
                        if (!DateTime.TryParseExact(start.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out from) ||
                            !DateTime.TryParseExact(end.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out through) || from > through)
                        {
                            error.Text = "请选择有效的开始和结束日期。";
                            return;
                        }
                        first = from;
                        last = through;
                        break;
                }
                if (!tasks && kinds.SelectedIndex > 0) Kind = (ReportKind)(kinds.SelectedIndex - 1);
                DialogResult = true;
            }, "Primary");
            actions.Children.Add(export);
            panel.Children.Add(actions);
            var card = Ui.Card(panel);
            card.Margin = new Thickness(12);
            Content = card;
        }

        internal bool Includes(DateTime? day)
        {
            return !first.HasValue || (day >= first && day <= last);
        }

        internal bool IncludesReport(WorkSummary report)
        {
            return !first.HasValue || (String.CompareOrdinal(report.Period, WorkState.PeriodKey(first.Value, false)) >= 0 &&
                String.CompareOrdinal(report.Period, WorkState.PeriodKey(last.Value, false)) <= 0);
        }
    }
}
