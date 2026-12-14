using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkDesk
{
    internal static class Ui
    {
        private const string SystemFace = "Segoe UI, Microsoft YaHei UI";

        public static string[] InstalledFonts()
        {
            return Fonts.SystemFontFamilies.Select(font => font.Source).Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(font => font, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        public static void ApplyTypography(AppearanceSettings appearance)
        {
            var resources = Application.Current.Resources;
            var fonts = InstalledFonts();
            resources["InterfaceFont"] = Face(appearance.InterfaceFont, fonts);
            resources["EditorFont"] = Face(appearance.EditorFont, fonts);
            double size = appearance.InterfaceSize;
            resources["BodySize"] = size;
            resources["LargeBodySize"] = size + 2;
            resources["SmallSize"] = size - 1;
            resources["CaptionSize"] = size - 2;
            resources["SectionSize"] = size + 5;
            resources["PageTitleSize"] = size + 12;
            resources["WorkspaceTitleSize"] = size + 17;
            resources["HeroTitleSize"] = size + 15;
            resources["NumberSize"] = size + 9;
            resources["WorkspaceNumberSize"] = size + 12;
            resources["EditorSize"] = (double)appearance.EditorSize;
        }

        private static FontFamily Face(string name, string[] installed)
        {
            return new FontFamily(installed.Contains(name, StringComparer.CurrentCultureIgnoreCase) ? name + ", " + SystemFace : SystemFace);
        }

        public static void UseEditorFont(Control control)
        {
            control.SetResourceReference(Control.FontFamilyProperty, "EditorFont");
            control.SetResourceReference(Control.FontSizeProperty, "EditorSize");
        }

        public static Style Style(string key) { return (Style)Application.Current.FindResource(key); }
        public static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        public static TextBlock Text(string text, string style = null)
        {
            var label = new TextBlock { Text = text };
            if (style != null) label.Style = Style(style);
            return label;
        }

        public static Button Button(string text, RoutedEventHandler click, string style = null)
        {
            var button = new Button { Content = text };
            if (style != null) button.Style = Style(style);
            button.Click += click;
            return button;
        }

        public static Border Card(UIElement content)
        {
            return new Border { Style = Style("Card"), Child = content };
        }

        public static Border FormGroup(UIElement content)
        {
            var group = new Border {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 11, 13, 11),
                Margin = new Thickness(0, 10, 0, 0), Child = content
            };
            group.SetResourceReference(Border.BackgroundProperty, "FieldSurface");
            return group;
        }

        public static void Label(Panel panel, string label, FrameworkElement control)
        {
            var caption = Text(label);
            caption.FontWeight = FontWeights.SemiBold;
            caption.Margin = new Thickness(0, 11, 0, 5);
            AutomationProperties.SetName(control, label);
            panel.Children.Add(caption);
            panel.Children.Add(control);
        }

        public static bool TryTime(string text, out TimeSpan time)
        {
            return TimeSpan.TryParseExact(text.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture,
                out time) && time < TimeSpan.FromDays(1);
        }

        public static string Clock(int minute)
        {
            return TimeSpan.FromMinutes(minute).ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class DateTimeInput : StackPanel
    {
        private readonly DatePicker date;
        private readonly TextBox time;
        private bool invalidDate;

        public DateTimeInput(string name, DateTime local)
        {
            Orientation = Orientation.Horizontal;
            date = new DatePicker {
                Width = 150, SelectedDate = local.Date, DisplayDateStart = new DateTime(1900, 1, 1),
                DisplayDateEnd = new DateTime(9998, 12, 31)
            };
            date.DateValidationError += delegate { invalidDate = true; };
            date.SelectedDateChanged += delegate { invalidDate = false; };
            date.PreviewKeyDown += delegate { invalidDate = false; };
            time = new TextBox {
                Text = local.ToString("HH:mm", CultureInfo.InvariantCulture), Width = 76, MaxLength = 5,
                Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(date, name + "日期");
            AutomationProperties.SetName(time, name + "时间");
            Children.Add(date);
            Children.Add(time);
            Children.Add(new TextBlock {
                Text = "24 小时制", Style = Ui.Style("Hint"), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });
        }

        public bool TryUtc(DateTime? original, out DateTime result)
        {
            result = default(DateTime);
            TimeSpan clock;
            if (invalidDate || !date.SelectedDate.HasValue || !Ui.TryTime(time.Text, out clock)) return false;
            var local = DateTime.SpecifyKind(date.SelectedDate.Value + clock, DateTimeKind.Unspecified);
            if (TimeZoneInfo.Local.IsInvalidTime(local)) return false;
            if (original.HasValue)
            {
                var prior = original.Value.ToLocalTime();
                if (prior.Date == local.Date && prior.Hour == local.Hour && prior.Minute == local.Minute)
                {
                    result = original.Value;
                    return true;
                }
            }
            result = TimeZoneInfo.ConvertTimeToUtc(local);
            return true;
        }
    }

    internal sealed class TaskEditor : Window
    {
        private const int DisplayChange = 0x007E;
        private const int SettingChange = 0x001A;
        private const int SetWorkArea = 0x002F;
        private const int ExitSizeMove = 0x0232;

        private readonly WorkItem original;
        private readonly Func<WorkItem, bool, bool> persist;
        private readonly CheckBox todayFocus = new CheckBox { Content = "设为今日重点" };
        private readonly ComboBox quadrant = new ComboBox { ItemsSource = MainWindow.QuadrantLabels };
        private readonly TextBox title = new TextBox { MaxLength = 120 };
        private readonly TaskGroupPicker group;
        private readonly SummaryEditor notes;
        private readonly CheckBox scheduled = new CheckBox { Content = "设置截止时间" };
        private readonly CheckBox completed = new CheckBox { Content = "记录为已完成" };
        private readonly CheckBox suspended = new CheckBox { Content = "挂起事项" };
        private readonly TextBox lead = new TextBox { Width = 72, MaxLength = 5, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly DateTimeInput dueInput;
        private readonly DateTimeInput completedInput;
        private readonly TextBlock error = Ui.Text("", "Hint");
        internal bool CreateSubtask { get; private set; }

        public TaskEditor(MainWindow owner, WorkItem item, DateTime initialDeadline, Func<WorkItem, bool, bool> persist, WorkItem parent)
        {
            original = item ?? new WorkItem { ParentId = parent == null ? null : parent.Id, GroupName = parent == null ? null : parent.GroupName };
            this.persist = persist;
            Owner = owner;
            Title = item == null ? (parent == null ? "新建事项" : "新建子事项") : (original.ParentId == null ? "编辑事项" : "编辑子事项");
            SetResourceReference(FontFamilyProperty, "InterfaceFont");
            Foreground = owner.Foreground;
            Icon = owner.Icon;
            SetResourceReference(BackgroundProperty, "Canvas");
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Width = 520;
            SizeToContent = SizeToContent.Height;

            title.Text = original.Title ?? "";
            notes = new SummaryEditor(new WorkSummary { Text = original.Notes ?? "", Images = original.Images },
                message => error.Text = message) { MinHeight = 128, Height = 160, Style = Ui.Style("SummarySurface") };
            Ui.UseEditorFont(title);
            Ui.UseEditorFont(notes);
            lead.Text = original.LeadMinutes.ToString(CultureInfo.InvariantCulture);
            scheduled.IsChecked = item == null || original.DueUtc.HasValue;
            completed.IsChecked = original.CompletedUtc.HasValue;
            suspended.IsChecked = original.Suspended;
            dueInput = new DateTimeInput("截止", original.DueUtc.HasValue ? original.DueUtc.Value.ToLocalTime() : initialDeadline);
            completedInput = new DateTimeInput("完成", original.CompletedUtc.HasValue ? original.CompletedUtc.Value.ToLocalTime() : DateTime.Now);

            var form = new StackPanel();
            var heading = new TextBlock { Text = Title, FontWeight = FontWeights.Bold };
            heading.SetResourceReference(TextBlock.FontSizeProperty, "NumberSize");
            form.Children.Add(heading);
            if (original.ParentId != null)
            {
                var parentLabel = Ui.Text(parent == null ? "所属父事项暂不可用" : "所属父事项：" + parent.Title, "Hint");
                parentLabel.Margin = new Thickness(0, 5, 0, 0);
                form.Children.Add(parentLabel);
            }
            Ui.Label(form, "事项标题", title);
            if (original.ParentId == null)
            {
                group = new TaskGroupPicker(owner.State.TaskGroupNames(), original.GroupName, name => owner.DeleteTaskGroup(this, name));
                Ui.Label(form, "分组（选填）", group);
            }
            else form.Children.Add(Ui.Text("分组：" + (original.GroupName ?? WorkItem.UngroupedLabel), "Hint"));
            var detailPanel = new StackPanel();
            Ui.Label(detailPanel, "事项详情（选填）", notes);
            ((TextBlock)detailPanel.Children[0]).Margin = new Thickness(0, 0, 0, 8);
            var imageTools = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            imageTools.Children.Add(Ui.Button("插入图片", delegate {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "插入图片", Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
                if (dialog.ShowDialog(this) == true) notes.InsertImageFile(dialog.FileName);
            }, "Quiet"));
            var paste = Ui.Button("粘贴图片", delegate { notes.PasteImage(true); }, "Quiet");
            paste.Margin = new Thickness(6, 0, 0, 0);
            imageTools.Children.Add(paste);
            detailPanel.Children.Add(imageTools);
            var detailGroup = Ui.FormGroup(detailPanel);
            detailGroup.BorderThickness = new Thickness(1);
            detailGroup.SetResourceReference(Border.BorderBrushProperty, "FieldLine");
            form.Children.Add(detailGroup);
            scheduled.Style = Ui.Style("FormToggle");
            completed.Style = Ui.Style("FormToggle");
            suspended.Style = Ui.Style("FormToggle");
            var schedulePanel = new StackPanel();
            schedulePanel.Children.Add(scheduled);
            var scheduleFields = new StackPanel();
            scheduleFields.Margin = new Thickness(0, 9, 0, 0);
            scheduleFields.Children.Add(dueInput);
            var leadRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
            leadRow.Children.Add(new TextBlock { Text = "提前", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            AutomationProperties.SetName(lead, "提前提醒分钟数");
            leadRow.Children.Add(lead);
            leadRow.Children.Add(new TextBlock { Text = "分钟提醒（0 为到点提醒）", Style = Ui.Style("Hint"), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            scheduleFields.Children.Add(leadRow);
            schedulePanel.Children.Add(scheduleFields);
            form.Children.Add(Ui.FormGroup(schedulePanel));
            var completionPanel = new StackPanel();
            var statusOptions = new WrapPanel();
            statusOptions.Children.Add(completed);
            suspended.Margin = new Thickness(16, 0, 0, 0);
            bool canChangeSuspension = parent == null || !parent.Suspended;
            statusOptions.Children.Add(suspended);
            completionPanel.Children.Add(statusOptions);
            if (!canChangeSuspension && original.Suspended)
                completionPanel.Children.Add(Ui.Text("恢复子事项前，请先取消父事项的挂起。", "Hint"));
            else if (original.ParentId == null && owner.State.HasTaskChildren(original.Id))
                completionPanel.Children.Add(Ui.Text("挂起此事项时，未完成的子事项也会一起挂起。", "Hint"));
            completedInput.Margin = new Thickness(0, 9, 0, 0);
            completionPanel.Children.Add(completedInput);
            form.Children.Add(Ui.FormGroup(completionPanel));
            var planning = new StackPanel();
            planning.Children.Add(Ui.Text("工作规划", "SectionTitle"));
            var focusItems = owner.State.FocusItems(DateTime.Today);
            todayFocus.IsChecked = focusItems.Any(task => task.Id == original.Id);
            bool focusAvailable = todayFocus.IsChecked == true || focusItems.Length < owner.State.FocusLimit;
            todayFocus.Style = Ui.Style("FormToggle");
            todayFocus.Margin = new Thickness(0, 9, 0, 0);
            AutomationProperties.SetName(todayFocus, "设为今日重点");
            planning.Children.Add(todayFocus);
            if (!focusAvailable)
                planning.Children.Add(Ui.Text("今日重点已满 " + owner.State.FocusLimit + " 项，可在工作规划中移除后再加入。", "Hint"));
            quadrant.SelectedIndex = (int)original.Quadrant;
            Ui.Label(planning, "四象限分类", quadrant);
            form.Children.Add(Ui.FormGroup(planning));

            Action updateFields = delegate {
                scheduleFields.Visibility = scheduled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                bool onHold = suspended.IsChecked == true;
                suspended.IsEnabled = canChangeSuspension && completed.IsChecked != true;
                completed.IsEnabled = !onHold;
                completedInput.Visibility = !onHold && completed.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                todayFocus.IsEnabled = !onHold && focusAvailable;
            };
            suspended.Checked += delegate { updateFields(); };
            suspended.Unchecked += delegate { updateFields(); };
            scheduled.Checked += delegate { updateFields(); };
            scheduled.Unchecked += delegate { updateFields(); };
            completed.Checked += delegate { updateFields(); };
            completed.Unchecked += delegate { updateFields(); };
            updateFields();

            var footer = new StackPanel();
            error.Foreground = Ui.Color("#A12F49");
            error.Margin = new Thickness(0, 8, 0, 0);
            error.TextWrapping = TextWrapping.Wrap;
            footer.Children.Add(error);
            var actions = new DockPanel { Margin = new Thickness(0, 11, 0, 0) };
            var primaryActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            primaryActions.Children.Add(cancel);
            var save = Ui.Button("保存事项", Save, "Primary");
            save.IsDefault = true;
            primaryActions.Children.Add(save);
            DockPanel.SetDock(primaryActions, Dock.Right);
            actions.Children.Add(primaryActions);
            if (item != null)
            {
                var editActions = new WrapPanel();
                var delete = Ui.Button("删除事项", Delete);
                delete.Foreground = Ui.Color("#A12F49");
                delete.Margin = new Thickness(0, 0, 8, 0);
                editActions.Children.Add(delete);
                if (original.ParentId == null && original.IsPending)
                {
                    var child = Ui.Button("新建子事项", delegate {
                        if (completed.IsChecked == true || suspended.IsChecked == true) { error.Text = "请保留父事项为待办，再新建子事项。"; return; }
                        CreateSubtask = true;
                        Save(this, new RoutedEventArgs());
                        if (DialogResult != true) CreateSubtask = false;
                    }, "Quiet");
                    child.Margin = new Thickness(0, 0, 8, 0);
                    child.ToolTip = "保存当前事项后打开子事项编辑窗口";
                    editActions.Children.Add(child);
                }
                actions.Children.Add(editActions);
            }
            actions.LastChildFill = item != null;
            footer.Children.Add(actions);
            var layout = new DockPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            layout.Children.Add(scroll);
            var card = Ui.Card(layout);
            card.Margin = new Thickness(13);
            Content = card;

            SourceInitialized += delegate {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                source.AddHook(OnWindowMessage);
            };
            DpiChanged += delegate { QueueFitToWorkArea(); };
            StateChanged += delegate { QueueFitToWorkArea(); };
            Loaded += delegate {
                double height = ActualHeight;
                SizeToContent = SizeToContent.Manual;
                Height = height;
                FitToWorkArea();
                Keyboard.Focus(title);
            };
            scroll.LayoutUpdated += delegate {
                if (!IsLoaded || scroll.ViewportHeight <= 0) return;
                double otherHeight = form.DesiredSize.Height - notes.DesiredSize.Height;
                double height = Math.Max(notes.MinHeight, scroll.ViewportHeight - otherHeight);
                if (Math.Abs(notes.Height - height) > 1) notes.Height = height;
            };
        }

        private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == DisplayChange || message == ExitSizeMove ||
                (message == SettingChange && wParam.ToInt64() == SetWorkArea))
                QueueFitToWorkArea();
            return IntPtr.Zero;
        }

        private void QueueFitToWorkArea()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitToWorkArea));
        }

        private void FitToWorkArea()
        {
            if (!IsLoaded || WindowState != WindowState.Normal) return;
            var source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            double maxWidth = Math.Floor(area.Width / dpi.DpiScaleX);
            double maxHeight = Math.Floor(area.Height / dpi.DpiScaleY);
            MinWidth = Math.Min(520, maxWidth);
            MinHeight = Math.Min(530, maxHeight);
            double width = Math.Max(MinWidth, Math.Min(Width, maxWidth));
            double height = Math.Max(MinHeight, Math.Min(Height, maxHeight));
            var origin = PointToScreen(new Point());
            Width = width;
            Height = height;
            double x = Math.Max(area.Left, Math.Min(origin.X, area.Right - width * dpi.DpiScaleX));
            double y = Math.Max(area.Top, Math.Min(origin.Y, area.Bottom - height * dpi.DpiScaleY));
            if (x != origin.X) Left += (x - origin.X) / dpi.DpiScaleX;
            if (y != origin.Y) Top += (y - origin.Y) / dpi.DpiScaleY;
        }

        private void Save(object sender, RoutedEventArgs e)
        {
            string name = title.Text.Trim();
            if (name.Length == 0) { error.Text = "请输入事项标题。"; title.Focus(); return; }
            int minutes = original.LeadMinutes;
            DateTime? deadline = null;
            DateTime? finished = null;
            DateTime value;
            if (scheduled.IsChecked == true)
            {
                if (!dueInput.TryUtc(original.DueUtc, out value)) { error.Text = "请选择有效的截止日期和时间（如 17:00）。"; return; }
                deadline = value;
                if (!Int32.TryParse(lead.Text, NumberStyles.None, CultureInfo.InvariantCulture, out minutes) ||
                    minutes < 0 || minutes > WorkItem.MaxLead)
                {
                    error.Text = "请输入 0 到 43200 之间的整数分钟。";
                    lead.Focus();
                    return;
                }
            }
            bool onHold = suspended.IsChecked == true;
            if (!onHold && completed.IsChecked == true)
            {
                if (!completedInput.TryUtc(original.CompletedUtc, out value) || value > DateTime.UtcNow)
                {
                    error.Text = "请选择有效且不晚于当前时刻的完成时间。";
                    return;
                }
                finished = value;
            }
            if (!((MainWindow)Owner).CheckTaskCompletion(this, original, finished)) return;
            var result = original.Copy();
            result.Title = name;
            if (group != null) result.GroupName = group.GroupName;
            var images = new List<SummaryImage>();
            result.Notes = notes.ReadMarkdown(images).Trim();
            if (result.Notes.Length > 40000) { error.Text = "事项详情最多可保存 40000 个字符。"; return; }
            result.Images = images.Count == 0 ? null : images;
            result.SetSchedule(deadline, minutes);
            result.SetCompletion(finished);
            result.Suspended = onHold;
            result.Quadrant = (TaskQuadrant)quadrant.SelectedIndex;
            if (persist(result, todayFocus.IsChecked == true)) DialogResult = true;
            else error.Text = "事项未保存。请检查数据文件的访问权限和磁盘空间后重试。";
        }

        private void Delete(object sender, RoutedEventArgs e)
        {
            if (!((MainWindow)Owner).ConfirmTaskDeletion(this, original)) return;
            if (persist(null, false)) DialogResult = true;
            else error.Text = "删除未保存。请检查数据文件的访问权限和磁盘空间后重试。";
        }
    }
}
