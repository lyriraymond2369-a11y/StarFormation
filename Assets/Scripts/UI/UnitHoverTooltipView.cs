using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 战斗界面鼠标悬停角色单格浮动窗（Hover Tooltip）：
    /// 展示角色名/称号、基础属性、技能/职业被动与高亮 【效果名】 描述、当前生效 Buff/Debuff，
    /// 并在主浮窗旁并列展示最多 3 张关联词条精确说明卡（1920×1200 防越界夹紧）。
    /// </summary>
    public sealed class UnitHoverTooltipView : MonoBehaviour
    {
        public const int MaxVisibleKeywordCards = 3;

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

        [Header("Positioning")]
        [SerializeField] private Vector2 screenOffset = new Vector2(24f, -24f);
        [SerializeField] private float edgePadding = 16f;
        [SerializeField] private float keywordCardGap = 12f;

        private Canvas _parentCanvas;
        private readonly KeywordTextParser _defaultKeywordParser = new KeywordTextParser();
        private readonly List<KeywordDefinition> _activeSideKeywords = new List<KeywordDefinition>(MaxVisibleKeywordCards);
        private bool _hasVisibleKeywordCards;
        private bool _initialized;
        private bool _isShowing;

        /// <summary>浮窗当前是否处于显示状态。</summary>
        public bool IsVisible => tooltipRoot != null ? tooltipRoot.activeSelf : gameObject.activeSelf;

        /// <summary>当前展示的侧边关联词条列表（只读）。</summary>
        public IReadOnlyList<KeywordDefinition> ActiveSideKeywords => _activeSideKeywords;

        private void Awake()
        {
            EnsureInitialized();
            if (!_isShowing)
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
        }

        /// <summary>
        /// 兼容旧签名的显示入口：展示标题、属性与 Buff/Debuff 列表。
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
        /// T12/T14.5 升级显示入口：展示角色名/称号、基础属性、技能/职业被动与高亮 【效果名】 描述、
        /// 生效 Buff/Debuff 列表，并在侧边展示最多 3 张关联词条精确说明卡。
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
            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;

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

            IReadOnlyList<KeywordDefinition> sideKeywords = CollectSideKeywords(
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
        /// T12.6 / T14.6 单技能槽悬停显示入口：用于角色信息页的普攻/被动/大招槽悬停展示，
        /// 仅展示该技能标题、高亮 【效果名】 描述与关联侧边词条说明卡（未连线侧边卡时自动内联兜底）。
        /// </summary>
        public void ShowSkillSlot(
            string skillTitle,
            string skillDescription,
            Vector2 screenPosition,
            KeywordTextParser keywordParser = null)
        {
            EnsureInitialized();
            _isShowing = true;
            KeywordTextParser parser = keywordParser ?? _defaultKeywordParser;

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
            AppendKeywords(parseResult, seen, collected);
            AppendKeywords(titleParseResult, seen, collected);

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
        /// 隐藏悬停主浮窗及侧边关联词条详情卡。
        /// </summary>
        public void Hide()
        {
            EnsureInitialized();
            _isShowing = false;
            _activeSideKeywords.Clear();

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(false);
            }

            HideKeywordSideCards();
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

        private IReadOnlyList<KeywordDefinition> CollectSideKeywords(
            KeywordParseResult basicParseResult,
            KeywordParseResult passiveParseResult,
            KeywordParseResult ultimateParseResult,
            IReadOnlyList<string> buffLines,
            KeywordTextParser parser)
        {
            var collected = new List<KeywordDefinition>(MaxVisibleKeywordCards);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // 优先展示单位当前生效的 Buff/Debuff 效果词条（如 【暴击蓄力-100】），再依次补充被动/普攻/大招词条
            if (buffLines != null && collected.Count < MaxVisibleKeywordCards)
            {
                for (int i = 0; i < buffLines.Count && collected.Count < MaxVisibleKeywordCards; i++)
                {
                    if (string.IsNullOrWhiteSpace(buffLines[i]))
                    {
                        continue;
                    }

                    KeywordParseResult parsedLine = parser.Parse(buffLines[i]);
                    AppendKeywords(parsedLine, seen, collected);
                }
            }

            AppendKeywords(passiveParseResult, seen, collected);
            AppendKeywords(basicParseResult, seen, collected);
            AppendKeywords(ultimateParseResult, seen, collected);

            return collected;
        }

        private static void AppendKeywords(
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
                if (seen.Add(expanded[i].Id))
                {
                    collected.Add(expanded[i]);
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
                    if (keywords[i] != null)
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
                if (def == null)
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
