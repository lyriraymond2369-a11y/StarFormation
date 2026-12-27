using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 模块化房间处理器统一契约：负责单类节点的启动（Start）与结算（Complete）。
    /// </summary>
    public interface IRoomHandler
    {
        MapNodeType NodeType { get; }
        RoomSession Start(RoomContext ctx);
        RoomOutcome Complete(RoomSession session, RoomPlayerAction action);
    }
}
