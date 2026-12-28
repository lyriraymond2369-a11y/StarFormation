using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 只读角色身份与技能档案值对象（不可变、sealed、private readonly，零 UnityEngine 依赖）。
    /// T15.7：支持三层被动结构（1. 共有职业层 / 2. 共有效果池长期层 / 3. 短期或角色专属触发层），并保留向后兼容构造参数。
    /// </summary>
    public sealed class CharacterProfile
    {
        private readonly string _displayName;
        private readonly string _title;
        private readonly string _basicAttackName;
        private readonly string _basicAttackDescription;
        private readonly string _ultimateName;
        private readonly string _ultimateDescription;
        private readonly string _passiveName;
        private readonly string _passiveDescription;
        private readonly string _passiveRoleLayer;
        private readonly string _passivePersistentLayer;
        private readonly string _passiveTriggerLayer;
        private readonly RarityTier _rarity;
        private readonly ElementType _element;
        private readonly AdvancedRoleFlags _advancedRoleFlags;
        private readonly double _basicAttackMultiplier;
        private readonly double _ultimateMultiplier;
        private readonly IReadOnlyList<CharacterCustomKeyword> _customKeywords;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _basicAttackEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _ultimateEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _passiveEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;
        private readonly AttackTargetPattern? _basicAttackTargetPattern;
        private readonly SkillMultiplierMode _basicAttackMultiplierMode;
        private readonly AttackTargetPattern? _ultimateTargetPattern;
        private readonly SkillMultiplierMode _ultimateMultiplierMode;

        /// <summary>角色专属显示名称（如：铁壁·岳、星辉·凛）。</summary>
        public string DisplayName => _displayName;

        /// <summary>角色定位/称号（如：前排护卫、中排策应）。</summary>
        public string Title => _title;

        /// <summary>角色普攻名称。</summary>
        public string BasicAttackName => _basicAttackName;

        /// <summary>角色普攻精确描述（允许嵌入 【效果名-数值】 令牌）。</summary>
        public string BasicAttackDescription => _basicAttackDescription;

        /// <summary>角色大招名称。</summary>
        public string UltimateName => _ultimateName;

        /// <summary>角色大招精确描述（允许嵌入 【效果名-数值】 令牌；未实装结算时标注“大招·待实装”）。</summary>
        public string UltimateDescription => _ultimateDescription;

        /// <summary>角色被动技能名称（对应职业被动或角色专属被动，未配置时为空字符串）。</summary>
        public string PassiveName => _passiveName;

        /// <summary>角色被动技能完整描述（支持三层结构，允许嵌入 【效果名-数值】 令牌，未配置时默认“待实装”）。</summary>
        public string PassiveDescription => _passiveDescription;

        /// <summary>被动第一层（共有职业层，如“拥有【坦克被动】;”）。未分拆配置时为空字符串。</summary>
        public string PassiveRoleLayer => _passiveRoleLayer;

        /// <summary>被动第二层（共有效果池长期层，如“拥有【受伤降低-20】;”）。未分拆配置时为空字符串。</summary>
        public string PassivePersistentLayer => _passivePersistentLayer;

        /// <summary>被动第三层（回合/条件触发的短期效果或角色专属机制）。未分拆配置时为空字符串。</summary>
        public string PassiveTriggerLayer => _passiveTriggerLayer;

        /// <summary>当前档案是否包含结构化三层被动数据。</summary>
        public bool HasStructuredPassive =>
            !string.IsNullOrEmpty(_passiveRoleLayer)
            || !string.IsNullOrEmpty(_passivePersistentLayer)
            || !string.IsNullOrEmpty(_passiveTriggerLayer);

        /// <summary>角色星级（1星 / 2星 / 3星，默认 1星）。</summary>
        public RarityTier Rarity => _rarity;

        /// <summary>角色元素属性（默认 ElementType.None）。</summary>
        public ElementType Element => _element;

        /// <summary>高级职业位掩码（可与 RoleType 叠加，默认 None）。</summary>
        public AdvancedRoleFlags AdvancedRoleFlags => _advancedRoleFlags;

        /// <summary>普攻伤害倍率（默认 1.0，即 100% 攻击力）。</summary>
        public double BasicAttackMultiplier => _basicAttackMultiplier;

        /// <summary>大招伤害倍率（默认 1.0，即 100% 攻击力；大招未实装时亦标注设计倍率如 1.5 / 2.0）。</summary>
        public double UltimateMultiplier => _ultimateMultiplier;

        /// <summary>角色自带的专有词条只读集合（默认空只读集合）。</summary>
        public IReadOnlyList<CharacterCustomKeyword> CustomKeywords => _customKeywords;

        /// <summary>普攻结构化效果只读集合（Schema v2 可选字段，默认空只读集合）。</summary>
        public IReadOnlyList<CharacterEffectEntryDto> BasicAttackEffects => _basicAttackEffects;

        /// <summary>大招结构化效果只读集合（Schema v2 可选字段，默认空只读集合）。</summary>
        public IReadOnlyList<CharacterEffectEntryDto> UltimateEffects => _ultimateEffects;

        /// <summary>被动结构化效果只读集合（Schema v2 可选字段，默认空只读集合）。</summary>
        public IReadOnlyList<CharacterEffectEntryDto> PassiveEffects => _passiveEffects;

        /// <summary>角色根节点结构化效果只读集合（Schema v2 可选字段，默认空只读集合）。</summary>
        public IReadOnlyList<CharacterEffectEntryDto> Effects => _effects;

        /// <summary>可选普攻索敌模式（null 表示沿用既有默认单体索敌）。</summary>
        public AttackTargetPattern? BasicAttackTargetPattern => _basicAttackTargetPattern;

        /// <summary>可选普攻倍率分配模式（默认 PerTarget）。</summary>
        public SkillMultiplierMode BasicAttackMultiplierMode => _basicAttackMultiplierMode;

        /// <summary>可选大招索敌模式（null 表示沿用既有默认单体索敌）。</summary>
        public AttackTargetPattern? UltimateTargetPattern => _ultimateTargetPattern;

        /// <summary>可选大招倍率分配模式（默认 PerTarget）。</summary>
        public SkillMultiplierMode UltimateMultiplierMode => _ultimateMultiplierMode;

        /// <summary>按专有词条名（不含方括号）精确查找当前角色的专有词条。</summary>
        public bool TryGetCustomKeyword(string name, out CharacterCustomKeyword keyword)
        {
            keyword = null;
            if (string.IsNullOrWhiteSpace(name) || _customKeywords.Count == 0)
            {
                return false;
            }

            string trimmed = name.Trim();
            for (int i = 0; i < _customKeywords.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_customKeywords[i].Name, trimmed))
                {
                    keyword = _customKeywords[i];
                    return true;
                }
            }

            return false;
        }

        public CharacterProfile(
            string displayName,
            string title,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passiveName = null,
            string passiveDescription = null,
            string passiveRoleLayer = null,
            string passivePersistentLayer = null,
            string passiveTriggerLayer = null,
            RarityTier rarity = RarityTier.OneStar,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null,
            IReadOnlyList<CharacterEffectEntryDto> ultimateEffects = null,
            IReadOnlyList<CharacterEffectEntryDto> passiveEffects = null,
            IReadOnlyList<CharacterEffectEntryDto> effects = null,
            IReadOnlyList<CharacterEffectEntryDto> basicAttackEffects = null,
            AdvancedRoleFlags advancedRoleFlags = AdvancedRoleFlags.None,
            AttackTargetPattern? basicAttackTargetPattern = null,
            SkillMultiplierMode basicAttackMultiplierMode = SkillMultiplierMode.PerTarget,
            AttackTargetPattern? ultimateTargetPattern = null,
            SkillMultiplierMode ultimateMultiplierMode = SkillMultiplierMode.PerTarget)
        {
            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (title == null)
            {
                throw new ArgumentNullException(nameof(title));
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException("Title cannot be empty or whitespace.", nameof(title));
            }

            if (basicAttackName == null)
            {
                throw new ArgumentNullException(nameof(basicAttackName));
            }

            if (string.IsNullOrWhiteSpace(basicAttackName))
            {
                throw new ArgumentException("BasicAttackName cannot be empty or whitespace.", nameof(basicAttackName));
            }

            if (basicAttackDescription == null)
            {
                throw new ArgumentNullException(nameof(basicAttackDescription));
            }

            if (string.IsNullOrWhiteSpace(basicAttackDescription))
            {
                throw new ArgumentException("BasicAttackDescription cannot be empty or whitespace.", nameof(basicAttackDescription));
            }

            if (ultimateName == null)
            {
                throw new ArgumentNullException(nameof(ultimateName));
            }

            if (string.IsNullOrWhiteSpace(ultimateName))
            {
                throw new ArgumentException("UltimateName cannot be empty or whitespace.", nameof(ultimateName));
            }

            if (ultimateDescription == null)
            {
                throw new ArgumentNullException(nameof(ultimateDescription));
            }

            if (string.IsNullOrWhiteSpace(ultimateDescription))
            {
                throw new ArgumentException("UltimateDescription cannot be empty or whitespace.", nameof(ultimateDescription));
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));
            ElementTypeUtility.Validate(element, nameof(element));
            AdvancedRoleFlagsUtility.Validate(advancedRoleFlags, nameof(advancedRoleFlags));
            ValidateMultiplier(basicAttackMultiplier, nameof(basicAttackMultiplier));
            ValidateMultiplier(ultimateMultiplier, nameof(ultimateMultiplier));
            if (basicAttackTargetPattern.HasValue && !Enum.IsDefined(typeof(AttackTargetPattern), basicAttackTargetPattern.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(basicAttackTargetPattern), basicAttackTargetPattern.Value, "Invalid AttackTargetPattern.");
            }

            if (!Enum.IsDefined(typeof(SkillMultiplierMode), basicAttackMultiplierMode))
            {
                throw new ArgumentOutOfRangeException(nameof(basicAttackMultiplierMode), basicAttackMultiplierMode, "Invalid SkillMultiplierMode.");
            }

            if (ultimateTargetPattern.HasValue && !Enum.IsDefined(typeof(AttackTargetPattern), ultimateTargetPattern.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(ultimateTargetPattern), ultimateTargetPattern.Value, "Invalid AttackTargetPattern.");
            }

            if (!Enum.IsDefined(typeof(SkillMultiplierMode), ultimateMultiplierMode))
            {
                throw new ArgumentOutOfRangeException(nameof(ultimateMultiplierMode), ultimateMultiplierMode, "Invalid SkillMultiplierMode.");
            }

            _displayName = displayName.Trim();
            _title = title.Trim();
            _basicAttackName = basicAttackName.Trim();
            _basicAttackDescription = basicAttackDescription.Trim();
            _ultimateName = ultimateName.Trim();
            _ultimateDescription = ultimateDescription.Trim();
            _passiveName = string.IsNullOrWhiteSpace(passiveName) ? string.Empty : passiveName.Trim();
            _passiveRoleLayer = string.IsNullOrWhiteSpace(passiveRoleLayer) ? string.Empty : passiveRoleLayer.Trim();
            _passivePersistentLayer = string.IsNullOrWhiteSpace(passivePersistentLayer) ? string.Empty : passivePersistentLayer.Trim();
            _passiveTriggerLayer = string.IsNullOrWhiteSpace(passiveTriggerLayer) ? string.Empty : passiveTriggerLayer.Trim();
            _rarity = rarity;
            _element = element;
            _advancedRoleFlags = advancedRoleFlags;
            _basicAttackMultiplier = basicAttackMultiplier;
            _ultimateMultiplier = ultimateMultiplier;
            _customKeywords = CharacterCustomKeyword.NormalizeAndValidateList(customKeywords, nameof(customKeywords));
            _basicAttackEffects = CharacterEffectEntryDto.NormalizeList(basicAttackEffects, nameof(basicAttackEffects));
            _ultimateEffects = CharacterEffectEntryDto.NormalizeList(ultimateEffects, nameof(ultimateEffects));
            _passiveEffects = CharacterEffectEntryDto.NormalizeList(passiveEffects, nameof(passiveEffects));
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
            _basicAttackTargetPattern = basicAttackTargetPattern;
            _basicAttackMultiplierMode = basicAttackMultiplierMode;
            _ultimateTargetPattern = ultimateTargetPattern;
            _ultimateMultiplierMode = ultimateMultiplierMode;

            if (!string.IsNullOrWhiteSpace(passiveDescription))
            {
                _passiveDescription = passiveDescription.Trim();
            }
            else if (HasStructuredPassive)
            {
                _passiveDescription = FormatThreeLayerPassiveDescription(
                    _passiveRoleLayer,
                    _passivePersistentLayer,
                    _passiveTriggerLayer);
            }
            else
            {
                _passiveDescription = "待实装";
            }
        }

        /// <summary>
        /// 按三层结构拼接规范被动文案：
        /// 1. 共有职业层
        /// 2. 共有效果池长期层
        /// 3. 短期/角色专属触发层
        /// </summary>
        public static string FormatThreeLayerPassiveDescription(
            string roleLayer,
            string persistentLayer,
            string triggerLayer)
        {
            var sb = new StringBuilder();
            int index = 1;

            AppendPassiveLayer(sb, ref index, roleLayer);
            AppendPassiveLayer(sb, ref index, persistentLayer);
            AppendPassiveLayer(sb, ref index, triggerLayer);

            return sb.Length > 0 ? sb.ToString() : "待实装";
        }

        private static void AppendPassiveLayer(StringBuilder sb, ref int index, string layerText)
        {
            if (string.IsNullOrWhiteSpace(layerText))
            {
                return;
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(index).Append(". ").Append(layerText.Trim());
            index++;
        }

        /// <summary>
        /// 统一格式化技能伤害倍率展示文本（如 1.0 -&gt; "倍率：100% 攻击力"，2.0 -&gt; "倍率：200% 攻击力"）。
        /// </summary>
        public static string FormatMultiplierLine(double multiplier)
        {
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
            {
                return "倍率：0% 攻击力";
            }

            double pct = Math.Round(multiplier * 100.0, 1, MidpointRounding.AwayFromZero);
            return $"倍率：{pct.ToString("0.#", CultureInfo.InvariantCulture)}% 攻击力";
        }

        private static void ValidateMultiplier(double multiplier, string paramName)
        {
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    multiplier,
                    $"{paramName} must be a non-negative finite number.");
            }
        }
    }
}
