using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] PaperNames = { "跟随配色", "暖黄", "清白" };
        private static readonly string[] PaperColors = { null, "#FFF7DF", "#FFFFFF" };
        private int paperColor;
        private bool summaryLive = true;

        private Border BuildSummaryPaper(SummaryEditor editor)
        {
            var paper = new Border { Style = Ui.Style("SummaryPaper") };
            SetPaperBackground(paper);
            var panel = new DockPanel();
            paper.Child = panel;
            var content = new Grid();
            content.Children.Add(editor);
            var tools = new WrapPanel();
            var formatButtons = new Dictionary<SummaryFormat, Button>();
            Action<SummaryFormat, Button> addFormat = delegate(SummaryFormat format, Button button) {
                formatButtons.Add(format, button);
                tools.Children.Add(button);
            };
            addFormat(SummaryFormat.Heading, SummaryTool("H", "标题", "添加或移除标题", delegate { editor.ToggleHeading(); }));
            addFormat(SummaryFormat.Bold, SummaryTool("B", "粗体", "粗体（Ctrl+B）", delegate { editor.ToggleStyle("**", "**"); },
                new TextBlock { Text = "B", FontWeight = FontWeights.Bold }));
            addFormat(SummaryFormat.Italic, SummaryTool("I", "斜体", "斜体（Ctrl+I）", delegate { editor.ToggleStyle("*", "*"); },
                new TextBlock { Text = "I", FontStyle = FontStyles.Italic }));
            addFormat(SummaryFormat.Underline, SummaryTool("U", "下划线", "下划线（Ctrl+U）", delegate { editor.ToggleStyle("<u>", "</u>"); },
                new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline }));
            addFormat(SummaryFormat.Strike, SummaryTool("S", "删除线", "删除线", delegate { editor.ToggleStyle("~~", "~~"); },
                new TextBlock { Text = "S", TextDecorations = TextDecorations.Strikethrough }));
            addFormat(SummaryFormat.Link, SummaryTool("链接", "链接", "插入或编辑链接", delegate { EditSummaryLink(editor); }));
            addFormat(SummaryFormat.Bullets, SummaryTool("列表", "项目符号", "添加或移除项目符号", delegate { editor.ToggleBullets(); }));
            addFormat(SummaryFormat.Numbering, SummaryTool("编号", "编号列表", "添加或移除编号列表", delegate { editor.ToggleNumbering(); }));
            addFormat(SummaryFormat.Checklist, SummaryTool("☑", "任务清单", "添加或移除任务复选框", delegate { editor.ToggleChecklist(); }));
            tools.Children.Add(SummaryTool("插图", "从文件插入图片", "从本机选择图片", delegate {
                var dialog = new OpenFileDialog {
                    Title = "插入图片", Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"
                };
                if (dialog.ShowDialog(this) == true) editor.InsertImageFile(dialog.FileName);
            }));
            tools.Children.Add(SummaryTool("粘贴图片", "粘贴图片", "从剪贴板粘贴截图（Ctrl+V）", delegate { editor.PasteImage(true); }));

            var colors = new ComboBox { ItemsSource = PaperNames, SelectedIndex = paperColor, MinWidth = 85, MinHeight = 29,
                Margin = new Thickness(5, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
            colors.ToolTip = "编辑纸色";
            AutomationProperties.SetName(colors, "编辑纸色");
            colors.SelectionChanged += delegate {
                if (colors.SelectedIndex < 0) return;
                paperColor = colors.SelectedIndex;
                SetPaperBackground(paper);
            };
            tools.Children.Add(colors);

            var live = new RadioButton { Content = "实时状态", GroupName = "SummaryEditMode", IsChecked = editor.IsLive,
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var markdown = new RadioButton { Content = "MD 编辑状态", GroupName = "SummaryEditMode", IsChecked = !editor.IsLive,
                VerticalContentAlignment = VerticalAlignment.Center };
            var modes = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 2, 4, 2) };
            modes.Children.Add(live);
            modes.Children.Add(markdown);
            tools.Children.Add(modes);

            Action updateFormats = delegate {
                SummaryFormat active = editor.ActiveFormatting();
                foreach (var item in formatButtons)
                    SetSummaryToolActive(item.Value, (active & item.Key) != 0);
            };
            editor.SelectionChanged += delegate { updateFormats(); };
            editor.TextChanged += delegate { updateFormats(); };
            editor.FormattingChanged += delegate { updateFormats(); };
            updateFormats();
            RoutedEventHandler switchMode = delegate {
                if ((live.IsChecked == true) == editor.IsLive) return;
                editor.SwitchMode();
                summaryLive = editor.IsLive;
                editor.Focus();
                updateFormats();
            };
            live.Checked += switchMode;
            markdown.Checked += switchMode;

            var footer = new Border {
                Child = tools, Padding = new Thickness(7, 6, 7, 6), BorderBrush = AppearancePalette.Brush("Line"),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            panel.Children.Add(content);
            return paper;
        }

        private void EditSummaryLink(SummaryEditor editor)
        {
            var dialog = new Window {
                Title = "工作总结链接", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 390, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false
            };
            var content = new StackPanel { Margin = new Thickness(18) };
            var label = new TextBox { Text = editor.LinkLabel };
            var address = new TextBox { Text = editor.LinkAddress };
            AutomationProperties.SetName(label, "链接文字");
            AutomationProperties.SetName(address, "链接地址");
            Ui.Label(content, "链接文字", label);
            Ui.Label(content, "链接地址", address);
            var save = Ui.Button("确定", delegate { dialog.DialogResult = true; }, "Primary");
            save.IsDefault = true;
            save.IsEnabled = !String.IsNullOrWhiteSpace(address.Text);
            address.TextChanged += delegate { save.IsEnabled = !String.IsNullOrWhiteSpace(address.Text); };
            var cancel = Ui.Button("取消", delegate { dialog.DialogResult = false; }, "Quiet");
            cancel.IsCancel = true;
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            content.Children.Add(actions);
            dialog.Content = content;
            dialog.Loaded += delegate { address.Focus(); address.SelectAll(); };
            if (dialog.ShowDialog() == true)
            {
                string url = address.Text.Trim();
                editor.InsertSummaryLink(String.IsNullOrWhiteSpace(label.Text) ? url : label.Text.Trim(), url);
            }
        }

        private void SetPaperBackground(Border paper)
        {
            if (paperColor == 0) paper.SetResourceReference(Border.BackgroundProperty, "FieldSurface");
            else paper.Background = Ui.Color(PaperColors[paperColor]);
        }

        private static Button SummaryTool(string text, string name, string hint, RoutedEventHandler click, TextBlock glyph = null)
        {
            var button = Ui.Button(text, click);
            button.Padding = new Thickness(8, 5, 8, 5);
            button.Margin = new Thickness(0, 2, 4, 2);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.ToolTip = hint;
            if (glyph != null) button.Content = glyph;
            AutomationProperties.SetName(button, name);
            return button;
        }

        private static void SetSummaryToolActive(Button button, bool active)
        {
            if ((AutomationProperties.GetItemStatus(button) == "已应用") == active) return;
            AutomationProperties.SetItemStatus(button, active ? "已应用" : "");
            if (active)
            {
                button.SetResourceReference(Button.BackgroundProperty, "AccentSoft");
                button.SetResourceReference(Button.BorderBrushProperty, "FocusLine");
                button.SetResourceReference(Button.ForegroundProperty, "AccentInk");
            }
            else
            {
                button.ClearValue(Button.BackgroundProperty);
                button.ClearValue(Button.BorderBrushProperty);
                button.ClearValue(Button.ForegroundProperty);
            }
        }
    }
}
