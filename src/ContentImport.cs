using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WorkDesk
{
    internal sealed class ContentImport
    {
        private const int MaxDocumentBytes = 256 * 1024 * 1024;
        private const int MaxArchiveBytes = 512 * 1024 * 1024;
        private static readonly Regex ImageLink = new Regex(@"(?<!\\)!\[[^\]\r\n]*\]\((?<source>data:image/[a-zA-Z0-9.+-]+;base64,[A-Za-z0-9+/=\s]+|<[^>\r\n]+>|(?:[^()\r\n]|\([^()\r\n]*\))+)\)",
            RegexOptions.None, TimeSpan.FromSeconds(30));
        private static readonly Regex TaskLine = new Regex(@"^- \[(?<done>[ xX])\] (?<title>.+)$");
        private static readonly Regex ReportHeading = new Regex(@"^#{1,6} (?<type>日报|周报|月报|自定义总结) · (?<date>\d{4}-\d{2}-\d{2})(?: 至 (?<end>\d{4}-\d{2}-\d{2}))?$", RegexOptions.Multiline);
        private static readonly Regex MemoMetadata = new Regex(@"^<!-- workdesk-memo:([0-9a-f]{32}) ([^ ]+)( images)? -->$");
        private static readonly string[] Quadrants = { "待判断", "重要且紧急", "重要不紧急", "紧急不重要", "不重要不紧急" };
        internal readonly List<WorkItem> Tasks = new List<WorkItem>();
        internal readonly List<WorkSummary> Summaries = new List<WorkSummary>();
        private readonly Dictionary<string, int> focusOrder = new Dictionary<string, int>();
        internal int MissingImages;
        internal int Duplicates;
        internal int DetachedSubtasks;
        internal int FocusSkipped;
        internal int Added;

        internal static ContentImport Read(string file, bool tasks)
        {
            var result = new ContentImport();
            ReadMarkdownFiles(file, (text, readImage) => result.Parse(text, tasks, readImage));
            if ((tasks ? result.Tasks.Count : result.Summaries.Count) == 0 && result.MissingImages == 0)
                throw new InvalidDataException(tasks ? "没有找到事项清单。请选择导出的事项 Markdown 或 ZIP。" : "没有找到日报或周报。总结标题需包含类型和日期，例如「# 日报 · 2026-12-02」。");
            return result;
        }

        internal static List<Memo> ReadMemos(string file, out int missingImages)
        {
            var memos = new List<Memo>();
            var result = new ContentImport();
            ReadMarkdownFiles(file, (text, readImage) => {
                string[] lines = NormalizeMarkdown(text).Split('\n');
                const string heading = "### 备忘录";
                const string titled = heading + " · ";
                for (int i = 1; i < lines.Length; i++)
                {
                    string titleLine = lines[i - 1];
                    if (titleLine != heading && !titleLine.StartsWith(titled, StringComparison.Ordinal)) continue;
                    if (!lines[i].StartsWith("<!-- workdesk-memo:", StringComparison.Ordinal)) continue;
                    var metadata = MemoMetadata.Match(lines[i]);
                    DateTime updated;
                    if (!metadata.Success ||
                        !DateTime.TryParseExact(metadata.Groups[2].Value, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out updated) ||
                        updated == default(DateTime))
                        throw new InvalidDataException("备忘录的标识或更新时间无效。");
                    int body = i + 1;
                    if (body < lines.Length && lines[body].Length == 0) body++;
                    var content = new List<string>();
                    while (body < lines.Length && (lines[body] == ">" || lines[body].StartsWith("> ", StringComparison.Ordinal)))
                    {
                        content.Add(lines[body] == ">" ? "" : lines[body].Substring(2));
                        body++;
                    }
                    if (content.Count == 0) throw new InvalidDataException("备忘录正文格式无效。");
                    var images = new List<SummaryImage>();
                    string bodyText = String.Join("\n", content);
                    if (metadata.Groups[3].Success) bodyText = result.ImportImages(bodyText, readImage, images);
                    memos.Add(new Memo { Id = metadata.Groups[1].Value,
                        Title = titleLine == heading ? "" : titleLine.Substring(titled.Length).Trim(),
                        Text = bodyText, UpdatedUtc = updated.ToUniversalTime(), Images = images.Count == 0 ? null : images });
                    i = body - 1;
                }
            });
            if (memos.Count == 0) throw new InvalidDataException("没有找到备忘录。请选择待办笔记导出的备忘录 Markdown 或 ZIP。");
            missingImages = result.MissingImages;
            return memos;
        }

        internal static WorkState MergeMemos(WorkState state, IEnumerable<Memo> memos, out int added)
        {
            added = 0;
            var known = new HashSet<string>(state.Memos.Select(memo => memo.Id), StringComparer.Ordinal);
            var next = state.Copy();
            foreach (var memo in memos)
            {
                if (!known.Add(memo.Id)) continue;
                next.SetMemo(memo);
                added++;
            }
            next.Validate();
            return next;
        }

        private static void ReadMarkdownFiles(string file, Action<string, Func<string, byte[]>> parse)
        {
            string root = Path.GetDirectoryName(Path.GetFullPath(file));
            if (Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var stream = File.OpenRead(file))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count > 10000 || zip.Entries.Sum(entry => entry.Length) > MaxArchiveBytes)
                        throw new InvalidDataException("压缩包内容过大，请拆分后导入。");
                    var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                        string name = ArchiveName(entry.FullName);
                        if (entries.ContainsKey(name)) throw new InvalidDataException("压缩包包含重复路径。");
                        entries.Add(name, entry);
                    }
                    foreach (var entry in entries.Values.Where(entry => Path.GetExtension(entry.FullName).Equals(".md", StringComparison.OrdinalIgnoreCase)))
                    {
                        string name = ArchiveName(entry.FullName);
                        int slash = name.LastIndexOf('/');
                        string folder = slash < 0 ? "" : name.Substring(0, slash + 1);
                        string text;
                        using (var input = entry.Open()) text = ReadText(input);
                        parse(text, reference => {
                            string path = ArchiveName(folder + reference);
                            ZipArchiveEntry image;
                            if (entries.TryGetValue(path, out image))
                                using (var input = image.Open()) return ReadBytes(input, SummaryImage.MaxBytes);
                            return ReadLocalImage(root, path) ?? ReadLocalImage(root, reference);
                        });
                    }
                }
            }
            else if (Path.GetExtension(file).Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                using (var input = File.OpenRead(file))
                    parse(ReadText(input), reference => ReadLocalImage(root, reference));
            }
            else throw new InvalidDataException("请选择 Markdown 文件或包含 Markdown 的 ZIP 压缩包。");
        }

        private void Parse(string text, bool tasks, Func<string, byte[]> readImage)
        {
            text = NormalizeMarkdown(text);
            if (tasks) ParseTasks(text, readImage);
            else ParseSummaries(text, readImage);
        }

        private static string NormalizeMarkdown(string text)
        {
            return text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');
        }

        private void ParseTasks(string text, Func<string, byte[]> readImage)
        {
            // A full Markdown backup contains report checklists after its task section.
            int reports = text.IndexOf("\n## 工作总结\n", StringComparison.Ordinal);
            if (reports >= 0) text = text.Substring(0, reports);
            string[] lines = text.Split('\n');
            bool archived = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"^#{1,6} (待处理|已完成|已挂起|已归档)$")) archived = lines[i].EndsWith("已归档", StringComparison.Ordinal);
                var match = TaskLine.Match(lines[i]);
                if (!match.Success) continue;
                var item = new WorkItem { Title = Unescape(match.Groups["title"].Value) };
                bool completed = match.Groups["done"].Value != " ";
                var fields = new Dictionary<string, string>();
                var notes = new StringBuilder();
                bool inNotes = false;
                while (i + 1 < lines.Length && !TaskLine.IsMatch(lines[i + 1]) && !lines[i + 1].StartsWith("#", StringComparison.Ordinal))
                {
                    string line = lines[++i];
                    if (inNotes && line.StartsWith("    ", StringComparison.Ordinal)) { notes.Append('\n').Append(line.Substring(4)); continue; }
                    var field = Regex.Match(line, @"^  - (?<key>[^：]+)：(?<value>.*)$");
                    if (!field.Success) continue;
                    string key = field.Groups["key"].Value;
                    string value = field.Groups["value"].Value;
                    inNotes = key == "事项详情" || key == "备注";
                    if (inNotes) notes.Append(value);
                    else fields[key] = value;
                }
                string id = Get(fields, "事项标识");
                if (!String.IsNullOrWhiteSpace(id)) item.Id = id;
                string parentId = Get(fields, "父事项标识");
                if (!String.IsNullOrWhiteSpace(parentId)) item.ParentId = parentId;
                string group = Get(fields, "分组");
                if (group != null) item.GroupName = WorkItem.NormalizeGroupName(Unescape(group));
                item.CreatedUtc = ReadTime(fields, "创建时间");
                item.DueUtc = ReadTime(fields, "截止时间");
                item.CompletedUtc = ReadTime(fields, "完成时间") ?? (completed ? (DateTime?)DateTime.UtcNow : null);
                item.Suspended = Get(fields, "状态") == "已挂起";
                item.ArchivedUtc = ReadTime(fields, "归档时间");
                if (archived && !item.ArchivedUtc.HasValue) item.ArchivedUtc = DateTime.UtcNow;
                string lead = Get(fields, "提前提醒分钟数");
                if (lead != null && (!Int32.TryParse(lead, NumberStyles.None, CultureInfo.InvariantCulture, out item.LeadMinutes) || item.LeadMinutes < 0 || item.LeadMinutes > WorkItem.MaxLead))
                    throw new InvalidDataException("事项提前提醒分钟数无效：" + item.Title);
                int quadrant = Array.IndexOf(Quadrants, Get(fields, "四象限"));
                item.Quadrant = quadrant < 0 ? TaskQuadrant.Unclassified : (TaskQuadrant)quadrant;
                item.ReminderShown = Get(fields, "已提醒") == "是";
                item.AutoArchivePaused = Get(fields, "暂停自动归档") == "是";
                var images = new List<SummaryImage>();
                item.Notes = Unescape(ImportImages(notes.ToString(), readImage, images));
                item.Images = images.Count == 0 ? null : images;
                var focus = Regex.Match(Get(fields, "今日重点") ?? "", @"^是（(?<date>\d{4}-\d{2}-\d{2})）$");
                if (focus.Success && focus.Groups["date"].Value == WorkState.PeriodKey(DateTime.Today, false) && !item.ArchivedUtc.HasValue)
                {
                    int order;
                    if (!Int32.TryParse(Get(fields, "今日重点顺序"), out order)) order = Int32.MaxValue;
                    if (!focusOrder.ContainsKey(item.Id)) focusOrder.Add(item.Id, order);
                }
                WorkState.ValidateTasks(new[] { item });
                Tasks.Add(item);
            }
        }

        private void ParseSummaries(string text, Func<string, byte[]> readImage)
        {
            var headings = ReportHeading.Matches(text).Cast<Match>().ToArray();
            for (int i = 0; i < headings.Length; i++)
            {
                var heading = headings[i];
                DateTime date;
                if (!DateTime.TryParseExact(heading.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new InvalidDataException("总结日期无效。");
                string type = heading.Groups["type"].Value;
                ReportKind kind = type == "周报" ? ReportKind.Weekly : type == "月报" ? ReportKind.Monthly : type == "自定义总结" ? ReportKind.Custom : ReportKind.Daily;
                DateTime endDate;
                int span = kind == ReportKind.Custom && DateTime.TryParseExact(heading.Groups["end"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out endDate)
                    ? (endDate - date).Days + 1 : 0;
                int end = i + 1 == headings.Length ? text.Length : headings[i + 1].Index;
                string body = text.Substring(heading.Index + heading.Length, end - heading.Index - heading.Length).Trim('\n');
                var images = new List<SummaryImage>();
                body = ImportImages(body, readImage, images);
                if (String.IsNullOrWhiteSpace(body)) continue;
                Summaries.Add(new WorkSummary {
                    Weekly = kind == ReportKind.Weekly, Kind = kind, SpanDays = span,
                    Period = kind == ReportKind.Weekly ? WorkState.PeriodKey(date, true) : WorkState.PeriodKey(date, false), UpdatedUtc = DateTime.UtcNow,
                    Text = body, Images = images.Count == 0 ? null : images
                });
            }
        }

        private string ImportImages(string text, Func<string, byte[]> readImage, List<SummaryImage> images)
        {
            var loaded = new Dictionary<string, SummaryImage>(StringComparer.Ordinal);
            return ImageLink.Replace(text, match => {
                string source = match.Groups["source"].Value.Trim();
                SummaryImage cached;
                if (loaded.TryGetValue(source, out cached)) return cached == null ? "" : cached.Marker;
                try
                {
                    byte[] bytes;
                    if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    {
                        int comma = source.IndexOf(',');
                        if (comma < 0) throw new InvalidDataException("图片编码无效。");
                        string encoded = Regex.Replace(source.Substring(comma + 1), @"\s", "");
                        if (encoded.Length > SummaryImage.MaxBytes / 3 * 4)
                            throw new InvalidDataException("图片编码无效或过大。");
                        bytes = Convert.FromBase64String(encoded);
                    }
                    else
                    {
                        source = Uri.UnescapeDataString(source.Trim('<', '>')).Replace('\\', '/');
                        if (source.IndexOf(':') >= 0 || source.StartsWith("/", StringComparison.Ordinal)) throw new InvalidDataException("只读取同目录中的图片。");
                        bytes = readImage(source);
                    }
                    if (bytes == null || bytes.Length == 0 || bytes.Length > SummaryImage.MaxBytes) throw new InvalidDataException("图片缺失或过大。");
                    BitmapSource bitmap;
                    using (var input = new MemoryStream(bytes))
                    {
                        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                        bitmap = decoder.Frames[0];
                        if ((long)bitmap.PixelWidth * bitmap.PixelHeight > 64000000) throw new InvalidDataException("图片尺寸过大。");
                        bitmap = SummaryImageCodec.RestoreScreenshotOpacity(bitmap);
                        double scale = (double)SummaryImage.MaxEdge / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
                        if (scale < 1) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
                        var image = new SummaryImage { Id = Guid.NewGuid().ToString("N"), Png = SummaryImageCodec.Encode(bitmap), AlphaChecked = true };
                        images.Add(image);
                        loaded[match.Groups["source"].Value.Trim()] = image;
                        return image.Marker;
                    }
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException) && !(ex is InvalidDataException) && !(ex is FormatException) && !(ex is NotSupportedException) &&
                        !(ex is ArgumentException) && !(ex is OverflowException) && !(ex is UnauthorizedAccessException) &&
                        !(ex is System.Runtime.InteropServices.COMException)) throw;
                    MissingImages++;
                    loaded[match.Groups["source"].Value.Trim()] = null;
                    return "";
                }
            });
        }

        internal WorkState Merge(WorkState state, bool tasks)
        {
            Added = Duplicates = FocusSkipped = DetachedSubtasks = 0;
            var next = state.Copy();
            if (tasks)
            {
                var itemsById = state.Tasks.Concat(state.ArchivedTasks()).ToDictionary(item => item.Id, StringComparer.Ordinal);
                var addedIds = new HashSet<string>();
                foreach (var task in Tasks)
                {
                    if (itemsById.ContainsKey(task.Id)) { Duplicates++; continue; }
                    var copy = task.Copy();
                    itemsById.Add(copy.Id, copy);
                    next.Tasks.Add(copy);
                    addedIds.Add(task.Id);
                    Added++;
                }
                var linked = next.Tasks.Where(item => item.ParentId != null && addedIds.Contains(item.Id)).ToArray();
                var detached = linked.Where(item => {
                    WorkItem parent;
                    return !itemsById.TryGetValue(item.ParentId, out parent) || parent.ParentId != null ||
                        (parent.CompletedUtc.HasValue && !item.CompletedUtc.HasValue);
                }).ToArray();
                foreach (var item in detached) item.ParentId = null;
                DetachedSubtasks = detached.Length;
                foreach (var item in linked.Where(task => task.ParentId != null))
                {
                    var parent = itemsById[item.ParentId];
                    item.GroupName = parent.GroupName;
                    if (parent.Suspended && !item.CompletedUtc.HasValue) item.Suspended = true;
                }
                var focus = next.FocusItems(DateTime.Today).Select(item => item.Id).ToList();
                foreach (var entry in focusOrder.Where(entry => addedIds.Contains(entry.Key)).OrderBy(entry => entry.Value))
                {
                    if (itemsById[entry.Key].Suspended) continue;
                    if (focus.Count >= next.FocusLimit) { FocusSkipped++; continue; }
                    focus.Add(entry.Key);
                }
                next.SetFocus(DateTime.Today, focus);
            }
            else
            {
                foreach (var summary in Summaries)
                {
                    var date = DateTime.ParseExact(summary.Period, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (next.Summaries.Any(saved => saved.EffectiveKind == summary.EffectiveKind && saved.Period == summary.Period)) { Duplicates++; continue; }
                    next.Summaries.Add(summary);
                    Added++;
                }
            }
            next.Validate();
            return next;
        }

        private static string Get(Dictionary<string, string> fields, string name)
        {
            string value;
            return fields.TryGetValue(name, out value) ? value : null;
        }

        private static DateTime? ReadTime(Dictionary<string, string> fields, string name)
        {
            string value = Get(fields, name + " UTC");
            DateTime date;
            if (value != null)
            {
                if (!DateTime.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date))
                    throw new InvalidDataException(name + "无效。");
                return date.ToUniversalTime();
            }
            value = Get(fields, name);
            if (String.IsNullOrWhiteSpace(value) || value == "无") return null;
            if (!DateTime.TryParseExact(value, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) || TimeZoneInfo.Local.IsInvalidTime(date))
                throw new InvalidDataException(name + "无效。");
            return DateTime.SpecifyKind(date, DateTimeKind.Local).ToUniversalTime();
        }

        private static string Unescape(string value)
        {
            return Regex.Replace(value, @"\\([\\\x60*_{}\[\]()#+\-.!|><&])", "$1");
        }

        private static string ArchiveName(string path)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith("/", StringComparison.Ordinal) || path.IndexOf(':') >= 0) throw new InvalidDataException("压缩包图片路径无效。");
            var parts = new List<string>();
            foreach (string part in path.Split('/'))
            {
                if (part == "" || part == ".") continue;
                if (part == "..")
                {
                    if (parts.Count == 0) throw new InvalidDataException("图片路径超出当前目录。");
                    parts.RemoveAt(parts.Count - 1);
                }
                else parts.Add(part);
            }
            return String.Join("/", parts);
        }

        private static byte[] ReadLocalImage(string root, string reference)
        {
            string path = Path.GetFullPath(Path.Combine(root, ArchiveName(reference).Replace('/', Path.DirectorySeparatorChar)));
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("图片路径超出当前目录。");
            if (!File.Exists(path)) path = Path.Combine(root, Path.GetFileName(path));
            if (!File.Exists(path)) return null;
            string current = path;
            while (!String.Equals(current.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("跳过链接目录中的图片。");
                current = Path.GetDirectoryName(current);
            }
            using (var input = File.OpenRead(path)) return ReadBytes(input, SummaryImage.MaxBytes);
        }

        private static string ReadText(Stream input)
        {
            using (var memory = new MemoryStream(ReadBytes(input, MaxDocumentBytes)))
            using (var reader = new StreamReader(memory, new UTF8Encoding(false, true), true)) return reader.ReadToEnd();
        }

        private static byte[] ReadBytes(Stream input, int maximum)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > maximum) throw new InvalidDataException("导入文件过大，请拆分后重试。");
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }
    }
}
