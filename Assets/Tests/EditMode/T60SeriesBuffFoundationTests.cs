using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Relic;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T60 系列 Buff（共鸣 + 事件双点 3★ + 商店融合 EX）Core 地基验收测试：
    /// 1) BuffSeries / BuffSeriesPoint / BuffTier / BuffSourceChannel 枚举与严格字符串解析；
    /// 2) 磁盘 JSON 样板目录（1★/2★、事件双点 3★、融合 EX）与同系 +2 事件 3★ 正常反序列化；
    /// 3) BuffDatabaseJsonLoader 全量硬校验拦截（schemaVersion、空/重复 ID、None/拼写错误/数字下标/非正点数/重复系、
    ///    Star3Event 点数 != 2、FusionEx 缺来源或误入常规池、裸 passiveStatBonus、禁用符号 U+25B6）；
    /// 4) BuffResonanceCalculator 点数汇总与 MergeSeriesPoints 无损继承（1+1=2、2+1=3、异系双保留与多系合并）。
    /// </summary>
    [TestFixture]
    public sealed class T60SeriesBuffFoundationTests
    {
        private static string SeriesTemplatesDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "BuffSeriesTemplates");

        private static string LegacyBuffsDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");

        // ==================================================================
        // 1. 枚举与核心值对象契约
        // ==================================================================

        [Test]
        public void T60_01_SeriesEnumsAndPointStruct_EnforceStrictStringParsingAndNoNumericIndices()
        {
            Assert.AreEqual(0, (int)BuffSeries.None);
            Assert.AreEqual(1, (int)BuffSeries.Collapse);
            Assert.AreEqual(2, (int)BuffSeries.Corrosion);
            Assert.AreEqual(3, (int)BuffSeries.FrostMirror);
            Assert.AreEqual(4, (int)BuffSeries.Bastion);
            Assert.AreEqual(5, (int)BuffSeries.OrbitShift);
            Assert.AreEqual(6, (int)BuffSeries.Resonance);
            Assert.AreEqual(7, (int)BuffSeries.TwinStar);
            Assert.AreEqual(8, (int)BuffSeries.Starfall);
            Assert.AreEqual(9, (int)BuffSeries.Void);
            Assert.AreEqual(9, BuffSeriesHelper.AllValidSeries.Count);

            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("Collapse", out BuffSeries s1) && s1 == BuffSeries.Collapse);
            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("frostmirror", out BuffSeries s2) && s2 == BuffSeries.FrostMirror);
            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("Resonance", out BuffSeries s3) && s3 == BuffSeries.Resonance);
            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("twinstar", out BuffSeries s4) && s4 == BuffSeries.TwinStar);
            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("Starfall", out BuffSeries s5) && s5 == BuffSeries.Starfall);
            Assert.IsTrue(BuffSeriesHelper.TryParseStrict("Void", out BuffSeries s6) && s6 == BuffSeries.Void);
            Assert.AreEqual("OrbitShift", BuffSeriesHelper.ToJsonString(BuffSeries.OrbitShift));
            Assert.AreEqual("Starfall", BuffSeriesHelper.ToJsonString(BuffSeries.Starfall));

            // 严禁 None、数字下标、拼写错误与空白
            Assert.IsFalse(BuffSeriesHelper.TryParseStrict("None", out _));
            Assert.IsFalse(BuffSeriesHelper.TryParseStrict("1", out _));
            Assert.IsFalse(BuffSeriesHelper.TryParseStrict("0", out _));
            Assert.IsFalse(BuffSeriesHelper.TryParseStrict("Colapse", out _));
            Assert.IsFalse(BuffSeriesHelper.TryParseStrict("   ", out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuffSeriesHelper.ToJsonString(BuffSeries.None));

            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffSeriesPoint(BuffSeries.None, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffSeriesPoint(BuffSeries.Collapse, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffSeriesPoint(BuffSeries.Collapse, -2));

            var pt = new BuffSeriesPoint(BuffSeries.Bastion, 2);
            Assert.AreEqual(BuffSeries.Bastion, pt.Series);
            Assert.AreEqual(2, pt.Points);

            Assert.IsFalse(BuffTierHelper.TryParseStrict("None", out _));
            Assert.IsFalse(BuffTierHelper.TryParseStrict("1", out _));
            Assert.IsTrue(BuffTierHelper.TryParseStrict("Star3Event", out BuffTier tier) && tier == BuffTier.Star3Event);
            Assert.IsTrue(BuffTierHelper.TryParseStrict("FusionEx", out BuffTier exTier) && exTier == BuffTier.FusionEx);

            Assert.IsFalse(BuffSourceChannelHelper.TryParseStrict("None", out _));
            Assert.IsFalse(BuffSourceChannelHelper.TryParseStrict("2", out _));
            Assert.IsTrue(BuffSourceChannelHelper.TryParseStrict("ShopFusion", out BuffSourceChannel ch) && ch == BuffSourceChannel.ShopFusion);
        }

        // ==================================================================
        // 2. 磁盘样板 JSON 与各类型正常反序列化（含旧版 18 份 Buff 零回归）
        // ==================================================================

        [Test]
        public void T60_02_DiskTemplates_DeserializeAllThreeCategoriesCleanly_AndLegacyBuffsUnaffected()
        {
            Assert.IsTrue(Directory.Exists(SeriesTemplatesDirectory), $"Missing template directory: {SeriesTemplatesDirectory}");

            IReadOnlyList<BuffDefinition> templates = BuffDatabaseJsonLoader.LoadSeriesBuffsFromDirectoryWithDiagnostics(
                SeriesTemplatesDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Series buff templates must load with zero warnings.");
            Assert.AreEqual(4, templates.Count);

            var byId = new Dictionary<string, BuffDefinition>(StringComparer.Ordinal);
            for (int i = 0; i < templates.Count; i++)
            {
                byId[templates[i].Id] = templates[i];
            }

            // 1★ 常规单系
            BuffDefinition star1 = byId["tpl_buff_star1_collapse"];
            Assert.IsTrue(star1.IsSeriesBuff);
            Assert.AreEqual(2, star1.SchemaVersion);
            Assert.AreEqual(BuffTier.Star1, star1.Tier);
            Assert.AreEqual(RarityTier.OneStar, star1.Rarity);
            Assert.AreEqual(BuffSourceChannel.StandardPool, star1.SourceChannel);
            Assert.IsTrue(star1.AllowInStandardPool);
            Assert.AreEqual(1, star1.SeriesPoints.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 1), star1.SeriesPoints[0]);
            Assert.AreEqual(1, star1.TotalSeriesPoints);
            Assert.AreEqual(1, star1.TriggerEffects.Count);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, star1.TriggerEffects[0].Trigger);
            Assert.AreEqual(CombatTargetSelector.AllAliveAllies, star1.TriggerEffects[0].TargetScope);
            Assert.AreEqual(RelicEffectType.ApplyKeywordStatus, star1.TriggerEffects[0].EffectType);
            Assert.AreEqual("【伤害提升-6】", star1.TriggerEffects[0].KeywordToken);

            // 2★ 常规单系
            BuffDefinition star2 = byId["tpl_buff_star2_frostmirror"];
            Assert.AreEqual(BuffTier.Star2, star2.Tier);
            Assert.AreEqual(RarityTier.TwoStar, star2.Rarity);
            Assert.AreEqual(BuffSourceChannel.StandardPool, star2.SourceChannel);
            Assert.IsTrue(star2.AllowInStandardPool);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.FrostMirror, 1), star2.SeriesPoints[0]);
            Assert.AreEqual(2, star2.TriggerEffects.Count);

            // 事件独立 3★（双系各 +1，带代价占位，不进常规池）
            BuffDefinition star3Event = byId["tpl_buff_star3_event_dual"];
            Assert.AreEqual(BuffTier.Star3Event, star3Event.Tier);
            Assert.AreEqual(RarityTier.ThreeStar, star3Event.Rarity);
            Assert.AreEqual(BuffSourceChannel.Event, star3Event.SourceChannel);
            Assert.IsFalse(star3Event.AllowInStandardPool);
            Assert.AreEqual(2, star3Event.SeriesPoints.Count);
            Assert.AreEqual(2, star3Event.TotalSeriesPoints);
            Assert.IsFalse(string.IsNullOrWhiteSpace(star3Event.DrawbackDescription));
            Assert.AreEqual(2, star3Event.TriggerEffects.Count);
            Assert.AreEqual(1, star3Event.CostEffects.Count);
            Assert.AreEqual(1, star3Event.CostEffects[0].RoundEquals);

            // 融合 EX（带 sourceBuffIds，不进常规池）
            BuffDefinition fusionEx = byId["tpl_buff_fusion_ex_sample"];
            Assert.AreEqual(BuffTier.FusionEx, fusionEx.Tier);
            Assert.AreEqual(RarityTier.ThreeStar, fusionEx.Rarity);
            Assert.AreEqual(BuffSourceChannel.ShopFusion, fusionEx.SourceChannel);
            Assert.IsFalse(fusionEx.AllowInStandardPool);
            Assert.AreEqual(2, fusionEx.SourceBuffIds.Count);
            Assert.AreEqual("tpl_buff_star1_collapse", fusionEx.SourceBuffIds[0]);
            Assert.AreEqual("tpl_buff_star2_corrosion_placeholder", fusionEx.SourceBuffIds[1]);
            Assert.AreEqual(2, fusionEx.TotalSeriesPoints);
            Assert.AreEqual(2, fusionEx.TriggerEffects.Count);

            // 同系 +2 事件独立 3★ 同样合法
            const string singleSeriesTwoPointEventJson = @"{
                ""schemaVersion"": 2,
                ""id"": ""tpl_evt_single_series_2pt"",
                ""seriesPoints"": [
                    { ""series"": ""Collapse"", ""points"": 2 }
                ],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event"",
                ""drawbackDescription"": ""代价占位"",
                ""triggerEffects"": []
            }";
            Assert.IsTrue(BuffDatabaseJsonLoader.TryParseSeriesBuffDefinition(
                singleSeriesTwoPointEventJson,
                out BuffDefinition parsedSingle2Pt,
                out string err,
                "single_2pt.json"));
            Assert.AreEqual(string.Empty, err);
            Assert.IsNotNull(parsedSingle2Pt);
            Assert.AreEqual(2, parsedSingle2Pt.TotalSeriesPoints);
            Assert.IsFalse(parsedSingle2Pt.AllowInStandardPool);

            // Buffs/ 目录仅包含新版 Schema v2 系列 Buff（无旧版 v1 残留）且零告警加载；内存 v1 JSON 解析仍向下兼容
            IReadOnlyList<BuffDefinition> diskBuffs = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                LegacyBuffsDirectory,
                out IReadOnlyList<string> diskBuffWarnings);
            Assert.AreEqual(0, diskBuffWarnings.Count);
            Assert.GreaterOrEqual(diskBuffs.Count, 20);
            for (int i = 0; i < diskBuffs.Count; i++)
            {
                Assert.IsTrue(diskBuffs[i].IsSeriesBuff, $"Unexpected legacy v1 buff in Data/Buffs: {diskBuffs[i].BuffId}");
            }

            const string inMemoryLegacyV1Json = @"{
                ""schemaVersion"": 1,
                ""buffId"": ""mem_legacy_v1"",
                ""displayName"": ""旧版内存样本"",
                ""effectType"": ""GlobalAttackFlat"",
                ""value"": 4,
                ""maxStacks"": 1
            }";
            BuffDefinition parsedLegacyV1 = BuffDatabaseJsonLoader.ParseBuffDefinition(inMemoryLegacyV1Json, "mem_legacy.json");
            Assert.IsFalse(parsedLegacyV1.IsSeriesBuff);
            Assert.AreEqual(1, parsedLegacyV1.SchemaVersion);
        }

        // ==================================================================
        // 3. 异常 JSON 硬校验拦截（schemaVersion / ID / seriesPoints / 3★ / EX / U+25B6）
        // ==================================================================

        [Test]
        public void T60_03_Loader_HardRejectsInvalidSchemaIdsSeriesPointsAndForbiddenChars()
        {
            // schemaVersion 不匹配（v1 / v3）
            const string wrongSchemaV1 = @"{
                ""schemaVersion"": 1,
                ""id"": ""bad_schema_v1"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException schemaEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(wrongSchemaV1, "bad_schema.json"));
            Assert.AreEqual("schemaVersion", schemaEx.FieldPath);

            // id 为空
            const string emptyId = @"{
                ""schemaVersion"": 2,
                ""id"": ""   "",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException idEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(emptyId, "empty_id.json"));
            Assert.AreEqual("id", idEx.FieldPath);

            // 重复 id
            const string validItem = @"{
                ""schemaVersion"": 2,
                ""id"": ""dup_series_buff"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException dupEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.LoadSeriesBuffsFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("a.json", validItem),
                    new KeyValuePair<string, string>("b.json", validItem)
                }));
            Assert.AreEqual("id", dupEx.FieldPath);
            Assert.AreEqual("b.json", dupEx.SourceName);

            // series = None
            const string noneSeries = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_none_series"",
                ""seriesPoints"": [{ ""series"": ""None"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException noneEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(noneSeries, "none.json"));
            Assert.AreEqual("seriesPoints[0].series", noneEx.FieldPath);

            // 拼写错误系列名
            const string typoSeries = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_typo_series"",
                ""seriesPoints"": [{ ""series"": ""FrostMiror"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException typoEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(typoSeries, "typo.json"));
            Assert.AreEqual("seriesPoints[0].series", typoEx.FieldPath);

            // 数字下标字符串
            const string numericSeries = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_num_series"",
                ""seriesPoints"": [{ ""series"": ""1"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException numEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(numericSeries, "num.json"));
            Assert.AreEqual("seriesPoints[0].series", numEx.FieldPath);

            // 负数点数与 0 点数
            const string negativePoints = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_neg_pts"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": -1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException negEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(negativePoints, "neg.json"));
            Assert.AreEqual("seriesPoints[0].points", negEx.FieldPath);

            const string zeroPoints = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_zero_pts"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 0 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException zeroEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(zeroPoints, "zero.json"));
            Assert.AreEqual("seriesPoints[0].points", zeroEx.FieldPath);

            // 重复 series 项
            const string dupSeries = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_dup_series"",
                ""seriesPoints"": [
                    { ""series"": ""Bastion"", ""points"": 1 },
                    { ""series"": ""Bastion"", ""points"": 1 }
                ],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event""
            }";
            BuffDataValidationException dupSeriesEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(dupSeries, "dup_series.json"));
            Assert.AreEqual("seriesPoints[1].series", dupSeriesEx.FieldPath);

            // 裸 passiveStatBonus 禁止出现在 v2 中
            const string barePassiveBonus = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_passive_bonus"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool"",
                ""passiveStatBonus"": { ""attackFlat"": 5 }
            }";
            BuffDataValidationException passiveEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(barePassiveBonus, "passive.json"));
            Assert.AreEqual("passiveStatBonus", passiveEx.FieldPath);

            // 禁用符号 U+25B6 拦截（ID 与正文/词条）
            string forbiddenId = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_" + "\u25B6" + @"_id"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException glyphIdEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(forbiddenId, "glyph_id.json"));
            Assert.AreEqual("id", glyphIdEx.FieldPath);

            string forbiddenDesc = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_glyph_desc"",
                ""description"": ""开战 " + "\u25B6" + @" 获得【伤害提升-5】"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 1 }],
                ""tier"": ""Star1"",
                ""sourceChannel"": ""StandardPool""
            }";
            BuffDataValidationException glyphDescEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(forbiddenDesc, "glyph_desc.json"));
            Assert.AreEqual("description", glyphDescEx.FieldPath);
        }

        [Test]
        public void T60_04_Loader_HardRejectsInvalidStar3EventAndFusionExConstraints()
        {
            // Star3Event 总点数 == 1（非 2）拦截
            const string eventStar3OnePoint = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_evt_1pt"",
                ""seriesPoints"": [{ ""series"": ""Corrosion"", ""points"": 1 }],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event""
            }";
            BuffDataValidationException evt1Ex = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(eventStar3OnePoint, "evt_1pt.json"));
            Assert.AreEqual("seriesPoints", evt1Ex.FieldPath);

            // Star3Event 总点数 == 3（非 2）拦截
            const string eventStar3ThreePoints = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_evt_3pt"",
                ""seriesPoints"": [
                    { ""series"": ""Corrosion"", ""points"": 2 },
                    { ""series"": ""Collapse"", ""points"": 1 }
                ],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event""
            }";
            BuffDataValidationException evt3Ex = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(eventStar3ThreePoints, "evt_3pt.json"));
            Assert.AreEqual("seriesPoints", evt3Ex.FieldPath);

            // Star3Event 误标可进常规池
            const string eventStar3InStandardPool = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_evt_std_pool"",
                ""seriesPoints"": [{ ""series"": ""Bastion"", ""points"": 2 }],
                ""tier"": ""Star3Event"",
                ""sourceChannel"": ""Event"",
                ""allowInStandardPool"": true
            }";
            BuffDataValidationException evtPoolEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(eventStar3InStandardPool, "evt_pool.json"));
            Assert.AreEqual("allowInStandardPool", evtPoolEx.FieldPath);

            // FusionEx 缺少 sourceBuffIds
            const string exMissingSources = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_ex_no_src"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 2 }],
                ""tier"": ""FusionEx"",
                ""sourceChannel"": ""ShopFusion"",
                ""allowInStandardPool"": false
            }";
            BuffDataValidationException exSrcEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(exMissingSources, "ex_no_src.json"));
            Assert.AreEqual("sourceBuffIds", exSrcEx.FieldPath);

            // FusionEx 仅 1 个 sourceBuffId（不足 2 个）
            const string exSingleSource = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_ex_one_src"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 2 }],
                ""tier"": ""FusionEx"",
                ""sourceChannel"": ""ShopFusion"",
                ""sourceBuffIds"": [""buff_a""]
            }";
            Assert.IsFalse(BuffDatabaseJsonLoader.TryParseSeriesBuffDefinition(
                exSingleSource,
                out BuffDefinition failedEx,
                out string failedErr,
                "ex_one_src.json"));
            Assert.IsNull(failedEx);
            StringAssert.Contains("sourceBuffIds", failedErr);

            // FusionEx 误标可进常规池
            const string exInStandardPool = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_ex_std_pool"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 2 }],
                ""tier"": ""FusionEx"",
                ""sourceChannel"": ""ShopFusion"",
                ""allowInStandardPool"": true,
                ""sourceBuffIds"": [""buff_a"", ""buff_b""]
            }";
            BuffDataValidationException exPoolEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(exInStandardPool, "ex_pool.json"));
            Assert.AreEqual("allowInStandardPool", exPoolEx.FieldPath);

            // FusionEx 来源自引用
            const string exSelfRef = @"{
                ""schemaVersion"": 2,
                ""id"": ""bad_ex_self"",
                ""seriesPoints"": [{ ""series"": ""Collapse"", ""points"": 2 }],
                ""tier"": ""FusionEx"",
                ""sourceChannel"": ""ShopFusion"",
                ""sourceBuffIds"": [""bad_ex_self"", ""buff_b""]
            }";
            BuffDataValidationException exSelfEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseSeriesBuffDefinition(exSelfRef, "ex_self.json"));
            Assert.AreEqual("sourceBuffIds[0]", exSelfEx.FieldPath);
        }

        // ==================================================================
        // 4. BuffResonanceCalculator 共鸣点数汇总与 MergeSeriesPoints 无损继承
        // ==================================================================

        [Test]
        public void T60_05_ResonanceCalculator_TotalsAndShopFusionMerge_PreserveAllPointsLosslessly()
        {
            BuffDefinition collapse1 = BuffDefinition.CreateSeriesBuff(
                id: "b_col_1",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                tier: BuffTier.Star1,
                sourceChannel: BuffSourceChannel.StandardPool);

            BuffDefinition collapse2Event = BuffDefinition.CreateSeriesBuff(
                id: "b_col_2_evt",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                tier: BuffTier.Star3Event,
                sourceChannel: BuffSourceChannel.Event);

            BuffDefinition dualBastionOrbit = BuffDefinition.CreateSeriesBuff(
                id: "b_dual_bo_evt",
                seriesPoints: new[]
                {
                    new BuffSeriesPoint(BuffSeries.Bastion, 1),
                    new BuffSeriesPoint(BuffSeries.OrbitShift, 1)
                },
                tier: BuffTier.Star3Event,
                sourceChannel: BuffSourceChannel.Event);

            BuffDefinition corrosion1 = BuffDefinition.CreateSeriesBuff(
                id: "b_cor_1",
                seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Corrosion, 1) },
                tier: BuffTier.Star2,
                sourceChannel: BuffSourceChannel.StandardPool);

            BuffDefinition legacyV1 = new BuffDefinition("legacy_atk", "旧攻击", BuffEffectType.GlobalAttackFlat, 4);

            // 统计总点数（含旧版 v1 与 null 兼容）
            IReadOnlyDictionary<BuffSeries, int> totals = BuffResonanceCalculator.CalculateSeriesPoints(
                new BuffDefinition[] { collapse1, collapse2Event, dualBastionOrbit, corrosion1, legacyV1, null });

            Assert.AreEqual(9, totals.Count);
            Assert.IsFalse(totals.ContainsKey(BuffSeries.None));
            Assert.AreEqual(3, totals[BuffSeries.Collapse]);
            Assert.AreEqual(1, totals[BuffSeries.Corrosion]);
            Assert.AreEqual(0, totals[BuffSeries.FrostMirror]);
            Assert.AreEqual(1, totals[BuffSeries.Bastion]);
            Assert.AreEqual(1, totals[BuffSeries.OrbitShift]);
            Assert.AreEqual(0, totals[BuffSeries.Resonance]);
            Assert.AreEqual(0, totals[BuffSeries.TwinStar]);
            Assert.AreEqual(0, totals[BuffSeries.Starfall]);
            Assert.AreEqual(0, totals[BuffSeries.Void]);
            Assert.AreEqual(0, BuffResonanceCalculator.GetSeriesPoint(totals, BuffSeries.None));

            // 商店融合 1：同系叠加 1 + 1 = 2
            IReadOnlyList<BuffSeriesPoint> same1Plus1 = BuffResonanceCalculator.MergeSeriesPoints(
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) });
            Assert.AreEqual(1, same1Plus1.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 2), same1Plus1[0]);

            // 商店融合 2：同系叠加 2 + 1 = 3
            IReadOnlyList<BuffSeriesPoint> same2Plus1 = BuffResonanceCalculator.MergeSeriesPoints(collapse2Event, collapse1);
            Assert.AreEqual(1, same2Plus1.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 3), same2Plus1[0]);

            // 商店融合 3：异系双保留（Collapse+1 + Corrosion+1）
            IReadOnlyList<BuffSeriesPoint> diffSeries = BuffResonanceCalculator.MergeSeriesPoints(collapse1, corrosion1);
            Assert.AreEqual(2, diffSeries.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 1), diffSeries[0]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Corrosion, 1), diffSeries[1]);

            // 商店融合 4：双系 + 双系混合叠加（同系相加、异系保留、按枚举顺序稳定输出）
            IReadOnlyList<BuffSeriesPoint> mixedMerge = BuffResonanceCalculator.MergeSeriesPoints(
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.OrbitShift, 1),
                    new BuffSeriesPoint(BuffSeries.FrostMirror, 1)
                },
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.FrostMirror, 1),
                    new BuffSeriesPoint(BuffSeries.Collapse, 1)
                });
            Assert.AreEqual(3, mixedMerge.Count);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.Collapse, 1), mixedMerge[0]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.FrostMirror, 2), mixedMerge[1]);
            Assert.AreEqual(new BuffSeriesPoint(BuffSeries.OrbitShift, 1), mixedMerge[2]);
            Assert.AreEqual(4, BuffResonanceCalculator.GetTotalPoints(mixedMerge));
        }
    }
}
