using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
            summaries.Margin = new Thickness(0, 0, 0, 6);
            imports.Children.Add(summaries);
            panel.Children.Add(imports);
            panel.Children.Add(Ui.Text("支持 Markdown 和 ZIP，自动识别内嵌图片及同目录的相对图片路径。重复记录跳过，导入前可查看数量。", "Hint"));
            return Ui.Card(panel);
        }

        private void SelectImportFile(bool tasks)
        {
            var dialog = new OpenFileDialog {
                Title = tasks ? "导入事项" : "导入工作总结",
                Filter = "Markdown 或 ZIP (*.md;*.zip)|*.md;*.zip|Markdown (*.md)|*.md|ZIP (*.zip)|*.zip"
            };
            if (dialog.ShowDialog(this) == true) ImportContentFile(dialog.FileName, tasks);
        }

        internal void ImportContentFile(string file, bool tasks)
        {
            if (!CanLeaveSummary()) return;
            try
            {
                var imported = ContentImport.Read(file, tasks);
                var next = imported.Merge(state, tasks);
                string message = "新增 " + imported.Added + " 条，重复跳过 " + imported.Duplicates + " 条。\n" +
                    "缺失或无法读取的图片跳过 " + imported.MissingImages + " 张。";
                if (imported.FocusSkipped > 0) message += "\n今日重点已满，另有 " + imported.FocusSkipped + " 项仅导入事项。";
                if (imported.DetachedSubtasks > 0) message += "\n有 " + imported.DetachedSubtasks + " 项无法关联父事项，将作为普通事项导入。";
                if (imported.Added == 0) { Banner("没有可新增的记录。" + message); return; }
                var preview = new Window {
                    Owner = this, Title = tasks ? "确认导入事项" : "确认导入工作总结", Width = 470,
                    SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                    FontFamily = FontFamily, Foreground = Foreground, Background = Background, Icon = Icon
                };
                var panel = new StackPanel();
                panel.Children.Add(Ui.Text(preview.Title, "SectionTitle"));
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
                if (preview.ShowDialog() != true || !Commit(next)) return;
                RefreshTaskViews();
                Banner("导入完成。" + message);
            }
            catch (Exception ex) { Banner("导入失败：" + ex.Message); }
        }
    }
}
