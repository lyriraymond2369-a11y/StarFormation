using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Map;
using StarGrid.Core.Stage;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T17 Roguelike 分层节点地图 EditMode 验收测试：
    /// 1) RunMapGenerator：确定性、拓扑合法性、节点类型约束、退化权重回退、LayerCount=2 边界与非法参数；
    /// 2) RunMapController：初始态、非法跳转拦截、通关推进、分支 Skipped / 未来可达 Locked 区分、快照不可变封装；
    /// 3) NodeMapPageView & GameSessionPresenter UI 桥接：1920x1200 渲染、ASCII '>' 标记、按钮状态与视觉区分、
    ///    Battle/Elite/Boss battleSeed 传递与战斗驱动、Event/Rest/Shop 占位闭环、Boss 胜利完成整局、未绑定回退 3 关流程；
    /// 4) StarGrid.Core 保持 noEngineReferences 与地图类型封装约束。
    /// </summary>
    [TestFixture]
    public class T17NodeMapTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class MapConfigStub : IMapConfig
        {
            public int LayerCount { get; set; } = 3;
            public int MinNodesPerLayer { get; set; } = 2;
            public int MaxNodesPerLayer { get; set; } = 4;
            public int Seed { get; set; } = 123;
            public int BattleWeight { get; set; } = 45;
            public int EliteWeight { get; set; } = 15;
            public int EventWeight { get; set; } = 20;
            public int RestWeight { get; set; } = 10;
            public int ShopWeight { get; set; } = 10;
            public int RewardWeight { get; set; } = 15;
            public IReadOnlyDictionary<MapNodeType, int> TypeWeights { get; set; } =
                new Dictionary<MapNodeType, int>
                {
                    { MapNodeType.Battle, 45 },
                    { MapNodeType.Elite, 15 },
                    { MapNodeType.Event, 20 },
                    { MapNodeType.Rest, 10 },
                    { MapNodeType.Shop, 10 },
                    { MapNodeType.Reward, 15 }
                };
            public bool ForceFirstLayerBattle { get; set; } = true;
            public bool GuaranteeRestBeforeBoss { get; set; } = true;
            public bool ForbidConsecutiveElite { get; set; } = true;
            public bool ForbidConsecutiveShop { get; set; } = true;
            public bool GuaranteeEventAndRewardOnEveryPath { get; set; } = true;
        }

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

        private static void AssertLayerAll(IRunMapData map, int layerIndex, MapNodeType expectedType)
        {
            IReadOnlyList<MapNodeData> nodes = map.GetLayerNodes(layerIndex);
            Assert.IsTrue(nodes.Count > 0, $"Layer {layerIndex} should not be empty.");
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

        private static void AssertMapTopologyValid(IRunMapData map, IMapConfig cfg)
        {
            Assert.IsNotNull(map);
            Assert.AreEqual(cfg.LayerCount, map.LayerCount);
            Assert.GreaterOrEqual(map.LayerCount, MapConfig.MinSupportedLayerCount);
            Assert.IsFalse(string.IsNullOrWhiteSpace(map.BossNodeId), "BossNodeId must not be empty.");

            var nodeById = new Dictionary<string, MapNodeData>(StringComparer.Ordinal);
            for (int i = 0; i < map.Nodes.Count; i++)
            {
                MapNodeData node = map.Nodes[i];
                Assert.IsNotNull(node);
                Assert.IsTrue(nodeById.TryAdd(node.NodeId, node), $"Duplicate node id '{node.NodeId}'.");
                Assert.That(node.LayerIndex, Is.InRange(0, map.LayerCount - 1));
                Assert.GreaterOrEqual(node.ColumnIndex, 0);
                Assert.That(node.NormalizedX, Is.InRange(0f, 1f));
                Assert.GreaterOrEqual(node.BattleSeed, 1, $"BattleSeed of {node.NodeId} must be >= 1.");
            }

            // 分层数量约束：首层固定单一起点、中间层在 [min, max]、终层仅 1 个 Boss。
            for (int layer = 0; layer < map.LayerCount; layer++)
            {
                IReadOnlyList<MapNodeData> layerNodes = map.GetLayerNodes(layer);
                if (layer == 0)
                {
                    Assert.AreEqual(1, layerNodes.Count, "Start layer (Layer 0) must contain exactly one node.");
                    Assert.AreEqual("L0_N0", layerNodes[0].NodeId);
                }
                else if (layer == map.LayerCount - 1)
                {
                    Assert.AreEqual(1, layerNodes.Count, "Final layer must contain exactly one Boss node.");
                    Assert.AreEqual(MapNodeType.Boss, layerNodes[0].NodeType);
                    Assert.AreEqual(map.BossNodeId, layerNodes[0].NodeId);
                }
                else
                {
                    Assert.That(
                        layerNodes.Count,
                        Is.InRange(cfg.MinNodesPerLayer, cfg.MaxNodesPerLayer),
                        $"Layer {layer} node count out of [min, max].");
                }

                for (int col = 0; col < layerNodes.Count; col++)
                {
                    Assert.AreEqual(layer, layerNodes[col].LayerIndex);
                    if (col > 0)
                    {
                        Assert.That(
                            layerNodes[col - 1].ColumnIndex,
                            Is.LessThan(layerNodes[col].ColumnIndex),
                            "Layer nodes must be ordered by ColumnIndex ascending.");
                    }
                }
            }

            IReadOnlyList<MapNodeData> startNodes = map.GetStartNodes();
            Assert.AreEqual(map.GetLayerNodes(0).Count, startNodes.Count);
            for (int i = 0; i < startNodes.Count; i++)
            {
                Assert.AreEqual(map.GetLayerNodes(0)[i].NodeId, startNodes[i].NodeId);
            }

            // 边合法性：严格前向 +1 层、去重、无自环、无反向边（因层号严格递增故无环）。
            var outgoing = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var incoming = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string id in nodeById.Keys)
            {
                outgoing[id] = new List<string>();
                incoming[id] = new List<string>();
            }

            var uniqueEdges = new HashSet<MapEdge>();
            for (int i = 0; i < map.Edges.Count; i++)
            {
                MapEdge edge = map.Edges[i];
                Assert.IsNotNull(edge);
                Assert.IsTrue(nodeById.TryGetValue(edge.FromNodeId, out MapNodeData from), $"Unknown from node '{edge.FromNodeId}'.");
                Assert.IsTrue(nodeById.TryGetValue(edge.ToNodeId, out MapNodeData to), $"Unknown to node '{edge.ToNodeId}'.");
                Assert.AreEqual(
                    from.LayerIndex + 1,
                    to.LayerIndex,
                    $"Edge {edge} must advance exactly one layer forward (no backward/self/cycle edge).");
                Assert.AreNotEqual(edge.FromNodeId, edge.ToNodeId);
                Assert.IsTrue(uniqueEdges.Add(edge), $"Duplicate edge {edge}.");
                Assert.IsTrue(map.HasEdge(edge.FromNodeId, edge.ToNodeId));
                outgoing[edge.FromNodeId].Add(edge.ToNodeId);
                incoming[edge.ToNodeId].Add(edge.FromNodeId);
            }

            foreach (KeyValuePair<string, MapNodeData> kvp in nodeById)
            {
                MapNodeData node = kvp.Value;
                if (node.LayerIndex < map.LayerCount - 1)
                {
                    Assert.GreaterOrEqual(outgoing[node.NodeId].Count, 1, $"Non-boss node {node.NodeId} must have outgoing edge.");
                }

                if (node.LayerIndex > 0)
                {
                    Assert.GreaterOrEqual(incoming[node.NodeId].Count, 1, $"Non-start node {node.NodeId} must have incoming edge.");
                }
            }

            // 同层相邻层间无交叉边：两条边按起点列严格递增时，终点列不得逆向。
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
                                $"Crossing edges detected between layer {layer} and {layer + 1}.");
                        }
                        else if (pairs[j].fromCol < pairs[i].fromCol)
                        {
                            Assert.LessOrEqual(
                                pairs[j].toCol,
                                pairs[i].toCol,
                                $"Crossing edges detected between layer {layer} and {layer + 1}.");
                        }
                    }
                }
            }

            // 所有节点可从起点到达（无孤岛）。
            var reachableFromStart = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            for (int i = 0; i < startNodes.Count; i++)
            {
                if (reachableFromStart.Add(startNodes[i].NodeId))
                {
                    queue.Enqueue(startNodes[i].NodeId);
                }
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
                "Every node must be reachable from the start layer.");

            // 所有节点均可到达唯一 Boss（反向可达）。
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
                "Every node must be able to reach the unique Boss node.");
        }

        private static RunMapData CreateBranchingMap()
        {
            var nodes = new List<MapNodeData>
            {
                new MapNodeData("L0_N0", 0, 0, 0.25f, MapNodeType.Battle, 101),
                new MapNodeData("L0_N1", 0, 1, 0.75f, MapNodeType.Battle, 102),
                new MapNodeData("L1_N0", 1, 0, 0.17f, MapNodeType.Event, 201),
                new MapNodeData("L1_N1", 1, 1, 0.50f, MapNodeType.Rest, 202),
                new MapNodeData("L1_N2", 1, 2, 0.83f, MapNodeType.Shop, 203),
                new MapNodeData("L2_BOSS", 2, 0, 0.50f, MapNodeType.Boss, 301)
            };

            var edges = new List<MapEdge>
            {
                new MapEdge("L0_N0", "L1_N0"),
                new MapEdge("L0_N0", "L1_N1"),
                new MapEdge("L0_N1", "L1_N2"),
                new MapEdge("L1_N0", "L2_BOSS"),
                new MapEdge("L1_N1", "L2_BOSS"),
                new MapEdge("L1_N2", "L2_BOSS")
            };

            return new RunMapData(999, 3, nodes, edges);
        }

        private static MapConfig CreateLinearCombatConfig(int seed = 1717)
        {
            return new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: seed,
                battleWeight: 0,
                eliteWeight: 100,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);
        }

        private static MapConfig CreateSingleTypeLayerConfig(MapNodeType type, int seed)
        {
            return new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: seed,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: type == MapNodeType.Event ? 100 : 0,
                restWeight: type == MapNodeType.Rest ? 100 : 0,
                shopWeight: type == MapNodeType.Shop ? 100 : 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: type == MapNodeType.Reward ? 100 : 0,
                guaranteeEventAndRewardOnEveryPath: false);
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
            var go = new GameObject("T17_NodeMapPageView_TestHost", typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(NodeMapPageView.ReferenceWidth, NodeMapPageView.ReferenceHeight);

            NodeMapPageView view = go.AddComponent<NodeMapPageView>();
            view.InitializeIfNeeded();
            return view;
        }

        private static GameSessionPresenter CreatePresenter(out GameObject host, out MainBattleView mainView)
        {
            host = new GameObject("T17_GameSessionPresenter_TestHost");
            mainView = host.AddComponent<MainBattleView>();
            var presenter = host.AddComponent<GameSessionPresenter>();
            SetPrivateField(presenter, "mainBattleView", mainView);
            return presenter;
        }

        private static bool ColorsEqual(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 1e-4f
                && Mathf.Abs(a.g - b.g) < 1e-4f
                && Mathf.Abs(a.b - b.b) < 1e-4f
                && Mathf.Abs(a.a - b.a) < 1e-4f;
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        // ==================================================================
        // Part 1: RunMapGenerator
        // ==================================================================

        [Test]
        public void Generator_NullConfig_UsesDefaultDeterministically()
        {
            IRunMapGenerator generator = new RunMapGenerator();
            RunMapData mapA = generator.Generate();
            RunMapData mapB = generator.Generate(null);

            Assert.AreEqual(MapConfig.Default.Seed, mapA.Seed);
            Assert.AreEqual(MapConfig.Default.LayerCount, mapA.LayerCount);
            Assert.AreEqual(SnapshotMap(mapA), SnapshotMap(mapB));
            AssertMapTopologyValid(mapA, MapConfig.Default);
            AssertLayerAll(mapA, 0, MapNodeType.Battle);
            AssertLayerAll(mapA, mapA.LayerCount - 2, MapNodeType.Rest);
            AssertNoConsecutiveType(mapA, MapNodeType.Elite);
            AssertNoConsecutiveType(mapA, MapNodeType.Shop);
        }

        [Test]
        public void Generator_SameSeed_ProducesIdenticalTopologyTypesAndBattleSeeds()
        {
            MapConfig cfg = MapConfig.Default.WithSeed(20261224);
            string baseline = SnapshotMap(Generate(cfg));

            for (int i = 0; i < 4; i++)
            {
                RunMapData repeated = Generate(cfg);
                Assert.AreEqual(baseline, SnapshotMap(repeated), $"Same seed generation #{i} must be identical.");
                Assert.AreEqual(cfg.Seed, repeated.Seed);
            }
        }

        [Test]
        public void Generator_DifferentSeeds_ProduceDifferentMaps()
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            for (int seed = 1; seed <= 8; seed++)
            {
                RunMapData map = Generate(MapConfig.Default.WithSeed(seed));
                signatures.Add(SnapshotMap(map));
            }

            Assert.GreaterOrEqual(signatures.Count, 2, "Different seeds must produce different topologies/types/seeds.");

            // 同配置仅改 Seed 时，Seed 字段与生成结果均不同。
            RunMapData a = Generate(MapConfig.Default.WithSeed(12345));
            RunMapData b = Generate(MapConfig.Default.WithSeed(12346));
            Assert.AreEqual(12345, a.Seed);
            Assert.AreEqual(12346, b.Seed);
            Assert.AreNotEqual(SnapshotMap(a), SnapshotMap(b));
        }

        [Test]
        public void Generator_ManySeedsAndSizes_RespectTopologyConstraints()
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                MapConfig cfg = MapConfig.Default.WithSeed(seed);
                RunMapData map = Generate(cfg);

                AssertMapTopologyValid(map, cfg);
                AssertLayerAll(map, 0, MapNodeType.Battle);
                AssertLayerAll(map, map.LayerCount - 2, MapNodeType.Rest);
                AssertNoConsecutiveType(map, MapNodeType.Elite);
                AssertNoConsecutiveType(map, MapNodeType.Shop);
                Assert.AreEqual(1, map.GetLayerNodes(map.LayerCount - 1).Count);
                Assert.AreEqual(MapNodeType.Boss, map.GetLayerNodes(map.LayerCount - 1)[0].NodeType);
            }

            var sizes = new (int layerCount, int min, int max)[]
            {
                (2, 1, 1),
                (3, 1, 3),
                (4, 2, 4),
                (5, 3, 3),
                (6, 4, 5)
            };

            foreach ((int layerCount, int min, int max) in sizes)
            {
                for (int seed = 1; seed <= 6; seed++)
                {
                    var cfg = new MapConfig(
                        layerCount: layerCount,
                        minNodesPerLayer: min,
                        maxNodesPerLayer: max,
                        seed: seed);
                    AssertMapTopologyValid(Generate(cfg), cfg);
                }
            }
        }

        [Test]
        public void Generator_ForceFirstLayerBattleFlag_ControlsLayerZeroTypes()
        {
            for (int seed = 1; seed <= 5; seed++)
            {
                MapConfig forced = new MapConfig(seed: seed, forceFirstLayerBattle: true);
                AssertLayerAll(Generate(forced), 0, MapNodeType.Battle);
            }

            bool foundUnforcedNonBattle = false;
            for (int seed = 1; seed <= 200; seed++)
            {
                var cfg = new MapConfig(
                    seed: seed,
                    forceFirstLayerBattle: false,
                    guaranteeRestBeforeBoss: false);
                RunMapData map = Generate(cfg);
                if (map.GetLayerNodes(0).Any(n => n.NodeType != MapNodeType.Battle))
                {
                    foundUnforcedNonBattle = true;
                    break;
                }
            }

            Assert.IsTrue(foundUnforcedNonBattle, "When ForceFirstLayerBattle=false, layer 0 should be able to roll non-Battle types.");
        }

        [Test]
        public void Generator_GuaranteeRestBeforeBossFlag_ControlsPenultimateLayer()
        {
            for (int seed = 1; seed <= 10; seed++)
            {
                var cfg = new MapConfig(
                    layerCount: 4,
                    seed: seed,
                    guaranteeRestBeforeBoss: true);
                AssertLayerAll(Generate(cfg), 2, MapNodeType.Rest);
            }

            bool foundNonRestLayer = false;
            for (int seed = 1; seed <= 300; seed++)
            {
                var cfg = new MapConfig(
                    layerCount: 4,
                    seed: seed,
                    guaranteeRestBeforeBoss: false);
                RunMapData map = Generate(cfg);
                if (map.GetLayerNodes(2).Any(n => n.NodeType != MapNodeType.Rest))
                {
                    foundNonRestLayer = true;
                    break;
                }
            }

            Assert.IsTrue(foundNonRestLayer, "When GuaranteeRestBeforeBoss=false, penultimate layer should be able to roll non-Rest types.");
        }

        [Test]
        public void Generator_DegenerateWeights_OnlyElite_ForbidConsecutiveElite_FallsBackToBattleSafely()
        {
            MapConfig forbidCfg = new MapConfig(
                layerCount: 5,
                minNodesPerLayer: 2,
                maxNodesPerLayer: 3,
                seed: 4321,
                battleWeight: 0,
                eliteWeight: 100,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            RunMapData forbiddenMap = Generate(forbidCfg);
            AssertMapTopologyValid(forbiddenMap, forbidCfg);
            AssertNoConsecutiveType(forbiddenMap, MapNodeType.Elite);
            AssertLayerAll(forbiddenMap, 0, MapNodeType.Battle);
            AssertLayerAll(forbiddenMap, 1, MapNodeType.Elite);
            AssertLayerAll(forbiddenMap, 2, MapNodeType.Battle); // 唯一权重 Elite 被禁后回退 Battle
            AssertLayerAll(forbiddenMap, 3, MapNodeType.Elite);
            AssertLayerAll(forbiddenMap, 4, MapNodeType.Boss);

            MapConfig allowCfg = new MapConfig(
                layerCount: 5,
                minNodesPerLayer: 2,
                maxNodesPerLayer: 3,
                seed: 4321,
                battleWeight: 0,
                eliteWeight: 100,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: false,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            RunMapData allowedMap = Generate(allowCfg);
            AssertMapTopologyValid(allowedMap, allowCfg);
            AssertLayerAll(allowedMap, 1, MapNodeType.Elite);
            AssertLayerAll(allowedMap, 2, MapNodeType.Elite);
            AssertLayerAll(allowedMap, 3, MapNodeType.Elite);
            Assert.IsTrue(allowedMap.Edges.Any(e =>
                allowedMap.GetNode(e.FromNodeId).NodeType == MapNodeType.Elite
                && allowedMap.GetNode(e.ToNodeId).NodeType == MapNodeType.Elite),
                "With forbid flag disabled, consecutive Elite edges should exist.");
        }

        [Test]
        public void Generator_DegenerateWeights_OnlyShop_ForbidConsecutiveShop_FallsBackToBattleSafely()
        {
            MapConfig forbidCfg = new MapConfig(
                layerCount: 5,
                minNodesPerLayer: 2,
                maxNodesPerLayer: 3,
                seed: 8765,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 100,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            RunMapData forbiddenMap = Generate(forbidCfg);
            AssertMapTopologyValid(forbiddenMap, forbidCfg);
            AssertNoConsecutiveType(forbiddenMap, MapNodeType.Shop);
            AssertLayerAll(forbiddenMap, 1, MapNodeType.Shop);
            AssertLayerAll(forbiddenMap, 2, MapNodeType.Battle);
            AssertLayerAll(forbiddenMap, 3, MapNodeType.Shop);

            MapConfig allowCfg = new MapConfig(
                layerCount: 5,
                minNodesPerLayer: 2,
                maxNodesPerLayer: 3,
                seed: 8765,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 100,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: false,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            RunMapData allowedMap = Generate(allowCfg);
            AssertMapTopologyValid(allowedMap, allowCfg);
            AssertLayerAll(allowedMap, 1, MapNodeType.Shop);
            AssertLayerAll(allowedMap, 2, MapNodeType.Shop);
        }

        [Test]
        public void Generator_AllBooleanFlagCombinations_SucceedAndHonorEnabledConstraints()
        {
            for (int mask = 0; mask < 16; mask++)
            {
                bool forceFirst = (mask & 1) != 0;
                bool guaranteeRest = (mask & 2) != 0;
                bool forbidElite = (mask & 4) != 0;
                bool forbidShop = (mask & 8) != 0;

                var cfg = new MapConfig(
                    layerCount: 4,
                    minNodesPerLayer: 1,
                    maxNodesPerLayer: 3,
                    seed: 900 + mask,
                    forceFirstLayerBattle: forceFirst,
                    guaranteeRestBeforeBoss: guaranteeRest,
                    forbidConsecutiveElite: forbidElite,
                    forbidConsecutiveShop: forbidShop);

                RunMapData map = Generate(cfg);
                AssertMapTopologyValid(map, cfg);

                if (forceFirst)
                {
                    AssertLayerAll(map, 0, MapNodeType.Battle);
                }

                if (guaranteeRest)
                {
                    AssertLayerAll(map, 2, MapNodeType.Rest);
                }

                if (forbidElite)
                {
                    AssertNoConsecutiveType(map, MapNodeType.Elite);
                }

                if (forbidShop)
                {
                    AssertNoConsecutiveType(map, MapNodeType.Shop);
                }
            }
        }

        [Test]
        public void Generator_LayerCountTwoBoundary_IsSupportedAndGuaranteeRestIgnored()
        {
            var ranges = new (int min, int max)[]
            {
                (1, 1),
                (2, 4),
                (3, 3)
            };

            foreach ((int min, int max) in ranges)
            {
                for (int seed = 1; seed <= 8; seed++)
                {
                    var cfg = new MapConfig(
                        layerCount: 2,
                        minNodesPerLayer: min,
                        maxNodesPerLayer: max,
                        seed: seed);

                    RunMapData map = Generate(cfg);
                    AssertMapTopologyValid(map, cfg);
                    Assert.AreEqual(2, map.LayerCount);
                    Assert.AreEqual(1, map.GetLayerNodes(1).Count);
                    Assert.AreEqual(MapNodeType.Boss, map.GetLayerNodes(1)[0].NodeType);
                    Assert.AreEqual("L1_BOSS", map.BossNodeId);
                    AssertLayerAll(map, 0, MapNodeType.Battle);
                }
            }

            // LayerCount == 2 时，倒数第二层即 Layer 0，GuaranteeRestBeforeBoss 只对 LayerCount >= 3 生效。
            var guardCfg = new MapConfig(
                layerCount: 2,
                minNodesPerLayer: 2,
                maxNodesPerLayer: 2,
                seed: 7,
                battleWeight: 100,
                eliteWeight: 0,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: false,
                guaranteeRestBeforeBoss: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            RunMapData guardMap = Generate(guardCfg);
            AssertMapTopologyValid(guardMap, guardCfg);
            AssertLayerAll(guardMap, 0, MapNodeType.Battle);
        }

        [Test]
        public void Generator_InvalidArguments_ThrowExpectedExceptions()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(layerCount: 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(layerCount: 0); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(minNodesPerLayer: 0); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(minNodesPerLayer: 4, maxNodesPerLayer: 2); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(battleWeight: -1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(eliteWeight: -1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(eventWeight: -1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(restWeight: -1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(shopWeight: -1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapConfig(rewardWeight: -1); });
            Assert.Throws<ArgumentException>(() =>
            {
                new MapConfig(
                    battleWeight: 0,
                    eliteWeight: 0,
                    eventWeight: 0,
                    restWeight: 0,
                    shopWeight: 0,
                    rewardWeight: 0);
            });

            var generator = new RunMapGenerator();

            var badLayer = new MapConfigStub { LayerCount = 1 };
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(badLayer));

            var badMin = new MapConfigStub { MinNodesPerLayer = 0 };
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(badMin));

            var badMax = new MapConfigStub { MinNodesPerLayer = 4, MaxNodesPerLayer = 2 };
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(badMax));

            var badWeight = new MapConfigStub { EliteWeight = -1 };
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(badWeight));

            var zeroWeights = new MapConfigStub
            {
                BattleWeight = 0,
                EliteWeight = 0,
                EventWeight = 0,
                RestWeight = 0,
                ShopWeight = 0,
                RewardWeight = 0
            };
            Assert.Throws<ArgumentException>(() => generator.Generate(zeroWeights));
        }

        [Test]
        public void MapConfig_WithSeed_ReturnsNewImmutableInstance_AndWeightsAreReadOnly()
        {
            MapConfig baseline = MapConfig.Default;
            MapConfig reseeded = baseline.WithSeed(424242);

            Assert.AreNotEqual(baseline, reseeded);
            Assert.AreSame(baseline, MapConfig.Default);
            Assert.AreEqual(MapConfig.DefaultSeed, baseline.Seed);
            Assert.AreEqual(424242, reseeded.Seed);
            Assert.AreEqual(baseline.LayerCount, reseeded.LayerCount);
            Assert.AreEqual(baseline.MinNodesPerLayer, reseeded.MinNodesPerLayer);
            Assert.AreEqual(baseline.MaxNodesPerLayer, reseeded.MaxNodesPerLayer);
            Assert.AreEqual(baseline.BattleWeight, reseeded.BattleWeight);
            Assert.AreEqual(baseline.EliteWeight, reseeded.EliteWeight);
            Assert.AreEqual(baseline.EventWeight, reseeded.EventWeight);
            Assert.AreEqual(baseline.RestWeight, reseeded.RestWeight);
            Assert.AreEqual(baseline.ShopWeight, reseeded.ShopWeight);
            Assert.AreEqual(baseline.RewardWeight, reseeded.RewardWeight);
            Assert.AreEqual(baseline.ForceFirstLayerBattle, reseeded.ForceFirstLayerBattle);
            Assert.AreEqual(baseline.GuaranteeRestBeforeBoss, reseeded.GuaranteeRestBeforeBoss);
            Assert.AreEqual(baseline.ForbidConsecutiveElite, reseeded.ForbidConsecutiveElite);
            Assert.AreEqual(baseline.ForbidConsecutiveShop, reseeded.ForbidConsecutiveShop);
            Assert.AreEqual(baseline.GuaranteeEventAndRewardOnEveryPath, reseeded.GuaranteeEventAndRewardOnEveryPath);

            Assert.AreEqual(6, baseline.TypeWeights.Count);
            Assert.AreEqual(MapConfig.DefaultBattleWeight, baseline.TypeWeights[MapNodeType.Battle]);
            Assert.AreEqual(MapConfig.DefaultRewardWeight, baseline.TypeWeights[MapNodeType.Reward]);
            Assert.Throws<NotSupportedException>(() =>
            {
                ((IDictionary<MapNodeType, int>)baseline.TypeWeights)[MapNodeType.Battle] = 999;
            });
        }

        // ==================================================================
        // Part 2: RunMapState / RunMapController
        // ==================================================================

        [Test]
        public void Controller_InitialState_ExposesStartNodesAvailableAndOthersLocked()
        {
            RunMapData map = CreateBranchingMap();
            var controller = new RunMapController(map);

            Assert.AreSame(map, controller.Map);
            Assert.IsNull(controller.CurrentNodeId);
            Assert.IsFalse(controller.IsCurrentNodeInProgress);
            Assert.IsFalse(controller.IsRunCompleted);
            Assert.AreEqual(0, controller.ClearedNodeIds.Count);

            IReadOnlyList<MapNodeData> available = controller.GetAvailableNextNodes();
            Assert.AreEqual(2, available.Count);
            Assert.AreEqual("L0_N0", available[0].NodeId);
            Assert.AreEqual("L0_N1", available[1].NodeId);

            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L0_N0"));
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L0_N1"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L1_N0"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L1_N1"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L1_N2"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L2_BOSS"));
            Assert.IsTrue(controller.CanEnterNode("L0_N0"));
            Assert.IsFalse(controller.CanEnterNode("L1_N0"));
            Assert.IsFalse(controller.CanEnterNode("L2_BOSS"));
            Assert.IsFalse(controller.CanEnterNode("UNKNOWN"));

            RunMapState snapshot = controller.GetStateSnapshot();
            Assert.IsNull(snapshot.CurrentNodeId);
            Assert.IsFalse(snapshot.IsCurrentNodeInProgress);
            Assert.IsFalse(snapshot.IsRunCompleted);
            Assert.AreEqual(0, snapshot.ClearedNodeIds.Count);
            CollectionAssert.AreEqual(new[] { "L0_N0", "L0_N1" }, snapshot.AvailableNextNodeIds.ToArray());
            Assert.AreEqual(MapNodeState.Available, snapshot.GetNodeState("L0_N0"));
            Assert.AreEqual(MapNodeState.Locked, snapshot.GetNodeState("L2_BOSS"));
        }

        [Test]
        public void Controller_RejectsIllegalEnter_WithoutMutatingStateOrFiringEvents()
        {
            var controller = new RunMapController(CreateBranchingMap());
            int entered = 0;
            int changed = 0;
            controller.NodeEntered += _ => entered++;
            controller.StateChanged += _ => changed++;

            Assert.IsFalse(controller.TryEnterNode(null));
            Assert.IsFalse(controller.TryEnterNode(""));
            Assert.IsFalse(controller.TryEnterNode("   "));
            Assert.IsFalse(controller.TryEnterNode("NO_SUCH_NODE"));
            Assert.IsFalse(controller.TryEnterNode("L1_N0"), "Cannot jump directly to layer 1 from start.");
            Assert.IsFalse(controller.TryEnterNode("L2_BOSS"), "Cannot jump to boss bypassing layers.");

            Assert.IsNull(controller.CurrentNodeId);
            Assert.IsFalse(controller.IsCurrentNodeInProgress);
            Assert.IsFalse(controller.IsRunCompleted);
            Assert.AreEqual(0, controller.ClearedNodeIds.Count);
            Assert.AreEqual(2, controller.GetAvailableNextNodes().Count);
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L0_N0"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L1_N0"));
            Assert.AreEqual(0, entered);
            Assert.AreEqual(0, changed);
        }

        [Test]
        public void Controller_CompleteCurrentNode_UnlocksNextLayer_AndMarksUnselectedBranchSkipped()
        {
            var controller = new RunMapController(CreateBranchingMap());

            Assert.IsTrue(controller.TryEnterNode("L0_N0"));
            Assert.AreEqual("L0_N0", controller.CurrentNodeId);
            Assert.IsTrue(controller.IsCurrentNodeInProgress);
            Assert.AreEqual(MapNodeState.Current, controller.GetNodeState("L0_N0"));
            Assert.AreEqual(0, controller.GetAvailableNextNodes().Count);

            // 进行中：任何再次进入都被非法拦截且状态不变。
            Assert.IsFalse(controller.CanEnterNode("L0_N0"));
            Assert.IsFalse(controller.TryEnterNode("L0_N0"));
            Assert.IsFalse(controller.TryEnterNode("L0_N1"));
            Assert.IsFalse(controller.TryEnterNode("L1_N0"));
            Assert.AreEqual("L0_N0", controller.CurrentNodeId);
            Assert.IsTrue(controller.IsCurrentNodeInProgress);

            Assert.IsTrue(controller.CompleteCurrentNode());
            Assert.IsFalse(controller.IsCurrentNodeInProgress);
            Assert.AreEqual("L0_N0", controller.CurrentNodeId);
            CollectionAssert.AreEqual(new[] { "L0_N0" }, controller.ClearedNodeIds.ToArray());

            // 下一层邻接节点解锁，同层未选分支与不可达分支标 Skipped，未来可达标 Locked。
            CollectionAssert.AreEqual(new[] { "L1_N0", "L1_N1" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
            Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L0_N0"));
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L1_N0"));
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L1_N1"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L0_N1"), "Unselected same-layer branch must be Skipped.");
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N2"), "Branch unreachable from current node must be Skipped.");
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L2_BOSS"), "Reachable future node not adjacent yet must stay Locked.");

            // 已完成状态再次 Complete 返回 false 且状态不变。
            Assert.IsFalse(controller.CompleteCurrentNode());
            Assert.AreEqual(1, controller.ClearedNodeIds.Count);
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L1_N0"));

            // 非法跳转：跨层、同层被跳过节点、不存在的节点。
            Assert.IsFalse(controller.TryEnterNode("L2_BOSS"));
            Assert.IsFalse(controller.TryEnterNode("L0_N1"));
            Assert.IsFalse(controller.TryEnterNode("L1_N2"));
            Assert.IsFalse(controller.TryEnterNode("UNKNOWN"));
            Assert.AreEqual("L0_N0", controller.CurrentNodeId);
            Assert.AreEqual(2, controller.GetAvailableNextNodes().Count);

            // 选择 L1_N0 并通关：L1_N1 变为 Skipped，Boss 解锁为 Available。
            Assert.IsTrue(controller.TryEnterNode("L1_N0"));
            Assert.IsTrue(controller.IsCurrentNodeInProgress);
            Assert.AreEqual(MapNodeState.Current, controller.GetNodeState("L1_N0"));
            Assert.AreEqual(0, controller.GetAvailableNextNodes().Count);

            Assert.IsTrue(controller.CompleteCurrentNode());
            CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0" }, controller.ClearedNodeIds.ToArray());
            CollectionAssert.AreEqual(new[] { "L2_BOSS" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N1"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N2"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L0_N1"));
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L2_BOSS"));
        }

        [Test]
        public void Controller_AlternateBranch_SkipsOtherBranchAndKeepsSharedBossReachable()
        {
            var controller = new RunMapController(CreateBranchingMap());

            Assert.IsTrue(controller.TryEnterNode("L0_N1"));
            Assert.IsTrue(controller.CompleteCurrentNode());

            CollectionAssert.AreEqual(new[] { "L1_N2" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L0_N0"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N0"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N1"));
            Assert.AreEqual(MapNodeState.Locked, controller.GetNodeState("L2_BOSS"));

            Assert.IsTrue(controller.TryEnterNode("L1_N2"));
            Assert.IsTrue(controller.CompleteCurrentNode());
            CollectionAssert.AreEqual(new[] { "L2_BOSS" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
            Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L2_BOSS"));
        }

        [Test]
        public void Controller_CompletingBoss_SetsRunCompleted_AndBlocksAllFurtherTransitions()
        {
            var controller = new RunMapController(CreateBranchingMap());
            Assert.IsTrue(controller.TryEnterNode("L0_N0"));
            Assert.IsTrue(controller.CompleteCurrentNode());
            Assert.IsTrue(controller.TryEnterNode("L1_N0"));
            Assert.IsTrue(controller.CompleteCurrentNode());
            Assert.IsTrue(controller.TryEnterNode("L2_BOSS"));
            Assert.AreEqual(MapNodeState.Current, controller.GetNodeState("L2_BOSS"));

            Assert.IsTrue(controller.CompleteCurrentNode());
            Assert.IsTrue(controller.IsRunCompleted);
            Assert.IsFalse(controller.IsCurrentNodeInProgress);
            Assert.AreEqual("L2_BOSS", controller.CurrentNodeId);
            CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0", "L2_BOSS" }, controller.ClearedNodeIds.ToArray());
            Assert.AreEqual(0, controller.GetAvailableNextNodes().Count);
            Assert.IsFalse(controller.CompleteCurrentNode());
            Assert.IsFalse(controller.TryEnterNode("L0_N1"));
            Assert.IsFalse(controller.TryEnterNode("L2_BOSS"));
            Assert.IsFalse(controller.CanEnterNode("L0_N1"));

            Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L2_BOSS"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L0_N1"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N1"));
            Assert.AreEqual(MapNodeState.Skipped, controller.GetNodeState("L1_N2"));

            RunMapState snapshot = controller.GetStateSnapshot();
            Assert.IsTrue(snapshot.IsRunCompleted);
            Assert.IsFalse(snapshot.IsCurrentNodeInProgress);
            Assert.AreEqual("L2_BOSS", snapshot.CurrentNodeId);
            Assert.AreEqual(0, snapshot.AvailableNextNodeIds.Count);
            CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0", "L2_BOSS" }, snapshot.ClearedNodeIds.ToArray());
        }

        [Test]
        public void Controller_Events_FireOnlyOnSuccessfulTransitions_WithExpectedPayloads()
        {
            var controller = new RunMapController(CreateBranchingMap());
            var entered = new List<string>();
            var completed = new List<string>();
            var changed = new List<RunMapState>();
            controller.NodeEntered += n => entered.Add(n.NodeId);
            controller.NodeCompleted += n => completed.Add(n.NodeId);
            controller.StateChanged += s => changed.Add(s);

            Assert.IsFalse(controller.TryEnterNode("L1_N0"));
            Assert.IsFalse(controller.CompleteCurrentNode());
            Assert.AreEqual(0, entered.Count);
            Assert.AreEqual(0, completed.Count);
            Assert.AreEqual(0, changed.Count);

            Assert.IsTrue(controller.TryEnterNode("L1_N0") == false);
            Assert.IsTrue(controller.TryEnterNode("L0_N0"));
            Assert.AreEqual(1, entered.Count);
            Assert.AreEqual("L0_N0", entered[0]);
            Assert.AreEqual(0, completed.Count);
            Assert.AreEqual(1, changed.Count);
            Assert.AreEqual("L0_N0", changed[0].CurrentNodeId);
            Assert.IsTrue(changed[0].IsCurrentNodeInProgress);

            Assert.IsTrue(controller.CompleteCurrentNode());
            Assert.AreEqual(1, completed.Count);
            Assert.AreEqual("L0_N0", completed[0]);
            Assert.AreEqual(2, changed.Count);
            Assert.IsFalse(changed[1].IsCurrentNodeInProgress);
            CollectionAssert.AreEqual(new[] { "L0_N0" }, changed[1].ClearedNodeIds.ToArray());
            Assert.AreEqual(2, changed[1].AvailableNextNodeIds.Count);

            Assert.IsFalse(controller.CompleteCurrentNode());
            Assert.AreEqual(1, completed.Count);
            Assert.AreEqual(2, changed.Count);
        }

        [Test]
        public void Controller_SnapshotAndCollections_AreDefensiveAndReadOnly()
        {
            RunMapState state;
            var sourceCleared = new List<string> { "N1" };
            var sourceAvailable = new List<string> { "N2" };
            var sourceStates = new Dictionary<string, MapNodeState>
            {
                ["N1"] = MapNodeState.Cleared,
                ["N2"] = MapNodeState.Available
            };

            state = new RunMapState(" N1 ", true, false, sourceCleared, sourceAvailable, sourceStates);
            sourceCleared.Add("MUTATED");
            sourceAvailable[0] = "MUTATED";
            sourceStates["N1"] = MapNodeState.Skipped;
            sourceStates["NEW"] = MapNodeState.Locked;

            Assert.AreEqual("N1", state.CurrentNodeId);
            CollectionAssert.AreEqual(new[] { "N1" }, state.ClearedNodeIds.ToArray());
            CollectionAssert.AreEqual(new[] { "N2" }, state.AvailableNextNodeIds.ToArray());
            Assert.AreEqual(2, state.NodeStates.Count);
            Assert.AreEqual(MapNodeState.Cleared, state.GetNodeState("N1"));
            Assert.IsFalse(state.NodeStates.ContainsKey("NEW"));

            Assert.Throws<NotSupportedException>(() => { ((IList<string>)state.ClearedNodeIds).Add("X"); });
            Assert.Throws<NotSupportedException>(() => { ((IList<string>)state.AvailableNextNodeIds).Add("X"); });
            Assert.Throws<NotSupportedException>(() =>
            {
                ((IDictionary<string, MapNodeState>)state.NodeStates)["N1"] = MapNodeState.Locked;
            });

            var controller = new RunMapController(CreateBranchingMap());
            RunMapState before = controller.GetStateSnapshot();
            Assert.IsTrue(controller.TryEnterNode("L0_N0"));
            Assert.IsTrue(controller.CompleteCurrentNode());
            RunMapState after = controller.GetStateSnapshot();

            Assert.AreEqual(0, before.ClearedNodeIds.Count, "Old snapshot must stay immutable after controller advances.");
            Assert.IsNull(before.CurrentNodeId);
            Assert.AreEqual(1, after.ClearedNodeIds.Count);
            Assert.AreEqual("L0_N0", after.CurrentNodeId);

            IReadOnlyList<string> cleared = controller.ClearedNodeIds;
            Assert.Throws<NotSupportedException>(() => { ((IList<string>)cleared).Add("X"); });
            Assert.Throws<NotSupportedException>(() => { ((IList<string>)cleared)[0] = "X"; });

            Assert.Throws<NotSupportedException>(() => { ((IList<MapNodeData>)new RunMapData(1, 2, new List<MapNodeData>
            {
                new MapNodeData("L0_N0", 0, 0, 0.5f, MapNodeType.Battle, 1),
                new MapNodeData("L1_BOSS", 1, 0, 0.5f, MapNodeType.Boss, 2)
            }, new List<MapEdge>()).Nodes).Add(null); });
        }

        [Test]
        public void Controller_InvalidQueries_Throw()
        {
            var controller = new RunMapController(CreateBranchingMap());
            Assert.Throws<ArgumentException>(() => controller.GetNodeState(" "));
            Assert.Throws<ArgumentException>(() => controller.GetNodeState(null));
            Assert.Throws<KeyNotFoundException>(() => controller.GetNodeState("MISSING"));
            Assert.Throws<ArgumentNullException>(() => { new RunMapController(null); });
        }

        [Test]
        public void Controller_IsCombatNode_MatchesBattleEliteBossOnly()
        {
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Battle));
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Elite));
            Assert.IsTrue(RunMapController.IsCombatNode(MapNodeType.Boss));
            Assert.IsFalse(RunMapController.IsCombatNode(MapNodeType.Event));
            Assert.IsFalse(RunMapController.IsCombatNode(MapNodeType.Rest));
            Assert.IsFalse(RunMapController.IsCombatNode(MapNodeType.Shop));
        }

        [Test]
        public void Controller_GeneratedMaps_CanAlwaysCompleteRunToBossViaAvailableNodes()
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                RunMapData map = Generate(MapConfig.Default.WithSeed(seed));
                var controller = new RunMapController(map);
                int guard = 0;

                while (!controller.IsRunCompleted && guard++ < map.Nodes.Count * 2)
                {
                    IReadOnlyList<MapNodeData> available = controller.GetAvailableNextNodes();
                    Assert.Greater(available.Count, 0, $"Seed {seed}: run stuck with no available node.");
                    MapNodeData pick = available[0];
                    Assert.IsTrue(controller.TryEnterNode(pick.NodeId), $"Seed {seed}: failed to enter {pick.NodeId}.");
                    Assert.IsTrue(controller.IsCurrentNodeInProgress);
                    Assert.IsTrue(controller.CompleteCurrentNode(), $"Seed {seed}: failed to complete {pick.NodeId}.");
                }

                Assert.IsTrue(controller.IsRunCompleted, $"Seed {seed}: failed to reach boss.");
                Assert.AreEqual(map.BossNodeId, controller.ClearedNodeIds[controller.ClearedNodeIds.Count - 1]);
                Assert.AreEqual(0, controller.GetAvailableNextNodes().Count);
            }
        }

        // ==================================================================
        // Part 3: NodeMapPageView & GameSessionPresenter UI 桥接
        // ==================================================================

        [Test]
        public void NodeMapPageView_Renders1920x1200Layout_WithAllNodesAndEdges()
        {
            NodeMapPageView view = null;
            try
            {
                view = CreateNodeMapView();
                RectTransform rootRect = view.transform as RectTransform;
                Assert.IsNotNull(rootRect);
                Assert.AreEqual(1920f, rootRect.rect.width, 0.5f, "Node map page must use 1920 reference width.");
                Assert.AreEqual(1200f, rootRect.rect.height, 0.5f, "Node map page must use 1200 reference height.");

                var cfg = new MapConfig(layerCount: 4, minNodesPerLayer: 2, maxNodesPerLayer: 3, seed: 1717);
                RunMapData map = Generate(cfg);
                var controller = new RunMapController(map);

                view.RenderMap(controller);
                Assert.AreEqual(map.Nodes.Count, view.RenderedNodeCount);
                Assert.AreEqual(map.Edges.Count, view.RenderedEdgeCount);
                Assert.IsTrue(view.IsVisible);

                for (int i = 0; i < map.Nodes.Count; i++)
                {
                    MapNodeData node = map.Nodes[i];
                    Assert.IsTrue(view.TryGetNodeButton(node.NodeId, out Button button), "Missing node button for " + node.NodeId);
                    Assert.IsNotNull(button);
                    RectTransform buttonRect = button.GetComponent<RectTransform>();
                    Assert.Greater(buttonRect.rect.width, 0f);
                    Assert.Greater(buttonRect.rect.height, 0f);
                    Assert.LessOrEqual(Mathf.Abs(buttonRect.anchoredPosition.x), 900f, "Node x out of 1920 layout bounds.");
                    Assert.LessOrEqual(Mathf.Abs(buttonRect.anchoredPosition.y), 540f, "Node y out of 1200 layout bounds.");
                }

                for (int i = 0; i < map.Edges.Count; i++)
                {
                    MapEdge edge = map.Edges[i];
                    Assert.IsTrue(
                        view.TryGetEdgeImage(edge.FromNodeId, edge.ToNodeId, out Image lineImage),
                        "Missing edge line image for " + edge);
                    Assert.IsNotNull(lineImage);
                }

                // 重新渲染另一张地图必须完整清理旧节点/旧连线，数量严格匹配。
                RunMapData smallerMap = Generate(CreateLinearCombatConfig());
                var smallerController = new RunMapController(smallerMap);
                view.RenderMap(smallerController);
                Assert.AreEqual(smallerMap.Nodes.Count, view.RenderedNodeCount);
                Assert.AreEqual(smallerMap.Edges.Count, view.RenderedEdgeCount);

                view.SetVisible(false);
                Assert.IsFalse(view.IsVisible);
                view.SetVisible(true);
                Assert.IsTrue(view.IsVisible);
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }
            }
        }

        [Test]
        public void NodeMapPageView_UsesAsciiMarkerOnly_AndMarksAvailablePathEdges()
        {
            NodeMapPageView view = null;
            try
            {
                Assert.AreEqual(">", NodeMapPageView.PathMarkerGlyph, "Path marker must be ASCII '>'.");
                Assert.IsFalse(NodeMapPageView.PathMarkerGlyph.Contains("\u25B6"));

                foreach (MapNodeType nodeType in Enum.GetValues(typeof(MapNodeType)))
                {
                    var sample = new MapNodeData("N_" + nodeType, 0, 0, 0.5f, nodeType, 1);
                    foreach (MapNodeState state in Enum.GetValues(typeof(MapNodeState)))
                    {
                        string text = NodeMapPageView.FormatNodeButtonText(sample, state);
                        StringAssert.DoesNotContain("\u25B6", text);
                        if (state == MapNodeState.Available || state == MapNodeState.Current)
                        {
                            StringAssert.Contains(">", text);
                        }

                        StringAssert.DoesNotContain("\u25B6", NodeMapPageView.FormatNodeTypeLabel(nodeType));
                    }
                }

                view = CreateNodeMapView();
                RunMapData map = Generate(new MapConfig(layerCount: 4, minNodesPerLayer: 2, maxNodesPerLayer: 3, seed: 1717));
                var controller = new RunMapController(map);
                view.RenderMap(controller);

                StringAssert.Contains(">", view.CurrentStatusMessage);
                StringAssert.DoesNotContain("\u25B6", view.CurrentStatusMessage);
                Assert.AreEqual(0, view.ActivePathMarkerCount, "No current node yet, so no available path edge markers.");

                for (int i = 0; i < map.Nodes.Count; i++)
                {
                    Assert.IsTrue(view.TryGetNodeLabel(map.Nodes[i].NodeId, out string label));
                    StringAssert.DoesNotContain("\u25B6", label);
                }

                Assert.IsTrue(controller.TryEnterNode("L0_N0"));
                Assert.IsTrue(controller.CompleteCurrentNode());
                view.RenderMap(controller);

                IReadOnlyList<MapNodeData> available = controller.GetAvailableNextNodes();
                Assert.Greater(available.Count, 0);
                Assert.AreEqual(available.Count, view.ActivePathMarkerCount);
                Assert.Greater(view.ActivePathMarkerCount, 0);

                StringAssert.Contains(">", view.CurrentStatusMessage);
                StringAssert.DoesNotContain("\u25B6", view.CurrentStatusMessage);

                for (int i = 0; i < available.Count; i++)
                {
                    string toId = available[i].NodeId;
                    Assert.IsTrue(
                        view.TryGetEdgeMarkerText(controller.CurrentNodeId, toId, out string marker),
                        $"Available path edge {controller.CurrentNodeId}->{toId} must show marker.");
                    Assert.AreEqual(">", marker);
                    Assert.IsFalse(marker.Contains("\u25B6"));
                }

                // 已通节点按钮不显示可选箭头，但已通文本明确。
                Assert.IsTrue(view.TryGetNodeLabel("L0_N0", out string clearedLabel));
                StringAssert.Contains("[已通]", clearedLabel);
                StringAssert.DoesNotContain(">", clearedLabel);
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }
            }
        }

        [Test]
        public void NodeMapPageView_ButtonInteractableAndColors_DifferentiateAllStates()
        {
            NodeMapPageView view = null;
            try
            {
                view = CreateNodeMapView();
                var controller = new RunMapController(CreateBranchingMap());
                view.RenderMap(controller);

                // 初始：首层 Available 可点，未来 Locked 不可点。
                Assert.IsTrue(view.TryGetNodeButton("L0_N0", out Button l0n0));
                Assert.IsTrue(view.TryGetNodeButton("L0_N1", out Button l0n1));
                Assert.IsTrue(view.TryGetNodeButton("L1_N0", out Button l1n0));
                Assert.IsTrue(l0n0.interactable);
                Assert.IsTrue(l0n1.interactable);
                Assert.IsFalse(l1n0.interactable);

                Assert.IsTrue(view.TryGetRenderedNodeState("L0_N0", out MapNodeState state));
                Assert.AreEqual(MapNodeState.Available, state);
                Assert.IsTrue(view.TryGetRenderedNodeState("L1_N0", out state));
                Assert.AreEqual(MapNodeState.Locked, state);

                Assert.IsTrue(view.TryGetNodeFillColor("L0_N0", out Color availableColor));
                Assert.IsTrue(view.TryGetNodeFillColor("L2_BOSS", out Color lockedColor));
                Assert.IsFalse(ColorsEqual(availableColor, lockedColor), "Available and Locked fills must differ.");
                Assert.IsTrue(view.TryGetNodeLabel("L0_N0", out string availableLabel));
                StringAssert.Contains("可选", availableLabel);
                Assert.IsTrue(view.TryGetNodeLabel("L2_BOSS", out string lockedLabel));
                StringAssert.Contains("[未解锁]", lockedLabel);

                // 进入首层节点：Current 态不可点且配色不同。
                Assert.IsTrue(controller.TryEnterNode("L0_N0"));
                view.RenderMap(controller);
                Assert.IsTrue(view.TryGetNodeButton("L0_N0", out l0n0));
                Assert.IsFalse(l0n0.interactable, "Current node button must not be clickable.");
                Assert.IsTrue(view.TryGetRenderedNodeState("L0_N0", out state));
                Assert.AreEqual(MapNodeState.Current, state);
                Assert.IsTrue(view.TryGetNodeFillColor("L0_N0", out Color currentColor));
                Assert.IsFalse(ColorsEqual(currentColor, availableColor), "Current fill must differ from Available fill.");
                Assert.IsTrue(view.TryGetNodeLabel("L0_N0", out string currentLabel));
                StringAssert.Contains("[进行中]", currentLabel);

                // 通关首层：Next 层 Available、未选同层 Skipped、更远可达 Locked、已通 Cleared。
                Assert.IsTrue(controller.CompleteCurrentNode());
                view.RenderMap(controller);

                Assert.IsTrue(view.TryGetNodeButton("L0_N0", out l0n0));
                Assert.IsTrue(view.TryGetNodeButton("L0_N1", out l0n1));
                Assert.IsTrue(view.TryGetNodeButton("L1_N0", out l1n0));
                Assert.IsTrue(view.TryGetNodeButton("L1_N1", out Button l1n1));
                Assert.IsTrue(view.TryGetNodeButton("L1_N2", out Button l1n2));
                Assert.IsTrue(view.TryGetNodeButton("L2_BOSS", out Button boss));

                Assert.IsFalse(l0n0.interactable);
                Assert.IsFalse(l0n1.interactable);
                Assert.IsTrue(l1n0.interactable);
                Assert.IsTrue(l1n1.interactable);
                Assert.IsFalse(l1n2.interactable);
                Assert.IsFalse(boss.interactable);

                Assert.IsTrue(view.TryGetRenderedNodeState("L0_N0", out state));
                Assert.AreEqual(MapNodeState.Cleared, state);
                Assert.IsTrue(view.TryGetRenderedNodeState("L0_N1", out state));
                Assert.AreEqual(MapNodeState.Skipped, state);
                Assert.IsTrue(view.TryGetRenderedNodeState("L1_N0", out state));
                Assert.AreEqual(MapNodeState.Available, state);
                Assert.IsTrue(view.TryGetRenderedNodeState("L1_N2", out state));
                Assert.AreEqual(MapNodeState.Skipped, state);
                Assert.IsTrue(view.TryGetRenderedNodeState("L2_BOSS", out state));
                Assert.AreEqual(MapNodeState.Locked, state);

                Assert.IsTrue(view.TryGetNodeFillColor("L0_N0", out Color clearedColor));
                Assert.IsTrue(view.TryGetNodeFillColor("L1_N0", out Color nextAvailableColor));
                Assert.IsTrue(view.TryGetNodeFillColor("L0_N1", out Color skippedColor));
                Assert.IsTrue(view.TryGetNodeFillColor("L2_BOSS", out Color futureLockedColor));

                Assert.IsFalse(ColorsEqual(nextAvailableColor, clearedColor), "Available vs Cleared fill must differ.");
                Assert.IsFalse(ColorsEqual(nextAvailableColor, skippedColor), "Available vs Skipped fill must differ.");
                Assert.IsFalse(ColorsEqual(nextAvailableColor, futureLockedColor), "Available vs Locked fill must differ.");
                Assert.IsFalse(ColorsEqual(clearedColor, skippedColor), "Cleared vs Skipped fill must differ.");
                Assert.IsFalse(ColorsEqual(clearedColor, futureLockedColor), "Cleared vs Locked fill must differ.");
                Assert.IsFalse(ColorsEqual(skippedColor, futureLockedColor), "Skipped vs Locked fill must differ.");
                Assert.IsFalse(ColorsEqual(currentColor, clearedColor), "Current vs Cleared fill must differ.");
                Assert.IsFalse(ColorsEqual(currentColor, futureLockedColor), "Current vs Locked fill must differ.");

                Assert.IsTrue(view.TryGetNodeLabel("L0_N0", out string clearedText));
                StringAssert.Contains("[已通]", clearedText);
                Assert.IsTrue(view.TryGetNodeLabel("L0_N1", out string skippedText));
                StringAssert.Contains("[跳过]", skippedText);
                Assert.IsTrue(view.TryGetNodeLabel("L2_BOSS", out string lockedText));
                StringAssert.Contains("[未解锁]", lockedText);

                // 占位弹窗显示/隐藏与页面隐藏时自动收起。
                MapNodeData placeholderNode = controller.Map.GetNode("L1_N0");
                view.ShowPlaceholderModal(placeholderNode);
                Assert.IsTrue(view.IsPlaceholderModalVisible);
                view.HidePlaceholderModal();
                Assert.IsFalse(view.IsPlaceholderModalVisible);
                view.ShowPlaceholderModal(placeholderNode);
                Assert.IsTrue(view.IsPlaceholderModalVisible);
                view.SetVisible(false);
                Assert.IsFalse(view.IsPlaceholderModalVisible);
                view.SetVisible(true);

                Assert.Throws<ArgumentNullException>(() => view.RenderMap((IRunMapController)null));
                Assert.Throws<ArgumentNullException>(() => view.RenderMap((IRunMapData)null, controller.GetStateSnapshot()));
                Assert.Throws<ArgumentNullException>(() => view.RenderMap(controller.Map, null));
                Assert.Throws<ArgumentNullException>(() => view.ShowPlaceholderModal(null));
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }
            }
        }

        [Test]
        public void NodeMapPageView_RaisesNavigationAndPlaceholderEvents()
        {
            NodeMapPageView view = null;
            try
            {
                view = CreateNodeMapView();
                var controller = new RunMapController(CreateBranchingMap());
                view.RenderMap(controller);

                string selectedNodeId = null;
                int continueRequested = 0;
                int returnRequested = 0;
                int settingsRequested = 0;
                view.NodeSelected += id => selectedNodeId = id;
                view.PlaceholderContinueRequested += () => continueRequested++;
                view.ReturnToStartRequested += () => returnRequested++;
                view.SettingsRequested += () => settingsRequested++;

                Assert.IsTrue(view.TryGetNodeButton("L0_N0", out Button nodeButton));
                nodeButton.onClick.Invoke();
                Assert.AreEqual("L0_N0", selectedNodeId);

                var returnButton = GetPrivateField<Button>(view, "returnToStartButton");
                var settingsButton = GetPrivateField<Button>(view, "settingsButton");
                Assert.IsNotNull(returnButton);
                Assert.IsNotNull(settingsButton);
                returnButton.onClick.Invoke();
                settingsButton.onClick.Invoke();
                Assert.AreEqual(1, returnRequested);
                Assert.AreEqual(1, settingsRequested);

                view.ShowPlaceholderModal(controller.Map.GetNode("L1_N0"));
                var continueButton = GetPrivateField<Button>(view, "_runtimePlaceholderContinueButton");
                Assert.IsNotNull(continueButton);
                continueButton.onClick.Invoke();
                Assert.AreEqual(1, continueRequested);
            }
            finally
            {
                if (view != null)
                {
                    DestroySafe(view.gameObject);
                }
            }
        }

        [Test]
        public void GameSessionPresenter_StartNodeMapRun_BattleNodePassesSeedAndDrivesEncounter()
        {
            GameObject host = null;
            NodeMapPageView view = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host, out MainBattleView _);
                view = CreateNodeMapView();
                presenter.SetNodeMapPageView(view);

                MapConfig config = CreateLinearCombatConfig();
                RunMapData expectedMap = Generate(config);
                AssertLayerAll(expectedMap, 0, MapNodeType.Battle);
                AssertLayerAll(expectedMap, 1, MapNodeType.Elite);
                AssertLayerAll(expectedMap, 2, MapNodeType.Boss);

                var launched = new List<MapBattleLaunchContext>();
                var placeholderEntered = new List<MapNodeData>();
                presenter.MapBattleLaunching += c => launched.Add(c);
                presenter.MapPlaceholderNodeEntered += n => placeholderEntered.Add(n);

                presenter.StartNodeMapRun(config);

                Assert.IsTrue(presenter.IsNodeMapMode);
                Assert.IsNotNull(presenter.RunMapController);
                Assert.AreEqual(config.Seed, presenter.RunMapController.Map.Seed);
                Assert.AreEqual(3, presenter.RunMapController.Map.LayerCount);
                Assert.AreEqual(expectedMap.Nodes.Count, view.RenderedNodeCount);
                Assert.AreEqual(expectedMap.Edges.Count, view.RenderedEdgeCount);
                Assert.IsTrue(view.IsVisible);
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
                Assert.AreEqual(0, presenter.LastAppliedBattleSeed);

                // 通过 View 按钮点击打通 View -> Presenter 桥接。
                Assert.IsTrue(view.TryGetNodeButton("L0_N0", out Button battleButton));
                Assert.IsTrue(battleButton.interactable);
                battleButton.onClick.Invoke();

                MapNodeData battleNode = expectedMap.GetNode("L0_N0");
                Assert.IsNotNull(presenter.ActiveMapNode);
                Assert.AreEqual("L0_N0", presenter.ActiveMapNode.NodeId);
                Assert.AreEqual(MapNodeType.Battle, presenter.ActiveMapNode.NodeType);
                Assert.IsNotNull(presenter.ActiveMapBattleContext);
                MapBattleLaunchContext context = presenter.ActiveMapBattleContext;
                Assert.AreEqual("L0_N0", context.NodeId);
                Assert.AreEqual(MapNodeType.Battle, context.NodeType);
                Assert.AreEqual(battleNode.BattleSeed, context.BattleSeed);
                Assert.AreEqual(1, context.EncounterStageIndex);
                Assert.IsFalse(context.IsElite);
                Assert.IsFalse(context.IsBoss);
                Assert.AreEqual(battleNode.BattleSeed, presenter.LastAppliedBattleSeed);
                Assert.AreEqual(1, launched.Count);
                Assert.AreEqual("L0_N0", launched[0].NodeId);
                Assert.AreEqual(battleNode.BattleSeed, launched[0].BattleSeed);
                Assert.AreEqual(0, placeholderEntered.Count, "Combat node must not trigger placeholder callback.");

                Assert.IsFalse(view.IsVisible, "Map view should hide while combat encounter is prepared.");
                Assert.IsTrue(presenter.RunMapController.IsCurrentNodeInProgress);
                Assert.AreEqual("L0_N0", presenter.RunMapController.CurrentNodeId);
                Assert.AreEqual(MapNodeState.Current, presenter.RunMapController.GetNodeState("L0_N0"));

                // 验证战斗随机源确实用节点 battleSeed 重置。
                var actualRandom = GetPrivateField<IRandomSource>(presenter, "_random");
                var expectedRandom = new SeededRandomSource(battleNode.BattleSeed);
                for (int i = 0; i < 5; i++)
                {
                    Assert.AreEqual(
                        expectedRandom.NextInclusive(1, 1000000),
                        actualRandom.NextInclusive(1, 1000000),
                        "Session random must be re-seeded with node BattleSeed.");
                }

                // 验证遭遇编组已按首层 Battle 档位构建（Stage 1 敌军）。
                var enemyUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_enemyUnits");
                var playerUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_playerUnits");
                Assert.AreEqual(3, enemyUnits.Count);
                Assert.IsTrue(enemyUnits.All(u => u.InstanceId.StartsWith("S1_", StringComparison.Ordinal)));
                // T18.1：开局保持空阵型，玩家需手动布阵后才可开战；备战池仍随机化并含前排候选。
                Assert.AreEqual(0, playerUnits.Count);
                Assert.AreEqual(0, presenter.PlayerDeployedSnapshot.Count);
                Assert.Greater(presenter.PlayerRoster.Count, 0);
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
        public void GameSessionPresenter_EliteAndBossProgression_BossWinCompletesRunAndCanRestart()
        {
            GameObject host = null;
            NodeMapPageView view = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host, out MainBattleView _);
                view = CreateNodeMapView();
                presenter.SetNodeMapPageView(view);

                MapConfig config = CreateLinearCombatConfig();
                RunMapData map = Generate(config);
                var launched = new List<MapBattleLaunchContext>();
                presenter.MapBattleLaunching += c => launched.Add(c);

                presenter.StartNodeMapRun(config);
                IRunMapController controller = presenter.RunMapController;

                // 1) Layer 0 Battle
                Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                Assert.AreEqual(1, presenter.ActiveMapBattleContext.EncounterStageIndex);
                Assert.IsFalse(presenter.ActiveMapBattleContext.IsElite);
                InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                Assert.IsFalse(controller.IsCurrentNodeInProgress);
                CollectionAssert.AreEqual(new[] { "L0_N0" }, controller.ClearedNodeIds.ToArray());
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
                Assert.IsTrue(view.IsVisible);
                Assert.AreEqual(map.Nodes.Count, view.RenderedNodeCount);
                Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L0_N0"));
                Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L1_N0"));

                // 2) Layer 1 Elite：映射为 Stage 2 精英遭遇。
                Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                MapNodeData eliteNode = map.GetNode("L1_N0");
                Assert.AreEqual(MapNodeType.Elite, eliteNode.NodeType);
                Assert.AreEqual(eliteNode.BattleSeed, presenter.ActiveMapBattleContext.BattleSeed);
                Assert.AreEqual(eliteNode.BattleSeed, presenter.LastAppliedBattleSeed);
                Assert.AreEqual(MapNodeType.Elite, presenter.ActiveMapBattleContext.NodeType);
                Assert.AreEqual(2, presenter.ActiveMapBattleContext.EncounterStageIndex);
                Assert.IsTrue(presenter.ActiveMapBattleContext.IsElite);
                Assert.IsFalse(presenter.ActiveMapBattleContext.IsBoss);
                Assert.AreEqual(2, launched.Count);
                Assert.AreEqual(2, launched[1].EncounterStageIndex);

                var enemyUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_enemyUnits");
                Assert.AreEqual(4, enemyUnits.Count, "Elite encounter should use the 4-unit elite formation.");
                Assert.IsTrue(enemyUnits.All(u => u.InstanceId.StartsWith("S2_", StringComparison.Ordinal)));
                Assert.IsNull(GetPrivateField<ICharacterBase>(presenter, "_currentBoss"));

                InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0" }, controller.ClearedNodeIds.ToArray());
                Assert.AreEqual(MapNodeState.Available, controller.GetNodeState("L2_BOSS"));

                // 3) Layer 2 Boss：映射为 Stage 3 Boss 遭遇。
                Assert.IsTrue(presenter.TrySelectMapNode("L2_BOSS"));
                MapNodeData bossNode = map.GetNode("L2_BOSS");
                Assert.AreEqual(MapNodeType.Boss, bossNode.NodeType);
                Assert.AreEqual(bossNode.BattleSeed, presenter.ActiveMapBattleContext.BattleSeed);
                Assert.AreEqual(bossNode.BattleSeed, presenter.LastAppliedBattleSeed);
                Assert.AreEqual(3, presenter.ActiveMapBattleContext.EncounterStageIndex);
                Assert.IsTrue(presenter.ActiveMapBattleContext.IsBoss);
                Assert.IsFalse(presenter.ActiveMapBattleContext.IsElite);
                Assert.AreEqual(3, launched.Count);
                Assert.AreEqual("L2_BOSS", launched[2].NodeId);
                Assert.IsNotNull(GetPrivateField<ICharacterBase>(presenter, "_currentBoss"));
                Assert.IsNotNull(GetPrivateField<object>(presenter, "_bossPhaseController"));
                Assert.AreEqual(3, GetPrivateField<List<ICharacterBase>>(presenter, "_enemyUnits").Count);
                Assert.IsTrue(controller.IsCurrentNodeInProgress);
                Assert.IsFalse(controller.IsRunCompleted);

                // 4) Boss 战胜利结算：完成整局。
                var winResult = new BattleResult(
                    BattleOutcome.PlayerWin,
                    TeamSide.Player,
                    totalRounds: 1,
                    playerTurns: 1,
                    enemyTurns: 0,
                    actionLog: new List<BattleActionRecord>());
                InvokePrivate(presenter, "HandleBattlePlaybackFinished", winResult);

                Assert.IsTrue(controller.IsRunCompleted);
                Assert.IsFalse(controller.IsCurrentNodeInProgress);
                CollectionAssert.AreEqual(
                    new[] { "L0_N0", "L1_N0", "L2_BOSS" },
                    controller.ClearedNodeIds.ToArray());
                Assert.IsTrue(controller.GetStateSnapshot().IsRunCompleted);
                Assert.AreEqual(0, controller.GetAvailableNextNodes().Count);
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
                Assert.IsTrue(presenter.IsNodeMapMode);
                Assert.IsFalse(view.IsVisible);

                // 5) 结算主按钮触发新一局节点地图。
                InvokePrivate(presenter, "HandleResultPrimaryActionRequested");
                Assert.IsTrue(presenter.IsNodeMapMode);
                Assert.IsNotNull(presenter.RunMapController);
                Assert.IsFalse(ReferenceEquals(controller, presenter.RunMapController));
                Assert.IsFalse(presenter.RunMapController.IsRunCompleted);
                Assert.IsTrue(view.IsVisible);
                Assert.AreEqual(presenter.RunMapController.Map.Nodes.Count, view.RenderedNodeCount);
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
        public void GameSessionPresenter_PlaceholderNodes_EventRestShop_CompleteLoop()
        {
            MapNodeType[] placeholderTypes = { MapNodeType.Event, MapNodeType.Rest, MapNodeType.Shop };

            for (int t = 0; t < placeholderTypes.Length; t++)
            {
                MapNodeType targetType = placeholderTypes[t];
                GameObject host = null;
                NodeMapPageView view = null;
                try
                {
                    GameSessionPresenter presenter = CreatePresenter(out host, out MainBattleView _);
                    view = CreateNodeMapView();
                    presenter.SetNodeMapPageView(view);

                    MapConfig config = CreateSingleTypeLayerConfig(targetType, 1800 + t);
                    RunMapData map = Generate(config);
                    Assert.AreEqual(MapNodeType.Battle, map.GetNode("L0_N0").NodeType);
                    Assert.AreEqual(targetType, map.GetNode("L1_N0").NodeType);
                    Assert.AreEqual(MapNodeType.Boss, map.GetNode("L2_BOSS").NodeType);

                    var placeholderEvents = new List<MapNodeData>();
                    var launchedEvents = new List<MapBattleLaunchContext>();
                    presenter.MapPlaceholderNodeEntered += n => placeholderEvents.Add(n);
                    presenter.MapBattleLaunching += c => launchedEvents.Add(c);

                    presenter.StartNodeMapRun(config);

                    // 先通关首层战斗节点，到达占位节点可选态。
                    Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                    Assert.AreEqual(1, launchedEvents.Count);
                    InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                    Assert.AreEqual(1, presenter.RunMapController.GetAvailableNextNodes().Count);
                    Assert.AreEqual("L1_N0", presenter.RunMapController.GetAvailableNextNodes()[0].NodeId);

                    // 进入占位节点：不触发战斗启动，触发占位回调并弹出占位弹窗。
                    Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                    Assert.IsNotNull(presenter.ActiveMapNode);
                    Assert.AreEqual("L1_N0", presenter.ActiveMapNode.NodeId);
                    Assert.AreEqual(targetType, presenter.ActiveMapNode.NodeType);
                    Assert.IsFalse(presenter.ActiveMapNode.IsCombatNode);
                    Assert.IsNull(presenter.ActiveMapBattleContext);
                    Assert.AreEqual(1, launchedEvents.Count, "Placeholder node must not launch battle.");
                    Assert.AreEqual(1, placeholderEvents.Count);
                    Assert.AreEqual(targetType, placeholderEvents[0].NodeType);
                    Assert.IsTrue(presenter.RunMapController.IsCurrentNodeInProgress);
                    Assert.IsTrue(view.IsPlaceholderModalVisible);
                    Assert.AreEqual(MapNodeState.Current, presenter.RunMapController.GetNodeState("L1_N0"));
                    Assert.IsTrue(view.TryGetRenderedNodeState("L1_N0", out MapNodeState renderedState));
                    Assert.AreEqual(MapNodeState.Current, renderedState);
                    Assert.IsTrue(view.TryGetNodeButton("L1_N0", out Button placeholderButton));
                    Assert.IsFalse(placeholderButton.interactable);

                    // Event 通过占位弹窗“继续前进”按钮闭环（验证 View -> Presenter 事件桥接）；
                    // Rest / Shop 直接调用 CompleteActivePlaceholderNode 验证公开 API 闭环。
                    if (targetType == MapNodeType.Event)
                    {
                        var continueButton = GetPrivateField<Button>(view, "_runtimePlaceholderContinueButton");
                        Assert.IsNotNull(continueButton);
                        continueButton.onClick.Invoke();
                    }
                    else
                    {
                        Assert.IsTrue(presenter.CompleteActivePlaceholderNode());
                    }

                    Assert.IsNull(presenter.ActiveMapNode);
                    Assert.IsFalse(view.IsPlaceholderModalVisible);
                    Assert.IsFalse(presenter.RunMapController.IsCurrentNodeInProgress);
                    CollectionAssert.AreEqual(new[] { "L0_N0", "L1_N0" }, presenter.RunMapController.ClearedNodeIds.ToArray());
                    Assert.AreEqual(MapNodeState.Cleared, presenter.RunMapController.GetNodeState("L1_N0"));
                    Assert.AreEqual(MapNodeState.Available, presenter.RunMapController.GetNodeState("L2_BOSS"));
                    Assert.IsTrue(view.IsVisible);
                    Assert.IsTrue(view.TryGetRenderedNodeState("L1_N0", out MapNodeState clearedRendered));
                    Assert.AreEqual(MapNodeState.Cleared, clearedRendered);
                    Assert.IsTrue(view.TryGetRenderedNodeState("L2_BOSS", out MapNodeState bossRendered));
                    Assert.AreEqual(MapNodeState.Available, bossRendered);
                    Assert.IsFalse(presenter.CompleteActivePlaceholderNode(), "Placeholder completion is not repeatable.");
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
        }

        [Test]
        public void GameSessionPresenter_RejectsIllegalSelections_AndPlaceholderGuards()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host, out MainBattleView _);
                var placeholderEvents = new List<MapNodeData>();
                var launchedEvents = new List<MapBattleLaunchContext>();
                presenter.MapPlaceholderNodeEntered += n => placeholderEvents.Add(n);
                presenter.MapBattleLaunching += c => launchedEvents.Add(c);

                // 未开启节点地图模式时全部拦截。
                Assert.IsFalse(presenter.TrySelectMapNode("L0_N0"));
                Assert.IsFalse(presenter.CompleteActivePlaceholderNode());

                presenter.StartNodeMapRun(CreateLinearCombatConfig());
                IRunMapController controller = presenter.RunMapController;

                // 初始非法：跨层、未知、空值均不改变状态。
                Assert.IsFalse(presenter.TrySelectMapNode("L1_N0"));
                Assert.IsFalse(presenter.TrySelectMapNode("L2_BOSS"));
                Assert.IsFalse(presenter.TrySelectMapNode("MISSING"));
                Assert.IsFalse(presenter.TrySelectMapNode(null));
                Assert.IsFalse(presenter.TrySelectMapNode(" "));
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(controller.CurrentNodeId);
                Assert.AreEqual(0, launchedEvents.Count);
                Assert.AreEqual(0, placeholderEvents.Count);
                Assert.IsFalse(presenter.CompleteActivePlaceholderNode());

                // 进入战斗节点后进行中重复进入 / 跨层均拦截；占位完成接口对战斗节点返回 false。
                Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                Assert.IsFalse(presenter.TrySelectMapNode("L0_N0"));
                Assert.IsFalse(presenter.TrySelectMapNode("L1_N0"));
                Assert.IsFalse(presenter.CompleteActivePlaceholderNode());
                Assert.AreEqual("L0_N0", controller.CurrentNodeId);
                Assert.IsTrue(controller.IsCurrentNodeInProgress);
                Assert.AreEqual("L0_N0", presenter.ActiveMapNode.NodeId);
                Assert.AreEqual(1, launchedEvents.Count);

                // 通关后尝试跳层进入 Boss 仍被拦截。
                InvokePrivate(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                Assert.IsFalse(presenter.TrySelectMapNode("L2_BOSS"));
                Assert.IsNull(presenter.ActiveMapNode);
                CollectionAssert.AreEqual(new[] { "L1_N0" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void GameSessionPresenter_WithoutNodeMapBinding_FallsBackToLegacyThreeStageFlow()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host, out MainBattleView _);
                Assert.IsNull(GetPrivateField<NodeMapPageView>(presenter, "nodeMapPageView"));
                Assert.IsFalse(presenter.IsNodeMapMode);
                Assert.IsNull(presenter.RunMapController);
                Assert.IsNull(presenter.ActiveMapNode);

                presenter.SetNodeMapPageView(null);
                presenter.StartNewRun();

                Assert.IsFalse(presenter.IsNodeMapMode);
                Assert.IsNull(presenter.RunMapController);
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
                Assert.AreEqual(0, presenter.LastAppliedBattleSeed);
                Assert.IsFalse(presenter.TrySelectMapNode("L0_N0"));
                Assert.IsFalse(presenter.CompleteActivePlaceholderNode());

                var stageManager = GetPrivateField<StageManager>(presenter, "_stageManager");
                Assert.IsNotNull(stageManager);
                Assert.AreEqual(StageState.Stage1, stageManager.CurrentState);
                Assert.AreEqual(1, stageManager.CurrentStageIndex);

                var enemyUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_enemyUnits");
                var playerUnits = GetPrivateField<List<ICharacterBase>>(presenter, "_playerUnits");
                Assert.AreEqual(3, enemyUnits.Count);
                Assert.IsTrue(enemyUnits.All(u => u.InstanceId.StartsWith("S1_", StringComparison.Ordinal)));
                // T18.1：开局保持空阵型，玩家需手动布阵后才可开战；备战池仍随机化并含前排候选。
                Assert.AreEqual(0, playerUnits.Count);
                Assert.AreEqual(0, presenter.PlayerDeployedSnapshot.Count);
                Assert.Greater(presenter.PlayerRoster.Count, 0);

                // 原 3 关流程的关卡状态不受节点地图 API 干扰。
                Assert.IsFalse(presenter.IsNodeMapMode);
                Assert.AreEqual(StageState.Stage1, stageManager.CurrentState);
                Assert.AreEqual(1, stageManager.CurrentStageIndex);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Part 4: 核心层封装与纯净度
        // ==================================================================

        [Test]
        public void CoreAssembly_MapLayer_KeepsNoEngineReferencesAndPureCSharp()
        {
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            Assert.IsTrue(File.Exists(coreAsmdefPath), "Missing StarGrid.Core.asmdef at " + coreAsmdefPath);
            string asmdefText = File.ReadAllText(coreAsmdefPath);
            StringAssert.Contains("\"noEngineReferences\": true", asmdefText);

            string mapDir = Path.Combine(Application.dataPath, "Scripts", "Core", "Map");
            Assert.IsTrue(Directory.Exists(mapDir));
            string[] mapFiles = Directory.GetFiles(mapDir, "*.cs", SearchOption.TopDirectoryOnly);
            Assert.GreaterOrEqual(mapFiles.Length, 4);

            foreach (string file in mapFiles)
            {
                string source = File.ReadAllText(file);
                StringAssert.DoesNotContain("using UnityEngine", source, "Core Map file must not import UnityEngine: " + file);
                StringAssert.DoesNotContain("UnityEngine.", source, "Core Map file must not reference UnityEngine: " + file);
                StringAssert.DoesNotContain("using UnityEditor", source, "Core Map file must not import UnityEditor: " + file);
            }

            Assembly coreAssembly = typeof(RunMapGenerator).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);
            foreach (AssemblyName referenced in coreAssembly.GetReferencedAssemblies())
            {
                StringAssert.DoesNotStartWith("Unity", referenced.Name, "StarGrid.Core must not reference UnityEngine/UnityEditor.");
            }

            Assert.IsInstanceOf<IRunMapGenerator>(new RunMapGenerator());
            Assert.IsInstanceOf<IRunMapController>(new RunMapController(CreateBranchingMap()));
            Assert.IsInstanceOf<IRunMapData>(CreateBranchingMap());
            Assert.IsInstanceOf<IMapConfig>(MapConfig.Default);
        }

        [Test]
        public void CoreMapTypes_AreEncapsulatedWithoutPublicMutableFieldsOrSetters()
        {
            Type[] mapTypes =
            {
                typeof(MapNodeData),
                typeof(MapEdge),
                typeof(MapConfig),
                typeof(RunMapData),
                typeof(RunMapState),
                typeof(MapBattleLaunchContext),
                typeof(RunMapGenerator),
                typeof(RunMapController)
            };

            foreach (Type type in mapTypes)
            {
                Assert.AreEqual("StarGrid.Core", type.Assembly.GetName().Name, type.Name + " must live in StarGrid.Core.");

                FieldInfo[] publicInstanceFields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
                Assert.AreEqual(0, publicInstanceFields.Length, type.Name + " must not expose public mutable fields.");

                FieldInfo[] instanceFields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < instanceFields.Length; i++)
                {
                    Assert.IsTrue(
                        instanceFields[i].IsPrivate,
                        $"{type.Name}.{instanceFields[i].Name} must be private (encapsulation rule).");
                }

                PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
                for (int i = 0; i < properties.Length; i++)
                {
                    Assert.IsNull(
                        properties[i].GetSetMethod(false),
                        $"{type.Name}.{properties[i].Name} must not expose a public setter.");
                }
            }
        }

        [Test]
        public void MapNodes_ConstructorValidation_RejectsInvalidValues()
        {
            Assert.Throws<ArgumentException>(() => { new MapNodeData(" ", 0, 0, 0.5f, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", -1, 0, 0.5f, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", 0, -1, 0.5f, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", 0, 0, -0.01f, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", 0, 0, 1.01f, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", 0, 0, float.NaN, MapNodeType.Battle, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapNodeData("N", 0, 0, 0.5f, (MapNodeType)999, 1); });
            Assert.Throws<ArgumentException>(() => { new MapEdge("A", "A"); });
            Assert.Throws<ArgumentException>(() => { new MapEdge(" ", "B"); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapBattleLaunchContext("N", MapNodeType.Battle, 0, 1, 1, 1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { new MapBattleLaunchContext("N", MapNodeType.Battle, 0, 3, 1, 0); });
            Assert.Throws<ArgumentException>(() => { new MapBattleLaunchContext("N", MapNodeType.Event, 0, 3, 1, 1); });
        }
    }
}
