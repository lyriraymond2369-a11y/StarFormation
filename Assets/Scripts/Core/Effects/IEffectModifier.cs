namespace StarGrid.Core.Effects
{
    /// <summary>
    /// 可组合的效果修饰器契约：
    /// 负责判断自身是否适用于当前伤害上下文，并将乘区贡献写入 DamageModifierContext。
    /// </summary>
    public interface IEffectModifier
    {
        /// <summary>效果或词条唯一标识（如 kw_dmg_up）。</summary>
        string EffectId { get; }

        /// <summary>可读显示名（用于战报 TriggerTags）。</summary>
        string DisplayName { get; }

        /// <summary>结算优先级（升序执行，默认 0）。</summary>
        int Priority { get; }

        /// <summary>是否为单次出手效果（出手前注入判定，本次出手结束后自动移除；默认 false 保持向后兼容）。</summary>
        bool IsOneShot => false;

        /// <summary>判断当前修饰器是否适用于本次伤害上下文。</summary>
        bool AppliesTo(DamageModifierContext context);

        /// <summary>向伤害修饰上下文写入乘区贡献与触发标签。</summary>
        void Apply(DamageModifierContext context);
    }

    /// <summary>
    /// 伤害效果解析器契约：
    /// 由 BattlePipeline 注入调用，集中收口所有伤害修饰乘区的组合计算与边界兜底。
    /// </summary>
    public interface IEffectResolver
    {
        /// <summary>
        /// 解析本次攻击在所有生效效果修饰器作用下的最终伤害与乘区明细。
        /// </summary>
        DamageResolutionResult ResolveDamage(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            int roundIndex = 0,
            TeamSide firstMover = TeamSide.Player);

        /// <summary>
        /// 清理指定出手方本次攻击触发的单次效果修饰器（默认空实现以保持自定义解析器桩向后兼容）。
        /// </summary>
        int ConsumeOneShotModifiers(ICharacterBase actor) => 0;
    }
}
