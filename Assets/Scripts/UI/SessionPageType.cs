using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 顶层互斥界面路由状态（同一时刻仅激活 1 个主内容页，共用干净的动态星阵背景）。
    /// </summary>
    public enum SessionPageType
    {
        Start = 0,
        Battle = 1,
        NextNodeChoice = 2,
        Event = 3,
        Reward = 4,
        Shop = 5,
        Rest = 6,
        Result = 7
    }

    /// <summary>
    /// T20 独立全屏页面基座共用 UI 构建与文案辅助工具（1920x1200，统一 ASCII '>' 与中文，严禁 \u25B6）。
    /// </summary>
    internal static class IndependentPageUiHelper
    {
        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1200f;
        public const float HeaderHeight = 104f;
        public const float FooterHeight = 96f;
        public const string ActionArrow = ">";

        public static readonly Color BackdropColor = new Color(0.025f, 0.048f, 0.102f, 0.80f);
        public static readonly Color HeaderBarColor = new Color(0.055f, 0.090f, 0.173f, 0.94f);
        public static readonly Color CardBgColor = new Color(0.068f, 0.114f, 0.212f, 0.96f);
        public static readonly Color CardBorderColor = new Color(0.220f, 0.741f, 0.973f, 0.72f);
        public static readonly Color ButtonBgColor = new Color(0.114f, 0.286f, 0.467f, 0.98f);
        public static readonly Color SecondaryButtonBgColor = new Color(0.125f, 0.184f, 0.294f, 0.95f);

        public static string FormatLayerHeader(int layerNumber, int totalLayers, string pageTitle)
        {
            int safeLayer = Mathf.Max(1, layerNumber);
            int safeTotal = Mathf.Max(safeLayer, totalLayers);
            string title = string.IsNullOrWhiteSpace(pageTitle) ? "星阵航程" : pageTitle.Trim();
            return $"第 {safeLayer} / {safeTotal} 层 | {title}";
        }

        public static string FormatNodeDisplayName(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Battle:
                    return "普通战斗";
                case MapNodeType.Elite:
                    return "精英战斗";
                case MapNodeType.Event:
                    return "事件节点";
                case MapNodeType.Reward:
                    return "奖励节点";
                case MapNodeType.Shop:
                    return "商店节点";
                case MapNodeType.Rest:
                    return "休整节点";
                case MapNodeType.Boss:
                    return "终局 BOSS";
                default:
                    return "未知节点";
            }
        }

        public static string FormatNodeShortDescription(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Battle:
                    return "迎战常规星阵敌军，胜利后领取 Buff 奖励与新援军。";
                case MapNodeType.Elite:
                    return "挑战强化精英编组，胜利后获得更高星级 Buff 与遗物机会。";
                case MapNodeType.Event:
                    return "遭遇星海奇遇事件，做出抉择并获取特殊补给或变化。";
                case MapNodeType.Reward:
                    return "无需战斗，直接开启补给箱领取高档永久 Buff 与遗物。";
                case MapNodeType.Shop:
                    return "进入星尘补给站，浏览商品与强化补给（基座占位）。";
                case MapNodeType.Rest:
                    return "在安全星港休整队伍，进行恢复或战备强化（基座占位）。";
                case MapNodeType.Boss:
                    return "直面三阶段【九重齿轮主脑】，击败后完成本轮星阵闯关！";
                default:
                    return "探索未知星域节点。";
            }
        }

        public static Color GetNodeAccentColor(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Elite:
                    return new Color(0.961f, 0.620f, 0.043f, 0.92f);
                case MapNodeType.Reward:
                    return new Color(0.204f, 0.827f, 0.600f, 0.92f);
                case MapNodeType.Event:
                    return new Color(0.655f, 0.545f, 0.980f, 0.92f);
                case MapNodeType.Shop:
                    return new Color(0.984f, 0.749f, 0.141f, 0.92f);
                case MapNodeType.Rest:
                    return new Color(0.290f, 0.871f, 0.502f, 0.92f);
                case MapNodeType.Boss:
                    return new Color(0.973f, 0.443f, 0.443f, 0.96f);
                default:
                    return new Color(0.220f, 0.741f, 0.973f, 0.92f);
            }
        }

        public static RectTransform EnsureFullScreenRoot(GameObject rootObj)
        {
            RectTransform rootRect = rootObj.GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = rootObj.AddComponent<RectTransform>();
            }

            if (rootRect.rect.width < 1f || rootRect.rect.height < 1f)
            {
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
                if (rootRect.parent == null)
                {
                    rootRect.sizeDelta = new Vector2(ReferenceWidth, ReferenceHeight);
                }
            }

            Image bg = rootObj.GetComponent<Image>();
            if (bg == null)
            {
                bg = rootObj.AddComponent<Image>();
                bg.color = BackdropColor;
                bg.raycastTarget = true;
            }

            return rootRect;
        }

        public static void EnsureHeaderBar(
            Transform parent,
            TMP_Text fontSource,
            ref TMP_Text headerText,
            ref TMP_Text subtitleText,
            ref Button settingsButton,
            ref Button returnToStartButton,
            string defaultHeader,
            string defaultSubtitle)
        {
            var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(parent, false);
            RectTransform headerRect = headerGo.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, HeaderHeight);
            headerGo.GetComponent<Image>().color = HeaderBarColor;

            if (headerText == null)
            {
                TextMeshProUGUI titleTmp = CreateText(
                    "HeaderTitleText",
                    headerGo.transform,
                    fontSource,
                    34f,
                    new Color(0.945f, 0.961f, 0.976f, 1f),
                    TextAlignmentOptions.Left);
                RectTransform tRect = titleTmp.rectTransform;
                tRect.anchorMin = new Vector2(0f, 0.5f);
                tRect.anchorMax = new Vector2(0f, 0.5f);
                tRect.pivot = new Vector2(0f, 0.5f);
                tRect.anchoredPosition = new Vector2(48f, 14f);
                tRect.sizeDelta = new Vector2(960f, 44f);
                titleTmp.text = defaultHeader;
                headerText = titleTmp;
            }

            if (subtitleText == null)
            {
                TextMeshProUGUI subTmp = CreateText(
                    "HeaderSubtitleText",
                    headerGo.transform,
                    fontSource,
                    20f,
                    new Color(0.659f, 0.761f, 0.867f, 1f),
                    TextAlignmentOptions.Left);
                RectTransform sRect = subTmp.rectTransform;
                sRect.anchorMin = new Vector2(0f, 0.5f);
                sRect.anchorMax = new Vector2(0f, 0.5f);
                sRect.pivot = new Vector2(0f, 0.5f);
                sRect.anchoredPosition = new Vector2(48f, -24f);
                sRect.sizeDelta = new Vector2(1100f, 32f);
                subTmp.text = defaultSubtitle;
                subtitleText = subTmp;
            }

            if (settingsButton == null)
            {
                settingsButton = CreateButton(
                    "Btn_PageSettings",
                    headerGo.transform,
                    fontSource,
                    "设置",
                    21f,
                    SecondaryButtonBgColor,
                    new Vector2(148f, 52f),
                    out _);
                RectTransform rect = settingsButton.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(1f, 0.5f);
                rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(1f, 0.5f);
                rect.anchoredPosition = new Vector2(-236f, 0f);
            }

            if (returnToStartButton == null)
            {
                returnToStartButton = CreateButton(
                    "Btn_PageReturnStart",
                    headerGo.transform,
                    fontSource,
                    "返回主界面",
                    21f,
                    SecondaryButtonBgColor,
                    new Vector2(164f, 52f),
                    out _);
                RectTransform rect = returnToStartButton.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(1f, 0.5f);
                rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(1f, 0.5f);
                rect.anchoredPosition = new Vector2(-56f, 0f);
            }
        }

        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            TMP_Text fontSource,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            ApplyFont(tmp, fontSource);
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string label,
            float fontSize,
            Color bgColor,
            Vector2 size,
            out TextMeshProUGUI labelText)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = size;

            Image bg = go.GetComponent<Image>();
            bg.color = bgColor;

            Outline outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.55f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            labelText = CreateText("Label", go.transform, fontSource, fontSize, Color.white, TextAlignmentOptions.Center);
            RectTransform lRect = labelText.rectTransform;
            lRect.anchorMin = Vector2.zero;
            lRect.anchorMax = Vector2.one;
            lRect.offsetMin = new Vector2(12f, 8f);
            lRect.offsetMax = new Vector2(-12f, -8f);
            labelText.text = label ?? string.Empty;

            return go.GetComponent<Button>();
        }

        public static void ApplyFont(TMP_Text target, TMP_Text fontSource)
        {
            if (target == null)
            {
                return;
            }

            if (fontSource != null && fontSource.font != null)
            {
                target.font = fontSource.font;
                if (fontSource.fontSharedMaterial != null)
                {
                    target.fontSharedMaterial = fontSource.fontSharedMaterial;
                }

                return;
            }

            if (TMP_Settings.defaultFontAsset != null)
            {
                target.font = TMP_Settings.defaultFontAsset;
            }
        }

        /// <summary>
        /// 在运行时注入字体源（如 AlibabaPuHuiTi）后，同步刷新该独立页面下所有已创建的 TMP_Text，
        /// 避免 Awake 早于 SetFontSource 导致 FooterStatusText 等节点回退为 LiberationSans SDF 而缺字。
        /// </summary>
        public static void ApplyFontToHierarchy(GameObject root, TMP_Text fontSource)
        {
            if (root == null || fontSource == null || fontSource.font == null)
            {
                return;
            }

            TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                ApplyFont(texts[i], fontSource);
            }
        }

        public static void DestroyChildSafe(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(go);
            }
            else
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
