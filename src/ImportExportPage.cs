using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private const string ImageExportHelp = "内嵌编码（默认）：把图片转换为 Base64 写进 Markdown，只需一个文件，移动或分享时不容易丢图。编码后的图片约为原体积的 1.33 倍，源码会比较长，部分阅读器不支持内嵌图片。\n\n独立图片：Markdown 只保留相对图片路径，图片单独存放。默认导出 ZIP，方便一起分享；选择 Markdown 时，会在旁边生成图片文件夹，移动文件时请一同带走。\n\n两种方式都能导入。ZIP 可直接导入，也可解压后导入 Markdown。找不到或无法读取的图片会跳过并提示数量。\n\n复制到剪贴板始终使用内嵌编码；HTML 始终内嵌图片，便于单文件离线查看。";

        private Border BuildImportExportCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("导入与导出", "SectionTitle"));
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var embedded = new CheckBox {
                Content = "Markdown 图片使用内嵌编码", IsChecked = !state.Appearance.SeparateExportImages,
                Style = Ui.Style("FormToggle"), VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(embedded, "Markdown 图片使用内嵌编码");
            row.Children.Add(embedded);
            var help = Ui.Button("?", delegate { new DeskPrompt(this, "图片导出方式", ImageExportHelp).ShowDialog(); }, "Quiet");
            help.Margin = new Thickness(9, 0, 0, 0);
            help.Padding = new Thickness(10, 4, 10, 4);
            help.ToolTip = ImageExportHelp;
            AutomationProperties.SetName(help, "了解两种图片导出方式");
            row.Children.Add(help);
            panel.Children.Add(row);
            var description = Ui.Text("关闭后，图片独立保存，默认导出为 Markdown 和图片 ZIP。", "Hint");
            description.Margin = new Thickness(0, 7, 0, 0);
            panel.Children.Add(description);
            var save = Ui.Button("保存导出设置", delegate {
                var next = state.Copy();
                next.Appearance = state.Appearance.Copy();
                next.Appearance.SeparateExportImages = embedded.IsChecked != true;
                if (Commit(next)) Banner("图片导出方式已保存。");
            }, "Primary");
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 12, 0, 14);
            panel.Children.Add(save);
            var imports = new WrapPanel();
            var tasks = Ui.Button("导入事项", delegate { SelectImportFile(true); });
            tasks.Margin = new Thickness(0, 0, 8, 6);
            imports.Children.Add(tasks);
            var summaries = Ui.Button("导入工作总结", delegate { SelectImportFile(false); });
            summaries.Margin = new Thickness(0, 0, 8, 6);
            imports.Children.Add(summaries);
            var exportTasks = Ui.Button("导出事项", delegate { ExportContentRange(true); });
            exportTasks.Margin = new Thickness(0, 0, 8, 6);
            imports.Children.Add(exportTasks);
            var exportSummaries = Ui.Button("导出工作总结", delegate { ExportContentRange(false); });
            exportSummaries.Margin = new Thickness(0, 0, 8, 6);
            imports.Children.Add(exportSummaries);
            var importMemos = Ui.Button("导入备忘录", delegate { SelectMemoImportFile(); });
            importMemos.Margin = new Thickness(0, 0, 8, 6);
            imports.Children.Add(importMemos);
            var exportMemos = Ui.Button("导出备忘录", delegate { ExportMemos(); });
            exportMemos.Margin = new Thickness(0, 0, 0, 6);
            imports.Children.Add(exportMemos);
            panel.Children.Add(imports);
            panel.Children.Add(Ui.Text("支持 Markdown 和 ZIP，自动识别内嵌图片及同目录的相对图片路径。重复记录跳过，导入前可查看数量。", "Hint"));
            return Ui.Card(panel);
        }

        private void ExportContentRange(bool tasks)
        {
            var now = DateTimeOffset.Now;
            var range = new ContentExportDialog(this, tasks, now.Date);
            if (range.ShowDialog() != true) return;
            try
            {
                if (tasks)
                {
                    var items = state.Tasks.Concat(state.ArchivedTasks()).Where(item =>
                        range.Includes(item.CreatedUtc.HasValue ? (DateTime?)item.CreatedUtc.Value.ToLocalTime().Date : null)).ToArray();
                    if (items.Length == 0)
                    {
                        ShowEmptyTaskExportNotice();
                        return;
                    }
                    var markdown = MarkdownExport.Plan(state, now, new HashSet<string>(items.Select(item => item.Id)));
                    ExportFile("事项清单-" + WorkState.PeriodKey(now.Date, false), ReportFormats,
                        file => MarkdownExport.WriteWithImages(store, file.FileName, markdown,
                            MarkdownExport.TaskImages(items), state.Appearance.SeparateExportImages));
                }
                else
                {
                    var reports = state.Summaries.Where(report =>
                        (!range.Kind.HasValue || range.Kind.Value == report.EffectiveKind) && range.IncludesReport(report)).ToArray();
                    if (reports.Length == 0) { Banner("所选范围没有可导出的工作总结。"); return; }
                    ExportSummaries(reports, range.Kind.HasValue ? ReportName(range.Kind.Value) : "工作总结");
                }
            }
            catch (Exception ex) { Banner("导出失败：" + ex.Message); }
        }

        private void ShowEmptyTaskExportNotice()
        {
            const string title = "没有可导出的事项";
            var icon = new TextBlock {
                Text = "\uE783", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 19,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
            var badge = new Border {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 13, 0),
                Child = icon, VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentSoft");

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(title, "SectionTitle"));
            var message = Ui.Text("试试选择其他时间范围，比如「所有」。", "Hint");
            message.Margin = new Thickness(0, 5, 0, 0);
            text.Children.Add(message);

            var panel = new DockPanel();
            DockPanel.SetDock(badge, Dock.Left);
            panel.Children.Add(badge);
            panel.Children.Add(text);

            var card = Ui.Card(panel);
            card.Focusable = true;
            card.Margin = new Thickness(12);
            card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.22 };
            AutomationProperties.SetName(card, title);
            var popup = new Popup {
                Child = card, PlacementTarget = this, Placement = PlacementMode.Center,
                AllowsTransparency = true, StaysOpen = false
            };
            var previousFocus = Keyboard.FocusedElement;
            popup.Opened += delegate { card.Focus(); };
            popup.Closed += delegate { if (IsActive && previousFocus != null) Keyboard.Focus(previousFocus); };
            card.MouseLeftButtonDown += delegate { popup.IsOpen = false; };
            card.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                popup.IsOpen = false;
            };
            popup.IsOpen = true;
        }

        private void SelectImportFile(bool tasks)
        {
            var dialog = new OpenFileDialog {
                Title = tasks ? "导入事项" : "导入工作总结",
                Filter = "Markdown 或 ZIP (*.md;*.zip)|*.md;*.zip|Markdown (*.md)|*.md|ZIP (*.zip)|*.zip"
            };
            if (dialog.ShowDialog(this) == true) ImportContentFile(dialog.FileName, tasks);
        }

        private void SelectMemoImportFile()
        {
            var dialog = new OpenFileDialog {
                Title = "导入备忘录",
                Filter = "Markdown 或 ZIP (*.md;*.zip)|*.md;*.zip|Markdown (*.md)|*.md|ZIP (*.zip)|*.zip"
            };
            if (dialog.ShowDialog(this) == true) ImportMemoFile(dialog.FileName);
        }

        internal void ImportMemoFile(string file)
        {
            if (!CanLeaveEditor()) return;
            try
            {
                int missingImages;
                var memos = ContentImport.ReadMemos(file, out missingImages);
                var beforePreview = state;
                int added;
                var next = ContentImport.MergeMemos(beforePreview, memos, out added);
                if (added == 0) { Banner(MemoImportMessage(memos.Count, added, missingImages)); return; }
                if (!ConfirmContentImport("确认导入备忘录", MemoImportMessage(memos.Count, added, missingImages))) return;
                if (!ReferenceEquals(beforePreview, state)) next = ContentImport.MergeMemos(state, memos, out added);
                if (added != 0 && !Commit(next)) return;
                if (page == DeskPage.Memo) RefreshMemoHistory();
                Banner("导入完成。" + MemoImportMessage(memos.Count, added, missingImages));
            }
            catch (Exception ex) { Banner("导入失败：" + ex.Message); }
        }

        private static string MemoImportMessage(int total, int added, int missingImages)
        {
            string message = "新增 " + added + " 条备忘录，重复跳过 " + (total - added) + " 条。";
            return missingImages == 0 ? message : message + "\n缺失或无法读取的图片跳过 " + missingImages + " 张。";
        }

        private void ExportMemos()
        {
            if (!state.Memos.Any()) { Banner("没有可导出的备忘录。"); return; }
            var images = MarkdownExport.MemoImages(state.Memos).ToArray();
            bool separate = state.Appearance.SeparateExportImages;
            const string markdown = "Markdown (*.md)|*.md";
            const string zip = "Markdown 压缩包 (*.zip)|*.zip";
            ExportFile("备忘录-" + WorkState.PeriodKey(DateTime.Today, false),
                separate && images.Length > 0 ? zip + "|" + markdown : markdown + "|" + zip,
                dialog => MarkdownExport.WriteWithImages(store, dialog.FileName, MarkdownExport.Memos(state.Memos), images, separate));
        }

        internal void ImportContentFile(string file, bool tasks)
        {
            if (!CanLeaveEditor()) return;
            try
            {
                var imported = ContentImport.Read(file, tasks);
                var next = imported.Merge(state, tasks);
                string message = "新增 " + imported.Added + " 条，重复跳过 " + imported.Duplicates + " 条。\n" +
                    "缺失或无法读取的图片跳过 " + imported.MissingImages + " 张。";
                if (imported.FocusSkipped > 0) message += "\n今日重点已满，另有 " + imported.FocusSkipped + " 项仅导入事项。";
                if (imported.DetachedSubtasks > 0) message += "\n有 " + imported.DetachedSubtasks + " 项无法关联父事项，将作为普通事项导入。";
                if (imported.Added == 0) { Banner("没有可新增的记录。" + message); return; }
                if (!ConfirmContentImport(tasks ? "确认导入事项" : "确认导入工作总结", message) || !Commit(next)) return;
                RefreshTaskViews();
                Banner("导入完成。" + message);
            }
            catch (Exception ex) { Banner("导入失败：" + ex.Message); }
        }

        private bool ConfirmContentImport(string title, string message)
        {
            var preview = new Window {
                Owner = this, Title = title, Width = 470,
                SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                FontFamily = FontFamily, Foreground = Foreground, Background = Background, Icon = Icon
            };
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text(title, "SectionTitle"));
            var body = Ui.Text(message);
            body.TextWrapping = TextWrapping.Wrap;
            body.Margin = new Thickness(0, 12, 0, 16);
            panel.Children.Add(body);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            buttons.Children.Add(Ui.Button("确认导入", delegate { preview.DialogResult = true; }, "Primary"));
            panel.Children.Add(buttons);
            var card = Ui.Card(panel);
            card.Margin = new Thickness(12);
            preview.Content = card;
            return preview.ShowDialog() == true;
        }
    }
}
