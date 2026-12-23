using System;
using System.Collections.Generic;
using StarGrid.Core;

namespace StarGrid.UI
{
    /// <summary>
    /// 棋盘 UI 二维坐标（从上到下、从左到右，0 基）。
    /// </summary>
    public readonly struct UiGridPosition : IEquatable<UiGridPosition>
    {
        public int Row { get; }
        public int Col { get; }
        public int LinearIndex => Row * GridSlotMapping.GridSize + Col;

        public UiGridPosition(int row, int col)
        {
            Row = row;
            Col = col;
        }

        public bool Equals(UiGridPosition other)
        {
            return Row == other.Row && Col == other.Col;
        }

        public override bool Equals(object obj)
        {
            return obj is UiGridPosition other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (Row * 397) ^ Col;
            }
        }

        public static bool operator ==(UiGridPosition left, UiGridPosition right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(UiGridPosition left, UiGridPosition right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return $"({Row}, {Col})";
        }
    }

    /// <summary>
    /// 纯静态九宫格视觉镜像映射表：
    /// 将核心层统一的 SlotIndex（1..9）与左右双棋盘的 UI 行/列索引互相转换。
    /// - 我方（左侧，前排 1/2/3 朝右面向中线）：第 1 行 7-4-1，第 2 行 8-5-2，第 3 行 9-6-3。
    /// - 敌方（右侧，前排 1/2/3 朝左面向中线）：第 1 行 1-4-7，第 2 行 2-5-8，第 3 行 3-6-9。
    /// </summary>
    public static class GridSlotMapping
    {
        public const int GridSize = 3;
        public const int SlotCount = 9;
        public const int MinSlotIndex = 1;
        public const int MaxSlotIndex = 9;

        private static readonly int[] PlayerRowMajorSlots = { 7, 4, 1, 8, 5, 2, 9, 6, 3 };
        private static readonly int[] EnemyRowMajorSlots = { 1, 4, 7, 2, 5, 8, 3, 6, 9 };

        private static readonly IReadOnlyList<int> PlayerRowMajorReadOnly = Array.AsReadOnly(PlayerRowMajorSlots);
        private static readonly IReadOnlyList<int> EnemyRowMajorReadOnly = Array.AsReadOnly(EnemyRowMajorSlots);

        /// <summary>
        /// 返回指定阵营按 UI 从左到右、从上到下（GridLayoutGroup 默认顺序）排列的 9 个逻辑槽位编号。
        /// </summary>
        public static IReadOnlyList<int> GetRowMajorSlotOrder(TeamSide teamSide)
        {
            ValidateTeamSide(teamSide);
            return teamSide == TeamSide.Player ? PlayerRowMajorReadOnly : EnemyRowMajorReadOnly;
        }

        /// <summary>
        /// 将核心层槽位编号（1..9）映射为指定阵营棋盘上的 UI 行/列坐标（0..2）。
        /// </summary>
        public static UiGridPosition ToUiPosition(TeamSide teamSide, int slotIndex)
        {
            ValidateTeamSide(teamSide);
            ValidateSlotIndex(slotIndex);

            int zeroBased = slotIndex - 1;
            int uiRow = zeroBased % GridSize;
            int depthCol = zeroBased / GridSize;
            int uiCol = teamSide == TeamSide.Player ? (GridSize - 1 - depthCol) : depthCol;
            return new UiGridPosition(uiRow, uiCol);
        }

        /// <summary>
        /// 将核心层槽位编号（1..9）映射为 UI 网格行主序线性索引（0..8）。
        /// </summary>
        public static int ToUiLinearIndex(TeamSide teamSide, int slotIndex)
        {
            return ToUiPosition(teamSide, slotIndex).LinearIndex;
        }

        /// <summary>
        /// 将 UI 棋盘的行/列坐标（0..2）反向映射为核心层槽位编号（1..9）。
        /// </summary>
        public static int ToSlotIndex(TeamSide teamSide, int uiRow, int uiCol)
        {
            ValidateTeamSide(teamSide);

            if (uiRow < 0 || uiRow >= GridSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(uiRow),
                    uiRow,
                    $"uiRow must be in range [0, {GridSize - 1}].");
            }

            if (uiCol < 0 || uiCol >= GridSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(uiCol),
                    uiCol,
                    $"uiCol must be in range [0, {GridSize - 1}].");
            }

            int depthCol = teamSide == TeamSide.Player ? (GridSize - 1 - uiCol) : uiCol;
            return depthCol * GridSize + uiRow + 1;
        }

        /// <summary>
        /// 将 UI 网格行主序线性索引（0..8）反向映射为核心层槽位编号（1..9）。
        /// </summary>
        public static int ToSlotIndexFromLinearIndex(TeamSide teamSide, int uiLinearIndex)
        {
            ValidateTeamSide(teamSide);

            if (uiLinearIndex < 0 || uiLinearIndex >= SlotCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(uiLinearIndex),
                    uiLinearIndex,
                    $"uiLinearIndex must be in range [0, {SlotCount - 1}].");
            }

            int[] table = teamSide == TeamSide.Player ? PlayerRowMajorSlots : EnemyRowMajorSlots;
            return table[uiLinearIndex];
        }

        private static void ValidateTeamSide(TeamSide teamSide)
        {
            if (teamSide != TeamSide.Player && teamSide != TeamSide.Enemy)
            {
                throw new ArgumentOutOfRangeException(nameof(teamSide), teamSide, "Unsupported TeamSide.");
            }
        }

        private static void ValidateSlotIndex(int slotIndex)
        {
            if (slotIndex < MinSlotIndex || slotIndex > MaxSlotIndex)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(slotIndex),
                    slotIndex,
                    $"slotIndex must be in range [{MinSlotIndex}, {MaxSlotIndex}].");
            }
        }
    }
}
