using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Relic;
using StarGrid.Core.Serialization;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    public sealed class T301JsonReaderAndCatalogPipelineTests
    {
        private static string BuffsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Buffs");
        private static string RelicsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Relics");

        [TearDown]
        public void TearDown()
        {
            BuffCatalog.ResetDefault();
            RelicCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. SimpleJsonReader 核心解析与异常路径校验
        // ==================================================================

        [Test]
        public void SimpleJsonReader_ParsesValidObjectArrayNestingEscapesChineseNegativeAndDecimals()
        {
            const string json = @"{
                ""name"": ""星轨\u2605测试\""换行\n制表\t反斜杠\\"",
                ""negInt"": -42,
                ""decimal"": -3.1415,
                ""scientific"": 1.5e2,
                ""flagTrue"": true,
                ""flagFalse"": false,
                ""emptyNull"": null,
                ""rarity"": ""ThreeStar"",
                ""tags"": [""前排"", ""爆发""],
                ""nested"": {
                    ""level"": 3,
                    ""items"": [1, -2, 0.25]
                }
            }";

            Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, "sample.json");

            Assert.AreEqual("星轨\u2605测试\"换行\n制表\t反斜杠\\", SimpleJsonReader.RequireString(root, "name", "name", "sample.json"));
            Assert.AreEqual(-42, SimpleJsonReader.RequireInt(root, "negInt", "negInt", "sample.json"));
            Assert.AreEqual(-3.1415, SimpleJsonReader.RequireDouble(root, "decimal", "decimal", "sample.json"), 1e-9);
            Assert.AreEqual(150.0, SimpleJsonReader.OptionalDouble(root, "scientific", 0.0, "scientific", "sample.json"), 1e-9);
            Assert.IsTrue(SimpleJsonReader.OptionalBool(root, "flagTrue", false, "flagTrue", "sample.json"));
            Assert.IsFalse(SimpleJsonReader.OptionalBool(root, "flagFalse", true, "flagFalse", "sample.json"));
            Assert.IsNull(SimpleJsonReader.OptionalString(root, "emptyNull", null, "emptyNull", "sample.json"));
            Assert.AreEqual(RarityTier.ThreeStar, SimpleJsonReader.OptionalEnum(root, "rarity", RarityTier.OneStar, "rarity", "sample.json"));

            IReadOnlyList<string> tags = SimpleJsonReader.OptionalStringList(root, "tags", "tags", "sample.json");
            Assert.AreEqual(2, tags.Count);
            Assert.AreEqual("前排", tags[0]);
            Assert.AreEqual("爆发", tags[1]);

            Dictionary<string, object> nested = SimpleJsonReader.OptionalObject(root, "nested", "nested", "sample.json");
            Assert.IsNotNull(nested);
            Assert.AreEqual(3, SimpleJsonReader.OptionalInt(nested, "level", 0, "nested.level", "sample.json"));
            List<object> items = SimpleJsonReader.OptionalArray(nested, "items", "nested.items", "sample.json");
            Assert.IsNotNull(items);
            Assert.AreEqual(3, items.Count);

            object rawArray = SimpleJsonReader.ParseValue("[1, true, \"中文\"]", "array.json");
            Assert.IsInstanceOf<List<object>>(rawArray);
            Assert.AreEqual(3, ((List<object>)rawArray).Count);
        }

        [Test]
        public void SimpleJsonReader_InvalidJsonOrWrongFieldType_ThrowsJsonReadExceptionWithSourceAndFieldPath()
        {
            JsonReadException syntaxEx = Assert.Throws<JsonReadException>(
                () => SimpleJsonReader.ParseObject("{ \"a\": 1, }", "broken.json"));
            Assert.AreEqual("broken.json", syntaxEx.SourceName);
            Assert.AreEqual("$", syntaxEx.FieldPath);

            JsonReadException rootTypeEx = Assert.Throws<JsonReadException>(
                () => SimpleJsonReader.ParseObject("[1, 2, 3]", "not_object.json"));
            Assert.AreEqual("not_object.json", rootTypeEx.SourceName);
            Assert.AreEqual("$", rootTypeEx.FieldPath);

            Dictionary<string, object> obj = SimpleJsonReader.ParseObject("{\"count\": 3.5}", "field_err.json");
            JsonReadException fieldEx = Assert.Throws<JsonReadException>(
                () => SimpleJsonReader.RequireInt(obj, "count", "stats.count", "field_err.json"));
            Assert.AreEqual("field_err.json", fieldEx.SourceName);
            Assert.AreEqual("stats.count", fieldEx.FieldPath);
        }

        // ==================================================================
        // 2. Buffs/ 目录新版 v2 系列 Buff 加载、空目录安全加载与内存 v1 JSON 解析一致性校验
        // ==================================================================

        [Test]
        public void BuffDatabaseJsonLoader_HandlesClearedBuffsDirectorySafely_AndParsesInMemoryV1Json()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Expected Buffs directory to remain present: {BuffsDirectory}");

            IReadOnlyList<BuffDefinition> loaded = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                BuffsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Expected zero warnings when loading Buffs directory.");
            Assert.GreaterOrEqual(loaded.Count, 20, "T63 populated Collapse v2 Buff JSON files under Assets/Resources/Data/Buffs/.");
            for (int i = 0; i < loaded.Count; i++)
            {
                Assert.IsTrue(loaded[i].IsSeriesBuff, $"Legacy v1 Buff should not exist in disk Buffs/: {loaded[i].BuffId}");
            }

            string tempEmptyDir = Path.Combine(Path.GetTempPath(), "StarFormation_T301_EmptyBuffs_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempEmptyDir);
            try
            {
                IReadOnlyList<BuffDefinition> emptyLoaded = BuffDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                    tempEmptyDir,
                    out IReadOnlyList<string> emptyWarnings);
                Assert.AreEqual(0, emptyWarnings.Count);
                Assert.AreEqual(0, emptyLoaded.Count);
            }
            finally
            {
                if (Directory.Exists(tempEmptyDir))
                {
                    Directory.Delete(tempEmptyDir, recursive: true);
                }
            }

            const string inMemoryV1Json = @"{
                ""schemaVersion"": 1,
                ""buffId"": ""buff_mem_sample"",
                ""displayName"": ""内存测试增益"",
                ""effectType"": ""GlobalAttackFlat"",
                ""value"": 6,
                ""description"": ""全队获得 【攻击提升-6】"",
                ""category"": ""BaseStat"",
                ""scopeText"": ""全队"",
                ""maxStacks"": 3,
                ""triggerTag"": """",
                ""parameterCap"": 0,
                ""rarity"": ""OneStar""
            }";

            BuffDefinition parsed = BuffDatabaseJsonLoader.ParseBuffDefinitionWithDiagnostics(
                inMemoryV1Json,
                out IReadOnlyList<string> parseWarnings,
                "buff_mem_sample.json");

            Assert.AreEqual(0, parseWarnings.Count);
            Assert.AreEqual("buff_mem_sample", parsed.BuffId);
            Assert.AreEqual("内存测试增益", parsed.DisplayName);
            Assert.AreEqual(BuffEffectType.GlobalAttackFlat, parsed.EffectType);
            Assert.AreEqual(6.0, parsed.Value, 1e-9);
            Assert.AreEqual(BuffCategory.BaseStat, parsed.Category);
            Assert.AreEqual("全队", parsed.ScopeText);
            Assert.AreEqual(3, parsed.MaxStacks);
            Assert.AreEqual(RarityTier.OneStar, parsed.Rarity);
        }

        // ==================================================================
        // 3. Relics/ 目录 25 份 JSON 全量一致性校验（T50/T51 星级与叙事字段）
        // ==================================================================

        [Test]
        public void RelicDatabaseJsonLoader_LoadsAll25JsonFiles_MatchingBuiltInDefaultCatalog100Percent()
        {
            RelicCatalog loaded = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> warnings);

            RelicCatalog builtIn = RelicCatalog.CreateDefault();

            Assert.AreEqual(0, warnings.Count, "Expected zero warnings for built-in Relic JSON files.");
            Assert.AreEqual(32, builtIn.Count);
            Assert.AreEqual(builtIn.Count, loaded.Count);

            for (int i = 0; i < builtIn.All.Count; i++)
            {
                RelicDefinition expected = builtIn.All[i];
                Assert.IsTrue(loaded.TryGetById(expected.RelicId, out RelicDefinition actual),
                    $"Missing Relic JSON for '{expected.RelicId}'.");

                Assert.AreEqual(expected.DisplayName, actual.DisplayName, $"DisplayName mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.Rarity, actual.Rarity, $"Rarity mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.Star, actual.Star, $"Star mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.Description, actual.Description, $"Description mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.EffectTag, actual.EffectTag, $"EffectTag mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.LoreText, actual.LoreText, $"LoreText mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.LoreTag, actual.LoreTag, $"LoreTag mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.Faction, actual.Faction, $"Faction mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.OriginTag, actual.OriginTag, $"OriginTag mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.EventThreadId, actual.EventThreadId, $"EventThreadId mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.SpecialMechanismTag, actual.SpecialMechanismTag, $"SpecialMechanismTag mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.BossOnly, actual.BossOnly, $"BossOnly mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.EventOnly, actual.EventOnly, $"EventOnly mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.EasterEggOnly, actual.EasterEggOnly, $"EasterEggOnly mismatch on {expected.RelicId}");
                Assert.AreEqual(expected.TriggerEffects.Count, actual.TriggerEffects.Count, $"TriggerEffects count mismatch on {expected.RelicId}");
                for (int j = 0; j < expected.TriggerEffects.Count; j++)
                {
                    RelicEffectEntry expFx = expected.TriggerEffects[j];
                    RelicEffectEntry actFx = actual.TriggerEffects[j];
                    Assert.AreEqual(expFx.EffectId, actFx.EffectId, $"EffectId mismatch on {expected.RelicId}[{j}]");
                    Assert.AreEqual(expFx.Trigger, actFx.Trigger, $"Trigger mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.TargetScope, actFx.TargetScope, $"TargetScope mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.EffectType, actFx.EffectType, $"EffectType mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.KeywordToken, actFx.KeywordToken, $"KeywordToken mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.Value, actFx.Value, $"Value mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.RoundMin, actFx.RoundMin, $"RoundMin mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.RoundMax, actFx.RoundMax, $"RoundMax mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.RoundEquals, actFx.RoundEquals, $"RoundEquals mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.MaxTriggersPerRound, actFx.MaxTriggersPerRound, $"MaxTriggersPerRound mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.MaxTriggersPerBattle, actFx.MaxTriggersPerBattle, $"MaxTriggersPerBattle mismatch on {expected.RelicId}.{expFx.EffectId}");
                    Assert.AreEqual(expFx.TriggerSideFilter, actFx.TriggerSideFilter, $"TriggerSideFilter mismatch on {expected.RelicId}.{expFx.EffectId}");
                }

                StatBonus expBonus = expected.PassiveStatBonus;
                StatBonus actBonus = actual.PassiveStatBonus;
                Assert.AreEqual(expBonus.AttackFlat, actBonus.AttackFlat, $"AttackFlat mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.DefenseFlat, actBonus.DefenseFlat, $"DefenseFlat mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.SpeedPercent, actBonus.SpeedPercent, 1e-9, $"SpeedPercent mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.MaxHpPercent, actBonus.MaxHpPercent, 1e-9, $"MaxHpPercent mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.AttackPercent, actBonus.AttackPercent, 1e-9, $"AttackPercent mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.MaxHpFlat, actBonus.MaxHpFlat, $"MaxHpFlat mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.SpeedFlat, actBonus.SpeedFlat, $"SpeedFlat mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.DamageReductionFlat, actBonus.DamageReductionFlat, $"DamageReductionFlat mismatch on {expected.RelicId}");
                Assert.AreEqual(expBonus.ArmorPierceFlat, actBonus.ArmorPierceFlat, $"ArmorPierceFlat mismatch on {expected.RelicId}");
            }
        }

        // ==================================================================
        // 4. 异常拦截：重复 ID、非法枚举、maxStacks <= 0、U+25B6
        // ==================================================================

        [Test]
        public void BuffLoader_RejectsDuplicateIdInvalidEnumInvalidMaxStacksAndForbiddenChar()
        {
            const string validBuff = @"{
                ""buffId"": ""buff_dup"",
                ""displayName"": ""测试增益"",
                ""effectType"": ""GlobalAttackFlat"",
                ""value"": 5,
                ""description"": ""攻击 +5"",
                ""category"": ""BaseStat"",
                ""maxStacks"": 2,
                ""rarity"": ""OneStar""
            }";

            BuffDataValidationException dupEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.LoadFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("a.json", validBuff),
                    new KeyValuePair<string, string>("b.json", validBuff)
                }));
            Assert.AreEqual("b.json", dupEx.SourceName);
            Assert.AreEqual("buffId", dupEx.FieldPath);

            const string badEnum = @"{
                ""buffId"": ""buff_bad_enum"",
                ""displayName"": ""非法枚举"",
                ""effectType"": ""UnknownEffectType"",
                ""value"": 5,
                ""maxStacks"": 1
            }";
            Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseBuffDefinition(badEnum, "bad_enum.json"));

            const string zeroMaxStacks = @"{
                ""buffId"": ""buff_zero_stacks"",
                ""displayName"": ""零层上限"",
                ""effectType"": ""GlobalAttackFlat"",
                ""value"": 5,
                ""maxStacks"": 0
            }";
            BuffDataValidationException stackEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseBuffDefinition(zeroMaxStacks, "zero_stacks.json"));
            Assert.AreEqual("maxStacks", stackEx.FieldPath);

            string forbiddenCharBuff = @"{
                ""buffId"": ""buff_forbidden"",
                ""displayName"": ""禁字符测试"",
                ""effectType"": ""GlobalAttackFlat"",
                ""value"": 5,
                ""description"": ""全队攻击 " + "\u25B6" + @" +5"",
                ""maxStacks"": 1
            }";
            BuffDataValidationException charEx = Assert.Throws<BuffDataValidationException>(() =>
                BuffDatabaseJsonLoader.ParseBuffDefinition(forbiddenCharBuff, "forbidden.json"));
            Assert.AreEqual("description", charEx.FieldPath);
        }

        [Test]
        public void RelicLoader_RejectsDuplicateIdInvalidRarityAndForbiddenChar()
        {
            const string validRelic = @"{
                ""relicId"": ""relic_dup"",
                ""displayName"": ""测试遗物"",
                ""rarity"": ""TwoStar"",
                ""description"": ""开战时全队获得【攻击提升-2】。"",
                ""effectTag"": ""【攻击提升-2】""
            }";

            RelicDataValidationException dupEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.LoadFromNamedJsonTexts(new[]
                {
                    new KeyValuePair<string, string>("r1.json", validRelic),
                    new KeyValuePair<string, string>("r2.json", validRelic)
                }));
            Assert.AreEqual("r2.json", dupEx.SourceName);
            Assert.AreEqual("relicId", dupEx.FieldPath);

            const string badRarity = @"{
                ""relicId"": ""relic_bad_rarity"",
                ""displayName"": ""非法星级"",
                ""rarity"": ""FiveStar"",
                ""description"": ""描述"",
                ""effectTag"": ""标签""
            }";
            Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(badRarity, "bad_rarity.json"));

            string forbiddenCharRelic = @"{
                ""relicId"": ""relic_forbidden"",
                ""displayName"": ""禁字符遗物"",
                ""rarity"": ""ThreeStar"",
                ""description"": ""效果 " + "\u25B6" + @" 强化"",
                ""effectTag"": ""标签""
            }";
            RelicDataValidationException charEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(forbiddenCharRelic, "forbidden_relic.json"));
            Assert.AreEqual("description", charEx.FieldPath);
        }

        // ==================================================================
        // 5. SetDefault / ResetDefault 注入与恢复隔离
        // ==================================================================

        [Test]
        public void BuffCatalog_And_RelicCatalog_SetDefaultAndResetDefault_IsolateCorrectly()
        {
            Assert.IsFalse(BuffCatalog.HasInjectedDefault);
            Assert.AreEqual(18, BuffCatalog.CreateDefaultPool().Count);

            var customBuffPool = new[]
            {
                new BuffDefinition(
                    buffId: "buff_custom_test",
                    displayName: "自定义测试增益",
                    effectType: BuffEffectType.GlobalAttackFlat,
                    value: 99,
                    description: "测试用",
                    category: BuffCategory.BaseStat,
                    scopeText: "全队",
                    maxStacks: 1,
                    triggerTag: string.Empty,
                    rarity: RarityTier.ThreeStar)
            };

            BuffCatalog.SetDefaultPool(customBuffPool);
            Assert.IsTrue(BuffCatalog.HasInjectedDefault);
            Assert.AreEqual(1, BuffCatalog.CreateDefaultPool().Count);
            Assert.AreEqual("buff_custom_test", BuffCatalog.CreateDefaultPool()[0].BuffId);

            BuffCatalog.ResetDefault();
            Assert.IsFalse(BuffCatalog.HasInjectedDefault);
            Assert.AreEqual(18, BuffCatalog.CreateDefaultPool().Count);

            Assert.IsFalse(RelicCatalog.HasInjectedDefault);
            Assert.AreEqual(32, RelicCatalog.Default.Count);

            var customRelicCatalog = new RelicCatalog(new[]
            {
                new RelicDefinition(
                    relicId: "relic_custom_test",
                    displayName: "自定义测试遗物",
                    description: "测试用遗物描述",
                    effectTag: "【测试】",
                    rarity: RarityTier.ThreeStar)
            });

            RelicCatalog.SetDefault(customRelicCatalog);
            Assert.IsTrue(RelicCatalog.HasInjectedDefault);
            Assert.AreEqual(1, RelicCatalog.Default.Count);
            Assert.IsTrue(RelicCatalog.Default.TryGetById("relic_custom_test", out _));

            RelicCatalog.ResetDefault();
            Assert.IsFalse(RelicCatalog.HasInjectedDefault);
            Assert.AreEqual(32, RelicCatalog.Default.Count);
            Assert.IsFalse(RelicCatalog.Default.TryGetById("relic_custom_test", out _));
        }
    }
}
