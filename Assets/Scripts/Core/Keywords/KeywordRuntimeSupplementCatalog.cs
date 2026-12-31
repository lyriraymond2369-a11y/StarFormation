using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// T80/T86 运行时词条补充表（纯 C#，零 UnityEngine 依赖）：
    /// 统一收录【插队】【回合获取】及 9 大系列专属词条，作为富文本高亮与悬停解释的单一事实源；
    /// 由 <see cref="KeywordTextParser"/> 与 UI 词条卡片统一回退查询，保持既有 70 份磁盘词条目录零侵入兼容。
    /// </summary>
    public static class KeywordRuntimeSupplementCatalog
    {
        private static readonly IReadOnlyList<KeywordDefinition> Definitions;
        private static readonly Dictionary<string, KeywordDefinition> ById;
        private static readonly Dictionary<string, KeywordDefinition> ByDisplayName;

        static KeywordRuntimeSupplementCatalog()
        {
            var items = new[]
            {
                // ---- 核心机制词条（2 项） ----
                new KeywordDefinition(
                    id: "kw_cut_in",
                    displayName: "插队",
                    category: KeywordCategory.Special,
                    shortDescription: "单次标记（不可叠层，上限 1 层）：持有者将在当前正在行动的单位出手结束后立即插队行动，触发后自动消耗。",
                    isStackable: false),

                new KeywordDefinition(
                    id: "kw_extra_turn",
                    displayName: "回合获取",
                    category: KeywordCategory.Special,
                    shortDescription: "大回合末尾可额外执行对应次数的小回合行动（如 【回合获取-1】 代表额外获得 1 次行动机会，可叠加，阵亡时清零）。",
                    isStackable: true,
                    valueDescriptionTemplate: "大回合末尾额外获得 {0} 次小回合行动机会（可叠加，阵亡时清零）"),

                // ---- 9 大系列专属词条（9 项） ----
                new KeywordDefinition(
                    id: "kw_series_collapse_burst",
                    displayName: "爆裂",
                    category: KeywordCategory.Attack,
                    shortDescription: "坍缩系专属效果：触发融化或蒸发反应时积蓄临界能量，达阈值时引爆目标周边格位并追加高额坍缩爆发伤害。",
                    isStackable: true,
                    valueDescriptionTemplate: "坍缩系专属效果：积蓄 {0} 点临界能量，达阈值时引爆目标及周边格位造成高额坍缩爆发伤害"),

                new KeywordDefinition(
                    id: "kw_series_resonance_aftershock",
                    displayName: "余波",
                    category: KeywordCategory.Attack,
                    shortDescription: "谐振系专属效果：触发扩散或任意元素反应时激起共鸣余波，对受影响目标追加元素共鸣伤害并向周围传导元素附着。",
                    isStackable: true,
                    valueDescriptionTemplate: "谐振系专属效果：激起 {0} 层共鸣余波，追加元素共鸣伤害并向周围传导附着引发连锁反应"),

                new KeywordDefinition(
                    id: "kw_series_corrosion_mark",
                    displayName: "蚀痕",
                    category: KeywordCategory.Control,
                    shortDescription: "蚀变系专属效果：对敌方施加负面效果时同步刻入，令目标每回合承受持续侵蚀伤害，在回合结算或阵亡时可蔓延至相邻敌方。",
                    isStackable: true,
                    valueDescriptionTemplate: "蚀变系专属效果：刻入 {0} 层侵蚀印记，令目标每回合承受持续侵蚀伤害并在结算或阵亡时蔓延"),

                new KeywordDefinition(
                    id: "kw_series_frostmirror_stasis",
                    displayName: "凝滞",
                    category: KeywordCategory.Control,
                    shortDescription: "霜镜系专属效果：施加冰附着或冻结时附带，延缓目标行动节奏，达阈值时强制触发冻结停摆并造成额外破冰伤害。",
                    isStackable: true,
                    valueDescriptionTemplate: "霜镜系专属效果：施加 {0} 层寒霜凝滞，延缓行动节奏并在达阈值时强制触发冻结与破冰伤害"),

                new KeywordDefinition(
                    id: "kw_series_bastion_crystal_armor",
                    displayName: "晶甲",
                    category: KeywordCategory.Defense,
                    shortDescription: "壁垒系专属效果：获得护盾或触发结晶反应时同步凝结，提升护盾承伤效率，受击时触发棱镜反制并巩固护盾。",
                    isStackable: true,
                    valueDescriptionTemplate: "壁垒系专属效果：凝结 {0} 层结晶护甲，提升护盾承伤效率并在受击时触发棱镜反制"),

                new KeywordDefinition(
                    id: "kw_series_twinstar_vibe",
                    displayName: "连振",
                    category: KeywordCategory.Attack,
                    shortDescription: "连星系专属效果：触发连击或连携攻击时叠蓄，强化同回合后续追击伤害，达阈值时额外激发协同追击形成多段攻势。",
                    isStackable: true,
                    valueDescriptionTemplate: "连星系专属效果：叠蓄 {0} 层协同振幅，强化同回合后续追击并在达阈值时激发额外协同追击"),

                new KeywordDefinition(
                    id: "kw_series_starfall_salvo",
                    displayName: "齐射",
                    category: KeywordCategory.Attack,
                    shortDescription: "星雨系专属效果：释放群攻或范围技能命中多名敌方时激活，提升覆盖打击伤害并按命中目标数量追加星雨弹幕溅射。",
                    isStackable: true,
                    valueDescriptionTemplate: "星雨系专属效果：激活 {0} 层弹幕齐射，提升群攻覆盖伤害并按命中目标数追加星雨弹幕"),

                new KeywordDefinition(
                    id: "kw_series_orbitshift_freq_leap",
                    displayName: "跃频",
                    category: KeywordCategory.Support,
                    shortDescription: "变轨系专属效果：我方行动或获得加速增益时积累，提升先手压制与行动顺位推进，充能完成后触发【插队】与额外再动。",
                    isStackable: true,
                    relatedKeywordIds: new[] { "kw_cut_in" },
                    valueDescriptionTemplate: "变轨系专属效果：积累 {0} 层轨道跃频，推进先手顺位并在充能完成后触发【插队】"),

                new KeywordDefinition(
                    id: "kw_void_fuse",
                    displayName: "融合",
                    category: KeywordCategory.Special,
                    shortDescription: "虚无系专属效果：将自身携带的虚无负面词条逆转为对应正面增益，高阶共鸣下还可按比例放大逆转收益并将原负面反噬施加给敌方。",
                    isStackable: true,
                    valueDescriptionTemplate: "虚无系专属效果：逆转 {0} 项虚无负面词条为对应正面增益")
            };

            Definitions = Array.AsReadOnly(items);
            ById = new Dictionary<string, KeywordDefinition>(items.Length, StringComparer.Ordinal);
            ByDisplayName = new Dictionary<string, KeywordDefinition>(items.Length, StringComparer.Ordinal);

            for (int i = 0; i < items.Length; i++)
            {
                ById.Add(items[i].Id, items[i]);
                ByDisplayName.Add(items[i].DisplayName, items[i]);
            }
        }

        /// <summary>全部运行时补充词条定义（只读）。</summary>
        public static IReadOnlyList<KeywordDefinition> All => Definitions;

        /// <summary>补充词条总数（当前 11 项：2 机制 + 9 系列专属）。</summary>
        public static int Count => Definitions.Count;

        /// <summary>按唯一 Id 查询补充词条定义。</summary>
        public static bool TryGetById(string id, out KeywordDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                definition = null;
                return false;
            }

            return ById.TryGetValue(id.Trim(), out definition);
        }

        /// <summary>按中文精确显示名查询补充词条定义。</summary>
        public static bool TryGetByDisplayName(string displayName, out KeywordDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                definition = null;
                return false;
            }

            return ByDisplayName.TryGetValue(displayName.Trim(), out definition);
        }
    }
}
