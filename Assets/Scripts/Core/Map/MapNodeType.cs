namespace StarGrid.Core.Map
{
    /// <summary>
    /// Roguelike 节点地图中的节点类型。
    /// </summary>
    public enum MapNodeType
    {
        Battle = 0,
        Elite = 1,
        Event = 2,
        Rest = 3,
        Shop = 4,
        Boss = 5,
        Reward = 6
    }

    /// <summary>
    /// 节点在单局进程中的状态（供 Core 推进校验与 UI 视觉区分使用）。
    /// </summary>
    public enum MapNodeState
    {
        Locked = 0,
        Available = 1,
        Current = 2,
        Cleared = 3,
        Skipped = 4
    }
}
