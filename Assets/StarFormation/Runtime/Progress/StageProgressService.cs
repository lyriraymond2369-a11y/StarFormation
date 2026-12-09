using System;
using System.Collections.Generic;
using StarFormation.Config;
using StarFormation.Save;

namespace StarFormation.Progress
{
    public enum StageClearState
    {
        /// <summary>Player lost; nothing advanced or granted.</summary>
        Failed,

        /// <summary>Stage was first completed on this settlement; first-clear rewards granted once.</summary>
        FirstCleared,

        /// <summary>Stage was already cleared before; only repeat rewards were granted.</summary>
        RepeatCleared
    }

    /// <summary>
    /// Structured outcome of a single stage settlement. Carries no user-facing copy; a UI layer maps it.
    /// </summary>
    public sealed class StageSettlement
    {
        public string StageId { get; }
        public bool PlayerWon { get; }
        public StageClearState State { get; }
        public bool PreviouslyCompleted { get; }
        public bool Completed { get; }
        public bool FirstClearRewardClaimed { get; }
        public int StardustGained { get; }
        public int StardustTotal { get; }

        public bool Advanced => State != StageClearState.Failed;

        public StageSettlement(string stageId, bool playerWon, StageClearState state, bool previouslyCompleted,
            bool completed, bool firstClearRewardClaimed, int stardustGained, int stardustTotal)
        {
            StageId = stageId;
            PlayerWon = playerWon;
            State = state;
            PreviouslyCompleted = previouslyCompleted;
            Completed = completed;
            FirstClearRewardClaimed = firstClearRewardClaimed;
            StardustGained = stardustGained;
            StardustTotal = stardustTotal;
        }
    }

    /// <summary>
    /// Applies a stage result to the save: updates completion, first-clear claim and stardust.
    /// Logic is pure and idempotent; persistence is a separate, explicit entry point.
    /// </summary>
    public static class StageProgressService
    {
        /// <summary>Reward id whose amount is accumulated into <see cref="SaveData.stardust"/>.</summary>
        public const string StardustRewardId = "stardust";

        /// <summary>
        /// Applies the outcome to <paramref name="save"/> and returns what changed. A repeat clear never
        /// re-grants the first-clear reward; a loss never advances or grants anything.
        /// </summary>
        public static StageSettlement ApplyOutcome(SaveData save, string stageId, int stageOrder, bool playerWon,
            IReadOnlyList<RewardEntry> firstClearRewards, IReadOnlyList<RewardEntry> repeatRewards)
        {
            if (save == null) throw new ArgumentNullException(nameof(save));
            if (string.IsNullOrWhiteSpace(stageId)) throw new ArgumentException("Stage id is required.", nameof(stageId));

            save.EnsureCollections();
            SaveStageEntry entry = FindStage(save.stages, stageId);

            if (!playerWon)
            {
                bool wasCompleted = entry != null && entry.completed;
                bool claimed = entry != null && entry.firstClearRewardClaimed;
                return new StageSettlement(stageId, false, StageClearState.Failed, wasCompleted, wasCompleted,
                    claimed, 0, save.stardust);
            }

            if (entry == null)
            {
                entry = new SaveStageEntry { stageId = stageId };
                save.stages.Add(entry);
            }

            bool previouslyCompleted = entry.completed;
            entry.completed = true;

            StageClearState state;
            int gained;
            if (!entry.firstClearRewardClaimed)
            {
                entry.firstClearRewardClaimed = true;
                gained = SumStardust(firstClearRewards);
                state = StageClearState.FirstCleared;
            }
            else
            {
                gained = SumStardust(repeatRewards);
                state = StageClearState.RepeatCleared;
            }

            save.stardust += gained;
            if (stageOrder > save.highestClearedStage) save.highestClearedStage = stageOrder;

            return new StageSettlement(stageId, true, state, previouslyCompleted, true,
                entry.firstClearRewardClaimed, gained, save.stardust);
        }

        /// <summary>
        /// Applies the outcome and, when the stage advanced, persists completion/claim/stardust together in
        /// one atomic save. A loss writes nothing.
        /// </summary>
        public static StageSettlement ApplyAndPersist(SaveService saveService, SaveData save, string stageId,
            int stageOrder, bool playerWon, IReadOnlyList<RewardEntry> firstClearRewards,
            IReadOnlyList<RewardEntry> repeatRewards)
        {
            if (saveService == null) throw new ArgumentNullException(nameof(saveService));

            StageSettlement settlement = ApplyOutcome(save, stageId, stageOrder, playerWon,
                firstClearRewards, repeatRewards);
            if (settlement.State != StageClearState.Failed) saveService.Save(save);
            return settlement;
        }

        private static SaveStageEntry FindStage(List<SaveStageEntry> stages, string stageId)
        {
            for (int i = 0; i < stages.Count; i++)
            {
                SaveStageEntry entry = stages[i];
                if (entry != null && entry.stageId == stageId) return entry;
            }
            return null;
        }

        private static int SumStardust(IReadOnlyList<RewardEntry> rewards)
        {
            if (rewards == null) return 0;
            int sum = 0;
            for (int i = 0; i < rewards.Count; i++)
            {
                RewardEntry reward = rewards[i];
                if (reward.rewardId == StardustRewardId && reward.amount > 0) sum += reward.amount;
            }
            return sum;
        }
    }
}