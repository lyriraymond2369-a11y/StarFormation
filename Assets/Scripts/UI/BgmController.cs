using System.Collections;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 表现层 BGM 控制器：
    /// 自动维护独立 AudioSource（loop = true, playOnAwake = false），
    /// 使用 unscaledDeltaTime 驱动平滑淡入淡出，并预留音量与静音接口供设置弹窗复用。
    /// </summary>
    public sealed class BgmController : MonoBehaviour
    {
        public const string DefaultMainMenuResourcePath = "Audio/BGM_MainMenu";
        public const float DefaultFadeInSeconds = 0.8f;
        public const float DefaultFadeOutSeconds = 0.6f;

        [Header("BGM Settings")]
        [SerializeField] private AudioClip defaultBgmClip;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField] private bool isMuted;

        private AudioSource _audioSource;
        private Coroutine _fadeRoutine;
        private AudioClip _cachedResourceClip;
        private bool _resourceLoadAttempted;
        private float _fadeFactor;
        private bool _isFadingOut;

        /// <summary>当前目标基础音量（0~1）。</summary>
        public float Volume => volume;

        /// <summary>当前是否处于静音状态。</summary>
        public bool IsMuted => isMuted;

        /// <summary>当前是否正在播放 BGM。</summary>
        public bool IsPlaying => _audioSource != null && _audioSource.isPlaying;

        /// <summary>当前绑定的音频片段。</summary>
        public AudioClip CurrentClip => _audioSource != null ? _audioSource.clip : null;

        private void Awake()
        {
            volume = Mathf.Clamp01(volume);
            EnsureAudioSource();
        }

        private void OnDisable()
        {
            StopFadeRoutineIfRunning();
        }

        /// <summary>
        /// 播放指定 BGM 并按 unscaledDeltaTime 淡入。
        /// 若 clip 为 null，优先回退到 Inspector 绑定的 defaultBgmClip，其次尝试从 Resources/Audio/BGM_MainMenu 加载；
        /// 找不到时静默跳过且不报错。
        /// </summary>
        public void PlayBgm(AudioClip clip = null, float fadeIn = DefaultFadeInSeconds)
        {
            AudioClip resolvedClip = ResolveClip(clip);
            if (resolvedClip == null)
            {
                return;
            }

            AudioSource source = EnsureAudioSource();
            float safeFadeIn = Mathf.Max(0f, fadeIn);

            bool isSameClipPlaying = source.isPlaying && source.clip == resolvedClip;
            if (isSameClipPlaying && !_isFadingOut && Mathf.Approximately(_fadeFactor, 1f))
            {
                ApplyEffectiveVolume();
                return;
            }

            StopFadeRoutineIfRunning();
            _isFadingOut = false;

            if (!isSameClipPlaying)
            {
                source.clip = resolvedClip;
                source.loop = true;
                _fadeFactor = safeFadeIn > 0f && CanRunCoroutine() ? 0f : 1f;
                ApplyEffectiveVolume();
                source.Play();
            }

            if (safeFadeIn <= 0f || !CanRunCoroutine())
            {
                _fadeFactor = 1f;
                ApplyEffectiveVolume();
                return;
            }

            _fadeRoutine = StartCoroutine(FadeRoutine(_fadeFactor, 1f, safeFadeIn, stopAfterFade: false));
        }

        /// <summary>
        /// 按 unscaledDeltaTime 淡出并停止当前 BGM。
        /// </summary>
        public void StopBgm(float fadeOut = DefaultFadeOutSeconds)
        {
            if (_audioSource == null || !_audioSource.isPlaying)
            {
                StopFadeRoutineIfRunning();
                _isFadingOut = false;
                _fadeFactor = 0f;
                ApplyEffectiveVolume();
                return;
            }

            float safeFadeOut = Mathf.Max(0f, fadeOut);
            StopFadeRoutineIfRunning();

            if (safeFadeOut <= 0f || !CanRunCoroutine())
            {
                _isFadingOut = false;
                _fadeFactor = 0f;
                ApplyEffectiveVolume();
                _audioSource.Stop();
                return;
            }

            _isFadingOut = true;
            _fadeRoutine = StartCoroutine(FadeRoutine(_fadeFactor, 0f, safeFadeOut, stopAfterFade: true));
        }

        /// <summary>
        /// 设置 BGM 基础音量（0~1），立即生效且不干扰正在进行的淡入淡出。
        /// </summary>
        public void SetVolume(float targetVolume)
        {
            volume = Mathf.Clamp01(targetVolume);
            ApplyEffectiveVolume();
        }

        /// <summary>
        /// 设置 BGM 静音开关，立即生效。
        /// </summary>
        public void SetMuted(bool muted)
        {
            isMuted = muted;
            if (_audioSource != null)
            {
                _audioSource.mute = isMuted;
            }
        }

        private AudioSource EnsureAudioSource()
        {
            if (_audioSource == null)
            {
                _audioSource = GetComponent<AudioSource>();
                if (_audioSource == null)
                {
                    _audioSource = gameObject.AddComponent<AudioSource>();
                }
            }

            _audioSource.loop = true;
            _audioSource.playOnAwake = false;
            _audioSource.mute = isMuted;
            return _audioSource;
        }

        private AudioClip ResolveClip(AudioClip explicitClip)
        {
            if (explicitClip != null)
            {
                return explicitClip;
            }

            if (defaultBgmClip != null)
            {
                return defaultBgmClip;
            }

            if (!_resourceLoadAttempted)
            {
                _resourceLoadAttempted = true;
                _cachedResourceClip = Resources.Load<AudioClip>(DefaultMainMenuResourcePath);
            }

            return _cachedResourceClip;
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

        private void ApplyEffectiveVolume()
        {
            if (_audioSource == null)
            {
                return;
            }

            _audioSource.mute = isMuted;
            _audioSource.volume = Mathf.Clamp01(volume) * Mathf.Clamp01(_fadeFactor);
        }

        private IEnumerator FadeRoutine(float fromFactor, float toFactor, float duration, bool stopAfterFade)
        {
            float elapsed = 0f;
            _fadeFactor = Mathf.Clamp01(fromFactor);
            ApplyEffectiveVolume();

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
                _fadeFactor = Mathf.Lerp(fromFactor, toFactor, t);
                ApplyEffectiveVolume();
                yield return null;
            }

            _fadeFactor = Mathf.Clamp01(toFactor);
            ApplyEffectiveVolume();
            _fadeRoutine = null;
            _isFadingOut = false;

            if (stopAfterFade && _audioSource != null)
            {
                _audioSource.Stop();
            }
        }
    }
}
