using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24 独立全屏选关页（NextNodeChoicePageView，1920x1200 Tactical Grid 风格）：
    /// - 顶部状态栏（层数标题、HP、星尘、设置/返回主界面）；
    /// - 左侧主画布渲染 1–3 张结构分层的大卡（彻底修复根节点 100x100 导致的文字竖条重叠 Bug）；
    /// - 右侧战术详情面板（节点威胁度、严格列主序 3x3 敌人阵型预览格、预期奖励标签、ENTER STAGE &gt; 按钮）；
    /// - 底部图例栏与 FooterStatusText（接入中文字体自动回退与全层级同步，彻底修复缺字黄字 Bug）。
    /// </summary>
    public sealed class NextNodeChoicePageView : MonoBehaviour
    {
        private sealed class CardHoverRelay : MonoBehaviour, IPointerEnterHandler
        {
            private Action _onHovered;

            public void Bind(Action onHovered)
            {
                _onHovered = onHovered;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _onHovered?.Invoke();
            }
        }

        private sealed class ChoiceCardEntry
        {
            public MapNodeData Node;
            public GameObject Root;
            public Button Button;
            public Outline Border;
            public Image Background;
            public TMP_Text LabelText;
        }

        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private RectTransform cardsContainer;
        [SerializeField] private TMP_Text footerStatusText;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<ChoiceCardEntry> _renderedCards = new List<ChoiceCardEntry>(3);
        private bool _initialized;

        // 右侧战术详情面板运行时引用
        private TMP_Text _detailTitleText;
        private TMP_Text _detailThreatText;
        private TMP_Text _detailDescText;
        private TMP_Text _detailRewardText;
        private Image[] _detailGridImages;
        private TMP_Text[] _detailGridTexts;
        private Button _enterStageButton;
        private TextMeshProUGUI _enterStageButtonLabel;
        private MapNodeData _previewedNode;

        public event Action<string> ChoiceSelected;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public int RenderedChoiceCount => _renderedCards.Count;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }

            if (_enterStageButton != null)
            {
                _enterStageButton.onClick.RemoveListener(HandleEnterStageClicked);
            }

            ClearCards();
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }

            if (_enterStageButton != null)
            {
                _enterStageButton.onClick.AddListener(HandleEnterStageClicked);
            }
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染指定层的 1–3 张下一关候选大卡片，并同步右侧列主序 3x3 战术预览面板。
        /// </summary>
        public void RenderChoices(
            int layerNumber,
            int totalLayers,
            IReadOnlyList<MapNodeData> choices,
            string subtitleOverride = null)
        {
            InitializeIfNeeded();
            ClearCards();
            _previewedNode = null;

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "选择下一站");
            }

            int count = choices != null ? choices.Count : 0;
            if (subtitleText != null)
            {
                subtitleText.text = !string.IsNullOrWhiteSpace(subtitleOverride)
                    ? subtitleOverride
                    : (count <= 1
                        ? "> 请确认前往本层固定节点"
                        : $"> 请从以下 {count} 个下一关候选中任选 1 项前进（悬停可预览右侧阵型）");
            }

            if (count == 0)
            {
                if (footerStatusText != null)
                {
                    footerStatusText.text = "> 当前暂无可选节点";
                }

                UpdateDetailPanel(null);
                return;
            }

            float cardWidth = count >= 3 ? 364f : 410f;
            const float cardHeight = 560f;
            float cardSpacing = count >= 3 ? 28f : 44f;
            float totalWidth = (count * cardWidth) + ((count - 1) * cardSpacing);
            float startX = (-totalWidth * 0.5f) + (cardWidth * 0.5f);

            for (int i = 0; i < count; i++)
            {
                MapNodeData node = choices[i];
                if (node == null)
                {
                    continue;
                }

                float x = startX + (i * (cardWidth + cardSpacing));
                SpawnChoiceCard(node, new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }

            if (_renderedCards.Count > 0)
            {
                SelectPreviewNode(_renderedCards[0].Node);
            }

            if (footerStatusText != null)
            {
                TacticalUiTheme.ApplyFont(footerStatusText, fontSourceText);
                footerStatusText.text = $"> 第 {Mathf.Max(1, layerNumber)} / {Mathf.Max(1, totalLayers)} 层  |  点击任意卡片或右侧 ENTER STAGE > 立即出发";
            }
        }

        public bool TryGetChoiceButton(string nodeId, out Button button)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                string trimmed = nodeId.Trim();
                for (int i = 0; i < _renderedCards.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_renderedCards[i].Node.NodeId, trimmed))
                    {
                        button = _renderedCards[i].Button;
                        return button != null;
                    }
                }
            }

            button = null;
            return false;
        }

        public bool TryGetChoiceLabel(string nodeId, out string labelText)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                string trimmed = nodeId.Trim();
                for (int i = 0; i < _renderedCards.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_renderedCards[i].Node.NodeId, trimmed)
                        && _renderedCards[i].LabelText != null)
                    {
                        labelText = _renderedCards[i].LabelText.text;
                        return true;
                    }
                }
            }

            labelText = string.Empty;
            return false;
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        private void EnsureDefaultLayout()
        {
            GameObject rootObj = ResolveRoot();
            TacticalUiTheme.EnsureFullScreenTacticalRoot(rootObj, addGridBackdrop: true);

            if (headerText == null || subtitleText == null)
            {
                TacticalUiTheme.CreateTopStatusBar(
                    rootObj.transform,
                    fontSourceText,
                    ref headerText,
                    ref subtitleText,
                    ref settingsButton,
                    ref returnToStartButton,
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "选择下一站"),
                    "> 请选择下一站前进路线",
                    out _,
                    out _);
            }

            const float rightPanelWidth = 432f;
            const float outerPadding = 36f;

            if (cardsContainer == null)
            {
                Image leftFrame = TacticalUiTheme.CreatePanel(
                    "ChoiceCanvasFrame",
                    rootObj.transform,
                    TacticalUiTheme.PanelBg,
                    TacticalUiTheme.SlateBorder,
                    1.5f);
                RectTransform frameRect = leftFrame.rectTransform;
                frameRect.anchorMin = Vector2.zero;
                frameRect.anchorMax = Vector2.one;
                frameRect.offsetMin = new Vector2(outerPadding, TacticalUiTheme.BottomBarHeight + 20f);
                frameRect.offsetMax = new Vector2(-(rightPanelWidth + (outerPadding * 2f) - 12f), -(TacticalUiTheme.TopBarHeight + 20f));

                TextMeshProUGUI sectionTag = TacticalUiTheme.CreateText(
                    "SectionTag",
                    leftFrame.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.CyanGlow,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform stRect = sectionTag.rectTransform;
                stRect.anchorMin = new Vector2(0f, 1f);
                stRect.anchorMax = new Vector2(1f, 1f);
                stRect.pivot = new Vector2(0.5f, 1f);
                stRect.anchoredPosition = new Vector2(0f, -16f);
                stRect.sizeDelta = new Vector2(-48f, 26f);
                sectionTag.text = "SECTOR ROUTE SELECTION // 下一站星域分支";

                var containerGo = new GameObject("ChoiceCardsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(leftFrame.transform, false);
                cardsContainer = containerGo.GetComponent<RectTransform>();
                cardsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                cardsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                cardsContainer.pivot = new Vector2(0.5f, 0.5f);
                cardsContainer.anchoredPosition = new Vector2(0f, -14f);
                cardsContainer.sizeDelta = new Vector2(1260f, 620f);
            }

            EnsureRightDetailPanel(rootObj.transform, rightPanelWidth, outerPadding);

            if (footerStatusText == null)
            {
                var footerBar = new GameObject("FooterBar", typeof(RectTransform), typeof(Image));
                footerBar.transform.SetParent(rootObj.transform, false);
                RectTransform fbRect = footerBar.GetComponent<RectTransform>();
                fbRect.anchorMin = new Vector2(0f, 0f);
                fbRect.anchorMax = new Vector2(1f, 0f);
                fbRect.pivot = new Vector2(0.5f, 0f);
                fbRect.anchoredPosition = Vector2.zero;
                fbRect.sizeDelta = new Vector2(0f, TacticalUiTheme.BottomBarHeight);
                footerBar.GetComponent<Image>().color = TacticalUiTheme.BottomBarBg;

                TextMeshProUGUI legendTmp = TacticalUiTheme.CreateText(
                    "LegendText",
                    footerBar.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform lRect = legendTmp.rectTransform;
                lRect.anchorMin = new Vector2(0f, 0.5f);
                lRect.anchorMax = new Vector2(0.55f, 0.5f);
                lRect.pivot = new Vector2(0f, 0.5f);
                lRect.anchoredPosition = new Vector2(40f, 0f);
                lRect.sizeDelta = new Vector2(-40f, 30f);
                legendTmp.text = "> 可选   |   [战] 战斗   [精] 精英   [奇] 事件   [奖] 奖励   [商] 商店   [休] 休整   [首] BOSS";

                TextMeshProUGUI footerTmp = TacticalUiTheme.CreateText(
                    "FooterStatusText",
                    footerBar.transform,
                    fontSourceText,
                    18f,
                    TacticalUiTheme.TextSecondary,
                    TextAlignmentOptions.Right,
                    false,
                    false);
                RectTransform fRect = footerTmp.rectTransform;
                fRect.anchorMin = new Vector2(0.45f, 0.5f);
                fRect.anchorMax = new Vector2(1f, 0.5f);
                fRect.pivot = new Vector2(1f, 0.5f);
                fRect.anchoredPosition = new Vector2(-40f, 0f);
                fRect.sizeDelta = new Vector2(-40f, 32f);
                footerStatusText = footerTmp;
            }
        }

        private void EnsureRightDetailPanel(Transform rootTransform, float panelWidth, float outerPadding)
        {
            if (_detailTitleText != null)
            {
                return;
            }

            Image detailPanel = TacticalUiTheme.CreatePanel(
                "RightNodeDetailPanel",
                rootTransform,
                TacticalUiTheme.PanelBg,
                TacticalUiTheme.CyanSoft,
                2f);
            RectTransform rect = detailPanel.rectTransform;
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.offsetMin = new Vector2(-(panelWidth + outerPadding), TacticalUiTheme.BottomBarHeight + 20f);
            rect.offsetMax = new Vector2(-outerPadding, -(TacticalUiTheme.TopBarHeight + 20f));

            TextMeshProUGUI headerTag = TacticalUiTheme.CreateText(
                "DetailTag",
                detailPanel.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.CyanGlow,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform htRect = headerTag.rectTransform;
            htRect.anchorMin = new Vector2(0f, 1f);
            htRect.anchorMax = new Vector2(1f, 1f);
            htRect.pivot = new Vector2(0.5f, 1f);
            htRect.anchoredPosition = new Vector2(0f, -18f);
            htRect.sizeDelta = new Vector2(-48f, 24f);
            headerTag.text = "TACTICAL INTEL // 节点战术预览";

            _detailTitleText = TacticalUiTheme.CreateText(
                "DetailTitle",
                detailPanel.transform,
                fontSourceText,
                28f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                true,
                false);
            RectTransform dtRect = _detailTitleText.rectTransform;
            dtRect.anchorMin = new Vector2(0f, 1f);
            dtRect.anchorMax = new Vector2(1f, 1f);
            dtRect.pivot = new Vector2(0.5f, 1f);
            dtRect.anchoredPosition = new Vector2(0f, -48f);
            dtRect.sizeDelta = new Vector2(-48f, 38f);
            _detailTitleText.text = "普通战斗";

            _detailThreatText = TacticalUiTheme.CreateText(
                "DetailThreat",
                detailPanel.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.CyanGlow,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform thRect = _detailThreatText.rectTransform;
            thRect.anchorMin = new Vector2(0f, 1f);
            thRect.anchorMax = new Vector2(1f, 1f);
            thRect.pivot = new Vector2(0.5f, 1f);
            thRect.anchoredPosition = new Vector2(0f, -92f);
            thRect.sizeDelta = new Vector2(-48f, 26f);

            _detailDescText = TacticalUiTheme.CreateText(
                "DetailDesc",
                detailPanel.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                true,
                true);
            RectTransform ddRect = _detailDescText.rectTransform;
            ddRect.anchorMin = new Vector2(0f, 1f);
            ddRect.anchorMax = new Vector2(1f, 1f);
            ddRect.pivot = new Vector2(0.5f, 1f);
            ddRect.anchoredPosition = new Vector2(0f, -126f);
            ddRect.sizeDelta = new Vector2(-48f, 76f);

            TextMeshProUGUI gridCaption = TacticalUiTheme.CreateText(
                "GridCaption",
                detailPanel.transform,
                fontSourceText,
                16f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform gcRect = gridCaption.rectTransform;
            gcRect.anchorMin = new Vector2(0f, 1f);
            gcRect.anchorMax = new Vector2(1f, 1f);
            gcRect.pivot = new Vector2(0.5f, 1f);
            gcRect.anchoredPosition = new Vector2(0f, -214f);
            gcRect.sizeDelta = new Vector2(-48f, 26f);
            gridCaption.text = "敌方 3x3 阵型预览（列主序：前/中/后排）";

            GameObject gridObj = TacticalUiTheme.CreateColumnMajorEnemyGridPreview(
                detailPanel.transform,
                fontSourceText,
                out _detailGridImages,
                out _detailGridTexts);
            RectTransform gRect = gridObj.GetComponent<RectTransform>();
            gRect.anchorMin = new Vector2(0.5f, 1f);
            gRect.anchorMax = new Vector2(0.5f, 1f);
            gRect.pivot = new Vector2(0.5f, 1f);
            gRect.anchoredPosition = new Vector2(0f, -248f);

            Image rewardBox = TacticalUiTheme.CreatePanel(
                "RewardPreviewBox",
                detailPanel.transform,
                TacticalUiTheme.InsetBg,
                new Color(TacticalUiTheme.AmberGlow.r, TacticalUiTheme.AmberGlow.g, TacticalUiTheme.AmberGlow.b, 0.55f),
                1.5f);
            RectTransform rbRect = rewardBox.rectTransform;
            rbRect.anchorMin = new Vector2(0f, 0f);
            rbRect.anchorMax = new Vector2(1f, 0f);
            rbRect.pivot = new Vector2(0.5f, 0f);
            rbRect.anchoredPosition = new Vector2(0f, 112f);
            rbRect.sizeDelta = new Vector2(-48f, 92f);

            TextMeshProUGUI rwHeader = TacticalUiTheme.CreateText(
                "RewardHeader",
                rewardBox.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.AmberBright,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform rwhRect = rwHeader.rectTransform;
            rwhRect.anchorMin = new Vector2(0f, 1f);
            rwhRect.anchorMax = new Vector2(1f, 1f);
            rwhRect.pivot = new Vector2(0.5f, 1f);
            rwhRect.anchoredPosition = new Vector2(0f, -10f);
            rwhRect.sizeDelta = new Vector2(-28f, 22f);
            rwHeader.text = "EXPECTED REWARDS // 预期奖励";

            _detailRewardText = TacticalUiTheme.CreateText(
                "RewardBody",
                rewardBox.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                true,
                true);
            RectTransform rwbRect = _detailRewardText.rectTransform;
            rwbRect.anchorMin = new Vector2(0f, 0f);
            rwbRect.anchorMax = new Vector2(1f, 1f);
            rwbRect.offsetMin = new Vector2(14f, 10f);
            rwbRect.offsetMax = new Vector2(-14f, -34f);

            _enterStageButton = TacticalUiTheme.CreateStyledButton(
                "Btn_EnterStage",
                detailPanel.transform,
                fontSourceText,
                "ENTER STAGE >",
                23f,
                TacticalUiTheme.PrimaryActionBg,
                TacticalUiTheme.CyanGlow,
                new Vector2(368f, 64f),
                out _enterStageButtonLabel,
                2.5f);
            RectTransform btnRect = _enterStageButton.GetComponent<RectTransform>();
            btnRect.anchorMin = new Vector2(0.5f, 0f);
            btnRect.anchorMax = new Vector2(0.5f, 0f);
            btnRect.pivot = new Vector2(0.5f, 0f);
            btnRect.anchoredPosition = new Vector2(0f, 28f);
        }

        private void SpawnChoiceCard(MapNodeData node, Vector2 anchoredPos, Vector2 size)
        {
            Color accent = IndependentPageUiHelper.GetNodeAccentColor(node.NodeType);
            string typeTag = NodeMapPageView.FormatNodeTypeLabel(node.NodeType);
            string displayName = IndependentPageUiHelper.FormatNodeDisplayName(node.NodeType);
            string desc = IndependentPageUiHelper.FormatNodeShortDescription(node.NodeType);
            TacticalUiTheme.GetNodeThreatMeta(node.NodeType, out string threatLabel, out Color threatColor, out string rewardPreview);

            var cardGo = new GameObject($"Card_{node.NodeId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(cardsContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = cardGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.CardBg;

            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = accent;
            border.effectDistance = new Vector2(2.5f, -2.5f);

            // 顶部色带
            var stripGo = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            stripGo.transform.SetParent(cardGo.transform, false);
            RectTransform stripRect = stripGo.GetComponent<RectTransform>();
            stripRect.anchorMin = new Vector2(0f, 1f);
            stripRect.anchorMax = new Vector2(1f, 1f);
            stripRect.pivot = new Vector2(0.5f, 1f);
            stripRect.anchoredPosition = Vector2.zero;
            stripRect.sizeDelta = new Vector2(0f, 8f);
            Image stripImg = stripGo.GetComponent<Image>();
            stripImg.color = accent;
            stripImg.raycastTarget = false;

            // 1) 顶部类型与节点 ID 标签
            TextMeshProUGUI topTag = TacticalUiTheme.CreateText(
                "TypeTag",
                cardGo.transform,
                fontSourceText,
                18f,
                accent,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform ttRect = topTag.rectTransform;
            ttRect.anchorMin = new Vector2(0f, 1f);
            ttRect.anchorMax = new Vector2(1f, 1f);
            ttRect.pivot = new Vector2(0.5f, 1f);
            ttRect.anchoredPosition = new Vector2(0f, -24f);
            ttRect.sizeDelta = new Vector2(-36f, 28f);
            topTag.text = $"{typeTag}  |  {node.NodeId}";

            // 2) 居中几何徽章框
            Image emblemBox = TacticalUiTheme.CreatePanel(
                "EmblemFrame",
                cardGo.transform,
                TacticalUiTheme.InsetBg,
                accent,
                2f);
            RectTransform ebRect = emblemBox.rectTransform;
            ebRect.anchorMin = new Vector2(0.5f, 1f);
            ebRect.anchorMax = new Vector2(0.5f, 1f);
            ebRect.pivot = new Vector2(0.5f, 1f);
            ebRect.anchoredPosition = new Vector2(0f, -72f);
            ebRect.sizeDelta = new Vector2(104f, 104f);

            TextMeshProUGUI emblemGlyph = TacticalUiTheme.CreateText(
                "EmblemGlyph",
                emblemBox.transform,
                fontSourceText,
                44f,
                accent,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform egRect = emblemGlyph.rectTransform;
            egRect.anchorMin = Vector2.zero;
            egRect.anchorMax = Vector2.one;
            egRect.offsetMin = Vector2.zero;
            egRect.offsetMax = Vector2.zero;
            emblemGlyph.text = TacticalUiTheme.FormatNodeShortGlyph(node.NodeType);

            // 3) 独立标题文本（保留为 LabelText 以兼容 TryGetChoiceLabel）
            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "CardText",
                cardGo.transform,
                fontSourceText,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -196f);
            titleRect.sizeDelta = new Vector2(-40f, 42f);
            titleTmp.text = $"<b>{displayName}</b>";

            // 4) 威胁度标签
            TextMeshProUGUI threatTmp = TacticalUiTheme.CreateText(
                "ThreatText",
                cardGo.transform,
                fontSourceText,
                16f,
                threatColor,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform thRect = threatTmp.rectTransform;
            thRect.anchorMin = new Vector2(0f, 1f);
            thRect.anchorMax = new Vector2(1f, 1f);
            thRect.pivot = new Vector2(0.5f, 1f);
            thRect.anchoredPosition = new Vector2(0f, -244f);
            thRect.sizeDelta = new Vector2(-40f, 26f);
            threatTmp.text = threatLabel;

            // 5) 独立描述文本（明确宽度，杜绝竖条重叠）
            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "DescText",
                cardGo.transform,
                fontSourceText,
                19f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Top,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 1f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.pivot = new Vector2(0.5f, 1f);
            dRect.anchoredPosition = new Vector2(0f, -284f);
            dRect.sizeDelta = new Vector2(-48f, 112f);
            descTmp.text = desc;

            // 6) 预期奖励小条
            TextMeshProUGUI rwTmp = TacticalUiTheme.CreateText(
                "RewardTag",
                cardGo.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.AmberBright,
                TextAlignmentOptions.Center,
                false,
                true);
            RectTransform rRect = rwTmp.rectTransform;
            rRect.anchorMin = new Vector2(0f, 0f);
            rRect.anchorMax = new Vector2(1f, 0f);
            rRect.pivot = new Vector2(0.5f, 0f);
            rRect.anchoredPosition = new Vector2(0f, 94f);
            rRect.sizeDelta = new Vector2(-40f, 44f);
            rwTmp.text = rewardPreview;

            // 7) 底部行动条
            Image ctaBar = TacticalUiTheme.CreatePanel(
                "CtaBar",
                cardGo.transform,
                new Color(accent.r * 0.25f, accent.g * 0.25f, accent.b * 0.25f, 0.92f),
                accent,
                1.5f);
            RectTransform ctaRect = ctaBar.rectTransform;
            ctaRect.anchorMin = new Vector2(0f, 0f);
            ctaRect.anchorMax = new Vector2(1f, 0f);
            ctaRect.pivot = new Vector2(0.5f, 0f);
            ctaRect.anchoredPosition = new Vector2(0f, 24f);
            ctaRect.sizeDelta = new Vector2(-48f, 52f);

            TextMeshProUGUI ctaLbl = TacticalUiTheme.CreateText(
                "CtaLabel",
                ctaBar.transform,
                fontSourceText,
                21f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform clRect = ctaLbl.rectTransform;
            clRect.anchorMin = Vector2.zero;
            clRect.anchorMax = Vector2.one;
            clRect.offsetMin = Vector2.zero;
            clRect.offsetMax = Vector2.zero;
            ctaLbl.text = $"{TacticalUiTheme.ActionArrow} 前往节点";

            Button btn = cardGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            string capturedId = node.NodeId;
            MapNodeData capturedNode = node;
            btn.onClick.AddListener(() => ChoiceSelected?.Invoke(capturedId));

            CardHoverRelay hoverRelay = cardGo.AddComponent<CardHoverRelay>();
            hoverRelay.Bind(() => SelectPreviewNode(capturedNode));

            _renderedCards.Add(new ChoiceCardEntry
            {
                Node = node,
                Root = cardGo,
                Button = btn,
                Border = border,
                Background = bg,
                LabelText = titleTmp
            });
        }

        private void SelectPreviewNode(MapNodeData node)
        {
            _previewedNode = node;
            UpdateDetailPanel(node);

            for (int i = 0; i < _renderedCards.Count; i++)
            {
                ChoiceCardEntry entry = _renderedCards[i];
                bool isSelected = node != null && StringComparer.Ordinal.Equals(entry.Node.NodeId, node.NodeId);
                if (entry.Background != null)
                {
                    entry.Background.color = isSelected ? TacticalUiTheme.CardSelectedBg : TacticalUiTheme.CardBg;
                }

                if (entry.Border != null)
                {
                    entry.Border.effectDistance = isSelected ? new Vector2(3.5f, -3.5f) : new Vector2(2f, -2f);
                }
            }
        }

        private void UpdateDetailPanel(MapNodeData node)
        {
            if (_detailTitleText == null)
            {
                return;
            }

            if (node == null)
            {
                _detailTitleText.text = "未选择节点";
                if (_detailThreatText != null) _detailThreatText.text = "威胁度：--";
                if (_detailDescText != null) _detailDescText.text = "请从左侧选择一个前进节点。";
                if (_detailRewardText != null) _detailRewardText.text = "--";
                TacticalUiTheme.RefreshColumnMajorEnemyGridPreview(MapNodeType.Event, 0, _detailGridImages, _detailGridTexts);
                if (_enterStageButton != null) _enterStageButton.interactable = false;
                return;
            }

            TacticalUiTheme.GetNodeThreatMeta(node.NodeType, out string threatLabel, out Color threatColor, out string rewardPreview);
            _detailTitleText.text = $"{NodeMapPageView.FormatNodeTypeLabel(node.NodeType)}  ({node.NodeId})";
            if (_detailThreatText != null)
            {
                _detailThreatText.text = threatLabel;
                _detailThreatText.color = threatColor;
            }

            if (_detailDescText != null)
            {
                _detailDescText.text = IndependentPageUiHelper.FormatNodeShortDescription(node.NodeType);
            }

            if (_detailRewardText != null)
            {
                _detailRewardText.text = rewardPreview;
            }

            TacticalUiTheme.RefreshColumnMajorEnemyGridPreview(node.NodeType, node.LayerIndex, _detailGridImages, _detailGridTexts);

            if (_enterStageButton != null)
            {
                _enterStageButton.interactable = true;
            }

            if (_enterStageButtonLabel != null)
            {
                _enterStageButtonLabel.text = node.IsCombatNode ? "ENTER STAGE >" : "ENTER NODE >";
            }
        }

        private void ClearCards()
        {
            for (int i = 0; i < _renderedCards.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_renderedCards[i].Root);
            }

            _renderedCards.Clear();
        }

        private void HandleEnterStageClicked()
        {
            if (_previewedNode != null)
            {
                ChoiceSelected?.Invoke(_previewedNode.NodeId);
            }
        }

        private void HandleSettingsClicked()
        {
            SettingsRequested?.Invoke();
        }

        private void HandleReturnToStartClicked()
        {
            ReturnToStartRequested?.Invoke();
        }
    }
}
