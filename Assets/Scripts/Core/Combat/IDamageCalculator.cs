using System;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 伤害计算器对外契约，负责根据攻防双方属性计算本次攻击的理论原始伤害。
    /// </summary>
    public interface IDamageCalculator
    {
        /// <summary>
        /// 计算攻击者对防御者的原始伤害值。
        /// </summary>
        int CalculateDamage(ICharacterBase attacker, ICharacterBase defender);
    }

    /// <summary>
    /// 默认线性减伤伤害计算器：原始伤害 = Max(1, attacker.Attack - defender.Defense)，
    /// 保底 1 点伤害以防止攻防持平导致无限战斗死锁。
    /// </summary>
    public sealed class DefaultDamageCalculator : IDamageCalculator
    {
        /// <inheritdoc />
        public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
        {
            if (attacker == null)
            {
                throw new ArgumentNullException(nameof(attacker));
            }

            if (defender == null)
            {
                throw new ArgumentNullException(nameof(defender));
            }

            return Math.Max(1, attacker.Attack - defender.Defense);
        }
    }
}
