using System;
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

        public string UnitId => _unitId;
        public string DisplayName => _displayName;
        public string Title => _title;
        public RoleType RoleType => _roleType;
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
            double ultimateMultiplier = 1.0)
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
            ValidateMultiplier(basicAttackMultiplier, nameof(basicAttackMultiplier));
            ValidateMultiplier(ultimateMultiplier, nameof(ultimateMultiplier));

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
            double ultimateMultiplier = 1.0)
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
                ultimateMultiplier: ultimateMultiplier);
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
            double ultimateMultiplier = 1.0)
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
                ultimateMultiplier: ultimateMultiplier);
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
            double ultimateMultiplier = 1.0)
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
                ultimateMultiplier: ultimateMultiplier);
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
            double ultimateMultiplier = 1.0)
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
                ultimateMultiplier: ultimateMultiplier);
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
                _ultimateMultiplier);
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
                _ultimateMultiplier);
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
                _ultimateMultiplier);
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
                element: _element);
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
                ultimateMultiplier: _ultimateMultiplier);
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
