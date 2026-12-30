using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core.Character;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T291RoomDatabaseAndHandlersTests
    {
        private static readonly string SampleRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        [TearDown]
        public void TearDown()
        {
            RoomDatabase.ResetDefault();
        }

        // ==================================================================
        // 1. 7 份样例 JSON 全量解析、索引检索与 enemyUnitId 一致性校验
        // ==================================================================

        [Test]
        public void SampleJsons_LoadAllSevenRooms_IndexedAndReferenceValidEnemies()
        {
            Assert.IsTrue(
                Directory.Exists(SampleRoomsDirectory),
                $"Sample rooms directory not found: {SampleRoomsDirectory}");

            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory, "*.json", recursive: true);

            Assert.GreaterOrEqual(db.Count, 7, "Expected at least 7 sample rooms across Battle/Elite/Boss/Event/Reward/Shop/Rest.");

            Assert.IsTrue(db.TryGetRoom("ROOM_BTL_S1_哨站巡逻", out RoomDefinition battleRoom));
            Assert.AreEqual(MapNodeType.Battle, battleRoom.NodeType);
            Assert.IsNotNull(battleRoom.CombatPayload);
            Assert.AreEqual(3, battleRoom.CombatPayload.EnemySlots.Count);

            Assert.IsTrue(db.TryGetRoom("ROOM_ELT_S2_裂隙守卫", out RoomDefinition eliteRoom));
            Assert.AreEqual(MapNodeType.Elite, eliteRoom.NodeType);
            Assert.IsNotNull(eliteRoom.CombatPayload);
            Assert.AreEqual(4, eliteRoom.CombatPayload.EnemySlots.Count);

            Assert.IsTrue(db.TryGetRoom("ROOM_BOSS_S3_九重齿轮主脑", out RoomDefinition bossRoom));
            Assert.AreEqual(MapNodeType.Boss, bossRoom.NodeType);
            Assert.IsNotNull(bossRoom.CombatPayload);
            Assert.AreEqual(4, bossRoom.CombatPayload.EnemySlots.Count, "Boss room should use the 3 gear minions plus the boss.");
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", bossRoom.CombatPayload.BossPhaseProfileId);

            Assert.IsTrue(db.TryGetRoom("ROOM_EVT_星海残响", out RoomDefinition eventRoom));
            Assert.AreEqual(MapNodeType.Event, eventRoom.NodeType);
            Assert.IsNotNull(eventRoom.EventPayload);
            Assert.AreEqual(2, eventRoom.EventPayload.Choices.Count);
            Assert.GreaterOrEqual(eventRoom.EventPayload.Choices[0].ResultTexts.Count, 2);
            Assert.GreaterOrEqual(eventRoom.EventPayload.Choices[1].ResultTexts.Count, 2);

            Assert.IsTrue(db.TryGetRoom("ROOM_RWD_星尘补给舱", out RoomDefinition rewardRoom));
            Assert.AreEqual(MapNodeType.Reward, rewardRoom.NodeType);
            Assert.IsNotNull(rewardRoom.RewardPayload);
            Assert.IsFalse(string.IsNullOrWhiteSpace(rewardRoom.IntroDialogue));
            Assert.AreEqual(3, rewardRoom.RewardPayload.BuffChoiceCount);
            Assert.AreEqual(0.35, rewardRoom.RewardPayload.RelicChance, 1e-6);

            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Battle).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Elite).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Boss).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Event).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Reward).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Shop).Count, 1);
            Assert.GreaterOrEqual(db.GetRoomsByType(MapNodeType.Rest).Count, 1);

            // 核验所有战斗房引用的 enemyUnitId 均存在于磁盘 Characters/（T84 起含仅 JSON 登记的新敌方/Boss）
            string charactersDirectory =
                Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Characters"));
            ICharacterDatabase characterDb = Directory.Exists(charactersDirectory)
                ? CharacterDatabaseJsonLoader.LoadFromDirectory(charactersDirectory)
                : CharacterDatabase.Default;
            if (characterDb != null && characterDb.Count > 0)
            {
                for (int i = 0; i < db.AllRooms.Count; i++)
                {
                    RoomDefinition room = db.AllRooms[i];
                    if (room.CombatPayload == null)
                    {
                        continue;
                    }

                    for (int s = 0; s < room.CombatPayload.EnemySlots.Count; s++)
                    {
                        string enemyUnitId = room.CombatPayload.EnemySlots[s].EnemyUnitId;
                        Assert.IsTrue(
                            characterDb.Contains(enemyUnitId),
                            $"Room '{room.RoomId}' references unknown enemyUnitId '{enemyUnitId}'.");
                    }
                }
            }
        }

        [Test]
        public void RoomDatabase_DefaultInjectionAndReset_WorksAsExpected()
        {
            Assert.IsFalse(RoomDatabase.HasInjectedDefault);
            Assert.AreEqual(0, RoomDatabase.Default.Count);

            RoomDatabase loaded = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory);
            RoomDatabase.SetDefault(loaded);

            Assert.IsTrue(RoomDatabase.HasInjectedDefault);
            Assert.AreSame(loaded, RoomDatabase.Default);
            Assert.GreaterOrEqual(RoomDatabase.Default.Count, 7);

            RoomDatabase.ResetDefault();
            Assert.IsFalse(RoomDatabase.HasInjectedDefault);
            Assert.AreEqual(0, RoomDatabase.Default.Count);
        }

        // ==================================================================
        // 2. 校验失败拦截
        // ==================================================================

        [Test]
        public void Loader_DuplicateRoomId_ThrowsValidationException()
        {
            string roomA = BuildValidBattleJson("ROOM_DUP_01", 1, 2, 50);
            string roomB = BuildValidBattleJson("ROOM_DUP_01", 1, 3, 80);

            var inputs = new[]
            {
                new KeyValuePair<string, string>("roomA.json", roomA),
                new KeyValuePair<string, string>("roomB.json", roomB)
            };

            RoomDataValidationException ex = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.LoadFromNamedJsonTexts(inputs));
            StringAssert.Contains("Duplicate roomId", ex.Message);
        }

        [Test]
        public void Loader_MissingRoomId_ThrowsValidationException()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""displayName"": ""无ID房间"",
                ""nodeType"": ""Battle"",
                ""layerMin"": 1,
                ""layerMax"": 1,
                ""weight"": 10,
                ""combat"": { ""enemySlots"": [ { ""slotIndex"": 0, ""enemyUnitId"": ""S1_铁盾哨兵"" } ] }
            }";

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(json, "missing_id.json"));
        }

        [Test]
        public void Loader_InvalidNodeType_ThrowsValidationException()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_BAD_TYPE"",
                ""displayName"": ""非法类型"",
                ""nodeType"": ""MysteryDungeon"",
                ""layerMin"": 1,
                ""layerMax"": 1,
                ""weight"": 10
            }";

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(json, "bad_type.json"));
        }

        [Test]
        public void Loader_CombatSlotOutOfRange_ThrowsValidationException()
        {
            const string jsonHigh = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_BAD_SLOT_HIGH"",
                ""displayName"": ""越界槽位9"",
                ""nodeType"": ""Battle"",
                ""layerMin"": 1,
                ""layerMax"": 1,
                ""weight"": 10,
                ""combat"": { ""enemySlots"": [ { ""slotIndex"": 9, ""enemyUnitId"": ""S1_铁盾哨兵"" } ] }
            }";

            const string jsonLow = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_BAD_SLOT_LOW"",
                ""displayName"": ""越界槽位-1"",
                ""nodeType"": ""Battle"",
                ""layerMin"": 1,
                ""layerMax"": 1,
                ""weight"": 10,
                ""combat"": { ""enemySlots"": [ { ""slotIndex"": -1, ""enemyUnitId"": ""S1_铁盾哨兵"" } ] }
            }";

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(jsonHigh, "slot9.json"));
            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(jsonLow, "slot_neg1.json"));
        }

        [Test]
        public void Loader_CombatMissingEnemySlots_ThrowsValidationException()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_NO_SLOTS"",
                ""displayName"": ""空敌军"",
                ""nodeType"": ""Battle"",
                ""layerMin"": 1,
                ""layerMax"": 1,
                ""weight"": 10,
                ""combat"": { ""enemySlots"": [] }
            }";

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(json, "empty_slots.json"));
        }

        [Test]
        public void Loader_EventEmptyChoicesOrResultTexts_ThrowsValidationException()
        {
            const string emptyChoicesJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_EMPTY"",
                ""displayName"": ""空选项事件"",
                ""nodeType"": ""Event"",
                ""layerMin"": 1,
                ""layerMax"": 2,
                ""weight"": 50,
                ""event"": { ""bodyText"": ""测试正文"", ""choices"": [] }
            }";

            const string emptyResultTextsJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_NO_RESULT"",
                ""displayName"": ""空结果文本事件"",
                ""nodeType"": ""Event"",
                ""layerMin"": 1,
                ""layerMax"": 2,
                ""weight"": 50,
                ""event"": {
                    ""bodyText"": ""测试正文"",
                    ""choices"": [
                        { ""choiceId"": ""c1"", ""label"": ""选项1"", ""resultTexts"": [] }
                    ]
                }
            }";

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(emptyChoicesJson, "empty_choices.json"));
            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(emptyResultTextsJson, "empty_results.json"));
        }

        [Test]
        public void Loader_LayerMinGreaterThanLayerMaxOrNegativeWeight_ThrowsValidationException()
        {
            string badLayerJson = BuildValidBattleJson("ROOM_BAD_LAYER", layerMin: 3, layerMax: 1, weight: 50);
            string negWeightJson = BuildValidBattleJson("ROOM_NEG_WEIGHT", layerMin: 1, layerMax: 2, weight: -5);

            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(badLayerJson, "bad_layer.json"));
            Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(negWeightJson, "neg_weight.json"));
        }

        // ==================================================================
        // 3. SelectRoom 确定性加权筛选与层数过滤
        // ==================================================================

        [Test]
        public void SelectRoom_DeterministicForSameSeed_AndStrictlyFiltersLayers()
        {
            var inputs = new[]
            {
                new KeyValuePair<string, string>("b1.json", BuildValidBattleJson("ROOM_BTL_A", 1, 2, 10)),
                new KeyValuePair<string, string>("b2.json", BuildValidBattleJson("ROOM_BTL_B", 1, 2, 90)),
                new KeyValuePair<string, string>("b3.json", BuildValidBattleJson("ROOM_BTL_L3_ONLY", 3, 3, 100)),
                new KeyValuePair<string, string>("b4.json", BuildValidBattleJson("ROOM_BTL_ZERO_W", 1, 3, 0))
            };

            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromNamedJsonTexts(inputs);

            // 相同 seed 多次调用结果完全一致
            for (int seed = 1; seed <= 25; seed++)
            {
                RoomDefinition first = db.SelectRoom(MapNodeType.Battle, layer: 1, seed: seed);
                RoomDefinition second = db.SelectRoom(MapNodeType.Battle, layer: 1, seed: seed);
                Assert.AreEqual(first.RoomId, second.RoomId);
                Assert.AreNotEqual("ROOM_BTL_L3_ONLY", first.RoomId);
                Assert.AreNotEqual("ROOM_BTL_ZERO_W", first.RoomId);
            }

            // 权重 90 应显著高于权重 10
            int countB = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                if (db.SelectRoom(MapNodeType.Battle, layer: 2, seed: seed).RoomId == "ROOM_BTL_B")
                {
                    countB++;
                }
            }
            Assert.Greater(countB, 140, "Higher-weighted room should be selected significantly more often.");

            // 第 3 层仅 ROOM_BTL_L3_ONLY 满足 layerMin..layerMax 且 weight > 0
            Assert.AreEqual("ROOM_BTL_L3_ONLY", db.SelectRoom(MapNodeType.Battle, layer: 3, seed: 42).RoomId);

            // 第 4 层无匹配房间，应抛出明确异常
            Assert.Throws<InvalidOperationException>(() => db.SelectRoom(MapNodeType.Battle, layer: 4, seed: 42));
        }

        // ==================================================================
        // 4. RoomRegistry.CreateDefault() 覆盖 5 类处理器并跑通 Start -> Complete
        // ==================================================================

        [Test]
        public void RoomRegistry_CreateDefault_CoversFiveNodeTypesAndCompletesLifecycle()
        {
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory);
            RoomRegistry registry = RoomRegistry.CreateDefault();

            Assert.IsTrue(registry.HasHandler(MapNodeType.Battle));
            Assert.IsTrue(registry.HasHandler(MapNodeType.Elite));
            Assert.IsTrue(registry.HasHandler(MapNodeType.Boss));
            Assert.IsTrue(registry.HasHandler(MapNodeType.Event));
            Assert.IsTrue(registry.HasHandler(MapNodeType.Reward));
            Assert.IsFalse(registry.HasHandler(MapNodeType.Shop), "Shop is reserved for future extension.");
            Assert.IsFalse(registry.HasHandler(MapNodeType.Rest), "Rest is reserved for future extension.");

            // Battle
            RoomSession btlSession = registry.StartRoom(new RoomContext(db.GetRoom("ROOM_BTL_S1_哨站巡逻"), 1, 101));
            Assert.IsNotNull(btlSession.CombatSnapshot);
            Assert.IsFalse(btlSession.CombatSnapshot.IsBossEncounter);
            RoomOutcome btlOutcome = registry.CompleteRoom(btlSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, btlOutcome.Status);
            Assert.AreEqual(MapNodeType.Battle, btlOutcome.GrantedRewardTier);
            Assert.IsTrue(btlSession.IsCompleted);

            // Elite
            RoomSession eltSession = registry.StartRoom(new RoomContext(db.GetRoom("ROOM_ELT_S2_裂隙守卫"), 2, 202));
            Assert.IsNotNull(eltSession.CombatSnapshot);
            RoomOutcome eltOutcome = registry.CompleteRoom(eltSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, eltOutcome.Status);
            Assert.AreEqual(MapNodeType.Elite, eltOutcome.GrantedRewardTier);

            // Boss
            RoomSession bossSession = registry.StartRoom(new RoomContext(db.GetRoom("ROOM_BOSS_S3_九重齿轮主脑"), 3, 303));
            Assert.IsNotNull(bossSession.CombatSnapshot);
            Assert.IsTrue(bossSession.CombatSnapshot.IsBossEncounter);
            RoomOutcome bossOutcome = registry.CompleteRoom(bossSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, bossOutcome.Status);
            Assert.AreEqual(MapNodeType.Boss, bossOutcome.GrantedRewardTier);

            // Event (non-redirect choice)
            RoomSession evtSession = registry.StartRoom(new RoomContext(db.GetRoom("ROOM_EVT_星海残响"), 2, 404));
            RoomOutcome evtOutcome = registry.CompleteRoom(evtSession, RoomPlayerAction.ForEventChoice("absorb_echo"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, evtOutcome.Status);
            Assert.IsFalse(evtOutcome.HasRedirect);
            Assert.AreEqual(2, evtOutcome.ResultTexts.Count);
            Assert.AreEqual(3, evtOutcome.EventOutcomes.Count);

            // Reward (claim)
            RoomSession rwdSession = registry.StartRoom(new RoomContext(db.GetRoom("ROOM_RWD_星尘补给舱"), 2, 505));
            RoomOutcome rwdOutcome = registry.CompleteRoom(rwdSession, RoomPlayerAction.ForRewardClaim("BUFF_ATK_UP"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, rwdOutcome.Status);
            Assert.AreEqual(3, rwdOutcome.BuffChoiceCount);
            Assert.AreEqual(0.35, rwdOutcome.RelicChance, 1e-6);
            Assert.GreaterOrEqual(rwdOutcome.GrantedCurrency, 25);
            Assert.LessOrEqual(rwdOutcome.GrantedCurrency, 45);
            Assert.AreEqual("BUFF_ATK_UP", rwdOutcome.SelectedRewardId);
        }

        // ==================================================================
        // 5. Boss 透传、Event 重定向、Reward 领取与 allowSkip 专项验证
        // ==================================================================

        [Test]
        public void BossHandler_PropagatesBossPhaseProfileId_InSessionAndOutcome()
        {
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory);
            RoomRegistry registry = RoomRegistry.CreateDefault();
            RoomDefinition bossRoom = db.GetRoom("ROOM_BOSS_S3_九重齿轮主脑");

            RoomSession session = registry.StartRoom(new RoomContext(bossRoom, layer: 3, seed: 777));
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", session.CombatSnapshot.BossPhaseProfileId);

            RoomOutcome outcome = registry.CompleteRoom(session, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", outcome.BossPhaseProfileId);
            Assert.AreEqual(RoomOutcomeStatus.Completed, outcome.Status);
        }

        [Test]
        public void EventHandler_RedirectToRoomChoice_ReturnsRedirectedStatusAndTargetRoomId()
        {
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory);
            RoomRegistry registry = RoomRegistry.CreateDefault();
            RoomDefinition eventRoom = db.GetRoom("ROOM_EVT_星海残响");

            RoomSession session = registry.StartRoom(new RoomContext(eventRoom, layer: 2, seed: 888));
            RoomOutcome outcome = registry.CompleteRoom(session, RoomPlayerAction.ForEventChoice("trace_rift_signal"));

            Assert.AreEqual(RoomOutcomeStatus.Redirected, outcome.Status);
            Assert.IsTrue(outcome.HasRedirect);
            Assert.AreEqual("ROOM_ELT_S2_裂隙守卫", outcome.RedirectTargetRoomId);
            Assert.IsTrue(db.Contains(outcome.RedirectTargetRoomId));
            Assert.AreEqual("trace_rift_signal", outcome.SelectedChoiceId);
            Assert.AreEqual(2, outcome.ResultTexts.Count);
        }

        [Test]
        public void RewardHandler_SupportsClaimAndAllowSkipContract()
        {
            RoomRegistry registry = RoomRegistry.CreateDefault();

            // 允许跳过
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory);
            RoomDefinition skippableReward = db.GetRoom("ROOM_RWD_星尘补给舱");
            RoomSession skipSession = registry.StartRoom(new RoomContext(skippableReward, layer: 1, seed: 901));
            RoomOutcome skipOutcome = registry.CompleteRoom(skipSession, RoomPlayerAction.ForRewardSkip());
            Assert.AreEqual(RoomOutcomeStatus.Skipped, skipOutcome.Status);
            Assert.AreEqual(0, skipOutcome.GrantedCurrency);
            Assert.IsFalse(skipOutcome.RelicGranted);
            Assert.IsTrue(skipOutcome.AllowSkip);

            // 禁止跳过时提交 SkipReward 应抛出异常
            var mandatoryReward = new RoomDefinition(
                roomId: "ROOM_RWD_MANDATORY",
                displayName: "强制补给",
                nodeType: MapNodeType.Reward,
                layerMin: 1,
                layerMax: 3,
                weight: 50,
                rewardPayload: new RewardRoomPayload(
                    buffChoiceCount: 3,
                    relicChance: 1.0,
                    currencyMin: 30,
                    currencyMax: 30,
                    allowSkip: false));

            RoomSession mandatorySession = registry.StartRoom(new RoomContext(mandatoryReward, layer: 1, seed: 902));
            Assert.Throws<InvalidOperationException>(
                () => registry.CompleteRoom(mandatorySession, RoomPlayerAction.ForRewardSkip()));

            // 改为正常领取应成功，且必定获得 30 货币与遗物判定
            RoomOutcome claimOutcome = registry.CompleteRoom(mandatorySession, RoomPlayerAction.ForRewardClaim("BUFF_CRIT"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, claimOutcome.Status);
            Assert.AreEqual(30, claimOutcome.GrantedCurrency);
            Assert.IsTrue(claimOutcome.RelicGranted);
            Assert.IsFalse(claimOutcome.AllowSkip);
        }

        private static string BuildValidBattleJson(string roomId, int layerMin, int layerMax, int weight)
        {
            return $@"{{
                ""schemaVersion"": 1,
                ""roomId"": ""{roomId}"",
                ""displayName"": ""测试战斗_{roomId}"",
                ""nodeType"": ""Battle"",
                ""layerMin"": {layerMin},
                ""layerMax"": {layerMax},
                ""weight"": {weight},
                ""combat"": {{
                    ""enemySlots"": [
                        {{ ""slotIndex"": 0, ""enemyUnitId"": ""S1_铁盾哨兵"" }}
                    ],
                    ""rewardTier"": ""Battle""
                }}
            }}";
        }
    }
}
