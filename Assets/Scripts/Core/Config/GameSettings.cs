using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace StarGrid.Core.Config
{
    /// <summary>
    /// 玩家设置只读契约（纯 C#，供后续 settingpage 与存档层面向接口交互）。
    /// </summary>
    public interface IGameSettings
    {
        /// <summary>主音量（[0, 1]）。</summary>
        float MasterVolume { get; }

        /// <summary>背景音乐音量（[0, 1]）。</summary>
        float BgmVolume { get; }

        /// <summary>音效音量（[0, 1]）。</summary>
        float SfxVolume { get; }

        /// <summary>窗口/全屏分辨率宽（16:10 预设：1920 或 1440）。</summary>
        int ResolutionWidth { get; }

        /// <summary>窗口/全屏分辨率高（16:10 预设：1200 或 900）。</summary>
        int ResolutionHeight { get; }

        /// <summary>是否开启全屏模式。</summary>
        bool IsFullscreen { get; }

        /// <summary>战斗倍速挡位（1 / 2 / 4）。</summary>
        int BattleSpeedMultiplier { get; }
    }

    /// <summary>
    /// 支持的 PC 16:10 分辨率预设项。
    /// </summary>
    public readonly struct ResolutionOption : IEquatable<ResolutionOption>
    {
        public int Width { get; }
        public int Height { get; }

        public ResolutionOption(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public bool Equals(ResolutionOption other)
        {
            return Width == other.Width && Height == other.Height;
        }

        public override bool Equals(object obj)
        {
            return obj is ResolutionOption other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (Width * 397) ^ Height;
            }
        }

        public static bool operator ==(ResolutionOption left, ResolutionOption right) => left.Equals(right);
        public static bool operator !=(ResolutionOption left, ResolutionOption right) => !left.Equals(right);

        public override string ToString() => $"{Width}x{Height}";
    }

    /// <summary>
    /// 设置校验结果，供 UI 层在保存或导入前检查原始输入是否合法。
    /// </summary>
    public sealed class GameSettingsValidationResult
    {
        private readonly IReadOnlyList<string> _errors;

        public bool IsValid => _errors.Count == 0;
        public IReadOnlyList<string> Errors => _errors;

        public GameSettingsValidationResult(IReadOnlyList<string> errors)
        {
            if (errors == null || errors.Count == 0)
            {
                _errors = Array.Empty<string>();
            }
            else
            {
                _errors = new ReadOnlyCollection<string>(new List<string>(errors));
            }
        }
    }

    /// <summary>
    /// GameSettings 校验与安全钳制器：
    /// 统一约束音量 [0, 1]、16:10 分辨率白名单（1920×1200 / 1440×900）与战斗倍速挡位（1x / 2x / 4x）。
    /// </summary>
    public static class GameSettingsValidator
    {
        public const float MinVolume = 0f;
        public const float MaxVolume = 1f;
        public const float DefaultMasterVolume = 1f;
        public const float DefaultBgmVolume = 0.8f;
        public const float DefaultSfxVolume = 1f;

        public const int DefaultResolutionWidth = 1920;
        public const int DefaultResolutionHeight = 1200;
        public const int CompactResolutionWidth = 1440;
        public const int CompactResolutionHeight = 900;

        public const bool DefaultIsFullscreen = false;
        public const int DefaultBattleSpeedMultiplier = 1;

        private static readonly ResolutionOption[] SupportedResolutionArray =
        {
            new ResolutionOption(DefaultResolutionWidth, DefaultResolutionHeight),
            new ResolutionOption(CompactResolutionWidth, CompactResolutionHeight)
        };

        private static readonly int[] SupportedBattleSpeedArray = { 1, 2, 4 };

        public static IReadOnlyList<ResolutionOption> SupportedResolutions { get; } =
            new ReadOnlyCollection<ResolutionOption>(SupportedResolutionArray);

        public static IReadOnlyList<int> SupportedBattleSpeeds { get; } =
            new ReadOnlyCollection<int>(SupportedBattleSpeedArray);

        /// <summary>
        /// 将音量值安全钳制到 [0, 1]；NaN 回退为 fallback，负无穷钳制到 0，正无穷钳制到 1。
        /// </summary>
        public static float ClampVolume(float value, float fallback)
        {
            if (float.IsNaN(value))
            {
                return ClampFiniteVolume(fallback);
            }

            if (float.IsNegativeInfinity(value) || value < MinVolume)
            {
                return MinVolume;
            }

            if (float.IsPositiveInfinity(value) || value > MaxVolume)
            {
                return MaxVolume;
            }

            return value;
        }

        /// <summary>
        /// 判断分辨率是否属于受支持的 16:10 预设列表。
        /// </summary>
        public static bool IsSupportedResolution(int width, int height)
        {
            for (int i = 0; i < SupportedResolutionArray.Length; i++)
            {
                if (SupportedResolutionArray[i].Width == width && SupportedResolutionArray[i].Height == height)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 校验并规范化分辨率：合法 16:10 预设原样保留，其余非法或非 16:10 输入安全回退至默认 1920×1200。
        /// </summary>
        public static ResolutionOption NormalizeResolution(int width, int height)
        {
            if (IsSupportedResolution(width, height))
            {
                return new ResolutionOption(width, height);
            }

            return new ResolutionOption(DefaultResolutionWidth, DefaultResolutionHeight);
        }

        /// <summary>
        /// 判断倍速值是否属于受支持挡位（1 / 2 / 4）。
        /// </summary>
        public static bool IsSupportedBattleSpeed(int speedMultiplier)
        {
            for (int i = 0; i < SupportedBattleSpeedArray.Length; i++)
            {
                if (SupportedBattleSpeedArray[i] == speedMultiplier)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 将任意整数倍速安全钳制到受支持挡位 {1, 2, 4}：
        /// &lt;= 1 -> 1；2 或 3 -> 2；&gt;= 4 -> 4。
        /// </summary>
        public static int ClampBattleSpeed(int speedMultiplier)
        {
            if (speedMultiplier <= 1)
            {
                return 1;
            }

            if (speedMultiplier >= 4)
            {
                return 4;
            }

            return 2;
        }

        /// <summary>
        /// 校验原始设置参数，返回所有违规项描述（不修改输入）。
        /// </summary>
        public static GameSettingsValidationResult ValidateRaw(
            float masterVolume,
            float bgmVolume,
            float sfxVolume,
            int resolutionWidth,
            int resolutionHeight,
            int battleSpeedMultiplier)
        {
            var errors = new List<string>();

            if (!IsValidVolume(masterVolume))
            {
                errors.Add($"MasterVolume {masterVolume} is out of range [0, 1].");
            }

            if (!IsValidVolume(bgmVolume))
            {
                errors.Add($"BgmVolume {bgmVolume} is out of range [0, 1].");
            }

            if (!IsValidVolume(sfxVolume))
            {
                errors.Add($"SfxVolume {sfxVolume} is out of range [0, 1].");
            }

            if (!IsSupportedResolution(resolutionWidth, resolutionHeight))
            {
                errors.Add($"Resolution {resolutionWidth}x{resolutionHeight} is not a supported 16:10 preset (1920x1200 or 1440x900).");
            }

            if (!IsSupportedBattleSpeed(battleSpeedMultiplier))
            {
                errors.Add($"BattleSpeedMultiplier {battleSpeedMultiplier} is not supported (allowed: 1, 2, 4).");
            }

            return new GameSettingsValidationResult(errors);
        }

        /// <summary>
        /// 校验已实现的 IGameSettings 实例是否完全满足契约约束。
        /// </summary>
        public static GameSettingsValidationResult Validate(IGameSettings settings)
        {
            if (settings == null)
            {
                return new GameSettingsValidationResult(new[] { "Settings instance cannot be null." });
            }

            return ValidateRaw(
                settings.MasterVolume,
                settings.BgmVolume,
                settings.SfxVolume,
                settings.ResolutionWidth,
                settings.ResolutionHeight,
                settings.BattleSpeedMultiplier);
        }

        /// <summary>
        /// 将任意 IGameSettings 规范化为合法的 GameSettings 实例（null 回退默认设置）。
        /// </summary>
        public static GameSettings Sanitize(IGameSettings settings)
        {
            if (settings == null)
            {
                return GameSettings.Default;
            }

            return new GameSettings(
                settings.MasterVolume,
                settings.BgmVolume,
                settings.SfxVolume,
                settings.ResolutionWidth,
                settings.ResolutionHeight,
                settings.IsFullscreen,
                settings.BattleSpeedMultiplier);
        }

        private static bool IsValidVolume(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value >= MinVolume && value <= MaxVolume;
        }

        private static float ClampFiniteVolume(float fallback)
        {
            if (float.IsNaN(fallback) || float.IsNegativeInfinity(fallback) || fallback < MinVolume)
            {
                return MinVolume;
            }

            if (float.IsPositiveInfinity(fallback) || fallback > MaxVolume)
            {
                return MaxVolume;
            }

            return fallback;
        }
    }

    /// <summary>
    /// 纯 C# 玩家设置不可变 DTO：
    /// 构造与反序列化均经过 GameSettingsValidator 安全钳制，零 UnityEngine 依赖，支持 JSON 往返序列化。
    /// </summary>
    public sealed class GameSettings : IGameSettings, IEquatable<GameSettings>
    {
        private const string KeyMasterVolume = "masterVolume";
        private const string KeyBgmVolume = "bgmVolume";
        private const string KeySfxVolume = "sfxVolume";
        private const string KeyResolutionWidth = "resolutionWidth";
        private const string KeyResolutionHeight = "resolutionHeight";
        private const string KeyIsFullscreen = "isFullscreen";
        private const string KeyBattleSpeedMultiplier = "battleSpeedMultiplier";

        private readonly float _masterVolume;
        private readonly float _bgmVolume;
        private readonly float _sfxVolume;
        private readonly int _resolutionWidth;
        private readonly int _resolutionHeight;
        private readonly bool _isFullscreen;
        private readonly int _battleSpeedMultiplier;

        /// <summary>安全默认设置（Master=1.0, BGM=0.8, SFX=1.0, 1920×1200, 窗口化, 1x 倍速）。</summary>
        public static GameSettings Default { get; } = new GameSettings();

        public float MasterVolume => _masterVolume;
        public float BgmVolume => _bgmVolume;
        public float SfxVolume => _sfxVolume;
        public int ResolutionWidth => _resolutionWidth;
        public int ResolutionHeight => _resolutionHeight;
        public bool IsFullscreen => _isFullscreen;
        public int BattleSpeedMultiplier => _battleSpeedMultiplier;

        /// <summary>
        /// 构造设置 DTO；所有入参自动经由 GameSettingsValidator 钳制与规范化，保证实例永远合法。
        /// </summary>
        public GameSettings(
            float masterVolume = GameSettingsValidator.DefaultMasterVolume,
            float bgmVolume = GameSettingsValidator.DefaultBgmVolume,
            float sfxVolume = GameSettingsValidator.DefaultSfxVolume,
            int resolutionWidth = GameSettingsValidator.DefaultResolutionWidth,
            int resolutionHeight = GameSettingsValidator.DefaultResolutionHeight,
            bool isFullscreen = GameSettingsValidator.DefaultIsFullscreen,
            int battleSpeedMultiplier = GameSettingsValidator.DefaultBattleSpeedMultiplier)
        {
            _masterVolume = GameSettingsValidator.ClampVolume(masterVolume, GameSettingsValidator.DefaultMasterVolume);
            _bgmVolume = GameSettingsValidator.ClampVolume(bgmVolume, GameSettingsValidator.DefaultBgmVolume);
            _sfxVolume = GameSettingsValidator.ClampVolume(sfxVolume, GameSettingsValidator.DefaultSfxVolume);

            ResolutionOption resolution = GameSettingsValidator.NormalizeResolution(resolutionWidth, resolutionHeight);
            _resolutionWidth = resolution.Width;
            _resolutionHeight = resolution.Height;

            _isFullscreen = isFullscreen;
            _battleSpeedMultiplier = GameSettingsValidator.ClampBattleSpeed(battleSpeedMultiplier);
        }

        public GameSettings WithMasterVolume(float masterVolume) =>
            new GameSettings(masterVolume, _bgmVolume, _sfxVolume, _resolutionWidth, _resolutionHeight, _isFullscreen, _battleSpeedMultiplier);

        public GameSettings WithBgmVolume(float bgmVolume) =>
            new GameSettings(_masterVolume, bgmVolume, _sfxVolume, _resolutionWidth, _resolutionHeight, _isFullscreen, _battleSpeedMultiplier);

        public GameSettings WithSfxVolume(float sfxVolume) =>
            new GameSettings(_masterVolume, _bgmVolume, sfxVolume, _resolutionWidth, _resolutionHeight, _isFullscreen, _battleSpeedMultiplier);

        public GameSettings WithResolution(int width, int height) =>
            new GameSettings(_masterVolume, _bgmVolume, _sfxVolume, width, height, _isFullscreen, _battleSpeedMultiplier);

        public GameSettings WithFullscreen(bool isFullscreen) =>
            new GameSettings(_masterVolume, _bgmVolume, _sfxVolume, _resolutionWidth, _resolutionHeight, isFullscreen, _battleSpeedMultiplier);

        public GameSettings WithBattleSpeed(int battleSpeedMultiplier) =>
            new GameSettings(_masterVolume, _bgmVolume, _sfxVolume, _resolutionWidth, _resolutionHeight, _isFullscreen, battleSpeedMultiplier);

        /// <summary>
        /// 序列化为与区域无关（InvariantCulture）的确定性 JSON 字符串。
        /// </summary>
        public string ToJson()
        {
            var sb = new StringBuilder(192);
            sb.Append('{');
            sb.Append('"').Append(KeyMasterVolume).Append("\":").Append(_masterVolume.ToString("R", CultureInfo.InvariantCulture)).Append(',');
            sb.Append('"').Append(KeyBgmVolume).Append("\":").Append(_bgmVolume.ToString("R", CultureInfo.InvariantCulture)).Append(',');
            sb.Append('"').Append(KeySfxVolume).Append("\":").Append(_sfxVolume.ToString("R", CultureInfo.InvariantCulture)).Append(',');
            sb.Append('"').Append(KeyResolutionWidth).Append("\":").Append(_resolutionWidth.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append('"').Append(KeyResolutionHeight).Append("\":").Append(_resolutionHeight.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append('"').Append(KeyIsFullscreen).Append("\":").Append(_isFullscreen ? "true" : "false").Append(',');
            sb.Append('"').Append(KeyBattleSpeedMultiplier).Append("\":").Append(_battleSpeedMultiplier.ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// 尝试从 JSON 对象字符串反序列化设置并自动执行越界钳制；
        /// 若输入为空或语法损坏则返回 false 并将 settings 置为 Default。
        /// </summary>
        public static bool TryFromJson(string json, out GameSettings settings)
        {
            settings = Default;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (!TryParseFlatJsonObject(json, out Dictionary<string, string> fields))
            {
                return false;
            }

            float masterVolume = GameSettingsValidator.DefaultMasterVolume;
            float bgmVolume = GameSettingsValidator.DefaultBgmVolume;
            float sfxVolume = GameSettingsValidator.DefaultSfxVolume;
            int resolutionWidth = GameSettingsValidator.DefaultResolutionWidth;
            int resolutionHeight = GameSettingsValidator.DefaultResolutionHeight;
            bool isFullscreen = GameSettingsValidator.DefaultIsFullscreen;
            int battleSpeedMultiplier = GameSettingsValidator.DefaultBattleSpeedMultiplier;

            if (fields.TryGetValue(KeyMasterVolume, out string masterRaw))
            {
                if (!TryParseFloatToken(masterRaw, out masterVolume))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeyBgmVolume, out string bgmRaw))
            {
                if (!TryParseFloatToken(bgmRaw, out bgmVolume))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeySfxVolume, out string sfxRaw))
            {
                if (!TryParseFloatToken(sfxRaw, out sfxVolume))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeyResolutionWidth, out string widthRaw))
            {
                if (!TryParseIntToken(widthRaw, out resolutionWidth))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeyResolutionHeight, out string heightRaw))
            {
                if (!TryParseIntToken(heightRaw, out resolutionHeight))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeyIsFullscreen, out string fullscreenRaw))
            {
                if (!TryParseBoolToken(fullscreenRaw, out isFullscreen))
                {
                    return false;
                }
            }

            if (fields.TryGetValue(KeyBattleSpeedMultiplier, out string speedRaw))
            {
                if (!TryParseIntToken(speedRaw, out battleSpeedMultiplier))
                {
                    return false;
                }
            }

            settings = new GameSettings(
                masterVolume,
                bgmVolume,
                sfxVolume,
                resolutionWidth,
                resolutionHeight,
                isFullscreen,
                battleSpeedMultiplier);
            return true;
        }

        /// <summary>
        /// 从 JSON 反序列化设置；解析失败时安全回退至 Default，绝不抛出异常。
        /// </summary>
        public static GameSettings FromJsonOrDefault(string json)
        {
            return TryFromJson(json, out GameSettings settings) ? settings : Default;
        }

        public bool Equals(GameSettings other)
        {
            if (ReferenceEquals(other, null))
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return _masterVolume.Equals(other._masterVolume)
                && _bgmVolume.Equals(other._bgmVolume)
                && _sfxVolume.Equals(other._sfxVolume)
                && _resolutionWidth == other._resolutionWidth
                && _resolutionHeight == other._resolutionHeight
                && _isFullscreen == other._isFullscreen
                && _battleSpeedMultiplier == other._battleSpeedMultiplier;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as GameSettings);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hashCode = _masterVolume.GetHashCode();
                hashCode = (hashCode * 397) ^ _bgmVolume.GetHashCode();
                hashCode = (hashCode * 397) ^ _sfxVolume.GetHashCode();
                hashCode = (hashCode * 397) ^ _resolutionWidth;
                hashCode = (hashCode * 397) ^ _resolutionHeight;
                hashCode = (hashCode * 397) ^ _isFullscreen.GetHashCode();
                hashCode = (hashCode * 397) ^ _battleSpeedMultiplier;
                return hashCode;
            }
        }

        private static bool TryParseFlatJsonObject(string json, out Dictionary<string, string> fields)
        {
            fields = new Dictionary<string, string>(StringComparer.Ordinal);
            int index = 0;
            int length = json.Length;

            SkipWhitespace(json, ref index);
            if (index >= length || json[index] != '{')
            {
                return false;
            }

            index++;
            SkipWhitespace(json, ref index);
            if (index < length && json[index] == '}')
            {
                index++;
                SkipWhitespace(json, ref index);
                return index == length;
            }

            while (index < length)
            {
                SkipWhitespace(json, ref index);
                if (!TryReadJsonString(json, ref index, out string key))
                {
                    return false;
                }

                SkipWhitespace(json, ref index);
                if (index >= length || json[index] != ':')
                {
                    return false;
                }

                index++;
                SkipWhitespace(json, ref index);
                if (!TryReadJsonValueToken(json, ref index, out string rawValue))
                {
                    return false;
                }

                fields[key] = rawValue;

                SkipWhitespace(json, ref index);
                if (index >= length)
                {
                    return false;
                }

                if (json[index] == ',')
                {
                    index++;
                    continue;
                }

                if (json[index] == '}')
                {
                    index++;
                    SkipWhitespace(json, ref index);
                    return index == length;
                }

                return false;
            }

            return false;
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
        }

        private static bool TryReadJsonString(string text, ref int index, out string value)
        {
            value = null;
            if (index >= text.Length || text[index] != '"')
            {
                return false;
            }

            index++;
            var sb = new StringBuilder();
            while (index < text.Length)
            {
                char c = text[index++];
                if (c == '"')
                {
                    value = sb.ToString();
                    return true;
                }

                if (c == '\\')
                {
                    if (index >= text.Length)
                    {
                        return false;
                    }

                    char escaped = text[index++];
                    switch (escaped)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        default: return false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            return false;
        }

        private static bool TryReadJsonValueToken(string text, ref int index, out string rawValue)
        {
            rawValue = null;
            if (index >= text.Length)
            {
                return false;
            }

            if (text[index] == '"')
            {
                if (!TryReadJsonString(text, ref index, out string str))
                {
                    return false;
                }

                rawValue = "\"" + str + "\"";
                return true;
            }

            if (text[index] == '{' || text[index] == '[')
            {
                // 跳过未知嵌套值，保证前向兼容；仅检查括号配对
                return TrySkipNestedJson(text, ref index, out rawValue);
            }

            int start = index;
            while (index < text.Length && text[index] != ',' && text[index] != '}' && !char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index == start)
            {
                return false;
            }

            rawValue = text.Substring(start, index - start);
            return true;
        }

        private static bool TrySkipNestedJson(string text, ref int index, out string rawValue)
        {
            rawValue = null;
            int start = index;
            int depth = 0;
            bool inString = false;

            while (index < text.Length)
            {
                char c = text[index++];
                if (inString)
                {
                    if (c == '\\')
                    {
                        if (index >= text.Length)
                        {
                            return false;
                        }

                        index++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{' || c == '[')
                {
                    depth++;
                }
                else if (c == '}' || c == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        rawValue = text.Substring(start, index - start);
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryParseFloatToken(string token, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(token) || token[0] == '"')
            {
                return false;
            }

            return float.TryParse(
                token,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value);
        }

        private static bool TryParseIntToken(string token, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(token) || token[0] == '"')
            {
                return false;
            }

            return int.TryParse(
                token,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out value);
        }

        private static bool TryParseBoolToken(string token, out bool value)
        {
            if (string.Equals(token, "true", StringComparison.Ordinal))
            {
                value = true;
                return true;
            }

            if (string.Equals(token, "false", StringComparison.Ordinal))
            {
                value = false;
                return true;
            }

            value = false;
            return false;
        }
    }
}
