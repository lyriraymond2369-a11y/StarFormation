using System;
using System.Collections.Generic;

namespace StarGrid.Core.Map
{
    /// <summary>
    /// Roguelike 节点地图推进控制器只读与交互契约。
    /// </summary>
    public interface IRunMapController
    {
        /// <summary>当前局绑定的只读地图拓扑数据。</summary>
        IRunMapData Map { get; }

        /// <summary>当前所处或最近进入的节点 ID（尚未进入任何节点时为 null）。</summary>
        string CurrentNodeId { get; }

        /// <summary>当前是否正处于某个已进入但尚未通关的节点内部。</summary>
        bool IsCurrentNodeInProgress { get; }

        /// <summary>是否已通关终局 Boss 节点。</summary>
        bool IsRunCompleted { get; }

        /// <summary>按通关先后顺序排列的已通关节点 ID 只读快照。</summary>
        IReadOnlyList<string> ClearedNodeIds { get; }

        /// <summary>返回当前合法可选的下一跳节点列表（只读副本）。</summary>
        IReadOnlyList<MapNodeData> GetAvailableNextNodes();

        /// <summary>查询指定节点当前的进程状态（Locked / Available / Current / Cleared / Skipped）。</summary>
        MapNodeState GetNodeState(string nodeId);

        /// <summary>判断当前是否允许通过 TryEnterNode 进入目标节点。</summary>
        bool CanEnterNode(string nodeId);

        /// <summary>尝试进入指定节点；仅当当前不在节点中且目标节点为合法下一跳时成功。</summary>
        bool TryEnterNode(string nodeId);

        /// <summary>标记当前进行中的节点为已通关并解锁其后续连通节点。</summary>
        bool CompleteCurrentNode();

        /// <summary>导出当前完整地图状态的不可变快照。</summary>
        RunMapState GetStateSnapshot();

        /// <summary>节点成功进入时触发。</summary>
        event Action<MapNodeData> NodeEntered;

        /// <summary>当前节点成功通关时触发。</summary>
        event Action<MapNodeData> NodeCompleted;

        /// <summary>地图推进状态发生变更时触发（携带最新不可变快照）。</summary>
        event Action<RunMapState> StateChanged;
    }

    /// <summary>
    /// Roguelike 节点地图推进状态控制器（严格封装内部状态与集合，禁止外部直接篡改）。
    /// </summary>
    public sealed class RunMapController : IRunMapController
    {
        private readonly IRunMapData _map;
        private readonly HashSet<string> _clearedNodeSet;
        private readonly List<string> _clearedNodeOrder;
        private readonly HashSet<string> _reachableFromCurrent;

        private string _currentNodeId;
        private bool _isCurrentNodeInProgress;
        private bool _isRunCompleted;

        public IRunMapData Map => _map;
        public string CurrentNodeId => _currentNodeId;
        public bool IsCurrentNodeInProgress => _isCurrentNodeInProgress;
        public bool IsRunCompleted => _isRunCompleted;

        public IReadOnlyList<string> ClearedNodeIds =>
            _clearedNodeOrder.Count == 0
                ? Array.Empty<string>()
                : Array.AsReadOnly(_clearedNodeOrder.ToArray());

        public event Action<MapNodeData> NodeEntered;
        public event Action<MapNodeData> NodeCompleted;
        public event Action<RunMapState> StateChanged;

        public RunMapController(IRunMapData map)
        {
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _clearedNodeSet = new HashSet<string>(StringComparer.Ordinal);
            _clearedNodeOrder = new List<string>();
            _reachableFromCurrent = new HashSet<string>(StringComparer.Ordinal);
            _currentNodeId = null;
            _isCurrentNodeInProgress = false;
            _isRunCompleted = false;
        }

        /// <summary>
        /// 判定节点类型是否属于战斗遭遇节点（Battle / Elite / Boss）。
        /// </summary>
        public static bool IsCombatNode(MapNodeType nodeType)
        {
            return nodeType == MapNodeType.Battle
                || nodeType == MapNodeType.Elite
                || nodeType == MapNodeType.Boss;
        }

        public IReadOnlyList<MapNodeData> GetAvailableNextNodes()
        {
            if (_isRunCompleted || _isCurrentNodeInProgress)
            {
                return Array.Empty<MapNodeData>();
            }

            if (_currentNodeId == null)
            {
                IReadOnlyList<MapNodeData> startNodes = _map.GetStartNodes();
                var copy = new MapNodeData[startNodes.Count];
                for (int i = 0; i < startNodes.Count; i++)
                {
                    copy[i] = startNodes[i];
                }

                return Array.AsReadOnly(copy);
            }

            IReadOnlyList<string> nextIds = _map.GetNextNodeIds(_currentNodeId);
            if (nextIds.Count == 0)
            {
                return Array.Empty<MapNodeData>();
            }

            var result = new List<MapNodeData>(nextIds.Count);
            for (int i = 0; i < nextIds.Count; i++)
            {
                if (_map.TryGetNode(nextIds[i], out MapNodeData nextNode)
                    && !_clearedNodeSet.Contains(nextNode.NodeId))
                {
                    result.Add(nextNode);
                }
            }

            return result.Count == 0
                ? Array.Empty<MapNodeData>()
                : Array.AsReadOnly(result.ToArray());
        }

        public bool CanEnterNode(string nodeId)
        {
            if (_isRunCompleted || _isCurrentNodeInProgress || string.IsNullOrWhiteSpace(nodeId))
            {
                return false;
            }

            string normalizedId = nodeId.Trim();
            if (!_map.TryGetNode(normalizedId, out MapNodeData target))
            {
                return false;
            }

            if (_clearedNodeSet.Contains(target.NodeId))
            {
                return false;
            }

            if (_currentNodeId == null)
            {
                return target.LayerIndex == 0;
            }

            return _map.HasEdge(_currentNodeId, target.NodeId);
        }

        public bool TryEnterNode(string nodeId)
        {
            if (!CanEnterNode(nodeId))
            {
                return false;
            }

            MapNodeData target = _map.GetNode(nodeId.Trim());
            _currentNodeId = target.NodeId;
            _isCurrentNodeInProgress = true;
            RebuildReachableFromCurrent();

            NodeEntered?.Invoke(target);
            StateChanged?.Invoke(GetStateSnapshot());
            return true;
        }

        public bool CompleteCurrentNode()
        {
            if (!_isCurrentNodeInProgress || _currentNodeId == null)
            {
                return false;
            }

            MapNodeData currentNode = _map.GetNode(_currentNodeId);
            if (_clearedNodeSet.Add(currentNode.NodeId))
            {
                _clearedNodeOrder.Add(currentNode.NodeId);
            }

            _isCurrentNodeInProgress = false;

            if (currentNode.NodeType == MapNodeType.Boss
                || StringComparer.Ordinal.Equals(currentNode.NodeId, _map.BossNodeId)
                || currentNode.LayerIndex >= _map.LayerCount - 1)
            {
                _isRunCompleted = true;
                _reachableFromCurrent.Clear();
            }

            NodeCompleted?.Invoke(currentNode);
            StateChanged?.Invoke(GetStateSnapshot());
            return true;
        }

        public MapNodeState GetNodeState(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId cannot be null or whitespace.", nameof(nodeId));
            }

            MapNodeData node = _map.GetNode(nodeId.Trim());
            return ComputeNodeState(node);
        }

        public RunMapState GetStateSnapshot()
        {
            IReadOnlyList<MapNodeData> availableNodes = GetAvailableNextNodes();
            var availableIds = new string[availableNodes.Count];
            for (int i = 0; i < availableNodes.Count; i++)
            {
                availableIds[i] = availableNodes[i].NodeId;
            }

            IReadOnlyList<MapNodeData> allNodes = _map.Nodes;
            var nodeStates = new Dictionary<string, MapNodeState>(allNodes.Count, StringComparer.Ordinal);
            for (int i = 0; i < allNodes.Count; i++)
            {
                MapNodeData node = allNodes[i];
                nodeStates[node.NodeId] = ComputeNodeState(node);
            }

            return new RunMapState(
                currentNodeId: _currentNodeId,
                isCurrentNodeInProgress: _isCurrentNodeInProgress,
                isRunCompleted: _isRunCompleted,
                clearedNodeIds: _clearedNodeOrder,
                availableNextNodeIds: availableIds,
                nodeStates: nodeStates);
        }

        private MapNodeState ComputeNodeState(MapNodeData node)
        {
            if (_isCurrentNodeInProgress && StringComparer.Ordinal.Equals(_currentNodeId, node.NodeId))
            {
                return MapNodeState.Current;
            }

            if (_clearedNodeSet.Contains(node.NodeId))
            {
                return MapNodeState.Cleared;
            }

            if (CanEnterNode(node.NodeId))
            {
                return MapNodeState.Available;
            }

            if (_currentNodeId == null)
            {
                return MapNodeState.Locked;
            }

            if (_isRunCompleted)
            {
                return MapNodeState.Skipped;
            }

            return _reachableFromCurrent.Contains(node.NodeId)
                ? MapNodeState.Locked
                : MapNodeState.Skipped;
        }

        private void RebuildReachableFromCurrent()
        {
            _reachableFromCurrent.Clear();
            if (_currentNodeId == null)
            {
                return;
            }

            var queue = new Queue<string>();
            queue.Enqueue(_currentNodeId);

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                IReadOnlyList<string> nextIds = _map.GetNextNodeIds(current);
                for (int i = 0; i < nextIds.Count; i++)
                {
                    string nextId = nextIds[i];
                    if (_reachableFromCurrent.Add(nextId))
                    {
                        queue.Enqueue(nextId);
                    }
                }
            }
        }
    }
}
