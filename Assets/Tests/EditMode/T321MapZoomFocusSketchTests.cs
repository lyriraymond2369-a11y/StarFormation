using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Map;
using StarGrid.UI;
using StarGrid.UI.Map;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T32.1 大地图系统升级验收测试：
    /// 1) MAP_DEFAULT_ACT1.json 解析与 12 层连通无交叉无孤岛 DAG 验证；
    /// 2) MapConfigDatabaseJsonLoader 非法参数拦截（layerCount / min>max / 全零权重 / 重复 mapId / U+25B6）；
    /// 3) MapViewportMath 缩放钳制（[0.15, 4.0]）、锚点不漂移、自由画布平移安全校验、节点居中特写；
    /// 4) MapSketchLayer 落笔记录、Undo 撤销恢复、Clear 清空、画笔开关切换 raycastTarget；
    /// 5) NodeMapPageView 动态画布宽度、首帧适应全图（第 1 层~BOSS 全可见）与缩放百分比同步。
    /// </summary>
    public sealed class T321MapZoomFocusSketchTests
    {
        private static string MapsDirectoryPath =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Maps");

        [TearDown]
        public void TearDown()
        {
            MapConfigCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. MAP_DEFAULT_ACT1.json 解析与 12 层 DAG 结构验收
        // ==================================================================

        [Test]
        public void MapDefaultAct1Json_ParsesSuccessfully_AndGeneratesConnected20LayerDag()
        {
            MapConfigCatalog catalog = MapConfigDatabaseJsonLoader.LoadFromDirectory(MapsDirectoryPath);
            Assert.IsNotNull(catalog);
            Assert.IsTrue(catalog.TryGetById(MapConfigCatalog.DefaultAct1MapId, out MapConfigDefinition def));
            Assert.IsNotNull(def);
            Assert.GreaterOrEqual(def.Config.LayerCount, 19, "Act1 large map should have 19..21 layers.");
            Assert.LessOrEqual(def.Config.LayerCount, 21, "Act1 large map should have 19..21 layers.");
            Assert.AreEqual(20, def.Config.LayerCount);
            Assert.IsTrue(def.Config.GuaranteeRestBeforeBoss);
            Assert.IsTrue(def.Config.GuaranteeEventAndRewardOnEveryPath);

            var generator = new RunMapGenerator();
            RunMapData map = generator.Generate(def.Config);

            Assert.AreEqual(20, map.LayerCount);

            // 首层全 Battle
            IReadOnlyList<MapNodeData> startLayer = map.GetLayerNodes(0);
            Assert.AreEqual(1, startLayer.Count);
            Assert.AreEqual(MapNodeType.Battle, startLayer[0].NodeType);

            // 倒数第二层（Layer 10）全 Rest
            IReadOnlyList<MapNodeData> preBossLayer = map.GetLayerNodes(map.LayerCount - 2);
            Assert.GreaterOrEqual(preBossLayer.Count, 1);
            for (int i = 0; i < preBossLayer.Count; i++)
            {
                Assert.AreEqual(MapNodeType.Rest, preBossLayer[i].NodeType);
            }

            // 终层（Layer 11）唯一 Boss
            IReadOnlyList<MapNodeData> bossLayer = map.GetLayerNodes(map.LayerCount - 1);
            Assert.AreEqual(1, bossLayer.Count);
            Assert.AreEqual(MapNodeType.Boss, bossLayer[0].NodeType);
            Assert.AreEqual(map.BossNodeId, bossLayer[0].NodeId);

            // 全连通、无孤岛：每个非 Boss 节点出度 >= 1，每个非首层节点入度 >= 1
            for (int i = 0; i < map.Nodes.Count; i++)
            {
                MapNodeData node = map.Nodes[i];
                if (node.LayerIndex > 0)
                {
                    Assert.GreaterOrEqual(
                        map.GetPreviousNodeIds(node.NodeId).Count,
                        1,
                        $"Node {node.NodeId} has no incoming edge.");
                }

                if (node.LayerIndex < map.LayerCount - 1)
                {
                    Assert.GreaterOrEqual(
                        map.GetNextNodeIds(node.NodeId).Count,
                        1,
                        $"Node {node.NodeId} has no outgoing edge.");
                }
            }

            // 层间连边零交叉
            for (int layer = 0; layer < map.LayerCount - 1; layer++)
            {
                var layerEdges = new List<(int fromCol, int toCol)>();
                IReadOnlyList<MapNodeData> nodesInLayer = map.GetLayerNodes(layer);
                for (int i = 0; i < nodesInLayer.Count; i++)
                {
                    MapNodeData from = nodesInLayer[i];
                    IReadOnlyList<string> nextIds = map.GetNextNodeIds(from.NodeId);
                    for (int n = 0; n < nextIds.Count; n++)
                    {
                        MapNodeData to = map.GetNode(nextIds[n]);
                        Assert.AreEqual(layer + 1, to.LayerIndex);
                        layerEdges.Add((from.ColumnIndex, to.ColumnIndex));
                    }
                }

                for (int a = 0; a < layerEdges.Count; a++)
                {
                    for (int b = a + 1; b < layerEdges.Count; b++)
                    {
                        bool crosses = (layerEdges[a].fromCol < layerEdges[b].fromCol && layerEdges[a].toCol > layerEdges[b].toCol)
                            || (layerEdges[a].fromCol > layerEdges[b].fromCol && layerEdges[a].toCol < layerEdges[b].toCol);
                        Assert.IsFalse(crosses, $"Layer {layer}->{layer + 1} has crossing edges.");
                    }
                }
            }
        }

        [Test]
        public void MapConfigDefault_RemainsSixLayers_ZeroRegression()
        {
            Assert.AreEqual(6, MapConfig.Default.LayerCount);
            Assert.AreEqual(6, MapConfig.DefaultLayerCount);
        }

        // ==================================================================
        // 2. MapConfigDatabaseJsonLoader 非法输入拦截与 Catalog 隔离
        // ==================================================================

        [Test]
        public void MapConfigDatabaseJsonLoader_RejectsInvalidLayerCount()
        {
            string tooFew = @"{ ""mapId"": ""M_LOW"", ""displayName"": ""低层"", ""layerCount"": 1 }";
            string tooMany = @"{ ""mapId"": ""M_HIGH"", ""displayName"": ""超高层"", ""layerCount"": 31 }";

            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.ParseMapConfig(tooFew, "low.json"));
            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.ParseMapConfig(tooMany, "high.json"));
        }

        [Test]
        public void MapConfigDatabaseJsonLoader_RejectsMinGreaterThanMax_AndZeroTotalWeights()
        {
            string badRange = @"{
                ""mapId"": ""M_RANGE"",
                ""displayName"": ""非法区间"",
                ""layerCount"": 12,
                ""minNodesPerLayer"": 5,
                ""maxNodesPerLayer"": 3
            }";

            string zeroWeights = @"{
                ""mapId"": ""M_ZERO"",
                ""displayName"": ""全零权重"",
                ""layerCount"": 12,
                ""battleWeight"": 0,
                ""eliteWeight"": 0,
                ""eventWeight"": 0,
                ""restWeight"": 0,
                ""shopWeight"": 0,
                ""rewardWeight"": 0
            }";

            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.ParseMapConfig(badRange, "range.json"));
            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.ParseMapConfig(zeroWeights, "zero.json"));
        }

        [Test]
        public void MapConfigDatabaseJsonLoader_RejectsDuplicateMapId_AndForbiddenTriangleChar()
        {
            string validA = @"{ ""mapId"": ""MAP_DUP"", ""displayName"": ""地图A"", ""layerCount"": 11 }";
            string validB = @"{ ""mapId"": ""MAP_DUP"", ""displayName"": ""地图B"", ""layerCount"": 13 }";

            var pairList = new[]
            {
                new KeyValuePair<string, string>("a.json", validA),
                new KeyValuePair<string, string>("b.json", validB)
            };

            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.LoadFromNamedJsonTexts(pairList));

            string badGlyph = "{ \"mapId\": \"MAP_BAD\", \"displayName\": \"禁符\u25B6\", \"layerCount\": 12 }";
            Assert.Throws<MapDataValidationException>(() => MapConfigDatabaseJsonLoader.ParseMapConfig(badGlyph, "bad.json"));
        }

        [Test]
        public void MapConfigCatalog_SetDefaultAndResetDefault_IsolateProperly()
        {
            Assert.IsFalse(MapConfigCatalog.HasInjectedDefault);
            Assert.IsTrue(MapConfigCatalog.Default.TryGetById(MapConfigCatalog.DefaultAct1MapId, out _));

            MapConfigDefinition customDef = MapConfigDatabaseJsonLoader.ParseMapConfig(
                @"{ ""mapId"": ""MAP_CUSTOM_13"", ""displayName"": ""十三层星域"", ""layerCount"": 13 }");
            var customCatalog = new MapConfigCatalog(new[] { customDef });

            MapConfigCatalog.SetDefault(customCatalog);
            Assert.IsTrue(MapConfigCatalog.HasInjectedDefault);
            Assert.IsTrue(MapConfigCatalog.Default.TryGetById("MAP_CUSTOM_13", out MapConfigDefinition fetched));
            Assert.AreEqual(13, fetched.Config.LayerCount);

            MapConfigCatalog.ResetDefault();
            Assert.IsFalse(MapConfigCatalog.HasInjectedDefault);
            Assert.IsFalse(MapConfigCatalog.Default.TryGetById("MAP_CUSTOM_13", out _));
        }

        // ==================================================================
        // 3. MapViewportMath 缩放 / 锚点不漂移 / 平移边界 / 居中特写
        // ==================================================================

        [Test]
        public void MapViewportMath_ClampZoom_EnforcesBounds()
        {
            Assert.AreEqual(0.15f, MapViewportMath.MinZoom, 0.0001f);
            Assert.AreEqual(4.0f, MapViewportMath.MaxZoom, 0.0001f);
            Assert.AreEqual(MapViewportMath.MinZoom, MapViewportMath.ClampZoom(0.05f), 0.0001f);
            Assert.AreEqual(MapViewportMath.MaxZoom, MapViewportMath.ClampZoom(6.00f), 0.0001f);
            Assert.AreEqual(0.25f, MapViewportMath.ClampZoom(0.25f), 0.0001f);
            Assert.AreEqual(1.35f, MapViewportMath.ClampZoom(1.35f), 0.0001f);
            Assert.AreEqual(3.50f, MapViewportMath.ClampZoom(3.50f), 0.0001f);
            Assert.AreEqual(MapViewportMath.DefaultZoom, MapViewportMath.ClampZoom(float.NaN), 0.0001f);
            Assert.AreEqual(MapViewportMath.DefaultZoom, MapViewportMath.ClampZoom(float.PositiveInfinity), 0.0001f);
            Assert.AreEqual(MapViewportMath.DefaultZoom, MapViewportMath.ClampZoom(float.NegativeInfinity), 0.0001f);
        }

        [Test]
        public void MapViewportMath_ZoomAroundAnchor_KeepsWorldPointScreenPositionFixed()
        {
            var viewportSize = new Vector2(1200f, 800f);
            var contentSize = new Vector2(2850f, 1000f);
            var initialOffset = new Vector2(120f, -40f);
            float initialZoom = 1.0f;
            var anchorViewportPos = new Vector2(220f, -95f);

            Vector2 worldPointBefore = (anchorViewportPos - initialOffset) / initialZoom;

            // 大幅放大至 3.25x，锚点世界坐标在视口内零漂移
            Vector2 zoomInOffset = MapViewportMath.ComputeZoomAroundAnchor(
                initialOffset,
                initialZoom,
                targetZoom: 3.25f,
                anchorViewportLocalPos: anchorViewportPos,
                viewportSize: viewportSize,
                contentSize: contentSize,
                out float clampedZoomIn);

            Assert.AreEqual(3.25f, clampedZoomIn, 0.0001f);
            Vector2 screenPosAfterZoomIn = zoomInOffset + (worldPointBefore * clampedZoomIn);
            Assert.AreEqual(anchorViewportPos.x, screenPosAfterZoomIn.x, 0.01f);
            Assert.AreEqual(anchorViewportPos.y, screenPosAfterZoomIn.y, 0.01f);

            // 缩小至 0.25x（内容小于视口），自由画布模式下仍零漂移
            Vector2 zoomOutOffset = MapViewportMath.ComputeZoomAroundAnchor(
                zoomInOffset,
                clampedZoomIn,
                targetZoom: 0.25f,
                anchorViewportLocalPos: anchorViewportPos,
                viewportSize: viewportSize,
                contentSize: contentSize,
                out float clampedZoomOut);

            Assert.AreEqual(0.25f, clampedZoomOut, 0.0001f);
            Vector2 screenPosAfterZoomOut = zoomOutOffset + (worldPointBefore * clampedZoomOut);
            Assert.AreEqual(anchorViewportPos.x, screenPosAfterZoomOut.x, 0.01f);
            Assert.AreEqual(anchorViewportPos.y, screenPosAfterZoomOut.y, 0.01f);
        }

        [Test]
        public void MapViewportMath_ClampPanOffset_AllowsFreePan_AndSanitizesNonFiniteValues()
        {
            var viewportSize = new Vector2(1200f, 800f);
            var largeContent = new Vector2(2850f, 1000f);
            float zoom = 1.0f;

            // 取消硬性平移边界：超大 X / Y 位移原样保留，不再被视口尺寸锁死
            Vector2 freeHigh = MapViewportMath.ClampPanOffset(new Vector2(5000f, 3200f), zoom, viewportSize, largeContent);
            Assert.AreEqual(5000f, freeHigh.x, 0.001f);
            Assert.AreEqual(3200f, freeHigh.y, 0.001f);

            Vector2 freeLow = MapViewportMath.ClampPanOffset(new Vector2(-4200f, -2600f), zoom, viewportSize, largeContent);
            Assert.AreEqual(-4200f, freeLow.x, 0.001f);
            Assert.AreEqual(-2600f, freeLow.y, 0.001f);

            // 缩放后内容小于视口时，依然允许四向自由平移（不再锁死在 0）
            Vector2 freeSmall = MapViewportMath.ClampPanOffset(new Vector2(300f, -200f), 0.25f, viewportSize, new Vector2(1200f, 800f));
            Assert.AreEqual(300f, freeSmall.x, 0.001f);
            Assert.AreEqual(-200f, freeSmall.y, 0.001f);

            // NaN / Infinity 安全归零
            Vector2 safeNan = MapViewportMath.ClampPanOffset(new Vector2(float.NaN, float.PositiveInfinity), zoom, viewportSize, largeContent);
            Assert.AreEqual(0f, safeNan.x, 0.001f);
            Assert.AreEqual(0f, safeNan.y, 0.001f);

            Vector2 safeNegInf = MapViewportMath.ClampPanOffset(new Vector2(float.NegativeInfinity, 180f), zoom, viewportSize, largeContent);
            Assert.AreEqual(0f, safeNegInf.x, 0.001f);
            Assert.AreEqual(180f, safeNegInf.y, 0.001f);
        }

        [Test]
        public void MapViewportMath_FocusOnPosition_CentersTargetNodeWithinBounds()
        {
            var viewportSize = new Vector2(1200f, 800f);
            var contentSize = new Vector2(2850f, 1000f);
            var targetLocalPos = new Vector2(300f, -80f);

            Vector2 focusOffset = MapViewportMath.ComputeFocusOffset(
                targetLocalPos,
                MapViewportMath.DefaultFocusZoom,
                viewportSize,
                contentSize,
                out float clampedZoom);

            Assert.AreEqual(MapViewportMath.DefaultFocusZoom, clampedZoom, 0.0001f);
            Vector2 renderedViewportPos = focusOffset + (targetLocalPos * clampedZoom);
            Assert.AreEqual(0f, renderedViewportPos.x, 0.01f);
            Assert.AreEqual(0f, renderedViewportPos.y, 0.01f);
        }

        // ==================================================================
        // 4. MapSketchLayer 落笔 / Undo / Clear / 画笔开关切换 raycastTarget
        // ==================================================================

        [Test]
        public void MapSketchLayer_StrokeUndoClearAndRaycastToggle_WorkCorrectly()
        {
            var go = new GameObject("T321_SketchTest", typeof(RectTransform));
            try
            {
                MapSketchLayer sketch = go.AddComponent<MapSketchLayer>();
                sketch.InitializeIfNeeded(256, 128);

                // T32.1.1：默认启用左键拖动绘制，但 raycastTarget 始终为 false 以免阻挡下方节点单击与悬停
                Assert.IsTrue(sketch.IsDrawingEnabled);
                Assert.IsFalse(sketch.IsRaycastBlocking);

                // 关闭画笔总开关后仍保持不阻挡穿透
                sketch.SetDrawingEnabled(false);
                Assert.IsFalse(sketch.IsDrawingEnabled);
                Assert.IsFalse(sketch.IsRaycastBlocking);

                // 重新开启画笔模式
                sketch.SetDrawingEnabled(true);
                Assert.IsTrue(sketch.IsDrawingEnabled);
                Assert.IsFalse(sketch.IsRaycastBlocking);

                // 切换战术色（青蓝 -> 琥珀 -> 玫红 -> 青蓝）
                Assert.AreEqual(0, sketch.ActiveColorIndex);
                Assert.AreEqual(1, sketch.CycleNextColor());
                Assert.AreEqual(2, sketch.CycleNextColor());
                Assert.AreEqual(0, sketch.CycleNextColor());

                // 绘制两笔
                var p1 = new Vector2(0.25f, 0.50f);
                var p2 = new Vector2(0.75f, 0.50f);
                sketch.AddStroke(new[] { p1, new Vector2(0.35f, 0.50f) }, colorIndex: 0, brushRadius: 3);
                sketch.AddStroke(new[] { p2, new Vector2(0.85f, 0.50f) }, colorIndex: 1, brushRadius: 3);

                Assert.AreEqual(2, sketch.StrokeCount);
                Assert.Greater(sketch.SamplePixelAtNormalized(p1).a, 0);
                Assert.Greater(sketch.SamplePixelAtNormalized(p2).a, 0);

                // Undo 撤销第二笔：p2 恢复透明，p1 保留
                Assert.IsTrue(sketch.UndoLastStroke());
                Assert.AreEqual(1, sketch.StrokeCount);
                Assert.Greater(sketch.SamplePixelAtNormalized(p1).a, 0);
                Assert.AreEqual(0, sketch.SamplePixelAtNormalized(p2).a);

                // Clear 清空全部笔触：p1 亦恢复透明
                sketch.ClearAllStrokes();
                Assert.AreEqual(0, sketch.StrokeCount);
                Assert.AreEqual(0, sketch.SamplePixelAtNormalized(p1).a);
                Assert.IsFalse(sketch.UndoLastStroke());

                // 关闭画笔模式恢复穿透
                sketch.SetDrawingEnabled(false);
                Assert.IsFalse(sketch.IsRaycastBlocking);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ==================================================================
        // 5. NodeMapPageView 动态画布宽度与聚焦定位
        // ==================================================================

        [Test]
        public void NodeMapPageView_DynamicContentWidth_GrowsFor12Layers_AndSupportsFocus()
        {
            var host = new GameObject("T321_NodeMapViewHost", typeof(RectTransform));
            try
            {
                RectTransform hostRect = host.GetComponent<RectTransform>();
                hostRect.sizeDelta = new Vector2(NodeMapPageView.ReferenceWidth, NodeMapPageView.ReferenceHeight);

                NodeMapPageView view = host.AddComponent<NodeMapPageView>();
                view.InitializeIfNeeded();

                var generator = new RunMapGenerator();

                // 渲染 6 层旧地图
                RunMapData map6 = generator.Generate(MapConfig.Default.WithSeed(32106));
                var ctrl6 = new RunMapController(map6);
                view.RenderMap(ctrl6);
                float width6 = view.RenderedContentWidth;

                // 渲染 12 层大地图
                MapConfig config12 = MapConfigCatalog.CreateDefault().GetById(MapConfigCatalog.DefaultAct1MapId).WithSeed(32112);
                RunMapData map12 = generator.Generate(config12);
                var ctrl12 = new RunMapController(map12);
                view.RenderMap(ctrl12);
                float width12 = view.RenderedContentWidth;

                Assert.Greater(width12, width6 + 800f, $"12-layer width ({width12}) should be significantly wider than 6-layer width ({width6}).");
                Assert.GreaterOrEqual(width12, 2600f);
                Assert.IsNotNull(view.ViewportController);
                Assert.IsNotNull(view.SketchLayer);
                Assert.IsFalse(view.SketchLayer.IsRaycastBlocking);

                // T32.1.2：12 层地图 RenderMap 后首帧默认适应全图，CurrentZoom == ComputeFitZoom
                Vector2 vpSize = view.MapViewportRect.rect.size;
                Vector2 contentSize = view.MapContentRect.sizeDelta;
                float expectedFitZoom = MapViewportMath.ComputeFitZoom(vpSize, contentSize);
                Assert.AreEqual(expectedFitZoom, view.ViewportController.CurrentZoom, 0.001f, "First frame of 12-layer map should fit entire map.");
                Assert.AreEqual(Vector2.zero, view.ViewportController.CurrentOffset);

                // 顶部 _zoomPercentText 必须同步显示真实缩放百分比（非固定 100%）
                string expectedFitPercent = $"{Mathf.RoundToInt(expectedFitZoom * 100f)}%";
                Assert.AreEqual(expectedFitPercent, view.CurrentZoomPercentText);
                Assert.AreNotEqual("100%", view.CurrentZoomPercentText);

                // 第 1 层节点在左侧、BOSS 节点在右侧，首帧均落在视口左右边界内
                string firstLayerNodeId = map12.GetLayerNodes(0)[0].NodeId;
                Assert.IsTrue(view.TryGetNodeLocalPosition(firstLayerNodeId, out Vector2 firstLayerLocalPos));
                Assert.IsTrue(view.TryGetNodeLocalPosition(map12.BossNodeId, out Vector2 bossLocalPos));

                float halfViewportW = vpSize.x * 0.5f;
                float firstLayerViewportX = view.ViewportController.CurrentOffset.x + (firstLayerLocalPos.x * view.ViewportController.CurrentZoom);
                float bossViewportX = view.ViewportController.CurrentOffset.x + (bossLocalPos.x * view.ViewportController.CurrentZoom);
                Assert.Less(firstLayerViewportX, 0f, "Layer 1 node should be on the left half of the viewport.");
                Assert.Greater(bossViewportX, 0f, "Boss node should be on the right half of the viewport.");
                Assert.GreaterOrEqual(firstLayerViewportX, -halfViewportW, "Layer 1 node must be inside left viewport bound.");
                Assert.LessOrEqual(bossViewportX, halfViewportW, "Boss node must be inside right viewport bound.");

                // 聚焦到 Boss 节点并验证偏移发生明显左移（Boss 位于最右侧）且缩放文案同步更新
                Assert.IsTrue(view.FocusOnBossNode(immediate: true));
                Assert.AreEqual(map12.BossNodeId, view.FocusedNodeId);
                Assert.Less(view.ViewportController.CurrentOffset.x, -400f);
                Assert.AreEqual($"{Mathf.RoundToInt(MapViewportMath.DefaultFocusZoom * 100f)}%", view.CurrentZoomPercentText);

                // 适应全图应回到 ComputeFitZoom 并同步更新 _zoomPercentText
                view.FitEntireMap(immediate: true);
                Assert.AreEqual(expectedFitZoom, view.ViewportController.CurrentZoom, 0.001f);
                Assert.AreEqual(expectedFitPercent, view.CurrentZoomPercentText);

                // 底部提示文案应更新为最新键鼠规则且严禁出现 U+25B6
                Assert.IsTrue(
                    view.CurrentStatusMessage.Contains("左键点选房间（再点进入）| 左键拖动: 画图 | 右键点选: 特写 | 右键拖动: 移动地图 | 滚轮: 缩放"),
                    $"Unexpected status message: {view.CurrentStatusMessage}");
                Assert.IsFalse(view.CurrentStatusMessage.Contains("\u25B6"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ==================================================================
        // 6. T32.1.1 拖拽阈值判定（6px）：右键短按 vs 平移 / 左键短按 vs 画图
        // ==================================================================

        [Test]
        public void MapViewportController_DragThreshold6Px_DistinguishesRightClickFromRightPan_AndDisablesLeftPan()
        {
            var vpGo = new GameObject("T3211_Viewport", typeof(RectTransform));
            var contentGo = new GameObject("T3211_Content", typeof(RectTransform));
            try
            {
                RectTransform vpRect = vpGo.GetComponent<RectTransform>();
                vpRect.sizeDelta = new Vector2(1200f, 800f);

                contentGo.transform.SetParent(vpGo.transform, false);
                RectTransform contentRect = contentGo.GetComponent<RectTransform>();
                contentRect.sizeDelta = new Vector2(2850f, 1000f);

                MapViewportController ctrl = vpGo.AddComponent<MapViewportController>();
                ctrl.Bind(vpRect, contentRect);

                int rightClickCount = 0;
                int rightDragStartCount = 0;
                int blankLeftClickCount = 0;
                int leftDragUpdateCount = 0;
                int leftDragEndCount = 0;

                ctrl.RightClicked += _ => rightClickCount++;
                ctrl.RightDragStarted += _ => rightDragStartCount++;
                ctrl.BlankLeftClicked += _ => blankLeftClickCount++;
                ctrl.LeftDragUpdated += _ => leftDragUpdateCount++;
                ctrl.LeftDragEnded += _ => leftDragEndCount++;

                Vector2 initialOffset = ctrl.CurrentOffset;

                // 1) 右键移动 5px (< 6px)：判为右键短按点击，不平移、无平移残差
                var rightDownShort = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(100f, 100f),
                    pressPosition = new Vector2(100f, 100f)
                };
                ctrl.OnPointerDown(rightDownShort);

                var rightMoveShort = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(105f, 100f),
                    pressPosition = new Vector2(100f, 100f),
                    delta = new Vector2(5f, 0f)
                };
                ctrl.OnDrag(rightMoveShort);
                ctrl.OnPointerUp(rightMoveShort);

                Assert.AreEqual(1, rightClickCount);
                Assert.AreEqual(0, rightDragStartCount);
                Assert.AreEqual(initialOffset, ctrl.CurrentOffset, "Right short click (<6px) must not pan.");

                // 2) 右键移动 40px (>= 6px)：判为右键拖拽平移，不触发右键短按
                var rightDownDrag = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(200f, 200f),
                    pressPosition = new Vector2(200f, 200f)
                };
                ctrl.OnPointerDown(rightDownDrag);
                ctrl.OnBeginDrag(rightDownDrag);

                var rightMoveDrag = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(240f, 215f),
                    pressPosition = new Vector2(200f, 200f),
                    delta = new Vector2(40f, 15f)
                };
                ctrl.OnDrag(rightMoveDrag);
                ctrl.OnEndDrag(rightMoveDrag);
                ctrl.OnPointerUp(rightMoveDrag);

                Assert.AreEqual(1, rightClickCount, "Right drag (>=6px) must not fire RightClicked.");
                Assert.AreEqual(1, rightDragStartCount);
                Assert.Greater(Vector2.Distance(initialOffset, ctrl.CurrentOffset), 10f, "Right drag should pan viewport.");

                // 3) 左键拖拽 50px (>= 6px)：不再平移地图，而是派发左键拖拽给画图层
                Vector2 offsetBeforeLeftDrag = ctrl.CurrentOffset;
                var leftDownDrag = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(300f, 300f),
                    pressPosition = new Vector2(300f, 300f)
                };
                ctrl.OnPointerDown(leftDownDrag);
                ctrl.OnBeginDrag(leftDownDrag);

                var leftMoveDrag = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(350f, 300f),
                    pressPosition = new Vector2(300f, 300f),
                    delta = new Vector2(50f, 0f)
                };
                ctrl.OnDrag(leftMoveDrag);
                ctrl.OnEndDrag(leftMoveDrag);
                ctrl.OnPointerUp(leftMoveDrag);

                Assert.AreEqual(offsetBeforeLeftDrag, ctrl.CurrentOffset, "Left drag must not pan map.");
                Assert.GreaterOrEqual(leftDragUpdateCount, 1);
                Assert.AreEqual(1, leftDragEndCount);
                Assert.AreEqual(0, blankLeftClickCount);

                // 4) 空白区左键短按 (< 6px)：触发 BlankLeftClicked
                var leftDownShort = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(400f, 400f),
                    pressPosition = new Vector2(400f, 400f)
                };
                ctrl.OnPointerDown(leftDownShort);
                var leftUpShort = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(403f, 402f),
                    pressPosition = new Vector2(400f, 400f)
                };
                ctrl.OnPointerUp(leftUpShort);

                Assert.AreEqual(1, blankLeftClickCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(vpGo);
            }
        }

        [Test]
        public void MapViewportController_RightDragViaPointerMoveOnly_PansWithoutOnDrag_AndDoesNotFireRightClicked()
        {
            var vpGo = new GameObject("T3211_ViewportPointerMove", typeof(RectTransform));
            var contentGo = new GameObject("T3211_ContentPointerMove", typeof(RectTransform));
            try
            {
                RectTransform vpRect = vpGo.GetComponent<RectTransform>();
                vpRect.sizeDelta = new Vector2(1200f, 800f);

                contentGo.transform.SetParent(vpGo.transform, false);
                RectTransform contentRect = contentGo.GetComponent<RectTransform>();
                contentRect.sizeDelta = new Vector2(2850f, 1000f);

                MapViewportController ctrl = vpGo.AddComponent<MapViewportController>();
                ctrl.Bind(vpRect, contentRect);

                int rightClickCount = 0;
                int rightDragStartCount = 0;
                ctrl.RightClicked += _ => rightClickCount++;
                ctrl.RightDragStarted += _ => rightDragStartCount++;

                Vector2 initialOffset = ctrl.CurrentOffset;

                // 模拟 InputSystemUIInputModule 下右键拖动不触发 OnBeginDrag/OnDrag，仅触发 OnPointerDown -> OnPointerMove -> OnPointerUp
                var rightDown = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(200f, 200f),
                    pressPosition = new Vector2(200f, 200f)
                };
                ctrl.OnPointerDown(rightDown);

                var moveStep1 = new PointerEventData(null)
                {
                    position = new Vector2(240f, 215f),
                    pressPosition = new Vector2(200f, 200f)
                };
                ctrl.OnPointerMove(moveStep1);

                var moveStep2 = new PointerEventData(null)
                {
                    position = new Vector2(280f, 230f),
                    pressPosition = new Vector2(200f, 200f)
                };
                ctrl.OnPointerMove(moveStep2);

                var rightUp = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(280f, 230f),
                    pressPosition = new Vector2(200f, 200f)
                };
                ctrl.OnPointerUp(rightUp);

                Assert.AreEqual(0, rightClickCount, "Right drag via OnPointerMove (>=6px) must not fire RightClicked.");
                Assert.AreEqual(1, rightDragStartCount, "RightDragStarted should fire once when crossing drag threshold.");
                Assert.IsFalse(ctrl.IsRightDragging, "Right dragging state should reset on pointer up.");
                Assert.AreEqual(initialOffset.x + 80f, ctrl.CurrentOffset.x, 0.01f, "Horizontal pan offset should update.");
                Assert.AreEqual(initialOffset.y + 30f, ctrl.CurrentOffset.y, 0.01f, "Vertical pan offset should update.");

                // 确认之后右键短按 (<6px) 仍能正常触发 RightClicked 且无平移残差
                Vector2 offsetAfterPan = ctrl.CurrentOffset;
                var shortDown = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(300f, 300f),
                    pressPosition = new Vector2(300f, 300f)
                };
                ctrl.OnPointerDown(shortDown);
                ctrl.OnPointerMove(new PointerEventData(null)
                {
                    position = new Vector2(304f, 302f),
                    pressPosition = new Vector2(300f, 300f)
                });
                ctrl.OnPointerUp(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = new Vector2(304f, 302f),
                    pressPosition = new Vector2(300f, 300f)
                });

                Assert.AreEqual(1, rightClickCount, "Short right click (<6px) via OnPointerMove should fire RightClicked.");
                Assert.AreEqual(offsetAfterPan, ctrl.CurrentOffset, "Short right click (<6px) must leave no pan residual.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(vpGo);
            }
        }

        [Test]
        public void MapViewportController_FreeCanvasRightDrag_MovesFreelyInAllDirectionsEvenWhenZoomedOut()
        {
            var vpGo = new GameObject("T3212_FreeCanvasViewport", typeof(RectTransform));
            var contentGo = new GameObject("T3212_FreeCanvasContent", typeof(RectTransform));
            try
            {
                RectTransform vpRect = vpGo.GetComponent<RectTransform>();
                vpRect.sizeDelta = new Vector2(1200f, 800f);

                contentGo.transform.SetParent(vpGo.transform, false);
                RectTransform contentRect = contentGo.GetComponent<RectTransform>();
                contentRect.sizeDelta = new Vector2(1200f, 800f);

                MapViewportController ctrl = vpGo.AddComponent<MapViewportController>();
                ctrl.Bind(vpRect, contentRect);

                // 缩小至 0.30x（缩放后内容 360x240 远小于视口 1200x800），自由画布仍允许 X/Y 四向自由拖拽
                ctrl.SetZoom(0.30f, immediate: true);
                Assert.AreEqual(0.30f, ctrl.CurrentZoom, 0.001f);

                var downPos = new Vector2(500f, 400f);
                ctrl.OnPointerDown(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = downPos,
                    pressPosition = downPos
                });

                // 向右上方大幅拖拽 (+420, +310)
                ctrl.OnPointerMove(new PointerEventData(null)
                {
                    position = downPos + new Vector2(420f, 310f),
                    pressPosition = downPos
                });
                Assert.AreEqual(420f, ctrl.CurrentOffset.x, 0.01f, "Free canvas must allow unrestricted +X pan.");
                Assert.AreEqual(310f, ctrl.CurrentOffset.y, 0.01f, "Free canvas must allow unrestricted +Y pan.");

                // 继续向左下方大幅拖拽 (-900, -760)，最终偏移 (-480, -450)
                ctrl.OnPointerMove(new PointerEventData(null)
                {
                    position = downPos + new Vector2(-480f, -450f),
                    pressPosition = downPos
                });
                ctrl.OnPointerUp(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = downPos + new Vector2(-480f, -450f),
                    pressPosition = downPos
                });

                Assert.AreEqual(-480f, ctrl.CurrentOffset.x, 0.01f, "Free canvas must allow unrestricted -X pan.");
                Assert.AreEqual(-450f, ctrl.CurrentOffset.y, 0.01f, "Free canvas must allow unrestricted -Y pan.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(vpGo);
            }
        }

        [Test]
        public void MapSketchLayer_DragThreshold6Px_IgnoresShortClick_AndDrawsOnLeftDrag()
        {
            var go = new GameObject("T3211_SketchThreshold", typeof(RectTransform));
            try
            {
                RectTransform rect = go.GetComponent<RectTransform>();
                rect.sizeDelta = new Vector2(400f, 200f);

                MapSketchLayer sketch = go.AddComponent<MapSketchLayer>();
                sketch.InitializeIfNeeded(256, 128);
                Assert.IsTrue(sketch.IsDrawingEnabled);

                // 1) 左键短按 + 移动 4px (< 6px)：不落笔、不留下孤立噪点
                var shortDown = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(0f, 0f),
                    pressPosition = new Vector2(0f, 0f)
                };
                sketch.OnPointerDown(shortDown);
                var shortMove = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(4f, 0f),
                    pressPosition = new Vector2(0f, 0f)
                };
                sketch.OnDrag(shortMove);
                sketch.OnPointerUp(shortMove);

                Assert.AreEqual(0, sketch.StrokeCount, "Short left click (<6px) must not create a stroke.");
                Assert.AreEqual(0, sketch.SamplePixelAtNormalized(new Vector2(0.5f, 0.5f)).a, "No orphan dot should be drawn.");

                // 2) 左键拖动 24px (>= 6px)：开始落笔并记录本笔，可 Undo 恢复
                var dragDown = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(0f, 0f),
                    pressPosition = new Vector2(0f, 0f)
                };
                sketch.OnPointerDown(dragDown);
                var dragMove = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(24f, 0f),
                    pressPosition = new Vector2(0f, 0f)
                };
                sketch.OnDrag(dragMove);
                sketch.OnPointerUp(dragMove);

                Assert.AreEqual(1, sketch.StrokeCount);
                Assert.Greater(sketch.SamplePixelAtNormalized(new Vector2(0.5f, 0.5f)).a, 0);

                Assert.IsTrue(sketch.UndoLastStroke());
                Assert.AreEqual(0, sketch.StrokeCount);
                Assert.AreEqual(0, sketch.SamplePixelAtNormalized(new Vector2(0.5f, 0.5f)).a);

                // 3) 关闭画笔开关后，即使左键拖动 >= 6px 也不落笔
                sketch.SetDrawingEnabled(false);
                sketch.OnPointerDown(dragDown);
                sketch.OnDrag(dragMove);
                sketch.OnPointerUp(dragMove);
                Assert.AreEqual(0, sketch.StrokeCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ==================================================================
        // 7. T32.1.1 节点点击状态机（左键首点选中不特写 / 再点进入 / 右键特写 / 空白取消）
        // ==================================================================

        [Test]
        public void NodeMapPageView_NodeClickStateMachine_LeftSelectThenEnter_RightFocus_BlankDeselect()
        {
            var host = new GameObject("T3211_NodeStateMachineHost", typeof(RectTransform));
            try
            {
                RectTransform hostRect = host.GetComponent<RectTransform>();
                hostRect.sizeDelta = new Vector2(NodeMapPageView.ReferenceWidth, NodeMapPageView.ReferenceHeight);

                NodeMapPageView view = host.AddComponent<NodeMapPageView>();
                view.InitializeIfNeeded();

                var generator = new RunMapGenerator();
                MapConfig config12 = MapConfigCatalog.CreateDefault().GetById(MapConfigCatalog.DefaultAct1MapId).WithSeed(32119);
                RunMapData map12 = generator.Generate(config12);
                var ctrl12 = new RunMapController(map12);
                view.RenderMap(ctrl12);

                string availableNodeId = map12.GetLayerNodes(0)[0].NodeId;
                string lockedBossId = map12.BossNodeId;
                Assert.IsTrue(view.TryGetNodeButton(availableNodeId, out Button availBtn));
                Assert.IsTrue(view.TryGetNodeButton(lockedBossId, out Button bossBtn));

                var enteredNodes = new List<string>();
                view.NodeSelected += id => enteredNodes.Add(id);

                // 先把镜头拉到适应全图，便于观察后续左键是否强行拉近 vs 右键是否触发特写
                view.FitEntireMap(immediate: true);
                float zoomBeforeLeftClick = view.ViewportController.CurrentZoom;
                Vector2 offsetBeforeLeftClick = view.ViewportController.CurrentOffset;

                // 1) 首次左键单击 Available 节点：仅选中、不进入、不强行拉近特写
                SimulatePointerClick(availBtn.gameObject, PointerEventData.InputButton.Left, new Vector2(100f, 100f), new Vector2(102f, 100f));
                Assert.AreEqual(availableNodeId, view.SelectedNodeId);
                Assert.AreEqual(0, enteredNodes.Count, "First left click should only select, not enter.");
                Assert.AreEqual(zoomBeforeLeftClick, view.ViewportController.CurrentZoom, 0.001f, "Left select must not force zoom-in.");
                Assert.AreEqual(offsetBeforeLeftClick, view.ViewportController.CurrentOffset, "Left select must not force camera pan.");

                // 2) 再次左键单击已选中的 Available 节点：直接触发进入
                SimulatePointerClick(availBtn.gameObject, PointerEventData.InputButton.Left, new Vector2(100f, 100f), new Vector2(101f, 101f));
                Assert.AreEqual(1, enteredNodes.Count, "Second left click on selected Available node should enter.");
                Assert.AreEqual(availableNodeId, enteredNodes[0]);

                // 3) 空白处左键短按：取消选中且不误进房间
                var blankDown = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(50f, 50f),
                    pressPosition = new Vector2(50f, 50f)
                };
                view.ViewportController.OnPointerDown(blankDown);
                view.ViewportController.OnPointerUp(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = new Vector2(52f, 51f),
                    pressPosition = new Vector2(50f, 50f)
                });
                Assert.IsNull(view.SelectedNodeId);
                Assert.AreEqual(1, enteredNodes.Count);

                // 4) 右键短按 Boss 节点（未超 6px）：选中并触发特写居中，不触发进入
                SimulatePointerClick(bossBtn.gameObject, PointerEventData.InputButton.Right, new Vector2(200f, 200f), new Vector2(203f, 202f));
                Assert.AreEqual(lockedBossId, view.SelectedNodeId);
                Assert.AreEqual(lockedBossId, view.FocusedNodeId);
                Assert.AreEqual(MapViewportMath.DefaultFocusZoom, view.ViewportController.CurrentZoom, 0.01f);
                Assert.Less(view.ViewportController.CurrentOffset.x, -400f);
                Assert.AreEqual(1, enteredNodes.Count, "Right click must never enter node.");

                // 5) 再次左键点击已选中的 Locked Boss 节点：不可进入
                SimulatePointerClick(bossBtn.gameObject, PointerEventData.InputButton.Left, new Vector2(200f, 200f), new Vector2(200f, 200f));
                Assert.AreEqual(1, enteredNodes.Count, "Locked node must not enter even when clicked twice.");

                // 6) 兼容既有 T17NodeMapTests 的程序化 button.onClick.Invoke()
                availBtn.onClick.Invoke();
                Assert.AreEqual(2, enteredNodes.Count);
                Assert.AreEqual(availableNodeId, enteredNodes[1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ==================================================================
        // 8. T32.1.3 场景预绑定容器收编回归（EdgesContainer / NodesContainer -> MapContent）
        // ==================================================================

        [Test]
        public void NodeMapPageView_PreboundLegacyContainers_AreReparentedUnderMapContent_AndTransformWithZoomAndPan()
        {
            var host = new GameObject("T3213_LegacySceneHost", typeof(RectTransform));
            try
            {
                host.SetActive(false);
                RectTransform hostRect = host.GetComponent<RectTransform>();
                hostRect.sizeDelta = new Vector2(NodeMapPageView.ReferenceWidth, NodeMapPageView.ReferenceHeight);

                // 模拟旧场景 MainBattle.unity 结构：预绑定 mapViewportRect / edgesContainer / nodesContainer，无 mapContentRect
                var viewportGo = new GameObject("MapViewport", typeof(RectTransform), typeof(Image));
                viewportGo.transform.SetParent(host.transform, false);
                RectTransform viewportRect = viewportGo.GetComponent<RectTransform>();
                viewportRect.sizeDelta = new Vector2(1380f, 980f);

                var edgesGo = new GameObject("EdgesContainer", typeof(RectTransform));
                edgesGo.transform.SetParent(viewportRect, false);
                RectTransform edgesRect = edgesGo.GetComponent<RectTransform>();
                edgesRect.anchorMin = Vector2.zero;
                edgesRect.anchorMax = Vector2.one;
                edgesRect.anchoredPosition = new Vector2(12f, -8f);
                edgesRect.sizeDelta = new Vector2(100f, 100f);

                var nodesGo = new GameObject("NodesContainer", typeof(RectTransform));
                nodesGo.transform.SetParent(viewportRect, false);
                RectTransform nodesRect = nodesGo.GetComponent<RectTransform>();
                nodesRect.anchorMin = Vector2.zero;
                nodesRect.anchorMax = Vector2.one;
                nodesRect.anchoredPosition = new Vector2(-15f, 10f);
                nodesRect.sizeDelta = new Vector2(120f, 80f);

                NodeMapPageView view = host.AddComponent<NodeMapPageView>();
                const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(NodeMapPageView).GetField("mapViewportRect", privateInstance).SetValue(view, viewportRect);
                typeof(NodeMapPageView).GetField("edgesContainer", privateInstance).SetValue(view, edgesRect);
                typeof(NodeMapPageView).GetField("nodesContainer", privateInstance).SetValue(view, nodesRect);
                typeof(NodeMapPageView).GetField("mapContentRect", privateInstance).SetValue(view, null);

                host.SetActive(true);

                var generator = new RunMapGenerator();
                MapConfig config12 = MapConfigCatalog.CreateDefault().GetById(MapConfigCatalog.DefaultAct1MapId).WithSeed(32130);
                RunMapData map12 = generator.Generate(config12);
                var ctrl12 = new RunMapController(map12);
                view.RenderMap(ctrl12);

                // 1) 预绑定容器必须已收编至新建的 MapContent 下并重置居中变换与层级顺序
                Assert.IsNotNull(view.MapContentRect);
                Assert.AreSame(view.MapContentRect, edgesRect.parent, "Pre-bound EdgesContainer must be reparented under MapContent.");
                Assert.AreSame(view.MapContentRect, nodesRect.parent, "Pre-bound NodesContainer must be reparented under MapContent.");

                var center = new Vector2(0.5f, 0.5f);
                Assert.AreEqual(center, edgesRect.anchorMin);
                Assert.AreEqual(center, edgesRect.anchorMax);
                Assert.AreEqual(center, edgesRect.pivot);
                Assert.AreEqual(Vector2.zero, edgesRect.anchoredPosition);
                Assert.AreEqual(Vector2.zero, edgesRect.sizeDelta);
                Assert.AreEqual(Vector3.one, edgesRect.localScale);

                Assert.AreEqual(center, nodesRect.anchorMin);
                Assert.AreEqual(center, nodesRect.anchorMax);
                Assert.AreEqual(center, nodesRect.pivot);
                Assert.AreEqual(Vector2.zero, nodesRect.anchoredPosition);
                Assert.AreEqual(Vector2.zero, nodesRect.sizeDelta);
                Assert.AreEqual(Vector3.one, nodesRect.localScale);

                Assert.Less(edgesRect.GetSiblingIndex(), nodesRect.GetSiblingIndex(), "EdgesContainer must remain below NodesContainer.");
                Assert.Greater(view.SketchLayer.transform.GetSiblingIndex(), nodesRect.GetSiblingIndex(), "SketchLayer must remain on top.");

                // 2) FitEntireMap 后节点 lossyScale 必须随 MapContent 同步缩放
                view.FitEntireMap(immediate: true);
                string firstNodeId = map12.GetLayerNodes(0)[0].NodeId;
                Assert.IsTrue(view.TryGetNodeButton(firstNodeId, out Button firstNodeBtn));
                float fitZoom = view.ViewportController.CurrentZoom;
                Assert.Less(fitZoom, 0.9f);
                Assert.AreEqual(fitZoom, firstNodeBtn.transform.lossyScale.x, 0.001f, "Node lossyScale.x must match MapContent zoom.");
                Assert.AreEqual(fitZoom, firstNodeBtn.transform.lossyScale.y, 0.001f, "Node lossyScale.y must match MapContent zoom.");

                // 3) 右键拖拽平移后，节点世界位置必须随 MapContent 同步移动
                Vector3 nodeWorldPosBefore = firstNodeBtn.transform.position;
                Vector3 contentWorldPosBefore = view.MapContentRect.position;

                var dragStart = new Vector2(300f, 300f);
                var dragDelta = new Vector2(160f, -90f);
                view.ViewportController.OnPointerDown(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = dragStart,
                    pressPosition = dragStart
                });
                view.ViewportController.OnPointerMove(new PointerEventData(null)
                {
                    position = dragStart + dragDelta,
                    pressPosition = dragStart
                });
                view.ViewportController.OnPointerUp(new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Right,
                    position = dragStart + dragDelta,
                    pressPosition = dragStart
                });

                Vector3 contentWorldDelta = view.MapContentRect.position - contentWorldPosBefore;
                Vector3 nodeWorldDelta = firstNodeBtn.transform.position - nodeWorldPosBefore;
                Assert.Greater(contentWorldDelta.magnitude, 10f, "MapContent should move on right drag.");
                Assert.AreEqual(contentWorldDelta.x, nodeWorldDelta.x, 0.01f, "Node world X must move with MapContent.");
                Assert.AreEqual(contentWorldDelta.y, nodeWorldDelta.y, 0.01f, "Node world Y must move with MapContent.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void SimulatePointerClick(
            GameObject target,
            PointerEventData.InputButton button,
            Vector2 downPos,
            Vector2 upPos)
        {
            var downData = new PointerEventData(null)
            {
                button = button,
                position = downPos,
                pressPosition = downPos
            };
            ExecuteEvents.Execute(target, downData, ExecuteEvents.pointerDownHandler);

            var upData = new PointerEventData(null)
            {
                button = button,
                position = upPos,
                pressPosition = downPos
            };
            ExecuteEvents.Execute(target, upData, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(target, upData, ExecuteEvents.pointerClickHandler);
        }
    }
}
