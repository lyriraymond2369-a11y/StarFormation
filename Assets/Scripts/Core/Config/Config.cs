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
        public int SlotIndex { get; }    // 1..9（列主序：前排 1/2/3、中排 4/5/6、后排 7/8/9；视觉横排 1-4-7 / 2-5-8 / 3-6-9）
        public int Row { get; }          // 0..Rows-1（0=上排 1/4/7，1=中排 2/5/8，2=下排 3/6/9）
        public int Col { get; }          // 0..Cols-1（0=前排 1/2/3，1=中排 4/5/6，2=后排 7/8/9）

        public GridCoord(int slotIndex, int rows = 3)
        {
            SlotIndex = slotIndex;
            Row = (slotIndex - 1) % rows;
            Col = (slotIndex - 1) / rows;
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