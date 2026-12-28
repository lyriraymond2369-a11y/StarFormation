using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T27.0 EditMode 验收测试：10 名敌人 JSON 升级为 Schema v2（敌我同源）。
    /// 1) 全部 10 名敌人 schemaVersion == 2，teamSide = Enemy 且不进入我方角色池；
    /// 2) passive.roleLayer 与 roleType 严格对应，element 非 None 且与磁盘数据一致；
    /// 3) 不含“大招·待实装”标记，customKeywords 为空，且全部词条通过 CharacterKeywordAuditor 审计。
    /// </summary>
    [TestFixture]
    public sealed class T270EnemySchemaV2Tests
    {
        private static readonly IReadOnlyDictionary<string, (RoleType Role, ElementType Element)> ExpectedEnemies =
            new Dictionary<string, (RoleType, ElementType)>(StringComparer.Ordinal)
            {
                { "S1_铁盾哨兵", (RoleType.Tank, ElementType.Geo) },
                { "S1_齿轮步兵", (RoleType.Balanced, ElementType.Anemo) },
                { "S1_星火射手", (RoleType.DPS, ElementType.Pyro) },
                { "S2_脉冲斥候", (RoleType.Speedster, ElementType.Electro) },
                { "S2_裂隙炮手", (RoleType.DPS, ElementType.Cryo) },
                { "S2_重甲卫士A", (RoleType.Tank, ElementType.Geo) },
                { "S2_重甲卫士B", (RoleType.Tank, ElementType.Geo) },
                { "S3_核心护盾A", (RoleType.Tank, ElementType.Geo) },
                { "S3_核心护盾B", (RoleType.Tank, ElementType.Hydro) },
                { "BOSS_九重齿轮主脑", (RoleType.Balanced, ElementType.Electro) }
            };

        private static string CharactersDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        private static CharacterDatabase LoadDiskDatabase()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), "Missing characters directory: " + CharactersDirectory);
            return CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
        }

        private static string ExpectedRoleLayer(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "【坦克被动】";
                case RoleType.DPS:
                    return "【主攻被动】";
                case RoleType.Speedster:
                    return "【速攻被动】";
                case RoleType.Balanced:
                    return "【均衡被动】";
                default:
                    Assert.Fail("Unexpected RoleType: " + roleType);
                    return string.Empty;
            }
        }

        [Test]
        public void AllTenEnemies_AreSchemaV2_WithAlignedRoleLayerAndNonNoneElement()
        {
            CharacterDatabase database = LoadDiskDatabase();

            Assert.AreEqual(10, ExpectedEnemies.Count, "Enemy schema v2 fixture must cover exactly 10 enemies.");

            foreach (KeyValuePair<string, (RoleType Role, ElementType Element)> entry in ExpectedEnemies)
            {
                string unitId = entry.Key;
                Assert.IsTrue(database.Contains(unitId), "Missing enemy JSON: " + unitId);
                CharacterProfileDto dto = database.GetDtoById(unitId);
                Assert.IsNotNull(dto, "Missing DTO for enemy: " + unitId);

                Assert.AreEqual(2, dto.SchemaVersion, unitId + " must be upgraded to schemaVersion 2.");
                Assert.AreEqual(TeamSide.Enemy, dto.TeamSide, unitId + " must belong to Enemy team.");
                Assert.IsFalse(dto.IsPlayerRoster, unitId + " must not be in player roster.");

                Assert.AreEqual(entry.Value.Role, dto.RoleType, unitId + " roleType mismatch.");
                Assert.AreEqual(entry.Value.Element, dto.Element, unitId + " element mismatch.");
                Assert.AreNotEqual(ElementType.None, dto.Element, unitId + " element must not be None.");

                Assert.IsNotNull(dto.Passive, unitId + " passive must not be null.");
                if (StringComparer.Ordinal.Equals(unitId, "BOSS_九重齿轮主脑"))
                {
                    Assert.AreEqual(
                        "【坦克被动】【boss特性】",
                        dto.Passive.RoleLayer,
                        unitId + " T39 passive.roleLayer must be 【坦克被动】【boss特性】.");
                }
                else
                {
                    Assert.AreEqual(
                        ExpectedRoleLayer(dto.RoleType),
                        dto.Passive.RoleLayer,
                        unitId + " passive.roleLayer must strictly match roleType " + dto.RoleType + ".");
                }
            }
        }

        [Test]
        public void AllTenEnemies_HaveNoPendingUltimateMarker_NoCustomKeywords_AndPassKeywordAudit()
        {
            CharacterDatabase database = LoadDiskDatabase();
            CharacterKeywordAuditor auditor = CharacterKeywordAuditor.Default;

            foreach (string unitId in ExpectedEnemies.Keys)
            {
                CharacterProfileDto dto = database.GetDtoById(unitId);
                Assert.IsNotNull(dto, "Missing DTO for enemy: " + unitId);

                Assert.IsFalse(
                    dto.Ultimate.Description.Contains("待实装"),
                    unitId + " ultimate description still contains pending marker: " + dto.Ultimate.Description);
                Assert.IsFalse(
                    dto.BasicAttack.Description.Contains("待实装"),
                    unitId + " basic attack description still contains pending marker.");
                Assert.IsFalse(
                    dto.Passive.PersistentLayer.Contains("待实装") || dto.Passive.TriggerLayer.Contains("待实装"),
                    unitId + " passive description still contains pending marker.");

                Assert.AreEqual(0, dto.CustomKeywords.Count, unitId + " customKeywords must be empty.");

                CharacterKeywordAuditReport report = auditor.AuditDefinition(dto.ToCharacterDefinition());
                Assert.IsFalse(report.HasErrors, unitId + " audit errors:\n" + report.FormatSummary());
                Assert.AreEqual(0, report.UnknownCount, unitId + " has unknown keyword tokens.");
                Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, unitId + " has forbidden symbols.");
            }
        }
    }
}
