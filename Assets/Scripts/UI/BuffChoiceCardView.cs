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

        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private BuffDescriptionLinkRelay _descriptionLinkRelay;
        private KeywordCatalog _boundKeywordCatalog;
        private string _boundBuffId;
        private RarityTier _boundRarity = RarityTier.OneStar;

        public string BoundBuffId => _boundBuffId;
        public RarityTier BoundRarity => _boundRarity;
        public string DisplayedCategoryBadge => categoryBadgeText != null ? categoryBadgeText.text : string.Empty;
        public string DisplayedRarityBadge => rarityBadgeText != null
            ? rarityBadgeText.text
            : RarityTierUtility.FormatLabel(_boundRarity);
        public string DisplayedDescription => descriptionText != null ? descriptionText.text : string.Empty;
        internal TMP_Text DescriptionText => descriptionText;
        internal KeywordCatalog ActiveKeywordCatalog => _boundKeywordCatalog ?? _defaultKeywordParser.Catalog ?? KeywordCatalog.Default;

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

            EnsureDescriptionLinkRelay();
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
        /// </summary>
        public void Bind(BuffDefinition buff, int currentStacks, KeywordTextParser keywordParser = null)
        {
            EnsureDescriptionLinkRelay();
            _descriptionLinkRelay?.ResetState();

            if (buff == null)
            {
                _boundBuffId = null;
                _boundRarity = RarityTier.OneStar;
                gameObject.SetActive(false);
                return;
            }

            _boundBuffId = buff.Id;
            _boundRarity = buff.Rarity;
            gameObject.SetActive(true);

            if (nameText != null)
            {
                nameText.text = buff.DisplayName;
            }

            string categoryName = BuffCatalog.FormatCategoryName(buff.Category);
            string rarityRichLabel = RarityTierUtility.FormatRichTextLabel(buff.Rarity);

            if (rarityBadgeText != null)
            {
                rarityBadgeText.richText = true;
                rarityBadgeText.text = rarityRichLabel;

                if (categoryBadgeText != null)
                {
                    categoryBadgeText.text = categoryName;
                }
            }
            else if (categoryBadgeText != null)
            {
                categoryBadgeText.richText = true;
                categoryBadgeText.text = $"{categoryName} | {rarityRichLabel}";
            }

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
                KeywordParseResult parsed = parser.Parse(buff.Description, 0);
                descriptionText.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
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
                    : TacticalUiTheme.GetRarityAccentColor(_boundRarity);
                outline.effectDistance = selected ? new Vector2(3.5f, -3.5f) : new Vector2(2f, -2f);
            }

            if (selectStateText != null)
            {
                selectStateText.text = selected ? "SELECTED >" : "SELECT >";
                selectStateText.color = selected ? TacticalUiTheme.CyanGlow : TacticalUiTheme.TextPrimary;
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
