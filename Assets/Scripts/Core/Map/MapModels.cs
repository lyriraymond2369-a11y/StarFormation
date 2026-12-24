using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Map
{
    /// <summary>
    /// 地图节点只读定义（不可变值对象）。
    /// </summary>
    public sealed class MapNodeData
    {
        /// <summary>全局唯一节点标识（如 L0_N0、L5_BOSS）。</summary>
        public string NodeId { get; }

        /// <summary>所在层索引（0 为首层，LayerCount - 1 为 Boss 终层）。</summary>
        public int LayerIndex { get; }

        /// <summary>所在层内的序号（0 起始）。</summary>
        public int ColumnIndex { get; }

        /// <summary>所在层内的归一化分布坐标 [0, 1]，用于确定性 UI 排布。</summary>
        public float NormalizedX { get; }

        /// <summary>节点类型。</summary>
        public MapNodeType NodeType { get; }

        /// <summary>该节点关联的确定性战斗随机种子。</summary>
        public int BattleSeed { get; }

        /// <summary>是否为需要进入战斗结算的节点（Battle / Elite / Boss）。</summary>
        public bool IsCombatNode =>
            NodeType == MapNodeType.Battle
            || NodeType == MapNodeType.Elite
            || NodeType == MapNodeType.Boss;

        public MapNodeData(
            string nodeId,
            int layerIndex,
            int columnIndex,
            float normalizedX,
            MapNodeType nodeType,
            int battleSeed)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId cannot be null or whitespace.", nameof(nodeId));
            }

            if (layerIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(layerIndex), layerIndex, "LayerIndex must be >= 0.");
            }

            if (columnIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(columnIndex), columnIndex, "ColumnIndex must be >= 0.");
            }

            if (float.IsNaN(normalizedX) || float.IsInfinity(normalizedX) || normalizedX < 0f || normalizedX > 1f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(normalizedX),
                    normalizedX,
                    "NormalizedX must be within [0, 1].");
            }

            if (!Enum.IsDefined(typeof(MapNodeType), nodeType))
            {
                throw new ArgumentOutOfRangeException(nameof(nodeType), nodeType, "Unsupported MapNodeType value.");
            }

            NodeId = nodeId.Trim();
            LayerIndex = layerIndex;
            ColumnIndex = columnIndex;
            NormalizedX = normalizedX;
            NodeType = nodeType;
            BattleSeed = battleSeed;
        }

        public override string ToString()
        {
            return $"{NodeId} (L{LayerIndex}, C{ColumnIndex}, {NodeType}, Seed={BattleSeed})";
        }
    }

    /// <summary>
    /// 分层 DAG 的单向有向边（FromNodeId -> ToNodeId，不可变值对象）。
    /// </summary>
    public sealed class MapEdge : IEquatable<MapEdge>
    {
        public string FromNodeId { get; }
        public string ToNodeId { get; }

        public MapEdge(string fromNodeId, string toNodeId)
        {
            if (string.IsNullOrWhiteSpace(fromNodeId))
            {
                throw new ArgumentException("FromNodeId cannot be null or whitespace.", nameof(fromNodeId));
            }

            if (string.IsNullOrWhiteSpace(toNodeId))
            {
                throw new ArgumentException("ToNodeId cannot be null or whitespace.", nameof(toNodeId));
            }

            string normalizedFrom = fromNodeId.Trim();
            string normalizedTo = toNodeId.Trim();

            if (StringComparer.Ordinal.Equals(normalizedFrom, normalizedTo))
            {
                throw new ArgumentException(
                    $"Self-loop edge '{normalizedFrom}' -> '{normalizedTo}' is not allowed.",
                    nameof(toNodeId));
            }

            FromNodeId = normalizedFrom;
            ToNodeId = normalizedTo;
        }

        public bool Equals(MapEdge other)
        {
            if (ReferenceEquals(other, null))
            {
                return false;
            }

            return StringComparer.Ordinal.Equals(FromNodeId, other.FromNodeId)
                && StringComparer.Ordinal.Equals(ToNodeId, other.ToNodeId);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as MapEdge);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(FromNodeId);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ToNodeId);
                return hash;
            }
        }

        public override string ToString()
        {
            return $"{FromNodeId} -> {ToNodeId}";
        }
    }

    /// <summary>
    /// 节点地图生成配置只读契约。
    /// </summary>
    public interface IMapConfig
    {
        int LayerCount { get; }
        int MinNodesPerLayer { get; }
        int MaxNodesPerLayer { get; }
        int Seed { get; }
        int BattleWeight { get; }
        int EliteWeight { get; }
        int EventWeight { get; }
        int RestWeight { get; }
        int ShopWeight { get; }
        int RewardWeight { get; }
        IReadOnlyDictionary<MapNodeType, int> TypeWeights { get; }

        /// <summary>首层（Layer 0）是否固定全部为 Battle。</summary>
        bool ForceFirstLayerBattle { get; }

        /// <summary>倒数第二层（LayerCount - 2，需 LayerCount >= 3）是否保底全部为 Rest。</summary>
        bool GuaranteeRestBeforeBoss { get; }

        /// <summary>是否禁止相邻两层通过边出现连续 Elite 节点。</summary>
        bool ForbidConsecutiveElite { get; }

        /// <summary>是否禁止相邻两层通过边出现连续 Shop 节点。</summary>
        bool ForbidConsecutiveShop { get; }

        /// <summary>是否在中间可替换层数 >= 2 时保证从起点到 Boss 的每条路径均至少经过 1 个 Event 与 1 个 Reward 节点。</summary>
        bool GuaranteeEventAndRewardOnEveryPath { get; }
    }

    /// <summary>
    /// 节点地图生成配置（不可变实现）。
    /// </summary>
    public sealed class MapConfig : IMapConfig
    {
        public const int MinSupportedLayerCount = 2;
        public const int DefaultLayerCount = 6;
        public const int DefaultMinNodesPerLayer = 2;
        public const int DefaultMaxNodesPerLayer = 4;
        public const int DefaultSeed = 20260401;

        public const int DefaultBattleWeight = 45;
        public const int DefaultEliteWeight = 15;
        public const int DefaultEventWeight = 20;
        public const int DefaultRestWeight = 10;
        public const int DefaultShopWeight = 10;
        public const int DefaultRewardWeight = 15;

        public static MapConfig Default { get; } = new MapConfig();

        private readonly IReadOnlyDictionary<MapNodeType, int> _typeWeights;

        public int LayerCount { get; }
        public int MinNodesPerLayer { get; }
        public int MaxNodesPerLayer { get; }
        public int Seed { get; }
        public int BattleWeight { get; }
        public int EliteWeight { get; }
        public int EventWeight { get; }
        public int RestWeight { get; }
        public int ShopWeight { get; }
        public int RewardWeight { get; }
        public IReadOnlyDictionary<MapNodeType, int> TypeWeights => _typeWeights;
        public bool ForceFirstLayerBattle { get; }
        public bool GuaranteeRestBeforeBoss { get; }
        public bool ForbidConsecutiveElite { get; }
        public bool ForbidConsecutiveShop { get; }
        public bool GuaranteeEventAndRewardOnEveryPath { get; }

        public MapConfig(
            int layerCount = DefaultLayerCount,
            int minNodesPerLayer = DefaultMinNodesPerLayer,
            int maxNodesPerLayer = DefaultMaxNodesPerLayer,
            int seed = DefaultSeed,
            int battleWeight = DefaultBattleWeight,
            int eliteWeight = DefaultEliteWeight,
            int eventWeight = DefaultEventWeight,
            int restWeight = DefaultRestWeight,
            int shopWeight = DefaultShopWeight,
            bool forceFirstLayerBattle = true,
            bool guaranteeRestBeforeBoss = true,
            bool forbidConsecutiveElite = true,
            bool forbidConsecutiveShop = true,
            int rewardWeight = DefaultRewardWeight,
            bool guaranteeEventAndRewardOnEveryPath = true)
        {
            if (layerCount < MinSupportedLayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layerCount),
                    layerCount,
                    $"LayerCount must be >= {MinSupportedLayerCount}.");
            }

            if (minNodesPerLayer < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(minNodesPerLayer),
                    minNodesPerLayer,
                    "MinNodesPerLayer must be >= 1.");
            }

            if (maxNodesPerLayer < minNodesPerLayer)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxNodesPerLayer),
                    maxNodesPerLayer,
                    $"MaxNodesPerLayer ({maxNodesPerLayer}) must be >= MinNodesPerLayer ({minNodesPerLayer}).");
            }

            ValidateWeight(battleWeight, nameof(battleWeight));
            ValidateWeight(eliteWeight, nameof(eliteWeight));
            ValidateWeight(eventWeight, nameof(eventWeight));
            ValidateWeight(restWeight, nameof(restWeight));
            ValidateWeight(shopWeight, nameof(shopWeight));
            ValidateWeight(rewardWeight, nameof(rewardWeight));

            long totalWeight = (long)battleWeight
                + eliteWeight
                + eventWeight
                + restWeight
                + shopWeight
                + rewardWeight;
            if (totalWeight <= 0)
            {
                throw new ArgumentException("At least one node type weight must be positive.");
            }

            LayerCount = layerCount;
            MinNodesPerLayer = minNodesPerLayer;
            MaxNodesPerLayer = maxNodesPerLayer;
            Seed = seed;
            BattleWeight = battleWeight;
            EliteWeight = eliteWeight;
            EventWeight = eventWeight;
            RestWeight = restWeight;
            ShopWeight = shopWeight;
            RewardWeight = rewardWeight;
            ForceFirstLayerBattle = forceFirstLayerBattle;
            GuaranteeRestBeforeBoss = guaranteeRestBeforeBoss;
            ForbidConsecutiveElite = forbidConsecutiveElite;
            ForbidConsecutiveShop = forbidConsecutiveShop;
            GuaranteeEventAndRewardOnEveryPath = guaranteeEventAndRewardOnEveryPath;

            var weights = new Dictionary<MapNodeType, int>(6)
            {
                [MapNodeType.Battle] = battleWeight,
                [MapNodeType.Elite] = eliteWeight,
                [MapNodeType.Event] = eventWeight,
                [MapNodeType.Rest] = restWeight,
                [MapNodeType.Shop] = shopWeight,
                [MapNodeType.Reward] = rewardWeight
            };
            _typeWeights = new ReadOnlyDictionary<MapNodeType, int>(weights);
        }

        /// <summary>
        /// 返回仅替换 Seed 的新不可变配置实例。
        /// </summary>
        public MapConfig WithSeed(int newSeed)
        {
            return new MapConfig(
                layerCount: LayerCount,
                minNodesPerLayer: MinNodesPerLayer,
                maxNodesPerLayer: MaxNodesPerLayer,
                seed: newSeed,
                battleWeight: BattleWeight,
                eliteWeight: EliteWeight,
                eventWeight: EventWeight,
                restWeight: RestWeight,
                shopWeight: ShopWeight,
                forceFirstLayerBattle: ForceFirstLayerBattle,
                guaranteeRestBeforeBoss: GuaranteeRestBeforeBoss,
                forbidConsecutiveElite: ForbidConsecutiveElite,
                forbidConsecutiveShop: ForbidConsecutiveShop,
                rewardWeight: RewardWeight,
                guaranteeEventAndRewardOnEveryPath: GuaranteeEventAndRewardOnEveryPath);
        }

        private static void ValidateWeight(int weight, string paramName)
        {
            if (weight < 0)
            {
                throw new ArgumentOutOfRangeException(paramName, weight, "Node type weight must be >= 0.");
            }
        }
    }

    /// <summary>
    /// 生成后的只读分层 DAG 地图契约。
    /// </summary>
    public interface IRunMapData
    {
        int Seed { get; }
        int LayerCount { get; }
        string BossNodeId { get; }
        IReadOnlyList<MapNodeData> Nodes { get; }
        IReadOnlyList<MapEdge> Edges { get; }
        IReadOnlyList<MapNodeData> GetStartNodes();
        IReadOnlyList<MapNodeData> GetLayerNodes(int layerIndex);
        IReadOnlyList<string> GetNextNodeIds(string nodeId);
        IReadOnlyList<string> GetPreviousNodeIds(string nodeId);
        bool TryGetNode(string nodeId, out MapNodeData node);
        MapNodeData GetNode(string nodeId);
        bool HasEdge(string fromNodeId, string toNodeId);
    }

    /// <summary>
    /// 不可变的分层 DAG 地图数据容器，所有集合均防御性复制并只读暴露。
    /// </summary>
    public sealed class RunMapData : IRunMapData
    {
        private readonly IReadOnlyList<MapNodeData> _nodes;
        private readonly IReadOnlyList<MapEdge> _edges;
        private readonly Dictionary<string, MapNodeData> _nodesById;
        private readonly IReadOnlyList<MapNodeData>[] _layers;
        private readonly Dictionary<string, IReadOnlyList<string>> _outgoingByNodeId;
        private readonly Dictionary<string, IReadOnlyList<string>> _incomingByNodeId;
        private readonly HashSet<MapEdge> _edgeLookup;

        public int Seed { get; }
        public int LayerCount { get; }
        public string BossNodeId { get; }
        public IReadOnlyList<MapNodeData> Nodes => _nodes;
        public IReadOnlyList<MapEdge> Edges => _edges;

        public RunMapData(
            int seed,
            int layerCount,
            IReadOnlyList<MapNodeData> nodes,
            IReadOnlyList<MapEdge> edges)
        {
            if (layerCount < MapConfig.MinSupportedLayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layerCount),
                    layerCount,
                    $"LayerCount must be >= {MapConfig.MinSupportedLayerCount}.");
            }

            if (nodes == null || nodes.Count == 0)
            {
                throw new ArgumentException("Nodes cannot be null or empty.", nameof(nodes));
            }

            if (edges == null)
            {
                throw new ArgumentNullException(nameof(edges));
            }

            Seed = seed;
            LayerCount = layerCount;

            _nodesById = new Dictionary<string, MapNodeData>(nodes.Count, StringComparer.Ordinal);
            var layerBuckets = new List<MapNodeData>[layerCount];
            for (int l = 0; l < layerCount; l++)
            {
                layerBuckets[l] = new List<MapNodeData>();
            }

            var nodeCopy = new MapNodeData[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                MapNodeData node = nodes[i] ?? throw new ArgumentException($"Node at index {i} is null.", nameof(nodes));
                if (node.LayerIndex < 0 || node.LayerIndex >= layerCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(nodes),
                        $"Node '{node.NodeId}' has LayerIndex {node.LayerIndex} outside [0, {layerCount - 1}].");
                }

                if (_nodesById.ContainsKey(node.NodeId))
                {
                    throw new ArgumentException($"Duplicate NodeId '{node.NodeId}'.", nameof(nodes));
                }

                _nodesById.Add(node.NodeId, node);
                layerBuckets[node.LayerIndex].Add(node);
                nodeCopy[i] = node;
            }

            if (layerBuckets[0].Count == 0)
            {
                throw new ArgumentException("Start layer (Layer 0) must contain at least one node.", nameof(nodes));
            }

            List<MapNodeData> bossLayer = layerBuckets[layerCount - 1];
            if (bossLayer.Count != 1 || bossLayer[0].NodeType != MapNodeType.Boss)
            {
                throw new ArgumentException(
                    "Final layer must contain exactly one Boss node.",
                    nameof(nodes));
            }

            BossNodeId = bossLayer[0].NodeId;

            _layers = new IReadOnlyList<MapNodeData>[layerCount];
            for (int l = 0; l < layerCount; l++)
            {
                layerBuckets[l].Sort((a, b) => a.ColumnIndex.CompareTo(b.ColumnIndex));
                _layers[l] = Array.AsReadOnly(layerBuckets[l].ToArray());
            }

            _nodes = Array.AsReadOnly(nodeCopy);

            var outgoingMutable = new Dictionary<string, List<string>>(_nodesById.Count, StringComparer.Ordinal);
            var incomingMutable = new Dictionary<string, List<string>>(_nodesById.Count, StringComparer.Ordinal);
            foreach (string id in _nodesById.Keys)
            {
                outgoingMutable[id] = new List<string>();
                incomingMutable[id] = new List<string>();
            }

            _edgeLookup = new HashSet<MapEdge>();
            var edgeList = new List<MapEdge>(edges.Count);
            for (int i = 0; i < edges.Count; i++)
            {
                MapEdge edge = edges[i] ?? throw new ArgumentException($"Edge at index {i} is null.", nameof(edges));
                if (!_nodesById.TryGetValue(edge.FromNodeId, out MapNodeData fromNode))
                {
                    throw new ArgumentException($"Edge references unknown FromNodeId '{edge.FromNodeId}'.", nameof(edges));
                }

                if (!_nodesById.TryGetValue(edge.ToNodeId, out MapNodeData toNode))
                {
                    throw new ArgumentException($"Edge references unknown ToNodeId '{edge.ToNodeId}'.", nameof(edges));
                }

                if (toNode.LayerIndex != fromNode.LayerIndex + 1)
                {
                    throw new ArgumentException(
                        $"Edge '{edge}' must advance strictly by 1 layer (got L{fromNode.LayerIndex} -> L{toNode.LayerIndex}).",
                        nameof(edges));
                }

                if (_edgeLookup.Add(edge))
                {
                    edgeList.Add(edge);
                    outgoingMutable[edge.FromNodeId].Add(edge.ToNodeId);
                    incomingMutable[edge.ToNodeId].Add(edge.FromNodeId);
                }
            }

            _edges = Array.AsReadOnly(edgeList.ToArray());

            _outgoingByNodeId = new Dictionary<string, IReadOnlyList<string>>(outgoingMutable.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<string>> kvp in outgoingMutable)
            {
                _outgoingByNodeId[kvp.Key] = kvp.Value.Count == 0
                    ? Array.Empty<string>()
                    : Array.AsReadOnly(kvp.Value.ToArray());
            }

            _incomingByNodeId = new Dictionary<string, IReadOnlyList<string>>(incomingMutable.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<string>> kvp in incomingMutable)
            {
                _incomingByNodeId[kvp.Key] = kvp.Value.Count == 0
                    ? Array.Empty<string>()
                    : Array.AsReadOnly(kvp.Value.ToArray());
            }
        }

        public IReadOnlyList<MapNodeData> GetStartNodes()
        {
            return _layers[0];
        }

        public IReadOnlyList<MapNodeData> GetLayerNodes(int layerIndex)
        {
            if (layerIndex < 0 || layerIndex >= LayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layerIndex),
                    layerIndex,
                    $"LayerIndex must be in [0, {LayerCount - 1}].");
            }

            return _layers[layerIndex];
        }

        public IReadOnlyList<string> GetNextNodeIds(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                return Array.Empty<string>();
            }

            return _outgoingByNodeId.TryGetValue(nodeId.Trim(), out IReadOnlyList<string> next)
                ? next
                : Array.Empty<string>();
        }

        public IReadOnlyList<string> GetPreviousNodeIds(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                return Array.Empty<string>();
            }

            return _incomingByNodeId.TryGetValue(nodeId.Trim(), out IReadOnlyList<string> prev)
                ? prev
                : Array.Empty<string>();
        }

        public bool TryGetNode(string nodeId, out MapNodeData node)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                node = null;
                return false;
            }

            return _nodesById.TryGetValue(nodeId.Trim(), out node);
        }

        public MapNodeData GetNode(string nodeId)
        {
            if (TryGetNode(nodeId, out MapNodeData node))
            {
                return node;
            }

            throw new KeyNotFoundException($"Map node '{nodeId}' was not found.");
        }

        public bool HasEdge(string fromNodeId, string toNodeId)
        {
            if (string.IsNullOrWhiteSpace(fromNodeId) || string.IsNullOrWhiteSpace(toNodeId))
            {
                return false;
            }

            string normalizedFrom = fromNodeId.Trim();
            string normalizedTo = toNodeId.Trim();
            if (StringComparer.Ordinal.Equals(normalizedFrom, normalizedTo))
            {
                return false;
            }

            return _edgeLookup.Contains(new MapEdge(normalizedFrom, normalizedTo));
        }
    }

    /// <summary>
    /// 节点地图推进状态的不可变只读快照。
    /// </summary>
    public sealed class RunMapState
    {
        /// <summary>当前所处或最近进入的节点 ID（尚未进入任何节点前为 null）。</summary>
        public string CurrentNodeId { get; }

        /// <summary>当前节点是否处于进行中（已 TryEnterNode 但尚未 CompleteCurrentNode）。</summary>
        public bool IsCurrentNodeInProgress { get; }

        /// <summary>整张地图是否已通关（Boss 节点已 CompleteCurrentNode）。</summary>
        public bool IsRunCompleted { get; }

        /// <summary>按通关先后顺序排列的已通关节点 ID 只读列表。</summary>
        public IReadOnlyList<string> ClearedNodeIds { get; }

        /// <summary>当前可选下一跳节点 ID 只读列表。</summary>
        public IReadOnlyList<string> AvailableNextNodeIds { get; }

        /// <summary>地图中全部节点 ID 到当前状态的只读快照字典。</summary>
        public IReadOnlyDictionary<string, MapNodeState> NodeStates { get; }

        public RunMapState(
            string currentNodeId,
            bool isCurrentNodeInProgress,
            bool isRunCompleted,
            IReadOnlyList<string> clearedNodeIds,
            IReadOnlyList<string> availableNextNodeIds,
            IDictionary<string, MapNodeState> nodeStates)
        {
            CurrentNodeId = string.IsNullOrWhiteSpace(currentNodeId) ? null : currentNodeId.Trim();
            IsCurrentNodeInProgress = isCurrentNodeInProgress;
            IsRunCompleted = isRunCompleted;

            ClearedNodeIds = CopyStringList(clearedNodeIds);
            AvailableNextNodeIds = CopyStringList(availableNextNodeIds);

            var stateCopy = new Dictionary<string, MapNodeState>(
                nodeStates != null ? nodeStates.Count : 0,
                StringComparer.Ordinal);
            if (nodeStates != null)
            {
                foreach (KeyValuePair<string, MapNodeState> kvp in nodeStates)
                {
                    stateCopy[kvp.Key] = kvp.Value;
                }
            }

            NodeStates = new ReadOnlyDictionary<string, MapNodeState>(stateCopy);
        }

        public MapNodeState GetNodeState(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId cannot be null or whitespace.", nameof(nodeId));
            }

            if (NodeStates.TryGetValue(nodeId.Trim(), out MapNodeState state))
            {
                return state;
            }

            throw new KeyNotFoundException($"Map node '{nodeId}' was not found in RunMapState.");
        }

        private static IReadOnlyList<string> CopyStringList(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                copy[i] = source[i];
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// 战斗类节点（Battle / Elite / Boss）进入战斗时的只读桥接载荷。
    /// </summary>
    public sealed class MapBattleLaunchContext
    {
        public string NodeId { get; }
        public MapNodeType NodeType { get; }
        public int LayerIndex { get; }
        public int TotalLayers { get; }
        public int BattleSeed { get; }

        /// <summary>映射到的 1..3 关卡敌人遭遇档位（1=常规前期，2=常规中后期/精英，3=Boss）。</summary>
        public int EncounterStageIndex { get; }

        public bool IsElite => NodeType == MapNodeType.Elite;
        public bool IsBoss => NodeType == MapNodeType.Boss;

        public MapBattleLaunchContext(
            string nodeId,
            MapNodeType nodeType,
            int layerIndex,
            int totalLayers,
            int battleSeed,
            int encounterStageIndex)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId cannot be null or whitespace.", nameof(nodeId));
            }

            if (nodeType != MapNodeType.Battle && nodeType != MapNodeType.Elite && nodeType != MapNodeType.Boss)
            {
                throw new ArgumentException(
                    $"MapBattleLaunchContext only supports combat node types (Battle/Elite/Boss), got '{nodeType}'.",
                    nameof(nodeType));
            }

            if (layerIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(layerIndex), layerIndex, "LayerIndex must be >= 0.");
            }

            if (totalLayers < MapConfig.MinSupportedLayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(totalLayers),
                    totalLayers,
                    $"TotalLayers must be >= {MapConfig.MinSupportedLayerCount}.");
            }

            if (encounterStageIndex < 1 || encounterStageIndex > 3)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(encounterStageIndex),
                    encounterStageIndex,
                    "EncounterStageIndex must be in [1, 3].");
            }

            NodeId = nodeId.Trim();
            NodeType = nodeType;
            LayerIndex = layerIndex;
            TotalLayers = totalLayers;
            BattleSeed = battleSeed;
            EncounterStageIndex = encounterStageIndex;
        }

        public static MapBattleLaunchContext FromNode(MapNodeData node, int totalLayers)
        {
            if (node == null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            if (!node.IsCombatNode)
            {
                throw new ArgumentException(
                    $"Node '{node.NodeId}' of type '{node.NodeType}' is not a combat node.",
                    nameof(node));
            }

            int stageIndex;
            if (node.NodeType == MapNodeType.Boss)
            {
                stageIndex = 3;
            }
            else if (node.NodeType == MapNodeType.Elite)
            {
                stageIndex = 2;
            }
            else
            {
                int midThreshold = Math.Max(1, (totalLayers - 1) / 2);
                stageIndex = node.LayerIndex >= midThreshold ? 2 : 1;
            }

            return new MapBattleLaunchContext(
                nodeId: node.NodeId,
                nodeType: node.NodeType,
                layerIndex: node.LayerIndex,
                totalLayers: totalLayers,
                battleSeed: node.BattleSeed,
                encounterStageIndex: stageIndex);
        }
    }
}
