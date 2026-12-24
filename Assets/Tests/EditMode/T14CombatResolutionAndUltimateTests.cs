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
    /// T14 战斗属性扩展、暴击/格挡/破击独立判定管线与大招点数机制 EditMode 单元测试。
    /// </summary>
    [TestFixture]
    public class T14CombatResolutionAndUltimateTests
    {
        private sealed class SequenceRandomSource : IRandomSource
        {
            private readonly Queue<int> _values;
            public int CallCount { get; private set; }

            public SequenceRandomSource(params int[] values)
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

        private sealed class RecordingUltimateHook : IBattleUltimateHook
        {
            private readonly double _multiplier;
            public int TriggerChecks { get; private set; }
            public int ResolvedCount { get; private set; }
            public int LastDamage { get; private set; }

            public RecordingUltimateHook(double multiplier = 2.0)
            {
                _multiplier = multiplier;
            }

            public bool ShouldTriggerUltimate(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover)
            {
                TriggerChecks++;
                return actor.IsUltimateReady;
            }

            public double GetUltimateDamageMultiplier(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover)
            {
                return _multiplier;
            }

            public void OnUltimateResolved(
                ICharacterBase actor,
                ICharacterBase target,
                int roundIndex,
                int turnIndex,
                TeamSide firstMover,
                int actualDamage,
                Action<BattleCombatEvent> emitEvent)
            {
                ResolvedCount++;
                LastDamage = actualDamage;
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
        public void CharacterBase_DefaultCombatRatesAreZero_AndMaxUltimatePointsFollowRole()
        {
            var dps = CreateUnit("dps", RoleType.DPS, TeamSide.Player, 1);
            var tank = CreateUnit("tank", RoleType.Tank, TeamSide.Player, 2);
            var balanced = CreateUnit("bal", RoleType.Balanced, TeamSide.Player, 3);
            var speedster = CreateUnit("spd", RoleType.Speedster, TeamSide.Player, 4);

            Assert.AreEqual(0.0, dps.CritRate, 1e-9);
            Assert.AreEqual(0.0, dps.CritResist, 1e-9);
            Assert.AreEqual(0.0, dps.BlockRate, 1e-9);
            Assert.AreEqual(0.0, dps.PierceRate, 1e-9);
            Assert.AreEqual(0.0, dps.CritDamageBonus, 1e-9);

            Assert.AreEqual(0, dps.CurrentUltimatePoints);
            Assert.AreEqual(4, dps.MaxUltimatePoints);
            Assert.IsFalse(dps.IsUltimateReady);

            Assert.AreEqual(3, tank.MaxUltimatePoints);
            Assert.AreEqual(3, balanced.MaxUltimatePoints);
            Assert.AreEqual(3, speedster.MaxUltimatePoints);
        }

        [Test]
        public void CharacterBase_RejectsNegativeOrNonFiniteCombatRates()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, critRate: -0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, critResist: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, blockRate: double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, pierceRate: -0.01));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, critDamageBonus: -0.5));
            Assert.Throws<ArgumentOutOfRangeException>(() => CreateUnit("u", RoleType.DPS, TeamSide.Player, 1, maxUltimatePointsOverride: 0));
        }

        [Test]
        public void KeywordCatalog_ContainsCritDmgUp_WithExplicitNumericExample()
        {
            Assert.IsTrue(KeywordCatalog.Default.TryGetById(KeywordEffectIds.CritDamageUp, out KeywordDefinition def));
            Assert.AreEqual("暴伤提升", def.DisplayName);
            Assert.AreEqual(KeywordCategory.Attack, def.Category);
            Assert.IsTrue(def.IsStackable);
            StringAssert.Contains("200%", def.ShortDescription);
            StringAssert.Contains("暴伤提升-50", def.ShortDescription);
        }

        [Test]
        public void EffectResolver_CritRoll_AppliesBase200PlusUnitBonusPlusEffectBonus()
        {
            // critChance = 0.8 - 0.3 = 0.5 -> threshold 5000
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 0.8, critDamageBonus: 0.3);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, critResist: 0.3);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.CritDamageUp, "p1", 0.25, stacks: 2); // +0.50

            // roll 4999 < 5000 => crit! multiplier = 2.0 + 0.3 + 0.5 = 2.8 => 100 * 2.8 = 280
            var rngHit = new SequenceRandomSource(4999);
            DamageResolutionResult hit = resolver.ResolveCombatDamage(attacker, defender, 100, rngHit);
            Assert.IsTrue(hit.IsCrit);
            Assert.IsFalse(hit.IsBlocked);
            Assert.IsFalse(hit.IsPierced);
            Assert.AreEqual(2.8, hit.CritMultiplier, 1e-9);
            Assert.AreEqual(280, hit.FinalDamage);
            CollectionAssert.Contains(hit.AppliedTags, "暴击");
            CollectionAssert.Contains(hit.AppliedTags, "暴伤提升");

            // roll 5000 >= 5000 => no crit => 100
            var rngMiss = new SequenceRandomSource(5000);
            DamageResolutionResult miss = resolver.ResolveCombatDamage(attacker, defender, 100, rngMiss);
            Assert.IsFalse(miss.IsCrit);
            Assert.AreEqual(1.0, miss.CritMultiplier, 1e-9);
            Assert.AreEqual(100, miss.FinalDamage);
        }

        [Test]
        public void EffectResolver_BlockAndPierce_FollowNetBlockSign_AndAreMutuallyExclusive()
        {
            // netBlock = 0.6 - 0.2 = +0.4 => Block chance 40% (x0.5)
            var attacker1 = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, pierceRate: 0.2);
            var defender1 = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.6);

            var resolver = new EffectResolver();
            DamageResolutionResult blocked = resolver.ResolveCombatDamage(attacker1, defender1, 100, new SequenceRandomSource(3999));
            Assert.IsFalse(blocked.IsCrit);
            Assert.IsTrue(blocked.IsBlocked);
            Assert.IsFalse(blocked.IsPierced);
            Assert.AreEqual(0.5, blocked.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(50, blocked.FinalDamage);
            CollectionAssert.Contains(blocked.AppliedTags, "格挡");

            // netBlock = 0.1 - 0.5 = -0.4 => Pierce chance 40% (x1.2)
            var attacker2 = CreateUnit("p2", RoleType.DPS, TeamSide.Player, 1, pierceRate: 0.5);
            var defender2 = CreateUnit("e2", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.1);

            DamageResolutionResult pierced = resolver.ResolveCombatDamage(attacker2, defender2, 100, new SequenceRandomSource(3999));
            Assert.IsFalse(pierced.IsCrit);
            Assert.IsFalse(pierced.IsBlocked);
            Assert.IsTrue(pierced.IsPierced);
            Assert.AreEqual(1.2, pierced.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(120, pierced.FinalDamage);
            CollectionAssert.Contains(pierced.AppliedTags, "破击");
        }

        [Test]
        public void EffectResolver_CombinesT13ZonesWithIndependentCritAndBlockOrPierce()
        {
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 1.0, pierceRate: 1.0, critDamageBonus: 0.5);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.0);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.50);        // Outgoing 1.5
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 0.20);   // Incoming 1.2
            // T13 net = 1.5 * 1.2 = 1.8
            // Crit = 2.0 + 0.5 = 2.5
            // Pierce = 1.2
            // Total = 100 * 1.8 * 2.5 * 1.2 = 540
            var rng = new SequenceRandomSource();
            DamageResolutionResult result = resolver.ResolveCombatDamage(attacker, defender, 100, rng);

            Assert.AreEqual(0, rng.CallCount, "100% probabilities should not need to consume RNG.");
            Assert.IsTrue(result.IsCrit);
            Assert.IsFalse(result.IsBlocked);
            Assert.IsTrue(result.IsPierced);
            Assert.AreEqual(540, result.FinalDamage);
        }

        [Test]
        public void BattlePipeline_DefaultZeroRates_ConsumeZeroRng_AndRecordFlagsFalse()
        {
            var player = CreateUnit("p1", RoleType.Balanced, TeamSide.Player, 1, hp: 200, atk: 50, def: 10, spd: 20);
            var enemy = CreateUnit("e1", RoleType.Balanced, TeamSide.Enemy, 1, hp: 200, atk: 30, def: 10, spd: 10);

            var rng = new SequenceRandomSource(0, 0, 0, 0);
            var pipeline = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: rng,
                ultimateHook: null,
                enableAutoUltimate: false);

            pipeline.Initialize(new[] { player }, new[] { enemy });
            pipeline.StepRound();

            Assert.AreEqual(0, rng.CallCount);
            Assert.AreEqual(2, pipeline.ActionLog.Count);
            Assert.IsFalse(pipeline.ActionLog[0].IsCrit);
            Assert.IsFalse(pipeline.ActionLog[0].IsBlocked);
            Assert.IsFalse(pipeline.ActionLog[0].IsPierced);
            Assert.IsFalse(pipeline.ActionLog[0].IsUltimate);
            Assert.AreEqual(40, pipeline.ActionLog[0].ActualDamage);
            Assert.AreEqual(1, player.CurrentUltimatePoints);
            Assert.AreEqual(1, enemy.CurrentUltimatePoints);
        }

        [Test]
        public void BattlePipeline_PierceGrantsBonusUltimatePoint_AndDeterministicRngIsReproducible()
        {
            BattleResult RunOnce()
            {
                var p = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, hp: 600, atk: 40, def: 0, spd: 20, critRate: 0.45, pierceRate: 0.55);
                var e = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, hp: 600, atk: 30, def: 0, spd: 10, critResist: 0.10, blockRate: 0.20);

                var pipeline = new BattlePipeline(
                    config: GameConfig.Default,
                    targetSelector: null,
                    damageCalculator: null,
                    buffHook: null,
                    effectResolver: new EffectResolver(),
                    randomSource: new SeededRandomSource(202604),
                    ultimateHook: null,
                    enableAutoUltimate: false);

                pipeline.Initialize(new[] { p }, new[] { e });
                return pipeline.RunToEnd();
            }

            BattleResult r1 = RunOnce();
            BattleResult r2 = RunOnce();

            Assert.AreEqual(r1.Outcome, r2.Outcome);
            Assert.AreEqual(r1.ActionLog.Count, r2.ActionLog.Count);
            for (int i = 0; i < r1.ActionLog.Count; i++)
            {
                Assert.AreEqual(r1.ActionLog[i].ActualDamage, r2.ActionLog[i].ActualDamage);
                Assert.AreEqual(r1.ActionLog[i].IsCrit, r2.ActionLog[i].IsCrit);
                Assert.AreEqual(r1.ActionLog[i].IsBlocked, r2.ActionLog[i].IsBlocked);
                Assert.AreEqual(r1.ActionLog[i].IsPierced, r2.ActionLog[i].IsPierced);
            }

            // Verify 100% pierce gives +2 ultimate points on a single normal attack
            var piercer = CreateUnit("p_pierce", RoleType.DPS, TeamSide.Player, 1, hp: 500, atk: 50, def: 0, spd: 20, pierceRate: 1.0);
            var target = CreateUnit("e_dummy", RoleType.Tank, TeamSide.Enemy, 1, hp: 500, atk: 10, def: 0, spd: 10, blockRate: 0.0);
            var singleRoundPipeline = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(1),
                ultimateHook: null,
                enableAutoUltimate: false);
            singleRoundPipeline.Initialize(new[] { piercer }, new[] { target });
            singleRoundPipeline.StepRound();

            Assert.IsTrue(singleRoundPipeline.ActionLog[0].IsPierced);
            Assert.AreEqual(60, singleRoundPipeline.ActionLog[0].ActualDamage); // 50 * 1.2
            Assert.AreEqual(2, piercer.CurrentUltimatePoints);
            Assert.IsFalse(piercer.IsUltimateReady); // DPS requires 4
        }

        [Test]
        public void BattlePipeline_UltimateHook_TriggersWhenReady_ConsumesPoints_AndAppliesMultiplier()
        {
            // Tank needs 3 points to be ready; DPS enemy needs 4 points
            var tank = CreateUnit("p_tank", RoleType.Tank, TeamSide.Player, 1, hp: 1000, atk: 50, def: 0, spd: 20);
            var enemy = CreateUnit("e_dps", RoleType.DPS, TeamSide.Enemy, 1, hp: 1000, atk: 10, def: 0, spd: 10);
            var hook = new RecordingUltimateHook(multiplier: 2.0);

            var pipeline = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(7),
                ultimateHook: hook,
                enableAutoUltimate: true);

            pipeline.Initialize(new[] { tank }, new[] { enemy });

            // Rounds 1-3: normal attacks, tank accumulates 1 -> 2 -> 3 (Ready!), enemy DPS accumulates 1 -> 2 -> 3 (not ready yet)
            pipeline.StepRound();
            Assert.AreEqual(1, tank.CurrentUltimatePoints);
            Assert.IsFalse(tank.IsUltimateReady);

            pipeline.StepRound();
            Assert.AreEqual(2, tank.CurrentUltimatePoints);
            Assert.IsFalse(tank.IsUltimateReady);

            pipeline.StepRound();
            Assert.AreEqual(3, tank.CurrentUltimatePoints);
            Assert.IsTrue(tank.IsUltimateReady);
            Assert.AreEqual(3, enemy.CurrentUltimatePoints);
            Assert.IsFalse(enemy.IsUltimateReady);
            Assert.AreEqual(0, hook.ResolvedCount);

            // Round 4: tank triggers ultimate (50 * 2.0 = 100), points consumed back to 0; enemy DPS attacks normally and hits 4/4 (Ready)
            pipeline.StepRound();
            BattleActionRecord tankUltRecord = pipeline.ActionLog[6]; // 2 actions per round -> index 6 is round 4 player turn
            BattleActionRecord enemyNormalRecord = pipeline.ActionLog[7];
            Assert.IsTrue(tankUltRecord.IsUltimate);
            Assert.AreEqual(100, tankUltRecord.ActualDamage);
            CollectionAssert.Contains(tankUltRecord.TriggerTags, "大招");
            Assert.AreEqual(0, tank.CurrentUltimatePoints);
            Assert.IsFalse(tank.IsUltimateReady);
            Assert.IsFalse(enemyNormalRecord.IsUltimate);
            Assert.AreEqual(4, enemy.CurrentUltimatePoints);
            Assert.IsTrue(enemy.IsUltimateReady);
            Assert.AreEqual(1, hook.ResolvedCount);
            Assert.AreEqual(100, hook.LastDamage);
        }
    }
}
