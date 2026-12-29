using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;

namespace DeskCard
{
    [DataContract]
    internal sealed class SyncSettings
    {
        [DataMember] public string Email;
        [DataMember] public string ProtectedPassword;
        [DataMember] public bool Enabled;
        [DataMember] public bool SwitchingAccount;

        internal string AccountKey
        {
            get
            {
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Email.ToLowerInvariant())))
                        .Replace("-", "").ToLowerInvariant();
            }
        }

        internal string Password()
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword),
                null, DataProtectionScope.CurrentUser));
        }

        internal static SyncSettings Create(string email, string password, bool enabled)
        {
            return new SyncSettings
            {
                Email = email,
                Enabled = enabled,
                ProtectedPassword = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password),
                    null, DataProtectionScope.CurrentUser))
            };
        }
    }

    [DataContract]
    internal sealed class SyncCheckpoint
    {
        [DataMember] public string Device;
        [DataMember] public string Baseline;
        [DataMember] public string Document;
        [DataMember] public int Conflicts;
        [DataMember] public string LastSuccess;
        [DataMember(EmitDefaultValue = false)] public Dictionary<string, long> VerifiedFiles;
    }

    [DataContract]
    internal sealed class SyncTransaction
    {
        [DataMember] public string Account;
        [DataMember] public SyncCheckpoint Checkpoint;
    }

    internal sealed class SyncedTasks
    {
        public List<TaskItem> Items;
        public CategoryColorProfile Colors;
        public StatusProfile Statuses;
    }

    public sealed partial class TaskStore
    {
        private static readonly DataContractJsonSerializer SyncSettingsSerializer =
            new DataContractJsonSerializer(typeof(SyncSettings));
        private static readonly DataContractJsonSerializer SyncCheckpointSerializer =
            new DataContractJsonSerializer(typeof(SyncCheckpoint));
        private static readonly DataContractJsonSerializer SyncTransactionSerializer =
            new DataContractJsonSerializer(typeof(SyncTransaction));

        private readonly string syncDirectory;
        internal string SyncSettingsPath { get { return Path.Combine(syncDirectory, "account.json"); } }
        private string SyncPendingPath { get { return Path.Combine(syncDirectory, "pending.json"); } }
        internal bool HasPendingSync { get { return File.Exists(SyncPendingPath); } }
        internal bool HasStoredTasks { get { return File.Exists(path); } }

        // Losing the local file is different from deliberately saving an empty list.
        private SyncedTasks LastSyncedData()
        {
            var account = ReadSyncSettings();
            if (account == null || String.IsNullOrWhiteSpace(account.Email) || account.SwitchingAccount)
                return null;
            var state = ReadSyncCheckpoint(account.AccountKey);
            if (state.Baseline == null)
                return null;
            return ParseSyncSnapshot(state.Baseline, new CategoryColorProfile());
        }

        private T LastSyncedProfile<T>(Func<SyncedTasks, T> select) where T : class
        {
            // With no readable profile, defaults would look like an intentional reset
            // on the next sync. Use the last confirmed local view instead.
            try
            {
                var data = LastSyncedData();
                return data == null ? null : select(data);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SerializationException) { return null; }
            catch (XmlException) { return null; }
        }

        private static string LocalSyncDirectory(string taskPath)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            using (var sha = SHA256.Create())
            {
                byte[] key = sha.ComputeHash(Encoding.UTF8.GetBytes(taskPath.ToUpperInvariant()));
                return Path.Combine(local, "DeskCard", "Sync", BitConverter.ToString(key).Replace("-", ""));
            }
        }

        private string CheckpointPath(string account)
        {
            if (account == null || account.Length != 64 || account.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("同步账号标识无效。");
            return Path.Combine(syncDirectory, account + ".json");
        }

        internal SyncSettings ReadSyncSettings()
        {
            return ReadSyncFile<SyncSettings>(SyncSettingsPath, SyncSettingsSerializer);
        }

        internal void SaveSyncSettings(SyncSettings settings)
        {
            WriteAtomically(SyncSettingsPath, SyncSettingsSerializer, settings, "无法保存同步设置。");
        }

        internal SyncCheckpoint ReadSyncCheckpoint(string account)
        {
            var result = ReadSyncFile<SyncCheckpoint>(CheckpointPath(account), SyncCheckpointSerializer);
            if (result == null)
                return new SyncCheckpoint { Device = Guid.NewGuid().ToString("D") };

            Guid id;
            if (!Guid.TryParseExact(result.Device, "D", out id) || id == Guid.Empty ||
                (result.Baseline == null) != (result.Document == null))
                throw new InvalidDataException("本机同步记录无法读取。");
            return result;
        }

        internal void SaveSyncCheckpoint(string account, SyncCheckpoint checkpoint)
        {
            WriteAtomically(CheckpointPath(account), SyncCheckpointSerializer, checkpoint, "无法保存同步进度。");
        }

        private static T ReadSyncFile<T>(string file, DataContractJsonSerializer codec) where T : class
        {
            try
            {
                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(stream, ReaderLimits))
                {
                    var result = (T)codec.ReadObject(reader);
                    if (result == null || reader.MoveToContent() != XmlNodeType.None)
                        throw new InvalidDataException("本机同步记录格式有误。");
                    return result;
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal string CaptureSyncSnapshot(List<TaskItem> items, CategoryColorProfile colors, StatusProfile statuses)
        {
            string sharedStatuses = EncodeSyncPart(StatusesSerializer, statuses);
            if (sharedStatuses == EncodeSyncPart(StatusesSerializer, new StatusProfile()))
                sharedStatuses = "{}";

            return "{\"tasks\":" + EncodeSyncPart(serializer, items) + ",\"colors\":" +
                EncodeSyncPart(CategoryColorsSerializer, colors) + ",\"statuses\":" + sharedStatuses + "}";
        }

        private static string EncodeSyncPart(DataContractJsonSerializer codec, object value)
        {
            using (var stream = new MemoryStream())
            {
                codec.WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        internal static T DecodeSyncPart<T>(DataContractJsonSerializer codec, JavaScriptSerializer json, object value)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json.Serialize(value))))
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(stream, ReaderLimits))
                return (T)codec.ReadObject(reader);
        }

        internal SyncedTasks ParseSyncSnapshot(string snapshot, CategoryColorProfile currentColors)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 160 };
            var root = json.DeserializeObject(snapshot) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("tasks") || !root.ContainsKey("colors") || !root.ContainsKey("statuses"))
                throw new InvalidDataException("同步任务格式无效。");
            var result = new SyncedTasks
            {
                Items = DecodeSyncPart<List<TaskItem>>(serializer, json, root["tasks"]),
                Colors = DecodeSyncPart<CategoryColorProfile>(CategoryColorsSerializer, json, root["colors"]),
                Statuses = DecodeSyncPart<StatusProfile>(StatusesSerializer, json, root["statuses"])
            };
            if (result.Colors == null || result.Statuses == null)
                throw new InvalidDataException("同步分类或状态格式无效。");
            Validate(result.Items);
            if (EnsureTaskIds(result.Items))
                throw new InvalidDataException("同步任务 ID 无效。");

            result.Colors.NormalizeBoard();
            // Older snapshots did not include the board title or background setting.
            result.Colors.BoardTitle = result.Colors.BoardTitle ?? currentColors.BoardTitle;
            result.Colors.SharedTransparency = result.Colors.SharedTransparency ?? currentColors.SharedTransparency;
            if (result.Items.Count > 0 && !result.Colors.Options().Any())
                result.Colors.RestoreWorkCategory();
            foreach (var rootTask in result.Items)
            {
                if (result.Colors.IsRemoved(rootTask))
                {
                    // A concurrent edit can retain a task whose former category was deleted.
                    var category = result.Colors.Resolve(rootTask.Category, rootTask.CategoryId);
                    if (result.Colors.Options().Any(option => option.Id == category.Id))
                    {
                        TaskOrdering.ApplyCategory(rootTask, category);
                        rootTask.CategoryFeedback = -1;
                    }
                }
                foreach (var task in rootTask.SelfAndDescendants())
                    SetMissingCreationDate(task, DateTime.Today);
            }
            return result;
        }

        internal void CommitSync(string account, SyncCheckpoint checkpoint, SyncedTasks merged)
        {
            lock (StorageLock)
            {
                WriteAtomically(SyncPendingPath, SyncTransactionSerializer,
                    new SyncTransaction { Account = account, Checkpoint = checkpoint }, "无法准备保存同步任务。");
                SaveSharedTasks(merged);
                SaveSyncCheckpoint(account, checkpoint);
                File.Delete(SyncPendingPath);
            }
        }

        internal SyncedTasks RecoverPendingSync()
        {
            lock (StorageLock)
            {
                var pending = ReadSyncFile<SyncTransaction>(SyncPendingPath, SyncTransactionSerializer);
                if (pending == null)
                    return null;
                if (pending.Checkpoint == null || String.IsNullOrEmpty(pending.Checkpoint.Baseline))
                    throw new InvalidDataException("待恢复的同步记录无效。");
                var merged = ParseSyncSnapshot(pending.Checkpoint.Baseline, LoadCategoryColors());
                SaveSharedTasks(merged);
                SaveSyncCheckpoint(pending.Account, pending.Checkpoint);
                File.Delete(SyncPendingPath);
                return merged;
            }
        }

        private void FinishInterruptedCommit()
        {
            if (HasPendingSync)
                RecoverPendingSync();
        }

        private void SaveSharedTasks(SyncedTasks merged)
        {
            WriteAtomically(categoryColorsPath, CategoryColorsSerializer, merged.Colors, "无法保存分类设置。");
            WriteAtomically(statusesPath, StatusesSerializer, merged.Statuses, "无法保存状态设置。");
            WriteAtomically(path, serializer, merged.Items, TaskWriteError);
        }
    }
}
