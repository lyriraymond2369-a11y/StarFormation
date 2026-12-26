using System.Collections;
using System.Collections.Generic;
using StarGrid.Core.Map;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 表现层 BGM 与结算 Stinger 曲目标识。
    /// </summary>
    public enum BgmTrackId
    {
        MainMenu = 0,
        Explore = 1,
        Shop = 2,
        BattleNormal = 3,
        BattleElite = 4,
        BattleBoss = 5,
        StingerVictory = 6,
        StingerDefeat = 7
    }

    /// <summary>
    /// 表现层 BGM 控制器（T26.2 升级版）：
    /// 维护双轨循环 AudioSource（_activeSource / _fadeOutSource，loop = true, playOnAwake = false）
    /// 与独立非循环 Stinger AudioSource（_stingerSource，loop = false, playOnAwake = false），
    /// 使用 Time.unscaledDeltaTime 驱动平滑交叉淡入淡出，支持安全回退链、同曲目幂等保护及统一音量/静音联动。
    /// </summary>
    public sealed class BgmController : MonoBehaviour
    {
        public const string DefaultMainMenuResourcePath = "Audio/BGM_MainMenu";
        public const float DefaultFadeInSeconds = 0.8f;
        public const float DefaultFadeOutSeconds = 0.6f;
        public const float DefaultCrossfadeSeconds = 1.0f;
        public const float DefaultStingerBgmFadeOutSeconds = 0.4f;

        [Header("BGM Settings")]
        [SerializeField] private AudioClip defaultBgmClip;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField] private bool isMuted;

        private AudioSource _activeSource;
        private AudioSource _fadeOutSource;
        private AudioSource _stingerSource;
        private Coroutine _fadeRoutine;
        private readonly Dictionary<BgmTrackId, AudioClip> _trackClipCache = new Dictionary<BgmTrackId, AudioClip>();
        private readonly HashSet<BgmTrackId> _attemptedTrackLoads = new HashSet<BgmTrackId>();
        private float _activeFadeFactor;
        private float _fadeOutFadeFactor;
        private bool _isActiveFadingOut;
        private BgmTrackId? _currentTrackId;

        /// <summary>当前目标基础音量（0~1）。</summary>
        public float Volume => volume;

        /// <summary>当前是否处于静音状态。</summary>
        public bool IsMuted => isMuted;

        /// <summary>当前是否正在播放 BGM。</summary>
        public bool IsPlaying => (_activeSource != null && _activeSource.isPlaying)
            || (_fadeOutSource != null && _fadeOutSource.isPlaying);

        /// <summary>当前主轨绑定的音频片段。</summary>
        public AudioClip CurrentClip => _activeSource != null ? _activeSource.clip : null;

        /// <summary>当前正在播放或已解析的曲目 ID（若由自定义外部 AudioClip 启动则可能为 null）。</summary>
        public BgmTrackId? CurrentTrackId => _currentTrackId;

        /// <summary>当前是否正在播放结算 Stinger。</summary>
        public bool IsStingerPlaying => _stingerSource != null && _stingerSource.isPlaying;

        /// <summary>当前 Stinger 轨道绑定的音频片段。</summary>
        public AudioClip CurrentStingerClip => _stingerSource != null ? _stingerSource.clip : null;

        private void Awake()
        {
            volume = Mathf.Clamp01(volume);
            EnsureAudioSources();
        }

        private void OnDisable()
        {
            StopFadeRoutineIfRunning();
            _isActiveFadingOut = false;
        }

        /// <summary>
        /// 获取指定曲目对应的 Resources 相对路径。
        /// </summary>
        public static string GetResourcePath(BgmTrackId trackId)
        {
            switch (trackId)
            {
                case BgmTrackId.MainMenu:
                    return DefaultMainMenuResourcePath;
                case BgmTrackId.Explore:
                    return "Audio/BGM_Explore_Cosmic";
                case BgmTrackId.Shop:
                    return "Audio/BGM_Shop_Station";
                case BgmTrackId.BattleNormal:
                    return "Audio/BGM_Battle_Normal";
                case BgmTrackId.BattleElite:
                    return "Audio/BGM_Battle_Elite";
                case BgmTrackId.BattleBoss:
                    return "Audio/BGM_Battle_Boss";
                case BgmTrackId.StingerVictory:
                    return "Audio/STINGER_Victory";
                case BgmTrackId.StingerDefeat:
                    return "Audio/STINGER_Defeat";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 获取指定曲目在资源缺失时的下一级安全回退曲目。
        /// </summary>
        public static BgmTrackId? GetFallbackTrack(BgmTrackId trackId)
        {
            switch (trackId)
            {
                case BgmTrackId.Shop:
                    return BgmTrackId.Explore;
                case BgmTrackId.BattleElite:
                    return BgmTrackId.BattleNormal;
                case BgmTrackId.BattleBoss:
                    return BgmTrackId.BattleElite;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 根据当前页面类型与节点类型解析应播放的 BGM 曲目。
        /// Result 结算页返回 null，由调用方显式触发 PlayStinger(StingerVictory / StingerDefeat)。
        /// </summary>
        public static BgmTrackId? ResolveTrackForPage(SessionPageType page, MapNodeType? nodeType = null)
        {
            switch (page)
            {
                case SessionPageType.Start:
                    return BgmTrackId.MainMenu;
                case SessionPageType.NextNodeChoice:
                case SessionPageType.Event:
                case SessionPageType.Reward:
                case SessionPageType.Rest:
                    return BgmTrackId.Explore;
                case SessionPageType.Shop:
                    return BgmTrackId.Shop;
                case SessionPageType.Battle:
                    if (nodeType == MapNodeType.Boss)
                    {
                        return BgmTrackId.BattleBoss;
                    }

                    if (nodeType == MapNodeType.Elite)
                    {
                        return BgmTrackId.BattleElite;
                    }

                    return BgmTrackId.BattleNormal;
                case SessionPageType.Result:
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 播放指定 BGM 曲目并按 Time.unscaledDeltaTime 双轨 Crossfade 过渡。
        /// 同曲目正在播放且未在淡出时，重复调用不重头播放、不打断进度；资源缺失时按安全回退链降级，全部缺失则静默跳过。
        /// </summary>
        public void PlayTrack(BgmTrackId trackId, float crossfadeSeconds = DefaultCrossfadeSeconds)
        {
            if (IsStingerTrack(trackId))
            {
                PlayStinger(trackId);
                return;
            }

            if (!TryResolveTrackClip(trackId, out AudioClip resolvedClip, out BgmTrackId resolvedTrackId))
            {
                return;
            }

            PlayClipInternal(resolvedClip, resolvedTrackId, crossfadeSeconds);
        }

        /// <summary>
        /// 播放可空曲目 ID（便于直接传入 ResolveTrackForPage 返回值；为 null 时静默返回）。
        /// </summary>
        public void PlayTrack(BgmTrackId? trackId, float crossfadeSeconds = DefaultCrossfadeSeconds)
        {
            if (!trackId.HasValue)
            {
                return;
            }

            PlayTrack(trackId.Value, crossfadeSeconds);
        }

        /// <summary>
        /// 淡出当前 BGM 并单次播放非循环 Stinger（如结算胜利/战败音效）；资源缺失时静默跳过且不报错。
        /// </summary>
        public void PlayStinger(BgmTrackId trackId, float bgmFadeOutSeconds = DefaultStingerBgmFadeOutSeconds)
        {
            if (!TryResolveTrackClip(trackId, out AudioClip stingerClip, out _))
            {
                return;
            }

            EnsureAudioSources();
            StopBgm(Mathf.Max(0f, bgmFadeOutSeconds));

            _stingerSource.Stop();
            _stingerSource.loop = false;
            _stingerSource.playOnAwake = false;
            _stingerSource.clip = stingerClip;
            ApplyEffectiveVolumes();
            _stingerSource.Play();
        }

        /// <summary>
        /// 向后兼容接口：播放指定 BGM 并按 unscaledDeltaTime 淡入/交叉淡入淡出。
        /// 若 clip 为 null，优先回退到 Inspector 绑定的 defaultBgmClip，其次尝试从 Resources/Audio/BGM_MainMenu 加载；
        /// 找不到时静默跳过且不报错。
        /// </summary>
        public void PlayBgm(AudioClip clip = null, float fadeIn = DefaultFadeInSeconds)
        {
            AudioClip resolvedClip = ResolveExplicitOrDefaultClip(clip, out BgmTrackId? resolvedTrackId);
            if (resolvedClip == null)
            {
                return;
            }

            PlayClipInternal(resolvedClip, resolvedTrackId, fadeIn);
        }

        /// <summary>
        /// 按 unscaledDeltaTime 淡出并停止当前 BGM（不影响独立 Stinger 播放）。
        /// </summary>
        public void StopBgm(float fadeOut = DefaultFadeOutSeconds)
        {
            bool activePlaying = _activeSource != null && _activeSource.isPlaying;
            bool fadeOutPlaying = _fadeOutSource != null && _fadeOutSource.isPlaying;

            if (!activePlaying && !fadeOutPlaying)
            {
                StopFadeRoutineIfRunning();
                _isActiveFadingOut = false;
                _activeFadeFactor = 0f;
                _fadeOutFadeFactor = 0f;
                _currentTrackId = null;
                ApplyEffectiveVolumes();
                return;
            }

            float safeFadeOut = Mathf.Max(0f, fadeOut);
            StopFadeRoutineIfRunning();

            if (safeFadeOut <= 0f || !CanRunCoroutine())
            {
                _isActiveFadingOut = false;
                _activeFadeFactor = 0f;
                _fadeOutFadeFactor = 0f;
                _currentTrackId = null;
                ApplyEffectiveVolumes();
                _activeSource?.Stop();
                _fadeOutSource?.Stop();
                return;
            }

            _isActiveFadingOut = true;
            _fadeRoutine = StartCoroutine(CrossfadeRoutine(
                activeFrom: activePlaying ? _activeFadeFactor : 0f,
                activeTo: 0f,
                fadeOutFrom: fadeOutPlaying ? _fadeOutFadeFactor : 0f,
                duration: safeFadeOut,
                stopActiveAfterFade: true));
        }

        /// <summary>
        /// 设置基础音量（0~1），同时作用于主轨、淡出轨与 Stinger 轨，立即生效且不干扰正在进行的淡入淡出。
        /// </summary>
        public void SetVolume(float targetVolume)
        {
            volume = Mathf.Clamp01(targetVolume);
            ApplyEffectiveVolumes();
        }

        /// <summary>
        /// 设置静音开关，同时作用于主轨、淡出轨与 Stinger 轨，立即生效。
        /// </summary>
        public void SetMuted(bool muted)
        {
            isMuted = muted;
            ApplyEffectiveVolumes();
        }

        private void PlayClipInternal(AudioClip resolvedClip, BgmTrackId? resolvedTrackId, float crossfadeSeconds)
        {
            EnsureAudioSources();
            float safeDuration = Mathf.Max(0f, crossfadeSeconds);

            bool isSameClipPlaying = _activeSource.isPlaying && _activeSource.clip == resolvedClip;
            if (isSameClipPlaying && !_isActiveFadingOut)
            {
                if (resolvedTrackId.HasValue)
                {
                    _currentTrackId = resolvedTrackId;
                }

                if (_fadeRoutine == null && !Mathf.Approximately(_activeFadeFactor, 1f))
                {
                    _activeFadeFactor = 1f;
                }

                ApplyEffectiveVolumes();
                return;
            }

            StopFadeRoutineIfRunning();

            if (_stingerSource != null && _stingerSource.isPlaying)
            {
                _stingerSource.Stop();
            }

            if (isSameClipPlaying)
            {
                _isActiveFadingOut = false;
                if (resolvedTrackId.HasValue)
                {
                    _currentTrackId = resolvedTrackId;
                }

                if (safeDuration <= 0f || !CanRunCoroutine())
                {
                    if (_fadeOutSource.isPlaying)
                    {
                        _fadeOutSource.Stop();
                    }

                    _fadeOutFadeFactor = 0f;
                    _activeFadeFactor = 1f;
                    ApplyEffectiveVolumes();
                    return;
                }

                _fadeRoutine = StartCoroutine(CrossfadeRoutine(
                    activeFrom: _activeFadeFactor,
                    activeTo: 1f,
                    fadeOutFrom: _fadeOutSource.isPlaying ? _fadeOutFadeFactor : 0f,
                    duration: safeDuration,
                    stopActiveAfterFade: false));
                return;
            }

            if (_activeSource.isPlaying)
            {
                if (_fadeOutSource.isPlaying)
                {
                    _fadeOutSource.Stop();
                }

                AudioSource previousActive = _activeSource;
                _activeSource = _fadeOutSource;
                _fadeOutSource = previousActive;
                _fadeOutFadeFactor = _activeFadeFactor;
            }

            _activeSource.clip = resolvedClip;
            _activeSource.loop = true;
            _activeSource.playOnAwake = false;
            _currentTrackId = resolvedTrackId;
            _isActiveFadingOut = false;

            if (safeDuration <= 0f || !CanRunCoroutine())
            {
                if (_fadeOutSource.isPlaying)
                {
                    _fadeOutSource.Stop();
                }

                _fadeOutFadeFactor = 0f;
                _activeFadeFactor = 1f;
                ApplyEffectiveVolumes();
                _activeSource.Play();
                return;
            }

            _activeFadeFactor = 0f;
            ApplyEffectiveVolumes();
            _activeSource.Play();
            _fadeRoutine = StartCoroutine(CrossfadeRoutine(
                activeFrom: 0f,
                activeTo: 1f,
                fadeOutFrom: _fadeOutSource.isPlaying ? _fadeOutFadeFactor : 0f,
                duration: safeDuration,
                stopActiveAfterFade: false));
        }

        private void EnsureAudioSources()
        {
            AudioSource[] existing = GetComponents<AudioSource>();
            int cursor = 0;

            if (_activeSource == null)
            {
                _activeSource = cursor < existing.Length
                    ? existing[cursor++]
                    : gameObject.AddComponent<AudioSource>();
            }
            else
            {
                cursor++;
            }

            if (_fadeOutSource == null)
            {
                while (cursor < existing.Length && ReferenceEquals(existing[cursor], _activeSource))
                {
                    cursor++;
                }

                _fadeOutSource = cursor < existing.Length
                    ? existing[cursor++]
                    : gameObject.AddComponent<AudioSource>();
            }
            else
            {
                cursor++;
            }

            if (_stingerSource == null)
            {
                while (cursor < existing.Length
                    && (ReferenceEquals(existing[cursor], _activeSource) || ReferenceEquals(existing[cursor], _fadeOutSource)))
                {
                    cursor++;
                }

                _stingerSource = cursor < existing.Length
                    ? existing[cursor]
                    : gameObject.AddComponent<AudioSource>();
            }

            _activeSource.loop = true;
            _activeSource.playOnAwake = false;

            _fadeOutSource.loop = true;
            _fadeOutSource.playOnAwake = false;

            _stingerSource.loop = false;
            _stingerSource.playOnAwake = false;

            ApplyEffectiveVolumes();
        }

        private AudioClip ResolveExplicitOrDefaultClip(AudioClip explicitClip, out BgmTrackId? resolvedTrackId)
        {
            if (explicitClip != null)
            {
                resolvedTrackId = null;
                return explicitClip;
            }

            if (defaultBgmClip != null)
            {
                resolvedTrackId = BgmTrackId.MainMenu;
                return defaultBgmClip;
            }

            if (TryResolveTrackClip(BgmTrackId.MainMenu, out AudioClip mainMenuClip, out BgmTrackId trackId))
            {
                resolvedTrackId = trackId;
                return mainMenuClip;
            }

            resolvedTrackId = null;
            return null;
        }

        private bool TryResolveTrackClip(BgmTrackId requestedTrackId, out AudioClip resolvedClip, out BgmTrackId resolvedTrackId)
        {
            BgmTrackId? current = requestedTrackId;
            int guard = 0;

            while (current.HasValue && guard++ < 8)
            {
                BgmTrackId candidate = current.Value;
                AudioClip loaded = LoadTrackClip(candidate);
                if (loaded != null)
                {
                    resolvedClip = loaded;
                    resolvedTrackId = candidate;
                    return true;
                }

                if (candidate == BgmTrackId.MainMenu && defaultBgmClip != null)
                {
                    resolvedClip = defaultBgmClip;
                    resolvedTrackId = BgmTrackId.MainMenu;
                    return true;
                }

                current = GetFallbackTrack(candidate);
            }

            resolvedClip = null;
            resolvedTrackId = requestedTrackId;
            return false;
        }

        private AudioClip LoadTrackClip(BgmTrackId trackId)
        {
            if (_trackClipCache.TryGetValue(trackId, out AudioClip cached))
            {
                return cached;
            }

            if (_attemptedTrackLoads.Contains(trackId))
            {
                return null;
            }

            _attemptedTrackLoads.Add(trackId);
            string resourcePath = GetResourcePath(trackId);
            if (string.IsNullOrEmpty(resourcePath))
            {
                return null;
            }

            AudioClip clip = Resources.Load<AudioClip>(resourcePath);
            if (clip != null)
            {
                _trackClipCache[trackId] = clip;
            }

            return clip;
        }

        private static bool IsStingerTrack(BgmTrackId trackId)
        {
            return trackId == BgmTrackId.StingerVictory || trackId == BgmTrackId.StingerDefeat;
        }

        private bool CanRunCoroutine()
        {
            return Application.isPlaying && isActiveAndEnabled && gameObject.activeInHierarchy;
        }

        private void StopFadeRoutineIfRunning()
        {
            if (_fadeRoutine != null)
            {
                StopCoroutine(_fadeRoutine);
                _fadeRoutine = null;
            }
        }

        private void ApplyEffectiveVolumes()
        {
            float clampedVolume = Mathf.Clamp01(volume);

            if (_activeSource != null)
            {
                _activeSource.mute = isMuted;
                _activeSource.volume = clampedVolume * Mathf.Clamp01(_activeFadeFactor);
            }

            if (_fadeOutSource != null)
            {
                _fadeOutSource.mute = isMuted;
                _fadeOutSource.volume = clampedVolume * Mathf.Clamp01(_fadeOutFadeFactor);
            }

            if (_stingerSource != null)
            {
                _stingerSource.mute = isMuted;
                _stingerSource.volume = clampedVolume;
            }
        }

        private IEnumerator CrossfadeRoutine(
            float activeFrom,
            float activeTo,
            float fadeOutFrom,
            float duration,
            bool stopActiveAfterFade)
        {
            float elapsed = 0f;
            _activeFadeFactor = Mathf.Clamp01(activeFrom);
            _fadeOutFadeFactor = Mathf.Clamp01(fadeOutFrom);
            ApplyEffectiveVolumes();

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
                _activeFadeFactor = Mathf.Lerp(activeFrom, activeTo, t);
                _fadeOutFadeFactor = Mathf.Lerp(fadeOutFrom, 0f, t);
                ApplyEffectiveVolumes();
                yield return null;
            }

            _activeFadeFactor = Mathf.Clamp01(activeTo);
            _fadeOutFadeFactor = 0f;
            ApplyEffectiveVolumes();
            _fadeRoutine = null;
            _isActiveFadingOut = false;

            if (_fadeOutSource != null && _fadeOutSource.isPlaying)
            {
                _fadeOutSource.Stop();
            }

            if (stopActiveAfterFade)
            {
                if (_activeSource != null && _activeSource.isPlaying)
                {
                    _activeSource.Stop();
                }

                _currentTrackId = null;
            }
        }
    }
}
