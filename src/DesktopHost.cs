using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace WorkDesk
{
    internal static class StartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Entry = "WorkDesk";
        internal static string Executable { get { return Assembly.GetExecutingAssembly().Location; } }
        internal static string Command { get { return "\"" + Executable + "\" --tray"; } }

        public static bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && String.Equals(key.GetValue(Entry) as string, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SetEnabled(bool enabled)
        {
            if (enabled && Command.Length > 260) throw new IOException("EXE 路径过长，无法注册登录启动。");
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) throw new IOException("Windows 登录启动设置不可写入。");
                if (enabled) key.SetValue(Entry, Command, RegistryValueKind.String);
                else key.DeleteValue(Entry, false);
            }
        }
    }

    internal sealed class DesktopHost : IDisposable
    {
        private readonly Application app;
        private readonly MainWindow window;
        private readonly Forms.NotifyIcon tray;
        private Drawing.Icon icon;
        private readonly Forms.ContextMenuStrip menu;
        private readonly Drawing.Font menuFont;
        private Drawing.Bitmap openIcon;
        private readonly Drawing.Bitmap exitIcon;
        private readonly DispatcherTimer timer;
        private WorkspaceShortcutListener shortcut;
        private readonly Queue<ReminderBatch> queue = new Queue<ReminderBatch>();
        private ReminderPopup popup;
        private bool exiting;

        public DesktopHost(Application app, MainWindow window)
        {
            this.app = app;
            this.window = window;
            icon = AppearanceIcons.Create(window.State.Appearance, 32);
            menuFont = new Drawing.Font("Microsoft YaHei UI", Math.Max(16, window.State.Appearance.InterfaceSize), Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            menu = new Forms.ContextMenuStrip {
                Font = menuFont,
                Renderer = new TrayMenuRenderer(), Padding = new Forms.Padding(7),
                ImageScalingSize = new Drawing.Size(20, 20), MinimumSize = new Drawing.Size(220, 0)
            };
            openIcon = TrayMenuRenderer.Icon("\uE80F", TrayMenuRenderer.PaletteColor("Accent"));
            exitIcon = TrayMenuRenderer.Icon("\uE8AC", Drawing.ColorTranslator.FromHtml("#9D3E54"));
            AddTrayItem("打开待办笔记", openIcon, "#211A37", delegate { window.ShowWorkspace(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            AddTrayItem("退出待办笔记", exitIcon, "#9D3E54", delegate { Exit(); });
            tray = new Forms.NotifyIcon { Icon = icon ?? Drawing.SystemIcons.Application, Text = "待办笔记 · WorkDesk", ContextMenuStrip = menu };
            tray.DoubleClick += delegate { window.ShowWorkspace(); };
            window.AppearanceChanged += ChangeTrayAppearance;
            window.Closing += HideWindow;
            app.SessionEnding += SessionEnding;

            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += delegate { Tick(DateTimeOffset.Now); };
        }

        private void ChangeTrayAppearance(object sender, EventArgs e)
        {
            var next = AppearanceIcons.Create(window.State.Appearance, 32);
            tray.Icon = next;
            icon.Dispose();
            icon = next;
            var open = TrayMenuRenderer.Icon("\uE80F", TrayMenuRenderer.PaletteColor("Accent"));
            menu.Items[0].Image = open;
            menu.Items[0].ForeColor = TrayMenuRenderer.PaletteColor("Ink");
            openIcon.Dispose();
            openIcon = open;
            menu.Invalidate();
        }

        private void AddTrayItem(string label, Drawing.Image image, string color, EventHandler action)
        {
            var item = new Forms.ToolStripMenuItem(label, image, action) {
                AutoSize = false, Height = 46, Width = 220, Padding = new Forms.Padding(6),
                ForeColor = Drawing.ColorTranslator.FromHtml(color)
            };
            menu.Items.Add(item);
        }

        public void Start()
        {
            tray.Visible = true;
            shortcut = new WorkspaceShortcutListener(window, ToggleWorkspace, ShowMemos);
            if (!shortcut.Start())
                window.Banner("无法启用全局快捷键。仍可点击托盘图标打开待办笔记。");
            timer.Start();
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { Tick(DateTimeOffset.Now); }));
        }

        internal void Tick(DateTimeOffset now)
        {
            if (exiting) return;
            window.RefreshClock(now);
            window.CheckAutomaticBackup(now);
            var current = window.State;
            var rules = current.Archiving;
            bool archiving = (rules.CompletedDays > 0 || rules.OverdueDays > 0) &&
                current.Tasks.Any(item => rules.ShouldArchive(item, now.UtcDateTime));
            var next = archiving ? current.Copy() : null;
            if (archiving) next.ArchiveAgedTasks(now.UtcDateTime);
            var batch = (next ?? current).CollectReminders(now);
            if (!archiving && !batch.Any) return;
            if (next == null) next = current.Copy();
            if (batch.Any) next.MarkReminded(batch);
            if (!window.Commit(next, true)) return;
            if (archiving) window.RefreshTaskViews();
            if (batch.Any)
            {
                queue.Enqueue(batch);
                ShowNext();
            }
        }

        private void ShowNext()
        {
            while (!exiting && popup == null && queue.Count > 0)
            {
                var batch = queue.Dequeue();
                if (batch.Tasks.Length > 0)
                {
                    var active = new HashSet<string>(window.State.Tasks.Where(t => t.IsPending).Select(t => t.Id));
                    batch.Tasks = batch.Tasks.Where(t => active.Contains(t.Id)).ToArray();
                }
                if (!batch.Any) continue;
                popup = new ReminderPopup(batch, window.FontFamily, delegate(ReportKind? kind) {
                    window.ShowWorkspace();
                    return kind.HasValue ? window.OpenSummary(batch.Day, kind.Value) : window.OpenWorkbench(true);
                });
                popup.Closed += delegate { popup = null; ShowNext(); };
                popup.Show();
            }
        }

        private void HideWindow(object sender, CancelEventArgs e)
        {
            if (exiting) return;
            e.Cancel = true;
            if (!window.SaveMemo()) return;
            window.Hide();
        }

        private void ToggleWorkspace()
        {
            if (!CanUseShortcut) return;
            if (!window.IsVisible || !window.IsActive || window.WindowState == WindowState.Minimized)
                window.ShowWorkspace();
            else
                window.Close();
        }

        private bool CanUseShortcut
        {
            get { return !exiting && !ComponentDispatcher.IsThreadModal && !window.IsRecordingWorkspaceShortcut; }
        }

        private void ShowMemos()
        {
            if (!CanUseShortcut) return;
            window.ShowWorkspace();
            window.OpenMemos(true);
        }

        private void SessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            if (!window.SaveMemo()) { e.Cancel = true; return; }
            exiting = true;
        }

        internal void Exit()
        {
            if (exiting) return;
            if (!window.SaveMemo()) return;
            if (window.HasUnsavedSummary)
            {
                window.ShowWorkspace();
                if (!window.CanLeaveEditor()) return;
            }
            exiting = true;
            app.Shutdown();
        }

        public void Dispose()
        {
            exiting = true;
            if (shortcut != null) shortcut.Dispose();
            timer.Stop();
            app.SessionEnding -= SessionEnding;
            window.AppearanceChanged -= ChangeTrayAppearance;
            window.Closing -= HideWindow;
            if (popup != null) popup.Close();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            menuFont.Dispose();
            openIcon.Dispose();
            exitIcon.Dispose();
            if (icon != null) icon.Dispose();
        }
    }

    internal sealed class TrayMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public TrayMenuRenderer() { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(PaletteColor("FieldSurface"));
        }

        protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var bounds = e.TextRectangle;
            bounds.Y = 0;
            bounds.Height = e.Item.Height;
            var alignment = (e.TextFormat & ~Forms.TextFormatFlags.Bottom) |
                Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine;
            Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, e.Item.ForeColor, alignment);
        }

        protected override void OnRenderItemImage(Forms.ToolStripItemImageRenderEventArgs e)
        {
            if (e.Image == null) return;
            var bounds = e.ImageRectangle;
            bounds.Y = (e.Item.Height - bounds.Height) / 2;
            e.Graphics.DrawImage(e.Image, bounds);
        }

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using (var pen = new Drawing.Pen(PaletteColor("Line")))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            int width = e.Item.Width - 3;
            int height = e.Item.Height - 3;
            const int corner = 12;
            if (width < corner || height < corner) return;
            using (var outline = new Drawing.Drawing2D.GraphicsPath())
            using (var fill = new Drawing.SolidBrush(PaletteColor("AccentSoft")))
            {
                outline.AddArc(1, 1, corner, corner, 180, 90);
                outline.AddArc(width - corner, 1, corner, corner, 270, 90);
                outline.AddArc(width - corner, height - corner, corner, corner, 0, 90);
                outline.AddArc(1, height - corner, corner, corner, 90, 90);
                outline.CloseFigure();
                var previous = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillPath(fill, outline);
                e.Graphics.SmoothingMode = previous;
            }
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Drawing.Pen(PaletteColor("Line")))
                e.Graphics.DrawLine(pen, 7, e.Item.Height / 2, e.Item.Width - 7, e.Item.Height / 2);
        }

        internal static Drawing.Color PaletteColor(string key)
        {
            var color = AppearancePalette.Brush(key).Color;
            return Drawing.Color.FromArgb(color.R, color.G, color.B);
        }

        public static Drawing.Bitmap Icon(string glyph, Drawing.Color color)
        {
            var bitmap = new Drawing.Bitmap(16, 16);
            using (var drawing = Drawing.Graphics.FromImage(bitmap))
            using (var font = new Drawing.Font("Segoe MDL2 Assets", 13, Drawing.GraphicsUnit.Pixel))
            using (var brush = new Drawing.SolidBrush(color))
            {
                drawing.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                drawing.DrawString(glyph, font, brush, 0, 0, Drawing.StringFormat.GenericTypographic);
            }
            return bitmap;
        }
    }

    internal sealed class ReminderPopup : Window
    {
        private readonly DispatcherTimer expiration;

        public ReminderPopup(ReminderBatch batch, FontFamily font, Func<ReportKind?, bool> open)
        {
            Title = "待办笔记提醒";
            FontFamily = font;
            SetResourceReference(ForegroundProperty, "Ink");
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Width = Math.Min(366, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;

            var contents = new StackPanel();
            var header = new DockPanel();
            var close = Ui.Button("×", delegate { Close(); });
            close.Padding = new Thickness(9, 1, 9, 1);
            AutomationProperties.SetName(close, "关闭提醒");
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(Ui.Text(Title, "SectionTitle"));
            contents.Children.Add(header);

            if (batch.Tasks.Length > 0)
            {
                var now = DateTime.UtcNow;
                int overdue = 0;
                foreach (var item in batch.Tasks) if (item.IsOverdue(now)) overdue++;
                string title = overdue == 0 ? "事项即将到期" : overdue == batch.Tasks.Length ? "事项已逾期" : "事项截止提醒";
                string text = batch.Tasks.Length == 1 ? batch.Tasks[0].Title : batch.Tasks[0].Title + " 等 " + batch.Tasks.Length + " 项";
                AddNotice(contents, overdue == 0 ? StatusTone.Upcoming : StatusTone.Overdue,
                    title, text, "打开事项", delegate { return open(null); });
            }
            if (batch.Daily) AddNotice(contents, StatusTone.Pending, "日报提醒", "该写今天的工作总结了。", "写日报", delegate { return open(ReportKind.Daily); });
            if (batch.Weekly) AddNotice(contents, StatusTone.Weekly, StatusTone.Weekly.Label, "该写本周的工作总结了。", "写周报", delegate { return open(ReportKind.Weekly); });
            if (batch.Monthly) AddNotice(contents, StatusTone.Weekly, "月报提醒", "该写本月的工作总结了。", "写月报", delegate { return open(ReportKind.Monthly); });
            if (batch.Custom) AddNotice(contents, StatusTone.Weekly, "自定义总结提醒", "该写本周期的工作总结了。", "写总结", delegate { return open(ReportKind.Custom); });

            var card = Ui.Card(contents);
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.Padding = new Thickness(14);
            Content = card;
            Loaded += delegate { Position(); };
            SizeChanged += delegate { Position(); };
            expiration = new DispatcherTimer { Interval = TimeSpan.FromSeconds(24) };
            expiration.Tick += delegate {
                if (!IsMouseOver && !IsKeyboardFocusWithin) Close();
            };
            Loaded += delegate { expiration.Start(); };
            Closed += delegate { expiration.Stop(); };
        }

        private void Position()
        {
            Rect work = SystemParameters.WorkArea;
            Left = Math.Max(work.Left, work.Right - Width - 16);
            Top = Math.Max(work.Top, work.Bottom - ActualHeight - 16);
        }

        private void AddNotice(StackPanel contents, StatusTone tone, string title, string text, string action, Func<bool> open)
        {
            var card = tone.Card(new Thickness(10, 8, 8, 8));
            card.Margin = new Thickness(0, 8, 0, 0);
            var row = new DockPanel();
            var button = Ui.Button(action, delegate {
                if (!open()) return;
                contents.Children.Remove(card);
                if (contents.Children.Count == 1) Close();
            }, "Quiet");
            button.Background = tone.Badge;
            button.Foreground = tone.Text;
            button.Padding = new Thickness(9, 6, 9, 6);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            var message = new StackPanel();
            var label = Ui.Text(title);
            label.Foreground = tone.Text;
            label.FontWeight = FontWeights.SemiBold;
            message.Children.Add(label);
            var detail = Ui.Text(text.Replace('\r', ' ').Replace('\n', ' '), "Hint");
            detail.TextWrapping = TextWrapping.NoWrap;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.ToolTip = text;
            message.Children.Add(detail);
            row.Children.Add(message);
            card.Child = row;
            contents.Children.Add(card);
        }
    }
}
