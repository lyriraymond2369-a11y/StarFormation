using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20 独立全屏页面基座：独立奖励页（RewardPageView）。
    /// 顶部展示 第 X / N 层 | 奖励节点，居中展示最多 3 张永久 Buff 卡片与可选遗物收获条，领取或跳过后回调返回选关页。
    /// 缺失场景引用时自动构建占位层级，方便后续按 Axure 线框替换。
    /// </summary>
    public sealed class RewardPageView : MonoBehaviour
    {
        private sealed class BuffCardEntry
        {
            public string BuffId;
            public GameObject Root;
            public Button Button;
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
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private bool _initialized;

        public event Action<string> BuffSelected;
        public event Action SkipRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string BannerText => relicBannerText != null ? relicBannerText.text : string.Empty;
        public int RenderedChoiceCount => _renderedCards.Count;
        public Button SkipButton => skipButton;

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
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            IndependentPageUiHelper.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染独立奖励页的层数标题、遗物收获横幅与 3 选 1 Buff 卡片。
        /// </summary>
        public void RenderRewards(
            int layerNumber,
            int totalLayers,
            string nodeTitle,
            IReadOnlyList<BuffDefinition> choices,
            Func<string, int> stackCountProvider = null,
            RelicDefinition grantedRelic = null,
            string bannerOverride = null)
        {
            InitializeIfNeeded();
            ClearCards();

            string effectiveTitle = string.IsNullOrWhiteSpace(nodeTitle) ? "奖励节点" : nodeTitle.Trim();
            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, effectiveTitle);
            }

            if (subtitleText != null)
            {
                subtitleText.text = "> 请从以下强化中选择 1 项领取（也可跳过）";
            }

            if (relicBannerText != null)
            {
                if (!string.IsNullOrWhiteSpace(bannerOverride))
                {
                    relicBannerText.text = bannerOverride;
                    relicBannerText.gameObject.SetActive(true);
                }
                else if (grantedRelic != null)
                {
                    relicBannerText.text =
                        $"> 获得遗物：【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】 {grantedRelic.EffectTag}";
                    relicBannerText.gameObject.SetActive(true);
                }
                else
                {
                    relicBannerText.text = string.Empty;
                    relicBannerText.gameObject.SetActive(false);
                }
            }

            int count = choices != null ? choices.Count : 0;
            if (count == 0)
            {
                return;
            }

            const float cardWidth = 440f;
            const float cardHeight = 490f;
            const float cardSpacing = 52f;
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
                SpawnBuffCard(buff, stacks, new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }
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
            IndependentPageUiHelper.EnsureFullScreenRoot(rootObj);

            if (headerText == null || subtitleText == null)
            {
                IndependentPageUiHelper.EnsureHeaderBar(
                    rootObj.transform,
                    fontSourceText,
                    ref headerText,
                    ref subtitleText,
                    ref settingsButton,
                    ref returnToStartButton,
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "奖励节点"),
                    "> 请选择 1 项永久强化 Buff");
            }

            if (relicBannerText == null)
            {
                TextMeshProUGUI banner = IndependentPageUiHelper.CreateText(
                    "RelicBannerText",
                    rootObj.transform,
                    fontSourceText,
                    24f,
                    new Color(0.984f, 0.827f, 0.255f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform bRect = banner.rectTransform;
                bRect.anchorMin = new Vector2(0f, 1f);
                bRect.anchorMax = new Vector2(1f, 1f);
                bRect.pivot = new Vector2(0.5f, 1f);
                bRect.anchoredPosition = new Vector2(0f, -(IndependentPageUiHelper.HeaderHeight + 28f));
                bRect.sizeDelta = new Vector2(-120f, 44f);
                relicBannerText = banner;
            }

            if (cardsContainer == null)
            {
                var containerGo = new GameObject("RewardCardsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                cardsContainer = containerGo.GetComponent<RectTransform>();
                cardsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                cardsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                cardsContainer.pivot = new Vector2(0.5f, 0.5f);
                cardsContainer.anchoredPosition = new Vector2(0f, -12f);
                cardsContainer.sizeDelta = new Vector2(1600f, 540f);
            }

            if (skipButton == null)
            {
                skipButton = IndependentPageUiHelper.CreateButton(
                    "Btn_SkipReward",
                    rootObj.transform,
                    fontSourceText,
                    "> 跳过奖励并继续",
                    22f,
                    IndependentPageUiHelper.SecondaryButtonBgColor,
                    new Vector2(280f, 58f),
                    out _);
                RectTransform sRect = skipButton.GetComponent<RectTransform>();
                sRect.anchorMin = new Vector2(0.5f, 0f);
                sRect.anchorMax = new Vector2(0.5f, 0f);
                sRect.pivot = new Vector2(0.5f, 0f);
                sRect.anchoredPosition = new Vector2(0f, 46f);
            }
        }

        private void SpawnBuffCard(BuffDefinition buff, int currentStacks, Vector2 anchoredPos, Vector2 size)
        {
            var cardGo = new GameObject($"RewardCard_{buff.BuffId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(cardsContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            cardGo.GetComponent<Image>().color = IndependentPageUiHelper.CardBgColor;

            Color rarityAccent = buff.Rarity == RarityTier.ThreeStar
                ? new Color(0.984f, 0.749f, 0.141f, 0.95f)
                : (buff.Rarity == RarityTier.TwoStar
                    ? new Color(0.220f, 0.741f, 0.973f, 0.92f)
                    : new Color(0.620f, 0.725f, 0.835f, 0.82f));
            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = rarityAccent;
            border.effectDistance = new Vector2(2.5f, -2.5f);

            string categoryName = BuffCatalog.FormatCategoryName(buff.Category);
            string rarityTag = RarityTierUtility.FormatBracketTag(buff.Rarity);
            string stackInfo = buff.MaxStacks > 0
                ? $"{currentStacks}/{buff.MaxStacks}"
                : $"{currentStacks}/不限";
            string formattedDesc = KeywordTooltipCardView.FormatRichText(
                _keywordParser.Parse(buff.Description, 0),
                includeLinks: false);

            TextMeshProUGUI label = IndependentPageUiHelper.CreateText(
                "CardText",
                cardGo.transform,
                fontSourceText,
                22f,
                new Color(0.945f, 0.961f, 0.976f, 1f),
                TextAlignmentOptions.Center);
            label.richText = true;
            RectTransform lRect = label.rectTransform;
            lRect.anchorMin = Vector2.zero;
            lRect.anchorMax = Vector2.one;
            lRect.offsetMin = new Vector2(26f, 30f);
            lRect.offsetMax = new Vector2(-26f, -30f);
            label.text =
                $"<size=20>[{categoryName} | {rarityTag} | {buff.ScopeText} | 层数 {stackInfo}]</size>\n\n"
                + $"<size=32><b>{buff.DisplayName}</b></size>\n\n"
                + $"<size=21>{formattedDesc}</size>\n\n"
                + $"<size=23>{IndependentPageUiHelper.ActionArrow} 领取</size>";

            Button btn = cardGo.GetComponent<Button>();
            string capturedId = buff.BuffId;
            btn.onClick.AddListener(() => BuffSelected?.Invoke(capturedId));

            _renderedCards.Add(new BuffCardEntry
            {
                BuffId = buff.BuffId,
                Root = cardGo,
                Button = btn,
                LabelText = label
            });
        }

        private void ClearCards()
        {
            for (int i = 0; i < _renderedCards.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_renderedCards[i].Root);
            }

            _renderedCards.Clear();
        }

        private void HandleSkipClicked()
        {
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
