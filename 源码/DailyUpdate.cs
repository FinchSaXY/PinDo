using System;
using System.IO;
using System.Text;
using System.Threading;

namespace DeskCard
{
    // No foreground activation. The event only asks the owner of the task file
    // to check for pending changes. A missed event is recovered on the next tick.
    internal sealed class DailyUpdate : IDisposable
    {
        internal const int Changed = 0, Unchanged = 10, Busy = 11, Invalid = 12, Queued = 13;
        private const string Prefix = "Local\\DeskCard-Daily-";
        private readonly EventWaitHandle request;
        private readonly RegisteredWaitHandle listener;

        internal DailyUpdate(TaskCardWindow window, string key)
        {
            request = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + key);
            listener = ThreadPool.RegisterWaitForSingleObject(request, delegate
            {
                window.Dispatcher.BeginInvoke(new Action(window.CheckDailyUpdates));
            }, null, Timeout.Infinite, false);
        }

        public void Dispose()
        {
            listener.Unregister(null);
            request.Dispose();
        }

        internal static int Submit(string path, string key, bool ownsStore)
        {
            string json;
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false, true)))
                json = input.ReadToEnd();
            if (json.Length == 0 || Encoding.UTF8.GetByteCount(json) > 65532) return Invalid;
            var store = new TaskStore(path);
            if (!store.HasStoredTasks || store.HasPendingSync) return Busy;
            var account = store.ReadSyncSettings();
            if (account != null && account.Enabled && (account.SwitchingAccount ||
                store.ReadSyncCheckpoint(account.AccountKey).Conflicts != 0)) return Busy;
            if (ownsStore)
            {
                var colors = store.LoadCategoryColors();
                var statuses = store.LoadStatuses();
                bool changed = store.ConsumeDaily(null, colors, statuses);
                changed |= store.ApplyDailyUpdate(null, colors, statuses, json, DateTime.Today);
                return changed ? Changed : Unchanged;
            }

            string file = store.StageDaily(json, DateTime.Today);
            if (file == null) return Unchanged;
            EventWaitHandle wake;
            if (!EventWaitHandle.TryOpenExisting(Prefix + key, out wake)) return Queued;
            using (wake) wake.Set();
            for (int attempt = 0; attempt < 60 && File.Exists(file); attempt++) Thread.Sleep(100);
            if (File.Exists(file + ".conflict")) return Invalid;
            return File.Exists(file) ? Queued : Changed;
        }
    }

    internal sealed partial class TaskCardWindow
    {
        internal void CheckDailyUpdates()
        {
            if (syncClosed || syncBusy || SyncBlocked() || store.HasPendingSync || ConflictCount != 0 ||
                (SyncEnabled && (syncAccount.SwitchingAccount || syncState == null || syncError != null))) return;
            try
            {
                if (!store.ConsumeDaily(items, categoryColors, statuses)) return;
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (System.Runtime.Serialization.SerializationException) { return; }
            today = DateTime.Today;
            RequestSync();
            Render();
        }
    }
}
