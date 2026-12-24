using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 职业基础属性模板与浮动区间（MVP 占位基准值，后续可替换为外部配置驱动）。
    /// </summary>
    internal readonly struct RoleAttributeTemplate
    {
        public int BaseMaxHp { get; }
        public int MaxHpVariance { get; }
        public int BaseAttack { get; }
        public int AttackVariance { get; }
        public int BaseDefense { get; }
        public int DefenseVariance { get; }
        public int BaseSpeed { get; }
        public int SpeedVariance { get; }
        public double BaseCritRate { get; }
        public double BaseCritResist { get; }
        public double BaseBlockRate { get; }
        public double BasePierceRate { get; }

        public RoleAttributeTemplate(
            int baseMaxHp, int maxHpVariance,
            int baseAttack, int attackVariance,
            int baseDefense, int defenseVariance,
            int baseSpeed, int speedVariance,
            double baseCritRate,
            double baseCritResist,
            double baseBlockRate,
            double basePierceRate)
        {
            BaseMaxHp = baseMaxHp;
            MaxHpVariance = maxHpVariance;
            BaseAttack = baseAttack;
            AttackVariance = attackVariance;
            BaseDefense = baseDefense;
            DefenseVariance = defenseVariance;
            BaseSpeed = baseSpeed;
            SpeedVariance = speedVariance;
            BaseCritRate = baseCritRate;
            BaseCritResist = baseCritResist;
            BaseBlockRate = baseBlockRate;
            BasePierceRate = basePierceRate;
        }
    }

    internal static class RoleAttributeTemplates
    {
        private static readonly RoleAttributeTemplate Tank = new RoleAttributeTemplate(
            baseMaxHp: 180, maxHpVariance: 15,
            baseAttack: 18, attackVariance: 2,
            baseDefense: 16, defenseVariance: 2,
            baseSpeed: 8, speedVariance: 1,
            baseCritRate: 0.05,
            baseCritResist: 0.20,
            baseBlockRate: 0.25,
            basePierceRate: 0.05);

        private static readonly RoleAttributeTemplate DPS = new RoleAttributeTemplate(
            baseMaxHp: 110, maxHpVariance: 10,
            baseAttack: 32, attackVariance: 3,
            baseDefense: 6, defenseVariance: 1,
            baseSpeed: 12, speedVariance: 1,
            baseCritRate: 0.20,
            baseCritResist: 0.05,
            baseBlockRate: 0.05,
            basePierceRate: 0.20);

        private static readonly RoleAttributeTemplate Balanced = new RoleAttributeTemplate(
            baseMaxHp: 140, maxHpVariance: 12,
            baseAttack: 24, attackVariance: 2,
            baseDefense: 11, defenseVariance: 1,
            baseSpeed: 11, speedVariance: 1,
            baseCritRate: 0.12,
            baseCritResist: 0.12,
            baseBlockRate: 0.12,
            basePierceRate: 0.12);

        private static readonly RoleAttributeTemplate Speedster = new RoleAttributeTemplate(
            baseMaxHp: 95, maxHpVariance: 8,
            baseAttack: 22, attackVariance: 2,
            baseDefense: 6, defenseVariance: 1,
            baseSpeed: 20, speedVariance: 2,
            baseCritRate: 0.15,
            baseCritResist: 0.10,
            baseBlockRate: 0.08,
            basePierceRate: 0.25);

        public static RoleAttributeTemplate Get(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return Tank;
                case RoleType.DPS:
                    return DPS;
                case RoleType.Balanced:
                    return Balanced;
                case RoleType.Speedster:
                    return Speedster;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(roleType),
                        roleType,
                        $"Unsupported RoleType: {roleType}.");
            }
        }
    }
}
