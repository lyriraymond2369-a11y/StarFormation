using System;
using System.Globalization;
using System.Text;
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
        public const string AttackColorHex = "#F87171";
        public const string DefenseColorHex = "#38BDF8";
        public const string ControlColorHex = "#C084FC";
        public const string SupportColorHex = "#34D399";
        public const string SpecialColorHex = "#FBBF24";

        [Header("Card UI References")]
        [SerializeField] private GameObject cardRoot;
        [SerializeField] private TMP_Text keywordNameText;
        [SerializeField] private TMP_Text categoryBadgeText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private Image categoryAccentImage;

        private KeywordDefinition _boundKeyword;
        private string _boundRawValueSuffix = string.Empty;

        public KeywordDefinition BoundKeyword => _boundKeyword;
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

            if (_boundKeyword == null)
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

        private void BindInternal(KeywordDefinition definition, string rawValueSuffix, KeywordTextParser parser)
        {
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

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
                    keywordNameText.text = $"<color={colorHex}><b>【{definition.DisplayName}-{_boundRawValueSuffix}】</b></color>";
                }
                else
                {
                    string stackSuffix = definition.IsStackable ? " (可叠层)" : string.Empty;
                    keywordNameText.text = $"<color={colorHex}><b>【{definition.DisplayName}】</b></color>{stackSuffix}";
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
            _boundRawValueSuffix = string.Empty;
            if (cardRoot != null)
            {
                cardRoot.SetActive(false);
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
        }

        /// <summary>
        /// 在未预连线场景节点时创建一个轻量深色发光词条说明卡作为运行时兜底。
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
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter),
                typeof(KeywordTooltipCardView));
            rootGo.transform.SetParent(parent, false);

            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.pivot = new Vector2(0f, 1f);
            rootRect.sizeDelta = new Vector2(300f, 0f);

            Image bg = rootGo.GetComponent<Image>();
            bg.color = new Color(0.059f, 0.090f, 0.165f, 0.96f);
            bg.raycastTarget = true;

            VerticalLayoutGroup layout = rootGo.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 10, 12);
            layout.spacing = 6f;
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
            accentLayout.minHeight = 3f;
            accentLayout.preferredHeight = 3f;

            var headerGo = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            headerGo.transform.SetParent(rootGo.transform, false);
            HorizontalLayoutGroup headerLayout = headerGo.GetComponent<HorizontalLayoutGroup>();
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = false;

            TextMeshProUGUI titleTmp = CreateRuntimeText("KeywordName", headerGo.transform, fontSource, 20f, Color.white);
            TextMeshProUGUI badgeTmp = CreateRuntimeText("CategoryBadge", headerGo.transform, fontSource, 16f, GetCategoryColor(KeywordCategory.Defense));
            TextMeshProUGUI descTmp = CreateRuntimeText("Description", rootGo.transform, fontSource, 17f, new Color(0.886f, 0.910f, 0.941f, 1f));
            descTmp.textWrappingMode = TextWrappingModes.Normal;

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
            tmp.raycastTarget = false;
            return tmp;
        }

        /// <summary>
        /// 将 KeywordParseResult 转为带分类色标的 TMP 富文本（默认包裹 &lt;link="kw:..."&gt; 以支持悬停 【效果名-数值】 弹出动态说明）。
        /// </summary>
        public static string FormatRichText(KeywordParseResult parseResult, bool includeLinks = true)
        {
            if (parseResult == null || string.IsNullOrEmpty(parseResult.OriginalText))
            {
                return string.Empty;
            }

            if (parseResult.Tokens.Count == 0)
            {
                return parseResult.OriginalText;
            }

            var sb = new StringBuilder(parseResult.OriginalText.Length + 48);
            for (int i = 0; i < parseResult.Tokens.Count; i++)
            {
                KeywordTextToken token = parseResult.Tokens[i];
                if (token.IsKeyword)
                {
                    string hex = GetCategoryColorHex(token.Keyword.Category);
                    if (includeLinks)
                    {
                        sb.Append("<link=\"").Append(KeywordLinkPrefix).Append(token.Text).Append("\">");
                    }

                    sb.Append("<color=").Append(hex).Append("><b>").Append(token.Text).Append("</b></color>");

                    if (includeLinks)
                    {
                        sb.Append("</link>");
                    }
                }
                else
                {
                    sb.Append(token.Text);
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// 从 TMP &lt;link&gt; 的 linkId 解析出词条令牌文本（如 "kw:【受伤提升-40】" -> "【受伤提升-40】"）。
        /// </summary>
        public static bool TryParseKeywordLinkId(string linkId, out string tokenText)
        {
            if (string.IsNullOrWhiteSpace(linkId)
                || !linkId.StartsWith(KeywordLinkPrefix, StringComparison.Ordinal))
            {
                tokenText = string.Empty;
                return false;
            }

            tokenText = linkId.Substring(KeywordLinkPrefix.Length).Trim();
            return tokenText.Length > 0;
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
