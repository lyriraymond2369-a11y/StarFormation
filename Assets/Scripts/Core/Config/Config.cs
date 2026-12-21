using System.Collections.Generic;
namespace StarGrid.Core.Config
{
    public interface IGameConfig
    {
        int Rows { get; }                // 默认 3
        int Cols { get; }                // 默认 3
        int MaxDeployedUnits { get; }    // 默认 5
        int TotalStages { get; }         // 默认 3
        int MaxRounds { get; }           // 预留回合上限接口（0 或负数表示无限制）
    }
}

namespace StarGrid.Core.Grid
{
    public readonly struct GridCoord
    {
        public int SlotIndex { get; }    // 1..9（从左到右、从上到下）
        public int Row { get; }          // 0..Rows-1，对应 posY
        public int Col { get; }          // 0..Cols-1，对应 posX

        public GridCoord(int slotIndex, int cols)
        {
            SlotIndex = slotIndex;
            Row = (slotIndex - 1) / cols;
            Col = (slotIndex - 1) % cols;
        }
    }

    public interface IGridFormation
    {
        int Rows { get; }
        int Cols { get; }
        int MaxDeployedUnits { get; }

        bool CanDeploy(string unitInstanceId, int slotIndex);
        bool TryDeploy(string unitInstanceId, int slotIndex);
        bool TryRemove(int slotIndex);
        void LockFormation(); // 战斗开始后锁定，禁止移动/交换

        bool TryGetUnitAt(int slotIndex, out string unitInstanceId);
        IReadOnlyDictionary<int, string> GetDeployedSnapshot();
    }
}