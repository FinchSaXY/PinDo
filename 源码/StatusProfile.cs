using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Media;

namespace DeskCard
{
    [DataContract]
    public sealed class WorkflowStatus
    {
        [DataMember]
        internal string Id { get; private set; }

        [DataMember]
        internal string Name { get; private set; }

        [DataMember]
        internal string Hex { get; private set; }

        [DataMember]
        internal WorkState Kind { get; private set; }

        internal bool IsCustom { get; private set; }
        internal Color Fill { get; private set; }

        internal WorkflowStatus(string id, string name, Color fill, WorkState kind, bool isCustom)
        {
            Id = id;
            Name = name;
            Hex = TaskAppearance.NameColorHex(fill);
            Kind = kind;
            IsCustom = isCustom;
            Fill = fill;
        }
    }

    [DataContract]
    public sealed class StatusProfile
    {
        private const int MaximumNameLength = 12;
        private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;
        private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;
        private static readonly WorkflowStatus[] Defaults =
        {
            BuiltIn("todo", "待开始", WorkState.Todo),
            BuiltIn("doing", "进行中", WorkState.Doing),
            BuiltIn("waiting", "等待", WorkState.Waiting),
            BuiltIn("done", "已完成", WorkState.Done)
        };

        [DataMember(Name = "Statuses")]
        private List<WorkflowStatus> statuses;

        [DataMember(EmitDefaultValue = false)]
        private List<string> RemovedBuiltIns;

        public StatusProfile()
        {
            statuses = new List<WorkflowStatus>(Defaults);
        }

        internal List<WorkflowStatus> Options()
        {
            return new List<WorkflowStatus>(statuses);
        }

        internal WorkflowStatus CompletionFilterStatus
        {
            get { return statuses.FirstOrDefault(status => !status.IsCustom && status.Kind == WorkState.Done) ??
                Defaults.First(status => status.Kind == WorkState.Done); }
        }

        internal WorkflowStatus Resolve(WorkState kind, string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                var selected = statuses.FirstOrDefault(status => IdComparer.Equals(status.Id, id));
                if (selected != null)
                    return selected;
            }

            if (kind == WorkState.Done)
                return CompletionFilterStatus;

            return statuses.FirstOrDefault(status => !status.IsCustom && status.Kind == kind) ??
                new WorkflowStatus(String.Empty, "无状态", TaskAppearance.StateSurface(WorkState.Todo), kind, false);
        }

        internal StatusProfile Copy()
        {
            return new StatusProfile
            {
                statuses = Options(),
                RemovedBuiltIns = RemovedBuiltIns == null ? null : new List<string>(RemovedBuiltIns)
            };
        }

        internal void Update(string id, string name, string hex, WorkState kind)
        {
            int index = statuses.FindIndex(status => IdComparer.Equals(status.Id, id));
            if (index < 0)
                throw new ArgumentException("无法找到要编辑的状态。", "id");

            WorkflowStatus existing = statuses[index];
            if (!existing.IsCustom && existing.Kind != kind)
                throw new InvalidOperationException("内置状态的进度分组固定。");

            statuses[index] = CreateStatus(existing.Id, name, hex, kind, existing.IsCustom);
        }

        internal WorkflowStatus Add(string name, string hex, WorkState kind)
        {
            var status = CreateStatus(Guid.NewGuid().ToString("N"), name, hex, kind, true);
            statuses.Add(status);
            return status;
        }

        internal void Remove(string id)
        {
            int index = statuses.FindIndex(status => IdComparer.Equals(status.Id, id));
            if (index < 0)
                throw new ArgumentException("无法找到要删除的状态。", "id");
            if (!statuses[index].IsCustom)
            {
                if (RemovedBuiltIns == null)
                    RemovedBuiltIns = new List<string>();
                RemovedBuiltIns.Add(statuses[index].Id);
            }

            statuses.RemoveAt(index);
        }

        internal WorkflowStatus DisplayStatus(TaskItem item)
        {
            if (item.Steps.Count == 0)
                return Resolve(item.State, item.StatusId);

            WorkState summary = TaskAppearance.RollupState(item.Steps.Select(step => DisplayStatus(step).Kind));
            return Resolve(summary, null);
        }

        private WorkflowStatus CreateStatus(string id, string name, string hex, WorkState kind, bool isCustom)
        {
            string normalizedName = NormalizeName(name);
            if (normalizedName == null)
                throw new ArgumentException("请输入 1 至 12 个字符的状态名称，避免换行。", "name");

            if (statuses.Any(status => status.Id != id && NameComparer.Equals(status.Name, normalizedName)))
                throw new ArgumentException("这个状态名称已被使用。", "name");

            Color fill;
            if (!TaskAppearance.TryParseNameColor(hex, out fill))
                throw new ArgumentException("状态颜色应为 #RRGGBB 格式。", "hex");
            if (!Enum.IsDefined(typeof(WorkState), kind))
                throw new ArgumentException("请选择有效的进度分组。", "kind");

            return new WorkflowStatus(id, normalizedName, fill, kind, isCustom);
        }

        [OnDeserialized]
        private void NormalizeStatuses(StreamingContext context)
        {
            var valid = new List<WorkflowStatus>();
            var ids = new HashSet<string>(IdComparer);
            if (statuses != null)
            {
                foreach (WorkflowStatus record in statuses)
                {
                    WorkflowStatus normalized = NormalizeStatus(record);
                    if (normalized != null && ids.Add(normalized.Id))
                        valid.Add(normalized);
                }
            }

            var removedIds = new HashSet<string>(RemovedBuiltIns ?? Enumerable.Empty<string>(), IdComparer);
            RemovedBuiltIns = Defaults.Where(preset => removedIds.Contains(preset.Id)).Select(preset => preset.Id).ToList();
            if (RemovedBuiltIns.Count == 0)
                RemovedBuiltIns = null;
            var availableBuiltIns = Defaults.Where(preset => !removedIds.Contains(preset.Id)).ToArray();
            statuses = availableBuiltIns.Select(preset => valid.FirstOrDefault(status => status.Id == preset.Id) ?? preset).ToList();
            if (statuses.Select(status => status.Name).Distinct(NameComparer).Count() < availableBuiltIns.Length)
            {
                // Recover canonical labels while retaining the colors from usable records.
                for (int index = 0; index < availableBuiltIns.Length; index++)
                {
                    WorkflowStatus preset = availableBuiltIns[index];
                    statuses[index] = new WorkflowStatus(preset.Id, preset.Name, statuses[index].Fill, preset.Kind, false);
                }
            }

            var names = new HashSet<string>(statuses.Select(status => status.Name), NameComparer);
            statuses.AddRange(valid.Where(status => status.IsCustom && names.Add(status.Name)));
        }

        private static WorkflowStatus NormalizeStatus(WorkflowStatus record)
        {
            if (record == null)
                return null;

            string name = NormalizeName(record.Name);
            Color fill;
            if (name == null || !TaskAppearance.TryParseNameColor(record.Hex, out fill))
                return null;

            WorkflowStatus preset = Defaults.FirstOrDefault(status => IdComparer.Equals(status.Id, record.Id));
            if (preset != null)
                return new WorkflowStatus(preset.Id, name, fill, preset.Kind, false);

            Guid customId;
            if (!Guid.TryParseExact(record.Id, "N", out customId) || !Enum.IsDefined(typeof(WorkState), record.Kind))
                return null;

            return new WorkflowStatus(customId.ToString("N"), name, fill, record.Kind, true);
        }

        private static string NormalizeName(string value)
        {
            string name = value == null ? "" : value.Trim();
            return name.Length > 0 && name.Length <= MaximumNameLength && !name.Any(char.IsControl) ? name : null;
        }

        private static WorkflowStatus BuiltIn(string id, string name, WorkState kind)
        {
            return new WorkflowStatus(id, name, TaskAppearance.StateSurface(kind), kind, false);
        }
    }
}
