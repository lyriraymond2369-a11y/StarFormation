using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarGrid.Core.Buff;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T70/T77 8 大 Buff 系列 4 / 8 / 12 点共鸣阶梯定义与 Core 查询器 EditMode 单测：
    /// 1) 校验 8 系列 × 3 档 = 24 条共鸣定义齐全、无 None、无重复 StageKey、零 U+25B6，且 ToBuffDefinition() 恒不进常规池；
    /// 2) 校验 8 系列名称、标志词条与 4 / 8 / 12 档标题完全契合设计约定；
    /// 3) 校验边界阈值（负数/0..3 不激活、4..7 激活 4 档、8..11 激活 4+8 档、>=12 激活 4+8+12 档）；
    /// 4) 校验多系同时激活（如 Collapse: 8 + OrbitShift: 4）及与 BuffResonanceCalculator / BuffDefinition 全链路联动；
    /// 5) 校验硬约束：StarGrid.Core.asmdef 保持 noEngineReferences: true，零 UnityEngine / UnityEditor，零 U+25B6。
    /// </summary>
    [TestFixture]
    public sealed class T70BuffResonanceTierTableTests
    {
        private const char ForbiddenTriangleChar = '\u25B6';

        // ==================================================================
        // 1. 24 条共鸣阶梯定义完整性、唯一性与文案契约校验
        // ==================================================================

        [Test]
        public void T70_01_All24ResonanceStages_Complete_NoNone_UniqueStageKey_ZeroForbiddenChar()
        {
            Assert.AreEqual(3, BuffResonanceTierTable.AllThresholds.Count);
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.AllThresholds[0]);
            Assert.AreEqual(ResonanceTierThreshold.Tier8, BuffResonanceTierTable.AllThresholds[1]);
            Assert.AreEqual(ResonanceTierThreshold.Tier12, BuffResonanceTierTable.AllThresholds[2]);

            Assert.AreEqual(3, BuffResonanceTierTable.RequiredPointThresholds.Count);
            Assert.AreEqual(4, BuffResonanceTierTable.RequiredPointThresholds[0]);
            Assert.AreEqual(8, BuffResonanceTierTable.RequiredPointThresholds[1]);
            Assert.AreEqual(12, BuffResonanceTierTable.RequiredPointThresholds[2]);

            IReadOnlyList<BuffResonanceStageDefinition> allStages = BuffResonanceTierTable.AllStages;
            int expectedSeriesCount = BuffSeriesHelper.AllValidSeries.Count;
            Assert.AreEqual(expectedSeriesCount * 3, allStages.Count, $"Expected exactly {expectedSeriesCount} series * 3 tiers = {expectedSeriesCount * 3} resonance stage definitions.");

            var seenStageKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenDisplayNames = new HashSet<string>(StringComparer.Ordinal);
            var countsBySeries = new Dictionary<BuffSeries, int>();

            for (int i = 0; i < allStages.Count; i++)
            {
                BuffResonanceStageDefinition stage = allStages[i];
                Assert.IsNotNull(stage);
                Assert.AreNotEqual(BuffSeries.None, stage.Series, $"Stage '{stage.StageKey}' cannot use BuffSeries.None.");
                Assert.IsTrue(BuffSeriesHelper.IsValidSeries(stage.Series));
                Assert.IsTrue(BuffResonanceTierTable.IsValidThreshold(stage.Threshold));
                Assert.AreEqual((int)stage.Threshold, stage.RequiredPoints);

                Assert.IsFalse(string.IsNullOrWhiteSpace(stage.StageKey));
                Assert.IsFalse(string.IsNullOrWhiteSpace(stage.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(stage.Summary));
                Assert.IsFalse(string.IsNullOrWhiteSpace(stage.SignatureKeyword));

                Assert.IsTrue(seenStageKeys.Add(stage.StageKey), $"Duplicate StageKey detected: {stage.StageKey}");
                Assert.IsTrue(seenDisplayNames.Add(stage.DisplayName), $"Duplicate DisplayName detected: {stage.DisplayName}");

                Assert.IsFalse(stage.StageKey.IndexOf(ForbiddenTriangleChar) >= 0, stage.StageKey);
                Assert.IsFalse(stage.DisplayName.IndexOf(ForbiddenTriangleChar) >= 0, stage.DisplayName);
                Assert.IsFalse(stage.Summary.IndexOf(ForbiddenTriangleChar) >= 0, stage.Summary);
                Assert.IsFalse(stage.SignatureKeyword.IndexOf(ForbiddenTriangleChar) >= 0, stage.SignatureKeyword);

                Assert.IsTrue(BuffResonanceTierTable.TryGetStageByKey(stage.StageKey, out BuffResonanceStageDefinition byKey));
                Assert.AreSame(stage, byKey);

                Assert.IsTrue(BuffResonanceTierTable.TryGetStage(stage.Series, stage.Threshold, out BuffResonanceStageDefinition byEnum));
                Assert.AreSame(stage, byEnum);

                Assert.IsTrue(BuffResonanceTierTable.TryGetStage(stage.Series, stage.RequiredPoints, out BuffResonanceStageDefinition byInt));
                Assert.AreSame(stage, byInt);

                Assert.IsTrue(BuffResonanceTierTable.TryGetStageByBuffId(stage.BuffId, out BuffResonanceStageDefinition byBuffId));
                Assert.AreSame(stage, byBuffId);

                BuffDefinition resonanceBuff = stage.ToBuffDefinition();
                Assert.IsNotNull(resonanceBuff);
                Assert.IsTrue(resonanceBuff.IsResonanceBuff);
                Assert.IsFalse(resonanceBuff.AllowInStandardPool);
                Assert.AreEqual(stage.BuffId, resonanceBuff.BuffId);
                Assert.AreEqual(stage.Series, resonanceBuff.ResonanceSeries);
                Assert.AreEqual(stage.RequiredPoints, resonanceBuff.ResonanceRequiredPoints);
                Assert.AreEqual(stage.StageKey, resonanceBuff.ResonanceStageKey);
                Assert.AreEqual(0, resonanceBuff.SeriesPoints.Count);

                countsBySeries.TryGetValue(stage.Series, out int prev);
                countsBySeries[stage.Series] = prev + 1;
            }

            IReadOnlyList<BuffSeries> validSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(expectedSeriesCount, validSeries.Count);
            Assert.AreEqual(expectedSeriesCount, countsBySeries.Count);
            Assert.IsFalse(countsBySeries.ContainsKey(BuffSeries.None));

            for (int i = 0; i < validSeries.Count; i++)
            {
                BuffSeries series = validSeries[i];
                Assert.AreEqual(3, countsBySeries[series], $"Series '{series}' must have 3 stages.");

                IReadOnlyList<BuffResonanceStageDefinition> seriesStages = BuffResonanceTierTable.GetStagesForSeries(series);
                Assert.AreEqual(3, seriesStages.Count);
                Assert.AreEqual(4, seriesStages[0].RequiredPoints);
                Assert.AreEqual(8, seriesStages[1].RequiredPoints);
                Assert.AreEqual(12, seriesStages[2].RequiredPoints);
            }
        }

        [Test]
        public void T70_02_AllEightSeriesNamesAndSignatureKeywords_MatchSpecExactly()
        {
            AssertSeriesSpec(BuffSeries.Collapse, "【爆裂】", "临界聚能", "超新星序", "坍缩奇点");
            AssertSeriesSpec(BuffSeries.Resonance, "【余波】", "频段初鸣", "涟漪扩散", "全域共振");
            AssertSeriesSpec(BuffSeries.Corrosion, "【蚀痕】", "暗流渗入", "衰变蔓延", "终末熵寂");
            AssertSeriesSpec(BuffSeries.FrostMirror, "【凝滞】", "霜纹初结", "相位停摆", "镜界永冻");
            AssertSeriesSpec(BuffSeries.Bastion, "【晶甲】", "棱镜镀层", "星轨堡垒", "不朽穹顶");
            AssertSeriesSpec(BuffSeries.TwinStar, "【连振】", "双星呼应", "频率叠浪", "无限重奏");
            AssertSeriesSpec(BuffSeries.Starfall, "【齐射】", "扇区校准", "矩阵漫灌", "终末弹幕");
            AssertSeriesSpec(BuffSeries.OrbitShift, "【跃频】", "轨道切入", "抢拍破序", "时空改写");
        }

        // ==================================================================
        // 2. 边界阈值校验（0..3 不激活、4..7 激活 4 档、8..11 激活 4+8 档、>=12 激活 4+8+12 档）
        // ==================================================================

        [Test]
        public void T70_03_ThresholdBoundaries_0_To_12_AndAbove_AcrossAllEightSeries()
        {
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(-5));
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(0));
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(3));
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.ResolveHighestThreshold(4));
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.ResolveHighestThreshold(7));
            Assert.AreEqual(ResonanceTierThreshold.Tier8, BuffResonanceTierTable.ResolveHighestThreshold(8));
            Assert.AreEqual(ResonanceTierThreshold.Tier8, BuffResonanceTierTable.ResolveHighestThreshold(11));
            Assert.AreEqual(ResonanceTierThreshold.Tier12, BuffResonanceTierTable.ResolveHighestThreshold(12));
            Assert.AreEqual(ResonanceTierThreshold.Tier12, BuffResonanceTierTable.ResolveHighestThreshold(16));

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            for (int i = 0; i < allSeries.Count; i++)
            {
                BuffSeries series = allSeries[i];
                BuffResonanceStageDefinition tier4 = BuffResonanceTierTable.GetStage(series, 4);
                BuffResonanceStageDefinition tier8 = BuffResonanceTierTable.GetStage(series, 8);
                BuffResonanceStageDefinition tier12 = BuffResonanceTierTable.GetStage(series, 12);

                // 负数、0、1、2、3：未激活
                int[] inactivePoints = { -2, 0, 1, 2, 3 };
                for (int p = 0; p < inactivePoints.Length; p++)
                {
                    int pts = inactivePoints[p];
                    Assert.IsNull(BuffResonanceTierTable.GetHighestActivatedStage(series, pts));
                    Assert.AreEqual(0, BuffResonanceTierTable.GetActivatedStages(series, pts).Count);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsFalse(act.IsActivated);
                    Assert.AreEqual(Math.Max(0, pts), act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.None, act.HighestThreshold);
                    Assert.IsNull(act.HighestStage);
                    Assert.AreEqual(0, act.ActivatedStages.Count);
                    Assert.AreSame(tier4, act.NextStage);
                    Assert.AreEqual(4 - Math.Max(0, pts), act.PointsToNextStage);
                }

                // 4..7：仅激活 4 档
                int[] tier4Points = { 4, 5, 7 };
                for (int p = 0; p < tier4Points.Length; p++)
                {
                    int pts = tier4Points[p];
                    Assert.AreSame(tier4, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(1, stages.Count);
                    Assert.AreSame(tier4, stages[0]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier4, act.HighestThreshold);
                    Assert.AreSame(tier4, act.HighestStage);
                    Assert.AreEqual(1, act.ActivatedStages.Count);
                    Assert.AreSame(tier4, act.ActivatedStages[0]);
                    Assert.AreSame(tier8, act.NextStage);
                    Assert.AreEqual(8 - pts, act.PointsToNextStage);
                }

                // 8..11：激活 4 + 8 档
                int[] tier8Points = { 8, 9, 11 };
                for (int p = 0; p < tier8Points.Length; p++)
                {
                    int pts = tier8Points[p];
                    Assert.AreSame(tier8, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(2, stages.Count);
                    Assert.AreSame(tier4, stages[0]);
                    Assert.AreSame(tier8, stages[1]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier8, act.HighestThreshold);
                    Assert.AreSame(tier8, act.HighestStage);
                    Assert.AreEqual(2, act.ActivatedStages.Count);
                    Assert.AreSame(tier4, act.ActivatedStages[0]);
                    Assert.AreSame(tier8, act.ActivatedStages[1]);
                    Assert.AreSame(tier12, act.NextStage);
                    Assert.AreEqual(12 - pts, act.PointsToNextStage);
                }

                // 12、13、18：激活 4 + 8 + 12 档
                int[] tier12Points = { 12, 13, 18 };
                for (int p = 0; p < tier12Points.Length; p++)
                {
                    int pts = tier12Points[p];
                    Assert.AreSame(tier12, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(3, stages.Count);
                    Assert.AreSame(tier4, stages[0]);
                    Assert.AreSame(tier8, stages[1]);
                    Assert.AreSame(tier12, stages[2]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier12, act.HighestThreshold);
                    Assert.AreSame(tier12, act.HighestStage);
                    Assert.AreEqual(3, act.ActivatedStages.Count);
                    Assert.AreSame(tier4, act.ActivatedStages[0]);
                    Assert.AreSame(tier8, act.ActivatedStages[1]);
                    Assert.AreSame(tier12, act.ActivatedStages[2]);
                    Assert.IsNull(act.NextStage);
                    Assert.AreEqual(0, act.PointsToNextStage);
                }
            }
        }

        // ==================================================================
        // 3. 多系同时激活 + 与 BuffResonanceCalculator / BuffDefinition 联动
        // ==================================================================

        [Test]
        public void T70_04_MultiSeriesActivation_Collapse8AndOrbitShift4_ReturnsHighestAndAllActivatedStages()
        {
            var points = new Dictionary<BuffSeries, int>
            {
                [BuffSeries.Collapse] = 8,
                [BuffSeries.OrbitShift] = 4,
                [BuffSeries.Bastion] = 3,
                [BuffSeries.None] = 99
            };

            BuffResonanceEvaluation eval = BuffResonanceTierTable.Evaluate(points);

            Assert.IsTrue(eval.HasAnyActiveResonance);
            Assert.AreEqual(9, eval.SeriesPoints.Count);
            Assert.AreEqual(9, eval.AllSeriesActivations.Count);
            Assert.IsFalse(eval.SeriesPoints.ContainsKey(BuffSeries.None));
            Assert.AreEqual(8, eval.SeriesPoints[BuffSeries.Collapse]);
            Assert.AreEqual(4, eval.SeriesPoints[BuffSeries.OrbitShift]);
            Assert.AreEqual(3, eval.SeriesPoints[BuffSeries.Bastion]);
            Assert.AreEqual(0, eval.SeriesPoints[BuffSeries.Starfall]);

            // 仅 Collapse 与 OrbitShift 激活
            Assert.AreEqual(2, eval.ActiveSeries.Count);
            Assert.AreEqual(BuffSeries.Collapse, eval.ActiveSeries[0].Series);
            Assert.AreEqual(BuffSeries.OrbitShift, eval.ActiveSeries[1].Series);

            // 最高档位查询
            Assert.AreEqual(ResonanceTierThreshold.Tier8, eval.GetHighestThreshold(BuffSeries.Collapse));
            Assert.AreEqual(ResonanceTierThreshold.Tier4, eval.GetHighestThreshold(BuffSeries.OrbitShift));
            Assert.AreEqual(ResonanceTierThreshold.None, eval.GetHighestThreshold(BuffSeries.Bastion));
            Assert.AreEqual(ResonanceTierThreshold.None, eval.GetHighestThreshold(BuffSeries.None));

            Assert.AreEqual("超新星序", eval.GetHighestStage(BuffSeries.Collapse).DisplayName);
            Assert.AreEqual("轨道切入", eval.GetHighestStage(BuffSeries.OrbitShift).DisplayName);
            Assert.IsNull(eval.GetHighestStage(BuffSeries.Bastion));
            Assert.IsNull(eval.GetHighestStage(BuffSeries.None));

            Assert.AreEqual(2, eval.HighestActivatedStages.Count);
            Assert.AreEqual("collapse_tier8", eval.HighestActivatedStages[0].StageKey);
            Assert.AreEqual("orbit_shift_tier4", eval.HighestActivatedStages[1].StageKey);

            // 全部已激活阶梯（Collapse 4+8 + OrbitShift 4 = 3 条）
            Assert.AreEqual(3, eval.AllActivatedStages.Count);
            Assert.AreEqual("collapse_tier4", eval.AllActivatedStages[0].StageKey);
            Assert.AreEqual("collapse_tier8", eval.AllActivatedStages[1].StageKey);
            Assert.AreEqual("orbit_shift_tier4", eval.AllActivatedStages[2].StageKey);

            // 便捷查询方法与 Evaluate 一致
            IReadOnlyDictionary<BuffSeries, BuffResonanceStageDefinition> highestMap =
                BuffResonanceTierTable.GetHighestActivatedStages(points);
            Assert.AreEqual(2, highestMap.Count);
            Assert.AreEqual("超新星序", highestMap[BuffSeries.Collapse].DisplayName);
            Assert.AreEqual("轨道切入", highestMap[BuffSeries.OrbitShift].DisplayName);

            IReadOnlyList<BuffResonanceStageDefinition> allActivated =
                BuffResonanceTierTable.GetAllActivatedStages(points);
            Assert.AreEqual(3, allActivated.Count);
            Assert.AreEqual("临界聚能", allActivated[0].DisplayName);
            Assert.AreEqual("超新星序", allActivated[1].DisplayName);
            Assert.AreEqual("轨道切入", allActivated[2].DisplayName);
        }

        [Test]
        public void T70_05_IntegrationWithBuffResonanceCalculator_HandlesSeriesBuffsFusionMergedAndLegacyV1()
        {
            BuffDefinition collapse2 = BuffDefinition.CreateSeriesBuff(
                id: "t70_col_2",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);

            BuffDefinition collapseEvent2 = BuffDefinition.CreateSeriesBuff(
                id: "t70_col_ev3",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                tier: BuffTier.Star3Event,
                sourceChannel: BuffSourceChannel.Event);

            // 商店融合无损继承：Collapse+8 与 OrbitShift+4 合并
            IReadOnlyList<BuffSeriesPoint> mergedCollapseAndOrbit = BuffResonanceCalculator.MergeSeriesPoints(
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 5), new BuffSeriesPoint(BuffSeries.Collapse, 3) },
                new[] { new BuffSeriesPoint(BuffSeries.OrbitShift, 4) });

            BuffDefinition fusionEx = BuffDefinition.CreateSeriesBuff(
                id: "t70_fusion_ex",
                seriesPoints: mergedCollapseAndOrbit,
                tier: BuffTier.FusionEx,
                sourceChannel: BuffSourceChannel.ShopFusion,
                sourceBuffIds: new[] { "t70_src_a", "t70_src_b" });

            BuffDefinition starfallDual = BuffDefinition.CreateSeriesBuff(
                id: "t70_dual_starfall_twinstar",
                seriesPoints: new[]
                {
                    new BuffSeriesPoint(BuffSeries.Starfall, 4),
                    new BuffSeriesPoint(BuffSeries.TwinStar, 3)
                },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);

            // 旧版 v1 Buff 与 null 项应被安全忽略
            var legacyV1 = new BuffDefinition("t70_legacy_v1", "旧版测试", BuffEffectType.GlobalAttackFlat, 5.0);

            BuffDefinition[] ownedBuffs =
            {
                collapse2,        // Collapse +2
                collapseEvent2,   // Collapse +2
                fusionEx,         // Collapse +8, OrbitShift +4  -> Collapse 总 12, OrbitShift 总 4
                starfallDual,     // Starfall +4, TwinStar +3
                legacyV1,
                null
            };

            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(ownedBuffs);
            BuffResonanceEvaluation fromTotals = BuffResonanceTierTable.Evaluate(totals);
            BuffResonanceEvaluation fromBuffs = BuffResonanceTierTable.Evaluate(ownedBuffs);

            Assert.AreEqual(12, totals[BuffSeries.Collapse]);
            Assert.AreEqual(4, totals[BuffSeries.OrbitShift]);
            Assert.AreEqual(4, totals[BuffSeries.Starfall]);
            Assert.AreEqual(3, totals[BuffSeries.TwinStar]);

            // 两种入口结果完全一致
            Assert.AreEqual(3, fromTotals.ActiveSeries.Count);
            Assert.AreEqual(fromTotals.ActiveSeries.Count, fromBuffs.ActiveSeries.Count);
            Assert.AreEqual(5, fromTotals.AllActivatedStages.Count); // Collapse(4,8,12) + OrbitShift(4) + Starfall(4)
            Assert.AreEqual(fromTotals.AllActivatedStages.Count, fromBuffs.AllActivatedStages.Count);

            for (int i = 0; i < fromTotals.AllActivatedStages.Count; i++)
            {
                Assert.AreSame(fromTotals.AllActivatedStages[i], fromBuffs.AllActivatedStages[i]);
            }

            Assert.AreEqual("坍缩奇点", fromBuffs.GetHighestStage(BuffSeries.Collapse).DisplayName);
            Assert.AreEqual("轨道切入", fromBuffs.GetHighestStage(BuffSeries.OrbitShift).DisplayName);
            Assert.AreEqual("扇区校准", fromBuffs.GetHighestStage(BuffSeries.Starfall).DisplayName);
            Assert.IsNull(fromBuffs.GetHighestStage(BuffSeries.TwinStar));

            // 直接通过 BuffSeriesPoint 列表查询
            BuffResonanceEvaluation fromPoints = BuffResonanceTierTable.Evaluate(new[]
            {
                new BuffSeriesPoint(BuffSeries.Resonance, 8),
                new BuffSeriesPoint(BuffSeries.FrostMirror, 4)
            });

            Assert.AreEqual(2, fromPoints.ActiveSeries.Count);
            Assert.AreEqual("涟漪扩散", fromPoints.GetHighestStage(BuffSeries.Resonance).DisplayName);
            Assert.AreEqual("霜纹初结", fromPoints.GetHighestStage(BuffSeries.FrostMirror).DisplayName);
            Assert.AreEqual(3, fromPoints.AllActivatedStages.Count);

            // 空与 null 输入安全降级
            BuffResonanceEvaluation emptyEval = BuffResonanceTierTable.Evaluate((IReadOnlyDictionary<BuffSeries, int>)null);
            Assert.IsFalse(emptyEval.HasAnyActiveResonance);
            Assert.AreEqual(0, emptyEval.ActiveSeries.Count);
            Assert.AreEqual(0, emptyEval.AllActivatedStages.Count);
            Assert.AreEqual(BuffSeriesHelper.AllValidSeries.Count, emptyEval.AllSeriesActivations.Count);

            BuffResonanceEvaluation nullBuffsEval = BuffResonanceTierTable.Evaluate((IEnumerable<BuffDefinition>)null);
            Assert.IsFalse(nullBuffsEval.HasAnyActiveResonance);
            Assert.AreEqual(0, nullBuffsEval.AllActivatedStages.Count);
        }

        // ==================================================================
        // 4. 非法参数防御与 StageDefinition 构造校验
        // ==================================================================

        [Test]
        public void T70_06_InvalidInputsAndForbiddenChars_AreRejectedCleanly()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStagesForSeries(BuffSeries.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.None, ResonanceTierThreshold.Tier4));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.Collapse, ResonanceTierThreshold.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.Collapse, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.Collapse, 6));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.EvaluateSeries(BuffSeries.None, 4));

            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.None, ResonanceTierThreshold.Tier4, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.Collapse, ResonanceTierThreshold.None, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.Collapse, 2, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.Collapse, 6, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey(null, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey("   ", out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey("unknown_stage", out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByBuffId(null, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByBuffId("unknown_buff", out _));

            Assert.IsNull(BuffResonanceTierTable.GetHighestActivatedStage(BuffSeries.None, 12));
            Assert.AreEqual(0, BuffResonanceTierTable.GetActivatedStages(BuffSeries.None, 12).Count);

            // StageDefinition 构造非法校验
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.None, ResonanceTierThreshold.Tier4, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, ResonanceTierThreshold.None, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 2, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 4, " ", "n", "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 4, "k", "坏名" + ForbiddenTriangleChar, "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 4, "k", "n", "含禁用符" + ForbiddenTriangleChar, "【词】"));
        }

        // ==================================================================
        // 5. 硬约束校验（Core 无引擎依赖 / 零 UnityEngine & UnityEditor / 零 U+25B6）
        // ==================================================================

        [Test]
        public void T70_07_HardConstraints_CoreAsmdefPure_ZeroUnityReferences_ZeroForbiddenChar()
        {
            string projectRoot = FindProjectRoot();
            string coreAsmdefPath = Path.Combine(projectRoot, "Assets", "Scripts", "StarGrid.Core.asmdef");
            string tierTablePath = Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Buff", "BuffResonanceTierTable.cs");
            string testFilePath = Path.Combine(projectRoot, "Assets", "Tests", "EditMode", "T70BuffResonanceTierTableTests.cs");

            Assert.IsTrue(File.Exists(coreAsmdefPath), $"Missing {coreAsmdefPath}");
            Assert.IsTrue(File.Exists(tierTablePath), $"Missing {tierTablePath}");
            Assert.IsTrue(File.Exists(testFilePath), $"Missing {testFilePath}");

            string coreAsmdef = File.ReadAllText(coreAsmdefPath);
            StringAssert.Contains("\"noEngineReferences\": true", coreAsmdef);

            string tierTableSource = File.ReadAllText(tierTablePath);
            string testSource = File.ReadAllText(testFilePath);

            var unityUsingRegex = new Regex(@"^\s*using\s+Unity(Engine|Editor)\b", RegexOptions.Multiline);
            Assert.IsFalse(unityUsingRegex.IsMatch(tierTableSource), "BuffResonanceTierTable.cs must not reference UnityEngine or UnityEditor.");
            Assert.IsFalse(unityUsingRegex.IsMatch(testSource), "T70BuffResonanceTierTableTests.cs must not reference UnityEngine or UnityEditor.");

            Assert.IsFalse(tierTableSource.IndexOf(ForbiddenTriangleChar) >= 0, "BuffResonanceTierTable.cs must not contain U+25B6.");
            Assert.IsFalse(testSource.IndexOf(ForbiddenTriangleChar) >= 0, "T70BuffResonanceTierTableTests.cs must not contain U+25B6.");
        }

        private static void AssertSeriesSpec(
            BuffSeries series,
            string expectedKeyword,
            string expectedTier4Name,
            string expectedTier8Name,
            string expectedTier12Name)
        {
            IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetStagesForSeries(series);
            Assert.AreEqual(3, stages.Count, $"Series '{series}' must define 3 stages.");

            Assert.AreEqual(series, stages[0].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier4, stages[0].Threshold);
            Assert.AreEqual(4, stages[0].RequiredPoints);
            Assert.AreEqual(expectedTier4Name, stages[0].DisplayName);
            Assert.AreEqual(expectedKeyword, stages[0].SignatureKeyword);

            Assert.AreEqual(series, stages[1].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier8, stages[1].Threshold);
            Assert.AreEqual(8, stages[1].RequiredPoints);
            Assert.AreEqual(expectedTier8Name, stages[1].DisplayName);
            Assert.AreEqual(expectedKeyword, stages[1].SignatureKeyword);

            Assert.AreEqual(series, stages[2].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier12, stages[2].Threshold);
            Assert.AreEqual(12, stages[2].RequiredPoints);
            Assert.AreEqual(expectedTier12Name, stages[2].DisplayName);
            Assert.AreEqual(expectedKeyword, stages[2].SignatureKeyword);
        }

        private static string FindProjectRoot()
        {
            string current = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(current))
            {
                string candidate = Path.Combine(current, "Assets", "Scripts", "StarGrid.Core.asmdef");
                if (File.Exists(candidate))
                {
                    return current;
                }

                DirectoryInfo parent = Directory.GetParent(current);
                current = parent?.FullName;
            }

            Assert.Fail("Could not locate StarFormation project root containing Assets/Scripts/StarGrid.Core.asmdef.");
            return string.Empty;
        }
    }
}
