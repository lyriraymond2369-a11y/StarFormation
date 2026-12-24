using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 类《杀戮尖塔》Roguelike 分层节点地图页面视图（1920x1200，16:10 布局）：
    /// - 左侧首层 -> 右侧唯一 Boss 层，渲染节点按钮与拉伸 Image 连线；
    /// - 统一使用 ASCII '>' 标记当前可选路径与可选节点；
    /// - 区分 Available（高亮可点）、Current（进行中）、Cleared（置灰已通）、Locked / Skipped（不可点）；
    /// - 为 Event / Rest / Shop 节点提供轻量占位弹窗（为 T18 预留扩展口）。
    /// </summary>
    public sealed class NodeMapPageView : MonoBehaviour
    {
        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1200f;
        public const string PathMarkerGlyph = ">";

        private const float HeaderHeight = 104f;
        private const float FooterHeight = 104f;
        private const float GraphHorizontalMargin = 72f;
        private const float GraphVerticalPadding = 84f;
        private const float LayerHeaderHeight = 40f;
        private const float StandardNodeWidth = 168f;
        private const float StandardNodeHeight = 84f;
        private const float BossNodeWidth = 192f;
        private const float BossNodeHeight = 104f;

        private sealed class RenderedNodeEntry
        {
            public MapNodeData Data;
            public MapNodeState State;
            public GameObject Root;
            public RectTransform Rect;
            public Button Button;
            public Image FillImage;
            public Outline BorderOutline;
            public TMP_Text LabelText;
        }

        private sealed class RenderedEdgeEntry
        {
            public MapEdge Edge;
            public GameObject Root;
            public Image LineImage;
            public TMP_Text MarkerText;
        }

        [Header("Root & Optional Pre-bound Containers")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private RectTransform mapViewportRect;
        [SerializeField] private RectTransform edgesContainer;
        [SerializeField] private RectTransform nodesContainer;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text progressText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private TMP_Text fontSourceText;

        [Header("State Visual Palette")]
        [SerializeField] private Color availableFillColor = new Color(0.098f, 0.290f, 0.447f, 0.96f);
        [SerializeField] private Color availableEliteFillColor = new Color(0.376f, 0.212f, 0.086f, 0.96f);
        [SerializeField] private Color availableRewardFillColor = new Color(0.110f, 0.365f, 0.267f, 0.96f);
        [SerializeField] private Color availableBossFillColor = new Color(0.459f, 0.114f, 0.161f, 0.98f);
        [SerializeField] private Color availableBorderColor = new Color(0.220f, 0.741f, 0.973f, 1.0f);
        [SerializeField] private Color availableRewardBorderColor = new Color(0.984f, 0.827f, 0.255f, 1.0f);
        [SerializeField] private Color currentFillColor = new Color(0.439f, 0.314f, 0.082f, 0.98f);
        [SerializeField] private Color currentBorderColor = new Color(0.984f, 0.749f, 0.141f, 1.0f);
        [SerializeField] private Color clearedFillColor = new Color(0.227f, 0.255f, 0.298f, 0.85f);
        [SerializeField] private Color clearedBorderColor = new Color(0.431f, 0.478f, 0.545f, 0.75f);
        [SerializeField] private Color lockedFillColor = new Color(0.075f, 0.106f, 0.176f, 0.92f);
        [SerializeField] private Color lockedBorderColor = new Color(0.220f, 0.282f, 0.388f, 0.65f);
        [SerializeField] private Color skippedFillColor = new Color(0.094f, 0.106f, 0.129f, 0.48f);
        [SerializeField] private Color skippedBorderColor = new Color(0.235f, 0.255f, 0.286f, 0.35f);

        [Header("Edge Palette")]
        [SerializeField] private Color availableEdgeColor = new Color(0.220f, 0.741f, 0.973f, 0.98f);
        [SerializeField] private Color clearedEdgeColor = new Color(0.420f, 0.502f, 0.569f, 0.82f);
        [SerializeField] private Color lockedEdgeColor = new Color(0.243f, 0.329f, 0.455f, 0.55f);
        [SerializeField] private Color skippedEdgeColor = new Color(0.200f, 0.220f, 0.250f, 0.24f);

        private readonly Dictionary<string, RenderedNodeEntry> _nodesById = new Dictionary<string, RenderedNodeEntry>(StringComparer.Ordinal);
        private readonly List<RenderedEdgeEntry> _edges = new List<RenderedEdgeEntry>();
        private readonly List<GameObject> _layerHeaders = new List<GameObject>();

        private GameObject _runtimePlaceholderModalRoot;
        private TMP_Text _runtimePlaceholderTitleText;
        private TMP_Text _runtimePlaceholderBodyText;
        private Button _runtimePlaceholderContinueButton;
        private bool _initialized;

        public event Action<string> NodeSelected;
        public event Action PlaceholderContinueRequested;
        public event Action ReturnToStartRequested;
        public event Action SettingsRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public bool IsPlaceholderModalVisible => _runtimePlaceholderModalRoot != null && _runtimePlaceholderModalRoot.activeSelf;
        public int RenderedNodeCount => _nodesById.Count;
        public int RenderedEdgeCount => _edges.Count;
        public string CurrentStatusMessage => statusText != null ? statusText.text : string.Empty;

        public int ActivePathMarkerCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _edges.Count; i++)
                {
                    if (_edges[i].MarkerText != null && _edges[i].MarkerText.gameObject.activeSelf)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (_runtimePlaceholderContinueButton != null)
            {
                _runtimePlaceholderContinueButton.onClick.RemoveListener(HandlePlaceholderContinueClicked);
            }

            ClearRenderedElements();
        }

        /// <summary>
        /// 幂等初始化 1920x1200（16:10）地图页面层级与占位弹窗。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayoutHierarchy();
            EnsurePlaceholderModal();

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            HidePlaceholderModal();
        }

        /// <summary>
        /// 可选注入全局字体来源（用于与主界面统一 TMP 字体）。
        /// </summary>
        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
        }

        /// <summary>
        /// 显示或隐藏节点地图页面。
        /// </summary>
        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            if (!visible)
            {
                HidePlaceholderModal();
            }

            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 根据 IRunMapController 渲染完整地图节点、连线与可选路径标记。
        /// </summary>
        public void RenderMap(IRunMapController controller)
        {
            if (controller == null)
            {
                throw new ArgumentNullException(nameof(controller));
            }

            RenderMap(controller.Map, controller.GetStateSnapshot());
        }

        /// <summary>
        /// 根据只读地图数据与状态快照渲染节点地图。
        /// </summary>
        public void RenderMap(IRunMapData mapData, RunMapState state)
        {
            if (mapData == null)
            {
                throw new ArgumentNullException(nameof(mapData));
            }

            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            InitializeIfNeeded();
            ClearRenderedElements();

            UpdateHeaderTexts(mapData, state);

            Vector2 graphSize = ResolveGraphSize();
            float usableWidth = Mathf.Max(480f, graphSize.x - (GraphHorizontalMargin * 2f));
            float usableHeight = Mathf.Max(320f, graphSize.y - (GraphVerticalPadding * 2f) - LayerHeaderHeight);

            var nodePositions = new Dictionary<string, Vector2>(mapData.Nodes.Count, StringComparer.Ordinal);
            int layerCount = mapData.LayerCount;

            for (int layer = 0; layer < layerCount; layer++)
            {
                float x = layerCount <= 1
                    ? 0f
                    : -usableWidth * 0.5f + (usableWidth * layer / (layerCount - 1));

                SpawnLayerHeader(layer, layerCount, x, graphSize.y * 0.5f - (LayerHeaderHeight * 0.65f));

                IReadOnlyList<MapNodeData> layerNodes = mapData.GetLayerNodes(layer);
                for (int i = 0; i < layerNodes.Count; i++)
                {
                    MapNodeData node = layerNodes[i];
                    float normalizedY = 0.5f - node.NormalizedX;
                    float y = (normalizedY * usableHeight) - (LayerHeaderHeight * 0.35f);
                    nodePositions[node.NodeId] = new Vector2(x, y);
                }
            }

            // 先渲染连线（位于节点下层）
            IReadOnlyList<MapEdge> edges = mapData.Edges;
            for (int i = 0; i < edges.Count; i++)
            {
                MapEdge edge = edges[i];
                if (!nodePositions.TryGetValue(edge.FromNodeId, out Vector2 fromPos)
                    || !nodePositions.TryGetValue(edge.ToNodeId, out Vector2 toPos))
                {
                    continue;
                }

                SpawnEdgeVisual(edge, fromPos, toPos, state);
            }

            // 再渲染节点按钮（位于连线上层）
            IReadOnlyList<MapNodeData> allNodes = mapData.Nodes;
            for (int i = 0; i < allNodes.Count; i++)
            {
                MapNodeData node = allNodes[i];
                MapNodeState nodeState = state.GetNodeState(node.NodeId);
                SpawnNodeButton(node, nodeState, nodePositions[node.NodeId]);
            }

            if (state.IsRunCompleted)
            {
                SetStatusMessage($"{PathMarkerGlyph} 本局航图已全部通关！");
            }
            else if (state.IsCurrentNodeInProgress && !string.IsNullOrEmpty(state.CurrentNodeId))
            {
                SetStatusMessage($"{PathMarkerGlyph} 当前正在探索节点 {state.CurrentNodeId}");
            }
            else
            {
                SetStatusMessage($"{PathMarkerGlyph} 请选择高亮的下一跳节点（可选路径：{state.AvailableNextNodeIds.Count}）");
            }
        }

        /// <summary>
        /// 展示 Event / Rest / Shop 节点的占位交互弹窗（为 T18 留口）。
        /// </summary>
        public void ShowPlaceholderModal(MapNodeData node, string description = null)
        {
            if (node == null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            InitializeIfNeeded();
            EnsurePlaceholderModal();

            if (_runtimePlaceholderTitleText != null)
            {
                _runtimePlaceholderTitleText.text = $"{FormatNodeTypeLabel(node.NodeType)}（T18 占位）";
            }

            if (_runtimePlaceholderBodyText != null)
            {
                _runtimePlaceholderBodyText.text = !string.IsNullOrWhiteSpace(description)
                    ? description
                    : BuildDefaultPlaceholderDescription(node);
            }

            if (_runtimePlaceholderModalRoot != null)
            {
                _runtimePlaceholderModalRoot.SetActive(true);
                _runtimePlaceholderModalRoot.transform.SetAsLastSibling();
            }
        }

        /// <summary>
        /// 隐藏占位弹窗。
        /// </summary>
        public void HidePlaceholderModal()
        {
            if (_runtimePlaceholderModalRoot != null)
            {
                _runtimePlaceholderModalRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 更新底部状态提示文本。
        /// </summary>
        public void SetStatusMessage(string message)
        {
            InitializeIfNeeded();
            if (statusText != null)
            {
                statusText.text = message ?? string.Empty;
            }
        }

        public bool TryGetNodeButton(string nodeId, out Button button)
        {
            if (!string.IsNullOrWhiteSpace(nodeId)
                && _nodesById.TryGetValue(nodeId.Trim(), out RenderedNodeEntry entry))
            {
                button = entry.Button;
                return button != null;
            }

            button = null;
            return false;
        }

        public bool TryGetNodeLabel(string nodeId, out string labelText)
        {
            if (!string.IsNullOrWhiteSpace(nodeId)
                && _nodesById.TryGetValue(nodeId.Trim(), out RenderedNodeEntry entry)
                && entry.LabelText != null)
            {
                labelText = entry.LabelText.text;
                return true;
            }

            labelText = string.Empty;
            return false;
        }

        public bool TryGetRenderedNodeState(string nodeId, out MapNodeState state)
        {
            if (!string.IsNullOrWhiteSpace(nodeId)
                && _nodesById.TryGetValue(nodeId.Trim(), out RenderedNodeEntry entry))
            {
                state = entry.State;
                return true;
            }

            state = MapNodeState.Locked;
            return false;
        }

        public bool TryGetNodeFillColor(string nodeId, out Color color)
        {
            if (!string.IsNullOrWhiteSpace(nodeId)
                && _nodesById.TryGetValue(nodeId.Trim(), out RenderedNodeEntry entry)
                && entry.FillImage != null)
            {
                color = entry.FillImage.color;
                return true;
            }

            color = Color.clear;
            return false;
        }

        public bool TryGetEdgeImage(string fromNodeId, string toNodeId, out Image lineImage)
        {
            for (int i = 0; i < _edges.Count; i++)
            {
                RenderedEdgeEntry entry = _edges[i];
                if (StringComparer.Ordinal.Equals(entry.Edge.FromNodeId, fromNodeId)
                    && StringComparer.Ordinal.Equals(entry.Edge.ToNodeId, toNodeId))
                {
                    lineImage = entry.LineImage;
                    return lineImage != null;
                }
            }

            lineImage = null;
            return false;
        }

        public bool TryGetEdgeMarkerText(string fromNodeId, string toNodeId, out string markerText)
        {
            for (int i = 0; i < _edges.Count; i++)
            {
                RenderedEdgeEntry entry = _edges[i];
                if (StringComparer.Ordinal.Equals(entry.Edge.FromNodeId, fromNodeId)
                    && StringComparer.Ordinal.Equals(entry.Edge.ToNodeId, toNodeId))
                {
                    if (entry.MarkerText != null && entry.MarkerText.gameObject.activeSelf)
                    {
                        markerText = entry.MarkerText.text;
                        return true;
                    }

                    markerText = string.Empty;
                    return false;
                }
            }

            markerText = string.Empty;
            return false;
        }

        public static string FormatNodeTypeLabel(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Battle:
                    return "[战] 战斗";
                case MapNodeType.Elite:
                    return "[精] 精英";
                case MapNodeType.Event:
                    return "[奇] 事件";
                case MapNodeType.Rest:
                    return "[休] 休整";
                case MapNodeType.Shop:
                    return "[商] 商店";
                case MapNodeType.Boss:
                    return "[首] BOSS";
                case MapNodeType.Reward:
                    return "[奖] 奖励";
                default:
                    return "[?] 未知";
            }
        }

        public static string FormatNodeButtonText(MapNodeData node, MapNodeState state)
        {
            if (node == null)
            {
                return string.Empty;
            }

            string typeLabel = FormatNodeTypeLabel(node.NodeType);
            switch (state)
            {
                case MapNodeState.Available:
                    return $"{PathMarkerGlyph} {typeLabel}\n{PathMarkerGlyph} 可选";
                case MapNodeState.Current:
                    return $"{PathMarkerGlyph} {typeLabel}\n[进行中]";
                case MapNodeState.Cleared:
                    return $"{typeLabel}\n[已通]";
                case MapNodeState.Skipped:
                    return $"{typeLabel}\n[跳过]";
                default:
                    return $"{typeLabel}\n[未解锁]";
            }
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        private Vector2 ResolveGraphSize()
        {
            if (mapViewportRect != null)
            {
                Rect rect = mapViewportRect.rect;
                if (rect.width >= 320f && rect.height >= 240f)
                {
                    return new Vector2(rect.width, rect.height);
                }
            }

            return new Vector2(
                ReferenceWidth - 120f,
                ReferenceHeight - HeaderHeight - FooterHeight - 24f);
        }

        private void EnsureDefaultLayoutHierarchy()
        {
            GameObject rootObj = ResolveRoot();
            RectTransform rootRect = rootObj.GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = rootObj.AddComponent<RectTransform>();
            }

            if (rootRect.rect.width < 1f || rootRect.rect.height < 1f)
            {
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
                if (rootRect.parent == null)
                {
                    rootRect.sizeDelta = new Vector2(ReferenceWidth, ReferenceHeight);
                }
            }

            if (rootObj.GetComponent<Image>() == null)
            {
                Image bg = rootObj.AddComponent<Image>();
                bg.color = new Color(0.031f, 0.055f, 0.114f, 0.98f);
                bg.raycastTarget = true;
            }

            if (mapViewportRect == null)
            {
                // Header
                var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
                headerGo.transform.SetParent(rootObj.transform, false);
                RectTransform headerRect = headerGo.GetComponent<RectTransform>();
                headerRect.anchorMin = new Vector2(0f, 1f);
                headerRect.anchorMax = new Vector2(1f, 1f);
                headerRect.pivot = new Vector2(0.5f, 1f);
                headerRect.anchoredPosition = Vector2.zero;
                headerRect.sizeDelta = new Vector2(0f, HeaderHeight);
                headerGo.GetComponent<Image>().color = new Color(0.055f, 0.090f, 0.173f, 0.96f);

                if (titleText == null)
                {
                    TextMeshProUGUI titleTmp = CreateText(
                        "TitleText",
                        headerGo.transform,
                        34f,
                        new Color(0.945f, 0.961f, 0.976f, 1f),
                        TextAlignmentOptions.Left);
                    RectTransform tRect = titleTmp.rectTransform;
                    tRect.anchorMin = new Vector2(0f, 0.5f);
                    tRect.anchorMax = new Vector2(0f, 0.5f);
                    tRect.pivot = new Vector2(0f, 0.5f);
                    tRect.anchoredPosition = new Vector2(48f, 12f);
                    tRect.sizeDelta = new Vector2(640f, 44f);
                    titleTmp.text = "星阵航图 // 节点路线选择";
                    titleText = titleTmp;
                }

                if (progressText == null)
                {
                    TextMeshProUGUI progTmp = CreateText(
                        "ProgressText",
                        headerGo.transform,
                        20f,
                        new Color(0.659f, 0.761f, 0.867f, 1f),
                        TextAlignmentOptions.Left);
                    RectTransform pRect = progTmp.rectTransform;
                    pRect.anchorMin = new Vector2(0f, 0.5f);
                    pRect.anchorMax = new Vector2(0f, 0.5f);
                    pRect.pivot = new Vector2(0f, 0.5f);
                    pRect.anchoredPosition = new Vector2(48f, -24f);
                    pRect.sizeDelta = new Vector2(780f, 32f);
                    progressText = progTmp;
                }

                if (settingsButton == null)
                {
                    settingsButton = CreateHeaderButton(
                        "Btn_MapSettings",
                        headerGo.transform,
                        "设置",
                        new Vector2(-236f, 0f),
                        new Vector2(148f, 52f));
                }

                if (returnToStartButton == null)
                {
                    returnToStartButton = CreateHeaderButton(
                        "Btn_MapReturnStart",
                        headerGo.transform,
                        "返回主界面",
                        new Vector2(-56f, 0f),
                        new Vector2(164f, 52f));
                }

                // Center Map Viewport (16:10)
                var viewportGo = new GameObject("MapViewport", typeof(RectTransform), typeof(Image), typeof(Outline));
                viewportGo.transform.SetParent(rootObj.transform, false);
                mapViewportRect = viewportGo.GetComponent<RectTransform>();
                mapViewportRect.anchorMin = Vector2.zero;
                mapViewportRect.anchorMax = Vector2.one;
                mapViewportRect.offsetMin = new Vector2(60f, FooterHeight + 12f);
                mapViewportRect.offsetMax = new Vector2(-60f, -(HeaderHeight + 12f));
                Image vpBg = viewportGo.GetComponent<Image>();
                vpBg.color = new Color(0.043f, 0.075f, 0.145f, 0.92f);
                vpBg.raycastTarget = false;
                Outline vpOutline = viewportGo.GetComponent<Outline>();
                vpOutline.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.35f);
                vpOutline.effectDistance = new Vector2(2f, -2f);

                // Footer Bar
                var footerGo = new GameObject("FooterBar", typeof(RectTransform), typeof(Image));
                footerGo.transform.SetParent(rootObj.transform, false);
                RectTransform footerRect = footerGo.GetComponent<RectTransform>();
                footerRect.anchorMin = new Vector2(0f, 0f);
                footerRect.anchorMax = new Vector2(1f, 0f);
                footerRect.pivot = new Vector2(0.5f, 0f);
                footerRect.anchoredPosition = Vector2.zero;
                footerRect.sizeDelta = new Vector2(0f, FooterHeight);
                footerGo.GetComponent<Image>().color = new Color(0.055f, 0.090f, 0.173f, 0.96f);

                TextMeshProUGUI legendTmp = CreateText(
                    "LegendText",
                    footerGo.transform,
                    19f,
                    new Color(0.620f, 0.725f, 0.835f, 1f),
                    TextAlignmentOptions.Left);
                RectTransform legendRect = legendTmp.rectTransform;
                legendRect.anchorMin = new Vector2(0f, 0.5f);
                legendRect.anchorMax = new Vector2(1f, 0.5f);
                legendRect.pivot = new Vector2(0.5f, 0.5f);
                legendRect.anchoredPosition = new Vector2(0f, -22f);
                legendRect.sizeDelta = new Vector2(-96f, 30f);
                legendTmp.text = $"{PathMarkerGlyph} 可选路径   |   [战] 战斗   [精] 精英   [奇] 事件   [奖] 奖励   [休] 休整   [商] 商店   [首] BOSS";

                if (statusText == null)
                {
                    TextMeshProUGUI stTmp = CreateText(
                        "StatusText",
                        footerGo.transform,
                        23f,
                        new Color(0.929f, 0.957f, 0.988f, 1f),
                        TextAlignmentOptions.Left);
                    RectTransform stRect = stTmp.rectTransform;
                    stRect.anchorMin = new Vector2(0f, 0.5f);
                    stRect.anchorMax = new Vector2(1f, 0.5f);
                    stRect.pivot = new Vector2(0.5f, 0.5f);
                    stRect.anchoredPosition = new Vector2(0f, 18f);
                    stRect.sizeDelta = new Vector2(-96f, 36f);
                    statusText = stTmp;
                }
            }

            if (edgesContainer == null)
            {
                var edgesGo = new GameObject("EdgesContainer", typeof(RectTransform));
                edgesGo.transform.SetParent(mapViewportRect, false);
                edgesContainer = edgesGo.GetComponent<RectTransform>();
                edgesContainer.anchorMin = new Vector2(0.5f, 0.5f);
                edgesContainer.anchorMax = new Vector2(0.5f, 0.5f);
                edgesContainer.pivot = new Vector2(0.5f, 0.5f);
                edgesContainer.anchoredPosition = Vector2.zero;
                edgesContainer.sizeDelta = Vector2.zero;
            }

            if (nodesContainer == null)
            {
                var nodesGo = new GameObject("NodesContainer", typeof(RectTransform));
                nodesGo.transform.SetParent(mapViewportRect, false);
                nodesContainer = nodesGo.GetComponent<RectTransform>();
                nodesContainer.anchorMin = new Vector2(0.5f, 0.5f);
                nodesContainer.anchorMax = new Vector2(0.5f, 0.5f);
                nodesContainer.pivot = new Vector2(0.5f, 0.5f);
                nodesContainer.anchoredPosition = Vector2.zero;
                nodesContainer.sizeDelta = Vector2.zero;
            }
        }

        private void EnsurePlaceholderModal()
        {
            if (_runtimePlaceholderModalRoot != null)
            {
                return;
            }

            GameObject rootObj = ResolveRoot();
            var scrimGo = new GameObject("Panel_NodePlaceholder", typeof(RectTransform), typeof(Image));
            scrimGo.transform.SetParent(rootObj.transform, false);
            RectTransform scrimRect = scrimGo.GetComponent<RectTransform>();
            scrimRect.anchorMin = Vector2.zero;
            scrimRect.anchorMax = Vector2.one;
            scrimRect.offsetMin = Vector2.zero;
            scrimRect.offsetMax = Vector2.zero;
            Image scrimImg = scrimGo.GetComponent<Image>();
            scrimImg.color = new Color(0.015f, 0.030f, 0.065f, 0.78f);
            scrimImg.raycastTarget = true;

            var cardGo = new GameObject("PlaceholderCard", typeof(RectTransform), typeof(Image), typeof(Outline));
            cardGo.transform.SetParent(scrimGo.transform, false);
            RectTransform cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(760f, 380f);
            cardRect.anchoredPosition = Vector2.zero;
            cardGo.GetComponent<Image>().color = new Color(0.063f, 0.102f, 0.188f, 0.98f);
            Outline cardBorder = cardGo.GetComponent<Outline>();
            cardBorder.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.78f);
            cardBorder.effectDistance = new Vector2(2f, -2f);

            TextMeshProUGUI modalTitle = CreateText(
                "Title",
                cardGo.transform,
                32f,
                new Color(0.945f, 0.961f, 0.976f, 1f),
                TextAlignmentOptions.Center);
            RectTransform titleRect = modalTitle.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -32f);
            titleRect.sizeDelta = new Vector2(-64f, 46f);

            TextMeshProUGUI modalBody = CreateText(
                "Body",
                cardGo.transform,
                23f,
                new Color(0.843f, 0.890f, 0.945f, 1f),
                TextAlignmentOptions.Center);
            modalBody.textWrappingMode = TextWrappingModes.Normal;
            RectTransform bodyRect = modalBody.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(44f, 110f);
            bodyRect.offsetMax = new Vector2(-44f, -96f);

            var btnGo = new GameObject("Btn_PlaceholderContinue", typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(cardGo.transform, false);
            RectTransform btnRect = btnGo.GetComponent<RectTransform>();
            btnRect.anchorMin = new Vector2(0.5f, 0f);
            btnRect.anchorMax = new Vector2(0.5f, 0f);
            btnRect.pivot = new Vector2(0.5f, 0f);
            btnRect.anchoredPosition = new Vector2(0f, 34f);
            btnRect.sizeDelta = new Vector2(260f, 58f);
            btnGo.GetComponent<Image>().color = new Color(0.118f, 0.329f, 0.522f, 0.98f);

            TextMeshProUGUI btnLabel = CreateText(
                "Label",
                btnGo.transform,
                24f,
                Color.white,
                TextAlignmentOptions.Center);
            RectTransform lblRect = btnLabel.rectTransform;
            lblRect.anchorMin = Vector2.zero;
            lblRect.anchorMax = Vector2.one;
            lblRect.offsetMin = Vector2.zero;
            lblRect.offsetMax = Vector2.zero;
            btnLabel.text = $"{PathMarkerGlyph} 继续前进";

            Button continueBtn = btnGo.GetComponent<Button>();
            continueBtn.onClick.AddListener(HandlePlaceholderContinueClicked);

            _runtimePlaceholderModalRoot = scrimGo;
            _runtimePlaceholderTitleText = modalTitle;
            _runtimePlaceholderBodyText = modalBody;
            _runtimePlaceholderContinueButton = continueBtn;
            scrimGo.SetActive(false);
        }

        private void UpdateHeaderTexts(IRunMapData mapData, RunMapState state)
        {
            if (progressText != null)
            {
                progressText.text =
                    $"Seed: {mapData.Seed}   |   已通关节点: {state.ClearedNodeIds.Count}/{mapData.LayerCount}   |   当前节点: {(state.CurrentNodeId ?? "起点")}";
            }
        }

        private void SpawnLayerHeader(int layerIndex, int layerCount, float x, float y)
        {
            TextMeshProUGUI label = CreateText(
                $"LayerHeader_{layerIndex}",
                edgesContainer,
                20f,
                layerIndex == layerCount - 1
                    ? new Color(0.973f, 0.443f, 0.443f, 0.95f)
                    : new Color(0.580f, 0.686f, 0.808f, 0.85f),
                TextAlignmentOptions.Center);
            RectTransform rect = label.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(140f, LayerHeaderHeight);
            label.text = layerIndex == layerCount - 1 ? "BOSS" : $"第 {layerIndex + 1} 层";
            _layerHeaders.Add(label.gameObject);
        }

        private void SpawnEdgeVisual(MapEdge edge, Vector2 fromPos, Vector2 toPos, RunMapState state)
        {
            MapNodeState fromState = state.GetNodeState(edge.FromNodeId);
            MapNodeState toState = state.GetNodeState(edge.ToNodeId);

            bool isAvailablePath = !state.IsCurrentNodeInProgress
                && !string.IsNullOrEmpty(state.CurrentNodeId)
                && StringComparer.Ordinal.Equals(edge.FromNodeId, state.CurrentNodeId)
                && toState == MapNodeState.Available;

            bool isClearedPath = fromState == MapNodeState.Cleared
                && (toState == MapNodeState.Cleared || toState == MapNodeState.Current);

            bool isSkippedPath = fromState == MapNodeState.Skipped || toState == MapNodeState.Skipped;

            Color lineColor;
            float thickness;
            if (isAvailablePath)
            {
                lineColor = availableEdgeColor;
                thickness = 5f;
            }
            else if (isClearedPath)
            {
                lineColor = clearedEdgeColor;
                thickness = 3.5f;
            }
            else if (isSkippedPath)
            {
                lineColor = skippedEdgeColor;
                thickness = 2f;
            }
            else
            {
                lineColor = lockedEdgeColor;
                thickness = 2.5f;
            }

            Vector2 delta = toPos - fromPos;
            float length = delta.magnitude;
            float angleDeg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Vector2 midpoint = (fromPos + toPos) * 0.5f;

            var edgeGo = new GameObject($"Edge_{edge.FromNodeId}_To_{edge.ToNodeId}", typeof(RectTransform), typeof(Image));
            edgeGo.transform.SetParent(edgesContainer, false);
            RectTransform edgeRect = edgeGo.GetComponent<RectTransform>();
            edgeRect.anchorMin = new Vector2(0.5f, 0.5f);
            edgeRect.anchorMax = new Vector2(0.5f, 0.5f);
            edgeRect.pivot = new Vector2(0.5f, 0.5f);
            edgeRect.anchoredPosition = midpoint;
            edgeRect.sizeDelta = new Vector2(length, thickness);
            edgeRect.localRotation = Quaternion.Euler(0f, 0f, angleDeg);

            Image lineImg = edgeGo.GetComponent<Image>();
            lineImg.color = lineColor;
            lineImg.raycastTarget = false;

            TextMeshProUGUI markerTmp = null;
            if (isAvailablePath)
            {
                markerTmp = CreateText(
                    "PathMarker",
                    edgeGo.transform,
                    26f,
                    new Color(0.984f, 0.827f, 0.255f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform mRect = markerTmp.rectTransform;
                mRect.anchorMin = new Vector2(0.5f, 0.5f);
                mRect.anchorMax = new Vector2(0.5f, 0.5f);
                mRect.pivot = new Vector2(0.5f, 0.5f);
                mRect.anchoredPosition = new Vector2(0f, 14f);
                mRect.sizeDelta = new Vector2(36f, 32f);
                markerTmp.text = PathMarkerGlyph;
            }

            _edges.Add(new RenderedEdgeEntry
            {
                Edge = edge,
                Root = edgeGo,
                LineImage = lineImg,
                MarkerText = markerTmp
            });
        }

        private void SpawnNodeButton(MapNodeData node, MapNodeState state, Vector2 position)
        {
            var nodeGo = new GameObject(
                $"Node_{node.NodeId}",
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(Button));
            nodeGo.transform.SetParent(nodesContainer, false);

            bool isBoss = node.NodeType == MapNodeType.Boss;
            RectTransform rect = nodeGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = isBoss
                ? new Vector2(BossNodeWidth, BossNodeHeight)
                : new Vector2(StandardNodeWidth, StandardNodeHeight);

            Image fillImg = nodeGo.GetComponent<Image>();
            Outline border = nodeGo.GetComponent<Outline>();
            Button button = nodeGo.GetComponent<Button>();
            button.targetGraphic = fillImg;

            Color fillColor;
            Color borderColor;
            Color textColor;
            bool interactable;

            switch (state)
            {
                case MapNodeState.Available:
                    fillColor = ResolveAvailableFillColor(node.NodeType);
                    borderColor = node.NodeType == MapNodeType.Reward
                        ? availableRewardBorderColor
                        : availableBorderColor;
                    textColor = new Color(0.980f, 0.992f, 1.0f, 1.0f);
                    interactable = true;
                    break;

                case MapNodeState.Current:
                    fillColor = currentFillColor;
                    borderColor = currentBorderColor;
                    textColor = new Color(1.0f, 0.969f, 0.859f, 1.0f);
                    interactable = false;
                    break;

                case MapNodeState.Cleared:
                    fillColor = clearedFillColor;
                    borderColor = clearedBorderColor;
                    textColor = new Color(0.690f, 0.733f, 0.788f, 0.92f);
                    interactable = false;
                    break;

                case MapNodeState.Skipped:
                    fillColor = skippedFillColor;
                    borderColor = skippedBorderColor;
                    textColor = new Color(0.451f, 0.486f, 0.537f, 0.55f);
                    interactable = false;
                    break;

                default:
                    fillColor = lockedFillColor;
                    borderColor = lockedBorderColor;
                    textColor = new Color(0.569f, 0.643f, 0.745f, 0.80f);
                    interactable = false;
                    break;
            }

            fillImg.color = fillColor;
            fillImg.raycastTarget = true;

            border.effectColor = borderColor;
            border.effectDistance = state == MapNodeState.Available || state == MapNodeState.Current
                ? new Vector2(3f, -3f)
                : new Vector2(1.5f, -1.5f);

            button.interactable = interactable;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.85f, 0.92f, 1f, 1f);
            colors.disabledColor = Color.white;
            button.colors = colors;

            string capturedNodeId = node.NodeId;
            button.onClick.AddListener(() => HandleNodeButtonClicked(capturedNodeId));

            TextMeshProUGUI label = CreateText(
                "Label",
                nodeGo.transform,
                isBoss ? 22f : 20f,
                textColor,
                TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.Normal;
            RectTransform labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(8f, 6f);
            labelRect.offsetMax = new Vector2(-8f, -6f);
            label.text = FormatNodeButtonText(node, state);

            _nodesById[node.NodeId] = new RenderedNodeEntry
            {
                Data = node,
                State = state,
                Root = nodeGo,
                Rect = rect,
                Button = button,
                FillImage = fillImg,
                BorderOutline = border,
                LabelText = label
            };
        }

        private Button CreateHeaderButton(
            string name,
            Transform parent,
            string labelText,
            Vector2 anchoredPos,
            Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Button));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image img = go.GetComponent<Image>();
            img.color = new Color(0.118f, 0.227f, 0.373f, 0.95f);
            Outline outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.55f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            TextMeshProUGUI tmp = CreateText("Label", go.transform, 21f, Color.white, TextAlignmentOptions.Center);
            RectTransform lblRect = tmp.rectTransform;
            lblRect.anchorMin = Vector2.zero;
            lblRect.anchorMax = Vector2.one;
            lblRect.offsetMin = Vector2.zero;
            lblRect.offsetMax = Vector2.zero;
            tmp.text = labelText;

            return go.GetComponent<Button>();
        }

        private TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();

            if (fontSourceText != null)
            {
                if (fontSourceText.font != null)
                {
                    tmp.font = fontSourceText.font;
                }

                if (fontSourceText.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSourceText.fontSharedMaterial;
                }
            }

            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            return tmp;
        }

        private void ClearRenderedElements()
        {
            foreach (RenderedNodeEntry entry in _nodesById.Values)
            {
                if (entry.Button != null)
                {
                    entry.Button.onClick.RemoveAllListeners();
                }

                DestroySafe(entry.Root);
            }

            _nodesById.Clear();

            for (int i = 0; i < _edges.Count; i++)
            {
                DestroySafe(_edges[i].Root);
            }

            _edges.Clear();

            for (int i = 0; i < _layerHeaders.Count; i++)
            {
                DestroySafe(_layerHeaders[i]);
            }

            _layerHeaders.Clear();
        }

        private Color ResolveAvailableFillColor(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Boss:
                    return availableBossFillColor;
                case MapNodeType.Elite:
                    return availableEliteFillColor;
                case MapNodeType.Reward:
                    return availableRewardFillColor;
                default:
                    return availableFillColor;
            }
        }

        private static string BuildDefaultPlaceholderDescription(MapNodeData node)
        {
            switch (node.NodeType)
            {
                case MapNodeType.Event:
                    return $"已抵达随机事件节点 {node.NodeId}（Seed: {node.BattleSeed}）。\n事件系统将在后续接入，当前可直接继续推进航图。";
                case MapNodeType.Rest:
                    return $"已抵达休整营地节点 {node.NodeId}（Seed: {node.BattleSeed}）。\n休整与强化功能将在后续接入，当前可直接继续推进航图。";
                case MapNodeType.Shop:
                    return $"已抵达星际商店节点 {node.NodeId}（Seed: {node.BattleSeed}）。\n商店与交易功能将在后续接入，当前可直接继续推进航图。";
                case MapNodeType.Reward:
                    return $"已抵达星阵奖励节点 {node.NodeId}（Seed: {node.BattleSeed}）。\n可直接领取 Buff 3 选 1 与遗物奖励，无需战斗。";
                default:
                    return $"已抵达节点 {node.NodeId}，点击继续推进航图。";
            }
        }

        private void HandleNodeButtonClicked(string nodeId)
        {
            NodeSelected?.Invoke(nodeId);
        }

        private void HandlePlaceholderContinueClicked()
        {
            PlaceholderContinueRequested?.Invoke();
        }

        private void HandleReturnToStartClicked()
        {
            ReturnToStartRequested?.Invoke();
        }

        private void HandleSettingsClicked()
        {
            SettingsRequested?.Invoke();
        }

        private static void DestroySafe(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(go);
            }
            else
            {
                DestroyImmediate(go);
            }
        }
    }
}
