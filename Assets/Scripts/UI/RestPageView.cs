using System;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24 独立全屏休整/营地页（RestPageView，1920x1200 Tactical Grid 风格）：
    /// - 顶部状态栏（HP 进度条 + 标题 + 设置/返回主界面）；
    /// - 中部营地插画占位框（深色描边容器，留待 T26 换图）；
    /// - 下方 3 张等宽行动卡（Rest / Upgrade / 特殊锁定槽位）；
    /// - 底部状态提示 + 右下 SKIP / LEAVE &gt; 离开按钮。
    /// </summary>
    public sealed class RestPageView : MonoBehaviour
    {
        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private Button healButton;
        [SerializeField] private Button enhanceButton;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private bool _initialized;

        public event Action HealRequested;
        public event Action EnhanceRequested;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string StatusText => statusText != null ? statusText.text : string.Empty;
        public Button HealButton => healButton;
        public Button EnhanceButton => enhanceButton;
        public Button ContinueButton => continueButton;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (healButton != null)
            {
                healButton.onClick.RemoveListener(HandleHealClicked);
            }

            if (enhanceButton != null)
            {
                enhanceButton.onClick.RemoveListener(HandleEnhanceClicked);
            }

            if (continueButton != null)
            {
                continueButton.onClick.RemoveListener(HandleContinueClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

            if (healButton != null)
            {
                healButton.onClick.AddListener(HandleHealClicked);
            }

            if (enhanceButton != null)
            {
                enhanceButton.onClick.AddListener(HandleEnhanceClicked);
            }

            if (continueButton != null)
            {
                continueButton.onClick.AddListener(HandleContinueClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染休整节点顶部进度与营地行动卡。
        /// </summary>
        public void RenderRest(int layerNumber, int totalLayers, MapNodeData node)
        {
            InitializeIfNeeded();

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "休整节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  安全星港营地休整"
                    : "> 安全星港营地休整";
            }

            if (statusText != null)
            {
                statusText.text = "> 请选择休整行动：恢复全队生命、战备强化，或点击右下 SKIP / LEAVE > 直接离开";
            }

            SetActionButtonsInteractable(true);
        }

        public void SetRestFeedback(string message, bool disableActionButtons = true)
        {
            if (statusText != null && !string.IsNullOrWhiteSpace(message))
            {
                statusText.text = message;
            }

            if (disableActionButtons)
            {
                SetActionButtonsInteractable(false);
            }
        }

        private void SetActionButtonsInteractable(bool interactable)
        {
            if (healButton != null)
            {
                healButton.interactable = interactable;
            }

            if (enhanceButton != null)
            {
                enhanceButton.interactable = interactable;
            }
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        private void EnsureDefaultLayout()
        {
            GameObject rootObj = ResolveRoot();
            TacticalUiTheme.EnsureFullScreenTacticalRoot(rootObj, addGridBackdrop: true);

            if (headerText == null || subtitleText == null)
            {
                TacticalUiTheme.CreateTopStatusBar(
                    rootObj.transform,
                    fontSourceText,
                    ref headerText,
                    ref subtitleText,
                    ref settingsButton,
                    ref returnToStartButton,
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "休整节点"),
                    "> 安全星港营地休整",
                    out _,
                    out _);
            }

            if (healButton == null || enhanceButton == null || continueButton == null)
            {
                // 中部：营地插画占位框（深色描边容器，留待 T26 换图）
                GameObject artwork = TacticalUiTheme.CreateArtworkPlaceholder(
                    "CampfireIllustrationSlot",
                    rootObj.transform,
                    fontSourceText,
                    "STARPORT CAMPFIRE // 星港休整营地",
                    "营地氛围插画占位容器（T26 正式美术替换口）",
                    TacticalUiTheme.EmeraldGlow);
                RectTransform artRect = artwork.GetComponent<RectTransform>();
                artRect.anchorMin = new Vector2(0.5f, 1f);
                artRect.anchorMax = new Vector2(0.5f, 1f);
                artRect.pivot = new Vector2(0.5f, 1f);
                artRect.anchoredPosition = new Vector2(0f, -(TacticalUiTheme.TopBarHeight + 28f));
                artRect.sizeDelta = new Vector2(1380f, 360f);

                // 下方：3 张等宽行动卡容器
                var containerGo = new GameObject("RestActionCardsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                RectTransform containerRect = containerGo.GetComponent<RectTransform>();
                containerRect.anchorMin = new Vector2(0.5f, 0.5f);
                containerRect.anchorMax = new Vector2(0.5f, 0.5f);
                containerRect.pivot = new Vector2(0.5f, 0.5f);
                containerRect.anchoredPosition = new Vector2(0f, -186f);
                containerRect.sizeDelta = new Vector2(1380f, 370f);

                const float cardW = 432f;
                const float cardH = 356f;
                const float gap = 42f;

                if (healButton == null)
                {
                    healButton = CreateActionCard(
                        "Btn_RestHeal",
                        containerGo.transform,
                        new Vector2(-(cardW + gap), 0f),
                        new Vector2(cardW, cardH),
                        "REST // 营地休整",
                        "休",
                        "恢复全队状态",
                        "回复我方全体星灵生命值与备战精力，为下一战做好准备。",
                        "> 选择恢复",
                        TacticalUiTheme.EmeraldGlow,
                        interactable: true);
                }

                if (enhanceButton == null)
                {
                    enhanceButton = CreateActionCard(
                        "Btn_RestEnhance",
                        containerGo.transform,
                        Vector2.zero,
                        new Vector2(cardW, cardH),
                        "UPGRADE // 战备强化",
                        "强",
                        "磨砺星灵战意",
                        "整备当前阵型并强化核心战备参数（强化回调已就绪）。",
                        "> 选择强化",
                        TacticalUiTheme.AmberGlow,
                        interactable: true);
                }

                // 第 3 张：特殊锁定槽位（与设计稿 3 卡布局一致）
                CreateActionCard(
                    "Card_RestSpecialLocked",
                    containerGo.transform,
                    new Vector2(cardW + gap, 0f),
                    new Vector2(cardW, cardH),
                    "SPECIAL // 特殊协议",
                    "锁",
                    "星阵秘仪 [未解锁]",
                    "需持有特定遗物或解锁高阶星港权限后方可启用此行动槽位。",
                    "[ LOCKED ]",
                    TacticalUiTheme.SlateBorder,
                    interactable: false);

                // 底部状态与右下 SKIP / LEAVE > 栏
                var bottomBar = new GameObject("RestBottomBar", typeof(RectTransform), typeof(Image));
                bottomBar.transform.SetParent(rootObj.transform, false);
                RectTransform bbRect = bottomBar.GetComponent<RectTransform>();
                bbRect.anchorMin = new Vector2(0f, 0f);
                bbRect.anchorMax = new Vector2(1f, 0f);
                bbRect.pivot = new Vector2(0.5f, 0f);
                bbRect.anchoredPosition = Vector2.zero;
                bbRect.sizeDelta = new Vector2(0f, 92f);
                bottomBar.GetComponent<Image>().color = TacticalUiTheme.BottomBarBg;

                if (statusText == null)
                {
                    TextMeshProUGUI stTmp = TacticalUiTheme.CreateText(
                        "RestStatusText",
                        bottomBar.transform,
                        fontSourceText,
                        19f,
                        TacticalUiTheme.TextSecondary,
                        TextAlignmentOptions.Left,
                        false,
                        false);
                    RectTransform sRect = stTmp.rectTransform;
                    sRect.anchorMin = new Vector2(0f, 0.5f);
                    sRect.anchorMax = new Vector2(0.75f, 0.5f);
                    sRect.pivot = new Vector2(0f, 0.5f);
                    sRect.anchoredPosition = new Vector2(40f, 0f);
                    sRect.sizeDelta = new Vector2(-40f, 34f);
                    statusText = stTmp;
                }

                if (continueButton == null)
                {
                    continueButton = TacticalUiTheme.CreateStyledButton(
                        "Btn_RestContinue",
                        bottomBar.transform,
                        fontSourceText,
                        "SKIP / LEAVE >",
                        21f,
                        TacticalUiTheme.PrimaryActionBg,
                        TacticalUiTheme.CyanGlow,
                        new Vector2(248f, 54f),
                        out _,
                        2f);
                    RectTransform btnRect = continueButton.GetComponent<RectTransform>();
                    btnRect.anchorMin = new Vector2(1f, 0.5f);
                    btnRect.anchorMax = new Vector2(1f, 0.5f);
                    btnRect.pivot = new Vector2(1f, 0.5f);
                    btnRect.anchoredPosition = new Vector2(-40f, 0f);
                }
            }
        }

        private Button CreateActionCard(
            string name,
            Transform parent,
            Vector2 anchoredPos,
            Vector2 size,
            string topTagText,
            string emblemChar,
            string title,
            string description,
            string ctaText,
            Color accent,
            bool interactable)
        {
            var cardGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(parent, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = cardGo.GetComponent<Image>();
            bg.color = interactable ? TacticalUiTheme.CardBg : TacticalUiTheme.LockedBg;

            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = accent;
            border.effectDistance = new Vector2(2f, -2f);

            var stripGo = new GameObject("TopStrip", typeof(RectTransform), typeof(Image));
            stripGo.transform.SetParent(cardGo.transform, false);
            RectTransform sRect = stripGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 1f);
            sRect.anchorMax = new Vector2(1f, 1f);
            sRect.pivot = new Vector2(0.5f, 1f);
            sRect.anchoredPosition = Vector2.zero;
            sRect.sizeDelta = new Vector2(0f, 6f);
            Image sImg = stripGo.GetComponent<Image>();
            sImg.color = accent;
            sImg.raycastTarget = false;

            TextMeshProUGUI topTag = TacticalUiTheme.CreateText(
                "TopTag",
                cardGo.transform,
                fontSourceText,
                15f,
                interactable ? accent : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform ttRect = topTag.rectTransform;
            ttRect.anchorMin = new Vector2(0f, 1f);
            ttRect.anchorMax = new Vector2(1f, 1f);
            ttRect.pivot = new Vector2(0.5f, 1f);
            ttRect.anchoredPosition = new Vector2(0f, -18f);
            ttRect.sizeDelta = new Vector2(-36f, 24f);
            topTag.text = topTagText;

            Image emblem = TacticalUiTheme.CreatePanel("Emblem", cardGo.transform, TacticalUiTheme.InsetBg, accent, 1.5f);
            RectTransform eRect = emblem.rectTransform;
            eRect.anchorMin = new Vector2(0.5f, 1f);
            eRect.anchorMax = new Vector2(0.5f, 1f);
            eRect.pivot = new Vector2(0.5f, 1f);
            eRect.anchoredPosition = new Vector2(0f, -52f);
            eRect.sizeDelta = new Vector2(72f, 72f);

            TextMeshProUGUI eGlyph = TacticalUiTheme.CreateText(
                "EmblemGlyph",
                emblem.transform,
                fontSourceText,
                32f,
                interactable ? accent : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform egRect = eGlyph.rectTransform;
            egRect.anchorMin = Vector2.zero;
            egRect.anchorMax = Vector2.one;
            egRect.offsetMin = Vector2.zero;
            egRect.offsetMax = Vector2.zero;
            eGlyph.text = emblemChar;

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                cardGo.transform,
                fontSourceText,
                25f,
                interactable ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 1f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.pivot = new Vector2(0.5f, 1f);
            tRect.anchoredPosition = new Vector2(0f, -138f);
            tRect.sizeDelta = new Vector2(-40f, 34f);
            titleTmp.text = $"<b>{title}</b>";

            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "Desc",
                cardGo.transform,
                fontSourceText,
                18f,
                interactable ? TacticalUiTheme.TextSecondary : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Top,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 1f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.pivot = new Vector2(0.5f, 1f);
            dRect.anchoredPosition = new Vector2(0f, -182f);
            dRect.sizeDelta = new Vector2(-48f, 84f);
            descTmp.text = description;

            Image ctaBar = TacticalUiTheme.CreatePanel(
                "CtaBar",
                cardGo.transform,
                interactable ? new Color(accent.r * 0.25f, accent.g * 0.25f, accent.b * 0.25f, 0.92f) : TacticalUiTheme.InsetBg,
                accent,
                1.5f);
            RectTransform ctaRect = ctaBar.rectTransform;
            ctaRect.anchorMin = new Vector2(0f, 0f);
            ctaRect.anchorMax = new Vector2(1f, 0f);
            ctaRect.pivot = new Vector2(0.5f, 0f);
            ctaRect.anchoredPosition = new Vector2(0f, 20f);
            ctaRect.sizeDelta = new Vector2(-48f, 46f);

            TextMeshProUGUI ctaLbl = TacticalUiTheme.CreateText(
                "CtaLabel",
                ctaBar.transform,
                fontSourceText,
                19f,
                interactable ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform clRect = ctaLbl.rectTransform;
            clRect.anchorMin = Vector2.zero;
            clRect.anchorMax = Vector2.one;
            clRect.offsetMin = Vector2.zero;
            clRect.offsetMax = Vector2.zero;
            ctaLbl.text = ctaText;

            Button btn = cardGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.interactable = interactable;
            return btn;
        }

        private void HandleHealClicked()
        {
            HealRequested?.Invoke();
        }

        private void HandleEnhanceClicked()
        {
            EnhanceRequested?.Invoke();
        }

        private void HandleContinueClicked()
        {
            ContinueRequested?.Invoke();
        }

        private void HandleSettingsClicked()
        {
            SettingsRequested?.Invoke();
        }

        private void HandleReturnToStartClicked()
        {
            ReturnToStartRequested?.Invoke();
        }
    }
}
