using System;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20 独立全屏页面基座：独立休整页（RestPageView）。
    /// 提供恢复 / 强化 / 离开选项槽与状态反馈，缺失场景引用时可代码安全创建占位节点。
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
            IndependentPageUiHelper.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染休整节点顶部进度与恢复/强化/离开选项槽。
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
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  安全星港休整（基座占位）"
                    : "> 安全星港休整（基座占位）";
            }

            if (statusText != null)
            {
                statusText.text = "> 请选择休整方式：恢复状态、战备强化，或直接离开继续前进";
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
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "休整节点"),
                    "> 安全星港休整（基座占位）");
            }

            if (healButton == null || enhanceButton == null || continueButton == null)
            {
                var containerGo = new GameObject("RestOptionsContainer", typeof(RectTransform));
                containerGo.transform.SetParent(rootObj.transform, false);
                RectTransform containerRect = containerGo.GetComponent<RectTransform>();
                containerRect.anchorMin = new Vector2(0.5f, 0.5f);
                containerRect.anchorMax = new Vector2(0.5f, 0.5f);
                containerRect.pivot = new Vector2(0.5f, 0.5f);
                containerRect.anchoredPosition = new Vector2(0f, 18f);
                containerRect.sizeDelta = new Vector2(1460f, 440f);

                if (healButton == null)
                {
                    healButton = IndependentPageUiHelper.CreateButton(
                        "Btn_RestHeal",
                        containerGo.transform,
                        fontSourceText,
                        "<size=32><b>恢复休整</b></size>\n\n<size=20>恢复全队状态与备战精力\n（基础回血/状态恢复回调占位）</size>\n\n<size=22>> 选择恢复</size>",
                        22f,
                        IndependentPageUiHelper.CardBgColor,
                        new Vector2(420f, 380f),
                        out _);
                    RectTransform rect = healButton.GetComponent<RectTransform>();
                    rect.anchorMin = new Vector2(0.5f, 0.5f);
                    rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = new Vector2(-460f, 0f);
                }

                if (enhanceButton == null)
                {
                    enhanceButton = IndependentPageUiHelper.CreateButton(
                        "Btn_RestEnhance",
                        containerGo.transform,
                        fontSourceText,
                        "<size=32><b>战备强化</b></size>\n\n<size=20>整备阵型并磨砺星灵战意\n（强化回调占位）</size>\n\n<size=22>> 选择强化</size>",
                        22f,
                        IndependentPageUiHelper.CardBgColor,
                        new Vector2(420f, 380f),
                        out _);
                    RectTransform rect = enhanceButton.GetComponent<RectTransform>();
                    rect.anchorMin = new Vector2(0.5f, 0.5f);
                    rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = Vector2.zero;
                }

                if (continueButton == null)
                {
                    continueButton = IndependentPageUiHelper.CreateButton(
                        "Btn_RestContinue",
                        containerGo.transform,
                        fontSourceText,
                        "<size=32><b>离开星港</b></size>\n\n<size=20>结束休整并前往下一层选关页</size>\n\n<size=22>> 离开并继续</size>",
                        22f,
                        IndependentPageUiHelper.SecondaryButtonBgColor,
                        new Vector2(420f, 380f),
                        out _);
                    RectTransform rect = continueButton.GetComponent<RectTransform>();
                    rect.anchorMin = new Vector2(0.5f, 0.5f);
                    rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = new Vector2(460f, 0f);
                }
            }

            if (statusText == null)
            {
                TextMeshProUGUI stTmp = IndependentPageUiHelper.CreateText(
                    "RestStatusText",
                    rootObj.transform,
                    fontSourceText,
                    23f,
                    new Color(0.753f, 0.847f, 0.941f, 1f),
                    TextAlignmentOptions.Center);
                RectTransform sRect = stTmp.rectTransform;
                sRect.anchorMin = new Vector2(0f, 0f);
                sRect.anchorMax = new Vector2(1f, 0f);
                sRect.pivot = new Vector2(0.5f, 0f);
                sRect.anchoredPosition = new Vector2(0f, 84f);
                sRect.sizeDelta = new Vector2(-120f, 44f);
                statusText = stTmp;
            }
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
