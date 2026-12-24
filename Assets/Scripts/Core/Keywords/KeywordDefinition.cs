using System;
using System.Collections.Generic;
using System.Globalization;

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
        private readonly string _valueDescriptionTemplate;
        private readonly bool _isCharacterExclusive;

        /// <summary>词条全局唯一标识（如 kw_dmg_up）。</summary>
        public string Id => _id;

        /// <summary>词条中文精确名称（如 伤害提升、伤害降低、受伤提升、受伤降低、护盾）。</summary>
        public string DisplayName => _displayName;

        /// <summary>词条所属五大分类。</summary>
        public KeywordCategory Category => _category;

        /// <summary>词条精确规则说明（1–2 句，可内嵌 【效果名】 二级引用）。</summary>
        public string ShortDescription => _shortDescription;

        /// <summary>是否支持叠层。</summary>
        public bool IsStackable => _isStackable;

        /// <summary>显式关联的二级词条 ID 列表（只读）。</summary>
        public IReadOnlyList<string> RelatedKeywordIds => _relatedKeywordIds;

        /// <summary>带数值渲染模板（含 {0} 占位符，如 "受到的伤害提升 {0}%" 或 "获得 {0} 点护盾"；无模板时为空串）。</summary>
        public string ValueDescriptionTemplate => _valueDescriptionTemplate;

        /// <summary>是否为角色/职业专有效果（用于 UI 侧边卡收口展示；基础通用效果为 false）。</summary>
        public bool IsCharacterExclusive => _isCharacterExclusive;

        public KeywordDefinition(
            string id,
            string displayName,
            KeywordCategory category,
            string shortDescription,
            bool isStackable = false,
            IReadOnlyList<string> relatedKeywordIds = null,
            string valueDescriptionTemplate = null,
            bool isCharacterExclusive = false)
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
            _valueDescriptionTemplate = string.IsNullOrWhiteSpace(valueDescriptionTemplate)
                ? string.Empty
                : valueDescriptionTemplate.Trim();
            _isCharacterExclusive = isCharacterExclusive;
        }

        /// <summary>
        /// 按给定整数数值动态渲染词条说明（如 【受伤提升-40】 -> "受到的伤害提升 40%"，【护盾-400】 -> "获得 400 点护盾"）。
        /// 无数值模板时回退返回 ShortDescription。
        /// </summary>
        public string FormatDescription(int value)
        {
            if (string.IsNullOrEmpty(_valueDescriptionTemplate))
            {
                return _shortDescription;
            }

            return string.Format(CultureInfo.InvariantCulture, _valueDescriptionTemplate, value);
        }

        /// <summary>
        /// 按给定原始数值后缀（如 "40"、"400"、"16%"）动态渲染词条说明。
        /// 空白或无数值模板时回退返回 ShortDescription。
        /// </summary>
        public string FormatDescription(string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return _shortDescription;
            }

            string trimmed = rawValue.Trim();
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericValue))
            {
                return FormatDescription(numericValue);
            }

            if (string.IsNullOrEmpty(_valueDescriptionTemplate))
            {
                return _shortDescription;
            }

            if (trimmed.EndsWith("%", StringComparison.Ordinal))
            {
                if (_valueDescriptionTemplate.IndexOf("{0}%", StringComparison.Ordinal) >= 0)
                {
                    string withoutPercent = trimmed.Substring(0, trimmed.Length - 1).Trim();
                    return string.Format(CultureInfo.InvariantCulture, _valueDescriptionTemplate, withoutPercent);
                }

                if (_valueDescriptionTemplate.EndsWith("{0} 点", StringComparison.Ordinal))
                {
                    string percentTemplate = _valueDescriptionTemplate.Substring(0, _valueDescriptionTemplate.Length - 2);
                    return string.Format(CultureInfo.InvariantCulture, percentTemplate, trimmed);
                }
            }

            return string.Format(CultureInfo.InvariantCulture, _valueDescriptionTemplate, trimmed);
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
