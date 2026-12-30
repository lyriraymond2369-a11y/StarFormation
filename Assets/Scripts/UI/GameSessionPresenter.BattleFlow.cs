using System;
using System.Collections;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Grid;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.UI
{
    public sealed partial class GameSessionPresenter
    {
        private void HandleStartBattleRequested()
        {
            if (_isBattlePlaying || _stageManager == null)
            {
                return;
            }

            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
                return;
            }

            _isBattlePlaying = true;
            _skipRequested = false;
            mainBattleView.HideAllModals();
            characterInfoPageView?.Close();
            enemyDetailPageView?.Close();
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.ClearBattleLog();
            mainBattleView.SetPrimaryButtonsInteractable(false, false);

            _playerFormation.LockFormation();
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapBattleContext != null)
            {
                _lastAppliedBattleSeed = _activeMapBattleContext.BattleSeed;
                _random = new SeededRandomSource(_activeMapBattleContext.BattleSeed);
                RebuildPlayerUnitsFromFormation();
                BuildEnemyUnitsForEncounter(
                    _activeMapBattleContext.EncounterStageIndex,
                    _activeMapBattleContext.IsElite);
            }
            else
            {
                RebuildPlayerUnitsFromFormation();
                BuildEnemyUnitsForStage(_stageManager.CurrentStageIndex);
            }

            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.SetFeedbackEnabled(_combatFeedbackEnabled);
            mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
            mainBattleView.SetBattleReplayMode(true);
            mainBattleView.SetCombatHudVisible(true);

            int preBattlePlayerSpeed = MainBattleView.SumAliveSpeed(_playerUnits);
            int preBattleEnemySpeed = MainBattleView.SumAliveSpeed(_enemyUnits);
            Dictionary<(TeamSide, int), int> unitSpeedByKey = CaptureInitialUnitSpeeds();
            List<CombatTurnQueueView.QueueUnitEntry> initialPlayerQueue = BuildQueueEntries(_playerUnits);
            List<CombatTurnQueueView.QueueUnitEntry> initialEnemyQueue = BuildQueueEntries(_enemyUnits);

            BattleResult result = SimulateCurrentStageBattle();

            dialogueBoxView?.Hide();
            TryPlayCombatHookDialogue(DialogueHookTiming.OnBattleStart, () =>
            {
                if (!_isBattlePlaying)
                {
                    return;
                }

                _playbackRoutine = StartCoroutine(PlayBattleRoutine(
                    result,
                    preBattlePlayerSpeed,
                    preBattleEnemySpeed,
                    unitSpeedByKey,
                    initialPlayerQueue,
                    initialEnemyQueue));
            });
        }

        private void HandleSkipBattleRequested()
        {
            if (_isBattlePlaying)
            {
                _skipRequested = true;
                attackTrajectoryVfx?.ClearAll();
                elementReactionVfx?.ClearAll();
                statusEffectVfx?.ClearAll();
                sfxController?.ClearAll();
                mainBattleView?.ResetAllCombatFeedback();
            }
        }

        private void HandleResultPrimaryActionRequested()
        {
            if (_pendingNextStageAfterResultModal)
            {
                _pendingNextStageAfterResultModal = false;
                mainBattleView.HideAllModals();
                if (_isStepChoiceMode)
                {
                    MapNodeType rewardTier = GetCurrentRewardNodeType();
                    int layerNumber = _activeMapNode != null ? _activeMapNode.LayerIndex + 1 : 1;
                    int totalLayers = _runStepController != null ? _runStepController.TotalLayers : NextNodeChoiceConfig.DefaultTotalLayers;
                    string title = $"{FormatRewardNodeTierLabel(rewardTier)}奖励";
                    OpenIndependentRewardPage(rewardTier, layerNumber, totalLayers, title, _activeMapNode);
                    return;
                }

                OpenPostStageBuffChoice(GetCurrentEncounterStageIndex());
                return;
            }

            if (_isStepChoiceMode)
            {
                StartStepChoiceRun();
                return;
            }

            if (_isNodeMapMode)
            {
                StartNodeMapRun();
                return;
            }

            StartNewRun();
        }

        private void HandleResultReturnMainRequested()
        {
            HandleReturnToStartRequested();
        }

        private BattleResult SimulateCurrentStageBattle()
        {
            _lastRoomRuleDiagnostics.Clear();
            _lastRegisteredRoomRuleHookIds.Clear();

            BattlePipeline pipeline = null;
            IDamageCalculator damageCalculator = _bossPhaseController != null
                ? (IDamageCalculator)new BossStageDamageCalculator(_currentBoss, _bossPhaseController, () => pipeline.CurrentRound)
                : new DefaultDamageCalculator();

            _effectResolver = BuildEffectResolverFromActiveBuffs(
                _buffSystem != null ? _buffSystem.ActiveBuffs : null,
                _keywordParser);

            pipeline = new BattlePipeline(
                _config,
                new RowPriorityTargetSelector(_config),
                damageCalculator,
                _battleBuffRuntime,
                _effectResolver,
                _random,
                ultimateHook: null,
                enableAutoUltimate: true);

            CombatEffectHookBus roomRuleHookBus = null;
            RoomRuleDispatcher roomRuleDispatcher = null;
            IReadOnlyList<CombatRoomRuleDefinition> activeRules = ResolveEffectiveCombatRoomRules(GetCurrentEncounterStageIndex());
            _lastEffectiveCombatRoomRules = activeRules ?? Array.Empty<CombatRoomRuleDefinition>();
            if (activeRules != null && activeRules.Count > 0)
            {
                roomRuleHookBus = new CombatEffectHookBus();
                roomRuleDispatcher = new RoomRuleDispatcher(message =>
                {
                    _lastRoomRuleDiagnostics.Add(message);
                    Debug.LogWarning(message);
                });

                IReadOnlyList<string> registeredIds = roomRuleDispatcher.RegisterRules(roomRuleHookBus, activeRules);
                for (int i = 0; i < registeredIds.Count; i++)
                {
                    _lastRegisteredRoomRuleHookIds.Add(registeredIds[i]);
                }

                pipeline.SetEffectHookBus(roomRuleHookBus);
            }

            Action<BossPhaseTransition> onPhaseChanged = transition =>
            {
                string phaseTag = _bossPhaseController != null && _bossPhaseController.TransitionMode == BossPhaseTransitionMode.DeathReviveCount
                    ? (transition.To == BossPhase.Phase2 ? "战役激增-100" : "伤害提升-15")
                    : (transition.To == BossPhase.Phase2 ? "相位偏移" : "过载");
                pipeline.RecordExternalEvent(new BattleCombatEvent(
                    roundIndex: pipeline.CurrentRound,
                    turnIndex: 0,
                    firstMover: pipeline.FirstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: TeamSide.Enemy,
                    attackerId: BossUnitId,
                    attackerSlot: _currentBoss != null ? _currentBoss.SlotIndex : 0,
                    targetSide: TeamSide.Enemy,
                    targetId: BossUnitId,
                    targetSlot: _currentBoss != null ? _currentBoss.SlotIndex : 0,
                    rawAmount: transition.HpPercent,
                    finalAmount: (int)transition.To,
                    remainingHp: _currentBoss != null ? _currentBoss.CurrentHp : 0,
                    maxHp: _currentBoss != null ? _currentBoss.MaxHp : 0,
                    triggerTags: new[] { phaseTag },
                    overloadStacks: _bossPhaseController != null ? _bossPhaseController.OverloadStacks : 0,
                    detailText: BuildBossTransitionMessage(transition),
                    shieldAmount: _currentBoss != null ? _currentBoss.CurrentShield : 0,
                    shieldAbsorbed: 0,
                    shieldMax: _currentBoss != null ? _currentBoss.MaxShield : 0));
            };

            if (_bossPhaseController != null)
            {
                _bossPhaseController.PhaseChanged += onPhaseChanged;
            }

            Action<BattleActionRecord> onActionExecuted = _ =>
            {
                _bossPhaseController?.EvaluatePhase();
            };

            pipeline.ActionExecuted += onActionExecuted;

            try
            {
                IReadOnlyList<RelicDefinition> effectiveRelics = _nextBattlePrepState.BuildEffectiveRelicsForNextBattle(OwnedRelics);
                _nextBattlePrepState.RegisterAutoClearOnBattleEnded(pipeline);

                pipeline.Initialize(
                    _playerUnits,
                    _enemyUnits,
                    clearResidualElementalStatuses: true,
                    ownedRelics: effectiveRelics);

                while (pipeline.Outcome == BattleOutcome.Ongoing)
                {
                    if (!pipeline.StepRound())
                    {
                        break;
                    }

                    if (pipeline.Outcome == BattleOutcome.Ongoing
                        && _bossPhaseController != null
                        && _bossPhaseController.TransitionMode == BossPhaseTransitionMode.HpRatio
                        && _currentBoss != null
                        && _currentBoss.IsAlive
                        && _bossPhaseController.CurrentPhase == BossPhase.Phase3)
                    {
                        int stacks = _bossPhaseController.AdvanceOverloadStack();

                        for (int i = 0; i < _playerUnits.Count; i++)
                        {
                            ICharacterBase playerUnit = _playerUnits[i];
                            if (playerUnit == null || !playerUnit.IsAlive)
                            {
                                continue;
                            }

                            int tickDamage = _bossPhaseController.ComputeOverloadTickDamage(playerUnit);
                            int shieldPeakBefore = playerUnit.MaxShield;
                            int shieldAbsorbed = playerUnit.AbsorbDamageWithShield(tickDamage);
                            int hpDamage = Math.Max(0, tickDamage - shieldAbsorbed);
                            int actual = playerUnit.TakeDamage(hpDamage);
                            int remainingShield = playerUnit.CurrentShield;
                            int maxShield = remainingShield > 0 ? Math.Max(shieldPeakBefore, playerUnit.MaxShield) : 0;
                            pipeline.RecordExternalEvent(new BattleCombatEvent(
                                roundIndex: pipeline.CurrentRound,
                                turnIndex: 0,
                                firstMover: pipeline.FirstMover,
                                eventKind: CombatEventKind.OverloadTick,
                                attackerSide: TeamSide.Enemy,
                                attackerId: BossUnitId,
                                attackerSlot: _currentBoss.SlotIndex,
                                targetSide: TeamSide.Player,
                                targetId: playerUnit.InstanceId,
                                targetSlot: playerUnit.SlotIndex,
                                rawAmount: tickDamage,
                                finalAmount: actual,
                                remainingHp: playerUnit.CurrentHp,
                                maxHp: playerUnit.MaxHp,
                                triggerTags: new[] { "过载" },
                                overloadStacks: stacks,
                                detailText: $"过载 x{stacks}",
                                shieldAmount: remainingShield,
                                shieldAbsorbed: shieldAbsorbed,
                                shieldMax: maxShield));

                            if (!playerUnit.IsAlive)
                            {
                                pipeline.RecordExternalEvent(new BattleCombatEvent(
                                    roundIndex: pipeline.CurrentRound,
                                    turnIndex: 0,
                                    firstMover: pipeline.FirstMover,
                                    eventKind: CombatEventKind.UnitDefeated,
                                    attackerSide: TeamSide.Enemy,
                                    attackerId: BossUnitId,
                                    attackerSlot: _currentBoss.SlotIndex,
                                    targetSide: TeamSide.Player,
                                    targetId: playerUnit.InstanceId,
                                    targetSlot: playerUnit.SlotIndex,
                                    rawAmount: tickDamage,
                                    finalAmount: actual,
                                    remainingHp: 0,
                                    maxHp: playerUnit.MaxHp,
                                    triggerTags: new[] { "过载" },
                                    overloadStacks: stacks));
                            }
                        }
                    }
                }

                return pipeline.RunToEnd();
            }
            finally
            {
                pipeline.ActionExecuted -= onActionExecuted;
                if (_bossPhaseController != null)
                {
                    _bossPhaseController.PhaseChanged -= onPhaseChanged;
                }

                if (roomRuleDispatcher != null && roomRuleHookBus != null)
                {
                    roomRuleDispatcher.UnregisterAll(roomRuleHookBus);
                }

                pipeline.SetEffectHookBus(null);
                _nextBattlePrepState.ClearAfterBattle();
            }
        }

        private IEnumerator PlayBattleRoutine(
            BattleResult result,
            int playerSpeedSum,
            int enemySpeedSum,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            List<CombatTurnQueueView.QueueUnitEntry> alivePlayerQueue,
            List<CombatTurnQueueView.QueueUnitEntry> aliveEnemyQueue)
        {
            int stageIndex = GetCurrentEncounterStageIndex();
            _displayedBossPhase = _currentBoss != null ? (BossPhase?)BossPhase.Phase1 : null;
            _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
            _displayedAliveEnemyCount = aliveEnemyQueue != null ? aliveEnemyQueue.Count : CountAliveUnits(_enemyUnits);
            _displayedOverloadStacks = 0;

            // T40: 战前先将 Round 0（OnBattleStart）的 HP 上限/护盾快照同步到 UI 血条，确保【生命提升-50】等开战强化在首回合前即刻可见
            IReadOnlyList<BattleCombatEvent> events = result.CombatEvents;
            for (int preIndex = 0; preIndex < events.Count; preIndex++)
            {
                BattleCombatEvent preEvent = events[preIndex];
                if (preEvent.RoundIndex > 0)
                {
                    break;
                }

                if (preEvent.EventKind == CombatEventKind.BuffTriggered
                    && (preEvent.MaxHp > 0 || preEvent.ShieldAmount > 0))
                {
                    UnitSlotView preSlot = mainBattleView.GetMainSlotView(preEvent.TargetSide, preEvent.TargetSlot);
                    if (preSlot != null)
                    {
                        int maxHp = preEvent.MaxHp > 0 ? preEvent.MaxHp : preSlot.DisplayMaxHp;
                        int hp = preEvent.MaxHp > 0 ? preEvent.RemainingHp : preSlot.DisplayHp;
                        bool alive = preEvent.MaxHp > 0 ? preEvent.RemainingHp > 0 : preSlot.DisplayAlive;
                        preSlot.ApplyReplaySnapshot(hp, maxHp, alive, preEvent.ShieldAmount, preEvent.ShieldMax);
                    }
                }
            }

            mainBattleView.SetFeedbackEnabled(_combatFeedbackEnabled);
            mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
            mainBattleView.UpdateSpeedAndFirstMover(playerSpeedSum, enemySpeedSum);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                stageIndex,
                _displayedBossPhase,
                _displayedBossDeathReviveStacks,
                _displayedAliveEnemyCount,
                _lastEffectiveCombatRoomRules));
            mainBattleView.UpdateCombatTurnQueue(0, result.FirstMover, alivePlayerQueue, aliveEnemyQueue);
            mainBattleView.SetBattleToast(result.FirstMover == TeamSide.Player
                ? "战斗开始！我方速度占优，获得先手！"
                : "战斗开始！敌方速度占优，敌方先手！");

            if (!_skipRequested)
            {
                yield return WaitForPlaybackOrSkip(actionIntervalDuration);
            }

            for (int i = 0; i < events.Count; i++)
            {
                BattleCombatEvent e = events[i];
                mainBattleView.AppendBattleLogEvent(e);

                if (_skipRequested)
                {
                    continue;
                }

                mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
                mainBattleView.UpdateHeaderStatus(stageIndex, e.RoundIndex, _displayedBossPhase);

                switch (e.EventKind)
                {
                    case CombatEventKind.Heal:
                    {
                        UnitSlotView targetSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        if (targetSlot != null)
                        {
                            string tag = e.TriggerTags.Count > 0 ? e.TriggerTags[0] : "续航";
                            targetSlot.PlayHealFeedback(e.FinalAmount, e.RemainingHp, tag, e.ShieldAmount, e.ShieldMax);
                            if (e.HasElementStateSnapshot)
                            {
                                targetSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                targetSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }
                        }

                        yield return WaitForPlaybackOrSkip(actionHighlightDuration * 0.8f);
                        break;
                    }

                    case CombatEventKind.Attack:
                    case CombatEventKind.ZeroDamage:
                    {
                        BattleReplayBatch batch = CollectReplayBatch(events, i);
                        for (int logIdx = batch.StartIndex + 1; logIdx <= batch.EndIndex; logIdx++)
                        {
                            mainBattleView.AppendBattleLogEvent(events[logIdx]);
                        }

                        if (batch.PrimaryAttackIndices.Count > 0)
                        {
                            BattleCombatEvent lead = events[batch.PrimaryAttackIndices[0]];
                            UnitSlotView actorSlot = mainBattleView.GetMainSlotView(lead.AttackerSide, lead.AttackerSlot);
                            var primaryTargetSlots = new List<UnitSlotView>(batch.PrimaryAttackIndices.Count);
                            var highlightedTargets = new List<UnitSlotView>(batch.PrimaryAttackIndices.Count);
                            var seenTargetSlots = new HashSet<UnitSlotView>();

                            for (int p = 0; p < batch.PrimaryAttackIndices.Count; p++)
                            {
                                BattleCombatEvent hit = events[batch.PrimaryAttackIndices[p]];
                                UnitSlotView slot = mainBattleView.GetMainSlotView(hit.TargetSide, hit.TargetSlot);
                                if (slot != null && seenTargetSlots.Add(slot))
                                {
                                    primaryTargetSlots.Add(slot);
                                    highlightedTargets.Add(slot);
                                }
                            }

                            mainBattleView.ClearAllActingHighlights();
                            mainBattleView.UpdateCombatTurnQueue(
                                lead.RoundIndex,
                                lead.FirstMover,
                                alivePlayerQueue,
                                aliveEnemyQueue,
                                lead.AttackerSide,
                                lead.AttackerSlot);

                            if (actorSlot != null)
                            {
                                actorSlot.SetActingHighlight(true);
                            }

                            for (int h = 0; h < highlightedTargets.Count; h++)
                            {
                                highlightedTargets[h].SetTargetHighlight(true);
                            }

                            if (!_skipRequested)
                            {
                                SfxId? castSfx = ResolveAttackCastSfx(lead);
                                if (castSfx.HasValue)
                                {
                                    EnsureSfxController()?.Play(castSfx.Value);
                                }
                            }

                            if (!_skipRequested && actorSlot != null && primaryTargetSlots.Count > 0)
                            {
                                AttackTrajectoryVfx trajectoryVfx = EnsureAttackTrajectoryVfx();
                                if (trajectoryVfx != null)
                                {
                                    AttackTrajectoryStyle trajectoryStyle = ResolveAttackTrajectoryStyle(lead);
                                    Transform overlayHost = mainBattleView != null ? mainBattleView.transform : transform;
                                    if (primaryTargetSlots.Count > 1)
                                    {
                                        yield return trajectoryVfx.PlayBatchTrajectoriesRoutine(
                                            actorSlot,
                                            primaryTargetSlots,
                                            trajectoryStyle,
                                            overlayHost,
                                            () => BattleSpeedMultiplier,
                                            () => _skipRequested);
                                    }
                                    else if (!ReferenceEquals(actorSlot, primaryTargetSlots[0]))
                                    {
                                        yield return trajectoryVfx.PlayTrajectoryRoutine(
                                            actorSlot,
                                            primaryTargetSlots[0],
                                            trajectoryStyle,
                                            overlayHost,
                                            () => BattleSpeedMultiplier,
                                            () => _skipRequested);
                                    }
                                    else
                                    {
                                        yield return WaitForPlaybackOrSkip(actionHighlightDuration);
                                    }
                                }
                                else
                                {
                                    yield return WaitForPlaybackOrSkip(actionHighlightDuration);
                                }
                            }
                            else
                            {
                                yield return WaitForPlaybackOrSkip(actionHighlightDuration);
                            }

                            bool anyPrimaryReaction = false;
                            if (!_skipRequested)
                            {
                                var impactAgg = new BatchImpactAggregate();
                                for (int p = 0; p < batch.PrimaryAttackIndices.Count; p++)
                                {
                                    BattleCombatEvent hit = events[batch.PrimaryAttackIndices[p]];
                                    if (hit.ReactionType != ElementReactionType.None)
                                    {
                                        anyPrimaryReaction = true;
                                    }

                                    ApplySingleAttackImpactFeedback(hit, actorSlot, isReactionSecondaryHit: false, ref impactAgg);
                                }

                                FlushBatchImpactAudioAndShake(impactAgg, isSecondaryBatch: false);
                            }

                            int firstSecondaryIndex = batch.SecondaryAttackIndices.Count > 0
                                ? batch.SecondaryAttackIndices[0]
                                : int.MaxValue;

                            for (int s = 0; s < batch.SideEffectIndices.Count; s++)
                            {
                                int evIdx = batch.SideEffectIndices[s];
                                if (evIdx >= firstSecondaryIndex)
                                {
                                    continue;
                                }

                                ApplyBatchedSideEffectEvent(
                                    events[evIdx],
                                    stageIndex,
                                    alivePlayerQueue,
                                    aliveEnemyQueue,
                                    unitSpeedByKey,
                                    ref playerSpeedSum,
                                    ref enemySpeedSum);
                            }

                            if (batch.SecondaryAttackIndices.Count > 0)
                            {
                                if (!_skipRequested)
                                {
                                    yield return WaitForPlaybackOrSkip(0.08f);
                                }

                                if (!_skipRequested)
                                {
                                    var secAgg = new BatchImpactAggregate();
                                    for (int p = 0; p < batch.SecondaryAttackIndices.Count; p++)
                                    {
                                        BattleCombatEvent secHit = events[batch.SecondaryAttackIndices[p]];
                                        UnitSlotView secActorSlot = mainBattleView.GetMainSlotView(secHit.AttackerSide, secHit.AttackerSlot);
                                        ApplySingleAttackImpactFeedback(secHit, secActorSlot, isReactionSecondaryHit: true, ref secAgg);
                                    }

                                    FlushBatchImpactAudioAndShake(secAgg, isSecondaryBatch: true);
                                }

                                for (int s = 0; s < batch.SideEffectIndices.Count; s++)
                                {
                                    int evIdx = batch.SideEffectIndices[s];
                                    if (evIdx < firstSecondaryIndex)
                                    {
                                        continue;
                                    }

                                    ApplyBatchedSideEffectEvent(
                                        events[evIdx],
                                        stageIndex,
                                        alivePlayerQueue,
                                        aliveEnemyQueue,
                                        unitSpeedByKey,
                                        ref playerSpeedSum,
                                        ref enemySpeedSum);
                                }
                            }

                            float effectiveInterval = Mathf.Abs(actionIntervalDuration - 0.25f) < 0.001f
                                ? 0.46f
                                : actionIntervalDuration;
                            if (anyPrimaryReaction || batch.SecondaryAttackIndices.Count > 0)
                            {
                                effectiveInterval = Mathf.Min(effectiveInterval, 0.26f);
                            }

                            yield return WaitForPlaybackOrSkip(effectiveInterval);

                            if (actorSlot != null)
                            {
                                actorSlot.SetActingHighlight(false);
                            }

                            for (int h = 0; h < highlightedTargets.Count; h++)
                            {
                                highlightedTargets[h].SetTargetHighlight(false);
                            }
                        }
                        else if (batch.SecondaryAttackIndices.Count > 0)
                        {
                            // T59 扩散/超载/感电/燃烧跳伤等同批次副目标特效与伤害一次性并发播完
                            var secHighlighted = new List<UnitSlotView>(batch.SecondaryAttackIndices.Count);
                            var seenSec = new HashSet<UnitSlotView>();
                            for (int p = 0; p < batch.SecondaryAttackIndices.Count; p++)
                            {
                                BattleCombatEvent secHit = events[batch.SecondaryAttackIndices[p]];
                                UnitSlotView slot = mainBattleView.GetMainSlotView(secHit.TargetSide, secHit.TargetSlot);
                                if (slot != null && seenSec.Add(slot))
                                {
                                    slot.SetTargetHighlight(true);
                                    secHighlighted.Add(slot);
                                }
                            }

                            yield return WaitForPlaybackOrSkip(0.08f);

                            if (!_skipRequested)
                            {
                                var secAgg = new BatchImpactAggregate();
                                for (int p = 0; p < batch.SecondaryAttackIndices.Count; p++)
                                {
                                    BattleCombatEvent secHit = events[batch.SecondaryAttackIndices[p]];
                                    UnitSlotView secActorSlot = mainBattleView.GetMainSlotView(secHit.AttackerSide, secHit.AttackerSlot);
                                    ApplySingleAttackImpactFeedback(secHit, secActorSlot, isReactionSecondaryHit: true, ref secAgg);
                                }

                                FlushBatchImpactAudioAndShake(secAgg, isSecondaryBatch: true);
                            }

                            for (int s = 0; s < batch.SideEffectIndices.Count; s++)
                            {
                                ApplyBatchedSideEffectEvent(
                                    events[batch.SideEffectIndices[s]],
                                    stageIndex,
                                    alivePlayerQueue,
                                    aliveEnemyQueue,
                                    unitSpeedByKey,
                                    ref playerSpeedSum,
                                    ref enemySpeedSum);
                            }

                            float effectiveInterval = Mathf.Abs(actionIntervalDuration - 0.25f) < 0.001f
                                ? 0.46f
                                : actionIntervalDuration;
                            yield return WaitForPlaybackOrSkip(Mathf.Min(effectiveInterval, 0.22f));

                            for (int h = 0; h < secHighlighted.Count; h++)
                            {
                                secHighlighted[h].SetTargetHighlight(false);
                            }
                        }

                        i = batch.EndIndex;
                        break;
                    }

                    case CombatEventKind.BuffTriggered:
                    {
                        ApplyBuffTriggeredReplayEvent(e);
                        break;
                    }

                    case CombatEventKind.BossPhaseChanged:
                    {
                        _displayedBossPhase = (BossPhase)e.FinalAmount;
                        _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
                        mainBattleView.UpdateHeaderStatus(stageIndex, e.RoundIndex, _displayedBossPhase);
                        mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                            stageIndex,
                            _displayedBossPhase,
                            _displayedBossDeathReviveStacks,
                            _displayedAliveEnemyCount,
                            _lastEffectiveCombatRoomRules));
                        mainBattleView.SetBattleToast(e.DetailText);
                        mainBattleView.PlayBoardShake(9.5f, 0.22f);

                        if (_currentBoss != null)
                        {
                            UnitSlotView bossSlot = mainBattleView.GetMainSlotView(TeamSide.Enemy, _currentBoss.SlotIndex);
                            if (bossSlot != null)
                            {
                                if (e.MaxHp > 0)
                                {
                                    bossSlot.ApplyReplaySnapshot(e.RemainingHp, e.MaxHp, e.RemainingHp > 0, e.ShieldAmount, e.ShieldMax);
                                }

                                if (e.HasElementStateSnapshot)
                                {
                                    bossSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                    bossSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                                }

                                bossSlot.PlayCategorizedFloatingText($"Boss {_displayedBossPhase}", FloatingFeedbackKind.BossPhaseOrOverload);
                            }
                        }

                        yield return WaitForPlaybackOrSkip(phaseToastDuration);
                        break;
                    }

                    case CombatEventKind.OverloadTick:
                    {
                        BattleReplayBatch overloadBatch = CollectReplayBatch(events, i);
                        for (int logIdx = overloadBatch.StartIndex + 1; logIdx <= overloadBatch.EndIndex; logIdx++)
                        {
                            mainBattleView.AppendBattleLogEvent(events[logIdx]);
                        }

                        if (_displayedOverloadStacks != e.OverloadStacks)
                        {
                            _displayedOverloadStacks = e.OverloadStacks;
                            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                                stageIndex,
                                _displayedBossPhase,
                                _displayedBossDeathReviveStacks,
                                _displayedAliveEnemyCount,
                                _lastEffectiveCombatRoomRules));
                            mainBattleView.SetBattleToast($"Boss【过载】第 {_displayedOverloadStacks} 层触发，对我方全体造成跳伤！");
                        }

                        bool anyShieldBreak = false;
                        bool anyOverloadHit = false;
                        for (int k = 0; k < overloadBatch.OverloadTickIndices.Count; k++)
                        {
                            BattleCombatEvent tickEvent = events[overloadBatch.OverloadTickIndices[k]];
                            UnitSlotView targetSlot = mainBattleView.GetMainSlotView(tickEvent.TargetSide, tickEvent.TargetSlot);
                            if (targetSlot == null)
                            {
                                continue;
                            }

                            bool fullyAbsorbed = tickEvent.ShieldAbsorbed > 0 && tickEvent.FinalAmount <= 0;
                            string overloadLabel = fullyAbsorbed
                                ? $"护盾吸收 -{tickEvent.ShieldAbsorbed}"
                                : $"过载 x{tickEvent.OverloadStacks} -{tickEvent.FinalAmount}";
                            FloatingFeedbackKind overloadKind = fullyAbsorbed
                                ? FloatingFeedbackKind.ShieldAbsorb
                                : FloatingFeedbackKind.BossPhaseOrOverload;

                            targetSlot.PlayHitFeedback(
                                tickEvent.FinalAmount,
                                tickEvent.RemainingHp,
                                tickEvent.RemainingHp <= 0,
                                overloadLabel,
                                overloadKind,
                                tickEvent.ShieldAmount,
                                tickEvent.ShieldMax,
                                tickEvent.ShieldAbsorbed);

                            if (tickEvent.HasElementStateSnapshot)
                            {
                                targetSlot.ApplyReplayElementState(tickEvent.TargetAttachedElement, tickEvent.TargetIsFrozen);
                                targetSlot.ApplyReplayStatusState(tickEvent.TargetIsFocused, tickEvent.TargetIsShackled, tickEvent.TargetIsStealthed, tickEvent.TargetIsBurning);
                            }

                            if (!fullyAbsorbed && tickEvent.ShieldAbsorbed > 0)
                            {
                                targetSlot.PlayCategorizedFloatingText($"护盾 -{tickEvent.ShieldAbsorbed}", FloatingFeedbackKind.ShieldAbsorb);
                            }

                            if (tickEvent.ShieldAbsorbed > 0 && tickEvent.ShieldAmount <= 0)
                            {
                                anyShieldBreak = true;
                            }
                            else
                            {
                                anyOverloadHit = true;
                            }
                        }

                        SfxController overloadSfx = EnsureSfxController();
                        if (overloadSfx != null)
                        {
                            if (anyShieldBreak)
                            {
                                overloadSfx.Play(SfxId.ShieldBreak);
                            }
                            else if (anyOverloadHit)
                            {
                                overloadSfx.Play(SfxId.HitNormal, 0.75f);
                            }
                        }

                        for (int s = 0; s < overloadBatch.SideEffectIndices.Count; s++)
                        {
                            ApplyBatchedSideEffectEvent(
                                events[overloadBatch.SideEffectIndices[s]],
                                stageIndex,
                                alivePlayerQueue,
                                aliveEnemyQueue,
                                unitSpeedByKey,
                                ref playerSpeedSum,
                                ref enemySpeedSum);
                        }

                        yield return WaitForPlaybackOrSkip(actionHighlightDuration * 0.6f);
                        i = overloadBatch.EndIndex;
                        break;
                    }

                    case CombatEventKind.UnitDefeated:
                    {
                        ApplyUnitDefeatedReplayEvent(
                            e,
                            stageIndex,
                            alivePlayerQueue,
                            aliveEnemyQueue,
                            unitSpeedByKey,
                            ref playerSpeedSum,
                            ref enemySpeedSum);
                        break;
                    }
                }
            }

            // 同步所有单位最终状态并彻底复位全部战斗表现反馈（兼容跳过按钮）
            SyncAllSlotsToFinalState();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            if (_skipRequested)
            {
                sfxController?.ClearAll();
            }
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.SetBattleReplayMode(false);
            mainBattleView.SetCombatHudVisible(false);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);

            _playbackRoutine = null;
            _isBattlePlaying = false;
            _skipRequested = false;

            HandleBattlePlaybackFinished(result);
        }

        /// <summary>T59 战斗回放同步批处理切片（供群攻多箭头同步命中与扩散/连锁特效同帧播完使用）。</summary>
        public readonly struct BattleReplayBatch
        {
            public readonly int StartIndex;
            public readonly int EndIndex;
            public readonly IReadOnlyList<int> PrimaryAttackIndices;
            public readonly IReadOnlyList<int> SecondaryAttackIndices;
            public readonly IReadOnlyList<int> SideEffectIndices;
            public readonly IReadOnlyList<int> OverloadTickIndices;

            public bool IsPrimaryAoeBatch => PrimaryAttackIndices != null && PrimaryAttackIndices.Count > 1;
            public bool IsSecondarySpreadBatch => (PrimaryAttackIndices == null || PrimaryAttackIndices.Count == 0)
                && SecondaryAttackIndices != null && SecondaryAttackIndices.Count > 0;
            public bool IsOverloadTickBatch => OverloadTickIndices != null && OverloadTickIndices.Count > 1;

            public BattleReplayBatch(
                int startIndex,
                int endIndex,
                IReadOnlyList<int> primaryAttackIndices,
                IReadOnlyList<int> secondaryAttackIndices,
                IReadOnlyList<int> sideEffectIndices,
                IReadOnlyList<int> overloadTickIndices)
            {
                StartIndex = startIndex;
                EndIndex = endIndex;
                PrimaryAttackIndices = primaryAttackIndices ?? Array.Empty<int>();
                SecondaryAttackIndices = secondaryAttackIndices ?? Array.Empty<int>();
                SideEffectIndices = sideEffectIndices ?? Array.Empty<int>();
                OverloadTickIndices = overloadTickIndices ?? Array.Empty<int>();
            }
        }

        private struct BatchImpactAggregate
        {
            public bool AnyNonDodgeHit;
            public bool AnyCrit;
            public bool AnyPierce;
            public bool AnyBlock;
            public bool AnyShieldBreak;
            public bool AnyPrimaryReaction;
            public bool AnyFreqGain;
            public float MaxShakeAmplitude;
            public float MaxShakeDuration;
        }

        /// <summary>
        /// 从战报事件流中提取以 <paramref name="startIndex"/> 开头的同批次同步事件组：
        /// 1) 同一 ActionBatchId 的群攻主目标打击及连带扩散/阵亡/Buff；
        /// 2) 无 ActionBatchId 时兼容聚合同一出手的多目标群攻或连续副目标反应扩散；
        /// 3) 同回合连续 Boss 过载跳伤。
        /// </summary>
        public static BattleReplayBatch CollectReplayBatch(IReadOnlyList<BattleCombatEvent> events, int startIndex)
        {
            if (events == null || startIndex < 0 || startIndex >= events.Count)
            {
                return new BattleReplayBatch(startIndex, startIndex, null, null, null, null);
            }

            BattleCombatEvent first = events[startIndex];
            if (first == null)
            {
                return new BattleReplayBatch(startIndex, startIndex, null, null, null, null);
            }

            if (first.EventKind == CombatEventKind.Attack || first.EventKind == CombatEventKind.ZeroDamage)
            {
                var primary = new List<int>(4);
                var secondary = new List<int>(4);
                var sideEffects = new List<int>(4);
                int endIndex = startIndex;

                if (first.ActionBatchId > 0)
                {
                    int batchId = first.ActionBatchId;
                    for (int j = startIndex; j < events.Count; j++)
                    {
                        BattleCombatEvent ev = events[j];
                        if (ev == null || ev.ActionBatchId != batchId)
                        {
                            break;
                        }

                        endIndex = j;
                        if (ev.EventKind == CombatEventKind.Attack || ev.EventKind == CombatEventKind.ZeroDamage)
                        {
                            if (ev.IsReactionSecondary)
                            {
                                secondary.Add(j);
                            }
                            else
                            {
                                primary.Add(j);
                            }
                        }
                        else
                        {
                            sideEffects.Add(j);
                        }
                    }

                    return new BattleReplayBatch(startIndex, endIndex, primary, secondary, sideEffects, null);
                }

                if (!first.IsReactionSecondary)
                {
                    primary.Add(startIndex);
                    if (!HasEventTag(first, "连击") && !IsAssistOrFollowUpEvent(first))
                    {
                        var seenTargets = new HashSet<(TeamSide, int)> { (first.TargetSide, first.TargetSlot) };
                        for (int j = startIndex + 1; j < events.Count; j++)
                        {
                            BattleCombatEvent ev = events[j];
                            if (ev == null
                                || (ev.EventKind != CombatEventKind.Attack && ev.EventKind != CombatEventKind.ZeroDamage)
                                || ev.IsReactionSecondary
                                || ev.RoundIndex != first.RoundIndex
                                || ev.TurnIndex != first.TurnIndex
                                || ev.AttackerSide != first.AttackerSide
                                || ev.AttackerSlot != first.AttackerSlot
                                || ev.IsUltimate != first.IsUltimate
                                || HasEventTag(ev, "连击")
                                || IsAssistOrFollowUpEvent(ev)
                                || !seenTargets.Add((ev.TargetSide, ev.TargetSlot)))
                            {
                                break;
                            }

                            primary.Add(j);
                            endIndex = j;
                        }
                    }

                    return new BattleReplayBatch(startIndex, endIndex, primary, secondary, sideEffects, null);
                }

                secondary.Add(startIndex);
                for (int j = startIndex + 1; j < events.Count; j++)
                {
                    BattleCombatEvent ev = events[j];
                    if (ev == null || ev.RoundIndex != first.RoundIndex || ev.TurnIndex != first.TurnIndex)
                    {
                        break;
                    }

                    if ((ev.EventKind == CombatEventKind.Attack || ev.EventKind == CombatEventKind.ZeroDamage)
                        && ev.IsReactionSecondary)
                    {
                        secondary.Add(j);
                        endIndex = j;
                        continue;
                    }

                    if (ev.IsReactionSecondary
                        && (ev.EventKind == CombatEventKind.UnitDefeated
                            || ev.EventKind == CombatEventKind.BuffTriggered
                            || ev.EventKind == CombatEventKind.Heal))
                    {
                        sideEffects.Add(j);
                        endIndex = j;
                        continue;
                    }

                    break;
                }

                return new BattleReplayBatch(startIndex, endIndex, primary, secondary, sideEffects, null);
            }

            if (first.EventKind == CombatEventKind.OverloadTick)
            {
                var ticks = new List<int>(4) { startIndex };
                var sideEffects = new List<int>(2);
                int endIndex = startIndex;

                for (int j = startIndex + 1; j < events.Count; j++)
                {
                    BattleCombatEvent ev = events[j];
                    if (ev == null
                        || ev.RoundIndex != first.RoundIndex
                        || ev.TurnIndex != first.TurnIndex)
                    {
                        break;
                    }

                    if (ev.EventKind == CombatEventKind.OverloadTick && ev.OverloadStacks == first.OverloadStacks)
                    {
                        ticks.Add(j);
                        endIndex = j;
                        continue;
                    }

                    if (ev.EventKind == CombatEventKind.UnitDefeated)
                    {
                        sideEffects.Add(j);
                        endIndex = j;
                        continue;
                    }

                    break;
                }

                return new BattleReplayBatch(startIndex, endIndex, null, null, sideEffects, ticks);
            }

            return new BattleReplayBatch(startIndex, startIndex, null, null, null, null);
        }

        private void ApplySingleAttackImpactFeedback(
            BattleCombatEvent e,
            UnitSlotView actorSlot,
            bool isReactionSecondaryHit,
            ref BatchImpactAggregate agg)
        {
            if (e == null || mainBattleView == null)
            {
                return;
            }

            UnitSlotView targetSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
            if (targetSlot == null)
            {
                return;
            }

            if (e.MaxHp > 0 && targetSlot.DisplayMaxHp != e.MaxHp)
            {
                targetSlot.ApplyReplaySnapshot(
                    targetSlot.DisplayHp,
                    e.MaxHp,
                    targetSlot.DisplayAlive,
                    targetSlot.DisplayShield,
                    targetSlot.DisplayMaxShield);
            }

            bool isBossPhaseDodge = e.EventKind == CombatEventKind.ZeroDamage
                && (_bossPhaseController == null || _bossPhaseController.TransitionMode == BossPhaseTransitionMode.HpRatio)
                && _displayedBossPhase == BossPhase.Phase2
                && e.TargetSide == TeamSide.Enemy
                && _currentBoss != null
                && e.TargetSlot == _currentBoss.SlotIndex
                && e.RoundIndex % 2 == 0;

            ResolveAttackFloatingFeedback(
                e,
                isBossPhaseDodge,
                out string primaryLabel,
                out FloatingFeedbackKind primaryKind,
                out string secondaryShieldLabel);

            bool isHeavyImpact = !isBossPhaseDodge
                && !isReactionSecondaryHit
                && (e.FinalAmount > 0 || e.ShieldAbsorbed > 0)
                && (e.IsCrit || e.IsPierced || e.IsUltimate);

            targetSlot.PlayHitFeedback(
                e.FinalAmount,
                e.RemainingHp,
                e.RemainingHp <= 0,
                primaryLabel,
                primaryKind,
                e.ShieldAmount,
                e.ShieldMax,
                e.ShieldAbsorbed,
                isHeavyImpact);

            if (e.HasElementStateSnapshot)
            {
                targetSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                targetSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
            }

            if (HasEventTag(e, "集中转移") && actorSlot != null)
            {
                Transform statusHost = mainBattleView != null ? mainBattleView.transform : transform;
                EnsureStatusEffectVfx()?.PlayFocusRedirectBeam(
                    actorSlot,
                    targetSlot,
                    statusHost,
                    () => BattleSpeedMultiplier,
                    () => _skipRequested);
            }

            if (!string.IsNullOrEmpty(secondaryShieldLabel))
            {
                targetSlot.PlayCategorizedFloatingText(secondaryShieldLabel, FloatingFeedbackKind.ShieldAbsorb);
            }

            if (e.ReactionType != ElementReactionType.None)
            {
                ElementReactionVfx reactionVfx = EnsureElementReactionVfx();
                Transform reactionHost = mainBattleView != null ? mainBattleView.transform : transform;

                if (isReactionSecondaryHit)
                {
                    reactionVfx?.PlaySecondaryRipple(
                        targetSlot,
                        e.ReactionType,
                        reactionHost,
                        () => BattleSpeedMultiplier,
                        () => _skipRequested);
                }
                else
                {
                    targetSlot.PlayCategorizedFloatingText(
                        ElementReactionTypeUtility.FormatDisplayName(e.ReactionType),
                        FloatingFeedbackKind.BuffTag);

                    reactionVfx?.PlayReaction(
                        targetSlot,
                        e.ReactionType,
                        reactionHost,
                        () => BattleSpeedMultiplier,
                        () => _skipRequested);

                    ReactionVfxSpec reactionSpec = ElementReactionVfx.GetStyleSpec(e.ReactionType);
                    if (reactionSpec.HasBoardShake && !isHeavyImpact && reactionSpec.BoardShakeAmplitude > agg.MaxShakeAmplitude)
                    {
                        agg.MaxShakeAmplitude = reactionSpec.BoardShakeAmplitude;
                        agg.MaxShakeDuration = reactionSpec.BoardShakeDuration;
                    }
                }
            }

            if (!isBossPhaseDodge)
            {
                agg.AnyNonDodgeHit = true;
                agg.AnyCrit |= e.IsCrit;
                agg.AnyPierce |= e.IsPierced;
                agg.AnyBlock |= e.IsBlocked;
            }

            if (e.ShieldAbsorbed > 0 && e.ShieldAmount <= 0)
            {
                agg.AnyShieldBreak = true;
            }

            if (!e.IsReactionSecondary && e.ReactionType != ElementReactionType.None)
            {
                agg.AnyPrimaryReaction = true;
            }

            if (HasFreqGainTag(e))
            {
                agg.AnyFreqGain = true;
            }

            if (isHeavyImpact)
            {
                float shakeAmp = e.IsUltimate ? 9f : (e.IsCrit ? 8f : 7f);
                float shakeDur = e.IsUltimate ? 0.20f : 0.17f;
                if (shakeAmp > agg.MaxShakeAmplitude)
                {
                    agg.MaxShakeAmplitude = shakeAmp;
                    agg.MaxShakeDuration = shakeDur;
                }
            }
        }

        private void FlushBatchImpactAudioAndShake(BatchImpactAggregate agg, bool isSecondaryBatch)
        {
            SfxController sfx = EnsureSfxController();
            if (sfx != null)
            {
                if (agg.AnyNonDodgeHit)
                {
                    sfx.PlayHitSfx(agg.AnyCrit, agg.AnyPierce, agg.AnyBlock);
                }

                if (agg.AnyShieldBreak)
                {
                    sfx.Play(SfxId.ShieldBreak);
                }

                if (!isSecondaryBatch && agg.AnyPrimaryReaction)
                {
                    sfx.Play(SfxId.ElementReaction);
                }

                if (agg.AnyFreqGain)
                {
                    sfx.Play(SfxId.FreqGain, 0.85f);
                }
            }

            if (agg.MaxShakeAmplitude > 0f && mainBattleView != null)
            {
                mainBattleView.PlayBoardShake(agg.MaxShakeAmplitude, agg.MaxShakeDuration);
            }
        }

        private void ApplyBatchedSideEffectEvent(
            BattleCombatEvent ev,
            int stageIndex,
            List<CombatTurnQueueView.QueueUnitEntry> alivePlayerQueue,
            List<CombatTurnQueueView.QueueUnitEntry> aliveEnemyQueue,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            ref int playerSpeedSum,
            ref int enemySpeedSum)
        {
            if (ev == null)
            {
                return;
            }

            switch (ev.EventKind)
            {
                case CombatEventKind.BuffTriggered:
                    ApplyBuffTriggeredReplayEvent(ev);
                    break;

                case CombatEventKind.Heal:
                {
                    UnitSlotView healSlot = mainBattleView.GetMainSlotView(ev.TargetSide, ev.TargetSlot);
                    if (healSlot != null)
                    {
                        string tag = ev.TriggerTags.Count > 0 ? ev.TriggerTags[0] : "续航";
                        healSlot.PlayHealFeedback(ev.FinalAmount, ev.RemainingHp, tag, ev.ShieldAmount, ev.ShieldMax);
                        if (ev.HasElementStateSnapshot)
                        {
                            healSlot.ApplyReplayElementState(ev.TargetAttachedElement, ev.TargetIsFrozen);
                            healSlot.ApplyReplayStatusState(ev.TargetIsFocused, ev.TargetIsShackled, ev.TargetIsStealthed, ev.TargetIsBurning);
                        }
                    }

                    break;
                }

                case CombatEventKind.UnitDefeated:
                    ApplyUnitDefeatedReplayEvent(
                        ev,
                        stageIndex,
                        alivePlayerQueue,
                        aliveEnemyQueue,
                        unitSpeedByKey,
                        ref playerSpeedSum,
                        ref enemySpeedSum);
                    break;
            }
        }

        private void ApplyBuffTriggeredReplayEvent(BattleCombatEvent e)
        {
            if (e == null || mainBattleView == null)
            {
                return;
            }

            UnitSlotView slot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
            if (slot != null)
            {
                if (e.MaxHp > 0 || e.ShieldAmount > 0 || e.ShieldAbsorbed > 0)
                {
                    int maxHp = e.MaxHp > 0 ? e.MaxHp : slot.DisplayMaxHp;
                    int hp = e.MaxHp > 0 ? e.RemainingHp : slot.DisplayHp;
                    bool alive = e.MaxHp > 0 ? e.RemainingHp > 0 : slot.DisplayAlive;
                    slot.ApplyReplaySnapshot(hp, maxHp, alive, e.ShieldAmount, e.ShieldMax);
                }

                if (e.HasElementStateSnapshot)
                {
                    slot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                    slot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                }

                PlayStatusBuffTriggeredVfx(e, slot);

                if (!string.IsNullOrEmpty(e.DetailText))
                {
                    slot.PlayCategorizedFloatingText(e.DetailText, FloatingFeedbackKind.BuffTag);
                }
            }

            SfxId? buffSfx = ResolveBuffTriggeredSfx(e);
            if (buffSfx.HasValue)
            {
                EnsureSfxController()?.Play(buffSfx.Value);
            }
        }

        private void ApplyUnitDefeatedReplayEvent(
            BattleCombatEvent e,
            int stageIndex,
            List<CombatTurnQueueView.QueueUnitEntry> alivePlayerQueue,
            List<CombatTurnQueueView.QueueUnitEntry> aliveEnemyQueue,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            ref int playerSpeedSum,
            ref int enemySpeedSum)
        {
            if (e == null || mainBattleView == null)
            {
                return;
            }

            EnsureSfxController()?.Play(SfxId.UnitDefeat);

            UnitSlotView defeatedSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
            if (defeatedSlot != null)
            {
                int maxHp = e.MaxHp > 0 ? e.MaxHp : defeatedSlot.DisplayMaxHp;
                defeatedSlot.ApplyReplaySnapshot(0, maxHp, false, 0, 0);
                if (e.HasElementStateSnapshot)
                {
                    defeatedSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                    defeatedSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                }
            }

            RemoveFromQueue(e.TargetSide == TeamSide.Player ? alivePlayerQueue : aliveEnemyQueue, e.TargetSlot);
            if (e.TargetSide == TeamSide.Enemy)
            {
                _displayedAliveEnemyCount = aliveEnemyQueue.Count;
                mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                    stageIndex,
                    _displayedBossPhase,
                    _displayedBossDeathReviveStacks,
                    _displayedAliveEnemyCount,
                    _lastEffectiveCombatRoomRules));
            }

            if (unitSpeedByKey.TryGetValue((e.TargetSide, e.TargetSlot), out int lostSpeed))
            {
                unitSpeedByKey.Remove((e.TargetSide, e.TargetSlot));
                if (e.TargetSide == TeamSide.Player)
                {
                    playerSpeedSum = Mathf.Max(0, playerSpeedSum - lostSpeed);
                }
                else
                {
                    enemySpeedSum = Mathf.Max(0, enemySpeedSum - lostSpeed);
                }

                mainBattleView.UpdateSpeedAndFirstMover(playerSpeedSum, enemySpeedSum);
            }

            mainBattleView.UpdateCombatTurnQueue(
                e.RoundIndex,
                e.FirstMover,
                alivePlayerQueue,
                aliveEnemyQueue);
        }

        private void SyncAllSlotsToFinalState()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase u = _playerUnits[i];
                UnitSlotView slot = mainBattleView.GetMainSlotView(TeamSide.Player, u.SlotIndex);
                slot?.SyncFromBoundUnit();
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase u = _enemyUnits[i];
                UnitSlotView slot = mainBattleView.GetMainSlotView(TeamSide.Enemy, u.SlotIndex);
                slot?.SyncFromBoundUnit();
            }
        }

        private void HandleBattlePlaybackFinished(BattleResult result)
        {
            mainBattleView.SetBattleToast(string.Empty);

            if (result != null && result.Outcome == BattleOutcome.PlayerWin)
            {
                TryPlayCombatHookDialogue(
                    DialogueHookTiming.OnPostBattle,
                    () => PresentBattlePlaybackResult(result));
                return;
            }

            PresentBattlePlaybackResult(result);
        }

        private void PresentBattlePlaybackResult(BattleResult result)
        {
            if (_isStepChoiceMode)
            {
                if (result.Outcome == BattleOutcome.PlayerWin)
                {
                    if (_activeMapBattleContext != null && _activeMapBattleContext.IsBoss)
                    {
                        RelicDefinition bossRelic = ResolveAndGrantBossVictoryReward();
                        string relicLine = bossRelic != null
                            ? $"\n获得 Boss 遗物：{bossRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossRelic.Rarity)}（已持有 {OwnedRelics.Count} 件）"
                            : $"\n已持有遗物：{OwnedRelics.Count} 件";

                        _runStepController?.CompleteCurrentNode();
                        _activeMapNode = null;
                        _activeMapBattleContext = null;
                        _pendingNextStageAfterResultModal = false;
                        mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                        mainBattleView.SetPrimaryButtonsInteractable(false, false);
                        SwitchActivePage(SessionPageType.Result);
                        PlayResultStinger(true);
                        mainBattleView.ShowResultModal(
                            true,
                            $"已击破【九重齿轮主脑】并完成全部 {_runStepController?.TotalLayers ?? NextNodeChoiceConfig.DefaultTotalLayers} 层星阵闯关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}{relicLine}",
                            "重新开始");
                        return;
                    }

                    _pendingNextStageAfterResultModal = true;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    string stepTypeLabel = _activeMapNode != null
                        ? IndependentPageUiHelper.FormatNodeDisplayName(_activeMapNode.NodeType)
                        : "普通战斗";
                    int layerNum = _activeMapNode != null ? _activeMapNode.LayerIndex + 1 : 1;
                    int totalLayers = _runStepController != null ? _runStepController.TotalLayers : NextNodeChoiceConfig.DefaultTotalLayers;
                    SwitchActivePage(SessionPageType.Result);
                    PlayResultStinger(true);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已通过第 {layerNum} / {totalLayers} 层（{stepTypeLabel}）。\n点击“下一关”前往独立奖励页领取强化。",
                        "下一关");
                    return;
                }

                _pendingNextStageAfterResultModal = false;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                SwitchActivePage(SessionPageType.Result);
                PlayResultStinger(false);
                mainBattleView.ShowResultModal(
                    false,
                    $"在节点 {_activeMapNode?.NodeId ?? string.Empty} 战败。\n点击“重新开始”再次挑战，或返回主界面。",
                    "重新开始");
                return;
            }

            if (_isNodeMapMode)
            {
                if (result.Outcome == BattleOutcome.PlayerWin)
                {
                    if (_activeMapBattleContext != null && _activeMapBattleContext.IsBoss)
                    {
                        RelicDefinition bossRelic = ResolveAndGrantBossVictoryReward();
                        string relicLine = bossRelic != null
                            ? $"\n获得 Boss 遗物：{bossRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossRelic.Rarity)}（已持有 {OwnedRelics.Count} 件）"
                            : $"\n已持有遗物：{OwnedRelics.Count} 件";

                        _runMapController?.CompleteCurrentNode();
                        _activeMapNode = null;
                        _activeMapBattleContext = null;
                        _pendingNextStageAfterResultModal = false;
                        mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                        mainBattleView.SetPrimaryButtonsInteractable(false, false);
                        PlayResultStinger(true);
                        mainBattleView.ShowResultModal(
                            true,
                            $"已击破【九重齿轮主脑】并完成本次航图闯关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}{relicLine}",
                            "重新开始");
                        return;
                    }

                    _pendingNextStageAfterResultModal = true;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    string nodeTypeLabel = _activeMapNode != null
                        ? NodeMapPageView.FormatNodeTypeLabel(_activeMapNode.NodeType)
                        : "战斗";
                    PlayResultStinger(true);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已通过节点 {_activeMapNode?.NodeId ?? string.Empty}（{nodeTypeLabel}）。\n点击“下一关”领取节点奖励并返回航图。",
                        "下一关");
                    return;
                }

                _pendingNextStageAfterResultModal = false;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                PlayResultStinger(false);
                mainBattleView.ShowResultModal(
                    false,
                    $"在节点 {_activeMapNode?.NodeId ?? string.Empty} 战败。\n点击“重新开始”再次挑战，或返回主界面。",
                    "重新开始");
                return;
            }

            int stageIndex = _stageManager.CurrentStageIndex;

            if (result.Outcome == BattleOutcome.PlayerWin && stageIndex < _config.TotalStages)
            {
                _pendingNextStageAfterResultModal = true;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                PlayResultStinger(true);
                mainBattleView.ShowResultModal(
                    true,
                    $"已通过第 {stageIndex} 关。\n点击“下一关”选择 1 项永久 Buff。",
                    "下一关");
                return;
            }

            _stageManager.AdvanceAfterBattle(result.Outcome);
        }

        private void PrepareMapCombatEncounter(MapBattleLaunchContext context)
        {
            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _selectedRosterUnitId = null;
            _displayedOverloadStacks = 0;

            _playerFormationStorage.UnlockFormation();

            RebuildPlayerUnitsFromFormation();
            BuildEnemyUnitsForEncounter(context.EncounterStageIndex, context.IsElite);
            _displayedBossPhase = _bossPhaseController != null ? (BossPhase?)_bossPhaseController.CurrentPhase : null;
            _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
            _displayedAliveEnemyCount = CountAliveUnits(_enemyUnits);

            if (mainBattleView == null)
            {
                TryPlayCombatHookDialogue(DialogueHookTiming.OnEncounter);
                return;
            }

            mainBattleView.SetBattleReplayMode(false);
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.SetCombatHudVisible(false);
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                context.EncounterStageIndex,
                _displayedBossPhase,
                _displayedBossDeathReviveStacks,
                _displayedAliveEnemyCount,
                ResolveEffectiveCombatRoomRules(context.EncounterStageIndex)));
            mainBattleView.UpdateHeaderStatus(context.EncounterStageIndex, 0, _displayedBossPhase);
            mainBattleView.SetBattleToast(_playerUnits.Count > 0
                ? $"> 节点 {context.NodeId}（{NodeMapPageView.FormatNodeTypeLabel(context.NodeType)}，Seed: {context.BattleSeed}）备战中"
                : $"> 节点 {context.NodeId}（{NodeMapPageView.FormatNodeTypeLabel(context.NodeType)}）备战中：{EmptyFormationPromptText}");
            RefreshPrimaryButtonsState();
            TryPlayCombatHookDialogue(DialogueHookTiming.OnEncounter);
        }

        private void CompleteActiveCombatNodeAndReturnToMap()
        {
            CompleteActiveCombatRoomIfPending(victory: true);
            ClearActiveRoomState();
            _runMapController?.CompleteCurrentNode();
            _activeMapNode = null;
            _activeMapBattleContext = null;

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearAllActingHighlights();
            SetMainPageRootVisibleForMap(false);

            if (nodeMapPageView != null && _runMapController != null)
            {
                nodeMapPageView.RenderMap(_runMapController);
                nodeMapPageView.SetVisible(true);
            }
        }

        private void BuildEnemyUnitsForEncounter(int stageIndex, bool isElite)
        {
            if (!isElite || stageIndex >= 3)
            {
                BuildEnemyUnitsForStage(stageIndex);
                return;
            }

            CleanupUnitList(_enemyUnits);
            _currentBoss = null;
            _bossPhaseController = null;

            // 精英节点基于第 2 关敌军编组进行小幅精英数值强化（保持角色档案 ID 完整映射）
            _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S2_重甲卫士A", 200, 24, 16, 9));
            _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, _random, "S2_重甲卫士B", 200, 24, 16, 9));
            _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 5, _random, "S2_裂隙炮手", 132, 37, 9, 14));
            _enemyUnits.Add(new CharacterBase(RoleType.Speedster, TeamSide.Enemy, 8, _random, "S2_脉冲斥候", 115, 28, 8, 21));
        }

        private int GetCurrentEncounterStageIndex()
        {
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapBattleContext != null)
            {
                return _activeMapBattleContext.EncounterStageIndex;
            }

            return _stageManager != null && _stageManager.CurrentStageIndex > 0
                ? _stageManager.CurrentStageIndex
                : 1;
        }

        private void RebuildPlayerUnitsFromFormation()
        {
            CleanupUnitList(_playerUnits);

            IReadOnlyDictionary<int, string> snapshot = _playerFormation.GetDeployedSnapshot();
            Dictionary<string, UnitTemplate> rosterMap = BuildRosterLookup();

            foreach (KeyValuePair<int, string> entry in snapshot)
            {
                if (!rosterMap.TryGetValue(entry.Value, out UnitTemplate template))
                {
                    continue;
                }

                StatBonus buffBonus = _buffSystem.ComputeUnitBonus(entry.Key, snapshot, _config.Rows);
                StatBonus relicBonus = _relicInventory != null ? _relicInventory.ComputeTotalStatBonus() : default;
                int maxHp = Math.Max(
                    1,
                    (int)Math.Round(template.MaxHp * (1.0 + buffBonus.MaxHpPercent + relicBonus.MaxHpPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.MaxHpFlat
                        + relicBonus.MaxHpFlat);
                int attack = Math.Max(
                    0,
                    (int)Math.Round(template.Attack * (1.0 + buffBonus.AttackPercent + relicBonus.AttackPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.AttackFlat
                        + relicBonus.AttackFlat);
                int defense = Math.Max(0, template.Defense + buffBonus.DefenseFlat + relicBonus.DefenseFlat);
                int speed = Math.Max(
                    0,
                    (int)Math.Round(template.Speed * (1.0 + buffBonus.SpeedPercent + relicBonus.SpeedPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.SpeedFlat
                        + relicBonus.SpeedFlat);

                ICharacterBase unit = CharacterBase.FromTemplate(
                    template: template,
                    teamSide: TeamSide.Player,
                    slotIndex: entry.Key,
                    randomSource: _random,
                    maxHpOverride: maxHp,
                    attackOverride: attack,
                    defenseOverride: defense,
                    speedOverride: speed);

                _playerUnits.Add(unit);
            }
        }

        private BossPhaseConfigDto ResolveBossPhaseConfig(string profileId, out string diagnosticWarning)
        {
            diagnosticWarning = null;
            if (string.IsNullOrWhiteSpace(profileId))
            {
                return null;
            }

            string trimmedId = profileId.Trim();
            BossPhaseProfileCatalog catalog = _bossPhaseCatalog ?? BossPhaseProfileCatalog.Default;
            if (catalog != null && catalog.TryGetById(trimmedId, out BossPhaseProfileDefinition profile))
            {
                return profile.PhaseConfig;
            }

            diagnosticWarning = $"[BossPhaseProfile] ProfileId '{trimmedId}' not found in BossPhaseProfileCatalog; falling back to default BossPhaseController thresholds.";
            return null;
        }

        private void BuildEnemyUnitsForStage(int stageIndex)
        {
            CleanupUnitList(_enemyUnits);
            _currentBoss = null;
            _bossPhaseController = null;
            _lastAppliedBossPhaseProfileId = null;
            _lastAppliedBossPhaseConfig = null;

            switch (stageIndex)
            {
                case 1:
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S1_铁盾哨兵", 145, 20, 12, 8));
                    _enemyUnits.Add(new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 2, _random, "S1_齿轮步兵", 120, 22, 10, 10));
                    _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 4, _random, "S1_星火射手", 95, 28, 6, 12));
                    break;

                case 2:
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S2_重甲卫士A", 175, 22, 15, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, _random, "S2_重甲卫士B", 175, 22, 15, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 5, _random, "S2_裂隙炮手", 115, 34, 8, 13));
                    _enemyUnits.Add(new CharacterBase(RoleType.Speedster, TeamSide.Enemy, 8, _random, "S2_脉冲斥候", 100, 25, 7, 20));
                    break;

                default:
                    // T40: 同步 T39 第 3 关 Boss 阵容（0-based 0/1/2/4 对应 1-based 槽位 1/2/3/5）：三只齿轮小怪 + 九重齿轮主脑
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S3_破碎的齿轮", 165, 20, 11, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, _random, "S3_生锈的齿轮", 170, 19, 12, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 3, _random, "S3_完整的齿轮", 155, 22, 10, 11));
                    _currentBoss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, _random, BossUnitId, 600, 34, 12, 15);
                    _enemyUnits.Add(_currentBoss);
                    string profileId = ActiveBossPhaseProfileId;
                    if (string.IsNullOrWhiteSpace(profileId))
                    {
                        RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                        profileId = defaultBossRoom?.CombatPayload?.BossPhaseProfileId
                            ?? BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId;
                    }
                    BossPhaseConfigDto phaseConfig = ResolveBossPhaseConfig(profileId, out string bossWarning);
                    _lastAppliedBossPhaseProfileId = !string.IsNullOrWhiteSpace(profileId) ? profileId.Trim() : null;
                    _lastAppliedBossPhaseConfig = phaseConfig;
                    if (!string.IsNullOrEmpty(bossWarning))
                    {
                        _lastRoomRuleDiagnostics.Add(bossWarning);
                        Debug.LogWarning(bossWarning);
                    }
                    _bossPhaseController = new BossPhaseController(_currentBoss, phaseConfig);
                    break;
            }
        }

        private void DeployInitialStarterFormation()
        {
            // T18.1：新局 / 第 1 关开局保持空阵型，不再自动 TryDeploy 任何角色；
            // 随机抽取（含前排候选保底）的开局备战池完整保留在 _draftService 中，
            // 玩家通过点击“布阵”手动上阵至少 1 名角色后解锁“开始战斗”，后续关卡自动沿用阵型。
        }

        private Dictionary<(TeamSide, int), int> CaptureInitialUnitSpeeds()
        {
            var map = new Dictionary<(TeamSide, int), int>(_playerUnits.Count + _enemyUnits.Count);
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase u = _playerUnits[i];
                if (u != null && u.IsAlive)
                {
                    map[(TeamSide.Player, u.SlotIndex)] = u.Speed;
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase u = _enemyUnits[i];
                if (u != null && u.IsAlive)
                {
                    map[(TeamSide.Enemy, u.SlotIndex)] = u.Speed;
                }
            }

            return map;
        }

        private static List<CombatTurnQueueView.QueueUnitEntry> BuildQueueEntries(List<ICharacterBase> units)
        {
            var alive = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsAlive)
                {
                    alive.Add(units[i]);
                }
            }

            alive.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            var entries = new List<CombatTurnQueueView.QueueUnitEntry>(alive.Count);
            for (int i = 0; i < alive.Count; i++)
            {
                entries.Add(new CombatTurnQueueView.QueueUnitEntry(alive[i].SlotIndex, FormatUnitTitle(alive[i])));
            }

            return entries;
        }

        private static void RemoveFromQueue(List<CombatTurnQueueView.QueueUnitEntry> queue, int slotIndex)
        {
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (queue[i].SlotIndex == slotIndex)
                {
                    queue.RemoveAt(i);
                }
            }
        }

        private int FindDeployedSlot(string unitId)
        {
            IReadOnlyDictionary<int, string> snapshot = _playerFormation.GetDeployedSnapshot();
            foreach (KeyValuePair<int, string> entry in snapshot)
            {
                if (StringComparer.Ordinal.Equals(entry.Value, unitId))
                {
                    return entry.Key;
                }
            }

            return 0;
        }

        /// <summary>
        /// 按攻击战报事件解析主飘字文案、分类着色与可选副飘字（护盾部分吸收时独立错位弹出）。
        /// 统一使用纯中文与 ASCII 符号，严禁引入字体未收录特殊符号。
        /// </summary>
        public static void ResolveAttackFloatingFeedback(
            BattleCombatEvent e,
            bool isBossPhaseDodge,
            out string primaryLabel,
            out FloatingFeedbackKind primaryKind,
            out string secondaryShieldLabel)
        {
            secondaryShieldLabel = null;

            if (e == null)
            {
                primaryLabel = string.Empty;
                primaryKind = FloatingFeedbackKind.NormalDamage;
                return;
            }

            if (isBossPhaseDodge)
            {
                primaryLabel = "相位偏移";
                primaryKind = FloatingFeedbackKind.ZeroDamage;
                return;
            }

            if (e.FinalAmount <= 0)
            {
                if (e.ShieldAbsorbed > 0)
                {
                    primaryLabel = $"护盾吸收 -{e.ShieldAbsorbed}";
                    primaryKind = FloatingFeedbackKind.ShieldAbsorb;
                    return;
                }

                if (e.IsBlocked)
                {
                    primaryLabel = "格挡 -0";
                    primaryKind = FloatingFeedbackKind.BlockDamage;
                    return;
                }

                primaryLabel = "0 格挡";
                primaryKind = FloatingFeedbackKind.ZeroDamage;
                return;
            }

            if (e.ShieldAbsorbed > 0)
            {
                secondaryShieldLabel = $"护盾 -{e.ShieldAbsorbed}";
            }

            if (e.IsCrit)
            {
                primaryKind = FloatingFeedbackKind.CritDamage;
                if (e.IsUltimate)
                {
                    primaryLabel = $"大招暴击 -{e.FinalAmount}";
                }
                else if (e.IsPierced)
                {
                    primaryLabel = $"暴击破击 -{e.FinalAmount}";
                }
                else
                {
                    primaryLabel = $"暴击 -{e.FinalAmount}";
                }

                return;
            }

            if (e.IsPierced)
            {
                primaryKind = FloatingFeedbackKind.PierceDamage;
                primaryLabel = e.IsUltimate
                    ? $"大招破击 -{e.FinalAmount}"
                    : $"破击 -{e.FinalAmount}";
                return;
            }

            if (e.IsBlocked)
            {
                primaryKind = FloatingFeedbackKind.BlockDamage;
                primaryLabel = $"格挡 -{e.FinalAmount}";
                return;
            }

            primaryKind = FloatingFeedbackKind.NormalDamage;
            if (e.IsReactionSecondary && e.ReactionType != ElementReactionType.None)
            {
                string reactionLabel = (!string.IsNullOrWhiteSpace(e.DetailText)
                    && e.DetailText.StartsWith("寄生", StringComparison.Ordinal))
                    ? "寄生"
                    : ElementReactionTypeUtility.FormatDisplayName(e.ReactionType);
                primaryLabel = $"{reactionLabel} -{e.FinalAmount}";
                return;
            }

            primaryLabel = e.IsUltimate
                ? $"大招 -{e.FinalAmount}"
                : $"-{e.FinalAmount}";
        }

        private IEnumerator WaitForPlaybackOrSkip(float baseDuration)
        {
            float elapsed = 0f;
            float targetDuration = Mathf.Max(0.01f, baseDuration);
            while (!_skipRequested && elapsed < targetDuration)
            {
                float speed = Mathf.Max(1, BattleSpeedMultiplier);
                mainBattleView?.SetFeedbackSpeedMultiplier(speed);
                elapsed += Time.deltaTime * speed;
                yield return null;
            }
        }

        /// <summary>
        /// 按攻击事件解析 T25 轨迹光束视觉档位：大招/连携使用琥珀金加粗光束，其余按敌我阵营区分。
        /// </summary>
        public static AttackTrajectoryStyle ResolveAttackTrajectoryStyle(BattleCombatEvent e)
        {
            if (e == null)
            {
                return AttackTrajectoryStyle.PlayerBasic;
            }

            if (e.IsUltimate || IsAssistOrFollowUpEvent(e))
            {
                return AttackTrajectoryStyle.UltimateOrAssist;
            }

            return e.AttackerSide == TeamSide.Enemy
                ? AttackTrajectoryStyle.EnemyAttack
                : AttackTrajectoryStyle.PlayerBasic;
        }

        /// <summary>
        /// 按攻击事件解析出手起手音效（大招 / 连携 / 普攻；元素反应二次溅射返回 null）。
        /// </summary>
        public static SfxId? ResolveAttackCastSfx(BattleCombatEvent e)
        {
            if (e == null || e.IsReactionSecondary)
            {
                return null;
            }

            if (e.IsUltimate)
            {
                return SfxId.UltimateCast;
            }

            if (IsAssistOrFollowUpEvent(e))
            {
                return SfxId.AssistTrigger;
            }

            return SfxId.AttackCast;
        }

        /// <summary>
        /// 按 BuffTriggered 事件解析对应音效（护盾获得 / 星频获取汲取 / 连携触发 / 元素反应）。
        /// </summary>
        public static SfxId? ResolveBuffTriggeredSfx(BattleCombatEvent e)
        {
            if (e == null)
            {
                return null;
            }

            if (ContainsAnyEventText(e, "星御", "曜盾", "护盾", "灵盾", "结晶护盾")
                || (e.ShieldAmount > 0 && e.ShieldAbsorbed == 0))
            {
                return SfxId.ShieldGain;
            }

            if (HasFreqGainTag(e))
            {
                return SfxId.FreqGain;
            }

            if (IsAssistOrFollowUpEvent(e))
            {
                return SfxId.AssistTrigger;
            }

            if (e.ReactionType != ElementReactionType.None
                || ContainsAnyEventText(e, "元素反应", "结晶"))
            {
                return SfxId.ElementReaction;
            }

            return null;
        }

        private static bool HasFreqGainTag(BattleCombatEvent e)
        {
            return ContainsAnyEventText(e, "星频", "点数获取", "点数汲取", "点数储备", "大招点数");
        }

        private static bool ContainsAnyEventText(BattleCombatEvent e, params string[] keywords)
        {
            if (e == null || keywords == null || keywords.Length == 0)
            {
                return false;
            }

            if (e.TriggerTags != null)
            {
                for (int i = 0; i < e.TriggerTags.Count; i++)
                {
                    string tag = e.TriggerTags[i];
                    if (string.IsNullOrEmpty(tag))
                    {
                        continue;
                    }

                    for (int k = 0; k < keywords.Length; k++)
                    {
                        if (tag.IndexOf(keywords[k], StringComparison.Ordinal) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(e.DetailText))
            {
                for (int k = 0; k < keywords.Length; k++)
                {
                    if (e.DetailText.IndexOf(keywords[k], StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsAssistOrFollowUpEvent(BattleCombatEvent e)
        {
            if (e == null)
            {
                return false;
            }

            if (e.TriggerTags != null)
            {
                for (int i = 0; i < e.TriggerTags.Count; i++)
                {
                    string tag = e.TriggerTags[i];
                    if (!string.IsNullOrEmpty(tag)
                        && tag.IndexOf("连携", StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            return !string.IsNullOrEmpty(e.DetailText)
                && e.DetailText.IndexOf("连携", StringComparison.Ordinal) >= 0;
        }

        private AttackTrajectoryVfx EnsureAttackTrajectoryVfx()
        {
            if (attackTrajectoryVfx != null)
            {
                return attackTrajectoryVfx;
            }

            attackTrajectoryVfx = GetComponent<AttackTrajectoryVfx>();
            if (attackTrajectoryVfx != null)
            {
                return attackTrajectoryVfx;
            }

            if (mainBattleView != null)
            {
                attackTrajectoryVfx = mainBattleView.GetComponent<AttackTrajectoryVfx>();
                if (attackTrajectoryVfx == null)
                {
                    attackTrajectoryVfx = mainBattleView.gameObject.AddComponent<AttackTrajectoryVfx>();
                }

                return attackTrajectoryVfx;
            }

            attackTrajectoryVfx = gameObject.AddComponent<AttackTrajectoryVfx>();
            return attackTrajectoryVfx;
        }

        private ElementReactionVfx EnsureElementReactionVfx()
        {
            if (elementReactionVfx != null)
            {
                return elementReactionVfx;
            }

            elementReactionVfx = GetComponent<ElementReactionVfx>();
            if (elementReactionVfx != null)
            {
                return elementReactionVfx;
            }

            if (mainBattleView != null)
            {
                elementReactionVfx = mainBattleView.GetComponent<ElementReactionVfx>();
                if (elementReactionVfx == null)
                {
                    elementReactionVfx = mainBattleView.gameObject.AddComponent<ElementReactionVfx>();
                }

                return elementReactionVfx;
            }

            elementReactionVfx = gameObject.AddComponent<ElementReactionVfx>();
            return elementReactionVfx;
        }

        private StatusEffectVfx EnsureStatusEffectVfx()
        {
            if (statusEffectVfx != null)
            {
                return statusEffectVfx;
            }

            statusEffectVfx = GetComponent<StatusEffectVfx>();
            if (statusEffectVfx != null)
            {
                return statusEffectVfx;
            }

            if (mainBattleView != null)
            {
                statusEffectVfx = mainBattleView.GetComponent<StatusEffectVfx>();
                if (statusEffectVfx == null)
                {
                    statusEffectVfx = mainBattleView.gameObject.AddComponent<StatusEffectVfx>();
                }

                return statusEffectVfx;
            }

            statusEffectVfx = gameObject.AddComponent<StatusEffectVfx>();
            return statusEffectVfx;
        }

        private void PlayStatusBuffTriggeredVfx(BattleCombatEvent e, UnitSlotView slot)
        {
            if (e == null || slot == null || _skipRequested)
            {
                return;
            }

            StatusEffectVfx vfx = EnsureStatusEffectVfx();
            if (vfx == null)
            {
                return;
            }

            Transform statusHost = mainBattleView != null ? mainBattleView.transform : transform;
            if (HasEventTag(e, "集中"))
            {
                vfx.PlayFocusApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }

            if (HasEventTag(e, "灵力枷锁"))
            {
                if (HasEventTag(e, "跳过出手"))
                {
                    vfx.PlayShackleBreak(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
                }
                else if (!HasEventTag(e, "枷锁抵抗"))
                {
                    vfx.PlayShackleApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
                }
            }

            if (HasEventTag(e, "隐身"))
            {
                vfx.PlayStealthApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
            else if (HasEventTag(e, "隐身解除"))
            {
                vfx.PlayStealthBreak(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }

            if (HasEventTag(e, "燃烧"))
            {
                vfx.PlayBurningApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
            else if (HasEventTag(e, "燃烧解除"))
            {
                vfx.PlayBurningCleared(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
        }

        private static bool HasEventTag(BattleCombatEvent e, string tag)
        {
            if (e == null || string.IsNullOrEmpty(tag) || e.TriggerTags == null)
            {
                return false;
            }

            for (int i = 0; i < e.TriggerTags.Count; i++)
            {
                if (string.Equals(e.TriggerTags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private RoomDefinition ResolveDefaultStage3BossRoom()
        {
            if (RoomDatabase.Default != null
                && RoomDatabase.Default.TryGetRoom(DefaultStage3BossRoomId, out RoomDefinition fromDatabase))
            {
                return fromDatabase;
            }

            if (_cachedDefaultStage3BossRoom != null)
            {
                return _cachedDefaultStage3BossRoom;
            }

            TextAsset bossRoomAsset = Resources.Load<TextAsset>(DefaultStage3BossRoomResourcePath);
            if (bossRoomAsset == null || string.IsNullOrWhiteSpace(bossRoomAsset.text))
            {
                return null;
            }

            try
            {
                _cachedDefaultStage3BossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                    bossRoomAsset.text,
                    DefaultStage3BossRoomId + ".json");
                return _cachedDefaultStage3BossRoom;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StarGrid] 解析默认第 3 关 Boss 房间失败：{ex.Message}");
                return null;
            }
        }

        private IReadOnlyList<CombatRoomRuleDefinition> ResolveEffectiveCombatRoomRules(int stageIndex)
        {
            IReadOnlyList<CombatRoomRuleDefinition> activeRules = ActiveCombatRoomRules;
            if (activeRules != null && activeRules.Count > 0)
            {
                return activeRules;
            }

            if (stageIndex >= 3 || _currentBoss != null)
            {
                RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                if (defaultBossRoom?.CombatPayload?.Rules != null && defaultBossRoom.CombatPayload.Rules.Count > 0)
                {
                    return defaultBossRoom.CombatPayload.Rules;
                }
            }

            return Array.Empty<CombatRoomRuleDefinition>();
        }

        private static int CountAliveUnits(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsAlive)
                {
                    count++;
                }
            }

            return count;
        }

        private static int ResolveRemainingDeathReviveStacks(BossPhase? bossPhase)
        {
            if (!bossPhase.HasValue)
            {
                return 0;
            }

            switch (bossPhase.Value)
            {
                case BossPhase.Phase1:
                    return 2;
                case BossPhase.Phase2:
                    return 1;
                default:
                    return 0;
            }
        }

        private static IReadOnlyList<string> BuildEnemyStatusList(
            int stageIndex,
            BossPhase? bossPhase,
            int remainingDeathReviveStacks,
            int aliveEnemyCount,
            IReadOnlyList<CombatRoomRuleDefinition> activeRoomRules)
        {
            bool hasBossStatus = stageIndex >= 3 && bossPhase.HasValue;
            bool hasRules = activeRoomRules != null && activeRoomRules.Count > 0;
            if (!hasBossStatus && !hasRules)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>();
            if (hasBossStatus)
            {
                int clampedStacks = Math.Max(0, remainingDeathReviveStacks);
                list.Add($"九重齿轮主脑（3阶段Boss · 剩余【死亡复生-50】×{clampedStacks}）");
                switch (bossPhase.Value)
                {
                    case BossPhase.Phase1:
                        list.Add("当前 P1：持有【集中-全体】与【boss特性】（伤害提升-15 / 连击-1 / 群攻-1）");
                        break;
                    case BossPhase.Phase2:
                        list.Add("当前 P2：已清除【集中-全体】，触发【战役激增-100】");
                        break;
                    case BossPhase.Phase3:
                        list.Add("当前 P3：每次造成伤害后获得【伤害提升-15】与【战役激增-50】");
                        break;
                }
            }

            if (hasRules)
            {
                for (int i = 0; i < activeRoomRules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = activeRoomRules[i];
                    if (rule == null || !rule.IsEnabled)
                    {
                        continue;
                    }

                    string ruleName = !string.IsNullOrWhiteSpace(rule.DisplayName)
                        ? rule.DisplayName.Trim()
                        : rule.RuleId;
                    string summary = !string.IsNullOrWhiteSpace(rule.Description)
                        ? rule.Description.Trim()
                        : ruleName;

                    bool isDynamicPerAlive = rule.ExtraParams != null
                        && rule.ExtraParams.TryGetValue("dynamicPerAliveTarget", out string rawFlag)
                        && string.Equals(rawFlag?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

                    bool excludeBossTraitFromCount = rule.ExtraParams != null
                        && rule.ExtraParams.TryGetValue("excludeBossTraitFromCount", out string rawExcludeBoss)
                        && string.Equals(rawExcludeBoss?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

                    if (isDynamicPerAlive && rule.Value.HasValue && aliveEnemyCount >= 0)
                    {
                        int perUnit = (int)Math.Round(rule.Value.Value, MidpointRounding.AwayFromZero);
                        int countedEnemies = excludeBossTraitFromCount && hasBossStatus
                            ? Math.Max(0, aliveEnemyCount - 1)
                            : aliveEnemyCount;
                        int currentBonus = countedEnemies * perUnit;
                        string countLabel = excludeBossTraitFromCount
                            ? $"当前存活 {countedEnemies} 枚非Boss齿轮"
                            : $"当前存活 {countedEnemies} 敌";
                        list.Add($"[房间规则] {ruleName}（{countLabel}，伤害+{currentBonus}%）：{summary}");
                    }
                    else
                    {
                        list.Add($"[房间规则] {ruleName}：{summary}");
                    }
                }
            }

            return list;
        }

        private static string BuildBossTransitionMessage(BossPhaseTransition transition)
        {
            if (transition.To == BossPhase.Phase2)
            {
                return "九重齿轮主脑触发第 1 次【死亡复生-50】，进入 P2：清除【集中-全体】并获得【战役激增-100】！";
            }

            if (transition.To == BossPhase.Phase3)
            {
                return "九重齿轮主脑触发第 2 次【死亡复生-50】，进入 P3：每次造成伤害后获得【伤害提升-15】与【战役激增-50】！";
            }

            return "九重齿轮主脑进入 P1：持有【集中-全体】与【boss特性】！";
        }

        /// <summary>
        /// T55 通用对话播放入口：若未挂载 <see cref="DialogueBoxView"/> 或序列为空，则直接跳过并立即触发回调（零阻塞）。
        /// </summary>
        public bool TryPlayNarrativeDialogue(IReadOnlyList<DialogueLineData> lines, Action onComplete = null)
        {
            if (dialogueBoxView == null || lines == null || lines.Count == 0)
            {
                onComplete?.Invoke();
                return false;
            }

            if (mainBattleView != null)
            {
                dialogueBoxView.SetFontSource(mainBattleView.FontSourceText);
            }

            dialogueBoxView.PlaySequence(lines, onComplete);
            return dialogueBoxView.IsPlaying;
        }

        /// <summary>
        /// T55 按遭遇/开战/战后时机消费当前双方单位的 <c>dialogueHooks</c>（含 <c>specificTriggers</c>）；
        /// 无数据或未挂载对话框时立即触发回调，零阻塞。
        /// </summary>
        public bool TryPlayCombatHookDialogue(DialogueHookTiming timing, Action onComplete = null)
        {
            if (dialogueBoxView == null)
            {
                onComplete?.Invoke();
                return false;
            }

            bool fallbackToRoster = timing == DialogueHookTiming.OnEncounter || timing == DialogueHookTiming.OnRoomEnter;
            bool aliveOnly = timing == DialogueHookTiming.OnPostBattle;
            List<string> playerIds = CollectNarrativePlayerUnitIds(aliveOnly, fallbackToRoster);
            List<string> enemyIds = CollectNarrativeEnemyUnitIds();
            string roomId = _activeRoomSession?.Room?.RoomId;

            IReadOnlyList<DialogueLineData> lines = DialogueBoxView.BuildLinesFromCharacterHooks(
                playerIds,
                enemyIds,
                timing,
                roomId: roomId,
                characterDatabase: CharacterDatabase.Default,
                maxLines: 2);

            return TryPlayNarrativeDialogue(lines, onComplete);
        }

        /// <summary>
        /// T55 进入 Event 房间前的叙事短对话入口：合并房间 <see cref="DialogueTreeDefinition"/> / <c>IntroDialogue</c>
        /// 与在队角色的 <c>OnRoomEnter</c> 专属钩子；若均为空则直接跳过，零阻塞。
        /// </summary>
        public bool TryPlayActiveEventIntroDialogue(Action onComplete = null)
        {
            if (dialogueBoxView == null || _activeRoomSession == null || _activeRoomSession.NodeType != MapNodeType.Event)
            {
                onComplete?.Invoke();
                return false;
            }

            var combined = new List<DialogueLineData>(4);
            var seenTexts = new HashSet<string>(StringComparer.Ordinal);

            DialogueTreeDefinition tree = _activeRoomSession.EventData?.DialogueTree;
            if (tree != null)
            {
                IReadOnlyList<DialogueLineData> treeLines = DialogueBoxView.BuildLinesFromDialogueTree(
                    tree,
                    startNodeId: tree.StartNodeId,
                    includeChoiceNodeLine: true,
                    characterDatabase: CharacterDatabase.Default);
                for (int i = 0; i < treeLines.Count; i++)
                {
                    if (seenTexts.Add(treeLines[i].Text))
                    {
                        combined.Add(treeLines[i]);
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(_activeRoomSession.Room?.IntroDialogue))
            {
                string introText = _activeRoomSession.Room.IntroDialogue.Trim();
                if (seenTexts.Add(introText))
                {
                    combined.Add(new DialogueLineData(
                        text: introText,
                        speakerName: _activeRoomSession.Room.DisplayName,
                        speakerId: null,
                        faction: "star_track_neutrals"));
                }
            }

            List<string> playerIds = CollectNarrativePlayerUnitIds(aliveOnly: false, fallbackToRoster: true);
            IReadOnlyList<DialogueLineData> roomHookLines = DialogueBoxView.BuildLinesFromCharacterHooks(
                playerIds,
                Array.Empty<string>(),
                DialogueHookTiming.OnRoomEnter,
                roomId: _activeRoomSession.Room?.RoomId,
                characterDatabase: CharacterDatabase.Default,
                maxLines: 2);
            for (int i = 0; i < roomHookLines.Count; i++)
            {
                if (seenTexts.Add(roomHookLines[i].Text))
                {
                    combined.Add(roomHookLines[i]);
                }
            }

            return TryPlayNarrativeDialogue(combined, onComplete);
        }

        private List<string> CollectNarrativePlayerUnitIds(bool aliveOnly, bool fallbackToRoster)
        {
            var ids = new List<string>(8);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (unit == null || (aliveOnly && !unit.IsAlive) || string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    continue;
                }

                if (seen.Add(unit.InstanceId))
                {
                    ids.Add(unit.InstanceId);
                }
            }

            if (fallbackToRoster && ids.Count == 0 && _draftService != null)
            {
                IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
                for (int i = 0; i < roster.Count; i++)
                {
                    UnitTemplate template = roster[i];
                    if (template != null && !string.IsNullOrWhiteSpace(template.UnitId) && seen.Add(template.UnitId))
                    {
                        ids.Add(template.UnitId);
                    }
                }
            }

            return ids;
        }

        private List<string> CollectNarrativeEnemyUnitIds()
        {
            var ids = new List<string>(_enemyUnits.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (unit != null && !string.IsNullOrWhiteSpace(unit.InstanceId) && seen.Add(unit.InstanceId))
                {
                    ids.Add(unit.InstanceId);
                }
            }

            return ids;
        }
    }
}
