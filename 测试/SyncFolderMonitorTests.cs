using System;
using System.IO;
using System.Threading;
using DeskCard;

internal static class SyncFolderMonitorTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static int Main()
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        string profile = Path.GetFullPath(Path.Combine(temp, "PinDo-Watcher-" + Guid.NewGuid().ToString("N")));
        string folder = Path.Combine(profile, "Nutstore", "1", "DeskCardSync-v1");
        const string device = "10000000-0000-0000-0000-000000000000";
        const string other = "20000000-0000-0000-0000-000000000000";
        string ownFile = Path.Combine(folder, device + ".json");
        string peerFile = Path.Combine(folder, other + ".json");
        string temporary = Path.Combine(folder, "pending.tmp");
        try
        {
            int count = 0;
            Action<SyncFolderMonitor> signal = source => Interlocked.Increment(ref count);
            Check(SyncFolderMonitor.TryStart(profile, device, signal) == null && !Directory.Exists(profile),
                "Never create absent mirror directories");
            Directory.CreateDirectory(folder);
            Check(SyncFolderMonitor.TryStart(profile, device, signal) == null, "Require a matching device file");
            File.WriteAllText(ownFile, "opaque");
            Check(SyncFolderMonitor.TryStart(profile, other, signal) == null, "Wrong account");
            Check(SyncFolderMonitor.TryStart(profile, "..", signal) == null, "Invalid device name");
            using (var monitor = SyncFolderMonitor.TryStart(profile, device, signal))
            {
                Check(monitor != null && monitor.Matches(device) && !monitor.Matches(other), "Attach verified mirror");
                File.AppendAllText(ownFile, "echo");
                File.WriteAllText(Path.Combine(folder, "invalid.json"), "ignored");
                string nested = Directory.CreateDirectory(Path.Combine(folder, "sub")).FullName;
                File.WriteAllText(Path.Combine(nested, other + ".json"), "ignored");
                File.WriteAllText(temporary, "ignored");
                Thread.Sleep(200);
                Check(count == 0, "Ignore own PUT echoes, temporary names and subdirectories");
                File.Move(temporary, peerFile);
                Check(SpinWait.SpinUntil(() => count == 1, 3000), "Atomic rename into peer file");
                for (int i = 0; i < 50; ++i) File.AppendAllText(peerFile, "x");
                Thread.Sleep(200);
                Check(count == 1, "Coalesce all events up to a metadata check");
                monitor.BeginCheck();
                File.Move(peerFile, temporary);
                Check(SpinWait.SpinUntil(() => count == 2, 3000), "Atomic rename out of peer file");
                monitor.BeginCheck();
                using (File.Open(peerFile, FileMode.Create, FileAccess.Write, FileShare.None))
                    Check(SpinWait.SpinUntil(() => count == 3, 3000), "Do not open the peer body");
                monitor.BeginCheck();
                File.Delete(peerFile);
                Check(SpinWait.SpinUntil(() => count == 4, 3000), "Deletion");
                File.Delete(ownFile);
                Check(!monitor.Matches(device), "An absent device marker invalidates the binding");
            }
            File.WriteAllText(peerFile, "after dispose");
            Thread.Sleep(200);
            Check(count == 4, "No callbacks after disposal");
            Console.WriteLine("PASS mirror discovery, account isolation, event filtering, coalescing and shutdown");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        finally
        {
            if (profile.StartsWith(Path.Combine(temp, "PinDo-Watcher-"), StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(profile)) Directory.Delete(profile, true);
        }
    }
}
