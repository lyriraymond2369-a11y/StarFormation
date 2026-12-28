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
            int basePriority = 100)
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

                    string hookId = HookIdPrefix + relic.RelicId + ":" + entry.EffectId;
                    var hook = new RelicEffectHook(
                        hookId,
                        relic,
                        entry,
                        basePriority + orderOffset,
                        RecordDiagnostic);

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

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming => _entry.Trigger;
            public int Priority { get; }

            public RelicEffectHook(
                string hookId,
                RelicDefinition relic,
                RelicEffectEntry entry,
                int priority,
                Action<string, CombatEffectContext> reportDiagnostic)
            {
                HookId = hookId;
                _relic = relic;
                _entry = entry;
                Priority = priority;
                _reportDiagnostic = reportDiagnostic;
            }

            public bool CanTrigger(CombatEffectContext context)
            {
                return context != null && _entry.IsEnabled;
            }

            public void Execute(CombatEffectContext context)
            {
                if (_entry.TargetScope == CombatTargetSelector.None || _entry.TargetScope == CombatTargetSelector.Custom)
                {
                    _reportDiagnostic(
                        $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' skipped execution: unsupported targetScope '{_entry.TargetScope}' (raw: '{_entry.RawTargetScope}').",
                        context);
                    return;
                }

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

                    default:
                        _reportDiagnostic(
                            $"[RelicEffectDispatcher] Relic '{_relic.RelicId}' effect '{_entry.EffectId}' has unsupported effectType '{_entry.EffectType}' (raw: '{_entry.RawEffectType}'); skipped gracefully.",
                            context);
                        break;
                }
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

                bool handled = CombatEffectExecutor.ApplyParsedKeywordStatus(
                    targets,
                    keywordName,
                    effectiveValue,
                    context,
                    (target, appliedKeyword, rawAmt, finalAmt) =>
                        EmitRelicBuffEvent(context, target, rawAmt, finalAmt, appliedKeyword));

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
