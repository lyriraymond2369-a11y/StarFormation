using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20 独立全屏页面基座：独立事件页（EventPageView）。
    /// 提供标题、事件正文占位、2–3 个选项按钮槽与离开/继续按钮，缺失场景引用时可代码安全创建占位节点。
    /// </summary>
    public sealed class EventPageView : MonoBehaviour
    {
        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text eventTitleText;
        [SerializeField] private TMP_Text eventBodyText;
        [SerializeField] private RectTransform optionsContainer;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<Button> _optionButtons = new List<Button>(3);
        private bool _initialized;

        public event Action<int> OptionSelected;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string EventTitleText => eventTitleText != null ? eventTitleText.text : string.Empty;
        public string EventBodyText => eventBodyText != null ? eventBodyText.text : string.Empty;
        public int OptionButtonCount => _optionButtons.Count;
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

            ClearOptionButtons();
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
        /// 渲染事件节点页面标题、正文占位与 2–3 个选项槽。
        /// </summary>
        public void RenderEvent(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            string eventTitle = null,
            string eventBody = null,
            IReadOnlyList<string> optionLabels = null)
        {
            InitializeIfNeeded();
            ClearOptionButtons();

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "事件节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  独立事件页基座"
                    : "> 独立事件页基座";
            }

            if (eventTitleText != null)
            {
                eventTitleText.text = !string.IsNullOrWhiteSpace(eventTitle)
                    ? eventTitle
                    : "星海遗迹遭遇（事件占位）";
            }

            if (eventBodyText != null)
            {
                eventBodyText.text = !string.IsNullOrWhiteSpace(eventBody)
                    ? eventBody
                    : "前方星轨中漂浮着一座沉寂的古星阵信标，微弱的能量波纹仍在闪烁。\n本页为独立事件页基座，后续将按 Axure 线框接入完整事件文案与分支结算。";
            }

            IReadOnlyList<string> options = optionLabels != null && optionLabels.Count > 0
                ? optionLabels
                : new[]
                {
                    "> 选项一：解析星阵信号（事件分支占位）",
                    "> 选项二：搜集散落星尘（事件分支占位）",
                    "> 选项三：谨慎绕行观察（事件分支占位）"
                };

            const float btnWidth = 860f;
            const float btnHeight = 64f;
            const float spacing = 18f;
            float startY = ((options.Count - 1) * (btnHeight + spacing)) * 0.5f;

            for (int i = 0; i < options.Count; i++)
            {
                int capturedIndex = i;
                Button optBtn = IndependentPageUiHelper.CreateButton(
                    $"Btn_EventOption_{i}",
                    optionsContainer,
                    fontSourceText,
                    options[i],
                    22f,
                    IndependentPageUiHelper.ButtonBgColor,
                    new Vector2(btnWidth, btnHeight),
                    out _);
                RectTransform rect = optBtn.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(0f, startY - (i * (btnHeight + spacing)));

                optBtn.onClick.AddListener(() => HandleOptionClicked(capturedIndex));
                _optionButtons.Add(optBtn);
            }
        }

        /// <summary>更新事件结果反馈正文（点击选项后调用）。</summary>
        public void SetOutcomeBody(string outcomeText, bool disableOptions = true)
        {
            if (eventBodyText != null && !string.IsNullOrWhiteSpace(outcomeText))
            {
                eventBodyText.text = outcomeText;
            }

            if (disableOptions)
            {
                for (int i = 0; i < _optionButtons.Count; i++)
                {
                    if (_optionButtons[i] != null)
                    {
                        _optionButtons[i].interactable = false;
                    }
                }
            }
        }

        public bool TryGetOptionButton(int index, out Button button)
        {
            if (index >= 0 && index < _optionButtons.Count)
            {
                button = _optionButtons[index];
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
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "事件节点"),
                    "> 独立事件页基座");
            }

            if (eventTitleText == null || eventBodyText == null || optionsContainer == null)
            {
                var cardGo = new GameObject("EventMainCard", typeof(RectTransform), typeof(Image), typeof(Outline));
                cardGo.transform.SetParent(rootObj.transform, false);
                RectTransform cardRect = cardGo.GetComponent<RectTransform>();
                cardRect.anchorMin = new Vector2(0.5f, 0.5f);
                cardRect.anchorMax = new Vector2(0.5f, 0.5f);
                cardRect.pivot = new Vector2(0.5f, 0.5f);
                cardRect.anchoredPosition = new Vector2(0f, -10f);
                cardRect.sizeDelta = new Vector2(1160f, 760f);
                cardGo.GetComponent<Image>().color = IndependentPageUiHelper.CardBgColor;
                Outline border = cardGo.GetComponent<Outline>();
                border.effectColor = IndependentPageUiHelper.GetNodeAccentColor(MapNodeType.Event);
                border.effectDistance = new Vector2(2f, -2f);

                if (eventTitleText == null)
                {
                    TextMeshProUGUI titleTmp = IndependentPageUiHelper.CreateText(
                        "EventTitleText",
                        cardGo.transform,
                        fontSourceText,
                        34f,
                        new Color(0.945f, 0.961f, 0.976f, 1f),
                        TextAlignmentOptions.Center);
                    RectTransform tRect = titleTmp.rectTransform;
                    tRect.anchorMin = new Vector2(0f, 1f);
                    tRect.anchorMax = new Vector2(1f, 1f);
                    tRect.pivot = new Vector2(0.5f, 1f);
                    tRect.anchoredPosition = new Vector2(0f, -38f);
                    tRect.sizeDelta = new Vector2(-80f, 52f);
                    eventTitleText = titleTmp;
                }

                if (eventBodyText == null)
                {
                    TextMeshProUGUI bodyTmp = IndependentPageUiHelper.CreateText(
                        "EventBodyText",
                        cardGo.transform,
                        fontSourceText,
                        23f,
                        new Color(0.843f, 0.890f, 0.945f, 1f),
                        TextAlignmentOptions.Center);
                    RectTransform bRect = bodyTmp.rectTransform;
                    bRect.anchorMin = new Vector2(0f, 1f);
                    bRect.anchorMax = new Vector2(1f, 1f);
                    bRect.pivot = new Vector2(0.5f, 1f);
                    bRect.anchoredPosition = new Vector2(0f, -112f);
                    bRect.sizeDelta = new Vector2(-120f, 180f);
                    eventBodyText = bodyTmp;
                }

                if (optionsContainer == null)
                {
                    var optGo = new GameObject("EventOptionsContainer", typeof(RectTransform));
                    optGo.transform.SetParent(cardGo.transform, false);
                    optionsContainer = optGo.GetComponent<RectTransform>();
                    optionsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                    optionsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                    optionsContainer.pivot = new Vector2(0.5f, 0.5f);
                    optionsContainer.anchoredPosition = new Vector2(0f, -72f);
                    optionsContainer.sizeDelta = new Vector2(960f, 260f);
                }

                if (continueButton == null)
                {
                    continueButton = IndependentPageUiHelper.CreateButton(
                        "Btn_EventContinue",
                        cardGo.transform,
                        fontSourceText,
                        "> 离开并继续",
                        23f,
                        IndependentPageUiHelper.SecondaryButtonBgColor,
                        new Vector2(280f, 58f),
                        out _);
                    RectTransform cRect = continueButton.GetComponent<RectTransform>();
                    cRect.anchorMin = new Vector2(0.5f, 0f);
                    cRect.anchorMax = new Vector2(0.5f, 0f);
                    cRect.pivot = new Vector2(0.5f, 0f);
                    cRect.anchoredPosition = new Vector2(0f, 36f);
                }
            }
        }

        private void ClearOptionButtons()
        {
            for (int i = 0; i < _optionButtons.Count; i++)
            {
                if (_optionButtons[i] != null)
                {
                    IndependentPageUiHelper.DestroyChildSafe(_optionButtons[i].gameObject);
                }
            }

            _optionButtons.Clear();
        }

        private void HandleOptionClicked(int index)
        {
            OptionSelected?.Invoke(index);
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
