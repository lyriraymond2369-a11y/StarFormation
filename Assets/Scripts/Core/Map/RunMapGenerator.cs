using System;
using System.Collections.Generic;

namespace StarGrid.Core.Map
{
    /// <summary>
    /// 确定性 Roguelike 分层 DAG 地图生成器契约。
    /// </summary>
    public interface IRunMapGenerator
    {
        RunMapData Generate(IMapConfig config = null);
    }

    /// <summary>
    /// 纯 C# 确定性分层 DAG 节点地图生成器：
    /// 保证同 Seed 同配置输出完全一致、单一起点到唯一 Boss 全连通无孤岛、边不交叉且严格前向推进，
    /// 按配置执行首层固定 Battle、倒数第二层保底 Rest、禁止连续 Elite/Shop，
    /// 并在开启 GuaranteeEventAndRewardOnEveryPath 且中间可替换层数 >= 2 时保证每条起点到 Boss 路径均必经 Event 与 Reward。
    /// </summary>
    public sealed class RunMapGenerator : IRunMapGenerator
    {
        private const int ExtraBranchChancePercent = 55;
        private const int MaskNone = 0;
        private const int MaskEvent = 1 << 0;
        private const int MaskReward = 1 << 1;
        private const int MaskBoth = MaskEvent | MaskReward;

        private struct WeightedCandidate
        {
            public MapNodeType Type;
            public int Weight;

            public WeightedCandidate(MapNodeType type, int weight)
            {
                Type = type;
                Weight = weight;
            }
        }

        public RunMapData Generate(IMapConfig config = null)
        {
            IMapConfig cfg = config ?? MapConfig.Default;
            ValidateConfig(cfg);

            var rng = new SeededRandomSource(cfg.Seed);
            int layerCount = cfg.LayerCount;

            // 1. 决定每层节点数量与槽位 ID / 归一化坐标（首层固定单一起点，终层固定唯一 Boss）
            var layerNodeIds = new string[layerCount][];
            var layerNormalizedX = new float[layerCount][];

            for (int layer = 0; layer < layerCount; layer++)
            {
                int count = (layer == 0 || layer == layerCount - 1)
                    ? 1
                    : rng.NextInclusive(cfg.MinNodesPerLayer, cfg.MaxNodesPerLayer);

                layerNodeIds[layer] = new string[count];
                layerNormalizedX[layer] = new float[count];

                for (int col = 0; col < count; col++)
                {
                    layerNodeIds[layer][col] = layer == layerCount - 1
                        ? $"L{layer}_BOSS"
                        : $"L{layer}_N{col}";

                    layerNormalizedX[layer][col] = count == 1
                        ? 0.5f
                        : (col + 0.5f) / count;
                }
            }

            // 2. 构建无交叉、全连通的前向分层边（保证每个非 Boss 节点出度 >= 1，每个非首层节点入度 >= 1）
            var allEdges = new List<MapEdge>();
            var incomingNodeIds = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var outgoingNodeIds = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int layer = 0; layer < layerCount; layer++)
            {
                for (int col = 0; col < layerNodeIds[layer].Length; col++)
                {
                    string id = layerNodeIds[layer][col];
                    incomingNodeIds[id] = new List<string>();
                    outgoingNodeIds[id] = new List<string>();
                }
            }

            for (int layer = 0; layer < layerCount - 1; layer++)
            {
                int fromCount = layerNodeIds[layer].Length;
                int toCount = layerNodeIds[layer + 1].Length;
                List<(int fromCol, int toCol)> layerLinks = BuildNonCrossingLayerLinks(fromCount, toCount, rng);

                for (int i = 0; i < layerLinks.Count; i++)
                {
                    (int fromCol, int toCol) = layerLinks[i];
                    string fromId = layerNodeIds[layer][fromCol];
                    string toId = layerNodeIds[layer + 1][toCol];
                    allEdges.Add(new MapEdge(fromId, toId));
                    incomingNodeIds[toId].Add(fromId);
                    outgoingNodeIds[fromId].Add(toId);
                }
            }

            // 3. 逐层按约束与权重分配节点类型与确定性 BattleSeed
            var assignedTypes = new Dictionary<string, MapNodeType>(StringComparer.Ordinal);
            var assignedBattleSeeds = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int layer = 0; layer < layerCount; layer++)
            {
                int count = layerNodeIds[layer].Length;
                for (int col = 0; col < count; col++)
                {
                    string nodeId = layerNodeIds[layer][col];
                    MapNodeType nodeType = ResolveNodeType(
                        layer,
                        layerCount,
                        cfg,
                        incomingNodeIds[nodeId],
                        assignedTypes,
                        rng);

                    assignedTypes[nodeId] = nodeType;
                    assignedBattleSeeds[nodeId] = rng.NextInclusive(1, int.MaxValue);
                }
            }

            // 4. 若开启全路径必经 Event 与 Reward 保底，则在中间可替换层数 >= 2 时执行 2 位掩码 DP 检查与定向随机修补
            if (cfg.GuaranteeEventAndRewardOnEveryPath)
            {
                EnsureEventAndRewardOnEveryPath(
                    layerNodeIds,
                    incomingNodeIds,
                    outgoingNodeIds,
                    assignedTypes,
                    cfg,
                    rng);
            }

            var allNodes = new List<MapNodeData>(assignedTypes.Count);
            for (int layer = 0; layer < layerCount; layer++)
            {
                int count = layerNodeIds[layer].Length;
                for (int col = 0; col < count; col++)
                {
                    string nodeId = layerNodeIds[layer][col];
                    allNodes.Add(new MapNodeData(
                        nodeId: nodeId,
                        layerIndex: layer,
                        columnIndex: col,
                        normalizedX: layerNormalizedX[layer][col],
                        nodeType: assignedTypes[nodeId],
                        battleSeed: assignedBattleSeeds[nodeId]));
                }
            }

            return new RunMapData(cfg.Seed, layerCount, allNodes, allEdges);
        }

        private static List<(int fromCol, int toCol)> BuildNonCrossingLayerLinks(
            int fromCount,
            int toCount,
            IRandomSource rng)
        {
            var links = new List<(int fromCol, int toCol)>();
            var linkSet = new HashSet<(int, int)>();
            var toHasIncoming = new bool[toCount];

            void TryAddLink(int fromCol, int toCol)
            {
                var pair = (fromCol, toCol);
                if (linkSet.Add(pair))
                {
                    links.Add(pair);
                    toHasIncoming[toCol] = true;
                }
            }

            // A. 主干连通边：严格单调映射，确保零交叉且两侧度数均 >= 1
            if (fromCount == 1)
            {
                for (int toCol = 0; toCol < toCount; toCol++)
                {
                    TryAddLink(0, toCol);
                }
            }
            else if (toCount == 1)
            {
                for (int fromCol = 0; fromCol < fromCount; fromCol++)
                {
                    TryAddLink(fromCol, 0);
                }
            }
            else
            {
                for (int fromCol = 0; fromCol < fromCount; fromCol++)
                {
                    int mappedTo = MapProportionalIndex(fromCol, fromCount, toCount);
                    TryAddLink(fromCol, mappedTo);
                }

                for (int toCol = 0; toCol < toCount; toCol++)
                {
                    if (!toHasIncoming[toCol])
                    {
                        int mappedFrom = MapProportionalIndex(toCol, toCount, fromCount);
                        TryAddLink(mappedFrom, toCol);
                    }
                }

                // B. 确定性随机追加不交叉分支边，形成 Roguelike 路线分叉
                for (int fromCol = 0; fromCol < fromCount; fromCol++)
                {
                    if (rng.NextInclusive(0, 99) >= ExtraBranchChancePercent)
                    {
                        continue;
                    }

                    int anchorTo = MapProportionalIndex(fromCol, fromCount, toCount);
                    var candidateTos = new List<int>(2);

                    int leftTo = anchorTo - 1;
                    if (leftTo >= 0 && !linkSet.Contains((fromCol, leftTo)) && !CrossesAny(links, fromCol, leftTo))
                    {
                        candidateTos.Add(leftTo);
                    }

                    int rightTo = anchorTo + 1;
                    if (rightTo < toCount && !linkSet.Contains((fromCol, rightTo)) && !CrossesAny(links, fromCol, rightTo))
                    {
                        candidateTos.Add(rightTo);
                    }

                    if (candidateTos.Count == 1)
                    {
                        TryAddLink(fromCol, candidateTos[0]);
                    }
                    else if (candidateTos.Count == 2)
                    {
                        int pick = rng.NextInclusive(0, 1);
                        TryAddLink(fromCol, candidateTos[pick]);
                    }
                }
            }

            links.Sort((a, b) =>
            {
                int cmp = a.fromCol.CompareTo(b.fromCol);
                return cmp != 0 ? cmp : a.toCol.CompareTo(b.toCol);
            });

            return links;
        }

        private static int MapProportionalIndex(int index, int sourceCount, int targetCount)
        {
            if (sourceCount <= 1 || targetCount <= 1)
            {
                return 0;
            }

            double ratio = (double)index * (targetCount - 1) / (sourceCount - 1);
            int mapped = (int)Math.Round(ratio, MidpointRounding.AwayFromZero);
            if (mapped < 0)
            {
                return 0;
            }

            if (mapped >= targetCount)
            {
                return targetCount - 1;
            }

            return mapped;
        }

        private static bool CrossesAny(List<(int fromCol, int toCol)> existingLinks, int fromCol, int toCol)
        {
            for (int i = 0; i < existingLinks.Count; i++)
            {
                (int existingFrom, int existingTo) = existingLinks[i];
                if ((existingFrom < fromCol && existingTo > toCol)
                    || (existingFrom > fromCol && existingTo < toCol))
                {
                    return true;
                }
            }

            return false;
        }

        private static MapNodeType ResolveNodeType(
            int layer,
            int layerCount,
            IMapConfig cfg,
            List<string> predecessorIds,
            Dictionary<string, MapNodeType> assignedTypes,
            IRandomSource rng)
        {
            if (layer == layerCount - 1)
            {
                return MapNodeType.Boss;
            }

            if (layer == 0 && cfg.ForceFirstLayerBattle)
            {
                return MapNodeType.Battle;
            }

            if (layer == layerCount - 2 && layerCount >= 3 && cfg.GuaranteeRestBeforeBoss)
            {
                return MapNodeType.Rest;
            }

            bool forbidElite = cfg.ForbidConsecutiveElite
                && HasPredecessorOfType(predecessorIds, assignedTypes, MapNodeType.Elite);
            bool forbidShop = cfg.ForbidConsecutiveShop
                && HasPredecessorOfType(predecessorIds, assignedTypes, MapNodeType.Shop);

            var candidates = new List<WeightedCandidate>(6);
            int totalWeight = 0;

            void TryAddCandidate(MapNodeType type, int weight, bool forbidden)
            {
                if (!forbidden && weight > 0)
                {
                    candidates.Add(new WeightedCandidate(type, weight));
                    totalWeight += weight;
                }
            }

            TryAddCandidate(MapNodeType.Battle, cfg.BattleWeight, false);
            TryAddCandidate(MapNodeType.Elite, cfg.EliteWeight, forbidElite);
            TryAddCandidate(MapNodeType.Event, cfg.EventWeight, false);
            TryAddCandidate(MapNodeType.Rest, cfg.RestWeight, false);
            TryAddCandidate(MapNodeType.Shop, cfg.ShopWeight, forbidShop);
            TryAddCandidate(MapNodeType.Reward, cfg.RewardWeight, false);

            if (totalWeight <= 0)
            {
                return MapNodeType.Battle;
            }

            int roll = rng.NextInclusive(1, totalWeight);
            int cumulative = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                cumulative += candidates[i].Weight;
                if (roll <= cumulative)
                {
                    return candidates[i].Type;
                }
            }

            return candidates[candidates.Count - 1].Type;
        }

        private static bool HasPredecessorOfType(
            List<string> predecessorIds,
            Dictionary<string, MapNodeType> assignedTypes,
            MapNodeType targetType)
        {
            for (int i = 0; i < predecessorIds.Count; i++)
            {
                if (assignedTypes.TryGetValue(predecessorIds[i], out MapNodeType predType)
                    && predType == targetType)
                {
                    return true;
                }
            }

            return false;
        }

        private static void EnsureEventAndRewardOnEveryPath(
            string[][] layerNodeIds,
            Dictionary<string, List<string>> incomingNodeIds,
            Dictionary<string, List<string>> outgoingNodeIds,
            Dictionary<string, MapNodeType> assignedTypes,
            IMapConfig cfg,
            IRandomSource rng)
        {
            int layerCount = layerNodeIds.Length;
            var replaceableLayers = new List<int>();
            int totalReplaceableNodes = 0;

            for (int layer = 1; layer <= layerCount - 2; layer++)
            {
                bool isGuaranteedRestLayer = layer == layerCount - 2
                    && layerCount >= 3
                    && cfg.GuaranteeRestBeforeBoss;
                if (isGuaranteedRestLayer)
                {
                    continue;
                }

                replaceableLayers.Add(layer);
                totalReplaceableNodes += layerNodeIds[layer].Length;
            }

            // 物理上不足 2 个中间可替换层时安全跳过，避免死循环或破坏保底 Rest / 首层 / Boss 约束
            if (replaceableLayers.Count < 2 || totalReplaceableNodes < 2)
            {
                return;
            }

            int maxIterations = totalReplaceableNodes * 2;
            for (int iter = 0; iter < maxIterations; iter++)
            {
                int bossMaskStates = ComputeBossReachableMaskStates(layerNodeIds, outgoingNodeIds, assignedTypes);
                bool missingEvent = (bossMaskStates & ((1 << MaskNone) | (1 << MaskReward))) != 0;
                bool missingReward = (bossMaskStates & ((1 << MaskNone) | (1 << MaskEvent))) != 0;

                if (!missingEvent && !missingReward)
                {
                    return;
                }

                bool repaired = false;
                if (missingEvent && missingReward)
                {
                    MapNodeType firstTarget = rng.NextInclusive(0, 1) == 0
                        ? MapNodeType.Event
                        : MapNodeType.Reward;
                    MapNodeType secondTarget = firstTarget == MapNodeType.Event
                        ? MapNodeType.Reward
                        : MapNodeType.Event;

                    repaired = TryRepairOneNodeForMissingType(
                            firstTarget,
                            replaceableLayers,
                            layerNodeIds,
                            incomingNodeIds,
                            outgoingNodeIds,
                            assignedTypes,
                            rng)
                        || TryRepairOneNodeForMissingType(
                            secondTarget,
                            replaceableLayers,
                            layerNodeIds,
                            incomingNodeIds,
                            outgoingNodeIds,
                            assignedTypes,
                            rng);
                }
                else
                {
                    MapNodeType targetType = missingEvent ? MapNodeType.Event : MapNodeType.Reward;
                    repaired = TryRepairOneNodeForMissingType(
                        targetType,
                        replaceableLayers,
                        layerNodeIds,
                        incomingNodeIds,
                        outgoingNodeIds,
                        assignedTypes,
                        rng);
                }

                if (!repaired)
                {
                    break;
                }
            }

            // 若在交错棋盘等极端构型中单点安全修补无法直接收敛，则执行双层分层兜底：
            // 选取两个不同的中间可替换层分别修补缺 Event 与缺 Reward 的路径节点，一次扫描必定收敛。
            int finalBossMaskStates = ComputeBossReachableMaskStates(layerNodeIds, outgoingNodeIds, assignedTypes);
            if (finalBossMaskStates != (1 << MaskBoth))
            {
                ApplyTwoLayerGuaranteedFallback(
                    replaceableLayers,
                    layerNodeIds,
                    incomingNodeIds,
                    outgoingNodeIds,
                    assignedTypes,
                    rng);
            }
        }

        private static int ComputeBossReachableMaskStates(
            string[][] layerNodeIds,
            Dictionary<string, List<string>> outgoingNodeIds,
            Dictionary<string, MapNodeType> assignedTypes)
        {
            int layerCount = layerNodeIds.Length;
            var reachableMasks = new Dictionary<string, int>(assignedTypes.Count, StringComparer.Ordinal);

            for (int col = 0; col < layerNodeIds[0].Length; col++)
            {
                string startId = layerNodeIds[0][col];
                int startMask = GetNodeMask(assignedTypes[startId]);
                reachableMasks[startId] = 1 << startMask;
            }

            for (int layer = 0; layer < layerCount - 1; layer++)
            {
                string[] currentLayer = layerNodeIds[layer];
                for (int col = 0; col < currentLayer.Length; col++)
                {
                    string fromId = currentLayer[col];
                    if (!reachableMasks.TryGetValue(fromId, out int fromStates) || fromStates == 0)
                    {
                        continue;
                    }

                    List<string> nextIds = outgoingNodeIds[fromId];
                    for (int n = 0; n < nextIds.Count; n++)
                    {
                        string toId = nextIds[n];
                        int toNodeMask = GetNodeMask(assignedTypes[toId]);
                        int propagated = 0;

                        for (int mask = 0; mask <= MaskBoth; mask++)
                        {
                            if (((fromStates >> mask) & 1) != 0)
                            {
                                propagated |= 1 << (mask | toNodeMask);
                            }
                        }

                        reachableMasks.TryGetValue(toId, out int existing);
                        reachableMasks[toId] = existing | propagated;
                    }
                }
            }

            string bossId = layerNodeIds[layerCount - 1][0];
            return reachableMasks.TryGetValue(bossId, out int bossStates) ? bossStates : 0;
        }

        private static bool TryRepairOneNodeForMissingType(
            MapNodeType targetType,
            List<int> replaceableLayers,
            string[][] layerNodeIds,
            Dictionary<string, List<string>> incomingNodeIds,
            Dictionary<string, List<string>> outgoingNodeIds,
            Dictionary<string, MapNodeType> assignedTypes,
            IRandomSource rng)
        {
            MapNodeType otherType = targetType == MapNodeType.Event
                ? MapNodeType.Reward
                : MapNodeType.Event;

            HashSet<string> nodesOnMissingPath = CollectNodesOnPathsAvoidingType(
                targetType,
                layerNodeIds,
                incomingNodeIds,
                outgoingNodeIds,
                assignedTypes);

            if (nodesOnMissingPath.Count == 0)
            {
                return false;
            }

            // Tier 1：优先修补既非 Event 也非 Reward 的中间节点（绝不破坏另一类保底节点，且不会引入连续 Elite/Shop）
            var tier1Candidates = new List<string>();
            var tier2RawCandidates = new List<string>();

            for (int i = 0; i < replaceableLayers.Count; i++)
            {
                string[] layerNodes = layerNodeIds[replaceableLayers[i]];
                for (int col = 0; col < layerNodes.Length; col++)
                {
                    string nodeId = layerNodes[col];
                    if (!nodesOnMissingPath.Contains(nodeId))
                    {
                        continue;
                    }

                    MapNodeType currentType = assignedTypes[nodeId];
                    if (currentType == targetType)
                    {
                        continue;
                    }

                    if (currentType != otherType)
                    {
                        tier1Candidates.Add(nodeId);
                    }
                    else
                    {
                        tier2RawCandidates.Add(nodeId);
                    }
                }
            }

            if (tier1Candidates.Count > 0)
            {
                int pickIndex = rng.NextInclusive(0, tier1Candidates.Count - 1);
                assignedTypes[tier1Candidates[pickIndex]] = targetType;
                return true;
            }

            // Tier 2：仅当缺口路径上全是另一类节点（如连续 Reward 缺 Event）时，筛选替换后不会使经过该节点的路径失去 otherType 的安全节点
            var tier2SafeCandidates = new List<string>();
            for (int i = 0; i < tier2RawCandidates.Count; i++)
            {
                string candidateId = tier2RawCandidates[i];
                assignedTypes[candidateId] = targetType;

                HashSet<string> missingOtherAfterSwap = CollectNodesOnPathsAvoidingType(
                    otherType,
                    layerNodeIds,
                    incomingNodeIds,
                    outgoingNodeIds,
                    assignedTypes);
                bool safeToOverwrite = !missingOtherAfterSwap.Contains(candidateId);

                assignedTypes[candidateId] = otherType;
                if (safeToOverwrite)
                {
                    tier2SafeCandidates.Add(candidateId);
                }
            }

            if (tier2SafeCandidates.Count > 0)
            {
                int pickIndex = rng.NextInclusive(0, tier2SafeCandidates.Count - 1);
                assignedTypes[tier2SafeCandidates[pickIndex]] = targetType;
                return true;
            }

            return false;
        }

        private static void ApplyTwoLayerGuaranteedFallback(
            List<int> replaceableLayers,
            string[][] layerNodeIds,
            Dictionary<string, List<string>> incomingNodeIds,
            Dictionary<string, List<string>> outgoingNodeIds,
            Dictionary<string, MapNodeType> assignedTypes,
            IRandomSource rng)
        {
            int eventLayer = PickBestLayerForType(replaceableLayers, -1, MapNodeType.Event, layerNodeIds, assignedTypes, rng);
            int rewardLayer = PickBestLayerForType(replaceableLayers, eventLayer, MapNodeType.Reward, layerNodeIds, assignedTypes, rng);

            string[] eventLayerNodes = layerNodeIds[eventLayer];
            string[] rewardLayerNodes = layerNodeIds[rewardLayer];
            int maxPasses = eventLayerNodes.Length + rewardLayerNodes.Length + 1;

            // eventLayer 仅单调增补 Event、rewardLayer 仅单调增补 Reward，两层互不重叠，
            // 每轮至少翻转 1 个节点，最多 |eventLayer| + |rewardLayer| 轮必然 100% 收敛且改动极小。
            for (int pass = 0; pass < maxPasses; pass++)
            {
                int states = ComputeBossReachableMaskStates(layerNodeIds, outgoingNodeIds, assignedTypes);
                if (states == (1 << MaskBoth))
                {
                    return;
                }

                HashSet<string> missingEventNodes = CollectNodesOnPathsAvoidingType(
                    MapNodeType.Event,
                    layerNodeIds,
                    incomingNodeIds,
                    outgoingNodeIds,
                    assignedTypes);
                for (int col = 0; col < eventLayerNodes.Length; col++)
                {
                    string nodeId = eventLayerNodes[col];
                    if (missingEventNodes.Contains(nodeId))
                    {
                        assignedTypes[nodeId] = MapNodeType.Event;
                    }
                }

                HashSet<string> missingRewardNodes = CollectNodesOnPathsAvoidingType(
                    MapNodeType.Reward,
                    layerNodeIds,
                    incomingNodeIds,
                    outgoingNodeIds,
                    assignedTypes);
                for (int col = 0; col < rewardLayerNodes.Length; col++)
                {
                    string nodeId = rewardLayerNodes[col];
                    if (missingRewardNodes.Contains(nodeId))
                    {
                        assignedTypes[nodeId] = MapNodeType.Reward;
                    }
                }
            }
        }

        private static int PickBestLayerForType(
            List<int> replaceableLayers,
            int excludedLayer,
            MapNodeType preferredType,
            string[][] layerNodeIds,
            Dictionary<string, MapNodeType> assignedTypes,
            IRandomSource rng)
        {
            int bestCount = -1;
            var bestLayers = new List<int>(replaceableLayers.Count);

            for (int i = 0; i < replaceableLayers.Count; i++)
            {
                int layer = replaceableLayers[i];
                if (layer == excludedLayer)
                {
                    continue;
                }

                int existingCount = 0;
                string[] nodes = layerNodeIds[layer];
                for (int col = 0; col < nodes.Length; col++)
                {
                    if (assignedTypes[nodes[col]] == preferredType)
                    {
                        existingCount++;
                    }
                }

                if (existingCount > bestCount)
                {
                    bestCount = existingCount;
                    bestLayers.Clear();
                    bestLayers.Add(layer);
                }
                else if (existingCount == bestCount)
                {
                    bestLayers.Add(layer);
                }
            }

            return bestLayers[rng.NextInclusive(0, bestLayers.Count - 1)];
        }

        private static HashSet<string> CollectNodesOnPathsAvoidingType(
            MapNodeType avoidedType,
            string[][] layerNodeIds,
            Dictionary<string, List<string>> incomingNodeIds,
            Dictionary<string, List<string>> outgoingNodeIds,
            Dictionary<string, MapNodeType> assignedTypes)
        {
            int layerCount = layerNodeIds.Length;
            var reachFromStart = new HashSet<string>(StringComparer.Ordinal);

            for (int col = 0; col < layerNodeIds[0].Length; col++)
            {
                string startId = layerNodeIds[0][col];
                if (assignedTypes[startId] != avoidedType)
                {
                    reachFromStart.Add(startId);
                }
            }

            for (int layer = 0; layer < layerCount - 1; layer++)
            {
                string[] currentLayer = layerNodeIds[layer];
                for (int col = 0; col < currentLayer.Length; col++)
                {
                    string fromId = currentLayer[col];
                    if (!reachFromStart.Contains(fromId))
                    {
                        continue;
                    }

                    List<string> nextIds = outgoingNodeIds[fromId];
                    for (int n = 0; n < nextIds.Count; n++)
                    {
                        string toId = nextIds[n];
                        if (assignedTypes[toId] != avoidedType)
                        {
                            reachFromStart.Add(toId);
                        }
                    }
                }
            }

            string bossId = layerNodeIds[layerCount - 1][0];
            if (!reachFromStart.Contains(bossId))
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            var reachToBoss = new HashSet<string>(StringComparer.Ordinal) { bossId };
            for (int layer = layerCount - 1; layer >= 1; layer--)
            {
                string[] currentLayer = layerNodeIds[layer];
                for (int col = 0; col < currentLayer.Length; col++)
                {
                    string toId = currentLayer[col];
                    if (!reachToBoss.Contains(toId))
                    {
                        continue;
                    }

                    List<string> prevIds = incomingNodeIds[toId];
                    for (int p = 0; p < prevIds.Count; p++)
                    {
                        string fromId = prevIds[p];
                        if (assignedTypes[fromId] != avoidedType)
                        {
                            reachToBoss.Add(fromId);
                        }
                    }
                }
            }

            reachFromStart.IntersectWith(reachToBoss);
            return reachFromStart;
        }

        private static int GetNodeMask(MapNodeType nodeType)
        {
            if (nodeType == MapNodeType.Event)
            {
                return MaskEvent;
            }

            if (nodeType == MapNodeType.Reward)
            {
                return MaskReward;
            }

            return MaskNone;
        }

        private static void ValidateConfig(IMapConfig cfg)
        {
            if (cfg.LayerCount < MapConfig.MinSupportedLayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(cfg),
                    cfg.LayerCount,
                    $"LayerCount must be >= {MapConfig.MinSupportedLayerCount}.");
            }

            if (cfg.MinNodesPerLayer < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(cfg),
                    cfg.MinNodesPerLayer,
                    "MinNodesPerLayer must be >= 1.");
            }

            if (cfg.MaxNodesPerLayer < cfg.MinNodesPerLayer)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(cfg),
                    cfg.MaxNodesPerLayer,
                    "MaxNodesPerLayer must be >= MinNodesPerLayer.");
            }

            if (cfg.BattleWeight < 0
                || cfg.EliteWeight < 0
                || cfg.EventWeight < 0
                || cfg.RestWeight < 0
                || cfg.ShopWeight < 0
                || cfg.RewardWeight < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cfg), "Node type weights must be >= 0.");
            }

            long totalWeight = (long)cfg.BattleWeight
                + cfg.EliteWeight
                + cfg.EventWeight
                + cfg.RestWeight
                + cfg.ShopWeight
                + cfg.RewardWeight;

            if (totalWeight <= 0)
            {
                throw new ArgumentException("At least one node type weight must be positive.", nameof(cfg));
            }
        }
    }
}
