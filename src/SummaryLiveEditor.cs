using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace WorkDesk
{
    [Flags]
    internal enum SummaryFormat
    {
        None = 0, Bold = 1, Italic = 2, Underline = 4, Strike = 8,
        Link = 16, Heading = 32, Bullets = 64, Numbering = 128, Checklist = 256
    }

    internal sealed partial class SummaryEditor
    {
        private const string HeadingPattern = @"^#{1,6} ";
        private const string BulletPattern = @"^[-+*] (?!\[[ xX]\] )";
        private const string NumberPattern = @"^\d+[.)] ";
        private const string TaskPattern = @"^(?: {2})?[-+*] \[[ xX]\] ";
        private const string LinePattern = HeadingPattern + "|" + TaskPattern + "|" + BulletPattern + "|" + NumberPattern;
        private const string LinkPattern = @"\[(?<label>(?:\\.|[^\]\\])+)\]\((?<url>(?:\\.|[^()\\]|\([^()]*\))+)\)";
        private const string EscapablePunctuation = MarkdownExport.EscapablePunctuation;
        private const string EscapedPunctuation = @"\\" + EscapablePunctuation;
        private const string UnescapedBackslash = @"\\(?!" + EscapablePunctuation + ")";
        private const string InlineContent = "(?:" + EscapedPunctuation + "|" + UnescapedBackslash + @"|[^\\])+?";
        private static readonly Regex LiveInline = new Regex(
            "(?<escaped>" + EscapedPunctuation + ")|(?<image>" + SummaryImage.Reference + ")|" + LinkPattern +
            @"|\*\*\*(?<both>" + InlineContent + @")\*\*\*|\*\*(?<bold>" + InlineContent + @")\*\*(?!\*)" +
            @"|\*(?<italic>(?:" + EscapedPunctuation + "|" + UnescapedBackslash + @"|[^*\\])+?)\*|<u>(?<underline>" + InlineContent +
            @")</u>|~~(?<strike>.+?)~~");

        private static readonly object EscapedRun = new object();

        internal bool IsLive { get; private set; }
        internal event EventHandler FormattingChanged;

        internal SummaryFormat ActiveFormatting()
        {
            if (IsLive)
            {
                var format = CommonLineFormat(SelectedLiveLines().Select(LivePrefix));
                if (Equals(Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold)) format |= SummaryFormat.Bold;
                if (Equals(Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic)) format |= SummaryFormat.Italic;
                var decorations = Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                format |= DecorationFormat(decorations);
                for (var inline = Selection.Start.Parent as Inline; inline != null; inline = inline.Parent as Inline)
                    if (Selection.End.CompareTo(inline.ContentEnd) <= 0) format |= DecorationFormat(inline.TextDecorations);
                if (CurrentLink != null) format |= SummaryFormat.Link;
                return format;
            }

            var lines = MarkdownLineStarts();
            int first = MarkdownLineIndex(lines);
            var active = CommonLineFormat(SelectedMarkdownLines(lines, first).Select(LineStartText));
            var start = lines[first];
            var end = first + 1 < lines.Count ? lines[first + 1] : Document.ContentEnd;
            if (Selection.End.CompareTo(end) > 0) return active;
            string text = new TextRange(start, end).Text.TrimEnd('\r', '\n');
            int selectionStart = new TextRange(start, Selection.Start).Text.Length;
            int selectionEnd = new TextRange(start, Selection.End).Text.Length;
            return active | SourceInlineFormatting(text, selectionStart, selectionEnd, 0);
        }

        private static SummaryFormat CommonLineFormat(IEnumerable<string> prefixes)
        {
            var formats = prefixes.Select(prefix =>
                Regex.IsMatch(prefix, HeadingPattern) ? SummaryFormat.Heading :
                Regex.IsMatch(prefix, TaskPattern) ? SummaryFormat.Checklist :
                Regex.IsMatch(prefix, BulletPattern) ? SummaryFormat.Bullets :
                Regex.IsMatch(prefix, NumberPattern) ? SummaryFormat.Numbering : SummaryFormat.None);
            var values = formats.Distinct().Take(2).ToArray();
            return values.Length == 1 ? values[0] : SummaryFormat.None;
        }

        private static SummaryFormat DecorationFormat(TextDecorationCollection decorations)
        {
            var format = SummaryFormat.None;
            foreach (var decoration in decorations ?? Enumerable.Empty<TextDecoration>())
            {
                if (decoration.Location == TextDecorationLocation.Underline) format |= SummaryFormat.Underline;
                if (decoration.Location == TextDecorationLocation.Strikethrough) format |= SummaryFormat.Strike;
            }
            return format;
        }

        private static SummaryFormat SourceInlineFormatting(string text, int start, int end, int depth)
        {
            if (depth >= 6) return SummaryFormat.None;
            var pending = SummaryFormat.None;
            if (start == end && start >= 0 && start <= text.Length)
            {
                string before = text.Substring(0, start);
                string after = text.Substring(start);
                if (before.EndsWith("***", StringComparison.Ordinal) && after.StartsWith("***", StringComparison.Ordinal))
                    pending = SummaryFormat.Bold | SummaryFormat.Italic;
                else if (before.EndsWith("**", StringComparison.Ordinal) && after.StartsWith("**", StringComparison.Ordinal))
                    pending = SummaryFormat.Bold;
                else if (before.EndsWith("*", StringComparison.Ordinal) && after.StartsWith("*", StringComparison.Ordinal) &&
                    !before.EndsWith("**", StringComparison.Ordinal) && !after.StartsWith("**", StringComparison.Ordinal))
                    pending = SummaryFormat.Italic;
                else if (before.EndsWith("<u>", StringComparison.Ordinal) && after.StartsWith("</u>", StringComparison.Ordinal))
                    pending = SummaryFormat.Underline;
                else if (before.EndsWith("~~", StringComparison.Ordinal) && after.StartsWith("~~", StringComparison.Ordinal))
                    pending = SummaryFormat.Strike;
            }
            foreach (Match match in LiveInline.Matches(text))
            {
                if (start < match.Index || end > match.Index + match.Length ||
                    (start == end && (start == match.Index || end == match.Index + match.Length))) continue;
                var group = match.Groups["label"];
                var format = SummaryFormat.Link;
                if (!group.Success)
                {
                    group = match.Groups["both"];
                    format = SummaryFormat.Bold | SummaryFormat.Italic;
                }
                if (!group.Success) { group = match.Groups["bold"]; format = SummaryFormat.Bold; }
                if (!group.Success) { group = match.Groups["italic"]; format = SummaryFormat.Italic; }
                if (!group.Success) { group = match.Groups["underline"]; format = SummaryFormat.Underline; }
                if (!group.Success) { group = match.Groups["strike"]; format = SummaryFormat.Strike; }
                if (!group.Success) return pending;
                return pending | format | SourceInlineFormatting(group.Value, start - group.Index, end - group.Index, depth + 1);
            }
            return pending;
        }

        internal void SwitchMode()
        {
            var images = new List<SummaryImage>();
            string markdown = ReadMarkdown(images);
            IsUndoEnabled = false;
            try
            {
                IsLive = !IsLive;
                Document = new FlowDocument();
                SetDocumentStyle();
                ReplaceMarkdown(markdown, images);
            }
            finally { IsUndoEnabled = true; }
        }

        internal void ToggleStyle(string open, string close)
        {
            if (!IsLive) ToggleMarkdown(open, close);
            else
            {
                Focus();
                ToggleLiveStyle(open);
            }
            if (FormattingChanged != null) FormattingChanged(this, EventArgs.Empty);
        }

        private void ToggleLiveStyle(string open)
        {
            if (open == "**")
                Selection.ApplyPropertyValue(TextElement.FontWeightProperty,
                    Equals(Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold) ? FontWeights.Normal : FontWeights.Bold);
            else if (open == "*")
                Selection.ApplyPropertyValue(TextElement.FontStyleProperty,
                    Equals(Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic) ? FontStyles.Normal : FontStyles.Italic);
            else
            {
                var current = Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                var decorations = current == null ? new TextDecorationCollection() : current.Clone();
                var decoration = open == "<u>" ? TextDecorations.Underline[0] : TextDecorations.Strikethrough[0];
                var existing = decorations.FirstOrDefault(item => item.Location == decoration.Location);
                if (existing == null) decorations.Add(decoration);
                else decorations.Remove(existing);
                Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, decorations);
            }
        }

        internal string LinkLabel
        {
            get { return CurrentLink == null ? Selection.Text.Trim() : new TextRange(CurrentLink.ContentStart, CurrentLink.ContentEnd).Text; }
        }

        internal string LinkAddress
        {
            get { return CurrentLink == null ? "" : (string)CurrentLink.Tag; }
        }

        private Hyperlink CurrentLink
        {
            get
            {
                if (!IsLive || Selection.Start.Paragraph != Selection.End.Paragraph) return null;
                var inline = Selection.Start.Parent as Inline;
                while (inline != null && !(inline is Hyperlink)) inline = inline.Parent as Inline;
                var link = inline as Hyperlink;
                return link != null && Selection.End.CompareTo(link.ContentEnd) <= 0 ? link : null;
            }
        }

        internal void InsertSummaryLink(string label, string address)
        {
            Focus();
            address = address.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29");
            var link = CurrentLink;
            LockCurrentUndoUnit();
            BeginChange();
            try
            {
                if (link != null) Selection.Select(link.ElementStart, link.ElementEnd);
                if (Selection.Start.Paragraph != Selection.End.Paragraph || Selection.Text.Contains("\n") || SelectedImage() != null)
                    Selection.Select(Selection.End, Selection.End);
                Selection.Text = "";
                if (IsLive)
                {
                    link = CreateLink(address, CaretPosition);
                    link.Inlines.Add(new Run(label));
                    CaretPosition = link.ElementEnd.GetInsertionPosition(LogicalDirection.Forward) ?? link.ElementEnd;
                }
                else CaretPosition.InsertTextInRun("[" + EscapeLinkLabel(label) + "](" + address + ")");
            }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        private static Hyperlink CreateLink(string address, TextPointer insertion = null)
        {
            var link = insertion == null ? new Hyperlink() : new Hyperlink(new Run(), insertion);
            link.Tag = address;
            link.ToolTip = address;
            link.TextDecorations = null;
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentInk");
            return link;
        }

        private static string EscapeLinkLabel(string label)
        {
            return label.Replace(@"\", @"\\").Replace("[", @"\[").Replace("]", @"\]");
        }

        internal void ToggleHeading() { ToggleLineStyle("## ", HeadingPattern); }
        internal void ToggleBullets() { ToggleLineStyle("- ", BulletPattern); }
        internal void ToggleNumbering() { ToggleLineStyle("1. ", NumberPattern); }
        internal void ToggleChecklist() { ToggleLineStyle("- [ ] ", TaskPattern); }

        private static string NumberedPrefix(string prefix, int index)
        {
            return prefix == "1. " ? (index + 1).ToString(CultureInfo.InvariantCulture) + ". " : prefix;
        }

        private void LoadLive(string markdown, Dictionary<string, SummaryImage> images)
        {
            foreach (string line in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var paragraph = new Paragraph();
                Document.Blocks.Add(paragraph);
                string prefix = Regex.Match(line, LinePattern).Value;
                SetLivePrefix(paragraph, prefix);
                RenderInlines(paragraph.Inlines, line.Substring(prefix.Length), images, 0);
                string rendered = WriteLiveLine(paragraph, null);
                if (rendered != line) paragraph.Tag = Tuple.Create(rendered, line);
            }
        }

        private static string LivePrefix(Paragraph paragraph)
        {
            var marker = paragraph.Inlines.FirstInline as InlineUIContainer;
            return marker == null ? "" : marker.Tag as string ?? "";
        }

        private void SetLivePrefix(Paragraph paragraph, string prefix)
        {
            if (LivePrefix(paragraph).Length != 0)
            {
                var old = paragraph.Inlines.FirstInline;
                new TextRange(old.ElementStart, old.ElementEnd).Text = "";
            }
            SetHeadingSize(paragraph, prefix);
            paragraph.Margin = new Thickness(prefix.StartsWith("  ", StringComparison.Ordinal) ? 24 : 0, 0, 0, 0);
            if (prefix.Length == 0) return;
            FrameworkElement visual;
            if (Regex.IsMatch(prefix, TaskPattern))
            {
                int checkIndex = prefix.Length - 3;
                bool done = prefix[checkIndex] != ' ';
                var check = new CheckBox { IsChecked = done, Margin = new Thickness(0, 0, 5, 0) };
                AutomationProperties.SetName(check, "总结任务复选框");
                check.Click += delegate {
                    check.IsChecked = done;
                    LockCurrentUndoUnit();
                    BeginChange();
                    try { SetLivePrefix(paragraph, prefix.Substring(0, checkIndex) + (done ? " " : "x") + "] "); }
                    finally { EndChange(); }
                    LockCurrentUndoUnit();
                    Focus();
                };
                visual = check;
            }
            else if (prefix[0] == '#')
            {
                visual = new Border { Width = 0, Height = 0 };
            }
            else visual = new TextBlock { Text = Regex.IsMatch(prefix, BulletPattern) ? "•  " : prefix };
            new InlineUIContainer(visual, paragraph.ContentStart) { Tag = prefix, BaselineAlignment = BaselineAlignment.Baseline };
        }

        private void UpdateHeadingSizes()
        {
            if (!IsLive) return;
            foreach (var paragraph in Document.Blocks.OfType<Paragraph>())
                SetHeadingSize(paragraph, LivePrefix(paragraph));
        }

        private void SetHeadingSize(Paragraph paragraph, string prefix)
        {
            double size = Document.FontSize;
            if (prefix.StartsWith("#"))
            {
                double heading = size * (1 + (8 - prefix.Length) * 0.1);
                if (paragraph.FontSize != heading) paragraph.FontSize = heading;
            }
            else if (paragraph.FontSize != size) paragraph.ClearValue(TextElement.FontSizeProperty);
        }

        private IEnumerable<Paragraph> SelectedLiveLines()
        {
            return Document.Blocks.OfType<Paragraph>().Where(line =>
                line.ContentEnd.CompareTo(Selection.Start) >= 0 &&
                (line == Selection.Start.Paragraph || line.ContentStart.CompareTo(Selection.End) < 0));
        }

        private void ToggleLiveLines(string prefix, string pattern)
        {
            var lines = SelectedLiveLines().ToArray();
            bool remove = lines.All(line => Regex.IsMatch(LivePrefix(line), pattern));
            LockCurrentUndoUnit();
            BeginChange();
            try
            {
                for (int i = 0; i < lines.Length; i++)
                    if (remove || !Regex.IsMatch(LivePrefix(lines[i]), pattern) || prefix == "1. ")
                        SetLivePrefix(lines[i], remove ? "" : NumberedPrefix(prefix, i));
            }
            finally { EndChange(); }
            LockCurrentUndoUnit();
        }

        private void RenderInlines(InlineCollection inlines, string text, Dictionary<string, SummaryImage> images, int depth)
        {
            int position = 0;
            if (depth < 6)
            {
                foreach (Match match in LiveInline.Matches(text))
                {
                    AppendText(inlines, text.Substring(position, match.Index - position));
                    position = match.Index + match.Length;
                    if (match.Groups["escaped"].Success)
                    {
                        inlines.Add(new Run(match.Value.Substring(1)) { Tag = EscapedRun });
                        continue;
                    }
                    if (match.Groups["image"].Success)
                    {
                        AppendImages(inlines, match.Value, images);
                        continue;
                    }
                    Span span = new Span();
                    string content;
                    if (match.Groups["url"].Success)
                    {
                        span = CreateLink(match.Groups["url"].Value);
                        content = match.Groups["label"].Value;
                    }
                    else if (match.Groups["both"].Success)
                    {
                        span.FontWeight = FontWeights.Bold;
                        span.FontStyle = FontStyles.Italic;
                        content = match.Groups["both"].Value;
                    }
                    else if (match.Groups["bold"].Success)
                    {
                        span.FontWeight = FontWeights.Bold;
                        content = match.Groups["bold"].Value;
                    }
                    else if (match.Groups["italic"].Success)
                    {
                        span.FontStyle = FontStyles.Italic;
                        content = match.Groups["italic"].Value;
                    }
                    else if (match.Groups["underline"].Success)
                    {
                        span.TextDecorations = TextDecorations.Underline;
                        content = match.Groups["underline"].Value;
                    }
                    else
                    {
                        span.TextDecorations = TextDecorations.Strikethrough;
                        content = match.Groups["strike"].Value;
                    }
                    RenderInlines(span.Inlines, content, images, depth + 1);
                    inlines.Add(span);
                }
            }
            AppendText(inlines, text.Substring(position));
        }

        private static string ReadLiveLine(Paragraph paragraph, List<SummaryImage> images)
        {
            string rendered = WriteLiveLine(paragraph, images);
            var original = paragraph.Tag as Tuple<string, string>;
            return original != null && rendered == original.Item1 ? original.Item2 : rendered;
        }

        private static string WriteLiveLine(Paragraph paragraph, List<SummaryImage> images)
        {
            var text = new StringBuilder();
            int active = 0;
            WriteLiveInlines(paragraph.Inlines, text, images, 0, ref active);
            WriteStyle(text, ref active, 0);
            return text.ToString();
        }

        private static void WriteLiveInlines(InlineCollection inlines, StringBuilder text, List<SummaryImage> images,
            int inheritedDecorations, ref int active, bool linkLabel = false)
        {
            foreach (var inline in inlines)
            {
                int decorations = inheritedDecorations | (int)DecorationFormat(inline.TextDecorations);
                var link = inline as Hyperlink;
                var span = inline as Span;
                var figure = inline as InlineUIContainer;
                var run = inline as Run;
                if (link != null)
                {
                    WriteStyle(text, ref active, 0);
                    var label = new StringBuilder();
                    int labelStyle = 0;
                    WriteLiveInlines(link.Inlines, label, images, decorations, ref labelStyle, true);
                    WriteStyle(label, ref labelStyle, 0);
                    if (label.Length != 0) text.Append('[').Append(label).Append("](").Append(link.Tag).Append(')');
                }
                else if (span != null) WriteLiveInlines(span.Inlines, text, images, decorations, ref active, linkLabel);
                else if (inline is LineBreak || (figure != null && figure.Tag is string))
                {
                    WriteStyle(text, ref active, 0);
                    text.Append(inline is LineBreak ? "\n" : (string)figure.Tag);
                }
                else if ((run != null && run.Text.Length != 0) || (figure != null && figure.Tag is SummaryImage))
                {
                    int style = decorations | (inline.FontWeight == FontWeights.Bold ? 1 : 0) |
                        (inline.FontStyle == FontStyles.Italic ? 2 : 0);
                    WriteStyle(text, ref active, style);
                    if (run != null)
                    {
                        if (run.Tag == EscapedRun) text.Append(MarkdownExport.Escape(run.Text));
                        else text.Append(linkLabel ? EscapeLinkLabel(run.Text) : run.Text);
                    }
                    else
                    {
                        var attachment = (SummaryImage)figure.Tag;
                        text.Append(attachment.Marker);
                        if (images != null && !images.Any(image => image.Id == attachment.Id)) images.Add(attachment);
                    }
                }
            }
        }

        private static readonly string[] StyleOpen = { "<u>", "~~", "**", "*" };
        private static readonly string[] StyleClose = { "</u>", "~~", "**", "*" };
        private static readonly int[] StyleBits = { 4, 8, 1, 2 };

        private static void WriteStyle(StringBuilder text, ref int current, int next)
        {
            int changed = current ^ next;
            if (changed == 0) return;
            int first = Array.FindIndex(StyleBits, bit => (changed & bit) != 0);
            for (int i = StyleBits.Length - 1; i >= first; i--)
                if ((current & StyleBits[i]) != 0) text.Append(StyleClose[i]);
            for (int i = first; i < StyleBits.Length; i++)
                if ((next & StyleBits[i]) != 0) text.Append(StyleOpen[i]);
            current = next;
        }
    }
}
