using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 永久 Buff 效果类型枚举。
    /// </summary>
    public enum BuffEffectType
    {
        GlobalSpeedPercent = 0,
        GlobalAttackFlat = 1,
        GlobalDefenseFlat = 2,
        GlobalMaxHpPercent = 3,
        AdjacentDefenseFlat = 4
    }

    /// <summary>
    /// 只读 Buff 定义快照。
    /// </summary>
    public sealed class BuffDefinition
    {
        public string BuffId { get; }
        public string DisplayName { get; }
        public BuffEffectType EffectType { get; }
        public double Value { get; }
        public string Description { get; }

        public BuffDefinition(
            string buffId,
            string displayName,
            BuffEffectType effectType,
            double value,
            string description = "")
        {
            if (buffId == null)
            {
                throw new ArgumentNullException(nameof(buffId));
            }

            if (string.IsNullOrWhiteSpace(buffId))
            {
                throw new ArgumentException("BuffId cannot be empty or whitespace.", nameof(buffId));
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Buff value must be a finite number.");
            }

            BuffId = buffId;
            DisplayName = displayName ?? string.Empty;
            EffectType = effectType;
            Value = value;
            Description = description ?? string.Empty;
        }
    }

    /// <summary>
    /// 纯函数计算出的单位属性叠加加成（只读结构体）。
    /// </summary>
    public readonly struct StatBonus
    {
        public int AttackFlat { get; }
        public int DefenseFlat { get; }
        public double SpeedPercent { get; }
        public double MaxHpPercent { get; }

        public StatBonus(int attackFlat, int defenseFlat, double speedPercent, double maxHpPercent)
        {
            AttackFlat = attackFlat;
            DefenseFlat = defenseFlat;
            SpeedPercent = speedPercent;
            MaxHpPercent = maxHpPercent;
        }
    }

    /// <summary>
    /// 战后 3 选 1 永久 Buff 叠加系统（无撤销/删除 API）。
    /// </summary>
    public sealed class BuffSystem
    {
        private readonly List<BuffDefinition> _pool;
        private readonly List<BuffDefinition> _activeBuffs;
        private readonly List<BuffDefinition> _currentChoices;
        private readonly IRandomSource _random;

        public IReadOnlyList<BuffDefinition> ActiveBuffs => Array.AsReadOnly(_activeBuffs.ToArray());
        public IReadOnlyList<BuffDefinition> CurrentChoices => Array.AsReadOnly(_currentChoices.ToArray());

        public BuffSystem(IReadOnlyList<BuffDefinition> pool, IRandomSource random = null)
        {
            if (pool == null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            _pool = new List<BuffDefinition>(pool.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                if (buff == null)
                {
                    throw new ArgumentException("Pool cannot contain null BuffDefinition.", nameof(pool));
                }

                if (!seenIds.Add(buff.BuffId))
                {
                    throw new ArgumentException(
                        $"Duplicate BuffId '{buff.BuffId}' detected in buff pool.",
                        nameof(pool));
                }

                _pool.Add(buff);
            }

            _random = random ?? new DefaultRandomSource();
            _activeBuffs = new List<BuffDefinition>();
            _currentChoices = new List<BuffDefinition>();
        }

        /// <summary>
        /// 从池中无放回随机抽取 min(count, pool.Count) 个不重复候选并缓存在 CurrentChoices。
        /// </summary>
        public IReadOnlyList<BuffDefinition> RollChoices(int count = 3)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Choice count cannot be negative.");
            }

            _currentChoices.Clear();

            int targetCount = Math.Min(count, _pool.Count);
            if (targetCount == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            var available = new List<BuffDefinition>(_pool);
            for (int i = 0; i < targetCount; i++)
            {
                int swapIndex = _random.NextInclusive(i, available.Count - 1);
                BuffDefinition chosen = available[swapIndex];
                available[swapIndex] = available[i];
                available[i] = chosen;
                _currentChoices.Add(chosen);
            }

            return Array.AsReadOnly(_currentChoices.ToArray());
        }

        /// <summary>
        /// 仅当 buffId 存在于 CurrentChoices 时，永久追加到 ActiveBuffs 并清空 CurrentChoices 返回 true。
        /// </summary>
        public bool ApplyChoice(string buffId)
        {
            if (string.IsNullOrWhiteSpace(buffId) || _currentChoices.Count == 0)
            {
                return false;
            }

            BuffDefinition matched = null;
            for (int i = 0; i < _currentChoices.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_currentChoices[i].BuffId, buffId))
                {
                    matched = _currentChoices[i];
                    break;
                }
            }

            if (matched == null)
            {
                return false;
            }

            _activeBuffs.Add(matched);
            _currentChoices.Clear();
            return true;
        }

        /// <summary>
        /// 计算指定槽位单位当前享有的所有永久 Buff 叠加加成。
        /// AdjacentDefenseFlat 按 GridCoord 曼哈顿距离 == 1 统计相邻友军（斜角不计入）。
        /// </summary>
        public StatBonus ComputeUnitBonus(
            int slotIndex,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int cols = 3)
        {
            if (cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cols), "Cols must be positive.");
            }

            if (_activeBuffs.Count == 0)
            {
                return default;
            }

            int adjacentAllyCount = CountAdjacentAllies(slotIndex, deployedSnapshot, cols);

            int attackFlat = 0;
            int defenseFlat = 0;
            double speedPercent = 0.0;
            double maxHpPercent = 0.0;

            for (int i = 0; i < _activeBuffs.Count; i++)
            {
                BuffDefinition buff = _activeBuffs[i];
                switch (buff.EffectType)
                {
                    case BuffEffectType.GlobalSpeedPercent:
                        speedPercent += buff.Value;
                        break;
                    case BuffEffectType.GlobalAttackFlat:
                        attackFlat += (int)Math.Round(buff.Value, MidpointRounding.AwayFromZero);
                        break;
                    case BuffEffectType.GlobalDefenseFlat:
                        defenseFlat += (int)Math.Round(buff.Value, MidpointRounding.AwayFromZero);
                        break;
                    case BuffEffectType.GlobalMaxHpPercent:
                        maxHpPercent += buff.Value;
                        break;
                    case BuffEffectType.AdjacentDefenseFlat:
                        if (adjacentAllyCount > 0)
                        {
                            defenseFlat += (int)Math.Round(
                                buff.Value * adjacentAllyCount,
                                MidpointRounding.AwayFromZero);
                        }
                        break;
                }
            }

            return new StatBonus(attackFlat, defenseFlat, speedPercent, maxHpPercent);
        }

        private static int CountAdjacentAllies(
            int slotIndex,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            int cols)
        {
            if (slotIndex < 1 || deployedSnapshot == null || deployedSnapshot.Count == 0)
            {
                return 0;
            }

            var selfCoord = new GridCoord(slotIndex, cols);
            int adjacentCount = 0;

            foreach (KeyValuePair<int, string> entry in deployedSnapshot)
            {
                if (entry.Key < 1 || string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                var otherCoord = new GridCoord(entry.Key, cols);
                int manhattan = Math.Abs(selfCoord.Row - otherCoord.Row)
                    + Math.Abs(selfCoord.Col - otherCoord.Col);
                if (manhattan == 1)
                {
                    adjacentCount++;
                }
            }

            return adjacentCount;
        }

        private sealed class DefaultRandomSource : IRandomSource
        {
            private readonly Random _random = new Random();

            public int NextInclusive(int min, int max)
            {
                if (min > max)
                {
                    throw new ArgumentOutOfRangeException(nameof(min), "min cannot be greater than max.");
                }

                if (min == max)
                {
                    return min;
                }

                return _random.Next(min, max + 1);
            }
        }
    }
}
