using System;
using System.Collections.Generic;
using System.Text;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 展示层术语统一映射工具（纯 C#，零 UnityEngine 依赖）：
    /// 仅用于将底层内部词条键与旧术语映射为玩家可见的星阵世界观术语，不改变底层逻辑键。
    /// </summary>
    public static class KeywordDisplayGlossary
    {
        private readonly struct TextReplacementRule
        {
            public readonly string Source;
            public readonly string Target;

            public TextReplacementRule(string source, string target)
            {
                Source = source;
                Target = target;
            }
        }

        private static readonly IReadOnlyDictionary<string, string> DisplayNameMappings =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "点数获取", "星频获取" },
                { "点数降低", "星频降低" },
                { "点数汲取", "星频汲取" },
                { "点数储备", "星频储备" },
                { "护盾", "星御" },
                { "结晶护盾", "结晶星御" },
                { "灵盾", "曜盾" },
                { "灵力枷锁", "星律枷锁" },
                { "枷锁抵抗", "枷锁抗性" },
                { "元素摆脱", "元素剥离" }
            };

        // 按长词优先排序，单遍扫描替换，避免“大招点数上限”被错替为“星频上限”或重复替换。
        private static readonly TextReplacementRule[] DisplayTextRules =
        {
            new TextReplacementRule("大招点数上限", "星律"),
            new TextReplacementRule("点数上限", "星律"),
            new TextReplacementRule("大招点数", "星频"),
            new TextReplacementRule("点数获取", "星频获取"),
            new TextReplacementRule("点数降低", "星频降低"),
            new TextReplacementRule("点数汲取", "星频汲取"),
            new TextReplacementRule("点数储备", "星频储备"),
            new TextReplacementRule("结晶护盾", "结晶星御"),
            new TextReplacementRule("灵力枷锁", "星律枷锁"),
            new TextReplacementRule("枷锁抵抗", "枷锁抗性"),
            new TextReplacementRule("元素摆脱", "元素剥离"),
            new TextReplacementRule("护盾", "星御"),
            new TextReplacementRule("灵盾", "曜盾"),
            new TextReplacementRule("点数", "星频")
        };

        /// <summary>内部词条名到玩家展示名的只读映射表。</summary>
        public static IReadOnlyDictionary<string, string> Mappings => DisplayNameMappings;

        /// <summary>
        /// 将内部词条名映射为玩家展示名；未命中映射表时原样返回。
        /// </summary>
        public static string FormatDisplayName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName))
            {
                return rawName ?? string.Empty;
            }

            string trimmed = rawName.Trim();
            if (trimmed.Length == 0)
            {
                return rawName;
            }

            return DisplayNameMappings.TryGetValue(trimmed, out string mapped)
                ? mapped
                : rawName;
        }

        /// <summary>
        /// 将词条令牌（支持带或不带 【】 括号及 -X 后缀）映射为玩家展示令牌；
        /// 保留括号与 -X 后缀（例如 "点数汲取-1" -> "星频汲取-1"，"【灵盾-30】" -> "【曜盾-30】"）。
        /// </summary>
        public static string FormatDisplayToken(string rawToken)
        {
            if (string.IsNullOrEmpty(rawToken))
            {
                return rawToken ?? string.Empty;
            }

            bool hasBrackets = rawToken.Length >= 2
                && rawToken[0] == KeywordTextParser.TokenOpenBracket
                && rawToken[rawToken.Length - 1] == KeywordTextParser.TokenCloseBracket;

            string inner = hasBrackets
                ? rawToken.Substring(1, rawToken.Length - 2)
                : rawToken;

            if (string.IsNullOrWhiteSpace(inner))
            {
                return rawToken;
            }

            string formattedInner;
            int dashIndex = inner.IndexOf('-');
            if (dashIndex > 0 && dashIndex < inner.Length - 1)
            {
                string rawBase = inner.Substring(0, dashIndex);
                string trimmedBase = rawBase.Trim();
                if (DisplayNameMappings.TryGetValue(trimmedBase, out string mappedBase))
                {
                    string suffix = inner.Substring(dashIndex + 1);
                    formattedInner = $"{mappedBase}-{suffix}";
                }
                else
                {
                    formattedInner = inner;
                }
            }
            else
            {
                string trimmedInner = inner.Trim();
                formattedInner = DisplayNameMappings.TryGetValue(trimmedInner, out string mapped)
                    ? mapped
                    : inner;
            }

            return hasBrackets
                ? $"{KeywordTextParser.TokenOpenBracket}{formattedInner}{KeywordTextParser.TokenCloseBracket}"
                : formattedInner;
        }

        /// <summary>
        /// 对面向玩家的正文执行长词优先单遍术语替换：
        /// 将 大招点数上限/点数上限 -> 星律、大招点数/点数 -> 星频 以及全部旧词条名统一映射为展示术语。
        /// </summary>
        public static string ApplyDisplayTextReplacements(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text ?? string.Empty;
            }

            StringBuilder sb = null;
            int length = text.Length;
            int index = 0;

            while (index < length)
            {
                int matchedRuleIndex = -1;
                for (int r = 0; r < DisplayTextRules.Length; r++)
                {
                    string source = DisplayTextRules[r].Source;
                    if (index + source.Length <= length
                        && string.Compare(text, index, source, 0, source.Length, StringComparison.Ordinal) == 0)
                    {
                        matchedRuleIndex = r;
                        break;
                    }
                }

                if (matchedRuleIndex >= 0)
                {
                    if (sb == null)
                    {
                        sb = new StringBuilder(length);
                        if (index > 0)
                        {
                            sb.Append(text, 0, index);
                        }
                    }

                    sb.Append(DisplayTextRules[matchedRuleIndex].Target);
                    index += DisplayTextRules[matchedRuleIndex].Source.Length;
                }
                else
                {
                    if (sb != null)
                    {
                        sb.Append(text[index]);
                    }

                    index++;
                }
            }

            return sb != null ? sb.ToString() : text;
        }
    }
}
