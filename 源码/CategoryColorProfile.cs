using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Media;

namespace DeskCard
{
    [DataContract]
    public sealed class CategoryDefinition
    {
        [DataMember]
        internal string Id { get; private set; }

        [DataMember]
        internal string Name { get; private set; }

        [DataMember(Name = "Hex", EmitDefaultValue = false)]
        internal string ColorOverride { get; private set; }

        internal TaskCategory BaseCategory { get; private set; }
        internal bool IsCustom { get; private set; }
        internal Color Fill { get { return TaskAppearance.NameFill(BaseCategory, ColorOverride); } }
        internal string Hex { get { return ColorOverride ?? TaskAppearance.NameColorHex(Fill); } }

        internal CategoryDefinition(string id, string name, string colorOverride, TaskCategory baseCategory, bool isCustom)
        {
            Id = id;
            Name = name;
            ColorOverride = colorOverride;
            BaseCategory = baseCategory;
            IsCustom = isCustom;
        }
    }

    [DataContract]
    public sealed class CategoryColorProfile
    {
        internal const string DefaultBoardColor = "#D5EFF1";
        private const int MaximumNameLength = 12;
        private static readonly StringComparer Comparison = StringComparer.OrdinalIgnoreCase;
        private static readonly CategoryDefinition[] BuiltIns =
        {
            new CategoryDefinition("personal", "个人", null, TaskCategory.Personal, false),
            new CategoryDefinition("work", "工作", null, TaskCategory.Work, false),
            new CategoryDefinition("research", "科研", null, TaskCategory.Research, false)
        };

        [DataMember(EmitDefaultValue = false)]
        private string Personal { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private string Work { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private string Research { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private string PersonalName { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private string WorkName { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private string ResearchName { get; set; }

        [DataMember(Name = "Categories", EmitDefaultValue = false)]
        private List<CategoryDefinition> customCategories;

        [DataMember(Name = "PinnedCategories", EmitDefaultValue = false)]
        private List<string> pinnedCategories;

        [DataMember(Name = "RemovedCategories", EmitDefaultValue = false)]
        private List<string> removedCategories;

        [DataMember(Name = "CategoryOrder", EmitDefaultValue = false)]
        private List<string> categoryOrder;

        // Shared appearance belongs to the board. Window geometry is still device-local.
        [DataMember(EmitDefaultValue = false)]
        internal string BoardTitle { get; set; }

        [DataMember(Name = "BackgroundTransparency", EmitDefaultValue = false)]
        internal int? SharedTransparency { get; set; }

        [DataMember(EmitDefaultValue = false)]
        internal string BoardColor { get; set; }

        internal void NormalizeBoard()
        {
            string title = (BoardTitle ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
            BoardTitle = title.Length == 0 ? null : title.Substring(0, Math.Min(title.Length, 60));
            if (SharedTransparency.HasValue) SharedTransparency = BackgroundTransparency.Clamp(SharedTransparency.Value);
            BoardColor = NormalizeColor(BoardColor);
        }

        public CategoryColorProfile()
        {
            customCategories = new List<CategoryDefinition>();
        }

        internal CategoryColorProfile Copy()
        {
            return new CategoryColorProfile
            {
                BoardTitle = BoardTitle,
                SharedTransparency = SharedTransparency,
                BoardColor = BoardColor,
                Personal = Personal,
                Work = Work,
                Research = Research,
                PersonalName = PersonalName,
                WorkName = WorkName,
                ResearchName = ResearchName,
                customCategories = new List<CategoryDefinition>(customCategories),
                pinnedCategories = pinnedCategories == null ? null : new List<string>(pinnedCategories),
                removedCategories = removedCategories == null ? null : new List<string>(removedCategories),
                categoryOrder = categoryOrder == null ? null : new List<string>(categoryOrder)
            };
        }

        internal List<string> GetPinnedCategories()
        {
            return pinnedCategories == null ? new List<string>() : new List<string>(pinnedCategories);
        }

        internal void SetPinnedCategories(IEnumerable<string> ids)
        {
            pinnedCategories = NormalizeActiveIds(ids);
        }

        private List<string> NormalizeActiveIds(IEnumerable<string> ids)
        {
            if (ids == null)
                return null;

            var knownIds = ActiveCategories().ToDictionary(definition => definition.Id, definition => definition.Id, Comparison);
            var result = new List<string>();
            var seen = new HashSet<string>(Comparison);
            foreach (string id in ids)
            {
                string canonical;
                if (id != null && knownIds.TryGetValue(id.Trim(), out canonical) && seen.Add(canonical))
                    result.Add(canonical);
            }
            return result.Count == 0 ? null : result;
        }

        internal string GetOverride(TaskCategory category)
        {
            switch (category)
            {
                case TaskCategory.Personal: return Personal;
                case TaskCategory.Work: return Work;
                case TaskCategory.Research: return Research;
                default: return null;
            }
        }

        internal void SetOverride(TaskCategory category, string value)
        {
            SetColorOverride(category, ValidateColor(value));
        }

        private void SetColorOverride(TaskCategory category, string normalized)
        {
            switch (category)
            {
                case TaskCategory.Personal: Personal = normalized; break;
                case TaskCategory.Work: Work = normalized; break;
                case TaskCategory.Research: Research = normalized; break;
                default: throw new ArgumentOutOfRangeException("category");
            }
        }

        internal Color Fill(TaskCategory category)
        {
            return TaskAppearance.NameFill(category, GetOverride(category));
        }

        internal Color NameFill(TaskCategory category, string itemOverride)
        {
            Color color;
            return TaskAppearance.TryParseNameColor(itemOverride, out color) ? color : Fill(category);
        }

        internal List<CategoryDefinition> Options()
        {
            IEnumerable<CategoryDefinition> active = ActiveCategories();
            if (categoryOrder == null)
                return active.ToList();

            var positions = categoryOrder.Select((id, index) => new { id, index }).ToDictionary(entry => entry.id, entry => entry.index);
            return active.OrderBy(definition =>
            {
                int index;
                return positions.TryGetValue(definition.Id, out index) ? index : int.MaxValue;
            }).ToList();
        }

        private IEnumerable<CategoryDefinition> ActiveCategories()
        {
            return BuiltIns.Where(definition => !IsRemovedId(definition.Id)).Select(WithOverrides).Concat(customCategories);
        }

        internal CategoryDefinition Resolve(TaskCategory category, string id)
        {
            if (!string.IsNullOrWhiteSpace(id) && !IsRemovedId(id.Trim()))
            {
                id = id.Trim();
                var builtIn = BuiltIns.FirstOrDefault(definition => Comparison.Equals(definition.Id, id));
                if (builtIn != null)
                    return WithOverrides(builtIn);

                var selected = customCategories.FirstOrDefault(definition => Comparison.Equals(definition.Id, id));
                if (selected != null)
                    return selected;
            }

            var fallback = BuiltInFor(category);
            if (!IsRemovedId(fallback.Id))
                return WithOverrides(fallback);

            var work = BuiltInFor(TaskCategory.Work);
            return !IsRemovedId(work.Id) ? WithOverrides(work) : Options().FirstOrDefault() ?? work;
        }

        internal CategoryDefinition Add(string name, string hex)
        {
            string id = Guid.NewGuid().ToString("N");
            var definition = new CategoryDefinition(id, ValidateName(id, name), ValidateColor(hex), TaskCategory.Work, true);
            customCategories.Add(definition);
            return definition;
        }

        internal void Update(string id, string name, string hex)
        {
            if (IsRemovedId(id))
                throw new ArgumentException("无法找到要编辑的分类。", "id");

            var builtIn = BuiltIns.FirstOrDefault(definition => Comparison.Equals(definition.Id, id));
            if (builtIn != null)
            {
                string normalizedName = ValidateName(builtIn.Id, name);
                string normalizedColor = ValidateColor(hex);
                SetNameOverride(builtIn.BaseCategory, normalizedName == builtIn.Name ? null : normalizedName);
                SetColorOverride(builtIn.BaseCategory, normalizedColor);
                return;
            }

            int index = customCategories.FindIndex(definition => Comparison.Equals(definition.Id, id));
            if (index < 0)
                throw new ArgumentException("无法找到要编辑的分类。", "id");

            string customId = customCategories[index].Id;
            customCategories[index] = new CategoryDefinition(customId, ValidateName(customId, name), ValidateColor(hex), TaskCategory.Work, true);
        }

        internal void RestoreWorkCategory()
        {
            if (removedCategories != null)
                removedCategories.RemoveAll(id => Comparison.Equals(id, "work"));
        }

        internal bool Remove(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return false;

            string requested = id.Trim();
            var category = ActiveCategories().FirstOrDefault(definition => Comparison.Equals(definition.Id, requested));
            if (category == null)
                return false;

            if (removedCategories == null)
                removedCategories = new List<string>();
            removedCategories.Add(category.Id);

            if (category.IsCustom)
                customCategories.Remove(category);
            else
            {
                SetNameOverride(category.BaseCategory, null);
                SetColorOverride(category.BaseCategory, null);
            }

            SetPinnedCategories(pinnedCategories);
            categoryOrder = NormalizeActiveIds(categoryOrder);
            return true;
        }

        internal bool MoveCategory(string id, string targetId, bool after)
        {
            var order = Options().Select(definition => definition.Id).ToList();
            int source = order.FindIndex(value => Comparison.Equals(value, id));
            int target = order.FindIndex(value => Comparison.Equals(value, targetId));
            if (source < 0 || target < 0 || source == target)
                return false;

            int insertion = target + (after ? 1 : 0);
            if (source < insertion)
                insertion--;
            if (source == insertion)
                return false;

            string moved = order[source];
            order.RemoveAt(source);
            order.Insert(insertion, moved);
            categoryOrder = order;
            return true;
        }

        internal bool IsRemoved(TaskItem item)
        {
            return IsRemovedId(RawCategoryId(item));
        }

        internal static string RawCategoryId(TaskItem item)
        {
            return string.IsNullOrWhiteSpace(item.CategoryId) ? BuiltInFor(item.Category).Id : item.CategoryId.Trim();
        }

        private bool IsRemovedId(string id)
        {
            return removedCategories != null && removedCategories.Contains(id, Comparison);
        }

        private static CategoryDefinition BuiltInFor(TaskCategory category)
        {
            return BuiltIns.FirstOrDefault(definition => definition.BaseCategory == category) ?? BuiltIns[1];
        }

        internal Color NameFill(TaskCategory category, string categoryId, string itemOverride)
        {
            Color color;
            return TaskAppearance.TryParseNameColor(itemOverride, out color) ? color : Resolve(category, categoryId).Fill;
        }

        private CategoryDefinition WithOverrides(CategoryDefinition builtIn)
        {
            string name;
            switch (builtIn.BaseCategory)
            {
                case TaskCategory.Personal: name = PersonalName; break;
                case TaskCategory.Work: name = WorkName; break;
                default: name = ResearchName; break;
            }
            return new CategoryDefinition(builtIn.Id, name ?? builtIn.Name, GetOverride(builtIn.BaseCategory), builtIn.BaseCategory, false);
        }

        private void SetNameOverride(TaskCategory category, string name)
        {
            switch (category)
            {
                case TaskCategory.Personal: PersonalName = name; break;
                case TaskCategory.Work: WorkName = name; break;
                case TaskCategory.Research: ResearchName = name; break;
            }
        }

        private string ValidateName(string id, string value)
        {
            string name = NormalizeName(value);
            if (name == null)
                throw new ArgumentException("请输入 1 至 12 个字符的分类名称，避免换行。", "name");
            if (Options().Any(definition => definition.Id != id && Comparison.Equals(definition.Name, name)))
                throw new ArgumentException("这个分类名称已被使用。", "name");
            return name;
        }

        private static string ValidateColor(string value)
        {
            string normalized = NormalizeColor(value);
            if (value != null && normalized == null)
                throw new ArgumentException("分类配色应为 #RRGGBB 格式。", "value");
            return normalized;
        }

        [OnDeserialized]
        private void NormalizeOverrides(StreamingContext context)
        {
            Personal = NormalizeColor(Personal);
            Work = NormalizeColor(Work);
            Research = NormalizeColor(Research);
            PersonalName = NormalizeName(PersonalName);
            WorkName = NormalizeName(WorkName);
            ResearchName = NormalizeName(ResearchName);

            if (removedCategories != null)
            {
                removedCategories = removedCategories.Select(NormalizeRemovedId).Where(id => id != null).Distinct(Comparison).ToList();
                if (removedCategories.Count == 0)
                    removedCategories = null;
            }

            var activeBuiltIns = BuiltIns.Where(definition => !IsRemovedId(definition.Id)).ToList();
            var names = new HashSet<string>(activeBuiltIns.Select(definition => WithOverrides(definition).Name), Comparison);
            if (names.Count < activeBuiltIns.Count)
            {
                PersonalName = WorkName = ResearchName = null;
                names = new HashSet<string>(activeBuiltIns.Select(definition => definition.Name), Comparison);
            }

            var stored = customCategories;
            customCategories = new List<CategoryDefinition>();

            var ids = new HashSet<string>(Comparison);
            foreach (CategoryDefinition entry in stored ?? Enumerable.Empty<CategoryDefinition>())
            {
                Guid id;
                if (entry == null || !Guid.TryParseExact(entry.Id, "N", out id))
                    continue;

                string name = NormalizeName(entry.Name);
                string normalizedId = id.ToString("N");
                if (name != null && !IsRemovedId(normalizedId) && !ids.Contains(normalizedId) && names.Add(name))
                {
                    ids.Add(normalizedId);
                    customCategories.Add(new CategoryDefinition(normalizedId, name, NormalizeColor(entry.ColorOverride), TaskCategory.Work, true));
                }
            }
            SetPinnedCategories(pinnedCategories);
            categoryOrder = NormalizeActiveIds(categoryOrder);
        }

        private static string NormalizeRemovedId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string id = value.Trim();
            var builtIn = BuiltIns.FirstOrDefault(definition => Comparison.Equals(definition.Id, id));
            if (builtIn != null)
                return builtIn.Id;

            Guid customId;
            return Guid.TryParseExact(id, "N", out customId) ? customId.ToString("N") : null;
        }

        private static string NormalizeName(string value)
        {
            string name = value == null ? "" : value.Trim();
            return name.Length > 0 && name.Length <= MaximumNameLength && !name.Any(char.IsControl) ? name : null;
        }

        private static string NormalizeColor(string value)
        {
            Color color;
            return TaskAppearance.TryParseNameColor(value, out color) ? TaskAppearance.NameColorHex(color) : null;
        }
    }
}
