using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] BackupCadences = { "关闭", "每周", "每月", "自定义天数" };
        private TextBox dataDirectoryBox;
        private TextBox backupDirectoryBox;
        private TextBlock backupStatus;
        private DateTime? lastAutomaticBackup;
        private DateTime retryBackupUtc;
        private bool backupDateLoaded;
        private bool automaticBackupRunning;
        private string automaticBackupError;

        private Border BuildDataStorageCard()
        {
            var content = new StackPanel();
            content.Children.Add(Ui.Text("本地数据与备份", "SectionTitle"));
            var directoryGroup = new StackPanel();
            dataDirectoryBox = ReadOnlyPath(store.DataDirectory);
            Ui.Label(directoryGroup, "数据目录", dataDirectoryBox);
            var change = Ui.Button("迁移到新目录", delegate { ChooseDataDirectory(); });
            change.HorizontalAlignment = HorizontalAlignment.Left;
            change.Margin = new Thickness(0, 8, 0, 5);
            directoryGroup.Children.Add(change);
            var safety = Ui.Text("选择空文件夹。数据校验通过后切换，原目录会保留一份。", "Hint");
            safety.TextWrapping = TextWrapping.Wrap;
            directoryGroup.Children.Add(safety);
            content.Children.Add(Ui.FormGroup(directoryGroup));

            var automatic = new StackPanel();
            var current = state.Backup;
            var choices = new ComboBox {
                ItemsSource = BackupCadences, SelectedIndex = current == null ? 0 : (int)current.Cadence,
                Width = 135, HorizontalAlignment = HorizontalAlignment.Left
            };
            var days = new TextBox {
                Width = 88, MaxLength = 4, HorizontalAlignment = HorizontalAlignment.Left,
                Text = current == null || current.Days < 1 ? "14" : current.Days.ToString(CultureInfo.InvariantCulture)
            };
            var fields = new WrapPanel();
            var modeField = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
            Ui.Label(modeField, "自动备份频率", choices);
            fields.Children.Add(modeField);
            var dayField = new StackPanel();
            Ui.Label(dayField, "间隔天数", days);
            fields.Children.Add(dayField);
            dayField.Visibility = choices.SelectedIndex == (int)BackupCadence.Custom ? Visibility.Visible : Visibility.Collapsed;
            choices.SelectionChanged += delegate {
                dayField.Visibility = choices.SelectedIndex == (int)BackupCadence.Custom ? Visibility.Visible : Visibility.Collapsed;
            };
            automatic.Children.Add(fields);
            backupDirectoryBox = ReadOnlyPath(store.BackupDirectory);
            Ui.Label(automatic, "自动备份目录", backupDirectoryBox);
            backupStatus = Ui.Text("", "Hint");
            backupStatus.TextWrapping = TextWrapping.Wrap;
            backupStatus.Margin = new Thickness(0, 7, 0, 0);
            automatic.Children.Add(backupStatus);
            var hint = Ui.Text("到期时在后台备份。应用关闭期间错过的备份会在下次打开时补做。", "Hint");
            hint.Margin = new Thickness(0, 5, 0, 0);
            hint.TextWrapping = TextWrapping.Wrap;
            automatic.Children.Add(hint);
            var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var save = Ui.Button("保存备份设置", delegate {
                var cadence = (BackupCadence)choices.SelectedIndex;
                int interval = 0;
                if (cadence == BackupCadence.Custom &&
                    !Int32.TryParse(days.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out interval))
                    interval = 0;
                var schedule = new BackupSchedule { Cadence = cadence, Days = interval };
                if (!schedule.IsValid) { Banner("请输入 1 到 " + ArchiveSettings.MaxDays + " 之间的间隔天数。"); return; }
                var next = state.Copy();
                next.Backup = schedule;
                if (!Commit(next)) return;
                retryBackupUtc = DateTime.MinValue;
                automaticBackupError = null;
                Banner("自动备份设置已保存。");
                CheckAutomaticBackup(DateTimeOffset.Now);
                UpdateBackupStatus(DateTime.Today);
            }, "Primary");
            save.Margin = new Thickness(0, 0, 8, 5);
            actions.Children.Add(save);
            var export = Ui.Button("导出全部备份", delegate { ExportBackup(); });
            export.Margin = new Thickness(0, 0, 0, 5);
            actions.Children.Add(export);
            automatic.Children.Add(actions);
            content.Children.Add(Ui.FormGroup(automatic));
            var transfer = new StackPanel();
            transfer.Children.Add(Ui.Text("换机数据打包", "SectionTitle"));
            var transferHint = Ui.Text("把当前设置、事项、归档、备忘录、工作总结和图片打成一个 ZIP。新电脑安装相同或更新版本后，可在这里从 ZIP 完整恢复。", "Hint");
            transferHint.TextWrapping = TextWrapping.Wrap;
            transferHint.Margin = new Thickness(0, 6, 0, 10);
            transfer.Children.Add(transferHint);
            var transferActions = new WrapPanel();
            var pack = Ui.Button("导出换机包", delegate { ExportTransferPackage(); });
            pack.Margin = new Thickness(0, 0, 8, 5);
            transferActions.Children.Add(pack);
            transferActions.Children.Add(Ui.Button("从换机包恢复", delegate { SelectTransferPackage(); }));
            transfer.Children.Add(transferActions);
            content.Children.Add(Ui.FormGroup(transfer));
            RefreshBackupDate();
            UpdateBackupStatus(DateTime.Today);
            return Ui.Card(content);
        }

        private static TextBox ReadOnlyPath(string value)
        {
            return new TextBox { Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        }

        private void ExportTransferPackage()
        {
            var dialog = new SaveFileDialog {
                Title = "导出换机数据包", FileName = "待办笔记换机包-" + WorkState.PeriodKey(DateTime.Today, false),
                Filter = "待办笔记换机包 (*.zip)|*.zip", AddExtension = true
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                store.WriteTransferPackage(dialog.FileName, state, StartupRegistration.Enabled);
                Banner("换机数据包已导出。" + Environment.NewLine + dialog.FileName);
            }
            catch (Exception ex) { Banner("换机数据包导出失败：" + ex.Message); }
        }

        private void SelectTransferPackage()
        {
            var dialog = new OpenFileDialog { Title = "选择待办笔记换机数据包", Filter = "待办笔记换机包 (*.zip)|*.zip" };
            if (dialog.ShowDialog(this) == true) RestoreTransferPackage(dialog.FileName);
        }

        internal void RestoreTransferPackage(string file)
        {
            if (automaticBackupRunning) { Banner("正在自动备份，请等备份完成后再恢复。"); return; }
            if (!CanLeaveEditor()) return;
            bool dataRestored = false;
            try
            {
                bool startup;
                var restored = StateStore.ReadTransferPackage(file, out startup);
                var message = "将用换机包替换当前数据目录中的设置和记录。\n" +
                    "待恢复：事项 " + restored.Tasks.Count + " 项（含归档），备忘录 " + restored.Memos.Count() +
                    " 条，工作总结 " + restored.Summaries.Count + " 篇。\n" +
                    "当前数据会由保存流程留作上一份备份。";
                if (new DeskPrompt(this, "确认恢复换机数据", message, null, "替换并恢复").ShowDialog() != true) return;
                if (!Commit(restored)) return;
                dataRestored = true;
                string startupError = null;
                try { StartupRegistration.SetEnabled(startup); }
                catch (Exception ex) { startupError = ex.Message; }
                backupDateLoaded = false;
                automaticBackupError = null;
                retryBackupUtc = DateTime.MinValue;
                Ui.ApplyTypography(state.Appearance);
                ApplyWorkspaceAppearance();
                SetPage(DeskPage.Settings, "设置", BuildSettingsPage());
                RefreshDashboard();
                Banner(startupError == null ? "换机数据已恢复。" : "数据已恢复，但登录启动设置未能应用：" + startupError);
            }
            catch (Exception ex) { Banner(dataRestored ? "数据已恢复，但界面刷新失败。请重新打开应用：" + ex.Message : "换机数据恢复失败，当前数据未更改：" + ex.Message); }
        }

        private void ChooseDataDirectory()
        {
            using (var picker = new Forms.FolderBrowserDialog {
                Description = "为待办笔记选择一个空的数据目录", SelectedPath = store.DataDirectory, ShowNewFolderButton = true
            })
            {
                if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                if (automaticBackupRunning) { Banner("正在自动备份，请等备份完成后再迁移目录。"); return; }
                try
                {
                    WorkState moved;
                    var target = store.Relocate(picker.SelectedPath, state, out moved);
                    if (ReferenceEquals(store, target)) { Banner("已在使用这个数据目录。"); return; }
                    store = target;
                    state = moved;
                    dataDirectoryBox.Text = store.DataDirectory;
                    backupDirectoryBox.Text = store.BackupDirectory;
                    backupDateLoaded = false;
                    automaticBackupError = null;
                    retryBackupUtc = DateTime.MinValue;
                    RefreshBackupDate();
                    UpdateBackupStatus(DateTime.Today);
                    Banner("数据已迁移。原目录已保留。");
                }
                catch (Exception ex) { Banner("迁移失败，仍在使用原数据目录。" + Environment.NewLine + ex.Message); }
            }
        }

        private void RefreshBackupDate()
        {
            if (backupDateLoaded || DateTime.UtcNow < retryBackupUtc) return;
            try
            {
                lastAutomaticBackup = store.LatestAutomaticBackup();
                backupDateLoaded = true;
            }
            catch (Exception ex)
            {
                automaticBackupError = ex.Message;
                retryBackupUtc = DateTime.UtcNow.AddMinutes(5);
            }
        }

        internal void CheckAutomaticBackup(DateTimeOffset now)
        {
            var plan = state.Backup;
            if (plan == null || plan.Cadence == BackupCadence.Disabled || automaticBackupRunning || DateTime.UtcNow < retryBackupUtc) return;
            RefreshBackupDate();
            var due = plan.NextDate(lastAutomaticBackup, now.Date);
            if (!backupDateLoaded || !due.HasValue || due.Value > now.Date) return;
            var target = store;
            var snapshot = state;
            var day = now.Date;
            automaticBackupRunning = true;
            automaticBackupError = null;
            UpdateBackupStatus(day);
            ThreadPool.QueueUserWorkItem(delegate {
                string failure = null;
                try { target.WriteAutomaticBackup(day, snapshot); }
                catch (Exception ex) { failure = ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate {
                    automaticBackupRunning = false;
                    automaticBackupError = failure;
                    if (failure == null) lastAutomaticBackup = day;
                    else retryBackupUtc = DateTime.UtcNow.AddMinutes(5);
                    UpdateBackupStatus(DateTime.Today);
                }));
            });
        }

        private void UpdateBackupStatus(DateTime day)
        {
            if (backupStatus == null) return;
            var plan = state.Backup;
            var next = plan == null ? null : plan.NextDate(lastAutomaticBackup, day);
            if (automaticBackupRunning) backupStatus.Text = "正在生成完整备份…";
            else if (automaticBackupError != null) backupStatus.Text = "自动备份遇到问题，稍后会重试。" + Environment.NewLine + automaticBackupError;
            else
            {
                string last = lastAutomaticBackup.HasValue ? "上次备份 " + WorkState.PeriodKey(lastAutomaticBackup.Value, false) : "暂无自动备份";
                string upcoming = next.HasValue ? "下次备份 " + WorkState.PeriodKey(next.Value, false) : "自动备份已关闭";
                backupStatus.Text = last + "　·　" + upcoming;
            }
        }
    }
}
