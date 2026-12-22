using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace DeskCard
{
    public enum Priority
    {
        Normal,
        Medium,
        Urgent
    }

    public enum WorkState
    {
        Todo,
        Doing,
        Done,
        Waiting
    }

    public enum TaskCategory
    {
        Personal,
        Work,
        Research
    }

    [DataContract]
    public sealed class TaskItem : IExtensibleDataObject
    {
        public TaskItem()
        {
            Id = Guid.NewGuid().ToString("D");
            Steps = new List<TaskItem>();
            Expanded = true;
            Category = TaskCategory.Work;
        }

        [DataMember(IsRequired = true)]
        public string Title { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string Id { get; internal set; }

        public ExtensionDataObject ExtensionData { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string NameColor { get; set; }

        [DataMember]
        public Priority Priority { get; set; }

        [DataMember]
        public WorkState State { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string StatusId { get; set; }

        [DataMember]
        public TaskCategory Category { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string CategoryId { get; set; }

        // 0 is an older task, -1 is automatic, positive values mark a user's
        // category choice in UTC milliseconds. Only roots contribute feedback.
        [DataMember(EmitDefaultValue = false)]
        public long CategoryFeedback { get; set; }

        [DataMember]
        public DateTime? DueDate { get; set; }

        // Keep date-only serialization compatible with existing boards and Android.
        [DataMember(EmitDefaultValue = false)]
        public string DueTime { get; set; }

        // Missing on older boards. A date by itself never opts a task into reminders.
        [DataMember(EmitDefaultValue = false)]
        public bool ReminderEnabled { get; set; }

        // DueTime stays the actual event time. Older reminders run at that time.
        [DataMember(EmitDefaultValue = false)]
        public int ReminderLeadMinutes { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string ContactName { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string Location { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string SourceText { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public DateTime? CreatedDate { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public DateTime? CompletedDate { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string CompletionNote { get; set; }

        [DataMember(EmitDefaultValue = false)]
        internal List<DailyReview> Reviews { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public List<TaskNoteImage> CompletionImages { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public int? ManualOrder { get; set; }

        [DataMember]
        public List<TaskItem> Steps { get; set; }

        [DataMember]
        public bool Expanded { get; set; }

        internal IEnumerable<TaskItem> SelfAndDescendants()
        {
            yield return this;
            foreach (TaskItem child in Steps)
                foreach (TaskItem descendant in child.SelfAndDescendants())
                    yield return descendant;
        }

        [OnDeserializing]
        private void InitializeDefaults(StreamingContext context)
        {
            Steps = new List<TaskItem>();
            Expanded = true;
            Category = TaskCategory.Work;
        }
    }

    public sealed partial class TaskStore
    {
        private const uint ReplaceExisting = 0x1;
        private const string TaskWriteError = "无法更新任务文件。";
        private static readonly object StorageLock = new object();
        private static readonly DataContractJsonSerializer CategoryColorsSerializer =
            new DataContractJsonSerializer(typeof(CategoryColorProfile));
        private static readonly DataContractJsonSerializer StatusesSerializer =
            new DataContractJsonSerializer(typeof(StatusProfile));
        private static readonly DataContractJsonSerializer WindowLayoutSerializer =
            new DataContractJsonSerializer(typeof(WindowLayout));
        private static readonly XmlDictionaryReaderQuotas ReaderLimits = new XmlDictionaryReaderQuotas
        {
            MaxStringContentLength = int.MaxValue,
            MaxArrayLength = int.MaxValue
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string sourcePath, string destinationPath, uint flags);

        private readonly string path;
        private readonly string categoryColorsPath;
        private readonly string statusesPath;
        private readonly string windowLayoutPath;
        private readonly DataContractJsonSerializer serializer =
            new DataContractJsonSerializer(typeof(List<TaskItem>), new DataContractJsonSerializerSettings
            {
                DateTimeFormat = new DateTimeFormat("yyyy-MM-dd", CultureInfo.InvariantCulture)
            });

        public TaskStore(string path) : this(path, null) { }

        internal TaskStore(string path, string localSyncDirectory)
        {
            this.path = Path.GetFullPath(path);
            syncDirectory = localSyncDirectory ?? LocalSyncDirectory(this.path);
            categoryColorsPath = Path.ChangeExtension(this.path, ".colors.json");
            statusesPath = Path.ChangeExtension(this.path, ".statuses.json");
            windowLayoutPath = Path.ChangeExtension(this.path, ".window.json");
        }

        public List<TaskItem> Load()
        {
            lock (StorageLock)
            {
                if (HasPendingSync)
                    RecoverPendingSync();
                bool stored;
                string version;
                var items = ReadTasks(out stored, out version);
                AcceptTaskVersion(version);
                if (!stored)
                {
                    var last = LastSyncedData();
                    if (last != null) items = last.Items;
                }
                var categories = LoadCategoryColors();
                bool changed = items.RemoveAll(categories.IsRemoved) > 0;
                DateTime today = DateTime.Today;
                foreach (var root in items)
                    foreach (var item in root.SelfAndDescendants())
                        changed |= SetMissingCreationDate(item, today);
                bool idsChanged = EnsureTaskIds(items);
                if (stored && (changed || idsChanged))
                {
                    // A new task ID is stable only once it has been stored.
                    try { WriteAtomically(path, serializer, items, TaskWriteError); }
                    catch (IOException) { if (idsChanged) throw; }
                    catch (UnauthorizedAccessException) { if (idsChanged) throw; }
                }
                return items;
            }
        }

        private static bool EnsureTaskIds(IEnumerable<TaskItem> roots)
        {
            bool changed = false;
            var usedIds = new HashSet<Guid>();
            foreach (TaskItem root in roots)
            {
                foreach (TaskItem task in root.SelfAndDescendants())
                {
                    Guid id;
                    if (!Guid.TryParseExact(task.Id, "D", out id) || id == Guid.Empty || !usedIds.Add(id))
                    {
                        do { id = Guid.NewGuid(); }
                        while (!usedIds.Add(id));
                    }

                    string canonical = id.ToString("D");
                    if (task.Id != canonical)
                    {
                        task.Id = canonical;
                        changed = true;
                    }
                }
            }
            return changed;
        }

        private static bool SetMissingCreationDate(TaskItem item, DateTime today)
        {
            if (!item.DueDate.HasValue || item.CreatedDate.HasValue)
                return false;

            item.CreatedDate = today;
            return true;
        }

        private List<TaskItem> ReadTasks(out bool stored)
        {
            string version;
            var result = ReadTasks(out stored, out version);
            // A headless daily update has no preceding Load. A validation read
            // must never advance the version of an already open board.
            if (!taskVersionKnown) AcceptTaskVersion(version);
            return result;
        }

        private List<TaskItem> ReadTasks(out bool stored, out string version)
        {
            version = null;
            stored = true;
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = OpenTaskReader(stream, out version))
                {
                    if (reader.MoveToContent() != XmlNodeType.Element || reader.GetAttribute("type") != "array")
                        throw new InvalidDataException("任务文件应包含任务列表。");

                    var items = (List<TaskItem>)serializer.ReadObject(reader);
                    if (reader.MoveToContent() != XmlNodeType.None)
                        throw new InvalidDataException("任务列表后有多余内容。");

                    Validate(items);
                    return items;
                }
            }
            catch (FileNotFoundException)
            {
                stored = false;
                return CreateInitialTasks();
            }
            catch (DirectoryNotFoundException)
            {
                stored = false;
                return CreateInitialTasks();
            }
            catch (SerializationException ex)
            {
                throw new InvalidDataException("任务文件格式有误，无法读取。", ex);
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException("任务文件格式有误，无法读取。", ex);
            }
        }

        public void Save(List<TaskItem> items)
        {
            lock (StorageLock)
            {
                FinishInterruptedCommit();
                Validate(items);
                EnsureTaskIds(items);
                WriteAtomically(path, serializer, items, TaskWriteError);
            }
        }

        internal CategoryColorProfile LoadCategoryColors()
        {
            var profile = ReadProfile<CategoryColorProfile>(categoryColorsPath, CategoryColorsSerializer)
                ?? LastSyncedProfile(data => data.Colors) ?? new CategoryColorProfile();
            // Migrate pre-0.4 preferences in memory, so the first sync sees the
            // existing title and transparency even if the user doesn't edit them.
            var layout = LoadWindowLayout();
            if (layout != null)
            {
                // Old boards used the mint frame. Keep a completely new client
                // empty so it can receive another computer's palette on first sync.
                if (profile.BoardColor == null && profile.BoardTitle == null && !profile.SharedTransparency.HasValue &&
                    (!String.IsNullOrWhiteSpace(layout.BoardTitle) || layout.BackgroundTransparency.HasValue))
                    profile.BoardColor = CategoryColorProfile.DefaultBoardColor;
                profile.BoardTitle = profile.BoardTitle ?? layout.BoardTitle;
                profile.SharedTransparency = profile.SharedTransparency ?? layout.BackgroundTransparency;
            }
            profile.NormalizeBoard();
            return profile;
        }

        internal void SaveCategoryColors(CategoryColorProfile profile)
        {
            if (profile == null)
                throw new ArgumentNullException("profile");

            lock (StorageLock)
            {
                FinishInterruptedCommit();
                WriteAtomically(categoryColorsPath, CategoryColorsSerializer, profile, "无法保存分类设置。");
            }
        }

        internal StatusProfile LoadStatuses()
        {
            return ReadProfile<StatusProfile>(statusesPath, StatusesSerializer)
                ?? LastSyncedProfile(data => data.Statuses) ?? new StatusProfile();
        }

        internal void SaveStatuses(StatusProfile profile)
        {
            if (profile == null)
                throw new ArgumentNullException("profile");

            lock (StorageLock)
            {
                FinishInterruptedCommit();
                WriteAtomically(statusesPath, StatusesSerializer, profile, "无法保存状态设置。");
            }
        }

        internal WindowLayout LoadWindowLayout()
        {
            var layout = ReadProfile<WindowLayout>(windowLayoutPath, WindowLayoutSerializer);
            return layout != null && layout.IsValid ? layout : null;
        }

        internal void SaveWindowLayout(WindowLayout layout)
        {
            if (layout == null)
                throw new ArgumentNullException("layout");
            if (!layout.IsValid)
                throw new ArgumentException("窗口位置或尺寸无效。", "layout");

            lock (StorageLock)
            {
                WriteAtomically(windowLayoutPath, WindowLayoutSerializer, layout, "无法保存卡片位置和大小。");
            }
        }

        private static T ReadProfile<T>(string source, DataContractJsonSerializer serializer) where T : class
        {
            try
            {
                lock (StorageLock)
                using (var stream = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(stream, ReaderLimits))
                {
                    if (reader.MoveToContent() == XmlNodeType.Element && reader.GetAttribute("type") == "object")
                    {
                        var profile = (T)serializer.ReadObject(reader);
                        if (profile != null && reader.MoveToContent() == XmlNodeType.None)
                            return profile;
                    }
                }
            }
            // Optional sidecars may be missing or unreadable.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            catch (XmlException) { }

            return null;
        }

        private void WriteAtomically(string destination, DataContractJsonSerializer serializer, object value, string errorMessage)
        {
            string directory = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(directory);
            string temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            var stream = File.Open(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

            try
            {
                string version = null;
                using (stream)
                {
                    serializer.WriteObject(stream, value);
                    stream.Flush(true);
                    if (destination == path) version = TaskDigest(stream);
                }

                // Check before the cloud journal becomes authoritative as well
                // as immediately before replacing the actual task file.
                if (destination == path || destination == SyncPendingPath) CheckTaskVersion();
                if (!MoveFileEx(temporaryPath, destination, ReplaceExisting))
                {
                    var error = new Win32Exception();
                    throw new IOException(errorMessage + error.Message, error);
                }
                if (destination == path) AcceptTaskVersion(version);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }

        private static void Validate(List<TaskItem> items)
        {
            if (items == null)
                throw new InvalidDataException("任务列表为空。");

            var visited = new HashSet<TaskItem>();
            foreach (TaskItem item in items)
                ValidateItem(item, visited);
        }

        private static void ValidateItem(TaskItem item, HashSet<TaskItem> visited)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Title))
                throw new InvalidDataException("任务缺少名称。");

            if (!Enum.IsDefined(typeof(Priority), item.Priority) || !Enum.IsDefined(typeof(WorkState), item.State))
                throw new InvalidDataException("任务的优先级或状态无效。");

            if (!Enum.IsDefined(typeof(TaskCategory), item.Category))
                throw new InvalidDataException("任务的分类无效。");

            if (item.Steps == null)
                throw new InvalidDataException("子任务列表无效。");

            if (!visited.Add(item))
                throw new InvalidDataException("同一个任务不能在列表中出现多次。");

            foreach (TaskItem child in item.Steps)
                ValidateItem(child, visited);
        }

        private static List<TaskItem> CreateInitialTasks()
        {
            return new List<TaskItem>();
        }
    }
}
