using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    public sealed class T302KeywordAndBossPhaseJsonPipelineTests
    {
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");
        private static string BossPhasesDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "BossPhases");
        private static string BossRoomFilePath => Path.Combine(
            Application.dataPath,
            "Resources",
            "Data",
            "Rooms",
            "Boss",
            "ROOM_BOSS_S3_九重齿轮主脑.json");

        [TearDown]
        public void TearDown()
        {
            KeywordCatalog.ResetDefault();
            BossPhaseProfileCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. Keywords/ 全量 JSON 与内置 KeywordCatalog.Default 100% 一致性
        // ==================================================================

        [Test]
        public void KeywordDatabaseJsonLoader_LoadsAllJsonFiles_MatchingBuiltInDefaultCatalog100Percent()
        {
            KeywordCatalog.ResetDefault();
            KeywordCatalog builtIn = KeywordCatalog.Default;

            KeywordCatalog loaded = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Expected zero warnings for exported Keyword JSON files.");
            Assert.AreEqual(builtIn.Count, loaded.Count, "Keyword JSON count must match KeywordCatalog.Default.");
            Assert.GreaterOrEqual(loaded.Count, 63);

            for (int i = 0; i < builtIn.All.Count; i++)
            {
                KeywordDefinition expected = builtIn.All[i];
                Assert.IsTrue(
                    loaded.TryGetById(expected.Id, out KeywordDefinition actual),
                    $"Missing keyword '{expected.Id}' in JSON directory.");

                Assert.AreEqual(expected.Id, actual.Id);
                Assert.AreEqual(expected.DisplayName, actual.DisplayName, $"DisplayName mismatch on {expected.Id}");
                Assert.AreEqual(expected.Category, actual.Category, $"Category mismatch on {expected.Id}");
                Assert.AreEqual(expected.ShortDescription, actual.ShortDescription, $"ShortDescription mismatch on {expected.Id}");
                Assert.AreEqual(expected.IsStackable, actual.IsStackable, $"IsStackable mismatch on {expected.Id}");
                Assert.AreEqual(
                    expected.ValueDescriptionTemplate,
                    actual.ValueDescriptionTemplate,
                    $"ValueDescriptionTemplate mismatch on {expected.Id}");
                Assert.AreEqual(
                    expected.IsCharacterExclusive,
                    actual.IsCharacterExclusive,
                    $"IsCharacterExclusive mismatch on {expected.Id}");

                Assert.AreEqual(
                    expected.RelatedKeywordIds.Count,
                    actual.RelatedKeywordIds.Count,
                    $"RelatedKeywordIds count mismatch on {expected.Id}");
                for (int r = 0; r < expected.RelatedKeywordIds.Count; r++)
                {
                    Assert.AreEqual(
                        expected.RelatedKeywordIds[r],
                        actual.RelatedKeywordIds[r],
                        $"RelatedKeywordIds[{r}] mismatch on {expected.Id}");
                }
            }
        }

        // ==================================================================
        // 2. KeywordDatabaseJsonLoader 严格校验拦截
        // ==================================================================

        [Test]
        public void KeywordDatabaseJsonLoader_RejectsDuplicateIdAndDuplicateDisplayName()
        {
            const string kw1 = @"{
                ""schemaVersion"": 1,
                ""id"": ""kw_test_a"",
                ""displayName"": ""测试词条甲"",
                ""category"": ""Attack"",
                ""shortDescription"": ""说明甲""
            }";

            const string dupId = @"{
                ""schemaVersion"": 1,
                ""id"": ""kw_test_a"",
                ""displayName"": ""测试词条乙"",
                ""category"": ""Defense"",
                ""shortDescription"": ""说明乙""
            }";

            KeywordDataValidationException dupIdEx = Assert.Throws<KeywordDataValidationException>(() =>
                KeywordDatabaseJsonLoader.LoadFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("a.json", kw1),
                    new KeyValuePair<string, string>("b.json", dupId)
                }));
            Assert.AreEqual("b.json", dupIdEx.SourceName);
            Assert.AreEqual("id", dupIdEx.FieldPath);

            const string dupName = @"{
                ""schemaVersion"": 1,
                ""id"": ""kw_test_b"",
                ""displayName"": ""测试词条甲"",
                ""category"": ""Support"",
                ""shortDescription"": ""说明乙""
            }";

            KeywordDataValidationException dupNameEx = Assert.Throws<KeywordDataValidationException>(() =>
                KeywordDatabaseJsonLoader.LoadFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("a.json", kw1),
                    new KeyValuePair<string, string>("c.json", dupName)
                }));
            Assert.AreEqual("c.json", dupNameEx.SourceName);
            Assert.AreEqual("displayName", dupNameEx.FieldPath);
        }

        [Test]
        public void KeywordDatabaseJsonLoader_RejectsInvalidCategoryEmptyShortDescriptionAndForbiddenTriangleChar()
        {
            const string badCategory = @"{
                ""id"": ""kw_bad_cat"",
                ""displayName"": ""非法分类"",
                ""category"": ""UnknownCategory"",
                ""shortDescription"": ""说明""
            }";
            KeywordDataValidationException catEx = Assert.Throws<KeywordDataValidationException>(
                () => KeywordDatabaseJsonLoader.ParseKeywordDefinition(badCategory, "bad_cat.json"));
            Assert.AreEqual("bad_cat.json", catEx.SourceName);
            Assert.AreEqual("category", catEx.FieldPath);

            const string emptyDesc = @"{
                ""id"": ""kw_empty_desc"",
                ""displayName"": ""空描述"",
                ""category"": ""Attack"",
                ""shortDescription"": ""   ""
            }";
            KeywordDataValidationException descEx = Assert.Throws<KeywordDataValidationException>(
                () => KeywordDatabaseJsonLoader.ParseKeywordDefinition(emptyDesc, "empty_desc.json"));
            Assert.AreEqual("empty_desc.json", descEx.SourceName);
            Assert.AreEqual("shortDescription", descEx.FieldPath);

            string forbiddenJson = "{\n"
                + "  \"id\": \"kw_bad_char\",\n"
                + "  \"displayName\": \"禁用符号\",\n"
                + "  \"category\": \"Special\",\n"
                + "  \"shortDescription\": \"禁止包含 \\u25B6 三角符号\"\n"
                + "}";
            KeywordDataValidationException charEx = Assert.Throws<KeywordDataValidationException>(
                () => KeywordDatabaseJsonLoader.ParseKeywordDefinition(forbiddenJson, "bad_char.json"));
            Assert.AreEqual("bad_char.json", charEx.SourceName);
            Assert.AreEqual("shortDescription", charEx.FieldPath);
        }

        [Test]
        public void KeywordDatabaseJsonLoader_TryParseAndUnknownExtensionPropertyProducesWarning()
        {
            const string withExt = @"{
                ""schemaVersion"": 1,
                ""id"": ""kw_ext_sample"",
                ""displayName"": ""扩展词条"",
                ""category"": ""Special"",
                ""shortDescription"": ""测试未知字段告警"",
                ""futureFlag"": true
            }";

            KeywordDefinition parsed = KeywordDatabaseJsonLoader.ParseKeywordDefinitionWithDiagnostics(
                withExt,
                out IReadOnlyList<string> warnings,
                "ext.json");
            Assert.AreEqual("kw_ext_sample", parsed.Id);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains("futureFlag", warnings[0]);

            Assert.IsFalse(KeywordDatabaseJsonLoader.TryParseKeywordDefinition("{", out KeywordDefinition failDef, out string err, "broken.json"));
            Assert.IsNull(failDef);
            Assert.IsFalse(string.IsNullOrWhiteSpace(err));
        }

        // ==================================================================
        // 3. BossPhases/ 样例 JSON 与 DefaultConfigSnapshot / BossPhaseController 校验
        // ==================================================================

        [Test]
        public void BossPhaseDatabaseJsonLoader_LoadsNineGearOvermindJson_MatchesDefaultSnapshotAndConstructsController()
        {
            BossPhaseProfileCatalog loaded = BossPhaseDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                BossPhasesDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Expected zero warnings for BossPhases JSON files.");
            Assert.IsTrue(
                loaded.TryGetById(BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId, out BossPhaseProfileDefinition jsonProfile),
                "Expected BOSS_PROFILE_NINE_GEAR_OVERMIND in BossPhases directory.");

            Assert.IsTrue(
                BossPhaseProfileCatalog.Default.TryGetById(
                    BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId,
                    out BossPhaseProfileDefinition defaultProfile));

            BossPhaseConfigDto cfg = jsonProfile.PhaseConfig;
            BossPhaseConfigDto defCfg = defaultProfile.PhaseConfig;

            Assert.AreEqual(DefaultConfigSnapshot.DefaultBossUnitId, cfg.BossUnitId);
            Assert.AreEqual(DefaultConfigSnapshot.DefaultPhase1MinHpRatio, cfg.Phase1MinHpRatio, 1e-9);
            Assert.AreEqual(DefaultConfigSnapshot.DefaultPhase2MinHpRatio, cfg.Phase2MinHpRatio, 1e-9);
            Assert.AreEqual(DefaultConfigSnapshot.DefaultPhase2DodgeOnEvenRounds, cfg.Phase2DodgeOnEvenRounds);
            Assert.AreEqual(DefaultConfigSnapshot.DefaultOverloadStacksPerRound, cfg.OverloadStacksPerRound);
            Assert.AreEqual(DefaultConfigSnapshot.DefaultOverloadDamageRatioPerStack, cfg.OverloadDamageRatioPerStack, 1e-9);

            Assert.AreEqual(defCfg.BossUnitId, cfg.BossUnitId);
            Assert.AreEqual(defCfg.Phase1MinHpRatio, cfg.Phase1MinHpRatio, 1e-9);
            Assert.AreEqual(defCfg.Phase2MinHpRatio, cfg.Phase2MinHpRatio, 1e-9);
            Assert.AreEqual(defCfg.Phase2DodgeOnEvenRounds, cfg.Phase2DodgeOnEvenRounds);
            Assert.AreEqual(defCfg.OverloadStacksPerRound, cfg.OverloadStacksPerRound);
            Assert.AreEqual(defCfg.OverloadDamageRatioPerStack, cfg.OverloadDamageRatioPerStack, 1e-9);

            Assert.AreEqual(BossPhaseTransitionMode.DeathReviveCount, cfg.TransitionMode);

            // 直接构造 BossPhaseController 并验证 DeathReviveCount 模式按复生次数切入 P1 -> P2 -> P3
            CharacterBase boss = CreateUnit("BOSS_TEST", TeamSide.Enemy, 4, maxHp: 100, currentHp: 100);
            var controller = new BossPhaseController(boss, cfg);
            Assert.AreEqual(BossPhase.Phase1, controller.EvaluatePhase());

            boss.TakeDamage(50); // DeathReviveCount 模式下血量下降不提前切阶段
            Assert.AreEqual(BossPhase.Phase1, controller.EvaluatePhase());
            Assert.AreEqual(BossPhase.Phase2, controller.AdvancePhaseOnDeathRevive());
            Assert.IsFalse(controller.IsPhaseShiftDodgeActive(2));
            Assert.AreEqual(BossPhase.Phase3, controller.AdvancePhaseOnDeathRevive());

            // 同时验证 HpRatio 兼容模式仍按 66%/33% 阈值与偶数回合闪避、过载叠层运行
            var hpModeCfg = new BossPhaseConfigDto(
                cfg.BossUnitId,
                cfg.Phase1MinHpRatio,
                cfg.Phase2MinHpRatio,
                cfg.Phase2DodgeOnEvenRounds,
                cfg.OverloadStacksPerRound,
                cfg.OverloadDamageRatioPerStack,
                BossPhaseTransitionMode.HpRatio);
            CharacterBase hpBoss = CreateUnit("BOSS_HP_TEST", TeamSide.Enemy, 4, maxHp: 100, currentHp: 100);
            var hpController = new BossPhaseController(hpBoss, hpModeCfg);
            Assert.AreEqual(BossPhase.Phase1, hpController.EvaluatePhase());

            hpBoss.TakeDamage(50); // 50% -> Phase2
            Assert.AreEqual(BossPhase.Phase2, hpController.EvaluatePhase());
            Assert.IsTrue(hpController.IsPhaseShiftDodgeActive(2));
            Assert.IsFalse(hpController.IsPhaseShiftDodgeActive(3));

            hpBoss.TakeDamage(25); // 25% -> Phase3
            Assert.AreEqual(BossPhase.Phase3, hpController.EvaluatePhase());
            Assert.AreEqual(1, hpController.AdvanceOverloadStack());
            Assert.AreEqual(5, hpController.ComputeOverloadTickDamage(hpBoss));
        }

        // ==================================================================
        // 4. BossPhaseDatabaseJsonLoader 严格校验拦截
        // ==================================================================

        [Test]
        public void BossPhaseDatabaseJsonLoader_RejectsDuplicateProfileId()
        {
            const string validProfile = @"{
                ""schemaVersion"": 1,
                ""profileId"": ""BOSS_DUP"",
                ""displayName"": ""重复档"",
                ""phaseConfig"": {
                    ""phase1MinHpRatio"": 0.66,
                    ""phase2MinHpRatio"": 0.33
                }
            }";

            BossPhaseDataValidationException ex = Assert.Throws<BossPhaseDataValidationException>(() =>
                BossPhaseDatabaseJsonLoader.LoadFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("p1.json", validProfile),
                    new KeyValuePair<string, string>("p2.json", validProfile)
                }));
            Assert.AreEqual("p2.json", ex.SourceName);
            Assert.AreEqual("profileId", ex.FieldPath);
        }

        [Test]
        public void BossPhaseDatabaseJsonLoader_RejectsInvalidThresholdOrderAndOutOfRangeValues()
        {
            const string invertedThresholds = @"{
                ""profileId"": ""BOSS_BAD_ORDER"",
                ""displayName"": ""阈值倒挂"",
                ""phaseConfig"": {
                    ""phase1MinHpRatio"": 0.40,
                    ""phase2MinHpRatio"": 0.40
                }
            }";
            BossPhaseDataValidationException orderEx = Assert.Throws<BossPhaseDataValidationException>(
                () => BossPhaseDatabaseJsonLoader.ParseBossPhaseProfile(invertedThresholds, "order.json"));
            Assert.AreEqual("order.json", orderEx.SourceName);
            Assert.AreEqual("phaseConfig.phase2MinHpRatio", orderEx.FieldPath);

            const string outOfRangePhase1 = @"{
                ""profileId"": ""BOSS_BAD_RANGE"",
                ""displayName"": ""阈值越界"",
                ""phaseConfig"": {
                    ""phase1MinHpRatio"": 1.0,
                    ""phase2MinHpRatio"": 0.33
                }
            }";
            BossPhaseDataValidationException rangeEx = Assert.Throws<BossPhaseDataValidationException>(
                () => BossPhaseDatabaseJsonLoader.ParseBossPhaseProfile(outOfRangePhase1, "range.json"));
            Assert.AreEqual("range.json", rangeEx.SourceName);
            Assert.AreEqual("phaseConfig.phase1MinHpRatio", rangeEx.FieldPath);
        }

        [Test]
        public void BossPhaseDatabaseJsonLoader_RejectsNegativeOverloadStacksAndForbiddenTriangleChar()
        {
            const string negativeStacks = @"{
                ""profileId"": ""BOSS_NEG_STACK"",
                ""displayName"": ""负过载"",
                ""phaseConfig"": {
                    ""phase1MinHpRatio"": 0.66,
                    ""phase2MinHpRatio"": 0.33,
                    ""overloadStacksPerRound"": -1
                }
            }";
            BossPhaseDataValidationException stackEx = Assert.Throws<BossPhaseDataValidationException>(
                () => BossPhaseDatabaseJsonLoader.ParseBossPhaseProfile(negativeStacks, "neg_stack.json"));
            Assert.AreEqual("neg_stack.json", stackEx.SourceName);
            Assert.AreEqual("phaseConfig.overloadStacksPerRound", stackEx.FieldPath);

            string forbiddenCharJson = "{\n"
                + "  \"profileId\": \"BOSS_BAD_CHAR\",\n"
                + "  \"displayName\": \"禁用符号\\u25B6\",\n"
                + "  \"phaseConfig\": {\n"
                + "    \"phase1MinHpRatio\": 0.66,\n"
                + "    \"phase2MinHpRatio\": 0.33\n"
                + "  }\n"
                + "}";
            BossPhaseDataValidationException charEx = Assert.Throws<BossPhaseDataValidationException>(
                () => BossPhaseDatabaseJsonLoader.ParseBossPhaseProfile(forbiddenCharJson, "bad_char.json"));
            Assert.AreEqual("bad_char.json", charEx.SourceName);
            Assert.AreEqual("displayName", charEx.FieldPath);
        }

        // ==================================================================
        // 5. KeywordCatalog / BossPhaseProfileCatalog 注入与隔离
        // ==================================================================

        [Test]
        public void CatalogDefaultInjection_SetDefaultAndResetDefault_IsolatesKeywordAndBossPhaseCatalogs()
        {
            Assert.IsFalse(KeywordCatalog.HasInjectedDefault);
            int builtInKeywordCount = KeywordCatalog.Default.Count;

            var customKeywordCatalog = new KeywordCatalog(new[]
            {
                new KeywordDefinition("kw_custom_only", "自定义测试词条", KeywordCategory.Special, "仅测试注入用。")
            });
            KeywordCatalog.SetDefault(customKeywordCatalog);
            Assert.IsTrue(KeywordCatalog.HasInjectedDefault);
            Assert.AreEqual(1, KeywordCatalog.Default.Count);
            Assert.IsTrue(KeywordCatalog.Default.TryGetById("kw_custom_only", out _));

            KeywordCatalog.ResetDefault();
            Assert.IsFalse(KeywordCatalog.HasInjectedDefault);
            Assert.AreEqual(builtInKeywordCount, KeywordCatalog.Default.Count);

            Assert.IsFalse(BossPhaseProfileCatalog.HasInjectedDefault);
            var customBossCatalog = new BossPhaseProfileCatalog(new[]
            {
                new BossPhaseProfileDefinition(
                    "BOSS_CUSTOM_ONLY",
                    "自定义测试 Boss",
                    "测试注入隔离",
                    new BossPhaseConfigDto("BOSS_CUSTOM_ONLY", 0.70, 0.30, false, 2, 0.08))
            });
            BossPhaseProfileCatalog.SetDefault(customBossCatalog);
            Assert.IsTrue(BossPhaseProfileCatalog.HasInjectedDefault);
            Assert.AreEqual(1, BossPhaseProfileCatalog.Default.Count);
            Assert.IsTrue(BossPhaseProfileCatalog.Default.TryGetById("BOSS_CUSTOM_ONLY", out _));

            BossPhaseProfileCatalog.ResetDefault();
            Assert.IsFalse(BossPhaseProfileCatalog.HasInjectedDefault);
            Assert.IsTrue(BossPhaseProfileCatalog.Default.TryGetById(
                BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId,
                out _));
        }

        // ==================================================================
        // 6. 交叉校验：ROOM_BOSS_S3_九重齿轮主脑.json 的 bossPhaseProfileId
        // ==================================================================

        [Test]
        public void CrossValidation_BossRoomNineGearOvermindProfileId_ResolvesInBossPhaseProfileCatalogDefault()
        {
            Assert.IsTrue(File.Exists(BossRoomFilePath), $"Boss room JSON not found at {BossRoomFilePath}");
            string roomJson = File.ReadAllText(BossRoomFilePath, new UTF8Encoding(false));
            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                roomJson,
                Path.GetFileName(BossRoomFilePath));

            Assert.IsNotNull(bossRoom.CombatPayload);
            string profileId = bossRoom.CombatPayload.BossPhaseProfileId;
            Assert.IsFalse(string.IsNullOrWhiteSpace(profileId));

            Assert.IsTrue(
                BossPhaseProfileCatalog.Default.TryGetById(profileId, out BossPhaseProfileDefinition resolved),
                $"Boss room bossPhaseProfileId '{profileId}' must exist in BossPhaseProfileCatalog.Default.");
            Assert.AreEqual(BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId, resolved.ProfileId);
        }

        private static CharacterBase CreateUnit(string id, TeamSide side, int slot, int maxHp, int currentHp)
        {
            var unit = new CharacterBase(
                RoleType.Balanced,
                side,
                slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: 10,
                defenseOverride: 5,
                speedOverride: 10);
            if (currentHp < maxHp)
            {
                unit.TakeDamage(maxHp - currentHp);
            }

            return unit;
        }
    }
}
