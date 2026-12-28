using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using StarGrid.Core.Rooms;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 战斗房间规则执行器（纯 C#，零 UnityEngine 依赖）：
    /// 将一组 <see cref="CombatRoomRuleDefinition"/> 转换为 <see cref="ICombatEffectHook"/> 注册到 <see cref="CombatEffectHookBus"/>，
    /// 支持启用开关过滤、空间目标防御性解析、基础效果最小闭环，以及未知/未实现效果的优雅跳过与诊断记录。
    /// </summary>
    public sealed class RoomRuleDispatcher
    {
        private const string HookIdPrefix = "room_rule:";

        private readonly List<string> _diagnostics = new List<string>();
        private readonly ReadOnlyCollection<string> _readOnlyDiagnostics;
        private readonly List<string> _registeredHookIds = new List<string>();
        private readonly ReadOnlyCollection<string> _readOnlyRegisteredHookIds;
        private readonly Action<string> _diagnosticSink;

        /// <summary>累计产生的只读诊断告警列表（不含异常中断）。</summary>
        public IReadOnlyList<string> Diagnostics => _readOnlyDiagnostics;

        /// <summary>已成功注册到总线的钩子 ID 列表。</summary>
        public IReadOnlyList<string> RegisteredHookIds => _readOnlyRegisteredHookIds;

        public RoomRuleDispatcher(Action<string> diagnosticSink = null)
        {
            _diagnosticSink = diagnosticSink;
            _readOnlyDiagnostics = new ReadOnlyCollection<string>(_diagnostics);
            _readOnlyRegisteredHookIds = new ReadOnlyCollection<string>(_registeredHookIds);
        }

        /// <summary>
        /// 将战斗房间规则列表注册到指定 <see cref="CombatEffectHookBus"/>。
        /// 跳过 IsEnabled == false 的规则；未知触发器/目标/效果不抛异常并写入诊断告警。
        /// </summary>
        public IReadOnlyList<string> RegisterRules(
            CombatEffectHookBus bus,
            IReadOnlyList<CombatRoomRuleDefinition> rules,
            int basePriority = 0)
        {
            if (bus == null)
            {
                throw new ArgumentNullException(nameof(bus));
            }

            if (rules == null || rules.Count == 0)
            {
                return Array.Empty<string>();
            }

            var addedIds = new List<string>();

            for (int i = 0; i < rules.Count; i++)
            {
                CombatRoomRuleDefinition rule = rules[i];
                if (rule == null)
                {
                    RecordDiagnostic($"[RoomRuleDispatcher] Skipped null CombatRoomRuleDefinition at index {i}.", null);
                    continue;
                }

                if (!rule.IsEnabled)
                {
                    continue;
                }

                if (rule.Trigger == CombatTriggerTiming.None || rule.Trigger == CombatTriggerTiming.Custom)
                {
                    RecordDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{rule.RuleId}' has unexecutable trigger '{rule.Trigger}' (raw: '{rule.RawTrigger}'); skipped gracefully.",
                        null);
                    continue;
                }

                CombatTargetSelector selector = CombatTargetSelectorHelper.ParseOrCustom(
                    rule.TargetScope,
                    out string targetWarning);
                if (!string.IsNullOrEmpty(targetWarning))
                {
                    RecordDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{rule.RuleId}' targetScope '{rule.TargetScope}': {targetWarning}",
                        null);
                }

                string hookId = HookIdPrefix + rule.RuleId;
                var hook = new RoomRuleEffectHook(
                    hookId,
                    rule,
                    rule.Trigger,
                    selector,
                    basePriority + i,
                    RecordDiagnostic);

                bus.Register(hook);
                _registeredHookIds.Add(hookId);
                addedIds.Add(hookId);

                // T39 动态存活人数规则（如【齿轮协力】）：额外监听单位阵亡与完整大回合开始，实时重算避免滚雪球
                if (IsTrueExtraParam(rule, "dynamicPerAliveTarget"))
                {
                    if (rule.Trigger != CombatTriggerTiming.OnUnitDefeated)
                    {
                        string defeatedHookId = hookId + ":on_defeated";
                        var defeatedHook = new RoomRuleEffectHook(
                            defeatedHookId,
                            rule,
                            CombatTriggerTiming.OnUnitDefeated,
                            selector,
                            basePriority + i,
                            RecordDiagnostic);
                        bus.Register(defeatedHook);
                        _registeredHookIds.Add(defeatedHookId);
                    }

                    if (rule.Trigger != CombatTriggerTiming.OnFullRoundStart)
                    {
                        string roundHookId = hookId + ":on_round_start";
                        var roundHook = new RoomRuleEffectHook(
                            roundHookId,
                            rule,
                            CombatTriggerTiming.OnFullRoundStart,
                            selector,
                            basePriority + i,
                            RecordDiagnostic);
                        bus.Register(roundHook);
                        _registeredHookIds.Add(roundHookId);
                    }
                }
            }

            return addedIds.Count == 0 ? Array.Empty<string>() : addedIds;
        }

        private static bool IsTrueExtraParam(CombatRoomRuleDefinition rule, string key)
        {
            return rule != null
                && rule.ExtraParams != null
                && rule.ExtraParams.TryGetValue(key, out string raw)
                && string.Equals(raw?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>从指定总线注销本执行器登记的全部房间规则钩子。</summary>
        public void UnregisterAll(CombatEffectHookBus bus)
        {
            if (bus == null)
            {
                throw new ArgumentNullException(nameof(bus));
            }

            for (int i = 0; i < _registeredHookIds.Count; i++)
            {
                bus.Unregister(_registeredHookIds[i]);
            }

            _registeredHookIds.Clear();
        }

        /// <summary>清空已收集的诊断日志。</summary>
        public void ClearDiagnostics()
        {
            _diagnostics.Clear();
        }

        private void RecordDiagnostic(string message, CombatEffectContext context)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            _diagnostics.Add(message);
            _diagnosticSink?.Invoke(message);
            context?.ReportDiagnostic(message);
        }

        private sealed class RoomRuleEffectHook : ICombatEffectHook
        {
            private readonly CombatRoomRuleDefinition _rule;
            private readonly CombatTriggerTiming _triggerTiming;
            private readonly CombatTargetSelector _targetSelector;
            private readonly Action<string, CombatEffectContext> _reportDiagnostic;
            private int _rotateCursor;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming => _triggerTiming;
            public int Priority { get; }

            public RoomRuleEffectHook(
                string hookId,
                CombatRoomRuleDefinition rule,
                CombatTriggerTiming triggerTiming,
                CombatTargetSelector targetSelector,
                int priority,
                Action<string, CombatEffectContext> reportDiagnostic)
            {
                HookId = hookId;
                _rule = rule;
                _triggerTiming = triggerTiming;
                _targetSelector = targetSelector;
                Priority = priority;
                _reportDiagnostic = reportDiagnostic;
            }

            public bool CanTrigger(CombatEffectContext context)
            {
                if (context == null || !_rule.IsEnabled)
                {
                    return false;
                }

                if (IsTrueExtraParam(_rule, "requireSourceBossTrait"))
                {
                    return context.SourceUnit != null
                        && CharacterPassiveRuntime.HasBossTrait(context.SourceUnit);
                }

                return true;
            }

            public void Execute(CombatEffectContext context)
            {
                if (_targetSelector == CombatTargetSelector.None || _targetSelector == CombatTargetSelector.Custom)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' skipped execution: unsupported targetSelector '{_targetSelector}' (raw: '{_rule.TargetScope}').",
                        context);
                    return;
                }

                IReadOnlyList<ICharacterBase> targets = ResolveRuleTargets(context);
                if (targets.Count == 0)
                {
                    return;
                }

                switch (_rule.EffectKind)
                {
                    case RoomRuleEffectKind.ApplyShield:
                        ExecuteApplyShield(targets, context);
                        break;

                    case RoomRuleEffectKind.HealPercent:
                        ExecuteHealPercent(targets, context);
                        break;

                    case RoomRuleEffectKind.DamagePercent:
                        ExecuteDamagePercent(targets, context);
                        break;

                    case RoomRuleEffectKind.ApplyElementAttachment:
                        ExecuteApplyElementAttachment(targets, context);
                        break;

                    case RoomRuleEffectKind.GrantKeywords:
                        ExecuteGrantKeywords(targets, context);
                        break;

                    default:
                        _reportDiagnostic(
                            $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' effect '{_rule.EffectKind}' (raw: '{_rule.RawEffectKind}') is not implemented in runtime yet; skipped gracefully.",
                            context);
                        break;
                }
            }

            private IReadOnlyList<ICharacterBase> ResolveRuleTargets(CombatEffectContext context)
            {
                if (_rule.ExtraParams != null
                    && _rule.ExtraParams.TryGetValue("selectMode", out string selectMode)
                    && string.Equals(selectMode?.Trim(), "RotateOtherAliveAlly", StringComparison.OrdinalIgnoreCase))
                {
                    if (context.SourceUnit == null)
                    {
                        return Array.Empty<ICharacterBase>();
                    }

                    IReadOnlyList<ICharacterBase> sameTeam = context.SourceUnit.TeamSide == TeamSide.Enemy
                        ? context.EnemyUnits
                        : context.PlayerUnits;
                    var others = new List<ICharacterBase>();
                    if (sameTeam != null)
                    {
                        for (int i = 0; i < sameTeam.Count; i++)
                        {
                            ICharacterBase u = sameTeam[i];
                            if (u != null
                                && u.IsAlive
                                && u.CurrentHp > 0
                                && !StringComparer.Ordinal.Equals(u.InstanceId, context.SourceUnit.InstanceId))
                            {
                                others.Add(u);
                            }
                        }
                    }

                    if (others.Count == 0)
                    {
                        return Array.Empty<ICharacterBase>();
                    }

                    others.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
                    int chosenIndex = _rotateCursor % others.Count;
                    _rotateCursor = (_rotateCursor + 1) % int.MaxValue;
                    return new[] { others[chosenIndex] };
                }

                // 房间全局阵营选择器固定按玩家视角解析（AllAliveEnemies 恒为 context.EnemyUnits）
                if (_targetSelector == CombatTargetSelector.AllAliveEnemies
                    || _targetSelector == CombatTargetSelector.FrontRowEnemies
                    || _targetSelector == CombatTargetSelector.MidRowEnemies
                    || _targetSelector == CombatTargetSelector.BackRowEnemies
                    || _targetSelector == CombatTargetSelector.AllAliveAllies
                    || _targetSelector == CombatTargetSelector.FrontRowAllies
                    || _targetSelector == CombatTargetSelector.MidRowAllies
                    || _targetSelector == CombatTargetSelector.BackRowAllies)
                {
                    var roomContext = new CombatEffectContext(
                        timing: context.Timing,
                        roundIndex: context.RoundIndex,
                        sourceUnit: null,
                        attacker: null,
                        targetUnit: context.TargetUnit,
                        primaryTarget: context.PrimaryTarget,
                        playerUnits: context.PlayerUnits,
                        enemyUnits: context.EnemyUnits,
                        playerFormation: context.PlayerFormation,
                        enemyFormation: context.EnemyFormation,
                        damageAmount: context.DamageAmount,
                        reactionType: context.ReactionType,
                        diagnosticSink: context.DiagnosticSink,
                        triggerAssistAttack: context.TriggerAssistAttack,
                        firstMover: context.FirstMover,
                        emitCombatEvent: context.EmitCombatEvent);
                    return CombatTargetSelectorResolver.Resolve(_targetSelector, roomContext);
                }

                return CombatTargetSelectorResolver.Resolve(_targetSelector, context);
            }

            private void ExecuteGrantKeywords(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                if (_rule.Keywords == null || _rule.Keywords.Count == 0)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' GrantKeywords has empty keywords list; skipped.",
                        context);
                    return;
                }

                bool scaleByAliveCount = IsTrueExtraParam(_rule, "scaleByAliveTargetCount");
                bool dynamicPerAlive = IsTrueExtraParam(_rule, "dynamicPerAliveTarget");
                bool excludeBossTraitFromCount = IsTrueExtraParam(_rule, "excludeBossTraitFromCount");
                int aliveTargetCount = excludeBossTraitFromCount
                    ? CountAliveNonBossTargets(targets)
                    : targets.Count;

                for (int k = 0; k < _rule.Keywords.Count; k++)
                {
                    string rawKeyword = _rule.Keywords[k];
                    if (string.IsNullOrWhiteSpace(rawKeyword))
                    {
                        continue;
                    }

                    ParseKeywordAndValue(rawKeyword.Trim(), _rule.Value, out string keywordName, out int parsedValue);
                    int effectiveValue = scaleByAliveCount ? parsedValue * aliveTargetCount : parsedValue;

                    if (StringComparer.Ordinal.Equals(keywordName, "生命提升"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            ICharacterBase target = targets[i];
                            if (target != null && target.IsAlive && effectiveValue > 0)
                            {
                                int hpBefore = target.MaxHp;
                                target.ApplyHpBoostPercent(effectiveValue);
                                int delta = Math.Max(0, target.MaxHp - hpBefore);
                                EmitRoomRuleBuffEvent(
                                    context,
                                    target,
                                    rawAmount: effectiveValue,
                                    finalAmount: delta,
                                    triggerTags: new[] { _rule.DisplayName, $"生命提升-{effectiveValue}" },
                                    detailText: $"{_rule.DisplayName} 生命提升-{effectiveValue}");
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "受伤降低"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                            {
                                targets[i].ApplyDamageTakenDownPercent(effectiveValue);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "格挡强化"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                            {
                                targets[i].ApplyBlockRateBoostPercent(effectiveValue);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "灵盾"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            ICharacterBase target = targets[i];
                            if (target != null && target.IsAlive && effectiveValue > 0)
                            {
                                int shield = CharacterPassiveRuntime.CalculateSpiritShieldAmount(target.MaxHp, effectiveValue);
                                if (shield > 0)
                                {
                                    target.GainShield(shield);
                                    EmitRoomRuleBuffEvent(
                                        context,
                                        target,
                                        rawAmount: effectiveValue,
                                        finalAmount: shield,
                                        triggerTags: new[] { _rule.DisplayName, $"灵盾-{effectiveValue}" },
                                        detailText: $"{_rule.DisplayName} 灵盾+{shield}");
                                }
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "护盾"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            ICharacterBase target = targets[i];
                            if (target != null && target.IsAlive && effectiveValue > 0)
                            {
                                target.GainShield(effectiveValue);
                                EmitRoomRuleBuffEvent(
                                    context,
                                    target,
                                    rawAmount: effectiveValue,
                                    finalAmount: effectiveValue,
                                    triggerTags: new[] { _rule.DisplayName, $"护盾-{effectiveValue}" },
                                    detailText: $"{_rule.DisplayName} 护盾+{effectiveValue}");
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "伤害提升"))
                    {
                        if (dynamicPerAlive)
                        {
                            int totalPercent = aliveTargetCount * parsedValue;
                            double dynamicRate = totalPercent / 100.0;
                            ICharacterBase firstAlive = null;
                            for (int i = 0; i < targets.Count; i++)
                            {
                                ICharacterBase target = targets[i];
                                if (target != null && target.IsAlive)
                                {
                                    target.SetDynamicDamageUpRate(dynamicRate);
                                    if (firstAlive == null)
                                    {
                                        firstAlive = target;
                                    }
                                }
                            }

                            if (firstAlive != null)
                            {
                                string countLabel = excludeBossTraitFromCount
                                    ? $"存活{aliveTargetCount}枚非Boss齿轮"
                                    : $"存活{aliveTargetCount}敌";
                                EmitRoomRuleBuffEvent(
                                    context,
                                    firstAlive,
                                    rawAmount: aliveTargetCount,
                                    finalAmount: totalPercent,
                                    triggerTags: new[] { _rule.DisplayName, $"伤害提升-{totalPercent}" },
                                    detailText: $"{_rule.DisplayName}（{countLabel}，伤害+{totalPercent}%）");
                            }
                        }
                        else
                        {
                            for (int i = 0; i < targets.Count; i++)
                            {
                                if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                                {
                                    targets[i].ApplyDamageUpPercent(effectiveValue);
                                }
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "受伤提升"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                            {
                                targets[i].ApplyDamageTakenUpPercent(effectiveValue);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "连携"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive)
                            {
                                context.TriggerAssistAttack?.Invoke(targets[i], null);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "连携储备"))
                    {
                        int stacks = effectiveValue > 0 ? effectiveValue : 1;
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive)
                            {
                                targets[i].AddAssistReserve(stacks);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "生命补给"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                            {
                                targets[i].Heal(effectiveValue);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "生命恢复"))
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive && effectiveValue > 0)
                            {
                                targets[i].HealByMaxHpPercent(effectiveValue / 100.0);
                            }
                        }

                        continue;
                    }

                    if (StringComparer.Ordinal.Equals(keywordName, "回合获取"))
                    {
                        int turns = effectiveValue > 0 ? effectiveValue : 1;
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (targets[i] != null && targets[i].IsAlive)
                            {
                                targets[i].AddExtraTurns(turns);
                            }
                        }

                        continue;
                    }

                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' keyword '{rawKeyword}' is not implemented in runtime yet; skipped gracefully.",
                        context);
                }
            }

            private static int CountAliveNonBossTargets(IReadOnlyList<ICharacterBase> targets)
            {
                if (targets == null || targets.Count == 0)
                {
                    return 0;
                }

                int count = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase unit = targets[i];
                    if (unit != null && unit.IsAlive && !CharacterPassiveRuntime.HasBossTrait(unit))
                    {
                        count++;
                    }
                }

                return count;
            }

            private static void ParseKeywordAndValue(string rawKeyword, double? fallbackValue, out string keywordName, out int value)
            {
                int dashIndex = rawKeyword.IndexOf('-');
                if (dashIndex > 0 && dashIndex < rawKeyword.Length - 1)
                {
                    string prefix = rawKeyword.Substring(0, dashIndex).Trim();
                    string suffix = rawKeyword.Substring(dashIndex + 1).Trim();
                    if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    {
                        keywordName = prefix;
                        value = parsed;
                        return;
                    }
                }

                keywordName = rawKeyword;
                value = fallbackValue.HasValue
                    ? (int)Math.Round(fallbackValue.Value, MidpointRounding.AwayFromZero)
                    : 0;
            }

            private void ExecuteApplyShield(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                int shieldAmount = (int)Math.Round(_rule.Value ?? 0.0, MidpointRounding.AwayFromZero);
                if (shieldAmount <= 0)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' ApplyShield has non-positive value ({_rule.Value?.ToString() ?? "null"}); skipped.",
                        context);
                    return;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        target.GainShield(shieldAmount);
                    }
                }
            }

            private void ExecuteHealPercent(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                double ratio = NormalizePercentRatio(_rule.Value ?? 0.0);
                if (ratio <= 0.0)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' HealPercent has non-positive value ({_rule.Value?.ToString() ?? "null"}); skipped.",
                        context);
                    return;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        target.HealByMaxHpPercent(ratio);
                    }
                }
            }

            private void ExecuteDamagePercent(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                double ratio = NormalizePercentRatio(_rule.Value ?? 0.0);
                if (ratio <= 0.0)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' DamagePercent has non-positive value ({_rule.Value?.ToString() ?? "null"}); skipped.",
                        context);
                    return;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target == null || !target.IsAlive)
                    {
                        continue;
                    }

                    int rawDamage = (int)Math.Round(target.MaxHp * ratio, MidpointRounding.AwayFromZero);
                    if (rawDamage <= 0)
                    {
                        continue;
                    }

                    int absorbed = target.AbsorbDamageWithShield(rawDamage);
                    int hpDamage = Math.Max(0, rawDamage - absorbed);
                    if (hpDamage > 0)
                    {
                        target.TakeDamage(hpDamage);
                    }
                }
            }

            private void ExecuteApplyElementAttachment(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                if (_rule.Element == ElementType.None)
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' ApplyElementAttachment has ElementType.None; skipped.",
                        context);
                    return;
                }

                if (!ElementTypeUtility.IsDirectlyAttachable(_rule.Element))
                {
                    _reportDiagnostic(
                        $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' ApplyElementAttachment element '{_rule.Element}' is not directly attachable; skipped.",
                        context);
                    return;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        target.ApplyElementAttachment(_rule.Element);
                    }
                }
            }

            private static void EmitRoomRuleBuffEvent(
                CombatEffectContext context,
                ICharacterBase target,
                int rawAmount,
                int finalAmount,
                IReadOnlyList<string> triggerTags,
                string detailText)
            {
                if (context?.EmitCombatEvent == null || target == null)
                {
                    return;
                }

                context.EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: context.RoundIndex,
                    turnIndex: 0,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: target.TeamSide,
                    attackerId: target.InstanceId,
                    attackerSlot: target.SlotIndex,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: rawAmount,
                    finalAmount: finalAmount,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: triggerTags,
                    detailText: detailText,
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.AttachedElement,
                    targetIsFrozen: target.IsFrozen,
                    targetIsStealthed: target.IsStealthed,
                    targetIsFocused: target.HasFocus,
                    targetIsShackled: target.IsSpiritShackled));
            }

            private static double NormalizePercentRatio(double rawValue)
            {
                if (double.IsNaN(rawValue) || double.IsInfinity(rawValue) || rawValue <= 0.0)
                {
                    return 0.0;
                }

                return rawValue > 1.0 ? rawValue / 100.0 : rawValue;
            }
        }
    }
}
