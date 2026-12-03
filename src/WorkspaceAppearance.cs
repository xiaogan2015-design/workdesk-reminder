using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] LayoutNames = { "原始默认", "卡片工作台", "线框清单", "顶栏工作台", "紧凑表格" };
        internal event EventHandler AppearanceChanged;

        private Border BuildThemeCard()
        {
            var content = new StackPanel();
            content.Children.Add(Ui.Text("界面外观", "SectionTitle"));
            var palette = new ComboBox { Width = 160, ItemsSource = AppearancePalette.Names, SelectedIndex = (int)state.Appearance.Palette };
            var layout = new ComboBox { Width = 160, ItemsSource = LayoutNames, SelectedIndex = (int)state.Appearance.Layout };
            content.Children.Add(AppearanceGroup("配色", "布局样式", palette, layout));
            var notes = new CheckBox {
                Content = "工作台显示事项详情", IsChecked = !state.Appearance.HideTaskNotes,
                Style = Ui.Style("FormToggle"), Margin = new Thickness(0, 12, 0, 0)
            };
            System.Windows.Automation.AutomationProperties.SetName(notes, "工作台显示事项详情");
            content.Children.Add(notes);
            content.Children.Add(Ui.Text("事项详情只显示一行，超长部分以省略号显示。", "Hint"));
            var doubleClickCreate = new CheckBox {
                Content = "双击清单空白处新建事项", IsChecked = !state.Appearance.DisableDoubleClickCreate,
                Style = Ui.Style("FormToggle"), Margin = new Thickness(0, 12, 0, 0)
            };
            content.Children.Add(doubleClickCreate);
            content.Children.Add(Ui.Text("仅在事项清单最后一条下方的空白区域生效；双击已有事项仍打开编辑。", "Hint"));
            var save = Ui.Button("应用外观", delegate {
                var next = state.Copy();
                next.Appearance = state.Appearance.Copy();
                next.Appearance.Palette = (ThemeColor)palette.SelectedIndex;
                next.Appearance.Layout = (WorkspaceStyle)layout.SelectedIndex;
                next.Appearance.HideTaskNotes = notes.IsChecked != true;
                next.Appearance.DisableDoubleClickCreate = doubleClickCreate.IsChecked != true;
                if (!Commit(next)) return;
                ApplyWorkspaceAppearance();
                RefreshDashboard();
                Banner("界面外观已保存并应用。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 13, 0, 0);
            content.Children.Add(save);
            return Ui.Card(content);
        }

        private void ApplyWorkspaceAppearance()
        {
            var settings = state.Appearance;
            var style = settings.Layout;
            bool original = style == WorkspaceStyle.Original;
            bool cards = style == WorkspaceStyle.Cards;
            bool lines = style == WorkspaceStyle.Lines;
            bool top = style == WorkspaceStyle.TopNav;
            bool compact = style == WorkspaceStyle.Compact;
            bool hero = original || cards || lines;
            AppearancePalette.Apply(Application.Current.Resources, settings.Palette, style);
            int railWidth = top ? 0 : compact ? 68 : cards ? 208 : lines ? 192 : 194;
            shell.ColumnDefinitions[0].Width = new GridLength(railWidth);
            var rail = Element<Border>("Sidebar");
            Grid.SetRow(rail, top ? 0 : 1);
            Grid.SetColumnSpan(rail, top ? 2 : 1);
            rail.Padding = top ? new Thickness(24, 10, 22, 10) : compact ? new Thickness(9, 17, 9, 10) :
                lines ? new Thickness(8, 15, 10, 14) : new Thickness(17, 26, 17, 17);
            var brand = Element<StackPanel>("Brand");
            DockPanel.SetDock(brand, top ? Dock.Left : Dock.Top);
            brand.Margin = top ? new Thickness(0, 0, 26, 0) : compact ? new Thickness(5, 0, 0, 22) :
                lines ? new Thickness(0, 0, 0, 33) : new Thickness(6, 0, 0, 33);
            var brandIcon = Element<Image>("BrandIcon");
            brandIcon.Width = brandIcon.Height = lines ? 50 : 40;
            var brandCaption = Element<TextBlock>("BrandCaption");
            if (lines) brandCaption.SetResourceReference(TextBlock.FontSizeProperty, "SmallSize");
            else brandCaption.FontSize = 9;
            brand.VerticalAlignment = top ? VerticalAlignment.Center : VerticalAlignment.Top;
            Element<StackPanel>("BrandWordmark").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Element<Border>("LocalBadge").Visibility = top || compact || lines ? Visibility.Collapsed : Visibility.Visible;
            var nav = Element<WrapPanel>("NavigationItems");
            nav.Orientation = top ? Orientation.Horizontal : Orientation.Vertical;
            for (int i = 0; i < nav.Children.Count; i++)
            {
                var button = (Button)nav.Children[i];
                var content = (StackPanel)button.Content;
                var label = (TextBlock)content.Children[1];
                label.SetResourceReference(TextBlock.FontSizeProperty, lines ? "LargeBodySize" : "BodySize");
                content.Children.RemoveAt(0);
                var icon = AppearanceIcons.NavigationGlyph(i, style);
                icon.Margin = new Thickness(0, 0, compact ? 0 : 9, 0);
                content.Children.Insert(0, icon);
                label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                button.ToolTip = label.Text;
                button.Width = top ? Double.NaN : railWidth - rail.Padding.Left - rail.Padding.Right;
                button.Padding = compact ? new Thickness(0, 11, 0, 11) : top ? new Thickness(13, 9, 13, 9) : new Thickness(14, 13, 11, 13);
                button.Margin = top ? new Thickness(0, 2, 9, 2) : new Thickness(0, 0, 0, 6);
                button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }

            double pageInset = compact || lines ? 16 : 28;
            Element<StackPanel>("PageContent").Margin = new Thickness(pageInset, lines ? 4 : compact ? 16 : 23, pageInset, 22);
            Element<Border>("HeroCard").Visibility = hero ? Visibility.Visible : Visibility.Collapsed;
            Element<Grid>("HeroBody").MinHeight = lines ? 72 : original ? 126 : 104;
            var heroContent = Element<DockPanel>("HeroContent");
            heroContent.Margin = original ? new Thickness(23, 20, 23, 20) : new Thickness(25, 15, 25, 15);
            Element<Rectangle>("HeroDecoration1").Visibility = original ? Visibility.Visible : Visibility.Collapsed;
            Element<Rectangle>("HeroDecoration2").Visibility = original ? Visibility.Visible : Visibility.Collapsed;
            var heroTitle = Element<TextBlock>("HeroTitle");
            heroTitle.SetResourceReference(TextBlock.FontSizeProperty, "HeroTitleSize");
            heroTitle.Text = lines ? "工作台" : "待办事项";
            Element<TextBlock>("HeroStatus").Visibility = lines ? Visibility.Collapsed : Visibility.Visible;
            var create = Element<Button>("NewTask");
            var header = Element<DockPanel>("PageHeader");
            header.Margin = new Thickness(0, 0, 0, top ? 23 : 18);
            var topActions = Element<DockPanel>("TopNavActions");
            topActions.Visibility = top || lines ? Visibility.Visible : Visibility.Collapsed;
            DockPanel.SetDock(topActions, lines ? Dock.Bottom : Dock.Right);
            var controls = top || lines ? topActions : header;
            var help = Element<Button>("HelpButton");
            var date = Element<Border>("DateBadge");
            DockPanel.SetDock(help, lines ? Dock.Bottom : Dock.Right);
            help.HorizontalAlignment = lines ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            help.Margin = lines ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(date, lines ? Dock.Left : Dock.Right);
            if (!ReferenceEquals(help.Parent, controls))
            {
                ((Panel)help.Parent).Children.Remove(help);
                ((Panel)date.Parent).Children.Remove(date);
                controls.Children.Insert(0, help);
                controls.Children.Insert(1, date);
            }
            topActions.LastChildFill = false;
            var destination = hero ? heroContent : header;
            if (!ReferenceEquals(create.Parent, destination))
            {
                ((Panel)create.Parent).Children.Remove(create);
                destination.Children.Insert(hero ? 0 : destination.Children.Count - 1, create);
            }
            if (original)
            {
                create.ClearValue(StyleProperty);
                create.SetResourceReference(ForegroundProperty, "HeaderButtonInk");
            }
            else
            {
                create.Style = Ui.Style(lines ? "Quiet" : "Primary");
                create.ClearValue(ForegroundProperty);
            }
            if (lines) create.SetResourceReference(BorderBrushProperty, "FieldLine");
            else create.ClearValue(BorderBrushProperty);
            create.Margin = hero ? new Thickness(0) : new Thickness(8, 0, 0, 0);
            create.Padding = cards || top ? new Thickness(19, 11, 19, 11) : new Thickness(15, 10, 15, 10);
            UpdateWorkspaceAction();

            var metrics = Element<Border>("MetricsBand");
            if (top) metrics.SetResourceReference(Border.BackgroundProperty, "MetricsSurface");
            else metrics.ClearValue(Border.BackgroundProperty);
            metrics.Margin = new Thickness(0, 0, 0, top || cards ? 22 : 18);
            Element<UniformGrid>("MetricDividers").Visibility = top ? Visibility.Visible : Visibility.Collapsed;
            if (compact)
            {
                metrics.SetResourceReference(Border.BorderBrushProperty, "Line");
                metrics.BorderThickness = new Thickness(0, 0, 0, 1);
                metrics.CornerRadius = new CornerRadius(0);
            }
            else
            {
                metrics.BorderThickness = new Thickness(0);
                metrics.CornerRadius = new CornerRadius(12);
            }
            ConfigureMetric("PendingShortcut", style);
            ConfigureMetric("OverdueShortcut", style);
            ConfigureMetric("CompletedShortcut", style);

            var tasks = Element<Border>("TaskCard");
            foreach (string name in new[] { "TaskListTitle", "FocusTitle", "SummaryTitle", "ScheduleTitle" })
                Element<TextBlock>(name).SetResourceReference(TextBlock.FontSizeProperty, lines ? "NumberSize" : "SectionSize");
            Element<Grid>("TaskToolbar").Margin = new Thickness(0, 0, 0, lines ? 18 : 12);
            Element<Grid>("TaskFilterBar").Margin = new Thickness(0, 0, 0, lines ? 18 : 11);
            tasks.BorderThickness = new Thickness(1);
            tasks.CornerRadius = new CornerRadius(original || cards ? 14 : compact ? 6 : 11);
            tasks.Padding = compact ? new Thickness(10, 12, 10, 12) : top || cards ? new Thickness(20) : new Thickness(17, 16, 17, 16);
            tasks.VerticalAlignment = lines ? VerticalAlignment.Stretch : VerticalAlignment.Top;
            var columns = Element<Grid>("WorkspaceColumns").ColumnDefinitions;
            columns[0].Width = new GridLength(lines ? 2.6 : 2.18, GridUnitType.Star);
            columns[2].MaxWidth = top ? 308 : cards ? 282 : 360;
            foreach (string name in new[] { "FocusCard", "TodaySummaryCard", "ScheduleCard" })
            {
                var card = Element<Border>(name);
                card.BorderThickness = hero ? new Thickness(1) : top ? new Thickness(0) : new Thickness(0, 0, 0, 1);
                card.CornerRadius = new CornerRadius(hero || top ? 14 : 0);
                card.Padding = top || cards ? new Thickness(20, 17, 20, 17) :
                    lines ? new Thickness(20) : !hero ? new Thickness(9, 12, 9, 12) : new Thickness(15);
                card.Margin = new Thickness(0, 0, 0, name == "ScheduleCard" ? 0 : top || cards ? 15 : 10);
            }
            foreach (string name in new[] { "FocusGlyph", "SummaryGlyph", "ScheduleGlyph", "FocusRule", "SummaryRule", "ScheduleRule" })
                Element<FrameworkElement>(name).Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
            foreach (string name in new[] { "OpenFocus", "TodaySummary", "OpenSettings" })
            {
                var action = Element<Button>(name);
                action.HorizontalAlignment = lines ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
                action.Style = lines ? (Style)FindResource(typeof(Button)) : Ui.Style("Quiet");
            }
            foreach (string name in new[] { "FocusPreview", "SummaryStatus", "ScheduleStatus" })
                Element<FrameworkElement>(name).Margin = lines ? new Thickness(0, 16, 0, 12) : new Thickness(0, 5, 0, 10);
            foreach (string name in new[] { "SummaryStatus", "ScheduleStatus" })
                Element<TextBlock>(name).SetResourceReference(TextBlock.FontSizeProperty, lines ? "LargeBodySize" : "SmallSize");
            UpdateTaskTableHeading();
            UpdateWorkspaceColumns();
            SizeTaskToolbar();

            using (var icon = AppearanceIcons.Create(settings, 48))
            {
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                Icon = bitmap;
            }
            var changed = AppearanceChanged;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        private void UpdateWorkspaceAction()
        {
            Element<Button>("NewTask").Visibility = page == DeskPage.Desk ? Visibility.Visible : Visibility.Collapsed;
            var layout = state.Appearance.Layout;
            Element<DockPanel>("PageHeader").Visibility = page == DeskPage.Desk && layout == WorkspaceStyle.Lines || summaryFullScreen ?
                Visibility.Collapsed : Visibility.Visible;
            Element<TextBlock>("PageTitle").SetResourceReference(TextBlock.FontSizeProperty,
                page == DeskPage.Desk && (layout == WorkspaceStyle.Cards || layout == WorkspaceStyle.TopNav) ? "WorkspaceTitleSize" : "PageTitleSize");
        }

        private void SizeTaskToolbar()
        {
            var toolbar = Element<Grid>("TaskToolbar");
            if (toolbar.ActualWidth <= 0) return;
            var title = Element<TextBlock>("TaskListTitle");
            var tools = Element<WrapPanel>("TaskTools");
            var search = Element<Border>("TaskSearchBox");
            double buttons = Element<Button>("CopyPlan").DesiredSize.Width + Element<Button>("ExportPlan").DesiredSize.Width + search.Margin.Right;
            double available = toolbar.ActualWidth - buttons;
            title.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            double heading = title.DesiredSize.Width + 16;
            bool stacked = available - heading < 152;
            Grid.SetColumn(tools, stacked ? 0 : 1);
            Grid.SetColumnSpan(tools, stacked ? 2 : 1);
            Grid.SetRow(tools, stacked ? 1 : 0);
            Grid.SetColumnSpan(title, stacked ? 2 : 1);
            tools.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            tools.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(0);
            search.Width = Math.Min(188, Math.Max(128, Math.Floor(stacked ? available : available - heading)));
            SizeTaskGroupToolbar();
        }

        private void UpdateWorkspaceColumns()
        {
            var right = Element<StackPanel>("RightColumn");
            double width = ActualWidth > 0 ? ActualWidth : Width;
            var appearance = state.Appearance;
            bool stacked = appearance.Layout == WorkspaceStyle.Lines ? width < 980 + (appearance.InterfaceSize - 14) * 16 :
                width < 930 && (appearance.Layout == WorkspaceStyle.Compact ||
                appearance.Layout != WorkspaceStyle.TopNav && appearance.InterfaceSize >= 18);
            if ((Grid.GetRow(right) == 1) == stacked) return;
            var columns = Element<Grid>("WorkspaceColumns").ColumnDefinitions;
            columns[1].Width = new GridLength(stacked ? 0 : 14);
            columns[2].MinWidth = stacked ? 0 : 197;
            columns[2].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(right, stacked ? 1 : 0);
            Grid.SetColumn(right, stacked ? 0 : 2);
            right.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(0);
        }

        private Border WorkspacePanel(UIElement content, bool supporting = false)
        {
            var panel = Ui.Card(content);
            var style = state.Appearance.Layout;
            if (style == WorkspaceStyle.Original) return panel;
            panel.CornerRadius = new CornerRadius(style == WorkspaceStyle.Cards ? 14 : style == WorkspaceStyle.TopNav ? 10 : 6);
            panel.Padding = new Thickness(style == WorkspaceStyle.Compact ? 12 : style == WorkspaceStyle.Lines ? 15 : 19);
            if (style == WorkspaceStyle.TopNav && supporting)
            {
                panel.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                panel.BorderThickness = new Thickness(0);
            }
            return panel;
        }

        private void ConfigureMetric(string name, WorkspaceStyle style)
        {
            bool top = style == WorkspaceStyle.TopNav;
            bool lines = style == WorkspaceStyle.Lines;
            bool card = style == WorkspaceStyle.Original || style == WorkspaceStyle.Cards || lines;
            bool expanded = top || style == WorkspaceStyle.Cards || lines;
            var button = Element<Button>(name);
            var row = (DockPanel)button.Content;
            row.Children[0].Visibility = style == WorkspaceStyle.Original ? Visibility.Visible : Visibility.Collapsed;
            var icon = (Border)row.Children[1];
            icon.Visibility = card || top ? Visibility.Visible : Visibility.Collapsed;
            icon.Width = icon.Height = lines ? 48 : expanded ? 40 : 34;
            icon.CornerRadius = new CornerRadius(lines ? 24 : 8);
            icon.Margin = new Thickness(0, 0, expanded ? 14 : 8, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            if (name == "OverdueShortcut") icon.Background = lines ? StatusTone.Overdue.Badge : Ui.Color("#FCF0E4");
            if (name == "CompletedShortcut")
            {
                if (lines) icon.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                else icon.Background = Ui.Color("#E4F6EF");
            }
            var symbols = ((Grid)icon.Child).Children;
            var label = (TextBlock)symbols[0];
            label.FontSize = expanded ? 21 : 17;
            label.Visibility = lines ? Visibility.Collapsed : Visibility.Visible;
            symbols[1].Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
            var values = (StackPanel)row.Children[2];
            ((TextBlock)values.Children[0]).SetResourceReference(TextBlock.FontSizeProperty, lines ? "BodySize" : "SmallSize");
            values.Orientation = !card && !top ? Orientation.Horizontal : Orientation.Vertical;
            var count = (TextBlock)values.Children[1];
            count.SetResourceReference(TextBlock.FontSizeProperty, expanded ? "WorkspaceNumberSize" : card ? "NumberSize" : "BodySize");
            count.Margin = !card && !top ? new Thickness(7, 0, 0, 0) : new Thickness(0);
            button.MinHeight = lines ? 84 : expanded ? 72 : 0;
            button.Padding = lines ? new Thickness(26, 10, 14, 10) : expanded ? new Thickness(19, 10, 14, 10) :
                card ? new Thickness(14, 10, 14, 10) : new Thickness(11, 7, 11, 7);
            if (card)
            {
                button.ClearValue(BackgroundProperty);
                button.ClearValue(BorderThicknessProperty);
            }
            else
            {
                button.Background = System.Windows.Media.Brushes.Transparent;
                button.BorderThickness = new Thickness(0);
            }
        }

        private Grid TaskTableGrid()
        {
            var size = state.Appearance.InterfaceSize;
            bool lines = state.Appearance.Layout == WorkspaceStyle.Lines;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(lines ? 40 : 29) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 68 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((lines ? 72 : 54) + size * 2) });
            grid.ColumnDefinitions.Add(new ColumnDefinition {
                Width = new GridLength(lines ? 0.9 : 1.25, GridUnitType.Star),
                MaxWidth = 175 + size * 3
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            return grid;
        }

        private static void AddTaskCell(Grid grid, UIElement value, int column)
        {
            Grid.SetColumn(value, column);
            grid.Children.Add(value);
        }

        private void UpdateTaskTableHeading()
        {
            var heading = Element<ContentControl>("TaskTableHeading");
            bool compact = state.Appearance.Layout == WorkspaceStyle.Compact;
            heading.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            Element<ScrollViewer>("TaskListScroll").VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto;
            heading.Margin = new Thickness(0, 0, compact ? 14 : 0, 0);
            if (!compact) return;
            var grid = TaskTableGrid();
            var labels = new[] { "事项", "状态", "时间" };
            for (int i = 0; i < labels.Length; i++) AddTaskCell(grid, Ui.Text(labels[i], "Hint"), i + 1);
            var strip = new Border { Child = grid, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(5),
                Margin = new Thickness(0, 0, 0, 4) };
            strip.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            heading.Content = strip;
        }
    }
}
