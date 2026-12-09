using System;
using System.Collections.Generic;
using System.Linq;
using StarFormation.Battle;
using StarFormation.Config;
using StarFormation.Formation;
using StarFormation.Progress;
using StarFormation.Save;

namespace StarFormation.Session
{
    /// <summary>
    /// Lightweight play loop that chains the existing sub-systems into one flow:
    /// load/init save -> validate 2x3 formation + vanguard counters -> reconcile deploy limits ->
    /// run battle -> settle progress (StageProgressService) and persist atomically (SaveService).
    /// Pure orchestration: no battle formulas, no save internals, no user-facing copy; failures are
    /// returned as structured <see cref="SessionStatus"/> values instead of unhandled exceptions.
    /// </summary>
    public sealed class GameSessionRunner
    {
        private readonly SaveService _saveService;
        private readonly StageConfig _stageConfig;
        private readonly BattleRules _rules;

        public GameSessionRunner(SaveService saveService, StageConfig stageConfig, BattleRules rules)
        {
            _saveService = saveService ?? throw new ArgumentNullException(nameof(saveService));
            _stageConfig = stageConfig ?? throw new ArgumentNullException(nameof(stageConfig));
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        }

        /// <summary>
        /// Runs one stage session with the caller's formation and enemy team. Never throws for expected
        /// failure modes (invalid formation, deploy over-limit, future save, persistence error); those are
        /// reported via <see cref="GameSessionResult.Status"/>.
        /// </summary>
        public GameSessionResult Run(IReadOnlyList<FormationEntry> playerFormation, BattleTeam enemyTeam,
            bool playerEnableStarChains = true, bool enemyEnableStarChains = true, int seed = 0)
        {
            if (playerFormation == null) throw new ArgumentNullException(nameof(playerFormation));
            if (enemyTeam == null) throw new ArgumentNullException(nameof(enemyTeam));

            SaveLoadResult load = _saveService.Load();
            if (load.Status == SaveLoadStatus.FutureVersion)
                return Blocked(SessionStatus.SaveFutureVersion, load, null, null, 0, 0, "future-save");

            SaveData save = load.Data;

            FormationReport formation;
            try
            {
                formation = FormationPlacementService.Evaluate(playerFormation, enemyTeam);
            }
            catch (Exception ex) when (ex is ArgumentException)
            {
                return Blocked(SessionStatus.FormationInvalid, load, null, null, 0, playerFormation.Count,
                    ex.GetType().Name);
            }

            if (!formation.IsValid)
                return Blocked(SessionStatus.FormationInvalid, load, formation, null, 0, playerFormation.Count,
                    "placement:" + formation.Status);

            int effectiveLimit = Math.Min(_stageConfig.DeployLimit, _rules.MaxDeployCount);
            if (formation.TeamSize > effectiveLimit)
                return Blocked(SessionStatus.DeployLimitExceeded, load, formation, null, effectiveLimit,
                    formation.TeamSize, "limit:" + effectiveLimit);

            FormationReport enemyFormation;
            try
            {
                enemyFormation = FormationPlacementService.Evaluate(enemyTeam.Formation, enemyTeam);
            }
            catch (Exception ex) when (ex is ArgumentException)
            {
                return Blocked(SessionStatus.FormationInvalid, load, formation, null, effectiveLimit,
                    formation.TeamSize, "enemy:" + ex.GetType().Name);
            }

            BattleResult battle;
            try
            {
                var request = new BattleRequest(
                    new BattleTeam(playerFormation.ToArray(), playerEnableStarChains),
                    new BattleTeam(enemyTeam.Formation, enemyEnableStarChains),
                    _rules, seed);
                battle = new BattleSimulator().Simulate(request);
            }
            catch (Exception ex)
            {
                return Blocked(SessionStatus.FormationInvalid, load, formation, enemyFormation, effectiveLimit,
                    formation.TeamSize, "battle:" + ex.GetType().Name);
            }

            bool playerWon = battle.Outcome == BattleOutcome.PlayerVictory;

            StageSettlement settlement;
            try
            {
                settlement = StageProgressService.ApplyAndPersist(_saveService, save, _stageConfig.Id,
                    _stageConfig.PlayerLevelHint, playerWon, _stageConfig.FirstClearRewards, _stageConfig.RepeatRewards);
            }
            catch (SaveVersionConflictException ex)
            {
                return Blocked(SessionStatus.SaveFutureVersion, load, formation, enemyFormation, effectiveLimit,
                    formation.TeamSize, "conflict:" + ex.OnDiskVersion);
            }
            catch (Exception ex)
            {
                return Blocked(SessionStatus.PersistenceError, load, formation, enemyFormation, effectiveLimit,
                    formation.TeamSize, "persist:" + ex.GetType().Name);
            }

            SessionStatus status = playerWon ? SessionStatus.Victory : SessionStatus.Defeat;
            return new GameSessionResult(status, load.Status, formation, enemyFormation, effectiveLimit,
                formation.TeamSize, battle, settlement, null);
        }

        private static GameSessionResult Blocked(SessionStatus status, SaveLoadResult load, FormationReport formation,
            FormationReport enemyFormation, int effectiveLimit, int formationSize, string diagnostic)
        {
            return new GameSessionResult(status, load.Status, formation, enemyFormation, effectiveLimit,
                formationSize, null, null, diagnostic);
        }
    }
}
