using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
                    selector,
                    basePriority + i,
                    RecordDiagnostic);

                bus.Register(hook);
                _registeredHookIds.Add(hookId);
                addedIds.Add(hookId);
            }

            return addedIds.Count == 0 ? Array.Empty<string>() : addedIds;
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
            private readonly CombatTargetSelector _targetSelector;
            private readonly Action<string, CombatEffectContext> _reportDiagnostic;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming => _rule.Trigger;
            public int Priority { get; }

            public RoomRuleEffectHook(
                string hookId,
                CombatRoomRuleDefinition rule,
                CombatTargetSelector targetSelector,
                int priority,
                Action<string, CombatEffectContext> reportDiagnostic)
            {
                HookId = hookId;
                _rule = rule;
                _targetSelector = targetSelector;
                Priority = priority;
                _reportDiagnostic = reportDiagnostic;
            }

            public bool CanTrigger(CombatEffectContext context)
            {
                return context != null && _rule.IsEnabled;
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

                IReadOnlyList<ICharacterBase> targets = CombatTargetSelectorResolver.Resolve(_targetSelector, context);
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

                    default:
                        _reportDiagnostic(
                            $"[RoomRuleDispatcher] Rule '{_rule.RuleId}' effect '{_rule.EffectKind}' (raw: '{_rule.RawEffectKind}') is not implemented in runtime yet; skipped gracefully.",
                            context);
                        break;
                }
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
