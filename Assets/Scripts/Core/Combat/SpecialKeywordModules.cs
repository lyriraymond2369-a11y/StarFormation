using System;
using System.Collections.Generic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 首批内置特殊机制词条模块集合（纯 C#，零 UnityEngine 依赖）：
    /// - 【时空断裂】 (OnUltimateHit -> Target / RowNextEnemy)
    /// - 【时空流转】 (OnAfterDamaged -> Self)
    /// - 【时空追溯】 (OnUltimateStart -> Self)
    /// - 【金盾鎏辉】 (OnBattleStart / OnFullRoundStart / OnUnitDefeated -> AllyTeam)
    /// - 【boss特性】 (OnBattleStart / OnAfterDamaged -> BossSystem)
    /// - 【融合】 (OnBattleStart / OnFullRoundStart / OnAfterDamaged -> Self / RandomEnemy / EnemyTeam)
    /// - 【插队】 / 【回合获取】 轻量模块注册适配（不改变原有行动队列结算顺序）
    /// </summary>
    public static class SpecialKeywordModuleIds
    {
        public const string SpacetimeRupture = "special_kw_spacetime_rupture";
        public const string SpacetimeFlow = "special_kw_spacetime_flow";
        public const string SpacetimeTrace = "special_kw_spacetime_trace";
        public const string GoldenShieldGlow = "special_kw_golden_shield_glow";
        public const string BossTrait = "special_kw_boss_trait";
        public const string VoidFuse = "special_kw_void_fuse";
        public const string CutIn = "special_kw_cut_in";
        public const string ExtraTurn = "special_kw_extra_turn";
    }

    /// <summary>
    /// 【时空断裂】特殊词条模块（OnUltimateHit -> Target / RowNextEnemy）：
    /// 大招命中判定为破击且造成实际伤害后，对原目标（若原目标阵亡则顺延至同排后方首个存活敌方）
    /// 追加 1 次本次实际伤害 100% 的后续伤害（遵守【集中】承伤重定向与【死亡复生】判定）。
    /// </summary>
    public sealed class SpacetimeRuptureSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnUltimateHit
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Target,
            SpecialKeywordApplierKind.RowNextEnemy
        };

        public string ModuleId => SpecialKeywordModuleIds.SpacetimeRupture;
        public string KeywordName => CharacterPassiveRuntime.SpacetimeRuptureTag;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 100;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null
                || context.Timing != CombatTriggerTiming.OnUltimateHit
                || !context.IsUltimate
                || context.DamageAmount <= 0
                || context.Actor == null
                || context.Target == null
                || context.PassiveRuntime == null)
            {
                return false;
            }

            return context.PassiveRuntime.ShouldApplySpacetimeRuptureOnUltimateHit(
                context.Actor,
                context.IsPierced);
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            ICharacterBase actor = context.Actor;
            ICharacterBase originalTarget = context.Target;
            int followUpDamage = context.DamageAmount;

            ICharacterBase ruptureTarget = IsAlive(originalTarget)
                ? originalTarget
                : context.FindRowNextEnemy?.Invoke(originalTarget);
            if (!IsAlive(ruptureTarget))
            {
                return false;
            }

            ICharacterBase damageReceiver = context.ResolveFocusRedirect != null
                ? context.ResolveFocusRedirect(ruptureTarget)
                : ruptureTarget;
            if (!IsAlive(damageReceiver))
            {
                return false;
            }

            bool focusRedirected = !ReferenceEquals(damageReceiver, ruptureTarget)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, ruptureTarget.InstanceId);

            int shieldPeakBefore = damageReceiver.MaxShield;
            int shieldAbsorbed = damageReceiver.AbsorbDamageWithShield(followUpDamage);
            int hpDamage = Math.Max(0, followUpDamage - shieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);
            bool ruptureRevived = damageReceiver.TryConsumePendingDeathRevive(
                out int ruptureRevivePct,
                out int ruptureReviveHp);
            bool defeated = !damageReceiver.IsAlive;

            var tagList = new List<string>(3) { CharacterPassiveRuntime.SpacetimeRuptureTag };
            if (focusRedirected)
            {
                tagList.Add("集中转移");
            }

            if (ruptureRevived)
            {
                tagList.Add($"死亡复生-{ruptureRevivePct}");
            }

            string[] tags = tagList.ToArray();

            int remainingShield = damageReceiver.CurrentShield;
            int maxShield = remainingShield > 0
                ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, damageReceiver.MaxShield))
                : 0;

            context.EventEmitter?.Invoke(new BattleCombatEvent(
                roundIndex: context.RoundIndex,
                turnIndex: context.TurnIndex,
                firstMover: context.FirstMover,
                eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: followUpDamage,
                finalAmount: actualDamage,
                remainingHp: damageReceiver.CurrentHp,
                maxHp: damageReceiver.MaxHp,
                triggerTags: tags,
                detailText: CharacterPassiveRuntime.SpacetimeRuptureTag,
                shieldAmount: remainingShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: maxShield,
                attachedElement: ElementType.None,
                reactionType: ElementReactionType.None,
                isReactionSecondary: true,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled,
                targetIsBurning: damageReceiver.IsAlive && damageReceiver.IsBurning));

            if (ruptureRevived)
            {
                context.EmitDeathReviveEvent?.Invoke(damageReceiver, ruptureRevivePct, ruptureReviveHp, context.TurnIndex);
            }

            if (defeated)
            {
                context.HandleUnitDefeated?.Invoke(
                    damageReceiver,
                    actor.TeamSide,
                    actor.InstanceId,
                    actor.SlotIndex,
                    context.TurnIndex,
                    followUpDamage,
                    actualDamage,
                    tags,
                    ElementReactionType.None,
                    CharacterPassiveRuntime.SpacetimeRuptureTag,
                    true);
            }

            return true;
        }

        private static bool IsAlive(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }
    }

    /// <summary>
    /// 【时空流转】特殊词条模块（OnAfterDamaged -> Self）：
    /// 每当己方有单位受击后，同阵营存活的【时空流转】持有者按槽位升序各获得【点数获取-1】。
    /// </summary>
    public sealed class SpacetimeFlowSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnAfterDamaged
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Self
        };

        public string ModuleId => SpecialKeywordModuleIds.SpacetimeFlow;
        public string KeywordName => CharacterPassiveRuntime.SpacetimeFlowTag;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 110;

        public bool CanExecute(SpecialKeywordContext context)
        {
            return context != null
                && context.Timing == CombatTriggerTiming.OnAfterDamaged
                && context.IsBattleOngoing
                && context.Target != null
                && context.PassiveRuntime != null
                && context.AllyTeam != null
                && context.AllyTeam.Count > 0;
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            IReadOnlyList<ICharacterBase> teamUnits = context.AllyTeam;
            var holders = new List<ICharacterBase>();
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase candidate = teamUnits[i];
                if (candidate != null
                    && candidate.IsAlive
                    && candidate.CurrentHp > 0
                    && context.PassiveRuntime.IsSpacetimeFlowActive(candidate))
                {
                    holders.Add(candidate);
                }
            }

            if (holders.Count == 0)
            {
                return false;
            }

            holders.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            for (int i = 0; i < holders.Count; i++)
            {
                ICharacterBase holder = holders[i];
                int gained = holder.GainUltimatePoints(1);

                context.EventEmitter?.Invoke(new BattleCombatEvent(
                    roundIndex: context.RoundIndex,
                    turnIndex: context.TurnIndex,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: holder.TeamSide,
                    attackerId: holder.InstanceId,
                    attackerSlot: holder.SlotIndex,
                    targetSide: holder.TeamSide,
                    targetId: holder.InstanceId,
                    targetSlot: holder.SlotIndex,
                    rawAmount: 1,
                    finalAmount: gained,
                    remainingHp: holder.CurrentHp,
                    maxHp: holder.MaxHp,
                    triggerTags: new[] { CharacterPassiveRuntime.SpacetimeFlowTag, "点数获取-1" },
                    detailText: $"{CharacterPassiveRuntime.SpacetimeFlowTag} 点数获取-1",
                    shieldAmount: holder.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: holder.MaxShield));
            }

            return true;
        }
    }

    /// <summary>
    /// 【时空追溯】特殊词条模块（OnUltimateStart -> Self）：
    /// 施放大招消耗点数时，按每消耗 1 点获得【战役激增-50】并输出统一可读事件。
    /// </summary>
    public sealed class SpacetimeTraceSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnUltimateStart
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Self
        };

        public string ModuleId => SpecialKeywordModuleIds.SpacetimeTrace;
        public string KeywordName => CharacterPassiveRuntime.SpacetimeTraceTag;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 100;

        public bool CanExecute(SpecialKeywordContext context)
        {
            return context != null
                && context.Timing == CombatTriggerTiming.OnUltimateStart
                && context.Actor != null
                && context.Actor.IsAlive
                && context.Actor.CurrentHp > 0
                && context.ConsumedPoints > 0
                && context.PassiveRuntime != null
                && context.PassiveRuntime.IsSpacetimeTraceActive(context.Actor);
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            ICharacterBase actor = context.Actor;
            int consumedPoints = context.ConsumedPoints;
            int totalSurgePercent = consumedPoints * 50;
            actor.ApplyBattleSurge(totalSurgePercent);
            string surgeTag = $"战役激增-{totalSurgePercent}";

            context.EventEmitter?.Invoke(new BattleCombatEvent(
                roundIndex: context.RoundIndex,
                turnIndex: context.TurnIndex,
                firstMover: context.FirstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: actor.TeamSide,
                targetId: actor.InstanceId,
                targetSlot: actor.SlotIndex,
                rawAmount: totalSurgePercent,
                finalAmount: totalSurgePercent,
                remainingHp: actor.CurrentHp,
                maxHp: actor.MaxHp,
                triggerTags: new[] { CharacterPassiveRuntime.SpacetimeTraceTag, surgeTag },
                detailText: $"{CharacterPassiveRuntime.SpacetimeTraceTag} 消耗{consumedPoints}点 {surgeTag}",
                shieldAmount: actor.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: actor.MaxShield));

            return true;
        }
    }

    /// <summary>
    /// 【金盾鎏辉】特殊词条模块（OnBattleStart / OnFullRoundStart / OnUnitDefeated -> AllyTeam）：
    /// - OnBattleStart：扫描前排第 1 纵列（Col == 0）的【磐岩·黄金】并登记激活；
    /// - OnFullRoundStart（第 1 完整大回合）：为己方存活全体施加【灵盾-20】；
    /// - OnUnitDefeated：已激活单位阵亡时，为己方剩余存活全体施加【灵盾-20】。
    /// </summary>
    public sealed class GoldenShieldGlowSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnBattleStart,
            CombatTriggerTiming.OnFullRoundStart,
            CombatTriggerTiming.OnUnitDefeated
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.AllyTeam
        };

        public string ModuleId => SpecialKeywordModuleIds.GoldenShieldGlow;
        public string KeywordName => CharacterPassiveRuntime.GoldenShieldGlowTag;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 100;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null || context.PassiveRuntime == null)
            {
                return false;
            }

            switch (context.Timing)
            {
                case CombatTriggerTiming.OnBattleStart:
                    return context.AllyTeam != null && context.AllyTeam.Count > 0;
                case CombatTriggerTiming.OnFullRoundStart:
                    return context.RoundIndex == 1
                        && context.PassiveRuntime.HasAnyActiveGoldenShieldGlow
                        && context.AllyTeam != null
                        && context.AllyTeam.Count > 0;
                case CombatTriggerTiming.OnUnitDefeated:
                    return context.Actor != null
                        && context.PassiveRuntime.IsGoldenShieldGlowActive(context.Actor)
                        && context.AllyTeam != null
                        && context.AllyTeam.Count > 0;
                default:
                    return false;
            }
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            if (context.Timing == CombatTriggerTiming.OnBattleStart)
            {
                bool anyActivated = false;
                IReadOnlyList<ICharacterBase> teamUnits = context.AllyTeam;
                for (int i = 0; i < teamUnits.Count; i++)
                {
                    if (context.PassiveRuntime.TryActivateGoldenShieldGlow(teamUnits[i]))
                    {
                        anyActivated = true;
                    }
                }

                return anyActivated;
            }

            if (context.Timing == CombatTriggerTiming.OnFullRoundStart)
            {
                bool triggered = false;
                List<ICharacterBase> aliveSorted = CharacterPassiveRuntime.SortAliveUnitsBySlot(context.AllyTeam);
                for (int i = 0; i < aliveSorted.Count; i++)
                {
                    ICharacterBase holder = aliveSorted[i];
                    if (!context.PassiveRuntime.IsGoldenShieldGlowActive(holder))
                    {
                        continue;
                    }

                    ApplyTeamSpiritShield(
                        holder,
                        context.AllyTeam,
                        context.RoundIndex,
                        turnIndex: 0,
                        context.FirstMover,
                        context.EventEmitter);
                    triggered = true;
                }

                return triggered;
            }

            if (context.Timing == CombatTriggerTiming.OnUnitDefeated)
            {
                ApplyTeamSpiritShield(
                    context.Actor,
                    context.AllyTeam,
                    context.RoundIndex,
                    context.TurnIndex,
                    context.FirstMover,
                    context.EventEmitter);
                return true;
            }

            return false;
        }

        private static void ApplyTeamSpiritShield(
            ICharacterBase source,
            IReadOnlyList<ICharacterBase> teamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            List<ICharacterBase> aliveAllies = CharacterPassiveRuntime.SortAliveUnitsBySlot(teamUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                CharacterPassiveRuntime.ApplySpiritShield(
                    source: source,
                    target: aliveAllies[i],
                    percent: CharacterPassiveRuntime.GoldenShieldGlowSpiritShieldPercent,
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    emitEvent: emitEvent,
                    sourcePassiveTag: CharacterPassiveRuntime.GoldenShieldGlowTag);
            }
        }
    }

    /// <summary>
    /// 【boss特性】特殊词条模块（OnBattleStart / OnAfterDamaged -> BossSystem）：
    /// - OnBattleStart：为具有【boss特性】的单位施加开战【伤害提升-15】【连击-1】【群攻-1】，
    ///   并为【九重齿轮主脑】初始化阶段一【死亡复生-50】x2 与【集中-全体】；
    /// - OnAfterDamaged：驱动【九重齿轮主脑】死亡复生阶段切换（P1 -> P2 -> P3）以及阶段三造成伤害后的【伤害提升-15】+【战役激增-50】。
    /// </summary>
    public sealed class BossTraitSpecialKeywordModule : ISpecialKeywordModule
    {
        public const string SubActionTraitInit = "TraitInit";
        public const string SubActionOvermindInit = "OvermindInit";

        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnBattleStart,
            CombatTriggerTiming.OnAfterDamaged
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.BossSystem
        };

        public string ModuleId => SpecialKeywordModuleIds.BossTrait;
        public string KeywordName => CharacterPassiveRuntime.BossTraitTag;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 100;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null || context.PassiveRuntime == null)
            {
                return false;
            }

            if (context.Timing == CombatTriggerTiming.OnBattleStart)
            {
                return context.Actor != null && context.Actor.IsAlive && context.Actor.CurrentHp > 0;
            }

            if (context.Timing == CombatTriggerTiming.OnAfterDamaged)
            {
                if (context.IsDeathRevived)
                {
                    return context.Actor != null
                        && context.Actor.IsAlive
                        && context.Actor.CurrentHp > 0
                        && !string.IsNullOrWhiteSpace(context.Actor.InstanceId);
                }

                return context.Attacker != null
                    && context.Attacker.IsAlive
                    && context.Attacker.CurrentHp > 0
                    && context.DamageAmount > 0
                    && !string.IsNullOrWhiteSpace(context.Attacker.InstanceId);
            }

            return false;
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            if (context.Timing == CombatTriggerTiming.OnBattleStart)
            {
                return ExecuteBattleStart(context);
            }

            if (context.Timing == CombatTriggerTiming.OnAfterDamaged)
            {
                return context.IsDeathRevived
                    ? ExecuteOvermindPhaseTransition(context)
                    : ExecuteOvermindPhaseThreeAfterDamage(context);
            }

            return false;
        }

        private static bool ExecuteBattleStart(SpecialKeywordContext context)
        {
            ICharacterBase unit = context.Actor;
            bool executed = false;
            bool runTraitInit = string.IsNullOrEmpty(context.SubAction)
                || StringComparer.Ordinal.Equals(context.SubAction, SubActionTraitInit);
            bool runOvermindInit = string.IsNullOrEmpty(context.SubAction)
                || StringComparer.Ordinal.Equals(context.SubAction, SubActionOvermindInit);

            if (runTraitInit
                && CharacterPassiveRuntime.HasBossTrait(unit)
                && !string.IsNullOrWhiteSpace(unit.InstanceId)
                && context.PassiveRuntime.TryRegisterBossTraitUnit(unit.InstanceId))
            {
                unit.SetBossTrait(true);
                CharacterPassiveRuntime.ApplyDamageUp(
                    source: unit,
                    target: unit,
                    percent: 15,
                    roundIndex: 0,
                    turnIndex: 0,
                    firstMover: context.FirstMover,
                    emitEvent: context.EventEmitter,
                    sourcePassiveTag: CharacterPassiveRuntime.BossTraitTag);

                unit.AddMultiHitBonus(1);
                context.EventEmitter?.Invoke(new BattleCombatEvent(
                    roundIndex: 0,
                    turnIndex: 0,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { CharacterPassiveRuntime.BossTraitTag, "连击-1" },
                    detailText: "boss特性 连击-1",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield));

                unit.AddAoeExtraBonus(1);
                context.EventEmitter?.Invoke(new BattleCombatEvent(
                    roundIndex: 0,
                    turnIndex: 0,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { CharacterPassiveRuntime.BossTraitTag, "群攻-1" },
                    detailText: "boss特性 群攻-1",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield));

                executed = true;
            }

            if (runOvermindInit
                && CharacterPassiveRuntime.IsNineGearOvermindBoss(unit)
                && !string.IsNullOrWhiteSpace(unit.InstanceId))
            {
                context.PassiveRuntime.SetOvermindBossPhase(unit.InstanceId, 1);
                if (unit.DeathReviveStacks == 0)
                {
                    unit.AddDeathRevive(50);
                    unit.AddDeathRevive(50);
                }

                if (!unit.HasFocus)
                {
                    CharacterBase.ApplyTeamFocus(unit, FocusMode.All, context.AllyTeam);
                    context.EventEmitter?.Invoke(new BattleCombatEvent(
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: context.FirstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: unit.TeamSide,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: unit.CurrentHp,
                        maxHp: unit.MaxHp,
                        triggerTags: new[] { "阶段一", "集中", "集中-全体" },
                        detailText: "阶段一 集中-全体",
                        shieldAmount: unit.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: unit.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: unit.AttachedElement,
                        targetIsFrozen: unit.IsFrozen,
                        targetIsStealthed: unit.IsStealthed,
                        targetIsFocused: unit.HasFocus,
                        targetIsShackled: unit.IsSpiritShackled));
                }

                executed = true;
            }

            return executed;
        }

        private static bool ExecuteOvermindPhaseTransition(SpecialKeywordContext context)
        {
            ICharacterBase unit = context.Actor;
            if (!context.PassiveRuntime.TryGetOvermindBossPhase(unit.InstanceId, out int currentPhase))
            {
                if (!CharacterPassiveRuntime.IsNineGearOvermindBoss(unit))
                {
                    return false;
                }

                currentPhase = 1;
            }

            if (currentPhase <= 1)
            {
                context.PassiveRuntime.SetOvermindBossPhase(unit.InstanceId, 2);
                unit.ClearFocus();
                unit.ApplyBattleSurge(100);

                context.EventEmitter?.Invoke(new BattleCombatEvent(
                    roundIndex: context.RoundIndex,
                    turnIndex: context.TurnIndex,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 100,
                    finalAmount: 2,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { "阶段二", "战役激增-100" },
                    detailText: "死亡复生切换至阶段二：清除集中-全体，获得战役激增-100",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.AttachedElement,
                    targetIsFrozen: unit.IsFrozen,
                    targetIsStealthed: unit.IsStealthed,
                    targetIsFocused: unit.HasFocus,
                    targetIsShackled: unit.IsSpiritShackled));
                return true;
            }

            if (currentPhase == 2)
            {
                context.PassiveRuntime.SetOvermindBossPhase(unit.InstanceId, 3);

                context.EventEmitter?.Invoke(new BattleCombatEvent(
                    roundIndex: context.RoundIndex,
                    turnIndex: context.TurnIndex,
                    firstMover: context.FirstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 100,
                    finalAmount: 3,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { "阶段三" },
                    detailText: "死亡复生切换至阶段三：每次造成伤害后获得伤害提升-15与战役激增-50",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.AttachedElement,
                    targetIsFrozen: unit.IsFrozen,
                    targetIsStealthed: unit.IsStealthed,
                    targetIsFocused: unit.HasFocus,
                    targetIsShackled: unit.IsSpiritShackled));
                return true;
            }

            return false;
        }

        private static bool ExecuteOvermindPhaseThreeAfterDamage(SpecialKeywordContext context)
        {
            ICharacterBase attacker = context.Attacker;
            if (!context.PassiveRuntime.TryGetOvermindBossPhase(attacker.InstanceId, out int phase) || phase < 3)
            {
                return false;
            }

            CharacterPassiveRuntime.ApplyDamageUp(
                source: attacker,
                target: attacker,
                percent: 15,
                roundIndex: context.RoundIndex,
                turnIndex: context.TurnIndex,
                firstMover: context.FirstMover,
                emitEvent: context.EventEmitter,
                sourcePassiveTag: "阶段三");

            attacker.ApplyBattleSurge(50);
            context.EventEmitter?.Invoke(new BattleCombatEvent(
                roundIndex: context.RoundIndex,
                turnIndex: context.TurnIndex,
                firstMover: context.FirstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: attacker.TeamSide,
                attackerId: attacker.InstanceId,
                attackerSlot: attacker.SlotIndex,
                targetSide: attacker.TeamSide,
                targetId: attacker.InstanceId,
                targetSlot: attacker.SlotIndex,
                rawAmount: 50,
                finalAmount: 50,
                remainingHp: attacker.CurrentHp,
                maxHp: attacker.MaxHp,
                triggerTags: new[] { "阶段三", "战役激增-50" },
                detailText: "阶段三 战役激增-50",
                shieldAmount: attacker.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: attacker.MaxShield));

            return true;
        }
    }

    /// <summary>
    /// 【融合】特殊词条模块（OnBattleStart / OnFullRoundStart / OnAfterDamaged -> Self / RandomEnemy / EnemyTeam）：
    /// 直接桥接现有 <see cref="VoidFuseRuntime"/>，保持 T87/T88 虚无逆转与反噬语义 100% 等价。
    /// </summary>
    public sealed class VoidFuseSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnBattleStart,
            CombatTriggerTiming.OnFullRoundStart,
            CombatTriggerTiming.OnAfterDamaged
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Self,
            SpecialKeywordApplierKind.RandomEnemy,
            SpecialKeywordApplierKind.EnemyTeam
        };

        public string ModuleId => SpecialKeywordModuleIds.VoidFuse;
        public string KeywordName => "融合";
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 120;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null || context.VoidFuseRuntime == null)
            {
                return false;
            }

            return context.Timing == CombatTriggerTiming.OnBattleStart
                || context.Timing == CombatTriggerTiming.OnFullRoundStart
                || context.Timing == CombatTriggerTiming.OnAfterDamaged;
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            CombatEffectContext effectContext = context.BattleContext ?? new CombatEffectContext(
                timing: context.Timing,
                roundIndex: context.RoundIndex,
                sourceUnit: context.Actor,
                attacker: context.Attacker,
                targetUnit: context.Target,
                primaryTarget: context.Target,
                playerUnits: context.PlayerUnits.Count > 0 ? context.PlayerUnits : context.AllyTeam,
                enemyUnits: context.EnemyUnits.Count > 0 ? context.EnemyUnits : context.EnemyTeam,
                damageAmount: context.DamageAmount,
                firstMover: context.FirstMover,
                emitCombatEvent: context.EventEmitter);

            return context.VoidFuseRuntime.ExecuteForSpecialModule(
                context.Timing,
                context.ApplierKind,
                effectContext,
                context.Target ?? context.Actor);
        }
    }

    /// <summary>
    /// 【插队】特殊词条轻量模块注册适配（仅负责通过统一模块接口施加【插队】标记，不改变原有行动队列结算顺序）。
    /// </summary>
    public sealed class CutInSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnBattleStart,
            CombatTriggerTiming.OnFullRoundStart,
            CombatTriggerTiming.OnBeforeAction,
            CombatTriggerTiming.OnAfterAction,
            CombatTriggerTiming.OnBasicAttackHit,
            CombatTriggerTiming.OnUltimateStart,
            CombatTriggerTiming.OnUltimateHit,
            CombatTriggerTiming.OnUltimateResolved,
            CombatTriggerTiming.OnAfterDamaged,
            CombatTriggerTiming.OnElementReaction,
            CombatTriggerTiming.OnUnitDefeated
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Self,
            SpecialKeywordApplierKind.Target,
            SpecialKeywordApplierKind.AllyTeam
        };

        public string ModuleId => SpecialKeywordModuleIds.CutIn;
        public string KeywordName => CombatEffectExecutor.CutInKeywordDisplayName;
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 150;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null)
            {
                return false;
            }

            switch (context.ApplierKind)
            {
                case SpecialKeywordApplierKind.Self:
                    return context.Actor != null && context.Actor.IsAlive;
                case SpecialKeywordApplierKind.Target:
                    return context.Target != null && context.Target.IsAlive;
                case SpecialKeywordApplierKind.AllyTeam:
                    return context.AllyTeam != null && context.AllyTeam.Count > 0;
                default:
                    return false;
            }
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            if (context.ApplierKind == SpecialKeywordApplierKind.Self)
            {
                return ApplyCutInToUnit(context, context.Actor);
            }

            if (context.ApplierKind == SpecialKeywordApplierKind.Target)
            {
                return ApplyCutInToUnit(context, context.Target);
            }

            bool anyApplied = false;
            IReadOnlyList<ICharacterBase> allies = context.AllyTeam;
            for (int i = 0; i < allies.Count; i++)
            {
                ICharacterBase ally = allies[i];
                if (ally != null && ally.IsAlive && ApplyCutInToUnit(context, ally))
                {
                    anyApplied = true;
                }
            }

            return anyApplied;
        }

        private static bool ApplyCutInToUnit(SpecialKeywordContext context, ICharacterBase unit)
        {
            if (unit == null || !unit.IsAlive)
            {
                return false;
            }

            if (context.ApplyCutIn != null)
            {
                return context.ApplyCutIn(unit, context.Actor);
            }

            if (context.BattleContext?.ApplyCutIn != null)
            {
                return context.BattleContext.ApplyCutIn(unit);
            }

            return unit.ApplyCutIn();
        }
    }

    /// <summary>
    /// 【回合获取】特殊词条轻量模块注册适配（仅负责通过统一模块接口追加额外回合层数，不改变原有大回合末队列结算顺序）。
    /// </summary>
    public sealed class ExtraTurnSpecialKeywordModule : ISpecialKeywordModule
    {
        private static readonly CombatTriggerTiming[] Timings =
        {
            CombatTriggerTiming.OnBattleStart,
            CombatTriggerTiming.OnFullRoundStart,
            CombatTriggerTiming.OnBeforeAction,
            CombatTriggerTiming.OnAfterAction,
            CombatTriggerTiming.OnBasicAttackHit,
            CombatTriggerTiming.OnUltimateStart,
            CombatTriggerTiming.OnUltimateHit,
            CombatTriggerTiming.OnUltimateResolved,
            CombatTriggerTiming.OnAfterDamaged,
            CombatTriggerTiming.OnElementReaction,
            CombatTriggerTiming.OnUnitDefeated
        };

        private static readonly SpecialKeywordApplierKind[] Appliers =
        {
            SpecialKeywordApplierKind.Self,
            SpecialKeywordApplierKind.Target,
            SpecialKeywordApplierKind.AllyTeam
        };

        public string ModuleId => SpecialKeywordModuleIds.ExtraTurn;
        public string KeywordName => "回合获取";
        public IReadOnlyList<CombatTriggerTiming> SupportedTimings => Timings;
        public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers => Appliers;
        public bool IsSpeedReductionEffect => false;
        public int Priority => 160;

        public bool CanExecute(SpecialKeywordContext context)
        {
            if (context == null)
            {
                return false;
            }

            switch (context.ApplierKind)
            {
                case SpecialKeywordApplierKind.Self:
                    return context.Actor != null && context.Actor.IsAlive;
                case SpecialKeywordApplierKind.Target:
                    return context.Target != null && context.Target.IsAlive;
                case SpecialKeywordApplierKind.AllyTeam:
                    return context.AllyTeam != null && context.AllyTeam.Count > 0;
                default:
                    return false;
            }
        }

        public bool Execute(SpecialKeywordContext context)
        {
            if (!CanExecute(context))
            {
                return false;
            }

            int turns = context.ExtraTurnCount > 0 ? context.ExtraTurnCount : 1;

            if (context.ApplierKind == SpecialKeywordApplierKind.Self)
            {
                return context.Actor.AddExtraTurns(turns) > 0;
            }

            if (context.ApplierKind == SpecialKeywordApplierKind.Target)
            {
                return context.Target.AddExtraTurns(turns) > 0;
            }

            bool anyAdded = false;
            IReadOnlyList<ICharacterBase> allies = context.AllyTeam;
            for (int i = 0; i < allies.Count; i++)
            {
                ICharacterBase ally = allies[i];
                if (ally != null && ally.IsAlive && ally.AddExtraTurns(turns) > 0)
                {
                    anyAdded = true;
                }
            }

            return anyAdded;
        }
    }
}
