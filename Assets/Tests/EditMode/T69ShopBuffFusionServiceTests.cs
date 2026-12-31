using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarGrid.Core.Buff;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T69 商店付费 Buff 融合 Core 服务（<see cref="ShopBuffFusionService"/>）EditMode 单测：
    /// 1) 扫描 160 份真实 Buff JSON 精确识别全部 16 份 FusionEx + ShopFusion 配方；
    /// 2) 依据已持有前置 2★ 精确返回可融合配方并过滤已持有 EX；
    /// 3) 递增定价曲线（默认 120 起，每次 +60）与自定义曲线/越界参数校验；
    /// 4) 成功融合：扣减星尘、移除 2 张前置 2★、加入 FusionEx、递增本局融合次数，且共鸣总点数不降反稳（仍为 2）；
    /// 5) 缺前置拦截、星尘不足拦截、重复融合拦截、非法配方/入参安全返回（不抛未捕获异常）及点数不一致拦截；
    /// 6) 全部 16 份真实 FusionEx 配方逐一全覆盖融合验证 + Core 纯净度与零 U+25B6 硬约束检查。
    /// </summary>
    [TestFixture]
    public sealed class T69ShopBuffFusionServiceTests
    {
        private static string BuffsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        private static IReadOnlyList<BuffDefinition> LoadAll160Buffs()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Missing Buffs directory: {BuffsDirectory}");
            IReadOnlyList<BuffDefinition> loaded = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectory(
                BuffsDirectory,
                searchPattern: "*.json",
                recursive: true);
            int expectedCount = BuffSeriesHelper.AllValidSeries.Count * 20;
            Assert.AreEqual(expectedCount, loaded.Count, $"Expected all {expectedCount} v2 series buffs to load cleanly.");
            return loaded;
        }

        private static Dictionary<string, BuffDefinition> IndexById(IReadOnlyList<BuffDefinition> buffs)
        {
            var dict = new Dictionary<string, BuffDefinition>(buffs.Count, StringComparer.Ordinal);
            for (int i = 0; i < buffs.Count; i++)
            {
                dict[buffs[i].BuffId] = buffs[i];
            }

            return dict;
        }

        // ==================================================================
        // 1. 16 份 FusionEx 配方识别
        // ==================================================================

        [Test]
        public void T69_01_GetAllFusionRecipes_IdentifiesAll16FusionExRecipesAcross8Series()
        {
            IReadOnlyList<BuffDefinition> allBuffs = LoadAll160Buffs();
            var service = new ShopBuffFusionService();

            IReadOnlyList<BuffDefinition> recipes = service.GetAllFusionRecipes(allBuffs);
            int expectedRecipeCount = BuffSeriesHelper.AllValidSeries.Count * 2;
            Assert.AreEqual(expectedRecipeCount, recipes.Count, $"Expected exactly {expectedRecipeCount} FusionEx + ShopFusion recipes.");

            var perSeriesCount = new Dictionary<BuffSeries, int>();
            for (int i = 0; i < recipes.Count; i++)
            {
                BuffDefinition recipe = recipes[i];
                Assert.AreEqual(BuffTier.FusionEx, recipe.Tier, recipe.BuffId);
                Assert.AreEqual(BuffSourceChannel.ShopFusion, recipe.SourceChannel, recipe.BuffId);
                Assert.IsFalse(recipe.AllowInStandardPool, recipe.BuffId);
                Assert.AreEqual(2, recipe.SourceBuffIds.Count, recipe.BuffId);
                Assert.AreEqual(2, recipe.TotalSeriesPoints, recipe.BuffId);

                BuffSeries series = recipe.SeriesPoints[0].Series;
                perSeriesCount[series] = perSeriesCount.TryGetValue(series, out int c) ? c + 1 : 1;
            }

            Assert.AreEqual(BuffSeriesHelper.AllValidSeries.Count, perSeriesCount.Count, "All valid series must each provide FusionEx recipes.");
            foreach (BuffSeries series in BuffSeriesHelper.AllValidSeries)
            {
                Assert.AreEqual(2, perSeriesCount[series], $"Series '{series}' must have exactly 2 FusionEx recipes.");
            }

            // 混合 null、旧版 v1、重复配方时应自动过滤与去重
            var noisyPool = new List<BuffDefinition>
            {
                null,
                new BuffDefinition("legacy_v1_atk", "旧攻击", BuffEffectType.GlobalAttackFlat, 5),
                recipes[0],
                recipes[0]
            };
            noisyPool.AddRange(allBuffs);

            IReadOnlyList<BuffDefinition> deduped = service.GetAllFusionRecipes(noisyPool);
            Assert.AreEqual(expectedRecipeCount, deduped.Count);
            Assert.AreEqual(0, service.GetAllFusionRecipes(null).Count);
        }

        // ==================================================================
        // 2. GetAvailableFusionRecipes 集齐两张前置 2★ 筛选与已持有剔除
        // ==================================================================

        [Test]
        public void T69_02_GetAvailableFusionRecipes_MatchesOnlyRecipesWithAllPrerequisitesOwnedAndNotAlreadyOwned()
        {
            IReadOnlyList<BuffDefinition> allBuffs = LoadAll160Buffs();
            Dictionary<string, BuffDefinition> byId = IndexById(allBuffs);
            var service = new ShopBuffFusionService();

            // 空列表或仅持有 1 张前置 2★ -> 无可融合配方
            Assert.AreEqual(0, service.GetAvailableFusionRecipes((IEnumerable<string>)null, allBuffs).Count);
            Assert.AreEqual(0, service.GetAvailableFusionRecipes(Array.Empty<string>(), allBuffs).Count);
            Assert.AreEqual(0, service.GetAvailableFusionRecipes(new[] { "collapse_2_01" }, allBuffs).Count);
            Assert.AreEqual(0, service.GetAvailableFusionRecipes(new[] { "collapse_2_01", "starfall_2_01" }, allBuffs).Count);

            // 集齐 collapse_3_02 所需两张前置 2★（含前后空白容错）
            IReadOnlyList<BuffDefinition> oneAvailable = service.GetAvailableFusionRecipes(
                new[] { " collapse_2_01 ", "collapse_2_02", null, "   " },
                allBuffs);
            Assert.AreEqual(1, oneAvailable.Count);
            Assert.AreEqual("collapse_3_02", oneAvailable[0].BuffId);

            // BuffDefinition 重载应返回完全一致结果，并支持同时集齐多组配方
            var activeBuffDefs = new[]
            {
                byId["collapse_2_01"],
                byId["collapse_2_02"],
                byId["starfall_2_01"],
                byId["starfall_2_04"]
            };
            IReadOnlyList<BuffDefinition> twoAvailable = service.GetAvailableFusionRecipes(activeBuffDefs, allBuffs);
            Assert.AreEqual(2, twoAvailable.Count);
            CollectionAssert.AreEquivalent(
                new[] { "collapse_3_02", "starfall_3_02" },
                twoAvailable.Select(b => b.BuffId).ToArray());

            // 若玩家已持有目标 FusionEx，则该配方不再作为可融合配方返回
            IReadOnlyList<BuffDefinition> afterAlreadyOwned = service.GetAvailableFusionRecipes(
                new[] { "collapse_2_01", "collapse_2_02", "collapse_3_02", "starfall_2_01", "starfall_2_04" },
                allBuffs);
            Assert.AreEqual(1, afterAlreadyOwned.Count);
            Assert.AreEqual("starfall_3_02", afterAlreadyOwned[0].BuffId);
        }

        // ==================================================================
        // 3. 递增定价曲线计算
        // ==================================================================

        [Test]
        public void T69_03_CalculateFusionCost_FollowsEscalatingCurveAndValidatesArguments()
        {
            Assert.AreEqual(120, ShopBuffFusionService.DefaultBaseFusionCost);
            Assert.AreEqual(60, ShopBuffFusionService.DefaultFusionCostIncrement);

            var defaultService = new ShopBuffFusionService();
            Assert.AreEqual(120, defaultService.BaseFusionCost);
            Assert.AreEqual(60, defaultService.FusionCostIncrement);
            Assert.AreEqual(0, defaultService.CompletedFusionsCount);
            Assert.AreEqual(120, defaultService.CurrentFusionCost);

            Assert.AreEqual(120, defaultService.CalculateFusionCost(0));
            Assert.AreEqual(180, defaultService.CalculateFusionCost(1));
            Assert.AreEqual(240, defaultService.CalculateFusionCost(2));
            Assert.AreEqual(300, defaultService.CalculateFusionCost(3));
            Assert.AreEqual(420, defaultService.CalculateFusionCost(5));

            var customService = new ShopBuffFusionService(
                baseFusionCost: 150,
                fusionCostIncrement: 45,
                initialCompletedFusionsCount: 2);
            Assert.AreEqual(2, customService.CompletedFusionsCount);
            Assert.AreEqual(240, customService.CurrentFusionCost);
            Assert.AreEqual(150, customService.CalculateFusionCost(0));
            Assert.AreEqual(195, customService.CalculateFusionCost(1));
            Assert.AreEqual(240, customService.CalculateFusionCost(2));

            customService.ResetCompletedFusionsCount();
            Assert.AreEqual(0, customService.CompletedFusionsCount);
            Assert.AreEqual(150, customService.CurrentFusionCost);

            Assert.Throws<ArgumentOutOfRangeException>(() => defaultService.CalculateFusionCost(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShopBuffFusionService(baseFusionCost: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShopBuffFusionService(fusionCostIncrement: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShopBuffFusionService(initialCompletedFusionsCount: -1));
        }

        // ==================================================================
        // 4. 成功融合：旧 2★ 移除 + FusionEx 入池 + 共鸣总点数稳固（1+1=2）+ 费用递增
        // ==================================================================

        [Test]
        public void T69_04_TryFuse_Success_RemovesStar2AddsFusionExPreservesResonanceAndEscalatesPrice()
        {
            IReadOnlyList<BuffDefinition> allBuffs = LoadAll160Buffs();
            Dictionary<string, BuffDefinition> byId = IndexById(allBuffs);
            var service = new ShopBuffFusionService();

            // 场景 A：仅持有两张 2★ 前置（总点数 = 2），融合后仍精确为 2（不降反稳）
            var purePairActive = new List<BuffDefinition>
            {
                byId["collapse_2_01"],
                byId["collapse_2_02"]
            };

            IReadOnlyDictionary<BuffSeries, int> beforePure = BuffResonanceCalculator.CalculateSeriesPoints(purePairActive);
            Assert.AreEqual(2, beforePure[BuffSeries.Collapse]);

            int currency = 400;
            ShopBuffFusionResult firstResult = service.TryFuse("collapse_3_02", ref currency, purePairActive, allBuffs);

            Assert.IsTrue(firstResult.Success, firstResult.Message);
            Assert.AreEqual(ShopBuffFusionFailureKind.None, firstResult.FailureKind);
            Assert.IsNotNull(firstResult.TargetRecipe);
            Assert.AreEqual("collapse_3_02", firstResult.TargetRecipe.BuffId);
            Assert.AreEqual(120, firstResult.RequiredCost);
            Assert.AreEqual(120, firstResult.CurrencySpent);
            Assert.AreEqual(280, currency);
            Assert.AreEqual(280, firstResult.RemainingCurrency);
            Assert.AreEqual(1, firstResult.CompletedFusionsCount);
            Assert.AreEqual(1, service.CompletedFusionsCount);
            Assert.AreEqual(180, firstResult.NextFusionCost);
            Assert.AreEqual(180, service.CurrentFusionCost);
            Assert.AreEqual(2, firstResult.ConsumedSourceBuffs.Count);
            CollectionAssert.AreEquivalent(
                new[] { "collapse_2_01", "collapse_2_02" },
                firstResult.ConsumedSourceBuffs.Select(b => b.BuffId).ToArray());
            Assert.AreEqual(1, firstResult.InheritedSeriesPoints.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 2), firstResult.InheritedSeriesPoints[0]);

            // 两张旧 2★ 已移除，FusionEx 已入池
            Assert.AreEqual(1, purePairActive.Count);
            Assert.IsFalse(purePairActive.Any(b => b.BuffId == "collapse_2_01"));
            Assert.IsFalse(purePairActive.Any(b => b.BuffId == "collapse_2_02"));
            Assert.IsTrue(purePairActive.Any(b => b.BuffId == "collapse_3_02"));

            IReadOnlyDictionary<BuffSeries, int> afterPure = BuffResonanceCalculator.CalculateSeriesPoints(purePairActive);
            Assert.AreEqual(2, afterPure[BuffSeries.Collapse], "Resonance points must stay lossless at 2 after fusing 1+1.");

            // 场景 B：同局第二次融合（混合其他无关 Buff，且价格应自动递增至 180）
            purePairActive.Add(byId["starfall_1_01"]);
            purePairActive.Add(byId["starfall_2_01"]);
            purePairActive.Add(byId["starfall_2_04"]);

            IReadOnlyDictionary<BuffSeries, int> beforeSecond = BuffResonanceCalculator.CalculateSeriesPoints(purePairActive);
            Assert.AreEqual(2, beforeSecond[BuffSeries.Collapse]);
            Assert.AreEqual(3, beforeSecond[BuffSeries.Starfall]);

            ShopBuffFusionResult secondResult = service.TryFuse(byId["starfall_3_02"], ref currency, purePairActive, allBuffs);

            Assert.IsTrue(secondResult.Success, secondResult.Message);
            Assert.AreEqual(180, secondResult.RequiredCost);
            Assert.AreEqual(180, secondResult.CurrencySpent);
            Assert.AreEqual(100, currency);
            Assert.AreEqual(100, secondResult.RemainingCurrency);
            Assert.AreEqual(2, secondResult.CompletedFusionsCount);
            Assert.AreEqual(240, secondResult.NextFusionCost);
            Assert.AreEqual(240, service.CurrentFusionCost);

            // 无关 Buff 保留，旧 starfall 2★ 移除，starfall_3_02 入池
            Assert.AreEqual(3, purePairActive.Count);
            CollectionAssert.AreEquivalent(
                new[] { "collapse_3_02", "starfall_1_01", "starfall_3_02" },
                purePairActive.Select(b => b.BuffId).ToArray());

            IReadOnlyDictionary<BuffSeries, int> afterSecond = BuffResonanceCalculator.CalculateSeriesPoints(purePairActive);
            Assert.AreEqual(2, afterSecond[BuffSeries.Collapse]);
            Assert.AreEqual(3, afterSecond[BuffSeries.Starfall]);
        }

        // ==================================================================
        // 5. 缺前置 / 星尘不足 / 重复融合 / 非法入参拦截（零未捕获异常）
        // ==================================================================

        [Test]
        public void T69_05_TryFuse_BlocksMissingPrerequisitesInsufficientCurrencyDuplicateFusionAndInvalidArgs()
        {
            IReadOnlyList<BuffDefinition> allBuffs = LoadAll160Buffs();
            Dictionary<string, BuffDefinition> byId = IndexById(allBuffs);
            var service = new ShopBuffFusionService();

            // 5.1 缺前置拦截（仅持有 1 张 2★）
            var missingPrereqBuffs = new List<BuffDefinition> { byId["collapse_2_01"] };
            int currency = 500;
            ShopBuffFusionResult missingRes = service.TryFuse("collapse_3_02", ref currency, missingPrereqBuffs, allBuffs);

            Assert.IsFalse(missingRes.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.MissingPrerequisites, missingRes.FailureKind);
            CollectionAssert.AreEqual(new[] { "collapse_2_02" }, missingRes.MissingSourceBuffIds);
            Assert.AreEqual(0, missingRes.CurrencySpent);
            Assert.AreEqual(500, currency);
            Assert.AreEqual(1, missingPrereqBuffs.Count);
            Assert.AreEqual(0, service.CompletedFusionsCount);

            // 5.2 星尘不足拦截（集齐 2 张 2★ 但星尘 119 < 120）
            var lowCurrencyBuffs = new List<BuffDefinition> { byId["collapse_2_01"], byId["collapse_2_02"] };
            int lowCurrency = 119;
            ShopBuffFusionResult poorRes = service.TryFuse("collapse_3_02", ref lowCurrency, lowCurrencyBuffs, allBuffs);

            Assert.IsFalse(poorRes.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.InsufficientCurrency, poorRes.FailureKind);
            Assert.AreEqual(120, poorRes.RequiredCost);
            Assert.AreEqual(0, poorRes.CurrencySpent);
            Assert.AreEqual(119, lowCurrency);
            Assert.AreEqual(2, lowCurrencyBuffs.Count);
            Assert.AreEqual(0, service.CompletedFusionsCount);

            // 5.3 重复融合拦截（已融合后再次尝试 & 同时持有前置和目标 EX 时均拦截）
            int richCurrency = 600;
            ShopBuffFusionResult okRes = service.TryFuse("collapse_3_02", ref richCurrency, lowCurrencyBuffs, allBuffs);
            Assert.IsTrue(okRes.Success);
            Assert.AreEqual(480, richCurrency);
            Assert.AreEqual(1, service.CompletedFusionsCount);

            ShopBuffFusionResult dupAfterFuse = service.TryFuse("collapse_3_02", ref richCurrency, lowCurrencyBuffs, allBuffs);
            Assert.IsFalse(dupAfterFuse.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.AlreadyOwned, dupAfterFuse.FailureKind);
            Assert.AreEqual(0, dupAfterFuse.CurrencySpent);
            Assert.AreEqual(480, richCurrency);
            Assert.AreEqual(1, service.CompletedFusionsCount);

            var dupWithSources = new List<BuffDefinition>
            {
                byId["collapse_2_01"],
                byId["collapse_2_02"],
                byId["collapse_3_02"]
            };
            ShopBuffFusionResult dupEvenWithSources = service.TryFuse("collapse_3_02", ref richCurrency, dupWithSources, allBuffs);
            Assert.IsFalse(dupEvenWithSources.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.AlreadyOwned, dupEvenWithSources.FailureKind);
            Assert.AreEqual(480, richCurrency);
            Assert.AreEqual(3, dupWithSources.Count);

            // 5.4 未找到配方 & 非 FusionEx 配方（如 Star2 或 Star3Event）拦截
            ShopBuffFusionResult notFound = service.TryFuse("nonexistent_ex_99", ref richCurrency, lowCurrencyBuffs, allBuffs);
            Assert.IsFalse(notFound.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.RecipeNotFound, notFound.FailureKind);

            ShopBuffFusionResult eventStar3 = service.TryFuse("collapse_3_01", ref richCurrency, lowCurrencyBuffs, allBuffs);
            Assert.IsFalse(eventStar3.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.InvalidRecipe, eventStar3.FailureKind);

            // 5.5 空参/只读列表不抛未捕获异常
            Assert.DoesNotThrow(() =>
            {
                int c = 300;
                ShopBuffFusionResult r1 = service.TryFuse("", ref c, lowCurrencyBuffs, allBuffs);
                ShopBuffFusionResult r2 = service.TryFuse("collapse_3_02", ref c, null, allBuffs);
                ShopBuffFusionResult r3 = service.TryFuse("collapse_3_02", ref c, Array.AsReadOnly(lowCurrencyBuffs.ToArray()), allBuffs);
                ShopBuffFusionResult r4 = service.TryFuse("collapse_3_02", ref c, lowCurrencyBuffs, null);
                ShopBuffFusionResult r5 = service.TryFuse((BuffDefinition)null, ref c, lowCurrencyBuffs, allBuffs);

                Assert.IsFalse(r1.Success);
                Assert.AreEqual(ShopBuffFusionFailureKind.InvalidArguments, r1.FailureKind);
                Assert.IsFalse(r2.Success);
                Assert.AreEqual(ShopBuffFusionFailureKind.InvalidArguments, r2.FailureKind);
                Assert.IsFalse(r3.Success);
                Assert.AreEqual(ShopBuffFusionFailureKind.InvalidArguments, r3.FailureKind);
                Assert.IsFalse(r4.Success);
                Assert.AreEqual(ShopBuffFusionFailureKind.InvalidArguments, r4.FailureKind);
                Assert.IsFalse(r5.Success);
                Assert.AreEqual(ShopBuffFusionFailureKind.RecipeNotFound, r5.FailureKind);
                Assert.AreEqual(300, c);
            });

            // 5.6 EvaluateRecipe 只读评估与 TryFuse 结论一致
            ShopBuffFusionRecipeEvaluation evalOk = service.EvaluateRecipe(
                "starfall_3_02",
                currency: 200,
                activeBuffs: new[] { byId["starfall_2_01"], byId["starfall_2_04"] },
                allBuffs: allBuffs);
            Assert.IsTrue(evalOk.CanFuse);
            Assert.AreEqual(ShopBuffFusionFailureKind.None, evalOk.FailureKind);
            Assert.AreEqual(180, evalOk.Cost);
            Assert.AreEqual(1, evalOk.InheritedSeriesPoints.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Starfall, 2), evalOk.InheritedSeriesPoints[0]);
        }

        // ==================================================================
        // 6. 共鸣点数不一致拦截 + 16 份真实 FusionEx 全量逐一融合验收
        // ==================================================================

        [Test]
        public void T69_06_TryFuse_RejectsMismatchedSeriesPoints_AndExecutesCleanlyForAll16RealRecipes()
        {
            // 6.1 合成异常配方：前置合计 2 点，但目标 EX 仅声明 1 点 -> 必须被 SeriesPointsMismatch 拦截
            BuffDefinition srcA = BuffDefinition.CreateSeriesBuff(
                id: "mock_col_2_a",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);
            BuffDefinition srcB = BuffDefinition.CreateSeriesBuff(
                id: "mock_col_2_b",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);
            BuffDefinition lossyEx = BuffDefinition.CreateSeriesBuff(
                id: "mock_lossy_ex",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.FusionEx,
                sourceChannel: BuffSourceChannel.ShopFusion,
                allowInStandardPool: false,
                sourceBuffIds: new[] { "mock_col_2_a", "mock_col_2_b" });

            var mockPool = new[] { srcA, srcB, lossyEx };
            var mockActive = new List<BuffDefinition> { srcA, srcB };
            var mockService = new ShopBuffFusionService();
            int mockCurrency = 300;

            ShopBuffFusionResult mismatchRes = mockService.TryFuse("mock_lossy_ex", ref mockCurrency, mockActive, mockPool);
            Assert.IsFalse(mismatchRes.Success);
            Assert.AreEqual(ShopBuffFusionFailureKind.SeriesPointsMismatch, mismatchRes.FailureKind);
            Assert.AreEqual(300, mockCurrency);
            Assert.AreEqual(2, mockActive.Count);
            Assert.AreEqual(0, mockService.CompletedFusionsCount);

            // 6.2 全部 16 份真实 FusionEx 配方逐一执行融合并验证无损点数继承（1 + 1 = 2）
            IReadOnlyList<BuffDefinition> allBuffs = LoadAll160Buffs();
            Dictionary<string, BuffDefinition> byId = IndexById(allBuffs);
            var realService = new ShopBuffFusionService();
            IReadOnlyList<BuffDefinition> all16Recipes = realService.GetAllFusionRecipes(allBuffs);
            Assert.AreEqual(BuffSeriesHelper.AllValidSeries.Count * 2, all16Recipes.Count);

            for (int i = 0; i < all16Recipes.Count; i++)
            {
                BuffDefinition recipe = all16Recipes[i];
                BuffSeries expectedSeries = recipe.SeriesPoints[0].Series;
                var active = new List<BuffDefinition>
                {
                    byId[recipe.SourceBuffIds[0]],
                    byId[recipe.SourceBuffIds[1]]
                };

                var singleRunService = new ShopBuffFusionService();
                IReadOnlyList<BuffDefinition> available = singleRunService.GetAvailableFusionRecipes(active, allBuffs);
                Assert.AreEqual(1, available.Count, recipe.BuffId);
                Assert.AreEqual(recipe.BuffId, available[0].BuffId);

                int beforePoints = BuffResonanceCalculator.CalculateSeriesPoints(active)[expectedSeries];
                Assert.AreEqual(2, beforePoints, recipe.BuffId);

                int runCurrency = 200;
                ShopBuffFusionResult res = singleRunService.TryFuse(recipe.BuffId, ref runCurrency, active, allBuffs);
                Assert.IsTrue(res.Success, $"{recipe.BuffId}: {res.Message}");
                Assert.AreEqual(80, runCurrency, recipe.BuffId);
                Assert.AreEqual(1, active.Count, recipe.BuffId);
                Assert.AreEqual(recipe.BuffId, active[0].BuffId);

                int afterPoints = BuffResonanceCalculator.CalculateSeriesPoints(active)[expectedSeries];
                Assert.AreEqual(2, afterPoints, $"{recipe.BuffId} must retain exactly 2 resonance points.");
            }
        }

        // ==================================================================
        // 7. 硬约束校验：Core 零 UnityEngine/UnityEditor、asmdef 纯净、零 U+25B6
        // ==================================================================

        [Test]
        public void T69_07_HardConstraints_PureCoreAndNoForbiddenTriangleChar()
        {
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            string servicePath = Path.Combine(Application.dataPath, "Scripts", "Core", "Rooms", "ShopBuffFusionService.cs");
            string testPath = Path.Combine(Application.dataPath, "Tests", "EditMode", "T69ShopBuffFusionServiceTests.cs");

            Assert.IsTrue(File.Exists(coreAsmdefPath));
            Assert.IsTrue(File.Exists(servicePath));
            Assert.IsTrue(File.Exists(testPath));

            string coreAsmdef = File.ReadAllText(coreAsmdefPath);
            string serviceSrc = File.ReadAllText(servicePath);
            string testSrc = File.ReadAllText(testPath);

            StringAssert.Contains("\"noEngineReferences\": true", coreAsmdef);

            var unityUsingRegex = new Regex(@"^\s*using\s+Unity(Engine|Editor)\b", RegexOptions.Multiline);
            var unityMemberRegex = new Regex(@"\bUnity(Engine|Editor)\s*\.");
            Assert.IsFalse(unityUsingRegex.IsMatch(serviceSrc), "ShopBuffFusionService.cs must not reference UnityEngine or UnityEditor.");
            Assert.IsFalse(unityMemberRegex.IsMatch(serviceSrc), "ShopBuffFusionService.cs must not access UnityEngine or UnityEditor APIs.");

            Assert.IsFalse(serviceSrc.IndexOf('\u25B6') >= 0, "Forbidden U+25B6 found in ShopBuffFusionService.cs.");
            Assert.IsFalse(testSrc.IndexOf('\u25B6') >= 0, "Forbidden U+25B6 found in T69ShopBuffFusionServiceTests.cs.");
        }
    }
}
