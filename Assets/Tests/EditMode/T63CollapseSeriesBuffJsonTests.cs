using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T63 / T64 坍缩（Collapse）系列 20 份 Schema v2 Buff JSON 批量落盘与 3★ 渠道（1 事件 + 2 融合）验收单测：
    /// 1) 从 Assets/Resources/Data/Buffs/ 全量加载 20 份坍缩 JSON，零报错、零告警、零重复 ID、零裸 passiveStatBonus、零 U+25B6；
    /// 2) 校验星级与数量分布：Star1 = 10、Star2 = 7、Star3Event = 1、FusionEx = 2；
    /// 3) 校验常规池过滤与运行时兼容（UnityJsonBuffCatalogProvider / BuffCatalog / BuffSystem / RewardPoolResolver / ShopRoomController / BuildSessionBuffPool）：
    ///    17 份进入常规随机池，3 份 3★（1 事件 + 2 融合）严禁混入常规池且仍支持定向发放；
    /// 4) 校验 seriesPoints：1★/2★ 总点数均为 1，3★ 三份（1 事件 + 2 融合）总点数均为 2 且全部为纯 Collapse；
    /// 5) 校验 collapse_3_01（Star3Event）具备非空 drawbackDescription 与非空 costEffects[]，
    ///    校验 collapse_3_02 / collapse_3_03（FusionEx）为 ShopFusion、不含负面代价且 sourceBuffIds 各含 2 个不同且存在于池中的 2★ 坍缩 ID，以及 Core/UI 硬约束。
    /// </summary>
    [TestFixture]
    public sealed class T63CollapseSeriesBuffJsonTests
    {
        private static string BuffsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        private static readonly string[] ExpectedStar1Ids =
        {
            "collapse_1_01",
            "collapse_1_02",
            "collapse_1_03",
            "collapse_1_04",
            "collapse_1_05",
            "collapse_1_06",
            "collapse_1_07",
            "collapse_1_08",
            "collapse_1_09",
            "collapse_1_10"
        };

        private static readonly string[] ExpectedStar2Ids =
        {
            "collapse_2_01",
            "collapse_2_02",
            "collapse_2_03",
            "collapse_2_04",
            "collapse_2_05",
            "collapse_2_06",
            "collapse_2_07"
        };

        private static readonly string[] ExpectedStar3EventIds =
        {
            "collapse_3_01"
        };

        private static readonly string[] ExpectedFusionExIds =
        {
            "collapse_3_02",
            "collapse_3_03"
        };

        private static readonly string[] ExpectedAllThreeStarIds =
        {
            "collapse_3_01",
            "collapse_3_02",
            "collapse_3_03"
        };

        [TearDown]
        public void TearDown()
        {
            BuffCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. 磁盘全量加载、零告警、零重复 ID、零 passiveStatBonus、零 U+25B6
        // ==================================================================

        [Test]
        public void T63_01_DiskCollapseBuffJsons_LoadAll20Cleanly_NoWarningsNoPassiveBonusNoForbiddenGlyph()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Missing Buffs directory: {BuffsDirectory}");

            string[] files = Directory.GetFiles(BuffsDirectory, "buff_collapse_*.json", SearchOption.TopDirectoryOnly);
            Assert.AreEqual(20, files.Length, "Expected exactly 20 Collapse v2 Buff JSON files.");

            for (int i = 0; i < files.Length; i++)
            {
                string raw = File.ReadAllText(files[i]);
                Assert.IsFalse(raw.IndexOf('\u25B6') >= 0, $"Forbidden U+25B6 found in {files[i]}");
                StringAssert.DoesNotContain("passiveStatBonus", raw, $"Bare passiveStatBonus forbidden in {files[i]}");
            }

            IReadOnlyList<BuffDefinition> loadedStrict = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> strictWarnings,
                searchPattern: "buff_collapse_*.json");

            Assert.AreEqual(0, strictWarnings.Count, string.Join("\n", strictWarnings));
            Assert.AreEqual(20, loadedStrict.Count);

            IReadOnlyList<BuffDefinition> loadedGeneral = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> generalWarnings,
                searchPattern: "buff_collapse_*.json");

            Assert.AreEqual(0, generalWarnings.Count, string.Join("\n", generalWarnings));
            Assert.AreEqual(20, loadedGeneral.Count);

            var expectedAll = new HashSet<string>(
                ExpectedStar1Ids.Concat(ExpectedStar2Ids).Concat(ExpectedAllThreeStarIds),
                StringComparer.Ordinal);
            var actualAll = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < loadedStrict.Count; i++)
            {
                BuffDefinition buff = loadedStrict[i];
                Assert.IsTrue(buff.IsSeriesBuff);
                Assert.AreEqual(2, buff.SchemaVersion);
                Assert.IsTrue(actualAll.Add(buff.Id), $"Duplicate buff id: {buff.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.DisplayName), $"Missing displayName on {buff.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.Description), $"Missing description on {buff.Id}");
                Assert.Greater(buff.TriggerEffects.Count, 0, $"Expected triggerEffects[] on {buff.Id}");
            }

            Assert.IsTrue(expectedAll.SetEquals(actualAll), "Loaded Collapse buff IDs must match the exact 20 planned IDs.");
        }

        // ==================================================================
        // 2. 星级分布、seriesPoints 规则与 3★ 事件代价约束
        // ==================================================================

        [Test]
        public void T63_02_CollapseBuffs_MatchTierDistribution_SeriesPoints_AndStar3EventDrawbacks()
        {
            IReadOnlyList<BuffDefinition> buffs = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectory(
                BuffsDirectory,
                searchPattern: "buff_collapse_*.json");

            List<BuffDefinition> star1 = buffs.Where(b => b.Tier == BuffTier.Star1).ToList();
            List<BuffDefinition> star2 = buffs.Where(b => b.Tier == BuffTier.Star2).ToList();
            List<BuffDefinition> star3Event = buffs.Where(b => b.Tier == BuffTier.Star3Event).ToList();
            List<BuffDefinition> fusionEx = buffs.Where(b => b.Tier == BuffTier.FusionEx).ToList();

            Assert.AreEqual(10, star1.Count);
            Assert.AreEqual(7, star2.Count);
            Assert.AreEqual(1, star3Event.Count);
            Assert.AreEqual(2, fusionEx.Count);

            var star2Ids = new HashSet<string>(star2.Select(b => b.Id), StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(ExpectedStar2Ids, star2Ids);

            // 1★ 与 2★：常规池、allowInStandardPool=true、纯 Collapse +1
            foreach (BuffDefinition b in star1.Concat(star2))
            {
                Assert.AreEqual(BuffSourceChannel.StandardPool, b.SourceChannel, b.Id);
                Assert.IsTrue(b.AllowInStandardPool, b.Id);
                Assert.AreEqual(1, b.SeriesPoints.Count, b.Id);
                Assert.AreEqual(BuffSeries.Collapse, b.SeriesPoints[0].Series, b.Id);
                Assert.AreEqual(1, b.SeriesPoints[0].Points, b.Id);
                Assert.AreEqual(1, b.TotalSeriesPoints, b.Id);
            }

            // 3★ Event（1 张：collapse_3_01）：Event 渠道、allowInStandardPool=false、纯 Collapse +2、必带 drawbackDescription 与 costEffects[]
            var star3EventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BuffDefinition b in star3Event)
            {
                star3EventIds.Add(b.Id);
                Assert.AreEqual(BuffSourceChannel.Event, b.SourceChannel, b.Id);
                Assert.IsFalse(b.AllowInStandardPool, b.Id);
                Assert.AreEqual(RarityTier.ThreeStar, b.Rarity, b.Id);
                Assert.AreEqual(1, b.SeriesPoints.Count, b.Id);
                Assert.AreEqual(BuffSeries.Collapse, b.SeriesPoints[0].Series, b.Id);
                Assert.AreEqual(2, b.SeriesPoints[0].Points, b.Id);
                Assert.AreEqual(2, b.TotalSeriesPoints, b.Id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(b.DrawbackDescription), $"Missing drawbackDescription on {b.Id}");
                Assert.Greater(b.CostEffects.Count, 0, $"Missing costEffects[] on {b.Id}");
            }

            CollectionAssert.AreEquivalent(ExpectedStar3EventIds, star3EventIds);

            // 3★ FusionEx（2 张：collapse_3_02 / collapse_3_03）：ShopFusion 渠道、allowInStandardPool=false、
            // 纯 Collapse +2、无负面代价、sourceBuffIds 各含 2 个不同且存在于池中的 2★ 坍缩 ID
            var fusionExById = new Dictionary<string, BuffDefinition>(StringComparer.Ordinal);
            foreach (BuffDefinition b in fusionEx)
            {
                fusionExById[b.Id] = b;
                Assert.AreEqual(BuffSourceChannel.ShopFusion, b.SourceChannel, b.Id);
                Assert.IsFalse(b.AllowInStandardPool, b.Id);
                Assert.AreEqual(RarityTier.ThreeStar, b.Rarity, b.Id);
                Assert.AreEqual(1, b.SeriesPoints.Count, b.Id);
                Assert.AreEqual(BuffSeries.Collapse, b.SeriesPoints[0].Series, b.Id);
                Assert.AreEqual(2, b.SeriesPoints[0].Points, b.Id);
                Assert.AreEqual(2, b.TotalSeriesPoints, b.Id);
                Assert.IsTrue(string.IsNullOrEmpty(b.DrawbackDescription), $"FusionEx '{b.Id}' must not carry event drawbackDescription.");
                Assert.AreEqual(0, b.CostEffects.Count, $"FusionEx '{b.Id}' must not carry event costEffects[].");

                Assert.AreEqual(2, b.SourceBuffIds.Count, $"FusionEx '{b.Id}' must reference exactly 2 sourceBuffIds.");
                var distinctSources = new HashSet<string>(b.SourceBuffIds, StringComparer.Ordinal);
                Assert.AreEqual(2, distinctSources.Count, $"FusionEx '{b.Id}' sourceBuffIds must be distinct.");
                foreach (string srcId in b.SourceBuffIds)
                {
                    Assert.IsTrue(
                        star2Ids.Contains(srcId),
                        $"FusionEx '{b.Id}' sourceBuffId '{srcId}' must exist in the 2★ Collapse buff pool.");
                }
            }

            CollectionAssert.AreEquivalent(ExpectedFusionExIds, fusionExById.Keys);
            CollectionAssert.AreEqual(new[] { "collapse_2_01", "collapse_2_02" }, fusionExById["collapse_3_02"].SourceBuffIds);
            CollectionAssert.AreEqual(new[] { "collapse_2_06", "collapse_2_07" }, fusionExById["collapse_3_03"].SourceBuffIds);

            // 共鸣总点数汇总：10*1 + 7*1 + 1*2 + 2*2 = 23 点纯 Collapse
            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(buffs);
            Assert.AreEqual(23, totals[BuffSeries.Collapse]);
            Assert.AreEqual(0, totals[BuffSeries.Corrosion]);
            Assert.AreEqual(0, totals[BuffSeries.FrostMirror]);
            Assert.AreEqual(0, totals[BuffSeries.Bastion]);
            Assert.AreEqual(0, totals[BuffSeries.OrbitShift]);
            Assert.AreEqual(0, totals[BuffSeries.Resonance]);
            Assert.AreEqual(0, totals[BuffSeries.TwinStar]);
            Assert.AreEqual(0, totals[BuffSeries.Starfall]);
        }

        // ==================================================================
        // 3. 运行时 Provider / Catalog / BuffSystem / Reward / Shop 常规池隔离验收
        // ==================================================================

        [Test]
        public void T63_03_RuntimeLoadingAndStandardPoolFiltering_StrictlyExcludesStar3EventIncludingCollapse303()
        {
            Assert.IsTrue(
                UnityJsonBuffCatalogProvider.TryInstallFromResources(out IReadOnlyList<BuffDefinition> installed, out string error),
                $"Failed to install Buffs from Resources: {error}");
            Assert.AreEqual(string.Empty, error);
            Assert.GreaterOrEqual(installed.Count, 20);
            Assert.IsTrue(BuffCatalog.HasInjectedDefault);

            static bool IsCollapseBuff(BuffDefinition buff)
            {
                return buff != null
                    && buff.SeriesPoints != null
                    && buff.SeriesPoints.Any(p => p.Series == BuffSeries.Collapse);
            }

            List<BuffDefinition> installedCollapse = installed.Where(IsCollapseBuff).ToList();
            Assert.AreEqual(20, installedCollapse.Count, "Expected exactly 20 Collapse v2 buffs installed from Resources.");

            IReadOnlyList<BuffDefinition> defaultPool = BuffCatalog.CreateDefaultPool();
            Assert.AreEqual(installed.Count, defaultPool.Count);
            Assert.AreEqual(20, defaultPool.Count(IsCollapseBuff));

            IReadOnlyList<BuffDefinition> sessionPool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.AreEqual(installed.Count, sessionPool.Count, "Series buff pool must not append legacy v1 keyword shim buffs.");
            List<BuffDefinition> sessionCollapse = sessionPool.Where(IsCollapseBuff).ToList();
            Assert.AreEqual(20, sessionCollapse.Count);

            // 常规随机池：坍缩系列严格为 10 份 1★ + 7 份 2★ = 17 份，且全池零 Star3Event / FusionEx
            IReadOnlyList<BuffDefinition> standardPool = BuffCatalog.CreateStandardPool();
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.FusionEx));

            List<BuffDefinition> standardCollapse = standardPool.Where(IsCollapseBuff).ToList();
            Assert.AreEqual(17, standardCollapse.Count);
            Assert.AreEqual(10, standardCollapse.Count(b => b.Tier == BuffTier.Star1));
            Assert.AreEqual(7, standardCollapse.Count(b => b.Tier == BuffTier.Star2));
            Assert.AreEqual(0, standardCollapse.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(0, standardCollapse.Count(b => b.Tier == BuffTier.FusionEx));

            var forbiddenThreeStarIds = new HashSet<string>(ExpectedAllThreeStarIds, StringComparer.Ordinal);
            foreach (BuffDefinition b in standardPool)
            {
                Assert.IsTrue(b.AllowInStandardPool, b.Id);
                Assert.IsFalse(forbiddenThreeStarIds.Contains(b.Id), $"3★ buff '{b.Id}' leaked into standard pool.");
            }

            // BuffSystem.RollChoices / RollChoicesByWeights / RewardPoolResolver（含 Boss 保底 ThreeStar 档位）严禁抽出 3★（1 事件 + 2 融合）
            var buffSystem = new BuffSystem(sessionCollapse, new SeededRandomSource(6303));
            Assert.AreEqual(17, buffSystem.GetStandardPool().Count);

            IReadOnlyList<BuffDefinition> allRolled = buffSystem.RollChoices(20);
            Assert.AreEqual(17, allRolled.Count, "RollChoices must cap at the 17 AllowInStandardPool buffs.");
            for (int i = 0; i < allRolled.Count; i++)
            {
                Assert.IsTrue(allRolled[i].AllowInStandardPool, allRolled[i].Id);
                Assert.IsFalse(forbiddenThreeStarIds.Contains(allRolled[i].Id), $"RollChoices leaked '{allRolled[i].Id}'.");
            }

            var resolver = new RewardPoolResolver(RelicCatalog.Default);
            MapNodeType[] nodeTypes = { MapNodeType.Battle, MapNodeType.Elite, MapNodeType.Boss, MapNodeType.Reward };
            for (int n = 0; n < nodeTypes.Length; n++)
            {
                for (int trial = 0; trial < 30; trial++)
                {
                    var rng = new SeededRandomSource(63000 + (n * 100) + trial);
                    NodeRewardBundle bundle = resolver.ResolveRewardsWithAntiRepeatAndPity(
                        nodeTypes[n],
                        buffSystem,
                        rng);

                    Assert.AreEqual(3, bundle.BuffChoices.Count);
                    for (int c = 0; c < bundle.BuffChoices.Count; c++)
                    {
                        BuffDefinition picked = bundle.BuffChoices[c];
                        Assert.IsTrue(picked.AllowInStandardPool, $"Node {nodeTypes[n]} leaked non-standard buff '{picked.Id}'.");
                        Assert.AreNotEqual("collapse_3_01", picked.Id);
                        Assert.AreNotEqual("collapse_3_02", picked.Id);
                        Assert.AreNotEqual("collapse_3_03", picked.Id);
                    }
                }
            }

            // 商店随机模组商品（targetId == null）同样严禁抽出 Star3Event
            var shopRoom = new RoomDefinition(
                roomId: "ROOM_SHP_T63_RANDOM_BUFF",
                displayName: "测试随机模组商店",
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
                        new ShopItemOfferDefinition("OFFER_RAND_BUFF", "随机战术模组", "Buff", 50, 20, null, "随机获得 1 枚常规模组")
                    }));

            var shopController = new ShopRoomController(shopRoom);
            int currency = 2000;
            var shopRng = new SeededRandomSource(6399);
            int boughtCount = 0;
            for (int i = 0; i < 20; i++)
            {
                ShopPurchaseResult res = shopController.TryPurchase(
                    "OFFER_RAND_BUFF",
                    ref currency,
                    buffSystem: buffSystem,
                    random: shopRng);

                if (!res.Success)
                {
                    break;
                }

                boughtCount++;
                Assert.IsFalse(
                    forbiddenThreeStarIds.Contains(res.GrantedTargetId),
                    $"Shop random buff purchase leaked 3★ buff '{res.GrantedTargetId}'.");
            }

            Assert.AreEqual(17, boughtCount, "Shop random buff pool must exhaust at exactly 17 StandardPool buffs without leaking 3★ buffs.");

            // 定向发放通道（TryGrantBuffDirect）仍可正常发放 1 张事件 3★（collapse_3_01）与 2 张融合 3★（collapse_3_02 / collapse_3_03）
            Assert.IsTrue(buffSystem.TryGrantBuffDirect("collapse_3_01", out BuffDefinition grantedEventBuff));
            Assert.IsNotNull(grantedEventBuff);
            Assert.AreEqual("collapse_3_01", grantedEventBuff.Id);
            Assert.AreEqual(BuffTier.Star3Event, grantedEventBuff.Tier);
            Assert.AreEqual(BuffSourceChannel.Event, grantedEventBuff.SourceChannel);
            Assert.AreEqual(1, buffSystem.GetStackCount("collapse_3_01"));

            Assert.IsTrue(buffSystem.TryGrantBuffDirect("collapse_3_02", out BuffDefinition grantedFusion02));
            Assert.IsNotNull(grantedFusion02);
            Assert.AreEqual("collapse_3_02", grantedFusion02.Id);
            Assert.AreEqual(BuffTier.FusionEx, grantedFusion02.Tier);
            Assert.AreEqual(BuffSourceChannel.ShopFusion, grantedFusion02.SourceChannel);
            Assert.AreEqual(1, buffSystem.GetStackCount("collapse_3_02"));

            Assert.IsTrue(buffSystem.TryGrantBuffDirect("collapse_3_03", out BuffDefinition grantedFusion03));
            Assert.IsNotNull(grantedFusion03);
            Assert.AreEqual("collapse_3_03", grantedFusion03.Id);
            Assert.AreEqual(BuffTier.FusionEx, grantedFusion03.Tier);
            Assert.AreEqual(BuffSourceChannel.ShopFusion, grantedFusion03.SourceChannel);
            Assert.AreEqual(1, buffSystem.GetStackCount("collapse_3_03"));
        }

        // ==================================================================
        // 4. 硬约束校验（noEngineReferences / 无 InputSystem）
        // ==================================================================

        [Test]
        public void T63_04_ProjectHardConstraints_RemainIntact()
        {
            string coreAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef"));
            string uiAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "UI", "StarGrid.UI.asmdef"));
            StringAssert.Contains("\"noEngineReferences\": true", coreAsmdef);
            StringAssert.DoesNotContain("Unity.InputSystem", uiAsmdef);
        }
    }
}
