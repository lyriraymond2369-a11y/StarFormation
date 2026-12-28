using System;
using StarGrid.Core.Config;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// Boss【九重齿轮主脑】三阶段纯状态机判定器（零副作用，仅依赖 ICharacterBase）。
    /// </summary>
    public sealed class BossPhaseController
    {
        private const double DefaultPhase1Threshold = DefaultConfigSnapshot.DefaultPhase1MinHpRatio;
        private const double DefaultPhase2Threshold = DefaultConfigSnapshot.DefaultPhase2MinHpRatio;
        private const bool DefaultPhase2DodgeOnEvenRounds = DefaultConfigSnapshot.DefaultPhase2DodgeOnEvenRounds;
        private const int DefaultOverloadStacksPerRound = DefaultConfigSnapshot.DefaultOverloadStacksPerRound;
        private const double DefaultOverloadDamageRatioPerStack = DefaultConfigSnapshot.DefaultOverloadDamageRatioPerStack;

        private readonly ICharacterBase _boss;
        private readonly double _phase1Threshold;
        private readonly double _phase2Threshold;
        private readonly bool _phase2DodgeOnEvenRounds;
        private readonly int _overloadStacksPerRound;
        private readonly double _overloadDamageRatioPerStack;
        private readonly BossPhaseTransitionMode _transitionMode;
        private BossPhase _currentPhase;
        private int _overloadStacks;
        private int _deathReviveCount;

        /// <summary>Boss 当前所处阶段（初始为 Phase1）。</summary>
        public BossPhase CurrentPhase => _currentPhase;

        /// <summary>当前阶段切换模式。</summary>
        public BossPhaseTransitionMode TransitionMode => _transitionMode;

        /// <summary>累计已记录的【死亡复生】次数。</summary>
        public int DeathReviveCount => _deathReviveCount;

        /// <summary>Phase3【过载】当前已叠加层数。</summary>
        public int OverloadStacks => _overloadStacks;

        /// <summary>仅在 Boss 阶段发生实际变化时触发（支持从 Phase1 直接跳转至 Phase3）。</summary>
        public event Action<BossPhaseTransition> PhaseChanged;

        /// <summary>
        /// 构造 Boss 三阶段控制器（使用默认三阶段阈值与过载参数）。
        /// </summary>
        /// <param name="boss">被监控的 Boss 实体契约。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="boss"/> 为 null 时抛出。</exception>
        public BossPhaseController(ICharacterBase boss)
            : this(boss, phaseConfig: null)
        {
        }

        /// <summary>
        /// 构造 Boss 三阶段控制器，支持注入只读 <see cref="BossPhaseConfigDto"/>（传 null 时回落至默认参数）。
        /// </summary>
        /// <param name="boss">被监控的 Boss 实体契约。</param>
        /// <param name="phaseConfig">可选的只读 Boss 阶段配置。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="boss"/> 为 null 时抛出。</exception>
        public BossPhaseController(ICharacterBase boss, BossPhaseConfigDto phaseConfig)
        {
            _boss = boss ?? throw new ArgumentNullException(nameof(boss));
            _phase1Threshold = phaseConfig != null ? phaseConfig.Phase1MinHpRatio : DefaultPhase1Threshold;
            _phase2Threshold = phaseConfig != null ? phaseConfig.Phase2MinHpRatio : DefaultPhase2Threshold;
            _phase2DodgeOnEvenRounds = phaseConfig != null ? phaseConfig.Phase2DodgeOnEvenRounds : DefaultPhase2DodgeOnEvenRounds;
            _overloadStacksPerRound = phaseConfig != null ? phaseConfig.OverloadStacksPerRound : DefaultOverloadStacksPerRound;
            _overloadDamageRatioPerStack = phaseConfig != null ? phaseConfig.OverloadDamageRatioPerStack : DefaultOverloadDamageRatioPerStack;
            _transitionMode = phaseConfig != null ? phaseConfig.TransitionMode : BossPhaseTransitionMode.HpRatio;
            _currentPhase = BossPhase.Phase1;
            _overloadStacks = 0;
            _deathReviveCount = 0;
        }

        /// <summary>
        /// 按当前模式评估 Boss 阶段并在阶段变化时触发 <see cref="PhaseChanged"/>。
        /// HpRatio 模式：hpRatio &gt; 0.66 为 Phase1，&gt; 0.33 为 Phase2，&lt;= 0.33 为 Phase3。
        /// DeathReviveCount 模式：按已记录的死亡复生次数决定阶段（0 -&gt; P1，1 -&gt; P2，&gt;=2 -&gt; P3）。
        /// </summary>
        public BossPhase EvaluatePhase()
        {
            double hpRatio = ComputeHpRatio();
            BossPhase targetPhase = _transitionMode == BossPhaseTransitionMode.DeathReviveCount
                ? ResolvePhaseByDeathReviveCount(_deathReviveCount)
                : ResolvePhase(hpRatio);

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
        /// 记录 1 次 Boss【死亡复生】触发并推进至下一阶段（0 -&gt; P1，1 -&gt; P2，&gt;=2 -&gt; P3）。
        /// </summary>
        public BossPhase AdvancePhaseOnDeathRevive()
        {
            _deathReviveCount++;
            BossPhase targetPhase = ResolvePhaseByDeathReviveCount(_deathReviveCount);
            if (targetPhase != _currentPhase)
            {
                BossPhase previousPhase = _currentPhase;
                _currentPhase = targetPhase;
                int hpPercent = ComputeClampedHpPercent(ComputeHpRatio());
                PhaseChanged?.Invoke(new BossPhaseTransition(previousPhase, targetPhase, hpPercent));
            }

            return _currentPhase;
        }

        /// <summary>
        /// 判定当前回合 Boss【相位偏移】闪避是否激活。
        /// 仅在 HpRatio 模式、Phase2 且 <paramref name="roundIndex"/> &gt; 0 且为偶数回合时返回 true。
        /// </summary>
        public bool IsPhaseShiftDodgeActive(int roundIndex)
        {
            if (_transitionMode == BossPhaseTransitionMode.DeathReviveCount)
            {
                return false;
            }

            return _phase2DodgeOnEvenRounds
                && _currentPhase == BossPhase.Phase2
                && roundIndex > 0
                && roundIndex % 2 == 0;
        }

        /// <summary>
        /// 在 HpRatio 模式的 Phase3 时叠加【过载】层数（默认每回合 1 层）并返回当前层数；
        /// 非 Phase3 或 DeathReviveCount 模式下不叠层并直接返回原值。
        /// </summary>
        public int AdvanceOverloadStack()
        {
            if (_transitionMode == BossPhaseTransitionMode.DeathReviveCount)
            {
                return _overloadStacks;
            }

            if (_currentPhase == BossPhase.Phase3)
            {
                _overloadStacks += _overloadStacksPerRound;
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

            double rawDamage = target.MaxHp * _overloadDamageRatioPerStack * _overloadStacks;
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

        private static BossPhase ResolvePhaseByDeathReviveCount(int deathReviveCount)
        {
            if (deathReviveCount <= 0)
            {
                return BossPhase.Phase1;
            }

            if (deathReviveCount == 1)
            {
                return BossPhase.Phase2;
            }

            return BossPhase.Phase3;
        }

        private BossPhase ResolvePhase(double hpRatio)
        {
            if (hpRatio > _phase1Threshold)
            {
                return BossPhase.Phase1;
            }

            if (hpRatio > _phase2Threshold)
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
