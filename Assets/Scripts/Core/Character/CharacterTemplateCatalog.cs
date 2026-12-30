using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 我方可用角色池单一数据源目录（只读、零 UnityEngine 依赖）：
    /// 统一管理所有我方 <see cref="CharacterDefinition"/>，供 <see cref="CharacterProfileCatalog"/>
    /// 与开局/援军随机池共同复用，避免多处手写产生漂移。
    /// </summary>
    public sealed class CharacterTemplateCatalog
    {
        private static readonly Lazy<CharacterTemplateCatalog> DefaultInstance =
            new Lazy<CharacterTemplateCatalog>(CreateDefault);

        private readonly IReadOnlyList<CharacterDefinition> _definitions;
        private readonly IReadOnlyDictionary<string, CharacterDefinition> _byUnitId;

        /// <summary>默认只读我方角色目录单例。</summary>
        public static CharacterTemplateCatalog Default =>
            CharacterDatabase.GetInjectedTemplateCatalog() ?? DefaultInstance.Value;

        /// <summary>注入外部角色数据库作为默认数据源，并刷新 <see cref="Default"/> 惰性实例。</summary>
        public static void ConfigureDatabase(ICharacterDatabase database)
        {
            CharacterDatabase.ConfigureTemplateCatalog(database);
        }

        /// <summary>清除外部数据库注入，恢复内置默认数据源。</summary>
        public static void ResetDatabase()
        {
            CharacterDatabase.ResetTemplateCatalog();
        }

        /// <summary>从任意 <see cref="ICharacterDatabase"/> 投影构造只读我方角色目录。</summary>
        public static CharacterTemplateCatalog FromDatabase(ICharacterDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            if (database is CharacterDatabase concrete)
            {
                return new CharacterTemplateCatalog(concrete.GetPlayerDefinitions());
            }

            IReadOnlyList<UnitTemplate> templates = database.GetTemplates();
            var definitions = new List<CharacterDefinition>(templates.Count);
            for (int i = 0; i < templates.Count; i++)
            {
                string unitId = templates[i].UnitId;
                CharacterDefinition def = database.GetById(unitId);
                if (def == null)
                {
                    throw new InvalidOperationException(
                        $"ICharacterDatabase.GetTemplates() returned '{unitId}' which could not be resolved via GetById.");
                }

                definitions.Add(def);
            }

            return new CharacterTemplateCatalog(definitions);
        }

        /// <summary>全部已登记我方角色定义（只读）。</summary>
        public IReadOnlyList<CharacterDefinition> All => _definitions;

        /// <summary>按 UnitId 索引的只读映射。</summary>
        public IReadOnlyDictionary<string, CharacterDefinition> ByUnitId => _byUnitId;

        /// <summary>已登记角色数量。</summary>
        public int Count => _definitions.Count;

        public CharacterTemplateCatalog(IReadOnlyList<CharacterDefinition> definitions)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            var list = new List<CharacterDefinition>(definitions.Count);
            var byId = new Dictionary<string, CharacterDefinition>(definitions.Count, StringComparer.Ordinal);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < definitions.Count; i++)
            {
                CharacterDefinition def = definitions[i];
                if (def == null)
                {
                    throw new ArgumentException("CharacterTemplateCatalog cannot contain null CharacterDefinition.", nameof(definitions));
                }

                if (byId.ContainsKey(def.UnitId))
                {
                    throw new ArgumentException($"Duplicate UnitId '{def.UnitId}' in CharacterTemplateCatalog.", nameof(definitions));
                }

                if (!seenNames.Add(def.DisplayName))
                {
                    throw new ArgumentException($"Duplicate DisplayName '{def.DisplayName}' in CharacterTemplateCatalog.", nameof(definitions));
                }

                list.Add(def);
                byId.Add(def.UnitId, def);
            }

            _definitions = Array.AsReadOnly(list.ToArray());
            _byUnitId = new ReadOnlyDictionary<string, CharacterDefinition>(byId);
        }

        /// <summary>按 UnitId 精确查询角色定义。</summary>
        public bool TryGetDefinition(string unitId, out CharacterDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                definition = null;
                return false;
            }

            return _byUnitId.TryGetValue(unitId.Trim(), out definition);
        }

        /// <summary>投影全部登记角色为只读 <see cref="UnitTemplate"/> 列表。</summary>
        public IReadOnlyList<UnitTemplate> CreateUnitTemplates()
        {
            if (_definitions.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var templates = new UnitTemplate[_definitions.Count];
            for (int i = 0; i < _definitions.Count; i++)
            {
                templates[i] = _definitions[i].ToUnitTemplate();
            }

            return Array.AsReadOnly(templates);
        }

        /// <summary>按指定星级筛选角色模板快照。</summary>
        public IReadOnlyList<UnitTemplate> GetTemplatesByRarity(RarityTier rarity)
        {
            RarityTierUtility.Validate(rarity, nameof(rarity));

            var matched = new List<UnitTemplate>();
            for (int i = 0; i < _definitions.Count; i++)
            {
                if (_definitions[i].Rarity == rarity)
                {
                    matched.Add(_definitions[i].ToUnitTemplate());
                }
            }

            return matched.Count == 0 ? Array.Empty<UnitTemplate>() : Array.AsReadOnly(matched.ToArray());
        }

        /// <summary>投影全部登记角色为 UnitId -> <see cref="CharacterProfile"/> 只读字典。</summary>
        public IReadOnlyDictionary<string, CharacterProfile> CreateProfileMap()
        {
            var map = new Dictionary<string, CharacterProfile>(_definitions.Count, StringComparer.Ordinal);
            for (int i = 0; i < _definitions.Count; i++)
            {
                CharacterDefinition def = _definitions[i];
                map.Add(def.UnitId, def.ToCharacterProfile());
            }

            return new ReadOnlyDictionary<string, CharacterProfile>(map);
        }

        /// <summary>返回全部已登记角色的 UnitId 只读列表（保持注册顺序）。</summary>
        public IReadOnlyList<string> GetUnitIds()
        {
            if (_definitions.Count == 0)
            {
                return Array.Empty<string>();
            }

            var ids = new string[_definitions.Count];
            for (int i = 0; i < _definitions.Count; i++)
            {
                ids[i] = _definitions[i].UnitId;
            }

            return Array.AsReadOnly(ids);
        }

        /// <summary>
        /// 创建默认我方角色目录（若已注入外部 <see cref="ICharacterDatabase"/> 则优先使用注入源，否则回退内置 9 名正式我方角色）。
        /// </summary>
        public static CharacterTemplateCatalog CreateDefault()
        {
            ICharacterDatabase injected = CharacterDatabase.GetInjectedTemplateDatabase();
            if (injected != null)
            {
                return FromDatabase(injected);
            }

            return new CharacterTemplateCatalog(CreateBuiltInDefinitions());
        }

        internal static IReadOnlyList<CharacterDefinition> CreateBuiltInDefinitions()
        {
            var definitions = new[]
            {
                // ---- 3星（2 名：坦克 / 主攻） ----
                new CharacterDefinition(
                    unitId: "星灵_磐岩黄金",
                    displayName: "磐岩·黄金",
                    title: "鎏金壁垒",
                    roleType: RoleType.Tank,
                    rarity: RarityTier.ThreeStar,
                    maxHp: 196,
                    attack: 20,
                    defense: 18,
                    speed: 8,
                    basicAttackName: "岩锤重击",
                    basicAttackDescription: "挥动岩锤攻击目标，造成 100% 攻击力伤害。",
                    ultimateName: "鎏金敕令",
                    ultimateDescription: "造成伤害并附加【元素附着】；使下一位拥有【主攻被动】或【速攻被动】的己方角色获得【点数储备】与【连携】，自身获得【灵盾-50】和【集中-全体】（盾值归零后取消）。",
                    passivePersistentLayer: "拥有【生命提升-100】;",
                    passiveTriggerLayer: "若自身处于第一纵列（前排1/2/3），则获得【金盾鎏辉】;",
                    passiveName: null,
                    passiveRoleLayer: "拥有【坦克被动】、【元素摆脱-1】;",
                    element: ElementType.Geo,
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.0,
                    critRate: null,
                    critResist: null,
                    blockRate: null,
                    pierceRate: null,
                    maxUltimatePoints: null,
                    customKeywords: new[]
                    {
                        new CharacterCustomKeyword(
                            "金盾鎏辉",
                            "第一个【完整大回合】开始时和自身死亡时，使己方所有角色（包括自身）获得【灵盾-20】。")
                    },
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Geo,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "NextAliveAllyDpsOrSpeedster",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数储备", "连携" }),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "ApplySpiritShield",
                            condition: null,
                            value: 50,
                            element: ElementType.None,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "集中-全体" })
                    }),

                new CharacterDefinition(
                    unitId: "寂灭_时空",
                    displayName: "寂灭·时空",
                    title: "时空裁决",
                    roleType: RoleType.DPS,
                    rarity: RarityTier.ThreeStar,
                    maxHp: 122,
                    attack: 36,
                    defense: 7,
                    speed: 15,
                    basicAttackName: "时空逆流倒转",
                    basicAttackDescription: "逆转时空攻击目标，造成 200% 攻击力伤害并附加【元素附着】。",
                    ultimateName: "虚空幻影镜破",
                    ultimateDescription: "攻击判定前自身获得【破击蓄力-20】，造成 400% 攻击力伤害并附加【元素附着】；若本次攻击判定为破击，对目标施加【时空断裂】。",
                    passivePersistentLayer: "【破击提升-40】",
                    passiveTriggerLayer: "获得【时空流转】【时空追溯】",
                    passiveName: "时空掌控",
                    passiveRoleLayer: "【主攻被动】【元素摆脱-2】",
                    element: ElementType.Electro,
                    basicAttackMultiplier: 2.0,
                    ultimateMultiplier: 4.0,
                    critRate: null,
                    critResist: null,
                    blockRate: null,
                    pierceRate: null,
                    maxUltimatePoints: 8,
                    customKeywords: new[]
                    {
                        new CharacterCustomKeyword(
                            "时空断裂",
                            "受击伤害结算完毕后，追加 1 次本次实际伤害 100% 的后续伤害；若原目标已阵亡，沿九宫格列主序同横排向后顺延寻找存活目标，后方无存活目标则不触发。"),
                        new CharacterCustomKeyword(
                            "时空流转",
                            "每当己方的一个单位受击时，自身获得【点数获取-1】。"),
                        new CharacterCustomKeyword(
                            "时空追溯",
                            "取消大招点数上限，释放大招时，每消耗一点点数，自身获得1层【战役激增-50】。")
                    },
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateStart",
                            target: "Self",
                            effect: "ApplyPierceCharge",
                            condition: null,
                            value: 20,
                            element: ElementType.None,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Electro,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: "IsPierce",
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "时空断裂" })
                    },
                    basicAttackEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBasicAttackHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Electro,
                            keywords: null)
                    }),

                // ---- 2星（5 名：均衡 / 速攻 / 均衡 / 速攻 / 主攻） ----
                new CharacterDefinition(
                    unitId: "星灵_炽焰龙炎",
                    displayName: "炽焰·龙炎",
                    title: "烈焰狮王",
                    roleType: RoleType.Balanced,
                    rarity: RarityTier.TwoStar,
                    maxHp: 150,
                    attack: 26,
                    defense: 12,
                    speed: 12,
                    basicAttackName: "万兽俯首",
                    basicAttackDescription: "造成 150% 攻击力伤害。",
                    ultimateName: "融金裂石",
                    ultimateDescription: "造成 200% 攻击力伤害并附加【元素附着】，给受击方附加【灵力枷锁】。",
                    passivePersistentLayer: "免疫【点数汲取】【点数降低】，获得【受伤降低-20】。",
                    passiveTriggerLayer: "游戏开始时，若处在第一纵列（前排1/2/3），则获得【生命提升-60】。",
                    passiveName: "燎原狮王",
                    passiveRoleLayer: "【均衡被动】",
                    element: ElementType.Pyro,
                    basicAttackMultiplier: 1.5,
                    ultimateMultiplier: 2.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Pyro,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "灵力枷锁" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "ApplyHpBoost",
                            condition: "SelfInFrontColumn",
                            value: 60,
                            element: ElementType.None,
                            keywords: null)
                    }),

                new CharacterDefinition(
                    unitId: "星灵_疾风落叶",
                    displayName: "疾风·落叶",
                    title: "疾风·落叶",
                    roleType: RoleType.Speedster,
                    rarity: RarityTier.TwoStar,
                    maxHp: 104,
                    attack: 25,
                    defense: 7,
                    speed: 21,
                    basicAttackName: "掠风截击",
                    basicAttackDescription: "对目标造成 150% 攻击力伤害。",
                    ultimateName: "裂空追刃",
                    ultimateDescription: "对目标造成 300% 攻击力伤害并附加【元素附着】；触发【点数汲取-1】并使自身或顺位队友触发【连携】。",
                    passivePersistentLayer: "【破击提升-20】",
                    passiveTriggerLayer: "战斗开始时，获得【点数储备】",
                    passiveName: "风刃流光",
                    passiveRoleLayer: "【速攻被动】",
                    element: ElementType.Anemo,
                    basicAttackMultiplier: 1.5,
                    ultimateMultiplier: 3.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Anemo,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: null,
                            value: 1,
                            element: ElementType.None,
                            keywords: new[] { "点数汲取-1" }),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "NextAliveAllyDpsOrSpeedster",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "连携" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数储备" })
                    }),

                new CharacterDefinition(
                    unitId: "星灵_沧澜水瓶",
                    displayName: "沧澜·水瓶",
                    title: "倾潮司律",
                    roleType: RoleType.Balanced,
                    rarity: RarityTier.TwoStar,
                    maxHp: 142,
                    attack: 24,
                    defense: 11,
                    speed: 14,
                    basicAttackName: "涌泉平刺",
                    basicAttackDescription: "造成 150% 攻击力伤害。",
                    ultimateName: "倾瓶涌潮",
                    ultimateDescription: "对前方一排造成合计 200% 攻击力伤害并附加【元素附着】，使受击目标获得【受伤提升-15】。",
                    passivePersistentLayer: "【受伤降低-15】",
                    passiveTriggerLayer: "战斗开始时，获得【点数获取-2】。",
                    passiveName: "潮汐调律",
                    passiveRoleLayer: "【均衡被动】",
                    element: ElementType.Hydro,
                    basicAttackMultiplier: 1.5,
                    ultimateMultiplier: 2.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Hydro,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "受伤提升-15" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数获取-2" })
                    },
                    ultimateTargetPattern: AttackTargetPattern.FrontRow,
                    ultimateMultiplierMode: SkillMultiplierMode.SplitTotal),

                new CharacterDefinition(
                    unitId: "星灵_霜星天鹅",
                    displayName: "霜星·天鹅",
                    title: "凛羽折光",
                    roleType: RoleType.Speedster,
                    rarity: RarityTier.TwoStar,
                    maxHp: 108,
                    attack: 26,
                    defense: 7,
                    speed: 20,
                    basicAttackName: "寒羽掠刺",
                    basicAttackDescription: "造成 150% 攻击力伤害。",
                    ultimateName: "极夜羽落",
                    ultimateDescription: "对后方两个单位造成合计 300% 攻击力伤害并附加【元素附着】；释放后自身获得【隐身】。",
                    passivePersistentLayer: "【暴击提升-20】",
                    passiveTriggerLayer: "战斗开始时，获得【点数获取-1】。",
                    passiveName: "凛翼潜影",
                    passiveRoleLayer: "【速攻被动】",
                    element: ElementType.Cryo,
                    basicAttackMultiplier: 1.5,
                    ultimateMultiplier: 3.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Cryo,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "隐身" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数获取-1" })
                    },
                    ultimateTargetPattern: AttackTargetPattern.BackTwo,
                    ultimateMultiplierMode: SkillMultiplierMode.SplitTotal),

                new CharacterDefinition(
                    unitId: "星灵_翠微室女",
                    displayName: "翠微·室女",
                    title: "灵穗裁星",
                    roleType: RoleType.DPS,
                    rarity: RarityTier.TwoStar,
                    maxHp: 116,
                    attack: 30,
                    defense: 8,
                    speed: 14,
                    basicAttackName: "蔓刃挥斩",
                    basicAttackDescription: "造成 200% 攻击力伤害。",
                    ultimateName: "繁枝绽裂",
                    ultimateDescription: "对前方一纵列造成合计 400% 攻击力伤害并附加【元素附着】；释放后自身获得【生命恢复-15】。",
                    passivePersistentLayer: "【伤害提升-15】",
                    passiveTriggerLayer: "战斗开始时，获得【暴击蓄力-40】。",
                    passiveName: "灵蔓汲生",
                    passiveRoleLayer: "【主攻被动】",
                    element: ElementType.Dendro,
                    basicAttackMultiplier: 2.0,
                    ultimateMultiplier: 4.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Dendro,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "生命恢复-15" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "暴击蓄力-40" })
                    },
                    ultimateTargetPattern: AttackTargetPattern.FrontColumn,
                    ultimateMultiplierMode: SkillMultiplierMode.SplitTotal),

                // ---- T42 新增岩系正式角色（2 名：2星均衡 / 2星坦克） ----
                new CharacterDefinition(
                    unitId: "星灵_磐岩摩羯",
                    displayName: "磐岩·摩羯",
                    title: "断律隐峰",
                    roleType: RoleType.Balanced,
                    rarity: RarityTier.TwoStar,
                    maxHp: 146,
                    attack: 23,
                    defense: 13,
                    speed: 13,
                    basicAttackName: "岩角叩击",
                    basicAttackDescription: "造成 150% 攻击力伤害。",
                    ultimateName: "隐峰断律",
                    ultimateDescription: "造成 200% 攻击力伤害并附加【元素附着】；使受击目标获得【点数降低-2】，若其拥有【坦克被动】则使其获得【隐身】。",
                    passivePersistentLayer: "【破击提升-20】",
                    passiveTriggerLayer: "战斗开始时，获得【点数获取-2】。",
                    passiveName: "峻岳审视",
                    passiveRoleLayer: "【均衡被动】",
                    element: ElementType.Geo,
                    basicAttackMultiplier: 1.5,
                    ultimateMultiplier: 2.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Geo,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数降低-2" }),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "GrantKeywords",
                            condition: "TargetHasTankPassive",
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "隐身" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数获取-2" })
                    },
                    basicAttackTargetPattern: AttackTargetPattern.FrontOne,
                    ultimateTargetPattern: AttackTargetPattern.FrontOne),

                new CharacterDefinition(
                    unitId: "星灵_磐岩白羊",
                    displayName: "磐岩·白羊",
                    title: "牧星庇佑",
                    roleType: RoleType.Tank,
                    rarity: RarityTier.TwoStar,
                    maxHp: 192,
                    attack: 21,
                    defense: 17,
                    speed: 9,
                    basicAttackName: "羊角撞盾",
                    basicAttackDescription: "造成 100% 攻击力伤害。",
                    ultimateName: "牧星庇佑",
                    ultimateDescription: "造成 100% 攻击力伤害并附加【元素附着】；自身获得【灵盾-100】与【集中-横向】；若正后方第一位友方已阵亡则使其以 50% 最大生命值复生，若存活则使其获得【灵盾-20】。",
                    passivePersistentLayer: "【格挡强化-20】",
                    passiveTriggerLayer: "战斗开始时，自身获得【灵盾-30】。",
                    passiveName: "坚角守望",
                    passiveRoleLayer: "【坦克被动】",
                    element: ElementType.Geo,
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.0,
                    ultimateEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateHit",
                            target: "PrimaryTarget",
                            effect: "ApplyElementAttachment",
                            condition: null,
                            value: null,
                            element: ElementType.Geo,
                            keywords: null),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "灵盾-100", "集中-横向" }),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "DirectlyBehindAlly",
                            effect: "ReviveOrGrantSpiritShield",
                            condition: null,
                            value: 50,
                            element: ElementType.None,
                            keywords: new[] { "灵盾-20" })
                    },
                    passiveEffects: new[]
                    {
                        new CharacterEffectEntryDto(
                            trigger: "OnBattleStart",
                            target: "Self",
                            effect: "GrantKeywords",
                            condition: null,
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "灵盾-30" })
                    },
                    basicAttackTargetPattern: AttackTargetPattern.FrontOne,
                    ultimateTargetPattern: AttackTargetPattern.FrontOne)
            };

            return Array.AsReadOnly(definitions);
        }
    }
}
