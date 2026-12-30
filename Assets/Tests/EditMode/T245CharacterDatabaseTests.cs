using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T24.5b EditMode 验收测试：
    /// 1) Resources/Data/Characters/*.json 往返解析一致性，并与内置兜底默认角色数据库逐字段对齐（允许 T25.8 起以 JSON 形式新增的仅存档角色）；
    /// 2) 非法 JSON / 重复键 / 越界概率或倍率 / 重名专有词条的错误定位；
    /// 3) passive / 可选战斗属性为 null 或省略时按职业默认回退；
    /// 4) UnityJsonCharacterDatabaseProvider 从 Resources 加载全库并经 CharacterKeywordAuditor 审计零错误；
    /// 5) CharacterDatabase.SetDefault / ResetDefault 注入与测试隔离语义。
    /// </summary>
    [TestFixture]
    public sealed class T245CharacterDatabaseTests
    {
        private static string CharactersDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static string BuildJson(
            string unitId = "T245_Unit",
            string displayName = "T245 测试角色",
            string title = "T245 测试称号",
            string roleType = "DPS",
            string teamSide = "Player",
            bool? isPlayerRoster = null,
            string rarity = "OneStar",
            string element = "None",
            int maxHp = 100,
            int attack = 20,
            int defense = 10,
            int speed = 10,
            string basicAttackMultiplier = "1.0",
            string ultimateMultiplier = "1.0",
            string passiveJson = null,
            string critRate = "null",
            string critResist = "null",
            string blockRate = "null",
            string pierceRate = "null",
            string maxUltimatePoints = "null",
            string customKeywordsJson = "[]",
            bool includeOptionalFields = true)
        {
            var parts = new List<string>();

            if (includeOptionalFields)
            {
                parts.Add("  \"schemaVersion\": 1");
                if (teamSide != null)
                {
                    parts.Add($"  \"teamSide\": \"{teamSide}\"");
                }

                if (isPlayerRoster.HasValue)
                {
                    parts.Add($"  \"isPlayerRoster\": {(isPlayerRoster.Value ? "true" : "false")}");
                }
            }

            parts.Add($"  \"unitId\": \"{unitId}\"");
            parts.Add($"  \"displayName\": \"{displayName}\"");
            parts.Add($"  \"title\": \"{title}\"");
            parts.Add($"  \"roleType\": \"{roleType}\"");

            if (includeOptionalFields)
            {
                if (rarity != null)
                {
                    parts.Add($"  \"rarity\": \"{rarity}\"");
                }

                if (element != null)
                {
                    parts.Add($"  \"element\": \"{element}\"");
                }
            }

            parts.Add($"  \"maxHp\": {maxHp}");
            parts.Add($"  \"attack\": {attack}");
            parts.Add($"  \"defense\": {defense}");
            parts.Add($"  \"speed\": {speed}");
            parts.Add(
                "  \"basicAttack\": { \"name\": \"测试普攻\", \"description\": \"造成【伤害提升-10】。\", " +
                $"\"multiplier\": {basicAttackMultiplier} }}");
            parts.Add(
                "  \"ultimate\": { \"name\": \"测试大招\", \"description\": \"获得【护盾-100】。（大招·待实装）\", " +
                $"\"multiplier\": {ultimateMultiplier} }}");

            if (includeOptionalFields)
            {
                if (passiveJson != null)
                {
                    parts.Add($"  \"passive\": {passiveJson}");
                }

                parts.Add($"  \"critRate\": {critRate}");
                parts.Add($"  \"critResist\": {critResist}");
                parts.Add($"  \"blockRate\": {blockRate}");
                parts.Add($"  \"pierceRate\": {pierceRate}");
                parts.Add($"  \"maxUltimatePoints\": {maxUltimatePoints}");
                if (customKeywordsJson != null)
                {
                    parts.Add($"  \"customKeywords\": {customKeywordsJson}");
                }
            }

            return "{\n" + string.Join(",\n", parts) + "\n}";
        }

        private static CharacterProfileDto CreateDto(
            string unitId,
            string displayName,
            TeamSide teamSide,
            bool isPlayerRoster,
            RoleType roleType,
            RarityTier rarity,
            ElementType element)
        {
            return new CharacterProfileDto(
                unitId: unitId,
                displayName: displayName,
                title: "测试称号",
                roleType: roleType,
                rarity: rarity,
                maxHp: 100,
                attack: 20,
                defense: 10,
                speed: 10,
                basicAttack: new BasicAttackDto("测试普攻", "造成【伤害提升-10】。"),
                ultimate: new UltimateDto("测试大招", "获得【护盾-100】。（大招·待实装）"),
                passive: new PassiveLayersDto(
                    name: null,
                    roleLayer: null,
                    persistentLayer: "拥有【受伤降低-20】;",
                    triggerLayer: "回合开始时获得【护盾-100】;"),
                element: element,
                teamSide: teamSide,
                isPlayerRoster: isPlayerRoster);
        }

        private static void AssertDtoEqual(CharacterProfileDto expected, CharacterProfileDto actual)
        {
            Assert.IsNotNull(expected);
            Assert.IsNotNull(actual);

            // T25.7：内置库按当前 Schema v2 生成 DTO；磁盘上的旧 v1 JSON 允许缺省 effects 并保持 schemaVersion = 1
            Assert.GreaterOrEqual(actual.SchemaVersion, 1);
            Assert.LessOrEqual(actual.SchemaVersion, expected.SchemaVersion,
                "磁盘 JSON 的 schemaVersion 不应高于当前 Schema 版本。");
            Assert.AreEqual(expected.UnitId, actual.UnitId);
            Assert.AreEqual(expected.DisplayName, actual.DisplayName);
            Assert.AreEqual(expected.Title, actual.Title);
            Assert.AreEqual(expected.TeamSide, actual.TeamSide);
            Assert.AreEqual(expected.IsPlayerRoster, actual.IsPlayerRoster);
            Assert.AreEqual(expected.RoleType, actual.RoleType);
            Assert.AreEqual(expected.Rarity, actual.Rarity);
            Assert.AreEqual(expected.Element, actual.Element);
            Assert.AreEqual(expected.MaxHp, actual.MaxHp);
            Assert.AreEqual(expected.Attack, actual.Attack);
            Assert.AreEqual(expected.Defense, actual.Defense);
            Assert.AreEqual(expected.Speed, actual.Speed);

            Assert.AreEqual(expected.BasicAttack.Name, actual.BasicAttack.Name);
            Assert.AreEqual(expected.BasicAttack.Description, actual.BasicAttack.Description);
            Assert.AreEqual(expected.BasicAttack.Multiplier, actual.BasicAttack.Multiplier, 1e-12);
            Assert.AreEqual(expected.Ultimate.Name, actual.Ultimate.Name);
            Assert.AreEqual(expected.Ultimate.Description, actual.Ultimate.Description);
            Assert.AreEqual(expected.Ultimate.Multiplier, actual.Ultimate.Multiplier, 1e-12);

            Assert.IsNotNull(expected.Passive);
            Assert.IsNotNull(actual.Passive);
            Assert.AreEqual(expected.Passive.Name, actual.Passive.Name);
            Assert.AreEqual(expected.Passive.RoleLayer, actual.Passive.RoleLayer);
            Assert.AreEqual(expected.Passive.PersistentLayer, actual.Passive.PersistentLayer);
            Assert.AreEqual(expected.Passive.TriggerLayer, actual.Passive.TriggerLayer);

            Assert.AreEqual(expected.CritRate, actual.CritRate);
            Assert.AreEqual(expected.CritResist, actual.CritResist);
            Assert.AreEqual(expected.BlockRate, actual.BlockRate);
            Assert.AreEqual(expected.PierceRate, actual.PierceRate);
            Assert.AreEqual(expected.MaxUltimatePoints, actual.MaxUltimatePoints);

            Assert.AreEqual(expected.CustomKeywords.Count, actual.CustomKeywords.Count);
            for (int i = 0; i < expected.CustomKeywords.Count; i++)
            {
                Assert.AreEqual(expected.CustomKeywords[i].Name, actual.CustomKeywords[i].Name);
                Assert.AreEqual(expected.CustomKeywords[i].Description, actual.CustomKeywords[i].Description);
            }

            AssertEffectListsEqual(expected.Ultimate.Effects, actual.Ultimate.Effects, "ultimate");
            AssertEffectListsEqual(expected.Passive.Effects, actual.Passive.Effects, "passive");
            AssertEffectListsEqual(expected.Effects, actual.Effects, "root");
        }

        private static void AssertEffectListsEqual(
            IReadOnlyList<CharacterEffectEntryDto> expected,
            IReadOnlyList<CharacterEffectEntryDto> actual,
            string context)
        {
            Assert.IsNotNull(actual, context + " effects 不应为 null。");
            Assert.AreEqual(expected.Count, actual.Count, context + " effects 数量不一致。");
            for (int i = 0; i < expected.Count; i++)
            {
                CharacterEffectEntryDto e = expected[i];
                CharacterEffectEntryDto a = actual[i];
                Assert.AreEqual(e.Trigger, a.Trigger, $"{context}[{i}].trigger");
                Assert.AreEqual(e.Condition, a.Condition, $"{context}[{i}].condition");
                Assert.AreEqual(e.Target, a.Target, $"{context}[{i}].target");
                Assert.AreEqual(e.Effect, a.Effect, $"{context}[{i}].effect");
                Assert.AreEqual(e.Value, a.Value, $"{context}[{i}].value");
                Assert.AreEqual(e.Element, a.Element, $"{context}[{i}].element");
                Assert.AreEqual(e.Keywords.Count, a.Keywords.Count, $"{context}[{i}].keywords 数量");
                for (int k = 0; k < e.Keywords.Count; k++)
                {
                    Assert.AreEqual(e.Keywords[k], a.Keywords[k], $"{context}[{i}].keywords[{k}]");
                }
            }
        }

        // ==================================================================
        // Part 1: 全部 JSON 往返解析一致性
        // ==================================================================

        [Test]
        public void JsonDirectory_RoundTripsAllCharacterFiles_AndMatchesBuiltInDefault()
        {
            string directory = CharactersDirectory;
            Assert.IsTrue(Directory.Exists(directory), "Missing characters directory: " + directory);

            string[] files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
            Assert.Greater(files.Length, 0, "Expected character JSON files under Resources/Data/Characters.");

            CharacterDatabase diskDatabase = CharacterDatabaseJsonLoader.LoadFromDirectory(directory);
            CharacterDatabase builtInDatabase = CharacterDatabase.CreateBuiltInDefault();

            Assert.AreEqual(files.Length, diskDatabase.Count);
            Assert.GreaterOrEqual(diskDatabase.Count, builtInDatabase.Count,
                "Resources 磁盘角色应至少覆盖内置兜底默认角色。");

            IReadOnlyList<CharacterProfileDto> diskDtos = diskDatabase.AllDtos;
            CharacterKeywordAuditor auditor = CharacterKeywordAuditor.Default;
            for (int i = 0; i < diskDtos.Count; i++)
            {
                CharacterProfileDto dto = diskDtos[i];
                string expectedFileName = dto.UnitId + ".json";
                Assert.IsTrue(
                    File.Exists(Path.Combine(directory, expectedFileName)),
                    $"JSON file name must match unitId '{dto.UnitId}'.");

                CharacterProfileDto builtInDto = builtInDatabase.GetDtoById(dto.UnitId);
                if (builtInDto != null)
                {
                    // T27.0：10 名敌人磁盘 JSON 已升级为 Schema v2（对齐职业被动、元素与结构化 effects），
                    // 内置兜底快照保持 Core 零改动；敌人仅核对稳定身份字段，完整内容由下方往返与审计校验保障。
                    if (dto.TeamSide == TeamSide.Enemy && dto.SchemaVersion >= CharacterProfileDto.CurrentSchemaVersion)
                    {
                        Assert.AreEqual(builtInDto.UnitId, dto.UnitId);
                        Assert.AreEqual(builtInDto.DisplayName, dto.DisplayName);
                        Assert.AreEqual(builtInDto.TeamSide, dto.TeamSide);
                        Assert.AreEqual(builtInDto.IsPlayerRoster, dto.IsPlayerRoster);
                        Assert.AreEqual(builtInDto.RoleType, dto.RoleType);
                        Assert.AreEqual(builtInDto.Rarity, dto.Rarity);
                        Assert.IsFalse(dto.IsPlayerRoster, "Enemy Schema v2 JSON must not belong to player roster.");
                    }
                    else
                    {
                        AssertDtoEqual(builtInDto, dto);
                    }
                }
                else
                {
                    // T25.8：Resources 允许新增仅以 JSON 形式登记的我方角色（如 寂灭_时空）；
                    // T84：Resources 同时允许新增仅以 JSON 形式登记的敌方/Boss（不进入我方角色池），
                    // 内置兜底快照仍保留 18 名历史角色；新增角色通过下方往返与词条审计校验。
                    if (dto.TeamSide == TeamSide.Enemy)
                    {
                        Assert.IsFalse(
                            dto.IsPlayerRoster,
                            "Disk-only enemy must not belong to player roster: " + dto.UnitId);
                    }
                    else
                    {
                        Assert.IsTrue(
                            dto.IsPlayerRoster,
                            "Disk-only character must belong to player roster: " + dto.UnitId);
                    }
                }

                CharacterKeywordAuditReport auditReport = auditor.AuditDefinition(dto.ToCharacterDefinition());
                Assert.IsFalse(
                    auditReport.HasErrors,
                    "Audit errors for " + dto.UnitId + ":\n" + auditReport.FormatSummary());
                Assert.AreEqual(0, auditReport.UnknownCount, "Unknown keyword tokens for " + dto.UnitId);
                Assert.AreEqual(0, auditReport.ForbiddenSymbolWarnings.Count, "Forbidden symbols for " + dto.UnitId);

                // ToJson -> ParseProfileDto -> ToJson 往返一致性
                string exportedJson = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
                CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(
                    exportedJson,
                    dto.UnitId + ".roundtrip.json");
                AssertDtoEqual(dto, reparsed);
                Assert.AreEqual(exportedJson, CharacterDatabaseJsonLoader.ToJson(reparsed, indented: true));
            }

            foreach (CharacterDefinition builtInDef in builtInDatabase.GetAll())
            {
                Assert.IsTrue(
                    diskDatabase.Contains(builtInDef.UnitId),
                    "Built-in default character missing on disk: " + builtInDef.UnitId);
            }
        }

        // ==================================================================
        // Part 2: 非法 JSON / 重复键 / 越界概率或倍率 / 重名专有词条
        // ==================================================================

        [Test]
        public void JsonLoader_RejectsInvalidJsonAndDuplicateKeys()
        {
            string[] invalidInputs =
            {
                null,
                string.Empty,
                "   ",
                "{",
                "{ \"unitId\": }",
                "not json",
                "[]",
                "null",
                "{}"
            };

            for (int i = 0; i < invalidInputs.Length; i++)
            {
                string invalid = invalidInputs[i];
                Assert.Throws<CharacterDataValidationException>(
                    () => CharacterDatabaseJsonLoader.ParseProfileDto(invalid, "invalid-" + i + ".json"),
                    "Invalid JSON must be rejected: " + (invalid ?? "<null>"));
            }

            CharacterDataValidationException duplicateKeyException = Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    "{ \"unitId\": \"DUP_A\", \"unitId\": \"DUP_B\" }",
                    "duplicate-key.json"));
            Assert.AreEqual("unitId", duplicateKeyException.FieldPath);
            Assert.AreEqual("duplicate-key.json", duplicateKeyException.SourceName);
            StringAssert.Contains("Duplicate JSON property", duplicateKeyException.Message);

            Assert.IsFalse(CharacterDatabaseJsonLoader.TryParseProfileDto(
                "{ broken",
                out CharacterProfileDto parsed,
                out string error,
                "broken.json"));
            Assert.IsNull(parsed);
            Assert.IsNotEmpty(error);

            var namedTexts = new[]
            {
                new KeyValuePair<string, string>("broken-named.json", "{ broken")
            };
            CharacterDataValidationException namedException = Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts));
            Assert.AreEqual("broken-named.json", namedException.SourceName);
        }

        [Test]
        public void JsonLoader_RejectsOutOfRangeProbabilityAndMultiplier()
        {
            string baseline = BuildJson();

            string[] probabilityFields = { "critRate", "critResist", "blockRate", "pierceRate" };
            foreach (string field in probabilityFields)
            {
                string tooHigh = baseline.Replace($"\"{field}\": null", $"\"{field}\": 1.5");
                Assert.AreNotEqual(baseline, tooHigh);
                Assert.Throws<CharacterDataValidationException>(
                    () => CharacterDatabaseJsonLoader.ParseProfileDto(tooHigh, field + "-high.json"),
                    "Probability above 1.0 must be rejected: " + field);

                string negative = baseline.Replace($"\"{field}\": null", $"\"{field}\": -0.01");
                Assert.Throws<CharacterDataValidationException>(
                    () => CharacterDatabaseJsonLoader.ParseProfileDto(negative, field + "-negative.json"),
                    "Negative probability must be rejected: " + field);
            }

            Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    BuildJson(basicAttackMultiplier: "-0.5"),
                    "negative-basic-multiplier.json"));
            Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    BuildJson(ultimateMultiplier: "-1"),
                    "negative-ultimate-multiplier.json"));
            Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    BuildJson(maxUltimatePoints: "0"),
                    "invalid-max-ultimate-points.json"));
        }

        [Test]
        public void JsonLoader_RejectsDuplicateCustomKeywordsAndDatabaseKeys()
        {
            const string duplicateCustomKeywords =
                "[{ \"name\": \"测试专有\", \"description\": \"造成【伤害提升-10】。\" }, " +
                "{ \"name\": \"测试专有\", \"description\": \"获得【护盾-100】。\" }]";
            CharacterDataValidationException duplicateKeywordException = Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    BuildJson(customKeywordsJson: duplicateCustomKeywords),
                    "duplicate-custom-keyword.json"));
            Assert.IsNotEmpty(duplicateKeywordException.Message);

            const string conflictingGlobalKeyword =
                "[{ \"name\": \"伤害提升\", \"description\": \"重复占用全局词条名。\" }]";
            Assert.Throws<CharacterDataValidationException>(
                () => CharacterDatabaseJsonLoader.ParseProfileDto(
                    BuildJson(customKeywordsJson: conflictingGlobalKeyword),
                    "global-keyword-collision.json"));

            string first = BuildJson(unitId: "T245_DUP_ID", displayName: "唯一显示名甲");
            string second = BuildJson(unitId: "T245_DUP_ID", displayName: "唯一显示名乙");
            Assert.Throws<ArgumentException>(
                () => CharacterDatabaseJsonLoader.LoadFromJsonTexts(new[] { first, second }),
                "Duplicate UnitId across JSON texts must be rejected.");

            string third = BuildJson(unitId: "T245_OTHER_ID", displayName: "唯一显示名甲");
            Assert.Throws<ArgumentException>(
                () => CharacterDatabaseJsonLoader.LoadFromJsonTexts(new[] { first, third }),
                "Duplicate DisplayName across JSON texts must be rejected.");

            Assert.Throws<ArgumentNullException>(() => new CharacterDatabase(null));
            Assert.Throws<ArgumentException>(
                () => new CharacterDatabase(new CharacterProfileDto[] { null }));
        }

        // ==================================================================
        // Part 3: null / 省略字段的职业默认回退语义
        // ==================================================================

        [Test]
        public void JsonLoader_NullAndOmittedFields_FallBackToRoleDefaults()
        {
            foreach (RoleType role in Enum.GetValues(typeof(RoleType)).Cast<RoleType>())
            {
                string json = BuildJson(
                    unitId: "T245_NULL_" + role,
                    displayName: "空字段回退·" + role,
                    roleType: role.ToString());

                CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(json, role + ".json");
                Assert.AreEqual(TeamSide.Player, dto.TeamSide);
                Assert.IsTrue(dto.IsPlayerRoster, "Player teamSide defaults IsPlayerRoster to true.");
                Assert.AreEqual(RarityTier.OneStar, dto.Rarity);
                Assert.AreEqual(ElementType.None, dto.Element);
                Assert.IsNull(dto.CritRate);
                Assert.IsNull(dto.CritResist);
                Assert.IsNull(dto.BlockRate);
                Assert.IsNull(dto.PierceRate);
                Assert.IsNull(dto.MaxUltimatePoints);
                Assert.AreEqual(0, dto.CustomKeywords.Count);
                Assert.AreEqual(1.0, dto.BasicAttack.Multiplier, 1e-12);
                Assert.AreEqual(1.0, dto.Ultimate.Multiplier, 1e-12);

                CharacterDefinition definition = dto.ToCharacterDefinition();
                Assert.AreEqual(CharacterDefinition.GetDefaultRolePassiveName(role), definition.PassiveName);
                Assert.AreEqual(CharacterDefinition.GetDefaultRolePassiveLayerText(role), definition.PassiveRoleLayer);
                Assert.AreEqual(string.Empty, definition.PassivePersistentLayer);
                Assert.AreEqual(string.Empty, definition.PassiveTriggerLayer);
                Assert.IsNull(definition.CritRate);
                Assert.IsNull(definition.CritResist);
                Assert.IsNull(definition.BlockRate);
                Assert.IsNull(definition.PierceRate);
                Assert.IsNull(definition.MaxUltimatePoints);

                UnitTemplate template = definition.ToUnitTemplate();
                Assert.IsNull(template.CritRate);
                Assert.IsNull(template.CritResist);
                Assert.IsNull(template.BlockRate);
                Assert.IsNull(template.PierceRate);
                Assert.IsNull(template.MaxUltimatePoints);

                CharacterBase unit = CharacterBase.FromTemplate(
                    template,
                    TeamSide.Player,
                    slotIndex: 1,
                    randomSource: new SeededRandomSource(2026));
                Assert.AreEqual(CharacterBase.GetDefaultCritRate(role), unit.CritRate, 1e-12);
                Assert.AreEqual(CharacterBase.GetDefaultCritResist(role), unit.CritResist, 1e-12);
                Assert.AreEqual(CharacterBase.GetDefaultBlockRate(role), unit.BlockRate, 1e-12);
                Assert.AreEqual(CharacterBase.GetDefaultPierceRate(role), unit.PierceRate, 1e-12);
                Assert.AreEqual(CharacterBase.GetDefaultMaxUltimatePoints(role), unit.MaxUltimatePoints);
            }

            // 仅提供必填字段：schemaVersion / teamSide / isPlayerRoster / rarity / element / passive 等全部省略
            string minimalJson = BuildJson(
                unitId: "T245_MINIMAL",
                displayName: "最小必填角色",
                title: "最小必填",
                roleType: "Balanced",
                includeOptionalFields: false);
            CharacterProfileDto minimalDto = CharacterDatabaseJsonLoader.ParseProfileDto(minimalJson, "minimal.json");
            Assert.AreEqual(CharacterProfileDto.CurrentSchemaVersion, minimalDto.SchemaVersion);
            Assert.AreEqual(TeamSide.Player, minimalDto.TeamSide);
            Assert.IsTrue(minimalDto.IsPlayerRoster);
            Assert.AreEqual(RarityTier.OneStar, minimalDto.Rarity);
            Assert.AreEqual(ElementType.None, minimalDto.Element);
            CharacterDefinition minimalDefinition = minimalDto.ToCharacterDefinition();
            Assert.AreEqual(
                CharacterDefinition.GetDefaultRolePassiveName(RoleType.Balanced),
                minimalDefinition.PassiveName);
            Assert.AreEqual(
                CharacterDefinition.GetDefaultRolePassiveLayerText(RoleType.Balanced),
                minimalDefinition.PassiveRoleLayer);

            // teamSide = Enemy 且省略 isPlayerRoster 时按默认语义不进入我方角色池
            string enemyJson = BuildJson(
                unitId: "T245_ENEMY_DEFAULT",
                displayName: "敌方默认角色",
                teamSide: "Enemy",
                isPlayerRoster: null);
            CharacterProfileDto enemyDto = CharacterDatabaseJsonLoader.ParseProfileDto(enemyJson, "enemy-default.json");
            Assert.AreEqual(TeamSide.Enemy, enemyDto.TeamSide);
            Assert.IsFalse(enemyDto.IsPlayerRoster);
        }

        // ==================================================================
        // Part 4: UnityJsonCharacterDatabaseProvider + 词条审计
        // ==================================================================

        [Test]
        public void UnityJsonProvider_LoadsAllResourcesCharacters_AndAuditorReportsZeroErrors()
        {
            Assert.IsTrue(
                UnityJsonCharacterDatabaseProvider.TryLoadFromResources(out CharacterDatabase db, out string error),
                "Failed to load characters from Resources: " + error);
            Assert.IsNotNull(db);
            Assert.AreEqual(string.Empty, error);

            string[] files = Directory.GetFiles(CharactersDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Assert.AreEqual(files.Length, db.Count);
            CharacterDatabase builtInDatabase = CharacterDatabase.CreateBuiltInDefault();
            Assert.GreaterOrEqual(db.Count, builtInDatabase.Count,
                "Resources 磁盘角色应至少覆盖内置兜底默认角色。");
            foreach (CharacterDefinition builtInDefinition in builtInDatabase.GetAll())
            {
                Assert.IsTrue(
                    db.Contains(builtInDefinition.UnitId),
                    "Resources 磁盘缺少内置兜底角色：" + builtInDefinition.UnitId);
            }

            CharacterKeywordAuditor auditor = CharacterKeywordAuditor.Default;
            foreach (CharacterDefinition definition in db.GetAll())
            {
                CharacterKeywordAuditReport report = auditor.AuditDefinition(definition);
                Assert.IsFalse(report.HasErrors, "Audit errors for " + definition.UnitId + ":\n" + report.FormatSummary());
                Assert.AreEqual(0, report.UnknownCount, "Unknown keyword tokens for " + definition.UnitId);
                Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, "Forbidden symbols for " + definition.UnitId);
            }

            CharacterTemplateCatalog templateCatalog = CharacterTemplateCatalog.FromDatabase(db);
            Assert.AreEqual(db.GetTemplates().Count, templateCatalog.Count);

            IReadOnlyList<CharacterKeywordAuditReport> catalogReports = auditor.AuditCatalog(templateCatalog);
            Assert.AreEqual(templateCatalog.Count, catalogReports.Count);
            for (int i = 0; i < catalogReports.Count; i++)
            {
                CharacterKeywordAuditReport report = catalogReports[i];
                Assert.IsFalse(report.HasErrors, "Catalog audit errors for " + report.UnitId + ":\n" + report.FormatSummary());
                Assert.AreEqual(0, report.UnknownCount, "Catalog unknown keyword tokens for " + report.UnitId);
            }

            Assert.IsFalse(
                UnityJsonCharacterDatabaseProvider.TryLoadFromResources(
                    out CharacterDatabase missing,
                    out string missingError,
                    "Data/Characters_NotExists"),
                "Missing Resources folder should fail gracefully.");
            Assert.IsNull(missing);
            Assert.IsNotEmpty(missingError);
        }

        // ==================================================================
        // Part 5: CharacterDatabase 查询与 SetDefault / ResetDefault 注入隔离
        // ==================================================================

        [Test]
        public void Database_Queries_TrimOrdinalAndExposeReadOnlySnapshots()
        {
            CharacterProfileDto player = CreateDto(
                "T245_QueryPlayer",
                "查询角色甲",
                TeamSide.Player,
                isPlayerRoster: true,
                RoleType.Tank,
                RarityTier.TwoStar,
                ElementType.Pyro);
            CharacterProfileDto enemy = CreateDto(
                "T245_QueryEnemy",
                "查询角色乙",
                TeamSide.Enemy,
                isPlayerRoster: false,
                RoleType.DPS,
                RarityTier.OneStar,
                ElementType.None);

            var database = new CharacterDatabase(new[] { player, enemy });

            Assert.AreEqual(2, database.Count);
            Assert.AreEqual(1, database.PlayerRosterCount);
            CollectionAssert.AreEqual(new[] { "T245_QueryPlayer" }, database.PlayerRosterUnitIds.ToArray());

            Assert.IsTrue(database.Contains("  T245_QueryPlayer  "));
            Assert.IsFalse(database.Contains("t245_queryplayer"));
            Assert.IsFalse(database.Contains(null));
            Assert.IsFalse(database.Contains("   "));

            Assert.AreEqual("查询角色甲", database.GetById("  T245_QueryPlayer  ").DisplayName);
            Assert.IsNull(database.GetById("t245_queryplayer"));
            Assert.IsNull(database.GetById(null));
            Assert.IsNull(database.GetById("   "));
            Assert.IsTrue(database.TryGetById(" T245_QueryEnemy ", out CharacterDefinition found));
            Assert.AreEqual("查询角色乙", found.DisplayName);

            Assert.AreEqual(1, database.GetTemplates().Count);
            Assert.AreEqual("T245_QueryPlayer", database.GetTemplates()[0].UnitId);
            Assert.AreEqual(1, database.GetByRarity(RarityTier.TwoStar).Count);
            Assert.AreEqual(0, database.GetByRarity(RarityTier.ThreeStar).Count);
            Assert.AreEqual(1, database.GetPlayerDefinitions().Count);
            IReadOnlyDictionary<string, CharacterProfile> profileMap = database.CreateProfileMap();
            Assert.AreEqual(2, profileMap.Count);
            Assert.IsTrue(profileMap.ContainsKey("T245_QueryPlayer"));
            Assert.IsTrue(profileMap.ContainsKey("T245_QueryEnemy"));
        }

        [Test]
        public void DefaultInjection_SetDefaultAndResetDefault_IsolatesDatabaseAndCatalogs()
        {
            CharacterDatabase.ResetDefault();
            try
            {
                Assert.IsFalse(CharacterDatabase.HasInjectedDefault);
                int builtInProfileCount = CharacterDatabase.CreateBuiltInDefault().Count;
                int builtInTemplateCount = CharacterTemplateCatalog.Default.Count;
                Assert.Greater(builtInProfileCount, 0);
                Assert.Greater(builtInTemplateCount, 0);
                Assert.AreEqual(builtInProfileCount, CharacterDatabase.Default.Count);
                Assert.AreEqual(builtInProfileCount, CharacterProfileCatalog.Default.ProfilesByUnitId.Count);

                CharacterProfileDto injectedPlayer = CreateDto(
                    "T245_InjectPlayer",
                    "注入角色甲",
                    TeamSide.Player,
                    isPlayerRoster: true,
                    RoleType.Tank,
                    RarityTier.TwoStar,
                    ElementType.Pyro);
                CharacterProfileDto injectedEnemy = CreateDto(
                    "T245_InjectEnemy",
                    "注入角色乙",
                    TeamSide.Enemy,
                    isPlayerRoster: false,
                    RoleType.DPS,
                    RarityTier.OneStar,
                    ElementType.None);
                var customDatabase = new CharacterDatabase(new[] { injectedPlayer, injectedEnemy });

                CharacterDatabase.SetDefault(customDatabase);

                Assert.IsTrue(CharacterDatabase.HasInjectedDefault);
                Assert.AreSame(customDatabase, CharacterDatabase.Default);
                Assert.AreEqual(2, CharacterDatabase.Default.Count);
                Assert.AreEqual(1, CharacterDatabase.Default.GetTemplates().Count);
                Assert.AreEqual(1, CharacterDatabase.Default.GetByRarity(RarityTier.TwoStar).Count);

                Assert.AreEqual(2, CharacterProfileCatalog.Default.ProfilesByUnitId.Count);
                Assert.IsTrue(CharacterProfileCatalog.Default.ProfilesByUnitId.ContainsKey("T245_InjectPlayer"));
                Assert.IsTrue(CharacterProfileCatalog.Default.ProfilesByUnitId.ContainsKey("T245_InjectEnemy"));
                CollectionAssert.AreEqual(
                    new[] { "T245_InjectPlayer" },
                    CharacterProfileCatalog.Default.PlayerRosterUnitIds.ToArray());
                Assert.AreEqual(1, CharacterTemplateCatalog.Default.Count);
                Assert.AreEqual("T245_InjectPlayer", CharacterTemplateCatalog.Default.All[0].UnitId);

                // CreateDefault 入口也必须尊重当前注入源
                Assert.AreEqual(2, CharacterProfileCatalog.CreateDefault().ProfilesByUnitId.Count);
                Assert.AreEqual(1, CharacterProfileCatalog.CreateDefault().PlayerRosterUnitIds.Count);
                Assert.AreEqual(1, CharacterTemplateCatalog.CreateDefault().Count);

                Assert.Throws<ArgumentNullException>(() => CharacterDatabase.SetDefault(null));

                CharacterDatabase.ResetDefault();
                Assert.IsFalse(CharacterDatabase.HasInjectedDefault);
                Assert.AreEqual(builtInProfileCount, CharacterDatabase.Default.Count);
                Assert.AreEqual(builtInProfileCount, CharacterProfileCatalog.Default.ProfilesByUnitId.Count);
                Assert.AreEqual(builtInTemplateCount, CharacterTemplateCatalog.Default.Count);
                Assert.IsFalse(CharacterProfileCatalog.Default.ProfilesByUnitId.ContainsKey("T245_InjectPlayer"));
                Assert.IsFalse(CharacterTemplateCatalog.Default.TryGetDefinition("T245_InjectPlayer", out _));

                // TryInstallFromResources 通过 SetDefault 注入全库，并在 ResetDefault 后恢复内置基准
                Assert.IsTrue(
                    UnityJsonCharacterDatabaseProvider.TryInstallFromResources(out CharacterDatabase installed, out string installError),
                    "TryInstallFromResources failed: " + installError);
                Assert.IsTrue(CharacterDatabase.HasInjectedDefault);
                Assert.AreSame(installed, CharacterDatabase.Default);
                int diskProfileCount = Directory.GetFiles(CharactersDirectory, "*.json", SearchOption.TopDirectoryOnly).Length;
                int diskTemplateCount = installed.GetTemplates().Count;
                Assert.GreaterOrEqual(diskProfileCount, builtInProfileCount);
                Assert.GreaterOrEqual(diskTemplateCount, builtInTemplateCount);
                Assert.AreEqual(diskProfileCount, CharacterDatabase.Default.Count);
                Assert.AreEqual(diskTemplateCount, CharacterDatabase.Default.GetTemplates().Count);
                Assert.AreEqual(diskProfileCount, CharacterProfileCatalog.Default.ProfilesByUnitId.Count);
                Assert.AreEqual(diskTemplateCount, CharacterTemplateCatalog.Default.Count);
            }
            finally
            {
                CharacterDatabase.ResetDefault();
            }

            Assert.IsFalse(CharacterDatabase.HasInjectedDefault);
        }
    }
}
