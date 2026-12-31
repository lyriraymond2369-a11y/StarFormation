using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
    /// T68 8 系列 160 份 Schema v2 Buff JSON 全量统一验收单测：
    /// 1) 全量加载 160 份 v2 Buff JSON 零报错、零诊断告警、零重复 ID、零裸 passiveStatBonus、零 U+25B6；
    /// 2) 8 系列每系精确 10 Star1 + 7 Star2 + 1 Star3Event + 2 FusionEx（合计 80 + 56 + 8 + 16 = 160）；
    /// 3) 常规池过滤后恰好 136 份（80 + 56），全部 24 份 3★（8 事件 + 16 融合）严禁混入常规池与商店随机模组池；
    /// 4) 全部 16 份 FusionEx 的 sourceBuffIds 均为本系列已加载的 2 个不同 2★ ID 且不含事件负面代价字段；
    /// 5) Core/UI 硬约束保持完好。
    /// </summary>
    [TestFixture]
    public sealed class T68AllEightSeriesBuffJsonTests
    {
        private static string BuffsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        [TearDown]
        public void TearDown()
        {
            BuffCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. 全量加载 160 份 v2 Buff：零报错、零告警、零重复 ID、零 passiveStatBonus、零 U+25B6
        // ==================================================================

        [Test]
        public void T68_01_All160BuffJsons_LoadCleanlyWithZeroWarningsNoDuplicatesNoPassiveBonusNoForbiddenChar()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Missing Buffs directory: {BuffsDirectory}");

            string[] files = Directory.GetFiles(BuffsDirectory, "*.json", SearchOption.AllDirectories);
            int expectedSeriesCount = BuffSeriesHelper.AllValidSeries.Count;
            int expectedBuffCount = expectedSeriesCount * 20;
            Assert.AreEqual(expectedBuffCount, files.Length, $"Expected exactly {expectedBuffCount} v2 Buff JSON files across all {expectedSeriesCount} series.");

            for (int i = 0; i < files.Length; i++)
            {
                string raw = File.ReadAllText(files[i]);
                Assert.IsFalse(raw.IndexOf('\u25B6') >= 0, $"Forbidden U+25B6 found in {files[i]}");
                StringAssert.DoesNotContain("passiveStatBonus", raw, $"Bare passiveStatBonus forbidden in {files[i]}");
            }

            IReadOnlyList<BuffDefinition> loadedStrict = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> strictWarnings,
                searchPattern: "*.json",
                recursive: true);

            Assert.AreEqual(0, strictWarnings.Count, string.Join("\n", strictWarnings));
            Assert.AreEqual(expectedBuffCount, loadedStrict.Count);

            IReadOnlyList<BuffDefinition> loadedGeneral = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> generalWarnings,
                searchPattern: "*.json",
                recursive: true);

            Assert.AreEqual(0, generalWarnings.Count, string.Join("\n", generalWarnings));
            Assert.AreEqual(expectedBuffCount, loadedGeneral.Count);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < loadedStrict.Count; i++)
            {
                BuffDefinition buff = loadedStrict[i];
                Assert.IsTrue(buff.IsSeriesBuff, buff.Id);
                Assert.AreEqual(2, buff.SchemaVersion, buff.Id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.Id));
                Assert.IsTrue(seenIds.Add(buff.Id), $"Duplicate buff id detected: {buff.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.DisplayName), $"Missing displayName on {buff.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(buff.Description), $"Missing description on {buff.Id}");
                Assert.AreNotEqual(BuffTier.None, buff.Tier, buff.Id);
                Assert.AreNotEqual(BuffSourceChannel.None, buff.SourceChannel, buff.Id);
                Assert.Greater(buff.TriggerEffects.Count, 0, $"Expected triggerEffects[] on {buff.Id}");

                for (int e = 0; e < buff.TriggerEffects.Count; e++)
                {
                    RelicEffectEntry fx = buff.TriggerEffects[e];
                    Assert.AreNotEqual(StarGrid.Core.Combat.CombatTriggerTiming.None, fx.Trigger, $"{buff.Id}.{fx.EffectId}");
                    Assert.AreNotEqual(StarGrid.Core.Combat.CombatTargetSelector.None, fx.TargetScope, $"{buff.Id}.{fx.EffectId}");
                    Assert.AreNotEqual(RelicEffectType.None, fx.EffectType, $"{buff.Id}.{fx.EffectId}");
                }
            }
        }

        // ==================================================================
        // 2. 8 系列分布校验：每系 10 Star1 + 7 Star2 + 1 Star3Event + 2 FusionEx
        // ==================================================================

        [Test]
        public void T68_02_AllEightSeries_MatchExactTierChannelPointsAndEventDrawbacks()
        {
            IReadOnlyList<BuffDefinition> allBuffs = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectory(
                BuffsDirectory,
                searchPattern: "*.json",
                recursive: true);

            Assert.AreEqual(180, allBuffs.Count);
            Assert.AreEqual(90, allBuffs.Count(b => b.Tier == BuffTier.Star1));
            Assert.AreEqual(63, allBuffs.Count(b => b.Tier == BuffTier.Star2));
            Assert.AreEqual(9, allBuffs.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(18, allBuffs.Count(b => b.Tier == BuffTier.FusionEx));

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(9, allSeries.Count);

            for (int s = 0; s < allSeries.Count; s++)
            {
                BuffSeries series = allSeries[s];
                List<BuffDefinition> seriesBuffs = allBuffs
                    .Where(b => b.SeriesPoints.Count == 1 && b.SeriesPoints[0].Series == series)
                    .ToList();

                Assert.AreEqual(20, seriesBuffs.Count, $"Series '{series}' must have exactly 20 pure-series Buffs.");

                List<BuffDefinition> star1 = seriesBuffs.Where(b => b.Tier == BuffTier.Star1).ToList();
                List<BuffDefinition> star2 = seriesBuffs.Where(b => b.Tier == BuffTier.Star2).ToList();
                List<BuffDefinition> star3Event = seriesBuffs.Where(b => b.Tier == BuffTier.Star3Event).ToList();
                List<BuffDefinition> fusionEx = seriesBuffs.Where(b => b.Tier == BuffTier.FusionEx).ToList();

                Assert.AreEqual(10, star1.Count, $"Series '{series}' Star1 count mismatch.");
                Assert.AreEqual(7, star2.Count, $"Series '{series}' Star2 count mismatch.");
                Assert.AreEqual(1, star3Event.Count, $"Series '{series}' Star3Event count mismatch.");
                Assert.AreEqual(2, fusionEx.Count, $"Series '{series}' FusionEx count mismatch.");

                if (series == BuffSeries.Void)
                {
                    // 虚无系列为事件/融合专属：全部条目均不得进入常规随机池，1★/2★ 亦通过 Event 通道发放
                    foreach (BuffDefinition b in star1.Concat(star2))
                    {
                        Assert.AreEqual(BuffSourceChannel.Event, b.SourceChannel, b.Id);
                        Assert.IsFalse(b.AllowInStandardPool, b.Id);
                        Assert.AreEqual(1, b.TotalSeriesPoints, b.Id);
                        Assert.AreEqual(1, b.SeriesPoints[0].Points, b.Id);
                    }
                }
                else
                {
                    foreach (BuffDefinition b in star1.Concat(star2))
                    {
                        Assert.AreEqual(BuffSourceChannel.StandardPool, b.SourceChannel, b.Id);
                        Assert.IsTrue(b.AllowInStandardPool, b.Id);
                        Assert.AreEqual(1, b.TotalSeriesPoints, b.Id);
                        Assert.AreEqual(1, b.SeriesPoints[0].Points, b.Id);
                    }
                }

                foreach (BuffDefinition b in star3Event)
                {
                    Assert.AreEqual(BuffSourceChannel.Event, b.SourceChannel, b.Id);
                    Assert.IsFalse(b.AllowInStandardPool, b.Id);
                    Assert.AreEqual(RarityTier.ThreeStar, b.Rarity, b.Id);
                    Assert.AreEqual(2, b.TotalSeriesPoints, b.Id);
                    Assert.AreEqual(2, b.SeriesPoints[0].Points, b.Id);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(b.DrawbackDescription), $"Star3Event '{b.Id}' missing drawbackDescription.");
                    Assert.Greater(b.CostEffects.Count, 0, $"Star3Event '{b.Id}' missing costEffects[].");
                }

                foreach (BuffDefinition b in fusionEx)
                {
                    Assert.AreEqual(BuffSourceChannel.ShopFusion, b.SourceChannel, b.Id);
                    Assert.IsFalse(b.AllowInStandardPool, b.Id);
                    Assert.AreEqual(RarityTier.ThreeStar, b.Rarity, b.Id);
                    Assert.AreEqual(2, b.TotalSeriesPoints, b.Id);
                    Assert.AreEqual(2, b.SeriesPoints[0].Points, b.Id);
                    Assert.IsTrue(string.IsNullOrEmpty(b.DrawbackDescription), $"FusionEx '{b.Id}' must not carry drawbackDescription.");
                    Assert.AreEqual(0, b.CostEffects.Count, $"FusionEx '{b.Id}' must not carry costEffects[].");
                }
            }

            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(allBuffs);
            for (int s = 0; s < allSeries.Count; s++)
            {
                BuffSeries series = allSeries[s];
                Assert.AreEqual(23, totals[series], $"Series '{series}' total resonance points must be 10*1 + 7*1 + 1*2 + 2*2 = 23.");
            }
        }

        // ==================================================================
        // 3. 全部 16 份 FusionEx 配方校验：2 个不同且存在于本系列 2★ 池的 ID
        // ==================================================================

        [Test]
        public void T68_03_All16FusionExBuffs_ReferenceTwoDistinctSameSeriesStar2Sources()
        {
            IReadOnlyList<BuffDefinition> allBuffs = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectory(
                BuffsDirectory,
                searchPattern: "*.json",
                recursive: true);

            var star2IdsBySeries = new Dictionary<BuffSeries, HashSet<string>>();
            foreach (BuffSeries series in BuffSeriesHelper.AllValidSeries)
            {
                star2IdsBySeries[series] = new HashSet<string>(
                    allBuffs
                        .Where(b => b.Tier == BuffTier.Star2 && b.SeriesPoints.Count == 1 && b.SeriesPoints[0].Series == series)
                        .Select(b => b.Id),
                    StringComparer.Ordinal);
                Assert.AreEqual(7, star2IdsBySeries[series].Count, $"Expected 7 Star2 IDs for {series}.");
            }

            List<BuffDefinition> fusionExList = allBuffs.Where(b => b.Tier == BuffTier.FusionEx).ToList();
            Assert.AreEqual(BuffSeriesHelper.AllValidSeries.Count * 2, fusionExList.Count);

            for (int i = 0; i < fusionExList.Count; i++)
            {
                BuffDefinition fusion = fusionExList[i];
                Assert.AreEqual(1, fusion.SeriesPoints.Count, fusion.Id);
                BuffSeries series = fusion.SeriesPoints[0].Series;
                HashSet<string> validStar2Ids = star2IdsBySeries[series];

                Assert.AreEqual(2, fusion.SourceBuffIds.Count, $"FusionEx '{fusion.Id}' must declare exactly 2 sourceBuffIds.");
                var distinctSources = new HashSet<string>(fusion.SourceBuffIds, StringComparer.Ordinal);
                Assert.AreEqual(2, distinctSources.Count, $"FusionEx '{fusion.Id}' sourceBuffIds must be distinct.");

                foreach (string srcId in fusion.SourceBuffIds)
                {
                    Assert.AreNotEqual(fusion.Id, srcId, $"FusionEx '{fusion.Id}' cannot reference itself.");
                    Assert.IsTrue(
                        validStar2Ids.Contains(srcId),
                        $"FusionEx '{fusion.Id}' ({series}) sourceBuffId '{srcId}' does not exist in {series} Star2 pool.");
                }
            }
        }

        // ==================================================================
        // 4. 常规池精确 136 份与 24 份 3★ 严格隔离（Catalog / BuffSystem / Reward / Shop）
        // ==================================================================

        [Test]
        public void T68_04_StandardPoolContainsExactly136Buffs_AndIsolatesAll24ThreeStarBuffs()
        {
            Assert.IsTrue(
                UnityJsonBuffCatalogProvider.TryInstallFromResources(out IReadOnlyList<BuffDefinition> installed, out string error),
                $"Failed to install Buffs from Resources: {error}");
            Assert.AreEqual(string.Empty, error);
            int seriesCount = BuffSeriesHelper.AllValidSeries.Count;
            int expectedBuffCount = seriesCount * 20;
            int nonVoidSeriesCount = BuffSeriesHelper.AllValidSeries.Count(s => s != BuffSeries.Void);
            int expectedStandardCount = nonVoidSeriesCount * 17;
            Assert.AreEqual(180, installed.Count);

            IReadOnlyList<BuffDefinition> sessionPool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.AreEqual(180, sessionPool.Count, "Series buff pool must not append legacy v1 keyword shim buffs.");

            IReadOnlyList<BuffDefinition> filtered = BuffCatalog.FilterStandardPool(installed);
            IReadOnlyList<BuffDefinition> standardPool = BuffCatalog.CreateStandardPool();
            Assert.AreEqual(136, expectedStandardCount);
            Assert.AreEqual(expectedStandardCount, filtered.Count);
            Assert.AreEqual(expectedStandardCount, standardPool.Count);
            Assert.AreEqual(nonVoidSeriesCount * 10, standardPool.Count(b => b.Tier == BuffTier.Star1));
            Assert.AreEqual(nonVoidSeriesCount * 7, standardPool.Count(b => b.Tier == BuffTier.Star2));
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.FusionEx));
            Assert.IsFalse(standardPool.Any(b => BuffSystem.ContainsSeries(b, BuffSeries.Void)));

            List<BuffDefinition> nonStandardBuffs = installed.Where(b => !BuffCatalog.IsEligibleForStandardPool(b)).ToList();
            int expectedNonStandardCount = expectedBuffCount - expectedStandardCount;
            Assert.AreEqual(expectedNonStandardCount, nonStandardBuffs.Count);
            var forbiddenNonStandardIds = new HashSet<string>(nonStandardBuffs.Select(b => b.Id), StringComparer.Ordinal);
            Assert.AreEqual(expectedNonStandardCount, forbiddenNonStandardIds.Count);

            foreach (BuffDefinition b in standardPool)
            {
                Assert.IsTrue(b.AllowInStandardPool, b.Id);
                Assert.IsFalse(forbiddenNonStandardIds.Contains(b.Id), $"Non-standard buff '{b.Id}' leaked into standard pool.");
            }

            // BuffSystem 常规池抽卡上限严格为 136
            var buffSystem = new BuffSystem(sessionPool, new SeededRandomSource(6804));
            Assert.AreEqual(expectedStandardCount, buffSystem.GetStandardPool().Count);

            IReadOnlyList<BuffDefinition> allRolled = buffSystem.RollChoices(200);
            Assert.AreEqual(expectedStandardCount, allRolled.Count, $"RollChoices must cap at {expectedStandardCount} standard pool buffs.");
            for (int i = 0; i < allRolled.Count; i++)
            {
                Assert.IsTrue(allRolled[i].AllowInStandardPool, allRolled[i].Id);
                Assert.IsFalse(forbiddenNonStandardIds.Contains(allRolled[i].Id), $"RollChoices leaked non-standard buff '{allRolled[i].Id}'.");
            }

            // RewardPoolResolver 各节点类型严禁抽出 24 份 3★
            var resolver = new RewardPoolResolver(RelicCatalog.Default);
            MapNodeType[] nodeTypes = { MapNodeType.Battle, MapNodeType.Elite, MapNodeType.Boss, MapNodeType.Reward };
            for (int n = 0; n < nodeTypes.Length; n++)
            {
                for (int trial = 0; trial < 25; trial++)
                {
                    var rng = new SeededRandomSource(68000 + (n * 100) + trial);
                    NodeRewardBundle bundle = resolver.ResolveRewardsWithAntiRepeatAndPity(nodeTypes[n], buffSystem, rng);
                    Assert.AreEqual(3, bundle.BuffChoices.Count);
                    for (int c = 0; c < bundle.BuffChoices.Count; c++)
                    {
                        BuffDefinition picked = bundle.BuffChoices[c];
                        Assert.IsTrue(picked.AllowInStandardPool, $"Node {nodeTypes[n]} leaked '{picked.Id}'.");
                        Assert.IsFalse(forbiddenNonStandardIds.Contains(picked.Id), $"Node {nodeTypes[n]} leaked non-standard buff '{picked.Id}'.");
                    }
                }
            }

            // 商店随机模组商品（targetId == null）严禁抽出非标准池条目且恰好在常规池耗尽后停止
            var shopRoom = new RoomDefinition(
                roomId: "ROOM_SHP_T68_ALL160_ISOLATION",
                displayName: "测试全池随机模组商店",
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
                        new ShopItemOfferDefinition("OFFER_RAND_BUFF_ALL", "随机战术模组", "Buff", 10, 200, null, "随机获得 1 枚常规模组")
                    }));

            var shopController = new ShopRoomController(shopRoom);
            int currency = 5000;
            var shopRng = new SeededRandomSource(6899);
            int boughtCount = 0;
            for (int i = 0; i < expectedStandardCount + 5; i++)
            {
                ShopPurchaseResult res = shopController.TryPurchase(
                    "OFFER_RAND_BUFF_ALL",
                    ref currency,
                    buffSystem: buffSystem,
                    random: shopRng);

                if (!res.Success)
                {
                    break;
                }

                boughtCount++;
                Assert.IsFalse(
                    forbiddenNonStandardIds.Contains(res.GrantedTargetId),
                    $"Shop random buff purchase leaked non-standard buff '{res.GrantedTargetId}'.");
            }

            Assert.AreEqual(expectedStandardCount, boughtCount, $"Shop random buff pool must exhaust at exactly {expectedStandardCount} standard buffs.");

            // 全部非标准池条目（全部 3★ 与虚无系列）仍可通过定向发放通道发放
            for (int i = 0; i < nonStandardBuffs.Count; i++)
            {
                BuffDefinition expected = nonStandardBuffs[i];
                Assert.IsTrue(
                    buffSystem.TryGrantBuffDirect(expected.Id, out BuffDefinition granted),
                    $"Expected TryGrantBuffDirect to succeed for non-standard buff '{expected.Id}'.");
                Assert.IsNotNull(granted);
                Assert.AreEqual(expected.Id, granted.Id);
                Assert.AreEqual(1, buffSystem.GetStackCount(expected.Id));
            }
        }

        // ==================================================================
        // 5. 硬约束校验（Core 无引擎依赖 / UI 无 InputSystem）
        // ==================================================================

        [Test]
        public void T68_05_HardConstraints_CorePureAndUiWithoutInputSystem()
        {
            string coreAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef"));
            string uiAsmdef = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "UI", "StarGrid.UI.asmdef"));
            StringAssert.Contains("\"noEngineReferences\": true", coreAsmdef);
            StringAssert.DoesNotContain("Unity.InputSystem", uiAsmdef);

            string coreDir = Path.Combine(Application.dataPath, "Scripts", "Core");
            string charBaseDir = Path.Combine(Application.dataPath, "Scripts", "CharacterBase");
            var unityUsingRegex = new Regex(@"^\s*using\s+Unity(Engine|Editor)\b", RegexOptions.Multiline);

            foreach (string dir in new[] { coreDir, charBaseDir })
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                string[] csFiles = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories);
                for (int i = 0; i < csFiles.Length; i++)
                {
                    string src = File.ReadAllText(csFiles[i]);
                    Assert.IsFalse(
                        unityUsingRegex.IsMatch(src),
                        $"Forbidden Unity using directive found in pure Core script: {csFiles[i]}");
                }
            }
        }
    }
}
