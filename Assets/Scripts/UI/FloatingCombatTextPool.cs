using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 轻量级战斗飘字对象池与上浮淡出调度器：
    /// 复用 TMP_Text 节点避免频繁 Instantiate/Destroy，内置同槽位同帧防重叠错位，
    /// 支持回放倍速、Reset / Skip / 切关一键回收隐藏，且无需任何协程。
    /// </summary>
    public sealed class FloatingCombatTextPool
    {
        private const float DefaultFontSize = 26f;
        private const float PopPhaseRatio = 0.18f;
        private const float FadeStartRatio = 0.55f;
        private const float StaggerWindowSeconds = 0.24f;
        private const float VerticalStaggerStep = 26f;
        private static readonly float[] HorizontalStaggerPattern = { 0f, 22f, -22f, 34f, -34f };

        private sealed class ActiveItem
        {
            public GameObject RootObject;
            public RectTransform Rect;
            public TMP_Text Label;
            public Vector2 StartPosition;
            public Color BaseColor;
            public float BaseScale;
            public float RiseDistance;
            public float Duration;
            public float Elapsed;
        }

        private struct AnchorStaggerState
        {
            public float LastSpawnClock;
            public int LastSpawnFrame;
            public int StackCount;
        }

        private readonly List<ActiveItem> _activeItems = new List<ActiveItem>(16);
        private readonly Stack<ActiveItem> _inactivePool = new Stack<ActiveItem>(16);
        private readonly Dictionary<int, AnchorStaggerState> _anchorStaggerByKey = new Dictionary<int, AnchorStaggerState>(18);

        private RectTransform _container;
        private TMP_Text _fontTemplate;
        private int _maxPoolCapacity;
        private float _poolClock;
        private uint _jitterState = 0x9E3779B9u;

        public int ActiveCount => _activeItems.Count;
        public int PooledInactiveCount => _inactivePool.Count;
        public int TotalAllocatedCount => _activeItems.Count + _inactivePool.Count;

        /// <summary>
        /// 只读读取第 index 条活跃飘字的当前状态（位置、缩放、颜色与文本），供调试与单测验证。
        /// </summary>
        public bool TryGetActiveItemState(
            int index,
            out Vector2 anchoredPosition,
            out Vector3 localScale,
            out Color color,
            out string text)
        {
            if (index >= 0 && index < _activeItems.Count)
            {
                ActiveItem item = _activeItems[index];
                if (item != null && item.Rect != null && item.Label != null)
                {
                    anchoredPosition = item.Rect.anchoredPosition;
                    localScale = item.Rect.localScale;
                    color = item.Label.color;
                    text = item.Label.text;
                    return true;
                }
            }

            anchoredPosition = Vector2.zero;
            localScale = Vector3.one;
            color = Color.clear;
            text = string.Empty;
            return false;
        }

        public FloatingCombatTextPool(RectTransform container, int maxPoolCapacity = 32)
            : this(container, null, maxPoolCapacity)
        {
        }

        public FloatingCombatTextPool(RectTransform container, TMP_Text fontTemplate, int maxPoolCapacity = 32)
        {
            _container = container;
            _fontTemplate = fontTemplate;
            _maxPoolCapacity = Mathf.Max(4, maxPoolCapacity);
        }

        public void SetContainer(RectTransform container, TMP_Text fontTemplate = null)
        {
            if (container != null)
            {
                _container = container;
            }

            if (fontTemplate != null)
            {
                _fontTemplate = fontTemplate;
            }
        }

        /// <summary>
        /// 在目标锚点（相对于池容器的局部坐标）弹出一条战斗飘字（使用池默认字体样式）。
        /// </summary>
        public void Spawn(
            string message,
            Color color,
            Vector2 localAnchorPosition,
            int anchorKey,
            float scale = 1f,
            float riseDistance = 46f,
            float duration = 0.78f)
        {
            Spawn(message, color, localAnchorPosition, anchorKey, scale, riseDistance, duration, null);
        }

        /// <summary>
        /// 在目标锚点（相对于池容器的局部坐标）弹出一条战斗飘字。
        /// 同一锚点在短窗口或同帧多次触发时，自动施加轻微水平抖动 + 垂直错位防重叠。
        /// </summary>
        public void Spawn(
            string message,
            Color color,
            Vector2 localAnchorPosition,
            int anchorKey,
            float scale,
            float riseDistance,
            float duration,
            TMP_Text styleOverride)
        {
            if (_container == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            if (styleOverride != null && _fontTemplate == null)
            {
                _fontTemplate = styleOverride;
            }

            ActiveItem item = AcquireItem(styleOverride ?? _fontTemplate);
            if (item == null)
            {
                return;
            }

            Vector2 staggerOffset = ComputeStaggerOffset(anchorKey);
            item.StartPosition = localAnchorPosition + staggerOffset;
            item.BaseColor = color;
            item.BaseScale = Mathf.Max(0.5f, scale);
            item.RiseDistance = Mathf.Max(8f, riseDistance);
            item.Duration = Mathf.Max(0.12f, duration);
            item.Elapsed = 0f;

            item.Label.text = message;
            item.Label.color = color;
            item.Rect.anchoredPosition = item.StartPosition;
            item.Rect.localScale = Vector3.one * (item.BaseScale * 1.24f);
            item.Rect.SetAsLastSibling();
            item.RootObject.SetActive(true);

            _activeItems.Add(item);
        }

        /// <summary>
        /// 按世界坐标锚点弹出飘字（自动转换至当前池容器的局部坐标系）。
        /// </summary>
        public void SpawnAtWorldPosition(
            string message,
            Color color,
            Vector3 worldAnchorPosition,
            int anchorKey,
            float scale = 1f,
            float riseDistance = 46f,
            float duration = 0.78f,
            TMP_Text styleOverride = null)
        {
            if (_container == null)
            {
                return;
            }

            Vector3 localPoint = _container.InverseTransformPoint(worldAnchorPosition);
            Spawn(
                message,
                color,
                new Vector2(localPoint.x, localPoint.y),
                anchorKey,
                scale,
                riseDistance,
                duration,
                styleOverride);
        }

        /// <summary>
        /// 推进所有活跃飘字的上浮、缩放弹入与淡出动画（受回放倍速影响），到期自动回收入池。
        /// </summary>
        public void Tick(float deltaTime, float speedMultiplier = 1f)
        {
            float scaledDt = Mathf.Max(0f, deltaTime) * Mathf.Max(1f, speedMultiplier);
            _poolClock += scaledDt;

            if (_activeItems.Count == 0)
            {
                return;
            }

            for (int i = _activeItems.Count - 1; i >= 0; i--)
            {
                ActiveItem item = _activeItems[i];
                if (item == null || item.RootObject == null || item.Label == null)
                {
                    _activeItems.RemoveAt(i);
                    continue;
                }

                item.Elapsed += scaledDt;
                if (item.Elapsed >= item.Duration)
                {
                    RecycleAt(i);
                    continue;
                }

                float t = Mathf.Clamp01(item.Elapsed / item.Duration);

                // 二次缓出上浮：起手利落，尾段轻柔停滞
                float easeOut = 1f - (1f - t) * (1f - t);
                item.Rect.anchoredPosition = item.StartPosition + new Vector2(0f, item.RiseDistance * easeOut);

                // 开场短促弹大再回正，暴击等放大倍率更具打击感
                float scaleFactor;
                if (t < PopPhaseRatio)
                {
                    float popT = t / PopPhaseRatio;
                    scaleFactor = Mathf.Lerp(1.24f, 1.0f, popT);
                }
                else
                {
                    scaleFactor = 1.0f;
                }

                item.Rect.localScale = Vector3.one * (item.BaseScale * scaleFactor);

                // 后半段平滑淡出
                float alpha = item.BaseColor.a;
                if (t > FadeStartRatio)
                {
                    float fadeT = (t - FadeStartRatio) / (1f - FadeStartRatio);
                    alpha *= 1f - Mathf.Clamp01(fadeT);
                }

                Color c = item.BaseColor;
                c.a = alpha;
                item.Label.color = c;
            }
        }

        /// <summary>
        /// 立即回收并隐藏全部活跃飘字（用于 Skip / Reset / 切关 / OnDisable）。
        /// </summary>
        public void ClearAll()
        {
            for (int i = _activeItems.Count - 1; i >= 0; i--)
            {
                RecycleAt(i);
            }

            _anchorStaggerByKey.Clear();
        }

        /// <summary>
        /// 销毁池内所有运行时创建的 GameObject（用于宿主 OnDestroy）。
        /// </summary>
        public void Dispose()
        {
            ClearAll();
            while (_inactivePool.Count > 0)
            {
                ActiveItem item = _inactivePool.Pop();
                if (item != null && item.RootObject != null)
                {
                    if (Application.isPlaying)
                    {
                        Object.Destroy(item.RootObject);
                    }
                    else
                    {
                        Object.DestroyImmediate(item.RootObject);
                    }
                }
            }
        }

        private Vector2 ComputeStaggerOffset(int anchorKey)
        {
            int currentFrame = Time.frameCount;
            int stackIndex = 0;

            if (_anchorStaggerByKey.TryGetValue(anchorKey, out AnchorStaggerState state))
            {
                bool withinWindow = state.LastSpawnFrame == currentFrame
                    || (_poolClock - state.LastSpawnClock) < StaggerWindowSeconds;
                if (withinWindow)
                {
                    stackIndex = (state.StackCount + 1) % HorizontalStaggerPattern.Length;
                }
            }

            _anchorStaggerByKey[anchorKey] = new AnchorStaggerState
            {
                LastSpawnClock = _poolClock,
                LastSpawnFrame = currentFrame,
                StackCount = stackIndex
            };

            float baseX = HorizontalStaggerPattern[stackIndex];
            float jitterX = NextSignedUnitFloat() * 7f;
            float offsetY = stackIndex * VerticalStaggerStep;
            return new Vector2(baseX + jitterX, offsetY);
        }

        private float NextSignedUnitFloat()
        {
            // 轻量 xorshift32：无需触碰 UnityEngine.Random 全局状态
            uint x = _jitterState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _jitterState = x == 0u ? 0x9E3779B9u : x;
            float normalized = (_jitterState & 0xFFFFu) / 65535f;
            return normalized * 2f - 1f;
        }

        private ActiveItem AcquireItem(TMP_Text styleSource)
        {
            while (_inactivePool.Count > 0)
            {
                ActiveItem pooled = _inactivePool.Pop();
                if (pooled != null && pooled.RootObject != null && pooled.Label != null)
                {
                    if (pooled.Rect.parent != _container)
                    {
                        pooled.Rect.SetParent(_container, false);
                    }

                    ApplyFontStyleIfMissing(pooled.Label, styleSource);
                    return pooled;
                }
            }

            // 达到池上限时复用最早弹出的一条，避免无限扩张
            if (_activeItems.Count >= _maxPoolCapacity)
            {
                ActiveItem oldest = _activeItems[0];
                _activeItems.RemoveAt(0);
                if (oldest != null && oldest.RootObject != null && oldest.Label != null)
                {
                    ApplyFontStyleIfMissing(oldest.Label, styleSource);
                    return oldest;
                }
            }

            return CreateNewItem(styleSource);
        }

        private ActiveItem CreateNewItem(TMP_Text styleSource)
        {
            var go = new GameObject(
                "FloatingCombatText_Pooled",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(TextMeshProUGUI));
            go.transform.SetParent(_container, false);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(240f, 44f);

            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.fontStyle = FontStyles.Bold;
            tmp.fontSize = styleSource != null && styleSource.fontSize >= 18f
                ? styleSource.fontSize
                : DefaultFontSize;

            ApplyFontStyleIfMissing(tmp, styleSource);
            go.SetActive(false);

            return new ActiveItem
            {
                RootObject = go,
                Rect = rect,
                Label = tmp
            };
        }

        private static void ApplyFontStyleIfMissing(TMP_Text target, TMP_Text source)
        {
            if (target == null || source == null)
            {
                return;
            }

            if (source.font != null && target.font != source.font)
            {
                target.font = source.font;
            }

            if (source.fontSharedMaterial != null && target.fontSharedMaterial != source.fontSharedMaterial)
            {
                target.fontSharedMaterial = source.fontSharedMaterial;
            }
        }

        private void RecycleAt(int activeIndex)
        {
            ActiveItem item = _activeItems[activeIndex];
            _activeItems.RemoveAt(activeIndex);
            if (item == null || item.RootObject == null)
            {
                return;
            }

            item.RootObject.SetActive(false);
            item.Rect.localScale = Vector3.one;
            _inactivePool.Push(item);
        }
    }
}
