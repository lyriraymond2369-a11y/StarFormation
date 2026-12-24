using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Stage;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T08 验收测试：扩充 Buff 池（18 个永久 Buff）与战斗可读性事件。
    /// 覆盖任务包黄金真值表 G1–G7：3 选 1 去重与固定种子确定性、MaxStacks 剔除与候选不足、
    /// 列主序站位协同动态重算、0 伤标记与不负血、阵亡跳过顺位与回合续航、Boss P3 过载独立事件与层数、
    /// 以及 3 组固定种子 × 20 局整局闭环冒烟。
    /// 仅通过公开 API 与测试替身验证契约，不依赖内部实现细节。
    /// </summary>
    [TestFixture]
    public class T08BuffPoolAndReadabilityTests
    {
        private const int MaxRoundsLimit = 50;
        private const int SelectedUnitCount = 5;

        // ==================================================================
        // 辅助方法与测试替身
        // ==================================================================

        private static GameConfig CreateConfig(int maxRounds = MaxRoundsLimit)
        {
            return new GameConfig(
                rows: 3,
                cols: 3,
                maxDeployedUnits: SelectedUnitCount,
                totalStages: 3,
                maxRounds: maxRounds);
        }

        private static CharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slot,
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            return new CharacterBase(
                RoleType.Balanced,
                side,
                slot,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);
        }

        private static BuffSystem CreateCatalogSystem(int seed)
        {
            return new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(seed));
        }

        private static void GrantBuff(BuffSystem system, string buffId)
        {
            system.RollChoices(system.Pool.Count);
            Assert.IsTrue(
                system.CurrentChoices.Any(b => StringComparer.Ordinal.Equals(b.BuffId, buffId)),
                "全量候选应包含指定 Buff: " + buffId);
            Assert.IsTrue(system.ApplyChoice(buffId), "应可领取指定 Buff: " + buffId);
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

        private static List<BuffDefinition> CreateStackCappedPool()
        {
            return new List<BuffDefinition>
            {
                new BuffDefinition("cap-1", "一叠", BuffEffectType.GlobalAttackFlat, 1, "", BuffCategory.BaseStat, "全队", 1, ""),
                new BuffDefinition("cap-2", "二叠", BuffEffectType.GlobalAttackFlat, 2, "", BuffCategory.BaseStat, "全队", 2, ""),
                new BuffDefinition("cap-3", "三叠", BuffEffectType.GlobalAttackFlat, 3, "", BuffCategory.BaseStat, "全队", 3, ""),
                new BuffDefinition("uncapped", "无上限", BuffEffectType.GlobalAttackFlat, 4, "", BuffCategory.BaseStat, "全队", 0, "")
            };
        }

        /// <summary>
        /// 测试替身：Heal 不做存活守卫（用于抓出“允许回合续航给 HP==0 单位回血”的变异）。
        /// 正常实现下 BattleBuffRuntime 必须在调用 Heal 前过滤阵亡单位，因此本替身的 HealCalls 应保持 0。
        /// </summary>
        private sealed class RegenProbeUnit : ICharacterBase
        {
            public RegenProbeUnit(string id, TeamSide side, int slot, int maxHp, int hp)
            {
                InstanceId = id;
                TeamSide = side;
                SlotIndex = slot;
                MaxHp = maxHp;
                CurrentHp = hp;
            }

            public string InstanceId { get; }
            public RoleType RoleType => RoleType.Balanced;
            public TeamSide TeamSide { get; }
            public int SlotIndex { get; private set; }
            public int Row => (SlotIndex - 1) % 3;
            public int Col => (SlotIndex - 1) / 3;
            public bool IsSlotLocked => false;
            public int MaxHp { get; }
            public int CurrentHp { get; private set; }
            public int Attack => 10;
            public int Defense => 5;
            public int Speed => 5;
            public bool IsAlive => CurrentHp > 0;
            public int HealCalls { get; private set; }
            public event Action<ICharacterBase, int, int> HpChanged { add { } remove { } }
            public event Action<ICharacterBase> Died { add { } remove { } }
            public event Action<ICharacterBase, int> Revived { add { } remove { } }
            public event Action<ICharacterBase> TurnStarted { add { } remove { } }
            public event Action<ICharacterBase> TurnEnded { add { } remove { } }
            public event Action<ICharacterBase, int, int> SlotChanged { add { } remove { } }

            public int TakeDamage(int amount)
            {
                int before = CurrentHp;
                CurrentHp = Math.Max(0, CurrentHp - Math.Max(0, amount));
                return before - CurrentHp;
            }

            public int Heal(int amount)
            {
                HealCalls++;
                if (amount <= 0)
                {
                    return 0;
                }

                int before = CurrentHp;
                CurrentHp = Math.Min(MaxHp, CurrentHp + amount);
                return CurrentHp - before;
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
                CurrentHp = Math.Max(0, Math.Min(MaxHp, CurrentHp));
            }

            public void SetSlotIndex(int slotIndex)
            {
                SlotIndex = slotIndex;
            }

            public void LockSlot()
            {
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

        private sealed class AlwaysZeroDamageCalculator : IDamageCalculator
        {
            public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
            {
                return 0;
            }
        }

        // ==================================================================
        // A. Buff 池与可读元数据
        // ==================================================================

        [Test]
        public void Catalog_DefaultPool_HasAtLeast12UniqueReadableBuffs_CoveringFourCategories()
        {
            IReadOnlyList<BuffDefinition> pool = BuffCatalog.CreateDefaultPool();

            Assert.GreaterOrEqual(pool.Count, 12, "T08 要求 Buff 池至少 12 个可独立抽取的永久 Buff。");
            Assert.AreEqual(
                pool.Count,
                pool.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count(),
                "BuffId 必须互不重复。");

            var categories = new HashSet<BuffCategory>();
            var effectTypes = new HashSet<BuffEffectType>();
            foreach (BuffDefinition buff in pool)
            {
                Assert.IsNotNull(buff);
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.BuffId));
                Assert.AreEqual(buff.BuffId, buff.Id, "T08 别名 Id 应与 BuffId 一致。");
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.DisplayName), "Buff 缺少可读名称: " + buff.BuffId);
                Assert.IsTrue(Enum.IsDefined(typeof(BuffCategory), buff.Category));
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.ScopeText), "Buff 缺少生效范围 ScopeText: " + buff.BuffId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.Description), "Buff 缺少描述: " + buff.BuffId);
                Assert.Greater(buff.MaxStacks, 0, "默认池 Buff 应显式约定 MaxStacks: " + buff.BuffId);
                Assert.IsNotNull(buff.TriggerTag);
                categories.Add(buff.Category);
                effectTypes.Add(buff.EffectType);
            }

            Assert.AreEqual(4, categories.Count, "应对齐基础数值/站位协同/条件节奏/破防战意 4 大流派。");

            foreach (BuffEffectType legacy in new[]
            {
                BuffEffectType.GlobalSpeedPercent,
                BuffEffectType.GlobalAttackFlat,
                BuffEffectType.GlobalDefenseFlat,
                BuffEffectType.GlobalMaxHpPercent,
                BuffEffectType.AdjacentDefenseFlat
            })
            {
                Assert.IsTrue(effectTypes.Contains(legacy), "必须保留 T06 既有效果类型: " + legacy);
            }

            foreach (BuffEffectType t08 in new[]
            {
                BuffEffectType.GlobalAttackPercent,
                BuffEffectType.GlobalMaxHpFlat,
                BuffEffectType.GlobalSpeedFlat,
                BuffEffectType.FrontRowDefenseFlat,
                BuffEffectType.MidRowAttackFlat,
                BuffEffectType.MidRowSpeedFlat,
                BuffEffectType.BackRowAttackFlat,
                BuffEffectType.FirstMoverStrikeBonus,
                BuffEffectType.LowHpGuardReduction,
                BuffEffectType.LowHpCounterAttackBonus,
                BuffEffectType.RoundStartRegenFlat,
                BuffEffectType.ArmorPierceFlat,
                BuffEffectType.BattleFervorPerHit
            })
            {
                Assert.IsTrue(effectTypes.Contains(t08), "扩充池应覆盖 T08 效果类型: " + t08);
            }

            var byId = pool.ToDictionary(b => b.BuffId, StringComparer.Ordinal);
            Assert.AreEqual("前排 1/2/3", byId["buff_front_bastion"].ScopeText);
            Assert.AreEqual(BuffCategory.FormationSynergy, byId["buff_front_bastion"].Category);
            Assert.AreEqual("中排 4/5/6", byId["buff_mid_support"].ScopeText);
            Assert.AreEqual("中排 4/5/6", byId["buff_mid_tactics"].ScopeText);
            Assert.AreEqual("后排 7/8/9", byId["buff_back_volley"].ScopeText);
            Assert.AreEqual(BuffCategory.ConditionalRhythm, byId["buff_round_regen"].Category);
            Assert.AreEqual(BuffCategory.ArmorBreakFervor, byId["buff_battle_fervor"].Category);
            Assert.Greater(byId["buff_battle_fervor"].ParameterCap, 0, "战意叠层必须显式约定单场上限参数。");

            Assert.IsTrue(pool is IList<BuffDefinition> readOnlyView && readOnlyView.IsReadOnly, "默认池应只读。");
            Assert.AreEqual("基础数值", BuffCatalog.FormatCategoryName(BuffCategory.BaseStat));
            Assert.AreEqual("站位协同", BuffCatalog.FormatCategoryName(BuffCategory.FormationSynergy));
            Assert.AreEqual("条件节奏", BuffCatalog.FormatCategoryName(BuffCategory.ConditionalRhythm));
            Assert.AreEqual("破防战意", BuffCatalog.FormatCategoryName(BuffCategory.ArmorBreakFervor));
            Assert.AreEqual("99", BuffCatalog.FormatCategoryName((BuffCategory)99));
        }

        [Test]
        public void BuffDefinition_T08Metadata_Validation_AndLegacyInference()
        {
            Assert.Throws<ArgumentNullException>(
                () => new BuffDefinition(null, "n", BuffEffectType.GlobalAttackFlat, 1));
            Assert.Throws<ArgumentException>(
                () => new BuffDefinition("   ", "n", BuffEffectType.GlobalAttackFlat, 1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("nan", "n", BuffEffectType.GlobalAttackFlat, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("inf", "n", BuffEffectType.GlobalAttackFlat, double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("negcap", "n", BuffEffectType.GlobalAttackFlat, 1, "", BuffCategory.BaseStat, "全队", -1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BuffDefinition("negparam", "n", BuffEffectType.BattleFervorPerHit, 1, "", BuffCategory.ArmorBreakFervor, "全队", 2, "", -1));

            // T06 旧构造函数向后兼容：自动推断分类/范围/触发标签，MaxStacks=0 表示无上限。
            BuffDefinition legacyFront = new BuffDefinition("legacy-front", "旧前排", BuffEffectType.FrontRowDefenseFlat, 6);
            Assert.AreEqual(BuffCategory.FormationSynergy, legacyFront.Category);
            Assert.AreEqual("前排 1/2/3", legacyFront.ScopeText);
            Assert.AreEqual("前排壁垒", legacyFront.TriggerTag);
            Assert.AreEqual(0, legacyFront.MaxStacks);
            Assert.AreEqual(0, legacyFront.ParameterCap);
            Assert.AreEqual("", legacyFront.Description);

            BuffDefinition legacyFervor = new BuffDefinition("legacy-fervor", "旧战意", BuffEffectType.BattleFervorPerHit, 2);
            Assert.AreEqual(BuffCategory.ArmorBreakFervor, legacyFervor.Category);
            Assert.AreEqual("战意叠层", legacyFervor.TriggerTag);
            Assert.AreEqual(5, legacyFervor.ParameterCap, "旧构造战意应默认单场上限 5。");

            BuffDefinition legacyRegen = new BuffDefinition("legacy-regen", "旧续航", BuffEffectType.RoundStartRegenFlat, 8);
            Assert.AreEqual(BuffCategory.ConditionalRhythm, legacyRegen.Category);
            Assert.AreEqual("回合续航", legacyRegen.TriggerTag);
            Assert.AreEqual("全队", legacyRegen.ScopeText);

            BuffDefinition legacyBase = new BuffDefinition("legacy-atk", "旧攻击", BuffEffectType.GlobalAttackFlat, 3);
            Assert.AreEqual(BuffCategory.BaseStat, legacyBase.Category);
            Assert.AreEqual("全队", legacyBase.ScopeText);
            Assert.AreEqual("", legacyBase.TriggerTag);

            BuffDefinition blankScope = new BuffDefinition(
                "blank-scope", null, BuffEffectType.GlobalAttackFlat, 1, null, BuffCategory.BaseStat, "  ", 2, null, 0);
            Assert.AreEqual("", blankScope.DisplayName);
            Assert.AreEqual("", blankScope.Description);
            Assert.AreEqual("全队", blankScope.ScopeText, "空白 ScopeText 应回落推断默认范围。");
            Assert.AreEqual("", blankScope.TriggerTag);

            // BuffStackSummary 校验
            Assert.Throws<ArgumentNullException>(() => new BuffStackSummary(null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffStackSummary(legacyBase, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffStackSummary(legacyBase, -2));
            BuffStackSummary summary = new BuffStackSummary(legacyBase, 3);
            Assert.AreSame(legacyBase, summary.Definition);
            Assert.AreEqual(3, summary.Stacks);

            // StatBonus 新旧构造函数字段映射
            StatBonus legacyBonus = new StatBonus(1, 2, 0.3, 0.4);
            Assert.AreEqual(1, legacyBonus.AttackFlat);
            Assert.AreEqual(2, legacyBonus.DefenseFlat);
            Assert.AreEqual(0.3, legacyBonus.SpeedPercent, 1e-9);
            Assert.AreEqual(0.4, legacyBonus.MaxHpPercent, 1e-9);
            Assert.AreEqual(0, legacyBonus.AttackPercent, 1e-9);
            Assert.AreEqual(0, legacyBonus.MaxHpFlat);
            Assert.AreEqual(0, legacyBonus.SpeedFlat);
            Assert.AreEqual(0, legacyBonus.DamageReductionFlat);
            Assert.AreEqual(0, legacyBonus.ArmorPierceFlat);

            StatBonus fullBonus = new StatBonus(1, 2, 0.3, 0.4, 0.5, 6, 7, 8, 9);
            Assert.AreEqual(0.5, fullBonus.AttackPercent, 1e-9);
            Assert.AreEqual(6, fullBonus.MaxHpFlat);
            Assert.AreEqual(7, fullBonus.SpeedFlat);
            Assert.AreEqual(8, fullBonus.DamageReductionFlat);
            Assert.AreEqual(9, fullBonus.ArmorPierceFlat);
        }

        // ==================================================================
        // G1：3 选 1 去重与固定种子确定性
        // ==================================================================

        [Test]
        public void G1_RollChoices_ReturnsThreeDistinctIds_AndSameSeedIsDeterministic()
        {
            BuffSystem first = CreateCatalogSystem(seed: 20261223);
            BuffSystem second = CreateCatalogSystem(seed: 20261223);
            BuffSystem other = CreateCatalogSystem(seed: 20261224);

            var firstSequence = new List<string>();
            var secondSequence = new List<string>();
            var otherSequence = new List<string>();

            for (int roll = 0; roll < 80; roll++)
            {
                IReadOnlyList<BuffDefinition> a = first.RollChoices();
                IReadOnlyList<BuffDefinition> b = second.RollChoices(3);
                IReadOnlyList<BuffDefinition> c = other.RollChoices(3);

                Assert.AreEqual(3, a.Count, "默认应返回 3 个候选。");
                Assert.AreEqual(3, b.Count);
                Assert.AreEqual(3, c.Count);

                string[] aIds = a.Select(x => x.BuffId).ToArray();
                string[] bIds = b.Select(x => x.BuffId).ToArray();
                string[] cIds = c.Select(x => x.BuffId).ToArray();

                Assert.AreEqual(3, aIds.Distinct(StringComparer.Ordinal).Count(), "同一轮 3 个候选 Buff ID 不得重复: " + string.Join(",", aIds));
                Assert.AreEqual(3, bIds.Distinct(StringComparer.Ordinal).Count());
                Assert.AreEqual(3, cIds.Distinct(StringComparer.Ordinal).Count());
                CollectionAssert.AreEqual(aIds, bIds, "相同固定种子必须得到完全一致的候选序列。");
                Assert.IsTrue(aIds.All(id => first.Pool.Any(p => StringComparer.Ordinal.Equals(p.BuffId, id))), "候选必须来自 Buff 池。");

                firstSequence.Add(string.Join(",", aIds));
                secondSequence.Add(string.Join(",", bIds));
                otherSequence.Add(string.Join(",", cIds));
            }

            CollectionAssert.AreEqual(firstSequence, secondSequence, "固定种子多次重放候选序列必须完全一致。");
            CollectionAssert.AreNotEqual(firstSequence, otherSequence, "不同种子应产生不同的候选序列（防随机源被硬编码）。");
        }

        [Test]
        public void G1_RollChoices_Boundaries_AndSnapshotImmutability()
        {
            BuffSystem system = CreateCatalogSystem(seed: 77);
            int poolCount = system.Pool.Count;

            IReadOnlyList<BuffDefinition> snapshot = system.RollChoices(3);
            Assert.IsTrue(snapshot is IList<BuffDefinition> list && list.IsReadOnly, "候选应为只读快照。");
            string[] snapshotIds = snapshot.Select(b => b.BuffId).ToArray();

            IReadOnlyList<BuffDefinition> next = system.RollChoices(3);
            CollectionAssert.AreEqual(snapshotIds, snapshot.Select(b => b.BuffId).ToArray(), "重新抽取不得修改旧候选快照。");
            Assert.AreNotEqual(snapshot, next, "每次 RollChoices 应返回新的快照实例。");

            Assert.AreEqual(0, system.RollChoices(0).Count, "count=0 应返回空列表并清空 CurrentChoices。");
            Assert.AreEqual(0, system.CurrentChoices.Count);
            Assert.Throws<ArgumentOutOfRangeException>(() => system.RollChoices(-1));

            IReadOnlyList<BuffDefinition> all = system.RollChoices(poolCount + 10);
            Assert.AreEqual(poolCount, all.Count, "候选数大于池大小时应安全返回全部可用候选。");
            Assert.AreEqual(poolCount, all.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());

            BuffSystem fresh = CreateCatalogSystem(seed: 78);
            Assert.AreEqual(0, fresh.CurrentChoices.Count, "初始 CurrentChoices 应为空。");
            Assert.AreEqual(0, fresh.ActiveBuffs.Count);
        }

        // ==================================================================
        // G2：MaxStacks 剔除与 ApplyChoice 契约
        // ==================================================================

        [Test]
        public void G2_RollChoices_ExcludesMaxStackedBuffs_AndHandlesFewerThanThreeCandidates()
        {
            BuffSystem system = new BuffSystem(CreateStackCappedPool(), new SeededRandomSource(321));

            IReadOnlyList<BuffDefinition> all = system.RollChoices(10);
            Assert.AreEqual(4, all.Count);
            Assert.AreEqual(4, all.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());

            // cap-1 叠满 1 层后应自动剔除
            Assert.IsTrue(system.ApplyChoice("cap-1"));
            Assert.AreEqual(1, system.GetStackCount("cap-1"));
            Assert.IsTrue(system.IsMaxStacked("cap-1"));
            Assert.AreEqual(0, system.CurrentChoices.Count, "ApplyChoice 成功后必须清空 CurrentChoices。");
            Assert.IsFalse(system.ApplyChoice("cap-1"), "同轮重复领取或候选为空应返回 false。");

            IReadOnlyList<BuffDefinition> afterCap1 = system.RollChoices(4);
            Assert.AreEqual(3, afterCap1.Count);
            Assert.IsFalse(afterCap1.Any(b => b.BuffId == "cap-1"), "已达 MaxStacks 的 Buff 不得再进入候选。");
            Assert.IsFalse(system.ApplyChoice("cap-1"), "已叠满的 Buff 不能再被领取。");
            Assert.AreEqual(1, system.GetStackCount("cap-1"));

            // cap-2 叠满 2 层
            for (int i = 1; i <= 2; i++)
            {
                system.RollChoices(4);
                Assert.IsTrue(system.ApplyChoice("cap-2"));
                Assert.AreEqual(i, system.GetStackCount("cap-2"));
                Assert.AreEqual(i == 2, system.IsMaxStacked("cap-2"));
            }

            Assert.IsFalse(system.ApplyChoice("cap-2"));
            Assert.AreEqual(2, system.GetStackCount("cap-2"), "超上限领取不得增加层数。");

            // cap-3 叠满 3 层
            for (int i = 1; i <= 3; i++)
            {
                system.RollChoices(4);
                Assert.IsTrue(system.ApplyChoice("cap-3"));
                Assert.AreEqual(i, system.GetStackCount("cap-3"));
            }

            Assert.IsTrue(system.IsMaxStacked("cap-3"));
            IReadOnlyList<BuffDefinition> onlyUncapped = system.RollChoices(3);
            Assert.AreEqual(1, onlyUncapped.Count, "候选不足 3 个时应安全返回实际剩余数量。");
            Assert.AreEqual("uncapped", onlyUncapped[0].BuffId);

            // 无上限 Buff 可重复领取
            for (int i = 1; i <= 6; i++)
            {
                system.RollChoices(3);
                Assert.IsTrue(system.ApplyChoice("uncapped"));
                Assert.AreEqual(i, system.GetStackCount("uncapped"));
                Assert.IsFalse(system.IsMaxStacked("uncapped"));
            }

            Assert.IsFalse(system.IsMaxStacked("not-exists"));
            Assert.AreEqual(0, system.GetStackCount("not-exists"));
            Assert.AreEqual(0, system.GetStackCount(string.Empty));
            Assert.AreEqual(0, system.GetStackCount(null));
            Assert.IsFalse(system.IsMaxStacked(null));

            // 候选为空时
            Assert.AreEqual(0, system.RollChoices(0).Count);
            Assert.IsFalse(system.ApplyChoice("uncapped"));

            // 所有 Buff 都叠满时返回空且不抛异常
            BuffSystem exhausted = new BuffSystem(
                new List<BuffDefinition> { new BuffDefinition("only", "唯一", BuffEffectType.GlobalAttackFlat, 1, "", BuffCategory.BaseStat, "全队", 1, "") },
                new SeededRandomSource(1));
            exhausted.RollChoices(3);
            Assert.IsTrue(exhausted.ApplyChoice("only"));
            Assert.IsTrue(exhausted.IsMaxStacked("only"));
            IReadOnlyList<BuffDefinition> none = exhausted.RollChoices(3);
            Assert.IsNotNull(none);
            Assert.AreEqual(0, none.Count, "全部叠满时应返回空候选，不得死循环或抛异常。");
            Assert.AreEqual(1, exhausted.ActiveBuffs.Count);
        }

        [Test]
        public void BuffSystem_ApplyChoice_RejectsInvalidOrUnlistedIds_AndConstructorValidatesPool()
        {
            Assert.Throws<ArgumentNullException>(() => new BuffSystem(null));
            Assert.Throws<ArgumentException>(() => new BuffSystem(new List<BuffDefinition> { null }));
            Assert.Throws<ArgumentException>(() => new BuffSystem(new List<BuffDefinition>
            {
                new BuffDefinition("dup", "甲", BuffEffectType.GlobalAttackFlat, 1),
                new BuffDefinition("dup", "乙", BuffEffectType.GlobalDefenseFlat, 2)
            }));

            var source = new List<BuffDefinition>
            {
                new BuffDefinition("a", "甲", BuffEffectType.GlobalAttackFlat, 1, "", BuffCategory.BaseStat, "全队", 2, ""),
                new BuffDefinition("b", "乙", BuffEffectType.GlobalDefenseFlat, 2, "", BuffCategory.BaseStat, "全队", 2, "")
            };
            BuffSystem system = new BuffSystem(source, new SeededRandomSource(5));
            source.Add(new BuffDefinition("c", "丙", BuffEffectType.GlobalAttackFlat, 3));
            Assert.AreEqual(2, system.Pool.Count, "外部修改入参池不得影响内部防御性拷贝。");
            Assert.IsTrue(system.Pool is IList<BuffDefinition> readOnly && readOnly.IsReadOnly);

            Assert.IsFalse(system.ApplyChoice("a"), "当前无候选时不得领取。");
            Assert.IsFalse(system.ApplyChoice(null));
            Assert.IsFalse(system.ApplyChoice("  "));

            system.RollChoices(2);
            Assert.IsFalse(system.ApplyChoice("not-in-choices"), "只能领取 CurrentChoices 中的 Buff。");
            Assert.IsFalse(system.ApplyChoice("c"), "池外 Buff 不可领取。");
            Assert.AreEqual(0, system.ActiveBuffs.Count);

            Assert.IsTrue(system.ApplyChoice("a"));
            Assert.AreEqual(1, system.ActiveBuffs.Count);
            Assert.IsFalse(system.ApplyChoice("b"), "ApplyChoice 成功后候选已清空，不得继续领取。");
            Assert.AreEqual(1, system.ActiveBuffs.Count);
        }

        [Test]
        public void BuffSystem_ActiveSummaries_AggregateStacksInFirstAcquisitionOrder()
        {
            BuffSystem system = new BuffSystem(CreateStackCappedPool(), new SeededRandomSource(6));

            Assert.AreEqual(0, system.GetActiveBuffSummaries().Count);

            system.RollChoices(4);
            Assert.IsTrue(system.ApplyChoice("cap-2"));
            Assert.IsTrue(system.ActiveBuffs[0].BuffId == "cap-2");
            Assert.AreEqual(1, system.ActiveBuffs.Count);

            system.RollChoices(4);
            Assert.IsTrue(system.ApplyChoice("cap-2"));
            system.RollChoices(4);
            Assert.IsTrue(system.ApplyChoice("uncapped"));

            IReadOnlyList<BuffStackSummary> summaries = system.GetActiveBuffSummaries();
            Assert.AreEqual(2, summaries.Count, "按首次获得顺序聚合: cap-2 后是 uncapped。");
            Assert.AreEqual("cap-2", summaries[0].Definition.BuffId);
            Assert.AreEqual(2, summaries[0].Stacks);
            Assert.AreEqual("uncapped", summaries[1].Definition.BuffId);
            Assert.AreEqual(1, summaries[1].Stacks);
            Assert.AreEqual(3, system.ActiveBuffs.Count, "ActiveBuffs 保留每次获得的完整记录。");
            Assert.IsTrue(system.ActiveBuffs is IList<BuffDefinition> view && view.IsReadOnly);
            Assert.IsTrue(summaries is IList<BuffStackSummary> summaryView && summaryView.IsReadOnly);

            IReadOnlyList<BuffDefinition> dcBefore = system.RollChoices(3);
            Assert.IsNotNull(dcBefore);
            IReadOnlyList<BuffDefinition> dcAfter = system.RollChoices(3);
            Assert.AreEqual(dcAfter.Count, system.CurrentChoices.Count);
        }

        // ==================================================================
        // G3：列主序站位协同动态重算
        // ==================================================================

        [Test]
        public void G3_FrontRowBastion_AndOtherRowBuffs_RecomputeByNewSlot_AfterRedeploy()
        {
            GameConfig config = CreateConfig();
            GridFormation formation = new GridFormation(config);
            BuffSystem system = CreateCatalogSystem(seed: 31);

            GrantBuff(system, "buff_front_bastion");
            GrantBuff(system, "buff_mid_support");
            GrantBuff(system, "buff_mid_tactics");
            GrantBuff(system, "buff_back_volley");
            Assert.AreEqual(4, system.ActiveBuffs.Count);

            Assert.IsTrue(formation.TryDeploy("alpha", 1), "alpha 初始应可部署在 1 号位。");
            Assert.IsTrue(formation.TryDeploy("beta", 5), "beta 初始应可部署在 5 号位。");
            formation.LockFormation();
            IReadOnlyDictionary<int, string> before = formation.GetDeployedSnapshot();

            // 重摆前：槽位 1 前排享受前排壁垒 +8 DEF；槽位 5 中排享受中排策应 +8 ATK 与中排调度 +4 SPD。
            StatBonus alphaAtFrontBefore = system.ComputeUnitBonus(1, before);
            Assert.AreEqual(8, alphaAtFrontBefore.DefenseFlat, "槽位 1 为前排，应享受前排壁垒。");
            Assert.AreEqual(0, alphaAtFrontBefore.AttackFlat);
            Assert.AreEqual(0, alphaAtFrontBefore.SpeedFlat);

            StatBonus betaAtMidBefore = system.ComputeUnitBonus(5, before);
            Assert.AreEqual(8, betaAtMidBefore.AttackFlat, "槽位 5 为中排，应享受中排策应。");
            Assert.AreEqual(4, betaAtMidBefore.SpeedFlat, "槽位 5 为中排，应享受中排调度。");
            Assert.AreEqual(0, betaAtMidBefore.DefenseFlat, "槽位 5 不在前排，不应享受前排壁垒。");

            // 关间解锁重摆：alpha 1 → 7（前排→后排），新单位 gamma 移入 1 号位。
            formation.UnlockFormation();
            Assert.IsTrue(formation.TryRemove(1));
            Assert.IsTrue(formation.TryDeploy("alpha", 7));
            Assert.IsTrue(formation.TryDeploy("gamma", 1));
            formation.LockFormation();
            IReadOnlyDictionary<int, string> after = formation.GetDeployedSnapshot();

            StatBonus alphaAtBackAfter = system.ComputeUnitBonus(7, after);
            Assert.AreEqual(0, alphaAtBackAfter.DefenseFlat, "alpha 移到后排后不得残留前排壁垒加成。");
            Assert.AreEqual(13, alphaAtBackAfter.AttackFlat, "alpha 移到后排应获得后排齐射 +13 ATK。");
            Assert.AreEqual(0, alphaAtBackAfter.SpeedFlat);

            StatBonus gammaAtFrontAfter = system.ComputeUnitBonus(1, after);
            Assert.AreEqual(8, gammaAtFrontAfter.DefenseFlat, "新移入 1 号位的 gamma 应获得前排壁垒。");
            Assert.AreEqual(0, gammaAtFrontAfter.AttackFlat);

            StatBonus betaAtMidAfter = system.ComputeUnitBonus(5, after);
            Assert.AreEqual(8, betaAtMidAfter.AttackFlat);
            Assert.AreEqual(4, betaAtMidAfter.SpeedFlat);
            Assert.AreEqual(0, betaAtMidAfter.DefenseFlat);

            // 按单位实时 Row/Col（列主序）查询悬停适用列表：列 0=前排、列 1=中排、列 2=后排。
            CharacterBase alphaUnit = CreateUnit("alpha", TeamSide.Player, 7, 100, 10, 5, 10);
            CharacterBase gammaUnit = CreateUnit("gamma", TeamSide.Player, 1, 100, 10, 5, 10);
            CharacterBase betaUnit = CreateUnit("beta", TeamSide.Player, 5, 100, 10, 5, 10);
            Assert.AreEqual(2, alphaUnit.Col);
            Assert.AreEqual(1, betaUnit.Col);
            Assert.AreEqual(0, gammaUnit.Col);

            StatBonus alphaViaUnit = system.ComputeUnitBonus(alphaUnit, after);
            Assert.AreEqual(alphaAtBackAfter.AttackFlat, alphaViaUnit.AttackFlat);
            Assert.AreEqual(alphaAtBackAfter.DefenseFlat, alphaViaUnit.DefenseFlat);

            string[] alphaApplicable = system.GetApplicableBuffSummariesForUnit(alphaUnit, after)
                .Select(s => s.Definition.BuffId).ToArray();
            CollectionAssert.AreEquivalent(new[] { "buff_back_volley" }, alphaApplicable, "后排单位仅适用后排齐射。");

            string[] gammaApplicable = system.GetApplicableBuffSummariesForUnit(gammaUnit, after)
                .Select(s => s.Definition.BuffId).ToArray();
            CollectionAssert.AreEquivalent(new[] { "buff_front_bastion" }, gammaApplicable, "前排单位仅适用前排壁垒。");

            string[] betaApplicable = system.GetApplicableBuffSummariesForUnit(betaUnit, after)
                .Select(s => s.Definition.BuffId).ToArray();
            CollectionAssert.AreEquivalent(new[] { "buff_mid_support", "buff_mid_tactics" }, betaApplicable, "中排单位适用两项中排 Buff。");

            CharacterBase enemyUnit = CreateUnit("enemy-x", TeamSide.Enemy, 1, 100, 10, 5, 10);
            Assert.AreEqual(0, system.GetApplicableBuffSummariesForUnit(enemyUnit, after).Count, "敌方单位不享受我方 Buff。");
            Assert.AreEqual(0, system.GetApplicableBuffSummariesForUnit(null, after).Count);
        }

        [Test]
        public void G3_ComputeUnitBonus_CoversAllNewEffectTypes_AndInvalidSlotFallsBackToGlobalOnly()
        {
            BuffSystem system = CreateCatalogSystem(seed: 32);
            foreach (BuffDefinition buff in system.Pool)
            {
                GrantBuff(system, buff.BuffId);
            }

            Assert.AreEqual(system.Pool.Count, system.ActiveBuffs.Count);

            Dictionary<int, string> snapshot = Snapshot(
                new KeyValuePair<int, string>(1, "a"),
                new KeyValuePair<int, string>(2, "b"),
                new KeyValuePair<int, string>(4, "c"),
                new KeyValuePair<int, string>(5, "d"),
                new KeyValuePair<int, string>(8, "e"));

            // 槽位 1：前排，相邻友军 2（槽位 2、4）。
            StatBonus front = system.ComputeUnitBonus(1, snapshot);
            Assert.AreEqual(6, front.AttackFlat, "仅全局 ATK+6，无中/后排加成。");
            Assert.AreEqual(4 + 6 + 8, front.DefenseFlat, "全局 DEF+4 + 相邻 2×3 + 前排壁垒 +8。");
            Assert.AreEqual(0.15, front.SpeedPercent, 1e-9);
            Assert.AreEqual(0.18, front.MaxHpPercent, 1e-9);
            Assert.AreEqual(0.16, front.AttackPercent, 1e-9);
            Assert.AreEqual(32, front.MaxHpFlat);
            Assert.AreEqual(4, front.SpeedFlat);
            Assert.AreEqual(0, front.DamageReductionFlat);
            Assert.AreEqual(4, front.ArmorPierceFlat);

            // 槽位 4：中排，相邻友军 2（槽位 1、5）。
            StatBonus mid = system.ComputeUnitBonus(4, snapshot);
            Assert.AreEqual(6 + 8, mid.AttackFlat, "全局 ATK+6 + 中排策应 +8。");
            Assert.AreEqual(4 + 6, mid.DefenseFlat, "全局 DEF+4 + 相邻 2×3，无前排壁垒。");
            Assert.AreEqual(4 + 4, mid.SpeedFlat, "全局 SPD+4 + 中排调度 +4。");

            // 槽位 7：后排，不在 snapshot 内但按槽位仍可计算；相邻友军 1（槽位 4）。
            Dictionary<int, string> backSnapshot = Snapshot(
                new KeyValuePair<int, string>(4, "c"),
                new KeyValuePair<int, string>(5, "d"),
                new KeyValuePair<int, string>(7, "f"));
            StatBonus back = system.ComputeUnitBonus(7, backSnapshot);
            Assert.AreEqual(6 + 13, back.AttackFlat, "全局 ATK+6 + 后排齐射 +13。");
            Assert.AreEqual(4 + 3, back.DefenseFlat, "全局 DEF+4 + 相邻 1×3。");
            Assert.AreEqual(4, back.SpeedFlat);

            // 非法槽位：仅全局部分生效，且 AdjacentDefense / 后排 / 前排均不生效。
            StatBonus invalid = system.ComputeUnitBonus(0, snapshot);
            Assert.AreEqual(6, invalid.AttackFlat);
            Assert.AreEqual(4, invalid.DefenseFlat);
            Assert.AreEqual(4, invalid.SpeedFlat);
            Assert.AreEqual(4, invalid.ArmorPierceFlat);

            // 非方阵 rows：列主序 Col=(slot-1)/rows。rows=2 时槽位 3 属中排（Col=1），槽位 5 属后排（Col=2）。
            StatBonus nonSquareMid = system.ComputeUnitBonus(3, null, 2);
            Assert.AreEqual(6 + 8, nonSquareMid.AttackFlat, "rows=2 时槽位 3 应按 Col=1 判为中排。");
            Assert.AreEqual(0, nonSquareMid.DamageReductionFlat);
            StatBonus nonSquareBack = system.ComputeUnitBonus(5, null, 2);
            Assert.AreEqual(6 + 13, nonSquareBack.AttackFlat, "rows=2 时槽位 5 应按 Col=2 判为后排。");

            CharacterBase unitAt4 = CreateUnit("unit-4", TeamSide.Player, 4, 100, 10, 5, 10);
            StatBonus viaUnit = system.ComputeUnitBonus(unitAt4, snapshot);
            Assert.AreEqual(mid.AttackFlat, viaUnit.AttackFlat);
            Assert.AreEqual(mid.DefenseFlat, viaUnit.DefenseFlat);
            Assert.AreEqual(mid.SpeedFlat, viaUnit.SpeedFlat);

            Assert.Throws<ArgumentNullException>(() => system.ComputeUnitBonus((ICharacterBase)null, snapshot));
            Assert.Throws<ArgumentOutOfRangeException>(() => system.ComputeUnitBonus(1, snapshot, cols: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => system.ComputeUnitBonus(unitAt4, snapshot, rows: 0));
        }

        [Test]
        public void FrontRowDamageReduction_StatBonusAndRuntime_ApplyOnlyToPlayerFrontRow()
        {
            var pool = new List<BuffDefinition>
            {
                new BuffDefinition(
                    "custom-front-reduction",
                    "前排减伤",
                    BuffEffectType.FrontRowDamageReductionFlat,
                    4,
                    "前排减伤 4",
                    BuffCategory.FormationSynergy,
                    "前排 1/2/3",
                    1,
                    "前排壁垒")
            };
            BuffSystem system = new BuffSystem(pool, new SeededRandomSource(33));
            system.RollChoices(1);
            Assert.IsTrue(system.ApplyChoice("custom-front-reduction"));

            Assert.AreEqual(4, system.ComputeUnitBonus(1, null).DamageReductionFlat);
            Assert.AreEqual(0, system.ComputeUnitBonus(4, null).DamageReductionFlat);
            Assert.AreEqual(0, system.ComputeUnitBonus(7, null).DamageReductionFlat);

            var runtime = new BattleBuffRuntime(system);
            CharacterBase frontDefender = CreateUnit("front-def", TeamSide.Player, 1, 100, 10, 0, 10);
            CharacterBase midDefender = CreateUnit("mid-def", TeamSide.Player, 4, 100, 10, 0, 10);
            CharacterBase enemyAttacker = CreateUnit("enemy-atk", TeamSide.Enemy, 1, 100, 20, 0, 10);

            var frontTags = new List<string>();
            int frontDamage = runtime.ModifyDamage(enemyAttacker, frontDefender, 10, 1, TeamSide.Player, frontTags);
            Assert.AreEqual(6, frontDamage, "前排我方受击应减免 4 点。");
            CollectionAssert.Contains(frontTags, "前排壁垒");

            var midTags = new List<string>();
            int midDamage = runtime.ModifyDamage(enemyAttacker, midDefender, 10, 1, TeamSide.Player, midTags);
            Assert.AreEqual(10, midDamage, "中排我方不受前排减伤影响。");
            CollectionAssert.IsEmpty(midTags);
        }

        // ==================================================================
        // G4：0 伤语义与可读事件
        // ==================================================================

        [TestCase(10, 20, 0)]
        [TestCase(10, 10, 0)]
        [TestCase(13, 10, 3)]
        [TestCase(0, 0, 0)]
        [TestCase(5, 20, 0)]
        [TestCase(100, 0, 100)]
        [TestCase(1, 2, 0)]
        public void G4_DefaultDamageCalculator_AllowsZero_AndNeverNegative(int attack, int defense, int expected)
        {
            DefaultDamageCalculator calculator = new DefaultDamageCalculator();
            ICharacterBase attacker = CreateUnit("atk", TeamSide.Player, 1, 100, attack, 0, 10);
            ICharacterBase defender = CreateUnit("def", TeamSide.Enemy, 1, 100, 1, defense, 1);

            Assert.AreEqual(expected, calculator.CalculateDamage(attacker, defender));
        }

        [Test]
        public void G4_ZeroDamageBattle_MarksZeroDamageEvents_DoesNotChangeHpOrHeal_AndEndsAtMaxRounds()
        {
            GameConfig config = CreateConfig(maxRounds: 3);
            BattlePipeline pipeline = new BattlePipeline(config);

            CharacterBase player = CreateUnit("P1", TeamSide.Player, 1, 100, 5, 10, 20);
            CharacterBase enemy = CreateUnit("E1", TeamSide.Enemy, 1, 100, 5, 10, 10);

            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { enemy });
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.MaxRoundsReached, result.Outcome, "全 0 伤互殴应由 MaxRounds 兜底终止。");
            Assert.AreEqual(3, result.TotalRounds);
            Assert.AreEqual(TeamSide.Player, result.FirstMover);
            Assert.AreEqual(100, player.CurrentHp, "0 伤不得扣血或回血。");
            Assert.AreEqual(100, enemy.CurrentHp);
            Assert.AreEqual(3, pipeline.PlayerTurnCount);
            Assert.AreEqual(3, pipeline.EnemyTurnCount);

            Assert.AreEqual(6, result.ActionLog.Count, "3 回合 × 双方各 1 次攻击 = 6 条战报。");
            for (int i = 0; i < result.ActionLog.Count; i++)
            {
                BattleActionRecord record = result.ActionLog[i];
                Assert.AreEqual(CombatEventKind.ZeroDamage, record.EventKind, "实际 0 伤必须标记 ZeroDamage。");
                Assert.AreEqual(0, record.RawDamage);
                Assert.AreEqual(0, record.ActualDamage);
                Assert.AreEqual(100, record.TargetRemainingHp);
                Assert.AreEqual(100, record.TargetMaxHp);
                Assert.IsFalse(record.TargetDefeated);
                Assert.GreaterOrEqual(record.RoundIndex, 1);
                Assert.GreaterOrEqual(record.TurnSequenceInRound, 1);
                Assert.AreEqual(TeamSide.Player, record.FirstMover);
                Assert.GreaterOrEqual(record.ActorSlot, 1);
                Assert.LessOrEqual(record.ActorSlot, 9);
                Assert.GreaterOrEqual(record.TargetSlot, 1);
                Assert.LessOrEqual(record.TargetSlot, 9);
                Assert.IsNotNull(record.TriggerTags);
                Assert.AreEqual(0, record.TriggerTags.Count);
            }

            Assert.AreEqual(6, result.CombatEvents.Count, "每次命中都应产生一条完整可读事件。");
            for (int i = 0; i < result.CombatEvents.Count; i++)
            {
                BattleCombatEvent ev = result.CombatEvents[i];
                Assert.AreEqual(CombatEventKind.ZeroDamage, ev.EventKind);
                Assert.AreEqual(0, ev.RawAmount);
                Assert.AreEqual(0, ev.FinalAmount);
                Assert.AreEqual(100, ev.RemainingHp);
                Assert.AreEqual(100, ev.MaxHp);
                Assert.GreaterOrEqual(ev.RoundIndex, 1);
                Assert.LessOrEqual(ev.RoundIndex, 3);
                Assert.AreEqual(TeamSide.Player, ev.FirstMover);
                Assert.IsNotNull(ev.TriggerTags);
                Assert.AreEqual(0, ev.TriggerTags.Count);
                Assert.IsTrue(ev.TriggerTags is IList<string> tags && tags.IsReadOnly);
            }

            Assert.AreEqual(1, result.CombatEvents[0].RoundIndex);
            Assert.AreEqual(1, result.CombatEvents[1].RoundIndex);
            Assert.AreEqual(2, result.CombatEvents[2].RoundIndex);
            Assert.AreEqual(3, result.CombatEvents[5].RoundIndex);
            Assert.AreEqual(TeamSide.Player, result.CombatEvents[0].AttackerSide);
            Assert.AreEqual(TeamSide.Enemy, result.CombatEvents[1].AttackerSide);
        }

        [Test]
        public void G4_InsufficientArmorPierce_StillZeroDamage_WithRuntimeHookAttached()
        {
            GameConfig config = CreateConfig(maxRounds: 1);
            BuffSystem system = CreateCatalogSystem(seed: 9);
            GrantBuff(system, "buff_armor_pierce");
            var runtime = new BattleBuffRuntime(system);

            CharacterBase player = CreateUnit("P1", TeamSide.Player, 1, 100, 10, 0, 30);
            CharacterBase enemy = CreateUnit("E1", TeamSide.Enemy, 1, 500, 10, 100, 1);

            BattlePipeline pipeline = new BattlePipeline(config, new RowPriorityTargetSelector(config), new DefaultDamageCalculator(), runtime);
            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { enemy });
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.MaxRoundsReached, result.Outcome);
            Assert.AreEqual(500, enemy.CurrentHp, "破甲 4 点不足以穿透 100 DEF，仍应为 0 伤害。");
            Assert.AreEqual(90, player.CurrentHp, "敌方 10 攻应正常造成 10 点伤害。");

            Assert.AreEqual(2, result.ActionLog.Count);
            BattleActionRecord zeroAction = result.ActionLog[0];
            Assert.AreEqual(CombatEventKind.ZeroDamage, zeroAction.EventKind);
            Assert.AreEqual(0, zeroAction.RawDamage);
            Assert.AreEqual(0, zeroAction.ActualDamage);
            Assert.AreEqual(500, zeroAction.TargetRemainingHp);
            Assert.AreEqual(0, zeroAction.TriggerTags.Count, "破甲未生效时不得写入触发标签。");

            BattleCombatEvent zeroEvent = result.CombatEvents[0];
            Assert.AreEqual(CombatEventKind.ZeroDamage, zeroEvent.EventKind);
            Assert.AreEqual(0, zeroEvent.FinalAmount);
            Assert.AreEqual(500, zeroEvent.RemainingHp);
            Assert.AreEqual(0, zeroEvent.OverloadStacks);

            BattleCombatEvent hitEvent = result.CombatEvents[1];
            Assert.AreEqual(CombatEventKind.Attack, hitEvent.EventKind);
            Assert.AreEqual(10, hitEvent.FinalAmount);
            Assert.AreEqual(90, hitEvent.RemainingHp);
            Assert.AreEqual(1, hitEvent.RoundIndex);
        }

        [Test]
        public void G4_ExternalZeroOverride_DoesNotTurnIntoBonusDamage()
        {
            // 模拟 Boss P2 相位偏移闪避：伤害计算器返回 0 叠加先手突袭 Buff 时，仍必须保持 0 伤。
            GameConfig config = CreateConfig(maxRounds: 1);
            BuffSystem system = CreateCatalogSystem(seed: 10);
            GrantBuff(system, "buff_first_strike");
            var runtime = new BattleBuffRuntime(system);

            CharacterBase player = CreateUnit("P1", TeamSide.Player, 1, 200, 50, 100, 30);
            CharacterBase enemy = CreateUnit("E1", TeamSide.Enemy, 1, 100, 1, 10, 1);

            BattlePipeline pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new AlwaysZeroDamageCalculator(),
                runtime);
            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { enemy });
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(100, enemy.CurrentHp, "外部清零（闪避）不得被先手突袭额外伤害转为命中。");
            for (int i = 0; i < result.CombatEvents.Count; i++)
            {
                BattleCombatEvent ev = result.CombatEvents[i];
                Assert.AreEqual(CombatEventKind.ZeroDamage, ev.EventKind);
                Assert.AreEqual(0, ev.FinalAmount);
                Assert.AreEqual(0, ev.TriggerTags.Count, "闪避清零不应附带任何 Buff 触发标签。");
            }
        }

        [Test]
        public void CombatEvents_CopyTriggerTags_AndRecordExternalEventValidatesArguments()
        {
            var tags = new List<string> { "先手突袭", "", "  " };
            var ev = new BattleCombatEvent(
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                eventKind: CombatEventKind.Attack,
                attackerSide: TeamSide.Player,
                attackerId: "P1",
                attackerSlot: 1,
                targetSide: TeamSide.Enemy,
                targetId: "E1",
                targetSlot: 4,
                rawAmount: 12,
                finalAmount: 10,
                remainingHp: 40,
                maxHp: 50,
                triggerTags: tags,
                overloadStacks: 0,
                detailText: "P1 -> E1");
            tags.Add("外部追加");

            Assert.AreEqual(1, ev.TriggerTags.Count, "TriggerTags 应做防御性拷贝并过滤空白。");
            Assert.AreEqual("先手突袭", ev.TriggerTags[0]);
            Assert.IsTrue(ev.TriggerTags is IList<string> readOnly && readOnly.IsReadOnly);

            BattlePipeline pipeline = new BattlePipeline(CreateConfig(maxRounds: 2));
            Assert.Throws<ArgumentNullException>(() => pipeline.RecordExternalEvent(null));

            var received = new List<BattleCombatEvent>();
            pipeline.CombatEventRecorded += e => received.Add(e);
            pipeline.RecordExternalEvent(ev);
            Assert.AreEqual(1, pipeline.CombatEvents.Count);
            Assert.AreEqual(1, received.Count);
            Assert.AreSame(ev, pipeline.CombatEvents[0]);
        }

        // ==================================================================
        // G5：阵亡跳过顺位/条件 Buff/回合续航
        // ==================================================================

        [Test]
        public void G5_RoundStartRegen_HealsAliveOnly_SkipsDeadUnit_AndCapsAtMaxHp()
        {
            BuffSystem system = CreateCatalogSystem(seed: 41);
            GrantBuff(system, "buff_round_regen");
            GrantBuff(system, "buff_round_regen");
            var runtime = new BattleBuffRuntime(system);

            var wounded = new RegenProbeUnit("alive-wounded", TeamSide.Player, 1, 100, 60);
            var fullHp = new RegenProbeUnit("alive-full", TeamSide.Player, 5, 100, 100);
            var dead = new RegenProbeUnit("dead-unit", TeamSide.Player, 7, 100, 0);
            var nearFull = new RegenProbeUnit("alive-near-full", TeamSide.Player, 9, 100, 95);
            var players = new ICharacterBase[] { wounded, fullHp, dead, nearFull };
            var enemies = new ICharacterBase[] { new RegenProbeUnit("enemy-1", TeamSide.Enemy, 1, 100, 100) };

            var events = new List<BattleCombatEvent>();
            runtime.OnRoundStart(3, TeamSide.Enemy, players, enemies, e => events.Add(e));

            Assert.AreEqual(80, wounded.CurrentHp, "2 层回合续航应回复 20 点。");
            Assert.AreEqual(100, fullHp.CurrentHp);
            Assert.AreEqual(0, dead.CurrentHp, "阵亡单位严禁回血。");
            Assert.AreEqual(0, dead.HealCalls, "阵亡单位不应被调用 Heal。");
            Assert.AreEqual(100, nearFull.CurrentHp, "治疗不得超过 MaxHp。");

            Assert.AreEqual(2, events.Count, "仅实际回复 >0 的存活单位产生 Heal 事件（槽位 1 与 9）。");
            BattleCombatEvent first = events[0];
            Assert.AreEqual(CombatEventKind.Heal, first.EventKind);
            Assert.AreEqual(3, first.RoundIndex);
            Assert.AreEqual(0, first.TurnIndex);
            Assert.AreEqual(TeamSide.Enemy, first.FirstMover);
            Assert.AreEqual(TeamSide.Player, first.AttackerSide);
            Assert.AreEqual("alive-wounded", first.AttackerId);
            Assert.AreEqual(1, first.AttackerSlot);
            Assert.AreEqual(TeamSide.Player, first.TargetSide);
            Assert.AreEqual("alive-wounded", first.TargetId);
            Assert.AreEqual(1, first.TargetSlot);
            Assert.AreEqual(20, first.RawAmount);
            Assert.AreEqual(20, first.FinalAmount);
            Assert.AreEqual(80, first.RemainingHp);
            Assert.AreEqual(100, first.MaxHp);
            Assert.AreEqual(1, first.TriggerTags.Count);
            Assert.AreEqual("回合续航", first.TriggerTags[0]);
            Assert.AreEqual(0, first.OverloadStacks);

            BattleCombatEvent nearFullEvent = events[1];
            Assert.AreEqual(CombatEventKind.Heal, nearFullEvent.EventKind);
            Assert.AreEqual("alive-near-full", nearFullEvent.TargetId);
            Assert.AreEqual(9, nearFullEvent.TargetSlot);
            Assert.AreEqual(20, nearFullEvent.RawAmount);
            Assert.AreEqual(5, nearFullEvent.FinalAmount, "实际治疗应被 MaxHp 截断为 5。");
            Assert.AreEqual(100, nearFullEvent.RemainingHp);

            Assert.IsTrue(events.All(e => e.TargetId != "dead-unit"), "不得为阵亡单位生成治疗事件。");

            // 无回合续航 Buff 时无治疗、无事件
            BuffSystem noRegen = CreateCatalogSystem(seed: 42);
            var silentEvents = new List<BattleCombatEvent>();
            new BattleBuffRuntime(noRegen).OnRoundStart(1, TeamSide.Player, new ICharacterBase[] { wounded, dead }, enemies, e => silentEvents.Add(e));
            Assert.AreEqual(0, silentEvents.Count);
            Assert.AreEqual(0, dead.CurrentHp);
            Assert.AreEqual(80, wounded.CurrentHp);

            // 空列表不抛异常
            Assert.DoesNotThrow(() => runtime.OnRoundStart(1, TeamSide.Player, null, null, null));
            Assert.DoesNotThrow(() => runtime.OnRoundStart(1, TeamSide.Player, new ICharacterBase[0], enemies, e => silentEvents.Add(e)));
            Assert.Throws<ArgumentNullException>(() => new BattleBuffRuntime(null));
        }

        [Test]
        public void G5_DeadUnits_AreExcludedFromFirstMoverTurnOrderAndBuffSettlement()
        {
            GameConfig config = CreateConfig(maxRounds: 5);
            BuffSystem system = CreateCatalogSystem(seed: 43);
            GrantBuff(system, "buff_round_regen");
            var runtime = new BattleBuffRuntime(system);

            CharacterBase aliveA = CreateUnit("p-alive-a", TeamSide.Player, 1, 100, 20, 0, 1);
            Assert.AreEqual(30, aliveA.TakeDamage(30));
            CharacterBase dead = CreateUnit("p-dead", TeamSide.Player, 2, 100, 999, 0, 999);
            Assert.AreEqual(100, dead.TakeDamage(100));
            Assert.IsFalse(dead.IsAlive);
            CharacterBase aliveB = CreateUnit("p-alive-b", TeamSide.Player, 3, 100, 20, 0, 1);
            CharacterBase enemy = CreateUnit("e-1", TeamSide.Enemy, 1, 1000, 0, 0, 100);

            BattlePipeline pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new DefaultDamageCalculator(),
                runtime);
            pipeline.Initialize(new ICharacterBase[] { aliveA, dead, aliveB }, new ICharacterBase[] { enemy });

            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover, "先手 SPD 总和必须排除阵亡单位（其 999 SPD 不得计入）。");

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, pipeline.PlayerTurnCount, "回合续航应只给存活单位回血；阵亡单位不得行动。");
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
            Assert.AreEqual(0, dead.CurrentHp, "阵亡单位不得被回合续航复活/回血。");
            Assert.IsFalse(dead.IsAlive);
            Assert.AreEqual(80, aliveA.CurrentHp, "70 + 10 回合续航 = 80。");
            Assert.AreEqual(100, aliveB.CurrentHp);
            Assert.AreEqual(960, enemy.CurrentHp, "仅 2 名存活我方造成伤害；阵亡单位 999 攻若行动会打掉 999。");

            BattleCombatEvent[] healEvents = pipeline.CombatEvents.Where(e => e.EventKind == CombatEventKind.Heal).ToArray();
            Assert.AreEqual(1, healEvents.Length, "仅受伤的存活单位产生治疗事件。");
            Assert.AreEqual("p-alive-a", healEvents[0].TargetId);
            Assert.AreEqual("回合续航", healEvents[0].TriggerTags[0]);

            foreach (BattleCombatEvent ev in pipeline.CombatEvents)
            {
                Assert.AreNotEqual("p-dead", ev.AttackerId, "阵亡单位不得作为行动者出现在事件流中。");
                if (ev.EventKind == CombatEventKind.Heal)
                {
                    Assert.AreNotEqual("p-dead", ev.TargetId);
                }

                Assert.GreaterOrEqual(ev.RoundIndex, 1);
            }

            Assert.IsTrue(!pipeline.ActionLog.Any(r => r.ActorSlot == 2), "阵亡单位所在槽位 2 不应产生出手记录。");
        }

        [Test]
        public void BattleBuffRuntime_ConditionalBuffs_ArmorPierce_AndFervorCap_WorkAndEmitEvents()
        {
            BuffSystem system = CreateCatalogSystem(seed: 51);
            foreach (string id in new[]
            {
                "buff_first_strike",
                "buff_low_hp_guard",
                "buff_low_hp_counter",
                "buff_armor_pierce",
                "buff_battle_fervor"
            })
            {
                GrantBuff(system, id);
            }

            var runtime = new BattleBuffRuntime(system);
            Assert.AreEqual(0, runtime.GetUnitFervorStacks(null));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("   "));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("unknown"));

            CharacterBase lowHpAttacker = CreateUnit("low-atk", TeamSide.Player, 1, 100, 20, 0, 10);
            Assert.AreEqual(60, lowHpAttacker.TakeDamage(60));
            Assert.AreEqual(40, lowHpAttacker.CurrentHp);
            CharacterBase defenseEnemy = CreateUnit("enemy-def", TeamSide.Enemy, 1, 200, 10, 10, 5);

            // 第 1 回合先手我方 + 低血 + 破甲：10 → 破甲后 14 → 先手突袭 +15 → 坚韧反击 +11 = 40
            var round1Tags = new List<string>();
            int round1Damage = runtime.ModifyDamage(lowHpAttacker, defenseEnemy, 10, roundIndex: 1, firstMover: TeamSide.Player, round1Tags);
            Assert.AreEqual(40, round1Damage, "破甲 4 后 14，+ 先手突袭 15，+ 坚韧反击 11。");
            CollectionAssert.Contains(round1Tags, "破甲锋芒");
            CollectionAssert.Contains(round1Tags, "先手突袭");
            CollectionAssert.Contains(round1Tags, "坚韧反击");
            CollectionAssert.AllItemsAreUnique(round1Tags);

            // 第 2 回合：先手突袭不再生效
            var round2Tags = new List<string>();
            int round2Damage = runtime.ModifyDamage(lowHpAttacker, defenseEnemy, 10, roundIndex: 2, firstMover: TeamSide.Player, round2Tags);
            Assert.AreEqual(25, round2Damage, "非首回合：破甲后 14 + 坚韧反击 11 = 25。");
            CollectionAssert.DoesNotContain(round2Tags, "先手突袭");
            CollectionAssert.Contains(round2Tags, "坚韧反击");

            // 敌方为先手方时，第 1 回合我方先手突袭也不生效
            var enemyFirstTags = new List<string>();
            int enemyFirstDamage = runtime.ModifyDamage(lowHpAttacker, defenseEnemy, 10, roundIndex: 1, firstMover: TeamSide.Enemy, enemyFirstTags);
            Assert.AreEqual(25, enemyFirstDamage);
            CollectionAssert.DoesNotContain(enemyFirstTags, "先手突袭");

            // 低血护体：防守方我方当前 HP 50（≤50%）时减伤 8；>50% 不减伤
            CharacterBase lowHpDefender = CreateUnit("low-def", TeamSide.Player, 4, 100, 10, 4, 10);
            Assert.AreEqual(50, lowHpDefender.TakeDamage(50));
            CharacterBase highHpDefender = CreateUnit("high-def", TeamSide.Player, 5, 100, 10, 4, 10);
            CharacterBase enemyAttacker = CreateUnit("enemy-atk", TeamSide.Enemy, 2, 100, 20, 0, 10);

            var guardTags = new List<string>();
            int guarded = runtime.ModifyDamage(enemyAttacker, lowHpDefender, 16, roundIndex: 1, firstMover: TeamSide.Player, guardTags);
            Assert.AreEqual(8, guarded, "低血护体减免 8 点：16 - 8 = 8。");
            CollectionAssert.Contains(guardTags, "低血护体");
            CollectionAssert.DoesNotContain(guardTags, "破甲锋芒");
            CollectionAssert.DoesNotContain(guardTags, "先手突袭");

            var noGuardTags = new List<string>();
            int notGuarded = runtime.ModifyDamage(enemyAttacker, highHpDefender, 16, roundIndex: 1, firstMover: TeamSide.Player, noGuardTags);
            Assert.AreEqual(16, notGuarded, "血量高于 50% 不触发低血护体。");
            CollectionAssert.IsEmpty(noGuardTags);

            // 低血护体把伤害压到 0：3 - 8 = 0
            var zeroGuardTags = new List<string>();
            int zeroGuarded = runtime.ModifyDamage(enemyAttacker, lowHpDefender, 3, roundIndex: 2, firstMover: TeamSide.Player, zeroGuardTags);
            Assert.AreEqual(0, zeroGuarded);
            CollectionAssert.Contains(zeroGuardTags, "低血护体");

            // 战意叠层：仅 >0 伤害叠层，上限 4
            CharacterBase fervorUnit = CreateUnit("fervor-unit", TeamSide.Player, 2, 100, 20, 0, 10);
            var fervorEvents = new List<BattleCombatEvent>();
            runtime.OnAttackResolved(fervorUnit, defenseEnemy, roundIndex: 1, turnIndex: 2, firstMover: TeamSide.Player, actualDamage: 0, emitEvent: e => fervorEvents.Add(e));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("fervor-unit"), "0 伤不得叠战意。");
            Assert.AreEqual(0, fervorEvents.Count);

            for (int i = 1; i <= 4; i++)
            {
                runtime.OnAttackResolved(fervorUnit, defenseEnemy, roundIndex: 1, turnIndex: i, firstMover: TeamSide.Player, actualDamage: 5, emitEvent: e => fervorEvents.Add(e));
                Assert.AreEqual(i, runtime.GetUnitFervorStacks("fervor-unit"));
            }

            Assert.AreEqual(4, fervorEvents.Count, "叠满 4 层后不再产生新层事件。");
            BattleCombatEvent fervorEvent = fervorEvents[0];
            Assert.AreEqual(CombatEventKind.BuffTriggered, fervorEvent.EventKind);
            Assert.AreEqual(1, fervorEvent.RoundIndex);
            Assert.AreEqual(1, fervorEvent.TurnIndex);
            Assert.AreEqual("fervor-unit", fervorEvent.AttackerId);
            Assert.AreEqual(2, fervorEvent.AttackerSlot);
            Assert.AreEqual(1, fervorEvent.RawAmount);
            Assert.AreEqual(1, fervorEvent.FinalAmount);
            Assert.AreEqual("战意叠层", fervorEvent.TriggerTags[0]);
            Assert.AreEqual(4, fervorEvents[3].FinalAmount, "第 4 层应记录为 4/4。");
            StringAssert.Contains("4/4", fervorEvents[3].DetailText);

            runtime.OnAttackResolved(fervorUnit, defenseEnemy, roundIndex: 2, turnIndex: 1, firstMover: TeamSide.Player, actualDamage: 5, emitEvent: e => fervorEvents.Add(e));
            Assert.AreEqual(4, runtime.GetUnitFervorStacks("fervor-unit"), "层数不得超过单场 4 层上限。");
            Assert.AreEqual(4, fervorEvents.Count);

            // 已叠 4 层：普攻基础 10 → 破甲后 14 + 战意 2×4 = 22
            var fervorTags = new List<string>();
            int fervorDamage = runtime.ModifyDamage(fervorUnit, defenseEnemy, 10, roundIndex: 2, firstMover: TeamSide.Enemy, fervorTags);
            Assert.AreEqual(22, fervorDamage, "基础 10 经破甲 14，再加战意 4 层 × 2 = 22。");
            CollectionAssert.Contains(fervorTags, "战意叠层");

            // 阵亡攻击者不叠层
            CharacterBase deadAttacker = CreateUnit("dead-atk", TeamSide.Player, 3, 100, 20, 0, 10);
            Assert.AreEqual(100, deadAttacker.TakeDamage(100));
            runtime.OnAttackResolved(deadAttacker, defenseEnemy, roundIndex: 2, turnIndex: 2, firstMover: TeamSide.Player, actualDamage: 5, emitEvent: e => fervorEvents.Add(e));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("dead-atk"));
            Assert.AreEqual(4, fervorEvents.Count);

            // 敌方攻击者不叠层
            runtime.OnAttackResolved(enemyAttacker, lowHpDefender, roundIndex: 2, turnIndex: 3, firstMover: TeamSide.Player, actualDamage: 5, emitEvent: e => fervorEvents.Add(e));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("enemy-atk"));

            // 其它单位独立计数
            CharacterBase secondUnit = CreateUnit("fervor-unit-2", TeamSide.Player, 4, 100, 20, 0, 10);
            runtime.OnAttackResolved(secondUnit, defenseEnemy, roundIndex: 2, turnIndex: 4, firstMover: TeamSide.Player, actualDamage: 5, emitEvent: e => fervorEvents.Add(e));
            Assert.AreEqual(1, runtime.GetUnitFervorStacks("fervor-unit-2"));
            Assert.AreEqual(4, runtime.GetUnitFervorStacks("fervor-unit"));

            // 新战斗重置局内叠层
            runtime.ResetForBattle();
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("fervor-unit"));
            Assert.AreEqual(0, runtime.GetUnitFervorStacks("fervor-unit-2"));
        }

        // ==================================================================
        // G6：Boss P3 过载独立事件、每回合 1 层与按各自 MaxHp 计算
        // ==================================================================

        [Test]
        public void G6_BossPhase3Overload_OneStackPerRound_AndIndependentPerTargetMaxHp()
        {
            CharacterBase boss = CreateUnit("boss-g6", TeamSide.Enemy, 1, 100, 10, 0, 10);
            BossPhaseController controller = new BossPhaseController(boss);

            Assert.AreEqual(BossPhase.Phase1, controller.CurrentPhase);
            Assert.AreEqual(0, controller.AdvanceOverloadStack(), "Phase1 调用不应叠层。");
            Assert.AreEqual(0, controller.OverloadStacks);

            Assert.AreEqual(70, boss.TakeDamage(70));
            var transitions = new List<BossPhaseTransition>();
            controller.PhaseChanged += t => transitions.Add(t);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase(), "30/100 HP 应直跳 Phase3。");
            Assert.AreEqual(1, transitions.Count);
            Assert.AreEqual(BossPhase.Phase1, transitions[0].From);
            Assert.AreEqual(BossPhase.Phase3, transitions[0].To);
            Assert.AreEqual(30, transitions[0].HpPercent);

            int[] maxHpValues = { 100, 200, 300, 400, 555 };
            int[] expectedOneStack = { 5, 10, 15, 20, 27 };
            int[] expectedTwoStacks = { 10, 20, 30, 40, 55 };
            var targets = new List<CharacterBase>();
            for (int i = 0; i < maxHpValues.Length; i++)
            {
                targets.Add(CreateUnit("target-" + i, TeamSide.Player, i + 1, maxHpValues[i], 10, 0, 10));
            }

            // 零层时跳伤为 0
            Assert.AreEqual(0, controller.ComputeOverloadTickDamage(targets[0]));
            Assert.AreEqual(0, controller.OverloadStacks, "纯查询不得修改层数。");

            Assert.AreEqual(1, controller.AdvanceOverloadStack(), "P3 每次推进仅叠 1 层。");
            for (int i = 0; i < targets.Count; i++)
            {
                Assert.AreEqual(expectedOneStack[i], controller.ComputeOverloadTickDamage(targets[i]), "1 层过载应按各自 MaxHp 的 5% 向下取整。");
                Assert.AreEqual(maxHpValues[i], targets[i].CurrentHp, "纯查询不得修改目标 HP。");
                Assert.AreEqual(1, controller.OverloadStacks, "多次查询不得意外叠层。");

                // 重复查询结果一致
                Assert.AreEqual(expectedOneStack[i], controller.ComputeOverloadTickDamage(targets[i]));
            }

            Assert.AreEqual(2, controller.AdvanceOverloadStack());
            for (int i = 0; i < targets.Count; i++)
            {
                Assert.AreEqual(expectedTwoStacks[i], controller.ComputeOverloadTickDamage(targets[i]), "2 层过载应为 10% MaxHp。");
                Assert.AreEqual(maxHpValues[i], targets[i].CurrentHp);
                Assert.AreEqual(2, controller.OverloadStacks);
            }

            // 零 MaxHp 目标与非法 target 保护
            ICharacterBase zeroMaxHp = new RegenProbeUnit("zero-maxhp", TeamSide.Player, 1, 0, 0);
            Assert.AreEqual(0, controller.ComputeOverloadTickDamage(zeroMaxHp), "MaxHp<=0 视为 0 伤。");
            Assert.Throws<ArgumentNullException>(() => controller.ComputeOverloadTickDamage(null));

            Assert.Throws<ArgumentNullException>(() => new BossPhaseController(null));
        }

        [Test]
        public void G6_OverloadTickEvents_AreSeparateKind_WithStacks_AndDoNotMixWithAttackEvents()
        {
            GameConfig config = CreateConfig(maxRounds: 5);

            CharacterBase boss = CreateUnit("boss-event", TeamSide.Enemy, 1, 100, 10, 0, 10);
            Assert.AreEqual(70, boss.TakeDamage(70));
            BossPhaseController controller = new BossPhaseController(boss);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());

            int[] maxHpValues = { 100, 200, 300, 400, 555 };
            int[] expectedTick = { 5, 10, 15, 20, 27 };
            var players = new List<CharacterBase>();
            for (int i = 0; i < maxHpValues.Length; i++)
            {
                players.Add(CreateUnit("player-" + i, TeamSide.Player, i + 1, maxHpValues[i], 1, 100, 5));
            }

            BattlePipeline pipeline = new BattlePipeline(config);
            var recorded = new List<BattleCombatEvent>();
            pipeline.CombatEventRecorded += e => recorded.Add(e);
            pipeline.Initialize(players.Cast<ICharacterBase>().ToArray(), new ICharacterBase[] { boss });

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(1, pipeline.CurrentRound);

            int attackEventCount = pipeline.CombatEvents.Count;
            Assert.AreEqual(6, attackEventCount, "5 名我方攻击 + 1 次 Boss 攻击（0 伤）各 1 条事件。");
            Assert.IsTrue(pipeline.CombatEvents.All(e => e.EventKind != CombatEventKind.OverloadTick));
            Assert.IsTrue(pipeline.CombatEvents.All(e => e.OverloadStacks == 0));

            int stacks = controller.AdvanceOverloadStack();
            Assert.AreEqual(1, stacks);
            Assert.AreEqual(1, controller.OverloadStacks);

            for (int i = 0; i < players.Count; i++)
            {
                CharacterBase target = players[i];
                Assert.IsTrue(target.IsAlive);
                int tick = controller.ComputeOverloadTickDamage(target);
                Assert.AreEqual(expectedTick[i], tick);
                int actual = target.TakeDamage(tick);
                Assert.AreEqual(tick, actual);
                Assert.AreEqual(maxHpValues[i] - expectedTick[i], target.CurrentHp);

                pipeline.RecordExternalEvent(new BattleCombatEvent(
                    roundIndex: pipeline.CurrentRound,
                    turnIndex: 0,
                    firstMover: pipeline.FirstMover,
                    eventKind: CombatEventKind.OverloadTick,
                    attackerSide: TeamSide.Enemy,
                    attackerId: boss.InstanceId,
                    attackerSlot: boss.SlotIndex,
                    targetSide: TeamSide.Player,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: tick,
                    finalAmount: actual,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: new[] { "过载" },
                    overloadStacks: stacks,
                    detailText: "过载 x" + stacks));
            }

            Assert.AreEqual(attackEventCount + 5, pipeline.CombatEvents.Count);
            Assert.AreEqual(pipeline.CombatEvents.Count, recorded.Count, "CombatEventRecorded 应收到所有外部事件。");

            for (int i = 0; i < players.Count; i++)
            {
                BattleCombatEvent ev = pipeline.CombatEvents[attackEventCount + i];
                Assert.AreEqual(CombatEventKind.OverloadTick, ev.EventKind, "过载跳伤事件必须独立标记 OverloadTick。");
                Assert.AreEqual(1, ev.RoundIndex);
                Assert.AreEqual(0, ev.TurnIndex);
                Assert.AreEqual(TeamSide.Player, ev.FirstMover);
                Assert.AreEqual(TeamSide.Enemy, ev.AttackerSide);
                Assert.AreEqual(boss.InstanceId, ev.AttackerId);
                Assert.AreEqual(1, ev.AttackerSlot);
                Assert.AreEqual(TeamSide.Player, ev.TargetSide);
                Assert.AreEqual("player-" + i, ev.TargetId);
                Assert.AreEqual(i + 1, ev.TargetSlot);
                Assert.AreEqual(expectedTick[i], ev.RawAmount);
                Assert.AreEqual(expectedTick[i], ev.FinalAmount);
                Assert.AreEqual(maxHpValues[i] - expectedTick[i], ev.RemainingHp);
                Assert.AreEqual(maxHpValues[i], ev.MaxHp);
                Assert.AreEqual(1, ev.OverloadStacks);
                Assert.AreEqual(1, ev.TriggerTags.Count);
                Assert.AreEqual("过载", ev.TriggerTags[0]);
            }

            // 回合推进到下一轮：过载仅再叠 1 层
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, controller.AdvanceOverloadStack(), "下一回合过载只应从 1 层递增至 2 层。");
            Assert.AreEqual(2, controller.OverloadStacks);
            Assert.AreEqual(2 * expectedTick[0], controller.ComputeOverloadTickDamage(players[0]));
        }

        // ==================================================================
        // 静态规范契约 & G7：整局闭环 60 局冒烟
        // ==================================================================

        [Test]
        public void T08_PublicContracts_DoNotExposePublicMutableFieldsOrPropertySetters()
        {
            Type[] types =
            {
                typeof(BuffDefinition),
                typeof(BuffStackSummary),
                typeof(StatBonus),
                typeof(BuffSystem),
                typeof(BattleCombatEvent),
                typeof(BattleActionRecord),
                typeof(BattleResult),
                typeof(BattleBuffRuntime),
                typeof(BossPhaseController)
            };

            foreach (Type type in types)
            {
                FieldInfo[] publicFields = type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                foreach (FieldInfo field in publicFields)
                {
                    Assert.IsTrue(field.IsInitOnly || field.IsLiteral, type.Name + " 暴露了可变公共字段: " + field.Name);
                }

                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                {
                    Assert.IsNull(property.GetSetMethod(false), type.Name + " 属性不应有公开 setter: " + property.Name);
                }
            }
        }

        [Test]
        public void G7_FullLoop_T08BuffPool_ThreeSeedGroupsOfTwentyRuns_NoExceptionDeadLoopOrNegativeStats()
        {
            int[] groupSeeds = { 101, 202, 303 };
            const int runsPerGroup = 20;

            int totalRuns = 0;
            int totalWins = 0;
            int totalLosses = 0;
            int totalBattles = 0;
            int totalBuffsPicked = 0;
            int totalMaxRoundsBattles = 0;
            long totalRounds = 0;
            var outcomeCounts = new Dictionary<BattleOutcome, int>();
            var eventKindCounts = new Dictionary<CombatEventKind, int>();

            TestContext.WriteLine("================ T08 Buff 池整局闭环冒烟统计（3 组固定种子 × 20 局） ================");

            foreach (int groupSeed in groupSeeds)
            {
                int groupWins = 0;
                int groupLosses = 0;
                int groupBattles = 0;
                int groupBuffs = 0;
                int groupMaxRounds = 0;
                long groupRounds = 0;

                for (int runIndex = 0; runIndex < runsPerGroup; runIndex++)
                {
                    int seed = groupSeed * 1000 + runIndex;
                    T08RunResult run = SimulateT08Run(seed);

                    Assert.IsTrue(
                        run.FinalState == StageState.Win || run.FinalState == StageState.GameOver,
                        "Seed " + seed + " 终局必须为 Win 或 GameOver，实际: " + run.FinalState);
                    Assert.AreEqual(run.IsWin, run.FinalState == StageState.Win);
                    Assert.GreaterOrEqual(run.Battles, 1);
                    Assert.LessOrEqual(run.Battles, 3);
                    Assert.GreaterOrEqual(run.BuffsPicked, 0);
                    Assert.LessOrEqual(run.BuffsPicked, 2, "仅 Stage 1/2 通关后领取 Buff，最多 2 次。");

                    totalRuns++;
                    groupBattles += run.Battles;
                    groupBuffs += run.BuffsPicked;
                    groupRounds += run.TotalRounds;
                    groupMaxRounds += run.MaxRoundsBattles;

                    if (run.IsWin)
                    {
                        groupWins++;
                        totalWins++;
                    }
                    else
                    {
                        groupLosses++;
                        totalLosses++;
                    }

                    foreach (KeyValuePair<BattleOutcome, int> kvp in run.OutcomeCounts)
                    {
                        if (!outcomeCounts.ContainsKey(kvp.Key))
                        {
                            outcomeCounts[kvp.Key] = 0;
                        }

                        outcomeCounts[kvp.Key] += kvp.Value;
                    }

                    foreach (KeyValuePair<CombatEventKind, int> kvp in run.EventKindCounts)
                    {
                        if (!eventKindCounts.ContainsKey(kvp.Key))
                        {
                            eventKindCounts[kvp.Key] = 0;
                        }

                        eventKindCounts[kvp.Key] += kvp.Value;
                    }
                }

                totalBattles += groupBattles;
                totalBuffsPicked += groupBuffs;
                totalMaxRoundsBattles += groupMaxRounds;
                totalRounds += groupRounds;

                TestContext.WriteLine(
                    "[种子组 " + groupSeed + "] " + runsPerGroup + " 局：通关 " + groupWins
                    + "（胜率 " + (groupWins * 100.0 / runsPerGroup).ToString("F1") + "%），"
                    + "GameOver " + groupLosses + "，"
                    + "领取 Buff " + groupBuffs + "，"
                    + "总战斗 " + groupBattles + " 场，"
                    + "平均每局总回合 " + (groupRounds / (double)runsPerGroup).ToString("F2") + "，"
                    + "平均每场回合 " + (groupRounds / (double)groupBattles).ToString("F2") + "，"
                    + "MaxRounds 兜底 " + groupMaxRounds + " 场。");
            }

            TestContext.WriteLine(
                "[60 局汇总] 通关 " + totalWins + "/" + totalRuns
                + "（总胜率 " + (totalWins * 100.0 / totalRuns).ToString("F1") + "%），"
                + "GameOver " + totalLosses + "，"
                + "总战斗 " + totalBattles + " 场，"
                + "累计领取 Buff " + totalBuffsPicked + " 次，"
                + "平均每局总回合 " + (totalRounds / (double)totalRuns).ToString("F2") + "，"
                + "平均每场回合 " + (totalRounds / (double)totalBattles).ToString("F2") + "，"
                + "MaxRounds 兜底 " + totalMaxRoundsBattles + " 场。");
            TestContext.WriteLine(
                "战斗结果分布：" + string.Join("，", outcomeCounts.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)));
            TestContext.WriteLine(
                "事件类型分布：" + string.Join("，", eventKindCounts.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)));

            Assert.AreEqual(60, totalRuns, "冒烟应完整执行 3×20=60 局。");
            Assert.AreEqual(60, totalWins + totalLosses);
            Assert.Greater(totalBattles, 0);
            Assert.Greater(totalRounds, 0);
            Assert.Greater(eventKindCounts.Values.Sum(), 0, "每场命中都应产生可读事件记录。");
        }

        [Test]
        public void G7_FullLoop_T08_IsDeterministicForSameSeed()
        {
            T08RunResult first = SimulateT08Run(424242);
            T08RunResult second = SimulateT08Run(424242);

            Assert.AreEqual(first.Signature, second.Signature, "相同固定种子下整局抽取、Buff 选择与战斗事件序列必须完全可复现。");
            Assert.AreEqual(first.FinalState, second.FinalState);
            Assert.AreEqual(first.TotalEvents, second.TotalEvents);
        }

        // ==================================================================
        // G7 整局闭环模拟（纯公开 API）
        // ==================================================================

        private sealed class T08RunResult
        {
            public int Seed;
            public StageState FinalState;
            public bool IsWin;
            public int Battles;
            public int TotalRounds;
            public int BuffsPicked;
            public int MaxRoundsBattles;
            public int TotalEvents;
            public string Signature = string.Empty;
            public readonly Dictionary<BattleOutcome, int> OutcomeCounts = new Dictionary<BattleOutcome, int>();
            public readonly Dictionary<CombatEventKind, int> EventKindCounts = new Dictionary<CombatEventKind, int>();
        }

        private static List<UnitTemplate> CreateT08TemplatePool()
        {
            return new List<UnitTemplate>
            {
                new UnitTemplate("t08-rust-golem", RoleType.Tank, 180, 18, 16, 8),
                new UnitTemplate("t08-ember-lizard", RoleType.DPS, 105, 30, 5, 13),
                new UnitTemplate("t08-moss-deer", RoleType.Balanced, 145, 23, 12, 10),
                new UnitTemplate("t08-gale-hare", RoleType.Speedster, 95, 22, 6, 20),
                new UnitTemplate("t08-iron-tortoise", RoleType.Tank, 190, 16, 18, 7),
                new UnitTemplate("t08-flame-fox", RoleType.DPS, 110, 32, 6, 12),
                new UnitTemplate("t08-frost-whale", RoleType.Balanced, 140, 24, 11, 11),
                new UnitTemplate("t08-storm-finch", RoleType.Speedster, 90, 24, 5, 22)
            };
        }

        private static List<CharacterBase> CreateStageEnemies(int stageNumber, out CharacterBase boss)
        {
            boss = null;
            var enemies = new List<CharacterBase>();
            if (stageNumber == 1)
            {
                enemies.Add(CreateUnit("enemy-s1-1", TeamSide.Enemy, 1, 55, 12, 3, 8));
                enemies.Add(CreateUnit("enemy-s1-2", TeamSide.Enemy, 2, 55, 12, 3, 8));
                enemies.Add(CreateUnit("enemy-s1-3", TeamSide.Enemy, 3, 85, 15, 7, 6));
            }
            else if (stageNumber == 2)
            {
                enemies.Add(CreateUnit("enemy-s2-1", TeamSide.Enemy, 1, 160, 24, 10, 10));
                enemies.Add(CreateUnit("enemy-s2-2", TeamSide.Enemy, 2, 75, 15, 5, 9));
                enemies.Add(CreateUnit("enemy-s2-3", TeamSide.Enemy, 3, 75, 15, 5, 9));
                enemies.Add(CreateUnit("enemy-s2-4", TeamSide.Enemy, 4, 110, 22, 7, 14));
            }
            else
            {
                enemies.Add(CreateUnit("enemy-s3-1", TeamSide.Enemy, 1, 165, 21, 12, 9));
                enemies.Add(CreateUnit("enemy-s3-2", TeamSide.Enemy, 3, 165, 21, 12, 9));
                boss = CreateUnit("boss-overmind", TeamSide.Enemy, 5, 460, 34, 12, 15);
                enemies.Add(boss);
            }

            return enemies;
        }

        private static CharacterBase BuildPlayerUnit(
            UnitTemplate template,
            int slot,
            BuffSystem buffSystem,
            IReadOnlyDictionary<int, string> snapshot)
        {
            StatBonus bonus = buffSystem.ComputeUnitBonus(slot, snapshot, 3);
            int maxHp = Math.Max(
                1,
                (int)Math.Round(template.MaxHp * (1.0 + bonus.MaxHpPercent), MidpointRounding.AwayFromZero) + bonus.MaxHpFlat);
            int attack = Math.Max(
                0,
                (int)Math.Round(template.Attack * (1.0 + bonus.AttackPercent), MidpointRounding.AwayFromZero) + bonus.AttackFlat);
            int defense = Math.Max(0, template.Defense + bonus.DefenseFlat);
            int speed = Math.Max(
                0,
                (int)Math.Round(template.Speed * (1.0 + bonus.SpeedPercent), MidpointRounding.AwayFromZero) + bonus.SpeedFlat);

            return new CharacterBase(
                template.RoleType,
                TeamSide.Player,
                slot,
                instanceId: template.UnitId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);
        }

        private static void ValidateUnitInvariants(IReadOnlyList<CharacterBase> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                CharacterBase unit = units[i];
                Assert.Greater(unit.MaxHp, 0, "MaxHp 必须 > 0: " + unit.InstanceId);
                Assert.GreaterOrEqual(unit.CurrentHp, 0, "HP 不得为负: " + unit.InstanceId);
                Assert.LessOrEqual(unit.CurrentHp, unit.MaxHp, "HP 不得超过 MaxHp: " + unit.InstanceId);
                Assert.GreaterOrEqual(unit.Attack, 0, "ATK 不得为负: " + unit.InstanceId);
                Assert.GreaterOrEqual(unit.Defense, 0, "DEF 不得为负: " + unit.InstanceId);
                Assert.GreaterOrEqual(unit.Speed, 0, "SPD 不得为负: " + unit.InstanceId);
                Assert.AreEqual(unit.CurrentHp > 0, unit.IsAlive, "存活状态应与 HP 一致: " + unit.InstanceId);
            }
        }

        private static void ValidateBattleReadability(
            BattleResult result,
            IReadOnlyList<CharacterBase> players,
            IReadOnlyList<CharacterBase> enemies,
            T08RunResult run)
        {
            Assert.AreNotEqual(BattleOutcome.Ongoing, result.Outcome, "战斗必须终止。");
            Assert.GreaterOrEqual(result.TotalRounds, 1);
            Assert.LessOrEqual(result.TotalRounds, MaxRoundsLimit, "战斗回合数不得超过 MaxRounds 上限。");

            ValidateUnitInvariants(players);
            ValidateUnitInvariants(enemies);

            IReadOnlyList<BattleCombatEvent> events = result.CombatEvents;
            Assert.AreEqual(events.Count, result.CombatEvents.Count);
            Assert.IsTrue(events is IList<BattleCombatEvent> evList && evList.IsReadOnly, "CombatEvents 应为只读视图。");

            int attackKinds = 0;
            int lastRound = 0;
            for (int i = 0; i < events.Count; i++)
            {
                BattleCombatEvent ev = events[i];
                Assert.GreaterOrEqual(ev.RoundIndex, 1, "所有可读事件 RoundIndex 必须 >= 1。");
                Assert.LessOrEqual(ev.RoundIndex, result.TotalRounds, "事件回合号不得超过总回合数。");
                Assert.GreaterOrEqual(ev.RoundIndex, lastRound, "事件流应按回合非递减排列。");
                lastRound = ev.RoundIndex;
                Assert.IsNotNull(ev.TriggerTags);
                Assert.IsTrue(ev.TriggerTags is IList<string> tagList && tagList.IsReadOnly);
                Assert.GreaterOrEqual(ev.FinalAmount, 0);
                Assert.GreaterOrEqual(ev.RawAmount, 0);
                Assert.GreaterOrEqual(ev.RemainingHp, 0);
                Assert.GreaterOrEqual(ev.OverloadStacks, 0);
                Assert.AreEqual(result.FirstMover, ev.FirstMover, "战斗全程先手阵营必须保持不变。");
                Assert.IsNotNull(ev.DetailText);

                switch (ev.EventKind)
                {
                    case CombatEventKind.Attack:
                    case CombatEventKind.ZeroDamage:
                        attackKinds++;
                        Assert.GreaterOrEqual(ev.AttackerSlot, 1);
                        Assert.LessOrEqual(ev.AttackerSlot, 9);
                        Assert.GreaterOrEqual(ev.TargetSlot, 1);
                        Assert.LessOrEqual(ev.TargetSlot, 9);
                        Assert.AreNotEqual(ev.AttackerId, ev.TargetId);
                        Assert.GreaterOrEqual(ev.TurnIndex, 1);
                        Assert.Greater(ev.MaxHp, 0);
                        Assert.AreEqual(ev.EventKind == CombatEventKind.ZeroDamage, ev.FinalAmount == 0);
                        Assert.AreEqual(0, ev.OverloadStacks, "普攻/0 伤事件不得混入过载层数。");
                        break;
                    case CombatEventKind.Heal:
                        Assert.GreaterOrEqual(ev.TargetSlot, 1);
                        Assert.LessOrEqual(ev.TargetSlot, 9);
                        Assert.Greater(ev.MaxHp, 0);
                        Assert.Greater(ev.RemainingHp, 0, "阵亡单位不得产生治疗事件。");
                        Assert.Greater(ev.FinalAmount, 0);
                        break;
                    case CombatEventKind.BuffTriggered:
                        Assert.GreaterOrEqual(ev.AttackerSlot, 1);
                        Assert.LessOrEqual(ev.AttackerSlot, 9);
                        Assert.GreaterOrEqual(ev.TargetSlot, 1);
                        Assert.LessOrEqual(ev.TargetSlot, 9);
                        break;
                    case CombatEventKind.BossPhaseChanged:
                        Assert.AreEqual(TeamSide.Enemy, ev.AttackerSide);
                        Assert.GreaterOrEqual(ev.AttackerSlot, 1);
                        Assert.LessOrEqual(ev.AttackerSlot, 9);
                        Assert.Greater(ev.TriggerTags.Count, 0);
                        break;
                    case CombatEventKind.OverloadTick:
                        Assert.GreaterOrEqual(ev.OverloadStacks, 1, "过载事件必须携带当前层数。");
                        Assert.AreEqual(TeamSide.Enemy, ev.AttackerSide);
                        Assert.AreEqual(TeamSide.Player, ev.TargetSide);
                        Assert.GreaterOrEqual(ev.TargetSlot, 1);
                        Assert.LessOrEqual(ev.TargetSlot, 9);
                        Assert.Greater(ev.MaxHp, 0);
                        Assert.Greater(ev.TriggerTags.Count, 0);
                        break;
                    case CombatEventKind.UnitDefeated:
                        Assert.GreaterOrEqual(ev.AttackerSlot, 1);
                        Assert.LessOrEqual(ev.AttackerSlot, 9);
                        Assert.GreaterOrEqual(ev.TargetSlot, 1);
                        Assert.LessOrEqual(ev.TargetSlot, 9);
                        Assert.AreEqual(0, ev.RemainingHp);
                        break;
                    default:
                        Assert.Fail("未定义或未覆盖的事件类型: " + ev.EventKind);
                        break;
                }

                if (!run.EventKindCounts.ContainsKey(ev.EventKind))
                {
                    run.EventKindCounts[ev.EventKind] = 0;
                }

                run.EventKindCounts[ev.EventKind]++;
            }

            Assert.Greater(events.Count, 0, "每场战斗都应产生可读事件记录。");
            Assert.AreEqual(result.ActionLog.Count, attackKinds, "ActionLog 应与 Attack/ZeroDamage 事件一一对应。");

            for (int i = 0; i < result.ActionLog.Count; i++)
            {
                BattleActionRecord record = result.ActionLog[i];
                Assert.GreaterOrEqual(record.RoundIndex, 1);
                Assert.LessOrEqual(record.RoundIndex, result.TotalRounds);
                Assert.GreaterOrEqual(record.TurnSequenceInRound, 1);
                Assert.GreaterOrEqual(record.ActorSlot, 1);
                Assert.LessOrEqual(record.ActorSlot, 9);
                Assert.GreaterOrEqual(record.TargetSlot, 1);
                Assert.LessOrEqual(record.TargetSlot, 9);
                Assert.AreEqual(result.FirstMover, record.FirstMover, "战斗全程先手阵营必须保持不变。");
                Assert.GreaterOrEqual(record.RawDamage, 0, "RawDamage 不得为负。");
                Assert.GreaterOrEqual(record.ActualDamage, 0, "ActualDamage 不得为负。");
                Assert.GreaterOrEqual(record.TargetRemainingHp, 0);
                Assert.LessOrEqual(record.TargetRemainingHp, record.TargetMaxHp);
                Assert.Greater(record.TargetMaxHp, 0);
                Assert.AreEqual(record.ActualDamage == 0, record.EventKind == CombatEventKind.ZeroDamage);
                Assert.AreEqual(record.EventKind == CombatEventKind.ZeroDamage ? CombatEventKind.ZeroDamage : CombatEventKind.Attack, record.EventKind);
                Assert.IsNotNull(record.TriggerTags);
            }

            run.TotalEvents += events.Count;
        }

        private static T08RunResult SimulateT08Run(int seed)
        {
            const int MaxRounds = MaxRoundsLimit;
            GameConfig config = CreateConfig(MaxRounds);
            SeededRandomSource random = new SeededRandomSource(seed);
            SpriteDraftService draftService = new SpriteDraftService(CreateT08TemplatePool(), random, config);
            GridFormation formation = new GridFormation(config);
            StageManager stageManager = new StageManager(config);
            BuffSystem buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), random);
            BattleBuffRuntime runtime = new BattleBuffRuntime(buffSystem);

            var run = new T08RunResult { Seed = seed };
            var signature = new List<string>();

            IReadOnlyList<UnitTemplate> rolled = draftService.RollUniqueCandidates(SelectedUnitCount);
            Assert.AreEqual(SelectedUnitCount, rolled.Count);
            foreach (UnitTemplate template in rolled)
            {
                Assert.IsTrue(draftService.TryPick(template.UnitId), "应可选中候选精灵: " + template.UnitId);
            }

            Assert.AreEqual(SelectedUnitCount, draftService.SelectedUnits.Count);
            int[] slots = { 1, 2, 4, 5, 8 };
            for (int i = 0; i < SelectedUnitCount; i++)
            {
                Assert.IsTrue(
                    formation.TryDeploy(draftService.SelectedUnits[i].UnitId, slots[i]),
                    "开局布阵应成功: " + draftService.SelectedUnits[i].UnitId);
            }

            var rosterById = draftService.Roster.ToDictionary(t => t.UnitId, StringComparer.Ordinal);
            stageManager.StartRun();
            Assert.AreEqual(StageState.Stage1, stageManager.CurrentState);

            int safetyRun = 0;
            while (stageManager.CurrentState == StageState.Stage1
                || stageManager.CurrentState == StageState.Stage2
                || stageManager.CurrentState == StageState.Stage3)
            {
                Assert.Less(++safetyRun, 10, "关卡状态机疑似死循环。");
                int stageNumber = stageManager.CurrentStageIndex;
                Assert.IsTrue(stageNumber >= 1 && stageNumber <= 3);

                IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();
                Assert.AreEqual(SelectedUnitCount, snapshot.Count);
                formation.LockFormation();

                var players = new List<CharacterBase>();
                foreach (KeyValuePair<int, string> entry in snapshot.OrderBy(kv => kv.Key))
                {
                    Assert.IsTrue(rosterById.ContainsKey(entry.Value), "上阵角色必须存在于 Roster: " + entry.Value);
                    players.Add(BuildPlayerUnit(rosterById[entry.Value], entry.Key, buffSystem, snapshot));
                }

                CharacterBase boss;
                List<CharacterBase> enemies = CreateStageEnemies(stageNumber, out boss);
                BossPhaseController controller = stageNumber == 3 ? new BossPhaseController(boss) : null;

                BattlePipeline pipeline = new BattlePipeline(
                    config,
                    new RowPriorityTargetSelector(config),
                    new DefaultDamageCalculator(),
                    runtime,
                    null,
                    new SeededRandomSource(unchecked(seed * 31 + stageNumber)));

                if (controller != null)
                {
                    CharacterBase bossRef = boss;
                    BossPhaseController controllerRef = controller;
                    controllerRef.PhaseChanged += transition =>
                    {
                        pipeline.RecordExternalEvent(new BattleCombatEvent(
                            roundIndex: Math.Max(1, pipeline.CurrentRound),
                            turnIndex: 0,
                            firstMover: pipeline.FirstMover,
                            eventKind: CombatEventKind.BossPhaseChanged,
                            attackerSide: TeamSide.Enemy,
                            attackerId: bossRef.InstanceId,
                            attackerSlot: bossRef.SlotIndex,
                            targetSide: TeamSide.Enemy,
                            targetId: bossRef.InstanceId,
                            targetSlot: bossRef.SlotIndex,
                            rawAmount: transition.HpPercent,
                            finalAmount: (int)transition.To,
                            remainingHp: bossRef.CurrentHp,
                            maxHp: bossRef.MaxHp,
                            triggerTags: new[] { transition.To == BossPhase.Phase2 ? "相位偏移" : "过载" },
                            overloadStacks: controllerRef.OverloadStacks,
                            detailText: "Boss阶段切换"));
                    };
                    pipeline.ActionExecuted += _ => controllerRef.EvaluatePhase();
                }

                pipeline.Initialize(players.Cast<ICharacterBase>().ToArray(), enemies.Cast<ICharacterBase>().ToArray());

                int roundsExecuted = 0;
                int guard = 0;
                while (pipeline.Outcome == BattleOutcome.Ongoing)
                {
                    Assert.Less(++guard, MaxRounds + 10, "战斗推进疑似死循环（超过 MaxRounds 兜底）。");
                    if (!pipeline.StepRound())
                    {
                        break;
                    }

                    roundsExecuted++;
                    Assert.LessOrEqual(pipeline.CurrentRound, MaxRounds, "已执行回合数不得超过 MaxRounds。");

                    if (pipeline.Outcome != BattleOutcome.Ongoing)
                    {
                        break;
                    }

                    if (controller != null && boss.IsAlive && controller.CurrentPhase == BossPhase.Phase3)
                    {
                        int previousStacks = controller.OverloadStacks;
                        int stacks = controller.AdvanceOverloadStack();
                        Assert.AreEqual(previousStacks + 1, stacks, "P3 每回合过载仅叠 1 层。");

                        for (int i = 0; i < players.Count; i++)
                        {
                            CharacterBase target = players[i];
                            if (!target.IsAlive)
                            {
                                continue;
                            }

                            int tick = controller.ComputeOverloadTickDamage(target);
                            Assert.GreaterOrEqual(tick, 0);
                            int actual = target.TakeDamage(tick);
                            pipeline.RecordExternalEvent(new BattleCombatEvent(
                                roundIndex: pipeline.CurrentRound,
                                turnIndex: 0,
                                firstMover: pipeline.FirstMover,
                                eventKind: CombatEventKind.OverloadTick,
                                attackerSide: TeamSide.Enemy,
                                attackerId: boss.InstanceId,
                                attackerSlot: boss.SlotIndex,
                                targetSide: TeamSide.Player,
                                targetId: target.InstanceId,
                                targetSlot: target.SlotIndex,
                                rawAmount: tick,
                                finalAmount: actual,
                                remainingHp: target.CurrentHp,
                                maxHp: target.MaxHp,
                                triggerTags: new[] { "过载" },
                                overloadStacks: stacks,
                                detailText: "过载 x" + stacks));

                            if (!target.IsAlive)
                            {
                                pipeline.RecordExternalEvent(new BattleCombatEvent(
                                    roundIndex: pipeline.CurrentRound,
                                    turnIndex: 0,
                                    firstMover: pipeline.FirstMover,
                                    eventKind: CombatEventKind.UnitDefeated,
                                    attackerSide: TeamSide.Enemy,
                                    attackerId: boss.InstanceId,
                                    attackerSlot: boss.SlotIndex,
                                    targetSide: TeamSide.Player,
                                    targetId: target.InstanceId,
                                    targetSlot: target.SlotIndex,
                                    rawAmount: tick,
                                    finalAmount: actual,
                                    remainingHp: 0,
                                    maxHp: target.MaxHp,
                                    triggerTags: new[] { "过载" },
                                    overloadStacks: stacks,
                                    detailText: "过载击倒"));
                            }
                        }

                        ValidateUnitInvariants(players);
                    }

                    ValidateUnitInvariants(players);
                    ValidateUnitInvariants(enemies);
                }

                BattleResult final = pipeline.RunToEnd();
                ValidateBattleReadability(final, players, enemies, run);

                if (!run.OutcomeCounts.ContainsKey(final.Outcome))
                {
                    run.OutcomeCounts[final.Outcome] = 0;
                }

                run.OutcomeCounts[final.Outcome]++;
                run.Battles++;
                run.TotalRounds += final.TotalRounds;

                string pickedBuff = "-";
                if (final.Outcome == BattleOutcome.PlayerWin)
                {
                    Assert.IsTrue(enemies.All(e => !e.IsAlive && e.CurrentHp == 0), "PlayerWin 时敌方必须全灭。");
                    Assert.IsTrue(players.Any(p => p.IsAlive && p.CurrentHp > 0), "PlayerWin 时我方至少 1 人存活。");

                    if (stageNumber < 3)
                    {
                        IReadOnlyList<BuffDefinition> choices = buffSystem.RollChoices(3);
                        Assert.LessOrEqual(choices.Count, 3);
                        Assert.AreEqual(
                            choices.Count,
                            choices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count(),
                            "整局冒烟中 3 选 1 候选不得重复。");
                        Assert.IsFalse(choices.Any(b => buffSystem.IsMaxStacked(b.BuffId)), "满层 Buff 不得出现在候选中。");
                        Assert.IsFalse(choices.Any(b => !buffSystem.Pool.Any(p => StringComparer.Ordinal.Equals(p.BuffId, b.BuffId))));

                        if (choices.Count > 0)
                        {
                            int pickIndex = random.NextInclusive(0, choices.Count - 1);
                            pickedBuff = choices[pickIndex].BuffId;
                            Assert.IsTrue(buffSystem.ApplyChoice(pickedBuff), "通关后选中的 Buff 应可生效。");
                            Assert.AreEqual(0, buffSystem.CurrentChoices.Count);
                            run.BuffsPicked++;
                        }

                        StageState next = stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
                        Assert.AreEqual((StageState)(stageNumber + 1), next, "通关后关卡状态应按 1→2→3 顺序推进。");
                    }
                    else
                    {
                        StageState next = stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
                        Assert.AreEqual(StageState.Win, next, "Stage 3 胜利后应切入 Win。");
                    }
                }
                else
                {
                    Assert.IsTrue(
                        final.Outcome == BattleOutcome.EnemyWin || final.Outcome == BattleOutcome.MaxRoundsReached,
                        "未通关时终局应为 EnemyWin 或 MaxRoundsReached，实际: " + final.Outcome);
                    if (final.Outcome == BattleOutcome.MaxRoundsReached)
                    {
                        run.MaxRoundsBattles++;
                    }

                    if (final.Outcome == BattleOutcome.EnemyWin)
                    {
                        Assert.IsTrue(players.All(p => !p.IsAlive && p.CurrentHp == 0), "EnemyWin 时我方必须全灭。");
                    }

                    StageState over = stageManager.AdvanceAfterBattle(final.Outcome);
                    Assert.AreEqual(StageState.GameOver, over, "EnemyWin / MaxRoundsReached 应切入 GameOver。");
                }

                formation.UnlockFormation();
                signature.Add(
                    "S" + stageNumber + ":" + final.Outcome + ":" + final.TotalRounds + ":"
                    + final.PlayerTurns + ":" + final.EnemyTurns + ":"
                    + final.ActionLog.Count + ":" + final.CombatEvents.Count + ":" + pickedBuff);
            }

            run.FinalState = stageManager.CurrentState;
            run.IsWin = run.FinalState == StageState.Win;
            run.Signature = string.Join("|", signature);
            return run;
        }
    }
}
