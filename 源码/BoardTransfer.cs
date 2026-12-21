using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskCard
{
    public sealed partial class TaskStore
    {
        // Read-only validation. Load() can repair IDs or finish a pending sync, so only
        // use it on our private staging copy, never on a board selected for import.
        internal List<TaskItem> InspectBoard()
        {
            bool stored;
            var rows = ReadTasks(out stored);
            if (!stored) throw new InvalidDataException("找不到旧清单的 tasks.json。");
            if ((File.Exists(categoryColorsPath) && ReadProfile<CategoryColorProfile>(categoryColorsPath, CategoryColorsSerializer) == null) ||
                (File.Exists(statusesPath) && ReadProfile<StatusProfile>(statusesPath, StatusesSerializer) == null) ||
                (File.Exists(windowLayoutPath) && LoadWindowLayout() == null))
                throw new InvalidDataException("分类、状态或窗口文件有损坏。请换一份完整备份。");
            return rows;
        }
    }

    // The program folder remains portable. Only a recent path, upgrade stamps and
    // recovery copies live in the user's local profile. No WebDAV credentials travel.
    internal sealed class BoardTransfer
    {
        internal readonly string Target, StateFolder;
        private readonly string directory;
        private readonly string stamp;
        private static readonly string[] Names = { "tasks.colors.json", "tasks.statuses.json", "tasks.window.json", "tasks.json" };
        private static readonly Regex Marker = new Regex(@"^\d{4}-\d\d-\d\d-[A-Fa-f0-9]{64}\.dismissed$");
        private static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
        internal string Backups { get { return Path.Combine(StateFolder, "Backups"); } }
        internal string LastPath { get { return Path.Combine(StateFolder, "last-board.txt"); } }
        internal static string Version
        {
            get { return typeof(BoardTransfer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion; }
        }

        internal BoardTransfer(string targetTaskFile, string stateFolder)
        {
            Target = Path.GetFullPath(targetTaskFile);
            if (!Same.Equals(Path.GetFileName(Target), "tasks.json")) throw new ArgumentException("需要标准任务文件路径。");
            directory = Path.GetDirectoryName(Target);
            StateFolder = Path.GetFullPath(stateFolder);
            using (var hash = SHA256.Create())
                stamp = Path.Combine(StateFolder, BitConverter.ToString(hash.ComputeHash(
                    Encoding.UTF8.GetBytes(Target.ToUpperInvariant()))).Replace("-", "") + ".version");
        }

        internal static BoardTransfer ForProgram(string file)
        {
            return new BoardTransfer(file, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PinDo"));
        }

        private static string ReadSmallFile(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && file.Length <= 8192) return File.ReadAllText(path).Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        private static void WriteSmallFile(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Remember()
        {
            if (!File.Exists(Target) || Same.Equals(ReadSmallFile(LastPath), Target)) return;
            WriteSmallFile(LastPath, Target);
        }

        internal bool AlreadyOffered(string file) { return Same.Equals(ReadSmallFile(stamp + ".offer"), file); }
        internal void NoteOffer(string file) { WriteSmallFile(stamp + ".offer", file); }
        internal void MarkCurrent() { WriteSmallFile(stamp, Version); }

        internal string BackupForVersion(string version)
        {
            if (!File.Exists(Target) || ReadSmallFile(stamp) == version) return null;
            string result = Backup();
            WriteSmallFile(stamp, version);
            return result;
        }

        internal static string ResolveSource(string selectedPath)
        {
            string selected = Path.GetFullPath(selectedPath);
            string name = Path.GetFileName(selected);
            if (Same.Equals(name, "tasks.json") && File.Exists(selected)) return selected;
            string folder = Directory.Exists(selected) ? selected : Path.GetDirectoryName(selected);
            if (Directory.Exists(selected) && File.Exists(Path.Combine(folder, "tasks.json"))) return Path.Combine(folder, "tasks.json");
            if (!Directory.Exists(selected) && !Same.Equals(Path.GetExtension(name), ".exe"))
                throw new InvalidDataException("请选择旧版程序或备份里的 tasks.json。");
            string preview = DataLocation.DefaultTaskFile(folder);
            string stable = Path.Combine(folder, "桌面任务卡片数据", "tasks.json");
            bool preferPreview = name.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) >= 0;
            if (File.Exists(preferPreview ? preview : stable)) return preferPreview ? preview : stable;
            if (File.Exists(preferPreview ? stable : preview)) return preferPreview ? stable : preview;
            throw new FileNotFoundException("所选位置没有找到任务。请在原来的程序目录选择旧版程序，或选择备份中的 tasks.json。");
        }

        internal string FindPrevious()
        {
            if (File.Exists(Target)) return null;
            string program = Path.GetDirectoryName(directory);
            var list = new List<string> { ReadSmallFile(LastPath) };
            if (!String.IsNullOrEmpty(program))
            {
                list.Add(Path.Combine(program, "桌面任务卡片数据", "tasks.json"));
                string parent = Path.GetDirectoryName(program);
                if (!String.IsNullOrEmpty(parent))
                {
                    list.Add(DataLocation.DefaultTaskFile(parent));
                    list.Add(Path.Combine(parent, "桌面任务卡片数据", "tasks.json"));
                    // Release ZIPs unpack to PinDo or PinDo-<version>. Look only
                    // next to the new folder and only at our exact release names.
                    list.Add(Path.Combine(parent, "PinDo", "桌面任务卡片数据", "tasks.json"));
                    if (Regex.IsMatch(parent, @"^[a-zA-Z]:[\\/]") &&
                        new DriveInfo(Path.GetPathRoot(parent)).DriveType == DriveType.Fixed)
                    {
                        try
                        {
                            var nearby = Directory.EnumerateDirectories(parent, "PinDo-*")
                                .Where(p => Regex.IsMatch(Path.GetFileName(p), @"^PinDo-\d+\.\d+\.\d+(?:-preview\.\d+)?$", RegexOptions.IgnoreCase))
                                .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                                .Select(DataLocation.DefaultTaskFile)
                                .Where(p => !Same.Equals(p, Target) && File.Exists(p))
                                .OrderByDescending(p => File.GetLastWriteTimeUtc(p));
                            list.AddRange(nearby);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
            foreach (string name in list)
            {
                // Only consider exact known paths. Never scan the disk or follow an
                // arbitrary UNC location read from the recent-board hint.
                if (String.IsNullOrEmpty(name) || !Regex.IsMatch(name, @"^[a-zA-Z]:[\\/]")) continue;
                try
                {
                    string file = Path.GetFullPath(name);
                    if (Same.Equals(file, Target) || !Same.Equals(Path.GetFileName(file), "tasks.json")) continue;
                    if (new DriveInfo(Path.GetPathRoot(file)).DriveType == DriveType.Network) continue;
                    if (File.Exists(file)) return file;
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (NotSupportedException) { }
            }
            return null;
        }

        private static void CheckPlain(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("数据路径包含链接，请改选实际的数据目录。");
        }

        private static IEnumerable<string> Files(string folder)
        {
            CheckPlain(folder);
            string daily = Path.Combine(folder, "tasks.daily");
            if (Directory.Exists(daily))
            {
                CheckPlain(daily);
                foreach (string file in Directory.GetFiles(daily, "*.dismissed").OrderBy(s => s, Same))
                    if (Marker.IsMatch(Path.GetFileName(file)))
                        yield return Path.Combine("tasks.daily", Path.GetFileName(file));
            }
            // Commit the task list last. Pending daily jobs are never transferred.
            foreach (string name in Names)
                if (File.Exists(Path.Combine(folder, name))) yield return name;
        }

        private static string Fingerprint(string folder)
        {
            var lines = new StringBuilder();
            foreach (string name in Files(folder))
            {
                string file = Path.Combine(folder, name);
                CheckPlain(file);
                using (var input = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var hash = SHA256.Create())
                    lines.Append(name).Append('=').AppendLine(Convert.ToBase64String(hash.ComputeHash(input)));
            }
            return lines.ToString();
        }

        private static void CopyKnown(string folder, string destination)
        {
            string before = Fingerprint(folder);
            Directory.CreateDirectory(destination);
            foreach (string name in Files(folder))
            {
                string file = Path.Combine(destination, name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.Copy(Path.Combine(folder, name), file);
            }
            if (before != Fingerprint(destination) || before != Fingerprint(folder))
                throw new IOException("清单在复制时有变动。请先保存并退出旧版，再试一次。");
        }

        private string CreateBackup(string source, string kind)
        {
            string tag = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
                + "-" + kind + "-" + Guid.NewGuid().ToString("N").Substring(0,8);
            string folder = Path.Combine(Backups, tag);
            string working = folder + ".partial";
            CopyKnown(source, working);
            Directory.Move(working, folder);
            return folder;
        }

        internal string Backup()
        {
            if (!File.Exists(Target)) throw new InvalidDataException("还没有保存过任务。");
            return CreateBackup(directory, "看板");
        }

        internal static string Describe(string file)
        {
            var data = new TaskStore(file, Path.GetDirectoryName(file));
            var rows = data.InspectBoard();
            int total = rows.Sum(t => t.SelfAndDescendants().Count());
            return rows.Count + " 个主任务 · " + (total - rows.Count) + " 个子任务";
        }

        internal string BlockReason()
        {
            if (File.Exists(Target)) return "这里已有清单，升级会直接沿用。如需恢复另一份备份，请将程序解压到空文件夹后再导入，这里不会被覆盖。";
            var store = new TaskStore(Target);
            if (store.HasPendingSync || File.Exists(store.SyncSettingsPath))
                return "此目录已有坚果云设置。请先通过同步取回清单，或在全新的目录中导入。";
            string daily = Path.Combine(directory, "tasks.daily");
            if (Directory.Exists(daily) && Directory.EnumerateFiles(daily, "*.json").Any())
                return "本机有待处理的自动更新，请处理后再导入。";
            return null;
        }

        internal string Import(string sourceTaskFile)
        {
            string source = ResolveSource(sourceTaskFile);
            string folder = Path.GetDirectoryName(source);
            if (Same.Equals(source,Target)) throw new InvalidDataException("已是当前清单。");
            string reason = BlockReason();
            if (reason != null) throw new IOException(reason);
            if (new TaskStore(source).HasPendingSync)
                throw new IOException("旧版有尚未完成的同步。请先打开旧版完成同步，再退出。");
            Directory.CreateDirectory(directory);
            string before = Fingerprint(directory);
            string original = CreateBackup(folder, "导入来源");
            if (!String.IsNullOrEmpty(before)) CreateBackup(directory, "导入前");
            string working = Path.Combine(directory, ".pindo-import-" + Guid.NewGuid().ToString("N"));
            var staged = new List<string>();
            try
            {
                CopyKnown(original, working);
                staged.AddRange(Files(working));
                string list = Path.Combine(working, "tasks.json");
                var inspect = new TaskStore(list, Path.Combine(working, "isolated"));
                int expected = inspect.InspectBoard().Sum(t => t.SelfAndDescendants().Count());
                if (expected == 0) throw new InvalidDataException("所选清单还没有任务。");
                if (inspect.Load().Sum(t => t.SelfAndDescendants().Count()) != expected)
                    throw new InvalidDataException("分类和任务不匹配，已保留备份，未替换当前清单。");
                if (Fingerprint(original) != Fingerprint(folder) || Fingerprint(directory) != before || BlockReason() != null)
                    throw new IOException("文件有变动，未导入。请退出旧版再试。");
                Install(staged, working);
            }
            finally
            {
                // Delete only private staging files, never the source or backups.
                try
                {
                    foreach (string name in staged)
                    {
                        File.Delete(Path.Combine(working, name));
                        File.Delete(Path.Combine(working, name + ".previous"));
                    }
                    string daily = Path.Combine(working, "tasks.daily");
                    if (Directory.Exists(daily)) Directory.Delete(daily);
                    if (Directory.Exists(working)) Directory.Delete(working);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return original;
        }

        private void Install(List<string> files, string working)
        {
            var changed = new Stack<string>();
            try
            {
                foreach (string name in files)
                {
                    string from = Path.Combine(working, name), to = Path.Combine(directory, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (name != "tasks.json" && File.Exists(to))
                    {
                        if (name.EndsWith(".dismissed", StringComparison.OrdinalIgnoreCase)) continue;
                        File.Replace(from, to, from + ".previous");
                    }
                    else File.Move(from, to);
                    changed.Push(name);
                }
            }
            catch
            {
                while (changed.Count > 0)
                {
                    string name = changed.Pop();
                    string file = Path.Combine(directory, name), rollback = Path.Combine(working, name + ".previous");
                    if (File.Exists(rollback)) File.Replace(rollback, file, null);
                    else File.Move(file, Path.Combine(working, name));
                }
                throw;
            }
        }
    }
}
