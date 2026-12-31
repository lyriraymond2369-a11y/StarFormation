using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using StarGrid.Core.Buff;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 单条活跃的【虚无】可逆转负面状态记录（供【融合】按先移除后施加的顺序精准结算）。
    /// </summary>
    public sealed class VoidInvertibleDebuffRecord
    {
        public string UnitId { get; }
        public string SourceBuffId { get; }
        public string EffectId { get; }
        public string KeywordName { get; }
        public int Value { get; }
        public bool IsPermanentVoidDebuff { get; }

        public VoidInvertibleDebuffRecord(
            string unitId,
            string sourceBuffId,
            string effectId,
            string keywordName,
            int value,
            bool isPermanentVoidDebuff = true)
        {
            UnitId = unitId ?? string.Empty;
            SourceBuffId = sourceBuffId ?? string.Empty;
            EffectId = effectId ?? string.Empty;
            KeywordName = keywordName ?? string.Empty;
            Value = Math.Max(0, value);
            IsPermanentVoidDebuff = isPermanentVoidDebuff;
        }
    }

    /// <summary>
    /// 单次【融合】逆转日志记录（纯 C# 只读值对象，供战斗事件流、UI 提示与 EditMode 单测断言）。
    /// </summary>
    public sealed class VoidFuseRecord
    {
        public int RoundIndex { get; }
        public string SourceTag { get; }
        public string TargetUnitId { get; }
        public string SourceDebuffKeyword { get; }
        public int SourceDebuffValue { get; }
        public string InvertedBuffKeyword { get; }
        public int InvertedBuffValue { get; }
        public int InvertRatioPercent { get; }
        public bool IsFallbackMapping { get; }
        public bool ReflectedToEnemies { get; }
        public int ReflectedEnemyCount { get; }
        public string SummaryText { get; }

        public VoidFuseRecord(
            int roundIndex,
            string sourceTag,
            string targetUnitId,
            string sourceDebuffKeyword,
            int sourceDebuffValue,
            string invertedBuffKeyword,
            int invertedBuffValue,
            int invertRatioPercent,
            bool isFallbackMapping,
            bool reflectedToEnemies,
            int reflectedEnemyCount)
        {
            RoundIndex = roundIndex;
            SourceTag = sourceTag ?? string.Empty;
            TargetUnitId = targetUnitId ?? string.Empty;
            SourceDebuffKeyword = sourceDebuffKeyword ?? string.Empty;
            SourceDebuffValue = sourceDebuffValue;
            InvertedBuffKeyword = invertedBuffKeyword ?? string.Empty;
            InvertedBuffValue = invertedBuffValue;
            InvertRatioPercent = invertRatioPercent;
            IsFallbackMapping = isFallbackMapping;
            ReflectedToEnemies = reflectedToEnemies;
            ReflectedEnemyCount = Math.Max(0, reflectedEnemyCount);

            string reflectSuffix = ReflectedToEnemies && ReflectedEnemyCount > 0
                ? $"，并反噬 {ReflectedEnemyCount} 名敌方【{SourceDebuffKeyword}-{SourceDebuffValue}】"
                : string.Empty;
            string fallbackTag = IsFallbackMapping ? "（兜底映射）" : string.Empty;
            SummaryText =
                $"【融合】({SourceTag}) {TargetUnitId}: 【{SourceDebuffKeyword}-{SourceDebuffValue}】 -> 【{InvertedBuffKeyword}-{InvertedBuffValue}】({InvertRatioPercent}%){fallbackTag}{reflectSuffix}";
        }
    }

    /// <summary>
    /// T87 纯 C#【虚无负面 -> 正面增益】规范映射表（全部映射目标均为已注册正式词条，含明确兜底规则）。
    /// </summary>
    public static class VoidFuseInversionTable
    {
        /// <summary>未命中一对一映射时的兜底正面词条（已注册正式词条 kw_battle_surge）。</summary>
        public const string FallbackPositiveKeyword = "战役激增";

        /// <summary>兜底映射的最小保底数值。</summary>
        public const int FallbackMinValue = 5;

        private static readonly Dictionary<string, string> DirectMap =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "受伤提升", "受伤降低" },
                { "伤害降低", "伤害提升" },
                { "攻击降低", "攻击提升" },
                { "防御降低", "防御提升" },
                { "速度降低", "速度提升" },
                { "暴击降低", "暴击提升" },
                { "暴伤降低", "暴伤提升" },
                { "暴击乏力", "暴击蓄力" },
                { "破击降低", "破击提升" },
                { "破击乏力", "破击蓄力" },
                { "格挡削弱", "格挡强化" },
                { "疗愈衰减", "生命恢复" },
                { "点数降低", "点数获取" }
            };

        private static readonly IReadOnlyDictionary<string, string> ReadOnlyDirectMap =
            new ReadOnlyDictionary<string, string>(DirectMap);

        /// <summary>只读一对一映射表视图（供测试与文档核对）。</summary>
        public static IReadOnlyDictionary<string, string> DirectMappings => ReadOnlyDirectMap;

        /// <summary>按倍率百分比缩放数值（四舍五入 AwayFromZero，最小保底为 1）。</summary>
        public static int ScaleValue(int sourceValue, int invertRatioPercent)
        {
            if (sourceValue <= 0 || invertRatioPercent <= 0)
            {
                return 0;
            }

            double scaled = sourceValue * (invertRatioPercent / 100.0);
            int rounded = (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
            return Math.Max(1, rounded);
        }

        /// <summary>尝试查询一对一正面词条映射。</summary>
        public static bool TryResolveDirectPositiveKeyword(string debuffKeyword, out string positiveKeyword)
        {
            if (string.IsNullOrWhiteSpace(debuffKeyword))
            {
                positiveKeyword = string.Empty;
                return false;
            }

            return DirectMap.TryGetValue(debuffKeyword.Trim(), out positiveKeyword);
        }

        /// <summary>
        /// 解析【融合】逆转目标词条与数值（含 T59 速度词条回合内安全兜底及未知负面兜底规则）：
        /// 1. 优先命中一对一映射表；
        /// 2. 若目标为【速度提升】但当前上下文处于战斗回合内（不允许动态变速，T59），安全兜底为【战役激增】；
        /// 3. 若出现暂不支持一对一映射的负面，安全兜底为【战役激增】（最小保底数值 5），绝不静默吞掉。
        /// </summary>
        public static void ResolvePositiveMappingWithFallback(
            string debuffKeyword,
            int sourceValue,
            int invertRatioPercent,
            CombatEffectContext context,
            out string positiveKeyword,
            out int invertedValue,
            out bool isFallback)
        {
            int scaled = ScaleValue(sourceValue, invertRatioPercent);

            if (TryResolveDirectPositiveKeyword(debuffKeyword, out string directPositive))
            {
                if (CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(directPositive)
                    && !CombatEffectExecutor.CanApplySpeedKeywordInContext(context))
                {
                    positiveKeyword = FallbackPositiveKeyword;
                    invertedValue = Math.Max(FallbackMinValue, scaled);
                    isFallback = true;
                    return;
                }

                positiveKeyword = directPositive;
                invertedValue = Math.Max(1, scaled);
                isFallback = false;
                return;
            }

            positiveKeyword = FallbackPositiveKeyword;
            invertedValue = Math.Max(FallbackMinValue, scaled);
            isFallback = true;
        }
    }

    /// <summary>
    /// T87 纯 C#【虚无】与【融合】战斗运行时调度器（零 UnityEngine 依赖）：
    /// 负责挂载与执行：
    /// 1. 虚无系 1★/2★/3★ Buff 的 <c>VoidInvertibleDebuff</c> 负面施加与追踪；
    /// 2. 三张 3★ Buff 专属机制处理器：
    ///    - <c>VoidFuseInvertAllAtRatio</c>（void_3_01 归墟契约：120% 全体逆转）
    ///    - <c>VoidFuseAmplifyAndReflectToAllEnemies</c>（void_3_02 逆熵奇点：150% 增幅 + 敌方全体反噬）
    ///    - <c>VoidAutoFuseCombatStatsAtDouble</c>（void_3_03 虚空镜反：200% 暴击/破击类自动逆转）
    /// 3. 虚无 4 / 8 / 12 共鸣运行时生效链路：
    ///    - <c>void_tier_4</c>（逆相初融）：开战逆转 1 项负面；受负面时获【灵盾-15】（每完整大回合限 1 次）
    ///    - <c>void_tier_8</c>（虚空反噬）：每完整大回合开始逆转最多 2 项负面并转移给随机敌方；无负面则全队【战役激增-15】
    ///    - <c>void_tier_12</c>（归墟主宰）：开战 100% 强制以 150% 逆转常驻虚无负面，每完整大回合开始将原负面施加给敌方全体
    /// </summary>
    public sealed class VoidFuseRuntime
    {
        public const string HookIdPrefix = "void_fuse:";
        public const string MechanicVoidInvertibleDebuff = "VoidInvertibleDebuff";
        public const string MechanicVoidFuseInvertAllAtRatio = "VoidFuseInvertAllAtRatio";
        public const string MechanicVoidFuseAmplifyAndReflectToAllEnemies = "VoidFuseAmplifyAndReflectToAllEnemies";
        public const string MechanicVoidAutoFuseCombatStatsAtDouble = "VoidAutoFuseCombatStatsAtDouble";

        private static readonly HashSet<string> Void302AmplifiedKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "受伤提升",
            "伤害降低",
            "攻击降低"
        };

        private static readonly HashSet<string> Void303CombatStatKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "暴击降低",
            "暴击乏力",
            "破击降低",
            "破击乏力"
        };

        private readonly IRandomSource _random;
        private readonly List<VoidFuseRecord> _fuseRecords = new List<VoidFuseRecord>();
        private readonly ReadOnlyCollection<VoidFuseRecord> _readOnlyFuseRecords;
        private readonly Dictionary<string, List<VoidInvertibleDebuffRecord>> _activeDebuffsByUnitId =
            new Dictionary<string, List<VoidInvertibleDebuffRecord>>(StringComparer.Ordinal);
        private readonly List<VoidInvertibleDebuffRecord> _tier12InvertedOriginals =
            new List<VoidInvertibleDebuffRecord>();
        private readonly Dictionary<string, int> _tier4ShieldLastRoundByUnitId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> _registeredHookIds = new List<string>();
        private readonly HashSet<string> _registeredHookIdSet = new HashSet<string>(StringComparer.Ordinal);

        private ResonanceTierThreshold _activeVoidResonance = ResonanceTierThreshold.None;
        private bool _hasVoid302Amplifier;
        private int _void302RatioPercent = 150;

        /// <summary>本场战斗累计产生的【融合】逆转记录（只读）。</summary>
        public IReadOnlyList<VoidFuseRecord> FuseRecords => _readOnlyFuseRecords;

        /// <summary>当前生效的虚无共鸣最高档位（None / Tier4 / Tier8 / Tier12）。</summary>
        public ResonanceTierThreshold ActiveVoidResonance => _activeVoidResonance;

        /// <summary>是否持有逆熵奇点（void_3_02）的【融合】倍率增幅与敌方全体反噬效果。</summary>
        public bool HasVoid302Amplifier => _hasVoid302Amplifier;

        /// <summary>每次【融合】逆转落地时触发的事件回调。</summary>
        public event Action<VoidFuseRecord> FuseTriggered;

        public VoidFuseRuntime(IRandomSource random = null)
        {
            _random = random ?? new SeededRandomSource(8701);
            _readOnlyFuseRecords = new ReadOnlyCollection<VoidFuseRecord>(_fuseRecords);
        }

        /// <summary>重置本场战斗的追踪状态与日志记录。</summary>
        public void ResetForBattle()
        {
            _fuseRecords.Clear();
            _activeDebuffsByUnitId.Clear();
            _tier12InvertedOriginals.Clear();
            _tier4ShieldLastRoundByUnitId.Clear();
            _activeVoidResonance = ResonanceTierThreshold.None;
            _hasVoid302Amplifier = false;
            _void302RatioPercent = 150;
        }

        /// <summary>查询指定单位当前尚未被逆转的【虚无】可逆转负面列表（只读）。</summary>
        public IReadOnlyList<VoidInvertibleDebuffRecord> GetTrackedDebuffs(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId)
                || !_activeDebuffsByUnitId.TryGetValue(unitId.Trim(), out List<VoidInvertibleDebuffRecord> list)
                || list.Count == 0)
            {
                return Array.Empty<VoidInvertibleDebuffRecord>();
            }

            return list.AsReadOnly();
        }

        /// <summary>判断 Buff 列表是否包含任何虚无系 Buff 或虚无共鸣 Buff。</summary>
        public static bool HasAnyVoidBuff(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            if (activeBuffs == null || activeBuffs.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < activeBuffs.Count; i++)
            {
                if (BuffSystem.ContainsSeries(activeBuffs[i], BuffSeries.Void))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// T88：判断单条遗物/效果条目是否声明为可被【融合】逆转的【虚无】负面状态
        /// （extraParams.mechanic == "VoidInvertibleDebuff" 或 extraParams.invertibleByFuse == "true"）。
        /// </summary>
        public static bool IsVoidInvertibleRelicEffect(RelicEffectEntry entry)
        {
            if (entry == null || !entry.IsEnabled || entry.EffectType != RelicEffectType.ApplyKeywordStatus)
            {
                return false;
            }

            string mechanic = GetExtraParam(entry, "mechanic");
            if (StringComparer.Ordinal.Equals(mechanic, MechanicVoidInvertibleDebuff))
            {
                return true;
            }

            string invertibleFlag = GetExtraParam(entry, "invertibleByFuse");
            return StringComparer.OrdinalIgnoreCase.Equals(invertibleFlag, "true");
        }

        /// <summary>
        /// T88：判断已持有遗物列表是否包含至少一条可被【融合】逆转的【虚无】负面效果。
        /// </summary>
        public static bool HasAnyVoidInvertibleRelic(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            if (ownedRelics == null || ownedRelics.Count == 0)
            {
                return false;
            }

            for (int r = 0; r < ownedRelics.Count; r++)
            {
                RelicDefinition relic = ownedRelics[r];
                IReadOnlyList<RelicEffectEntry> effects = relic?.TriggerEffects;
                if (effects == null || effects.Count == 0)
                {
                    continue;
                }

                for (int e = 0; e < effects.Count; e++)
                {
                    if (IsVoidInvertibleRelicEffect(effects[e]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 将玩家已持有的虚无系 Buff 与虚无 4 / 8 / 12 共鸣效果注册到指定 <see cref="CombatEffectHookBus"/>。
        /// 优先级分层：
        /// - 180：虚无系常规词条与代价效果（含 VoidInvertibleDebuff 施加）；
        /// - 210：3★ 归墟契约（VoidFuseInvertAllAtRatio）；
        /// - 215：3★ 逆熵奇点（VoidFuseAmplifyAndReflectToAllEnemies）；
        /// - 220：3★ 虚空镜反（VoidAutoFuseCombatStatsAtDouble）；
        /// - 225：12 点共鸣 归墟主宰（void_tier_12）；
        /// - 230：4 点共鸣 逆相初融（void_tier_4）；
        /// - 235：8 点共鸣 虚空反噬（void_tier_8）。
        /// </summary>
        public IReadOnlyList<string> RegisterHooks(
            CombatEffectHookBus bus,
            IReadOnlyList<BuffDefinition> activeBuffs,
            ResonanceTierThreshold? resonanceOverride = null)
        {
            if (bus == null)
            {
                throw new ArgumentNullException(nameof(bus));
            }

            UnregisterAll(bus);
            ResetForBattle();

            if ((activeBuffs == null || activeBuffs.Count == 0) && !resonanceOverride.HasValue)
            {
                return Array.Empty<string>();
            }

            _activeVoidResonance = resonanceOverride ?? ResolveVoidResonanceThreshold(activeBuffs);
            var addedIds = new List<string>();
            int effectOrder = 0;

            if (activeBuffs != null)
            {
                for (int i = 0; i < activeBuffs.Count; i++)
                {
                    BuffDefinition buff = activeBuffs[i];
                    if (buff == null || !BuffSystem.ContainsSeries(buff, BuffSeries.Void))
                    {
                        continue;
                    }

                    RegisterBuffEffects(bus, buff, buff.CostEffects, isCostEffect: true, ref effectOrder, addedIds);
                    RegisterBuffEffects(bus, buff, buff.TriggerEffects, isCostEffect: false, ref effectOrder, addedIds);
                }
            }

            // 注册 12 / 4 / 8 档共鸣运行时钩子
            if (_activeVoidResonance >= ResonanceTierThreshold.Tier12)
            {
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        HookIdPrefix + "resonance:void_tier_12:battle_start",
                        CombatTriggerTiming.OnBattleStart,
                        priority: 225,
                        ExecuteTier12OnBattleStart),
                    addedIds);
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        HookIdPrefix + "resonance:void_tier_12:round_start",
                        CombatTriggerTiming.OnFullRoundStart,
                        priority: 225,
                        ExecuteTier12OnFullRoundStart),
                    addedIds);
            }

            if (_activeVoidResonance >= ResonanceTierThreshold.Tier4)
            {
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        HookIdPrefix + "resonance:void_tier_4:battle_start",
                        CombatTriggerTiming.OnBattleStart,
                        priority: 230,
                        ExecuteTier4OnBattleStart),
                    addedIds);
            }

            if (_activeVoidResonance >= ResonanceTierThreshold.Tier8)
            {
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        HookIdPrefix + "resonance:void_tier_8:round_start",
                        CombatTriggerTiming.OnFullRoundStart,
                        priority: 235,
                        ExecuteTier8OnFullRoundStart),
                    addedIds);
            }

            return addedIds.Count == 0 ? Array.Empty<string>() : addedIds.AsReadOnly();
        }

        /// <summary>从指定总线注销本运行时登记的全部钩子。</summary>
        public void UnregisterAll(CombatEffectHookBus bus)
        {
            if (bus == null)
            {
                return;
            }

            for (int i = 0; i < _registeredHookIds.Count; i++)
            {
                bus.Unregister(_registeredHookIds[i]);
            }

            _registeredHookIds.Clear();
            _registeredHookIdSet.Clear();
        }

        /// <summary>
        /// 对单个单位手动或由机制触发一次【虚无】可逆转负面施加（同时记录追踪并触发 Tier4 受负面灵盾检查）。
        /// </summary>
        public bool ApplyTrackedVoidDebuff(
            ICharacterBase target,
            string sourceBuffId,
            string effectId,
            string rawKeywordToken,
            double? fallbackValue,
            CombatEffectContext context,
            bool isPermanentVoidDebuff = true,
            Action<ICharacterBase, string, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive)
            {
                return false;
            }

            if (!CombatEffectExecutor.TryParseKeywordToken(rawKeywordToken, fallbackValue, out string keywordName, out int value)
                || value <= 0)
            {
                return false;
            }

            bool handled = CombatEffectExecutor.ApplyParsedKeywordStatus(
                new[] { target },
                keywordName,
                value,
                context,
                onApplied);

            var record = new VoidInvertibleDebuffRecord(
                unitId: target.InstanceId,
                sourceBuffId: sourceBuffId,
                effectId: effectId,
                keywordName: keywordName,
                value: value,
                isPermanentVoidDebuff: isPermanentVoidDebuff);
            TrackDebuff(record);

            if (_activeVoidResonance >= ResonanceTierThreshold.Tier4 && target.TeamSide == TeamSide.Player)
            {
                TryGrantTier4DebuffSpiritShield(target, context);
            }

            return handled;
        }

        /// <summary>
        /// 执行一次【融合】逆转：先移除原负面，再按 <paramref name="baseInvertRatioPercent"/>（结合 void_3_02 增幅）
        /// 施加对应正面增益，并在需要时反噬敌方，最后写入 <see cref="FuseRecords"/> 与战斗事件流。
        /// </summary>
        public VoidFuseRecord ExecuteSingleFuse(
            ICharacterBase unit,
            VoidInvertibleDebuffRecord debuff,
            int baseInvertRatioPercent,
            string sourceTag,
            CombatEffectContext context,
            bool forceReflectToAllEnemies = false,
            bool reflectToRandomEnemy = false)
        {
            if (unit == null || !unit.IsAlive || debuff == null)
            {
                return null;
            }

            int effectiveRatio = Math.Max(1, baseInvertRatioPercent);
            bool reflectAll = forceReflectToAllEnemies;

            // void_3_02（逆熵奇点）：【受伤提升】/【伤害降低】/【攻击降低】触发【融合】时逆转倍率 >= 150% 且完整反噬给敌方全体
            if (_hasVoid302Amplifier && Void302AmplifiedKeywords.Contains(debuff.KeywordName))
            {
                effectiveRatio = Math.Max(effectiveRatio, _void302RatioPercent);
                reflectAll = true;
            }

            // 1. 先移除原负面
            CombatEffectExecutor.RemoveParsedKeywordDebuff(unit, debuff.KeywordName, debuff.Value);

            // 2. 解析映射并施加正面增益
            VoidFuseInversionTable.ResolvePositiveMappingWithFallback(
                debuff.KeywordName,
                debuff.Value,
                effectiveRatio,
                context,
                out string positiveKeyword,
                out int invertedValue,
                out bool isFallback);

            CombatEffectExecutor.ApplyParsedKeywordStatus(
                new[] { unit },
                positiveKeyword,
                invertedValue,
                context);

            // 3. 反噬敌方（全体或随机单体）
            int reflectedEnemyCount = 0;
            bool reflected = false;
            if (context != null && (reflectAll || reflectToRandomEnemy))
            {
                List<ICharacterBase> aliveEnemies = CollectAliveUnits(context.EnemyUnits);
                if (aliveEnemies.Count > 0)
                {
                    if (reflectAll)
                    {
                        ApplyDebuffToEnemies(aliveEnemies, debuff.KeywordName, debuff.Value, context);
                        reflectedEnemyCount = aliveEnemies.Count;
                        reflected = true;
                    }
                    else if (reflectToRandomEnemy)
                    {
                        int pickIdx = aliveEnemies.Count == 1
                            ? 0
                            : _random.NextInclusive(0, aliveEnemies.Count - 1);
                        ApplyDebuffToEnemies(new[] { aliveEnemies[pickIdx] }, debuff.KeywordName, debuff.Value, context);
                        reflectedEnemyCount = 1;
                        reflected = true;
                    }
                }
            }

            // 4. 产出可读【融合】记录与战斗事件
            var fuseRecord = new VoidFuseRecord(
                roundIndex: context != null ? context.RoundIndex : 0,
                sourceTag: sourceTag,
                targetUnitId: unit.InstanceId,
                sourceDebuffKeyword: debuff.KeywordName,
                sourceDebuffValue: debuff.Value,
                invertedBuffKeyword: positiveKeyword,
                invertedBuffValue: invertedValue,
                invertRatioPercent: effectiveRatio,
                isFallbackMapping: isFallback,
                reflectedToEnemies: reflected,
                reflectedEnemyCount: reflectedEnemyCount);

            _fuseRecords.Add(fuseRecord);
            FuseTriggered?.Invoke(fuseRecord);

            CombatEffectExecutor.EmitBuffTriggeredEvent(
                context: context,
                target: unit,
                rawAmount: debuff.Value,
                finalAmount: invertedValue,
                triggerTags: new[] { "融合", sourceTag, positiveKeyword },
                detailText: fuseRecord.SummaryText);

            return fuseRecord;
        }

        /// <summary>
        /// T89 特殊词条模块桥接入口：供 <see cref="VoidFuseSpecialKeywordModule"/> 按
        /// (CombatTriggerTiming, SpecialKeywordApplierKind) 统一调度【融合】相关结算。
        /// </summary>
        internal bool ExecuteForSpecialModule(
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind,
            CombatEffectContext context,
            ICharacterBase targetUnit = null)
        {
            if (context == null)
            {
                return false;
            }

            int beforeCount = _fuseRecords.Count;

            if (timing == CombatTriggerTiming.OnBattleStart)
            {
                if (_activeVoidResonance >= ResonanceTierThreshold.Tier12)
                {
                    ExecuteTier12OnBattleStart(context);
                }

                if (_activeVoidResonance >= ResonanceTierThreshold.Tier4)
                {
                    ExecuteTier4OnBattleStart(context);
                }

                return _fuseRecords.Count > beforeCount;
            }

            if (timing == CombatTriggerTiming.OnFullRoundStart)
            {
                if (_activeVoidResonance >= ResonanceTierThreshold.Tier12
                    && (applierKind == SpecialKeywordApplierKind.None
                        || applierKind == SpecialKeywordApplierKind.Self
                        || applierKind == SpecialKeywordApplierKind.EnemyTeam))
                {
                    ExecuteTier12OnFullRoundStart(context);
                }

                if (_activeVoidResonance >= ResonanceTierThreshold.Tier8
                    && (applierKind == SpecialKeywordApplierKind.None
                        || applierKind == SpecialKeywordApplierKind.Self
                        || applierKind == SpecialKeywordApplierKind.RandomEnemy))
                {
                    ExecuteTier8OnFullRoundStart(context);
                }

                return _fuseRecords.Count > beforeCount || _activeVoidResonance >= ResonanceTierThreshold.Tier8;
            }

            if (timing == CombatTriggerTiming.OnAfterDamaged)
            {
                if (_activeVoidResonance >= ResonanceTierThreshold.Tier4
                    && targetUnit != null
                    && targetUnit.IsAlive
                    && targetUnit.TeamSide == TeamSide.Player
                    && GetTrackedDebuffs(targetUnit.InstanceId).Count > 0)
                {
                    int shieldBefore = targetUnit.CurrentShield;
                    TryGrantTier4DebuffSpiritShield(targetUnit, context);
                    return targetUnit.CurrentShield != shieldBefore;
                }

                return false;
            }

            return false;
        }

        private void RegisterBuffEffects(
            CombatEffectHookBus bus,
            BuffDefinition buff,
            IReadOnlyList<RelicEffectEntry> effects,
            bool isCostEffect,
            ref int effectOrder,
            List<string> addedIds)
        {
            if (effects == null || effects.Count == 0)
            {
                return;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                RelicEffectEntry entry = effects[i];
                if (entry == null || !entry.IsEnabled)
                {
                    continue;
                }

                if (entry.Trigger == CombatTriggerTiming.None || entry.Trigger == CombatTriggerTiming.Custom)
                {
                    continue;
                }

                string mechanic = GetExtraParam(entry, "mechanic");
                bool isInvertibleDebuff = isCostEffect
                    || StringComparer.Ordinal.Equals(mechanic, MechanicVoidInvertibleDebuff)
                    || StringComparer.OrdinalIgnoreCase.Equals(GetExtraParam(entry, "invertibleByFuse"), "true");

                if (entry.EffectType == RelicEffectType.Custom)
                {
                    RegisterCustomMechanicHook(bus, buff, entry, mechanic, ref effectOrder, addedIds);
                    continue;
                }

                if (entry.EffectType == RelicEffectType.ApplyKeywordStatus)
                {
                    int priority = 180 + effectOrder++;
                    string hookId = $"{HookIdPrefix}{buff.BuffId}:{entry.EffectId}";
                    RegisterHook(
                        bus,
                        new DelegateCombatHook(
                            hookId,
                            entry.Trigger,
                            priority,
                            ctx => ExecuteKeywordStatusEntry(ctx, buff, entry, isInvertibleDebuff)),
                        addedIds);
                }
            }
        }

        private void RegisterCustomMechanicHook(
            CombatEffectHookBus bus,
            BuffDefinition buff,
            RelicEffectEntry entry,
            string mechanic,
            ref int effectOrder,
            List<string> addedIds)
        {
            if (StringComparer.Ordinal.Equals(mechanic, MechanicVoidFuseInvertAllAtRatio))
            {
                int ratio = ParsePositiveIntParam(entry, "invertRatioPercent", entry.Value.HasValue ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero) : 0, defaultValue: 120);
                string hookId = $"{HookIdPrefix}{buff.BuffId}:{entry.EffectId}";
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        hookId,
                        entry.Trigger,
                        priority: 210 + effectOrder++,
                        ctx => ExecuteVoidFuseInvertAllAtRatio(ctx, buff.BuffId, ratio)),
                    addedIds);
                return;
            }

            if (StringComparer.Ordinal.Equals(mechanic, MechanicVoidFuseAmplifyAndReflectToAllEnemies))
            {
                int ratio = ParsePositiveIntParam(entry, "invertRatioPercent", entry.Value.HasValue ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero) : 0, defaultValue: 150);
                _hasVoid302Amplifier = true;
                _void302RatioPercent = Math.Max(_void302RatioPercent, ratio);

                string hookId = $"{HookIdPrefix}{buff.BuffId}:{entry.EffectId}";
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        hookId,
                        entry.Trigger,
                        priority: 215 + effectOrder++,
                        ctx => ExecuteVoidFuseAmplifyAndReflectToAllEnemies(ctx, buff.BuffId, ratio)),
                    addedIds);
                return;
            }

            if (StringComparer.Ordinal.Equals(mechanic, MechanicVoidAutoFuseCombatStatsAtDouble))
            {
                int ratio = ParsePositiveIntParam(entry, "invertRatioPercent", entry.Value.HasValue ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero) : 0, defaultValue: 200);
                string hookId = $"{HookIdPrefix}{buff.BuffId}:{entry.EffectId}";
                RegisterHook(
                    bus,
                    new DelegateCombatHook(
                        hookId,
                        entry.Trigger,
                        priority: 220 + effectOrder++,
                        ctx => ExecuteVoidAutoFuseCombatStatsAtDouble(ctx, buff.BuffId, ratio)),
                    addedIds);
            }
        }

        private void ExecuteKeywordStatusEntry(
            CombatEffectContext context,
            BuffDefinition buff,
            RelicEffectEntry entry,
            bool isInvertibleDebuff)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> targets = ResolveTargets(context, entry.TargetScope);
            if (targets.Count == 0)
            {
                return;
            }

            if (isInvertibleDebuff && entry.TargetScope == CombatTargetSelector.AllAliveAllies)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ApplyTrackedVoidDebuff(
                        targets[i],
                        buff.BuffId,
                        entry.EffectId,
                        entry.KeywordToken,
                        entry.Value,
                        context,
                        isPermanentVoidDebuff: true);
                }

                return;
            }

            CombatEffectExecutor.ApplyKeywordStatus(
                targets,
                entry.KeywordToken,
                entry.Value,
                context);
        }

        /// <summary>
        /// 处理器：void_3_01（归墟契约）—— 每完整大回合开始按 120% 逆转我方全部虚无负面。
        /// </summary>
        private void ExecuteVoidFuseInvertAllAtRatio(CombatEffectContext context, string sourceTag, int ratioPercent)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(ally.InstanceId, predicate: null, maxCount: int.MaxValue);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    ExecuteSingleFuse(ally, debuffs[d], ratioPercent, sourceTag, context);
                }
            }
        }

        /// <summary>
        /// 处理器：void_3_02（逆熵奇点）—— 对我方仍未逆转的【受伤提升】/【伤害降低】/【攻击降低】按 150% 触发【融合】并完整反噬给敌方全体。
        /// （同时在其余任意【融合】触发这 3 项词条时，亦由 <see cref="ExecuteSingleFuse"/> 自动放大至 150% 并反噬敌方全体。）
        /// </summary>
        private void ExecuteVoidFuseAmplifyAndReflectToAllEnemies(CombatEffectContext context, string sourceTag, int ratioPercent)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(
                    ally.InstanceId,
                    d => Void302AmplifiedKeywords.Contains(d.KeywordName),
                    maxCount: int.MaxValue);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    ExecuteSingleFuse(
                        ally,
                        debuffs[d],
                        ratioPercent,
                        sourceTag,
                        context,
                        forceReflectToAllEnemies: true);
                }
            }
        }

        /// <summary>
        /// 处理器：void_3_03（虚空镜反）—— 每完整大回合开始自动按 200% 逆转【暴击降低】/【暴击乏力】/【破击降低】/【破击乏力】。
        /// </summary>
        private void ExecuteVoidAutoFuseCombatStatsAtDouble(CombatEffectContext context, string sourceTag, int ratioPercent)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(
                    ally.InstanceId,
                    d => Void303CombatStatKeywords.Contains(d.KeywordName),
                    maxCount: int.MaxValue);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    ExecuteSingleFuse(ally, debuffs[d], ratioPercent, sourceTag, context);
                }
            }
        }

        /// <summary>
        /// 共鸣 4 档（void_tier_4 / 逆相初融）：开战触发【融合】逆转己方 1 项负面为等额正面增益。
        /// </summary>
        private void ExecuteTier4OnBattleStart(CombatEffectContext context)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(ally.InstanceId, predicate: null, maxCount: 1);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    ExecuteSingleFuse(ally, debuffs[d], baseInvertRatioPercent: 100, sourceTag: "void_tier_4", context: context);
                }
            }
        }

        /// <summary>
        /// 共鸣 8 档（void_tier_8 / 虚空反噬）：每完整大回合开始触发【融合】逆转最多 2 项负面并转移原负面给随机敌方；
        /// 无负面则全队获得【战役激增-15】。
        /// </summary>
        private void ExecuteTier8OnFullRoundStart(CombatEffectContext context)
        {
            if (context == null)
            {
                return;
            }

            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            int totalInverted = 0;
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(ally.InstanceId, predicate: null, maxCount: 2);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    VoidFuseRecord rec = ExecuteSingleFuse(
                        ally,
                        debuffs[d],
                        baseInvertRatioPercent: 100,
                        sourceTag: "void_tier_8",
                        context: context,
                        reflectToRandomEnemy: true);
                    if (rec != null)
                    {
                        totalInverted++;
                    }
                }
            }

            if (totalInverted == 0 && aliveAllies.Count > 0)
            {
                CombatEffectExecutor.ApplyParsedKeywordStatus(aliveAllies, "战役激增", 15, context);
                for (int i = 0; i < aliveAllies.Count; i++)
                {
                    CombatEffectExecutor.EmitBuffTriggeredEvent(
                        context,
                        aliveAllies[i],
                        rawAmount: 15,
                        finalAmount: 15,
                        triggerTags: new[] { "融合", "void_tier_8", "战役激增" },
                        detailText: "【虚空反噬】无负面可逆转，全队获得【战役激增-15】");
                }
            }
        }

        /// <summary>
        /// 共鸣 12 档（void_tier_12 / 归墟主宰）：开战将全部虚无系常驻负面 100% 强制逆转为 1.5 倍正面增益并缓存原负面。
        /// </summary>
        private void ExecuteTier12OnBattleStart(CombatEffectContext context)
        {
            if (context == null)
            {
                return;
            }

            ForceInvertPermanentVoidDebuffsForTier12(context);
        }

        /// <summary>
        /// 共鸣 12 档（void_tier_12 / 归墟主宰）：每完整大回合开始先逆转新增常驻虚无负面，再将已逆转的原负面以反面施加给敌方全体。
        /// </summary>
        private void ExecuteTier12OnFullRoundStart(CombatEffectContext context)
        {
            if (context == null)
            {
                return;
            }

            ForceInvertPermanentVoidDebuffsForTier12(context);

            if (_tier12InvertedOriginals.Count == 0)
            {
                return;
            }

            List<ICharacterBase> aliveEnemies = CollectAliveUnits(context.EnemyUnits);
            if (aliveEnemies.Count == 0)
            {
                return;
            }

            // 按 (KeywordName, Value) 去重汇总同源团队负面，避免按己方人数重复叠 N 倍
            var uniqueTemplates = new Dictionary<string, VoidInvertibleDebuffRecord>(StringComparer.Ordinal);
            for (int i = 0; i < _tier12InvertedOriginals.Count; i++)
            {
                VoidInvertibleDebuffRecord rec = _tier12InvertedOriginals[i];
                string key = $"{rec.SourceBuffId}:{rec.EffectId}:{rec.KeywordName}:{rec.Value}";
                if (!uniqueTemplates.ContainsKey(key))
                {
                    uniqueTemplates[key] = rec;
                }
            }

            foreach (VoidInvertibleDebuffRecord template in uniqueTemplates.Values)
            {
                ApplyDebuffToEnemies(aliveEnemies, template.KeywordName, template.Value, context);
            }

            for (int i = 0; i < aliveEnemies.Count; i++)
            {
                CombatEffectExecutor.EmitBuffTriggeredEvent(
                    context,
                    aliveEnemies[i],
                    rawAmount: uniqueTemplates.Count,
                    finalAmount: uniqueTemplates.Count,
                    triggerTags: new[] { "融合", "void_tier_12", "归墟主宰" },
                    detailText: $"【归墟主宰】将 {uniqueTemplates.Count} 项逆转负面施加给敌方全体");
            }
        }

        private void ForceInvertPermanentVoidDebuffsForTier12(CombatEffectContext context)
        {
            List<ICharacterBase> aliveAllies = CollectAliveUnits(context.PlayerUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                List<VoidInvertibleDebuffRecord> debuffs = PopMatchingDebuffs(
                    ally.InstanceId,
                    d => d.IsPermanentVoidDebuff,
                    maxCount: int.MaxValue);
                for (int d = 0; d < debuffs.Count; d++)
                {
                    VoidFuseRecord fused = ExecuteSingleFuse(
                        ally,
                        debuffs[d],
                        baseInvertRatioPercent: 150,
                        sourceTag: "void_tier_12",
                        context: context);
                    if (fused != null)
                    {
                        _tier12InvertedOriginals.Add(debuffs[d]);
                    }
                }
            }
        }

        private void TryGrantTier4DebuffSpiritShield(ICharacterBase unit, CombatEffectContext context)
        {
            if (unit == null || !unit.IsAlive)
            {
                return;
            }

            int roundKey = context != null ? context.RoundIndex : 0;
            if (_tier4ShieldLastRoundByUnitId.TryGetValue(unit.InstanceId, out int lastRound)
                && lastRound == roundKey)
            {
                return;
            }

            _tier4ShieldLastRoundByUnitId[unit.InstanceId] = roundKey;
            CombatEffectExecutor.ApplyParsedKeywordStatus(new[] { unit }, "灵盾", 15, context);
            CombatEffectExecutor.EmitBuffTriggeredEvent(
                context,
                unit,
                rawAmount: 15,
                finalAmount: unit.CurrentShield,
                triggerTags: new[] { "融合", "void_tier_4", "灵盾" },
                detailText: "【逆相初融】受负面触发【灵盾-15】");
        }

        private void ApplyDebuffToEnemies(
            IReadOnlyList<ICharacterBase> enemies,
            string keywordName,
            int value,
            CombatEffectContext context)
        {
            if (enemies == null || enemies.Count == 0 || string.IsNullOrWhiteSpace(keywordName) || value <= 0)
            {
                return;
            }

            // 遵守 T59：若原负面为【速度降低】但当前处于战斗回合内，改以【受伤提升】等价反噬，避免回合内动态变速
            string effectiveKeyword = keywordName;
            if (CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(keywordName)
                && !CombatEffectExecutor.CanApplySpeedKeywordInContext(context))
            {
                effectiveKeyword = "受伤提升";
            }

            CombatEffectExecutor.ApplyParsedKeywordStatus(enemies, effectiveKeyword, value, context);
        }

        private void TrackDebuff(VoidInvertibleDebuffRecord record)
        {
            if (!_activeDebuffsByUnitId.TryGetValue(record.UnitId, out List<VoidInvertibleDebuffRecord> list))
            {
                list = new List<VoidInvertibleDebuffRecord>();
                _activeDebuffsByUnitId[record.UnitId] = list;
            }

            list.Add(record);
        }

        private List<VoidInvertibleDebuffRecord> PopMatchingDebuffs(
            string unitId,
            Predicate<VoidInvertibleDebuffRecord> predicate,
            int maxCount)
        {
            var popped = new List<VoidInvertibleDebuffRecord>();
            if (maxCount <= 0
                || string.IsNullOrWhiteSpace(unitId)
                || !_activeDebuffsByUnitId.TryGetValue(unitId, out List<VoidInvertibleDebuffRecord> list)
                || list.Count == 0)
            {
                return popped;
            }

            for (int i = 0; i < list.Count && popped.Count < maxCount;)
            {
                VoidInvertibleDebuffRecord item = list[i];
                if (predicate == null || predicate(item))
                {
                    popped.Add(item);
                    list.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }

            return popped;
        }

        private void RegisterHook(CombatEffectHookBus bus, ICombatEffectHook hook, List<string> addedIds)
        {
            bus.Register(hook);
            if (_registeredHookIdSet.Add(hook.HookId))
            {
                _registeredHookIds.Add(hook.HookId);
            }

            addedIds.Add(hook.HookId);
        }

        private static ResonanceTierThreshold ResolveVoidResonanceThreshold(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            if (activeBuffs == null || activeBuffs.Count == 0)
            {
                return ResonanceTierThreshold.None;
            }

            ResonanceTierThreshold highest = ResonanceTierThreshold.None;

            // 1. 优先识别显式持有的虚无共鸣单选项 Buff
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition buff = activeBuffs[i];
                if (buff != null && buff.IsResonanceBuff && buff.ResonanceSeries == BuffSeries.Void)
                {
                    ResonanceTierThreshold stageThreshold = BuffResonanceTierTable.ResolveHighestThreshold(buff.ResonanceRequiredPoints);
                    if (stageThreshold > highest)
                    {
                        highest = stageThreshold;
                    }
                }
            }

            // 2. 同时按系列点数汇总自动判定（便于单测或直接传虚无 Buff 列表时生效）
            IReadOnlyDictionary<BuffSeries, int> pointsBySeries = BuffResonanceCalculator.CalculateSeriesPoints(activeBuffs);
            int voidPoints = BuffResonanceCalculator.GetSeriesPoint(pointsBySeries, BuffSeries.Void);
            ResonanceTierThreshold pointsThreshold = BuffResonanceTierTable.ResolveHighestThreshold(voidPoints);
            if (pointsThreshold > highest)
            {
                highest = pointsThreshold;
            }

            return highest;
        }

        private static List<ICharacterBase> ResolveTargets(CombatEffectContext context, CombatTargetSelector scope)
        {
            switch (scope)
            {
                case CombatTargetSelector.AllAliveAllies:
                    return CollectAliveUnits(context.PlayerUnits);
                case CombatTargetSelector.AllAliveEnemies:
                    return CollectAliveUnits(context.EnemyUnits);
                default:
                    return CollectAliveUnits(context.PlayerUnits);
            }
        }

        private static List<ICharacterBase> CollectAliveUnits(IReadOnlyList<ICharacterBase> units)
        {
            var alive = new List<ICharacterBase>();
            if (units == null || units.Count == 0)
            {
                return alive;
            }

            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (unit != null && unit.IsAlive)
                {
                    alive.Add(unit);
                }
            }

            return alive;
        }

        private static string GetExtraParam(RelicEffectEntry entry, string key)
        {
            if (entry?.ExtraParams == null || string.IsNullOrWhiteSpace(key))
            {
                return string.Empty;
            }

            return entry.ExtraParams.TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value)
                ? value.Trim()
                : string.Empty;
        }

        private static int ParsePositiveIntParam(RelicEffectEntry entry, string key, int fallbackFromValue, int defaultValue)
        {
            string raw = GetExtraParam(entry, key);
            if (!string.IsNullOrEmpty(raw)
                && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && parsed > 0)
            {
                return parsed;
            }

            return fallbackFromValue > 0 ? fallbackFromValue : defaultValue;
        }

        private sealed class DelegateCombatHook : ICombatEffectHook
        {
            private readonly Action<CombatEffectContext> _execute;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming { get; }
            public int Priority { get; }

            public DelegateCombatHook(
                string hookId,
                CombatTriggerTiming triggerTiming,
                int priority,
                Action<CombatEffectContext> execute)
            {
                HookId = hookId;
                TriggerTiming = triggerTiming;
                Priority = priority;
                _execute = execute;
            }

            public bool CanTrigger(CombatEffectContext context) => context != null;

            public void Execute(CombatEffectContext context)
            {
                _execute?.Invoke(context);
            }
        }
    }
}
