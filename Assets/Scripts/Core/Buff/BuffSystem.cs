using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core;
using StarGrid.Core.Grid;
using StarGrid.Core.Relic;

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

        /// <summary>Schema 版本（1 = 旧版永久 Buff；2 = T60 新版系列共鸣 Buff）。</summary>
        public int SchemaVersion { get; }

        /// <summary>是否属于 T60 系列共鸣 Buff（SchemaVersion >= 2）。</summary>
        public bool IsSeriesBuff => SchemaVersion >= 2;

        /// <summary>系列共鸣点数列表（旧版 v1 为空；v2 支持单系 +1/+2 或双系各 +1）。</summary>
        public IReadOnlyList<BuffSeriesPoint> SeriesPoints { get; }

        /// <summary>系列 Buff 总共鸣点数之和。</summary>
        public int TotalSeriesPoints { get; }

        /// <summary>系列 Buff 阶位（Star1 / Star2 / Star3Event / FusionEx；旧版 v1 为 None）。</summary>
        public BuffTier Tier { get; }

        /// <summary>系列 Buff 来源渠道（StandardPool / Event / ShopFusion；旧版 v1 为 None）。</summary>
        public BuffSourceChannel SourceChannel { get; }

        /// <summary>是否允许进入常规随机池（事件 3★ 与融合 EX 恒为 false）。</summary>
        public bool AllowInStandardPool { get; }

        /// <summary>商店融合 EX 专属来源 Buff ID 列表（非融合 EX 为空）。</summary>
        public IReadOnlyList<string> SourceBuffIds { get; }

        /// <summary>事件 3★ 可选代价文案占位（默认空字符串）。</summary>
        public string DrawbackDescription { get; }

        /// <summary>系列 Buff 词条驱动触发效果列表（复用 <see cref="RelicEffectEntry"/>，旧版 v1 为空）。</summary>
        public IReadOnlyList<RelicEffectEntry> TriggerEffects { get; }

        /// <summary>事件 3★ 可选结构化代价效果占位列表（默认空）。</summary>
        public IReadOnlyList<RelicEffectEntry> CostEffects { get; }

        /// <summary>是否为 T77 系列共鸣单选项 Buff（不计入常规池，也不额外叠加系列共鸣点数）。</summary>
        public bool IsResonanceBuff { get; }

        /// <summary>若为共鸣 Buff，记录其所属系列（否则为 <see cref="BuffSeries.None"/>）。</summary>
        public BuffSeries ResonanceSeries { get; }

        /// <summary>若为共鸣 Buff，记录其触发阈值点数（4 / 8 / 12；否则为 0）。</summary>
        public int ResonanceRequiredPoints { get; }

        /// <summary>若为共鸣 Buff，记录其对应的唯一 <see cref="BuffResonanceStageDefinition.StageKey"/>（否则为空串）。</summary>
        public string ResonanceStageKey { get; }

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
            SchemaVersion = 1;
            SeriesPoints = Array.Empty<BuffSeriesPoint>();
            TotalSeriesPoints = 0;
            Tier = BuffTier.None;
            SourceChannel = BuffSourceChannel.None;
            AllowInStandardPool = true;
            SourceBuffIds = Array.Empty<string>();
            DrawbackDescription = string.Empty;
            TriggerEffects = Array.Empty<RelicEffectEntry>();
            CostEffects = Array.Empty<RelicEffectEntry>();
            IsResonanceBuff = false;
            ResonanceSeries = BuffSeries.None;
            ResonanceRequiredPoints = 0;
            ResonanceStageKey = string.Empty;
        }

        private BuffDefinition(
            string id,
            string displayName,
            string description,
            IReadOnlyList<BuffSeriesPoint> seriesPoints,
            int totalSeriesPoints,
            BuffTier tier,
            BuffSourceChannel sourceChannel,
            bool allowInStandardPool,
            IReadOnlyList<string> sourceBuffIds,
            string drawbackDescription,
            IReadOnlyList<RelicEffectEntry> triggerEffects,
            IReadOnlyList<RelicEffectEntry> costEffects,
            int maxStacks,
            bool isResonanceBuff = false,
            BuffSeries resonanceSeries = BuffSeries.None,
            int resonanceRequiredPoints = 0,
            string resonanceStageKey = "",
            string triggerTag = "",
            string scopeText = "全队",
            RarityTier? rarityOverride = null)
        {
            BuffId = id;
            DisplayName = displayName;
            EffectType = BuffEffectType.GlobalAttackFlat;
            Value = 0.0;
            Description = description;
            Category = BuffCategory.BaseStat;
            ScopeText = string.IsNullOrWhiteSpace(scopeText) ? "全队" : scopeText;
            MaxStacks = maxStacks;
            TriggerTag = triggerTag ?? string.Empty;
            ParameterCap = 0;
            Rarity = rarityOverride ?? MapTierToRarity(tier);
            SchemaVersion = 2;
            SeriesPoints = seriesPoints;
            TotalSeriesPoints = totalSeriesPoints;
            Tier = tier;
            SourceChannel = sourceChannel;
            AllowInStandardPool = allowInStandardPool;
            SourceBuffIds = sourceBuffIds;
            DrawbackDescription = drawbackDescription;
            TriggerEffects = triggerEffects;
            CostEffects = costEffects;
            IsResonanceBuff = isResonanceBuff;
            ResonanceSeries = resonanceSeries;
            ResonanceRequiredPoints = resonanceRequiredPoints;
            ResonanceStageKey = resonanceStageKey ?? string.Empty;
        }

        /// <summary>
        /// T77 共鸣阶梯独立 Buff 工厂：将 4 / 8 / 12 点共鸣定义转为独立 <see cref="BuffDefinition"/>。
        /// 保证 <c>AllowInStandardPool = false</c> 且不附加额外 <c>SeriesPoints</c>（避免递归涨点或污染 X/20 统计）。
        /// </summary>
        public static BuffDefinition CreateResonanceBuff(BuffResonanceStageDefinition stage)
        {
            if (stage == null)
            {
                throw new ArgumentNullException(nameof(stage));
            }

            return new BuffDefinition(
                id: stage.BuffId,
                displayName: stage.DisplayName,
                description: stage.Summary,
                seriesPoints: Array.Empty<BuffSeriesPoint>(),
                totalSeriesPoints: 0,
                tier: BuffTier.None,
                sourceChannel: BuffSourceChannel.None,
                allowInStandardPool: false,
                sourceBuffIds: Array.Empty<string>(),
                drawbackDescription: string.Empty,
                triggerEffects: Array.Empty<RelicEffectEntry>(),
                costEffects: Array.Empty<RelicEffectEntry>(),
                maxStacks: 1,
                isResonanceBuff: true,
                resonanceSeries: stage.Series,
                resonanceRequiredPoints: stage.RequiredPoints,
                resonanceStageKey: stage.StageKey,
                triggerTag: stage.SignatureKeyword,
                scopeText: "全队共鸣",
                rarityOverride: RarityTier.ThreeStar);
        }

        /// <summary>
        /// T60 新版系列共鸣 Buff 工厂（Schema v2，词条驱动，不含裸数值属性字段）。
        /// 严格校验系列点数、阶位与来源渠道约束（事件 3★ 总点数 == 2；融合 EX 必须具备 >= 2 个来源 ID 且不可进常规池）。
        /// </summary>
        public static BuffDefinition CreateSeriesBuff(
            string id,
            IReadOnlyList<BuffSeriesPoint> seriesPoints,
            BuffTier tier,
            BuffSourceChannel sourceChannel,
            IReadOnlyList<RelicEffectEntry> triggerEffects = null,
            bool? allowInStandardPool = null,
            IReadOnlyList<string> sourceBuffIds = null,
            string displayName = "",
            string description = "",
            string drawbackDescription = "",
            IReadOnlyList<RelicEffectEntry> costEffects = null,
            int maxStacks = 1)
        {
            if (id == null)
            {
                throw new ArgumentNullException(nameof(id));
            }

            string trimmedId = id.Trim();
            if (string.IsNullOrEmpty(trimmedId))
            {
                throw new ArgumentException("Series buff id cannot be empty or whitespace.", nameof(id));
            }

            if (seriesPoints == null || seriesPoints.Count == 0)
            {
                throw new ArgumentException("Series buff must declare at least one BuffSeriesPoint.", nameof(seriesPoints));
            }

            if (!BuffTierHelper.IsValidSeriesTier(tier))
            {
                throw new ArgumentOutOfRangeException(nameof(tier), tier, "Series buff requires a valid non-None BuffTier.");
            }

            if (!BuffSourceChannelHelper.IsValidChannel(sourceChannel))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sourceChannel),
                    sourceChannel,
                    "Series buff requires a valid non-None BuffSourceChannel.");
            }

            if (maxStacks < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStacks), maxStacks, "Series buff maxStacks must be >= 1.");
            }

            var copiedPoints = new BuffSeriesPoint[seriesPoints.Count];
            var seenSeries = new HashSet<BuffSeries>();
            int totalPoints = 0;
            for (int i = 0; i < seriesPoints.Count; i++)
            {
                BuffSeriesPoint point = seriesPoints[i];
                if (!BuffSeriesHelper.IsValidSeries(point.Series))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(seriesPoints),
                        point.Series,
                        "SeriesPoints cannot contain None or undefined BuffSeries.");
                }

                if (point.Points <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(seriesPoints),
                        point.Points,
                        "SeriesPoints points must be > 0.");
                }

                if (!seenSeries.Add(point.Series))
                {
                    throw new ArgumentException(
                        $"Duplicate BuffSeries '{point.Series}' in seriesPoints of buff '{trimmedId}'.",
                        nameof(seriesPoints));
                }

                copiedPoints[i] = point;
                totalPoints = checked(totalPoints + point.Points);
            }

            bool effectiveAllowInStandardPool = allowInStandardPool ?? (sourceChannel == BuffSourceChannel.StandardPool);

            if (tier == BuffTier.Star3Event)
            {
                if (sourceChannel != BuffSourceChannel.Event)
                {
                    throw new ArgumentException(
                        $"Star3Event buff '{trimmedId}' must use sourceChannel 'Event', got '{sourceChannel}'.",
                        nameof(sourceChannel));
                }

                if (totalPoints != 2)
                {
                    throw new ArgumentException(
                        $"Star3Event buff '{trimmedId}' from Event channel must have total series points == 2, got {totalPoints}.",
                        nameof(seriesPoints));
                }

                if (effectiveAllowInStandardPool)
                {
                    throw new ArgumentException(
                        $"Star3Event buff '{trimmedId}' cannot set allowInStandardPool = true.",
                        nameof(allowInStandardPool));
                }
            }
            else if (tier == BuffTier.FusionEx)
            {
                if (sourceChannel != BuffSourceChannel.ShopFusion)
                {
                    throw new ArgumentException(
                        $"FusionEx buff '{trimmedId}' must use sourceChannel 'ShopFusion', got '{sourceChannel}'.",
                        nameof(sourceChannel));
                }

                if (effectiveAllowInStandardPool)
                {
                    throw new ArgumentException(
                        $"FusionEx buff '{trimmedId}' cannot enter standard pool (allowInStandardPool must be false).",
                        nameof(allowInStandardPool));
                }
            }
            else
            {
                if (sourceChannel == BuffSourceChannel.ShopFusion)
                {
                    throw new ArgumentException(
                        $"Non-FusionEx buff '{trimmedId}' ({tier}) cannot use sourceChannel 'ShopFusion'.",
                        nameof(sourceChannel));
                }

                if (sourceChannel == BuffSourceChannel.StandardPool && !effectiveAllowInStandardPool)
                {
                    throw new ArgumentException(
                        $"StandardPool buff '{trimmedId}' cannot set allowInStandardPool = false.",
                        nameof(allowInStandardPool));
                }

                if (sourceChannel == BuffSourceChannel.Event && effectiveAllowInStandardPool)
                {
                    throw new ArgumentException(
                        $"Event channel buff '{trimmedId}' cannot set allowInStandardPool = true.",
                        nameof(allowInStandardPool));
                }
            }

            IReadOnlyList<string> normalizedSourceIds = Array.Empty<string>();
            if (sourceBuffIds != null && sourceBuffIds.Count > 0)
            {
                var ids = new List<string>(sourceBuffIds.Count);
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < sourceBuffIds.Count; i++)
                {
                    string rawSrc = sourceBuffIds[i];
                    if (string.IsNullOrWhiteSpace(rawSrc))
                    {
                        throw new ArgumentException(
                            $"sourceBuffIds[{i}] on buff '{trimmedId}' cannot be null or whitespace.",
                            nameof(sourceBuffIds));
                    }

                    string trimmedSrc = rawSrc.Trim();
                    if (StringComparer.Ordinal.Equals(trimmedSrc, trimmedId))
                    {
                        throw new ArgumentException(
                            $"sourceBuffIds on buff '{trimmedId}' cannot reference itself.",
                            nameof(sourceBuffIds));
                    }

                    if (!seenIds.Add(trimmedSrc))
                    {
                        throw new ArgumentException(
                            $"Duplicate sourceBuffId '{trimmedSrc}' on buff '{trimmedId}'.",
                            nameof(sourceBuffIds));
                    }

                    ids.Add(trimmedSrc);
                }

                normalizedSourceIds = Array.AsReadOnly(ids.ToArray());
            }

            if (tier == BuffTier.FusionEx && normalizedSourceIds.Count < 2)
            {
                throw new ArgumentException(
                    $"FusionEx buff '{trimmedId}' must specify at least 2 distinct sourceBuffIds.",
                    nameof(sourceBuffIds));
            }

            IReadOnlyList<RelicEffectEntry> normalizedTriggerEffects = CopyEffectList(triggerEffects, nameof(triggerEffects));
            IReadOnlyList<RelicEffectEntry> normalizedCostEffects = CopyEffectList(costEffects, nameof(costEffects));

            return new BuffDefinition(
                id: trimmedId,
                displayName: string.IsNullOrWhiteSpace(displayName) ? string.Empty : displayName.Trim(),
                description: string.IsNullOrWhiteSpace(description) ? string.Empty : description.Trim(),
                seriesPoints: Array.AsReadOnly(copiedPoints),
                totalSeriesPoints: totalPoints,
                tier: tier,
                sourceChannel: sourceChannel,
                allowInStandardPool: effectiveAllowInStandardPool,
                sourceBuffIds: normalizedSourceIds,
                drawbackDescription: string.IsNullOrWhiteSpace(drawbackDescription) ? string.Empty : drawbackDescription.Trim(),
                triggerEffects: normalizedTriggerEffects,
                costEffects: normalizedCostEffects,
                maxStacks: maxStacks);
        }

        private static IReadOnlyList<RelicEffectEntry> CopyEffectList(
            IReadOnlyList<RelicEffectEntry> effects,
            string paramName)
        {
            if (effects == null || effects.Count == 0)
            {
                return Array.Empty<RelicEffectEntry>();
            }

            var copy = new RelicEffectEntry[effects.Count];
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] == null)
                {
                    throw new ArgumentException($"{paramName} cannot contain null RelicEffectEntry.", paramName);
                }

                copy[i] = effects[i];
            }

            return Array.AsReadOnly(copy);
        }

        private static RarityTier MapTierToRarity(BuffTier tier)
        {
            switch (tier)
            {
                case BuffTier.Star1:
                    return RarityTier.OneStar;
                case BuffTier.Star2:
                    return RarityTier.TwoStar;
                case BuffTier.Star3Event:
                case BuffTier.FusionEx:
                    return RarityTier.ThreeStar;
                default:
                    return RarityTier.OneStar;
            }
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
        private readonly HashSet<string> _claimedResonanceStageKeys;
        private readonly HashSet<string> _enqueuedResonanceStageKeys;
        private readonly Queue<BuffResonanceStageDefinition> _pendingResonanceStages;
        private readonly IRandomSource _random;

        public IReadOnlyList<BuffDefinition> Pool => Array.AsReadOnly(_pool.ToArray());
        public IReadOnlyList<BuffDefinition> ActiveBuffs => Array.AsReadOnly(_activeBuffs.ToArray());
        public IReadOnlyList<BuffDefinition> CurrentChoices => Array.AsReadOnly(_currentChoices.ToArray());
        public bool HasPendingResonanceChoices => _pendingResonanceStages.Count > 0;
        public int PendingResonanceCount => _pendingResonanceStages.Count;
        public int ClaimedResonanceCount => _claimedResonanceStageKeys.Count;

        /// <summary>返回当前 Buff 池中允许进入常规随机池的只读子集（剔除 Star3Event / FusionEx 等不可进常规池项）。</summary>
        public IReadOnlyList<BuffDefinition> GetStandardPool()
        {
            return BuffCatalog.FilterStandardPool(_pool);
        }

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
            _claimedResonanceStageKeys = new HashSet<string>(StringComparer.Ordinal);
            _enqueuedResonanceStageKeys = new HashSet<string>(StringComparer.Ordinal);
            _pendingResonanceStages = new Queue<BuffResonanceStageDefinition>();
        }

        /// <summary>
        /// T86 可选获取钩子：每当通过 <see cref="ApplyChoice"/> 或 <see cref="TryGrantBuffDirect"/> 获取 Buff 时触发。
        /// 上层会话（如 GameSessionPresenter）可订阅此钩子，当 <see cref="ContainsSeries"/> 命中 <see cref="BuffSeries.Void"/> 时
        /// 联动 <c>RunProgressionState.AdjustVoidErosion(+1)</c>，不破坏既有调用签名。
        /// </summary>
        public event Action<BuffDefinition> BuffAcquired;

        /// <summary>判断指定 Buff 是否归属目标 <see cref="BuffSeries"/>（兼容系列点数条目与共鸣单选项）。</summary>
        public static bool ContainsSeries(BuffDefinition buff, BuffSeries series)
        {
            if (buff == null || !BuffSeriesHelper.IsValidSeries(series))
            {
                return false;
            }

            if (buff.IsResonanceBuff && buff.ResonanceSeries == series)
            {
                return true;
            }

            if (buff.SeriesPoints != null)
            {
                for (int i = 0; i < buff.SeriesPoints.Count; i++)
                {
                    if (buff.SeriesPoints[i].Series == series)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>查询指定共鸣阶梯 StageKey 在本局是否已领取。</summary>
        public bool IsResonanceStageClaimed(string stageKey)
        {
            return !string.IsNullOrWhiteSpace(stageKey) && _claimedResonanceStageKeys.Contains(stageKey.Trim());
        }

        /// <summary>查看待领取队列队首的共鸣阶梯定义（队列为空时返回 null）。</summary>
        public BuffResonanceStageDefinition PeekPendingResonanceStage()
        {
            return _pendingResonanceStages.Count > 0 ? _pendingResonanceStages.Peek() : null;
        }

        /// <summary>
        /// 依据当前 <see cref="ActiveBuffs"/> 重算全部 9 个系列的共鸣点数，将新达到 4 / 8 / 12 点且尚未领取/入队的共鸣阶梯
        /// 按系列枚举顺序与阈值升序加入待领取队列，并返回本次新入队的阶梯列表。
        /// </summary>
        public IReadOnlyList<BuffResonanceStageDefinition> EvaluateAndEnqueueNewResonances()
        {
            BuffResonanceEvaluation evaluation = BuffResonanceTierTable.Evaluate(_activeBuffs);
            IReadOnlyList<BuffResonanceStageDefinition> activated = evaluation.AllActivatedStages;
            if (activated.Count == 0)
            {
                return Array.Empty<BuffResonanceStageDefinition>();
            }

            List<BuffResonanceStageDefinition> newlyEnqueued = null;
            for (int i = 0; i < activated.Count; i++)
            {
                BuffResonanceStageDefinition stage = activated[i];
                if (_claimedResonanceStageKeys.Contains(stage.StageKey))
                {
                    continue;
                }

                if (_enqueuedResonanceStageKeys.Add(stage.StageKey))
                {
                    _pendingResonanceStages.Enqueue(stage);
                    if (newlyEnqueued == null)
                    {
                        newlyEnqueued = new List<BuffResonanceStageDefinition>(2);
                    }

                    newlyEnqueued.Add(stage);
                }
            }

            return newlyEnqueued == null
                ? Array.Empty<BuffResonanceStageDefinition>()
                : Array.AsReadOnly(newlyEnqueued.ToArray());
        }

        /// <summary>
        /// 领取待领取队列队首的共鸣单选项 Buff：若传入 <paramref name="expectedBuffId"/>，则校验其与队首共鸣 Buff ID 一致；
        /// 领取成功后写入 <see cref="ActiveBuffs"/> 并记录已领取的 <see cref="BuffResonanceStageDefinition.StageKey"/>（防止重复弹出）。
        /// </summary>
        public bool TryClaimPendingResonance(
            string expectedBuffId,
            out BuffResonanceStageDefinition claimedStage,
            out BuffDefinition grantedBuff)
        {
            claimedStage = null;
            grantedBuff = null;

            if (_pendingResonanceStages.Count == 0)
            {
                return false;
            }

            BuffResonanceStageDefinition head = _pendingResonanceStages.Peek();
            BuffDefinition resonanceBuff = head.ToBuffDefinition();

            if (!string.IsNullOrWhiteSpace(expectedBuffId)
                && !StringComparer.Ordinal.Equals(resonanceBuff.BuffId, expectedBuffId.Trim()))
            {
                return false;
            }

            _pendingResonanceStages.Dequeue();
            _enqueuedResonanceStageKeys.Remove(head.StageKey);

            if (!_claimedResonanceStageKeys.Add(head.StageKey))
            {
                return false;
            }

            int currentStacks = GetStackCount(resonanceBuff.BuffId);
            _activeBuffs.Add(resonanceBuff);
            _stackCounts[resonanceBuff.BuffId] = currentStacks + 1;

            claimedStage = head;
            grantedBuff = resonanceBuff;
            return true;
        }

        /// <summary>
        /// 统计指定系列在给定已拥有 Buff 集合中的去重数量（按 BuffId 去重，忽略无该系列点数的老数据与共鸣 Buff）。
        /// </summary>
        public static int CountOwnedUniqueSeriesBuffs(IEnumerable<BuffDefinition> ownedBuffs, BuffSeries series)
        {
            if (ownedBuffs == null || !BuffSeriesHelper.IsValidSeries(series))
            {
                return 0;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BuffDefinition buff in ownedBuffs)
            {
                if (buff == null || buff.IsResonanceBuff || buff.SeriesPoints == null || buff.SeriesPoints.Count == 0)
                {
                    continue;
                }

                for (int i = 0; i < buff.SeriesPoints.Count; i++)
                {
                    if (buff.SeriesPoints[i].Series == series)
                    {
                        seenIds.Add(buff.BuffId);
                        break;
                    }
                }
            }

            return seenIds.Count;
        }

        /// <summary>统计当前局已拥有 Buff 中属于指定系列的去重数量。</summary>
        public int CountOwnedUniqueSeriesBuffs(BuffSeries series)
        {
            return CountOwnedUniqueSeriesBuffs(_activeBuffs, series);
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
                if (!BuffCatalog.IsEligibleForStandardPool(candidate))
                {
                    continue;
                }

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
                if (!BuffCatalog.IsEligibleForStandardPool(candidate))
                {
                    continue;
                }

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
            EvaluateAndEnqueueNewResonances();
            BuffAcquired?.Invoke(matched);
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
            EvaluateAndEnqueueNewResonances();
            BuffAcquired?.Invoke(matched);
            return true;
        }

        /// <summary>
        /// T78 原子化执行 Buff 融合替换：移除 <paramref name="consumedSourceBuffIds"/> 中各 1 层前置 Buff，
        /// 写入目标融合 Buff <paramref name="fusedBuff"/>，同步维护层数计数并触发系列共鸣重算。
        /// 任意前置 Buff 缺失或目标已满层时保持原状返回 false。
        /// </summary>
        public bool TryApplyFusionResult(
            IReadOnlyList<string> consumedSourceBuffIds,
            BuffDefinition fusedBuff)
        {
            if (consumedSourceBuffIds == null || consumedSourceBuffIds.Count == 0 || fusedBuff == null)
            {
                return false;
            }

            int targetStacks = GetStackCount(fusedBuff.BuffId);
            if (fusedBuff.MaxStacks > 0 && targetStacks >= fusedBuff.MaxStacks)
            {
                return false;
            }

            var matchedIndices = new List<int>(consumedSourceBuffIds.Count);
            var usedIndices = new HashSet<int>();
            for (int i = 0; i < consumedSourceBuffIds.Count; i++)
            {
                string sourceId = consumedSourceBuffIds[i];
                if (string.IsNullOrWhiteSpace(sourceId))
                {
                    return false;
                }

                string trimmedId = sourceId.Trim();
                int foundIndex = -1;
                for (int a = 0; a < _activeBuffs.Count; a++)
                {
                    if (usedIndices.Contains(a))
                    {
                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(_activeBuffs[a].BuffId, trimmedId))
                    {
                        foundIndex = a;
                        break;
                    }
                }

                if (foundIndex < 0)
                {
                    return false;
                }

                usedIndices.Add(foundIndex);
                matchedIndices.Add(foundIndex);
            }

            matchedIndices.Sort();
            for (int i = matchedIndices.Count - 1; i >= 0; i--)
            {
                int removeIdx = matchedIndices[i];
                string removedId = _activeBuffs[removeIdx].BuffId;
                _activeBuffs.RemoveAt(removeIdx);

                if (_stackCounts.TryGetValue(removedId, out int count))
                {
                    if (count <= 1)
                    {
                        _stackCounts.Remove(removedId);
                    }
                    else
                    {
                        _stackCounts[removedId] = count - 1;
                    }
                }
            }

            _activeBuffs.Add(fusedBuff);
            _stackCounts[fusedBuff.BuffId] = targetStacks + 1;
            EvaluateAndEnqueueNewResonances();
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
