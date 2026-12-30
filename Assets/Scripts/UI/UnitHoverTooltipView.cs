using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 悬停角色/技能单格浮动窗（Hover Tooltip，T15.5 / T15.6 / T15.8 交互与可读性重构）：
    /// 1) 出现时定位一次，取消跟随鼠标移动；
    /// 2) 扩大主弹窗与侧边词条卡的射线命中范围并开启 CanvasGroup 交互，鼠标移入任意弹窗区域后锁定保留当前弹窗，
    ///    不被底层其他可悬停项切换，直到完全移出所有弹窗区域后经宽限延迟隐藏；
    /// 3) 过滤通用四大职业被动（【主攻被动】/【坦克被动】/【速攻被动】/【均衡被动】）的自动侧边卡；
    ///    仅角色专属词条自动侧边展示，而所有富文本内被鼠标悬停或点击命中的词条链接（含四大职业被动、回合概念与【效果名-数值】）均在右侧并列弹出解释卡。
    /// </summary>
    public sealed class UnitHoverTooltipView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public const int MaxVisibleKeywordCards = 3;
        public const float DefaultTooltipWidth = 600f;
        public const float DefaultMinTooltipHeight = 136f;
        public const float DefaultHorizontalPadding = 24f;
        public const float DefaultTopPadding = 18f;
        public const float DefaultBottomPadding = 20f;
        public const float DefaultSectionSpacing = 12f;
        public const float DefaultSubItemSpacing = 6f;
        public const float DefaultTitleFontSize = 30f;
        public const float DefaultSectionHeaderFontSize = 24f;
        public const float DefaultBodyFontSize = 23f;
        public const float DefaultLineSpacing = 8f;
        public const float DefaultHoverRetentionMargin = 16f;
        public const float MinKeywordCardGap = 18f;
        public const float MinEdgePadding = 20f;

        private sealed class TooltipAreaPointerRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private Action _onEnter;
            private Action _onExit;

            public void Bind(Action onEnter, Action onExit)
            {
                _onEnter = onEnter;
                _onExit = onExit;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _onEnter?.Invoke();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _onExit?.Invoke();
            }
        }

        private sealed class KeywordLinkHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler, IPointerClickHandler
        {
            private TMP_Text _targetText;
            private Func<KeywordCatalog> _catalogProvider;
            private Action<TMP_Text, Action, string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _currentTokenText;

            public void Bind(
                TMP_Text targetText,
                Func<KeywordCatalog> catalogProvider,
                Action<TMP_Text, Action, string, Vector2> onLinkHovered,
                Action onLinkExited)
            {
                _targetText = targetText;
                _catalogProvider = catalogProvider;
                _onLinkHovered = onLinkHovered;
                _onLinkExited = onLinkExited;
            }

            public void ResetState()
            {
                _currentTokenText = null;
            }

            public void ResetStateSilent()
            {
                _currentTokenText = null;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: true);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (_currentTokenText != null)
                {
                    _currentTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }

            private void EvaluatePointer(PointerEventData eventData, bool forceInvoke)
            {
                if (_targetText == null || eventData == null || !_targetText.gameObject.activeInHierarchy)
                {
                    return;
                }

                string rawText = _targetText.text;
                if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                {
                    ClearHoveredLinkIfNeeded();
                    return;
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0 || _targetText.havePropertiesChanged)
                {
                    _targetText.ForceMeshUpdate();
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    ClearHoveredLinkIfNeeded();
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
                    string linkId = linkInfo.GetLinkID();
                    KeywordCatalog catalog = _catalogProvider != null ? _catalogProvider() : KeywordCatalog.Default;
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkId, catalog, out string tokenText))
                    {
                        if (forceInvoke || !StringComparer.Ordinal.Equals(_currentTokenText, tokenText))
                        {
                            _currentTokenText = tokenText;
                            _onLinkHovered?.Invoke(_targetText, ResetStateSilent, tokenText, eventData.position);
                        }

                        return;
                    }
                }

                ClearHoveredLinkIfNeeded();
            }

            private void ClearHoveredLinkIfNeeded()
            {
                if (_currentTokenText != null)
                {
                    _currentTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }
        }

        [Header("UI References")]
        [SerializeField] private GameObject tooltipRoot;
        [SerializeField] private RectTransform tooltipRect;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text statsText;
        [SerializeField] private TMP_Text buffListText;

        [Header("T12 Skill & Keyword References")]
        [SerializeField] private TMP_Text skillNameText;
        [SerializeField] private TMP_Text skillDescriptionText;
        [SerializeField] private TMP_Text passiveNameText;
        [SerializeField] private TMP_Text passiveDescriptionText;
        [SerializeField] private TMP_Text ultimateNameText;
        [SerializeField] private TMP_Text ultimateDescriptionText;
        [SerializeField] private RectTransform keywordCardContainerRect;
        [SerializeField] private KeywordTooltipCardView[] keywordCardViews;

        [Header("T15.5 / T15.6 Hover Retention & Numeric Keyword Popup (Optional)")]
        [SerializeField, Min(0f)] private float hideGraceDelay = 0.24f;
        [SerializeField, Min(0f)] private float hoverRetentionMargin = DefaultHoverRetentionMargin;
        [SerializeField] private KeywordTooltipCardView hoveredKeywordPopupCard;

        [Header("Positioning")]
        [SerializeField] private Vector2 screenOffset = new Vector2(22f, -22f);
        [SerializeField] private float edgePadding = MinEdgePadding;
        [SerializeField] private float keywordCardGap = MinKeywordCardGap;

        private Canvas _parentCanvas;
        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private readonly List<KeywordDefinition> _activeSideKeywords = new List<KeywordDefinition>(MaxVisibleKeywordCards);
        private readonly List<CharacterCustomKeyword> _activeCustomSideKeywords = new List<CharacterCustomKeyword>();
        private readonly List<KeywordTooltipCardView> _runtimeSideCardPool = new List<KeywordTooltipCardView>();
        private readonly List<KeywordLinkHoverRelay> _linkHoverRelays = new List<KeywordLinkHoverRelay>();

        private KeywordTextParser _activeKeywordParser;
        private KeywordTooltipCardView _runtimeHoveredKeywordCard;
        private RectTransform _runtimeCustomCardContainer;
        private RectTransform _activeSideContainerRect;
        private TMP_Text _activeKeywordLinkHost;
        private RectTransform _activeKeywordLinkViewport;
        private Action _activeKeywordLinkResetSilent;
        private string _activeHoveredKeywordTokenText = string.Empty;
        private RelicDefinition _activeRelic;
        private string _displayedRelicLore = string.Empty;
        private bool _hasSavedOutlineStyle;
        private Color _savedOutlineColor;
        private Vector2 _savedOutlineDistance;
        private bool _hasVisibleKeywordCards;
        private bool _sideCardsPlacedOnRight = true;
        private float _sideCardsBottomY;
        private bool _initialized;
        private bool _isShowing;

        // 双区域悬停保持状态（触发源 + 主浮窗/侧边卡/动态数值解释浮卡）
        private bool _isPointerInTrigger;
        private bool _isPointerInSelf;
        private bool _isPointerInTooltipBody;
        private bool _isPointerInSideContainer;
        private bool _isPointerInRuntimeSideContainer;
        private bool _isPointerInHoveredKeywordPopup;
        private bool _pendingHide;
        private float _hideDelayRemaining;

        /// <summary>浮窗当前是否处于显示状态。</summary>
        public bool IsVisible => tooltipRoot != null ? tooltipRoot.activeSelf : gameObject.activeSelf;

        /// <summary>当前展示的侧边全局专属词条列表（只读）。</summary>
        public IReadOnlyList<KeywordDefinition> ActiveSideKeywords => _activeSideKeywords;

        /// <summary>当前在主解释窗右侧自动并排展示的角色专有词条列表（按出现顺序去重，只读）。</summary>
        public IReadOnlyList<CharacterCustomKeyword> ActiveCustomSideKeywords => _activeCustomSideKeywords;

        /// <summary>当前右侧侧边词条卡容器是否处于显示状态。</summary>
        public bool IsSideCardContainerVisible =>
            _hasVisibleKeywordCards
            && _activeSideContainerRect != null
            && _activeSideContainerRect.gameObject.activeSelf;

        /// <summary>当前激活的右侧侧边词条卡容器 RectTransform（无可见侧边卡时为 null）。</summary>
        public RectTransform ActiveSideContainerRect => IsSideCardContainerVisible ? _activeSideContainerRect : null;

        /// <summary>指针当前是否位于触发源区域内。</summary>
        public bool IsPointerInTrigger => _isPointerInTrigger;

        /// <summary>指针当前是否位于主浮窗、侧边卡或数值解释浮卡任意区域内。</summary>
        public bool IsPointerOverTooltipArea =>
            _isPointerInSelf
            || _isPointerInTooltipBody
            || _isPointerInSideContainer
            || _isPointerInRuntimeSideContainer
            || _isPointerInHoveredKeywordPopup;

        /// <summary>当前是否处于离开双区域后的延迟隐藏倒计时中。</summary>
        public bool IsPendingHide => _pendingHide;

        /// <summary>当前 【效果名-数值】 动态解释浮卡是否可见。</summary>
        public bool IsHoveredKeywordPopupVisible
        {
            get
            {
                KeywordTooltipCardView card = ResolveExistingHoveredKeywordCard();
                return card != null && card.IsVisible;
            }
        }

        /// <summary>当前正在展示动态解释的 【效果名-数值】 令牌文本。</summary>
        public string ActiveHoveredKeywordTokenText => _activeHoveredKeywordTokenText;

        /// <summary>当前动态数值解释浮卡展示的文本内容。</summary>
        public string ActiveHoveredKeywordDescription
        {
            get
            {
                KeywordTooltipCardView card = ResolveExistingHoveredKeywordCard();
                return card != null && card.IsVisible ? card.DisplayedDescription : string.Empty;
            }
        }

        /// <summary>当前浮窗正在展示的遗物定义（非遗物模式时为 null）。</summary>
        public RelicDefinition ActiveRelic => _activeRelic;

        /// <summary>当前主标题文本（用于外部/测试读取展示内容）。</summary>
        public string DisplayedTitle => titleText != null ? titleText.text : string.Empty;

        /// <summary>当前遗物浮窗底部展示的碎片化叙事文本。</summary>
        public string DisplayedRelicLore => _displayedRelicLore;

        private float EffectiveHoverRetentionMargin => Mathf.Max(hoverRetentionMargin, DefaultHoverRetentionMargin);
        private float EffectiveKeywordCardGap => Mathf.Max(keywordCardGap, MinKeywordCardGap);
        private float EffectiveEdgePadding => Mathf.Max(edgePadding, MinEdgePadding);

        /// <summary>判断词条是否为应跳过自动侧边卡的通用职业被动。</summary>
        public static bool IsGenericRolePassiveKeyword(KeywordDefinition definition)
        {
            return KeywordTooltipCardView.IsGenericRolePassiveKeyword(definition);
        }

        /// <summary>
        /// 构建战斗内角色悬停浮窗的属性行（读取运行时单位最终生效值，包含四维与暴击/防暴/格挡/破击/大招点数）。
        /// </summary>
        public static string BuildUnitStatsLine(
            ICharacterBase unit,
            int displayHp,
            int displayMaxHp,
            int displayShield = 0)
        {
            if (unit == null)
            {
                return string.Empty;
            }

            string shieldPart = displayShield > 0 ? $"  |  星御 {displayShield}" : string.Empty;
            string critRate = CharacterInfoPageView.FormatRatePercent(unit.CritRate);
            string critResist = CharacterInfoPageView.FormatRatePercent(unit.CritResist);
            string blockRate = CharacterInfoPageView.FormatRatePercent(unit.BlockRate);
            string pierceRate = CharacterInfoPageView.FormatRatePercent(unit.PierceRate);
            return $"HP {displayHp}/{displayMaxHp}{shieldPart}  |  ATK {unit.Attack}  |  DEF {unit.Defense}  |  SPD {unit.Speed}\n"
                + $"暴击 {critRate}  |  防暴 {critResist}  |  格挡 {blockRate}  |  破击 {pierceRate}  |  星频/星律 {unit.CurrentUltimatePoints}/{unit.MaxUltimatePoints}";
        }

        private static string AppendProfileRarityIfMissing(string title, CharacterProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(title))
            {
                return title ?? string.Empty;
            }

            if (title.IndexOf("1星", StringComparison.Ordinal) >= 0
                || title.IndexOf("2星", StringComparison.Ordinal) >= 0
                || title.IndexOf("3星", StringComparison.Ordinal) >= 0)
            {
                return title;
            }

            return $"{title} {RarityTierUtility.FormatBracketTag(profile.Rarity)}";
        }

        /// <summary>判断词条是否应自动作为角色专属侧边卡展示（仅非通用职业被动的角色专有词条）。</summary>
        public static bool ShouldShowAsAutoSideCard(KeywordDefinition definition)
        {
            return definition != null
                && definition.IsCharacterExclusive
                && !IsGenericRolePassiveKeyword(definition);
        }

        /// <summary>
        /// 只要当前弹窗可见且指针仍位于主弹窗或任意已弹出词条解释框内，即锁定当前弹窗，阻止底层其他悬停项切换。
        /// </summary>
        public bool IsHoverLocked()
        {
            return _isShowing && IsVisible && IsPointerOverTooltipArea;
        }

        /// <summary>
        /// 判断给定屏幕坐标（或当前指针区域状态）是否触发跨悬停项锁定：
        /// 只要指针位于主弹窗 + 已弹出词条卡任一区域内（含外扩命中边距），均优先锁定保留当前弹窗。
        /// </summary>
        public bool IsHoverLocked(Vector2 screenPosition)
        {
            return _isShowing
                && IsVisible
                && (IsPointerOverTooltipArea || IsScreenPointInsideTooltipAreas(screenPosition));
        }

        /// <summary>
        /// 检查给定屏幕坐标是否落在当前可见的主弹窗、侧边词条卡或悬停词条浮卡（含外扩命中边距）任一区域内。
        /// </summary>
        public bool IsScreenPointInsideTooltipAreas(Vector2 screenPosition)
        {
            if (!IsVisible)
            {
                return false;
            }

            float margin = EffectiveHoverRetentionMargin;
            if (IsScreenPointInExpandedRect(tooltipRect, screenPosition, margin))
            {
                return true;
            }

            if (_hasVisibleKeywordCards
                && _activeSideContainerRect != null
                && _activeSideContainerRect.gameObject.activeInHierarchy
                && IsScreenPointInExpandedRect(_activeSideContainerRect, screenPosition, margin))
            {
                return true;
            }

            return false;
        }

        internal KeywordTooltipCardView ActiveHoveredKeywordCard => ResolveExistingHoveredKeywordCard();

        private void Awake()
        {
            EnsureInitialized();
            if (!_isShowing)
            {
                Hide();
            }
        }

        private void Update()
        {
            if (_isShowing && !IsVisible)
            {
                _isShowing = false;
                ResetPointerStates();
                HideHoveredKeywordToken();
                return;
            }

            if (_pendingHide)
            {
                TickHideDelay(Time.unscaledDeltaTime);
            }
        }

        private void LateUpdate()
        {
            ValidateActiveHoveredKeywordLink();
        }

        /// <summary>
        /// 每帧复检二级词条解释卡宿主文本与指针命中状态，离开链接或宿主失活时当帧立即隐藏并静默重置 Relay。
        /// </summary>
        internal void ValidateActiveHoveredKeywordLink(Vector2? pointerScreenPositionOverride = null)
        {
            KeywordTooltipCardView card = ResolveExistingHoveredKeywordCard();
            if (card == null || !card.IsVisible)
            {
                return;
            }

            if (!_isShowing || !IsVisible)
            {
                HideHoveredKeywordToken();
                return;
            }

            if (_activeKeywordLinkHost == null)
            {
                return;
            }

            if (!_activeKeywordLinkHost.gameObject.activeInHierarchy)
            {
                HideHoveredKeywordToken();
                return;
            }

            Vector2 pointerPos;
            if (pointerScreenPositionOverride.HasValue)
            {
                pointerPos = pointerScreenPositionOverride.Value;
            }
            else if (!KeywordTooltipCardView.TryGetCurrentPointerScreenPosition(out pointerPos))
            {
                return;
            }

            string rawText = _activeKeywordLinkHost.text;
            if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
            {
                HideHoveredKeywordToken();
                return;
            }

            if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
            {
                _activeKeywordLinkHost.ForceMeshUpdate();
            }

            if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
            {
                HideHoveredKeywordToken();
                return;
            }

            Canvas canvas = _activeKeywordLinkHost.canvas;
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;

            if (_activeKeywordLinkViewport != null
                && !RectTransformUtility.RectangleContainsScreenPoint(_activeKeywordLinkViewport, pointerPos, cam))
            {
                HideHoveredKeywordToken();
                return;
            }

            int linkIndex = TMP_TextUtilities.FindIntersectingLink(_activeKeywordLinkHost, pointerPos, cam);
            if (linkIndex < 0 || linkIndex >= _activeKeywordLinkHost.textInfo.linkCount)
            {
                HideHoveredKeywordToken();
                return;
            }

            TMP_LinkInfo linkInfo = _activeKeywordLinkHost.textInfo.linkInfo[linkIndex];
            KeywordCatalog catalog = ResolveActiveKeywordCatalog();
            if (!KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), catalog, out string tokenText))
            {
                HideHoveredKeywordToken();
                return;
            }

            if (!StringComparer.Ordinal.Equals(_activeHoveredKeywordTokenText, tokenText))
            {
                ShowHoveredKeywordToken(tokenText, pointerPos, _activeKeywordParser);
            }
        }

        private void OnDisable()
        {
            ResetPointerStates();
            HideHoveredKeywordToken();
        }

        private void OnDestroy()
        {
            if (_runtimeHoveredKeywordCard != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeHoveredKeywordCard.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeHoveredKeywordCard.gameObject);
                }

                _runtimeHoveredKeywordCard = null;
            }

            if (_runtimeCustomCardContainer != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeCustomCardContainer.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeCustomCardContainer.gameObject);
                }

                _runtimeCustomCardContainer = null;
            }

            for (int i = 0; i < _runtimeSideCardPool.Count; i++)
            {
                KeywordTooltipCardView runtimeCard = _runtimeSideCardPool[i];
                if (runtimeCard != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(runtimeCard.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(runtimeCard.gameObject);
                    }
                }
            }

            _runtimeSideCardPool.Clear();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isPointerInSelf = true;
            CancelPendingHide();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isPointerInSelf = false;
            EvaluateHideState();
        }

        /// <summary>
        /// 触发源指针移出时调用：若指针已移入主浮窗或侧边卡则保持显示，否则经宽限延迟后隐藏。
        /// </summary>
        public void RequestHideFromTrigger()
        {
            _isPointerInTrigger = false;
            EvaluateHideState();
        }

        /// <summary>
        /// 推进延迟隐藏计时器（由 Update 每帧调用，也支持单测确定性驱动）。
        /// </summary>
        public void TickHideDelay(float deltaTime)
        {
            if (!_pendingHide)
            {
                return;
            }

            if (_isPointerInTrigger || IsPointerOverTooltipArea)
            {
                CancelPendingHide();
                return;
            }

            _hideDelayRemaining -= Mathf.Max(0f, deltaTime);
            if (_hideDelayRemaining <= 0f)
            {
                Hide();
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            if (tooltipRoot == null)
            {
                tooltipRoot = gameObject;
            }

            if (tooltipRect == null && tooltipRoot != null)
            {
                tooltipRect = tooltipRoot.GetComponent<RectTransform>();
            }

            _parentCanvas = GetComponentInParent<Canvas>();
            ApplyTooltipReadabilityStyle();

            AttachAreaHoverRelay(
                tooltipRect,
                skipIfSameAsSelf: true,
                onEnter: HandleTooltipBodyPointerEnter,
                onExit: HandleTooltipBodyPointerExit);

            AttachAreaHoverRelay(
                keywordCardContainerRect,
                skipIfSameAsSelf: true,
                onEnter: HandleSideContainerPointerEnter,
                onExit: HandleSideContainerPointerExit);

            if (hoveredKeywordPopupCard != null)
            {
                hoveredKeywordPopupCard.SetNonInteractiveTooltipMode(true);
            }

            AttachKeywordLinkHoverRelay(titleText);
            AttachKeywordLinkHoverRelay(skillNameText);
            AttachKeywordLinkHoverRelay(skillDescriptionText);
            AttachKeywordLinkHoverRelay(passiveNameText);
            AttachKeywordLinkHoverRelay(passiveDescriptionText);
            AttachKeywordLinkHoverRelay(ultimateNameText);
            AttachKeywordLinkHoverRelay(ultimateDescriptionText);
            AttachKeywordLinkHoverRelay(statsText);
            AttachKeywordLinkHoverRelay(buffListText);

            if (keywordCardViews != null)
            {
                for (int i = 0; i < keywordCardViews.Length; i++)
                {
                    if (keywordCardViews[i] != null)
                    {
                        keywordCardViews[i].ApplyReadabilityStyle();
                        AttachKeywordLinkHoverRelay(keywordCardViews[i].DescriptionText);
                    }
                }
            }
        }

        /// <summary>
        /// 兼容旧签名的显示入口：展示标题、属性与 Buff/Debuff 列表（出现时定位一次，不跟随鼠标）。
        /// </summary>
        public void Show(
            string title,
            string statsLine,
            IReadOnlyList<string> buffLines,
            Vector2 screenPosition)
        {
            Show(title, statsLine, null, buffLines, screenPosition, null);
        }

        /// <summary>
        /// T12/T14.5/T15.5 显示入口：展示角色名/称号、基础属性、技能/职业被动与高亮 【效果名-数值】 描述、
        /// 生效 Buff/Debuff 列表；侧边仅展示角色专有效果（IsCharacterExclusive），不平铺通用词条解释。
        /// 出现时定位一次，不再随鼠标移动。
        /// </summary>
        public void Show(
            string title,
            string statsLine,
            CharacterProfile profile,
            IReadOnlyList<string> buffLines,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            if (IsHoverLocked(screenPosition))
            {
                CancelPendingHide();
                return;
            }

            _isShowing = true;
            _isPointerInTrigger = true;
            _activeRelic = null;
            _displayedRelicLore = string.Empty;
            RestoreTooltipOutlineStyle();
            CancelPendingHide();
            HideHoveredKeywordToken();
            ResetLinkHoverRelays();

            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
            _activeKeywordParser = parser;

            if (titleText != null)
            {
                string resolvedTitle;
                if (!string.IsNullOrWhiteSpace(title))
                {
                    resolvedTitle = AppendProfileRarityIfMissing(title, profile);
                }
                else if (profile != null)
                {
                    string rarityTag = RarityTierUtility.FormatBracketTag(profile.Rarity);
                    resolvedTitle = $"{profile.DisplayName} {rarityTag} · {profile.Title}";
                }
                else
                {
                    resolvedTitle = string.Empty;
                }

                titleText.text = FormatTextWithKeywordLinks(resolvedTitle, parser);
            }

            KeywordParseResult basicParseResult = profile != null
                ? parser.Parse(profile.BasicAttackDescription)
                : null;
            bool hasPassive = profile != null
                && (!string.IsNullOrWhiteSpace(profile.PassiveName)
                    || (!string.IsNullOrWhiteSpace(profile.PassiveDescription)
                        && !StringComparer.Ordinal.Equals(profile.PassiveDescription, "待实装")));
            KeywordParseResult passiveParseResult = hasPassive
                ? parser.Parse(profile.PassiveDescription)
                : null;
            KeywordParseResult ultimateParseResult = profile != null
                ? parser.Parse(profile.UltimateDescription)
                : null;

            IReadOnlyList<CharacterCustomKeyword> profileCustomKeywords = profile?.CustomKeywords;

            string highlightedBasicDesc = basicParseResult != null
                ? KeywordTooltipCardView.FormatRichText(basicParseResult, profileCustomKeywords)
                : string.Empty;
            string highlightedPassiveDesc = passiveParseResult != null
                ? KeywordTooltipCardView.FormatRichText(passiveParseResult, profileCustomKeywords)
                : string.Empty;
            string highlightedUltimateDesc = FormatUltimateDescription(profile, ultimateParseResult);

            string basicMultiplierLine = profile != null
                ? CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier)
                : string.Empty;
            string ultimateMultiplierLine = profile != null
                ? CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier)
                : string.Empty;

            string basicDescWithMultiplier = !string.IsNullOrEmpty(basicMultiplierLine)
                ? (string.IsNullOrWhiteSpace(highlightedBasicDesc)
                    ? basicMultiplierLine
                    : $"{basicMultiplierLine}\n{highlightedBasicDesc}")
                : highlightedBasicDesc;
            string ultimateDescWithMultiplier = !string.IsNullOrEmpty(ultimateMultiplierLine)
                ? (string.IsNullOrWhiteSpace(highlightedUltimateDesc)
                    ? ultimateMultiplierLine
                    : $"{ultimateMultiplierLine}\n{highlightedUltimateDesc}")
                : highlightedUltimateDesc;

            bool hasDedicatedPassiveFields = passiveNameText != null || passiveDescriptionText != null;
            bool hasDedicatedUltimateFields = ultimateNameText != null || ultimateDescriptionText != null;
            bool hasDedicatedSkillFields = skillNameText != null
                || skillDescriptionText != null
                || hasDedicatedPassiveFields
                || hasDedicatedUltimateFields;

            if (hasDedicatedPassiveFields)
            {
                if (passiveNameText != null)
                {
                    passiveNameText.gameObject.SetActive(hasPassive);
                    string rawPassiveHeader = hasPassive
                        ? $"> 被动：{(string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName)}"
                        : string.Empty;
                    passiveNameText.text = FormatTextWithKeywordLinks(rawPassiveHeader, parser);
                }

                if (passiveDescriptionText != null)
                {
                    bool hasPassiveDesc = !string.IsNullOrWhiteSpace(highlightedPassiveDesc);
                    passiveDescriptionText.gameObject.SetActive(hasPassiveDesc);
                    passiveDescriptionText.text = highlightedPassiveDesc;
                }
            }

            if (hasDedicatedUltimateFields)
            {
                if (skillNameText != null)
                {
                    bool hasBasic = profile != null && !string.IsNullOrWhiteSpace(profile.BasicAttackName);
                    skillNameText.gameObject.SetActive(hasBasic);
                    skillNameText.text = hasBasic
                        ? FormatTextWithKeywordLinks($"> 普攻：{profile.BasicAttackName}", parser)
                        : string.Empty;
                }

                if (skillDescriptionText != null)
                {
                    string combinedBasicAndPassive = basicDescWithMultiplier;
                    if (!hasDedicatedPassiveFields && hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                    {
                        string passiveLabel = FormatTextWithKeywordLinks(
                            string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName,
                            parser);
                        combinedBasicAndPassive = string.IsNullOrWhiteSpace(combinedBasicAndPassive)
                            ? $"> 被动（{passiveLabel}）：{highlightedPassiveDesc}"
                            : $"{combinedBasicAndPassive}\n> 被动（{passiveLabel}）：{highlightedPassiveDesc}";
                    }

                    bool hasBasicDesc = !string.IsNullOrWhiteSpace(combinedBasicAndPassive);
                    skillDescriptionText.gameObject.SetActive(hasBasicDesc);
                    skillDescriptionText.text = combinedBasicAndPassive;
                }

                if (ultimateNameText != null)
                {
                    bool hasUltimate = profile != null && !string.IsNullOrWhiteSpace(profile.UltimateName);
                    ultimateNameText.gameObject.SetActive(hasUltimate);
                    if (hasUltimate)
                    {
                        string rawUltimateHeader = IsUltimateImplemented(profile)
                            ? $"> 大招：{profile.UltimateName}"
                            : $"> 大招：{profile.UltimateName}（大招·待实装）";
                        ultimateNameText.text = FormatTextWithKeywordLinks(rawUltimateHeader, parser);
                    }
                    else
                    {
                        ultimateNameText.text = string.Empty;
                    }
                }

                if (ultimateDescriptionText != null)
                {
                    bool hasUltimateDesc = !string.IsNullOrWhiteSpace(ultimateDescWithMultiplier);
                    ultimateDescriptionText.gameObject.SetActive(hasUltimateDesc);
                    ultimateDescriptionText.text = ultimateDescWithMultiplier;
                }
            }
            else
            {
                if (skillNameText != null)
                {
                    bool hasProfile = profile != null;
                    skillNameText.gameObject.SetActive(hasProfile);
                    skillNameText.text = hasProfile
                        ? FormatTextWithKeywordLinks($"> 普攻：{profile.BasicAttackName} | > 大招：{profile.UltimateName}", parser)
                        : string.Empty;
                }

                if (skillDescriptionText != null)
                {
                    bool hasProfile = profile != null;
                    skillDescriptionText.gameObject.SetActive(hasProfile);
                    if (hasProfile)
                    {
                        var mergedSkillSb = new StringBuilder();
                        mergedSkillSb.Append("> 普攻（").Append(profile.BasicAttackName).Append("）：")
                            .AppendLine(basicMultiplierLine)
                            .AppendLine(highlightedBasicDesc);
                        if (!hasDedicatedPassiveFields && hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                        {
                            string passiveLabel = FormatTextWithKeywordLinks(
                                string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName,
                                parser);
                            mergedSkillSb.Append("> 被动（").Append(passiveLabel).Append("）：")
                                .AppendLine(highlightedPassiveDesc);
                        }

                        mergedSkillSb.Append("> 大招（").Append(profile.UltimateName).Append("）：")
                            .AppendLine(ultimateMultiplierLine)
                            .Append(highlightedUltimateDesc);
                        skillDescriptionText.text = mergedSkillSb.ToString();
                    }
                    else
                    {
                        skillDescriptionText.text = string.Empty;
                    }
                }
            }

            if (statsText != null)
            {
                statsText.gameObject.SetActive(true);
                if (!hasDedicatedSkillFields && profile != null)
                {
                    var statsSb = new StringBuilder();
                    if (!string.IsNullOrWhiteSpace(statsLine))
                    {
                        statsSb.AppendLine(FormatStatsLineWithKeywordLinks(statsLine, parser));
                    }

                    statsSb.Append("> 普攻（").Append(profile.BasicAttackName).Append("）：")
                        .AppendLine(basicMultiplierLine)
                        .AppendLine(highlightedBasicDesc);
                    if (hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                    {
                        string passiveLabel = FormatTextWithKeywordLinks(
                            string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName,
                            parser);
                        statsSb.Append("> 被动（").Append(passiveLabel).Append("）：")
                            .AppendLine(highlightedPassiveDesc);
                    }

                    statsSb.Append("> 大招（").Append(profile.UltimateName).Append("）：")
                        .AppendLine(ultimateMultiplierLine)
                        .Append(highlightedUltimateDesc);
                    statsText.text = statsSb.ToString();
                }
                else
                {
                    statsText.text = FormatStatsLineWithKeywordLinks(statsLine ?? string.Empty, parser);
                }
            }

            if (buffListText != null)
            {
                buffListText.gameObject.SetActive(true);
                if (buffLines == null || buffLines.Count == 0)
                {
                    buffListText.text = "当前无生效 Buff / Debuff";
                }
                else
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < buffLines.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(buffLines[i]))
                        {
                            continue;
                        }

                        if (sb.Length > 0)
                        {
                            sb.AppendLine();
                        }

                        KeywordParseResult buffParsed = parser.Parse(buffLines[i], 0);
                        sb.Append("> ").Append(KeywordTooltipCardView.FormatRichText(buffParsed));
                    }

                    buffListText.text = sb.Length > 0 ? sb.ToString() : "当前无生效 Buff / Debuff";
                }
            }

            IReadOnlyList<KeywordDefinition> sideKeywords = CollectExclusiveSideKeywords(
                basicParseResult,
                passiveParseResult,
                ultimateParseResult,
                buffLines,
                parser);

            IReadOnlyList<CharacterCustomKeyword> customSideKeywords = profile != null
                ? CharacterCustomKeyword.ExtractReferencedFromTexts(
                    profile.CustomKeywords,
                    profile.PassiveDescription,
                    profile.BasicAttackDescription,
                    profile.UltimateDescription)
                : Array.Empty<CharacterCustomKeyword>();

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            EnsureInteractiveCanvasGroups(tooltipRect);
            BringToFront();
            BindSideCards(sideKeywords, customSideKeywords, parser);
            ForceRebuildTooltipLayout();
            UpdatePosition(screenPosition);
        }

        /// <summary>
        /// T12.6 / T14.6 / T15.5 / T15.6 / T23.2 单技能槽悬停显示入口：
        /// 仅展示该技能标题、带链接高亮的 【效果名-数值】 描述；
        /// 1) 角色自带专有词条（customKeywords）按出现顺序去重后，自动在主解释窗右侧并排展示解释卡（多条纵向排布，无则隐藏）；
        /// 2) 跳过通用职业被动（【主攻被动】/【坦克被动】/【速攻被动】/【均衡被动】）的自动侧边卡；
        /// 3) 全局普通词条保持悬停/点击二级小浮窗机制（支持在主解释窗及右侧专有词条卡文案内触发）。
        /// 出现时定位一次，取消跟随鼠标。
        /// </summary>
        public void ShowSkillSlot(
            string skillTitle,
            string skillDescription,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            EnsureInitialized();
            if (IsHoverLocked(screenPosition))
            {
                CancelPendingHide();
                return;
            }

            _isShowing = true;
            _isPointerInTrigger = true;
            _activeRelic = null;
            _displayedRelicLore = string.Empty;
            RestoreTooltipOutlineStyle();
            CancelPendingHide();
            HideHoveredKeywordToken();
            ResetLinkHoverRelays();

            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
            _activeKeywordParser = parser;

            string rawTitle = skillTitle ?? string.Empty;
            KeywordParseResult titleParseResult = !string.IsNullOrWhiteSpace(rawTitle)
                ? parser.Parse(rawTitle)
                : null;

            if (titleText != null)
            {
                titleText.text = titleParseResult != null
                    ? KeywordTooltipCardView.FormatRichText(titleParseResult, customKeywords)
                    : rawTitle;
            }

            string rawDescription = skillDescription ?? string.Empty;
            KeywordParseResult parseResult = !string.IsNullOrWhiteSpace(rawDescription)
                ? parser.Parse(rawDescription)
                : null;
            string highlightedDescription = parseResult != null
                ? KeywordTooltipCardView.FormatRichText(parseResult, customKeywords)
                : rawDescription;

            if (skillNameText != null)
            {
                skillNameText.gameObject.SetActive(false);
                skillNameText.text = string.Empty;
            }

            if (passiveNameText != null)
            {
                passiveNameText.gameObject.SetActive(false);
                passiveNameText.text = string.Empty;
            }

            if (passiveDescriptionText != null)
            {
                passiveDescriptionText.gameObject.SetActive(false);
                passiveDescriptionText.text = string.Empty;
            }

            if (ultimateNameText != null)
            {
                ultimateNameText.gameObject.SetActive(false);
                ultimateNameText.text = string.Empty;
            }

            if (ultimateDescriptionText != null)
            {
                ultimateDescriptionText.gameObject.SetActive(false);
                ultimateDescriptionText.text = string.Empty;
            }

            bool hasDesc = !string.IsNullOrWhiteSpace(highlightedDescription);
            if (skillDescriptionText != null)
            {
                skillDescriptionText.gameObject.SetActive(hasDesc);
                skillDescriptionText.text = highlightedDescription;

                if (statsText != null)
                {
                    statsText.text = string.Empty;
                    statsText.gameObject.SetActive(false);
                }
            }
            else if (statsText != null)
            {
                statsText.gameObject.SetActive(hasDesc);
                statsText.text = highlightedDescription;
            }

            var collected = new List<KeywordDefinition>(MaxVisibleKeywordCards);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AppendExclusiveKeywords(parseResult, seen, collected);
            AppendExclusiveKeywords(titleParseResult, seen, collected);

            IReadOnlyList<CharacterCustomKeyword> referencedCustomKeywords =
                CharacterCustomKeyword.ExtractReferencedFromTexts(customKeywords, rawDescription, rawTitle);

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            EnsureInteractiveCanvasGroups(tooltipRect);
            BringToFront();
            int boundSideCards = BindSideCards(collected, referencedCustomKeywords, parser);

            if (buffListText != null)
            {
                if (boundSideCards == 0 && collected.Count > 0)
                {
                    buffListText.text = BuildInlineKeywordFallbackText(collected, parser);
                    buffListText.gameObject.SetActive(true);
                }
                else
                {
                    buffListText.text = string.Empty;
                    buffListText.gameObject.SetActive(false);
                }
            }

            ForceRebuildTooltipLayout();
            UpdatePosition(screenPosition);
        }

        /// <summary>
        /// T52 遗物悬停浮窗显示入口：
        /// 直观渲染星级角标（1★ / 2★ / 3★，3★ 采用高对比色突出“特殊机制”定位）、
        /// 3★ 专属 SpecialMechanismTag（如 【时间赊欠】）、常驻属性/关键词高亮效果描述
        /// 及底部斜体弱化色 LoreText 碎片化叙事；支持描述内嵌 【词条-数值】 二级悬停解释卡。
        /// </summary>
        public void ShowRelic(
            RelicDefinition relic,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            if (relic == null)
            {
                Hide();
                return;
            }

            if (IsHoverLocked(screenPosition))
            {
                CancelPendingHide();
                return;
            }

            _isShowing = true;
            _isPointerInTrigger = true;
            _activeRelic = relic;
            CancelPendingHide();
            HideHoveredKeywordToken();
            ResetLinkHoverRelays();

            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
            _activeKeywordParser = parser;

            bool isThreeStar = relic.Rarity == RarityTier.ThreeStar;
            string starRich = TacticalUiTheme.FormatRelicStarBadgeRichText(relic.Rarity, includeMechanismHint: isThreeStar);
            string mechanismTag = TacticalUiTheme.NormalizeSpecialMechanismTag(relic.SpecialMechanismTag);
            bool hasMechanismTag = !string.IsNullOrEmpty(mechanismTag);
            string mechanismRich = TacticalUiTheme.FormatSpecialMechanismRichText(mechanismTag);

            if (titleText != null)
            {
                titleText.gameObject.SetActive(true);
                titleText.text = hasMechanismTag
                    ? $"{starRich}  <b>{relic.DisplayName}</b>  {mechanismRich}"
                    : $"{starRich}  <b>{relic.DisplayName}</b>";
            }

            string passiveSummary = TacticalUiTheme.FormatRelicPassiveBonusSummary(relic.PassiveStatBonus);
            string formattedEffectTag = FormatTextWithKeywordLinks(relic.EffectTag, parser);
            var metaSb = new StringBuilder(128);
            metaSb.Append("定位：")
                .Append(TacticalUiTheme.FormatRelicStarBadgeRichText(relic.Rarity, includeMechanismHint: false))
                .Append(' ')
                .Append(TacticalUiTheme.FormatRelicTierRoleLabel(relic.Rarity));
            if (hasMechanismTag)
            {
                metaSb.Append("  |  特殊机制：").Append(mechanismRich);
            }
            else if (!string.IsNullOrWhiteSpace(formattedEffectTag))
            {
                metaSb.Append("  |  核心标签：").Append(formattedEffectTag);
            }

            if (!string.IsNullOrEmpty(passiveSummary))
            {
                metaSb.AppendLine().Append("常驻加成：").Append(passiveSummary);
            }

            string effectSource = hasMechanismTag && skillNameText != null
                ? TacticalUiTheme.StripLeadingMechanismTag(relic.Description, mechanismTag)
                : relic.Description;
            KeywordParseResult descParseResult = !string.IsNullOrWhiteSpace(effectSource)
                ? parser.Parse(effectSource, 0)
                : null;
            string formattedDescription = descParseResult != null
                ? KeywordTooltipCardView.FormatRichText(descParseResult, includeLinks: true)
                : (effectSource ?? string.Empty);
            formattedDescription = TacticalUiTheme.HighlightSpecialMechanismInText(formattedDescription, mechanismTag);

            string formattedLore = !string.IsNullOrWhiteSpace(relic.LoreText)
                ? $"<size=19>{TacticalUiTheme.FormatRelicLoreRichText(relic.LoreText, quote: true)}</size>"
                : string.Empty;
            _displayedRelicLore = formattedLore;

            if (passiveNameText != null)
            {
                passiveNameText.gameObject.SetActive(false);
                passiveNameText.text = string.Empty;
            }

            if (passiveDescriptionText != null)
            {
                passiveDescriptionText.gameObject.SetActive(false);
                passiveDescriptionText.text = string.Empty;
            }

            if (ultimateNameText != null)
            {
                ultimateNameText.gameObject.SetActive(false);
                ultimateNameText.text = string.Empty;
            }

            if (ultimateDescriptionText != null)
            {
                ultimateDescriptionText.gameObject.SetActive(false);
                ultimateDescriptionText.text = string.Empty;
            }

            bool hasDedicatedEffectArea = skillDescriptionText != null;
            if (skillNameText != null)
            {
                skillNameText.gameObject.SetActive(true);
                skillNameText.text = hasMechanismTag
                    ? $"<color={TacticalUiTheme.RelicThreeStarColorHex}><b>{TacticalUiTheme.ActionArrow} 特殊机制</b></color>  {mechanismRich}"
                    : $"<color={TacticalUiTheme.GetRelicStarColorHex(relic.Rarity)}><b>{TacticalUiTheme.ActionArrow} 遗物效果</b></color>";
            }

            if (hasDedicatedEffectArea)
            {
                if (statsText != null)
                {
                    statsText.gameObject.SetActive(true);
                    statsText.text = metaSb.ToString();
                }

                skillDescriptionText.gameObject.SetActive(true);
                skillDescriptionText.text = (buffListText == null && !string.IsNullOrEmpty(formattedLore))
                    ? $"{formattedDescription}\n\n{formattedLore}"
                    : formattedDescription;
            }
            else if (statsText != null)
            {
                statsText.gameObject.SetActive(true);
                var merged = new StringBuilder(metaSb.ToString());
                if (!string.IsNullOrWhiteSpace(formattedDescription))
                {
                    merged.AppendLine().Append(formattedDescription);
                }

                if (buffListText == null && !string.IsNullOrEmpty(formattedLore))
                {
                    merged.AppendLine().AppendLine().Append(formattedLore);
                }

                statsText.text = merged.ToString();
            }

            if (buffListText != null)
            {
                bool hasLore = !string.IsNullOrEmpty(formattedLore);
                buffListText.gameObject.SetActive(hasLore);
                buffListText.text = hasLore ? formattedLore : string.Empty;
            }

            ApplyRelicTooltipOutlineStyle(relic.Rarity);

            var collected = new List<KeywordDefinition>(MaxVisibleKeywordCards);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AppendExclusiveKeywords(descParseResult, seen, collected);

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            EnsureInteractiveCanvasGroups(tooltipRect);
            BringToFront();
            BindSideCards(collected, Array.Empty<CharacterCustomKeyword>(), parser);
            ForceRebuildTooltipLayout();
            UpdatePosition(screenPosition);
        }

        /// <summary>
        /// 为独立全屏页面（如商店页、奖励页）动态创建与 TacticalUiTheme 一致的运行时遗物/角色悬停浮窗。
        /// </summary>
        public static UnitHoverTooltipView CreateRuntimeFallbackTooltip(
            Transform parent,
            TMP_Text fontSource,
            string objectName = "RuntimeRelicHoverTooltip")
        {
            var rootGo = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(CanvasGroup),
                typeof(UnitHoverTooltipView));
            rootGo.transform.SetParent(parent, false);

            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0f, 1f);
            rootRect.sizeDelta = new Vector2(DefaultTooltipWidth, DefaultMinTooltipHeight);

            Image bg = rootGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.PanelBg;
            bg.raycastTarget = true;

            Outline outline = rootGo.GetComponent<Outline>();
            outline.effectColor = TacticalUiTheme.CyanSoft;
            outline.effectDistance = new Vector2(2f, -2f);

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "TooltipTitle",
                rootGo.transform,
                fontSource,
                DefaultTitleFontSize,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            TextMeshProUGUI statsTmp = TacticalUiTheme.CreateText(
                "TooltipStats",
                rootGo.transform,
                fontSource,
                20f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            TextMeshProUGUI skillNameTmp = TacticalUiTheme.CreateText(
                "TooltipSectionHeader",
                rootGo.transform,
                fontSource,
                DefaultSectionHeaderFontSize,
                TacticalUiTheme.CyanGlow,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            TextMeshProUGUI skillDescTmp = TacticalUiTheme.CreateText(
                "TooltipEffectBody",
                rootGo.transform,
                fontSource,
                DefaultBodyFontSize,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            TextMeshProUGUI loreTmp = TacticalUiTheme.CreateText(
                "TooltipLoreFooter",
                rootGo.transform,
                fontSource,
                DefaultBodyFontSize,
                TacticalUiTheme.RelicLoreColor,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);

            UnitHoverTooltipView view = rootGo.GetComponent<UnitHoverTooltipView>();
            view.ConfigureRuntimeReferences(rootGo, rootRect, titleTmp, statsTmp, skillNameTmp, skillDescTmp, loreTmp);
            view.Hide();
            return view;
        }

        /// <summary>同步运行时兜底浮窗的中文字体源。</summary>
        public void SetFontSource(TMP_Text fontSource)
        {
            GameObject root = tooltipRoot != null ? tooltipRoot : gameObject;
            TacticalUiTheme.ApplyFontToHierarchy(root, fontSource);
        }

        internal void ConfigureRuntimeReferences(
            GameObject root,
            RectTransform rect,
            TMP_Text title,
            TMP_Text stats,
            TMP_Text skillName,
            TMP_Text skillDesc,
            TMP_Text buffOrLore)
        {
            tooltipRoot = root != null ? root : gameObject;
            tooltipRect = rect != null ? rect : tooltipRoot.GetComponent<RectTransform>();
            titleText = title;
            statsText = stats;
            skillNameText = skillName;
            skillDescriptionText = skillDesc;
            buffListText = buffOrLore;
            _initialized = false;
            EnsureInitialized();
        }

        private void ApplyRelicTooltipOutlineStyle(RarityTier rarity)
        {
            if (tooltipRect == null)
            {
                return;
            }

            Outline outline = tooltipRect.GetComponent<Outline>();
            if (outline == null)
            {
                return;
            }

            if (!_hasSavedOutlineStyle)
            {
                _savedOutlineColor = outline.effectColor;
                _savedOutlineDistance = outline.effectDistance;
                _hasSavedOutlineStyle = true;
            }

            outline.effectColor = TacticalUiTheme.GetRelicStarAccentColor(rarity);
            float thickness = rarity == RarityTier.ThreeStar ? 2.5f : 1.8f;
            outline.effectDistance = new Vector2(thickness, -thickness);
        }

        private void RestoreTooltipOutlineStyle()
        {
            if (!_hasSavedOutlineStyle || tooltipRect == null)
            {
                return;
            }

            Outline outline = tooltipRect.GetComponent<Outline>();
            if (outline != null)
            {
                outline.effectColor = _savedOutlineColor;
                outline.effectDistance = _savedOutlineDistance;
            }
        }

        /// <summary>
        /// 悬停或点击文本中的已收录词条令牌（含 【坦克被动】/【主攻被动】/【速攻被动】/【均衡被动】、回合概念及 【效果名-数值】 等）时，
        /// 在主弹窗右侧（空间不足时左侧）并列弹出对应的 KeywordTooltipCardView 解释卡片。
        /// </summary>
        public bool ShowHoveredKeywordToken(
            string tokenText,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            KeywordTextParser parser = keywordParser ?? _activeKeywordParser ?? _defaultKeywordParser;

            if (!parser.TryParseSingleToken(tokenText, out KeywordTextToken token)
                || !token.IsKeyword)
            {
                return false;
            }

            KeywordTooltipCardView card = ResolveOrCreateHoveredKeywordCard();
            if (card == null)
            {
                return false;
            }

            _activeHoveredKeywordTokenText = token.Text;
            card.SetNonInteractiveTooltipMode(true);
            card.BindToken(token, parser);
            CancelPendingHide();

            RectTransform cardRect = card.transform as RectTransform;
            if (cardRect != null)
            {
                BringToFront();

                if (cardRect.parent != null && cardRect.parent.GetComponent<LayoutGroup>() == null)
                {
                    cardRect.SetAsLastSibling();
                }

                if (cardRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
                }

                PositionHoveredKeywordCard(cardRect, screenPosition);
            }

            return true;
        }

        /// <summary>
        /// 隐藏当前悬停效果词条的解释浮卡。
        /// </summary>
        public void HideHoveredKeywordToken()
        {
            Action resetSource = _activeKeywordLinkResetSilent;
            _activeKeywordLinkHost = null;
            _activeKeywordLinkViewport = null;
            _activeKeywordLinkResetSilent = null;
            _activeHoveredKeywordTokenText = string.Empty;
            _isPointerInHoveredKeywordPopup = false;
            resetSource?.Invoke();

            KeywordTooltipCardView card = ResolveExistingHoveredKeywordCard();
            if (card != null)
            {
                card.Hide();
            }
        }

        /// <summary>
        /// 立即隐藏悬停主浮窗、侧边角色专有卡及动态数值解释浮卡。
        /// </summary>
        public void Hide()
        {
            EnsureInitialized();
            _isShowing = false;
            _activeRelic = null;
            _displayedRelicLore = string.Empty;
            RestoreTooltipOutlineStyle();
            ResetPointerStates();
            ResetLinkHoverRelays();
            _activeSideKeywords.Clear();
            _activeCustomSideKeywords.Clear();

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(false);
            }

            HideKeywordSideCards();
            HideHoveredKeywordToken();
        }

        public void UpdatePosition(Vector2 screenPosition)
        {
            EnsureInitialized();
            if (tooltipRect == null)
            {
                return;
            }

            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform canvasRect = _parentCanvas != null ? _parentCanvas.transform as RectTransform : null;
            if (canvasRect == null)
            {
                tooltipRect.position = screenPosition + screenOffset;
                return;
            }

            Camera cam = ResolveCanvasCamera(_parentCanvas);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPosition, cam, out Vector2 cursorLocal))
            {
                Vector2 halfCanvas = canvasRect.rect.size * 0.5f;
                Vector2 mainSize = ResolveEffectiveSize(tooltipRect, DefaultTooltipWidth, DefaultMinTooltipHeight);
                Vector2 mainPivot = tooltipRect.pivot;
                float effectiveEdge = EffectiveEdgePadding;
                float minOffset = EffectiveHoverRetentionMargin + 6f;
                float offsetX = Mathf.Max(Mathf.Abs(screenOffset.x), minOffset);
                float offsetY = Mathf.Max(Mathf.Abs(screenOffset.y), minOffset);

                float desiredLeft = cursorLocal.x + offsetX;
                if (desiredLeft + mainSize.x > halfCanvas.x - effectiveEdge)
                {
                    desiredLeft = cursorLocal.x - offsetX - mainSize.x;
                }

                float desiredTop = cursorLocal.y - offsetY;
                if (desiredTop - mainSize.y < -halfCanvas.y + effectiveEdge)
                {
                    desiredTop = cursorLocal.y + offsetY + mainSize.y;
                }

                float minLeft = -halfCanvas.x + effectiveEdge;
                float maxLeft = halfCanvas.x - effectiveEdge - mainSize.x;
                if (maxLeft >= minLeft)
                {
                    desiredLeft = Mathf.Clamp(desiredLeft, minLeft, maxLeft);
                }

                float minTop = -halfCanvas.y + effectiveEdge + mainSize.y;
                float maxTop = halfCanvas.y - effectiveEdge;
                if (maxTop >= minTop)
                {
                    desiredTop = Mathf.Clamp(desiredTop, minTop, maxTop);
                }

                Vector2 anchoredPos = new Vector2(
                    desiredLeft + mainSize.x * mainPivot.x,
                    desiredTop - mainSize.y * (1f - mainPivot.y));
                tooltipRect.anchoredPosition = anchoredPos;

                PositionKeywordCardContainer(canvasRect, halfCanvas, anchoredPos, mainSize, mainPivot);
            }
        }

        private void HandleTooltipBodyPointerEnter()
        {
            _isPointerInTooltipBody = true;
            CancelPendingHide();
        }

        private void HandleTooltipBodyPointerExit()
        {
            _isPointerInTooltipBody = false;
            EvaluateHideState();
        }

        private void HandleSideContainerPointerEnter()
        {
            _isPointerInSideContainer = true;
            CancelPendingHide();
        }

        private void HandleSideContainerPointerExit()
        {
            _isPointerInSideContainer = false;
            EvaluateHideState();
        }

        private void HandleRuntimeSideContainerPointerEnter()
        {
            _isPointerInRuntimeSideContainer = true;
            CancelPendingHide();
        }

        private void HandleRuntimeSideContainerPointerExit()
        {
            _isPointerInRuntimeSideContainer = false;
            EvaluateHideState();
        }

        private void HandleHoveredKeywordPopupPointerEnter()
        {
            _isPointerInHoveredKeywordPopup = true;
            CancelPendingHide();
        }

        private void HandleHoveredKeywordPopupPointerExit()
        {
            _isPointerInHoveredKeywordPopup = false;
            EvaluateHideState();
        }

        private void HandleTextKeywordLinkHovered(
            TMP_Text hostText,
            Action resetSourceSilent,
            string tokenText,
            Vector2 screenPosition)
        {
            if (_activeKeywordLinkResetSilent != null && _activeKeywordLinkResetSilent != resetSourceSilent)
            {
                _activeKeywordLinkResetSilent.Invoke();
            }

            _activeKeywordLinkHost = hostText;
            _activeKeywordLinkResetSilent = resetSourceSilent;
            ScrollRect hostScrollRect = hostText != null ? hostText.GetComponentInParent<ScrollRect>() : null;
            _activeKeywordLinkViewport = hostScrollRect != null ? hostScrollRect.viewport : null;

            ShowHoveredKeywordToken(tokenText, screenPosition, _activeKeywordParser);
        }

        private void HandleTextKeywordLinkExited()
        {
            HideHoveredKeywordToken();
        }

        private void EvaluateHideState()
        {
            if (!_isShowing)
            {
                return;
            }

            if (_isPointerInTrigger || IsPointerOverTooltipArea)
            {
                CancelPendingHide();
                return;
            }

            if (hideGraceDelay <= 0f)
            {
                Hide();
                return;
            }

            _pendingHide = true;
            _hideDelayRemaining = hideGraceDelay;
        }

        private void CancelPendingHide()
        {
            _pendingHide = false;
            _hideDelayRemaining = 0f;
        }

        private void ResetPointerStates()
        {
            _isPointerInTrigger = false;
            _isPointerInSelf = false;
            _isPointerInTooltipBody = false;
            _isPointerInSideContainer = false;
            _isPointerInRuntimeSideContainer = false;
            _isPointerInHoveredKeywordPopup = false;
            CancelPendingHide();
        }

        private void ResetLinkHoverRelays()
        {
            for (int i = 0; i < _linkHoverRelays.Count; i++)
            {
                _linkHoverRelays[i]?.ResetState();
            }
        }

        private void AttachAreaHoverRelay(
            RectTransform targetRect,
            bool skipIfSameAsSelf,
            Action onEnter,
            Action onExit)
        {
            if (targetRect == null)
            {
                return;
            }

            if (skipIfSameAsSelf && targetRect.gameObject == gameObject)
            {
                EnsureAreaRaycastable(targetRect, EffectiveHoverRetentionMargin);
                return;
            }

            EnsureAreaRaycastable(targetRect, EffectiveHoverRetentionMargin);

            TooltipAreaPointerRelay relay = targetRect.GetComponent<TooltipAreaPointerRelay>();
            if (relay == null)
            {
                relay = targetRect.gameObject.AddComponent<TooltipAreaPointerRelay>();
            }

            relay.Bind(onEnter, onExit);
        }

        private void AttachKeywordLinkHoverRelay(TMP_Text text)
        {
            if (text == null)
            {
                return;
            }

            text.richText = true;
            text.raycastTarget = true;
            KeywordLinkHoverRelay relay = text.GetComponent<KeywordLinkHoverRelay>();
            if (relay == null)
            {
                relay = text.gameObject.AddComponent<KeywordLinkHoverRelay>();
            }

            relay.Bind(text, ResolveActiveKeywordCatalog, HandleTextKeywordLinkHovered, HandleTextKeywordLinkExited);
            if (!_linkHoverRelays.Contains(relay))
            {
                _linkHoverRelays.Add(relay);
            }
        }

        private KeywordCatalog ResolveActiveKeywordCatalog()
        {
            return (_activeKeywordParser ?? _defaultKeywordParser).Catalog;
        }

        private void EnsureInteractiveCanvasGroups(Transform target)
        {
            Transform current = target;
            while (current != null)
            {
                CanvasGroup cg = current.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.blocksRaycasts = true;
                    cg.interactable = true;
                }

                if (current == transform)
                {
                    break;
                }

                current = current.parent;
            }
        }

        private void EnsureAreaRaycastable(RectTransform rect, float expandMargin)
        {
            if (rect == null)
            {
                return;
            }

            EnsureInteractiveCanvasGroups(rect);

            Graphic selfGraphic = rect.GetComponent<Graphic>();
            if (selfGraphic == null)
            {
                Image fallbackCatcher = rect.gameObject.AddComponent<Image>();
                fallbackCatcher.color = new Color(0f, 0f, 0f, 0f);
                selfGraphic = fallbackCatcher;
            }

            selfGraphic.raycastTarget = true;
            if (expandMargin > 0f)
            {
                selfGraphic.raycastPadding = new Vector4(-expandMargin, -expandMargin, -expandMargin, -expandMargin);
            }
        }

        private KeywordTooltipCardView ResolveExistingHoveredKeywordCard()
        {
            return hoveredKeywordPopupCard != null ? hoveredKeywordPopupCard : _runtimeHoveredKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateHoveredKeywordCard()
        {
            if (hoveredKeywordPopupCard != null)
            {
                hoveredKeywordPopupCard.SetNonInteractiveTooltipMode(true);
                return hoveredKeywordPopupCard;
            }

            if (_runtimeHoveredKeywordCard == null)
            {
                Transform parent = tooltipRect != null && tooltipRect.parent != null
                    ? tooltipRect.parent
                    : (_parentCanvas != null ? _parentCanvas.transform : transform);
                TMP_Text fontSource = skillDescriptionText != null
                    ? skillDescriptionText
                    : (titleText != null ? titleText : statsText);

                _runtimeHoveredKeywordCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSource,
                    "HoveredKeywordPopup_Runtime");
                _runtimeHoveredKeywordCard.SetNonInteractiveTooltipMode(true);
            }

            return _runtimeHoveredKeywordCard;
        }

        private void PositionHoveredKeywordCard(RectTransform cardRect, Vector2 screenPosition)
        {
            if (cardRect == null)
            {
                return;
            }

            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform parentRect = cardRect.parent as RectTransform;
            if (_isShowing && IsVisible && tooltipRect != null && parentRect != null && parentRect == tooltipRect.parent)
            {
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 mainPos = tooltipRect.anchoredPosition;
                Vector2 mainSize = ResolveEffectiveSize(tooltipRect, DefaultTooltipWidth, DefaultMinTooltipHeight);
                Vector2 mainPivot = tooltipRect.pivot;
                Vector2 cardSize = ResolveEffectiveSize(
                    cardRect,
                    KeywordTooltipCardView.DefaultCardWidth,
                    KeywordTooltipCardView.DefaultMinCardHeight);
                Vector2 cardPivot = cardRect.pivot;
                float effectiveGap = EffectiveKeywordCardGap;
                float effectiveEdge = EffectiveEdgePadding;

                float mainLeft = mainPos.x - mainSize.x * mainPivot.x;
                float mainRight = mainLeft + mainSize.x;
                float mainTop = mainPos.y + mainSize.y * (1f - mainPivot.y);

                float rightCandidateLeft = mainRight + effectiveGap;
                bool fitsRight = (rightCandidateLeft + cardSize.x) <= (halfParent.x - effectiveEdge);
                float leftCandidateLeft = mainLeft - effectiveGap - cardSize.x;
                bool fitsLeft = leftCandidateLeft >= (-halfParent.x + effectiveEdge);

                bool placeOnRight = fitsRight || !fitsLeft;
                float chosenLeft = placeOnRight ? rightCandidateLeft : leftCandidateLeft;
                float chosenTop = mainTop;

                if (_hasVisibleKeywordCards && placeOnRight == _sideCardsPlacedOnRight)
                {
                    float stackedTop = _sideCardsBottomY - 12f;
                    if (stackedTop - cardSize.y >= -halfParent.y + effectiveEdge)
                    {
                        chosenTop = stackedTop;
                    }
                    else if (placeOnRight && fitsLeft)
                    {
                        chosenLeft = leftCandidateLeft;
                    }
                    else if (!placeOnRight && fitsRight)
                    {
                        chosenLeft = rightCandidateLeft;
                    }
                }

                float minLeft = -halfParent.x + effectiveEdge;
                float maxLeft = halfParent.x - effectiveEdge - cardSize.x;
                if (maxLeft >= minLeft)
                {
                    chosenLeft = Mathf.Clamp(chosenLeft, minLeft, maxLeft);
                }

                float minTop = -halfParent.y + effectiveEdge + cardSize.y;
                float maxTop = halfParent.y - effectiveEdge;
                if (maxTop >= minTop)
                {
                    chosenTop = Mathf.Clamp(chosenTop, minTop, maxTop);
                }

                float anchoredX = chosenLeft + cardSize.x * cardPivot.x;
                float anchoredY = chosenTop - cardSize.y * (1f - cardPivot.y);
                cardRect.anchoredPosition = new Vector2(anchoredX, anchoredY);
                return;
            }

            PositionStandaloneRect(cardRect, screenPosition);
        }

        private void PositionStandaloneRect(RectTransform targetRect, Vector2 screenPosition)
        {
            if (targetRect == null)
            {
                return;
            }

            Vector2 targetPos = screenPosition + new Vector2(22f, -22f);
            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform parentRect = targetRect.parent as RectTransform;
            if (parentRect == null)
            {
                targetRect.position = targetPos;
                return;
            }

            Camera cam = ResolveCanvasCamera(_parentCanvas);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, targetPos, cam, out Vector2 localPoint))
            {
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 size = targetRect.rect.size;
                Vector2 pivot = targetRect.pivot;
                float effectiveEdge = EffectiveEdgePadding;

                float minX = -halfParent.x + effectiveEdge + size.x * pivot.x;
                float maxX = halfParent.x - effectiveEdge - size.x * (1f - pivot.x);
                float minY = -halfParent.y + effectiveEdge + size.y * pivot.y;
                float maxY = halfParent.y - effectiveEdge - size.y * (1f - pivot.y);

                if (maxX >= minX)
                {
                    localPoint.x = Mathf.Clamp(localPoint.x, minX, maxX);
                }

                if (maxY >= minY)
                {
                    localPoint.y = Mathf.Clamp(localPoint.y, minY, maxY);
                }

                targetRect.anchoredPosition = localPoint;
            }
        }

        private bool IsScreenPointInExpandedRect(RectTransform rect, Vector2 screenPosition, float margin)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy)
            {
                return false;
            }

            Rect bounds = rect.rect;
            if (bounds.width <= 0f || bounds.height <= 0f)
            {
                return false;
            }

            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            Camera cam = ResolveCanvasCamera(_parentCanvas);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screenPosition, cam, out Vector2 localPoint))
            {
                return false;
            }

            return localPoint.x >= bounds.xMin - margin
                && localPoint.x <= bounds.xMax + margin
                && localPoint.y >= bounds.yMin - margin
                && localPoint.y <= bounds.yMax + margin;
        }

        private static Vector2 ResolveEffectiveSize(RectTransform rect, float fallbackWidth, float fallbackHeight)
        {
            if (rect == null)
            {
                return new Vector2(fallbackWidth, fallbackHeight);
            }

            Vector2 size = rect.rect.size;
            if (size.x <= 0f)
            {
                size.x = rect.sizeDelta.x > 0f ? rect.sizeDelta.x : fallbackWidth;
            }

            if (size.y <= 0f)
            {
                size.y = rect.sizeDelta.y > 0f ? rect.sizeDelta.y : fallbackHeight;
            }

            return size;
        }

        private static Camera ResolveCanvasCamera(Canvas canvas)
        {
            if (canvas == null)
            {
                return null;
            }

            Canvas rootCanvas = canvas.rootCanvas != null ? canvas.rootCanvas : canvas;
            return rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        }

        private static string FormatTextWithKeywordLinks(string text, KeywordTextParser parser)
        {
            if (string.IsNullOrEmpty(text) || parser == null)
            {
                return text ?? string.Empty;
            }

            if (text.IndexOf(KeywordTextParser.TokenOpenBracket) < 0)
            {
                return text;
            }

            KeywordParseResult parsed = parser.Parse(text, 0);
            return KeywordTooltipCardView.FormatRichText(parsed);
        }

        private static readonly string[] ConceptTermsForStatsLine =
        {
            "七元法则",
            "星频",
            "星律",
            "星御",
            "共振"
        };

        /// <summary>
        /// 为悬停属性行补全【星御】/【星频】/【星律】/【七元法则】/【共振】概念词条链接（不修改 BuildUnitStatsLine 纯文本签名）。
        /// </summary>
        private static string FormatStatsLineWithKeywordLinks(string text, KeywordTextParser parser)
        {
            if (string.IsNullOrEmpty(text) || parser == null)
            {
                return text ?? string.Empty;
            }

            string promoted = PromoteBareConceptTerms(text);
            return FormatTextWithKeywordLinks(promoted, parser);
        }

        private static string PromoteBareConceptTerms(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            string result = text;
            for (int i = 0; i < ConceptTermsForStatsLine.Length; i++)
            {
                string term = ConceptTermsForStatsLine[i];
                if (result.IndexOf(term, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                var sb = new StringBuilder(result.Length + 8);
                int idx = 0;
                while (idx < result.Length)
                {
                    int found = result.IndexOf(term, idx, StringComparison.Ordinal);
                    if (found < 0)
                    {
                        sb.Append(result, idx, result.Length - idx);
                        break;
                    }

                    sb.Append(result, idx, found - idx);
                    bool alreadyBracketed = found > 0
                        && result[found - 1] == KeywordTextParser.TokenOpenBracket
                        && (found + term.Length) < result.Length
                        && result[found + term.Length] == KeywordTextParser.TokenCloseBracket;

                    if (alreadyBracketed)
                    {
                        sb.Append(term);
                    }
                    else
                    {
                        sb.Append(KeywordTextParser.TokenOpenBracket)
                          .Append(term)
                          .Append(KeywordTextParser.TokenCloseBracket);
                    }

                    idx = found + term.Length;
                }

                result = sb.ToString();
            }

            return result;
        }

        internal static bool IsUltimateImplemented(CharacterProfile profile)
        {
            return profile != null
                && profile.UltimateEffects != null
                && profile.UltimateEffects.Count > 0;
        }

        private static string FormatUltimateDescription(
            CharacterProfile profile,
            KeywordParseResult ultimateParseResult)
        {
            if (profile == null || ultimateParseResult == null)
            {
                return string.Empty;
            }

            string formatted = KeywordTooltipCardView.FormatRichText(ultimateParseResult, profile.CustomKeywords);
            if (IsUltimateImplemented(profile))
            {
                return formatted;
            }

            if (!string.IsNullOrEmpty(profile.UltimateDescription)
                && profile.UltimateDescription.IndexOf("待实装", StringComparison.Ordinal) >= 0)
            {
                return formatted;
            }

            return string.IsNullOrEmpty(formatted)
                ? "（大招·待实装）"
                : $"{formatted}（大招·待实装）";
        }

        private IReadOnlyList<KeywordDefinition> CollectExclusiveSideKeywords(
            KeywordParseResult basicParseResult,
            KeywordParseResult passiveParseResult,
            KeywordParseResult ultimateParseResult,
            IReadOnlyList<string> buffLines,
            KeywordTextParser parser)
        {
            var collected = new List<KeywordDefinition>(MaxVisibleKeywordCards);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // T15.6 收口：跳过通用职业被动，仅展示角色专属词条（ShouldShowAsAutoSideCard）
            AppendExclusiveKeywords(passiveParseResult, seen, collected);
            AppendExclusiveKeywords(basicParseResult, seen, collected);
            AppendExclusiveKeywords(ultimateParseResult, seen, collected);

            if (buffLines != null && collected.Count < MaxVisibleKeywordCards)
            {
                for (int i = 0; i < buffLines.Count && collected.Count < MaxVisibleKeywordCards; i++)
                {
                    if (string.IsNullOrWhiteSpace(buffLines[i]))
                    {
                        continue;
                    }

                    KeywordParseResult parsedLine = parser.Parse(buffLines[i]);
                    AppendExclusiveKeywords(parsedLine, seen, collected);
                }
            }

            return collected;
        }

        private static void AppendExclusiveKeywords(
            KeywordParseResult parseResult,
            HashSet<string> seen,
            List<KeywordDefinition> collected)
        {
            if (parseResult == null || collected.Count >= MaxVisibleKeywordCards)
            {
                return;
            }

            IReadOnlyList<KeywordDefinition> expanded = parseResult.ExpandedKeywords;
            for (int i = 0; i < expanded.Count && collected.Count < MaxVisibleKeywordCards; i++)
            {
                KeywordDefinition def = expanded[i];
                if (ShouldShowAsAutoSideCard(def) && seen.Add(def.Id))
                {
                    collected.Add(def);
                }
            }
        }

        private int BindSideCards(
            IReadOnlyList<KeywordDefinition> exclusiveKeywords,
            IReadOnlyList<CharacterCustomKeyword> customKeywords,
            KeywordTextParser parser)
        {
            HideKeywordSideCards();
            _activeSideKeywords.Clear();
            _activeCustomSideKeywords.Clear();

            if (customKeywords != null)
            {
                for (int i = 0; i < customKeywords.Count; i++)
                {
                    if (customKeywords[i] != null)
                    {
                        _activeCustomSideKeywords.Add(customKeywords[i]);
                    }
                }
            }

            if (exclusiveKeywords != null)
            {
                int copyCount = Mathf.Min(MaxVisibleKeywordCards, exclusiveKeywords.Count);
                for (int i = 0; i < copyCount; i++)
                {
                    if (ShouldShowAsAutoSideCard(exclusiveKeywords[i]))
                    {
                        _activeSideKeywords.Add(exclusiveKeywords[i]);
                    }
                }
            }

            int totalDesired = _activeCustomSideKeywords.Count + _activeSideKeywords.Count;
            if (totalDesired == 0)
            {
                return 0;
            }

            // 若仅有旧全局专属词条且未预连线侧边卡槽，沿用原有 inline fallback 行为；
            // 若存在角色专有词条（T23.2），即使场景未预连线侧边容器也自动创建运行时右侧解释卡容器。
            bool hasCustomKeywords = _activeCustomSideKeywords.Count > 0;
            bool hasPrewiredSideContainer = keywordCardContainerRect != null
                && (tooltipRect == null || keywordCardContainerRect.parent == tooltipRect.parent);
            bool hasPrewiredSideCards = keywordCardViews != null && keywordCardViews.Length > 0;

            if (!hasCustomKeywords && !hasPrewiredSideCards)
            {
                return 0;
            }

            RectTransform targetContainer = hasPrewiredSideContainer
                ? keywordCardContainerRect
                : ResolveOrCreateRuntimeSideContainer();

            if (targetContainer == null)
            {
                return 0;
            }

            int boundCount = 0;
            int prewiredIndex = 0;
            int runtimePoolIndex = 0;
            bool canReusePrewired = hasPrewiredSideContainer && hasPrewiredSideCards;

            // 1) 优先纵向排布角色自带专有词条卡
            for (int i = 0; i < _activeCustomSideKeywords.Count; i++)
            {
                KeywordTooltipCardView card = AcquireSideCard(
                    targetContainer,
                    canReusePrewired,
                    ref prewiredIndex,
                    ref runtimePoolIndex);
                if (card == null)
                {
                    continue;
                }

                card.BindCustomKeyword(_activeCustomSideKeywords[i], parser);
                EnsureAreaRaycastable(card.transform as RectTransform, 10f);
                AttachKeywordLinkHoverRelay(card.DescriptionText);
                boundCount++;
            }

            // 2) 其次补充旧版全局专属侧边词条卡（兼容既有行为）
            for (int i = 0; i < _activeSideKeywords.Count; i++)
            {
                KeywordTooltipCardView card = AcquireSideCard(
                    targetContainer,
                    canReusePrewired,
                    ref prewiredIndex,
                    ref runtimePoolIndex);
                if (card == null)
                {
                    continue;
                }

                card.Bind(_activeSideKeywords[i], parser);
                EnsureAreaRaycastable(card.transform as RectTransform, 10f);
                AttachKeywordLinkHoverRelay(card.DescriptionText);
                boundCount++;
            }

            _hasVisibleKeywordCards = boundCount > 0;
            _activeSideContainerRect = _hasVisibleKeywordCards ? targetContainer : null;

            if (_hasVisibleKeywordCards)
            {
                targetContainer.gameObject.SetActive(true);
                EnsureAreaRaycastable(targetContainer, EffectiveHoverRetentionMargin);
                if (targetContainer.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(targetContainer);
                }

                BringToFront();
            }

            return boundCount;
        }

        private KeywordTooltipCardView AcquireSideCard(
            RectTransform container,
            bool canReusePrewired,
            ref int prewiredIndex,
            ref int runtimePoolIndex)
        {
            if (canReusePrewired && keywordCardViews != null)
            {
                while (prewiredIndex < keywordCardViews.Length)
                {
                    KeywordTooltipCardView prewired = keywordCardViews[prewiredIndex++];
                    if (prewired != null)
                    {
                        return prewired;
                    }
                }
            }

            while (runtimePoolIndex < _runtimeSideCardPool.Count)
            {
                KeywordTooltipCardView pooled = _runtimeSideCardPool[runtimePoolIndex++];
                if (pooled != null)
                {
                    if (pooled.transform.parent != container)
                    {
                        pooled.transform.SetParent(container, false);
                    }

                    return pooled;
                }
            }

            TMP_Text fontSource = skillDescriptionText != null
                ? skillDescriptionText
                : (titleText != null ? titleText : statsText);

            KeywordTooltipCardView created = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                container,
                fontSource,
                $"CustomKeywordSideCard_{_runtimeSideCardPool.Count + 1}");

            _runtimeSideCardPool.Add(created);
            runtimePoolIndex = _runtimeSideCardPool.Count;
            return created;
        }

        private RectTransform ResolveOrCreateRuntimeSideContainer()
        {
            if (_runtimeCustomCardContainer != null)
            {
                return _runtimeCustomCardContainer;
            }

            Transform parent = tooltipRect != null && tooltipRect.parent != null
                ? tooltipRect.parent
                : (_parentCanvas != null ? _parentCanvas.transform : transform.parent);
            if (parent == null)
            {
                parent = transform;
            }

            var containerGo = new GameObject(
                "CustomKeywordSideContainer_Runtime",
                typeof(RectTransform),
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter));
            containerGo.transform.SetParent(parent, false);

            RectTransform rect = containerGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(KeywordTooltipCardView.DefaultCardWidth, 0f);

            VerticalLayoutGroup vlg = containerGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter fitter = containerGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            AttachAreaHoverRelay(
                rect,
                skipIfSameAsSelf: false,
                onEnter: HandleRuntimeSideContainerPointerEnter,
                onExit: HandleRuntimeSideContainerPointerExit);

            containerGo.SetActive(false);
            _runtimeCustomCardContainer = rect;
            return _runtimeCustomCardContainer;
        }

        private void BringToFront()
        {
            if (transform.parent != null && transform.parent.GetComponent<LayoutGroup>() == null)
            {
                transform.SetAsLastSibling();
            }

            if (tooltipRect != null && tooltipRect.parent != null
                && tooltipRect.parent.GetComponent<LayoutGroup>() == null)
            {
                tooltipRect.SetAsLastSibling();
            }

            if (keywordCardContainerRect != null && keywordCardContainerRect.parent != null
                && keywordCardContainerRect.parent.GetComponent<LayoutGroup>() == null)
            {
                keywordCardContainerRect.SetAsLastSibling();
            }

            if (_runtimeCustomCardContainer != null && _runtimeCustomCardContainer.parent != null
                && _runtimeCustomCardContainer.parent.GetComponent<LayoutGroup>() == null)
            {
                _runtimeCustomCardContainer.SetAsLastSibling();
            }

            KeywordTooltipCardView hoveredCard = ResolveExistingHoveredKeywordCard();
            if (hoveredCard != null && hoveredCard.IsVisible && hoveredCard.transform.parent != null
                && hoveredCard.transform.parent.GetComponent<LayoutGroup>() == null)
            {
                hoveredCard.transform.SetAsLastSibling();
            }
        }

        private void ApplyTooltipReadabilityStyle()
        {
            ApplyTooltipTextStyle(titleText, DefaultTitleFontSize, 4f);
            ApplyTooltipTextStyle(statsText, DefaultBodyFontSize, DefaultLineSpacing);
            ApplyTooltipTextStyle(skillNameText, DefaultSectionHeaderFontSize, 4f);
            ApplyTooltipTextStyle(skillDescriptionText, DefaultBodyFontSize, DefaultLineSpacing);
            ApplyTooltipTextStyle(passiveNameText, DefaultSectionHeaderFontSize, 4f);
            ApplyTooltipTextStyle(passiveDescriptionText, DefaultBodyFontSize, DefaultLineSpacing);
            ApplyTooltipTextStyle(ultimateNameText, DefaultSectionHeaderFontSize, 4f);
            ApplyTooltipTextStyle(ultimateDescriptionText, DefaultBodyFontSize, DefaultLineSpacing);
            ApplyTooltipTextStyle(buffListText, DefaultBodyFontSize, DefaultLineSpacing);

            if (keywordCardContainerRect != null)
            {
                VerticalLayoutGroup sideLayout = keywordCardContainerRect.GetComponent<VerticalLayoutGroup>();
                if (sideLayout != null)
                {
                    sideLayout.spacing = Mathf.Max(sideLayout.spacing, 12f);
                }
            }
        }

        private static void ApplyTooltipTextStyle(TMP_Text tmp, float minFontSize, float lineSpacingFloor)
        {
            if (tmp == null)
            {
                return;
            }

            if (tmp.fontSize < minFontSize)
            {
                tmp.fontSize = minFontSize;
            }

            if (tmp.enableAutoSizing)
            {
                if (tmp.fontSizeMax < minFontSize)
                {
                    tmp.fontSizeMax = minFontSize;
                }

                if (tmp.fontSizeMin < minFontSize * 0.85f)
                {
                    tmp.fontSizeMin = minFontSize * 0.85f;
                }
            }

            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Overflow;
            if (tmp.lineSpacing < lineSpacingFloor)
            {
                tmp.lineSpacing = lineSpacingFloor;
            }
        }

        private void ForceRebuildTooltipLayout()
        {
            if (tooltipRect == null)
            {
                return;
            }

            ApplyTooltipReadabilityStyle();

            float targetWidth = Mathf.Max(tooltipRect.sizeDelta.x, DefaultTooltipWidth);
            LayoutGroup layout = tooltipRect.GetComponent<LayoutGroup>();

            if (layout != null)
            {
                if (layout is VerticalLayoutGroup vlg)
                {
                    int hPad = Mathf.RoundToInt(DefaultHorizontalPadding);
                    int tPad = Mathf.RoundToInt(DefaultTopPadding);
                    int bPad = Mathf.RoundToInt(DefaultBottomPadding);
                    vlg.padding.left = Mathf.Max(vlg.padding.left, hPad);
                    vlg.padding.right = Mathf.Max(vlg.padding.right, hPad);
                    vlg.padding.top = Mathf.Max(vlg.padding.top, tPad);
                    vlg.padding.bottom = Mathf.Max(vlg.padding.bottom, bPad);
                    vlg.spacing = Mathf.Max(vlg.spacing, DefaultSectionSpacing);
                }

                tooltipRect.sizeDelta = new Vector2(targetWidth, tooltipRect.sizeDelta.y);
                if (tooltipRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(tooltipRect);
                }
            }
            else
            {
                float innerWidth = Mathf.Max(240f, targetWidth - DefaultHorizontalPadding * 2f);
                float cursorY = DefaultTopPadding;
                bool hasPlacedAny = false;

                PlaceTooltipSection(titleText, innerWidth, 38f, 0f, ref cursorY, ref hasPlacedAny);
                PlaceTooltipSection(statsText, innerWidth, 32f, DefaultSectionSpacing, ref cursorY, ref hasPlacedAny);
                PlaceTooltipSection(skillNameText, innerWidth, 32f, DefaultSectionSpacing, ref cursorY, ref hasPlacedAny);
                PlaceTooltipSection(
                    skillDescriptionText,
                    innerWidth,
                    36f,
                    IsSectionActive(skillNameText) ? DefaultSubItemSpacing : DefaultSectionSpacing,
                    ref cursorY,
                    ref hasPlacedAny);
                PlaceTooltipSection(passiveNameText, innerWidth, 32f, DefaultSectionSpacing, ref cursorY, ref hasPlacedAny);
                PlaceTooltipSection(
                    passiveDescriptionText,
                    innerWidth,
                    36f,
                    IsSectionActive(passiveNameText) ? DefaultSubItemSpacing : DefaultSectionSpacing,
                    ref cursorY,
                    ref hasPlacedAny);
                PlaceTooltipSection(ultimateNameText, innerWidth, 32f, DefaultSectionSpacing, ref cursorY, ref hasPlacedAny);
                PlaceTooltipSection(
                    ultimateDescriptionText,
                    innerWidth,
                    36f,
                    IsSectionActive(ultimateNameText) ? DefaultSubItemSpacing : DefaultSectionSpacing,
                    ref cursorY,
                    ref hasPlacedAny);
                PlaceTooltipSection(buffListText, innerWidth, 32f, DefaultSectionSpacing, ref cursorY, ref hasPlacedAny);

                float totalHeight = Mathf.Max(DefaultMinTooltipHeight, cursorY + DefaultBottomPadding);
                tooltipRect.sizeDelta = new Vector2(targetWidth, totalHeight);
            }

            RefreshActiveTextMeshes();
        }

        private static bool IsSectionActive(TMP_Text tmp)
        {
            return tmp != null && tmp.gameObject.activeSelf && !string.IsNullOrEmpty(tmp.text);
        }

        private static void PlaceTooltipSection(
            TMP_Text tmp,
            float innerWidth,
            float minHeight,
            float gapBefore,
            ref float cursorY,
            ref bool hasPlacedAny)
        {
            if (!IsSectionActive(tmp))
            {
                return;
            }

            if (hasPlacedAny && gapBefore > 0f)
            {
                cursorY += gapBefore;
            }

            Vector2 preferred = tmp.GetPreferredValues(tmp.text ?? string.Empty, innerWidth, 0f);
            float height = Mathf.Max(minHeight, preferred.y > 0f ? Mathf.Ceil(preferred.y) + 6f : minHeight);

            RectTransform rect = tmp.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(DefaultHorizontalPadding, -cursorY);
            rect.sizeDelta = new Vector2(innerWidth, height);

            cursorY += height;
            hasPlacedAny = true;
        }

        private void RefreshActiveTextMeshes()
        {
            RefreshTextMeshIfActive(titleText);
            RefreshTextMeshIfActive(statsText);
            RefreshTextMeshIfActive(skillNameText);
            RefreshTextMeshIfActive(skillDescriptionText);
            RefreshTextMeshIfActive(passiveNameText);
            RefreshTextMeshIfActive(passiveDescriptionText);
            RefreshTextMeshIfActive(ultimateNameText);
            RefreshTextMeshIfActive(ultimateDescriptionText);
            RefreshTextMeshIfActive(buffListText);
        }

        private static void RefreshTextMeshIfActive(TMP_Text tmp)
        {
            if (tmp != null && tmp.gameObject.activeInHierarchy)
            {
                tmp.ForceMeshUpdate();
            }
        }

        private static string BuildInlineKeywordFallbackText(
            IReadOnlyList<KeywordDefinition> keywords,
            KeywordTextParser parser)
        {
            if (keywords == null || keywords.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < keywords.Count; i++)
            {
                KeywordDefinition def = keywords[i];
                if (!ShouldShowAsAutoSideCard(def))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                string colorHex = KeywordTooltipCardView.GetCategoryColorHex(def.Category);
                string categoryName = KeywordCatalog.FormatCategoryName(def.Category);
                KeywordParseResult parsedDesc = parser.Parse(def.ShortDescription, 0);
                sb.Append("> <color=").Append(colorHex).Append("><b>【")
                    .Append(def.DisplayName).Append("】</b></color> [")
                    .Append(categoryName).Append("] ")
                    .Append(KeywordTooltipCardView.FormatRichText(parsedDesc));
            }

            return sb.ToString();
        }

        private void HideKeywordSideCards()
        {
            _hasVisibleKeywordCards = false;
            _isPointerInSideContainer = false;
            _isPointerInRuntimeSideContainer = false;
            _activeSideContainerRect = null;

            if (keywordCardViews != null)
            {
                for (int i = 0; i < keywordCardViews.Length; i++)
                {
                    keywordCardViews[i]?.Hide();
                }
            }

            for (int i = 0; i < _runtimeSideCardPool.Count; i++)
            {
                _runtimeSideCardPool[i]?.Hide();
            }

            if (keywordCardContainerRect != null)
            {
                keywordCardContainerRect.gameObject.SetActive(false);
            }

            if (_runtimeCustomCardContainer != null)
            {
                _runtimeCustomCardContainer.gameObject.SetActive(false);
            }
        }

        private void PositionKeywordCardContainer(
            RectTransform canvasRect,
            Vector2 halfCanvas,
            Vector2 mainAnchoredPos,
            Vector2 mainSize,
            Vector2 mainPivot)
        {
            RectTransform sideContainer = _activeSideContainerRect != null
                ? _activeSideContainerRect
                : keywordCardContainerRect;

            if (!_hasVisibleKeywordCards || sideContainer == null)
            {
                return;
            }

            if (sideContainer.parent != tooltipRect.parent)
            {
                return;
            }

            if (sideContainer.gameObject.activeInHierarchy)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(sideContainer);
            }

            Vector2 sideSize = ResolveEffectiveSize(
                sideContainer,
                KeywordTooltipCardView.DefaultCardWidth,
                KeywordTooltipCardView.DefaultMinCardHeight);
            Vector2 sidePivot = sideContainer.pivot;
            float effectiveGap = EffectiveKeywordCardGap;
            float effectiveEdge = EffectiveEdgePadding;

            float mainLeft = mainAnchoredPos.x - mainSize.x * mainPivot.x;
            float mainRight = mainLeft + mainSize.x;
            float mainTop = mainAnchoredPos.y + mainSize.y * (1f - mainPivot.y);

            float rightCandidateLeft = mainRight + effectiveGap;
            bool fitsRight = (rightCandidateLeft + sideSize.x) <= (halfCanvas.x - effectiveEdge);

            float leftCandidateLeft = mainLeft - effectiveGap - sideSize.x;
            float chosenLeft = fitsRight ? rightCandidateLeft : leftCandidateLeft;

            float minLeft = -halfCanvas.x + effectiveEdge;
            float maxLeft = halfCanvas.x - effectiveEdge - sideSize.x;
            if (maxLeft >= minLeft)
            {
                chosenLeft = Mathf.Clamp(chosenLeft, minLeft, maxLeft);
            }

            float chosenTop = mainTop;
            float minTop = -halfCanvas.y + effectiveEdge + sideSize.y;
            float maxTop = halfCanvas.y - effectiveEdge;
            if (maxTop >= minTop)
            {
                chosenTop = Mathf.Clamp(chosenTop, minTop, maxTop);
            }

            _sideCardsPlacedOnRight = fitsRight;
            _sideCardsBottomY = chosenTop - sideSize.y;

            float anchoredX = chosenLeft + sideSize.x * sidePivot.x;
            float anchoredY = chosenTop - sideSize.y * (1f - sidePivot.y);
            sideContainer.anchoredPosition = new Vector2(anchoredX, anchoredY);
        }
    }
}
