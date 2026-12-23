using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Config;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 纯 C# 自动战斗调度器与伤害结算管线：
    /// 负责战前校验与站位锁定、存活速度总和先手判定、槽位升序压缩顺位交替出手、
    /// 双轨回合计数（大回合 + 阵营小回合）以及即时全灭与回合上限终局判定。
    /// </summary>
    public sealed class BattlePipeline
    {
        private readonly IGameConfig _config;
        private readonly ITargetSelector _targetSelector;
        private readonly IDamageCalculator _damageCalculator;
        private readonly int _totalSlots;

        private readonly List<ICharacterBase> _playerUnits = new List<ICharacterBase>();
        private readonly List<ICharacterBase> _enemyUnits = new List<ICharacterBase>();
        private readonly List<BattleActionRecord> _actionLog = new List<BattleActionRecord>();
        private readonly ReadOnlyCollection<BattleActionRecord> _readOnlyActionLog;

        private bool _isInitialized;
        private bool _battleEndedRaised;
        private BattleOutcome _outcome = BattleOutcome.Ongoing;
        private TeamSide _firstMover = TeamSide.Player;
        private int _currentRound;
        private int _playerTurnCount;
        private int _enemyTurnCount;

        /// <summary>当前战斗结果状态。</summary>
        public BattleOutcome Outcome => _outcome;

        /// <summary>本场战斗先手阵营（按双方开战存活单位 Speed 总和判定，平局我方先）。</summary>
        public TeamSide FirstMover => _firstMover;

        /// <summary>当前已推进的大回合数。</summary>
        public int CurrentRound => _currentRound;

        /// <summary>我方累计实际出手次数（小回合数）。</summary>
        public int PlayerTurnCount => _playerTurnCount;

        /// <summary>敌方累计实际出手次数（小回合数）。</summary>
        public int EnemyTurnCount => _enemyTurnCount;

        /// <summary>本场战斗的只读出手日志视图。</summary>
        public IReadOnlyList<BattleActionRecord> ActionLog => _readOnlyActionLog;

        /// <summary>每次单位完成攻击结算并记录战报后触发。</summary>
        public event Action<BattleActionRecord> ActionExecuted;

        /// <summary>战斗进入非 Ongoing 终局状态时触发（每场战斗最多触发一次）。</summary>
        public event Action<BattleOutcome> BattleEnded;

        /// <summary>
        /// 构造战斗管线实例，支持依赖注入自定义配置、索敌器与伤害计算器。
        /// </summary>
        public BattlePipeline(
            IGameConfig config = null,
            ITargetSelector targetSelector = null,
            IDamageCalculator damageCalculator = null)
        {
            _config = config ?? GameConfig.Default;

            if (_config.Rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), _config.Rows, "Config Rows must be greater than 0.");
            }

            if (_config.Cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), _config.Cols, "Config Cols must be greater than 0.");
            }

            long totalSlots = (long)_config.Rows * _config.Cols;
            if (totalSlots > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(config), totalSlots, "Total grid slots exceeds Int32.MaxValue.");
            }

            _totalSlots = (int)totalSlots;
            _targetSelector = targetSelector ?? new RowPriorityTargetSelector(_config);
            _damageCalculator = damageCalculator ?? new DefaultDamageCalculator();
            _readOnlyActionLog = new ReadOnlyCollection<BattleActionRecord>(_actionLog);
        }

        /// <summary>
        /// 初始化一场战斗：校验双方参战单位合法性、锁定所有单位站位、重置计数与日志、
        /// 判定先手阵营并处理开战即全灭边界。
        /// </summary>
        public void Initialize(IReadOnlyList<ICharacterBase> playerUnits, IReadOnlyList<ICharacterBase> enemyUnits)
        {
            if (playerUnits == null)
            {
                throw new ArgumentNullException(nameof(playerUnits));
            }

            if (enemyUnits == null)
            {
                throw new ArgumentNullException(nameof(enemyUnits));
            }

            var globalInstanceIds = new HashSet<string>(StringComparer.Ordinal);
            var validatedPlayers = ValidateTeamUnits(playerUnits, TeamSide.Player, nameof(playerUnits), globalInstanceIds);
            var validatedEnemies = ValidateTeamUnits(enemyUnits, TeamSide.Enemy, nameof(enemyUnits), globalInstanceIds);

            for (int i = 0; i < validatedPlayers.Count; i++)
            {
                validatedPlayers[i].LockSlot();
            }

            for (int i = 0; i < validatedEnemies.Count; i++)
            {
                validatedEnemies[i].LockSlot();
            }

            _playerUnits.Clear();
            _playerUnits.AddRange(validatedPlayers);
            _enemyUnits.Clear();
            _enemyUnits.AddRange(validatedEnemies);
            _actionLog.Clear();

            _currentRound = 0;
            _playerTurnCount = 0;
            _enemyTurnCount = 0;
            _battleEndedRaised = false;
            _isInitialized = true;

            long playerSpeedSum = SumAliveSpeed(_playerUnits);
            long enemySpeedSum = SumAliveSpeed(_enemyUnits);
            _firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;

            if (!HasAliveUnit(_playerUnits))
            {
                _outcome = BattleOutcome.EnemyWin;
                RaiseBattleEndedIfNeeded();
            }
            else if (!HasAliveUnit(_enemyUnits))
            {
                _outcome = BattleOutcome.PlayerWin;
                RaiseBattleEndedIfNeeded();
            }
            else
            {
                _outcome = BattleOutcome.Ongoing;
            }
        }

        /// <summary>
        /// 执行 1 个大回合；若战斗已结束则返回 false。
        /// </summary>
        public bool StepRound()
        {
            EnsureInitialized();

            if (_outcome != BattleOutcome.Ongoing)
            {
                return false;
            }

            _currentRound++;

            List<ICharacterBase> playerQueue = BuildSortedAliveQueue(_playerUnits);
            List<ICharacterBase> enemyQueue = BuildSortedAliveQueue(_enemyUnits);

            List<ICharacterBase> firstQueue = _firstMover == TeamSide.Player ? playerQueue : enemyQueue;
            List<ICharacterBase> secondQueue = _firstMover == TeamSide.Player ? enemyQueue : playerQueue;

            int turnSequenceInRound = 0;
            int maxPairs = Math.Max(firstQueue.Count, secondQueue.Count);

            for (int i = 0; i < maxPairs; i++)
            {
                if (i < firstQueue.Count)
                {
                    ExecuteActorTurn(firstQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }

                if (i < secondQueue.Count)
                {
                    ExecuteActorTurn(secondQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }
            }

            EvaluateWipeoutOutcome();
            if (_outcome == BattleOutcome.Ongoing && _config.MaxRounds > 0 && _currentRound >= _config.MaxRounds)
            {
                _outcome = BattleOutcome.MaxRoundsReached;
                RaiseBattleEndedIfNeeded();
            }

            return true;
        }

        /// <summary>
        /// 循环推进大回合直至战斗进入终局状态，并返回不可变战斗结果快照。
        /// </summary>
        public BattleResult RunToEnd()
        {
            EnsureInitialized();

            while (_outcome == BattleOutcome.Ongoing)
            {
                if (!StepRound())
                {
                    break;
                }
            }

            return new BattleResult(
                _outcome,
                _firstMover,
                _currentRound,
                _playerTurnCount,
                _enemyTurnCount,
                _actionLog);
        }

        private void EnsureInitialized()
        {
            if (!_isInitialized)
            {
                throw new InvalidOperationException("BattlePipeline must be initialized before stepping or running a battle.");
            }
        }

        private List<ICharacterBase> ValidateTeamUnits(
            IReadOnlyList<ICharacterBase> units,
            TeamSide expectedTeam,
            string paramName,
            HashSet<string> globalInstanceIds)
        {
            var result = new List<ICharacterBase>(units.Count);
            var teamSlots = new HashSet<int>();

            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (unit == null)
                {
                    continue;
                }

                if (unit.TeamSide != expectedTeam)
                {
                    throw new ArgumentException(
                        $"Unit '{unit.InstanceId}' has TeamSide '{unit.TeamSide}', expected '{expectedTeam}'.",
                        paramName);
                }

                if (unit.SlotIndex < 1 || unit.SlotIndex > _totalSlots)
                {
                    throw new ArgumentException(
                        $"Unit '{unit.InstanceId}' has out-of-range SlotIndex {unit.SlotIndex}. Valid range is [1, {_totalSlots}].",
                        paramName);
                }

                if (!teamSlots.Add(unit.SlotIndex))
                {
                    throw new ArgumentException(
                        $"Duplicate SlotIndex {unit.SlotIndex} detected in team '{expectedTeam}'.",
                        paramName);
                }

                if (string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    throw new ArgumentException("Unit InstanceId cannot be null or whitespace.", paramName);
                }

                if (!globalInstanceIds.Add(unit.InstanceId))
                {
                    throw new ArgumentException(
                        $"Duplicate InstanceId '{unit.InstanceId}' detected across battle units.",
                        paramName);
                }

                result.Add(unit);
            }

            return result;
        }

        private void ExecuteActorTurn(ICharacterBase actor, ref int turnSequenceInRound)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            IReadOnlyList<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player
                ? _enemyUnits
                : _playerUnits;

            if (!_targetSelector.TrySelectTarget(actor, opponents, out ICharacterBase target) || target == null)
            {
                return;
            }

            actor.OnTurnStart();

            if (actor.TeamSide == TeamSide.Player)
            {
                _playerTurnCount++;
            }
            else
            {
                _enemyTurnCount++;
            }

            turnSequenceInRound++;

            int rawDamage = _damageCalculator.CalculateDamage(actor, target);
            int actualDamage = target.TakeDamage(rawDamage);
            int targetRemainingHp = target.CurrentHp;
            bool targetDefeated = !target.IsAlive;

            var record = new BattleActionRecord(
                _currentRound,
                turnSequenceInRound,
                actor.TeamSide,
                actor.InstanceId,
                actor.SlotIndex,
                target.InstanceId,
                target.SlotIndex,
                rawDamage,
                actualDamage,
                targetRemainingHp,
                targetDefeated);

            _actionLog.Add(record);
            ActionExecuted?.Invoke(record);

            actor.OnTurnEnd();

            EvaluateWipeoutOutcome();
        }

        private void EvaluateWipeoutOutcome()
        {
            if (_outcome != BattleOutcome.Ongoing)
            {
                return;
            }

            if (!HasAliveUnit(_playerUnits))
            {
                _outcome = BattleOutcome.EnemyWin;
                RaiseBattleEndedIfNeeded();
            }
            else if (!HasAliveUnit(_enemyUnits))
            {
                _outcome = BattleOutcome.PlayerWin;
                RaiseBattleEndedIfNeeded();
            }
        }

        private void RaiseBattleEndedIfNeeded()
        {
            if (_battleEndedRaised || _outcome == BattleOutcome.Ongoing)
            {
                return;
            }

            _battleEndedRaised = true;
            BattleEnded?.Invoke(_outcome);
        }

        private static List<ICharacterBase> BuildSortedAliveQueue(List<ICharacterBase> units)
        {
            var alive = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit))
                {
                    alive.Add(unit);
                }
            }

            alive.Sort(CompareBySlotIndexAscending);
            return alive;
        }

        private static int CompareBySlotIndexAscending(ICharacterBase a, ICharacterBase b)
        {
            return a.SlotIndex.CompareTo(b.SlotIndex);
        }

        private static long SumAliveSpeed(List<ICharacterBase> units)
        {
            long sum = 0;
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit))
                {
                    sum += unit.Speed;
                }
            }

            return sum;
        }

        private static bool HasAliveUnit(List<ICharacterBase> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                if (IsUnitAlive(units[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsUnitAlive(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }
    }
}
