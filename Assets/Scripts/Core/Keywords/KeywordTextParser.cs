using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 文本词条解析后的单个片段（普通文本或已命中的 【效果名】 / 【效果名-数值】 令牌）。
    /// </summary>
    public sealed class KeywordTextToken
    {
        private readonly string _text;
        private readonly KeywordDefinition _keyword;
        private readonly string _rawValueSuffix;
        private readonly int? _numericValue;
        private readonly ElementType _elementValue;
        private readonly FocusMode _focusMode;

        /// <summary>原始子串（拼接全部 Token.Text 可完整还原原文）。</summary>
        public string Text => _text;

        /// <summary>命中的词条定义；若为普通文本片段则为 null。</summary>
        public KeywordDefinition Keyword => _keyword;

        /// <summary>当前片段是否为已收录词条。</summary>
        public bool IsKeyword => _keyword != null;

        /// <summary>原始数值后缀字符串（如 "40"、"400"、"16%"、"水"、"全体"；无后缀时为空串）。</summary>
        public string RawValueSuffix => _rawValueSuffix;

        /// <summary>解析出的整数数值（如 【受伤提升-40】 为 40，【护盾-400】 为 400；无整数后缀时为 null）。</summary>
        public int? NumericValue => _numericValue;

        /// <summary>解析出的元素参数（如 【元素转化-火】 为 ElementType.Pyro；无元素后缀时为 ElementType.None）。</summary>
        public ElementType ElementValue => _elementValue;

        /// <summary>当前令牌是否携带有效七元素参数。</summary>
        public bool HasElementValue => _elementValue != ElementType.None;

        /// <summary>解析出的【集中】范围参数（如 【集中-全体】 为 FocusMode.All；无集中参数时为 FocusMode.None）。</summary>
        public FocusMode FocusMode => _focusMode;

        /// <summary>当前令牌是否携带有效【集中】范围参数。</summary>
        public bool HasFocusMode => _focusMode != FocusMode.None;

        /// <summary>当前令牌是否携带参数后缀（【效果名-数值】、【元素转化-火】 或 【集中-全体】）。</summary>
        public bool HasValueSuffix => !string.IsNullOrEmpty(_rawValueSuffix);

        /// <summary>
        /// 按令牌所带数值动态渲染的精确说明（如 【受伤提升-40】 -> "受到的伤害提升 40%"，【护盾-400】 -> "获得 400 点护盾"）。
        /// 非词条片段返回空串；不带数值后缀的词条返回 ShortDescription。
        /// </summary>
        public string FormattedDescription
        {
            get
            {
                if (_keyword == null)
                {
                    return string.Empty;
                }

                if (HasValueSuffix)
                {
                    return _keyword.FormatDescription(_rawValueSuffix);
                }

                return _keyword.ShortDescription;
            }
        }

        public KeywordTextToken(
            string text,
            KeywordDefinition keyword = null,
            string rawValueSuffix = null,
            int? numericValue = null,
            ElementType elementValue = ElementType.None,
            FocusMode focusMode = FocusMode.None)
        {
            ElementTypeUtility.Validate(elementValue, nameof(elementValue));
            FocusModeUtility.Validate(focusMode, nameof(focusMode));
            _text = text ?? string.Empty;
            _keyword = keyword;
            _rawValueSuffix = string.IsNullOrWhiteSpace(rawValueSuffix) ? string.Empty : rawValueSuffix.Trim();
            _numericValue = numericValue;
            _elementValue = elementValue;
            _focusMode = focusMode;
        }
    }

    /// <summary>
    /// 词条文本解析结果快照（不可变只读对象）。
    /// </summary>
    public sealed class KeywordParseResult
    {
        private readonly string _originalText;
        private readonly IReadOnlyList<KeywordTextToken> _tokens;
        private readonly IReadOnlyList<KeywordDefinition> _keywords;
        private readonly IReadOnlyList<KeywordDefinition> _expandedKeywords;

        /// <summary>完整保留的原始输入文本。</summary>
        public string OriginalText => _originalText;

        /// <summary>切分后的文本/词条令牌序列。</summary>
        public IReadOnlyList<KeywordTextToken> Tokens => _tokens;

        /// <summary>原文直接命中的词条列表（按首次出现顺序去重）。</summary>
        public IReadOnlyList<KeywordDefinition> Keywords => _keywords;

        /// <summary>包含嵌套关联词条展开后的完整词条列表（已去重、带 visited 与深度上限保护）。</summary>
        public IReadOnlyList<KeywordDefinition> ExpandedKeywords => _expandedKeywords;

        public KeywordParseResult(
            string originalText,
            IReadOnlyList<KeywordTextToken> tokens,
            IReadOnlyList<KeywordDefinition> keywords,
            IReadOnlyList<KeywordDefinition> expandedKeywords)
        {
            _originalText = originalText ?? string.Empty;
            _tokens = tokens ?? Array.Empty<KeywordTextToken>();
            _keywords = keywords ?? Array.Empty<KeywordDefinition>();
            _expandedKeywords = expandedKeywords ?? Array.Empty<KeywordDefinition>();
        }
    }

    /// <summary>
    /// 纯 C# 词条文本解析器：
    /// 1) 识别文本中形如 【效果名】 或 【效果名-数值】 的令牌并按首次出现顺序去重；
    /// 2) 未知 【不存在效果】 不抛异常，原样保留为普通文本；
    /// 3) 展开嵌套关联词条时采用 visited 集合 + 深度上限（默认且最大 2 层）防循环引用与防栈溢出。
    /// </summary>
    public sealed class KeywordTextParser
    {
        public const int MaxSupportedExpandDepth = 2;
        public const char TokenOpenBracket = '【';
        public const char TokenCloseBracket = '】';

        private readonly KeywordCatalog _catalog;

        public KeywordCatalog Catalog => _catalog;

        public KeywordTextParser(KeywordCatalog catalog = null)
        {
            _catalog = catalog ?? KeywordCatalog.Default;
        }

        /// <summary>
        /// 解析任意文本中的 【效果名】 或 【效果名-数值】 令牌，并按深度上限展开嵌套关联词条。
        /// </summary>
        public KeywordParseResult Parse(string text, int maxExpandDepth = MaxSupportedExpandDepth)
        {
            if (maxExpandDepth < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxExpandDepth),
                    maxExpandDepth,
                    "maxExpandDepth must be non-negative.");
            }

            string source = text ?? string.Empty;
            if (source.Length == 0)
            {
                return new KeywordParseResult(
                    string.Empty,
                    Array.Empty<KeywordTextToken>(),
                    Array.Empty<KeywordDefinition>(),
                    Array.Empty<KeywordDefinition>());
            }

            var tokens = new List<KeywordTextToken>();
            var directKeywords = new List<KeywordDefinition>();
            var directSeen = new HashSet<string>(StringComparer.Ordinal);

            int plainStart = 0;
            int index = 0;

            while (index < source.Length)
            {
                if (source[index] != TokenOpenBracket)
                {
                    index++;
                    continue;
                }

                int closeIndex = FindMatchingClosingBracket(source, index);
                if (closeIndex < 0)
                {
                    index++;
                    continue;
                }

                int innerLength = closeIndex - index - 1;
                if (innerLength > 0)
                {
                    string candidateName = source.Substring(index + 1, innerLength);
                    if (TryResolveKeyword(
                        candidateName,
                        out KeywordDefinition matched,
                        out string rawValueSuffix,
                        out int? numericValue,
                        out ElementType elementValue,
                        out FocusMode focusMode))
                    {
                        if (index > plainStart)
                        {
                            tokens.Add(new KeywordTextToken(source.Substring(plainStart, index - plainStart)));
                        }

                        tokens.Add(new KeywordTextToken(
                            source.Substring(index, closeIndex - index + 1),
                            matched,
                            rawValueSuffix,
                            numericValue,
                            elementValue,
                            focusMode));

                        if (directSeen.Add(matched.Id))
                        {
                            directKeywords.Add(matched);
                        }

                        index = closeIndex + 1;
                        plainStart = index;
                        continue;
                    }
                }

                // 未知词条或空括号：安全保留为普通文本，继续向后扫描
                index++;
            }

            if (plainStart < source.Length)
            {
                tokens.Add(new KeywordTextToken(source.Substring(plainStart)));
            }

            IReadOnlyList<KeywordDefinition> readonlyDirect = directKeywords.Count == 0
                ? Array.Empty<KeywordDefinition>()
                : Array.AsReadOnly(directKeywords.ToArray());

            IReadOnlyList<KeywordDefinition> expanded = ExpandRelatedKeywords(readonlyDirect, maxExpandDepth);

            return new KeywordParseResult(
                source,
                tokens.Count == 0 ? Array.Empty<KeywordTextToken>() : Array.AsReadOnly(tokens.ToArray()),
                readonlyDirect,
                expanded);
        }

        /// <summary>
        /// 从初始词条列表出发，迭代展开其 RelatedKeywordIds 与 ShortDescription 内嵌的 【效果名】；
        /// 使用 visited 集合与最大深度上限（夹紧至 [0, 2]）防止循环引用导致死循环或栈溢出。
        /// </summary>
        public IReadOnlyList<KeywordDefinition> ExpandRelatedKeywords(
            IReadOnlyList<KeywordDefinition> seedKeywords,
            int maxDepth = MaxSupportedExpandDepth)
        {
            if (maxDepth < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDepth),
                    maxDepth,
                    "maxDepth must be non-negative.");
            }

            if (seedKeywords == null || seedKeywords.Count == 0)
            {
                return Array.Empty<KeywordDefinition>();
            }

            int clampedMaxDepth = Math.Min(maxDepth, MaxSupportedExpandDepth);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<KeywordDefinition>(seedKeywords.Count);
            var queue = new Queue<QueueNode>();

            for (int i = 0; i < seedKeywords.Count; i++)
            {
                KeywordDefinition seed = seedKeywords[i];
                if (seed == null || !visited.Add(seed.Id))
                {
                    continue;
                }

                ordered.Add(seed);
                queue.Enqueue(new QueueNode(seed, 0));
            }

            while (queue.Count > 0)
            {
                QueueNode node = queue.Dequeue();
                if (node.Depth >= clampedMaxDepth)
                {
                    continue;
                }

                int nextDepth = node.Depth + 1;

                // 1) 展开显式声明的 RelatedKeywordIds
                IReadOnlyList<string> relatedIds = node.Definition.RelatedKeywordIds;
                for (int i = 0; i < relatedIds.Count; i++)
                {
                    if (TryGetCatalogOrSupplementById(relatedIds[i], out KeywordDefinition related)
                        && visited.Add(related.Id))
                    {
                        ordered.Add(related);
                        queue.Enqueue(new QueueNode(related, nextDepth));
                    }
                }

                // 2) 展开 ShortDescription 中内嵌的 【效果名】
                ExtractEmbeddedKeywords(node.Definition.ShortDescription, visited, ordered, queue, nextDepth);
            }

            return ordered.Count == 0 ? Array.Empty<KeywordDefinition>() : Array.AsReadOnly(ordered.ToArray());
        }

        /// <summary>
        /// 按词条定义与整数数值动态渲染说明（如 【受伤提升-40】 -> "受到的伤害提升 40%"，【护盾-400】 -> "获得 400 点护盾"）。
        /// </summary>
        public string FormatDescription(KeywordDefinition definition, int value)
        {
            if (definition == null)
            {
                return string.Empty;
            }

            return definition.FormatDescription(value);
        }

        /// <summary>
        /// 按词条 Id 或中文显示名与整数数值动态渲染说明；未命中目录时返回空串。
        /// </summary>
        public string FormatDescription(string keywordIdOrDisplayName, int value)
        {
            if (string.IsNullOrWhiteSpace(keywordIdOrDisplayName))
            {
                return string.Empty;
            }

            if (TryGetCatalogOrSupplementById(keywordIdOrDisplayName, out KeywordDefinition byId))
            {
                return byId.FormatDescription(value);
            }

            if (TryGetCatalogOrSupplementByDisplayName(keywordIdOrDisplayName, out KeywordDefinition byName))
            {
                return byName.FormatDescription(value);
            }

            return string.Empty;
        }

        /// <summary>
        /// 直接渲染已解析令牌的说明文本。
        /// </summary>
        public string FormatTokenDescription(KeywordTextToken token)
        {
            return token != null ? token.FormattedDescription : string.Empty;
        }

        /// <summary>
        /// 解析单个 【效果名-数值】 / 效果名-数值 令牌并输出对应动态说明（如 "【受伤提升-40】" -> "受到的伤害提升 40%"，"【护盾-400】" -> "获得 400 点护盾"）。
        /// </summary>
        public string FormatTokenDescription(string tokenText)
        {
            return TryFormatTokenDescription(tokenText, out string formatted, out _, out _, out _)
                ? formatted
                : string.Empty;
        }

        /// <summary>
        /// 尝试解析单个令牌（支持带或不带 【】 括号）并输出动态渲染说明、词条定义、原始数值后缀与整数值。
        /// </summary>
        public bool TryFormatTokenDescription(
            string tokenText,
            out string formattedDescription,
            out KeywordDefinition definition,
            out string rawValueSuffix,
            out int? numericValue)
        {
            if (!TryParseSingleToken(tokenText, out KeywordTextToken token) || !token.IsKeyword)
            {
                formattedDescription = string.Empty;
                definition = null;
                rawValueSuffix = string.Empty;
                numericValue = null;
                return false;
            }

            formattedDescription = token.FormattedDescription;
            definition = token.Keyword;
            rawValueSuffix = token.RawValueSuffix;
            numericValue = token.NumericValue;
            return true;
        }

        /// <summary>
        /// 尝试将单个令牌字符串（如 "【受伤提升-40】" 或 "受伤提升-40"）解析为 KeywordTextToken。
        /// </summary>
        public bool TryParseSingleToken(string tokenText, out KeywordTextToken token)
        {
            if (string.IsNullOrWhiteSpace(tokenText))
            {
                token = null;
                return false;
            }

            string trimmed = tokenText.Trim();
            string inner = trimmed;
            if (trimmed.Length >= 2
                && trimmed[0] == TokenOpenBracket
                && trimmed[trimmed.Length - 1] == TokenCloseBracket)
            {
                inner = trimmed.Substring(1, trimmed.Length - 2);
            }

            if (TryResolveKeyword(inner, out KeywordDefinition def, out string rawSuffix, out int? numericValue, out ElementType elementValue, out FocusMode focusMode))
            {
                string canonicalText = $"{TokenOpenBracket}{inner}{TokenCloseBracket}";
                token = new KeywordTextToken(canonicalText, def, rawSuffix, numericValue, elementValue, focusMode);
                return true;
            }

            token = null;
            return false;
        }

        /// <summary>
        /// 检测技能/效果描述文本中是否包含无后缀【元素附着】词条。
        /// </summary>
        public bool HasElementAttachmentKeyword(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            KeywordParseResult parsed = Parse(text, maxExpandDepth: 0);
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, "kw_element_attach")
                    && !token.HasValueSuffix)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 尝试从技能/效果描述文本中提取首个有效的 【元素转化-水/火/风/雷/冰/草/岩】 转化元素。
        /// </summary>
        public bool TryExtractElementConvert(string text, out ElementType element)
        {
            element = ElementType.None;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            KeywordParseResult parsed = Parse(text, maxExpandDepth: 0);
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, "kw_element_convert")
                    && token.HasElementValue)
                {
                    element = token.ElementValue;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 已收紧（T28.1）：【元素附着】已改为无后缀词条，不再支持【元素附着-X】解析，始终返回 false。
        /// </summary>
        public bool TryExtractElementAttachment(string text, out ElementType element)
        {
            element = ElementType.None;
            return false;
        }

        /// <summary>
        /// 尝试从描述文本中提取首个有效的 【元素摆脱-N】（N &gt; 0）己方小回合数。
        /// </summary>
        public bool TryExtractElementClearTurns(string text, out int turns)
        {
            turns = 0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            KeywordParseResult parsed = Parse(text, maxExpandDepth: 0);
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, "kw_element_clear")
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    turns = token.NumericValue.Value;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 尝试从描述文本中提取首个有效的 【集中-全体/横向/纵向】 模式参数。
        /// </summary>
        public bool TryExtractFocusMode(string text, out FocusMode focusMode)
        {
            focusMode = FocusMode.None;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            KeywordParseResult parsed = Parse(text, maxExpandDepth: 0);
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, "kw_focus_redirect")
                    && token.HasFocusMode)
                {
                    focusMode = token.FocusMode;
                    return true;
                }
            }

            return false;
        }

        private bool TryResolveKeyword(
            string candidateName,
            out KeywordDefinition definition,
            out string rawValueSuffix,
            out int? numericValue,
            out ElementType elementValue,
            out FocusMode focusMode)
        {
            rawValueSuffix = string.Empty;
            numericValue = null;
            elementValue = ElementType.None;
            focusMode = FocusMode.None;

            if (string.IsNullOrWhiteSpace(candidateName))
            {
                definition = null;
                return false;
            }

            if (TryGetCatalogOrSupplementByDisplayName(candidateName, out definition))
            {
                return true;
            }

            // 支持形如 【暴击蓄力-100】 / 【受伤提升-40】 / 【护盾-400】 / 【攻击提升-16%】 / 【元素转化-火】 / 【集中-全体】 的带参数后缀令牌解析
            int dashIndex = candidateName.IndexOf('-');
            if (dashIndex > 0 && dashIndex < candidateName.Length - 1)
            {
                string baseName = candidateName.Substring(0, dashIndex).Trim();
                string suffix = candidateName.Substring(dashIndex + 1).Trim();
                if (!string.IsNullOrEmpty(baseName)
                    && !string.IsNullOrEmpty(suffix)
                    && TryGetCatalogOrSupplementByDisplayName(baseName, out definition))
                {
                    // T28.1：【元素附着】已取消元素后缀，旧写法【元素附着-X】不再作为合法词条令牌解析
                    if (StringComparer.Ordinal.Equals(definition.Id, "kw_element_attach"))
                    {
                        definition = null;
                        return false;
                    }

                    if (StringComparer.Ordinal.Equals(definition.Id, "kw_element_convert"))
                    {
                        if (ElementTypeUtility.TryParseChinese(suffix, out ElementType parsedElement))
                        {
                            rawValueSuffix = suffix;
                            elementValue = parsedElement;
                            return true;
                        }

                        definition = null;
                        return false;
                    }

                    if (StringComparer.Ordinal.Equals(definition.Id, "kw_focus_redirect"))
                    {
                        if (FocusModeUtility.TryParseChinese(suffix, out FocusMode parsedFocusMode))
                        {
                            rawValueSuffix = suffix;
                            focusMode = parsedFocusMode;
                            return true;
                        }

                        definition = null;
                        return false;
                    }

                    rawValueSuffix = suffix;
                    if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    {
                        numericValue = parsed;
                    }
                    else if (suffix.EndsWith("%", StringComparison.Ordinal))
                    {
                        string numPart = suffix.Substring(0, suffix.Length - 1).Trim();
                        if (int.TryParse(numPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pctParsed))
                        {
                            numericValue = pctParsed;
                        }
                    }
                    else if (ElementTypeUtility.TryParseChinese(suffix, out ElementType extraElement))
                    {
                        elementValue = extraElement;
                    }
                    else if (FocusModeUtility.TryParseChinese(suffix, out FocusMode extraFocus))
                    {
                        focusMode = extraFocus;
                    }

                    return true;
                }
            }

            definition = null;
            return false;
        }

        private void ExtractEmbeddedKeywords(
            string description,
            HashSet<string> visited,
            List<KeywordDefinition> ordered,
            Queue<QueueNode> queue,
            int nextDepth)
        {
            if (string.IsNullOrEmpty(description))
            {
                return;
            }

            int index = 0;
            while (index < description.Length)
            {
                if (description[index] != TokenOpenBracket)
                {
                    index++;
                    continue;
                }

                int closeIndex = FindMatchingClosingBracket(description, index);
                if (closeIndex < 0)
                {
                    index++;
                    continue;
                }

                int innerLength = closeIndex - index - 1;
                if (innerLength > 0)
                {
                    string candidateName = description.Substring(index + 1, innerLength);
                    if (TryResolveKeyword(candidateName, out KeywordDefinition embedded, out _, out _, out _, out _)
                        && visited.Add(embedded.Id))
                    {
                        ordered.Add(embedded);
                        queue.Enqueue(new QueueNode(embedded, nextDepth));
                        index = closeIndex + 1;
                        continue;
                    }
                }

                index++;
            }
        }

        private static int FindMatchingClosingBracket(string text, int openBracketIndex)
        {
            for (int i = openBracketIndex + 1; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == TokenCloseBracket)
                {
                    return i;
                }

                if (ch == TokenOpenBracket)
                {
                    return -1;
                }
            }

            return -1;
        }

        private bool TryGetCatalogOrSupplementById(string id, out KeywordDefinition definition)
        {
            if (_catalog.TryGetById(id, out definition))
            {
                return true;
            }

            return KeywordRuntimeSupplementCatalog.TryGetById(id, out definition);
        }

        private bool TryGetCatalogOrSupplementByDisplayName(string displayName, out KeywordDefinition definition)
        {
            if (_catalog.TryGetByDisplayName(displayName, out definition))
            {
                return true;
            }

            return KeywordRuntimeSupplementCatalog.TryGetByDisplayName(displayName, out definition);
        }

        private readonly struct QueueNode
        {
            public readonly KeywordDefinition Definition;
            public readonly int Depth;

            public QueueNode(KeywordDefinition definition, int depth)
            {
                Definition = definition;
                Depth = depth;
            }
        }
    }
}
