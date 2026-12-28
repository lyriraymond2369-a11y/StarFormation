using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;

namespace StarGrid.Core.Relic
{
    /// <summary>
    /// 只读遗物定义值对象（不可变、sealed、private readonly，零 UnityEngine 依赖）：
    /// 与可叠层永久 Buff 解耦，单局内防重复获取。
    /// </summary>
    public sealed class RelicDefinition
    {
        private readonly string _relicId;
        private readonly string _displayName;
        private readonly RarityTier _rarity;
        private readonly string _description;
        private readonly string _effectTag;
        private readonly StatBonus _passiveStatBonus;
        private readonly IReadOnlyList<RelicEffectEntry> _triggerEffects;

        /// <summary>遗物唯一标识。</summary>
        public string RelicId => _relicId;

        /// <summary>遗物中文显示名称。</summary>
        public string DisplayName => _displayName;

        /// <summary>遗物星级（默认 2星 / 3星）。</summary>
        public RarityTier Rarity => _rarity;

        /// <summary>遗物效果精确描述（支持嵌入 【词条-数值】 令牌）。</summary>
        public string Description => _description;

        /// <summary>遗物核心效果标签（支持 【词条-数值】 文本）。</summary>
        public string EffectTag => _effectTag;

        /// <summary>遗物附带的常驻基础属性加成（可选，默认零加成）。</summary>
        public StatBonus PassiveStatBonus => _passiveStatBonus;

        /// <summary>遗物附带的战斗触发效果列表（可选，默认空只读列表）。</summary>
        public IReadOnlyList<RelicEffectEntry> TriggerEffects => _triggerEffects;

        public RelicDefinition(
            string relicId,
            string displayName,
            string description,
            string effectTag,
            RarityTier rarity = RarityTier.TwoStar,
            StatBonus passiveStatBonus = default,
            IReadOnlyList<RelicEffectEntry> triggerEffects = null)
        {
            if (relicId == null)
            {
                throw new ArgumentNullException(nameof(relicId));
            }

            if (string.IsNullOrWhiteSpace(relicId))
            {
                throw new ArgumentException("RelicId cannot be empty or whitespace.", nameof(relicId));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (description == null)
            {
                throw new ArgumentNullException(nameof(description));
            }

            if (string.IsNullOrWhiteSpace(description))
            {
                throw new ArgumentException("Description cannot be empty or whitespace.", nameof(description));
            }

            if (effectTag == null)
            {
                throw new ArgumentNullException(nameof(effectTag));
            }

            if (string.IsNullOrWhiteSpace(effectTag))
            {
                throw new ArgumentException("EffectTag cannot be empty or whitespace.", nameof(effectTag));
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));

            _relicId = relicId.Trim();
            _displayName = displayName.Trim();
            _rarity = rarity;
            _description = description.Trim();
            _effectTag = effectTag.Trim();
            _passiveStatBonus = passiveStatBonus;

            if (triggerEffects == null || triggerEffects.Count == 0)
            {
                _triggerEffects = Array.Empty<RelicEffectEntry>();
            }
            else
            {
                var copy = new RelicEffectEntry[triggerEffects.Count];
                for (int i = 0; i < triggerEffects.Count; i++)
                {
                    if (triggerEffects[i] == null)
                    {
                        throw new ArgumentException(
                            "TriggerEffects cannot contain null RelicEffectEntry.",
                            nameof(triggerEffects));
                    }

                    copy[i] = triggerEffects[i];
                }

                _triggerEffects = Array.AsReadOnly(copy);
            }
        }
    }
}
