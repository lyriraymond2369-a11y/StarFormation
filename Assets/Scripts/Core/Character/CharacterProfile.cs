using System;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 只读角色身份与技能档案值对象（不可变、sealed、private readonly，零 UnityEngine 依赖）。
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

        /// <summary>角色专属显示名称（如：铁壁·岳、星辉·凛）。</summary>
        public string DisplayName => _displayName;

        /// <summary>角色定位/称号（如：前排护卫、中排策应）。</summary>
        public string Title => _title;

        /// <summary>角色普攻名称。</summary>
        public string BasicAttackName => _basicAttackName;

        /// <summary>角色普攻精确描述（允许嵌入 【效果名】 令牌）。</summary>
        public string BasicAttackDescription => _basicAttackDescription;

        /// <summary>角色大招名称。</summary>
        public string UltimateName => _ultimateName;

        /// <summary>角色大招精确描述（允许嵌入 【效果名】 令牌；未实装结算时标注“大招·待实装”）。</summary>
        public string UltimateDescription => _ultimateDescription;

        /// <summary>角色被动技能名称（对应职业被动或角色专属被动，未配置时为空字符串）。</summary>
        public string PassiveName => _passiveName;

        /// <summary>角色被动技能描述（允许嵌入 【效果名】 令牌，未配置时默认“待实装”）。</summary>
        public string PassiveDescription => _passiveDescription;

        public CharacterProfile(
            string displayName,
            string title,
            string basicAttackName,
            string basicAttackDescription,
            string ultimateName,
            string ultimateDescription,
            string passiveName = null,
            string passiveDescription = null)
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

            _displayName = displayName.Trim();
            _title = title.Trim();
            _basicAttackName = basicAttackName.Trim();
            _basicAttackDescription = basicAttackDescription.Trim();
            _ultimateName = ultimateName.Trim();
            _ultimateDescription = ultimateDescription.Trim();
            _passiveName = string.IsNullOrWhiteSpace(passiveName) ? string.Empty : passiveName.Trim();
            _passiveDescription = string.IsNullOrWhiteSpace(passiveDescription) ? "待实装" : passiveDescription.Trim();
        }
    }
}
