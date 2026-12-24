using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20 独立全屏页面基座：独立商店页（ShopPageView）。
    /// 提供货币占位展示、商品卡片槽列表与离开/继续按钮，缺失场景引用时可代码安全创建占位节点。
    /// </summary>
    public sealed class ShopPageView : MonoBehaviour
    {
        public readonly struct ShopItemSlotData
        {
            public readonly string Title;
            public readonly int Price;
            public readonly string Description;

            public ShopItemSlotData(string title, int price, string description)
            {
                Title = title ?? string.Empty;
                Price = price;
                Description = description ?? string.Empty;
            }
        }

        private sealed class RenderedItemSlot
        {
            public GameObject Root;
            public Button Button;
            public TMP_Text LabelText;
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

        private readonly List<RenderedItemSlot> _itemSlots = new List<RenderedItemSlot>(3);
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
        /// 渲染商店节点顶部进度、货币占位与商品卡片槽。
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
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  星尘补给站（基座占位）"
                    : "> 星尘补给站（基座占位）";
            }

            UpdateCurrencyDisplay(placeholderCurrency);

            if (statusText != null)
            {
                statusText.text = "> 选择商品预览占位交互，或点击下方“离开商店”继续前进";
            }

            IReadOnlyList<ShopItemSlotData> catalog = items != null && items.Count > 0
                ? items
                : new[]
                {
                    new ShopItemSlotData("星尘强化包", 50, "商店商品槽 1（待接入 Buff/属性购买）"),
                    new ShopItemSlotData("星轨遗物箱", 90, "商店商品槽 2（待接入遗物商店池）"),
                    new ShopItemSlotData("紧急修复剂", 40, "商店商品槽 3（待接入队伍补给服务）")
                };

            const float cardWidth = 420f;
            const float cardHeight = 420f;
            const float spacing = 48f;
            float totalWidth = (catalog.Count * cardWidth) + ((catalog.Count - 1) * spacing);
            float startX = (-totalWidth * 0.5f) + (cardWidth * 0.5f);

            for (int i = 0; i < catalog.Count; i++)
            {
                float x = startX + (i * (cardWidth + spacing));
                SpawnItemCard(i, catalog[i], new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }
        }

        public void UpdateCurrencyDisplay(int currencyAmount)
        {
            if (currencyText != null)
            {
                currencyText.text = $"星尘货币：{Mathf.Max(0, currencyAmount)}（占位）";
            }
        }

        public void MarkItemPurchased(int slotIndex, string feedbackMessage)
        {
            if (slotIndex >= 0 && slotIndex < _itemSlots.Count)
            {
                RenderedItemSlot slot = _itemSlots[slotIndex];
                if (slot.Button != null)
                {
                    slot.Button.interactable = false;
                }

                if (slot.LabelText != null)
                {
                    slot.LabelText.text = $"{slot.LabelText.text}\n[已选购]";
                }
            }

            if (statusText != null && !string.IsNullOrWhiteSpace(feedbackMessage))
            {
                statusText.text = feedbackMessage;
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
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "商店节点"),
                    "> 星尘补给站（基座占位）");
            }

            if (currencyText == null)
            {
                TextMeshProUGUI curTmp = IndependentPageUiHelper.CreateText(
                    "CurrencyText",
                    rootObj.transform,
                    fontSourceText,
                    28f,
                    new Color(0.984f, 0.749f, 0.141f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform cRect = curTmp.rectTransform;
                cRect.anchorMin = new Vector2(0f, 1f);
                cRect.anchorMax = new Vector2(1f, 1f);
                cRect.pivot = new Vector2(0.5f, 1f);
                cRect.anchoredPosition = new Vector2(0f, -(IndependentPageUiHelper.HeaderHeight + 28f));
                cRect.sizeDelta = new Vector2(-120f, 44f);
                currencyText = curTmp;
            }

            if (itemsContainer == null)
            {
                var containerGo = new GameObject("ShopItemsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                itemsContainer = containerGo.GetComponent<RectTransform>();
                itemsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                itemsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                itemsContainer.pivot = new Vector2(0.5f, 0.5f);
                itemsContainer.anchoredPosition = new Vector2(0f, 10f);
                itemsContainer.sizeDelta = new Vector2(1560f, 460f);
            }

            if (statusText == null)
            {
                TextMeshProUGUI stTmp = IndependentPageUiHelper.CreateText(
                    "ShopStatusText",
                    rootObj.transform,
                    fontSourceText,
                    22f,
                    new Color(0.753f, 0.847f, 0.941f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform sRect = stTmp.rectTransform;
                sRect.anchorMin = new Vector2(0f, 0f);
                sRect.anchorMax = new Vector2(1f, 0f);
                sRect.pivot = new Vector2(0.5f, 0f);
                sRect.anchoredPosition = new Vector2(0f, 126f);
                sRect.sizeDelta = new Vector2(-120f, 40f);
                statusText = stTmp;
            }

            if (continueButton == null)
            {
                continueButton = IndependentPageUiHelper.CreateButton(
                    "Btn_ShopContinue",
                    rootObj.transform,
                    fontSourceText,
                    "> 离开商店并继续",
                    23f,
                    IndependentPageUiHelper.SecondaryButtonBgColor,
                    new Vector2(280f, 58f),
                    out _);
                RectTransform btnRect = continueButton.GetComponent<RectTransform>();
                btnRect.anchorMin = new Vector2(0.5f, 0f);
                btnRect.anchorMax = new Vector2(0.5f, 0f);
                btnRect.pivot = new Vector2(0.5f, 0f);
                btnRect.anchoredPosition = new Vector2(0f, 44f);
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

            cardGo.GetComponent<Image>().color = IndependentPageUiHelper.CardBgColor;
            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = IndependentPageUiHelper.GetNodeAccentColor(MapNodeType.Shop);
            border.effectDistance = new Vector2(2f, -2f);

            TextMeshProUGUI label = IndependentPageUiHelper.CreateText(
                "ItemText",
                cardGo.transform,
                fontSourceText,
                22f,
                new Color(0.945f, 0.961f, 0.976f, 1f),
                TextAlignmentOptions.Center);
            RectTransform lRect = label.rectTransform;
            lRect.anchorMin = Vector2.zero;
            lRect.anchorMax = Vector2.one;
            lRect.offsetMin = new Vector2(24f, 26f);
            lRect.offsetMax = new Vector2(-24f, -26f);
            label.text =
                $"<size=30><b>{item.Title}</b></size>\n\n"
                + $"<size=24>价格：{item.Price} 星尘</size>\n\n"
                + $"<size=20>{item.Description}</size>\n\n"
                + $"<size=22>{IndependentPageUiHelper.ActionArrow} 购买</size>";

            Button btn = cardGo.GetComponent<Button>();
            int capturedIndex = slotIndex;
            btn.onClick.AddListener(() => ItemPurchaseRequested?.Invoke(capturedIndex));

            _itemSlots.Add(new RenderedItemSlot
            {
                Root = cardGo,
                Button = btn,
                LabelText = label
            });
        }

        private void ClearItems()
        {
            for (int i = 0; i < _itemSlots.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_itemSlots[i].Root);
            }

            _itemSlots.Clear();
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
