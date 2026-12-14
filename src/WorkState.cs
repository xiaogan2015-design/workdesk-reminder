using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace WorkDesk
{
    internal enum TaskQuadrant { Unclassified, DoNow, Schedule, Delegate, Reduce }
    internal enum TaskDrop { Before, Inside, After }

    [DataContract]
    internal sealed class Memo
    {
        internal const string Untitled = "未命名备忘录";
        [DataMember] public string Id;
        [DataMember] public string Title;
        [DataMember] public string Text;
        [DataMember] public DateTime UpdatedUtc;
        [DataMember(EmitDefaultValue = false)] public List<SummaryImage> Images;

        internal string DisplayTitle { get { return String.IsNullOrEmpty(Title) ? Untitled : Title; } }

        internal Memo WithImages(List<SummaryImage> images)
        {
            return new Memo { Id = Id, Title = Title, Text = Text, UpdatedUtc = UpdatedUtc, Images = images };
        }
    }

    [DataContract]
    internal sealed class WorkItem
    {
        internal const int MaxGroupNameLength = 32;
        internal const string UngroupedLabel = "未分组";
        internal const int MaxLead = 43200;
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Title;
        [DataMember] public string Notes;
        [DataMember(EmitDefaultValue = false)] public List<SummaryImage> Images;
        [DataMember(EmitDefaultValue = false)] public DateTime? CreatedUtc;
        [DataMember] public DateTime? DueUtc;
        [DataMember] public int LeadMinutes = 30;
        [DataMember] public DateTime? CompletedUtc;
        [DataMember(EmitDefaultValue = false)] public bool Suspended;
        [DataMember] public bool ReminderShown;
        [DataMember(EmitDefaultValue = false)] public DateTime? ArchivedUtc;
        [DataMember(EmitDefaultValue = false)] public bool AutoArchivePaused;
        [DataMember(EmitDefaultValue = false)] public TaskQuadrant Quadrant;
        [DataMember(EmitDefaultValue = false)] public string GroupName;
        [DataMember(EmitDefaultValue = false)] public string ParentId;
        [DataMember(EmitDefaultValue = false)] public int? PendingOrder;

        public bool IsPending { get { return !ArchivedUtc.HasValue && !Suspended && !CompletedUtc.HasValue; } }

        internal static string NormalizeGroupName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            return name.Length <= MaxGroupNameLength && name != UngroupedLabel &&
                !name.Any(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029') ? name : null;
        }

        public WorkItem Copy()
        {
            var copy = (WorkItem)MemberwiseClone();
            if (Images != null) copy.Images = new List<SummaryImage>(Images);
            return copy;
        }

        public void SetSchedule(DateTime? dueUtc, int leadMinutes)
        {
            if (DueUtc != dueUtc) AutoArchivePaused = false;
            if (DueUtc != dueUtc || LeadMinutes != leadMinutes) ReminderShown = false;
            DueUtc = dueUtc;
            LeadMinutes = leadMinutes;
        }

        public void SetCompletion(DateTime? completedUtc)
        {
            if (CompletedUtc != completedUtc) AutoArchivePaused = false;
            if (CompletedUtc.HasValue && !completedUtc.HasValue) ReminderShown = false;
            if (completedUtc.HasValue)
            {
                PendingOrder = null;
                Suspended = false;
            }
            CompletedUtc = completedUtc;
        }

        public bool IsOverdue(DateTime nowUtc)
        {
            return !Suspended && !CompletedUtc.HasValue && DueUtc <= nowUtc;
        }

        public bool ShouldRemind(DateTime nowUtc)
        {
            return IsPending && !ReminderShown && WithinReminderWindow(nowUtc);
        }

        public void RestoreFromArchive()
        {
            ArchivedUtc = null;
            PendingOrder = null;
            AutoArchivePaused = true;
        }

        public bool WithinReminderWindow(DateTime nowUtc)
        {
            return DueUtc.HasValue &&
                (DueUtc.Value - nowUtc).TotalMinutes <= LeadMinutes;
        }
    }

    internal enum ReportKind { Daily, Weekly, Monthly, Custom }

    [DataContract]
    internal sealed class WorkSummary
    {
        [DataMember] public bool Weekly;
        [DataMember(EmitDefaultValue = false)] public ReportKind Kind;
        [DataMember(EmitDefaultValue = false)] public int SpanDays;
        [DataMember] public string Period;
        [DataMember] public DateTime UpdatedUtc;
        [DataMember(Name = "Text", EmitDefaultValue = false)] private string text;
        [DataMember(Name = "Images", EmitDefaultValue = false)] private List<SummaryImage> images;
        [DataMember(EmitDefaultValue = false)] public string BodyId;
        internal Lazy<WorkSummary> Body;

        public string Text { get { return Body == null ? text : Body.Value.text; } set { text = value; } }
        public List<SummaryImage> Images { get { return Body == null ? images : Body.Value.images; } set { images = value; } }
        public ReportKind EffectiveKind { get { return Kind == ReportKind.Daily && Weekly ? ReportKind.Weekly : Kind; } }

        internal void Validate(bool indexed)
        {
            if (BodyId != null)
            {
                if (!indexed || !StateStore.IsFileId(BodyId) || text != null || images != null)
                    throw new InvalidDataException("Invalid WorkDesk summary index.");
                return;
            }
            if (String.IsNullOrWhiteSpace(text)) throw new InvalidDataException("Invalid WorkDesk summary.");
            if (images == null) return;
            var ids = new HashSet<string>();
            foreach (var image in images)
                if (image == null || !image.IsValid(indexed) || !ids.Add(image.Id) || !text.Contains(image.Marker))
                    throw new InvalidDataException("Invalid WorkDesk summary image.");
        }
    }

    [DataContract]
    internal sealed class SummaryImage
    {
        public const int MaxEdge = 4096;
        public const int MaxBytes = 12 * 1024 * 1024;
        private static readonly byte[] PngHeader = { 137, 80, 78, 71, 13, 10, 26, 10 };
        public static readonly Regex Reference = new Regex(@"!\[截图\]\(workdesk-image:([0-9a-f]{32})\)", RegexOptions.CultureInvariant);

        [DataMember] public string Id;
        [DataMember(EmitDefaultValue = false)] public bool AlphaChecked;
        [DataMember(EmitDefaultValue = false)] public string FileId;
        private string png;
        private bool embed;
        internal string ImagePath;

        [DataMember(Name = "Png", EmitDefaultValue = false)]
        private string InlinePng { get { return embed ? Png : png; } set { png = value; } }

        public string Png { get { return ImagePath == null ? png : Convert.ToBase64String(ReadPng()); } set { png = value; } }

        public string Marker { get { return "![截图](workdesk-image:" + Id + ")"; } }
        public byte[] ReadPng()
        {
            if (ImagePath == null) return Convert.FromBase64String(png);
            using (var input = File.OpenRead(ImagePath))
            {
                if (input.Length < 24 || input.Length > MaxBytes) throw new InvalidDataException("图片文件大小无效。");
                var bytes = new byte[(int)input.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int count = input.Read(bytes, offset, bytes.Length - offset);
                    if (count == 0) throw new EndOfStreamException();
                    offset += count;
                }
                if (!ValidPng(bytes)) throw new InvalidDataException("图片文件格式无效。");
                return bytes;
            }
        }

        internal SummaryImage ForBackup()
        {
            return new SummaryImage { Id = Id, AlphaChecked = AlphaChecked, png = png, ImagePath = ImagePath, embed = true };
        }

        public bool IsValid(bool indexed = false)
        {
            if (!StateStore.IsFileId(Id)) return false;
            if (FileId != null) return indexed && StateStore.IsImageFileId(FileId) && png == null;
            if (String.IsNullOrEmpty(png) || png.Length > MaxBytes / 3 * 4) return false;
            try { return ValidPng(ReadPng()); }
            catch (FormatException) { return false; }
        }

        private static bool ValidPng(byte[] png)
        {
            return png.Length >= 24 && png.Take(PngHeader.Length).SequenceEqual(PngHeader) &&
                ValidEdge(png, 16) && ValidEdge(png, 20);
        }

        private static bool ValidEdge(byte[] png, int offset)
        {
            uint edge = ((uint)png[offset] << 24) | ((uint)png[offset + 1] << 16) | ((uint)png[offset + 2] << 8) | png[offset + 3];
            return edge > 0 && edge <= MaxEdge;
        }
    }

    [DataContract]
    internal sealed class ReminderSettings
    {
        [DataMember] public bool DailyEnabled = true;
        [DataMember] public int DailyMinute = 17 * 60;
        [DataMember] public bool WeeklyEnabled = true;
        [DataMember] public int WeeklyMinute = 17 * 60;
        [DataMember] public DayOfWeek WeeklyDay = DayOfWeek.Friday;
        [DataMember(EmitDefaultValue = false)] public bool MonthlyEnabled;
        [DataMember(EmitDefaultValue = false)] public bool CustomEnabled;
        [DataMember(EmitDefaultValue = false)] public int CustomDays;
        [DataMember(EmitDefaultValue = false)] public string CustomStart;
    }

    [DataContract]
    internal sealed class ArchiveSettings
    {
        public const int MaxDays = 3650;

        [DataMember] public int CompletedDays;
        [DataMember] public int OverdueDays;

        public static bool IsValidDayCount(int days) { return days >= 0 && days <= MaxDays; }

        public bool ShouldArchive(WorkItem item, DateTime utc)
        {
            if (item.ArchivedUtc.HasValue || item.Suspended || item.AutoArchivePaused) return false;
            var since = item.CompletedUtc ?? item.DueUtc;
            int days = item.CompletedUtc.HasValue ? CompletedDays : OverdueDays;
            return days > 0 && since.HasValue && utc - since.Value >= TimeSpan.FromDays(days);
        }
    }

    internal enum ThemeColor { ClassicPurple, DeepBlue, Teal, SoftMist, WarmIvory, SkyBlue, NeutralGray }
    internal enum WorkspaceStyle { Original, Cards, Lines, TopNav, Compact }

    [DataContract]
    internal sealed class AppearanceSettings
    {
        public const int MinSize = 12;
        public const int MaxInterfaceSize = 20;
        public const int MaxEditorSize = 32;
        public const int DefaultSize = 14;

        [DataMember] public string InterfaceFont;
        [DataMember] public int InterfaceSize = DefaultSize;
        [DataMember] public string EditorFont;
        [DataMember] public int EditorSize = DefaultSize;
        [DataMember(EmitDefaultValue = false)] public ThemeColor Palette;
        [DataMember(EmitDefaultValue = false)] public WorkspaceStyle Layout;
        [DataMember(EmitDefaultValue = false)] public bool HideTaskNotes = false;
        [DataMember(EmitDefaultValue = false)] public bool DisableDoubleClickCreate = false;
        [DataMember(EmitDefaultValue = false)] public bool SeparateExportImages = false;
        [DataMember(EmitDefaultValue = false)] public bool? GroupTaskRows;

        public AppearanceSettings Copy() { return (AppearanceSettings)MemberwiseClone(); }

        public void Normalize()
        {
            if (InterfaceSize < MinSize || InterfaceSize > MaxInterfaceSize) InterfaceSize = DefaultSize;
            if (EditorSize < MinSize || EditorSize > MaxEditorSize) EditorSize = DefaultSize;
            if (!Enum.IsDefined(typeof(ThemeColor), Palette)) Palette = ThemeColor.ClassicPurple;
            if (!Enum.IsDefined(typeof(WorkspaceStyle), Layout)) Layout = WorkspaceStyle.Original;
        }
    }

    internal enum TaskFilter { Pending, Today, Overdue, CompletedToday, Completed, Suspended, Archived }

    internal sealed class ReminderBatch
    {
        public WorkItem[] Tasks;
        public bool Daily;
        public bool Weekly;
        public bool Monthly;
        public bool Custom;
        public DateTime Day;
        public bool Any { get { return Tasks.Length > 0 || Daily || Weekly || Monthly || Custom; } }
    }

    [DataContract]
    internal sealed class WorkState : IExtensibleDataObject
    {
        [DataMember] public int Version = 1;
        [DataMember] public List<WorkItem> Tasks = new List<WorkItem>();
        [DataMember(EmitDefaultValue = false)] internal List<string> TaskGroups;
        [DataMember] public List<WorkSummary> Summaries = new List<WorkSummary>();
        [DataMember(Name = "Memos", EmitDefaultValue = false)] private List<Memo> memos;
        [DataMember] public ReminderSettings Settings = new ReminderSettings();
        [DataMember] public AppearanceSettings Appearance = new AppearanceSettings();
        [DataMember(EmitDefaultValue = false)] public ArchiveSettings Archiving = new ArchiveSettings();
        [DataMember(EmitDefaultValue = false)] public int? NewTaskDeadlineMinute;
        [DataMember(EmitDefaultValue = false)] public BackupSchedule Backup;
        [DataMember(EmitDefaultValue = false)] internal List<ArchiveMonth> ArchiveMonths;
        [DataMember] public string LastDailyReminder;
        [DataMember] public string LastWeeklyReminder;
        [DataMember(EmitDefaultValue = false)] public string LastMonthlyReminder;
        [DataMember(EmitDefaultValue = false)] public string LastCustomReminder;
        [DataMember(EmitDefaultValue = false)] public string DailyClearedOn;
        [DataMember(EmitDefaultValue = false)] private Dictionary<string, DateTime> dailyClearedCompletions;
        [DataMember(EmitDefaultValue = false)] private string FocusDate;
        [DataMember(EmitDefaultValue = false)] private string[] FocusIds;
        [DataMember(EmitDefaultValue = false)] public int? TodayFocusLimit;
        [DataMember(EmitDefaultValue = false)] public int WorkspaceShortcut = 0;
        [DataMember(EmitDefaultValue = false)] public int? MemoShortcut = null;
        public ExtensionDataObject ExtensionData { get; set; }

        internal int DefaultTaskDeadlineMinute { get { return NewTaskDeadlineMinute ?? 18 * 60; } }
        public const int DefaultFocusLimit = 3;
        public const int MaxFocusLimit = 20;
        internal int FocusLimit { get { return TodayFocusLimit ?? DefaultFocusLimit; } }

        internal DateTime NextTaskDeadline(DateTime localNow)
        {
            var deadline = localNow.Date.AddMinutes(DefaultTaskDeadlineMinute);
            if (deadline <= localNow) deadline = deadline.AddDays(1);
            if (TimeZoneInfo.Local.IsInvalidTime(deadline)) deadline = deadline.AddDays(1);
            return deadline;
        }

        public static DateTime WeekStart(DateTime date)
        {
            return date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);
        }

        public static string PeriodKey(DateTime date, bool weekly)
        {
            return (weekly ? WeekStart(date) : date.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public DateTime ReportStart(DateTime date, ReportKind kind)
        {
            if (kind == ReportKind.Weekly) return WeekStart(date);
            if (kind == ReportKind.Monthly) return new DateTime(date.Year, date.Month, 1);
            if (kind != ReportKind.Custom || Settings.CustomDays < 1 || String.IsNullOrEmpty(Settings.CustomStart)) return date.Date;
            if (Summaries.Any(summary => summary.EffectiveKind == ReportKind.Custom && summary.Period == PeriodKey(date, false))) return date.Date;
            DateTime start;
            if (!DateTime.TryParseExact(Settings.CustomStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start)) return date.Date;
            int distance = (date.Date - start).Days;
            return start.AddDays((int)Math.Floor((double)distance / Settings.CustomDays) * Settings.CustomDays);
        }

        public string ReportKey(DateTime date, ReportKind kind) { return PeriodKey(ReportStart(date, kind), false); }

        private bool CustomReportDue(DateTime day)
        {
            DateTime start;
            return Settings.CustomEnabled && Settings.CustomDays >= 2 &&
                DateTime.TryParseExact(Settings.CustomStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) &&
                day.Date >= start && (day.Date - start).Days % Settings.CustomDays == Settings.CustomDays - 1;
        }

        public WorkSummary FindSummary(DateTime date, ReportKind kind)
        {
            string period = ReportKey(date, kind);
            return Summaries.Find(s => s.EffectiveKind == kind && s.Period == period);
        }

        public WorkSummary FindSummary(DateTime date, bool weekly)
        {
            return FindSummary(date, weekly ? ReportKind.Weekly : ReportKind.Daily);
        }

        public void SetSummary(DateTime date, ReportKind kind, string text, DateTime updatedUtc, List<SummaryImage> images = null)
        {
            var summary = FindSummary(date, kind);
            if (summary != null) Summaries.Remove(summary);
            if (String.IsNullOrWhiteSpace(text))
            {
                if (summary != null && kind == ReportKind.Daily && date.Date == updatedUtc.ToLocalTime().Date)
                {
                    DailyClearedOn = summary.Period;
                    dailyClearedCompletions = CompletedOn(date).ToDictionary(item => item.Id, item => item.CompletedUtc.Value);
                }
                return;
            }
            Summaries.Add(new WorkSummary {
                Period = ReportKey(date, kind), Weekly = kind == ReportKind.Weekly, Kind = kind,
                SpanDays = kind == ReportKind.Custom ? Settings.CustomDays : 0,
                Text = text, UpdatedUtc = updatedUtc,
                Images = images != null && images.Count != 0 ? new List<SummaryImage>(images) : null
            });
        }

        public WorkItem[] FocusItems(DateTime day)
        {
            if (FocusDate != PeriodKey(day, false) || FocusIds == null) return new WorkItem[0];
            return FocusIds.Distinct(StringComparer.Ordinal)
                .Select(id => Tasks.Find(item => item.Id == id && !item.ArchivedUtc.HasValue && !item.Suspended))
                .Where(item => item != null).Take(FocusLimit).ToArray();
        }

        public void SetFocus(DateTime day, IEnumerable<string> ids)
        {
            FocusDate = PeriodKey(day, false);
            FocusIds = ids.Distinct(StringComparer.Ordinal).Take(FocusLimit).ToArray();
        }

        public void SetSummary(DateTime date, bool weekly, string text, DateTime updatedUtc, List<SummaryImage> images = null)
        {
            SetSummary(date, weekly ? ReportKind.Weekly : ReportKind.Daily, text, updatedUtc, images);
        }

        internal IEnumerable<WorkItem> CompletedOn(DateTime date)
        {
            return Tasks.Where(item => item.CompletedUtc.HasValue && item.CompletedUtc.Value.ToLocalTime().Date == date.Date);
        }

        internal IEnumerable<WorkItem> DailyPrefillItems(DateTime date)
        {
            var completed = CompletedOn(date);
            if (DailyClearedOn != PeriodKey(date, false) || dailyClearedCompletions == null) return completed;
            return completed.Where(item => {
                DateTime clearedCompletion;
                return !dailyClearedCompletions.TryGetValue(item.Id, out clearedCompletion) || clearedCompletion != item.CompletedUtc.Value;
            });
        }

        internal List<string> TaskGroupNames()
        {
            return (TaskGroups ?? Enumerable.Empty<string>()).Concat(Tasks.Select(task => task.GroupName))
                .Select(WorkItem.NormalizeGroupName).Where(name => name != null)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal bool RemoveTaskGroup(string name)
        {
            name = WorkItem.NormalizeGroupName(name);
            if (name == null) return false;
            var names = TaskGroupNames();
            Predicate<string> matches = value => String.Equals(value, name, StringComparison.OrdinalIgnoreCase);
            if (names.RemoveAll(matches) == 0) return false;
            TaskGroups = names;
            UpdateTasks(item => matches(item.GroupName), task => task.GroupName = null, month => true);
            return true;
        }

        internal bool HasTaskChildren(string id)
        {
            return Tasks.Any(item => item.ParentId == id) ||
                (ArchiveMonths != null && ArchiveMonths.Any(month => month.HasChildrenOf(id)));
        }

        internal int UnfinishedTaskChildren(string id, out int archived)
        {
            archived = Tasks.Count(item => item.ParentId == id && !item.CompletedUtc.HasValue && item.ArchivedUtc.HasValue);
            if (ArchiveMonths != null)
                foreach (var month in ArchiveMonths.Where(part => part.HasChildrenOf(id)))
                    archived += month.Items.Value.Count(item => item.ParentId == id && !item.CompletedUtc.HasValue);
            return archived + Tasks.Count(item => item.ParentId == id && !item.CompletedUtc.HasValue && !item.ArchivedUtc.HasValue);
        }

        internal WorkItem FindTask(string id)
        {
            return id == null ? null : Tasks.Find(item => item.Id == id) ?? ArchivedTasks().FirstOrDefault(item => item.Id == id);
        }

        internal void UpdateTaskChildren(string id, Action<WorkItem> update)
        {
            UpdateTasks(item => item.ParentId == id, update, month => month.HasChildrenOf(id));
        }

        internal void SetTaskSuspended(WorkItem item, bool suspended)
        {
            if (item.Suspended == suspended || (suspended && item.CompletedUtc.HasValue)) return;
            item.Suspended = suspended;
            if (!suspended) return;
            item.PendingOrder = null;
            if (item.ParentId == null)
                UpdateTasks(child => child.ParentId == item.Id && !child.CompletedUtc.HasValue, child => {
                    child.Suspended = true;
                    child.PendingOrder = null;
                }, month => month.HasChildrenOf(item.Id));
        }

        private void UpdateTasks(Func<WorkItem, bool> matches, Action<WorkItem> update, Func<ArchiveMonth, bool> includeMonth)
        {
            foreach (var task in Tasks.Where(matches)) update(task);
            if (ArchiveMonths == null) return;
            for (int i = 0; i < ArchiveMonths.Count; i++)
            {
                var month = ArchiveMonths[i];
                if (!includeMonth(month)) continue;
                var items = month.Items.Value;
                if (!items.Any(matches)) continue;
                var updated = items.Select(item => {
                    if (!matches(item)) return item;
                    var task = item.Copy();
                    update(task);
                    return task;
                }).ToList();
                ArchiveMonths[i] = new ArchiveMonth(month.Month, updated);
            }
        }

        public IEnumerable<WorkItem> FilterTasks(TaskFilter filter, DateTimeOffset now, bool useManualOrder = false)
        {
            if (filter == TaskFilter.Archived)
                return Tasks.Where(t => t.ArchivedUtc.HasValue).Concat(ArchivedTasks()).OrderByDescending(t => t.ArchivedUtc);
            var active = Tasks.Where(t => !t.ArchivedUtc.HasValue);
            if (filter == TaskFilter.Suspended)
                return active.Where(t => t.Suspended).OrderBy(t => t.DueUtc ?? DateTime.MaxValue);
            if (filter == TaskFilter.Completed || filter == TaskFilter.CompletedToday)
                return active.Where(t => t.CompletedUtc.HasValue &&
                    (filter != TaskFilter.CompletedToday || t.CompletedUtc.Value.ToLocalTime().Date == now.Date))
                    .OrderByDescending(t => t.CompletedUtc);
            var pending = Tasks.Where(t => t.IsPending);
            if (filter == TaskFilter.Today)
                pending = pending.Where(t => t.DueUtc.HasValue && t.DueUtc.Value.ToLocalTime().Date == now.Date);
            if (filter == TaskFilter.Overdue)
                pending = pending.Where(t => t.IsOverdue(now.UtcDateTime));
            if (useManualOrder && (filter == TaskFilter.Pending || filter == TaskFilter.Today))
                return pending.OrderBy(t => t.PendingOrder ?? Int32.MaxValue).ThenBy(t => t.DueUtc ?? DateTime.MaxValue);
            return pending.OrderBy(t => t.DueUtc ?? DateTime.MaxValue);
        }

        internal bool CanMovePendingTask(WorkItem source, WorkItem target, TaskDrop drop, bool targetNested, bool grouped)
        {
            if (source == null || target == null || source.Id == target.Id || target.ParentId == source.Id ||
                !source.IsPending || !target.IsPending)
                return false;
            if (drop == TaskDrop.Inside && target.ParentId != null) return false;
            string parentId = drop == TaskDrop.Inside ? target.Id : targetNested ? target.ParentId : null;
            if (parentId != null)
                return source.ParentId == parentId || !HasTaskChildren(source.Id);
            return !grouped || String.Equals(source.GroupName, target.GroupName, StringComparison.OrdinalIgnoreCase);
        }

        internal bool MovePendingTask(string sourceId, string targetId, TaskDrop drop, bool targetNested, bool grouped, DateTimeOffset now)
        {
            var source = Tasks.Find(item => item.Id == sourceId);
            var target = Tasks.Find(item => item.Id == targetId);
            if (!CanMovePendingTask(source, target, drop, targetNested, grouped)) return false;

            string parentId = drop == TaskDrop.Inside ? target.Id : targetNested ? target.ParentId : null;
            var pending = FilterTasks(TaskFilter.Pending, now, useManualOrder: true).ToList();
            var moving = pending.Where(item => item == source || item.ParentId == source.Id).ToList();
            pending.RemoveAll(item => item == source || item.ParentId == source.Id);
            var anchor = drop == TaskDrop.Inside ? pending.LastOrDefault(item => item.ParentId == parentId) ?? target : target;
            pending.InsertRange(pending.IndexOf(anchor) + (drop == TaskDrop.Before ? 0 : 1), moving);
            source.ParentId = parentId;
            if (parentId != null) source.GroupName = target.GroupName;
            for (int i = 0; i < pending.Count; i++) pending[i].PendingOrder = i;
            return true;
        }

        public void ArchiveAgedTasks(DateTime utc)
        {
            foreach (var item in Tasks.Where(t => Archiving.ShouldArchive(t, utc))) item.ArchivedUtc = utc;
        }

        internal IEnumerable<WorkItem> ArchivedTasks()
        {
            return ArchiveMonths == null ? Enumerable.Empty<WorkItem>() : ArchiveMonths.SelectMany(month => month.Items.Value);
        }

        internal static string ArchiveMonthKey(WorkItem item)
        {
            return item.ArchivedUtc.Value.ToLocalTime().ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }

        internal IEnumerable<string> ArchiveMonthKeys()
        {
            return (ArchiveMonths == null ? Enumerable.Empty<string>() : ArchiveMonths.Select(month => month.Month))
                .Concat(Tasks.Where(task => task.ArchivedUtc.HasValue).Select(ArchiveMonthKey)).Distinct().OrderByDescending(key => key);
        }

        internal IEnumerable<WorkItem> ArchivedTasksIn(string key)
        {
            var segments = ArchiveMonths == null ? Enumerable.Empty<WorkItem>() :
                ArchiveMonths.Where(part => part.Month == key).SelectMany(part => part.Items.Value);
            return segments
                .Concat(Tasks.Where(task => task.ArchivedUtc.HasValue && ArchiveMonthKey(task) == key))
                .OrderByDescending(task => task.ArchivedUtc);
        }

        internal bool RestoreArchivedTask(string id, string key)
        {
            var item = Tasks.Find(task => task.Id == id && task.ArchivedUtc.HasValue);
            if (item == null && ArchiveMonths != null)
            {
                int index = ArchiveMonths.FindIndex(part => part.Month == key && part.Items.Value.Any(task => task.Id == id));
                if (index < 0) return false;
                var month = ArchiveMonths[index];
                var archived = month.Items.Value.Find(task => task.Id == id);
                if (archived == null) return false;
                item = archived.Copy();
                ArchiveMonths[index] = new ArchiveMonth(month.Month, month.Items.Value.Where(task => task.Id != id).ToList());
                Tasks.Add(item);
            }
            if (item == null) return false;
            item.RestoreFromArchive();
            return true;
        }

        public ReminderBatch CollectReminders(DateTimeOffset now)
        {
            var day = now.Date;
            int minute = now.Hour * 60 + now.Minute;
            return new ReminderBatch {
                Day = day,
                Tasks = Tasks.Where(t => t.ShouldRemind(now.UtcDateTime)).OrderBy(t => t.DueUtc).ToArray(),
                Daily = Settings.DailyEnabled && minute >= Settings.DailyMinute &&
                    LastDailyReminder != PeriodKey(day, false) && FindSummary(day, false) == null,
                Weekly = Settings.WeeklyEnabled && now.DayOfWeek == Settings.WeeklyDay && minute >= Settings.WeeklyMinute &&
                    LastWeeklyReminder != PeriodKey(day, true) && FindSummary(day, true) == null,
                Monthly = Settings.MonthlyEnabled && day.Day == DateTime.DaysInMonth(day.Year, day.Month) && minute >= Settings.DailyMinute &&
                    LastMonthlyReminder != ReportKey(day, ReportKind.Monthly) && FindSummary(day, ReportKind.Monthly) == null,
                Custom = CustomReportDue(day) &&
                    minute >= Settings.DailyMinute && LastCustomReminder != ReportKey(day, ReportKind.Custom) && FindSummary(day, ReportKind.Custom) == null
            };
        }

        public void MarkReminded(ReminderBatch batch)
        {
            var ids = new HashSet<string>(batch.Tasks.Select(item => item.Id));
            foreach (var item in Tasks.Where(t => ids.Contains(t.Id))) item.ReminderShown = true;
            if (batch.Daily) LastDailyReminder = PeriodKey(batch.Day, false);
            if (batch.Weekly) LastWeeklyReminder = PeriodKey(batch.Day, true);
            if (batch.Monthly) LastMonthlyReminder = ReportKey(batch.Day, ReportKind.Monthly);
            if (batch.Custom) LastCustomReminder = ReportKey(batch.Day, ReportKind.Custom);
        }

        internal IEnumerable<Memo> Memos { get { return memos ?? Enumerable.Empty<Memo>(); } }

        internal void SetMemo(Memo memo)
        {
            if (memos == null) memos = new List<Memo>();
            int index = memos.FindIndex(item => item.Id == memo.Id);
            if (index < 0) memos.Add(memo);
            else memos[index] = memo;
        }

        internal void RemoveMemo(string id)
        {
            if (memos == null) return;
            memos.RemoveAll(memo => memo.Id == id);
            if (memos.Count == 0) memos = null;
        }

        public WorkState Copy(bool copyTasks = true)
        {
            var copy = (WorkState)MemberwiseClone();
            copy.Tasks = copyTasks ? Tasks.Select(t => t.Copy()).ToList() : new List<WorkItem>(Tasks);
            if (TaskGroups != null) copy.TaskGroups = new List<string>(TaskGroups);
            copy.Summaries = new List<WorkSummary>(Summaries);
            if (memos != null) copy.memos = new List<Memo>(memos);
            if (ArchiveMonths != null) copy.ArchiveMonths = new List<ArchiveMonth>(ArchiveMonths);
            return copy;
        }

        public void Validate()
        {
            DateTime customStart;
            if ((Version != 1 && Version != 2) || Tasks == null || Summaries == null || Settings == null ||
                Settings.DailyMinute < 0 || Settings.DailyMinute >= 1440 ||
                Settings.WeeklyMinute < 0 || Settings.WeeklyMinute >= 1440 ||
                (Settings.CustomEnabled && (Settings.CustomDays < 2 || Settings.CustomDays > 3650 ||
                    !DateTime.TryParseExact(Settings.CustomStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out customStart))) ||
                !Enum.IsDefined(typeof(DayOfWeek), Settings.WeeklyDay))
                throw new InvalidDataException("Invalid WorkDesk data version or reminder settings.");

            if (!Settings.DailyEnabled && !Settings.WeeklyEnabled && !Settings.MonthlyEnabled && !Settings.CustomEnabled)
                Settings.DailyEnabled = true;

            if (Appearance == null) Appearance = new AppearanceSettings();
            Appearance.Normalize();
            if (Archiving == null) Archiving = new ArchiveSettings();
            if (!ArchiveSettings.IsValidDayCount(Archiving.CompletedDays)) Archiving.CompletedDays = 0;
            if (!ArchiveSettings.IsValidDayCount(Archiving.OverdueDays)) Archiving.OverdueDays = 0;
            if (NewTaskDeadlineMinute < 0 || NewTaskDeadlineMinute >= 1440) NewTaskDeadlineMinute = null;
            if (TodayFocusLimit < 1 || TodayFocusLimit > MaxFocusLimit) TodayFocusLimit = null;

            if (Backup != null && !Backup.IsValid) Backup = null;
            ValidateTasks(Tasks);
            var memoIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var memo in Memos)
            {
                Guid id;
                if (memo == null || !Guid.TryParseExact(memo.Id, "N", out id) || id.ToString("N") != memo.Id || !memoIds.Add(memo.Id) ||
                    memo.Title == null || memo.Title.IndexOfAny(new[] { '\r', '\n' }) >= 0 || memo.Text == null ||
                    memo.UpdatedUtc == default(DateTime))
                    throw new InvalidDataException("Invalid WorkDesk memo.");
                if (!ValidAttachedImages(memo.Images, memo.Text, Version == 2))
                    throw new InvalidDataException("Invalid WorkDesk memo image.");
            }
            var tasksById = Tasks.ToDictionary(task => task.Id);
            foreach (var task in Tasks.Where(item => item.ParentId != null))
            {
                WorkItem parent;
                if (tasksById.TryGetValue(task.ParentId, out parent))
                {
                    if (parent.ParentId != null || (parent.CompletedUtc.HasValue && !task.CompletedUtc.HasValue) ||
                        (parent.Suspended && !task.CompletedUtc.HasValue && !task.Suspended))
                        throw new InvalidDataException("Invalid WorkDesk subtask relationship.");
                }
                else if (Version == 1) throw new InvalidDataException("Missing WorkDesk parent task.");
            }
            var groups = TaskGroupNames();
            TaskGroups = groups.Count == 0 ? null : groups;
            if (ArchiveMonths != null && (Version != 2 || ArchiveMonths.Any(month => month == null || !month.IsValid) ||
                ArchiveMonths.Select(month => month.FileId).Distinct().Count() != ArchiveMonths.Count))
                throw new InvalidDataException("Invalid WorkDesk archive index.");

            var summaryKeys = new HashSet<string>();
            foreach (var summary in Summaries)
            {
                DateTime date;
                if (summary == null ||
                    !DateTime.TryParseExact(summary.Period, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
                    !Enum.IsDefined(typeof(ReportKind), summary.EffectiveKind) ||
                    (summary.Weekly && summary.Kind != ReportKind.Daily && summary.Kind != ReportKind.Weekly) ||
                    (summary.EffectiveKind == ReportKind.Weekly && summary.Period != PeriodKey(date, true)) ||
                    (summary.EffectiveKind == ReportKind.Monthly && date.Day != 1) ||
                    (summary.EffectiveKind == ReportKind.Custom && (summary.SpanDays < 0 || summary.SpanDays > 3650)) ||
                    !summaryKeys.Add(summary.EffectiveKind + summary.Period))
                    throw new InvalidDataException("Invalid WorkDesk summary.");
                summary.Validate(Version == 2);
            }
        }

        internal static void ValidateTasks(IEnumerable<WorkItem> tasks)
        {
            var ids = new HashSet<string>();
            foreach (var item in tasks)
            {
                if (item == null || String.IsNullOrEmpty(item.Id) || !ids.Add(item.Id) ||
                    String.IsNullOrWhiteSpace(item.Title) || item.LeadMinutes < 0 || item.LeadMinutes > WorkItem.MaxLead)
                    throw new InvalidDataException("Invalid WorkDesk task.");
                if (!Enum.IsDefined(typeof(TaskQuadrant), item.Quadrant)) item.Quadrant = TaskQuadrant.Unclassified;
                // Earlier builds could mark a completed child as suspended.
                if (item.CompletedUtc.HasValue) item.Suspended = false;
                item.GroupName = WorkItem.NormalizeGroupName(item.GroupName);
                if (!ValidAttachedImages(item.Images, item.Notes, true))
                    throw new InvalidDataException("Invalid WorkDesk task image.");
            }
        }

        private static bool ValidAttachedImages(List<SummaryImage> images, string text, bool indexed)
        {
            if (images == null) return true;
            var ids = new HashSet<string>();
            return images.All(image => image != null && image.IsValid(indexed) && ids.Add(image.Id) &&
                text != null && text.Contains(image.Marker));
        }
    }
}
