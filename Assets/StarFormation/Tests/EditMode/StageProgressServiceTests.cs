using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarFormation.Config;
using StarFormation.Progress;
using StarFormation.Save;

namespace StarFormation.Tests
{
    public sealed class StageProgressServiceTests
    {
        private static readonly RewardEntry[] FirstClearRewards =
        {
            new RewardEntry { rewardId = StageProgressService.StardustRewardId, amount = 100 },
            new RewardEntry { rewardId = "other_reward", amount = 1 }
        };

        private static readonly RewardEntry[] RepeatRewards =
        {
            new RewardEntry { rewardId = StageProgressService.StardustRewardId, amount = 10 },
            new RewardEntry { rewardId = "other_reward", amount = 2 }
        };

        private static SaveData NewSave(int stardust = 0)
        {
            SaveData save = SaveService.CreateNew();
            save.stardust = stardust;
            return save;
        }

        [Test]
        public void ApplyOutcome_LossDoesNotAdvanceOrGrant()
        {
            SaveData save = NewSave(7);

            StageSettlement result = StageProgressService.ApplyOutcome(save, "stage_01", 1, false,
                FirstClearRewards, RepeatRewards);

            Assert.That(result.State, Is.EqualTo(StageClearState.Failed));
            Assert.That(result.Advanced, Is.False);
            Assert.That(result.StardustGained, Is.Zero);
            Assert.That(save.stardust, Is.EqualTo(7));
            Assert.That(save.stages, Is.Empty);
            Assert.That(save.highestClearedStage, Is.Zero);
        }

        [Test]
        public void ApplyOutcome_FirstWinCompletesStageClaimsFirstClearAndAddsOnlyStardust()
        {
            SaveData save = NewSave(7);

            StageSettlement result = StageProgressService.ApplyOutcome(save, "stage_01", 1, true,
                FirstClearRewards, RepeatRewards);

            Assert.That(result.State, Is.EqualTo(StageClearState.FirstCleared));
            Assert.That(result.PreviouslyCompleted, Is.False);
            Assert.That(result.Completed, Is.True);
            Assert.That(result.FirstClearRewardClaimed, Is.True);
            Assert.That(result.StardustGained, Is.EqualTo(100));
            Assert.That(result.StardustTotal, Is.EqualTo(107));
            Assert.That(save.stardust, Is.EqualTo(107));
            Assert.That(save.highestClearedStage, Is.EqualTo(1));
            Assert.That(save.stages, Has.Count.EqualTo(1));
            Assert.That(save.stages[0].stageId, Is.EqualTo("stage_01"));
            Assert.That(save.stages[0].completed, Is.True);
            Assert.That(save.stages[0].firstClearRewardClaimed, Is.True);
        }

        [Test]
        public void ApplyOutcome_RepeatedWinIsIdempotentForFirstClearAndUsesRepeatReward()
        {
            SaveData save = NewSave();
            StageProgressService.ApplyOutcome(save, "stage_01", 1, true, FirstClearRewards, RepeatRewards);

            StageSettlement result = StageProgressService.ApplyOutcome(save, "stage_01", 1, true,
                FirstClearRewards, RepeatRewards);

            Assert.That(result.State, Is.EqualTo(StageClearState.RepeatCleared));
            Assert.That(result.PreviouslyCompleted, Is.True);
            Assert.That(result.StardustGained, Is.EqualTo(10));
            Assert.That(save.stardust, Is.EqualTo(110));
            Assert.That(save.stages, Has.Count.EqualTo(1));
            Assert.That(save.stages[0].firstClearRewardClaimed, Is.True);
        }

        [Test]
        public void ApplyOutcome_ExistingCompletedStageWithoutClaimFlagClaimsFirstClearOnce()
        {
            SaveData save = NewSave();
            save.stages.Add(new SaveStageEntry { stageId = "stage_01", completed = true, firstClearRewardClaimed = false });

            StageSettlement result = StageProgressService.ApplyOutcome(save, "stage_01", 1, true,
                FirstClearRewards, RepeatRewards);

            Assert.That(result.State, Is.EqualTo(StageClearState.FirstCleared));
            Assert.That(result.StardustGained, Is.EqualTo(100));
            Assert.That(save.stages, Has.Count.EqualTo(1));
            Assert.That(save.stages[0].firstClearRewardClaimed, Is.True);
        }

        [Test]
        public void ApplyOutcome_DoesNotRegressHighestClearedStage()
        {
            SaveData save = NewSave();
            save.highestClearedStage = 4;

            StageProgressService.ApplyOutcome(save, "stage_02", 2, true, FirstClearRewards, RepeatRewards);

            Assert.That(save.highestClearedStage, Is.EqualTo(4));
        }

        [Test]
        public void ApplyAndPersist_WritesCompletionClaimAndStardustTogether()
        {
            string directory = Path.Combine(Path.GetTempPath(), "StarFormationProgressTests", "atomic");
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            try
            {
                var service = new SaveService(directory);
                SaveData save = NewSave(3);

                StageSettlement result = StageProgressService.ApplyAndPersist(service, save, "stage_01", 1, true,
                    FirstClearRewards, RepeatRewards);
                SaveData loaded = service.Load().Data;

                Assert.That(result.State, Is.EqualTo(StageClearState.FirstCleared));
                Assert.That(loaded.stardust, Is.EqualTo(103));
                Assert.That(loaded.stages, Has.Count.EqualTo(1));
                Assert.That(loaded.stages[0].completed, Is.True);
                Assert.That(loaded.stages[0].firstClearRewardClaimed, Is.True);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        [Test]
        public void ApplyAndPersist_LossDoesNotCreateSaveFile()
        {
            string directory = Path.Combine(Path.GetTempPath(), "StarFormationProgressTests", "loss");
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            try
            {
                var service = new SaveService(directory);
                StageProgressService.ApplyAndPersist(service, NewSave(), "stage_01", 1, false,
                    FirstClearRewards, RepeatRewards);

                Assert.That(File.Exists(service.SavePath), Is.False);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}