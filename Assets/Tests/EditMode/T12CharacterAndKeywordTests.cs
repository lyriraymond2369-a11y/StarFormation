using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T12 角色实例化与词条精确化 EditMode 单元测试：
    /// 1) CharacterProfileCatalog：17 组档案非空、DisplayName 唯一、未知 UnitId 按 RoleType/TeamSide 兜底；
    /// 2) CharacterBase：profile == null 时确定性解析，显式传入 profile 优先；
    /// 3) KeywordCatalog：15 词条 Id/DisplayName 唯一、五大分类全覆盖、RelatedKeywordIds 无悬空引用；
    /// 4) KeywordTextParser：首次出现去重、未知 [词条] 原样保留、二级关联递归展开与环路/深度防护。
    /// </summary>
    [TestFixture]
    public class T12CharacterAndKeywordTests
    {
        private static readonly string[] ExpectedProfileUnitIds =
        {
            "星灵_铁壁",
            "星灵_均衡",
            "星灵_破军",
            "星灵_疾风",
            "星灵_重盾",
            "星灵_援军1",
            "星灵_援军2",
            "S1_铁盾哨兵",
            "S1_齿轮步兵",
            "S1_星火射手",
            "S2_重甲卫士A",
            "S2_重甲卫士B",
            "S2_裂隙炮手",
            "S2_脉冲斥候",
            "S3_核心护盾A",
            "S3_核心护盾B",
            "BOSS_九重齿轮主脑"
        };

        private static readonly string[] ExpectedKeywordDisplayNames =
        {
            "伤害提升",
            "固伤提升",
            "无视防御",
            "暴伤提升",
            "连击",
            "群攻",
            "受伤降低",
            "灵盾",
            "格挡",
            "死亡复生",
            "崩甲",
            "强化消除",
            "暴击之力",
            "破击之力",
            "星阵共鸣"
        };

        // ------------------------------------------------------------------
        // 辅助方法
        // ------------------------------------------------------------------

        private static CharacterBase CreateUnit(
            RoleType roleType,
            TeamSide teamSide,
            string instanceId,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType,
                teamSide,
                slotIndex: 1,
                randomSource: new SeededRandomSource(2026),
                instanceId: instanceId,
                maxHpOverride: 100,
                attackOverride: 20,
                defenseOverride: 10,
                speedOverride: 10,
                profile: profile);
        }

        private static string[] DisplayNames(IEnumerable<KeywordDefinition> definitions)
        {
            return definitions.Select(d => d.DisplayName).ToArray();
        }

        private static KeywordTextParser DefaultParser()
        {
            return new KeywordTextParser(KeywordCatalog.CreateDefault());
        }

        private static KeywordDefinition Def(
            string id,
            string displayName,
            KeywordCategory category = KeywordCategory.Attack,
            string shortDescription = "基础说明。",
            bool isStackable = false,
            params string[] relatedKeywordIds)
        {
            return new KeywordDefinition(
                id,
                displayName,
                category,
                shortDescription,
                isStackable,
                relatedKeywordIds ?? Array.Empty<string>());
        }

        private static bool AllProfileFieldsNonEmpty(CharacterProfile profile)
        {
            return profile != null
                && !string.IsNullOrWhiteSpace(profile.DisplayName)
                && !string.IsNullOrWhiteSpace(profile.Title)
                && !string.IsNullOrWhiteSpace(profile.SkillName)
                && !string.IsNullOrWhiteSpace(profile.SkillDescription);
        }

        private static void AssertProfileValuesEqual(CharacterProfile expected, CharacterProfile actual)
        {
            Assert.IsNotNull(expected);
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.DisplayName, actual.DisplayName);
            Assert.AreEqual(expected.Title, actual.Title);
            Assert.AreEqual(expected.SkillName, actual.SkillName);
            Assert.AreEqual(expected.SkillDescription, actual.SkillDescription);
        }

        private static IEnumerable<string> ExtractBracketNames(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                yield break;
            }

            int index = 0;
            while (index < text.Length)
            {
                int open = text.IndexOf('[', index);
                if (open < 0)
                {
                    yield break;
                }

                int close = text.IndexOf(']', open + 1);
                if (close < 0)
                {
                    yield break;
                }

                string inner = text.Substring(open + 1, close - open - 1);
                if (inner.Length > 0)
                {
                    yield return inner;
                }

                index = close + 1;
            }
        }

        // ==================================================================
        // Part 1: CharacterProfileCatalog
        // ==================================================================

        [Test]
        public void CharacterProfileCatalog_Default_Has17NonEmptyProfilesWithUniqueDisplayNames()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.CreateDefault();

            Assert.AreEqual(17, catalog.ProfilesByUnitId.Count);
            Assert.AreEqual(17, ExpectedProfileUnitIds.Length);
            Assert.AreEqual(17, CharacterProfileCatalog.Default.ProfilesByUnitId.Count);
            CollectionAssert.AreEquivalent(ExpectedProfileUnitIds, catalog.ProfilesByUnitId.Keys.ToArray());

            var seenDisplayNames = new HashSet<string>(StringComparer.Ordinal);
            var seenSkillNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (string unitId in ExpectedProfileUnitIds)
            {
                Assert.IsTrue(catalog.ProfilesByUnitId.TryGetValue(unitId, out CharacterProfile profile), "缺少档案：" + unitId);
                Assert.IsTrue(AllProfileFieldsNonEmpty(profile), "档案字段为空：" + unitId);
                Assert.AreEqual(profile.DisplayName, profile.DisplayName.Trim(), "DisplayName 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.Title, profile.Title.Trim(), "Title 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.SkillName, profile.SkillName.Trim(), "SkillName 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.SkillDescription, profile.SkillDescription.Trim(), "SkillDescription 未去除首尾空白：" + unitId);
                Assert.IsTrue(seenDisplayNames.Add(profile.DisplayName), "DisplayName 重复：" + profile.DisplayName);
                seenSkillNames.Add(profile.SkillName);
            }

            Assert.AreEqual(17, seenDisplayNames.Count);
            Assert.IsTrue(seenSkillNames.Count >= 10, "技能名区分度过低，仅 " + seenSkillNames.Count + " 个不同名称。");

            // 我方默认 Roster（初始 5 + 关间援军 2）与目录登记保持一致
            Assert.AreEqual(7, catalog.PlayerRosterUnitIds.Count);
            Assert.AreEqual(7, catalog.PlayerRosterUnitIds.Distinct(StringComparer.Ordinal).Count());
            for (int i = 0; i < catalog.PlayerRosterUnitIds.Count; i++)
            {
                string rosterId = catalog.PlayerRosterUnitIds[i];
                Assert.IsTrue(catalog.PlayerRosterUnitIds[i].StartsWith("星灵_", StringComparison.Ordinal), "Roster ID 异常：" + rosterId);
                Assert.IsTrue(catalog.ProfilesByUnitId.ContainsKey(rosterId), "Roster 单位缺少档案：" + rosterId);
            }

            // 关键角色可定位
            Assert.AreEqual("铁壁·岳", catalog.ProfilesByUnitId["星灵_铁壁"].DisplayName);
            Assert.AreEqual("九重齿轮主脑", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].DisplayName);
            StringAssert.Contains("Boss", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].Title);
            StringAssert.Contains("[群攻]", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].SkillDescription);

            // 技能描述中出现的 [词条名] 均为已知规范文本（允许包含未收录词条时不报错，这里仅校验已登记词条命中合理）
            Assert.IsTrue(catalog.TryGetProfile("  星灵_铁壁  ", out CharacterProfile trimmedHit));
            Assert.AreEqual("铁壁·岳", trimmedHit.DisplayName);
            Assert.IsFalse(catalog.TryGetProfile(null, out _));
            Assert.IsFalse(catalog.TryGetProfile("   ", out _));
            Assert.IsFalse(catalog.TryGetProfile("不存在的单位", out _));
        }

        [Test]
        public void CharacterProfileCatalog_UnknownUnitId_FallsBackDeterministicallyByRoleAndSide()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.CreateDefault();
            CharacterProfileCatalog fresh = CharacterProfileCatalog.CreateDefault();

            var fallbackTitles = new Dictionary<RoleType, string>
            {
                { RoleType.Tank, "前排护卫" },
                { RoleType.DPS, "主力输出" },
                { RoleType.Speedster, "高速奇袭" },
                { RoleType.Balanced, "均衡策应" }
            };

            var fallbackLabels = new Dictionary<RoleType, string>
            {
                { RoleType.Tank, "铁卫" },
                { RoleType.DPS, "破军" },
                { RoleType.Speedster, "疾影" },
                { RoleType.Balanced, "星枢" }
            };

            var roleSkillNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (RoleType role in Enum.GetValues(typeof(RoleType)).Cast<RoleType>())
            {
                Assert.IsTrue(
                    roleSkillNames.Add(catalog.Resolve("未知单位_Alpha", role, TeamSide.Player).SkillName),
                    "不同 RoleType 的兜底技能名应可区分：" + role);

                foreach (TeamSide side in Enum.GetValues(typeof(TeamSide)).Cast<TeamSide>())
                {
                    CharacterProfile first = catalog.Resolve("未知单位_Alpha", role, side);
                    CharacterProfile second = catalog.Resolve("未知单位_Alpha", role, side);
                    CharacterProfile third = fresh.Resolve("未知单位_Alpha", role, side);

                    Assert.IsTrue(AllProfileFieldsNonEmpty(first), $"兜底档案为空：{role}/{side}");
                    Assert.AreEqual("未知单位_Alpha", first.DisplayName, "未知非空 UnitId 兜底应保留原 ID。");
                    Assert.AreEqual(fallbackTitles[role], first.Title, $"RoleType {role} 兜底称号不正确。");
                    AssertProfileValuesEqual(first, second);
                    AssertProfileValuesEqual(first, third);

                    // 空白/空 UnitId 时按 TeamSide 前缀 + RoleType 标签生成稳定名称
                    string expectedPrefix = side == TeamSide.Enemy ? "构装" : "星灵";
                    string expectedBlankName = expectedPrefix + "·" + fallbackLabels[role];

                    CharacterProfile whitespaceFallback = catalog.Resolve("   ", role, side);
                    Assert.AreEqual(expectedBlankName, whitespaceFallback.DisplayName);
                    Assert.AreEqual(fallbackTitles[role], whitespaceFallback.Title);
                    Assert.IsTrue(AllProfileFieldsNonEmpty(whitespaceFallback));

                    CharacterProfile nullFallback = catalog.Resolve(null, role, side);
                    Assert.AreEqual(expectedBlankName, nullFallback.DisplayName);
                    Assert.AreEqual(fallbackTitles[role], nullFallback.Title);
                    AssertProfileValuesEqual(whitespaceFallback, nullFallback);
                }
            }

            Assert.AreEqual(4, roleSkillNames.Count);
        }

        [Test]
        public void CharacterProfileCatalog_ResolveForUnit_ThrowsOnNull_AndPrefersExplicitCharacterBaseProfile()
        {
            Assert.Throws<ArgumentNullException>(() => CharacterProfileCatalog.ResolveForUnit(null));

            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;

            CharacterBase catalogBacked = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_铁壁");
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_铁壁"], catalogBacked.Profile);
            Assert.AreSame(catalogBacked.Profile, CharacterProfileCatalog.ResolveForUnit(catalogBacked));

            CharacterProfile explicitProfile = new CharacterProfile("自定义测试角色", "测试称号", "测试技能", "对目标造成伤害并附加[崩甲]。");
            CharacterBase explicitUnit = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_铁壁", profile: explicitProfile);
            Assert.AreSame(explicitProfile, CharacterProfileCatalog.ResolveForUnit(explicitUnit));

            CharacterBase unknownUnit = CreateUnit(RoleType.Speedster, TeamSide.Enemy, "S9_未登记机兵");
            CharacterProfile resolvedUnknown = CharacterProfileCatalog.ResolveForUnit(unknownUnit);
            Assert.AreSame(unknownUnit.Profile, resolvedUnknown);
            Assert.AreEqual("S9_未登记机兵", resolvedUnknown.DisplayName);
            Assert.AreEqual("高速奇袭", resolvedUnknown.Title);
            Assert.IsTrue(AllProfileFieldsNonEmpty(resolvedUnknown));
        }

        // ==================================================================
        // Part 2: CharacterBase profile 解析与显式覆盖
        // ==================================================================

        [Test]
        public void CharacterBase_NullProfile_ResolvesDeterministicallyFromDefaultCatalog()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;

            CharacterBase first = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_铁壁");
            CharacterBase second = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_铁壁");

            Assert.IsTrue(AllProfileFieldsNonEmpty(first.Profile));
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_铁壁"], first.Profile);
            Assert.AreSame(first.Profile, second.Profile, "同一已登记 UnitId 应确定性解析为同一档案实例。");
            Assert.AreEqual("铁壁·岳", first.Profile.DisplayName);
            Assert.AreEqual("前排护卫", first.Profile.Title);
            Assert.AreEqual("玄岩壁垒", first.Profile.SkillName);
            StringAssert.Contains("[格挡]", first.Profile.SkillDescription);
            StringAssert.Contains("[灵盾]", first.Profile.SkillDescription);

            // 覆盖我方初始 Roster / 关间援军 / Stage 1–3 敌方与 Boss 的已知 UnitId
            foreach (string unitId in ExpectedProfileUnitIds)
            {
                TeamSide side = unitId.StartsWith("星灵_", StringComparison.Ordinal) ? TeamSide.Player : TeamSide.Enemy;
                RoleType role = unitId.StartsWith("BOSS_", StringComparison.Ordinal) ? RoleType.Balanced : RoleType.Tank;
                CharacterBase unit = CreateUnit(role, side, unitId);

                Assert.IsTrue(AllProfileFieldsNonEmpty(unit.Profile), "CharacterBase 解析档案为空：" + unitId);
                Assert.AreSame(catalog.ProfilesByUnitId[unitId], unit.Profile, "应命中登记档案：" + unitId);
            }

            // 未登记 UnitId：按 RoleType / TeamSide 兜底，且同参数多次构造结果一致
            CharacterBase unknownA = CreateUnit(RoleType.DPS, TeamSide.Enemy, "S9_未知机兵");
            CharacterBase unknownB = CreateUnit(RoleType.DPS, TeamSide.Enemy, "S9_未知机兵");
            CharacterBase unknownDifferentRole = CreateUnit(RoleType.Tank, TeamSide.Enemy, "S9_未知机兵");

            Assert.IsTrue(AllProfileFieldsNonEmpty(unknownA.Profile));
            Assert.AreEqual("S9_未知机兵", unknownA.Profile.DisplayName);
            Assert.AreEqual("主力输出", unknownA.Profile.Title);
            AssertProfileValuesEqual(unknownA.Profile, unknownB.Profile);
            Assert.AreEqual("前排护卫", unknownDifferentRole.Profile.Title, "兜底档案应随 RoleType 变化。");
            Assert.AreNotEqual(unknownA.Profile.SkillDescription, unknownDifferentRole.Profile.SkillDescription);
        }

        [Test]
        public void CharacterBase_ExplicitProfile_TakesPrecedenceOverCatalog()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;
            CharacterProfile explicitProfile = new CharacterProfile(
                "自定义角色·星",
                "自定义称号",
                "自定义技能",
                "造成伤害并附加[崩甲]，同时触发[无视防御]。");

            CharacterBase unitWithKnownId = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_铁壁", profile: explicitProfile);

            Assert.AreSame(explicitProfile, unitWithKnownId.Profile, "显式传入 profile 必须原样保留。");
            Assert.AreEqual("自定义角色·星", unitWithKnownId.Profile.DisplayName);
            Assert.AreEqual("自定义称号", unitWithKnownId.Profile.Title);
            Assert.AreEqual("自定义技能", unitWithKnownId.Profile.SkillName);
            Assert.AreNotEqual(catalog.ProfilesByUnitId["星灵_铁壁"].DisplayName, unitWithKnownId.Profile.DisplayName);

            CharacterBase unitWithUnknownId = CreateUnit(RoleType.Speedster, TeamSide.Player, "S9_未知机兵", profile: explicitProfile);
            Assert.AreSame(explicitProfile, unitWithUnknownId.Profile);
            Assert.AreEqual("自定义称号", unitWithUnknownId.Profile.Title);

            // 不传 profile（默认 null）时同一 UnitId 仍回退到目录档案，证明显式参数是唯一覆盖路径
            CharacterBase defaultUnit = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_铁壁");
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_铁壁"], defaultUnit.Profile);
        }

        [Test]
        public void T12_ValueObjects_ValidateAndTrimInputs()
        {
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile(null, "称号", "技能", "描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("   ", "称号", "技能", "描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", null, "技能", "描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "  ", "技能", "描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", null, "描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "  ", "描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", "技能", null));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "技能", "  "));

            CharacterProfile trimmed = new CharacterProfile("  星辉·凛  ", "  中排策应 ", " 星轨协奏 ", " 技能描述 ");
            Assert.AreEqual("星辉·凛", trimmed.DisplayName);
            Assert.AreEqual("中排策应", trimmed.Title);
            Assert.AreEqual("星轨协奏", trimmed.SkillName);
            Assert.AreEqual("技能描述", trimmed.SkillDescription);

            Assert.Throws<ArgumentNullException>(() => new KeywordDefinition(null, "名", KeywordCategory.Attack, "描述"));
            Assert.Throws<ArgumentException>(() => new KeywordDefinition("  ", "名", KeywordCategory.Attack, "描述"));
            Assert.Throws<ArgumentNullException>(() => new KeywordDefinition("kw_x", null, KeywordCategory.Attack, "描述"));
            Assert.Throws<ArgumentException>(() => new KeywordDefinition("kw_x", "   ", KeywordCategory.Attack, "描述"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeywordDefinition("kw_x", "名", (KeywordCategory)99, "描述"));
            Assert.Throws<ArgumentNullException>(() => new KeywordDefinition("kw_x", "名", KeywordCategory.Attack, null));
            Assert.Throws<ArgumentException>(() => new KeywordDefinition("kw_x", "名", KeywordCategory.Attack, "   "));

            KeywordDefinition keyword = new KeywordDefinition(
                "  kw_trim  ",
                "  占位词条  ",
                KeywordCategory.Support,
                "  说明文本  ",
                true,
                new[] { " kw_a ", "kw_a", "  ", null, "kw_b" });
            Assert.AreEqual("kw_trim", keyword.Id);
            Assert.AreEqual("占位词条", keyword.DisplayName);
            Assert.AreEqual("说明文本", keyword.ShortDescription);
            CollectionAssert.AreEqual(new[] { "kw_a", "kw_b" }, keyword.RelatedKeywordIds.ToArray());
        }

        // ==================================================================
        // Part 3: KeywordCatalog
        // ==================================================================

        [Test]
        public void KeywordCatalog_Default_Has15UniqueIdsAndDisplayNames_CoveringFiveCategories()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(15, catalog.Count);
            Assert.AreEqual(15, catalog.All.Count);
            Assert.AreEqual(15, KeywordCatalog.Default.Count);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var displayNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (KeywordDefinition def in catalog.All)
            {
                Assert.IsNotNull(def);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.Id));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription));
                Assert.IsTrue(Enum.IsDefined(typeof(KeywordCategory), def.Category), "非法分类：" + def.Id);
                Assert.IsTrue(ids.Add(def.Id), "词条 Id 重复：" + def.Id);
                Assert.IsTrue(displayNames.Add(def.DisplayName), "词条 DisplayName 重复：" + def.DisplayName);
                Assert.AreEqual(def.Id, def.Id.Trim());
                Assert.AreEqual(def.DisplayName, def.DisplayName.Trim());

                Assert.IsTrue(catalog.TryGetById(def.Id, out KeywordDefinition byId));
                Assert.AreSame(def, byId);
                Assert.IsTrue(catalog.TryGetByDisplayName(def.DisplayName, out KeywordDefinition byName));
                Assert.AreSame(def, byName);
            }

            Assert.AreEqual(15, ids.Count);
            Assert.AreEqual(15, displayNames.Count);
            CollectionAssert.AreEquivalent(ExpectedKeywordDisplayNames, catalog.All.Select(d => d.DisplayName).ToArray());

            // 五大分类全覆盖，且每个词条恰好归入一个分类
            var allCategories = Enum.GetValues(typeof(KeywordCategory)).Cast<KeywordCategory>().ToArray();
            Assert.AreEqual(5, allCategories.Length);

            int bucketedTotal = 0;
            foreach (KeywordCategory category in allCategories)
            {
                IReadOnlyList<KeywordDefinition> bucket = catalog.GetByCategory(category);
                Assert.Greater(bucket.Count, 0, "分类未覆盖：" + category);
                foreach (KeywordDefinition def in bucket)
                {
                    Assert.AreEqual(category, def.Category);
                }

                bucketedTotal += bucket.Count;
            }

            Assert.AreEqual(catalog.Count, bucketedTotal);

            // 分类与关键代表词条对应关系
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Attack).Select(d => d.DisplayName).ToArray(), "伤害提升");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Attack).Select(d => d.DisplayName).ToArray(), "群攻");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Defense).Select(d => d.DisplayName).ToArray(), "灵盾");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Defense).Select(d => d.DisplayName).ToArray(), "死亡复生");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Control).Select(d => d.DisplayName).ToArray(), "崩甲");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Control).Select(d => d.DisplayName).ToArray(), "强化消除");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Support).Select(d => d.DisplayName).ToArray(), "暴击之力");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Support).Select(d => d.DisplayName).ToArray(), "破击之力");
            CollectionAssert.Contains(catalog.GetByCategory(KeywordCategory.Special).Select(d => d.DisplayName).ToArray(), "星阵共鸣");

            Assert.AreEqual("攻击", KeywordCatalog.FormatCategoryName(KeywordCategory.Attack));
            Assert.AreEqual("防御", KeywordCatalog.FormatCategoryName(KeywordCategory.Defense));
            Assert.AreEqual("限制", KeywordCatalog.FormatCategoryName(KeywordCategory.Control));
            Assert.AreEqual("辅助", KeywordCatalog.FormatCategoryName(KeywordCategory.Support));
            Assert.AreEqual("特殊", KeywordCatalog.FormatCategoryName(KeywordCategory.Special));

            Assert.IsFalse(catalog.TryGetById(null, out _));
            Assert.IsFalse(catalog.TryGetById("   ", out _));
            Assert.IsFalse(catalog.TryGetById("kw_not_exists", out _));
            Assert.IsFalse(catalog.TryGetByDisplayName(null, out _));
            Assert.IsFalse(catalog.TryGetByDisplayName("   ", out _));
            Assert.IsFalse(catalog.TryGetByDisplayName("不存在词条", out _));

            Assert.Throws<ArgumentOutOfRangeException>(() => catalog.GetByCategory((KeywordCategory)99));
        }

        [Test]
        public void KeywordCatalog_RelatedKeywordIds_HaveNoDanglingReferences()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            int totalRelations = 0;

            foreach (KeywordDefinition def in catalog.All)
            {
                Assert.IsNotNull(def.RelatedKeywordIds, "RelatedKeywordIds 不应为 null：" + def.Id);

                var localSeen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string relatedId in def.RelatedKeywordIds)
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(relatedId), "关联 ID 为空白：" + def.Id);
                    Assert.AreEqual(relatedId, relatedId.Trim(), "关联 ID 未去空白：" + def.Id);
                    Assert.IsTrue(localSeen.Add(relatedId), "关联 ID 重复：" + def.Id + " -> " + relatedId);
                    Assert.IsTrue(catalog.TryGetById(relatedId, out KeywordDefinition target), "悬空关联引用：" + def.Id + " -> " + relatedId);
                    Assert.IsNotNull(target);
                    Assert.AreEqual(relatedId, target.Id);
                    Assert.AreNotEqual(def.Id, relatedId, "词条不应直接自引用：" + def.Id);
                    totalRelations++;
                }

                // ShortDescription 中内嵌的 [词条名] 也必须能在目录中查到，避免文本层悬空引用
                foreach (string embeddedName in ExtractBracketNames(def.ShortDescription))
                {
                    Assert.IsTrue(
                        catalog.TryGetByDisplayName(embeddedName, out KeywordDefinition embedded),
                        "说明文本存在未登记词条令牌：" + def.Id + " -> [" + embeddedName + "]");
                    Assert.IsNotNull(embedded);
                }
            }

            Assert.Greater(totalRelations, 0, "默认目录应至少包含若干显式二级关联，以验证检查有效。");
        }

        [Test]
        public void KeywordCatalog_Constructor_RejectsNullEntriesAndDuplicateIdsOrNames()
        {
            Assert.Throws<ArgumentNullException>(() => new KeywordCatalog(null));
            Assert.Throws<ArgumentException>(() => new KeywordCatalog(new KeywordDefinition[] { null }));

            KeywordDefinition a = Def("kw_a", "同名词条");
            KeywordDefinition sameDisplayName = Def("kw_b", "同名词条");
            KeywordDefinition sameId = Def("kw_a", "另一名称");

            Assert.Throws<ArgumentException>(() => new KeywordCatalog(new[] { a, a }));
            Assert.Throws<ArgumentException>(() => new KeywordCatalog(new[] { a, sameDisplayName }));
            Assert.Throws<ArgumentException>(() => new KeywordCatalog(new[] { a, sameId }));
        }

        // ==================================================================
        // Part 4: KeywordTextParser
        // ==================================================================

        [Test]
        public void KeywordTextParser_DedupsByFirstOccurrence_AndPreservesOriginalAndTokens()
        {
            KeywordTextParser parser = DefaultParser();
            const string text = "造成伤害并附加[崩甲]与[无视防御]，重复[崩甲]";

            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(text, result.OriginalText);
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)), "Token 拼接必须完整还原原文。");

            // 首次出现顺序：[崩甲, 无视防御]（而非目录注册顺序或集合哈希顺序）
            CollectionAssert.AreEqual(new[] { "崩甲", "无视防御" }, DisplayNames(result.Keywords));
            Assert.AreEqual(2, result.Keywords.Count);
            Assert.AreEqual("kw_armor_break", result.Keywords[0].Id);
            Assert.AreEqual("kw_ignore_def", result.Keywords[1].Id);

            KeywordTextToken[] keywordTokens = result.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(3, keywordTokens.Length);
            CollectionAssert.AreEqual(new[] { "[崩甲]", "[无视防御]", "[崩甲]" }, keywordTokens.Select(t => t.Text).ToArray());
            Assert.AreEqual("kw_armor_break", keywordTokens[0].Keyword.Id);
            Assert.AreEqual("kw_ignore_def", keywordTokens[1].Keyword.Id);
            Assert.AreEqual("kw_armor_break", keywordTokens[2].Keyword.Id);
            Assert.IsTrue(result.Tokens.Any(t => !t.IsKeyword && t.Keyword == null && t.Text.Contains("造成伤害")));

            KeywordParseResult repeated = parser.Parse("[灵盾][灵盾]");
            CollectionAssert.AreEqual(new[] { "灵盾" }, DisplayNames(repeated.Keywords));
            Assert.AreEqual(2, repeated.Tokens.Count(t => t.IsKeyword), "重复令牌仍应各自保留为高亮 Token。");

            KeywordParseResult reverseOrder = parser.Parse("[无视防御]先手，随后[崩甲]，再[无视防御]");
            CollectionAssert.AreEqual(new[] { "无视防御", "崩甲" }, DisplayNames(reverseOrder.Keywords));
        }

        [Test]
        public void KeywordTextParser_UnknownKeyword_IsPreservedAsPlainTextWithoutThrowing()
        {
            KeywordTextParser parser = DefaultParser();
            const string text = "触发[未知词条XYZ]与[灵盾]";

            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(text, result.OriginalText);
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)));
            CollectionAssert.AreEqual(new[] { "灵盾" }, DisplayNames(result.Keywords));

            KeywordTextToken unknownToken = result.Tokens.FirstOrDefault(t => t.Text.Contains("[未知词条XYZ]"));
            Assert.IsNotNull(unknownToken, "未知词条文本必须原样保留在 Token 序列中。");
            Assert.IsFalse(unknownToken.IsKeyword);
            Assert.IsNull(unknownToken.Keyword);

            KeywordTextToken knownToken = result.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual("[灵盾]", knownToken.Text);
            Assert.AreEqual("灵盾", knownToken.Keyword.DisplayName);

            KeywordParseResult onlyUnknown = parser.Parse("[未知词条XYZ]与[另一未知]");
            Assert.AreEqual(0, onlyUnknown.Keywords.Count);
            Assert.AreEqual(0, onlyUnknown.ExpandedKeywords.Count);
            Assert.AreEqual("[未知词条XYZ]与[另一未知]", onlyUnknown.OriginalText);
            Assert.AreEqual(onlyUnknown.OriginalText, string.Concat(onlyUnknown.Tokens.Select(t => t.Text)));
            Assert.IsTrue(onlyUnknown.Tokens.All(t => !t.IsKeyword));
        }

        [Test]
        public void KeywordTextParser_EmptyNullAndMalformedInputs_AreHandledSafely()
        {
            KeywordTextParser parser = DefaultParser();

            KeywordParseResult nullResult = parser.Parse(null);
            Assert.AreEqual(string.Empty, nullResult.OriginalText);
            Assert.AreEqual(0, nullResult.Tokens.Count);
            Assert.AreEqual(0, nullResult.Keywords.Count);
            Assert.AreEqual(0, nullResult.ExpandedKeywords.Count);

            KeywordParseResult emptyResult = parser.Parse(string.Empty);
            Assert.AreEqual(string.Empty, emptyResult.OriginalText);
            Assert.AreEqual(0, emptyResult.Tokens.Count);
            Assert.AreEqual(0, emptyResult.Keywords.Count);

            const string unclosed = "未闭合[灵盾与[崩甲";
            KeywordParseResult unclosedResult = parser.Parse(unclosed);
            Assert.AreEqual(unclosed, unclosedResult.OriginalText);
            Assert.AreEqual(unclosed, string.Concat(unclosedResult.Tokens.Select(t => t.Text)));
            Assert.AreEqual(0, unclosedResult.Keywords.Count, "未闭合括号不应误识别为词条。");

            const string emptyBracket = "空括号[]应保留";
            KeywordParseResult emptyBracketResult = parser.Parse(emptyBracket);
            Assert.AreEqual(emptyBracket, emptyBracketResult.OriginalText);
            Assert.AreEqual(0, emptyBracketResult.Keywords.Count);

            const string noKeyword = "纯普通文本，没有任何方括号。";
            KeywordParseResult plainResult = parser.Parse(noKeyword);
            Assert.AreEqual(noKeyword, plainResult.OriginalText);
            Assert.AreEqual(1, plainResult.Tokens.Count);
            Assert.AreEqual(noKeyword, plainResult.Tokens[0].Text);
            Assert.IsFalse(plainResult.Tokens[0].IsKeyword);
            Assert.AreEqual(0, plainResult.Keywords.Count);
        }

        [Test]
        public void KeywordTextParser_ExpandsRelatedKeywordsRecursively_WithinMaxDepthTwo()
        {
            KeywordTextParser parser = DefaultParser();

            // 默认目录显式关联 + 说明文本内嵌 [词条名]
            KeywordParseResult armorBreak = parser.Parse("[崩甲]");
            CollectionAssert.AreEqual(new[] { "崩甲" }, DisplayNames(armorBreak.Keywords));
            CollectionAssert.AreEqual(new[] { "崩甲", "无视防御" }, DisplayNames(armorBreak.ExpandedKeywords));

            KeywordParseResult critDamage = parser.Parse("[暴伤提升]");
            CollectionAssert.AreEqual(new[] { "暴伤提升", "暴击之力" }, DisplayNames(critDamage.ExpandedKeywords));

            KeywordParseResult pierce = parser.Parse("[破击之力]");
            CollectionAssert.AreEqual(new[] { "破击之力", "格挡" }, DisplayNames(pierce.ExpandedKeywords));

            // 自定义四层链 A -> B -> C -> D：默认深度 2 只展开到 C，不越界到 D
            KeywordCatalog chainCatalog = new KeywordCatalog(new[]
            {
                Def("kw_a", "甲词", KeywordCategory.Attack, "见[乙词]。", false, "kw_b"),
                Def("kw_b", "乙词", KeywordCategory.Attack, "见[丙词]。", false, "kw_c"),
                Def("kw_c", "丙词", KeywordCategory.Attack, "见[丁词]。", false, "kw_d"),
                Def("kw_d", "丁词", KeywordCategory.Attack, "链路末端。")
            });
            KeywordTextParser chainParser = new KeywordTextParser(chainCatalog);

            KeywordParseResult defaultDepth = chainParser.Parse("[甲词]");
            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(defaultDepth.Keywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(defaultDepth.ExpandedKeywords));

            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(chainParser.Parse("[甲词]", 0).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(chainParser.Parse("[甲词]", 1).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(chainParser.Parse("[甲词]", 2).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(chainParser.Parse("[甲词]", 5).ExpandedKeywords),
                "超过上限的 maxExpandDepth 应被夹紧到 2 层。");

            IReadOnlyList<KeywordDefinition> expandedDirect = chainParser.ExpandRelatedKeywords(
                new[] { chainCatalog.All[0] },
                2);
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(expandedDirect));

            Assert.Throws<ArgumentOutOfRangeException>(() => chainParser.Parse("[甲词]", -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => chainParser.ExpandRelatedKeywords(new[] { chainCatalog.All[0] }, -1));

            Assert.AreEqual(0, chainParser.ExpandRelatedKeywords(null, 2).Count);
            Assert.AreEqual(0, chainParser.ExpandRelatedKeywords(new KeywordDefinition[0], 2).Count);
        }

        [Test]
        public void KeywordTextParser_CyclicRelatedKeywords_TerminatesWithVisitedAndDepthGuard()
        {
            KeywordDefinition a = Def("kw_a", "甲词", KeywordCategory.Attack, "关联[乙词]。", false, "kw_b");
            KeywordDefinition b = Def("kw_b", "乙词", KeywordCategory.Defense, "回指[甲词]。", true, "kw_a");
            KeywordDefinition c = Def("kw_c", "丙词", KeywordCategory.Support, "自指[丙词]。", false, "kw_c");
            KeywordDefinition d = Def("kw_d", "丁词", KeywordCategory.Control, "指向[丙词]与[甲词]。", false, "kw_c", "kw_a");

            KeywordCatalog cyclicCatalog = new KeywordCatalog(new[] { a, b, c, d });
            KeywordTextParser parser = new KeywordTextParser(cyclicCatalog);

            KeywordParseResult ab = parser.Parse("[甲词]");
            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(ab.Keywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(ab.ExpandedKeywords),
                "A<->B 循环引用必须被 visited 去重截断，各仅出现一次。");
            Assert.AreEqual(2, ab.ExpandedKeywords.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());

            KeywordParseResult bothSeeds = parser.Parse("[甲词]与[乙词]");
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(bothSeeds.ExpandedKeywords),
                "双入口种子进入同一环时不应重复展开。");

            KeywordParseResult selfLoop = parser.Parse("[丙词]");
            CollectionAssert.AreEqual(new[] { "丙词" }, DisplayNames(selfLoop.ExpandedKeywords));

            KeywordParseResult nestedCycle = parser.Parse("[甲词]触发[丁词]");
            CollectionAssert.AreEqual(new[] { "甲词", "丁词", "乙词", "丙词" }, DisplayNames(nestedCycle.ExpandedKeywords));
            Assert.AreEqual(4, nestedCycle.ExpandedKeywords.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        }

        // ==================================================================
        // Part 5: 纯净度与封装不变量
        // ==================================================================

        [Test]
        public void T12_CoreTypes_RemainImmutableAndFreeOfUnityEngineDependencies()
        {
            Assembly coreAssembly = typeof(CharacterProfile).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);

            bool referencesUnityEngine = coreAssembly
                .GetReferencedAssemblies()
                .Any(a => a.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)
                    || a.Name.StartsWith("UnityEditor", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(referencesUnityEngine, "StarGrid.Core 不得引用 UnityEngine / UnityEditor。");

            Type[] types =
            {
                typeof(CharacterProfile),
                typeof(CharacterProfileCatalog),
                typeof(KeywordDefinition),
                typeof(KeywordCatalog),
                typeof(KeywordTextParser)
            };

            foreach (Type type in types)
            {
                var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                foreach (FieldInfo field in fields)
                {
                    if (field.IsLiteral)
                    {
                        continue;
                    }

                    Assert.IsTrue(field.IsPrivate, $"{type.Name}.{field.Name} 必须为 private。");
                    Assert.IsTrue(field.IsInitOnly, $"{type.Name}.{field.Name} 必须为 readonly。");
                }

                var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                foreach (PropertyInfo prop in props)
                {
                    Assert.IsNull(prop.GetSetMethod(nonPublic: false), $"{type.Name}.{prop.Name} 不应暴露 public setter。");
                }
            }
        }
    }
}
