using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Windows.Interop;
using DeskCard;

internal static class WindowsSyncTests
{
    private static void Require(bool condition, string explanation)
    {
        if (!condition) throw new InvalidOperationException(explanation);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Verify(args);
            if (args.Length > 1) VerifyAutomaticSync(args[0], new Uri(args[1]));
            if (args.Length > 2) VerifyOfflineCopy(args[0], args[2]);
            return 0;
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine(failure);
            return 1;
        }
    }

    private static void Verify(string[] args)
    {
        string dir = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "tasks.json");
        var store = new TaskStore(path, dir);
        var task = new TaskItem { Title = "待办", Steps = { new TaskItem { Title = "第一步" } } };
        var initial = new List<TaskItem> { task };
        store.Save(initial);
        var settings = SyncSettings.Create("test@example.invalid", "sample-password-for-local-test", true);
        store.SaveSyncSettings(settings);
        var restored = store.ReadSyncSettings();
        Require(restored.Enabled && restored.Password() == "sample-password-for-local-test", "Credential recovery failed");
        Require(!File.ReadAllText(store.SyncSettingsPath).Contains("sample-password-for-local-test"), "Plain password persisted");
        string account = settings.AccountKey;
        var state = store.ReadSyncCheckpoint(account);
        string snapshot = store.CaptureSyncSnapshot(initial, store.LoadCategoryColors(), store.LoadStatuses());
        store.SaveWindowLayout(new WindowLayout(457, 82, 480, 750, null, null, "测试看板", 77));
        var pinned = store.LoadCategoryColors();
        pinned.SetPinnedCategories(new[] { "work" });
        var shared = store.CaptureSyncSnapshot(initial, pinned, store.LoadStatuses());
        Require(shared.Contains("测试看板") && shared.Contains("\"BackgroundTransparency\":77") &&
            shared.Contains("PinnedCategories") && !shared.Contains("\"Left\""), "Missing migrating board preferences");
        var received = store.ParseSyncSnapshot(shared.Replace("测试看板","手机看板").Replace("\"work\"","\"personal\""),
            pinned);
        Require(received.Colors.GetPinnedCategories().Single() == "personal" &&
            store.CaptureSyncSnapshot(received.Items, received.Colors, received.Statuses).Contains("手机看板"),
            "Phone title and pins must replace the old desktop values");
        store.SaveWindowLayout(new WindowLayout(457, 82, 480, 750));
        var empty = "{\"tasks\":[],\"colors\":{},\"statuses\":{}}";
        var noOtherDevices = new Dictionary<string, string>();
        var first = DeskSync.Merge(snapshot, null, null, state.Device, noOtherDevices);
        var switched = DeskSync.Merge(empty, snapshot, first.Document, state.Device, noOtherDevices, false);
        Require(switched.Document == first.Document, "Switching accounts erased cloud tasks");
        var custom = store.ParseSyncSnapshot(snapshot.Replace("\"Categories\":[]",
            "\"WorkName\":\"项目\",\"Categories\":[]").Replace("\"statuses\":{}",
            "\"statuses\":{\"Statuses\":[{\"Id\":\"todo\",\"Kind\":0,\"Name\":\"准备\",\"Hex\":\"#AABBCC\"}]}"),
            new CategoryColorProfile());
        state.Baseline = store.CaptureSyncSnapshot(custom.Items, custom.Colors, custom.Statuses);
        state.Document = first.Document;
        state.VerifiedFiles = new Dictionary<string, long> { { "peer/123/456", 1234567890L } };
        store.SaveSyncCheckpoint(account, state);
        Require(store.ReadSyncCheckpoint(account).VerifiedFiles["peer/123/456"] == 1234567890L, "Lost metadata on restart");
        Require(!state.Document.Contains("VerifiedFiles"), "Local DAV metadata leaked into cloud document");
        File.WriteAllText(Path.ChangeExtension(path, ".statuses.json"), "not-json");
        Require(store.LoadCategoryColors().Options().Any(x => x.Name == "项目"), "Missing colors erased custom profile");
        Require(store.LoadStatuses().Options().Any(x => x.Name == "准备"), "Damaged statuses erased custom profile");
        store.SaveCategoryColors(new CategoryColorProfile());
        store.SaveStatuses(new StatusProfile());
        Require(!store.LoadCategoryColors().Options().Any(x => x.Name == "项目") &&
            !store.LoadStatuses().Options().Any(x => x.Name == "准备"), "Explicit profile reset was ignored");
        var allRemoved = first.Snapshot.Replace("\"Categories\":[]", "\"RemovedCategories\":[\"work\",\"personal\",\"research\"]");
        var remaining = store.ParseSyncSnapshot(allRemoved, new CategoryColorProfile());
        Require(remaining.Colors.Options().Any() && !remaining.Colors.IsRemoved(remaining.Items[0]),
            "Concurrent category removal could hide surviving tasks");
        var parsed = store.ParseSyncSnapshot(snapshot, store.LoadCategoryColors());
        Require(parsed.Items.Single().Steps.Single().Id == task.Steps[0].Id, "Lost child identity");
        Require(parsed.Statuses.Options().Count == 4, "Missing built-in status defaults");
        parsed.Items[0].Steps[0].Title = "手机更新";
        state.Baseline = store.CaptureSyncSnapshot(parsed.Items, parsed.Colors, parsed.Statuses);
        state.Document = "{\"version\":1,\"records\":{}}";
        using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { store.CommitSync(account, state, parsed); }
            catch (IOException) { }
            Require(store.HasPendingSync, "Lost pending writes after interrupted commit");
        }
        var reopened = new TaskStore(path, dir);
        Require(reopened.Load().Single().Steps.Single().Title == "手机更新", "Restart failed to finish pending commit");
        Require(!reopened.HasPendingSync && reopened.ReadSyncCheckpoint(account).Device == state.Device, "Lost checkpoint");
        Require(reopened.ReadSyncCheckpoint(account).Baseline == state.Baseline, "Baseline and device diverged");
        Require(reopened.ReadSyncCheckpoint(SyncSettings.Create("else@example.invalid", "x", true).AccountKey).Device != state.Device,
            "Two accounts share a device history");
        string before = File.ReadAllText(path);
        bool bad = false;
        try { reopened.ParseSyncSnapshot("{\"tasks\":[{\"Title\":\"no id\"}],\"statuses\":{},\"colors\":{}}", parsed.Colors); }
        catch (InvalidDataException) { bad = true; }
        Require(bad && before == File.ReadAllText(path), "Accepted an invalid task ID");
        File.Move(path, Path.Combine(dir, "renamed.json"));
        Require(reopened.Load().Single().Steps.Single().Title == "手机更新", "Missing storage was treated as deletion");
        Console.WriteLine("PASS encrypted credentials, local checkpoint, stable IDs, interrupted commit recovery, account isolation, invalid data");
    }

    private static void VerifyOfflineCopy(string root, string backup)
    {
        // Keep all copies local. The transport is never constructed for this test.
        string dir = Path.Combine(root, "local-only");
        Directory.CreateDirectory(dir);
        foreach (string name in new[] { "tasks.json", "tasks.colors.json", "tasks.statuses.json", "tasks.window.json" })
        {
            if (name == "tasks.window.json" && !File.Exists(Path.Combine(backup, name))) continue;
            File.Copy(Path.Combine(backup, name), Path.Combine(dir, name));
        }
        var store = new TaskStore(Path.Combine(dir, "tasks.json"), dir);
        var tasks = store.Load();
        var colors = store.LoadCategoryColors();
        var statuses = store.LoadStatuses();
        var snapshot = store.CaptureSyncSnapshot(tasks, colors, statuses);
        string device = Guid.NewGuid().ToString("D");
        var result = DeskSync.Merge(snapshot, null, null, device, new Dictionary<string, string>());
        var view = store.ParseSyncSnapshot(result.Snapshot, colors);
        string normalized = store.CaptureSyncSnapshot(view.Items, view.Colors, view.Statuses);
        Require(normalized == snapshot, "Offline roundtrip changed stored task contents");
        Require(colors.GetPinnedCategories().SequenceEqual(view.Colors.GetPinnedCategories()), "Desktop pins changed");
        var second = DeskSync.Merge(normalized, snapshot, result.Document, device,
            new Dictionary<string, string> { { device, result.Document } });
        Require(second.Conflicts == 0 && !second.NeedsPublish, "Roundtrip generated phantom changes");
        var checkpoint = new SyncCheckpoint { Device = device, Document = result.Document, Baseline = normalized };
        var account = SyncSettings.Create("example@example.invalid", "test", false);
        store.CommitSync(account.AccountKey, checkpoint, view);
        Require(checkpoint.Document == store.ReadSyncCheckpoint(account.AccountKey).Document, "Local document mismatch");
        Require(store.CaptureSyncSnapshot(store.Load(), store.LoadCategoryColors(), store.LoadStatuses()) == snapshot,
            "Commit changed task contents");
        Console.WriteLine("PASS offline compatibility, {0} task and subtask IDs, profile settings, pins and persistence",
            tasks.SelectMany(task => task.SelfAndDescendants()).Count());
    }

    private static void WaitUntil(Func<bool> done)
    {
        var timeout = DateTime.UtcNow.AddSeconds(12);
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += delegate { if (done() || DateTime.UtcNow > timeout) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Require(done(), "Automatic sync timed out");
    }

    private static void VerifyAutomaticSync(string folder, Uri endpoint)
    {
        if (!endpoint.IsLoopback) throw new ArgumentException("localhost test server expected");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        const string windows = "10000000-0000-0000-0000-000000000000";
        const string android = "20000000-0000-0000-0000-000000000000";
        const string email = "sync@example.invalid", secret = "fake-app-password";
        var account = SyncSettings.Create(email, secret, true);
        string dir = Path.Combine(folder, "wpf");
        Directory.CreateDirectory(dir);
        var store = new TaskStore(Path.Combine(dir, "tasks.json"), dir);
        var tasks = new List<TaskItem> { new TaskItem { Title = "自动上传", Steps = { new TaskItem { Title = "步骤" } } } };
        store.Save(tasks);
        store.SaveSyncSettings(account);
        store.SaveWindowLayout(new WindowLayout(457, 82, 480, 750, null, null, "测试看板", 77));
        store.SaveSyncCheckpoint(account.AccountKey, new SyncCheckpoint { Device = windows });
        var window = new TaskCardWindow(store, tasks);
        var type = typeof(TaskCardWindow);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => type.GetField(name, flags).GetValue(window);
        Action<string> call = name => type.GetMethod(name, flags).Invoke(window, null);
        var desktop = new DeskSync(endpoint, email, secret);
        var phone = new DeskSync(endpoint, email, secret);
        type.GetField("syncClient", flags).SetValue(window, desktop);
        call("InitializeSync");
        WaitUntil(() => field("syncError") != null);
        var pending = store.ReadSyncCheckpoint(account.AccountKey);
        Require(pending.Document != null && pending.LastSuccess == null, "Failed publish lost checkpoint");
        Require(pending.VerifiedFiles == null || pending.VerifiedFiles.Count == 0, "Failed PUT was marked as verified");
        var timer = (DispatcherTimer)field("syncTimer");
        Require(timer.IsEnabled && timer.Interval.TotalSeconds == 120, "Retry was not scheduled");
        timer.Interval = TimeSpan.FromMilliseconds(50);
        WaitUntil(() => ((SyncCheckpoint)field("syncState")).LastSuccess != null);
        Require(!timer.IsEnabled, "Successful retry must not start idle polling");
        var uploaded = store.ReadSyncCheckpoint(account.AccountKey);
        Require(uploaded.VerifiedFiles != null && uploaded.VerifiedFiles.Count == 1 &&
            uploaded.VerifiedFiles.Keys.Single().StartsWith(windows + "/etag/"),
            "Confirmed PUT must be saved before the next pull");
        string empty = "{\"tasks\":[],\"colors\":{},\"statuses\":{}}";
        var copy = phone.Pull(empty, null, null, android);
        Require(copy.Snapshot.Contains("自动上传"), "Retry did not publish");
        Require(copy.Snapshot.Contains("测试看板") && copy.Snapshot.Contains("\"BackgroundTransparency\":77") &&
            copy.Snapshot.Contains("\"BoardColor\":\"#D5EFF1\"") &&
            !copy.Snapshot.Contains("\"Left\""), "Legacy board settings not published or published window coordinates");
        var edited = copy.Snapshot.Replace("步骤", "手机修改").Replace("测试看板", "手机标题")
            .Replace("\"BackgroundTransparency\":77", "\"BackgroundTransparency\":64")
            .Replace("#D5EFF1", "#E0E8FB").Replace("\"Categories\":[]", "\"PinnedCategories\":[\"work\"],\"Categories\":[]");
        var remote = phone.Pull(edited, copy.Snapshot, copy.Document, android);
        phone.Publish(android, remote.Document);
        tasks[0].Title = "保存后上传";
        call("Save");
        Require(timer.Interval.TotalSeconds == 2, "Save did not request immediate sync");
        WaitUntil(() => !(bool)field("syncBusy") && tasks.Single().Steps.Single().Title == "手机修改");
        Require(!timer.IsEnabled, "A successful edit must not enable polling");
        var check = phone.Pull(remote.Snapshot, remote.Snapshot, remote.Document, android);
        Require(check.Snapshot.Contains("保存后上传") && check.Conflicts == 0, "Concurrent parent/child updates did not merge");
        Require(store.Load().Single().Steps.Single().Title == "手机修改", "Downloaded child not saved");
        var appearance = store.LoadCategoryColors();
        Require((string)field("boardTitle") == "手机标题" && (int)field("backgroundTransparency") == 64 &&
            appearance.BoardTitle == "手机标题" && appearance.SharedTransparency == 64 &&
            appearance.BoardColor == "#E0E8FB" && appearance.GetPinnedCategories().Single() == "work",
            "Remote board settings not applied to window and disk");
        Console.WriteLine("PASS board title, color, opacity and pinned categories across clients");
        tasks[0].Title = "第一次本机编辑";
        call("Save");
        call("StartSync");
        tasks[0].Title = "下载期间的新改动";
        call("Save");
        WaitUntil(() => !(bool)field("syncBusy") && !(bool)field("syncDirty"));
        var fresh = phone.Pull(check.Snapshot, check.Snapshot, check.Document, android);
        Require(fresh.Snapshot.Contains("下载期间的新改动"), "Racing save lost");
        var other = phone.Pull(fresh.Snapshot.Replace("下载期间的新改动", "两个版本"), fresh.Snapshot, fresh.Document, android);
        phone.Publish(android, other.Document);
        tasks[0].Title = "保留两个版本";
        call("Save");
        call("StartSync");
        WaitUntil(() => !(bool)field("syncBusy"));
        var conflict = store.ReadSyncCheckpoint(account.AccountKey);
        Require(conflict.Conflicts == 1, "Conflict was not persisted");
        new WindowInteropHelper(window).EnsureHandle();
        var settings = new CloudSettingsDialog(window, account);
        settings.RefreshStatus("已连接", true, false, 1);
        var review = new SyncConflictDialog(window, conflict.Document, windows);
        Require(review.RecordKey == "task:" + tasks[0].Id, "No conflict choices");
        review.Close();
        settings.Close();
        call("CloseSync");
        Require(!timer.IsEnabled, "Timer left running after close");
        Console.WriteLine("PASS WPF startup, offline retry, automatic save, remote refresh, editing during sync, conflicts and settings");
        app.Shutdown();
    }
}
