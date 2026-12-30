using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 只读词条精确目录：覆盖核心伤害乘区、常驻/单次暴击格挡破击效果、属性与护盾、回合概念与四大职业被动。
    /// </summary>
    public sealed class KeywordCatalog
    {
        private sealed class InjectedDefaultHolder
        {
            public KeywordCatalog Catalog;
        }

        private static readonly object DefaultLock = new object();
        private static readonly KeywordCatalog DefaultInstance = CreateDefault();
        private static readonly InjectedDefaultHolder Injection = new InjectedDefaultHolder();

        private readonly IReadOnlyList<KeywordDefinition> _definitions;
        private readonly Dictionary<string, KeywordDefinition> _byId;
        private readonly Dictionary<string, KeywordDefinition> _byDisplayName;

        /// <summary>默认只读词条目录单例（优先返回已注入的外部 JSON 目录，否则回退内置默认目录）。</summary>
        public static KeywordCatalog Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return Injection.Catalog ?? DefaultInstance;
                }
            }
        }

        /// <summary>是否存在外部注入的默认词条目录。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return Injection.Catalog != null;
                }
            }
        }

        /// <summary>注入外部词条目录（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(KeywordCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            lock (DefaultLock)
            {
                Injection.Catalog = catalog;
            }
        }

        /// <summary>清除外部注入默认目录，回退内置默认目录（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                Injection.Catalog = null;
            }
        }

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

        /// <summary>创建默认只读词条目录（共 70 项，含 T44 新增【燃烧】、T58 新增【速度提升】与 T59 新增【速度降低】）。</summary>
        public static KeywordCatalog CreateDefault()
        {
            var definitions = new[]
            {
                // ---- 核心伤害乘区（4 项） ----
                new KeywordDefinition(
                    id: "kw_dmg_up",
                    displayName: "伤害提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "造成的伤害提高对应百分比（如 【伤害提升-80】 代表造成的伤害提升 80%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "造成的伤害提升 {0}%"),

                new KeywordDefinition(
                    id: "kw_dmg_down",
                    displayName: "伤害降低",
                    category: KeywordCategory.Control,
                    shortDescription: "造成的伤害降低对应百分比（如 【伤害降低-30】 代表造成的伤害降低 30%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "造成的伤害降低 {0}%"),

                new KeywordDefinition(
                    id: "kw_dmg_taken_up",
                    displayName: "受伤提升",
                    category: KeywordCategory.Control,
                    shortDescription: "受到的伤害提高对应百分比（如 【受伤提升-80】 代表受到的伤害提升 80%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "受到的伤害提升 {0}%"),

                new KeywordDefinition(
                    id: "kw_dmg_taken_down",
                    displayName: "受伤降低",
                    category: KeywordCategory.Defense,
                    shortDescription: "受到的伤害降低对应百分比（如 【受伤降低-30】 代表受到的伤害降低 30%，最高叠加至 60%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "受到的伤害降低 {0}%"),

                // ---- 常驻/持续战斗效果（8 项） ----
                new KeywordDefinition(
                    id: "kw_crit_dmg_up",
                    displayName: "暴伤提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "触发暴击时的伤害倍率直接叠加对应百分比（基础暴击倍率为 200%，如 【暴伤提升-50】 代表暴击倍率提升至 250%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "暴击伤害倍率提升 {0}%（基础暴击倍率为 200%）"),

                new KeywordDefinition(
                    id: "kw_crit_dmg_down",
                    displayName: "暴伤降低",
                    category: KeywordCategory.Control,
                    shortDescription: "触发暴击时的伤害倍率直接扣除对应百分比（基础暴击倍率为 200%，如 【暴伤降低-50】 代表暴击倍率降至 150%，最低不低于 0%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "暴击伤害倍率降低 {0}%（基础暴击倍率为 200%，最低不低于 0%）"),

                new KeywordDefinition(
                    id: "kw_block_up",
                    displayName: "格挡强化",
                    category: KeywordCategory.Defense,
                    shortDescription: "常驻提高自身格挡率对应百分比（如 【格挡强化-30】 代表格挡率提升 30%，格挡命中时受击伤害 ×50%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "格挡率提升 {0}%（格挡命中时受击伤害 ×50%）"),

                new KeywordDefinition(
                    id: "kw_block_down",
                    displayName: "格挡削弱",
                    category: KeywordCategory.Control,
                    shortDescription: "常驻降低自身格挡率对应百分比（如 【格挡削弱-30】 代表格挡率降低 30%，最低降至 0%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "格挡率降低 {0}%（最低降至 0%）"),

                new KeywordDefinition(
                    id: "kw_crit_rate_up",
                    displayName: "暴击提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "常驻提高自身暴击率对应百分比（如 【暴击提升-30】 代表暴击率提升 30%，实际暴击率 = Max(0, 暴击率 - 目标防暴率)）。",
                    isStackable: true,
                    valueDescriptionTemplate: "暴击率提升 {0}%"),

                new KeywordDefinition(
                    id: "kw_crit_rate_down",
                    displayName: "暴击降低",
                    category: KeywordCategory.Control,
                    shortDescription: "常驻降低自身暴击率对应百分比（如 【暴击降低-30】 代表暴击率降低 30%，实际暴击率最低降至 0%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "暴击率降低 {0}%（最低降至 0%）"),

                new KeywordDefinition(
                    id: "kw_pierce_rate_up",
                    displayName: "破击提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "常驻提高自身破击率对应百分比（如 【破击提升-30】 代表破击率提升 30%，破击命中时伤害 ×110% 且额外 +1 星频）。",
                    isStackable: true,
                    valueDescriptionTemplate: "破击率提升 {0}%（破击命中时伤害 ×110% 且额外 +1 星频）"),

                new KeywordDefinition(
                    id: "kw_pierce_rate_down",
                    displayName: "破击降低",
                    category: KeywordCategory.Control,
                    shortDescription: "常驻降低自身破击率对应百分比（如 【破击降低-30】 代表破击率降低 30%，最低降至 0%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "破击率降低 {0}%（最低降至 0%）"),

                // ---- 单次战斗效果（4 项：出手前注入判定，本次出手结束后自动移除） ----
                new KeywordDefinition(
                    id: "kw_crit_charge",
                    displayName: "暴击蓄力",
                    category: KeywordCategory.Attack,
                    shortDescription: "单次效果：下次出手前临时提高暴击率对应百分比，本次出手结束后自动移除（如 【暴击蓄力-100】 代表本次出手暴击率提升 100%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "下次出手暴击率提升 {0}%（单次效果，出手后移除）"),

                new KeywordDefinition(
                    id: "kw_crit_fatigue",
                    displayName: "暴击乏力",
                    category: KeywordCategory.Control,
                    shortDescription: "单次效果：下次出手前临时降低暴击率对应百分比，本次出手结束后自动移除（如 【暴击乏力-100】 代表本次出手暴击率降低 100%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "下次出手暴击率降低 {0}%（单次效果，出手后移除）"),

                new KeywordDefinition(
                    id: "kw_pierce_charge",
                    displayName: "破击蓄力",
                    category: KeywordCategory.Attack,
                    shortDescription: "单次效果：下次出手前临时提高破击率对应百分比，本次出手结束后自动移除（如 【破击蓄力-100】 代表本次出手破击率提升 100%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "下次出手破击率提升 {0}%（单次效果，出手后移除）"),

                new KeywordDefinition(
                    id: "kw_pierce_fatigue",
                    displayName: "破击乏力",
                    category: KeywordCategory.Control,
                    shortDescription: "单次效果：下次出手前临时降低破击率对应百分比，本次出手结束后自动移除（如 【破击乏力-100】 代表本次出手破击率降低 100%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "下次出手破击率降低 {0}%（单次效果，出手后移除）"),

                new KeywordDefinition(
                    id: "kw_battle_surge",
                    displayName: "战役激增",
                    category: KeywordCategory.Attack,
                    shortDescription: "单次效果：本次攻击结算时攻击力倍率增加对应百分比，本次出手结束后自动移除（如 【战役激增-25】 代表本次攻击力倍率增加 25%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "本次攻击结算时攻击力倍率增加 {0}%（单次效果，出手后移除）"),

                // ---- 属性与护盾效果（6 项） ----
                new KeywordDefinition(
                    id: "kw_atk_up",
                    displayName: "攻击提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "提高攻击力对应数值（如 【攻击提升-8】 代表攻击力提升 8 点）。",
                    isStackable: true,
                    valueDescriptionTemplate: "攻击力提升 {0} 点"),

                new KeywordDefinition(
                    id: "kw_atk_down",
                    displayName: "攻击降低",
                    category: KeywordCategory.Control,
                    shortDescription: "降低攻击力对应数值（如 【攻击降低-8】 代表攻击力降低 8 点，最低降至 0）。",
                    isStackable: true,
                    valueDescriptionTemplate: "攻击力降低 {0} 点"),

                new KeywordDefinition(
                    id: "kw_def_up",
                    displayName: "防御提升",
                    category: KeywordCategory.Defense,
                    shortDescription: "提高防御力对应数值（如 【防御提升-6】 代表防御力提升 6 点）。",
                    isStackable: true,
                    valueDescriptionTemplate: "防御力提升 {0} 点"),

                new KeywordDefinition(
                    id: "kw_def_down",
                    displayName: "防御降低",
                    category: KeywordCategory.Control,
                    shortDescription: "降低防御力对应数值（如 【防御降低-6】 代表防御力降低 6 点，最低降至 0）。",
                    isStackable: true,
                    valueDescriptionTemplate: "防御力降低 {0} 点"),

                new KeywordDefinition(
                    id: "kw_spd_up",
                    displayName: "速度提升",
                    category: KeywordCategory.Support,
                    shortDescription: "仅在战斗开始时生效，提高速度对应数值并参与先手计算，战斗进行中不可动态获得（如 【速度提升-4】 代表速度提升 4 点）。",
                    isStackable: true,
                    valueDescriptionTemplate: "速度提升 {0} 点"),

                new KeywordDefinition(
                    id: "kw_spd_down",
                    displayName: "速度降低",
                    category: KeywordCategory.Control,
                    shortDescription: "仅在战斗开始时生效，降低速度对应数值并参与先手计算，战斗进行中不可动态获得（如 【速度降低-4】 代表速度降低 4 点，最低降至 0）。",
                    isStackable: true,
                    valueDescriptionTemplate: "速度降低 {0} 点"),

                new KeywordDefinition(
                    id: "kw_shield",
                    displayName: "护盾",
                    category: KeywordCategory.Defense,
                    shortDescription: "获得可吸收等量伤害的星御值（如 【护盾-400】 代表获得 400 点星御）。",
                    isStackable: true,
                    valueDescriptionTemplate: "获得 {0} 点星御"),

                new KeywordDefinition(
                    id: "kw_spirit_shield",
                    displayName: "灵盾",
                    category: KeywordCategory.Defense,
                    shortDescription: "获得按自身最大生命值百分比计算的星御（如 【灵盾-30】 代表获得最大生命值 30% 的星御）。",
                    isStackable: true,
                    valueDescriptionTemplate: "获得最大生命值 {0}% 的星御"),

                // ---- 大招点数效果（T16 新增 3 项） ----
                new KeywordDefinition(
                    id: "kw_point_gain",
                    displayName: "点数获取",
                    category: KeywordCategory.Support,
                    shortDescription: "获得对应数量的星频，受职业星律上限夹紧不溢出（如 【点数获取-2】 代表获得 2 点星频）。",
                    isStackable: true,
                    valueDescriptionTemplate: "获得 {0} 点星频"),

                new KeywordDefinition(
                    id: "kw_point_loss",
                    displayName: "点数降低",
                    category: KeywordCategory.Control,
                    shortDescription: "使目标降低对应数量的星频，最低降至 0（如 【点数降低-2】 代表目标降低 2 点星频）。",
                    isStackable: true,
                    valueDescriptionTemplate: "目标降低 {0} 点星频"),

                new KeywordDefinition(
                    id: "kw_point_drain",
                    displayName: "点数汲取",
                    category: KeywordCategory.Control,
                    shortDescription: "汲取目标对应数量的星频转移给自身；若目标无星频则改为自身获取折半向下取整的星频（如 【点数汲取-2】 代表汲取目标 2 点星频，目标无星频时改为自身获得 1 点）。",
                    isStackable: true,
                    valueDescriptionTemplate: "汲取目标 {0} 点星频；若目标无星频则改为自身获取折半向下取整的星频"),

                // ---- 回合概念关键词（T15.8 新增 4 项） ----
                new KeywordDefinition(
                    id: "kw_ally_major_turn",
                    displayName: "己方大回合",
                    category: KeywordCategory.Special,
                    shortDescription: "轮次判定范围：以己方阵营为单位的完整轮次；从本轮己方首位单位出手开始，直至己方所有可行动单位均完成本轮出手后结束（仅计己方出手进度）。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_ally_minor_turn",
                    displayName: "己方小回合",
                    category: KeywordCategory.Special,
                    shortDescription: "轮次判定范围：单名己方单位的 1 次出手轮次；从任意 1 名己方单位行动开始至本次出手结算结束计为 1 个己方小回合（不计敌方出手）。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_full_major_turn",
                    displayName: "完整大回合",
                    category: KeywordCategory.Special,
                    shortDescription: "轮次判定范围：涵盖敌我双方全体的完整战斗轮次；从本轮首位行动者出手开始，直至敌我双方所有可行动单位均完成本轮出手后结束。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_full_minor_turn",
                    displayName: "完整小回合",
                    category: KeywordCategory.Special,
                    shortDescription: "轮次判定范围：涵盖敌我双方任意单位的单次出手轮次；每当场上任一己方或敌方单位从行动开始至出手结算结束，即计为经过 1 个完整小回合。",
                    isStackable: false),

                // ---- 四大职业被动（4 项，角色/职业专有效果） ----
                new KeywordDefinition(
                    id: "kw_passive_dps",
                    displayName: "主攻被动",
                    category: KeywordCategory.Special,
                    shortDescription: "主攻职业固有特性：默认暴击 20%、防暴 5%、格挡 5%、破击 20%，星律 6 点；擅长借助 【暴击提升-15】 与 【暴伤提升-30】 倾泻爆发。",
                    isStackable: false,
                    isCharacterExclusive: true),

                new KeywordDefinition(
                    id: "kw_passive_tank",
                    displayName: "坦克被动",
                    category: KeywordCategory.Special,
                    shortDescription: "坦克职业固有特性：默认暴击 5%、防暴 20%、格挡 25%、破击 5%，星律 5 点；擅长借助 【格挡强化-20】 与 【受伤降低-20】 稳固防线。",
                    isStackable: false,
                    isCharacterExclusive: true),

                new KeywordDefinition(
                    id: "kw_passive_balanced",
                    displayName: "均衡被动",
                    category: KeywordCategory.Special,
                    shortDescription: "均衡职业固有特性：默认暴击 12%、防暴 12%、格挡 12%、破击 12%，星律 5 点；攻守均衡，适配 【伤害提升-15】 与 【受伤降低-15】 双向收益。",
                    isStackable: false,
                    isCharacterExclusive: true),

                new KeywordDefinition(
                    id: "kw_passive_speedster",
                    displayName: "速攻被动",
                    category: KeywordCategory.Special,
                    shortDescription: "速攻职业固有特性：默认暴击 15%、防暴 10%、格挡 8%、破击 25%，星律 4 点；擅长借助 【破击提升-20】 触发破击额外回能并抢占先手节奏。",
                    isStackable: false,
                    isCharacterExclusive: true),

                // ---- 元素附着与 T21/T21.1 元素反应词条（8 项） ----
                new KeywordDefinition(
                    id: "kw_element_attach",
                    displayName: "元素附着",
                    category: KeywordCategory.Special,
                    shortDescription: "给当前攻击附着自身局内当前属性（默认原生元素，受【元素转化】影响）；水/火/雷/草直接附着，风/岩/冰仅触发反应。",
                    isStackable: false,
                    relatedKeywordIds: new[] { "kw_element_convert" }),

                new KeywordDefinition(
                    id: "kw_element_convert",
                    displayName: "元素转化",
                    category: KeywordCategory.Special,
                    shortDescription: "将自身局内当前属性临时转化为指定元素，持续 1 个【完整大回合】（重新施加覆盖并刷新回合；如 【元素转化-火】）。",
                    isStackable: false,
                    valueDescriptionTemplate: "将自身局内当前属性临时转化为 {0} 元素，持续 1 个完整大回合"),

                new KeywordDefinition(
                    id: "kw_element_clear",
                    displayName: "元素摆脱",
                    category: KeywordCategory.Special,
                    shortDescription: "附着元素后，经过指定数量的完整大回合自动清除当前元素（默认每 1 个完整大回合结束时统一清空存活单位的元素附着，但不解除【冻结】及冰元素附着；如 【元素摆脱-1】 代表经过 1 个完整大回合自动清除当前元素）。",
                    isStackable: false,
                    valueDescriptionTemplate: "附着元素后，经过 {0} 个完整大回合自动清除当前元素"),

                new KeywordDefinition(
                    id: "kw_freeze",
                    displayName: "冻结",
                    category: KeywordCategory.Control,
                    shortDescription: "冰元素攻击命中水附着目标触发的控制状态（【冻结】）：下一次轮到该单位出手时取消本次出手并自然解除冻结；冻结目标在反应判定中视同附着冰元素，不受【元素摆脱】影响，仅在触发融化反应或持续结束时解除，触发结晶/超导等其他反应时仍保留冻结与冰元素附着。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_burning",
                    displayName: "燃烧",
                    category: KeywordCategory.Control,
                    shortDescription: "火+草（可逆向）触发的持续灼烧状态（【燃烧】）：每个完整小回合扣除最大生命值 5%，受到水或冰元素附着或新的完整大回合开始时解除。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_electro_charged",
                    displayName: "电流感应",
                    category: KeywordCategory.Control,
                    shortDescription: "感电反应施加的导电标记（【电流感应】）：再次触发感电反应时，敌方所有拥有【电流感应】的存活角色均会受到本次伤害 100% 的伤害。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_parasite",
                    displayName: "寄生",
                    category: KeywordCategory.Control,
                    shortDescription: "绽放反应施加的持续减益（如 【寄生-20】 / 【寄生-30】）：每个己方小回合开始时受到对应点数的伤害，并使施加者获得等量【生命补给-20】。",
                    isStackable: false,
                    relatedKeywordIds: new[] { "kw_hp_supply" },
                    valueDescriptionTemplate: "每个己方小回合开始时受到 {0} 点伤害，并使施加者获得【生命补给-{0}】"),

                new KeywordDefinition(
                    id: "kw_crystal_shield",
                    displayName: "结晶护盾",
                    category: KeywordCategory.Defense,
                    shortDescription: "结晶反应触发的防御效果（【结晶护盾】）：攻击者获得本次伤害 50% 的星御。",
                    isStackable: true,
                    valueDescriptionTemplate: "获得本次伤害 50% 的星御"),

                new KeywordDefinition(
                    id: "kw_hp_supply",
                    displayName: "生命补给",
                    category: KeywordCategory.Support,
                    shortDescription: "恢复对应固定点数的当前生命值，不超过自身最大生命值（如 【生命补给-20】 代表恢复 20 点生命值）。",
                    isStackable: true,
                    valueDescriptionTemplate: "恢复 {0} 点生命值"),

                new KeywordDefinition(
                    id: "kw_hp_regen",
                    displayName: "生命恢复",
                    category: KeywordCategory.Support,
                    shortDescription: "按自身最大生命值的对应百分比恢复当前生命值，不超过自身最大生命值（如 【生命恢复-20】 代表恢复最大生命值 20% 的生命值）。",
                    isStackable: true,
                    valueDescriptionTemplate: "恢复最大生命值 {0}% 的生命值"),

                // ---- T23 新增核心战斗词条（10 项：连携 / 连携储备 / 连击 / 群攻 / 集中 / 点数储备 / 灵力枷锁 / 枷锁抵抗 / 固伤提升 / 固伤降低） ----
                new KeywordDefinition(
                    id: "kw_assist_attack",
                    displayName: "连携",
                    category: KeywordCategory.Attack,
                    shortDescription: "瞬时追加攻击：在当前小回合立即触发 1 次【连携】追加攻击（反击与拉人统一使用此词条，受单小回合连携深度上限保护防死循环）。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_assist_reserve",
                    displayName: "连携储备",
                    category: KeywordCategory.Attack,
                    shortDescription: "可叠加储备状态：自己出手后，若自身存在【连携储备】则消耗 1 层并立即获得 1 次【连携】。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_assist_attack" }),

                new KeywordDefinition(
                    id: "kw_multi_hit",
                    displayName: "连击",
                    category: KeywordCategory.Attack,
                    shortDescription: "仅对自身生效：本次攻击额外对当前主目标追加攻击对应次数（如 【连击-1】 代表额外对主目标连击 1 次）。",
                    isStackable: true,
                    valueDescriptionTemplate: "本次攻击额外对当前主目标追加攻击 {0} 次"),

                new KeywordDefinition(
                    id: "kw_aoe_extra",
                    displayName: "群攻",
                    category: KeywordCategory.Attack,
                    shortDescription: "倍率延伸：在基础倍率外追加对应份数的等额倍率，除主目标外从合法存活敌方中无放回补充最多对应人数、各承接 1 份倍率；若人数不足，溢出倍率全部累加到最前方（索敌顺位第 1 位）目标上合并结算（如 【群攻-2】）。",
                    isStackable: true,
                    valueDescriptionTemplate: "额外延伸 {0} 份等额倍率至其他存活敌方（人数不足时溢出倍率累加到最前方目标）"),

                new KeywordDefinition(
                    id: "kw_focus_redirect",
                    displayName: "集中",
                    category: KeywordCategory.Defense,
                    shortDescription: "倍率分担：在伤害计算前将覆盖范围内队友即将承受的技能倍率份合并转移到持有者身上统一结算，支持【集中-全体】、【集中-横向】、【集中-纵向】；同一阵营同时最多 1 个单位持有（新施加覆盖旧持有者）；持有者处于隐身且存在未隐身队友时不生效，阵亡时自动移除。",
                    isStackable: false,
                    valueDescriptionTemplate: "将{0}范围队友即将承受的技能倍率份全部转移到自身合并结算"),

                new KeywordDefinition(
                    id: "kw_point_reserve",
                    displayName: "点数储备",
                    category: KeywordCategory.Support,
                    shortDescription: "最多叠加 1 层：在持有者出手前自动消耗 1 层【点数储备】，直接将其星频充满至星律上限。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_spirit_shackle",
                    displayName: "灵力枷锁",
                    category: KeywordCategory.Control,
                    shortDescription: "最多叠加 1 层：效果等同于无冰元素附着的【冻结】，下次轮到该单位出手时取消本次出手并解除，但在元素反应判定中不视同冰元素底。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_shackle_resist",
                    displayName: "枷锁抵抗",
                    category: KeywordCategory.Defense,
                    shortDescription: "可叠加防护状态：受到【灵力枷锁】施加时，自动消耗 1 层完全抵抗本次【灵力枷锁】。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_spirit_shackle" }),

                new KeywordDefinition(
                    id: "kw_flat_dmg_up",
                    displayName: "固伤提升",
                    category: KeywordCategory.Attack,
                    shortDescription: "造成或受到的伤害在乘区结算后固定增加对应点数（如 【固伤提升-20】 代表固定增加 20 点伤害）。",
                    isStackable: true,
                    valueDescriptionTemplate: "伤害固定提升 {0} 点"),

                new KeywordDefinition(
                    id: "kw_flat_dmg_down",
                    displayName: "固伤降低",
                    category: KeywordCategory.Defense,
                    shortDescription: "造成或受到的伤害在乘区结算后固定降低对应点数，最低钳制为 0（如 【固伤降低-15】 代表固定降低 15 点伤害）。",
                    isStackable: true,
                    valueDescriptionTemplate: "伤害固定降低 {0} 点（最低降至 0）"),

                // ---- T23.3 新增词条（2 项：生命提升 / 格挡之力） ----
                new KeywordDefinition(
                    id: "kw_hp_boost",
                    displayName: "生命提升",
                    category: KeywordCategory.Support,
                    shortDescription: "当前生命与生命值上限同时提升对应百分比（如 【生命提升-20】 代表当前生命与生命值上限同时提升 20%）。",
                    isStackable: true,
                    valueDescriptionTemplate: "当前生命与生命值上限同时提升 {0}%"),

                new KeywordDefinition(
                    id: "kw_block_power",
                    displayName: "格挡之力",
                    category: KeywordCategory.Defense,
                    shortDescription: "临时提高自身格挡率对应百分比，受击后立即解除（如 【格挡之力-30】 代表格挡率提升 30%，受击后解除）。",
                    isStackable: true,
                    valueDescriptionTemplate: "格挡率提升 {0}%，受击后解除"),

                // ---- T28.1 新增词条（死亡复生） ----
                new KeywordDefinition(
                    id: "kw_death_revive",
                    displayName: "死亡复生",
                    category: KeywordCategory.Defense,
                    shortDescription: "允许叠加多层（先进先出）：受到致死伤害时消耗 1 层拦截阵亡，将生命值恢复至最大生命值的对应百分比且至少 1 点（如 【死亡复生-30】 代表恢复至 30% 最大生命值）。",
                    isStackable: true,
                    valueDescriptionTemplate: "受到致死伤害时消耗 1 层拦截阵亡，将生命值恢复至最大生命值的 {0}%（至少 1 点）"),

                // ---- T35 新增词条（隐身） ----
                new KeywordDefinition(
                    id: "kw_stealth",
                    displayName: "隐身",
                    category: KeywordCategory.Defense,
                    shortDescription: "处于【隐身】状态的单位在常规索敌中退居末位（优先攻击未隐身单位）；当敌方所有存活单位均处于【隐身】状态时，仍按正常横排顺位被选为目标；阵亡时自动移除。",
                    isStackable: false),

                // ---- T39 新增词条（回合获取 / boss特性） ----
                new KeywordDefinition(
                    id: "kw_extra_turn",
                    displayName: "回合获取",
                    category: KeywordCategory.Special,
                    shortDescription: "大回合末尾时，额外获取对应数量的小回合（如 【回合获取-1】 代表额外获取 1 个小回合）；若有多名单位同时持有【回合获取】，按本轮原有行动顺序轮流出手，各扣 1 层直至全部归零，单位阵亡时清零。",
                    isStackable: true,
                    valueDescriptionTemplate: "大回合末尾额外获取 {0} 个小回合"),

                new KeywordDefinition(
                    id: "kw_boss_trait",
                    displayName: "boss特性",
                    category: KeywordCategory.Special,
                    shortDescription: "开战时使持有者自动获得【伤害提升-15】【连击-1】【群攻-1】，并可作为具有【boss特性】的角色被技能目标规则锁定。",
                    isStackable: false,
                    relatedKeywordIds: new[] { "kw_dmg_up", "kw_multi_hit", "kw_aoe_extra" }),

                // ---- T42 新增词条（疗愈衰减） ----
                new KeywordDefinition(
                    id: "kw_heal_reduction",
                    displayName: "疗愈衰减",
                    category: KeywordCategory.Control,
                    shortDescription: "使自身受到的【生命补给】【生命恢复】治疗效果降低对应百分比（如 【疗愈衰减-30】 代表治疗效果降低 30%，最高降低 100%）。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_hp_supply", "kw_hp_regen" },
                    valueDescriptionTemplate: "受到的治疗效果降低 {0}%（最高降低 100%）"),

                // ---- T26.3 世界观只读概念词条（5 项，无战斗钩子） ----
                new KeywordDefinition(
                    id: "kw_concept_star_freq",
                    displayName: "星频",
                    category: KeywordCategory.Special,
                    shortDescription: "释放终极技需积攒的同步频率格；随出手、受击、破击与词条效果变动，充满至【星律】即可释放终极技。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_concept_star_law",
                    displayName: "星律",
                    category: KeywordCategory.Special,
                    shortDescription: "每名星灵的固有频率上限（取决于职业定位）；当【星频】达到【星律】时可触发终极技。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_concept_star_aegis",
                    displayName: "星御",
                    category: KeywordCategory.Special,
                    shortDescription: "由九宫棋阵在格位外侧投影的几何能量护壁，受到伤害时优先消耗【星御】吸收。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_concept_seven_elements",
                    displayName: "七元法则",
                    category: KeywordCategory.Special,
                    shortDescription: "火、水、雷、冰、风、岩、草七种基础能量相态，彼此干涉叠加触发元素反应。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_concept_resonance",
                    displayName: "共振",
                    category: KeywordCategory.Special,
                    shortDescription: "星灵与七元能量达成同频爆发时的关键状态，对应终极技或元素反应的高光结算。",
                    isStackable: false),

                // ---- T28.1 高级职业只读概念词条（2 项，占位说明，无战斗钩子） ----
                new KeywordDefinition(
                    id: "kw_concept_star_awakener",
                    displayName: "星启",
                    category: KeywordCategory.Special,
                    shortDescription: "高级职业特性（占位说明）：收集星辰能量触发星启，转换形态。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_concept_star_seer",
                    displayName: "星视",
                    category: KeywordCategory.Special,
                    shortDescription: "高级职业特性（占位说明）：上阵并存活时给队友带来永久增益。",
                    isStackable: false)
            };

            return new KeywordCatalog(definitions);
        }
    }
}
