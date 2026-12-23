using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Stage;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T05 验收测试：3 关关卡状态机 StageManager 与 Boss 三阶段控制器 BossPhaseController。
    /// 覆盖 S01–S09、BP01–BP07 黄金真值表，以及边界值、异常路径、事件契约与只读封装。
    /// 仅依据任务包契约与公开接口编写，不依赖内部实现细节。
    /// </summary>
    [TestFixture]
    public class StageFlowAndBossTests
    {
        // ==================================================================
        // 测试替身
        // ==================================================================

        private sealed class StubCharacter : ICharacterBase
        {
            public string InstanceId { get; set; } = "stub";
            public RoleType RoleType { get; set; } = RoleType.Balanced;
            public TeamSide TeamSide { get; set; } = TeamSide.Enemy;
            public int SlotIndex { get; set; } = 1;
            public int Row => (SlotIndex - 1) / 3;
            public int Col => (SlotIndex - 1) % 3;
            public bool IsSlotLocked { get; set; }
            public int MaxHp { get; set; } = 100;
            public int CurrentHp { get; set; } = 100;
            public int Attack { get; set; } = 10;
            public int Defense { get; set; } = 0;
            public int Speed { get; set; } = 10;
            public bool IsAlive => CurrentHp > 0;

            public event Action<ICharacterBase, int, int> HpChanged { add { } remove { } }
            public event Action<ICharacterBase> Died { add { } remove { } }
            public event Action<ICharacterBase, int> Revived { add { } remove { } }
            public event Action<ICharacterBase> TurnStarted { add { } remove { } }
            public event Action<ICharacterBase> TurnEnded { add { } remove { } }
            public event Action<ICharacterBase, int, int> SlotChanged { add { } remove { } }

            public int TakeDamage(int amount)
            {
                int previousHp = CurrentHp;
                CurrentHp = Math.Max(0, CurrentHp - amount);
                return previousHp - CurrentHp;
            }

            public int Heal(int amount)
            {
                int previousHp = CurrentHp;
                CurrentHp = Math.Min(MaxHp, CurrentHp + amount);
                return CurrentHp - previousHp;
            }

            public int Revive(int hp)
            {
                if (IsAlive)
                {
                    return 0;
                }

                CurrentHp = Math.Max(1, Math.Min(MaxHp, hp));
                return CurrentHp;
            }

            public void ClampHp()
            {
            }

            public void SetSlotIndex(int slotIndex)
            {
                SlotIndex = slotIndex;
            }

            public void LockSlot()
            {
                IsSlotLocked = true;
            }

            public void OnTurnStart()
            {
            }

            public void OnTurnEnd()
            {
            }

            public void Cleanup()
            {
            }
        }

        private sealed class StubConfig : IGameConfig
        {
            public StubConfig(int totalStages)
            {
                TotalStages = totalStages;
            }

            public int Rows => 3;
            public int Cols => 3;
            public int MaxDeployedUnits => 5;
            public int TotalStages { get; }
            public int MaxRounds => 0;
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static ICharacterBase CreateBoss(int maxHp = 100, int currentHp = 100)
        {
            CharacterBase boss = new CharacterBase(
                RoleType.Balanced,
                TeamSide.Enemy,
                1,
                randomSource: null,
                instanceId: "Boss",
                maxHpOverride: maxHp,
                attackOverride: 10,
                defenseOverride: 0,
                speedOverride: 10);

            if (currentHp < maxHp)
            {
                boss.TakeDamage(maxHp - currentHp);
            }

            return boss;
        }

        private static StageManager CreateStageManager(int totalStages = 3)
        {
            return new StageManager(new GameConfig(totalStages: totalStages));
        }

        private static BossPhaseController CreatePhaseController(ICharacterBase boss)
        {
            return new BossPhaseController(boss);
        }

        // ==================================================================
        // 模型与契约
        // ==================================================================

        [Test]
        public void StageModels_EnumValues_MatchContract()
        {
            Assert.AreEqual(0, (int)StageState.Idle);
            Assert.AreEqual(1, (int)StageState.Stage1);
            Assert.AreEqual(2, (int)StageState.Stage2);
            Assert.AreEqual(3, (int)StageState.Stage3);
            Assert.AreEqual(4, (int)StageState.Win);
            Assert.AreEqual(5, (int)StageState.GameOver);

            Assert.AreEqual(1, (int)BossPhase.Phase1);
            Assert.AreEqual(2, (int)BossPhase.Phase2);
            Assert.AreEqual(3, (int)BossPhase.Phase3);
        }

        [Test]
        public void BossPhaseTransition_IsSealed_WithReadOnlyPayload()
        {
            Type type = typeof(BossPhaseTransition);
            Assert.IsTrue(type.IsSealed, "BossPhaseTransition 应为 sealed。");

            BossPhaseTransition transition = new BossPhaseTransition(BossPhase.Phase1, BossPhase.Phase3, 20);
            Assert.AreEqual(BossPhase.Phase1, transition.From);
            Assert.AreEqual(BossPhase.Phase3, transition.To);
            Assert.AreEqual(20, transition.HpPercent);

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(
                    property.GetSetMethod(false),
                    "BossPhaseTransition 属性不应有公开 setter: " + property.Name);
            }
        }

        [Test]
        public void StageTypes_AreSealed_WithPrivateInstanceFieldsAndNoPublicSetters()
        {
            foreach (Type type in new[] { typeof(StageManager), typeof(BossPhaseController) })
            {
                Assert.IsTrue(type.IsSealed, type.Name + " 应为 sealed。");

                const BindingFlags fieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (FieldInfo field in type.GetFields(fieldFlags))
                {
                    Assert.IsTrue(field.IsPrivate, type.Name + " 实例字段必须为 private: " + field.Name);
                }

                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    Assert.IsNull(
                        property.GetSetMethod(false),
                        type.Name + " 属性不应有公开 setter: " + property.Name);
                }
            }
        }

        [Test]
        public void StageTypes_ResideInCoreAssembly_WithoutUnityEngineReferences()
        {
            Assembly coreAssembly = typeof(StageManager).Assembly;

            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);
            Assert.AreSame(coreAssembly, typeof(BossPhaseController).Assembly);
            Assert.AreSame(coreAssembly, typeof(StageState).Assembly);

            string[] offending = coreAssembly
                .GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(name => name.StartsWith("UnityEngine", StringComparison.Ordinal)
                    || name.StartsWith("UnityEditor", StringComparison.Ordinal))
                .ToArray();

            CollectionAssert.IsEmpty(offending, "StarGrid.Core 不应引用 UnityEngine/UnityEditor: " + string.Join(", ", offending));
        }

        // ==================================================================
        // StageManager：S01–S09
        // ==================================================================

        [Test]
        public void S01_NewStageManager_DefaultsToIdleWithStageIndexZero()
        {
            StageManager manager = new StageManager();

            Assert.AreEqual(StageState.Idle, manager.CurrentState);
            Assert.AreEqual(0, manager.CurrentStageIndex);
        }

        [Test]
        public void S01_NullConfig_FallsBackToGameConfigDefault_WithThreeStages()
        {
            StageManager manager = new StageManager(null);

            Assert.AreEqual(StageState.Idle, manager.CurrentState);
            Assert.AreEqual(0, manager.CurrentStageIndex);

            manager.StartRun();
            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);

            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            Assert.AreEqual(StageState.Stage2, manager.CurrentState);
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            Assert.AreEqual(StageState.Stage3, manager.CurrentState);
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            Assert.AreEqual(StageState.Win, manager.CurrentState);
            Assert.AreEqual(3, manager.CurrentStageIndex);
        }

        [Test]
        public void S02_StartRun_FromIdle_EntersStage1_AndRaisesStateChanged()
        {
            StageManager manager = CreateStageManager();
            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            manager.StartRun();

            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);
            CollectionAssert.AreEqual(new[] { "Idle->Stage1" }, events);
        }

        [Test]
        public void S03_Stage1_PlayerWin_AdvancesToStage2()
        {
            StageManager manager = CreateStageManager();
            manager.StartRun();

            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            StageState result = manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            Assert.AreEqual(StageState.Stage2, result);
            Assert.AreEqual(StageState.Stage2, manager.CurrentState);
            Assert.AreEqual(2, manager.CurrentStageIndex);
            CollectionAssert.AreEqual(new[] { "Stage1->Stage2" }, events);
        }

        [Test]
        public void S04_Stage2_PlayerWin_AdvancesToStage3()
        {
            StageManager manager = CreateStageManager();
            manager.StartRun();
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            StageState result = manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            Assert.AreEqual(StageState.Stage3, result);
            Assert.AreEqual(StageState.Stage3, manager.CurrentState);
            Assert.AreEqual(3, manager.CurrentStageIndex);
            CollectionAssert.AreEqual(new[] { "Stage2->Stage3" }, events);
        }

        [Test]
        public void S05_Stage3_PlayerWin_EntersWin_AndKeepsFinalStageIndex()
        {
            StageManager manager = CreateStageManager();
            AdvanceToStage3(manager);

            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            StageState result = manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            Assert.AreEqual(StageState.Win, result);
            Assert.AreEqual(StageState.Win, manager.CurrentState);
            Assert.AreEqual(3, manager.CurrentStageIndex, "终局应保留最后关号。");
            CollectionAssert.AreEqual(new[] { "Stage3->Win" }, events);
        }

        [TestCase(1, BattleOutcome.EnemyWin)]
        [TestCase(1, BattleOutcome.MaxRoundsReached)]
        [TestCase(2, BattleOutcome.EnemyWin)]
        [TestCase(2, BattleOutcome.MaxRoundsReached)]
        [TestCase(3, BattleOutcome.EnemyWin)]
        [TestCase(3, BattleOutcome.MaxRoundsReached)]
        public void S06_EnemyWinOrMaxRoundsReached_FromAnyStage_EntersGameOver(
            int stageIndex,
            BattleOutcome outcome)
        {
            StageManager manager = CreateStageManager();
            AdvanceToStage(manager, stageIndex);

            StageState expectedState = (StageState)stageIndex;
            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            StageState result = manager.AdvanceAfterBattle(outcome);

            Assert.AreEqual(StageState.GameOver, result);
            Assert.AreEqual(StageState.GameOver, manager.CurrentState);
            Assert.AreEqual(stageIndex, manager.CurrentStageIndex, "GameOver 应保留失败时所在关号。");
            CollectionAssert.AreEqual(new[] { expectedState + "->GameOver" }, events);
        }

        [Test]
        public void S07_Stage1_AdvanceWithOngoing_Throws_AndKeepsStateUnchanged()
        {
            StageManager manager = CreateStageManager();
            manager.StartRun();

            int eventCount = 0;
            manager.StateChanged += (_, __) => eventCount++;

            Assert.Throws<InvalidOperationException>(
                () => manager.AdvanceAfterBattle(BattleOutcome.Ongoing));

            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);
            Assert.AreEqual(0, eventCount, "异常路径不得触发 StateChanged。");
        }

        [Test]
        public void S08_NonStageStates_AdvanceAfterBattle_Throws()
        {
            // Idle
            StageManager idleManager = CreateStageManager();
            AssertIdleStateAfterThrownAdvance(idleManager, StageState.Idle, 0);

            // Win
            StageManager winManager = CreateStageManager();
            AdvanceToStage3(winManager);
            winManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            Assert.AreEqual(StageState.Win, winManager.CurrentState);
            Assert.Throws<InvalidOperationException>(
                () => winManager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(StageState.Win, winManager.CurrentState);
            Assert.AreEqual(3, winManager.CurrentStageIndex);

            // GameOver
            StageManager gameOverManager = CreateStageManager();
            gameOverManager.StartRun();
            gameOverManager.AdvanceAfterBattle(BattleOutcome.EnemyWin);
            Assert.AreEqual(StageState.GameOver, gameOverManager.CurrentState);
            Assert.Throws<InvalidOperationException>(
                () => gameOverManager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(StageState.GameOver, gameOverManager.CurrentState);
            Assert.AreEqual(1, gameOverManager.CurrentStageIndex);
        }

        [TestCase(StageState.Win)]
        [TestCase(StageState.GameOver)]
        public void S09_AfterTerminalState_StartRun_ResetsToStage1(StageState terminalState)
        {
            StageManager manager = CreateStageManager();
            if (terminalState == StageState.Win)
            {
                AdvanceToStage3(manager);
                manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            }
            else
            {
                manager.StartRun();
                manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
                manager.AdvanceAfterBattle(BattleOutcome.EnemyWin);
            }

            Assert.AreEqual(terminalState, manager.CurrentState);

            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            manager.StartRun();

            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);
            CollectionAssert.AreEqual(new[] { terminalState + "->Stage1" }, events);
        }

        [TestCase(StageState.Stage1)]
        [TestCase(StageState.Stage2)]
        [TestCase(StageState.Stage3)]
        public void StartRun_WhileInStage_ThrowsInvalidOperationException(StageState stageState)
        {
            StageManager manager = CreateStageManager();
            AdvanceToStage(manager, (int)stageState);

            int eventCount = 0;
            manager.StateChanged += (_, __) => eventCount++;

            Assert.Throws<InvalidOperationException>(() => manager.StartRun());
            Assert.AreEqual(stageState, manager.CurrentState);
            Assert.AreEqual((int)stageState, manager.CurrentStageIndex);
            Assert.AreEqual(0, eventCount);
        }

        [Test]
        public void AdvanceAfterBattle_UndefinedOutcome_ThrowsArgumentOutOfRangeException()
        {
            StageManager manager = CreateStageManager();
            manager.StartRun();

            Assert.Throws<ArgumentOutOfRangeException>(
                () => manager.AdvanceAfterBattle((BattleOutcome)99));

            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);
        }

        [Test]
        public void FullRun_StateChangedSequence_IsExact()
        {
            StageManager manager = CreateStageManager();
            List<string> events = new List<string>();
            manager.StateChanged += (from, to) => events.Add(from + "->" + to);

            manager.StartRun();
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            CollectionAssert.AreEqual(
                new[]
                {
                    "Idle->Stage1",
                    "Stage1->Stage2",
                    "Stage2->Stage3",
                    "Stage3->Win"
                },
                events);
            Assert.AreEqual(StageState.Win, manager.CurrentState);
            Assert.AreEqual(3, manager.CurrentStageIndex);
        }

        [Test]
        public void StartRun_AfterGameOver_CanReplayWholeRunToWin()
        {
            StageManager manager = CreateStageManager();
            manager.StartRun();
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            manager.AdvanceAfterBattle(BattleOutcome.MaxRoundsReached);
            Assert.AreEqual(StageState.GameOver, manager.CurrentState);
            Assert.AreEqual(2, manager.CurrentStageIndex);

            manager.StartRun();
            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);

            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            Assert.AreEqual(StageState.Win, manager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(3, manager.CurrentStageIndex);
        }

        [Test]
        public void StartRun_TotalStagesOne_PlayerWinEntersWinDirectly()
        {
            StageManager manager = CreateStageManager(totalStages: 1);
            manager.StartRun();

            Assert.AreEqual(StageState.Stage1, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);

            StageState result = manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);

            Assert.AreEqual(StageState.Win, result);
            Assert.AreEqual(StageState.Win, manager.CurrentState);
            Assert.AreEqual(1, manager.CurrentStageIndex);
        }

        [Test]
        public void StartRun_TotalStagesTwo_EndsAtStage2ThenWin()
        {
            StageManager manager = CreateStageManager(totalStages: 2);
            manager.StartRun();

            Assert.AreEqual(StageState.Stage2, manager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(2, manager.CurrentStageIndex);

            Assert.AreEqual(StageState.Win, manager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(2, manager.CurrentStageIndex);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(4)]
        [TestCase(99)]
        public void StartRun_UnsupportedTotalStages_ThrowsInvalidOperationException(int totalStages)
        {
            StageManager manager = new StageManager(new StubConfig(totalStages));

            Assert.Throws<InvalidOperationException>(() => manager.StartRun());
            Assert.AreEqual(StageState.Idle, manager.CurrentState);
            Assert.AreEqual(0, manager.CurrentStageIndex);
        }

        [Test]
        public void StartRun_AfterFailedStart_DueToInvalidConfig_DoesNotRaiseEvent()
        {
            StageManager manager = new StageManager(new StubConfig(5));
            int eventCount = 0;
            manager.StateChanged += (_, __) => eventCount++;

            Assert.Throws<InvalidOperationException>(() => manager.StartRun());
            Assert.AreEqual(0, eventCount);
        }

        // ==================================================================
        // BossPhaseController：构造与基础契约
        // ==================================================================

        [Test]
        public void BossPhaseController_NullBoss_ThrowsArgumentNullException()
        {
            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => new BossPhaseController(null));
            Assert.AreEqual("boss", ex.ParamName);
        }

        [Test]
        public void BossPhaseController_InitialState_IsPhase1WithZeroStacks()
        {
            BossPhaseController controller = CreatePhaseController(CreateBoss(100, 100));

            Assert.AreEqual(BossPhase.Phase1, controller.CurrentPhase);
            Assert.AreEqual(0, controller.OverloadStacks);
        }

        // ==================================================================
        // BossPhaseController：BP01–BP04 阶段判定
        // ==================================================================

        [Test]
        public void BP01_BossAtFullHp_EvaluatesPhase1_WithoutPhaseChangedEvent()
        {
            ICharacterBase boss = CreateBoss(100, 100);
            BossPhaseController controller = CreatePhaseController(boss);
            List<BossPhaseTransition> transitions = new List<BossPhaseTransition>();
            controller.PhaseChanged += t => transitions.Add(t);

            BossPhase phase = controller.EvaluatePhase();

            Assert.AreEqual(BossPhase.Phase1, phase);
            Assert.AreEqual(BossPhase.Phase1, controller.CurrentPhase);
            Assert.AreEqual(0, transitions.Count, "初始即为 Phase1，不应触发 PhaseChanged。");
        }

        [Test]
        public void BP02_BossAt66Of100_EvaluatesPhase2_AndRaisesPhase1ToPhase2()
        {
            ICharacterBase boss = CreateBoss(100, 66);
            BossPhaseController controller = CreatePhaseController(boss);
            List<BossPhaseTransition> transitions = new List<BossPhaseTransition>();
            controller.PhaseChanged += t => transitions.Add(t);

            BossPhase phase = controller.EvaluatePhase();

            Assert.AreEqual(BossPhase.Phase2, phase);
            Assert.AreEqual(BossPhase.Phase2, controller.CurrentPhase);
            Assert.AreEqual(1, transitions.Count);
            Assert.AreEqual(BossPhase.Phase1, transitions[0].From);
            Assert.AreEqual(BossPhase.Phase2, transitions[0].To);
            Assert.AreEqual(66, transitions[0].HpPercent);
        }

        [Test]
        public void BP03_BossDropsFromPhase2To33Of100_EvaluatesPhase3_AndRaisesPhase2ToPhase3()
        {
            ICharacterBase boss = CreateBoss(100, 50);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
            Assert.AreEqual(BossPhase.Phase2, controller.CurrentPhase);

            boss.TakeDamage(17); // 50 -> 33
            Assert.AreEqual(33, boss.CurrentHp);

            List<BossPhaseTransition> transitions = new List<BossPhaseTransition>();
            controller.PhaseChanged += t => transitions.Add(t);

            BossPhase phase = controller.EvaluatePhase();

            Assert.AreEqual(BossPhase.Phase3, phase);
            Assert.AreEqual(BossPhase.Phase3, controller.CurrentPhase);
            Assert.AreEqual(1, transitions.Count);
            Assert.AreEqual(BossPhase.Phase2, transitions[0].From);
            Assert.AreEqual(BossPhase.Phase3, transitions[0].To);
            Assert.AreEqual(33, transitions[0].HpPercent);
        }

        [Test]
        public void BP04_BossDropsFrom100To20_LeapsDirectlyToPhase3_WithSingleTransition()
        {
            ICharacterBase boss = CreateBoss(100, 100);
            BossPhaseController controller = CreatePhaseController(boss);

            Assert.AreEqual(BossPhase.Phase1, controller.EvaluatePhase());

            List<BossPhaseTransition> transitions = new List<BossPhaseTransition>();
            controller.PhaseChanged += t => transitions.Add(t);

            boss.TakeDamage(80);
            Assert.AreEqual(20, boss.CurrentHp);

            BossPhase phase = controller.EvaluatePhase();

            Assert.AreEqual(BossPhase.Phase3, phase);
            Assert.AreEqual(BossPhase.Phase3, controller.CurrentPhase);
            Assert.AreEqual(1, transitions.Count, "大额掉血只应触发一次 P1→P3。");
            Assert.AreEqual(BossPhase.Phase1, transitions[0].From);
            Assert.AreEqual(BossPhase.Phase3, transitions[0].To);
            Assert.AreEqual(20, transitions[0].HpPercent);
        }

        [TestCase(100, 100, BossPhase.Phase1)]
        [TestCase(100, 67, BossPhase.Phase1)]
        [TestCase(100, 66, BossPhase.Phase2)]
        [TestCase(100, 50, BossPhase.Phase2)]
        [TestCase(100, 34, BossPhase.Phase2)]
        [TestCase(100, 33, BossPhase.Phase3)]
        [TestCase(100, 1, BossPhase.Phase3)]
        [TestCase(100, 0, BossPhase.Phase3)]
        [TestCase(200, 134, BossPhase.Phase1)]
        [TestCase(200, 132, BossPhase.Phase2)]
        [TestCase(200, 68, BossPhase.Phase2)]
        [TestCase(200, 66, BossPhase.Phase3)]
        public void EvaluatePhase_ThresholdBoundaries_ResolveExpectedPhase(
            int maxHp,
            int currentHp,
            BossPhase expected)
        {
            ICharacterBase boss = CreateBoss(maxHp, currentHp);
            BossPhaseController controller = CreatePhaseController(boss);

            Assert.AreEqual(expected, controller.EvaluatePhase());
            Assert.AreEqual(expected, controller.CurrentPhase);
        }

        [Test]
        public void EvaluatePhase_RepeatedCallsInSamePhase_DoNotRaiseDuplicateEvents()
        {
            ICharacterBase boss = CreateBoss(100, 66);
            BossPhaseController controller = CreatePhaseController(boss);
            int eventCount = 0;
            controller.PhaseChanged += _ => eventCount++;

            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());

            Assert.AreEqual(1, eventCount);
        }

        [Test]
        public void EvaluatePhase_BossWithZeroOrNegativeMaxHp_TreatsRatioAsZero_AndEntersPhase3()
        {
            StubCharacter zeroMax = new StubCharacter { MaxHp = 0, CurrentHp = 0 };
            BossPhaseController zeroMaxController = CreatePhaseController(zeroMax);
            Assert.AreEqual(BossPhase.Phase3, zeroMaxController.EvaluatePhase());

            StubCharacter negativeMax = new StubCharacter { MaxHp = -10, CurrentHp = -10 };
            BossPhaseController negativeMaxController = CreatePhaseController(negativeMax);
            Assert.AreEqual(BossPhase.Phase3, negativeMaxController.EvaluatePhase());
        }

        [Test]
        public void EvaluatePhase_PhaseTransition_HpPercentIsClampedToZeroHundred()
        {
            StubCharacter overMax = new StubCharacter { MaxHp = 100, CurrentHp = 150 };
            BossPhaseController controller = CreatePhaseController(overMax);
            Assert.AreEqual(BossPhase.Phase1, controller.EvaluatePhase());

            // 先降到 Phase2 再观察 HpPercent 的钳制上界（构造 CurrentHp 超上限不现实，
            // 但通过负 HP 验证下界钳制）。
            StubCharacter negativeHp = new StubCharacter { MaxHp = 100, CurrentHp = -50 };
            BossPhaseController negativeController = CreatePhaseController(negativeHp);
            List<BossPhaseTransition> transitions = new List<BossPhaseTransition>();
            negativeController.PhaseChanged += t => transitions.Add(t);
            Assert.AreEqual(BossPhase.Phase3, negativeController.EvaluatePhase());
            Assert.AreEqual(0, transitions[0].HpPercent);
        }

        // ==================================================================
        // BossPhaseController：BP05 相位偏移闪避
        // ==================================================================

        [Test]
        public void BP05_Phase2_DodgeActiveOnlyOnPositiveEvenRounds()
        {
            ICharacterBase boss = CreateBoss(100, 50);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());

            Assert.AreEqual(false, controller.IsPhaseShiftDodgeActive(0));
            Assert.AreEqual(false, controller.IsPhaseShiftDodgeActive(1));
            Assert.AreEqual(true, controller.IsPhaseShiftDodgeActive(2));
            Assert.AreEqual(false, controller.IsPhaseShiftDodgeActive(3));
            Assert.AreEqual(true, controller.IsPhaseShiftDodgeActive(4));
        }

        [TestCase(-4)]
        [TestCase(-2)]
        [TestCase(-1)]
        [TestCase(5)]
        [TestCase(7)]
        public void PhaseShiftDodge_Phase2_NegativeOrOddRounds_ReturnFalse(int roundIndex)
        {
            ICharacterBase boss = CreateBoss(100, 50);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());

            Assert.AreEqual(false, controller.IsPhaseShiftDodgeActive(roundIndex));
        }

        [Test]
        public void PhaseShiftDodge_OutsidePhase2_AlwaysFalse_EvenOnEvenRounds()
        {
            BossPhaseController phase1Controller = CreatePhaseController(CreateBoss(100, 100));
            Assert.AreEqual(BossPhase.Phase1, phase1Controller.CurrentPhase);
            Assert.AreEqual(false, phase1Controller.IsPhaseShiftDodgeActive(2));
            Assert.AreEqual(false, phase1Controller.IsPhaseShiftDodgeActive(4));

            BossPhaseController phase3Controller = CreatePhaseController(CreateBoss(100, 20));
            Assert.AreEqual(BossPhase.Phase3, phase3Controller.EvaluatePhase());
            Assert.AreEqual(false, phase3Controller.IsPhaseShiftDodgeActive(2));
            Assert.AreEqual(false, phase3Controller.IsPhaseShiftDodgeActive(4));
        }

        [Test]
        public void PhaseShiftDodge_DeactivatesAfterLeavingPhase2()
        {
            ICharacterBase boss = CreateBoss(100, 50);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
            Assert.AreEqual(true, controller.IsPhaseShiftDodgeActive(2));

            boss.TakeDamage(30); // 50 -> 20，进入 Phase3
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());
            Assert.AreEqual(false, controller.IsPhaseShiftDodgeActive(2));
        }

        // ==================================================================
        // BossPhaseController：BP06–BP07 过载叠层与跳伤
        // ==================================================================

        [Test]
        public void BP06_Phase3_OverloadStacksIncrement_AndTickDamageScalesWithStacks()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            ICharacterBase target = CreateBoss(100, 100);

            Assert.AreEqual(5, controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(1, controller.OverloadStacks);
            Assert.AreEqual(100, target.CurrentHp, "跳伤计算不得暗改目标 HP。");

            Assert.AreEqual(10, controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(2, controller.OverloadStacks);
            Assert.AreEqual(100, target.CurrentHp, "跳伤计算不得暗改目标 HP。");
        }

        [Test]
        public void BP07_Phase1OrPhase2_OverloadReturnsZero_AndNeverStacks()
        {
            ICharacterBase target = CreateBoss(100, 100);

            BossPhaseController phase1Controller = CreatePhaseController(CreateBoss(100, 100));
            Assert.AreEqual(BossPhase.Phase1, phase1Controller.CurrentPhase);
            Assert.AreEqual(0, phase1Controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(0, phase1Controller.OverloadStacks);
            Assert.AreEqual(0, phase1Controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(0, phase1Controller.OverloadStacks);

            BossPhaseController phase2Controller = CreatePhaseController(CreateBoss(100, 66));
            Assert.AreEqual(BossPhase.Phase2, phase2Controller.EvaluatePhase());
            Assert.AreEqual(0, phase2Controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(0, phase2Controller.OverloadStacks);
            Assert.AreEqual(0, phase2Controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(0, phase2Controller.OverloadStacks);
            Assert.AreEqual(BossPhase.Phase1, phase1Controller.CurrentPhase);
            Assert.AreEqual(BossPhase.Phase2, phase2Controller.CurrentPhase);
        }

        [Test]
        public void Phase3_Overload_NullTarget_ThrowsArgumentNullException_WithoutStacking()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => controller.AdvanceOverloadAndComputeTickDamage(null));

            Assert.AreEqual("target", ex.ParamName);
            Assert.AreEqual(0, controller.OverloadStacks, "空目标异常不得已叠加层数。");
        }

        [Test]
        public void Phase3_Overload_TargetWithNonPositiveMaxHp_ReturnsZero_ButStillStacks()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            StubCharacter zeroMaxTarget = new StubCharacter { MaxHp = 0, CurrentHp = 0 };
            Assert.AreEqual(0, controller.AdvanceOverloadAndComputeTickDamage(zeroMaxTarget));
            Assert.AreEqual(1, controller.OverloadStacks);
            Assert.AreEqual(0, controller.AdvanceOverloadAndComputeTickDamage(zeroMaxTarget));
            Assert.AreEqual(2, controller.OverloadStacks);
        }

        [Test]
        public void Phase3_Overload_IntOverflow_IsSaturatedToIntMaxValue()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            StubCharacter hugeTarget = new StubCharacter { MaxHp = int.MaxValue, CurrentHp = int.MaxValue };
            int previous = 0;
            for (int i = 0; i < 30; i++)
            {
                int damage = controller.AdvanceOverloadAndComputeTickDamage(hugeTarget);
                Assert.GreaterOrEqual(damage, 0, "跳伤不得为负（溢出保护）。");
                Assert.GreaterOrEqual(damage, previous, "跳伤应随层数单调不减。");
                previous = damage;
            }

            Assert.AreEqual(30, controller.OverloadStacks);
            Assert.AreEqual(int.MaxValue, previous);
        }

        [Test]
        public void Phase3_Overload_TransitionFromPhase2_StacksStartFromZeroAndContinue()
        {
            ICharacterBase boss = CreateBoss(100, 66);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());

            ICharacterBase target = CreateBoss(100, 100);
            Assert.AreEqual(0, controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(0, controller.OverloadStacks);

            boss.TakeDamage(46); // 66 -> 20
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            Assert.AreEqual(5, controller.AdvanceOverloadAndComputeTickDamage(target));
            Assert.AreEqual(1, controller.OverloadStacks);
        }

        // ==================================================================
        // T06.5：P3 过载“叠层 / 纯查询算伤”拆耦契约
        // ==================================================================

        [Test]
        public void Phase3_AdvanceOverloadStackOnce_ComputeOverloadTickDamage_PerTargetMaxHp_IsPureQuery()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            StubCharacter[] targets =
            {
                new StubCharacter { MaxHp = 20, CurrentHp = 20 },
                new StubCharacter { MaxHp = 80, CurrentHp = 80 },
                new StubCharacter { MaxHp = 100, CurrentHp = 100 },
                new StubCharacter { MaxHp = 160, CurrentHp = 160 },
                new StubCharacter { MaxHp = 300, CurrentHp = 300 }
            };
            int[] expectedDamages = { 1, 4, 5, 8, 15 };

            // 叠层前纯查询应返回 0，且不得自行叠层。
            Assert.AreEqual(0, controller.ComputeOverloadTickDamage(targets[0]));
            Assert.AreEqual(0, controller.OverloadStacks);

            // 单回合仅调用 1 次叠层。
            Assert.AreEqual(1, controller.AdvanceOverloadStack());
            Assert.AreEqual(1, controller.OverloadStacks);

            for (int i = 0; i < targets.Length; i++)
            {
                int damage = controller.ComputeOverloadTickDamage(targets[i]);
                Assert.AreEqual(
                    expectedDamages[i],
                    damage,
                    "目标 MaxHp=" + targets[i].MaxHp + " 时 1 层过载跳伤应为其 MaxHp 的 5%。");
                Assert.AreEqual(targets[i].MaxHp, targets[i].CurrentHp, "纯查询不得暗改目标 HP。");
                Assert.AreEqual(1, controller.OverloadStacks, "对第 " + (i + 1) + " 个目标查询后层数必须保持 1。");
            }

            // 第二轮重复查询仍保持 1 层且结果不变，证明是无副作用的纯查询。
            for (int i = 0; i < targets.Length; i++)
            {
                Assert.AreEqual(expectedDamages[i], controller.ComputeOverloadTickDamage(targets[i]));
                Assert.AreEqual(1, controller.OverloadStacks);
            }
        }

        [Test]
        public void ComputeOverloadTickDamage_NullTarget_ThrowsArgumentNullException_WithoutStacking()
        {
            ICharacterBase boss = CreateBoss(100, 20);
            BossPhaseController controller = CreatePhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => controller.ComputeOverloadTickDamage(null));
            Assert.AreEqual("target", ex.ParamName);
            Assert.AreEqual(0, controller.OverloadStacks, "纯查询抛异常时不得叠层。");

            controller.AdvanceOverloadStack();
            Assert.Throws<ArgumentNullException>(() => controller.ComputeOverloadTickDamage(null));
            Assert.AreEqual(1, controller.OverloadStacks, "已有层数不得因纯查询异常而变化。");
        }

        [Test]
        public void ComputeOverloadTickDamage_OutsidePhase3_OrZeroStackOrNonPositiveMaxHp_ReturnsZero()
        {
            StubCharacter target = new StubCharacter { MaxHp = 100, CurrentHp = 100 };

            // Phase1：直接调用两个拆分 API 均不得叠层。
            BossPhaseController phase1Controller = CreatePhaseController(CreateBoss(100, 100));
            Assert.AreEqual(BossPhase.Phase1, phase1Controller.CurrentPhase);
            Assert.AreEqual(0, phase1Controller.AdvanceOverloadStack());
            Assert.AreEqual(0, phase1Controller.OverloadStacks);
            Assert.AreEqual(0, phase1Controller.AdvanceOverloadStack());
            Assert.AreEqual(0, phase1Controller.OverloadStacks, "Phase1 不得叠层。");
            Assert.AreEqual(0, phase1Controller.ComputeOverloadTickDamage(target));
            Assert.AreEqual(0, phase1Controller.OverloadStacks);

            // Phase2：同样不得叠层。
            BossPhaseController phase2Controller = CreatePhaseController(CreateBoss(100, 66));
            Assert.AreEqual(BossPhase.Phase2, phase2Controller.EvaluatePhase());
            Assert.AreEqual(0, phase2Controller.AdvanceOverloadStack());
            Assert.AreEqual(0, phase2Controller.OverloadStacks);
            Assert.AreEqual(0, phase2Controller.AdvanceOverloadStack());
            Assert.AreEqual(0, phase2Controller.OverloadStacks, "Phase2 不得叠层。");
            Assert.AreEqual(0, phase2Controller.ComputeOverloadTickDamage(target));
            Assert.AreEqual(0, phase2Controller.OverloadStacks);

            // Phase3：尚未叠层时返回 0；MaxHp <= 0 时返回 0 且不改变层数。
            BossPhaseController phase3Controller = CreatePhaseController(CreateBoss(100, 20));
            Assert.AreEqual(BossPhase.Phase3, phase3Controller.EvaluatePhase());
            Assert.AreEqual(0, phase3Controller.ComputeOverloadTickDamage(target));
            Assert.AreEqual(0, phase3Controller.OverloadStacks);

            phase3Controller.AdvanceOverloadStack();
            StubCharacter zeroMaxTarget = new StubCharacter { MaxHp = 0, CurrentHp = 0 };
            Assert.AreEqual(0, phase3Controller.ComputeOverloadTickDamage(zeroMaxTarget));
            Assert.AreEqual(1, phase3Controller.OverloadStacks, "MaxHp<=0 的纯查询不得改变层数。");
        }

        // ==================================================================
        // 辅助流程方法
        // ==================================================================

        private static void AdvanceToStage(StageManager manager, int stageIndex)
        {
            if (stageIndex < 1 || stageIndex > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(stageIndex));
            }

            manager.StartRun();
            for (int i = 1; i < stageIndex; i++)
            {
                manager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
            }
        }

        private static void AdvanceToStage3(StageManager manager)
        {
            AdvanceToStage(manager, 3);
        }

        private static void AssertIdleStateAfterThrownAdvance(StageManager manager, StageState expectedState, int expectedStageIndex)
        {
            Assert.AreEqual(expectedState, manager.CurrentState);
            Assert.AreEqual(expectedStageIndex, manager.CurrentStageIndex);
            Assert.Throws<InvalidOperationException>(
                () => manager.AdvanceAfterBattle(BattleOutcome.PlayerWin));
            Assert.AreEqual(expectedState, manager.CurrentState);
            Assert.AreEqual(expectedStageIndex, manager.CurrentStageIndex);
        }
    }
}
