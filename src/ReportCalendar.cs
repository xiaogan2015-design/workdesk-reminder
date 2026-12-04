using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private StackPanel reportCalendar;
        private DateTime calendarMonth;
        private bool calendarYear;

        private UIElement BuildReportCalendar()
        {
            reportCalendar = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
            return reportCalendar;
        }

        private void RefreshReportCalendar()
        {
            var reports = CalendarReports();
            var recorded = new HashSet<string>(reports.Select(report => report.Period));
            reportCalendar.Children.Clear();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var year = CalendarButton("年", "按年查看记录", delegate { calendarYear = true; RefreshReportCalendar(); }, calendarYear ? "Primary" : null);
            var month = CalendarButton("月", "按月查看记录", delegate { calendarYear = false; RefreshReportCalendar(); }, calendarYear ? null : "Primary");
            DockPanel.SetDock(year, Dock.Right);
            DockPanel.SetDock(month, Dock.Right);
            header.Children.Add(year);
            header.Children.Add(month);
            var title = Ui.Text("记录日历");
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(title);
            reportCalendar.Children.Add(header);

            var navigation = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var back = CalendarButton("‹", calendarYear ? "上一年" : "上一个月", delegate { ShiftCalendar(-1); });
            var next = CalendarButton("›", calendarYear ? "下一年" : "下一个月", delegate { ShiftCalendar(1); });
            back.IsEnabled = calendarMonth.Year > 1 || (!calendarYear && calendarMonth.Month > 1);
            next.IsEnabled = calendarMonth.Year < 9999 || (!calendarYear && calendarMonth.Month < 12);
            DockPanel.SetDock(next, Dock.Right);
            navigation.Children.Add(back);
            navigation.Children.Add(next);
            var period = Ui.Text(calendarMonth.ToString(calendarYear ? "yyyy 年" : "yyyy 年 M 月", Chinese));
            period.HorizontalAlignment = HorizontalAlignment.Center;
            period.VerticalAlignment = VerticalAlignment.Center;
            navigation.Children.Add(period);
            reportCalendar.Children.Add(navigation);
            reportCalendar.Children.Add(calendarYear ? YearCalendar(recorded) : MonthCalendar(recorded));
            string mark = calendarYear ? "彩色小格" : "圆点";
            var legend = Ui.Text(mark + "表示已保存的" + ReportName(summaryKind) + "，标在周期首日。", "Hint");
            legend.Margin = new Thickness(0, 6, 0, 0);
            reportCalendar.Children.Add(legend);
            RefreshHistory(reports);
        }

        private WorkSummary[] CalendarReports()
        {
            string prefix = calendarMonth.ToString(calendarYear ? "yyyy-" : "yyyy-MM-", CultureInfo.InvariantCulture);
            return state.Summaries.Where(report => report.EffectiveKind == summaryKind && report.Period.StartsWith(prefix, StringComparison.Ordinal))
                .OrderByDescending(report => report.Period).ToArray();
        }

        private void ShiftCalendar(int offset)
        {
            calendarMonth = calendarYear ? calendarMonth.AddYears(offset) : calendarMonth.AddMonths(offset);
            RefreshReportCalendar();
        }

        private static Button CalendarButton(string text, string name, RoutedEventHandler click, string style = null)
        {
            var button = Ui.Button(text, click, style);
            button.Padding = new Thickness(6, 3, 6, 3);
            button.Margin = new Thickness(2, 0, 0, 0);
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
            return button;
        }

        private UniformGrid MonthCalendar(HashSet<string> recorded)
        {
            var grid = new UniformGrid { Columns = 7 };
            foreach (string weekday in new[] { "一", "二", "三", "四", "五", "六", "日" })
                grid.Children.Add(new TextBlock { Text = weekday, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 3, 0, 3) });
            int offset = ((int)calendarMonth.DayOfWeek + 6) % 7;
            for (int i = 0; i < offset; i++) grid.Children.Add(new Border());
            for (int i = 0; i < DateTime.DaysInMonth(calendarMonth.Year, calendarMonth.Month); i++)
            {
                var day = calendarMonth.AddDays(i);
                var key = WorkState.PeriodKey(day, false);
                bool saved = recorded.Contains(key);
                bool selected = day == summaryDate;
                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var number = new TextBlock { Text = day.Day.ToString(Chinese), TextAlignment = TextAlignment.Center };
                if (selected) number.Foreground = Brushes.White;
                label.Children.Add(number);
                label.Children.Add(new Ellipse {
                    Width = 3, Height = 3, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0),
                    Fill = selected ? Brushes.White : AppearancePalette.Brush("Accent"),
                    Visibility = saved ? Visibility.Visible : Visibility.Hidden
                });
                if (saved)
                {
                    var button = CalendarButton("", "打开" + ReportName(summaryKind) + " " + key,
                        delegate { OpenSummary(day, summaryKind, true); }, selected ? "Primary" : null);
                    button.Content = label;
                    AutomationProperties.SetItemStatus(button, selected ? "正在查看，已保存" : "已保存");
                    button.Padding = new Thickness(0, 2, 0, 2);
                    button.Margin = new Thickness(1);
                    grid.Children.Add(button);
                }
                else
                {
                    var cell = new Border {
                        Background = AppearancePalette.Brush(selected ? "Accent" : "Surface"),
                        CornerRadius = new CornerRadius(4), Margin = new Thickness(1), Child = label
                    };
                    AutomationProperties.SetName(cell, key);
                    if (selected) AutomationProperties.SetItemStatus(cell, "正在编辑，尚未保存");
                    grid.Children.Add(cell);
                }
            }
            return grid;
        }

        private UniformGrid YearCalendar(HashSet<string> recorded)
        {
            var year = new UniformGrid { Columns = 3 };
            var marked = AppearancePalette.Brush("Accent");
            var empty = AppearancePalette.Brush("Line");
            for (int month = 1; month <= 12; month++)
            {
                var first = new DateTime(calendarMonth.Year, month, 1);
                var dots = new UniformGrid { Columns = 7, Rows = 6 };
                int offset = ((int)first.DayOfWeek + 6) % 7;
                for (int blank = 0; blank < offset; blank++) dots.Children.Add(new Border());
                int count = 0;
                for (int i = 0; i < DateTime.DaysInMonth(first.Year, first.Month); i++)
                {
                    bool saved = recorded.Contains(WorkState.PeriodKey(first.AddDays(i), false));
                    if (saved) count++;
                    dots.Children.Add(new Border { Background = saved ? marked : empty, Height = 4,
                        Margin = new Thickness(0.5), CornerRadius = new CornerRadius(1) });
                }
                var content = new StackPanel();
                content.Children.Add(Ui.Text(month + "月", "Hint"));
                content.Children.Add(dots);
                var button = CalendarButton("", "查看 " + month + "月，已记录 " + count + " 篇", delegate {
                    calendarMonth = first;
                    calendarYear = false;
                    RefreshReportCalendar();
                });
                button.Content = content;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Padding = new Thickness(3);
                button.Margin = new Thickness(1);
                year.Children.Add(button);
            }
            return year;
        }
    }
}
