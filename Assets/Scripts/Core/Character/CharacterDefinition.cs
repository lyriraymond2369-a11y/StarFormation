using System;
using System.Collections.Generic;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 角色单点只读定义（单一事实源，零 UnityEngine 依赖）：
    /// 一次登记同时覆盖 UnitId、身份文案、职业、星级、基础四维、普攻、三层被动与大招，
    /// 可无损投影为 <see cref="UnitTemplate"/> 与 <see cref="CharacterProfile"/>。
    /// </summary>
    public sealed class CharacterDefinition
    {
        private readonly string _unitId;
        private readonly string _displayName;
        private readonly string _title;
        private readonly RoleType _roleType;
        private readonly AdvancedRoleFlags _advancedRoleFlags;
        private readonly RarityTier _rarity;
        private readonly int _maxHp;
        private readonly int _attack;
        private readonly int _defense;
        private readonly int _speed;
        private readonly string _basicAttackName;
        private readonly string _basicAttackDescription;
        private readonly string _ultimateName;
        private readonly string _ultimateDescription;
        private readonly string _passiveName;
        private readonly string _passiveRoleLayer;
        private readonly string _passivePersistentLayer;
        private readonly string _passiveTriggerLayer;
        private readonly ElementType _element;
        private readonly double _basicAttackMultiplier;
        private readonly double _ultimateMultiplier;
        private readonly double? _critRate;
        private readonly double? _critResist;
        private readonly double? _blockRate;
        private readonly double? _pierceRate;
        private readonly int? _maxUltimatePoints;
        private readonly IReadOnlyList<CharacterCustomKeyword> _customKeywords;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _basicAttackEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _ultimateEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _passiveEffects;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;
        private readonly AttackTargetPattern? _basicAttackTargetPattern;
        private readonly SkillMultiplierMode _basicAttackMultiplierMode;
        private readonly AttackTargetPattern? _ultimateTargetPattern;
        private readonly SkillMultiplierMode _ultimateMultiplierMode;
        private readonly string _faction;
        private readonly string _originTag;
        private readonly CharacterDialogueHooksDto _dialogueHooks;

        public string UnitId => _unitId;
        public string DisplayName => _displayName;
        public string Title => _title;
        public RoleType RoleType => _roleType;

        /// <summary>高级职业位掩码（可与 RoleType 叠加，默认 None）。</summary>
        public AdvancedRoleFlags AdvancedRoleFlags => _advancedRoleFlags;

        public RarityTier Rarity => _rarity;
        public int MaxHp => _maxHp;
        public int Attack => _attack;
        public int Defense => _defense;
        public int Speed => _speed;
        public string BasicAttackName => _basicAttackName;
        public string BasicAttackDescription => _basicAttackDescription;
        public string UltimateName => _ultimateName;
        public string UltimateDescription => _ultimateDescription;
        public string PassiveName => _passiveName;
        public string PassiveRoleLayer => _passiveRoleLayer;
        public string PassivePersistentLayer => _passivePersistentLayer;
        public string PassiveTriggerLayer => _passiveTriggerLayer;

        /// <summary>角色元素属性（默认 ElementType.None）。</summary>
        public ElementType Element => _element;

        /// <summary>普攻伤害倍率（默认 1.0，即 100% 攻击力）。</summary>
        public double BasicAttackMultiplier => _basicAttackMultiplier;

        /// <summary>大招伤害倍率（默认 1.0，即 100% 攻击力）。</summary>
        public double UltimateMultiplier => _ultimateMultiplier;

        /// <summary>暴击率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? CritRate => _critRate;

        /// <summary>防暴率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? CritResist => _critResist;

        /// <summary>格挡率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? BlockRate => _blockRate;

        /// <summary>破击率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? PierceRate => _pierceRate;

        /// <summary>大招点数上限显式覆写（>= 1；null 表示回退到职业默认值）。</summary>
        public int? MaxUltimatePoints => _maxUltimatePoints;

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

        /// <summary>角色/怪物世界观阵营标识（T48/T49 可选字段，缺省为 null）。</summary>
        public string Faction => _faction;

        /// <summary>角色出身/构体谱系标签（T48/T49 可选字段，缺省为 null）。</summary>
        public string OriginTag => _originTag;

        /// <summary>角色轻量叙事短句钩子（T48/T49 可选字段，缺省为 null）。</summary>
        public CharacterDialogueHooksDto DialogueHooks => _dialogueHooks;

        public CharacterDefinition(
            string unitId,
            string displayName,
            string title,
            RoleType roleType,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passivePersistentLayer,
            string passiveTriggerLayer,
            string passiveName = null,
            string passiveRoleLayer = null,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null,
            IReadOnlyList<CharacterEffectEntryDto> ultimateEffects = null,
            IReadOnlyList<CharacterEffectEntryDto> passiveEffects = null,
            IReadOnlyList<CharacterEffectEntryDto> effects = null,
            IReadOnlyList<CharacterEffectEntryDto> basicAttackEffects = null,
            AdvancedRoleFlags advancedRoleFlags = AdvancedRoleFlags.None,
            AttackTargetPattern? basicAttackTargetPattern = null,
            SkillMultiplierMode basicAttackMultiplierMode = SkillMultiplierMode.PerTarget,
            AttackTargetPattern? ultimateTargetPattern = null,
            SkillMultiplierMode ultimateMultiplierMode = SkillMultiplierMode.PerTarget,
            string faction = null,
            string originTag = null,
            CharacterDialogueHooksDto dialogueHooks = null)
        {
            if (unitId == null)
            {
                throw new ArgumentNullException(nameof(unitId));
            }

            if (string.IsNullOrWhiteSpace(unitId))
            {
                throw new ArgumentException("UnitId cannot be empty or whitespace.", nameof(unitId));
            }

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

            if (!Enum.IsDefined(typeof(RoleType), roleType))
            {
                throw new ArgumentOutOfRangeException(nameof(roleType), roleType, "Invalid RoleType.");
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));
            ElementTypeUtility.Validate(element, nameof(element));
            AdvancedRoleFlagsUtility.Validate(advancedRoleFlags, nameof(advancedRoleFlags));
            ValidateMultiplier(basicAttackMultiplier, nameof(basicAttackMultiplier));
            ValidateMultiplier(ultimateMultiplier, nameof(ultimateMultiplier));
            ValidateOptionalProbabilityRate(critRate, nameof(critRate));
            ValidateOptionalProbabilityRate(critResist, nameof(critResist));
            ValidateOptionalProbabilityRate(blockRate, nameof(blockRate));
            ValidateOptionalProbabilityRate(pierceRate, nameof(pierceRate));
            ValidateOptionalMaxUltimatePoints(maxUltimatePoints, nameof(maxUltimatePoints));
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

            if (maxHp < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), maxHp, "MaxHp cannot be negative.");
            }

            if (attack < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(attack), attack, "Attack cannot be negative.");
            }

            if (defense < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(defense), defense, "Defense cannot be negative.");
            }

            if (speed < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), speed, "Speed cannot be negative.");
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

            _unitId = unitId.Trim();
            _displayName = displayName.Trim();
            _title = title.Trim();
            _roleType = roleType;
            _advancedRoleFlags = advancedRoleFlags;
            _rarity = rarity;
            _maxHp = maxHp;
            _attack = attack;
            _defense = defense;
            _speed = speed;
            _basicAttackName = basicAttackName.Trim();
            _basicAttackDescription = basicAttackDescription.Trim();
            _ultimateName = ultimateName.Trim();
            _ultimateDescription = ultimateDescription.Trim();
            _passiveName = string.IsNullOrWhiteSpace(passiveName)
                ? GetDefaultRolePassiveName(roleType)
                : passiveName.Trim();
            _passiveRoleLayer = string.IsNullOrWhiteSpace(passiveRoleLayer)
                ? GetDefaultRolePassiveLayerText(roleType)
                : passiveRoleLayer.Trim();
            _passivePersistentLayer = string.IsNullOrWhiteSpace(passivePersistentLayer)
                ? string.Empty
                : passivePersistentLayer.Trim();
            _passiveTriggerLayer = string.IsNullOrWhiteSpace(passiveTriggerLayer)
                ? string.Empty
                : passiveTriggerLayer.Trim();
            _element = element;
            _basicAttackMultiplier = basicAttackMultiplier;
            _ultimateMultiplier = ultimateMultiplier;
            _critRate = critRate;
            _critResist = critResist;
            _blockRate = blockRate;
            _pierceRate = pierceRate;
            _maxUltimatePoints = maxUltimatePoints;
            _customKeywords = CharacterCustomKeyword.NormalizeAndValidateList(customKeywords, nameof(customKeywords));
            _basicAttackEffects = CharacterEffectEntryDto.NormalizeList(basicAttackEffects, nameof(basicAttackEffects));
            _ultimateEffects = CharacterEffectEntryDto.NormalizeList(ultimateEffects, nameof(ultimateEffects));
            _passiveEffects = CharacterEffectEntryDto.NormalizeList(passiveEffects, nameof(passiveEffects));
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
            _basicAttackTargetPattern = basicAttackTargetPattern;
            _basicAttackMultiplierMode = basicAttackMultiplierMode;
            _ultimateTargetPattern = ultimateTargetPattern;
            _ultimateMultiplierMode = ultimateMultiplierMode;
            _faction = NormalizeOptionalNarrativeTag(faction, nameof(faction));
            _originTag = NormalizeOptionalNarrativeTag(originTag, nameof(originTag));
            _dialogueHooks = dialogueHooks;
        }

        /// <summary>按职业获取对应的默认职业被动名称（独立于 CharacterProfileCatalog，避免静态构造环）。</summary>
        public static string GetDefaultRolePassiveName(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.DPS:
                    return "主攻被动";
                case RoleType.Tank:
                    return "坦克被动";
                case RoleType.Speedster:
                    return "速攻被动";
                default:
                    return "均衡被动";
            }
        }

        /// <summary>按职业获取对应的默认被动第一层（共有职业层）文案。</summary>
        public static string GetDefaultRolePassiveLayerText(RoleType roleType)
        {
            return $"拥有【{GetDefaultRolePassiveName(roleType)}】;";
        }

        /// <summary>便捷构造：创建坦克职业角色定义（自动填充坦克被动第一层）。</summary>
        public static CharacterDefinition CreateTank(
            string unitId,
            string displayName,
            string title,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passivePersistentLayer,
            string passiveTriggerLayer,
            string passiveName = null,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            return new CharacterDefinition(
                unitId,
                displayName,
                title,
                RoleType.Tank,
                rarity,
                maxHp,
                attack,
                defense,
                speed,
                basicAttackName,
                basicAttackDescription,
                ultimateName,
                ultimateDescription,
                passivePersistentLayer,
                passiveTriggerLayer,
                passiveName,
                passiveRoleLayer: null,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints,
                customKeywords: customKeywords);
        }

        /// <summary>便捷构造：创建主攻职业角色定义（自动填充主攻被动第一层）。</summary>
        public static CharacterDefinition CreateDps(
            string unitId,
            string displayName,
            string title,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passivePersistentLayer,
            string passiveTriggerLayer,
            string passiveName = null,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            return new CharacterDefinition(
                unitId,
                displayName,
                title,
                RoleType.DPS,
                rarity,
                maxHp,
                attack,
                defense,
                speed,
                basicAttackName,
                basicAttackDescription,
                ultimateName,
                ultimateDescription,
                passivePersistentLayer,
                passiveTriggerLayer,
                passiveName,
                passiveRoleLayer: null,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints,
                customKeywords: customKeywords);
        }

        /// <summary>便捷构造：创建均衡职业角色定义（自动填充均衡被动第一层）。</summary>
        public static CharacterDefinition CreateBalanced(
            string unitId,
            string displayName,
            string title,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passivePersistentLayer,
            string passiveTriggerLayer,
            string passiveName = null,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            return new CharacterDefinition(
                unitId,
                displayName,
                title,
                RoleType.Balanced,
                rarity,
                maxHp,
                attack,
                defense,
                speed,
                basicAttackName,
                basicAttackDescription,
                ultimateName,
                ultimateDescription,
                passivePersistentLayer,
                passiveTriggerLayer,
                passiveName,
                passiveRoleLayer: null,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints,
                customKeywords: customKeywords);
        }

        /// <summary>便捷构造：创建速攻职业角色定义（自动填充速攻被动第一层）。</summary>
        public static CharacterDefinition CreateSpeedster(
            string unitId,
            string displayName,
            string title,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passivePersistentLayer,
            string passiveTriggerLayer,
            string passiveName = null,
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            return new CharacterDefinition(
                unitId,
                displayName,
                title,
                RoleType.Speedster,
                rarity,
                maxHp,
                attack,
                defense,
                speed,
                basicAttackName,
                basicAttackDescription,
                ultimateName,
                ultimateDescription,
                passivePersistentLayer,
                passiveTriggerLayer,
                passiveName,
                passiveRoleLayer: null,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints,
                customKeywords: customKeywords);
        }

        /// <summary>返回更新四维后的新不可变角色定义副本。</summary>
        public CharacterDefinition WithStats(int maxHp, int attack, int defense, int speed)
        {
            return new CharacterDefinition(
                _unitId,
                _displayName,
                _title,
                _roleType,
                _rarity,
                maxHp,
                attack,
                defense,
                speed,
                _basicAttackName,
                _basicAttackDescription,
                _ultimateName,
                _ultimateDescription,
                _passivePersistentLayer,
                _passiveTriggerLayer,
                _passiveName,
                _passiveRoleLayer,
                _element,
                _basicAttackMultiplier,
                _ultimateMultiplier,
                _critRate,
                _critResist,
                _blockRate,
                _pierceRate,
                _maxUltimatePoints,
                _customKeywords,
                _ultimateEffects,
                _passiveEffects,
                _effects,
                _basicAttackEffects,
                _advancedRoleFlags,
                _basicAttackTargetPattern,
                _basicAttackMultiplierMode,
                _ultimateTargetPattern,
                _ultimateMultiplierMode,
                _faction,
                _originTag,
                _dialogueHooks);
        }

        /// <summary>返回更新星级后的新不可变角色定义副本。</summary>
        public CharacterDefinition WithRarity(RarityTier rarity)
        {
            return new CharacterDefinition(
                _unitId,
                _displayName,
                _title,
                _roleType,
                rarity,
                _maxHp,
                _attack,
                _defense,
                _speed,
                _basicAttackName,
                _basicAttackDescription,
                _ultimateName,
                _ultimateDescription,
                _passivePersistentLayer,
                _passiveTriggerLayer,
                _passiveName,
                _passiveRoleLayer,
                _element,
                _basicAttackMultiplier,
                _ultimateMultiplier,
                _critRate,
                _critResist,
                _blockRate,
                _pierceRate,
                _maxUltimatePoints,
                _customKeywords,
                _ultimateEffects,
                _passiveEffects,
                _effects,
                _basicAttackEffects,
                _advancedRoleFlags,
                _basicAttackTargetPattern,
                _basicAttackMultiplierMode,
                _ultimateTargetPattern,
                _ultimateMultiplierMode,
                _faction,
                _originTag,
                _dialogueHooks);
        }

        /// <summary>返回更新元素属性后的新不可变角色定义副本。</summary>
        public CharacterDefinition WithElement(ElementType element)
        {
            return new CharacterDefinition(
                _unitId,
                _displayName,
                _title,
                _roleType,
                _rarity,
                _maxHp,
                _attack,
                _defense,
                _speed,
                _basicAttackName,
                _basicAttackDescription,
                _ultimateName,
                _ultimateDescription,
                _passivePersistentLayer,
                _passiveTriggerLayer,
                _passiveName,
                _passiveRoleLayer,
                element,
                _basicAttackMultiplier,
                _ultimateMultiplier,
                _critRate,
                _critResist,
                _blockRate,
                _pierceRate,
                _maxUltimatePoints,
                _customKeywords,
                _ultimateEffects,
                _passiveEffects,
                _effects,
                _basicAttackEffects,
                _advancedRoleFlags,
                _basicAttackTargetPattern,
                _basicAttackMultiplierMode,
                _ultimateTargetPattern,
                _ultimateMultiplierMode,
                _faction,
                _originTag,
                _dialogueHooks);
        }

        /// <summary>投影为只读 <see cref="UnitTemplate"/> 战斗/备战池快照。</summary>
        public UnitTemplate ToUnitTemplate()
        {
            return new UnitTemplate(
                unitId: _unitId,
                roleType: _roleType,
                maxHp: _maxHp,
                attack: _attack,
                defense: _defense,
                speed: _speed,
                rarity: _rarity,
                element: _element,
                critRate: _critRate,
                critResist: _critResist,
                blockRate: _blockRate,
                pierceRate: _pierceRate,
                maxUltimatePoints: _maxUltimatePoints,
                advancedRoleFlags: _advancedRoleFlags);
        }

        /// <summary>投影为只读 <see cref="CharacterProfile"/> 身份与技能档案。</summary>
        public CharacterProfile ToCharacterProfile()
        {
            return new CharacterProfile(
                displayName: _displayName,
                title: _title,
                basicAttackName: _basicAttackName,
                basicAttackDescription: _basicAttackDescription,
                ultimateName: _ultimateName,
                ultimateDescription: _ultimateDescription,
                passiveName: _passiveName,
                passiveDescription: null,
                passiveRoleLayer: _passiveRoleLayer,
                passivePersistentLayer: _passivePersistentLayer,
                passiveTriggerLayer: _passiveTriggerLayer,
                rarity: _rarity,
                element: _element,
                basicAttackMultiplier: _basicAttackMultiplier,
                ultimateMultiplier: _ultimateMultiplier,
                customKeywords: _customKeywords,
                ultimateEffects: _ultimateEffects,
                passiveEffects: _passiveEffects,
                effects: _effects,
                basicAttackEffects: _basicAttackEffects,
                advancedRoleFlags: _advancedRoleFlags,
                basicAttackTargetPattern: _basicAttackTargetPattern,
                basicAttackMultiplierMode: _basicAttackMultiplierMode,
                ultimateTargetPattern: _ultimateTargetPattern,
                ultimateMultiplierMode: _ultimateMultiplierMode);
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

        private static void ValidateOptionalProbabilityRate(double? rate, string paramName)
        {
            if (!rate.HasValue)
            {
                return;
            }

            double value = rate.Value;
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > 1.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a finite probability within [0.0, 1.0].");
            }
        }

        private static void ValidateOptionalMaxUltimatePoints(int? maxUltimatePoints, string paramName)
        {
            if (maxUltimatePoints.HasValue && maxUltimatePoints.Value < 1)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    maxUltimatePoints.Value,
                    $"{paramName} must be at least 1.");
            }
        }

        private static string NormalizeOptionalNarrativeTag(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (value.IndexOf('\u25B6') >= 0)
            {
                throw new ArgumentException($"{paramName} cannot contain forbidden symbol U+25B6.", paramName);
            }

            return value.Trim();
        }
    }
}
