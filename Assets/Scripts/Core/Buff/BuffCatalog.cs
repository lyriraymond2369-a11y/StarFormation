using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 默认永久 Buff 池目录（共 18 个独立可抽取 Buff）：
    /// 完整保留 T06 既有 5 个 Buff，并覆盖基础数值、列主序站位协同（前/中/后排）、条件节奏与破防战意 4 大流派。
    /// </summary>
    public static class BuffCatalog
    {
        private static readonly object DefaultLock = new object();
        private static IReadOnlyList<BuffDefinition> _injectedDefaultPool;

        /// <summary>是否存在外部注入的默认 Buff 池。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefaultPool != null;
                }
            }
        }

        /// <summary>注入外部 Buff 池（如 Unity Resources JSON 加载结果；允许注入空池以支持无 Buff 安全降级）。</summary>
        public static void SetDefaultPool(IReadOnlyList<BuffDefinition> pool)
        {
            if (pool == null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            if (pool.Count == 0)
            {
                lock (DefaultLock)
                {
                    _injectedDefaultPool = Array.Empty<BuffDefinition>();
                }

                return;
            }

            var copy = new BuffDefinition[pool.Count];
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                if (buff == null)
                {
                    throw new ArgumentException("Buff pool cannot contain null BuffDefinition.", nameof(pool));
                }

                if (!seenIds.Add(buff.BuffId))
                {
                    throw new ArgumentException($"Duplicate BuffId '{buff.BuffId}' in BuffCatalog pool.", nameof(pool));
                }

                copy[i] = buff;
            }

            lock (DefaultLock)
            {
                _injectedDefaultPool = Array.AsReadOnly(copy);
            }
        }

        /// <summary>清除外部注入的默认 Buff 池，回退至内置 18 个默认 Buff（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                _injectedDefaultPool = null;
            }
        }

        /// <summary>返回当前生效的默认 Buff 池（优先返回已注入的外部 JSON 池，否则返回内置 18 个默认 Buff）。</summary>
        public static IReadOnlyList<BuffDefinition> CreateDefaultPool()
        {
            lock (DefaultLock)
            {
                if (_injectedDefaultPool != null)
                {
                    return _injectedDefaultPool;
                }
            }

            return CreateBuiltInDefaultPool();
        }

        /// <summary>
        /// 返回当前生效默认 Buff 池中允许进入常规随机池的条目（严格剔除 Star3Event / FusionEx 等 allowInStandardPool == false 条目）。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> CreateStandardPool()
        {
            return FilterStandardPool(CreateDefaultPool());
        }

        /// <summary>
        /// 判断 Buff 是否允许进入常规随机奖励 / 商店 / 休整池：
        /// 必须满足 <see cref="BuffDefinition.AllowInStandardPool"/> 为 true，且显式硬排除 <see cref="BuffSeries.Void"/>
        /// （虚无系仅允许通过事件或融合专属渠道发放，即便配置误设 allowInStandardPool=true 也不会漏入常规池）。
        /// </summary>
        public static bool IsEligibleForStandardPool(BuffDefinition buff)
        {
            return buff != null
                && buff.AllowInStandardPool
                && !BuffSystem.ContainsSeries(buff, BuffSeries.Void);
        }

        /// <summary>
        /// 从指定 Buff 集合中筛选允许进入常规随机池的只读子集（满足 <see cref="IsEligibleForStandardPool"/>）。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> FilterStandardPool(IReadOnlyList<BuffDefinition> pool)
        {
            if (pool == null || pool.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            var filtered = new List<BuffDefinition>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                if (IsEligibleForStandardPool(buff))
                {
                    filtered.Add(buff);
                }
            }

            return filtered.Count == 0
                ? Array.Empty<BuffDefinition>()
                : Array.AsReadOnly(filtered.ToArray());
        }

        /// <summary>
        /// T86 纯 C# 只读筛选入口：按指定系列与阶位区间（含首尾）筛选 Buff（支持排除指定 ID，保留原池顺序）。
        /// 适用于图鉴查询、事件专属发放（如按星级范围筛选 <see cref="BuffSeries.Void"/>）等场景。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> FilterBySeries(
            IReadOnlyList<BuffDefinition> pool,
            BuffSeries series,
            BuffTier minTier = BuffTier.Star1,
            BuffTier maxTier = BuffTier.FusionEx,
            IEnumerable<string> excludeBuffIds = null)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(nameof(series), series, "Series must be a valid non-None BuffSeries.");
            }

            if (!BuffTierHelper.IsValidSeriesTier(minTier))
            {
                throw new ArgumentOutOfRangeException(nameof(minTier), minTier, "MinTier must be a valid non-None BuffTier.");
            }

            if (!BuffTierHelper.IsValidSeriesTier(maxTier))
            {
                throw new ArgumentOutOfRangeException(nameof(maxTier), maxTier, "MaxTier must be a valid non-None BuffTier.");
            }

            if (minTier > maxTier)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(minTier),
                    minTier,
                    $"MinTier ({minTier}) cannot be greater than MaxTier ({maxTier}).");
            }

            if (pool == null || pool.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            HashSet<string> excluded = BuildExcludedIdSet(excludeBuffIds);
            var filtered = new List<BuffDefinition>();
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                if (buff == null || buff.IsResonanceBuff || !BuffSystem.ContainsSeries(buff, series))
                {
                    continue;
                }

                if (buff.Tier < minTier || buff.Tier > maxTier)
                {
                    continue;
                }

                if (excluded != null && excluded.Contains(buff.BuffId))
                {
                    continue;
                }

                filtered.Add(buff);
            }

            return filtered.Count == 0
                ? Array.Empty<BuffDefinition>()
                : Array.AsReadOnly(filtered.ToArray());
        }

        /// <summary>
        /// T86 事件批量发放筛选与抽取入口（纯 C#，零引擎依赖）：
        /// 按系列、星级范围、数量、是否允许重复及可选排除 ID 列表，从指定 Buff 池抽取只读结果。
        /// 传入 <paramref name="random"/> 时按确定性随机抽取；未传时按池内原序确定性截取。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> SelectSeriesBuffsForEvent(
            IReadOnlyList<BuffDefinition> pool,
            BuffSeries series,
            int count,
            IRandomSource random = null,
            BuffTier minTier = BuffTier.Star1,
            BuffTier maxTier = BuffTier.Star2,
            bool allowDuplicates = false,
            IEnumerable<string> excludeBuffIds = null)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count cannot be negative.");
            }

            IReadOnlyList<BuffDefinition> candidates = FilterBySeries(pool, series, minTier, maxTier, excludeBuffIds);
            if (count == 0 || candidates.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            if (allowDuplicates)
            {
                var pickedWithDuplicates = new BuffDefinition[count];
                for (int i = 0; i < count; i++)
                {
                    int index = random != null
                        ? random.NextInclusive(0, candidates.Count - 1)
                        : i % candidates.Count;
                    pickedWithDuplicates[i] = candidates[index];
                }

                return Array.AsReadOnly(pickedWithDuplicates);
            }

            int targetCount = Math.Min(count, candidates.Count);
            if (random == null)
            {
                var deterministicPrefix = new BuffDefinition[targetCount];
                for (int i = 0; i < targetCount; i++)
                {
                    deterministicPrefix[i] = candidates[i];
                }

                return Array.AsReadOnly(deterministicPrefix);
            }

            var mutable = new BuffDefinition[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                mutable[i] = candidates[i];
            }

            var pickedUnique = new BuffDefinition[targetCount];
            for (int i = 0; i < targetCount; i++)
            {
                int swapIndex = random.NextInclusive(i, mutable.Length - 1);
                BuffDefinition chosen = mutable[swapIndex];
                mutable[swapIndex] = mutable[i];
                mutable[i] = chosen;
                pickedUnique[i] = chosen;
            }

            return Array.AsReadOnly(pickedUnique);
        }

        /// <summary>
        /// T86 事件批量发放便捷重载：直接从当前生效的 <see cref="CreateDefaultPool"/> 中按系列抽取。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> SelectSeriesBuffsForEvent(
            BuffSeries series,
            int count,
            IRandomSource random = null,
            BuffTier minTier = BuffTier.Star1,
            BuffTier maxTier = BuffTier.Star2,
            bool allowDuplicates = false,
            IEnumerable<string> excludeBuffIds = null)
        {
            return SelectSeriesBuffsForEvent(
                CreateDefaultPool(),
                series,
                count,
                random,
                minTier,
                maxTier,
                allowDuplicates,
                excludeBuffIds);
        }

        /// <summary>
        /// T86 事件【虚无】代价批量发放便捷入口：按星级范围、数量与是否允许重复抽取 <see cref="BuffSeries.Void"/> Buff。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> SelectVoidBuffsForEvent(
            int count,
            IRandomSource random = null,
            BuffTier minTier = BuffTier.Star1,
            BuffTier maxTier = BuffTier.Star2,
            bool allowDuplicates = false,
            IEnumerable<string> excludeBuffIds = null,
            IReadOnlyList<BuffDefinition> poolOverride = null)
        {
            return SelectSeriesBuffsForEvent(
                poolOverride ?? CreateDefaultPool(),
                BuffSeries.Void,
                count,
                random,
                minTier,
                maxTier,
                allowDuplicates,
                excludeBuffIds);
        }

        private static HashSet<string> BuildExcludedIdSet(IEnumerable<string> excludeBuffIds)
        {
            if (excludeBuffIds == null)
            {
                return null;
            }

            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in excludeBuffIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    set.Add(id.Trim());
                }
            }

            return set.Count > 0 ? set : null;
        }

        /// <summary>创建内置 18 个默认 Buff 的只读快照（不受外部注入影响）。</summary>
        public static IReadOnlyList<BuffDefinition> CreateBuiltInDefaultPool()
        {
            var pool = new List<BuffDefinition>
            {
                // ---- 1. 基础数值类（保留 T06 既有 4 个 + 新增 3 个；1星基础数值为主，百分比增幅为 2星） ----
                new BuffDefinition(
                    buffId: "buff_spd_15",
                    displayName: "星轨加速",
                    effectType: BuffEffectType.GlobalSpeedPercent,
                    value: 0.15,
                    description: "全队速度 +15%，提升开战先手优势",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_atk_6",
                    displayName: "星辉锋刃",
                    effectType: BuffEffectType.GlobalAttackFlat,
                    value: 6,
                    description: "全队获得 【攻击提升-6】",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_def_4",
                    displayName: "星盾矩阵",
                    effectType: BuffEffectType.GlobalDefenseFlat,
                    value: 4,
                    description: "全队获得 【防御提升-4】",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_hp_15",
                    displayName: "星核共鸣",
                    effectType: BuffEffectType.GlobalMaxHpPercent,
                    value: 0.18,
                    description: "全队最大生命 +18%",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_atk_pct_12",
                    displayName: "聚能增幅",
                    effectType: BuffEffectType.GlobalAttackPercent,
                    value: 0.16,
                    description: "全队获得 【攻击提升-16%】",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_hp_flat_25",
                    displayName: "生命晶格",
                    effectType: BuffEffectType.GlobalMaxHpFlat,
                    value: 32,
                    description: "全队最大生命 +32",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_spd_flat_4",
                    displayName: "脉冲引擎",
                    effectType: BuffEffectType.GlobalSpeedFlat,
                    value: 4,
                    description: "全队速度 +4",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: string.Empty,
                    rarity: RarityTier.OneStar),

                // ---- 2. 列主序站位协同类（保留 T06 紧邻协防 + 前/中/后排协同） ----
                new BuffDefinition(
                    buffId: "buff_adj_def_3",
                    displayName: "紧邻协防",
                    effectType: BuffEffectType.AdjacentDefenseFlat,
                    value: 3,
                    description: "每名上下左右相邻友军提供 【防御提升-3】（关间重摆动态重算）",
                    category: BuffCategory.FormationSynergy,
                    scopeText: "相邻友军",
                    maxStacks: 3,
                    triggerTag: "紧邻协防",
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_front_bastion",
                    displayName: "前排壁垒",
                    effectType: BuffEffectType.FrontRowDefenseFlat,
                    value: 8,
                    description: "前排（槽位 1/2/3）单位获得 【防御提升-8】，关间换位即时重算",
                    category: BuffCategory.FormationSynergy,
                    scopeText: "前排 1/2/3",
                    maxStacks: 3,
                    triggerTag: "前排壁垒",
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_mid_support",
                    displayName: "中排策应",
                    effectType: BuffEffectType.MidRowAttackFlat,
                    value: 8,
                    description: "中排（槽位 4/5/6）单位获得 【攻击提升-8】，关间换位即时重算",
                    category: BuffCategory.FormationSynergy,
                    scopeText: "中排 4/5/6",
                    maxStacks: 3,
                    triggerTag: "中排策应",
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_mid_tactics",
                    displayName: "中排调度",
                    effectType: BuffEffectType.MidRowSpeedFlat,
                    value: 4,
                    description: "中排（槽位 4/5/6）单位速度 +4，助力抢占先手",
                    category: BuffCategory.FormationSynergy,
                    scopeText: "中排 4/5/6",
                    maxStacks: 3,
                    triggerTag: "中排调度",
                    rarity: RarityTier.OneStar),

                new BuffDefinition(
                    buffId: "buff_back_volley",
                    displayName: "后排齐射",
                    effectType: BuffEffectType.BackRowAttackFlat,
                    value: 13,
                    description: "后排（槽位 7/8/9）单位获得 【攻击提升-13】，关间换位即时重算",
                    category: BuffCategory.FormationSynergy,
                    scopeText: "后排 7/8/9",
                    maxStacks: 3,
                    triggerTag: "后排齐射",
                    rarity: RarityTier.ThreeStar),

                // ---- 3. 条件触发 / 节奏类 ----
                new BuffDefinition(
                    buffId: "buff_first_strike",
                    displayName: "先手突袭",
                    effectType: BuffEffectType.FirstMoverStrikeBonus,
                    value: 15,
                    description: "第 1 大回合且我方为先手方时，我方攻击附加 +15 伤害",
                    category: BuffCategory.ConditionalRhythm,
                    scopeText: "全队",
                    maxStacks: 2,
                    triggerTag: "先手突袭",
                    rarity: RarityTier.ThreeStar),

                new BuffDefinition(
                    buffId: "buff_low_hp_guard",
                    displayName: "低血护体",
                    effectType: BuffEffectType.LowHpGuardReduction,
                    value: 8,
                    description: "我方单位当前生命 ≤ 50% 时，受击提供 【护盾-8】 减伤（最低至 0）",
                    category: BuffCategory.ConditionalRhythm,
                    scopeText: "全队",
                    maxStacks: 2,
                    triggerTag: "低血护体",
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_low_hp_counter",
                    displayName: "坚韧反击",
                    effectType: BuffEffectType.LowHpCounterAttackBonus,
                    value: 11,
                    description: "我方单位当前生命 ≤ 50% 时，攻击附加 +11 伤害",
                    category: BuffCategory.ConditionalRhythm,
                    scopeText: "全队",
                    maxStacks: 2,
                    triggerTag: "坚韧反击",
                    rarity: RarityTier.TwoStar),

                new BuffDefinition(
                    buffId: "buff_round_regen",
                    displayName: "回合续航",
                    effectType: BuffEffectType.RoundStartRegenFlat,
                    value: 10,
                    description: "每大回合开始时，存活我方回复 10 点生命（阵亡单位不回血）",
                    category: BuffCategory.ConditionalRhythm,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: "回合续航",
                    rarity: RarityTier.TwoStar),

                // ---- 4. 反制 / 破防战意类 ----
                new BuffDefinition(
                    buffId: "buff_armor_pierce",
                    displayName: "破甲锋芒",
                    effectType: BuffEffectType.ArmorPierceFlat,
                    value: 4,
                    description: "我方攻击使目标等效 【防御降低-4】（有效防御最低为 0）",
                    category: BuffCategory.ArmorBreakFervor,
                    scopeText: "全队",
                    maxStacks: 3,
                    triggerTag: "破甲锋芒",
                    rarity: RarityTier.ThreeStar),

                new BuffDefinition(
                    buffId: "buff_battle_fervor",
                    displayName: "战意叠层",
                    effectType: BuffEffectType.BattleFervorPerHit,
                    value: 2,
                    description: "我方普攻造成 >0 伤害后自身获得 【攻击提升-2】，单场最多叠加 4 层",
                    category: BuffCategory.ArmorBreakFervor,
                    scopeText: "全队",
                    maxStacks: 2,
                    triggerTag: "战意叠层",
                    parameterCap: 4,
                    rarity: RarityTier.ThreeStar)
            };

            return new ReadOnlyCollection<BuffDefinition>(pool);
        }

        public static string FormatRarityName(RarityTier rarity)
        {
            return RarityTierUtility.FormatLabel(rarity);
        }

        public static string FormatCategoryName(BuffCategory category)
        {
            switch (category)
            {
                case BuffCategory.BaseStat:
                    return "基础数值";
                case BuffCategory.FormationSynergy:
                    return "站位协同";
                case BuffCategory.ConditionalRhythm:
                    return "条件节奏";
                case BuffCategory.ArmorBreakFervor:
                    return "破防战意";
                default:
                    return category.ToString();
            }
        }
    }
}
