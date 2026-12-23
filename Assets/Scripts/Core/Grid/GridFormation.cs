using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Config;

namespace StarGrid.Core.Grid
{
    /// <summary>
    /// 九宫格（及任意 Rows×Cols 动态尺寸）自由布阵的纯 C# 运行时容器。
    /// 支持空位校验、防重复部署、出战人数上限控制、战斗期幂等锁定及只读快照导出；零 UnityEngine 依赖。
    /// </summary>
    public class GridFormation : IGridFormation
    {
        private readonly int _rows;
        private readonly int _cols;
        private readonly int _totalSlots;
        private readonly int _maxDeployedUnits;
        private readonly Dictionary<int, string> _slotToUnit;
        private readonly HashSet<string> _deployedUnitIds;
        private bool _isLocked;

        /// <summary>棋盘行数。</summary>
        public int Rows => _rows;

        /// <summary>棋盘列数。</summary>
        public int Cols => _cols;

        /// <summary>最大允许部署单位数。</summary>
        public int MaxDeployedUnits => _maxDeployedUnits;

        /// <summary>当前阵型是否已锁定（锁定后禁止所有部署与移除操作）。</summary>
        public bool IsLocked => _isLocked;

        /// <summary>
        /// 基于 <see cref="IGameConfig"/> 构造布阵容器。
        /// </summary>
        public GridFormation(IGameConfig config)
            : this(
                config != null ? config.Rows : throw new ArgumentNullException(nameof(config)),
                config.Cols,
                config.MaxDeployedUnits)
        {
        }

        /// <summary>
        /// 直接指定棋盘尺寸与最大部署上限构造布阵容器。
        /// </summary>
        public GridFormation(int rows, int cols, int maxDeployedUnits)
        {
            if (rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), rows, "Rows must be greater than 0.");
            }

            if (cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cols), cols, "Cols must be greater than 0.");
            }

            long totalSlots = (long)rows * cols;
            if (totalSlots > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(cols), cols, "Total grid slots (rows * cols) exceeds Int32.MaxValue.");
            }

            if (maxDeployedUnits <= 0 || maxDeployedUnits > totalSlots)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeployedUnits),
                    maxDeployedUnits,
                    $"MaxDeployedUnits must be in range [1, {totalSlots}].");
            }

            _rows = rows;
            _cols = cols;
            _totalSlots = (int)totalSlots;
            _maxDeployedUnits = maxDeployedUnits;
            _slotToUnit = new Dictionary<int, string>(maxDeployedUnits);
            _deployedUnitIds = new HashSet<string>(StringComparer.Ordinal);
            _isLocked = false;
        }

        /// <inheritdoc />
        public bool CanDeploy(string unitInstanceId, int slotIndex)
        {
            if (_isLocked)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return false;
            }

            if (!IsValidSlotIndex(slotIndex))
            {
                return false;
            }

            if (_slotToUnit.ContainsKey(slotIndex))
            {
                return false;
            }

            if (_deployedUnitIds.Contains(unitInstanceId))
            {
                return false;
            }

            if (_slotToUnit.Count >= _maxDeployedUnits)
            {
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        public bool TryDeploy(string unitInstanceId, int slotIndex)
        {
            if (!CanDeploy(unitInstanceId, slotIndex))
            {
                return false;
            }

            _slotToUnit.Add(slotIndex, unitInstanceId);
            _deployedUnitIds.Add(unitInstanceId);
            return true;
        }

        /// <inheritdoc />
        public bool TryRemove(int slotIndex)
        {
            if (_isLocked || !IsValidSlotIndex(slotIndex))
            {
                return false;
            }

            if (!_slotToUnit.TryGetValue(slotIndex, out string unitInstanceId))
            {
                return false;
            }

            _slotToUnit.Remove(slotIndex);
            _deployedUnitIds.Remove(unitInstanceId);
            return true;
        }

        /// <inheritdoc />
        public void LockFormation()
        {
            _isLocked = true;
        }

        /// <summary>
        /// 幂等解锁阵型，用于关间重新布阵或替换上阵单位。
        /// </summary>
        public void UnlockFormation()
        {
            _isLocked = false;
        }

        /// <inheritdoc />
        public bool TryGetUnitAt(int slotIndex, out string unitInstanceId)
        {
            if (!IsValidSlotIndex(slotIndex))
            {
                unitInstanceId = null;
                return false;
            }

            if (_slotToUnit.TryGetValue(slotIndex, out unitInstanceId))
            {
                return true;
            }

            unitInstanceId = null;
            return false;
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<int, string> GetDeployedSnapshot()
        {
            return new ReadOnlyDictionary<int, string>(new Dictionary<int, string>(_slotToUnit));
        }

        private bool IsValidSlotIndex(int slotIndex)
        {
            return slotIndex >= 1 && slotIndex <= _totalSlots;
        }
    }
}
