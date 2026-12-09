using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;
using StarFormation.Formation;
using StarFormation.Progress;
using StarFormation.Save;
using StarFormation.Session;
using UnityEngine;

namespace StarFormation.Tests
{
    public sealed class GameSessionRunnerTests
    {
        private string _directory;
        private SaveService _service;
        private StageConfig _stage;

        private static BattleUnitDefinition Unit(string id, ElementType element, int hp, int attack, int defense, int speed)
            => new(id, id, element, hp, attack, defense, speed, 1d, 2d);

        private static readonly BattleUnitDefinition StrongPlayer = Unit("hero", ElementType.Solar, 200000, 500000, 0, 100);
        private static readonly BattleUnitDefinition WeakEnemy = Unit("dummy", ElementType.Lunar, 10, 1, 0, 1);
        private static readonly BattleUnitDefinition WeakPlayer = Unit("hero_weak", ElementType.Solar, 10, 1, 0, 1);
        private static readonly BattleUnitDefinition StrongEnemy = Unit("boss", ElementType.Lunar, 200000, 500000, 0, 100);

        private static FormationEntry At(int slot, BattleUnitDefinition unit) => new(slot, unit);
        private static BattleTeam Team(params FormationEntry[] entries) => new(entries);

        private static BattleRules DeterministicRules() => new BattleRules(damageVariance: 0d, maxTurns: 30, maxDeployCount: 3);

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "StarFormationSessionTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _service = new SaveService(_directory);
            _stage = CreateStage("stage_01", deployLimit: 3, playerLevelHint: 1,
                firstClearStardust: 100, repeatStardust: 10);
        }

        [TearDown]
        public void TearDown()
        {
            if (_stage != null) UnityEngine.Object.DestroyImmediate(_stage);
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        private static StageConfig CreateStage(string id, int deployLimit, int playerLevelHint,
            int firstClearStardust, int repeatStardust, int stageOrder = 1)
        {
            var stage = ScriptableObject.CreateInstance<StageConfig>();
            SetField(stage, "id", id);
            SetField(stage, "deployLimit", deployLimit);
            SetField(stage, "stageOrder", stageOrder);
            SetField(stage, "playerLevelHint", playerLevelHint);
            SetField(stage, "firstClearRewards", new[]
            {
                new RewardEntry { rewardId = StageProgressService.StardustRewardId, amount = firstClearStardust }
            });
            SetField(stage, "repeatRewards", new[]
            {
                new RewardEntry { rewardId = StageProgressService.StardustRewardId, amount = repeatStardust }
            });
            return stage;
        }

        private static void SetField(object target, string name, object value)
        {
            typeof(StageConfig).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(target, value);
        }

        [Test]
        public void Run_Victory_AdvancesCompletesAndPersists()
        {
            var runner = new GameSessionRunner(_service, _stage, DeterministicRules());
            var player = new List<FormationEntry> { At(1, StrongPlayer) };
            var enemy = Team(At(1, WeakEnemy));

            GameSessionResult result = runner.Run(player, enemy, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.Victory));
            Assert.That(result.Completed, Is.True);
            Assert.That(result.Battle, Is.Not.Null);
            Assert.That(result.Settlement, Is.Not.Null);
            Assert.That(result.Settlement.State, Is.EqualTo(StageClearState.FirstCleared));
            Assert.That(result.EffectiveDeployLimit, Is.EqualTo(3));

            SaveData loaded = _service.Load().Data;
            Assert.That(loaded.stardust, Is.EqualTo(100));
            Assert.That(loaded.stages, Has.Count.EqualTo(1));
            Assert.That(loaded.stages[0].stageId, Is.EqualTo("stage_01"));
            Assert.That(loaded.stages[0].completed, Is.True);
            Assert.That(loaded.stages[0].firstClearRewardClaimed, Is.True);
        }

        [Test]
        public void Run_Defeat_DoesNotAdvanceAndDoesNotPersist()
        {
            var runner = new GameSessionRunner(_service, _stage, DeterministicRules());
            var player = new List<FormationEntry> { At(1, WeakPlayer) };
            var enemy = Team(At(1, StrongEnemy));

            GameSessionResult result = runner.Run(player, enemy, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.Defeat));
            Assert.That(result.Completed, Is.True);
            Assert.That(result.Settlement.State, Is.EqualTo(StageClearState.Failed));
            Assert.That(File.Exists(_service.SavePath), Is.False);
        }

        [Test]
        public void Run_InvalidFormation_DuplicateSlot_ReturnsFormationInvalid()
        {
            var runner = new GameSessionRunner(_service, _stage, DeterministicRules());
            var player = new List<FormationEntry> { At(1, StrongPlayer), At(1, WeakPlayer) };
            var enemy = Team(At(1, WeakEnemy));

            GameSessionResult result = runner.Run(player, enemy, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.FormationInvalid));
            Assert.That(result.Completed, Is.False);
            Assert.That(result.PlacementStatus, Is.EqualTo(PlacementStatus.DuplicateSlot));
            Assert.That(result.Battle, Is.Null);
            Assert.That(File.Exists(_service.SavePath), Is.False);
        }

        [Test]
        public void Run_FormationExceedsMinOfStageAndRules_ReturnsDeployLimitExceeded()
        {
            StageConfig tightStage = CreateStage("stage_tight", deployLimit: 2, playerLevelHint: 1,
                firstClearStardust: 100, repeatStardust: 10);
            try
            {
                // Rules allow 3, stage allows 2 => effective limit 2.
                var runner = new GameSessionRunner(_service, tightStage, DeterministicRules());
                var player = new List<FormationEntry>
                {
                    At(1, StrongPlayer),
                    At(2, Unit("h2", ElementType.Solar, 100, 10, 0, 10)),
                    At(3, Unit("h3", ElementType.Astral, 100, 10, 0, 10))
                };
                var enemy = Team(At(1, WeakEnemy));

                GameSessionResult result = runner.Run(player, enemy, seed: 1);

                Assert.That(result.Status, Is.EqualTo(SessionStatus.DeployLimitExceeded));
                Assert.That(result.EffectiveDeployLimit, Is.EqualTo(2));
                Assert.That(result.FormationSize, Is.EqualTo(3));
                Assert.That(result.Battle, Is.Null);
                Assert.That(File.Exists(_service.SavePath), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tightStage);
            }
        }

        [Test]
        public void Run_FutureVersionSave_IsBlockedAndFileUntouched()
        {
            File.WriteAllText(_service.SavePath, "{\"version\":999,\"profileId\":\"future\",\"spirits\":[]}");
            var runner = new GameSessionRunner(_service, _stage, DeterministicRules());
            var player = new List<FormationEntry> { At(1, StrongPlayer) };
            var enemy = Team(At(1, WeakEnemy));

            GameSessionResult result = runner.Run(player, enemy, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.SaveFutureVersion));
            Assert.That(result.Completed, Is.False);
            Assert.That(result.LoadStatus, Is.EqualTo(SaveLoadStatus.FutureVersion));
            Assert.That(File.ReadAllText(_service.SavePath), Does.Contain("\"version\":999"));
        }

        [Test]
        public void Run_SecondVictory_GrantsRepeatRewardNotFirstClearAgain()
        {
            var rules = DeterministicRules();
            var player = new List<FormationEntry> { At(1, StrongPlayer) };
            var enemy = Team(At(1, WeakEnemy));

            GameSessionResult first = new GameSessionRunner(_service, _stage, rules).Run(player, enemy, seed: 1);
            GameSessionResult second = new GameSessionRunner(_service, _stage, rules).Run(player, enemy, seed: 1);

            Assert.That(first.Settlement.State, Is.EqualTo(StageClearState.FirstCleared));
            Assert.That(first.Settlement.StardustGained, Is.EqualTo(100));
            Assert.That(second.Settlement.State, Is.EqualTo(StageClearState.RepeatCleared));
            Assert.That(second.Settlement.StardustGained, Is.EqualTo(10));

            SaveData loaded = _service.Load().Data;
            Assert.That(loaded.stardust, Is.EqualTo(110));
            Assert.That(loaded.stages, Has.Count.EqualTo(1));
        }

        [Test]
        public void Run_PlayerLevelHint_DoesNotAdvanceHighestClearedStage()
        {
            // Order defaults to 1 but PlayerLevelHint is 9; highestClearedStage must follow Order, not the hint.
            StageConfig stage = CreateStage("stage_hint", deployLimit: 3, playerLevelHint: 9,
                firstClearStardust: 100, repeatStardust: 10, stageOrder: 2);
            try
            {
                var runner = new GameSessionRunner(_service, stage, DeterministicRules());
                var player = new List<FormationEntry> { At(1, StrongPlayer) };
                GameSessionResult result = runner.Run(player, Team(At(1, WeakEnemy)), seed: 1);

                Assert.That(result.Status, Is.EqualTo(SessionStatus.Victory));
                SaveData loaded = _service.Load().Data;
                Assert.That(loaded.highestClearedStage, Is.EqualTo(2),
                    "highestClearedStage must use StageOrder (2), not PlayerLevelHint (9).");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }

        [Test]
        public void Run_ExplicitStageOrder_AdvancesHighestClearedStage()
        {
            StageConfig stage = CreateStage("stage_order7", deployLimit: 3, playerLevelHint: 1,
                firstClearStardust: 100, repeatStardust: 10, stageOrder: 7);
            try
            {
                var runner = new GameSessionRunner(_service, stage, DeterministicRules());
                var player = new List<FormationEntry> { At(1, StrongPlayer) };
                runner.Run(player, Team(At(1, WeakEnemy)), seed: 1);

                SaveData loaded = _service.Load().Data;
                Assert.That(loaded.highestClearedStage, Is.EqualTo(7));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }

        [Test]
        public void Run_DifferentSeed_CanChangeRetryOutcome()
        {
            // Equal-strength sides with damage variance produce seed-dependent outcomes; reusing the same
            // seed across retries would deterministically reproduce the same result. We assert the seed is
            // threaded into the battle (BattleStartedEvent.Seed) so retries can actually differ.
            var rules = new BattleRules(damageVariance: 0.5d, maxTurns: 4, maxDeployCount: 3);
            var player = new List<FormationEntry> { At(1, Unit("p", ElementType.Solar, 200, 40, 0, 50)) };
            var enemy = Team(At(1, Unit("e", ElementType.Astral, 200, 40, 0, 50)));

            GameSessionResult a = new GameSessionRunner(_service, _stage, rules).Run(player, enemy, seed: 11);
            GameSessionResult b = new GameSessionRunner(_service, _stage, rules).Run(player, enemy, seed: 12);

            Assert.That(a.Battle.Events.OfType<BattleStartedEvent>().First().Seed, Is.EqualTo(11));
            Assert.That(b.Battle.Events.OfType<BattleStartedEvent>().First().Seed, Is.EqualTo(12));
        }
    }
}
