using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.UI.Rooms
{
    /// <summary>
    /// T29.3 轻量房间 UI 宿主路由器（持有 <see cref="IRoomDatabase"/> 与 <see cref="RoomRegistry"/>，不触碰场景 Hierarchy）：
    /// 负责按节点类型/层数/种子安全启动与结算房间，并在无匹配房间时返回 false 以便调用方无痛回退既有默认流程。
    /// </summary>
    public sealed class RoomUiRouter
    {
        private readonly IRoomDatabase _database;
        private readonly RoomRegistry _registry;

        public IRoomDatabase Database => _database;
        public RoomRegistry Registry => _registry;

        public RoomUiRouter(IRoomDatabase database = null, RoomRegistry registry = null)
        {
            _database = database ?? RoomDatabase.Default;
            _registry = registry ?? RoomRegistry.CreateDefault();
        }

        /// <summary>尝试按节点类型、层数与种子匹配并启动房间会话；无匹配房间或无对应处理器时安全返回 false。</summary>
        public bool TryStartRoom(
            MapNodeType nodeType,
            int layer,
            int seed,
            out RoomSession session)
        {
            return TryStartRoom(nodeType, layer, seed, null, out session);
        }

        /// <summary>
        /// 尝试启动房间会话：若提供 <paramref name="preferredRoomId"/> 且类型匹配则优先使用，
        /// 否则回退到 <see cref="IRoomDatabase.TrySelectRoom"/>；无可用房间或处理器时返回 false。
        /// </summary>
        public bool TryStartRoom(
            MapNodeType nodeType,
            int layer,
            int seed,
            string preferredRoomId,
            out RoomSession session)
        {
            return TryStartRoom(nodeType, layer, seed, preferredRoomId, null, null, out session);
        }

        /// <summary>带来源节点与玩家标签上下文的完整启动入口。</summary>
        public bool TryStartRoom(
            MapNodeType nodeType,
            int layer,
            int seed,
            string preferredRoomId,
            string sourceNodeId,
            IReadOnlyList<string> playerTags,
            out RoomSession session)
        {
            session = null;

            if (layer < 1 || _database == null || _registry == null)
            {
                return false;
            }

            if (!_registry.HasHandler(nodeType))
            {
                return false;
            }

            RoomDefinition room = null;
            if (!string.IsNullOrWhiteSpace(preferredRoomId)
                && _database.TryGetRoom(preferredRoomId, out RoomDefinition preferred)
                && preferred.NodeType == nodeType)
            {
                room = preferred;
            }

            if (room == null && !_database.TrySelectRoom(nodeType, layer, seed, out room))
            {
                return false;
            }

            if (room == null)
            {
                return false;
            }

            var context = new RoomContext(room, layer, seed, sourceNodeId, playerTags);
            session = _registry.StartRoom(context);
            return true;
        }

        /// <summary>提交玩家结算动作并返回标准化 <see cref="RoomOutcome"/>。</summary>
        public RoomOutcome CompleteRoom(RoomSession session, RoomPlayerAction action)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            return _registry.CompleteRoom(session, action);
        }

        /// <summary>
        /// 解析房间开场对话文本：优先取对话树起始节点文本，缺失时回退 <see cref="RoomDefinition.IntroDialogue"/>。
        /// </summary>
        public string ResolveIntroDialogue(RoomSession session)
        {
            if (session == null || session.Room == null)
            {
                return string.Empty;
            }

            DialogueTreeDefinition tree = session.EventData?.DialogueTree ?? session.RewardData?.DialogueTree;
            if (tree != null
                && tree.TryGetNode(tree.StartNodeId, out DialogueNodeDefinition startNode)
                && !string.IsNullOrWhiteSpace(startNode.Text))
            {
                return startNode.Text;
            }

            return session.Room.IntroDialogue ?? string.Empty;
        }

        /// <summary>透传房间配置的 BGM 键名。</summary>
        public string ResolveBgmKey(RoomSession session)
        {
            return session?.Room?.BgmKey;
        }
    }
}
