using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    public sealed class T43RelicTriggerEffectsTests
    {
        private static string RelicsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Relics");

        // ==================================================================
        // 1. SchemaVersion 1 向下兼容与 SchemaVersion 2 解析/降级
        // ==================================================================

        [Test]
        public void RelicDatabaseJsonLoader_SchemaV1_BackwardCompatible_ZeroWarningsAndEmptyTriggerEffects()
        {
            const string v1Json = @"{
                ""schemaVersion"": 1,
                ""relicId"": ""relic_legacy_v1"",
                ""displayName"": ""旧版遗物"",
                ""rarity"": ""TwoStar"",
                ""description"": ""旧版常驻攻击 +4。"",
                ""effectTag"": ""【攻击提升-4】"",
                ""passiveStatBonus"": {
                    ""attackFlat"": 4
                }
            }";

            RelicDefinition relic = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                v1Json,
                out IReadOnlyList<string> warnings,
                "relic_legacy_v1.json");

            Assert.AreEqual(2, RelicDatabaseJsonLoader.CurrentSchemaVersion);
            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual("relic_legacy_v1", relic.RelicId);
            Assert.AreEqual(4, relic.PassiveStatBonus.AttackFlat);
            Assert.IsNotNull(relic.TriggerEffects);
            Assert.AreEqual(0, relic.TriggerEffects.Count);
        }

        [Test]
        public void RelicDatabaseJsonLoader_SchemaV2_ParsesTriggerEffectsAndExtraParams()
        {
            const string v2Json = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_v2_test"",
                ""displayName"": ""星盾装置"",
                ""rarity"": ""ThreeStar"",
                ""description"": ""开战时为全体友方施加护盾与【暴击提升-15】。"",
                ""effectTag"": ""【暴击提升-15】"",
                ""triggerEffects"": [
                    {
                        ""effectId"": ""open_shield"",
                        ""isEnabled"": true,
                        ""trigger"": ""OnBattleStart"",
                        ""targetScope"": ""AllAliveAllies"",
                        ""effectType"": ""AddShield"",
                        ""keywordToken"": ""【护盾-30】"",
                        ""value"": 30,
                        ""duration"": 2,
                        ""extraParams"": {
                            ""sourceTag"": ""relic_v2"",
                            ""stackable"": true
                        }
                    },
                    {
                        ""effectId"": ""open_crit"",
                        ""isEnabled"": false,
                        ""trigger"": ""OnFullRoundStart"",
                        ""targetScope"": ""FrontRowAllies"",
                        ""effectType"": ""ApplyKeywordStatus"",
                        ""keywordToken"": ""【暴击提升-15】"",
                        ""value"": 15
                    }
                ]
            }";

            RelicDefinition relic = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                v2Json,
                out IReadOnlyList<string> warnings,
                "relic_v2_test.json");

            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(2, relic.TriggerEffects.Count);

            RelicEffectEntry first = relic.TriggerEffects[0];
            Assert.AreEqual("open_shield", first.EffectId);
            Assert.IsTrue(first.IsEnabled);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, first.Trigger);
            Assert.AreEqual("OnBattleStart", first.RawTrigger);
            Assert.AreEqual(CombatTargetSelector.AllAliveAllies, first.TargetScope);
            Assert.AreEqual(RelicEffectType.AddShield, first.EffectType);
            Assert.AreEqual("【护盾-30】", first.KeywordToken);
            Assert.AreEqual(30.0, first.Value.Value, 1e-9);
            Assert.AreEqual(2, first.Duration.Value);
            Assert.AreEqual("relic_v2", first.ExtraParams["sourceTag"]);
            Assert.AreEqual("true", first.ExtraParams["stackable"]);

            RelicEffectEntry second = relic.TriggerEffects[1];
            Assert.AreEqual("open_crit", second.EffectId);
            Assert.IsFalse(second.IsEnabled);
            Assert.AreEqual(CombatTriggerTiming.OnFullRoundStart, second.Trigger);
            Assert.AreEqual(CombatTargetSelector.FrontRowAllies, second.TargetScope);
            Assert.AreEqual(RelicEffectType.ApplyKeywordStatus, second.EffectType);
        }

        [Test]
        public void RelicDatabaseJsonLoader_UnknownTriggerTargetEffectType_DegradesToCustomWithNonBlockingWarnings()
        {
            const string futureJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_future_ext"",
                ""displayName"": ""未来遗物"",
                ""rarity"": ""ThreeStar"",
                ""description"": ""包含未知触发器与效果类型的前向兼容测试。"",
                ""effectTag"": ""【未来词条】"",
                ""triggerEffects"": [
                    {
                        ""effectId"": ""future_fx"",
                        ""isEnabled"": true,
                        ""trigger"": ""OnQuantumCollapse"",
                        ""targetScope"": ""RandomDiagonalAllies"",
                        ""effectType"": ""SummonStarClone"",
                        ""value"": 1
                    }
                ]
            }";

            RelicDefinition relic = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                futureJson,
                out IReadOnlyList<string> warnings,
                "relic_future_ext.json");

            Assert.AreEqual(1, relic.TriggerEffects.Count);
            RelicEffectEntry entry = relic.TriggerEffects[0];
            Assert.AreEqual(CombatTriggerTiming.Custom, entry.Trigger);
            Assert.AreEqual("OnQuantumCollapse", entry.RawTrigger);
            Assert.AreEqual(CombatTargetSelector.Custom, entry.TargetScope);
            Assert.AreEqual("RandomDiagonalAllies", entry.RawTargetScope);
            Assert.AreEqual(RelicEffectType.Custom, entry.EffectType);
            Assert.AreEqual("SummonStarClone", entry.RawEffectType);
            Assert.GreaterOrEqual(warnings.Count, 3, "Unknown trigger, targetScope, and effectType should each emit a non-blocking warning.");
        }

        [Test]
        public void RelicDatabaseJsonLoader_DuplicateEffectIdOrNegativeDuration_ThrowsValidationException()
        {
            const string dupEffectJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_dup_fx"",
                ""displayName"": ""重复效果"",
                ""description"": ""重复 effectId 测试。"",
                ""effectTag"": ""【暴击提升-10】"",
                ""triggerEffects"": [
                    { ""effectId"": ""same_id"", ""trigger"": ""OnBattleStart"", ""targetScope"": ""AllAliveAllies"", ""effectType"": ""ApplyKeywordStatus"" },
                    { ""effectId"": ""same_id"", ""trigger"": ""OnBattleStart"", ""targetScope"": ""AllAliveAllies"", ""effectType"": ""ApplyKeywordStatus"" }
                ]
            }";

            const string negDurationJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_neg_dur"",
                ""displayName"": ""负持续回合"",
                ""description"": ""负 duration 测试。"",
                ""effectTag"": ""【护盾-10】"",
                ""triggerEffects"": [
                    { ""effectId"": ""neg_dur"", ""trigger"": ""OnBattleStart"", ""targetScope"": ""AllAliveAllies"", ""effectType"": ""AddShield"", ""value"": 10, ""duration"": -1 }
                ]
            }";

            Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(dupEffectJson, "dup_fx.json"));
            Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(negDurationJson, "neg_dur.json"));
        }

        [Test]
        public void RelicDatabaseJsonLoader_LoadsAll25ProductionRelics_ZeroWarningsAnd15HaveTriggerEffects()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Production relic JSONs should load with zero warnings.");
            Assert.AreEqual(25, catalog.Count);

            string[] expectedTriggeredIds =
            {
                "relic_astral_siphon",
                "relic_astrolabe_core",
                "relic_astrolabe_shard",
                "relic_bastion_heart",
                "relic_cancerous_corona",
                "relic_drift_chronometer",
                "relic_echo_blackbox",
                "relic_ether_vial",
                "relic_merchant_seal",
                "relic_pulse_capacitor",
                "relic_shatter_lens",
                "relic_solar_core",
                "relic_spark_ember",
                "relic_vanguard_emblem",
                "relic_void_pendulum"
            };

            for (int i = 0; i < expectedTriggeredIds.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(expectedTriggeredIds[i], out RelicDefinition relic));
                Assert.Greater(relic.TriggerEffects.Count, 0, $"Relic '{expectedTriggeredIds[i]}' should define triggerEffects.");
            }

            Assert.IsTrue(catalog.TryGetById("relic_shatter_lens", out RelicDefinition shatterLens));
            Assert.AreEqual(2, shatterLens.TriggerEffects.Count);
            Assert.IsTrue(catalog.TryGetById("relic_astrolabe_core", out RelicDefinition astrolabeCore));
            Assert.AreEqual(4, astrolabeCore.TriggerEffects.Count);
        }

        // ==================================================================
        // 2. RelicEffectDispatcher 注册、去重、优先级与异常隔离
        // ==================================================================

        [Test]
        public void RelicEffectDispatcher_RegistersHookIdFormat_DeduplicatesAndRespectsPriority()
        {
            var bus = new CombatEffectHookBus();
            var order = new List<string>();

            // 先放一个更高优先级的房间钩子（priority 50）与一个更低优先级的尾部钩子（priority 200）
            bus.Register(new DelegateProbeHook("probe:early", CombatTriggerTiming.OnBattleStart, 50, _ => order.Add("early")));
            bus.Register(new DelegateProbeHook("probe:late", CombatTriggerTiming.OnBattleStart, 200, _ => order.Add("late")));

            var relicA = new RelicDefinition(
                "relic_a",
                "遗物A",
                "开战加护盾",
                "【护盾-15】",
                RarityTier.TwoStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        "shield_fx",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        value: 15)
                });

            var dispatcher = new RelicEffectDispatcher();
            IReadOnlyList<string> firstIds = dispatcher.RegisterRelics(bus, new[] { relicA }, basePriority: 100);
            // 重复注册同一遗物，应按 HookId 去重覆盖而不重复叠加
            IReadOnlyList<string> secondIds = dispatcher.RegisterRelics(bus, new[] { relicA }, basePriority: 100);

            Assert.AreEqual(1, firstIds.Count);
            Assert.AreEqual("relic:relic_a:shield_fx", firstIds[0]);
            Assert.AreEqual(1, secondIds.Count);
            Assert.AreEqual(1, dispatcher.RegisteredHookIds.Count);
            Assert.AreEqual(3, bus.RegisteredHookCount);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);

            // 验证优先级：early(50) -> relic(100) -> late(200)
            bus.Register(new DelegateProbeHook("probe:after_relic", CombatTriggerTiming.OnBattleStart, 150, _ =>
            {
                Assert.AreEqual(15, ally.CurrentShield, "Relic hook (priority 100) should execute before priority 150.");
                order.Add("after_relic");
            }));

            bus.Dispatch(CombatTriggerTiming.OnBattleStart, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBattleStart,
                playerUnits: new ICharacterBase[] { ally },
                enemyUnits: new ICharacterBase[] { enemy }));

            Assert.AreEqual(15, ally.CurrentShield, "Duplicate registration must not double-apply shield.");
            CollectionAssert.AreEqual(new[] { "early", "after_relic", "late" }, order);

            dispatcher.UnregisterAll(bus);
            Assert.AreEqual(0, dispatcher.RegisteredHookIds.Count);
            Assert.AreEqual(3, bus.RegisteredHookCount);
        }

        [Test]
        public void RelicEffectDispatcher_AddShieldModifyPointsAndUnknownEffectType_HandledGracefully()
        {
            var diagnostics = new List<string>();
            var bus = new CombatEffectHookBus(strictMode: false, diagnosticSink: diagnostics.Add);
            var dispatcher = new RelicEffectDispatcher(diagnostics.Add);

            var testRelic = new RelicDefinition(
                "relic_multi_fx",
                "多效测试遗物",
                "测试护盾、点数与未知效果跳过",
                "【护盾-25】",
                RarityTier.ThreeStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        "disabled_fx",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        isEnabled: false,
                        value: 999),
                    new RelicEffectEntry(
                        "custom_trigger_fx",
                        CombatTriggerTiming.Custom,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        rawTrigger: "OnFutureTrigger",
                        value: 50),
                    new RelicEffectEntry(
                        "shield_fx",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        value: 25),
                    new RelicEffectEntry(
                        "points_fx",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.ModifyPoints,
                        value: 2),
                    new RelicEffectEntry(
                        "unknown_effect_fx",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.Custom,
                        rawEffectType: "SummonMeteor")
                });

            dispatcher.RegisterRelics(bus, new[] { testRelic }, basePriority: 100);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);

            bus.Dispatch(CombatTriggerTiming.OnBattleStart, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBattleStart,
                playerUnits: new ICharacterBase[] { ally },
                enemyUnits: new ICharacterBase[] { enemy }));

            Assert.AreEqual(25, ally.CurrentShield);
            Assert.AreEqual(2, ally.CurrentUltimatePoints);
            Assert.AreEqual(0, enemy.CurrentShield);
            Assert.AreEqual(0, enemy.CurrentUltimatePoints);
            Assert.GreaterOrEqual(diagnostics.Count, 2, "Custom trigger and unknown effectType should record diagnostics.");
        }

        [Test]
        public void RelicEffectDispatcher_ExceptionIsolation_ThrowingHookDoesNotBlockSubsequentRelicHook()
        {
            var diagnostics = new List<string>();
            var bus = new CombatEffectHookBus(strictMode: false, diagnosticSink: diagnostics.Add);

            bus.Register(new DelegateProbeHook(
                "probe:throwing",
                CombatTriggerTiming.OnBattleStart,
                priority: 50,
                _ => throw new InvalidOperationException("Simulated hook failure")));

            var shieldRelic = new RelicDefinition(
                "relic_safe",
                "稳健护盾",
                "异常隔离后仍正常施加护盾",
                "【护盾-20】",
                RarityTier.TwoStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        "safe_shield",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        value: 20)
                });

            var dispatcher = new RelicEffectDispatcher(diagnostics.Add);
            dispatcher.RegisterRelics(bus, new[] { shieldRelic }, basePriority: 100);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);

            Assert.DoesNotThrow(() => bus.Dispatch(CombatTriggerTiming.OnBattleStart, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBattleStart,
                playerUnits: new ICharacterBase[] { ally },
                enemyUnits: new ICharacterBase[] { enemy })));

            Assert.AreEqual(20, ally.CurrentShield);
            Assert.IsTrue(diagnostics.Exists(m => m.Contains("probe:throwing")));
        }

        // ==================================================================
        // 3. 6 件生产遗物在 BattlePipeline 中真实触发对应词条效果
        // ==================================================================

        [Test]
        public void BattlePipeline_All6ProductionRelics_TriggerRealCombatEffectsFromJson()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count);

            // 1) relic_astral_siphon：【点数获取-1】
            RunSingleRelicBattleCheck(catalog, "relic_astral_siphon", (ally, enemy) =>
            {
                Assert.AreEqual(1, ally.CurrentUltimatePoints, "relic_astral_siphon should grant +1 ultimate point.");
                Assert.AreEqual(0, enemy.CurrentUltimatePoints);
            });

            // 2) relic_bastion_heart：【受伤降低-12】
            RunSingleRelicBattleCheck(catalog, "relic_bastion_heart", (ally, enemy) =>
            {
                Assert.AreEqual(0.12, ally.DamageTakenDownRate, 1e-9, "relic_bastion_heart should apply 12% damage taken down.");
                Assert.AreEqual(0.0, enemy.DamageTakenDownRate, 1e-9);
            });

            // 3) relic_pulse_capacitor：【破击提升-10】
            RunSingleRelicBattleCheck(catalog, "relic_pulse_capacitor", (ally, enemy) =>
            {
                Assert.AreEqual(0.10, ally.PierceRate, 1e-9, "relic_pulse_capacitor should apply 10% pierce rate boost.");
                Assert.AreEqual(0.0, enemy.PierceRate, 1e-9);
            });

            // 4) relic_shatter_lens：【暴击提升-15】【暴伤提升-20】
            RunSingleRelicBattleCheck(catalog, "relic_shatter_lens", (ally, enemy) =>
            {
                Assert.AreEqual(0.15, ally.CritRate, 1e-9, "relic_shatter_lens should apply 15% crit rate boost.");
                Assert.AreEqual(0.20, ally.CritDamageBonus, 1e-9, "relic_shatter_lens should apply 20% crit damage bonus.");
                Assert.AreEqual(0.0, enemy.CritRate, 1e-9);
                Assert.AreEqual(0.0, enemy.CritDamageBonus, 1e-9);
            });

            // 5) relic_solar_core：【伤害提升-12】
            RunSingleRelicBattleCheck(catalog, "relic_solar_core", (ally, enemy) =>
            {
                Assert.AreEqual(0.12, ally.DamageUpRate, 1e-9, "relic_solar_core should apply 12% damage up.");
                Assert.AreEqual(0.0, enemy.DamageUpRate, 1e-9);
            });

            // 6) relic_vanguard_emblem：【格挡强化-10】
            RunSingleRelicBattleCheck(catalog, "relic_vanguard_emblem", (ally, enemy) =>
            {
                Assert.AreEqual(0.10, ally.BlockRate, 1e-9, "relic_vanguard_emblem should apply 10% block rate boost.");
                Assert.AreEqual(0.0, enemy.BlockRate, 1e-9);
            });
        }

        [Test]
        public void BattlePipeline_RelicsCoexistWithRoomRulesOnSharedHookBus()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(catalog.TryGetById("relic_solar_core", out RelicDefinition solarCore));

            var sharedBus = new CombatEffectHookBus();
            var roomRuleDispatcher = new RoomRuleDispatcher();
            var roomRule = new CombatRoomRuleDefinition(
                ruleId: "rule_enemy_shield",
                displayName: "敌方护盾",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "AllAliveEnemies",
                value: 30);
            roomRuleDispatcher.RegisterRules(sharedBus, new[] { roomRule }, basePriority: 0);

            var pipeline = new BattlePipeline(GameConfig.Default);
            pipeline.SetEffectHookBus(sharedBus);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 120, attack: 25, defense: 5, speed: 12);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 120, attack: 20, defense: 5, speed: 10);

            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { solarCore });

            Assert.AreEqual(30, enemy.CurrentShield, "Room rule should execute on shared bus.");
            Assert.AreEqual(0.12, ally.DamageUpRate, 1e-9, "Relic effect should also execute on shared bus.");
            Assert.AreEqual(0, ally.CurrentShield);
            Assert.AreEqual(0.0, enemy.DamageUpRate, 1e-9);
        }

        private static void RunSingleRelicBattleCheck(
            RelicCatalog catalog,
            string relicId,
            Action<CharacterBase, CharacterBase> assertAction)
        {
            Assert.IsTrue(catalog.TryGetById(relicId, out RelicDefinition relic), $"Relic '{relicId}' not found.");

            var pipeline = new BattlePipeline(GameConfig.Default);
            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 120, attack: 25, defense: 5, speed: 12);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 120, attack: 20, defense: 5, speed: 10);

            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { relic });

            assertAction(ally, enemy);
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

        private sealed class DelegateProbeHook : ICombatEffectHook
        {
            private readonly Action<CombatEffectContext> _callback;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming { get; }
            public int Priority { get; }

            public DelegateProbeHook(
                string hookId,
                CombatTriggerTiming triggerTiming,
                int priority,
                Action<CombatEffectContext> callback)
            {
                HookId = hookId;
                TriggerTiming = triggerTiming;
                Priority = priority;
                _callback = callback;
            }

            public bool CanTrigger(CombatEffectContext context) => true;

            public void Execute(CombatEffectContext context)
            {
                _callback?.Invoke(context);
            }
        }
    }
}
