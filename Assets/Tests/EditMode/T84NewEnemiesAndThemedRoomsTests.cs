using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T84 EditMode 验收测试：10 名新敌方/Boss + 10 份风格化房间 + Act 1 维修甬道接入。
    /// 1) 批量加载 10 份新敌方 JSON：词条审计零错误、普攻零【元素附着】、稀有度 3 Boss=3★ / 3 Elite=2★ / 4 Mob=1★；
    /// 2) 10 份新房间 JSON 通过 RoomDatabaseJsonLoader 严格解析、enemyUnitId 100% 命中 Characters/、Boss 房层数为 L20；
    /// 3) StageDatabaseJsonLoader.ValidateAgainstRoomDatabase 对 MAP_DEFAULT_ACT1（L1-L20）零悬空引用、零断层。
    /// </summary>
    [TestFixture]
    public sealed class T84NewEnemiesAndThemedRoomsTests
    {
        private static string DataDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data");

        private static string CharactersDirectory => Path.Combine(DataDirectory, "Characters");

        private static string RoomsDirectory => Path.Combine(DataDirectory, "Rooms");

        private static string StagesDirectory => Path.Combine(DataDirectory, "Stages");

        private static readonly (string UnitId, RarityTier Rarity)[] ExpectedNewEnemies =
        {
            ("BOSS_岁差赤道仪", RarityTier.ThreeStar),
            ("BOSS_脉冲裂隙核", RarityTier.ThreeStar),
            ("BOSS_白矮霜冕体", RarityTier.ThreeStar),
            ("S2_类星重炮", RarityTier.TwoStar),
            ("S2_双星织网者", RarityTier.TwoStar),
            ("S3_日冕裁定官", RarityTier.TwoStar),
            ("S1_折光浮标", RarityTier.OneStar),
            ("S1_蚀轨焊机", RarityTier.OneStar),
            ("S2_星尘孢子体", RarityTier.OneStar),
            ("S2_赤道测距仪", RarityTier.OneStar)
        };

        private static readonly (string RelativePath, MapNodeType NodeType, string RoomId)[] ExpectedNewRooms =
        {
            (Path.Combine("Boss", "ROOM_BOSS_冻结星环.json"), MapNodeType.Boss, "ROOM_BOSS_冻结星环"),
            (Path.Combine("Boss", "ROOM_BOSS_寂静观测台.json"), MapNodeType.Boss, "ROOM_BOSS_寂静观测台"),
            (Path.Combine("Boss", "ROOM_BOSS_裂隙核心.json"), MapNodeType.Boss, "ROOM_BOSS_裂隙核心"),
            (Path.Combine("Battle", "ROOM_BTL_S1_维修甬道.json"), MapNodeType.Battle, "ROOM_BTL_S1_维修甬道"),
            (Path.Combine("Battle", "ROOM_BTL_S2_孢子暗流.json"), MapNodeType.Battle, "ROOM_BTL_S2_孢子暗流"),
            (Path.Combine("Battle", "ROOM_BTL_S2_赤道外环.json"), MapNodeType.Battle, "ROOM_BTL_S2_赤道外环"),
            (Path.Combine("Battle", "ROOM_BTL_S3_折光冰阵.json"), MapNodeType.Battle, "ROOM_BTL_S3_折光冰阵"),
            (Path.Combine("Elite", "ROOM_ELT_S2_类星炮阵.json"), MapNodeType.Elite, "ROOM_ELT_S2_类星炮阵"),
            (Path.Combine("Elite", "ROOM_ELT_S2_裁定哨列.json"), MapNodeType.Elite, "ROOM_ELT_S2_裁定哨列"),
            (Path.Combine("Elite", "ROOM_ELT_S3_双星霜冕.json"), MapNodeType.Elite, "ROOM_ELT_S3_双星霜冕")
        };

        private static string ReadMetaGuidAndAssertValid(string assetPath, HashSet<string> seenGuids)
        {
            string metaPath = assetPath + ".meta";
            Assert.IsTrue(File.Exists(metaPath), "缺少 Unity .meta：" + metaPath);

            string meta = File.ReadAllText(metaPath, Encoding.UTF8);
            StringAssert.Contains("fileFormatVersion: 2", meta, ".meta 缺少 fileFormatVersion：" + metaPath);
            string guid = meta
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("guid:", StringComparison.Ordinal))
                .Select(line => line.Substring("guid:".Length).Trim())
                .FirstOrDefault();
            Assert.IsFalse(string.IsNullOrEmpty(guid), ".meta 缺少 guid：" + metaPath);
            Assert.IsTrue(seenGuids.Add(guid), "新增资源 .meta guid 重复：" + metaPath);
            return guid;
        }

        // ==================================================================
        // Part 1: 10 名新敌方/Boss JSON 批量校验
        // ==================================================================

        [Test]
        public void NewEnemiesAndBosses_TenJsonFiles_PassAuditWithExpectedRarityAndNoBasicAttackAttachment()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), "Missing characters directory: " + CharactersDirectory);

            CharacterDatabase diskDatabase = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            CharacterKeywordAuditor auditor = CharacterKeywordAuditor.Default;
            var seenGuids = new HashSet<string>(StringComparer.Ordinal);
            int threeStarCount = 0;
            int twoStarCount = 0;
            int oneStarCount = 0;

            foreach (var item in ExpectedNewEnemies)
            {
                string jsonPath = Path.Combine(CharactersDirectory, item.UnitId + ".json");
                Assert.IsTrue(File.Exists(jsonPath), "缺少新增敌方 JSON：" + jsonPath);
                ReadMetaGuidAndAssertValid(jsonPath, seenGuids);

                string text = File.ReadAllText(jsonPath, Encoding.UTF8);
                Assert.IsFalse(text.Contains("\u25B6"), "JSON 不应包含禁用符号 U+25B6：" + item.UnitId);

                CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(text, item.UnitId + ".json");
                Assert.AreEqual(item.UnitId, dto.UnitId);
                Assert.AreEqual(TeamSide.Enemy, dto.TeamSide, "新敌方必须属于 Enemy 阵营：" + item.UnitId);
                Assert.IsFalse(dto.IsPlayerRoster, "新敌方不得进入我方角色池：" + item.UnitId);
                Assert.AreEqual(item.Rarity, dto.Rarity, "新敌方稀有度不符合档位：" + item.UnitId);

                // 普攻零【元素附着】：无结构化普攻效果且描述不含【元素附着】
                Assert.IsNotNull(dto.BasicAttack);
                Assert.AreEqual(
                    0,
                    dto.BasicAttack.Effects.Count,
                    "新敌方普攻不应配置结构化效果：" + item.UnitId);
                Assert.IsFalse(
                    (dto.BasicAttack.Description ?? string.Empty).Contains("元素附着"),
                    "新敌方普攻描述不应含【元素附着】：" + item.UnitId);

                CharacterDefinition definition = dto.ToCharacterDefinition();
                CharacterKeywordAuditReport report = auditor.AuditDefinition(definition);
                string summary = report.FormatSummary();
                Assert.IsFalse(report.HasErrors, "词条审计存在错误：" + item.UnitId + "\n" + summary);
                Assert.AreEqual(0, report.UnknownCount, "词条审计存在未知令牌：" + item.UnitId + "\n" + summary);
                Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, "词条审计存在禁用符号：" + item.UnitId);

                // 目录加载必须包含该角色且档位一致
                Assert.IsTrue(diskDatabase.Contains(item.UnitId), "目录加载缺少新增敌方：" + item.UnitId);
                Assert.AreEqual(item.Rarity, diskDatabase.GetById(item.UnitId).Rarity, "目录加载稀有度不一致：" + item.UnitId);

                switch (item.Rarity)
                {
                    case RarityTier.ThreeStar:
                        threeStarCount++;
                        break;
                    case RarityTier.TwoStar:
                        twoStarCount++;
                        break;
                    case RarityTier.OneStar:
                        oneStarCount++;
                        break;
                }
            }

            Assert.AreEqual(10, ExpectedNewEnemies.Length);
            Assert.AreEqual(3, threeStarCount, "新 Boss 应为 3 个 ThreeStar。");
            Assert.AreEqual(3, twoStarCount, "新精英应为 3 个 TwoStar。");
            Assert.AreEqual(4, oneStarCount, "新小怪应为 4 个 OneStar。");
        }

        // ==================================================================
        // Part 2: 10 份新房间 JSON 严格解析、敌方引用与 Boss 层数校验
        // ==================================================================

        [Test]
        public void NewThemedRooms_TenJsonFiles_LoadCleanlyReferenceCharactersAndBossRoomsAreLayer20()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), "Missing characters directory: " + CharactersDirectory);
            Assert.IsTrue(Directory.Exists(RoomsDirectory), "Missing rooms directory: " + RoomsDirectory);

            CharacterDatabase characterDatabase = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            var seenGuids = new HashSet<string>(StringComparer.Ordinal);
            int bossCount = 0;
            int battleCount = 0;
            int eliteCount = 0;

            foreach (var item in ExpectedNewRooms)
            {
                string jsonPath = Path.Combine(RoomsDirectory, item.RelativePath);
                Assert.IsTrue(File.Exists(jsonPath), "缺少新增房间 JSON：" + jsonPath);
                ReadMetaGuidAndAssertValid(jsonPath, seenGuids);

                string text = File.ReadAllText(jsonPath, Encoding.UTF8);
                Assert.IsFalse(text.Contains("\u25B6"), "房间 JSON 不应包含禁用符号 U+25B6：" + jsonPath);

                RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                    text,
                    out IReadOnlyList<string> warnings,
                    Path.GetFileName(jsonPath));
                Assert.IsNotNull(room, "房间解析失败：" + jsonPath);
                Assert.AreEqual(item.RoomId, room.RoomId);
                Assert.AreEqual(item.NodeType, room.NodeType, "房间节点类型不匹配：" + item.RoomId);
                Assert.LessOrEqual(room.LayerMin, room.LayerMax, "房间层数区间非法：" + item.RoomId);

                Assert.IsNotNull(room.CombatPayload, "新增房间应包含战斗载荷：" + item.RoomId);
                Assert.Greater(room.CombatPayload.EnemySlots.Count, 0, "新增房间敌方槽位不得为空：" + item.RoomId);

                for (int s = 0; s < room.CombatPayload.EnemySlots.Count; s++)
                {
                    string enemyUnitId = room.CombatPayload.EnemySlots[s].EnemyUnitId;
                    Assert.IsTrue(
                        characterDatabase.Contains(enemyUnitId),
                        $"房间 '{item.RoomId}' 引用了 Characters/ 中不存在的 enemyUnitId '{enemyUnitId}'。");
                }

                if (item.NodeType == MapNodeType.Boss)
                {
                    bossCount++;
                    Assert.AreEqual(20, room.LayerMin, "新增 Boss 房层数下限应为 L20：" + item.RoomId);
                    Assert.AreEqual(20, room.LayerMax, "新增 Boss 房层数上限应为 L20：" + item.RoomId);
                }
                else if (item.NodeType == MapNodeType.Battle)
                {
                    battleCount++;
                }
                else if (item.NodeType == MapNodeType.Elite)
                {
                    eliteCount++;
                }
            }

            Assert.AreEqual(10, ExpectedNewRooms.Length);
            Assert.AreEqual(3, bossCount, "新增 Boss 房应为 3 份。");
            Assert.AreEqual(4, battleCount, "新增 Battle 房应为 4 份。");
            Assert.AreEqual(3, eliteCount, "新增 Elite 房应为 3 份。");

            // 全量目录加载零异常，且包含全部新增房间
            RoomDatabase roomDatabase = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            for (int i = 0; i < ExpectedNewRooms.Length; i++)
            {
                Assert.IsTrue(
                    roomDatabase.TryGetRoom(ExpectedNewRooms[i].RoomId, out _),
                    "全量房间库加载缺少新增房间：" + ExpectedNewRooms[i].RoomId);
            }
        }

        // ==================================================================
        // Part 3: MAP_DEFAULT_ACT1（L1-L20）零悬空引用、零断层
        // ==================================================================

        [Test]
        public void StageDatabase_MAP_DEFAULT_ACT1_L1ToL20_HasZeroDanglingReferencesAndZeroCoverageGaps()
        {
            Assert.IsTrue(Directory.Exists(RoomsDirectory), "Missing rooms directory: " + RoomsDirectory);
            Assert.IsTrue(Directory.Exists(StagesDirectory), "Missing stages directory: " + StagesDirectory);

            RoomDatabase roomDatabase = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            StageDatabase stageDatabase = StageDatabaseJsonLoader.LoadFromDirectory(StagesDirectory, "*.json", recursive: false);

            StageCoverageValidationResult result = StageDatabaseJsonLoader.ValidateAgainstRoomDatabase(
                stageDatabase,
                roomDatabase,
                totalLayers: 20,
                actId: "MAP_DEFAULT_ACT1");

            Assert.IsTrue(result.IsValid, "MAP_DEFAULT_ACT1 覆盖校验失败：\n" + result.FormatSummary());
            Assert.IsEmpty(result.Errors, result.FormatSummary());
            Assert.IsEmpty(result.DanglingRoomIds, "存在悬空房间引用：" + string.Join(", ", result.DanglingRoomIds));
            Assert.IsEmpty(result.UncoveredLayers, "存在未覆盖层：" + string.Join(", ", result.UncoveredLayers));

            for (int layer = 1; layer <= 20; layer++)
            {
                IReadOnlyList<StageDefinition> stagesForLayer = stageDatabase.GetStagesForLayer(layer, "MAP_DEFAULT_ACT1");
                Assert.Greater(stagesForLayer.Count, 0, "MAP_DEFAULT_ACT1 第 " + layer + " 层出现断层。");
            }

            // Act 1 维修甬道已接入启程航段与中盘扩张段房间池
            Assert.IsTrue(stageDatabase.TryGetStage("STAGE_ACT1_01_启程航段", out StageDefinition stage1));
            Assert.IsTrue(stageDatabase.TryGetStage("STAGE_ACT1_02_中盘扩张", out StageDefinition stage2));
            Assert.IsTrue(
                stage1.RoomPoolIds.Contains("ROOM_BTL_S1_维修甬道"),
                "STAGE_ACT1_01_启程航段 roomPoolIds 缺少 ROOM_BTL_S1_维修甬道。");
            Assert.IsTrue(
                stage2.RoomPoolIds.Contains("ROOM_BTL_S1_维修甬道"),
                "STAGE_ACT1_02_中盘扩张 roomPoolIds 缺少 ROOM_BTL_S1_维修甬道。");
        }
    }
}
