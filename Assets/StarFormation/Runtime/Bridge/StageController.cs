using System;
using System.Collections.Generic;
using StarFormation.Battle;
using StarFormation.Config;
using StarFormation.Formation;
using StarFormation.Progress;
using StarFormation.Save;
using StarFormation.Session;

namespace StarFormation.Bridge
{
    /// <summary>
    /// Stage-selection request built by a scene/UI layer and handed to the controller.
    /// </summary>
    public sealed class StageSelection
    {
        public StageConfig Stage { get; }
        public IReadOnlyList<FormationEntry> PlayerFormation { get; }
        public BattleTeam EnemyTeam { get; }

        public StageSelection(StageConfig stage, IReadOnlyList<FormationEntry> playerFormation, BattleTeam enemyTeam)
        {
            Stage = stage ?? throw new ArgumentNullException(nameof(stage));
            PlayerFormation = playerFormation ?? throw new ArgumentNullException(nameof(playerFormation));
            EnemyTeam = enemyTeam ?? throw new ArgumentNullException(nameof(enemyTeam));
        }
    }

    /// <summary>
    /// Snapshot of the controller state, mapped from structured sub-results so a UI can render text
    /// without touching battle/save internals. Carries no user-facing copy.
    /// </summary>
    public sealed class StageViewState
    {
        public SaveLoadStatus LoadStatus { get; }
        public int Stardust { get; }
        public bool StageCompleted { get; }
        public bool FirstClearRewardClaimed { get; }

        public string SelectedStageId { get; }
        public int EffectiveDeployLimit { get; }
        public int FormationSize { get; }

        public PlacementStatus PlacementStatus { get; }
        public string VanguardId { get; }
        public ElementType VanguardElement { get; }
        public ElementType CounterElement { get; }
        public int CounterUnitCount { get; }

        public StageViewState(SaveLoadStatus loadStatus, int stardust, bool stageCompleted, bool firstClearRewardClaimed,
            string selectedStageId, int effectiveDeployLimit, int formationSize, PlacementStatus placementStatus,
            string vanguardId, ElementType vanguardElement, ElementType counterElement, int counterUnitCount)
        {
            LoadStatus = loadStatus;
            Stardust = stardust;
            StageCompleted = stageCompleted;
            FirstClearRewardClaimed = firstClearRewardClaimed;
            SelectedStageId = selectedStageId;
            EffectiveDeployLimit = effectiveDeployLimit;
            FormationSize = formationSize;
            PlacementStatus = placementStatus;
            VanguardId = vanguardId;
            VanguardElement = vanguardElement;
            CounterElement = counterElement;
            CounterUnitCount = counterUnitCount;
        }
    }

    /// <summary>
    /// Pure controller that bridges scene/UI intent to the Session/Progress/Save/Formation layers.
    /// It owns the current save snapshot, computes the effective deploy limit and counter hint for the
    /// selected formation, runs a stage via <see cref="GameSessionRunner"/>, and exposes structured
    /// state + events. No user-facing copy is produced here.
    /// </summary>
    public sealed class StageController
    {
        private readonly SaveService _saveService;
        private readonly BattleRules _rules;
        private SaveLoadResult _load;
        private StageConfig _selectedStage;

        /// <summary>Raised after a load/init completes with the refreshed view state.</summary>
        public event Action<StageViewState> StateChanged;

        /// <summary>Raised after a stage run completes (victory/defeat/blocked) with the session result.</summary>
        public event Action<GameSessionResult> StageResolved;

        public StageController(SaveService saveService, BattleRules rules)
        {
            _saveService = saveService ?? throw new ArgumentNullException(nameof(saveService));
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        }

        public SaveData CurrentSave => _load?.Data;
        public SaveLoadResult LoadResult => _load;
        public StageConfig SelectedStage => _selectedStage;

        /// <summary>Loads (or initializes) the save once. Idempotent: re-calling re-reads from disk.</summary>
        public StageViewState LoadOrInitialize()
        {
            _load = _saveService.Load();
            StageViewState state = BuildViewState(_selectedStage, null, 0);
            StateChanged?.Invoke(state);
            return state;
        }

        /// <summary>
        /// Selects a stage and evaluates the given formation against it without running a battle.
        /// Returns the counter hint + effective deploy limit so UI can show pre-battle guidance.
        /// </summary>
        public StageViewState SelectStage(StageConfig stage, IReadOnlyList<FormationEntry> playerFormation,
            BattleTeam enemyTeam)
        {
            if (stage == null) throw new ArgumentNullException(nameof(stage));
            if (_load == null) LoadOrInitialize();

            _selectedStage = stage;
            // Counter hint needs a non-empty enemy; without one we still return deploy-limit/placement info.
            FormationReport formation = playerFormation != null && enemyTeam != null
                ? EvaluateFormationSafely(playerFormation, enemyTeam)
                : null;
            int limit = EffectiveDeployLimit(stage);
            StageViewState state = BuildViewState(stage, formation, limit);
            StateChanged?.Invoke(state);
            return state;
        }

        /// <summary>
        /// Runs the selected stage. Delegates to <see cref="GameSessionRunner"/> which performs
        /// load -> validate -> deploy-limit -> battle -> settle/persist. The refreshed view state is
        /// captured on the result via <see cref="StageResolved"/>; returns the session result.
        /// </summary>
        public GameSessionResult StartBattle(StageSelection selection, int seed = 0,
            bool playerEnableStarChains = true, bool enemyEnableStarChains = true)
        {
            if (selection == null) throw new ArgumentNullException(nameof(selection));

            if (_load == null) LoadOrInitialize();
            _selectedStage = selection.Stage;

            var runner = new GameSessionRunner(_saveService, selection.Stage, _rules);
            GameSessionResult result = runner.Run(selection.PlayerFormation, selection.EnemyTeam,
                playerEnableStarChains, enemyEnableStarChains, seed);

            // Refresh the in-memory snapshot from whatever the runner persisted (victory writes; defeat/blocked do not).
            _load = _saveService.Load();

            FormationReport formation = result.Formation ?? EvaluateFormationSafely(
                selection.PlayerFormation, selection.EnemyTeam);
            int limit = result.EffectiveDeployLimit > 0 ? result.EffectiveDeployLimit : EffectiveDeployLimit(selection.Stage);
            StageViewState state = BuildViewState(selection.Stage, formation, limit, result.Settlement);
            StateChanged?.Invoke(state);
            StageResolved?.Invoke(result);
            return result;
        }

        public int EffectiveDeployLimit(StageConfig stage)
        {
            if (stage == null) throw new ArgumentNullException(nameof(stage));
            return Math.Min(stage.DeployLimit, _rules.MaxDeployCount);
        }

        private StageViewState BuildViewState(StageConfig stage, FormationReport formation, int limit,
            StageSettlement settlement = null)
        {
            SaveData save = _load != null ? _load.Data : SaveService.CreateNew();
            SaveLoadStatus loadStatus = _load != null ? _load.Status : SaveLoadStatus.CreatedNew;

            int stardust = settlement != null ? settlement.StardustTotal : save.stardust;

            bool completed = false;
            bool claimed = false;
            string stageId = stage != null ? stage.Id : null;
            if (stageId != null && save.stages != null)
            {
                for (int i = 0; i < save.stages.Count; i++)
                {
                    SaveStageEntry entry = save.stages[i];
                    if (entry != null && entry.stageId == stageId)
                    {
                        completed = entry.completed;
                        claimed = entry.firstClearRewardClaimed;
                        break;
                    }
                }
            }

            return new StageViewState(
                loadStatus, stardust, completed, claimed, stageId, limit,
                formation != null ? formation.TeamSize : 0,
                formation != null ? formation.Status : PlacementStatus.Ok,
                formation?.VanguardId, formation?.VanguardElement ?? default,
                formation?.CounterElement ?? default, formation?.CounterUnitCount ?? 0);
        }

        private static FormationReport EvaluateFormationSafely(IReadOnlyList<FormationEntry> playerFormation,
            BattleTeam enemyTeam)
        {
            try
            {
                return FormationPlacementService.Evaluate(playerFormation, enemyTeam);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}