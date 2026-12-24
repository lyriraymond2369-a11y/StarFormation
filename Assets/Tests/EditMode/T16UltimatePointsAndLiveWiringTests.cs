using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T16 大招点数与实战接线 EditMode 专项验收：
    /// 1) 四职业大招上限精确校验（主攻 6 / 均衡 5 / 坦克 5 / 速攻 4）、受击 +1 点与上限封顶不溢出；
    /// 2) 【点数获取】、【点数降低】（下限 0）、【点数汲取】（目标点数充足转移 / 目标 0 点折半向下取整 N=1→0、N=2→1、N=3→1）；
    /// 3) GameSessionPresenter 实战配置路径下 Buff 池/EffectResolver 接线与自动大招开启。
    /// </summary>
    [TestFixture]
    public class T16UltimatePointsAndLiveWiringTests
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
            int hp = 1000,
            int atk = 10,
            int def = 0,
            int spd = 10,
            double critRate = 0.0,
            double critResist = 0.0,
            double blockRate = 0.0,
            double pierceRate = 0.0,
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
                critDamageBonus: 0.0,
                maxUltimatePointsOverride: maxUltimatePointsOverride);
        }

        private static BattlePipeline CreatePipeline(
            EffectResolver resolver,
            bool enableAutoUltimate = false)
        {
            return new BattlePipeline(
                GameConfig.Default,
                null,
                null,
                null,
                resolver,
                new CountingRandomSource(),
                null,
                enableAutoUltimate: enableAutoUltimate);
        }

        // ==================================================================
        // Part 1: 四职业上限与受击 +1 / 上限封顶
        // ==================================================================

        [Test]
        public void RoleUltimatePointCaps_AreExactlySixFiveFiveFour()
        {
            Assert.AreEqual(6, CharacterBase.DefaultDpsMaxUltimatePoints);
            Assert.AreEqual(5, CharacterBase.DefaultBalancedMaxUltimatePoints);
            Assert.AreEqual(5, CharacterBase.DefaultTankMaxUltimatePoints);
            Assert.AreEqual(4, CharacterBase.DefaultSpeedsterMaxUltimatePoints);
            Assert.AreEqual(4, CharacterBase.DefaultOtherMaxUltimatePoints);

            var expected = new Dictionary<RoleType, int>
            {
                { RoleType.DPS, 6 },
                { RoleType.Balanced, 5 },
                { RoleType.Tank, 5 },
                { RoleType.Speedster, 4 }
            };

            foreach (KeyValuePair<RoleType, int> pair in expected)
            {
                RoleType role = pair.Key;
                int cap = pair.Value;

                Assert.AreEqual(cap, CharacterBase.GetDefaultMaxUltimatePoints(role), role.ToString());
                var unit = CreateUnit("u_" + role, role, TeamSide.Player, 1);
                Assert.AreEqual(cap, unit.MaxUltimatePoints, role.ToString());
                Assert.AreEqual(cap, ((ICharacterBase)unit).MaxUltimatePoints, role.ToString());
                Assert.AreEqual(0, unit.CurrentUltimatePoints, role.ToString());
                Assert.IsFalse(unit.IsUltimateReady, role.ToString());

                // 上限前一点未就绪，抵达精确上限即就绪且不再溢出
                Assert.AreEqual(cap - 1, unit.GainUltimatePoints(cap - 1), role.ToString());
                Assert.IsFalse(unit.IsUltimateReady, role.ToString());
                Assert.AreEqual(1, unit.GainUltimatePoints(99), role.ToString());
                Assert.AreEqual(cap, unit.CurrentUltimatePoints, role.ToString());
                Assert.IsTrue(unit.IsUltimateReady, role.ToString());
                Assert.AreEqual(0, unit.GainUltimatePoints(99), role.ToString());
                Assert.AreEqual(cap, unit.CurrentUltimatePoints, role.ToString());

                Assert.AreEqual(0, unit.LoseUltimatePoints(0), role.ToString());
                Assert.AreEqual(cap, unit.CurrentUltimatePoints, role.ToString());
            }
        }

        [Test]
        public void BattlePipeline_OnHit_GrantsOnePointToLivingTarget_AndNeverOverflowsCap()
        {
            // 两名主攻玩家 vs 一名速攻（4 点上限）敌方，敌方血量足够高保证存活
            var p1 = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, hp: 5000, atk: 5, def: 0, spd: 30);
            var p2 = CreateUnit("p2", RoleType.DPS, TeamSide.Player, 2, hp: 5000, atk: 5, def: 0, spd: 20);
            var enemy = CreateUnit("e1", RoleType.Speedster, TeamSide.Enemy, 1, hp: 50000, atk: 1, def: 0, spd: 10);
            Assert.AreEqual(4, enemy.MaxUltimatePoints);

            var pipeline = CreatePipeline(null, enableAutoUltimate: false);
            pipeline.Initialize(new[] { p1, p2 }, new[] { enemy });

            // 第 1 轮：敌方被两名玩家各命中 1 次（受击 +2），出手 1 次（+1）=> 3 点
            pipeline.StepRound();
            Assert.AreEqual(3, enemy.CurrentUltimatePoints, "敌方应通过两次受击 +2 与自身出手 +1 累积 3 点");
            Assert.IsFalse(enemy.IsUltimateReady);

            // 玩家方点数合计 = 2 次出手 + 1 次受击（敌方只攻击其中一个目标）=> 3
            Assert.AreEqual(3, p1.CurrentUltimatePoints + p2.CurrentUltimatePoints,
                "玩家方合计应获得 2 次出手 +1 与 1 次受击 +1");
            Assert.IsTrue(p1.CurrentUltimatePoints >= 1 && p2.CurrentUltimatePoints >= 1,
                "两名玩家均应有出手 +1 的基础点数");

            // 第 2 轮：敌方继续受击 2 次并出手 1 次，但 4 点上限封顶不溢出
            pipeline.StepRound();
            Assert.AreEqual(4, enemy.CurrentUltimatePoints, "速攻上限 4 点，封顶不得溢出");
            Assert.IsTrue(enemy.IsUltimateReady);
            Assert.AreEqual(0, enemy.GainUltimatePoints(1), "达到 4 点上限后 Gain 必须返回 0");

            // 第 3 轮：继续受击/出手仍保持 4 点
            int beforeEnemyPoints = enemy.CurrentUltimatePoints;
            pipeline.StepRound();
            Assert.AreEqual(4, beforeEnemyPoints);
            Assert.AreEqual(4, enemy.CurrentUltimatePoints, "持续受击也不得突破 4 点上限");
        }

        [Test]
        public void BattlePipeline_DpsTarget_CapsOnHitGainAtSix()
        {
            // 单挑中主攻敌人上限 6：每轮 +1 受击 +1 出手 = +2，第 3 轮满 6 后不再增长
            var player = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, hp: 5000, atk: 1, def: 0, spd: 30);
            var enemy = CreateUnit("e1", RoleType.DPS, TeamSide.Enemy, 1, hp: 50000, atk: 1, def: 0, spd: 10);

            var pipeline = CreatePipeline(null, enableAutoUltimate: false);
            pipeline.Initialize(new[] { player }, new[] { enemy });

            for (int round = 1; round <= 4; round++)
            {
                pipeline.StepRound();
                int expectedEnemy = Math.Min(round * 2, 6);
                Assert.AreEqual(expectedEnemy, enemy.CurrentUltimatePoints, $"Enemy round {round}");
                Assert.AreEqual(round >= 3, enemy.IsUltimateReady, $"Enemy round {round} ready");
            }
            Assert.AreEqual(6, enemy.CurrentUltimatePoints);
        }

        [Test]
        public void CharacterBase_LoseUltimatePoints_ClampsAtZero_AndReturnsActualLost()
        {
            var unit = CreateUnit("u1", RoleType.Balanced, TeamSide.Player, 1);
            Assert.AreEqual(5, unit.MaxUltimatePoints);
            Assert.AreEqual(4, unit.GainUltimatePoints(4));

            Assert.AreEqual(2, unit.LoseUltimatePoints(2));
            Assert.AreEqual(2, unit.CurrentUltimatePoints);
            Assert.AreEqual(2, unit.LoseUltimatePoints(5), "实际只能扣除当前剩余 2 点");
            Assert.AreEqual(0, unit.CurrentUltimatePoints);
            Assert.AreEqual(0, unit.LoseUltimatePoints(3), "下限 0 不得变为负数");
            Assert.AreEqual(0, unit.CurrentUltimatePoints);
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.LoseUltimatePoints(-1));
        }

        // ==================================================================
        // Part 2: 【点数获取】、【点数降低】、【点数汲取】
        // ==================================================================

        [Test]
        public void PointGainKeyword_GrantsPoints_ClampsAtRoleCap()
        {
            var unit = CreateUnit("g1", RoleType.Speedster, TeamSide.Player, 1);
            Assert.AreEqual(4, unit.MaxUltimatePoints);

            UltimatePointEffectResult first = EffectResolver.ResolvePointGain(unit, 2);
            Assert.AreEqual(KeywordEffectIds.PointGain, first.KeywordId);
            Assert.AreEqual("点数获取", first.DisplayName);
            Assert.AreEqual(2, first.RequestedAmount);
            Assert.AreEqual(2, first.SourcePointsGained);
            Assert.AreEqual(0, first.TargetPointsLost);
            Assert.AreEqual(0, first.FallbackGainAttempted);
            Assert.AreEqual(2, unit.CurrentUltimatePoints);
            Assert.IsFalse(unit.IsUltimateReady);

            // 2 + 99 只能增加到上限 4，超出部分不溢出
            UltimatePointEffectResult clamped = EffectResolver.ResolvePointGain(unit, 99);
            Assert.AreEqual(99, clamped.RequestedAmount);
            Assert.AreEqual(2, clamped.SourcePointsGained);
            Assert.AreEqual(4, unit.CurrentUltimatePoints);
            Assert.IsTrue(unit.IsUltimateReady);

            UltimatePointEffectResult atCap = EffectResolver.ResolvePointGain(unit, 3);
            Assert.AreEqual(0, atCap.SourcePointsGained);
            Assert.AreEqual(4, unit.CurrentUltimatePoints);

            Assert.Throws<ArgumentNullException>(() => EffectResolver.ResolvePointGain(null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectResolver.ResolvePointGain(unit, -1));
        }

        [Test]
        public void PointLossKeyword_ReducesTargetPoints_WithFloorAtZero()
        {
            var target = CreateUnit("t1", RoleType.Tank, TeamSide.Player, 1);
            Assert.AreEqual(5, target.MaxUltimatePoints);
            Assert.AreEqual(4, target.GainUltimatePoints(4));

            UltimatePointEffectResult partial = EffectResolver.ResolvePointLoss(target, 2);
            Assert.AreEqual(KeywordEffectIds.PointLoss, partial.KeywordId);
            Assert.AreEqual("点数降低", partial.DisplayName);
            Assert.AreEqual(2, partial.RequestedAmount);
            Assert.AreEqual(0, partial.SourcePointsGained);
            Assert.AreEqual(2, partial.TargetPointsLost);
            Assert.AreEqual(2, target.CurrentUltimatePoints);

            // 剩余 2 点被请求 -5：实际只降 2，下限钳制为 0
            UltimatePointEffectResult floored = EffectResolver.ResolvePointLoss(target, 5);
            Assert.AreEqual(5, floored.RequestedAmount);
            Assert.AreEqual(2, floored.TargetPointsLost);
            Assert.AreEqual(0, target.CurrentUltimatePoints);

            // 已是 0 点再降低：实际降低 0，保持 0 不为负
            UltimatePointEffectResult alreadyZero = EffectResolver.ResolvePointLoss(target, 3);
            Assert.AreEqual(0, alreadyZero.TargetPointsLost);
            Assert.AreEqual(0, target.CurrentUltimatePoints);

            Assert.Throws<ArgumentNullException>(() => EffectResolver.ResolvePointLoss(null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectResolver.ResolvePointLoss(target, -1));
        }

        [Test]
        public void PointDrainKeyword_TransfersWhenTargetHasEnoughPoints()
        {
            var source = CreateUnit("s1", RoleType.DPS, TeamSide.Player, 1);
            var target = CreateUnit("t1", RoleType.Tank, TeamSide.Enemy, 1);
            Assert.AreEqual(1, source.GainUltimatePoints(1));
            Assert.AreEqual(4, target.GainUltimatePoints(4));

            UltimatePointEffectResult result = EffectResolver.ResolvePointDrain(source, target, 3);

            Assert.AreEqual(KeywordEffectIds.PointDrain, result.KeywordId);
            Assert.AreEqual("点数汲取", result.DisplayName);
            Assert.AreEqual(3, result.RequestedAmount);
            Assert.AreEqual(3, result.TargetPointsLost);
            Assert.AreEqual(3, result.SourcePointsGained);
            Assert.AreEqual(0, result.FallbackGainAttempted);
            Assert.AreEqual(1, target.CurrentUltimatePoints);
            Assert.AreEqual(4, source.CurrentUltimatePoints);
        }

        [TestCase(1, 0)]
        [TestCase(2, 1)]
        [TestCase(3, 1)]
        public void PointDrainKeyword_WhenTargetHasZero_AddsHalfRoundedDownToSource(int amount, int expectedGain)
        {
            var source = CreateUnit("s_zero_" + amount, RoleType.DPS, TeamSide.Player, 1);
            var target = CreateUnit("t_zero_" + amount, RoleType.Tank, TeamSide.Enemy, 1);
            Assert.AreEqual(0, target.CurrentUltimatePoints);
            Assert.AreEqual(0, source.CurrentUltimatePoints);

            UltimatePointEffectResult result = EffectResolver.ResolvePointDrain(source, target, amount);

            Assert.AreEqual(KeywordEffectIds.PointDrain, result.KeywordId);
            Assert.AreEqual(amount, result.RequestedAmount);
            Assert.AreEqual(0, result.TargetPointsLost);
            Assert.AreEqual(expectedGain, result.FallbackGainAttempted,
                $"目标为 0 点时 N={amount} 应折半向下取整为 {expectedGain}");
            Assert.AreEqual(expectedGain, result.SourcePointsGained);
            Assert.AreEqual(expectedGain, source.CurrentUltimatePoints,
                $"目标为 0 点时 N={amount} 自身应获得 {expectedGain} 点");
            Assert.AreEqual(0, target.CurrentUltimatePoints);
        }

        [Test]
        public void PointDrainKeyword_PartialTargetPoints_UsesAllTargetPointsAndHalvesShortfall()
        {
            var source = CreateUnit("s_part", RoleType.DPS, TeamSide.Player, 1);
            var target = CreateUnit("t_part", RoleType.Tank, TeamSide.Enemy, 1);
            Assert.AreEqual(1, target.GainUltimatePoints(1));

            // N=3, target=1：先吸走 1 点，剩余差额 2 折半向下取整为 1 => 自身共 +2
            UltimatePointEffectResult result = EffectResolver.ResolvePointDrain(source, target, 3);

            Assert.AreEqual(1, result.TargetPointsLost);
            Assert.AreEqual(1, result.FallbackGainAttempted);
            Assert.AreEqual(2, result.SourcePointsGained);
            Assert.AreEqual(0, target.CurrentUltimatePoints);
            Assert.AreEqual(2, source.CurrentUltimatePoints);
        }

        [Test]
        public void PointDrainKeyword_RespectsSourceCap_AndValidatesArguments()
        {
            var source = CreateUnit("s_cap", RoleType.Speedster, TeamSide.Player, 1);
            var target = CreateUnit("t_cap", RoleType.Tank, TeamSide.Enemy, 1);
            Assert.AreEqual(3, source.GainUltimatePoints(3));
            Assert.AreEqual(4, target.GainUltimatePoints(4));

            // 汲取 3 点：目标正常 -3，但自身受 4 点上限夹紧仅 +1
            UltimatePointEffectResult result = EffectResolver.ResolvePointDrain(source, target, 3);
            Assert.AreEqual(3, result.TargetPointsLost);
            Assert.AreEqual(1, result.SourcePointsGained);
            Assert.AreEqual(4, source.CurrentUltimatePoints);
            Assert.AreEqual(1, target.CurrentUltimatePoints);

            Assert.Throws<ArgumentNullException>(() => EffectResolver.ResolvePointDrain(null, target, 1));
            Assert.Throws<ArgumentNullException>(() => EffectResolver.ResolvePointDrain(source, null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectResolver.ResolvePointDrain(source, target, -1));
        }

        [Test]
        public void UltimatePointTokens_ParseAndResolveThroughUnifiedDispatcher()
        {
            var parser = new KeywordTextParser(KeywordCatalog.Default);
            var source = CreateUnit("s_tok", RoleType.DPS, TeamSide.Player, 1);
            var target = CreateUnit("t_tok", RoleType.Tank, TeamSide.Enemy, 1);

            Assert.IsTrue(EffectResolver.TryResolveUltimatePointToken(
                "【点数获取-2】", source, target, out UltimatePointEffectResult gainResult, parser));
            Assert.AreEqual(KeywordEffectIds.PointGain, gainResult.KeywordId);
            Assert.AreEqual(2, source.CurrentUltimatePoints);

            Assert.AreEqual(3, target.GainUltimatePoints(3));
            Assert.IsTrue(EffectResolver.TryResolveUltimatePointToken(
                "【点数降低-2】", source, target, out UltimatePointEffectResult lossResult, parser));
            Assert.AreEqual(KeywordEffectIds.PointLoss, lossResult.KeywordId);
            Assert.AreEqual(2, lossResult.TargetPointsLost);
            Assert.AreEqual(1, target.CurrentUltimatePoints);

            Assert.IsTrue(EffectResolver.TryResolveUltimatePointToken(
                "【点数汲取-2】", source, target, out UltimatePointEffectResult drainResult, parser));
            Assert.AreEqual(KeywordEffectIds.PointDrain, drainResult.KeywordId);
            Assert.AreEqual(1, drainResult.TargetPointsLost);
            Assert.AreEqual(0, drainResult.FallbackGainAttempted);
            Assert.AreEqual(1, drainResult.SourcePointsGained);
            Assert.AreEqual(0, target.CurrentUltimatePoints);
            Assert.AreEqual(3, source.CurrentUltimatePoints);

            Assert.IsFalse(EffectResolver.TryResolveUltimatePointToken(
                "【伤害提升-20】", source, target, out _, parser));
            Assert.IsFalse(EffectResolver.TryResolveUltimatePointToken(
                "【点数获取】", source, target, out _, parser));
            Assert.IsFalse(EffectResolver.TryResolveUltimatePointToken(
                "not a token", source, target, out _, parser));
        }

        [Test]
        public void BattlePipeline_AppliesPointKeywordsFromEffectResolver()
        {
            var player = CreateUnit("p_gain", RoleType.Balanced, TeamSide.Player, 1, hp: 5000, atk: 10, def: 0, spd: 20);
            var enemy = CreateUnit("e_gain", RoleType.Tank, TeamSide.Enemy, 1, hp: 50000, atk: 1, def: 0, spd: 10);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.PointGain, "p_gain", 2);

            var pipeline = CreatePipeline(resolver, enableAutoUltimate: false);
            pipeline.Initialize(new[] { player }, new[] { enemy });

            // 玩家出手：普攻 +1、点数获取 +2、随后受击 +1 => 4（未溢出 5 点上限）
            pipeline.StepRound();
            Assert.AreEqual(4, player.CurrentUltimatePoints);
            Assert.AreEqual(2, enemy.CurrentUltimatePoints);
            CollectionAssert.Contains(pipeline.ActionLog[0].TriggerTags, "点数获取");

            // 第 2 轮：玩家 +1 到 5，点数获取 +2 被 5 点上限夹紧，受击后仍保持 5
            pipeline.StepRound();
            Assert.AreEqual(5, player.CurrentUltimatePoints);
            Assert.IsTrue(player.IsUltimateReady);
        }

        // ==================================================================
        // Part 3: GameSessionPresenter / 实战配置路径接线与自动大招
        // ==================================================================

        [Test]
        public void GameSessionPresenter_BuildSessionBuffPool_ExposesPointKeywords_AndResolverRegistersThem()
        {
            IReadOnlyList<BuffDefinition> pool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.IsNotNull(pool);
            Assert.IsTrue(pool.Any(b => b != null && b.Description != null && b.Description.Contains("【点数获取-1】")),
                "实战 Buff 池应包含 【点数获取-1】");
            Assert.IsTrue(pool.Any(b => b != null && b.Description != null && b.Description.Contains("【点数汲取-1】")),
                "实战 Buff 池应包含 【点数汲取-1】");

            EffectResolver resolver = GameSessionPresenter.BuildEffectResolverFromActiveBuffs(pool);
            var keywordModifiers = resolver.Modifiers.OfType<KeywordDamageModifier>().ToList();

            Assert.IsTrue(
                keywordModifiers.Any(m => m.Kind == KeywordDamageModifierKind.PointGain
                    && Math.Abs(m.TotalPercent - 1.0) < 1e-9
                    && m.Scope == EffectTargetScope.Team
                    && m.TargetTeam == TeamSide.Player),
                "EffectResolver 应注册我方 【点数获取-1】 修饰器");
            Assert.IsTrue(
                keywordModifiers.Any(m => m.Kind == KeywordDamageModifierKind.PointDrain
                    && Math.Abs(m.TotalPercent - 1.0) < 1e-9
                    && m.Scope == EffectTargetScope.Team
                    && m.TargetTeam == TeamSide.Player),
                "EffectResolver 应注册我方 【点数汲取-1】 修饰器");
        }

        [Test]
        public void GameSessionPresenter_LiveSimulationPath_EnablesAutoUltimate()
        {
            var host = new GameObject("T16_GameSessionPresenter_TestHost");
            BattleResult result;
            try
            {
                var presenter = host.AddComponent<GameSessionPresenter>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

                var player = CreateUnit("T16_LIVE_PLAYER", RoleType.DPS, TeamSide.Player, 1, hp: 1000, atk: 10, def: 0, spd: 20);
                var enemy = CreateUnit("T16_LIVE_ENEMY", RoleType.DPS, TeamSide.Enemy, 1, hp: 1000, atk: 10, def: 0, spd: 10);

                var buffSystem = new BuffSystem(GameSessionPresenter.BuildSessionBuffPool(), new SeededRandomSource(20261224));

                SetPrivateField(presenter, "_config", GameConfig.Default, flags);
                SetPrivateField(presenter, "_random", new SeededRandomSource(20261224), flags);
                SetPrivateField(presenter, "_buffSystem", buffSystem, flags);
                SetPrivateField(presenter, "_battleBuffRuntime", new BattleBuffRuntime(buffSystem), flags);
                SetPrivateField(presenter, "_effectResolver", new EffectResolver(), flags);
                SetPrivateField(presenter, "_bossPhaseController", null, flags);
                SetPrivateField(presenter, "_currentBoss", null, flags);

                var playerUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_playerUnits", flags);
                var enemyUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_enemyUnits", flags);
                playerUnits.Clear();
                enemyUnits.Clear();
                playerUnits.Add(player);
                enemyUnits.Add(enemy);

                MethodInfo simulate = typeof(GameSessionPresenter).GetMethod(
                    "SimulateCurrentStageBattle",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(simulate, "缺少实战结算入口 SimulateCurrentStageBattle");

                result = (BattleResult)simulate.Invoke(presenter, null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }

            Assert.IsNotNull(result);
            Assert.IsTrue(
                result.ActionLog.Any(a => a.IsUltimate && a.ActorTeam == TeamSide.Player),
                "实战配置路径下我方满点后应自动释放大招（enableAutoUltimate=true）");
            Assert.IsTrue(
                result.ActionLog.Any(a => a.IsUltimate && a.ActorTeam == TeamSide.Enemy),
                "实战配置路径下敌方满点后应自动释放大招（enableAutoUltimate=true）");
        }

        private static void SetPrivateField(object target, string fieldName, object value, BindingFlags flags)
        {
            FieldInfo field = target.GetType().GetField(fieldName, flags);
            Assert.IsNotNull(field, "缺少字段：" + fieldName);
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName, BindingFlags flags)
        {
            FieldInfo field = target.GetType().GetField(fieldName, flags);
            Assert.IsNotNull(field, "缺少字段：" + fieldName);
            return (T)field.GetValue(target);
        }
    }
}
