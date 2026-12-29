using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T51 新写入遗物 JSON 全量巡检、特殊词条核对与运行时机制验收测试。
    /// </summary>
    public sealed class T51NewRelicsAuditAndRuntimeTests
    {
        private static string RelicsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Relics");
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");

        // ==================================================================
        // 1. 25 份遗物全量词条对齐与 0-warning 巡检
        // ==================================================================

        [Test]
        public void T51_01_All25Relics_ZeroWarnings_ZeroForbiddenChars_AndAllBracketTokensRegistered()
        {
            RelicCatalog relicCatalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> relicWarnings);
            KeywordCatalog keywordCatalog = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> keywordWarnings);

            Assert.AreEqual(0, relicWarnings.Count, "All 25 relic JSON files must load with zero warnings.");
            Assert.AreEqual(0, keywordWarnings.Count, "All 69 keyword JSON files must load with zero warnings.");
            Assert.AreEqual(25, relicCatalog.Count);
            Assert.AreEqual(69, keywordCatalog.Count);

            var parser = new KeywordTextParser(keywordCatalog);
            string[] files = Directory.GetFiles(RelicsDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Assert.AreEqual(25, files.Length);

            for (int i = 0; i < files.Length; i++)
            {
                string raw = File.ReadAllText(files[i]);
                StringAssert.DoesNotContain("\u25B6", raw, $"Forbidden U+25B6 found in {files[i]}.");
            }

            for (int i = 0; i < relicCatalog.All.Count; i++)
            {
                RelicDefinition relic = relicCatalog.All[i];
                string allowedSpecialInner = ExtractInnerBracket(relic.SpecialMechanismTag);

                AssertAllBracketTokensRegistered(parser, relic.EffectTag, allowedSpecialInner, $"{relic.RelicId}.effectTag");
                AssertAllBracketTokensRegistered(parser, relic.Description, allowedSpecialInner, $"{relic.RelicId}.description");

                for (int j = 0; j < relic.TriggerEffects.Count; j++)
                {
                    RelicEffectEntry fx = relic.TriggerEffects[j];
                    Assert.AreNotEqual(CombatTriggerTiming.None, fx.Trigger, $"{relic.RelicId}.{fx.EffectId} trigger cannot be None.");
                    Assert.AreNotEqual(CombatTriggerTiming.Custom, fx.Trigger, $"{relic.RelicId}.{fx.EffectId} trigger cannot be unknown Custom.");
                    Assert.AreNotEqual(CombatTargetSelector.None, fx.TargetScope, $"{relic.RelicId}.{fx.EffectId} targetScope cannot be None.");
                    Assert.AreNotEqual(CombatTargetSelector.Custom, fx.TargetScope, $"{relic.RelicId}.{fx.EffectId} targetScope cannot be unknown Custom.");
                    Assert.AreNotEqual(RelicEffectType.None, fx.EffectType, $"{relic.RelicId}.{fx.EffectId} effectType cannot be None.");
                    Assert.AreNotEqual(RelicEffectType.Custom, fx.EffectType, $"{relic.RelicId}.{fx.EffectId} effectType cannot be unknown Custom.");

                    if (!string.IsNullOrWhiteSpace(fx.KeywordToken))
                    {
                        AssertAllBracketTokensRegistered(parser, fx.KeywordToken, null, $"{relic.RelicId}.{fx.EffectId}.keywordToken");
                    }
                }
            }
        }

        // ==================================================================
        // 2. 新增 3 星特殊机制遗物：relic_astrolabe_core（星盘 · 【基准同频】）
        // ==================================================================

        [Test]
        public void T51_02_AstrolabeCore_BattleStartBoost_PerRoundDamageUp_AndRound4PlusBypassShieldBacklash()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(catalog.TryGetById("relic_astrolabe_core", out RelicDefinition astrolabeCore));
            Assert.AreEqual(3, astrolabeCore.Star);
            Assert.AreEqual(RarityTier.ThreeStar, astrolabeCore.Rarity);
            Assert.AreEqual("【基准同频】", astrolabeCore.SpecialMechanismTag);

            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, new[] { astrolabeCore }, basePriority: 100);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 25, defense: 5, speed: 12);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 20, defense: 5, speed: 10);
            ICharacterBase[] allies = { ally };
            ICharacterBase[] enemies = { enemy };

            // 开战：全队 +1 点数与 12% MaxHp 护盾（200 * 0.12 = 24）
            DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, roundIndex: 0, allies, enemies);
            Assert.AreEqual(1, ally.CurrentUltimatePoints);
            Assert.AreEqual(24, ally.CurrentShield);
            Assert.AreEqual(0, enemy.CurrentUltimatePoints);
            Assert.AreEqual(0, enemy.CurrentShield);

            // 第 1~3 回合开始：每回合 +10% 伤害提升，无误差反噬
            for (int r = 1; r <= 3; r++)
            {
                DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: r, allies, enemies);
                Assert.AreEqual(0.10 * r, ally.DamageUpRate, 1e-9, $"Round {r} should stack +10% DamageUp.");
                Assert.AreEqual(200, ally.CurrentHp, $"Round {r} must not trigger Round 4+ backlash.");
                Assert.AreEqual(24, ally.CurrentShield);
            }

            // 第 4 回合开始：继续 +10% 伤害提升（共 40%），并触发 6% MaxHp（12 HP）无视护盾反噬
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 4, allies, enemies);
            Assert.AreEqual(0.40, ally.DamageUpRate, 1e-9);
            Assert.AreEqual(24, ally.CurrentShield, "Round 4 backlash must bypass shield.");
            Assert.AreEqual(188, ally.CurrentHp, "Round 4 backlash must deduct 6% MaxHp (12) directly.");
            Assert.AreEqual(200, enemy.CurrentHp);

            // 第 5 回合开始：持续触发每回合 +10% 伤害提升与 6% 无视护盾反噬
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 5, allies, enemies);
            Assert.AreEqual(0.50, ally.DamageUpRate, 1e-9);
            Assert.AreEqual(24, ally.CurrentShield);
            Assert.AreEqual(176, ally.CurrentHp);
            Assert.AreEqual(0, dispatcher.Diagnostics.Count);
        }

        // ==================================================================
        // 3. 新增 5 件 2 星遗物运行态触发校验
        // ==================================================================

        [Test]
        public void T51_03_FiveNewTwoStarRelics_TriggerExpectedRuntimeEffectsWithZeroDiagnostics()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);

            // 1) relic_astrolabe_shard（星盘·碎片）：开战全队【伤害提升-8】
            RunRelicHookTest(catalog, "relic_astrolabe_shard", (bus, dispatcher, front, back, enemy) =>
            {
                DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, 0, new ICharacterBase[] { front, back }, new ICharacterBase[] { enemy });
                Assert.AreEqual(0.08, front.DamageUpRate, 1e-9);
                Assert.AreEqual(0.08, back.DamageUpRate, 1e-9);
                Assert.AreEqual(0.0, enemy.DamageUpRate, 1e-9);
                Assert.AreEqual(0, dispatcher.Diagnostics.Count);
            });

            // 2) relic_drift_chronometer（慢行时计）：仅第 1 大回合开始全队【受伤降低-10】
            RunRelicHookTest(catalog, "relic_drift_chronometer", (bus, dispatcher, front, back, enemy) =>
            {
                ICharacterBase[] allies = { front, back };
                ICharacterBase[] enemies = { enemy };
                DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, 1, allies, enemies);
                Assert.AreEqual(0.10, front.DamageTakenDownRate, 1e-9);
                Assert.AreEqual(0.10, back.DamageTakenDownRate, 1e-9);
                Assert.AreEqual(0.0, enemy.DamageTakenDownRate, 1e-9);

                // 第 2 回合不再重复叠加
                DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, 2, allies, enemies);
                Assert.AreEqual(0.10, front.DamageTakenDownRate, 1e-9);
                Assert.AreEqual(0.10, back.DamageTakenDownRate, 1e-9);
                Assert.AreEqual(0, dispatcher.Diagnostics.Count);
            });

            // 3) relic_ether_vial（冷凝以太瓶）：元素反应全队回复 4% MaxHp，每回合限 1 次
            RunRelicHookTest(catalog, "relic_ether_vial", (bus, dispatcher, front, back, enemy) =>
            {
                front.TakeDamage(40); // 200 -> 160
                back.TakeDamage(30);  // 100 -> 70
                ICharacterBase[] allies = { front, back };
                ICharacterBase[] enemies = { enemy };

                var ctxR1 = new CombatEffectContext(
                    timing: CombatTriggerTiming.OnElementReaction,
                    roundIndex: 1,
                    sourceUnit: front,
                    attacker: front,
                    targetUnit: enemy,
                    primaryTarget: enemy,
                    playerUnits: allies,
                    enemyUnits: enemies,
                    reactionType: ElementReactionType.Vaporize);

                // 第 1 回合第 1 次触发 -> front +8 (168), back +4 (74)
                bus.Dispatch(CombatTriggerTiming.OnElementReaction, ctxR1);
                Assert.AreEqual(168, front.CurrentHp);
                Assert.AreEqual(74, back.CurrentHp);

                // 第 1 回合第 2 次触发 -> 被 maxTriggersPerRound=1 拦截
                bus.Dispatch(CombatTriggerTiming.OnElementReaction, ctxR1);
                Assert.AreEqual(168, front.CurrentHp);
                Assert.AreEqual(74, back.CurrentHp);

                // 第 2 回合重置计数 -> 再次回复 front +8 (176), back +4 (78)
                var ctxR2 = new CombatEffectContext(
                    timing: CombatTriggerTiming.OnElementReaction,
                    roundIndex: 2,
                    sourceUnit: front,
                    attacker: front,
                    targetUnit: enemy,
                    primaryTarget: enemy,
                    playerUnits: allies,
                    enemyUnits: enemies,
                    reactionType: ElementReactionType.Melt);
                bus.Dispatch(CombatTriggerTiming.OnElementReaction, ctxR2);
                Assert.AreEqual(176, front.CurrentHp);
                Assert.AreEqual(78, back.CurrentHp);
                Assert.AreEqual(0, dispatcher.Diagnostics.Count);
            });

            // 4) relic_merchant_seal（渡星暗印）：开战全队【暴击提升-10】
            RunRelicHookTest(catalog, "relic_merchant_seal", (bus, dispatcher, front, back, enemy) =>
            {
                DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, 0, new ICharacterBase[] { front, back }, new ICharacterBase[] { enemy });
                Assert.AreEqual(0.10, front.CritRate, 1e-9);
                Assert.AreEqual(0.10, back.CritRate, 1e-9);
                Assert.AreEqual(0.0, enemy.CritRate, 1e-9);
                Assert.AreEqual(0, dispatcher.Diagnostics.Count);
            });

            // 5) relic_spark_ember（余温燃料棒）：开战全队【防御提升-2】【生命提升-10】，前排【灵盾-12】（200 -> 220 MaxHp 后 12% = 26 护盾）
            RunRelicHookTest(catalog, "relic_spark_ember", (bus, dispatcher, front, back, enemy) =>
            {
                DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, 0, new ICharacterBase[] { front, back }, new ICharacterBase[] { enemy });
                Assert.AreEqual(7, front.Defense, "Front-row ally should gain +2 DEF via 【防御提升-2】.");
                Assert.AreEqual(7, back.Defense, "Back-row ally should gain +2 DEF via 【防御提升-2】.");
                Assert.AreEqual(220, front.MaxHp, "Front-row ally should gain +10% MaxHp via 【生命提升-10】.");
                Assert.AreEqual(110, back.MaxHp, "Back-row ally should gain +10% MaxHp via 【生命提升-10】.");
                Assert.AreEqual(26, front.CurrentShield, "Front-row ally (boosted MaxHp 220) must gain 12% MaxHp shield (26) via 【灵盾-12】.");
                Assert.AreEqual(0, back.CurrentShield, "Back-row ally must not receive front-row-only shield.");
                Assert.AreEqual(0, enemy.CurrentShield);
                Assert.AreEqual(0, dispatcher.Diagnostics.Count);
            });
        }

        // ==================================================================
        // 4. 新增 8 件 1 星纯数值遗物常驻聚合 + 3 星常规/商店隔离复核
        // ==================================================================

        [Test]
        public void T51_04_EightNewOneStarRelics_ExecuteKeywordTriggerEffects_AndAstrolabeCoreIsolatedFromRegularPools()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            string[] eightOneStarIds =
            {
                "relic_alloy_plate",
                "relic_baffle_sheet",
                "relic_bearing_ring",
                "relic_brass_pinion",
                "relic_bulkhead_brace",
                "relic_capacitor_fuse",
                "relic_coolant_cell",
                "relic_focus_shard"
            };

            var inventory = new RelicInventory();
            for (int i = 0; i < eightOneStarIds.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(eightOneStarIds[i], out RelicDefinition relic));
                Assert.AreEqual(1, relic.Star);
                Assert.Greater(relic.TriggerEffects.Count, 0, $"T58 migrated 1-star relic '{relic.RelicId}' must use triggerEffects.");
                Assert.IsFalse(RelicDatabaseJsonLoader.HasNonZeroPassiveStatBonus(relic.PassiveStatBonus));
                Assert.IsTrue(inventory.TryAdd(relic));
            }

            // T58: 全部 8 件 1 星遗物均不再携带裸 passiveStatBonus，而是在开战通过标准词条结算
            Assert.IsFalse(RelicDatabaseJsonLoader.HasNonZeroPassiveStatBonus(inventory.ComputeTotalStatBonus()));

            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, inventory.OwnedRelics, basePriority: 100);

            CharacterBase ally = CreateUnit("p_all8", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e_all8", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 20, defense: 10, speed: 10);
            DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, roundIndex: 0, new ICharacterBase[] { ally }, new ICharacterBase[] { enemy });

            Assert.AreEqual(23, ally.Attack, "relic_brass_pinion 【攻击提升-3】");
            Assert.AreEqual(8, ally.Defense, "relic_alloy_plate 【防御提升-3】");
            Assert.AreEqual(12, ally.Speed, "relic_bearing_ring 【速度提升-2】");
            Assert.AreEqual(210, ally.MaxHp, "relic_bulkhead_brace 【生命提升-5】");
            Assert.AreEqual(210, ally.CurrentHp, "relic_bulkhead_brace 【生命提升-5】");
            Assert.AreEqual(0.05, ally.DamageUpRate, 1e-9, "relic_capacitor_fuse 【伤害提升-5】");
            Assert.AreEqual(25, ally.CurrentShield, "relic_coolant_cell 【护盾-25】");
            Assert.AreEqual(2, ally.FlatDamageDownAmount, "relic_baffle_sheet 【固伤降低-2】");
            Assert.AreEqual(6, enemy.Defense, "relic_focus_shard 【防御降低-4】");
            Assert.AreEqual(0, dispatcher.Diagnostics.Count);

            // 验证 relic_astrolabe_core（3★）严格隔离于常规奖励/商店池，仅可通过 Boss 池掉落
            var resolver = new RewardPoolResolver(catalog);
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(51));
            bool sawAstrolabeCoreInBoss = false;

            for (int seed = 1; seed <= 120; seed++)
            {
                NodeRewardBundle elite = resolver.ResolveRewards(MapNodeType.Elite, buffSystem, new SeededRandomSource(seed * 19));
                Assert.AreNotEqual("relic_astrolabe_core", elite.RelicChoices[0].RelicId);

                IReadOnlyList<ShopItemOfferDefinition> shopOffers = ShopRoomController.RollDynamicRelicOffers(
                    catalog, Array.Empty<string>(), slotCount: 3, currentLayer: 6, random: new SeededRandomSource(seed * 23));
                Assert.IsFalse(shopOffers.Any(o => o.TargetId == "relic_astrolabe_core"));

                NodeRewardBundle boss = resolver.ResolveRewards(MapNodeType.Boss, buffSystem, new SeededRandomSource(seed * 37));
                if (boss.GuaranteedRelic != null && boss.GuaranteedRelic.RelicId == "relic_astrolabe_core")
                {
                    sawAstrolabeCoreInBoss = true;
                }
            }

            Assert.IsTrue(sawAstrolabeCoreInBoss, "3-star relic_astrolabe_core should be obtainable from Boss pool.");
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static string ExtractInnerBracket(string rawTag)
        {
            if (string.IsNullOrWhiteSpace(rawTag))
            {
                return null;
            }

            string trimmed = rawTag.Trim();
            return trimmed.Length >= 2 && trimmed[0] == '【' && trimmed[trimmed.Length - 1] == '】'
                ? trimmed.Substring(1, trimmed.Length - 2)
                : trimmed;
        }

        private static void AssertAllBracketTokensRegistered(
            KeywordTextParser parser,
            string text,
            string allowedSpecialMechanismInner,
            string context)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int idx = 0;
            while (idx < text.Length)
            {
                int open = text.IndexOf('【', idx);
                if (open < 0)
                {
                    break;
                }

                int close = text.IndexOf('】', open + 1);
                if (close < 0)
                {
                    break;
                }

                string token = text.Substring(open, close - open + 1);
                string inner = text.Substring(open + 1, close - open - 1);
                idx = close + 1;

                if (!string.IsNullOrEmpty(allowedSpecialMechanismInner)
                    && StringComparer.Ordinal.Equals(inner, allowedSpecialMechanismInner))
                {
                    continue;
                }

                Assert.IsTrue(
                    parser.TryParseSingleToken(token, out KeywordTextToken parsed) && parsed.IsKeyword,
                    $"Unregistered bracket token '{token}' found in {context}: {text}");
            }
        }

        private static void RunRelicHookTest(
            RelicCatalog catalog,
            string relicId,
            Action<CombatEffectHookBus, RelicEffectDispatcher, CharacterBase, CharacterBase, CharacterBase> assertAction)
        {
            Assert.IsTrue(catalog.TryGetById(relicId, out RelicDefinition relic), $"Missing relic '{relicId}'.");
            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, new[] { relic }, basePriority: 100);

            CharacterBase front = CreateUnit("p_front", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 20, defense: 5, speed: 12);
            CharacterBase back = CreateUnit("p_back", TeamSide.Player, slotIndex: 7, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e_front", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 20, defense: 5, speed: 10);
            assertAction(bus, dispatcher, front, back, enemy);
        }

        private static void DispatchTiming(
            CombatEffectHookBus bus,
            CombatTriggerTiming timing,
            int roundIndex,
            IReadOnlyList<ICharacterBase> allies,
            IReadOnlyList<ICharacterBase> enemies)
        {
            bus.Dispatch(timing, new CombatEffectContext(
                timing: timing,
                roundIndex: roundIndex,
                playerUnits: allies,
                enemyUnits: enemies));
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide side,
            int slotIndex,
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slotIndex,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                critDamageBonus: 0.0);
        }
    }
}
