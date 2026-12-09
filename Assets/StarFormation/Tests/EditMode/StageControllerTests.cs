using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Bridge;
using StarFormation.Config;
using StarFormation.Formation;
using StarFormation.Progress;
using StarFormation.Save;
using StarFormation.Session;
using UnityEngine;

namespace StarFormation.Tests
{
    public sealed class StageControllerTests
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
            _directory = Path.Combine(Path.GetTempPath(), "StarFormationBridgeTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _service = new SaveService(_directory);
            _stage = CreateStage("stage_01", deployLimit: 3, playerLevelHint: 1, firstClearStardust: 100, repeatStardust: 10);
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
            typeof(StageConfig).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }

        [Test]
        public void LoadOrInitialize_CreatesNewSaveAndRaisesStateChanged()
        {
            var controller = new StageController(_service, DeterministicRules());
            StageViewState captured = null;
            controller.StateChanged += s => captured = s;

            StageViewState state = controller.LoadOrInitialize();

            Assert.That(captured, Is.SameAs(state));
            Assert.That(state.LoadStatus, Is.EqualTo(SaveLoadStatus.CreatedNew));
            Assert.That(state.Stardust, Is.Zero);
            Assert.That(state.StageCompleted, Is.False);
            Assert.That(state.FormationSize, Is.Zero);
        }

        [Test]
        public void SelectStage_ComputesCounterHintAndDeployLimit()
        {
            var controller = new StageController(_service, DeterministicRules());
            controller.LoadOrInitialize();
            var player = new List<FormationEntry> { At(1, StrongPlayer), At(2, Unit("h2", ElementType.Astral, 100, 10, 0, 10)) };
            var enemy = Team(At(1, WeakEnemy)); // Lunar vanguard => Solar counters

            StageViewState state = controller.SelectStage(_stage, player, enemy);

            Assert.That(state.SelectedStageId, Is.EqualTo("stage_01"));
            Assert.That(state.EffectiveDeployLimit, Is.EqualTo(3));
            Assert.That(state.FormationSize, Is.EqualTo(2));
            Assert.That(state.PlacementStatus, Is.EqualTo(PlacementStatus.Ok));
            Assert.That(state.VanguardId, Is.EqualTo("dummy"));
            Assert.That(state.VanguardElement, Is.EqualTo(ElementType.Lunar));
            Assert.That(state.CounterElement, Is.EqualTo(ElementType.Solar));
            Assert.That(state.CounterUnitCount, Is.EqualTo(1));
        }

        [Test]
        public void SelectStage_WithoutEnemyTeam_ReturnsNullFormationHintWithoutThrowing()
        {
            var controller = new StageController(_service, DeterministicRules());
            controller.LoadOrInitialize();
            var player = new List<FormationEntry> { At(1, StrongPlayer) };

            StageViewState state = controller.SelectStage(_stage, player, null);

            Assert.That(state.SelectedStageId, Is.EqualTo("stage_01"));
            Assert.That(state.FormationSize, Is.Zero);
            Assert.That(state.EffectiveDeployLimit, Is.EqualTo(3));
        }

        [Test]
        public void StartBattle_Victory_UpdatesStardustAndRaisesStageResolved()
        {
            var controller = new StageController(_service, DeterministicRules());
            controller.LoadOrInitialize();
            GameSessionResult resolved = null;
            controller.StageResolved += r => resolved = r;

            var selection = new StageSelection(_stage,
                new List<FormationEntry> { At(1, StrongPlayer) }, Team(At(1, WeakEnemy)));
            GameSessionResult result = controller.StartBattle(selection, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.Victory));
            Assert.That(resolved, Is.SameAs(result));
            Assert.That(result.Settlement.State, Is.EqualTo(StageClearState.FirstCleared));

            // Controller refreshed its snapshot from disk after the persisted victory.
            Assert.That(controller.CurrentSave.stardust, Is.EqualTo(100));
            Assert.That(controller.CurrentSave.stages, Has.Count.EqualTo(1));
            Assert.That(controller.CurrentSave.stages[0].completed, Is.True);
        }

        [Test]
        public void StartBattle_Defeat_KeepsStardustAndMarksStageNotCompleted()
        {
            var controller = new StageController(_service, DeterministicRules());
            controller.LoadOrInitialize();
            var selection = new StageSelection(_stage,
                new List<FormationEntry> { At(1, WeakPlayer) }, Team(At(1, StrongEnemy)));
            StageViewState state = null;
            controller.StateChanged += s => state = s;

            GameSessionResult result = controller.StartBattle(selection, seed: 1);

            Assert.That(result.Status, Is.EqualTo(SessionStatus.Defeat));
            Assert.That(state, Is.Not.Null);
            Assert.That(state.Stardust, Is.Zero);
            Assert.That(state.StageCompleted, Is.False);
            Assert.That(File.Exists(_service.SavePath), Is.False);
        }

        [Test]
        public void StartBattle_DeployLimitExceeded_IsReportedWithoutPersisting()
        {
            StageConfig tight = CreateStage("stage_tight", deployLimit: 2, playerLevelHint: 1,
                firstClearStardust: 100, repeatStardust: 10);
            try
            {
                var controller = new StageController(_service, DeterministicRules());
                controller.LoadOrInitialize();
                var player = new List<FormationEntry>
                {
                    At(1, StrongPlayer),
                    At(2, Unit("h2", ElementType.Solar, 100, 10, 0, 10)),
                    At(3, Unit("h3", ElementType.Astral, 100, 10, 0, 10))
                };
                var selection = new StageSelection(tight, player, Team(At(1, WeakEnemy)));

                GameSessionResult result = controller.StartBattle(selection, seed: 1);

                Assert.That(result.Status, Is.EqualTo(SessionStatus.DeployLimitExceeded));
                Assert.That(File.Exists(_service.SavePath), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tight);
            }
        }

        [Test]
        public void StageSceneBridge_WiresControllerAndReturnsResult()
        {
            var go = new GameObject("bridge-test");
            try
            {
                var bridge = go.AddComponent<StageSceneBridge>();
                bridge.SetSaveService(_service);
                var bridgeStage = CreateStage("stage_scene", deployLimit: 3, playerLevelHint: 1,
                    firstClearStardust: 100, repeatStardust: 10);
                try
                {
                    typeof(StageSceneBridge)
                        .GetField("stage", BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(bridge, bridgeStage);

                    bridge.SetPlayerFormation(new List<FormationEntry> { At(1, StrongPlayer) });
                    bridge.SetEnemyTeam(Team(At(1, WeakEnemy)));

                    StageViewState pre = bridge.SelectStage();
                    Assert.That(pre.EffectiveDeployLimit, Is.EqualTo(3));
                    Assert.That(bridge.EffectiveDeployLimit(), Is.EqualTo(3));

                    GameSessionResult result = bridge.StartBattle();
                    Assert.That(result.Completed, Is.True);
                    Assert.That(bridge.LastResult, Is.SameAs(result));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(bridgeStage);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void StartBattle_DifferentSeed_ThreadsSeedIntoBattle()
        {
            var controller = new StageController(_service, DeterministicRules());
            controller.LoadOrInitialize();
            var selection = new StageSelection(_stage,
                new List<FormationEntry> { At(1, StrongPlayer) }, Team(At(1, WeakEnemy)));

            GameSessionResult first = controller.StartBattle(selection, seed: 21);
            GameSessionResult second = controller.StartBattle(selection, seed: 22);

            Assert.That(first.Battle.Events.OfType<BattleStartedEvent>().First().Seed, Is.EqualTo(21));
            Assert.That(second.Battle.Events.OfType<BattleStartedEvent>().First().Seed, Is.EqualTo(22));
        }
    }
}