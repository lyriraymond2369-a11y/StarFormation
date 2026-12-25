using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T23.1 角色效果比对器（CharacterKeywordAuditor）EditMode 验收测试：
    /// 1) 合法已实装令牌（【护盾-200】/【元素附着-水】/【集中-全体】/【连携】/【生命补给-20】）归类为 RegisteredImplemented；
    /// 2) 4 个回合概念词条归类为 RegisteredTextOnly（不报错误）；
    /// 3) 未知/非法参数令牌归类为 UnknownToken 并置 HasErrors，且给出别名/合法参数推荐；
    /// 4) 裸关键词检测（剥离 【...】 前不误报，未加括号时告警，长词优先掩码避免重复告警）；
    /// 5) 禁用符号 U+25B6 触发 ForbiddenSymbolWarnings 且 HasErrors == true；
    /// 6) AuditCatalog(CharacterTemplateCatalog.Default) 全部登记角色零 UnknownToken、零禁用符号；
    /// 7) FormatSummary() 输出可读中文且自身不含 U+25B6；
    /// 8) AuditDefinition / AuditProfile 字段映射与只读封装契约。
    /// </summary>
    [TestFixture]
    public sealed class T231CharacterKeywordAuditorTests
    {
        // ==================================================================
        // Part 1: 合法已实装令牌
        // ==================================================================

        [TestCase("【护盾-200】", "kw_shield", "护盾")]
        [TestCase("【元素附着-水】", "kw_element_attach", "元素附着")]
        [TestCase("【集中-全体】", "kw_focus_redirect", "集中")]
        [TestCase("【连携】", "kw_assist_attack", "连携")]
        [TestCase("【生命补给-20】", "kw_hp_supply", "生命补给")]
        public void AuditText_ImplementedTokens_ClassifiedAsRegisteredImplemented(
            string tokenText,
            string expectedKeywordId,
            string expectedDisplayName)
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                $"对目标施加{tokenText}效果。",
                fieldName: "普攻");

            Assert.AreEqual(1, report.Findings.Count, "应只解析出 1 个令牌：" + tokenText);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.AreEqual(0, report.TextOnlyCount);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.IsFalse(report.HasErrors);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);

            KeywordAuditFinding finding = report.Findings[0];
            Assert.AreEqual(KeywordAuditStatus.RegisteredImplemented, finding.Status);
            Assert.AreEqual(tokenText, finding.RawToken);
            Assert.AreEqual(expectedKeywordId, finding.KeywordId);
            Assert.AreEqual("普攻", finding.FieldName);
            Assert.IsTrue(finding.Message.Contains(expectedDisplayName) || finding.Message.Contains("已接入"));
            Assert.IsNotEmpty(finding.Message);
            CollectionAssert.IsEmpty(finding.Suggestions);
        }

        [Test]
        public void AuditText_CombinedImplementedTokens_AllCountedImplemented()
        {
            const string text = "造成伤害并为自身施加【护盾-200】，附魔【元素附着-水】，以【集中-全体】护卫友军，" +
                                "触发【连携】并恢复【生命补给-20】。";

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(text, "大招");

            Assert.AreEqual(5, report.Findings.Count);
            Assert.AreEqual(5, report.ImplementedCount);
            Assert.AreEqual(0, report.TextOnlyCount);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);
            CollectionAssert.AreEqual(
                new[]
                {
                    "kw_shield",
                    "kw_element_attach",
                    "kw_focus_redirect",
                    "kw_assist_attack",
                    "kw_hp_supply"
                },
                report.Findings.Select(f => f.KeywordId).ToArray());
            Assert.IsTrue(report.Findings.All(f => f.Status == KeywordAuditStatus.RegisteredImplemented));
        }

        // ==================================================================
        // Part 2: 回合概念词条（仅文案/概念）
        // ==================================================================

        [TestCase("【己方小回合】", "kw_ally_minor_turn")]
        [TestCase("【己方大回合】", "kw_ally_major_turn")]
        [TestCase("【完整小回合】", "kw_full_minor_turn")]
        [TestCase("【完整大回合】", "kw_full_major_turn")]
        public void AuditText_TurnConcepts_ClassifiedAsRegisteredTextOnly(
            string tokenText,
            string expectedKeywordId)
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                $"每 1 个{tokenText}结束时触发一次。",
                fieldName: "被动-触发层");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.AreEqual(0, report.ImplementedCount);
            Assert.AreEqual(1, report.TextOnlyCount);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors, "回合概念词条不应产生阻断错误：" + tokenText);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);

            KeywordAuditFinding finding = report.Findings[0];
            Assert.AreEqual(KeywordAuditStatus.RegisteredTextOnly, finding.Status);
            Assert.AreEqual(tokenText, finding.RawToken);
            Assert.AreEqual(expectedKeywordId, finding.KeywordId);
            Assert.IsNotEmpty(finding.Message);
        }

        [Test]
        public void AuditText_AllFourTurnConcepts_ZeroUnknownAndNoErrors()
        {
            const string text = "在【己方小回合】与【己方大回合】内，统计【完整小回合】与【完整大回合】次数。";

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(text, "被动-长期层");

            Assert.AreEqual(4, report.Findings.Count);
            Assert.AreEqual(4, report.TextOnlyCount);
            Assert.AreEqual(0, report.ImplementedCount);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors);
            Assert.IsTrue(report.Findings.All(f => f.Status == KeywordAuditStatus.RegisteredTextOnly));
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            StringAssert.Contains("[通过]", report.FormatSummary());
        }

        // ==================================================================
        // Part 3: 未知/非法参数令牌与推荐
        // ==================================================================

        [TestCase("【回血-20】")]
        [TestCase("【元素附着-土】")]
        [TestCase("【集中-斜向】")]
        public void AuditText_UnknownOrInvalidTokens_FlaggedAsUnknownWithErrors(string tokenText)
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                $"技能描述引用{tokenText}。",
                fieldName: "大招");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.AreEqual(0, report.ImplementedCount);
            Assert.AreEqual(0, report.TextOnlyCount);
            Assert.AreEqual(1, report.UnknownCount);
            Assert.IsTrue(report.HasErrors, "存在 UnknownToken 时 HasErrors 必须为 true：" + tokenText);

            KeywordAuditFinding finding = report.Findings[0];
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, finding.Status);
            Assert.AreEqual(tokenText, finding.RawToken);
            Assert.AreEqual("大招", finding.FieldName);
            Assert.AreEqual(string.Empty, finding.KeywordId);
            Assert.IsNotEmpty(finding.Message);
            Assert.IsNotEmpty(finding.Suggestions, "未知令牌应给出推荐候选：" + tokenText);
        }

        [Test]
        public void AuditText_UnknownAliasHuiXue_SuggestsLifeSupplyAndLifeRegen()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText("恢复【回血-20】点生命值。", "被动-触发层");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.IsTrue(report.HasErrors);
            Assert.AreEqual(1, report.UnknownCount);

            KeywordAuditFinding finding = report.Findings[0];
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, finding.Status);
            Assert.AreEqual("【回血-20】", finding.RawToken);
            CollectionAssert.Contains(finding.Suggestions, "生命补给");
            CollectionAssert.Contains(finding.Suggestions, "生命恢复");
            CollectionAssert.AreEqual(new[] { "生命补给", "生命恢复" }, finding.Suggestions.ToArray());
            Assert.AreEqual(2, finding.Suggestions.Count);
        }

        [Test]
        public void AuditText_InvalidElementAndFocusParameters_SuggestLegalExamples()
        {
            CharacterKeywordAuditReport elementReport = CharacterKeywordAuditor.Default.AuditText("攻击附带【元素附着-土】。", "普攻");
            Assert.AreEqual(1, elementReport.Findings.Count);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, elementReport.Findings[0].Status);
            Assert.IsTrue(elementReport.HasErrors);
            CollectionAssert.Contains(elementReport.Findings[0].Suggestions, "元素附着-水");
            CollectionAssert.DoesNotContain(elementReport.Findings[0].Suggestions, "元素附着-土");
            StringAssert.Contains("元素附着", elementReport.Findings[0].Message);

            CharacterKeywordAuditReport focusReport = CharacterKeywordAuditor.Default.AuditText("以【集中-斜向】掩护。", "大招");
            Assert.AreEqual(1, focusReport.Findings.Count);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, focusReport.Findings[0].Status);
            Assert.IsTrue(focusReport.HasErrors);
            CollectionAssert.Contains(focusReport.Findings[0].Suggestions, "集中-全体");
            CollectionAssert.Contains(focusReport.Findings[0].Suggestions, "集中-横向");
            CollectionAssert.Contains(focusReport.Findings[0].Suggestions, "集中-纵向");
            CollectionAssert.DoesNotContain(focusReport.Findings[0].Suggestions, "集中-斜向");
            StringAssert.Contains("集中", focusReport.Findings[0].Message);
        }

        [Test]
        public void AuditText_KnownKeywordWithIllegalParameterSuffix_FlaggedAsUnknown()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "获得【护盾-水】并施加【护盾-abc】。",
                "大招");

            Assert.AreEqual(2, report.Findings.Count, "已知词条携带非法参数后缀必须判为 UnknownToken");
            Assert.AreEqual(2, report.UnknownCount);
            Assert.AreEqual(0, report.ImplementedCount);
            Assert.IsTrue(report.HasErrors);
            Assert.IsTrue(report.Findings.All(f => f.Status == KeywordAuditStatus.UnknownToken));
            Assert.IsTrue(report.Findings.All(f => f.KeywordId == string.Empty));
            Assert.IsTrue(report.Findings.All(f => f.Message.Contains("参数后缀")));
            CollectionAssert.Contains(report.Findings[0].Suggestions, "护盾");
            CollectionAssert.Contains(report.Findings[1].Suggestions, "护盾");
        }

        [Test]
        public void AuditText_EmptyBrackets_FlaggedAsUnknown()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText("触发【】效果。", "普攻");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, report.Findings[0].Status);
            Assert.IsTrue(report.HasErrors);
            Assert.AreEqual(1, report.UnknownCount);
        }

        // ==================================================================
        // Part 4: 裸关键词检测
        // ==================================================================

        [Test]
        public void AuditText_BareKeywordWithoutBrackets_EmitsWarningButNoError()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "每 3 个己方小回合触发一次。",
                fieldName: "被动-触发层");

            CollectionAssert.IsEmpty(report.Findings);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors, "裸关键词仅为提示，不置 HasErrors");
            Assert.AreEqual(1, report.BareKeywordWarnings.Count);

            string warning = report.BareKeywordWarnings[0];
            StringAssert.Contains("己方小回合", warning);
            StringAssert.Contains("被动-触发层", warning);
            StringAssert.Contains("【己方小回合】", warning);
        }

        [Test]
        public void AuditText_BracketedKeyword_NoBareKeywordWarning()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "每 3 个【己方小回合】触发一次。",
                fieldName: "被动-触发层");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.AreEqual(KeywordAuditStatus.RegisteredTextOnly, report.Findings[0].Status);
            Assert.AreEqual("【己方小回合】", report.Findings[0].RawToken);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings, "已加【】包裹的词条不得误报裸词");
            Assert.IsFalse(report.HasErrors);
        }

        [Test]
        public void AuditText_MixedBracketedAndBareKeywords_OnlyBareReported()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "先获得【护盾-200】，随后每 3 个完整小回合追加【生命补给-20】，并触发【连携】。",
                fieldName: "大招");

            Assert.AreEqual(3, report.Findings.Count);
            Assert.AreEqual(3, report.ImplementedCount);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors);
            Assert.AreEqual(1, report.BareKeywordWarnings.Count);
            StringAssert.Contains("完整小回合", report.BareKeywordWarnings[0]);
            Assert.IsFalse(report.BareKeywordWarnings.Any(w => w.Contains("护盾")));
            Assert.IsFalse(report.BareKeywordWarnings.Any(w => w.Contains("生命补给")));
            Assert.IsFalse(report.BareKeywordWarnings.Any(w => w.Contains("'连携'")));
        }

        [Test]
        public void AuditText_LongestBareKeywordMasked_DoesNotReportSubKeyword()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "自身持有连携储备时，下次出手额外触发。",
                fieldName: "被动-长期层");

            Assert.AreEqual(1, report.BareKeywordWarnings.Count, "“连携储备”命中后应掩码，不得再拆出“连携”告警");
            StringAssert.Contains("'连携储备'", report.BareKeywordWarnings[0]);
            Assert.IsFalse(report.BareKeywordWarnings.Any(w => w.Contains("'连携'")));
        }

        // ==================================================================
        // Part 5: 禁用符号 U+25B6
        // ==================================================================

        [Test]
        public void AuditText_ForbiddenTriangleSymbol_WarnsAndMarksErrors()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "对全体敌人造成伤害\u25B6并附加【元素附着-水】。",
                fieldName: "大招");

            Assert.AreEqual(1, report.ForbiddenSymbolWarnings.Count);
            StringAssert.Contains("大招", report.ForbiddenSymbolWarnings[0]);
            StringAssert.Contains("U+25B6", report.ForbiddenSymbolWarnings[0]);
            Assert.IsTrue(report.HasErrors, "存在禁用符号时 HasErrors 必须为 true");
            Assert.AreEqual(0, report.UnknownCount);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.IsFalse(report.ForbiddenSymbolWarnings[0].Contains("\u25B6"));
        }

        [Test]
        public void AuditText_CleanText_NoForbiddenSymbolWarnings()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                "对前排敌人造成伤害 -> 施加【护盾-200】。",
                fieldName: "普攻");

            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);
            Assert.IsFalse(report.HasErrors);
        }

        // ==================================================================
        // Part 6: 目录扫描
        // ==================================================================

        [Test]
        public void AuditCatalog_DefaultCatalog_ZeroUnknownAndZeroForbiddenSymbols()
        {
            CharacterTemplateCatalog catalog = CharacterTemplateCatalog.Default;
            IReadOnlyList<CharacterKeywordAuditReport> reports = CharacterKeywordAuditor.Default.AuditCatalog(catalog);

            Assert.AreEqual(catalog.Count, reports.Count);
            Assert.Greater(reports.Count, 0, "默认角色目录不应为空");

            int totalImplemented = 0;
            int totalTextOnly = 0;
            var seenUnitIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < reports.Count; i++)
            {
                CharacterKeywordAuditReport report = reports[i];
                Assert.IsNotEmpty(report.UnitId);
                Assert.IsNotEmpty(report.DisplayName);
                Assert.IsTrue(seenUnitIds.Add(report.UnitId), "目录报告不应重复：" + report.UnitId);
                Assert.AreEqual(0, report.UnknownCount, "现有角色不应存在未知令牌：" + report.UnitId);
                Assert.IsFalse(report.HasErrors, "现有角色比对不应报错：" + report.UnitId);
                CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings, "现有角色不应含禁用符号：" + report.UnitId);
                CollectionAssert.IsEmpty(report.BareKeywordWarnings, "现有角色不应存在裸词提示：" + report.UnitId);
                Assert.AreEqual(
                    report.Findings.Count,
                    report.ImplementedCount + report.TextOnlyCount + report.UnknownCount + report.CustomCount,
                    "分类计数之和应等于条目总数：" + report.UnitId);
                Assert.Greater(report.Findings.Count, 0, "现有角色应包含词条令牌：" + report.UnitId);

                for (int j = 0; j < report.Findings.Count; j++)
                {
                    KeywordAuditFinding finding = report.Findings[j];
                    Assert.AreNotEqual(KeywordAuditStatus.UnknownToken, finding.Status);
                    Assert.IsNotEmpty(finding.KeywordId);
                    Assert.IsNotEmpty(finding.RawToken);
                    Assert.IsNotEmpty(finding.FieldName);
                    Assert.IsNotEmpty(finding.Message);
                    if (finding.Status == KeywordAuditStatus.RegisteredImplemented)
                    {
                        Assert.IsTrue(
                            CharacterKeywordAuditor.Default.IsImplementedKeyword(finding.KeywordId),
                            "已实装分类必须命中内置机制或效果定义：" + finding.KeywordId);
                    }
                }

                string summary = report.FormatSummary();
                StringAssert.Contains("[通过]", summary);
                StringAssert.Contains(report.UnitId, summary);
                StringAssert.DoesNotContain("\u25B6", summary);
                StringAssert.Contains("已实装:", summary);
                Assert.IsFalse(summary.Contains("[错误]"));

                totalImplemented += report.ImplementedCount;
                totalTextOnly += report.TextOnlyCount;
            }

            Assert.Greater(totalImplemented, 0, "目录中应至少存在已实装令牌");
            Assert.Greater(totalTextOnly, 0, "目录中应至少存在职业被动等仅文案令牌");
        }

        [Test]
        public void AuditCatalog_NullArgument_UsesDefaultCatalog()
        {
            IReadOnlyList<CharacterKeywordAuditReport> reports = CharacterKeywordAuditor.Default.AuditCatalog(null);

            Assert.AreEqual(CharacterTemplateCatalog.Default.Count, reports.Count);
            Assert.IsTrue(reports.All(r => !r.HasErrors));
        }

        // ==================================================================
        // Part 7: FormatSummary 报告文本
        // ==================================================================

        [Test]
        public void FormatSummary_MixedText_ReadableChineseWithoutForbiddenSymbol()
        {
            const string text = "对\u25B6目标造成伤害，每 3 个己方小回合触发【护盾-200】，" +
                                "其后再回复【回血-20】生命并参考【己方小回合】说明。";

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(text, "大招");
            string summary = report.FormatSummary();

            Assert.IsTrue(report.HasErrors);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.AreEqual(1, report.TextOnlyCount);
            Assert.AreEqual(1, report.UnknownCount);
            Assert.AreEqual(1, report.BareKeywordWarnings.Count);
            Assert.AreEqual(1, report.ForbiddenSymbolWarnings.Count);

            StringAssert.Contains("[存在错误]", summary);
            StringAssert.Contains("已实装:1", summary);
            StringAssert.Contains("仅文案:1", summary);
            StringAssert.Contains("未识别:1", summary);
            StringAssert.Contains("裸词提示:1", summary);
            StringAssert.Contains("禁用符号:1", summary);
            StringAssert.Contains("[错误]", summary);
            StringAssert.Contains("回血-20", summary);
            StringAssert.Contains("建议: 生命补给 / 生命恢复", summary);
            StringAssert.Contains("[禁用符号]", summary);
            StringAssert.Contains("[裸词提示]", summary);
            StringAssert.Contains("[仅文案]", summary);
            StringAssert.Contains("己方小回合", summary);
            StringAssert.Contains("\n", summary, "报告应为多行中文摘要");
            StringAssert.DoesNotContain("\u25B6", summary, "报告文本自身严禁包含禁用三角符号");
            StringAssert.Contains("U+25B6", summary);
        }

        [Test]
        public void FormatSummary_PassingText_HasPassTagAndCounts()
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText("获得【护盾-200】。", "普攻");
            string summary = report.FormatSummary();

            StringAssert.Contains("[通过]", summary);
            StringAssert.Contains("文本比对", summary);
            StringAssert.Contains("已实装:1", summary);
            StringAssert.Contains("未识别:0", summary);
            StringAssert.DoesNotContain("[存在错误]", summary);
            StringAssert.DoesNotContain("[错误]", summary);
            StringAssert.DoesNotContain("\u25B6", summary);
        }

        // ==================================================================
        // Part 8: AuditDefinition / AuditProfile / 只读契约
        // ==================================================================

        [Test]
        public void AuditDefinition_ScansAllSkillAndPassiveLayers_AndNamesForForbiddenSymbols()
        {
            var definition = new CharacterDefinition(
                unitId: "测试_审核",
                displayName: "审核\u25B6甲",
                title: "测试称号",
                roleType: RoleType.Tank,
                rarity: RarityTier.OneStar,
                maxHp: 100,
                attack: 10,
                defense: 10,
                speed: 10,
                basicAttackName: "重击\u25B6",
                basicAttackDescription: "造成\u25B6伤害并施加【护盾-200】。",
                ultimateName: "壁垒",
                ultimateDescription: "附加【元素附着-水】并施加【集中-全体】。",
                passivePersistentLayer: "拥有【连携-水】。",
                passiveTriggerLayer: "每 3 个己方小回合触发【回血-20】。",
                passiveName: "测试被动",
                passiveRoleLayer: "持有【坦克被动】。");

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditDefinition(definition);

            Assert.AreEqual("测试_审核", report.UnitId);
            Assert.AreEqual("审核\u25B6甲", report.DisplayName);
            Assert.AreEqual(6, report.Findings.Count);
            CollectionAssert.AreEqual(
                new[] { "普攻", "大招", "被动-职业层", "被动-长期层", "被动-触发层" },
                report.Findings.Select(f => f.FieldName).Distinct().ToArray());
            Assert.AreEqual(3, report.ImplementedCount);
            Assert.AreEqual(1, report.TextOnlyCount);
            Assert.AreEqual(2, report.UnknownCount, "【连携-水】与【回血-20】均为未识别/非法令牌");
            Assert.IsTrue(report.HasErrors);
            Assert.AreEqual(1, report.BareKeywordWarnings.Count);
            StringAssert.Contains("己方小回合", report.BareKeywordWarnings[0]);

            Assert.AreEqual(3, report.ForbiddenSymbolWarnings.Count, "名称、普攻名称与普攻描述各含 1 处禁用符号");
            Assert.IsTrue(report.ForbiddenSymbolWarnings.Any(w => w.Contains("名称")));
            Assert.IsTrue(report.ForbiddenSymbolWarnings.Any(w => w.Contains("普攻名称")));
            Assert.IsTrue(report.ForbiddenSymbolWarnings.Any(w => w.Contains("普攻")));

            KeywordAuditFinding unknown = report.Findings.Last(f => f.Status == KeywordAuditStatus.UnknownToken);
            Assert.AreEqual("【回血-20】", unknown.RawToken);
            CollectionAssert.Contains(unknown.Suggestions, "生命补给");
            CollectionAssert.Contains(unknown.Suggestions, "生命恢复");

            string summary = report.FormatSummary();
            StringAssert.Contains("测试_审核", summary);
            StringAssert.Contains("审核>甲", summary);
            StringAssert.DoesNotContain("\u25B6", summary);
        }

        [Test]
        public void AuditDefinition_Null_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CharacterKeywordAuditor.Default.AuditDefinition(null));
        }

        [Test]
        public void AuditProfile_FlatPassive_ReportsSinglePassiveField()
        {
            var profile = new CharacterProfile(
                displayName: "审核·乙",
                title: "测试称号",
                basicAttackName: "测试普攻",
                basicAttackDescription: "获得【护盾-200】。",
                ultimateName: "测试大招",
                ultimateDescription: "释放【元素附着-水】。",
                passiveName: "测试被动",
                passiveDescription: "每 3 个己方小回合触发【回血-20】。");

            Assert.IsFalse(profile.HasStructuredPassive);

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditProfile("测试_审核乙", profile);

            Assert.AreEqual("测试_审核乙", report.UnitId);
            Assert.AreEqual("审核·乙", report.DisplayName);
            CollectionAssert.AreEqual(
                new[] { "普攻", "大招", "被动" },
                report.Findings.Select(f => f.FieldName).ToArray());
            Assert.AreEqual(2, report.ImplementedCount);
            Assert.AreEqual(1, report.UnknownCount);
            Assert.IsTrue(report.HasErrors);
            Assert.AreEqual(1, report.BareKeywordWarnings.Count);
            StringAssert.Contains("己方小回合", report.BareKeywordWarnings[0]);
            StringAssert.Contains("回血-20", report.FormatSummary());
            StringAssert.DoesNotContain("\u25B6", report.FormatSummary());
        }

        [Test]
        public void AuditProfile_StructuredPassive_ReportsThreeLayerFields()
        {
            var profile = new CharacterProfile(
                displayName: "审核·丙",
                title: "测试称号",
                basicAttackName: "测试普攻",
                basicAttackDescription: "获得【护盾-200】。",
                ultimateName: "测试大招",
                ultimateDescription: "释放【元素附着-水】。",
                passiveName: "测试被动",
                passiveRoleLayer: "持有【坦克被动】。",
                passivePersistentLayer: "拥有【连携】。",
                passiveTriggerLayer: "每 3 个【己方小回合】触发【生命补给-20】。");

            Assert.IsTrue(profile.HasStructuredPassive);

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditProfile("测试_审核丙", profile);

            Assert.AreEqual(6, report.Findings.Count);
            CollectionAssert.AreEqual(
                new[] { "普攻", "大招", "被动-职业层", "被动-长期层", "被动-触发层" },
                report.Findings.Select(f => f.FieldName).Distinct().ToArray());
            Assert.AreEqual(4, report.ImplementedCount);
            Assert.AreEqual(2, report.TextOnlyCount);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.IsFalse(report.HasErrors);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);
        }

        [Test]
        public void AuditProfile_Null_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CharacterKeywordAuditor.Default.AuditProfile("测试", null));
        }

        [Test]
        public void AuditText_EmptyOrNullText_ReturnsEmptyPassingReport()
        {
            CharacterKeywordAuditReport nullReport = CharacterKeywordAuditor.Default.AuditText(null);
            CharacterKeywordAuditReport emptyReport = CharacterKeywordAuditor.Default.AuditText(string.Empty, "普攻");

            foreach (CharacterKeywordAuditReport report in new[] { nullReport, emptyReport })
            {
                Assert.AreEqual(0, report.Findings.Count);
                Assert.AreEqual(0, report.ImplementedCount);
                Assert.AreEqual(0, report.TextOnlyCount);
                Assert.AreEqual(0, report.UnknownCount);
                CollectionAssert.IsEmpty(report.BareKeywordWarnings);
                CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);
                Assert.IsFalse(report.HasErrors);
                StringAssert.Contains("[通过]", report.FormatSummary());
                StringAssert.DoesNotContain("\u25B6", report.FormatSummary());
            }
        }

        [Test]
        public void AuditFinding_AndReport_AreReadOnlySnapshots_AndRejectInvalidStatus()
        {
            Assert.AreEqual((int)KeywordAuditStatus.RegisteredImplemented, 0);
            Assert.AreEqual((int)KeywordAuditStatus.RegisteredTextOnly, 1);
            Assert.AreEqual((int)KeywordAuditStatus.UnknownToken, 2);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new KeywordAuditFinding("普攻", "【护盾-200】", (KeywordAuditStatus)99));

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText("获得【护盾-200】。", "普攻");

            Assert.IsInstanceOf<IReadOnlyList<KeywordAuditFinding>>(report.Findings);
            Assert.IsFalse(report.Findings is List<KeywordAuditFinding>);
            Assert.IsInstanceOf<IReadOnlyList<string>>(report.BareKeywordWarnings);
            Assert.IsFalse(report.BareKeywordWarnings is List<string>);
            Assert.IsInstanceOf<IReadOnlyList<string>>(report.ForbiddenSymbolWarnings);
            Assert.IsFalse(report.ForbiddenSymbolWarnings is List<string>);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            Assert.Throws<NotSupportedException>(() =>
            {
                var writable = (IList<KeywordAuditFinding>)report.Findings;
                writable.Add(report.Findings[0]);
            });
        }

        [Test]
        public void Constructor_AdditionalImplementedKeywordIds_PromotesRegisteredKeyword()
        {
            var auditor = new CharacterKeywordAuditor(
                KeywordCatalog.Default,
                additionalImplementedKeywordIds: new[] { "kw_ally_minor_turn" });

            Assert.IsFalse(CharacterKeywordAuditor.Default.IsImplementedKeyword("kw_ally_minor_turn"));
            Assert.IsTrue(auditor.IsImplementedKeyword("kw_ally_minor_turn"));
            Assert.IsFalse(auditor.IsImplementedKeyword(" "));
            Assert.IsFalse(auditor.IsImplementedKeyword("not_a_keyword"));

            CharacterKeywordAuditReport report = auditor.AuditText("每 3 个【己方小回合】触发。", "被动-触发层");
            Assert.AreEqual(KeywordAuditStatus.RegisteredImplemented, report.Findings[0].Status);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.IsFalse(report.HasErrors);
        }
    }
}
