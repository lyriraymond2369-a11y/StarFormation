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
    /// 保证同 Seed 同配置输出完全一致、首层到 Boss 全连通无孤岛、边不交叉且严格前向推进，
    /// 并按配置执行首层固定 Battle、倒数第二层保底 Rest、禁止连续 Elite/Shop 等约束。
    /// </summary>
    public sealed class RunMapGenerator : IRunMapGenerator
    {
        private const int ExtraBranchChancePercent = 55;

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

            // 1. 决定每层节点数量与槽位 ID / 归一化坐标
            var layerNodeIds = new string[layerCount][];
            var layerNormalizedX = new float[layerCount][];

            for (int layer = 0; layer < layerCount; layer++)
            {
                int count = layer == layerCount - 1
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
            for (int layer = 0; layer < layerCount; layer++)
            {
                for (int col = 0; col < layerNodeIds[layer].Length; col++)
                {
                    incomingNodeIds[layerNodeIds[layer][col]] = new List<string>();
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
                }
            }

            // 3. 逐层按约束与权重分配节点类型与确定性 BattleSeed
            var assignedTypes = new Dictionary<string, MapNodeType>(StringComparer.Ordinal);
            var allNodes = new List<MapNodeData>();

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
                    int battleSeed = rng.NextInclusive(1, int.MaxValue);

                    allNodes.Add(new MapNodeData(
                        nodeId: nodeId,
                        layerIndex: layer,
                        columnIndex: col,
                        normalizedX: layerNormalizedX[layer][col],
                        nodeType: nodeType,
                        battleSeed: battleSeed));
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

            var candidates = new List<WeightedCandidate>(5);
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
                || cfg.ShopWeight < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cfg), "Node type weights must be >= 0.");
            }

            long totalWeight = (long)cfg.BattleWeight
                + cfg.EliteWeight
                + cfg.EventWeight
                + cfg.RestWeight
                + cfg.ShopWeight;

            if (totalWeight <= 0)
            {
                throw new ArgumentException("At least one node type weight must be positive.", nameof(cfg));
            }
        }
    }
}
