using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using StarGrid.Core.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T78 商店与休整区统一复用的 Buff 融合浮层面板（1920x1200 深海蓝黑 + 青蓝/琥珀金风格）：
    /// - 展示全部当前可融合的 FusionEx 配方：系列图标（复用 Resources/Art/BuffSeries/）、名称、
    ///   系列与阶位标签（复用 TacticalUiTheme）、两张前置 2★ 名称、纵向 ScrollRect 描述区与费用/确认按钮；
    /// - 商店模式显示递增星尘定价（星尘不足时按钮置灰并展示原因），休整区模式显示「免费」；
    /// - 严禁使用 U+25B6 字符，不引入 Unity.InputSystem。
    /// </summary>
    public sealed class BuffFusionPanelView : MonoBehaviour
    {
        public static readonly Color AffordableCostColor = TacticalUiTheme.AmberBright;
        public static readonly Color UnaffordableCostColor = new Color(0.973f, 0.443f, 0.443f, 1.0f);
        public static readonly Color FreeCostColor = TacticalUiTheme.EmeraldGlow;

        private sealed class RenderedRecipeCard
        {
            public GameObject Root;
            public string RecipeBuffId;
            public Image SeriesIcon;
            public TMP_Text TitleText;
            public TMP_Text BadgeText;
            public TMP_Text PrerequisitesText;
            public TMP_Text DescriptionText;
            public ScrollRect DescriptionScrollRect;
            public TMP_Text CostText;
            public Button FuseButton;
            public TMP_Text FuseButtonLabel;
            public TMP_Text ReasonText;
        }

        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<RenderedRecipeCard> _cards = new List<RenderedRecipeCard>(4);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);

        private RectTransform _modalPanel;
        private TMP_Text _titleText;
        private TMP_Text _metaText;
        private TMP_Text _statusText;
        private TMP_Text _emptyStateText;
        private RectTransform _cardsContentRoot;
        private ScrollRect _cardsScrollRect;
        private Button _closeButton;
        private bool _initialized;
        private bool _isFreeMode;
        private int _currentCurrency;
        private int _currentFusionCost;

        public event Action<string> FuseRequested;
        public event Action CloseRequested;

        public bool IsVisible => gameObject.activeSelf;
        public bool IsFreeMode => _isFreeMode;
        public int RenderedRecipeCount => _cards.Count;
        public string TitleText => _titleText != null ? _titleText.text : string.Empty;
        public string MetaText => _metaText != null ? _metaText.text : string.Empty;
        public string StatusText => _statusText != null ? _statusText.text : string.Empty;
        public string EmptyStateText => _emptyStateText != null && _emptyStateText.gameObject.activeSelf ? _emptyStateText.text : string.Empty;
        public Button CloseButton => _closeButton;

        /// <summary>在指定父节点下创建运行时默认 Buff 融合浮层面板（初始隐藏）。</summary>
        public static BuffFusionPanelView CreateRuntimePanel(
            Transform parent,
            TMP_Text fontSource,
            string objectName = "BuffFusionPanel_Runtime")
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(parent, false);

            BuffFusionPanelView view = go.AddComponent<BuffFusionPanelView>();
            view.SetFontSource(fontSource);
            view.InitializeIfNeeded();
            return view;
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (_closeButton != null)
            {
                _closeButton.onClick.RemoveListener(HandleCloseClicked);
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
            EnsureLayout();

            if (_closeButton != null)
            {
                _closeButton.onClick.AddListener(HandleCloseClicked);
            }
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(gameObject, fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            gameObject.SetActive(visible);
            if (visible)
            {
                transform.SetAsLastSibling();
            }
        }

        public void Hide()
        {
            SetVisible(false);
        }

        public void SetStatusMessage(string message)
        {
            if (_statusText != null && !string.IsNullOrWhiteSpace(message))
            {
                _statusText.text = message;
            }
        }

        /// <summary>
        /// 渲染全部当前可融合的 FusionEx 配方卡片（商店与休整区统一入口）。
        /// </summary>
        public void RenderRecipes(
            IReadOnlyList<ShopBuffFusionRecipeEvaluation> evaluations,
            bool isFreeMode,
            int currentCurrency,
            int currentFusionCost,
            Func<string, BuffDefinition> buffLookup = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null,
            string statusMessage = null)
        {
            InitializeIfNeeded();
            ClearCards();

            _isFreeMode = isFreeMode;
            _currentCurrency = Mathf.Max(0, currentCurrency);
            _currentFusionCost = isFreeMode ? 0 : Mathf.Max(0, currentFusionCost);

            if (_titleText != null)
            {
                _titleText.text = isFreeMode
                    ? "<b>BUFF FUSION // 休整区免费融合</b>"
                    : "<b>BUFF FUSION // 商店 EX Buff 融合</b>";
            }

            if (_metaText != null)
            {
                _metaText.text = isFreeMode
                    ? $"<color=#34D399>费用：免费</color>   |   当前星尘：{_currentCurrency}   |   不增加商店融合次数"
                    : $"当前星尘：<color=#FBBF24>{_currentCurrency}</color>   |   本次融合费用：<color=#FBBF24>{_currentFusionCost} 星尘</color>";
            }

            int count = evaluations != null ? evaluations.Count : 0;
            if (_emptyStateText != null)
            {
                _emptyStateText.gameObject.SetActive(count == 0);
                if (count == 0)
                {
                    _emptyStateText.text = isFreeMode
                        ? "<b>当前暂无可融合的 FusionEx 配方 (0)</b>\n\n收集同系列 2 张前置 2★ Buff 后，即可解锁共 16 张强力 FusionEx 融合配方。\n在休整区触发免费融合时，将免扣星尘并无损继承 2 点系列共鸣。"
                        : "<b>当前暂无可融合的 FusionEx 配方 (0)</b>\n\n收集同系列 2 张前置 2★ Buff 后，即可解锁共 16 张强力 FusionEx 融合配方。\n融合将消耗两张前置 2★ 并无损继承 2 点系列共鸣，点击右上「返回 >」可随时关闭。";
                }
            }

            if (_closeButton != null)
            {
                _closeButton.gameObject.SetActive(true);
                _closeButton.interactable = true;
            }

            for (int i = 0; i < count; i++)
            {
                ShopBuffFusionRecipeEvaluation eval = evaluations[i];
                if (eval == null || eval.Recipe == null)
                {
                    continue;
                }

                SpawnRecipeCard(eval, isFreeMode, buffLookup, seriesOwnedCountProvider);
            }

            if (_cardsContentRoot != null && gameObject.activeInHierarchy)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(_cardsContentRoot);
            }

            if (_cardsScrollRect != null)
            {
                _cardsScrollRect.verticalNormalizedPosition = 1f;
            }

            if (_statusText != null)
            {
                if (!string.IsNullOrWhiteSpace(statusMessage))
                {
                    _statusText.text = statusMessage;
                }
                else if (count == 0)
                {
                    _statusText.text = "> 当前无可融合配方，可点击右上关闭按钮返回";
                }
                else
                {
                    _statusText.text = isFreeMode
                        ? $"> 共检测到 {count} 项可免费融合配方，选择 1 项执行融合（免扣星尘，保留 2 点系列共鸣）"
                        : $"> 共检测到 {count} 项可融合配方，融合将消耗两张前置 2★ 并无损继承 2 点系列共鸣";
                }
            }
        }

        public bool TryGetRecipeButton(int index, out Button button)
        {
            if (index >= 0 && index < _cards.Count)
            {
                button = _cards[index].FuseButton;
                return button != null;
            }

            button = null;
            return false;
        }

        public bool TryGetRecipeCardInfo(
            int index,
            out string recipeBuffId,
            out string titleText,
            out string badgeText,
            out string prerequisitesText,
            out string costText,
            out string reasonText,
            out ScrollRect descriptionScrollRect,
            out Image seriesIcon)
        {
            if (index >= 0 && index < _cards.Count)
            {
                RenderedRecipeCard card = _cards[index];
                recipeBuffId = card.RecipeBuffId;
                titleText = card.TitleText != null ? card.TitleText.text : string.Empty;
                badgeText = card.BadgeText != null ? card.BadgeText.text : string.Empty;
                prerequisitesText = card.PrerequisitesText != null ? card.PrerequisitesText.text : string.Empty;
                costText = card.CostText != null ? card.CostText.text : string.Empty;
                reasonText = card.ReasonText != null ? card.ReasonText.text : string.Empty;
                descriptionScrollRect = card.DescriptionScrollRect;
                seriesIcon = card.SeriesIcon;
                return true;
            }

            recipeBuffId = string.Empty;
            titleText = string.Empty;
            badgeText = string.Empty;
            prerequisitesText = string.Empty;
            costText = string.Empty;
            reasonText = string.Empty;
            descriptionScrollRect = null;
            seriesIcon = null;
            return false;
        }

        private void EnsureLayout()
        {
            RectTransform rootRect = GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = gameObject.AddComponent<RectTransform>();
            }

            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            rootRect.localScale = Vector3.one;

            // 全屏半透明深海蓝黑遮罩（阻挡底层误点）
            Image backdrop = GetComponent<Image>();
            if (backdrop == null)
            {
                backdrop = gameObject.AddComponent<Image>();
            }

            backdrop.color = new Color(0.016f, 0.031f, 0.067f, 0.84f);
            backdrop.raycastTarget = true;

            // 主弹窗卡片容器（1460 x 880）
            Image modalBg = TacticalUiTheme.CreatePanel(
                "FusionModalPanel",
                transform,
                TacticalUiTheme.PanelBg,
                TacticalUiTheme.AmberBright,
                2.2f,
                raycastTarget: true);
            _modalPanel = modalBg.rectTransform;
            _modalPanel.anchorMin = new Vector2(0.5f, 0.5f);
            _modalPanel.anchorMax = new Vector2(0.5f, 0.5f);
            _modalPanel.pivot = new Vector2(0.5f, 0.5f);
            _modalPanel.anchoredPosition = Vector2.zero;
            _modalPanel.sizeDelta = new Vector2(1460f, 880f);

            // 顶部装饰色带
            var topStrip = new GameObject("TopAccentStrip", typeof(RectTransform), typeof(Image));
            topStrip.transform.SetParent(_modalPanel, false);
            RectTransform tsRect = topStrip.GetComponent<RectTransform>();
            tsRect.anchorMin = new Vector2(0f, 1f);
            tsRect.anchorMax = new Vector2(1f, 1f);
            tsRect.pivot = new Vector2(0.5f, 1f);
            tsRect.anchoredPosition = Vector2.zero;
            tsRect.sizeDelta = new Vector2(0f, 6f);
            Image tsImg = topStrip.GetComponent<Image>();
            tsImg.color = TacticalUiTheme.AmberBright;
            tsImg.raycastTarget = false;

            // 标题
            _titleText = TacticalUiTheme.CreateText(
                "FusionTitleText",
                _modalPanel,
                fontSourceText,
                28f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform titleRect = _titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(0.65f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.anchoredPosition = new Vector2(36f, -22f);
            titleRect.sizeDelta = new Vector2(0f, 40f);
            _titleText.text = "<b>BUFF FUSION // EX Buff 融合</b>";

            // 副标题 / 货币与费用信息
            _metaText = TacticalUiTheme.CreateText(
                "FusionMetaText",
                _modalPanel,
                fontSourceText,
                19f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform metaRect = _metaText.rectTransform;
            metaRect.anchorMin = new Vector2(0f, 1f);
            metaRect.anchorMax = new Vector2(0.78f, 1f);
            metaRect.pivot = new Vector2(0f, 1f);
            metaRect.anchoredPosition = new Vector2(36f, -66f);
            metaRect.sizeDelta = new Vector2(0f, 28f);

            // 右上关闭按钮
            _closeButton = TacticalUiTheme.CreateStyledButton(
                "Btn_CloseFusionPanel",
                _modalPanel,
                fontSourceText,
                "返回 >",
                19f,
                TacticalUiTheme.SecondaryButtonBg,
                TacticalUiTheme.CyanSoft,
                new Vector2(146f, 48f),
                out _,
                1.5f);
            RectTransform closeRect = _closeButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-32f, -28f);

            // 分割线
            var headerDivider = new GameObject("HeaderDivider", typeof(RectTransform), typeof(Image));
            headerDivider.transform.SetParent(_modalPanel, false);
            RectTransform hdRect = headerDivider.GetComponent<RectTransform>();
            hdRect.anchorMin = new Vector2(0f, 1f);
            hdRect.anchorMax = new Vector2(1f, 1f);
            hdRect.pivot = new Vector2(0.5f, 1f);
            hdRect.offsetMin = new Vector2(32f, -108f);
            hdRect.offsetMax = new Vector2(-32f, -106f);
            Image hdImg = headerDivider.GetComponent<Image>();
            hdImg.color = TacticalUiTheme.CyanSoft;
            hdImg.raycastTarget = false;

            // 中部配方列表滚动区（2 列 GridLayoutGroup，自适应多配方）
            var scrollGo = new GameObject(
                "FusionRecipeListScroll",
                typeof(RectTransform),
                typeof(Image),
                typeof(ScrollRect));
            scrollGo.transform.SetParent(_modalPanel, false);
            RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
            scrollRectTransform.anchorMin = new Vector2(0f, 0f);
            scrollRectTransform.anchorMax = new Vector2(1f, 1f);
            scrollRectTransform.offsetMin = new Vector2(32f, 76f);
            scrollRectTransform.offsetMax = new Vector2(-32f, -122f);
            Image scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = TacticalUiTheme.InsetBg;
            scrollBg.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform vpRect = viewportGo.GetComponent<RectTransform>();
            vpRect.anchorMin = Vector2.zero;
            vpRect.anchorMax = Vector2.one;
            vpRect.offsetMin = new Vector2(14f, 14f);
            vpRect.offsetMax = new Vector2(-14f, -14f);

            var contentGo = new GameObject(
                "Content",
                typeof(RectTransform),
                typeof(GridLayoutGroup),
                typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _cardsContentRoot = contentGo.GetComponent<RectTransform>();
            _cardsContentRoot.anchorMin = new Vector2(0f, 1f);
            _cardsContentRoot.anchorMax = new Vector2(1f, 1f);
            _cardsContentRoot.pivot = new Vector2(0.5f, 1f);
            _cardsContentRoot.anchoredPosition = Vector2.zero;
            _cardsContentRoot.sizeDelta = new Vector2(0f, 0f);

            GridLayoutGroup grid = contentGo.GetComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            grid.cellSize = new Vector2(666f, 308f);
            grid.spacing = new Vector2(24f, 22f);
            grid.padding = new RectOffset(6, 6, 6, 12);
            grid.childAlignment = TextAnchor.UpperLeft;

            ContentSizeFitter contentFitter = contentGo.GetComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _cardsScrollRect = scrollGo.GetComponent<ScrollRect>();
            _cardsScrollRect.viewport = vpRect;
            _cardsScrollRect.content = _cardsContentRoot;
            _cardsScrollRect.horizontal = false;
            _cardsScrollRect.vertical = true;
            _cardsScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _cardsScrollRect.scrollSensitivity = 36f;

            // 空状态提示文本
            _emptyStateText = TacticalUiTheme.CreateText(
                "EmptyStateText",
                scrollGo.transform,
                fontSourceText,
                21f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            RectTransform emptyRect = _emptyStateText.rectTransform;
            emptyRect.anchorMin = Vector2.zero;
            emptyRect.anchorMax = Vector2.one;
            emptyRect.offsetMin = new Vector2(60f, 40f);
            emptyRect.offsetMax = new Vector2(-60f, -40f);
            _emptyStateText.gameObject.SetActive(false);

            // 底部状态提示条
            _statusText = TacticalUiTheme.CreateText(
                "FusionStatusText",
                _modalPanel,
                fontSourceText,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform stRect = _statusText.rectTransform;
            stRect.anchorMin = new Vector2(0f, 0f);
            stRect.anchorMax = new Vector2(1f, 0f);
            stRect.pivot = new Vector2(0.5f, 0f);
            stRect.offsetMin = new Vector2(36f, 20f);
            stRect.offsetMax = new Vector2(-36f, 56f);
        }

        private void SpawnRecipeCard(
            ShopBuffFusionRecipeEvaluation eval,
            bool isFreeMode,
            Func<string, BuffDefinition> buffLookup,
            Func<BuffSeries, int> seriesOwnedCountProvider)
        {
            BuffDefinition recipe = eval.Recipe;
            Color accent = TacticalUiTheme.GetBuffAccentColor(recipe);

            Image cardBg = TacticalUiTheme.CreatePanel(
                $"FusionRecipeCard_{recipe.BuffId}",
                _cardsContentRoot,
                TacticalUiTheme.CardBg,
                accent,
                2f,
                raycastTarget: true);
            RectTransform cardRect = cardBg.rectTransform;
            cardRect.sizeDelta = new Vector2(666f, 308f);

            // T79：系列图标改为卡片底层背景水印（位于底板之上、全部文字/滚动区/按钮之下，RectMask2D 防越界，不拦截射线）
            var watermarkMaskGo = new GameObject("SeriesWatermarkMask", typeof(RectTransform), typeof(RectMask2D));
            watermarkMaskGo.transform.SetParent(cardRect, false);
            watermarkMaskGo.transform.SetSiblingIndex(0);
            RectTransform wmMaskRect = watermarkMaskGo.GetComponent<RectTransform>();
            wmMaskRect.anchorMin = Vector2.zero;
            wmMaskRect.anchorMax = Vector2.one;
            wmMaskRect.pivot = new Vector2(0.5f, 0.5f);
            wmMaskRect.offsetMin = new Vector2(2f, 2f);
            wmMaskRect.offsetMax = new Vector2(-2f, -2f);

            var iconGo = new GameObject("SeriesWatermarkIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(watermarkMaskGo.transform, false);
            RectTransform iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.44f);
            iconRect.anchorMax = new Vector2(0.5f, 0.44f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = new Vector2(210f, 210f);
            Image iconImg = iconGo.GetComponent<Image>();
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            BuffSeries primarySeries = TacticalUiTheme.ResolvePrimaryBuffSeries(recipe);
            Sprite seriesSprite = TacticalUiTheme.LoadBuffSeriesIconSprite(primarySeries);
            if (seriesSprite != null)
            {
                iconImg.sprite = seriesSprite;
                iconImg.color = new Color(1f, 1f, 1f, 0.15f);
                watermarkMaskGo.SetActive(true);
                iconGo.SetActive(true);
            }
            else
            {
                iconImg.sprite = null;
                iconGo.SetActive(false);
                watermarkMaskGo.SetActive(false);
            }

            // 顶部色带
            var topStrip = new GameObject("TopStrip", typeof(RectTransform), typeof(Image));
            topStrip.transform.SetParent(cardRect, false);
            RectTransform tsRect = topStrip.GetComponent<RectTransform>();
            tsRect.anchorMin = new Vector2(0f, 1f);
            tsRect.anchorMax = new Vector2(1f, 1f);
            tsRect.pivot = new Vector2(0.5f, 1f);
            tsRect.anchoredPosition = Vector2.zero;
            tsRect.sizeDelta = new Vector2(0f, 5f);
            Image tsImg = topStrip.GetComponent<Image>();
            tsImg.color = accent;
            tsImg.raycastTarget = false;

            // 名称（T79 移除左侧图标框后左对齐边距与前置行一致，避免与右上费用标签拥挤）
            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "RecipeTitle",
                cardRect,
                fontSourceText,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.offsetMin = new Vector2(18f, -46f);
            titleRect.offsetMax = new Vector2(-132f, -16f);
            titleTmp.enableAutoSizing = true;
            titleTmp.fontSizeMin = 16f;
            titleTmp.fontSizeMax = 22f;
            titleTmp.overflowMode = TextOverflowModes.Ellipsis;
            titleTmp.text = $"<b>{recipe.DisplayName}</b>";

            // 系列与阶位纯文本标签（复用 TacticalUiTheme）
            TextMeshProUGUI badgeTmp = TacticalUiTheme.CreateText(
                "RecipeBadge",
                cardRect,
                fontSourceText,
                16f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform badgeRect = badgeTmp.rectTransform;
            badgeRect.anchorMin = new Vector2(0f, 1f);
            badgeRect.anchorMax = new Vector2(1f, 1f);
            badgeRect.pivot = new Vector2(0f, 1f);
            badgeRect.offsetMin = new Vector2(18f, -74f);
            badgeRect.offsetMax = new Vector2(-132f, -48f);
            badgeTmp.overflowMode = TextOverflowModes.Ellipsis;
            badgeTmp.text = TacticalUiTheme.FormatBuffBadgeRichText(recipe, seriesOwnedCountProvider);

            // 右上费用标签（商店显示 XX 星尘，休整区显示 免费）
            TextMeshProUGUI costTmp = TacticalUiTheme.CreateText(
                "RecipeCost",
                cardRect,
                fontSourceText,
                20f,
                isFreeMode ? FreeCostColor : (eval.CanFuse ? AffordableCostColor : UnaffordableCostColor),
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform costRect = costTmp.rectTransform;
            costRect.anchorMin = new Vector2(1f, 1f);
            costRect.anchorMax = new Vector2(1f, 1f);
            costRect.pivot = new Vector2(1f, 1f);
            costRect.anchoredPosition = new Vector2(-18f, -20f);
            costRect.sizeDelta = new Vector2(118f, 32f);
            costTmp.text = isFreeMode ? "<b>免费</b>" : $"<b>{eval.Cost} 星尘</b>";

            // 两张前置 2★ 名称行
            string prereqDisplay = FormatPrerequisitesLine(recipe, buffLookup);
            TextMeshProUGUI prereqTmp = TacticalUiTheme.CreateText(
                "PrerequisitesText",
                cardRect,
                fontSourceText,
                15.5f,
                TacticalUiTheme.CyanGlow,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform prereqRect = prereqTmp.rectTransform;
            prereqRect.anchorMin = new Vector2(0f, 1f);
            prereqRect.anchorMax = new Vector2(1f, 1f);
            prereqRect.pivot = new Vector2(0f, 1f);
            prereqRect.offsetMin = new Vector2(18f, -108f);
            prereqRect.offsetMax = new Vector2(-18f, -82f);
            prereqTmp.enableAutoSizing = true;
            prereqTmp.fontSizeMin = 13f;
            prereqTmp.fontSizeMax = 15.5f;
            prereqTmp.overflowMode = TextOverflowModes.Ellipsis;
            prereqTmp.text = prereqDisplay;

            // 描述文本纵向 ScrollRect（复用 T76 纵向滚动防截断结构）
            ScrollRect descScroll = CreateDescriptionScrollArea(
                cardRect,
                recipe.Description,
                out TextMeshProUGUI descTmp);

            // 底部按钮与不可融合原因提示
            bool canFuse = eval.CanFuse;
            Color btnBg = canFuse
                ? (isFreeMode ? TacticalUiTheme.EmeraldFill : TacticalUiTheme.PrimaryActionBg)
                : TacticalUiTheme.LockedBg;
            Color btnBorder = canFuse
                ? (isFreeMode ? TacticalUiTheme.EmeraldGlow : TacticalUiTheme.AmberBright)
                : TacticalUiTheme.SlateBorder;
            string btnText = isFreeMode
                ? "> 免费融合"
                : (canFuse ? $"> 融合（{eval.Cost} 星尘）" : "[星尘不足]");

            Button fuseBtn = TacticalUiTheme.CreateStyledButton(
                $"Btn_Fuse_{recipe.BuffId}",
                cardRect,
                fontSourceText,
                btnText,
                18f,
                btnBg,
                btnBorder,
                new Vector2(214f, 44f),
                out TextMeshProUGUI fuseBtnLabel,
                1.6f);
            RectTransform fbRect = fuseBtn.GetComponent<RectTransform>();
            fbRect.anchorMin = new Vector2(1f, 0f);
            fbRect.anchorMax = new Vector2(1f, 0f);
            fbRect.pivot = new Vector2(1f, 0f);
            fbRect.anchoredPosition = new Vector2(-18f, 14f);
            fuseBtn.interactable = canFuse;

            TextMeshProUGUI reasonTmp = TacticalUiTheme.CreateText(
                "ReasonText",
                cardRect,
                fontSourceText,
                14.5f,
                canFuse ? TacticalUiTheme.TextMuted : UnaffordableCostColor,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: true);
            RectTransform reasonRect = reasonTmp.rectTransform;
            reasonRect.anchorMin = new Vector2(0f, 0f);
            reasonRect.anchorMax = new Vector2(1f, 0f);
            reasonRect.pivot = new Vector2(0f, 0f);
            reasonRect.offsetMin = new Vector2(18f, 14f);
            reasonRect.offsetMax = new Vector2(-244f, 58f);
            reasonTmp.overflowMode = TextOverflowModes.Ellipsis;
            reasonTmp.text = canFuse
                ? (isFreeMode ? "不消耗星尘，保留 2 点系列共鸣" : "消耗前置 2★，保留 2 点系列共鸣")
                : eval.Reason;

            string capturedBuffId = recipe.BuffId;
            fuseBtn.onClick.AddListener(() => FuseRequested?.Invoke(capturedBuffId));

            _cards.Add(new RenderedRecipeCard
            {
                Root = cardBg.gameObject,
                RecipeBuffId = recipe.BuffId,
                SeriesIcon = iconImg,
                TitleText = titleTmp,
                BadgeText = badgeTmp,
                PrerequisitesText = prereqTmp,
                DescriptionText = descTmp,
                DescriptionScrollRect = descScroll,
                CostText = costTmp,
                FuseButton = fuseBtn,
                FuseButtonLabel = fuseBtnLabel,
                ReasonText = reasonTmp
            });
        }

        private ScrollRect CreateDescriptionScrollArea(
            Transform parent,
            string rawDescription,
            out TextMeshProUGUI descText)
        {
            var scrollGo = new GameObject(
                "DescriptionScrollView",
                typeof(RectTransform),
                typeof(Image),
                typeof(ScrollRect));
            scrollGo.transform.SetParent(parent, false);
            RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
            scrollRectTransform.anchorMin = new Vector2(0f, 0f);
            scrollRectTransform.anchorMax = new Vector2(1f, 1f);
            scrollRectTransform.offsetMin = new Vector2(18f, 68f);
            scrollRectTransform.offsetMax = new Vector2(-18f, -116f);

            Image scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = new Color(0.024f, 0.047f, 0.094f, 0.58f);
            scrollBg.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform vpRect = viewportGo.GetComponent<RectTransform>();
            vpRect.anchorMin = Vector2.zero;
            vpRect.anchorMax = Vector2.one;
            vpRect.pivot = new Vector2(0.5f, 1f);
            vpRect.offsetMin = new Vector2(10f, 6f);
            vpRect.offsetMax = new Vector2(-10f, -6f);

            descText = TacticalUiTheme.CreateText(
                "DescriptionText",
                viewportGo.transform,
                fontSourceText,
                15.5f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            RectTransform dRect = descText.rectTransform;
            dRect.anchorMin = new Vector2(0f, 1f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.pivot = new Vector2(0.5f, 1f);
            dRect.anchoredPosition = Vector2.zero;
            dRect.offsetMin = new Vector2(0f, dRect.offsetMin.y);
            dRect.offsetMax = Vector2.zero;
            descText.overflowMode = TextOverflowModes.Overflow;
            descText.lineSpacing = 2f;

            KeywordParseResult parsed = _keywordParser.Parse(rawDescription ?? string.Empty, 0);
            descText.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: false);

            ContentSizeFitter fitter = descText.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.viewport = vpRect;
            scrollRect.content = dRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.135f;
            scrollRect.scrollSensitivity = 32f;
            scrollRect.verticalNormalizedPosition = 1f;

            return scrollRect;
        }

        private static string FormatPrerequisitesLine(
            BuffDefinition recipe,
            Func<string, BuffDefinition> buffLookup)
        {
            if (recipe == null || recipe.SourceBuffIds == null || recipe.SourceBuffIds.Count == 0)
            {
                return "前置消耗：无";
            }

            var names = new string[recipe.SourceBuffIds.Count];
            for (int i = 0; i < recipe.SourceBuffIds.Count; i++)
            {
                string srcId = recipe.SourceBuffIds[i];
                BuffDefinition srcDef = buffLookup != null ? buffLookup(srcId) : null;
                string label = srcDef != null && !string.IsNullOrWhiteSpace(srcDef.DisplayName)
                    ? srcDef.DisplayName
                    : srcId;
                names[i] = $"【{label}】";
            }

            return $"前置 2★：{string.Join(" + ", names)}";
        }

        private void ClearCards()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_cards[i].Root);
            }

            _cards.Clear();
        }

        private void HandleCloseClicked()
        {
            Hide();
            CloseRequested?.Invoke();
        }
    }
}
