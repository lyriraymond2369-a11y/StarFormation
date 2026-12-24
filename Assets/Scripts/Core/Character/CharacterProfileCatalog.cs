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

        /// <summary>按职业获取对应的默认职业被动词条 ID。</summary>
        public static string GetRolePassiveKeywordId(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.DPS:
                    return "kw_passive_dps";
                case RoleType.Tank:
                    return "kw_passive_tank";
                case RoleType.Speedster:
                    return "kw_passive_speedster";
                default:
                    return "kw_passive_balanced";
            }
        }

        /// <summary>按职业获取对应的默认职业被动名称。</summary>
        public static string GetRolePassiveName(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.DPS:
                    return "主攻被动";
                case RoleType.Tank:
                    return "坦克被动";
                case RoleType.Speedster:
                    return "速攻被动";
                default:
                    return "均衡被动";
            }
        }

        /// <summary>按职业获取对应的被动第一层（共有职业层）文案。</summary>
        public static string GetRolePassiveLayerText(RoleType roleType)
        {
            return $"拥有【{GetRolePassiveName(roleType)}】;";
        }

        /// <summary>按职业获取对应的默认三层职业被动精确说明（内嵌 【效果名-数值】 令牌）。</summary>
        public static string GetRolePassiveDescription(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.DPS:
                    return CharacterProfile.FormatThreeLayerPassiveDescription(
                        GetRolePassiveLayerText(RoleType.DPS),
                        "拥有【暴击提升-15】;",
                        "擅长叠加【暴伤提升-30】倾泻爆发（默认暴击 20% / 防暴 5% / 格挡 5% / 破击 20%，大招上限 6 点）;");
                case RoleType.Tank:
                    return CharacterProfile.FormatThreeLayerPassiveDescription(
                        GetRolePassiveLayerText(RoleType.Tank),
                        "拥有【受伤降低-20】;",
                        "前排驻守时依托【格挡强化-20】吸收正面火力（默认暴击 5% / 防暴 20% / 格挡 25% / 破击 5%，大招上限 4 点）;");
                case RoleType.Speedster:
                    return CharacterProfile.FormatThreeLayerPassiveDescription(
                        GetRolePassiveLayerText(RoleType.Speedster),
                        "拥有【破击提升-20】;",
                        "高频触发破击额外回能并借【破击蓄力-30】抢占先手节奏（默认暴击 15% / 防暴 10% / 格挡 8% / 破击 25%，大招上限 4 点）;");
                default:
                    return CharacterProfile.FormatThreeLayerPassiveDescription(
                        GetRolePassiveLayerText(RoleType.Balanced),
                        "拥有【伤害提升-15】;",
                        "攻守兼备并灵活衔接【受伤降低-15】稳固阵线（默认暴击 12% / 防暴 12% / 格挡 12% / 破击 12%，大招上限 4 点）;");
            }
        }

        /// <summary>创建包含全部我方默认 Roster 与 Stage 1–3 敌方/Boss 的只读角色档案目录（T15.7 三层被动结构）。</summary>
        public static CharacterProfileCatalog CreateDefault()
        {
            var map = new Dictionary<string, CharacterProfile>(StringComparer.Ordinal)
            {
                // ---- 我方初始 Roster（5 名） ----
                ["星灵_铁壁"] = new CharacterProfile(
                    displayName: "铁壁·岳",
                    title: "前排护卫",
                    basicAttackName: "玄岩重击",
                    basicAttackDescription: "立足前排（1/2/3）攻击同排敌方前锋，稳固防线并寻求【受伤降低-20】以分担正面火力。",
                    ultimateName: "玄岩壁垒",
                    ultimateDescription: "凝聚岩壁守护前排阵线，为自身施加【护盾-400】与【受伤降低-30】以稳固防线（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【受伤降低-20】;",
                    passiveTriggerLayer: "回合开始时，使同横排的最后一个单位获得【暴击乏力-50】;"),

                ["星灵_均衡"] = new CharacterProfile(
                    displayName: "星辉·凛",
                    title: "中排策应",
                    basicAttackName: "星轨光矢",
                    basicAttackDescription: "在中排（4/5/6）稳定打击敌方同排目标，配合【伤害提升-20】持续推进战局。",
                    ultimateName: "星轨协奏",
                    ultimateDescription: "调和全队攻防节奏，为友军提供【伤害提升-25】与【受伤降低-20】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Balanced),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Balanced),
                    passivePersistentLayer: "拥有【伤害提升-15】;",
                    passiveTriggerLayer: "回合开始时，使自身与同纵列友军获得【暴击蓄力-25】;"),

                ["星灵_破军"] = new CharacterProfile(
                    displayName: "破军·炎",
                    title: "后排重炮",
                    basicAttackName: "炎炮直击",
                    basicAttackDescription: "从后排（7/8/9）轰击同排敌方目标，依托高攻击与【伤害提升-25】撕开前排防线。",
                    ultimateName: "裂穹贯星",
                    ultimateDescription: "蓄力发射高能星炮，对目标附加【受伤提升-40】并倾泻重炮火力（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.DPS),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                    passivePersistentLayer: "拥有【暴伤提升-30】;",
                    passiveTriggerLayer: "攻击生命高于 50% 的目标时，本次出手前获得【暴击蓄力-35】;"),

                ["星灵_疾风"] = new CharacterProfile(
                    displayName: "疾风·羽",
                    title: "高速游侠",
                    basicAttackName: "疾风穿刺",
                    basicAttackDescription: "凭借高速度抢占先手，快速打击同排前锋并借【伤害提升-20】压低敌方血线。",
                    ultimateName: "流光瞬影",
                    ultimateDescription: "高速掠阵干扰敌方出手，对目标施加【伤害降低-25】与【受伤提升-30】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Speedster),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Speedster),
                    passivePersistentLayer: "拥有【破击提升-20】;",
                    passiveTriggerLayer: "我方先手回合开始时，自身获得【破击蓄力-40】;"),

                ["星灵_重盾"] = new CharacterProfile(
                    displayName: "重盾·磐",
                    title: "铁卫堡垒",
                    basicAttackName: "铁壁冲撞",
                    basicAttackDescription: "以高防御驻守前排（1/2/3）迎击敌方主力，凭借【受伤降低-20】稳固阵线。",
                    ultimateName: "星穹守护",
                    ultimateDescription: "构筑重型防线，强化自身【护盾-400】与【受伤降低-30】并削弱敌军【伤害降低-20】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【格挡强化-25】;",
                    passiveTriggerLayer: "战斗开始时，自身获得【护盾-180】，且受击后使攻击者获得【破击乏力-40】;"),

                // ---- 我方关间援军（2 名） ----
                ["星灵_援军1"] = new CharacterProfile(
                    displayName: "赤霄·曜",
                    title: "破阵射手",
                    basicAttackName: "赤霄贯射",
                    basicAttackDescription: "于中后排锁定敌方同排目标，凭借高攻击与【伤害提升-25】打出稳定压制。",
                    ultimateName: "曜炎齐射",
                    ultimateDescription: "倾泻炽炎箭雨，触发【伤害提升-30】并对目标施加【受伤提升-40】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.DPS),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                    passivePersistentLayer: "拥有【暴击提升-15】;",
                    passiveTriggerLayer: "每第 2 回合开始时，自身获得【暴击蓄力-50】并使正面目标获得【防御降低-6】;"),

                ["星灵_援军2"] = new CharacterProfile(
                    displayName: "灵枢·澜",
                    title: "灵枢奇袭",
                    basicAttackName: "灵枢快斩",
                    basicAttackDescription: "高速切入打击同排敌方单位，配合【伤害提升-20】加快团队推进节奏。",
                    ultimateName: "星芒破袭",
                    ultimateDescription: "精准扰乱敌方战阵，对目标施加【受伤提升-35】与【伤害降低-25】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Speedster),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Speedster),
                    passivePersistentLayer: "拥有【破击提升-25】;",
                    passiveTriggerLayer: "首次行动前，使同横排最靠前的敌方单位获得【受伤提升-25】与【暴击乏力-40】;"),

                // ---- Stage 1 敌方（3 名） ----
                ["S1_铁盾哨兵"] = new CharacterProfile(
                    displayName: "铁盾哨兵·甲",
                    title: "前哨重卫",
                    basicAttackName: "哨盾撞击",
                    basicAttackDescription: "驻守前排（1/2/3）掩护后方火力，依靠高防御与【受伤降低-20】承受正面冲击。",
                    ultimateName: "哨塔盾墙",
                    ultimateDescription: "架起前哨重盾，为自身施加【护盾-250】与【受伤降低-25】以拖延推进（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【防御提升-6】;",
                    passiveTriggerLayer: "战斗开始时，自身获得【护盾-120】并获得【受伤降低-15】;"),

                ["S1_齿轮步兵"] = new CharacterProfile(
                    displayName: "齿轮步兵·贰",
                    title: "巡逻构装",
                    basicAttackName: "齿轮突刺",
                    basicAttackDescription: "按标准战阵向前推进，攻击同排目标并借【伤害提升-15】持续施压。",
                    ultimateName: "发条强袭",
                    ultimateDescription: "加速驱动齿轮，获得【伤害提升-25】并猛击我方前排（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Balanced),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Balanced),
                    passivePersistentLayer: "拥有【伤害提升-15】;",
                    passiveTriggerLayer: "回合开始时，若前排存在友方单位，自身获得【破击蓄力-30】;"),

                ["S1_星火射手"] = new CharacterProfile(
                    displayName: "星火射手·烬",
                    title: "中排狙击",
                    basicAttackName: "星火点射",
                    basicAttackDescription: "依托中排（4/5/6）掩护持续射击，配合【伤害提升-20】威胁我方前排。",
                    ultimateName: "余烬齐射",
                    ultimateDescription: "集中火力狙击目标，附加【受伤提升-30】放大后续伤害（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.DPS),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                    passivePersistentLayer: "拥有【暴击提升-15】;",
                    passiveTriggerLayer: "偶数回合开始时，自身获得【暴击蓄力-40】;"),

                // ---- Stage 2 敌方（4 名） ----
                ["S2_重甲卫士A"] = new CharacterProfile(
                    displayName: "重甲卫士·左翼",
                    title: "重甲前卫",
                    basicAttackName: "重钢挥击",
                    basicAttackDescription: "镇守前排上路（1号位），以高额防御与【受伤降低-20】拖慢我方推进。",
                    ultimateName: "重钢镇守",
                    ultimateDescription: "强化左翼装甲，获得【防御提升-6】与【受伤降低-25】稳固防线（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【受伤降低-20】;",
                    passiveTriggerLayer: "回合开始时，若右翼护卫存活，自身获得【格挡强化-15】;"),

                ["S2_重甲卫士B"] = new CharacterProfile(
                    displayName: "重甲卫士·右翼",
                    title: "重甲前卫",
                    basicAttackName: "重钢压制",
                    basicAttackDescription: "镇守前排下路（3号位），依托【防御提升-6】稳固阵线并掩护中后排输出单位。",
                    ultimateName: "重钢反震",
                    ultimateDescription: "震慑正面来敌，对目标施加【伤害降低-25】以减缓我方攻势（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【格挡强化-20】;",
                    passiveTriggerLayer: "受击后，使正面攻击者下一次出手获得【暴击乏力-40】;"),

                ["S2_裂隙炮手"] = new CharacterProfile(
                    displayName: "裂隙炮手·轰",
                    title: "中排重火",
                    basicAttackName: "裂隙炮击",
                    basicAttackDescription: "从中排（5号位）发射高能炮弹，依靠高攻击与【伤害提升-25】压制我方前排。",
                    ultimateName: "裂隙轰鸣",
                    ultimateDescription: "轰出高能震荡炮，令目标陷入【受伤提升-40】状态（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.DPS),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                    passivePersistentLayer: "拥有【暴伤提升-25】;",
                    passiveTriggerLayer: "前排护卫存活期间，每回合开始时获得【暴击蓄力-35】;"),

                ["S2_脉冲斥候"] = new CharacterProfile(
                    displayName: "脉冲斥候·闪",
                    title: "后排高速",
                    basicAttackName: "脉冲点袭",
                    basicAttackDescription: "潜伏后排（8号位）大幅拉高敌方总速度，借【攻击提升-8】优先出手压低我方血量。",
                    ultimateName: "脉冲干扰",
                    ultimateDescription: "释放高频脉冲，对目标施加【伤害降低-25】打乱我方节奏（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Speedster),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Speedster),
                    passivePersistentLayer: "拥有【攻击提升-8】;",
                    passiveTriggerLayer: "敌方先手回合开始时，使我方同横排最靠后单位获得【破击乏力-50】;"),

                // ---- Stage 3 敌方与 Boss（3 名） ----
                ["S3_核心护盾A"] = new CharacterProfile(
                    displayName: "核心护盾·乾",
                    title: "主脑近卫",
                    basicAttackName: "近卫撞击",
                    basicAttackDescription: "拱卫主脑左翼前排（1号位），依托高防御与【受伤降低-25】吸收正面攻势。",
                    ultimateName: "核心护幕",
                    ultimateDescription: "展开左翼屏障，强化自身【护盾-300】与【受伤降低-30】掩护主脑核心（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【受伤降低-25】;",
                    passiveTriggerLayer: "战斗开始时，自身获得【护盾-220】，并在存活期间为主脑分担正面火力;"),

                ["S3_核心护盾B"] = new CharacterProfile(
                    displayName: "核心护盾·坤",
                    title: "主脑近卫",
                    basicAttackName: "矩阵截击",
                    basicAttackDescription: "拱卫主脑右翼前排（3号位），借【防御提升-8】稳守防线以延长主脑核心存活时间。",
                    ultimateName: "矩阵援护",
                    ultimateDescription: "协同干扰我方前排，施加【伤害降低-25】并强化自身【受伤降低-25】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Tank),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                    passivePersistentLayer: "拥有【防御提升-8】;",
                    passiveTriggerLayer: "回合开始时，使同横排最靠前的我方单位获得【伤害降低-20】;"),

                ["BOSS_九重齿轮主脑"] = new CharacterProfile(
                    displayName: "九重齿轮主脑",
                    title: "终局主宰 · 三阶段 Boss",
                    basicAttackName: "主脑射线",
                    basicAttackDescription: "三阶段机械中枢：P2 偶数回合触发相位免疫，P3 每回合叠加过载跳伤并激发【伤害提升-30】。",
                    ultimateName: "九重星枢过载",
                    ultimateDescription: "引爆核心过载力场，赋予自身【伤害提升-35】并对敌方施加【受伤提升-40】（大招·待实装）。",
                    passiveName: GetRolePassiveName(RoleType.Balanced),
                    passiveRoleLayer: GetRolePassiveLayerText(RoleType.Balanced),
                    passivePersistentLayer: "拥有【伤害提升-25】;",
                    passiveTriggerLayer: "三阶段核心：P2（33% < HP <= 66%）偶数回合触发相位偏移免疫直伤；P3（HP <= 33%）每回合叠加过载跳伤并获得【暴击蓄力-50】;")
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

            string passiveName = GetRolePassiveName(roleType);
            string passiveDescription = GetRolePassiveDescription(roleType);

            switch (roleType)
            {
                case RoleType.Tank:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "前排护卫",
                        basicAttackName: "星盾重击",
                        basicAttackDescription: "坚守前排（1/2/3）承受火力，依托【受伤降低-20】守护后方队友。",
                        ultimateName: "星盾固守",
                        ultimateDescription: "稳固前排防线，为自身施加【护盾-300】与【受伤降低-25】（大招·待实装）。",
                        passiveName: passiveName,
                        passiveDescription: passiveDescription);

                case RoleType.DPS:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "主力输出",
                        basicAttackName: "星焰直击",
                        basicAttackDescription: "集中火力打击同排前锋，借助【伤害提升-25】突破防线。",
                        ultimateName: "星焰强袭",
                        ultimateDescription: "全力轰击目标，附加【受伤提升-40】扩大战果（大招·待实装）。",
                        passiveName: passiveName,
                        passiveDescription: passiveDescription);

                case RoleType.Speedster:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "高速奇袭",
                        basicAttackName: "瞬影快袭",
                        basicAttackDescription: "依托高速度争夺先手，借【攻击提升-8】持续压制同排对手。",
                        ultimateName: "瞬影扰阵",
                        ultimateDescription: "高速切入打乱敌势，对目标施加【伤害降低-25】（大招·待实装）。",
                        passiveName: passiveName,
                        passiveDescription: passiveDescription);

                default:
                    return new CharacterProfile(
                        displayName: fallbackName,
                        title: "均衡策应",
                        basicAttackName: "星阵突击",
                        basicAttackDescription: "灵活适配前中后排站位，配合【伤害提升-15】兼顾稳定输出与阵线防御。",
                        ultimateName: "星阵协同",
                        ultimateDescription: "统筹攻防节奏，获得【伤害提升-20】与【受伤降低-20】（大招·待实装）。",
                        passiveName: passiveName,
                        passiveDescription: passiveDescription);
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
