using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Combat
{
    public sealed partial class BattlePipeline
    {
        /// <summary>挂载或卸载统一战斗效果钩子总线（传入 null 卸载）。</summary>
        public void SetEffectHookBus(CombatEffectHookBus hookBus)
        {
            if (_relicEffectDispatcher != null && _hookBus != null)
            {
                _relicEffectDispatcher.UnregisterAll(_hookBus);
            }

            if (_voidFuseRuntime != null && _hookBus != null)
            {
                _voidFuseRuntime.UnregisterAll(_hookBus);
            }

            _hookBus = hookBus;
            _ownsInternalHookBus = false;
        }

        /// <summary>
        /// T87：显式设置本场战斗生效的玩家已持有 Buff 列表（传入 null 时回退至 <see cref="BattleBuffRuntime.ActiveBuffs"/>）。
        /// </summary>
        public void SetActiveBuffs(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            if (activeBuffs == null)
            {
                _explicitActiveBuffs = null;
                return;
            }

            if (activeBuffs.Count == 0)
            {
                _explicitActiveBuffs = Array.Empty<BuffDefinition>();
                return;
            }

            var copy = new List<BuffDefinition>(activeBuffs.Count);
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                if (activeBuffs[i] != null)
                {
                    copy.Add(activeBuffs[i]);
                }
            }

            _explicitActiveBuffs = copy.Count == 0
                ? (IReadOnlyList<BuffDefinition>)Array.Empty<BuffDefinition>()
                : copy.AsReadOnly();
        }

        /// <summary>设置本场战斗生效的玩家已持有遗物列表（传入 null 等价于清空）。</summary>
        public void SetOwnedRelics(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            if (ownedRelics == null || ownedRelics.Count == 0)
            {
                _ownedRelics = Array.Empty<RelicDefinition>();
                return;
            }

            var copy = new List<RelicDefinition>(ownedRelics.Count);
            for (int i = 0; i < ownedRelics.Count; i++)
            {
                if (ownedRelics[i] != null)
                {
                    copy.Add(ownedRelics[i]);
                }
            }

            _ownedRelics = copy.Count == 0 ? (IReadOnlyList<RelicDefinition>)Array.Empty<RelicDefinition>() : copy;
        }

        /// <summary>
        /// 为指定单位施加同阵营唯一的【集中】（新施加会先清除同阵营旧持有者的【集中】）。
        /// 传入 FocusMode.None 等价于清除该单位的【集中】。
        /// </summary>
        public void ApplyFocus(ICharacterBase holder, FocusMode mode)
        {
            if (holder == null)
            {
                throw new ArgumentNullException(nameof(holder));
            }

            FocusModeUtility.Validate(mode, nameof(mode));
            if (mode == FocusMode.None)
            {
                holder.ClearFocus();
                return;
            }

            if (!IsUnitAlive(holder))
            {
                return;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(holder.TeamSide);
            CharacterBase.ApplyTeamFocus(holder, mode, teamUnits);

            if (_isInitialized)
            {
                string modeName = FocusModeUtility.FormatDisplayName(mode);
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: holder.TeamSide,
                    attackerId: holder.InstanceId,
                    attackerSlot: holder.SlotIndex,
                    targetSide: holder.TeamSide,
                    targetId: holder.InstanceId,
                    targetSlot: holder.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: holder.CurrentHp,
                    maxHp: holder.MaxHp,
                    triggerTags: new[] { "集中", $"集中-{modeName}" },
                    detailText: $"集中-{modeName}",
                    shieldAmount: holder.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: holder.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: holder.AttachedElement,
                    targetIsFrozen: holder.IsFrozen,
                    targetIsStealthed: holder.IsStealthed,
                    targetIsFocused: holder.HasFocus,
                    targetIsShackled: holder.IsSpiritShackled));
            }
        }

        /// <summary>
        /// 为目标单位施加【隐身】状态（常规索敌退居末位，全员隐身时仍按横排顺位受击，阵亡自动移除）。
        /// </summary>
        public bool ApplyStealth(ICharacterBase source, ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!IsUnitAlive(target))
            {
                return false;
            }

            bool wasStealthed = target.IsStealthed;
            target.ApplyStealth();

            if (_isInitialized && !wasStealthed && target.IsStealthed)
            {
                TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
                string sourceId = source != null ? source.InstanceId : target.InstanceId;
                int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: sourceSide,
                    attackerId: sourceId,
                    attackerSlot: sourceSlot,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: new[] { "隐身" },
                    detailText: "隐身",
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

            return target.IsStealthed;
        }

        /// <summary>
        /// 显式解除目标单位的【隐身】状态。
        /// </summary>
        public bool ClearStealth(ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            bool wasStealthed = target.IsStealthed;
            target.ClearStealth();

            if (_isInitialized && wasStealthed)
            {
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: target.TeamSide,
                    attackerId: target.InstanceId,
                    attackerSlot: target.SlotIndex,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: 0,
                    finalAmount: 0,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: new[] { "隐身解除" },
                    detailText: "隐身解除",
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.IsAlive ? target.AttachedElement : ElementType.None,
                    targetIsFrozen: target.IsAlive && target.IsFrozen,
                    targetIsStealthed: false,
                    targetIsFocused: target.IsAlive && target.HasFocus,
                    targetIsShackled: target.IsAlive && target.IsSpiritShackled));
            }

            return wasStealthed;
        }

        internal ICharacterBase ResolveFocusRedirectTarget(ICharacterBase intendedTarget)
        {
            if (!IsUnitAlive(intendedTarget))
            {
                return intendedTarget;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(intendedTarget.TeamSide);
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase candidate = teamUnits[i];
                if (IsUnitAlive(candidate)
                    && candidate.FocusMode != FocusMode.None
                    && !AttackTargetPatternResolver.IsShieldedByStealth(candidate, teamUnits)
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, intendedTarget.InstanceId)
                    && IsCoveredByFocus(candidate, intendedTarget, _config.Rows))
                {
                    return candidate;
                }
            }

            return intendedTarget;
        }

        internal static bool IsCoveredByFocus(ICharacterBase focusHolder, ICharacterBase teammate, int gridRows)
        {
            if (focusHolder == null || teammate == null || focusHolder.FocusMode == FocusMode.None)
            {
                return false;
            }

            if (focusHolder.TeamSide != teammate.TeamSide)
            {
                return false;
            }

            if (StringComparer.Ordinal.Equals(focusHolder.InstanceId, teammate.InstanceId))
            {
                return false;
            }

            int rows = Math.Max(1, gridRows);
            int holderRow = (focusHolder.SlotIndex - 1) % rows;
            int holderCol = (focusHolder.SlotIndex - 1) / rows;
            int targetRow = (teammate.SlotIndex - 1) % rows;
            int targetCol = (teammate.SlotIndex - 1) / rows;

            switch (focusHolder.FocusMode)
            {
                case FocusMode.All:
                    return true;
                case FocusMode.Horizontal:
                    // 九宫格列主序：横向（同行）= {1,4,7} / {2,5,8} / {3,6,9}
                    return holderRow == targetRow;
                case FocusMode.Vertical:
                    // 九宫格列主序：纵向（同列/同排位线）= {1,2,3} / {4,5,6} / {7,8,9}
                    return holderCol == targetCol;
                default:
                    return false;
            }
        }

        private static void EnforceSingleFocusPerTeam(List<ICharacterBase> teamUnits)
        {
            ICharacterBase latestHolder = null;
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (IsUnitAlive(unit) && unit.FocusMode != FocusMode.None)
                {
                    if (latestHolder != null)
                    {
                        latestHolder.ClearFocus();
                    }

                    latestHolder = unit;
                }
            }
        }

        private void DispatchEffectHook(
            CombatTriggerTiming timing,
            ICharacterBase sourceUnit = null,
            ICharacterBase attacker = null,
            ICharacterBase targetUnit = null,
            ICharacterBase primaryTarget = null,
            int damageAmount = 0,
            ElementReactionType reactionType = ElementReactionType.None)
        {
            if (_hookBus == null || !_hookBus.HasHooksFor(timing))
            {
                return;
            }

            var context = new CombatEffectContext(
                timing: timing,
                roundIndex: _currentRound,
                sourceUnit: sourceUnit,
                attacker: attacker,
                targetUnit: targetUnit,
                primaryTarget: primaryTarget ?? targetUnit,
                playerUnits: _playerUnits,
                enemyUnits: _enemyUnits,
                playerFormation: null,
                enemyFormation: null,
                damageAmount: damageAmount,
                reactionType: reactionType,
                triggerAssistAttack: (assistActor, preferred) => ExecuteAssistAttack(
                    assistActor,
                    preferred,
                    _activeTurnSequenceInRound,
                    fromReserve: false),
                firstMover: _firstMover,
                emitCombatEvent: EmitCombatEvent,
                applyCutIn: target => ApplyCutIn(target, sourceUnit),
                actionSource: _activeActionSource);

            _hookBus.Dispatch(timing, context);
        }

        private void RegisterOwnedRelicHooksForBattle()
        {
            if (_relicEffectDispatcher != null && _hookBus != null)
            {
                _relicEffectDispatcher.UnregisterAll(_hookBus);
            }

            if (_ownedRelics == null || _ownedRelics.Count == 0)
            {
                if (_ownsInternalHookBus && _voidFuseRuntime == null)
                {
                    _hookBus = null;
                    _ownsInternalHookBus = false;
                }

                return;
            }

            if (_hookBus == null)
            {
                _hookBus = new CombatEffectHookBus();
                _ownsInternalHookBus = true;
            }

            if (_relicEffectDispatcher == null)
            {
                _relicEffectDispatcher = new RelicEffectDispatcher();
            }

            _relicEffectDispatcher.RegisterRelics(
                _hookBus,
                _ownedRelics,
                basePriority: 100,
                voidFuseRuntime: _voidFuseRuntime);
        }

        private void RegisterVoidFuseHooksForBattle()
        {
            if (_voidFuseRuntime != null && _hookBus != null)
            {
                _voidFuseRuntime.UnregisterAll(_hookBus);
            }

            IReadOnlyList<BuffDefinition> activeBuffs = _explicitActiveBuffs;
            if (activeBuffs == null && _buffHook is BattleBuffRuntime buffRuntime)
            {
                activeBuffs = buffRuntime.ActiveBuffs;
            }

            bool hasVoidBuff = VoidFuseRuntime.HasAnyVoidBuff(activeBuffs);
            bool hasVoidRelic = VoidFuseRuntime.HasAnyVoidInvertibleRelic(_ownedRelics);
            if (!hasVoidBuff && !hasVoidRelic)
            {
                _voidFuseRuntime = null;
                return;
            }

            if (_hookBus == null)
            {
                _hookBus = new CombatEffectHookBus();
                _ownsInternalHookBus = true;
            }

            if (_voidFuseRuntime == null)
            {
                _voidFuseRuntime = new VoidFuseRuntime(_randomSource);
            }

            _voidFuseRuntime.RegisterHooks(_hookBus, activeBuffs);
        }

    }
}
