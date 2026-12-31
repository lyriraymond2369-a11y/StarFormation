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
        private readonly string _loreText;
        private readonly string _loreTag;
        private readonly string _faction;
        private readonly string _originTag;
        private readonly string _eventThreadId;
        private readonly string _specialMechanismTag;
        private readonly bool _bossOnly;
        private readonly bool _eventOnly;
        private readonly bool _easterEggOnly;

        /// <summary>遗物唯一标识。</summary>
        public string RelicId => _relicId;

        /// <summary>遗物中文显示名称。</summary>
        public string DisplayName => _displayName;

        /// <summary>遗物星级枚举（1星 / 2星 / 3星，缺省默认 2星）。</summary>
        public RarityTier Rarity => _rarity;

        /// <summary>遗物星级数值（1 / 2 / 3，与 <see cref="Rarity"/> 互为语义镜像）。</summary>
        public int Star => (int)_rarity;

        /// <summary>遗物效果精确描述（支持嵌入 【词条-数值】 令牌）。</summary>
        public string Description => _description;

        /// <summary>遗物核心效果标签（支持 【词条-数值】 文本）。</summary>
        public string EffectTag => _effectTag;

        /// <summary>遗物附带的常驻基础属性加成（可选，默认零加成）。</summary>
        public StatBonus PassiveStatBonus => _passiveStatBonus;

        /// <summary>遗物附带的战斗触发效果列表（可选，默认空只读列表）。</summary>
        public IReadOnlyList<RelicEffectEntry> TriggerEffects => _triggerEffects;

        /// <summary>碎片化叙事背景文本（可选，默认空字符串）。</summary>
        public string LoreText => _loreText;

        /// <summary>世界观主题锚点标签（可选，默认 null）。</summary>
        public string LoreTag => _loreTag;

        /// <summary>遗物所属或遗留阵营标识（可选，默认 null）。</summary>
        public string Faction => _faction;

        /// <summary>遗物来源谱系标签（可选，默认 null）。</summary>
        public string OriginTag => _originTag;

        /// <summary>关联的跨房间主叙事线程 ID（可选，默认 null）。</summary>
        public string EventThreadId => _eventThreadId;

        /// <summary>3 星遗物专属特殊机制短标（可选，默认 null）。</summary>
        public string SpecialMechanismTag => _specialMechanismTag;

        /// <summary>是否为关底 Boss 专属主线遗物（true 时严格隔离于常规商店与非 Boss 奖励随机池）。</summary>
        public bool BossOnly => _bossOnly;

        /// <summary>是否为事件专属遗物（如纯负面【虚无】诅咒遗物；true 时严格隔离于常规商店与战斗/精英/Boss 奖励随机池）。</summary>
        public bool EventOnly => _eventOnly;

        /// <summary>是否为彩蛋专属遗物（true 时仅允许通过彩蛋事件发放，严格隔离于常规商店与战斗/精英/Boss 奖励随机池）。</summary>
        public bool EasterEggOnly => _easterEggOnly;

        public RelicDefinition(
            string relicId,
            string displayName,
            string description,
            string effectTag,
            RarityTier rarity = RarityTier.TwoStar,
            StatBonus passiveStatBonus = default,
            IReadOnlyList<RelicEffectEntry> triggerEffects = null,
            string loreText = null,
            string loreTag = null,
            string faction = null,
            string originTag = null,
            string eventThreadId = null,
            string specialMechanismTag = null,
            bool bossOnly = false,
            bool eventOnly = false,
            bool easterEggOnly = false)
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
            _loreText = string.IsNullOrWhiteSpace(loreText) ? string.Empty : loreText.Trim();
            _loreTag = NormalizeOptional(loreTag);
            _faction = NormalizeOptional(faction);
            _originTag = NormalizeOptional(originTag);
            _eventThreadId = NormalizeOptional(eventThreadId);
            _specialMechanismTag = NormalizeOptional(specialMechanismTag);
            _bossOnly = bossOnly;
            _eventOnly = eventOnly;
            _easterEggOnly = easterEggOnly;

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

        private static string NormalizeOptional(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
