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
    /// T20/T24 独立全屏页面基座共用 UI 构建与文案辅助工具（1920x1200，统一 ASCII '>' 与中文，严禁 \u25B6）。
    /// 已统一委托至 TacticalUiTheme 实现深色科幻 Tactical Grid 风格与全屏根节点拉伸修复。
    /// </summary>
    internal static class IndependentPageUiHelper
    {
        public const float ReferenceWidth = TacticalUiTheme.ReferenceWidth;
        public const float ReferenceHeight = TacticalUiTheme.ReferenceHeight;
        public const float HeaderHeight = TacticalUiTheme.TopBarHeight;
        public const float FooterHeight = TacticalUiTheme.BottomBarHeight;
        public const string ActionArrow = TacticalUiTheme.ActionArrow;

        public static readonly Color BackdropColor = TacticalUiTheme.DeepBackdrop;
        public static readonly Color HeaderBarColor = TacticalUiTheme.TopBarBg;
        public static readonly Color CardBgColor = TacticalUiTheme.CardBg;
        public static readonly Color CardBorderColor = TacticalUiTheme.CyanSoft;
        public static readonly Color ButtonBgColor = TacticalUiTheme.PrimaryActionBg;
        public static readonly Color SecondaryButtonBgColor = TacticalUiTheme.SecondaryButtonBg;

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
            return TacticalUiTheme.EnsureFullScreenTacticalRoot(rootObj, addGridBackdrop: true);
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
            TacticalUiTheme.CreateTopStatusBar(
                parent,
                fontSource,
                ref headerText,
                ref subtitleText,
                ref settingsButton,
                ref returnToStartButton,
                defaultHeader,
                defaultSubtitle,
                out _,
                out _);
        }

        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            TMP_Text fontSource,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            return TacticalUiTheme.CreateText(name, parent, fontSource, fontSize, color, alignment);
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
            return TacticalUiTheme.CreateStyledButton(
                name,
                parent,
                fontSource,
                label,
                fontSize,
                bgColor,
                TacticalUiTheme.CyanSoft,
                size,
                out labelText);
        }

        public static void ApplyFont(TMP_Text target, TMP_Text fontSource)
        {
            TacticalUiTheme.ApplyFont(target, fontSource);
        }

        /// <summary>
        /// 在运行时注入字体源（如 AlibabaPuHuiTi）后，同步刷新该独立页面下所有已创建的 TMP_Text，
        /// 避免 Awake 早于 SetFontSource 导致 FooterStatusText 等节点回退为 LiberationSans SDF 而缺字。
        /// </summary>
        public static void ApplyFontToHierarchy(GameObject root, TMP_Text fontSource)
        {
            TacticalUiTheme.ApplyFontToHierarchy(root, fontSource);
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
