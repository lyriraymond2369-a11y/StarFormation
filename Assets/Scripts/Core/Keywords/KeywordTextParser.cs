using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 文本词条解析后的单个片段（普通文本或已命中的 【效果名】 令牌）。
    /// </summary>
    public sealed class KeywordTextToken
    {
        private readonly string _text;
        private readonly KeywordDefinition _keyword;

        /// <summary>原始子串（拼接全部 Token.Text 可完整还原原文）。</summary>
        public string Text => _text;

        /// <summary>命中的词条定义；若为普通文本片段则为 null。</summary>
        public KeywordDefinition Keyword => _keyword;

        /// <summary>当前片段是否为已收录词条。</summary>
        public bool IsKeyword => _keyword != null;

        public KeywordTextToken(string text, KeywordDefinition keyword = null)
        {
            _text = text ?? string.Empty;
            _keyword = keyword;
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
                    if (TryResolveKeyword(candidateName, out KeywordDefinition matched))
                    {
                        if (index > plainStart)
                        {
                            tokens.Add(new KeywordTextToken(source.Substring(plainStart, index - plainStart)));
                        }

                        tokens.Add(new KeywordTextToken(
                            source.Substring(index, closeIndex - index + 1),
                            matched));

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
                    if (_catalog.TryGetById(relatedIds[i], out KeywordDefinition related)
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

        private bool TryResolveKeyword(string candidateName, out KeywordDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(candidateName))
            {
                definition = null;
                return false;
            }

            if (_catalog.TryGetByDisplayName(candidateName, out definition))
            {
                return true;
            }

            // 支持形如 【暴击蓄力-100】 的带数值后缀令牌解析
            int dashIndex = candidateName.IndexOf('-');
            if (dashIndex > 0 && dashIndex < candidateName.Length - 1)
            {
                string baseName = candidateName.Substring(0, dashIndex).Trim();
                string suffix = candidateName.Substring(dashIndex + 1).Trim();
                if (!string.IsNullOrEmpty(baseName)
                    && !string.IsNullOrEmpty(suffix)
                    && _catalog.TryGetByDisplayName(baseName, out definition))
                {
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
                    if (TryResolveKeyword(candidateName, out KeywordDefinition embedded)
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
