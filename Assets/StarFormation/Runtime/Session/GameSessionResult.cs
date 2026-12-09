using StarFormation.Battle;
using StarFormation.Formation;
using StarFormation.Progress;
using StarFormation.Save;

namespace StarFormation.Session
{
    public enum SessionStatus
    {
        /// <summary>Battle ran; player won; progress advanced and was persisted.</summary>
        Victory,

        /// <summary>Battle ran; player lost; nothing advanced and nothing was persisted.</summary>
        Defeat,

        /// <summary>Blocked: formation failed 2x3 validation (see <see cref="GameSessionResult.PlacementStatus"/>).</summary>
        FormationInvalid,

        /// <summary>Blocked: formation size exceeds the effective deploy limit.</summary>
        DeployLimitExceeded,

        /// <summary>Blocked: the on-disk save was written by a newer schema; nothing was overwritten.</summary>
        SaveFutureVersion,

        /// <summary>Blocked: a persistence error was caught while writing progress.</summary>
        PersistenceError
    }

    /// <summary>
    /// Structured result of a stage session. Carries status codes and structured sub-results only;
    /// it contains no user-facing copy. A UI layer maps <see cref="Status"/> and the sub-results.
    /// </summary>
    public sealed class GameSessionResult
    {
        public SessionStatus Status { get; }
        public bool Completed => Status == SessionStatus.Victory || Status == SessionStatus.Defeat;

        public SaveLoadStatus LoadStatus { get; }
        public FormationReport Formation { get; }
        public FormationReport EnemyFormation { get; }
        public int EffectiveDeployLimit { get; }
        public int FormationSize { get; }
        public BattleResult Battle { get; }
        public StageSettlement Settlement { get; }
        public string Diagnostic { get; }

        public PlacementStatus PlacementStatus => Formation != null ? Formation.Status : PlacementStatus.Ok;

        public GameSessionResult(SessionStatus status, SaveLoadStatus loadStatus, FormationReport formation,
            FormationReport enemyFormation, int effectiveDeployLimit, int formationSize, BattleResult battle,
            StageSettlement settlement, string diagnostic)
        {
            Status = status;
            LoadStatus = loadStatus;
            Formation = formation;
            EnemyFormation = enemyFormation;
            EffectiveDeployLimit = effectiveDeployLimit;
            FormationSize = formationSize;
            Battle = battle;
            Settlement = settlement;
            Diagnostic = diagnostic;
        }
    }
}
