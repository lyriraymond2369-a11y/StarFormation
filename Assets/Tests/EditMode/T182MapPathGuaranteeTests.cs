using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Reward;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T18.2 EditMode 验收测试：
    /// 1) MapNodeType 枚举兼容（0..5 原值不变，Reward=6）；
    /// 2) 单起点首层固定单节点且为 Battle；
    /// 3) 同 seed 生成节点类型 / 坐标 / 连边 / BattleSeed 完全确定；
    /// 4) 独立 DFS 遍历全部起点到 Boss 路径，验证 100% 路径至少经过 1 个 Event 与 1 个 Reward，
    ///    同时保持无交叉边、无孤岛、保底 Rest、无连续 Elite/Shop；
    /// 5) 层数过浅（2/3/4 层）不死循环不抛异常；Reward 权重为 0 时开启保底仍补出 Reward；
    /// 6) Reward 节点桥接：GameSessionPresenter 直接发放奖励且领取/跳过后推进节点状态；
    /// 7) StarGrid.Core 纯净度（noEngineReferences / 无 UnityEngine 引用）。
    /// </summary>
    [TestFixture]
    public class T182MapPathGuaranteeTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        // ==================================================================
        // 通用辅助
        // ==================================================================

        private static RunMapData Generate(IMapConfig config)
        {
            return new RunMapGenerator().Generate(config);
        }

        private static string SnapshotMap(IRunMapData map)
        {
            var sb = new StringBuilder();
            sb.Append("layers=").Append(map.LayerCount)
                .Append(";boss=").Append(map.BossNodeId).Append('\n');

            for (int i = 0; i < map.Nodes.Count; i++)
            {
                MapNodeData node = map.Nodes[i];
                sb.Append(node.NodeId).Append('|')
                    .Append(node.LayerIndex).Append('|')
                    .Append(node.ColumnIndex).Append('|')
                    .Append(node.NormalizedX.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append((int)node.NodeType).Append('|')
                    .Append(node.BattleSeed).Append('\n');
            }

            sb.Append("edges=");
            for (int i = 0; i < map.Edges.Count; i++)
            {
                sb.Append(map.Edges[i].FromNodeId).Append('>').Append(map.Edges[i].ToNodeId).Append(',');
            }

            return sb.ToString();
        }

        private static int CountReplaceableLayers(IMapConfig cfg)
        {
            int count = 0;
            for (int layer = 1; layer <= cfg.LayerCount - 2; layer++)
            {
                bool isGuaranteedRestLayer = layer == cfg.LayerCount - 2
                    && cfg.LayerCount >= 3
                    && cfg.GuaranteeRestBeforeBoss;
                if (isGuaranteedRestLayer)
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        private static void AssertLayerAll(IRunMapData map, int layerIndex, MapNodeType expectedType)
        {
            IReadOnlyList<MapNodeData> nodes = map.GetLayerNodes(layerIndex);
            Assert.Greater(nodes.Count, 0, $"Layer {layerIndex} should not be empty.");
            for (int i = 0; i < nodes.Count; i++)
            {
                Assert.AreEqual(
                    expectedType,
                    nodes[i].NodeType,
                    $"Layer {layerIndex} node {nodes[i].NodeId} expected {expectedType} but got {nodes[i].NodeType}.");
            }
        }

        private static void AssertNoConsecutiveType(IRunMapData map, MapNodeType forbiddenType)
        {
            for (int i = 0; i < map.Edges.Count; i++)
            {
                MapEdge edge = map.Edges[i];
                MapNodeData from = map.GetNode(edge.FromNodeId);
                MapNodeData to = map.GetNode(edge.ToNodeId);
                Assert.IsFalse(
                    from.NodeType == forbiddenType && to.NodeType == forbiddenType,
                    $"Consecutive {forbiddenType} edge detected: {edge}.");
            }
        }

        /// <summary>
        /// 与生成器实现完全独立的拓扑合法性校验：
        /// 单起点/唯一 Boss、分层数量、归一化坐标公式、严格前向边、无交叉边、无孤岛、保底 Rest、无连续 Elite/Shop。
        /// </summary>
        private static void AssertTopologyValid(IRunMapData map, IMapConfig cfg, string context)
        {
            Assert.IsNotNull(map, context);
            Assert.AreEqual(cfg.LayerCount, map.LayerCount, context);
            Assert.IsFalse(string.IsNullOrWhiteSpace(map.BossNodeId), context);

            var nodeById = new Dictionary<string, MapNodeData>(StringComparer.Ordinal);
            for (int i = 0; i < map.Nodes.Count; i++)
            {
                MapNodeData node = map.Nodes[i];
                Assert.IsNotNull(node, context);
                Assert.IsTrue(nodeById.TryAdd(node.NodeId, node), $"{context}: duplicate node id '{node.NodeId}'.");
                Assert.That(node.LayerIndex, Is.InRange(0, map.LayerCount - 1), context);
                Assert.GreaterOrEqual(node.ColumnIndex, 0, context);
                Assert.IsTrue(
                    Enum.IsDefined(typeof(MapNodeType), node.NodeType),
                    $"{context}: undefined node type {(int)node.NodeType} on {node.NodeId}.");
                Assert.GreaterOrEqual(node.BattleSeed, 1, $"{context}: BattleSeed of {node.NodeId} must be >= 1.");
            }

            for (int layer = 0; layer < map.LayerCount; layer++)
            {
                IReadOnlyList<MapNodeData> layerNodes = map.GetLayerNodes(layer);
                Assert.Greater(layerNodes.Count, 0, $"{context}: layer {layer} is empty.");

                if (layer == 0)
                {
                    Assert.AreEqual(1, layerNodes.Count, $"{context}: first layer must contain exactly one start node.");
                    Assert.AreEqual("L0_N0", layerNodes[0].NodeId, context);
                }
                else if (layer == map.LayerCount - 1)
                {
                    Assert.AreEqual(1, layerNodes.Count, $"{context}: last layer must contain exactly one Boss node.");
                    Assert.AreEqual(MapNodeType.Boss, layerNodes[0].NodeType, context);
                    Assert.AreEqual(map.BossNodeId, layerNodes[0].NodeId, context);
                    Assert.AreEqual($"L{layer}_BOSS", layerNodes[0].NodeId, context);
                }
                else
                {
                    Assert.That(
                        layerNodes.Count,
                        Is.InRange(cfg.MinNodesPerLayer, cfg.MaxNodesPerLayer),
                        $"{context}: layer {layer} node count out of [min, max].");
                }

                for (int col = 0; col < layerNodes.Count; col++)
                {
                    MapNodeData node = layerNodes[col];
                    Assert.AreEqual(layer, node.LayerIndex, context);
                    Assert.AreEqual(col, node.ColumnIndex, $"{context}: layer {layer} must be ordered by ColumnIndex.");
                    float expectedX = layerNodes.Count == 1
                        ? 0.5f
                        : (col + 0.5f) / layerNodes.Count;
                    Assert.AreEqual(
                        expectedX,
                        node.NormalizedX,
                        1e-5f,
                        $"{context}: normalizedX formula mismatch on {node.NodeId}.");
                }
            }

            // 显式类型约束
            if (cfg.ForceFirstLayerBattle)
            {
                AssertLayerAll(map, 0, MapNodeType.Battle);
            }

            if (cfg.GuaranteeRestBeforeBoss && map.LayerCount >= 3)
            {
                AssertLayerAll(map, map.LayerCount - 2, MapNodeType.Rest);
            }

            // 边：严格前向 +1 层、无重复、无自环
            var edgeSet = new HashSet<MapEdge>();
            var outgoing = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var incoming = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string id in nodeById.Keys)
            {
                outgoing[id] = new List<string>();
                incoming[id] = new List<string>();
            }

            for (int i = 0; i < map.Edges.Count; i++)
            {
                MapEdge edge = map.Edges[i];
                Assert.IsNotNull(edge, context);
                Assert.IsTrue(nodeById.ContainsKey(edge.FromNodeId), $"{context}: unknown from node '{edge.FromNodeId}'.");
                Assert.IsTrue(nodeById.ContainsKey(edge.ToNodeId), $"{context}: unknown to node '{edge.ToNodeId}'.");
                Assert.AreNotEqual(edge.FromNodeId, edge.ToNodeId, context);
                Assert.AreEqual(
                    nodeById[edge.FromNodeId].LayerIndex + 1,
                    nodeById[edge.ToNodeId].LayerIndex,
                    $"{context}: edge {edge} must advance exactly one layer.");
                Assert.IsTrue(edgeSet.Add(edge), $"{context}: duplicate edge {edge}.");
                Assert.IsTrue(map.HasEdge(edge.FromNodeId, edge.ToNodeId), context);
                outgoing[edge.FromNodeId].Add(edge.ToNodeId);
                incoming[edge.ToNodeId].Add(edge.FromNodeId);
            }

            foreach (KeyValuePair<string, MapNodeData> kvp in nodeById)
            {
                MapNodeData node = kvp.Value;
                if (node.LayerIndex < map.LayerCount - 1)
                {
                    Assert.GreaterOrEqual(
                        outgoing[node.NodeId].Count,
                        1,
                        $"{context}: non-boss node {node.NodeId} must have at least 1 outgoing edge.");
                }

                if (node.LayerIndex > 0)
                {
                    Assert.GreaterOrEqual(
                        incoming[node.NodeId].Count,
                        1,
                        $"{context}: non-start node {node.NodeId} must have at least 1 incoming edge.");
                }
            }

            // 同层相邻层无交叉边
            for (int layer = 0; layer < map.LayerCount - 1; layer++)
            {
                var pairs = new List<(int fromCol, int toCol)>();
                for (int i = 0; i < map.Edges.Count; i++)
                {
                    MapNodeData from = nodeById[map.Edges[i].FromNodeId];
                    if (from.LayerIndex != layer)
                    {
                        continue;
                    }

                    MapNodeData to = nodeById[map.Edges[i].ToNodeId];
                    pairs.Add((from.ColumnIndex, to.ColumnIndex));
                }

                for (int i = 0; i < pairs.Count; i++)
                {
                    for (int j = i + 1; j < pairs.Count; j++)
                    {
                        if (pairs[i].fromCol < pairs[j].fromCol)
                        {
                            Assert.LessOrEqual(
                                pairs[i].toCol,
                                pairs[j].toCol,
                                $"{context}: crossing edges detected between layer {layer} and {layer + 1}.");
                        }
                        else if (pairs[j].fromCol < pairs[i].fromCol)
                        {
                            Assert.LessOrEqual(
                                pairs[j].toCol,
                                pairs[i].toCol,
                                $"{context}: crossing edges detected between layer {layer} and {layer + 1}.");
                        }
                    }
                }
            }

            // 所有节点从起点可达（无孤岛）
            var reachableFromStart = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            foreach (MapNodeData start in map.GetStartNodes())
            {
                Assert.IsTrue(reachableFromStart.Add(start.NodeId), $"{context}: duplicate start node {start.NodeId}.");
                queue.Enqueue(start.NodeId);
            }

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                IReadOnlyList<string> next = map.GetNextNodeIds(current);
                for (int i = 0; i < next.Count; i++)
                {
                    if (reachableFromStart.Add(next[i]))
                    {
                        queue.Enqueue(next[i]);
                    }
                }
            }

            Assert.AreEqual(
                map.Nodes.Count,
                reachableFromStart.Count,
                $"{context}: every node must be reachable from the start layer.");

            // 所有节点可到达唯一 Boss
            var canReachBoss = new HashSet<string>(StringComparer.Ordinal);
            queue.Clear();
            canReachBoss.Add(map.BossNodeId);
            queue.Enqueue(map.BossNodeId);
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                IReadOnlyList<string> previous = map.GetPreviousNodeIds(current);
                for (int i = 0; i < previous.Count; i++)
                {
                    if (canReachBoss.Add(previous[i]))
                    {
                        queue.Enqueue(previous[i]);
                    }
                }
            }

            Assert.AreEqual(
                map.Nodes.Count,
                canReachBoss.Count,
                $"{context}: every node must be able to reach the unique Boss.");

            if (cfg.ForbidConsecutiveElite)
            {
                AssertNoConsecutiveType(map, MapNodeType.Elite);
            }

            if (cfg.ForbidConsecutiveShop)
            {
                AssertNoConsecutiveType(map, MapNodeType.Shop);
            }
        }

        /// <summary>
        /// 独立 DFS 枚举所有从起点到 Boss 的完整路径（每层恰好经过 1 个节点）。
        /// </summary>
        private static List<List<string>> EnumerateAllStartToBossPaths(IRunMapData map)
        {
            var paths = new List<List<string>>();
            var stack = new List<string>();

            void Dfs(string nodeId)
            {
                stack.Add(nodeId);
                MapNodeData node = map.GetNode(nodeId);
                if (node.LayerIndex == map.LayerCount - 1)
                {
                    paths.Add(new List<string>(stack));
                }
                else
                {
                    IReadOnlyList<string> next = map.GetNextNodeIds(nodeId);
                    for (int i = 0; i < next.Count; i++)
                    {
                        Dfs(next[i]);
                    }
                }

                stack.RemoveAt(stack.Count - 1);
            }

            IReadOnlyList<MapNodeData> starts = map.GetStartNodes();
            for (int i = 0; i < starts.Count; i++)
            {
                Dfs(starts[i].NodeId);
            }

            return paths;
        }

        private static void AssertEveryPathContainsBothEventAndReward(IRunMapData map, string context)
        {
            IReadOnlyList<MapNodeData> starts = map.GetStartNodes();
            List<List<string>> paths = EnumerateAllStartToBossPaths(map);
            Assert.Greater(paths.Count, 0, $"{context}: map must have at least one start-to-boss path.");

            bool anyEvent = false;
            bool anyReward = false;

            for (int p = 0; p < paths.Count; p++)
            {
                List<string> path = paths[p];
                Assert.AreEqual(map.LayerCount, path.Count, $"{context}: path length must equal LayerCount.");
                Assert.AreEqual(starts[0].NodeId, path[0], $"{context}: path must start at {starts[0].NodeId}.");
                Assert.AreEqual(map.BossNodeId, path[path.Count - 1], $"{context}: path must end at Boss.");

                int eventCount = 0;
                int rewardCount = 0;
                for (int i = 0; i < path.Count; i++)
                {
                    MapNodeData node = map.GetNode(path[i]);
                    Assert.AreEqual(i, node.LayerIndex, $"{context}: path must visit one node per layer in order.");
                    if (node.NodeType == MapNodeType.Event)
                    {
                        eventCount++;
                    }
                    else if (node.NodeType == MapNodeType.Reward)
                    {
                        rewardCount++;
                    }
                }

                anyEvent |= eventCount > 0;
                anyReward |= rewardCount > 0;

                Assert.GreaterOrEqual(
                    eventCount,
                    1,
                    $"{context}: path [{string.Join(" -> ", path)}] must contain at least 1 Event node.");
                Assert.GreaterOrEqual(
                    rewardCount,
                    1,
                    $"{context}: path [{string.Join(" -> ", path)}] must contain at least 1 Reward node.");
            }

            Assert.IsTrue(anyEvent, $"{context}: map must contain at least one Event node.");
            Assert.IsTrue(anyReward, $"{context}: map must contain at least one Reward node.");
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            return (T)field.GetValue(target);
        }

        private static object InvokePrivate(object target, string methodName, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(methodName, PrivateInstance);
            Assert.IsNotNull(method, "Missing private method: " + methodName);
            return method.Invoke(target, args);
        }

        private static NodeMapPageView CreateNodeMapView()
        {
            var go = new GameObject("T182_NodeMapPageView_TestHost", typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(NodeMapPageView.ReferenceWidth, NodeMapPageView.ReferenceHeight);

            NodeMapPageView view = go.AddComponent<NodeMapPageView>();
            view.InitializeIfNeeded();
            return view;
        }

        private static GameSessionPresenter CreatePresenter(out GameObject host)
        {
            host = new GameObject("T182_GameSessionPresenter_TestHost");
            MainBattleView mainView = host.AddComponent<MainBattleView>();
            var presenter = host.AddComponent<GameSessionPresenter>();
            SetPrivateField(presenter, "mainBattleView", mainView);
            return presenter;
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        private static MapConfig CreateSingleRewardLayerConfig(int seed)
        {
            return new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: seed,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 100,
                guaranteeEventAndRewardOnEveryPath: false);
        }

        // ==================================================================
        // Part 1: 枚举兼容与生成器确定性 / 单起点
        // ==================================================================

        [Test]
        public void MapNodeType_EnumValues_KeepLegacyIndices_AndAppendRewardSix()
        {
            Assert.AreEqual(0, (int)MapNodeType.Battle);
            Assert.AreEqual(1, (int)MapNodeType.Elite);
            Assert.AreEqual(2, (int)MapNodeType.Event);
            Assert.AreEqual(3, (int)MapNodeType.Rest);
            Assert.AreEqual(4, (int)MapNodeType.Shop);
            Assert.AreEqual(5, (int)MapNodeType.Boss);
            Assert.AreEqual(6, (int)MapNodeType.Reward);

            Array values = Enum.GetValues(typeof(MapNodeType));
            Assert.AreEqual(7, values.Length, "Legacy 0..5 must remain unchanged and Reward must be appended as 6.");

            Assert.IsFalse(new MapNodeData("N", 0, 0, 0.5f, MapNodeType.Reward, 1).IsCombatNode);
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Battle));
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Elite));
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Boss));
            Assert.IsFalse(RunMapController.IsCombatNode(MapNodeType.Reward));
            Assert.Throws<ArgumentException>(() => { new MapBattleLaunchContext("N", MapNodeType.Reward, 0, 3, 1, 1); });
        }

        [Test]
        public void Generator_SingleStartNode_IsBattle_WhenForceFirstLayerBattleEnabled()
        {
            for (int seed = 1; seed <= 60; seed++)
            {
                MapConfig cfg = MapConfig.Default.WithSeed(seed);
                RunMapData map = Generate(cfg);
                string context = $"seed={seed}";

                IReadOnlyList<MapNodeData> startLayer = map.GetLayerNodes(0);
                Assert.AreEqual(1, startLayer.Count, $"{context}: first layer must contain exactly one start node.");
                Assert.AreEqual("L0_N0", startLayer[0].NodeId, context);
                Assert.AreEqual(MapNodeType.Battle, startLayer[0].NodeType, context);
                Assert.AreEqual(0.5f, startLayer[0].NormalizedX, 1e-6f, context);
                Assert.AreEqual(MapNodeType.Boss, map.GetLayerNodes(map.LayerCount - 1)[0].NodeType, context);
                Assert.AreEqual(1, map.GetStartNodes().Count, context);
                Assert.AreEqual("L0_N0", map.GetStartNodes()[0].NodeId, context);

                IReadOnlyList<MapNodeData> layerOneNodes = map.GetLayerNodes(1);
                for (int i = 0; i < layerOneNodes.Count; i++)
                {
                    Assert.IsTrue(
                        map.HasEdge("L0_N0", layerOneNodes[i].NodeId),
                        $"{context}: single start node must connect to every layer 1 node ({layerOneNodes[i].NodeId}).");
                }

                AssertTopologyValid(map, cfg, context);
            }

            // 即使关闭 ForceFirstLayerBattle，首层仍必须保持单一起点与 0.5 归一化坐标。
            for (int seed = 1; seed <= 20; seed++)
            {
                MapConfig cfg = new MapConfig(seed: seed, forceFirstLayerBattle: false);
                RunMapData map = Generate(cfg);
                Assert.AreEqual(1, map.GetLayerNodes(0).Count, $"seed={seed}: single start node regardless of Battle flag.");
                Assert.AreEqual("L0_N0", map.GetLayerNodes(0)[0].NodeId);
                Assert.AreEqual(0.5f, map.GetLayerNodes(0)[0].NormalizedX, 1e-6f);
                AssertTopologyValid(map, cfg, $"unforced seed={seed}");
            }
        }

        [Test]
        public void Generator_SameSeed_ProducesIdenticalTypesCoordinatesEdgesAndBattleSeeds()
        {
            var configs = new List<IMapConfig>
            {
                MapConfig.Default,
                MapConfig.Default.WithSeed(20261224),
                new MapConfig(layerCount: 7, minNodesPerLayer: 2, maxNodesPerLayer: 4, seed: 13579),
                new MapConfig(layerCount: 4, minNodesPerLayer: 2, maxNodesPerLayer: 3, seed: 24680, guaranteeRestBeforeBoss: false),
                new MapConfig(layerCount: 6, minNodesPerLayer: 2, maxNodesPerLayer: 4, seed: 31415, rewardWeight: 0)
            };

            for (int c = 0; c < configs.Count; c++)
            {
                IMapConfig cfg = configs[c];
                RunMapData first = Generate(cfg);
                RunMapData second = new RunMapGenerator().Generate(cfg);
                string context = $"config#{c} seed={cfg.Seed}";

                Assert.AreEqual(cfg.Seed, first.Seed, context);
                Assert.AreEqual(SnapshotMap(first), SnapshotMap(second), $"{context}: same seed must reproduce identical map.");

                // 逐字段显式核对节点类型、坐标与 BattleSeed
                Assert.AreEqual(first.Nodes.Count, second.Nodes.Count, context);
                for (int i = 0; i < first.Nodes.Count; i++)
                {
                    MapNodeData a = first.Nodes[i];
                    MapNodeData b = second.Nodes[i];
                    Assert.AreEqual(a.NodeId, b.NodeId, context);
                    Assert.AreEqual(a.LayerIndex, b.LayerIndex, context);
                    Assert.AreEqual(a.ColumnIndex, b.ColumnIndex, context);
                    Assert.AreEqual(a.NormalizedX, b.NormalizedX, 0f, context);
                    Assert.AreEqual(a.NodeType, b.NodeType, context);
                    Assert.AreEqual(a.BattleSeed, b.BattleSeed, context);
                }

                Assert.AreEqual(first.Edges.Count, second.Edges.Count, context);
                for (int i = 0; i < first.Edges.Count; i++)
                {
                    Assert.AreEqual(first.Edges[i], second.Edges[i], context);
                }

                // 标记为无保底且权重为 0 的配置应保持确定且不生成 Reward 节点
                AssertTopologyValid(first, cfg, context);
                if (cfg.RewardWeight == 0 && !cfg.GuaranteeEventAndRewardOnEveryPath)
                {
                    Assert.IsFalse(
                        first.Nodes.Any(n => n.NodeType == MapNodeType.Reward),
                        $"{context}: zero RewardWeight without guarantee must not produce Reward nodes.");
                }
            }
        }

        // ==================================================================
        // Part 2: 全路径必经 Event & Reward 核心校验
        // ==================================================================

        [Test]
        public void Generator_GuaranteeEventAndReward_EveryPathAcrossManySeeds()
        {
            const int seedCount = 80;
            for (int seed = 1; seed <= seedCount; seed++)
            {
                MapConfig cfg = MapConfig.Default.WithSeed(seed);
                string context = $"seed={seed}";
                RunMapData map = Generate(cfg);

                AssertTopologyValid(map, cfg, context);
                AssertEveryPathContainsBothEventAndReward(map, context);
            }
        }

        [Test]
        public void Generator_GuaranteeEventAndReward_HonoredAcrossAlternateMapSizes()
        {
            var shapes = new (int layerCount, int min, int max, bool guaranteeRest)[]
            {
                (4, 2, 3, false),
                (5, 2, 4, true),
                (5, 2, 3, false),
                (7, 2, 4, true),
                (6, 1, 1, true)
            };

            for (int s = 0; s < shapes.Length; s++)
            {
                (int layerCount, int min, int max, bool guaranteeRest) = shapes[s];
                for (int seed = 1; seed <= 20; seed++)
                {
                    var cfg = new MapConfig(
                        layerCount: layerCount,
                        minNodesPerLayer: min,
                        maxNodesPerLayer: max,
                        seed: seed,
                        forceFirstLayerBattle: true,
                        guaranteeRestBeforeBoss: guaranteeRest,
                        forbidConsecutiveElite: true,
                        forbidConsecutiveShop: true,
                        guaranteeEventAndRewardOnEveryPath: true);

                    string context = $"shape#{s} L={layerCount} seed={seed}";
                    RunMapData map = Generate(cfg);
                    AssertTopologyValid(map, cfg, context);

                    int replaceable = CountReplaceableLayers(cfg);
                    if (cfg.GuaranteeEventAndRewardOnEveryPath && replaceable >= 2)
                    {
                        AssertEveryPathContainsBothEventAndReward(map, context);
                    }
                }
            }
        }

        [Test]
        public void Generator_GuaranteeEventAndReward_IsSkippedSafely_ForShallowLayers()
        {
            int[] layerCounts = { 2, 3, 4 };
            bool[] restGuarantees = { false, true };
            var sizes = new (int min, int max)[]
            {
                (1, 1),
                (1, 3),
                (2, 4)
            };

            foreach (int layerCount in layerCounts)
            {
                foreach (bool guaranteeRest in restGuarantees)
                {
                    foreach ((int min, int max) in sizes)
                    {
                        for (int seed = 1; seed <= 10; seed++)
                        {
                            var cfg = new MapConfig(
                                layerCount: layerCount,
                                minNodesPerLayer: min,
                                maxNodesPerLayer: max,
                                seed: seed,
                                forceFirstLayerBattle: true,
                                guaranteeRestBeforeBoss: guaranteeRest,
                                forbidConsecutiveElite: true,
                                forbidConsecutiveShop: true,
                                guaranteeEventAndRewardOnEveryPath: true);

                            string context = $"L={layerCount} rest={guaranteeRest} min={min} max={max} seed={seed}";
                            RunMapData map = Generate(cfg);
                            AssertTopologyValid(map, cfg, context);
                            Assert.AreEqual(1, map.GetLayerNodes(0).Count, context);
                            Assert.AreEqual("L0_N0", map.GetLayerNodes(0)[0].NodeId, context);
                            Assert.AreEqual(1, map.GetLayerNodes(layerCount - 1).Count, context);
                            Assert.AreEqual(MapNodeType.Boss, map.GetLayerNodes(layerCount - 1)[0].NodeType, context);

                            int replaceable = CountReplaceableLayers(cfg);
                            if (replaceable >= 2)
                            {
                                AssertEveryPathContainsBothEventAndReward(map, context);
                            }
                        }
                    }
                }
            }
        }

        [Test]
        public void Generator_ZeroRewardWeight_WithGuaranteeEnabled_StillGuaranteesRewardOnEveryPath()
        {
            for (int seed = 1; seed <= 40; seed++)
            {
                var cfg = new MapConfig(
                    layerCount: 6,
                    minNodesPerLayer: 2,
                    maxNodesPerLayer: 4,
                    seed: seed,
                    rewardWeight: 0,
                    guaranteeEventAndRewardOnEveryPath: true);

                string context = $"rewardWeight=0 seed={seed}";
                RunMapData map = Generate(cfg);
                AssertTopologyValid(map, cfg, context);
                AssertEveryPathContainsBothEventAndReward(map, context);
                Assert.IsTrue(
                    map.Nodes.Any(n => n.NodeType == MapNodeType.Reward),
                    $"{context}: guarantee must inject Reward nodes even when RewardWeight is 0.");
            }
        }

        [Test]
        public void Generator_ZeroEventAndRewardWeights_WithGuaranteeEnabled_InjectsBothOnEveryPath()
        {
            for (int seed = 1; seed <= 20; seed++)
            {
                var cfg = new MapConfig(
                    layerCount: 6,
                    minNodesPerLayer: 2,
                    maxNodesPerLayer: 4,
                    seed: seed,
                    eventWeight: 0,
                    rewardWeight: 0,
                    guaranteeEventAndRewardOnEveryPath: true);

                string context = $"event=0 reward=0 seed={seed}";
                RunMapData map = Generate(cfg);
                AssertTopologyValid(map, cfg, context);
                AssertEveryPathContainsBothEventAndReward(map, context);
            }
        }

        [Test]
        public void Generator_ZeroRewardWeight_WithoutGuarantee_ProducesNoRewardNodes()
        {
            for (int seed = 1; seed <= 20; seed++)
            {
                var cfg = new MapConfig(
                    layerCount: 6,
                    minNodesPerLayer: 2,
                    maxNodesPerLayer: 4,
                    seed: seed,
                    rewardWeight: 0,
                    guaranteeEventAndRewardOnEveryPath: false);

                string context = $"rewardWeight=0 unguaranteed seed={seed}";
                RunMapData map = Generate(cfg);
                AssertTopologyValid(map, cfg, context);
                Assert.IsFalse(
                    map.Nodes.Any(n => n.NodeType == MapNodeType.Reward),
                    $"{context}: zero RewardWeight without guarantee must not produce Reward nodes.");
            }
        }

        // ==================================================================
        // Part 3: Reward 节点桥接（Presenter）
        // ==================================================================

        [Test]
        public void Presenter_RewardNode_EntersWithoutCombat_GrantsReward_AndCompletesOnBuffClaim()
        {
            GameObject host = null;
            NodeMapPageView view = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host);
                view = CreateNodeMapView();
                presenter.SetNodeMapPageView(view);

                MapConfig config = CreateSingleRewardLayerConfig(1820);
                var rewardEvents = new List<(MapNodeData node, NodeRewardBundle bundle)>();
                var battleLaunches = new List<MapBattleLaunchContext>();
                presenter.MapRewardNodeEntered += (n, b) => rewardEvents.Add((n, b));
                presenter.MapBattleLaunching += c => battleLaunches.Add(c);

                presenter.StartNodeMapRun(config);
                IRunMapController controller = presenter.RunMapController;
                Assert.AreEqual(MapNodeType.Battle, controller.Map.GetNode("L0_N0").NodeType);
                Assert.AreEqual(MapNodeType.Reward, controller.Map.GetNode("L1_N0").NodeType);
                Assert.AreEqual(MapNodeType.Boss, controller.Map.GetNode("L2_BOSS").NodeType);

                // 先通关首层 Battle 节点
                Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                Assert.AreEqual(1, battleLaunches.Count);
                InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                CollectionAssert.AreEqual(
                    new[] { "L1_N0" },
                    controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
                Assert.IsTrue(view.IsVisible);

                // 进入 Reward 节点：不触发战斗启动，直接发奖并弹出 Buff 3 选 1
                Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                Assert.IsNotNull(presenter.ActiveMapNode);
                Assert.AreEqual("L1_N0", presenter.ActiveMapNode.NodeId);
                Assert.AreEqual(MapNodeType.Reward, presenter.ActiveMapNode.NodeType);
                Assert.IsFalse(presenter.ActiveMapNode.IsCombatNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
                Assert.AreEqual(1, battleLaunches.Count, "Reward node must not launch battle.");
                Assert.AreEqual(1, rewardEvents.Count, "Reward node must fire MapRewardNodeEntered once.");
                Assert.AreEqual("L1_N0", rewardEvents[0].node.NodeId);

                NodeRewardBundle bundle = presenter.PendingRewardBundle;
                Assert.IsNotNull(bundle);
                Assert.AreSame(bundle, rewardEvents[0].bundle);
                Assert.AreEqual(MapNodeType.Reward, bundle.NodeType);
                Assert.AreEqual(3, bundle.BuffChoices.Count);
                Assert.AreEqual(
                    3,
                    bundle.BuffChoices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count(),
                    "Reward node buff choices must be distinct.");
                Assert.AreEqual(1, presenter.OwnedRelics.Count, "Reward node must grant the resolved relic reward on entry.");

                Assert.AreEqual(MapNodeState.Current, controller.GetNodeState("L1_N0"));
                Assert.IsTrue(controller.IsCurrentNodeInProgress);
                Assert.IsFalse(view.IsVisible, "Map view hides while reward draft modal is shown.");
                Assert.IsFalse(presenter.CompleteActivePlaceholderNode(), "Reward node cannot be completed through placeholder path.");
                Assert.IsTrue(controller.IsCurrentNodeInProgress, "Blocked placeholder completion must not advance state.");

                // 领取 Buff 后推进节点状态
                InvokePrivate(presenter, "HandleBuffChoiceSelected", bundle.BuffChoices[0].BuffId);

                BuffSystem buffSystem = GetPrivateField<BuffSystem>(presenter, "_buffSystem");
                Assert.AreEqual(1, buffSystem.ActiveBuffs.Count, "Claiming reward buff must apply it to ActiveBuffs.");
                Assert.IsFalse(controller.IsCurrentNodeInProgress);
                Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L1_N0"));
                CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0" }, controller.ClearedNodeIds.ToArray());
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.PendingRewardBundle);
                Assert.IsTrue(view.IsVisible, "Map view must return after claiming reward.");
                Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L2_BOSS"));
                Assert.IsTrue(view.TryGetRenderedNodeState("L1_N0", out MapNodeState renderedState));
                Assert.AreEqual(MapNodeState.Cleared, renderedState);
                Assert.AreEqual(1, rewardEvents.Count, "MapRewardNodeEntered must not re-fire after claiming.");
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }

                DestroySafe(host);
            }
        }

        [Test]
        public void Presenter_RewardNode_SkipBuff_StillAdvancesNodeState()
        {
            GameObject host = null;
            NodeMapPageView view = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host);
                view = CreateNodeMapView();
                presenter.SetNodeMapPageView(view);

                MapConfig config = CreateSingleRewardLayerConfig(1821);
                int rewardEventCount = 0;
                presenter.MapRewardNodeEntered += (n, b) => rewardEventCount++;
                presenter.StartNodeMapRun(config);
                IRunMapController controller = presenter.RunMapController;

                Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                Assert.AreEqual(1, rewardEventCount);
                Assert.IsTrue(controller.IsCurrentNodeInProgress);
                Assert.IsTrue(presenter.PendingRewardBundle != null);

                presenter.OnSkipBuffClicked();

                BuffSystem buffSystem = GetPrivateField<BuffSystem>(presenter, "_buffSystem");
                Assert.AreEqual(0, buffSystem.ActiveBuffs.Count, "Skipping reward buff must not apply any buff.");
                Assert.IsFalse(controller.IsCurrentNodeInProgress);
                Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L1_N0"));
                CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0" }, controller.ClearedNodeIds.ToArray());
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.PendingRewardBundle);
                Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L2_BOSS"));
                Assert.IsTrue(view.IsVisible);
                Assert.AreEqual(1, rewardEventCount);
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }

                DestroySafe(host);
            }
        }

        [Test]
        public void RewardPoolResolver_RewardNode_ReusesEliteProfile_AndBundleKeepsRewardNodeType()
        {
            var resolver = new RewardPoolResolver();
            NodeRewardTierProfile eliteProfile = resolver.GetTierProfile(MapNodeType.Elite);
            NodeRewardTierProfile rewardProfile = resolver.GetTierProfile(MapNodeType.Reward);
            Assert.AreSame(eliteProfile, rewardProfile, "Reward node must reuse Elite reward tier profile.");

            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool());
            NodeRewardBundle bundle = resolver.ResolveRewards(
                MapNodeType.Reward,
                buffSystem,
                new SeededRandomSource(4242),
                Array.Empty<string>(),
                null,
                null);

            Assert.AreEqual(MapNodeType.Reward, bundle.NodeType, "Resolved bundle must preserve the requested Reward node type.");
            Assert.AreEqual(eliteProfile.BuffChoiceCount, bundle.BuffChoices.Count);
            Assert.AreEqual(3, bundle.BuffChoices.Count);
            Assert.AreEqual(eliteProfile.RelicChoiceCount, bundle.RelicChoices.Count);

            NodeRewardBundle repeated = resolver.ResolveRewards(
                MapNodeType.Reward,
                new BuffSystem(BuffCatalog.CreateDefaultPool()),
                new SeededRandomSource(4242),
                Array.Empty<string>(),
                null,
                null);
            CollectionAssert.AreEqual(
                bundle.BuffChoices.Select(b => b.Rarity).ToArray(),
                repeated.BuffChoices.Select(b => b.Rarity).ToArray(),
                "Reward node resolution rarity must be deterministic by seed.");
            Assert.AreEqual(bundle.RelicChoices.Count, repeated.RelicChoices.Count);
        }

        // ==================================================================
        // Part 4: 核心层纯净度
        // ==================================================================

        [Test]
        public void CoreAssembly_RewardAndMap_StayEngineFree()
        {
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            Assert.IsTrue(File.Exists(coreAsmdefPath), "Missing StarGrid.Core.asmdef at " + coreAsmdefPath);
            StringAssert.Contains("\"noEngineReferences\": true", File.ReadAllText(coreAsmdefPath));

            string[] dirs =
            {
                Path.Combine(Application.dataPath, "Scripts", "Core", "Map"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Reward")
            };

            foreach (string dir in dirs)
            {
                Assert.IsTrue(Directory.Exists(dir), "Missing Core directory: " + dir);
                string[] files = Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly);
                Assert.Greater(files.Length, 0, "No C# files under " + dir);
                foreach (string file in files)
                {
                    string source = File.ReadAllText(file);
                    StringAssert.DoesNotContain("using UnityEngine", source, "Core file must not import UnityEngine: " + file);
                    StringAssert.DoesNotContain("UnityEngine.", source, "Core file must not reference UnityEngine: " + file);
                    StringAssert.DoesNotContain("using UnityEditor", source, "Core file must not import UnityEditor: " + file);
                }
            }

            Assembly coreAssembly = typeof(RunMapGenerator).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);
            foreach (AssemblyName referenced in coreAssembly.GetReferencedAssemblies())
            {
                StringAssert.DoesNotStartWith("Unity", referenced.Name, "StarGrid.Core must not reference UnityEngine/UnityEditor.");
            }
        }
    }
}
