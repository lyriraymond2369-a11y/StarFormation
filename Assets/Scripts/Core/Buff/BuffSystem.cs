using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 永久 Buff 分类枚举（用于 UI 标签展示与流派区分）。
    /// </summary>
    public enum BuffCategory
    {
        BaseStat = 0,
        FormationSynergy = 1,
        ConditionalRhythm = 2,
        ArmorBreakFervor = 3
    }

    /// <summary>
    /// 永久 Buff 效果类型枚举（0..4 严格保留 T06 契约值）。
    /// </summary>
    public enum BuffEffectType
    {
        GlobalSpeedPercent = 0,
        GlobalAttackFlat = 1,
        GlobalDefenseFlat = 2,
        GlobalMaxHpPercent = 3,
        AdjacentDefenseFlat = 4,

        // T08 扩充：基础数值
        GlobalAttackPercent = 5,
        GlobalMaxHpFlat = 6,
        GlobalSpeedFlat = 7,

        // T08 扩充：列主序站位协同（前排 1/2/3、中排 4/5/6、后排 7/8/9）
        FrontRowDefenseFlat = 8,
        FrontRowDamageReductionFlat = 9,
        MidRowAttackFlat = 10,
        MidRowSpeedFlat = 11,
        BackRowAttackFlat = 12,

        // T08 扩充：条件触发与节奏
        FirstMoverStrikeBonus = 13,
        LowHpGuardReduction = 14,
        LowHpCounterAttackBonus = 15,
        RoundStartRegenFlat = 16,

        // T08 扩充：破防与战意
        ArmorPierceFlat = 17,
        BattleFervorPerHit = 18
    }

    /// <summary>
    /// 只读 Buff 定义快照。
    /// </summary>
    public sealed class BuffDefinition
    {
        /// <summary>Buff 唯一标识（与 Id 等价，保留 T06 契约名）。</summary>
        public string BuffId { get; }

        /// <summary>Buff 唯一标识（T08 统一元数据别名）。</summary>
        public string Id => BuffId;

        public string DisplayName { get; }
        public BuffEffectType EffectType { get; }
        public double Value { get; }
        public string Description { get; }
        public BuffCategory Category { get; }
        public string ScopeText { get; }

        /// <summary>最大可叠加层数（0 表示无上限）。</summary>
        public int MaxStacks { get; }

        /// <summary>战斗内触发时的可读短标签（纯被动属性类可为空串）。</summary>
        public string TriggerTag { get; }

        /// <summary>局内动态叠层类效果（如战意）的单场层数上限（0 表示无额外参数上限）。</summary>
        public int ParameterCap { get; }

        /// <summary>永久 Buff 星级（1星 / 2星 / 3星，默认 1星）。</summary>
        public RarityTier Rarity { get; }

        /// <summary>
        /// T06 向后兼容构造函数（不设叠层上限，自动推断分类与生效范围文本，默认 1星）。
        /// </summary>
        public BuffDefinition(
            string buffId,
            string displayName,
            BuffEffectType effectType,
            double value,
            string description = "")
            : this(
                buffId,
                displayName,
                effectType,
                value,
                description,
                InferDefaultCategory(effectType),
                InferDefaultScopeText(effectType),
                maxStacks: 0,
                triggerTag: InferDefaultTriggerTag(effectType),
                parameterCap: effectType == BuffEffectType.BattleFervorPerHit ? 5 : 0,
                rarity: RarityTier.OneStar)
        {
        }

        /// <summary>
        /// T08 / T18 完整元数据构造函数（rarity 默认 OneStar，保持向后兼容）。
        /// </summary>
        public BuffDefinition(
            string buffId,
            string displayName,
            BuffEffectType effectType,
            double value,
            string description,
            BuffCategory category,
            string scopeText,
            int maxStacks,
            string triggerTag = "",
            int parameterCap = 0,
            RarityTier rarity = RarityTier.OneStar)
        {
            if (buffId == null)
            {
                throw new ArgumentNullException(nameof(buffId));
            }

            if (string.IsNullOrWhiteSpace(buffId))
            {
                throw new ArgumentException("BuffId cannot be empty or whitespace.", nameof(buffId));
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Buff value must be a finite number.");
            }

            if (maxStacks < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStacks), maxStacks, "MaxStacks cannot be negative.");
            }

            if (parameterCap < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(parameterCap), parameterCap, "ParameterCap cannot be negative.");
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));

            BuffId = buffId;
            DisplayName = displayName ?? string.Empty;
            EffectType = effectType;
            Value = value;
            Description = description ?? string.Empty;
            Category = category;
            ScopeText = string.IsNullOrWhiteSpace(scopeText) ? InferDefaultScopeText(effectType) : scopeText;
            MaxStacks = maxStacks;
            TriggerTag = triggerTag ?? string.Empty;
            ParameterCap = parameterCap;
            Rarity = rarity;
        }

        private static BuffCategory InferDefaultCategory(BuffEffectType effectType)
        {
            switch (effectType)
            {
                case BuffEffectType.AdjacentDefenseFlat:
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                case BuffEffectType.BackRowAttackFlat:
                    return BuffCategory.FormationSynergy;

                case BuffEffectType.FirstMoverStrikeBonus:
                case BuffEffectType.LowHpGuardReduction:
                case BuffEffectType.LowHpCounterAttackBonus:
                case BuffEffectType.RoundStartRegenFlat:
                    return BuffCategory.ConditionalRhythm;

                case BuffEffectType.ArmorPierceFlat:
                case BuffEffectType.BattleFervorPerHit:
                    return BuffCategory.ArmorBreakFervor;

                default:
                    return BuffCategory.BaseStat;
            }
        }

        private static string InferDefaultScopeText(BuffEffectType effectType)
        {
            switch (effectType)
            {
                case BuffEffectType.AdjacentDefenseFlat:
                    return "相邻友军";
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                    return "前排 1/2/3";
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                    return "中排 4/5/6";
                case BuffEffectType.BackRowAttackFlat:
                    return "后排 7/8/9";
                default:
                    return "全队";
            }
        }

        private static string InferDefaultTriggerTag(BuffEffectType effectType)
        {
            switch (effectType)
            {
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                    return "前排壁垒";
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                    return "中排策应";
                case BuffEffectType.BackRowAttackFlat:
                    return "后排齐射";
                case BuffEffectType.FirstMoverStrikeBonus:
                    return "先手突袭";
                case BuffEffectType.LowHpGuardReduction:
                    return "低血护体";
                case BuffEffectType.LowHpCounterAttackBonus:
                    return "坚韧反击";
                case BuffEffectType.RoundStartRegenFlat:
                    return "回合续航";
                case BuffEffectType.ArmorPierceFlat:
                    return "破甲锋芒";
                case BuffEffectType.BattleFervorPerHit:
                    return "战意叠层";
                default:
                    return string.Empty;
            }
        }
    }

    /// <summary>
    /// 已生效 Buff 的聚合层数视图（不可变，用于 UI 栏与悬停浮窗）。
    /// </summary>
    public sealed class BuffStackSummary
    {
        public BuffDefinition Definition { get; }
        public int Stacks { get; }

        public BuffStackSummary(BuffDefinition definition, int stacks)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            if (stacks <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stacks), stacks, "Stacks must be positive.");
            }

            Stacks = stacks;
        }
    }

    /// <summary>
    /// 纯函数计算出的单位属性叠加加成（只读结构体）。
    /// </summary>
    public readonly struct StatBonus
    {
        public int AttackFlat { get; }
        public int DefenseFlat { get; }
        public double SpeedPercent { get; }
        public double MaxHpPercent { get; }
        public double AttackPercent { get; }
        public int MaxHpFlat { get; }
        public int SpeedFlat { get; }
        public int DamageReductionFlat { get; }
        public int ArmorPierceFlat { get; }

        public StatBonus(int attackFlat, int defenseFlat, double speedPercent, double maxHpPercent)
            : this(attackFlat, defenseFlat, speedPercent, maxHpPercent, 0.0, 0, 0, 0, 0)
        {
        }

        public StatBonus(
            int attackFlat,
            int defenseFlat,
            double speedPercent,
            double maxHpPercent,
            double attackPercent,
            int maxHpFlat,
            int speedFlat,
            int damageReductionFlat,
            int armorPierceFlat)
        {
            AttackFlat = attackFlat;
            DefenseFlat = defenseFlat;
            SpeedPercent = speedPercent;
            MaxHpPercent = maxHpPercent;
            AttackPercent = attackPercent;
            MaxHpFlat = maxHpFlat;
            SpeedFlat = speedFlat;
            DamageReductionFlat = damageReductionFlat;
            ArmorPierceFlat = armorPierceFlat;
        }
    }

    /// <summary>
    /// 战后 3 选 1 永久 Buff 叠加系统（无撤销/删除 API）。
    /// 支持列主序站位协同动态重算、MaxStacks 满层自动剔除与 IRandomSource 确定性抽取。
    /// </summary>
    public sealed class BuffSystem
    {
        private readonly List<BuffDefinition> _pool;
        private readonly List<BuffDefinition> _activeBuffs;
        private readonly List<BuffDefinition> _currentChoices;
        private readonly Dictionary<string, int> _stackCounts;
        private readonly IRandomSource _random;

        public IReadOnlyList<BuffDefinition> Pool => Array.AsReadOnly(_pool.ToArray());
        public IReadOnlyList<BuffDefinition> ActiveBuffs => Array.AsReadOnly(_activeBuffs.ToArray());
        public IReadOnlyList<BuffDefinition> CurrentChoices => Array.AsReadOnly(_currentChoices.ToArray());

        public BuffSystem(IReadOnlyList<BuffDefinition> pool, IRandomSource random = null)
        {
            if (pool == null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            _pool = new List<BuffDefinition>(pool.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                if (buff == null)
                {
                    throw new ArgumentException("Pool cannot contain null BuffDefinition.", nameof(pool));
                }

                if (!seenIds.Add(buff.BuffId))
                {
                    throw new ArgumentException(
                        $"Duplicate BuffId '{buff.BuffId}' detected in buff pool.",
                        nameof(pool));
                }

                _pool.Add(buff);
            }

            _random = random ?? new DefaultRandomSource();
            _activeBuffs = new List<BuffDefinition>();
            _currentChoices = new List<BuffDefinition>();
            _stackCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        /// <summary>
        /// 查询指定 Buff 当前已叠加层数。
        /// </summary>
        public int GetStackCount(string buffId)
        {
            if (string.IsNullOrWhiteSpace(buffId))
            {
                return 0;
            }

            return _stackCounts.TryGetValue(buffId, out int count) ? count : 0;
        }

        /// <summary>
        /// 查询指定 Buff 是否已达最大层数上限（MaxStacks == 0 表示无上限，恒返回 false）。
        /// </summary>
        public bool IsMaxStacked(string buffId)
        {
            if (string.IsNullOrWhiteSpace(buffId))
            {
                return false;
            }

            for (int i = 0; i < _pool.Count; i++)
            {
                BuffDefinition buff = _pool[i];
                if (StringComparer.Ordinal.Equals(buff.BuffId, buffId))
                {
                    return buff.MaxStacks > 0 && GetStackCount(buffId) >= buff.MaxStacks;
                }
            }

            return false;
        }

        /// <summary>
        /// 返回当前所有已生效 Buff 的聚合层数列表（按首次获得顺序）。
        /// </summary>
        public IReadOnlyList<BuffStackSummary> GetActiveBuffSummaries()
        {
            if (_activeBuffs.Count == 0)
            {
                return Array.Empty<BuffStackSummary>();
            }

            var ordered = new List<BuffStackSummary>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < _activeBuffs.Count; i++)
            {
                BuffDefinition buff = _activeBuffs[i];
                if (seen.Add(buff.BuffId))
                {
                    ordered.Add(new BuffStackSummary(buff, GetStackCount(buff.BuffId)));
                }
            }

            return new ReadOnlyCollection<BuffStackSummary>(ordered);
        }

        /// <summary>
        /// 从池中无放回随机抽取 min(count, 可用候选数) 个不重复且未满层的候选并缓存在 CurrentChoices。
        /// </summary>
        public IReadOnlyList<BuffDefinition> RollChoices(int count = 3)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Choice count cannot be negative.");
            }

            _currentChoices.Clear();

            var available = new List<BuffDefinition>(_pool.Count);
            for (int i = 0; i < _pool.Count; i++)
            {
                BuffDefinition candidate = _pool[i];
                if (candidate.MaxStacks > 0 && GetStackCount(candidate.BuffId) >= candidate.MaxStacks)
                {
                    continue;
                }

                available.Add(candidate);
            }

            int targetCount = Math.Min(count, available.Count);
            if (targetCount == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            for (int i = 0; i < targetCount; i++)
            {
                int swapIndex = _random.NextInclusive(i, available.Count - 1);
                BuffDefinition chosen = available[swapIndex];
                available[swapIndex] = available[i];
                available[i] = chosen;
                _currentChoices.Add(chosen);
            }

            return Array.AsReadOnly(_currentChoices.ToArray());
        }

        /// <summary>
        /// 按星级权重无放回随机抽取 min(count, 可用未满层候选数) 个不重复 Buff 并缓存在 CurrentChoices。
        /// 支持可选最低星级保底（例如 Elite 保底 TwoStar+，Boss 保底 ThreeStar）及外部随机源覆盖。
        /// </summary>
        public IReadOnlyList<BuffDefinition> RollChoicesByWeights(
            int count,
            IReadOnlyDictionary<RarityTier, int> weights,
            RarityTier? guaranteedMinRarity = null,
            IRandomSource randomOverride = null)
        {
            return RollChoicesByWeights(count, weights, guaranteedMinRarity, randomOverride, excludedBuffIds: null);
        }

        /// <summary>
        /// 带防重复优先池的星级权重抽卡：优先排除 <paramref name="excludedBuffIds"/> 中近期已出现的 Buff，
        /// 仅当非重复候选不足 <paramref name="count"/> 时才从剩余未满层候选补齐，避免空抽或卡死。
        /// </summary>
        public IReadOnlyList<BuffDefinition> RollChoicesByWeights(
            int count,
            IReadOnlyDictionary<RarityTier, int> weights,
            RarityTier? guaranteedMinRarity,
            IRandomSource randomOverride,
            IEnumerable<string> excludedBuffIds)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Choice count cannot be negative.");
            }

            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            foreach (KeyValuePair<RarityTier, int> kvp in weights)
            {
                RarityTierUtility.Validate(kvp.Key, nameof(weights));
                if (kvp.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(weights),
                        kvp.Value,
                        $"Rarity weight for {kvp.Key} cannot be negative.");
                }
            }

            if (guaranteedMinRarity.HasValue)
            {
                RarityTierUtility.Validate(guaranteedMinRarity.Value, nameof(guaranteedMinRarity));
            }

            _currentChoices.Clear();

            var excludedSet = new HashSet<string>(StringComparer.Ordinal);
            if (excludedBuffIds != null)
            {
                foreach (string id in excludedBuffIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        excludedSet.Add(id.Trim());
                    }
                }
            }

            var preferredAvailable = new List<BuffDefinition>(_pool.Count);
            var fallbackExcluded = new List<BuffDefinition>(_pool.Count);
            for (int i = 0; i < _pool.Count; i++)
            {
                BuffDefinition candidate = _pool[i];
                if (candidate.MaxStacks > 0 && GetStackCount(candidate.BuffId) >= candidate.MaxStacks)
                {
                    continue;
                }

                if (excludedSet.Count > 0 && excludedSet.Contains(candidate.BuffId))
                {
                    fallbackExcluded.Add(candidate);
                }
                else
                {
                    preferredAvailable.Add(candidate);
                }
            }

            int totalAvailableCount = preferredAvailable.Count + fallbackExcluded.Count;
            int targetCount = Math.Min(count, totalAvailableCount);
            if (targetCount == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            IRandomSource rng = randomOverride ?? _random;
            var picked = new List<BuffDefinition>(targetCount);

            if (guaranteedMinRarity.HasValue)
            {
                List<BuffDefinition> guaranteedSource = preferredAvailable.Count > 0 ? preferredAvailable : fallbackExcluded;
                var guaranteedPool = new List<BuffDefinition>(guaranteedSource.Count);
                for (int i = 0; i < guaranteedSource.Count; i++)
                {
                    if (guaranteedSource[i].Rarity >= guaranteedMinRarity.Value)
                    {
                        guaranteedPool.Add(guaranteedSource[i]);
                    }
                }

                if (guaranteedPool.Count == 0 && guaranteedSource != fallbackExcluded && fallbackExcluded.Count > 0)
                {
                    for (int i = 0; i < fallbackExcluded.Count; i++)
                    {
                        if (fallbackExcluded[i].Rarity >= guaranteedMinRarity.Value)
                        {
                            guaranteedPool.Add(fallbackExcluded[i]);
                        }
                    }
                }

                if (guaranteedPool.Count > 0)
                {
                    BuffDefinition guaranteedPick = PickOneByTierWeights(guaranteedPool, weights, rng);
                    picked.Add(guaranteedPick);
                    if (!preferredAvailable.Remove(guaranteedPick))
                    {
                        fallbackExcluded.Remove(guaranteedPick);
                    }
                }
            }

            while (picked.Count < targetCount && preferredAvailable.Count > 0)
            {
                BuffDefinition nextPick = PickOneByTierWeights(preferredAvailable, weights, rng);
                picked.Add(nextPick);
                preferredAvailable.Remove(nextPick);
            }

            while (picked.Count < targetCount && fallbackExcluded.Count > 0)
            {
                BuffDefinition nextPick = PickOneByTierWeights(fallbackExcluded, weights, rng);
                picked.Add(nextPick);
                fallbackExcluded.Remove(nextPick);
            }

            // 当存在保底项时对已抽取结果做一次确定性洗牌，避免保底高星卡固定停留在首位
            if (guaranteedMinRarity.HasValue && picked.Count > 1)
            {
                for (int i = picked.Count - 1; i > 0; i--)
                {
                    int swapIndex = rng.NextInclusive(0, i);
                    BuffDefinition temp = picked[i];
                    picked[i] = picked[swapIndex];
                    picked[swapIndex] = temp;
                }
            }

            for (int i = 0; i < picked.Count; i++)
            {
                _currentChoices.Add(picked[i]);
            }

            return Array.AsReadOnly(_currentChoices.ToArray());
        }

        private static BuffDefinition PickOneByTierWeights(
            List<BuffDefinition> candidates,
            IReadOnlyDictionary<RarityTier, int> weights,
            IRandomSource rng)
        {
            var tiers = new List<RarityTier>(3);
            var tierWeights = new List<int>(3);
            int totalWeight = 0;

            RarityTier[] orderedTiers = { RarityTier.OneStar, RarityTier.TwoStar, RarityTier.ThreeStar };
            for (int t = 0; t < orderedTiers.Length; t++)
            {
                RarityTier tier = orderedTiers[t];
                bool hasTierCandidate = false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].Rarity == tier)
                    {
                        hasTierCandidate = true;
                        break;
                    }
                }

                if (!hasTierCandidate)
                {
                    continue;
                }

                int weight = weights.TryGetValue(tier, out int configured) ? configured : 0;
                if (weight > 0)
                {
                    tiers.Add(tier);
                    tierWeights.Add(weight);
                    totalWeight += weight;
                }
            }

            if (totalWeight <= 0)
            {
                int fallbackIndex = rng.NextInclusive(0, candidates.Count - 1);
                return candidates[fallbackIndex];
            }

            int roll = rng.NextInclusive(1, totalWeight);
            int cumulative = 0;
            RarityTier selectedTier = tiers[tiers.Count - 1];
            for (int i = 0; i < tiers.Count; i++)
            {
                cumulative += tierWeights[i];
                if (roll <= cumulative)
                {
                    selectedTier = tiers[i];
                    break;
                }
            }

            var matching = new List<BuffDefinition>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Rarity == selectedTier)
                {
                    matching.Add(candidates[i]);
                }
            }

            int pickIndex = rng.NextInclusive(0, matching.Count - 1);
            return matching[pickIndex];
        }

        /// <summary>
        /// 仅当 buffId 存在于 CurrentChoices 且未超过 MaxStacks 时，永久追加到 ActiveBuffs 并清空 CurrentChoices 返回 true。
        /// </summary>
        public bool ApplyChoice(string buffId)
        {
            if (string.IsNullOrWhiteSpace(buffId) || _currentChoices.Count == 0)
            {
                return false;
            }

            BuffDefinition matched = null;
            for (int i = 0; i < _currentChoices.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_currentChoices[i].BuffId, buffId))
                {
                    matched = _currentChoices[i];
                    break;
                }
            }

            if (matched == null)
            {
                return false;
            }

            int currentStacks = GetStackCount(matched.BuffId);
            if (matched.MaxStacks > 0 && currentStacks >= matched.MaxStacks)
            {
                return false;
            }

            _activeBuffs.Add(matched);
            _stackCounts[matched.BuffId] = currentStacks + 1;
            _currentChoices.Clear();
            return true;
        }

        /// <summary>
        /// 直接从池中按 buffId 永久赋予 1 层 Buff（用于事件/商店结算，不依赖 CurrentChoices，仍严格校验 MaxStacks）。
        /// </summary>
        public bool TryGrantBuffDirect(string buffId, out BuffDefinition granted)
        {
            granted = null;
            if (string.IsNullOrWhiteSpace(buffId))
            {
                return false;
            }

            string trimmed = buffId.Trim();
            BuffDefinition matched = null;
            for (int i = 0; i < _pool.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_pool[i].BuffId, trimmed))
                {
                    matched = _pool[i];
                    break;
                }
            }

            if (matched == null)
            {
                return false;
            }

            int currentStacks = GetStackCount(matched.BuffId);
            if (matched.MaxStacks > 0 && currentStacks >= matched.MaxStacks)
            {
                return false;
            }

            _activeBuffs.Add(matched);
            _stackCounts[matched.BuffId] = currentStacks + 1;
            granted = matched;
            return true;
        }

        /// <summary>
        /// 按 buffId 查找池中的 Buff 定义（未找到返回 false）。
        /// </summary>
        public bool TryGetPoolBuff(string buffId, out BuffDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(buffId))
            {
                return false;
            }

            string trimmed = buffId.Trim();
            for (int i = 0; i < _pool.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_pool[i].BuffId, trimmed))
                {
                    definition = _pool[i];
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 拒绝/跳过当前尚未选择的 Buff 候选（仅清空 CurrentChoices，不修改已生效的永久 ActiveBuffs）。
        /// </summary>
        public void SkipCurrentChoices()
        {
            _currentChoices.Clear();
        }

        /// <summary>
        /// 计算指定槽位单位当前享有的所有永久 Buff 叠加加成（每次实时按列主序坐标重算，不缓存旧槽位）。
        /// 列主序约定：Col == 0 为前排（1/2/3），Col == 1 为中排（4/5/6），Col == 2 为后排（7/8/9）。
        /// AdjacentDefenseFlat 按 GridCoord 曼哈顿距离 == 1 统计相邻友军（斜角不计入）。
        /// </summary>
        public StatBonus ComputeUnitBonus(
            int slotIndex,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int cols = 3)
        {
            if (cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cols), "Cols must be positive.");
            }

            if (_activeBuffs.Count == 0)
            {
                return default;
            }

            bool validSlot = slotIndex >= 1;
            int depthCol = validSlot ? new GridCoord(slotIndex, cols).Col : -1;
            int adjacentAllyCount = CountAdjacentAllies(slotIndex, deployedSnapshot, cols);

            int attackFlat = 0;
            int defenseFlat = 0;
            double speedPercent = 0.0;
            double maxHpPercent = 0.0;
            double attackPercent = 0.0;
            int maxHpFlat = 0;
            int speedFlat = 0;
            int damageReductionFlat = 0;
            int armorPierceFlat = 0;

            for (int i = 0; i < _activeBuffs.Count; i++)
            {
                BuffDefinition buff = _activeBuffs[i];
                switch (buff.EffectType)
                {
                    case BuffEffectType.GlobalSpeedPercent:
                        speedPercent += buff.Value;
                        break;
                    case BuffEffectType.GlobalAttackFlat:
                        attackFlat += RoundToInt(buff.Value);
                        break;
                    case BuffEffectType.GlobalDefenseFlat:
                        defenseFlat += RoundToInt(buff.Value);
                        break;
                    case BuffEffectType.GlobalMaxHpPercent:
                        maxHpPercent += buff.Value;
                        break;
                    case BuffEffectType.GlobalAttackPercent:
                        attackPercent += buff.Value;
                        break;
                    case BuffEffectType.GlobalMaxHpFlat:
                        maxHpFlat += RoundToInt(buff.Value);
                        break;
                    case BuffEffectType.GlobalSpeedFlat:
                        speedFlat += RoundToInt(buff.Value);
                        break;
                    case BuffEffectType.AdjacentDefenseFlat:
                        if (adjacentAllyCount > 0)
                        {
                            defenseFlat += RoundToInt(buff.Value * adjacentAllyCount);
                        }
                        break;
                    case BuffEffectType.FrontRowDefenseFlat:
                        if (depthCol == 0)
                        {
                            defenseFlat += RoundToInt(buff.Value);
                        }
                        break;
                    case BuffEffectType.FrontRowDamageReductionFlat:
                        if (depthCol == 0)
                        {
                            damageReductionFlat += RoundToInt(buff.Value);
                        }
                        break;
                    case BuffEffectType.MidRowAttackFlat:
                        if (depthCol == 1)
                        {
                            attackFlat += RoundToInt(buff.Value);
                        }
                        break;
                    case BuffEffectType.MidRowSpeedFlat:
                        if (depthCol == 1)
                        {
                            speedFlat += RoundToInt(buff.Value);
                        }
                        break;
                    case BuffEffectType.BackRowAttackFlat:
                        if (depthCol == 2)
                        {
                            attackFlat += RoundToInt(buff.Value);
                        }
                        break;
                    case BuffEffectType.ArmorPierceFlat:
                        armorPierceFlat += RoundToInt(buff.Value);
                        break;
                }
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

        /// <summary>
        /// 依据角色当前实时槽位（Row/Col）计算其属性叠加加成。
        /// </summary>
        public StatBonus ComputeUnitBonus(
            ICharacterBase unit,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int rows = 3)
        {
            if (unit == null)
            {
                throw new ArgumentNullException(nameof(unit));
            }

            return ComputeUnitBonus(unit.SlotIndex, deployedSnapshot, rows);
        }

        /// <summary>
        /// 返回当前对指定我方单位生效的 Buff 聚合列表（用于悬停浮窗展示）。
        /// </summary>
        public IReadOnlyList<BuffStackSummary> GetApplicableBuffSummariesForUnit(
            ICharacterBase unit,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int rows = 3)
        {
            if (unit == null || _activeBuffs.Count == 0 || unit.TeamSide != TeamSide.Player)
            {
                return Array.Empty<BuffStackSummary>();
            }

            IReadOnlyList<BuffStackSummary> allSummaries = GetActiveBuffSummaries();
            int depthCol = unit.Col;
            int adjacentCount = CountAdjacentAllies(unit.SlotIndex, deployedSnapshot, rows);
            var applicable = new List<BuffStackSummary>(allSummaries.Count);

            for (int i = 0; i < allSummaries.Count; i++)
            {
                BuffStackSummary summary = allSummaries[i];
                if (IsBuffApplicableToUnit(summary.Definition.EffectType, depthCol, adjacentCount))
                {
                    applicable.Add(summary);
                }
            }

            return new ReadOnlyCollection<BuffStackSummary>(applicable);
        }

        private static bool IsBuffApplicableToUnit(BuffEffectType effectType, int depthCol, int adjacentCount)
        {
            switch (effectType)
            {
                case BuffEffectType.AdjacentDefenseFlat:
                    return adjacentCount > 0;
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                    return depthCol == 0;
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                    return depthCol == 1;
                case BuffEffectType.BackRowAttackFlat:
                    return depthCol == 2;
                default:
                    return true;
            }
        }

        private static int RoundToInt(double value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        private static int CountAdjacentAllies(
            int slotIndex,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int rows)
        {
            if (slotIndex < 1 || deployedSnapshot == null || deployedSnapshot.Count == 0)
            {
                return 0;
            }

            var selfCoord = new GridCoord(slotIndex, rows);
            int adjacentCount = 0;

            foreach (KeyValuePair<int, string> entry in deployedSnapshot)
            {
                if (entry.Key < 1 || string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                var otherCoord = new GridCoord(entry.Key, rows);
                int manhattan = Math.Abs(selfCoord.Row - otherCoord.Row)
                    + Math.Abs(selfCoord.Col - otherCoord.Col);
                if (manhattan == 1)
                {
                    adjacentCount++;
                }
            }

            return adjacentCount;
        }

        private sealed class DefaultRandomSource : IRandomSource
        {
            private readonly Random _random = new Random();

            public int NextInclusive(int min, int max)
            {
                if (min > max)
                {
                    throw new ArgumentOutOfRangeException(nameof(min), "min cannot be greater than max.");
                }

                if (min == max)
                {
                    return min;
                }

                return _random.Next(min, max + 1);
            }
        }
    }
}
