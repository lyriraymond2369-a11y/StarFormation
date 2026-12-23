using System;

namespace StarGrid.Core.Config
{
    /// <summary>
    /// 全局可配置规则的纯 C# 不可变实现，承载棋盘尺寸、出战人数上限、关卡数与回合上限等参数。
    /// 零 UnityEngine 依赖，内部字段严格私有化。
    /// </summary>
    public class GameConfig : IGameConfig
    {
        public const int DefaultRows = 3;
        public const int DefaultCols = 3;
        public const int DefaultMaxDeployedUnits = 5;
        public const int DefaultTotalStages = 3;
        public const int DefaultMaxRounds = 0;

        /// <summary>默认 3×3 棋盘、最多部署 5 个单位、3 关、无回合上限的全局配置实例。</summary>
        public static GameConfig Default { get; } = new GameConfig();

        private readonly int _rows;
        private readonly int _cols;
        private readonly int _maxDeployedUnits;
        private readonly int _totalStages;
        private readonly int _maxRounds;

        /// <summary>棋盘行数（默认 3）。</summary>
        public int Rows => _rows;

        /// <summary>棋盘列数（默认 3）。</summary>
        public int Cols => _cols;

        /// <summary>单场战斗最大允许部署单位数（默认 5）。</summary>
        public int MaxDeployedUnits => _maxDeployedUnits;

        /// <summary>总关卡数（默认 3）。</summary>
        public int TotalStages => _totalStages;

        /// <summary>单场战斗最大回合数（&lt;= 0 表示无回合上限，默认 0）。</summary>
        public int MaxRounds => _maxRounds;

        /// <summary>
        /// 构造全局配置并执行参数合法性校验。
        /// </summary>
        public GameConfig(
            int rows = DefaultRows,
            int cols = DefaultCols,
            int maxDeployedUnits = DefaultMaxDeployedUnits,
            int totalStages = DefaultTotalStages,
            int maxRounds = DefaultMaxRounds)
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

            if (totalStages <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(totalStages), totalStages, "TotalStages must be greater than 0.");
            }

            _rows = rows;
            _cols = cols;
            _maxDeployedUnits = maxDeployedUnits;
            _totalStages = totalStages;
            _maxRounds = maxRounds;
        }
    }
}
