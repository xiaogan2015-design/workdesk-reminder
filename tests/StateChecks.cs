using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WorkDesk;

internal static class StateChecks
{
    private static int assertions;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        assertions++;
    }

    [STAThread]
    public static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Console.Error.WriteLine("Completed {0} assertions before failure.", assertions);
            return 1;
        }
    }

    private static void Run()
    {
        var today = new DateTime(2026, 11, 27, 17, 0, 0, DateTimeKind.Local);
        var now = new DateTimeOffset(today);
        var state = new WorkState();
        Check(state.FocusLimit == 3, "Fresh installations keep the three-item focus default.");
        var expandedFocus = new WorkState { TodayFocusLimit = 5 };
        for (int i = 0; i < 6; i++) expandedFocus.Tasks.Add(new WorkItem { Title = "重点 " + i });
        expandedFocus.SetFocus(today, expandedFocus.Tasks.Select(focusTask => focusTask.Id));
        Check(expandedFocus.FocusItems(today).Length == 5 && expandedFocus.Copy().FocusLimit == 5,
            "A configured focus limit is used when selecting tasks and copying state.");
        var invalidFocus = new WorkState { TodayFocusLimit = 21 };
        invalidFocus.Validate();
        Check(invalidFocus.FocusLimit == 3, "An invalid stored focus limit falls back to three.");
        Check(state.Settings.DailyEnabled && state.Settings.WeeklyEnabled &&
            !state.Settings.MonthlyEnabled && !state.Settings.CustomEnabled,
            "New installations enable daily and weekly reports by default.");
        var oldSchedule = new WorkState { Settings = new ReminderSettings {
            DailyEnabled = false, WeeklyEnabled = false, MonthlyEnabled = false, CustomEnabled = false
        } };
        oldSchedule.Validate();
        Check(oldSchedule.Settings.DailyEnabled, "Older schedules with every report disabled regain a visible report.");
        state.Settings.WeeklyEnabled = true;
        var periodic = new WorkState();
        periodic.Settings.MonthlyEnabled = true;
        periodic.Settings.CustomEnabled = true;
        periodic.Settings.CustomDays = 10;
        periodic.Settings.CustomStart = "2026-11-27";
        periodic.SetSummary(today, ReportKind.Monthly, "月报正文", today.ToUniversalTime());
        periodic.SetSummary(today, ReportKind.Custom, "周期正文", today.ToUniversalTime());
        Check(periodic.FindSummary(today, ReportKind.Monthly).Period == "2026-11-01" &&
            periodic.FindSummary(today.AddDays(9), ReportKind.Custom).Period == "2026-11-27" &&
            periodic.FindSummary(today.AddDays(10), ReportKind.Custom) == null,
            "Monthly and custom reports use stable period starts.");
        Check(!periodic.CollectReminders(new DateTimeOffset(new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Local))).Custom &&
            !periodic.CollectReminders(new DateTimeOffset(new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Local))).Monthly,
            "Saved reports suppress their period reminders.");
        var due = periodic.Copy();
        due.Summaries.Clear();
        var monthEnd = new DateTimeOffset(new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Local));
        var cycleEnd = new DateTimeOffset(new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Local));
        Check(due.CollectReminders(monthEnd).Monthly && !due.CollectReminders(monthEnd.AddDays(-1)).Monthly &&
            due.CollectReminders(cycleEnd).Custom && !due.CollectReminders(cycleEnd.AddDays(-1)).Custom,
            "Monthly and custom reminders occur only on their final local day.");
        var reminded = due.CollectReminders(cycleEnd);
        due.MarkReminded(reminded);
        Check(!due.CollectReminders(cycleEnd).Custom, "Custom reminder marker prevents duplicates.");
        var upcoming = new WorkItem { Title = "复核发布清单", Notes = "等复核结果", DueUtc = now.UtcDateTime.AddMinutes(30) };
        var overdue = new WorkItem { Title = "待回顾", DueUtc = now.UtcDateTime.AddDays(-1) };
        var unscheduled = new WorkItem { Title = "整理资料" };
        state.Tasks.AddRange(new[] { unscheduled, upcoming, overdue });

        Check(state.FilterTasks(TaskFilter.Pending, now).SequenceEqual(new[] { overdue, upcoming, unscheduled }), "Pending order");
        Check(state.FilterTasks(TaskFilter.Today, now).Single() == upcoming, "Today's local date filter");
        Check(state.FilterTasks(TaskFilter.Overdue, now).Single() == overdue, "Overdue filter");
        var completions = new WorkState();
        var midnight = today.Date.ToUniversalTime();
        var firstToday = new WorkItem { Title = "当天零点", CompletedUtc = midnight };
        var latestToday = new WorkItem { Title = "当天完成", CompletedUtc = now.UtcDateTime };
        completions.Tasks.AddRange(new[] {
            firstToday, latestToday,
            new WorkItem { Title = "昨天完成", CompletedUtc = midnight.AddTicks(-1) },
            new WorkItem { Title = "明天完成", CompletedUtc = today.Date.AddDays(1).ToUniversalTime() },
            new WorkItem { Title = "已归档完成", CompletedUtc = now.UtcDateTime, ArchivedUtc = now.UtcDateTime },
            new WorkItem { Title = "尚未完成" }
        });
        Check(completions.FilterTasks(TaskFilter.CompletedToday, now).SequenceEqual(new[] { latestToday, firstToday }),
            "Today's completions use local midnight boundaries, exclude archived tasks, and sort newest first.");
        Check(state.CollectReminders(now.AddSeconds(-1)).Tasks.Single() == overdue, "Task trigger before its boundary");
        Check(!state.CollectReminders(now.AddSeconds(-1)).Daily, "Daily trigger before its boundary");
        Check(!state.CollectReminders(now.AddDays(1)).Weekly, "Weekly trigger on scheduled weekday only");

        var batch = state.CollectReminders(now);
        Check(batch.Daily && batch.Weekly && batch.Tasks.Length == 2, "All reminders on their exact boundary");
        var notified = state.Copy();
        notified.MarkReminded(batch);
        Check(!notified.CollectReminders(now).Any && state.CollectReminders(now).Any, "Deduplication without mutating the prior state");
        Check(notified.CollectReminders(now.AddDays(1)).Daily, "Daily re-arms on another date");
        Check(notified.CollectReminders(now.AddDays(7)).Weekly, "Weekly re-arms on another week");

        var item = notified.Tasks.Find(t => t.Id == upcoming.Id);
        item.SetSchedule(item.DueUtc, item.LeadMinutes);
        Check(!item.ShouldRemind(now.UtcDateTime), "Saving an unchanged schedule keeps its reminder marker");
        item.SetSchedule(item.DueUtc, 45);
        Check(item.ShouldRemind(now.UtcDateTime), "Changing the lead re-arms the reminder");
        item.SetSchedule(item.DueUtc.Value.AddDays(1), 45);
        Check(!item.ShouldRemind(now.UtcDateTime), "Changing the deadline reschedules the reminder");
        item.SetSchedule(now.UtcDateTime, 0);
        Check(item.ShouldRemind(now.UtcDateTime), "Zero lead reminds at the deadline");
        item.SetCompletion(now.UtcDateTime);
        Check(notified.FilterTasks(TaskFilter.Completed, now).Single().CompletedUtc == now.UtcDateTime, "Automatic completion time");
        item.SetCompletion(now.UtcDateTime.AddHours(-2));
        Check(item.CompletedUtc == now.UtcDateTime.AddHours(-2) && !item.ShouldRemind(now.UtcDateTime), "Manual completion time suppresses reminders");
        item.ReminderShown = true;
        item.SetCompletion(null);
        Check(item.ShouldRemind(now.UtcDateTime), "Reopening clears the prior reminder marker");

        state.SetSummary(today, false, "今日工作", now.UtcDateTime);
        state.SetSummary(today, true, "本周工作", now.UtcDateTime);
        state.SetSummary(today.AddDays(2), true, "本周工作已更新", now.UtcDateTime);
        Check(state.Summaries.Count == 2 && state.FindSummary(today.AddDays(-4), true).Text == "本周工作已更新", "One summary per Monday-based week");
        Check(!state.CollectReminders(now).Daily && !state.CollectReminders(now).Weekly, "Existing summaries suppress reminders");
        Check(WorkState.PeriodKey(new DateTime(2027, 1, 1), true) == "2026-12-28", "Week across year boundary");
        state.Tasks.Single(t => t.Id == unscheduled.Id).Title = "整理 [资料]";
        state.Tasks.Single(t => t.Id == unscheduled.Id).SetCompletion(now.UtcDateTime);
        string plan = MarkdownExport.Plan(state, now);
        Check(plan.Contains("- [ ] 复核发布清单") && plan.Contains("- [x] 整理 \\[资料\\]") && plan.Contains("完成时间："), "Markdown plan preserves status, times, and literal titles");
        firstToday.Notes = "完整备注 [保留]\n第二行详情";
        firstToday.Quadrant = TaskQuadrant.Schedule;
        firstToday.LeadMinutes = 45;
        firstToday.ReminderShown = true;
        firstToday.AutoArchivePaused = true;
        completions.SetFocus(now.Date, new[] { firstToday.Id });
        string detailedPlan = MarkdownExport.Plan(completions, now);
        Check(detailedPlan.Contains("事项标识：" + firstToday.Id) &&
            detailedPlan.Contains("今日重点：是（2026-11-27）") && detailedPlan.Contains("今日重点顺序：1") &&
            detailedPlan.Contains("四象限：重要不紧急") && detailedPlan.Contains("提前提醒分钟数：45") &&
            detailedPlan.Contains("已提醒：是") && detailedPlan.Contains("暂停自动归档：是") &&
            detailedPlan.Contains("截止时间：无") &&
            detailedPlan.Contains("完成时间 UTC：" + midnight.ToString("o")) &&
            detailedPlan.Contains("事项详情：完整备注 \\[保留\\]\n    第二行详情"),
            "Detailed plans preserve identity, planning, reminder settings, precise times and full multiline notes.");
        string formatted = "    保留 Markdown 缩进\r\n\r\n- 工作事项";
        string dailyMarkdown = MarkdownExport.Summary(false, today, formatted);
        Check(dailyMarkdown.Contains("日报 · 2026-11-27\n\n    保留 Markdown 缩进\n\n- 工作事项"), "Individual Markdown preserves formatting");
        string archive = MarkdownExport.Archive(state, now);
        Check(archive.StartsWith("# 待办笔记备份\n", StringComparison.Ordinal) &&
            archive.Contains("日报 · 2026-11-27") && archive.Contains("周报 · 2026-11-23 至 2026-11-29") &&
            archive.Contains("本周工作已更新") && archive.Contains("复核发布清单"), "Archive contains tasks and reports");

        var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WorkDesk.Checks." + Guid.NewGuid().ToString("N"));
        var store = new StateStore(folder);
        var backup = new StateStore(Path.Combine(folder, "backup"));
        string markdownFile = Path.Combine(folder, "archive.md");
        string picturesFile = Path.Combine(folder, "汇总 示例.md");
        string selectedFile = Path.Combine(folder, "selected.md");
        string allFile = Path.Combine(folder, "all.md");
        string htmlFile = Path.Combine(folder, "带图 总结.html");
        string selectedZip = Path.Combine(folder, "带图 总结.zip");
        var image = new SummaryImage {
            Id = Guid.NewGuid().ToString("N"),
            Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a9a8AAAAASUVORK5CYII="
        };
        try
        {
            Check(store.Load().Tasks.Count == 0, "Fresh installation");
            notified.Appearance = null;
            notified.Archiving = null;
            store.Save(notified);
            var loaded = new StateStore(folder).Load();
            Check(loaded.Appearance.InterfaceSize == 14 && loaded.Appearance.EditorSize == 14 && loaded.Appearance.InterfaceFont == null,
                "Legacy settings without typography use the existing defaults.");
            Check(loaded.Appearance.Palette == ThemeColor.ClassicPurple && loaded.Appearance.Layout == WorkspaceStyle.Original,
                "A legacy state uses the original appearance.");
            Check(loaded.FocusLimit == 3, "An older saved state without a focus-limit field keeps the three-item default.");
            Check(loaded.Archiving.CompletedDays == 0 && loaded.Archiving.OverdueDays == 0 && loaded.Tasks.All(t => !t.ArchivedUtc.HasValue),
                "Legacy files keep both archive rules disabled and their tasks active.");
            Check(loaded.Tasks.Any(t => t.Title == upcoming.Title) && !loaded.CollectReminders(now).Daily, "Round-trip Chinese text and reminder deduplication");
            Check(loaded.Tasks.All(t => t.Quadrant == TaskQuadrant.Unclassified) && loaded.FocusItems(today).Length == 0,
                "Older tasks start unclassified and no focus entries are inferred.");
            Check(loaded.Tasks.Single(t => t.Id == upcoming.Id).DueUtc == item.DueUtc, "Round-trip UTC timestamps");
            state.TodayFocusLimit = 5;
            store.Save(state);
            Check(new StateStore(folder).Load().FocusLimit == 5,
                "The configured focus limit survives indexed state storage.");
            Check(new StateStore(folder).Load().FindSummary(today, true).Text == "本周工作已更新", "Round-trip weekly summary");
            File.WriteAllText(store.FilePath, "invalid JSON");
            var recovery = new StateStore(folder);
            Check(recovery.Load().LastDailyReminder != null && recovery.Recovered, "Read prior version when primary is corrupt");
            recovery.Save(state);
            Check(!recovery.Recovered && new StateStore(folder).Load().Summaries.Count == 2, "Restore primary without replacing last valid backup");
            Directory.CreateDirectory(Path.GetDirectoryName(backup.FilePath));
            state.Appearance = new AppearanceSettings { InterfaceFont = "Segoe UI", InterfaceSize = 17, EditorFont = "Consolas", EditorSize = 26,
                Palette = ThemeColor.NeutralGray, Layout = WorkspaceStyle.TopNav };
            store.BackUp(backup.FilePath, state);
            var backupState = backup.Load();
            Check(backupState.Tasks.Count == state.Tasks.Count && backupState.Summaries.Count == 2 && backupState.Settings.WeeklyEnabled &&
                backupState.FocusLimit == 5,
                "JSON backup can be loaded as complete application data");
            Check(backupState.Appearance.InterfaceFont == "Segoe UI" && backupState.Appearance.InterfaceSize == 17 &&
                backupState.Appearance.EditorFont == "Consolas" && backupState.Appearance.EditorSize == 26,
                "Complete backups preserve the two font configurations.");
            Check(backupState.Appearance.Palette == ThemeColor.NeutralGray && backupState.Appearance.Layout == WorkspaceStyle.TopNav,
                "Complete backups preserve the two independent appearance settings.");
            var periodicStore = new StateStore(Path.Combine(folder, "periodic"));
            periodicStore.Save(periodic);
            var periodicLoaded = periodicStore.Load();
            Check(periodicLoaded.Settings.CustomStart == "2026-11-27" && periodicLoaded.Settings.CustomDays == 10 &&
                periodicLoaded.FindSummary(today, ReportKind.Monthly).Text == "月报正文" &&
                periodicLoaded.FindSummary(today, ReportKind.Custom).Text == "周期正文",
                "Monthly and custom settings and reports survive indexed storage.");
            var periodicBackup = new StateStore(Path.Combine(folder, "periodic-backup"));
            Directory.CreateDirectory(periodicBackup.DataDirectory);
            periodicStore.BackUp(periodicBackup.FilePath, periodicLoaded);
            Check(periodicBackup.Load().FindSummary(today, ReportKind.Custom).SpanDays == 10 &&
                MarkdownExport.Archive(periodicLoaded, now).Contains("月报 · 2026-11-01 至 2026-11-30") &&
                MarkdownExport.Archive(periodicLoaded, now).Contains("自定义总结 · 2026-11-27 至 2026-12-06"),
                "New report types export with their own period boundaries.");
            var unknown = new AppearanceSettings { Palette = (ThemeColor)100, Layout = (WorkspaceStyle)100 };
            unknown.Normalize();
            Check(unknown.Palette == ThemeColor.ClassicPurple && unknown.Layout == WorkspaceStyle.Original,
                "Unknown appearance settings fall back to the originals.");
            MarkdownExport.Write(store, markdownFile, detailedPlan);
            Check(File.ReadAllText(markdownFile) == detailedPlan, "Exported task lists retain every detailed field.");
            MarkdownExport.Write(store, markdownFile, archive);
            Check(File.ReadAllText(markdownFile) == archive, "Markdown file preserves Chinese text and line breaks");
            state.SetSummary(today, false, image.Marker, now.UtcDateTime, new System.Collections.Generic.List<SummaryImage> { image });
            store.BackUp(backup.FilePath, state);
            var imageBackup = backup.Load().FindSummary(today, false);
            Check(imageBackup.Images.Single().Png == image.Png && imageBackup.Text == image.Marker, "JSON backups preserve image-only reports and their bytes");
            string illustrated = MarkdownExport.Archive(state, now);
            MarkdownExport.WriteWithImages(store, picturesFile, illustrated, imageBackup.Images);
            string link = "![截图](data:image/png;base64," + image.Png + ")";
            string copied = MarkdownExport.WithEmbeddedImages(illustrated, imageBackup.Images);
            Check(copied.Contains(link) && File.ReadAllText(picturesFile) == copied &&
                Directory.GetDirectories(folder, "workdesk-images-*").Length == 0,
                "Both Markdown export and copied Markdown include the PNG without a folder or local file link.");
            MarkdownExport.WriteWithImages(store, picturesFile, illustrated, imageBackup.Images);
            Check(File.ReadAllText(picturesFile).Contains(link), "Re-exporting Markdown safely reuses the same image");
            var oldPixels = new byte[] { 12, 56, 209, 0, 211, 100, 7, 0 };
            var legacyBitmap = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, oldPixels, 8);
            var oldImage = new SummaryImage { Id = Guid.NewGuid().ToString("N"), Png = SummaryImageCodec.Encode(legacyBitmap) };
            var legacyDay = today.AddDays(-1);
            state.SetSummary(legacyDay, false, "需要恢复的截图\n" + oldImage.Marker, now.UtcDateTime,
                new System.Collections.Generic.List<SummaryImage> { oldImage });
            state.SetSummary(today.AddDays(-2), false, "没有勾选的总结\n<script>alert(1)</script>", now.UtcDateTime);
            store.Save(state);
            var restored = store.Load();
            var recoveredImage = restored.FindSummary(legacyDay, false).Images.Single();
            Check(RgbAndAlpha(recoveredImage).SequenceEqual(new byte[] { 12, 56, 209, 255, 211, 100, 7, 255 }),
                "Existing screenshots with zero alpha recover their original colors.");
            var transparent = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
                new byte[] { 12, 56, 209, 0, 211, 100, 7, 127 }, 8);
            Check(ReferenceEquals(transparent, SummaryImageCodec.RestoreScreenshotOpacity(transparent)),
                "Intentional transparency remains unchanged.");
            var selection = new[] { restored.FindSummary(legacyDay, false), restored.FindSummary(today, true) };
            MarkdownExport.WriteSummaries(store, selectedFile, selection);
            string selectedText = File.ReadAllText(selectedFile);
            Check(selectedText.Contains("# 工作总结") && selectedText.Contains("## 日报 · 2026-11-26") &&
                selectedText.Contains("## 周报 · 2026-11-23") && !selectedText.Contains("2026-11-25") && !selectedText.Contains(image.Png),
                "Selected export merges only checked reports.");
            Check(selectedText.Contains("data:image/png;base64," + recoveredImage.Png) && !selectedText.Contains("workdesk-image:"),
                "Selected export directly embeds only the chosen image, with repaired opacity.");
            MarkdownExport.WriteSummaries(store, allFile, restored.Summaries.ToArray());
            string allText = File.ReadAllText(allFile);
            Check(allText.Contains(link) && allText.Contains(recoveredImage.Png) && !allText.Contains("workdesk-image:"),
                "Selecting all saved reports embeds pictures from multiple reports.");
            MarkdownExport.WriteSummaries(store, htmlFile, restored.Summaries.ToArray());
            string html = File.ReadAllText(htmlFile);
            Check(html.Contains("&lt;script&gt;alert(1)&lt;/script&gt;") && !html.Contains("<script>") &&
                html.Contains("<img alt=\"截图\" src=\"data:image/png;base64," + image.Png + "\">") &&
                html.Contains("<img alt=\"截图\" src=\"data:image/png;base64," + recoveredImage.Png + "\">"),
                "The browser export embeds both images and treats authored text as text.");
            MarkdownExport.WriteSummaries(store, selectedZip, selection);
            using (var stream = File.OpenRead(selectedZip))
            using (var archiveFile = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var zippedPng = archiveFile.Entries.Single(entry => entry.FullName.EndsWith("/" + oldImage.Id + ".png", StringComparison.Ordinal));
                using (var body = new StreamReader(archiveFile.GetEntry("带图 总结.md").Open()))
                    Check(body.ReadToEnd() == selectedText.Replace("data:image/png;base64," + recoveredImage.Png, "./" + zippedPng.FullName) &&
                        archiveFile.Entries.Count == 2, "ZIP includes only the selected Markdown and its relative image");
                using (var embedded = zippedPng.Open())
                using (var png = new MemoryStream())
                {
                    embedded.CopyTo(png);
                    Check(png.ToArray().SequenceEqual(recoveredImage.ReadPng()), "Packaged PNG preserves the exported bytes");
                }
            }
            try { bool startup; StateStore.ReadTransferPackage(selectedZip, out startup); throw new Exception("An ordinary Markdown ZIP is not a transfer package."); }
            catch (InvalidDataException) { Check(true, "An ordinary Markdown ZIP cannot replace application data."); }
            try { MarkdownExport.Write(store, store.FilePath, archive); throw new Exception("The live file cannot be exported over."); }
            catch (IOException) { Check(store.Load().Tasks.Count == 3, "Export cannot replace the live state file"); }
            CheckTaskArchiving(store, backup, now);
            CheckTransferPackage(store, folder, image, now);
            CheckStorageAndBackups(folder, image, today);
            CheckLegacyChecklistData(store, backup, today);
            CheckContentImport(folder, image);
            CheckSubtaskData(folder, now);
            CheckSuspendedTasks(folder, now);
            CheckPendingTaskMoves(folder, now);
            CheckMemoContent(folder, now, image);
        }
        finally
        {
            File.Delete(store.FilePath);
            File.Delete(store.FilePath + ".bak");
            File.Delete(store.FilePath + ".tmp");
            File.Delete(markdownFile);
            File.Delete(picturesFile);
            File.Delete(selectedFile);
            File.Delete(allFile);
            File.Delete(htmlFile);
            File.Delete(selectedZip);
            if (File.Exists(backup.FilePath)) File.Delete(backup.FilePath);
            if (Directory.Exists(Path.GetDirectoryName(backup.FilePath))) Directory.Delete(Path.GetDirectoryName(backup.FilePath));
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        Console.WriteLine("Passed {0} state and reminder checks.", assertions);
    }

    private static void CheckMemoContent(string folder, DateTimeOffset now, SummaryImage image)
    {
        var store = new StateStore(Path.Combine(folder, "memos"));
        var state = new WorkState();
        state.Tasks.Add(new WorkItem { Title = "交付事项" });
        state.SetSummary(now.Date, false, "总结正文", now.UtcDateTime);
        store.Save(state);
        Check(!store.Load().Memos.Any(), "Data saved without memos reads as an empty collection.");

        var memo = new Memo { Id = Guid.NewGuid().ToString("N"), Title = "", UpdatedUtc = now.UtcDateTime,
            Text = "第一行\n\n> 原文引用\n## 工作总结\n- [ ] 原文清单\n![旧文字](missing.png)\n" };
        var named = new Memo { Id = Guid.NewGuid().ToString("N"), Title = "要问的问题", UpdatedUtc = now.UtcDateTime.AddMinutes(1),
            Text = image.Marker, Images = new System.Collections.Generic.List<SummaryImage> { image } };
        var edited = state.Copy();
        edited.SetMemo(memo);
        edited.SetMemo(named);
        Check(!state.Memos.Any(), "A memo change stays in its candidate state until commit.");
        store.Save(edited);
        Check(store.Load().Memos.Single(item => item.Id == memo.Id).Text == memo.Text, "Memo text is preserved in the live local data.");
        var storedImage = store.Load().Memos.Single(item => item.Id == named.Id).Images.Single();
        Check(storedImage.FileId != null && RgbAndAlpha(storedImage).SequenceEqual(RgbAndAlpha(image)),
            "A saved image-only memo uses the shared image directory and preserves the pixels.");
        var markdownPath = Path.Combine(store.DataDirectory, "memos.md");
        var separatePath = Path.Combine(store.DataDirectory, "memos-separate.md");
        var zipPath = Path.Combine(store.DataDirectory, "memos.zip");
        var backupPath = Path.Combine(store.DataDirectory, "full-backup.md");
        var htmlPath = Path.Combine(store.DataDirectory, "full-backup.html");
        var markdown = MarkdownExport.Memos(edited.Memos);
        var images = MarkdownExport.MemoImages(edited.Memos);
        MarkdownExport.WriteWithImages(store, markdownPath, markdown, images);
        MarkdownExport.WriteWithImages(store, separatePath, markdown, images, true);
        MarkdownExport.WriteWithImages(store, zipPath, markdown, images);
        MarkdownExport.WriteWithImages(store, backupPath, MarkdownExport.Archive(edited, now), images);
        MarkdownExport.WriteWithImages(store, htmlPath, MarkdownExport.Archive(edited, now), images);
        Check(File.ReadAllText(htmlPath).Contains("data:image/png;base64,"), "Full HTML exports embed memo images.");
        foreach (var path in new[] { markdownPath, separatePath, zipPath, backupPath })
        {
            int missing;
            var imported = ContentImport.ReadMemos(path, out missing);
            var importedImage = imported[0].Images.Single();
            Check(missing == 0 && imported[0].Id == named.Id && imported[0].Title == named.Title &&
                imported[0].Text == importedImage.Marker && RgbAndAlpha(importedImage).SequenceEqual(RgbAndAlpha(image)) &&
                imported[1].Id == memo.Id && imported[1].DisplayTitle == Memo.Untitled && imported[1].Text == memo.Text &&
                imported[1].UpdatedUtc == memo.UpdatedUtc, "Memo import preserves title, ID, timestamp, line breaks and literal Markdown.");
            int count;
            var first = ContentImport.MergeMemos(state, imported, out count);
            Check(count == 2 && first.Memos.Count() == 2 &&
                ContentImport.MergeMemos(first, imported, out count).Memos.Count() == 2 && count == 0,
                "Memo imports skip known IDs without replacing existing records.");
        }
        Check(ContentImport.Read(backupPath, true).Tasks.Single().Title == "交付事项" &&
            ContentImport.Read(backupPath, false).Summaries.Single().Text == "总结正文",
            "Memos in a full export do not turn into tasks or alter report text.");
    }

    private static void CheckPendingTaskMoves(string folder, DateTimeOffset now)
    {
        var parent = new WorkItem { Title = "父事项", DueUtc = now.UtcDateTime.AddHours(-2), GroupName = "项目组" };
        var child = new WorkItem { Title = "子事项", ParentId = parent.Id, DueUtc = now.UtcDateTime.AddDays(1), GroupName = parent.GroupName };
        var task = new WorkItem { Title = "普通事项", DueUtc = now.UtcDateTime.AddHours(-1) };
        var archiveParent = new WorkItem { Title = "有归档子事项" };
        var archived = new WorkItem { Title = "已归档的子事项", ParentId = archiveParent.Id, ArchivedUtc = now.UtcDateTime };
        var state = new WorkState();
        state.Tasks.AddRange(new[] { child, task, parent, archiveParent, archived });
        var store = new StateStore(Path.Combine(folder, "pending-order"));
        store.Save(state);
        state = store.Load();
        Check(state.FilterTasks(TaskFilter.Today, now, useManualOrder: true).Select(item => item.Id).SequenceEqual(new[] { parent.Id, task.Id }),
            "Existing data starts in due-date order.");
        Check(state.MovePendingTask(parent.Id, task.Id, TaskDrop.After, false, false, now) &&
            state.FilterTasks(TaskFilter.Pending, now, useManualOrder: true).Select(item => item.Id).Take(3).SequenceEqual(new[] { task.Id, parent.Id, child.Id }) &&
            state.FilterTasks(TaskFilter.Today, now, useManualOrder: true).Select(item => item.Id).SequenceEqual(new[] { task.Id, parent.Id }) &&
            state.FilterTasks(TaskFilter.Overdue, now, useManualOrder: true).First().Id == parent.Id &&
            state.FilterTasks(TaskFilter.Pending, now).First().Id == parent.Id,
            "A parent moves with its hidden child, and only the two drag filters share manual order.");
        Check(!state.MovePendingTask(archiveParent.Id, parent.Id, TaskDrop.Inside, false, false, now) &&
            !state.MovePendingTask(parent.Id, child.Id, TaskDrop.Inside, true, false, now) &&
            !state.MovePendingTask(task.Id, child.Id, TaskDrop.Inside, true, false, now) &&
            !state.MovePendingTask(task.Id, parent.Id, TaskDrop.Before, false, true, now),
            "Reject nesting under children, nesting tasks with archived children, and cross-group row reordering.");
        Check(state.MovePendingTask(task.Id, parent.Id, TaskDrop.Inside, false, true, now) &&
            state.FindTask(task.Id).ParentId == parent.Id && state.FindTask(task.Id).GroupName == parent.GroupName &&
            state.MovePendingTask(task.Id, child.Id, TaskDrop.Before, true, true, now),
            "A task can join a parent in another group and be sorted among its siblings.");
        Check(state.MovePendingTask(child.Id, parent.Id, TaskDrop.Before, false, true, now) &&
            state.FindTask(child.Id).ParentId == null && state.FindTask(child.Id).GroupName == parent.GroupName,
            "Dropping a child at a root row edge promotes it and preserves its group.");
        store.Save(state);
        var reopened = store.Load();
        Check(reopened.FilterTasks(TaskFilter.Pending, now, useManualOrder: true).Select(item => item.Id).Take(3).SequenceEqual(new[] { child.Id, parent.Id, task.Id }) &&
            reopened.FindTask(child.Id).ParentId == null && reopened.FindTask(task.Id).ParentId == parent.Id,
            "Manual order and updated parent relationships survive reopening.");
    }

    private static void CheckSuspendedTasks(string folder, DateTimeOffset now)
    {
        var store = new StateStore(Path.Combine(folder, "suspension"));
        var state = new WorkState { Archiving = new ArchiveSettings { OverdueDays = 1 } };
        var parent = new WorkItem { Title = "待确认", DueUtc = now.UtcDateTime.AddHours(-1) };
        var child = new WorkItem { Title = "子事项", ParentId = parent.Id, DueUtc = now.UtcDateTime.AddDays(-2) };
        var done = new WorkItem { Title = "完成的子事项", ParentId = parent.Id, CompletedUtc = now.UtcDateTime };
        var archived = new WorkItem { Title = "归档的子事项", ParentId = parent.Id, ArchivedUtc = now.UtcDateTime };
        state.Tasks.AddRange(new[] { parent, child, done, archived });
        state.SetFocus(now.Date, new[] { parent.Id, child.Id });
        store.Save(state);

        var original = store.Load();
        var next = original.Copy();
        next.SetTaskSuspended(next.FindTask(parent.Id), true);
        Check(!original.FindTask(archived.Id).Suspended && next.FindTask(archived.Id).Suspended,
            "Suspending a parent updates archived children on the candidate state only.");
        store.Save(next);
        var saved = store.Load();
        Check(new System.Collections.Generic.HashSet<string>(saved.FilterTasks(TaskFilter.Suspended, now).Select(item => item.Id))
                .SetEquals(new[] { parent.Id, child.Id }) &&
            new[] { TaskFilter.Pending, TaskFilter.Today, TaskFilter.Overdue }
                .All(filter => !saved.FilterTasks(filter, now).Any()) &&
            !saved.CollectReminders(now).Tasks.Any() && saved.FocusItems(now.Date).Length == 0 &&
            !saved.Archiving.ShouldArchive(saved.FindTask(child.Id), now.UtcDateTime),
            "Suspended tasks stay out of pending filters, reminders, focus and automatic archiving after reopening.");
        Check(saved.FilterTasks(TaskFilter.Completed, now).Single().Id == done.Id &&
            saved.FilterTasks(TaskFilter.CompletedToday, now).Single().CompletedUtc == done.CompletedUtc,
            "Suspending a parent preserves a completed child and its completion time.");
        saved.FindTask(done.Id).Suspended = true;
        store.Save(saved);
        saved = store.Load();
        Check(!saved.FindTask(done.Id).Suspended && saved.FindTask(done.Id).CompletedUtc == done.CompletedUtc,
            "Reopening data from earlier builds clears suspension flags on completed children.");
        string markdown = Path.Combine(folder, "suspension.md");
        File.WriteAllText(markdown, MarkdownExport.Plan(saved, now));
        var imported = ContentImport.Read(markdown, true).Merge(new WorkState(), true);
        Check(imported.Tasks.Count == 4 && imported.Tasks.Count(item => item.Suspended) == 3 && !imported.FindTask(done.Id).Suspended &&
            imported.FindTask(done.Id).CompletedUtc == done.CompletedUtc && imported.FindTask(archived.Id).ArchivedUtc.HasValue,
            "Markdown round-trips suspended, completed and archived information.");
        saved.SetTaskSuspended(saved.FindTask(parent.Id), false);
        Check(saved.FilterTasks(TaskFilter.Pending, now).Single().Id == parent.Id &&
            saved.CollectReminders(now).Tasks.Single().Id == parent.Id &&
            saved.FindTask(child.Id).Suspended && saved.FindTask(child.Id).DueUtc == child.DueUtc,
            "Resuming the parent restores its reminder and keeps its child suspended with the same deadline.");
    }

    private static void CheckSubtaskData(string folder, DateTimeOffset now)
    {
        var store = new StateStore(Path.Combine(folder, "subtasks"));
        var parent = new WorkItem { Title = "复盘", GroupName = "团队协作" };
        var child = new WorkItem { Title = "撰写复盘稿", ParentId = parent.Id, GroupName = parent.GroupName };
        var archived = new WorkItem { Title = "整理指标", ParentId = parent.Id, GroupName = parent.GroupName, ArchivedUtc = now.UtcDateTime };
        var state = new WorkState();
        state.Tasks.AddRange(new[] { parent, child, archived });
        store.Save(state);
        var saved = store.Load();
        int archivedPending;
        Check(!saved.ArchiveMonths.Single().Items.IsValueCreated && saved.HasTaskChildren(parent.Id) &&
            saved.UnfinishedTaskChildren(parent.Id, out archivedPending) == 2 && archivedPending == 1,
            "Archived unfinished children count, without eager archive loading on startup.");

        var moved = saved.Copy();
        moved.FindTask(parent.Id).GroupName = "项目交付";
        moved.UpdateTaskChildren(parent.Id, item => item.GroupName = "项目交付");
        store.Save(moved);
        Check(store.Load().FindTask(child.Id).GroupName == "项目交付" && store.Load().FindTask(archived.Id).GroupName == "项目交付" &&
            saved.FindTask(archived.Id).GroupName == "团队协作", "Moving a parent updates active and archived children while preserving old snapshots.");

        string package = Path.Combine(folder, "subtasks-transfer.zip");
        store.WriteTransferPackage(package, moved, false);
        bool startup;
        var restored = StateStore.ReadTransferPackage(package, out startup);
        Check(restored.FindTask(child.Id).ParentId == parent.Id && restored.FindTask(archived.Id).ParentId == parent.Id,
            "A transfer package round-trips active and archived links.");

        string markdown = Path.Combine(folder, "subtasks.md");
        File.WriteAllText(markdown, MarkdownExport.Plan(moved, now));
        var imported = ContentImport.Read(markdown, true);
        var fresh = imported.Merge(new WorkState(), true);
        Check(imported.DetachedSubtasks == 0 && fresh.FindTask(child.Id).ParentId == parent.Id &&
            fresh.FindTask(archived.Id).ParentId == parent.Id, "A Markdown export round-trips parent IDs even when children precede parents.");

        File.WriteAllText(markdown, "- [ ] Child\n  - 事项标识：child\n  - 父事项标识：parent\n" +
            "- [ ] Parent\n  - 事项标识：parent\n- [ ] Grandchild\n  - 父事项标识：child\n" +
            "- [ ] Orphan\n  - 父事项标识：missing\n- [ ] Loop\n  - 事项标识：loop\n  - 父事项标识：loop\n");
        imported = ContentImport.Read(markdown, true);
        fresh = imported.Merge(new WorkState(), true);
        Check(imported.DetachedSubtasks == 3 && fresh.Tasks.Single(item => item.ParentId != null).Id == "child",
            "Import preserves valid links and detaches missing, deeper and self-referencing links.");

        var deleted = moved.Copy();
        deleted.Tasks.RemoveAll(item => item.Id == parent.Id);
        deleted.UpdateTaskChildren(parent.Id, item => item.ParentId = null);
        store.Save(deleted);
        saved = store.Load();
        Check(saved.FindTask(parent.Id) == null && saved.FindTask(child.Id).ParentId == null && saved.FindTask(archived.Id).ParentId == null,
            "Deleting a parent clears both links while preserving the children.");
    }

    private static void CheckContentImport(string parent, SummaryImage image)
    {
        string folder = Path.Combine(parent, "content-import");
        Directory.CreateDirectory(folder);
        var store = new StateStore(Path.Combine(folder, "data"));
        var now = DateTimeOffset.Now;
        var task = new WorkItem {
            Title = "事项 [完整] \\ 标题", Notes = "第一行 [原文]\n  保留缩进\n" + image.Marker,
            Images = new System.Collections.Generic.List<SummaryImage> { image },
            CreatedUtc = now.UtcDateTime.Date.AddDays(-2).AddHours(10), DueUtc = now.UtcDateTime.AddMinutes(30), LeadMinutes = 45, ReminderShown = true,
            AutoArchivePaused = true, Quadrant = TaskQuadrant.Schedule, GroupName = "交付 [A] \\ 团队"
        };
        var completed = new WorkItem { Title = "已完成", CompletedUtc = now.UtcDateTime.AddTicks(-1234) };
        var archived = new WorkItem { Title = "已归档", ArchivedUtc = now.UtcDateTime.AddDays(-1), GroupName = "往期" };
        var source = new WorkState();
        source.Tasks.AddRange(new[] { task, completed, archived });
        source.SetFocus(now.Date, new[] { task.Id });
        source.SetSummary(now.Date, false, "日报正文\n" + image.Marker, now.UtcDateTime, task.Images);
        source.SetSummary(now.Date, true, "周报正文\n" + image.Marker, now.UtcDateTime, task.Images);
        string plan = MarkdownExport.Plan(source, now);
        string filteredPlan = MarkdownExport.Plan(source, now, new System.Collections.Generic.HashSet<string> { archived.Id });
        Check(filteredPlan.Contains(archived.Id) && !filteredPlan.Contains(task.Id) && !filteredPlan.Contains(completed.Id),
            "A selected subset exports matching archived tasks and omits other tasks.");
        foreach (string mode in new[] { "embedded.md", "separate.md", "packed.zip" })
        {
            string file = Path.Combine(folder, mode);
            MarkdownExport.WriteWithImages(store, file, plan, task.Images, mode == "separate.md");
            var imported = ContentImport.Read(file, true);
            var merged = imported.Merge(new WorkState(), true);
            var actual = merged.Tasks.Single(item => item.Id == task.Id);
            Check(imported.Added == 3 && imported.MissingImages == 0 && actual.Title == task.Title &&
                actual.Notes.Replace(actual.Images.Single().Marker, image.Marker) == task.Notes &&
                actual.CreatedUtc == task.CreatedUtc && actual.DueUtc == task.DueUtc && actual.LeadMinutes == 45 && actual.ReminderShown && actual.AutoArchivePaused &&
                actual.Quadrant == task.Quadrant && RgbAndAlpha(actual.Images.Single()).SequenceEqual(RgbAndAlpha(image)),
                "All list export modes import exact task metadata, escaped text and image pixels.");
            Check(merged.Tasks.Single(item => item.Id == completed.Id).CompletedUtc == completed.CompletedUtc &&
                merged.Tasks.Single(item => item.Id == archived.Id).ArchivedUtc == archived.ArchivedUtc &&
                merged.FocusItems(now.Date).Single().Id == task.Id,
                "Import preserves precise completion/archive times and today's focus.");
            Check(actual.GroupName == task.GroupName && merged.Tasks.Single(item => item.Id == completed.Id).GroupName == null &&
                merged.TaskGroupNames().SequenceEqual(new[] { task.GroupName, archived.GroupName }),
                "All Markdown and ZIP modes round-trip escaped group names and accept older ungrouped entries.");
            store.Save(merged);
            Check(store.Load().Tasks.Single(item => item.Id == task.Id).Images.Single().ReadPng().Length > 0 &&
                store.Load().ArchivedTasks().Single().Id == archived.Id,
                "Imported task images and archive status survive saving and reopening.");
            var reopened = store.Load();
            Check(reopened.Tasks.Single(item => item.Id == task.Id).CreatedUtc == task.CreatedUtc &&
                !reopened.ArchivedTasks().Single().CreatedUtc.HasValue &&
                reopened.ArchivedTasks().Single().GroupName == archived.GroupName && reopened.TaskGroupNames().Contains(archived.GroupName),
                "Saved tasks preserve known and unknown creation dates and archived group names.");
            var duplicate = ContentImport.Read(file, true);
            duplicate.Merge(merged, true);
            Check(duplicate.Added == 0 && duplicate.Duplicates == 3, "Reimporting a list skips existing task identifiers.");
            if (mode == "separate.md") Check(!File.ReadAllText(file).Contains("base64,"), "Independent-image Markdown contains relative paths instead of encoded pixels.");
        }
        foreach (string mode in new[] { "reports-embedded.md", "reports-separate.md", "reports.zip" })
        {
            string file = Path.Combine(folder, mode);
            MarkdownExport.WriteSummaries(store, file, source.Summaries.ToArray(), mode == "reports-separate.md");
            var imported = ContentImport.Read(file, false);
            var merged = imported.Merge(new WorkState(), false);
            Check(imported.Added == 2 && merged.Summaries.Count == 2 && imported.MissingImages == 0 &&
                merged.Summaries.All(summary => RgbAndAlpha(summary.Images.Single()).SequenceEqual(RgbAndAlpha(image))),
                "Both daily and weekly summaries import images from embedded, separate and ZIP exports.");
            imported.Merge(merged, false);
            Check(imported.Added == 0 && imported.Duplicates == 2, "Existing report periods are preserved when importing duplicates.");
            store.Save(merged);
            Check(store.Load().Summaries.All(summary => summary.Images.Single().ReadPng().Length > 0),
                "Imported summary images survive saving and reopening.");
        }
        string rootImage = Path.Combine(folder, "picture.png");
        File.WriteAllBytes(rootImage, image.ReadPng());
        string mixedFile = Path.Combine(folder, "mixed.md");
        File.WriteAllText(mixedFile, "# 日报 · " + WorkState.PeriodKey(now.Date, false) + "\n\n正文\n![a](picture.png)\n" +
            "![b](data:image/png;base64," + image.Png + ")\n![c](missing.png)\n![d](../outside.png)\n![e](https://example.com/image.png)\n![f](data:image/png;base64,AAAA)");
        var mixed = ContentImport.Read(mixedFile, false);
        Check(mixed.Summaries.Single().Images.Count == 2 && mixed.MissingImages == 4 && mixed.Summaries.Single().Text.Contains("正文"),
            "Mixed image forms import together, while missing, external, traversing and corrupt images are skipped.");
        File.WriteAllBytes(Path.Combine(folder, "picture (1).png"), image.ReadPng());
        string wrapped = image.Png.Insert(image.Png.Length / 2, "\n");
        File.WriteAllText(mixedFile, "# 日报 · " + WorkState.PeriodKey(now.Date, false) + "\n\n![a](<picture (1).png>)\n![b](data:image/png;base64," + wrapped + ")");
        mixed = ContentImport.Read(mixedFile, false);
        Check(mixed.MissingImages == 0 && mixed.Summaries.Single().Images.Count == 2,
            "Image import handles angle-bracket filenames with spaces and parentheses, and wrapped Base64.");
        File.WriteAllText(mixedFile, "# 日报 · " + WorkState.PeriodKey(now.Date, false) + "\n\n![a](missing.png)");
        mixed = ContentImport.Read(mixedFile, false);
        mixed.Merge(new WorkState(), false);
        Check(mixed.Added == 0 && mixed.MissingImages == 1,
            "An image-only report with a missing image reports the skip without creating an invalid empty report.");
        string nestedZip = Path.Combine(folder, "nested.zip");
        using (var output = File.Create(nestedZip))
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("nested/report.md").Open()))
                writer.Write("# 日报 · " + WorkState.PeriodKey(now.Date, false) + "\n\n正文\n![a](pictures/test.png)\n![b](picture.png)");
            using (var outputImage = zip.CreateEntry("nested/pictures/test.png").Open())
            {
                byte[] png = image.ReadPng();
                outputImage.Write(png, 0, png.Length);
            }
        }
        var nested = ContentImport.Read(nestedZip, false);
        Check(nested.Summaries.Single().Images.Count == 2 && nested.MissingImages == 0,
            "ZIP import resolves nested internal image paths and falls back to files beside the ZIP.");
        string badTime = Path.Combine(folder, "bad-time.md");
        File.WriteAllText(badTime, "# 事项清单\n\n- [ ] 时间无效\n  - 截止时间 UTC：invalid\n");
        try { ContentImport.Read(badTime, true); throw new Exception("Invalid task times must fail."); }
        catch (InvalidDataException) { Check(true, "Invalid task metadata fails before state changes."); }
    }

    private static void CheckTransferPackage(StateStore store, string folder, SummaryImage image, DateTimeOffset now)
    {
        string file = Path.Combine(folder, "换机数据包.zip");
        var source = new WorkState();
        source.Settings.MonthlyEnabled = true;
        source.Appearance.InterfaceSize = 17;
        source.Appearance.GroupTaskRows = true;
        source.TaskGroups = new System.Collections.Generic.List<string> { "项目", "项目", "空分组" };
        source.Tasks.Add(new WorkItem { Title = "当前事项", Notes = image.Marker,
            Images = new System.Collections.Generic.List<SummaryImage> { image } });
        source.Tasks.Add(new WorkItem { Title = "归档事项", ArchivedUtc = now.UtcDateTime, GroupName = "项目" });
        source.SetSummary(now.Date, ReportKind.Monthly, "月报\n" + image.Marker, now.UtcDateTime,
            new System.Collections.Generic.List<SummaryImage> { image });
        source.SetMemo(new Memo { Id = Guid.NewGuid().ToString("N"), Title = "换机备忘", Text = image.Marker, UpdatedUtc = now.UtcDateTime,
            Images = new System.Collections.Generic.List<SummaryImage> { image } });
        try
        {
            store.WriteTransferPackage(file, source, true);
            bool startup;
            var transferred = StateStore.ReadTransferPackage(file, out startup);
            Check(startup && transferred.Appearance.InterfaceSize == 17 && transferred.Settings.MonthlyEnabled &&
                transferred.Tasks.Count == 2 && transferred.Tasks.Single(task => task.ArchivedUtc.HasValue).Title == "归档事项" &&
                transferred.Tasks.Single(task => task.Images != null).Images.Single().Png == image.Png &&
                transferred.FindSummary(now.Date, ReportKind.Monthly).Images.Single().Png == image.Png &&
                transferred.Memos.Single().Images.Single().Png == image.Png,
                "A transfer ZIP retains settings, tasks, memos, reports, images, and startup preference.");
            Check(transferred.Appearance.GroupTaskRows == true &&
                transferred.TaskGroupNames().SequenceEqual(new[] { "项目", "空分组" }) &&
                transferred.Tasks.Single(task => task.ArchivedUtc.HasValue).GroupName == "项目",
                "Full transfers preserve group memberships, distinct and unused groups, and the selected view.");
            using (var stream = File.OpenRead(file))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                Check(zip.Entries.Count == 2 && zip.GetEntry("WorkDesk-data.json") != null && zip.GetEntry("startup.txt") != null,
                    "The transfer ZIP contains one complete snapshot and the startup setting.");
        }
        finally { File.Delete(file); }
    }

    private static void CheckLegacyChecklistData(StateStore store, StateStore backup, DateTime today)
    {
        string date = "\"DailyChecklistDate\":\"" + WorkState.PeriodKey(today, false) + "\"";
        const string steps = "\"DailyChecklistSteps\":[true,false,false,false,false,false]";
        string json = File.ReadAllText(store.FilePath);
        File.WriteAllText(store.FilePath, json.Insert(json.IndexOf('{') + 1, date + "," + steps + ","));
        var next = store.Load().Copy();
        store.Save(next);
        store.BackUp(backup.FilePath, next);
        foreach (var path in new[] { store.FilePath, backup.FilePath })
        {
            var saved = File.ReadAllText(path);
            Check(saved.Contains(date) && saved.Contains(steps), "An upgrade preserves previously saved checklist data in local state and backups.");
        }
    }

    private static void CheckTaskArchiving(StateStore store, StateStore backup, DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        var done = new WorkItem { Title = "已完成的归档事项", CompletedUtc = utc.AddDays(-7), DueUtc = utc.AddDays(-50) };
        var overdue = new WorkItem { Title = "已逾期的归档事项", DueUtc = utc.AddDays(-30), Notes = "保留这份备注" };
        var recent = new WorkItem { Title = "近期完成", CompletedUtc = utc.AddDays(-2), DueUtc = utc.AddDays(-50) };
        var noDeadline = new WorkItem { Title = "无截止时间" };
        var state = new WorkState();
        state.Tasks.AddRange(new[] { done, overdue, recent, noDeadline });
        state.ArchiveAgedTasks(utc);
        Check(state.Tasks.All(t => !t.ArchivedUtc.HasValue), "Automatic archiving is off by default.");

        state.Archiving = new ArchiveSettings { CompletedDays = 7 };
        state.ArchiveAgedTasks(utc.AddTicks(-1));
        Check(state.Tasks.All(t => !t.ArchivedUtc.HasValue), "Archiving waits until the exact threshold.");
        state.ArchiveAgedTasks(utc);
        Check(state.FilterTasks(TaskFilter.Archived, now).Single() == done, "The completed rule works independently of the overdue rule.");
        state.Archiving.OverdueDays = 30;
        state.ArchiveAgedTasks(utc.AddSeconds(1));
        Check(state.FilterTasks(TaskFilter.Archived, now).SequenceEqual(new[] { overdue, done }), "Archive is newest first.");
        Check(state.FilterTasks(TaskFilter.Pending, now).Single() == noDeadline &&
            state.FilterTasks(TaskFilter.Completed, now).Single() == recent && !state.FilterTasks(TaskFilter.Overdue, now).Any(),
            "Archived tasks leave the active lists and a completed task uses its completion date, regardless of its old deadline.");
        Check(state.CollectReminders(now).Tasks.Length == 0, "An archived overdue task stops generating reminders.");
        string export = MarkdownExport.Plan(state, now);
        Check(export.Contains("## 已归档\n\n- [ ] 已逾期的归档事项") && export.Contains("- [x] 已完成的归档事项") &&
            export.Contains("归档时间：") && MarkdownExport.Archive(state, now).Contains("### 已归档"), "Both Markdown exports keep archived items and their statuses.");

        done.RestoreFromArchive();
        done.SetSchedule(done.DueUtc, 45);
        state.ArchiveAgedTasks(utc.AddMinutes(1));
        Check(!done.ArchivedUtc.HasValue && done.CompletedUtc == utc.AddDays(-7), "Restoring preserves completion and a lead-only edit does not re-arm archiving.");
        store.Save(state);
        store.BackUp(backup.FilePath, state);
        foreach (var loaded in new[] { store.Load(), backup.Load() })
        {
            var archived = loaded.FilterTasks(TaskFilter.Archived, now).Single();
            var restored = loaded.Tasks.Single(t => t.Id == done.Id);
            Check(archived.ArchivedUtc == overdue.ArchivedUtc && archived.Notes == overdue.Notes &&
                restored.AutoArchivePaused && loaded.Archiving.CompletedDays == 7 && loaded.Archiving.OverdueDays == 30,
                "Saved files preserve archive timestamps, rules, and restored-task exceptions.");
        }
        done.SetCompletion(utc.AddDays(-8));
        state.ArchiveAgedTasks(utc.AddMinutes(1));
        Check(done.ArchivedUtc.HasValue, "A changed completion time re-arms archiving for a restored task.");
    }

    private static byte[] RgbAndAlpha(SummaryImage image)
    {
        using (var stream = new MemoryStream(image.ReadPng()))
        {
            var bitmap = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var bgra = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
            return pixels;
        }
    }

    private static void CheckStorageAndBackups(string folder, SummaryImage image, DateTime today)
    {
        var january = new DateTime(2026, 1, 31);
        Check(new BackupSchedule { Cadence = BackupCadence.Weekly }.NextDate(january, today) == january.AddDays(7) &&
            new BackupSchedule { Cadence = BackupCadence.Monthly }.NextDate(january, today) == new DateTime(2026, 2, 28),
            "Weekly and monthly backups use local dates and handle short months.");
        var interval = new BackupSchedule { Cadence = BackupCadence.Custom, Days = 9 };
        Check(interval.NextDate(january, today) == january.AddDays(9) && interval.NextDate(null, today) == today.Date &&
            !new BackupSchedule { Cadence = BackupCadence.Custom, Days = 0 }.IsValid &&
            new BackupSchedule { Cadence = BackupCadence.Disabled }.NextDate(null, today) == null,
            "Custom scheduling rejects zero days, runs the first backup immediately and can be disabled.");

        var legacyStore = new StateStore(Path.Combine(folder, "legacy-data"));
        Directory.CreateDirectory(legacyStore.DataDirectory);
        var current = new WorkState { Backup = interval };
        var active = new WorkItem { Title = "当前事项", Notes = "Release follow-up" };
        var historic = new WorkItem { Title = "归档事项", Notes = "Release review",
            ArchivedUtc = january.ToUniversalTime(), CompletedUtc = january.AddDays(-9).ToUniversalTime() };
        current.Tasks.AddRange(new[] { active, historic });
        current.SetSummary(today, false, "截图总结\n" + image.Marker, today.ToUniversalTime(),
            new System.Collections.Generic.List<SummaryImage> { image });
        current.SetMemo(new Memo { Id = Guid.NewGuid().ToString("N"), Title = "备份便笺", Text = image.Marker, UpdatedUtc = today.ToUniversalTime(),
            Images = new System.Collections.Generic.List<SummaryImage> { image } });
        new StateStore(folder).BackUp(legacyStore.FilePath, current);
        var loaded = legacyStore.Load();
        Check(loaded.Version == 1 && loaded.Tasks.Count == 2 && loaded.FindSummary(today, false).Images.Count == 1 &&
            loaded.Memos.Single().Images.Single().Png == image.Png,
            "Legacy single-file JSON restores tasks and images.");
        legacyStore.Save(loaded);
        var raw = File.ReadAllText(legacyStore.FilePath);
        var reportFile = Directory.GetFiles(Path.Combine(legacyStore.DataDirectory, "reports")).Single();
        var archiveFile = Directory.GetFiles(Path.Combine(legacyStore.DataDirectory, "archives")).Single();
        Check(!raw.Contains("截图总结") && !raw.Contains("归档事项") && !raw.Contains(image.Png) &&
            Directory.GetFiles(Path.Combine(legacyStore.DataDirectory, "images"), "*.png").Length == 1 &&
            raw.Contains(active.Id) && archiveFile.Contains(WorkState.ArchiveMonthKey(historic)),
            "The active JSON references report, image and archive files instead of embedding them.");

        var split = legacyStore.Load();
        var archivedMonth = split.ArchiveMonths.Single();
        var report = split.FindSummary(today, false);
        Check(!archivedMonth.Items.IsValueCreated && !report.Body.IsValueCreated, "Startup only reads history indexes.");
        split.Tasks.Single().Title = "当前事项已改";
        legacyStore.Save(split);
        Check(!archivedMonth.Items.IsValueCreated && !report.Body.IsValueCreated &&
            Directory.GetFiles(Path.GetDirectoryName(reportFile)).Single() == reportFile &&
            Directory.GetFiles(Path.GetDirectoryName(archiveFile)).Single() == archiveFile,
            "Editing an active task leaves stored history untouched and unloaded.");

        legacyStore.WriteAutomaticBackup(today.Date, split);
        var backupPath = Directory.GetFiles(legacyStore.BackupDirectory).Single();
        var restoreStore = new StateStore(Path.Combine(folder, "restored-backup"));
        Directory.CreateDirectory(restoreStore.DataDirectory);
        File.Copy(backupPath, restoreStore.FilePath);
        var recovered = restoreStore.Load();
        Check(legacyStore.LatestAutomaticBackup() == today.Date && recovered.Tasks.Count == 2 &&
            recovered.Tasks.Any(item => item.Id == historic.Id && item.ArchivedUtc == historic.ArchivedUtc) &&
            recovered.FindSummary(today, false).Images.Single().Png == image.Png && recovered.Backup.Days == 9 &&
            recovered.Memos.Single().Images.Single().Png == image.Png,
            "The scheduled JSON alone restores the active task, history, original image and settings.");
        CheckTaskSearch(legacyStore, backupPath, today, active, historic);

        var targetPath = Path.Combine(folder, "relocated-data");
        var original = File.ReadAllText(legacyStore.FilePath);
        WorkState moved;
        var target = legacyStore.Relocate(targetPath, split, out moved);
        var reopened = StateStore.Open(legacyStore.DataDirectory);
        Check(File.ReadAllText(legacyStore.FilePath) == original && reopened.DataDirectory == target.DataDirectory &&
            reopened.LatestAutomaticBackup() == today.Date && moved.FindSummary(today, false).Images.Single().Png == image.Png &&
            reopened.Load().Memos.Single().Images.Single().Png == image.Png,
            "Relocation keeps the source and previous backups intact and is remembered after restart.");
        try { target.Relocate(legacyStore.DataDirectory, moved, out moved); throw new Exception("Migration overwrote a nonempty folder."); }
        catch (IOException) { Check(StateStore.Open(legacyStore.DataDirectory).DataDirectory == targetPath, "A rejected migration keeps the previous location."); }
        moved = reopened.Load();
        Check(moved.RestoreArchivedTask(historic.Id, archivedMonth.Month), "An archived item can be restored from its month.");
        reopened.Save(moved);
        Check(reopened.Load().Tasks.Any(item => item.Id == historic.Id) && !reopened.Load().ArchiveMonthKeys().Any(),
            "Restoration removes the archive index and preserves the active item.");
        File.WriteAllText(reopened.FilePath, "invalid JSON");
        var backupRecovery = StateStore.Open(legacyStore.DataDirectory);
        Check(backupRecovery.Load().ArchivedTasksIn(archivedMonth.Month).Single().Id == historic.Id && backupRecovery.Recovered,
            "The previous state file still references usable archive data after restoration.");
        string absentPath = Path.Combine(folder, "unavailable");
        File.WriteAllText(Path.Combine(legacyStore.DataDirectory, "data-directory.txt"), absentPath);
        try { StateStore.Open(legacyStore.DataDirectory).Load(); throw new Exception("Unavailable locations cannot open with empty data."); }
        catch (IOException) { Check(!Directory.Exists(absentPath), "An unavailable custom directory never starts with an empty state."); }
    }

    private static void CheckTaskSearch(StateStore store, string backupPath, DateTime today, WorkItem active, WorkItem historic)
    {
        var state = store.Load();
        var token = System.Threading.CancellationToken.None;
        var current = TaskSearchResult.Find(store, state, "  release  ", TaskSearchScope.CurrentAndArchive, null, token);
        Check(current.Hits.Select(hit => hit.Item.Id).SequenceEqual(new[] { active.Id, historic.Id }) &&
            current.Hits[0].CanEdit && !current.Hits[1].CanEdit && current.Hits[1].Source.StartsWith("归档"),
            "Search matches notes case-insensitively and identifies both current and archived tasks.");
        Check(!state.ArchiveMonths.Single().Items.IsValueCreated && !state.FindSummary(today, false).Body.IsValueCreated,
            "Searching leaves the archive cache and report bodies unloaded.");

        var older = new WorkState();
        var deleted = new WorkItem { Title = "备份里才有的 RELEASE 事项" };
        older.Tasks.AddRange(new[] { active, deleted });
        store.WriteAutomaticBackup(today.AddDays(-1), older);
        var damaged = Path.Combine(store.BackupDirectory, "WorkDesk-" + WorkState.PeriodKey(today.AddDays(-2), false) + ".json");
        File.WriteAllText(damaged, "invalid JSON");
        var all = TaskSearchResult.Find(store, state, "release", TaskSearchScope.IncludeAutomaticBackups, null, token);
        Check(all.Hits.Select(hit => hit.Item.Id).SequenceEqual(new[] { active.Id, historic.Id, deleted.Id }) &&
            !all.Hits[2].CanEdit && all.Hits[2].BackupPath != null,
            "Automatic backup search finds deleted tasks and keeps current or archived copies when they also match.");
        Check(all.UnreadableSources.SequenceEqual(new[] { Path.GetFileName(damaged) }),
            "A damaged backup is reported without dropping results from other sources.");

        string original = File.ReadAllText(backupPath);
        var backup = TaskSearchResult.Find(store, state, "归档事项", TaskSearchScope.BackupFile, backupPath, token);
        Check(backup.Hits.Single().Item.Id == historic.Id && backup.Hits.Single().BackupPath == backupPath &&
            !backup.Hits.Single().CanEdit && File.ReadAllText(backupPath) == original,
            "Searching a selected complete backup reads its archived tasks without writing to the backup.");
        var partial = TaskSearchResult.Find(store, state, "release", TaskSearchScope.BackupFile, store.FilePath, token);
        Check(partial.Hits.Count == 0 && partial.UnreadableSources.Count == 1, "An active split state file is not accepted as a complete backup.");
    }
}
