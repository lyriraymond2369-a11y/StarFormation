using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 战斗终局与进行状态枚举。
    /// </summary>
    public enum BattleOutcome
    {
        Ongoing = 0,
        PlayerWin = 1,
        EnemyWin = 2,
        MaxRoundsReached = 3
    }

    /// <summary>
    /// 单次出手的只读战报记录，用于回放、测试断言与 UI 表现层订阅。
    /// </summary>
    public sealed class BattleActionRecord
    {
        public int RoundIndex { get; }
        public int TurnSequenceInRound { get; }
        public TeamSide ActorTeam { get; }
        public string ActorId { get; }
        public int ActorSlot { get; }
        public string TargetId { get; }
        public int TargetSlot { get; }
        public int RawDamage { get; }
        public int ActualDamage { get; }
        public int TargetRemainingHp { get; }
        public bool TargetDefeated { get; }

        public BattleActionRecord(
            int roundIndex,
            int turnSequenceInRound,
            TeamSide actorTeam,
            string actorId,
            int actorSlot,
            string targetId,
            int targetSlot,
            int rawDamage,
            int actualDamage,
            int targetRemainingHp,
            bool targetDefeated)
        {
            RoundIndex = roundIndex;
            TurnSequenceInRound = turnSequenceInRound;
            ActorTeam = actorTeam;
            ActorId = actorId ?? throw new ArgumentNullException(nameof(actorId));
            ActorSlot = actorSlot;
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            TargetSlot = targetSlot;
            RawDamage = rawDamage;
            ActualDamage = actualDamage;
            TargetRemainingHp = targetRemainingHp;
            TargetDefeated = targetDefeated;
        }
    }

    /// <summary>
    /// 整场战斗结束后的不可变汇总结果。
    /// </summary>
    public sealed class BattleResult
    {
        public BattleOutcome Outcome { get; }
        public TeamSide FirstMover { get; }
        public int TotalRounds { get; }
        public int PlayerTurns { get; }
        public int EnemyTurns { get; }
        public IReadOnlyList<BattleActionRecord> ActionLog { get; }

        public BattleResult(
            BattleOutcome outcome,
            TeamSide firstMover,
            int totalRounds,
            int playerTurns,
            int enemyTurns,
            IReadOnlyList<BattleActionRecord> actionLog)
        {
            Outcome = outcome;
            FirstMover = firstMover;
            TotalRounds = totalRounds;
            PlayerTurns = playerTurns;
            EnemyTurns = enemyTurns;

            var snapshot = actionLog != null
                ? new List<BattleActionRecord>(actionLog)
                : new List<BattleActionRecord>();
            ActionLog = new ReadOnlyCollection<BattleActionRecord>(snapshot);
        }
    }
}
