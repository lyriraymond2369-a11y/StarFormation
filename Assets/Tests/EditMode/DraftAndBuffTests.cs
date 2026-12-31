using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T06 验收测试：SpriteDraftService（纯随机选精灵）与 BuffSystem（3 选 1 永久 Buff）。
    /// 覆盖 D01–D05、B01–B05 黄金真值表，以及入参校验、边界值、防御性拷贝、只读快照与封装契约。
    /// 仅依据任务包契约与公开接口编写，不依赖内部实现细节。
    /// </summary>
    [TestFixture]
    public class DraftAndBuffTests
    {
        // ==================================================================
        // 测试替身
        // ==================================================================

        private sealed class StubConfig : IGameConfig
        {
            public StubConfig(int maxDeployedUnits)
            {
                MaxDeployedUnits = maxDeployedUnits;
            }

            public int Rows => 3;
            public int Cols => 3;
            public int MaxDeployedUnits { get; }
            public int TotalStages => 3;
            public int MaxRounds => 50;
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static UnitTemplate CreateTemplate(
            string unitId,
            RoleType roleType = RoleType.Balanced,
            int maxHp = 100,
            int attack = 20,
            int defense = 10,
            int speed = 10)
        {
            return new UnitTemplate(unitId, roleType, maxHp, attack, defense, speed);
        }

        private static List<UnitTemplate> CreateUnitPool(int count, string prefix = "unit")
        {
            var pool = new List<UnitTemplate>(count);
            for (int i = 1; i <= count; i++)
            {
                pool.Add(CreateTemplate(prefix + "-" + i, (RoleType)(i % 4), 100 + i, 20 + i, 5 + i, 10 + i));
            }

            return pool;
        }

        private static SpriteDraftService CreateDraftService(
            IReadOnlyList<UnitTemplate> pool = null,
            int seed = 12345,
            IGameConfig config = null)
        {
            return new SpriteDraftService(
                pool ?? CreateUnitPool(8),
                new SeededRandomSource(seed),
                config);
        }

        private static BuffDefinition CreateBuff(
            string buffId,
            BuffEffectType effectType = BuffEffectType.GlobalAttackFlat,
            double value = 1.0)
        {
            return new BuffDefinition(buffId, buffId, effectType, value);
        }

        private static List<BuffDefinition> CreateBuffPool()
        {
            return new List<BuffDefinition>
            {
                CreateBuff("buff-speed", BuffEffectType.GlobalSpeedPercent, 0.15),
                CreateBuff("buff-attack", BuffEffectType.GlobalAttackFlat, 3),
                CreateBuff("buff-defense", BuffEffectType.GlobalDefenseFlat, 2),
                CreateBuff("buff-maxhp", BuffEffectType.GlobalMaxHpPercent, 0.10),
                CreateBuff("buff-adjacent-defense", BuffEffectType.AdjacentDefenseFlat, 2)
            };
        }

        private static BuffSystem CreateBuffSystem(
            IReadOnlyList<BuffDefinition> pool = null,
            int seed = 12345)
        {
            return new BuffSystem(pool ?? CreateBuffPool(), new SeededRandomSource(seed));
        }

        private static Dictionary<int, string> Snapshot(params KeyValuePair<int, string>[] entries)
        {
            var snapshot = new Dictionary<int, string>();
            foreach (KeyValuePair<int, string> entry in entries)
            {
                snapshot.Add(entry.Key, entry.Value);
            }

            return snapshot;
        }

        // ==================================================================
        // UnitTemplate 契约与校验
        // ==================================================================

        [Test]
        public void UnitTemplate_Constructor_StoresReadOnlySnapshot()
        {
            UnitTemplate template = CreateTemplate("flame-fox", RoleType.DPS, 110, 32, 6, 12);

            Assert.AreEqual("flame-fox", template.UnitId);
            Assert.AreEqual(RoleType.DPS, template.RoleType);
            Assert.AreEqual(110, template.MaxHp);
            Assert.AreEqual(32, template.Attack);
            Assert.AreEqual(6, template.Defense);
            Assert.AreEqual(12, template.Speed);
        }

        [Test]
        public void UnitTemplate_NullId_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => new UnitTemplate(null, RoleType.Balanced, 100, 20, 10, 10));
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("\t\r\n")]
        public void UnitTemplate_WhitespaceId_ThrowsArgumentException(string unitId)
        {
            Assert.Throws<ArgumentException>(
                () => new UnitTemplate(unitId, RoleType.Balanced, 100, 20, 10, 10));
        }

        [TestCase(-1, 0, 0, 0)]
        [TestCase(0, -1, 0, 0)]
        [TestCase(0, 0, -1, 0)]
        [TestCase(0, 0, 0, -1)]
        public void UnitTemplate_NegativeStats_ThrowArgumentOutOfRangeException(
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new UnitTemplate("u", RoleType.Tank, maxHp, attack, defense, speed));
        }

        [Test]
        public void UnitTemplate_ZeroStats_AreAllowed()
        {
            UnitTemplate template = new UnitTemplate("zero", RoleType.Speedster, 0, 0, 0, 0);

            Assert.AreEqual(0, template.MaxHp);
            Assert.AreEqual(0, template.Attack);
            Assert.AreEqual(0, template.Defense);
            Assert.AreEqual(0, template.Speed);
        }

        [Test]
        public void UnitTemplate_IsSealed_WithReadOnlyProperties()
        {
            Type type = typeof(UnitTemplate);
            Assert.IsTrue(type.IsSealed, "UnitTemplate 应为 sealed。");

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(property.GetSetMethod(false), "UnitTemplate 属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // SpriteDraftService 构造与校验
        // ==================================================================

        [Test]
        public void SpriteDraftService_NullPool_ThrowsArgumentNullException()
        {
            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => new SpriteDraftService(null));
            Assert.AreEqual("pool", ex.ParamName);
        }

        [Test]
        public void SpriteDraftService_PoolContainingNull_ThrowsArgumentException()
        {
            var pool = new List<UnitTemplate> { CreateTemplate("a"), null };

            Assert.Throws<ArgumentException>(() => new SpriteDraftService(pool));
        }

        [Test]
        public void D04_DuplicateUnitId_InPool_ThrowsArgumentException()
        {
            var pool = new List<UnitTemplate>
            {
                CreateTemplate("dup-id"),
                CreateTemplate("other-id"),
                CreateTemplate("dup-id")
            };

            Assert.Throws<ArgumentException>(() => new SpriteDraftService(pool));
        }

        [Test]
        public void DuplicateUnitIdCheck_IsOrdinal_CaseDifferentIdsAllowed()
        {
            var pool = new List<UnitTemplate>
            {
                CreateTemplate("unit-a"),
                CreateTemplate("UNIT-A")
            };

            SpriteDraftService service = new SpriteDraftService(pool, new SeededRandomSource(1));

            Assert.AreEqual(2, service.RollUniqueCandidates(2).Count);
        }

        [Test]
        public void SpriteDraftService_NullConfig_UsesDefaultMaxSelectionCountFive()
        {
            SpriteDraftService service = CreateDraftService(config: null);

            Assert.AreEqual(SpriteDraftService.DefaultMaxSelectionCount, service.MaxSelectionCount);
            Assert.AreEqual(5, service.MaxSelectionCount);
        }

        [Test]
        public void SpriteDraftService_ConfigMaxDeployedUnits_ControlsMaxSelectionCount()
        {
            SpriteDraftService service = CreateDraftService(config: new StubConfig(3));

            Assert.AreEqual(3, service.MaxSelectionCount);
        }

        [Test]
        public void SpriteDraftService_PoolDefensiveCopy_ExternalListMutationDoesNotAffectService()
        {
            var pool = new List<UnitTemplate>
            {
                CreateTemplate("a"),
                CreateTemplate("b"),
                CreateTemplate("c")
            };
            SpriteDraftService service = new SpriteDraftService(pool, new SeededRandomSource(7));

            pool.Clear();
            pool.Add(CreateTemplate("z"));

            Assert.AreEqual(3, service.RollUniqueCandidates(10).Count);
            Assert.IsTrue(service.TryPick("a"));
            Assert.IsFalse(service.TryPick("z"));
        }

        [Test]
        public void SpriteDraftService_EmptyPool_RollsEmptyAndRejectsPicks()
        {
            SpriteDraftService service = new SpriteDraftService(
                new List<UnitTemplate>(),
                new SeededRandomSource(1));

            Assert.AreEqual(0, service.RollUniqueCandidates(5).Count);
            Assert.IsFalse(service.TryPick("anything"));
            Assert.AreEqual(0, service.SelectedUnits.Count);
        }

        [Test]
        public void SpriteDraftService_InitialSelectedUnits_IsEmpty()
        {
            SpriteDraftService service = CreateDraftService();

            Assert.AreEqual(0, service.SelectedUnits.Count);
        }

        // ==================================================================
        // SpriteDraftService：D01 / D05 候选抽取
        // ==================================================================

        [Test]
        public void D01_RollUniqueCandidates_FiveFromEight_ReturnsFiveDistinctIdsFromPool()
        {
            List<UnitTemplate> pool = CreateUnitPool(8);
            SpriteDraftService service = CreateDraftService(pool, seed: 2026);
            HashSet<string> poolIds = new HashSet<string>(pool.Select(t => t.UnitId), StringComparer.Ordinal);

            IReadOnlyList<UnitTemplate> candidates = service.RollUniqueCandidates(5);

            Assert.AreEqual(5, candidates.Count);
            var returnedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (UnitTemplate candidate in candidates)
            {
                Assert.IsNotNull(candidate);
                Assert.IsTrue(returnedIds.Add(candidate.UnitId), "候选 UnitId 不得重复: " + candidate.UnitId);
                Assert.IsTrue(poolIds.Contains(candidate.UnitId), "候选必须来自配置池: " + candidate.UnitId);
            }

            Assert.AreEqual(0, service.SelectedUnits.Count, "Roll 不应改变已选状态。");
        }

        [Test]
        public void RollUniqueCandidates_ExcludesAlreadySelectedUnits()
        {
            List<UnitTemplate> pool = CreateUnitPool(5);
            SpriteDraftService service = CreateDraftService(pool, seed: 99);
            Assert.IsTrue(service.TryPick("unit-1"));
            Assert.IsTrue(service.TryPick("unit-3"));

            for (int round = 0; round < 20; round++)
            {
                IReadOnlyList<UnitTemplate> candidates = service.RollUniqueCandidates(3);
                Assert.AreEqual(3, candidates.Count);
                Assert.IsFalse(candidates.Any(c => c.UnitId == "unit-1" || c.UnitId == "unit-3"));
            }
        }

        [Test]
        public void RollUniqueCandidates_CountExceedsAvailable_ReturnsOnlyAvailable()
        {
            SpriteDraftService service = CreateDraftService(CreateUnitPool(3), seed: 5);

            Assert.AreEqual(3, service.RollUniqueCandidates(5).Count);

            Assert.IsTrue(service.TryPick("unit-1"));
            Assert.IsTrue(service.TryPick("unit-2"));
            IReadOnlyList<UnitTemplate> remaining = service.RollUniqueCandidates(5);
            Assert.AreEqual(1, remaining.Count);
            Assert.AreEqual("unit-3", remaining[0].UnitId);

            Assert.IsTrue(service.TryPick("unit-3"));
            Assert.AreEqual(0, service.RollUniqueCandidates(5).Count);
        }

        [Test]
        public void RollUniqueCandidates_CountZero_ReturnsEmpty()
        {
            SpriteDraftService service = CreateDraftService();

            Assert.AreEqual(0, service.RollUniqueCandidates(0).Count);
        }

        [Test]
        public void RollUniqueCandidates_NegativeCount_ThrowsArgumentOutOfRangeException()
        {
            SpriteDraftService service = CreateDraftService();

            Assert.Throws<ArgumentOutOfRangeException>(() => service.RollUniqueCandidates(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => service.RollUniqueCandidates(int.MinValue));
        }

        [Test]
        public void D05_SameSeed_TwoIndependentServices_ProduceIdenticalSequences()
        {
            List<UnitTemplate> pool = CreateUnitPool(8);
            SpriteDraftService first = CreateDraftService(pool, seed: 777);
            SpriteDraftService second = CreateDraftService(pool, seed: 777);

            for (int round = 0; round < 3; round++)
            {
                IReadOnlyList<UnitTemplate> expected = first.RollUniqueCandidates(5);
                IReadOnlyList<UnitTemplate> actual = second.RollUniqueCandidates(5);

                CollectionAssert.AreEqual(
                    expected.Select(t => t.UnitId).ToArray(),
                    actual.Select(t => t.UnitId).ToArray(),
                    "相同固定种子应产生完全一致的抽取序列（第 " + (round + 1) + " 轮）。");
            }
        }

        [Test]
        public void RollUniqueCandidates_ResultIsReadOnlySnapshot()
        {
            SpriteDraftService service = CreateDraftService();
            IReadOnlyList<UnitTemplate> candidates = service.RollUniqueCandidates(3);

            Assert.IsTrue(candidates is IList<UnitTemplate> list && list.IsReadOnly, "候选列表应为只读。");
            Assert.Throws<NotSupportedException>(() => ((IList<UnitTemplate>)candidates)[0] = CreateTemplate("hack"));
        }

        // ==================================================================
        // SpriteDraftService：D02 / D03 选精灵约束
        // ==================================================================

        [Test]
        public void D02_TryPickSameIdTwice_FirstTrueSecondFalse_SelectedContainsOne()
        {
            List<UnitTemplate> pool = CreateUnitPool(8);
            SpriteDraftService service = CreateDraftService(pool, seed: 1);

            Assert.IsTrue(service.TryPick("unit-2"));
            Assert.IsFalse(service.TryPick("unit-2"));

            Assert.AreEqual(1, service.SelectedUnits.Count);
            Assert.AreEqual("unit-2", service.SelectedUnits[0].UnitId);
        }

        [Test]
        public void TryPick_UnknownId_ReturnsFalse()
        {
            SpriteDraftService service = CreateDraftService();

            Assert.IsFalse(service.TryPick("not-in-pool"));
            Assert.AreEqual(0, service.SelectedUnits.Count);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void TryPick_NullOrBlank_ReturnsFalse(string unitId)
        {
            SpriteDraftService service = CreateDraftService();

            Assert.IsFalse(service.TryPick(unitId));
            Assert.AreEqual(0, service.SelectedUnits.Count);
        }

        [Test]
        public void TryPick_IsCaseSensitiveOrdinal()
        {
            SpriteDraftService service = CreateDraftService(
                new List<UnitTemplate> { CreateTemplate("alpha") },
                seed: 1);

            Assert.IsFalse(service.TryPick("ALPHA"));
            Assert.IsTrue(service.TryPick("alpha"));
        }

        [Test]
        public void D03_PickSixthUnit_ReturnsFalse_SelectedRemainsFive()
        {
            List<UnitTemplate> pool = CreateUnitPool(8);
            SpriteDraftService service = CreateDraftService(pool, seed: 3);

            for (int i = 1; i <= 5; i++)
            {
                Assert.IsTrue(service.TryPick("unit-" + i), "第 " + i + " 只应成功选中。");
            }

            Assert.IsFalse(service.TryPick("unit-6"));
            Assert.AreEqual(5, service.SelectedUnits.Count);
            CollectionAssert.AreEqual(
                new[] { "unit-1", "unit-2", "unit-3", "unit-4", "unit-5" },
                service.SelectedUnits.Select(t => t.UnitId).ToArray());
        }

        [Test]
        public void TryPick_RespectsConfigMaxSelectionCount()
        {
            SpriteDraftService service = CreateDraftService(CreateUnitPool(5), seed: 4, config: new StubConfig(2));

            Assert.AreEqual(2, service.MaxSelectionCount);
            Assert.IsTrue(service.TryPick("unit-1"));
            Assert.IsTrue(service.TryPick("unit-2"));
            Assert.IsFalse(service.TryPick("unit-3"));
            Assert.AreEqual(2, service.SelectedUnits.Count);
        }

        [Test]
        public void SelectedUnits_IsReadOnlySnapshot_NotMutatedByLaterPicks()
        {
            SpriteDraftService service = CreateDraftService();
            Assert.IsTrue(service.TryPick("unit-1"));
            IReadOnlyList<UnitTemplate> snapshot = service.SelectedUnits;

            Assert.IsTrue(snapshot is IList<UnitTemplate> list && list.IsReadOnly, "SelectedUnits 应为只读。");
            Assert.Throws<NotSupportedException>(() => ((IList<UnitTemplate>)snapshot).Clear());

            Assert.IsTrue(service.TryPick("unit-2"));
            Assert.AreEqual(1, snapshot.Count, "先前快照不应被后续选择改变。");
            Assert.AreEqual(2, service.SelectedUnits.Count);
        }

        // ==================================================================
        // SpriteDraftService：TryRemove / Clear / 封装
        // ==================================================================

        [Test]
        public void TryRemove_SelectedUnit_ReturnsTrue_ReleasesIdAndCapacity()
        {
            SpriteDraftService service = CreateDraftService(CreateUnitPool(8), seed: 5);
            for (int i = 1; i <= 5; i++)
            {
                Assert.IsTrue(service.TryPick("unit-" + i));
            }

            Assert.IsTrue(service.TryRemove("unit-3"));
            Assert.AreEqual(4, service.SelectedUnits.Count);
            Assert.IsFalse(service.SelectedUnits.Any(t => t.UnitId == "unit-3"));
            Assert.IsFalse(service.TryRemove("unit-3"));

            Assert.IsTrue(service.TryPick("unit-3"), "移除后应可重新选中该 ID。");
            Assert.AreEqual(5, service.SelectedUnits.Count);
            Assert.IsFalse(service.TryPick("unit-6"), "补回后再次达到上限，第 6 只仍应被拒绝。");
        }

        [Test]
        public void TryRemove_UnknownOrBlank_ReturnsFalse()
        {
            SpriteDraftService service = CreateDraftService();
            Assert.IsTrue(service.TryPick("unit-1"));

            Assert.IsFalse(service.TryRemove("not-exist"));
            Assert.IsFalse(service.TryRemove(null));
            Assert.IsFalse(service.TryRemove("  "));
            Assert.AreEqual(1, service.SelectedUnits.Count);
        }

        [Test]
        public void Clear_RemovesAllSelections_AndAllowsReselect()
        {
            SpriteDraftService service = CreateDraftService();
            for (int i = 1; i <= 5; i++)
            {
                Assert.IsTrue(service.TryPick("unit-" + i));
            }

            service.Clear();

            Assert.AreEqual(0, service.SelectedUnits.Count);
            Assert.IsTrue(service.TryPick("unit-1"));
            Assert.AreEqual(1, service.SelectedUnits.Count);
        }

        [Test]
        public void SpriteDraftService_IsSealed_WithPrivateFieldsAndReadOnlyProperties()
        {
            Type type = typeof(SpriteDraftService);
            Assert.IsTrue(type.IsSealed, "SpriteDraftService 应为 sealed。");

            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.IsTrue(field.IsPrivate, "实例字段必须为 private: " + field.Name);
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(property.GetSetMethod(false), "属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // T06.6：Roster 只读快照与 TryAddToPool 角色池增长
        // ==================================================================

        [Test]
        public void T066_Roster_ExposesAllInitialUnits_AsReadOnlySnapshot()
        {
            int baseline = CharacterTemplateCatalog.Default.Count;
            List<UnitTemplate> pool = CreateUnitPool(baseline);
            SpriteDraftService service = CreateDraftService(pool, seed: 11);

            IReadOnlyList<UnitTemplate> roster = service.Roster;
            Assert.AreEqual(baseline, roster.Count);
            for (int i = 0; i < baseline; i++)
            {
                Assert.AreSame(pool[i], roster[i], "Roster 应按入池顺序暴露原模板快照。");
                Assert.AreEqual("unit-" + (i + 1), roster[i].UnitId);
            }

            // 对只读快照的写操作必须被拒绝。
            IList<UnitTemplate> asList = roster as IList<UnitTemplate>;
            Assert.IsNotNull(asList);
            Assert.IsTrue(asList.IsReadOnly, "Roster 必须为只读快照。");
            Assert.Throws<NotSupportedException>(() => asList.Add(CreateTemplate("hacker")));
            Assert.Throws<NotSupportedException>(() => asList[0] = CreateTemplate("hacker"));
            Assert.Throws<NotSupportedException>(() => asList.RemoveAt(0));
            Assert.Throws<NotSupportedException>(() => asList.Clear());

            // 外部修改构造入参列表不影响 Roster。
            pool.Clear();
            Assert.AreEqual(baseline, service.Roster.Count);
        }

        [Test]
        public void T066_TryAddToPool_AppendsNewUnit_AndRosterGrowsWithoutChangingOriginalEntries()
        {
            int baseline = CharacterTemplateCatalog.Default.Count;
            SpriteDraftService service = CreateDraftService(CreateUnitPool(baseline), seed: 12);
            IReadOnlyList<UnitTemplate> before = service.Roster;
            Assert.AreEqual(baseline, before.Count);

            string newUnitId = "unit-" + (baseline + 1);
            UnitTemplate newUnit = CreateTemplate(newUnitId, RoleType.DPS, 150, 45, 8, 16);
            Assert.IsTrue(service.TryAddToPool(newUnit));

            Assert.AreEqual(baseline + 1, service.Roster.Count, "追加成功后 Roster 应变为 baseline + 1 只。");
            Assert.AreEqual(baseline, before.Count, "追加前导出的旧只读快照不得随池增长变化。");

            for (int i = 0; i < baseline; i++)
            {
                UnitTemplate original = before[i];
                UnitTemplate current = service.Roster[i];
                Assert.AreEqual(original.UnitId, current.UnitId);
                Assert.AreEqual(original.RoleType, current.RoleType);
                Assert.AreEqual(original.MaxHp, current.MaxHp);
                Assert.AreEqual(original.Attack, current.Attack);
                Assert.AreEqual(original.Defense, current.Defense);
                Assert.AreEqual(original.Speed, current.Speed);
            }

            UnitTemplate appended = service.Roster[baseline];
            Assert.AreEqual(newUnitId, appended.UnitId);
            Assert.AreEqual(RoleType.DPS, appended.RoleType);
            Assert.AreEqual(150, appended.MaxHp);
            Assert.AreEqual(45, appended.Attack);
            Assert.AreEqual(8, appended.Defense);
            Assert.AreEqual(16, appended.Speed);
            Assert.AreEqual(0, service.SelectedUnits.Count, "追加角色池不应自动改变已选列表。");
        }

        [Test]
        public void T066_TryAddToPool_NullTemplate_ThrowsArgumentNullException()
        {
            int baseline = CharacterTemplateCatalog.Default.Count;
            SpriteDraftService service = CreateDraftService(CreateUnitPool(baseline), seed: 10);
            Assert.AreEqual(baseline, service.Roster.Count);

            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
                () => service.TryAddToPool(null));
            Assert.AreEqual("template", ex.ParamName);
            Assert.AreEqual(baseline, service.Roster.Count);
        }

        [Test]
        public void T066_TryAddToPool_DuplicateUnitId_ReturnsFalse_AndDoesNotOverwriteOriginalSnapshot()
        {
            int baseline = CharacterTemplateCatalog.Default.Count;
            SpriteDraftService service = CreateDraftService(CreateUnitPool(baseline), seed: 13);
            Assert.AreEqual(baseline, service.Roster.Count);
            UnitTemplate originalUnit3 = service.Roster[2];
            Assert.AreEqual("unit-3", originalUnit3.UnitId);
            int originalMaxHp = originalUnit3.MaxHp;
            int originalAttack = originalUnit3.Attack;
            int originalDefense = originalUnit3.Defense;
            int originalSpeed = originalUnit3.Speed;
            RoleType originalRole = originalUnit3.RoleType;

            UnitTemplate duplicate = CreateTemplate("unit-3", RoleType.Tank, 999, 999, 999, 999);
            Assert.IsFalse(service.TryAddToPool(duplicate), "重复 UnitId 应被拒绝。");
            Assert.AreEqual(baseline, service.Roster.Count, "重复追加不得改变角色池数量。");

            UnitTemplate afterUnit3 = service.Roster[2];
            Assert.AreSame(originalUnit3, afterUnit3, "重复追加不得替换原快照对象。");
            Assert.AreEqual(originalRole, afterUnit3.RoleType);
            Assert.AreEqual(originalMaxHp, afterUnit3.MaxHp);
            Assert.AreEqual(originalAttack, afterUnit3.Attack);
            Assert.AreEqual(originalDefense, afterUnit3.Defense);
            Assert.AreEqual(originalSpeed, afterUnit3.Speed);

            // TryPick 读到的也必须是原快照数值，而非被拒绝的新模板。
            Assert.IsTrue(service.TryPick("unit-3"));
            UnitTemplate picked = service.SelectedUnits[0];
            Assert.AreSame(originalUnit3, picked);
            Assert.AreEqual(originalMaxHp, picked.MaxHp);
            Assert.AreEqual(originalAttack, picked.Attack);

            // 对刚追加的新角色重复 UnitId 同样拒绝，且保留首次追加的数值。
            string newUnitId = "unit-" + (baseline + 1);
            UnitTemplate newUnit = CreateTemplate(newUnitId, RoleType.DPS, 150, 45, 8, 16);
            Assert.IsTrue(service.TryAddToPool(newUnit));
            UnitTemplate conflictingNew = CreateTemplate(newUnitId, RoleType.Tank, 1, 1, 1, 1);
            Assert.IsFalse(service.TryAddToPool(conflictingNew));
            Assert.AreEqual(baseline + 1, service.Roster.Count);
            Assert.AreSame(newUnit, service.Roster[baseline]);
            Assert.AreEqual(150, service.Roster[baseline].MaxHp);
        }

        [Test]
        public void T066_AddedRosterUnit_CanBeRolledAndPickedImmediately()
        {
            int baseline = CharacterTemplateCatalog.Default.Count;
            SpriteDraftService service = CreateDraftService(CreateUnitPool(baseline), seed: 14);
            string newUnitId = "unit-" + (baseline + 1);
            UnitTemplate newUnit = CreateTemplate(newUnitId, RoleType.Speedster, 90, 30, 5, 22);
            Assert.IsTrue(service.TryAddToPool(newUnit));

            // 新追加角色应可立即进入随机候选范围。
            IReadOnlyList<UnitTemplate> candidates = service.RollUniqueCandidates(baseline + 1);
            Assert.AreEqual(baseline + 1, candidates.Count);
            Assert.AreEqual(1, candidates.Count(t => t.UnitId == newUnitId && ReferenceEquals(t, newUnit)));

            // 新追加角色应可立即被 TryPick 选入上阵，且不能重复选中。
            Assert.IsTrue(service.TryPick(newUnitId), "追加后的新角色应可立即被 TryPick 选中。");
            Assert.AreEqual(1, service.SelectedUnits.Count);
            Assert.AreSame(newUnit, service.SelectedUnits[0]);
            Assert.AreEqual(90, service.SelectedUnits[0].MaxHp);
            Assert.AreEqual(22, service.SelectedUnits[0].Speed);
            Assert.IsFalse(service.TryPick(newUnitId), "同一新角色不得重复选中。");

            // 新增角色仍受上阵 5 人上限约束。
            for (int i = 1; i <= 4; i++)
            {
                Assert.IsTrue(service.TryPick("unit-" + i));
            }

            Assert.AreEqual(5, service.SelectedUnits.Count);
            Assert.IsFalse(service.TryPick("unit-5"), "上阵满 5 人后即使池中还有未选角色也不得突破上限。");
        }

        // ==================================================================
        // BuffDefinition / StatBonus / 枚举契约
        // ==================================================================

        [Test]
        public void BuffEffectType_EnumValues_MatchContract()
        {
            Assert.AreEqual(0, (int)BuffEffectType.GlobalSpeedPercent);
            Assert.AreEqual(1, (int)BuffEffectType.GlobalAttackFlat);
            Assert.AreEqual(2, (int)BuffEffectType.GlobalDefenseFlat);
            Assert.AreEqual(3, (int)BuffEffectType.GlobalMaxHpPercent);
            Assert.AreEqual(4, (int)BuffEffectType.AdjacentDefenseFlat);
        }

        [Test]
        public void BuffDefinition_StoresSnapshot_WithEmptyDefaultDescription()
        {
            BuffDefinition buff = new BuffDefinition("speed-15", "全体 SPD+15%", BuffEffectType.GlobalSpeedPercent, 0.15);

            Assert.AreEqual("speed-15", buff.BuffId);
            Assert.AreEqual("全体 SPD+15%", buff.DisplayName);
            Assert.AreEqual(BuffEffectType.GlobalSpeedPercent, buff.EffectType);
            Assert.AreEqual(0.15, buff.Value);
            Assert.AreEqual(string.Empty, buff.Description);

            BuffDefinition withDescription = new BuffDefinition("x", "X", BuffEffectType.GlobalAttackFlat, 1, "desc");
            Assert.AreEqual("desc", withDescription.Description);
        }

        [Test]
        public void BuffDefinition_NullBuffId_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => new BuffDefinition(null, "name", BuffEffectType.GlobalAttackFlat, 1));
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("\t")]
        public void BuffDefinition_WhitespaceBuffId_ThrowsArgumentException(string buffId)
        {
            Assert.Throws<ArgumentException>(
                () => new BuffDefinition(buffId, "name", BuffEffectType.GlobalAttackFlat, 1));
        }

        [Test]
        public void BuffDefinition_NonFiniteValue_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("a", "A", BuffEffectType.GlobalAttackFlat, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("a", "A", BuffEffectType.GlobalAttackFlat, double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("a", "A", BuffEffectType.GlobalAttackFlat, double.NegativeInfinity));
        }

        [Test]
        public void BuffDefinition_IsSealed_WithReadOnlyProperties()
        {
            Type type = typeof(BuffDefinition);
            Assert.IsTrue(type.IsSealed, "BuffDefinition 应为 sealed。");

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(property.GetSetMethod(false), "BuffDefinition 属性不应有公开 setter: " + property.Name);
            }
        }

        [Test]
        public void StatBonus_IsReadOnlyStruct_WithExpectedFields()
        {
            Type type = typeof(StatBonus);
            Assert.IsTrue(type.IsValueType, "StatBonus 应为值类型 struct。");
            Assert.IsTrue(type.IsSealed, "struct 应为 sealed。");

            StatBonus bonus = new StatBonus(3, 4, 0.30, 0.10);
            Assert.AreEqual(3, bonus.AttackFlat);
            Assert.AreEqual(4, bonus.DefenseFlat);
            Assert.AreEqual(0.30, bonus.SpeedPercent);
            Assert.AreEqual(0.10, bonus.MaxHpPercent);

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(property.GetSetMethod(false), "StatBonus 属性不应有公开 setter: " + property.Name);
            }
        }

        // ==================================================================
        // BuffSystem 构造与校验
        // ==================================================================

        [Test]
        public void BuffSystem_NullPool_ThrowsArgumentNullException()
        {
            ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => new BuffSystem(null));
            Assert.AreEqual("pool", ex.ParamName);
        }

        [Test]
        public void BuffSystem_PoolContainingNull_ThrowsArgumentException()
        {
            var pool = new List<BuffDefinition> { CreateBuff("a"), null };

            Assert.Throws<ArgumentException>(() => new BuffSystem(pool));
        }

        [Test]
        public void BuffSystem_DuplicateBuffId_ThrowsArgumentException()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("dup"),
                CreateBuff("other"),
                CreateBuff("dup")
            };

            Assert.Throws<ArgumentException>(() => new BuffSystem(pool));
        }

        [Test]
        public void BuffSystem_DuplicateBuffIdCheck_IsOrdinal_CaseDifferentAllowed()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("buff-a"),
                CreateBuff("BUFF-A")
            };

            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));

            Assert.AreEqual(2, system.RollChoices(2).Count);
        }

        [Test]
        public void BuffSystem_Initial_ActiveBuffsAndChoicesAreEmpty()
        {
            BuffSystem system = CreateBuffSystem();

            Assert.AreEqual(0, system.ActiveBuffs.Count);
            Assert.AreEqual(0, system.CurrentChoices.Count);
        }

        [Test]
        public void BuffSystem_PoolDefensiveCopy_ExternalListMutationDoesNotAffectSystem()
        {
            var pool = CreateBuffPool();
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));

            pool.Clear();
            pool.Add(CreateBuff("late"));

            Assert.AreEqual(5, system.RollChoices(10).Count);
            Assert.IsFalse(system.CurrentChoices.Any(b => b.BuffId == "late"));
        }

        // ==================================================================
        // BuffSystem：B01 候选抽取与边界
        // ==================================================================

        [Test]
        public void B01_RollChoices_ThreeFromFive_ReturnsThreeDistinctIdsFromPool()
        {
            List<BuffDefinition> pool = CreateBuffPool();
            BuffSystem system = CreateBuffSystem(pool, seed: 2026);
            HashSet<string> poolIds = new HashSet<string>(pool.Select(b => b.BuffId), StringComparer.Ordinal);

            IReadOnlyList<BuffDefinition> choices = system.RollChoices(3);

            Assert.AreEqual(3, choices.Count);
            var returnedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BuffDefinition choice in choices)
            {
                Assert.IsNotNull(choice);
                Assert.IsTrue(returnedIds.Add(choice.BuffId), "候选 BuffId 不得重复: " + choice.BuffId);
                Assert.IsTrue(poolIds.Contains(choice.BuffId), "候选必须来自配置池: " + choice.BuffId);
            }

            CollectionAssert.AreEqual(
                choices.Select(b => b.BuffId).ToArray(),
                system.CurrentChoices.Select(b => b.BuffId).ToArray(),
                "CurrentChoices 应缓存本次 roll 结果。");
        }

        [Test]
        public void RollChoices_DefaultCount_IsThree()
        {
            BuffSystem system = CreateBuffSystem();

            Assert.AreEqual(3, system.RollChoices().Count);
        }

        [Test]
        public void RollChoices_CountZero_ReturnsEmpty_AndClearsPreviousChoices()
        {
            BuffSystem system = CreateBuffSystem();
            Assert.AreEqual(3, system.RollChoices(3).Count);

            IReadOnlyList<BuffDefinition> empty = system.RollChoices(0);

            Assert.AreEqual(0, empty.Count);
            Assert.AreEqual(0, system.CurrentChoices.Count);
        }

        [Test]
        public void RollChoices_NegativeCount_ThrowsArgumentOutOfRangeException()
        {
            BuffSystem system = CreateBuffSystem();

            Assert.Throws<ArgumentOutOfRangeException>(() => system.RollChoices(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => system.RollChoices(int.MinValue));
        }

        [Test]
        public void RollChoices_CountExceedsPool_ReturnsAllPoolBuffs()
        {
            BuffSystem system = CreateBuffSystem();

            IReadOnlyList<BuffDefinition> choices = system.RollChoices(99);

            Assert.AreEqual(5, choices.Count);
            Assert.AreEqual(5, choices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());
        }

        [Test]
        public void RollChoices_ReplacesPreviousChoices()
        {
            BuffSystem system = CreateBuffSystem(seed: 12);
            system.RollChoices(3);

            IReadOnlyList<BuffDefinition> second = system.RollChoices(2);

            Assert.AreEqual(2, second.Count);
            Assert.AreEqual(2, system.CurrentChoices.Count);
        }

        [Test]
        public void RollChoices_SameSeed_ProducesIdenticalSequence()
        {
            BuffSystem first = CreateBuffSystem(seed: 555);
            BuffSystem second = CreateBuffSystem(seed: 555);

            for (int round = 0; round < 3; round++)
            {
                CollectionAssert.AreEqual(
                    first.RollChoices(3).Select(b => b.BuffId).ToArray(),
                    second.RollChoices(3).Select(b => b.BuffId).ToArray(),
                    "相同固定种子应产生一致的 Buff 候选序列（第 " + (round + 1) + " 轮）。");
            }
        }

        [Test]
        public void RollChoices_ResultAndCurrentChoices_AreReadOnlySnapshots()
        {
            BuffSystem system = CreateBuffSystem();
            IReadOnlyList<BuffDefinition> returned = system.RollChoices(3);
            IReadOnlyList<BuffDefinition> current = system.CurrentChoices;

            Assert.IsTrue(returned is IList<BuffDefinition> returnedList && returnedList.IsReadOnly);
            Assert.IsTrue(current is IList<BuffDefinition> currentList && currentList.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => ((IList<BuffDefinition>)current).Clear());

            system.RollChoices(3);
            system.ApplyChoice(system.CurrentChoices[0].BuffId);

            Assert.AreEqual(3, returned.Count, "先前返回的候选快照不应被后续 roll/apply 改变。");
            Assert.AreEqual(3, current.Count, "先前 CurrentChoices 快照不应被后续操作改变。");
            Assert.AreEqual(0, system.CurrentChoices.Count);
        }

        // ==================================================================
        // BuffSystem：B02 ApplyChoice 与永久叠加
        // ==================================================================

        [Test]
        public void B02_ApplyChoice_FirstTrueClearsChoices_SecondCallFalse()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("A", BuffEffectType.GlobalAttackFlat, 1),
                CreateBuff("B", BuffEffectType.GlobalDefenseFlat, 1),
                CreateBuff("C", BuffEffectType.GlobalSpeedPercent, 0.05)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            IReadOnlyList<BuffDefinition> choices = system.RollChoices(3);
            Assert.AreEqual(3, choices.Count);

            Assert.IsTrue(system.ApplyChoice("A"));
            Assert.AreEqual(1, system.ActiveBuffs.Count);
            Assert.AreEqual("A", system.ActiveBuffs[0].BuffId);
            Assert.AreEqual(0, system.CurrentChoices.Count, "ApplyChoice 成功后必须清空 CurrentChoices。");

            Assert.IsFalse(system.ApplyChoice("A"), "清空后不得重复领取同一候选。");
            Assert.IsFalse(system.ApplyChoice("B"), "清空后不得再领取本轮其它候选。");
            Assert.AreEqual(1, system.ActiveBuffs.Count);
        }

        [Test]
        public void ApplyChoice_WithoutRollingChoices_ReturnsFalse()
        {
            BuffSystem system = CreateBuffSystem();

            Assert.IsFalse(system.ApplyChoice("buff-speed"));
            Assert.AreEqual(0, system.ActiveBuffs.Count);
        }

        [Test]
        public void ApplyChoice_UnknownId_ReturnsFalse_AndKeepsChoicesIntact()
        {
            BuffSystem system = CreateBuffSystem(seed: 8);
            IReadOnlyList<BuffDefinition> choices = system.RollChoices(3);

            Assert.IsFalse(system.ApplyChoice("not-a-choice"));
            Assert.AreEqual(0, system.ActiveBuffs.Count);
            Assert.AreEqual(3, system.CurrentChoices.Count, "未命中候选时不应清空候选。");

            string validId = choices[0].BuffId;
            Assert.IsTrue(system.ApplyChoice(validId));
            Assert.AreEqual(1, system.ActiveBuffs.Count);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void ApplyChoice_NullOrBlank_ReturnsFalse(string buffId)
        {
            BuffSystem system = CreateBuffSystem();
            system.RollChoices(3);

            Assert.IsFalse(system.ApplyChoice(buffId));
            Assert.AreEqual(0, system.ActiveBuffs.Count);
            Assert.AreEqual(3, system.CurrentChoices.Count);
        }

        [Test]
        public void ApplyChoice_IsCaseSensitiveOrdinal()
        {
            var pool = new List<BuffDefinition> { CreateBuff("buff-a") };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);

            Assert.IsFalse(system.ApplyChoice("BUFF-A"));
            Assert.IsTrue(system.ApplyChoice("buff-a"));
        }

        [Test]
        public void ApplyChoice_AcrossRounds_AppendsPermanently()
        {
            BuffSystem system = CreateBuffSystem(seed: 21);

            system.RollChoices(3);
            string firstId = system.CurrentChoices[0].BuffId;
            Assert.IsTrue(system.ApplyChoice(firstId));

            system.RollChoices(3);
            string secondId = system.CurrentChoices[0].BuffId;
            Assert.IsTrue(system.ApplyChoice(secondId));

            Assert.AreEqual(2, system.ActiveBuffs.Count);
            Assert.AreEqual(firstId, system.ActiveBuffs[0].BuffId);
            Assert.AreEqual(secondId, system.ActiveBuffs[1].BuffId);
        }

        [Test]
        public void SkipCurrentChoices_ClearsChoices_KeepsActiveBuffs_AndAllowsNextSelection()
        {
            BuffSystem system = CreateBuffSystem(seed: 21);

            system.RollChoices(3);
            string firstAppliedId = system.CurrentChoices[0].BuffId;
            Assert.IsTrue(system.ApplyChoice(firstAppliedId));

            system.RollChoices(3);
            string skippedId = system.CurrentChoices[0].BuffId;
            int stacksBeforeSkip = system.GetStackCount(firstAppliedId);

            system.SkipCurrentChoices();

            Assert.AreEqual(0, system.CurrentChoices.Count, "跳过/拒绝后本轮候选必须清空。");
            Assert.AreEqual(1, system.ActiveBuffs.Count, "跳过/拒绝不得修改已生效 Buff 集合。");
            Assert.AreEqual(firstAppliedId, system.ActiveBuffs[0].BuffId);
            Assert.AreEqual(stacksBeforeSkip, system.GetStackCount(firstAppliedId), "已生效 Buff 层数不得变化。");
            Assert.AreEqual(0, system.GetStackCount(skippedId), "被跳过的候选不得写入 Buff 集合。");
            Assert.IsFalse(system.ApplyChoice(skippedId), "跳过后不得再领取被丢弃的候选。");
            Assert.AreEqual(1, system.ActiveBuffs.Count);

            // 跳过不阻塞流程：下一轮仍可正常抽取并领取
            Assert.AreEqual(3, system.RollChoices(3).Count);
            Assert.IsTrue(system.ApplyChoice(system.CurrentChoices[0].BuffId));
            Assert.AreEqual(2, system.ActiveBuffs.Count);
        }

        [Test]
        public void SkipCurrentChoices_WithoutRolling_IsSafeAndNoOp()
        {
            BuffSystem system = CreateBuffSystem(seed: 3);

            system.SkipCurrentChoices();

            Assert.AreEqual(0, system.CurrentChoices.Count);
            Assert.AreEqual(0, system.ActiveBuffs.Count);
        }

        [Test]
        public void ActiveBuffs_IsReadOnlySnapshot_NotChangedByLaterApply()
        {
            BuffSystem system = CreateBuffSystem(seed: 22);
            system.RollChoices(3);
            system.ApplyChoice(system.CurrentChoices[0].BuffId);

            IReadOnlyList<BuffDefinition> snapshot = system.ActiveBuffs;
            Assert.IsTrue(snapshot is IList<BuffDefinition> list && list.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => ((IList<BuffDefinition>)snapshot).Clear());

            system.RollChoices(3);
            system.ApplyChoice(system.CurrentChoices[0].BuffId);

            Assert.AreEqual(1, snapshot.Count, "先前 ActiveBuffs 快照不应被后续领取改变。");
            Assert.AreEqual(2, system.ActiveBuffs.Count);
        }

        [Test]
        public void BuffSystem_HasNoRevokeOrDeleteApi_AndIsSealedWithPrivateFields()
        {
            Type type = typeof(BuffSystem);
            Assert.IsTrue(type.IsSealed, "BuffSystem 应为 sealed。");

            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.IsTrue(field.IsPrivate, "实例字段必须为 private: " + field.Name);
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(property.GetSetMethod(false), "属性不应有公开 setter: " + property.Name);
            }

            string[] forbiddenFragments = { "Remove", "Clear", "Undo", "Reset", "Delete" };
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                // 编译器为 public event（如 T86 BuffAcquired）生成的 add_/remove_ 访问器属于事件订阅机制，并非撤销/删除 API。
                if (method.IsSpecialName)
                {
                    continue;
                }

                foreach (string fragment in forbiddenFragments)
                {
                    Assert.IsFalse(
                        method.Name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0,
                        "BuffSystem 不应暴露撤销/删除 API: " + method.Name);
                }
            }
        }

        // ==================================================================
        // BuffSystem：B03 / B04 / B05 ComputeUnitBonus
        // ==================================================================

        [Test]
        public void B03_TwoSpeedBuffs_StackPermanentlyToThirtyPercent()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("speed-1", BuffEffectType.GlobalSpeedPercent, 0.15),
                CreateBuff("speed-2", BuffEffectType.GlobalSpeedPercent, 0.15)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(7));

            for (int round = 1; round <= 2; round++)
            {
                IReadOnlyList<BuffDefinition> choices = system.RollChoices(2);
                Assert.AreEqual(2, choices.Count);
                string targetId = round == 1 ? "speed-1" : "speed-2";
                Assert.IsTrue(system.ApplyChoice(targetId));
            }

            StatBonus bonus = system.ComputeUnitBonus(1, Snapshot());

            Assert.AreEqual(2, system.ActiveBuffs.Count);
            Assert.AreEqual(0.30, bonus.SpeedPercent, 1e-9, "两轮同名效果应累加为 30%，不可互相覆盖。");
            Assert.AreEqual(0, bonus.AttackFlat);
            Assert.AreEqual(0, bonus.DefenseFlat);
            Assert.AreEqual(0.0, bonus.MaxHpPercent, 1e-9);
        }

        [Test]
        public void B04_AdjacentDefenseFlat_TwoOrthogonalAllies_AddsFourDefense_IgnoresDiagonal()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("adj-def-2", BuffEffectType.AdjacentDefenseFlat, 2)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);
            Assert.IsTrue(system.ApplyChoice("adj-def-2"));

            // 槽位 5(中中) 的曼哈顿距离 1 邻居为：2(上)、4(左)、6(右)、8(下)。
            // 槽位 1(左上) 是斜角，不计入相邻；槽位 5 自身不计入。
            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "diagonal-ally"),
                new KeyValuePair<int, string>(2, "ally-up"),
                new KeyValuePair<int, string>(4, "ally-left"),
                new KeyValuePair<int, string>(5, "self"));

            StatBonus bonus = system.ComputeUnitBonus(5, snapshot);

            Assert.AreEqual(4, bonus.DefenseFlat, "2 个正交相邻友军 × 2 防御 = 4；斜角槽位 1 不得计入。");
            Assert.AreEqual(0, bonus.AttackFlat);
            Assert.AreEqual(0.0, bonus.SpeedPercent, 1e-9);
            Assert.AreEqual(0.0, bonus.MaxHpPercent, 1e-9);
        }

        [Test]
        public void AdjacentDefenseFlat_DiagonalOnly_AddsZero()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("adj-def-2", BuffEffectType.AdjacentDefenseFlat, 2)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);
            system.ApplyChoice("adj-def-2");

            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "diagonal"),
                new KeyValuePair<int, string>(5, "self"));

            Assert.AreEqual(0, system.ComputeUnitBonus(5, snapshot).DefenseFlat);
        }

        [Test]
        public void AdjacentDefenseFlat_EmptyOrNullSnapshot_OrInvalidSlot_AddsZero()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("adj-def-2", BuffEffectType.AdjacentDefenseFlat, 2)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);
            system.ApplyChoice("adj-def-2");

            Assert.AreEqual(0, system.ComputeUnitBonus(5, null).DefenseFlat);
            Assert.AreEqual(0, system.ComputeUnitBonus(5, Snapshot()).DefenseFlat);
            Assert.AreEqual(0, system.ComputeUnitBonus(0, Snapshot(new KeyValuePair<int, string>(1, "a"))).DefenseFlat);
            Assert.AreEqual(0, system.ComputeUnitBonus(-1, Snapshot(new KeyValuePair<int, string>(1, "a"))).DefenseFlat);
        }

        [Test]
        public void AdjacentDefenseFlat_BlankUnitIdsAndOutOfRangeSlots_AreIgnored()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("adj-def-2", BuffEffectType.AdjacentDefenseFlat, 2)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);
            system.ApplyChoice("adj-def-2");

            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(2, "   "),
                new KeyValuePair<int, string>(5, "self"),
                new KeyValuePair<int, string>(0, "invalid-slot"),
                new KeyValuePair<int, string>(-3, "negative-slot"),
                new KeyValuePair<int, string>(4, "ally-left"));

            Assert.AreEqual(2, system.ComputeUnitBonus(5, snapshot).DefenseFlat);
        }

        [Test]
        public void AdjacentDefenseFlat_RespectsColsForGridCoordinates()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("adj-def-2", BuffEffectType.AdjacentDefenseFlat, 2)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(1));
            system.RollChoices(1);
            system.ApplyChoice("adj-def-2");

            // T07.5 列主序下 slot 1 与 slot 3 在默认竖排 3 格时同列距离 2（不邻接）；
            // 传 2 时 slot3 变到 slot1 正下方（曼哈顿 1）。转置不改变曼哈顿距离结论。
            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "ally"),
                new KeyValuePair<int, string>(3, "self"));

            Assert.AreEqual(0, system.ComputeUnitBonus(3, snapshot, cols: 3).DefenseFlat);
            Assert.AreEqual(2, system.ComputeUnitBonus(3, snapshot, cols: 2).DefenseFlat);
        }

        [Test]
        public void B05_NoBuffsSelected_ReturnsAllZero()
        {
            BuffSystem system = CreateBuffSystem();
            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "a"),
                new KeyValuePair<int, string>(2, "b"),
                new KeyValuePair<int, string>(4, "c"),
                new KeyValuePair<int, string>(5, "self"));

            StatBonus bonus = system.ComputeUnitBonus(5, snapshot);

            Assert.AreEqual(0, bonus.AttackFlat);
            Assert.AreEqual(0, bonus.DefenseFlat);
            Assert.AreEqual(0.0, bonus.SpeedPercent, 1e-9);
            Assert.AreEqual(0.0, bonus.MaxHpPercent, 1e-9);
        }

        [Test]
        public void ComputeUnitBonus_GlobalBuffsAccumulateAcrossAllTypes()
        {
            var pool = new List<BuffDefinition>
            {
                CreateBuff("atk-3", BuffEffectType.GlobalAttackFlat, 3),
                CreateBuff("atk-2", BuffEffectType.GlobalAttackFlat, 2),
                CreateBuff("def-2", BuffEffectType.GlobalDefenseFlat, 2),
                CreateBuff("def-1", BuffEffectType.GlobalDefenseFlat, 1),
                CreateBuff("hp-10", BuffEffectType.GlobalMaxHpPercent, 0.10),
                CreateBuff("speed-15", BuffEffectType.GlobalSpeedPercent, 0.15)
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(3));

            foreach (BuffDefinition buff in pool)
            {
                system.RollChoices(pool.Count);
                Assert.IsTrue(system.ApplyChoice(buff.BuffId));
            }

            StatBonus bonus = system.ComputeUnitBonus(1, Snapshot());

            Assert.AreEqual(5, bonus.AttackFlat);
            Assert.AreEqual(3, bonus.DefenseFlat);
            Assert.AreEqual(0.15, bonus.SpeedPercent, 1e-9);
            Assert.AreEqual(0.10, bonus.MaxHpPercent, 1e-9);
        }

        [Test]
        public void ComputeUnitBonus_AllEffectTypesTogether_ProduceCombinedBonus()
        {
            BuffSystem system = CreateBuffSystem(seed: 4);
            foreach (string id in new[]
            {
                "buff-speed", "buff-attack", "buff-defense", "buff-maxhp", "buff-adjacent-defense"
            })
            {
                // 每轮需要重新 roll 才能再次 ApplyChoice；先取当前候选再逐个领取。
                system.RollChoices(5);
                Assert.IsTrue(system.ApplyChoice(id), "应可领取候选: " + id);
            }

            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "diagonal"),
                new KeyValuePair<int, string>(2, "up"),
                new KeyValuePair<int, string>(4, "left"),
                new KeyValuePair<int, string>(5, "self"));

            StatBonus bonus = system.ComputeUnitBonus(5, snapshot);

            Assert.AreEqual(5, system.ActiveBuffs.Count);
            Assert.AreEqual(3, bonus.AttackFlat);
            Assert.AreEqual(6, bonus.DefenseFlat, "全局 DEF+2 与 相邻 DEF+2×2友军(4) 应累加为 6。");
            Assert.AreEqual(0.15, bonus.SpeedPercent, 1e-9);
            Assert.AreEqual(0.10, bonus.MaxHpPercent, 1e-9);
        }

        [Test]
        public void ComputeUnitBonus_AdjacentBuffWithNoNeighbors_StillAppliesGlobalComponents()
        {
            BuffSystem system = CreateBuffSystem(seed: 5);
            system.RollChoices(5);
            Assert.IsTrue(system.ApplyChoice("buff-adjacent-defense"));
            system.RollChoices(5);
            Assert.IsTrue(system.ApplyChoice("buff-attack"));

            StatBonus bonus = system.ComputeUnitBonus(5, Snapshot(new KeyValuePair<int, string>(5, "self")));

            Assert.AreEqual(3, bonus.AttackFlat);
            Assert.AreEqual(0, bonus.DefenseFlat, "无相邻友军时相邻防御 Buff 不生效。");
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(-3)]
        public void ComputeUnitBonus_NonPositiveCols_ThrowsArgumentOutOfRangeException(int cols)
        {
            BuffSystem withBuffs = CreateBuffSystem(seed: 6);
            withBuffs.RollChoices(1);
            withBuffs.ApplyChoice(withBuffs.CurrentChoices[0].BuffId);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => withBuffs.ComputeUnitBonus(1, Snapshot(), cols));

            BuffSystem noBuffs = CreateBuffSystem();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => noBuffs.ComputeUnitBonus(1, Snapshot(), cols));
        }

        [Test]
        public void ComputeUnitBonus_GlobalBuffs_ApplyEvenForInvalidSlot_WhileAdjacentDoesNot()
        {
            BuffSystem system = CreateBuffSystem(seed: 7);
            system.RollChoices(5);
            Assert.IsTrue(system.ApplyChoice("buff-attack"));
            system.RollChoices(5);
            Assert.IsTrue(system.ApplyChoice("buff-adjacent-defense"));

            StatBonus bonus = system.ComputeUnitBonus(0, Snapshot(new KeyValuePair<int, string>(1, "ally")));

            Assert.AreEqual(3, bonus.AttackFlat);
            Assert.AreEqual(0, bonus.DefenseFlat);
        }
    }
}
