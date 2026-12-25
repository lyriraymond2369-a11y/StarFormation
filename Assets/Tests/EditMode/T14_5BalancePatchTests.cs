using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T14.5 平衡补丁 EditMode 专项验收：
    /// 1) 暴击/防暴与单次 【暴击蓄力-100】 的强制暴击、出手后自动移除与下次恢复原暴击率；
    /// 2) 破击倍率 1.1（非 1.2）、破击命中额外 +1 大招点、T16 职业上限（主攻 6 / 均衡 5 / 坦克 5 / 速攻 4）不溢出；
    /// 3) 12 项新战斗效果 + 3 项大招点数效果 + 4 项职业被动在 KeywordCatalog 全部登记、Id 唯一、描述非空且含明确示例；
    /// 4) KeywordTextParser 正确解析 【效果名】 / 【效果名-数值】 令牌并拒绝旧 [] 格式。
    /// </summary>
    [TestFixture]
    public class T14_5BalancePatchTests
    {
        private static readonly string[] NewCombatEffectIds =
        {
            "kw_crit_dmg_up",
            "kw_crit_dmg_down",
            "kw_block_up",
            "kw_block_down",
            "kw_crit_rate_up",
            "kw_crit_rate_down",
            "kw_pierce_rate_up",
            "kw_pierce_rate_down",
            "kw_crit_charge",
            "kw_crit_fatigue",
            "kw_pierce_charge",
            "kw_pierce_fatigue"
        };

        private static readonly string[] PointEffectIds =
        {
            "kw_point_gain",
            "kw_point_loss",
            "kw_point_drain"
        };

        private static readonly string[] RolePassiveIds =
        {
            "kw_passive_dps",
            "kw_passive_tank",
            "kw_passive_balanced",
            "kw_passive_speedster"
        };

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

        // ==================================================================
        // Part 1: 暴击/防暴 + 单次 【暴击蓄力-100】
        // ==================================================================

        [Test]
        public void CritCharge_WhenResistExceedsCrit_ForcesThisAttackCrit_ThenRemovedAndNextAttackRestoresBaseRate()
        {
            // 基础：0.20 暴击 - 0.60 防暴 = -0.40 => 永不暴击
            // 叠加 【暴击蓄力-100】：0.20 + 1.00 - 0.60 = 0.60 => 6000 阈值，roll 0 必暴击
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 0.20);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, critResist: 0.60);
            var resolver = new EffectResolver();
            KeywordDamageModifier charge = resolver.AddKeywordEffect(KeywordEffectIds.CritCharge, "p1", 1.0);
            Assert.IsTrue(charge.IsOneShot);
            Assert.IsTrue(charge.PercentPerStack >= 1.0 - 1e-12);
            Assert.AreEqual(1, resolver.Count);

            var rngHit = new CountingRandomSource(0);
            DamageResolutionResult chargedHit = resolver.ResolveCombatDamage(attacker, defender, 100, rngHit);

            Assert.IsTrue(chargedHit.IsCrit, "防暴高于暴击时叠加 【暴击蓄力-100】 本次出手必须暴击");
            Assert.AreEqual(2.0, chargedHit.CritMultiplier, 1e-9);
            Assert.AreEqual(200, chargedHit.FinalDamage);
            Assert.AreEqual(1, rngHit.CallCount);
            CollectionAssert.Contains(chargedHit.AppliedTags, "暴击");
            CollectionAssert.Contains(chargedHit.AppliedTags, "暴击蓄力");

            // 出手后单次效果必须已被移除
            Assert.AreEqual(0, resolver.Count, "【暴击蓄力】 本次出手结束后应自动移除");

            // 下一次出手恢复原暴击率：0.20 - 0.60 <= 0 => 不暴击且不消耗随机源
            var rngNext = new CountingRandomSource(0);
            DamageResolutionResult nextHit = resolver.ResolveCombatDamage(attacker, defender, 100, rngNext);

            Assert.IsFalse(nextHit.IsCrit, "移除 【暴击蓄力】 后下次出手应恢复原暴击率");
            Assert.AreEqual(1.0, nextHit.CritMultiplier, 1e-9);
            Assert.AreEqual(100, nextHit.FinalDamage);
            Assert.AreEqual(0, rngNext.CallCount);
            CollectionAssert.DoesNotContain(nextHit.AppliedTags, "暴击");
            CollectionAssert.DoesNotContain(nextHit.AppliedTags, "暴击蓄力");
            Assert.AreEqual(0, resolver.Count);
        }

        [Test]
        public void CritCharge_ThresholdMatchesDiscountedChance_AndIsConsumedEvenOnMiss()
        {
            // 有效暴击率 = 0.20 + 1.00 - 0.60 = 0.60 => 阈值 6000
            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, critRate: 0.20);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, critResist: 0.60);

            var resolverCrit = new EffectResolver();
            resolverCrit.AddKeywordEffect(KeywordEffectIds.CritCharge, "p1", 1.0);
            DamageResolutionResult critResult = resolverCrit.ResolveCombatDamage(
                attacker, defender, 100, new CountingRandomSource(5999));
            Assert.IsTrue(critResult.IsCrit);
            Assert.AreEqual(0, resolverCrit.Count);

            var resolverMiss = new EffectResolver();
            resolverMiss.AddKeywordEffect(KeywordEffectIds.CritCharge, "p1", 1.0);
            DamageResolutionResult missResult = resolverMiss.ResolveCombatDamage(
                attacker, defender, 100, new CountingRandomSource(6000));
            Assert.IsFalse(missResult.IsCrit);
            Assert.AreEqual(100, missResult.FinalDamage);
            Assert.AreEqual(0, resolverMiss.Count, "即使未暴击，出手结束后 【暴击蓄力】 仍应被消耗移除");
        }

        [Test]
        public void BattlePipeline_CritCharge_ForcesFirstAttackCrit_ThenNextAttackRestoresBaseRate()
        {
            var player = CreateUnit(
                "p1", RoleType.DPS, TeamSide.Player, 1,
                hp: 500, atk: 50, def: 0, spd: 20,
                critRate: 0.20, critResist: 0.0, blockRate: 0.0, pierceRate: 0.0);
            var enemy = CreateUnit(
                "e1", RoleType.Tank, TeamSide.Enemy, 1,
                hp: 500, atk: 10, def: 0, spd: 10,
                critRate: 0.0, critResist: 0.60, blockRate: 0.0, pierceRate: 0.0);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.CritCharge, "p1", 1.0);

            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, resolver, new CountingRandomSource(0, 0), null, enableAutoUltimate: false);
            pipeline.Initialize(new[] { player }, new[] { enemy });

            pipeline.StepRound();
            BattleActionRecord firstHit = pipeline.ActionLog[0];
            Assert.IsTrue(firstHit.IsCrit, "【暴击蓄力-100】 应让本次出手在 20% 暴击 - 60% 防暴基础上强制暴击");
            Assert.AreEqual(100, firstHit.ActualDamage); // 50 * 2.0
            CollectionAssert.Contains(firstHit.TriggerTags, "暴击蓄力");
            Assert.AreEqual(0, resolver.Count, "出手后单次效果必须移除");

            pipeline.StepRound();
            BattleActionRecord secondHit = pipeline.ActionLog[2];
            Assert.IsFalse(secondHit.IsCrit, "第二次出手应恢复 20% - 60% 的不暴击基线");
            Assert.AreEqual(50, secondHit.ActualDamage);
            Assert.AreEqual(0, resolver.Count);
        }

        // ==================================================================
        // Part 2: 破击倍率 1.1 与大招点数（6/4 上限）
        // ==================================================================

        [Test]
        public void PierceMultiplier_Is110Percent_Not120Percent()
        {
            Assert.AreEqual(1.1, EffectResolver.PierceDamageMultiplier, 1e-12);
            Assert.IsTrue(
                Math.Abs(EffectResolver.PierceDamageMultiplier - 1.2) > 1e-6,
                "破击倍率已由 1.2 调整为 1.1");

            var attacker = CreateUnit("p1", RoleType.DPS, TeamSide.Player, 1, pierceRate: 1.0);
            var defender = CreateUnit("e1", RoleType.Tank, TeamSide.Enemy, 1, blockRate: 0.0);
            var resolver = new EffectResolver();

            DamageResolutionResult result = resolver.ResolveCombatDamage(
                attacker, defender, 100, new CountingRandomSource());

            Assert.IsTrue(result.IsPierced);
            Assert.IsFalse(result.IsBlocked);
            Assert.AreEqual(1.1, result.BlockOrPierceMultiplier, 1e-9);
            Assert.AreEqual(1.1, result.NetMultiplier, 1e-9);
            Assert.AreEqual(110, result.FinalDamage);
            CollectionAssert.Contains(result.AppliedTags, "破击");
        }

        [Test]
        public void PierceHit_GrantsTwoUltimatePoints_AndClampsAtRoleCaps()
        {
            // T16：1v1 中每轮双方各「出手 +1」且「受击 +1」；
            // 主攻 DPS 破击出手 +2、受击 +1 = 每轮 +3；上限 6。
            var dps = CreateUnit(
                "p_dps", RoleType.DPS, TeamSide.Player, 1,
                hp: 2000, atk: 50, def: 0, spd: 20,
                critRate: 0.0, critResist: 0.0, blockRate: 0.0, pierceRate: 1.0);
            var enemy1 = CreateUnit(
                "e1", RoleType.Tank, TeamSide.Enemy, 1,
                hp: 2000, atk: 1, def: 0, spd: 5,
                critRate: 0.0, critResist: 0.0, blockRate: 0.0, pierceRate: 0.0);

            var dpsPipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: false);
            dpsPipeline.Initialize(new[] { dps }, new[] { enemy1 });

            int[] expectedDpsPoints = { 3, 6, 6, 6 };
            for (int round = 0; round < expectedDpsPoints.Length; round++)
            {
                dpsPipeline.StepRound();
                BattleActionRecord hit = dpsPipeline.ActionLog[round * 2];
                Assert.IsTrue(hit.IsPierced);
                Assert.AreEqual(55, hit.ActualDamage); // 50 * 1.1
                Assert.AreEqual(expectedDpsPoints[round], dps.CurrentUltimatePoints, $"DPS round {round + 1}");
                Assert.AreEqual(round >= 1, dps.IsUltimateReady, $"DPS round {round + 1} ready state");
            }

            Assert.AreEqual(6, dps.MaxUltimatePoints);
            Assert.AreEqual(0, dps.GainUltimatePoints(1), "主攻达 6 点上限后不得继续溢出");

            // 均衡：上限 5，破击 + 受击同样累积并钳制在 5 点不溢出
            var balanced = CreateUnit(
                "p_bal", RoleType.Balanced, TeamSide.Player, 1,
                hp: 2000, atk: 50, def: 0, spd: 20,
                critRate: 0.0, critResist: 0.0, blockRate: 0.0, pierceRate: 1.0);
            var enemy2 = CreateUnit(
                "e2", RoleType.Tank, TeamSide.Enemy, 1,
                hp: 2000, atk: 1, def: 0, spd: 5,
                critRate: 0.0, critResist: 0.0, blockRate: 0.0, pierceRate: 0.0);

            var balancedPipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, new CountingRandomSource(), null, enableAutoUltimate: false);
            balancedPipeline.Initialize(new[] { balanced }, new[] { enemy2 });

            int[] expectedBalancedPoints = { 3, 5, 5, 5 };
            for (int round = 0; round < expectedBalancedPoints.Length; round++)
            {
                balancedPipeline.StepRound();
                BattleActionRecord hit = balancedPipeline.ActionLog[round * 2];
                Assert.IsTrue(hit.IsPierced);
                Assert.AreEqual(55, hit.ActualDamage);
                Assert.AreEqual(expectedBalancedPoints[round], balanced.CurrentUltimatePoints, $"Balanced round {round + 1}");
                Assert.AreEqual(round >= 1, balanced.IsUltimateReady, $"Balanced round {round + 1} ready state");
            }

            Assert.AreEqual(5, balanced.MaxUltimatePoints);
            Assert.AreEqual(0, balanced.GainUltimatePoints(2), "均衡达 5 点上限后不得继续溢出");
        }

        [Test]
        public void UltimatePointCaps_MatchRoleTemplates_WithoutOverflow()
        {
            Assert.AreEqual(6, CharacterBase.DefaultDpsMaxUltimatePoints);
            Assert.AreEqual(5, CharacterBase.DefaultBalancedMaxUltimatePoints);
            Assert.AreEqual(5, CharacterBase.DefaultTankMaxUltimatePoints);
            Assert.AreEqual(4, CharacterBase.DefaultSpeedsterMaxUltimatePoints);
            Assert.AreEqual(4, CharacterBase.DefaultOtherMaxUltimatePoints);

            foreach (RoleType role in Enum.GetValues(typeof(RoleType)).Cast<RoleType>())
            {
                int expectedCap;
                switch (role)
                {
                    case RoleType.DPS:
                        expectedCap = 6;
                        break;
                    case RoleType.Balanced:
                    case RoleType.Tank:
                        expectedCap = 5;
                        break;
                    default:
                        expectedCap = 4;
                        break;
                }

                Assert.AreEqual(expectedCap, CharacterBase.GetDefaultMaxUltimatePoints(role), role.ToString());
                var unit = CreateUnit("u_" + role, role, TeamSide.Player, 1);
                Assert.AreEqual(expectedCap, unit.MaxUltimatePoints, role.ToString());

                Assert.AreEqual(expectedCap - 1, unit.GainUltimatePoints(expectedCap - 1), role.ToString());
                Assert.IsFalse(unit.IsUltimateReady, role.ToString());
                Assert.AreEqual(1, unit.GainUltimatePoints(5), role.ToString());
                Assert.AreEqual(expectedCap, unit.CurrentUltimatePoints, role.ToString());
                Assert.IsTrue(unit.IsUltimateReady, role.ToString());

                // 到达上限后无论再叠加多少点都不溢出
                Assert.AreEqual(0, unit.GainUltimatePoints(10), role.ToString());
                Assert.AreEqual(expectedCap, unit.CurrentUltimatePoints, role.ToString());
                Assert.IsTrue(unit.TryConsumeUltimatePoints(), role.ToString());
                Assert.AreEqual(0, unit.CurrentUltimatePoints, role.ToString());
            }
        }

        // ==================================================================
        // Part 3: 12 项新效果 + 4 项职业被动登记与描述示例
        // ==================================================================

        [Test]
        public void KeywordCatalog_Registers12NewEffects3PointEffectsAnd4RolePassives_WithUniqueIdsAndExplicitExamples()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(53, catalog.Count);
            Assert.AreEqual(53, catalog.All.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count());
            Assert.AreEqual(53, catalog.All.Select(d => d.DisplayName).Distinct(StringComparer.Ordinal).Count());

            foreach (string id in NewCombatEffectIds)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "缺少新效果词条：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription), "描述不得为空：" + id);
                Assert.IsTrue(def.IsStackable, "战斗效果词条应可叠层：" + id);
                Assert.IsTrue(
                    def.ShortDescription.Contains("如 【" + def.DisplayName + "-")
                        && def.ShortDescription.Contains("】"),
                    $"描述应包含明确数值示例 【{def.DisplayName}-N】：{id} -> {def.ShortDescription}");
                Assert.IsFalse(def.Id.StartsWith("kw_passive_", StringComparison.Ordinal));
            }

            foreach (string id in PointEffectIds)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "缺少大招点数词条：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription), "描述不得为空：" + id);
                Assert.IsTrue(def.IsStackable, "大招点数词条应可叠层：" + id);
                Assert.IsFalse(def.IsCharacterExclusive, "大招点数词条应为通用效果：" + id);
                StringAssert.Contains("【" + def.DisplayName + "-", def.ShortDescription, "描述应包含明确数值示例：" + id);
            }

            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.PointGain, out KeywordDefinition pointGain));
            Assert.AreEqual("点数获取", pointGain.DisplayName);
            Assert.AreEqual(KeywordCategory.Support, pointGain.Category);
            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.PointLoss, out KeywordDefinition pointLoss));
            Assert.AreEqual("点数降低", pointLoss.DisplayName);
            Assert.AreEqual(KeywordCategory.Control, pointLoss.Category);
            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.PointDrain, out KeywordDefinition pointDrain));
            Assert.AreEqual("点数汲取", pointDrain.DisplayName);
            Assert.AreEqual(KeywordCategory.Control, pointDrain.Category);

            foreach (string id in RolePassiveIds)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "缺少职业被动词条：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription), "描述不得为空：" + id);
                Assert.IsFalse(def.IsStackable, "职业被动不可叠层：" + id);
                Assert.AreEqual(KeywordCategory.Special, def.Category, "职业被动应归入特殊分类：" + id);
                Assert.IsTrue(def.ShortDescription.Contains("【") && def.ShortDescription.Contains("】"),
                    "职业被动描述应包含明确关联 【效果名】 引用：" + id);
                StringAssert.Contains("默认暴击", def.ShortDescription);
                StringAssert.Contains("%", def.ShortDescription);
                StringAssert.Contains("大招上限", def.ShortDescription);
            }

            // 4 核心乘区 + 12 新效果 + 6 属性与护盾效果 + 3 大招点数效果 + 4 回合概念 + 4 职业被动 = 33 项，全部可被 【效果名】 令牌精确解析
            var parser = new KeywordTextParser(catalog);
            foreach (KeywordDefinition def in catalog.All)
            {
                string token = "【" + def.DisplayName + "】";
                KeywordParseResult parsed = parser.Parse(token);
                Assert.AreEqual(1, parsed.Keywords.Count, "【效果名】 未解析：" + token);
                Assert.AreEqual(def.Id, parsed.Keywords[0].Id);
                Assert.AreEqual(1, parsed.Tokens.Count);
                Assert.IsTrue(parsed.Tokens[0].IsKeyword);
                Assert.AreEqual(token, parsed.Tokens[0].Text);
            }
        }

        [Test]
        public void KeywordTextParser_ParsesBracketedEffectWithNumericSuffix_AndRejectsLegacySquareBrackets()
        {
            var parser = new KeywordTextParser(KeywordCatalog.Default);
            const string text = "本次出手附加【暴击蓄力-100】并提高【破击提升-30】，同时保留旧格式[暴击蓄力-100]。";

            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(text, result.OriginalText);
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)));
            CollectionAssert.AreEqual(new[] { "暴击蓄力", "破击提升" }, result.Keywords.Select(k => k.DisplayName).ToArray());
            Assert.AreEqual(KeywordEffectIds.CritCharge, result.Keywords[0].Id);
            Assert.AreEqual(KeywordEffectIds.PierceRateUp, result.Keywords[1].Id);

            KeywordTextToken[] tokens = result.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(2, tokens.Length);
            CollectionAssert.AreEqual(new[] { "【暴击蓄力-100】", "【破击提升-30】" }, tokens.Select(t => t.Text).ToArray());
            Assert.AreEqual(KeywordEffectIds.CritCharge, tokens[0].Keyword.Id);
            Assert.AreEqual(KeywordEffectIds.PierceRateUp, tokens[1].Keyword.Id);

            // 旧 [] 方括号不再作为词条令牌解析
            Assert.AreEqual(0, parser.Parse("[暴击蓄力-100]").Keywords.Count);
            Assert.AreEqual(0, parser.Parse("[受伤降低]").Keywords.Count);

            // 非法数值后缀（空数值 / 无效果名）不误命中
            Assert.AreEqual(0, parser.Parse("【暴击蓄力-】").Keywords.Count);
            Assert.AreEqual(0, parser.Parse("【-100】").Keywords.Count);

            // 12 项新战斗效果均支持 【效果名-数值】 带后缀令牌
            foreach (string id in NewCombatEffectIds)
            {
                Assert.IsTrue(KeywordCatalog.Default.TryGetById(id, out KeywordDefinition def));
                KeywordParseResult suffixed = parser.Parse("【" + def.DisplayName + "-100】");
                Assert.AreEqual(1, suffixed.Keywords.Count, "带数值后缀解析失败：" + id);
                Assert.AreEqual(id, suffixed.Keywords[0].Id);
            }
        }

        [Test]
        public void KeywordTextParser_ParsesRolePassiveTokens_AndProfileDescriptionsContainOnlyRegisteredTokens()
        {
            var parser = new KeywordTextParser(KeywordCatalog.Default);
            var expectedPassiveIds = new Dictionary<RoleType, string>
            {
                { RoleType.DPS, KeywordEffectIds.PassiveDps },
                { RoleType.Tank, KeywordEffectIds.PassiveTank },
                { RoleType.Balanced, KeywordEffectIds.PassiveBalanced },
                { RoleType.Speedster, KeywordEffectIds.PassiveSpeedster }
            };

            foreach (RoleType role in Enum.GetValues(typeof(RoleType)).Cast<RoleType>())
            {
                string passiveId = CharacterProfileCatalog.GetRolePassiveKeywordId(role);
                string passiveName = CharacterProfileCatalog.GetRolePassiveName(role);
                string passiveDescription = CharacterProfileCatalog.GetRolePassiveDescription(role);

                Assert.AreEqual(expectedPassiveIds[role], passiveId, role.ToString());
                Assert.IsTrue(KeywordCatalog.Default.TryGetById(passiveId, out KeywordDefinition passiveDef));
                Assert.AreEqual(passiveName, passiveDef.DisplayName);

                KeywordParseResult parsed = parser.Parse(passiveDescription);
                Assert.AreEqual(passiveDescription, string.Concat(parsed.Tokens.Select(t => t.Text)));
                Assert.GreaterOrEqual(parsed.Keywords.Count, 2, "职业被动描述应至少包含被动名与关联效果令牌：" + role);
                Assert.AreEqual(passiveId, parsed.Keywords[0].Id, "职业被动描述首令牌应为自身：" + role);
                Assert.AreEqual("【" + passiveName + "】", parsed.Tokens.First(t => t.IsKeyword).Text);

                // 通过 CharacterBase（未知 UnitId 兜底）确认被动字段按职业挂载
                var unit = CreateUnit("未知单位_" + role, role, TeamSide.Player, 1);
                Assert.AreEqual(passiveName, unit.Profile.PassiveName, role.ToString());
                Assert.AreEqual(passiveDescription, unit.Profile.PassiveDescription, role.ToString());
            }

            // 全部 18 组默认档案的被动描述都能被解析器完整还原且不含未知令牌
            foreach (KeyValuePair<string, CharacterProfile> entry in CharacterProfileCatalog.Default.ProfilesByUnitId)
            {
                CharacterProfile profile = entry.Value;
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassiveName), entry.Key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassiveDescription), entry.Key);
                KeywordParseResult parsed = parser.Parse(profile.PassiveDescription);
                Assert.AreEqual(profile.PassiveDescription, string.Concat(parsed.Tokens.Select(t => t.Text)), entry.Key);
                Assert.GreaterOrEqual(parsed.Keywords.Count, 2, entry.Key);
                Assert.IsTrue(
                    parsed.Keywords[0].Id.StartsWith("kw_passive_", StringComparison.Ordinal),
                    "档案被动描述应以对应职业被动令牌开头：" + entry.Key);
                // 去重后全部令牌均应命中目录，不残留未匹配的 【...】 子串
                string expectedDescription = profile.PassiveDescription;
                foreach (KeywordTextToken token in parsed.Tokens.Where(t => t.IsKeyword))
                {
                    expectedDescription = expectedDescription.Replace(token.Text, string.Empty);
                }

                // 角色专有词条（CustomKeywords）不属于全局目录但由档案自带声明，放行其原文令牌
                if (profile.CustomKeywords != null)
                {
                    foreach (CharacterCustomKeyword customKeyword in profile.CustomKeywords)
                    {
                        expectedDescription = expectedDescription.Replace("【" + customKeyword.Name + "】", string.Empty);
                    }
                }

                Assert.IsFalse(expectedDescription.Contains("【"), "被动描述存在未登记令牌：" + entry.Key);
            }
        }

        [Test]
        public void EffectDefinitions_ExposeAll26CombatEffects_WithOneShotFlagsAndNoPassives()
        {
            IReadOnlyDictionary<string, EffectDefinition> defs = EffectDefinition.CreateAllEffectDefinitions();
            Assert.AreEqual(26, defs.Count);
            Assert.AreEqual(4, EffectDefinition.CreateCoreDamageDefinitions().Count);

            foreach (string id in NewCombatEffectIds)
            {
                Assert.IsTrue(defs.ContainsKey(id), "效果定义缺少新效果：" + id);
                EffectDefinition def = defs[id];
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.Description), "效果定义描述不得为空：" + id);
                bool expectedOneShot = id == KeywordEffectIds.CritCharge
                    || id == KeywordEffectIds.CritFatigue
                    || id == KeywordEffectIds.PierceCharge
                    || id == KeywordEffectIds.PierceFatigue;
                Assert.AreEqual(expectedOneShot, def.IsOneShot, "单次效果标记不正确：" + id);
            }

            foreach (string id in PointEffectIds)
            {
                Assert.IsTrue(defs.ContainsKey(id), "效果定义缺少大招点数效果：" + id);
                EffectDefinition pointDef = defs[id];
                Assert.IsFalse(string.IsNullOrWhiteSpace(pointDef.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(pointDef.Description), "点数效果定义描述不得为空：" + id);
                Assert.IsFalse(pointDef.IsOneShot, "大招点数效果不是单次效果：" + id);
            }

            foreach (string passiveId in RolePassiveIds)
            {
                Assert.IsFalse(defs.ContainsKey(passiveId), "职业被动不应混入 24 项战斗效果定义：" + passiveId);
            }

            Assert.IsTrue(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.CritCharge));
            Assert.IsTrue(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.CritFatigue));
            Assert.IsTrue(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.PierceCharge));
            Assert.IsTrue(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.PierceFatigue));
            Assert.IsFalse(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.CritRateUp));
            Assert.IsFalse(KeywordDamageModifier.IsOneShotKind(KeywordDamageModifierKind.PierceRateUp));
        }
    }
}
