using System.Text;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 悬停主浮窗旁的二级词条精确说明卡（最多并列展示 3 张）：
    /// 展示词条中文名、五大分类标签、可叠层标记与高亮内嵌 【效果名】 的精确规则说明。
    /// </summary>
    public sealed class KeywordTooltipCardView : MonoBehaviour
    {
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

        public KeywordDefinition BoundKeyword => _boundKeyword;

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
            if (cardRoot == null)
            {
                cardRoot = gameObject;
            }

            _boundKeyword = definition;
            if (definition == null)
            {
                Hide();
                return;
            }

            string colorHex = GetCategoryColorHex(definition.Category);
            string categoryName = KeywordCatalog.FormatCategoryName(definition.Category);

            if (keywordNameText != null)
            {
                string stackSuffix = definition.IsStackable ? " (可叠层)" : string.Empty;
                keywordNameText.text = $"<color={colorHex}><b>【{definition.DisplayName}】</b></color>{stackSuffix}";
            }

            if (categoryBadgeText != null)
            {
                categoryBadgeText.text = $"[{categoryName}]";
                categoryBadgeText.color = GetCategoryColor(definition.Category);
            }

            if (descriptionText != null)
            {
                KeywordTextParser effectiveParser = parser ?? new KeywordTextParser();
                KeywordParseResult parsed = effectiveParser.Parse(definition.ShortDescription, 0);
                descriptionText.text = FormatRichText(parsed);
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
            if (cardRoot != null)
            {
                cardRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 将 KeywordParseResult 转为带分类色标的 TMP 富文本（高亮 【效果名】 令牌）。
        /// </summary>
        public static string FormatRichText(KeywordParseResult parseResult)
        {
            if (parseResult == null || string.IsNullOrEmpty(parseResult.OriginalText))
            {
                return string.Empty;
            }

            if (parseResult.Tokens.Count == 0)
            {
                return parseResult.OriginalText;
            }

            var sb = new StringBuilder(parseResult.OriginalText.Length + 32);
            for (int i = 0; i < parseResult.Tokens.Count; i++)
            {
                KeywordTextToken token = parseResult.Tokens[i];
                if (token.IsKeyword)
                {
                    string hex = GetCategoryColorHex(token.Keyword.Category);
                    sb.Append("<color=").Append(hex).Append("><b>").Append(token.Text).Append("</b></color>");
                }
                else
                {
                    sb.Append(token.Text);
                }
            }

            return sb.ToString();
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
