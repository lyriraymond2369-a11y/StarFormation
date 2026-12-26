using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 表现层音效标识（严格一一对应 Assets/Resources/Audio/ 下 14 个 WAV 资源）。
    /// </summary>
    public enum SfxId
    {
        AttackCast = 0,
        HitNormal = 1,
        HitCrit = 2,
        HitPierce = 3,
        HitBlock = 4,
        ShieldGain = 5,
        ShieldBreak = 6,
        UltimateCast = 7,
        FreqGain = 8,
        UnitDefeat = 9,
        UiClick = 10,
        UiHover = 11,
        AssistTrigger = 12,
        ElementReaction = 13
    }

    /// <summary>
    /// 表现层 SFX 对象池控制器（T26.4）：
    /// 1. 维护默认 8 路并发 AudioSource 对象池（挂载于独立子物体 SfxAudioPool，与同宿主的 BgmController 完全隔离）；
    /// 2. 全部 AudioSource 强制 loop = false、playOnAwake = false，支持连续攻击/连携/群攻并发不互相截断；
    /// 3. 缓存 Resources.Load&lt;AudioClip&gt; 结果，资源缺失时静默跳过且不抛出异常；
    /// 4. 支持可选微幅音高随机（pitchJitter）防听觉疲劳，UI 交互音传 0f；
    /// 5. 提供统一音量/静音同步、受击优先级映射（Crit &gt; Pierce &gt; Block &gt; Normal）与 ClearAll() 静默清理。
    /// </summary>
    public sealed class SfxController : MonoBehaviour
    {
        public const int DefaultPoolSize = 8;
        public const int MinPoolSize = 1;
        public const int MaxPoolSize = 32;
        public const float DefaultPitchJitter = 0.05f;
        public const float DefaultUiHoverVolumeScale = 0.65f;
        public const float UiHoverCooldownSeconds = 0.03f;

        private const string PoolContainerName = "SfxAudioPool";

        [Header("SFX Pool Settings")]
        [SerializeField, Range(MinPoolSize, MaxPoolSize)] private int poolSize = DefaultPoolSize;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField] private bool isMuted;

        private readonly List<AudioSource> _pool = new List<AudioSource>();
        private readonly Dictionary<AudioSource, float> _sourceVolumeScales = new Dictionary<AudioSource, float>();
        private readonly Dictionary<SfxId, AudioClip> _clipCache = new Dictionary<SfxId, AudioClip>();
        private readonly HashSet<SfxId> _attemptedLoads = new HashSet<SfxId>();

        private GameObject _poolContainer;
        private int _nextPoolCursor;
        private float _lastUiHoverUnscaledTime = -10f;

        /// <summary>当前活跃的全局表现层 SFX 控制器实例（供通用按钮音效中继自动复用）。</summary>
        public static SfxController Active { get; private set; }

        /// <summary>当前基础音量（0~1）。</summary>
        public float Volume => volume;

        /// <summary>当前是否处于静音状态。</summary>
        public bool IsMuted => isMuted;

        /// <summary>当前对象池实际并发路数。</summary>
        public int PoolSize
        {
            get
            {
                EnsurePoolInitialized();
                return _pool.Count;
            }
        }

        /// <summary>只读访问池内全部 AudioSource（便于测试校验 loop/playOnAwake/volume/mute）。</summary>
        public IReadOnlyList<AudioSource> PoolSources
        {
            get
            {
                EnsurePoolInitialized();
                return _pool;
            }
        }

        /// <summary>当前正在播放中的池通道数量。</summary>
        public int ActivePlayingCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _pool.Count; i++)
                {
                    if (_pool[i] != null && _pool[i].isPlaying)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        private void Awake()
        {
            volume = Mathf.Clamp01(volume);
            poolSize = Mathf.Clamp(poolSize, MinPoolSize, MaxPoolSize);
            EnsurePoolInitialized();
        }

        private void OnEnable()
        {
            Active = this;
            EnsurePoolInitialized();
        }

        private void OnDisable()
        {
            ClearAll();
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
        }

        private void OnDestroy()
        {
            ClearAll();
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }

            if (_poolContainer != null)
            {
                SafeDestroyObject(_poolContainer);
                _poolContainer = null;
            }

            _pool.Clear();
            _sourceVolumeScales.Clear();
        }

        /// <summary>
        /// 获取指定音效对应的 Resources 相对路径（严格映射 Assets/Resources/Audio/ 下 14 个 WAV）。
        /// </summary>
        public static string GetResourcePath(SfxId id)
        {
            switch (id)
            {
                case SfxId.AttackCast:
                    return "Audio/SFX_Attack_Cast";
                case SfxId.HitNormal:
                    return "Audio/SFX_Hit_Normal";
                case SfxId.HitCrit:
                    return "Audio/SFX_Hit_Crit";
                case SfxId.HitPierce:
                    return "Audio/SFX_Hit_Pierce";
                case SfxId.HitBlock:
                    return "Audio/SFX_Hit_Block";
                case SfxId.ShieldGain:
                    return "Audio/SFX_Shield_Gain";
                case SfxId.ShieldBreak:
                    return "Audio/SFX_Shield_Break";
                case SfxId.UltimateCast:
                    return "Audio/SFX_Ultimate_Cast";
                case SfxId.FreqGain:
                    return "Audio/SFX_Freq_Gain";
                case SfxId.UnitDefeat:
                    return "Audio/SFX_Unit_Defeat";
                case SfxId.UiClick:
                    return "Audio/SFX_UI_Click";
                case SfxId.UiHover:
                    return "Audio/SFX_UI_Hover";
                case SfxId.AssistTrigger:
                    return "Audio/SFX_Assist_Trigger";
                case SfxId.ElementReaction:
                    return "Audio/SFX_Element_Reaction";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 根据命中判定解析应播放的受击音效，优先级：Crit &gt; Pierce &gt; Block &gt; Normal。
        /// </summary>
        public static SfxId ResolveHitSfxId(bool isCrit, bool isPierce, bool isBlocked)
        {
            if (isCrit)
            {
                return SfxId.HitCrit;
            }

            if (isPierce)
            {
                return SfxId.HitPierce;
            }

            if (isBlocked)
            {
                return SfxId.HitBlock;
            }

            return SfxId.HitNormal;
        }

        /// <summary>
        /// 注册或覆写指定 SfxId 的缓存 AudioClip（可用于资源注入或单元测试）。
        /// </summary>
        public void RegisterClipOverride(SfxId id, AudioClip clip)
        {
            _attemptedLoads.Add(id);
            if (clip != null)
            {
                _clipCache[id] = clip;
            }
            else
            {
                _clipCache.Remove(id);
            }
        }

        /// <summary>
        /// 播放指定音效；缺失资源时静默跳过并返回 false，不抛异常。
        /// </summary>
        public bool Play(SfxId id, float volumeScale = 1f, float pitchJitter = DefaultPitchJitter)
        {
            AudioClip clip = LoadClip(id);
            if (clip == null)
            {
                return false;
            }

            return PlayClip(clip, volumeScale, pitchJitter);
        }

        /// <summary>
        /// 按受击判定优先级（Crit &gt; Pierce &gt; Block &gt; Normal）播放对应命中音效。
        /// </summary>
        public bool PlayHitSfx(
            bool isCrit,
            bool isPierce,
            bool isBlocked,
            float volumeScale = 1f,
            float pitchJitter = DefaultPitchJitter)
        {
            SfxId hitSfx = ResolveHitSfxId(isCrit, isPierce, isBlocked);
            return Play(hitSfx, volumeScale, pitchJitter);
        }

        /// <summary>
        /// 直接通过对象池播放指定 AudioClip；clip 为 null 时静默跳过。
        /// </summary>
        public bool PlayClip(AudioClip clip, float volumeScale = 1f, float pitchJitter = DefaultPitchJitter)
        {
            if (clip == null)
            {
                return false;
            }

            EnsurePoolInitialized();
            AudioSource source = AcquirePoolSource();
            if (source == null)
            {
                return false;
            }

            if (source.isPlaying)
            {
                source.Stop();
            }

            float safeScale = Mathf.Clamp(volumeScale, 0f, 2f);
            float safeJitter = Mathf.Clamp(Mathf.Abs(pitchJitter), 0f, 0.5f);

            source.clip = clip;
            source.loop = false;
            source.playOnAwake = false;
            source.pitch = safeJitter > 0f
                ? 1f + UnityEngine.Random.Range(-safeJitter, safeJitter)
                : 1f;
            source.mute = isMuted;
            source.volume = Mathf.Clamp01(volume * safeScale);
            _sourceVolumeScales[source] = safeScale;

            source.Play();
            return true;
        }

        /// <summary>
        /// 便捷播放 UI 点击音效（无音高随机）。
        /// </summary>
        public bool PlayUiClick(float volumeScale = 1f)
        {
            return Play(SfxId.UiClick, volumeScale, pitchJitter: 0f);
        }

        /// <summary>
        /// 便捷播放 UI 悬停音效（无音高随机，带极短防抖避免快速划过连续重触发）。
        /// </summary>
        public bool PlayUiHover(float volumeScale = DefaultUiHoverVolumeScale)
        {
            float now = Time.unscaledTime;
            if (now - _lastUiHoverUnscaledTime < UiHoverCooldownSeconds)
            {
                return false;
            }

            _lastUiHoverUnscaledTime = now;
            return Play(SfxId.UiHover, volumeScale, pitchJitter: 0f);
        }

        /// <summary>
        /// 设置基础音量（0~1）并立即同步全部池内 AudioSource。
        /// </summary>
        public void SetVolume(float targetVolume)
        {
            volume = Mathf.Clamp01(targetVolume);
            ApplyPoolAudioState();
        }

        /// <summary>
        /// 设置静音开关并立即同步全部池内 AudioSource。
        /// </summary>
        public void SetMuted(bool muted)
        {
            isMuted = muted;
            ApplyPoolAudioState();
        }

        /// <summary>
        /// 立即停止全部池内正在播放的音效（用于跳过回放、切页与禁用清理，静默不补播）。
        /// </summary>
        public void StopAll()
        {
            for (int i = 0; i < _pool.Count; i++)
            {
                AudioSource source = _pool[i];
                if (source != null && source.isPlaying)
                {
                    source.Stop();
                }
            }
        }

        /// <summary>
        /// 与 AttackTrajectoryVfx.ClearAll() 对齐的清空入口：停止全部进行中的音效。
        /// </summary>
        public void ClearAll()
        {
            StopAll();
        }

        /// <summary>
        /// 为单个 Button 幂等挂载点击/悬停音效中继，避免逐个硬编码监听。
        /// </summary>
        public static void AttachButtonSfx(Button button, SfxController controller = null)
        {
            if (button == null)
            {
                return;
            }

            UiButtonSfxRelay relay = button.GetComponent<UiButtonSfxRelay>();
            if (relay == null)
            {
                relay = button.gameObject.AddComponent<UiButtonSfxRelay>();
            }

            if (controller != null)
            {
                relay.BindController(controller);
            }
        }

        /// <summary>
        /// 为指定节点层级下全部 Button（含未激活节点）幂等挂载点击/悬停音效中继。
        /// </summary>
        public static void AttachButtonsUnder(Transform root, SfxController controller = null)
        {
            if (root == null)
            {
                return;
            }

            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                AttachButtonSfx(buttons[i], controller);
            }
        }

        private void EnsurePoolInitialized()
        {
            int targetSize = Mathf.Clamp(poolSize, MinPoolSize, MaxPoolSize);
            poolSize = targetSize;

            if (_poolContainer == null)
            {
                Transform existing = transform.Find(PoolContainerName);
                if (existing != null)
                {
                    _poolContainer = existing.gameObject;
                }
                else
                {
                    _poolContainer = new GameObject(PoolContainerName);
                    _poolContainer.transform.SetParent(transform, false);
                }
            }

            // 清理意外失效引用
            for (int i = _pool.Count - 1; i >= 0; i--)
            {
                if (_pool[i] == null)
                {
                    _pool.RemoveAt(i);
                }
            }

            if (_pool.Count == 0)
            {
                AudioSource[] existingSources = _poolContainer.GetComponents<AudioSource>();
                for (int i = 0; i < existingSources.Length; i++)
                {
                    ConfigurePoolSource(existingSources[i]);
                    _pool.Add(existingSources[i]);
                }
            }

            while (_pool.Count < targetSize)
            {
                AudioSource created = _poolContainer.AddComponent<AudioSource>();
                ConfigurePoolSource(created);
                _pool.Add(created);
            }

            ApplyPoolAudioState();
        }

        private void ConfigurePoolSource(AudioSource source)
        {
            if (source == null)
            {
                return;
            }

            source.loop = false;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.mute = isMuted;
            source.volume = Mathf.Clamp01(volume);
            if (!_sourceVolumeScales.ContainsKey(source))
            {
                _sourceVolumeScales[source] = 1f;
            }
        }

        private AudioSource AcquirePoolSource()
        {
            if (_pool.Count == 0)
            {
                return null;
            }

            // 优先从轮询起点查找空闲通道，避免并发连携/群攻相互截断
            int count = _pool.Count;
            for (int offset = 0; offset < count; offset++)
            {
                int index = (_nextPoolCursor + offset) % count;
                AudioSource candidate = _pool[index];
                if (candidate != null && !candidate.isPlaying)
                {
                    _nextPoolCursor = (index + 1) % count;
                    return candidate;
                }
            }

            // 全部占满时按轮询顺序复用最老通道
            int fallbackIndex = _nextPoolCursor % count;
            _nextPoolCursor = (fallbackIndex + 1) % count;
            return _pool[fallbackIndex];
        }

        private AudioClip LoadClip(SfxId id)
        {
            if (_clipCache.TryGetValue(id, out AudioClip cached))
            {
                return cached;
            }

            if (_attemptedLoads.Contains(id))
            {
                return null;
            }

            _attemptedLoads.Add(id);
            string resourcePath = GetResourcePath(id);
            if (string.IsNullOrEmpty(resourcePath))
            {
                return null;
            }

            AudioClip clip = Resources.Load<AudioClip>(resourcePath);
            if (clip != null)
            {
                _clipCache[id] = clip;
            }

            return clip;
        }

        private void ApplyPoolAudioState()
        {
            float clampedVolume = Mathf.Clamp01(volume);
            for (int i = 0; i < _pool.Count; i++)
            {
                AudioSource source = _pool[i];
                if (source == null)
                {
                    continue;
                }

                float scale = _sourceVolumeScales.TryGetValue(source, out float recordedScale)
                    ? recordedScale
                    : 1f;
                source.mute = isMuted;
                source.volume = Mathf.Clamp01(clampedVolume * scale);
            }
        }

        private static void SafeDestroyObject(GameObject target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(target);
            }
            else
            {
                DestroyImmediate(target);
            }
        }
    }

    /// <summary>
    /// 通用按钮点击/悬停音效中继组件：
    /// 仅在 Button 处于可交互态时触发 UI Hover / Click 音效（pitchJitter = 0f），无 SfxController 时完全静默。
    /// </summary>
    public sealed class UiButtonSfxRelay : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        private SfxController _boundController;
        private Selectable _selectable;

        public void BindController(SfxController controller)
        {
            _boundController = controller;
        }

        private void Awake()
        {
            _selectable = GetComponent<Selectable>();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsTargetInteractable())
            {
                return;
            }

            ResolveController()?.PlayUiHover();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (!IsTargetInteractable())
            {
                return;
            }

            ResolveController()?.PlayUiClick();
        }

        private bool IsTargetInteractable()
        {
            if (_selectable == null)
            {
                _selectable = GetComponent<Selectable>();
            }

            return _selectable == null || _selectable.IsInteractable();
        }

        private SfxController ResolveController()
        {
            return _boundController != null ? _boundController : SfxController.Active;
        }
    }
}
