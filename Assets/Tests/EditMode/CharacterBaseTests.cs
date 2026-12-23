using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// CharacterBase 纯逻辑契约的 EditMode 单元测试。
    /// 全部断言通过 ICharacterBase / IAttribute 接口交互，仅封装检查使用具体类型反射。
    /// </summary>
    [TestFixture]
    public class CharacterBaseTests
    {
        private const string CoreAssemblyName = "StarGrid.Core";

        public enum OverrideStat
        {
            MaxHp,
            Attack,
            Defense,
            Speed
        }

        /// <summary>
        /// 按 RoleAttributeTemplate 的基准值 ± 浮动区间硬编码的合理范围。
        /// Tank: 180±15 / 18±2 / 16±2 / 8±1
        /// DPS: 110±10 / 32±3 / 6±1 / 12±1
        /// Balanced: 140±12 / 24±2 / 11±1 / 11±1
        /// Speedster: 95±8 / 22±2 / 6±1 / 20±2
        /// </summary>
        private static readonly Dictionary<RoleType, StatRange> TemplateRanges = new Dictionary<RoleType, StatRange>
        {
            { RoleType.Tank, new StatRange(165, 195, 16, 20, 14, 18, 7, 9) },
            { RoleType.DPS, new StatRange(100, 120, 29, 35, 5, 7, 11, 13) },
            { RoleType.Balanced, new StatRange(128, 152, 22, 26, 10, 12, 10, 12) },
            { RoleType.Speedster, new StatRange(87, 103, 20, 24, 5, 7, 18, 22) }
        };

        private static readonly RoleType[] AllRoles =
        {
            RoleType.Tank,
            RoleType.DPS,
            RoleType.Balanced,
            RoleType.Speedster
        };

        private static readonly TeamSide[] AllSides =
        {
            TeamSide.Player,
            TeamSide.Enemy
        };

        // ------------------------------------------------------------------
        // 辅助方法
        // ------------------------------------------------------------------

        private static ICharacterBase CreateUnit(
            RoleType roleType = RoleType.Balanced,
            TeamSide teamSide = TeamSide.Player,
            int slotIndex = 1,
            IRandomSource randomSource = null,
            string instanceId = null,
            int? maxHpOverride = null,
            int? attackOverride = null,
            int? defenseOverride = null,
            int? speedOverride = null)
        {
            return new CharacterBase(
                roleType,
                teamSide,
                slotIndex,
                randomSource,
                instanceId,
                maxHpOverride,
                attackOverride,
                defenseOverride,
                speedOverride);
        }

        private static ICharacterBase CreateFixedUnit(
            int maxHp,
            int attack = 10,
            int defense = 10,
            int speed = 10,
            TeamSide teamSide = TeamSide.Player,
            int slotIndex = 1,
            RoleType roleType = RoleType.Balanced,
            string instanceId = null)
        {
            return CreateUnit(
                roleType: roleType,
                teamSide: teamSide,
                slotIndex: slotIndex,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);
        }

        private sealed class RecordingRandomSource : IRandomSource
        {
            private readonly int _returnValue;

            public RecordingRandomSource(int returnValue = 0)
            {
                _returnValue = returnValue;
            }

            public int CallCount { get; private set; }

            public List<KeyValuePair<int, int>> Calls { get; } = new List<KeyValuePair<int, int>>();

            public int NextInclusive(int min, int max)
            {
                CallCount++;
                Calls.Add(new KeyValuePair<int, int>(min, max));

                if (_returnValue < min)
                {
                    return min;
                }

                if (_returnValue > max)
                {
                    return max;
                }

                return _returnValue;
            }
        }

        private sealed class StatRange
        {
            public StatRange(int hpMin, int hpMax, int atkMin, int atkMax, int defMin, int defMax, int spdMin, int spdMax)
            {
                HpMin = hpMin;
                HpMax = hpMax;
                AtkMin = atkMin;
                AtkMax = atkMax;
                DefMin = defMin;
                DefMax = defMax;
                SpdMin = spdMin;
                SpdMax = spdMax;
            }

            public int HpMin { get; }
            public int HpMax { get; }
            public int AtkMin { get; }
            public int AtkMax { get; }
            public int DefMin { get; }
            public int DefMax { get; }
            public int SpdMin { get; }
            public int SpdMax { get; }
        }

        /// <summary>
        /// 先手判定模拟：仅统计存活单位 Speed 之和，相等时默认我方先手。
        /// </summary>
        private static TeamSide DetermineFirstSide(IEnumerable<ICharacterBase> units)
        {
            int playerSpeed = 0;
            int enemySpeed = 0;

            foreach (ICharacterBase unit in units)
            {
                if (unit == null || !unit.IsAlive)
                {
                    continue;
                }

                if (unit.TeamSide == TeamSide.Player)
                {
                    playerSpeed += unit.Speed;
                }
                else
                {
                    enemySpeed += unit.Speed;
                }
            }

            return playerSpeed >= enemySpeed ? TeamSide.Player : TeamSide.Enemy;
        }

        // ------------------------------------------------------------------
        // 零 UnityEngine 污染与封装检查
        // ------------------------------------------------------------------

        [Test]
        public void Assembly_HasNoUnityEngineOrUnityEditorReference()
        {
            Assembly coreAssembly = typeof(CharacterBase).Assembly;

            Assert.AreEqual(CoreAssemblyName, coreAssembly.GetName().Name);

            string[] offendingReferences = coreAssembly
                .GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(name => name.StartsWith("UnityEngine", StringComparison.Ordinal)
                            || name.StartsWith("UnityEditor", StringComparison.Ordinal))
                .ToArray();

            Assert.IsEmpty(
                offendingReferences,
                "StarGrid.Core 不应引用任何 UnityEngine/UnityEditor 程序集，实际引用: " + string.Join(", ", offendingReferences));
        }

        [Test]
        public void CharacterBase_HasNoPublicOrInternalMutableFields()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static
                                     | BindingFlags.Public | BindingFlags.NonPublic;

            FieldInfo[] fields = typeof(CharacterBase).GetFields(flags);
            List<string> mutableExposed = new List<string>();

            foreach (FieldInfo field in fields)
            {
                if (field.IsPrivate)
                {
                    continue;
                }

                // 允许暴露的仅限编译期常量（const）与静态只读（static readonly）。
                bool isImmutableExposure = field.IsLiteral || (field.IsStatic && field.IsInitOnly);
                if (!isImmutableExposure)
                {
                    mutableExposed.Add(field.Name + " (" + field.Attributes + ")");
                }
            }

            Assert.IsEmpty(
                mutableExposed,
                "CharacterBase 暴露了可变的非私有字段: " + string.Join(", ", mutableExposed));
        }

        [Test]
        public void CharacterBase_InstanceFieldsAreAllPrivate()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo[] nonPrivateInstanceFields = typeof(CharacterBase)
                .GetFields(flags)
                .Where(f => !f.IsPrivate)
                .ToArray();

            Assert.IsEmpty(
                nonPrivateInstanceFields,
                "CharacterBase 所有实例字段都必须为 private: " + string.Join(", ", nonPrivateInstanceFields.Select(f => f.Name)));
        }

        [Test]
        public void CharacterBase_PublicPropertiesAreReadOnly()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            PropertyInfo[] properties = typeof(CharacterBase).GetProperties(flags);

            Assert.IsNotEmpty(properties, "预期 CharacterBase 暴露只读属性。");

            foreach (PropertyInfo property in properties)
            {
                Assert.IsNull(
                    property.GetSetMethod(true),
                    $"属性 {property.Name} 不应提供 set 访问器（状态必须经由受控方法变更）。");
            }
        }

        // ------------------------------------------------------------------
        // 基础构造与默认值
        // ------------------------------------------------------------------

        [TestCase(RoleType.Tank)]
        [TestCase(RoleType.DPS)]
        [TestCase(RoleType.Balanced)]
        [TestCase(RoleType.Speedster)]
        public void Constructor_AssignsRoleType(RoleType roleType)
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, roleType: roleType);

            Assert.AreEqual(roleType, unit.RoleType);
        }

        [TestCase(TeamSide.Player)]
        [TestCase(TeamSide.Enemy)]
        public void Constructor_AssignsTeamSide(TeamSide teamSide)
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, teamSide: teamSide);

            Assert.AreEqual(teamSide, unit.TeamSide);
        }

        [Test]
        public void Constructor_GeneratesNonEmptyUniqueInstanceId_WhenNotProvided()
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < 100; i++)
            {
                ICharacterBase unit = CreateFixedUnit(maxHp: 100);
                Assert.IsFalse(string.IsNullOrWhiteSpace(unit.InstanceId), "自动生成的 InstanceId 不能为空。");
                Assert.IsTrue(ids.Add(unit.InstanceId), "自动生成的 InstanceId 出现重复: " + unit.InstanceId);
            }
        }

        [Test]
        public void Constructor_PreservesProvidedInstanceId()
        {
            const string expected = "unit-player-05";
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, instanceId: expected);

            Assert.AreEqual(expected, unit.InstanceId);
        }

        // T07.5 列主序真值表：Row=(slot-1)%3（0上/1中/2下），Col=(slot-1)/3（0前/1中/2后）。
        [TestCase(1, 0, 0)]
        [TestCase(2, 1, 0)]
        [TestCase(3, 2, 0)]
        [TestCase(4, 0, 1)]
        [TestCase(5, 1, 1)]
        [TestCase(6, 2, 1)]
        [TestCase(7, 0, 2)]
        [TestCase(8, 1, 2)]
        [TestCase(9, 2, 2)]
        public void Constructor_MapsSlotIndexToRowAndCol(int slotIndex, int expectedRow, int expectedCol)
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, slotIndex: slotIndex);

            Assert.AreEqual(slotIndex, unit.SlotIndex);
            Assert.AreEqual(expectedRow, unit.Row, "Row 应为 (slot - 1) % 3（列主序）。");
            Assert.AreEqual(expectedCol, unit.Col, "Col 应为 (slot - 1) / 3（列主序）。");
        }

        [Test]
        public void Constructor_InitialHpEqualsMaxHp_AndUnitIsAlive()
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 123);

            Assert.AreEqual(123, unit.MaxHp);
            Assert.AreEqual(unit.MaxHp, unit.CurrentHp);
            Assert.IsTrue(unit.IsAlive);
            Assert.IsFalse(unit.IsSlotLocked);
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-1)]
        [TestCase(int.MaxValue)]
        public void Constructor_InvalidSlotIndex_ThrowsArgumentOutOfRangeException(int slotIndex)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => CreateFixedUnit(maxHp: 100, slotIndex: slotIndex));

            Assert.AreEqual("slotIndex", ex.ParamName);
        }

        [TestCase(999)]
        [TestCase(-1)]
        public void Constructor_InvalidRoleType_ThrowsArgumentOutOfRangeException(int rawValue)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => CreateUnit(roleType: (RoleType)rawValue, maxHpOverride: 100));

            Assert.AreEqual("roleType", ex.ParamName);
        }

        [TestCase(999)]
        [TestCase(-1)]
        public void Constructor_InvalidTeamSide_ThrowsArgumentOutOfRangeException(int rawValue)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => CreateUnit(teamSide: (TeamSide)rawValue, maxHpOverride: 100));

            Assert.AreEqual("teamSide", ex.ParamName);
        }

        // ------------------------------------------------------------------
        // 手动 override 最高优先级 & 随机源规则
        // ------------------------------------------------------------------

        [Test]
        public void Constructor_AllOverrides_UseExactValues_AndNeverCallRandomSource()
        {
            RecordingRandomSource random = new RecordingRandomSource(returnValue: 3);

            ICharacterBase unit = CreateUnit(
                roleType: RoleType.Speedster,
                randomSource: random,
                maxHpOverride: 321,
                attackOverride: 77,
                defenseOverride: 45,
                speedOverride: 19);

            Assert.AreEqual(321, unit.MaxHp);
            Assert.AreEqual(321, unit.CurrentHp);
            Assert.AreEqual(77, unit.Attack);
            Assert.AreEqual(45, unit.Defense);
            Assert.AreEqual(19, unit.Speed);
            Assert.AreEqual(0, random.CallCount, "全部属性手动覆盖时不应消耗随机源。");
            Assert.IsEmpty(random.Calls);
        }

        [TestCase(OverrideStat.MaxHp)]
        [TestCase(OverrideStat.Attack)]
        [TestCase(OverrideStat.Defense)]
        [TestCase(OverrideStat.Speed)]
        public void Constructor_PartialOverride_OnlyUncoveredStatsCallRandomSource(OverrideStat overridden)
        {
            RecordingRandomSource random = new RecordingRandomSource(returnValue: 0);
            const int overrideValue = 55;

            int? maxHp = overridden == OverrideStat.MaxHp ? overrideValue : (int?)null;
            int? attack = overridden == OverrideStat.Attack ? overrideValue : (int?)null;
            int? defense = overridden == OverrideStat.Defense ? overrideValue : (int?)null;
            int? speed = overridden == OverrideStat.Speed ? overrideValue : (int?)null;

            ICharacterBase unit = CreateUnit(
                roleType: RoleType.Tank,
                randomSource: random,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);

            Assert.AreEqual(3, random.CallCount, "仅未覆盖的 3 项应各调用一次随机源。");

            // Tank 模板基准值：MaxHp 180、Attack 18、Defense 16、Speed 8（随机源返回 0 时不产生浮动）。
            if (overridden == OverrideStat.MaxHp)
            {
                Assert.AreEqual(overrideValue, unit.MaxHp);
                Assert.AreEqual(overrideValue, unit.CurrentHp);
                Assert.AreEqual(18, unit.Attack);
                Assert.AreEqual(16, unit.Defense);
                Assert.AreEqual(8, unit.Speed);
            }
            else if (overridden == OverrideStat.Attack)
            {
                Assert.AreEqual(180, unit.MaxHp);
                Assert.AreEqual(overrideValue, unit.Attack);
                Assert.AreEqual(16, unit.Defense);
                Assert.AreEqual(8, unit.Speed);
            }
            else if (overridden == OverrideStat.Defense)
            {
                Assert.AreEqual(180, unit.MaxHp);
                Assert.AreEqual(18, unit.Attack);
                Assert.AreEqual(overrideValue, unit.Defense);
                Assert.AreEqual(8, unit.Speed);
            }
            else
            {
                Assert.AreEqual(180, unit.MaxHp);
                Assert.AreEqual(18, unit.Attack);
                Assert.AreEqual(16, unit.Defense);
                Assert.AreEqual(overrideValue, unit.Speed);
            }
        }

        [Test]
        public void Constructor_PartialOverride_PassesTemplateVarianceBoundsToRandomSource()
        {
            RecordingRandomSource random = new RecordingRandomSource(returnValue: 0);

            // 只覆盖 MaxHp，其余三项按 Tank 模板浮动区间调用随机源。
            CreateUnit(
                roleType: RoleType.Tank,
                randomSource: random,
                maxHpOverride: 200);

            Assert.AreEqual(3, random.Calls.Count);
            CollectionAssert.AreEqual(
                new[]
                {
                    new KeyValuePair<int, int>(-2, 2),  // AttackVariance
                    new KeyValuePair<int, int>(-2, 2),  // DefenseVariance
                    new KeyValuePair<int, int>(-1, 1)   // SpeedVariance
                },
                random.Calls);
        }

        [TestCase(RoleType.Tank)]
        [TestCase(RoleType.DPS)]
        [TestCase(RoleType.Balanced)]
        [TestCase(RoleType.Speedster)]
        public void Constructor_NoOverrideAndNoRandomSource_RollsWithinTemplateRange(RoleType roleType)
        {
            StatRange range = TemplateRanges[roleType];

            for (int i = 0; i < 40; i++)
            {
                ICharacterBase unit = CreateUnit(roleType: roleType);

                Assert.GreaterOrEqual(unit.MaxHp, 1, "MaxHp 必须 >= 1。");
                Assert.GreaterOrEqual(unit.Attack, 0, "Attack 必须 >= 0。");
                Assert.GreaterOrEqual(unit.Defense, 0, "Defense 必须 >= 0。");
                Assert.GreaterOrEqual(unit.Speed, 0, "Speed 必须 >= 0。");

                Assert.That(unit.MaxHp, Is.InRange(range.HpMin, range.HpMax), roleType + " MaxHp 超出模板范围。");
                Assert.That(unit.Attack, Is.InRange(range.AtkMin, range.AtkMax), roleType + " Attack 超出模板范围。");
                Assert.That(unit.Defense, Is.InRange(range.DefMin, range.DefMax), roleType + " Defense 超出模板范围。");
                Assert.That(unit.Speed, Is.InRange(range.SpdMin, range.SpdMax), roleType + " Speed 超出模板范围。");
                Assert.AreEqual(unit.MaxHp, unit.CurrentHp);
            }
        }

        [TestCase(RoleType.Tank, 42)]
        [TestCase(RoleType.DPS, 0)]
        [TestCase(RoleType.Balanced, 12345)]
        [TestCase(RoleType.Speedster, -7)]
        public void Constructor_SameSeededRandomSource_ProducesIdenticalStats(RoleType roleType, int seed)
        {
            ICharacterBase first = CreateUnit(roleType: roleType, randomSource: new SeededRandomSource(seed));
            ICharacterBase second = CreateUnit(roleType: roleType, randomSource: new SeededRandomSource(seed));

            Assert.AreEqual(first.MaxHp, second.MaxHp, "MaxHp 应一致。");
            Assert.AreEqual(first.CurrentHp, second.CurrentHp, "CurrentHp 应一致。");
            Assert.AreEqual(first.Attack, second.Attack, "Attack 应一致。");
            Assert.AreEqual(first.Defense, second.Defense, "Defense 应一致。");
            Assert.AreEqual(first.Speed, second.Speed, "Speed 应一致。");
        }

        [TestCase(OverrideStat.MaxHp, 0, "maxHpOverride")]
        [TestCase(OverrideStat.MaxHp, -5, "maxHpOverride")]
        [TestCase(OverrideStat.Attack, -1, "attackOverride")]
        [TestCase(OverrideStat.Defense, -1, "defenseOverride")]
        [TestCase(OverrideStat.Speed, -1, "speedOverride")]
        public void Constructor_InvalidOverride_ThrowsArgumentOutOfRangeException(
            OverrideStat stat,
            int invalidValue,
            string expectedParamName)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                switch (stat)
                {
                    case OverrideStat.MaxHp:
                        CreateFixedUnit(maxHp: invalidValue);
                        break;
                    case OverrideStat.Attack:
                        CreateUnit(attackOverride: invalidValue);
                        break;
                    case OverrideStat.Defense:
                        CreateUnit(defenseOverride: invalidValue);
                        break;
                    case OverrideStat.Speed:
                        CreateUnit(speedOverride: invalidValue);
                        break;
                }
            });

            Assert.AreEqual(expectedParamName, ex.ParamName);
        }

        // ------------------------------------------------------------------
        // HP 变更、钳制与事件
        // ------------------------------------------------------------------

        [Test]
        public void TakeDamage_ReturnsAppliedDamage_AndReducesHp()
        {
            IAttribute unit = CreateFixedUnit(maxHp: 100);
            ICharacterBase character = (ICharacterBase)unit;

            int applied = unit.TakeDamage(30);

            Assert.AreEqual(30, applied);
            Assert.AreEqual(70, unit.CurrentHp);
            Assert.AreEqual(100, unit.MaxHp);
            Assert.IsTrue(unit.IsAlive);
            Assert.IsTrue(character.IsAlive);
        }

        [Test]
        public void TakeDamage_Overkill_ClampsCurrentHpToZero_AndReturnsActualDamage()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);

            int applied = attr.TakeDamage(250);

            Assert.AreEqual(100, applied, "实际扣血量应等于被扣除的当前生命值。");
            Assert.AreEqual(0, attr.CurrentHp, "超额伤害不得使 CurrentHp 为负。");
            Assert.IsFalse(attr.IsAlive);
        }

        [Test]
        public void TakeDamage_Zero_ReturnsZero_AndDoesNotRaiseHpChanged()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            ICharacterBase unit = (ICharacterBase)attr;
            int hpChangedCount = 0;
            unit.HpChanged += (self, prev, cur) => hpChangedCount++;

            int applied = attr.TakeDamage(0);

            Assert.AreEqual(0, applied);
            Assert.AreEqual(100, attr.CurrentHp);
            Assert.AreEqual(0, hpChangedCount);
        }

        [Test]
        public void TakeDamage_Negative_ThrowsArgumentOutOfRangeException()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);

            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(() => attr.TakeDamage(-1));

            Assert.AreEqual("finalDamage", ex.ParamName);
            Assert.AreEqual(100, attr.CurrentHp);
        }

        [Test]
        public void Heal_ReturnsActualHeal_AndClampsToMaxHp()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);

            Assert.AreEqual(40, attr.TakeDamage(40));
            Assert.AreEqual(60, attr.CurrentHp);

            Assert.AreEqual(25, attr.Heal(25), "常规治疗应返回实际治疗量。");
            Assert.AreEqual(85, attr.CurrentHp);

            Assert.AreEqual(15, attr.Heal(100), "超额治疗应被钳制到 MaxHp。");
            Assert.AreEqual(100, attr.CurrentHp);

            Assert.AreEqual(0, attr.Heal(10), "满血治疗实际回复量为 0。");
            Assert.AreEqual(100, attr.CurrentHp);
        }

        [Test]
        public void Heal_Negative_ThrowsArgumentOutOfRangeException()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            attr.TakeDamage(10);

            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(() => attr.Heal(-3));

            Assert.AreEqual("amount", ex.ParamName);
            Assert.AreEqual(90, attr.CurrentHp);
        }

        [Test]
        public void HpChanged_FiresOnlyOnActualChange_WithAccuratePreviousAndCurrent()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            ICharacterBase unit = (ICharacterBase)attr;
            List<Tuple<ICharacterBase, int, int>> events = new List<Tuple<ICharacterBase, int, int>>();

            unit.HpChanged += (self, previousHp, currentHp) =>
                events.Add(Tuple.Create(self, previousHp, currentHp));

            attr.TakeDamage(30); // 100 -> 70
            attr.TakeDamage(0);  // 无变化
            attr.Heal(10);       // 70 -> 80
            attr.Heal(20);       // 80 -> 100
            attr.Heal(50);       // 已满，无变化
            attr.TakeDamage(0);  // 无变化

            Assert.AreEqual(3, events.Count, "仅在 HP 实际变化时触发 HpChanged。");

            Assert.AreSame(unit, events[0].Item1);
            Assert.AreEqual(100, events[0].Item2);
            Assert.AreEqual(70, events[0].Item3);

            Assert.AreSame(unit, events[1].Item1);
            Assert.AreEqual(70, events[1].Item2);
            Assert.AreEqual(80, events[1].Item3);

            Assert.AreSame(unit, events[2].Item1);
            Assert.AreEqual(80, events[2].Item2);
            Assert.AreEqual(100, events[2].Item3);
        }

        [Test]
        public void Died_FiresExactlyOnce_WhenHpFirstReachesZero()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            ICharacterBase unit = (ICharacterBase)attr;
            int diedCount = 0;
            int hpChangedCount = 0;

            unit.Died += self =>
            {
                Assert.AreSame(unit, self);
                diedCount++;
            };
            unit.HpChanged += (self, prev, cur) => hpChangedCount++;

            attr.TakeDamage(40); // 100 -> 60
            Assert.AreEqual(0, diedCount, "未降到 0 时不应触发 Died。");

            attr.TakeDamage(60); // 60 -> 0
            Assert.AreEqual(1, diedCount, "首次从 >0 降为 0 应触发 1 次 Died。");
            Assert.IsFalse(attr.IsAlive);
            Assert.AreEqual(2, hpChangedCount);

            int repeatApplied = attr.TakeDamage(10);
            Assert.AreEqual(0, repeatApplied, "阵亡后再受伤应返回 0。");
            Assert.AreEqual(1, diedCount, "重复 TakeDamage 不应再次触发 Died。");
            Assert.AreEqual(2, hpChangedCount, "阵亡后 HP 无变化不应触发 HpChanged。");
            Assert.AreEqual(0, attr.CurrentHp);
        }

        [Test]
        public void Died_OverkillFromAlive_TriggersOnceWithHpChangedToZero()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 80);
            ICharacterBase unit = (ICharacterBase)attr;
            int diedCount = 0;
            int lastHpChangedPrevious = -1;
            int lastHpChangedCurrent = -1;

            unit.Died += _ => diedCount++;
            unit.HpChanged += (self, prev, cur) =>
            {
                lastHpChangedPrevious = prev;
                lastHpChangedCurrent = cur;
            };

            int applied = attr.TakeDamage(999);

            Assert.AreEqual(80, applied);
            Assert.AreEqual(0, lastHpChangedCurrent);
            Assert.AreEqual(80, lastHpChangedPrevious);
            Assert.AreEqual(1, diedCount);
        }

        [Test]
        public void DeadUnit_HealReturnsZero_AndDoesNotReviveOrRaiseEvents()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            ICharacterBase unit = (ICharacterBase)attr;
            attr.TakeDamage(100);

            int hpChangedCount = 0;
            int diedCount = 0;
            unit.HpChanged += (self, prev, cur) => hpChangedCount++;
            unit.Died += _ => diedCount++;

            int healed = attr.Heal(50);

            Assert.AreEqual(0, healed, "阵亡单位治疗不应回复生命。");
            Assert.AreEqual(0, attr.CurrentHp);
            Assert.IsFalse(attr.IsAlive);
            Assert.AreEqual(0, hpChangedCount);
            Assert.AreEqual(0, diedCount);
        }

        [Test]
        public void DeadUnit_TurnCallbacks_DoNotRaiseEvents()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100);
            ICharacterBase unit = (ICharacterBase)attr;
            attr.TakeDamage(100);

            int turnStartedCount = 0;
            int turnEndedCount = 0;
            unit.TurnStarted += _ => turnStartedCount++;
            unit.TurnEnded += _ => turnEndedCount++;

            unit.OnTurnStart();
            unit.OnTurnEnd();

            Assert.AreEqual(0, turnStartedCount, "阵亡单位不应触发 TurnStarted。");
            Assert.AreEqual(0, turnEndedCount, "阵亡单位不应触发 TurnEnded。");
        }

        [Test]
        public void AliveUnit_TurnCallbacks_RaiseEventsWithSelf()
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100);
            ICharacterBase startedSender = null;
            ICharacterBase endedSender = null;
            int turnStartedCount = 0;
            int turnEndedCount = 0;

            unit.TurnStarted += self =>
            {
                startedSender = self;
                turnStartedCount++;
            };
            unit.TurnEnded += self =>
            {
                endedSender = self;
                turnEndedCount++;
            };

            unit.OnTurnStart();
            unit.OnTurnEnd();

            Assert.AreEqual(1, turnStartedCount);
            Assert.AreEqual(1, turnEndedCount);
            Assert.AreSame(unit, startedSender);
            Assert.AreSame(unit, endedSender);
        }

        // ------------------------------------------------------------------
        // 站位变更与锁定
        // ------------------------------------------------------------------

        [Test]
        public void SetSlotIndex_WhenUnlocked_UpdatesSlotRowCol_AndRaisesSlotChanged()
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, slotIndex: 1);
            List<Tuple<ICharacterBase, int, int>> events = new List<Tuple<ICharacterBase, int, int>>();
            unit.SlotChanged += (self, previousSlot, currentSlot) =>
                events.Add(Tuple.Create(self, previousSlot, currentSlot));

            unit.SetSlotIndex(5);

            Assert.AreEqual(5, unit.SlotIndex);
            Assert.AreEqual(1, unit.Row);
            Assert.AreEqual(1, unit.Col);
            Assert.AreEqual(1, events.Count);
            Assert.AreSame(unit, events[0].Item1);
            Assert.AreEqual(1, events[0].Item2);
            Assert.AreEqual(5, events[0].Item3);
        }

        [Test]
        public void SetSlotIndex_SameValue_DoesNotRaiseSlotChanged()
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, slotIndex: 4);
            int slotChangedCount = 0;
            unit.SlotChanged += (self, previousSlot, currentSlot) => slotChangedCount++;

            unit.SetSlotIndex(4);

            Assert.AreEqual(4, unit.SlotIndex);
            Assert.AreEqual(0, slotChangedCount, "设置相同槽位不应触发 SlotChanged。");
        }

        [TestCase(0)]
        [TestCase(10)]
        public void SetSlotIndex_OutOfRange_ThrowsArgumentOutOfRangeException(int invalidSlot)
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, slotIndex: 2);
            int slotChangedCount = 0;
            unit.SlotChanged += (self, previousSlot, currentSlot) => slotChangedCount++;

            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(
                () => unit.SetSlotIndex(invalidSlot));

            Assert.AreEqual("slotIndex", ex.ParamName);
            Assert.AreEqual(2, unit.SlotIndex);
            Assert.AreEqual(0, slotChangedCount);
        }

        [Test]
        public void LockSlot_ThenSetSlotIndex_ThrowsInvalidOperationException()
        {
            ICharacterBase unit = CreateFixedUnit(maxHp: 100, slotIndex: 3);
            int slotChangedCount = 0;
            unit.SlotChanged += (self, previousSlot, currentSlot) => slotChangedCount++;

            unit.LockSlot();

            Assert.IsTrue(unit.IsSlotLocked);
            Assert.Throws<InvalidOperationException>(() => unit.SetSlotIndex(6));
            Assert.AreEqual(3, unit.SlotIndex);
            Assert.AreEqual(2, unit.Row, "槽位 3 在列主序下为上/中/下中的下排（Row=2）。");
            Assert.AreEqual(0, unit.Col, "槽位 3 在列主序下为前排（Col=0）。");
            Assert.AreEqual(0, slotChangedCount);
        }

        [Test]
        public void Cleanup_RemovesAllEventSubscriptions()
        {
            IAttribute attr = CreateFixedUnit(maxHp: 100, slotIndex: 1);
            ICharacterBase unit = (ICharacterBase)attr;

            int hpChangedCount = 0;
            int diedCount = 0;
            int turnStartedCount = 0;
            int turnEndedCount = 0;
            int slotChangedCount = 0;

            unit.HpChanged += (self, prev, cur) => hpChangedCount++;
            unit.Died += self => diedCount++;
            unit.TurnStarted += self => turnStartedCount++;
            unit.TurnEnded += self => turnEndedCount++;
            unit.SlotChanged += (self, prev, cur) => slotChangedCount++;

            unit.Cleanup();

            unit.OnTurnStart();
            unit.OnTurnEnd();
            unit.SetSlotIndex(2);
            attr.TakeDamage(50);
            attr.TakeDamage(60); // 触发阵亡
            unit.Cleanup();

            Assert.IsFalse(attr.IsAlive, "Cleanup 不应改变实体状态。");
            Assert.AreEqual(0, hpChangedCount, "Cleanup 后不应再触发 HpChanged。");
            Assert.AreEqual(0, diedCount, "Cleanup 后不应再触发 Died。");
            Assert.AreEqual(0, turnStartedCount, "Cleanup 后不应再触发 TurnStarted。");
            Assert.AreEqual(0, turnEndedCount, "Cleanup 后不应再触发 TurnEnded。");
            Assert.AreEqual(0, slotChangedCount, "Cleanup 后不应再触发 SlotChanged。");
        }

        // ------------------------------------------------------------------
        // 先手 SPD 求和模拟用例
        // ------------------------------------------------------------------

        [Test]
        public void FirstMoveSimulation_CountsOnlyAliveUnitSpeeds()
        {
            ICharacterBase playerAliveFast = CreateFixedUnit(maxHp: 100, speed: 10, teamSide: TeamSide.Player, slotIndex: 1, instanceId: "p1");
            ICharacterBase playerAliveSlow = CreateFixedUnit(maxHp: 100, speed: 5, teamSide: TeamSide.Player, slotIndex: 2, instanceId: "p2");
            ICharacterBase playerDeadHuge = CreateFixedUnit(maxHp: 100, speed: 999, teamSide: TeamSide.Player, slotIndex: 3, instanceId: "p3");
            ICharacterBase enemyAlive = CreateFixedUnit(maxHp: 100, speed: 10, teamSide: TeamSide.Enemy, slotIndex: 1, instanceId: "e1");
            ICharacterBase enemyDeadHuge = CreateFixedUnit(maxHp: 100, speed: 500, teamSide: TeamSide.Enemy, slotIndex: 2, instanceId: "e2");

            playerDeadHuge.TakeDamage(100);
            enemyDeadHuge.TakeDamage(100);

            Assert.IsFalse(playerDeadHuge.IsAlive);
            Assert.IsFalse(enemyDeadHuge.IsAlive);

            // 我方存活速度和 = 10 + 5 = 15；敌方存活速度和 = 10；阵亡单位（999/500）不计入。
            TeamSide first = DetermineFirstSide(new[]
            {
                playerAliveFast, playerAliveSlow, playerDeadHuge, enemyAlive, enemyDeadHuge
            });

            Assert.AreEqual(TeamSide.Player, first, "仅统计存活单位 Speed 之和，我方 15 > 敌方 10。");
        }

        [Test]
        public void FirstMoveSimulation_TieDefaultsToPlayer_EvenWithDeadEnemyBonuses()
        {
            ICharacterBase playerAlive = CreateFixedUnit(maxHp: 100, speed: 12, teamSide: TeamSide.Player, slotIndex: 1);
            ICharacterBase enemyAlive = CreateFixedUnit(maxHp: 100, speed: 12, teamSide: TeamSide.Enemy, slotIndex: 4);
            ICharacterBase enemyDead = CreateFixedUnit(maxHp: 100, speed: 50, teamSide: TeamSide.Enemy, slotIndex: 5);
            enemyDead.TakeDamage(100);

            // 双方存活速度和均为 12，阵亡的 50 不计入，相等时默认我方先手。
            TeamSide first = DetermineFirstSide(new[] { playerAlive, enemyAlive, enemyDead });

            Assert.AreEqual(TeamSide.Player, first, "速度和相等时默认我方先手。");
        }

        [Test]
        public void FirstMoveSimulation_EnemyHigherAliveSpeedSum_GetsFirstMove()
        {
            ICharacterBase playerAlive = CreateFixedUnit(maxHp: 100, speed: 8, teamSide: TeamSide.Player, slotIndex: 1);
            ICharacterBase playerDead = CreateFixedUnit(maxHp: 100, speed: 40, teamSide: TeamSide.Player, slotIndex: 2);
            ICharacterBase enemyAlive = CreateFixedUnit(maxHp: 100, speed: 9, teamSide: TeamSide.Enemy, slotIndex: 1);
            playerDead.TakeDamage(100);

            // 我方存活速度和 = 8（阵亡 40 不计入），敌方 = 9。
            TeamSide first = DetermineFirstSide(new[] { playerAlive, playerDead, enemyAlive });

            Assert.AreEqual(TeamSide.Enemy, first, "敌方存活速度和更高时应由敌方先手。");
        }

        [Test]
        public void FirstMoveSimulation_AllUnitsDead_TieDefaultsToPlayer()
        {
            ICharacterBase playerDead = CreateFixedUnit(maxHp: 100, speed: 20, teamSide: TeamSide.Player, slotIndex: 1);
            ICharacterBase enemyDead = CreateFixedUnit(maxHp: 100, speed: 30, teamSide: TeamSide.Enemy, slotIndex: 1);
            playerDead.TakeDamage(100);
            enemyDead.TakeDamage(100);

            TeamSide first = DetermineFirstSide(new[] { playerDead, enemyDead });

            Assert.AreEqual(TeamSide.Player, first, "双方均无存活单位时速度和相等，默认我方先手。");
        }
    }
}
