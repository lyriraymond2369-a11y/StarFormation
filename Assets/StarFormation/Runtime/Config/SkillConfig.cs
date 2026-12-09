using System;
using UnityEngine;

namespace StarFormation.Config
{
    [CreateAssetMenu(menuName = "StarFormation/Config/Skill", fileName = "Skill_")]
    public sealed class SkillConfig : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private SkillType type;
        [SerializeField, Min(0.01f)] private float power = 1f;
        [SerializeField] private TargetRule targetRule = TargetRule.FrontFirst;
        [SerializeField, TextArea] private string description;
        [SerializeField, Min(0)] private int energyCost;

        public string Id => id;
        public string DisplayName => displayName;
        public SkillType Type => type;
        public float Power => power;
        public TargetRule TargetRule => targetRule;
        public string Description => description;
        public int EnergyCost => energyCost;

        public void ValidateOrThrow(string ownerId)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException($"{ownerId}: skill id is missing.");
            if (power <= 0f) throw new InvalidOperationException($"{ownerId}/{id}: skill power must be greater than zero.");
            if (targetRule != TargetRule.FrontFirst)
                throw new InvalidOperationException($"{ownerId}/{id}: P0 only supports FrontFirst targeting.");
        }
    }
}
