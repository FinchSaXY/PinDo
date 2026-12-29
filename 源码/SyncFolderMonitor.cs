using System;
using System.IO;
using System.Security;
using System.Threading;

namespace DeskCard
{
    // The desktop client's mirror is a hint only. WebDAV remains the source of
    // truth, even when the mirror is delayed, partially synced, or unavailable.
    internal sealed class SyncFolderMonitor : IDisposable
    {
        private readonly FileSystemWatcher watcher;
        private readonly string device;
        private readonly string marker;
        private readonly Action<SyncFolderMonitor> changed;
        private int pending;
        private volatile bool failed, disposed;

        private SyncFolderMonitor(string directory, string device, Action<SyncFolderMonitor> changed)
        {
            this.device = device;
            this.changed = changed;
            marker = Path.Combine(directory, device + ".json");
            watcher = new FileSystemWatcher(directory, "*")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false
            };
            watcher.Created += FileChanged;
            watcher.Changed += FileChanged;
            watcher.Deleted += FileChanged;
            watcher.Renamed += FileRenamed;
            watcher.Error += WatchFailed;
        }

        internal static SyncFolderMonitor TryStart(string profile, string device, Action<SyncFolderMonitor> changed)
        {
            if (String.IsNullOrEmpty(profile) || !ValidDevice(device)) return null;
            SyncFolderMonitor monitor = null;
            try
            {
                if (!Path.IsPathRooted(profile) || profile.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                string directory = profile;
                foreach (string part in new[] { "Nutstore", "1", "DeskCardSync-v1" })
                {
                    directory = Path.Combine(directory, part);
                    if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        return null;
                }
                // File.Exists checks the account-specific filename without opening cloud placeholders.
                if (!File.Exists(Path.Combine(directory, device + ".json"))) return null;
                monitor = new SyncFolderMonitor(directory, device, changed);
                monitor.watcher.EnableRaisingEvents = true;
                return monitor;
            }
            catch (Exception error)
            {
                if (monitor != null) monitor.Dispose();
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is SecurityException || error is NotSupportedException || error is System.ComponentModel.Win32Exception))
                    throw;
                return null;
            }
        }

        internal bool Matches(string currentDevice)
        {
            return !disposed && !failed && currentDevice == device && File.Exists(marker);
        }

        internal void BeginCheck()
        {
            // All events before this PROPFIND share one dispatcher callback.
            Interlocked.Exchange(ref pending, 0);
        }

        private static bool ValidDevice(string id)
        {
            Guid parsed;
            return id != null && id.Length == 36 && Guid.TryParseExact(id, "D", out parsed) && parsed != Guid.Empty;
        }

        private bool IsPeer(string name)
        {
            if (name == null || name.Length != 41 || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return false;
            string id = name.Substring(0, 36);
            return ValidDevice(id) && !String.Equals(id, device, StringComparison.OrdinalIgnoreCase);
        }

        private void FileChanged(object sender, FileSystemEventArgs args)
        {
            if (IsPeer(args.Name)) Signal();
        }

        private void FileRenamed(object sender, RenamedEventArgs args)
        {
            if (IsPeer(args.Name) || IsPeer(args.OldName)) Signal();
        }

        private void WatchFailed(object sender, ErrorEventArgs args)
        {
            failed = true;
            Signal();
        }

        private void Signal()
        {
            if (!disposed && Interlocked.Exchange(ref pending, 1) == 0) changed(this);
        }

        public void Dispose()
        {
            disposed = true;
            watcher.Dispose();
        }
    }
}
