using System;
using System.Collections.Generic;
using StarGrid.Core.Config;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 设置页左侧模块页签（与 GameSettings 三模块一一对应，无空页签）。
    /// </summary>
    public enum SettingsTab
    {
        Audio = 0,
        Display = 1,
        Battle = 2
    }

    /// <summary>
    /// 设置页（settingpage）薄壳视图：
    /// 对接 T10 GameSettings 三模块（音频 Master/BGM/SFX、显示 1920x1200/1440x900 + 全屏、战斗倍速 1x/2x/4x），
    /// 支持模块切换、恢复默认、保存并应用与右上角关闭。
    /// </summary>
    public sealed class SettingsPanelView : MonoBehaviour
    {
        [Header("Root & Top Bar")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button closeButton;

        [Header("Left Module Tabs")]
        [SerializeField] private Button audioTabButton;
        [SerializeField] private Button displayTabButton;
        [SerializeField] private Button battleTabButton;
        [SerializeField] private GameObject audioSectionRoot;
        [SerializeField] private GameObject displaySectionRoot;
        [SerializeField] private GameObject battleSectionRoot;

        [Header("Audio Module (Master / BGM / SFX)")]
        [SerializeField] private Slider masterVolumeSlider;
        [SerializeField] private TMP_Text masterVolumeValueText;
        [SerializeField] private Slider bgmVolumeSlider;
        [SerializeField] private TMP_Text bgmVolumeValueText;
        [SerializeField] private Slider sfxVolumeSlider;
        [SerializeField] private TMP_Text sfxVolumeValueText;

        [Header("Display Module (16:10 Resolution & Fullscreen)")]
        [SerializeField] private Button resolution1920Button;
        [SerializeField] private Button resolution1440Button;
        [SerializeField] private TMP_Dropdown resolutionDropdown;
        [SerializeField] private TMP_Text currentResolutionText;
        [SerializeField] private Toggle fullscreenToggle;
        [SerializeField] private TMP_Text fullscreenStatusText;

        [Header("Battle Module (Speed 1x / 2x / 4x)")]
        [SerializeField] private Button speed1xButton;
        [SerializeField] private Button speed2xButton;
        [SerializeField] private Button speed4xButton;
        [SerializeField] private TMP_Dropdown battleSpeedDropdown;
        [SerializeField] private TMP_Text currentBattleSpeedText;

        [Header("Bottom Action Bar")]
        [SerializeField] private Button resetDefaultButton;
        [SerializeField] private Button saveAndApplyButton;
        [SerializeField] private TMP_Text statusMessageText;

        [Header("Visual Highlight Colors")]
        [SerializeField] private Color selectedOptionColor = new Color(0.22f, 0.74f, 0.97f, 1f);
        [SerializeField] private Color unselectedOptionColor = new Color(0.12f, 0.16f, 0.23f, 1f);

        /// <summary>T59 全屏覆盖式设置页不透明深海蓝黑背景色（彻底遮盖背后主界面文字）。</summary>
        public static readonly Color FullscreenBackdropColor = new Color(0.024f, 0.047f, 0.094f, 1.0f);

        /// <summary>T59 全屏设置页主体画布底色（深海蓝黑不透明）。</summary>
        public static readonly Color FullscreenSurfaceColor = new Color(0.031f, 0.059f, 0.118f, 1.0f);

        private GameSettings _workingSettings = GameSettings.Default;
        private SettingsTab _activeTab = SettingsTab.Audio;
        private bool _initialized;
        private bool _isRefreshingUi;
        private bool _fullscreenLayoutApplied;

        public event Action<GameSettings> SaveRequested;
        public event Action CloseRequested;
        public event Action<GameSettings> DraftChanged;

        public GameSettings CurrentDraft => _workingSettings;
        public SettingsTab ActiveTab => _activeTab;
        public bool IsVisible => ResolveRoot().activeSelf;
        public bool IsFullscreenLayoutApplied => _fullscreenLayoutApplied;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            UnbindControlListeners();
        }

        /// <summary>
        /// 幂等初始化滑条范围、下拉选项与控件监听。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureFullscreenLayout();
            ConfigureStaticControls();
            BindControlListeners();
            RefreshAllControls();
            ApplyTabVisuals();
            ShowStatusMessage(string.Empty);
        }

        /// <summary>
        /// 打开设置页并用当前生效设置填充草稿态。
        /// </summary>
        public void Open(IGameSettings currentSettings, SettingsTab initialTab = SettingsTab.Audio)
        {
            InitializeIfNeeded();
            EnsureFullscreenLayout();
            _workingSettings = GameSettingsValidator.Sanitize(currentSettings);
            _activeTab = initialTab;

            RefreshAllControls();
            ApplyTabVisuals();
            ShowStatusMessage(string.Empty);
            GameObject root = ResolveRoot();
            root.SetActive(true);
            root.transform.SetAsLastSibling();
        }

        /// <summary>
        /// 关闭设置页。
        /// </summary>
        public void Close()
        {
            InitializeIfNeeded();
            ShowStatusMessage(string.Empty);
            ResolveRoot().SetActive(false);
        }

        /// <summary>
        /// 控制设置页显隐。
        /// </summary>
        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 切换当前显示的设置模块（音频 / 显示 / 战斗）。
        /// </summary>
        public void SelectTab(SettingsTab tab)
        {
            InitializeIfNeeded();
            _activeTab = tab;
            ApplyTabVisuals();
        }

        /// <summary>
        /// 在底部状态条显示简短提示文案（为空时自动隐藏）。
        /// </summary>
        public void ShowStatusMessage(string message)
        {
            if (statusMessageText == null)
            {
                return;
            }

            bool hasMessage = !string.IsNullOrEmpty(message);
            statusMessageText.text = hasMessage ? message : string.Empty;
            statusMessageText.gameObject.SetActive(hasMessage);
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        /// <summary>
        /// T59 运行时全屏覆盖布局适配（适配 PC 16:10 / 1920x1200）：
        /// 将原居中弹窗式面板展开为全屏不透明深海蓝黑覆盖层，保持左侧标签、内容区及底栏按钮逻辑不变，
        /// 无需修改场景文件即可消除背后主界面文字透出问题。
        /// </summary>
        public void EnsureFullscreenLayout()
        {
            GameObject root = ResolveRoot();
            if (root == null)
            {
                return;
            }

            RectTransform rootRect = root.GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = root.AddComponent<RectTransform>();
            }

            if (rootRect.parent != null)
            {
                StretchFull(rootRect);
            }
            else
            {
                rootRect.anchorMin = new Vector2(0.5f, 0.5f);
                rootRect.anchorMax = new Vector2(0.5f, 0.5f);
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.anchoredPosition = Vector2.zero;
                rootRect.sizeDelta = new Vector2(TacticalUiTheme.ReferenceWidth, TacticalUiTheme.ReferenceHeight);
                rootRect.localScale = Vector3.one;
            }

            Image rootBg = root.GetComponent<Image>();
            if (rootBg == null)
            {
                rootBg = root.AddComponent<Image>();
            }

            rootBg.color = FullscreenBackdropColor;
            rootBg.raycastTarget = true;

            TacticalUiTheme.EnsureGridBackdropLayer(root.transform, alpha: 0.35f);

            // 查找旧居中弹窗外壳并拉伸至全屏，保持所有子控件引用与事件绑定原样保留
            Transform layoutContainer = ResolveAndStretchModalContainer(root.transform);
            if (layoutContainer != null && layoutContainer != root.transform)
            {
                AdaptFullscreenRegions(layoutContainer);
            }

            _fullscreenLayoutApplied = true;
        }

        private Transform ResolveAndStretchModalContainer(Transform rootTransform)
        {
            Transform probe = ResolveAnyControlTransform();
            Transform outerFrame = FindDirectChildAncestor(rootTransform, probe);
            if (outerFrame == null)
            {
                for (int i = 0; i < rootTransform.childCount; i++)
                {
                    Transform child = rootTransform.GetChild(i);
                    if (child != null && !string.Equals(child.name, "TacticalGridBackdrop", StringComparison.Ordinal))
                    {
                        outerFrame = child;
                        break;
                    }
                }
            }

            if (outerFrame == null)
            {
                return rootTransform;
            }

            if (outerFrame is RectTransform outerRect)
            {
                StretchFull(outerRect);
            }

            Image outerImage = outerFrame.GetComponent<Image>();
            if (outerImage != null)
            {
                outerImage.color = FullscreenBackdropColor;
            }

            // MainBattle.unity 中 SettingsPanel -> OuterBorderFrame -> InnerCardPanel -> 4 Regions
            Transform innerCard = FindDirectChildAncestor(outerFrame, probe);
            if (innerCard != null && outerFrame.childCount == 1)
            {
                if (innerCard is RectTransform innerRect)
                {
                    StretchFull(innerRect);
                }

                Image innerImage = innerCard.GetComponent<Image>();
                if (innerImage != null)
                {
                    innerImage.color = FullscreenSurfaceColor;
                }

                return innerCard;
            }

            return outerFrame;
        }

        private void AdaptFullscreenRegions(Transform layoutContainer)
        {
            const float topBarHeight = 112f;
            const float bottomBarHeight = 116f;
            const float sidePadding = 48f;
            const float leftTabsWidth = 320f;
            const float columnGap = 32f;
            const float verticalGap = 28f;

            Transform topBar = FindDirectChildAncestor(
                layoutContainer,
                titleText != null ? titleText.transform : (closeButton != null ? closeButton.transform : null));
            if (topBar is RectTransform topRect)
            {
                topRect.anchorMin = new Vector2(0f, 1f);
                topRect.anchorMax = new Vector2(1f, 1f);
                topRect.pivot = new Vector2(0.5f, 1f);
                topRect.offsetMin = new Vector2(0f, -topBarHeight);
                topRect.offsetMax = Vector2.zero;

                Image topImg = topRect.GetComponent<Image>();
                if (topImg != null)
                {
                    topImg.color = TacticalUiTheme.TopBarBg;
                }

                if (closeButton != null && closeButton.transform.parent == topBar && closeButton.transform is RectTransform closeRect)
                {
                    Vector2 size = closeRect.sizeDelta;
                    if (size.x < 40f || size.y < 40f)
                    {
                        size = new Vector2(64f, 64f);
                    }

                    closeRect.anchorMin = new Vector2(1f, 0.5f);
                    closeRect.anchorMax = new Vector2(1f, 0.5f);
                    closeRect.pivot = new Vector2(1f, 0.5f);
                    closeRect.anchoredPosition = new Vector2(-sidePadding, 0f);
                    closeRect.sizeDelta = size;
                }
            }

            Transform bottomBar = FindDirectChildAncestor(
                layoutContainer,
                saveAndApplyButton != null
                    ? saveAndApplyButton.transform
                    : (resetDefaultButton != null ? resetDefaultButton.transform : (statusMessageText != null ? statusMessageText.transform : null)));
            if (bottomBar is RectTransform bottomRect && bottomBar != topBar)
            {
                bottomRect.anchorMin = new Vector2(0f, 0f);
                bottomRect.anchorMax = new Vector2(1f, 0f);
                bottomRect.pivot = new Vector2(0.5f, 0f);
                bottomRect.offsetMin = Vector2.zero;
                bottomRect.offsetMax = new Vector2(0f, bottomBarHeight);

                Image bottomImg = bottomRect.GetComponent<Image>();
                if (bottomImg != null)
                {
                    bottomImg.color = TacticalUiTheme.BottomBarBg;
                }

                float saveWidth = 310f;
                if (saveAndApplyButton != null && saveAndApplyButton.transform.parent == bottomBar && saveAndApplyButton.transform is RectTransform saveRect)
                {
                    Vector2 size = saveRect.sizeDelta;
                    if (size.x < 120f || size.y < 44f)
                    {
                        size = new Vector2(310f, 72f);
                    }

                    saveWidth = size.x;
                    saveRect.anchorMin = new Vector2(1f, 0.5f);
                    saveRect.anchorMax = new Vector2(1f, 0.5f);
                    saveRect.pivot = new Vector2(1f, 0.5f);
                    saveRect.anchoredPosition = new Vector2(-sidePadding, 0f);
                    saveRect.sizeDelta = size;
                }

                float resetWidth = 236f;
                if (resetDefaultButton != null && resetDefaultButton.transform.parent == bottomBar && resetDefaultButton.transform is RectTransform resetRect)
                {
                    Vector2 size = resetRect.sizeDelta;
                    if (size.x < 120f || size.y < 44f)
                    {
                        size = new Vector2(236f, 72f);
                    }

                    resetWidth = size.x;
                    resetRect.anchorMin = new Vector2(1f, 0.5f);
                    resetRect.anchorMax = new Vector2(1f, 0.5f);
                    resetRect.pivot = new Vector2(1f, 0.5f);
                    resetRect.anchoredPosition = new Vector2(-(sidePadding + saveWidth + 24f), 0f);
                    resetRect.sizeDelta = size;
                }

                if (statusMessageText != null && statusMessageText.transform.parent == bottomBar && statusMessageText.transform is RectTransform statusRect)
                {
                    float rightReserve = sidePadding + saveWidth + resetWidth + 56f;
                    statusRect.anchorMin = new Vector2(0f, 0.5f);
                    statusRect.anchorMax = new Vector2(1f, 0.5f);
                    statusRect.pivot = new Vector2(0f, 0.5f);
                    statusRect.offsetMin = new Vector2(sidePadding, -36f);
                    statusRect.offsetMax = new Vector2(-rightReserve, 36f);
                }
            }

            Transform leftTabs = FindDirectChildAncestor(
                layoutContainer,
                audioTabButton != null
                    ? audioTabButton.transform
                    : (displayTabButton != null ? displayTabButton.transform : (battleTabButton != null ? battleTabButton.transform : null)));
            if (leftTabs is RectTransform leftRect && leftTabs != topBar && leftTabs != bottomBar)
            {
                leftRect.anchorMin = new Vector2(0f, 0f);
                leftRect.anchorMax = new Vector2(0f, 1f);
                leftRect.pivot = new Vector2(0f, 0.5f);
                leftRect.offsetMin = new Vector2(sidePadding, bottomBarHeight + verticalGap);
                leftRect.offsetMax = new Vector2(sidePadding + leftTabsWidth, -(topBarHeight + verticalGap));
            }

            Transform contentArea = FindDirectChildAncestor(
                layoutContainer,
                audioSectionRoot != null
                    ? audioSectionRoot.transform
                    : (displaySectionRoot != null ? displaySectionRoot.transform : (battleSectionRoot != null ? battleSectionRoot.transform : null)));
            if (contentArea is RectTransform contentRect && contentArea != topBar && contentArea != bottomBar && contentArea != leftTabs)
            {
                contentRect.anchorMin = new Vector2(0f, 0f);
                contentRect.anchorMax = new Vector2(1f, 1f);
                contentRect.pivot = new Vector2(0.5f, 0.5f);
                contentRect.offsetMin = new Vector2(sidePadding + leftTabsWidth + columnGap, bottomBarHeight + verticalGap);
                contentRect.offsetMax = new Vector2(-sidePadding, -(topBarHeight + verticalGap));
            }
        }

        private Transform ResolveAnyControlTransform()
        {
            if (audioTabButton != null) return audioTabButton.transform;
            if (audioSectionRoot != null) return audioSectionRoot.transform;
            if (titleText != null) return titleText.transform;
            if (saveAndApplyButton != null) return saveAndApplyButton.transform;
            if (closeButton != null) return closeButton.transform;
            return null;
        }

        private static Transform FindDirectChildAncestor(Transform parent, Transform descendant)
        {
            if (parent == null || descendant == null)
            {
                return null;
            }

            Transform current = descendant;
            while (current != null && current.parent != null)
            {
                if (current.parent == parent)
                {
                    return current;
                }

                current = current.parent;
            }

            return null;
        }

        private static void StretchFull(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private void ConfigureStaticControls()
        {
            if (titleText != null && string.IsNullOrWhiteSpace(titleText.text))
            {
                titleText.text = "设置";
            }

            ConfigureVolumeSlider(masterVolumeSlider);
            ConfigureVolumeSlider(bgmVolumeSlider);
            ConfigureVolumeSlider(sfxVolumeSlider);

            if (resolutionDropdown != null)
            {
                IReadOnlyList<ResolutionOption> resolutions = GameSettingsValidator.SupportedResolutions;
                var options = new List<string>(resolutions.Count);
                for (int i = 0; i < resolutions.Count; i++)
                {
                    options.Add($"{resolutions[i].Width}x{resolutions[i].Height}");
                }

                resolutionDropdown.ClearOptions();
                resolutionDropdown.AddOptions(options);
            }

            if (battleSpeedDropdown != null)
            {
                IReadOnlyList<int> speeds = GameSettingsValidator.SupportedBattleSpeeds;
                var options = new List<string>(speeds.Count);
                for (int i = 0; i < speeds.Count; i++)
                {
                    options.Add($"{speeds[i]}x");
                }

                battleSpeedDropdown.ClearOptions();
                battleSpeedDropdown.AddOptions(options);
            }
        }

        private static void ConfigureVolumeSlider(Slider slider)
        {
            if (slider == null)
            {
                return;
            }

            slider.minValue = GameSettingsValidator.MinVolume;
            slider.maxValue = GameSettingsValidator.MaxVolume;
            slider.wholeNumbers = false;
        }

        private void BindControlListeners()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(HandleCloseClicked);
            }

            if (audioTabButton != null)
            {
                audioTabButton.onClick.AddListener(HandleAudioTabClicked);
            }

            if (displayTabButton != null)
            {
                displayTabButton.onClick.AddListener(HandleDisplayTabClicked);
            }

            if (battleTabButton != null)
            {
                battleTabButton.onClick.AddListener(HandleBattleTabClicked);
            }

            if (masterVolumeSlider != null)
            {
                masterVolumeSlider.onValueChanged.AddListener(HandleMasterVolumeChanged);
            }

            if (bgmVolumeSlider != null)
            {
                bgmVolumeSlider.onValueChanged.AddListener(HandleBgmVolumeChanged);
            }

            if (sfxVolumeSlider != null)
            {
                sfxVolumeSlider.onValueChanged.AddListener(HandleSfxVolumeChanged);
            }

            if (resolution1920Button != null)
            {
                resolution1920Button.onClick.AddListener(HandleResolution1920Clicked);
            }

            if (resolution1440Button != null)
            {
                resolution1440Button.onClick.AddListener(HandleResolution1440Clicked);
            }

            if (resolutionDropdown != null)
            {
                resolutionDropdown.onValueChanged.AddListener(HandleResolutionDropdownChanged);
            }

            if (fullscreenToggle != null)
            {
                fullscreenToggle.onValueChanged.AddListener(HandleFullscreenToggleChanged);
            }

            if (speed1xButton != null)
            {
                speed1xButton.onClick.AddListener(HandleSpeed1xClicked);
            }

            if (speed2xButton != null)
            {
                speed2xButton.onClick.AddListener(HandleSpeed2xClicked);
            }

            if (speed4xButton != null)
            {
                speed4xButton.onClick.AddListener(HandleSpeed4xClicked);
            }

            if (battleSpeedDropdown != null)
            {
                battleSpeedDropdown.onValueChanged.AddListener(HandleBattleSpeedDropdownChanged);
            }

            if (resetDefaultButton != null)
            {
                resetDefaultButton.onClick.AddListener(HandleResetDefaultClicked);
            }

            if (saveAndApplyButton != null)
            {
                saveAndApplyButton.onClick.AddListener(HandleSaveAndApplyClicked);
            }
        }

        private void UnbindControlListeners()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(HandleCloseClicked);
            }

            if (audioTabButton != null)
            {
                audioTabButton.onClick.RemoveListener(HandleAudioTabClicked);
            }

            if (displayTabButton != null)
            {
                displayTabButton.onClick.RemoveListener(HandleDisplayTabClicked);
            }

            if (battleTabButton != null)
            {
                battleTabButton.onClick.RemoveListener(HandleBattleTabClicked);
            }

            if (masterVolumeSlider != null)
            {
                masterVolumeSlider.onValueChanged.RemoveListener(HandleMasterVolumeChanged);
            }

            if (bgmVolumeSlider != null)
            {
                bgmVolumeSlider.onValueChanged.RemoveListener(HandleBgmVolumeChanged);
            }

            if (sfxVolumeSlider != null)
            {
                sfxVolumeSlider.onValueChanged.RemoveListener(HandleSfxVolumeChanged);
            }

            if (resolution1920Button != null)
            {
                resolution1920Button.onClick.RemoveListener(HandleResolution1920Clicked);
            }

            if (resolution1440Button != null)
            {
                resolution1440Button.onClick.RemoveListener(HandleResolution1440Clicked);
            }

            if (resolutionDropdown != null)
            {
                resolutionDropdown.onValueChanged.RemoveListener(HandleResolutionDropdownChanged);
            }

            if (fullscreenToggle != null)
            {
                fullscreenToggle.onValueChanged.RemoveListener(HandleFullscreenToggleChanged);
            }

            if (speed1xButton != null)
            {
                speed1xButton.onClick.RemoveListener(HandleSpeed1xClicked);
            }

            if (speed2xButton != null)
            {
                speed2xButton.onClick.RemoveListener(HandleSpeed2xClicked);
            }

            if (speed4xButton != null)
            {
                speed4xButton.onClick.RemoveListener(HandleSpeed4xClicked);
            }

            if (battleSpeedDropdown != null)
            {
                battleSpeedDropdown.onValueChanged.RemoveListener(HandleBattleSpeedDropdownChanged);
            }

            if (resetDefaultButton != null)
            {
                resetDefaultButton.onClick.RemoveListener(HandleResetDefaultClicked);
            }

            if (saveAndApplyButton != null)
            {
                saveAndApplyButton.onClick.RemoveListener(HandleSaveAndApplyClicked);
            }
        }

        private void ApplyTabVisuals()
        {
            if (audioSectionRoot != null)
            {
                audioSectionRoot.SetActive(_activeTab == SettingsTab.Audio);
            }

            if (displaySectionRoot != null)
            {
                displaySectionRoot.SetActive(_activeTab == SettingsTab.Display);
            }

            if (battleSectionRoot != null)
            {
                battleSectionRoot.SetActive(_activeTab == SettingsTab.Battle);
            }

            SetButtonSelectedVisual(audioTabButton, _activeTab == SettingsTab.Audio);
            SetButtonSelectedVisual(displayTabButton, _activeTab == SettingsTab.Display);
            SetButtonSelectedVisual(battleTabButton, _activeTab == SettingsTab.Battle);
        }

        private void RefreshAllControls()
        {
            _isRefreshingUi = true;
            try
            {
                RefreshAudioControls();
                RefreshDisplayControls();
                RefreshBattleControls();
            }
            finally
            {
                _isRefreshingUi = false;
            }
        }

        private void RefreshAudioControls()
        {
            if (masterVolumeSlider != null)
            {
                masterVolumeSlider.SetValueWithoutNotify(_workingSettings.MasterVolume);
            }

            if (masterVolumeValueText != null)
            {
                masterVolumeValueText.text = FormatVolumePercent(_workingSettings.MasterVolume);
            }

            if (bgmVolumeSlider != null)
            {
                bgmVolumeSlider.SetValueWithoutNotify(_workingSettings.BgmVolume);
            }

            if (bgmVolumeValueText != null)
            {
                bgmVolumeValueText.text = FormatVolumePercent(_workingSettings.BgmVolume);
            }

            if (sfxVolumeSlider != null)
            {
                sfxVolumeSlider.SetValueWithoutNotify(_workingSettings.SfxVolume);
            }

            if (sfxVolumeValueText != null)
            {
                sfxVolumeValueText.text = FormatVolumePercent(_workingSettings.SfxVolume);
            }
        }

        private void RefreshDisplayControls()
        {
            bool is1920 = _workingSettings.ResolutionWidth == GameSettingsValidator.DefaultResolutionWidth
                && _workingSettings.ResolutionHeight == GameSettingsValidator.DefaultResolutionHeight;
            bool is1440 = _workingSettings.ResolutionWidth == GameSettingsValidator.CompactResolutionWidth
                && _workingSettings.ResolutionHeight == GameSettingsValidator.CompactResolutionHeight;

            SetButtonSelectedVisual(resolution1920Button, is1920);
            SetButtonSelectedVisual(resolution1440Button, is1440);

            if (resolutionDropdown != null)
            {
                int index = FindResolutionIndex(_workingSettings.ResolutionWidth, _workingSettings.ResolutionHeight);
                if (index >= 0)
                {
                    resolutionDropdown.SetValueWithoutNotify(index);
                }
            }

            if (currentResolutionText != null)
            {
                currentResolutionText.text = $"当前分辨率：{_workingSettings.ResolutionWidth}x{_workingSettings.ResolutionHeight} (16:10)";
            }

            if (fullscreenToggle != null)
            {
                fullscreenToggle.SetIsOnWithoutNotify(_workingSettings.IsFullscreen);
            }

            if (fullscreenStatusText != null)
            {
                fullscreenStatusText.text = _workingSettings.IsFullscreen ? "全屏" : "窗口化";
            }
        }

        private void RefreshBattleControls()
        {
            int speed = _workingSettings.BattleSpeedMultiplier;
            SetButtonSelectedVisual(speed1xButton, speed == 1);
            SetButtonSelectedVisual(speed2xButton, speed == 2);
            SetButtonSelectedVisual(speed4xButton, speed == 4);

            if (battleSpeedDropdown != null)
            {
                int index = FindBattleSpeedIndex(speed);
                if (index >= 0)
                {
                    battleSpeedDropdown.SetValueWithoutNotify(index);
                }
            }

            if (currentBattleSpeedText != null)
            {
                currentBattleSpeedText.text = $"当前战斗倍速：{speed}x";
            }
        }

        private void SetButtonSelectedVisual(Button button, bool isSelected)
        {
            if (button == null || button.targetGraphic == null)
            {
                return;
            }

            button.targetGraphic.color = isSelected ? selectedOptionColor : unselectedOptionColor;
        }

        private void UpdateDraft(GameSettings updatedSettings, string statusHint = null)
        {
            _workingSettings = GameSettingsValidator.Sanitize(updatedSettings);
            RefreshAllControls();
            if (statusHint != null)
            {
                ShowStatusMessage(statusHint);
            }

            DraftChanged?.Invoke(_workingSettings);
        }

        private void HandleAudioTabClicked() => SelectTab(SettingsTab.Audio);
        private void HandleDisplayTabClicked() => SelectTab(SettingsTab.Display);
        private void HandleBattleTabClicked() => SelectTab(SettingsTab.Battle);

        private void HandleMasterVolumeChanged(float value)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            UpdateDraft(_workingSettings.WithMasterVolume(value), string.Empty);
        }

        private void HandleBgmVolumeChanged(float value)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            UpdateDraft(_workingSettings.WithBgmVolume(value), string.Empty);
        }

        private void HandleSfxVolumeChanged(float value)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            UpdateDraft(_workingSettings.WithSfxVolume(value), string.Empty);
        }

        private void HandleResolution1920Clicked()
        {
            UpdateDraft(
                _workingSettings.WithResolution(
                    GameSettingsValidator.DefaultResolutionWidth,
                    GameSettingsValidator.DefaultResolutionHeight),
                string.Empty);
        }

        private void HandleResolution1440Clicked()
        {
            UpdateDraft(
                _workingSettings.WithResolution(
                    GameSettingsValidator.CompactResolutionWidth,
                    GameSettingsValidator.CompactResolutionHeight),
                string.Empty);
        }

        private void HandleResolutionDropdownChanged(int index)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            IReadOnlyList<ResolutionOption> resolutions = GameSettingsValidator.SupportedResolutions;
            if (index >= 0 && index < resolutions.Count)
            {
                ResolutionOption option = resolutions[index];
                UpdateDraft(_workingSettings.WithResolution(option.Width, option.Height), string.Empty);
            }
        }

        private void HandleFullscreenToggleChanged(bool isFullscreen)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            UpdateDraft(_workingSettings.WithFullscreen(isFullscreen), string.Empty);
        }

        private void HandleSpeed1xClicked()
        {
            UpdateDraft(_workingSettings.WithBattleSpeed(1), string.Empty);
        }

        private void HandleSpeed2xClicked()
        {
            UpdateDraft(_workingSettings.WithBattleSpeed(2), string.Empty);
        }

        private void HandleSpeed4xClicked()
        {
            UpdateDraft(_workingSettings.WithBattleSpeed(4), string.Empty);
        }

        private void HandleBattleSpeedDropdownChanged(int index)
        {
            if (_isRefreshingUi)
            {
                return;
            }

            IReadOnlyList<int> speeds = GameSettingsValidator.SupportedBattleSpeeds;
            if (index >= 0 && index < speeds.Count)
            {
                UpdateDraft(_workingSettings.WithBattleSpeed(speeds[index]), string.Empty);
            }
        }

        private void HandleResetDefaultClicked()
        {
            UpdateDraft(GameSettings.Default, "已恢复默认设置，点击“保存并应用”生效");
        }

        private void HandleSaveAndApplyClicked()
        {
            GameSettings sanitized = GameSettingsValidator.Sanitize(_workingSettings);
            _workingSettings = sanitized;
            RefreshAllControls();
            SaveRequested?.Invoke(sanitized);
        }

        private void HandleCloseClicked()
        {
            if (CloseRequested != null)
            {
                CloseRequested.Invoke();
            }
            else
            {
                Close();
            }
        }

        private static string FormatVolumePercent(float volume)
        {
            int percent = Mathf.RoundToInt(GameSettingsValidator.ClampVolume(volume, 0f) * 100f);
            return $"{percent}%";
        }

        private static int FindResolutionIndex(int width, int height)
        {
            IReadOnlyList<ResolutionOption> resolutions = GameSettingsValidator.SupportedResolutions;
            for (int i = 0; i < resolutions.Count; i++)
            {
                if (resolutions[i].Width == width && resolutions[i].Height == height)
                {
                    return i;
                }
            }

            return 0;
        }

        private static int FindBattleSpeedIndex(int speedMultiplier)
        {
            IReadOnlyList<int> speeds = GameSettingsValidator.SupportedBattleSpeeds;
            for (int i = 0; i < speeds.Count; i++)
            {
                if (speeds[i] == speedMultiplier)
                {
                    return i;
                }
            }

            return 0;
        }
    }
}
