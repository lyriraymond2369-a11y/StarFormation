using System;
using StarFormation.Battle;
using UnityEngine;

namespace StarFormation.Config
{
    [CreateAssetMenu(menuName = "StarFormation/Config/Star Spirit", fileName = "Spirit_")]
    public sealed class StarSpiritConfig : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ElementType element;
        [SerializeField, Min(1)] private int baseHp = 1;
        [SerializeField, Min(1)] private int baseAttack = 1;
        [SerializeField, Min(0)] private int baseDefense;
        [SerializeField, Min(1)] private int baseSpeed = 1;
        [SerializeField] private SkillConfig normalSkill;
        [SerializeField] private SkillConfig ultimateSkill;
        [SerializeField] private string unlockStageId;
        [SerializeField] private Color placeholderColor = Color.white;

        public string Id => id;
        public string DisplayName => displayName;
        public ElementType Element => element;
        public string UnlockStageId => unlockStageId;
        public Color PlaceholderColor => placeholderColor;

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException($"{name}: spirit id is missing.");
            if (string.IsNullOrWhiteSpace(displayName)) throw new InvalidOperationException($"{id}: display name is missing.");
            if (baseHp <= 0 || baseAttack <= 0 || baseSpeed <= 0 || baseDefense < 0)
                throw new InvalidOperationException($"{id}: base stats are invalid.");
            if (normalSkill == null) throw new InvalidOperationException($"{id}: normal skill is missing.");
            if (ultimateSkill == null) throw new InvalidOperationException($"{id}: ultimate skill is missing.");
            normalSkill.ValidateOrThrow(id);
            ultimateSkill.ValidateOrThrow(id);
            if (normalSkill.Type != SkillType.Normal) throw new InvalidOperationException($"{id}: normal skill has the wrong type.");
            if (ultimateSkill.Type != SkillType.Ultimate) throw new InvalidOperationException($"{id}: ultimate skill has the wrong type.");
        }

        public BattleUnitDefinition ToBattleDefinition(float statScale = 1f)
        {
            ValidateOrThrow();
            if (statScale <= 0f) throw new ArgumentOutOfRangeException(nameof(statScale));
            return new BattleUnitDefinition(
                id, displayName, element,
                Mathf.Max(1, Mathf.RoundToInt(baseHp * statScale)),
                Mathf.Max(1, Mathf.RoundToInt(baseAttack * statScale)),
                Mathf.Max(0, Mathf.RoundToInt(baseDefense * statScale)),
                baseSpeed, normalSkill.Power, ultimateSkill.Power);
        }
    }
}
