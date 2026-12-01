using System;
using System.Windows;
using System.Windows.Controls;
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
            var save = Ui.Button("应用外观", delegate {
                var next = state.Copy();
                next.Appearance = state.Appearance.Copy();
                next.Appearance.Palette = (ThemeColor)palette.SelectedIndex;
                next.Appearance.Layout = (WorkspaceStyle)layout.SelectedIndex;
                if (!Commit(next)) return;
                ApplyWorkspaceAppearance();
                RefreshDashboard();
                Banner("配色和布局已保存并应用。");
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
            bool top = style == WorkspaceStyle.TopNav;
            bool compact = style == WorkspaceStyle.Compact;
            bool hero = original || cards;
            AppearancePalette.Apply(Application.Current.Resources, settings.Palette, style);
            int railWidth = top ? 0 : compact ? 68 : original ? 194 : 174;
            shell.ColumnDefinitions[0].Width = new GridLength(railWidth);
            var rail = Element<Border>("Sidebar");
            Grid.SetRow(rail, top ? 0 : 1);
            Grid.SetColumnSpan(rail, top ? 2 : 1);
            rail.Padding = top ? new Thickness(16, 8, 16, 8) : compact ? new Thickness(9, 17, 9, 10) : new Thickness(17, 26, 17, 17);
            var brand = Element<StackPanel>("Brand");
            DockPanel.SetDock(brand, top ? Dock.Left : Dock.Top);
            brand.Margin = top ? new Thickness(0, 0, 17, 0) : compact ? new Thickness(5, 0, 0, 22) : new Thickness(6, 0, 0, 33);
            brand.VerticalAlignment = top ? VerticalAlignment.Center : VerticalAlignment.Top;
            Element<StackPanel>("BrandWordmark").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Element<Border>("LocalBadge").Visibility = top || compact ? Visibility.Collapsed : Visibility.Visible;
            var nav = Element<WrapPanel>("NavigationItems");
            nav.Orientation = top ? Orientation.Horizontal : Orientation.Vertical;
            for (int i = 0; i < nav.Children.Count; i++)
            {
                var button = (Button)nav.Children[i];
                var content = (StackPanel)button.Content;
                var label = (TextBlock)content.Children[1];
                content.Children.RemoveAt(0);
                var icon = AppearanceIcons.NavigationGlyph(i, style);
                icon.Margin = new Thickness(0, 0, compact ? 0 : 9, 0);
                content.Children.Insert(0, icon);
                label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                button.ToolTip = label.Text;
                button.Width = top ? Double.NaN : railWidth - rail.Padding.Left - rail.Padding.Right;
                button.Padding = compact ? new Thickness(0, 11, 0, 11) : top ? new Thickness(10, 8, 10, 8) : new Thickness(14, 13, 11, 13);
                button.Margin = top ? new Thickness(0, 2, 4, 2) : new Thickness(0, 0, 0, 6);
                button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }

            Element<StackPanel>("PageContent").Margin = new Thickness(original ? 28 : compact ? 16 : 22, original ? 23 : 16, original ? 28 : compact ? 16 : 22, 22);
            Element<Border>("HeroCard").Visibility = hero ? Visibility.Visible : Visibility.Collapsed;
            Element<Grid>("HeroBody").MinHeight = original ? 126 : 72;
            var heroContent = Element<DockPanel>("HeroContent");
            heroContent.Margin = original ? new Thickness(23, 20, 23, 20) : new Thickness(19, 12, 19, 12);
            Element<Rectangle>("HeroDecoration1").Visibility = original ? Visibility.Visible : Visibility.Collapsed;
            Element<Rectangle>("HeroDecoration2").Visibility = original ? Visibility.Visible : Visibility.Collapsed;
            Element<TextBlock>("HeroTitle").SetResourceReference(TextBlock.FontSizeProperty, original ? "HeroTitleSize" : "SectionSize");
            var create = Element<Button>("NewTask");
            var header = Element<DockPanel>("PageHeader");
            var destination = hero ? heroContent : header;
            if (!ReferenceEquals(create.Parent, destination))
            {
                ((Panel)create.Parent).Children.Remove(create);
                destination.Children.Insert(hero ? 0 : destination.Children.Count - 1, create);
            }
            if (hero)
            {
                create.ClearValue(StyleProperty);
                create.SetResourceReference(ForegroundProperty, "HeaderButtonInk");
            }
            else
            {
                create.Style = Ui.Style("Primary");
                create.ClearValue(ForegroundProperty);
            }
            create.Margin = hero ? new Thickness(0) : new Thickness(8, 0, 0, 0);
            UpdateWorkspaceAction();

            var metrics = Element<Border>("MetricsBand");
            if (top) metrics.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            else metrics.ClearValue(Border.BackgroundProperty);
            if (style == WorkspaceStyle.Lines || compact)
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
            ConfigureMetric("PendingShortcut", hero, top);
            ConfigureMetric("OverdueShortcut", hero, top);
            ConfigureMetric("CompletedShortcut", hero, top);

            var tasks = Element<Border>("TaskCard");
            tasks.BorderThickness = new Thickness(1);
            tasks.CornerRadius = new CornerRadius(original || cards ? 14 : compact ? 6 : 10);
            tasks.Padding = compact ? new Thickness(10, 12, 10, 12) : new Thickness(17, 16, 17, 16);
            foreach (string name in new[] { "FocusCard", "TodaySummaryCard", "ScheduleCard" })
            {
                var card = Element<Border>(name);
                bool tinted = top || name == "TodaySummaryCard" && (original || cards);
                card.SetResourceReference(Border.BackgroundProperty, tinted ? "AccentSoft" : "Surface");
                card.BorderThickness = tinted || !hero ? new Thickness(0) : new Thickness(1);
                card.CornerRadius = new CornerRadius(hero || top ? 14 : 0);
                card.Padding = !hero && !top ? new Thickness(9, 12, 9, 12) : new Thickness(15);
                if (!hero && !top && name != "ScheduleCard") card.BorderThickness = new Thickness(0, 0, 0, 1);
            }
            UpdateTaskTableHeading();
            UpdateWorkspaceColumns();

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
        }

        private void UpdateWorkspaceColumns()
        {
            var right = Element<StackPanel>("RightColumn");
            double width = ActualWidth > 0 ? ActualWidth : Width;
            bool stacked = state.Appearance.Layout == WorkspaceStyle.Compact && width < 930;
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

        private void ConfigureMetric(string name, bool card, bool top)
        {
            var button = Element<Button>(name);
            var row = (DockPanel)button.Content;
            row.Children[0].Visibility = card ? Visibility.Visible : Visibility.Collapsed;
            row.Children[1].Visibility = card || top ? Visibility.Visible : Visibility.Collapsed;
            var values = (StackPanel)row.Children[2];
            values.Orientation = !card && !top ? Orientation.Horizontal : Orientation.Vertical;
            var count = (TextBlock)values.Children[1];
            count.SetResourceReference(TextBlock.FontSizeProperty, card || top ? "NumberSize" : "BodySize");
            count.Margin = !card && !top ? new Thickness(7, 0, 0, 0) : new Thickness(0);
            button.Padding = new Thickness(card ? 14 : 11, card ? 10 : 7, card ? 14 : 11, card ? 10 : 7);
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
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(29) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 68 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54 + size * 2) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(113 + size * 3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39 + size * 2) });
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
            heading.Margin = new Thickness(0, 0, compact ? SystemParameters.VerticalScrollBarWidth : 0, 0);
            if (!compact) return;
            var grid = TaskTableGrid();
            var labels = new[] { "事项", "状态", "时间", "操作" };
            for (int i = 0; i < labels.Length; i++) AddTaskCell(grid, Ui.Text(labels[i], "Hint"), i + 1);
            var strip = new Border { Child = grid, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(5),
                Margin = new Thickness(0, 0, 0, 4) };
            strip.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            heading.Content = strip;
        }
    }
}
