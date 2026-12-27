using System;
using System.Collections.Generic;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 模块化房间处理器注册表，按 <see cref="MapNodeType"/> 分发 Start/Complete，预留 Shop/Rest 未来扩展口。
    /// </summary>
    public sealed class RoomRegistry
    {
        private readonly Dictionary<MapNodeType, IRoomHandler> _handlers = new Dictionary<MapNodeType, IRoomHandler>();

        public int Count => _handlers.Count;

        public IReadOnlyCollection<MapNodeType> RegisteredNodeTypes => _handlers.Keys;

        /// <summary>创建默认注册表，预注册 Battle / Elite / Boss / Event / Reward 五类房间处理器。</summary>
        public static RoomRegistry CreateDefault()
        {
            var registry = new RoomRegistry();
            registry.Register(new NormalBattleRoomHandler());
            registry.Register(new EliteBattleRoomHandler());
            registry.Register(new BossBattleRoomHandler());
            registry.Register(new EventRoomHandler());
            registry.Register(new RewardRoomHandler());
            return registry;
        }

        public void Register(IRoomHandler handler, bool allowOverwrite = false)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            if (!allowOverwrite && _handlers.ContainsKey(handler.NodeType))
            {
                throw new InvalidOperationException(
                    $"A room handler for nodeType '{handler.NodeType}' is already registered.");
            }

            _handlers[handler.NodeType] = handler;
        }

        public bool HasHandler(MapNodeType nodeType)
        {
            return _handlers.ContainsKey(nodeType);
        }

        public bool TryGetHandler(MapNodeType nodeType, out IRoomHandler handler)
        {
            return _handlers.TryGetValue(nodeType, out handler);
        }

        public IRoomHandler GetHandler(MapNodeType nodeType)
        {
            if (!_handlers.TryGetValue(nodeType, out IRoomHandler handler))
            {
                throw new KeyNotFoundException(
                    $"No room handler is registered for nodeType '{nodeType}'.");
            }

            return handler;
        }

        public RoomSession StartRoom(RoomContext ctx)
        {
            if (ctx == null)
            {
                throw new ArgumentNullException(nameof(ctx));
            }

            return GetHandler(ctx.Room.NodeType).Start(ctx);
        }

        public RoomOutcome CompleteRoom(RoomSession session, RoomPlayerAction action)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            return GetHandler(session.NodeType).Complete(session, action);
        }
    }
}
