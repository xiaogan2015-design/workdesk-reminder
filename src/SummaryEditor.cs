using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WorkDesk
{
    internal sealed partial class SummaryEditor : RichTextBox
    {
        private readonly Action<string> feedback;

        public SummaryEditor(WorkSummary saved, Action<string> feedback, bool live = false, bool readOnly = false)
        {
            this.feedback = feedback;
            MinHeight = 250;
            AcceptsReturn = true;
            AllowDrop = false;
            IsDocumentEnabled = true;
            IsReadOnly = readOnly;
            Ui.UseEditorFont(this);
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            SetDocumentStyle();
            IsLive = live;
            Load(saved == null ? "" : saved.Text, saved == null ? null : saved.Images);
            Loaded += delegate { UpdateHeadingSizes(); };
            if (readOnly) return;
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                if (e.Key == Key.C)
                {
                    var selectedImage = SelectedImage();
                    if (selectedImage == null) return;
                    CopyImage(selectedImage);
                }
                else if (e.Key == Key.B) ToggleStyle("**", "**");
                else if (e.Key == Key.I) ToggleStyle("*", "*");
                else if (e.Key == Key.U) ToggleStyle("<u>", "</u>");
                else return;
                e.Handled = true;
            };
            CommandManager.AddPreviewCanExecuteHandler(this, delegate(object sender, CanExecuteRoutedEventArgs e) {
                if (e.Command == EditingCommands.ToggleBullets || e.Command == EditingCommands.ToggleNumbering)
                {
                    e.CanExecute = false;
                    e.Handled = true;
                    return;
                }
                if (e.Command != ApplicationCommands.Paste || IsReadOnly) return;
                try
                {
                    if (!Clipboard.ContainsImage()) return;
                    e.CanExecute = true;
                    e.Handled = true;
                }
                catch (System.Runtime.InteropServices.ExternalException) { }
            });
            CommandManager.AddPreviewExecutedHandler(this, delegate(object sender, ExecutedRoutedEventArgs e) {
                if (e.Command == ApplicationCommands.Paste && PasteImage(false)) e.Handled = true;
            });
            DataObject.AddPastingHandler(this, delegate(object sender, DataObjectPastingEventArgs e) {
                if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) e.FormatToApply = DataFormats.UnicodeText;
                else if (e.SourceDataObject.GetDataPresent(DataFormats.Text)) e.FormatToApply = DataFormats.Text;
                else e.CancelCommand();
            });
        }

        private void SetDocumentStyle()
        {
            Document.PagePadding = new Thickness(0);
            Document.SetResourceReference(FlowDocument.FontSizeProperty, "EditorSize");
            Document.SetResourceReference(FlowDocument.FontFamilyProperty, "EditorFont");
            Document.Resources.Add(typeof(Paragraph), new Style(typeof(Paragraph)) {
                Setters = { new Setter(Paragraph.MarginProperty, new Thickness(0)) }
            });
        }

        private void ToggleMarkdown(string open, string close)
        {
            Focus();
            bool empty = Selection.IsEmpty;
            var start = Selection.Start.GetPositionAtOffset(0, LogicalDirection.Backward);
            var end = Selection.End.GetPositionAtOffset(0, LogicalDirection.Forward);
            LockCurrentUndoUnit();
            BeginChange();
            try
            {
                if (empty)
                {
                    var run = new Run(open + close, CaretPosition);
                    CaretPosition = run.ContentStart.GetPositionAtOffset(open.Length, LogicalDirection.Forward);
                }
                else if (Selection.Text.Length >= open.Length + close.Length &&
                    start.GetTextInRun(LogicalDirection.Forward).StartsWith(open, StringComparison.Ordinal) &&
                    end.GetTextInRun(LogicalDirection.Backward).EndsWith(close, StringComparison.Ordinal))
                {
                    new TextRange(end.GetPositionAtOffset(-close.Length), end).Text = "";
                    new TextRange(start, start.GetPositionAtOffset(open.Length)).Text = "";
                    Selection.Select(start, end);
                }
                else
                {
                    end.InsertTextInRun(close);
                    start.InsertTextInRun(open);
                    Selection.Select(start, end);
                }
            }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        internal void ToggleLineStyle(string prefix, string pattern)
        {
            Focus();
            if (IsLive)
            {
                ToggleLiveLines(prefix, pattern);
                return;
            }
            var lines = MarkdownLineStarts();
            var selected = SelectedMarkdownLines(lines, MarkdownLineIndex(lines)).ToArray();
            var matches = selected.Select(line => Regex.Match(LineStartText(line), pattern)).ToArray();
            bool remove = matches.All(match => match.Success);
            LockCurrentUndoUnit();
            BeginChange();
            try
            {
                for (int index = selected.Length - 1; index >= 0; index--)
                {
                    var line = selected[index];
                    if (remove)
                    {
                        var content = line.GetInsertionPosition(LogicalDirection.Forward);
                        new TextRange(content, content.GetPositionAtOffset(matches[index].Length)).Text = "";
                    }
                    else if (!matches[index].Success)
                    {
                        var current = Regex.Match(LineStartText(line), LinePattern);
                        if (current.Success)
                        {
                            var content = line.GetInsertionPosition(LogicalDirection.Forward);
                            new TextRange(content, content.GetPositionAtOffset(current.Length)).Text = "";
                        }
                        line.InsertTextInRun(NumberedPrefix(prefix, index));
                    }
                }
            }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        private static string LineStartText(TextPointer line)
        {
            return line.GetInsertionPosition(LogicalDirection.Forward).GetTextInRun(LogicalDirection.Forward);
        }

        private List<TextPointer> MarkdownLineStarts()
        {
            var lines = new List<TextPointer>();
            foreach (var paragraph in Document.Blocks.OfType<Paragraph>())
            {
                lines.Add(paragraph.ContentStart);
                lines.AddRange(paragraph.Inlines.OfType<LineBreak>().Select(line => line.ElementEnd));
            }
            if (lines.Count == 0) lines.Add(CaretPosition);
            return lines;
        }

        private int MarkdownLineIndex(List<TextPointer> lines)
        {
            return Math.Max(0, lines.FindLastIndex(line => line.CompareTo(Selection.Start) <= 0));
        }

        private IEnumerable<TextPointer> SelectedMarkdownLines(List<TextPointer> lines, int first)
        {
            return lines.Skip(first).TakeWhile((line, index) => index == 0 || line.CompareTo(Selection.End) < 0);
        }

        internal void InsertImageFile(string path)
        {
            try
            {
                using (var input = File.OpenRead(path))
                {
                    var image = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                    InsertImage(image.Frames[0]);
                }
            }
            catch (Exception ex) { feedback("图片插入失败。" + ex.Message); }
        }

        public bool PasteImage(bool explicitRequest)
        {
            try
            {
                if (!Clipboard.ContainsImage())
                {
                    if (explicitRequest) feedback("剪贴板里没有图片。请先截屏或复制图片。");
                    return false;
                }
                var image = Clipboard.GetImage();
                if (image == null) throw new IOException("无法读取剪贴板图像。");
                InsertImage(image);
                return true;
            }
            catch (Exception ex)
            {
                feedback("图片粘贴失败。" + ex.Message);
                return true;
            }
        }

        internal void InsertImage(BitmapSource bitmap)
        {
            bitmap = SummaryImageCodec.RestoreScreenshotOpacity(bitmap);
            double scale = (double)SummaryImage.MaxEdge / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            if (scale < 1) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
            var attachment = new SummaryImage {
                Id = Guid.NewGuid().ToString("N"), Png = SummaryImageCodec.Encode(bitmap), AlphaChecked = true
            };

            var figure = MakeFigure(attachment);
            Focus();
            LockCurrentUndoUnit();
            BeginChange();
            try
            {
                Selection.Text = "";
                var inline = new InlineUIContainer(figure, CaretPosition) { Tag = attachment };
                CaretPosition = inline.ElementEnd.GetInsertionPosition(LogicalDirection.Forward) ?? inline.ElementEnd;
            }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        public string ReadMarkdown(List<SummaryImage> images = null)
        {
            var text = new StringBuilder();
            bool first = true;
            foreach (var paragraph in Document.Blocks.OfType<Paragraph>())
            {
                if (!first) text.Append('\n');
                if (IsLive) text.Append(ReadLiveLine(paragraph, images));
                else AppendInlines(paragraph.Inlines, text, images);
                first = false;
            }
            return text.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static void AppendInlines(InlineCollection inlines, StringBuilder text, List<SummaryImage> images)
        {
            foreach (var inline in inlines)
            {
                var run = inline as Run;
                var span = inline as Span;
                var figure = inline as InlineUIContainer;
                if (run != null) text.Append(run.Text);
                else if (inline is LineBreak) text.Append('\n');
                else if (span != null) AppendInlines(span.Inlines, text, images);
                else if (figure != null && figure.Tag is SummaryImage)
                {
                    var attachment = (SummaryImage)figure.Tag;
                    text.Append(attachment.Marker);
                    if (images != null && !images.Any(image => image.Id == attachment.Id)) images.Add(attachment);
                }
            }
        }

        internal void ReplaceMarkdown(string markdown, List<SummaryImage> images)
        {
            LockCurrentUndoUnit();
            BeginChange();
            try { Load(markdown, images); CaretPosition = Document.ContentEnd; }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        private void Load(string markdown, List<SummaryImage> images)
        {
            Document.Blocks.Clear();
            var byId = (images ?? new List<SummaryImage>()).ToDictionary(image => image.Id);
            if (IsLive)
            {
                LoadLive(markdown, byId);
                return;
            }
            var paragraph = new Paragraph();
            Document.Blocks.Add(paragraph);
            AppendImages(paragraph.Inlines, markdown, byId);
        }

        private void AppendImages(InlineCollection inlines, string markdown, Dictionary<string, SummaryImage> images)
        {
            int position = 0;
            foreach (Match match in SummaryImage.Reference.Matches(markdown))
            {
                SummaryImage attachment;
                if (!images.TryGetValue(match.Groups[1].Value, out attachment)) continue;
                AppendText(inlines, markdown.Substring(position, match.Index - position));
                inlines.Add(new InlineUIContainer(MakeFigure(attachment)) { Tag = attachment });
                position = match.Index + match.Length;
            }
            AppendText(inlines, markdown.Substring(position));
        }

        private static void AppendText(InlineCollection inlines, string text)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) inlines.Add(new LineBreak());
                if (lines[i].Length > 0) inlines.Add(new Run(lines[i]));
            }
        }

        private Border MakeFigure(SummaryImage attachment)
        {
            var figure = new Border {
                CornerRadius = new CornerRadius(8), Background = AppearancePalette.Brush("FieldSurface"), BorderBrush = AppearancePalette.Brush("FieldLine"),
                BorderThickness = new Thickness(1), Padding = new Thickness(5), Margin = new Thickness(2, 4, 4, 4),
                Cursor = Cursors.Hand, ToolTip = "双击查看原图"
            };
            AutomationProperties.SetName(figure, "总结截图");
            try
            {
                var source = Decode(attachment, 640);
                figure.Child = new Image { Source = source, MaxWidth = 264, MaxHeight = 164, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            }
            catch (IOException) { figure.Child = Ui.Text("图片预览不可用", "Hint"); }
            catch (NotSupportedException) { figure.Child = Ui.Text("图片预览不可用", "Hint"); }

            var context = new ContextMenu();
            var copy = new MenuItem { Header = "复制图片" };
            copy.Click += delegate { CopyImage(attachment); };
            var view = new MenuItem { Header = "查看原图" };
            view.Click += delegate { ShowOriginalImage(attachment); };
            var remove = new MenuItem { Header = "移除图片" };
            remove.Click += delegate {
                var parent = figure.Parent as InlineUIContainer;
                if (parent != null) new TextRange(parent.ElementStart, parent.ElementEnd).Text = "";
            };
            context.Items.Add(copy);
            if (!IsReadOnly) context.Items.Add(remove);
            context.Items.Add(view);
            figure.ContextMenu = context;
            figure.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e) {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    ShowOriginalImage(attachment);
                    return;
                }
                if (IsReadOnly) return;
                var inline = figure.Parent as InlineUIContainer;
                if (inline == null) return;
                Focus();
                Selection.Select(inline.ElementStart, inline.ElementEnd);
                e.Handled = true;
            }), true);
            figure.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                context.PlacementTarget = figure;
                context.IsOpen = true;
                e.Handled = true;
            };
            return figure;
        }

        private void ShowOriginalImage(SummaryImage attachment)
        {
            BitmapSource bitmap;
            try { bitmap = Decode(attachment, 0); }
            catch (Exception ex) { feedback("无法打开原图。" + ex.Message); return; }

            var picture = new Image {
                Source = bitmap, Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(picture, "原图");
            var scroll = new ScrollViewer {
                Content = picture, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12)
            };
            var viewer = new Window {
                Owner = Window.GetWindow(this), ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = String.Format("原图 · {0} × {1}", bitmap.PixelWidth, bitmap.PixelHeight),
                Width = Math.Min(1100, SystemParameters.WorkArea.Width * 0.9),
                Height = Math.Min(820, SystemParameters.WorkArea.Height * 0.9),
                UseLayoutRounding = true, Content = scroll
            };
            viewer.SetResourceReference(BackgroundProperty, "Canvas");
            Action sizeAtActualPixels = delegate {
                var dpi = VisualTreeHelper.GetDpi(viewer);
                picture.Width = bitmap.PixelWidth / dpi.DpiScaleX;
                picture.Height = bitmap.PixelHeight / dpi.DpiScaleY;
            };
            viewer.Loaded += delegate { sizeAtActualPixels(); };
            viewer.DpiChanged += delegate { sizeAtActualPixels(); };
            viewer.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                viewer.Close();
            };
            viewer.ShowDialog();
        }

        private SummaryImage SelectedImage()
        {
            if (!Selection.IsEmpty)
            {
                for (var position = Selection.Start; position != null && position.CompareTo(Selection.End) < 0;
                    position = position.GetNextContextPosition(LogicalDirection.Forward))
                {
                    var inline = position.GetAdjacentElement(LogicalDirection.Forward) as InlineUIContainer;
                    if (inline != null && inline.Tag is SummaryImage && Selection.End.CompareTo(inline.ElementEnd) >= 0)
                        return (SummaryImage)inline.Tag;
                }
            }
            return null;
        }

        private void CopyImage(SummaryImage attachment)
        {
            try { Clipboard.SetImage(Decode(attachment, 0)); feedback("已复制图片。"); }
            catch (Exception ex) { feedback("无法复制图片。" + ex.Message); }
        }

        private static BitmapSource Decode(SummaryImage attachment, int width)
        {
            using (var stream = new MemoryStream(attachment.ReadPng()))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = width;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
    }
}
