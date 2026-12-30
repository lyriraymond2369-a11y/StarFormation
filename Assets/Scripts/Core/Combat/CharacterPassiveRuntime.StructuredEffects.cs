using System;
using System.Collections.Generic;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    public sealed partial class CharacterPassiveRuntime
    {
        /// <summary>
        /// 从角色 Schema v2 结构化普攻效果中解析命中附着元素（trigger == OnBasicAttackHit 且 effect == ApplyElementAttachment）。
        /// 仅当角色显式配置了 basicAttack.effects 时生效，不影响默认普攻无附着的其他角色。
        /// </summary>
        public bool TryResolveStructuredBasicAttackElement(ICharacterBase actor, out ElementType element)
        {
            element = ElementType.None;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            if (TryFindStructuredHitElement(profile.BasicAttackEffects, "OnBasicAttackHit", actor, actorHasShield, out element))
            {
                return true;
            }

            return TryFindStructuredHitElement(profile.Effects, "OnBasicAttackHit", actor, actorHasShield, out element);
        }

        /// <summary>
        /// 解析角色档案中的普攻伤害倍率：不再要求 basicAttack.effects 非空；
        /// 只要显式配置了大于 0 的有限倍率即返回 true，无档案或 <= 0 时回退 1.0 并返回 false。
        /// </summary>
        public bool TryResolveStructuredBasicAttackMultiplier(ICharacterBase actor, out double multiplier)
        {
            multiplier = 1.0;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null
                || double.IsNaN(profile.BasicAttackMultiplier)
                || double.IsInfinity(profile.BasicAttackMultiplier)
                || profile.BasicAttackMultiplier <= 0.0)
            {
                return false;
            }

            multiplier = profile.BasicAttackMultiplier;
            return true;
        }

        /// <summary>
        /// 从角色 Schema v2 结构化大招效果中解析命中附着元素（trigger == OnUltimateHit 且 effect == ApplyElementAttachment）。
        /// 无需解析中文技能描述；未配置时返回 false。
        /// </summary>
        public bool TryResolveStructuredUltimateAttackElement(ICharacterBase actor, out ElementType element)
        {
            element = ElementType.None;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            if (TryFindStructuredHitElement(profile.UltimateEffects, "OnUltimateHit", actor, actorHasShield, out element))
            {
                return true;
            }

            return TryFindStructuredHitElement(profile.Effects, "OnUltimateHit", actor, actorHasShield, out element);
        }

        /// <summary>
        /// 角色大招攻击判定前入口：执行 Schema v2 结构化 <c>trigger == OnUltimateStart</c> 效果（如【破击蓄力-20】）。
        /// </summary>
        public void OnUltimateStart(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;
            IReadOnlyList<ICharacterBase> enemyTeamUnits = actor.TeamSide == TeamSide.Player
                ? enemyUnits
                : playerUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.UltimateEffects,
                    "OnUltimateStart",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced: false,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: null,
                    enemyTeamUnits: enemyTeamUnits);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.Effects,
                    "OnUltimateStart",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced: false,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: null,
                    enemyTeamUnits: enemyTeamUnits);
            }
        }

        /// <summary>
        /// 角色大招命中后置入口：执行 Schema v2 结构化 <c>trigger == OnUltimateHit</c> 效果（如给受击方附加【灵力枷锁】）。
        /// </summary>
        public void OnUltimateHit(
            ICharacterBase actor,
            ICharacterBase target,
            bool isPierced,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            if (actor == null || !IsUnitAlive(target))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;
            IReadOnlyList<ICharacterBase> enemyTeamUnits = actor.TeamSide == TeamSide.Player
                ? enemyUnits
                : playerUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.UltimateEffects,
                    "OnUltimateHit",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: applySpiritShackle,
                    enemyTeamUnits: enemyTeamUnits);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.Effects,
                    "OnUltimateHit",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: applySpiritShackle,
                    enemyTeamUnits: enemyTeamUnits);
            }
        }

        /// <summary>
        /// 查询角色大招命中后（按当前是否破击）是否应施加【时空断裂】。
        /// </summary>
        public bool ShouldApplySpacetimeRuptureOnUltimateHit(ICharacterBase actor, bool isPierced)
        {
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            return HasStructuredUltimateHitKeyword(profile.UltimateEffects, actor, actorHasShield, isPierced, SpacetimeRuptureTag)
                || HasStructuredUltimateHitKeyword(profile.Effects, actor, actorHasShield, isPierced, SpacetimeRuptureTag);
        }

        /// <summary>
        /// 当角色配置了 Schema v2 结构化大招效果时，返回其大招伤害倍率（用于未注入自定义 ultimateHook 时的默认结算）。
        /// 未配置结构化效果的 v1 角色返回 false，以保持既有默认倍率兼容。
        /// </summary>
        public bool TryResolveStructuredUltimateMultiplier(ICharacterBase actor, out double multiplier)
        {
            multiplier = 1.0;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null || profile.UltimateEffects.Count == 0)
            {
                return false;
            }

            multiplier = profile.UltimateMultiplier;
            return true;
        }

        /// <summary>
        /// 角色大招结算后置入口（8 参兼容重载，无连携回调）。
        /// </summary>
        public void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            OnUltimateResolved(
                actor,
                target,
                roundIndex,
                turnIndex,
                firstMover,
                playerUnits,
                enemyUnits,
                emitEvent,
                triggerAssistAttack: null);
        }

        /// <summary>
        /// 角色大招结算后置入口：按 Schema v2 结构化 <c>ultimate.effects</c>（及根节点 <c>effects</c>）
        /// 执行 <c>trigger == OnUltimateResolved</c> 的效果（如【鎏金敕令】有盾给友军【点数储备】+【连携】/无盾自加【灵盾-20】）。
        /// 找不到符合条件的存活友军时静默跳过，不抛异常。
        /// </summary>
        public void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHadShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;
            IReadOnlyList<ICharacterBase> enemyTeamUnits = actor.TeamSide == TeamSide.Player
                ? enemyUnits
                : playerUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredUltimateResolvedEffects(
                    profile.UltimateEffects,
                    profile.UltimateName,
                    actor,
                    target,
                    actorHadShield,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack,
                    enemyTeamUnits);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredUltimateResolvedEffects(
                    profile.Effects,
                    profile.UltimateName,
                    actor,
                    target,
                    actorHadShield,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack,
                    enemyTeamUnits);
            }
        }

        private static bool TryFindStructuredHitElement(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string expectedTrigger,
            ICharacterBase actor,
            bool actorHasShield,
            out ElementType element)
        {
            element = ElementType.None;
            if (effects == null || effects.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, expectedTrigger))
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "ApplyElementAttachment"))
                {
                    continue;
                }

                if (entry.Element == ElementType.None)
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHasShield))
                {
                    continue;
                }

                element = entry.Element;
                return true;
            }

            return false;
        }

        private static bool HasStructuredUltimateHitKeyword(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            ICharacterBase actor,
            bool actorHasShield,
            bool isPierced,
            string keywordName)
        {
            if (effects == null || effects.Count == 0 || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, "OnUltimateHit"))
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "GrantKeywords"))
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHasShield, isPierced))
                {
                    continue;
                }

                for (int k = 0; k < entry.Keywords.Count; k++)
                {
                    if (StringComparer.Ordinal.Equals(entry.Keywords[k], keywordName))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void ExecuteStructuredUltimateResolvedEffects(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            bool actorHadShield,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            ExecuteStructuredTriggeredEffects(
                effects,
                "OnUltimateResolved",
                sourceSkillTag,
                actor,
                primaryTarget,
                actorHadShield,
                isPierced: false,
                roundIndex,
                turnIndex,
                firstMover,
                allyTeamUnits,
                emitEvent,
                triggerAssistAttack,
                applySpiritShackle: null,
                enemyTeamUnits: enemyTeamUnits);
        }

        private static void ExecuteStructuredTriggeredEffects(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string expectedTrigger,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            bool actorHadShield,
            bool isPierced,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, expectedTrigger))
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHadShield, isPierced, primaryTarget))
                {
                    continue;
                }

                List<ICharacterBase> resolvedTargets = ResolveEffectTargets(
                    entry.Target,
                    actor,
                    primaryTarget,
                    allyTeamUnits,
                    enemyTeamUnits);

                if (resolvedTargets.Count == 0)
                {
                    continue;
                }

                bool allowsDeadTarget = StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "ReviveOrGrantSpiritShield");

                for (int t = 0; t < resolvedTargets.Count; t++)
                {
                    ICharacterBase effectTarget = resolvedTargets[t];
                    if (effectTarget == null || (!allowsDeadTarget && !IsUnitAlive(effectTarget)))
                    {
                        continue;
                    }

                    ExecuteSingleStructuredEffect(
                        entry,
                        sourceSkillTag,
                        actor,
                        effectTarget,
                        allyTeamUnits,
                        roundIndex,
                        turnIndex,
                        firstMover,
                        emitEvent,
                        triggerAssistAttack,
                        applySpiritShackle);
                }
            }
        }

        private static bool EvaluateEffectCondition(
            string condition,
            ICharacterBase actor,
            bool actorHadShield,
            bool isPierced = false,
            ICharacterBase target = null)
        {
            if (string.IsNullOrWhiteSpace(condition))
            {
                return true;
            }

            string normalized = condition.Trim();
            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfHasShield"))
            {
                return actorHadShield;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfHasNoShield"))
            {
                return !actorHadShield;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfInFrontColumn")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "InColumn1"))
            {
                return actor != null && actor.Col == 0;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "IsPierce")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "IsPierced"))
            {
                return isPierced;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "TargetHasTankPassive"))
            {
                return HasTankPassive(target);
            }

            return false;
        }

        private static bool HasTankPassive(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (unit.RoleType == RoleType.Tank)
            {
                return true;
            }

            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            return profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveRoleLayer)
                && profile.PassiveRoleLayer.Contains("【坦克被动】", StringComparison.Ordinal);
        }

        private static List<ICharacterBase> ResolveEffectTargets(
            string targetSelector,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            var targets = new List<ICharacterBase>();
            if (string.IsNullOrWhiteSpace(targetSelector))
            {
                return targets;
            }

            string normalized = targetSelector.Trim();
            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "Self"))
            {
                if (IsUnitAlive(actor))
                {
                    targets.Add(actor);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "PrimaryTarget")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Target"))
            {
                if (IsUnitAlive(primaryTarget))
                {
                    targets.Add(primaryTarget);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllAliveAllies"))
            {
                return BuildSortedAliveList(allyTeamUnits);
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "NextAliveAllyDpsOrSpeedster")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "NextAliveAllyWithDpsOrSpeedsterPassive"))
            {
                ICharacterBase nextAlly = FindNextAliveAllyWithDpsOrSpeedsterPassive(actor, allyTeamUnits);
                if (nextAlly != null)
                {
                    targets.Add(nextAlly);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllyWithBossTrait"))
            {
                List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
                for (int i = 0; i < aliveAllies.Count; i++)
                {
                    if (HasBossTrait(aliveAllies[i]))
                    {
                        targets.Add(aliveAllies[i]);
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllAliveEnemyTankOrBalanced"))
            {
                List<ICharacterBase> aliveEnemies = BuildSortedAliveList(enemyTeamUnits);
                for (int i = 0; i < aliveEnemies.Count; i++)
                {
                    ICharacterBase enemy = aliveEnemies[i];
                    if (enemy.RoleType == RoleType.Tank || enemy.RoleType == RoleType.Balanced)
                    {
                        targets.Add(enemy);
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "DirectlyBehindAlly"))
            {
                if (actor != null && allyTeamUnits != null)
                {
                    int targetRow = actor.Row;
                    int targetCol = actor.Col + 1;
                    if (targetCol < CharacterBase.GridColumns)
                    {
                        for (int i = 0; i < allyTeamUnits.Count; i++)
                        {
                            ICharacterBase ally = allyTeamUnits[i];
                            if (ally != null
                                && ally.Row == targetRow
                                && ally.Col == targetCol
                                && !StringComparer.Ordinal.Equals(ally.InstanceId, actor.InstanceId))
                            {
                                targets.Add(ally);
                                break;
                            }
                        }
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "DirectlyInFrontAlly"))
            {
                if (actor != null && allyTeamUnits != null)
                {
                    int targetRow = actor.Row;
                    int targetCol = actor.Col - 1;
                    if (targetCol >= 0)
                    {
                        for (int i = 0; i < allyTeamUnits.Count; i++)
                        {
                            ICharacterBase ally = allyTeamUnits[i];
                            if (IsUnitAlive(ally)
                                && ally.Row == targetRow
                                && ally.Col == targetCol
                                && !StringComparer.Ordinal.Equals(ally.InstanceId, actor.InstanceId))
                            {
                                targets.Add(ally);
                                break;
                            }
                        }
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "NextAlly"))
            {
                ICharacterBase nextAlly = FindNextAliveAlly(actor, allyTeamUnits);
                if (nextAlly != null)
                {
                    targets.Add(nextAlly);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "PreviousAlly"))
            {
                ICharacterBase prevAlly = FindPreviousAliveAlly(actor, allyTeamUnits);
                if (prevAlly != null)
                {
                    targets.Add(prevAlly);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SameRowAllies"))
            {
                if (actor != null)
                {
                    List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
                    for (int i = 0; i < aliveAllies.Count; i++)
                    {
                        if (aliveAllies[i].Row == actor.Row)
                        {
                            targets.Add(aliveAllies[i]);
                        }
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SameColumnAllies"))
            {
                if (actor != null)
                {
                    List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
                    for (int i = 0; i < aliveAllies.Count; i++)
                    {
                        if (aliveAllies[i].Col == actor.Col)
                        {
                            targets.Add(aliveAllies[i]);
                        }
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllAliveEnemies"))
            {
                return BuildSortedAliveList(enemyTeamUnits);
            }

            return targets;
        }

        private static ICharacterBase FindNextAliveAlly(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> allyTeamUnits)
        {
            List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
            if (aliveAllies.Count == 0)
            {
                return null;
            }

            int actorSlot = actor != null ? actor.SlotIndex : 0;
            string actorId = actor != null ? actor.InstanceId : string.Empty;

            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex > actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId))
                {
                    return candidate;
                }
            }

            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex < actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static ICharacterBase FindPreviousAliveAlly(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> allyTeamUnits)
        {
            List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
            if (aliveAllies.Count == 0)
            {
                return null;
            }

            int actorSlot = actor != null ? actor.SlotIndex : 0;
            string actorId = actor != null ? actor.InstanceId : string.Empty;

            for (int i = aliveAllies.Count - 1; i >= 0; i--)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex < actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId))
                {
                    return candidate;
                }
            }

            for (int i = aliveAllies.Count - 1; i >= 0; i--)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex > actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static ICharacterBase FindNextAliveAllyWithDpsOrSpeedsterPassive(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> allyTeamUnits)
        {
            List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
            if (aliveAllies.Count == 0)
            {
                return null;
            }

            int actorSlot = actor != null ? actor.SlotIndex : 0;
            string actorId = actor != null ? actor.InstanceId : string.Empty;

            // 先按槽位顺位查找位于施法者之后的存活友军
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex > actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId)
                    && HasDpsOrSpeedsterPassive(candidate))
                {
                    return candidate;
                }
            }

            // 环绕回头部槽位查找下一顺位存活友军
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex < actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId)
                    && HasDpsOrSpeedsterPassive(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static bool HasDpsOrSpeedsterPassive(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (unit.RoleType == RoleType.DPS || unit.RoleType == RoleType.Speedster)
            {
                return true;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrEmpty(profile.PassiveRoleLayer))
            {
                return false;
            }

            return profile.PassiveRoleLayer.IndexOf("【主攻被动】", StringComparison.Ordinal) >= 0
                || profile.PassiveRoleLayer.IndexOf("【速攻被动】", StringComparison.Ordinal) >= 0;
        }

        private static void ExecuteSingleStructuredEffect(
            CharacterEffectEntryDto entry,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase effectTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            string effectType = entry.Effect;

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplySpiritShield"))
            {
                int percent = entry.Value.HasValue
                    ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero)
                    : 0;
                if (percent > 0)
                {
                    ApplySpiritShield(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyHpBoost"))
            {
                int percent = entry.Value.HasValue
                    ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero)
                    : 0;
                if (percent > 0)
                {
                    ApplyHpBoost(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyBlockPower"))
            {
                double percentValue = entry.Value ?? 0.0;
                if (percentValue > 0.0)
                {
                    int displayPercent = (int)Math.Round(percentValue, MidpointRounding.AwayFromZero);
                    effectTarget.ApplyBlockPower(percentValue / 100.0);
                    string blockTag = $"格挡之力-{displayPercent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { blockTag }
                        : new[] { sourceSkillTag, blockTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? blockTag
                        : $"{sourceSkillTag} {blockTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: displayPercent,
                        finalAmount: displayPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyPierceCharge"))
            {
                double percentValue = entry.Value ?? 0.0;
                if (percentValue > 0.0)
                {
                    int displayPercent = (int)Math.Round(percentValue, MidpointRounding.AwayFromZero);
                    effectTarget.ApplyPierceCharge(percentValue / 100.0);
                    string pierceTag = $"破击蓄力-{displayPercent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { pierceTag }
                        : new[] { sourceSkillTag, pierceTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? pierceTag
                        : $"{sourceSkillTag} {pierceTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: displayPercent,
                        finalAmount: displayPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ReviveOrGrantSpiritShield"))
            {
                if (!effectTarget.IsAlive)
                {
                    double revivePercent = entry.Value ?? 50.0;
                    int reviveHp = Math.Max(
                        1,
                        (int)Math.Round(effectTarget.MaxHp * (revivePercent / 100.0), MidpointRounding.AwayFromZero));
                    int restoredHp = effectTarget.Revive(reviveHp);
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "复生" }
                        : new[] { sourceSkillTag, "复生" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"复生 +{restoredHp}"
                        : $"{sourceSkillTag} 复生+{restoredHp}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.Heal,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: reviveHp,
                        finalAmount: restoredHp,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }
                else
                {
                    int shieldPercent = 20;
                    if (entry.Keywords != null && entry.Keywords.Count > 0 && !string.IsNullOrWhiteSpace(entry.Keywords[0]))
                    {
                        shieldPercent = ParseStructuredKeywordIntAmount(
                            entry.Keywords[0].Trim(),
                            "灵盾-",
                            value: null,
                            defaultAmount: 20);
                    }

                    if (shieldPercent > 0)
                    {
                        ApplySpiritShield(
                            source: actor,
                            target: effectTarget,
                            percent: shieldPercent,
                            roundIndex: roundIndex,
                            turnIndex: turnIndex,
                            firstMover: firstMover,
                            emitEvent: emitEvent,
                            sourcePassiveTag: sourceSkillTag);
                    }
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "GrantKeywords"))
            {
                if (entry.Keywords == null || entry.Keywords.Count == 0)
                {
                    return;
                }

                for (int k = 0; k < entry.Keywords.Count; k++)
                {
                    string keyword = entry.Keywords[k];
                    if (string.IsNullOrWhiteSpace(keyword) || !IsUnitAlive(effectTarget))
                    {
                        continue;
                    }

                    GrantStructuredKeyword(
                        keyword.Trim(),
                        entry.Value,
                        sourceSkillTag,
                        actor,
                        effectTarget,
                        allyTeamUnits,
                        roundIndex,
                        turnIndex,
                        firstMover,
                        emitEvent,
                        triggerAssistAttack,
                        applySpiritShackle);
                }
            }
        }
    }
}
