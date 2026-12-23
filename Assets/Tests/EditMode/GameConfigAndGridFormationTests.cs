using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Config;
using StarGrid.Core.Grid;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T02 验收测试：GameConfig（G01–G03）与 GridFormation（F01–F12 真值表、封装规范、200 步固定种子不变量）。
    /// 仅依据任务包契约与公开接口签名编写，不依赖具体内部实现细节。
    /// </summary>
    [TestFixture]
    public class GameConfigAndGridFormationTests
    {
        private const int DefaultRows = 3;
        private const int DefaultCols = 3;
        private const int DefaultMaxDeployed = 5;

        private static GridFormation CreateDefaultFormation()
        {
            return new GridFormation(new GameConfig());
        }

        /// <summary>
        /// 测试侧参考模型：按任务包 4 节语义独立计算的 CanDeploy 期望值。
        /// </summary>
        private static bool ExpectedCanDeploy(
            Dictionary<int, string> model,
            bool locked,
            int maxDeployedUnits,
            int rows,
            int cols,
            string unitInstanceId,
            int slotIndex)
        {
            if (locked)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return false;
            }

            if (slotIndex < 1 || slotIndex > rows * cols)
            {
                return false;
            }

            if (model.ContainsKey(slotIndex))
            {
                return false;
            }

            if (model.ContainsValue(unitInstanceId))
            {
                return false;
            }

            if (model.Count >= maxDeployedUnits)
            {
                return false;
            }

            return true;
        }

        // ==================================================================
        // G01–G03：GameConfig
        // ==================================================================

        [Test]
        public void G01_DefaultConfig_HasDocumentedDefaults()
        {
            IGameConfig config = new GameConfig();

            Assert.AreEqual(3, config.Rows);
            Assert.AreEqual(3, config.Cols);
            Assert.AreEqual(5, config.MaxDeployedUnits);
            Assert.AreEqual(3, config.TotalStages);
            Assert.AreEqual(0, config.MaxRounds);
        }

        [Test]
        public void G01_StaticDefaultInstance_HasDocumentedDefaults()
        {
            IGameConfig config = GameConfig.Default;

            Assert.IsNotNull(config);
            Assert.AreEqual(3, config.Rows);
            Assert.AreEqual(3, config.Cols);
            Assert.AreEqual(5, config.MaxDeployedUnits);
            Assert.AreEqual(3, config.TotalStages);
            Assert.AreEqual(0, config.MaxRounds);
        }

        [TestCase(0, 3, 5, 3, TestName = "G02_InvalidRowsZero")]
        [TestCase(-1, 3, 5, 3, TestName = "G02_InvalidRowsNegative")]
        [TestCase(3, 0, 5, 3, TestName = "G02_InvalidColsZero")]
        [TestCase(3, -1, 5, 3, TestName = "G02_InvalidColsNegative")]
        [TestCase(3, 3, 0, 3, TestName = "G02_InvalidMaxDeployedZero")]
        [TestCase(3, 3, -2, 3, TestName = "G02_InvalidMaxDeployedNegative")]
        [TestCase(3, 3, 10, 3, TestName = "G02_MaxDeployedExceedsSlotCount")]
        [TestCase(3, 3, 5, 0, TestName = "G02_InvalidTotalStagesZero")]
        [TestCase(3, 3, 5, -1, TestName = "G02_InvalidTotalStagesNegative")]
        [TestCase(int.MaxValue, 2, 5, 3, TestName = "G02_RowsTimesColsOverflow")]
        public void G02_InvalidConfig_ThrowsArgumentOutOfRangeException(
            int rows,
            int cols,
            int maxDeployedUnits,
            int totalStages)
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new GameConfig(rows, cols, maxDeployedUnits, totalStages, 0));
        }

        [TestCase(-1)]
        [TestCase(-100)]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(30)]
        public void G03_MaxRounds_AcceptsZeroNegativeAndPositive(int maxRounds)
        {
            IGameConfig config = new GameConfig(3, 3, 5, 3, maxRounds);

            Assert.AreEqual(maxRounds, config.MaxRounds);
            Assert.AreEqual(3, config.Rows);
            Assert.AreEqual(3, config.Cols);
            Assert.AreEqual(5, config.MaxDeployedUnits);
            Assert.AreEqual(3, config.TotalStages);
        }

        [Test]
        public void CustomConfig_ExposesProvidedValues()
        {
            IGameConfig config = new GameConfig(
                rows: 2,
                cols: 4,
                maxDeployedUnits: 3,
                totalStages: 6,
                maxRounds: 12);

            Assert.AreEqual(2, config.Rows);
            Assert.AreEqual(4, config.Cols);
            Assert.AreEqual(3, config.MaxDeployedUnits);
            Assert.AreEqual(6, config.TotalStages);
            Assert.AreEqual(12, config.MaxRounds);
        }

        [Test]
        public void GameConfig_AllowsMaxDeployedEqualToSlotCount()
        {
            IGameConfig config = new GameConfig(rows: 2, cols: 2, maxDeployedUnits: 4);

            Assert.AreEqual(4, config.MaxDeployedUnits);
        }

        [Test]
        public void GameConfig_StateFieldsArePrivateAndNotExternallySettable()
        {
            const BindingFlags fieldFlags = BindingFlags.Instance | BindingFlags.Static
                                          | BindingFlags.Public | BindingFlags.NonPublic;

            foreach (FieldInfo field in typeof(GameConfig).GetFields(fieldFlags))
            {
                if (!field.IsPrivate)
                {
                    bool immutableExposure = field.IsLiteral || (field.IsStatic && field.IsInitOnly);
                    Assert.IsTrue(
                        immutableExposure,
                        "GameConfig 不允许暴露可变非私有字段: " + field.Name);
                }
            }

            foreach (PropertyInfo property in typeof(GameConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(
                    property.GetSetMethod(false),
                    "GameConfig 属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // 构造与基础状态
        // ==================================================================

        [Test]
        public void GridFormation_NullConfig_ThrowsArgumentNullException()
        {
            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => new GridFormation(null));

            Assert.AreEqual("config", ex.ParamName);
        }

        [Test]
        public void GridFormation_ExposesConfigDimensions_AndStartsEmptyUnlocked()
        {
            IGridFormation formation = CreateDefaultFormation();

            Assert.AreEqual(DefaultRows, formation.Rows);
            Assert.AreEqual(DefaultCols, formation.Cols);
            Assert.AreEqual(DefaultMaxDeployed, formation.MaxDeployedUnits);
            Assert.AreEqual(0, formation.GetDeployedSnapshot().Count);
            Assert.IsNotNull(formation.GetDeployedSnapshot());
        }

        [Test]
        public void GridFormation_DimensionOverload_MatchesConfigConstructorBehavior()
        {
            IGridFormation formation = new GridFormation(2, 4, 3);

            Assert.AreEqual(2, formation.Rows);
            Assert.AreEqual(4, formation.Cols);
            Assert.AreEqual(3, formation.MaxDeployedUnits);

            Assert.IsTrue(formation.TryDeploy("u1", 8));
            Assert.IsFalse(formation.TryDeploy("u2", 9));
            Assert.IsTrue(formation.TryGetUnitAt(8, out string unitId));
            Assert.AreEqual("u1", unitId);
        }

        [Test]
        public void GridFormation_StateFieldsAreAllPrivate_AndPropertiesReadOnly()
        {
            foreach (FieldInfo field in typeof(GridFormation).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.IsTrue(field.IsPrivate, "GridFormation 实例字段必须为 private: " + field.Name);
            }

            foreach (PropertyInfo property in typeof(GridFormation).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(
                    property.GetSetMethod(false),
                    "GridFormation 属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // F01–F12 黄金验收真值表
        // ==================================================================

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-1)]
        [TestCase(100)]
        public void F01_CanDeploy_OutOfRangeSlot_ReturnsFalse_AndDoesNotModifyState(int slotIndex)
        {
            IGridFormation formation = CreateDefaultFormation();

            Assert.IsFalse(formation.CanDeploy("u1", slotIndex));
            Assert.AreEqual(0, formation.GetDeployedSnapshot().Count);
        }

        [Test]
        public void F02_CanDeploy_BlankUnitId_ReturnsFalse_AndDoesNotModifyState()
        {
            IGridFormation formation = CreateDefaultFormation();

            Assert.IsFalse(formation.CanDeploy(null, 1));
            Assert.IsFalse(formation.CanDeploy("  ", 1));
            Assert.IsFalse(formation.CanDeploy(string.Empty, 1));
            Assert.IsFalse(formation.CanDeploy("\t", 1));
            Assert.AreEqual(0, formation.GetDeployedSnapshot().Count);
        }

        [Test]
        public void F03_TryDeploy_EmptySlot_ReturnsTrue_AndRecordsUnit()
        {
            IGridFormation formation = CreateDefaultFormation();

            bool deployed = formation.TryDeploy("u1", 1);

            Assert.IsTrue(deployed);
            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.IsTrue(snapshot.ContainsKey(1));
            Assert.AreEqual("u1", snapshot[1]);
        }

        [Test]
        public void F04_TryDeploy_OccupiedSlot_ReturnsFalse_AndKeepsOriginalUnit()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            Assert.IsFalse(formation.CanDeploy("u2", 1));
            Assert.IsFalse(formation.TryDeploy("u2", 1));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreEqual("u1", snapshot[1]);
        }

        [Test]
        public void F05_TryDeploy_DuplicateUnitIdInAnotherSlot_ReturnsFalse()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            Assert.IsFalse(formation.CanDeploy("u1", 2));
            Assert.IsFalse(formation.TryDeploy("u1", 2));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreEqual("u1", snapshot[1]);
            Assert.IsFalse(snapshot.ContainsKey(2));
            Assert.IsFalse(formation.TryGetUnitAt(2, out _));
        }

        [Test]
        public void F06_DeployAtMaxCapacity_RejectsFurtherDeploy()
        {
            IGridFormation formation = CreateDefaultFormation();
            for (int i = 1; i <= DefaultMaxDeployed; i++)
            {
                Assert.IsTrue(formation.TryDeploy("u" + i, i), "第 " + i + " 个单位应部署成功。");
            }

            Assert.IsFalse(formation.CanDeploy("u6", 6));
            Assert.IsFalse(formation.TryDeploy("u6", 6));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(DefaultMaxDeployed, snapshot.Count);
            Assert.IsFalse(snapshot.ContainsKey(6));
            Assert.IsFalse(formation.TryGetUnitAt(6, out _));

            // 移除一个单位后应重新释放名额。
            Assert.IsTrue(formation.TryRemove(3));
            Assert.IsTrue(formation.CanDeploy("u6", 6));
            Assert.IsTrue(formation.TryDeploy("u6", 6));
            Assert.AreEqual(DefaultMaxDeployed, formation.GetDeployedSnapshot().Count);
        }

        [Test]
        public void F07_TryRemove_ThenTryDeployIntoSameSlot_Succeeds()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));
            Assert.IsTrue(formation.TryDeploy("u5", 5));

            Assert.IsTrue(formation.TryRemove(5));
            Assert.IsTrue(formation.TryDeploy("u6", 5));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(2, snapshot.Count);
            Assert.AreEqual("u1", snapshot[1]);
            Assert.AreEqual("u6", snapshot[5]);
        }

        [Test]
        public void F08_TryRemove_Twice_FirstTrueSecondFalse_LeavesEmptyFormation()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            Assert.IsTrue(formation.TryRemove(1));
            Assert.IsFalse(formation.TryRemove(1));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(0, snapshot.Count);
            Assert.IsFalse(formation.TryGetUnitAt(1, out string unitId));
            Assert.IsNull(unitId);
        }

        [Test]
        public void F09_AfterLockFormation_AllMutationsReturnFalse_AndStateStaysFrozen()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            formation.LockFormation();

            Assert.IsFalse(formation.CanDeploy("u2", 2));
            Assert.IsFalse(formation.TryDeploy("u2", 2));
            Assert.IsFalse(formation.TryRemove(1));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreEqual("u1", snapshot[1]);

            // 锁定前已占用的单位再次部署也应被拒绝；锁定本身幂等。
            Assert.IsFalse(formation.TryDeploy("u1", 2));
            Assert.IsFalse(formation.CanDeploy("u1", 1));
            Assert.DoesNotThrow(() => formation.LockFormation());
            Assert.AreEqual(1, formation.GetDeployedSnapshot().Count);
        }

        // ==================================================================
        // T06.6：UnlockFormation 关间解锁重摆 / 换人 / 再锁定
        // ==================================================================

        [Test]
        public void T066_LockThenUnlock_AllowsRemoveRedeployAndSwap_ThenRelockFreezesAgain()
        {
            GridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));
            Assert.IsTrue(formation.TryDeploy("u2", 2));
            Assert.IsTrue(formation.TryDeploy("u3", 3));

            formation.LockFormation();
            Assert.IsTrue(formation.IsLocked);
            Assert.IsFalse(formation.CanDeploy("u4", 4));
            Assert.IsFalse(formation.TryDeploy("u4", 4));
            Assert.IsFalse(formation.TryRemove(2));

            // 解锁后可正常移除旧单位、换入新单位、并把原单位调到其它空槽。
            formation.UnlockFormation();
            Assert.IsFalse(formation.IsLocked, "UnlockFormation 后 IsLocked 应为 false。");
            Assert.IsTrue(formation.TryRemove(2), "解锁后应可移除旧单位。");
            Assert.IsTrue(formation.TryDeploy("u9", 2), "解锁后应可在原槽位换入新单位。");
            Assert.IsTrue(formation.TryRemove(1), "解锁后应可移除另一旧单位。");
            Assert.IsTrue(formation.TryDeploy("u1", 5), "解锁后应可将原单位调整到其它空槽。");

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(3, snapshot.Count);
            Assert.AreEqual("u1", snapshot[5]);
            Assert.AreEqual("u9", snapshot[2]);
            Assert.AreEqual("u3", snapshot[3]);
            Assert.IsFalse(snapshot.ContainsKey(1), "旧槽位 1 应已清空。");

            // 再次锁定后重新禁改，且快照冻结。
            formation.LockFormation();
            Assert.IsTrue(formation.IsLocked);
            Assert.IsFalse(formation.CanDeploy("u10", 4));
            Assert.IsFalse(formation.TryDeploy("u10", 4));
            Assert.IsFalse(formation.TryRemove(2));
            Assert.IsFalse(formation.TryRemove(5));

            IReadOnlyDictionary<int, string> frozen = formation.GetDeployedSnapshot();
            Assert.AreEqual(3, frozen.Count);
            Assert.AreEqual("u1", frozen[5]);
            Assert.AreEqual("u9", frozen[2]);
            Assert.AreEqual("u3", frozen[3]);
        }

        [Test]
        public void T066_UnlockFormation_IsIdempotent_AndKeepsDeploymentConstraints()
        {
            GridFormation formation = CreateDefaultFormation();

            // 未锁定状态下解锁应为幂等空操作。
            Assert.IsFalse(formation.IsLocked);
            Assert.DoesNotThrow(() => formation.UnlockFormation());
            Assert.IsFalse(formation.IsLocked);

            for (int i = 1; i <= 5; i++)
            {
                Assert.IsTrue(formation.TryDeploy("u" + i, i));
            }

            formation.LockFormation();
            formation.UnlockFormation();
            formation.UnlockFormation();
            Assert.IsFalse(formation.IsLocked, "重复解锁应保持未锁定。");

            // 解锁后仍受 MaxDeployedUnits=5、防重与空槽规则约束。
            Assert.IsFalse(formation.TryDeploy("u6", 6), "已满 5 人时解锁不得突破出战人数上限。");
            Assert.IsFalse(formation.TryDeploy("u1", 6), "已部署的 unitId 不得重复部署。");
            Assert.IsFalse(formation.TryDeploy("u6", 1), "已占用槽位不得覆盖部署。");
            Assert.AreEqual(5, formation.GetDeployedSnapshot().Count);

            Assert.IsTrue(formation.TryRemove(3));
            Assert.IsTrue(formation.TryDeploy("u6", 3), "移除腾出名额后应可换入新单位。");
            Assert.IsFalse(formation.TryDeploy("u7", 6), "换人后仍应满员受限。");
            Assert.AreEqual(5, formation.GetDeployedSnapshot().Count);
            Assert.AreEqual("u6", formation.GetDeployedSnapshot()[3]);
        }

        [Test]
        public void F10_GetDeployedSnapshot_IsIsolatedFromLaterMutations()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            IReadOnlyDictionary<int, string> snap = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snap.Count);

            Assert.IsTrue(formation.TryDeploy("u2", 2));

            Assert.AreEqual(1, snap.Count, "旧快照不得随后续部署变化。");
            Assert.IsFalse(snap.ContainsKey(2), "旧快照不得包含后续新增的槽位。");

            IReadOnlyDictionary<int, string> newSnapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(2, newSnapshot.Count);
            Assert.AreEqual("u1", newSnapshot[1]);
            Assert.AreEqual("u2", newSnapshot[2]);
        }

        [Test]
        public void F10_GetDeployedSnapshot_CannotBeMutatedViaDictionaryCast()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));
            IReadOnlyDictionary<int, string> snap = formation.GetDeployedSnapshot();

            IDictionary<int, string> asDictionary = snap as IDictionary<int, string>;
            Assert.IsNotNull(asDictionary, "快照若实现 IDictionary 则必须是只读包装。");
            Assert.IsTrue(asDictionary.IsReadOnly, "快照不得允许外部写入。");
            Assert.Throws<NotSupportedException>(() => asDictionary.Add(2, "hacker"));
            Assert.Throws<NotSupportedException>(() => asDictionary[2] = "hacker");
            Assert.Throws<NotSupportedException>(() => asDictionary.Remove(1));

            IReadOnlyDictionary<int, string> inner = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, inner.Count);
            Assert.AreEqual("u1", inner[1]);
            Assert.IsFalse(inner.ContainsKey(2));
        }

        [Test]
        public void F11_GridCoord_MatchesColumnMajorFormula_AndCharacterBase()
        {
            // T07.5 黄金真值表（ColumnMajor）：Slot -> (Row, Col)
            int[,] expected =
            {
                { 1, 0, 0 }, { 2, 1, 0 }, { 3, 2, 0 },
                { 4, 0, 1 }, { 5, 1, 1 }, { 6, 2, 1 },
                { 7, 0, 2 }, { 8, 1, 2 }, { 9, 2, 2 }
            };

            Assert.AreEqual(new KeyValuePair<int, int>(0, 0), RowColOfGridCoord(1));
            Assert.AreEqual(new KeyValuePair<int, int>(1, 1), RowColOfGridCoord(5));
            Assert.AreEqual(new KeyValuePair<int, int>(2, 2), RowColOfGridCoord(9));
            Assert.AreEqual(new KeyValuePair<int, int>(2, 0), RowColOfGridCoord(3),
                "槽位 3 应为下排前排 (Row=2, Col=0)。");
            Assert.AreEqual(new KeyValuePair<int, int>(0, 2), RowColOfGridCoord(7),
                "槽位 7 应为上排后排 (Row=0, Col=2)。");

            for (int i = 0; i < expected.GetLength(0); i++)
            {
                int slot = expected[i, 0];
                int expectedRow = expected[i, 1];
                int expectedCol = expected[i, 2];

                GridCoord coord = new GridCoord(slot, 3);
                ICharacterBase character = new CharacterBase(
                    RoleType.Balanced,
                    TeamSide.Player,
                    slot,
                    maxHpOverride: 100);

                Assert.AreEqual(slot, coord.SlotIndex);
                Assert.AreEqual(expectedRow, coord.Row, "GridCoord.Row 不符列主序真值表 (slot - 1) % rows。");
                Assert.AreEqual(expectedCol, coord.Col, "GridCoord.Col 不符列主序真值表 (slot - 1) / rows。");
                Assert.AreEqual(character.Row, coord.Row, "GridCoord.Row 应与 CharacterBase.Row 一致。");
                Assert.AreEqual(character.Col, coord.Col, "GridCoord.Col 应与 CharacterBase.Col 一致。");
            }

            // 默认构造参数 rows = 3：GridCoord(slot) 与 GridCoord(slot, 3) 等价。
            GridCoord defaultCtor = new GridCoord(8);
            GridCoord explicitRows = new GridCoord(8, 3);
            Assert.AreEqual(1, defaultCtor.Row);
            Assert.AreEqual(2, defaultCtor.Col);
            Assert.AreEqual(explicitRows.Row, defaultCtor.Row);
            Assert.AreEqual(explicitRows.Col, defaultCtor.Col);

            // 非方阵：参数语义为竖排格数 rows（列主序 Row=(slot-1)%rows）。
            GridCoord customRows = new GridCoord(8, 4);
            Assert.AreEqual(3, customRows.Row);
            Assert.AreEqual(1, customRows.Col);
        }

        private static KeyValuePair<int, int> RowColOfGridCoord(int slotIndex)
        {
            GridCoord coord = new GridCoord(slotIndex, 3);
            return new KeyValuePair<int, int>(coord.Row, coord.Col);
        }

        [Test]
        public void F12_NonDefaultConfig_SupportsDynamicRowsCols()
        {
            IGridFormation formation = new GridFormation(new GameConfig(rows: 2, cols: 4, maxDeployedUnits: 3));

            Assert.AreEqual(2, formation.Rows);
            Assert.AreEqual(4, formation.Cols);
            Assert.AreEqual(3, formation.MaxDeployedUnits);

            Assert.IsTrue(formation.TryDeploy("u1", 8));
            Assert.IsFalse(formation.TryDeploy("u2", 9));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreEqual("u1", snapshot[8]);

            Assert.IsTrue(formation.TryGetUnitAt(8, out string unitId));
            Assert.AreEqual("u1", unitId);
            Assert.IsFalse(formation.TryGetUnitAt(9, out string outOfRangeId));
            Assert.IsNull(outOfRangeId);
            Assert.IsFalse(formation.CanDeploy("u2", 9));
            Assert.IsTrue(formation.CanDeploy("u2", 5));
        }

        // ==================================================================
        // 补充契约：TryGetUnitAt / TryRemove / 重新部署
        // ==================================================================

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-1)]
        public void TryGetUnitAt_OutOfRange_ReturnsFalse_AndNullUnitId(int slotIndex)
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            Assert.IsFalse(formation.TryGetUnitAt(slotIndex, out string unitId));
            Assert.IsNull(unitId);
        }

        [Test]
        public void TryGetUnitAt_EmptySlot_ReturnsFalse_AndNullUnitId()
        {
            IGridFormation formation = CreateDefaultFormation();

            Assert.IsFalse(formation.TryGetUnitAt(5, out string unitId));
            Assert.IsNull(unitId);
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-1)]
        public void TryRemove_OutOfRangeSlot_ReturnsFalse(int slotIndex)
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));

            Assert.IsFalse(formation.TryRemove(slotIndex));
            Assert.AreEqual(1, formation.GetDeployedSnapshot().Count);
        }

        [Test]
        public void RemovedUnit_CanBeRedeployedToAnotherSlot()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));
            Assert.IsTrue(formation.TryRemove(1));

            Assert.IsTrue(formation.CanDeploy("u1", 9));
            Assert.IsTrue(formation.TryDeploy("u1", 9));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreEqual("u1", snapshot[9]);
            Assert.IsFalse(snapshot.ContainsKey(1));
        }

        [Test]
        public void CanDeploy_DoesNotMutateState()
        {
            IGridFormation formation = CreateDefaultFormation();
            Assert.IsTrue(formation.TryDeploy("u1", 1));
            IReadOnlyDictionary<int, string> before = formation.GetDeployedSnapshot();

            Assert.IsTrue(formation.CanDeploy("u2", 2));
            Assert.IsFalse(formation.CanDeploy("u1", 2));
            Assert.IsFalse(formation.CanDeploy("u2", 1));

            IReadOnlyDictionary<int, string> after = formation.GetDeployedSnapshot();
            Assert.AreEqual(before.Count, after.Count);
            Assert.AreEqual("u1", after[1]);
            Assert.IsFalse(after.ContainsKey(2));
        }

        [Test]
        public void Formation_AllowsDeployingAtFirstAndLastSlot()
        {
            IGridFormation formation = CreateDefaultFormation();

            Assert.IsTrue(formation.CanDeploy("first", 1));
            Assert.IsTrue(formation.CanDeploy("last", 9));
            Assert.IsTrue(formation.TryDeploy("first", 1));
            Assert.IsTrue(formation.TryDeploy("last", 9));

            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
            Assert.AreEqual(2, snapshot.Count);
            Assert.AreEqual("first", snapshot[1]);
            Assert.AreEqual("last", snapshot[9]);
        }

        // ==================================================================
        // 200 步固定种子不变量测试（第 7 节）
        // ==================================================================

        [TestCase(42, 3, 3, 5)]
        [TestCase(2024, 3, 3, 5)]
        [TestCase(7, 2, 4, 3)]
        [TestCase(99, 4, 2, 4)]
        public void FixedSeed_200StepInvariants_DeployRemoveLock(int seed, int rows, int cols, int maxDeployedUnits)
        {
            IGameConfig config = new GameConfig(rows: rows, cols: cols, maxDeployedUnits: maxDeployedUnits);
            IGridFormation formation = new GridFormation(config);
            SeededRandomSource random = new SeededRandomSource(seed);

            int slotCapacity = rows * cols;
            Dictionary<int, string> model = new Dictionary<int, string>();
            bool locked = false;
            Dictionary<int, string> lockedSnapshot = null;

            int deploySuccessCount = 0;
            int deployRejectedCount = 0;
            int removeSuccessCount = 0;
            int removeRejectedCount = 0;
            int postLockWriteAttempts = 0;

            const int totalSteps = 200;
            const int lockStep = 150;

            for (int step = 0; step < totalSteps; step++)
            {
                string stepLabel = $"seed={seed}, rows={rows}, cols={cols}, max={maxDeployedUnits}, step={step}";

                if (step == lockStep)
                {
                    formation.LockFormation();
                    locked = true;
                    lockedSnapshot = new Dictionary<int, string>(model);
                    Assert.IsFalse(formation.CanDeploy("probe", 1),
                        "锁定后 CanDeploy 应返回 false。 " + stepLabel);
                }
                else
                {
                    // 随机产生操作：0–4 尝试部署、5–7 尝试移除；锁定固定发生在 lockStep。
                    int action = random.NextInclusive(0, 7);
                    int slotIndex = random.NextInclusive(0, slotCapacity + 1); // 含 0 与越界槽位
                    int unitNumber = random.NextInclusive(1, 6);
                    string unitId = random.NextInclusive(0, 9) == 0
                        ? (random.NextInclusive(0, 1) == 0 ? null : "   ")
                        : "u" + unitNumber;

                    if (action <= 4)
                    {
                        bool expectedCanDeploy = ExpectedCanDeploy(
                            model, locked, maxDeployedUnits, rows, cols, unitId, slotIndex);
                        bool actualCanDeploy = formation.CanDeploy(unitId, slotIndex);
                        Assert.AreEqual(expectedCanDeploy, actualCanDeploy,
                            "CanDeploy 结果与参考模型不符。 " + stepLabel + $", unit={unitId ?? "<null>"}, slot={slotIndex}");

                        Dictionary<int, string> beforeDeploy = formation.GetDeployedSnapshot().ToDictionary(kv => kv.Key, kv => kv.Value);
                        bool deployed = formation.TryDeploy(unitId, slotIndex);
                        Assert.AreEqual(expectedCanDeploy, deployed,
                            "TryDeploy 结果应与 CanDeploy 一致。 " + stepLabel + $", unit={unitId ?? "<null>"}, slot={slotIndex}");

                        if (deployed)
                        {
                            model[slotIndex] = unitId;
                            deploySuccessCount++;
                        }
                        else
                        {
                            Dictionary<int, string> afterFailedDeploy = formation.GetDeployedSnapshot().ToDictionary(kv => kv.Key, kv => kv.Value);
                            AssertDictionariesEqual(beforeDeploy, afterFailedDeploy,
                                "失败的 TryDeploy 不得修改内部状态。 " + stepLabel);
                            if (locked)
                            {
                                postLockWriteAttempts++;
                            }
                            deployRejectedCount++;
                        }
                    }
                    else
                    {
                        bool expectedRemove = !locked && slotIndex >= 1 && slotIndex <= slotCapacity && model.ContainsKey(slotIndex);
                        bool removed = formation.TryRemove(slotIndex);
                        Assert.AreEqual(expectedRemove, removed,
                            "TryRemove 结果与参考模型不符。 " + stepLabel + $", slot={slotIndex}");

                        if (removed)
                        {
                            model.Remove(slotIndex);
                            removeSuccessCount++;
                        }
                        else
                        {
                            if (locked)
                            {
                                postLockWriteAttempts++;
                            }
                            removeRejectedCount++;
                        }
                    }
                }

                // ---- 每步不变量断言 ----
                IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();

                // 1. 部署人数不超过上限。
                Assert.LessOrEqual(snapshot.Count, maxDeployedUnits,
                    "不变量1：部署数量不得超过 MaxDeployedUnits。 " + stepLabel);

                // 2. 槽位均在 [1, Rows * Cols]。
                foreach (int slot in snapshot.Keys)
                {
                    Assert.That(slot, Is.InRange(1, slotCapacity),
                        "不变量2：槽位越界。 " + stepLabel);
                }

                // 3. 单位 ID 互不重复（顺带非空）。
                HashSet<string> distinctUnits = new HashSet<string>(snapshot.Values, StringComparer.Ordinal);
                Assert.AreEqual(snapshot.Count, distinctUnits.Count,
                    "不变量3：存在重复 unitInstanceId。 " + stepLabel);
                Assert.IsFalse(snapshot.Values.Any(string.IsNullOrWhiteSpace),
                    "不变量3：已部署 unitInstanceId 不得为空。 " + stepLabel);

                // 与参考模型完全一致。
                AssertDictionariesEqual(model, snapshot, "快照与参考模型不一致。 " + stepLabel);

                // TryGetUnitAt 与快照 / 模型逐槽位一致。
                for (int slot = 0; slot <= slotCapacity + 1; slot++)
                {
                    bool found = formation.TryGetUnitAt(slot, out string unitIdAtSlot);
                    if (model.TryGetValue(slot, out string expectedUnit))
                    {
                        Assert.IsTrue(found, "已占用槽位 TryGetUnitAt 应返回 true。 " + stepLabel + $", slot={slot}");
                        Assert.AreEqual(expectedUnit, unitIdAtSlot, "TryGetUnitAt 返回的单位不符。 " + stepLabel);
                    }
                    else
                    {
                        Assert.IsFalse(found, "空位/越界槽位 TryGetUnitAt 应返回 false。 " + stepLabel + $", slot={slot}");
                        Assert.IsNull(unitIdAtSlot, "空位/越界槽位 unitInstanceId 应为 null。 " + stepLabel + $", slot={slot}");
                    }
                }

                // 4. 锁定后快照冻结，任何写操作均返回 false。
                if (locked)
                {
                    AssertDictionariesEqual(lockedSnapshot, snapshot,
                        "不变量4：锁定后快照必须与锁定瞬间完全一致。 " + stepLabel);

                    bool canDeployAfterLock = formation.CanDeploy("post-lock-unit", slotCapacity);
                    Assert.IsFalse(canDeployAfterLock, "不变量4：锁定后 CanDeploy 必须为 false。 " + stepLabel);
                    Assert.IsFalse(formation.TryDeploy("post-lock-unit", slotCapacity),
                        "不变量4：锁定后 TryDeploy 必须返回 false。 " + stepLabel);

                    for (int slot = 1; slot <= slotCapacity; slot++)
                    {
                        Assert.IsFalse(formation.TryRemove(slot),
                            "不变量4：锁定后 TryRemove 必须返回 false。 " + stepLabel + $", slot={slot}");
                    }
                }
            }

            Assert.IsTrue(locked, "测试流程必须覆盖 LockFormation。");
            Assert.Greater(deploySuccessCount, 0, "固定种子循环应至少覆盖一次成功部署。");
            Assert.Greater(removeSuccessCount, 0, "固定种子循环应至少覆盖一次成功移除。");
            Assert.Greater(deployRejectedCount, 0, "固定种子循环应至少覆盖一次被拒部署。");
            Assert.Greater(removeRejectedCount, 0, "固定种子循环应至少覆盖一次被拒移除。");
            Assert.Greater(postLockWriteAttempts, 0, "锁定后应实际发生写操作尝试。");
        }

        private static void AssertDictionariesEqual(
            IReadOnlyDictionary<int, string> expected,
            IReadOnlyDictionary<int, string> actual,
            string message)
        {
            Assert.AreEqual(expected.Count, actual.Count, message + $" 期望 {expected.Count} 项，实际 {actual.Count} 项。");

            foreach (KeyValuePair<int, string> pair in expected)
            {
                Assert.IsTrue(actual.TryGetValue(pair.Key, out string actualUnit),
                    message + $" 缺少槽位 {pair.Key}。");
                Assert.AreEqual(pair.Value, actualUnit,
                    message + $" 槽位 {pair.Key} 单位不符。");
            }
        }
    }
}
