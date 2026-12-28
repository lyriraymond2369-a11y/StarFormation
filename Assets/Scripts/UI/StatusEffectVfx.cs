using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T35 / T44 状态特效类型分类（【集中】【灵力枷锁】【隐身】【燃烧】的施加/触发/解除）。
    /// </summary>
    public enum StatusVfxKind
    {
        None = 0,
        FocusApplied = 1,
        FocusRedirectBeam = 2,
        ShackleApplied = 3,
        ShackleBreak = 4,
        StealthApplied = 5,
        StealthBreak = 6,
        BurningApplied = 7,
        BurningCleared = 8
    }

    /// <summary>
    /// T35 【集中 / 灵力枷锁 / 隐身】状态程序化 UI 特效薄壳组件：
    /// 1. 运行时在顶层 Canvas 自动创建独立 StatusVfxOverlay（overrideSorting = true, sortingOrder = 19，
    ///    低于 ElementReactionVfx 的 20 与悬停 Tooltip，无 GraphicRaycaster，raycastTarget = false）；
    /// 2. 静态缓存程序化贴图（内聚护卫角标/金色弧线、交叉紫锁链、虚线残影框/薄雾带），零外部资源依赖；
    /// 3. 提供三类状态的施加/触发/解除瞬时动效、ClearAll() 与 OnDisable/OnDestroy 安全释放。
    /// </summary>
    public sealed class StatusEffectVfx : MonoBehaviour
    {
        /// <summary>状态特效顶层画布排序值（严格低于 ElementReactionVfx 的 20 与悬停 Tooltip）。</summary>
        public const int StatusOverlaySortingOrder = 19;

        private const float CenterVerticalBias = 6f;

        private sealed class ActiveStatusNode
        {
            public StatusVfxKind Kind;
            public GameObject Root;
            public RectTransform RootRect;
            public RectTransform PrimaryRect;
            public Image PrimaryImage;
            public RectTransform SecondaryRect;
            public Image SecondaryImage;
            public RectTransform AccentRect;
            public Image AccentImage;
            public Vector2 StartLocal;
            public Vector2 EndLocal;
            public float Duration;
            public float Elapsed;
            public Func<float> SpeedMultiplierProvider;
            public Func<bool> ShouldCancel;
            public bool Destroyed;
        }

        // 三类状态专用高辨识度色板
        private static readonly Color FocusGold = new Color(1.000f, 0.800f, 0.240f, 0.96f);
        private static readonly Color FocusBright = new Color(1.000f, 0.940f, 0.620f, 0.92f);
        private static readonly Color ShackleViolet = new Color(0.680f, 0.340f, 0.980f, 0.96f);
        private static readonly Color ShackleMagenta = new Color(0.900f, 0.520f, 1.000f, 0.92f);
        private static readonly Color StealthMist = new Color(0.620f, 0.860f, 0.980f, 0.88f);
        private static readonly Color StealthCyan = new Color(0.840f, 0.960f, 1.000f, 0.92f);
        private static readonly Color BurningFlameOrange = new Color(1.000f, 0.420f, 0.169f, 0.96f); // #FF6B2B
        private static readonly Color BurningEmberGold = new Color(0.961f, 0.620f, 0.043f, 0.92f);   // #F59E0B

        private static Sprite _cachedFocusCornerSprite;
        private static Sprite _cachedFocusArcSprite;
        private static Sprite _cachedFocusBeamSprite;
        private static Sprite _cachedShackleCrossSprite;
        private static Sprite _cachedDashedFrameSprite;
        private static Sprite _cachedMistBandSprite;
        private static Sprite _cachedBurningFlameSprite;

        private readonly List<ActiveStatusNode> _activeNodes = new List<ActiveStatusNode>();
        private RectTransform _overlayRect;
        private GameObject _runtimeOverlayObject;

        /// <summary>当前场上活跃的状态特效节点数量。</summary>
        public int ActiveNodeCount => _activeNodes.Count;

        /// <summary>运行时创建的顶层 StatusVfxOverlay 容器（只读）。</summary>
        public RectTransform OverlayRect => _overlayRect;

        /// <summary>
        /// 确保顶层 StatusVfxOverlay 已就绪（overrideSorting = true, sortingOrder = 19，无 GraphicRaycaster，不拦截点击）。
        /// </summary>
        public RectTransform EnsureOverlay(Transform hostRoot)
        {
            Transform resolvedHost = hostRoot != null ? hostRoot : transform;
            Canvas rootCanvas = ResolveRootCanvas(resolvedHost);
            Transform overlayParent = rootCanvas != null ? rootCanvas.transform : resolvedHost;

            if (overlayParent == null)
            {
                return null;
            }

            if (_overlayRect != null)
            {
                if (_overlayRect.parent != overlayParent)
                {
                    _overlayRect.SetParent(overlayParent, false);
                }

                ConfigureOverlayContainer(_overlayRect, rootCanvas != null);
                return _overlayRect;
            }

            Transform existing = overlayParent.Find("StatusVfxOverlay");
            if (existing != null)
            {
                _overlayRect = existing as RectTransform ?? existing.GetComponent<RectTransform>();
                ConfigureOverlayContainer(_overlayRect, rootCanvas != null);
                return _overlayRect;
            }

            var overlayGo = new GameObject("StatusVfxOverlay", typeof(RectTransform), typeof(CanvasGroup));
            overlayGo.transform.SetParent(overlayParent, false);
            _runtimeOverlayObject = overlayGo;
            _overlayRect = overlayGo.GetComponent<RectTransform>();
            ConfigureOverlayContainer(_overlayRect, rootCanvas != null);
            return _overlayRect;
        }

        /// <summary>播放【集中】施加特效（金色护卫角标内聚 + 护盾弧线闪烁）。</summary>
        public void PlayFocusApplied(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.FocusApplied, overlay, centerLocal, 0.56f, speedMultiplierProvider, shouldCancel);
            Image corner = CreateVfxImage("FocusCorner", node.RootRect, GetOrCreateFocusCornerSprite(), FocusGold, new Vector2(120f, 120f));
            Image arc = CreateVfxImage("FocusArc", node.RootRect, GetOrCreateFocusArcSprite(), FocusBright, new Vector2(104f, 104f));
            node.PrimaryRect = corner.rectTransform;
            node.PrimaryImage = corner;
            node.SecondaryRect = arc.rectTransform;
            node.SecondaryImage = arc;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【集中】伤害转移金色弧光束（从受击/攻击来源指向【集中】承伤槽位）。</summary>
        public void PlayFocusRedirectBeam(
            UnitSlotView fromSlot,
            UnitSlotView toSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (fromSlot == null || toSlot == null)
            {
                return;
            }

            if (shouldCancel != null && shouldCancel())
            {
                return;
            }

            Transform preferredHost = ResolvePreferredHost(toSlot, overlayHost);
            RectTransform overlay = EnsureOverlay(preferredHost);
            if (overlay == null)
            {
                return;
            }

            if (!TryGetSlotLocalCenter(fromSlot, overlay, out Vector2 fromLocal)
                || !TryGetSlotLocalCenter(toSlot, overlay, out Vector2 toLocal))
            {
                return;
            }

            fromLocal.y += CenterVerticalBias;
            toLocal.y += CenterVerticalBias;

            Vector2 midPoint = (fromLocal + toLocal) * 0.5f;
            ActiveStatusNode node = CreateNode(StatusVfxKind.FocusRedirectBeam, overlay, midPoint, 0.44f, speedMultiplierProvider, shouldCancel);
            node.StartLocal = fromLocal;
            node.EndLocal = toLocal;

            Vector2 delta = toLocal - fromLocal;
            float distance = Mathf.Max(24f, delta.magnitude);
            float angleDeg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;

            Image beam = CreateVfxImage("RedirectBeam", node.RootRect, GetOrCreateFocusBeamSprite(), FocusGold, new Vector2(distance, 26f));
            beam.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);

            Image targetShield = CreateVfxImage("RedirectTargetArc", node.RootRect, GetOrCreateFocusArcSprite(), FocusBright, new Vector2(96f, 96f));
            targetShield.rectTransform.anchoredPosition = toLocal - midPoint;

            Image corner = CreateVfxImage("RedirectTargetCorner", node.RootRect, GetOrCreateFocusCornerSprite(), FocusGold, new Vector2(114f, 114f));
            corner.rectTransform.anchoredPosition = toLocal - midPoint;

            node.PrimaryRect = beam.rectTransform;
            node.PrimaryImage = beam;
            node.SecondaryRect = targetShield.rectTransform;
            node.SecondaryImage = targetShield;
            node.AccentRect = corner.rectTransform;
            node.AccentImage = corner;

            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【灵力枷锁】施加特效（紫色双锁链交叉收紧锁死）。</summary>
        public void PlayShackleApplied(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.ShackleApplied, overlay, centerLocal, 0.54f, speedMultiplierProvider, shouldCancel);
            Image chains = CreateVfxImage("ShackleChains", node.RootRect, GetOrCreateShackleCrossSprite(), ShackleViolet, new Vector2(116f, 116f));
            Image glow = CreateVfxImage("ShackleGlow", node.RootRect, GetOrCreateFocusArcSprite(), ShackleMagenta, new Vector2(92f, 92f));
            node.PrimaryRect = chains.rectTransform;
            node.PrimaryImage = chains;
            node.SecondaryRect = glow.rectTransform;
            node.SecondaryImage = glow;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【灵力枷锁】解除/挣断特效（紫链外扩震碎消散）。</summary>
        public void PlayShackleBreak(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.ShackleBreak, overlay, centerLocal, 0.48f, speedMultiplierProvider, shouldCancel);
            Image chains = CreateVfxImage("ShackleBreakChains", node.RootRect, GetOrCreateShackleCrossSprite(), ShackleMagenta, new Vector2(118f, 118f));
            Image ring = CreateVfxImage("ShackleBreakWave", node.RootRect, GetOrCreateFocusArcSprite(), ShackleViolet, new Vector2(96f, 96f));
            node.PrimaryRect = chains.rectTransform;
            node.PrimaryImage = chains;
            node.SecondaryRect = ring.rectTransform;
            node.SecondaryImage = ring;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【隐身】施加特效（虚线残影框内收 + 横向薄雾带掠过）。</summary>
        public void PlayStealthApplied(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.StealthApplied, overlay, centerLocal, 0.56f, speedMultiplierProvider, shouldCancel);
            Image frame = CreateVfxImage("StealthFrame", node.RootRect, GetOrCreateDashedFrameSprite(), StealthCyan, new Vector2(118f, 118f));
            Image mist = CreateVfxImage("StealthMist", node.RootRect, GetOrCreateMistBandSprite(), StealthMist, new Vector2(132f, 44f));
            node.PrimaryRect = frame.rectTransform;
            node.PrimaryImage = frame;
            node.SecondaryRect = mist.rectTransform;
            node.SecondaryImage = mist;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【隐身】解除/显形特效（虚线框外散 + 薄雾消融）。</summary>
        public void PlayStealthBreak(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.StealthBreak, overlay, centerLocal, 0.46f, speedMultiplierProvider, shouldCancel);
            Image frame = CreateVfxImage("StealthBreakFrame", node.RootRect, GetOrCreateDashedFrameSprite(), StealthCyan, new Vector2(118f, 118f));
            Image mist = CreateVfxImage("StealthBreakMist", node.RootRect, GetOrCreateMistBandSprite(), StealthMist, new Vector2(136f, 48f));
            node.PrimaryRect = frame.rectTransform;
            node.PrimaryImage = frame;
            node.SecondaryRect = mist.rectTransform;
            node.SecondaryImage = mist;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【燃烧】施加瞬时微效（炽橙红火焰环 + 灼金余烬弧闪耀）。</summary>
        public void PlayBurningApplied(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.BurningApplied, overlay, centerLocal, 0.56f, speedMultiplierProvider, shouldCancel);
            Image flame = CreateVfxImage("BurningFlame", node.RootRect, GetOrCreateBurningFlameSprite(), BurningFlameOrange, new Vector2(118f, 118f));
            Image ember = CreateVfxImage("BurningEmber", node.RootRect, GetOrCreateFocusArcSprite(), BurningEmberGold, new Vector2(98f, 98f));
            node.PrimaryRect = flame.rectTransform;
            node.PrimaryImage = flame;
            node.SecondaryRect = ember.rectTransform;
            node.SecondaryImage = ember;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>播放【燃烧】解除/熄灭瞬时微效（余烬外散消融）。</summary>
        public void PlayBurningCleared(
            UnitSlotView targetSlot,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (!TryPrepareSlotEffect(targetSlot, overlayHost, shouldCancel, out RectTransform overlay, out Vector2 centerLocal))
            {
                return;
            }

            ActiveStatusNode node = CreateNode(StatusVfxKind.BurningCleared, overlay, centerLocal, 0.44f, speedMultiplierProvider, shouldCancel);
            Image flame = CreateVfxImage("BurningClearFlame", node.RootRect, GetOrCreateBurningFlameSprite(), BurningEmberGold, new Vector2(114f, 114f));
            Image mist = CreateVfxImage("BurningClearMist", node.RootRect, GetOrCreateMistBandSprite(), StealthMist, new Vector2(126f, 40f));
            node.PrimaryRect = flame.rectTransform;
            node.PrimaryImage = flame;
            node.SecondaryRect = mist.rectTransform;
            node.SecondaryImage = mist;
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>立即清空场上全部活跃的状态特效节点。</summary>
        public void ClearAll()
        {
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveStatusNode node = _activeNodes[i];
                if (node == null)
                {
                    continue;
                }

                node.Destroyed = true;
                if (node.Root != null)
                {
                    SafeDestroyObject(node.Root);
                    node.Root = null;
                }
            }

            _activeNodes.Clear();
        }

        /// <summary>供 EditMode 单测或外部时钟确定性步进特效帧。</summary>
        public void Step(float deltaTime)
        {
            if (_activeNodes.Count == 0)
            {
                return;
            }

            float safeDt = Mathf.Max(0f, deltaTime);
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveStatusNode node = _activeNodes[i];
                if (node == null || node.Destroyed || node.Root == null)
                {
                    _activeNodes.RemoveAt(i);
                    continue;
                }

                if (node.ShouldCancel != null && node.ShouldCancel())
                {
                    DestroyNodeAt(i);
                    continue;
                }

                float speed = node.SpeedMultiplierProvider != null
                    ? Mathf.Max(1f, node.SpeedMultiplierProvider())
                    : 1f;
                node.Elapsed += safeDt * speed;

                float duration = Mathf.Max(0.05f, node.Duration);
                float u = Mathf.Clamp01(node.Elapsed / duration);
                ApplyFrame(node, u);

                if (u >= 1f)
                {
                    DestroyNodeAt(i);
                }
            }
        }

        private void Update()
        {
            Step(Time.unscaledDeltaTime);
        }

        private void OnDisable()
        {
            ClearAll();
        }

        private void OnDestroy()
        {
            ClearAll();
            if (_runtimeOverlayObject != null)
            {
                SafeDestroyObject(_runtimeOverlayObject);
                _runtimeOverlayObject = null;
            }

            _overlayRect = null;
        }

        private bool TryPrepareSlotEffect(
            UnitSlotView targetSlot,
            Transform overlayHost,
            Func<bool> shouldCancel,
            out RectTransform overlay,
            out Vector2 centerLocal)
        {
            overlay = null;
            centerLocal = Vector2.zero;
            if (targetSlot == null)
            {
                return false;
            }

            if (shouldCancel != null && shouldCancel())
            {
                return false;
            }

            Transform preferredHost = ResolvePreferredHost(targetSlot, overlayHost);
            overlay = EnsureOverlay(preferredHost);
            if (overlay == null)
            {
                return false;
            }

            if (!TryGetSlotLocalCenter(targetSlot, overlay, out centerLocal))
            {
                return false;
            }

            centerLocal.y += CenterVerticalBias;
            return true;
        }

        private static Transform ResolvePreferredHost(UnitSlotView targetSlot, Transform overlayHost)
        {
            if (targetSlot != null && ResolveRootCanvas(targetSlot.transform) != null)
            {
                return targetSlot.transform;
            }

            if (overlayHost != null)
            {
                return overlayHost;
            }

            return targetSlot != null ? targetSlot.transform : null;
        }

        private static ActiveStatusNode CreateNode(
            StatusVfxKind kind,
            RectTransform overlay,
            Vector2 anchoredPos,
            float duration,
            Func<float> speedMultiplierProvider,
            Func<bool> shouldCancel)
        {
            var rootGo = new GameObject($"StatusVfx_{kind}", typeof(RectTransform));
            rootGo.transform.SetParent(overlay, false);
            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.anchoredPosition = anchoredPos;
            rootRect.sizeDelta = Vector2.zero;
            rootRect.localScale = Vector3.one;

            return new ActiveStatusNode
            {
                Kind = kind,
                Root = rootGo,
                RootRect = rootRect,
                Duration = duration,
                Elapsed = 0f,
                SpeedMultiplierProvider = speedMultiplierProvider,
                ShouldCancel = shouldCancel,
                Destroyed = false
            };
        }

        private static void ApplyFrame(ActiveStatusNode node, float u)
        {
            if (node == null || node.Destroyed || node.RootRect == null)
            {
                return;
            }

            float easeOut = 1f - ((1f - u) * (1f - u));
            float fadeIn = Mathf.Clamp01(0.45f + (u / 0.12f));
            float fadeOut = 1f - Mathf.Clamp01((u - 0.55f) / 0.45f);
            float envelope = fadeIn * fadeOut;

            switch (node.Kind)
            {
                case StatusVfxKind.FocusApplied:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float cornerScale = Mathf.Lerp(1.36f, 0.96f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(cornerScale, cornerScale, 1f);
                        SetImageAlpha(node.PrimaryImage, FocusGold.a * envelope);
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float arcScale = Mathf.Lerp(0.52f, 1.24f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(arcScale, arcScale, 1f);
                        node.SecondaryRect.localRotation = Quaternion.Euler(0f, 0f, u * 75f);
                        SetImageAlpha(node.SecondaryImage, FocusBright.a * envelope);
                    }
                    break;

                case StatusVfxKind.FocusRedirectBeam:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float widthPulse = Mathf.Lerp(1.15f, 0.45f, u);
                        node.PrimaryRect.localScale = new Vector3(1f, widthPulse, 1f);
                        SetImageAlpha(node.PrimaryImage, FocusGold.a * envelope);
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float shieldScale = Mathf.Lerp(0.65f, 1.32f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(shieldScale, shieldScale, 1f);
                        SetImageAlpha(node.SecondaryImage, FocusBright.a * envelope);
                    }

                    if (node.AccentRect != null && node.AccentImage != null)
                    {
                        float cornerScale = Mathf.Lerp(1.22f, 0.94f, easeOut);
                        node.AccentRect.localScale = new Vector3(cornerScale, cornerScale, 1f);
                        SetImageAlpha(node.AccentImage, FocusGold.a * envelope);
                    }
                    break;

                case StatusVfxKind.ShackleApplied:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float chainScale = Mathf.Lerp(1.42f, 0.92f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(chainScale, chainScale, 1f);
                        SetImageAlpha(node.PrimaryImage, ShackleViolet.a * envelope);
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float ringScale = Mathf.Lerp(1.20f, 0.72f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(ringScale, ringScale, 1f);
                        node.SecondaryRect.localRotation = Quaternion.Euler(0f, 0f, -u * 90f);
                        SetImageAlpha(node.SecondaryImage, ShackleMagenta.a * envelope * 0.85f);
                    }
                    break;

                case StatusVfxKind.ShackleBreak:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float breakScale = Mathf.Lerp(0.95f, 1.48f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(breakScale, breakScale, 1f);
                        node.PrimaryRect.localRotation = Quaternion.Euler(0f, 0f, u * 24f);
                        SetImageAlpha(node.PrimaryImage, ShackleMagenta.a * (1f - u));
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float waveScale = Mathf.Lerp(0.65f, 1.44f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(waveScale, waveScale, 1f);
                        SetImageAlpha(node.SecondaryImage, ShackleViolet.a * (1f - u) * 0.8f);
                    }
                    break;

                case StatusVfxKind.StealthApplied:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float frameScale = Mathf.Lerp(1.26f, 0.96f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(frameScale, frameScale, 1f);
                        SetImageAlpha(node.PrimaryImage, StealthCyan.a * envelope);
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float slideX = Mathf.Lerp(-24f, 24f, u);
                        node.SecondaryRect.anchoredPosition = new Vector2(slideX, 0f);
                        SetImageAlpha(node.SecondaryImage, StealthMist.a * envelope);
                    }
                    break;

                case StatusVfxKind.StealthBreak:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float frameScale = Mathf.Lerp(0.94f, 1.34f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(frameScale, frameScale, 1f);
                        SetImageAlpha(node.PrimaryImage, StealthCyan.a * (1f - u));
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float mistScale = Mathf.Lerp(0.85f, 1.35f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(mistScale, mistScale, 1f);
                        SetImageAlpha(node.SecondaryImage, StealthMist.a * (1f - u));
                    }
                    break;

                case StatusVfxKind.BurningApplied:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float flameScale = Mathf.Lerp(1.24f, 0.96f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(flameScale, flameScale, 1f);
                        SetImageAlpha(node.PrimaryImage, BurningFlameOrange.a * envelope);
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float emberScale = Mathf.Lerp(0.62f, 1.26f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(emberScale, emberScale, 1f);
                        node.SecondaryRect.localRotation = Quaternion.Euler(0f, 0f, u * 65f);
                        SetImageAlpha(node.SecondaryImage, BurningEmberGold.a * envelope);
                    }
                    break;

                case StatusVfxKind.BurningCleared:
                    if (node.PrimaryRect != null && node.PrimaryImage != null)
                    {
                        float fadeScale = Mathf.Lerp(0.96f, 1.32f, easeOut);
                        node.PrimaryRect.localScale = new Vector3(fadeScale, fadeScale, 1f);
                        SetImageAlpha(node.PrimaryImage, BurningEmberGold.a * (1f - u));
                    }

                    if (node.SecondaryRect != null && node.SecondaryImage != null)
                    {
                        float mistScale = Mathf.Lerp(0.85f, 1.30f, easeOut);
                        node.SecondaryRect.localScale = new Vector3(mistScale, mistScale, 1f);
                        SetImageAlpha(node.SecondaryImage, StealthMist.a * (1f - u) * 0.85f);
                    }
                    break;
            }
        }

        private void DestroyNodeAt(int index)
        {
            if (index < 0 || index >= _activeNodes.Count)
            {
                return;
            }

            ActiveStatusNode node = _activeNodes[index];
            _activeNodes.RemoveAt(index);
            if (node == null)
            {
                return;
            }

            node.Destroyed = true;
            if (node.Root != null)
            {
                SafeDestroyObject(node.Root);
                node.Root = null;
            }
        }

        private static Canvas ResolveRootCanvas(Transform source)
        {
            if (source == null)
            {
                return null;
            }

            Canvas parentCanvas = source.GetComponentInParent<Canvas>();
            if (parentCanvas != null)
            {
                return parentCanvas.rootCanvas;
            }

            Canvas childCanvas = source.GetComponentInChildren<Canvas>(true);
            return childCanvas != null ? childCanvas.rootCanvas : null;
        }

        private static void ConfigureOverlayContainer(RectTransform rect, bool hasParentCanvas)
        {
            if (rect == null)
            {
                return;
            }

            if (!rect.gameObject.activeSelf)
            {
                rect.gameObject.SetActive(true);
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;

            CanvasGroup cg = rect.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = rect.gameObject.AddComponent<CanvasGroup>();
            }

            cg.alpha = 1f;
            cg.interactable = false;
            cg.blocksRaycasts = false;

            if (hasParentCanvas)
            {
                Canvas overlayCanvas = rect.GetComponent<Canvas>();
                if (overlayCanvas == null)
                {
                    overlayCanvas = rect.gameObject.AddComponent<Canvas>();
                }

                overlayCanvas.overrideSorting = true;
                overlayCanvas.sortingOrder = StatusOverlaySortingOrder;
            }
        }

        private static bool TryGetSlotLocalCenter(UnitSlotView slot, RectTransform overlay, out Vector2 localCenter)
        {
            localCenter = Vector2.zero;
            if (slot == null || overlay == null)
            {
                return false;
            }

            RectTransform slotRect = slot.GetComponent<RectTransform>();
            if (slotRect == null)
            {
                return false;
            }

            Vector3 worldCenter = slotRect.TransformPoint(slotRect.rect.center);
            Vector3 local3 = overlay.InverseTransformPoint(worldCenter);
            localCenter = new Vector2(local3.x, local3.y);
            return true;
        }

        private static Image CreateVfxImage(
            string name,
            Transform parent,
            Sprite sprite,
            Color color,
            Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;

            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static void SetImageAlpha(Image image, float alpha)
        {
            if (image == null)
            {
                return;
            }

            Color c = image.color;
            c.a = Mathf.Clamp01(alpha);
            image.color = c;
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

        /// <summary>
        /// 1. 内聚护卫角标（64x64 四角 L 型金色护卫框，中心透明不遮挡立绘与血条）。
        /// </summary>
        internal static Sprite GetOrCreateFocusCornerSprite()
        {
            if (_cachedFocusCornerSprite != null)
            {
                return _cachedFocusCornerSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_FocusCorner_64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                float dv = Mathf.Min(v, 1f - v);
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float du = Mathf.Min(u, 1f - u);

                    bool nearEdgeX = du >= 0.04f && du <= 0.13f && dv >= 0.04f && dv <= 0.32f;
                    bool nearEdgeY = dv >= 0.04f && dv <= 0.13f && du >= 0.04f && du <= 0.32f;
                    float alpha = 0f;
                    if (nearEdgeX || nearEdgeY)
                    {
                        float innerDist = Mathf.Min(Mathf.Abs(du - 0.085f), Mathf.Abs(dv - 0.085f));
                        alpha = Mathf.Clamp01(1f - (innerDist / 0.055f));
                        alpha = Mathf.Pow(alpha, 0.55f);
                    }

                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedFocusCornerSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedFocusCornerSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedFocusCornerSprite;
        }

        /// <summary>
        /// 2. 金色护卫弧线（64x64 双对称弧环，用于【集中】施加与转移受护闪光）。
        /// </summary>
        private static Sprite GetOrCreateFocusArcSprite()
        {
            if (_cachedFocusArcSprite != null)
            {
                return _cachedFocusArcSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_FocusArc_64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = ((x + 0.5f) / size) * 2f - 1f;
                    float r = Mathf.Sqrt((u * u) + (v * v));
                    float angle = Mathf.Atan2(v, u);
                    float arcMask = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle)), 1.6f);
                    float band = Mathf.Abs(r - 0.78f);
                    float radial = Mathf.Exp(-band * band * 34f);
                    float alpha = Mathf.Clamp01(radial * arcMask);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedFocusArcSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedFocusArcSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedFocusArcSprite;
        }

        /// <summary>
        /// 3. 伤害转移光束（64x16 中轴高亮流光条，两头柔化收束）。
        /// </summary>
        private static Sprite GetOrCreateFocusBeamSprite()
        {
            if (_cachedFocusBeamSprite != null)
            {
                return _cachedFocusBeamSprite;
            }

            const int width = 64;
            const int height = 16;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_FocusBeam_64x16",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = ((y + 0.5f) / height) * 2f - 1f;
                float coreY = Mathf.Exp(-v * v * 4.2f);
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float endFade = Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.14f);
                    float alpha = Mathf.Clamp01(coreY * endFade);
                    pixels[(y * width) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedFocusBeamSprite = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
            _cachedFocusBeamSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedFocusBeamSprite;
        }

        /// <summary>
        /// 4. 交叉紫锁链（64x64 X 形双链节，表现【灵力枷锁】禁锢感）。
        /// </summary>
        internal static Sprite GetOrCreateShackleCrossSprite()
        {
            if (_cachedShackleCrossSprite != null)
            {
                return _cachedShackleCrossSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_ShackleCross_64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = ((x + 0.5f) / size) * 2f - 1f;
                    float edgeFade = Mathf.Clamp01((0.94f - Mathf.Max(Mathf.Abs(u), Mathf.Abs(v))) / 0.12f);

                    float d1 = Mathf.Abs(u - v) * 0.7071f;
                    float along1 = (u + v) * 0.7071f;
                    float link1 = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(along1 * 12f));
                    float a1 = Mathf.Exp(-(d1 * d1) / 0.0085f) * link1;

                    float d2 = Mathf.Abs(u + v) * 0.7071f;
                    float along2 = (u - v) * 0.7071f;
                    float link2 = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(along2 * 12f));
                    float a2 = Mathf.Exp(-(d2 * d2) / 0.0085f) * link2;

                    float alpha = Mathf.Clamp01(Mathf.Max(a1, a2) * edgeFade);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedShackleCrossSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedShackleCrossSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedShackleCrossSprite;
        }

        /// <summary>
        /// 5. 虚线残影框（64x64 断续发光虚线边框，用于【隐身】常驻与显隐动效）。
        /// </summary>
        internal static Sprite GetOrCreateDashedFrameSprite()
        {
            if (_cachedDashedFrameSprite != null)
            {
                return _cachedDashedFrameSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_DashedFrame_64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                float dv = Mathf.Min(v, 1f - v);
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float du = Mathf.Min(u, 1f - u);

                    bool onHoriz = dv >= 0.03f && dv <= 0.10f && u >= 0.03f && u <= 0.97f;
                    bool onVert = du >= 0.03f && du <= 0.10f && v >= 0.03f && v <= 0.97f;
                    float alpha = 0f;

                    if (onHoriz)
                    {
                        float dash = Mathf.Sin(u * Mathf.PI * 10f);
                        if (dash > -0.15f)
                        {
                            float centerDist = Mathf.Abs(dv - 0.065f);
                            alpha = Mathf.Max(alpha, Mathf.Clamp01(1f - (centerDist / 0.038f)));
                        }
                    }

                    if (onVert)
                    {
                        float dash = Mathf.Sin(v * Mathf.PI * 10f);
                        if (dash > -0.15f)
                        {
                            float centerDist = Mathf.Abs(du - 0.065f);
                            alpha = Mathf.Max(alpha, Mathf.Clamp01(1f - (centerDist / 0.038f)));
                        }
                    }

                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedDashedFrameSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedDashedFrameSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedDashedFrameSprite;
        }

        /// <summary>
        /// 6. 薄雾带（64x24 横向柔和雾纱，用于【隐身】进入/解除过渡）。
        /// </summary>
        private static Sprite GetOrCreateMistBandSprite()
        {
            if (_cachedMistBandSprite != null)
            {
                return _cachedMistBandSprite;
            }

            const int width = 64;
            const int height = 24;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_MistBand_64x24",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = ((y + 0.5f) / height) * 2f - 1f;
                for (int x = 0; x < width; x++)
                {
                    float u = ((x + 0.5f) / width) * 2f - 1f;
                    float wave = Mathf.Sin((u * 3.2f) + (v * 1.4f)) * 0.15f + 0.85f;
                    float ellipse = (u * u * 0.9f) + (v * v * 1.6f);
                    float alpha = Mathf.Exp(-ellipse * 2.2f) * wave;
                    pixels[(y * width) + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedMistBandSprite = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
            _cachedMistBandSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedMistBandSprite;
        }

        /// <summary>
        /// 7. 燃烧余烬框（64x64 底部与侧缘跃动火舌轮廓，中心透明不遮挡立绘与血条）。
        /// </summary>
        internal static Sprite GetOrCreateBurningFlameSprite()
        {
            if (_cachedBurningFlameSprite != null)
            {
                return _cachedBurningFlameSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StatusVfx_BurningFlame_64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                float dv = Mathf.Min(v, 1f - v);
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float du = Mathf.Min(u, 1f - u);
                    float edgeDist = Mathf.Min(du, dv);

                    float alpha = 0f;
                    // 底部锯齿火舌微效（靠近卡面底缘向上跃动）
                    float flameHeight = 0.14f + 0.08f * Mathf.Abs(Mathf.Sin(u * Mathf.PI * 5f));
                    if (v <= flameHeight && u >= 0.05f && u <= 0.95f)
                    {
                        float t = 1f - (v / Mathf.Max(0.01f, flameHeight));
                        alpha = Mathf.Max(alpha, Mathf.Pow(Mathf.Clamp01(t), 0.65f));
                    }

                    // 四周轻薄炽焰边缘光晕
                    if (edgeDist >= 0.02f && edgeDist <= 0.095f)
                    {
                        float rim = 1f - Mathf.Abs(edgeDist - 0.055f) / 0.042f;
                        float flicker = 0.72f + 0.28f * Mathf.Sin((u * 14f) + (v * 11f));
                        alpha = Mathf.Max(alpha, Mathf.Clamp01(rim) * flicker * 0.85f);
                    }

                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedBurningFlameSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedBurningFlameSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedBurningFlameSprite;
        }
    }
}
