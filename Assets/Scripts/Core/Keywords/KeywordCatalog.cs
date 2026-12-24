using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 只读词条精确目录：聚焦核心基础数值词条（伤害提升 / 伤害降低 / 受伤提升 / 受伤降低 / 暴伤提升）。
    /// </summary>
    public sealed class KeywordCatalog
    {
        private static readonly KeywordCatalog DefaultInstance = CreateDefault();

        private readonly IReadOnlyList<KeywordDefinition> _definitions;
        private readonly Dictionary<string, KeywordDefinition> _byId;
        private readonly Dictionary<string, KeywordDefinition> _byDisplayName;

        /// <summary>默认只读词条目录单例。</summary>
        public static KeywordCatalog Default => DefaultInstance;

        /// <summary>目录中全部词条定义（只读）。</summary>
        public IReadOnlyList<KeywordDefinition> All => _definitions;

        /// <summary>词条总数。</summary>
        public int Count => _definitions.Count;

        public KeywordCatalog(IReadOnlyList<KeywordDefinition> definitions)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            var list = new List<KeywordDefinition>(definitions.Count);
            var byId = new Dictionary<string, KeywordDefinition>(definitions.Count, StringComparer.Ordinal);
            var byName = new Dictionary<string, KeywordDefinition>(definitions.Count, StringComparer.Ordinal);

            for (int i = 0; i < definitions.Count; i++)
            {
                KeywordDefinition def = definitions[i];
                if (def == null)
                {
                    throw new ArgumentException("KeywordCatalog cannot contain null KeywordDefinition.", nameof(definitions));
                }

                if (byId.ContainsKey(def.Id))
                {
                    throw new ArgumentException($"Duplicate keyword Id '{def.Id}'.", nameof(definitions));
                }

                if (byName.ContainsKey(def.DisplayName))
                {
                    throw new ArgumentException($"Duplicate keyword DisplayName '{def.DisplayName}'.", nameof(definitions));
                }

                list.Add(def);
                byId.Add(def.Id, def);
                byName.Add(def.DisplayName, def);
            }

            _definitions = Array.AsReadOnly(list.ToArray());
            _byId = byId;
            _byDisplayName = byName;
        }

        /// <summary>按唯一 Id 查询词条定义。</summary>
        public bool TryGetById(string id, out KeywordDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                definition = null;
                return false;
            }

            return _byId.TryGetValue(id.Trim(), out definition);
        }

        /// <summary>按中文精确显示名查询词条定义。</summary>
        public bool TryGetByDisplayName(string displayName, out KeywordDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                definition = null;
                return false;
            }

            return _byDisplayName.TryGetValue(displayName.Trim(), out definition);
        }

        /// <summary>按分类筛选词条定义（保持注册顺序）。</summary>
        public IReadOnlyList<KeywordDefinition> GetByCategory(KeywordCategory category)
        {
            if (!Enum.IsDefined(typeof(KeywordCategory), category))
            {
                throw new ArgumentOutOfRangeException(nameof(category), category, "Invalid KeywordCategory.");
            }

            var matched = new List<KeywordDefinition>();
            for (int i = 0; i < _definitions.Count; i++)
            {
                if (_definitions[i].Category == category)
                {
                    matched.Add(_definitions[i]);
                }
            }

            return matched.Count == 0 ? Array.Empty<KeywordDefinition>() : Array.AsReadOnly(matched.ToArray());
        }

        /// <summary>格式化词条五大分类中文标签。</summary>
        public static string FormatCategoryName(KeywordCategory category)
        {
            switch (category)
            {
                case KeywordCategory.Attack:
                    return "攻击";
                case KeywordCategory.Defense:
                    return "防御";
                case KeywordCategory.Control:
                    return "限制";
                case KeywordCategory.Support:
                    return "辅助";
                case KeywordCategory.Special:
                    return "特殊";
                default:
                    return category.ToString();
            }
        }

        /// <summary>创建默认只读词条目录（5 项核心基础数值词条）。</summary>
        public static KeywordCatalog CreateDefault()
        {
            var definitions = new[]
            {
                new KeywordDefinition(
                    id: "kw_dmg_up",
                    displayName: "伤害提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "造成的伤害提高对应百分比（如 伤害提升-80 代表造成的伤害提升 80%）。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_dmg_down",
                    displayName: "伤害降低",
                    category: KeywordCategory.Control,
                    shortDescription: "造成的伤害降低对应百分比（如 伤害降低-30 代表造成的伤害降低 30%）。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_dmg_taken_up",
                    displayName: "受伤提升",
                    category: KeywordCategory.Control,
                    shortDescription: "受到的伤害提高对应百分比（如 受伤提升-80 代表受到的伤害提升 80%）。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_dmg_taken_down",
                    displayName: "受伤降低",
                    category: KeywordCategory.Defense,
                    shortDescription: "受到的伤害降低对应百分比（如 受伤降低-30 代表受到的伤害降低 30%）。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_crit_dmg_up",
                    displayName: "暴伤提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "触发暴击时的伤害倍率直接叠加对应百分比（基础暴击倍率为 200%，如 暴伤提升-50 代表暴击倍率提升至 250%）。",
                    isStackable: true)
            };

            return new KeywordCatalog(definitions);
        }
    }
}
