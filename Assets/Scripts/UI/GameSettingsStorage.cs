using System;
using System.IO;
using System.Text;
using StarGrid.Core.Config;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 玩家设置本地 JSON 持久化与运行时应用封装（位于表现层 StarGrid.UI）：
    /// 基于 Application.persistentDataPath 读写 GameSettings JSON，
    /// 文件缺失、损坏或发生 I/O 异常时安全回退至 GameSettings.Default，绝不阻断启动流程。
    /// </summary>
    public sealed class GameSettingsStorage
    {
        public const string DefaultFileName = "game_settings.json";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly string _filePath;

        /// <summary>当前实例读写使用的目标文件路径。</summary>
        public string FilePath => _filePath;

        /// <summary>默认的持久化文件路径（位于 Application.persistentDataPath 下）。</summary>
        public static string DefaultFilePath => Path.Combine(Application.persistentDataPath, DefaultFileName);

        public GameSettingsStorage()
            : this(DefaultFilePath)
        {
        }

        public GameSettingsStorage(string filePath)
        {
            _filePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
        }

        /// <summary>
        /// 从本地 JSON 读取设置；文件不存在、内容损坏或 I/O 失败时返回 GameSettings.Default，不抛出异常。
        /// </summary>
        public GameSettings Load()
        {
            TryLoad(out GameSettings settings);
            return settings;
        }

        /// <summary>
        /// 尝试从本地 JSON 读取并校验设置；失败时将 settings 置为 GameSettings.Default 并返回 false。
        /// </summary>
        public bool TryLoad(out GameSettings settings)
        {
            settings = GameSettings.Default;

            if (string.IsNullOrWhiteSpace(_filePath))
            {
                return false;
            }

            try
            {
                if (!File.Exists(_filePath))
                {
                    return false;
                }

                string json = File.ReadAllText(_filePath, Utf8NoBom);
                if (GameSettings.TryFromJson(json, out GameSettings parsed))
                {
                    settings = parsed;
                    return true;
                }

                Debug.LogWarning($"[GameSettingsStorage] Settings JSON is invalid or corrupted at '{_filePath}'. Falling back to default settings.");
                settings = GameSettings.Default;
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameSettingsStorage] Failed to load settings from '{_filePath}': {ex.Message}. Falling back to default settings.");
                settings = GameSettings.Default;
                return false;
            }
        }

        /// <summary>
        /// 将设置规范化后写入本地 JSON；任何异常均被捕获并返回 false，不阻断主流程。
        /// </summary>
        public bool Save(IGameSettings settings)
        {
            if (string.IsNullOrWhiteSpace(_filePath))
            {
                return false;
            }

            try
            {
                GameSettings sanitized = GameSettingsValidator.Sanitize(settings);
                string directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = sanitized.ToJson();
                File.WriteAllText(_filePath, json, Utf8NoBom);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameSettingsStorage] Failed to save settings to '{_filePath}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 重置为默认设置，并按需写回本地文件。
        /// </summary>
        public GameSettings ResetToDefault(bool persist = true)
        {
            GameSettings defaults = GameSettings.Default;
            if (persist)
            {
                Save(defaults);
            }

            return defaults;
        }

        /// <summary>
        /// 将已规范化的设置实时应用到 Unity 运行时（主音量与 PC 16:10 分辨率/全屏模式）。
        /// </summary>
        public static void ApplyToUnity(IGameSettings settings)
        {
            ApplyToUnity(settings, null, null);
        }

        /// <summary>
        /// 将已规范化的设置实时应用到 Unity 运行时，并同步 BGM / SFX 控制器音量。
        /// </summary>
        public static void ApplyToUnity(IGameSettings settings, BgmController bgmController, SfxController sfxController)
        {
            GameSettings sanitized = GameSettingsValidator.Sanitize(settings);
            ApplyAudioToControllers(sanitized, bgmController, sfxController);

            FullScreenMode fullScreenMode = sanitized.IsFullscreen
                ? FullScreenMode.FullScreenWindow
                : FullScreenMode.Windowed;

            Screen.SetResolution(sanitized.ResolutionWidth, sanitized.ResolutionHeight, fullScreenMode);
        }

        /// <summary>
        /// 仅将音频设置（Master / BGM / SFX 音量）同步到 Unity AudioListener 与音控组件，
        /// 适用于设置草稿滑条实时试听与控制器初始化。
        /// </summary>
        public static void ApplyAudioToControllers(
            IGameSettings settings,
            BgmController bgmController,
            SfxController sfxController)
        {
            GameSettings sanitized = GameSettingsValidator.Sanitize(settings);
            AudioListener.volume = sanitized.MasterVolume;
            bgmController?.SetVolume(sanitized.BgmVolume);
            sfxController?.SetVolume(sanitized.SfxVolume);
        }
    }
}
