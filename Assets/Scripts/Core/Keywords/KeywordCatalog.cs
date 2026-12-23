using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 只读词条精确目录：首批沉淀 15 个核心基础词条，完整覆盖五大分类（Attack/Defense/Control/Support/Special）。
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

        /// <summary>创建默认只读词条目录（15 个核心基础词条，覆盖五大分类）。</summary>
        public static KeywordCatalog CreateDefault()
        {
            var definitions = new[]
            {
                // ---- 1. 攻击类（Attack, 6） ----
                new KeywordDefinition(
                    id: "kw_dmg_up",
                    displayName: "伤害提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "提升行动造成的最终伤害比例；多层效果可叠加计算。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_flat_dmg_up",
                    displayName: "固伤提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "攻击命中时额外附加固定数值伤害，不受常规防御比例衰减。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_ignore_def",
                    displayName: "无视防御",
                    category: KeywordCategory.Attack,
                    shortDescription: "本次攻击结算时忽略目标部分或全部防御力（有效防御最低为 0）。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_crit_dmg_up",
                    displayName: "暴伤提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "触发暴击时进一步提高额外伤害倍率；可与[暴击之力]协同生效。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_crit_power" }),

                new KeywordDefinition(
                    id: "kw_multi_hit",
                    displayName: "连击",
                    category: KeywordCategory.Attack,
                    shortDescription: "单次行动中连续发动多次攻击，每次命中独立进行伤害结算。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_aoe_attack",
                    displayName: "群攻",
                    category: KeywordCategory.Attack,
                    shortDescription: "攻击同时波及同排或指定范围内的多名敌方目标，按九宫格前排(1/2/3)、中排(4/5/6)、后排(7/8/9)规则判定。",
                    isStackable: false),

                // ---- 2. 防御类（Defense, 4） ----
                new KeywordDefinition(
                    id: "kw_dmg_reduce",
                    displayName: "受伤降低",
                    category: KeywordCategory.Defense,
                    shortDescription: "按比例或固定值减免即将承受的攻击伤害，最低减免至 0。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_spirit_shield",
                    displayName: "灵盾",
                    category: KeywordCategory.Defense,
                    shortDescription: "获得可吸收伤害的临时护盾值，受击时优先消耗护盾而非生命值。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_block",
                    displayName: "格挡",
                    category: KeywordCategory.Defense,
                    shortDescription: "触发格挡时大幅降低本次直击伤害，高防御前排单位可借此稳固阵线。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_revive",
                    displayName: "死亡复生",
                    category: KeywordCategory.Defense,
                    shortDescription: "生命值首次降至 0 时触发复生并恢复一定生命值，继续留在当前槽位作战。",
                    isStackable: false),

                // ---- 3. 限制类（Control, 2） ----
                new KeywordDefinition(
                    id: "kw_armor_break",
                    displayName: "崩甲",
                    category: KeywordCategory.Control,
                    shortDescription: "降低目标防御力，使其后续承受更高直击伤害；可与[无视防御]叠加压制重甲目标。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_ignore_def" }),

                new KeywordDefinition(
                    id: "kw_dispel",
                    displayName: "强化消除",
                    category: KeywordCategory.Control,
                    shortDescription: "清除目标身上已生效的增益状态或临时护盾效果。",
                    isStackable: false),

                // ---- 4. 辅助类（Support, 2） ----
                new KeywordDefinition(
                    id: "kw_crit_power",
                    displayName: "暴击之力",
                    category: KeywordCategory.Support,
                    shortDescription: "提升自身或友军的暴击触发几率，放大输出位爆发上限。",
                    isStackable: true),

                new KeywordDefinition(
                    id: "kw_pierce_power",
                    displayName: "破击之力",
                    category: KeywordCategory.Support,
                    shortDescription: "提升穿透敌方[格挡]与高额防御的能力，适合对抗前排重盾阵容。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_block" }),

                // ---- 5. 特殊类（Special, 1） ----
                new KeywordDefinition(
                    id: "kw_star_resonance",
                    displayName: "星阵共鸣",
                    category: KeywordCategory.Special,
                    shortDescription: "依据九宫格前排(1/2/3)、中排(4/5/6)、后排(7/8/9)与相邻站位触发的阵型联动特性。",
                    isStackable: false)
            };

            return new KeywordCatalog(definitions);
        }
    }
}
