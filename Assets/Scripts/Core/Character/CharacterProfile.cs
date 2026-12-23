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
        private readonly string _skillName;
        private readonly string _skillDescription;

        /// <summary>角色专属显示名称（如：铁壁·岳、星辉·凛）。</summary>
        public string DisplayName => _displayName;

        /// <summary>角色定位/称号（如：前排护卫、中排策应）。</summary>
        public string Title => _title;

        /// <summary>角色主技能名称。</summary>
        public string SkillName => _skillName;

        /// <summary>角色精确技能描述（允许嵌入 [词条名] 令牌）。</summary>
        public string SkillDescription => _skillDescription;

        public CharacterProfile(
            string displayName,
            string title,
            string skillName,
            string skillDescription)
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

            if (skillName == null)
            {
                throw new ArgumentNullException(nameof(skillName));
            }

            if (string.IsNullOrWhiteSpace(skillName))
            {
                throw new ArgumentException("SkillName cannot be empty or whitespace.", nameof(skillName));
            }

            if (skillDescription == null)
            {
                throw new ArgumentNullException(nameof(skillDescription));
            }

            if (string.IsNullOrWhiteSpace(skillDescription))
            {
                throw new ArgumentException("SkillDescription cannot be empty or whitespace.", nameof(skillDescription));
            }

            _displayName = displayName.Trim();
            _title = title.Trim();
            _skillName = skillName.Trim();
            _skillDescription = skillDescription.Trim();
        }
    }
}
