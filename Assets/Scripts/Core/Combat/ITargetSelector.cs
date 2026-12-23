using System.Collections.Generic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 战斗目标选择器对外契约，基于攻击者与候选池选择首个合法攻击目标。
    /// </summary>
    public interface ITargetSelector
    {
        /// <summary>
        /// 为指定攻击者选择单个存活的敌方目标；无合法目标时返回 null。
        /// </summary>
        ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates);

        /// <summary>
        /// 尝试为指定攻击者选择单个存活的敌方目标；找到返回 true，否则 target 为 null 并返回 false。
        /// </summary>
        bool TrySelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates, out ICharacterBase target);
    }
}
