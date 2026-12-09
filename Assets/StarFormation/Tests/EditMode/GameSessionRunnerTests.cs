using System;
using System.Collections.Generic;
using System.IO;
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
            int firstClearStardust, int repeatStardust)
        {
            var stage = ScriptableObject.CreateInstance<StageConfig>();
            SetField(stage, "id", id);
            SetField(stage, "deployLimit", deployLimit);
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
    }
}
