using System;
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
        private sealed class BuffDescriptionLinkRelay : MonoBehaviour, IPointerMoveHandler, IPointerExitHandler
        {
            private TMP_Text _targetText;
            private Action<string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _activeTokenText;

            public void Bind(
                TMP_Text targetText,
                Action<string, Vector2> onLinkHovered,
                Action onLinkExited)
            {
                _targetText = targetText;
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

            public void OnPointerMove(PointerEventData eventData)
            {
                if (_targetText == null || eventData == null)
                {
                    return;
                }

                Canvas canvas = _targetText.canvas;
                Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? (eventData.enterEventCamera != null ? eventData.enterEventCamera : canvas.worldCamera)
                    : null;

                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_targetText, eventData.position, cam);
                if (linkIndex >= 0 && linkIndex < _targetText.textInfo.linkCount)
                {
                    TMP_LinkInfo linkInfo = _targetText.textInfo.linkInfo[linkIndex];
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), out string tokenText))
                    {
                        if (!StringComparer.Ordinal.Equals(_activeTokenText, tokenText))
                        {
                            _activeTokenText = tokenText;
                            _onLinkHovered?.Invoke(tokenText, eventData.position);
                        }

                        return;
                    }
                }

                if (_activeTokenText != null)
                {
                    _activeTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                ResetState();
            }
        }

        [Header("Card UI References")]
        [SerializeField] private Button selectButton;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text categoryBadgeText;
        [SerializeField] private TMP_Text scopeText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text stackText;

        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private BuffDescriptionLinkRelay _descriptionLinkRelay;
        private string _boundBuffId;

        public string BoundBuffId => _boundBuffId;
        public string DisplayedDescription => descriptionText != null ? descriptionText.text : string.Empty;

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
                gameObject.SetActive(false);
                return;
            }

            _boundBuffId = buff.Id;
            gameObject.SetActive(true);

            if (nameText != null)
            {
                nameText.text = buff.DisplayName;
            }

            if (categoryBadgeText != null)
            {
                categoryBadgeText.text = BuffCatalog.FormatCategoryName(buff.Category);
            }

            if (scopeText != null)
            {
                scopeText.text = $"生效范围：{buff.ScopeText}";
            }

            if (descriptionText != null)
            {
                KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
                KeywordParseResult parsed = parser.Parse(buff.Description, 0);
                descriptionText.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
            }

            if (stackText != null)
            {
                stackText.text = buff.MaxStacks > 0
                    ? $"层数：{currentStacks} / {buff.MaxStacks}"
                    : $"层数：{currentStacks} / 不限";
            }
        }

        private void EnsureDescriptionLinkRelay()
        {
            if (descriptionText == null || _descriptionLinkRelay != null)
            {
                return;
            }

            descriptionText.raycastTarget = true;
            _descriptionLinkRelay = descriptionText.GetComponent<BuffDescriptionLinkRelay>();
            if (_descriptionLinkRelay == null)
            {
                _descriptionLinkRelay = descriptionText.gameObject.AddComponent<BuffDescriptionLinkRelay>();
            }

            _descriptionLinkRelay.Bind(descriptionText, HandleKeywordLinkHovered, HandleKeywordLinkExited);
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
