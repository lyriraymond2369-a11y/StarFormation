using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T50 遗物星级（1~3★）、碎片化叙事字段、3 星特殊机制遗物与 Reward/Shop 接入验收测试。
    /// </summary>
    public sealed class T50RelicStarAndMechanismTests
    {
        private static string RelicsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Relics");
        private static string RoomsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Rooms");

        // ==================================================================
        // 1. Schema 新字段 0-warning 解析、star/rarity 语义镜像与冲突报错
        // ==================================================================

        [Test]
        public void T50_01_SchemaFields_ZeroWarningParse_StarRarityMirrorAndDefaults()
        {
            const string starOnlyJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_star_only"",
                ""displayName"": ""单星样本"",
                ""star"": 1,
                ""description"": ""全队获得【攻击提升-2】。"",
                ""effectTag"": ""【攻击提升-2】"",
                ""loreText"": ""从深空残骸中打捞的测试铭片。"",
                ""loreTag"": ""LORE_BEACON_ECHO"",
                ""faction"": ""star_track_neutrals"",
                ""originTag"": ""ORIGIN_STAR_TRACK_SCOUT"",
                ""eventThreadId"": ""THREAD_BROKEN_SPINDLE"",
                ""specialMechanismTag"": ""【测试机制】""
            }";

            RelicDefinition starOnly = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                starOnlyJson,
                out IReadOnlyList<string> warnings1,
                "star_only.json");

            Assert.AreEqual(0, warnings1.Count);
            Assert.AreEqual(1, starOnly.Star);
            Assert.AreEqual(RarityTier.OneStar, starOnly.Rarity);
            Assert.AreEqual("从深空残骸中打捞的测试铭片。", starOnly.LoreText);
            Assert.AreEqual("LORE_BEACON_ECHO", starOnly.LoreTag);
            Assert.AreEqual("star_track_neutrals", starOnly.Faction);
            Assert.AreEqual("ORIGIN_STAR_TRACK_SCOUT", starOnly.OriginTag);
            Assert.AreEqual("THREAD_BROKEN_SPINDLE", starOnly.EventThreadId);
            Assert.AreEqual("【测试机制】", starOnly.SpecialMechanismTag);

            const string rarityOnlyJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_rarity_only"",
                ""displayName"": ""三星样本"",
                ""rarity"": ""ThreeStar"",
                ""description"": ""全队获得【暴击提升-10】。"",
                ""effectTag"": ""【暴击提升-10】""
            }";

            RelicDefinition rarityOnly = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                rarityOnlyJson,
                out IReadOnlyList<string> warnings2,
                "rarity_only.json");

            Assert.AreEqual(0, warnings2.Count);
            Assert.AreEqual(3, rarityOnly.Star);
            Assert.AreEqual(RarityTier.ThreeStar, rarityOnly.Rarity);
            Assert.AreEqual(string.Empty, rarityOnly.LoreText);
            Assert.IsNull(rarityOnly.LoreTag);
            Assert.IsNull(rarityOnly.Faction);
            Assert.IsNull(rarityOnly.OriginTag);
            Assert.IsNull(rarityOnly.EventThreadId);
            Assert.IsNull(rarityOnly.SpecialMechanismTag);

            const string defaultTierJson = @"{
                ""relicId"": ""relic_default_tier"",
                ""displayName"": ""缺省星级样本"",
                ""description"": ""缺省默认二星。"",
                ""effectTag"": ""【攻击提升-1】""
            }";

            RelicDefinition defaultTier = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                defaultTierJson,
                out IReadOnlyList<string> warnings3,
                "default_tier.json");

            Assert.AreEqual(0, warnings3.Count);
            Assert.AreEqual(2, defaultTier.Star);
            Assert.AreEqual(RarityTier.TwoStar, defaultTier.Rarity);
        }

        [Test]
        public void T50_02_StarRarityConflict_InvalidStarAndForbiddenChar_ThrowValidationException()
        {
            const string conflictJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_conflict"",
                ""displayName"": ""冲突样本"",
                ""star"": 1,
                ""rarity"": ""ThreeStar"",
                ""description"": ""星级冲突测试。"",
                ""effectTag"": ""【攻击提升-1】""
            }";

            RelicDataValidationException conflictEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(conflictJson, "conflict.json"));
            Assert.AreEqual("star", conflictEx.FieldPath);

            const string outOfRangeStarJson = @"{
                ""relicId"": ""relic_star4"",
                ""displayName"": ""越界星级"",
                ""star"": 4,
                ""description"": ""星级越界。"",
                ""effectTag"": ""【攻击提升-1】""
            }";
            RelicDataValidationException rangeEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(outOfRangeStarJson, "star4.json"));
            Assert.AreEqual("star", rangeEx.FieldPath);

            const string floatStarJson = @"{
                ""relicId"": ""relic_star_float"",
                ""displayName"": ""小数星级"",
                ""star"": 2.5,
                ""description"": ""小数星级。"",
                ""effectTag"": ""【攻击提升-1】""
            }";
            Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(floatStarJson, "star_float.json"));

            string badLoreJson = @"{
                ""relicId"": ""relic_bad_lore"",
                ""displayName"": ""禁字符叙事"",
                ""star"": 2,
                ""description"": ""普通描述"",
                ""effectTag"": ""【攻击提升-1】"",
                ""loreText"": ""包含禁用三角 " + "\u25B6" + @" 符号""
            }";
            RelicDataValidationException loreEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(badLoreJson, "bad_lore.json"));
            Assert.AreEqual("loreText", loreEx.FieldPath);
        }

        // ==================================================================
        // 2. 25 件生产遗物 JSON 加载、分级与商店文案校验
        // ==================================================================

        [Test]
        public void T50_03_Production25Relics_StarDistributionNarrativeAndShopTextSynced()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "All 32 production relic JSON files must load with zero warnings.");
            Assert.AreEqual(32, catalog.Count);

            string[] expectedStoryOneStar =
            {
                "relic_star_compass",
                "relic_aegis_prism",
                "relic_vanguard_emblem",
                "relic_pulse_capacitor"
            };
            string[] expectedPureStatOneStar =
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
            string[] expectedTwoStar =
            {
                "relic_solar_core",
                "relic_bastion_heart",
                "relic_shatter_lens",
                "relic_astral_siphon",
                "relic_astrolabe_shard",
                "relic_drift_chronometer",
                "relic_ether_vial",
                "relic_merchant_seal",
                "relic_spark_ember"
            };
            string[] expectedThreeStar =
            {
                "relic_void_pendulum",
                "relic_cancerous_corona",
                "relic_echo_blackbox",
                "relic_astrolabe_core"
            };

            Assert.AreEqual(14, catalog.GetByRarity(RarityTier.OneStar).Count);
            Assert.AreEqual(11, catalog.GetByRarity(RarityTier.TwoStar).Count);
            Assert.AreEqual(7, catalog.GetByRarity(RarityTier.ThreeStar).Count);

            for (int i = 0; i < expectedStoryOneStar.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(expectedStoryOneStar[i], out RelicDefinition relic));
                Assert.AreEqual(1, relic.Star);
                Assert.AreEqual(RarityTier.OneStar, relic.Rarity);
                AssertNarrativeMetadataPopulated(relic, requireEventThread: true);
                Assert.IsNull(relic.SpecialMechanismTag);
            }

            for (int i = 0; i < expectedPureStatOneStar.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(expectedPureStatOneStar[i], out RelicDefinition relic));
                Assert.AreEqual(1, relic.Star);
                Assert.AreEqual(RarityTier.OneStar, relic.Rarity);
                AssertNarrativeMetadataPopulated(relic, requireEventThread: false);
                Assert.IsNull(relic.SpecialMechanismTag);
                Assert.Greater(relic.TriggerEffects.Count, 0, $"T58 migrated 1-star relic '{relic.RelicId}' must define keyword triggerEffects.");
                Assert.IsFalse(
                    RelicDatabaseJsonLoader.HasNonZeroPassiveStatBonus(relic.PassiveStatBonus),
                    $"T58 migrated 1-star relic '{relic.RelicId}' must not carry raw passiveStatBonus.");
            }

            for (int i = 0; i < expectedTwoStar.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(expectedTwoStar[i], out RelicDefinition relic));
                Assert.AreEqual(2, relic.Star);
                Assert.AreEqual(RarityTier.TwoStar, relic.Rarity);
                AssertNarrativeMetadataPopulated(relic, requireEventThread: true);
                Assert.IsNull(relic.SpecialMechanismTag);
            }

            for (int i = 0; i < expectedThreeStar.Length; i++)
            {
                Assert.IsTrue(catalog.TryGetById(expectedThreeStar[i], out RelicDefinition relic));
                Assert.AreEqual(3, relic.Star);
                Assert.AreEqual(RarityTier.ThreeStar, relic.Rarity);
                AssertNarrativeMetadataPopulated(relic, requireEventThread: true);
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.SpecialMechanismTag), $"3-star relic '{relic.RelicId}' must define specialMechanismTag.");
                Assert.GreaterOrEqual(relic.TriggerEffects.Count, 3);
            }

            // 校验 ROOM_SHP_渡星商暗舱.json 中 relic_astral_siphon 的“二星”文案已修正
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.IsTrue(roomDb.TryGetRoom("ROOM_SHP_渡星商暗舱", out RoomDefinition darkShop));
            ShopItemOfferDefinition siphonOffer = darkShop.ShopPayload.Offers.First(o => o.OfferId == "OFFER_VIP_ASTRAL_SIPHON");
            StringAssert.Contains("二星", siphonOffer.Description);
            StringAssert.DoesNotContain("三星", siphonOffer.Description);
        }

        // ==================================================================
        // 3. 3 件 3 星特殊机制遗物运行态触发、回合约束与频次/阵营过滤
        // ==================================================================

        [Test]
        public void T50_04_VoidPendulum_GrantsRounds1To2BurstAndRound3BypassShieldBacklashOnly()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(catalog.TryGetById("relic_void_pendulum", out RelicDefinition pendulum));

            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, new[] { pendulum }, basePriority: 100);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 10);

            // Round 1: +1 点数，+18% 伤害提升
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 1, allies: new[] { ally }, enemies: new[] { enemy });
            Assert.AreEqual(1, ally.CurrentUltimatePoints);
            Assert.AreEqual(0.18, ally.DamageUpRate, 1e-9);
            Assert.AreEqual(100, ally.CurrentHp);
            Assert.AreEqual(0, enemy.CurrentUltimatePoints);
            Assert.AreEqual(0.0, enemy.DamageUpRate, 1e-9);

            // Round 2: 再 +1 点数，再 +18% 伤害提升（共 +36%）
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 2, allies: new[] { ally }, enemies: new[] { enemy });
            Assert.AreEqual(2, ally.CurrentUltimatePoints);
            Assert.AreEqual(0.36, ally.DamageUpRate, 1e-9);
            Assert.AreEqual(100, ally.CurrentHp);

            // Round 3: 即使拥有 50 点护盾，仍无视护盾扣除 12% 最大生命（12 HP）并 -1 点数，不再增伤
            ally.GainShield(50);
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 3, allies: new[] { ally }, enemies: new[] { enemy });
            Assert.AreEqual(50, ally.CurrentShield, "Round 3 backlash must bypass shield.");
            Assert.AreEqual(88, ally.CurrentHp, "Round 3 backlash must deal 12% MaxHp (12) direct HP damage.");
            Assert.AreEqual(1, ally.CurrentUltimatePoints, "Round 3 backlash must reduce ultimate points by 1.");
            Assert.AreEqual(0.36, ally.DamageUpRate, 1e-9, "Round 3 must not grant additional DamageUp.");
            Assert.AreEqual(100, enemy.CurrentHp);

            // Round 4: 既不再增伤也不再反噬
            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 4, allies: new[] { ally }, enemies: new[] { enemy });
            Assert.AreEqual(88, ally.CurrentHp);
            Assert.AreEqual(1, ally.CurrentUltimatePoints);
            Assert.AreEqual(0.36, ally.DamageUpRate, 1e-9);
            Assert.AreEqual(0, dispatcher.Diagnostics.Count);
        }

        [Test]
        public void T50_05_CancerousCorona_BattleStartVulnerability_ReactionSplashSurgeAndPerRoundCap()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(catalog.TryGetById("relic_cancerous_corona", out RelicDefinition corona));

            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, new[] { corona }, basePriority: 100);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 20, defense: 5, speed: 12);
            // 敌方九宫格（列主序：前排 1/2/3，中排 4/5/6，后排 7/8/9）
            // 主受击者 eCenter 在槽位 2 (row=1, col=0)；十字相邻为 1 (row=0,col=0)、3 (row=2,col=0)、5 (row=1,col=1)；槽位 9 (row=2,col=2) 不相邻
            CharacterBase eCenter = CreateUnit("e_center", TeamSide.Enemy, slotIndex: 2, maxHp: 100, attack: 10, defense: 0, speed: 8);
            CharacterBase eTop = CreateUnit("e_top", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 10, defense: 0, speed: 8);
            CharacterBase eMid = CreateUnit("e_mid", TeamSide.Enemy, slotIndex: 5, maxHp: 200, attack: 10, defense: 0, speed: 8);
            CharacterBase eFar = CreateUnit("e_far", TeamSide.Enemy, slotIndex: 9, maxHp: 100, attack: 10, defense: 0, speed: 8);
            ICharacterBase[] allies = { ally };
            ICharacterBase[] enemies = { eTop, eCenter, eMid, eFar };

            // 1) 开战代价：我方全体【受伤提升-10】
            DispatchTiming(bus, CombatTriggerTiming.OnBattleStart, roundIndex: 0, allies: allies, enemies: enemies);
            Assert.AreEqual(0.10, ally.DamageTakenUpRate, 1e-9);
            Assert.AreEqual(0.0, eCenter.DamageTakenUpRate, 1e-9);

            // 2) 敌方触发元素反应时，应被 triggerSideFilter="PlayerAttacker" 拦截
            bus.Dispatch(CombatTriggerTiming.OnElementReaction, new CombatEffectContext(
                timing: CombatTriggerTiming.OnElementReaction,
                roundIndex: 1,
                sourceUnit: eCenter,
                attacker: eCenter,
                targetUnit: ally,
                primaryTarget: ally,
                playerUnits: allies,
                enemyUnits: enemies,
                reactionType: ElementReactionType.Vaporize));
            Assert.AreEqual(0.0, ally.BattleSurgeBonusRate, 1e-9);
            Assert.AreEqual(100, eTop.CurrentHp);

            // 3) 第 1 大回合我方第 1 次元素反应 -> 相邻敌方受 8% MaxHp 溅射（eTop -8, eMid -16），eFar 与 eCenter 不受溅射，我方获得【战役激增-6】
            DispatchPlayerReaction(bus, roundIndex: 1, ally, eCenter, allies, enemies);
            Assert.AreEqual(92, eTop.CurrentHp);
            Assert.AreEqual(184, eMid.CurrentHp);
            Assert.AreEqual(100, eCenter.CurrentHp);
            Assert.AreEqual(100, eFar.CurrentHp);
            Assert.AreEqual(0.06, ally.BattleSurgeBonusRate, 1e-9);

            // 4) 第 1 大回合第 2 次元素反应 -> 正常触发（2/2）
            DispatchPlayerReaction(bus, roundIndex: 1, ally, eCenter, allies, enemies);
            Assert.AreEqual(84, eTop.CurrentHp);
            Assert.AreEqual(168, eMid.CurrentHp);
            Assert.AreEqual(0.12, ally.BattleSurgeBonusRate, 1e-9);

            // 5) 第 1 大回合第 3 次元素反应 -> 达到 maxTriggersPerRound=2 上限，拦截不触发
            DispatchPlayerReaction(bus, roundIndex: 1, ally, eCenter, allies, enemies);
            Assert.AreEqual(84, eTop.CurrentHp, "3rd reaction in Round 1 must be capped by maxTriggersPerRound=2.");
            Assert.AreEqual(168, eMid.CurrentHp);
            Assert.AreEqual(0.12, ally.BattleSurgeBonusRate, 1e-9);

            // 6) 进入第 2 大回合 -> 频次计数重置，再次正常触发
            DispatchPlayerReaction(bus, roundIndex: 2, ally, eCenter, allies, enemies);
            Assert.AreEqual(76, eTop.CurrentHp);
            Assert.AreEqual(152, eMid.CurrentHp);
            Assert.AreEqual(0.18, ally.BattleSurgeBonusRate, 1e-9);
            Assert.AreEqual(0, dispatcher.Diagnostics.Count);
        }

        [Test]
        public void T50_06_EchoBlackbox_FrontRowRevive_FirstAllyBrinkOfDeathShieldAndPointReserveOncePerBattle()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(catalog.TryGetById("relic_echo_blackbox", out RelicDefinition blackbox));

            var pipeline = new BattlePipeline(
                config: new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 5, totalStages: 3, maxRounds: 20),
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(101));

            // 前排槽位 1 + 后排槽位 7；敌方高攻一击打穿前排触发【死亡复生-30】与【逆时校盾】
            CharacterBase frontAlly = CreateUnit("p_front", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 10, defense: 0, speed: 5);
            CharacterBase backAlly = CreateUnit("p_back", TeamSide.Player, slotIndex: 7, maxHp: 120, attack: 10, defense: 0, speed: 4);
            CharacterBase heavyEnemy = CreateUnit("e_heavy", TeamSide.Enemy, slotIndex: 1, maxHp: 500, attack: 150, defense: 0, speed: 20);

            pipeline.Initialize(
                new ICharacterBase[] { frontAlly, backAlly },
                new ICharacterBase[] { heavyEnemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { blackbox });

            // 开战时仅前排获得【死亡复生-30】
            Assert.AreEqual(1, frontAlly.DeathReviveStacks, "Front-row ally must receive DeathRevive-30 at battle start.");
            Assert.AreEqual(0, backAlly.DeathReviveStacks, "Back-row ally must not receive front-row-only DeathRevive.");

            // 执行第 1 回合：敌方先手一击触发前排【死亡复生-30】-> 触发 OnBeforeDeath -> 全体存活友方获 25% MaxHp 护盾 + 【点数储备】
            pipeline.StepRound();
            Assert.IsTrue(frontAlly.IsAlive, "Front ally should survive first lethal hit via DeathRevive-30.");
            Assert.AreEqual(0, frontAlly.DeathReviveStacks, "DeathRevive stack should be consumed.");
            Assert.AreEqual(25, frontAlly.CurrentShield, "Front ally (MaxHp 100) should gain 25% MaxHp shield.");
            Assert.AreEqual(30, backAlly.CurrentShield, "Back ally (MaxHp 120) should gain 25% MaxHp shield.");
            // 注意：第 1 回合我方出手时会消费【点数储备】充满大招点数并放招，故通过事件流验证【点数储备】与护盾确实已触发
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e => e.DetailText != null && e.DetailText.Contains("分意识黑匣") && e.DetailText.Contains("点数储备")),
                "Echo Blackbox should emit PointReserve trigger event on first ally brink of death.");

            // 独立验证 OnBeforeDeath 的 PlayerOnly 过滤与 maxTriggersPerBattle=1 严格单次限制
            var bus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RelicEffectDispatcher();
            dispatcher.RegisterRelics(bus, new[] { blackbox }, basePriority: 100);

            CharacterBase p1 = CreateUnit("solo_p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 10, defense: 0, speed: 10);
            CharacterBase p2 = CreateUnit("solo_p2", TeamSide.Player, slotIndex: 7, maxHp: 200, attack: 10, defense: 0, speed: 10);
            CharacterBase e1 = CreateUnit("solo_e1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 10, defense: 0, speed: 10);
            ICharacterBase[] pTeam = { p1, p2 };
            ICharacterBase[] eTeam = { e1 };

            // 敌方死亡前触发 -> 被 PlayerOnly 忽略
            bus.Dispatch(CombatTriggerTiming.OnBeforeDeath, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBeforeDeath,
                roundIndex: 1,
                sourceUnit: e1,
                targetUnit: e1,
                playerUnits: pTeam,
                enemyUnits: eTeam));
            Assert.AreEqual(0, p1.CurrentShield);
            Assert.IsFalse(p1.HasPointReserve);

            // 我方首次濒死 -> 触发（p1 +25 盾、p2 +50 盾、全员【点数储备】）
            bus.Dispatch(CombatTriggerTiming.OnBeforeDeath, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBeforeDeath,
                roundIndex: 1,
                sourceUnit: p1,
                targetUnit: p1,
                playerUnits: pTeam,
                enemyUnits: eTeam));
            Assert.AreEqual(25, p1.CurrentShield);
            Assert.AreEqual(50, p2.CurrentShield);
            Assert.IsTrue(p1.HasPointReserve);
            Assert.IsTrue(p2.HasPointReserve);

            // 我方第二次濒死 -> 受 maxTriggersPerBattle=1 拦截，不再叠加护盾
            bus.Dispatch(CombatTriggerTiming.OnBeforeDeath, new CombatEffectContext(
                timing: CombatTriggerTiming.OnBeforeDeath,
                roundIndex: 2,
                sourceUnit: p2,
                targetUnit: p2,
                playerUnits: pTeam,
                enemyUnits: eTeam));
            Assert.AreEqual(25, p1.CurrentShield, "Second OnBeforeDeath must not re-trigger Echo Blackbox.");
            Assert.AreEqual(50, p2.CurrentShield);
        }

        [Test]
        public void T50_07_RelicEffectDispatcher_HealPercentPrimitiveAndUnknownSideFilterGracefulSkip()
        {
            var diagnostics = new List<string>();
            var bus = new CombatEffectHookBus(strictMode: false, diagnosticSink: diagnostics.Add);
            var dispatcher = new RelicEffectDispatcher(diagnostics.Add);

            var customRelic = new RelicDefinition(
                relicId: "relic_heal_test",
                displayName: "星火疗愈仪",
                description: "回复 20% 最大生命。",
                effectTag: "【生命恢复-20】",
                rarity: RarityTier.TwoStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "heal_pct",
                        trigger: CombatTriggerTiming.OnFullRoundStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.HealPercent,
                        value: 0.20),
                    new RelicEffectEntry(
                        effectId: "bad_side_filter",
                        trigger: CombatTriggerTiming.OnFullRoundStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.AddShield,
                        value: 50,
                        triggerSideFilter: "UnknownSideMode")
                });

            dispatcher.RegisterRelics(bus, new[] { customRelic }, basePriority: 100);

            CharacterBase wounded = CreateUnit("w1", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 10, defense: 0, speed: 10);
            wounded.TakeDamage(100);
            Assert.AreEqual(100, wounded.CurrentHp);

            DispatchTiming(bus, CombatTriggerTiming.OnFullRoundStart, roundIndex: 1, allies: new[] { wounded }, enemies: Array.Empty<CharacterBase>());

            Assert.AreEqual(140, wounded.CurrentHp, "HealPercent 0.20 should heal 40 HP on 200 MaxHp unit.");
            Assert.AreEqual(0, wounded.CurrentShield, "Unknown triggerSideFilter must not fire effect.");
            Assert.IsTrue(diagnostics.Any(d => d.Contains("UnknownSideMode")));
        }

        // ==================================================================
        // 4. RewardPoolResolver 权重、3 星严格隔离与 Boss 平滑降级
        // ==================================================================

        [Test]
        public void T50_08_RewardPoolResolver_WeightsThreeStarIsolationAndBossSmoothDowngrade()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            var resolver = new RewardPoolResolver(catalog);
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(7));

            // 1) 校验默认遗物权重表：Battle(80/20/0), Elite/Reward(45/55/0), Boss(0/35/65)
            NodeRewardTierProfile battle = resolver.GetTierProfile(MapNodeType.Battle);
            NodeRewardTierProfile elite = resolver.GetTierProfile(MapNodeType.Elite);
            NodeRewardTierProfile reward = resolver.GetTierProfile(MapNodeType.Reward);
            NodeRewardTierProfile boss = resolver.GetTierProfile(MapNodeType.Boss);

            Assert.AreEqual(80, battle.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(20, battle.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(0, battle.RelicRarityWeights[RarityTier.ThreeStar]);

            Assert.AreEqual(45, elite.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(55, elite.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(0, elite.RelicRarityWeights[RarityTier.ThreeStar]);
            Assert.AreSame(elite, reward);

            Assert.AreEqual(0, boss.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(35, boss.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(65, boss.RelicRarityWeights[RarityTier.ThreeStar]);

            // 2) 300 样本统计：Battle 保底 / Elite / Reward 严禁出现任何 3 星遗物；Boss 仅产出 2~3 星且 3 星占多数
            int battleOne = 0;
            int battleTwo = 0;
            int eliteOne = 0;
            int eliteTwo = 0;
            int bossTwo = 0;
            int bossThree = 0;

            for (int seed = 1; seed <= 300; seed++)
            {
                NodeRewardBundle battlePity = resolver.ResolveRewardsWithAntiRepeatAndPity(
                    MapNodeType.Battle,
                    buffSystem,
                    new SeededRandomSource(seed * 13),
                    baseRelicChance: 0.0,
                    noRelicStreakCount: 3);
                Assert.IsTrue(battlePity.HasRelicReward);
                Assert.AreNotEqual(RarityTier.ThreeStar, battlePity.RelicChoices[0].Rarity, "Battle pity must never drop 3-star relic.");
                if (battlePity.RelicChoices[0].Rarity == RarityTier.OneStar) battleOne++; else battleTwo++;

                NodeRewardBundle eliteRoll = resolver.ResolveRewards(MapNodeType.Elite, buffSystem, new SeededRandomSource(seed * 29));
                Assert.AreEqual(1, eliteRoll.RelicChoices.Count);
                Assert.AreNotEqual(RarityTier.ThreeStar, eliteRoll.RelicChoices[0].Rarity, "Elite must never drop 3-star relic.");
                if (eliteRoll.RelicChoices[0].Rarity == RarityTier.OneStar) eliteOne++; else eliteTwo++;

                NodeRewardBundle rewardRoll = resolver.ResolveRewards(MapNodeType.Reward, buffSystem, new SeededRandomSource(seed * 41));
                Assert.AreEqual(1, rewardRoll.RelicChoices.Count);
                Assert.AreNotEqual(RarityTier.ThreeStar, rewardRoll.RelicChoices[0].Rarity, "Reward room must never drop 3-star relic.");

                NodeRewardBundle bossRoll = resolver.ResolveRewards(MapNodeType.Boss, buffSystem, new SeededRandomSource(seed * 53));
                Assert.IsNotNull(bossRoll.GuaranteedRelic);
                Assert.AreNotEqual(RarityTier.OneStar, bossRoll.GuaranteedRelic.Rarity, "Boss must not drop 1-star while 2~3 star exist.");
                if (bossRoll.GuaranteedRelic.Rarity == RarityTier.TwoStar) bossTwo++; else bossThree++;
            }

            Assert.Greater(battleOne, battleTwo, $"Battle (80/20) should favor 1-star over 2-star (got {battleOne} vs {battleTwo}).");
            Assert.Greater(eliteOne, 0);
            Assert.Greater(eliteTwo, 0);
            Assert.Greater(bossThree, bossTwo, $"Boss (0/35/65) should favor 3-star over 2-star (got {bossThree} vs {bossTwo}).");

            // 3) 极限 3 星隔离：当全部 21 件 1~2 星均已持有（仅剩 4 件 3 星）时，Elite / Reward / Battle 保底必须返回空而不是泄漏 3 星
            string[] allOneAndTwoIds = catalog.All
                .Where(r => r.Rarity != RarityTier.ThreeStar)
                .Select(r => r.RelicId)
                .ToArray();
            Assert.AreEqual(25, allOneAndTwoIds.Length);

            NodeRewardBundle eliteExhausted = resolver.ResolveRewards(
                MapNodeType.Elite, buffSystem, new SeededRandomSource(99), ownedRelicIds: allOneAndTwoIds);
            Assert.IsFalse(eliteExhausted.HasRelicReward, "Elite must return no relic rather than leaking 3-star when 1~2 star pool is empty.");

            NodeRewardBundle battlePityExhausted = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Battle, buffSystem, new SeededRandomSource(100), ownedRelicIds: allOneAndTwoIds, noRelicStreakCount: 5);
            Assert.IsFalse(battlePityExhausted.HasRelicReward, "Battle pity must not leak 3-star when 1~2 star pool is empty.");

            NodeRewardBundle bossOnlyThreeLeft = resolver.ResolveRewards(
                MapNodeType.Boss, buffSystem, new SeededRandomSource(101), ownedRelicIds: allOneAndTwoIds);
            Assert.IsNotNull(bossOnlyThreeLeft.GuaranteedRelic);
            Assert.AreEqual(RarityTier.ThreeStar, bossOnlyThreeLeft.GuaranteedRelic.Rarity);

            // 4) Boss 平滑降级：3★ 抽空 -> 2★；3★ 与 2★ 均抽空 -> 平滑降级到 1★
            string[] allThreeIds = catalog.GetByRarity(RarityTier.ThreeStar).Select(r => r.RelicId).ToArray();
            NodeRewardBundle bossDowngradeToTwo = resolver.ResolveRewards(
                MapNodeType.Boss, buffSystem, new SeededRandomSource(102), ownedRelicIds: allThreeIds);
            Assert.IsNotNull(bossDowngradeToTwo.GuaranteedRelic);
            Assert.AreEqual(RarityTier.TwoStar, bossDowngradeToTwo.GuaranteedRelic.Rarity);

            string[] allTwoAndThreeIds = catalog.All
                .Where(r => r.Rarity != RarityTier.OneStar)
                .Select(r => r.RelicId)
                .ToArray();
            NodeRewardBundle bossDowngradeToOne = resolver.ResolveRewards(
                MapNodeType.Boss, buffSystem, new SeededRandomSource(103), ownedRelicIds: allTwoAndThreeIds);
            Assert.IsNotNull(bossDowngradeToOne.GuaranteedRelic);
            Assert.AreEqual(RarityTier.OneStar, bossDowngradeToOne.GuaranteedRelic.Rarity);
        }

        // ==================================================================
        // 5. ShopRoomController 按星级基础定价与常规刷新池分层隔离
        // ==================================================================

        [Test]
        public void T50_09_ShopRoomController_TierBasePricing_LayeredPoolAndThreeStarIsolation()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);

            // 1) 基础参考价：1★=75 / 2★=115 / 3★=190
            Assert.AreEqual(75, ShopRoomController.GetBaseRelicPrice(RarityTier.OneStar));
            Assert.AreEqual(115, ShopRoomController.GetBaseRelicPrice(RarityTier.TwoStar));
            Assert.AreEqual(190, ShopRoomController.GetBaseRelicPrice(RarityTier.ThreeStar));
            Assert.AreEqual(75, ShopRoomController.GetBaseRelicPrice(1));
            Assert.AreEqual(115, ShopRoomController.GetBaseRelicPrice(2));
            Assert.AreEqual(190, ShopRoomController.GetBaseRelicPrice(3));

            // JSON 显式 price 优先；price == 0 的遗物自动回落到星级基准价
            var explicitPriceOffer = new ShopItemOfferDefinition("o1", "折价目镜", "Relic", price: 85, targetId: "relic_shatter_lens");
            var autoPriceOffer = new ShopItemOfferDefinition("o2", "标准目镜", "Relic", price: 0, targetId: "relic_shatter_lens");
            Assert.AreEqual(85, ShopRoomController.ResolveEffectiveOfferPrice(explicitPriceOffer, catalog));
            Assert.AreEqual(115, ShopRoomController.ResolveEffectiveOfferPrice(autoPriceOffer, catalog));

            // 2) 层数分档权重：1~4 层 70/30，5 层起 40/60
            ShopRoomController.GetRegularRelicPoolWeights(1, out int w1Early, out int w2Early);
            Assert.AreEqual(70, w1Early);
            Assert.AreEqual(30, w2Early);
            ShopRoomController.GetRegularRelicPoolWeights(4, out int w1Boundary, out int w2Boundary);
            Assert.AreEqual(70, w1Boundary);
            Assert.AreEqual(30, w2Boundary);
            ShopRoomController.GetRegularRelicPoolWeights(5, out int w1Late, out int w2Late);
            Assert.AreEqual(40, w1Late);
            Assert.AreEqual(60, w2Late);

            // 3) 动态抽取 300 次：严禁出现 3★，自动填价与 LoreText，且 1~4 层 1★ 占比显著高于 5+ 层
            int earlyOneCount = 0;
            int earlyTwoCount = 0;
            int lateOneCount = 0;
            int lateTwoCount = 0;

            for (int seed = 1; seed <= 300; seed++)
            {
                IReadOnlyList<ShopItemOfferDefinition> earlyOffers = ShopRoomController.RollDynamicRelicOffers(
                    catalog, Array.Empty<string>(), slotCount: 2, currentLayer: 2, random: new SeededRandomSource(seed * 17));
                Assert.AreEqual(2, earlyOffers.Count);
                Assert.AreNotEqual(earlyOffers[0].TargetId, earlyOffers[1].TargetId, "Dynamic offers in same roll must be distinct.");

                for (int i = 0; i < earlyOffers.Count; i++)
                {
                    Assert.IsTrue(catalog.TryGetById(earlyOffers[i].TargetId, out RelicDefinition relic));
                    Assert.AreNotEqual(RarityTier.ThreeStar, relic.Rarity, "Shop regular pool must strictly isolate 3-star relics.");
                    Assert.AreEqual(ShopRoomController.GetBaseRelicPrice(relic.Rarity), earlyOffers[i].Price);
                    Assert.AreEqual(relic.LoreText, earlyOffers[i].LoreText);
                    if (relic.Rarity == RarityTier.OneStar) earlyOneCount++; else earlyTwoCount++;
                }

                IReadOnlyList<ShopItemOfferDefinition> lateOffers = ShopRoomController.RollDynamicRelicOffers(
                    catalog, Array.Empty<string>(), slotCount: 1, currentLayer: 6, random: new SeededRandomSource(seed * 31));
                Assert.AreEqual(1, lateOffers.Count);
                Assert.IsTrue(catalog.TryGetById(lateOffers[0].TargetId, out RelicDefinition lateRelic));
                Assert.AreNotEqual(RarityTier.ThreeStar, lateRelic.Rarity);
                if (lateRelic.Rarity == RarityTier.OneStar) lateOneCount++; else lateTwoCount++;
            }

            Assert.Greater(earlyOneCount, earlyTwoCount, $"Layers 1~4 (70/30) should favor 1-star (got {earlyOneCount} vs {earlyTwoCount}).");
            Assert.Greater(lateTwoCount, lateOneCount, $"Layers 5+ (40/60) should favor 2-star (got {lateTwoCount} vs {lateOneCount}).");

            // 4) 1~2 星全部已持有时，常规刷新池返回空列表（彻底隔离 3 星）
            string[] allNonThreeIds = catalog.All
                .Where(r => r.Rarity != RarityTier.ThreeStar)
                .Select(r => r.RelicId)
                .ToArray();
            IReadOnlyList<ShopItemOfferDefinition> emptyWhenOnlyThreeLeft = ShopRoomController.RollDynamicRelicOffers(
                catalog, allNonThreeIds, slotCount: 2, currentLayer: 8, random: new SeededRandomSource(777));
            Assert.AreEqual(0, emptyWhenOnlyThreeLeft.Count, "Regular shop pool must return empty rather than leaking 3-star relics.");

            // 5) 实测 ShopRoomController.TryRefreshWithDynamicRelics 结合真实商店房间 JSON
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.IsTrue(roomDb.TryGetRoom("ROOM_SHP_渡星商暗舱", out RoomDefinition shopRoom));
            var shop = new ShopRoomController(shopRoom);
            int currency = 200;

            Assert.IsTrue(shop.TryRefreshWithDynamicRelics(
                ref currency,
                catalog,
                ownedRelicIds: Array.Empty<string>(),
                currentLayer: 3,
                random: new SeededRandomSource(2026),
                out int paid1,
                out _));
            Assert.AreEqual(25, paid1);
            Assert.AreEqual(175, currency);
            Assert.AreEqual(40, shop.CurrentRefreshCost);

            IReadOnlyList<ShopOfferRuntimeState> relicStates = shop.GetOffersBySection(
                ShopSectionKind.Relic, currency, relicCatalog: catalog);
            Assert.GreaterOrEqual(relicStates.Count, 2);
            for (int i = 0; i < relicStates.Count; i++)
            {
                Assert.IsTrue(catalog.TryGetById(relicStates[i].Definition.TargetId, out RelicDefinition r));
                Assert.AreNotEqual(RarityTier.ThreeStar, r.Rarity, "Dynamic shop refresh must never put 3-star relic on shelf.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(relicStates[i].LoreText), "Relic runtime state should carry LoreText.");
            }
        }

        // ==================================================================
        // 6. 硬约束校验（Core 无引擎依赖、无 InputSystem、无 U+25B6）
        // ==================================================================

        [Test]
        public void T50_10_HardConstraints_CorePure_UiNoInputSystem_AndZeroForbiddenTriangle()
        {
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            string uiAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "UI", "StarGrid.UI.asmdef");
            StringAssert.Contains("\"noEngineReferences\": true", File.ReadAllText(coreAsmdefPath));
            StringAssert.DoesNotContain("Unity.InputSystem", File.ReadAllText(uiAsmdefPath));

            string[] relicJsonFiles = Directory.GetFiles(RelicsDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Assert.AreEqual(32, relicJsonFiles.Length);
            for (int i = 0; i < relicJsonFiles.Length; i++)
            {
                StringAssert.DoesNotContain("\u25B6", File.ReadAllText(relicJsonFiles[i]), "Forbidden U+25B6 in " + relicJsonFiles[i]);
            }

            string[] coreFiles =
            {
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicDefinition.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicEffectEntry.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicCatalog.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicDatabaseJsonLoader.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Combat", "RelicEffectDispatcher.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Reward", "RewardPoolResolver.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Rooms", "ShopRoomController.cs")
            };

            for (int i = 0; i < coreFiles.Length; i++)
            {
                string source = File.ReadAllText(coreFiles[i]);
                StringAssert.DoesNotContain("using UnityEngine", source, coreFiles[i]);
                StringAssert.DoesNotContain("using UnityEditor", source, coreFiles[i]);
                StringAssert.DoesNotContain("\u25B6", source, coreFiles[i]);
            }
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static void AssertNarrativeMetadataPopulated(RelicDefinition relic, bool requireEventThread = true)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(relic.LoreText), $"Missing loreText on {relic.RelicId}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(relic.LoreTag), $"Missing loreTag on {relic.RelicId}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(relic.Faction), $"Missing faction on {relic.RelicId}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(relic.OriginTag), $"Missing originTag on {relic.RelicId}");
            if (requireEventThread)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.EventThreadId), $"Missing eventThreadId on {relic.RelicId}");
            }

            StringAssert.DoesNotContain("\u25B6", relic.LoreText);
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

        private static void DispatchPlayerReaction(
            CombatEffectHookBus bus,
            int roundIndex,
            ICharacterBase attacker,
            ICharacterBase target,
            IReadOnlyList<ICharacterBase> allies,
            IReadOnlyList<ICharacterBase> enemies)
        {
            bus.Dispatch(CombatTriggerTiming.OnElementReaction, new CombatEffectContext(
                timing: CombatTriggerTiming.OnElementReaction,
                roundIndex: roundIndex,
                sourceUnit: attacker,
                attacker: attacker,
                targetUnit: target,
                primaryTarget: target,
                playerUnits: allies,
                enemyUnits: enemies,
                reactionType: ElementReactionType.Vaporize));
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
