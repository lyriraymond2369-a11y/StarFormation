using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 词条精确说明卡（用于角色专有效果侧边卡及悬停 【效果名-数值】 时的动态数值解释浮卡）：
    /// 展示词条中文名（可选带数值后缀）、五大分类标签、可叠层标记与精确规则说明。
    /// </summary>
    public sealed class KeywordTooltipCardView : MonoBehaviour
    {
        public const string KeywordLinkPrefix = "kw:";
        public const string KeywordIdLinkPrefix = "kw_";
        public const string AttackColorHex = "#F87171";
        public const string DefenseColorHex = "#38BDF8";
        public const string ControlColorHex = "#C084FC";
        public const string SupportColorHex = "#34D399";
        public const string SpecialColorHex = "#FBBF24";
        public const string CustomKeywordColorHex = "#22D3EE";

        public static Color CustomKeywordAccentColor => new Color(0.133f, 0.827f, 0.933f, 1f); // #22D3EE

        public const float DefaultCardWidth = 460f;
        public const float DefaultMinCardHeight = 148f;
        public const float DefaultTitleFontSize = 26f;
        public const float DefaultBadgeFontSize = 20f;
        public const float DefaultDescriptionFontSize = 23f;
        public const float DefaultHorizontalPadding = 20f;
        public const float DefaultTopPadding = 16f;
        public const float DefaultBottomPadding = 18f;
        public const float DefaultHeaderSpacing = 6f;
        public const float DefaultBodySpacing = 10f;
        public const float DefaultLineSpacing = 8f;

        [Header("Card UI References")]
        [SerializeField] private GameObject cardRoot;
        [SerializeField] private TMP_Text keywordNameText;
        [SerializeField] private TMP_Text categoryBadgeText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private Image categoryAccentImage;

        private KeywordDefinition _boundKeyword;
        private CharacterCustomKeyword _boundCustomKeyword;
        private string _boundRawValueSuffix = string.Empty;
        private bool _nonInteractiveTooltipMode;

        public KeywordDefinition BoundKeyword => _boundKeyword;
        public CharacterCustomKeyword BoundCustomKeyword => _boundCustomKeyword;
        public bool IsCustomKeywordBound => _boundCustomKeyword != null;
        public string BoundRawValueSuffix => _boundRawValueSuffix;
        public bool IsVisible => (cardRoot != null ? cardRoot : gameObject).activeSelf;
        public string DisplayedDescription => descriptionText != null ? descriptionText.text : string.Empty;
        internal TMP_Text DescriptionText => descriptionText;

        private void Awake()
        {
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

            ApplyReadabilityStyle();

            if (_boundKeyword == null && _boundCustomKeyword == null)
            {
                Hide();
            }
        }

        /// <summary>
        /// 绑定词条定义并显示说明卡；传入 null 时自动隐藏。
        /// </summary>
        public void Bind(KeywordDefinition definition, KeywordTextParser parser = null)
        {
            BindInternal(definition, null, parser);
        }

        /// <summary>
        /// 绑定带整数数值的词条定义并动态渲染说明（如 【受伤提升-40】 -> "受到的伤害提升 40%"，【护盾-400】 -> "获得 400 点护盾"）。
        /// </summary>
        public void BindWithValue(KeywordDefinition definition, int value, KeywordTextParser parser = null)
        {
            BindInternal(definition, value.ToString(CultureInfo.InvariantCulture), parser);
        }

        /// <summary>
        /// 绑定带原始数值后缀（如 "40"、"400"、"16%"）的词条定义并动态渲染说明。
        /// </summary>
        public void BindWithRawSuffix(KeywordDefinition definition, string rawValueSuffix, KeywordTextParser parser = null)
        {
            BindInternal(definition, rawValueSuffix, parser);
        }

        /// <summary>
        /// 绑定解析后的词条令牌（自动识别是否带数值后缀并动态格式化说明）。
        /// </summary>
        public void BindToken(KeywordTextToken token, KeywordTextParser parser = null)
        {
            if (token == null || !token.IsKeyword)
            {
                Hide();
                return;
            }

            BindInternal(token.Keyword, token.HasValueSuffix ? token.RawValueSuffix : null, parser);
        }

        /// <summary>
        /// 绑定角色专有词条并显示说明卡（青色专有标签，正文内嵌的全局普通词条保留可交互 &lt;link&gt; 以触发二级浮窗）；
        /// 传入 null 时自动隐藏。
        /// </summary>
        public void BindCustomKeyword(CharacterCustomKeyword customKeyword, KeywordTextParser parser = null)
        {
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

            _boundKeyword = null;
            _boundRawValueSuffix = string.Empty;
            _boundCustomKeyword = customKeyword;

            if (customKeyword == null)
            {
                Hide();
                return;
            }

            if (keywordNameText != null)
            {
                string displayName = KeywordDisplayGlossary.FormatDisplayName(customKeyword.Name);
                keywordNameText.text = $"<color={CustomKeywordColorHex}><b>【{displayName}】</b></color>";
            }

            if (categoryBadgeText != null)
            {
                categoryBadgeText.text = "[专有词条]";
                categoryBadgeText.color = CustomKeywordAccentColor;
            }

            if (descriptionText != null)
            {
                KeywordTextParser effectiveParser = parser ?? new KeywordTextParser();
                KeywordParseResult parsed = effectiveParser.Parse(customKeyword.Description, 0);
                descriptionText.text = FormatRichText(parsed, includeLinks: true);
                descriptionText.raycastTarget = true;
            }

            if (categoryAccentImage != null)
            {
                categoryAccentImage.color = CustomKeywordAccentColor;
            }

            if (cardRoot != null)
            {
                cardRoot.SetActive(true);
            }

            ApplyReadabilityStyle();
            RefreshCardLayout();
        }

        private void BindInternal(KeywordDefinition definition, string rawValueSuffix, KeywordTextParser parser)
        {
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

            _boundCustomKeyword = null;
            _boundKeyword = definition;
            _boundRawValueSuffix = string.IsNullOrWhiteSpace(rawValueSuffix) ? string.Empty : rawValueSuffix.Trim();

            if (definition == null)
            {
                Hide();
                return;
            }

            string colorHex = GetCategoryColorHex(definition.Category);
            string categoryName = KeywordCatalog.FormatCategoryName(definition.Category);
            bool hasSuffix = !string.IsNullOrEmpty(_boundRawValueSuffix);

            if (keywordNameText != null)
            {
                if (hasSuffix)
                {
                    string displayToken = KeywordDisplayGlossary.FormatDisplayToken($"{definition.DisplayName}-{_boundRawValueSuffix}");
                    keywordNameText.text = $"<color={colorHex}><b>【{displayToken}】</b></color>";
                }
                else
                {
                    string displayName = KeywordDisplayGlossary.FormatDisplayName(definition.DisplayName);
                    string stackSuffix = definition.IsStackable ? " (可叠层)" : string.Empty;
                    keywordNameText.text = $"<color={colorHex}><b>【{displayName}】</b></color>{stackSuffix}";
                }
            }

            if (categoryBadgeText != null)
            {
                categoryBadgeText.text = $"[{categoryName}]";
                categoryBadgeText.color = GetCategoryColor(definition.Category);
            }

            if (descriptionText != null)
            {
                KeywordTextParser effectiveParser = parser ?? new KeywordTextParser();
                string rawDescription = hasSuffix
                    ? definition.FormatDescription(_boundRawValueSuffix)
                    : definition.ShortDescription;
                KeywordParseResult parsed = effectiveParser.Parse(rawDescription, 0);
                descriptionText.text = FormatRichText(parsed, includeLinks: !hasSuffix);
            }

            if (categoryAccentImage != null)
            {
                categoryAccentImage.color = GetCategoryColor(definition.Category);
            }

            if (cardRoot != null)
            {
                cardRoot.SetActive(true);
            }

            ApplyReadabilityStyle();
            RefreshCardLayout();
        }

        /// <summary>
        /// 隐藏当前词条说明卡。
        /// </summary>
        public void Hide()
        {
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

            _boundKeyword = null;
            _boundCustomKeyword = null;
            _boundRawValueSuffix = string.Empty;
            if (cardRoot != null)
            {
                cardRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 切换只读悬停提示模式：启用后根节点与所有子级 Graphic 不再拦截射线（raycastTarget = false），
        /// 且 CanvasGroup 关闭 blocksRaycasts / interactable，防止浮窗遮挡底层 TMP_Text 导致悬停退出失效。
        /// 不影响默认交互模式（如角色信息页/敌人详情页的可交互侧边词条卡）。
        /// </summary>
        public void SetNonInteractiveTooltipMode(bool enabled)
        {
            _nonInteractiveTooltipMode = enabled;
            if (enabled)
            {
                ApplyNonInteractiveTooltipRaycastState();
            }
            else
            {
                ApplyReadabilityStyle();
            }
        }

        /// <summary>
        /// 应用 T15.6 可读性基线：放大默认/场景字号、取消省略号截断、开启射线命中与 CanvasGroup 交互。
        /// 当处于只读悬停提示模式时，保持不拦截射线与不可交互。
        /// </summary>
        public void ApplyReadabilityStyle()
        {
            GameObject root = cardRoot != null ? cardRoot : gameObject;
            if (root != null)
            {
                if (_nonInteractiveTooltipMode)
                {
                    ApplyNonInteractiveTooltipRaycastState();
                }
                else
                {
                    CanvasGroup cg = root.GetComponent<CanvasGroup>();
                    if (cg != null)
                    {
                        cg.blocksRaycasts = true;
                        cg.interactable = true;
                    }

                    Image bg = root.GetComponent<Image>();
                    if (bg != null)
                    {
                        bg.raycastTarget = true;
                    }
                }
            }

            ApplyTextReadability(keywordNameText, DefaultTitleFontSize, wrap: true, lineSpacingFloor: 4f);
            ApplyTextReadability(categoryBadgeText, DefaultBadgeFontSize, wrap: false, lineSpacingFloor: 2f);
            ApplyTextReadability(descriptionText, DefaultDescriptionFontSize, wrap: true, lineSpacingFloor: DefaultLineSpacing);
        }

        private void ApplyNonInteractiveTooltipRaycastState()
        {
            GameObject root = cardRoot != null ? cardRoot : gameObject;
            if (root == null)
            {
                return;
            }

            CanvasGroup cg = root.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = root.AddComponent<CanvasGroup>();
            }

            cg.blocksRaycasts = false;
            cg.interactable = false;

            Graphic[] graphics = root.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].raycastTarget = false;
                }
            }
        }

        /// <summary>
        /// 按实际绑定内容动态计算卡片尺寸与垂直排布，防止高字号下文字溢出或被省略号截断。
        /// </summary>
        public void RefreshCardLayout()
        {
            GameObject root = cardRoot != null ? cardRoot : gameObject;
            if (root == null)
            {
                return;
            }

            RectTransform cardRect = root.transform as RectTransform;
            if (cardRect == null)
            {
                return;
            }

            float targetWidth = Mathf.Max(cardRect.sizeDelta.x, DefaultCardWidth);
            LayoutGroup existingLayout = root.GetComponent<LayoutGroup>();

            if (existingLayout != null)
            {
                if (existingLayout is VerticalLayoutGroup vlg)
                {
                    int hPad = Mathf.RoundToInt(DefaultHorizontalPadding);
                    int tPad = Mathf.RoundToInt(DefaultTopPadding);
                    int bPad = Mathf.RoundToInt(DefaultBottomPadding);
                    vlg.padding.left = Mathf.Max(vlg.padding.left, hPad);
                    vlg.padding.right = Mathf.Max(vlg.padding.right, hPad);
                    vlg.padding.top = Mathf.Max(vlg.padding.top, tPad);
                    vlg.padding.bottom = Mathf.Max(vlg.padding.bottom, bPad);
                    vlg.spacing = Mathf.Max(vlg.spacing, DefaultBodySpacing);
                }

                cardRect.sizeDelta = new Vector2(targetWidth, cardRect.sizeDelta.y);
                if (root.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
                }
            }
            else
            {
                float innerWidth = Mathf.Max(160f, targetWidth - DefaultHorizontalPadding * 2f);
                if (categoryAccentImage != null)
                {
                    RectTransform accentRect = categoryAccentImage.rectTransform;
                    accentRect.anchorMin = new Vector2(0f, 1f);
                    accentRect.anchorMax = new Vector2(0f, 1f);
                    accentRect.pivot = new Vector2(0f, 1f);
                    accentRect.anchoredPosition = Vector2.zero;
                    accentRect.sizeDelta = new Vector2(targetWidth, Mathf.Max(accentRect.sizeDelta.y, 4f));
                }

                float cursorY = DefaultTopPadding;

                if (keywordNameText != null && keywordNameText.gameObject.activeSelf)
                {
                    float h = MeasurePreferredHeight(keywordNameText, innerWidth, 34f);
                    PlaceTopLeftChild(keywordNameText.rectTransform, DefaultHorizontalPadding, cursorY, innerWidth, h);
                    cursorY += h + DefaultHeaderSpacing;
                }

                if (categoryBadgeText != null && categoryBadgeText.gameObject.activeSelf)
                {
                    float h = MeasurePreferredHeight(categoryBadgeText, innerWidth, 26f);
                    PlaceTopLeftChild(categoryBadgeText.rectTransform, DefaultHorizontalPadding, cursorY, innerWidth, h);
                    cursorY += h + DefaultBodySpacing;
                }

                if (descriptionText != null && descriptionText.gameObject.activeSelf)
                {
                    float h = MeasurePreferredHeight(descriptionText, innerWidth, 36f);
                    PlaceTopLeftChild(descriptionText.rectTransform, DefaultHorizontalPadding, cursorY, innerWidth, h);
                    cursorY += h;
                }

                float totalHeight = Mathf.Max(DefaultMinCardHeight, cursorY + DefaultBottomPadding);
                cardRect.sizeDelta = new Vector2(targetWidth, totalHeight);
            }

            if (descriptionText != null && descriptionText.gameObject.activeInHierarchy)
            {
                descriptionText.ForceMeshUpdate();
            }
        }

        /// <summary>
        /// 运行时动态配置内部引用（用于不改场景文件时的兜底浮卡创建）。
        /// </summary>
        internal void ConfigureRuntimeReferences(
            GameObject root,
            TMP_Text nameText,
            TMP_Text badgeText,
            TMP_Text descText,
            Image accentImage)
        {
            cardRoot = root != null ? root : gameObject;
            keywordNameText = nameText;
            categoryBadgeText = badgeText;
            descriptionText = descText;
            categoryAccentImage = accentImage;
            ApplyReadabilityStyle();
        }

        /// <summary>
        /// 在未预连线场景节点时创建一个高可读性深色发光词条说明卡作为运行时兜底（适配 1920×1200 并列排布）。
        /// </summary>
        public static KeywordTooltipCardView CreateRuntimeFallbackCard(
            Transform parent,
            TMP_Text fontSource,
            string objectName = "RuntimeKeywordTooltipCard")
        {
            var rootGo = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter),
                typeof(KeywordTooltipCardView));
            rootGo.transform.SetParent(parent, false);

            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0f, 1f);
            rootRect.sizeDelta = new Vector2(DefaultCardWidth, 0f);

            Image bg = rootGo.GetComponent<Image>();
            bg.color = new Color(0.059f, 0.090f, 0.165f, 0.97f);
            bg.raycastTarget = true;

            Outline border = rootGo.GetComponent<Outline>();
            border.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.55f);
            border.effectDistance = new Vector2(1.5f, -1.5f);

            VerticalLayoutGroup layout = rootGo.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(
                Mathf.RoundToInt(DefaultHorizontalPadding),
                Mathf.RoundToInt(DefaultHorizontalPadding),
                Mathf.RoundToInt(DefaultTopPadding),
                Mathf.RoundToInt(DefaultBottomPadding));
            layout.spacing = DefaultBodySpacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = rootGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var accentGo = new GameObject("AccentBar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            accentGo.transform.SetParent(rootGo.transform, false);
            Image accentImage = accentGo.GetComponent<Image>();
            accentImage.color = GetCategoryColor(KeywordCategory.Defense);
            accentImage.raycastTarget = false;
            LayoutElement accentLayout = accentGo.GetComponent<LayoutElement>();
            accentLayout.minHeight = 4f;
            accentLayout.preferredHeight = 4f;

            var headerGo = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            headerGo.transform.SetParent(rootGo.transform, false);
            HorizontalLayoutGroup headerLayout = headerGo.GetComponent<HorizontalLayoutGroup>();
            headerLayout.spacing = 10f;
            headerLayout.childAlignment = TextAnchor.MiddleLeft;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = false;

            TextMeshProUGUI titleTmp = CreateRuntimeText(
                "KeywordName",
                headerGo.transform,
                fontSource,
                DefaultTitleFontSize,
                Color.white);
            TextMeshProUGUI badgeTmp = CreateRuntimeText(
                "CategoryBadge",
                headerGo.transform,
                fontSource,
                DefaultBadgeFontSize,
                GetCategoryColor(KeywordCategory.Defense));
            TextMeshProUGUI descTmp = CreateRuntimeText(
                "Description",
                rootGo.transform,
                fontSource,
                DefaultDescriptionFontSize,
                new Color(0.886f, 0.910f, 0.941f, 1f));
            descTmp.textWrappingMode = TextWrappingModes.Normal;
            descTmp.overflowMode = TextOverflowModes.Overflow;
            descTmp.lineSpacing = DefaultLineSpacing;

            KeywordTooltipCardView card = rootGo.GetComponent<KeywordTooltipCardView>();
            card.ConfigureRuntimeReferences(rootGo, titleTmp, badgeTmp, descTmp, accentImage);
            card.Hide();
            return card;
        }

        private static TextMeshProUGUI CreateRuntimeText(
            string name,
            Transform parent,
            TMP_Text fontSource,
            float fontSize,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            if (fontSource != null)
            {
                if (fontSource.font != null)
                {
                    tmp.font = fontSource.font;
                }

                if (fontSource.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                }
            }

            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static void ApplyTextReadability(TMP_Text tmp, float minFontSize, bool wrap, float lineSpacingFloor)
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

            tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            if (tmp.lineSpacing < lineSpacingFloor)
            {
                tmp.lineSpacing = lineSpacingFloor;
            }
        }

        private static float MeasurePreferredHeight(TMP_Text tmp, float width, float minHeight)
        {
            if (tmp == null)
            {
                return minHeight;
            }

            Vector2 preferred = tmp.GetPreferredValues(tmp.text ?? string.Empty, width, 0f);
            float measured = Mathf.Ceil(preferred.y);
            return Mathf.Max(minHeight, measured > 0f ? measured + 4f : minHeight);
        }

        private static void PlaceTopLeftChild(RectTransform rect, float x, float topOffset, float width, float height)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -topOffset);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>
        /// 判断词条是否为通用四大职业被动（【主攻被动】/【坦克被动】/【速攻被动】/【均衡被动】）。
        /// 通用职业被动不自动展开为侧边专有词条卡。
        /// </summary>
        public static bool IsGenericRolePassiveKeyword(KeywordDefinition definition)
        {
            if (definition == null)
            {
                return false;
            }

            string id = definition.Id;
            if (!string.IsNullOrEmpty(id)
                && (StringComparer.Ordinal.Equals(id, "kw_passive_dps")
                    || StringComparer.Ordinal.Equals(id, "kw_passive_tank")
                    || StringComparer.Ordinal.Equals(id, "kw_passive_speedster")
                    || StringComparer.Ordinal.Equals(id, "kw_passive_balanced")
                    || id.StartsWith("kw_passive_", StringComparison.Ordinal)))
            {
                return true;
            }

            string displayName = definition.DisplayName;
            return StringComparer.Ordinal.Equals(displayName, "主攻被动")
                || StringComparer.Ordinal.Equals(displayName, "坦克被动")
                || StringComparer.Ordinal.Equals(displayName, "速攻被动")
                || StringComparer.Ordinal.Equals(displayName, "均衡被动");
        }

        /// <summary>
        /// 为已命中的词条令牌生成 TMP &lt;link&gt; 标识（如 "kw_dmg_taken_up:40" 或 "kw_shield"）。
        /// </summary>
        public static string BuildKeywordLinkId(KeywordTextToken token)
        {
            if (token == null || !token.IsKeyword)
            {
                return string.Empty;
            }

            string id = token.Keyword.Id;
            if (!string.IsNullOrEmpty(id) && id.StartsWith(KeywordIdLinkPrefix, StringComparison.Ordinal))
            {
                return token.HasValueSuffix
                    ? $"{id}:{token.RawValueSuffix}"
                    : id;
            }

            return KeywordLinkPrefix + token.Text;
        }

        /// <summary>
        /// 将 KeywordParseResult 转为带分类色标的 TMP 富文本（默认对所有已收录词条包裹 &lt;link="kw_xxx"&gt; 以支持悬停/点击弹出动态说明）。
        /// </summary>
        public static string FormatRichText(KeywordParseResult parseResult, bool includeLinks = true)
        {
            return FormatRichText(parseResult, null, includeLinks);
        }

        /// <summary>
        /// 将 KeywordParseResult 转为带分类色标的 TMP 富文本，并同步高亮角色自带专有词条（【专有词条名】）：
        /// 全局词条保留 &lt;link&gt; 以触发二级小浮窗；专有词条使用青色加粗高亮（已于主窗右侧自动并排展开）。
        /// </summary>
        public static string FormatRichText(
            KeywordParseResult parseResult,
            IReadOnlyList<CharacterCustomKeyword> customKeywords,
            bool includeLinks = true)
        {
            if (parseResult == null || string.IsNullOrEmpty(parseResult.OriginalText))
            {
                return string.Empty;
            }

            if (parseResult.Tokens.Count == 0)
            {
                return HighlightCustomKeywordTokens(parseResult.OriginalText, customKeywords);
            }

            var sb = new StringBuilder(parseResult.OriginalText.Length + 64);
            for (int i = 0; i < parseResult.Tokens.Count; i++)
            {
                KeywordTextToken token = parseResult.Tokens[i];
                if (token.IsKeyword)
                {
                    string hex = GetCategoryColorHex(token.Keyword.Category);
                    bool emitLink = includeLinks;
                    if (emitLink)
                    {
                        sb.Append("<link=\"").Append(BuildKeywordLinkId(token)).Append("\">");
                    }

                    string displayToken = KeywordDisplayGlossary.FormatDisplayToken(token.Text);
                    sb.Append("<color=").Append(hex).Append("><b>").Append(displayToken).Append("</b></color>");

                    if (emitLink)
                    {
                        sb.Append("</link>");
                    }
                }
                else
                {
                    sb.Append(HighlightCustomKeywordTokens(token.Text, customKeywords));
                }
            }

            return sb.ToString();
        }

        private static string HighlightCustomKeywordTokens(
            string plainText,
            IReadOnlyList<CharacterCustomKeyword> customKeywords)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return string.Empty;
            }

            if (customKeywords == null
                || customKeywords.Count == 0
                || plainText.IndexOf(KeywordTextParser.TokenOpenBracket) < 0)
            {
                return KeywordDisplayGlossary.ApplyDisplayTextReplacements(plainText);
            }

            var lookup = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < customKeywords.Count; i++)
            {
                if (customKeywords[i] != null)
                {
                    lookup.Add(customKeywords[i].Name);
                }
            }

            if (lookup.Count == 0)
            {
                return KeywordDisplayGlossary.ApplyDisplayTextReplacements(plainText);
            }

            var sb = new StringBuilder(plainText.Length + 32);
            int plainStart = 0;
            int index = 0;
            while (index < plainText.Length)
            {
                if (plainText[index] == KeywordTextParser.TokenOpenBracket)
                {
                    int closeIndex = -1;
                    for (int j = index + 1; j < plainText.Length; j++)
                    {
                        char ch = plainText[j];
                        if (ch == KeywordTextParser.TokenCloseBracket)
                        {
                            closeIndex = j;
                            break;
                        }

                        if (ch == KeywordTextParser.TokenOpenBracket)
                        {
                            break;
                        }
                    }

                    if (closeIndex > index)
                    {
                        string rawToken = plainText.Substring(index, closeIndex - index + 1);
                        string inner = plainText.Substring(index + 1, closeIndex - index - 1).Trim();
                        if (lookup.Contains(inner))
                        {
                            if (index > plainStart)
                            {
                                sb.Append(KeywordDisplayGlossary.ApplyDisplayTextReplacements(
                                    plainText.Substring(plainStart, index - plainStart)));
                            }

                            sb.Append("<color=")
                              .Append(CustomKeywordColorHex)
                              .Append("><b>")
                              .Append(KeywordDisplayGlossary.FormatDisplayToken(rawToken))
                              .Append("</b></color>");
                            index = closeIndex + 1;
                            plainStart = index;
                            continue;
                        }
                    }
                }

                index++;
            }

            if (plainStart < plainText.Length)
            {
                sb.Append(KeywordDisplayGlossary.ApplyDisplayTextReplacements(
                    plainText.Substring(plainStart)));
            }

            return sb.ToString();
        }

        /// <summary>
        /// 从 TMP &lt;link&gt; 的 linkId 解析出词条令牌文本（支持 "kw_dmg_taken_up:40"、"kw_shield" 及兼容旧格式 "kw:【受伤提升-40】"）。
        /// </summary>
        public static bool TryParseKeywordLinkId(string linkId, out string tokenText)
        {
            return TryParseKeywordLinkId(linkId, KeywordCatalog.Default, out tokenText);
        }

        /// <summary>
        /// 从 TMP &lt;link&gt; 的 linkId 解析出词条令牌文本（支持自定义 KeywordCatalog）。
        /// </summary>
        public static bool TryParseKeywordLinkId(string linkId, KeywordCatalog catalog, out string tokenText)
        {
            tokenText = string.Empty;
            if (string.IsNullOrWhiteSpace(linkId))
            {
                return false;
            }

            string trimmed = linkId.Trim();

            if (trimmed.StartsWith(KeywordLinkPrefix, StringComparison.Ordinal))
            {
                tokenText = trimmed.Substring(KeywordLinkPrefix.Length).Trim();
                return tokenText.Length > 0;
            }

            if (trimmed.StartsWith(KeywordIdLinkPrefix, StringComparison.Ordinal))
            {
                int colonIndex = trimmed.IndexOf(':');
                string keywordId = colonIndex >= 0 ? trimmed.Substring(0, colonIndex).Trim() : trimmed;
                string suffix = colonIndex >= 0 && colonIndex < trimmed.Length - 1
                    ? trimmed.Substring(colonIndex + 1).Trim()
                    : string.Empty;

                KeywordCatalog effectiveCatalog = catalog ?? KeywordCatalog.Default;
                if (effectiveCatalog.TryGetById(keywordId, out KeywordDefinition definition)
                    || KeywordRuntimeSupplementCatalog.TryGetById(keywordId, out definition))
                {
                    tokenText = string.IsNullOrEmpty(suffix)
                        ? $"【{definition.DisplayName}】"
                        : $"【{definition.DisplayName}-{suffix}】";
                    return true;
                }
            }

            return false;
        }

        public static string GetCategoryColorHex(KeywordCategory category)
        {
            switch (category)
            {
                case KeywordCategory.Attack:
                    return AttackColorHex;
                case KeywordCategory.Defense:
                    return DefenseColorHex;
                case KeywordCategory.Control:
                    return ControlColorHex;
                case KeywordCategory.Support:
                    return SupportColorHex;
                case KeywordCategory.Special:
                    return SpecialColorHex;
                default:
                    return DefenseColorHex;
            }
        }

        private static bool _pointerReflectionResolved;
        private static PropertyInfo _inputSystemPointerCurrentProperty;
        private static PropertyInfo _inputSystemPointerPositionProperty;
        private static MethodInfo _inputSystemPositionReadValueMethod;

        /// <summary>
        /// 获取当前指针屏幕坐标（优先通过反射读取 InputSystem Pointer，避免 StarGrid.UI 强依赖 Unity.InputSystem；
        /// 不可用时回退至旧版 Input.mousePosition）。
        /// </summary>
        internal static bool TryGetCurrentPointerScreenPosition(out Vector2 screenPosition)
        {
            if (!_pointerReflectionResolved)
            {
                _pointerReflectionResolved = true;
                Type pointerType = Type.GetType("UnityEngine.InputSystem.Pointer, Unity.InputSystem");
                if (pointerType != null)
                {
                    _inputSystemPointerCurrentProperty = pointerType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    _inputSystemPointerPositionProperty = pointerType.GetProperty("position", BindingFlags.Public | BindingFlags.Instance);
                    if (_inputSystemPointerPositionProperty != null)
                    {
                        _inputSystemPositionReadValueMethod = _inputSystemPointerPositionProperty.PropertyType.GetMethod(
                            "ReadValue",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            Type.EmptyTypes,
                            null);
                    }
                }
            }

            if (_inputSystemPointerCurrentProperty != null
                && _inputSystemPointerPositionProperty != null
                && _inputSystemPositionReadValueMethod != null)
            {
                try
                {
                    object currentPointer = _inputSystemPointerCurrentProperty.GetValue(null, null);
                    if (currentPointer != null)
                    {
                        object positionControl = _inputSystemPointerPositionProperty.GetValue(currentPointer, null);
                        if (positionControl != null)
                        {
                            object value = _inputSystemPositionReadValueMethod.Invoke(positionControl, null);
                            if (value is Vector2 vec)
                            {
                                screenPosition = vec;
                                return true;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Fall through to legacy input fallback.
                }
            }

            try
            {
                Vector3 legacyMousePos = Input.mousePosition;
                screenPosition = new Vector2(legacyMousePos.x, legacyMousePos.y);
                return true;
            }
            catch (InvalidOperationException)
            {
                screenPosition = Vector2.zero;
                return false;
            }
        }

        public static Color GetCategoryColor(KeywordCategory category)
        {
            switch (category)
            {
                case KeywordCategory.Attack:
                    return new Color(0.973f, 0.443f, 0.443f, 1f); // #F87171
                case KeywordCategory.Defense:
                    return new Color(0.220f, 0.741f, 0.973f, 1f); // #38BDF8
                case KeywordCategory.Control:
                    return new Color(0.753f, 0.518f, 0.988f, 1f); // #C084FC
                case KeywordCategory.Support:
                    return new Color(0.204f, 0.827f, 0.600f, 1f); // #34D399
                case KeywordCategory.Special:
                    return new Color(0.984f, 0.749f, 0.141f, 1f); // #FBBF24
                default:
                    return new Color(0.220f, 0.741f, 0.973f, 1f);
            }
        }
    }
}
