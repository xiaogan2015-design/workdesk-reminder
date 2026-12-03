using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Xml;

namespace WorkDesk
{
    internal enum TaskSearchScope { CurrentAndArchive, IncludeAutomaticBackups, BackupFile }

    internal sealed class TaskSearchHit
    {
        public readonly WorkItem Item;
        public readonly string BackupPath;

        public TaskSearchHit(WorkItem item, string backupPath)
        {
            Item = item;
            BackupPath = backupPath;
        }

        public bool CanEdit { get { return BackupPath == null && !Item.ArchivedUtc.HasValue; } }
        public string Source
        {
            get
            {
                if (BackupPath != null) return "备份 · " + Path.GetFileName(BackupPath);
                return Item.ArchivedUtc.HasValue ? "归档 · " + WorkState.ArchiveMonthKey(Item) : "当前事项";
            }
        }

        public string Label { get { return Item.Title + (Item.GroupName == null ? "" : "  ·  " + Item.GroupName) + "  ·  " + Source; } }
    }

    internal sealed class TaskSearchResult
    {
        public readonly List<TaskSearchHit> Hits = new List<TaskSearchHit>();
        public readonly List<string> UnreadableSources = new List<string>();

        public static TaskSearchResult Find(StateStore store, WorkState state, string phrase, TaskSearchScope scope,
            string backupPath, CancellationToken cancellation)
        {
            var result = new TaskSearchResult();
            if (String.IsNullOrWhiteSpace(phrase)) return result;
            phrase = phrase.Trim();
            var matched = new HashSet<string>(StringComparer.Ordinal);
            Action<IEnumerable<WorkItem>, string> add = delegate(IEnumerable<WorkItem> items, string file) {
                foreach (var item in items)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if ((Matches(item.Title, phrase) || Matches(item.Notes, phrase) ||
                        Matches(item.GroupName ?? WorkItem.UngroupedLabel, phrase)) && matched.Add(item.Id))
                        result.Hits.Add(new TaskSearchHit(item, file));
                }
            };
            Action<string> readBackup = delegate(string file) {
                cancellation.ThrowIfCancellationRequested();
                result.TryRead(Path.GetFileName(file), () => add(StateStore.ReadBackupTasks(file), file));
            };
            if (scope == TaskSearchScope.BackupFile)
            {
                readBackup(backupPath);
                return result;
            }

            add(state.Tasks.OrderBy(item => item.ArchivedUtc.HasValue), null);
            if (state.ArchiveMonths != null)
            {
                foreach (var month in state.ArchiveMonths.OrderByDescending(part => part.Month, StringComparer.Ordinal))
                {
                    cancellation.ThrowIfCancellationRequested();
                    result.TryRead("归档 " + month.Month, () => add(store.ReadArchiveForSearch(month), null));
                }
            }
            if (scope == TaskSearchScope.IncludeAutomaticBackups)
            {
                result.TryRead("自动备份目录", delegate {
                    foreach (string file in store.AutomaticBackupFiles()) readBackup(file);
                });
            }
            return result;
        }

        private static bool Matches(string value, string phrase)
        {
            return value != null && value.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void TryRead(string source, Action read)
        {
            try { read(); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                    ex is SerializationException || ex is XmlException)) throw;
                UnreadableSources.Add(source);
            }
        }
    }
}
