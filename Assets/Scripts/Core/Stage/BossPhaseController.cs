using System;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// Boss【九重齿轮主脑】三阶段纯状态机判定器（零副作用，仅依赖 ICharacterBase）。
    /// </summary>
    public sealed class BossPhaseController
    {
        private const double Phase1Threshold = 0.66;
        private const double Phase2Threshold = 0.33;
        private const double OverloadDamageRatioPerStack = 0.05;

        private readonly ICharacterBase _boss;
        private BossPhase _currentPhase;
        private int _overloadStacks;

        /// <summary>Boss 当前所处阶段（初始为 Phase1）。</summary>
        public BossPhase CurrentPhase => _currentPhase;

        /// <summary>Phase3【过载】当前已叠加层数。</summary>
        public int OverloadStacks => _overloadStacks;

        /// <summary>仅在 Boss 阶段发生实际变化时触发（支持从 Phase1 直接跳转至 Phase3）。</summary>
        public event Action<BossPhaseTransition> PhaseChanged;

        /// <summary>
        /// 构造 Boss 三阶段控制器。
        /// </summary>
        /// <param name="boss">被监控的 Boss 实体契约。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="boss"/> 为 null 时抛出。</exception>
        public BossPhaseController(ICharacterBase boss)
        {
            _boss = boss ?? throw new ArgumentNullException(nameof(boss));
            _currentPhase = BossPhase.Phase1;
            _overloadStacks = 0;
        }

        /// <summary>
        /// 依据 Boss 当前血量比例评估阶段并在阶段变化时触发 <see cref="PhaseChanged"/>。
        /// 规则：hpRatio &gt; 0.66 为 Phase1，&gt; 0.33 为 Phase2，&lt;= 0.33 为 Phase3。
        /// </summary>
        public BossPhase EvaluatePhase()
        {
            double hpRatio = ComputeHpRatio();
            BossPhase targetPhase = ResolvePhase(hpRatio);

            if (targetPhase != _currentPhase)
            {
                BossPhase previousPhase = _currentPhase;
                _currentPhase = targetPhase;

                int hpPercent = ComputeClampedHpPercent(hpRatio);
                PhaseChanged?.Invoke(new BossPhaseTransition(previousPhase, targetPhase, hpPercent));
            }

            return _currentPhase;
        }

        /// <summary>
        /// 判定当前回合 Boss【相位偏移】闪避是否激活。
        /// 仅在 Phase2 且 <paramref name="roundIndex"/> &gt; 0 且为偶数回合时返回 true。
        /// </summary>
        public bool IsPhaseShiftDodgeActive(int roundIndex)
        {
            return _currentPhase == BossPhase.Phase2
                && roundIndex > 0
                && roundIndex % 2 == 0;
        }

        /// <summary>
        /// 在 Phase3 时叠加 1 层【过载】并返回当前层数；非 Phase3 时不叠层并直接返回原值。
        /// </summary>
        public int AdvanceOverloadStack()
        {
            if (_currentPhase == BossPhase.Phase3)
            {
                _overloadStacks++;
            }

            return _overloadStacks;
        }

        /// <summary>
        /// 按当前【过载】层数纯查询计算对 <paramref name="target"/> 的跳伤数值（绝不修改层数与目标 HP）。
        /// </summary>
        /// <param name="target">承受过载伤害的目标单位。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="target"/> 为 null 时抛出。</exception>
        public int ComputeOverloadTickDamage(ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (_currentPhase != BossPhase.Phase3 || target.MaxHp <= 0 || _overloadStacks <= 0)
            {
                return 0;
            }

            double rawDamage = target.MaxHp * OverloadDamageRatioPerStack * _overloadStacks;
            if (rawDamage >= int.MaxValue)
            {
                return int.MaxValue;
            }

            return Math.Max(0, (int)rawDamage);
        }

        /// <summary>
        /// 兼容封装：在 Phase3 时叠加 1 层【过载】并计算本次对 <paramref name="target"/> 的跳伤数值（不修改目标 HP）。
        /// 非 Phase3 时直接返回 0 且不叠层。
        /// </summary>
        /// <param name="target">承受过载伤害的目标单位。</param>
        /// <exception cref="ArgumentNullException">当处于 Phase3 且 <paramref name="target"/> 为 null 时抛出。</exception>
        public int AdvanceOverloadAndComputeTickDamage(ICharacterBase target)
        {
            if (_currentPhase != BossPhase.Phase3)
            {
                return 0;
            }

            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            AdvanceOverloadStack();
            return ComputeOverloadTickDamage(target);
        }

        private double ComputeHpRatio()
        {
            if (_boss.MaxHp <= 0 || _boss.CurrentHp <= 0)
            {
                return 0.0;
            }

            return (double)_boss.CurrentHp / _boss.MaxHp;
        }

        private static BossPhase ResolvePhase(double hpRatio)
        {
            if (hpRatio > Phase1Threshold)
            {
                return BossPhase.Phase1;
            }

            if (hpRatio > Phase2Threshold)
            {
                return BossPhase.Phase2;
            }

            return BossPhase.Phase3;
        }

        private static int ComputeClampedHpPercent(double hpRatio)
        {
            double clampedRatio = Math.Max(0.0, Math.Min(1.0, hpRatio));
            return (int)Math.Round(clampedRatio * 100.0, MidpointRounding.AwayFromZero);
        }
    }
}
