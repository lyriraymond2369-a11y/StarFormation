using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 只读角色档案目录：为我方默认 Roster（含关间援军）与 Stage 1–3 敌方/Boss 提供确定性唯一中文档案，
    /// 并为未登记的自定义单位按 RoleType / TeamSide 自动兜底生成非空默认档案。
    /// </summary>
    public sealed class CharacterProfileCatalog
    {
        private static readonly CharacterProfileCatalog DefaultInstance = CreateDefault();

        private readonly IReadOnlyDictionary<string, CharacterProfile> _profilesByUnitId;
        private readonly IReadOnlyList<string> _playerRosterUnitIds;

        /// <summary>默认只读角色档案目录单例。</summary>
        public static CharacterProfileCatalog Default => DefaultInstance;

        /// <summary>全部已登记 UnitId 到档案的只读映射。</summary>
        public IReadOnlyDictionary<string, CharacterProfile> ProfilesByUnitId => _profilesByUnitId;

        /// <summary>我方默认角色池（初始 5 名 + 关间 2 名援军）的 UnitId 列表。</summary>
        public IReadOnlyList<string> PlayerRosterUnitIds => _playerRosterUnitIds;

        public CharacterProfileCatalog(
            IDictionary<string, CharacterProfile> profilesByUnitId,
            IReadOnlyList<string> playerRosterUnitIds = null)
        {
            if (profilesByUnitId == null)
            {
                throw new ArgumentNullException(nameof(profilesByUnitId));
            }

            var copy = new Dictionary<string, CharacterProfile>(profilesByUnitId.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, CharacterProfile> entry in profilesByUnitId)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    throw new ArgumentException("UnitId key cannot be null or whitespace.", nameof(profilesByUnitId));
                }

                if (entry.Value == null)
                {
                    throw new ArgumentException($"CharacterProfile for '{entry.Key}' cannot be null.", nameof(profilesByUnitId));
                }

                copy.Add(entry.Key.Trim(), entry.Value);
            }

            _profilesByUnitId = new ReadOnlyDictionary<string, CharacterProfile>(copy);

            if (playerRosterUnitIds == null || playerRosterUnitIds.Count == 0)
            {
                _playerRosterUnitIds = Array.Empty<string>();
            }
            else
            {
                var ids = new List<string>(playerRosterUnitIds.Count);
                for (int i = 0; i < playerRosterUnitIds.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(playerRosterUnitIds[i]))
                    {
                        ids.Add(playerRosterUnitIds[i].Trim());
                    }
                }

                _playerRosterUnitIds = ids.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(ids.ToArray());
            }
        }

        /// <summary>按 UnitId 精确查询已登记角色档案。</summary>
        public bool TryGetProfile(string unitId, out CharacterProfile profile)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                profile = null;
                return false;
            }

            return _profilesByUnitId.TryGetValue(unitId.Trim(), out profile);
        }

        /// <summary>
        /// 按 UnitId 确定性解析角色档案；若未命中登记表，则按 RoleType 与 TeamSide 返回非空默认兜底档案。
        /// </summary>
        public CharacterProfile Resolve(string unitId, RoleType roleType, TeamSide teamSide = TeamSide.Player)
        {
            if (TryGetProfile(unitId, out CharacterProfile exact))
            {
                return exact;
            }

            return CreateFallbackProfile(unitId, roleType, teamSide);
        }

        /// <summary>
        /// 从任意 ICharacterBase 实例解析只读档案（优先读取 CharacterBase.Profile，否则经默认目录兜底）。
        /// </summary>
        public static CharacterProfile ResolveForUnit(ICharacterBase unit)
        {
            if (unit == null)
            {
                throw new ArgumentNullException(nameof(unit));
            }

            if (unit is CharacterBase characterBase && characterBase.Profile != null)
            {
                return characterBase.Profile;
            }

            return DefaultInstance.Resolve(unit.InstanceId, unit.RoleType, unit.TeamSide);
        }

        /// <summary>创建包含全部我方默认 Roster 与 Stage 1–3 敌方/Boss 的只读角色档案目录。</summary>
        public static CharacterProfileCatalog CreateDefault()
        {
            var map = new Dictionary<string, CharacterProfile>(StringComparer.Ordinal)
            {
                // ---- 我方初始 Roster（5 名） ----
                ["星灵_铁壁"] = new CharacterProfile(
                    displayName: "铁壁·岳",
                    title: "前排护卫",
                    skillName: "玄岩壁垒",
                    skillDescription: "立足前排（1/2/3）稳固防线，强化[格挡]与[受伤降低]，并为自身构筑[灵盾]。"),

                ["星灵_均衡"] = new CharacterProfile(
                    displayName: "星辉·凛",
                    title: "中排策应",
                    skillName: "星轨协奏",
                    skillDescription: "依托[星阵共鸣]统筹攻防节奏，攻击命中时触发[伤害提升]并稳固前中排阵势。"),

                ["星灵_破军"] = new CharacterProfile(
                    displayName: "破军·炎",
                    title: "后排重炮",
                    skillName: "裂穹贯星",
                    skillDescription: "蓄力贯穿目标防线，附带[无视防御]与[崩甲]，对高防重甲造成沉重打击。"),

                ["星灵_疾风"] = new CharacterProfile(
                    displayName: "疾风·羽",
                    title: "高速游侠",
                    skillName: "流光瞬影",
                    skillDescription: "凭借高速抢占先手，发动疾风[连击]并附加[固伤提升]，迅速撕开敌阵缺口。"),

                ["星灵_重盾"] = new CharacterProfile(
                    displayName: "重盾·磐",
                    title: "铁卫堡垒",
                    skillName: "星穹守护",
                    skillDescription: "以重盾承接前排火力，触发[受伤降低]并在危急时刻凭[死亡复生]重整阵线。"),

                // ---- 我方关间援军（2 名） ----
                ["星灵_援军1"] = new CharacterProfile(
                    displayName: "赤霄·曜",
                    title: "破阵射手",
                    skillName: "曜炎齐射",
                    skillDescription: "于中后排锁定敌方横排，借[暴击之力]与[暴伤提升]打出高额穿透爆发。"),

                ["星灵_援军2"] = new CharacterProfile(
                    displayName: "灵枢·澜",
                    title: "灵枢奇袭",
                    skillName: "星芒破袭",
                    skillDescription: "高速切入打乱敌方节奏，释放[破击之力]瓦解[格挡]并尝试触发[强化消除]。"),

                // ---- Stage 1 敌方（3 名） ----
                ["S1_铁盾哨兵"] = new CharacterProfile(
                    displayName: "铁盾哨兵·甲",
                    title: "前哨重卫",
                    skillName: "哨塔盾墙",
                    skillDescription: "驻守前排（1/2/3）掩护后方火力，常态具备[格挡]与[受伤降低]特性。"),

                ["S1_齿轮步兵"] = new CharacterProfile(
                    displayName: "齿轮步兵·贰",
                    title: "巡逻构装",
                    skillName: "齿轮突刺",
                    skillDescription: "按标准战阵推进，攻击时触发小幅[伤害提升]并持续压迫我方前排。"),

                ["S1_星火射手"] = new CharacterProfile(
                    displayName: "星火射手·烬",
                    title: "中排狙击",
                    skillName: "星火点射",
                    skillDescription: "依托中排（4/5/6）掩护倾泻火力，射击附带[固伤提升]与[暴击之力]。"),

                // ---- Stage 2 敌方（4 名） ----
                ["S2_重甲卫士A"] = new CharacterProfile(
                    displayName: "重甲卫士·左翼",
                    title: "重甲前卫",
                    skillName: "重钢镇守",
                    skillDescription: "镇守前排上路（1号位），以高额防御搭配[灵盾]与[受伤降低]拖慢我方推进。"),

                ["S2_重甲卫士B"] = new CharacterProfile(
                    displayName: "重甲卫士·右翼",
                    title: "重甲前卫",
                    skillName: "重钢反震",
                    skillDescription: "镇守前排下路（3号位），凭借[格挡]抵御正面冲击并掩护中后排炮手。"),

                ["S2_裂隙炮手"] = new CharacterProfile(
                    displayName: "裂隙炮手·轰",
                    title: "中排重火",
                    skillName: "裂隙炮击",
                    skillDescription: "从中排（5号位）发射高能炮弹，附带[崩甲]与[无视防御]威胁我方重盾。"),

                ["S2_脉冲斥候"] = new CharacterProfile(
                    displayName: "脉冲斥候·闪",
                    title: "后排高速",
                    skillName: "脉冲连袭",
                    skillDescription: "潜伏后排（8号位）大幅拉高敌方总速度，擅长通过[连击]与[破击之力]抢占先机。"),

                // ---- Stage 3 敌方与 Boss（3 名） ----
                ["S3_核心护盾A"] = new CharacterProfile(
                    displayName: "核心护盾·乾",
                    title: "主脑近卫",
                    skillName: "核心护幕",
                    skillDescription: "拱卫主脑左翼前排（1号位），构筑[灵盾]并触发[受伤降低]吸收正面攻势。"),

                ["S3_核心护盾B"] = new CharacterProfile(
                    displayName: "核心护盾·坤",
                    title: "主脑近卫",
                    skillName: "矩阵援护",
                    skillDescription: "拱卫主脑右翼前排（3号位），依托[星阵共鸣]与[格挡]延长主脑核心存活时间。"),

                ["BOSS_九重齿轮主脑"] = new CharacterProfile(
                    displayName: "九重齿轮主脑",
                    title: "终局主宰 · 三阶段 Boss",
                    skillName: "九重星枢过载",
                    skillDescription: "三阶段机械中枢：P2 偶数回合触发相位免疫，P3 每回合以[群攻]叠加过载跳伤并激发[伤害提升]与[强化消除]。")
            };

            var playerRosterIds = new[]
            {
                "星灵_铁壁",
                "星灵_均衡",
                "星灵_破军",
                "星灵_疾风",
                "星灵_重盾",
                "星灵_援军1",
                "星灵_援军2"
            };

            return new CharacterProfileCatalog(map, playerRosterIds);
        }

        private static CharacterProfile CreateFallbackProfile(string unitId, RoleType roleType, TeamSide teamSide)
        {
            string factionPrefix = teamSide == TeamSide.Enemy ? "构装" : "星灵";
            string fallbackName = !string.IsNullOrWhiteSpace(unitId)
                ? unitId.Trim()
                : $"{factionPrefix}·{FormatRoleLabel(roleType)}";

            switch (roleType)
            {
                case RoleType.Tank:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "前排护卫",
                        skillName: "星盾固守",
                        skillDescription: "坚守前排（1/2/3）承受火力，依托[格挡]与[受伤降低]守护后方队友。");

                case RoleType.DPS:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "主力输出",
                        skillName: "星焰强袭",
                        skillDescription: "集中火力打击同排前锋，借助[伤害提升]与[无视防御]突破防线。");

                case RoleType.Speedster:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "高速奇袭",
                        skillName: "瞬影连击",
                        skillDescription: "依托高速度争夺先手，通过[连击]与[固伤提升]持续压制对手。");

                default:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "均衡策应",
                        skillName: "星阵协同",
                        skillDescription: "灵活适配前中后排站位，借[星阵共鸣]兼顾输出与防御。");
            }
        }

        private static string FormatRoleLabel(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "铁卫";
                case RoleType.DPS:
                    return "破军";
                case RoleType.Speedster:
                    return "疾影";
                default:
                    return "星枢";
            }
        }
    }
}
