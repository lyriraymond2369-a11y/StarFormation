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
    /// T03 验收测试：横排顺位索敌器 ITargetSelector / RowPriorityTargetSelector。
    /// 覆盖构造与配置边界、T01–T15 黄金真值表、动态行列泛化、异常/空集合兜底、
    /// 纯函数无副作用与顺序无关性、固定种子 200 步不变量。
    /// 仅依据任务包契约与公开接口编写，不依赖内部实现细节。
    /// </summary>
    [TestFixture]
    public class RowPriorityTargetSelectorTests
    {
        private const int DefaultRows = 3;
        private const int DefaultCols = 3;
        private const int DefaultTotalSlots = DefaultRows * DefaultCols;

        // ==================================================================
        // 测试替身：允许构造越界槽位 / 独立控制 IsAlive 与 CurrentHp / 非法配置
        // ==================================================================

        private sealed class StubCharacter : ICharacterBase
        {
            public string InstanceId { get; set; } = "stub";
            public RoleType RoleType { get; set; } = RoleType.Balanced;
            public TeamSide TeamSide { get; set; } = TeamSide.Enemy;
            public int SlotIndex { get; set; } = 1;
            public int Row => (SlotIndex - 1) % 3;
            public int Col => (SlotIndex - 1) / 3;
            public bool IsSlotLocked { get; set; }
            public int MaxHp { get; set; } = 100;
            public int CurrentHp { get; set; } = 100;
            public int Attack { get; set; } = 10;
            public int Defense { get; set; } = 10;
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

        private sealed class StubConfig : IGameConfig
        {
            public int Rows { get; set; } = DefaultRows;
            public int Cols { get; set; } = DefaultCols;
            public int MaxDeployedUnits { get; set; } = 5;
            public int TotalStages { get; set; } = 3;
            public int MaxRounds { get; set; }
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static ICharacterBase CreateRealUnit(
            TeamSide teamSide,
            int slotIndex,
            bool alive = true,
            string instanceId = null)
        {
            CharacterBase unit = new CharacterBase(
                RoleType.Balanced,
                teamSide,
                slotIndex,
                randomSource: null,
                instanceId: instanceId,
                maxHpOverride: 100,
                attackOverride: 10,
                defenseOverride: 10,
                speedOverride: 10);

            if (!alive)
            {
                unit.TakeDamage(1000);
            }

            return unit;
        }

        private static StubCharacter CreateStubUnit(
            TeamSide teamSide,
            int slotIndex,
            bool isAlive = true,
            int currentHp = 100,
            string instanceId = null)
        {
            return new StubCharacter
            {
                InstanceId = instanceId ?? "stub-" + slotIndex,
                TeamSide = teamSide,
                SlotIndex = slotIndex,
                IsAlive = isAlive,
                CurrentHp = currentHp
            };
        }

        private static RowPriorityTargetSelector CreateDefaultSelector()
        {
            return new RowPriorityTargetSelector();
        }

        private static void AssertSelectsSlot(
            ITargetSelector selector,
            ICharacterBase attacker,
            IReadOnlyList<ICharacterBase> candidates,
            int expectedSlotIndex,
            string message = null)
        {
            ICharacterBase selected = selector.SelectTarget(attacker, candidates);
            Assert.IsNotNull(selected, message ?? "SelectTarget 应返回合法目标。");
            Assert.AreEqual(expectedSlotIndex, selected.SlotIndex, message ?? "SelectTarget 命中槽位不符。");

            bool found = selector.TrySelectTarget(attacker, candidates, out ICharacterBase tried);
            Assert.IsTrue(found, message ?? "TrySelectTarget 应返回 true。");
            Assert.AreSame(selected, tried, message ?? "TrySelectTarget 的 out 参数应与 SelectTarget 一致。");
        }

        private static void AssertSelectsNothing(
            ITargetSelector selector,
            ICharacterBase attacker,
            IReadOnlyList<ICharacterBase> candidates,
            string message = null)
        {
            ICharacterBase selected = selector.SelectTarget(attacker, candidates);
            Assert.IsNull(selected, message ?? "SelectTarget 应返回 null。");

            bool found = selector.TrySelectTarget(attacker, candidates, out ICharacterBase tried);
            Assert.IsFalse(found, message ?? "TrySelectTarget 应返回 false。");
            Assert.IsNull(tried, message ?? "TrySelectTarget 失败时 target 必须为 null。");
        }

        /// <summary>
        /// 测试侧参考模型：按任务包第 2 节规则构造攻击者的横排优先级顺序（行索引从高优先到低优先）。
        /// T07.5 列主序：Row = (slotIndex - 1) % rows（横排靠竖排格数 rows 取模）。
        /// </summary>
        private static int[] BuildRowPriorityOrder(int attackerSlotIndex, int rows, int cols)
        {
            int attackerRow = (attackerSlotIndex - 1) % rows;
            List<int> order = new List<int>(rows);
            order.Add(attackerRow);
            for (int row = attackerRow - 1; row >= 0; row--)
            {
                order.Add(row);
            }

            for (int row = attackerRow + 1; row < rows; row++)
            {
                order.Add(row);
            }

            return order.ToArray();
        }

        private static int RowPriorityRank(int attackerSlotIndex, int candidateSlotIndex, int rows, int cols)
        {
            int candidateRow = (candidateSlotIndex - 1) % rows;
            int[] order = BuildRowPriorityOrder(attackerSlotIndex, rows, cols);
            return Array.IndexOf(order, candidateRow);
        }

        private static bool IsLegalEnemyCandidate(ICharacterBase attacker, ICharacterBase candidate, int totalSlots)
        {
            return candidate != null
                && candidate.TeamSide != attacker.TeamSide
                && candidate.IsAlive
                && candidate.CurrentHp > 0
                && candidate.SlotIndex >= 1
                && candidate.SlotIndex <= totalSlots;
        }

        private static List<ICharacterBase> Shuffle(
            IReadOnlyList<ICharacterBase> source,
            SeededRandomSource random)
        {
            List<ICharacterBase> copy = new List<ICharacterBase>(source);
            for (int i = copy.Count - 1; i > 0; i--)
            {
                int j = random.NextInclusive(0, i);
                ICharacterBase temp = copy[i];
                copy[i] = copy[j];
                copy[j] = temp;
            }

            return copy;
        }

        // ==================================================================
        // 构造、配置与封装契约
        // ==================================================================

        [Test]
        public void Selector_ImplementsInterface_AndIsSealed()
        {
            RowPriorityTargetSelector selector = CreateDefaultSelector();

            Assert.IsInstanceOf<ITargetSelector>(selector);
            Assert.IsTrue(typeof(RowPriorityTargetSelector).IsSealed, "RowPriorityTargetSelector 应为 sealed。");
        }

        [Test]
        public void Selector_NullConfig_ThrowsArgumentNullException()
        {
            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => new RowPriorityTargetSelector(null));

            Assert.AreEqual("config", ex.ParamName);
        }

        [TestCase(0, 3, TestName = "Constructor_InvalidConfig_RowsZero_Throws")]
        [TestCase(-1, 3, TestName = "Constructor_InvalidConfig_RowsNegative_Throws")]
        [TestCase(3, 0, TestName = "Constructor_InvalidConfig_ColsZero_Throws")]
        [TestCase(3, -1, TestName = "Constructor_InvalidConfig_ColsNegative_Throws")]
        public void Selector_InvalidConfigDimensions_ThrowsArgumentOutOfRangeException(int rows, int cols)
        {
            StubConfig config = new StubConfig { Rows = rows, Cols = cols };

            Assert.Throws<ArgumentOutOfRangeException>(() => new RowPriorityTargetSelector(config));
        }

        [Test]
        public void Selector_DefaultConstructor_UsesThreeByThreeGrid()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 9);

            // 槽位 9 合法、槽位 10 越界。
            List<ICharacterBase> withOutOfRange = new List<ICharacterBase>
            {
                CreateStubUnit(TeamSide.Enemy, 10),
                CreateRealUnit(TeamSide.Enemy, 1)
            };
            AssertSelectsSlot(selector, attacker, withOutOfRange, 1, "默认 3×3 应剔除槽位 10。");

            ICharacterBase outOfRangeAttacker = CreateStubUnit(TeamSide.Player, 10);
            AssertSelectsNothing(selector, outOfRangeAttacker, withOutOfRange, "默认 3×3 应拒绝槽位 10 的攻击者。");
        }

        [Test]
        public void Selector_ConfigConstructor_UsesConfiguredRowsAndCols()
        {
            // 2×4：共 8 槽，槽位 9 对 CharacterBase 合法但对本配置越界。
            ITargetSelector selector = new RowPriorityTargetSelector(
                new GameConfig(rows: 2, cols: 4, maxDeployedUnits: 5));

            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 6); // Row 1
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateStubUnit(TeamSide.Enemy, 9),   // 越界（> 2*4）
                CreateRealUnit(TeamSide.Enemy, 1)    // Row 0
            };
            AssertSelectsSlot(selector, attacker, candidates, 1, "2×4 配置下应过滤槽位 9，回落上方排槽位 1。");

            ICharacterBase outOfRangeAttacker = CreateStubUnit(TeamSide.Player, 9);
            AssertSelectsNothing(selector, outOfRangeAttacker, candidates, "2×4 配置下槽位 9 攻击者应被拒绝。");
        }

        [Test]
        public void Selector_CustomRows_ComputesRowsFromConfiguredRows_NotHardcodedThree()
        {
            // T07.5 列主序：rows=2、cols=4，共 8 槽，Row = (slot - 1) % 2。
            // 槽位 2 的 Row=1；若误按旧行主序 ((slot-1)/cols) 会被当作 Row=0。
            ITargetSelector selector = new RowPriorityTargetSelector(
                new GameConfig(rows: 2, cols: 4, maxDeployedUnits: 5));

            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 2); // Row 1 = (2-1)%2
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 1), // Row 0
                CreateRealUnit(TeamSide.Enemy, 3), // Row 0
                CreateRealUnit(TeamSide.Enemy, 6)  // Row 1（同排，槽位号最大但同排优先）
            };

            // 正确列主序：攻击者 Row 1 优先同排的槽位 6；错误行主序会误选槽位 1。
            AssertSelectsSlot(selector, attacker, candidates, 6,
                "2×4 配置下必须按 rows=2 列主序计算横排：Row 1 攻击者应先选同排槽位 6。");
        }

        [Test]
        public void Selector_DynamicRows_AboveRowsNearToFar_ThenBelowRowsNearToFar()
        {
            // T07.5 列主序 rows=4、cols=2：Row=(slot-1)%4。
            // Row0=[1,5], Row1=[2,6], Row2=[3,7], Row3=[4,8]。
            ITargetSelector selector = new RowPriorityTargetSelector(
                new GameConfig(rows: 4, cols: 2, maxDeployedUnits: 5));

            // 攻击者槽位 3 = Row 2：优先级 Row2 → Row1 → Row0 → Row3。
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 3);
            List<ICharacterBase> allRows = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 4), // Row 3（下方）
                CreateRealUnit(TeamSide.Enemy, 5), // Row 0（上方远）
                CreateRealUnit(TeamSide.Enemy, 2)  // Row 1（上方近）
            };
            AssertSelectsSlot(selector, attacker, allRows, 2, "4×2 列主序下 Row 2 攻击者应先选上方最近 Row 1 的槽位 2。");

            List<ICharacterBase> withoutNearAbove = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 4), // Row 3（下方）
                CreateRealUnit(TeamSide.Enemy, 5)  // Row 0（上方远）
            };
            AssertSelectsSlot(selector, attacker, withoutNearAbove, 5,
                "4×2 列主序下上方排应全部优先于下方排（先上后下）。");
        }

        [Test]
        public void Selector_StateFieldsAreAllPrivateReadOnly_AndNoPublicSetters()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            foreach (FieldInfo field in typeof(RowPriorityTargetSelector).GetFields(flags))
            {
                Assert.IsTrue(field.IsPrivate, "RowPriorityTargetSelector 实例字段必须为 private: " + field.Name);
                Assert.IsTrue(field.IsInitOnly, "RowPriorityTargetSelector 实例字段应为 readonly: " + field.Name);
            }

            foreach (PropertyInfo property in typeof(RowPriorityTargetSelector).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(
                    property.GetSetMethod(false),
                    "RowPriorityTargetSelector 属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // T01–T15 黄金验收真值表
        // ==================================================================

        // T07.5 列主序 3×3 真值表：
        // 上排 Row0 = [1,4,7]，中排 Row1 = [2,5,8]，下排 Row2 = [3,6,9]；
        // 同排内 SlotIndex 升序即 前排 → 中排 → 后排。

        [Test]
        public void T01_Row0_SameRowFirst_ThenSlotIndexAscending()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1); // Row 0
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 3), // Row 2
                CreateRealUnit(TeamSide.Enemy, 2), // Row 1
                CreateRealUnit(TeamSide.Enemy, 7), // Row 0（后排）
                CreateRealUnit(TeamSide.Enemy, 4)  // Row 0（中排）
            };

            AssertSelectsSlot(selector, attacker, candidates, 4);
        }

        [Test]
        public void T02_Row1_SameRowFirst_ThenSlotIndexAscending()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 5); // Row 1
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 1), // Row 0
                CreateRealUnit(TeamSide.Enemy, 8), // Row 1（后排）
                CreateRealUnit(TeamSide.Enemy, 2), // Row 1（前排）
                CreateRealUnit(TeamSide.Enemy, 4)  // Row 0
            };

            AssertSelectsSlot(selector, attacker, candidates, 2);
        }

        [Test]
        public void T03_Row2_SameRowFirst_ThenSlotIndexAscending()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 9); // Row 2
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 1), // Row 0
                CreateRealUnit(TeamSide.Enemy, 6), // Row 2（中排）
                CreateRealUnit(TeamSide.Enemy, 3), // Row 2（前排）
                CreateRealUnit(TeamSide.Enemy, 4)  // Row 0
            };

            AssertSelectsSlot(selector, attacker, candidates, 3);
        }

        [Test]
        public void T04_Row0_SameRowEmpty_FallsBackToRow1_SlotAscending()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1); // Row 0
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 6), // Row 2
                CreateRealUnit(TeamSide.Enemy, 5), // Row 1（中排）
                CreateRealUnit(TeamSide.Enemy, 2)  // Row 1（前排）
            };

            AssertSelectsSlot(selector, attacker, candidates, 2);
        }

        [Test]
        public void T05_Row0_Row1Empty_FallsBackToRow2_SlotAscending()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1); // Row 0
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 9), // Row 2
                CreateRealUnit(TeamSide.Enemy, 6)  // Row 2（中排）
            };

            AssertSelectsSlot(selector, attacker, candidates, 6);
        }

        [Test]
        public void T06_Row1_SameRowEmpty_PrefersAboveRowBeforeBelowRow()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 5); // Row 1
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 3), // Row 2（下方）
                CreateRealUnit(TeamSide.Enemy, 1)  // Row 0（上方）
            };

            AssertSelectsSlot(selector, attacker, candidates, 1);
        }

        [Test]
        public void T07_Row1_Row0And1Empty_FallsBackToRow2()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 5); // Row 1
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 9) // Row 2（下方）
            };

            AssertSelectsSlot(selector, attacker, candidates, 9);
        }

        [Test]
        public void T08_Row2_SameRowEmpty_PrefersNearerUpperRow()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 9); // Row 2
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 1), // Row 0（上方远）
                CreateRealUnit(TeamSide.Enemy, 5)  // Row 1（上方近）
            };

            AssertSelectsSlot(selector, attacker, candidates, 5,
                "Row 2 攻击者同排为空时应先选上方最近的 Row 1（槽位 5），再选 Row 0（槽位 1）。");
        }

        [Test]
        public void T09_Row2_Row1And2Empty_FallsBackToRow0()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 6); // Row 2
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 4) // Row 0
            };

            AssertSelectsSlot(selector, attacker, candidates, 4);
        }

        [Test]
        public void T10_SameRowDeadUnit_IsExcluded()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1); // Row 0
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 4, alive: false), // Row 0 阵亡
                CreateRealUnit(TeamSide.Enemy, 7, alive: true),  // Row 0 存活（后排）
                CreateRealUnit(TeamSide.Enemy, 2, alive: true)   // Row 1
            };

            AssertSelectsSlot(selector, attacker, candidates, 7,
                "同排阵亡单位应被剔除，同排存活槽位 7 优先于其他排。");
        }

        [Test]
        public void T11_SameTeamFriendlyUnits_AreExcluded()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Player, 1),
                CreateRealUnit(TeamSide.Player, 2),
                CreateRealUnit(TeamSide.Enemy, 4)
            };

            AssertSelectsSlot(selector, attacker, candidates, 4);
        }

        [Test]
        public void T12_NullAndOutOfRangeSlotCandidates_AreSafelySkipped()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                null,
                CreateStubUnit(TeamSide.Enemy, 0),
                CreateStubUnit(TeamSide.Enemy, 10),
                CreateRealUnit(TeamSide.Enemy, 5)
            };

            Assert.DoesNotThrow(() => AssertSelectsSlot(selector, attacker, candidates, 5));
        }

        [Test]
        public void T13_NullAttacker_ReturnsNullAndFalse()
        {
            ITargetSelector selector = CreateDefaultSelector();
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 2)
            };

            AssertSelectsNothing(selector, null, candidates);
        }

        [Test]
        public void T13_DeadAttacker_ReturnsNullAndFalse()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase deadAttacker = CreateRealUnit(TeamSide.Player, 1, alive: false);
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 2)
            };

            AssertSelectsNothing(selector, deadAttacker, candidates);
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-5)]
        public void T13_OutOfRangeAttackerSlot_ReturnsNullAndFalse(int attackerSlot)
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateStubUnit(TeamSide.Player, attackerSlot);
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 2)
            };

            AssertSelectsNothing(selector, attacker, candidates);
        }

        [Test]
        public void T13_AttackerAliveFlagAndHpInconsistent_ReturnsNullAndFalse()
        {
            ITargetSelector selector = CreateDefaultSelector();
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 2)
            };

            ICharacterBase aliveFlagWithZeroHp = CreateStubUnit(TeamSide.Player, 1, isAlive: true, currentHp: 0);
            AssertSelectsNothing(selector, aliveFlagWithZeroHp, candidates, "IsAlive=true 但 CurrentHp<=0 的攻击者应被拒绝。");

            ICharacterBase deadFlagWithPositiveHp = CreateStubUnit(TeamSide.Player, 1, isAlive: false, currentHp: 50);
            AssertSelectsNothing(selector, deadFlagWithPositiveHp, candidates, "IsAlive=false 的攻击者应被拒绝。");
        }

        [Test]
        public void T13_NullOrEmptyCandidatePool_ReturnsNullAndFalse()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);

            AssertSelectsNothing(selector, attacker, null);
            AssertSelectsNothing(selector, attacker, new List<ICharacterBase>());
            AssertSelectsNothing(selector, attacker, Array.Empty<ICharacterBase>());
        }

        [Test]
        public void T13_AllCandidatesDeadFriendlyOrOutOfRange_ReturnsNullAndFalse()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);

            List<ICharacterBase> allDead = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 1, alive: false),
                CreateRealUnit(TeamSide.Enemy, 5, alive: false)
            };
            AssertSelectsNothing(selector, attacker, allDead, "全阵亡候选池应返回 null。");

            List<ICharacterBase> allFriendly = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Player, 2),
                CreateRealUnit(TeamSide.Player, 4)
            };
            AssertSelectsNothing(selector, attacker, allFriendly, "全同阵营候选池应返回 null。");

            List<ICharacterBase> allOutOfRange = new List<ICharacterBase>
            {
                CreateStubUnit(TeamSide.Enemy, 0),
                CreateStubUnit(TeamSide.Enemy, 10)
            };
            AssertSelectsNothing(selector, attacker, allOutOfRange, "全越界槽位候选池应返回 null。");
        }

        [Test]
        public void T14_EnemyAttacker_PerspectiveIsSymmetric()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Enemy, 6); // Row 2
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Player, 7), // Row 0
                CreateRealUnit(TeamSide.Player, 3), // Row 2（同排）
                CreateRealUnit(TeamSide.Enemy, 5)   // 同阵营，应剔除
            };

            AssertSelectsSlot(selector, attacker, candidates, 3);
        }

        [Test]
        public void T15_ReversedCandidateInput_ProducesSameResultAsT04()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1); // Row 0
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 2), // Row 1
                CreateRealUnit(TeamSide.Enemy, 5), // Row 1
                CreateRealUnit(TeamSide.Enemy, 6)  // Row 2
            };

            AssertSelectsSlot(selector, attacker, candidates, 2);
        }

        // ==================================================================
        // T07.5 列主序专项回归：同画面横排严禁跳过前排单位
        // ==================================================================

        [Test]
        public void T075_EnemySlot5_AttacksSurvivingPlayerSlots2_5_8_MustHitSlot2First()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Enemy, 5); // 中排 Row = (5-1)%3 = 1
            ICharacterBase front = CreateRealUnit(TeamSide.Player, 2, instanceId: "player-2");
            ICharacterBase middle = CreateRealUnit(TeamSide.Player, 5, instanceId: "player-5");
            ICharacterBase back = CreateRealUnit(TeamSide.Player, 8, instanceId: "player-8");

            // 候选顺序故意把 2 号位放最后，排除“按输入顺序碰巧选中”的假通过。
            List<ICharacterBase> candidates = new List<ICharacterBase> { middle, back, front };

            ICharacterBase target = selector.SelectTarget(attacker, candidates);

            Assert.AreSame(front, target, "敌方 5 号位攻击我方存活 [2,5,8] 时，必须先打同排最前的 2 号位。");
            Assert.AreEqual(2, target.SlotIndex);

            // 逐项排列组合验证：只要 2 号位存活，无论候选如何打乱都必须先打 2。
            List<ICharacterBase> pool = new List<ICharacterBase> { front, middle, back };
            SeededRandomSource random = new SeededRandomSource(20261223);
            for (int i = 0; i < 10; i++)
            {
                Assert.AreSame(front, selector.SelectTarget(attacker, Shuffle(pool, random)),
                    "第 " + i + " 次乱序后仍必须先命中 2 号位。");
            }

            // 2 号位阵亡后，再顺位命中同为中排的 5 号位，仍不得跳到后排 8 号位。
            front.TakeDamage(front.CurrentHp);
            Assert.AreSame(middle, selector.SelectTarget(attacker, candidates),
                "2 号位阵亡后应命中同排中排的 5 号位，而非后排 8 号位。");

            // 2、5 均阵亡后才允许命中后排 8 号位。
            middle.TakeDamage(middle.CurrentHp);
            Assert.AreSame(back, selector.SelectTarget(attacker, candidates),
                "前排与中排均阵亡后才命中后排 8 号位。");
        }

        [Test]
        public void T075_ColumnMajorTruthTable_AllAttackers_SelectFrontmostInSameVisualRow()
        {
            // 列主序：上排 Row0=[1,4,7]，中排 Row1=[2,5,8]，下排 Row2=[3,6,9]。
            // 攻击者在任意槽位、敌方 1..9 全部存活时，必须命中同横排最靠前（SlotIndex 最小）的单位：
            // Row0→1，Row1→2，Row2→3。旧行主序会错选 1/4/7，本断言可防回归。
            ITargetSelector selector = CreateDefaultSelector();
            List<ICharacterBase> allEnemies = new List<ICharacterBase>();
            for (int slot = 1; slot <= 9; slot++)
            {
                allEnemies.Add(CreateRealUnit(TeamSide.Enemy, slot, instanceId: "enemy-" + slot));
            }

            for (int attackerSlot = 1; attackerSlot <= 9; attackerSlot++)
            {
                ICharacterBase attacker = CreateRealUnit(TeamSide.Player, attackerSlot);
                int attackerRow = (attackerSlot - 1) % 3;
                int expectedSlot = attackerRow + 1;

                ICharacterBase target = selector.SelectTarget(attacker, allEnemies);

                Assert.IsNotNull(target, "攻击者槽位 " + attackerSlot + " 应命中目标。");
                Assert.AreEqual(expectedSlot, target.SlotIndex,
                    "攻击者槽位 " + attackerSlot + "（Row " + attackerRow + "）应命中同横排最前的槽位 " + expectedSlot + "。");
            }
        }

        [Test]
        public void T075_GridCoordAndCharacterBaseAgreeWithColumnMajorRow()
        {
            // 校验索敌使用的行号与公开的 CharacterBase.Row 完全一致，避免“界面按列主序、逻辑按行主序”的脱节。
            ITargetSelector selector = CreateDefaultSelector();

            for (int slot = 1; slot <= 9; slot++)
            {
                ICharacterBase attacker = CreateRealUnit(TeamSide.Player, slot);
                int expectedFrontSlotInRow = attacker.Row + 1; // Row0→1, Row1→2, Row2→3

                ICharacterBase frontInSameRow = CreateRealUnit(TeamSide.Enemy, expectedFrontSlotInRow, instanceId: "front");
                ICharacterBase otherRowUnit = CreateRealUnit(
                    TeamSide.Enemy,
                    ((attacker.Row + 1) % 3) + 1,
                    instanceId: "other-row");

                List<ICharacterBase> candidates = new List<ICharacterBase> { otherRowUnit, frontInSameRow };
                Assert.AreSame(frontInSameRow, selector.SelectTarget(attacker, candidates),
                    "槽位 " + slot + " 攻击者（Row=" + attacker.Row + "）应优先命中同 Row 的槽位 " + expectedFrontSlotInRow + "。");
            }
        }

        // ==================================================================
        // 补充边界：存活双条件、重复引用、乱序稳定、纯函数无副作用
        // ==================================================================

        [Test]
        public void CandidateAliveFlagAndHpInconsistent_AreExcluded()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 5);
            List<ICharacterBase> candidates = new List<ICharacterBase>
            {
                CreateStubUnit(TeamSide.Enemy, 4, isAlive: true, currentHp: 0),
                CreateStubUnit(TeamSide.Enemy, 5, isAlive: false, currentHp: 50),
                CreateRealUnit(TeamSide.Enemy, 2)
            };

            AssertSelectsSlot(selector, attacker, candidates, 2,
                "IsAlive=true 但 CurrentHp<=0 或 IsAlive=false 的候选都必须被剔除。");
        }

        [Test]
        public void DuplicateCandidateReferences_DoNotThrow_AndResultIsStable()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);
            ICharacterBase slot3 = CreateRealUnit(TeamSide.Enemy, 3, instanceId: "dup-3");
            ICharacterBase slot2 = CreateRealUnit(TeamSide.Enemy, 2, instanceId: "dup-2");
            List<ICharacterBase> candidates = new List<ICharacterBase> { slot3, slot3, slot2, slot3, slot2 };

            ICharacterBase target = selector.SelectTarget(attacker, candidates);

            Assert.AreSame(slot2, target);
            Assert.IsTrue(selector.TrySelectTarget(attacker, candidates, out ICharacterBase tried));
            Assert.AreSame(slot2, tried);

            List<ICharacterBase> onlySameReference = new List<ICharacterBase> { slot3, slot3, slot3 };
            Assert.AreSame(slot3, selector.SelectTarget(attacker, onlySameReference));
        }

        [Test]
        public void CandidateInputOrder_DoesNotAffectResult()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1);
            List<ICharacterBase> pool = new List<ICharacterBase>
            {
                CreateRealUnit(TeamSide.Enemy, 3, instanceId: "c3"),
                CreateRealUnit(TeamSide.Enemy, 2, instanceId: "c2"),
                CreateRealUnit(TeamSide.Enemy, 4, instanceId: "c4"),
                CreateRealUnit(TeamSide.Enemy, 6, instanceId: "c6"),
                CreateRealUnit(TeamSide.Enemy, 5, instanceId: "c5"),
                CreateRealUnit(TeamSide.Enemy, 7, instanceId: "c7")
            };
            ICharacterBase expected = pool.Single(u => u.InstanceId == "c4");
            SeededRandomSource random = new SeededRandomSource(2026);

            Assert.AreSame(expected, selector.SelectTarget(attacker, pool));
            Assert.AreSame(expected, selector.SelectTarget(attacker, pool.AsEnumerable().Reverse().ToList()));

            for (int i = 0; i < 25; i++)
            {
                List<ICharacterBase> shuffled = Shuffle(pool, random);
                Assert.AreSame(expected, selector.SelectTarget(attacker, shuffled),
                    "第 " + i + " 次洗牌后结果应与输入顺序无关。");
            }
        }

        [Test]
        public void SelectTarget_IsPureFunction_DoesNotMutateUnitsEventsOrCandidateList()
        {
            ITargetSelector selector = CreateDefaultSelector();
            ICharacterBase attacker = CreateRealUnit(TeamSide.Player, 1, instanceId: "attacker");
            ICharacterBase candidateA = CreateRealUnit(TeamSide.Enemy, 3, instanceId: "a");
            ICharacterBase candidateB = CreateRealUnit(TeamSide.Enemy, 2, instanceId: "b");
            ICharacterBase candidateC = CreateRealUnit(TeamSide.Enemy, 4, alive: false, instanceId: "c");
            ICharacterBase friendly = CreateRealUnit(TeamSide.Player, 5, instanceId: "friendly");

            candidateA.LockSlot();
            friendly.LockSlot();

            List<ICharacterBase> candidates = new List<ICharacterBase> { candidateA, candidateB, candidateC, friendly, null };
            ICharacterBase[] originalOrder = candidates.ToArray();

            List<ICharacterBase> allUnits = new List<ICharacterBase> { attacker, candidateA, candidateB, candidateC, friendly };
            Dictionary<ICharacterBase, int> hpBefore = allUnits.ToDictionary(u => u, u => u.CurrentHp);
            Dictionary<ICharacterBase, int> slotBefore = allUnits.ToDictionary(u => u, u => u.SlotIndex);
            Dictionary<ICharacterBase, bool> lockBefore = allUnits.ToDictionary(u => u, u => u.IsSlotLocked);

            int hpChangedEvents = 0;
            int diedEvents = 0;
            int slotChangedEvents = 0;
            foreach (ICharacterBase unit in allUnits)
            {
                unit.HpChanged += (u, prev, cur) => hpChangedEvents++;
                unit.Died += u => diedEvents++;
                unit.SlotChanged += (u, prev, cur) => slotChangedEvents++;
            }

            AssertSelectsSlot(selector, attacker, candidates, 2);
            AssertSelectsNothing(selector, null, candidates);
            AssertSelectsNothing(selector, attacker, null);

            Assert.AreEqual(0, hpChangedEvents, "索敌不得触发 HpChanged。");
            Assert.AreEqual(0, diedEvents, "索敌不得触发 Died。");
            Assert.AreEqual(0, slotChangedEvents, "索敌不得触发 SlotChanged。");

            foreach (ICharacterBase unit in allUnits)
            {
                Assert.AreEqual(hpBefore[unit], unit.CurrentHp, "索敌不得修改 CurrentHp: " + unit.InstanceId);
                Assert.AreEqual(slotBefore[unit], unit.SlotIndex, "索敌不得修改 SlotIndex: " + unit.InstanceId);
                Assert.AreEqual(lockBefore[unit], unit.IsSlotLocked, "索敌不得修改 IsSlotLocked: " + unit.InstanceId);
            }

            Assert.AreEqual(originalOrder.Length, candidates.Count, "索敌不得增删候选集合元素。");
            for (int i = 0; i < originalOrder.Length; i++)
            {
                Assert.AreSame(originalOrder[i], candidates[i], "索敌不得重排候选集合: index=" + i);
            }
        }

        // ==================================================================
        // 固定种子 200 步不变量（任务包第 7 节）
        // ==================================================================

        [TestCase(42, 3, 3, TestName = "Invariants_Seed42_3x3")]
        [TestCase(2024, 3, 3, TestName = "Invariants_Seed2024_3x3")]
        [TestCase(7, 2, 4, TestName = "Invariants_Seed7_2x4")]
        [TestCase(99, 4, 2, TestName = "Invariants_Seed99_4x2")]
        public void FixedSeed_200StepInvariants(int seed, int rows, int cols)
        {
            int totalSlots = rows * cols;
            ITargetSelector selector = new RowPriorityTargetSelector(
                new GameConfig(rows: rows, cols: cols, maxDeployedUnits: Math.Min(5, totalSlots)));
            SeededRandomSource random = new SeededRandomSource(seed);

            int selectedCount = 0;
            int nullCount = 0;

            const int totalSteps = 200;
            for (int step = 0; step < totalSteps; step++)
            {
                string label = $"seed={seed}, rows={rows}, cols={cols}, step={step}";

                int attackerSlot = random.NextInclusive(1, totalSlots);
                TeamSide attackerSide = random.NextInclusive(0, 1) == 0 ? TeamSide.Player : TeamSide.Enemy;
                ICharacterBase attacker = CreateRealUnit(
                    attackerSide, attackerSlot, alive: true, instanceId: "atk-" + step);

                int candidateCount = random.NextInclusive(0, 8);
                List<ICharacterBase> candidates = new List<ICharacterBase>(candidateCount);
                List<ICharacterBase> unitsInPool = new List<ICharacterBase>();

                // 真实棋盘中每个槽位至多一个单位（GridFormation 唯一槽位约束），
                // 因此候选池中的非 null 单位使用互不重复的随机槽位。
                List<int> shuffledSlots = new List<int>(totalSlots);
                for (int slot = 1; slot <= totalSlots; slot++)
                {
                    shuffledSlots.Add(slot);
                }

                for (int i = shuffledSlots.Count - 1; i > 0; i--)
                {
                    int j = random.NextInclusive(0, i);
                    int tempSlot = shuffledSlots[i];
                    shuffledSlots[i] = shuffledSlots[j];
                    shuffledSlots[j] = tempSlot;
                }

                int nextSlotCursor = 0;
                for (int i = 0; i < candidateCount; i++)
                {
                    ICharacterBase candidate;
                    if (random.NextInclusive(0, 9) == 0)
                    {
                        candidate = null;
                    }
                    else
                    {
                        int slot = shuffledSlots[nextSlotCursor % totalSlots];
                        nextSlotCursor++;
                        TeamSide side = random.NextInclusive(0, 1) == 0 ? TeamSide.Player : TeamSide.Enemy;
                        bool alive = random.NextInclusive(0, 4) != 0;
                        candidate = CreateRealUnit(side, slot, alive, "cand-" + step + "-" + i);
                        unitsInPool.Add(candidate);
                    }

                    candidates.Add(candidate);
                }

                // 调用前快照：候选列表顺序 + 所有单位状态。
                ICharacterBase[] orderBefore = candidates.ToArray();
                Dictionary<ICharacterBase, int> hpBefore = unitsInPool.ToDictionary(u => u, u => u.CurrentHp);
                Dictionary<ICharacterBase, int> slotBefore = unitsInPool.ToDictionary(u => u, u => u.SlotIndex);
                Dictionary<ICharacterBase, bool> lockBefore = unitsInPool.ToDictionary(u => u, u => u.IsSlotLocked);
                int attackerHpBefore = attacker.CurrentHp;
                int attackerSlotBefore = attacker.SlotIndex;
                bool attackerLockBefore = attacker.IsSlotLocked;

                ICharacterBase target = selector.SelectTarget(attacker, candidates);
                bool found = selector.TrySelectTarget(attacker, candidates, out ICharacterBase tried);

                // TrySelectTarget 与 SelectTarget 一致性。
                Assert.AreEqual(target != null, found, "TrySelectTarget 返回值与 SelectTarget 不一致。 " + label);
                if (target != null)
                {
                    Assert.AreSame(target, tried, "TrySelectTarget 的 out 参数与 SelectTarget 不一致。 " + label);
                }
                else
                {
                    Assert.IsNull(tried, "TrySelectTarget 失败时 target 必须为 null。 " + label);
                }

                List<ICharacterBase> legalEnemies = candidates
                    .Where(c => IsLegalEnemyCandidate(attacker, c, totalSlots))
                    .ToList();

                if (target == null)
                {
                    nullCount++;
                    Assert.IsEmpty(legalEnemies, "存在合法敌方候选时不应返回 null。 " + label);
                }
                else
                {
                    selectedCount++;

                    // 不变量 1：目标合法性。
                    Assert.IsTrue(target.IsAlive, "不变量1：目标必须存活。 " + label);
                    Assert.Greater(target.CurrentHp, 0, "不变量1：目标 CurrentHp 必须 > 0。 " + label);
                    Assert.AreNotEqual(attacker.TeamSide, target.TeamSide, "不变量1：目标必须为敌方。 " + label);
                    Assert.That(target.SlotIndex, Is.InRange(1, totalSlots), "不变量1：目标槽位越界。 " + label);
                    Assert.IsTrue(candidates.Any(c => ReferenceEquals(c, target)),
                        "不变量1：目标必须来自候选池。 " + label);

                    int targetRank = RowPriorityRank(attacker.SlotIndex, target.SlotIndex, rows, cols);
                    int targetRow = (target.SlotIndex - 1) % rows;

                    foreach (ICharacterBase other in legalEnemies)
                    {
                        // 不变量 2：所选横排优先级不低于其他任何合法敌方目标。
                        int otherRank = RowPriorityRank(attacker.SlotIndex, other.SlotIndex, rows, cols);
                        Assert.LessOrEqual(targetRank, otherRank,
                            "不变量2：存在横排优先级更高的合法敌方目标。 " + label +
                            $" target={target.SlotIndex}, other={other.SlotIndex}");

                        // 不变量 3：同排内不存在 SlotIndex 更小的合法敌方目标。
                        int otherRow = (other.SlotIndex - 1) % rows;
                        if (otherRow == targetRow)
                        {
                            Assert.GreaterOrEqual(other.SlotIndex, target.SlotIndex,
                                "不变量3：同排内存在 SlotIndex 更小的合法敌方目标。 " + label +
                                $" target={target.SlotIndex}, other={other.SlotIndex}");
                        }
                    }
                }

                // 不变量 4：顺序无关性（同一候选池洗牌后 InstanceId 严格相同）。
                List<ICharacterBase> shuffled = Shuffle(candidates, random);
                ICharacterBase shuffledTarget = selector.SelectTarget(attacker, shuffled);
                if (target == null)
                {
                    Assert.IsNull(shuffledTarget, "不变量4：洗牌后仍应无目标。 " + label);
                }
                else
                {
                    Assert.IsNotNull(shuffledTarget, "不变量4：洗牌后不应丢失目标。 " + label);
                    Assert.AreEqual(target.InstanceId, shuffledTarget.InstanceId,
                        "不变量4：洗牌后返回的 InstanceId 必须严格相同。 " + label);
                }

                // 不变量 5：纯函数性（攻击者/候选单位状态与候选列表顺序均不变）。
                Assert.AreEqual(attackerHpBefore, attacker.CurrentHp, "不变量5：攻击者 CurrentHp 被修改。 " + label);
                Assert.AreEqual(attackerSlotBefore, attacker.SlotIndex, "不变量5：攻击者 SlotIndex 被修改。 " + label);
                Assert.AreEqual(attackerLockBefore, attacker.IsSlotLocked, "不变量5：攻击者 IsSlotLocked 被修改。 " + label);

                foreach (ICharacterBase unit in unitsInPool)
                {
                    Assert.AreEqual(hpBefore[unit], unit.CurrentHp, "不变量5：候选 CurrentHp 被修改。 " + label);
                    Assert.AreEqual(slotBefore[unit], unit.SlotIndex, "不变量5：候选 SlotIndex 被修改。 " + label);
                    Assert.AreEqual(lockBefore[unit], unit.IsSlotLocked, "不变量5：候选 IsSlotLocked 被修改。 " + label);
                }

                Assert.AreEqual(orderBefore.Length, candidates.Count, "不变量5：候选列表长度被修改。 " + label);
                for (int i = 0; i < orderBefore.Length; i++)
                {
                    Assert.AreSame(orderBefore[i], candidates[i], "不变量5：候选列表顺序被修改。 " + label + $", index={i}");
                }
            }

            Assert.Greater(selectedCount, 0, "固定种子循环应至少命中一次目标。");
            Assert.Greater(nullCount, 0, "固定种子循环应至少覆盖一次无目标场景。");
        }
    }
}
