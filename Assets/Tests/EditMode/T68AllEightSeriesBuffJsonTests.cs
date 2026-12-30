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
            Assert.AreEqual(160, files.Length, "Expected exactly 160 v2 Buff JSON files across all 8 series.");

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
            Assert.AreEqual(160, loadedStrict.Count);

            IReadOnlyList<BuffDefinition> loadedGeneral = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> generalWarnings,
                searchPattern: "*.json",
                recursive: true);

            Assert.AreEqual(0, generalWarnings.Count, string.Join("\n", generalWarnings));
            Assert.AreEqual(160, loadedGeneral.Count);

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

            Assert.AreEqual(160, allBuffs.Count);
            Assert.AreEqual(80, allBuffs.Count(b => b.Tier == BuffTier.Star1));
            Assert.AreEqual(56, allBuffs.Count(b => b.Tier == BuffTier.Star2));
            Assert.AreEqual(8, allBuffs.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(16, allBuffs.Count(b => b.Tier == BuffTier.FusionEx));

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(8, allSeries.Count);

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

                foreach (BuffDefinition b in star1.Concat(star2))
                {
                    Assert.AreEqual(BuffSourceChannel.StandardPool, b.SourceChannel, b.Id);
                    Assert.IsTrue(b.AllowInStandardPool, b.Id);
                    Assert.AreEqual(1, b.TotalSeriesPoints, b.Id);
                    Assert.AreEqual(1, b.SeriesPoints[0].Points, b.Id);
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
            Assert.AreEqual(16, fusionExList.Count);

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
            Assert.AreEqual(160, installed.Count);

            IReadOnlyList<BuffDefinition> sessionPool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.AreEqual(160, sessionPool.Count, "Series buff pool must not append legacy v1 keyword shim buffs.");

            IReadOnlyList<BuffDefinition> filtered = BuffCatalog.FilterStandardPool(installed);
            IReadOnlyList<BuffDefinition> standardPool = BuffCatalog.CreateStandardPool();
            Assert.AreEqual(136, filtered.Count);
            Assert.AreEqual(136, standardPool.Count);
            Assert.AreEqual(80, standardPool.Count(b => b.Tier == BuffTier.Star1));
            Assert.AreEqual(56, standardPool.Count(b => b.Tier == BuffTier.Star2));
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.Star3Event));
            Assert.AreEqual(0, standardPool.Count(b => b.Tier == BuffTier.FusionEx));

            List<BuffDefinition> nonStandardThreeStar = installed.Where(b => !b.AllowInStandardPool).ToList();
            Assert.AreEqual(24, nonStandardThreeStar.Count);
            var forbiddenThreeStarIds = new HashSet<string>(nonStandardThreeStar.Select(b => b.Id), StringComparer.Ordinal);
            Assert.AreEqual(24, forbiddenThreeStarIds.Count);

            foreach (BuffDefinition b in standardPool)
            {
                Assert.IsTrue(b.AllowInStandardPool, b.Id);
                Assert.IsFalse(forbiddenThreeStarIds.Contains(b.Id), $"3★ buff '{b.Id}' leaked into standard pool.");
            }

            // BuffSystem 常规池抽卡上限严格为 136
            var buffSystem = new BuffSystem(sessionPool, new SeededRandomSource(6804));
            Assert.AreEqual(136, buffSystem.GetStandardPool().Count);

            IReadOnlyList<BuffDefinition> allRolled = buffSystem.RollChoices(200);
            Assert.AreEqual(136, allRolled.Count, "RollChoices must cap at 136 standard pool buffs.");
            for (int i = 0; i < allRolled.Count; i++)
            {
                Assert.IsTrue(allRolled[i].AllowInStandardPool, allRolled[i].Id);
                Assert.IsFalse(forbiddenThreeStarIds.Contains(allRolled[i].Id), $"RollChoices leaked 3★ buff '{allRolled[i].Id}'.");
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
                        Assert.IsFalse(forbiddenThreeStarIds.Contains(picked.Id), $"Node {nodeTypes[n]} leaked 3★ '{picked.Id}'.");
                    }
                }
            }

            // 商店随机模组商品（targetId == null）严禁抽出 24 份 3★ 且恰好在 136 次后耗尽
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
            for (int i = 0; i < 160; i++)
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
                    forbiddenThreeStarIds.Contains(res.GrantedTargetId),
                    $"Shop random buff purchase leaked 3★ buff '{res.GrantedTargetId}'.");
            }

            Assert.AreEqual(136, boughtCount, "Shop random buff pool must exhaust at exactly 136 standard buffs.");

            // 全部 24 份 3★ 仍可通过定向发放通道发放
            for (int i = 0; i < nonStandardThreeStar.Count; i++)
            {
                BuffDefinition expected = nonStandardThreeStar[i];
                Assert.IsTrue(
                    buffSystem.TryGrantBuffDirect(expected.Id, out BuffDefinition granted),
                    $"Expected TryGrantBuffDirect to succeed for 3★ buff '{expected.Id}'.");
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
