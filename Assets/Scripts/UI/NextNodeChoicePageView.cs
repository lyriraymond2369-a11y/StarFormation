using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20 独立全屏页面基座：每层 2–3 选 1 下一关选关页（NextNodeChoicePageView）。
    /// 顶部展示当前进度（第 X / N 层 | 选择下一站），居中渲染 1–3 张大卡片按钮（类型、中文名、简述、&gt; 前往）。
    /// 缺失场景引用时自动构建干净可交互的占位层级，方便后续按 Axure 精装替换。
    /// </summary>
    public sealed class NextNodeChoicePageView : MonoBehaviour
    {
        private sealed class ChoiceCardEntry
        {
            public MapNodeData Node;
            public GameObject Root;
            public Button Button;
            public TMP_Text LabelText;
        }

        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private RectTransform cardsContainer;
        [SerializeField] private TMP_Text footerStatusText;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<ChoiceCardEntry> _renderedCards = new List<ChoiceCardEntry>(3);
        private bool _initialized;

        public event Action<string> ChoiceSelected;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public int RenderedChoiceCount => _renderedCards.Count;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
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
        /// 渲染指定层的 1–3 张下一关候选大卡片。
        /// </summary>
        public void RenderChoices(
            int layerNumber,
            int totalLayers,
            IReadOnlyList<MapNodeData> choices,
            string subtitleOverride = null)
        {
            InitializeIfNeeded();
            ClearCards();

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "选择下一站");
            }

            int count = choices != null ? choices.Count : 0;
            if (subtitleText != null)
            {
                subtitleText.text = !string.IsNullOrWhiteSpace(subtitleOverride)
                    ? subtitleOverride
                    : (count <= 1
                        ? "> 请确认前往本层固定节点"
                        : $"> 请从以下 {count} 个下一关候选中任选 1 项前进");
            }

            if (count == 0)
            {
                if (footerStatusText != null)
                {
                    footerStatusText.text = "> 当前暂无可选节点";
                }

                return;
            }

            const float cardWidth = 440f;
            const float cardHeight = 520f;
            const float cardSpacing = 56f;
            float totalWidth = (count * cardWidth) + ((count - 1) * cardSpacing);
            float startX = (-totalWidth * 0.5f) + (cardWidth * 0.5f);

            for (int i = 0; i < count; i++)
            {
                MapNodeData node = choices[i];
                if (node == null)
                {
                    continue;
                }

                float x = startX + (i * (cardWidth + cardSpacing));
                SpawnChoiceCard(node, new Vector2(x, 0f), new Vector2(cardWidth, cardHeight));
            }

            if (footerStatusText != null)
            {
                footerStatusText.text = $"> 第 {Mathf.Max(1, layerNumber)} / {Mathf.Max(1, totalLayers)} 层  |  点击任意卡片立即出发";
            }
        }

        public bool TryGetChoiceButton(string nodeId, out Button button)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                string trimmed = nodeId.Trim();
                for (int i = 0; i < _renderedCards.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_renderedCards[i].Node.NodeId, trimmed))
                    {
                        button = _renderedCards[i].Button;
                        return button != null;
                    }
                }
            }

            button = null;
            return false;
        }

        public bool TryGetChoiceLabel(string nodeId, out string labelText)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                string trimmed = nodeId.Trim();
                for (int i = 0; i < _renderedCards.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_renderedCards[i].Node.NodeId, trimmed)
                        && _renderedCards[i].LabelText != null)
                    {
                        labelText = _renderedCards[i].LabelText.text;
                        return true;
                    }
                }
            }

            labelText = string.Empty;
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
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "选择下一站"),
                    "> 请选择下一站前进路线");
            }

            if (cardsContainer == null)
            {
                var containerGo = new GameObject("ChoiceCardsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                cardsContainer = containerGo.GetComponent<RectTransform>();
                cardsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                cardsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                cardsContainer.pivot = new Vector2(0.5f, 0.5f);
                cardsContainer.anchoredPosition = new Vector2(0f, -12f);
                cardsContainer.sizeDelta = new Vector2(1600f, 620f);
            }

            if (footerStatusText == null)
            {
                TextMeshProUGUI footerTmp = IndependentPageUiHelper.CreateText(
                    "FooterStatusText",
                    rootObj.transform,
                    fontSourceText,
                    22f,
                    new Color(0.753f, 0.847f, 0.941f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform fRect = footerTmp.rectTransform;
                fRect.anchorMin = new Vector2(0f, 0f);
                fRect.anchorMax = new Vector2(1f, 0f);
                fRect.pivot = new Vector2(0.5f, 0f);
                fRect.anchoredPosition = new Vector2(0f, 30f);
                fRect.sizeDelta = new Vector2(-120f, 40f);
                footerStatusText = footerTmp;
            }
        }

        private void SpawnChoiceCard(MapNodeData node, Vector2 anchoredPos, Vector2 size)
        {
            Color accent = IndependentPageUiHelper.GetNodeAccentColor(node.NodeType);
            string typeTag = NodeMapPageView.FormatNodeTypeLabel(node.NodeType);
            string displayName = IndependentPageUiHelper.FormatNodeDisplayName(node.NodeType);
            string desc = IndependentPageUiHelper.FormatNodeShortDescription(node.NodeType);

            var cardGo = new GameObject($"Card_{node.NodeId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardGo.transform.SetParent(cardsContainer, false);
            RectTransform rect = cardGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = cardGo.GetComponent<Image>();
            bg.color = IndependentPageUiHelper.CardBgColor;

            Outline border = cardGo.GetComponent<Outline>();
            border.effectColor = accent;
            border.effectDistance = new Vector2(2.5f, -2.5f);

            // 顶部色带装饰
            var stripGo = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            stripGo.transform.SetParent(cardGo.transform, false);
            RectTransform stripRect = stripGo.GetComponent<RectTransform>();
            stripRect.anchorMin = new Vector2(0f, 1f);
            stripRect.anchorMax = new Vector2(1f, 1f);
            stripRect.pivot = new Vector2(0.5f, 1f);
            stripRect.anchoredPosition = Vector2.zero;
            stripRect.sizeDelta = new Vector2(0f, 10f);
            Image stripImg = stripGo.GetComponent<Image>();
            stripImg.color = accent;
            stripImg.raycastTarget = false;

            TextMeshProUGUI label = IndependentPageUiHelper.CreateText(
                "CardText",
                cardGo.transform,
                fontSourceText,
                24f,
                new Color(0.945f, 0.961f, 0.976f, 1f),
                TextAlignmentOptions.Center);
            RectTransform labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(28f, 36f);
            labelRect.offsetMax = new Vector2(-28f, -36f);
            label.text = $"<size=22>{typeTag}</size>\n\n<size=36><b>{displayName}</b></size>\n\n<size=21>{desc}</size>\n\n<size=24>{IndependentPageUiHelper.ActionArrow} 前往</size>";

            Button btn = cardGo.GetComponent<Button>();
            string capturedId = node.NodeId;
            btn.onClick.AddListener(() => ChoiceSelected?.Invoke(capturedId));

            _renderedCards.Add(new ChoiceCardEntry
            {
                Node = node,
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
