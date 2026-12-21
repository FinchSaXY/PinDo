using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeskCard
{
    internal static class BoardTransferTests
    {
        private const string Marker = "2026-12-01-0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF.dismissed";

        private static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
        }

        private static void Reject(Action action, string detail)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            catch (IOException) { return; }
            throw new InvalidOperationException(detail);
        }

        private static TaskStore Open(string path)
        {
            return new TaskStore(path, Path.Combine(Path.GetDirectoryName(path), "mock-sync"));
        }

        private static string Board(string root, string name, string subdir)
        {
            string dir = Path.Combine(root, name, subdir);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "tasks.json");
        }

        private static void Same(string first, string second, string detail)
        {
            Check(String.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase), detail);
        }

        private static Dictionary<string, byte[]> Snapshot(string dir)
        {
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                .ToDictionary(path => path.Substring(dir.Length + 1), path => File.ReadAllBytes(path));
        }

        private static void Unchanged(string folder, Dictionary<string, byte[]> expected)
        {
            var actual = Snapshot(folder);
            Check(expected.Count == actual.Count && expected.All(pair =>
                actual.ContainsKey(pair.Key) && pair.Value.SequenceEqual(actual[pair.Key])), "Board files changed unexpectedly");
        }

        private static void CheckCopy(string directory, TaskItem original)
        {
            Check(Directory.Exists(directory), "Missing imported or backed-up board");
            string[] expected = { "tasks.json", "tasks.colors.json", "tasks.statuses.json", "tasks.window.json",
                Path.Combine("tasks.daily", Marker) };
            Check(expected.All(name => File.Exists(Path.Combine(directory, name))), "Missing sidecar or dismissal");
            Check(!Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Any(f =>
                new[] { "account.json", "pending.json", "other.txt", "notes.tmp", "invalid.dismissed",
                    "tasks.conflict-test.json", Path.ChangeExtension(Marker, ".json") }.Contains(Path.GetFileName(f))),
                "Copied untrusted file, pending work or account state");
            var store = Open(Path.Combine(directory, "tasks.json"));
            var root = store.Load().Single();
            var step = root.Steps.Single();
            Check(root.Id == original.Id && step.Id == original.Steps.Single().Id, "Task IDs changed");
            Check(step.CompletedDate == original.Steps[0].CompletedDate && step.State == WorkState.Done &&
                step.CompletionNote == "验收完成", "Lost completion history");
            var colors = store.LoadCategoryColors();
            Check(colors.BoardTitle == "旧版迁移演示" && colors.GetPinnedCategories().Single() == root.CategoryId &&
                colors.Resolve(root.Category, root.CategoryId).Hex == "#CCDDEE", "Lost board title, pin or palette");
            Check(store.LoadStatuses().Resolve(root.State, root.StatusId).Name == "复核中", "Lost custom status");
        }

        private static void Transfer(string root)
        {
            var state = Path.Combine(root, "profile");
            string oldFile = Board(root, "旧版", "桌面任务卡片数据");
            string newFile = Board(root, "新版", "PinDo-Preview-Data");
            string oldFolder = Path.GetDirectoryName(oldFile);
            string newFolder = Path.GetDirectoryName(newFile);
            var old = Open(oldFile);
            var colors = new CategoryColorProfile { BoardTitle = "旧版迁移演示" };
            var category = colors.Add("演示", "#CCDDEE");
            colors.SetPinnedCategories(new[] {category.Id});
            old.SaveCategoryColors(colors);
            var statuses = new StatusProfile();
            var custom = statuses.Add("复核中", "#BBEECC", WorkState.Doing);
            old.SaveStatuses(statuses);
            old.SaveWindowLayout(new WindowLayout(11, 23, 510, 650));
            var task = new TaskItem {
                Title = "演示计划", CategoryId = category.Id, State = custom.Kind, StatusId = custom.Id,
                Steps = { new TaskItem { Title = "检查素材", CategoryId = category.Id, State = WorkState.Done,
                    CompletedDate = new DateTime(2026,12,1), CompletionNote = "验收完成" } }
            };
            old.Save(new List<TaskItem> {task});
            var daily = Directory.CreateDirectory(Path.Combine(oldFolder, "tasks.daily")).FullName;
            foreach (var file in new[] { Marker, Path.ChangeExtension(Marker, ".json"), "invalid.dismissed", "notes.tmp" })
                File.WriteAllText(Path.Combine(daily, file), "test");
            foreach (var file in new[] {"account.json", "pending.json", "tasks.conflict-test.json", "other.txt"})
                File.WriteAllText(Path.Combine(oldFolder, file), "test");
            string oldExe = Path.Combine(root, "旧版", "PinDo.exe");
            string newExe = Path.Combine(root, "新版", "PinDo-Preview.exe");
            File.WriteAllText(oldExe, "not an executable");
            File.WriteAllText(newExe, "not an executable");
            var oldBefore = Snapshot(oldFolder);
            Same(oldFile, BoardTransfer.ResolveSource(oldExe), "Old program detection");
            Same(oldFile, BoardTransfer.ResolveSource(oldFile), "Direct selection");

            new BoardTransfer(oldFile, state).Remember();
            var transfer = new BoardTransfer(newFile, state);
            Open(newFile).SaveWindowLayout(new WindowLayout(2, 4, 400, 620));
            transfer.Remember();
            Same(oldFile, transfer.FindPrevious(), "Blank destination lost the last board");
            string backup = transfer.Import(oldFile);
            Check(backup != oldFolder && backup != newFolder, "Import did not create an independent backup");
            CheckCopy(backup, task);
            CheckCopy(newFolder, task);
            Same(newFile, BoardTransfer.ResolveSource(newExe), "Preview program detection");
            var after = Snapshot(newFolder);
            Reject(() => transfer.Import(oldFile), "Repeated import overwrote existing data");
            Unchanged(newFolder, after);
            Unchanged(oldFolder, oldBefore);
            string manual = transfer.Backup();
            Check(manual != backup && manual != newFolder, "Manual backup must have its own folder");
            CheckCopy(manual, task);
            Console.WriteLine("PASS source detection, migration, stable IDs, history, preferences, exclusion rules and backups");
        }

        private static void Failures(string root)
        {
            string file = Board(root, "protected", "PinDo-Preview-Data");
            string source = Board(root, "source", "桌面任务卡片数据");
            string dir = Path.GetDirectoryName(file);
            var transfer = new BoardTransfer(file, Path.Combine(root, "failure-state"));
            Open(file).SaveWindowLayout(new WindowLayout(5, 6, 440, 620));
            var fresh = Snapshot(dir);
            File.WriteAllText(source, "[{");
            Reject(() => transfer.Import(source), "Corrupt source was accepted");
            Unchanged(dir, fresh);
            var store = Open(source);
            File.WriteAllText(source, "[]");
            store.Save(new List<TaskItem>{ new TaskItem { Title = "来自旧版" } });
            File.WriteAllText(file, "[]");
            var empty = Snapshot(dir);
            Reject(() => transfer.Import(source), "An intentionally empty board was replaced");
            Unchanged(dir, empty);
            File.WriteAllText(file, "[");
            var damaged = Snapshot(dir);
            Reject(() => transfer.Import(source), "An unreadable destination was overwritten");
            Unchanged(dir, damaged);
            Console.WriteLine("PASS corrupt-source rollback, deliberate empty list and damaged destination protection");
        }

        private static void VersionBackups(string root)
        {
            string target = Board(root, "portable", "PinDo-Preview-Data");
            string state = Path.Combine(root, "version-state");
            var transfer = new BoardTransfer(target, state);
            var store = Open(target);
            var task = new TaskItem {Title = "升级前"};
            store.Save(new List<TaskItem> { task });
            string first = transfer.BackupForVersion("0.5.0-preview.3");
            Check(!String.IsNullOrEmpty(first) && File.Exists(Path.Combine(first, "tasks.json")), "No initial upgrade backup");
            task.Title = "升级后";
            store.Save(new List<TaskItem> { task });
            var next = new BoardTransfer(target, state);
            Check(next.BackupForVersion("0.5.0-preview.3") == null, "Backed up again on ordinary launch");
            string second = next.BackupForVersion("0.5.1");
            Check(!String.IsNullOrEmpty(second) && second != first &&
                Open(Path.Combine(second,"tasks.json")).Load().Single().Title == "升级后" &&
                Open(Path.Combine(first,"tasks.json")).Load().Single().Title == "升级前", "Unsafe version snapshots");
            Console.WriteLine("PASS same-directory upgrade creates one independent snapshot per version");
        }

        [STAThread]
        public static int Main()
        {
            string temp = Path.GetFullPath(Path.GetTempPath());
            // Leave room under MAX_PATH for the import stage and the full daily marker.
            string name = "pt-" + Guid.NewGuid().ToString("N");
            string root = Path.Combine(temp, name);
            if (Directory.Exists(root)) throw new IOException("Unexpected fixture collision");
            Directory.CreateDirectory(root);
            try
            {
                Transfer(root);
                Failures(root);
                VersionBackups(root);
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                var dir = new DirectoryInfo(root);
                if (dir.Exists && dir.Name == name && dir.Parent != null &&
                    String.Equals(dir.Parent.FullName.TrimEnd('\\'), temp.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                    (dir.Attributes & FileAttributes.ReparsePoint) == 0)
                    dir.Delete(true);
            }
        }
    }
}
