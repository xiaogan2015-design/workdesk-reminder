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

        private Border BuildSummaryPaper(SummaryEditor editor)
        {
            var paper = new Border { Style = Ui.Style("SummaryPaper") };
            SetPaperBackground(paper);
            var panel = new DockPanel();
            paper.Child = panel;
            var content = new Grid();
            content.Children.Add(editor);

            var tools = new WrapPanel();
            tools.Children.Add(SummaryTool("B", "粗体", "粗体（Ctrl+B）", delegate { editor.ToggleMarkdown("**", "**"); },
                new TextBlock { Text = "B", FontWeight = FontWeights.Bold }));
            tools.Children.Add(SummaryTool("I", "斜体", "斜体（Ctrl+I）", delegate { editor.ToggleMarkdown("*", "*"); },
                new TextBlock { Text = "I", FontStyle = FontStyles.Italic }));
            tools.Children.Add(SummaryTool("U", "下划线", "下划线（Ctrl+U）", delegate { editor.ToggleMarkdown("<u>", "</u>"); },
                new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline }));
            tools.Children.Add(SummaryTool("S", "删除线", "删除线", delegate { editor.ToggleMarkdown("~~", "~~"); },
                new TextBlock { Text = "S", TextDecorations = TextDecorations.Strikethrough }));
            tools.Children.Add(SummaryTool("列表", "项目符号", "添加或移除项目符号", delegate { editor.ToggleMarkdownBullets(); }));
            tools.Children.Add(SummaryTool("插图", "从文件插入图片", "从本机选择图片", delegate {
                var dialog = new OpenFileDialog {
                    Title = "插入图片", Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"
                };
                if (dialog.ShowDialog(this) == true) editor.InsertImageFile(dialog.FileName);
            }));
            tools.Children.Add(SummaryTool("粘贴图片", "粘贴图片", "从剪贴板粘贴截图（Ctrl+V）", delegate { editor.PasteImage(true); }));

            var view = new WrapPanel { Margin = new Thickness(5, 0, 0, 0) };
            var colors = new ComboBox { ItemsSource = PaperNames, SelectedIndex = paperColor, MinWidth = 85, MinHeight = 29,
                Margin = new Thickness(0, 0, 6, 0) };
            colors.ToolTip = "编辑纸色";
            AutomationProperties.SetName(colors, "编辑纸色");
            colors.SelectionChanged += delegate {
                if (colors.SelectedIndex < 0) return;
                paperColor = colors.SelectedIndex;
                SetPaperBackground(paper);
            };
            view.Children.Add(colors);

            SummaryEditor preview = null;
            var toggle = new Button { Content = "预览", Style = Ui.Style("Quiet") };
            toggle.Padding = new Thickness(9, 5, 9, 5);
            toggle.Click += delegate {
                if (preview == null)
                {
                    var images = new List<SummaryImage>();
                    string markup = editor.ReadMarkdown(images);
                    preview = new SummaryEditor(new WorkSummary { Text = markup, Images = images }, Banner, true) {
                        Style = Ui.Style("SummarySurface")
                    };
                    AutomationProperties.SetName(preview, "总结格式预览");
                    editor.Visibility = Visibility.Collapsed;
                    content.Children.Add(preview);
                    tools.IsEnabled = false;
                    toggle.Content = "返回编辑";
                }
                else
                {
                    content.Children.Remove(preview);
                    preview = null;
                    editor.Visibility = Visibility.Visible;
                    tools.IsEnabled = true;
                    toggle.Content = "预览";
                    editor.Focus();
                }
            };
            view.Children.Add(toggle);

            var bar = new WrapPanel();
            bar.Children.Add(tools);
            bar.Children.Add(view);
            var footer = new Border {
                Child = bar, Padding = new Thickness(7, 6, 7, 6), BorderBrush = AppearancePalette.Brush("Line"),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            panel.Children.Add(content);
            return paper;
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
            button.Margin = new Thickness(0, 0, 4, 2);
            button.ToolTip = hint;
            if (glyph != null) button.Content = glyph;
            AutomationProperties.SetName(button, name);
            return button;
        }
    }
}
