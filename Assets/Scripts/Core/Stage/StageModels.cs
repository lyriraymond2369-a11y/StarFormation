namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 三关闯关状态机所处阶段。
    /// </summary>
    public enum StageState
    {
        Idle = 0,
        Stage1 = 1,
        Stage2 = 2,
        Stage3 = 3,
        Win = 4,
        GameOver = 5
    }

    /// <summary>
    /// Boss【九重齿轮主脑】三阶段标识。
    /// </summary>
    public enum BossPhase
    {
        Phase1 = 1,
        Phase2 = 2,
        Phase3 = 3
    }

    /// <summary>
    /// Boss 阶段切换模式：按血量比例阈值切换（默认兼容），或按【死亡复生】触发次数切换（T39）。
    /// </summary>
    public enum BossPhaseTransitionMode
    {
        HpRatio = 0,
        DeathReviveCount = 1
    }

    /// <summary>
    /// Boss 阶段切换事件载荷（不可变值对象）。
    /// </summary>
    public sealed class BossPhaseTransition
    {
        /// <summary>切换前的阶段。</summary>
        public BossPhase From { get; }

        /// <summary>切换后的阶段。</summary>
        public BossPhase To { get; }

        /// <summary>触发阶段切换时的 Boss 当前血量百分比（0–100）。</summary>
        public int HpPercent { get; }

        public BossPhaseTransition(BossPhase from, BossPhase to, int hpPercent)
        {
            From = from;
            To = to;
            HpPercent = hpPercent;
        }
    }
}
