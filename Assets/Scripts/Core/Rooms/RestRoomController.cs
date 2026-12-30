using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// T67 新版休整节点（Rest）免费整备 3 选 1 行动类别（纯 C#，零 UnityEngine 依赖）。
    /// 彻底移除对回血的依赖，严禁获取角色（保留 T61 CharacterAcquisitionGuard.Rest 硬拦截）。
    /// </summary>
    public enum RestPreparationOptionKind
    {
        /// <summary>星尘/资源补给：免费领取固定星尘（用于商店购买与后续 Buff 融合）。</summary>
        StardustSupply = 0,

        /// <summary>下场战备增益：为下一场战斗注入临时 OnBattleStart 增益，战后自动清除。</summary>
        NextBattlePrepBuff = 1,

        /// <summary>遗物淬炼 / 整备强化：淬炼已有 1★/2★ 遗物或免费抽取 1 项常规系列 Buff（无目标时自动降级为星尘补偿）。</summary>
        RelicTemperOrBuffDraft = 2,

        /// <summary>T78 免费 Buff 融合：存在可融合 FusionEx 配方时提供免费融合（免扣星尘、不递增商店融合次数）。</summary>
        FreeBuffFusion = 3
    }

    /// <summary>
    /// 第 3 项「遗物淬炼 / 整备强化」的实际结算分支。
    /// </summary>
    public enum RestEnhanceResolutionMode
    {
        None = 0,
        RelicTempered = 1,
        FreeSeriesBuffGranted = 2,
        FallbackStardustCompensation = 3
    }

    /// <summary>
    /// 下场战斗临时战备增益定义（不可变只读值对象，零 UnityEngine 依赖）：
    /// 仅允许携带 <see cref="CombatTriggerTiming.OnBattleStart"/> 效果条目，
    /// 复用 <see cref="RelicEffectEntry"/> 与 <see cref="RelicEffectDispatcher"/> 在下场战斗开战时生效，战后自动清除。
    /// </summary>
    public sealed class NextBattlePrepBuff
    {
        private readonly string _prepId;
        private readonly string _displayName;
        private readonly string _description;
        private readonly string _effectTag;
        private readonly IReadOnlyList<RelicEffectEntry> _triggerEffects;

        public string PrepId => _prepId;
        public string DisplayName => _displayName;
        public string Description => _description;
        public string EffectTag => _effectTag;
        public IReadOnlyList<RelicEffectEntry> TriggerEffects => _triggerEffects;

        public NextBattlePrepBuff(
            string prepId,
            string displayName,
            string description,
            string effectTag,
            IReadOnlyList<RelicEffectEntry> triggerEffects)
        {
            if (string.IsNullOrWhiteSpace(prepId))
            {
                throw new ArgumentException("PrepId cannot be null or whitespace.", nameof(prepId));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be null or whitespace.", nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(description))
            {
                throw new ArgumentException("Description cannot be null or whitespace.", nameof(description));
            }

            if (string.IsNullOrWhiteSpace(effectTag))
            {
                throw new ArgumentException("EffectTag cannot be null or whitespace.", nameof(effectTag));
            }

            if (triggerEffects == null || triggerEffects.Count == 0)
            {
                throw new ArgumentException("NextBattlePrepBuff requires at least one OnBattleStart trigger effect.", nameof(triggerEffects));
            }

            var copy = new RelicEffectEntry[triggerEffects.Count];
            for (int i = 0; i < triggerEffects.Count; i++)
            {
                RelicEffectEntry entry = triggerEffects[i];
                if (entry == null)
                {
                    throw new ArgumentException($"TriggerEffects[{i}] cannot be null.", nameof(triggerEffects));
                }

                if (entry.Trigger != CombatTriggerTiming.OnBattleStart)
                {
                    throw new ArgumentException(
                        $"NextBattlePrepBuff '{prepId.Trim()}' effect '{entry.EffectId}' must use OnBattleStart trigger, got '{entry.Trigger}'.",
                        nameof(triggerEffects));
                }

                copy[i] = entry;
            }

            _prepId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(prepId.Trim(), nameof(prepId));
            _displayName = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(displayName.Trim(), nameof(displayName));
            _description = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(description.Trim(), nameof(description));
            _effectTag = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(effectTag.Trim(), nameof(effectTag));
            _triggerEffects = Array.AsReadOnly(copy);
        }

        /// <summary>
        /// 转换为临时 <see cref="RelicDefinition"/> 视图供 <see cref="BattlePipeline"/> 与
        /// <see cref="RelicEffectDispatcher"/> 直接复用执行，不会写入玩家永久遗物背包。
        /// </summary>
        public RelicDefinition ToTemporaryRelicDefinition()
        {
            return new RelicDefinition(
                relicId: $"temp_prep_{_prepId}",
                displayName: _displayName,
                description: _description,
                effectTag: _effectTag,
                rarity: RarityTier.OneStar,
                passiveStatBonus: default,
                triggerEffects: _triggerEffects);
        }

        /// <summary>默认战备预设 1：开局先手提速 + 伤害提升（复用 kw_spd_up 与伤害提升）。</summary>
        public static NextBattlePrepBuff CreateDefaultVanguardTempo()
        {
            return new NextBattlePrepBuff(
                prepId: "rest_prep_vanguard_tempo",
                displayName: "先手校频",
                description: "下场战斗开战时，我方全体获得【速度提升-4】与【伤害提升-10】，战后自动清除。",
                effectTag: "【速度提升-4】【伤害提升-10】",
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "rest_prep_spd_up",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【速度提升-4】",
                        value: 4),
                    new RelicEffectEntry(
                        effectId: "rest_prep_dmg_up",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【伤害提升-10】",
                        value: 10)
                });
        }

        /// <summary>默认战备预设 2：开局强攻校火（伤害提升 + 暴击提升）。</summary>
        public static NextBattlePrepBuff CreateDefaultOffensiveCalibration()
        {
            return new NextBattlePrepBuff(
                prepId: "rest_prep_strike_focus",
                displayName: "火力校准",
                description: "下场战斗开战时，我方全体获得【伤害提升-15】与【暴击提升-10】，战后自动清除。",
                effectTag: "【伤害提升-15】【暴击提升-10】",
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "rest_prep_focus_dmg_up",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【伤害提升-15】",
                        value: 15),
                    new RelicEffectEntry(
                        effectId: "rest_prep_focus_crit_up",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【暴击提升-10】",
                        value: 10)
                });
        }

        /// <summary>默认战备预设 3：开局机动与星御预充（速度提升 + 护盾）。</summary>
        public static NextBattlePrepBuff CreateDefaultAegisReadiness()
        {
            return new NextBattlePrepBuff(
                prepId: "rest_prep_aegis_ready",
                displayName: "星御预充",
                description: "下场战斗开战时，我方全体获得【速度提升-3】与【护盾-30】，战后自动清除。",
                effectTag: "【速度提升-3】【护盾-30】",
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "rest_prep_aegis_spd_up",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【速度提升-3】",
                        value: 3),
                    new RelicEffectEntry(
                        effectId: "rest_prep_aegis_shield",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【护盾-30】",
                        value: 30)
                });
        }
    }

    /// <summary>
    /// 单局待生效的「下场战备增益」状态容器（纯 C#，零 UnityEngine 依赖）：
    /// 在 Rest 节点写入后持久保留至下一场战斗开战，并通过 <see cref="RegisterAutoClearOnBattleEnded"/>
    /// 或 <see cref="ClearAfterBattle"/> 在该场战斗结束后自动清除。
    /// </summary>
    public sealed class NextBattlePrepState
    {
        private readonly List<NextBattlePrepBuff> _pendingBuffs = new List<NextBattlePrepBuff>();

        public IReadOnlyList<NextBattlePrepBuff> PendingBuffs => Array.AsReadOnly(_pendingBuffs.ToArray());
        public int Count => _pendingBuffs.Count;
        public bool HasPendingBuffs => _pendingBuffs.Count > 0;

        public void Add(NextBattlePrepBuff buff)
        {
            if (buff == null)
            {
                throw new ArgumentNullException(nameof(buff));
            }

            _pendingBuffs.Add(buff);
        }

        /// <summary>
        /// 构造下一场战斗实际传给 <see cref="BattlePipeline.Initialize"/> 的有效遗物列表
        /// （将临时战备增益追加在末尾，绝不修改玩家永久 <see cref="RelicInventory"/>）。
        /// </summary>
        public IReadOnlyList<RelicDefinition> BuildEffectiveRelicsForNextBattle(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            if (_pendingBuffs.Count == 0)
            {
                return ownedRelics ?? Array.Empty<RelicDefinition>();
            }

            int baseCount = ownedRelics != null ? ownedRelics.Count : 0;
            var combined = new List<RelicDefinition>(baseCount + _pendingBuffs.Count);
            if (ownedRelics != null)
            {
                for (int i = 0; i < ownedRelics.Count; i++)
                {
                    if (ownedRelics[i] != null)
                    {
                        combined.Add(ownedRelics[i]);
                    }
                }
            }

            for (int i = 0; i < _pendingBuffs.Count; i++)
            {
                combined.Add(_pendingBuffs[i].ToTemporaryRelicDefinition());
            }

            return Array.AsReadOnly(combined.ToArray());
        }

        /// <summary>
        /// 订阅 <see cref="BattlePipeline.BattleEnded"/> 一次性钩子：在战斗结束瞬间自动清除全部临时战备增益并解绑。
        /// </summary>
        public void RegisterAutoClearOnBattleEnded(BattlePipeline pipeline)
        {
            if (pipeline == null || _pendingBuffs.Count == 0)
            {
                return;
            }

            Action<BattleOutcome> handler = null;
            handler = _ =>
            {
                pipeline.BattleEnded -= handler;
                ClearAfterBattle();
            };

            pipeline.BattleEnded += handler;
        }

        /// <summary>在战后显式清除全部待消耗的临时战备增益，返回清除条数。</summary>
        public int ClearAfterBattle()
        {
            int count = _pendingBuffs.Count;
            _pendingBuffs.Clear();
            return count;
        }

        public void Clear()
        {
            _pendingBuffs.Clear();
        }
    }

    /// <summary>
    /// 1★/2★ 遗物淬炼服务（纯 C#，零 UnityEngine 依赖）：
    /// 将已有未淬炼的 1★/2★ 遗物的词条数值按 1.5 倍向上取整强化（至少 +1），
    /// 严禁淬炼 3★ 特殊机制遗物或重复淬炼同一件遗物，保持 T58 纯词条契约与原 RelicId 不变。
    /// </summary>
    public static class RestRelicTemperService
    {
        public const string TemperedDisplaySuffix = "+";
        public const string TemperedEffectIdSuffix = "_tempered";
        public const double TemperValueMultiplier = 1.5;

        public static bool IsTempered(RelicDefinition relic)
        {
            if (relic == null)
            {
                return false;
            }

            if (relic.DisplayName.EndsWith(TemperedDisplaySuffix, StringComparison.Ordinal))
            {
                return true;
            }

            IReadOnlyList<RelicEffectEntry> effects = relic.TriggerEffects;
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] != null
                    && effects[i].EffectId.EndsWith(TemperedEffectIdSuffix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>判定一件遗物是否允许在 Rest 节点进行淬炼（仅限未淬炼且含可强化数值效果的 1★/2★ 遗物）。</summary>
        public static bool CanTemper(RelicDefinition relic)
        {
            if (relic == null)
            {
                return false;
            }

            if (relic.Rarity != RarityTier.OneStar && relic.Rarity != RarityTier.TwoStar)
            {
                return false;
            }

            if (IsTempered(relic))
            {
                return false;
            }

            IReadOnlyList<RelicEffectEntry> effects = relic.TriggerEffects;
            for (int i = 0; i < effects.Count; i++)
            {
                if (CanTemperEffect(effects[i]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>返回背包中全部可淬炼的 1★/2★ 遗物只读列表（保持获取顺序）。</summary>
        public static IReadOnlyList<RelicDefinition> GetTemperableRelics(RelicInventory inventory)
        {
            if (inventory == null || inventory.Count == 0)
            {
                return Array.Empty<RelicDefinition>();
            }

            IReadOnlyList<RelicDefinition> owned = inventory.OwnedRelics;
            var eligible = new List<RelicDefinition>();
            for (int i = 0; i < owned.Count; i++)
            {
                if (CanTemper(owned[i]))
                {
                    eligible.Add(owned[i]);
                }
            }

            return eligible.Count == 0
                ? Array.Empty<RelicDefinition>()
                : Array.AsReadOnly(eligible.ToArray());
        }

        /// <summary>
        /// 为指定的 1★/2★ 遗物生成淬炼后的新不可变 <see cref="RelicDefinition"/> 实例。
        /// </summary>
        public static RelicDefinition CreateTemperedRelic(RelicDefinition original)
        {
            if (original == null)
            {
                throw new ArgumentNullException(nameof(original));
            }

            if (!CanTemper(original))
            {
                throw new InvalidOperationException(
                    $"Relic '{original.RelicId}' ({original.Rarity}) cannot be tempered.");
            }

            IReadOnlyList<RelicEffectEntry> originalEffects = original.TriggerEffects;
            var upgradedEffects = new RelicEffectEntry[originalEffects.Count];
            string updatedDescription = original.Description;
            string updatedEffectTag = original.EffectTag;

            for (int i = 0; i < originalEffects.Count; i++)
            {
                RelicEffectEntry entry = originalEffects[i];
                if (!CanTemperEffect(entry))
                {
                    upgradedEffects[i] = CloneWithTemperedId(entry);
                    continue;
                }

                string oldToken = entry.KeywordToken;
                string newToken = oldToken;
                double? newValue = entry.Value;

                if (!string.IsNullOrWhiteSpace(oldToken)
                    && CombatEffectExecutor.TryParseKeywordToken(oldToken, entry.Value, out string kwName, out int oldIntVal)
                    && oldIntVal != 0)
                {
                    int newIntVal = ComputeTemperedIntValue(oldIntVal);
                    newToken = $"【{kwName}-{newIntVal}】";
                    newValue = newIntVal;

                    string canonicalOldToken = $"【{kwName}-{oldIntVal}】";
                    updatedDescription = ReplaceFirst(updatedDescription, canonicalOldToken, newToken);
                    updatedEffectTag = ReplaceFirst(updatedEffectTag, canonicalOldToken, newToken);
                }
                else if (entry.Value.HasValue && Math.Abs(entry.Value.Value) > 0.0)
                {
                    double raw = entry.Value.Value;
                    newValue = Math.Abs(raw) < 1.0
                        ? Math.Round(raw * TemperValueMultiplier, 4, MidpointRounding.AwayFromZero)
                        : ComputeTemperedIntValue((int)Math.Round(raw, MidpointRounding.AwayFromZero));
                }

                upgradedEffects[i] = new RelicEffectEntry(
                    effectId: entry.EffectId + TemperedEffectIdSuffix,
                    trigger: entry.Trigger,
                    targetScope: entry.TargetScope,
                    effectType: entry.EffectType,
                    isEnabled: entry.IsEnabled,
                    rawTrigger: entry.RawTrigger,
                    rawTargetScope: entry.RawTargetScope,
                    rawEffectType: entry.RawEffectType,
                    keywordToken: newToken,
                    value: newValue,
                    duration: entry.Duration,
                    extraParams: entry.ExtraParams,
                    roundMin: entry.RoundMin,
                    roundMax: entry.RoundMax,
                    roundEquals: entry.RoundEquals,
                    maxTriggersPerRound: entry.MaxTriggersPerRound,
                    maxTriggersPerBattle: entry.MaxTriggersPerBattle,
                    triggerSideFilter: entry.TriggerSideFilter);
            }

            return new RelicDefinition(
                relicId: original.RelicId,
                displayName: original.DisplayName + TemperedDisplaySuffix,
                description: updatedDescription,
                effectTag: updatedEffectTag,
                rarity: original.Rarity,
                passiveStatBonus: original.PassiveStatBonus,
                triggerEffects: upgradedEffects,
                loreText: original.LoreText,
                loreTag: original.LoreTag,
                faction: original.Faction,
                originTag: original.OriginTag,
                eventThreadId: original.EventThreadId,
                specialMechanismTag: original.SpecialMechanismTag);
        }

        public static int ComputeTemperedIntValue(int originalValue)
        {
            if (originalValue == 0)
            {
                return 0;
            }

            int sign = Math.Sign(originalValue);
            int abs = Math.Abs(originalValue);
            int scaled = (int)Math.Ceiling(abs * TemperValueMultiplier);
            if (scaled <= abs)
            {
                scaled = abs + 1;
            }

            return sign * scaled;
        }

        private static bool CanTemperEffect(RelicEffectEntry entry)
        {
            if (entry == null || !entry.IsEnabled)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(entry.KeywordToken)
                && CombatEffectExecutor.TryParseKeywordToken(entry.KeywordToken, entry.Value, out _, out int parsed)
                && parsed != 0)
            {
                return true;
            }

            return entry.Value.HasValue && Math.Abs(entry.Value.Value) > 0.0;
        }

        private static RelicEffectEntry CloneWithTemperedId(RelicEffectEntry entry)
        {
            return new RelicEffectEntry(
                effectId: entry.EffectId + TemperedEffectIdSuffix,
                trigger: entry.Trigger,
                targetScope: entry.TargetScope,
                effectType: entry.EffectType,
                isEnabled: entry.IsEnabled,
                rawTrigger: entry.RawTrigger,
                rawTargetScope: entry.RawTargetScope,
                rawEffectType: entry.RawEffectType,
                keywordToken: entry.KeywordToken,
                value: entry.Value,
                duration: entry.Duration,
                extraParams: entry.ExtraParams,
                roundMin: entry.RoundMin,
                roundMax: entry.RoundMax,
                roundEquals: entry.RoundEquals,
                maxTriggersPerRound: entry.MaxTriggersPerRound,
                maxTriggersPerBattle: entry.MaxTriggersPerBattle,
                triggerSideFilter: entry.TriggerSideFilter);
        }

        private static string ReplaceFirst(string text, string search, string replacement)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(search))
            {
                return text;
            }

            int index = text.IndexOf(search, StringComparison.Ordinal);
            if (index < 0)
            {
                return text;
            }

            return text.Substring(0, index) + replacement + text.Substring(index + search.Length);
        }
    }

    /// <summary>
    /// 休整节点生成的单个免费整备选项只读快照（始终 GoldCost == 0）。
    /// </summary>
    public sealed class RestPreparationOption
    {
        public string OptionId { get; }
        public int SlotIndex { get; }
        public RestPreparationOptionKind Kind { get; }
        public string TopTag { get; }
        public string EmblemChar { get; }
        public string Title { get; }
        public string Description { get; }
        public string CtaText { get; }
        public int GoldCost { get; }
        public int StardustAmount { get; }
        public NextBattlePrepBuff PrepBuff { get; }
        public RestEnhanceResolutionMode PreviewEnhanceMode { get; }
        public string TargetRelicId { get; }
        public string TargetRelicDisplayName { get; }
        public string TargetFusionBuffId { get; }
        public int AvailableFusionCount { get; }
        public bool UsesFallbackCompensation => PreviewEnhanceMode == RestEnhanceResolutionMode.FallbackStardustCompensation;

        public RestPreparationOption(
            string optionId,
            int slotIndex,
            RestPreparationOptionKind kind,
            string topTag,
            string emblemChar,
            string title,
            string description,
            string ctaText,
            int stardustAmount = 0,
            NextBattlePrepBuff prepBuff = null,
            RestEnhanceResolutionMode previewEnhanceMode = RestEnhanceResolutionMode.None,
            string targetRelicId = null,
            string targetRelicDisplayName = null,
            string targetFusionBuffId = null,
            int availableFusionCount = 0)
        {
            OptionId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(
                string.IsNullOrWhiteSpace(optionId) ? $"RST_OPT_{slotIndex}" : optionId.Trim(),
                nameof(optionId));
            SlotIndex = slotIndex;
            Kind = kind;
            TopTag = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(topTag ?? string.Empty, nameof(topTag));
            EmblemChar = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(emblemChar ?? string.Empty, nameof(emblemChar));
            Title = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(title ?? string.Empty, nameof(title));
            Description = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(description ?? string.Empty, nameof(description));
            CtaText = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(ctaText ?? string.Empty, nameof(ctaText));
            GoldCost = 0;
            StardustAmount = Math.Max(0, stardustAmount);
            PrepBuff = prepBuff;
            PreviewEnhanceMode = previewEnhanceMode;
            TargetRelicId = string.IsNullOrWhiteSpace(targetRelicId) ? null : targetRelicId.Trim();
            TargetRelicDisplayName = string.IsNullOrWhiteSpace(targetRelicDisplayName) ? string.Empty : targetRelicDisplayName.Trim();
            TargetFusionBuffId = string.IsNullOrWhiteSpace(targetFusionBuffId) ? null : targetFusionBuffId.Trim();
            AvailableFusionCount = Math.Max(0, availableFusionCount);
        }
    }

    /// <summary>
    /// 休整节点单次整备执行结算结果快照（不可变只读）。
    /// </summary>
    public sealed class RestExecutionResult
    {
        public bool Success { get; }
        public RestPreparationOptionKind ChosenKind { get; }
        public RestEnhanceResolutionMode EnhanceMode { get; }
        public string OptionId { get; }
        public string Summary { get; }
        public int StardustGained { get; }
        public int TotalStardust { get; }
        public NextBattlePrepBuff GrantedPrepBuff { get; }
        public RelicDefinition OriginalRelic { get; }
        public RelicDefinition TemperedRelic { get; }
        public BuffDefinition GrantedBuff { get; }
        public bool UsedFallbackCompensation { get; }
        public ShopBuffFusionResult FusionResult { get; }

        public RestExecutionResult(
            bool success,
            RestPreparationOptionKind chosenKind,
            RestEnhanceResolutionMode enhanceMode,
            string optionId,
            string summary,
            int stardustGained = 0,
            int totalStardust = 0,
            NextBattlePrepBuff grantedPrepBuff = null,
            RelicDefinition originalRelic = null,
            RelicDefinition temperedRelic = null,
            BuffDefinition grantedBuff = null,
            bool usedFallbackCompensation = false,
            ShopBuffFusionResult fusionResult = null)
        {
            Success = success;
            ChosenKind = chosenKind;
            EnhanceMode = enhanceMode;
            OptionId = optionId ?? string.Empty;
            Summary = summary ?? string.Empty;
            StardustGained = Math.Max(0, stardustGained);
            TotalStardust = Math.Max(0, totalStardust);
            GrantedPrepBuff = grantedPrepBuff;
            OriginalRelic = originalRelic;
            TemperedRelic = temperedRelic;
            GrantedBuff = grantedBuff;
            UsedFallbackCompensation = usedFallbackCompensation;
            FusionResult = fusionResult;
        }
    }

    /// <summary>
    /// T67 新版休整节点（Rest）纯 C# 核心控制器（零 UnityEngine 依赖）：
    /// - 生成 3 个无金币代价、无回血依赖的免费战术整备选项：
    ///   1) 星尘/资源补给（领取固定星尘）；
    ///   2) 下场战备增益（注入临时 OnBattleStart 增益，战后自动清除）；
    ///   3) 遗物淬炼 / 整备强化（优先淬炼已有 1★/2★ 遗物，次选免费抽取常规系列 Buff，无目标时安全降级为星尘补偿）；
    /// - 单次进入仅允许选择并结算 1 项，防止重复领取；
    /// - 全程严禁获取角色（通过 <see cref="CharacterAcquisitionGuard"/> Rest 硬锁拦截）。
    /// </summary>
    public sealed class RestRoomController
    {
        public const int OptionCount = 3;
        public const int DefaultStardustSupplyAmount = 60;
        public const int DefaultFallbackStardustAmount = 45;

        private readonly RoomDefinition _room;
        private readonly RestRoomPayload _payload;
        private readonly ShopBuffFusionService _fusionService;
        private readonly List<RestPreparationOption> _generatedOptions = new List<RestPreparationOption>(OptionCount);
        private bool _isResolved;
        private RestExecutionResult _lastResult;

        public RoomDefinition Room => _room;
        public RestRoomPayload Payload => _payload;
        public ShopBuffFusionService FusionService => _fusionService;
        public bool AllowSkip => _payload == null || _payload.AllowSkip;
        public bool IsResolved => _isResolved;
        public RestExecutionResult LastResult => _lastResult;
        public IReadOnlyList<RestPreparationOption> GeneratedOptions => Array.AsReadOnly(_generatedOptions.ToArray());

        public RestRoomController(RoomDefinition room = null, ShopBuffFusionService fusionService = null)
        {
            if (room != null && room.RestPayload == null)
            {
                throw new ArgumentException($"Room '{room.RoomId}' does not contain a RestRoomPayload.", nameof(room));
            }

            _room = room;
            _payload = room?.RestPayload;
            _fusionService = fusionService ?? new ShopBuffFusionService();
        }

        /// <summary>T78 返回当前在休整区可免费融合的全部 FusionEx 配方列表。</summary>
        public IReadOnlyList<BuffDefinition> GetAvailableFusionRecipes(BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            return _fusionService.GetAvailableFusionRecipes(buffSystem.ActiveBuffs, buffSystem.Pool);
        }

        /// <summary>T78 返回当前在休整区可免费融合的全部配方评估快照（费用恒为 0）。</summary>
        public IReadOnlyList<ShopBuffFusionRecipeEvaluation> GetAvailableFusionEvaluations(BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            IReadOnlyList<BuffDefinition> available = _fusionService.GetAvailableFusionRecipes(
                buffSystem.ActiveBuffs,
                buffSystem.Pool);
            if (available.Count == 0)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            var evaluations = new ShopBuffFusionRecipeEvaluation[available.Count];
            for (int i = 0; i < available.Count; i++)
            {
                evaluations[i] = _fusionService.EvaluateRecipeFree(
                    available[i].BuffId,
                    buffSystem.ActiveBuffs,
                    buffSystem.Pool);
            }

            return Array.AsReadOnly(evaluations);
        }

        /// <summary>
        /// 生成当前休整节点的 3 个免费整备选项并缓存在 <see cref="GeneratedOptions"/> 中。
        /// </summary>
        public IReadOnlyList<RestPreparationOption> GenerateOptions(
            RelicInventory relicInventory = null,
            BuffSystem buffSystem = null,
            IRandomSource random = null)
        {
            _generatedOptions.Clear();

            // 1. 星尘/资源补给
            RestOptionDefinition stardustDef = FindPayloadOption("StardustSupply");
            int stardustAmount = ResolvePositiveIntValue(stardustDef?.Value, DefaultStardustSupplyAmount);
            string stardustOptionId = stardustDef != null ? stardustDef.OptionId : "RST_OPT_STARDUST";
            string stardustTitle = stardustDef != null ? stardustDef.DisplayName : "星尘补给";
            string stardustDesc = !string.IsNullOrWhiteSpace(stardustDef?.Description)
                ? stardustDef.Description
                : $"回收营地信标残余能源，免费领取 +{stardustAmount} 星尘（用于商店采购与后续 Buff 融合）。";

            _generatedOptions.Add(new RestPreparationOption(
                optionId: stardustOptionId,
                slotIndex: 0,
                kind: RestPreparationOptionKind.StardustSupply,
                topTag: "SUPPLY // 资源补给",
                emblemChar: "尘",
                title: stardustTitle,
                description: stardustDesc,
                ctaText: $"> 免费领取 +{stardustAmount} 星尘",
                stardustAmount: stardustAmount));

            // 2. 下场战备增益（临时 OnBattleStart，战后自动清除）
            RestOptionDefinition prepDef = FindPayloadOption("NextBattlePrepBuff");
            string prepOptionId = prepDef != null ? prepDef.OptionId : "RST_OPT_PREP_BUFF";
            NextBattlePrepBuff selectedPrepBuff = SelectNextBattlePrepBuff(prepDef, random);
            string prepTitle = prepDef != null ? $"{prepDef.DisplayName}·{selectedPrepBuff.DisplayName}" : $"下场战备·{selectedPrepBuff.DisplayName}";

            _generatedOptions.Add(new RestPreparationOption(
                optionId: prepOptionId,
                slotIndex: 1,
                kind: RestPreparationOptionKind.NextBattlePrepBuff,
                topTag: "PREP // 下场战备",
                emblemChar: "备",
                title: prepTitle,
                description: selectedPrepBuff.Description,
                ctaText: "> 免费注入下场战备",
                prepBuff: selectedPrepBuff));

            // 3. T78 免费 Buff 融合（若存在可融合配方优先呈现）-> 无可用配方时安全降级回 遗物淬炼 / 免费系列 Buff 抽取 / 备选星尘补偿
            RestOptionDefinition enhanceDef = FindPayloadOption("RelicTemperOrBuffDraft") ?? FindPayloadOption("Upgrade");
            string enhanceOptionId = enhanceDef != null ? enhanceDef.OptionId : "RST_OPT_TEMPER";
            IReadOnlyList<BuffDefinition> availableFusions = GetAvailableFusionRecipes(buffSystem);

            if (availableFusions.Count > 0)
            {
                BuffDefinition primaryRecipe = availableFusions[0];
                string fusionTitle = availableFusions.Count == 1
                    ? $"免费融合·{primaryRecipe.DisplayName}"
                    : $"免费 Buff 融合（{availableFusions.Count} 项可用）";
                string fusionDesc = availableFusions.Count == 1
                    ? $"消耗两张前置 2★ 免费融合 EX Buff【{primaryRecipe.DisplayName}】（免扣星尘，不增加商店融合费用）。"
                    : $"当前共有 {availableFusions.Count} 项 EX Buff 配方就绪（含【{primaryRecipe.DisplayName}】等），可免费融合 1 项且不增加商店融合费用。";

                _generatedOptions.Add(new RestPreparationOption(
                    optionId: "RST_OPT_FREE_FUSION",
                    slotIndex: 2,
                    kind: RestPreparationOptionKind.FreeBuffFusion,
                    topTag: "FUSION // 免费融合",
                    emblemChar: "融",
                    title: fusionTitle,
                    description: fusionDesc,
                    ctaText: "> 免费融合 EX Buff",
                    targetFusionBuffId: primaryRecipe.BuffId,
                    availableFusionCount: availableFusions.Count));

                return GeneratedOptions;
            }

            IReadOnlyList<RelicDefinition> temperableRelics = RestRelicTemperService.GetTemperableRelics(relicInventory);

            if (temperableRelics.Count > 0)
            {
                RelicDefinition targetRelic = PickDeterministic(temperableRelics, random);
                RelicDefinition previewTempered = RestRelicTemperService.CreateTemperedRelic(targetRelic);
                string starTag = RarityTierUtility.FormatBracketTag(targetRelic.Rarity);

                _generatedOptions.Add(new RestPreparationOption(
                    optionId: enhanceOptionId,
                    slotIndex: 2,
                    kind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                    topTag: "TEMPER // 遗物淬炼",
                    emblemChar: "淬",
                    title: $"淬炼【{targetRelic.DisplayName}】",
                    description: $"免费淬炼 {starTag} 遗物【{targetRelic.DisplayName}】至【{previewTempered.DisplayName}】：{previewTempered.EffectTag}。",
                    ctaText: "> 免费淬炼遗物",
                    previewEnhanceMode: RestEnhanceResolutionMode.RelicTempered,
                    targetRelicId: targetRelic.RelicId,
                    targetRelicDisplayName: targetRelic.DisplayName));
            }
            else if (CollectEligibleStandardBuffs(buffSystem).Count > 0)
            {
                _generatedOptions.Add(new RestPreparationOption(
                    optionId: enhanceOptionId,
                    slotIndex: 2,
                    kind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                    topTag: "DRAFT // 整备强化",
                    emblemChar: "强",
                    title: "免费系列 Buff 抽取",
                    description: "当前无可淬炼的 1★/2★ 遗物，改为从常规系列 Buff 池免费抽取并获得 1 项强化 Buff。",
                    ctaText: "> 免费抽取 Buff",
                    previewEnhanceMode: RestEnhanceResolutionMode.FreeSeriesBuffGranted));
            }
            else
            {
                _generatedOptions.Add(new RestPreparationOption(
                    optionId: enhanceOptionId,
                    slotIndex: 2,
                    kind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                    topTag: "BACKUP // 备选补偿",
                    emblemChar: "补",
                    title: "备选星尘补偿",
                    description: $"当前无可淬炼 1★/2★ 遗物与可抽取 Buff，自动切换为免费领取 +{DefaultFallbackStardustAmount} 星尘补偿。",
                    ctaText: $"> 领取 +{DefaultFallbackStardustAmount} 星尘补偿",
                    stardustAmount: DefaultFallbackStardustAmount,
                    previewEnhanceMode: RestEnhanceResolutionMode.FallbackStardustCompensation));
            }

            return GeneratedOptions;
        }

        /// <summary>按选项索引（0 / 1 / 2）执行并结算所选免费整备行动。</summary>
        public RestExecutionResult ExecuteOption(
            int optionIndex,
            ref int currency,
            NextBattlePrepState prepState,
            RelicInventory relicInventory = null,
            BuffSystem buffSystem = null,
            IRandomSource random = null,
            string preferredRelicId = null,
            string preferredBuffId = null)
        {
            if (_isResolved)
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.StardustSupply,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: string.Empty,
                    summary: "本次休整整备已完成，无法重复领取，请点击离开继续前往下一层。",
                    totalStardust: Math.Max(0, currency));
            }

            if (_generatedOptions.Count == 0)
            {
                GenerateOptions(relicInventory, buffSystem, random);
            }

            if (optionIndex < 0 || optionIndex >= _generatedOptions.Count)
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.StardustSupply,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: string.Empty,
                    summary: $"无效的休整整备选项索引：{optionIndex}。",
                    totalStardust: Math.Max(0, currency));
            }

            RestPreparationOption option = _generatedOptions[optionIndex];
            return ExecuteResolvedOption(
                option,
                ref currency,
                prepState,
                relicInventory,
                buffSystem,
                random,
                preferredRelicId,
                preferredBuffId);
        }

        /// <summary>按选项 ID 执行并结算所选免费整备行动。</summary>
        public RestExecutionResult ExecuteOption(
            string optionId,
            ref int currency,
            NextBattlePrepState prepState,
            RelicInventory relicInventory = null,
            BuffSystem buffSystem = null,
            IRandomSource random = null,
            string preferredRelicId = null,
            string preferredBuffId = null)
        {
            if (_generatedOptions.Count == 0)
            {
                GenerateOptions(relicInventory, buffSystem, random);
            }

            if (!string.IsNullOrWhiteSpace(optionId))
            {
                string trimmed = optionId.Trim();
                for (int i = 0; i < _generatedOptions.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_generatedOptions[i].OptionId, trimmed))
                    {
                        return ExecuteOption(
                            i,
                            ref currency,
                            prepState,
                            relicInventory,
                            buffSystem,
                            random,
                            preferredRelicId,
                            preferredBuffId);
                    }
                }
            }

            return new RestExecutionResult(
                success: false,
                chosenKind: RestPreparationOptionKind.StardustSupply,
                enhanceMode: RestEnhanceResolutionMode.None,
                optionId: optionId ?? string.Empty,
                summary: $"未找到休整整备选项 '{optionId}'。",
                totalStardust: Math.Max(0, currency));
        }

        /// <summary>
        /// T61/T67 硬锁：校验在 Rest 节点获取角色的请求（恒返回拦截与 ChannelLockedRest）。
        /// </summary>
        public static CharacterAcquisitionDecision EvaluateCharacterAcquisition(
            string unitId = null,
            IEnumerable<string> ownedUnitIds = null)
        {
            return CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForRest(),
                unitId,
                ownedUnitIds);
        }

        /// <summary>
        /// T61/T67 硬锁：尝试通过 Rest 节点获取角色时，经由 <see cref="CharacterAcquisitionGuard"/> 强制拦截且绝不修改持有池。
        /// </summary>
        public static bool TryAcquireCharacterInRest(
            SpriteDraftService rosterService,
            UnitTemplate candidate,
            out CharacterAcquisitionDecision decision,
            Action<string> diagnosticSink = null)
        {
            return CharacterAcquisitionGuard.TryAcquireUnit(
                rosterService,
                candidate,
                CharacterAcquisitionContext.ForRest(),
                out decision,
                diagnosticSink);
        }

        private RestExecutionResult ExecuteResolvedOption(
            RestPreparationOption option,
            ref int currency,
            NextBattlePrepState prepState,
            RelicInventory relicInventory,
            BuffSystem buffSystem,
            IRandomSource random,
            string preferredRelicId,
            string preferredBuffId)
        {
            if (currency < 0)
            {
                currency = 0;
            }

            RestExecutionResult result;
            switch (option.Kind)
            {
                case RestPreparationOptionKind.StardustSupply:
                    int grant = option.StardustAmount > 0 ? option.StardustAmount : DefaultStardustSupplyAmount;
                    currency = checked(currency + grant);
                    result = new RestExecutionResult(
                        success: true,
                        chosenKind: RestPreparationOptionKind.StardustSupply,
                        enhanceMode: RestEnhanceResolutionMode.None,
                        optionId: option.OptionId,
                        summary: $"已完成星尘补给：免费获得 +{grant} 星尘（可用于商店采购与后续 Buff 融合）。",
                        stardustGained: grant,
                        totalStardust: currency);
                    break;

                case RestPreparationOptionKind.NextBattlePrepBuff:
                    NextBattlePrepBuff prepBuff = option.PrepBuff ?? NextBattlePrepBuff.CreateDefaultVanguardTempo();
                    prepState?.Add(prepBuff);
                    result = new RestExecutionResult(
                        success: true,
                        chosenKind: RestPreparationOptionKind.NextBattlePrepBuff,
                        enhanceMode: RestEnhanceResolutionMode.None,
                        optionId: option.OptionId,
                        summary: $"已注入下场战备增益【{prepBuff.DisplayName}】({prepBuff.EffectTag})，下场战斗开战时生效，战后自动清除。",
                        totalStardust: currency,
                        grantedPrepBuff: prepBuff);
                    break;

                case RestPreparationOptionKind.RelicTemperOrBuffDraft:
                    result = ExecuteTemperOrBuffDraftOption(
                        option,
                        ref currency,
                        relicInventory,
                        buffSystem,
                        random,
                        preferredRelicId,
                        preferredBuffId);
                    break;

                case RestPreparationOptionKind.FreeBuffFusion:
                    result = ExecuteFreeFusionOrFallback(
                        option,
                        ref currency,
                        relicInventory,
                        buffSystem,
                        random,
                        preferredRelicId,
                        preferredBuffId);
                    break;

                default:
                    return new RestExecutionResult(
                        success: false,
                        chosenKind: option.Kind,
                        enhanceMode: RestEnhanceResolutionMode.None,
                        optionId: option.OptionId,
                        summary: $"不支持的休整整备类别：{option.Kind}。",
                        totalStardust: currency);
            }

            _isResolved = result.Success;
            _lastResult = result;
            return result;
        }

        /// <summary>
        /// T78 在休整区执行指定目标配方的免费 Buff 融合（免扣星尘、不递增商店融合次数，单次休整仅允许结算 1 项）。
        /// </summary>
        public RestExecutionResult TryExecuteFreeFusion(
            string targetFusionBuffId,
            ref int currency,
            BuffSystem buffSystem)
        {
            if (currency < 0)
            {
                currency = 0;
            }

            if (_isResolved)
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.FreeBuffFusion,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: "RST_OPT_FREE_FUSION",
                    summary: "本次休整整备已完成，无法重复领取，请点击离开继续前往下一层。",
                    totalStardust: currency);
            }

            if (buffSystem == null)
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.FreeBuffFusion,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: "RST_OPT_FREE_FUSION",
                    summary: "当前 Buff 系统未初始化，无法执行免费融合。",
                    totalStardust: currency);
            }

            var workingActive = new List<BuffDefinition>(buffSystem.ActiveBuffs);
            ShopBuffFusionResult fusionResult = _fusionService.TryFuseFree(
                targetFusionBuffId,
                workingActive,
                buffSystem.Pool);

            if (!fusionResult.Success)
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.FreeBuffFusion,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: "RST_OPT_FREE_FUSION",
                    summary: fusionResult.Message,
                    totalStardust: currency,
                    fusionResult: fusionResult);
            }

            var consumedIds = new string[fusionResult.ConsumedSourceBuffs.Count];
            for (int i = 0; i < fusionResult.ConsumedSourceBuffs.Count; i++)
            {
                consumedIds[i] = fusionResult.ConsumedSourceBuffs[i].BuffId;
            }

            if (!buffSystem.TryApplyFusionResult(consumedIds, fusionResult.TargetRecipe))
            {
                return new RestExecutionResult(
                    success: false,
                    chosenKind: RestPreparationOptionKind.FreeBuffFusion,
                    enhanceMode: RestEnhanceResolutionMode.None,
                    optionId: "RST_OPT_FREE_FUSION",
                    summary: "免费融合状态回写 BuffSystem 失败。",
                    totalStardust: currency,
                    fusionResult: fusionResult);
            }

            var result = new RestExecutionResult(
                success: true,
                chosenKind: RestPreparationOptionKind.FreeBuffFusion,
                enhanceMode: RestEnhanceResolutionMode.None,
                optionId: "RST_OPT_FREE_FUSION",
                summary: fusionResult.Message,
                totalStardust: currency,
                grantedBuff: fusionResult.TargetRecipe,
                fusionResult: fusionResult);

            _isResolved = true;
            _lastResult = result;
            return result;
        }

        private RestExecutionResult ExecuteFreeFusionOrFallback(
            RestPreparationOption option,
            ref int currency,
            RelicInventory relicInventory,
            BuffSystem buffSystem,
            IRandomSource random,
            string preferredRelicId,
            string preferredBuffId)
        {
            string targetId = !string.IsNullOrWhiteSpace(preferredBuffId)
                ? preferredBuffId
                : option.TargetFusionBuffId;

            if (buffSystem != null)
            {
                if (string.IsNullOrWhiteSpace(targetId))
                {
                    IReadOnlyList<BuffDefinition> available = GetAvailableFusionRecipes(buffSystem);
                    if (available.Count > 0)
                    {
                        targetId = available[0].BuffId;
                    }
                }

                if (!string.IsNullOrWhiteSpace(targetId))
                {
                    RestExecutionResult fusionExec = TryExecuteFreeFusion(targetId, ref currency, buffSystem);
                    if (fusionExec.Success)
                    {
                        return fusionExec;
                    }
                }
            }

            // 无可用配方或前置已变化时安全降级回既有整备选项（遗物淬炼 / 常规 Buff 抽取 / 星尘补偿），绝不报错或卡死
            return ExecuteTemperOrBuffDraftOption(
                option,
                ref currency,
                relicInventory,
                buffSystem,
                random,
                preferredRelicId,
                preferredBuffId: null);
        }

        private static RestExecutionResult ExecuteTemperOrBuffDraftOption(
            RestPreparationOption option,
            ref int currency,
            RelicInventory relicInventory,
            BuffSystem buffSystem,
            IRandomSource random,
            string preferredRelicId,
            string preferredBuffId)
        {
            // 1. 优先淬炼已有未淬炼的 1★/2★ 遗物
            RelicDefinition targetRelic = ResolveTemperTarget(relicInventory, preferredRelicId, option.TargetRelicId, random);
            if (targetRelic != null)
            {
                RelicDefinition tempered = RestRelicTemperService.CreateTemperedRelic(targetRelic);
                if (relicInventory.TryReplace(targetRelic.RelicId, tempered))
                {
                    return new RestExecutionResult(
                        success: true,
                        chosenKind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                        enhanceMode: RestEnhanceResolutionMode.RelicTempered,
                        optionId: option.OptionId,
                        summary: $"遗物淬炼完成：【{targetRelic.DisplayName}】强化为【{tempered.DisplayName}】（{tempered.EffectTag}）。",
                        totalStardust: currency,
                        originalRelic: targetRelic,
                        temperedRelic: tempered);
                }
            }

            // 2. 次选：从常规池（严格遵守 AllowInStandardPool，隔离 Star3Event/FusionEx）免费抽取 1 项系列 Buff
            IReadOnlyList<BuffDefinition> eligibleBuffs = CollectEligibleStandardBuffs(buffSystem);
            if (eligibleBuffs.Count > 0)
            {
                BuffDefinition chosenBuff = ResolveBuffCandidate(eligibleBuffs, preferredBuffId, random);
                if (chosenBuff != null && buffSystem.TryGrantBuffDirect(chosenBuff.BuffId, out BuffDefinition granted))
                {
                    return new RestExecutionResult(
                        success: true,
                        chosenKind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                        enhanceMode: RestEnhanceResolutionMode.FreeSeriesBuffGranted,
                        optionId: option.OptionId,
                        summary: $"整备强化完成：免费抽取获得常规系列 Buff【{granted.DisplayName}】。",
                        totalStardust: currency,
                        grantedBuff: granted);
                }
            }

            // 3. 安全兜底：无可用遗物且无可用 Buff 时自动转为星尘补偿，不报错不卡死
            int fallbackGrant = DefaultFallbackStardustAmount;
            currency = checked(currency + fallbackGrant);
            return new RestExecutionResult(
                success: true,
                chosenKind: RestPreparationOptionKind.RelicTemperOrBuffDraft,
                enhanceMode: RestEnhanceResolutionMode.FallbackStardustCompensation,
                optionId: option.OptionId,
                summary: $"当前无可淬炼 1★/2★ 遗物或可用 Buff，已安全替换为备选星尘补偿 +{fallbackGrant} 星尘。",
                stardustGained: fallbackGrant,
                totalStardust: currency,
                usedFallbackCompensation: true);
        }

        private static RelicDefinition ResolveTemperTarget(
            RelicInventory relicInventory,
            string preferredRelicId,
            string previewTargetRelicId,
            IRandomSource random)
        {
            if (relicInventory == null || relicInventory.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(preferredRelicId)
                && relicInventory.TryGetOwned(preferredRelicId, out RelicDefinition preferred)
                && RestRelicTemperService.CanTemper(preferred))
            {
                return preferred;
            }

            if (!string.IsNullOrWhiteSpace(previewTargetRelicId)
                && relicInventory.TryGetOwned(previewTargetRelicId, out RelicDefinition previewRelic)
                && RestRelicTemperService.CanTemper(previewRelic))
            {
                return previewRelic;
            }

            IReadOnlyList<RelicDefinition> candidates = RestRelicTemperService.GetTemperableRelics(relicInventory);
            return candidates.Count > 0 ? PickDeterministic(candidates, random) : null;
        }

        private static IReadOnlyList<BuffDefinition> CollectEligibleStandardBuffs(BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            IReadOnlyList<BuffDefinition> standardPool = buffSystem.GetStandardPool();
            if (standardPool.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            var seriesEligible = new List<BuffDefinition>();
            var anyEligible = new List<BuffDefinition>();
            for (int i = 0; i < standardPool.Count; i++)
            {
                BuffDefinition candidate = standardPool[i];
                if (candidate == null || !candidate.AllowInStandardPool)
                {
                    continue;
                }

                if (candidate.MaxStacks > 0 && buffSystem.GetStackCount(candidate.BuffId) >= candidate.MaxStacks)
                {
                    continue;
                }

                anyEligible.Add(candidate);
                if (candidate.IsSeriesBuff)
                {
                    seriesEligible.Add(candidate);
                }
            }

            if (seriesEligible.Count > 0)
            {
                return Array.AsReadOnly(seriesEligible.ToArray());
            }

            return anyEligible.Count == 0
                ? Array.Empty<BuffDefinition>()
                : Array.AsReadOnly(anyEligible.ToArray());
        }

        private static BuffDefinition ResolveBuffCandidate(
            IReadOnlyList<BuffDefinition> eligibleBuffs,
            string preferredBuffId,
            IRandomSource random)
        {
            if (eligibleBuffs == null || eligibleBuffs.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(preferredBuffId))
            {
                string trimmed = preferredBuffId.Trim();
                for (int i = 0; i < eligibleBuffs.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(eligibleBuffs[i].BuffId, trimmed))
                    {
                        return eligibleBuffs[i];
                    }
                }
            }

            return PickDeterministic(eligibleBuffs, random);
        }

        private RestOptionDefinition FindPayloadOption(string actionKind)
        {
            if (_payload == null || string.IsNullOrWhiteSpace(actionKind))
            {
                return null;
            }

            IReadOnlyList<RestOptionDefinition> options = _payload.Options;
            for (int i = 0; i < options.Count; i++)
            {
                RestOptionDefinition opt = options[i];
                if (opt != null
                    && opt.IsEnabled
                    && StringComparer.OrdinalIgnoreCase.Equals(opt.ActionKind, actionKind))
                {
                    return opt;
                }
            }

            return null;
        }

        private static NextBattlePrepBuff SelectNextBattlePrepBuff(RestOptionDefinition prepDef, IRandomSource random)
        {
            if (prepDef != null && prepDef.Value.HasValue)
            {
                int presetIndex = (int)Math.Round(prepDef.Value.Value, MidpointRounding.AwayFromZero);
                switch (presetIndex)
                {
                    case 1:
                        return NextBattlePrepBuff.CreateDefaultVanguardTempo();
                    case 2:
                        return NextBattlePrepBuff.CreateDefaultOffensiveCalibration();
                    case 3:
                        return NextBattlePrepBuff.CreateDefaultAegisReadiness();
                }
            }

            NextBattlePrepBuff[] presets =
            {
                NextBattlePrepBuff.CreateDefaultVanguardTempo(),
                NextBattlePrepBuff.CreateDefaultOffensiveCalibration(),
                NextBattlePrepBuff.CreateDefaultAegisReadiness()
            };

            return random != null
                ? presets[random.NextInclusive(0, presets.Length - 1)]
                : presets[0];
        }

        private static int ResolvePositiveIntValue(double? rawValue, int fallback)
        {
            if (!rawValue.HasValue || rawValue.Value <= 0.0 || double.IsNaN(rawValue.Value) || double.IsInfinity(rawValue.Value))
            {
                return fallback;
            }

            return Math.Max(1, (int)Math.Round(rawValue.Value, MidpointRounding.AwayFromZero));
        }

        private static T PickDeterministic<T>(IReadOnlyList<T> items, IRandomSource random)
        {
            if (items.Count == 1 || random == null)
            {
                return items[0];
            }

            int index = random.NextInclusive(0, items.Count - 1);
            return items[index];
        }
    }
}
