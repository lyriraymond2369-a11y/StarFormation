using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Relic
{
    /// <summary>
    /// 只读遗物目录（25 件默认遗物：12 件 1星 + 9 件 2星 + 4 件 3星特殊机制，零 UnityEngine 依赖；
    /// T58 起全部遗物 100% 通过标准词条 triggerEffects[] 生效，严禁裸 passiveStatBonus）。
    /// </summary>
    public sealed class RelicCatalog
    {
        private static readonly object DefaultLock = new object();
        private static readonly RelicCatalog DefaultInstance = CreateDefault();
        private static RelicCatalog _injectedDefault;

        private readonly IReadOnlyList<RelicDefinition> _relics;
        private readonly IReadOnlyDictionary<string, RelicDefinition> _byId;

        /// <summary>默认只读遗物目录单例（优先返回已注入的外部 JSON 目录，否则回退内置 25 件默认遗物）。</summary>
        public static RelicCatalog Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault ?? DefaultInstance;
                }
            }
        }

        /// <summary>是否存在外部注入的默认遗物目录。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault != null;
                }
            }
        }

        /// <summary>注入外部遗物目录（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(RelicCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            lock (DefaultLock)
            {
                _injectedDefault = catalog;
            }
        }

        /// <summary>清除外部注入默认目录，回退内置 25 件默认遗物（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                _injectedDefault = null;
            }
        }

        /// <summary>目录中全部遗物定义（只读）。</summary>
        public IReadOnlyList<RelicDefinition> All => _relics;

        /// <summary>已登记遗物总数。</summary>
        public int Count => _relics.Count;

        public RelicCatalog(IReadOnlyList<RelicDefinition> relics)
        {
            if (relics == null)
            {
                throw new ArgumentNullException(nameof(relics));
            }

            var list = new List<RelicDefinition>(relics.Count);
            var byId = new Dictionary<string, RelicDefinition>(relics.Count, StringComparer.Ordinal);

            for (int i = 0; i < relics.Count; i++)
            {
                RelicDefinition relic = relics[i];
                if (relic == null)
                {
                    throw new ArgumentException("RelicCatalog cannot contain null RelicDefinition.", nameof(relics));
                }

                if (byId.ContainsKey(relic.RelicId))
                {
                    throw new ArgumentException($"Duplicate RelicId '{relic.RelicId}' in RelicCatalog.", nameof(relics));
                }

                list.Add(relic);
                byId.Add(relic.RelicId, relic);
            }

            _relics = Array.AsReadOnly(list.ToArray());
            _byId = new ReadOnlyDictionary<string, RelicDefinition>(byId);
        }

        /// <summary>按 RelicId 精确查询遗物定义。</summary>
        public bool TryGetById(string relicId, out RelicDefinition relic)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                relic = null;
                return false;
            }

            return _byId.TryGetValue(relicId.Trim(), out relic);
        }

        /// <summary>按星级筛选遗物定义（保持注册顺序）。</summary>
        public IReadOnlyList<RelicDefinition> GetByRarity(RarityTier rarity)
        {
            RarityTierUtility.Validate(rarity, nameof(rarity));

            var matched = new List<RelicDefinition>();
            for (int i = 0; i < _relics.Count; i++)
            {
                if (_relics[i].Rarity == rarity)
                {
                    matched.Add(_relics[i]);
                }
            }

            return matched.Count == 0 ? Array.Empty<RelicDefinition>() : Array.AsReadOnly(matched.ToArray());
        }

        /// <summary>返回尚未持有的遗物只读列表（保持注册顺序）。</summary>
        public IReadOnlyList<RelicDefinition> GetUnowned(IEnumerable<string> ownedRelicIds)
        {
            if (ownedRelicIds == null)
            {
                return _relics;
            }

            var ownedSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ownedRelicIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    ownedSet.Add(id.Trim());
                }
            }

            if (ownedSet.Count == 0)
            {
                return _relics;
            }

            var unowned = new List<RelicDefinition>(_relics.Count);
            for (int i = 0; i < _relics.Count; i++)
            {
                if (!ownedSet.Contains(_relics[i].RelicId))
                {
                    unowned.Add(_relics[i]);
                }
            }

            return unowned.Count == 0 ? Array.Empty<RelicDefinition>() : Array.AsReadOnly(unowned.ToArray());
        }

        /// <summary>
        /// T88：返回全部标记为 <c>eventOnly: true</c> 的事件专属遗物（如纯负面【虚无】诅咒遗物，保持注册顺序）。
        /// </summary>
        public IReadOnlyList<RelicDefinition> GetEventOnlyRelics()
        {
            return GetEventOnlyRelics(rarity: null, ownedRelicIds: null, faction: null);
        }

        /// <summary>
        /// T88：按可选星级、排除已持有 ID 集合与可选阵营筛选 <c>eventOnly: true</c> 事件专属遗物（保持注册顺序）。
        /// </summary>
        public IReadOnlyList<RelicDefinition> GetEventOnlyRelics(
            RarityTier? rarity,
            IEnumerable<string> ownedRelicIds = null,
            string faction = null)
        {
            if (rarity.HasValue)
            {
                RarityTierUtility.Validate(rarity.Value, nameof(rarity));
            }

            HashSet<string> ownedSet = null;
            if (ownedRelicIds != null)
            {
                ownedSet = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in ownedRelicIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ownedSet.Add(id.Trim());
                    }
                }
            }

            string normalizedFaction = string.IsNullOrWhiteSpace(faction) ? null : faction.Trim();
            var matched = new List<RelicDefinition>();
            for (int i = 0; i < _relics.Count; i++)
            {
                RelicDefinition relic = _relics[i];
                if (!relic.EventOnly)
                {
                    continue;
                }

                if (rarity.HasValue && relic.Rarity != rarity.Value)
                {
                    continue;
                }

                if (ownedSet != null && ownedSet.Contains(relic.RelicId))
                {
                    continue;
                }

                if (normalizedFaction != null
                    && !StringComparer.OrdinalIgnoreCase.Equals(relic.Faction, normalizedFaction))
                {
                    continue;
                }

                matched.Add(relic);
            }

            return matched.Count == 0 ? Array.Empty<RelicDefinition>() : Array.AsReadOnly(matched.ToArray());
        }

        /// <summary>
        /// T88：从符合条件的 <c>eventOnly: true</c> 事件专属遗物池中确定性抽取 1 件（池空时返回 null）。
        /// </summary>
        public RelicDefinition RollEventOnlyRelic(
            IRandomSource random,
            RarityTier? rarity = null,
            IEnumerable<string> ownedRelicIds = null,
            string faction = null)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            IReadOnlyList<RelicDefinition> candidates = GetEventOnlyRelics(rarity, ownedRelicIds, faction);
            if (candidates.Count == 0)
            {
                return null;
            }

            int index = candidates.Count == 1 ? 0 : random.NextInclusive(0, candidates.Count - 1);
            return candidates[index];
        }

        /// <summary>创建内置 32 件默认只读遗物目录（14 件 1星 + 11 件 2星 + 7 件 3星，含 6 件虚无事件专属与 1 件彩蛋专属遗物，与磁盘 JSON 100% 对齐）。</summary>
        public static RelicCatalog CreateDefault()
        {
            var relics = new[]
            {
                // ---- 1星遗物（12 件：100% 标准词条 triggerEffects） ----
                new RelicDefinition(
                    relicId: "relic_star_compass",
                    displayName: "星轨罗盘",
                    description: "校准星阵坐标，开战时全队获得【攻击提升-4】与【速度提升-2】。",
                    effectTag: "【攻击提升-4】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "star_compass_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-4】",
                            value: 4),
                        new RelicEffectEntry(
                            effectId: "star_compass_spd_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度提升-2】",
                            value: 2)
                    },
                    loreText: "昔日航道测绘艇上的辅助定向仪。虽无法替代主星盘，却仍能在裂隙噪声里勉强指认出尚未偏移的短跃迁坐标。",
                    loreTag: "LORE_BEACON_ECHO",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_STAR_TRACK_SCOUT",
                    eventThreadId: "THREAD_BROKEN_SPINDLE"),

                new RelicDefinition(
                    relicId: "relic_aegis_prism",
                    displayName: "棱光护符",
                    description: "折射前线炮火，开战时全队获得【防御提升-4】与【护盾-15】。",
                    effectTag: "【防御提升-4】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "aegis_prism_def_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御提升-4】",
                            value: 4),
                        new RelicEffectEntry(
                            effectId: "aegis_prism_shield",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【护盾-15】",
                            value: 15)
                    },
                    loreText: "由旧星枢观测台边缘切割下的折光棱晶片，表面刻有极细的拓扑纹路，能将正面袭来的粒子流偏转成无害的冷光。",
                    loreTag: "LORE_SUPPLY_CACHE",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: "THREAD_GOLDEN_BASTION"),

                new RelicDefinition(
                    relicId: "relic_vanguard_emblem",
                    displayName: "先锋徽记",
                    description: "强化前哨阵型韧性，开战时全队获得【格挡强化-10】与【生命提升-10】。",
                    effectTag: "【格挡强化-10】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "block_rate_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【格挡强化-10】",
                            value: 10),
                        new RelicEffectEntry(
                            effectId: "vanguard_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-10】",
                            value: 10)
                    },
                    loreText: "失事护航舰舰首剥落的合金铭牌，编号早已被裂隙抹平，唯独边缘仍保持着撞击瞬间的冷硬折角。",
                    loreTag: "LORE_OUTPOST_PERIMETER",
                    faction: "rift_remnants",
                    originTag: "ORIGIN_RIFT_WRECKAGE",
                    eventThreadId: "THREAD_GOLDEN_BASTION"),

                new RelicDefinition(
                    relicId: "relic_pulse_capacitor",
                    displayName: "脉冲电容",
                    description: "蓄积高频冲击波，开战时全队获得【破击提升-10】与【速度提升-3】。",
                    effectTag: "【破击提升-10】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "pierce_rate_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【破击提升-10】",
                            value: 10),
                        new RelicEffectEntry(
                            effectId: "pulse_speed_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度提升-3】",
                            value: 3)
                    },
                    loreText: "旧星轨中继站的高频储能管。它发出单调的蜂鸣，提醒着持有者：在一切停摆的深空里，慢半拍就意味着永久静默。",
                    loreTag: "LORE_RIFT_BLOCKADE",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_STAR_TRACK_SCOUT",
                    eventThreadId: "THREAD_DRIFTING_WIND"),

                new RelicDefinition(
                    relicId: "relic_alloy_plate",
                    displayName: "星舰蒙皮片",
                    description: "开战时全队获得【防御提升-3】。",
                    effectTag: "【防御提升-3】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "alloy_plate_def_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御提升-3】",
                            value: 3)
                    },
                    loreText: "失事护航舰外壳上裁下的复合合金薄片，虽有划痕，仍能挡下零碎粒子冲击。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_RIFT_WRECKAGE",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_baffle_sheet",
                    displayName: "阻尼衬板",
                    description: "开战时全队获得【固伤降低-2】。",
                    effectTag: "【固伤降低-2】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "baffle_sheet_flat_dmg_down",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【固伤降低-2】",
                            value: 2)
                    },
                    loreText: "夹在星御发生器背面的吸震薄板，用来吞掉多余的共振抖动。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_bearing_ring",
                    displayName: "低阻轴承环",
                    description: "开战时全队获得【速度提升-2】。",
                    effectTag: "【速度提升-2】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "bearing_ring_spd_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度提升-2】",
                            value: 2)
                    },
                    loreText: "几乎不存在摩擦损耗的磁浮轴承，让每次相位切换都快出极细微的一拍。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_STAR_TRACK_SCOUT",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_brass_pinion",
                    displayName: "校准小齿轮",
                    description: "开战时全队获得【攻击提升-3】。",
                    effectTag: "【攻击提升-3】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "brass_pinion_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-3】",
                            value: 3)
                    },
                    loreText: "从旧星轨哨站脱落的精密传动齿，刃口仍保留着出厂时的冷光。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_OUTPOST_GARRISON",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_bulkhead_brace",
                    displayName: "舱壁支撑栓",
                    description: "开战时全队获得【生命提升-5】。",
                    effectTag: "【生命提升-5】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "bulkhead_brace_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-5】",
                            value: 5)
                    },
                    loreText: "曾固定在微型驿站承重梁上的六角钢栓，简单、笨重、从不出错。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_capacitor_fuse",
                    displayName: "备燃保险丝",
                    description: "开战时全队获得【伤害提升-5】。",
                    effectTag: "【伤害提升-5】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "capacitor_fuse_dmg_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-5】",
                            value: 5)
                    },
                    loreText: "串联在能量回路末端的旧式限流件，短接后能勉强榨出多一丝输出。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_SOLAR_FORGE",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_coolant_cell",
                    displayName: "微型冷却管",
                    description: "开战时全队获得【护盾-25】。",
                    effectTag: "【护盾-25】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "coolant_cell_shield",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【护盾-25】",
                            value: 25)
                    },
                    loreText: "封存着淡蓝以太冷却液的短管，接入阵列后能让构体结构多支撑片刻。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_ETHER_CONDUIT",
                    eventThreadId: null),

                new RelicDefinition(
                    relicId: "relic_focus_shard",
                    displayName: "碎光准星",
                    description: "开战时敌方全体获得【防御降低-4】。",
                    effectTag: "【防御降低-4】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "focus_shard_def_down",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveEnemies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御降低-4】",
                            value: 4)
                    },
                    loreText: "退役炮台遗落的机械光学准星，镜片边缘缺了一角，但校准线依旧笔直。",
                    loreTag: "LORE_SUPPLY_DRIFT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_RIFT_WRECKAGE",
                    eventThreadId: null),

                // ---- 2星遗物（9 件：100% 标准词条 triggerEffects） ----
                new RelicDefinition(
                    relicId: "relic_solar_core",
                    displayName: "耀星核心",
                    description: "点燃星核增幅，开战时全队获得【伤害提升-12】与【攻击提升-6】。",
                    effectTag: "【伤害提升-12】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "damage_up_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-12】",
                            value: 12),
                        new RelicEffectEntry(
                            effectId: "solar_core_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-6】",
                            value: 6)
                    },
                    loreText: "原本在恒星钟盘约束下稳定燃烧的微型恒星种子。失去轨道节流后，它开始向四周持续辐射高热与白光，随时可能灼穿承载它的船体。",
                    loreTag: "LORE_GEAR_RUINS_FINALE",
                    faction: "clockwork_overmind",
                    originTag: "ORIGIN_SOLAR_FORGE",
                    eventThreadId: "THREAD_BROKEN_SPINDLE"),

                new RelicDefinition(
                    relicId: "relic_bastion_heart",
                    displayName: "铁穹之心",
                    description: "展开恒星力场，开战时全队获得【受伤降低-12】与【防御提升-5】。",
                    effectTag: "【受伤降低-12】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "damage_taken_down",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤降低-12】",
                            value: 12),
                        new RelicEffectEntry(
                            effectId: "bastion_heart_def_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御提升-5】",
                            value: 5)
                    },
                    loreText: "前代星海为抵御超新星余波而铸造的微型引力炉心，在主轴断裂时被强行从哨站底座剥离。它只记得一个指令：在彻底熄灭前，把几何护壁张开到极限。",
                    loreTag: "LORE_SUPPLY_CACHE",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: "THREAD_GOLDEN_BASTION"),

                new RelicDefinition(
                    relicId: "relic_shatter_lens",
                    displayName: "裂星目镜",
                    description: "锁定敌方核心弱点，开战时全队获得【暴击提升-15】、【暴伤提升-20】与【攻击提升-3】。",
                    effectTag: "【暴击提升-15】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "crit_rate_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴击提升-15】",
                            value: 15),
                        new RelicEffectEntry(
                            effectId: "crit_damage_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴伤提升-20】",
                            value: 20),
                        new RelicEffectEntry(
                            effectId: "shatter_lens_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-3】",
                            value: 3)
                    },
                    loreText: "从废弃观测站拆解出的多棱聚焦透镜。透过它观测深空时，恒星不再是光球，而是布满应力裂纹的几何壳体——它能直接指出任何结构最脆弱的那条缝隙。",
                    loreTag: "LORE_STAR_MERCHANT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_CRYO_OBSERVATORY",
                    eventThreadId: "THREAD_FROST_MIRROR"),

                new RelicDefinition(
                    relicId: "relic_astral_siphon",
                    displayName: "星穹虹吸器",
                    description: "捕获战阵逸散星能，开战时全队获得【点数获取-1】与【生命提升-12】。",
                    effectTag: "【点数获取-1】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "astral_points_gain",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ModifyPoints,
                            keywordToken: "【点数获取-1】",
                            value: 1),
                        new RelicEffectEntry(
                            effectId: "astral_siphon_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-12】",
                            value: 12)
                    },
                    loreText: "旧钟盘用于在星轨节点间回收逸散以太的微型虹吸井。裂隙撕开后，它的过滤网早已失效，如今连时空断层里的残响与余波也会一并抽入核心。",
                    loreTag: "LORE_GEAR_RUINS_FINALE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_CLOCKWORK_EXILE",
                    eventThreadId: "THREAD_BROKEN_SPINDLE"),

                new RelicDefinition(
                    relicId: "relic_astrolabe_shard",
                    displayName: "星盘·碎片",
                    description: "残存主星盘频段，开战时全队获得【伤害提升-8】、【攻击提升-4】与【生命提升-10】。",
                    effectTag: "【伤害提升-8】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "astrolabe_shard_dmg_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-8】",
                            value: 8),
                        new RelicEffectEntry(
                            effectId: "astrolabe_shard_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-4】",
                            value: 4),
                        new RelicEffectEntry(
                            effectId: "astrolabe_shard_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-10】",
                            value: 10)
                    },
                    loreText: "主星盘在主轴断裂瞬间崩解出的高维残片，外壳仍残留着微弱的基准频段与断裂瞬间的报错校验码。",
                    loreTag: "LORE_SPINDLE_ECHO",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_CLOCKWORK_EXILE",
                    eventThreadId: "THREAD_BROKEN_SPINDLE",
                    bossOnly: true),

                new RelicDefinition(
                    relicId: "relic_drift_chronometer",
                    displayName: "慢行时计",
                    description: "开战时全队获得【速度提升-4】；第 1 个大回合开始时全队获得【受伤降低-10】。",
                    effectTag: "【受伤降低-10】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "drift_chrono_spd_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度提升-4】",
                            value: 4),
                        new RelicEffectEntry(
                            effectId: "drift_chrono_r1_guard",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤降低-10】",
                            value: 10,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundEquals"] = "1"
                            })
                    },
                    loreText: "一块比星盘慢了四十七年的机械怀表，指针停在断裂前的那一秒，却在虚无逼近时反而比电子钟更可靠。",
                    loreTag: "LORE_BEACON_ECHO",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_STAR_TRACK_SCOUT",
                    eventThreadId: "THREAD_DRIFTING_WIND"),

                new RelicDefinition(
                    relicId: "relic_ether_vial",
                    displayName: "冷凝以太瓶",
                    description: "开战时全队获得【生命提升-8】；触发元素反应时全队获得【生命恢复-4】（每回合限 1 次）。",
                    effectTag: "【生命恢复-4】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "ether_vial_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-8】",
                            value: 8),
                        new RelicEffectEntry(
                            effectId: "ether_vial_reaction_heal",
                            trigger: CombatTriggerTiming.OnElementReaction,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命恢复-4】",
                            value: 4,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["maxTriggersPerRound"] = "1"
                            })
                    },
                    loreText: "密封在厚重玻璃管里的纯净液态以太，是恒星钟盘尚未崩解时的最后一批标准样本。",
                    loreTag: "LORE_SUPPLY_CACHE",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_ETHER_CONDUIT",
                    eventThreadId: "THREAD_FROST_MIRROR"),

                new RelicDefinition(
                    relicId: "relic_merchant_seal",
                    displayName: "渡星暗印",
                    description: "开战时全队获得【暴击提升-10】、【攻击提升-3】与【速度提升-2】。",
                    effectTag: "【暴击提升-10】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "merchant_seal_crit",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴击提升-10】",
                            value: 10),
                        new RelicEffectEntry(
                            effectId: "merchant_seal_atk_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击提升-3】",
                            value: 3),
                        new RelicEffectEntry(
                            effectId: "merchant_seal_spd_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度提升-2】",
                            value: 2)
                    },
                    loreText: "游走于星轨夹缝间的回收商船签发的匿名通行印记，表面没有文字，只在靠近旧纪元残骸时发出微弱震动。",
                    loreTag: "LORE_STAR_MERCHANT",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_CRYO_OBSERVATORY",
                    eventThreadId: "THREAD_FROST_MIRROR"),

                new RelicDefinition(
                    relicId: "relic_spark_ember",
                    displayName: "余温燃料棒",
                    description: "开战时全队获得【防御提升-2】与【生命提升-10】，我方前排获得【灵盾-12】。",
                    effectTag: "【灵盾-12】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "spark_ember_def_up",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御提升-2】",
                            value: 2),
                        new RelicEffectEntry(
                            effectId: "spark_ember_hp_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【生命提升-10】",
                            value: 10),
                        new RelicEffectEntry(
                            effectId: "spark_ember_front_shield",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.FrontRowAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【灵盾-12】",
                            value: 12)
                    },
                    loreText: "从濒临断电的微型驿站反应堆中抽出的备用棒芯，仅剩微弱余热，却足以在深空寒夜里多校准一次星御。",
                    loreTag: "LORE_STARFIRE_STATION",
                    faction: "star_track_neutrals",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: "THREAD_GOLDEN_BASTION"),

                // ---- 3星特殊机制遗物（4 件，保留特殊机制定位，零裸 passiveStatBonus） ----
                new RelicDefinition(
                    relicId: "relic_void_pendulum",
                    displayName: "虚无摆锤",
                    description: "【时间赊欠】前 2 个大回合开始时，全队获得【点数获取-1】与【伤害提升-18】；第 3 个大回合开始时，全队承受 12% 最大生命的无视护盾反噬并触发【点数降低-1】。",
                    effectTag: "【时间赊欠】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "debt_early_points",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ModifyPoints,
                            keywordToken: "【点数获取-1】",
                            value: 1,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundMin"] = "1",
                                ["roundMax"] = "2"
                            }),
                        new RelicEffectEntry(
                            effectId: "debt_early_dmg_up",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-18】",
                            value: 18,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundMin"] = "1",
                                ["roundMax"] = "2"
                            }),
                        new RelicEffectEntry(
                            effectId: "debt_round3_backlash_hp",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.DealDamagePercent,
                            value: 0.12,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundEquals"] = "3",
                                ["bypassShield"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "debt_round3_backlash_points",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ModifyPoints,
                            keywordToken: "【点数降低-1】",
                            value: -1,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundEquals"] = "3"
                            })
                    },
                    loreText: "从寂静观测台深处坠落的失准钟摆。它早已不再按星海节拍摆动，而是向着虚无蔓延的方向缓缓倾斜；每次挥动，都会从现实里赊走一毫秒的确定性。",
                    loreTag: "LORE_OBSERVATORY_FINALE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_OBSERVATORY_CORE",
                    eventThreadId: "THREAD_BROKEN_SPINDLE",
                    specialMechanismTag: "【时间赊欠】"),

                new RelicDefinition(
                    relicId: "relic_cancerous_corona",
                    displayName: "畸变日冕",
                    description: "【异常增殖】每当触发元素反应后（每回合最多 2 次），对受击者十字相邻敌方造成 8% 最大生命伤害，并使全队获得【战役激增-6】；代价是开战时我方全体承受【受伤提升-10】。",
                    effectTag: "【异常增殖】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "corona_reaction_splash",
                            trigger: CombatTriggerTiming.OnElementReaction,
                            targetScope: CombatTargetSelector.TargetAdjacent,
                            effectType: RelicEffectType.DealDamagePercent,
                            value: 0.08,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["maxTriggersPerRound"] = "2",
                                ["triggerSideFilter"] = "PlayerAttacker"
                            }),
                        new RelicEffectEntry(
                            effectId: "corona_reaction_surge",
                            trigger: CombatTriggerTiming.OnElementReaction,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【战役激增-6】",
                            value: 6,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["maxTriggersPerRound"] = "2",
                                ["triggerSideFilter"] = "PlayerAttacker"
                            }),
                        new RelicEffectEntry(
                            effectId: "corona_drawback_vuln",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤提升-10】",
                            value: 10)
                    },
                    loreText: "从失控增殖的天体残骸上剥离的结晶冠冕。它在没有恒星引力的地方仍像癌变组织一样缓慢生长，用冰冷的辉光吞噬并复制周围的一切以太波动。",
                    loreTag: "LORE_RIFT_HEART_FINALE",
                    faction: "rift_remnants",
                    originTag: "ORIGIN_RIFT_HEART",
                    eventThreadId: "THREAD_DRIFTING_WIND",
                    specialMechanismTag: "【异常增殖】"),

                new RelicDefinition(
                    relicId: "relic_echo_blackbox",
                    displayName: "分意识黑匣",
                    description: "【逆时校盾】开战时赋予我方前排【死亡复生-30】；每场战斗我方首次濒临阵亡时，立即为全体存活友方施加【灵盾-25】并赋予【点数储备】。",
                    effectTag: "【逆时校盾】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "blackbox_front_revive",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.FrontRowAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【死亡复生-30】",
                            value: 30),
                        new RelicEffectEntry(
                            effectId: "blackbox_crisis_shield",
                            trigger: CombatTriggerTiming.OnBeforeDeath,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.AddShieldPercent,
                            keywordToken: "【灵盾-25】",
                            value: 0.25,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["maxTriggersPerBattle"] = "1",
                                ["triggerSideFilter"] = "PlayerOnly"
                            }),
                        new RelicEffectEntry(
                            effectId: "blackbox_crisis_point_reserve",
                            trigger: CombatTriggerTiming.OnBeforeDeath,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【点数储备】",
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["maxTriggersPerBattle"] = "1",
                                ["triggerSideFilter"] = "PlayerOnly"
                            })
                    },
                    loreText: "主轴断裂时被一并抛射出的破损备份匣，内部封存着无数个未能醒来、或已化作星尘的执棋人分意识留下的最后一条校准日志。",
                    loreTag: "LORE_STARFIRE_STATION",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_AEGIS_FOUNDRY",
                    eventThreadId: "THREAD_GOLDEN_BASTION",
                    specialMechanismTag: "【逆时校盾】"),

                new RelicDefinition(
                    relicId: "relic_astrolabe_core",
                    displayName: "星盘",
                    description: "【基准同频】开战时全队获得【点数获取-1】与【灵盾-12】；每个大回合开始时全队获得【伤害提升-10】，第 4 个大回合起每回合承受 6% 最大生命的无视护盾误差反噬。",
                    effectTag: "【基准同频】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "astrolabe_core_points",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ModifyPoints,
                            keywordToken: "【点数获取-1】",
                            value: 1),
                        new RelicEffectEntry(
                            effectId: "astrolabe_core_shield",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.AddShieldPercent,
                            keywordToken: "【灵盾-12】",
                            value: 0.12),
                        new RelicEffectEntry(
                            effectId: "astrolabe_core_round_dmg",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-10】",
                            value: 10),
                        new RelicEffectEntry(
                            effectId: "astrolabe_core_error_backlash",
                            trigger: CombatTriggerTiming.OnFullRoundStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.DealDamagePercent,
                            value: 0.06,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["roundMin"] = "4",
                                ["bypassShield"] = "true"
                            })
                    },
                    loreText: "曾用以调度整片星海的完整核心终端。金属表面冰冷如镜，却在每一次对齐星轨时悄然吸收了无法清除的误差。",
                    loreTag: "LORE_SPINDLE_ECHO",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_CLOCKWORK_EXILE",
                    eventThreadId: "THREAD_BROKEN_SPINDLE",
                    specialMechanismTag: "【基准同频】",
                    bossOnly: true),

                // ---- T88 EventOnly 纯负面【虚无】遗物（6 件：1★x2 + 2★x2 + 3★x2，严格隔离出常规商店/奖励池） ----
                new RelicDefinition(
                    relicId: "relic_void_rust_vane",
                    displayName: "锈蚀风标",
                    description: "开战时，我方全体承受【攻击降低-12】（虚无诅咒，可被融合逆转为正面增益）。",
                    effectTag: "【攻击降低-12】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_rust_vane_atk_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【攻击降低-12】",
                            value: 12,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "曾立于寂静哨塔顶端的星风指示器，如今已被虚无尘埃蚀得卡死。它指向的不再是航向，而是锋芒逐渐钝化的方向。",
                    loreTag: "LORE_VOID_CURSE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_VOID_RIFT",
                    specialMechanismTag: "【虚无诅咒】",
                    eventOnly: true),
                new RelicDefinition(
                    relicId: "relic_void_cracked_buckle",
                    displayName: "裂纹带扣",
                    description: "开战时，我方全体承受【防御降低-15】与【格挡削弱-12】（虚无诅咒，可被融合逆转为正面增益）。",
                    effectTag: "【防御降低-15】",
                    rarity: RarityTier.OneStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_cracked_buckle_def_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【防御降低-15】",
                            value: 15,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "void_cracked_buckle_block_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【格挡削弱-12】",
                            value: 12,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "从失事护航舰残骸里拾得的护甲锁扣，暗纹沿裂隙渗入金属纹理。扣上它的那一刻，整条防线都仿佛提前松脱了一环。",
                    loreTag: "LORE_VOID_CURSE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_VOID_RIFT",
                    specialMechanismTag: "【虚无诅咒】",
                    eventOnly: true),
                new RelicDefinition(
                    relicId: "relic_void_dull_prism",
                    displayName: "晦暗棱镜",
                    description: "开战时，我方全体承受【暴击降低-18】与【暴伤降低-20】（虚无诅咒，可被融合逆转为正面增益）。",
                    effectTag: "【暴击降低-18】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_dull_prism_crit_rate_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴击降低-18】",
                            value: 18,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "void_dull_prism_crit_dmg_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴伤降低-20】",
                            value: 20,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "被寂静观测台遗弃的浑浊分光晶体，本应聚焦星辉的折射面反将锐利的光束拆散成灰雾，使每一次要害打击都失却准星。",
                    loreTag: "LORE_VOID_CURSE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_OBSERVATORY_CORE",
                    specialMechanismTag: "【虚无诅咒】",
                    eventOnly: true),
                new RelicDefinition(
                    relicId: "relic_void_leaden_sandglass",
                    displayName: "铅封沙漏",
                    description: "开战时，我方全体承受【速度降低-15】与【疗愈衰减-20】（虚无诅咒，可被融合逆转为正面增益）。",
                    effectTag: "【速度降低-15】",
                    rarity: RarityTier.TwoStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_leaden_sandglass_spd_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【速度降低-15】",
                            value: 15,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "void_leaden_sandglass_heal_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【疗愈衰减-20】",
                            value: 20,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "以铅液彻底焊死的计时器，玻璃壁内沉重的灰砂几乎不再坠落。它让脚步与伤口的愈合一同陷入迟滞的泥淖。",
                    loreTag: "LORE_VOID_CURSE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_OBSERVATORY_CORE",
                    specialMechanismTag: "【虚无诅咒】",
                    eventOnly: true),
                new RelicDefinition(
                    relicId: "relic_void_abyss_shackle",
                    displayName: "归墟枷锁",
                    description: "【虚无重枷】开战时，我方全体承受【受伤提升-20】与【伤害降低-18】（可被融合逆转为正面增益）。",
                    effectTag: "【虚无重枷】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_abyss_shackle_dmg_taken_up",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤提升-20】",
                            value: 20,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "void_abyss_shackle_dmg_down",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害降低-18】",
                            value: 18,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "自归墟边缘打捞出的暗银重枷，没有锁孔，却能死死箍住星能流转的脉络；唯有通晓逆相之法者，方能借其反力破局。",
                    loreTag: "LORE_OBSERVATORY_FINALE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_ABYSS_VAULT",
                    specialMechanismTag: "【虚无重枷】",
                    eventOnly: true),
                new RelicDefinition(
                    relicId: "relic_void_hollow_lens",
                    displayName: "空洞星镜",
                    description: "【虚无重枷】开战时，我方全体承受【暴击乏力-18】与【破击乏力-18】（可被融合逆转为正面增益）。",
                    effectTag: "【虚无重枷】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "void_hollow_lens_crit_fatigue",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴击乏力-18】",
                            value: 18,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            }),
                        new RelicEffectEntry(
                            effectId: "void_hollow_lens_pierce_fatigue",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【破击乏力-18】",
                            value: 18,
                            extraParams: new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["mechanic"] = "VoidInvertibleDebuff",
                                ["invertibleByFuse"] = "true"
                            })
                    },
                    loreText: "镜面中央坍缩成无底黑斑的古星象仪目镜。直视它的人会感到决胜与贯甲的锋意被悄然抽空，直到虚无反转的那一瞬。",
                    loreTag: "LORE_OBSERVATORY_FINALE",
                    faction: "oblivion_arbiter",
                    originTag: "ORIGIN_ABYSS_VAULT",
                    specialMechanismTag: "【虚无重枷】",
                    eventOnly: true),
                // ---- 彩蛋专属 3★ 遗物（仅可由 ROOM_EVT_作者的祝福II 发放，严格隔离于常规商店与奖励随机池） ----
                new RelicDefinition(
                    relicId: "relic_ultimate",
                    displayName: "究极",
                    description: "开场时，给所有己方角色【受伤降低-60】【伤害提升-100】【暴击提升-100】【暴伤提升-100】【灵盾-100】。",
                    effectTag: "【究极】",
                    rarity: RarityTier.ThreeStar,
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "ultimate_dmg_reduction",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤降低-60】",
                            value: 60),
                        new RelicEffectEntry(
                            effectId: "ultimate_dmg_up",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-100】",
                            value: 100),
                        new RelicEffectEntry(
                            effectId: "ultimate_crit_rate",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴击提升-100】",
                            value: 100),
                        new RelicEffectEntry(
                            effectId: "ultimate_crit_dmg",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【暴伤提升-100】",
                            value: 100),
                        new RelicEffectEntry(
                            effectId: "ultimate_spirit_shield",
                            isEnabled: true,
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【灵盾-100】",
                            value: 100)
                    },
                    loreText: "一枚根本不该存在于星盘账册里的白金色砝码，背面用极小的字体刻着一行字：测试用，正式上线前记得删掉。",
                    loreTag: "LORE_EASTER_EGG",
                    faction: "star_compass_accord",
                    originTag: "ORIGIN_AUTHOR_CONSOLE",
                    eventThreadId: null,
                    specialMechanismTag: "【究极】",
                    easterEggOnly: true)
            };

            return new RelicCatalog(relics);
        }
    }

    /// <summary>
    /// 单局已持有遗物只读集合容器（严格防重复获取、提供基础属性聚合）。
    /// </summary>
    public sealed class RelicInventory
    {
        private readonly List<RelicDefinition> _ownedRelics = new List<RelicDefinition>();
        private readonly HashSet<string> _ownedIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>当前已持有遗物只读快照（按获取顺序）。</summary>
        public IReadOnlyList<RelicDefinition> OwnedRelics => Array.AsReadOnly(_ownedRelics.ToArray());

        /// <summary>当前已持有遗物 ID 只读列表。</summary>
        public IReadOnlyList<string> OwnedRelicIds
        {
            get
            {
                if (_ownedRelics.Count == 0)
                {
                    return Array.Empty<string>();
                }

                var ids = new string[_ownedRelics.Count];
                for (int i = 0; i < _ownedRelics.Count; i++)
                {
                    ids[i] = _ownedRelics[i].RelicId;
                }

                return Array.AsReadOnly(ids);
            }
        }

        /// <summary>已持有遗物数量。</summary>
        public int Count => _ownedRelics.Count;

        /// <summary>查询是否已持有指定遗物。</summary>
        public bool Contains(string relicId)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                return false;
            }

            return _ownedIds.Contains(relicId.Trim());
        }

        /// <summary>按 RelicId 查询已持有遗物定义；未持有时返回 false。</summary>
        public bool TryGetOwned(string relicId, out RelicDefinition relic)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                relic = null;
                return false;
            }

            string trimmed = relicId.Trim();
            for (int i = 0; i < _ownedRelics.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_ownedRelics[i].RelicId, trimmed))
                {
                    relic = _ownedRelics[i];
                    return true;
                }
            }

            relic = null;
            return false;
        }

        /// <summary>尝试追加遗物；若已持有相同 RelicId 则返回 false 且不重复添加。</summary>
        public bool TryAdd(RelicDefinition relic)
        {
            if (relic == null)
            {
                throw new ArgumentNullException(nameof(relic));
            }

            if (!_ownedIds.Add(relic.RelicId))
            {
                return false;
            }

            _ownedRelics.Add(relic);
            return true;
        }

        /// <summary>
        /// 按原 RelicId 原地替换为强化后的遗物实例（保持获取顺序与防重复 ID 契约）；
        /// 未持有目标或 replacement.RelicId 不一致时返回 false。
        /// </summary>
        public bool TryReplace(string relicId, RelicDefinition replacement)
        {
            if (replacement == null)
            {
                throw new ArgumentNullException(nameof(replacement));
            }

            if (string.IsNullOrWhiteSpace(relicId))
            {
                return false;
            }

            string trimmed = relicId.Trim();
            if (!StringComparer.Ordinal.Equals(trimmed, replacement.RelicId))
            {
                return false;
            }

            for (int i = 0; i < _ownedRelics.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_ownedRelics[i].RelicId, trimmed))
                {
                    _ownedRelics[i] = replacement;
                    return true;
                }
            }

            return false;
        }

        /// <summary>聚合全部已持有遗物的常驻基础属性加成。</summary>
        public StatBonus ComputeTotalStatBonus()
        {
            if (_ownedRelics.Count == 0)
            {
                return default;
            }

            int attackFlat = 0;
            int defenseFlat = 0;
            double speedPercent = 0.0;
            double maxHpPercent = 0.0;
            double attackPercent = 0.0;
            int maxHpFlat = 0;
            int speedFlat = 0;
            int damageReductionFlat = 0;
            int armorPierceFlat = 0;

            for (int i = 0; i < _ownedRelics.Count; i++)
            {
                StatBonus bonus = _ownedRelics[i].PassiveStatBonus;
                attackFlat += bonus.AttackFlat;
                defenseFlat += bonus.DefenseFlat;
                speedPercent += bonus.SpeedPercent;
                maxHpPercent += bonus.MaxHpPercent;
                attackPercent += bonus.AttackPercent;
                maxHpFlat += bonus.MaxHpFlat;
                speedFlat += bonus.SpeedFlat;
                damageReductionFlat += bonus.DamageReductionFlat;
                armorPierceFlat += bonus.ArmorPierceFlat;
            }

            return new StatBonus(
                attackFlat,
                defenseFlat,
                speedPercent,
                maxHpPercent,
                attackPercent,
                maxHpFlat,
                speedFlat,
                damageReductionFlat,
                armorPierceFlat);
        }

        /// <summary>清空当前局已持有遗物。</summary>
        public void Clear()
        {
            _ownedRelics.Clear();
            _ownedIds.Clear();
        }
    }
}
