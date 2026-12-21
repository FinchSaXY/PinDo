using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private BoardTransfer transfer;

        internal void EnableBoardTransfer(BoardTransfer service)
        {
            transfer = service;
            Loaded += delegate
            {
                RememberDataFolder();
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate
                {
                    if (!IsLoaded || !IsEnabled || items.Count > 0 || store.HasStoredTasks || OwnedWindows.Count != 0) return;
                    try
                    {
                        string candidate = transfer.FindPrevious();
                        if (candidate != null && transfer.BlockReason() == null && !transfer.AlreadyOffered(candidate))
                        {
                            ImportPrevious(candidate);
                            transfer.NoteOffer(candidate);
                        }
                    }
                    catch (Exception error) { TransferError(error); }
                }));
            };
            Closed += delegate { RememberDataFolder(); };
            if (items.Count == 0) Render();
        }

        private void RememberDataFolder()
        {
            if (transfer == null) return;
            try { transfer.Remember(); }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        private void EditBackupSettings()
        {
            if (transfer == null)
            {
                AppDialog.Notice(this, "备份与迁移", "请用正常方式打开 PinDo，再管理备份。");
                return;
            }
            try
            {
                FinishBoardTitleEdit(true);
                if (unsaved || syncBusy || store.HasPendingSync)
                    throw new IOException("请等待当前的保存或同步操作完成，再管理备份。");
                string reason = transfer.BlockReason();
                var dialog = new BoardTransferDialog(this, items.Count, items.Sum(t => t.SelfAndDescendants().Count() - 1),
                    reason == null ? transfer.FindPrevious() : null, reason, transfer.Backups);
                if (dialog.ShowDialog() != true) return;
                if (dialog.BrowseRequested)
                {
                    Directory.CreateDirectory(transfer.Backups);
                    Process.Start(new ProcessStartInfo(transfer.Backups) { UseShellExecute = true });
                }
                else if (dialog.BackupRequested)
                {
                    string layoutError;
                    if (!SaveWindowLayout(out layoutError)) throw new IOException(layoutError);
                    string folder = transfer.Backup();
                    AppDialog.Notice(this, "备份已保存", "任务与看板设置已备份，未包含网盘密码。", folder);
                }
                else if (dialog.ImportPath != null)
                    ImportPrevious(BoardTransfer.ResolveSource(dialog.ImportPath));
            }
            catch (Exception error) { TransferError(error); }
        }

        private void TransferError(Exception error)
        {
            AppDialog.Notice(this, "备份与迁移", "操作未完成，原清单仍保留。", error.Message);
        }

        private void ImportPrevious(string source)
        {
            string reason = transfer.BlockReason();
            if (reason != null) throw new IOException(reason);
            string preview = BoardTransfer.Describe(source);
            if (!AppDialog.Confirm(this, "导入历史任务", "把这份清单复制到新版？", "备份并导入",
                preview + "\n" + source + "\n\n保留原文件，带入完成记录、截图和看板设置。不会复制网盘登录信息，也不会执行旧版排队的更新。")) return;
            if (unsaved || syncBusy || items.Count > 0 || syncAccount != null)
                throw new IOException("看板状态有变化，请重新检查后再导入。");
            windowLayoutTimer.Stop();
            string backup = transfer.Import(source);
            var loaded = store.Load();
            items.Clear();
            items.AddRange(loaded);
            categoryColors = store.LoadCategoryColors();
            statuses = store.LoadStatuses();
            categorySelection = new CategorySelection(categoryColors.GetPinnedCategories());
            ApplySharedAppearance();
            SelectFilter(ViewFilter.All);
            today = DateTime.Today;
            RebuildCategoryButtons();
            Render();
            RememberDataFolder();
            transfer.MarkCurrent();
            AppDialog.Notice(this, "导入完成", "已导入 " + preview, "原清单的备份保存在\n" + backup);
        }
    }
}
