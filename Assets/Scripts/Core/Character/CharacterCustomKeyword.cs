using System;
using System.Collections.Generic;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 角色专有词条只读值对象（不可变、sealed、private readonly，零 UnityEngine 依赖）：
    /// 用于定义角色独自创新的专有机制词条（仍以中文方括号 【专有词条名】 在技能/被动文案中引用）。
    /// </summary>
    public sealed class CharacterCustomKeyword
    {
        private const char ForbiddenPlayTriangle = (char)0x25B6;

        private static readonly char[] ForbiddenNameBrackets =
        {
            '【', '】', '[', ']', '(', ')', '（', '）'
        };

        private readonly string _name;
        private readonly string _description;

        /// <summary>专有词条名（不含方括号，已 Trim，非空，如 "龙盾鎏辉"）。</summary>
        public string Name => _name;

        /// <summary>专有词条完整规则说明（非空，允许内部引用全局普通词条如 【护盾-300】）。</summary>
        public string Description => _description;

        /// <summary>规范令牌文本（格式为 "【Name】"）。</summary>
        public string Token => $"【{_name}】";

        public CharacterCustomKeyword(string name, string description)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            string trimmedName = name.Trim();
            if (trimmedName.Length == 0)
            {
                throw new ArgumentException("Custom keyword name cannot be empty or whitespace.", nameof(name));
            }

            if (trimmedName.IndexOf(ForbiddenPlayTriangle) >= 0)
            {
                throw new ArgumentException("Custom keyword name cannot contain forbidden symbol U+25B6.", nameof(name));
            }

            if (trimmedName.IndexOfAny(ForbiddenNameBrackets) >= 0)
            {
                throw new ArgumentException("Custom keyword name cannot contain brackets.", nameof(name));
            }

            if (description == null)
            {
                throw new ArgumentNullException(nameof(description));
            }

            string trimmedDescription = description.Trim();
            if (trimmedDescription.Length == 0)
            {
                throw new ArgumentException("Custom keyword description cannot be empty or whitespace.", nameof(description));
            }

            if (trimmedDescription.IndexOf(ForbiddenPlayTriangle) >= 0)
            {
                throw new ArgumentException("Custom keyword description cannot contain forbidden symbol U+25B6.", nameof(description));
            }

            _name = trimmedName;
            _description = trimmedDescription;
        }

        /// <summary>
        /// 校验并复制专有词条列表为不可变只读集合：
        /// 禁止 null 项、禁止同一角色内重名、禁止与全局 KeywordCatalog 重名。
        /// </summary>
        public static IReadOnlyList<CharacterCustomKeyword> NormalizeAndValidateList(
            IReadOnlyList<CharacterCustomKeyword> customKeywords,
            string paramName = "customKeywords")
        {
            if (customKeywords == null || customKeywords.Count == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            var copy = new CharacterCustomKeyword[customKeywords.Count];
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            KeywordCatalog globalCatalog = KeywordCatalog.Default;

            for (int i = 0; i < customKeywords.Count; i++)
            {
                CharacterCustomKeyword item = customKeywords[i];
                if (item == null)
                {
                    throw new ArgumentException("CustomKeywords cannot contain null entries.", paramName);
                }

                if (!seenNames.Add(item.Name))
                {
                    throw new ArgumentException(
                        $"Duplicate custom keyword '{item.Name}' within the same character.",
                        paramName);
                }

                if (globalCatalog.TryGetByDisplayName(item.Name, out _))
                {
                    throw new ArgumentException(
                        $"Custom keyword '{item.Name}' conflicts with global KeywordCatalog.",
                        paramName);
                }

                copy[i] = item;
            }

            return Array.AsReadOnly(copy);
        }

        /// <summary>
        /// 按出现顺序提取单段文本中引用的角色专有词条（【专有词条名】），自动去重。
        /// 仅匹配 customKeywords 中登记的专有词条，全局普通词条不会被收入。
        /// </summary>
        public static IReadOnlyList<CharacterCustomKeyword> ExtractReferencedFromText(
            string text,
            IReadOnlyList<CharacterCustomKeyword> customKeywords)
        {
            if (string.IsNullOrEmpty(text) || customKeywords == null || customKeywords.Count == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            return ExtractReferencedFromTexts(customKeywords, text);
        }

        /// <summary>
        /// 按出现顺序跨多段文本提取引用的角色专有词条（【专有词条名】），自动去重。
        /// </summary>
        public static IReadOnlyList<CharacterCustomKeyword> ExtractReferencedFromTexts(
            IReadOnlyList<CharacterCustomKeyword> customKeywords,
            params string[] texts)
        {
            if (customKeywords == null || customKeywords.Count == 0 || texts == null || texts.Length == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            var lookup = new Dictionary<string, CharacterCustomKeyword>(customKeywords.Count, StringComparer.Ordinal);
            for (int i = 0; i < customKeywords.Count; i++)
            {
                CharacterCustomKeyword kw = customKeywords[i];
                if (kw != null && !lookup.ContainsKey(kw.Name))
                {
                    lookup[kw.Name] = kw;
                }
            }

            if (lookup.Count == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            var results = new List<CharacterCustomKeyword>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int t = 0; t < texts.Length; t++)
            {
                string text = texts[t];
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                int index = 0;
                while (index < text.Length)
                {
                    if (text[index] != KeywordTextParser.TokenOpenBracket)
                    {
                        index++;
                        continue;
                    }

                    int closeIndex = FindMatchingClosingBracket(text, index);
                    if (closeIndex < 0)
                    {
                        index++;
                        continue;
                    }

                    string inner = text.Substring(index + 1, closeIndex - index - 1).Trim();
                    if (inner.Length > 0
                        && lookup.TryGetValue(inner, out CharacterCustomKeyword matched)
                        && seen.Add(matched.Name))
                    {
                        results.Add(matched);
                    }

                    index = closeIndex + 1;
                }
            }

            return results.Count == 0
                ? Array.Empty<CharacterCustomKeyword>()
                : Array.AsReadOnly(results.ToArray());
        }

        private static int FindMatchingClosingBracket(string text, int openBracketIndex)
        {
            for (int i = openBracketIndex + 1; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == KeywordTextParser.TokenCloseBracket)
                {
                    return i;
                }

                if (ch == KeywordTextParser.TokenOpenBracket)
                {
                    return -1;
                }
            }

            return -1;
        }
    }
}
