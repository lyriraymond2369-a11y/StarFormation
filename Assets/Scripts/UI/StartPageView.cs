using System;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace StarGrid.UI
{
    /// <summary>
    /// 标题主界面（startpage）薄壳视图：
    /// 承接启动入口，提供“开始游戏 / 游戏规则 / 设置 / 退出游戏”交互并转发给 GameSessionPresenter，
    /// 同时提供游戏规则说明弹窗（支持 Inspector 绑定或运行时兜底构建）。
    /// </summary>
    public sealed class StartPageView : MonoBehaviour
    {
        [Header("Root")]
        [SerializeField] private GameObject panelRoot;

        [Header("Primary Buttons")]
        [SerializeField] private Button startGameButton;
        [SerializeField] private Button gameRulesButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button quitGameButton;

        [Header("Game Rules Modal (Optional)")]
        [SerializeField] private GameObject gameRulesPanelRoot;
        [SerializeField] private TMP_Text gameRulesTitleText;
        [SerializeField] private TMP_Text gameRulesBodyText;
        [SerializeField] private Button gameRulesCloseButton;

        [Header("Optional Labels")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text versionText;

        [Header("Hero Video Background (Optional)")]
        [SerializeField] private RawImage heroVideoBackground;
        [SerializeField] private VideoPlayer heroVideoPlayer;
        [SerializeField] private Image heroLeftGradientScrim;

        private readonly KeywordTextParser _keywordParser = new KeywordTextParser();
        private Button _runtimeGameRulesButton;
        private GameObject _runtimeGameRulesModalRoot;
        private TMP_Text _runtimeGameRulesTitleText;
        private TMP_Text _runtimeGameRulesBodyText;
        private Button _runtimeGameRulesCloseButton;
        private bool _initialized;

        public event Action StartGameRequested;
        public event Action GameRulesRequested;
        public event Action SettingsRequested;
        public event Action QuitGameRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public bool HasHeroVideoBackground => heroVideoBackground != null;
        public bool HasHeroVideoPlayer => heroVideoPlayer != null;
        public bool HasHeroLeftGradientScrim => heroLeftGradientScrim != null;
        public bool HasHeroVideoBinding => heroVideoBackground != null && heroVideoPlayer != null;
        public bool IsHeroVideoPlaying => heroVideoPlayer != null && heroVideoPlayer.isPlaying;

        public bool IsGameRulesModalVisible
        {
            get
            {
                GameObject modal = ResolveExistingGameRulesModal();
                return modal != null && modal.activeSelf;
            }
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDisable()
        {
            if (heroVideoPlayer != null && heroVideoPlayer.isActiveAndEnabled && heroVideoPlayer.isPlaying)
            {
                heroVideoPlayer.Pause();
            }
        }

        private void OnDestroy()
        {
            UnbindButtonListeners();
        }

        /// <summary>
        /// 幂等初始化按钮事件绑定与开始界面「游戏规则」入口。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureRuntimeGameRulesButtonIfMissing();
            BindButtonListeners();
            HideGameRulesModal();
        }

        /// <summary>
        /// 显示或隐藏标题主界面，并按显隐状态联动可选主角待机视频播放/暂停。
        /// </summary>
        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            if (!visible)
            {
                if (heroVideoPlayer != null && heroVideoPlayer.isActiveAndEnabled)
                {
                    heroVideoPlayer.Pause();
                }

                HideGameRulesModal();
                ResolveRoot().SetActive(false);
                return;
            }

            ResolveRoot().SetActive(true);

            if (heroVideoPlayer != null)
            {
                heroVideoPlayer.isLooping = true;
                if (heroVideoPlayer.isActiveAndEnabled && !heroVideoPlayer.isPlaying)
                {
                    heroVideoPlayer.Play();
                }
            }
        }

        /// <summary>
        /// 打开开始界面「游戏规则」弹窗（开启 Rich Text 渲染）。
        /// </summary>
        public void ShowGameRulesModal(string title, string body)
        {
            InitializeIfNeeded();
            EnsureGameRulesModalReady();

            TMP_Text effectiveTitle = gameRulesTitleText != null ? gameRulesTitleText : _runtimeGameRulesTitleText;
            TMP_Text effectiveBody = gameRulesBodyText != null ? gameRulesBodyText : _runtimeGameRulesBodyText;
            GameObject effectiveModal = ResolveExistingGameRulesModal();

            if (effectiveTitle != null)
            {
                effectiveTitle.text = string.IsNullOrWhiteSpace(title)
                    ? GameSessionPresenter.GameRulesModalTitle
                    : title;
            }

            if (effectiveBody != null)
            {
                effectiveBody.richText = true;
                KeywordParseResult parsed = _keywordParser.Parse(body ?? string.Empty, 0);
                effectiveBody.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: false);
            }

            if (effectiveModal != null)
            {
                effectiveModal.SetActive(true);
                effectiveModal.transform.SetAsLastSibling();
            }
        }

        /// <summary>
        /// 关闭开始界面「游戏规则」弹窗。
        /// </summary>
        public void HideGameRulesModal()
        {
            GameObject effectiveModal = ResolveExistingGameRulesModal();
            if (effectiveModal != null)
            {
                effectiveModal.SetActive(false);
            }
        }

        /// <summary>
        /// 可选设置标题与版本文案。
        /// </summary>
        public void SetHeaderLabels(string title, string version = null)
        {
            if (titleText != null && title != null)
            {
                titleText.text = title;
            }

            if (versionText != null && version != null)
            {
                versionText.text = version;
            }
        }

        /// <summary>
        /// 退出游戏：Unity 编辑器下停止播放，Standalone 平台下退出应用。
        /// </summary>
        public static void QuitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        private Button ResolveGameRulesButton()
        {
            return gameRulesButton != null ? gameRulesButton : _runtimeGameRulesButton;
        }

        private GameObject ResolveExistingGameRulesModal()
        {
            return gameRulesPanelRoot != null ? gameRulesPanelRoot : _runtimeGameRulesModalRoot;
        }

        private void EnsureRuntimeGameRulesButtonIfMissing()
        {
            if (gameRulesButton != null || _runtimeGameRulesButton != null || settingsButton == null)
            {
                return;
            }

            Transform parent = settingsButton.transform.parent;
            if (parent == null)
            {
                return;
            }

            Button clone = Instantiate(settingsButton, parent);
            clone.name = "Btn_GameRules_Runtime";
            clone.onClick = new Button.ButtonClickedEvent();

            TMP_Text label = clone.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = GameSessionPresenter.GameRulesModalTitle;
            }

            LayoutGroup parentLayout = parent.GetComponent<LayoutGroup>();
            if (parentLayout != null)
            {
                clone.transform.SetSiblingIndex(settingsButton.transform.GetSiblingIndex() + 1);
            }
            else
            {
                RectTransform settingsRect = settingsButton.transform as RectTransform;
                RectTransform cloneRect = clone.transform as RectTransform;
                RectTransform quitRect = quitGameButton != null ? quitGameButton.transform as RectTransform : null;

                if (settingsRect != null && cloneRect != null)
                {
                    float stepY = quitRect != null
                        ? Mathf.Abs(settingsRect.anchoredPosition.y - quitRect.anchoredPosition.y)
                        : settingsRect.sizeDelta.y + 22f;
                    if (stepY < 10f)
                    {
                        stepY = settingsRect.sizeDelta.y + 22f;
                    }

                    cloneRect.anchoredPosition = new Vector2(
                        settingsRect.anchoredPosition.x,
                        settingsRect.anchoredPosition.y - stepY);

                    if (quitRect != null)
                    {
                        quitRect.anchoredPosition = new Vector2(
                            quitRect.anchoredPosition.x,
                            cloneRect.anchoredPosition.y - stepY);
                    }
                }
            }

            _runtimeGameRulesButton = clone;
        }

        private void EnsureGameRulesModalReady()
        {
            if (gameRulesPanelRoot != null || _runtimeGameRulesModalRoot != null)
            {
                return;
            }

            GameObject rootObj = ResolveRoot();
            TMP_Text fontSource = titleText != null
                ? titleText
                : (settingsButton != null ? settingsButton.GetComponentInChildren<TMP_Text>(true) : null);

            var scrimGo = new GameObject(
                "Panel_GameRules_Runtime",
                typeof(RectTransform),
                typeof(Image));
            scrimGo.transform.SetParent(rootObj.transform, false);
            RectTransform scrimRect = scrimGo.GetComponent<RectTransform>();
            scrimRect.anchorMin = Vector2.zero;
            scrimRect.anchorMax = Vector2.one;
            scrimRect.offsetMin = Vector2.zero;
            scrimRect.offsetMax = Vector2.zero;
            Image scrimImage = scrimGo.GetComponent<Image>();
            scrimImage.color = new Color(0.015f, 0.030f, 0.065f, 0.80f);
            scrimImage.raycastTarget = true;

            var cardGo = new GameObject(
                "GameRulesCard",
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline));
            cardGo.transform.SetParent(scrimGo.transform, false);
            RectTransform cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(1080f, 660f);
            cardRect.anchoredPosition = Vector2.zero;
            Image cardBg = cardGo.GetComponent<Image>();
            cardBg.color = new Color(0.059f, 0.090f, 0.165f, 0.97f);
            cardBg.raycastTarget = true;
            Outline cardBorder = cardGo.GetComponent<Outline>();
            cardBorder.effectColor = new Color(0.220f, 0.741f, 0.973f, 0.65f);
            cardBorder.effectDistance = new Vector2(2f, -2f);

            TextMeshProUGUI titleTmp = CreateModalText(
                "Title",
                cardGo.transform,
                fontSource,
                34f,
                new Color(0.945f, 0.961f, 0.976f, 1f),
                TextAlignmentOptions.Left);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -28f);
            titleRect.sizeDelta = new Vector2(-80f, 48f);

            TextMeshProUGUI bodyTmp = CreateModalText(
                "Body",
                cardGo.transform,
                fontSource,
                25f,
                new Color(0.867f, 0.902f, 0.949f, 1f),
                TextAlignmentOptions.TopLeft);
            bodyTmp.textWrappingMode = TextWrappingModes.Normal;
            bodyTmp.overflowMode = TextOverflowModes.Overflow;
            bodyTmp.lineSpacing = 12f;
            bodyTmp.richText = true;
            RectTransform bodyRect = bodyTmp.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(40f, 108f);
            bodyRect.offsetMax = new Vector2(-40f, -96f);

            var closeGo = new GameObject(
                "Btn_CloseGameRules",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button));
            closeGo.transform.SetParent(cardGo.transform, false);
            RectTransform closeRect = closeGo.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(0.5f, 0f);
            closeRect.anchorMax = new Vector2(0.5f, 0f);
            closeRect.pivot = new Vector2(0.5f, 0f);
            closeRect.anchoredPosition = new Vector2(0f, 28f);
            closeRect.sizeDelta = new Vector2(220f, 56f);
            Image closeImg = closeGo.GetComponent<Image>();
            closeImg.color = new Color(0.118f, 0.227f, 0.373f, 0.95f);
            closeImg.raycastTarget = true;

            TextMeshProUGUI closeLabel = CreateModalText(
                "Label",
                closeGo.transform,
                fontSource,
                24f,
                Color.white,
                TextAlignmentOptions.Center);
            RectTransform closeLabelRect = closeLabel.rectTransform;
            closeLabelRect.anchorMin = Vector2.zero;
            closeLabelRect.anchorMax = Vector2.one;
            closeLabelRect.offsetMin = Vector2.zero;
            closeLabelRect.offsetMax = Vector2.zero;
            closeLabel.text = "关闭";

            Button closeBtn = closeGo.GetComponent<Button>();
            closeBtn.onClick.AddListener(HideGameRulesModal);

            _runtimeGameRulesModalRoot = scrimGo;
            _runtimeGameRulesTitleText = titleTmp;
            _runtimeGameRulesBodyText = bodyTmp;
            _runtimeGameRulesCloseButton = closeBtn;
            scrimGo.SetActive(false);
        }

        private static TextMeshProUGUI CreateModalText(
            string name,
            Transform parent,
            TMP_Text fontSource,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            if (fontSource != null)
            {
                if (fontSource.font != null)
                {
                    tmp.font = fontSource.font;
                }

                if (fontSource.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                }
            }

            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            return tmp;
        }

        private void BindButtonListeners()
        {
            if (startGameButton != null)
            {
                startGameButton.onClick.AddListener(HandleStartGameClicked);
            }

            Button rulesBtn = ResolveGameRulesButton();
            if (rulesBtn != null)
            {
                rulesBtn.onClick.AddListener(HandleGameRulesClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (quitGameButton != null)
            {
                quitGameButton.onClick.AddListener(HandleQuitGameClicked);
            }

            if (gameRulesCloseButton != null)
            {
                gameRulesCloseButton.onClick.AddListener(HideGameRulesModal);
            }
        }

        private void UnbindButtonListeners()
        {
            if (startGameButton != null)
            {
                startGameButton.onClick.RemoveListener(HandleStartGameClicked);
            }

            Button rulesBtn = ResolveGameRulesButton();
            if (rulesBtn != null)
            {
                rulesBtn.onClick.RemoveListener(HandleGameRulesClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (quitGameButton != null)
            {
                quitGameButton.onClick.RemoveListener(HandleQuitGameClicked);
            }

            if (gameRulesCloseButton != null)
            {
                gameRulesCloseButton.onClick.RemoveListener(HideGameRulesModal);
            }

            if (_runtimeGameRulesCloseButton != null)
            {
                _runtimeGameRulesCloseButton.onClick.RemoveListener(HideGameRulesModal);
            }
        }

        private void HandleStartGameClicked()
        {
            StartGameRequested?.Invoke();
        }

        private void HandleGameRulesClicked()
        {
            if (GameRulesRequested != null)
            {
                GameRulesRequested.Invoke();
            }
            else
            {
                ShowGameRulesModal(
                    GameSessionPresenter.GameRulesModalTitle,
                    GameSessionPresenter.BuildGameRulesDescription());
            }
        }

        private void HandleSettingsClicked()
        {
            SettingsRequested?.Invoke();
        }

        private void HandleQuitGameClicked()
        {
            if (QuitGameRequested != null)
            {
                QuitGameRequested.Invoke();
            }
            else
            {
                QuitApplication();
            }
        }
    }
}
