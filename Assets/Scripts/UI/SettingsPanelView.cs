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

        private GameSettings _workingSettings = GameSettings.Default;
        private SettingsTab _activeTab = SettingsTab.Audio;
        private bool _initialized;
        private bool _isRefreshingUi;

        public event Action<GameSettings> SaveRequested;
        public event Action CloseRequested;
        public event Action<GameSettings> DraftChanged;

        public GameSettings CurrentDraft => _workingSettings;
        public SettingsTab ActiveTab => _activeTab;
        public bool IsVisible => ResolveRoot().activeSelf;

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
            _workingSettings = GameSettingsValidator.Sanitize(currentSettings);
            _activeTab = initialTab;

            RefreshAllControls();
            ApplyTabVisuals();
            ShowStatusMessage(string.Empty);
            ResolveRoot().SetActive(true);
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
