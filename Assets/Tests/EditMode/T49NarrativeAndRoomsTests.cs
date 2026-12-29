using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.UI.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T49NarrativeAndRoomsTests
    {
        private static readonly string CharactersDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Characters"));

        private static readonly string RoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        private static CharacterBase CreateTestUnit(
            string unitId,
            RoleType roleType = RoleType.Balanced,
            int maxHp = 200,
            int initialHp = 200)
        {
            var unit = new CharacterBase(
                roleType: roleType,
                teamSide: TeamSide.Player,
                slotIndex: 1,
                randomSource: new SeededRandomSource(42),
                instanceId: unitId,
                maxHpOverride: maxHp,
                attackOverride: 40,
                defenseOverride: 10,
                speedOverride: 15);
            if (initialHp < maxHp)
            {
                unit.TakeDamage(maxHp - initialHp);
            }

            return unit;
        }

        // ==================================================================
        // 1. 旧 JSON 零报错向后兼容（Character + Room 缺省叙事字段）
        // ==================================================================

        [Test]
        public void T49_01_LegacyJsonWithoutNarrativeFields_ParsesZeroErrorsAndZeroWarnings()
        {
            const string legacyCharJson = @"{
                ""schemaVersion"": 2,
                ""unitId"": ""LEGACY_TEST_UNIT"",
                ""displayName"": ""旧版测试体"",
                ""title"": ""兼容验证"",
                ""roleType"": ""Balanced"",
                ""rarity"": ""OneStar"",
                ""maxHp"": 120,
                ""attack"": 30,
                ""defense"": 10,
                ""speed"": 12,
                ""basicAttack"": { ""name"": ""普攻"", ""description"": ""基础攻击。"", ""multiplier"": 1.0 },
                ""ultimate"": { ""name"": ""大招"", ""description"": ""强力攻击。"", ""multiplier"": 1.5 }
            }";

            CharacterProfileDto charDto = CharacterDatabaseJsonLoader.ParseProfileDto(legacyCharJson, "legacy_char.json");
            Assert.IsNull(charDto.Faction);
            Assert.IsNull(charDto.OriginTag);
            Assert.IsNull(charDto.DialogueHooks);

            CharacterDefinition def = charDto.ToCharacterDefinition();
            Assert.IsNull(def.Faction);
            Assert.IsNull(def.OriginTag);
            Assert.IsNull(def.DialogueHooks);

            const string legacyRoomJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_LEGACY_COMPAT"",
                ""displayName"": ""旧版事件"",
                ""nodeType"": ""Event"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 100,
                ""event"": {
                    ""bodyText"": ""旧事件正文"",
                    ""choices"": [
                        {
                            ""choiceId"": ""c1"",
                            ""label"": ""旧选项"",
                            ""requirementTag"": ""has_scout"",
                            ""resultTexts"": [""旧结果""],
                            ""outcomes"": [{ ""kind"": ""ModifyCurrency"", ""value"": 10 }]
                        }
                    ]
                }
            }";

            RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                legacyRoomJson,
                out IReadOnlyList<string> warnings,
                "legacy_room.json");

            Assert.AreEqual(0, warnings.Count);
            Assert.IsNull(room.LoreTag);
            Assert.IsNull(room.EventThreadId);
            Assert.AreEqual(0, room.ConditionTags.Count);
            Assert.AreEqual("has_scout", room.EventPayload.Choices[0].RequirementTag);
            Assert.AreEqual(0, room.EventPayload.Choices[0].ConditionTags.Count);
        }

        // ==================================================================
        // 2. 新叙事字段反序列化与往返（4 核心角色 + 房间磁盘 JSON）
        // ==================================================================

        [Test]
        public void T49_02_NarrativeFieldsDeserializationAndRoundTrip_CharactersAndRooms()
        {
            CharacterDatabase charDb = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            string[] coreHeroIds = { "寂灭_时空", "星灵_疾风落叶", "星灵_磐岩黄金", "星灵_霜星天鹅" };
            for (int i = 0; i < coreHeroIds.Length; i++)
            {
                CharacterDefinition def = charDb.GetById(coreHeroIds[i]);
                Assert.IsNotNull(def, $"Missing core hero: {coreHeroIds[i]}");
                CharacterProfileDto dto = CharacterProfileDto.FromCharacterDefinition(def);
                Assert.IsFalse(string.IsNullOrWhiteSpace(dto.Faction), $"{coreHeroIds[i]} missing faction");
                Assert.IsFalse(string.IsNullOrWhiteSpace(dto.OriginTag), $"{coreHeroIds[i]} missing originTag");
                Assert.IsNotNull(dto.DialogueHooks, $"{coreHeroIds[i]} missing dialogueHooks");
                Assert.GreaterOrEqual(dto.DialogueHooks.OnEncounter.Count, 1);
                Assert.GreaterOrEqual(dto.DialogueHooks.OnBattleStart.Count, 1);
                Assert.GreaterOrEqual(dto.DialogueHooks.OnPostBattle.Count, 1);
                Assert.GreaterOrEqual(dto.DialogueHooks.OnResonance.Count, 1);
                Assert.GreaterOrEqual(dto.DialogueHooks.SpecificTriggers.Count, 1);

                // Round-trip ToJson -> ParseProfileDto
                string roundTripJson = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
                CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(roundTripJson, coreHeroIds[i]);
                Assert.AreEqual(dto.Faction, reparsed.Faction);
                Assert.AreEqual(dto.OriginTag, reparsed.OriginTag);
                Assert.AreEqual(dto.DialogueHooks.SpecificTriggers.Count, reparsed.DialogueHooks.SpecificTriggers.Count);
                Assert.AreEqual(dto.DialogueHooks.SpecificTriggers[0].Line, reparsed.DialogueHooks.SpecificTriggers[0].Line);
            }

            // 核验磁盘房间 JSON 覆盖全部 4 条主叙事线程
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            string[] expectedThreads =
            {
                "THREAD_BROKEN_SPINDLE",
                "THREAD_DRIFTING_WIND",
                "THREAD_GOLDEN_BASTION",
                "THREAD_FROST_MIRROR"
            };

            for (int i = 0; i < expectedThreads.Length; i++)
            {
                string threadId = expectedThreads[i];
                bool found = roomDb.AllRooms.Any(r => StringComparer.Ordinal.Equals(r.EventThreadId, threadId));
                Assert.IsTrue(found, $"Expected at least one room bound to narrative thread '{threadId}'.");
            }
        }

        // ==================================================================
        // 3. NarrativeConditionEvaluator 全语法 + 旧 requirementTag 兼容 + 安全降级
        // ==================================================================

        [Test]
        public void T49_03_NarrativeConditionEvaluator_SupportsAllSyntaxAndLegacyHasScout()
        {
            var ctx = new NarrativeEvaluationContext(
                partyUnits: new[]
                {
                    new NarrativePartyUnitInfo(
                        "寂灭_时空",
                        RoleType.DPS,
                        isAlive: true,
                        currentHp: 80,
                        maxHp: 200,
                        faction: "oblivion_arbiter",
                        originTag: "ORIGIN_CLOCKWORK_EXILE"),
                    new NarrativePartyUnitInfo(
                        "星灵_疾风落叶",
                        RoleType.Speedster,
                        isAlive: true,
                        currentHp: 60,
                        maxHp: 150,
                        faction: "star_compass_accord",
                        originTag: "ORIGIN_STAR_TRACK_SCOUT")
                },
                ownedRelicIds: new[] { "relic_star_compass" },
                ownedBuffIds: new[] { "buff_front_bastion" },
                currency: 120,
                seenThreadIds: new[] { "THREAD_DRIFTING_WIND" });

            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "unit_in_party:寂灭_时空" }));
            Assert.IsFalse(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "unit_in_party:星灵_磐岩黄金" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "faction_in_party:oblivion_arbiter" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "origin_in_party:ORIGIN_STAR_TRACK_SCOUT" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "has_relic:relic_star_compass" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "has_buff:buff_front_bastion" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "party_avg_hp_below:0.5" }));
            Assert.IsFalse(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "party_avg_hp_below:0.3" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "currency_at_least:120" }));
            Assert.IsFalse(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "currency_at_least:121" }));
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, new[] { "thread_seen:THREAD_DRIFTING_WIND" }));

            // 旧 requirementTag: has_scout 兼容（编队有 Speedster 或 星灵_疾风落叶）
            Assert.IsTrue(NarrativeConditionEvaluator.IsSatisfied(ctx, null, legacyRequirementTag: "has_scout"));

            // 无侦察单位时 has_scout 返回 false 且给出中文原因
            var tankOnlyCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { new NarrativePartyUnitInfo("星灵_磐岩黄金", RoleType.Tank, isAlive: true, 200, 200) });
            NarrativeConditionResult scoutRes = NarrativeConditionEvaluator.Evaluate(tankOnlyCtx, null, legacyRequirementTag: "has_scout");
            Assert.IsFalse(scoutRes.IsSatisfied);
            Assert.IsFalse(string.IsNullOrEmpty(scoutRes.PrimaryReason));

            // 未知前缀不抛异常，安全降级为 false 并产出 warning
            NarrativeConditionResult unknownRes = NarrativeConditionEvaluator.Evaluate(ctx, new[] { "future_prefix:abc" });
            Assert.IsFalse(unknownRes.IsSatisfied);
            Assert.AreEqual(1, unknownRes.Warnings.Count);
        }

        // ==================================================================
        // 4. 4 条 THREAD_* 事件房间分支条件解锁与 CombatEffectExecutor 统一结算
        // ==================================================================

        [Test]
        public void T49_04_FourNarrativeThreadEventRooms_BranchUnlockAndOutcomeExecution()
        {
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            var router = new RoomUiRouter(roomDb, RoomRegistry.CreateDefault());

            // --- 线程 1：THREAD_BROKEN_SPINDLE (ROOM_EVT_主轴残片黑匣) ---
            CharacterBase oblivion = CreateTestUnit("寂灭_时空", RoleType.DPS, 200, 160);
            var party1 = new ICharacterBase[] { oblivion };
            var ctx1 = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(oblivion) });

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 101, "ROOM_EVT_主轴残片黑匣", out RoomSession s1));
            var adapter1 = new EventRoomUiAdapter(s1, router, ctx1);
            IReadOnlyList<EventChoiceViewItem> choices1 = adapter1.GetCurrentChoices();
            Assert.IsTrue(choices1.First(c => c.ChoiceId == "decode_drift_cache").IsUnlocked);
            Assert.IsFalse(choices1.First(c => c.ChoiceId == "compass_recalibrate").IsUnlocked);

            EventRoomResolution res1 = adapter1.SelectChoiceById("decode_drift_cache");
            var buffSys1 = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(11));
            var relics1 = new RelicInventory();
            int currency1 = 50;
            EventOutcomeExecutionReport report1 = EventOutcomeExecutor.Execute(
                res1.Outcomes, party1, buffSys1, relics1, ref currency1);

            Assert.AreEqual(75, currency1);
            Assert.AreEqual(0, report1.TotalDamage);
            Assert.IsTrue(relics1.Contains("relic_star_compass"));

            // --- 线程 2：THREAD_DRIFTING_WIND (ROOM_EVT_残风跃迁航标) ---
            CharacterBase windScout = CreateTestUnit("星灵_疾风落叶", RoleType.Speedster, 200, 100);
            var ctx2 = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(windScout) });

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 102, "ROOM_EVT_残风跃迁航标", out RoomSession s2));
            var adapter2 = new EventRoomUiAdapter(s2, router, ctx2);
            Assert.IsTrue(adapter2.GetCurrentChoices().First(c => c.ChoiceId == "wind_intercept_rift").IsUnlocked);

            EventRoomResolution res2 = adapter2.SelectChoiceById("wind_intercept_rift");
            int currency2 = 40;
            EventOutcomeExecutionReport report2 = EventOutcomeExecutor.Execute(
                res2.Outcomes, new ICharacterBase[] { windScout }, buffSys1, relics1, ref currency2);

            Assert.AreEqual(30, report2.TotalHealed);
            Assert.AreEqual(130, windScout.CurrentHp);
            Assert.AreEqual("ROOM_ELT_S2_裂隙守卫", report2.RedirectTargetRoomId);

            // --- 线程 3：THREAD_GOLDEN_BASTION (ROOM_EVT_停摆的护盾单元) ---
            CharacterBase goldenTank = CreateTestUnit("星灵_磐岩黄金", RoleType.Tank, 200, 80);
            var ctx3 = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(goldenTank) });

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 103, "ROOM_EVT_停摆的护盾单元", out RoomSession s3));
            var adapter3 = new EventRoomUiAdapter(s3, router, ctx3);
            Assert.IsTrue(adapter3.GetCurrentChoices().First(c => c.ChoiceId == "golden_aegis_resonance").IsUnlocked);
            Assert.IsTrue(adapter3.GetCurrentChoices().First(c => c.ChoiceId == "aegis_emergency_siphon").IsUnlocked);

            EventRoomResolution res3 = adapter3.SelectChoiceById("golden_aegis_resonance");
            var buffSys3 = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(33));
            var relics3 = new RelicInventory();
            int currency3 = 20;
            EventOutcomeExecutionReport report3 = EventOutcomeExecutor.Execute(
                res3.Outcomes, new ICharacterBase[] { goldenTank }, buffSys3, relics3, ref currency3);

            Assert.IsTrue(relics3.Contains("relic_bastion_heart"));
            Assert.AreEqual(1, buffSys3.GetStackCount("buff_front_bastion"));
            Assert.AreEqual(0, report3.TotalDamage);

            // --- 线程 4：THREAD_FROST_MIRROR (ROOM_EVT_渡星商加密匣) ---
            CharacterBase frostSwan = CreateTestUnit("星灵_霜星天鹅", RoleType.Speedster, 200, 200);
            var ctx4 = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(frostSwan) },
                currency: 80);

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 104, "ROOM_EVT_渡星商加密匣", out RoomSession s4));
            var adapter4 = new EventRoomUiAdapter(s4, router, ctx4);
            Assert.IsTrue(adapter4.GetCurrentChoices().First(c => c.ChoiceId == "frost_swan_unseal").IsUnlocked);
            Assert.IsTrue(adapter4.GetCurrentChoices().First(c => c.ChoiceId == "pay_merchant_cipher").IsUnlocked);

            EventRoomResolution res4 = adapter4.SelectChoiceById("frost_swan_unseal");
            var relics4 = new RelicInventory();
            int currency4 = 80;
            EventOutcomeExecutionReport report4 = EventOutcomeExecutor.Execute(
                res4.Outcomes, new ICharacterBase[] { frostSwan }, buffSys3, relics4, ref currency4);

            Assert.IsTrue(relics4.Contains("relic_shatter_lens"));
            Assert.AreEqual(0, report4.TotalDamage);
        }

        // ==================================================================
        // 5. 奖励房间：防重复 Buff 抽卡、遗物保底权重与放弃奖励换资源/恢复
        // ==================================================================

        [Test]
        public void T49_05_RewardRoom_AntiRepeatBuffsPityRelicAndFallbackExchange()
        {
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(2026));
            var resolver = new RewardPoolResolver(RelicCatalog.Default);
            var random = new SeededRandomSource(2026);

            NodeRewardBundle firstRoll = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Reward,
                buffSystem,
                random,
                recentOfferedBuffIds: null,
                baseRelicChance: 0.0,
                noRelicStreakCount: 0);

            Assert.AreEqual(3, firstRoll.BuffChoices.Count);
            Assert.IsFalse(firstRoll.HasRelicReward, "0% base chance and 0 streak should not grant relic.");

            string[] recentIds = firstRoll.BuffChoices.Select(b => b.BuffId).ToArray();

            // 二次抽取排除 recentIds，应产出完全不重复的新 Buff；同时连续 3 次未出遗物触发 100% 保底必出遗物
            Assert.AreEqual(1.0, RewardPoolResolver.ComputeEffectiveRelicChance(0.35, noRelicStreakCount: 3), 1e-6);

            NodeRewardBundle secondRoll = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Reward,
                buffSystem,
                random,
                recentOfferedBuffIds: recentIds,
                baseRelicChance: 0.0,
                noRelicStreakCount: 3);

            Assert.AreEqual(3, secondRoll.BuffChoices.Count);
            for (int i = 0; i < secondRoll.BuffChoices.Count; i++)
            {
                Assert.IsFalse(
                    recentIds.Contains(secondRoll.BuffChoices[i].BuffId),
                    $"Expected anti-repeat to avoid recently offered buff '{secondRoll.BuffChoices[i].BuffId}'.");
            }

            Assert.IsTrue(secondRoll.HasRelicReward, "Pity streak >= 3 should guarantee a relic.");
            Assert.IsNotNull(secondRoll.GuaranteedRelic);

            // 放弃奖励换取资源
            CharacterBase wounded = CreateTestUnit("星灵_磐岩黄金", RoleType.Tank, 200, 100);
            int currency = 50;
            RewardFallbackResult currencyRes = RewardFallbackService.ApplyFallback(
                RewardFallbackOptionKind.Currency,
                new ICharacterBase[] { wounded },
                ref currency);
            Assert.AreEqual(RewardFallbackService.DefaultFallbackCurrency, currencyRes.GrantedCurrency);
            Assert.AreEqual(50 + RewardFallbackService.DefaultFallbackCurrency, currency);

            // 放弃奖励换取恢复（复用 CombatEffectExecutor）
            RewardFallbackResult healRes = RewardFallbackService.ApplyFallback(
                RewardFallbackOptionKind.HealPercent,
                new ICharacterBase[] { wounded },
                ref currency);
            Assert.AreEqual(50, healRes.TotalHealed);
            Assert.AreEqual(150, wounded.CurrentHp);
        }

        // ==================================================================
        // 6. 商店房间：刷新递增成本、分区展示与清晰不可购原因提示
        // ==================================================================

        [Test]
        public void T49_06_ShopRoom_EscalatingRefreshCostSectionsAndUnpurchasableReasons()
        {
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.IsTrue(roomDb.TryGetRoom("ROOM_SHP_渡星商暗舱", out RoomDefinition shopRoom));

            var shop = new ShopRoomController(shopRoom, refreshCostIncrement: 15);
            Assert.AreEqual(25, shop.CurrentRefreshCost);

            // 分区展示：遗物 / 词条与模组 / 回血与维修
            Assert.AreEqual(2, shop.GetOffersBySection(ShopSectionKind.Relic, 200).Count);
            Assert.AreEqual(2, shop.GetOffersBySection(ShopSectionKind.Buff, 200).Count);
            Assert.AreEqual(1, shop.GetOffersBySection(ShopSectionKind.Heal, 200).Count);

            // 不可购原因 1：条件未满足（无霜星天鹅）
            var emptyCtx = NarrativeEvaluationContext.Empty;
            ShopOfferRuntimeState frostStateLocked = shop.EvaluateOffer("OFFER_FROST_CIPHER_LENS", 200, emptyCtx);
            Assert.IsFalse(frostStateLocked.CanPurchase);
            Assert.AreEqual(ShopPurchaseFailureKind.ConditionNotMet, frostStateLocked.FailureKind);
            Assert.IsTrue(frostStateLocked.UnpurchasableReason.Contains("星灵_霜星天鹅"));

            // 不可购原因 2：金币不足
            ShopOfferRuntimeState poorState = shop.EvaluateOffer("OFFER_BUFF_ARMOR_PIERCE", 30, emptyCtx);
            Assert.IsFalse(poorState.CanPurchase);
            Assert.AreEqual(ShopPurchaseFailureKind.InsufficientCurrency, poorState.FailureKind);
            Assert.IsTrue(poorState.UnpurchasableReason.Contains("金币不足"));

            // 不可购原因 3：已达上限（已持有该遗物）
            var frostCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { new NarrativePartyUnitInfo("星灵_霜星天鹅", RoleType.Speedster, true, 150, 150) });
            var relics = new RelicInventory();
            Assert.IsTrue(RelicCatalog.Default.TryGetById("relic_shatter_lens", out RelicDefinition lens));
            relics.TryAdd(lens);

            ShopOfferRuntimeState ownedState = shop.EvaluateOffer("OFFER_FROST_CIPHER_LENS", 200, frostCtx, relicInventory: relics);
            Assert.IsFalse(ownedState.CanPurchase);
            Assert.AreEqual(ShopPurchaseFailureKind.AlreadyOwned, ownedState.FailureKind);
            Assert.IsTrue(ownedState.UnpurchasableReason.Contains("已达上限"));

            // 购买回血商品 + 刷新递增成本（25 -> 40 -> 55）
            CharacterBase unit = CreateTestUnit("寂灭_时空", RoleType.DPS, 200, 100);
            int currency = 120;
            ShopPurchaseResult buyHeal = shop.TryPurchase(
                "OFFER_CRYO_REPAIR",
                ref currency,
                new ICharacterBase[] { unit },
                frostCtx);
            Assert.IsTrue(buyHeal.Success);
            Assert.AreEqual(60, buyHeal.TotalHealed);
            Assert.AreEqual(160, unit.CurrentHp);
            Assert.AreEqual(80, currency);

            Assert.IsTrue(shop.TryRefresh(ref currency, out int cost1, out _));
            Assert.AreEqual(25, cost1);
            Assert.AreEqual(55, currency);
            Assert.AreEqual(40, shop.CurrentRefreshCost);

            Assert.IsTrue(shop.TryRefresh(ref currency, out int cost2, out _));
            Assert.AreEqual(40, cost2);
            Assert.AreEqual(15, currency);
            Assert.AreEqual(55, shop.CurrentRefreshCost);

            // 再次刷新金币不足（需 55，仅剩 15）
            Assert.IsFalse(shop.TryRefresh(ref currency, out int cost3, out string failMsg));
            Assert.AreEqual(0, cost3);
            Assert.IsTrue(failMsg.Contains("金币不足"));
        }
    }
}
