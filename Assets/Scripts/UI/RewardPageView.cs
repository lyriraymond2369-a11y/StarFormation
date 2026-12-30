using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24 独立全屏战后奖励与祝福三选一页（RewardPageView，1920x1200 Tactical Grid 风格）：
    /// - 融合战后奖励列表条（上方纵向星尘/援军/遗物条）与祝福三选一大卡（下方 3 张等宽大卡）；
    /// - 卡片包含顶部稀有度与分类标签、居中徽章框、标题、描述、底部词条小标签及 SELECT / SELECTED 状态；
    /// - 底部三键：刷新 / 确认选择 / SKIP ALL &gt;；点击卡片或确认选择均可领取 Buff 并回调推进。
    /// </summary>
    public sealed class RewardPageView : MonoBehaviour
    {
        private sealed class CardHoverRelay : MonoBehaviour, IPointerEnterHandler
        {
            private Action _onHovered;

            public void Bind(Action onHovered)
            {
                _onHovered = onHovered;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _onHovered?.Invoke();
            }
        }

        private sealed class BuffCardEntry
        {
            public string BuffId;
            public Color BaseAccent;
            public GameObject Root;
            public Button Button;
            public Image Background;
            public Outline Border;
            public Image CtaBar;
            public TMP_Text CtaLabel;
            public TMP_Text LabelText;
        }

        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text relicBannerText;
        [SerializeField] private RectTransform cardsContainer;
        [SerializeField] private Button skipButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<BuffCardEntry> _renderedCards = new List<BuffCardEntry>(3);
        private readonly List<string> _introDialogueLines = new List<string>(4);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private bool _initialized;

        private GameObject _rewardListPanelRoot;
        private GameObject _bottomActionBarRoot;
        private GameObject _introDialogueRoot;
        private TMP_Text _introDialogueTitleText;
        private TMP_Text _introDialogueBodyText;
        private Button _introContinueButton;
        private Action _introOnComplete;
        private int _introDialogueIndex;
        private bool _isIntroDialogueActive;

        private TMP_Text _goldRewardRowText;
        private TMP_Text _recruitRewardRowText;
        private GameObject _relicRowRoot;
        private Button _confirmButton;
        private Button _refreshButton;
        private TMP_Text _footerHintText;
        private string _highlightedBuffId;

        public event Action<string> BuffSelected;
        public event Action SkipRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string BannerText => relicBannerText != null ? relicBannerText.text : string.Empty;
        public int RenderedChoiceCount => _renderedCards.Count;
        public Button SkipButton => skipButton;
        public bool IsIntroDialogueActive => _isIntroDialogueActive;
        public string IntroDialogueText => _introDialogueBodyText != null ? _introDialogueBodyText.text : string.Empty;
        public Button IntroContinueButton => _introContinueButton;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (skipButton != null)
            {
                skipButton.onClick.RemoveListener(HandleSkipClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }

            if (_confirmButton != null)
            {
                _confirmButton.onClick.RemoveListener(HandleConfirmClicked);
            }

            if (_refreshButton != null)
            {
                _refreshButton.onClick.RemoveListener(HandleRefreshClicked);
            }

            if (_introContinueButton != null)
            {
                _introContinueButton.onClick.RemoveListener(HandleIntroContinueClicked);
            }

            ClearCards();
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

            if (skipButton != null)
            {
                skipButton.onClick.AddListener(HandleSkipClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }

            if (_confirmButton != null)
            {
                _confirmButton.onClick.AddListener(HandleConfirmClicked);
            }

            if (_refreshButton != null)
            {
                _refreshButton.onClick.AddListener(HandleRefreshClicked);
            }

            if (_introContinueButton != null)
            {
                _introContinueButton.onClick.AddListener(HandleIntroContinueClicked);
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
        /// 渲染独立奖励页的层数标题、上方战后奖励列表条与下方 3 选 1 祝福大卡。
        /// 可选传入 introDialogue 在展示奖励卡前播放一段居中深空叙事对话（默认 null 保持原直接出卡行为）。
        /// </summary>
        public void RenderRewards(
            int layerNumber,
            int totalLayers,
            string nodeTitle,
            IReadOnlyList<BuffDefinition> choices,
            Func<string, int> stackCountProvider = null,
            RelicDefinition grantedRelic = null,
            string bannerOverride = null,
            string introDialogue = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            InitializeIfNeeded();
            DismissIntroDialogueImmediate();
            ClearCards();
            _highlightedBuffId = null;

            string effectiveTitle = string.IsNullOrWhiteSpace(nodeTitle) ? "奖励节点" : nodeTitle.Trim();
            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, effectiveTitle);
            }

            if (subtitleText != null)
            {
                subtitleText.text = "> 请从以下祝福 / 永久强化中选择 1 项领取（也可点击右下 SKIP ALL > 跳过）";
            }

            if (_goldRewardRowText != null)
            {
                int dustBonus = 40 + (Mathf.Max(1, layerNumber) * 10);
                _goldRewardRowText.text = $"[星尘补给]  获得 +{dustBonus} 星尘（已自动纳入战利品清单）";
            }

            if (_recruitRewardRowText != null)
            {
                _recruitRewardRowText.text = "[援军抽卡]  领取或跳过祝福后，将自动补充 1 名新星灵至备战池";
            }

            if (relicBannerText != null)
            {
                if (!string.IsNullOrWhiteSpace(bannerOverride))
                {
                    relicBannerText.text = bannerOverride;
                    relicBannerText.gameObject.SetActive(true);
                    if (_relicRowRoot != null) _relicRowRoot.SetActive(true);
                }
                else if (grantedRelic != null)
                {
                    relicBannerText.text =
                        $"> 获得遗物：【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】 {grantedRelic.EffectTag}";
                    relicBannerText.gameObject.SetActive(true);
                    if (_relicRowRoot != null) _relicRowRoot.SetActive(true);
                }
                else
                {
                    relicBannerText.text = string.Empty;
                    relicBannerText.gameObject.SetActive(false);
                    if (_relicRowRoot != null) _relicRowRoot.SetActive(false);
                }
            }

            int count = choices != null ? choices.Count : 0;
            if (count == 0)
            {
                if (_confirmButton != null) _confirmButton.interactable = false;
                return;
            }

            const float cardWidth = 446f;
            const float cardHeight = 524f;
            const float cardSpacing = 44f;
            float totalWidth = (count * cardWidth) + ((count - 1) * cardSpacing);
            float startX = (-totalWidth * 0.5f) + (cardWidth * 0.5f);

            for (int i = 0; i < count; i++)
            {
                BuffDefinition buff = choices[i];
                if (buff == null)
                {
                    continue;
                }

                int stacks = stackCountProvider != null ? stackCountProvider(buff.BuffId) : 0;
                float x = startX + (i * (cardWidth + cardSpacing));
                SpawnBuffCard(buff, stacks, new Vector2(x, 0f), new Vector2(cardWidth, cardHeight), seriesOwnedCountProvider);
            }

            if (_renderedCards.Count > 0)
            {
                SetHighlightedCard(_renderedCards[0].BuffId);
            }

            if (_footerHintText != null)
            {
                _footerHintText.text = "> 点击卡片直接领取，或点击底部“确认选择 >”完成祝福装配";
            }

            if (!string.IsNullOrWhiteSpace(introDialogue))
            {
                ShowIntroDialogueBeforeRewards(effectiveTitle, new[] { introDialogue });
            }
        }

        /// <summary>
        /// T26.5 奖励 UI 事件化（先对话、后弹奖励卡）：
        /// 折叠战利品清单与祝福三选一大卡，展示居中深空叙事对话卡；逐句推进完毕后自动展开奖励内容并触发音效。
        /// </summary>
        public void ShowIntroDialogueBeforeRewards(
            string title,
            IReadOnlyList<string> dialogueLines,
            Action onComplete = null)
        {
            InitializeIfNeeded();

            _introDialogueLines.Clear();
            if (dialogueLines != null)
            {
                for (int i = 0; i < dialogueLines.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(dialogueLines[i]))
                    {
                        _introDialogueLines.Add(dialogueLines[i]);
                    }
                }
            }

            if (_introDialogueLines.Count == 0)
            {
                DismissIntroDialogueImmediate();
                onComplete?.Invoke();
                return;
            }

            _introDialogueIndex = 0;
            _introOnComplete = onComplete;
            _isIntroDialogueActive = true;

            SetRewardsContentVisible(false);

            if (_introDialogueTitleText != null)
            {
                _introDialogueTitleText.text = !string.IsNullOrWhiteSpace(title)
                    ? title.Trim()
                    : "星轨补给讯号";
            }

            if (_introDialogueBodyText != null)
            {
                _introDialogueBodyText.text = _introDialogueLines[0];
            }

            if (_introDialogueRoot != null)
            {
                _introDialogueRoot.SetActive(true);
            }
        }

        private void SetRewardsContentVisible(bool visible)
        {
            if (_rewardListPanelRoot != null)
            {
                _rewardListPanelRoot.SetActive(visible);
            }

            if (cardsContainer != null)
            {
                cardsContainer.gameObject.SetActive(visible);
            }

            if (_bottomActionBarRoot != null)
            {
                _bottomActionBarRoot.SetActive(visible);
            }
        }

        private void DismissIntroDialogueImmediate()
        {
            _introDialogueLines.Clear();
            _introDialogueIndex = 0;
            _introOnComplete = null;
            _isIntroDialogueActive = false;

            if (_introDialogueRoot != null)
            {
                _introDialogueRoot.SetActive(false);
            }

            SetRewardsContentVisible(true);
        }

        public bool TryGetBuffButton(string buffId, out Button button)
        {
            if (!string.IsNullOrWhiteSpace(buffId))
            {
                string trimmed = buffId.Trim();
                for (int i = 0; i < _renderedCards.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_renderedCards[i].BuffId, trimmed))
                    {
                        button = _renderedCards[i].Button;
                        return button != null;
                    }
                }
            }

            button = null;
            return false;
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
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "奖励节点"),
                    "> 请选择 1 项永久强化祝福",
                    out _,
                    out _);
            }

            // 上方：纵向战后奖励列表条（金币 / 抽卡 / 遗物）
            if (relicBannerText == null)
            {
                Image listPanel = TacticalUiTheme.CreatePanel(
                    "PostBattleRewardListPanel",
                    rootObj.transform,
                    TacticalUiTheme.PanelBg,
                    TacticalUiTheme.SlateBorder,
                    1.5f);
                _rewardListPanelRoot = listPanel.gameObject;
                RectTransform lpRect = listPanel.rectTransform;
                lpRect.anchorMin = new Vector2(0.5f, 1f);
                lpRect.anchorMax = new Vector2(0.5f, 1f);
                lpRect.pivot = new Vector2(0.5f, 1f);
                lpRect.anchoredPosition = new Vector2(0f, -(TacticalUiTheme.TopBarHeight + 18f));
                lpRect.sizeDelta = new Vector2(1426f, 174f);

                TextMeshProUGUI listTag = TacticalUiTheme.CreateText(
                    "RewardListTag",
                    listPanel.transform,
                    fontSourceText,
                    15f,
                    TacticalUiTheme.AmberBright,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform ltRect = listTag.rectTransform;
                ltRect.anchorMin = new Vector2(0f, 1f);
                ltRect.anchorMax = new Vector2(1f, 1f);
                ltRect.pivot = new Vector2(0.5f, 1f);
                ltRect.anchoredPosition = new Vector2(0f, -10f);
                ltRect.sizeDelta = new Vector2(-40f, 22f);
                listTag.text = "POST-BATTLE REWARDS // 战利品与遗物清单";

                _goldRewardRowText = CreateRewardRow(
                    "RewardRow_Gold",
                    listPanel.transform,
                    new Vector2(0f, -38f),
                    TacticalUiTheme.AmberGlow,
                    "[星尘补给]  获得 +50 星尘");

                _recruitRewardRowText = CreateRewardRow(
                    "RewardRow_Recruit",
                    listPanel.transform,
                    new Vector2(0f, -82f),
                    TacticalUiTheme.CyanGlow,
                    "[援军抽卡]  备战池新星灵招募已就绪");

                TextMeshProUGUI relicRowText = CreateRewardRow(
                    "RelicBannerText",
                    listPanel.transform,
                    new Vector2(0f, -126f),
                    TacticalUiTheme.AmberBright,
                    string.Empty);
                _relicRowRoot = relicRowText.transform.parent.gameObject;
                relicBannerText = relicRowText;
            }

            // 下方：3 张等宽祝福大卡容器
            if (cardsContainer == null)
            {
                var containerGo = new GameObject("RewardCardsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                cardsContainer = containerGo.GetComponent<RectTransform>();
                cardsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                cardsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                cardsContainer.pivot = new Vector2(0.5f, 0.5f);
                cardsContainer.anchoredPosition = new Vector2(0f, -54f);
                cardsContainer.sizeDelta = new Vector2(1500f, 540f);
            }

            // 底部三键操作栏：刷新 / 确认选择 / SKIP ALL >
            var bottomBar = new GameObject("RewardBottomActionBar", typeof(RectTransform), typeof(Image));
            bottomBar.transform.SetParent(rootObj.transform, false);
            _bottomActionBarRoot = bottomBar;
            RectTransform bbRect = bottomBar.GetComponent<RectTransform>();
            bbRect.anchorMin = new Vector2(0f, 0f);
            bbRect.anchorMax = new Vector2(1f, 0f);
            bbRect.pivot = new Vector2(0.5f, 0f);
            bbRect.anchoredPosition = Vector2.zero;
            bbRect.sizeDelta = new Vector2(0f, 96f);
            bottomBar.GetComponent<Image>().color = TacticalUiTheme.BottomBarBg;

            _footerHintText = TacticalUiTheme.CreateText(
                "FooterHintText",
                bottomBar.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform fhRect = _footerHintText.rectTransform;
            fhRect.anchorMin = new Vector2(0f, 0.5f);
            fhRect.anchorMax = new Vector2(0.35f, 0.5f);
            fhRect.pivot = new Vector2(0f, 0.5f);
            fhRect.anchoredPosition = new Vector2(40f, 0f);
            fhRect.sizeDelta = new Vector2(-40f, 28f);

            _refreshButton = TacticalUiTheme.CreateStyledButton(
                "Btn_RefreshBlessing",
                bottomBar.transform,
                fontSourceText,
                "刷新选项",
                20f,
                TacticalUiTheme.SecondaryButtonBg,
                TacticalUiTheme.SlateBorder,
                new Vector2(190f, 54f),
                out _,
                1.5f);
            RectTransform rfRect = _refreshButton.GetComponent<RectTransform>();
            rfRect.anchorMin = new Vector2(0.5f, 0.5f);
            rfRect.anchorMax = new Vector2(0.5f, 0.5f);
            rfRect.pivot = new Vector2(0.5f, 0.5f);
            rfRect.anchoredPosition = new Vector2(-248f, 0f);

            _confirmButton = TacticalUiTheme.CreateStyledButton(
                "Btn_ConfirmBlessing",
                bottomBar.transform,
                fontSourceText,
                "确认选择 >",
                22f,
                TacticalUiTheme.PrimaryActionBg,
                TacticalUiTheme.CyanGlow,
                new Vector2(260f, 58f),
                out _,
                2.5f);
            RectTransform cfRect = _confirmButton.GetComponent<RectTransform>();
            cfRect.anchorMin = new Vector2(0.5f, 0.5f);
            cfRect.anchorMax = new Vector2(0.5f, 0.5f);
            cfRect.pivot = new Vector2(0.5f, 0.5f);
            cfRect.anchoredPosition = Vector2.zero;

            if (skipButton == null)
            {
                skipButton = TacticalUiTheme.CreateStyledButton(
                    "Btn_SkipReward",
                    bottomBar.transform,
                    fontSourceText,
                    "SKIP ALL >",
                    21f,
                    TacticalUiTheme.SecondaryButtonBg,
                    TacticalUiTheme.AmberGlow,
                    new Vector2(220f, 54f),
                    out _,
                    2f);
                RectTransform sRect = skipButton.GetComponent<RectTransform>();
                sRect.anchorMin = new Vector2(1f, 0.5f);
                sRect.anchorMax = new Vector2(1f, 0.5f);
                sRect.pivot = new Vector2(1f, 0.5f);
                sRect.anchoredPosition = new Vector2(-40f, 0f);
            }

            // T26.5 居中深空叙事前置对话卡（默认隐藏，触发 ShowIntroDialogueBeforeRewards 时亮显）
            if (_introDialogueRoot == null)
            {
                Image introCard = TacticalUiTheme.CreatePanel(
                    "RewardIntroDialogueCard",
                    rootObj.transform,
                    TacticalUiTheme.PanelBg,
                    TacticalUiTheme.CyanGlow,
                    2.5f);
                RectTransform icRect = introCard.rectTransform;
                icRect.anchorMin = new Vector2(0.5f, 0.5f);
                icRect.anchorMax = new Vector2(0.5f, 0.5f);
                icRect.pivot = new Vector2(0.5f, 0.5f);
                icRect.anchoredPosition = new Vector2(0f, -12f);
                icRect.sizeDelta = new Vector2(960f, 360f);

                var stripGo = new GameObject("IntroTopStrip", typeof(RectTransform), typeof(Image));
                stripGo.transform.SetParent(introCard.transform, false);
                RectTransform stripRect = stripGo.GetComponent<RectTransform>();
                stripRect.anchorMin = new Vector2(0f, 1f);
                stripRect.anchorMax = new Vector2(1f, 1f);
                stripRect.pivot = new Vector2(0.5f, 1f);
                stripRect.anchoredPosition = Vector2.zero;
                stripRect.sizeDelta = new Vector2(0f, 6f);
                Image stripImg = stripGo.GetComponent<Image>();
                stripImg.color = TacticalUiTheme.CyanGlow;
                stripImg.raycastTarget = false;

                TextMeshProUGUI signalTag = TacticalUiTheme.CreateText(
                    "IntroSignalTag",
                    introCard.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.CyanGlow,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform stRect = signalTag.rectTransform;
                stRect.anchorMin = new Vector2(0f, 1f);
                stRect.anchorMax = new Vector2(1f, 1f);
                stRect.pivot = new Vector2(0.5f, 1f);
                stRect.anchoredPosition = new Vector2(0f, -24f);
                stRect.sizeDelta = new Vector2(-72f, 24f);
                signalTag.text = "BEACON SIGNAL // 深空星阵补给讯号";

                TextMeshProUGUI introTitle = TacticalUiTheme.CreateText(
                    "IntroDialogueTitle",
                    introCard.transform,
                    fontSourceText,
                    30f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.Left,
                    true,
                    false);
                RectTransform itRect = introTitle.rectTransform;
                itRect.anchorMin = new Vector2(0f, 1f);
                itRect.anchorMax = new Vector2(1f, 1f);
                itRect.pivot = new Vector2(0.5f, 1f);
                itRect.anchoredPosition = new Vector2(0f, -58f);
                itRect.sizeDelta = new Vector2(-72f, 40f);
                _introDialogueTitleText = introTitle;

                TextMeshProUGUI introBody = TacticalUiTheme.CreateText(
                    "IntroDialogueBody",
                    introCard.transform,
                    fontSourceText,
                    22f,
                    TacticalUiTheme.TextSecondary,
                    TextAlignmentOptions.TopLeft,
                    true,
                    true);
                RectTransform ibRect = introBody.rectTransform;
                ibRect.anchorMin = Vector2.zero;
                ibRect.anchorMax = Vector2.one;
                ibRect.offsetMin = new Vector2(36f, 92f);
                ibRect.offsetMax = new Vector2(-36f, -112f);
                _introDialogueBodyText = introBody;

                _introContinueButton = TacticalUiTheme.CreateStyledButton(
                    "Btn_RewardIntroContinue",
                    introCard.transform,
                    fontSourceText,
                    "继续 >",
                    21f,
                    TacticalUiTheme.PrimaryActionBg,
                    TacticalUiTheme.CyanGlow,
                    new Vector2(210f, 52f),
                    out _,
                    2f);
                RectTransform btnRect = _introContinueButton.GetComponent<RectTransform>();
                btnRect.anchorMin = new Vector2(1f, 0f);
                btnRect.anchorMax = new Vector2(1f, 0f);
                btnRect.pivot = new Vector2(1f, 0f);
                btnRect.anchoredPosition = new Vector2(-36f, 24f);

                _introDialogueRoot = introCard.gameObject;
                _introDialogueRoot.SetActive(false);
            }
        }

        private TextMeshProUGUI CreateRewardRow(
            string name,
            Transform parent,
            Vector2 anchoredPos,
            Color accentColor,
            string initialText)
        {
            Image rowBg = TacticalUiTheme.CreatePanel(
                $"{name}_Row",
                parent,
                TacticalUiTheme.InsetBg,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.48f),
                1.5f);
            RectTransform rRect = rowBg.rectTransform;
            rRect.anchorMin = new Vector2(0f, 1f);
            rRect.anchorMax = new Vector2(1f, 1f);
            rRect.pivot = new Vector2(0.5f, 1f);
            rRect.anchoredPosition = anchoredPos;
            rRect.sizeDelta = new Vector2(-40f, 38f);

            var barGo = new GameObject("LeftBar", typeof(RectTransform), typeof(Image));
            barGo.transform.SetParent(rowBg.transform, false);
            RectTransform bRect = barGo.GetComponent<RectTransform>();
            bRect.anchorMin = new Vector2(0f, 0f);
            bRect.anchorMax = new Vector2(0f, 1f);
            bRect.pivot = new Vector2(0f, 0.5f);
            bRect.anchoredPosition = Vector2.zero;
            bRect.sizeDelta = new Vector2(6f, 0f);
            Image bImg = barGo.GetComponent<Image>();
            bImg.color = accentColor;
            bImg.raycastTarget = false;

            TextMeshProUGUI txt = TacticalUiTheme.CreateText(
                name,
                rowBg.transform,
                fontSourceText,
                19f,
                accentColor == TacticalUiTheme.AmberBright ? TacticalUiTheme.AmberBright : TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                true,
                false);
            RectTransform tRect = txt.rectTransform;
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = new Vector2(18f, 2f);
            tRect.offsetMax = new Vector2(-18f, -2f);
            txt.text = initialText;
            return txt;
        }

        private void SpawnBuffCard(
            BuffDefinition buff,
            int currentStacks,
            Vector2 anchoredPos,
            Vector2 size,
            Func<BuffSeries, int> seriesOwnedCountProvider = null)
        {
            Color rarityAccent = TacticalUiTheme.GetBuffAccentColor(buff);
            string seriesOrCategoryName = TacticalUiTheme.FormatBuffSeriesOrCategoryLabel(buff, seriesOwnedCountProvider);
            string stackInfo = buff.MaxStacks > 0
                ? $"{currentStacks}/{buff.MaxStacks}"
                : $"{currentStacks}/不限";
            string formattedDesc = KeywordTooltipCardView.FormatRichText(
                _keywordParser.Parse(buff.Description, 0),
                includeLinks: false);

            var cardGo = new GameObject($"RewardCard_{buff.BuffId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(cardsContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = cardGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.CardBg;

            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = rarityAccent;
            border.effectDistance = new Vector2(2f, -2f);

            // 顶部色带
            var stripGo = new GameObject("TopAccentStrip", typeof(RectTransform), typeof(Image));
            stripGo.transform.SetParent(cardGo.transform, false);
            RectTransform sRect = stripGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 1f);
            sRect.anchorMax = new Vector2(1f, 1f);
            sRect.pivot = new Vector2(0.5f, 1f);
            sRect.anchoredPosition = Vector2.zero;
            sRect.sizeDelta = new Vector2(0f, 8f);
            Image stripImg = stripGo.GetComponent<Image>();
            stripImg.color = rarityAccent;
            stripImg.raycastTarget = false;

            // 1) 顶部系列与星级标签（T76/T77 统一复用 TacticalUiTheme.FormatBuffBadgeRichText，含 X/20 进度与共鸣标签）
            TextMeshProUGUI topMeta = TacticalUiTheme.CreateText(
                "TopMetaText",
                cardGo.transform,
                fontSourceText,
                17f,
                rarityAccent,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform tmRect = topMeta.rectTransform;
            tmRect.anchorMin = new Vector2(0f, 1f);
            tmRect.anchorMax = new Vector2(1f, 1f);
            tmRect.pivot = new Vector2(0.5f, 1f);
            tmRect.anchoredPosition = new Vector2(0f, -22f);
            tmRect.sizeDelta = new Vector2(-36f, 26f);
            topMeta.text = TacticalUiTheme.FormatBuffBadgeRichText(buff, seriesOwnedCountProvider);

            // 2) 居中几何徽章图标框（T77 优先展示 256x256 系列透明 PNG 图标，缺失时安全回退中文单字）
            Image badgeFrame = TacticalUiTheme.CreatePanel(
                "BadgeIconFrame",
                cardGo.transform,
                TacticalUiTheme.InsetBg,
                rarityAccent,
                2f);
            RectTransform bfRect = badgeFrame.rectTransform;
            bfRect.anchorMin = new Vector2(0.5f, 1f);
            bfRect.anchorMax = new Vector2(0.5f, 1f);
            bfRect.pivot = new Vector2(0.5f, 1f);
            bfRect.anchoredPosition = new Vector2(0f, -64f);
            bfRect.sizeDelta = new Vector2(96f, 96f);

            Sprite seriesSprite = TacticalUiTheme.LoadBuffSeriesIconSprite(TacticalUiTheme.ResolvePrimaryBuffSeries(buff));
            if (seriesSprite != null)
            {
                var iconGo = new GameObject("BadgeSeriesIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(badgeFrame.transform, false);
                RectTransform iconRect = iconGo.GetComponent<RectTransform>();
                iconRect.anchorMin = new Vector2(0.5f, 0.5f);
                iconRect.anchorMax = new Vector2(0.5f, 0.5f);
                iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.anchoredPosition = Vector2.zero;
                iconRect.sizeDelta = new Vector2(82f, 82f);
                Image iconImg = iconGo.GetComponent<Image>();
                iconImg.sprite = seriesSprite;
                iconImg.preserveAspect = true;
                iconImg.color = Color.white;
                iconImg.raycastTarget = false;
            }
            else
            {
                string badgeChar = !string.IsNullOrEmpty(seriesOrCategoryName) ? seriesOrCategoryName.Substring(0, 1) : "祝";
                TextMeshProUGUI badgeGlyph = TacticalUiTheme.CreateText(
                    "BadgeGlyph",
                    badgeFrame.transform,
                    fontSourceText,
                    40f,
                    rarityAccent,
                    TextAlignmentOptions.Center,
                    false,
                    false);
                RectTransform bgRect = badgeGlyph.rectTransform;
                bgRect.anchorMin = Vector2.zero;
                bgRect.anchorMax = Vector2.one;
                bgRect.offsetMin = Vector2.zero;
                bgRect.offsetMax = Vector2.zero;
                badgeGlyph.text = badgeChar;
            }

            // 3) 标题文本
            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "CardTitle",
                cardGo.transform,
                fontSourceText,
                28f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -176f);
            titleRect.sizeDelta = new Vector2(-40f, 40f);
            titleTmp.text = $"<b>{buff.DisplayName}</b>";

            // 4) 富文本描述（T76 纵向 ScrollRect + RectMask2D + ContentSizeFitter，防长文案截断且不挡卡片点击）
            var descScrollGo = new GameObject("CardDescScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            descScrollGo.transform.SetParent(cardGo.transform, false);
            RectTransform dsRect = descScrollGo.GetComponent<RectTransform>();
            dsRect.anchorMin = new Vector2(0f, 1f);
            dsRect.anchorMax = new Vector2(1f, 1f);
            dsRect.pivot = new Vector2(0.5f, 1f);
            dsRect.anchoredPosition = new Vector2(0f, -228f);
            dsRect.sizeDelta = new Vector2(-48f, 140f);
            Image descHitArea = descScrollGo.GetComponent<Image>();
            descHitArea.color = new Color(0f, 0f, 0f, 0f);
            descHitArea.raycastTarget = true;

            var descViewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            descViewportGo.transform.SetParent(descScrollGo.transform, false);
            RectTransform dvRect = descViewportGo.GetComponent<RectTransform>();
            dvRect.anchorMin = Vector2.zero;
            dvRect.anchorMax = Vector2.one;
            dvRect.pivot = new Vector2(0.5f, 1f);
            dvRect.offsetMin = Vector2.zero;
            dvRect.offsetMax = Vector2.zero;

            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "CardDesc",
                descViewportGo.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Top,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 1f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.pivot = new Vector2(0.5f, 1f);
            dRect.anchoredPosition = Vector2.zero;
            dRect.offsetMin = new Vector2(0f, 0f);
            dRect.offsetMax = new Vector2(0f, 0f);
            descTmp.textWrappingMode = TextWrappingModes.Normal;
            descTmp.overflowMode = TextOverflowModes.Overflow;
            descTmp.raycastTarget = true;
            descTmp.text = formattedDesc;

            ContentSizeFitter descFitter = descTmp.gameObject.AddComponent<ContentSizeFitter>();
            descFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            descFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect descScroll = descScrollGo.GetComponent<ScrollRect>();
            descScroll.viewport = dvRect;
            descScroll.content = dRect;
            descScroll.horizontal = false;
            descScroll.vertical = true;
            descScroll.movementType = ScrollRect.MovementType.Clamped;
            descScroll.inertia = true;
            descScroll.decelerationRate = 0.135f;
            descScroll.scrollSensitivity = 32f;
            if (descTmp.gameObject.activeInHierarchy)
            {
                descTmp.ForceMeshUpdate();
                LayoutRebuilder.ForceRebuildLayoutImmediate(dRect);
            }

            descScroll.verticalNormalizedPosition = 1f;

            // 5) 底部词条小标签（生效范围 / 触发标签 / 层数）
            Image tagBar = TacticalUiTheme.CreatePanel(
                "TagChipBar",
                cardGo.transform,
                TacticalUiTheme.InsetBg,
                TacticalUiTheme.SlateBorder,
                1f);
            RectTransform tbRect = tagBar.rectTransform;
            tbRect.anchorMin = new Vector2(0f, 0f);
            tbRect.anchorMax = new Vector2(1f, 0f);
            tbRect.pivot = new Vector2(0.5f, 0f);
            tbRect.anchoredPosition = new Vector2(0f, 90f);
            tbRect.sizeDelta = new Vector2(-48f, 38f);

            string triggerTag = string.IsNullOrWhiteSpace(buff.TriggerTag) ? "常驻生效" : buff.TriggerTag;
            TextMeshProUGUI tagLbl = TacticalUiTheme.CreateText(
                "TagLabel",
                tagBar.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform tlRect = tagLbl.rectTransform;
            tlRect.anchorMin = Vector2.zero;
            tlRect.anchorMax = Vector2.one;
            tlRect.offsetMin = new Vector2(8f, 2f);
            tlRect.offsetMax = new Vector2(-8f, -2f);
            tagLbl.text = $"范围: {buff.ScopeText}  |  {triggerTag}  |  层数 {stackInfo}";

            // 6) 底部 SELECT / SELECTED 状态条
            Image ctaBar = TacticalUiTheme.CreatePanel(
                "SelectStateBar",
                cardGo.transform,
                TacticalUiTheme.SecondaryButtonBg,
                rarityAccent,
                1.5f);
            RectTransform ctaRect = ctaBar.rectTransform;
            ctaRect.anchorMin = new Vector2(0f, 0f);
            ctaRect.anchorMax = new Vector2(1f, 0f);
            ctaRect.pivot = new Vector2(0.5f, 0f);
            ctaRect.anchoredPosition = new Vector2(0f, 22f);
            ctaRect.sizeDelta = new Vector2(-48f, 50f);

            TextMeshProUGUI ctaLbl = TacticalUiTheme.CreateText(
                "SelectStateLabel",
                ctaBar.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform clRect = ctaLbl.rectTransform;
            clRect.anchorMin = Vector2.zero;
            clRect.anchorMax = Vector2.one;
            clRect.offsetMin = Vector2.zero;
            clRect.offsetMax = Vector2.zero;
            ctaLbl.text = "SELECT >";

            Button btn = cardGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            string capturedId = buff.BuffId;
            btn.onClick.AddListener(() =>
            {
                if (_isIntroDialogueActive)
                {
                    DismissIntroDialogueImmediate();
                }

                BuffSelected?.Invoke(capturedId);
            });

            CardHoverRelay hoverRelay = cardGo.AddComponent<CardHoverRelay>();
            hoverRelay.Bind(() => SetHighlightedCard(capturedId));

            _renderedCards.Add(new BuffCardEntry
            {
                BuffId = buff.BuffId,
                BaseAccent = rarityAccent,
                Root = cardGo,
                Button = btn,
                Background = bg,
                Border = border,
                CtaBar = ctaBar,
                CtaLabel = ctaLbl,
                LabelText = titleTmp
            });
        }

        private void SetHighlightedCard(string buffId)
        {
            _highlightedBuffId = buffId;
            if (_confirmButton != null)
            {
                _confirmButton.interactable = !string.IsNullOrEmpty(buffId);
            }

            for (int i = 0; i < _renderedCards.Count; i++)
            {
                BuffCardEntry entry = _renderedCards[i];
                bool selected = StringComparer.Ordinal.Equals(entry.BuffId, buffId);
                if (entry.Background != null)
                {
                    entry.Background.color = selected ? TacticalUiTheme.CardSelectedBg : TacticalUiTheme.CardBg;
                }

                if (entry.Border != null)
                {
                    entry.Border.effectColor = selected ? TacticalUiTheme.CyanGlow : entry.BaseAccent;
                    entry.Border.effectDistance = selected ? new Vector2(3.5f, -3.5f) : new Vector2(2f, -2f);
                }

                if (entry.CtaBar != null)
                {
                    entry.CtaBar.color = selected ? TacticalUiTheme.PrimaryActionBg : TacticalUiTheme.SecondaryButtonBg;
                }

                if (entry.CtaLabel != null)
                {
                    entry.CtaLabel.text = selected ? "SELECTED >" : "SELECT >";
                    entry.CtaLabel.color = selected ? TacticalUiTheme.CyanGlow : TacticalUiTheme.TextPrimary;
                }
            }
        }

        private void ClearCards()
        {
            for (int i = 0; i < _renderedCards.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_renderedCards[i].Root);
            }

            _renderedCards.Clear();
        }

        private void HandleIntroContinueClicked()
        {
            if (!_isIntroDialogueActive)
            {
                return;
            }

            _introDialogueIndex++;
            if (_introDialogueIndex < _introDialogueLines.Count)
            {
                if (_introDialogueBodyText != null)
                {
                    _introDialogueBodyText.text = _introDialogueLines[_introDialogueIndex];
                }

                SfxController.Active?.PlayUiClick();
                return;
            }

            Action callback = _introOnComplete;
            DismissIntroDialogueImmediate();
            SfxController.Active?.Play(SfxId.FreqGain, 0.85f, 0f);
            callback?.Invoke();
        }

        private void HandleConfirmClicked()
        {
            if (!string.IsNullOrEmpty(_highlightedBuffId))
            {
                BuffSelected?.Invoke(_highlightedBuffId);
            }
        }

        private void HandleRefreshClicked()
        {
            if (_footerHintText != null)
            {
                _footerHintText.text = "> 当前祝福池已锁定（刷新功能将在后续版本接入星尘消耗）";
            }
        }

        private void HandleSkipClicked()
        {
            if (_isIntroDialogueActive)
            {
                DismissIntroDialogueImmediate();
            }

            SkipRequested?.Invoke();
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
