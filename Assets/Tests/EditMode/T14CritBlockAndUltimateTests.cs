using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T14 / T14.5 定向验收：暴击倍率（200% / +40% / 防暴压制）、净格挡三分支（格挡/破击 ×1.1/不触发）、
    /// 暴击与格挡/破击独立乘算、大招点数（+1 / 破击 +2 / 主攻 6 点、其他 4 点阈值及扣点）以及零值默认属性基线兼容。
    /// </summary>
    [TestFixture]
    public class T14CritBlockAndUltimateTests
    {
        private sealed class CountingRandomSource : IRandomSource
        {
            private readonly Queue<int> _values;
            public int CallCount { get; private set; }

            public CountingRandomSource(params int[] values)
            {
                _values = new Queue<int>(values);
            }

            public int NextInclusive(int min, int max)
            {
                CallCount++;
                if (_values.Count == 0)
                {
                    return min;
                }

                int next = _values.Dequeue();
                if (next < min) return min;
                if (next > max) return max;
                return next;
            }
        }

        private static CharacterBase CreateUnit(
            string id,
            RoleType role,
            TeamSide side,
            int slot,
            int hp = 500,
            int atk = 100,
            int def = 0,
            int spd = 10,
            double critRate = 0.0,
            double critResist = 0.0,
            double blockRate = 0.0,
            double pierceRate = 0.0,
            double critDamageBonus = 0.0,
            int? maxUltimatePointsOverride = null)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: null,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                critDamageBonus: critDamageBonus,
                maxUltimatePointsOverride: maxUltimatePointsOverride);
        }

        [Test]
        public void DefaultCritMultiplier_IsExactly200Percent()
        {
            Assert.AreEqual(2.0, EffectResolver.BaseCritMultiplier, 1e-12);
            Assert.AreEqual(0.5, EffectResolver.BlockDamageMultiplier, 1e-12);
            Assert.AreEqual(1.1, EffectResolver.PierceDamageMultiplier, 1e-12);

            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            var rng = new CountingRandomSource();
            DamageResolutionResult result = resolver.ResolveCombatDamage(attacker, defender, 100, rng);

            Assert.IsTrue(result.IsCrit);
            Assert.IsFalse(result.IsBlocked);
            Assert.IsFalse(result.IsPierced);
            Assert.AreEqual(2.0, result.CritMultiplier, 1e-9);
            Assert.AreEqual(1.0, result.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(2.0, result.NetMultiplier, 1e-9);
            Assert.AreEqual(200, result.FinalDamage);
            Assert.AreEqual(0, rng.CallCount);
            CollectionAssert.Contains(result.AppliedTags, "暴击");
        }

        [Test]
        public void CritDamageBonus40Percent_RaisesCritMultiplierTo240Percent_FromStatAndKeyword()
        {
            // 角色自带暴伤 +40% => 200% + 40% = 240%
            var attackerStat = CreateUnit("p_stat", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0, critDamageBonus: 0.40);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            DamageResolutionResult byStat = resolver.ResolveCombatDamage(attackerStat, defender, 100, new CountingRandomSource());

            Assert.IsTrue(byStat.IsCrit);
            Assert.AreEqual(2.40, byStat.CritMultiplier, 1e-9);
            Assert.AreEqual(2.40, byStat.NetMultiplier, 1e-9);
            Assert.AreEqual(240, byStat.FinalDamage);

            // 词条「暴伤提升-40」同样把基础 200% 叠到 240%
            var attackerKeyword = CreateUnit("p_kw", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0);
            resolver.AddKeywordEffect(KeywordEffectIds.CritDamageUp, "p_kw", 0.40);
            DamageResolutionResult byKeyword = resolver.ResolveCombatDamage(attackerKeyword, defender, 100, new CountingRandomSource());

            Assert.IsTrue(byKeyword.IsCrit);
            Assert.AreEqual(2.40, byKeyword.CritMultiplier, 1e-9);
            Assert.AreEqual(240, byKeyword.FinalDamage);
            CollectionAssert.Contains(byKeyword.AppliedTags, "暴伤提升");
        }

        [Test]
        public void CritRateMinusCritResist_NonPositive_NeverCrits_AndConsumesNoRng()
        {
            var resolver = new EffectResolver();

            // 相等边界：0.30 - 0.30 = 0 => 永不暴击
            var equalAttacker = CreateUnit("p_eq", RoleType.DPS, TeamSide.Player, 1, critRate: 0.30, critDamageBonus: 0.50);
            var equalDefender = CreateUnit("e_eq", RoleType.Tank, TeamSide.Enemy, 1, critResist: 0.30);
            var rngEqual = new CountingRandomSource(0);
            DamageResolutionResult equalResult = resolver.ResolveCombatDamage(equalAttacker, equalDefender, 100, rngEqual);

            Assert.IsFalse(equalResult.IsCrit);
            Assert.AreEqual(1.0, equalResult.CritMultiplier, 1e-9);
            Assert.AreEqual(100, equalResult.FinalDamage);
            Assert.AreEqual(0, rngEqual.CallCount);
            CollectionAssert.DoesNotContain(equalResult.AppliedTags, "暴击");

            // 防暴高于暴击：0.20 - 0.60 = -0.40 => 永不暴击，即使随机数为 0
            var lowerAttacker = CreateUnit("p_low", RoleType.DPS, TeamSide.Player, 1, critRate: 0.20);
            var highResistDefender = CreateUnit("e_high", RoleType.Tank, TeamSide.Enemy, 1, critResist: 0.60);
            var rngLower = new CountingRandomSource(0);
            DamageResolutionResult lowerResult = resolver.ResolveCombatDamage(lowerAttacker, highResistDefender, 100, rngLower);

            Assert.IsFalse(lowerResult.IsCrit);
            Assert.AreEqual(100, lowerResult.FinalDamage);
            Assert.AreEqual(0, rngLower.CallCount);

            // 100% 暴击被 100% 防暴完全抵消，也必须永不暴击
            var fullAttacker = CreateUnit("p_full", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0);
            var fullResistDefender = CreateUnit("e_full", RoleType.Tank, TeamSide.Enemy, 1, critResist: 1.0);
            var rngFull = new CountingRandomSource(0);
            DamageResolutionResult fullResult = resolver.ResolveCombatDamage(fullAttacker, fullResistDefender, 100, rngFull);

            Assert.IsFalse(fullResult.IsCrit);
            Assert.AreEqual(100, fullResult.FinalDamage);
            Assert.AreEqual(0, rngFull.CallCount);
        }

        [Test]
        public void NetBlockPositive_RollsBlockAtNetProbability_AndMultipliesBy050()
        {
            // netBlock = 0.60 - 0.10 = +0.50 => 50% 概率格挡（阈值 5000）
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, pierceRate: 0.10);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.60);
            var resolver = new EffectResolver();

            var rngBlock = new CountingRandomSource(4999);
            DamageResolutionResult blocked = resolver.ResolveCombatDamage(attacker, defender, 100, rngBlock);
            Assert.IsTrue(blocked.IsBlocked);
            Assert.IsFalse(blocked.IsPierced);
            Assert.IsFalse(blocked.IsCrit);
            Assert.AreEqual(0.5, blocked.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(50, blocked.FinalDamage);
            Assert.AreEqual(1, rngBlock.CallCount);
            CollectionAssert.Contains(blocked.AppliedTags, "格挡");
            CollectionAssert.DoesNotContain(blocked.AppliedTags, "破击");

            var rngNoBlock = new CountingRandomSource(5000);
            DamageResolutionResult normal = resolver.ResolveCombatDamage(attacker, defender, 100, rngNoBlock);
            Assert.IsFalse(normal.IsBlocked);
            Assert.IsFalse(normal.IsPierced);
            Assert.AreEqual(1.0, normal.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(100, normal.FinalDamage);
            Assert.AreEqual(1, rngNoBlock.CallCount);
            CollectionAssert.DoesNotContain(normal.AppliedTags, "格挡");
            CollectionAssert.DoesNotContain(normal.AppliedTags, "破击");
        }

        [Test]
        public void NetBlockNegative_RollsPierceAtAbsNetProbability_AndMultipliesBy110()
        {
            // netBlock = 0.10 - 0.50 = -0.40 => 40% 概率破击（阈值 4000）
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, pierceRate: 0.50);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.10);
            var resolver = new EffectResolver();

            var rngPierce = new CountingRandomSource(3999);
            DamageResolutionResult pierced = resolver.ResolveCombatDamage(attacker, defender, 100, rngPierce);
            Assert.IsTrue(pierced.IsPierced);
            Assert.IsFalse(pierced.IsBlocked);
            Assert.IsFalse(pierced.IsCrit);
            Assert.AreEqual(1.1, pierced.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(110, pierced.FinalDamage);
            Assert.AreEqual(1, rngPierce.CallCount);
            CollectionAssert.Contains(pierced.AppliedTags, "破击");
            CollectionAssert.DoesNotContain(pierced.AppliedTags, "格挡");

            var rngNoPierce = new CountingRandomSource(4000);
            DamageResolutionResult normal = resolver.ResolveCombatDamage(attacker, defender, 100, rngNoPierce);
            Assert.IsFalse(normal.IsBlocked);
            Assert.IsFalse(normal.IsPierced);
            Assert.AreEqual(1.0, normal.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(100, normal.FinalDamage);
            Assert.AreEqual(1, rngNoPierce.CallCount);
        }

        [Test]
        public void NetBlockZero_TriggersNeitherBlockNorPierce_AndConsumesNoRng()
        {
            var resolver = new EffectResolver();

            // 格挡率 == 破击率 => 净格挡为 0，不触发任何分支、不消耗随机源
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, pierceRate: 0.40);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.40);
            var rng = new CountingRandomSource(0);
            DamageResolutionResult result = resolver.ResolveCombatDamage(attacker, defender, 100, rng);

            Assert.IsFalse(result.IsBlocked);
            Assert.IsFalse(result.IsPierced);
            Assert.IsFalse(result.IsCrit);
            Assert.AreEqual(1.0, result.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(100, result.FinalDamage);
            Assert.AreEqual(0, rng.CallCount);
            CollectionAssert.DoesNotContain(result.AppliedTags, "格挡");
            CollectionAssert.DoesNotContain(result.AppliedTags, "破击");

            // 双方均为 0 时同样不触发、不消耗随机源
            var plainAttacker = CreateUnit("p2", RoleType.DPS, TeamSide.Player, 1);
            var plainDefender = CreateUnit("e2", RoleType.Tank, TeamSide.Enemy, 1);
            var rngPlain = new CountingRandomSource(0);
            DamageResolutionResult plain = resolver.ResolveCombatDamage(plainAttacker, plainDefender, 100, rngPlain);

            Assert.IsFalse(plain.IsBlocked);
            Assert.IsFalse(plain.IsPierced);
            Assert.AreEqual(100, plain.FinalDamage);
            Assert.AreEqual(0, rngPlain.CallCount);
        }

        [Test]
        public void CritAndBlock_AreIndependentMultipliers_240Times050Equals120()
        {
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0, critDamageBonus: 0.40);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 1.0);

            var resolver = new EffectResolver();
            var rng = new CountingRandomSource();
            DamageResolutionResult result = resolver.ResolveCombatDamage(attacker, defender, 100, rng);

            Assert.IsTrue(result.IsCrit);
            Assert.IsTrue(result.IsBlocked);
            Assert.IsFalse(result.IsPierced);
            Assert.AreEqual(2.40, result.CritMultiplier, 1e-9);
            Assert.AreEqual(0.50, result.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(1.20, result.NetMultiplier, 1e-9);
            Assert.AreEqual(120, result.FinalDamage);
            Assert.AreEqual(0, rng.CallCount);
            CollectionAssert.Contains(result.AppliedTags, "暴击");
            CollectionAssert.Contains(result.AppliedTags, "格挡");
            CollectionAssert.DoesNotContain(result.AppliedTags, "破击");
        }

        [Test]
        public void CritAndPierce_AreIndependentMultipliers_240Times110Equals264()
        {
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0, pierceRate: 1.0, critDamageBonus: 0.40);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.0);

            var resolver = new EffectResolver();
            var rng = new CountingRandomSource();
            DamageResolutionResult result = resolver.ResolveCombatDamage(attacker, defender, 100, rng);

            Assert.IsTrue(result.IsCrit);
            Assert.IsTrue(result.IsPierced);
            Assert.IsFalse(result.IsBlocked);
            Assert.AreEqual(2.40, result.CritMultiplier, 1e-9);
            Assert.AreEqual(1.10, result.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(2.64, result.NetMultiplier, 1e-9);
            Assert.AreEqual(264, result.FinalDamage);
            Assert.AreEqual(0, rng.CallCount);
            CollectionAssert.Contains(result.AppliedTags, "暴击");
            CollectionAssert.Contains(result.AppliedTags, "破击");
            CollectionAssert.DoesNotContain(result.AppliedTags, "格挡");
        }

        [Test]
        public void CharacterBase_UltimateThresholdByRole_AndPointArithmetic()
        {
            // 主攻 DPS 需要 6 点
            var dps = CreateUnit("dps", RoleType.DPS, TeamSide.Player, 1);
            Assert.AreEqual(6, dps.MaxUltimatePoints);
            Assert.AreEqual(1, dps.GainUltimatePoints(1));
            Assert.AreEqual(1, dps.CurrentUltimatePoints);
            Assert.AreEqual(2, dps.GainUltimatePoints(2));
            Assert.AreEqual(3, dps.CurrentUltimatePoints);
            Assert.IsFalse(dps.IsUltimateReady);
            Assert.IsFalse(dps.TryConsumeUltimatePoints());
            Assert.AreEqual(3, dps.CurrentUltimatePoints, "未就绪时不得扣点");

            Assert.AreEqual(2, dps.GainUltimatePoints(2));
            Assert.AreEqual(5, dps.CurrentUltimatePoints);
            Assert.IsFalse(dps.IsUltimateReady);

            // 上限钳制：5 + 2 只能增加 1 点到 6，不得溢出
            Assert.AreEqual(1, dps.GainUltimatePoints(2));
            Assert.AreEqual(6, dps.CurrentUltimatePoints);
            Assert.AreEqual(0, dps.GainUltimatePoints(1), "已达主攻 6 点上限后不得继续溢出");
            Assert.IsTrue(dps.IsUltimateReady);
            Assert.IsTrue(dps.TryConsumeUltimatePoints());
            Assert.AreEqual(0, dps.CurrentUltimatePoints);
            Assert.IsFalse(dps.IsUltimateReady);
            Assert.AreEqual(6, dps.GainUltimatePoints(99), "单次大额加点也应钳制在 6 点");

            // T16 职业上限：均衡 5 / 坦克 5 / 速攻 4
            foreach ((RoleType role, int cap) in new[]
            {
                (RoleType.Balanced, 5),
                (RoleType.Tank, 5),
                (RoleType.Speedster, 4)
            })
            {
                var unit = CreateUnit("u_" + role, role, TeamSide.Player, 1);
                Assert.AreEqual(cap, unit.MaxUltimatePoints, role.ToString());
                Assert.AreEqual(2, unit.GainUltimatePoints(2), role.ToString());
                Assert.IsFalse(unit.IsUltimateReady, role.ToString());
                Assert.IsFalse(unit.TryConsumeUltimatePoints(), role.ToString());
                Assert.AreEqual(2, unit.CurrentUltimatePoints, role.ToString());
                Assert.AreEqual(1, unit.GainUltimatePoints(1), role.ToString());
                Assert.AreEqual(3, unit.CurrentUltimatePoints, role.ToString());
                Assert.IsFalse(unit.IsUltimateReady, role.ToString());
                Assert.AreEqual(cap - 3, unit.GainUltimatePoints(cap - 3), role.ToString());
                Assert.AreEqual(cap, unit.CurrentUltimatePoints, role.ToString());
                Assert.AreEqual(0, unit.GainUltimatePoints(2), role + " 达上限后不得溢出");
                Assert.IsTrue(unit.IsUltimateReady, role.ToString());
                Assert.IsTrue(unit.TryConsumeUltimatePoints(), role.ToString());
                Assert.AreEqual(0, unit.CurrentUltimatePoints, role.ToString());

                Assert.AreEqual(cap, unit.GainUltimatePoints(99), role + " 单次大额加点应钳制在上限");
                Assert.AreEqual(cap, unit.CurrentUltimatePoints, role.ToString());
            }
        }

        [Test]
        public void BattlePipeline_NormalHit_GrantsOnePointToActorAndOneToLivingTarget()
        {
            var player = CreateUnit("p1", RoleType.Balanced, TeamSide.Player, 1, hp: 500, atk: 50, def: 0, spd: 20);
            var enemy = CreateUnit("e1", RoleType.Balanced, TeamSide.Enemy, 1, hp: 500, atk: 10, def: 0, spd: 10);

            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: false);
            pipeline.Initialize(new[] { player }, new[] { enemy });

            // 第 1 轮：双方各出手 1 次（+1）且各受击 1 次（T16 受击 +1）=> 各 2 点
            pipeline.StepRound();
            Assert.AreEqual(2, player.CurrentUltimatePoints);
            Assert.AreEqual(2, enemy.CurrentUltimatePoints);
            Assert.IsFalse(pipeline.ActionLog[0].IsUltimate);
            Assert.IsFalse(pipeline.ActionLog[0].IsPierced);
            Assert.AreEqual(50, pipeline.ActionLog[0].ActualDamage);

            pipeline.StepRound();
            Assert.AreEqual(4, player.CurrentUltimatePoints);
            Assert.AreEqual(4, enemy.CurrentUltimatePoints);
        }

        [Test]
        public void BattlePipeline_PierceHit_GrantsTwoPointsPlusTargetHitPoint()
        {
            var piercer = CreateUnit(
                "p_pierce", RoleType.Balanced, TeamSide.Player, 1,
                hp: 500, atk: 50, def: 0, spd: 20, pierceRate: 1.0);
            var target = CreateUnit(
                "e_dummy", RoleType.Tank, TeamSide.Enemy, 1,
                hp: 500, atk: 10, def: 0, spd: 10, blockRate: 0.0);

            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: false);
            pipeline.Initialize(new[] { piercer }, new[] { target });
            pipeline.StepRound();

            BattleActionRecord hit = pipeline.ActionLog[0];
            Assert.IsTrue(hit.IsPierced);
            Assert.AreEqual(55, hit.ActualDamage); // 50 * 1.1
            Assert.AreEqual(3, piercer.CurrentUltimatePoints, "破击命中 +2（普攻 1 + 破击额外 1），随后受击 +1 共 3 点");
            Assert.AreEqual(2, target.CurrentUltimatePoints, "受击 +1 后自身出手 +1 共 2 点");
            Assert.IsFalse(piercer.IsUltimateReady, "均衡 5 点上限仅 3 点不应就绪");
            Assert.IsFalse(target.IsUltimateReady, "坦克 5 点上限仅 2 点不应就绪");
        }

        [Test]
        public void BattlePipeline_DpsUltimate_RequiresSixPoints_ConsumesAllPoints_AndBlocksUltGain()
        {
            var dps = CreateUnit("p_dps", RoleType.DPS, TeamSide.Player, 1, hp: 500, atk: 10, def: 0, spd: 20);
            var enemy = CreateUnit(
                "e_dummy", RoleType.DPS, TeamSide.Enemy, 1,
                hp: 500, atk: 1, def: 0, spd: 5, maxUltimatePointsOverride: 99);

            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: true);
            pipeline.Initialize(new[] { dps }, new[] { enemy });

            // T16：每轮 DPS 出手 +1 且被敌方命中 +1 => 每轮 +2；第 1~3 轮结束为 2 / 4 / 6 点
            int[] expectedPoints = { 2, 4, 6 };
            for (int i = 0; i < expectedPoints.Length; i++)
            {
                pipeline.StepRound();
                Assert.AreEqual(expectedPoints[i], dps.CurrentUltimatePoints, $"Round {i + 1} points");
                Assert.AreEqual(i >= 2, dps.IsUltimateReady, $"Round {i + 1} ready state");
                Assert.IsFalse(pipeline.ActionLog[i * 2].IsUltimate, $"Round {i + 1} should be normal attack");
                Assert.AreEqual(10, pipeline.ActionLog[i * 2].ActualDamage);
            }

            Assert.IsTrue(dps.IsUltimateReady);

            // 第 4 回合：消耗全部 6 点释放大招（10 * 1.5 = 15），本次出手不再获得点数；
            // 同轮被敌方命中仍按 T16 受击 +1，因此回合结束恰好 1 点。
            pipeline.StepRound();
            BattleActionRecord ultRecord = pipeline.ActionLog[6];
            Assert.IsTrue(ultRecord.IsUltimate);
            Assert.AreEqual(15, ultRecord.ActualDamage);
            CollectionAssert.Contains(ultRecord.TriggerTags, "大招");
            Assert.AreEqual(1, dps.CurrentUltimatePoints, "释放大招后清零点数，仅保留同轮受击 +1");
            Assert.IsFalse(dps.IsUltimateReady);

            // 第 5 回合：恢复普攻，出手 +1 且受击 +1 => 1 + 1 + 1 = 3
            pipeline.StepRound();
            BattleActionRecord nextRecord = pipeline.ActionLog[8];
            Assert.IsFalse(nextRecord.IsUltimate);
            Assert.AreEqual(10, nextRecord.ActualDamage);
            Assert.AreEqual(3, dps.CurrentUltimatePoints);
        }

        [TestCase(RoleType.Tank, 5)]
        [TestCase(RoleType.Balanced, 5)]
        [TestCase(RoleType.Speedster, 4)]
        public void BattlePipeline_NonDpsUltimate_RequiresRoleCapPoints_AndConsumesAllPoints(RoleType role, int cap)
        {
            var unit = CreateUnit("p_non_dps", role, TeamSide.Player, 1, hp: 500, atk: 10, def: 0, spd: 20);
            var enemy = CreateUnit(
                "e_dummy", RoleType.Tank, TeamSide.Enemy, 1,
                hp: 500, atk: 1, def: 0, spd: 5, maxUltimatePointsOverride: 99);

            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: true);
            pipeline.Initialize(new[] { unit }, new[] { enemy });

            Assert.AreEqual(cap, unit.MaxUltimatePoints, role.ToString());

            // T16：1v1 每轮双方各出手 +1 且受击 +1，我方按每轮 +2 累积至上限
            int readyRound = (cap + 1) / 2;
            for (int round = 1; round <= readyRound; round++)
            {
                pipeline.StepRound();
                int expectedPoints = Math.Min(round * 2, cap);
                Assert.AreEqual(expectedPoints, unit.CurrentUltimatePoints, $"{role} Round {round} points");
                Assert.AreEqual(round >= readyRound, unit.IsUltimateReady, $"{role} Round {round} ready state");
                Assert.IsFalse(pipeline.ActionLog[(round - 1) * 2].IsUltimate, $"{role} Round {round} normal");
                Assert.AreEqual(10, pipeline.ActionLog[(round - 1) * 2].ActualDamage);
            }

            Assert.IsTrue(unit.IsUltimateReady, role.ToString());

            // 下一回合消耗全部点数释放大招，回合结束仅剩同轮受击 +1
            pipeline.StepRound();
            BattleActionRecord ultRecord = pipeline.ActionLog[readyRound * 2];
            Assert.IsTrue(ultRecord.IsUltimate, role.ToString());
            Assert.AreEqual(15, ultRecord.ActualDamage, role.ToString());
            CollectionAssert.Contains(ultRecord.TriggerTags, "大招");
            Assert.AreEqual(1, unit.CurrentUltimatePoints, $"{role} 释放大招后仅保留同轮受击 +1");
            Assert.IsFalse(unit.IsUltimateReady, role.ToString());

            // 再下一回合：恢复普攻，出手 +1 且受击 +1 => 3 点
            pipeline.StepRound();
            Assert.IsFalse(pipeline.ActionLog[(readyRound + 1) * 2].IsUltimate, role.ToString());
            Assert.AreEqual(3, unit.CurrentUltimatePoints, role.ToString());
        }

        [Test]
        public void BattlePipeline_AllZeroNewAttributes_MatchesLegacyBaselineBitForBit()
        {
            CharacterBase[] CreateTeam()
            {
                return new[]
                {
                    CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, hp: 300, atk: 50, def: 5, spd: 20),
                    CreateUnit("p2", RoleType.Balanced, TeamSide.Player, 2, hp: 250, atk: 30, def: 8, spd: 12),
                    CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, hp: 320, atk: 40, def: 6, spd: 15),
                    CreateUnit("e2", RoleType.Speedster, TeamSide.Enemy, 2, hp: 220, atk: 25, def: 4, spd: 8)
                };
            }

            CharacterBase[] legacyUnits = CreateTeam();
            var legacyPipeline = new BattlePipeline();
            legacyPipeline.Initialize(new[] { legacyUnits[0], legacyUnits[1] }, new[] { legacyUnits[2], legacyUnits[3] });
            BattleResult legacyResult = legacyPipeline.RunToEnd();

            CharacterBase[] newUnits = CreateTeam();
            var rng = new CountingRandomSource(0, 0, 0, 0, 0, 0, 0, 0);
            var newPipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, rng, null, enableAutoUltimate: false);
            newPipeline.Initialize(new[] { newUnits[0], newUnits[1] }, new[] { newUnits[2], newUnits[3] });
            BattleResult newResult = newPipeline.RunToEnd();

            Assert.AreEqual(0, rng.CallCount, "所有新属性为 0 时不应消耗任何随机判定");
            Assert.AreEqual(legacyResult.Outcome, newResult.Outcome);
            Assert.AreEqual(legacyResult.FirstMover, newResult.FirstMover);
            Assert.AreEqual(legacyResult.TotalRounds, newResult.TotalRounds);
            Assert.AreEqual(legacyResult.PlayerTurns, newResult.PlayerTurns);
            Assert.AreEqual(legacyResult.EnemyTurns, newResult.EnemyTurns);
            Assert.AreEqual(legacyResult.ActionLog.Count, newResult.ActionLog.Count);
            Assert.AreEqual(legacyResult.CombatEvents.Count, newResult.CombatEvents.Count);

            for (int i = 0; i < legacyUnits.Length; i++)
            {
                Assert.AreEqual(legacyUnits[i].CurrentHp, newUnits[i].CurrentHp, $"Unit {i} HP");
                Assert.AreEqual(legacyUnits[i].CurrentUltimatePoints, newUnits[i].CurrentUltimatePoints, $"Unit {i} ult points");
            }

            for (int i = 0; i < legacyResult.ActionLog.Count; i++)
            {
                BattleActionRecord a = legacyResult.ActionLog[i];
                BattleActionRecord b = newResult.ActionLog[i];
                Assert.AreEqual(a.RoundIndex, b.RoundIndex);
                Assert.AreEqual(a.TurnSequenceInRound, b.TurnSequenceInRound);
                Assert.AreEqual(a.FirstMover, b.FirstMover);
                Assert.AreEqual(a.ActorTeam, b.ActorTeam);
                Assert.AreEqual(a.ActorId, b.ActorId);
                Assert.AreEqual(a.ActorSlot, b.ActorSlot);
                Assert.AreEqual(a.TargetSide, b.TargetSide);
                Assert.AreEqual(a.TargetId, b.TargetId);
                Assert.AreEqual(a.TargetSlot, b.TargetSlot);
                Assert.AreEqual(a.EventKind, b.EventKind);
                Assert.AreEqual(a.RawDamage, b.RawDamage);
                Assert.AreEqual(a.ActualDamage, b.ActualDamage);
                Assert.AreEqual(a.TargetRemainingHp, b.TargetRemainingHp);
                Assert.AreEqual(a.TargetMaxHp, b.TargetMaxHp);
                Assert.AreEqual(a.TargetDefeated, b.TargetDefeated);
                CollectionAssert.AreEqual(a.TriggerTags, b.TriggerTags);

                Assert.IsFalse(b.IsCrit);
                Assert.IsFalse(b.IsBlocked);
                Assert.IsFalse(b.IsPierced);
                Assert.IsFalse(b.IsUltimate);
            }

            for (int i = 0; i < legacyResult.CombatEvents.Count; i++)
            {
                BattleCombatEvent a = legacyResult.CombatEvents[i];
                BattleCombatEvent b = newResult.CombatEvents[i];
                Assert.AreEqual(a.EventKind, b.EventKind);
                Assert.AreEqual(a.AttackerId, b.AttackerId);
                Assert.AreEqual(a.TargetId, b.TargetId);
                Assert.AreEqual(a.RawAmount, b.RawAmount);
                Assert.AreEqual(a.FinalAmount, b.FinalAmount);
                Assert.AreEqual(a.RemainingHp, b.RemainingHp);
                CollectionAssert.AreEqual(a.TriggerTags, b.TriggerTags);
                Assert.IsFalse(b.IsCrit);
                Assert.IsFalse(b.IsBlocked);
                Assert.IsFalse(b.IsPierced);
                Assert.IsFalse(b.IsUltimate);
            }
        }
    }
}
