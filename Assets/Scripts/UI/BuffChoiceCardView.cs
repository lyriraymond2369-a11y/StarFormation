using System;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 战后 3 选 1 永久 Buff 卡片视图（choosebuffpage 单张卡片元数据绑定，支持 【效果名-数值】 高亮与悬停解释事件）。
    /// </summary>
    public sealed class BuffChoiceCardView : MonoBehaviour
    {
        private sealed class BuffDescriptionLinkRelay : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler
        {
            private TMP_Text _targetText;
            private Func<KeywordCatalog> _catalogProvider;
            private Action<string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _activeTokenText;

            public void Bind(
                TMP_Text targetText,
                Func<KeywordCatalog> catalogProvider,
                Action<string, Vector2> onLinkHovered,
                Action onLinkExited)
            {
                _targetText = targetText;
                _catalogProvider = catalogProvider;
                _onLinkHovered = onLinkHovered;
                _onLinkExited = onLinkExited;
            }

            public void ResetState()
            {
                if (_activeTokenText != null)
                {
                    _activeTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }

            public void ResetStateSilent()
            {
                _activeTokenText = null;
            }

            private void OnDisable()
            {
                ResetState();
            }

            private void Update()
            {
                if (_activeTokenText != null && (_targetText == null || !_targetText.gameObject.activeInHierarchy))
                {
                    ResetState();
                }
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                EvaluatePointer(eventData);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                EvaluatePointer(eventData);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                ResetState();
            }

            private void EvaluatePointer(PointerEventData eventData)
            {
                if (_targetText == null || eventData == null || !_targetText.gameObject.activeInHierarchy)
                {
                    ResetState();
                    return;
                }

                string rawText = _targetText.text;
                if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                {
                    ResetState();
                    return;
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    _targetText.ForceMeshUpdate();
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    ResetState();
                    return;
                }

                Canvas canvas = _targetText.canvas;
                Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
                Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? (eventData.enterEventCamera != null
                        ? eventData.enterEventCamera
                        : (eventData.pressEventCamera != null ? eventData.pressEventCamera : rootCanvas.worldCamera))
                    : null;

                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_targetText, eventData.position, cam);
                if (linkIndex >= 0 && linkIndex < _targetText.textInfo.linkCount)
                {
                    TMP_LinkInfo linkInfo = _targetText.textInfo.linkInfo[linkIndex];
                    KeywordCatalog catalog = _catalogProvider != null ? _catalogProvider() : KeywordCatalog.Default;
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), catalog, out string tokenText))
                    {
                        if (!StringComparer.Ordinal.Equals(_activeTokenText, tokenText))
                        {
                            _activeTokenText = tokenText;
                            _onLinkHovered?.Invoke(tokenText, eventData.position);
                        }

                        return;
                    }
                }

                ResetState();
            }
        }

        [Header("Card UI References")]
        [SerializeField] private Button selectButton;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text categoryBadgeText;
        [SerializeField] private TMP_Text rarityBadgeText;
        [SerializeField] private TMP_Text scopeText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text stackText;
        [SerializeField] private Image cardBackgroundImage;
        [SerializeField] private Outline cardOutline;
        [SerializeField] private TMP_Text selectStateText;
        [SerializeField] private Image seriesIconImage;

        private const float SeriesWatermarkAlpha = 0.15f;
        private static readonly Vector2 SeriesWatermarkSize = new Vector2(210f, 210f);
        private static readonly Vector2 SeriesWatermarkAnchor = new Vector2(0.5f, 0.36f);

        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private BuffDescriptionLinkRelay _descriptionLinkRelay;
        private KeywordCatalog _boundKeywordCatalog;
        private ScrollRect _descriptionScrollRect;
        private GameObject _descriptionScrollRoot;
        private GameObject _runtimeSeriesWatermarkMask;
        private Image _runtimeSeriesIconImage;
        private BuffDefinition _boundBuff;
        private string _boundBuffId;
        private RarityTier _boundRarity = RarityTier.OneStar;

        public string BoundBuffId => _boundBuffId;
        public RarityTier BoundRarity => _boundRarity;
        public Image SeriesIconImage => seriesIconImage != null ? seriesIconImage : _runtimeSeriesIconImage;
        public string DisplayedCategoryBadge => categoryBadgeText != null ? categoryBadgeText.text : string.Empty;
        public string DisplayedRarityBadge => rarityBadgeText != null
            ? rarityBadgeText.text
            : (_boundBuff != null ? TacticalUiTheme.FormatBuffTierLabel(_boundBuff) : RarityTierUtility.FormatLabel(_boundRarity));
        public string DisplayedDescription => descriptionText != null ? descriptionText.text : string.Empty;
        public ScrollRect DescriptionScrollRect => _descriptionScrollRect;
        internal TMP_Text DescriptionText => descriptionText;
        internal KeywordCatalog ActiveKeywordCatalog => _boundKeywordCatalog ?? _defaultKeywordParser.Catalog ?? KeywordCatalog.Default;

        /// <summary>T76 集中转发：将 <see cref="BuffSeries"/> 映射为中文显示名（UI 层封装）。</summary>
        public static string FormatSeriesDisplayName(BuffSeries series)
        {
            return TacticalUiTheme.GetBuffSeriesDisplayName(series);
        }

        /// <summary>T76/T77 集中转发：格式化选 Buff 卡片顶部系列/星级富文本（支持可选 X/20 进度与共鸣标签）。</summary>
        public static string FormatBuffBadgeRichText(BuffDefinition buff, Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            return TacticalUiTheme.FormatBuffBadgeRichText(buff, seriesOwnedCountProvider);
        }

        /// <summary>T76/T77 集中转发：格式化选 Buff 卡片顶部系列/星级纯文本（支持可选 X/20 进度与共鸣标签）。</summary>
        public static string FormatBuffBadgePlainText(BuffDefinition buff, Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            return TacticalUiTheme.FormatBuffBadgePlainText(buff, seriesOwnedCountProvider);
        }

        internal void ResetKeywordHoverStateSilent()
        {
            _descriptionLinkRelay?.ResetStateSilent();
        }

        public event Action<string> Selected;
        public event Action<string, Vector2> KeywordTokenHovered;
        public event Action KeywordTokenHoverExited;

        private void Awake()
        {
            if (selectButton != null)
            {
                selectButton.onClick.AddListener(HandleClicked);
            }

            EnsureDescriptionScrollWrapper();
            EnsureDescriptionLinkRelay();
        }

        private void OnEnable()
        {
            RefreshDescriptionScrollLayout();
        }

        private void OnDisable()
        {
            _descriptionLinkRelay?.ResetState();
        }

        private void OnDestroy()
        {
            if (selectButton != null)
            {
                selectButton.onClick.RemoveListener(HandleClicked);
            }
        }

        /// <summary>
        /// 绑定 Buff 定义元数据与当前已叠加层数，并高亮描述中的 【效果名-数值】 令牌。
        /// 支持可选 <paramref name="seriesOwnedCountProvider"/> 在系列名旁展示 <c>(X/20)</c> 进度及系列图标。
        /// </summary>
        public void Bind(
            BuffDefinition buff,
            int currentStacks,
            KeywordTextParser keywordParser = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            EnsureDescriptionScrollWrapper();
            EnsureDescriptionLinkRelay();
            _descriptionLinkRelay?.ResetState();

            if (buff == null)
            {
                _boundBuff = null;
                _boundBuffId = null;
                _boundRarity = RarityTier.OneStar;
                UpdateSeriesIconVisual(BuffSeries.None);
                gameObject.SetActive(false);
                return;
            }

            _boundBuff = buff;
            _boundBuffId = buff.Id;
            _boundRarity = buff.Rarity;
            gameObject.SetActive(true);

            if (nameText != null)
            {
                nameText.text = buff.DisplayName;
            }

            string seriesOrCategoryName = TacticalUiTheme.FormatBuffSeriesOrCategoryLabel(buff, seriesOwnedCountProvider);
            string tierRichLabel = TacticalUiTheme.FormatBuffTierRichText(buff);
            bool hasSeriesTag = buff.IsResonanceBuff
                || (buff.IsSeriesBuff && buff.SeriesPoints != null && buff.SeriesPoints.Count > 0);

            BuffSeries primarySeries = TacticalUiTheme.ResolvePrimaryBuffSeries(buff);
            if (rarityBadgeText != null)
            {
                rarityBadgeText.richText = true;
                rarityBadgeText.text = tierRichLabel;

                if (categoryBadgeText != null)
                {
                    categoryBadgeText.richText = true;
                    string seriesHex = TacticalUiTheme.GetBuffSeriesLabelColorHex(primarySeries);
                    categoryBadgeText.text = hasSeriesTag
                        ? $"<color={seriesHex}>{seriesOrCategoryName}</color>"
                        : seriesOrCategoryName;
                }
            }
            else if (categoryBadgeText != null)
            {
                categoryBadgeText.richText = true;
                categoryBadgeText.text = TacticalUiTheme.FormatBuffBadgeRichText(buff, seriesOwnedCountProvider);
            }

            UpdateSeriesIconVisual(primarySeries);

            if (scopeText != null)
            {
                scopeText.text = $"生效范围：{buff.ScopeText}";
            }

            if (descriptionText != null)
            {
                KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
                _boundKeywordCatalog = parser.Catalog ?? KeywordCatalog.Default;
                descriptionText.richText = true;
                descriptionText.raycastTarget = true;
                descriptionText.textWrappingMode = TextWrappingModes.Normal;
                descriptionText.overflowMode = TextOverflowModes.Overflow;
                KeywordParseResult parsed = parser.Parse(buff.Description, 0);
                descriptionText.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
                RefreshDescriptionScrollLayout();
            }
            else
            {
                _boundKeywordCatalog = keywordParser?.Catalog ?? _defaultKeywordParser.Catalog ?? KeywordCatalog.Default;
            }

            if (stackText != null)
            {
                stackText.text = buff.MaxStacks > 0
                    ? $"层数：{currentStacks} / {buff.MaxStacks}"
                    : $"层数：{currentStacks} / 不限";
            }

            ApplyTacticalVisualStyle(selected: false);
        }

        /// <summary>
        /// 应用 Tactical Grid 稀有度描边与 SELECT / SELECTED 视觉态（不破坏场景已有组件）。
        /// </summary>
        public void SetSelectedVisual(bool selected)
        {
            ApplyTacticalVisualStyle(selected);
        }

        private void UpdateSeriesIconVisual(BuffSeries series)
        {
            Sprite iconSprite = TacticalUiTheme.LoadBuffSeriesIconSprite(series);
            Image targetIcon = seriesIconImage != null ? seriesIconImage : EnsureRuntimeSeriesIconImage();
            if (targetIcon == null)
            {
                return;
            }

            if (iconSprite != null)
            {
                targetIcon.sprite = iconSprite;
                targetIcon.preserveAspect = true;
                targetIcon.color = new Color(1f, 1f, 1f, SeriesWatermarkAlpha);
                targetIcon.raycastTarget = false;
                if (_runtimeSeriesWatermarkMask != null && ReferenceEquals(targetIcon, _runtimeSeriesIconImage))
                {
                    PositionWatermarkContainer(_runtimeSeriesWatermarkMask.transform);
                    _runtimeSeriesWatermarkMask.SetActive(true);
                }

                targetIcon.gameObject.SetActive(true);
            }
            else
            {
                targetIcon.sprite = null;
                targetIcon.gameObject.SetActive(false);
                if (_runtimeSeriesWatermarkMask != null && ReferenceEquals(targetIcon, _runtimeSeriesIconImage))
                {
                    _runtimeSeriesWatermarkMask.SetActive(false);
                }
            }
        }

        private Image EnsureRuntimeSeriesIconImage()
        {
            if (_runtimeSeriesIconImage != null)
            {
                return _runtimeSeriesIconImage;
            }

            var maskGo = new GameObject(
                "SeriesWatermarkMask_Runtime",
                typeof(RectTransform),
                typeof(RectMask2D),
                typeof(LayoutElement));
            maskGo.transform.SetParent(transform, false);
            PositionWatermarkContainer(maskGo.transform);

            RectTransform maskRect = maskGo.GetComponent<RectTransform>();
            maskRect.anchorMin = Vector2.zero;
            maskRect.anchorMax = Vector2.one;
            maskRect.pivot = new Vector2(0.5f, 0.5f);
            maskRect.offsetMin = new Vector2(2f, 2f);
            maskRect.offsetMax = new Vector2(-2f, -2f);
            maskRect.localScale = Vector3.one;

            LayoutElement maskLayout = maskGo.GetComponent<LayoutElement>();
            maskLayout.ignoreLayout = true;

            var iconGo = new GameObject("SeriesWatermark_Runtime", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(maskGo.transform, false);
            RectTransform iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = SeriesWatermarkAnchor;
            iconRect.anchorMax = SeriesWatermarkAnchor;
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = SeriesWatermarkSize;
            iconRect.localScale = Vector3.one;

            Image img = iconGo.GetComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            img.color = new Color(1f, 1f, 1f, SeriesWatermarkAlpha);

            iconGo.SetActive(false);
            maskGo.SetActive(false);

            _runtimeSeriesWatermarkMask = maskGo;
            _runtimeSeriesIconImage = img;
            return _runtimeSeriesIconImage;
        }

        private void PositionWatermarkContainer(Transform watermarkContainer)
        {
            if (watermarkContainer == null || watermarkContainer.parent != transform)
            {
                return;
            }

            int targetIndex = 0;
            if (cardBackgroundImage != null
                && cardBackgroundImage.transform != transform
                && cardBackgroundImage.transform.parent == transform)
            {
                targetIndex = cardBackgroundImage.transform.GetSiblingIndex() + 1;
            }

            watermarkContainer.SetSiblingIndex(targetIndex);
        }

        private void ApplyTacticalVisualStyle(bool selected)
        {
            Image bg = cardBackgroundImage != null ? cardBackgroundImage : GetComponent<Image>();
            if (bg != null)
            {
                bg.color = selected ? TacticalUiTheme.CardSelectedBg : TacticalUiTheme.CardBg;
            }

            Outline outline = cardOutline != null ? cardOutline : GetComponent<Outline>();
            if (outline != null)
            {
                outline.effectColor = selected
                    ? TacticalUiTheme.CyanGlow
                    : (_boundBuff != null
                        ? TacticalUiTheme.GetBuffAccentColor(_boundBuff)
                        : TacticalUiTheme.GetRarityAccentColor(_boundRarity));
                outline.effectDistance = selected ? new Vector2(3.5f, -3.5f) : new Vector2(2f, -2f);
            }

            if (selectStateText != null)
            {
                selectStateText.text = selected ? "SELECTED >" : "SELECT >";
                selectStateText.color = selected ? TacticalUiTheme.CyanGlow : TacticalUiTheme.TextPrimary;
            }
        }

        private void EnsureDescriptionScrollWrapper()
        {
            if (descriptionText == null || _descriptionScrollRect != null)
            {
                return;
            }

            RectTransform targetRect = descriptionText.rectTransform;
            if (targetRect == null)
            {
                return;
            }

            ScrollRect existingScroll = descriptionText.GetComponentInParent<ScrollRect>();
            if (existingScroll != null && existingScroll.content == targetRect)
            {
                ConfigureDescriptionScrollRect(existingScroll);
                if (existingScroll.viewport != null && existingScroll.viewport.GetComponent<RectMask2D>() == null)
                {
                    existingScroll.viewport.gameObject.AddComponent<RectMask2D>();
                }

                ConfigureDescriptionScrollContent(descriptionText);
                _descriptionScrollRect = existingScroll;
                _descriptionScrollRoot = existingScroll.gameObject;
                return;
            }

            Transform originalParent = targetRect.parent;
            if (originalParent == null)
            {
                ConfigureDescriptionScrollContent(descriptionText);
                return;
            }

            int originalSiblingIndex = targetRect.GetSiblingIndex();

            var scrollGo = new GameObject(
                "DescriptionScrollView_Runtime",
                typeof(RectTransform),
                typeof(Image),
                typeof(ScrollRect));
            scrollGo.transform.SetParent(originalParent, false);
            scrollGo.transform.SetSiblingIndex(originalSiblingIndex);

            RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
            scrollRectTransform.anchorMin = targetRect.anchorMin;
            scrollRectTransform.anchorMax = targetRect.anchorMax;
            scrollRectTransform.pivot = targetRect.pivot;
            scrollRectTransform.anchoredPosition = targetRect.anchoredPosition;
            scrollRectTransform.sizeDelta = targetRect.sizeDelta;
            scrollRectTransform.offsetMin = targetRect.offsetMin;
            scrollRectTransform.offsetMax = targetRect.offsetMax;
            scrollRectTransform.localScale = Vector3.one;
            scrollRectTransform.localRotation = Quaternion.identity;

            LayoutElement existingLayout = descriptionText.GetComponent<LayoutElement>();
            if (existingLayout != null)
            {
                LayoutElement copiedLayout = scrollGo.AddComponent<LayoutElement>();
                copiedLayout.minWidth = existingLayout.minWidth;
                copiedLayout.minHeight = existingLayout.minHeight;
                copiedLayout.preferredWidth = existingLayout.preferredWidth;
                copiedLayout.preferredHeight = existingLayout.preferredHeight;
                copiedLayout.flexibleWidth = existingLayout.flexibleWidth;
                copiedLayout.flexibleHeight = existingLayout.flexibleHeight;
                copiedLayout.ignoreLayout = existingLayout.ignoreLayout;
                existingLayout.enabled = false;
            }

            // 透明底图用于接收整块描述区的滚轮与垂直拖拽；ScrollRect 不实现 IPointerClickHandler，
            // 因此单击仍会自然冒泡到卡片根节点 selectButton，不挡住「选择该卡」交互。
            Image hitArea = scrollGo.GetComponent<Image>();
            hitArea.color = new Color(0f, 0f, 0f, 0f);
            hitArea.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform viewportRect = viewportGo.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.pivot = new Vector2(0.5f, 1f);
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewportRect.localScale = Vector3.one;

            descriptionText.transform.SetParent(viewportRect, false);
            ConfigureDescriptionScrollContent(descriptionText);

            ScrollRect scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = targetRect;
            ConfigureDescriptionScrollRect(scrollRect);

            _descriptionScrollRect = scrollRect;
            _descriptionScrollRoot = scrollGo;
        }

        private static void ConfigureDescriptionScrollRect(ScrollRect scrollRect)
        {
            if (scrollRect == null)
            {
                return;
            }

            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.horizontalScrollbar = null;
            scrollRect.verticalScrollbar = null;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.135f;
            scrollRect.scrollSensitivity = Mathf.Max(scrollRect.scrollSensitivity, 32f);
        }

        private static void ConfigureDescriptionScrollContent(TMP_Text targetText)
        {
            if (targetText == null)
            {
                return;
            }

            RectTransform rect = targetText.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.offsetMin = new Vector2(0f, rect.offsetMin.y);
            rect.offsetMax = new Vector2(0f, 0f);
            rect.localScale = Vector3.one;

            targetText.textWrappingMode = TextWrappingModes.Normal;
            targetText.overflowMode = TextOverflowModes.Overflow;
            targetText.richText = true;
            targetText.raycastTarget = true;

            ContentSizeFitter fitter = targetText.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = targetText.gameObject.AddComponent<ContentSizeFitter>();
            }

            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void RefreshDescriptionScrollLayout()
        {
            if (descriptionText == null)
            {
                return;
            }

            if (descriptionText.gameObject.activeInHierarchy)
            {
                descriptionText.ForceMeshUpdate();
                LayoutRebuilder.ForceRebuildLayoutImmediate(descriptionText.rectTransform);
            }

            if (_descriptionScrollRect != null)
            {
                _descriptionScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void EnsureDescriptionLinkRelay()
        {
            if (descriptionText == null)
            {
                return;
            }

            descriptionText.richText = true;
            descriptionText.raycastTarget = true;

            if (_descriptionLinkRelay == null)
            {
                _descriptionLinkRelay = descriptionText.GetComponent<BuffDescriptionLinkRelay>();
                if (_descriptionLinkRelay == null)
                {
                    _descriptionLinkRelay = descriptionText.gameObject.AddComponent<BuffDescriptionLinkRelay>();
                }
            }

            _descriptionLinkRelay.Bind(
                descriptionText,
                () => ActiveKeywordCatalog,
                HandleKeywordLinkHovered,
                HandleKeywordLinkExited);
        }

        private void HandleKeywordLinkHovered(string tokenText, Vector2 screenPosition)
        {
            KeywordTokenHovered?.Invoke(tokenText, screenPosition);
        }

        private void HandleKeywordLinkExited()
        {
            KeywordTokenHoverExited?.Invoke();
        }

        private void HandleClicked()
        {
            if (!string.IsNullOrEmpty(_boundBuffId))
            {
                Selected?.Invoke(_boundBuffId);
            }
        }
    }
}
