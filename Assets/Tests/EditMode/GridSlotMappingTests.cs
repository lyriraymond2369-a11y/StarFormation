using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T07 GridSlotMapping 纯静态九宫格视觉镜像映射的 EditMode 单测。
    /// 覆盖黄金真值表 A01（我方 7-4-1 / 8-5-2 / 9-6-3）与 A02（敌方 1-4-7 / 2-5-8 / 3-6-9），
    /// 以及输入校验、正反向映射一致性、只读快照与值类型契约。
    /// </summary>
    [TestFixture]
    public class GridSlotMappingTests
    {
        // 金标准真值表（行主序 9 格，从左上到右下）
        private static readonly int[] PlayerGoldenOrder = { 7, 4, 1, 8, 5, 2, 9, 6, 3 };
        private static readonly int[] EnemyGoldenOrder = { 1, 4, 7, 2, 5, 8, 3, 6, 9 };

        private static readonly TeamSide[] AllSides = { TeamSide.Player, TeamSide.Enemy };

        // ==================================================================
        // A01 / A02：黄金排列真值表
        // ==================================================================

        [Test]
        public void A01_Player_RowMajorOrder_MatchesGoldenTruthTable()
        {
            IReadOnlyList<int> order = GridSlotMapping.GetRowMajorSlotOrder(TeamSide.Player);

            Assert.AreEqual(9, order.Count);
            CollectionAssert.AreEqual(PlayerGoldenOrder, order.ToArray(),
                "A01：我方棋盘行主序必须为 7-4-1 / 8-5-2 / 9-6-3。");
        }

        [Test]
        public void A02_Enemy_RowMajorOrder_MatchesGoldenTruthTable()
        {
            IReadOnlyList<int> order = GridSlotMapping.GetRowMajorSlotOrder(TeamSide.Enemy);

            Assert.AreEqual(9, order.Count);
            CollectionAssert.AreEqual(EnemyGoldenOrder, order.ToArray(),
                "A02：敌方棋盘行主序必须为 1-4-7 / 2-5-8 / 3-6-9。");
        }

        [Test]
        public void A01_Player_ToUiPosition_MatchesGoldenTruthTable()
        {
            // 金标准二维排布：从上到下三行
            int[][] expected =
            {
                new[] { 7, 4, 1 },
                new[] { 8, 5, 2 },
                new[] { 9, 6, 3 }
            };

            for (int row = 0; row < GridSlotMapping.GridSize; row++)
            {
                for (int col = 0; col < GridSlotMapping.GridSize; col++)
                {
                    int slotIndex = expected[row][col];
                    UiGridPosition position = GridSlotMapping.ToUiPosition(TeamSide.Player, slotIndex);

                    Assert.AreEqual(row, position.Row, "A01：我方槽位 " + slotIndex + " 行号不符。");
                    Assert.AreEqual(col, position.Col, "A01：我方槽位 " + slotIndex + " 列号不符。");
                }
            }
        }

        [Test]
        public void A02_Enemy_ToUiPosition_MatchesGoldenTruthTable()
        {
            int[][] expected =
            {
                new[] { 1, 4, 7 },
                new[] { 2, 5, 8 },
                new[] { 3, 6, 9 }
            };

            for (int row = 0; row < GridSlotMapping.GridSize; row++)
            {
                for (int col = 0; col < GridSlotMapping.GridSize; col++)
                {
                    int slotIndex = expected[row][col];
                    UiGridPosition position = GridSlotMapping.ToUiPosition(TeamSide.Enemy, slotIndex);

                    Assert.AreEqual(row, position.Row, "A02：敌方槽位 " + slotIndex + " 行号不符。");
                    Assert.AreEqual(col, position.Col, "A02：敌方槽位 " + slotIndex + " 列号不符。");
                }
            }
        }

        // ==================================================================
        // 镜像对称性：同槽位左右水平镜像（Row 相同，Col 互补）
        // ==================================================================

        [Test]
        public void SameSlot_PlayerAndEnemy_AreHorizontalMirrors_ForAllSlots()
        {
            for (int slot = GridSlotMapping.MinSlotIndex; slot <= GridSlotMapping.MaxSlotIndex; slot++)
            {
                UiGridPosition playerPos = GridSlotMapping.ToUiPosition(TeamSide.Player, slot);
                UiGridPosition enemyPos = GridSlotMapping.ToUiPosition(TeamSide.Enemy, slot);

                Assert.AreEqual(playerPos.Row, enemyPos.Row, "同槽位左右行号必须一致，槽位 " + slot);
                Assert.AreEqual(GridSlotMapping.GridSize - 1, playerPos.Col + enemyPos.Col,
                    "同槽位左右列号必须互补镜像，槽位 " + slot);
            }
        }

        [Test]
        public void FrontRowSlots_AreClosestToCenterLine()
        {
            // 我方前排朝右（列 2 靠中线）；敌方前排朝左（列 0 靠中线）
            foreach (int slot in new[] { 1, 2, 3 })
            {
                Assert.AreEqual(2, GridSlotMapping.ToUiPosition(TeamSide.Player, slot).Col,
                    "我方前排槽位 " + slot + " 应位于最右列（靠中线）。");
                Assert.AreEqual(0, GridSlotMapping.ToUiPosition(TeamSide.Enemy, slot).Col,
                    "敌方前排槽位 " + slot + " 应位于最左列（靠中线）。");
            }

            // 我方后排 7/8/9 靠最左列；敌方后排靠最右列
            foreach (int slot in new[] { 7, 8, 9 })
            {
                Assert.AreEqual(0, GridSlotMapping.ToUiPosition(TeamSide.Player, slot).Col);
                Assert.AreEqual(2, GridSlotMapping.ToUiPosition(TeamSide.Enemy, slot).Col);
            }
        }

        // ==================================================================
        // 线性索引与坐标一致性
        // ==================================================================

        [Test]
        public void ToUiLinearIndex_MatchesRowMajorConventions_ForAllSlots()
        {
            foreach (TeamSide side in AllSides)
            {
                IReadOnlyList<int> order = GridSlotMapping.GetRowMajorSlotOrder(side);

                for (int linear = 0; linear < GridSlotMapping.SlotCount; linear++)
                {
                    int slotIndex = order[linear];
                    UiGridPosition position = GridSlotMapping.ToUiPosition(side, slotIndex);

                    Assert.AreEqual(linear, position.Row * GridSlotMapping.GridSize + position.Col,
                        side + " 槽位 " + slotIndex + " 的行主序线性索引不一致。");
                    Assert.AreEqual(linear, position.LinearIndex, "UiGridPosition.LinearIndex 计算错误。");
                    Assert.AreEqual(linear, GridSlotMapping.ToUiLinearIndex(side, slotIndex),
                        side + " 槽位 " + slotIndex + " 的 ToUiLinearIndex 结果不一致。");
                }
            }
        }

        [Test]
        public void GetRowMajorSlotOrder_IsPermutationOfOneToNine([Values(TeamSide.Player, TeamSide.Enemy)] TeamSide side)
        {
            IReadOnlyList<int> order = GridSlotMapping.GetRowMajorSlotOrder(side);

            int[] sorted = order.OrderBy(v => v).ToArray();
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, sorted,
                "行主序表必须是 1..9 的完整排列，不得重复或遗漏。");
        }

        // ==================================================================
        // 反向映射与双向往返
        // ==================================================================

        [Test]
        public void ToSlotIndex_RoundTrips_ToUiPosition_ForAllSlotsAndSides()
        {
            foreach (TeamSide side in AllSides)
            {
                for (int slot = GridSlotMapping.MinSlotIndex; slot <= GridSlotMapping.MaxSlotIndex; slot++)
                {
                    UiGridPosition position = GridSlotMapping.ToUiPosition(side, slot);
                    int restored = GridSlotMapping.ToSlotIndex(side, position.Row, position.Col);

                    Assert.AreEqual(slot, restored, side + " 槽位 " + slot + " 正反向映射不一致。");
                }
            }
        }

        [Test]
        public void ToSlotIndexFromLinearIndex_RoundTrips_WithToUiLinearIndex()
        {
            foreach (TeamSide side in AllSides)
            {
                for (int slot = GridSlotMapping.MinSlotIndex; slot <= GridSlotMapping.MaxSlotIndex; slot++)
                {
                    int linear = GridSlotMapping.ToUiLinearIndex(side, slot);
                    int restored = GridSlotMapping.ToSlotIndexFromLinearIndex(side, linear);

                    Assert.AreEqual(slot, restored, side + " 槽位 " + slot + " 线性索引往返不一致。");
                }

                // 线性索引 0..8 直接与金标准表逐项对应
                int[] golden = side == TeamSide.Player ? PlayerGoldenOrder : EnemyGoldenOrder;
                for (int linear = 0; linear < GridSlotMapping.SlotCount; linear++)
                {
                    Assert.AreEqual(golden[linear],
                        GridSlotMapping.ToSlotIndexFromLinearIndex(side, linear),
                        side + " 线性索引 " + linear + " 应映射到金标准槽位。");
                }
            }
        }

        [Test]
        public void ToSlotIndex_ReverseTruthTable_MatchesExpectedSlots()
        {
            // 显式反向真值表断言，防止正反两向同时写错却仍往返自洽
            Assert.AreEqual(7, GridSlotMapping.ToSlotIndex(TeamSide.Player, 0, 0));
            Assert.AreEqual(4, GridSlotMapping.ToSlotIndex(TeamSide.Player, 0, 1));
            Assert.AreEqual(1, GridSlotMapping.ToSlotIndex(TeamSide.Player, 0, 2));
            Assert.AreEqual(5, GridSlotMapping.ToSlotIndex(TeamSide.Player, 1, 1));
            Assert.AreEqual(3, GridSlotMapping.ToSlotIndex(TeamSide.Player, 2, 2));

            Assert.AreEqual(1, GridSlotMapping.ToSlotIndex(TeamSide.Enemy, 0, 0));
            Assert.AreEqual(4, GridSlotMapping.ToSlotIndex(TeamSide.Enemy, 0, 1));
            Assert.AreEqual(7, GridSlotMapping.ToSlotIndex(TeamSide.Enemy, 0, 2));
            Assert.AreEqual(5, GridSlotMapping.ToSlotIndex(TeamSide.Enemy, 1, 1));
            Assert.AreEqual(9, GridSlotMapping.ToSlotIndex(TeamSide.Enemy, 2, 2));
        }

        // ==================================================================
        // 常量与只读快照契约
        // ==================================================================

        [Test]
        public void Constants_MatchNineSlotThreeByThreeContract()
        {
            Assert.AreEqual(3, GridSlotMapping.GridSize);
            Assert.AreEqual(9, GridSlotMapping.SlotCount);
            Assert.AreEqual(1, GridSlotMapping.MinSlotIndex);
            Assert.AreEqual(9, GridSlotMapping.MaxSlotIndex);
            Assert.AreEqual(GridSlotMapping.GridSize * GridSlotMapping.GridSize, GridSlotMapping.SlotCount);
        }

        [Test]
        public void GetRowMajorSlotOrder_ReturnsReadOnlySnapshot_CannotBeMutated()
        {
            foreach (TeamSide side in AllSides)
            {
                IReadOnlyList<int> order = GridSlotMapping.GetRowMajorSlotOrder(side);
                IList<int> asList = order as IList<int>;

                Assert.IsNotNull(asList, "返回列表应可转换为 IList<int> 以便校验只读性。");
                Assert.IsTrue(asList.IsReadOnly, "返回的槽位顺序应为只读集合。");
                Assert.Throws<NotSupportedException>(() => asList[0] = 99, "不应允许外部改写映射表。");
            }
        }

        [Test]
        public void GetRowMajorSlotOrder_RepeatedCalls_AreStableAndComplete()
        {
            foreach (TeamSide side in AllSides)
            {
                int[] first = GridSlotMapping.GetRowMajorSlotOrder(side).ToArray();
                int[] second = GridSlotMapping.GetRowMajorSlotOrder(side).ToArray();

                CollectionAssert.AreEqual(first, second, "重复读取映射表不得发生变化。");
                Assert.AreEqual(GridSlotMapping.SlotCount, first.Length);
            }
        }

        // ==================================================================
        // 非法入参校验
        // ==================================================================

        [TestCase((TeamSide)(-1))]
        [TestCase((TeamSide)2)]
        [TestCase((TeamSide)99)]
        public void GetRowMajorSlotOrder_InvalidTeamSide_ThrowsArgumentOutOfRangeException(TeamSide side)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.GetRowMajorSlotOrder(side));
            Assert.AreEqual("teamSide", ex.ParamName);
        }

        [TestCase((TeamSide)(-1))]
        [TestCase((TeamSide)2)]
        public void ToUiPosition_InvalidTeamSide_Throws(TeamSide side)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToUiPosition(side, 1));
            Assert.AreEqual("teamSide", ex.ParamName);
        }

        [TestCase((TeamSide)(-1))]
        [TestCase((TeamSide)2)]
        public void ToUiLinearIndex_InvalidTeamSide_Throws(TeamSide side)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToUiLinearIndex(side, 1));
            Assert.AreEqual("teamSide", ex.ParamName);
        }

        [TestCase((TeamSide)(-1))]
        [TestCase((TeamSide)2)]
        public void ToSlotIndex_InvalidTeamSide_Throws(TeamSide side)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToSlotIndex(side, 0, 0));
            Assert.AreEqual("teamSide", ex.ParamName);
        }

        [TestCase((TeamSide)(-1))]
        [TestCase((TeamSide)2)]
        public void ToSlotIndexFromLinearIndex_InvalidTeamSide_Throws(TeamSide side)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToSlotIndexFromLinearIndex(side, 0));
            Assert.AreEqual("teamSide", ex.ParamName);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(10)]
        [TestCase(100)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void ToUiPosition_InvalidSlotIndex_ThrowsArgumentOutOfRangeException(int slotIndex)
        {
            foreach (TeamSide side in AllSides)
            {
                ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                    () => GridSlotMapping.ToUiPosition(side, slotIndex));
                Assert.AreEqual("slotIndex", ex.ParamName);
            }
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(10)]
        [TestCase(100)]
        public void ToUiLinearIndex_InvalidSlotIndex_ThrowsArgumentOutOfRangeException(int slotIndex)
        {
            foreach (TeamSide side in AllSides)
            {
                ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                    () => GridSlotMapping.ToUiLinearIndex(side, slotIndex));
                Assert.AreEqual("slotIndex", ex.ParamName);
            }
        }

        [TestCase(-1, 0)]
        [TestCase(3, 0)]
        [TestCase(0, -1)]
        [TestCase(0, 3)]
        [TestCase(3, 3)]
        [TestCase(int.MinValue, int.MaxValue)]
        public void ToSlotIndex_InvalidRowOrCol_ThrowsArgumentOutOfRangeException(int row, int col)
        {
            foreach (TeamSide side in AllSides)
            {
                Assert.Throws<ArgumentOutOfRangeException>(
                    () => GridSlotMapping.ToSlotIndex(side, row, col),
                    side + " 越界坐标 (" + row + "," + col + ") 应抛异常。");
            }

            // 行越界优先于列越界
            ArgumentOutOfRangeException rowEx = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToSlotIndex(TeamSide.Player, -1, 0));
            Assert.AreEqual("uiRow", rowEx.ParamName);

            ArgumentOutOfRangeException colEx = Assert.Throws<ArgumentOutOfRangeException>(
                () => GridSlotMapping.ToSlotIndex(TeamSide.Player, 0, -1));
            Assert.AreEqual("uiCol", colEx.ParamName);
        }

        [TestCase(-1)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void ToSlotIndexFromLinearIndex_InvalidLinearIndex_ThrowsArgumentOutOfRangeException(int linear)
        {
            foreach (TeamSide side in AllSides)
            {
                ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                    () => GridSlotMapping.ToSlotIndexFromLinearIndex(side, linear));
                Assert.AreEqual("uiLinearIndex", ex.ParamName);
            }
        }

        // ==================================================================
        // UiGridPosition 值类型契约
        // ==================================================================

        [Test]
        public void UiGridPosition_EqualityOperatorsAndHashCode_BehaveAsValueType()
        {
            UiGridPosition a = new UiGridPosition(1, 2);
            UiGridPosition b = new UiGridPosition(1, 2);
            UiGridPosition c = new UiGridPosition(2, 1);

            Assert.AreEqual(a, b);
            Assert.IsTrue(a == b);
            Assert.IsFalse(a != b);
            Assert.AreNotEqual(a, c);
            Assert.IsTrue(a != c);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode(), "相等实例哈希码必须一致。");

            object boxed = new UiGridPosition(1, 2);
            Assert.IsTrue(a.Equals(boxed), "Equals(object) 应识别相同坐标。");
            Assert.IsFalse(a.Equals("(1, 2)"), "Equals(object) 对非该类型应返回 false。");
            Assert.IsFalse(a.Equals(null));
        }

        [Test]
        public void UiGridPosition_LinearIndex_AndToString_AreConsistent()
        {
            Assert.AreEqual(0, new UiGridPosition(0, 0).LinearIndex);
            Assert.AreEqual(4, new UiGridPosition(1, 1).LinearIndex);
            Assert.AreEqual(8, new UiGridPosition(2, 2).LinearIndex);
            Assert.AreEqual("(1, 2)", new UiGridPosition(1, 2).ToString());
        }

        [Test]
        public void GridSlotMapping_IsStaticClass()
        {
            Type type = typeof(GridSlotMapping);

            Assert.IsTrue(type.IsAbstract && type.IsSealed, "GridSlotMapping 应为 static class（abstract+sealed）。");
            Assert.AreEqual(0, type.GetConstructors().Length, "静态映射类不应暴露实例构造函数。");
        }
    }
}
