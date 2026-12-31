using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 遗物模块化效果执行器（纯 C#，零 UnityEngine 依赖）：
    /// 将玩家已持有的 <see cref="RelicDefinition"/> 中的 <see cref="RelicEffectEntry"/> 转换为 <see cref="ICombatEffectHook"/>
    /// 注册到 <see cref="CombatEffectHookBus"/>，支持启用开关过滤、HookId 去重、优先级排序、空间目标解析，
    /// 以及 ApplyKeywordStatus / AddShield / ModifyPoints 三类基础效果闭环与未知效果优雅跳过。
    /// </summary>
    public sealed class RelicEffectDispatcher
    {
        private const string HookIdPrefix = "relic:";

        private readonly List<string> _diagnostics = new List<string>();
        private readonly ReadOnlyCollection<string> _readOnlyDiagnostics;
        private readonly List<string> _registeredHookIds = new List<string>();
        private readonly HashSet<string> _registeredHookIdSet = new HashSet<string>(StringComparer.Ordinal);
        private readonly ReadOnlyCollection<string> _readOnlyRegisteredHookIds;
        private readonly Action<string> _diagnosticSink;

        /// <summary>累计产生的只读诊断告警列表（不含异常中断）。</summary>
        public IReadOnlyList<string> Diagnostics => _readOnlyDiagnostics;

        /// <summary>已成功注册到总线的钩子 ID 列表（去重且保序）。</summary>
        public IReadOnlyList<string> RegisteredHookIds => _readOnlyRegisteredHookIds;

        public RelicEffectDispatcher(Action<string> diagnosticSink = null)
        {
            _diagnosticSink = diagnosticSink;
            _readOnlyDiagnostics = new ReadOnlyCollection<string>(_diagnostics);
            _readOnlyRegisteredHookIds = new ReadOnlyCollection<string>(_registeredHookIds);
        }

        /// <summary>
        /// 将玩家已持有遗物的触发效果注册到指定 <see cref="CombatEffectHookBus"/>。
        /// 跳过 IsEnabled == false 的条目；未知触发器不抛异常并写入诊断告警；相同 HookId 自动去重覆盖。
        /// </summary>
        public IReadOnlyList<string> RegisterRelics(
            CombatEffectHookBus bus,
            IReadOnlyList<RelicDefinition> ownedRelics,
            int basePriority = 100,
            VoidFuseRuntime voidFuseRuntime = null)
        {
            if (bus == null)
            {
                throw new ArgumentNullException(nameof(bus));
            }

            if (ownedRelics == null || ownedRelics.Count == 0)
            {
                return Array.Empty<string>();
            }

            var addedIds = new List<string>();
            var addedSet = new HashSet<string>(StringComparer.Ordinal);
            int orderOffset = 0;

            for (int r = 0; r < ownedRelics.Count; r++)
            {
                RelicDefinition relic = ownedRelics[r];
                if (relic == null)
                {
                    RecordDiagnostic($"[RelicEffectDispatcher] Skipped null RelicDefinition at index {r}.", null);
                    continue;
                }

                IReadOnlyList<RelicEffectEntry> effects = relic.TriggerEffects;
                if (effects == null || effects.Count == 0)
                {
                    continue;
                }

                for (int e = 0; e < effects.Count; e++)
                {
                    RelicEffectEntry entry = effects[e];
                    if (entry == null)
                    {
                        RecordDiagnostic(
                            $"[RelicEffectDispatcher] Skipped null RelicEffectEntry at index {e} on relic '{relic.RelicId}'.",
                            null);
                        continue;
                    }

                    if (!entry.IsEnabled)
                    {
                        continue;
                    }

                    if (entry.Trigger == CombatTriggerTiming.None || entry.Trigger == CombatTriggerTiming.Custom)
                    {
                        RecordDiagnostic(
                            $"[RelicEffectDispatcher] Relic '{relic.RelicId}' effect '{entry.EffectId}' has unexecutable trigger '{entry.Trigger}' (raw: '{entry.RawTrigger}'); skipped gracefully.",
                            null);
                        continue;
                    }

                    if (entry.EffectType == RelicEffectType.ApplyKeywordStatus
                        && entry.Trigger != CombatTriggerTiming.OnBattleStart
                        && CombatEffectExecutor.TryParseKeywordToken(entry.KeywordToken, entry.Value, out string parsedKw, out _)
                        && CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(parsedKw))
                    {
                        RecordDiagnostic(
                            $"[RelicEffectDispatcher] Relic '{relic.RelicId}' effect '{entry.EffectId}' attempts to apply battle-start-only speed keyword '{entry.KeywordToken}' at forbidden trigger '{entry.Trigger}'; ignored.",
                            null);
                        continue;
                    }

                    string hookId = HookIdPrefix + relic.RelicId + ":" + entry.EffectId;
                    var hook = new RelicEffectHook(
                        hookId,
                        relic,
                        entry,
                        basePriority + orderOffset,
                        RecordDiagnostic,
                        voidFuseRuntime);

                    orderOffset++;
                    bus.Register(hook);

                    if (_registeredHookIdSet.Add(hookId))
                    {
                        _registeredHookIds.Add(hookId);
                    }

                    if (addedSet.Add(hookId))
                    {
                        addedIds.Add(hookId);
                    }
                }
            }

            return addedIds.Count == 0 ? Array.Empty<string>() : addedIds;
        }

        /// <summary>从指定总线注销本执行器登记的全部遗物钩子。</summary>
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
            _registeredHookIdSet.Clear();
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

        private sealed class RelicEffectHook : ICombatEffectHook
        {
            private readonly RelicDefinition _relic;
            private readonly RelicEffectEntry _entry;
            private readonly Action<string, CombatEffectContext> _reportDiagnostic;
            private readonly VoidFuseRuntime _voidFuseRuntime;
            private int _lastTriggeredRound = int.MinValue;
            private int _triggersInCurrentRound;
            private int _triggersInBattle;
            private bool _reportedUnknownSideFilter;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming => _entry.Trigger;
            public int Priority { get; }

            public RelicEffectHook(
                string hookId,
                RelicDefinition relic,
                RelicEffectEntry entry,
                int priority,
                Action<string, CombatEffectContext> reportDiagnostic,
                VoidFuseRuntime voidFuseRuntime = null)
            {
                HookId = hookId;
                _relic = relic;
                _entry = entry;
                Priority = priority;
                _reportDiagnostic = reportDiagnostic;
                _voidFuseRuntime = voidFuseRuntime;
            }

            public bool CanTrigger(CombatEffectContext context)
            {
                if (context == null || !_entry.IsEnabled)
                {
                    return false;
                }

                if (!MatchesRoundConstraints(context.RoundIndex))
                {
                    return false;
                }

                if (!MatchesSideFilter(context))
                {
                    return false;
                }

                if (_entry.MaxTriggersPerBattle.HasValue && _triggersInBattle >= _entry.MaxTriggersPerBattle.Value)
                {
                    return false;
                }

                if (_entry.MaxTriggersPerRound.HasValue)
                {
                    int roundTriggers = context.RoundIndex == _lastTriggeredRound ? _triggersInCurrentRound : 0;
                    if (roundTriggers >= _entry.MaxTriggersPerRound.Value)
                    {
                        return false;
                    }
                }

                return true;
            }

            public void Execute(CombatEffectContext context)
            {
                if (!CanTrigger(context))
                {
                    return;
                }

                if (_entry.TargetScope == CombatTargetSelector.None || _entry.TargetScope == CombatTargetSelector.Custom)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' skipped execution: unsupported targetScope '{_entry.TargetScope}' (raw: '{_entry.RawTargetScope}').",
                        context);
                    return;
                }

                if (!IsSupportedEffectType(_entry.EffectType))
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' has unsupported effectType '{_entry.EffectType}' (raw: '{_entry.RawEffectType}'); skipped gracefully.",
                        context);
                    return;
                }

                RecordTriggerExecution(context.RoundIndex);

                IReadOnlyList<ICharacterBase> targets = ResolveRelicTargets(context);
                if (targets.Count == 0)
                {
                    return;
                }

                switch (_entry.EffectType)
                {
                    case RelicEffectType.ApplyKeywordStatus:
                        ExecuteApplyKeywordStatus(targets, context);
                        break;

                    case RelicEffectType.AddShield:
                        ExecuteAddShield(targets, context);
                        break;

                    case RelicEffectType.ModifyPoints:
                        ExecuteModifyPoints(targets, context);
                        break;

                    case RelicEffectType.AddShieldPercent:
                        ExecuteAddShieldPercent(targets, context);
                        break;

                    case RelicEffectType.HealPercent:
                        ExecuteHealPercent(targets, context);
                        break;

                    case RelicEffectType.DealDamagePercent:
                        ExecuteDealDamagePercent(targets, context);
                        break;
                }
            }

            private static bool IsSupportedEffectType(RelicEffectType effectType)
            {
                switch (effectType)
                {
                    case RelicEffectType.ApplyKeywordStatus:
                    case RelicEffectType.AddShield:
                    case RelicEffectType.ModifyPoints:
                    case RelicEffectType.AddShieldPercent:
                    case RelicEffectType.HealPercent:
                    case RelicEffectType.DealDamagePercent:
                        return true;
                    default:
                        return false;
                }
            }

            private bool MatchesRoundConstraints(int roundIndex)
            {
                if (_entry.RoundEquals.HasValue && roundIndex != _entry.RoundEquals.Value)
                {
                    return false;
                }

                if (_entry.RoundMin.HasValue && roundIndex < _entry.RoundMin.Value)
                {
                    return false;
                }

                if (_entry.RoundMax.HasValue && roundIndex > _entry.RoundMax.Value)
                {
                    return false;
                }

                return true;
            }

            private bool MatchesSideFilter(CombatEffectContext context)
            {
                string filter = _entry.TriggerSideFilter;
                if (string.IsNullOrWhiteSpace(filter)
                    || StringComparer.OrdinalIgnoreCase.Equals(filter, "Any"))
                {
                    return true;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "PlayerOnly")
                    || StringComparer.OrdinalIgnoreCase.Equals(filter, "Player"))
                {
                    ICharacterBase subject = context.SourceUnit ?? context.TargetUnit ?? context.Attacker;
                    return subject != null && subject.TeamSide == TeamSide.Player;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "EnemyOnly")
                    || StringComparer.OrdinalIgnoreCase.Equals(filter, "Enemy"))
                {
                    ICharacterBase subject = context.SourceUnit ?? context.TargetUnit ?? context.Attacker;
                    return subject != null && subject.TeamSide == TeamSide.Enemy;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "PlayerAttacker"))
                {
                    ICharacterBase attacker = context.Attacker ?? context.SourceUnit;
                    return attacker != null && attacker.TeamSide == TeamSide.Player;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "EnemyAttacker"))
                {
                    ICharacterBase attacker = context.Attacker ?? context.SourceUnit;
                    return attacker != null && attacker.TeamSide == TeamSide.Enemy;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "PlayerTarget"))
                {
                    ICharacterBase target = context.TargetUnit ?? context.PrimaryTarget ?? context.SourceUnit;
                    return target != null && target.TeamSide == TeamSide.Player;
                }

                if (StringComparer.OrdinalIgnoreCase.Equals(filter, "EnemyTarget"))
                {
                    ICharacterBase target = context.TargetUnit ?? context.PrimaryTarget ?? context.SourceUnit;
                    return target != null && target.TeamSide == TeamSide.Enemy;
                }

                if (!_reportedUnknownSideFilter)
                {
                    _reportedUnknownSideFilter = true;
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' has unknown triggerSideFilter '{filter}'; skipped gracefully.",
                        context);
                }

                return false;
            }

            private void RecordTriggerExecution(int roundIndex)
            {
                if (roundIndex != _lastTriggeredRound)
                {
                    _lastTriggeredRound = roundIndex;
                    _triggersInCurrentRound = 0;
                }

                _triggersInCurrentRound++;
                _triggersInBattle++;
            }

            private bool IsTrueExtraParam(string key)
            {
                return _entry.ExtraParams != null
                    && _entry.ExtraParams.TryGetValue(key, out string raw)
                    && StringComparer.OrdinalIgnoreCase.Equals(raw?.Trim(), "true");
            }

            private IReadOnlyList<ICharacterBase> ResolveRelicTargets(CombatEffectContext context)
            {
                CombatTargetSelector selector = _entry.TargetScope;

                // 遗物属于我方全局阵营加成：阵营类选择器固定按玩家视角解析（AllAliveAllies 恒为 context.PlayerUnits）
                if (selector == CombatTargetSelector.AllAliveAllies
                    || selector == CombatTargetSelector.FrontRowAllies
                    || selector == CombatTargetSelector.MidRowAllies
                    || selector == CombatTargetSelector.BackRowAllies
                    || selector == CombatTargetSelector.LowestHpAlly
                    || selector == CombatTargetSelector.AllAliveEnemies
                    || selector == CombatTargetSelector.FrontRowEnemies
                    || selector == CombatTargetSelector.MidRowEnemies
                    || selector == CombatTargetSelector.BackRowEnemies
                    || selector == CombatTargetSelector.HighestAtkEnemy)
                {
                    var playerPerspectiveContext = new CombatEffectContext(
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
                    return CombatTargetSelectorResolver.Resolve(selector, playerPerspectiveContext);
                }

                return CombatTargetSelectorResolver.Resolve(selector, context);
            }

            private void ExecuteApplyKeywordStatus(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                if (string.IsNullOrWhiteSpace(_entry.KeywordToken))
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' ApplyKeywordStatus has empty keywordToken; skipped.",
                        context);
                    return;
                }

                if (!CombatEffectExecutor.TryParseKeywordToken(
                    _entry.KeywordToken,
                    _entry.Value,
                    out string keywordName,
                    out int effectiveValue))
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' failed to parse keywordToken '{_entry.KeywordToken}'; skipped.",
                        context);
                    return;
                }

                if (CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(keywordName)
                    && !CombatEffectExecutor.CanApplySpeedKeywordInContext(context))
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' speed keyword '{_entry.KeywordToken}' is forbidden during active combat (timing={context.Timing}, round={context.RoundIndex}); ignored.",
                        context);
                    return;
                }

                bool handled;
                if (_voidFuseRuntime != null && VoidFuseRuntime.IsVoidInvertibleRelicEffect(_entry))
                {
                    handled = false;
                    for (int i = 0; i < targets.Count; i++)
                    {
                        ICharacterBase target = targets[i];
                        if (target == null || !target.IsAlive)
                        {
                            continue;
                        }

                        if (_voidFuseRuntime.ApplyTrackedVoidDebuff(
                            target: target,
                            sourceBuffId: _relic.RelicId,
                            effectId: _entry.EffectId,
                            rawKeywordToken: _entry.KeywordToken,
                            fallbackValue: _entry.Value,
                            context: context,
                            isPermanentVoidDebuff: true,
                            onApplied: (appliedTarget, appliedKeyword, rawAmt, finalAmt) =>
                                EmitRelicBuffEvent(context, appliedTarget, rawAmt, finalAmt, appliedKeyword)))
                        {
                            handled = true;
                        }
                    }
                }
                else
                {
                    handled = CombatEffectExecutor.ApplyParsedKeywordStatus(
                        targets,
                        keywordName,
                        effectiveValue,
                        context,
                        (target, appliedKeyword, rawAmt, finalAmt) =>
                            EmitRelicBuffEvent(context, target, rawAmt, finalAmt, appliedKeyword));
                }

                if (!handled)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' keyword '{_entry.KeywordToken}' is not implemented in runtime yet; skipped gracefully.",
                        context);
                }
            }

            private void ExecuteAddShield(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                int shieldAmount = (int)Math.Round(_entry.Value ?? 0.0, MidpointRounding.AwayFromZero);
                if (shieldAmount <= 0 && !string.IsNullOrWhiteSpace(_entry.KeywordToken))
                {
                    CombatEffectExecutor.TryParseKeywordToken(_entry.KeywordToken, _entry.Value, out _, out shieldAmount);
                }

                if (shieldAmount <= 0)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' AddShield has non-positive value ({_entry.Value?.ToString(CultureInfo.InvariantCulture) ?? "null"}); skipped.",
                        context);
                    return;
                }

                CombatEffectExecutor.AddShield(
                    targets,
                    shieldAmount,
                    (target, rawAmt, gained) => EmitRelicBuffEvent(context, target, rawAmt, gained, "护盾"));
            }

            private void ExecuteModifyPoints(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                int delta = (int)Math.Round(_entry.Value ?? 0.0, MidpointRounding.AwayFromZero);
                if (delta == 0 && !string.IsNullOrWhiteSpace(_entry.KeywordToken))
                {
                    CombatEffectExecutor.TryParseKeywordToken(_entry.KeywordToken, _entry.Value, out string kwName, out int parsed);
                    delta = StringComparer.Ordinal.Equals(kwName, "点数降低") ? -Math.Abs(parsed) : parsed;
                }

                if (delta == 0)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' ModifyPoints has zero value; skipped.",
                        context);
                    return;
                }

                CombatEffectExecutor.ModifyPoints(
                    targets,
                    delta,
                    (target, requestedDelta, actualSignedDelta) =>
                    {
                        if (actualSignedDelta > 0)
                        {
                            EmitRelicBuffEvent(context, target, requestedDelta, actualSignedDelta, "点数获取");
                        }
                        else if (actualSignedDelta < 0)
                        {
                            EmitRelicBuffEvent(context, target, -requestedDelta, -actualSignedDelta, "点数降低");
                        }
                    });
            }

            private void ExecuteAddShieldPercent(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                double ratio = CombatEffectExecutor.NormalizePercentRatio(_entry.Value ?? 0.0);
                if (ratio <= 0.0)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' AddShieldPercent has non-positive value ({_entry.Value?.ToString(CultureInfo.InvariantCulture) ?? "null"}); skipped.",
                        context);
                    return;
                }

                CombatEffectExecutor.AddShieldByMaxHpPercent(
                    targets,
                    ratio,
                    (target, rawAmt, gained) => EmitRelicBuffEvent(context, target, rawAmt, gained, "护盾"));
            }

            private void ExecuteHealPercent(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                double ratio = CombatEffectExecutor.NormalizePercentRatio(_entry.Value ?? 0.0);
                if (ratio <= 0.0)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' HealPercent has non-positive value ({_entry.Value?.ToString(CultureInfo.InvariantCulture) ?? "null"}); skipped.",
                        context);
                    return;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    CombatEffectExecutor.HealUnitByMaxHpPercent(
                        targets[i],
                        ratio,
                        (target, rawPct, healed) => EmitRelicBuffEvent(context, target, rawPct, healed, "生命恢复"));
                }
            }

            private void ExecuteDealDamagePercent(IReadOnlyList<ICharacterBase> targets, CombatEffectContext context)
            {
                double ratio = CombatEffectExecutor.NormalizePercentRatio(_entry.Value ?? 0.0);
                if (ratio <= 0.0)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' DealDamagePercent has non-positive value ({_entry.Value?.ToString(CultureInfo.InvariantCulture) ?? "null"}); skipped.",
                        context);
                    return;
                }

                bool bypassShield = IsTrueExtraParam("bypassShield");
                for (int i = 0; i < targets.Count; i++)
                {
                    CombatEffectExecutor.DealDirectDamageByMaxHpPercent(
                        targets[i],
                        ratio,
                        bypassShield,
                        (target, rawDamage, shieldAbsorbed, actualHpDamage) =>
                            EmitRelicDamageEvent(context, target, rawDamage, shieldAbsorbed, actualHpDamage));
                }
            }

            private void EmitRelicDamageEvent(
                CombatEffectContext context,
                ICharacterBase target,
                int rawDamage,
                int shieldAbsorbed,
                int actualHpDamage)
            {
                string mechanismLabel = !string.IsNullOrWhiteSpace(_relic.SpecialMechanismTag)
                    ? _relic.SpecialMechanismTag
                    : _relic.DisplayName;
                string shieldSuffix = shieldAbsorbed > 0 ? $"（护盾吸收 {shieldAbsorbed}）" : string.Empty;
                CombatEffectExecutor.EmitBuffTriggeredEvent(
                    context,
                    target,
                    rawAmount: rawDamage,
                    finalAmount: actualHpDamage,
                    triggerTags: new[] { _relic.DisplayName, mechanismLabel },
                    detailText: $"遗物【{_relic.DisplayName}】造成 {actualHpDamage} 点伤害{shieldSuffix}",
                    shieldAbsorbed: shieldAbsorbed);
            }

            private void EmitRelicBuffEvent(
                CombatEffectContext context,
                ICharacterBase target,
                int rawAmount,
                int finalAmount,
                string keywordName)
            {
                string tag = rawAmount > 0 ? $"{keywordName}-{rawAmount}" : keywordName;
                CombatEffectExecutor.EmitBuffTriggeredEvent(
                    context,
                    target,
                    rawAmount: rawAmount,
                    finalAmount: finalAmount,
                    triggerTags: new[] { _relic.DisplayName, tag },
                    detailText: $"遗物【{_relic.DisplayName}】触发 {tag}");
            }
        }
    }
}
