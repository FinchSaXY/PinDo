using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml;

namespace DeskCard
{
    public sealed partial class TaskStore
    {
        internal const string FileChanged = "任务文件已被其他程序修改。尚未覆盖文件。";
        private bool taskVersionKnown;
        private string taskVersion;
        private DateTime observedWrite, nextDigestCheck;
        private long observedSize = -1;

        private static string TaskDigest(Stream stream)
        {
            stream.Position = 0;
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(stream));
        }

        private static XmlDictionaryReader OpenTaskReader(Stream stream, out string version)
        {
            // Read and fingerprint the same handle, even across an atomic rename.
            version = TaskDigest(stream);
            stream.Position = 0;
            // Windows PowerShell and some editors prepend a UTF-8 BOM.
            if (stream.ReadByte() != 0xEF || stream.ReadByte() != 0xBB || stream.ReadByte() != 0xBF)
                stream.Position = 0;
            return JsonReaderWriterFactory.CreateJsonReader(stream, ReaderLimits);
        }

        private void AcceptTaskVersion(string version)
        {
            taskVersion = version;
            taskVersionKnown = true;
        }

        private string DiskVersion()
        {
            try
            {
                using (var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    return TaskDigest(input);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private void CheckTaskVersion()
        {
            if (taskVersionKnown && DiskVersion() != taskVersion)
                throw new IOException(FileChanged);
        }

        // A normal tick only reads metadata. Wait for two matching samples.
        // A periodic digest also catches replacements preserving size and mtime.
        internal bool RefreshTaskFile(List<TaskItem> live, CategoryColorProfile colors, Func<string, bool> confirmCopy = null)
        {
            lock (StorageLock)
            {
                var file = new FileInfo(path);
                if (!file.Exists || HasPendingSync) return false;
                if (file.LastWriteTimeUtc != observedWrite || file.Length != observedSize)
                {
                    observedWrite = file.LastWriteTimeUtc;
                    observedSize = file.Length;
                    nextDigestCheck = DateTime.MinValue;
                    return false;
                }
                if (DateTime.UtcNow < nextDigestCheck && confirmCopy == null) return false;
                string candidate = DiskVersion();
                nextDigestCheck = DateTime.UtcNow.AddSeconds(30);
                if (candidate == null || candidate == taskVersion) return false;

                bool stored;
                string version;
                var fresh = ReadTasks(out stored, out version);
                if (!stored || candidate != version || EnsureTaskIds(fresh) || fresh.Any(colors.IsRemoved))
                    return false;
                if (confirmCopy != null)
                {
                    string copy = Path.ChangeExtension(path, "conflict-" + Guid.NewGuid().ToString("N") + ".json");
                    if (!confirmCopy(copy)) return false;
                    WriteAtomically(copy, serializer, live, "无法保存本次编辑的副本。");
                }
                var expanded = live.SelectMany(t => t.SelfAndDescendants()).Where(t => t.Steps.Count != 0)
                    .ToDictionary(t => t.Id, t => t.Expanded);
                foreach (var item in fresh.SelectMany(t => t.SelfAndDescendants()))
                    if (expanded.ContainsKey(item.Id)) item.Expanded = expanded[item.Id];
                live.Clear();
                live.AddRange(fresh);
                AcceptTaskVersion(version);
                return true;
            }
        }
    }

    internal sealed partial class TaskCardWindow
    {
        private readonly DispatcherTimer fileRefreshTimer = new DispatcherTimer(DispatcherPriority.Background);

        internal void InitializeFileRefresh()
        {
            fileRefreshTimer.Interval = TimeSpan.FromSeconds(1);
            fileRefreshTimer.Tick += RefreshTaskFile;
            fileRefreshTimer.Start();
        }

        internal void StopFileRefresh()
        {
            fileRefreshTimer.Stop();
            fileRefreshTimer.Tick -= RefreshTaskFile;
        }

        private void RefreshTaskFile(object sender, EventArgs args)
        {
            if (syncClosed || syncBusy || !IsEnabled || activeTaskCardDrag != null || Mouse.Captured != null ||
                OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
            Func<string, bool> confirm = null;
            if (unsaved)
            {
                if (saveError != TaskStore.FileChanged || !IsVisible || IsBackgroundMode) return;
                confirm = copy =>
                {
                    // Do not keep prompting after Cancel. Clicking Retry rechecks the version.
                    saveError = "文件已有新内容。点击重试可另存当前编辑并加载新内容。";
                    RenderSaveState();
                    return AppDialog.Confirm(this, "任务文件已更新", "将本次编辑另存为副本，再加载最新任务？",
                        "另存并加载", "两份内容都会保留。编辑副本位于 " + copy);
                };
            }
            try
            {
                if (!store.RefreshTaskFile(items, categoryColors, confirm)) return;
            }
            catch (IOException) { return; }
            catch (InvalidDataException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (FormatException) { return; }
            catch (OverflowException) { return; }
            catch (ArgumentException) { return; }
            unsaved = false;
            saveError = null;
            today = DateTime.Today;
            RequestSync();
            Render();
            CheckDailyUpdates();
        }
    }
}
