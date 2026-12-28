using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 只读角色档案目录：为我方默认 Roster（含关间援军）与 Stage 1–3 敌方/Boss 提供确定性唯一中文档案，
    /// 并为未登记的自定义单位按 RoleType / TeamSide 自动兜底生成非空默认档案。
    /// </summary>
    public sealed class CharacterProfileCatalog
    {
        private static readonly Lazy<CharacterProfileCatalog> DefaultInstance =
            new Lazy<CharacterProfileCatalog>(CreateDefault);

        private readonly IReadOnlyDictionary<string, CharacterProfile> _profilesByUnitId;
        private readonly IReadOnlyList<string> _playerRosterUnitIds;

        /// <summary>默认只读角色档案目录单例。</summary>
        public static CharacterProfileCatalog Default =>
            CharacterDatabase.GetInjectedProfileCatalog() ?? DefaultInstance.Value;

        /// <summary>注入外部角色数据库作为默认数据源，并刷新 <see cref="Default"/> 惰性实例。</summary>
        public static void ConfigureDatabase(ICharacterDatabase database)
        {
            CharacterDatabase.ConfigureProfileCatalog(database);
        }

        /// <summary>清除外部数据库注入，恢复内置默认数据源。</summary>
        public static void ResetDatabase()
        {
            CharacterDatabase.ResetProfileCatalog();
        }

        /// <summary>从任意 <see cref="ICharacterDatabase"/> 投影构造只读角色档案目录。</summary>
        public static CharacterProfileCatalog FromDatabase(ICharacterDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            IReadOnlyList<CharacterDefinition> all = database.GetAll();
            var map = new Dictionary<string, CharacterProfile>(all.Count, StringComparer.Ordinal);
            for (int i = 0; i < all.Count; i++)
            {
                CharacterDefinition def = all[i];
                map.Add(def.UnitId, def.ToCharacterProfile());
            }

            IReadOnlyList<string> playerRosterIds;
            if (database is CharacterDatabase concrete)
            {
                playerRosterIds = concrete.PlayerRosterUnitIds;
            }
            else
            {
                IReadOnlyList<Draft.UnitTemplate> templates = database.GetTemplates();
                var ids = new string[templates.Count];
                for (int i = 0; i < templates.Count; i++)
                {
                    ids[i] = templates[i].UnitId;
                }

                playerRosterIds = ids.Length == 0 ? Array.Empty<string>() : Array.AsReadOnly(ids);
            }

            return new CharacterProfileCatalog(map, playerRosterIds);
        }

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

            return Default.Resolve(unit.InstanceId, unit.RoleType, unit.TeamSide);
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
            return CharacterDefinition.GetDefaultRolePassiveName(roleType);
        }

        /// <summary>按职业获取对应的被动第一层（共有职业层）文案。</summary>
        public static string GetRolePassiveLayerText(RoleType roleType)
        {
            return CharacterDefinition.GetDefaultRolePassiveLayerText(roleType);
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

        /// <summary>创建包含全部我方默认 Roster 与 Stage 1–3 敌方/Boss 的只读角色档案目录（支持注入外部 <see cref="ICharacterDatabase"/>）。</summary>
        public static CharacterProfileCatalog CreateDefault()
        {
            ICharacterDatabase injected = CharacterDatabase.GetInjectedProfileDatabase();
            if (injected != null)
            {
                return FromDatabase(injected);
            }

            CharacterTemplateCatalog playerCatalog = CharacterTemplateCatalog.Default;
            var map = new Dictionary<string, CharacterProfile>(StringComparer.Ordinal);

            // ---- 我方可用角色池（直接复用 CharacterTemplateCatalog 单一事实源，消除双处手写） ----
            IReadOnlyList<CharacterDefinition> playerDefinitions = playerCatalog.All;
            for (int i = 0; i < playerDefinitions.Count; i++)
            {
                CharacterDefinition def = playerDefinitions[i];
                map.Add(def.UnitId, def.ToCharacterProfile());
            }

            IReadOnlyDictionary<string, CharacterProfile> enemyProfiles = CreateBuiltInEnemyProfiles();
            foreach (KeyValuePair<string, CharacterProfile> entry in enemyProfiles)
            {
                map[entry.Key] = entry.Value;
            }

            return new CharacterProfileCatalog(map, playerCatalog.GetUnitIds());
        }

        internal static IReadOnlyDictionary<string, CharacterProfile> CreateBuiltInEnemyProfiles()
        {
            var map = new Dictionary<string, CharacterProfile>(StringComparer.Ordinal);

            // ---- Stage 1 敌方（3 名，1星） ----
            map["S1_铁盾哨兵"] = new CharacterProfile(
                displayName: "铁盾哨兵·甲",
                title: "前哨重卫",
                basicAttackName: "哨盾撞击",
                basicAttackDescription: "驻守前排（1/2/3）掩护后方火力，依靠高防御与【受伤降低-20】承受正面冲击。",
                ultimateName: "哨塔盾墙",
                ultimateDescription: "架起前哨重盾，为自身施加【灵盾-20】与【受伤降低-25】以拖延推进（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【防御提升-6】;",
                passiveTriggerLayer: "战斗开始时，自身获得【护盾-120】并获得【受伤降低-15】;",
                rarity: RarityTier.OneStar);

            map["S1_齿轮步兵"] = new CharacterProfile(
                displayName: "齿轮步兵·贰",
                title: "巡逻构装",
                basicAttackName: "齿轮突刺",
                basicAttackDescription: "按标准战阵向前推进，攻击同排目标并借【伤害提升-15】持续施压。",
                ultimateName: "发条强袭",
                ultimateDescription: "加速驱动齿轮，获得【伤害提升-25】并猛击我方前排（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Balanced),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Balanced),
                passivePersistentLayer: "拥有【伤害提升-15】;",
                passiveTriggerLayer: "回合开始时，若前排存在友方单位，自身获得【破击蓄力-30】;",
                rarity: RarityTier.OneStar);

            map["S1_星火射手"] = new CharacterProfile(
                displayName: "星火射手·烬",
                title: "中排狙击",
                basicAttackName: "星火点射",
                basicAttackDescription: "依托中排（4/5/6）掩护持续射击，配合【伤害提升-20】威胁我方前排。",
                ultimateName: "余烬齐射",
                ultimateDescription: "集中火力狙击目标，附加【受伤提升-30】放大后续伤害（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.DPS),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                passivePersistentLayer: "拥有【暴击提升-15】;",
                passiveTriggerLayer: "偶数回合开始时，自身获得【暴击蓄力-40】;",
                rarity: RarityTier.OneStar);

            // ---- Stage 2 敌方（4 名，2星） ----
            map["S2_重甲卫士A"] = new CharacterProfile(
                displayName: "重甲卫士·左翼",
                title: "重甲前卫",
                basicAttackName: "重钢挥击",
                basicAttackDescription: "镇守前排上路（1号位），以高额防御与【受伤降低-20】拖慢我方推进。",
                ultimateName: "重钢镇守",
                ultimateDescription: "强化左翼装甲，获得【防御提升-6】与【受伤降低-25】稳固防线（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【受伤降低-20】;",
                passiveTriggerLayer: "回合开始时，若右翼护卫存活，自身获得【格挡强化-15】;",
                rarity: RarityTier.TwoStar);

            map["S2_重甲卫士B"] = new CharacterProfile(
                displayName: "重甲卫士·右翼",
                title: "重甲前卫",
                basicAttackName: "重钢压制",
                basicAttackDescription: "镇守前排下路（3号位），依托【防御提升-6】稳固阵线并掩护中后排输出单位。",
                ultimateName: "重钢反震",
                ultimateDescription: "震慑正面来敌，对目标施加【伤害降低-25】以减缓我方攻势（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【格挡强化-20】;",
                passiveTriggerLayer: "受击后，使正面攻击者下一次出手获得【暴击乏力-40】;",
                rarity: RarityTier.TwoStar);

            map["S2_裂隙炮手"] = new CharacterProfile(
                displayName: "裂隙炮手·轰",
                title: "中排重火",
                basicAttackName: "裂隙炮击",
                basicAttackDescription: "从中排（5号位）发射高能炮弹，依靠高攻击与【伤害提升-25】压制我方前排。",
                ultimateName: "裂隙轰鸣",
                ultimateDescription: "轰出高能震荡炮，令目标陷入【受伤提升-40】状态（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.DPS),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.DPS),
                passivePersistentLayer: "拥有【暴伤提升-25】;",
                passiveTriggerLayer: "前排护卫存活期间，每回合开始时获得【暴击蓄力-35】;",
                rarity: RarityTier.TwoStar);

            map["S2_脉冲斥候"] = new CharacterProfile(
                displayName: "脉冲斥候·闪",
                title: "后排高速",
                basicAttackName: "脉冲点袭",
                basicAttackDescription: "潜伏后排（8号位）大幅拉高敌方总速度，借【攻击提升-8】优先出手压低我方血量。",
                ultimateName: "脉冲干扰",
                ultimateDescription: "释放高频脉冲，对目标施加【伤害降低-25】打乱我方节奏（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Speedster),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Speedster),
                passivePersistentLayer: "拥有【攻击提升-8】;",
                passiveTriggerLayer: "敌方先手回合开始时，使我方同横排最靠后单位获得【破击乏力-50】;",
                rarity: RarityTier.TwoStar);

            // ---- Stage 3 敌方与 Boss（3 名：护盾 2星 / 主脑 3星） ----
            map["S3_核心护盾A"] = new CharacterProfile(
                displayName: "核心护盾·乾",
                title: "主脑近卫",
                basicAttackName: "近卫撞击",
                basicAttackDescription: "拱卫主脑左翼前排（1号位），依托高防御与【受伤降低-25】吸收正面攻势。",
                ultimateName: "核心护幕",
                ultimateDescription: "展开左翼屏障，强化自身【护盾-300】与【受伤降低-30】掩护主脑核心（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【受伤降低-25】;",
                passiveTriggerLayer: "战斗开始时，自身获得【护盾-220】，并在存活期间为主脑分担正面火力;",
                rarity: RarityTier.TwoStar);

            map["S3_核心护盾B"] = new CharacterProfile(
                displayName: "核心护盾·坤",
                title: "主脑近卫",
                basicAttackName: "矩阵截击",
                basicAttackDescription: "拱卫主脑右翼前排（3号位），借【防御提升-8】稳守防线以延长主脑核心存活时间。",
                ultimateName: "矩阵援护",
                ultimateDescription: "协同干扰我方前排，施加【伤害降低-25】并强化自身【受伤降低-25】（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【防御提升-8】;",
                passiveTriggerLayer: "回合开始时，使同横排最靠前的我方单位获得【伤害降低-20】;",
                rarity: RarityTier.TwoStar);

            map["S3_破碎的齿轮"] = new CharacterProfile(
                displayName: "破碎的齿轮",
                title: "主脑齿轮构件",
                basicAttackName: "齿轮撞击",
                basicAttackDescription: "撞击目标并附加【元素附着】。",
                ultimateName: "熔芯修补",
                ultimateDescription: "攻击目标并附加【元素附着】，使具有【boss特性】的存活友方角色获得【生命恢复-5】。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【受伤降低-15】;",
                passiveTriggerLayer: "为具有【boss特性】的友方核心提供生命修补支援;",
                rarity: RarityTier.TwoStar,
                element: ElementType.Pyro,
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
                        trigger: "OnUltimateResolved",
                        target: "AllyWithBossTrait",
                        effect: "GrantKeywords",
                        condition: null,
                        value: 5,
                        element: ElementType.None,
                        keywords: new[] { "生命恢复-5" })
                });

            map["S3_生锈的齿轮"] = new CharacterProfile(
                displayName: "生锈的齿轮",
                title: "主脑齿轮构件",
                basicAttackName: "锈齿碾压",
                basicAttackDescription: "碾压目标并附加【元素附着】。",
                ultimateName: "铁幕镀层",
                ultimateDescription: "攻击目标并附加【元素附着】，使具有【boss特性】的存活友方角色获得【灵盾-5】。",
                passiveName: GetRolePassiveName(RoleType.Tank),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Tank),
                passivePersistentLayer: "拥有【受伤降低-15】;",
                passiveTriggerLayer: "为具有【boss特性】的友方核心提供星御屏障支援;",
                rarity: RarityTier.TwoStar,
                element: ElementType.Hydro,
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
                        trigger: "OnUltimateResolved",
                        target: "AllyWithBossTrait",
                        effect: "GrantKeywords",
                        condition: null,
                        value: 5,
                        element: ElementType.None,
                        keywords: new[] { "灵盾-5" })
                });

            map["S3_完整的齿轮"] = new CharacterProfile(
                displayName: "完整的齿轮",
                title: "主脑齿轮构件",
                basicAttackName: "精齿啮合",
                basicAttackDescription: "切击目标并附加【元素附着】。",
                ultimateName: "连动驱动",
                ultimateDescription: "攻击敌方全体造成 100% 攻击力伤害并附加【元素附着】。",
                passiveName: GetRolePassiveName(RoleType.Balanced),
                passiveRoleLayer: GetRolePassiveLayerText(RoleType.Balanced),
                passivePersistentLayer: "拥有【伤害提升-10】;",
                passiveTriggerLayer: "为具有【boss特性】的友方核心提供连携驱动支援;",
                rarity: RarityTier.TwoStar,
                element: ElementType.Dendro,
                ultimateEffects: new[]
                {
                    new CharacterEffectEntryDto(
                        trigger: "OnUltimateHit",
                        target: "PrimaryTarget",
                        effect: "ApplyElementAttachment",
                        condition: null,
                        value: null,
                        element: ElementType.Dendro,
                        keywords: null)
                },
                ultimateTargetPattern: AttackTargetPattern.AllEnemies);

            map["BOSS_九重齿轮主脑"] = new CharacterProfile(
                displayName: "九重齿轮主脑",
                title: "终局主宰 · 三阶段 Boss",
                basicAttackName: "主脑射线",
                basicAttackDescription: "三阶段机械中枢：P2 偶数回合触发相位免疫，P3 每回合叠加过载跳伤并激发【伤害提升-30】。",
                ultimateName: "九重星枢过载",
                ultimateDescription: "引爆核心过载力场，赋予自身【伤害提升-35】并对敌方施加【受伤提升-40】（大招·待实装）。",
                passiveName: GetRolePassiveName(RoleType.Balanced),
                passiveRoleLayer: "【坦克被动】【boss特性】",
                passivePersistentLayer: "开战拥有 2 层【死亡复生-100】;",
                passiveTriggerLayer: "死亡复生后转换为下一阶段：阶段一获得【集中-全体】；阶段二清除【集中-全体】并获得【战役激增-100】；阶段三每次造成伤害后获得【伤害提升-15】和【战役激增-50】;",
                rarity: RarityTier.ThreeStar,
                element: ElementType.Electro);

            return new ReadOnlyDictionary<string, CharacterProfile>(map);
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
