using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T12 / T12.5 / T14.5 角色实例化与词条精确化 EditMode 单元测试：
    /// 1) CharacterProfileCatalog：18 组档案非空（普攻 + 大招 + 职业被动拆分）、DisplayName 唯一、无未实装词条字眼、未知 UnitId 按 RoleType/TeamSide 兜底；T15.7 起 18 份档案被动均为 1./2./3. 三层结构且每层带 【】 词条标记；
    /// 2) CharacterBase：profile == null 时确定性解析，显式传入 profile 优先；
    /// 3) KeywordCatalog：33 项词条（4 核心乘区 + 8 常驻 + 4 单次 + 6 属性与护盾 + 3 大招点数 + 4 回合概念 + 4 职业被动）Id/DisplayName 唯一、RelatedKeywordIds 无悬空引用；
    /// 4) KeywordTextParser：【效果名】 / 【效果名-数值】 令牌解析、动态数值说明渲染、首次出现去重、未知令牌原样保留、二级关联递归展开与环路/深度防护。
    /// </summary>
    [TestFixture]
    public class T12CharacterAndKeywordTests
    {
        private static readonly string[] ExpectedKeywordIds =
        {
            "kw_dmg_up",
            "kw_dmg_down",
            "kw_dmg_taken_up",
            "kw_dmg_taken_down",
            "kw_crit_dmg_up",
            "kw_crit_dmg_down",
            "kw_block_up",
            "kw_block_down",
            "kw_crit_rate_up",
            "kw_crit_rate_down",
            "kw_pierce_rate_up",
            "kw_pierce_rate_down",
            "kw_crit_charge",
            "kw_crit_fatigue",
            "kw_pierce_charge",
            "kw_pierce_fatigue",
            "kw_battle_surge",
            "kw_atk_up",
            "kw_atk_down",
            "kw_def_up",
            "kw_def_down",
            "kw_spd_up",
            "kw_spd_down",
            "kw_shield",
            "kw_spirit_shield",
            "kw_point_gain",
            "kw_point_loss",
            "kw_point_drain",
            "kw_ally_major_turn",
            "kw_ally_minor_turn",
            "kw_full_major_turn",
            "kw_full_minor_turn",
            "kw_passive_dps",
            "kw_passive_tank",
            "kw_passive_balanced",
            "kw_passive_speedster",
            "kw_element_attach",
            "kw_element_convert",
            "kw_element_clear",
            "kw_freeze",
            "kw_burning",
            "kw_electro_charged",
            "kw_parasite",
            "kw_crystal_shield",
            "kw_hp_supply",
            "kw_hp_regen",
            "kw_assist_attack",
            "kw_assist_reserve",
            "kw_multi_hit",
            "kw_aoe_extra",
            "kw_focus_redirect",
            "kw_point_reserve",
            "kw_spirit_shackle",
            "kw_shackle_resist",
            "kw_flat_dmg_up",
            "kw_flat_dmg_down",
            "kw_hp_boost",
            "kw_block_power",
            "kw_death_revive",
            "kw_stealth",
            "kw_extra_turn",
            "kw_boss_trait",
            "kw_heal_reduction",
            "kw_concept_star_freq",
            "kw_concept_star_law",
            "kw_concept_star_aegis",
            "kw_concept_seven_elements",
            "kw_concept_resonance",
            "kw_concept_star_awakener",
            "kw_concept_star_seer"
        };

        private static readonly string[] ExpectedKeywordDisplayNames =
        {
            "伤害提升",
            "伤害降低",
            "受伤提升",
            "受伤降低",
            "暴伤提升",
            "暴伤降低",
            "格挡强化",
            "格挡削弱",
            "暴击提升",
            "暴击降低",
            "破击提升",
            "破击降低",
            "暴击蓄力",
            "暴击乏力",
            "破击蓄力",
            "破击乏力",
            "战役激增",
            "攻击提升",
            "攻击降低",
            "防御提升",
            "防御降低",
            "速度提升",
            "速度降低",
            "护盾",
            "灵盾",
            "点数获取",
            "点数降低",
            "点数汲取",
            "己方大回合",
            "己方小回合",
            "完整大回合",
            "完整小回合",
            "主攻被动",
            "坦克被动",
            "均衡被动",
            "速攻被动",
            "元素附着",
            "元素转化",
            "元素摆脱",
            "冻结",
            "燃烧",
            "电流感应",
            "寄生",
            "结晶护盾",
            "生命补给",
            "生命恢复",
            "连携",
            "连携储备",
            "连击",
            "群攻",
            "集中",
            "点数储备",
            "灵力枷锁",
            "枷锁抵抗",
            "固伤提升",
            "固伤降低",
            "生命提升",
            "格挡之力",
            "死亡复生",
            "隐身",
            "回合获取",
            "boss特性",
            "疗愈衰减",
            "星频",
            "星律",
            "星御",
            "七元法则",
            "共振",
            "星启",
            "星视"
        };

        private static readonly string[] ForbiddenLegacyTerms =
        {
            // T23：固伤提升 / 固伤降低 / 连击 / 群攻 已作为正式词条重新引入，不再属于禁用旧词
            "无视防御",
            // T15.8：灵盾已重新作为正式词条（kw_spirit_shield）引入，不再属于禁用旧词
            // T28.1：死亡复生已作为正式词条（kw_death_revive）引入，不再属于禁用旧词
            "崩甲",
            "强化消除",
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
                && !string.IsNullOrWhiteSpace(profile.BasicAttackName)
                && !string.IsNullOrWhiteSpace(profile.BasicAttackDescription)
                && !string.IsNullOrWhiteSpace(profile.UltimateName)
                && !string.IsNullOrWhiteSpace(profile.UltimateDescription);
        }

        private static void AssertProfileValuesEqual(CharacterProfile expected, CharacterProfile actual)
        {
            Assert.IsNotNull(expected);
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.DisplayName, actual.DisplayName);
            Assert.AreEqual(expected.Title, actual.Title);
            Assert.AreEqual(expected.BasicAttackName, actual.BasicAttackName);
            Assert.AreEqual(expected.BasicAttackDescription, actual.BasicAttackDescription);
            Assert.AreEqual(expected.UltimateName, actual.UltimateName);
            Assert.AreEqual(expected.UltimateDescription, actual.UltimateDescription);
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
                int open = text.IndexOf(KeywordTextParser.TokenOpenBracket, index);
                if (open < 0)
                {
                    yield break;
                }

                int close = text.IndexOf(KeywordTextParser.TokenCloseBracket, open + 1);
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

        private static bool IsRegisteredToken(KeywordCatalog catalog, string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            if (catalog.TryGetByDisplayName(token, out _))
            {
                return true;
            }

            // T14.5 支持 【效果名-数值】 令牌：按首个 '-' 切分后解析基础效果名
            int dashIndex = token.IndexOf('-');
            if (dashIndex > 0 && dashIndex < token.Length - 1)
            {
                string baseName = token.Substring(0, dashIndex).Trim();
                string suffix = token.Substring(dashIndex + 1).Trim();
                if (!string.IsNullOrEmpty(baseName)
                    && !string.IsNullOrEmpty(suffix)
                    && catalog.TryGetByDisplayName(baseName, out _))
                {
                    return true;
                }
            }

            return false;
        }

        private static HashSet<string> CustomKeywordNames(CharacterProfile profile)
        {
            return profile.CustomKeywords != null && profile.CustomKeywords.Count > 0
                ? new HashSet<string>(profile.CustomKeywords.Select(k => k.Name), StringComparer.Ordinal)
                : null;
        }

        // ==================================================================
        // Part 1: CharacterProfileCatalog
        // ==================================================================

        [Test]
        public void CharacterProfileCatalog_Default_HasAllRegisteredProfilesWithUniqueDisplayNames()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.CreateDefault();
            KeywordCatalog keywordCatalog = KeywordCatalog.CreateDefault();
            ICharacterDatabase database = CharacterDatabase.Default;

            Assert.Greater(database.Count, 0);
            Assert.AreEqual(database.Count, catalog.ProfilesByUnitId.Count);
            Assert.AreEqual(CharacterProfileCatalog.Default.ProfilesByUnitId.Count, catalog.ProfilesByUnitId.Count);
            Assert.AreEqual(CharacterTemplateCatalog.Default.Count, catalog.PlayerRosterUnitIds.Count);
            string[] profileUnitIds = catalog.ProfilesByUnitId.Keys.ToArray();

            var seenDisplayNames = new HashSet<string>(StringComparer.Ordinal);
            var seenBasicNames = new HashSet<string>(StringComparer.Ordinal);
            var seenUltimateNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (string unitId in profileUnitIds)
            {
                Assert.IsTrue(catalog.ProfilesByUnitId.TryGetValue(unitId, out CharacterProfile profile), "缺少档案：" + unitId);
                Assert.IsTrue(AllProfileFieldsNonEmpty(profile), "档案字段为空：" + unitId);
                Assert.IsNotNull(profile.PassiveName, "PassiveName 不应为 null：" + unitId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassiveDescription), "PassiveDescription 空值回退缺失：" + unitId);
                Assert.IsTrue(profile.HasStructuredPassive, "T15.7 档案应配置结构化三层被动：" + unitId);
                StringAssert.StartsWith("1. ", profile.PassiveDescription, "被动描述应以第 1 层开头：" + unitId);
                StringAssert.Contains("\n2. ", profile.PassiveDescription, "被动描述缺少第 2 层结构：" + unitId);
                StringAssert.Contains("\n3. ", profile.PassiveDescription, "被动描述缺少第 3 层结构：" + unitId);
                StringAssert.Contains("【", profile.PassiveDescription, "被动描述缺少 【】 词条标记：" + unitId);
                StringAssert.Contains("】", profile.PassiveDescription, "被动描述缺少 【】 词条标记：" + unitId);
                Assert.AreEqual(profile.DisplayName, profile.DisplayName.Trim(), "DisplayName 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.Title, profile.Title.Trim(), "Title 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.BasicAttackName, profile.BasicAttackName.Trim(), "BasicAttackName 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.BasicAttackDescription, profile.BasicAttackDescription.Trim(), "BasicAttackDescription 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.UltimateName, profile.UltimateName.Trim(), "UltimateName 未去除首尾空白：" + unitId);
                Assert.AreEqual(profile.UltimateDescription, profile.UltimateDescription.Trim(), "UltimateDescription 未去除首尾空白：" + unitId);
                Assert.IsTrue(seenDisplayNames.Add(profile.DisplayName), "DisplayName 重复：" + profile.DisplayName);
                seenBasicNames.Add(profile.BasicAttackName);
                seenUltimateNames.Add(profile.UltimateName);

                if (profile.UltimateEffects.Count == 0)
                {
                    StringAssert.Contains("大招·待实装", profile.UltimateDescription, "未实装结构化大招的角色描述应注明待实装：" + unitId);
                }
                else
                {
                    Assert.IsFalse(
                        profile.UltimateDescription.Contains("大招·待实装"),
                        $"已配置结构化大招效果的角色不应再标注待实装：{unitId}");
                }

                string combinedDesc = profile.BasicAttackDescription + "\n" + profile.UltimateDescription;
                foreach (string forbidden in ForbiddenLegacyTerms)
                {
                    Assert.IsFalse(
                        combinedDesc.Contains(forbidden),
                        $"角色 {unitId} 描述不应包含未实装字眼 [{forbidden}]：{combinedDesc}");
                }

                HashSet<string> customNames = CustomKeywordNames(profile);
                foreach (string bracketName in ExtractBracketNames(combinedDesc))
                {
                    if (customNames != null && customNames.Contains(bracketName))
                    {
                        continue;
                    }

                    Assert.IsTrue(
                        IsRegisteredToken(keywordCatalog, bracketName),
                        $"角色 {unitId} 引用了非保留词条 【{bracketName}】");
                }
            }

            Assert.AreEqual(profileUnitIds.Length, seenDisplayNames.Count);
            Assert.IsTrue(seenBasicNames.Count >= 10, "普攻名区分度过低，仅 " + seenBasicNames.Count + " 个不同名称。");
            Assert.IsTrue(seenUltimateNames.Count >= 10, "大招名区分度过低，仅 " + seenUltimateNames.Count + " 个不同名称。");

            // 我方默认 Roster 与模板目录及角色数据库登记保持一致
            Assert.AreEqual(CharacterTemplateCatalog.Default.Count, catalog.PlayerRosterUnitIds.Count);
            Assert.AreEqual(catalog.PlayerRosterUnitIds.Count, catalog.PlayerRosterUnitIds.Distinct(StringComparer.Ordinal).Count());
            for (int i = 0; i < catalog.PlayerRosterUnitIds.Count; i++)
            {
                string rosterId = catalog.PlayerRosterUnitIds[i];
                Assert.IsTrue(
                    rosterId.StartsWith("星灵_", StringComparison.Ordinal)
                    || rosterId.StartsWith("寂灭_", StringComparison.Ordinal),
                    "Roster ID 异常：" + rosterId);
                Assert.IsTrue(catalog.ProfilesByUnitId.ContainsKey(rosterId), "Roster 单位缺少档案：" + rosterId);
            }

            // 默认关卡配置中全部敌方与 Boss 的 UnitId 必须在角色档案目录中存在
            ConfigDataDto configSnapshot = DefaultConfigSnapshot.Create();
            int enemyReferenceCount = 0;
            for (int stageIndex = 0; stageIndex < configSnapshot.Stages.Count; stageIndex++)
            {
                IReadOnlyList<EnemySpawnConfigDto> enemies = configSnapshot.Stages[stageIndex].Enemies;
                for (int enemyIndex = 0; enemyIndex < enemies.Count; enemyIndex++)
                {
                    EnemySpawnConfigDto enemy = enemies[enemyIndex];
                    Assert.IsTrue(
                        catalog.ProfilesByUnitId.ContainsKey(enemy.UnitId),
                        "关卡敌方缺少角色档案：" + enemy.UnitId);
                    enemyReferenceCount++;
                }
            }

            Assert.Greater(enemyReferenceCount, 0);
            Assert.IsTrue(
                catalog.ProfilesByUnitId.ContainsKey(configSnapshot.BossPhase.BossUnitId),
                "Boss 阶段配置缺少角色档案：" + configSnapshot.BossPhase.BossUnitId);

            // 关键角色可定位（T15.5：效果令牌均带具体数值后缀）
            Assert.AreEqual("磐岩·黄金", catalog.ProfilesByUnitId["星灵_磐岩黄金"].DisplayName);
            Assert.AreEqual("九重齿轮主脑", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].DisplayName);
            StringAssert.Contains("Boss", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].Title);
            StringAssert.Contains("【伤害提升-30】", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].BasicAttackDescription);
            StringAssert.Contains("【受伤提升-40】", catalog.ProfilesByUnitId["BOSS_九重齿轮主脑"].UltimateDescription);

            Assert.IsTrue(catalog.TryGetProfile("  星灵_磐岩黄金  ", out CharacterProfile trimmedHit));
            Assert.AreEqual("磐岩·黄金", trimmedHit.DisplayName);
            Assert.IsFalse(catalog.TryGetProfile(null, out _));
            Assert.IsFalse(catalog.TryGetProfile("   ", out _));
            Assert.IsFalse(catalog.TryGetProfile("不存在的单位", out _));
        }

        [Test]
        public void CharacterProfileCatalog_T15_7_PassiveDescriptions_HaveThreeLayerStructureAndKeywordTokens()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.CreateDefault();
            KeywordCatalog keywordCatalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(CharacterDatabase.Default.Count, catalog.ProfilesByUnitId.Count);
            string[] profileUnitIds = catalog.ProfilesByUnitId.Keys.ToArray();
            Assert.Greater(profileUnitIds.Length, 0);

            foreach (string unitId in profileUnitIds)
            {
                Assert.IsTrue(catalog.ProfilesByUnitId.TryGetValue(unitId, out CharacterProfile profile), "缺少档案：" + unitId);

                // 三层数据完整
                Assert.IsTrue(profile.HasStructuredPassive, "档案未配置结构化三层被动：" + unitId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassiveRoleLayer), "缺少第 1 层（共有职业层）：" + unitId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassivePersistentLayer), "缺少第 2 层（共有效果池长期层）：" + unitId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(profile.PassiveTriggerLayer), "缺少第 3 层（短期/角色专属触发层）：" + unitId);

                // PassiveDescription 必须等于按三层规范拼接的结果
                string expected = CharacterProfile.FormatThreeLayerPassiveDescription(
                    profile.PassiveRoleLayer,
                    profile.PassivePersistentLayer,
                    profile.PassiveTriggerLayer);
                Assert.AreEqual(expected, profile.PassiveDescription, "三层被动拼接结果不一致：" + unitId);

                string[] lines = profile.PassiveDescription.Split('\n');
                Assert.AreEqual(3, lines.Length, "被动描述应为 1./2./3. 三行：" + unitId + " -> " + profile.PassiveDescription);
                Assert.IsTrue(lines[0].StartsWith("1. ", StringComparison.Ordinal), "第 1 行缺少 1. 前缀：" + unitId);
                Assert.IsTrue(lines[1].StartsWith("2. ", StringComparison.Ordinal), "第 2 行缺少 2. 前缀：" + unitId);
                Assert.IsTrue(lines[2].StartsWith("3. ", StringComparison.Ordinal), "第 3 行缺少 3. 前缀：" + unitId);
                Assert.AreEqual(profile.PassiveRoleLayer, lines[0].Substring(3), "第 1 层内容不匹配：" + unitId);
                Assert.AreEqual(profile.PassivePersistentLayer, lines[1].Substring(3), "第 2 层内容不匹配：" + unitId);
                Assert.AreEqual(profile.PassiveTriggerLayer, lines[2].Substring(3), "第 3 层内容不匹配：" + unitId);

                // 第 1 层为职业层，必含四类职业被动令牌之一（角色专属被动名由 PassiveName 单独承载）
                bool hasRolePassiveToken = lines[0].Contains("【坦克被动】")
                    || lines[0].Contains("【均衡被动】")
                    || lines[0].Contains("【主攻被动】")
                    || lines[0].Contains("【速攻被动】");
                Assert.IsTrue(hasRolePassiveToken, "第 1 层应包含职业被动令牌：" + unitId + " -> " + lines[0]);

                // 每一层都必须含 【】 词条标记，且所有令牌均为已登记词条
                HashSet<string> customNames = CustomKeywordNames(profile);
                foreach (string line in lines)
                {
                    int open = line.IndexOf('【');
                    int close = line.IndexOf('】');
                    Assert.IsTrue(open >= 0 && close > open + 1, "被动层缺少 【】 词条标记：" + unitId + " -> " + line);

                    foreach (string bracketName in ExtractBracketNames(line))
                    {
                        if (customNames != null && customNames.Contains(bracketName))
                        {
                            continue;
                        }

                        Assert.IsTrue(
                            IsRegisteredToken(keywordCatalog, bracketName),
                            $"角色 {unitId} 被动引用了非保留词条 【{bracketName}】");
                    }
                }
            }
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

            var roleBasicNames = new HashSet<string>(StringComparer.Ordinal);
            var roleUltimateNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (RoleType role in Enum.GetValues(typeof(RoleType)).Cast<RoleType>())
            {
                CharacterProfile roleSample = catalog.Resolve("未知单位_Alpha", role, TeamSide.Player);
                Assert.IsTrue(
                    roleBasicNames.Add(roleSample.BasicAttackName),
                    "不同 RoleType 的兜底普攻名应可区分：" + role);
                Assert.IsTrue(
                    roleUltimateNames.Add(roleSample.UltimateName),
                    "不同 RoleType 的兜底大招名应可区分：" + role);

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

            Assert.AreEqual(4, roleBasicNames.Count);
            Assert.AreEqual(4, roleUltimateNames.Count);
        }

        [Test]
        public void CharacterProfileCatalog_ResolveForUnit_ThrowsOnNull_AndPrefersExplicitCharacterBaseProfile()
        {
            Assert.Throws<ArgumentNullException>(() => CharacterProfileCatalog.ResolveForUnit(null));

            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;

            CharacterBase catalogBacked = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_磐岩黄金");
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_磐岩黄金"], catalogBacked.Profile);
            Assert.AreSame(catalogBacked.Profile, CharacterProfileCatalog.ResolveForUnit(catalogBacked));

            CharacterProfile explicitProfile = new CharacterProfile(
                "自定义测试角色",
                "测试称号",
                "测试普攻",
                "攻击目标并获得[伤害提升]。",
                "测试大招",
                "对目标施加[受伤提升]（大招·待实装）。");
            CharacterBase explicitUnit = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_磐岩黄金", profile: explicitProfile);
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

            CharacterBase first = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_磐岩黄金");
            CharacterBase second = CreateUnit(RoleType.Tank, TeamSide.Player, "星灵_磐岩黄金");

            Assert.IsTrue(AllProfileFieldsNonEmpty(first.Profile));
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_磐岩黄金"], first.Profile);
            Assert.AreSame(first.Profile, second.Profile, "同一已登记 UnitId 应确定性解析为同一档案实例。");
            Assert.AreEqual("磐岩·黄金", first.Profile.DisplayName);
            Assert.AreEqual("鎏金壁垒", first.Profile.Title);
            Assert.AreEqual("岩锤重击", first.Profile.BasicAttackName);
            Assert.AreEqual("鎏金敕令", first.Profile.UltimateName);
            StringAssert.Contains("100% 攻击力伤害", first.Profile.BasicAttackDescription);
            StringAssert.Contains("【元素附着】", first.Profile.UltimateDescription);

            // 覆盖角色数据库中登记的全部 UnitId
            foreach (string unitId in CharacterProfileCatalog.Default.ProfilesByUnitId.Keys)
            {
                TeamSide side = (unitId.StartsWith("星灵_", StringComparison.Ordinal) || unitId.StartsWith("寂灭_", StringComparison.Ordinal))
                    ? TeamSide.Player
                    : TeamSide.Enemy;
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
            Assert.AreNotEqual(unknownA.Profile.BasicAttackDescription, unknownDifferentRole.Profile.BasicAttackDescription);
        }

        [Test]
        public void CharacterBase_ExplicitProfile_TakesPrecedenceOverCatalog()
        {
            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;
            CharacterProfile explicitProfile = new CharacterProfile(
                "自定义角色·星",
                "自定义称号",
                "自定义普攻",
                "造成伤害并触发[伤害提升]。",
                "自定义大招",
                "对目标施加[伤害降低]与[受伤提升]（大招·待实装）。");

            CharacterBase unitWithKnownId = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_磐岩黄金", profile: explicitProfile);

            Assert.AreSame(explicitProfile, unitWithKnownId.Profile, "显式传入 profile 必须原样保留。");
            Assert.AreEqual("自定义角色·星", unitWithKnownId.Profile.DisplayName);
            Assert.AreEqual("自定义称号", unitWithKnownId.Profile.Title);
            Assert.AreEqual("自定义普攻", unitWithKnownId.Profile.BasicAttackName);
            Assert.AreEqual("自定义大招", unitWithKnownId.Profile.UltimateName);
            Assert.AreNotEqual(catalog.ProfilesByUnitId["星灵_磐岩黄金"].DisplayName, unitWithKnownId.Profile.DisplayName);

            CharacterBase unitWithUnknownId = CreateUnit(RoleType.Speedster, TeamSide.Player, "S9_未知机兵", profile: explicitProfile);
            Assert.AreSame(explicitProfile, unitWithUnknownId.Profile);
            Assert.AreEqual("自定义称号", unitWithUnknownId.Profile.Title);

            // 不传 profile（默认 null）时同一 UnitId 仍回退到目录档案，证明显式参数是唯一覆盖路径
            CharacterBase defaultUnit = CreateUnit(RoleType.DPS, TeamSide.Enemy, "星灵_磐岩黄金");
            Assert.AreSame(catalog.ProfilesByUnitId["星灵_磐岩黄金"], defaultUnit.Profile);
        }

        [Test]
        public void T12_ValueObjects_ValidateAndTrimInputs()
        {
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile(null, "称号", "普攻", "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("   ", "称号", "普攻", "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", null, "普攻", "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "  ", "普攻", "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", null, "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "  ", "普攻描述", "大招", "大招描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", "普攻", null, "大招", "大招描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "普攻", "  ", "大招", "大招描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", "普攻", "普攻描述", null, "大招描述"));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "普攻", "普攻描述", "  ", "大招描述"));
            Assert.Throws<ArgumentNullException>(() => new CharacterProfile("名称", "称号", "普攻", "普攻描述", "大招", null));
            Assert.Throws<ArgumentException>(() => new CharacterProfile("名称", "称号", "普攻", "普攻描述", "大招", "  "));

            CharacterProfile trimmed = new CharacterProfile(
                "  星辉·凛  ",
                "  中排策应 ",
                " 星轨光矢 ",
                " 普攻描述 ",
                " 星轨协奏 ",
                " 大招描述 ");
            Assert.AreEqual("星辉·凛", trimmed.DisplayName);
            Assert.AreEqual("中排策应", trimmed.Title);
            Assert.AreEqual("星轨光矢", trimmed.BasicAttackName);
            Assert.AreEqual("普攻描述", trimmed.BasicAttackDescription);
            Assert.AreEqual("星轨协奏", trimmed.UltimateName);
            Assert.AreEqual("大招描述", trimmed.UltimateDescription);

            // T12.6 被动字段：旧 6 参构造默认空名 + “待实装”，null/空白输入完全安全，显式值去首尾空白
            CharacterProfile passiveDefault = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述");
            Assert.AreEqual(string.Empty, passiveDefault.PassiveName);
            Assert.AreEqual("待实装", passiveDefault.PassiveDescription);

            CharacterProfile passiveNullSafe = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: null, passiveDescription: null);
            Assert.AreEqual(string.Empty, passiveNullSafe.PassiveName);
            Assert.AreEqual("待实装", passiveNullSafe.PassiveDescription);

            CharacterProfile passiveWhitespaceSafe = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: "   ", passiveDescription: " \t ");
            Assert.AreEqual(string.Empty, passiveWhitespaceSafe.PassiveName);
            Assert.AreEqual("待实装", passiveWhitespaceSafe.PassiveDescription);

            CharacterProfile passiveTrimmed = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: "  星核余晖  ", passiveDescription: "  回合开始时获得[伤害提升]。 ");
            Assert.AreEqual("星核余晖", passiveTrimmed.PassiveName);
            Assert.AreEqual("回合开始时获得[伤害提升]。", passiveTrimmed.PassiveDescription);

            // T15.7 三层被动：仅传三层数据时自动拼接 1./2./3. 文案，显式 passiveDescription 优先，空白层被去空白
            CharacterProfile layered = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: "坦克被动",
                passiveRoleLayer: "  拥有【坦克被动】;  ",
                passivePersistentLayer: " 拥有【受伤降低-20】; ",
                passiveTriggerLayer: " 回合开始时获得【护盾-120】; ");
            Assert.IsTrue(layered.HasStructuredPassive);
            Assert.AreEqual("拥有【坦克被动】;", layered.PassiveRoleLayer);
            Assert.AreEqual("拥有【受伤降低-20】;", layered.PassivePersistentLayer);
            Assert.AreEqual("回合开始时获得【护盾-120】;", layered.PassiveTriggerLayer);
            Assert.AreEqual(
                "1. 拥有【坦克被动】;\n2. 拥有【受伤降低-20】;\n3. 回合开始时获得【护盾-120】;",
                layered.PassiveDescription);

            CharacterProfile missingMiddleLayer = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: "坦克被动",
                passiveRoleLayer: "拥有【坦克被动】;",
                passivePersistentLayer: "   ",
                passiveTriggerLayer: "回合开始时获得【护盾-120】;");
            Assert.IsTrue(missingMiddleLayer.HasStructuredPassive);
            Assert.AreEqual(string.Empty, missingMiddleLayer.PassivePersistentLayer);
            Assert.AreEqual(
                "1. 拥有【坦克被动】;\n2. 回合开始时获得【护盾-120】;",
                missingMiddleLayer.PassiveDescription);

            CharacterProfile explicitWins = new CharacterProfile(
                "名称", "称号", "普攻", "普攻描述", "大招", "大招描述",
                passiveName: "坦克被动",
                passiveDescription: "  自定义被动说明  ",
                passiveRoleLayer: "拥有【坦克被动】;",
                passivePersistentLayer: "拥有【受伤降低-20】;",
                passiveTriggerLayer: "回合开始时获得【护盾-120】;");
            Assert.AreEqual("自定义被动说明", explicitWins.PassiveDescription);
            Assert.IsTrue(explicitWins.HasStructuredPassive);

            Assert.AreEqual(
                "待实装",
                CharacterProfile.FormatThreeLayerPassiveDescription(null, "   ", null));

            // 被动字段只读：不暴露 public setter
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.PassiveName)).GetSetMethod(nonPublic: false));
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.PassiveDescription)).GetSetMethod(nonPublic: false));
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.PassiveRoleLayer)).GetSetMethod(nonPublic: false));
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.PassivePersistentLayer)).GetSetMethod(nonPublic: false));
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.PassiveTriggerLayer)).GetSetMethod(nonPublic: false));
            Assert.IsNull(typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.HasStructuredPassive)).GetSetMethod(nonPublic: false));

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
        public void KeywordCatalog_Default_Has33KeywordsWithUniqueIdsAndNames()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(70, catalog.Count);
            Assert.AreEqual(70, catalog.All.Count);
            Assert.AreEqual(70, KeywordCatalog.Default.Count);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var displayNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (KeywordDefinition def in catalog.All)
            {
                Assert.IsNotNull(def);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.Id));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription));
                bool isPassive = def.Id.StartsWith("kw_passive_", StringComparison.Ordinal);
                bool isTurnConcept = def.Id.EndsWith("_turn", StringComparison.Ordinal)
                    && !StringComparer.Ordinal.Equals(def.Id, "kw_extra_turn");
                bool isElementAttach = StringComparer.Ordinal.Equals(def.Id, "kw_element_attach");
                bool isT21NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_element_clear")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_freeze")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_electro_charged")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_parasite");
                bool isT23NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_assist_attack")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_focus_redirect")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_point_reserve")
                    || StringComparer.Ordinal.Equals(def.Id, "kw_spirit_shackle");
                bool isT28NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_element_convert");
                bool isT35NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_stealth");
                bool isT39NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_boss_trait");
                bool isT44NonStackable = StringComparer.Ordinal.Equals(def.Id, "kw_burning");
                bool isConceptKeyword = def.Id.StartsWith("kw_concept_", StringComparison.Ordinal);
                if (!isTurnConcept && !isConceptKeyword)
                {
                    Assert.IsTrue(def.ShortDescription.Contains("【") && def.ShortDescription.Contains("】"),
                        "词条说明应包含明确 【效果名】 示例：" + def.Id);
                }

                Assert.AreEqual(!isPassive && !isTurnConcept && !isElementAttach && !isT21NonStackable && !isT23NonStackable && !isT28NonStackable && !isT35NonStackable && !isT39NonStackable && !isT44NonStackable && !isConceptKeyword, def.IsStackable, "仅 4 项职业被动、4 项回合概念、元素附着、元素转化、T21/T23/T28/T35/T39/T44 及概念词条不可叠层：" + def.Id);
                Assert.IsTrue(Enum.IsDefined(typeof(KeywordCategory), def.Category), "非法分类：" + def.Id);
                Assert.IsTrue(ids.Add(def.Id), "词条 Id 重复：" + def.Id);
                Assert.IsTrue(displayNames.Add(def.DisplayName), "词条 DisplayName 重复：" + def.DisplayName);
                Assert.AreEqual(def.Id, def.Id.Trim());
                Assert.AreEqual(def.DisplayName, def.DisplayName.Trim());

                foreach (string forbidden in ForbiddenLegacyTerms)
                {
                    Assert.IsFalse(def.Id.Contains(forbidden), $"词条 Id 残留已裁剪关键词：{def.Id} -> {forbidden}");
                    Assert.IsFalse(def.DisplayName.Contains(forbidden), $"词条名残留已裁剪关键词：{def.DisplayName} -> {forbidden}");
                    Assert.IsFalse(def.ShortDescription.Contains(forbidden), $"词条说明残留已裁剪关键词：{def.Id} -> {forbidden}");
                }

                Assert.IsTrue(catalog.TryGetById(def.Id, out KeywordDefinition byId));
                Assert.AreSame(def, byId);
                Assert.IsTrue(catalog.TryGetByDisplayName(def.DisplayName, out KeywordDefinition byName));
                Assert.AreSame(def, byName);
            }

            CollectionAssert.AreEquivalent(ExpectedKeywordIds, catalog.All.Select(d => d.Id).ToArray());
            CollectionAssert.AreEquivalent(ExpectedKeywordDisplayNames, catalog.All.Select(d => d.DisplayName).ToArray());

            // 校验 4 项核心词条的直观数值符号示例
            Assert.IsTrue(catalog.TryGetById("kw_dmg_up", out KeywordDefinition dmgUp));
            StringAssert.Contains("伤害提升-80", dmgUp.ShortDescription);
            Assert.IsTrue(catalog.TryGetById("kw_dmg_down", out KeywordDefinition dmgDown));
            StringAssert.Contains("伤害降低-30", dmgDown.ShortDescription);
            Assert.IsTrue(catalog.TryGetById("kw_dmg_taken_up", out KeywordDefinition takenUp));
            StringAssert.Contains("受伤提升-80", takenUp.ShortDescription);
            Assert.IsTrue(catalog.TryGetById("kw_dmg_taken_down", out KeywordDefinition takenDown));
            StringAssert.Contains("受伤降低-30", takenDown.ShortDescription);
            Assert.IsTrue(catalog.TryGetById("kw_crit_dmg_up", out KeywordDefinition critDmgUp));
            StringAssert.Contains("暴伤提升-50", critDmgUp.ShortDescription);
            StringAssert.Contains("200%", critDmgUp.ShortDescription);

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
        public void KeywordCatalog_T15_5_IncludesAttributeAndShieldKeywords_WithValueTemplates()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(70, catalog.Count);

            var expected = new[]
            {
                ("kw_atk_up", "攻击提升", KeywordCategory.Attack, "攻击力提升"),
                ("kw_atk_down", "攻击降低", KeywordCategory.Control, "攻击力降低"),
                ("kw_def_up", "防御提升", KeywordCategory.Defense, "防御力提升"),
                ("kw_def_down", "防御降低", KeywordCategory.Control, "防御力降低"),
                ("kw_shield", "护盾", KeywordCategory.Defense, "星御")
            };

            foreach ((string id, string displayName, KeywordCategory category, string descriptionFragment) in expected)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "T15.5 缺少新增词条：" + id);
                Assert.AreEqual(displayName, def.DisplayName);
                Assert.AreEqual(category, def.Category);
                Assert.IsTrue(def.IsStackable, "属性与护盾效果应可叠层：" + id);
                Assert.IsFalse(def.IsCharacterExclusive, "属性与护盾效果应为通用效果：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ValueDescriptionTemplate), "缺少动态数值模板：" + id);
                StringAssert.Contains("{0}", def.ValueDescriptionTemplate, "动态模板应包含 {0} 占位符：" + id);
                StringAssert.Contains(descriptionFragment, def.FormatDescription(10), "动态说明文案不正确：" + id);
            }

            Assert.IsTrue(catalog.TryGetById("kw_shield", out KeywordDefinition shield));
            Assert.AreEqual("获得 400 点星御", shield.FormatDescription(400));
            Assert.IsTrue(catalog.TryGetById("kw_dmg_taken_up", out KeywordDefinition takenUp));
            Assert.AreEqual("受到的伤害提升 40%", takenUp.FormatDescription(40));
        }

        [Test]
        public void KeywordCatalog_T15_8_IncludesSpiritShieldAndTurnKeywords()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            KeywordTextParser parser = DefaultParser();

            Assert.AreEqual(70, catalog.Count);

            // 【灵盾】 属性与护盾类第 6 项：按自身最大生命值百分比计算护盾
            Assert.IsTrue(catalog.TryGetById("kw_spirit_shield", out KeywordDefinition spiritShield));
            Assert.AreEqual("灵盾", spiritShield.DisplayName);
            Assert.AreEqual(KeywordCategory.Defense, spiritShield.Category);
            Assert.IsTrue(spiritShield.IsStackable, "灵盾应可叠层。");
            Assert.IsFalse(spiritShield.IsCharacterExclusive, "灵盾应为通用效果。");
            Assert.IsFalse(string.IsNullOrWhiteSpace(spiritShield.ShortDescription));
            Assert.IsFalse(string.IsNullOrWhiteSpace(spiritShield.ValueDescriptionTemplate), "灵盾缺少动态数值模板。");
            StringAssert.Contains("{0}", spiritShield.ValueDescriptionTemplate);
            Assert.AreEqual("获得最大生命值 30% 的星御", spiritShield.FormatDescription(30));

            // 【灵盾-30】 动态解释：渲染结果包含 30% 与“最大生命值”
            KeywordParseResult spiritResult = parser.Parse("【灵盾-30】");
            Assert.AreEqual(1, spiritResult.Keywords.Count);
            Assert.AreEqual(1, spiritResult.Tokens.Count(t => t.IsKeyword));
            KeywordTextToken spiritToken = spiritResult.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual("【灵盾-30】", spiritToken.Text);
            Assert.AreEqual("kw_spirit_shield", spiritToken.Keyword.Id);
            Assert.AreEqual(30, spiritToken.NumericValue);
            Assert.IsTrue(spiritToken.HasValueSuffix);
            StringAssert.Contains("30%", spiritToken.FormattedDescription);
            StringAssert.Contains("最大生命值", spiritToken.FormattedDescription);
            StringAssert.Contains("星御", spiritToken.FormattedDescription);

            Assert.AreEqual(spiritToken.FormattedDescription, parser.FormatTokenDescription("【灵盾-30】"));
            Assert.IsTrue(parser.TryFormatTokenDescription(
                "【灵盾-30】",
                out string formatted,
                out KeywordDefinition formattedDefinition,
                out string rawSuffix,
                out int? numericValue));
            Assert.AreEqual("kw_spirit_shield", formattedDefinition.Id);
            Assert.AreEqual("30", rawSuffix);
            Assert.AreEqual(30, numericValue);
            StringAssert.Contains("30%", formatted);
            StringAssert.Contains("最大生命值", formatted);

            // 不带数值后缀时回退为静态说明
            Assert.AreEqual(spiritShield.ShortDescription, parser.FormatTokenDescription("【灵盾】"));

            // T15.8 新增 4 个回合词条：均已登记、说明非空、归属特殊分类且不可叠层
            var expectedTurnKeywords = new[]
            {
                ("kw_ally_major_turn", "己方大回合"),
                ("kw_ally_minor_turn", "己方小回合"),
                ("kw_full_major_turn", "完整大回合"),
                ("kw_full_minor_turn", "完整小回合")
            };

            foreach ((string id, string displayName) in expectedTurnKeywords)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition turn), "T15.8 缺少回合词条：" + id);
                Assert.AreEqual(displayName, turn.DisplayName, "回合词条显示名不匹配：" + id);
                Assert.AreEqual(KeywordCategory.Special, turn.Category, "回合词条应归入特殊分类：" + id);
                Assert.IsFalse(turn.IsStackable, "回合概念词条不可叠层：" + id);
                Assert.IsFalse(turn.IsCharacterExclusive, "回合概念词条应为通用概念：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(turn.ShortDescription), "回合词条说明不得为空：" + id);
                StringAssert.Contains("轮次", turn.ShortDescription, "回合词条说明应描述轮次判定范围：" + id);
                Assert.AreEqual(string.Empty, turn.ValueDescriptionTemplate, "回合概念词条不应配置数值模板：" + id);

                Assert.IsTrue(catalog.TryGetByDisplayName(displayName, out KeywordDefinition byName));
                Assert.AreSame(turn, byName);

                KeywordParseResult parsedTurn = parser.Parse("【" + displayName + "】");
                Assert.AreEqual(1, parsedTurn.Keywords.Count, "回合词条令牌未被解析：" + displayName);
                Assert.AreEqual(id, parsedTurn.Keywords[0].Id);
                Assert.AreEqual("【" + displayName + "】", parsedTurn.Tokens.Single().Text);
            }
        }

        [Test]
        public void KeywordCatalog_RelatedKeywordIds_HaveNoDanglingReferences()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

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
                }

                // ShortDescription 中内嵌的 【效果名】 也必须能在目录中查到，避免文本层悬空引用
                foreach (string embeddedName in ExtractBracketNames(def.ShortDescription))
                {
                    Assert.IsTrue(
                        IsRegisteredToken(catalog, embeddedName),
                        "说明文本存在未登记词条令牌：" + def.Id + " -> 【" + embeddedName + "】");
                }
            }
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
            const string text = "造成伤害并附加【受伤提升】与【伤害提升】，重复【受伤提升】";

            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(text, result.OriginalText);
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)), "Token 拼接必须完整还原原文。");

            // 首次出现顺序：【受伤提升, 伤害提升】
            CollectionAssert.AreEqual(new[] { "受伤提升", "伤害提升" }, DisplayNames(result.Keywords));
            Assert.AreEqual(2, result.Keywords.Count);
            Assert.AreEqual("kw_dmg_taken_up", result.Keywords[0].Id);
            Assert.AreEqual("kw_dmg_up", result.Keywords[1].Id);

            KeywordTextToken[] keywordTokens = result.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(3, keywordTokens.Length);
            CollectionAssert.AreEqual(new[] { "【受伤提升】", "【伤害提升】", "【受伤提升】" }, keywordTokens.Select(t => t.Text).ToArray());
            Assert.AreEqual("kw_dmg_taken_up", keywordTokens[0].Keyword.Id);
            Assert.AreEqual("kw_dmg_up", keywordTokens[1].Keyword.Id);
            Assert.AreEqual("kw_dmg_taken_up", keywordTokens[2].Keyword.Id);
            Assert.IsTrue(result.Tokens.Any(t => !t.IsKeyword && t.Keyword == null && t.Text.Contains("造成伤害")));

            KeywordParseResult repeated = parser.Parse("【受伤降低】【受伤降低】");
            CollectionAssert.AreEqual(new[] { "受伤降低" }, DisplayNames(repeated.Keywords));
            Assert.AreEqual(2, repeated.Tokens.Count(t => t.IsKeyword), "重复令牌仍应各自保留为高亮 Token。");

            KeywordParseResult reverseOrder = parser.Parse("【伤害降低】先手，随后【受伤降低】，再【伤害降低】");
            CollectionAssert.AreEqual(new[] { "伤害降低", "受伤降低" }, DisplayNames(reverseOrder.Keywords));
        }

        [Test]
        public void KeywordTextParser_UnknownKeyword_IsPreservedAsPlainTextWithoutThrowing()
        {
            KeywordTextParser parser = DefaultParser();
            const string text = "触发【未知词条XYZ】与【受伤降低】";

            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(text, result.OriginalText);
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)));
            CollectionAssert.AreEqual(new[] { "受伤降低" }, DisplayNames(result.Keywords));

            KeywordTextToken unknownToken = result.Tokens.FirstOrDefault(t => t.Text.Contains("【未知词条XYZ】"));
            Assert.IsNotNull(unknownToken, "未知词条文本必须原样保留在 Token 序列中。");
            Assert.IsFalse(unknownToken.IsKeyword);
            Assert.IsNull(unknownToken.Keyword);

            KeywordTextToken knownToken = result.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual("【受伤降低】", knownToken.Text);
            Assert.AreEqual("受伤降低", knownToken.Keyword.DisplayName);

            KeywordParseResult onlyUnknown = parser.Parse("【未知词条XYZ】与【另一未知】");
            Assert.AreEqual(0, onlyUnknown.Keywords.Count);
            Assert.AreEqual(0, onlyUnknown.ExpandedKeywords.Count);
            Assert.AreEqual("【未知词条XYZ】与【另一未知】", onlyUnknown.OriginalText);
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

            const string unclosed = "未闭合【受伤降低与【伤害提升";
            KeywordParseResult unclosedResult = parser.Parse(unclosed);
            Assert.AreEqual(unclosed, unclosedResult.OriginalText);
            Assert.AreEqual(unclosed, string.Concat(unclosedResult.Tokens.Select(t => t.Text)));
            Assert.AreEqual(0, unclosedResult.Keywords.Count, "未闭合括号不应误识别为词条。");

            const string emptyBracket = "空括号【】应保留";
            KeywordParseResult emptyBracketResult = parser.Parse(emptyBracket);
            Assert.AreEqual(emptyBracket, emptyBracketResult.OriginalText);
            Assert.AreEqual(0, emptyBracketResult.Keywords.Count);

            // T14.5：旧 [效果名] 方括号格式不再作为词条令牌解析
            const string squareBracketLegacy = "旧格式[受伤降低]应原样保留";
            KeywordParseResult squareBracketResult = parser.Parse(squareBracketLegacy);
            Assert.AreEqual(0, squareBracketResult.Keywords.Count);
            Assert.AreEqual(squareBracketLegacy, string.Concat(squareBracketResult.Tokens.Select(t => t.Text)));

            const string noKeyword = "纯普通文本，没有任何方括号。";
            KeywordParseResult plainResult = parser.Parse(noKeyword);
            Assert.AreEqual(noKeyword, plainResult.OriginalText);
            Assert.AreEqual(1, plainResult.Tokens.Count);
            Assert.AreEqual(noKeyword, plainResult.Tokens[0].Text);
            Assert.IsFalse(plainResult.Tokens[0].IsKeyword);
            Assert.AreEqual(0, plainResult.Keywords.Count);
        }

        [Test]
        public void KeywordTextParser_T15_5_DynamicValueDescriptions_RenderDamageTakenAndShield()
        {
            KeywordTextParser parser = DefaultParser();
            KeywordParseResult result = parser.Parse("【受伤提升-40】与【护盾-400】");

            Assert.AreEqual(2, result.Keywords.Count);
            KeywordTextToken[] keywordTokens = result.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(2, keywordTokens.Length);

            KeywordTextToken takenUpToken = keywordTokens[0];
            Assert.AreEqual("【受伤提升-40】", takenUpToken.Text);
            Assert.AreEqual("kw_dmg_taken_up", takenUpToken.Keyword.Id);
            Assert.AreEqual(40, takenUpToken.NumericValue);
            Assert.IsTrue(takenUpToken.HasValueSuffix);
            StringAssert.Contains("40%", takenUpToken.FormattedDescription);
            StringAssert.Contains("受到的伤害提升", takenUpToken.FormattedDescription);

            KeywordTextToken shieldToken = keywordTokens[1];
            Assert.AreEqual("【护盾-400】", shieldToken.Text);
            Assert.AreEqual("kw_shield", shieldToken.Keyword.Id);
            Assert.AreEqual(400, shieldToken.NumericValue);
            Assert.IsTrue(shieldToken.HasValueSuffix);
            StringAssert.Contains("400", shieldToken.FormattedDescription);
            StringAssert.Contains("星御", shieldToken.FormattedDescription);

            Assert.AreEqual(takenUpToken.FormattedDescription, parser.FormatTokenDescription("【受伤提升-40】"));
            Assert.AreEqual(shieldToken.FormattedDescription, parser.FormatTokenDescription("【护盾-400】"));
            Assert.IsTrue(parser.TryFormatTokenDescription("【护盾-400】", out string formatted, out KeywordDefinition definition, out string rawSuffix, out int? numeric));
            Assert.AreEqual("kw_shield", definition.Id);
            Assert.AreEqual("400", rawSuffix);
            Assert.AreEqual(400, numeric);
            StringAssert.Contains("400", formatted);

            // 不带数值后缀时回退为静态说明；未知令牌返回空串
            KeywordCatalog defaultCatalog = KeywordCatalog.Default;
            Assert.IsTrue(defaultCatalog.TryGetById("kw_dmg_taken_up", out KeywordDefinition staticTakenUp));
            Assert.AreEqual(staticTakenUp.ShortDescription, parser.FormatTokenDescription("【受伤提升】"));
            Assert.AreEqual(string.Empty, parser.FormatTokenDescription("【未知词条XYZ-40】"));
        }

        [Test]
        public void KeywordTextParser_ExpandsRelatedKeywordsRecursively_WithinMaxDepthTwo()
        {
            // 自定义四层链 A -> B -> C -> D：默认深度 2 只展开到 C，不越界到 D
            KeywordCatalog chainCatalog = new KeywordCatalog(new[]
            {
                Def("kw_a", "甲词", KeywordCategory.Attack, "见【乙词】。", false, "kw_b"),
                Def("kw_b", "乙词", KeywordCategory.Attack, "见【丙词】。", false, "kw_c"),
                Def("kw_c", "丙词", KeywordCategory.Attack, "见【丁词】。", false, "kw_d"),
                Def("kw_d", "丁词", KeywordCategory.Attack, "链路末端。")
            });
            KeywordTextParser chainParser = new KeywordTextParser(chainCatalog);

            KeywordParseResult defaultDepth = chainParser.Parse("【甲词】");
            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(defaultDepth.Keywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(defaultDepth.ExpandedKeywords));

            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(chainParser.Parse("【甲词】", 0).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(chainParser.Parse("【甲词】", 1).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(chainParser.Parse("【甲词】", 2).ExpandedKeywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(chainParser.Parse("【甲词】", 5).ExpandedKeywords),
                "超过上限的 maxExpandDepth 应被夹紧到 2 层。");

            IReadOnlyList<KeywordDefinition> expandedDirect = chainParser.ExpandRelatedKeywords(
                new[] { chainCatalog.All[0] },
                2);
            CollectionAssert.AreEqual(new[] { "甲词", "乙词", "丙词" }, DisplayNames(expandedDirect));

            Assert.Throws<ArgumentOutOfRangeException>(() => chainParser.Parse("【甲词】", -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => chainParser.ExpandRelatedKeywords(new[] { chainCatalog.All[0] }, -1));

            Assert.AreEqual(0, chainParser.ExpandRelatedKeywords(null, 2).Count);
            Assert.AreEqual(0, chainParser.ExpandRelatedKeywords(new KeywordDefinition[0], 2).Count);
        }

        [Test]
        public void KeywordTextParser_CyclicRelatedKeywords_TerminatesWithVisitedAndDepthGuard()
        {
            KeywordDefinition a = Def("kw_a", "甲词", KeywordCategory.Attack, "关联【乙词】。", false, "kw_b");
            KeywordDefinition b = Def("kw_b", "乙词", KeywordCategory.Defense, "回指【甲词】。", true, "kw_a");
            KeywordDefinition c = Def("kw_c", "丙词", KeywordCategory.Support, "自指【丙词】。", false, "kw_c");
            KeywordDefinition d = Def("kw_d", "丁词", KeywordCategory.Control, "指向【丙词】与【甲词】。", false, "kw_c", "kw_a");

            KeywordCatalog cyclicCatalog = new KeywordCatalog(new[] { a, b, c, d });
            KeywordTextParser parser = new KeywordTextParser(cyclicCatalog);

            KeywordParseResult ab = parser.Parse("【甲词】");
            CollectionAssert.AreEqual(new[] { "甲词" }, DisplayNames(ab.Keywords));
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(ab.ExpandedKeywords),
                "A<->B 循环引用必须被 visited 去重截断，各仅出现一次。");
            Assert.AreEqual(2, ab.ExpandedKeywords.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());

            KeywordParseResult bothSeeds = parser.Parse("【甲词】与【乙词】");
            CollectionAssert.AreEqual(new[] { "甲词", "乙词" }, DisplayNames(bothSeeds.ExpandedKeywords),
                "双入口种子进入同一环时不应重复展开。");

            KeywordParseResult selfLoop = parser.Parse("【丙词】");
            CollectionAssert.AreEqual(new[] { "丙词" }, DisplayNames(selfLoop.ExpandedKeywords));

            KeywordParseResult nestedCycle = parser.Parse("【甲词】触发【丁词】");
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
