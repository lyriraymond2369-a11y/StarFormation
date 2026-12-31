using System;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T24 深色科幻 Tactical Grid 公共视觉主题与程序化 UI 构建工具（1920x1200，16:10）。
    /// 统一管理深蓝黑网格底纹、青色/琥珀金/灰蓝三态配色、列主序 3x3 敌人预览格、
    /// 安全中文字体解析（避免 LiberationSans SDF 缺字黄字）与全屏根节点拉伸修复。
    /// 严禁使用 \u25B6，统一使用 ASCII '>' 或中文文本。
    /// </summary>
    internal static class TacticalUiTheme
    {
        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1200f;
        public const float TopBarHeight = 88f;
        public const float BottomBarHeight = 76f;
        public const string ActionArrow = ">";

        // 背景与容器层级（深蓝黑）
        public static readonly Color DeepBackdrop = new Color(0.024f, 0.047f, 0.094f, 0.96f);
        public static readonly Color TopBarBg = new Color(0.039f, 0.071f, 0.137f, 0.98f);
        public static readonly Color BottomBarBg = new Color(0.035f, 0.063f, 0.125f, 0.98f);
        public static readonly Color PanelBg = new Color(0.047f, 0.086f, 0.165f, 0.95f);
        public static readonly Color CardBg = new Color(0.059f, 0.106f, 0.196f, 0.97f);
        public static readonly Color CardSelectedBg = new Color(0.078f, 0.184f, 0.302f, 0.98f);
        public static readonly Color InsetBg = new Color(0.031f, 0.059f, 0.118f, 0.96f);
        public static readonly Color LockedBg = new Color(0.043f, 0.063f, 0.110f, 0.88f);

        // 三大核心状态色
        // 青色发光：Current / Reachable / Selected / 主确认按钮
        public static readonly Color CyanGlow = new Color(0.220f, 0.741f, 0.973f, 1.0f);
        public static readonly Color CyanSoft = new Color(0.220f, 0.741f, 0.973f, 0.45f);
        public static readonly Color CyanFill = new Color(0.067f, 0.251f, 0.400f, 0.96f);
        public static readonly Color PrimaryActionBg = new Color(0.063f, 0.337f, 0.514f, 0.98f);

        // 琥珀金发光：Elite / Boss / Epic / 货币/星尘
        public static readonly Color AmberGlow = new Color(0.961f, 0.620f, 0.043f, 1.0f);
        public static readonly Color AmberBright = new Color(0.984f, 0.780f, 0.220f, 1.0f);
        public static readonly Color AmberFill = new Color(0.275f, 0.169f, 0.055f, 0.96f);

        // 灰蓝描边：Common / 未选中 / 锁定
        public static readonly Color SlateBorder = new Color(0.231f, 0.314f, 0.420f, 0.85f);
        public static readonly Color SlateMuted = new Color(0.463f, 0.557f, 0.675f, 1.0f);
        public static readonly Color SecondaryButtonBg = new Color(0.090f, 0.141f, 0.231f, 0.96f);

        // 节点语义辅助色
        public static readonly Color BossRed = new Color(0.957f, 0.247f, 0.369f, 1.0f);
        public static readonly Color BossFill = new Color(0.329f, 0.086f, 0.133f, 0.97f);
        public static readonly Color EmeraldGlow = new Color(0.204f, 0.827f, 0.600f, 1.0f);
        public static readonly Color EmeraldFill = new Color(0.075f, 0.255f, 0.204f, 0.96f);
        public static readonly Color VioletGlow = new Color(0.655f, 0.545f, 0.980f, 1.0f);
        public static readonly Color VioletFill = new Color(0.184f, 0.137f, 0.329f, 0.96f);

        // 文字色阶
        public static readonly Color TextPrimary = new Color(0.945f, 0.969f, 0.992f, 1.0f);
        public static readonly Color TextSecondary = new Color(0.710f, 0.808f, 0.910f, 1.0f);
        public static readonly Color TextMuted = new Color(0.490f, 0.592f, 0.710f, 1.0f);

        // T52 遗物星级与特殊机制 / 碎片化叙事配色（深空高对比度，突出 3★ 特殊机制定位）
        public static readonly Color RelicOneStarAccent = new Color(0.682f, 0.761f, 0.855f, 1.0f);
        public static readonly Color RelicOneStarFill = new Color(0.114f, 0.161f, 0.243f, 0.96f);
        public static readonly Color RelicTwoStarAccent = CyanGlow;
        public static readonly Color RelicTwoStarFill = CyanFill;
        public static readonly Color RelicThreeStarAccent = new Color(1.000f, 0.745f, 0.180f, 1.0f);
        public static readonly Color RelicThreeStarFill = new Color(0.325f, 0.141f, 0.055f, 0.98f);
        public static readonly Color RelicMechanismAccent = new Color(1.000f, 0.541f, 0.298f, 1.0f);
        public static readonly Color RelicMechanismFill = new Color(0.353f, 0.114f, 0.165f, 0.96f);
        public static readonly Color RelicLoreColor = new Color(0.569f, 0.659f, 0.769f, 0.92f);

        public const string RelicOneStarColorHex = "#CBD5E1";
        public const string RelicTwoStarColorHex = "#38BDF8";
        public const string RelicThreeStarColorHex = "#FFBE2E";
        public const string RelicMechanismColorHex = "#FF8A4C";
        public const string RelicLoreColorHex = "#91A8C4";

        // T76/T86 系列 Buff 顶部标签低对比青蓝 / 琥珀金 / 虚无冷紫暗蚀配色（深海蓝黑底协调）
        public const string BuffSeriesLabelColorHex = "#7DD3FC";
        public const string BuffSeriesVoidLabelColorHex = "#A78BFA";
        public static readonly Color BuffSeriesVoidAccent = new Color(0.655f, 0.545f, 0.980f, 1.0f);
        public static readonly Color BuffSeriesVoidFill = new Color(0.118f, 0.098f, 0.176f, 0.96f);
        public const string BuffMetaSeparatorColorHex = "#64748B";
        public const string BuffTierOneStarColorHex = "#CBD5E1";
        public const string BuffTierTwoStarColorHex = "#EAB308";
        public const string BuffTierThreeStarEventColorHex = "#F59E0B";
        public const string BuffTierFusionExColorHex = "#FBBF24";
        public const string BuffResonanceBadgeColorHex = "#FBBF24";
        public const int BuffSeriesTotalCount = 20;

        private static Texture2D _cachedGridTexture;
        private static TMP_FontAsset _cachedFallbackChineseFont;
        private static readonly System.Collections.Generic.Dictionary<BuffSeries, Sprite> CachedBuffSeriesSprites =
            new System.Collections.Generic.Dictionary<BuffSeries, Sprite>(9);

        /// <summary>
        /// 获取缓存的程序化 64x64 细网格线纹理（深蓝黑底 + 细网格线 + 节点交叉十字微光）。
        /// </summary>
        public static Texture2D GetOrCreateGridTexture()
        {
            if (_cachedGridTexture != null)
            {
                return _cachedGridTexture;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "TacticalGridPattern_64",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color bg = new Color(0.024f, 0.047f, 0.094f, 1f);
            Color minorLine = new Color(0.082f, 0.180f, 0.302f, 1f);
            Color crossHighlight = new Color(0.157f, 0.455f, 0.671f, 1f);

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color c = bg;
                    bool onBorder = x == 0 || y == 0;
                    bool onCross = (x == 0 && (y <= 3 || y >= size - 3))
                        || (y == 0 && (x <= 3 || x >= size - 3));
                    if (onCross)
                    {
                        c = crossHighlight;
                    }
                    else if (onBorder)
                    {
                        c = minorLine;
                    }

                    pixels[(y * size) + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedGridTexture = tex;
            return _cachedGridTexture;
        }

        /// <summary>
        /// 强制确保页面根节点为全屏 1920x1200（修复 Unity 默认 100x100 RectTransform 导致子元素被挤成竖条重叠的 Bug），
        /// 并附加程序化 Tactical Grid 细网格底纹层。
        /// </summary>
        public static RectTransform EnsureFullScreenTacticalRoot(GameObject rootObj, bool addGridBackdrop = true)
        {
            RectTransform rootRect = rootObj.GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = rootObj.AddComponent<RectTransform>();
            }

            if (rootRect.parent != null)
            {
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
                rootRect.localScale = Vector3.one;
            }
            else
            {
                rootRect.anchorMin = new Vector2(0.5f, 0.5f);
                rootRect.anchorMax = new Vector2(0.5f, 0.5f);
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.anchoredPosition = Vector2.zero;
                rootRect.sizeDelta = new Vector2(ReferenceWidth, ReferenceHeight);
                rootRect.localScale = Vector3.one;
            }

            Image bg = rootObj.GetComponent<Image>();
            if (bg == null)
            {
                bg = rootObj.AddComponent<Image>();
            }

            bg.color = DeepBackdrop;
            bg.raycastTarget = true;

            if (addGridBackdrop)
            {
                EnsureGridBackdropLayer(rootObj.transform);
            }

            return rootRect;
        }

        /// <summary>
        /// 在目标容器底层挂载程序化细网格线 RawImage（置于 Sibling 0，不遮挡交互）。
        /// </summary>
        public static RawImage EnsureGridBackdropLayer(Transform parent, float alpha = 0.85f)
        {
            Transform existing = parent.Find("TacticalGridBackdrop");
            if (existing != null)
            {
                RawImage existingImg = existing.GetComponent<RawImage>();
                if (existingImg != null)
                {
                    return existingImg;
                }
            }

            var gridGo = new GameObject("TacticalGridBackdrop", typeof(RectTransform), typeof(RawImage));
            gridGo.transform.SetParent(parent, false);
            gridGo.transform.SetAsFirstSibling();

            RectTransform rect = gridGo.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            RawImage raw = gridGo.GetComponent<RawImage>();
            raw.texture = GetOrCreateGridTexture();
            raw.uvRect = new Rect(0f, 0f, ReferenceWidth / 64f, ReferenceHeight / 64f);
            raw.color = new Color(1f, 1f, 1f, alpha);
            raw.raycastTarget = false;
            return raw;
        }

        /// <summary>
        /// 解析可用中文字体资产：优先使用注入的 fontSource，其次探测内存中已加载的中文字体（如 AlibabaPuHuiTi），
        /// 避免回退到不含中文的 LiberationSans SDF 导致缺字黄字警告。
        /// </summary>
        public static TMP_FontAsset ResolveFontAsset(TMP_Text fontSource, out Material sharedMaterial)
        {
            sharedMaterial = null;
            if (fontSource != null && fontSource.font != null)
            {
                sharedMaterial = fontSource.fontSharedMaterial;
                return fontSource.font;
            }

            if (_cachedFallbackChineseFont == null)
            {
                TMP_FontAsset[] loadedFonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                for (int i = 0; i < loadedFonts.Length; i++)
                {
                    TMP_FontAsset candidate = loadedFonts[i];
                    if (candidate == null || string.IsNullOrEmpty(candidate.name))
                    {
                        continue;
                    }

                    if (candidate.name.IndexOf("Alibaba", StringComparison.OrdinalIgnoreCase) >= 0
                        || candidate.name.IndexOf("PuHui", StringComparison.OrdinalIgnoreCase) >= 0
                        || candidate.name.IndexOf("Noto", StringComparison.OrdinalIgnoreCase) >= 0
                        || candidate.name.IndexOf("SourceHan", StringComparison.OrdinalIgnoreCase) >= 0
                        || candidate.name.IndexOf("CJK", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _cachedFallbackChineseFont = candidate;
                        break;
                    }
                }
            }

            if (_cachedFallbackChineseFont != null)
            {
                sharedMaterial = _cachedFallbackChineseFont.material;
                return _cachedFallbackChineseFont;
            }

            return TMP_Settings.defaultFontAsset;
        }

        public static void ApplyFont(TMP_Text target, TMP_Text fontSource)
        {
            if (target == null)
            {
                return;
            }

            TMP_FontAsset resolvedFont = ResolveFontAsset(fontSource, out Material sharedMat);
            if (resolvedFont != null)
            {
                target.font = resolvedFont;
                if (sharedMat != null)
                {
                    target.fontSharedMaterial = sharedMat;
                }
                else if (resolvedFont.material != null)
                {
                    target.fontSharedMaterial = resolvedFont.material;
                }
            }
        }

        public static void ApplyFontToHierarchy(GameObject root, TMP_Text fontSource)
        {
            if (root == null)
            {
                return;
            }

            TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                ApplyFont(texts[i], fontSource);
            }
        }

        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            TMP_Text fontSource,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment,
            bool richText = true,
            bool wrap = true)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            ApplyFont(tmp, fontSource);
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.richText = richText;
            tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Image CreatePanel(
            string name,
            Transform parent,
            Color fillColor,
            Color borderColor,
            float borderThickness = 1.5f,
            bool raycastTarget = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Outline));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.color = fillColor;
            img.raycastTarget = raycastTarget;

            Outline outline = go.GetComponent<Outline>();
            outline.effectColor = borderColor;
            outline.effectDistance = new Vector2(borderThickness, -borderThickness);
            return img;
        }

        public static Button CreateStyledButton(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string label,
            float fontSize,
            Color bgColor,
            Color borderColor,
            Vector2 size,
            out TextMeshProUGUI labelText,
            float borderThickness = 2f)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = size;

            Image bg = go.GetComponent<Image>();
            bg.color = bgColor;

            Outline outline = go.GetComponent<Outline>();
            outline.effectColor = borderColor;
            outline.effectDistance = new Vector2(borderThickness, -borderThickness);

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.14f, 1.18f, 1.24f, 1f);
            cb.pressedColor = new Color(0.82f, 0.90f, 0.98f, 1f);
            cb.disabledColor = new Color(0.55f, 0.58f, 0.64f, 0.72f);
            btn.colors = cb;

            labelText = CreateText("Label", go.transform, fontSource, fontSize, TextPrimary, TextAlignmentOptions.Center);
            RectTransform lRect = labelText.rectTransform;
            lRect.anchorMin = Vector2.zero;
            lRect.anchorMax = Vector2.one;
            lRect.offsetMin = new Vector2(12f, 6f);
            lRect.offsetMax = new Vector2(-12f, -6f);
            labelText.text = label ?? string.Empty;

            SfxController.AttachButtonSfx(btn);
            return btn;
        }

        /// <summary>
        /// 在顶部创建统一的 Tactical Grid 状态栏（标题、副标题、可选状态胶囊、设置与返回主界面按钮）。
        /// </summary>
        public static GameObject CreateTopStatusBar(
            Transform parent,
            TMP_Text fontSource,
            ref TMP_Text headerText,
            ref TMP_Text subtitleText,
            ref Button settingsButton,
            ref Button returnToStartButton,
            string defaultHeader,
            string defaultSubtitle,
            out TMP_Text hpPillText,
            out TMP_Text currencyPillText)
        {
            var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(parent, false);
            RectTransform headerRect = headerGo.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, TopBarHeight);
            headerGo.GetComponent<Image>().color = TopBarBg;

            // 底部分割线（青色细发光线）
            var dividerGo = new GameObject("TopDivider", typeof(RectTransform), typeof(Image));
            dividerGo.transform.SetParent(headerGo.transform, false);
            RectTransform dRect = dividerGo.GetComponent<RectTransform>();
            dRect.anchorMin = new Vector2(0f, 0f);
            dRect.anchorMax = new Vector2(1f, 0f);
            dRect.pivot = new Vector2(0.5f, 0f);
            dRect.anchoredPosition = Vector2.zero;
            dRect.sizeDelta = new Vector2(0f, 2f);
            Image dImg = dividerGo.GetComponent<Image>();
            dImg.color = CyanSoft;
            dImg.raycastTarget = false;

            if (headerText == null)
            {
                TextMeshProUGUI titleTmp = CreateText(
                    "HeaderTitleText",
                    headerGo.transform,
                    fontSource,
                    30f,
                    TextPrimary,
                    TextAlignmentOptions.Left,
                    richText: true,
                    wrap: false);
                RectTransform tRect = titleTmp.rectTransform;
                tRect.anchorMin = new Vector2(0f, 0.5f);
                tRect.anchorMax = new Vector2(0.40f, 0.5f);
                tRect.pivot = new Vector2(0f, 0.5f);
                tRect.offsetMin = new Vector2(36f, -4f);
                tRect.offsetMax = new Vector2(-12f, 34f);
                titleTmp.enableAutoSizing = true;
                titleTmp.fontSizeMin = 18f;
                titleTmp.fontSizeMax = 30f;
                titleTmp.overflowMode = TextOverflowModes.Ellipsis;
                titleTmp.text = defaultHeader;
                headerText = titleTmp;
            }

            if (subtitleText == null)
            {
                TextMeshProUGUI subTmp = CreateText(
                    "HeaderSubtitleText",
                    headerGo.transform,
                    fontSource,
                    18f,
                    TextSecondary,
                    TextAlignmentOptions.Left,
                    richText: true,
                    wrap: false);
                RectTransform sRect = subTmp.rectTransform;
                sRect.anchorMin = new Vector2(0f, 0.5f);
                sRect.anchorMax = new Vector2(0.40f, 0.5f);
                sRect.pivot = new Vector2(0f, 0.5f);
                sRect.offsetMin = new Vector2(36f, -32f);
                sRect.offsetMax = new Vector2(-12f, -6f);
                subTmp.enableAutoSizing = true;
                subTmp.fontSizeMin = 13f;
                subTmp.fontSizeMax = 18f;
                subTmp.overflowMode = TextOverflowModes.Ellipsis;
                subTmp.text = defaultSubtitle;
                subtitleText = subTmp;
            }

            // 顶部右侧信息/按钮组统一收口至 HorizontalLayoutGroup（固定 spacing 与 padding），避免窄窗口下挤压重叠
            var rightGroupGo = new GameObject("HeaderRightGroup", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            rightGroupGo.transform.SetParent(headerGo.transform, false);
            RectTransform rightGroupRect = rightGroupGo.GetComponent<RectTransform>();
            rightGroupRect.anchorMin = new Vector2(0.40f, 0f);
            rightGroupRect.anchorMax = new Vector2(1f, 1f);
            rightGroupRect.pivot = new Vector2(1f, 0.5f);
            rightGroupRect.offsetMin = new Vector2(12f, 0f);
            rightGroupRect.offsetMax = new Vector2(-28f, 0f);

            HorizontalLayoutGroup rightLayout = rightGroupGo.GetComponent<HorizontalLayoutGroup>();
            rightLayout.childAlignment = TextAnchor.MiddleRight;
            rightLayout.spacing = 12f;
            rightLayout.padding = new RectOffset(8, 8, 16, 16);
            rightLayout.childControlWidth = true;
            rightLayout.childControlHeight = false;
            rightLayout.childForceExpandWidth = false;
            rightLayout.childForceExpandHeight = false;

            // 状态胶囊：队伍 HP 进度条 + 星尘货币
            hpPillText = CreateStatusPill(
                "StatusPill_HP",
                rightGroupGo.transform,
                fontSource,
                Vector2.zero,
                new Vector2(220f, 44f),
                EmeraldGlow,
                "HP 100%  [状态良好]");
            ConfigureHeaderRightItem(hpPillText.transform.parent.gameObject, 150f, 220f, 44f);

            currencyPillText = CreateStatusPill(
                "StatusPill_Currency",
                rightGroupGo.transform,
                fontSource,
                Vector2.zero,
                new Vector2(176f, 44f),
                AmberBright,
                "星尘 120");
            ConfigureHeaderRightItem(currencyPillText.transform.parent.gameObject, 118f, 176f, 44f);

            if (settingsButton == null)
            {
                settingsButton = CreateStyledButton(
                    "Btn_PageSettings",
                    rightGroupGo.transform,
                    fontSource,
                    "设置",
                    19f,
                    SecondaryButtonBg,
                    SlateBorder,
                    new Vector2(108f, 46f),
                    out TextMeshProUGUI settingsLabel,
                    1.5f);
                ConfigureHeaderButtonLabel(settingsLabel, 14f, 19f);
                ConfigureHeaderRightItem(settingsButton.gameObject, 84f, 108f, 46f);
            }

            if (returnToStartButton == null)
            {
                returnToStartButton = CreateStyledButton(
                    "Btn_PageReturnStart",
                    rightGroupGo.transform,
                    fontSource,
                    "返回主界面",
                    19f,
                    SecondaryButtonBg,
                    SlateBorder,
                    new Vector2(142f, 46f),
                    out TextMeshProUGUI returnLabel,
                    1.5f);
                ConfigureHeaderButtonLabel(returnLabel, 13f, 19f);
                ConfigureHeaderRightItem(returnToStartButton.gameObject, 112f, 142f, 46f);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(rightGroupRect);
            return headerGo;
        }

        public static RectTransform GetHeaderRightGroup(GameObject headerGo)
        {
            if (headerGo == null)
            {
                return null;
            }

            Transform group = headerGo.transform.Find("HeaderRightGroup");
            return group as RectTransform;
        }

        public static LayoutElement ConfigureHeaderRightItem(
            GameObject itemGo,
            float minWidth,
            float preferredWidth,
            float height = 46f)
        {
            if (itemGo == null)
            {
                return null;
            }

            RectTransform rect = itemGo.GetComponent<RectTransform>();
            if (rect != null)
            {
                rect.sizeDelta = new Vector2(preferredWidth, height);
            }

            LayoutElement layout = itemGo.GetComponent<LayoutElement>();
            if (layout == null)
            {
                layout = itemGo.AddComponent<LayoutElement>();
            }

            layout.minWidth = minWidth;
            layout.preferredWidth = preferredWidth;
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleWidth = 0f;
            layout.flexibleHeight = 0f;
            return layout;
        }

        public static void ConfigureHeaderButtonLabel(TMP_Text label, float minFontSize = 13f, float maxFontSize = 19f)
        {
            if (label == null)
            {
                return;
            }

            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = minFontSize;
            label.fontSizeMax = maxFontSize;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }

        public static TextMeshProUGUI CreateStatusPill(
            string name,
            Transform parent,
            TMP_Text fontSource,
            Vector2 anchoredPos,
            Vector2 size,
            Color accentColor,
            string initialText)
        {
            Image pill = CreatePanel(name, parent, InsetBg, new Color(accentColor.r, accentColor.g, accentColor.b, 0.55f), 1.5f);
            RectTransform pRect = pill.rectTransform;
            pRect.anchorMin = new Vector2(0.5f, 0.5f);
            pRect.anchorMax = new Vector2(0.5f, 0.5f);
            pRect.pivot = new Vector2(0.5f, 0.5f);
            pRect.anchoredPosition = anchoredPos;
            pRect.sizeDelta = size;

            var barGo = new GameObject("AccentLeft", typeof(RectTransform), typeof(Image));
            barGo.transform.SetParent(pill.transform, false);
            RectTransform bRect = barGo.GetComponent<RectTransform>();
            bRect.anchorMin = new Vector2(0f, 0f);
            bRect.anchorMax = new Vector2(0f, 1f);
            bRect.pivot = new Vector2(0f, 0.5f);
            bRect.anchoredPosition = Vector2.zero;
            bRect.sizeDelta = new Vector2(5f, 0f);
            Image bImg = barGo.GetComponent<Image>();
            bImg.color = accentColor;
            bImg.raycastTarget = false;

            TextMeshProUGUI tmp = CreateText("Label", pill.transform, fontSource, 18f, TextPrimary, TextAlignmentOptions.Center, true, false);
            RectTransform tRect = tmp.rectTransform;
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = new Vector2(10f, 2f);
            tRect.offsetMax = new Vector2(-8f, -2f);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 13f;
            tmp.fontSizeMax = 18f;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.text = initialText;
            return tmp;
        }

        /// <summary>
        /// 创建插画占位框（深色 Tactical 描边容器 + 网格角标，留待 T26 替换为正式插画）。
        /// </summary>
        public static GameObject CreateArtworkPlaceholder(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string title,
            string subtitle,
            Color accentColor)
        {
            Image frame = CreatePanel(name, parent, InsetBg, new Color(accentColor.r, accentColor.g, accentColor.b, 0.55f), 2f);
            EnsureGridBackdropLayer(frame.transform, 0.55f);

            var topTag = CreateText("SlotTag", frame.transform, fontSource, 15f, accentColor, TextAlignmentOptions.Left, false, false);
            RectTransform tagRect = topTag.rectTransform;
            tagRect.anchorMin = new Vector2(0f, 1f);
            tagRect.anchorMax = new Vector2(1f, 1f);
            tagRect.pivot = new Vector2(0.5f, 1f);
            tagRect.anchoredPosition = new Vector2(0f, -12f);
            tagRect.sizeDelta = new Vector2(-32f, 24f);
            topTag.text = "[ ARTWORK SLOT // T26 ]";

            var centerTitle = CreateText("ArtworkTitle", frame.transform, fontSource, 28f, TextPrimary, TextAlignmentOptions.Center);
            RectTransform cRect = centerTitle.rectTransform;
            cRect.anchorMin = new Vector2(0f, 0.5f);
            cRect.anchorMax = new Vector2(1f, 0.5f);
            cRect.pivot = new Vector2(0.5f, 0.5f);
            cRect.anchoredPosition = new Vector2(0f, 14f);
            cRect.sizeDelta = new Vector2(-48f, 44f);
            centerTitle.text = title;

            var centerSub = CreateText("ArtworkSub", frame.transform, fontSource, 18f, TextMuted, TextAlignmentOptions.Center);
            RectTransform sRect = centerSub.rectTransform;
            sRect.anchorMin = new Vector2(0f, 0.5f);
            sRect.anchorMax = new Vector2(1f, 0.5f);
            sRect.pivot = new Vector2(0.5f, 0.5f);
            sRect.anchoredPosition = new Vector2(0f, -26f);
            sRect.sizeDelta = new Vector2(-64f, 44f);
            centerSub.text = subtitle;

            return frame.gameObject;
        }

        /// <summary>
        /// 获取节点类型对应的威胁度标签文本与颜色。
        /// </summary>
        public static void GetNodeThreatMeta(MapNodeType nodeType, out string threatLabel, out Color threatColor, out string rewardPreview)
        {
            switch (nodeType)
            {
                case MapNodeType.Battle:
                    threatLabel = "威胁度：常规 // STANDARD";
                    threatColor = CyanGlow;
                    rewardPreview = "星尘 +40  |  永久 Buff 3选1  |  援军招募";
                    break;
                case MapNodeType.Elite:
                    threatLabel = "威胁度：高危 // ELITE";
                    threatColor = AmberGlow;
                    rewardPreview = "星尘 +85  |  高星 Buff 3选1  |  遗物概率";
                    break;
                case MapNodeType.Boss:
                    threatLabel = "威胁度：极危 // SECTOR BOSS";
                    threatColor = BossRed;
                    rewardPreview = "三阶段主脑讨伐  |  必得遗物  |  通关结算";
                    break;
                case MapNodeType.Reward:
                    threatLabel = "威胁度：安全 // SUPPLY CACHE";
                    threatColor = EmeraldGlow;
                    rewardPreview = "免战直领  |  高档 Buff 3选1  |  补给遗物";
                    break;
                case MapNodeType.Event:
                    threatLabel = "威胁度：未知 // ANOMALY";
                    threatColor = VioletGlow;
                    rewardPreview = "星海奇遇分支  |  随机增益或特殊代价";
                    break;
                case MapNodeType.Shop:
                    threatLabel = "威胁度：安全 // OUTPOST";
                    threatColor = AmberBright;
                    rewardPreview = "星尘交易  |  商品 / 遗物 / 战备服务";
                    break;
                case MapNodeType.Rest:
                    threatLabel = "威胁度：安全 // CAMPFIRE";
                    threatColor = EmeraldGlow;
                    rewardPreview = "队伍生命恢复  |  战备强化整备";
                    break;
                default:
                    threatLabel = "威胁度：未知";
                    threatColor = SlateMuted;
                    rewardPreview = "探索未知星域节点";
                    break;
            }
        }

        /// <summary>
        /// 获取节点类型在 3x3 列主序敌人预览格中的占位分布（严格遵守列主序：前排 1/2/3、中排 4/5/6、后排 7/8/9）。
        /// 返回长度为 9 的字符串数组，索引 0..8 对应槽位 1..9，空字符串表示该格无敌军。
        /// </summary>
        public static string[] BuildEnemyFormationPreviewSlots(MapNodeType nodeType, int layerIndex)
        {
            var slots = new string[9];
            for (int i = 0; i < 9; i++)
            {
                slots[i] = string.Empty;
            }

            if (nodeType == MapNodeType.Boss)
            {
                slots[0] = "护盾A"; // 槽位 1（前排上）
                slots[2] = "护盾B"; // 槽位 3（前排下）
                slots[4] = "BOSS";  // 槽位 5（中排中）
                return slots;
            }

            if (nodeType == MapNodeType.Elite || (nodeType == MapNodeType.Battle && layerIndex >= 2))
            {
                slots[0] = "重甲A"; // 槽位 1（前排上）
                slots[2] = "重甲B"; // 槽位 3（前排下）
                slots[4] = "炮手";  // 槽位 5（中排中）
                slots[7] = "斥候";  // 槽位 8（后排中）
                return slots;
            }

            if (nodeType == MapNodeType.Battle)
            {
                slots[0] = "哨兵"; // 槽位 1（前排上）
                slots[1] = "步兵"; // 槽位 2（前排中）
                slots[3] = "射手"; // 槽位 4（中排上）
                return slots;
            }

            return slots;
        }

        /// <summary>
        /// 构建严格遵守列主序（前排 1/2/3、中排 4/5/6、后排 7/8/9）的 3x3 敌人阵型预览格。
        /// 输出 9 个格子的背景 Image 与文字 TMP_Text，索引 0..8 对应槽位 1..9。
        /// </summary>
        public static GameObject CreateColumnMajorEnemyGridPreview(
            Transform parent,
            TMP_Text fontSource,
            out Image[] cellImages,
            out TMP_Text[] cellTexts)
        {
            cellImages = new Image[9];
            cellTexts = new TMP_Text[9];

            Image container = CreatePanel("EnemyFormationGrid_3x3", parent, InsetBg, SlateBorder, 1.5f);
            RectTransform cRect = container.rectTransform;
            cRect.sizeDelta = new Vector2(372f, 256f);

            string[] colHeaders = { "前排 1-3", "中排 4-6", "后排 7-9" };
            const float cellW = 104f;
            const float cellH = 60f;
            const float gapX = 12f;
            const float gapY = 10f;
            float startX = -((cellW + gapX));
            float topY = 58f;

            for (int col = 0; col < 3; col++)
            {
                float x = startX + (col * (cellW + gapX));
                TextMeshProUGUI colLbl = CreateText(
                    $"ColHeader_{col}",
                    container.transform,
                    fontSource,
                    15f,
                    col == 0 ? CyanGlow : TextMuted,
                    TextAlignmentOptions.Center,
                    false,
                    false);
                RectTransform hRect = colLbl.rectTransform;
                hRect.anchorMin = new Vector2(0.5f, 0.5f);
                hRect.anchorMax = new Vector2(0.5f, 0.5f);
                hRect.pivot = new Vector2(0.5f, 0.5f);
                hRect.anchoredPosition = new Vector2(x, 104f);
                hRect.sizeDelta = new Vector2(cellW, 24f);
                colLbl.text = colHeaders[col];

                for (int row = 0; row < 3; row++)
                {
                    // 列主序：col 0 -> 槽位 1,2,3；col 1 -> 槽位 4,5,6；col 2 -> 槽位 7,8,9
                    int slotNumber = (col * 3) + row + 1;
                    int arrayIdx = slotNumber - 1;
                    float y = topY - (row * (cellH + gapY));

                    Image cell = CreatePanel($"GridSlot_{slotNumber}", container.transform, LockedBg, SlateBorder, 1.5f);
                    RectTransform rect = cell.rectTransform;
                    rect.anchorMin = new Vector2(0.5f, 0.5f);
                    rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = new Vector2(x, y);
                    rect.sizeDelta = new Vector2(cellW, cellH);

                    TextMeshProUGUI lbl = CreateText(
                        "Label",
                        cell.transform,
                        fontSource,
                        15f,
                        TextMuted,
                        TextAlignmentOptions.Center,
                        true,
                        true);
                    RectTransform lRect = lbl.rectTransform;
                    lRect.anchorMin = Vector2.zero;
                    lRect.anchorMax = Vector2.one;
                    lRect.offsetMin = new Vector2(4f, 4f);
                    lRect.offsetMax = new Vector2(-4f, -4f);
                    lbl.text = $"#{slotNumber}\n--";

                    cellImages[arrayIdx] = cell;
                    cellTexts[arrayIdx] = lbl;
                }
            }

            return container.gameObject;
        }

        public static void RefreshColumnMajorEnemyGridPreview(
            MapNodeType nodeType,
            int layerIndex,
            Image[] cellImages,
            TMP_Text[] cellTexts)
        {
            if (cellImages == null || cellTexts == null || cellImages.Length < 9 || cellTexts.Length < 9)
            {
                return;
            }

            string[] slots = BuildEnemyFormationPreviewSlots(nodeType, layerIndex);
            Color occupiedFill = nodeType == MapNodeType.Boss
                ? BossFill
                : (nodeType == MapNodeType.Elite ? AmberFill : CyanFill);
            Color occupiedBorder = nodeType == MapNodeType.Boss
                ? BossRed
                : (nodeType == MapNodeType.Elite ? AmberGlow : CyanGlow);

            for (int i = 0; i < 9; i++)
            {
                int slotNumber = i + 1;
                bool occupied = !string.IsNullOrEmpty(slots[i]);
                if (cellImages[i] != null)
                {
                    cellImages[i].color = occupied ? occupiedFill : LockedBg;
                    Outline outline = cellImages[i].GetComponent<Outline>();
                    if (outline != null)
                    {
                        outline.effectColor = occupied ? occupiedBorder : SlateBorder;
                    }
                }

                if (cellTexts[i] != null)
                {
                    cellTexts[i].color = occupied ? TextPrimary : TextMuted;
                    cellTexts[i].text = occupied
                        ? $"<size=13>#{slotNumber}</size>\n<b>{slots[i]}</b>"
                        : $"<size=13>#{slotNumber}</size>\n--";
                }
            }
        }

        public static Color GetRarityAccentColor(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return AmberGlow;
                case RarityTier.TwoStar:
                    return CyanGlow;
                default:
                    return SlateBorder;
            }
        }

        /// <summary>
        /// T76 集中定义：将 <see cref="BuffSeries"/> 纯枚举映射为 UI 层中文显示名（不污染 Core 层枚举）。
        /// </summary>
        public static string GetBuffSeriesDisplayName(BuffSeries series)
        {
            switch (series)
            {
                case BuffSeries.Collapse:
                    return "坍缩";
                case BuffSeries.Corrosion:
                    return "蚀变";
                case BuffSeries.FrostMirror:
                    return "霜镜";
                case BuffSeries.Bastion:
                    return "壁垒";
                case BuffSeries.OrbitShift:
                    return "变轨";
                case BuffSeries.Resonance:
                    return "谐振";
                case BuffSeries.TwinStar:
                    return "连星";
                case BuffSeries.Starfall:
                    return "星雨";
                case BuffSeries.Void:
                    return "虚无";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// T86：获取 Buff 系列标签十六进制色值（虚无系使用冷紫暗蚀配色，其余系列沿用低对比青蓝）。
        /// </summary>
        public static string GetBuffSeriesLabelColorHex(BuffSeries series)
        {
            return series == BuffSeries.Void ? BuffSeriesVoidLabelColorHex : BuffSeriesLabelColorHex;
        }

        /// <summary>
        /// T86：获取 Buff 系列强调色（虚无系使用冷紫暗蚀配色，其余系列沿用青色发光）。
        /// </summary>
        public static Color GetBuffSeriesAccentColor(BuffSeries series)
        {
            return series == BuffSeries.Void ? BuffSeriesVoidAccent : CyanGlow;
        }

        /// <summary>
        /// T77：获取 Buff 系列图标在 Resources 下的相对路径（如 <c>Art/BuffSeries/icon_series_collapse</c>）。
        /// </summary>
        public static string GetBuffSeriesIconResourcePath(BuffSeries series)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                return string.Empty;
            }

            return $"Art/BuffSeries/icon_series_{series.ToString().ToLowerInvariant()}";
        }

        /// <summary>
        /// T77：安全加载 Buff 系列图标 Sprite（带缓存与 Texture2D 兜底，资源缺失时静默返回 null 不报错）。
        /// </summary>
        public static Sprite LoadBuffSeriesIconSprite(BuffSeries series)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                return null;
            }

            if (CachedBuffSeriesSprites.TryGetValue(series, out Sprite cached) && cached != null)
            {
                return cached;
            }

            string path = GetBuffSeriesIconResourcePath(series);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            Sprite loaded = Resources.Load<Sprite>(path);
            if (loaded == null)
            {
                Texture2D tex = Resources.Load<Texture2D>(path);
                if (tex != null)
                {
                    loaded = Sprite.Create(
                        tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f),
                        100f);
                    loaded.name = $"{tex.name}_RuntimeSprite";
                }
            }

            if (loaded != null)
            {
                CachedBuffSeriesSprites[series] = loaded;
            }

            return loaded;
        }

        /// <summary>
        /// T77：提取 Buff 的主系列枚举（支持共鸣单选项 Buff 与普通系列 Buff，无系列时返回 None）。
        /// </summary>
        public static BuffSeries ResolvePrimaryBuffSeries(BuffDefinition buff)
        {
            if (buff == null)
            {
                return BuffSeries.None;
            }

            if (buff.IsResonanceBuff && BuffSeriesHelper.IsValidSeries(buff.ResonanceSeries))
            {
                return buff.ResonanceSeries;
            }

            if (buff.IsSeriesBuff && buff.SeriesPoints != null && buff.SeriesPoints.Count > 0)
            {
                return buff.SeriesPoints[0].Series;
            }

            return BuffSeries.None;
        }

        /// <summary>
        /// 格式化 Buff 的系列中文名（支持单系与双系，无系列的老数据回退原分类名）。
        /// 若传入 <paramref name="seriesOwnedCountProvider"/>，则在每个系列名旁附加 <c>(X/20)</c> 进度。
        /// </summary>
        public static string FormatBuffSeriesOrCategoryLabel(
            BuffDefinition buff,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            if (buff.IsResonanceBuff)
            {
                string resonanceSeriesName = GetBuffSeriesDisplayName(buff.ResonanceSeries);
                return !string.IsNullOrEmpty(resonanceSeriesName) ? resonanceSeriesName : "共鸣";
            }

            if (buff.IsSeriesBuff && buff.SeriesPoints != null && buff.SeriesPoints.Count > 0)
            {
                var names = new System.Collections.Generic.List<string>(buff.SeriesPoints.Count);
                for (int i = 0; i < buff.SeriesPoints.Count; i++)
                {
                    BuffSeries series = buff.SeriesPoints[i].Series;
                    string name = GetBuffSeriesDisplayName(series);
                    if (!string.IsNullOrEmpty(name))
                    {
                        if (seriesOwnedCountProvider != null)
                        {
                            int ownedCount = Mathf.Max(0, seriesOwnedCountProvider(series));
                            names.Add($"{name} ({ownedCount}/{BuffSeriesTotalCount})");
                        }
                        else
                        {
                            names.Add(name);
                        }
                    }
                }

                if (names.Count > 0)
                {
                    return string.Join(" / ", names);
                }
            }

            return BuffCatalog.FormatCategoryName(buff.Category);
        }

        /// <summary>
        /// 格式化 Buff 阶位/星级纯文本（共鸣：共鸣 · 4点/8点/12点；v2：1星 / 2星 / 事件 3星 / 融合 EX；v1 回退 RarityTier 中文标签）。
        /// </summary>
        public static string FormatBuffTierLabel(BuffDefinition buff)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            if (buff.IsResonanceBuff)
            {
                return $"共鸣 · {buff.ResonanceRequiredPoints}点";
            }

            if (buff.IsSeriesBuff)
            {
                switch (buff.Tier)
                {
                    case BuffTier.Star1:
                        return "1星";
                    case BuffTier.Star2:
                        return "2星";
                    case BuffTier.Star3Event:
                        return "事件 3星";
                    case BuffTier.FusionEx:
                        return "融合 EX";
                }
            }

            return RarityTierUtility.FormatLabel(buff.Rarity);
        }

        /// <summary>
        /// 格式化 Buff 阶位/星级富文本（低对比冷银灰/琥珀金风格，v1 保留 RarityTierUtility 富文本）。
        /// </summary>
        public static string FormatBuffTierRichText(BuffDefinition buff)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            if (buff.IsResonanceBuff)
            {
                return $"<color={BuffResonanceBadgeColorHex}><b>共鸣 · {buff.ResonanceRequiredPoints}点</b></color>";
            }

            if (buff.IsSeriesBuff)
            {
                switch (buff.Tier)
                {
                    case BuffTier.Star1:
                        return $"<color={BuffTierOneStarColorHex}>1星</color>";
                    case BuffTier.Star2:
                        return $"<color={BuffTierTwoStarColorHex}>2星</color>";
                    case BuffTier.Star3Event:
                        return $"<color={BuffTierThreeStarEventColorHex}><b>事件 3星</b></color>";
                    case BuffTier.FusionEx:
                        return $"<color={BuffTierFusionExColorHex}><b>融合 EX</b></color>";
                }
            }

            return RarityTierUtility.FormatRichTextLabel(buff.Rarity);
        }

        /// <summary>
        /// 格式化选 Buff 卡片顶部合并标签富文本：
        /// - 共鸣单选项 Buff：显示「系列名 | 共鸣 · 4点/8点/12点」；
        /// - v2 系列 Buff：传入 seriesOwnedCountProvider 时显示「坍缩 (X/20) | 1星」（双系各自显示进度），未传入时保持「坍缩 · 1星」兼容格式；
        /// - v1 无系列老数据：保留原「分类 | 星级」兜底格式。
        /// </summary>
        public static string FormatBuffBadgeRichText(
            BuffDefinition buff,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            if (buff.IsResonanceBuff)
            {
                string resonanceSeriesName = GetBuffSeriesDisplayName(buff.ResonanceSeries);
                string resonanceTierRich = FormatBuffTierRichText(buff);
                string resonanceColorHex = GetBuffSeriesLabelColorHex(buff.ResonanceSeries);
                return !string.IsNullOrEmpty(resonanceSeriesName)
                    ? $"<color={resonanceColorHex}>{resonanceSeriesName}</color> <color={BuffMetaSeparatorColorHex}>|</color> {resonanceTierRich}"
                    : resonanceTierRich;
            }

            if (buff.IsSeriesBuff && buff.SeriesPoints != null && buff.SeriesPoints.Count > 0)
            {
                string seriesName = FormatBuffSeriesOrCategoryLabel(buff, seriesOwnedCountProvider);
                string tierRich = FormatBuffTierRichText(buff);
                string sep = seriesOwnedCountProvider != null ? "|" : "·";
                string seriesColorHex = GetBuffSeriesLabelColorHex(ResolvePrimaryBuffSeries(buff));
                return $"<color={seriesColorHex}>{seriesName}</color> <color={BuffMetaSeparatorColorHex}>{sep}</color> {tierRich}";
            }

            string categoryName = BuffCatalog.FormatCategoryName(buff.Category);
            string rarityRich = RarityTierUtility.FormatRichTextLabel(buff.Rarity);
            return $"{categoryName} | {rarityRich}";
        }

        /// <summary>
        /// 格式化选 Buff 卡片顶部合并标签纯文本（用于旧版纯文本/按钮兜底）。
        /// </summary>
        public static string FormatBuffBadgePlainText(
            BuffDefinition buff,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            if (buff.IsResonanceBuff)
            {
                string resonanceSeriesName = GetBuffSeriesDisplayName(buff.ResonanceSeries);
                string resonanceTierLabel = FormatBuffTierLabel(buff);
                return !string.IsNullOrEmpty(resonanceSeriesName)
                    ? $"{resonanceSeriesName} | {resonanceTierLabel}"
                    : resonanceTierLabel;
            }

            if (buff.IsSeriesBuff && buff.SeriesPoints != null && buff.SeriesPoints.Count > 0)
            {
                string seriesName = FormatBuffSeriesOrCategoryLabel(buff, seriesOwnedCountProvider);
                string tierLabel = FormatBuffTierLabel(buff);
                string sep = seriesOwnedCountProvider != null ? "|" : "·";
                return $"{seriesName} {sep} {tierLabel}";
            }

            return $"{BuffCatalog.FormatCategoryName(buff.Category)} | {RarityTierUtility.FormatLabel(buff.Rarity)}";
        }

        /// <summary>
        /// 获取 Buff 卡片边框/高亮主色（共鸣、融合 EX 与事件 3星使用琥珀金，2星使用青蓝，1星使用灰蓝）。
        /// </summary>
        public static Color GetBuffAccentColor(BuffDefinition buff)
        {
            if (buff != null && buff.IsResonanceBuff)
            {
                return AmberBright;
            }

            if (buff != null && buff.IsSeriesBuff)
            {
                switch (buff.Tier)
                {
                    case BuffTier.FusionEx:
                        return AmberBright;
                    case BuffTier.Star3Event:
                        return AmberGlow;
                    case BuffTier.Star2:
                        return CyanGlow;
                    default:
                        return SlateBorder;
                }
            }

            return GetRarityAccentColor(buff != null ? buff.Rarity : RarityTier.OneStar);
        }

        /// <summary>获取遗物星级高对比度主色（3★ 特殊机制使用亮金高对比色，2★ 使用战术青，1★ 使用冷银灰）。</summary>
        public static Color GetRelicStarAccentColor(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return RelicThreeStarAccent;
                case RarityTier.TwoStar:
                    return RelicTwoStarAccent;
                default:
                    return RelicOneStarAccent;
            }
        }

        /// <summary>获取遗物星级徽章底色。</summary>
        public static Color GetRelicStarFillColor(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return RelicThreeStarFill;
                case RarityTier.TwoStar:
                    return RelicTwoStarFill;
                default:
                    return RelicOneStarFill;
            }
        }

        /// <summary>获取遗物星级富文本十六进制色码。</summary>
        public static string GetRelicStarColorHex(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return RelicThreeStarColorHex;
                case RarityTier.TwoStar:
                    return RelicTwoStarColorHex;
                default:
                    return RelicOneStarColorHex;
            }
        }

        /// <summary>格式化遗物星级角标纯文本（1★ / 2★ / 3★）。</summary>
        public static string FormatRelicStarBadge(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.OneStar:
                    return "1★";
                case RarityTier.TwoStar:
                    return "2★";
                case RarityTier.ThreeStar:
                    return "3★";
                default:
                    return $"{(int)rarity}★";
            }
        }

        /// <summary>获取遗物星级中文定位副标（1★ 基础遗物 / 2★ 进阶遗物 / 3★ 特殊机制）。</summary>
        public static string FormatRelicTierRoleLabel(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return "特殊机制";
                case RarityTier.TwoStar:
                    return "进阶遗物";
                default:
                    return "基础遗物";
            }
        }

        /// <summary>格式化带色标的遗物星级角标富文本。</summary>
        public static string FormatRelicStarBadgeRichText(RarityTier rarity, bool includeMechanismHint = false)
        {
            string hex = GetRelicStarColorHex(rarity);
            string star = FormatRelicStarBadge(rarity);
            if (includeMechanismHint && rarity == RarityTier.ThreeStar)
            {
                return $"<color={hex}><b>{star} · 特殊机制</b></color>";
            }

            return $"<color={hex}><b>{star}</b></color>";
        }

        /// <summary>规范化 3★ 特殊机制标签（若非空且未带【】，自动补齐【】）。</summary>
        public static string NormalizeSpecialMechanismTag(string specialMechanismTag)
        {
            if (string.IsNullOrWhiteSpace(specialMechanismTag))
            {
                return string.Empty;
            }

            string trimmed = specialMechanismTag.Trim();
            if (trimmed.StartsWith("【", StringComparison.Ordinal) && trimmed.EndsWith("】", StringComparison.Ordinal))
            {
                return trimmed;
            }

            return $"【{trimmed}】";
        }

        /// <summary>格式化高对比度的 3★ 特殊机制标签富文本。</summary>
        public static string FormatSpecialMechanismRichText(string specialMechanismTag)
        {
            string normalized = NormalizeSpecialMechanismTag(specialMechanismTag);
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            return $"<color={RelicMechanismColorHex}><b>{normalized}</b></color>";
        }

        /// <summary>格式化底部碎片化叙事文本（斜体 + 弱化冷星灰色）。</summary>
        public static string FormatRelicLoreRichText(string loreText, bool quote = false)
        {
            if (string.IsNullOrWhiteSpace(loreText))
            {
                return string.Empty;
            }

            string trimmed = loreText.Trim();
            string body = quote ? $"“{trimmed}”" : trimmed;
            return $"<i><color={RelicLoreColorHex}>{body}</color></i>";
        }

        /// <summary>当卡片/弹窗已单独展示 SpecialMechanismTag 徽章时，移除描述开头重复的同名机制标签前缀。</summary>
        public static string StripLeadingMechanismTag(string description, string specialMechanismTag)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return string.Empty;
            }

            string trimmedDesc = description.Trim();
            string normalizedTag = NormalizeSpecialMechanismTag(specialMechanismTag);
            if (!string.IsNullOrEmpty(normalizedTag)
                && trimmedDesc.StartsWith(normalizedTag, StringComparison.Ordinal))
            {
                string remainder = trimmedDesc.Substring(normalizedTag.Length).TrimStart(' ', '：', ':');
                if (!string.IsNullOrEmpty(remainder))
                {
                    return remainder;
                }
            }

            return trimmedDesc;
        }

        /// <summary>将遗物描述中的 SpecialMechanismTag 以高对比色高亮（用于富文本展示）。</summary>
        public static string HighlightSpecialMechanismInText(string formattedText, string specialMechanismTag)
        {
            if (string.IsNullOrEmpty(formattedText))
            {
                return string.Empty;
            }

            string normalizedTag = NormalizeSpecialMechanismTag(specialMechanismTag);
            if (string.IsNullOrEmpty(normalizedTag))
            {
                return formattedText;
            }

            string styledTag = FormatSpecialMechanismRichText(normalizedTag);
            return formattedText.Replace(normalizedTag, styledTag);
        }

        /// <summary>格式化遗物常驻基础属性加成摘要（无常驻加成时返回空字符串）。</summary>
        public static string FormatRelicPassiveBonusSummary(StatBonus bonus)
        {
            var parts = new System.Collections.Generic.List<string>(6);
            if (bonus.AttackFlat != 0) parts.Add($"ATK +{bonus.AttackFlat}");
            if (bonus.AttackPercent > 0.0001) parts.Add($"ATK +{Mathf.RoundToInt((float)(bonus.AttackPercent * 100.0))}%");
            if (bonus.DefenseFlat != 0) parts.Add($"DEF +{bonus.DefenseFlat}");
            if (bonus.MaxHpFlat != 0) parts.Add($"HP +{bonus.MaxHpFlat}");
            if (bonus.MaxHpPercent > 0.0001) parts.Add($"HP +{Mathf.RoundToInt((float)(bonus.MaxHpPercent * 100.0))}%");
            if (bonus.SpeedFlat != 0) parts.Add($"SPD +{bonus.SpeedFlat}");
            if (bonus.SpeedPercent > 0.0001) parts.Add($"SPD +{Mathf.RoundToInt((float)(bonus.SpeedPercent * 100.0))}%");
            if (bonus.DamageReductionFlat != 0) parts.Add($"减伤 +{bonus.DamageReductionFlat}");
            if (bonus.ArmorPierceFlat != 0) parts.Add($"破防 +{bonus.ArmorPierceFlat}");

            return parts.Count > 0 ? string.Join("  |  ", parts) : string.Empty;
        }

        public static string FormatNodeShortGlyph(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Battle:
                    return "战";
                case MapNodeType.Elite:
                    return "精";
                case MapNodeType.Event:
                    return "奇";
                case MapNodeType.Reward:
                    return "奖";
                case MapNodeType.Shop:
                    return "商";
                case MapNodeType.Rest:
                    return "休";
                case MapNodeType.Boss:
                    return "首";
                default:
                    return "?";
            }
        }
    }
}
