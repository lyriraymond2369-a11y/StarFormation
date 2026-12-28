using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Relic
{
    /// <summary>
    /// 只读遗物目录（首批 8 件遗物：4 件 2星 + 4 件 3星，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class RelicCatalog
    {
        private static readonly object DefaultLock = new object();
        private static readonly RelicCatalog DefaultInstance = CreateDefault();
        private static RelicCatalog _injectedDefault;

        private readonly IReadOnlyList<RelicDefinition> _relics;
        private readonly IReadOnlyDictionary<string, RelicDefinition> _byId;

        /// <summary>默认只读遗物目录单例（优先返回已注入的外部 JSON 目录，否则回退内置 8 件默认遗物）。</summary>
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

        /// <summary>清除外部注入默认目录，回退内置 8 件默认遗物（主要用于测试隔离）。</summary>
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

        /// <summary>创建首批 8 件默认只读遗物目录（4 件 2星 + 4 件 3星，词条全部对齐 KeywordCatalog）。</summary>
        public static RelicCatalog CreateDefault()
        {
            var relics = new[]
            {
                // ---- 2星遗物（4 件） ----
                new RelicDefinition(
                    relicId: "relic_star_compass",
                    displayName: "星轨罗盘",
                    description: "校准星阵坐标，全队获得【攻击提升-4】与速度 +2。",
                    effectTag: "【攻击提升-4】",
                    rarity: RarityTier.TwoStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 4,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 0,
                        speedFlat: 2,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0)),

                new RelicDefinition(
                    relicId: "relic_aegis_prism",
                    displayName: "棱光护符",
                    description: "折射前线炮火，全队获得【防御提升-4】与最大生命 +15。",
                    effectTag: "【防御提升-4】",
                    rarity: RarityTier.TwoStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 0,
                        defenseFlat: 4,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 15,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0)),

                new RelicDefinition(
                    relicId: "relic_vanguard_emblem",
                    displayName: "先锋徽记",
                    description: "强化前哨阵型韧性，全队获得【格挡强化-10】与最大生命 +20。",
                    effectTag: "【格挡强化-10】",
                    rarity: RarityTier.TwoStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 0,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 20,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "block_rate_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【格挡强化-10】",
                            value: 10)
                    }),

                new RelicDefinition(
                    relicId: "relic_pulse_capacitor",
                    displayName: "脉冲电容",
                    description: "蓄积高频冲击波，全队获得【破击提升-10】与速度 +3。",
                    effectTag: "【破击提升-10】",
                    rarity: RarityTier.TwoStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 0,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 0,
                        speedFlat: 3,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "pierce_rate_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【破击提升-10】",
                            value: 10)
                    }),

                // ---- 3星遗物（4 件） ----
                new RelicDefinition(
                    relicId: "relic_solar_core",
                    displayName: "耀星核心",
                    description: "点燃星核增幅，全队获得【伤害提升-12】与【攻击提升-6】。",
                    effectTag: "【伤害提升-12】",
                    rarity: RarityTier.ThreeStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 6,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 0,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "damage_up_boost",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【伤害提升-12】",
                            value: 12)
                    }),

                new RelicDefinition(
                    relicId: "relic_bastion_heart",
                    displayName: "铁穹之心",
                    description: "展开恒星力场，全队获得【受伤降低-12】与【防御提升-5】。",
                    effectTag: "【受伤降低-12】",
                    rarity: RarityTier.ThreeStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 0,
                        defenseFlat: 5,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 0,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "damage_taken_down",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ApplyKeywordStatus,
                            keywordToken: "【受伤降低-12】",
                            value: 12)
                    }),

                new RelicDefinition(
                    relicId: "relic_shatter_lens",
                    displayName: "裂星目镜",
                    description: "锁定敌方核心弱点，全队获得【暴击提升-15】与【暴伤提升-20】。",
                    effectTag: "【暴击提升-15】",
                    rarity: RarityTier.ThreeStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 3,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 0,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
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
                            value: 20)
                    }),

                new RelicDefinition(
                    relicId: "relic_astral_siphon",
                    displayName: "星穹虹吸器",
                    description: "捕获战阵逸散星能，强化全队【点数获取-1】节奏并提升最大生命 +25。",
                    effectTag: "【点数获取-1】",
                    rarity: RarityTier.ThreeStar,
                    passiveStatBonus: new StatBonus(
                        attackFlat: 0,
                        defenseFlat: 0,
                        speedPercent: 0.0,
                        maxHpPercent: 0.0,
                        attackPercent: 0.0,
                        maxHpFlat: 25,
                        speedFlat: 0,
                        damageReductionFlat: 0,
                        armorPierceFlat: 0),
                    triggerEffects: new[]
                    {
                        new RelicEffectEntry(
                            effectId: "astral_points_gain",
                            trigger: CombatTriggerTiming.OnBattleStart,
                            targetScope: CombatTargetSelector.AllAliveAllies,
                            effectType: RelicEffectType.ModifyPoints,
                            keywordToken: "【点数获取-1】",
                            value: 1)
                    })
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
