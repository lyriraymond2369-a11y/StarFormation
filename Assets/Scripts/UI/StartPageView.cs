using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 标题主界面（startpage）薄壳视图：
    /// 承接启动入口，提供“开始游戏 / 设置 / 退出游戏”三项交互并转发给 GameSessionPresenter。
    /// </summary>
    public sealed class StartPageView : MonoBehaviour
    {
        [Header("Root")]
        [SerializeField] private GameObject panelRoot;

        [Header("Primary Buttons")]
        [SerializeField] private Button startGameButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button quitGameButton;

        [Header("Optional Labels")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text versionText;

        private bool _initialized;

        public event Action StartGameRequested;
        public event Action SettingsRequested;
        public event Action QuitGameRequested;

        public bool IsVisible => ResolveRoot().activeSelf;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            UnbindButtonListeners();
        }

        /// <summary>
        /// 幂等初始化按钮事件绑定。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            BindButtonListeners();
        }

        /// <summary>
        /// 显示或隐藏标题主界面。
        /// </summary>
        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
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

        private void BindButtonListeners()
        {
            if (startGameButton != null)
            {
                startGameButton.onClick.AddListener(HandleStartGameClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (quitGameButton != null)
            {
                quitGameButton.onClick.AddListener(HandleQuitGameClicked);
            }
        }

        private void UnbindButtonListeners()
        {
            if (startGameButton != null)
            {
                startGameButton.onClick.RemoveListener(HandleStartGameClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (quitGameButton != null)
            {
                quitGameButton.onClick.RemoveListener(HandleQuitGameClicked);
            }
        }

        private void HandleStartGameClicked()
        {
            StartGameRequested?.Invoke();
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
