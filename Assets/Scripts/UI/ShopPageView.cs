using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24 独立全屏商店页（ShopPageView，1920x1200 Tactical Grid 风格）：
    /// - 顶部状态栏：星尘金币胶囊 | HP 进度条 + 标题 + 卡组入口按钮 + 设置/返回主界面；
    /// - 三行货架：上排 5 张商品卡（前 3 张绑定主可购槽位，后 2 张为补货/扩展货位）、
    ///   中排 3 件遗物卡、下排 3 项服务条（移除 / 升级 / 刷新）；
    /// - 右下角 LEAVE SHOP &gt; 离开按钮。
    /// </summary>
    public sealed class ShopPageView : MonoBehaviour
    {
        public static readonly Color AffordablePriceColor = Color.white;
        public static readonly Color UnaffordablePriceColor = new Color(0.973f, 0.443f, 0.443f, 1.0f);

        public readonly struct ShopItemSlotData
        {
            public readonly string Title;
            public readonly int Price;
            public readonly string Description;
            public readonly int Stock;
            public readonly RelicDefinition Relic;
            public readonly RarityTier? RelicRarity;
            public readonly string SpecialMechanismTag;
            public readonly string LoreText;
            public readonly bool CanPurchase;
            public readonly string UnpurchasableReason;

            public bool HasRelicMeta => Relic != null || RelicRarity.HasValue;

            public ShopItemSlotData(string title, int price, string description)
                : this(title, price, description, 1, null, null, true, null)
            {
            }

            public ShopItemSlotData(string title, int price, string description, int stock)
                : this(title, price, description, stock, null, null, true, null)
            {
            }

            public ShopItemSlotData(
                string title,
                int price,
                string description,
                int stock,
                RelicDefinition relic,
                string loreText = null)
                : this(title, price, description, stock, relic, loreText, true, null)
            {
            }

            public ShopItemSlotData(
                string title,
                int price,
                string description,
                int stock,
                RelicDefinition relic,
                string loreText,
                bool canPurchase,
                string unpurchasableReason = null)
            {
                Title = title ?? string.Empty;
                Price = price;
                Description = description ?? string.Empty;
                Stock = stock < 0 ? 0 : stock;
                Relic = relic;
                RelicRarity = relic != null ? (RarityTier?)relic.Rarity : null;
                SpecialMechanismTag = relic != null
                    ? TacticalUiTheme.NormalizeSpecialMechanismTag(relic.SpecialMechanismTag)
                    : string.Empty;
                CanPurchase = canPurchase;
                UnpurchasableReason = unpurchasableReason ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(loreText))
                {
                    LoreText = loreText.Trim();
                }
                else if (relic != null && !string.IsNullOrWhiteSpace(relic.LoreText))
                {
                    LoreText = relic.LoreText.Trim();
                }
                else
                {
                    LoreText = string.Empty;
                }
            }
        }

        private sealed class RelicHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private Action<Vector2> _onEnter;
            private Action _onExit;

            public void Bind(Action<Vector2> onEnter, Action onExit)
            {
                _onEnter = onEnter;
                _onExit = onExit;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                Vector2 pos = eventData != null ? eventData.position : Vector2.zero;
                _onEnter?.Invoke(pos);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _onExit?.Invoke();
            }
        }

        private sealed class RenderedItemSlot
        {
            public GameObject Root;
            public Button Button;
            public TMP_Text LabelText;
            public TMP_Text PriceText;
            public TMP_Text StockText;
            public TMP_Text DescriptionText;
            public TMP_Text BuyLabelText;
            public TMP_Text StarBadgeText;
            public TMP_Text MechanismTagText;
            public TMP_Text LoreText;
            public RelicDefinition Relic;
            public int Price;
            public int RemainingStock;
            public bool CanPurchase;
            public string UnpurchasableReason;
        }

        private sealed class RenderedFeaturedRelicSlot
        {
            public GameObject Root;
            public Button Button;
            public RelicDefinition Relic;
            public TMP_Text StarBadgeText;
            public TMP_Text TitleText;
            public TMP_Text PriceText;
            public TMP_Text MechanismTagText;
            public TMP_Text DescriptionText;
            public TMP_Text LoreText;
            public int Price;
            public bool IsOwned;
            public bool IsPurchasable;
        }

        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text currencyText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private RectTransform itemsContainer;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;
        [SerializeField] private UnitHoverTooltipView hoverTooltipView;

        private readonly List<RenderedItemSlot> _itemSlots = new List<RenderedItemSlot>(5);
        private readonly List<GameObject> _decorativeShelfCards = new List<GameObject>(2);
        private readonly List<RenderedFeaturedRelicSlot> _featuredRelicSlots = new List<RenderedFeaturedRelicSlot>(3);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private RectTransform _relicsRowContainer;
        private UnitHoverTooltipView _runtimeRelicTooltip;
        private BuffFusionPanelView _fusionPanelView;
        private sealed class ServiceButtonHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private Action _onEnter;
            private Action _onExit;

            public void Bind(Action onEnter, Action onExit)
            {
                _onEnter = onEnter;
                _onExit = onExit;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _onEnter?.Invoke();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _onExit?.Invoke();
            }
        }

        private Button _deckEntryButton;
        private Button _fusionServiceButton;
        private Image _fusionServiceBg;
        private Outline _fusionServiceOutline;
        private TMP_Text _fusionServiceLabel;
        private Button _refreshServiceButton;
        private TMP_Text _refreshServiceLabel;
        private int _currentCurrency;
        private int _currentRefreshCost = 25;
        private int _currentFusionCost = ShopBuffFusionService.DefaultBaseFusionCost;
        private int _availableFusionCount;
        private bool _initialized;

        public event Action<int> ItemPurchaseRequested;
        public event Action<RelicDefinition> FeaturedRelicPurchaseRequested;
        public event Action FusionPanelOpenRequested;
        public event Action<string> FusionConfirmed;
        public event Action RefreshRequested;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string CurrencyText => currencyText != null ? currencyText.text : string.Empty;
        public string StatusText => statusText != null ? statusText.text : string.Empty;
        public int ItemSlotCount => _itemSlots.Count;
        public int FeaturedRelicCount => _featuredRelicSlots.Count;
        public Button ContinueButton => continueButton;
        public Button FusionServiceButton => _fusionServiceButton;
        public bool IsFusionServiceAvailable => _availableFusionCount > 0;
        public string FusionServiceLabelText => _fusionServiceLabel != null ? _fusionServiceLabel.text : string.Empty;
        public BuffFusionPanelView FusionPanelView => _fusionPanelView;
        public Button RefreshButton => _refreshServiceButton;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDisable()
        {
            HideRelicTooltipImmediate();
        }

        private void OnDestroy()
        {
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

            if (_deckEntryButton != null)
            {
                _deckEntryButton.onClick.RemoveListener(HandleDeckEntryClicked);
            }

            HideRelicTooltipImmediate();
            if (_fusionPanelView != null)
            {
                _fusionPanelView.FuseRequested -= HandleFusionConfirmed;
                IndependentPageUiHelper.DestroyChildSafe(_fusionPanelView.gameObject);
                _fusionPanelView = null;
            }

            if (_runtimeRelicTooltip != null)
            {
                IndependentPageUiHelper.DestroyChildSafe(_runtimeRelicTooltip.gameObject);
                _runtimeRelicTooltip = null;
            }

            ClearFeaturedRelics();
            ClearItems();
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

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

            if (_deckEntryButton != null)
            {
                _deckEntryButton.onClick.AddListener(HandleDeckEntryClicked);
            }
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
            _runtimeRelicTooltip?.SetFontSource(fontSourceText);
            _fusionPanelView?.SetFontSource(fontSourceText);
        }

        /// <summary>注入外部悬停浮窗视图（仅在未预连线且父级兼容时生效，否则自动创建页内运行时兜底浮窗）。</summary>
        public void SetHoverTooltipViewIfMissing(UnitHoverTooltipView fallbackTooltipView)
        {
            if (hoverTooltipView == null && fallbackTooltipView != null)
            {
                hoverTooltipView = fallbackTooltipView;
            }
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            if (!visible)
            {
                HideRelicTooltipImmediate();
                HideFusionPanel();
            }

            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染商店节点顶部货币与三行货架（上排 5 商品卡、中排 3 遗物卡、下排 3 服务条）。
        /// </summary>
        public void RenderShop(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            int placeholderCurrency = 120,
            IReadOnlyList<ShopItemSlotData> items = null)
        {
            RenderShopInternal(layerNumber, totalLayers, node, placeholderCurrency, items, null);
        }

        /// <summary>
        /// 渲染商店节点并显式指定中排陈列的遗物定义（含 1★/2★/3★ 星级角标、SpecialMechanismTag 与 LoreText）。
        /// </summary>
        public void RenderShop(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            int placeholderCurrency,
            IReadOnlyList<ShopItemSlotData> items,
            IReadOnlyList<RelicDefinition> featuredRelics)
        {
            RenderShopInternal(layerNumber, totalLayers, node, placeholderCurrency, items, featuredRelics);
        }

        private void RenderShopInternal(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            int placeholderCurrency,
            IReadOnlyList<ShopItemSlotData> items,
            IReadOnlyList<RelicDefinition> featuredRelics)
        {
            InitializeIfNeeded();
            HideRelicTooltipImmediate();
            ClearItems();

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "商店节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  星尘补给站"
                    : "> 星尘补给站";
            }

            UpdateCurrencyDisplay(placeholderCurrency);

            if (statusText != null)
            {
                statusText.text = "> 选择货架商品购买，悬停遗物可查看完整效果与背景档案，或点击右下 LEAVE SHOP > 离开";
            }

            IReadOnlyList<ShopItemSlotData> catalog = items != null && items.Count > 0
                ? items
                : new[]
                {
                    new ShopItemSlotData("星尘强化包", 50, "商店商品槽 1（全队战备强化补给）"),
                    new ShopItemSlotData("星轨遗物箱", 90, "商店商品槽 2（开启随机遗物补给）"),
                    new ShopItemSlotData("紧急修复剂", 40, "商店商品槽 3（战前快速状态修复）")
                };

            // 上排固定 5 张商品卡布局：前 catalog.Count 张为可购主商品卡，其余补齐为待补货视觉卡
            const int topRowVisualCount = 5;
            const float cardWidth = 334f;
            const float cardHeight = 356f;
            const float spacing = 24f;
            int totalDisplay = Mathf.Max(topRowVisualCount, catalog.Count);
            float totalWidth = (totalDisplay * cardWidth) + ((totalDisplay - 1) * spacing);
            float startX = (-totalWidth * 0.5f) + (cardWidth * 0.5f);

            for (int i = 0; i < catalog.Count; i++)
            {
                float x = startX + (i * (cardWidth + spacing));
                SpawnItemCard(i, catalog[i], new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }

            for (int i = catalog.Count; i < totalDisplay; i++)
            {
                float x = startX + (i * (cardWidth + spacing));
                SpawnLockedShelfCard(i, new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }

            IReadOnlyList<RelicDefinition> resolvedFeatured = featuredRelics != null && featuredRelics.Count > 0
                ? featuredRelics
                : ResolveDefaultFeaturedRelics(catalog);
            RenderFeaturedRelics(resolvedFeatured);

            RefreshAllItemAffordability();
        }

        /// <summary>单独刷新中排 3 槽遗物陈列卡（直观渲染 1★/2★/3★ 星级、3★ SpecialMechanismTag 与底部斜体 LoreText）。</summary>
        public void RenderFeaturedRelics(IReadOnlyList<RelicDefinition> relics)
        {
            InitializeIfNeeded();
            ClearFeaturedRelics();

            if (_relicsRowContainer == null)
            {
                return;
            }

            IReadOnlyList<RelicDefinition> effective = relics != null && relics.Count > 0
                ? relics
                : BuildCatalogPreviewRelics();
            int count = Mathf.Min(3, effective.Count);
            if (count <= 0)
            {
                return;
            }

            const float cardW = 568f;
            const float cardH = 244f;
            const float gap = 31f;
            float totalW = (count * cardW) + ((count - 1) * gap);
            float startX = (-totalW * 0.5f) + (cardW * 0.5f);

            for (int i = 0; i < count; i++)
            {
                RelicDefinition relic = effective[i];
                if (relic == null)
                {
                    continue;
                }

                float x = startX + (i * (cardW + gap));
                SpawnFeaturedRelicCard(i, relic, new Vector2(x, 0f), new Vector2(cardW, cardH));
            }
        }

        public void UpdateCurrencyDisplay(int currencyAmount)
        {
            _currentCurrency = Mathf.Max(0, currencyAmount);
            if (currencyText != null)
            {
                currencyText.text = $"星尘货币：{_currentCurrency}";
            }

            RefreshAllItemAffordability();
        }

        public void UpdateRefreshCost(int refreshCost)
        {
            _currentRefreshCost = Mathf.Max(0, refreshCost);
            RefreshServiceAffordability();
        }

        /// <summary>T78 更新商店下排「Buff 融合」服务按钮的当前递增星尘定价与可用配方数。</summary>
        public void UpdateFusionServiceSummary(int currentFusionCost, int availableRecipeCount)
        {
            _currentFusionCost = Mathf.Max(0, currentFusionCost);
            _availableFusionCount = Mathf.Max(0, availableRecipeCount);
            RefreshServiceAffordability();
        }

        /// <summary>T78 打开并渲染商店付费 Buff 融合共享面板（复用 <see cref="BuffFusionPanelView"/>）。</summary>
        public void ShowFusionPanel(
            IReadOnlyList<ShopBuffFusionRecipeEvaluation> evaluations,
            int currentCurrency,
            int currentFusionCost,
            Func<string, BuffDefinition> buffLookup = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null,
            string statusMessage = null)
        {
            InitializeIfNeeded();
            BuffFusionPanelView panel = EnsureFusionPanelView();
            panel.RenderRecipes(
                evaluations,
                isFreeMode: false,
                currentCurrency: currentCurrency,
                currentFusionCost: currentFusionCost,
                buffLookup: buffLookup,
                seriesOwnedCountProvider: seriesOwnedCountProvider,
                statusMessage: statusMessage);
            panel.SetVisible(true);
        }

        /// <summary>T78 关闭商店 Buff 融合共享面板。</summary>
        public void HideFusionPanel()
        {
            _fusionPanelView?.Hide();
        }

        public void UpdateSlotPurchaseState(
            int slotIndex,
            bool canPurchase,
            string unpurchasableReason,
            string updatedDescription = null)
        {
            if (slotIndex < 0 || slotIndex >= _itemSlots.Count)
            {
                return;
            }

            RenderedItemSlot slot = _itemSlots[slotIndex];
            slot.CanPurchase = canPurchase;
            slot.UnpurchasableReason = unpurchasableReason ?? string.Empty;
            if (updatedDescription != null && slot.DescriptionText != null)
            {
                slot.DescriptionText.text = updatedDescription;
            }

            RefreshAllItemAffordability();
        }

        public void UpdateFeaturedRelicStates(
            Func<string, bool> isOwnedPredicate,
            Func<RelicDefinition, bool> isPurchasablePredicate = null)
        {
            for (int i = 0; i < _featuredRelicSlots.Count; i++)
            {
                RenderedFeaturedRelicSlot slot = _featuredRelicSlots[i];
                if (slot == null || slot.Relic == null)
                {
                    continue;
                }

                slot.IsOwned = isOwnedPredicate != null && isOwnedPredicate(slot.Relic.RelicId);
                slot.IsPurchasable = isPurchasablePredicate != null
                    ? isPurchasablePredicate(slot.Relic)
                    : slot.Relic.Rarity != RarityTier.ThreeStar;
            }

            RefreshAllItemAffordability();
        }

        public bool TryGetFeaturedRelicButton(int index, out Button button)
        {
            if (index >= 0 && index < _featuredRelicSlots.Count)
            {
                button = _featuredRelicSlots[index].Button;
                return button != null;
            }

            button = null;
            return false;
        }

        public void SetStatusMessage(string feedbackMessage)
        {
            if (statusText != null && !string.IsNullOrWhiteSpace(feedbackMessage))
            {
                statusText.text = feedbackMessage;
            }
        }

        public void MarkItemPurchased(int slotIndex, string feedbackMessage)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                RenderedItemSlot slot = _itemSlots[slotIndex];
                slot.RemainingStock = Mathf.Max(0, slot.RemainingStock - 1);

                if (slot.RemainingStock > 0)
                {
                    if (slot.StockText != null)
                    {
                        slot.StockText.text = $"库存：{slot.RemainingStock}";
                    }
                }
                else
                {
                    if (slot.StockText != null)
                    {
                        slot.StockText.text = "库存：0";
                    }

                    if (slot.Button != null)
                    {
                        slot.Button.interactable = false;
                    }

                    if (slot.Root != null)
                    {
                        slot.Root.SetActive(false);
                    }
                }

                RefreshAllItemAffordability();
            }

            SetStatusMessage(feedbackMessage);
        }

        public int GetRemainingStock(int slotIndex)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                return _itemSlots[slotIndex].RemainingStock;
            }

            return 0;
        }

        public int GetItemPrice(int slotIndex)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                return _itemSlots[slotIndex].Price;
            }

            return 0;
        }

        public bool IsItemSlotVisible(int slotIndex)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count && _itemSlots[slotIndex].Root != null)
            {
                return _itemSlots[slotIndex].Root.activeSelf;
            }

            return false;
        }

        public bool TryGetItemPriceText(int slotIndex, out TMP_Text priceText)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                priceText = _itemSlots[slotIndex].PriceText;
                return priceText != null;
            }

            priceText = null;
            return false;
        }

        public bool TryGetItemStockText(int slotIndex, out TMP_Text stockText)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                stockText = _itemSlots[slotIndex].StockText;
                return stockText != null;
            }

            stockText = null;
            return false;
        }

        public bool TryGetItemRelicDisplayTexts(
            int slotIndex,
            out string starBadgeText,
            out string mechanismTagText,
            out string loreText)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                RenderedItemSlot slot = _itemSlots[slotIndex];
                starBadgeText = slot.StarBadgeText != null ? slot.StarBadgeText.text : string.Empty;
                mechanismTagText = slot.MechanismTagText != null ? slot.MechanismTagText.text : string.Empty;
                loreText = slot.LoreText != null ? slot.LoreText.text : string.Empty;
                return true;
            }

            starBadgeText = string.Empty;
            mechanismTagText = string.Empty;
            loreText = string.Empty;
            return false;
        }

        public bool TryGetFeaturedRelicDisplayTexts(
            int relicIndex,
            out string starBadgeText,
            out string mechanismTagText,
            out string loreText)
        {
            if (relicIndex >= 0 && relicIndex < _featuredRelicSlots.Count)
            {
                RenderedFeaturedRelicSlot slot = _featuredRelicSlots[relicIndex];
                starBadgeText = slot.StarBadgeText != null ? slot.StarBadgeText.text : string.Empty;
                mechanismTagText = slot.MechanismTagText != null ? slot.MechanismTagText.text : string.Empty;
                loreText = slot.LoreText != null ? slot.LoreText.text : string.Empty;
                return true;
            }

            starBadgeText = string.Empty;
            mechanismTagText = string.Empty;
            loreText = string.Empty;
            return false;
        }

        private void RefreshAllItemAffordability()
        {
            for (int i = 0; i < _itemSlots.Count; i++)
            {
                RenderedItemSlot slot = _itemSlots[i];
                if (slot == null)
                {
                    continue;
                }

                if (slot.RemainingStock <= 0)
                {
                    if (slot.Button != null)
                    {
                        slot.Button.interactable = false;
                    }

                    if (slot.Root != null && slot.Root.activeSelf)
                    {
                        slot.Root.SetActive(false);
                    }

                    continue;
                }

                bool canAfford = _currentCurrency >= slot.Price;
                if (slot.PriceText != null)
                {
                    slot.PriceText.color = canAfford ? AffordablePriceColor : UnaffordablePriceColor;
                }

                if (slot.StockText != null)
                {
                    slot.StockText.text = $"库存：{slot.RemainingStock}";
                }

                bool canBuy = canAfford && slot.CanPurchase;
                if (slot.Button != null)
                {
                    slot.Button.interactable = canBuy;
                }

                if (slot.BuyLabelText != null)
                {
                    if (canBuy)
                    {
                        slot.BuyLabelText.text = $"{TacticalUiTheme.ActionArrow} 购买";
                    }
                    else if (!slot.CanPurchase)
                    {
                        slot.BuyLabelText.text = "[未满足条件]";
                    }
                    else
                    {
                        slot.BuyLabelText.text = "[星尘不足]";
                    }
                }
            }

            RefreshFeaturedRelicAffordability();
            RefreshServiceAffordability();
        }

        private void RefreshFeaturedRelicAffordability()
        {
            for (int i = 0; i < _featuredRelicSlots.Count; i++)
            {
                RenderedFeaturedRelicSlot slot = _featuredRelicSlots[i];
                if (slot == null || slot.Relic == null)
                {
                    continue;
                }

                if (slot.IsOwned)
                {
                    if (slot.PriceText != null)
                    {
                        slot.PriceText.text = "已持有";
                        slot.PriceText.color = TacticalUiTheme.EmeraldGlow;
                    }

                    if (slot.Button != null)
                    {
                        slot.Button.interactable = false;
                    }

                    continue;
                }

                if (!slot.IsPurchasable)
                {
                    if (slot.PriceText != null)
                    {
                        slot.PriceText.text = $"{slot.Price} 星尘";
                        slot.PriceText.color = TacticalUiTheme.TextMuted;
                    }

                    if (slot.Button != null)
                    {
                        slot.Button.interactable = false;
                    }

                    continue;
                }

                bool canAfford = _currentCurrency >= slot.Price;
                if (slot.PriceText != null)
                {
                    slot.PriceText.text = $"{slot.Price} 星尘";
                    slot.PriceText.color = canAfford ? TacticalUiTheme.AmberBright : UnaffordablePriceColor;
                }

                if (slot.Button != null)
                {
                    slot.Button.interactable = canAfford;
                }
            }
        }

        private void RefreshServiceAffordability()
        {
            if (_fusionServiceButton != null)
            {
                _fusionServiceButton.gameObject.SetActive(true);
                // 保持按钮可点击以打开空状态说明面板，无可用配方时通过配色置灰与清晰文案提示
                _fusionServiceButton.interactable = true;
            }

            bool hasAvailableFusion = _availableFusionCount > 0;
            if (_fusionServiceBg != null)
            {
                _fusionServiceBg.color = hasAvailableFusion
                    ? TacticalUiTheme.SecondaryButtonBg
                    : TacticalUiTheme.LockedBg;
            }

            if (_fusionServiceOutline != null)
            {
                _fusionServiceOutline.effectColor = hasAvailableFusion
                    ? TacticalUiTheme.CyanGlow
                    : TacticalUiTheme.SlateBorder;
            }

            if (_fusionServiceLabel != null)
            {
                _fusionServiceLabel.color = hasAvailableFusion
                    ? TacticalUiTheme.TextPrimary
                    : TacticalUiTheme.TextMuted;
                string countTag = hasAvailableFusion
                    ? $"<color=#FBBF24>[{_currentFusionCost} 星尘 · {_availableFusionCount} 项可用]</color>"
                    : "<color=#94A3B8>[需同系列 2 张 2★ (0)]</color>";
                string subLine = hasAvailableFusion
                    ? "消耗两张前置 2★ 融合为强力 EX Buff"
                    : "收集同系列 2 张前置 2★ 解锁 16 张 FusionEx 配方（点击查看说明）";
                _fusionServiceLabel.text = $"<b>Buff 融合 // FUSION</b>   {countTag}\n<size=16>{subLine}</size>";
            }

            if (_refreshServiceLabel != null)
            {
                _refreshServiceLabel.text =
                    $"<b>刷新货架 // REFRESH</b>   <color=#FBBF24>[{_currentRefreshCost} 星尘]</color>\n<size=16>重新随机抽取当前商店补给品</size>";
            }

            if (_refreshServiceButton != null)
            {
                _refreshServiceButton.interactable = _currentCurrency >= _currentRefreshCost;
            }
        }

        public bool TryGetItemButton(int index, out Button button)
        {
            if (index >= 0 && index < _itemSlots.Count)
            {
                button = _itemSlots[index].Button;
                return button != null;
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
                GameObject headerGo = TacticalUiTheme.CreateTopStatusBar(
                    rootObj.transform,
                    fontSourceText,
                    ref headerText,
                    ref subtitleText,
                    ref settingsButton,
                    ref returnToStartButton,
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "商店节点"),
                    "> 星尘补给站",
                    out _,
                    out TMP_Text topCurrencyPill);

                if (currencyText == null)
                {
                    currencyText = topCurrencyPill;
                }

                // 顶部卡组/队伍入口按钮统一纳入 HeaderRightGroup HorizontalLayoutGroup（顺序：HP | 星尘 | 编队 | 设置 | 返回主界面）
                RectTransform rightGroup = TacticalUiTheme.GetHeaderRightGroup(headerGo);
                Transform deckParent = rightGroup != null ? (Transform)rightGroup : headerGo.transform;
                _deckEntryButton = TacticalUiTheme.CreateStyledButton(
                    "Btn_ShopDeckEntry",
                    deckParent,
                    fontSourceText,
                    "星灵编队",
                    18f,
                    TacticalUiTheme.SecondaryButtonBg,
                    TacticalUiTheme.CyanSoft,
                    new Vector2(124f, 46f),
                    out TextMeshProUGUI deckLabel,
                    1.5f);
                TacticalUiTheme.ConfigureHeaderButtonLabel(deckLabel, 13f, 18f);
                TacticalUiTheme.ConfigureHeaderRightItem(_deckEntryButton.gameObject, 96f, 124f, 46f);

                if (rightGroup != null)
                {
                    if (settingsButton != null && settingsButton.transform.parent == rightGroup)
                    {
                        _deckEntryButton.transform.SetSiblingIndex(settingsButton.transform.GetSiblingIndex());
                    }

                    LayoutRebuilder.ForceRebuildLayoutImmediate(rightGroup);
                }
                else
                {
                    RectTransform dRect = _deckEntryButton.GetComponent<RectTransform>();
                    dRect.anchorMin = new Vector2(1f, 0.5f);
                    dRect.anchorMax = new Vector2(1f, 0.5f);
                    dRect.pivot = new Vector2(1f, 0.5f);
                    dRect.anchoredPosition = new Vector2(-328f, 0f);
                }
            }

            // 行 1：上排 5 张商品卡货架（1920x1200 全屏紧凑三行布局，确保商品卡与遗物叙事卡均不溢出）
            if (itemsContainer == null)
            {
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Goods",
                    "SUPPLY GOODS // 补给商品货架（5 槽）",
                    TacticalUiTheme.CyanGlow,
                    -(TacticalUiTheme.TopBarHeight + 24f));

                var containerGo = new GameObject("ShopItemsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                itemsContainer = containerGo.GetComponent<RectTransform>();
                itemsContainer.anchorMin = new Vector2(0.5f, 1f);
                itemsContainer.anchorMax = new Vector2(0.5f, 1f);
                itemsContainer.pivot = new Vector2(0.5f, 1f);
                itemsContainer.anchoredPosition = new Vector2(0f, -(TacticalUiTheme.TopBarHeight + 54f));
                itemsContainer.sizeDelta = new Vector2(1780f, 362f);

                // 行 2：中排 3 件遗物陈列卡（含星级角标、3★ 特殊机制标签与底部碎片化叙事）
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Relics",
                    "RARE RELICS // 遗物星级与档案陈列（3 槽 · 悬停查看完整详情）",
                    TacticalUiTheme.RelicThreeStarAccent,
                    -(TacticalUiTheme.TopBarHeight + 432f));

                BuildRelicsRow(rootObj.transform, -(TacticalUiTheme.TopBarHeight + 462f));

                // 行 3：下排 3 项服务条（移除 / Buff 融合 / 刷新）
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Services",
                    "OUTPOST SERVICES // 站点整备服务（移除 / Buff 融合 / 刷新）",
                    TacticalUiTheme.EmeraldGlow,
                    -(TacticalUiTheme.TopBarHeight + 732f));

                BuildServicesRow(rootObj.transform, -(TacticalUiTheme.TopBarHeight + 762f));
            }

            // 底部状态栏 + 右下 LEAVE SHOP >
            var bottomBar = new GameObject("ShopBottomBar", typeof(RectTransform), typeof(Image));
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
                    "ShopStatusText",
                    bottomBar.transform,
                    fontSourceText,
                    19f,
                    TacticalUiTheme.TextSecondary,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform sRect = stTmp.rectTransform;
                sRect.anchorMin = new Vector2(0f, 0.5f);
                sRect.anchorMax = new Vector2(0.76f, 0.5f);
                sRect.pivot = new Vector2(0f, 0.5f);
                sRect.anchoredPosition = new Vector2(40f, 0f);
                sRect.sizeDelta = new Vector2(-40f, 34f);
                statusText = stTmp;
            }

            if (continueButton == null)
            {
                continueButton = TacticalUiTheme.CreateStyledButton(
                    "Btn_ShopContinue",
                    bottomBar.transform,
                    fontSourceText,
                    "LEAVE SHOP >",
                    21f,
                    TacticalUiTheme.PrimaryActionBg,
                    TacticalUiTheme.CyanGlow,
                    new Vector2(236f, 54f),
                    out _,
                    2f);
                RectTransform btnRect = continueButton.GetComponent<RectTransform>();
                btnRect.anchorMin = new Vector2(1f, 0.5f);
                btnRect.anchorMax = new Vector2(1f, 0.5f);
                btnRect.pivot = new Vector2(1f, 0.5f);
                btnRect.anchoredPosition = new Vector2(-40f, 0f);
            }
        }

        private void CreateShelfSectionLabel(Transform parent, string name, string text, Color color, float anchoredY)
        {
            TextMeshProUGUI lbl = TacticalUiTheme.CreateText(
                name,
                parent,
                fontSourceText,
                16f,
                color,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform rect = lbl.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, anchoredY);
            rect.sizeDelta = new Vector2(1766f, 24f);
            lbl.text = text;
        }

        private void BuildRelicsRow(Transform parent, float anchoredY)
        {
            var rowGo = new GameObject("ShopRelicsRow", typeof(RectTransform));
            rowGo.transform.SetParent(parent, false);
            _relicsRowContainer = rowGo.GetComponent<RectTransform>();
            _relicsRowContainer.anchorMin = new Vector2(0.5f, 1f);
            _relicsRowContainer.anchorMax = new Vector2(0.5f, 1f);
            _relicsRowContainer.pivot = new Vector2(0.5f, 1f);
            _relicsRowContainer.anchoredPosition = new Vector2(0f, anchoredY);
            _relicsRowContainer.sizeDelta = new Vector2(1766f, 250f);

            RenderFeaturedRelics(BuildCatalogPreviewRelics());
        }

        private void SpawnFeaturedRelicCard(int index, RelicDefinition relic, Vector2 anchoredPos, Vector2 size)
        {
            bool isThreeStar = relic.Rarity == RarityTier.ThreeStar;
            Color starAccent = TacticalUiTheme.GetRelicStarAccentColor(relic.Rarity);
            Color starFill = TacticalUiTheme.GetRelicStarFillColor(relic.Rarity);
            string starBadge = TacticalUiTheme.FormatRelicStarBadge(relic.Rarity);
            string roleLabel = TacticalUiTheme.FormatRelicTierRoleLabel(relic.Rarity);
            string mechanismTag = TacticalUiTheme.NormalizeSpecialMechanismTag(relic.SpecialMechanismTag);
            bool hasMechanismTag = !string.IsNullOrEmpty(mechanismTag);
            bool hasLore = !string.IsNullOrWhiteSpace(relic.LoreText);
            int refPrice = ShopRoomController.GetBaseRelicPrice(relic.Rarity);

            var cardGo = new GameObject($"ShopRelicCard_{index}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(_relicsRowContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            cardGo.GetComponent<Image>().color = TacticalUiTheme.CardBg;
            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = starAccent;
            float borderThickness = isThreeStar ? 2.5f : 1.8f;
            border.effectDistance = new Vector2(borderThickness, -borderThickness);

            // 顶部星级色带
            var topStripGo = new GameObject("TopAccentStrip", typeof(RectTransform), typeof(Image));
            topStripGo.transform.SetParent(cardGo.transform, false);
            RectTransform tsRect = topStripGo.GetComponent<RectTransform>();
            tsRect.anchorMin = new Vector2(0f, 1f);
            tsRect.anchorMax = new Vector2(1f, 1f);
            tsRect.pivot = new Vector2(0.5f, 1f);
            tsRect.anchoredPosition = Vector2.zero;
            tsRect.sizeDelta = new Vector2(0f, 5f);
            Image tsImg = topStripGo.GetComponent<Image>();
            tsImg.color = starAccent;
            tsImg.raycastTarget = false;

            // 左侧星级徽章框（1★ / 2★ / 3★ + 定位副标）
            Image badge = TacticalUiTheme.CreatePanel("RelicStarBadge", cardGo.transform, starFill, starAccent, isThreeStar ? 2f : 1.5f);
            RectTransform bRect = badge.rectTransform;
            bRect.anchorMin = new Vector2(0f, 1f);
            bRect.anchorMax = new Vector2(0f, 1f);
            bRect.pivot = new Vector2(0f, 1f);
            bRect.anchoredPosition = new Vector2(18f, -18f);
            bRect.sizeDelta = new Vector2(88f, 108f);

            TextMeshProUGUI starTmp = TacticalUiTheme.CreateText(
                "StarBadgeText",
                badge.transform,
                fontSourceText,
                26f,
                starAccent,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform stRect = starTmp.rectTransform;
            stRect.anchorMin = new Vector2(0f, 0.44f);
            stRect.anchorMax = new Vector2(1f, 1f);
            stRect.offsetMin = new Vector2(4f, 0f);
            stRect.offsetMax = new Vector2(-4f, -8f);
            starTmp.text = $"<b>{starBadge}</b>";

            TextMeshProUGUI roleTmp = TacticalUiTheme.CreateText(
                "StarRoleText",
                badge.transform,
                fontSourceText,
                13.5f,
                isThreeStar ? TacticalUiTheme.RelicMechanismAccent : TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform rlRect = roleTmp.rectTransform;
            rlRect.anchorMin = new Vector2(0f, 0f);
            rlRect.anchorMax = new Vector2(1f, 0.44f);
            rlRect.offsetMin = new Vector2(4f, 8f);
            rlRect.offsetMax = new Vector2(-4f, 0f);
            roleTmp.text = isThreeStar ? $"<b>{roleLabel}</b>" : roleLabel;

            // 标题 + 右上参考星尘价
            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                cardGo.transform,
                fontSourceText,
                21f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                true,
                false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 1f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.pivot = new Vector2(0f, 1f);
            tRect.offsetMin = new Vector2(120f, -48f);
            tRect.offsetMax = new Vector2(-132f, -16f);
            titleTmp.enableAutoSizing = true;
            titleTmp.fontSizeMin = 15f;
            titleTmp.fontSizeMax = 21f;
            titleTmp.overflowMode = TextOverflowModes.Ellipsis;
            titleTmp.text = $"<b>{relic.DisplayName}</b>";

            TextMeshProUGUI priceTmp = TacticalUiTheme.CreateText(
                "Price",
                cardGo.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.AmberBright,
                TextAlignmentOptions.Right,
                false,
                false);
            RectTransform pRect = priceTmp.rectTransform;
            pRect.anchorMin = new Vector2(1f, 1f);
            pRect.anchorMax = new Vector2(1f, 1f);
            pRect.pivot = new Vector2(1f, 1f);
            pRect.anchoredPosition = new Vector2(-18f, -18f);
            pRect.sizeDelta = new Vector2(110f, 28f);
            priceTmp.text = $"{refPrice} 星尘";

            // SpecialMechanismTag 高对比徽章（3★ 醒目展示）或 1~2★ 核心效果标签
            TMP_Text mechanismTagTmp = null;
            if (hasMechanismTag)
            {
                Image mechPill = TacticalUiTheme.CreatePanel(
                    "SpecialMechanismPill",
                    cardGo.transform,
                    TacticalUiTheme.RelicMechanismFill,
                    TacticalUiTheme.RelicThreeStarAccent,
                    1.5f);
                RectTransform mpRect = mechPill.rectTransform;
                mpRect.anchorMin = new Vector2(0f, 1f);
                mpRect.anchorMax = new Vector2(0f, 1f);
                mpRect.pivot = new Vector2(0f, 1f);
                mpRect.anchoredPosition = new Vector2(120f, -50f);
                mpRect.sizeDelta = new Vector2(174f, 26f);

                TextMeshProUGUI mpText = TacticalUiTheme.CreateText(
                    "SpecialMechanismText",
                    mechPill.transform,
                    fontSourceText,
                    15f,
                    TacticalUiTheme.RelicThreeStarAccent,
                    TextAlignmentOptions.Center,
                    true,
                    false);
                RectTransform mptRect = mpText.rectTransform;
                mptRect.anchorMin = Vector2.zero;
                mptRect.anchorMax = Vector2.one;
                mptRect.offsetMin = new Vector2(6f, 1f);
                mptRect.offsetMax = new Vector2(-6f, -1f);
                mpText.enableAutoSizing = true;
                mpText.fontSizeMin = 12f;
                mpText.fontSizeMax = 15f;
                mpText.overflowMode = TextOverflowModes.Ellipsis;
                mpText.text = $"<b>{mechanismTag}</b>";
                mechanismTagTmp = mpText;

                TextMeshProUGUI mechHint = TacticalUiTheme.CreateText(
                    "SpecialMechanismHint",
                    cardGo.transform,
                    fontSourceText,
                    14f,
                    TacticalUiTheme.RelicMechanismAccent,
                    TextAlignmentOptions.Left,
                    true,
                    false);
                RectTransform mhRect = mechHint.rectTransform;
                mhRect.anchorMin = new Vector2(0f, 1f);
                mhRect.anchorMax = new Vector2(1f, 1f);
                mhRect.pivot = new Vector2(0f, 1f);
                mhRect.offsetMin = new Vector2(304f, -76f);
                mhRect.offsetMax = new Vector2(-18f, -52f);
                mechHint.overflowMode = TextOverflowModes.Ellipsis;
                mechHint.text = "// 3★ 特殊机制";
            }
            else
            {
                TextMeshProUGUI tagTmp = TacticalUiTheme.CreateText(
                    "EffectTag",
                    cardGo.transform,
                    fontSourceText,
                    14.5f,
                    starAccent,
                    TextAlignmentOptions.Left,
                    true,
                    false);
                RectTransform etRect = tagTmp.rectTransform;
                etRect.anchorMin = new Vector2(0f, 1f);
                etRect.anchorMax = new Vector2(1f, 1f);
                etRect.pivot = new Vector2(0f, 1f);
                etRect.offsetMin = new Vector2(120f, -74f);
                etRect.offsetMax = new Vector2(-18f, -50f);
                tagTmp.overflowMode = TextOverflowModes.Ellipsis;
                tagTmp.text = KeywordTooltipCardView.FormatRichText(
                    _keywordParser.Parse(relic.EffectTag, 0),
                    includeLinks: false);
            }

            // 效果正文区
            string rawDesc = hasMechanismTag
                ? TacticalUiTheme.StripLeadingMechanismTag(relic.Description, mechanismTag)
                : relic.Description;
            string richDesc = KeywordTooltipCardView.FormatRichText(
                _keywordParser.Parse(rawDesc, 0),
                includeLinks: false);
            richDesc = TacticalUiTheme.HighlightSpecialMechanismInText(richDesc, mechanismTag);

            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "Desc",
                cardGo.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 0f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.offsetMin = new Vector2(120f, hasLore ? 76f : 16f);
            dRect.offsetMax = new Vector2(-18f, -82f);
            descTmp.lineSpacing = 2f;
            descTmp.overflowMode = TextOverflowModes.Ellipsis;
            descTmp.text = richDesc;

            // 底部碎片化叙事区（斜体 + 弱化色）
            TMP_Text loreTmp = null;
            if (hasLore)
            {
                var dividerGo = new GameObject("LoreDivider", typeof(RectTransform), typeof(Image));
                dividerGo.transform.SetParent(cardGo.transform, false);
                RectTransform dvRect = dividerGo.GetComponent<RectTransform>();
                dvRect.anchorMin = new Vector2(0f, 0f);
                dvRect.anchorMax = new Vector2(1f, 0f);
                dvRect.pivot = new Vector2(0.5f, 0f);
                dvRect.offsetMin = new Vector2(18f, 68f);
                dvRect.offsetMax = new Vector2(-18f, 69f);
                Image dvImg = dividerGo.GetComponent<Image>();
                dvImg.color = new Color(starAccent.r, starAccent.g, starAccent.b, 0.28f);
                dvImg.raycastTarget = false;

                TextMeshProUGUI lt = TacticalUiTheme.CreateText(
                    "LoreText",
                    cardGo.transform,
                    fontSourceText,
                    13.5f,
                    TacticalUiTheme.RelicLoreColor,
                    TextAlignmentOptions.TopLeft,
                    true,
                    true);
                RectTransform ltRect = lt.rectTransform;
                ltRect.anchorMin = new Vector2(0f, 0f);
                ltRect.anchorMax = new Vector2(1f, 0f);
                ltRect.pivot = new Vector2(0.5f, 0f);
                ltRect.offsetMin = new Vector2(18f, 10f);
                ltRect.offsetMax = new Vector2(-18f, 64f);
                lt.lineSpacing = 1.5f;
                lt.overflowMode = TextOverflowModes.Ellipsis;
                lt.text = TacticalUiTheme.FormatRelicLoreRichText(relic.LoreText, quote: true);
                loreTmp = lt;
            }

            RelicDefinition capturedRelic = relic;
            int capturedIdx = index;
            Button btn = cardGo.GetComponent<Button>();
            btn.targetGraphic = cardGo.GetComponent<Image>();
            btn.onClick.AddListener(() =>
            {
                if (FeaturedRelicPurchaseRequested != null)
                {
                    FeaturedRelicPurchaseRequested.Invoke(capturedRelic);
                    return;
                }

                if (statusText != null)
                {
                    string tagNote = !string.IsNullOrEmpty(mechanismTag) ? $" {mechanismTag}" : string.Empty;
                    statusText.text = $"> 已预览遗物槽位 {capturedIdx + 1}：{starBadge} 【{capturedRelic.DisplayName}】{tagNote}（参考价 {refPrice} 星尘）";
                }
            });

            RelicHoverRelay hoverRelay = cardGo.AddComponent<RelicHoverRelay>();
            hoverRelay.Bind(
                pos => ShowRelicTooltip(capturedRelic, pos),
                RequestHideRelicTooltip);

            _featuredRelicSlots.Add(new RenderedFeaturedRelicSlot
            {
                Root = cardGo,
                Button = btn,
                Relic = relic,
                StarBadgeText = starTmp,
                TitleText = titleTmp,
                PriceText = priceTmp,
                MechanismTagText = mechanismTagTmp,
                DescriptionText = descTmp,
                LoreText = loreTmp,
                Price = refPrice,
                IsOwned = false,
                IsPurchasable = relic.Rarity != RarityTier.ThreeStar
            });
        }

        private static IReadOnlyList<RelicDefinition> ResolveDefaultFeaturedRelics(IReadOnlyList<ShopItemSlotData> catalog)
        {
            var picked = new List<RelicDefinition>(3);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Count && picked.Count < 3; i++)
                {
                    RelicDefinition relic = catalog[i].Relic;
                    if (relic != null && seenIds.Add(relic.RelicId))
                    {
                        picked.Add(relic);
                    }
                }
            }

            IReadOnlyList<RelicDefinition> fallback = BuildCatalogPreviewRelics();
            for (int i = 0; i < fallback.Count && picked.Count < 3; i++)
            {
                if (fallback[i] != null && seenIds.Add(fallback[i].RelicId))
                {
                    picked.Add(fallback[i]);
                }
            }

            return picked;
        }

        private static IReadOnlyList<RelicDefinition> BuildCatalogPreviewRelics()
        {
            RelicCatalog catalog = RelicCatalog.Default;
            var result = new List<RelicDefinition>(3);
            RarityTier[] tiers = { RarityTier.OneStar, RarityTier.TwoStar, RarityTier.ThreeStar };
            for (int i = 0; i < tiers.Length; i++)
            {
                IReadOnlyList<RelicDefinition> byTier = catalog.GetByRarity(tiers[i]);
                for (int j = 0; j < byTier.Count; j++)
                {
                    if (!byTier[j].BossOnly && !byTier[j].EventOnly)
                    {
                        result.Add(byTier[j]);
                        break;
                    }
                }
            }

            for (int i = 0; i < catalog.All.Count && result.Count < 3; i++)
            {
                if (!catalog.All[i].BossOnly && !catalog.All[i].EventOnly && !result.Contains(catalog.All[i]))
                {
                    result.Add(catalog.All[i]);
                }
            }

            return result;
        }

        private void BuildServicesRow(Transform parent, float anchoredY)
        {
            var rowGo = new GameObject("ShopServicesRow", typeof(RectTransform));
            rowGo.transform.SetParent(parent, false);
            RectTransform rRect = rowGo.GetComponent<RectTransform>();
            rRect.anchorMin = new Vector2(0.5f, 1f);
            rRect.anchorMax = new Vector2(0.5f, 1f);
            rRect.pivot = new Vector2(0.5f, 1f);
            rRect.anchoredPosition = new Vector2(0f, anchoredY);
            rRect.sizeDelta = new Vector2(1766f, 108f);

            var services = new[]
            {
                ("移除服务 // REMOVE", "75 星尘", "精简冗余词条或淘汰多余配置", TacticalUiTheme.BossRed),
                ("Buff 融合 // FUSION", $"{_currentFusionCost} 星尘", "集齐任意同配方两张前置 2★ 后可融合", TacticalUiTheme.CyanGlow),
                ("刷新货架 // REFRESH", "30 星尘", "重新随机抽取当前商店补给品", TacticalUiTheme.AmberBright)
            };

            const float cardW = 568f;
            const float cardH = 98f;
            const float gap = 31f;
            float startX = -(cardW + gap);

            for (int i = 0; i < services.Length; i++)
            {
                (string sTitle, string sPrice, string sDesc, Color accent) = services[i];
                Button btn = TacticalUiTheme.CreateStyledButton(
                    $"Btn_ShopService_{i}",
                    rowGo.transform,
                    fontSourceText,
                    $"<b>{sTitle}</b>   <color=#FBBF24>[{sPrice}]</color>\n<size=16>{sDesc}</size>",
                    19f,
                    TacticalUiTheme.SecondaryButtonBg,
                    accent,
                    new Vector2(cardW, cardH),
                    out TextMeshProUGUI serviceLabel,
                    1.5f);
                RectTransform rect = btn.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(startX + (i * (cardW + gap)), 0f);

                if (i == 1)
                {
                    _fusionServiceButton = btn;
                    _fusionServiceBg = btn.GetComponent<Image>();
                    _fusionServiceOutline = btn.GetComponent<Outline>();
                    _fusionServiceLabel = serviceLabel;

                    ServiceButtonHoverRelay fusionHover = btn.gameObject.AddComponent<ServiceButtonHoverRelay>();
                    fusionHover.Bind(
                        onEnter: () =>
                        {
                            if (statusText != null)
                            {
                                statusText.text = _availableFusionCount > 0
                                    ? $"> Buff 融合：当前有 {_availableFusionCount} 项可用 FusionEx 配方（本次费用 {_currentFusionCost} 星尘），点击打开融合面板"
                                    : "> Buff 融合说明：收集同系列 2 张前置 2★ Buff 后，可在此解锁 16 张强力 FusionEx 融合配方（当前可用：0，点击可查看说明）";
                            }
                        },
                        onExit: null);

                    btn.onClick.AddListener(() =>
                    {
                        if (_availableFusionCount <= 0 && statusText != null)
                        {
                            statusText.text = "> 当前暂无可融合配方（需同系列 2 张前置 2★ 解锁 16 张 FusionEx 配方）";
                        }

                        if (FusionPanelOpenRequested != null)
                        {
                            FusionPanelOpenRequested.Invoke();
                            return;
                        }

                        ShowFusionPanel(
                            Array.Empty<ShopBuffFusionRecipeEvaluation>(),
                            _currentCurrency,
                            _currentFusionCost);
                    });
                }
                else if (i == 2)
                {
                    _refreshServiceButton = btn;
                    _refreshServiceLabel = serviceLabel;
                    btn.onClick.AddListener(() =>
                    {
                        if (RefreshRequested != null)
                        {
                            RefreshRequested.Invoke();
                            return;
                        }

                        if (statusText != null)
                        {
                            statusText.text = $"> 已点击站点服务【{sTitle}】";
                        }
                    });
                }
                else
                {
                    string capturedTitle = sTitle;
                    btn.onClick.AddListener(() =>
                    {
                        if (statusText != null)
                        {
                            statusText.text = $"> 已点击站点服务【{capturedTitle}】（服务结算将在后续商店经济版本接入）";
                        }
                    });
                }
            }

            RefreshServiceAffordability();
        }

        private void SpawnItemCard(int slotIndex, ShopItemSlotData item, Vector2 anchoredPos, Vector2 size)
        {
            bool hasRelic = item.HasRelicMeta;
            RarityTier relicRarity = item.RelicRarity ?? RarityTier.TwoStar;
            bool isThreeStarRelic = hasRelic && relicRarity == RarityTier.ThreeStar;
            Color accentColor = hasRelic
                ? TacticalUiTheme.GetRelicStarAccentColor(relicRarity)
                : TacticalUiTheme.CyanGlow;
            Color borderColor = hasRelic
                ? accentColor
                : TacticalUiTheme.CyanSoft;
            string mechanismTag = TacticalUiTheme.NormalizeSpecialMechanismTag(item.SpecialMechanismTag);
            bool hasMechanismTag = !string.IsNullOrEmpty(mechanismTag);
            bool hasLore = !string.IsNullOrWhiteSpace(item.LoreText);

            var cardGo = new GameObject($"ShopItem_{slotIndex}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(itemsContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = cardGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.CardBg;

            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = borderColor;
            float borderThickness = isThreeStarRelic ? 2.5f : 2f;
            border.effectDistance = new Vector2(borderThickness, -borderThickness);

            var stripGo = new GameObject("TopStrip", typeof(RectTransform), typeof(Image));
            stripGo.transform.SetParent(cardGo.transform, false);
            RectTransform sRect = stripGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 1f);
            sRect.anchorMax = new Vector2(1f, 1f);
            sRect.pivot = new Vector2(0.5f, 1f);
            sRect.anchoredPosition = Vector2.zero;
            sRect.sizeDelta = new Vector2(0f, 6f);
            Image sImg = stripGo.GetComponent<Image>();
            sImg.color = accentColor;
            sImg.raycastTarget = false;

            TMP_Text starBadgeTmp = null;
            if (hasRelic)
            {
                string starBadgeLabel = isThreeStarRelic
                    ? $"{TacticalUiTheme.FormatRelicStarBadge(relicRarity)} 特殊机制"
                    : TacticalUiTheme.FormatRelicStarBadge(relicRarity);
                Image starPill = TacticalUiTheme.CreatePanel(
                    "RelicStarBadge",
                    cardGo.transform,
                    TacticalUiTheme.GetRelicStarFillColor(relicRarity),
                    accentColor,
                    isThreeStarRelic ? 1.8f : 1.4f);
                RectTransform spRect = starPill.rectTransform;
                spRect.anchorMin = new Vector2(0f, 1f);
                spRect.anchorMax = new Vector2(0f, 1f);
                spRect.pivot = new Vector2(0f, 1f);
                spRect.anchoredPosition = new Vector2(14f, -14f);
                spRect.sizeDelta = new Vector2(isThreeStarRelic ? 132f : 64f, 26f);

                TextMeshProUGUI spText = TacticalUiTheme.CreateText(
                    "StarBadgeText",
                    starPill.transform,
                    fontSourceText,
                    15f,
                    accentColor,
                    TextAlignmentOptions.Center,
                    true,
                    false);
                RectTransform sptRect = spText.rectTransform;
                sptRect.anchorMin = Vector2.zero;
                sptRect.anchorMax = Vector2.one;
                sptRect.offsetMin = new Vector2(4f, 1f);
                sptRect.offsetMax = new Vector2(-4f, -1f);
                spText.enableAutoSizing = true;
                spText.fontSizeMin = 12f;
                spText.fontSizeMax = 15f;
                spText.overflowMode = TextOverflowModes.Ellipsis;
                spText.text = $"<b>{starBadgeLabel}</b>";
                starBadgeTmp = spText;
            }

            TextMeshProUGUI stockTmp = TacticalUiTheme.CreateText(
                "StockTag",
                cardGo.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextMuted,
                hasRelic ? TextAlignmentOptions.Right : TextAlignmentOptions.Center,
                false,
                false);
            RectTransform stRect = stockTmp.rectTransform;
            if (hasRelic)
            {
                stRect.anchorMin = new Vector2(1f, 1f);
                stRect.anchorMax = new Vector2(1f, 1f);
                stRect.pivot = new Vector2(1f, 1f);
                stRect.anchoredPosition = new Vector2(-14f, -16f);
                stRect.sizeDelta = new Vector2(104f, 22f);
            }
            else
            {
                stRect.anchorMin = new Vector2(0f, 1f);
                stRect.anchorMax = new Vector2(1f, 1f);
                stRect.pivot = new Vector2(0.5f, 1f);
                stRect.anchoredPosition = new Vector2(0f, -92f);
                stRect.sizeDelta = new Vector2(-32f, 22f);
            }

            stockTmp.text = $"库存：{item.Stock}";

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "ItemText",
                cardGo.transform,
                fontSourceText,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 1f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.pivot = new Vector2(0.5f, 1f);
            tRect.anchoredPosition = new Vector2(0f, hasRelic ? -48f : -24f);
            tRect.sizeDelta = new Vector2(-28f, 34f);
            titleTmp.enableAutoSizing = true;
            titleTmp.fontSizeMin = 15f;
            titleTmp.fontSizeMax = 22f;
            titleTmp.overflowMode = TextOverflowModes.Ellipsis;
            titleTmp.text = $"<b>{item.Title}</b>";

            TextMeshProUGUI priceTmp = TacticalUiTheme.CreateText(
                "PriceTag",
                cardGo.transform,
                fontSourceText,
                20f,
                _currentCurrency >= item.Price ? AffordablePriceColor : UnaffordablePriceColor,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform pRect = priceTmp.rectTransform;
            pRect.anchorMin = new Vector2(0f, 1f);
            pRect.anchorMax = new Vector2(1f, 1f);
            pRect.pivot = new Vector2(0.5f, 1f);
            pRect.anchoredPosition = new Vector2(0f, hasRelic ? -84f : -62f);
            pRect.sizeDelta = new Vector2(-28f, 26f);
            priceTmp.text = $"{item.Price} 星尘";

            TMP_Text mechanismTagTmp = null;
            if (hasMechanismTag)
            {
                Image mechPill = TacticalUiTheme.CreatePanel(
                    "SpecialMechanismPill",
                    cardGo.transform,
                    TacticalUiTheme.RelicMechanismFill,
                    TacticalUiTheme.RelicThreeStarAccent,
                    1.5f);
                RectTransform mpRect = mechPill.rectTransform;
                mpRect.anchorMin = new Vector2(0.5f, 1f);
                mpRect.anchorMax = new Vector2(0.5f, 1f);
                mpRect.pivot = new Vector2(0.5f, 1f);
                mpRect.anchoredPosition = new Vector2(0f, -114f);
                mpRect.sizeDelta = new Vector2(216f, 26f);

                TextMeshProUGUI mpText = TacticalUiTheme.CreateText(
                    "SpecialMechanismText",
                    mechPill.transform,
                    fontSourceText,
                    15f,
                    TacticalUiTheme.RelicThreeStarAccent,
                    TextAlignmentOptions.Center,
                    true,
                    false);
                RectTransform mptRect = mpText.rectTransform;
                mptRect.anchorMin = Vector2.zero;
                mptRect.anchorMax = Vector2.one;
                mptRect.offsetMin = new Vector2(6f, 1f);
                mptRect.offsetMax = new Vector2(-6f, -1f);
                mpText.enableAutoSizing = true;
                mpText.fontSizeMin = 12f;
                mpText.fontSizeMax = 15f;
                mpText.overflowMode = TextOverflowModes.Ellipsis;
                mpText.text = $"<b>{mechanismTag}</b>";
                mechanismTagTmp = mpText;
            }

            float descTop = hasRelic
                ? (hasMechanismTag ? -146f : -116f)
                : -120f;
            float descBottom = hasLore ? 122f : 66f;
            string formattedDesc = hasRelic
                ? TacticalUiTheme.HighlightSpecialMechanismInText(
                    KeywordTooltipCardView.FormatRichText(_keywordParser.Parse(item.Description, 0), includeLinks: false),
                    mechanismTag)
                : item.Description;

            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "ItemDesc",
                cardGo.transform,
                fontSourceText,
                15.5f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Top,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 0f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.offsetMin = new Vector2(16f, descBottom);
            dRect.offsetMax = new Vector2(-16f, descTop);
            descTmp.lineSpacing = 1.5f;
            descTmp.overflowMode = TextOverflowModes.Ellipsis;
            descTmp.text = formattedDesc;

            TMP_Text loreTmp = null;
            if (hasLore)
            {
                var dividerGo = new GameObject("LoreDivider", typeof(RectTransform), typeof(Image));
                dividerGo.transform.SetParent(cardGo.transform, false);
                RectTransform dvRect = dividerGo.GetComponent<RectTransform>();
                dvRect.anchorMin = new Vector2(0f, 0f);
                dvRect.anchorMax = new Vector2(1f, 0f);
                dvRect.pivot = new Vector2(0.5f, 0f);
                dvRect.offsetMin = new Vector2(16f, 118f);
                dvRect.offsetMax = new Vector2(-16f, 119f);
                Image dvImg = dividerGo.GetComponent<Image>();
                dvImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.28f);
                dvImg.raycastTarget = false;

                TextMeshProUGUI lt = TacticalUiTheme.CreateText(
                    "LoreText",
                    cardGo.transform,
                    fontSourceText,
                    13f,
                    TacticalUiTheme.RelicLoreColor,
                    TextAlignmentOptions.TopLeft,
                    true,
                    true);
                RectTransform ltRect = lt.rectTransform;
                ltRect.anchorMin = new Vector2(0f, 0f);
                ltRect.anchorMax = new Vector2(1f, 0f);
                ltRect.pivot = new Vector2(0.5f, 0f);
                ltRect.offsetMin = new Vector2(16f, 62f);
                ltRect.offsetMax = new Vector2(-16f, 114f);
                lt.lineSpacing = 1f;
                lt.overflowMode = TextOverflowModes.Ellipsis;
                lt.text = TacticalUiTheme.FormatRelicLoreRichText(item.LoreText, quote: true);
                loreTmp = lt;
            }

            Image buyBar = TacticalUiTheme.CreatePanel(
                "BuyBar",
                cardGo.transform,
                isThreeStarRelic ? TacticalUiTheme.RelicThreeStarFill : TacticalUiTheme.PrimaryActionBg,
                accentColor,
                1.5f);
            RectTransform bRect = buyBar.rectTransform;
            bRect.anchorMin = new Vector2(0f, 0f);
            bRect.anchorMax = new Vector2(1f, 0f);
            bRect.pivot = new Vector2(0.5f, 0f);
            bRect.anchoredPosition = new Vector2(0f, 14f);
            bRect.sizeDelta = new Vector2(-32f, 42f);

            TextMeshProUGUI buyLbl = TacticalUiTheme.CreateText("BuyLabel", buyBar.transform, fontSourceText, 18f, TacticalUiTheme.TextPrimary, TextAlignmentOptions.Center, false, false);
            RectTransform blRect = buyLbl.rectTransform;
            blRect.anchorMin = Vector2.zero;
            blRect.anchorMax = Vector2.one;
            blRect.offsetMin = Vector2.zero;
            blRect.offsetMax = Vector2.zero;
            buyLbl.text = $"{TacticalUiTheme.ActionArrow} 购买";

            Button btn = cardGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            int capturedIndex = slotIndex;
            btn.onClick.AddListener(() => ItemPurchaseRequested?.Invoke(capturedIndex));

            if (item.Relic != null)
            {
                RelicDefinition capturedRelic = item.Relic;
                RelicHoverRelay hoverRelay = cardGo.AddComponent<RelicHoverRelay>();
                hoverRelay.Bind(
                    pos => ShowRelicTooltip(capturedRelic, pos),
                    RequestHideRelicTooltip);
            }

            _itemSlots.Add(new RenderedItemSlot
            {
                Root = cardGo,
                Button = btn,
                LabelText = titleTmp,
                PriceText = priceTmp,
                StockText = stockTmp,
                DescriptionText = descTmp,
                BuyLabelText = buyLbl,
                StarBadgeText = starBadgeTmp,
                MechanismTagText = mechanismTagTmp,
                LoreText = loreTmp,
                Relic = item.Relic,
                Price = item.Price,
                RemainingStock = item.Stock,
                CanPurchase = item.CanPurchase,
                UnpurchasableReason = item.UnpurchasableReason
            });
        }

        private void SpawnLockedShelfCard(int visualIndex, Vector2 anchoredPos, Vector2 size)
        {
            Image card = TacticalUiTheme.CreatePanel(
                $"ShopShelfSlotLocked_{visualIndex}",
                itemsContainer,
                TacticalUiTheme.LockedBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            RectTransform rect = card.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            TextMeshProUGUI lbl = TacticalUiTheme.CreateText(
                "LockedLabel",
                card.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                true,
                true);
            RectTransform lRect = lbl.rectTransform;
            lRect.anchorMin = Vector2.zero;
            lRect.anchorMax = Vector2.one;
            lRect.offsetMin = new Vector2(24f, 24f);
            lRect.offsetMax = new Vector2(-24f, -24f);
            lbl.text = $"<b>扩展货位 #{visualIndex + 1}</b>\n\n<size=16>星际货船补货中\n[ 暂未开放 ]</size>";

            _decorativeShelfCards.Add(card.gameObject);
        }

        private void ClearFeaturedRelics()
        {
            for (int i = 0; i < _featuredRelicSlots.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_featuredRelicSlots[i].Root);
            }

            _featuredRelicSlots.Clear();
        }

        private void ShowRelicTooltip(RelicDefinition relic, Vector2 screenPosition)
        {
            if (relic == null)
            {
                return;
            }

            UnitHoverTooltipView tooltip = ResolveOrCreateRelicTooltip();
            tooltip?.ShowRelic(relic, screenPosition, _keywordParser);
        }

        private void RequestHideRelicTooltip()
        {
            UnitHoverTooltipView tooltip = ResolveExistingRelicTooltip();
            tooltip?.RequestHideFromTrigger();
        }

        private UnitHoverTooltipView ResolveExistingRelicTooltip()
        {
            if (hoverTooltipView != null
                && (hoverTooltipView.transform.parent == null || hoverTooltipView.transform.parent.gameObject.activeInHierarchy))
            {
                return hoverTooltipView;
            }

            return _runtimeRelicTooltip;
        }

        private UnitHoverTooltipView ResolveOrCreateRelicTooltip()
        {
            UnitHoverTooltipView existing = ResolveExistingRelicTooltip();
            if (existing != null)
            {
                return existing;
            }

            _runtimeRelicTooltip = UnitHoverTooltipView.CreateRuntimeFallbackTooltip(
                ResolveRoot().transform,
                fontSourceText,
                "ShopRelicHoverTooltip_Runtime");
            return _runtimeRelicTooltip;
        }

        private void HideRelicTooltipImmediate()
        {
            if (hoverTooltipView != null && hoverTooltipView.ActiveRelic != null)
            {
                hoverTooltipView.Hide();
            }

            if (_runtimeRelicTooltip != null)
            {
                _runtimeRelicTooltip.Hide();
            }
        }

        private void ClearItems()
        {
            for (int i = 0; i < _itemSlots.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_itemSlots[i].Root);
            }

            _itemSlots.Clear();

            for (int i = 0; i < _decorativeShelfCards.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_decorativeShelfCards[i]);
            }

            _decorativeShelfCards.Clear();
        }

        private BuffFusionPanelView EnsureFusionPanelView()
        {
            if (_fusionPanelView == null)
            {
                _fusionPanelView = BuffFusionPanelView.CreateRuntimePanel(
                    ResolveRoot().transform,
                    fontSourceText,
                    "ShopBuffFusionPanel_Runtime");
                _fusionPanelView.FuseRequested += HandleFusionConfirmed;
            }

            return _fusionPanelView;
        }

        private void HandleFusionConfirmed(string targetFusionBuffId)
        {
            FusionConfirmed?.Invoke(targetFusionBuffId);
        }

        private void HandleDeckEntryClicked()
        {
            if (statusText != null)
            {
                statusText.text = "> 当前备战星灵编队可在进入战斗前的“布阵 / 角色信息”界面调整";
            }
        }

        private void HandleContinueClicked()
        {
            HideRelicTooltipImmediate();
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
