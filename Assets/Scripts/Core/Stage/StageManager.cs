using System;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 3 关闯关流程薄状态机，编排 Idle → Stage1 → Stage2 → Stage3 → Win / GameOver 流转。
    /// </summary>
    public sealed class StageManager
    {
        private const int MaxSupportedStages = 3;

        private readonly IGameConfig _config;
        private StageState _currentState;
        private int _currentStageIndex;

        /// <summary>当前关卡流程状态。</summary>
        public StageState CurrentState => _currentState;

        /// <summary>当前关卡编号（0 表示 Idle，1..TotalStages 表示关卡号，终局保留最后关号）。</summary>
        public int CurrentStageIndex => _currentStageIndex;

        /// <summary>状态流转事件：(previousState, currentState)。</summary>
        public event Action<StageState, StageState> StateChanged;

        /// <summary>
        /// 构造关卡流程状态机，未传入配置时默认使用 <see cref="GameConfig.Default"/>。
        /// </summary>
        public StageManager(IGameConfig config = null)
        {
            _config = config ?? GameConfig.Default;
            _currentState = StageState.Idle;
            _currentStageIndex = 0;
        }

        /// <summary>
        /// 开启新一轮闯关，仅允许在 Idle / Win / GameOver 状态下调用并切入 Stage1。
        /// </summary>
        /// <exception cref="InvalidOperationException">当当前处于关卡进行中，或配置的总关卡数非法时抛出。</exception>
        public void StartRun()
        {
            if (_currentState != StageState.Idle
                && _currentState != StageState.Win
                && _currentState != StageState.GameOver)
            {
                throw new InvalidOperationException(
                    $"Cannot start a new run while in state '{_currentState}'.");
            }

            if (_config.TotalStages < 1 || _config.TotalStages > MaxSupportedStages)
            {
                throw new InvalidOperationException(
                    $"TotalStages must be in range [1, {MaxSupportedStages}], but was {_config.TotalStages}.");
            }

            _currentStageIndex = 1;
            TransitionTo(StageState.Stage1);
        }

        /// <summary>
        /// 根据当前关卡的战斗结果推进关卡状态机。
        /// </summary>
        /// <param name="outcome">本场战斗的终局结果。</param>
        /// <returns>推进后的最新 <see cref="StageState"/>。</returns>
        /// <exception cref="InvalidOperationException">当当前不在关卡态，或战斗结果仍为 Ongoing 时抛出。</exception>
        /// <exception cref="ArgumentOutOfRangeException">当传入未定义的 <see cref="BattleOutcome"/> 枚举值时抛出。</exception>
        public StageState AdvanceAfterBattle(BattleOutcome outcome)
        {
            if (!IsInStageState(_currentState))
            {
                throw new InvalidOperationException(
                    $"Cannot advance battle outcome while in non-stage state '{_currentState}'.");
            }

            switch (outcome)
            {
                case BattleOutcome.EnemyWin:
                case BattleOutcome.MaxRoundsReached:
                    TransitionTo(StageState.GameOver);
                    return _currentState;

                case BattleOutcome.PlayerWin:
                    if (_currentStageIndex < _config.TotalStages)
                    {
                        _currentStageIndex++;
                        TransitionTo(ResolveStageState(_currentStageIndex));
                    }
                    else
                    {
                        TransitionTo(StageState.Win);
                    }

                    return _currentState;

                case BattleOutcome.Ongoing:
                    throw new InvalidOperationException(
                        "Cannot advance stage while BattleOutcome is Ongoing.");

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(outcome),
                        outcome,
                        "Unsupported BattleOutcome value.");
            }
        }

        private void TransitionTo(StageState nextState)
        {
            StageState previousState = _currentState;
            _currentState = nextState;
            StateChanged?.Invoke(previousState, nextState);
        }

        private static bool IsInStageState(StageState state)
        {
            return state == StageState.Stage1
                || state == StageState.Stage2
                || state == StageState.Stage3;
        }

        private static StageState ResolveStageState(int stageIndex)
        {
            switch (stageIndex)
            {
                case 1:
                    return StageState.Stage1;
                case 2:
                    return StageState.Stage2;
                case 3:
                    return StageState.Stage3;
                default:
                    throw new InvalidOperationException(
                        $"Stage index {stageIndex} is outside the supported range [1, {MaxSupportedStages}].");
            }
        }
    }
}
