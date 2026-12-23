using System;
using System.Collections;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 整局 3 关试玩流程编排器（纯表现层薄壳控制器）：
    /// 协调 StageManager、IGridFormation、SpriteDraftService、BuffSystem、BattlePipeline 与 MainBattleView，
    /// 负责初始化开局、布阵编辑、战斗执行与 ActionLog 逐条回放、战后 3 选 1 永久 Buff 及重开。
    /// </summary>
    public sealed class GameSessionPresenter : MonoBehaviour
    {
        private const string BossUnitId = "BOSS_九重齿轮主脑";

        [Header("View Reference")]
        [SerializeField] private MainBattleView mainBattleView;

        [Header("Session & Playback Settings")]
        [SerializeField] private int maxRoundsPerBattle = 50;
        [SerializeField, Min(0.05f)] private float actionHighlightDuration = 0.22f;
        [SerializeField, Min(0.05f)] private float actionIntervalDuration = 0.25f;
        [SerializeField, Min(0.1f)] private float phaseToastDuration = 0.85f;

        private IGameConfig _config;
        private IRandomSource _random;
        private StageManager _stageManager;
        private GridFormation _playerFormationStorage;
        private IGridFormation _playerFormation;
        private SpriteDraftService _draftService;
        private BuffSystem _buffSystem;
        private BossPhaseController _bossPhaseController;

        private readonly List<ICharacterBase> _playerUnits = new List<ICharacterBase>();
        private readonly List<ICharacterBase> _enemyUnits = new List<ICharacterBase>();

        private ICharacterBase _currentBoss;
        private string _selectedRosterUnitId;
        private bool _isBattlePlaying;
        private int _nextRecruitSerial = 1;
        private Coroutine _playbackRoutine;

        private sealed class OverloadTickEvent
        {
            public int RoundIndex;
            public int OverloadStacks;
            public int TargetSlot;
            public int ActualDamage;
            public int TargetRemainingHp;
            public bool TargetDefeated;
        }

        private sealed class BossStageDamageCalculator : IDamageCalculator
        {
            private readonly DefaultDamageCalculator _inner = new DefaultDamageCalculator();
            private readonly ICharacterBase _boss;
            private readonly BossPhaseController _phaseController;
            private readonly Func<int> _getCurrentRound;

            public BossStageDamageCalculator(
                ICharacterBase boss,
                BossPhaseController phaseController,
                Func<int> getCurrentRound)
            {
                _boss = boss;
                _phaseController = phaseController;
                _getCurrentRound = getCurrentRound;
            }

            public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
            {
                if (_boss != null
                    && _phaseController != null
                    && ReferenceEquals(defender, _boss)
                    && _phaseController.IsPhaseShiftDodgeActive(_getCurrentRound()))
                {
                    return 0;
                }

                return _inner.CalculateDamage(attacker, defender);
            }
        }

        private void Awake()
        {
            if (mainBattleView == null)
            {
                mainBattleView = GetComponent<MainBattleView>();
            }
        }

        private void OnEnable()
        {
            if (mainBattleView != null)
            {
                mainBattleView.DeployRequested += HandleDeployRequested;
                mainBattleView.StartBattleRequested += HandleStartBattleRequested;
                mainBattleView.StageRulesRequested += HandleStageRulesRequested;
                mainBattleView.StageRulesCloseRequested += HandleStageRulesCloseRequested;
                mainBattleView.DeployConfirmRequested += HandleDeployConfirmRequested;
                mainBattleView.DeploySlotClicked += HandleDeploySlotClicked;
                mainBattleView.RosterUnitClicked += HandleRosterUnitClicked;
                mainBattleView.BuffChoiceSelected += HandleBuffChoiceSelected;
                mainBattleView.RestartRequested += HandleRestartRequested;
            }
        }

        private void Start()
        {
            if (mainBattleView == null)
            {
                Debug.LogError("[GameSessionPresenter] MainBattleView reference is missing.");
                return;
            }

            mainBattleView.InitializeIfNeeded();
            StartNewRun();
        }

        private void OnDisable()
        {
            if (mainBattleView != null)
            {
                mainBattleView.DeployRequested -= HandleDeployRequested;
                mainBattleView.StartBattleRequested -= HandleStartBattleRequested;
                mainBattleView.StageRulesRequested -= HandleStageRulesRequested;
                mainBattleView.StageRulesCloseRequested -= HandleStageRulesCloseRequested;
                mainBattleView.DeployConfirmRequested -= HandleDeployConfirmRequested;
                mainBattleView.DeploySlotClicked -= HandleDeploySlotClicked;
                mainBattleView.RosterUnitClicked -= HandleRosterUnitClicked;
                mainBattleView.BuffChoiceSelected -= HandleBuffChoiceSelected;
                mainBattleView.RestartRequested -= HandleRestartRequested;
            }
        }

        private void OnDestroy()
        {
            StopPlaybackIfRunning();
            DetachStageManagerEvents();
            CleanupUnitList(_playerUnits);
            CleanupUnitList(_enemyUnits);
        }

        /// <summary>
        /// 重置并开启一轮全新的 3 关试玩流程。
        /// </summary>
        public void StartNewRun()
        {
            StopPlaybackIfRunning();
            DetachStageManagerEvents();

            _isBattlePlaying = false;
            _selectedRosterUnitId = null;
            _nextRecruitSerial = 1;

            _config = new GameConfig(
                rows: GameConfig.DefaultRows,
                cols: GameConfig.DefaultCols,
                maxDeployedUnits: GameConfig.DefaultMaxDeployedUnits,
                totalStages: GameConfig.DefaultTotalStages,
                maxRounds: Mathf.Max(0, maxRoundsPerBattle));

            _random = new SeededRandomSource(Environment.TickCount ^ GetInstanceID());
            _stageManager = new StageManager(_config);
            _stageManager.StateChanged += HandleStageStateChanged;

            _playerFormationStorage = new GridFormation(_config);
            _playerFormation = _playerFormationStorage;

            _draftService = new SpriteDraftService(CreateInitialPlayerRoster(), _random, _config);
            _buffSystem = new BuffSystem(CreateDefaultBuffPool(), _random);

            DeployInitialStarterFormation();

            mainBattleView.HideAllModals();
            mainBattleView.SetBattleToast(string.Empty);
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs);

            _stageManager.StartRun();
        }

        private void HandleStageStateChanged(StageState previousState, StageState currentState)
        {
            switch (currentState)
            {
                case StageState.Stage1:
                case StageState.Stage2:
                case StageState.Stage3:
                    PrepareStage(_stageManager.CurrentStageIndex);
                    break;

                case StageState.Win:
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已击破【九重齿轮主脑】并完成全部 {_config.TotalStages} 关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}");
                    break;

                case StageState.GameOver:
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    mainBattleView.ShowResultModal(
                        false,
                        $"在第 {_stageManager.CurrentStageIndex} 关战败。\n点击“重新开始”再次挑战。");
                    break;
            }
        }

        private void PrepareStage(int stageIndex)
        {
            _isBattlePlaying = false;
            _selectedRosterUnitId = null;

            _playerFormationStorage.UnlockFormation();

            RebuildPlayerUnitsFromFormation();
            BuildEnemyUnitsForStage(stageIndex);

            mainBattleView.SetBattleReplayMode(false);
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(stageIndex, _bossPhaseController?.CurrentPhase, 0));
            mainBattleView.UpdateHeaderStatus(stageIndex, 0, _bossPhaseController?.CurrentPhase);
            mainBattleView.SetBattleToast($"第 {stageIndex} 关备战中：可点击“布阵”调整站位，或直接开始战斗");
            RefreshPrimaryButtonsState();
        }

        private void HandleDeployRequested()
        {
            if (_isBattlePlaying || _playerFormation == null || _playerFormationStorage.IsLocked)
            {
                return;
            }

            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(true);
            RefreshDeployModalView();
        }

        private void HandleDeployConfirmRequested()
        {
            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(false);
            RefreshPrimaryButtonsState();
        }

        private void HandleRosterUnitClicked(string unitId)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            _selectedRosterUnitId = StringComparer.Ordinal.Equals(_selectedRosterUnitId, unitId)
                ? null
                : unitId;

            RefreshDeployModalView();
        }

        private void HandleDeploySlotClicked(int slotIndex)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            bool hasOccupant = _playerFormation.TryGetUnitAt(slotIndex, out string occupantId);

            if (string.IsNullOrEmpty(_selectedRosterUnitId))
            {
                if (hasOccupant)
                {
                    _playerFormation.TryRemove(slotIndex);
                    SyncAfterFormationEdited();
                }

                return;
            }

            int selectedCurrentSlot = FindDeployedSlot(_selectedRosterUnitId);

            if (hasOccupant && StringComparer.Ordinal.Equals(occupantId, _selectedRosterUnitId))
            {
                _playerFormation.TryRemove(slotIndex);
                _selectedRosterUnitId = null;
                SyncAfterFormationEdited();
                return;
            }

            if (!hasOccupant)
            {
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                }

                if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex) && selectedCurrentSlot > 0)
                {
                    _playerFormation.TryDeploy(_selectedRosterUnitId, selectedCurrentSlot);
                }
            }
            else
            {
                _playerFormation.TryRemove(slotIndex);
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                    _playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex);
                    _playerFormation.TryDeploy(occupantId, selectedCurrentSlot);
                }
                else
                {
                    if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex))
                    {
                        _playerFormation.TryDeploy(occupantId, slotIndex);
                    }
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleStageRulesRequested()
        {
            int stageIndex = _stageManager != null ? _stageManager.CurrentStageIndex : 1;
            string title = $"第 {stageIndex} 关规则说明";
            string body = BuildStageRulesDescription(stageIndex);
            mainBattleView.ShowStageRulesModal(title, body);
        }

        private void HandleStageRulesCloseRequested()
        {
            mainBattleView.HideStageRulesModal();
        }

        private void HandleStartBattleRequested()
        {
            if (_isBattlePlaying || _stageManager == null)
            {
                return;
            }

            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast("请至少上阵 1 名我方精灵后再开始战斗！");
                return;
            }

            _isBattlePlaying = true;
            mainBattleView.HideAllModals();
            mainBattleView.SetPrimaryButtonsInteractable(false, false);

            _playerFormation.LockFormation();
            RebuildPlayerUnitsFromFormation();
            BuildEnemyUnitsForStage(_stageManager.CurrentStageIndex);

            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.SetBattleReplayMode(true);

            var preBattlePlayerSpeed = MainBattleView.SumAliveSpeed(_playerUnits);
            var preBattleEnemySpeed = MainBattleView.SumAliveSpeed(_enemyUnits);
            var unitSpeedByKey = CaptureInitialUnitSpeeds();

            var phaseTransitionsByActionIndex = new Dictionary<int, BossPhaseTransition>();
            var overloadEventsByRound = new Dictionary<int, List<OverloadTickEvent>>();

            BattleResult result = SimulateCurrentStageBattle(
                phaseTransitionsByActionIndex,
                overloadEventsByRound);

            _playbackRoutine = StartCoroutine(PlayBattleRoutine(
                result,
                preBattlePlayerSpeed,
                preBattleEnemySpeed,
                unitSpeedByKey,
                phaseTransitionsByActionIndex,
                overloadEventsByRound));
        }

        private void HandleBuffChoiceSelected(string buffId)
        {
            if (_buffSystem == null || !_buffSystem.ApplyChoice(buffId))
            {
                return;
            }

            mainBattleView.HideBuffDraftModal();
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs);

            TryRecruitNewRosterUnit(_stageManager.CurrentStageIndex);
            _stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
        }

        private void HandleRestartRequested()
        {
            StartNewRun();
        }

        private BattleResult SimulateCurrentStageBattle(
            Dictionary<int, BossPhaseTransition> phaseTransitionsByActionIndex,
            Dictionary<int, List<OverloadTickEvent>> overloadEventsByRound)
        {
            BattlePipeline pipeline = null;
            IDamageCalculator damageCalculator = _bossPhaseController != null
                ? (IDamageCalculator)new BossStageDamageCalculator(_currentBoss, _bossPhaseController, () => pipeline.CurrentRound)
                : new DefaultDamageCalculator();

            pipeline = new BattlePipeline(_config, new RowPriorityTargetSelector(_config), damageCalculator);

            int recordedActionCount = 0;
            Action<BossPhaseTransition> onPhaseChanged = transition =>
            {
                phaseTransitionsByActionIndex[recordedActionCount] = transition;
            };

            if (_bossPhaseController != null)
            {
                _bossPhaseController.PhaseChanged += onPhaseChanged;
            }

            Action<BattleActionRecord> onActionExecuted = _ =>
            {
                recordedActionCount++;
                _bossPhaseController?.EvaluatePhase();
            };

            pipeline.ActionExecuted += onActionExecuted;

            try
            {
                pipeline.Initialize(_playerUnits, _enemyUnits);

                while (pipeline.Outcome == BattleOutcome.Ongoing)
                {
                    if (!pipeline.StepRound())
                    {
                        break;
                    }

                    if (pipeline.Outcome == BattleOutcome.Ongoing
                        && _bossPhaseController != null
                        && _currentBoss != null
                        && _currentBoss.IsAlive
                        && _bossPhaseController.CurrentPhase == BossPhase.Phase3)
                    {
                        int stacks = _bossPhaseController.AdvanceOverloadStack();
                        var roundTicks = new List<OverloadTickEvent>();

                        for (int i = 0; i < _playerUnits.Count; i++)
                        {
                            ICharacterBase playerUnit = _playerUnits[i];
                            if (playerUnit == null || !playerUnit.IsAlive)
                            {
                                continue;
                            }

                            int tickDamage = _bossPhaseController.ComputeOverloadTickDamage(playerUnit);
                            int actual = playerUnit.TakeDamage(tickDamage);
                            roundTicks.Add(new OverloadTickEvent
                            {
                                RoundIndex = pipeline.CurrentRound,
                                OverloadStacks = stacks,
                                TargetSlot = playerUnit.SlotIndex,
                                ActualDamage = actual,
                                TargetRemainingHp = playerUnit.CurrentHp,
                                TargetDefeated = !playerUnit.IsAlive
                            });
                        }

                        if (roundTicks.Count > 0)
                        {
                            overloadEventsByRound[pipeline.CurrentRound] = roundTicks;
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
            }
        }

        private sealed class PlaybackState
        {
            public int PlayerSpeedSum;
            public int EnemySpeedSum;
            public BossPhase? DisplayedBossPhase;
            public int DisplayedOverloadStacks;
        }

        private IEnumerator PlayBattleRoutine(
            BattleResult result,
            int playerSpeedSum,
            int enemySpeedSum,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            Dictionary<int, BossPhaseTransition> phaseTransitionsByActionIndex,
            Dictionary<int, List<OverloadTickEvent>> overloadEventsByRound)
        {
            int stageIndex = _stageManager.CurrentStageIndex;
            var state = new PlaybackState
            {
                PlayerSpeedSum = playerSpeedSum,
                EnemySpeedSum = enemySpeedSum,
                DisplayedBossPhase = _currentBoss != null ? (BossPhase?)BossPhase.Phase1 : null,
                DisplayedOverloadStacks = 0
            };
            int lastRound = 0;

            mainBattleView.UpdateSpeedAndFirstMover(state.PlayerSpeedSum, state.EnemySpeedSum);
            mainBattleView.SetBattleToast(result.FirstMover == TeamSide.Player
                ? "战斗开始！我方速度占优，获得先手！"
                : "战斗开始！敌方速度占优，敌方先手！");

            yield return new WaitForSeconds(actionIntervalDuration);

            for (int i = 0; i < result.ActionLog.Count; i++)
            {
                BattleActionRecord record = result.ActionLog[i];

                if (lastRound > 0 && record.RoundIndex != lastRound)
                {
                    yield return PlayOverloadTicksForRound(
                        lastRound,
                        overloadEventsByRound,
                        unitSpeedByKey,
                        state,
                        stageIndex);
                }

                lastRound = record.RoundIndex;
                mainBattleView.UpdateHeaderStatus(stageIndex, record.RoundIndex, state.DisplayedBossPhase);

                TeamSide targetTeam = record.ActorTeam == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player;
                UnitSlotView actorSlot = mainBattleView.GetMainSlotView(record.ActorTeam, record.ActorSlot);
                UnitSlotView targetSlot = mainBattleView.GetMainSlotView(targetTeam, record.TargetSlot);

                mainBattleView.ClearAllActingHighlights();
                if (actorSlot != null)
                {
                    actorSlot.SetActingHighlight(true);
                }

                yield return new WaitForSeconds(actionHighlightDuration);

                if (targetSlot != null)
                {
                    string customLabel = record.ActualDamage == 0
                        && state.DisplayedBossPhase == BossPhase.Phase2
                        && targetTeam == TeamSide.Enemy
                        && _currentBoss != null
                        && record.TargetSlot == _currentBoss.SlotIndex
                        && record.RoundIndex % 2 == 0
                            ? "相位偏移"
                            : null;

                    targetSlot.PlayHitFeedback(
                        record.ActualDamage,
                        record.TargetRemainingHp,
                        record.TargetDefeated,
                        customLabel);
                }

                if (record.TargetDefeated && unitSpeedByKey.TryGetValue((targetTeam, record.TargetSlot), out int lostSpeed))
                {
                    unitSpeedByKey.Remove((targetTeam, record.TargetSlot));
                    if (targetTeam == TeamSide.Player)
                    {
                        state.PlayerSpeedSum = Mathf.Max(0, state.PlayerSpeedSum - lostSpeed);
                    }
                    else
                    {
                        state.EnemySpeedSum = Mathf.Max(0, state.EnemySpeedSum - lostSpeed);
                    }

                    mainBattleView.UpdateSpeedAndFirstMover(state.PlayerSpeedSum, state.EnemySpeedSum);
                }

                int actionNumber = i + 1;
                if (phaseTransitionsByActionIndex.TryGetValue(actionNumber, out BossPhaseTransition transition))
                {
                    state.DisplayedBossPhase = transition.To;
                    mainBattleView.UpdateHeaderStatus(stageIndex, record.RoundIndex, state.DisplayedBossPhase);
                    mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(stageIndex, state.DisplayedBossPhase, state.DisplayedOverloadStacks));
                    mainBattleView.SetBattleToast(BuildBossTransitionMessage(transition));
                    yield return new WaitForSeconds(phaseToastDuration);
                }

                if (actorSlot != null)
                {
                    actorSlot.SetActingHighlight(false);
                }

                yield return new WaitForSeconds(actionIntervalDuration);
            }

            if (lastRound > 0)
            {
                yield return PlayOverloadTicksForRound(
                    lastRound,
                    overloadEventsByRound,
                    unitSpeedByKey,
                    state,
                    stageIndex);
            }

            mainBattleView.ClearAllActingHighlights();
            mainBattleView.SetBattleReplayMode(false);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);

            _playbackRoutine = null;
            _isBattlePlaying = false;

            HandleBattlePlaybackFinished(result);
        }

        private IEnumerator PlayOverloadTicksForRound(
            int roundIndex,
            Dictionary<int, List<OverloadTickEvent>> overloadEventsByRound,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            PlaybackState state,
            int stageIndex)
        {
            if (!overloadEventsByRound.TryGetValue(roundIndex, out List<OverloadTickEvent> ticks) || ticks.Count == 0)
            {
                yield break;
            }

            overloadEventsByRound.Remove(roundIndex);
            state.DisplayedOverloadStacks = ticks[0].OverloadStacks;
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(stageIndex, state.DisplayedBossPhase, state.DisplayedOverloadStacks));
            mainBattleView.SetBattleToast($"Boss【过载】第 {state.DisplayedOverloadStacks} 层触发，对我方全体造成跳伤！");

            for (int i = 0; i < ticks.Count; i++)
            {
                OverloadTickEvent tick = ticks[i];
                UnitSlotView slot = mainBattleView.GetMainSlotView(TeamSide.Player, tick.TargetSlot);
                if (slot != null)
                {
                    slot.PlayHitFeedback(
                        tick.ActualDamage,
                        tick.TargetRemainingHp,
                        tick.TargetDefeated,
                        $"过载 -{tick.ActualDamage}");
                }

                if (tick.TargetDefeated && unitSpeedByKey.TryGetValue((TeamSide.Player, tick.TargetSlot), out int lostSpeed))
                {
                    unitSpeedByKey.Remove((TeamSide.Player, tick.TargetSlot));
                    state.PlayerSpeedSum = Mathf.Max(0, state.PlayerSpeedSum - lostSpeed);
                    mainBattleView.UpdateSpeedAndFirstMover(state.PlayerSpeedSum, state.EnemySpeedSum);
                }
            }

            yield return new WaitForSeconds(phaseToastDuration);
        }

        private void HandleBattlePlaybackFinished(BattleResult result)
        {
            int stageIndex = _stageManager.CurrentStageIndex;

            if (result.Outcome == BattleOutcome.PlayerWin && stageIndex < _config.TotalStages)
            {
                IReadOnlyList<BuffDefinition> choices = _buffSystem.RollChoices(3);
                mainBattleView.SetBattleToast($"第 {stageIndex} 关胜利！请选择 1 项永久强化 Buff");
                mainBattleView.ShowBuffDraftModal(stageIndex, choices);
                return;
            }

            _stageManager.AdvanceAfterBattle(result.Outcome);
        }

        private void SyncAfterFormationEdited()
        {
            RebuildPlayerUnitsFromFormation();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            RefreshDeployModalView();
            RefreshPrimaryButtonsState();
        }

        private void RefreshDeployModalView()
        {
            if (mainBattleView == null || _draftService == null || _playerFormation == null)
            {
                return;
            }

            mainBattleView.RenderDeployRoster(
                _draftService.Roster,
                _playerFormation.GetDeployedSnapshot(),
                _selectedRosterUnitId,
                _playerFormation.MaxDeployedUnits);
        }

        private void RefreshPrimaryButtonsState()
        {
            bool canDeploy = !_isBattlePlaying && _playerFormationStorage != null && !_playerFormationStorage.IsLocked;
            bool canStart = canDeploy && _playerUnits.Count > 0;
            mainBattleView.SetPrimaryButtonsInteractable(canDeploy, canStart);
        }

        private void RebuildPlayerUnitsFromFormation()
        {
            CleanupUnitList(_playerUnits);

            IReadOnlyDictionary<int, string> snapshot = _playerFormation.GetDeployedSnapshot();
            var rosterMap = BuildRosterLookup();

            foreach (KeyValuePair<int, string> entry in snapshot)
            {
                if (!rosterMap.TryGetValue(entry.Value, out UnitTemplate template))
                {
                    continue;
                }

                StatBonus bonus = _buffSystem.ComputeUnitBonus(entry.Key, snapshot, _config.Cols);
                int maxHp = Math.Max(1, (int)Math.Round(template.MaxHp * (1.0 + bonus.MaxHpPercent), MidpointRounding.AwayFromZero));
                int attack = Math.Max(0, template.Attack + bonus.AttackFlat);
                int defense = Math.Max(0, template.Defense + bonus.DefenseFlat);
                int speed = Math.Max(0, (int)Math.Round(template.Speed * (1.0 + bonus.SpeedPercent), MidpointRounding.AwayFromZero));

                ICharacterBase unit = new CharacterBase(
                    roleType: template.RoleType,
                    teamSide: TeamSide.Player,
                    slotIndex: entry.Key,
                    randomSource: _random,
                    instanceId: template.UnitId,
                    maxHpOverride: maxHp,
                    attackOverride: attack,
                    defenseOverride: defense,
                    speedOverride: speed);

                _playerUnits.Add(unit);
            }
        }

        private void BuildEnemyUnitsForStage(int stageIndex)
        {
            CleanupUnitList(_enemyUnits);
            _currentBoss = null;
            _bossPhaseController = null;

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
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S3_核心护盾A", 165, 21, 14, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, _random, "S3_核心护盾B", 165, 21, 14, 9));
                    _currentBoss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, _random, BossUnitId, 460, 34, 14, 15);
                    _enemyUnits.Add(_currentBoss);
                    _bossPhaseController = new BossPhaseController(_currentBoss);
                    break;
            }
        }

        private void DeployInitialStarterFormation()
        {
            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            int[] starterSlots = { 1, 2, 5, 8 };

            int deployCount = Math.Min(starterSlots.Length, roster.Count);
            for (int i = 0; i < deployCount; i++)
            {
                _playerFormation.TryDeploy(roster[i].UnitId, starterSlots[i]);
            }
        }

        private void TryRecruitNewRosterUnit(int clearedStageIndex)
        {
            UnitTemplate newRecruit;
            if (clearedStageIndex == 1)
            {
                newRecruit = new UnitTemplate($"星灵_援军{_nextRecruitSerial++}", RoleType.DPS, 120, 35, 7, 14);
            }
            else
            {
                newRecruit = new UnitTemplate($"星灵_援军{_nextRecruitSerial++}", RoleType.Speedster, 105, 27, 8, 22);
            }

            if (_draftService.TryAddToPool(newRecruit))
            {
                mainBattleView.SetBattleToast($"新援军【{newRecruit.UnitId}】已加入备战池！可点击“布阵”编入阵型。");
            }
        }

        private Dictionary<string, UnitTemplate> BuildRosterLookup()
        {
            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            var map = new Dictionary<string, UnitTemplate>(roster.Count, StringComparer.Ordinal);
            for (int i = 0; i < roster.Count; i++)
            {
                map[roster[i].UnitId] = roster[i];
            }

            return map;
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

        private void StopPlaybackIfRunning()
        {
            if (_playbackRoutine != null)
            {
                StopCoroutine(_playbackRoutine);
                _playbackRoutine = null;
            }
        }

        private void DetachStageManagerEvents()
        {
            if (_stageManager != null)
            {
                _stageManager.StateChanged -= HandleStageStateChanged;
            }
        }

        private static void CleanupUnitList(List<ICharacterBase> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                units[i]?.Cleanup();
            }

            units.Clear();
        }

        private static string FormatUnitTitle(ICharacterBase unit)
        {
            if (unit == null)
            {
                return string.Empty;
            }

            if (StringComparer.Ordinal.Equals(unit.InstanceId, BossUnitId))
            {
                return "主脑BOSS";
            }

            return UnitSlotView.FormatRoleShortName(unit.RoleType);
        }

        private static IReadOnlyList<string> BuildEnemyStatusList(int stageIndex, BossPhase? bossPhase, int overloadStacks)
        {
            if (stageIndex < 3 || !bossPhase.HasValue)
            {
                return Array.Empty<string>();
            }

            var list = new List<string> { "九重齿轮主脑（3阶段Boss）" };
            switch (bossPhase.Value)
            {
                case BossPhase.Phase1:
                    list.Add("当前 P1（HP > 66%）：常规压制");
                    break;
                case BossPhase.Phase2:
                    list.Add("当前 P2（33% < HP ≤ 66%）：偶数回合触发【相位偏移】免疫伤害");
                    break;
                case BossPhase.Phase3:
                    list.Add($"当前 P3（HP ≤ 33%）：【过载】已叠加 {overloadStacks} 层，每回合全队按层数扣血");
                    break;
            }

            return list;
        }

        private static string BuildBossTransitionMessage(BossPhaseTransition transition)
        {
            if (transition.To == BossPhase.Phase2)
            {
                return $"Boss 血量降至 {transition.HpPercent}%，进入 P2【相位偏移】（偶数回合免疫攻击）！";
            }

            return $"Boss 血量降至 {transition.HpPercent}%，进入 P3【过载】（每回合叠加全队百分比跳伤）！";
        }

        private static string BuildStageRulesDescription(int stageIndex)
        {
            switch (stageIndex)
            {
                case 1:
                    return "【第 1 关：前哨巡逻队】\n"
                        + "• 先手判定：双方存活单位速度（SPD）总和较高一方先手（相同我方先手）。\n"
                        + "• 横排顺位索敌：优先攻击同排最靠前敌方；同排清空后按行顺延。\n"
                        + "• 胜利奖励：3 选 1 永久 Buff，并解锁 1 名新援军加入备战池。";

                case 2:
                    return "【第 2 关：重甲护卫阵】\n"
                        + "• 敌方前排双坦克与后排高速输出协同，建议通过“布阵”调整前排承伤与邻接防御加成。\n"
                        + "• 胜利奖励：再获 1 项永久 Buff 与 1 名高速援军，迎战第 3 关 Boss。";

                default:
                    return "【第 3 关：Boss 九重齿轮主脑】\n"
                        + "• P1（HP > 66%）：常规攻防形态。\n"
                        + "• P2（33% < HP ≤ 66%）：偶数回合激活【相位偏移】，免疫直接攻击伤害。\n"
                        + "• P3（HP ≤ 33%）：每回合结束叠加 1 层【过载】，对我方全体造成 5% × 层数 最大生命伤害。\n"
                        + "• 击败全部敌方单位即可通关！";
            }
        }

        private static IReadOnlyList<UnitTemplate> CreateInitialPlayerRoster()
        {
            return new[]
            {
                new UnitTemplate("星灵_铁壁", RoleType.Tank, 190, 20, 17, 9),
                new UnitTemplate("星灵_均衡", RoleType.Balanced, 148, 26, 12, 12),
                new UnitTemplate("星灵_破军", RoleType.DPS, 118, 34, 7, 13),
                new UnitTemplate("星灵_疾风", RoleType.Speedster, 102, 24, 7, 21),
                new UnitTemplate("星灵_重盾", RoleType.Tank, 185, 19, 16, 8)
            };
        }

        private static IReadOnlyList<BuffDefinition> CreateDefaultBuffPool()
        {
            return new[]
            {
                new BuffDefinition("buff_spd_15", "星轨加速", BuffEffectType.GlobalSpeedPercent, 0.15, "全队速度 +15%"),
                new BuffDefinition("buff_atk_6", "星辉锋刃", BuffEffectType.GlobalAttackFlat, 6, "全队攻击 +6"),
                new BuffDefinition("buff_def_4", "星盾矩阵", BuffEffectType.GlobalDefenseFlat, 4, "全队防御 +4"),
                new BuffDefinition("buff_hp_15", "星核共鸣", BuffEffectType.GlobalMaxHpPercent, 0.15, "全队最大生命 +15%"),
                new BuffDefinition("buff_adj_def_3", "紧邻协防", BuffEffectType.AdjacentDefenseFlat, 3, "每名上下左右相邻友军提供 +3 防御")
            };
        }
    }
}
