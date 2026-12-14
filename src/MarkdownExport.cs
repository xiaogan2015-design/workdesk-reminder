using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkDesk
{
    internal static class MarkdownExport
    {
        internal const string EscapablePunctuation = @"[\\\x60*_{}\[\]()#+\-.!|><&]";
        private static readonly Regex Punctuation = new Regex(EscapablePunctuation);
        private static readonly Regex SummaryPunctuation = new Regex(
            @"(?<plain>(?<=[\p{L}\p{N}])(?:[._]|-+)(?=[\p{L}\p{N}]))|" + EscapablePunctuation);

        public static string Plan(WorkState state, DateTimeOffset now, ISet<string> included = null)
        {
            var output = new StringBuilder("# 事项清单\n\n");
            AppendPlan(output, state, now, "##", included);
            return output.ToString();
        }

        public static string Summary(bool weekly, DateTime date, string body)
        {
            return "# " + SummaryTitle(weekly, date) + "\n\n" + WithFinalNewline(body);
        }

        public static string Summary(ReportKind kind, DateTime date, string body, int customDays)
        {
            return "# " + SummaryTitle(kind, date, customDays) + "\n\n" + WithFinalNewline(body);
        }

        public static string CompletedItems(IEnumerable<WorkItem> items)
        {
            var ordered = items.OrderBy(item => item.CompletedUtc).ToArray();
            var parentsInReport = new HashSet<string>(ordered.Where(item => item.ParentId == null).Select(item => item.Id));
            var children = ordered.Where(item => item.ParentId != null && parentsInReport.Contains(item.ParentId))
                .ToLookup(item => item.ParentId);
            var lines = new List<string>();
            foreach (var item in ordered)
            {
                if (item.ParentId != null && parentsInReport.Contains(item.ParentId)) continue;
                lines.Add(CompletedItem(item, ""));
                lines.AddRange(children[item.Id].Select(child => CompletedItem(child, "  ")));
            }
            return String.Join("\n", lines);
        }

        private static string CompletedItem(WorkItem item, string indent)
        {
            var line = indent + "- [x] " + EscapeSummaryText(Normalize(item.Title).Replace('\n', ' '));
            if (String.IsNullOrWhiteSpace(item.Notes)) return line;
            string continuation = "\n" + indent + "  ";
            return line + continuation + EscapeDetail(Normalize(item.Notes), EscapeSummaryText).Replace("\n", continuation);
        }

        public static IEnumerable<SummaryImage> TaskImages(IEnumerable<WorkItem> items)
        {
            return items.Where(item => item.Images != null).SelectMany(item => item.Images)
                .GroupBy(image => image.Id).Select(group => group.First());
        }

        private static string EscapeDetail(string text, Func<string, string> escape)
        {
            var output = new StringBuilder();
            int start = 0;
            foreach (Match match in SummaryImage.Reference.Matches(text))
            {
                output.Append(escape(text.Substring(start, match.Index - start))).Append(match.Value);
                start = match.Index + match.Length;
            }
            return output.Append(escape(text.Substring(start))).ToString();
        }

        public static string Archive(WorkState state, DateTimeOffset now)
        {
            var output = new StringBuilder("# 待办笔记备份\n\n导出日期：");
            output.Append(WorkState.PeriodKey(now.Date, false)).Append("\n\n");
            if (state.Memos.Any()) AppendMemos(output, state.Memos);
            output.Append("## 事项清单\n\n");
            AppendPlan(output, state, now, "###");
            output.Append("## 工作总结\n\n");
            AppendSummaries(output, state.Summaries.OrderBy(s => s.EffectiveKind).ThenByDescending(s => s.Period), "###");
            if (state.Summaries.Count == 0) output.Append("暂无总结。\n");
            return output.ToString();
        }

        internal static string Memos(IEnumerable<Memo> memos)
        {
            var output = new StringBuilder();
            AppendMemos(output, memos);
            return output.ToString();
        }

        private static void AppendMemos(StringBuilder output, IEnumerable<Memo> memos)
        {
            output.Append("## 备忘录\n\n");
            foreach (var memo in memos.OrderByDescending(item => item.UpdatedUtc))
            {
                output.Append("### 备忘录");
                if (!String.IsNullOrEmpty(memo.Title)) output.Append(" · ").Append(memo.Title);
                output.Append("\n<!-- workdesk-memo:").Append(memo.Id).Append(' ')
                    .Append(memo.UpdatedUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                if (memo.Images != null && memo.Images.Count > 0) output.Append(" images");
                output.Append(" -->\n\n");
                foreach (string line in Normalize(memo.Text).Split('\n')) output.Append("> ").Append(line).Append('\n');
                output.Append('\n');
            }
        }

        internal static IEnumerable<SummaryImage> MemoImages(IEnumerable<Memo> memos)
        {
            return memos.Where(memo => memo.Images != null).SelectMany(memo => memo.Images);
        }

        public static void WriteSummaries(StateStore store, string file, WorkSummary[] reports, bool separateImages = false)
        {
            if (reports.Length == 0) return;
            var output = new StringBuilder();
            if (reports.Length > 1) output.Append("# 工作总结\n\n");
            AppendSummaries(output, reports.OrderBy(s => s.EffectiveKind).ThenBy(s => s.Period), reports.Length == 1 ? "#" : "##");
            WriteWithImages(store, file, output.ToString(), ReportImages(reports), separateImages);
        }

        public static IEnumerable<SummaryImage> ReportImages(IEnumerable<WorkSummary> reports)
        {
            return reports.Where(summary => summary.Images != null).SelectMany(summary => summary.Images);
        }

        public static string ReportTitle(WorkSummary summary)
        {
            return SummaryTitle(summary.EffectiveKind, DateTime.ParseExact(summary.Period, "yyyy-MM-dd", CultureInfo.InvariantCulture), summary.SpanDays);
        }

        private static void AppendSummaries(StringBuilder output, IEnumerable<WorkSummary> summaries, string heading)
        {
            foreach (var summary in summaries)
                output.Append(heading).Append(' ').Append(ReportTitle(summary)).Append("\n\n")
                    .Append(WithFinalNewline(summary.Text)).Append('\n');
        }

        public static string SummaryTitle(bool weekly, DateTime date)
        {
            if (!weekly) return "日报 · " + WorkState.PeriodKey(date, false);
            var first = WorkState.WeekStart(date);
            var last = first.AddDays(Math.Min(6, (DateTime.MaxValue.Date - first).Days));
            return "周报 · " + WorkState.PeriodKey(first, false) + " 至 " + WorkState.PeriodKey(last, false);
        }

        public static string SummaryTitle(ReportKind kind, DateTime date, int customDays)
        {
            if (kind == ReportKind.Daily || kind == ReportKind.Weekly) return SummaryTitle(kind == ReportKind.Weekly, date);
            if (kind == ReportKind.Monthly)
            {
                var first = new DateTime(date.Year, date.Month, 1);
                return "月报 · " + Period(first) + " 至 " + Period(new DateTime(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month)));
            }
            return "自定义总结 · " + Period(date) + (customDays > 0 ? " 至 " + Period(date.AddDays(customDays - 1)) : "");
        }

        private static string Period(DateTime date) { return WorkState.PeriodKey(date, false); }

        public static void Write(StateStore store, string file, string data)
        {
            store.WriteExport(file, output => WriteText(output, data));
        }

        public static string WithEmbeddedImages(string data, IEnumerable<SummaryImage> images)
        {
            return WithImageLinks(data, IndexImages(images), DataUrl);
        }

        private static Dictionary<string, SummaryImage> IndexImages(IEnumerable<SummaryImage> images)
        {
            return images.GroupBy(image => image.Id).ToDictionary(group => group.Key, group => group.First());
        }

        private static string DataUrl(SummaryImage image)
        {
            return "data:image/png;base64," + image.Png.Replace(" ", "").Replace("\r", "").Replace("\n", "").Replace("\t", "");
        }

        private static string WithImageLinks(string data, Dictionary<string, SummaryImage> images, Func<SummaryImage, string> address)
        {
            if (images.Count == 0) return data;
            return SummaryImage.Reference.Replace(data, match => {
                SummaryImage image;
                return images.TryGetValue(match.Groups[1].Value, out image) ? "![截图](" + address(image) + ")" : match.Value;
            });
        }

        public static void WriteWithImages(StateStore store, string file, string data, IEnumerable<SummaryImage> images, bool separateImages = false)
        {
            var attachments = IndexImages(images);
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".md":
                    if (separateImages && attachments.Count > 0) WriteSeparateMarkdown(store, file, data, attachments);
                    else Write(store, file, WithImageLinks(data, attachments, DataUrl));
                    break;
                case ".html":
                    WriteHtml(store, file, data, attachments);
                    break;
                case ".zip":
                    WriteZip(store, file, data, attachments);
                    break;
                default:
                    throw new IOException("请使用 .md、.html 或 .zip 扩展名。");
            }
        }

        private static void WriteSeparateMarkdown(StateStore store, string file, string data, Dictionary<string, SummaryImage> images)
        {
            string folder = ImageFolder(images.Keys);
            string directory = Path.GetDirectoryName(Path.GetFullPath(file));
            foreach (var image in images.Values)
            {
                if (!StateStore.IsFileId(image.Id)) throw new InvalidDataException("图片标识无效。");
                string target = Path.Combine(directory, folder, image.Id + ".png");
                byte[] png = image.ReadPng();
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                store.WriteExport(target, output => output.Write(png, 0, png.Length));
            }
            Write(store, file, WithImageLinks(data, images, image => "./" + folder + "/" + image.Id + ".png"));
        }

        private static void WriteZip(StateStore store, string file, string data, Dictionary<string, SummaryImage> images)
        {
            string folder = ImageFolder(images.Keys);
            string markdown = WithImageLinks(data, images, image => "./" + folder + "/" + image.Id + ".png");
            store.WriteExport(file, output => {
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8))
                {
                    using (var document = archive.CreateEntry(Path.GetFileNameWithoutExtension(file) + ".md").Open())
                        WriteText(document, markdown);
                    foreach (var image in images.Values)
                    {
                        byte[] png = image.ReadPng();
                        using (var entry = archive.CreateEntry(folder + "/" + image.Id + ".png", CompressionLevel.NoCompression).Open())
                            entry.Write(png, 0, png.Length);
                    }
                }
            });
        }

        private static void WriteHtml(StateStore store, string file, string data, Dictionary<string, SummaryImage> images)
        {
            store.WriteExport(file, output => {
                using (var writer = new StreamWriter(output, new UTF8Encoding(false), 1024, true))
                {
                    writer.Write("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
                    writer.Write("<title>待办笔记 · 工作记录</title><style>body{background:#f5f5fb;color:#211a37;font:16px/1.65 'Segoe UI','Microsoft YaHei UI',sans-serif;margin:0;padding:24px}main{max-width:900px;margin:auto;background:white;border:1px solid #e8e4f1;border-radius:14px;padding:clamp(16px,4vw,32px);white-space:pre-wrap;overflow-wrap:anywhere}img{max-width:100%;height:auto;display:block;margin:.65em 0;border-radius:8px}</style></head><body><main>");
                    int start = 0;
                    foreach (Match match in SummaryImage.Reference.Matches(data))
                    {
                        SummaryImage image;
                        if (!images.TryGetValue(match.Groups[1].Value, out image)) continue;
                        writer.Write(WebUtility.HtmlEncode(data.Substring(start, match.Index - start)));
                        writer.Write("<img alt=\"截图\" src=\"");
                        writer.Write(DataUrl(image));
                        writer.Write("\">");
                        start = match.Index + match.Length;
                    }
                    writer.Write(WebUtility.HtmlEncode(data.Substring(start)));
                    writer.Write("</main></body></html>");
                }
            });
        }

        private static void WriteText(Stream output, string data)
        {
            using (var writer = new StreamWriter(output, new UTF8Encoding(false), 1024, true)) writer.Write(data);
        }

        private static string ImageFolder(IEnumerable<string> ids)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(String.Concat(ids.OrderBy(id => id, StringComparer.Ordinal)));
            using (var hash = SHA256.Create())
                return "workdesk-images-" + BitConverter.ToString(hash.ComputeHash(bytes), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        private static void AppendPlan(StringBuilder output, WorkState state, DateTimeOffset now, string heading, ISet<string> included = null)
        {
            var focus = state.FocusItems(now.Date);
            var quadrants = new[] { "待判断", "重要且紧急", "重要不紧急", "紧急不重要", "不重要不紧急" };
            foreach (var group in new[] { TaskFilter.Pending, TaskFilter.Completed, TaskFilter.Suspended, TaskFilter.Archived })
            {
                var items = state.FilterTasks(group, now).Where(item => included == null || included.Contains(item.Id)).ToArray();
                if ((group == TaskFilter.Archived || group == TaskFilter.Suspended) && items.Length == 0) continue;
                string label = group == TaskFilter.Archived ? "已归档" : group == TaskFilter.Suspended ? "已挂起" :
                    group == TaskFilter.Completed ? "已完成" : "待处理";
                output.Append(heading).Append(' ').Append(label).Append("\n\n");
                foreach (var item in items)
                {
                    output.Append(!item.Suspended && item.CompletedUtc.HasValue ? "- [x] " : "- [ ] ").Append(Escape(Normalize(item.Title).Replace('\n', ' '))).Append('\n');
                    output.Append("  - 事项标识：").Append(item.Id).Append('\n');
                    if (item.ParentId != null) output.Append("  - 父事项标识：").Append(item.ParentId).Append('\n');
                    if (item.GroupName != null) output.Append("  - 分组：").Append(Escape(item.GroupName)).Append('\n');
                    output.Append("  - 状态：").Append(item.Suspended ? "已挂起" : item.CompletedUtc.HasValue ? "已完成" : "待处理").Append('\n');
                    int focusIndex = Array.FindIndex(focus, task => task.Id == item.Id);
                    output.Append("  - 今日重点：").Append(focusIndex >= 0 ? "是" : "否")
                        .Append("（").Append(WorkState.PeriodKey(now.Date, false)).Append("）").Append('\n');
                    if (focusIndex >= 0) output.Append("  - 今日重点顺序：").Append(focusIndex + 1).Append('\n');
                    output.Append("  - 四象限：").Append(quadrants[(int)item.Quadrant]).Append('\n');
                    output.Append("  - 提前提醒分钟数：").Append(item.LeadMinutes.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    output.Append("  - 已提醒：").Append(item.ReminderShown ? "是" : "否").Append('\n');
                    output.Append("  - 暂停自动归档：").Append(item.AutoArchivePaused ? "是" : "否").Append('\n');
                    if (item.CreatedUtc.HasValue)
                    {
                        output.Append("  - 创建时间：").Append(LocalTime(item.CreatedUtc.Value, "yyyy-MM-dd HH:mm:ss")).Append('\n');
                        output.Append("  - 创建时间 UTC：").Append(item.CreatedUtc.Value.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                    }
                    if (item.DueUtc.HasValue)
                    {
                        output.Append("  - 截止时间：").Append(LocalTime(item.DueUtc.Value, "yyyy-MM-dd HH:mm")).Append('\n');
                        output.Append("  - 截止时间 UTC：").Append(item.DueUtc.Value.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                    }
                    else output.Append("  - 截止时间：无\n");
                    if (item.CompletedUtc.HasValue)
                    {
                        output.Append("  - 完成时间：").Append(LocalTime(item.CompletedUtc.Value, "yyyy-MM-dd HH:mm:ss")).Append('\n');
                        output.Append("  - 完成时间 UTC：").Append(item.CompletedUtc.Value.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                    }
                    if (item.ArchivedUtc.HasValue)
                    {
                        output.Append("  - 归档时间：").Append(LocalTime(item.ArchivedUtc.Value, "yyyy-MM-dd HH:mm:ss")).Append('\n');
                        output.Append("  - 归档时间 UTC：").Append(item.ArchivedUtc.Value.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                    }
                    if (!String.IsNullOrWhiteSpace(item.Notes))
                    {
                        output.Append("  - 事项详情：");
                        string[] lines = Normalize(item.Notes).Split('\n');
                        output.Append(EscapeDetail(lines[0], Escape)).Append('\n');
                        foreach (string line in lines.Skip(1)) output.Append("    ").Append(EscapeDetail(line, Escape)).Append('\n');
                    }
                }
                if (items.Length == 0) output.Append("暂无事项。\n");
                output.Append('\n');
            }
        }

        private static string LocalTime(DateTime utc, string format)
        {
            return utc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
        }

        private static string Normalize(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n'); }

        private static string WithFinalNewline(string text)
        {
            var normalized = Normalize(text);
            return normalized.EndsWith("\n", StringComparison.Ordinal) ? normalized : normalized + "\n";
        }

        internal static string Escape(string text)
        {
            return Punctuation.Replace(text, @"\$0");
        }

        private static string EscapeSummaryText(string text)
        {
            return SummaryPunctuation.Replace(text, match => match.Groups["plain"].Success ? match.Value : @"\" + match.Value);
        }
    }
}
