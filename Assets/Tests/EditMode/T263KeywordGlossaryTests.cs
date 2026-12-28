using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core.Keywords;
using StarGrid.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.3 展示层术语统一映射与概念词条悬停解释 EditMode 单元测试：
    /// 1) KeywordDisplayGlossary 全部 10 项映射、括号与 -X 后缀保留；
    /// 2) ApplyDisplayTextReplacements 长词优先单遍替换，避免“大招点数上限”误替为“星频上限”；
    /// 3) 5 项世界观概念词条（星频/星律/星御/七元法则/共振）可在 KeywordCatalog.Default 查到并被 KeywordTextParser 识别；
    /// 4) KeywordTooltipCardView.FormatRichText 展示文本使用新术语，但 &lt;link&gt; 保留内部键并可回查原词条定义。
    /// </summary>
    [TestFixture]
    public class T263KeywordGlossaryTests
    {
        private static readonly (string Raw, string Display)[] ExpectedMappings =
        {
            ("点数获取", "星频获取"),
            ("点数降低", "星频降低"),
            ("点数汲取", "星频汲取"),
            ("点数储备", "星频储备"),
            ("护盾", "星御"),
            ("结晶护盾", "结晶星御"),
            ("灵盾", "曜盾"),
            ("灵力枷锁", "星律枷锁"),
            ("枷锁抵抗", "枷锁抗性"),
            ("元素摆脱", "元素剥离")
        };

        private static readonly (string Id, string DisplayName)[] ConceptKeywords =
        {
            ("kw_concept_star_freq", "星频"),
            ("kw_concept_star_law", "星律"),
            ("kw_concept_star_aegis", "星御"),
            ("kw_concept_seven_elements", "七元法则"),
            ("kw_concept_resonance", "共振")
        };

        [Test]
        public void Mappings_ContainAllTenTerms_AndFormatDisplayNameMapsExactly()
        {
            IReadOnlyDictionary<string, string> mappings = KeywordDisplayGlossary.Mappings;
            Assert.AreEqual(10, mappings.Count);
            Assert.AreEqual(ExpectedMappings.Length, mappings.Count);

            foreach ((string raw, string display) in ExpectedMappings)
            {
                Assert.IsTrue(mappings.TryGetValue(raw, out string mapped), "缺少映射键：" + raw);
                Assert.AreEqual(display, mapped, "映射目标不正确：" + raw);
                Assert.AreEqual(display, KeywordDisplayGlossary.FormatDisplayName(raw), "FormatDisplayName 映射不正确：" + raw);
                Assert.AreEqual(display, KeywordDisplayGlossary.FormatDisplayToken(raw), "无后缀令牌应映射展示名：" + raw);
                Assert.AreEqual($"{display}", KeywordDisplayGlossary.FormatDisplayToken(raw.Trim()));
                Assert.AreEqual($"【{display}】", KeywordDisplayGlossary.FormatDisplayToken($"【{raw}】"));
            }

            // 未命中映射时原样返回；空值安全处理
            Assert.AreEqual("伤害提升", KeywordDisplayGlossary.FormatDisplayName("伤害提升"));
            Assert.AreEqual("星御", KeywordDisplayGlossary.FormatDisplayName("星御"));
            Assert.AreEqual(string.Empty, KeywordDisplayGlossary.FormatDisplayName(null));
            Assert.AreEqual(string.Empty, KeywordDisplayGlossary.FormatDisplayToken(null));
            Assert.AreEqual("   ", KeywordDisplayGlossary.FormatDisplayName("   "));
            Assert.AreEqual("   ", KeywordDisplayGlossary.FormatDisplayToken("   "));
            Assert.AreEqual("【未知词条】", KeywordDisplayGlossary.FormatDisplayToken("【未知词条】"));
        }

        [Test]
        public void FormatDisplayToken_PreservesNumericSuffixAndBracketsForAllMappings()
        {
            foreach ((string raw, string display) in ExpectedMappings)
            {
                Assert.AreEqual($"{display}-1", KeywordDisplayGlossary.FormatDisplayToken($"{raw}-1"));
                Assert.AreEqual($"【{display}-30】", KeywordDisplayGlossary.FormatDisplayToken($"【{raw}-30】"));
                Assert.AreEqual($"{display}-25%", KeywordDisplayGlossary.FormatDisplayToken($"{raw}-25%"));
            }

            // 显式样例：点数汲取-1 -> 星频汲取-1，【灵盾-30】 -> 【曜盾-30】
            Assert.AreEqual("星频汲取-1", KeywordDisplayGlossary.FormatDisplayToken("点数汲取-1"));
            Assert.AreEqual("【曜盾-30】", KeywordDisplayGlossary.FormatDisplayToken("【灵盾-30】"));
            Assert.AreEqual("星御-400", KeywordDisplayGlossary.FormatDisplayToken("护盾-400"));
            Assert.AreEqual("【星律枷锁-1】", KeywordDisplayGlossary.FormatDisplayToken("【灵力枷锁-1】"));
            Assert.AreEqual("结晶星御-50", KeywordDisplayGlossary.FormatDisplayToken("结晶护盾-50"));
        }

        [Test]
        public void ApplyDisplayTextReplacements_LongestTermFirst_DoesNotCorruptUltimateCap()
        {
            // 长词优先：大招点数上限 -> 星律（绝不能变成 星频上限 / 大招星频上限）
            Assert.AreEqual("星律", KeywordDisplayGlossary.ApplyDisplayTextReplacements("大招点数上限"));
            Assert.AreEqual("星律提升至 6", KeywordDisplayGlossary.ApplyDisplayTextReplacements("大招点数上限提升至 6"));
            Assert.IsFalse(KeywordDisplayGlossary.ApplyDisplayTextReplacements("大招点数上限").Contains("星频"));
            Assert.AreEqual("星律", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数上限"));
            Assert.AreEqual("星频", KeywordDisplayGlossary.ApplyDisplayTextReplacements("大招点数"));
            Assert.AreEqual("星频", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数"));

            // 其余长词映射不误伤短词：结晶护盾 -> 结晶星御、霜晶护盾不拆坏
            Assert.AreEqual("结晶星御", KeywordDisplayGlossary.ApplyDisplayTextReplacements("结晶护盾"));
            Assert.AreEqual("结晶星御与星御", KeywordDisplayGlossary.ApplyDisplayTextReplacements("结晶护盾与护盾"));
            Assert.AreEqual("曜盾", KeywordDisplayGlossary.ApplyDisplayTextReplacements("灵盾"));
            Assert.AreEqual("星律枷锁", KeywordDisplayGlossary.ApplyDisplayTextReplacements("灵力枷锁"));
            Assert.AreEqual("枷锁抗性", KeywordDisplayGlossary.ApplyDisplayTextReplacements("枷锁抵抗"));
            Assert.AreEqual("元素剥离", KeywordDisplayGlossary.ApplyDisplayTextReplacements("元素摆脱"));

            // 点数类词条按长词优先整词替换，不重复替换
            Assert.AreEqual("星频获取", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数获取"));
            Assert.AreEqual("星频降低", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数降低"));
            Assert.AreEqual("星频汲取", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数汲取"));
            Assert.AreEqual("星频储备", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数储备"));
            Assert.AreEqual("星频汲取-1", KeywordDisplayGlossary.ApplyDisplayTextReplacements("点数汲取-1"));
            Assert.AreEqual("获得【星御-400】并获得最大生命值 30% 的星御并稳定星频",
                KeywordDisplayGlossary.ApplyDisplayTextReplacements("获得【护盾-400】并获得最大生命值 30% 的护盾并稳定点数"));

            // 已是新展示术语时保持幂等
            const string alreadyNew = "星频/星律/星御/曜盾/七元法则/共振";
            Assert.AreEqual(alreadyNew, KeywordDisplayGlossary.ApplyDisplayTextReplacements(alreadyNew));

            // 空值与无命中文本安全返回
            Assert.AreEqual(string.Empty, KeywordDisplayGlossary.ApplyDisplayTextReplacements(null));
            Assert.AreEqual("纯普通文本", KeywordDisplayGlossary.ApplyDisplayTextReplacements("纯普通文本"));
        }

        [Test]
        public void ConceptKeywords_FiveWorldviewTerms_RegisteredInDefaultCatalog()
        {
            KeywordCatalog catalog = KeywordCatalog.Default;
            Assert.AreEqual(66, catalog.Count);

            foreach ((string id, string displayName) in ConceptKeywords)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition byId), "缺少概念词条 Id：" + id);
                Assert.AreEqual(displayName, byId.DisplayName, "概念词条展示名不正确：" + id);
                Assert.AreEqual(KeywordCategory.Special, byId.Category, "概念词条应归入特殊分类：" + id);
                Assert.IsFalse(byId.IsStackable, "概念词条不可叠层：" + id);
                Assert.IsFalse(byId.IsCharacterExclusive, "概念词条应为通用只读概念：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(byId.ShortDescription), "概念词条说明不得为空：" + id);
                Assert.IsTrue(string.IsNullOrEmpty(byId.ValueDescriptionTemplate), "概念词条不应配置数值模板：" + id);
                Assert.IsTrue(catalog.TryGetByDisplayName(displayName, out KeywordDefinition byName), "概念词条显示名不可反查：" + id);
                Assert.AreSame(byId, byName);
            }
        }

        [Test]
        public void ConceptKeywords_ParserRecognizesAllFiveTokens()
        {
            KeywordTextParser parser = new KeywordTextParser();
            const string text = "【星频】达到【星律】后可释放终极技，护盾视为【星御】，【七元法则】驱动元素反应并触发【共振】。";
            KeywordParseResult result = parser.Parse(text);

            Assert.AreEqual(5, result.Keywords.Count, "应识别 5 项概念词条且去重后保持顺序。");
            CollectionAssert.AreEqual(
                ConceptKeywords.Select(c => c.Id).ToArray(),
                result.Keywords.Select(k => k.Id).ToArray());
            Assert.AreEqual(5, result.Tokens.Count(t => t.IsKeyword));
            Assert.AreEqual(text, string.Concat(result.Tokens.Select(t => t.Text)));

            foreach ((string id, string displayName) in ConceptKeywords)
            {
                Assert.IsTrue(parser.TryParseSingleToken($"【{displayName}】", out KeywordTextToken token), "单令牌解析失败：" + displayName);
                Assert.IsTrue(token.IsKeyword);
                Assert.AreEqual(id, token.Keyword.Id);
                Assert.IsFalse(token.HasValueSuffix);
                Assert.AreEqual(token.Keyword.ShortDescription, token.FormattedDescription);
            }
        }

        private static string ExtractFirstLinkId(string richText)
        {
            const string marker = "<link=\"";
            int start = richText.IndexOf(marker, StringComparison.Ordinal);
            Assert.GreaterOrEqual(start, 0, "富文本缺少 <link> 标记：" + richText);
            start += marker.Length;
            int end = richText.IndexOf('"', start);
            Assert.Greater(end, start, "富文本 <link> 标记缺少结束引号：" + richText);
            return richText.Substring(start, end - start);
        }

        [Test]
        public void TooltipFormatRichText_ShowsNewTerms_ButKeepsRawLinkKeysForLookup()
        {
            KeywordTextParser parser = new KeywordTextParser();
            KeywordParseResult parsed = parser.Parse("获得【护盾-400】并【点数汲取-1】，大招点数上限提升。");
            string rich = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);

            // 展示文本替换为新术语
            StringAssert.Contains("【星御-400】", rich);
            StringAssert.Contains("【星频汲取-1】", rich);
            StringAssert.Contains("星律提升", rich);
            StringAssert.DoesNotContain("【护盾-400】", rich);
            StringAssert.DoesNotContain("【点数汲取-1】", rich);
            StringAssert.DoesNotContain("大招点数上限", rich);
            StringAssert.DoesNotContain("\u25B6", rich);

            // <link> 保留内部键（词条 Id + 原始数值后缀），用于悬停回查
            StringAssert.Contains("<link=\"kw_shield:400\">", rich);
            StringAssert.Contains("<link=\"kw_point_drain:1\">", rich);

            // 回查链路：从富文本实际提取 linkId -> 内部令牌文本 -> 原词条定义
            string emittedLinkId = ExtractFirstLinkId(rich);
            Assert.AreEqual("kw_shield:400", emittedLinkId, "链接键不得替换为展示名，否则悬停回查会丢失原词条。");
            Assert.IsTrue(KeywordTooltipCardView.TryParseKeywordLinkId(emittedLinkId, out string shieldTokenText));
            Assert.AreEqual("【护盾-400】", shieldTokenText);
            KeywordParseResult shieldReparsed = parser.Parse(shieldTokenText);
            Assert.AreEqual(1, shieldReparsed.Keywords.Count);
            Assert.AreEqual("kw_shield", shieldReparsed.Keywords[0].Id);
            Assert.AreEqual("护盾", shieldReparsed.Keywords[0].DisplayName);
            Assert.AreEqual("获得 400 点星御", shieldReparsed.Tokens.Single(t => t.IsKeyword).FormattedDescription);

            Assert.IsTrue(KeywordTooltipCardView.TryParseKeywordLinkId("kw_point_drain:1", out string drainTokenText));
            Assert.AreEqual("【点数汲取-1】", drainTokenText);
            KeywordParseResult drainReparsed = parser.Parse(drainTokenText);
            Assert.AreEqual("kw_point_drain", drainReparsed.Keywords[0].Id);
            Assert.AreEqual("点数汲取", drainReparsed.Keywords[0].DisplayName);

            // 不带后缀的 <link> 同样以内部键保留
            KeywordParseResult bareParsed = parser.Parse("【元素摆脱】与【灵盾】");
            string bareRich = KeywordTooltipCardView.FormatRichText(bareParsed, includeLinks: true);
            StringAssert.Contains("<link=\"kw_element_clear\">", bareRich);
            StringAssert.Contains("<link=\"kw_spirit_shield\">", bareRich);
            StringAssert.Contains("【元素剥离】", bareRich);
            StringAssert.Contains("【曜盾】", bareRich);
            Assert.IsTrue(KeywordTooltipCardView.TryParseKeywordLinkId("kw_spirit_shield", out string spiritTokenText));
            Assert.AreEqual("【灵盾】", spiritTokenText);
            Assert.AreEqual("kw_spirit_shield", parser.Parse(spiritTokenText).Keywords[0].Id);
        }
    }
}
