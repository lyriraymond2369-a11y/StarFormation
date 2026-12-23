using System;
using System.Collections.Generic;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 只读词条精确定义（不可变值对象，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class KeywordDefinition
    {
        private readonly string _id;
        private readonly string _displayName;
        private readonly KeywordCategory _category;
        private readonly string _shortDescription;
        private readonly bool _isStackable;
        private readonly IReadOnlyList<string> _relatedKeywordIds;

        /// <summary>词条全局唯一标识（如 kw_dmg_up）。</summary>
        public string Id => _id;

        /// <summary>词条中文精确名称（如 伤害提升、伤害降低、受伤提升、受伤降低）。</summary>
        public string DisplayName => _displayName;

        /// <summary>词条所属五大分类。</summary>
        public KeywordCategory Category => _category;

        /// <summary>词条精确规则说明（1–2 句，可内嵌 [词条名] 二级引用）。</summary>
        public string ShortDescription => _shortDescription;

        /// <summary>是否支持叠层。</summary>
        public bool IsStackable => _isStackable;

        /// <summary>显式关联的二级词条 ID 列表（只读）。</summary>
        public IReadOnlyList<string> RelatedKeywordIds => _relatedKeywordIds;

        public KeywordDefinition(
            string id,
            string displayName,
            KeywordCategory category,
            string shortDescription,
            bool isStackable = false,
            IReadOnlyList<string> relatedKeywordIds = null)
        {
            if (id == null)
            {
                throw new ArgumentNullException(nameof(id));
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Keyword Id cannot be empty or whitespace.", nameof(id));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("Keyword DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (!Enum.IsDefined(typeof(KeywordCategory), category))
            {
                throw new ArgumentOutOfRangeException(nameof(category), category, "Invalid KeywordCategory.");
            }

            if (shortDescription == null)
            {
                throw new ArgumentNullException(nameof(shortDescription));
            }

            if (string.IsNullOrWhiteSpace(shortDescription))
            {
                throw new ArgumentException("Keyword ShortDescription cannot be empty or whitespace.", nameof(shortDescription));
            }

            _id = id.Trim();
            _displayName = displayName.Trim();
            _category = category;
            _shortDescription = shortDescription.Trim();
            _isStackable = isStackable;
            _relatedKeywordIds = CopyRelatedIds(relatedKeywordIds);
        }

        private static IReadOnlyList<string> CopyRelatedIds(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                string raw = source[i];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string trimmed = raw.Trim();
                if (seen.Add(trimmed))
                {
                    list.Add(trimmed);
                }
            }

            return list.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(list.ToArray());
        }
    }
}
