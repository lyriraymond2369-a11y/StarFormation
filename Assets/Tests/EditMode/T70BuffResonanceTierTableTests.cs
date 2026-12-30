using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarGrid.Core.Buff;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T70 8 大 Buff 系列 2 / 4 / 6 点共鸣阶梯定义与 Core 查询器 EditMode 单测：
    /// 1) 校验 8 系列 × 3 档 = 24 条共鸣定义齐全、无 None、无重复 StageKey、零 U+25B6；
    /// 2) 校验 8 系列名称、标志词条与 2 / 4 / 6 档标题完全契合设计约定；
    /// 3) 校验边界阈值（负数/0/1 不激活、2/3 激活 2 档、4/5 激活 2+4 档、>=6 激活 2+4+6 档）；
    /// 4) 校验多系同时激活（如 Collapse: 4 + OrbitShift: 2）及与 BuffResonanceCalculator / BuffDefinition 全链路联动；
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
            Assert.AreEqual(ResonanceTierThreshold.Tier2, BuffResonanceTierTable.AllThresholds[0]);
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.AllThresholds[1]);
            Assert.AreEqual(ResonanceTierThreshold.Tier6, BuffResonanceTierTable.AllThresholds[2]);

            Assert.AreEqual(3, BuffResonanceTierTable.RequiredPointThresholds.Count);
            Assert.AreEqual(2, BuffResonanceTierTable.RequiredPointThresholds[0]);
            Assert.AreEqual(4, BuffResonanceTierTable.RequiredPointThresholds[1]);
            Assert.AreEqual(6, BuffResonanceTierTable.RequiredPointThresholds[2]);

            IReadOnlyList<BuffResonanceStageDefinition> allStages = BuffResonanceTierTable.AllStages;
            Assert.AreEqual(24, allStages.Count, "Expected exactly 8 series * 3 tiers = 24 resonance stage definitions.");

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

                countsBySeries.TryGetValue(stage.Series, out int prev);
                countsBySeries[stage.Series] = prev + 1;
            }

            IReadOnlyList<BuffSeries> validSeries = BuffSeriesHelper.AllValidSeries;
            Assert.AreEqual(8, validSeries.Count);
            Assert.AreEqual(8, countsBySeries.Count);
            Assert.IsFalse(countsBySeries.ContainsKey(BuffSeries.None));

            for (int i = 0; i < validSeries.Count; i++)
            {
                BuffSeries series = validSeries[i];
                Assert.AreEqual(3, countsBySeries[series], $"Series '{series}' must have 3 stages.");

                IReadOnlyList<BuffResonanceStageDefinition> seriesStages = BuffResonanceTierTable.GetStagesForSeries(series);
                Assert.AreEqual(3, seriesStages.Count);
                Assert.AreEqual(2, seriesStages[0].RequiredPoints);
                Assert.AreEqual(4, seriesStages[1].RequiredPoints);
                Assert.AreEqual(6, seriesStages[2].RequiredPoints);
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
        // 2. 边界阈值校验（0/1 不激活、2/3 激活 2 档、4/5 激活 2+4 档、>=6 激活 2+4+6 档）
        // ==================================================================

        [Test]
        public void T70_03_ThresholdBoundaries_0_1_2_3_4_5_6_AndAbove_AcrossAllEightSeries()
        {
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(-5));
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(0));
            Assert.AreEqual(ResonanceTierThreshold.None, BuffResonanceTierTable.ResolveHighestThreshold(1));
            Assert.AreEqual(ResonanceTierThreshold.Tier2, BuffResonanceTierTable.ResolveHighestThreshold(2));
            Assert.AreEqual(ResonanceTierThreshold.Tier2, BuffResonanceTierTable.ResolveHighestThreshold(3));
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.ResolveHighestThreshold(4));
            Assert.AreEqual(ResonanceTierThreshold.Tier4, BuffResonanceTierTable.ResolveHighestThreshold(5));
            Assert.AreEqual(ResonanceTierThreshold.Tier6, BuffResonanceTierTable.ResolveHighestThreshold(6));
            Assert.AreEqual(ResonanceTierThreshold.Tier6, BuffResonanceTierTable.ResolveHighestThreshold(7));
            Assert.AreEqual(ResonanceTierThreshold.Tier6, BuffResonanceTierTable.ResolveHighestThreshold(12));

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            for (int i = 0; i < allSeries.Count; i++)
            {
                BuffSeries series = allSeries[i];
                BuffResonanceStageDefinition tier2 = BuffResonanceTierTable.GetStage(series, 2);
                BuffResonanceStageDefinition tier4 = BuffResonanceTierTable.GetStage(series, 4);
                BuffResonanceStageDefinition tier6 = BuffResonanceTierTable.GetStage(series, 6);

                // 负数、0、1：未激活
                int[] inactivePoints = { -2, 0, 1 };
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
                    Assert.AreSame(tier2, act.NextStage);
                    Assert.AreEqual(2 - Math.Max(0, pts), act.PointsToNextStage);
                }

                // 2、3：仅激活 2 档
                int[] tier2Points = { 2, 3 };
                for (int p = 0; p < tier2Points.Length; p++)
                {
                    int pts = tier2Points[p];
                    Assert.AreSame(tier2, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(1, stages.Count);
                    Assert.AreSame(tier2, stages[0]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier2, act.HighestThreshold);
                    Assert.AreSame(tier2, act.HighestStage);
                    Assert.AreEqual(1, act.ActivatedStages.Count);
                    Assert.AreSame(tier2, act.ActivatedStages[0]);
                    Assert.AreSame(tier4, act.NextStage);
                    Assert.AreEqual(4 - pts, act.PointsToNextStage);
                }

                // 4、5：激活 2 + 4 档
                int[] tier4Points = { 4, 5 };
                for (int p = 0; p < tier4Points.Length; p++)
                {
                    int pts = tier4Points[p];
                    Assert.AreSame(tier4, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(2, stages.Count);
                    Assert.AreSame(tier2, stages[0]);
                    Assert.AreSame(tier4, stages[1]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier4, act.HighestThreshold);
                    Assert.AreSame(tier4, act.HighestStage);
                    Assert.AreEqual(2, act.ActivatedStages.Count);
                    Assert.AreSame(tier2, act.ActivatedStages[0]);
                    Assert.AreSame(tier4, act.ActivatedStages[1]);
                    Assert.AreSame(tier6, act.NextStage);
                    Assert.AreEqual(6 - pts, act.PointsToNextStage);
                }

                // 6、7、10：激活 2 + 4 + 6 档
                int[] tier6Points = { 6, 7, 10 };
                for (int p = 0; p < tier6Points.Length; p++)
                {
                    int pts = tier6Points[p];
                    Assert.AreSame(tier6, BuffResonanceTierTable.GetHighestActivatedStage(series, pts));

                    IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetActivatedStages(series, pts);
                    Assert.AreEqual(3, stages.Count);
                    Assert.AreSame(tier2, stages[0]);
                    Assert.AreSame(tier4, stages[1]);
                    Assert.AreSame(tier6, stages[2]);

                    SeriesResonanceActivation act = BuffResonanceTierTable.EvaluateSeries(series, pts);
                    Assert.IsTrue(act.IsActivated);
                    Assert.AreEqual(pts, act.Points);
                    Assert.AreEqual(ResonanceTierThreshold.Tier6, act.HighestThreshold);
                    Assert.AreSame(tier6, act.HighestStage);
                    Assert.AreEqual(3, act.ActivatedStages.Count);
                    Assert.AreSame(tier2, act.ActivatedStages[0]);
                    Assert.AreSame(tier4, act.ActivatedStages[1]);
                    Assert.AreSame(tier6, act.ActivatedStages[2]);
                    Assert.IsNull(act.NextStage);
                    Assert.AreEqual(0, act.PointsToNextStage);
                }
            }
        }

        // ==================================================================
        // 3. 多系同时激活 + 与 BuffResonanceCalculator / BuffDefinition 联动
        // ==================================================================

        [Test]
        public void T70_04_MultiSeriesActivation_Collapse4AndOrbitShift2_ReturnsHighestAndAllActivatedStages()
        {
            var points = new Dictionary<BuffSeries, int>
            {
                [BuffSeries.Collapse] = 4,
                [BuffSeries.OrbitShift] = 2,
                [BuffSeries.Bastion] = 1,
                [BuffSeries.None] = 99
            };

            BuffResonanceEvaluation eval = BuffResonanceTierTable.Evaluate(points);

            Assert.IsTrue(eval.HasAnyActiveResonance);
            Assert.AreEqual(8, eval.SeriesPoints.Count);
            Assert.AreEqual(8, eval.AllSeriesActivations.Count);
            Assert.IsFalse(eval.SeriesPoints.ContainsKey(BuffSeries.None));
            Assert.AreEqual(4, eval.SeriesPoints[BuffSeries.Collapse]);
            Assert.AreEqual(2, eval.SeriesPoints[BuffSeries.OrbitShift]);
            Assert.AreEqual(1, eval.SeriesPoints[BuffSeries.Bastion]);
            Assert.AreEqual(0, eval.SeriesPoints[BuffSeries.Starfall]);

            // 仅 Collapse 与 OrbitShift 激活
            Assert.AreEqual(2, eval.ActiveSeries.Count);
            Assert.AreEqual(BuffSeries.Collapse, eval.ActiveSeries[0].Series);
            Assert.AreEqual(BuffSeries.OrbitShift, eval.ActiveSeries[1].Series);

            // 最高档位查询
            Assert.AreEqual(ResonanceTierThreshold.Tier4, eval.GetHighestThreshold(BuffSeries.Collapse));
            Assert.AreEqual(ResonanceTierThreshold.Tier2, eval.GetHighestThreshold(BuffSeries.OrbitShift));
            Assert.AreEqual(ResonanceTierThreshold.None, eval.GetHighestThreshold(BuffSeries.Bastion));
            Assert.AreEqual(ResonanceTierThreshold.None, eval.GetHighestThreshold(BuffSeries.None));

            Assert.AreEqual("超新星序", eval.GetHighestStage(BuffSeries.Collapse).DisplayName);
            Assert.AreEqual("轨道切入", eval.GetHighestStage(BuffSeries.OrbitShift).DisplayName);
            Assert.IsNull(eval.GetHighestStage(BuffSeries.Bastion));
            Assert.IsNull(eval.GetHighestStage(BuffSeries.None));

            Assert.AreEqual(2, eval.HighestActivatedStages.Count);
            Assert.AreEqual("collapse_tier4", eval.HighestActivatedStages[0].StageKey);
            Assert.AreEqual("orbit_shift_tier2", eval.HighestActivatedStages[1].StageKey);

            // 全部已激活阶梯（Collapse 2+4 + OrbitShift 2 = 3 条）
            Assert.AreEqual(3, eval.AllActivatedStages.Count);
            Assert.AreEqual("collapse_tier2", eval.AllActivatedStages[0].StageKey);
            Assert.AreEqual("collapse_tier4", eval.AllActivatedStages[1].StageKey);
            Assert.AreEqual("orbit_shift_tier2", eval.AllActivatedStages[2].StageKey);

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
            BuffDefinition collapse1 = BuffDefinition.CreateSeriesBuff(
                id: "t70_col_1",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.Star1,
                sourceChannel: BuffSourceChannel.StandardPool);

            BuffDefinition collapseEvent2 = BuffDefinition.CreateSeriesBuff(
                id: "t70_col_ev3",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                tier: BuffTier.Star3Event,
                sourceChannel: BuffSourceChannel.Event);

            // 商店融合无损继承：Collapse+2 与 OrbitShift+1 合并，以及双系组合
            IReadOnlyList<BuffSeriesPoint> mergedCollapseAndOrbit = BuffResonanceCalculator.MergeSeriesPoints(
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2), new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                new[] { new BuffSeriesPoint(BuffSeries.OrbitShift, 2) });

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
                    new BuffSeriesPoint(BuffSeries.Starfall, 2),
                    new BuffSeriesPoint(BuffSeries.TwinStar, 1)
                },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);

            // 旧版 v1 Buff 与 null 项应被安全忽略
            var legacyV1 = new BuffDefinition("t70_legacy_v1", "旧版测试", BuffEffectType.GlobalAttackFlat, 5.0);

            BuffDefinition[] ownedBuffs =
            {
                collapse1,        // Collapse +1
                collapseEvent2,   // Collapse +2
                fusionEx,         // Collapse +3, OrbitShift +2  -> Collapse 总 6, OrbitShift 总 2
                starfallDual,     // Starfall +2, TwinStar +1
                legacyV1,
                null
            };

            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(ownedBuffs);
            BuffResonanceEvaluation fromTotals = BuffResonanceTierTable.Evaluate(totals);
            BuffResonanceEvaluation fromBuffs = BuffResonanceTierTable.Evaluate(ownedBuffs);

            Assert.AreEqual(6, totals[BuffSeries.Collapse]);
            Assert.AreEqual(2, totals[BuffSeries.OrbitShift]);
            Assert.AreEqual(2, totals[BuffSeries.Starfall]);
            Assert.AreEqual(1, totals[BuffSeries.TwinStar]);

            // 两种入口结果完全一致
            Assert.AreEqual(3, fromTotals.ActiveSeries.Count);
            Assert.AreEqual(fromTotals.ActiveSeries.Count, fromBuffs.ActiveSeries.Count);
            Assert.AreEqual(5, fromTotals.AllActivatedStages.Count); // Collapse(2,4,6) + OrbitShift(2) + Starfall(2)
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
                new BuffSeriesPoint(BuffSeries.Resonance, 4),
                new BuffSeriesPoint(BuffSeries.FrostMirror, 2)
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
            Assert.AreEqual(8, emptyEval.AllSeriesActivations.Count);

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
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.None, ResonanceTierThreshold.Tier2));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.Collapse, ResonanceTierThreshold.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.GetStage(BuffSeries.Collapse, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffResonanceTierTable.EvaluateSeries(BuffSeries.None, 4));

            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.None, ResonanceTierThreshold.Tier2, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.Collapse, ResonanceTierThreshold.None, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStage(BuffSeries.Collapse, 5, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey(null, out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey("   ", out _));
            Assert.IsFalse(BuffResonanceTierTable.TryGetStageByKey("unknown_stage", out _));

            Assert.IsNull(BuffResonanceTierTable.GetHighestActivatedStage(BuffSeries.None, 6));
            Assert.AreEqual(0, BuffResonanceTierTable.GetActivatedStages(BuffSeries.None, 6).Count);

            // StageDefinition 构造非法校验
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.None, ResonanceTierThreshold.Tier2, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, ResonanceTierThreshold.None, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 3, "k", "n", "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 2, " ", "n", "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 2, "k", "坏名" + ForbiddenTriangleChar, "s", "【词】"));
            Assert.Throws<ArgumentException>(() =>
                new BuffResonanceStageDefinition(BuffSeries.Collapse, 2, "k", "n", "含禁用符" + ForbiddenTriangleChar, "【词】"));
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
            string expectedTier2Name,
            string expectedTier4Name,
            string expectedTier6Name)
        {
            IReadOnlyList<BuffResonanceStageDefinition> stages = BuffResonanceTierTable.GetStagesForSeries(series);
            Assert.AreEqual(3, stages.Count, $"Series '{series}' must define 3 stages.");

            Assert.AreEqual(series, stages[0].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier2, stages[0].Threshold);
            Assert.AreEqual(2, stages[0].RequiredPoints);
            Assert.AreEqual(expectedTier2Name, stages[0].DisplayName);
            Assert.AreEqual(expectedKeyword, stages[0].SignatureKeyword);

            Assert.AreEqual(series, stages[1].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier4, stages[1].Threshold);
            Assert.AreEqual(4, stages[1].RequiredPoints);
            Assert.AreEqual(expectedTier4Name, stages[1].DisplayName);
            Assert.AreEqual(expectedKeyword, stages[1].SignatureKeyword);

            Assert.AreEqual(series, stages[2].Series);
            Assert.AreEqual(ResonanceTierThreshold.Tier6, stages[2].Threshold);
            Assert.AreEqual(6, stages[2].RequiredPoints);
            Assert.AreEqual(expectedTier6Name, stages[2].DisplayName);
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
