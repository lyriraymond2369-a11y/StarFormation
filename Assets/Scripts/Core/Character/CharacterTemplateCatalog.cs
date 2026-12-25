using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        /// 创建默认我方角色目录（若已注入外部 <see cref="ICharacterDatabase"/> 则优先使用注入源，否则回退内置 8 名我方角色）。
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
                // ---- 1星（3 名：坦克 / 均衡 / 速攻） ----
                CharacterDefinition.CreateTank(
                    unitId: "星灵_铁壁",
                    displayName: "铁壁·岳",
                    title: "前排护卫",
                    rarity: RarityTier.OneStar,
                    maxHp: 190,
                    attack: 20,
                    defense: 17,
                    speed: 9,
                    basicAttackName: "玄岩重击",
                    basicAttackDescription: "立足前排（1/2/3）攻击同排敌方前锋，稳固防线并寻求【受伤降低-20】以分担正面火力。",
                    ultimateName: "玄岩壁垒",
                    ultimateDescription: "凝聚岩壁守护前排阵线，为自身施加【护盾-400】与【受伤降低-30】以稳固防线（大招·待实装）。",
                    passivePersistentLayer: "拥有【受伤降低-20】;",
                    passiveTriggerLayer: "回合开始时，使同横排的最后一个单位获得【暴击乏力-50】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.5),

                CharacterDefinition.CreateBalanced(
                    unitId: "星灵_均衡",
                    displayName: "星辉·凛",
                    title: "中排策应",
                    rarity: RarityTier.OneStar,
                    maxHp: 148,
                    attack: 26,
                    defense: 12,
                    speed: 12,
                    basicAttackName: "星轨光矢",
                    basicAttackDescription: "在中排（4/5/6）稳定打击敌方同排目标，配合【伤害提升-20】持续推进战局。",
                    ultimateName: "星轨协奏",
                    ultimateDescription: "调和全队攻防节奏，为友军提供【伤害提升-25】与【受伤降低-20】（大招·待实装）。",
                    passivePersistentLayer: "拥有【伤害提升-15】;",
                    passiveTriggerLayer: "回合开始时，使自身与同纵列友军获得【暴击蓄力-25】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.6),

                // ---- 2星（2 名：主攻 / 坦克） ----
                CharacterDefinition.CreateDps(
                    unitId: "星灵_破军",
                    displayName: "破军·炎",
                    title: "后排重炮",
                    rarity: RarityTier.TwoStar,
                    maxHp: 118,
                    attack: 34,
                    defense: 7,
                    speed: 13,
                    basicAttackName: "炎炮直击",
                    basicAttackDescription: "从后排（7/8/9）轰击同排敌方目标，依托高攻击与【伤害提升-25】撕开前排防线。",
                    ultimateName: "裂穹贯星",
                    ultimateDescription: "蓄力发射高能星炮，对目标附加【受伤提升-40】并倾泻重炮火力（大招·待实装）。",
                    passivePersistentLayer: "拥有【暴伤提升-30】;",
                    passiveTriggerLayer: "攻击生命高于 50% 的目标时，本次出手前获得【暴击蓄力-35】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 2.0),

                CharacterDefinition.CreateSpeedster(
                    unitId: "星灵_疾风",
                    displayName: "疾风·羽",
                    title: "高速游侠",
                    rarity: RarityTier.OneStar,
                    maxHp: 102,
                    attack: 24,
                    defense: 7,
                    speed: 21,
                    basicAttackName: "疾风穿刺",
                    basicAttackDescription: "凭借高速度抢占先手，快速打击同排前锋并借【伤害提升-20】压低敌方血线。",
                    ultimateName: "流光瞬影",
                    ultimateDescription: "高速掠阵干扰敌方出手，对目标施加【伤害降低-25】与【受伤提升-30】（大招·待实装）。",
                    passivePersistentLayer: "拥有【破击提升-20】;",
                    passiveTriggerLayer: "我方先手回合开始时，自身获得【破击蓄力-40】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.75),

                CharacterDefinition.CreateTank(
                    unitId: "星灵_重盾",
                    displayName: "重盾·磐",
                    title: "铁卫堡垒",
                    rarity: RarityTier.TwoStar,
                    maxHp: 185,
                    attack: 19,
                    defense: 16,
                    speed: 8,
                    basicAttackName: "铁壁冲撞",
                    basicAttackDescription: "以高防御驻守前排（1/2/3）迎击敌方主力，凭借【受伤降低-20】稳固阵线。",
                    ultimateName: "星穹守护",
                    ultimateDescription: "构筑重型防线，强化自身【护盾-400】与【受伤降低-30】并削弱敌军【伤害降低-20】（大招·待实装）。",
                    passivePersistentLayer: "拥有【格挡强化-25】;",
                    passiveTriggerLayer: "战斗开始时，自身获得【护盾-180】，且受击后使攻击者获得【破击乏力-40】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.5),

                // ---- 3星（2 名：高星破阵主攻 / 高星速攻奇袭） ----
                CharacterDefinition.CreateDps(
                    unitId: "星灵_援军1",
                    displayName: "赤霄·曜",
                    title: "破阵射手",
                    rarity: RarityTier.ThreeStar,
                    maxHp: 120,
                    attack: 35,
                    defense: 7,
                    speed: 14,
                    basicAttackName: "赤霄贯射",
                    basicAttackDescription: "于中后排锁定敌方同排目标，凭借高攻击与【伤害提升-25】打出稳定压制。",
                    ultimateName: "曜炎齐射",
                    ultimateDescription: "倾泻炽炎箭雨，触发【伤害提升-30】并对目标施加【受伤提升-40】（大招·待实装）。",
                    passivePersistentLayer: "拥有【暴击提升-15】;",
                    passiveTriggerLayer: "每第 2 回合开始时，自身获得【暴击蓄力-50】并使正面目标获得【防御降低-6】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 2.0),

                CharacterDefinition.CreateSpeedster(
                    unitId: "星灵_援军2",
                    displayName: "灵枢·澜",
                    title: "灵枢奇袭",
                    rarity: RarityTier.ThreeStar,
                    maxHp: 105,
                    attack: 27,
                    defense: 8,
                    speed: 22,
                    basicAttackName: "灵枢快斩",
                    basicAttackDescription: "高速切入打击同排敌方单位，配合【伤害提升-20】加快团队推进节奏。",
                    ultimateName: "星芒破袭",
                    ultimateDescription: "精准扰乱敌方战阵，对目标施加【受伤提升-35】与【伤害降低-25】（大招·待实装）。",
                    passivePersistentLayer: "拥有【破击提升-25】;",
                    passiveTriggerLayer: "首次行动前，使同横排最靠前的敌方单位获得【受伤提升-25】与【暴击乏力-40】;",
                    basicAttackMultiplier: 1.0,
                    ultimateMultiplier: 1.8),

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
                    ultimateDescription: "造成伤害并附加【元素附着-岩】；若自身存在任意【护盾】，则使下一位拥有【主攻被动】或【速攻被动】的己方角色获得【点数储备】与【连携】，否则自身获得【灵盾-20】。",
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
                            condition: "SelfHasShield",
                            value: null,
                            element: ElementType.None,
                            keywords: new[] { "点数储备", "连携" }),
                        new CharacterEffectEntryDto(
                            trigger: "OnUltimateResolved",
                            target: "Self",
                            effect: "ApplySpiritShield",
                            condition: "SelfHasNoShield",
                            value: 20,
                            element: ElementType.None,
                            keywords: null)
                    })
            };

            return Array.AsReadOnly(definitions);
        }
    }
}
