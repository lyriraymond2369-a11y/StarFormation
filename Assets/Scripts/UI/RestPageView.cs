using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24/T67 独立全屏休整/营地页（RestPageView，1920x1200 Tactical Grid 风格）：
    /// - 顶部状态栏（标题 + 星尘余额 + 设置/返回主界面）；
    /// - 中部营地插画占位框（深色描边容器）；
    /// - 下方 3 张等宽免费战术整备行动卡（1. 星尘补给 / 2. 下场战备 / 3. 遗物淬炼或免费系列强化）；
    /// - 底部状态提示 + 右下 SKIP / LEAVE &gt; 离开按钮。
    /// </summary>
    public sealed class RestPageView : MonoBehaviour
    {
        private sealed class OptionCardRefs
        {
            public Button Button;
            public Image Background;
            public Outline Border;
            public Image TopStrip;
            public TextMeshProUGUI TopTag;
            public Image EmblemPanel;
            public TextMeshProUGUI EmblemGlyph;
            public TextMeshProUGUI Title;
            public TextMeshProUGUI Description;
            public Image CtaBar;
            public TextMeshProUGUI CtaLabel;
        }

        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private Button healButton;
        [SerializeField] private Button enhanceButton;
        [SerializeField] private Button thirdOptionButton;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly OptionCardRefs[] _optionCards = new OptionCardRefs[RestRoomController.OptionCount];
        private TMP_Text _currencyPillText;
        private string _subtitlePrefix = "> 免费战备整备 3 选 1";
        private BuffFusionPanelView _fusionPanelView;
        private bool _initialized;

        public event Action<int> OptionSelected;
        public event Action<string> FusionConfirmed;
        public event Action HealRequested;
        public event Action EnhanceRequested;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string StatusText => statusText != null ? statusText.text : string.Empty;
        public string CurrencyPillText => _currencyPillText != null ? _currencyPillText.text : string.Empty;
        public Button HealButton => healButton;
        public Button EnhanceButton => enhanceButton;
        public Button ThirdOptionButton => thirdOptionButton;
        public Button ContinueButton => continueButton;
        public BuffFusionPanelView FusionPanelView => _fusionPanelView;

        public Button GetOptionButton(int index)
        {
            switch (index)
            {
                case 0:
                    return healButton;
                case 1:
                    return enhanceButton;
                case 2:
                    return thirdOptionButton;
                default:
                    return null;
            }
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (healButton != null)
            {
                healButton.onClick.RemoveListener(HandleOption0Clicked);
            }

            if (enhanceButton != null)
            {
                enhanceButton.onClick.RemoveListener(HandleOption1Clicked);
            }

            if (thirdOptionButton != null)
            {
                thirdOptionButton.onClick.RemoveListener(HandleOption2Clicked);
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

            if (_fusionPanelView != null)
            {
                _fusionPanelView.FuseRequested -= HandleFusionConfirmed;
                IndependentPageUiHelper.DestroyChildSafe(_fusionPanelView.gameObject);
                _fusionPanelView = null;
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
                healButton.onClick.AddListener(HandleOption0Clicked);
            }

            if (enhanceButton != null)
            {
                enhanceButton.onClick.AddListener(HandleOption1Clicked);
            }

            if (thirdOptionButton != null)
            {
                thirdOptionButton.onClick.AddListener(HandleOption2Clicked);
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
            _fusionPanelView?.SetFontSource(fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            if (!visible)
            {
                HideFusionPanel();
            }

            ResolveRoot().SetActive(visible);
        }

        /// <summary>T78 打开并渲染休整区免费 Buff 融合共享面板（复用 <see cref="BuffFusionPanelView"/>）。</summary>
        public void ShowFusionPanel(
            IReadOnlyList<ShopBuffFusionRecipeEvaluation> evaluations,
            int currentCurrency,
            Func<string, BuffDefinition> buffLookup = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null,
            string statusMessage = null)
        {
            InitializeIfNeeded();
            BuffFusionPanelView panel = EnsureFusionPanelView();
            panel.RenderRecipes(
                evaluations,
                isFreeMode: true,
                currentCurrency: currentCurrency,
                currentFusionCost: 0,
                buffLookup: buffLookup,
                seriesOwnedCountProvider: seriesOwnedCountProvider,
                statusMessage: statusMessage);
            panel.SetVisible(true);
        }

        /// <summary>T78 关闭休整区 Buff 融合共享面板。</summary>
        public void HideFusionPanel()
        {
            _fusionPanelView?.Hide();
        }

        /// <summary>
        /// 兼容入口：以默认免费整备 3 选 1 方案渲染休整节点。
        /// </summary>
        public void RenderRest(int layerNumber, int totalLayers, MapNodeData node)
        {
            var fallbackController = new RestRoomController();
            IReadOnlyList<RestPreparationOption> defaultOptions = fallbackController.GenerateOptions();
            RenderRestOptions(layerNumber, totalLayers, node, defaultOptions, currentCurrency: 0, roomTitle: null);
        }

        /// <summary>
        /// T67 渲染休整节点免费战术整备 3 选 1 行动卡。
        /// </summary>
        public void RenderRestOptions(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            IReadOnlyList<RestPreparationOption> options,
            int currentCurrency,
            string roomTitle = null)
        {
            InitializeIfNeeded();
            HideFusionPanel();

            if (headerText != null)
            {
                string pageLabel = string.IsNullOrWhiteSpace(roomTitle) ? "休整节点" : $"休整节点 · {roomTitle.Trim()}";
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, pageLabel);
            }

            _subtitlePrefix = node != null
                ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  免费战备整备 3 选 1"
                : "> 免费战备整备 3 选 1";
            UpdateCurrencyDisplay(currentCurrency);

            bool hasFreeFusionOption = false;
            if (options != null)
            {
                int count = Mathf.Min(options.Count, _optionCards.Length);
                for (int i = 0; i < count; i++)
                {
                    ApplyOptionToCard(_optionCards[i], options[i]);
                    if (options[i] != null && options[i].Kind == RestPreparationOptionKind.FreeBuffFusion)
                    {
                        hasFreeFusionOption = true;
                    }
                }
            }

            if (statusText != null)
            {
                statusText.text = hasFreeFusionOption
                    ? "> 免费整备 3 选 1（零星尘消耗）：已满足免费 Buff 融合条件，可免费融合 FusionEx 或选择其余整备项，或点击右下 SKIP / LEAVE > 离开"
                    : "> 免费整备 3 选 1（零星尘消耗）：当前未满足免费融合条件（需收集同系列 2 张前置 2★ 解锁 16 张 FusionEx 配方），已提供常规整备选项，或点击右下 SKIP / LEAVE > 离开";
            }

            SetActionButtonsInteractable(true);
        }

        /// <summary>T82 实时同步休整页右上角星尘角标与左上角副标题中的星尘余额。</summary>
        public void UpdateCurrencyDisplay(int currentCurrency)
        {
            int safeCurrency = Mathf.Max(0, currentCurrency);
            if (_currencyPillText != null)
            {
                _currencyPillText.text = $"星尘 {safeCurrency}";
            }

            if (subtitleText != null)
            {
                string prefix = string.IsNullOrWhiteSpace(_subtitlePrefix) ? "> 免费战备整备 3 选 1" : _subtitlePrefix;
                subtitleText.text = $"{prefix}  |  当前星尘：{safeCurrency}";
            }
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

            if (thirdOptionButton != null)
            {
                thirdOptionButton.interactable = interactable;
            }
        }

        private static void ApplyOptionToCard(OptionCardRefs card, RestPreparationOption option)
        {
            if (card == null || option == null)
            {
                return;
            }

            Color accent = ResolveOptionAccent(option);
            if (card.Background != null)
            {
                card.Background.color = TacticalUiTheme.CardBg;
            }

            if (card.Border != null)
            {
                card.Border.effectColor = accent;
            }

            if (card.TopStrip != null)
            {
                card.TopStrip.color = accent;
            }

            if (card.TopTag != null)
            {
                card.TopTag.text = option.TopTag;
                card.TopTag.color = accent;
            }

            if (card.EmblemPanel != null)
            {
                Outline emblemOutline = card.EmblemPanel.GetComponent<Outline>();
                if (emblemOutline != null)
                {
                    emblemOutline.effectColor = accent;
                }
            }

            if (card.EmblemGlyph != null)
            {
                card.EmblemGlyph.text = option.EmblemChar;
                card.EmblemGlyph.color = accent;
            }

            if (card.Title != null)
            {
                card.Title.text = $"<b>{option.Title}</b>";
                card.Title.color = TacticalUiTheme.TextPrimary;
            }

            if (card.Description != null)
            {
                card.Description.text = option.Description;
                card.Description.color = TacticalUiTheme.TextSecondary;
            }

            if (card.CtaBar != null)
            {
                card.CtaBar.color = new Color(accent.r * 0.25f, accent.g * 0.25f, accent.b * 0.25f, 0.92f);
                Outline ctaOutline = card.CtaBar.GetComponent<Outline>();
                if (ctaOutline != null)
                {
                    ctaOutline.effectColor = accent;
                }
            }

            if (card.CtaLabel != null)
            {
                card.CtaLabel.text = option.CtaText;
                card.CtaLabel.color = TacticalUiTheme.TextPrimary;
            }
        }

        private static Color ResolveOptionAccent(RestPreparationOption option)
        {
            switch (option.Kind)
            {
                case RestPreparationOptionKind.StardustSupply:
                    return TacticalUiTheme.EmeraldGlow;
                case RestPreparationOptionKind.NextBattlePrepBuff:
                    return TacticalUiTheme.CyanGlow;
                case RestPreparationOptionKind.RelicTemperOrBuffDraft:
                    return TacticalUiTheme.AmberGlow;
                case RestPreparationOptionKind.FreeBuffFusion:
                    return TacticalUiTheme.AmberBright;
                default:
                    return TacticalUiTheme.CyanGlow;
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
                    "> 免费战备整备 3 选 1",
                    out _,
                    out _currencyPillText);
            }

            if (healButton == null || enhanceButton == null || thirdOptionButton == null || continueButton == null)
            {
                // 中部：营地插画占位框（深色描边容器）
                GameObject artwork = TacticalUiTheme.CreateArtworkPlaceholder(
                    "CampfireIllustrationSlot",
                    rootObj.transform,
                    fontSourceText,
                    "STARPORT CAMPFIRE // 星港整备营地",
                    "星火营地战术整备终端（免费 3 选 1，零星尘消耗）",
                    TacticalUiTheme.EmeraldGlow);
                RectTransform artRect = artwork.GetComponent<RectTransform>();
                artRect.anchorMin = new Vector2(0.5f, 1f);
                artRect.anchorMax = new Vector2(0.5f, 1f);
                artRect.pivot = new Vector2(0.5f, 1f);
                artRect.anchoredPosition = new Vector2(0f, -(TacticalUiTheme.TopBarHeight + 28f));
                artRect.sizeDelta = new Vector2(1380f, 360f);

                // 下方：3 张等宽免费整备行动卡容器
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
                    _optionCards[0] = CreateActionCard(
                        "Btn_RestStardustSupply",
                        containerGo.transform,
                        new Vector2(-(cardW + gap), 0f),
                        new Vector2(cardW, cardH),
                        "SUPPLY // 资源补给",
                        "尘",
                        "星尘补给",
                        $"回收营地信标残余能源，免费领取 +{RestRoomController.DefaultStardustSupplyAmount} 星尘（用于商店采购与后续 Buff 融合）。",
                        $"> 免费领取 +{RestRoomController.DefaultStardustSupplyAmount} 星尘",
                        TacticalUiTheme.EmeraldGlow,
                        interactable: true);
                    healButton = _optionCards[0].Button;
                }

                if (enhanceButton == null)
                {
                    _optionCards[1] = CreateActionCard(
                        "Btn_RestNextBattlePrep",
                        containerGo.transform,
                        Vector2.zero,
                        new Vector2(cardW, cardH),
                        "PREP // 下场战备",
                        "备",
                        "下场战备·先手校频",
                        "下场战斗开战时，我方全体获得【速度提升-4】与【伤害提升-10】，战后自动清除。",
                        "> 免费注入下场战备",
                        TacticalUiTheme.CyanGlow,
                        interactable: true);
                    enhanceButton = _optionCards[1].Button;
                }

                if (thirdOptionButton == null)
                {
                    _optionCards[2] = CreateActionCard(
                        "Btn_RestTemperOrDraft",
                        containerGo.transform,
                        new Vector2(cardW + gap, 0f),
                        new Vector2(cardW, cardH),
                        "TEMPER // 遗物淬炼",
                        "淬",
                        "遗物淬炼 / 整备强化",
                        "免费淬炼已有 1★/2★ 遗物或免费抽取 1 项常规系列 Buff（无可用目标时安全切换为星尘补偿）。",
                        "> 免费整备强化",
                        TacticalUiTheme.AmberGlow,
                        interactable: true);
                    thirdOptionButton = _optionCards[2].Button;
                }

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

        private OptionCardRefs CreateActionCard(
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

            return new OptionCardRefs
            {
                Button = btn,
                Background = bg,
                Border = border,
                TopStrip = sImg,
                TopTag = topTag,
                EmblemPanel = emblem,
                EmblemGlyph = eGlyph,
                Title = titleTmp,
                Description = descTmp,
                CtaBar = ctaBar,
                CtaLabel = ctaLbl
            };
        }

        private BuffFusionPanelView EnsureFusionPanelView()
        {
            if (_fusionPanelView == null)
            {
                _fusionPanelView = BuffFusionPanelView.CreateRuntimePanel(
                    ResolveRoot().transform,
                    fontSourceText,
                    "RestBuffFusionPanel_Runtime");
                _fusionPanelView.FuseRequested += HandleFusionConfirmed;
            }

            return _fusionPanelView;
        }

        private void HandleFusionConfirmed(string targetFusionBuffId)
        {
            FusionConfirmed?.Invoke(targetFusionBuffId);
        }

        private void HandleOption0Clicked()
        {
            OptionSelected?.Invoke(0);
            HealRequested?.Invoke();
        }

        private void HandleOption1Clicked()
        {
            OptionSelected?.Invoke(1);
            EnhanceRequested?.Invoke();
        }

        private void HandleOption2Clicked()
        {
            OptionSelected?.Invoke(2);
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
