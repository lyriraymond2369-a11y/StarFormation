using System;

namespace StarFormation.Battle
{
    public static class BattleStatScaler
    {
        public const double GrowthPerLevel = 0.12d;

        public static int ScaleCombatStat(int baseValue, int level, double enemyStatScale = 1d)
        {
            if (baseValue < 0) throw new ArgumentOutOfRangeException(nameof(baseValue));
            if (level < 1) throw new ArgumentOutOfRangeException(nameof(level));
            if (enemyStatScale <= 0d) throw new ArgumentOutOfRangeException(nameof(enemyStatScale));
            int leveled = (int)Math.Floor(baseValue * (1d + GrowthPerLevel * (level - 1)));
            return (int)Math.Floor(leveled * enemyStatScale);
        }

        public static BattleUnitDefinition Scale(BattleUnitDefinition baseUnit, int level, double enemyStatScale = 1d)
        {
            if (baseUnit == null) throw new ArgumentNullException(nameof(baseUnit));
            return new BattleUnitDefinition(baseUnit.Id, baseUnit.DisplayName, baseUnit.Element,
                Math.Max(1, ScaleCombatStat(baseUnit.MaxHp, level, enemyStatScale)),
                Math.Max(1, ScaleCombatStat(baseUnit.Attack, level, enemyStatScale)),
                Math.Max(0, ScaleCombatStat(baseUnit.Defense, level, enemyStatScale)),
                baseUnit.Speed, baseUnit.NormalPower, baseUnit.UltimatePower);
        }
    }
}
