using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Keywords;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// 最小回归测试：
    /// 1) 6 名新增 2★ 星座星灵 JSON（含 .meta）可加载、rarity=TwoStar、统一 2★ 倍率、普攻无【元素附着】且词条审计零错误；
    /// 2) 6 个新增 Schema v2 目标选择器（DirectlyInFrontAlly / NextAlly / PreviousAlly / SameRowAllies / SameColumnAllies / AllAliveEnemies）。
    /// </summary>
    [TestFixture]
    public sealed class T2581NewTwoStarHeroesAndTargetSelectorsTests
    {
        private const string ActorId = "SEL_ACTOR";

        private static string CharactersDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        private static CharacterBase CreateUnit(
            string id,
            RoleType role,
            TeamSide side,
            int slot,
            int hp = 100,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: 10,
                defenseOverride: 0,
                speedOverride: 10,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);
        }

        private static void AssertExpectedTwoStarMultiplier(RoleType role, double basic, double ultimate, string unitId)
        {
            double expectedBasic;
            double expectedUltimate;
            switch (role)
            {
                case RoleType.DPS:
                    expectedBasic = 2.0;
                    expectedUltimate = 4.0;
                    break;
                case RoleType.Speedster:
                    expectedBasic = 1.5;
                    expectedUltimate = 3.0;
                    break;
                case RoleType.Balanced:
                    expectedBasic = 1.5;
                    expectedUltimate = 2.0;
                    break;
                case RoleType.Tank:
                    expectedBasic = 1.0;
                    expectedUltimate = 1.0;
                    break;
                default:
                    expectedBasic = 1.0;
                    expectedUltimate = 1.0;
                    break;
            }

            Assert.AreEqual(expectedBasic, basic, 1e-9, "2★ 统一普攻倍率不一致: " + unitId);
            Assert.AreEqual(expectedUltimate, ultimate, 1e-9, "2★ 统一大招倍率不一致: " + unitId);
        }

        // ==================================================================
        // Part 1: 6 份新增 2★ 星座星灵 JSON 加载校验
        // ==================================================================

        [Test]
        public void NewTwoStarConstellationCharacters_JsonMetaAndAudit_AreValid()
        {
            var expected = new[]
            {
                (UnitId: "星灵_惊霆天蝎", Role: RoleType.Speedster),
                (UnitId: "星灵_沧澜双鱼", Role: RoleType.Balanced),
                (UnitId: "星灵_炽焰狮子", Role: RoleType.DPS),
                (UnitId: "星灵_疾风天鹰", Role: RoleType.Speedster),
                (UnitId: "星灵_翠微长蛇", Role: RoleType.Balanced),
                (UnitId: "星灵_霜星北冕", Role: RoleType.DPS),
            };

            CharacterDatabase diskDatabase = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            var seenGuids = new HashSet<string>(StringComparer.Ordinal);

            foreach (var item in expected)
            {
                string jsonPath = Path.Combine(CharactersDirectory, item.UnitId + ".json");
                string metaPath = jsonPath + ".meta";
                Assert.IsTrue(File.Exists(jsonPath), "缺少新增角色 JSON：" + jsonPath);
                Assert.IsTrue(File.Exists(metaPath), "缺少 Unity .meta：" + metaPath);

                string meta = File.ReadAllText(metaPath, Encoding.UTF8);
                StringAssert.Contains("fileFormatVersion: 2", meta, ".meta 缺少 fileFormatVersion：" + item.UnitId);
                string guid = meta
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim())
                    .Where(line => line.StartsWith("guid:", StringComparison.Ordinal))
                    .Select(line => line.Substring("guid:".Length).Trim())
                    .FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(guid), ".meta 缺少 guid：" + item.UnitId);
                Assert.IsTrue(seenGuids.Add(guid), "新增角色 .meta guid 重复：" + item.UnitId);

                string text = File.ReadAllText(jsonPath, Encoding.UTF8);
                Assert.IsFalse(text.Contains("\u25B6"), "JSON 不应包含禁用符号 U+25B6：" + item.UnitId);

                CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(text, item.UnitId + ".json");
                Assert.AreEqual(2, dto.SchemaVersion, "Schema 版本应为 2：" + item.UnitId);
                Assert.AreEqual(item.UnitId, dto.UnitId);
                Assert.AreEqual(RarityTier.TwoStar, dto.Rarity, "新星座星灵应为 2★：" + item.UnitId);
                Assert.AreEqual(item.Role, dto.RoleType);
                Assert.IsTrue(dto.IsPlayerRoster);

                // 普攻无【元素附着】：无结构化效果且描述不含【元素附着】
                Assert.IsNotNull(dto.BasicAttack);
                Assert.AreEqual(0, dto.BasicAttack.Effects.Count,
                    "新增 2★ 星座星灵普攻不应配置结构化效果：" + item.UnitId);
                Assert.IsFalse(
                    (dto.BasicAttack.Description ?? string.Empty).Contains("元素附着"),
                    "新增 2★ 星座星灵普攻描述不应含【元素附着】：" + item.UnitId);

                // 2★ 统一倍率
                AssertExpectedTwoStarMultiplier(
                    item.Role,
                    dto.BasicAttack.Multiplier,
                    dto.Ultimate.Multiplier,
                    item.UnitId);

                // 词条审计零错误零未知令牌
                CharacterDefinition definition = dto.ToCharacterDefinition();
                CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditDefinition(definition);
                string summary = report.FormatSummary();
                Assert.IsFalse(report.HasErrors, "词条审计不应有错误：" + item.UnitId + "\n" + summary);
                Assert.AreEqual(0, report.UnknownCount, "词条审计不应有未知令牌：" + item.UnitId + "\n" + summary);
                Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, "不应包含禁用符号：" + item.UnitId);
                Assert.AreEqual(1, definition.CustomKeywords.Count, "每名新增星座星灵应登记 1 个专有词条：" + item.UnitId);

                // 目录批量加载包含该角色且内容一致
                Assert.IsTrue(diskDatabase.Contains(item.UnitId), "目录加载应包含：" + item.UnitId);
                CharacterDefinition loaded = diskDatabase.GetById(item.UnitId);
                Assert.IsNotNull(loaded);
                Assert.AreEqual(item.Role, loaded.RoleType);
                Assert.AreEqual(RarityTier.TwoStar, loaded.Rarity);
                Assert.AreEqual(dto.BasicAttack.Multiplier, loaded.BasicAttackMultiplier, 1e-9);
                Assert.AreEqual(dto.Ultimate.Multiplier, loaded.UltimateMultiplier, 1e-9);
            }
        }

        // ==================================================================
        // Part 2: 6 个新增目标选择器
        // ==================================================================

        private static void AssertSelectorTargets(string selector, params string[] expectedIds)
        {
            var profile = new CharacterProfile(
                displayName: "选择器测试者",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "测试大招",
                ultimateDescription: "测试大招。",
                ultimateEffects: new[]
                {
                    new CharacterEffectEntryDto(
                        trigger: "OnUltimateResolved",
                        target: selector,
                        effect: "ApplySpiritShield",
                        value: 10)
                });

            CharacterBase actor = CreateUnit(ActorId, RoleType.DPS, TeamSide.Player, 5, profile: profile);
            CharacterBase ally1 = CreateUnit("SEL_ALLY_1", RoleType.Tank, TeamSide.Player, 1);
            CharacterBase ally2 = CreateUnit("SEL_ALLY_2", RoleType.Tank, TeamSide.Player, 2);
            CharacterBase ally3 = CreateUnit("SEL_ALLY_3", RoleType.Tank, TeamSide.Player, 3);
            CharacterBase ally4 = CreateUnit("SEL_ALLY_4", RoleType.Tank, TeamSide.Player, 4);
            CharacterBase ally6Dead = CreateUnit("SEL_ALLY_6_DEAD", RoleType.Tank, TeamSide.Player, 6);
            CharacterBase ally8 = CreateUnit("SEL_ALLY_8", RoleType.Tank, TeamSide.Player, 8);
            ally6Dead.TakeDamage(9999);

            CharacterBase enemy1 = CreateUnit("SEL_ENEMY_1", RoleType.Tank, TeamSide.Enemy, 1);
            CharacterBase enemy2 = CreateUnit("SEL_ENEMY_2", RoleType.Tank, TeamSide.Enemy, 2);
            CharacterBase enemy3Dead = CreateUnit("SEL_ENEMY_3_DEAD", RoleType.Tank, TeamSide.Enemy, 3);
            CharacterBase enemy5 = CreateUnit("SEL_ENEMY_5", RoleType.Tank, TeamSide.Enemy, 5);
            enemy3Dead.TakeDamage(9999);

            ICharacterBase[] players = { actor, ally1, ally2, ally3, ally4, ally6Dead, ally8 };
            ICharacterBase[] enemies = { enemy1, enemy2, enemy3Dead, enemy5 };

            var runtime = new CharacterPassiveRuntime();
            var emitted = new List<BattleCombatEvent>();
            runtime.OnUltimateResolved(
                actor,
                enemy1,
                roundIndex: 1,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                playerUnits: players,
                enemyUnits: enemies,
                emitEvent: e => emitted.Add(e),
                triggerAssistAttack: null);

            List<string> shieldedIds = players
                .Concat(enemies)
                .Where(u => u.CurrentShield > 0)
                .Select(u => u.InstanceId)
                .ToList();
            CollectionAssert.AreEquivalent(expectedIds, shieldedIds,
                "选择器 " + selector + " 命中的护盾目标不一致。");

            List<string> eventTargetIds = emitted
                .Where(e => e.EventKind == CombatEventKind.BuffTriggered && e.TriggerTags.Contains("灵盾-10"))
                .Select(e => e.TargetId)
                .ToList();
            CollectionAssert.AreEquivalent(expectedIds, eventTargetIds,
                "选择器 " + selector + " 的 BuffTriggered 目标不一致。");
        }

        [Test]
        public void Selector_DirectlyInFrontAlly_SelectsOnlyAliveAllyDirectlyInFront()
        {
            // 施法者槽位 5 (Row=1, Col=1) 正前方唯一格位为槽位 2 (Row=1, Col=0)
            AssertSelectorTargets("DirectlyInFrontAlly", "SEL_ALLY_2");
        }

        [Test]
        public void Selector_NextAlly_SelectsNextAliveAllyBySlotOrderSkippingDead()
        {
            // 槽位 6 已阵亡，下一顺位存活友军为槽位 8
            AssertSelectorTargets("NextAlly", "SEL_ALLY_8");
        }

        [Test]
        public void Selector_PreviousAlly_SelectsPreviousAliveAllyBySlotOrderSkippingDead()
        {
            AssertSelectorTargets("PreviousAlly", "SEL_ALLY_4");
        }

        [Test]
        public void Selector_SameRowAllies_SelectsAllAliveAlliesInSameRowIncludingSelf()
        {
            // 施法者 Row=1：槽位 2 / 5 / 8
            AssertSelectorTargets("SameRowAllies", "SEL_ALLY_2", ActorId, "SEL_ALLY_8");
        }

        [Test]
        public void Selector_SameColumnAllies_SelectsAllAliveAlliesInSameColumnIncludingSelf()
        {
            // 施法者 Col=1：槽位 4 / 5（槽位 6 已阵亡被跳过）
            AssertSelectorTargets("SameColumnAllies", "SEL_ALLY_4", ActorId);
        }

        [Test]
        public void Selector_AllAliveEnemies_SelectsAllAliveEnemiesSkippingDead()
        {
            // 敌方槽位 3 已阵亡：命中槽位 1 / 2 / 5
            AssertSelectorTargets("AllAliveEnemies", "SEL_ENEMY_1", "SEL_ENEMY_2", "SEL_ENEMY_5");
        }
    }
}
