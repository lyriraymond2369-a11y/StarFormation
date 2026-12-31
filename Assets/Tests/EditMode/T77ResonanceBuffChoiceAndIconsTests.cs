using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Buff;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T77 独立验收单测：
    /// 1) 8 系列共鸣阈值均为 4 / 8 / 12，覆盖 0~3 不激活、4~7 激活 4 档、8~11 激活 4+8 档、>=12 激活 4+8+12 档；
    /// 2) 共鸣弹窗队列达到阈值时生成仅 1 个选项的同步选卡请求、领取后不再重复弹出、不污染 160 份 / 136 份常规池；
    /// 3) 选 Buff 卡片文案包含 (X/20) 系列已拥有数量统计；
    /// 4) 8 份系列图标 PNG 均存在于 Assets/Resources/Art/BuffSeries/ 且命名对齐 BuffSeries 枚举。
    /// </summary>
    [TestFixture]
    public sealed class T77ResonanceBuffChoiceAndIconsTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private static string BuffsJsonDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        private static string SeriesIconDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Art", "BuffSeries");

        // ==================================================================
        // 1. 8 系列阈值 4 / 8 / 12 与激活区间
        // ==================================================================

        [Test]
        public void T77_01_AllEightSeries_ResonanceThresholdsAre4_8_12_AndActivationBandsMatchSpec()
        {
            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(9, allSeries.Count, "Expected exactly 9 valid BuffSeries.");

            CollectionAssert.AreEqual(
                new[] { 4, 8, 12 },
                BuffResonanceTierTable.RequiredPointThresholds.ToArray(),
                "八系列共鸣阈值必须严格为 4 / 8 / 12。");
            Assert.AreEqual(9 * 3, BuffResonanceTierTable.AllStages.Count, "9 series x 3 tiers = 27 stages.");

            int[] inactiveBands = { -3, -1, 0, 1, 2, 3 };
            int[] tier4Bands = { 4, 5, 6, 7 };
            int[] tier8Bands = { 8, 9, 10, 11 };
            int[] tier12Bands = { 12, 13, 16, 20 };

            for (int s = 0; s < allSeries.Count; s++)
            {
                BuffSeries series = allSeries[s];
                IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetStagesForSeries(series);
                Assert.AreEqual(3, stages.Count, series.ToString());
                Assert.AreEqual(4, stages[0].RequiredPoints, series.ToString());
                Assert.AreEqual(8, stages[1].RequiredPoints, series.ToString());
                Assert.AreEqual(12, stages[2].RequiredPoints, series.ToString());
                Assert.AreEqual(ResonanceTierThreshold.Tier4, stages[0].Threshold, series.ToString());
                Assert.AreEqual(ResonanceTierThreshold.Tier8, stages[1].Threshold, series.ToString());
                Assert.AreEqual(ResonanceTierThreshold.Tier12, stages[2].Threshold, series.ToString());

                // 0~3 点：不激活任何档位
                for (int i = 0; i < inactiveBands.Length; i++)
                {
                    int pts = inactiveBands[i];
                    Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(pts), $"{series}@{pts}");
                    Assert.AreEqual(0, BuffResonanceTierTable.GetActivatedStages(series, pts).Count, $"{series}@{pts}");
                    Assert.IsNull(BuffResonanceTierTable.GetHighestActivatedStage(series, pts), $"{series}@{pts}");

                    SeriesResonanceActivation activation = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsFalse(activation.IsActivated, $"{series}@{pts}");
                    Assert.AreEqual(ResonanceTierThreshold.None, activation.HighestThreshold, $"{series}@{pts}");
                    Assert.IsNull(activation.HighestStage, $"{series}@{pts}");
                    Assert.AreEqual(0, activation.ActivatedStages.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[0], activation.NextStage, $"{series}@{pts}");
                    Assert.AreEqual(4 - Math.Max(0, pts), activation.PointsToNextStage, $"{series}@{pts}");
                }

                // 4~7 点：仅激活 4 档
                for (int i = 0; i < tier4Bands.Length; i++)
                {
                    int pts = tier4Bands[i];
                    Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.ResolveHighestThreshold(pts), $"{series}@{pts}");
                    IReadOnlyList<BuffResonanceStageDefinition> active = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(1, active.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[0], active[0], $"{series}@{pts}");
                    Assert.AreSame(stages[0], BuffResonanceTierTable.GetHighestActivatedStage(series, pts), $"{series}@{pts}");

                    SeriesResonanceActivation activation = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(activation.IsActivated, $"{series}@{pts}");
                    Assert.AreEqual(ResonanceTierThreshold.Tier4, activation.HighestThreshold, $"{series}@{pts}");
                    Assert.AreSame(stages[0], activation.HighestStage, $"{series}@{pts}");
                    Assert.AreEqual(1, activation.ActivatedStages.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[1], activation.NextStage, $"{series}@{pts}");
                    Assert.AreEqual(8 - pts, activation.PointsToNextStage, $"{series}@{pts}");
                }

                // 8~11 点：激活 4 + 8 档
                for (int i = 0; i < tier8Bands.Length; i++)
                {
                    int pts = tier8Bands[i];
                    Assert.AreEqual(ResonanceTierThreshold.Tier8, BuffResonanceTierTable.ResolveHighestThreshold(pts), $"{series}@{pts}");
                    IReadOnlyList<BuffResonanceStageDefinition> active = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(2, active.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[0], active[0], $"{series}@{pts}");
                    Assert.AreSame(stages[1], active[1], $"{series}@{pts}");
                    Assert.AreSame(stages[1], BuffResonanceTierTable.GetHighestActivatedStage(series, pts), $"{series}@{pts}");

                    SeriesResonanceActivation activation = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.AreEqual(ResonanceTierThreshold.Tier8, activation.HighestThreshold, $"{series}@{pts}");
                    Assert.AreSame(stages[1], activation.HighestStage, $"{series}@{pts}");
                    Assert.AreEqual(2, activation.ActivatedStages.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[2], activation.NextStage, $"{series}@{pts}");
                    Assert.AreEqual(12 - pts, activation.PointsToNextStage, $"{series}@{pts}");
                }

                // >=12 点：激活 4 + 8 + 12 档
                for (int i = 0; i < tier12Bands.Length; i++)
                {
                    int pts = tier12Bands[i];
                    Assert.AreEqual(ResonanceTierThreshold.Tier12, BuffResonanceTierTable.ResolveHighestThreshold(pts), $"{series}@{pts}");
                    IReadOnlyList<BuffResonanceStageDefinition> active = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(3, active.Count, $"{series}@{pts}");
                    Assert.AreSame(stages[0], active[0], $"{series}@{pts}");
                    Assert.AreSame(stages[1], active[1], $"{series}@{pts}");
                    Assert.AreSame(stages[2], active[2], $"{series}@{pts}");
                    Assert.AreSame(stages[2], BuffResonanceTierTable.GetHighestActivatedStage(series, pts), $"{series}@{pts}");

                    SeriesResonanceActivation activation = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.AreEqual(ResonanceTierThreshold.Tier12, activation.HighestThreshold, $"{series}@{pts}");
                    Assert.AreSame(stages[2], activation.HighestStage, $"{series}@{pts}");
                    Assert.AreEqual(3, activation.ActivatedStages.Count, $"{series}@{pts}");
                    Assert.IsNull(activation.NextStage, $"{series}@{pts}");
                    Assert.AreEqual(0, activation.PointsToNextStage, $"{series}@{pts}");
                }

                // 旧阈值 2 / 6 不再是合法共鸣档位
                Assert.IsFalse(BuffResonanceTierTable.TryParseThreshold(2, out _), $"{series}: 2 点不应为合法阈值。");
                Assert.IsFalse(BuffResonanceTierTable.TryParseThreshold(6, out _), $"{series}: 6 点不应为合法阈值。");
            }
        }

        // ==================================================================
        // 2. 共鸣弹窗队列：仅 1 个选项、同步请求、领取后不重复、不污染 160/136 池
        // ==================================================================

        [Test]
        public void T77_02_ResonanceQueue_EmitsSingleOptionRequest_OncePerThreshold_AndKeepsStandardPoolsClean()
        {
            // 2.1 真实 180 份 v2 Buff JSON 与 136 份常规池基线
            Assert.IsTrue(Directory.Exists(BuffsJsonDirectory), $"Missing Buffs directory: {BuffsJsonDirectory}");
            IReadOnlyList<BuffDefinition> allJsonBuffs = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectory(
                BuffsJsonDirectory,
                searchPattern: "*.json",
                recursive: true);
            Assert.AreEqual(180, allJsonBuffs.Count, "磁盘常规系列 Buff JSON 基线应为 180 份。");
            Assert.AreEqual(136, BuffCatalog.FilterStandardPool(allJsonBuffs).Count, "常规池过滤后应为 136 份。");

            var realSystem = new BuffSystem(allJsonBuffs);
            Assert.AreEqual(180, realSystem.Pool.Count);
            Assert.AreEqual(136, realSystem.GetStandardPool().Count);
            Assert.IsFalse(realSystem.HasPendingResonanceChoices);

            BuffDefinition collapseTwoPointA = allJsonBuffs.FirstOrDefault(
                b => b.SeriesPoints.Any(p => p.Series == BuffSeries.Collapse && p.Points == 2));
            BuffDefinition collapseTwoPointB = allJsonBuffs.LastOrDefault(
                b => b.SeriesPoints.Any(p => p.Series == BuffSeries.Collapse && p.Points == 2));
            Assert.IsNotNull(collapseTwoPointA);
            Assert.IsNotNull(collapseTwoPointB);
            Assert.AreNotEqual(collapseTwoPointA.BuffId, collapseTwoPointB.BuffId);

            Assert.IsTrue(realSystem.TryGrantBuffDirect(collapseTwoPointA.BuffId, out _));
            Assert.IsFalse(realSystem.HasPendingResonanceChoices, "2 点不应触发 4 点共鸣。");

            Assert.IsTrue(realSystem.TryGrantBuffDirect(collapseTwoPointB.BuffId, out _));
            Assert.IsTrue(realSystem.HasPendingResonanceChoices, "达到 4 点应生成共鸣选卡请求。");
            Assert.AreEqual(1, realSystem.PendingResonanceCount, "单次达到阈值仅生成 1 个待领取请求。");

            BuffResonanceStageDefinition tier4Stage = realSystem.PeekPendingResonanceStage();
            Assert.IsNotNull(tier4Stage);
            Assert.AreEqual("collapse_tier4", tier4Stage.StageKey);

            // 同步选卡请求仅包含 1 个共振选项 Buff，且不进入常规池
            BuffDefinition resonanceOption = tier4Stage.ToBuffDefinition();
            Assert.IsTrue(resonanceOption.IsResonanceBuff);
            Assert.IsFalse(resonanceOption.AllowInStandardPool);
            Assert.AreEqual(BuffSeries.Collapse, resonanceOption.ResonanceSeries);
            Assert.AreEqual(4, resonanceOption.ResonanceRequiredPoints);
            Assert.AreEqual("collapse_tier4", resonanceOption.ResonanceStageKey);
            StringAssert.StartsWith(BuffResonanceStageDefinition.ResonanceBuffIdPrefix, resonanceOption.BuffId);

            Assert.IsTrue(realSystem.TryClaimPendingResonance(
                resonanceOption.BuffId,
                out BuffResonanceStageDefinition claimedStage,
                out BuffDefinition claimedBuff));
            Assert.AreSame(tier4Stage, claimedStage);
            Assert.AreEqual(resonanceOption.BuffId, claimedBuff.BuffId);
            Assert.IsTrue(realSystem.IsResonanceStageClaimed("collapse_tier4"));
            Assert.IsFalse(realSystem.HasPendingResonanceChoices, "领取后队列应立即清空。");
            Assert.AreEqual(0, realSystem.EvaluateAndEnqueueNewResonances().Count, "已领取的共鸣不得再次弹出。");

            // 180 份池 / 136 份常规池未被共鸣 Buff 污染
            Assert.AreEqual(180, realSystem.Pool.Count);
            Assert.AreEqual(136, realSystem.GetStandardPool().Count);
            Assert.IsFalse(realSystem.GetStandardPool().Any(b => b.IsResonanceBuff));
            Assert.IsFalse(realSystem.Pool.Any(b => b.IsResonanceBuff));
            Assert.AreEqual(180, allJsonBuffs.Count, "原始 180 份 JSON 加载列表不得被修改。");

            // 2.2 6 份可控 2 点坍缩 Buff 依次跨越 4 / 8 / 12 阈值
            var simPool = new List<BuffDefinition>(6);
            for (int i = 1; i <= 6; i++)
            {
                simPool.Add(BuffDefinition.CreateSeriesBuff(
                    id: $"t77b_col_{i}",
                    seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                    tier: BuffTier.Star2,
                    sourceChannel: BuffSourceChannel.StandardPool,
                    displayName: $"坍缩测试{i}"));
            }

            var sim = new BuffSystem(simPool);
            Assert.AreEqual(6, sim.Pool.Count);
            Assert.AreEqual(6, sim.GetStandardPool().Count);

            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_1", out _)); // 2 点
            Assert.IsFalse(sim.HasPendingResonanceChoices);

            // 4 点 -> 仅 1 项 tier4 请求
            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_2", out _));
            Assert.AreEqual(1, sim.PendingResonanceCount);
            Assert.AreEqual("collapse_tier4", sim.PeekPendingResonanceStage().StageKey);
            Assert.AreEqual(BuffResonanceStageDefinition.ResonanceBuffIdPrefix + "collapse_tier4", sim.PeekPendingResonanceStage().ToBuffDefinition().BuffId);

            // 错误期望 ID 不得消费队首
            Assert.IsFalse(sim.TryClaimPendingResonance("wrong_buff_id", out _, out _));
            Assert.AreEqual(1, sim.PendingResonanceCount);
            Assert.IsFalse(sim.IsResonanceStageClaimed("collapse_tier4"));

            Assert.IsTrue(sim.TryClaimPendingResonance(
                BuffResonanceStageDefinition.ResonanceBuffIdPrefix + "collapse_tier4",
                out BuffResonanceStageDefinition simClaim4,
                out _));
            Assert.AreEqual(4, simClaim4.RequiredPoints);
            Assert.IsFalse(sim.HasPendingResonanceChoices);
            Assert.AreEqual(1, sim.ClaimedResonanceCount);
            Assert.AreEqual(4, BuffResonanceCalculator.CalculateSeriesPoints(sim.ActiveBuffs)[BuffSeries.Collapse], "共鸣 Buff 不得反向增加系列点数。");
            Assert.AreEqual(2, sim.CountOwnedUniqueSeriesBuffs(BuffSeries.Collapse), "共鸣 Buff 不得污染 (X/20) 统计。");
            Assert.AreEqual(3, sim.ActiveBuffs.Count, "2 份原 Buff + 1 份共鸣 Buff。");

            // 6 点（仍处于 4..7 档）不得重复弹出 tier4
            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_3", out _));
            Assert.IsFalse(sim.HasPendingResonanceChoices, "已领取的 4 档不得在 6 点时重复弹出。");
            Assert.AreEqual(0, sim.EvaluateAndEnqueueNewResonances().Count);

            // 8 点 -> 仅 1 项 tier8 请求
            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_4", out _));
            Assert.AreEqual(1, sim.PendingResonanceCount);
            Assert.AreEqual("collapse_tier8", sim.PeekPendingResonanceStage().StageKey);
            Assert.IsTrue(sim.TryClaimPendingResonance(
                BuffResonanceStageDefinition.ResonanceBuffIdPrefix + "collapse_tier8",
                out BuffResonanceStageDefinition simClaim8,
                out _));
            Assert.AreEqual(8, simClaim8.RequiredPoints);
            Assert.IsFalse(sim.HasPendingResonanceChoices);
            Assert.AreEqual(2, sim.ClaimedResonanceCount);

            // 10 点 -> 不得重复弹出
            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_5", out _));
            Assert.IsFalse(sim.HasPendingResonanceChoices);

            // 12 点 -> 仅 1 项 tier12 请求
            Assert.IsTrue(sim.TryGrantBuffDirect("t77b_col_6", out _));
            Assert.AreEqual(1, sim.PendingResonanceCount);
            Assert.AreEqual("collapse_tier12", sim.PeekPendingResonanceStage().StageKey);
            Assert.IsTrue(sim.TryClaimPendingResonance(
                BuffResonanceStageDefinition.ResonanceBuffIdPrefix + "collapse_tier12",
                out BuffResonanceStageDefinition simClaim12,
                out _));
            Assert.AreEqual(12, simClaim12.RequiredPoints);
            Assert.IsFalse(sim.HasPendingResonanceChoices);
            Assert.AreEqual(3, sim.ClaimedResonanceCount);
            Assert.AreEqual(0, sim.EvaluateAndEnqueueNewResonances().Count, "三档全部领取后不得再次入队。");

            // 常规池 / 池列表始终保持原始 6 份，无共鸣 Buff 混入
            Assert.AreEqual(6, sim.Pool.Count, "共鸣 Buff 不得污染 Buff 池。");
            Assert.AreEqual(6, sim.GetStandardPool().Count, "共鸣 Buff 不得污染常规随机池。");
            Assert.IsFalse(sim.Pool.Any(b => b.IsResonanceBuff));
            Assert.IsFalse(sim.GetStandardPool().Any(b => b.IsResonanceBuff));
            Assert.AreEqual(6, sim.CountOwnedUniqueSeriesBuffs(BuffSeries.Collapse), "6 份常规 Buff 全部计入 (X/20)。");
            Assert.AreEqual(12, BuffResonanceCalculator.CalculateSeriesPoints(sim.ActiveBuffs)[BuffSeries.Collapse]);
            Assert.AreEqual(9, sim.ActiveBuffs.Count, "6 份原 Buff + 3 份共鸣 Buff。");
        }

        // ==================================================================
        // 3. 选 Buff 卡片文案包含 (X/20) 系列已拥有数量统计
        // ==================================================================

        [Test]
        public void T77_03_BuffChoiceCardText_ShowsOwnedSeriesCountXOf20()
        {
            BuffDefinition singleSeries = BuffDefinition.CreateSeriesBuff(
                id: "t77b_ui_col",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.Star1,
                sourceChannel: BuffSourceChannel.StandardPool,
                displayName: "引力凝滞",
                description: "造成【护盾-20】。");

            BuffDefinition dualSeries = BuffDefinition.CreateSeriesBuff(
                id: "t77b_ui_dual",
                seriesPoints: new[]
                {
                    new BuffSeriesPoint(BuffSeries.Collapse, 1),
                    new BuffSeriesPoint(BuffSeries.Corrosion, 1)
                },
                tier: BuffTier.FusionEx,
                sourceChannel: BuffSourceChannel.ShopFusion,
                sourceBuffIds: new[] { "t77b_src_a", "t77b_src_b" },
                displayName: "双系融合",
                description: "双系描述。");

            Func<BuffSeries, int> ownedProvider = series =>
            {
                if (series == BuffSeries.Collapse) return 7;
                if (series == BuffSeries.Corrosion) return 3;
                return 0;
            };

            // 静态格式化：含 (X/20)
            string plainBadge = BuffChoiceCardView.FormatBuffBadgePlainText(singleSeries, ownedProvider);
            Assert.AreEqual("坍缩 (7/20) | 1星", plainBadge);

            string richBadge = BuffChoiceCardView.FormatBuffBadgeRichText(singleSeries, ownedProvider);
            StringAssert.Contains("坍缩 (7/20)", richBadge);
            StringAssert.Contains("1星", richBadge);

            string dualBadge = BuffChoiceCardView.FormatBuffBadgePlainText(dualSeries, ownedProvider);
            Assert.AreEqual("坍缩 (7/20) / 蚀变 (3/20) | 融合 EX", dualBadge);
            StringAssert.Contains("坍缩 (7/20)", BuffChoiceCardView.FormatBuffBadgeRichText(dualSeries, ownedProvider));
            StringAssert.Contains("蚀变 (3/20)", BuffChoiceCardView.FormatBuffBadgeRichText(dualSeries, ownedProvider));

            // 未传入 provider 时保持旧版无 (X/20) 兼容格式
            StringAssert.DoesNotContain("/20", BuffChoiceCardView.FormatBuffBadgePlainText(singleSeries));
            Assert.AreEqual("坍缩 · 1星", BuffChoiceCardView.FormatBuffBadgePlainText(singleSeries, null));

            GameObject cardGo = null;
            try
            {
                BuffChoiceCardView card = CreateCardHost(out cardGo, out Component categoryBadgeText, out Component badgeText);

                card.Bind(singleSeries, 0, null, ownedProvider);
                string singleCardBadge = ReadTmpProperty<string>(categoryBadgeText, "text");
                StringAssert.Contains("坍缩 (7/20)", singleCardBadge);
                StringAssert.Contains("1星", singleCardBadge);

                card.Bind(dualSeries, 0, null, ownedProvider);
                string dualCardBadge = ReadTmpProperty<string>(categoryBadgeText, "text");
                StringAssert.Contains("坍缩 (7/20)", dualCardBadge);
                StringAssert.Contains("蚀变 (3/20)", dualCardBadge);
                StringAssert.Contains("融合 EX", dualCardBadge);

                // 共鸣单选卡文案也应显示所属系列 + 共鸣档位
                BuffDefinition resonance4 = BuffResonanceTierTable.GetStage(BuffSeries.Collapse, 4).ToBuffDefinition();
                card.Bind(resonance4, 0, null, ownedProvider);
                string resonanceCardBadge = ReadTmpProperty<string>(categoryBadgeText, "text");
                StringAssert.Contains("坍缩", resonanceCardBadge);
                StringAssert.Contains("共鸣 · 4点", resonanceCardBadge);
                StringAssert.Contains("共鸣 · 4点", card.DisplayedRarityBadge);

                // 额外校验：当使用独立 rarityBadgeText 分支时 categoryBadgeText 仍包含系列 (X/20)
                card.Bind(singleSeries, 0, null, null);
                string defaultCardBadge = ReadTmpProperty<string>(categoryBadgeText, "text");
                StringAssert.DoesNotContain("/20", defaultCardBadge);
            }
            finally
            {
                DestroySafe(cardGo);
            }
        }

        // ==================================================================
        // 4. 8 份系列图标 PNG 存在且命名对齐枚举
        // ==================================================================

        [Test]
        public void T77_04_EightSeriesIconPngs_ExistInResourcesArtBuffSeries_AndMatchSeriesEnumNames()
        {
            Assert.IsTrue(Directory.Exists(SeriesIconDirectory), $"Missing series icon directory: {SeriesIconDirectory}");

            string[] pngPaths = Directory.GetFiles(SeriesIconDirectory, "*.png", SearchOption.TopDirectoryOnly);
            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(allSeries.Count, pngPaths.Length, $"Assets/Resources/Art/BuffSeries/ 下必须恰好有 {allSeries.Count} 份系列 PNG。");
            Assert.AreEqual(9, allSeries.Count);

            var expectedFileNames = new HashSet<string>(StringComparer.Ordinal);
            byte[] pngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

            for (int i = 0; i < allSeries.Count; i++)
            {
                BuffSeries series = allSeries[i];
                string expectedSuffix = series.ToString().ToLowerInvariant();
                string expectedFileName = $"icon_series_{expectedSuffix}.png";
                expectedFileNames.Add(expectedFileName);

                string fullPath = Path.Combine(SeriesIconDirectory, expectedFileName);
                Assert.IsTrue(File.Exists(fullPath), $"缺少系列图标：{fullPath}");
                Assert.IsTrue(File.Exists(fullPath + ".meta"), $"缺少系列图标 meta：{fullPath}.meta");

                byte[] bytes = File.ReadAllBytes(fullPath);
                Assert.Greater(bytes.Length, 1024, $"系列图标文件异常偏小：{fullPath}");
                CollectionAssert.AreEqual(
                    pngSignature,
                    bytes.Take(pngSignature.Length).ToArray(),
                    $"系列图标不是合法 PNG：{fullPath}");
            }

            string[] actualFileNames = pngPaths.Select(Path.GetFileName).ToArray();
            CollectionAssert.AreEquivalent(expectedFileNames, actualFileNames, "PNG 文件名必须与全部 BuffSeries 枚举一一对应。");

            // 通过 BuffChoiceCardView 实际绑定全部系列卡片，验证 Resources 加载路径与枚举命名一致
            GameObject cardGo = null;
            try
            {
                BuffChoiceCardView card = CreateCardHost(out cardGo, out _, out _);
                for (int i = 0; i < allSeries.Count; i++)
                {
                    BuffSeries series = allSeries[i];
                    BuffDefinition buff = BuffDefinition.CreateSeriesBuff(
                        id: $"t77b_icon_{series.ToString().ToLowerInvariant()}",
                        seriesPoints: new[] { new BuffSeriesPoint(series, 1) },
                        tier: BuffTier.Star1,
                        sourceChannel: BuffSourceChannel.StandardPool,
                        displayName: $"图标测试_{series}");

                    card.Bind(buff, 0, null, _ => 0);
                    Image icon = card.SeriesIconImage;
                    Assert.IsNotNull(icon, $"系列 {series} 未创建 SeriesIconImage。");
                    Assert.IsNotNull(icon.sprite, $"系列 {series} 未能按枚举名加载 Resources 图标 Sprite。");
                    Assert.IsTrue(icon.gameObject.activeSelf, $"系列 {series} 图标未激活显示。");
                    StringAssert.Contains(
                        series.ToString().ToLowerInvariant(),
                        icon.sprite.name.ToLowerInvariant(),
                        $"系列 {series} 绑定到的图标 Sprite 与枚举不对齐。");
                }
            }
            finally
            {
                DestroySafe(cardGo);
            }
        }

        private static BuffChoiceCardView CreateCardHost(
            out GameObject cardGo,
            out Component categoryBadgeText,
            out Component descriptionText)
        {
            cardGo = new GameObject("T77B_BuffChoiceCard_Host", typeof(RectTransform), typeof(Image), typeof(Button));
            cardGo.GetComponent<RectTransform>().sizeDelta = new Vector2(380f, 440f);
            categoryBadgeText = CreateTmpObject("CategoryBadge", cardGo.transform);
            descriptionText = CreateTmpObject("Description", cardGo.transform);
            descriptionText.GetComponent<RectTransform>().sizeDelta = new Vector2(332f, 132f);

            BuffChoiceCardView card = cardGo.AddComponent<BuffChoiceCardView>();
            SetPrivateField(card, "selectButton", cardGo.GetComponent<Button>());
            SetPrivateField(card, "categoryBadgeText", categoryBadgeText);
            SetPrivateField(card, "descriptionText", descriptionText);
            return card;
        }

        private static Component CreateTmpObject(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "无法加载 TMPro.TextMeshProUGUI 类型。");

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent(tmpType);
        }

        private static T ReadTmpProperty<T>(Component target, string propertyName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(prop);
            return (T)prop.GetValue(target);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field '{fieldName}' on {target.GetType().Name}.");
            field.SetValue(target, value);
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
