using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private readonly DispatcherTimer syncTimer = new DispatcherTimer();
        private SyncSettings syncAccount;
        private SyncCheckpoint syncState;
        private DeskSync syncClient;
        private CloudSettingsDialog syncDialog;
        private bool syncStarted, syncClosed, syncBusy, syncQueued, syncDirty;
        private SyncFolderMonitor syncFolder;
        private DateTime lastCheckStarted;
        private bool retryPending;
        private bool networkSubscribed, powerSubscribed;
        private string syncError;

        private bool SyncEnabled { get { return syncAccount != null && syncAccount.Enabled; } }
        private int ConflictCount { get { return syncState == null ? 0 : syncState.Conflicts; } }
        private bool SyncWarning { get { return syncError != null || ConflictCount > 0; } }
        private string SyncLabel
        {
            get
            {
                if (syncBusy) return "坚果云同步中…";
                if (syncError != null) return "同步失败 · 查看";
                if (ConflictCount > 0) return "同步冲突 · 查看";
                if (syncDirty || syncState == null || syncState.LastSuccess == null) return "本机已保存 · 待同步";
                return "已同步到坚果云";
            }
        }
        private string SyncStatus
        {
            get
            {
                string status = syncBusy ? "正在与坚果云同步…" :
                    syncError != null ? syncError + (retryPending ? " 将自动重试一次。" : "") :
                    !SyncEnabled ? "未启用自动同步" : syncDirty ? "本机改动等待同步" : "已启用自动同步";
                if (SyncEnabled)
                    status += "\n启动、保存、切回窗口" + (powerSubscribed ? "、唤醒" : "") +
                        (networkSubscribed ? "、恢复联网" : "") + "时检查。" +
                        (syncFolder == null ? "" : "\n正在监听坚果云本地目录的变化。");
                if (syncState != null && syncState.LastSuccess != null)
                    status += "\n上次成功同步  " + syncState.LastSuccess;
                if (ConflictCount > 0)
                    status += "\n有 " + ConflictCount + " 项冲突，两个版本均已保留。";
                return status;
            }
        }

        private void InitializeSync()
        {
            if (syncStarted) return;
            syncStarted = true;
            syncTimer.Tick += delegate { StartSync(); };
            try
            {
                syncAccount = store.ReadSyncSettings();
                if (SyncEnabled)
                    syncState = store.ReadSyncCheckpoint(syncAccount.AccountKey);
            }
            catch (Exception) { syncError = "无法读取本机同步设置或进度，请检查文件并重新设置。"; }
            StartSyncSignals();
            CheckForChanges(0);
            RefreshSyncStatus();
        }

        private void CloseSync()
        {
            syncClosed = true;
            syncTimer.Stop();
            StopSyncSignals();
            if (SyncEnabled && syncState != null && syncState.LastSuccess != null && !store.HasPendingSync && !syncBusy)
            {
                // Persist the timestamp of the last successful no-change check.
                try { store.SaveSyncCheckpoint(syncAccount.AccountKey, syncState); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private void StartSyncSignals()
        {
            if (!SyncEnabled) return;
            Activated += SyncActivated;
            // Optional OS notifications can be unavailable in a restricted Windows session.
            try
            {
                NetworkChange.NetworkAvailabilityChanged += SyncNetworkChanged;
                networkSubscribed = true;
            }
            catch (NetworkInformationException) { }
            catch (NotSupportedException) { }
            catch (System.Security.SecurityException) { }
            try
            {
                SystemEvents.PowerModeChanged += SyncPowerChanged;
                powerSubscribed = true;
            }
            catch (InvalidOperationException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
            catch (System.Security.SecurityException) { }
        }

        private void StopSyncSignals()
        {
            Activated -= SyncActivated;
            if (networkSubscribed) NetworkChange.NetworkAvailabilityChanged -= SyncNetworkChanged;
            if (powerSubscribed) SystemEvents.PowerModeChanged -= SyncPowerChanged;
            networkSubscribed = powerSubscribed = false;
            StopSyncFolder();
        }

        private void StopSyncFolder()
        {
            if (syncFolder == null) return;
            syncFolder.Dispose();
            syncFolder = null;
        }

        private void UpdateSyncFolder()
        {
            string device = SyncEnabled && !syncAccount.SwitchingAccount && syncState != null ? syncState.Device : null;
            if (syncFolder != null && syncFolder.Matches(device)) return;
            StopSyncFolder();
            if (device != null)
                syncFolder = SyncFolderMonitor.TryStart(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    device, PostSyncSignal);
        }

        private void SyncActivated(object sender, EventArgs args)
        {
            if (syncClosed || !SyncEnabled || syncBusy || IsBackgroundMode) return;
            // Modal dialogs also reactivate the owner. Do not check repeatedly on rapid focus changes.
            TimeSpan elapsed = DateTime.UtcNow - lastCheckStarted;
            if (elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromSeconds(5)) return;
            CheckForChanges(1);
        }

        private void SyncNetworkChanged(object sender, NetworkAvailabilityEventArgs args)
        {
            if (args.IsAvailable) PostSyncSignal(null);
        }

        private void SyncPowerChanged(object sender, PowerModeChangedEventArgs args)
        {
            if (args.Mode == PowerModes.Resume) PostSyncSignal(null);
        }

        // FileSystemWatcher and system events arrive on background threads. Reject
        // callbacks queued before shutdown, a settings change, or a watcher restart.
        private void PostSyncSignal(SyncFolderMonitor source)
        {
            var account = syncAccount;
            if (account == null || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (syncClosed || account != syncAccount || !SyncEnabled) return;
                if (source != null && source != syncFolder) return;
                CheckForChanges(1);
            }));
        }

        private void CheckForChanges(int seconds)
        {
            if (syncClosed || !SyncEnabled) return;
            if (syncBusy) syncQueued = true;
            else if (!syncTimer.IsEnabled || seconds == 0 || retryPending) ScheduleSync(seconds);
        }

        private void RequestSync(int seconds = 2)
        {
            if (syncClosed || !SyncEnabled) return;
            syncDirty = true;
            retryPending = false;
            if (syncBusy) syncQueued = true;
            else ScheduleSync(seconds);
        }

        private void ScheduleSync(int seconds)
        {
            syncTimer.Stop();
            if (!SyncEnabled || syncClosed) return;
            syncTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, seconds * 1000));
            syncTimer.Start();
        }

        private bool SyncBlocked()
        {
            return unsaved || boardTitleInput.IsVisible || activeTaskCardDrag != null || Mouse.Captured != null ||
                OwnedWindows.Cast<Window>().Any(window => window.IsVisible && window != syncDialog) ||
                (syncDialog != null && syncDialog.OwnedWindows.Count > 0);
        }

        private string LocalSnapshot()
        {
            return store.CaptureSyncSnapshot(items, categoryColors, statuses);
        }

        // Only transport and merging run on the pool. Local saves, including edits made
        // during a download, are serialized on the dispatcher with the commit below.
        private async void StartSync()
        {
            syncTimer.Stop();
            if (syncClosed || !SyncEnabled || syncBusy) return;
            if (unsaved) return; // A successful local save will request synchronization.
            if (SyncBlocked()) { ScheduleSync(3); return; }
            var account = syncAccount;
            bool isRetry = retryPending;
            retryPending = false;
            lastCheckStarted = DateTime.UtcNow;
            syncBusy = true;
            syncQueued = false;
            syncError = null;
            RefreshSyncStatus();
            try
            {
                if (store.HasPendingSync)
                {
                    store.RecoverPendingSync();
                    syncState = null;
                }
                if (!store.HasStoredTasks) store.Save(items);
                var state = syncState ?? store.ReadSyncCheckpoint(account.AccountKey);
                UpdateSyncFolder();
                if (syncFolder != null) syncFolder.BeginCheck();
                if (syncClient == null)
                    syncClient = new DeskSync(new Uri("https://dav.jianguoyun.com/dav/"), account.Email, account.Password());
                var client = syncClient;
                string local = LocalSnapshot();
                var result = await Task.Run(() => client.Pull(local, state.Baseline, state.Document, state.Device,
                    !account.SwitchingAccount, state.VerifiedFiles));
                if (syncClosed || account != syncAccount) return;
                if (SyncBlocked() || local != LocalSnapshot())
                {
                    syncQueued = true;
                    return;
                }

                bool changed = state.Document != result.Document || state.Baseline != local;
                bool metadataChanged = state.VerifiedFiles == null || state.VerifiedFiles.Count != result.VerifiedFiles.Count ||
                    state.VerifiedFiles.Except(result.VerifiedFiles).Any();
                syncState = state;
                if (changed) ApplySyncResult(local, result);
                syncState.VerifiedFiles = result.VerifiedFiles;
                if (account.SwitchingAccount)
                {
                    account.SwitchingAccount = false;
                    store.SaveSyncSettings(account);
                }
                if (result.NeedsPublish)
                {
                    syncDirty = true;
                    var receipt = await Task.Run(() => client.Publish(state.Device, result.Document));
                    if (syncClosed || account != syncAccount) return;
                    if (receipt != null)
                        syncState.VerifiedFiles[receipt.Key] = receipt.ConfirmedAt;
                }
                syncDirty = LocalSnapshot() != syncState.Baseline;
                string previous = syncState.LastSuccess;
                syncState.LastSuccess = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (changed || metadataChanged || result.NeedsPublish || previous == null)
                    store.SaveSyncCheckpoint(account.AccountKey, syncState);
                if (syncFolder == null) UpdateSyncFolder();
            }
            catch (Exception error)
            {
                if (!syncClosed && account == syncAccount)
                {
                    retryPending = !isRetry && (error is System.Net.WebException ||
                        error.InnerException is System.Net.WebException || true.Equals(error.Data["Retryable"]));
                    if (error is System.Security.Cryptography.CryptographicException)
                        syncError = "无法解密应用密码，请在同步设置里重新填写。";
                    else if (error is System.Net.WebException)
                        syncError = "无法连接坚果云，请检查网络。";
                    else
                        syncError = error is IOException ? error.Message : "无法同步，请检查本机数据和账号设置。";
                }
            }
            finally
            {
                syncBusy = false;
                if (!syncClosed)
                {
                    if (syncQueued) ScheduleSync(2);
                    else if (retryPending) ScheduleSync(120);
                    RefreshSyncStatus();
                }
            }
        }

        private void ApplySyncResult(string local, DeskSyncResult result)
        {
            var merged = store.ParseSyncSnapshot(result.Snapshot, categoryColors);
            var next = new SyncCheckpoint
            {
                Device = syncState.Device,
                Baseline = store.CaptureSyncSnapshot(merged.Items, merged.Colors, merged.Statuses),
                Document = result.Document,
                VerifiedFiles = result.VerifiedFiles,
                Conflicts = result.Conflicts,
                LastSuccess = syncState.LastSuccess
            };
            if (local == next.Baseline)
            {
                store.SaveSyncCheckpoint(syncAccount.AccountKey, next);
                syncState = next;
                return;
            }

            bool committed = false;
            try
            {
                store.CommitSync(syncAccount.AccountKey, next, merged);
                committed = true;
            }
            finally
            {
                // Once the journal is durable, later saves must start from this merge,
                // even if writing one of the three data files has to be retried.
                if (committed || store.HasPendingSync)
                {
                    syncState = next;
                    items.Clear();
                    items.AddRange(merged.Items);
                    bool pinsChanged = !categoryColors.GetPinnedCategories().SequenceEqual(merged.Colors.GetPinnedCategories());
                    categoryColors = merged.Colors;
                    statuses = merged.Statuses;
                    ApplySharedAppearance();
                    var selection = new CategorySelection(categoryColors.GetPinnedCategories());
                    string temporary = categorySelection.TemporaryId;
                    if (!categoryColors.Options().Any(option => option.Id == temporary)) temporary = null;
                    if (!pinsChanged) selection.RestoreView(categorySelection.ShowAll, temporary);
                    categorySelection = selection;
                    if (filter == ViewFilter.Status && !statuses.Options().Any(status => status.Id == filterStatusId))
                        SelectFilter(ViewFilter.All);
                    today = DateTime.Today;
                    RebuildCategoryButtons();
                    Render();
                }
            }
        }

        private void RefreshSyncStatus()
        {
            RenderSaveState();
            if (syncDialog != null)
                syncDialog.RefreshStatus(SyncStatus, SyncEnabled, syncBusy, ConflictCount);
        }

        private void EditCloudSync()
        {
            var dialog = new CloudSettingsDialog(this, syncAccount);
            syncDialog = dialog;
            dialog.SaveSettings = delegate(string email, string password, bool enabled)
            {
                if (syncBusy) return;
                if (!enabled && syncAccount == null) { dialog.Close(); return; }
                bool same = syncAccount != null && String.Equals(email, syncAccount.Email, StringComparison.OrdinalIgnoreCase);
                if (enabled && syncAccount != null && !same && !AppDialog.Confirm(dialog,
                    "更换坚果云账号", "本机的全部任务将与新账号合并。", "确认更换", "请确保新账号属于你本人。"))
                    return;
                SyncSettings updated;
                if (!enabled || (same && password.Length == 0))
                    updated = new SyncSettings { Email = syncAccount == null ? "" : syncAccount.Email,
                        ProtectedPassword = syncAccount == null ? null : syncAccount.ProtectedPassword, Enabled = enabled };
                else
                    updated = SyncSettings.Create(email, password, true);
                updated.SwitchingAccount = syncAccount != null && (syncAccount.SwitchingAccount || (enabled && !same));
                var state = enabled ? store.ReadSyncCheckpoint(updated.AccountKey) : null;
                store.SaveSyncSettings(updated);
                StopSyncSignals();
                syncAccount = updated;
                syncState = state;
                syncClient = null;
                syncError = null;
                syncDirty = syncQueued = retryPending = false;
                lastCheckStarted = DateTime.MinValue;
                syncTimer.Stop();
                StartSyncSignals();
                if (enabled) CheckForChanges(0);
                RefreshSyncStatus();
                dialog.Close();
            };
            dialog.SyncNow = delegate
            {
                if (!SyncEnabled || syncBusy) return;
                retryPending = false;
                CheckForChanges(0);
                RefreshSyncStatus();
            };
            dialog.Review = ReviewSyncConflicts;
            RefreshSyncStatus();
            try { dialog.ShowDialog(); }
            finally { syncDialog = null; }
        }

        private void ReviewSyncConflicts()
        {
            if (!SyncEnabled || syncBusy || ConflictCount == 0) return;
            try
            {
                string local = LocalSnapshot();
                if (unsaved || store.HasPendingSync || local != syncState.Baseline)
                {
                    AppDialog.Notice(syncDialog, "坚果云同步", "请先保存并同步最新的本机改动。");
                    RequestSync(0);
                    return;
                }
                var review = new SyncConflictDialog(syncDialog, syncState.Document, syncState.Device);
                if (review.ShowDialog() != true) return;
                var result = DeskSync.Resolve(syncState.Document, syncState.Device, review.RecordKey, review.Writer);
                ApplySyncResult(local, result);
                RequestSync(0);
            }
            catch (Exception error)
            {
                AppDialog.Notice(syncDialog, "坚果云同步", "未能处理冲突。", error.Message);
            }
            RefreshSyncStatus();
        }
    }
}
