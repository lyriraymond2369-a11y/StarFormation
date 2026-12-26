using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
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

            public ShopItemSlotData(string title, int price, string description)
                : this(title, price, description, 1)
            {
            }

            public ShopItemSlotData(string title, int price, string description, int stock)
            {
                Title = title ?? string.Empty;
                Price = price;
                Description = description ?? string.Empty;
                Stock = stock < 0 ? 0 : stock;
            }
        }

        private sealed class RenderedItemSlot
        {
            public GameObject Root;
            public Button Button;
            public TMP_Text LabelText;
            public TMP_Text PriceText;
            public TMP_Text StockText;
            public int Price;
            public int RemainingStock;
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

        private readonly List<RenderedItemSlot> _itemSlots = new List<RenderedItemSlot>(5);
        private readonly List<GameObject> _decorativeShelfCards = new List<GameObject>(2);
        private Button _deckEntryButton;
        private int _currentCurrency;
        private bool _initialized;

        public event Action<int> ItemPurchaseRequested;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string CurrencyText => currencyText != null ? currencyText.text : string.Empty;
        public string StatusText => statusText != null ? statusText.text : string.Empty;
        public int ItemSlotCount => _itemSlots.Count;
        public Button ContinueButton => continueButton;

        private void Awake()
        {
            InitializeIfNeeded();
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
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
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
            InitializeIfNeeded();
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
                statusText.text = "> 选择货架商品购买，或点击右下 LEAVE SHOP > 继续前进";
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
            const float cardHeight = 296f;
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

            RefreshAllItemAffordability();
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

                if (slot.Button != null)
                {
                    slot.Button.interactable = canAfford;
                }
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

            // 行 1：上排 5 张商品卡货架（增大顶栏底边与第一排货架标题的垂直安全间距至 40px）
            if (itemsContainer == null)
            {
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Goods",
                    "SUPPLY GOODS // 补给商品货架（5 槽）",
                    TacticalUiTheme.CyanGlow,
                    -(TacticalUiTheme.TopBarHeight + 40f));

                var containerGo = new GameObject("ShopItemsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                itemsContainer = containerGo.GetComponent<RectTransform>();
                itemsContainer.anchorMin = new Vector2(0.5f, 1f);
                itemsContainer.anchorMax = new Vector2(0.5f, 1f);
                itemsContainer.pivot = new Vector2(0.5f, 1f);
                itemsContainer.anchoredPosition = new Vector2(0f, -(TacticalUiTheme.TopBarHeight + 76f));
                itemsContainer.sizeDelta = new Vector2(1780f, 304f);

                // 行 2：中排 3 件遗物卡货架
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Relics",
                    "RARE RELICS // 稀有遗物陈列（3 槽）",
                    TacticalUiTheme.AmberBright,
                    -(TacticalUiTheme.TopBarHeight + 402f));

                BuildRelicsRow(rootObj.transform, -(TacticalUiTheme.TopBarHeight + 436f));

                // 行 3：下排 3 项服务条（移除 / 升级 / 刷新）
                CreateShelfSectionLabel(
                    rootObj.transform,
                    "ShelfLabel_Services",
                    "OUTPOST SERVICES // 站点整备服务（移除 / 升级 / 刷新）",
                    TacticalUiTheme.EmeraldGlow,
                    -(TacticalUiTheme.TopBarHeight + 646f));

                BuildServicesRow(rootObj.transform, -(TacticalUiTheme.TopBarHeight + 680f));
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
            RectTransform rRect = rowGo.GetComponent<RectTransform>();
            rRect.anchorMin = new Vector2(0.5f, 1f);
            rRect.anchorMax = new Vector2(0.5f, 1f);
            rRect.pivot = new Vector2(0.5f, 1f);
            rRect.anchoredPosition = new Vector2(0f, anchoredY);
            rRect.sizeDelta = new Vector2(1766f, 184f);

            var relicSamples = new[]
            {
                ("星轨棱镜 [★★★]", "160 星尘", "战斗开始时为前排提供额外战术星御与星频充能（待接入遗物库交易）"),
                ("超频核心 [★★]", "110 星尘", "全队速度与破击率小幅提升，加速首轮爆发节奏（待接入遗物库交易）"),
                ("稳态陀螺 [★★]", "95 星尘", "受到暴击伤害降低并提升前排格挡稳定性（待接入遗物库交易）")
            };

            const float cardW = 568f;
            const float cardH = 180f;
            const float gap = 31f;
            float startX = -(cardW + gap);

            for (int i = 0; i < relicSamples.Length; i++)
            {
                int idx = i;
                (string rTitle, string rPrice, string rDesc) = relicSamples[i];
                var cardGo = new GameObject($"ShopRelicCard_{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
                cardGo.transform.SetParent(rowGo.transform, false);
                RectTransform rect = cardGo.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(startX + (i * (cardW + gap)), 0f);
                rect.sizeDelta = new Vector2(cardW, cardH);

                cardGo.GetComponent<Image>().color = TacticalUiTheme.CardBg;
                Outline border = cardGo.GetComponent<Outline>();
                border.effectColor = TacticalUiTheme.AmberGlow;
                border.effectDistance = new Vector2(2f, -2f);

                Image badge = TacticalUiTheme.CreatePanel("RelicBadge", cardGo.transform, TacticalUiTheme.AmberFill, TacticalUiTheme.AmberBright, 1.5f);
                RectTransform bRect = badge.rectTransform;
                bRect.anchorMin = new Vector2(0f, 0.5f);
                bRect.anchorMax = new Vector2(0f, 0.5f);
                bRect.pivot = new Vector2(0f, 0.5f);
                bRect.anchoredPosition = new Vector2(22f, 0f);
                bRect.sizeDelta = new Vector2(76f, 76f);

                TextMeshProUGUI bChar = TacticalUiTheme.CreateText("Char", badge.transform, fontSourceText, 30f, TacticalUiTheme.AmberBright, TextAlignmentOptions.Center, false, false);
                RectTransform bcRect = bChar.rectTransform;
                bcRect.anchorMin = Vector2.zero;
                bcRect.anchorMax = Vector2.one;
                bcRect.offsetMin = Vector2.zero;
                bcRect.offsetMax = Vector2.zero;
                bChar.text = "遗";

                TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText("Title", cardGo.transform, fontSourceText, 22f, TacticalUiTheme.TextPrimary, TextAlignmentOptions.Left, true, false);
                RectTransform tRect = titleTmp.rectTransform;
                tRect.anchorMin = new Vector2(0f, 1f);
                tRect.anchorMax = new Vector2(1f, 1f);
                tRect.pivot = new Vector2(0.5f, 1f);
                tRect.anchoredPosition = new Vector2(46f, -24f);
                tRect.sizeDelta = new Vector2(-132f, 30f);
                titleTmp.text = $"<b>{rTitle}</b>";

                TextMeshProUGUI priceTmp = TacticalUiTheme.CreateText("Price", cardGo.transform, fontSourceText, 19f, TacticalUiTheme.AmberBright, TextAlignmentOptions.Right, false, false);
                RectTransform pRect = priceTmp.rectTransform;
                pRect.anchorMin = new Vector2(1f, 1f);
                pRect.anchorMax = new Vector2(1f, 1f);
                pRect.pivot = new Vector2(1f, 1f);
                pRect.anchoredPosition = new Vector2(-22f, -24f);
                pRect.sizeDelta = new Vector2(128f, 28f);
                priceTmp.text = rPrice;

                TextMeshProUGUI descTmp = TacticalUiTheme.CreateText("Desc", cardGo.transform, fontSourceText, 17f, TacticalUiTheme.TextSecondary, TextAlignmentOptions.TopLeft, true, true);
                RectTransform dRect = descTmp.rectTransform;
                dRect.anchorMin = new Vector2(0f, 0f);
                dRect.anchorMax = new Vector2(1f, 1f);
                dRect.offsetMin = new Vector2(118f, 18f);
                dRect.offsetMax = new Vector2(-22f, -64f);
                descTmp.text = rDesc;

                Button btn = cardGo.GetComponent<Button>();
                btn.onClick.AddListener(() =>
                {
                    if (statusText != null)
                    {
                        statusText.text = $"> 已预览遗物槽位 {idx + 1}【{rTitle}】（遗物交易逻辑将在后续经济版本接入）";
                    }
                });
            }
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
                ("升级服务 // UPGRADE", "80 星尘", "强化已有永久 Buff 或星灵属性", TacticalUiTheme.CyanGlow),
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
                    out _,
                    1.5f);
                RectTransform rect = btn.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(startX + (i * (cardW + gap)), 0f);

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

        private void SpawnItemCard(int slotIndex, ShopItemSlotData item, Vector2 anchoredPos, Vector2 size)
        {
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
            border.effectColor = TacticalUiTheme.CyanSoft;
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
            sImg.color = TacticalUiTheme.CyanGlow;
            sImg.raycastTarget = false;

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "ItemText",
                cardGo.transform,
                fontSourceText,
                24f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                true,
                false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 1f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.pivot = new Vector2(0.5f, 1f);
            tRect.anchoredPosition = new Vector2(0f, -26f);
            tRect.sizeDelta = new Vector2(-32f, 34f);
            titleTmp.text = $"<b>{item.Title}</b>";

            TextMeshProUGUI priceTmp = TacticalUiTheme.CreateText(
                "PriceTag",
                cardGo.transform,
                fontSourceText,
                21f,
                _currentCurrency >= item.Price ? AffordablePriceColor : UnaffordablePriceColor,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform pRect = priceTmp.rectTransform;
            pRect.anchorMin = new Vector2(0f, 1f);
            pRect.anchorMax = new Vector2(1f, 1f);
            pRect.pivot = new Vector2(0.5f, 1f);
            pRect.anchoredPosition = new Vector2(0f, -66f);
            pRect.sizeDelta = new Vector2(-32f, 28f);
            priceTmp.text = $"{item.Price} 星尘";

            TextMeshProUGUI stockTmp = TacticalUiTheme.CreateText(
                "StockTag",
                cardGo.transform,
                fontSourceText,
                16f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform stRect = stockTmp.rectTransform;
            stRect.anchorMin = new Vector2(0f, 1f);
            stRect.anchorMax = new Vector2(1f, 1f);
            stRect.pivot = new Vector2(0.5f, 1f);
            stRect.anchoredPosition = new Vector2(0f, -96f);
            stRect.sizeDelta = new Vector2(-32f, 22f);
            stockTmp.text = $"库存：{item.Stock}";

            TextMeshProUGUI descTmp = TacticalUiTheme.CreateText(
                "ItemDesc",
                cardGo.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Top,
                true,
                true);
            RectTransform dRect = descTmp.rectTransform;
            dRect.anchorMin = new Vector2(0f, 1f);
            dRect.anchorMax = new Vector2(1f, 1f);
            dRect.pivot = new Vector2(0.5f, 1f);
            dRect.anchoredPosition = new Vector2(0f, -124f);
            dRect.sizeDelta = new Vector2(-36f, 86f);
            descTmp.text = item.Description;

            Image buyBar = TacticalUiTheme.CreatePanel("BuyBar", cardGo.transform, TacticalUiTheme.PrimaryActionBg, TacticalUiTheme.CyanGlow, 1.5f);
            RectTransform bRect = buyBar.rectTransform;
            bRect.anchorMin = new Vector2(0f, 0f);
            bRect.anchorMax = new Vector2(1f, 0f);
            bRect.pivot = new Vector2(0.5f, 0f);
            bRect.anchoredPosition = new Vector2(0f, 18f);
            bRect.sizeDelta = new Vector2(-36f, 44f);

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

            _itemSlots.Add(new RenderedItemSlot
            {
                Root = cardGo,
                Button = btn,
                LabelText = titleTmp,
                PriceText = priceTmp,
                StockText = stockTmp,
                Price = item.Price,
                RemainingStock = item.Stock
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

        private void HandleDeckEntryClicked()
        {
            if (statusText != null)
            {
                statusText.text = "> 当前备战星灵编队可在进入战斗前的“布阵 / 角色信息”界面调整";
            }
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
