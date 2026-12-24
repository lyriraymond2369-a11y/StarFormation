using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 悬停角色/技能单格浮动窗（Hover Tooltip，T15.5 交互重构）：
    /// 1) 出现时定位一次，取消跟随鼠标移动；
    /// 2) 鼠标从触发源移入主浮窗或侧边卡区域时保持显示（IPointerEnterHandler / IPointerExitHandler + 延迟/双区域检测），
    ///    仅当同时离开触发源与所有解释框区域后才隐藏；
    /// 3) 收口触发条件：不平铺基础通用解释；仅角色专有效果（IsCharacterExclusive）在侧边卡展示，
    ///    仅当鼠标悬停到文本中的 【效果名-数值】 令牌时弹出对应的动态数值解释浮卡。
    /// </summary>
    public sealed class UnitHoverTooltipView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public const int MaxVisibleKeywordCards = 3;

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

        private sealed class KeywordLinkHoverRelay : MonoBehaviour, IPointerMoveHandler, IPointerExitHandler
        {
            private TMP_Text _targetText;
            private Action<string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _currentTokenText;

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
                _currentTokenText = null;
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
                    string linkId = linkInfo.GetLinkID();
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkId, out string tokenText))
                    {
                        if (!StringComparer.Ordinal.Equals(_currentTokenText, tokenText))
                        {
                            _currentTokenText = tokenText;
                            _onLinkHovered?.Invoke(tokenText, eventData.position);
                        }

                        return;
                    }
                }

                if (_currentTokenText != null)
                {
                    _currentTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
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

        [Header("T15.5 Hover Retention & Numeric Keyword Popup (Optional)")]
        [SerializeField, Min(0f)] private float hideGraceDelay = 0.18f;
        [SerializeField] private KeywordTooltipCardView hoveredKeywordPopupCard;

        [Header("Positioning")]
        [SerializeField] private Vector2 screenOffset = new Vector2(24f, -24f);
        [SerializeField] private float edgePadding = 16f;
        [SerializeField] private float keywordCardGap = 12f;

        private Canvas _parentCanvas;
        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private readonly List<KeywordDefinition> _activeSideKeywords = new List<KeywordDefinition>(MaxVisibleKeywordCards);
        private readonly List<KeywordLinkHoverRelay> _linkHoverRelays = new List<KeywordLinkHoverRelay>();

        private KeywordTextParser _activeKeywordParser;
        private KeywordTooltipCardView _runtimeHoveredKeywordCard;
        private string _activeHoveredKeywordTokenText = string.Empty;
        private bool _hasVisibleKeywordCards;
        private bool _initialized;
        private bool _isShowing;

        // 双区域悬停保持状态（触发源 + 主浮窗/侧边卡/动态数值解释浮卡）
        private bool _isPointerInTrigger;
        private bool _isPointerInSelf;
        private bool _isPointerInTooltipBody;
        private bool _isPointerInSideContainer;
        private bool _isPointerInHoveredKeywordPopup;
        private bool _pendingHide;
        private float _hideDelayRemaining;

        /// <summary>浮窗当前是否处于显示状态。</summary>
        public bool IsVisible => tooltipRoot != null ? tooltipRoot.activeSelf : gameObject.activeSelf;

        /// <summary>当前展示的侧边角色专有词条列表（只读）。</summary>
        public IReadOnlyList<KeywordDefinition> ActiveSideKeywords => _activeSideKeywords;

        /// <summary>指针当前是否位于触发源区域内。</summary>
        public bool IsPointerInTrigger => _isPointerInTrigger;

        /// <summary>指针当前是否位于主浮窗、侧边卡或数值解释浮卡任意区域内。</summary>
        public bool IsPointerOverTooltipArea =>
            _isPointerInSelf
            || _isPointerInTooltipBody
            || _isPointerInSideContainer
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
            if (_pendingHide)
            {
                TickHideDelay(Time.unscaledDeltaTime);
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
                AttachAreaHoverRelay(
                    hoveredKeywordPopupCard.transform as RectTransform,
                    skipIfSameAsSelf: true,
                    onEnter: HandleHoveredKeywordPopupPointerEnter,
                    onExit: HandleHoveredKeywordPopupPointerExit);
            }

            AttachKeywordLinkHoverRelay(skillDescriptionText);
            AttachKeywordLinkHoverRelay(passiveDescriptionText);
            AttachKeywordLinkHoverRelay(ultimateDescriptionText);
            AttachKeywordLinkHoverRelay(statsText);
            AttachKeywordLinkHoverRelay(buffListText);

            if (keywordCardViews != null)
            {
                for (int i = 0; i < keywordCardViews.Length; i++)
                {
                    if (keywordCardViews[i] != null)
                    {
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
            _isShowing = true;
            _isPointerInTrigger = true;
            CancelPendingHide();
            HideHoveredKeywordToken();
            ResetLinkHoverRelays();

            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;
            _activeKeywordParser = parser;

            if (titleText != null)
            {
                if (!string.IsNullOrWhiteSpace(title))
                {
                    titleText.text = title;
                }
                else if (profile != null)
                {
                    titleText.text = $"{profile.DisplayName} · {profile.Title}";
                }
                else
                {
                    titleText.text = string.Empty;
                }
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

            string highlightedBasicDesc = basicParseResult != null
                ? KeywordTooltipCardView.FormatRichText(basicParseResult)
                : string.Empty;
            string highlightedPassiveDesc = passiveParseResult != null
                ? KeywordTooltipCardView.FormatRichText(passiveParseResult)
                : string.Empty;
            string highlightedUltimateDesc = FormatUltimateDescription(profile, ultimateParseResult);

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
                    passiveNameText.text = hasPassive
                        ? $"> 被动：{(string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName)}"
                        : string.Empty;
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
                    skillNameText.text = hasBasic ? $"> 普攻：{profile.BasicAttackName}" : string.Empty;
                }

                if (skillDescriptionText != null)
                {
                    string combinedBasicAndPassive = highlightedBasicDesc;
                    if (!hasDedicatedPassiveFields && hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                    {
                        string passiveLabel = string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName;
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
                    ultimateNameText.text = hasUltimate ? $"> 大招：{profile.UltimateName}（大招·待实装）" : string.Empty;
                }

                if (ultimateDescriptionText != null)
                {
                    bool hasUltimateDesc = !string.IsNullOrWhiteSpace(highlightedUltimateDesc);
                    ultimateDescriptionText.gameObject.SetActive(hasUltimateDesc);
                    ultimateDescriptionText.text = highlightedUltimateDesc;
                }
            }
            else
            {
                if (skillNameText != null)
                {
                    bool hasProfile = profile != null;
                    skillNameText.gameObject.SetActive(hasProfile);
                    skillNameText.text = hasProfile
                        ? $"> 普攻：{profile.BasicAttackName} | > 大招：{profile.UltimateName}"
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
                            .AppendLine(highlightedBasicDesc);
                        if (!hasDedicatedPassiveFields && hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                        {
                            string passiveLabel = string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName;
                            mergedSkillSb.Append("> 被动（").Append(passiveLabel).Append("）：")
                                .AppendLine(highlightedPassiveDesc);
                        }

                        mergedSkillSb.Append("> 大招（").Append(profile.UltimateName).Append("）：")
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
                        statsSb.AppendLine(statsLine);
                    }

                    statsSb.Append("> 普攻（").Append(profile.BasicAttackName).Append("）：")
                        .AppendLine(highlightedBasicDesc);
                    if (hasPassive && !string.IsNullOrWhiteSpace(highlightedPassiveDesc))
                    {
                        string passiveLabel = string.IsNullOrWhiteSpace(profile.PassiveName) ? "职业被动" : profile.PassiveName;
                        statsSb.Append("> 被动（").Append(passiveLabel).Append("）：")
                            .AppendLine(highlightedPassiveDesc);
                    }

                    statsSb.Append("> 大招（").Append(profile.UltimateName).Append("）：")
                        .Append(highlightedUltimateDesc);
                    statsText.text = statsSb.ToString();
                }
                else
                {
                    statsText.text = statsLine ?? string.Empty;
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

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            BringToFront();
            BindKeywordSideCards(sideKeywords, parser);
            ForceRebuildTooltipLayout();
            UpdatePosition(screenPosition);
        }

        /// <summary>
        /// T12.6 / T14.6 / T15.5 单技能槽悬停显示入口：
        /// 仅展示该技能标题、带链接高亮的 【效果名-数值】 描述；
        /// 不平铺基础通用词条说明，仅当该技能包含角色专有效果（IsCharacterExclusive）时展示侧边卡。
        /// 出现时定位一次，取消跟随鼠标。
        /// </summary>
        public void ShowSkillSlot(
            string skillTitle,
            string skillDescription,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            _isShowing = true;
            _isPointerInTrigger = true;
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
                titleText.text = rawTitle;
            }

            string rawDescription = skillDescription ?? string.Empty;
            KeywordParseResult parseResult = !string.IsNullOrWhiteSpace(rawDescription)
                ? parser.Parse(rawDescription)
                : null;
            string highlightedDescription = parseResult != null
                ? KeywordTooltipCardView.FormatRichText(parseResult)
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

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            BringToFront();
            int boundSideCards = BindKeywordSideCards(collected, parser);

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
        /// 悬停到文本中的 【效果名-数值】 令牌时弹出对应的动态数值解释浮卡（如 【受伤提升-40】 -> "受到的伤害提升 40%"）。
        /// 仅对带数值后缀的已收录效果令牌生效；无数值后缀或未知词条不弹出。
        /// </summary>
        public bool ShowHoveredKeywordToken(
            string tokenText,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            KeywordTextParser parser = keywordParser ?? _activeKeywordParser ?? _defaultKeywordParser;

            if (!parser.TryParseSingleToken(tokenText, out KeywordTextToken token)
                || !token.IsKeyword
                || !token.HasValueSuffix)
            {
                HideHoveredKeywordToken();
                return false;
            }

            KeywordTooltipCardView card = ResolveOrCreateHoveredKeywordCard();
            if (card == null)
            {
                return false;
            }

            _activeHoveredKeywordTokenText = token.Text;
            card.BindToken(token, parser);

            RectTransform cardRect = card.transform as RectTransform;
            if (cardRect != null)
            {
                if (cardRect.parent != null && cardRect.parent.GetComponent<LayoutGroup>() == null)
                {
                    cardRect.SetAsLastSibling();
                }

                if (cardRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
                }

                PositionStandaloneRect(cardRect, screenPosition);
            }

            return true;
        }

        /// <summary>
        /// 隐藏当前 【效果名-数值】 动态解释浮卡。
        /// </summary>
        public void HideHoveredKeywordToken()
        {
            _activeHoveredKeywordTokenText = string.Empty;
            _isPointerInHoveredKeywordPopup = false;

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
            ResetPointerStates();
            ResetLinkHoverRelays();
            _activeSideKeywords.Clear();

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

            Vector2 targetPos = screenPosition + screenOffset;

            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform canvasRect = _parentCanvas != null ? _parentCanvas.transform as RectTransform : null;
            if (canvasRect == null)
            {
                tooltipRect.position = targetPos;
                return;
            }

            Camera cam = _parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : _parentCanvas.worldCamera;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, targetPos, cam, out Vector2 localPoint))
            {
                Vector2 halfCanvas = canvasRect.rect.size * 0.5f;
                Vector2 mainSize = tooltipRect.rect.size;
                Vector2 mainPivot = tooltipRect.pivot;

                float minX = -halfCanvas.x + edgePadding + mainSize.x * mainPivot.x;
                float maxX = halfCanvas.x - edgePadding - mainSize.x * (1f - mainPivot.x);
                float minY = -halfCanvas.y + edgePadding + mainSize.y * mainPivot.y;
                float maxY = halfCanvas.y - edgePadding - mainSize.y * (1f - mainPivot.y);

                if (maxX >= minX)
                {
                    localPoint.x = Mathf.Clamp(localPoint.x, minX, maxX);
                }

                if (maxY >= minY)
                {
                    localPoint.y = Mathf.Clamp(localPoint.y, minY, maxY);
                }

                tooltipRect.anchoredPosition = localPoint;
                PositionKeywordCardContainer(canvasRect, halfCanvas, localPoint, mainSize, mainPivot);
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

        private void HandleTextKeywordLinkHovered(string tokenText, Vector2 screenPosition)
        {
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
                EnsureAreaRaycastable(targetRect);
                return;
            }

            EnsureAreaRaycastable(targetRect);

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

            text.raycastTarget = true;
            KeywordLinkHoverRelay relay = text.GetComponent<KeywordLinkHoverRelay>();
            if (relay == null)
            {
                relay = text.gameObject.AddComponent<KeywordLinkHoverRelay>();
            }

            relay.Bind(text, HandleTextKeywordLinkHovered, HandleTextKeywordLinkExited);
            if (!_linkHoverRelays.Contains(relay))
            {
                _linkHoverRelays.Add(relay);
            }
        }

        private static void EnsureAreaRaycastable(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }

            Graphic selfGraphic = rect.GetComponent<Graphic>();
            if (selfGraphic != null)
            {
                selfGraphic.raycastTarget = true;
                return;
            }

            Graphic[] children = rect.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != null && children[i].raycastTarget)
                {
                    return;
                }
            }

            Image fallbackCatcher = rect.gameObject.AddComponent<Image>();
            fallbackCatcher.color = new Color(0f, 0f, 0f, 0f);
            fallbackCatcher.raycastTarget = true;
        }

        private KeywordTooltipCardView ResolveExistingHoveredKeywordCard()
        {
            return hoveredKeywordPopupCard != null ? hoveredKeywordPopupCard : _runtimeHoveredKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateHoveredKeywordCard()
        {
            if (hoveredKeywordPopupCard != null)
            {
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

                AttachAreaHoverRelay(
                    _runtimeHoveredKeywordCard.transform as RectTransform,
                    skipIfSameAsSelf: false,
                    onEnter: HandleHoveredKeywordPopupPointerEnter,
                    onExit: HandleHoveredKeywordPopupPointerExit);
            }

            return _runtimeHoveredKeywordCard;
        }

        private void PositionStandaloneRect(RectTransform targetRect, Vector2 screenPosition)
        {
            if (targetRect == null)
            {
                return;
            }

            Vector2 targetPos = screenPosition + new Vector2(18f, -18f);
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

            Camera cam = _parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _parentCanvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, targetPos, cam, out Vector2 localPoint))
            {
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 size = targetRect.rect.size;
                Vector2 pivot = targetRect.pivot;

                float minX = -halfParent.x + edgePadding + size.x * pivot.x;
                float maxX = halfParent.x - edgePadding - size.x * (1f - pivot.x);
                float minY = -halfParent.y + edgePadding + size.y * pivot.y;
                float maxY = halfParent.y - edgePadding - size.y * (1f - pivot.y);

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

        private static string FormatUltimateDescription(
            CharacterProfile profile,
            KeywordParseResult ultimateParseResult)
        {
            if (profile == null || ultimateParseResult == null)
            {
                return string.Empty;
            }

            string formatted = KeywordTooltipCardView.FormatRichText(ultimateParseResult);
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

            // T15.5 收口：侧边卡仅展示角色专有效果（IsCharacterExclusive），不平铺基础通用效果说明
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
                if (def != null && def.IsCharacterExclusive && seen.Add(def.Id))
                {
                    collected.Add(def);
                }
            }
        }

        private int BindKeywordSideCards(IReadOnlyList<KeywordDefinition> keywords, KeywordTextParser parser)
        {
            _hasVisibleKeywordCards = false;
            _activeSideKeywords.Clear();

            if (keywords != null)
            {
                int copyCount = Mathf.Min(MaxVisibleKeywordCards, keywords.Count);
                for (int i = 0; i < copyCount; i++)
                {
                    if (keywords[i] != null && keywords[i].IsCharacterExclusive)
                    {
                        _activeSideKeywords.Add(keywords[i]);
                    }
                }
            }

            if (keywordCardViews == null || keywordCardViews.Length == 0 || _activeSideKeywords.Count == 0)
            {
                HideKeywordSideCards();
                return 0;
            }

            int limit = Mathf.Min(MaxVisibleKeywordCards, Mathf.Min(keywordCardViews.Length, _activeSideKeywords.Count));
            int boundCount = 0;

            for (int i = 0; i < keywordCardViews.Length; i++)
            {
                KeywordTooltipCardView card = keywordCardViews[i];
                if (card == null)
                {
                    continue;
                }

                if (i < limit)
                {
                    card.Bind(_activeSideKeywords[i], parser);
                    boundCount++;
                }
                else
                {
                    card.Hide();
                }
            }

            _hasVisibleKeywordCards = boundCount > 0;
            if (keywordCardContainerRect != null)
            {
                keywordCardContainerRect.gameObject.SetActive(_hasVisibleKeywordCards);
                if (_hasVisibleKeywordCards)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(keywordCardContainerRect);
                }
            }

            return boundCount;
        }

        private void BringToFront()
        {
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
        }

        private void ForceRebuildTooltipLayout()
        {
            if (tooltipRect != null && tooltipRect.gameObject.activeInHierarchy)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(tooltipRect);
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
                if (def == null || !def.IsCharacterExclusive)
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

            if (keywordCardViews != null)
            {
                for (int i = 0; i < keywordCardViews.Length; i++)
                {
                    keywordCardViews[i]?.Hide();
                }
            }

            if (keywordCardContainerRect != null)
            {
                keywordCardContainerRect.gameObject.SetActive(false);
            }
        }

        private void PositionKeywordCardContainer(
            RectTransform canvasRect,
            Vector2 halfCanvas,
            Vector2 mainAnchoredPos,
            Vector2 mainSize,
            Vector2 mainPivot)
        {
            if (!_hasVisibleKeywordCards || keywordCardContainerRect == null)
            {
                return;
            }

            if (keywordCardContainerRect.parent != tooltipRect.parent)
            {
                return;
            }

            Vector2 sideSize = keywordCardContainerRect.rect.size;
            Vector2 sidePivot = keywordCardContainerRect.pivot;

            float mainLeft = mainAnchoredPos.x - mainSize.x * mainPivot.x;
            float mainRight = mainLeft + mainSize.x;
            float mainTop = mainAnchoredPos.y + mainSize.y * (1f - mainPivot.y);

            float rightCandidateLeft = mainRight + keywordCardGap;
            bool fitsRight = (rightCandidateLeft + sideSize.x) <= (halfCanvas.x - edgePadding);

            float leftCandidateLeft = mainLeft - keywordCardGap - sideSize.x;
            float chosenLeft = fitsRight ? rightCandidateLeft : leftCandidateLeft;

            float minLeft = -halfCanvas.x + edgePadding;
            float maxLeft = halfCanvas.x - edgePadding - sideSize.x;
            if (maxLeft >= minLeft)
            {
                chosenLeft = Mathf.Clamp(chosenLeft, minLeft, maxLeft);
            }

            float chosenTop = mainTop;
            float minTop = -halfCanvas.y + edgePadding + sideSize.y;
            float maxTop = halfCanvas.y - edgePadding;
            if (maxTop >= minTop)
            {
                chosenTop = Mathf.Clamp(chosenTop, minTop, maxTop);
            }

            float anchoredX = chosenLeft + sideSize.x * sidePivot.x;
            float anchoredY = chosenTop - sideSize.y * (1f - sidePivot.y);
            keywordCardContainerRect.anchoredPosition = new Vector2(anchoredX, anchoredY);
        }
    }
}
