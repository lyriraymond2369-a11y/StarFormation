using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T04 验收测试：战斗调度器与伤害结算管线 BattlePipeline。
    /// 覆盖 B01–B14 黄金真值表、输入校验与异常安全、只读封装、事件时序、
    /// 依赖注入、双轨计数与固定种子 200 场随机战斗不变量。
    /// 仅依据任务包契约与公开接口编写，不依赖内部实现细节。
    /// </summary>
    [TestFixture]
    public class BattlePipelineTests
    {
        // ==================================================================
        // 测试替身：越界槽位 / 空白 InstanceId / 非法配置 / 自定义依赖
        // ==================================================================

        private sealed class StubCharacter : ICharacterBase
        {
            public string InstanceId { get; set; } = "stub";
            public RoleType RoleType { get; set; } = RoleType.Balanced;
            public TeamSide TeamSide { get; set; } = TeamSide.Player;
            public int SlotIndex { get; set; } = 1;
            public int Row => (SlotIndex - 1) / 3;
            public int Col => (SlotIndex - 1) % 3;
            public bool IsSlotLocked { get; set; }
            public int MaxHp { get; set; } = 100;
            public int CurrentHp { get; set; } = 100;
            public int Attack { get; set; } = 10;
            public int Defense { get; set; } = 0;
            public int Speed { get; set; } = 10;
            public bool IsAlive { get; set; } = true;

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
                IsAlive = true;
                return CurrentHp;
            }

            public void ClampHp()
            {
                if (CurrentHp < 0)
                {
                    CurrentHp = 0;
                }
                else if (CurrentHp > MaxHp)
                {
                    CurrentHp = MaxHp;
                }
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

        private sealed class FixedDamageCalculator : IDamageCalculator
        {
            public FixedDamageCalculator(int damage)
            {
                Damage = damage;
            }

            public int Damage { get; }

            public int CallCount { get; private set; }

            public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
            {
                CallCount++;
                return Damage;
            }
        }

        /// <summary>
        /// 与默认 T03 索敌器相反的测试实现：选合法敌方中 SlotIndex 最大者。
        /// </summary>
        private sealed class HighestSlotTargetSelector : ITargetSelector
        {
            public int CallCount { get; private set; }

            public ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates)
            {
                CallCount++;
                ICharacterBase best = null;
                if (attacker == null || candidates == null)
                {
                    return null;
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    ICharacterBase candidate = candidates[i];
                    if (candidate == null
                        || candidate.TeamSide == attacker.TeamSide
                        || !candidate.IsAlive
                        || candidate.CurrentHp <= 0
                        || candidate.SlotIndex < 1
                        || candidate.SlotIndex > 9)
                    {
                        continue;
                    }

                    if (best == null || candidate.SlotIndex > best.SlotIndex)
                    {
                        best = candidate;
                    }
                }

                return best;
            }

            public bool TrySelectTarget(
                ICharacterBase attacker,
                IReadOnlyList<ICharacterBase> candidates,
                out ICharacterBase target)
            {
                target = SelectTarget(attacker, candidates);
                return target != null;
            }
        }

        /// <summary>
        /// 不校验攻击者存活状态的索敌器：按候选列表顺序返回首个合法敌方。
        /// 用于验证 BattlePipeline 自身的出手前 IsAlive 二次检查。
        /// </summary>
        private sealed class FirstLegalTargetSelector : ITargetSelector
        {
            public int CallCount { get; private set; }

            public ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates)
            {
                CallCount++;
                if (attacker == null || candidates == null)
                {
                    return null;
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    ICharacterBase candidate = candidates[i];
                    if (candidate != null
                        && candidate.TeamSide != attacker.TeamSide
                        && candidate.IsAlive
                        && candidate.CurrentHp > 0)
                    {
                        return candidate;
                    }
                }

                return null;
            }

            public bool TrySelectTarget(
                ICharacterBase attacker,
                IReadOnlyList<ICharacterBase> candidates,
                out ICharacterBase target)
            {
                target = SelectTarget(attacker, candidates);
                return target != null;
            }
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static ICharacterBase CreateUnit(
            TeamSide teamSide,
            int slotIndex,
            int maxHp = 100,
            int atk = 10,
            int def = 0,
            int speed = 10,
            bool alive = true,
            string instanceId = null)
        {
            CharacterBase unit = new CharacterBase(
                RoleType.Balanced,
                teamSide,
                slotIndex,
                randomSource: null,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: speed);

            if (!alive)
            {
                unit.TakeDamage(maxHp);
            }

            return unit;
        }

        private static BattlePipeline CreatePipeline(int maxRounds = 0)
        {
            IGameConfig config = maxRounds > 0
                ? new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 5, totalStages: 3, maxRounds: maxRounds)
                : new GameConfig();
            return new BattlePipeline(config);
        }

        private static void Initialize(
            BattlePipeline pipeline,
            IReadOnlyList<ICharacterBase> players,
            IReadOnlyList<ICharacterBase> enemies)
        {
            pipeline.Initialize(players, enemies);
        }

        private static List<ICharacterBase> Units(params ICharacterBase[] units)
        {
            return new List<ICharacterBase>(units);
        }

        private static List<ICharacterBase> CreateRandomTeam(
            SeededRandomSource random,
            TeamSide teamSide,
            int count,
            int battleIndex,
            string idPrefix)
        {
            List<int> slots = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            for (int i = slots.Count - 1; i > 0; i--)
            {
                int j = random.NextInclusive(0, i);
                int temp = slots[i];
                slots[i] = slots[j];
                slots[j] = temp;
            }

            List<ICharacterBase> team = new List<ICharacterBase>(count);
            for (int i = 0; i < count; i++)
            {
                int hp = random.NextInclusive(20, 120);
                int atk = random.NextInclusive(5, 40);
                int def = random.NextInclusive(0, 20);
                int spd = random.NextInclusive(1, 20);
                team.Add(CreateUnit(
                    teamSide,
                    slots[i],
                    maxHp: hp,
                    atk: atk,
                    def: def,
                    speed: spd,
                    instanceId: idPrefix + battleIndex + "-" + i));
            }

            return team;
        }

        // ==================================================================
        // 模型与默认伤害计算器契约
        // ==================================================================

        [Test]
        public void BattleOutcome_EnumValues_MatchContract()
        {
            Assert.AreEqual(0, (int)BattleOutcome.Ongoing);
            Assert.AreEqual(1, (int)BattleOutcome.PlayerWin);
            Assert.AreEqual(2, (int)BattleOutcome.EnemyWin);
            Assert.AreEqual(3, (int)BattleOutcome.MaxRoundsReached);
        }

        [Test]
        public void DefaultDamageCalculator_IsSealedAndImplementsInterface()
        {
            DefaultDamageCalculator calculator = new DefaultDamageCalculator();

            Assert.IsInstanceOf<IDamageCalculator>(calculator);
            Assert.IsTrue(typeof(DefaultDamageCalculator).IsSealed);
        }

        [TestCase(50, 5, 45)]
        [TestCase(10, 10, 0)]
        [TestCase(5, 20, 0)]
        [TestCase(0, 0, 0)]
        [TestCase(0, 5, 0)]
        [TestCase(1, 0, 1)]
        [TestCase(100, 0, 100)]
        public void DefaultDamageCalculator_ReturnsMaxZero_OfAttackMinusDefense(
            int attack,
            int defense,
            int expected)
        {
            ICharacterBase attacker = CreateUnit(TeamSide.Player, 1, atk: attack, def: 0, speed: 10);
            ICharacterBase defender = CreateUnit(TeamSide.Enemy, 1, atk: 0, def: defense, speed: 10);
            IDamageCalculator calculator = new DefaultDamageCalculator();

            Assert.AreEqual(expected, calculator.CalculateDamage(attacker, defender));
        }

        [Test]
        public void DefaultDamageCalculator_NullArguments_ThrowArgumentNullException()
        {
            IDamageCalculator calculator = new DefaultDamageCalculator();
            ICharacterBase unit = CreateUnit(TeamSide.Player, 1);

            ArgumentNullException attackerEx = Assert.Throws<ArgumentNullException>(
                () => calculator.CalculateDamage(null, unit));
            Assert.AreEqual("attacker", attackerEx.ParamName);

            ArgumentNullException defenderEx = Assert.Throws<ArgumentNullException>(
                () => calculator.CalculateDamage(unit, null));
            Assert.AreEqual("defender", defenderEx.ParamName);
        }

        [Test]
        public void BattleActionRecord_NullIds_ThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new BattleActionRecord(
                1, 1, TeamSide.Player, null, 1, "E1", 1, 10, 10, 0, true));

            Assert.Throws<ArgumentNullException>(() => new BattleActionRecord(
                1, 1, TeamSide.Player, "P1", 1, null, 1, 10, 10, 0, true));
        }

        [Test]
        public void BattleModels_AreSealed_AndPropertiesHaveNoPublicSetters()
        {
            foreach (Type modelType in new[] { typeof(BattleActionRecord), typeof(BattleResult) })
            {
                Assert.IsTrue(modelType.IsSealed, modelType.Name + " 应为 sealed。");

                foreach (PropertyInfo property in modelType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    Assert.IsNull(
                        property.GetSetMethod(false),
                        modelType.Name + " 属性不应有公开 setter: " + property.Name);
                }
            }
        }

        [Test]
        public void BattleResult_ActionLog_IsDefensiveSnapshot_AndReadOnly()
        {
            BattleActionRecord record = new BattleActionRecord(
                1, 1, TeamSide.Player, "P1", 1, "E1", 1, 10, 10, 0, true);
            List<BattleActionRecord> source = new List<BattleActionRecord> { record };

            BattleResult result = new BattleResult(
                BattleOutcome.PlayerWin, TeamSide.Player, 1, 1, 0, source);

            // 修改构造入参不应影响结果快照。
            source.Clear();
            Assert.AreEqual(1, result.ActionLog.Count);
            Assert.AreSame(record, result.ActionLog[0]);

            IList<BattleActionRecord> asList = result.ActionLog as IList<BattleActionRecord>;
            Assert.IsNotNull(asList);
            Assert.IsTrue(asList.IsReadOnly, "BattleResult.ActionLog 必须只读。");
            Assert.Throws<NotSupportedException>(() => asList.Add(record));
            Assert.Throws<NotSupportedException>(() => asList[0] = record);
            Assert.Throws<NotSupportedException>(() => asList.RemoveAt(0));
        }

        [Test]
        public void BattlePipeline_StateFieldsAreAllPrivate_AndPropertiesHaveNoPublicSetters()
        {
            Assert.IsTrue(typeof(BattlePipeline).IsSealed, "BattlePipeline 应为 sealed。");

            const BindingFlags fieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo field in typeof(BattlePipeline).GetFields(fieldFlags))
            {
                Assert.IsTrue(field.IsPrivate, "BattlePipeline 实例字段必须为 private: " + field.Name);
            }

            foreach (PropertyInfo property in typeof(BattlePipeline).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(
                    property.GetSetMethod(false),
                    "BattlePipeline 属性不应有公开 setter: " + property.Name);
            }
        }

        [Test]
        public void BattlePipeline_ActionLog_IsReadOnlyView()
        {
            BattlePipeline pipeline = CreatePipeline();
            Initialize(
                pipeline,
                Units(CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P1")),
                Units(CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E1")));

            Assert.AreEqual(0, pipeline.ActionLog.Count);
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, pipeline.ActionLog.Count);

            IList<BattleActionRecord> asList = pipeline.ActionLog as IList<BattleActionRecord>;
            Assert.IsNotNull(asList);
            Assert.IsTrue(asList.IsReadOnly, "BattlePipeline.ActionLog 必须为只读视图。");
            Assert.Throws<NotSupportedException>(() => asList.Add(pipeline.ActionLog[0]));
            Assert.Throws<NotSupportedException>(() => asList[0] = pipeline.ActionLog[0]);
            Assert.Throws<NotSupportedException>(() => asList.RemoveAt(0));
            Assert.Throws<NotSupportedException>(() => asList.Clear());
        }

        // ==================================================================
        // 构造与依赖注入
        // ==================================================================

        [Test]
        public void Constructor_DefaultDependencies_RunBattleSuccessfully()
        {
            BattlePipeline pipeline = new BattlePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 5, def: 5, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(1, result.TotalRounds);
            Assert.AreEqual(1, result.PlayerTurns);
            Assert.AreEqual(0, result.EnemyTurns);
        }

        [Test]
        public void Pipeline_UsesInjectedTargetSelector_AndDamageCalculator()
        {
            HighestSlotTargetSelector selector = new HighestSlotTargetSelector();
            FixedDamageCalculator calculator = new FixedDamageCalculator(7);
            BattlePipeline pipeline = new BattlePipeline(new GameConfig(), selector, calculator);

            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 10, def: 20, speed: 20, instanceId: "P1");
            ICharacterBase enemyLow = CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 5, def: 20, speed: 1, instanceId: "E1");
            ICharacterBase enemyHigh = CreateUnit(TeamSide.Enemy, 2, maxHp: 100, atk: 5, def: 20, speed: 1, instanceId: "E2");

            Initialize(pipeline, Units(player), Units(enemyLow, enemyHigh));
            Assert.IsTrue(pipeline.StepRound());

            BattleActionRecord first = pipeline.ActionLog[0];
            Assert.AreEqual("P1", first.ActorId);
            Assert.AreEqual("E2", first.TargetId, "应使用注入的索敌器（取最大槽位 E2）。");
            Assert.AreEqual(2, first.TargetSlot);
            Assert.AreEqual(7, first.RawDamage, "应使用注入的伤害计算器。");
            Assert.AreEqual(7, first.ActualDamage);
            Assert.GreaterOrEqual(selector.CallCount, 1);
            Assert.GreaterOrEqual(calculator.CallCount, 1);
        }

        [Test]
        public void Pipeline_RespectsConfiguredGridSize()
        {
            // 2×4 共 8 槽：槽位 8 合法，槽位 9 越界。
            BattlePipeline pipeline = new BattlePipeline(
                new GameConfig(rows: 2, cols: 4, maxDeployedUnits: 5));

            ICharacterBase player8 = CreateUnit(TeamSide.Player, 8, instanceId: "P8");
            ICharacterBase enemy1 = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");
            Initialize(pipeline, Units(player8), Units(enemy1));
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);

            BattlePipeline pipeline2 = new BattlePipeline(
                new GameConfig(rows: 2, cols: 4, maxDeployedUnits: 5));
            ICharacterBase player9 = CreateUnit(TeamSide.Player, 9, instanceId: "P9");
            Assert.Throws<ArgumentException>(() => pipeline2.Initialize(Units(player9), Units(enemy1)));
        }

        // ==================================================================
        // B01–B03：先手判定
        // ==================================================================

        [Test]
        public void B01_HigherTotalSpeed_GetsFirstMove()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, speed: 12, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));

            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover);
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(0, pipeline.CurrentRound);
            Assert.AreEqual(0, pipeline.PlayerTurnCount);
            Assert.AreEqual(0, pipeline.EnemyTurnCount);
            Assert.AreEqual(0, pipeline.ActionLog.Count);
        }

        [Test]
        public void B02_SpeedTie_PlayerGetsFirstMove()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));

            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);
        }

        [Test]
        public void B03_DeadUnitsSpeed_IsExcludedFromFirstMoveSum()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase playerAlive = CreateUnit(TeamSide.Player, 1, speed: 4, instanceId: "P1");
            ICharacterBase playerDead = CreateUnit(TeamSide.Player, 2, maxHp: 100, speed: 100, alive: false, instanceId: "P2");
            ICharacterBase enemyAlive = CreateUnit(TeamSide.Enemy, 1, speed: 6, instanceId: "E1");

            Initialize(pipeline, Units(playerAlive, playerDead), Units(enemyAlive));

            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover,
                "先手统计必须剔除阵亡单位 SPD（4 < 6，而非 104 > 6）。");
        }

        // ==================================================================
        // B04–B08：出手顺序、击杀、伤害、双轨计数与 MaxRounds
        // ==================================================================

        [Test]
        public void B04_StepRound_CompressedSlotsAscending_AlternatesTeams()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase p3 = CreateUnit(TeamSide.Player, 3, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P3");
            ICharacterBase p8 = CreateUnit(TeamSide.Player, 8, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P8");
            ICharacterBase e2 = CreateUnit(TeamSide.Enemy, 2, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E2");
            ICharacterBase e5 = CreateUnit(TeamSide.Enemy, 5, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E5");

            Initialize(pipeline, Units(p3, p8), Units(e2, e5));
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.AreEqual(2, pipeline.PlayerTurnCount);
            Assert.AreEqual(2, pipeline.EnemyTurnCount);
            Assert.AreEqual(4, pipeline.ActionLog.Count);

            string[] actorOrder = pipeline.ActionLog.Select(r => r.ActorTeam + ":" + r.ActorSlot).ToArray();
            CollectionAssert.AreEqual(new[] { "Player:3", "Enemy:2", "Player:8", "Enemy:5" }, actorOrder);
            for (int i = 0; i < pipeline.ActionLog.Count; i++)
            {
                Assert.AreEqual(1, pipeline.ActionLog[i].RoundIndex);
                Assert.AreEqual(i + 1, pipeline.ActionLog[i].TurnSequenceInRound);
            }
        }

        [Test]
        public void B05_KillBeforeEnemyTurn_EnemyDoesNotCounterAttack_AndBattleEndsImmediately()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 10, def: 5, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(BattleOutcome.PlayerWin, pipeline.Outcome);
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.AreEqual(1, pipeline.PlayerTurnCount);
            Assert.AreEqual(0, pipeline.EnemyTurnCount, "被击杀的敌方单位不应反击。");
            Assert.AreEqual(1, pipeline.ActionLog.Count);
            Assert.IsFalse(enemy.IsAlive);
            Assert.AreEqual(0, enemy.CurrentHp);
            Assert.AreEqual(100, player.CurrentHp, "玩家不应受到反击伤害。");

            BattleActionRecord record = pipeline.ActionLog[0];
            Assert.AreEqual(TeamSide.Player, record.ActorTeam);
            Assert.AreEqual("P1", record.ActorId);
            Assert.AreEqual(1, record.ActorSlot);
            Assert.AreEqual("E1", record.TargetId);
            Assert.AreEqual(1, record.TargetSlot);
            Assert.AreEqual(45, record.RawDamage);
            Assert.AreEqual(20, record.ActualDamage);
            Assert.AreEqual(0, record.TargetRemainingHp);
            Assert.IsTrue(record.TargetDefeated);

            BattleResult result = pipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(1, result.TotalRounds);
            Assert.AreEqual(1, result.PlayerTurns);
            Assert.AreEqual(0, result.EnemyTurns);
            Assert.AreEqual(1, result.ActionLog.Count);
        }

        [Test]
        public void B06_DefaultDamage_AllowsZeroDamage_WhenAttackNotGreaterThanDefense()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 5, def: 10, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 10, atk: 5, def: 20, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(2, pipeline.ActionLog.Count, "双方仍应按顺位各出手 1 次。");
            BattleActionRecord record = pipeline.ActionLog[0];
            Assert.AreEqual("P1", record.ActorId);
            Assert.AreEqual(0, record.RawDamage, "ATK=5 < DEF=20 时默认伤害应为 0（不再保底 1）。");
            Assert.AreEqual(0, record.ActualDamage);
            Assert.AreEqual(10, record.TargetRemainingHp);
            Assert.IsFalse(record.TargetDefeated);
            Assert.AreEqual(10, enemy.CurrentHp);

            BattleActionRecord counter = pipeline.ActionLog[1];
            Assert.AreEqual("E1", counter.ActorId);
            Assert.AreEqual(0, counter.RawDamage);
            Assert.AreEqual(0, counter.ActualDamage);
            Assert.AreEqual(100, player.CurrentHp, "反击同样允许 0 伤害。");
        }

        [Test]
        public void B06_AllZeroDamage_MutualAttack_EndsWithMaxRoundsReached()
        {
            BattlePipeline pipeline = CreatePipeline(maxRounds: 5);
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E1");

            int endedCount = 0;
            BattleOutcome endedOutcome = BattleOutcome.Ongoing;
            pipeline.BattleEnded += outcome =>
            {
                endedCount++;
                endedOutcome = outcome;
            };

            Initialize(pipeline, Units(player), Units(enemy));
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.MaxRoundsReached, result.Outcome, "全 0 伤害互殴必须由 MaxRounds 兜底判停。");
            Assert.AreEqual(5, result.TotalRounds);
            Assert.AreEqual(5, result.PlayerTurns);
            Assert.AreEqual(5, result.EnemyTurns);
            Assert.AreEqual(10, result.ActionLog.Count);
            Assert.IsTrue(result.ActionLog.All(r => r.RawDamage == 0 && r.ActualDamage == 0));
            Assert.AreEqual(100, player.CurrentHp);
            Assert.AreEqual(100, enemy.CurrentHp);
            Assert.AreEqual(1, endedCount);
            Assert.AreEqual(BattleOutcome.MaxRoundsReached, endedOutcome);
            Assert.IsFalse(pipeline.StepRound(), "终局后 StepRound 应返回 false。");
        }

        [Test]
        public void B07_DualTrackTurnCounts_AreIndependentAndAccurate()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 10, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 10, def: 0, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.AreEqual(1, pipeline.PlayerTurnCount);
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
            Assert.AreEqual(2, pipeline.ActionLog.Count);
            Assert.AreEqual(90, enemy.CurrentHp);
            Assert.AreEqual(90, player.CurrentHp);
        }

        [Test]
        public void B08_MaxRounds_EndsBattleWithMaxRoundsReached()
        {
            BattlePipeline pipeline = CreatePipeline(maxRounds: 3);
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 1000, atk: 5, def: 20, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 1000, atk: 5, def: 20, speed: 10, instanceId: "E1");

            int endedCount = 0;
            BattleOutcome endedOutcome = BattleOutcome.Ongoing;
            pipeline.BattleEnded += outcome =>
            {
                endedCount++;
                endedOutcome = outcome;
            };

            Initialize(pipeline, Units(player), Units(enemy));
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.MaxRoundsReached, result.Outcome);
            Assert.AreEqual(3, result.TotalRounds);
            Assert.AreEqual(3, result.PlayerTurns);
            Assert.AreEqual(3, result.EnemyTurns);
            Assert.AreEqual(6, result.ActionLog.Count);
            Assert.AreEqual(1, endedCount, "BattleEnded 应恰好触发一次。");
            Assert.AreEqual(BattleOutcome.MaxRoundsReached, endedOutcome);
            Assert.AreEqual(3, pipeline.CurrentRound);
            Assert.IsFalse(pipeline.StepRound(), "终局后 StepRound 应返回 false。");
        }

        // ==================================================================
        // B09：开战即全灭边界
        // ==================================================================

        [Test]
        public void B09_PlayerEmptyOrAllDead_EnemyWinsImmediately()
        {
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            // 我方空列表
            BattlePipeline emptyPlayerPipeline = CreatePipeline();
            int emptyEndedCount = 0;
            emptyPlayerPipeline.BattleEnded += _ => emptyEndedCount++;
            Initialize(emptyPlayerPipeline, new List<ICharacterBase>(), Units(enemy));
            Assert.AreEqual(BattleOutcome.EnemyWin, emptyPlayerPipeline.Outcome);
            Assert.AreEqual(1, emptyEndedCount);
            BattleResult emptyResult = emptyPlayerPipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.EnemyWin, emptyResult.Outcome);
            Assert.AreEqual(0, emptyResult.TotalRounds);
            Assert.AreEqual(0, emptyResult.ActionLog.Count);
            Assert.IsFalse(emptyPlayerPipeline.StepRound());

            // 我方全死
            BattlePipeline deadPlayerPipeline = CreatePipeline();
            ICharacterBase deadPlayer = CreateUnit(TeamSide.Player, 1, alive: false, instanceId: "P1");
            Initialize(deadPlayerPipeline, Units(deadPlayer), Units(enemy));
            Assert.AreEqual(BattleOutcome.EnemyWin, deadPlayerPipeline.Outcome);
            Assert.AreEqual(0, deadPlayerPipeline.CurrentRound);
            Assert.AreEqual(0, deadPlayerPipeline.ActionLog.Count);
            Assert.IsFalse(deadPlayerPipeline.StepRound());
            Assert.AreEqual(0, deadPlayerPipeline.RunToEnd().TotalRounds);
        }

        [Test]
        public void B09_EnemyEmptyOrAllDead_PlayerWinsImmediately()
        {
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, instanceId: "P1");

            // 敌方空列表
            BattlePipeline emptyEnemyPipeline = CreatePipeline();
            int emptyEndedCount = 0;
            emptyEnemyPipeline.BattleEnded += _ => emptyEndedCount++;
            Initialize(emptyEnemyPipeline, Units(player), new List<ICharacterBase>());
            Assert.AreEqual(BattleOutcome.PlayerWin, emptyEnemyPipeline.Outcome);
            Assert.AreEqual(1, emptyEndedCount);
            BattleResult emptyResult = emptyEnemyPipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, emptyResult.Outcome);
            Assert.AreEqual(0, emptyResult.TotalRounds);
            Assert.AreEqual(0, emptyResult.ActionLog.Count);
            Assert.IsFalse(emptyEnemyPipeline.StepRound());

            // 敌方全死
            BattlePipeline deadEnemyPipeline = CreatePipeline();
            ICharacterBase deadEnemy = CreateUnit(TeamSide.Enemy, 1, alive: false, instanceId: "E1");
            Initialize(deadEnemyPipeline, Units(player), Units(deadEnemy));
            Assert.AreEqual(BattleOutcome.PlayerWin, deadEnemyPipeline.Outcome);
            Assert.AreEqual(0, deadEnemyPipeline.CurrentRound);
            Assert.AreEqual(0, deadEnemyPipeline.ActionLog.Count);
            Assert.IsFalse(deadEnemyPipeline.StepRound());
            Assert.AreEqual(0, deadEnemyPipeline.RunToEnd().TotalRounds);
        }

        // ==================================================================
        // B10：输入校验与异常安全
        // ==================================================================

        [Test]
        public void B10_DuplicateSlotIndexInSameTeam_ThrowsArgumentException()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase p1 = CreateUnit(TeamSide.Player, 3, instanceId: "P1");
            ICharacterBase p2 = CreateUnit(TeamSide.Player, 3, instanceId: "P2");
            ICharacterBase e1 = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            Assert.Throws<ArgumentException>(() => pipeline.Initialize(Units(p1, p2), Units(e1)));

            BattlePipeline enemyDuplicatePipeline = CreatePipeline();
            ICharacterBase eA = CreateUnit(TeamSide.Enemy, 5, instanceId: "EA");
            ICharacterBase eB = CreateUnit(TeamSide.Enemy, 5, instanceId: "EB");
            Assert.Throws<ArgumentException>(() => enemyDuplicatePipeline.Initialize(Units(p1), Units(eA, eB)));
        }

        [Test]
        public void B10_DuplicateInstanceId_AcrossTeamsOrWithinTeam_ThrowsArgumentException()
        {
            BattlePipeline crossTeamPipeline = CreatePipeline();
            ICharacterBase p1 = CreateUnit(TeamSide.Player, 1, instanceId: "dup");
            ICharacterBase e1 = CreateUnit(TeamSide.Enemy, 2, instanceId: "dup");
            Assert.Throws<ArgumentException>(() => crossTeamPipeline.Initialize(Units(p1), Units(e1)));

            BattlePipeline sameTeamPipeline = CreatePipeline();
            ICharacterBase pA = CreateUnit(TeamSide.Player, 1, instanceId: "dup");
            ICharacterBase pB = CreateUnit(TeamSide.Player, 2, instanceId: "dup");
            ICharacterBase e2 = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");
            Assert.Throws<ArgumentException>(() => sameTeamPipeline.Initialize(Units(pA, pB), Units(e2)));
        }

        [Test]
        public void B10_UnitPlacedInWrongTeamList_ThrowsArgumentException()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase playerInPlayerList = CreateUnit(TeamSide.Player, 1, instanceId: "P1");
            ICharacterBase enemyInPlayerList = CreateUnit(TeamSide.Enemy, 2, instanceId: "E2");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");
            Assert.Throws<ArgumentException>(
                () => pipeline.Initialize(Units(playerInPlayerList, enemyInPlayerList), Units(enemy)));

            BattlePipeline pipeline2 = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, instanceId: "P1");
            ICharacterBase playerInEnemyList = CreateUnit(TeamSide.Player, 2, instanceId: "P2");
            Assert.Throws<ArgumentException>(
                () => pipeline2.Initialize(Units(player), Units(playerInEnemyList)));
        }

        [Test]
        public void B10_OutOfRangeSlotIndex_ThrowsArgumentException()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            StubCharacter slotZero = new StubCharacter { TeamSide = TeamSide.Player, SlotIndex = 0, InstanceId = "P0" };
            StubCharacter slotTen = new StubCharacter { TeamSide = TeamSide.Player, SlotIndex = 10, InstanceId = "P10" };

            Assert.Throws<ArgumentException>(() => pipeline.Initialize(Units(slotZero), Units(enemy)));
            Assert.Throws<ArgumentException>(() => pipeline.Initialize(Units(slotTen), Units(enemy)));
        }

        [Test]
        public void B10_BlankInstanceId_ThrowsArgumentException()
        {
            BattlePipeline pipeline = CreatePipeline();
            StubCharacter blankId = new StubCharacter { TeamSide = TeamSide.Player, SlotIndex = 1, InstanceId = "   " };
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            Assert.Throws<ArgumentException>(() => pipeline.Initialize(Units(blankId), Units(enemy)));
        }

        [Test]
        public void Initialize_NullLists_ThrowArgumentNullException()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase unit = CreateUnit(TeamSide.Player, 1);

            ArgumentNullException playersEx = Assert.Throws<ArgumentNullException>(
                () => pipeline.Initialize(null, Units(unit)));
            Assert.AreEqual("playerUnits", playersEx.ParamName);

            ArgumentNullException enemiesEx = Assert.Throws<ArgumentNullException>(
                () => pipeline.Initialize(Units(unit), null));
            Assert.AreEqual("enemyUnits", enemiesEx.ParamName);
        }

        [Test]
        public void Initialize_FiltersNullElements_AndSucceeds()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 5, def: 5, speed: 10, instanceId: "E1");

            Initialize(
                pipeline,
                new List<ICharacterBase> { null, player, null },
                new List<ICharacterBase> { null, enemy });

            BattleResult result = pipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(1, result.PlayerTurns);
            Assert.AreEqual(0, result.EnemyTurns);
            Assert.AreEqual(1, result.ActionLog.Count);
            Assert.IsTrue(player.IsSlotLocked);
            Assert.IsTrue(enemy.IsSlotLocked);
        }

        [Test]
        public void Initialize_ValidationFailure_DoesNotLockUnits_AndKeepsPipelineUninitialized()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase validPlayer = CreateUnit(TeamSide.Player, 1, instanceId: "P1");
            ICharacterBase duplicateA = CreateUnit(TeamSide.Player, 3, instanceId: "P2");
            ICharacterBase duplicateB = CreateUnit(TeamSide.Player, 3, instanceId: "P3");
            ICharacterBase validEnemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            Assert.Throws<ArgumentException>(
                () => pipeline.Initialize(Units(validPlayer, duplicateA, duplicateB), Units(validEnemy)));

            Assert.IsFalse(validPlayer.IsSlotLocked, "校验失败时不得锁定任何单位。");
            Assert.IsFalse(duplicateA.IsSlotLocked);
            Assert.IsFalse(duplicateB.IsSlotLocked);
            Assert.IsFalse(validEnemy.IsSlotLocked);
            Assert.Throws<InvalidOperationException>(() => pipeline.StepRound());
            Assert.Throws<InvalidOperationException>(() => pipeline.RunToEnd());
        }

        [Test]
        public void Initialize_ValidationFailure_AfterPriorBattle_DoesNotPolluteExistingState()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase p1 = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P1");
            ICharacterBase e1 = CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E1");
            Initialize(pipeline, Units(p1), Units(e1));
            Assert.IsTrue(pipeline.StepRound());

            BattleOutcome outcomeBefore = pipeline.Outcome;
            TeamSide firstMoverBefore = pipeline.FirstMover;
            int roundBefore = pipeline.CurrentRound;
            int playerTurnsBefore = pipeline.PlayerTurnCount;
            int enemyTurnsBefore = pipeline.EnemyTurnCount;
            int logCountBefore = pipeline.ActionLog.Count;

            ICharacterBase newP1 = CreateUnit(TeamSide.Player, 2, instanceId: "NP1");
            ICharacterBase newP2 = CreateUnit(TeamSide.Player, 2, instanceId: "NP2");
            ICharacterBase newE1 = CreateUnit(TeamSide.Enemy, 1, instanceId: "NE1");

            Assert.Throws<ArgumentException>(() => pipeline.Initialize(Units(newP1, newP2), Units(newE1)));

            Assert.AreEqual(outcomeBefore, pipeline.Outcome);
            Assert.AreEqual(firstMoverBefore, pipeline.FirstMover);
            Assert.AreEqual(roundBefore, pipeline.CurrentRound);
            Assert.AreEqual(playerTurnsBefore, pipeline.PlayerTurnCount);
            Assert.AreEqual(enemyTurnsBefore, pipeline.EnemyTurnCount);
            Assert.AreEqual(logCountBefore, pipeline.ActionLog.Count);
            Assert.IsTrue(p1.IsSlotLocked);
            Assert.IsTrue(e1.IsSlotLocked);
            Assert.IsFalse(newP1.IsSlotLocked, "校验失败的新单位不得被锁定。");
            Assert.IsFalse(newP2.IsSlotLocked);
            Assert.IsFalse(newE1.IsSlotLocked);

            // 原战斗仍可继续推进。
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, pipeline.CurrentRound);
        }

        // ==================================================================
        // B11–B12：调用时序保护与站位锁定
        // ==================================================================

        [Test]
        public void B11_Uninitialized_StepRoundAndRunToEnd_ThrowInvalidOperationException()
        {
            BattlePipeline pipeline = CreatePipeline();

            Assert.Throws<InvalidOperationException>(() => pipeline.StepRound());
            Assert.Throws<InvalidOperationException>(() => pipeline.RunToEnd());
        }

        [Test]
        public void B12_Initialize_LocksAllSlots_AndSetSlotIndexThrows()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, instanceId: "P1");
            ICharacterBase deadPlayer = CreateUnit(TeamSide.Player, 2, alive: false, instanceId: "P2");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, instanceId: "E1");

            Assert.IsFalse(player.IsSlotLocked);
            Initialize(pipeline, Units(player, deadPlayer), Units(enemy));

            Assert.IsTrue(player.IsSlotLocked, "参战单位开战应自动锁定站位。");
            Assert.IsTrue(deadPlayer.IsSlotLocked, "阵亡参战单位也应锁定站位。");
            Assert.IsTrue(enemy.IsSlotLocked);
            Assert.Throws<InvalidOperationException>(() => player.SetSlotIndex(2));
            Assert.AreEqual(1, player.SlotIndex);
        }

        // ==================================================================
        // B13：事件时序与生命周期闭环
        // ==================================================================

        [Test]
        public void B13_EventOrder_AndDeadUnitSkipsTurnEvents_AndBattleEndedOnce()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 10, def: 5, speed: 10, instanceId: "E1");

            List<string> events = new List<string>();
            player.TurnStarted += u => events.Add("TurnStarted:" + u.InstanceId);
            player.TurnEnded += u => events.Add("TurnEnded:" + u.InstanceId);
            enemy.TurnStarted += u => events.Add("TurnStarted:" + u.InstanceId);
            enemy.TurnEnded += u => events.Add("TurnEnded:" + u.InstanceId);
            enemy.HpChanged += (u, previousHp, currentHp) =>
                events.Add($"HpChanged:{u.InstanceId}:{previousHp}:{currentHp}");
            enemy.Died += u => events.Add("Died:" + u.InstanceId);

            int actionExecutedCount = 0;
            int battleEndedCount = 0;
            BattleOutcome endedOutcome = BattleOutcome.Ongoing;
            pipeline.ActionExecuted += record =>
            {
                actionExecutedCount++;
                events.Add($"ActionExecuted:{record.ActorId}->{record.TargetId}:{record.RawDamage}/{record.ActualDamage}");
            };
            pipeline.BattleEnded += outcome =>
            {
                battleEndedCount++;
                endedOutcome = outcome;
                events.Add("BattleEnded:" + outcome);
            };

            Initialize(pipeline, Units(player), Units(enemy));
            Assert.AreEqual(0, battleEndedCount, "开战时双方均有存活单位，不应触发 BattleEnded。");

            BattleResult result = pipeline.RunToEnd();

            CollectionAssert.AreEqual(
                new[]
                {
                    "TurnStarted:P1",
                    "HpChanged:E1:20:0",
                    "Died:E1",
                    "ActionExecuted:P1->E1:45/20",
                    "TurnEnded:P1",
                    "BattleEnded:PlayerWin"
                },
                events,
                "事件顺序应为 TurnStarted → HpChanged → Died → ActionExecuted → TurnEnded → BattleEnded。");

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(1, actionExecutedCount);
            Assert.AreEqual(1, battleEndedCount, "BattleEnded 每场只能触发一次。");
            Assert.AreEqual(BattleOutcome.PlayerWin, endedOutcome);
            Assert.AreEqual(1, result.ActionLog.Count);
            Assert.AreSame(result.ActionLog[0], pipeline.ActionLog[0]);

            // 终局后重复调用不得再次触发事件。
            Assert.IsFalse(pipeline.StepRound());
            BattleResult again = pipeline.RunToEnd();
            Assert.AreEqual(1, battleEndedCount, "终局后再次调用不得重复触发 BattleEnded。");
            Assert.AreEqual(1, actionExecutedCount);
            Assert.AreEqual(result.Outcome, again.Outcome);
            Assert.AreEqual(1, again.ActionLog.Count);
        }

        [Test]
        public void B13_DeadUnitInQueue_IsSkipped_WithoutTurnEvents_AndRoundContinues()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 20, speed: 20, instanceId: "P1");
            ICharacterBase enemyKilled = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 5, def: 5, speed: 10, instanceId: "E1");
            ICharacterBase enemyAlive = CreateUnit(TeamSide.Enemy, 2, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E2");

            int killedStarted = 0;
            int killedEnded = 0;
            int aliveStarted = 0;
            int aliveEnded = 0;
            enemyKilled.TurnStarted += _ => killedStarted++;
            enemyKilled.TurnEnded += _ => killedEnded++;
            enemyAlive.TurnStarted += _ => aliveStarted++;
            enemyAlive.TurnEnded += _ => aliveEnded++;

            Initialize(pipeline, Units(player), Units(enemyKilled, enemyAlive));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(0, killedStarted, "回合内被击杀的单位不得触发 TurnStarted。");
            Assert.AreEqual(0, killedEnded, "回合内被击杀的单位不得触发 TurnEnded。");
            Assert.AreEqual(1, aliveStarted, "存活的第二顺位敌方仍应正常出手。");
            Assert.AreEqual(1, aliveEnded);
            Assert.AreEqual(2, pipeline.ActionLog.Count);
            Assert.AreEqual("P1", pipeline.ActionLog[0].ActorId);
            Assert.AreEqual("E1", pipeline.ActionLog[0].TargetId);
            Assert.IsTrue(pipeline.ActionLog[0].TargetDefeated);
            Assert.AreEqual("E2", pipeline.ActionLog[1].ActorId);
            Assert.AreEqual("P1", pipeline.ActionLog[1].TargetId);
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(1, pipeline.PlayerTurnCount);
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
        }

        [Test]
        public void DeadUnitInQueue_IsSkippedByPipeline_BeforeTargetSelection()
        {
            // 注入不校验攻击者存活的索敌器，验证拦截来自 BattlePipeline 自身的二次 IsAlive 检查。
            FirstLegalTargetSelector selector = new FirstLegalTargetSelector();
            BattlePipeline pipeline = new BattlePipeline(new GameConfig(), selector);

            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 20, speed: 20, instanceId: "P1");
            ICharacterBase enemyKilled = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 50, def: 5, speed: 10, instanceId: "E1");
            ICharacterBase enemyAlive = CreateUnit(TeamSide.Enemy, 2, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E2");

            int killedStarted = 0;
            int killedEnded = 0;
            enemyKilled.TurnStarted += _ => killedStarted++;
            enemyKilled.TurnEnded += _ => killedEnded++;

            Initialize(pipeline, Units(player), Units(enemyKilled, enemyAlive));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(0, killedStarted, "管线必须在索敌前拦截已阵亡单位，不得触发 TurnStarted。");
            Assert.AreEqual(0, killedEnded, "管线必须在索敌前拦截已阵亡单位，不得触发 TurnEnded。");
            Assert.IsFalse(pipeline.ActionLog.Any(r => r.ActorId == "E1"),
                "已阵亡的 E1 不得成为任何出手记录的 Actor。");
            Assert.AreEqual(2, pipeline.ActionLog.Count, "本回合应仅有 P1 与 E2 两次实际出手。");
            Assert.AreEqual(1, pipeline.PlayerTurnCount);
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
            Assert.AreEqual(100, player.CurrentHp, "E2 攻击 5 低于 P1 防御 20，应造成 0 伤害；若 E1 反击则会额外扣除 30 点。");
            Assert.AreEqual(2, selector.CallCount, "E1 被跳过后不应进入索敌，索敌调用次数应为 P1 + E2 共 2 次。");
        }

        // ==================================================================
        // B14：非对称人数顺位延续
        // ==================================================================

        [Test]
        public void B14_UnequalTeamSizes_TurnOrderContinuesNaturally()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase p1 = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P1");
            ICharacterBase p2 = CreateUnit(TeamSide.Player, 2, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P2");
            ICharacterBase p3 = CreateUnit(TeamSide.Player, 3, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "P3");
            ICharacterBase e1 = CreateUnit(TeamSide.Enemy, 1, maxHp: 100, atk: 5, def: 20, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(p1, p2, p3), Units(e1));
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);
            Assert.IsTrue(pipeline.StepRound());

            string[] actorOrder = pipeline.ActionLog.Select(r => r.ActorTeam + ":" + r.ActorSlot).ToArray();
            CollectionAssert.AreEqual(
                new[] { "Player:1", "Enemy:1", "Player:2", "Player:3" },
                actorOrder,
                "3 人对 1 人应严格按 P1 → E1 → P2 → P3 出手。");
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.AreEqual(3, pipeline.PlayerTurnCount);
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
            Assert.AreEqual(4, pipeline.ActionLog.Count);
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
        }

        // ==================================================================
        // 补充契约：重开战斗与结果快照隔离
        // ==================================================================

        [Test]
        public void Initialize_ResetsState_AndAllowsSecondBattle_WithFreshBattleEndedEvent()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase p1 = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P1");
            ICharacterBase e1 = CreateUnit(TeamSide.Enemy, 1, maxHp: 20, atk: 5, def: 5, speed: 10, instanceId: "E1");

            int battleEndedCount = 0;
            pipeline.BattleEnded += _ => battleEndedCount++;

            Initialize(pipeline, Units(p1), Units(e1));
            BattleResult firstResult = pipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, firstResult.Outcome);
            Assert.AreEqual(1, battleEndedCount);

            // 第二场：敌方先手（SPD 更高），且我方更强会获胜。
            ICharacterBase p2 = CreateUnit(TeamSide.Player, 2, maxHp: 100, atk: 50, def: 0, speed: 1, instanceId: "P2");
            ICharacterBase e2 = CreateUnit(TeamSide.Enemy, 2, maxHp: 20, atk: 5, def: 5, speed: 20, instanceId: "E2");
            Initialize(pipeline, Units(p2), Units(e2));

            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover);
            Assert.AreEqual(0, pipeline.CurrentRound);
            Assert.AreEqual(0, pipeline.PlayerTurnCount);
            Assert.AreEqual(0, pipeline.EnemyTurnCount);
            Assert.AreEqual(0, pipeline.ActionLog.Count);
            Assert.AreEqual(1, firstResult.ActionLog.Count, "旧 BattleResult 日志不应被重开重置。");
            Assert.AreEqual("P1", firstResult.ActionLog[0].ActorId);

            BattleResult secondResult = pipeline.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, secondResult.Outcome);
            Assert.AreEqual(2, battleEndedCount, "每场战斗各触发一次 BattleEnded。");
            Assert.AreEqual(1, secondResult.TotalRounds);
            Assert.AreEqual(1, secondResult.PlayerTurns);
            Assert.AreEqual(1, secondResult.EnemyTurns);
        }

        [Test]
        public void RunToEnd_ResultMatchesPipelineState_AndIsIndependentSnapshot()
        {
            BattlePipeline pipeline = CreatePipeline();
            ICharacterBase player = CreateUnit(TeamSide.Player, 1, maxHp: 100, atk: 20, def: 10, speed: 10, instanceId: "P1");
            ICharacterBase enemy = CreateUnit(TeamSide.Enemy, 1, maxHp: 30, atk: 10, def: 5, speed: 10, instanceId: "E1");

            Initialize(pipeline, Units(player), Units(enemy));
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(TeamSide.Player, result.FirstMover);
            Assert.AreEqual(2, result.TotalRounds);
            Assert.AreEqual(2, result.PlayerTurns);
            Assert.AreEqual(1, result.EnemyTurns);
            Assert.AreEqual(3, result.ActionLog.Count);

            Assert.AreEqual(pipeline.Outcome, result.Outcome);
            Assert.AreEqual(pipeline.FirstMover, result.FirstMover);
            Assert.AreEqual(pipeline.CurrentRound, result.TotalRounds);
            Assert.AreEqual(pipeline.PlayerTurnCount, result.PlayerTurns);
            Assert.AreEqual(pipeline.EnemyTurnCount, result.EnemyTurns);
            Assert.AreEqual(pipeline.ActionLog.Count, result.ActionLog.Count);
            for (int i = 0; i < result.ActionLog.Count; i++)
            {
                Assert.AreSame(pipeline.ActionLog[i], result.ActionLog[i]);
            }

            // 结果日志为独立快照，不受后续战斗影响。
            ICharacterBase p2 = CreateUnit(TeamSide.Player, 2, maxHp: 100, atk: 50, def: 0, speed: 10, instanceId: "P2");
            ICharacterBase e2 = CreateUnit(TeamSide.Enemy, 2, maxHp: 20, atk: 5, def: 5, speed: 10, instanceId: "E2");
            Initialize(pipeline, Units(p2), Units(e2));
            Assert.AreEqual(3, result.ActionLog.Count);
            Assert.AreEqual(0, pipeline.ActionLog.Count);
        }

        // ==================================================================
        // 固定种子 200 场随机战斗不变量（任务包第 7 节）
        // ==================================================================

        [TestCase(42, TestName = "Invariants_Seed42_200Battles")]
        [TestCase(2024, TestName = "Invariants_Seed2024_200Battles")]
        [TestCase(7, TestName = "Invariants_Seed7_200Battles")]
        public void FixedSeed_200RandomBattles_Invariants(int seed)
        {
            SeededRandomSource random = new SeededRandomSource(seed);
            int playerWinCount = 0;
            int enemyWinCount = 0;
            int maxRoundsReachedCount = 0;

            const int totalBattles = 200;
            const int safeMaxRounds = 50;
            for (int battleIndex = 0; battleIndex < totalBattles; battleIndex++)
            {
                string label = $"seed={seed}, battle={battleIndex}";

                int playerCount = random.NextInclusive(1, 5);
                int enemyCount = random.NextInclusive(1, 5);
                List<ICharacterBase> players = CreateRandomTeam(random, TeamSide.Player, playerCount, battleIndex, "P");
                List<ICharacterBase> enemies = CreateRandomTeam(random, TeamSide.Enemy, enemyCount, battleIndex, "E");
                List<ICharacterBase> allUnits = players.Concat(enemies).ToList();

                long playerSpeedSum = players.Sum(u => (long)u.Speed);
                long enemySpeedSum = enemies.Sum(u => (long)u.Speed);
                TeamSide expectedFirstMover = playerSpeedSum >= enemySpeedSum
                    ? TeamSide.Player
                    : TeamSide.Enemy;

                BattlePipeline pipeline = CreatePipeline(maxRounds: safeMaxRounds);
                int battleEndedCount = 0;
                BattleOutcome endedOutcome = BattleOutcome.Ongoing;
                int actionExecutedCount = 0;
                pipeline.ActionExecuted += _ => actionExecutedCount++;
                pipeline.BattleEnded += outcome =>
                {
                    battleEndedCount++;
                    endedOutcome = outcome;
                };

                Initialize(pipeline, players, enemies);
                BattleResult result = pipeline.RunToEnd();

                // 不变量 1：必然终止；允许在极端高防低攻组合下由 MaxRounds=50 安全兜底判停。
                Assert.IsTrue(
                    result.Outcome == BattleOutcome.PlayerWin
                        || result.Outcome == BattleOutcome.EnemyWin
                        || result.Outcome == BattleOutcome.MaxRoundsReached,
                    "不变量1：每场战斗必须终止并产生合法 Outcome。 " + label);
                Assert.AreNotEqual(BattleOutcome.Ongoing, result.Outcome, "不变量1：不得停在 Ongoing。 " + label);
                Assert.AreEqual(expectedFirstMover, result.FirstMover,
                    "先手阵营应与开战存活 SPD 总和一致。 " + label);

                // 不变量 2：胜负与存活状态一致（MaxRoundsReached 不强制全灭）。
                if (result.Outcome == BattleOutcome.PlayerWin)
                {
                    playerWinCount++;
                    Assert.IsTrue(
                        enemies.All(u => !u.IsAlive && u.CurrentHp <= 0),
                        "不变量2：PlayerWin 时敌方必须全灭。 " + label);
                    Assert.IsTrue(
                        players.Any(u => u.IsAlive && u.CurrentHp > 0),
                        "不变量2：PlayerWin 时我方至少应有 1 人存活。 " + label);
                }
                else if (result.Outcome == BattleOutcome.EnemyWin)
                {
                    enemyWinCount++;
                    Assert.IsTrue(
                        players.All(u => !u.IsAlive && u.CurrentHp <= 0),
                        "不变量2：EnemyWin 时我方必须全灭。 " + label);
                    Assert.IsTrue(
                        enemies.Any(u => u.IsAlive && u.CurrentHp > 0),
                        "不变量2：EnemyWin 时敌方至少应有 1 人存活。 " + label);
                }
                else
                {
                    maxRoundsReachedCount++;
                    Assert.AreEqual(safeMaxRounds, result.TotalRounds,
                        "不变量2：MaxRoundsReached 应恰好停在 MaxRounds。 " + label);
                }

                // 不变量 3：日志数量等于双轨小回合之和。
                Assert.AreEqual(
                    result.PlayerTurns + result.EnemyTurns,
                    result.ActionLog.Count,
                    "不变量3：ActionLog.Count 必须等于 PlayerTurns + EnemyTurns。 " + label);
                Assert.AreEqual(
                    pipeline.PlayerTurnCount + pipeline.EnemyTurnCount,
                    result.ActionLog.Count,
                    "不变量3：管线双轨计数应与日志数量一致。 " + label);
                Assert.AreEqual(result.PlayerTurns, pipeline.PlayerTurnCount, "不变量3：PlayerTurns 不一致。 " + label);
                Assert.AreEqual(result.EnemyTurns, pipeline.EnemyTurnCount, "不变量3：EnemyTurns 不一致。 " + label);
                Assert.AreEqual(result.TotalRounds, pipeline.CurrentRound, "TotalRounds 不一致。 " + label);
                Assert.AreEqual(result.Outcome, pipeline.Outcome, "Outcome 不一致。 " + label);
                Assert.AreEqual(result.ActionLog.Count, actionExecutedCount,
                    "ActionExecuted 触发次数应等于日志数量。 " + label);

                // 不变量 4：每条日志的阵营、伤害范围与记录一致性。
                Dictionary<string, ICharacterBase> unitsById = allUnits.ToDictionary(u => u.InstanceId);
                int lastRound = 0;
                int expectedSequence = 0;
                foreach (BattleActionRecord record in result.ActionLog)
                {
                    Assert.IsTrue(unitsById.TryGetValue(record.ActorId, out ICharacterBase actor),
                        "日志 ActorId 应来自参战单位。 " + label);
                    Assert.IsTrue(unitsById.TryGetValue(record.TargetId, out ICharacterBase target),
                        "日志 TargetId 应来自参战单位。 " + label);
                    Assert.AreEqual(actor.TeamSide, record.ActorTeam, "ActorTeam 与 Actor 不符。 " + label);
                    Assert.AreNotEqual(actor.TeamSide, target.TeamSide,
                        "不变量4：ActorTeam 不得与 Target 同阵营。 " + label);
                    Assert.AreEqual(actor.SlotIndex, record.ActorSlot, "ActorSlot 与 Actor 不符。 " + label);
                    Assert.AreEqual(target.SlotIndex, record.TargetSlot, "TargetSlot 与 Target 不符。 " + label);
                    Assert.GreaterOrEqual(record.RawDamage, 0, "不变量4：RawDamage 必须 >= 0（允许 0 伤害）。 " + label);
                    Assert.GreaterOrEqual(record.ActualDamage, 0, "不变量4：ActualDamage 必须 >= 0。 " + label);
                    Assert.LessOrEqual(record.ActualDamage, record.RawDamage,
                        "不变量4：ActualDamage 必须 <= RawDamage。 " + label);
                    Assert.GreaterOrEqual(record.TargetRemainingHp, 0,
                        "TargetRemainingHp 不得为负。 " + label);
                    Assert.AreEqual(
                        record.TargetRemainingHp == 0,
                        record.TargetDefeated,
                        "TargetDefeated 应与 TargetRemainingHp == 0 一致。 " + label);

                    if (record.RoundIndex != lastRound)
                    {
                        Assert.Greater(record.RoundIndex, lastRound,
                            "RoundIndex 应随回合推进递增。 " + label);
                        lastRound = record.RoundIndex;
                        expectedSequence = 1;
                    }
                    else
                    {
                        expectedSequence++;
                    }

                    Assert.AreEqual(expectedSequence, record.TurnSequenceInRound,
                        "TurnSequenceInRound 应在每个大回合内从 1 连续递增。 " + label);
                }

                // 不变量 5：BattleEnded 每场恰好 1 次，终局全员锁定站位。
                Assert.AreEqual(1, battleEndedCount, "不变量5：BattleEnded 每场必须恰好触发 1 次。 " + label);
                Assert.AreEqual(result.Outcome, endedOutcome, "BattleEnded 参数应与终局 Outcome 一致。 " + label);
                Assert.IsTrue(allUnits.All(u => u.IsSlotLocked),
                    "不变量5：终局时双方全员 IsSlotLocked 必须为 true。 " + label);
            }

            Assert.Greater(playerWinCount, 0, "200 场随机战斗应覆盖至少一次 PlayerWin。");
            Assert.Greater(enemyWinCount, 0, "200 场随机战斗应覆盖至少一次 EnemyWin。");
            TestContext.WriteLine(
                "Seed=" + seed + "：PlayerWin=" + playerWinCount
                + "，EnemyWin=" + enemyWinCount
                + "，MaxRoundsReached=" + maxRoundsReachedCount);
        }
    }
}
