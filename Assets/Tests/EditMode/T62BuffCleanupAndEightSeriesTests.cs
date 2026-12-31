using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Config;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T62 清理旧版 v1 Buff 资产 + 扩充 BuffSeries 为 8 大系列回归与验收单测：
    /// 1) 8 大 BuffSeries 枚举契约、严格字符串解析与非法值拦截（None / 数字下标 / 拼写错误）；
    /// 2) 新增 3 系列（Resonance / TwinStar / Starfall）Schema v2 JSON 解析、共鸣点数汇总与融合无损合并；
    /// 3) Assets/Resources/Data/Buffs/ 清空后的目录加载、UnityJsonBuffCatalogProvider 空池注入与 BuildSessionBuffPool 安全降级；
    /// 4) 空 Buff 池下 BuffSystem / RewardPoolResolver / ShopRoomController / EventOutcomeExecutor / GameSessionPresenter 全链路防崩溃与防卡死；
    /// 5) 磁盘 Rooms/ 与 Relics/ 零残留旧版 v1 Buff ID 硬引用与硬约束校验。
    /// </summary>
    [TestFixture]
    public sealed class T62BuffCleanupAndEightSeriesTests
    {
        private static string BuffsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        private static string RoomsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Rooms");

        private static string RelicsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Relics");

        private static readonly string[] DeletedLegacyV1BuffIds =
        {
            "buff_adj_def_3",
            "buff_armor_pierce",
            "buff_atk_6",
            "buff_atk_pct_12",
            "buff_back_volley",
            "buff_battle_fervor",
            "buff_def_4",
            "buff_first_strike",
            "buff_front_bastion",
            "buff_hp_15",
            "buff_hp_flat_25",
            "buff_low_hp_counter",
            "buff_low_hp_guard",
            "buff_mid_support",
            "buff_mid_tactics",
            "buff_round_regen",
            "buff_spd_15",
            "buff_spd_flat_4"
        };

        [TearDown]
        public void TearDown()
        {
            BuffCatalog.ResetDefault();
            RelicCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. 8 大 BuffSeries 枚举解析与非法值拦截
        // ==================================================================

        [Test]
        public void T62_01_BuffSeries_SupportsAllEightSeries_AndRejectsNoneNumericAndTypos()
        {
            BuffSeries[] expectedOrder =
            {
                BuffSeries.Collapse,
                BuffSeries.Corrosion,
                BuffSeries.FrostMirror,
                BuffSeries.Bastion,
                BuffSeries.OrbitShift,
                BuffSeries.Resonance,
                BuffSeries.TwinStar,
                BuffSeries.Starfall,
                BuffSeries.Void
            };

            Assert.AreEqual(0, (int)BuffSeries.None);
            Assert.AreEqual(9, BuffSeriesHelper.AllValidSeries.Count);

            for (int i = 0; i < expectedOrder.Length; i++)
            {
                BuffSeries series = expectedOrder[i];
                Assert.AreEqual(i + 1, (int)series);
                Assert.AreEqual(series, BuffSeriesHelper.AllValidSeries[i]);
                Assert.IsTrue(BuffSeriesHelper.IsValidSeries(series));

                string jsonName = BuffSeriesHelper.ToJsonString(series);
                Assert.IsTrue(BuffSeriesHelper.TryParseStrict(jsonName, out BuffSeries parsedExact));
                Assert.AreEqual(series, parsedExact);

                Assert.IsTrue(BuffSeriesHelper.TryParseStrict("  " + jsonName.ToLowerInvariant() + "  ", out BuffSeries parsedLower));
                Assert.AreEqual(series, parsedLower);
            }

            // 严格拦截 None、数字下标、拼写错误与空白
            string[] invalidInputs =
            {
                null,
                string.Empty,
                "   ",
                "None",
                "none",
                "0",
                "1",
                "6",
                "7",
                "8",
                "9",
                "-1",
                "+6",
                "Resonace",
                "TwinStars",
                "Starfal",
                "UnknownSeries"
            };

            for (int i = 0; i < invalidInputs.Length; i++)
            {
                Assert.IsFalse(
                    BuffSeriesHelper.TryParseStrict(invalidInputs[i], out BuffSeries parsed),
                    $"Expected invalid BuffSeries input '{invalidInputs[i]}' to be rejected.");
                Assert.AreEqual(BuffSeries.None, parsed);
            }

            Assert.IsFalse(BuffSeriesHelper.IsValidSeries(BuffSeries.None));
            Assert.IsFalse(BuffSeriesHelper.IsValidSeries((BuffSeries)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffSeriesHelper.ToJsonString(BuffSeries.None));
        }

        // ==================================================================
        // 2. 新增 3 系列 JSON 解析、8 系列共鸣汇总与融合合并
        // ==================================================================

        [Test]
        public void T62_02_NewThreeSeries_ParseValidateAndResonanceMergeLosslesslyInEnumOrder()
        {
            const string resonanceStar1Json = @"{
                ""schemaVersion"": 2,
                ""id"": ""t62_resonance_1"",
                ""seriesPoints"": [{ ""series"": ""Resonance"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool"",
                ""triggerEffects"": []
            }";

            const string twinStarStar2Json = @"{
                ""schemaVersion"": 2,
                ""id"": ""t62_twinstar_2"",
                ""seriesPoints"": [{ ""series"": ""TwinStar"", ""points"": 1 }],
                ""tier"": ""Star2"",
                ""sourceChannel"": ""StandardPool"",
                ""triggerEffects"": []
            }";

            const string starfallEvent3Json = @"{
                ""schemaVersion"": 2,
                ""id"": ""t62_starfall_evt"",
                ""seriesPoints"": [
                    { ""series"": ""Starfall"", ""points"": 1 },
                    { ""series"": ""Resonance"", ""points"": 1 }
                ],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event"",
                ""drawbackDescription"": ""测试代价占位"",
                ""triggerEffects"": []
            }";

            const string fusionExJson = @"{
                ""schemaVersion"": 2,
                ""id"": ""t62_fusion_ex"",
                ""seriesPoints"": [
                    { ""series"": ""TwinStar"", ""points"": 2 },
                    { ""series"": ""Starfall"", ""points"": 1 }
                ],
                ""tier"": ""FusionEx"",
                ""sourceChannel"": ""ShopFusion"",
                ""allowInStandardPool"": false,
                ""sourceBuffIds"": [""t62_twinstar_2"", ""t62_starfall_evt""],
                ""triggerEffects"": []
            }";

            IReadOnlyList<BuffDefinition> parsed = BuffDatabaseJsonLoader.LoadSeriesBuffsFromNamedJsonTextsWithDiagnostics(
                new[]
                {
                    new KeyValuePair<string, string>("res1.json", resonanceStar1Json),
                    new KeyValuePair<string, string>("ts2.json", twinStarStar2Json),
                    new KeyValuePair<string, string>("sf3.json", starfallEvent3Json),
                    new KeyValuePair<string, string>("ex.json", fusionExJson)
                },
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(4, parsed.Count);

            // 9 系列总点数统计
            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(parsed);
            Assert.AreEqual(9, totals.Count);
            Assert.IsFalse(totals.ContainsKey(BuffSeries.None));
            Assert.AreEqual(0, totals[BuffSeries.Collapse]);
            Assert.AreEqual(0, totals[BuffSeries.Corrosion]);
            Assert.AreEqual(0, totals[BuffSeries.FrostMirror]);
            Assert.AreEqual(0, totals[BuffSeries.Bastion]);
            Assert.AreEqual(0, totals[BuffSeries.OrbitShift]);
            Assert.AreEqual(2, totals[BuffSeries.Resonance]);
            Assert.AreEqual(3, totals[BuffSeries.TwinStar]);
            Assert.AreEqual(2, totals[BuffSeries.Starfall]);
            Assert.AreEqual(0, totals[BuffSeries.Void]);

            // 融合合并：同系叠加（Resonance 1+1=2）、异系保留（Starfall+1, TwinStar+1, Collapse+1），按枚举顺序稳定输出
            IReadOnlyList<BuffSeriesPoint> merged = BuffResonanceCalculator.MergeSeriesPoints(
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.Starfall, 1),
                    new BuffSeriesPoint(BuffSeries.Resonance, 1)
                },
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.TwinStar, 2),
                    new BuffSeriesPoint(BuffSeries.Resonance, 1),
                    new BuffSeriesPoint(BuffSeries.Collapse, 1)
                });

            Assert.AreEqual(4, merged.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 1), merged[0]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Resonance, 2), merged[1]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.TwinStar, 2), merged[2]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Starfall, 1), merged[3]);
            Assert.AreEqual(6, BuffResonanceCalculator.GetTotalPoints(merged));

            // Loader 仍严格拦截数字下标 6/7/8 与 None
            const string numericNewSeriesJson = @"{
                ""schemaVersion"": 2,
                ""id"": ""t62_bad_num_6"",
                ""seriesPoints"": [{ ""series"": ""6"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException numEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(numericNewSeriesJson, "bad_num_6.json"));
            Assert.AreEqual("seriesPoints[0].series", numEx.FieldPath);
            StringAssert.Contains("Resonance", numEx.Message);
            StringAssert.Contains("TwinStar", numEx.Message);
            StringAssert.Contains("Starfall", numEx.Message);
            StringAssert.Contains("Void", numEx.Message);
        }

        // ==================================================================
        // 3. 空 Buff 目录与 UnityJsonBuffCatalogProvider / BuffCatalog 安全降级
        // ==================================================================

        [Test]
        public void T62_03_ClearedBuffsDirectory_LoadsAndInstallsEmptyPoolSafelyWithoutThrowing()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Buffs directory should be retained: {BuffsDirectory}");

            // 确认 18 份已删除的旧版 v1 Buff 文件零残留
            for (int i = 0; i < DeletedLegacyV1BuffIds.Length; i++)
            {
                string legacyPath = Path.Combine(BuffsDirectory, DeletedLegacyV1BuffIds[i] + ".json");
                Assert.IsFalse(File.Exists(legacyPath), $"Deleted legacy v1 buff file must not exist: {legacyPath}");
            }

            // 隔离空目录验证：空目录加载与空 Resources 目录加载不抛异常且返回空列表
            string tempEmptyDir = Path.Combine(Path.GetTempPath(), "StarFormation_T62_EmptyBuffs_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempEmptyDir);
            try
            {
                IReadOnlyList<BuffDefinition> diskLoaded = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                    tempEmptyDir,
                    out IReadOnlyList<string> warnings);
                Assert.AreEqual(0, warnings.Count);
                Assert.AreEqual(0, diskLoaded.Count);
            }
            finally
            {
                if (Directory.Exists(tempEmptyDir))
                {
                    Directory.Delete(tempEmptyDir, recursive: true);
                }
            }

            const string emptyResourcesFolder = "Data/Buffs_Empty_T62_NonExistent";
            IReadOnlyList<BuffDefinition> resLoaded = UnityJsonBuffCatalogProvider.LoadFromResources(emptyResourcesFolder);
            Assert.IsNotNull(resLoaded);
            Assert.AreEqual(0, resLoaded.Count);

            Assert.IsTrue(UnityJsonBuffCatalogProvider.TryLoadFromResources(
                out IReadOnlyList<BuffDefinition> tryPool,
                out string loadErr,
                emptyResourcesFolder));
            Assert.AreEqual(string.Empty, loadErr);
            Assert.IsNotNull(tryPool);
            Assert.AreEqual(0, tryPool.Count);

            // 注入空池后 BuffCatalog 与 GameSessionPresenter.BuildSessionBuffPool 均安全返回空集合
            Assert.IsTrue(UnityJsonBuffCatalogProvider.TryInstallFromResources(
                out IReadOnlyList<BuffDefinition> installed,
                out string installErr,
                emptyResourcesFolder));
            Assert.AreEqual(string.Empty, installErr);
            Assert.AreEqual(0, installed.Count);
            Assert.IsTrue(BuffCatalog.HasInjectedDefault);
            Assert.AreEqual(0, BuffCatalog.CreateDefaultPool().Count);

            IReadOnlyList<BuffDefinition> sessionPool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.IsNotNull(sessionPool);
            Assert.AreEqual(0, sessionPool.Count);
        }

        // ==================================================================
        // 4. 空池下 Reward / Shop / Event / Presenter 全链路安全降级
        // ==================================================================

        [Test]
        public void T62_04_EmptyBuffPool_RewardShopEventAndPresenterDegradeGracefullyWithoutCrashOrSoftlock()
        {
            var emptyBuffSystem = new BuffSystem(Array.Empty<BuffDefinition>(), new SeededRandomSource(6204));
            var rng = new SeededRandomSource(6204);

            // A) BuffSystem 空池抽卡与直接发放安全返回
            Assert.AreEqual(0, emptyBuffSystem.RollChoices(3).Count);
            Assert.IsFalse(emptyBuffSystem.TryGrantBuffDirect("buff_atk_6", out BuffDefinition grantedDirect));
            Assert.IsNull(grantedDirect);

            // B) RewardPoolResolver 空 Buff 池安全降级（不崩溃、返回空 BuffChoices、遗物正常结算）
            var resolver = new RewardPoolResolver(RelicCatalog.Default);
            NodeRewardBundle battleBundle = resolver.ResolveRewards(MapNodeType.Battle, emptyBuffSystem, rng);
            Assert.IsNotNull(battleBundle);
            Assert.AreEqual(0, battleBundle.BuffChoices.Count);

            NodeRewardBundle bossBundle = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Boss,
                emptyBuffSystem,
                rng,
                noRelicStreakCount: 3);
            Assert.IsNotNull(bossBundle);
            Assert.AreEqual(0, bossBundle.BuffChoices.Count);
            Assert.IsTrue(bossBundle.HasRelicReward, "Empty buff pool should not block Boss relic reward.");

            // C) ShopRoomController 空 Buff 池下：targetId == null 与指定 targetId 的 Buff 商品均安全标不可购且不扣星尘
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.IsTrue(roomDb.TryGetRoom("ROOM_SHP_星尘补给市集", out RoomDefinition marketRoom));
            var marketShop = new ShopRoomController(marketRoom);

            ShopOfferRuntimeState randomBuffOffer = marketShop.EvaluateOffer(
                "OFFER_BUFF_SAMPLE",
                currency: 200,
                narrativeContext: NarrativeEvaluationContext.Empty,
                buffSystem: emptyBuffSystem);
            Assert.IsNotNull(randomBuffOffer);
            Assert.IsFalse(randomBuffOffer.CanPurchase);
            StringAssert.Contains("暂无可用 Buff", randomBuffOffer.UnpurchasableReason);

            int currency = 200;
            ShopPurchaseResult buyResult = marketShop.TryPurchase(
                "OFFER_BUFF_SAMPLE",
                ref currency,
                partyUnits: Array.Empty<ICharacterBase>(),
                narrativeContext: NarrativeEvaluationContext.Empty,
                buffSystem: emptyBuffSystem,
                relicInventory: new RelicInventory(),
                relicCatalog: RelicCatalog.Default,
                random: rng);
            Assert.IsFalse(buyResult.Success);
            Assert.AreEqual(200, currency, "Failed buff purchase on empty pool must not deduct currency.");

            // 指定不存在的 targetId 在非空或空池下同样不可购且不扣钱
            var customShopRoom = new RoomDefinition(
                roomId: "ROOM_SHP_T62_MISSING_BUFF",
                displayName: "测试商店",
                nodeType: MapNodeType.Shop,
                layerMin: 1,
                layerMax: 12,
                weight: 100,
                bgmKey: null,
                introDialogue: null,
                tags: Array.Empty<string>(),
                shopPayload: new ShopRoomPayload(
                    relicSlotCount: 1,
                    refreshCost: 25,
                    allowSkip: true,
                    offers: new[]
                    {
                        new ShopItemOfferDefinition("OFFER_MISSING_ID", "缺失模组", "Buff", 60, 1, "buff_deleted_legacy", "测试")
                    }));
            var missingIdShop = new ShopRoomController(customShopRoom);
            ShopPurchaseResult missingBuy = missingIdShop.TryPurchase(
                "OFFER_MISSING_ID",
                ref currency,
                buffSystem: new BuffSystem(new[]
                {
                    BuffDefinition.CreateSeriesBuff(
                        "t62_only_valid",
                        new[] { new BuffSeriesPoint(BuffSeries.Resonance, 1) },
                        BuffTier.Star1,
                        BuffSourceChannel.StandardPool)
                }));
            Assert.IsFalse(missingBuy.Success);
            Assert.AreEqual(ShopPurchaseFailureKind.OfferNotFound, missingBuy.FailureKind);
            Assert.AreEqual(200, currency);

            // D) EventOutcomeExecutor 空池与空 targetId GrantBuff 安全告警不崩溃
            int evtCurrency = 50;
            EventOutcomeExecutionReport evtReport = EventOutcomeExecutor.Execute(
                new[]
                {
                    new EventOutcomeDefinition(EventOutcomeKind.GrantBuff, null, 1),
                    new EventOutcomeDefinition(EventOutcomeKind.GrantBuff, "buff_atk_6", 1),
                    new EventOutcomeDefinition(EventOutcomeKind.ModifyCurrency, null, 20)
                },
                partyUnits: Array.Empty<ICharacterBase>(),
                buffSystem: emptyBuffSystem,
                relicInventory: new RelicInventory(),
                currency: ref evtCurrency);
            Assert.AreEqual(70, evtCurrency);
            Assert.AreEqual(0, evtReport.GrantedBuffIds.Count);
            Assert.AreEqual(2, evtReport.Warnings.Count);

            // E) GameSessionPresenter 在空 Buff 池调用 OpenPostStageBuffChoice 时不抛异常、自动推进不卡死
            var host = new GameObject("T62_Presenter_EmptyBuffHost");
            try
            {
                var presenter = host.AddComponent<GameSessionPresenter>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

                var stageManager = new StageManager(GameConfig.Default);
                stageManager.StartRun();

                typeof(GameSessionPresenter).GetField("_config", flags).SetValue(presenter, GameConfig.Default);
                typeof(GameSessionPresenter).GetField("_random", flags).SetValue(presenter, new SeededRandomSource(6205));
                typeof(GameSessionPresenter).GetField("_buffSystem", flags).SetValue(presenter, emptyBuffSystem);
                typeof(GameSessionPresenter).GetField("_rewardPoolResolver", flags).SetValue(presenter, resolver);
                typeof(GameSessionPresenter).GetField("_relicInventory", flags).SetValue(presenter, new RelicInventory());
                typeof(GameSessionPresenter).GetField("_stageManager", flags).SetValue(presenter, stageManager);

                MethodInfo openPostStage = typeof(GameSessionPresenter).GetMethod("OpenPostStageBuffChoice", flags);
                Assert.IsNotNull(openPostStage);
                Assert.DoesNotThrow(() => openPostStage.Invoke(presenter, new object[] { 1 }));
                Assert.AreEqual(2, stageManager.CurrentStageIndex, "Empty buff pool should auto-advance stage without softlocking.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ==================================================================
        // 5. 房间 / 遗物 JSON 零残留旧版 v1 Buff ID + 硬约束检查
        // ==================================================================

        [Test]
        public void T62_05_DiskRoomsAndRelics_HaveZeroLegacyV1BuffReferences_AndPassValidation()
        {
            string[] roomJsonFiles = Directory.GetFiles(RoomsDirectory, "*.json", SearchOption.AllDirectories);
            string[] relicJsonFiles = Directory.GetFiles(RelicsDirectory, "*.json", SearchOption.AllDirectories);
            Assert.Greater(roomJsonFiles.Length, 0);
            Assert.Greater(relicJsonFiles.Length, 0);

            var allDataFiles = new List<string>(roomJsonFiles.Length + relicJsonFiles.Length);
            allDataFiles.AddRange(roomJsonFiles);
            allDataFiles.AddRange(relicJsonFiles);

            for (int f = 0; f < allDataFiles.Count; f++)
            {
                string content = File.ReadAllText(allDataFiles[f]);
                Assert.IsFalse(content.IndexOf('\u25B6') >= 0, $"Forbidden U+25B6 found in {allDataFiles[f]}");

                for (int b = 0; b < DeletedLegacyV1BuffIds.Length; b++)
                {
                    StringAssert.DoesNotContain(
                        DeletedLegacyV1BuffIds[b],
                        content,
                        $"Deleted legacy v1 buff id '{DeletedLegacyV1BuffIds[b]}' still referenced in {allDataFiles[f]}");
                }
            }

            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.AreEqual(roomJsonFiles.Length, roomDb.Count);

            string eventDir = Path.Combine(RoomsDirectory, "Event");
            EventRoomBatchImportResult batch = RoomDatabaseJsonLoader.ImportEventRoomsFromDirectory(
                eventDir,
                searchPattern: "*.json",
                recursive: false,
                relicCatalog: RelicCatalog.Default);
            Assert.IsTrue(batch.AllPassed, batch.FormatSummary());
            Assert.AreEqual(0, batch.Warnings.Count, string.Join("\n", batch.Warnings));

            // 硬约束检查
            string coreAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef"));
            string uiAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "UI", "StarGrid.UI.asmdef"));
            StringAssert.Contains("\"noEngineReferences\": true", coreAsmdef);
            StringAssert.DoesNotContain("Unity.InputSystem", uiAsmdef);
        }
    }
}
