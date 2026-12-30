using System;
using System.Collections.Generic;
using StarGrid.Core.Effects;

namespace StarGrid.Core.Combat
{
    public sealed partial class BattlePipeline
    {
        /// <summary>
        /// 对目标单位施加【灵力枷锁】：
        /// 若目标持有【枷锁抵抗】>= 1 层，则自动消耗 1 层抵抗并记录【枷锁抵抗】事件；
        /// 否则挂载【灵力枷锁】并记录【灵力枷锁】事件。
        /// </summary>
        public bool ApplySpiritShackle(ICharacterBase source, ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!IsUnitAlive(target))
            {
                return false;
            }

            bool hadResist = target.ShackleResistStacks > 0;
            bool applied = target.ApplySpiritShackle();

            if (_isInitialized)
            {
                TeamSide sourceSide = source != null ? source.TeamSide : (target.TeamSide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player);
                string sourceId = source != null ? source.InstanceId : string.Empty;
                int sourceSlot = source != null ? source.SlotIndex : 0;

                if (!applied && hadResist)
                {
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
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: target.CurrentHp,
                        maxHp: target.MaxHp,
                        triggerTags: new[] { "枷锁抵抗", "灵力枷锁" },
                        detailText: "枷锁抵抗",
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
                else if (applied)
                {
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
                        triggerTags: new[] { "灵力枷锁" },
                        detailText: "灵力枷锁",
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
            }

            return applied;
        }

        private void ProcessTeamSmallTurnStart(List<ICharacterBase> teamUnits, int turnSequenceInRound)
        {
            List<ICharacterBase> aliveUnits = BuildSortedAliveQueue(teamUnits);
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                ICharacterBase unit = aliveUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
                }

                OwnerSmallTurnTickResult tick = unit.TickOwnerSmallTurnStart();
                if (!tick.ParasiteTriggered || tick.ParasiteDamage <= 0)
                {
                    continue;
                }

                ICharacterBase source = FindUnitById(tick.ParasiteSourceUnitId);
                TeamSide sourceSide = source != null
                    ? source.TeamSide
                    : (unit.TeamSide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player);
                string sourceId = source != null ? source.InstanceId : tick.ParasiteSourceUnitId;
                int sourceSlot = source != null ? source.SlotIndex : 0;

                int actualDamage = unit.TakeDamage(tick.ParasiteDamage);
                bool parasiteRevived = unit.TryConsumePendingDeathRevive(
                    out int parasiteRevivePct,
                    out int parasiteReviveHp);
                string parasiteTag = $"寄生-{tick.ParasiteDamage}";
                var parasiteTags = parasiteRevived
                    ? new[] { parasiteTag, $"死亡复生-{parasiteRevivePct}" }
                    : new[] { parasiteTag };

                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                    attackerSide: sourceSide,
                    attackerId: sourceId,
                    attackerSlot: sourceSlot,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: tick.ParasiteDamage,
                    finalAmount: actualDamage,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: parasiteTags,
                    detailText: parasiteTag,
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    attachedElement: ElementType.None,
                    reactionType: tick.ParasiteReactionType,
                    isReactionSecondary: true,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.IsAlive ? unit.AttachedElement : ElementType.None,
                    targetIsFrozen: unit.IsAlive && unit.IsFrozen,
                    targetIsStealthed: unit.IsAlive && unit.IsStealthed,
                    targetIsFocused: unit.IsAlive && unit.HasFocus,
                    targetIsShackled: unit.IsAlive && unit.IsSpiritShackled));

                if (parasiteRevived)
                {
                    EmitDeathReviveEvent(unit, parasiteRevivePct, parasiteReviveHp, turnSequenceInRound);
                }

                if (!unit.IsAlive)
                {
                    HandleUnitDefeated(
                        defeatedUnit: unit,
                        attackerSide: sourceSide,
                        attackerId: sourceId,
                        attackerSlot: sourceSlot,
                        turnSequenceInRound: turnSequenceInRound,
                        rawAmount: tick.ParasiteDamage,
                        finalAmount: actualDamage,
                        triggerTags: parasiteTags,
                        reactionType: tick.ParasiteReactionType,
                        detailText: parasiteTag,
                        isReactionSecondary: true);
                }

                // 施加该寄生的攻击者若存活则同步获得等量【生命补给-X】，若已阵亡则跳过回血
                if (source != null && IsUnitAlive(source))
                {
                    int actualHeal = source.Heal(tick.ParasiteDamage);
                    if (actualHeal > 0)
                    {
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.Heal,
                            attackerSide: source.TeamSide,
                            attackerId: source.InstanceId,
                            attackerSlot: source.SlotIndex,
                            targetSide: source.TeamSide,
                            targetId: source.InstanceId,
                            targetSlot: source.SlotIndex,
                            rawAmount: tick.ParasiteDamage,
                            finalAmount: actualHeal,
                            remainingHp: source.CurrentHp,
                            maxHp: source.MaxHp,
                            triggerTags: new[] { $"生命补给-{tick.ParasiteDamage}", parasiteTag },
                            detailText: $"生命补给 +{actualHeal}",
                            shieldAmount: source.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: source.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: tick.ParasiteReactionType,
                            isReactionSecondary: true));
                    }
                }
            }

            EvaluateWipeoutOutcome();
        }

        private void ProcessFullRoundStartClearBurning()
        {
            ClearTeamBurningOnFullRoundStart(_playerUnits);
            ClearTeamBurningOnFullRoundStart(_enemyUnits);
        }

        private void ClearTeamBurningOnFullRoundStart(List<ICharacterBase> teamUnits)
        {
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (!IsUnitAlive(unit) || !unit.IsBurning)
                {
                    continue;
                }

                unit.ClearBurning();
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: 0,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 0,
                    finalAmount: 0,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { "燃烧解除" },
                    detailText: "新大回合开始，燃烧解除",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    attachedElement: ElementType.None,
                    reactionType: ElementReactionType.Burning,
                    isReactionSecondary: true,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.AttachedElement,
                    targetIsFrozen: unit.IsFrozen,
                    targetIsStealthed: unit.IsStealthed,
                    targetIsFocused: unit.HasFocus,
                    targetIsShackled: unit.IsSpiritShackled,
                    targetIsBurning: false));
            }
        }

        private void ProcessFullMinorTurnEndBurning(int turnSequenceInRound)
        {
            if (_outcome != BattleOutcome.Ongoing)
            {
                return;
            }

            List<ICharacterBase> firstTeam = _firstMover == TeamSide.Player ? _playerUnits : _enemyUnits;
            List<ICharacterBase> secondTeam = _firstMover == TeamSide.Player ? _enemyUnits : _playerUnits;
            int previousBatchId = _activeActionBatchId;
            if (_activeActionBatchId == 0)
            {
                _activeActionBatchId = ++_nextActionBatchId;
            }

            try
            {
                ProcessTeamBurningTick(firstTeam, turnSequenceInRound);
                ProcessTeamBurningTick(secondTeam, turnSequenceInRound);
            }
            finally
            {
                _activeActionBatchId = previousBatchId;
            }
        }

        private void ProcessTeamBurningTick(List<ICharacterBase> teamUnits, int turnSequenceInRound)
        {
            List<ICharacterBase> aliveUnits = BuildSortedAliveQueue(teamUnits);
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                ICharacterBase unit = aliveUnits[i];
                if (!IsUnitAlive(unit) || !unit.IsBurning)
                {
                    continue;
                }

                int burnDamage = ElementReactionResolver.CalculateBurningDamage(unit.MaxHp);
                if (burnDamage <= 0)
                {
                    continue;
                }

                int shieldPeakBefore = unit.MaxShield;
                int shieldAbsorbed = unit.AbsorbDamageWithShield(burnDamage);
                int hpDamage = Math.Max(0, burnDamage - shieldAbsorbed);
                int actualDamage = hpDamage > 0 ? unit.TakeDamage(hpDamage) : 0;

                bool revived = unit.TryConsumePendingDeathRevive(out int revivePct, out int reviveHp);
                bool defeated = !unit.IsAlive;
                if (defeated)
                {
                    unit.ClearBurning();
                }

                IReadOnlyList<string> tags = revived
                    ? (IReadOnlyList<string>)new[] { "燃烧", $"死亡复生-{revivePct}" }
                    : new[] { "燃烧" };
                int remainingShield = unit.CurrentShield;
                int maxShield = remainingShield > 0
                    ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, unit.MaxShield))
                    : 0;

                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: burnDamage,
                    finalAmount: actualDamage,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: tags,
                    detailText: "燃烧持续伤害",
                    shieldAmount: remainingShield,
                    shieldAbsorbed: shieldAbsorbed,
                    shieldMax: maxShield,
                    attachedElement: ElementType.None,
                    reactionType: ElementReactionType.Burning,
                    isReactionSecondary: true,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.IsAlive ? unit.AttachedElement : ElementType.None,
                    targetIsFrozen: unit.IsAlive && unit.IsFrozen,
                    targetIsStealthed: unit.IsAlive && unit.IsStealthed,
                    targetIsFocused: unit.IsAlive && unit.HasFocus,
                    targetIsShackled: unit.IsAlive && unit.IsSpiritShackled,
                    targetIsBurning: unit.IsAlive && unit.IsBurning));

                if (revived)
                {
                    EmitDeathReviveEvent(unit, revivePct, reviveHp, turnSequenceInRound);
                }

                if (defeated)
                {
                    HandleUnitDefeated(
                        defeatedUnit: unit,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        turnSequenceInRound: turnSequenceInRound,
                        rawAmount: burnDamage,
                        finalAmount: actualDamage,
                        triggerTags: tags,
                        reactionType: ElementReactionType.Burning,
                        detailText: "燃烧持续伤害",
                        isReactionSecondary: true);
                }
            }
        }

        private void ProcessFullRoundEndElementClear()
        {
            ProcessTeamFullRoundEndElementClear(_playerUnits);
            ProcessTeamFullRoundEndElementClear(_enemyUnits);
        }

        private void ProcessTeamFullRoundEndElementClear(List<ICharacterBase> teamUnits)
        {
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
                }

                ElementType beforeElement = unit.AttachedElement;
                bool beforeFrozen = unit.IsFrozen;
                bool cleared = unit.TickFullRoundEnd();
                if (cleared || beforeElement != unit.AttachedElement || beforeFrozen != unit.IsFrozen)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: _activeTurnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: unit.TeamSide,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: 0,
                        maxHp: 0,
                        triggerTags: new[] { "元素摆脱" },
                        detailText: string.Empty,
                        attachedElement: ElementType.None,
                        reactionType: ElementReactionType.None,
                        isReactionSecondary: false,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: unit.AttachedElement,
                        targetIsFrozen: unit.IsFrozen,
                        targetIsStealthed: unit.IsStealthed,
                        targetIsFocused: unit.HasFocus,
                        targetIsShackled: unit.IsSpiritShackled));
                }
            }
        }

        private void ProcessFullRoundEndElementConvert()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (IsUnitAlive(unit))
                {
                    unit.TickElementConvertFullRoundEnd();
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (IsUnitAlive(unit))
                {
                    unit.TickElementConvertFullRoundEnd();
                }
            }
        }

        private void ExecutePostHitReactionEffects(
            ElementReactionType reaction,
            ICharacterBase actor,
            ICharacterBase target,
            int referenceDamage,
            ElementType targetEffectiveBeforeHit,
            int turnSequenceInRound,
            int recursionDepth)
        {
            switch (reaction)
            {
                case ElementReactionType.Burning:
                {
                    if (IsUnitAlive(target))
                    {
                        target.ApplyBurning();
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: target.TeamSide,
                            targetId: target.InstanceId,
                            targetSlot: target.SlotIndex,
                            rawAmount: 1,
                            finalAmount: 1,
                            remainingHp: target.CurrentHp,
                            maxHp: target.MaxHp,
                            triggerTags: new[] { "燃烧" },
                            detailText: "燃烧",
                            shieldAmount: target.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: target.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Burning,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: target.AttachedElement,
                            targetIsFrozen: target.IsFrozen,
                            targetIsStealthed: target.IsStealthed,
                            targetIsFocused: target.HasFocus,
                            targetIsShackled: target.IsSpiritShackled,
                            targetIsBurning: target.IsBurning));
                    }

                    break;
                }

                case ElementReactionType.Freeze:
                {
                    if (IsUnitAlive(target))
                    {
                        target.ApplyFreeze();
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: target.TeamSide,
                            targetId: target.InstanceId,
                            targetSlot: target.SlotIndex,
                            rawAmount: 1,
                            finalAmount: 1,
                            remainingHp: target.CurrentHp,
                            maxHp: target.MaxHp,
                            triggerTags: new[] { "冻结" },
                            detailText: "冻结",
                            shieldAmount: target.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: target.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Freeze,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: target.AttachedElement,
                            targetIsFrozen: target.IsFrozen,
                            targetIsStealthed: target.IsStealthed,
                            targetIsFocused: target.HasFocus,
                            targetIsShackled: target.IsSpiritShackled));
                    }

                    break;
                }

                case ElementReactionType.Superconduct:
                {
                    // T82【超导】重做：触发后攻击者获得 1 次【连携】（同一小回合出手、不掉 Buff，受每大回合每角色 4 次上限约束）
                    if (_outcome == BattleOutcome.Ongoing
                        && IsUnitAlive(actor)
                        && CanUnitTriggerAssistInCurrentRound(actor)
                        && _currentTurnAssistCount < MaxAssistDepth)
                    {
                        List<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player ? _enemyUnits : _playerUnits;
                        if (HasAliveUnit(opponents))
                        {
                            EmitCombatEvent(new BattleCombatEvent(
                                roundIndex: _currentRound,
                                turnIndex: turnSequenceInRound,
                                firstMover: _firstMover,
                                eventKind: CombatEventKind.BuffTriggered,
                                attackerSide: actor.TeamSide,
                                attackerId: actor.InstanceId,
                                attackerSlot: actor.SlotIndex,
                                targetSide: actor.TeamSide,
                                targetId: actor.InstanceId,
                                targetSlot: actor.SlotIndex,
                                rawAmount: 1,
                                finalAmount: 1,
                                remainingHp: actor.CurrentHp,
                                maxHp: actor.MaxHp,
                                triggerTags: new[] { "超导", "连携" },
                                detailText: "超导 触发连携",
                                shieldAmount: actor.CurrentShield,
                                shieldAbsorbed: 0,
                                shieldMax: actor.MaxShield,
                                attachedElement: ElementType.None,
                                reactionType: ElementReactionType.Superconduct,
                                isReactionSecondary: true,
                                hasElementStateSnapshot: true,
                                targetAttachedElement: actor.AttachedElement,
                                targetIsFrozen: actor.IsFrozen,
                                targetIsStealthed: actor.IsStealthed,
                                targetIsFocused: actor.HasFocus,
                                targetIsShackled: actor.IsSpiritShackled,
                                targetIsBurning: actor.IsBurning));

                            ExecuteAssistAttack(actor, preferredTarget: null, turnSequenceInRound, fromReserve: false);
                        }
                    }

                    break;
                }

                case ElementReactionType.Overload:
                {
                    int splashDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.OverloadSplashDamageRatio);
                    var victims = new List<ICharacterBase>(5);
                    // 受击目标本身不重复吃超载
                    var seenIds = new HashSet<string>(StringComparer.Ordinal) { target.InstanceId };
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);

                    // 保留攻击方自身 50% 自伤（若攻击方与受击目标非同一人）
                    TryAddAliveVictim(actor, victims, seenIds);

                    int targetRow = (target.SlotIndex - 1) % _config.Rows;
                    int targetCol = (target.SlotIndex - 1) / _config.Rows;
                    // 受击目标周围前后上下 4 格存活角色（列主序：前=col-1，后=col+1，上=row-1，下=row+1）
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol - 1), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol + 1), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow - 1, targetCol), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow + 1, targetCol), victims, seenIds);

                    var overloadTags = new[] { "超载", "元素附着-火" };
                    int previousOverloadBatch = _activeActionBatchId;
                    if (_activeActionBatchId == 0 && victims.Count > 0)
                    {
                        _activeActionBatchId = ++_nextActionBatchId;
                    }

                    try
                    {
                        for (int i = 0; i < victims.Count; i++)
                        {
                            ApplySecondaryReactionHit(
                                actor: actor,
                                victim: victims[i],
                                damage: splashDamage,
                                reaction: ElementReactionType.Overload,
                                secondaryAttachment: ElementType.Pyro,
                                tags: overloadTags,
                                detailText: "超载溅射",
                                turnSequenceInRound: turnSequenceInRound,
                                recursionDepth: recursionDepth);
                        }
                    }
                    finally
                    {
                        _activeActionBatchId = previousOverloadBatch;
                    }

                    break;
                }

                case ElementReactionType.ElectroCharged:
                {
                    // T82【感电】加强：
                    // 1) 主目标（已吃 100% 主攻击伤害）挂载【电流感应】并施加/覆盖为雷属性附着；
                    // 2) 同阵营其他存活目标：带有【电流感应】受 100% 伤害，带有水/雷附着受 50% 伤害（同时满足取高 100% 去重）；
                    // 3) 所有因本次【感电】受到伤害的存活角色均施加/覆盖为雷属性附着。
                    if (IsUnitAlive(target))
                    {
                        target.ApplyElectroChargedMark();
                        target.ApplyElementAttachment(ElementType.Electro);
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: target.TeamSide,
                            targetId: target.InstanceId,
                            targetSlot: target.SlotIndex,
                            rawAmount: 0,
                            finalAmount: 0,
                            remainingHp: target.CurrentHp,
                            maxHp: target.MaxHp,
                            triggerTags: new[] { "感电", "电流感应", "元素附着-雷" },
                            detailText: "感电 电流感应 附着雷",
                            shieldAmount: target.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: target.MaxShield,
                            attachedElement: ElementType.Electro,
                            reactionType: ElementReactionType.ElectroCharged,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: target.AttachedElement,
                            targetIsFrozen: target.IsFrozen,
                            targetIsStealthed: target.IsStealthed,
                            targetIsFocused: target.HasFocus,
                            targetIsShackled: target.IsSpiritShackled,
                            targetIsBurning: target.IsBurning));
                    }

                    int markedChainDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.ElectroChargedChainDamageRatio);
                    int attachedChainDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.ElectroChargedAttachedDamageRatio);
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);
                    List<ICharacterBase> aliveTargets = BuildSortedAliveQueue(targetTeamUnits);
                    var markedChainTags = new[] { "感电", "电流感应", "元素附着-雷" };
                    var attachedChainTags = new[] { "感电", "元素附着-雷" };
                    int previousElectroBatch = _activeActionBatchId;
                    if (_activeActionBatchId == 0)
                    {
                        _activeActionBatchId = ++_nextActionBatchId;
                    }

                    try
                    {
                        for (int i = 0; i < aliveTargets.Count; i++)
                        {
                            ICharacterBase candidate = aliveTargets[i];
                            // 本次受击目标本身已由主攻击结算 100% 伤害，按实际结算去重避免重复扣血
                            if (StringComparer.Ordinal.Equals(candidate.InstanceId, target.InstanceId))
                            {
                                continue;
                            }

                            bool hasElectroMark = candidate.HasElectroChargedMark;
                            bool hasHydroOrElectroAttachment =
                                candidate.AttachedElement == ElementType.Hydro
                                || candidate.AttachedElement == ElementType.Electro;
                            if (!hasElectroMark && !hasHydroOrElectroAttachment)
                            {
                                continue;
                            }

                            // 同一目标同时满足【电流感应】与水/雷附着时，按 100% 取高去重（不重复结算）
                            int hitDamage = hasElectroMark ? markedChainDamage : attachedChainDamage;
                            IReadOnlyList<string> hitTags = hasElectroMark ? markedChainTags : attachedChainTags;
                            string hitDetail = hasElectroMark ? "感电传导（电流感应）" : "感电传导";

                            ApplySecondaryReactionHitCore(
                                actor: actor,
                                victim: candidate,
                                damage: hitDamage,
                                reaction: ElementReactionType.ElectroCharged,
                                secondaryAttachment: ElementType.None,
                                tags: hitTags,
                                detailText: hitDetail,
                                turnSequenceInRound: turnSequenceInRound,
                                recursionDepth: recursionDepth,
                                forcePostHitAttachment: ElementType.Electro);
                        }
                    }
                    finally
                    {
                        _activeActionBatchId = previousElectroBatch;
                    }

                    break;
                }

                case ElementReactionType.BloomHydro:
                {
                    ApplyBloomReaction(
                        actor: actor,
                        target: target,
                        reaction: ElementReactionType.BloomHydro,
                        parasiteDamage: ElementReactionResolver.BloomHydroParasiteDamage,
                        durationTurns: ElementReactionResolver.BloomHydroDurationTurns,
                        healAmount: ElementReactionResolver.BloomHydroHealAmount,
                        turnSequenceInRound: turnSequenceInRound);
                    break;
                }

                case ElementReactionType.BloomElectro:
                {
                    ApplyBloomReaction(
                        actor: actor,
                        target: target,
                        reaction: ElementReactionType.BloomElectro,
                        parasiteDamage: ElementReactionResolver.BloomElectroParasiteDamage,
                        durationTurns: ElementReactionResolver.BloomElectroDurationTurns,
                        healAmount: ElementReactionResolver.BloomElectroHealAmount,
                        turnSequenceInRound: turnSequenceInRound);
                    break;
                }

                case ElementReactionType.Swirl:
                {
                    if (targetEffectiveBeforeHit == ElementType.None)
                    {
                        break;
                    }

                    int swirlDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.SwirlSplashDamageRatio);
                    int targetRow = (target.SlotIndex - 1) % _config.Rows;
                    int targetCol = (target.SlotIndex - 1) / _config.Rows;

                    var neighbors = new List<ICharacterBase>(4);
                    var seenIds = new HashSet<string>(StringComparer.Ordinal) { target.InstanceId };
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);
                    // 目标周围角色（前、后、上、下）
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol - 1), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol + 1), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow - 1, targetCol), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow + 1, targetCol), neighbors, seenIds);

                    var swirlTags = new[]
                    {
                        "扩散",
                        $"元素附着-{ElementTypeUtility.FormatDisplayName(targetEffectiveBeforeHit)}"
                    };

                    int previousSwirlBatch = _activeActionBatchId;
                    if (_activeActionBatchId == 0 && neighbors.Count > 0)
                    {
                        _activeActionBatchId = ++_nextActionBatchId;
                    }

                    try
                    {
                        for (int i = 0; i < neighbors.Count; i++)
                        {
                            ApplySecondaryReactionHit(
                                actor: actor,
                                victim: neighbors[i],
                                damage: swirlDamage,
                                reaction: ElementReactionType.Swirl,
                                secondaryAttachment: targetEffectiveBeforeHit,
                                tags: swirlTags,
                                detailText: "扩散溅射",
                                turnSequenceInRound: turnSequenceInRound,
                                recursionDepth: recursionDepth);
                        }
                    }
                    finally
                    {
                        _activeActionBatchId = previousSwirlBatch;
                    }

                    break;
                }

                case ElementReactionType.Crystallize:
                {
                    if (!IsUnitAlive(actor))
                    {
                        break;
                    }

                    int shieldGain = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.CrystallizeShieldRatio);
                    int actualGained = shieldGain > 0 ? actor.GainShield(shieldGain) : 0;
                    if (actualGained > 0)
                    {
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: actor.TeamSide,
                            targetId: actor.InstanceId,
                            targetSlot: actor.SlotIndex,
                            rawAmount: shieldGain,
                            finalAmount: actualGained,
                            remainingHp: actor.CurrentHp,
                            maxHp: actor.MaxHp,
                            triggerTags: new[] { "结晶", "结晶护盾" },
                            detailText: $"结晶护盾 +{actualGained}",
                            shieldAmount: actor.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: actor.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Crystallize,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: actor.AttachedElement,
                            targetIsFrozen: actor.IsFrozen,
                            targetIsStealthed: actor.IsStealthed,
                            targetIsFocused: actor.HasFocus,
                            targetIsShackled: actor.IsSpiritShackled));
                    }

                    break;
                }
            }
        }

        private void ApplyBloomReaction(
            ICharacterBase actor,
            ICharacterBase target,
            ElementReactionType reaction,
            int parasiteDamage,
            int durationTurns,
            int healAmount,
            int turnSequenceInRound)
        {
            string reactionName = ElementReactionTypeUtility.FormatDisplayName(reaction);
            if (IsUnitAlive(target))
            {
                target.ApplyParasite(parasiteDamage, durationTurns, actor.InstanceId, reaction);
            }

            if (IsUnitAlive(actor) && healAmount > 0)
            {
                int actualHeal = actor.Heal(healAmount);
                if (actualHeal > 0)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: turnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.Heal,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: actor.TeamSide,
                        targetId: actor.InstanceId,
                        targetSlot: actor.SlotIndex,
                        rawAmount: healAmount,
                        finalAmount: actualHeal,
                        remainingHp: actor.CurrentHp,
                        maxHp: actor.MaxHp,
                        triggerTags: new[] { reactionName, $"生命补给-{healAmount}" },
                        detailText: $"生命补给 +{actualHeal}",
                        shieldAmount: actor.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: actor.MaxShield,
                        attachedElement: ElementType.None,
                        reactionType: reaction,
                        isReactionSecondary: true));
                }
            }
        }

        private void ApplySecondaryReactionHit(
            ICharacterBase actor,
            ICharacterBase victim,
            int damage,
            ElementReactionType reaction,
            ElementType secondaryAttachment,
            IReadOnlyList<string> tags,
            string detailText,
            int turnSequenceInRound,
            int recursionDepth)
        {
            ApplySecondaryReactionHitCore(
                actor,
                victim,
                damage,
                reaction,
                secondaryAttachment,
                tags,
                detailText,
                turnSequenceInRound,
                recursionDepth,
                forcePostHitAttachment: ElementType.None);
        }

        private void ApplySecondaryReactionHitCore(
            ICharacterBase actor,
            ICharacterBase victim,
            int damage,
            ElementReactionType reaction,
            ElementType secondaryAttachment,
            IReadOnlyList<string> tags,
            string detailText,
            int turnSequenceInRound,
            int recursionDepth,
            ElementType forcePostHitAttachment)
        {
            if (!IsUnitAlive(victim))
            {
                return;
            }

            // T21.1 二次溅射允许递归进入元素反应判定（受 MaxReactionRecursionDepth = 8 保护）
            ElementType victimEffectiveBeforeHit = victim.EffectiveAttachedElement;
            bool victimWasFrozenBeforeHit = victim.IsFrozen;
            ElementReactionType chainedReaction = (_enableElementReactions
                && secondaryAttachment != ElementType.None
                && recursionDepth < MaxReactionRecursionDepth)
                ? ElementReactionResolver.ResolveReaction(secondaryAttachment, victimEffectiveBeforeHit)
                : ElementReactionType.None;

            double chainedDamageUp = ElementReactionResolver.GetAmplifyingDamageUpPercent(chainedReaction);
            double victimSuperconductTakenUp = victim.HasSuperconductVulnerability
                ? ElementReactionResolver.SuperconductDamageTakenUpPercent
                : 0.0;
            double totalMultiplier = (1.0 + chainedDamageUp) * (1.0 + victimSuperconductTakenUp);
            int safeDamage = totalMultiplier > 1.0
                ? ElementReactionResolver.ScaleReactionAmount(Math.Max(0, damage), totalMultiplier)
                : Math.Max(0, damage);

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(victim);
            bool focusRedirected = !ReferenceEquals(damageReceiver, victim)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, victim.InstanceId);

            int shieldPeakBefore = damageReceiver.MaxShield;
            int shieldAbsorbed = damageReceiver.AbsorbDamageWithShield(safeDamage);
            int hpDamage = Math.Max(0, safeDamage - shieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);
            bool secondaryRevived = damageReceiver.TryConsumePendingDeathRevive(
                out int secondaryRevivePct,
                out int secondaryReviveHp);
            bool defeated = !damageReceiver.IsAlive;

            if ((secondaryAttachment == ElementType.Hydro || secondaryAttachment == ElementType.Cryo)
                && !defeated
                && damageReceiver.IsBurning)
            {
                damageReceiver.ClearBurning();
            }

            if (chainedReaction != ElementReactionType.None)
            {
                if (victim.IsAlive
                    && ElementReactionResolver.ShouldConsumeTargetElementOnReaction(
                        chainedReaction,
                        victimEffectiveBeforeHit,
                        victimWasFrozenBeforeHit))
                {
                    victim.ClearElementAttachment();
                    victim.ClearFreeze();
                }
            }
            else if (!defeated && ElementTypeUtility.IsDirectlyAttachable(secondaryAttachment))
            {
                damageReceiver.ApplyElementAttachment(secondaryAttachment);
            }

            // T82 强制覆盖受击者元素附着（如【感电】传导后为所有受伤角色施加/覆盖雷附着，不触发二次递归反应）
            if (forcePostHitAttachment != ElementType.None
                && !defeated
                && ElementTypeUtility.IsDirectlyAttachable(forcePostHitAttachment))
            {
                damageReceiver.ApplyElementAttachment(forcePostHitAttachment);
            }

            ElementReactionType emittedReaction = chainedReaction != ElementReactionType.None
                ? chainedReaction
                : reaction;
            IReadOnlyList<string> emittedTags = tags;
            string emittedDetail = detailText;
            if (chainedReaction != ElementReactionType.None || victimSuperconductTakenUp > 0.0 || focusRedirected || secondaryRevived)
            {
                var mergedTags = new List<string>((tags != null ? tags.Count : 0) + 4);
                if (tags != null)
                {
                    for (int i = 0; i < tags.Count; i++)
                    {
                        AddUniqueTag(mergedTags, tags[i]);
                    }
                }

                if (focusRedirected)
                {
                    AddUniqueTag(mergedTags, "集中转移");
                }

                if (secondaryRevived)
                {
                    AddUniqueTag(mergedTags, $"死亡复生-{secondaryRevivePct}");
                }

                if (victimSuperconductTakenUp > 0.0)
                {
                    AddUniqueTag(mergedTags, "受伤提升-50");
                }

                if (chainedReaction != ElementReactionType.None)
                {
                    string chainedName = ElementReactionTypeUtility.FormatDisplayName(chainedReaction);
                    AddUniqueTag(mergedTags, chainedName);
                    emittedDetail = string.IsNullOrWhiteSpace(detailText)
                        ? chainedName
                        : $"{detailText}->{chainedName}";
                }

                emittedTags = mergedTags;
            }

            int remainingShield = damageReceiver.CurrentShield;
            int maxShield = remainingShield > 0
                ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, damageReceiver.MaxShield))
                : 0;

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: safeDamage,
                finalAmount: actualDamage,
                remainingHp: damageReceiver.CurrentHp,
                maxHp: damageReceiver.MaxHp,
                triggerTags: emittedTags,
                detailText: emittedDetail,
                shieldAmount: remainingShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: maxShield,
                attachedElement: secondaryAttachment,
                reactionType: emittedReaction,
                isReactionSecondary: true,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled,
                targetIsBurning: damageReceiver.IsAlive && damageReceiver.IsBurning));

            if (secondaryRevived)
            {
                EmitDeathReviveEvent(damageReceiver, secondaryRevivePct, secondaryReviveHp, turnSequenceInRound);
            }

            if (defeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: safeDamage,
                    finalAmount: actualDamage,
                    triggerTags: emittedTags,
                    reactionType: emittedReaction,
                    detailText: emittedDetail,
                    isReactionSecondary: true);
            }

            if (chainedReaction != ElementReactionType.None)
            {
                ExecutePostHitReactionEffects(
                    reaction: chainedReaction,
                    actor: actor,
                    target: damageReceiver,
                    referenceDamage: safeDamage,
                    targetEffectiveBeforeHit: victimEffectiveBeforeHit,
                    turnSequenceInRound: turnSequenceInRound,
                    recursionDepth: recursionDepth + 1);
            }
        }

        private static DamageResolutionResult ApplyElementalMultipliers(
            DamageResolutionResult baseResolution,
            double extraOutgoingBonus,
            double extraIncomingBonus,
            ElementReactionType reaction)
        {
            double nextOutgoingBonus = baseResolution.OutgoingBonusPercent + extraOutgoingBonus;
            double nextIncomingBonus = baseResolution.IncomingBonusPercent + extraIncomingBonus;
            double nextOutgoingMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                1.0 + nextOutgoingBonus - baseResolution.OutgoingReductionPercent);
            double nextIncomingMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                1.0 + nextIncomingBonus - baseResolution.IncomingReductionPercent);
            double nextNetMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                nextOutgoingMult * nextIncomingMult);

            int multipliedDamage = ElementReactionResolver.ScaleReactionAmount(
                baseResolution.EffectiveBaseDamage,
                nextNetMult);
            int preShield = EffectResolver.ApplyFlatDamageModifiers(
                multipliedDamage,
                baseResolution.FlatDamageUp,
                baseResolution.FlatDamageDown);
            int shieldAbsorbed = Math.Min(preShield, baseResolution.ShieldAmount);
            int finalDamage = Math.Max(0, preShield - shieldAbsorbed);

            var tags = new List<string>(baseResolution.AppliedTags.Count + 2);
            for (int i = 0; i < baseResolution.AppliedTags.Count; i++)
            {
                AddUniqueTag(tags, baseResolution.AppliedTags[i]);
            }

            if (extraOutgoingBonus > 0.0 && reaction != ElementReactionType.None)
            {
                AddUniqueTag(tags, ElementReactionTypeUtility.FormatDisplayName(reaction));
            }

            if (extraIncomingBonus > 0.0)
            {
                AddUniqueTag(tags, "受伤提升-50");
            }

            return new DamageResolutionResult(
                baseDamage: baseResolution.BaseDamage,
                finalDamage: finalDamage,
                outgoingMultiplier: nextOutgoingMult,
                incomingMultiplier: nextIncomingMult,
                netMultiplier: nextNetMult,
                outgoingBonusPercent: nextOutgoingBonus,
                outgoingReductionPercent: baseResolution.OutgoingReductionPercent,
                incomingBonusPercent: nextIncomingBonus,
                incomingReductionPercent: baseResolution.IncomingReductionPercent,
                hasModifiersApplied: true,
                appliedTags: tags,
                critDamageBonusPercent: baseResolution.CritDamageBonusPercent,
                isCrit: baseResolution.IsCrit,
                isBlocked: baseResolution.IsBlocked,
                isPierced: baseResolution.IsPierced,
                critMultiplier: baseResolution.CritMultiplier,
                blockOrPierceMultiplier: baseResolution.BlockOrPierceMultiplier,
                critDamageReductionPercent: baseResolution.CritDamageReductionPercent,
                critRateBonusPercent: baseResolution.CritRateBonusPercent,
                critRateReductionPercent: baseResolution.CritRateReductionPercent,
                blockRateBonusPercent: baseResolution.BlockRateBonusPercent,
                blockRateReductionPercent: baseResolution.BlockRateReductionPercent,
                pierceRateBonusPercent: baseResolution.PierceRateBonusPercent,
                pierceRateReductionPercent: baseResolution.PierceRateReductionPercent,
                effectiveBaseDamage: baseResolution.EffectiveBaseDamage,
                attackFlatBonus: baseResolution.AttackFlatBonus,
                attackFlatReduction: baseResolution.AttackFlatReduction,
                defenseFlatBonus: baseResolution.DefenseFlatBonus,
                defenseFlatReduction: baseResolution.DefenseFlatReduction,
                shieldAmount: baseResolution.ShieldAmount,
                shieldAbsorbed: shieldAbsorbed,
                pointGainAmount: baseResolution.PointGainAmount,
                pointLossAmount: baseResolution.PointLossAmount,
                pointDrainAmount: baseResolution.PointDrainAmount,
                attachedElement: baseResolution.AttachedElement,
                flatDamageUp: baseResolution.FlatDamageUp,
                flatDamageDown: baseResolution.FlatDamageDown,
                attackMultiplierBonusPercent: baseResolution.AttackMultiplierBonusPercent);
        }

        private ElementType ResolveAttackElement(
            ICharacterBase actor,
            bool isUltimate,
            DamageResolutionResult resolution)
        {
            if (resolution != null && resolution.AttachedElement != ElementType.None)
            {
                return resolution.AttachedElement;
            }

            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitAttackElements.TryGetValue(actor.InstanceId, out ElementType overrideElement)
                && overrideElement != ElementType.None)
            {
                return overrideElement;
            }

            if (isUltimate
                && _passiveRuntime.TryResolveStructuredUltimateAttackElement(actor, out ElementType structuredElement))
            {
                return actor != null && actor.ConvertedElement != ElementType.None
                    ? actor.EffectiveElement
                    : structuredElement;
            }

            if (!isUltimate
                && _passiveRuntime.TryResolveStructuredBasicAttackElement(actor, out ElementType structuredBasicElement))
            {
                return actor != null && actor.ConvertedElement != ElementType.None
                    ? actor.EffectiveElement
                    : structuredBasicElement;
            }

            if (actor is CharacterBase characterBase && characterBase.Profile != null)
            {
                string skillDesc = isUltimate
                    ? characterBase.Profile.UltimateDescription
                    : characterBase.Profile.BasicAttackDescription;
                if (_keywordParser.HasElementAttachmentKeyword(skillDesc) && actor.EffectiveElement != ElementType.None)
                {
                    return actor.EffectiveElement;
                }
            }

            if (actor != null && actor.EffectiveElement != ElementType.None)
            {
                return actor.EffectiveElement;
            }

            return ElementType.None;
        }

    }
}
