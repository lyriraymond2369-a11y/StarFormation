using System;
using System.Collections.Generic;
using StarGrid.Core;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 元素反应主视觉形态分类（驱动 11 种反应的差异化程序化贴图与动态曲线）。
    /// </summary>
    public enum ReactionVfxShapeKind
    {
        None = 0,
        SteamRing = 1,
        MoltenStar = 2,
        CryoArcStar = 3,
        OverloadBlast = 4,
        ElectroSurge = 5,
        HydroBloom = 6,
        ElectroBloom = 7,
        AnemoSwirl = 8,
        GeoCrystallize = 9,
        FrostLock = 10,
        BurningEmber = 11
    }

    /// <summary>
    /// 单项元素反应的程序化视觉样式规范（配色、半径、时长、子特效开关与微震参数）。
    /// </summary>
    public readonly struct ReactionVfxSpec
    {
        public readonly ElementReactionType ReactionType;
        public readonly ReactionVfxShapeKind ShapeKind;
        public readonly Color PrimaryColor;
        public readonly Color SecondaryColor;
        public readonly float BaseRadius;
        public readonly float Duration;
        public readonly bool HasShockRing;
        public readonly bool HasRays;
        public readonly bool HasArcs;
        public readonly bool HasRotation;
        public readonly float RotationSpeedDeg;
        public readonly bool HasBoardShake;
        public readonly float BoardShakeAmplitude;
        public readonly float BoardShakeDuration;
        public readonly int ParticleCount;

        public ReactionVfxSpec(
            ElementReactionType reactionType,
            ReactionVfxShapeKind shapeKind,
            Color primaryColor,
            Color secondaryColor,
            float baseRadius,
            float duration,
            bool hasShockRing,
            bool hasRays,
            bool hasArcs,
            bool hasRotation,
            float rotationSpeedDeg,
            bool hasBoardShake,
            float boardShakeAmplitude,
            float boardShakeDuration,
            int particleCount)
        {
            ReactionType = reactionType;
            ShapeKind = shapeKind;
            PrimaryColor = primaryColor;
            SecondaryColor = secondaryColor;
            BaseRadius = baseRadius;
            Duration = duration;
            HasShockRing = hasShockRing;
            HasRays = hasRays;
            HasArcs = hasArcs;
            HasRotation = hasRotation;
            RotationSpeedDeg = rotationSpeedDeg;
            HasBoardShake = hasBoardShake;
            BoardShakeAmplitude = boardShakeAmplitude;
            BoardShakeDuration = boardShakeDuration;
            ParticleCount = particleCount;
        }
    }

    /// <summary>
    /// T34 元素反应程序化 UI 特效薄壳组件：
    /// 1. 运行时在顶层 Canvas 自动创建独立的 ReactionOverlay（raycastTarget = false，CanvasGroup 不拦截点击），无需修改场景；
    /// 2. 为 ElementReactionType 全部 10 个非 None 枚举值提供差异化配色、动态形状与参数表；
    /// 3. 全部贴图（软圆环、星芒/冰晶、花瓣菱片、折线电弧、风切弧）均使用静态缓存程序化 Texture2D -> Sprite 生成；
    /// 4. 提供非阻塞 PlayReaction 入口，内部采用 unscaledDeltaTime 与倍速联动，支持 ClearAll() 瞬间清空与 OnDestroy 安全释放。
    /// </summary>
    public sealed class ElementReactionVfx : MonoBehaviour
    {
        private sealed class OrbitalElement
        {
            public RectTransform Rect;
            public Image Image;
            public float BaseAngleDeg;
            public float StartRadiusRatio;
            public float EndRadiusRatio;
            public float BaseScale;
            public float SelfSpinDeg;
            public bool UseSecondaryColor;
            public Color? ColorOverride;
        }

        private sealed class ActiveReactionNode
        {
            public GameObject Root;
            public RectTransform RootRect;
            public RectTransform RingRect;
            public Image RingImage;
            public RectTransform SecondaryRingRect;
            public Image SecondaryRingImage;
            public RectTransform CoreRect;
            public Image CoreImage;
            public readonly List<OrbitalElement> Orbitals = new List<OrbitalElement>();
            public ReactionVfxSpec Spec;
            public Func<float> SpeedMultiplierProvider;
            public Func<bool> ShouldCancel;
            public float Elapsed;
            public bool Destroyed;
        }

        // 元素反应专用色板（复用 TacticalUiTheme 核心高亮色，并补充 10 种反应互不雷同的元素主副色）
        private static readonly Color VaporizeOrange = new Color(1.000f, 0.520f, 0.220f, 0.94f);
        private static readonly Color VaporizeMist = new Color(0.620f, 0.910f, 1.000f, 0.88f);
        private static readonly Color MeltFlame = new Color(1.000f, 0.360f, 0.180f, 0.96f);
        private static readonly Color MeltIce = new Color(0.760f, 0.950f, 1.000f, 0.92f);
        private static readonly Color SuperconductCryo = new Color(0.540f, 0.840f, 1.000f, 0.95f);
        private static readonly Color OverloadGold = new Color(1.000f, 0.780f, 0.280f, 0.98f);
        private static readonly Color ElectroViolet = new Color(0.720f, 0.450f, 1.000f, 0.96f);
        private static readonly Color HydroAqua = new Color(0.280f, 0.880f, 0.960f, 0.92f);
        private static readonly Color HyperBloomLime = new Color(0.420f, 0.960f, 0.480f, 0.96f);
        private static readonly Color AnemoTeal = new Color(0.320f, 0.960f, 0.820f, 0.94f);
        private static readonly Color AnemoWhite = new Color(0.860f, 1.000f, 0.960f, 0.90f);
        private static readonly Color FreezeCyan = new Color(0.600f, 0.920f, 1.000f, 0.96f);
        private static readonly Color FreezeWhite = new Color(0.940f, 0.990f, 1.000f, 0.95f);
        private static readonly Color BurningFlameOrange = new Color(1.000f, 0.420f, 0.169f, 0.96f); // #FF6B2B 炽橙红
        private static readonly Color BurningEmberGold = new Color(0.961f, 0.620f, 0.043f, 0.94f);   // #F59E0B 灼金余烬
        private static readonly Color BurningDendroSpark = new Color(0.290f, 0.871f, 0.502f, 0.92f); // #4ADE80 少量翠绿火花

        private const float CenterVerticalBias = 8f;
        private const int ReactionOverlaySortingOrder = 20;
        private const float SecondaryRippleRadiusScale = 0.78f;
        private const float SecondaryRippleDurationScale = 0.78f;

        private static Sprite _cachedSoftRingSprite;
        private static Sprite _cachedStarburstSprite;
        private static Sprite _cachedPetalDiamondSprite;
        private static Sprite _cachedLightningArcSprite;
        private static Sprite _cachedWindSlashSprite;

        private readonly List<ActiveReactionNode> _activeNodes = new List<ActiveReactionNode>();
        private RectTransform _overlayRect;
        private GameObject _runtimeOverlayObject;

        /// <summary>当前场上活跃的元素反应特效节点数量。</summary>
        public int ActiveNodeCount => _activeNodes.Count;

        /// <summary>运行时创建的顶层 ReactionOverlay 容器（只读）。</summary>
        public RectTransform OverlayRect => _overlayRect;

        /// <summary>
        /// 获取指定元素反应的视觉配置表（全部 10 个非 None 枚举值均返回合法非零参数，None 返回默认值）。
        /// </summary>
        public static ReactionVfxSpec GetStyleSpec(ElementReactionType reactionType)
        {
            switch (reactionType)
            {
                case ElementReactionType.Vaporize:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Vaporize,
                        shapeKind: ReactionVfxShapeKind.SteamRing,
                        primaryColor: VaporizeOrange,
                        secondaryColor: VaporizeMist,
                        baseRadius: 72f,
                        duration: 0.62f,
                        hasShockRing: true,
                        hasRays: false,
                        hasArcs: false,
                        hasRotation: false,
                        rotationSpeedDeg: 0f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.Melt:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Melt,
                        shapeKind: ReactionVfxShapeKind.MoltenStar,
                        primaryColor: MeltFlame,
                        secondaryColor: MeltIce,
                        baseRadius: 76f,
                        duration: 0.66f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 95f,
                        hasBoardShake: true,
                        boardShakeAmplitude: 4.5f,
                        boardShakeDuration: 0.14f,
                        particleCount: 8);

                case ElementReactionType.Superconduct:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Superconduct,
                        shapeKind: ReactionVfxShapeKind.CryoArcStar,
                        primaryColor: SuperconductCryo,
                        secondaryColor: TacticalUiTheme.VioletGlow,
                        baseRadius: 74f,
                        duration: 0.66f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: true,
                        hasRotation: true,
                        rotationSpeedDeg: -130f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 8);

                case ElementReactionType.Overload:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Overload,
                        shapeKind: ReactionVfxShapeKind.OverloadBlast,
                        primaryColor: TacticalUiTheme.BossRed,
                        secondaryColor: OverloadGold,
                        baseRadius: 86f,
                        duration: 0.74f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: true,
                        hasRotation: true,
                        rotationSpeedDeg: 160f,
                        hasBoardShake: true,
                        boardShakeAmplitude: 6.5f,
                        boardShakeDuration: 0.18f,
                        particleCount: 10);

                case ElementReactionType.ElectroCharged:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.ElectroCharged,
                        shapeKind: ReactionVfxShapeKind.ElectroSurge,
                        primaryColor: ElectroViolet,
                        secondaryColor: TacticalUiTheme.CyanGlow,
                        baseRadius: 72f,
                        duration: 0.64f,
                        hasShockRing: true,
                        hasRays: false,
                        hasArcs: true,
                        hasRotation: true,
                        rotationSpeedDeg: 210f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.BloomHydro:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.BloomHydro,
                        shapeKind: ReactionVfxShapeKind.HydroBloom,
                        primaryColor: TacticalUiTheme.EmeraldGlow,
                        secondaryColor: HydroAqua,
                        baseRadius: 74f,
                        duration: 0.68f,
                        hasShockRing: true,
                        hasRays: false,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 115f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.BloomElectro:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.BloomElectro,
                        shapeKind: ReactionVfxShapeKind.ElectroBloom,
                        primaryColor: HyperBloomLime,
                        secondaryColor: TacticalUiTheme.VioletGlow,
                        baseRadius: 76f,
                        duration: 0.68f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: true,
                        hasRotation: true,
                        rotationSpeedDeg: -165f,
                        hasBoardShake: true,
                        boardShakeAmplitude: 4.0f,
                        boardShakeDuration: 0.13f,
                        particleCount: 8);

                case ElementReactionType.Swirl:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Swirl,
                        shapeKind: ReactionVfxShapeKind.AnemoSwirl,
                        primaryColor: AnemoTeal,
                        secondaryColor: AnemoWhite,
                        baseRadius: 82f,
                        duration: 0.66f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 360f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.Crystallize:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Crystallize,
                        shapeKind: ReactionVfxShapeKind.GeoCrystallize,
                        primaryColor: TacticalUiTheme.AmberGlow,
                        secondaryColor: TacticalUiTheme.AmberBright,
                        baseRadius: 72f,
                        duration: 0.68f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 55f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.Freeze:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Freeze,
                        shapeKind: ReactionVfxShapeKind.FrostLock,
                        primaryColor: FreezeCyan,
                        secondaryColor: FreezeWhite,
                        baseRadius: 74f,
                        duration: 0.72f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 32f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 6);

                case ElementReactionType.Burning:
                    return new ReactionVfxSpec(
                        reactionType: ElementReactionType.Burning,
                        shapeKind: ReactionVfxShapeKind.BurningEmber,
                        primaryColor: BurningFlameOrange,
                        secondaryColor: BurningEmberGold,
                        baseRadius: 76f,
                        duration: 0.68f,
                        hasShockRing: true,
                        hasRays: true,
                        hasArcs: false,
                        hasRotation: true,
                        rotationSpeedDeg: 85f,
                        hasBoardShake: false,
                        boardShakeAmplitude: 0f,
                        boardShakeDuration: 0f,
                        particleCount: 9);

                default:
                    return default;
            }
        }

        /// <summary>
        /// 确保顶层 ReactionOverlay 已就绪（挂载于宿主所在顶层 Canvas 下，禁止拦截点击与射线）。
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
                _overlayRect.SetAsLastSibling();
                return _overlayRect;
            }

            Transform existing = overlayParent.Find("ReactionOverlay");
            if (existing != null)
            {
                _overlayRect = existing as RectTransform ?? existing.GetComponent<RectTransform>();
                ConfigureOverlayContainer(_overlayRect, rootCanvas != null);
                _overlayRect.SetAsLastSibling();
                return _overlayRect;
            }

            var overlayGo = new GameObject("ReactionOverlay", typeof(RectTransform), typeof(CanvasGroup));
            overlayGo.transform.SetParent(overlayParent, false);
            _runtimeOverlayObject = overlayGo;
            _overlayRect = overlayGo.GetComponent<RectTransform>();
            ConfigureOverlayContainer(_overlayRect, rootCanvas != null);
            _overlayRect.SetAsLastSibling();
            return _overlayRect;
        }

        /// <summary>
        /// 在受击单位槽位上方非阻塞播放元素反应特效（内部以 unscaledDeltaTime 与倍速联动，不拦截点击且不遮挡血条）。
        /// </summary>
        public void PlayReaction(
            UnitSlotView targetSlot,
            ElementReactionType reactionType,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            PlayReactionInternal(
                targetSlot,
                reactionType,
                isSecondaryRipple: false,
                overlayHost: overlayHost,
                speedMultiplierProvider: speedMultiplierProvider,
                shouldCancel: shouldCancel);
        }

        /// <summary>
        /// 在受扩散/超载/感电等反应波及的副目标槽位上播放精简反应波纹（不触发全屏震动，快速清晰反馈溅射）。
        /// </summary>
        public void PlaySecondaryRipple(
            UnitSlotView targetSlot,
            ElementReactionType reactionType,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            PlayReactionInternal(
                targetSlot,
                reactionType,
                isSecondaryRipple: true,
                overlayHost: overlayHost,
                speedMultiplierProvider: speedMultiplierProvider,
                shouldCancel: shouldCancel);
        }

        /// <summary>
        /// T59 扩散/超载/感电等反应批量同步触发：同帧在全部波及槽位上一次性播完副目标反应波纹。
        /// </summary>
        public int PlayBatchSecondaryRipples(
            IReadOnlyList<UnitSlotView> targetSlots,
            ElementReactionType reactionType,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (targetSlots == null
                || targetSlots.Count == 0
                || reactionType == ElementReactionType.None
                || !ElementReactionTypeUtility.IsDefined(reactionType))
            {
                return 0;
            }

            if (shouldCancel != null && shouldCancel())
            {
                return 0;
            }

            int beforeCount = _activeNodes.Count;
            var seen = new HashSet<UnitSlotView>();
            for (int i = 0; i < targetSlots.Count; i++)
            {
                UnitSlotView slot = targetSlots[i];
                if (slot == null || !seen.Add(slot))
                {
                    continue;
                }

                PlayReactionInternal(
                    slot,
                    reactionType,
                    isSecondaryRipple: true,
                    overlayHost: overlayHost,
                    speedMultiplierProvider: speedMultiplierProvider,
                    shouldCancel: shouldCancel);
            }

            return Math.Max(0, _activeNodes.Count - beforeCount);
        }

        private void PlayReactionInternal(
            UnitSlotView targetSlot,
            ElementReactionType reactionType,
            bool isSecondaryRipple,
            Transform overlayHost,
            Func<float> speedMultiplierProvider,
            Func<bool> shouldCancel)
        {
            if (targetSlot == null
                || reactionType == ElementReactionType.None
                || !ElementReactionTypeUtility.IsDefined(reactionType))
            {
                return;
            }

            if (shouldCancel != null && shouldCancel())
            {
                return;
            }

            ReactionVfxSpec spec = GetStyleSpec(reactionType);
            if (spec.Duration <= 0f || spec.BaseRadius <= 0f)
            {
                return;
            }

            if (isSecondaryRipple)
            {
                spec = new ReactionVfxSpec(
                    reactionType: spec.ReactionType,
                    shapeKind: spec.ShapeKind,
                    primaryColor: spec.PrimaryColor,
                    secondaryColor: spec.SecondaryColor,
                    baseRadius: spec.BaseRadius * SecondaryRippleRadiusScale,
                    duration: Mathf.Max(0.45f, spec.Duration * SecondaryRippleDurationScale),
                    hasShockRing: true,
                    hasRays: false,
                    hasArcs: spec.HasArcs,
                    hasRotation: spec.HasRotation,
                    rotationSpeedDeg: spec.RotationSpeedDeg,
                    hasBoardShake: false,
                    boardShakeAmplitude: 0f,
                    boardShakeDuration: 0f,
                    particleCount: Mathf.Clamp(spec.ParticleCount - 2, 3, 4));
            }

            // 优先使用受击槽位所在的 Canvas，避免 overlayHost 未挂载于 Canvas 层级时特效不可见
            Transform preferredHost = ResolveRootCanvas(targetSlot.transform) != null
                ? targetSlot.transform
                : (overlayHost != null ? overlayHost : targetSlot.transform);
            RectTransform overlay = EnsureOverlay(preferredHost);
            if (overlay == null)
            {
                return;
            }

            if (!TryGetSlotLocalCenter(targetSlot, overlay, out Vector2 centerLocal))
            {
                return;
            }

            // 略微上移中心点，避开槽位底部的血条与护盾条
            centerLocal.y += CenterVerticalBias;

            ActiveReactionNode node = SpawnNode(overlay, spec, centerLocal, speedMultiplierProvider, shouldCancel);
            _activeNodes.Add(node);
            ApplyFrame(node, 0f);
        }

        /// <summary>
        /// 立即清空场上全部活跃的元素反应特效节点（用于跳过战斗、切页、重置与禁用清理）。
        /// </summary>
        public void ClearAll()
        {
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveReactionNode node = _activeNodes[i];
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

        private void Update()
        {
            if (_activeNodes.Count == 0)
            {
                return;
            }

            float rawDt = Time.unscaledDeltaTime;
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveReactionNode node = _activeNodes[i];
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
                node.Elapsed += rawDt * speed;

                float duration = Mathf.Max(0.05f, node.Spec.Duration);
                float u = Mathf.Clamp01(node.Elapsed / duration);
                ApplyFrame(node, u);

                if (u >= 1f)
                {
                    DestroyNodeAt(i);
                }
            }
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

        private ActiveReactionNode SpawnNode(
            RectTransform overlay,
            ReactionVfxSpec spec,
            Vector2 centerLocal,
            Func<float> speedMultiplierProvider,
            Func<bool> shouldCancel)
        {
            var rootGo = new GameObject($"ReactionVfx_{spec.ReactionType}", typeof(RectTransform));
            rootGo.transform.SetParent(overlay, false);
            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.anchoredPosition = centerLocal;
            rootRect.sizeDelta = Vector2.zero;
            rootRect.localScale = Vector3.one;

            var node = new ActiveReactionNode
            {
                Root = rootGo,
                RootRect = rootRect,
                Spec = spec,
                SpeedMultiplierProvider = speedMultiplierProvider,
                ShouldCancel = shouldCancel,
                Elapsed = 0f,
                Destroyed = false
            };

            float diameter = spec.BaseRadius * 2f;

            // 1. 冲击环（软圆环）
            if (spec.HasShockRing)
            {
                Image ring = CreateVfxImage(
                    "ShockRing",
                    rootRect,
                    GetOrCreateSoftRingSprite(),
                    spec.PrimaryColor,
                    new Vector2(diameter, diameter));
                node.RingRect = ring.rectTransform;
                node.RingImage = ring;

                // 蒸发/超载/感电/扩散/燃烧附加第二层互补色内环，强化层次感
                if (spec.ShapeKind == ReactionVfxShapeKind.SteamRing
                    || spec.ShapeKind == ReactionVfxShapeKind.OverloadBlast
                    || spec.ShapeKind == ReactionVfxShapeKind.ElectroSurge
                    || spec.ShapeKind == ReactionVfxShapeKind.AnemoSwirl
                    || spec.ShapeKind == ReactionVfxShapeKind.BurningEmber)
                {
                    Image innerRing = CreateVfxImage(
                        "SecondaryRing",
                        rootRect,
                        GetOrCreateSoftRingSprite(),
                        spec.SecondaryColor,
                        new Vector2(diameter * 0.72f, diameter * 0.72f));
                    node.SecondaryRingRect = innerRing.rectTransform;
                    node.SecondaryRingImage = innerRing;
                }
            }

            // 2. 中心核心星芒 / 冰晶 / 结晶徽印
            if (spec.HasRays)
            {
                float coreSize = spec.ShapeKind == ReactionVfxShapeKind.OverloadBlast
                    ? diameter * 0.92f
                    : diameter * 0.78f;
                Color coreColor = spec.ShapeKind == ReactionVfxShapeKind.FrostLock
                    ? spec.SecondaryColor
                    : spec.PrimaryColor;
                Image core = CreateVfxImage(
                    "CoreStarburst",
                    rootRect,
                    GetOrCreateStarburstSprite(),
                    coreColor,
                    new Vector2(coreSize, coreSize));
                node.CoreRect = core.rectTransform;
                node.CoreImage = core;
            }

            // 3. 按反应形态装配差异化环绕/辐射子元素件
            SpawnOrbitalsForSpec(node, spec);
            return node;
        }

        private static void SpawnOrbitalsForSpec(ActiveReactionNode node, ReactionVfxSpec spec)
        {
            int count = Mathf.Max(1, spec.ParticleCount);
            float stepDeg = 360f / count;

            for (int i = 0; i < count; i++)
            {
                float angleDeg = i * stepDeg;
                Sprite sprite;
                Vector2 size;
                float startRadiusRatio;
                float endRadiusRatio;
                float selfSpin = 0f;
                bool useSecondary;
                Color? colorOverride = null;

                switch (spec.ShapeKind)
                {
                    case ReactionVfxShapeKind.SteamRing:
                        // 蒸发：轻盈水汽菱片向上外散
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(18f, 28f);
                        startRadiusRatio = 0.25f;
                        endRadiusRatio = 1.12f;
                        angleDeg = 35f + (i * (110f / Mathf.Max(1, count - 1)));
                        useSecondary = (i % 2 == 0);
                        break;

                    case ReactionVfxShapeKind.MoltenStar:
                        // 融化：冰火交错菱晶爆裂外飞
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(16f, 34f);
                        startRadiusRatio = 0.20f;
                        endRadiusRatio = 1.24f;
                        useSecondary = (i % 2 == 1);
                        break;

                    case ReactionVfxShapeKind.CryoArcStar:
                        // 超导：交错折线电弧 + 冰晶碎芒
                        bool isArc = (i % 2 == 0);
                        sprite = isArc ? GetOrCreateLightningArcSprite() : GetOrCreatePetalDiamondSprite();
                        size = isArc ? new Vector2(46f, 20f) : new Vector2(14f, 26f);
                        startRadiusRatio = 0.30f;
                        endRadiusRatio = 1.15f;
                        useSecondary = isArc;
                        break;

                    case ReactionVfxShapeKind.OverloadBlast:
                        // 超载：高压电弧与爆裂射线交织扩张
                        bool overloadArc = (i % 2 == 1);
                        sprite = overloadArc ? GetOrCreateLightningArcSprite() : GetOrCreatePetalDiamondSprite();
                        size = overloadArc ? new Vector2(54f, 24f) : new Vector2(18f, 38f);
                        startRadiusRatio = 0.22f;
                        endRadiusRatio = 1.38f;
                        useSecondary = overloadArc;
                        break;

                    case ReactionVfxShapeKind.ElectroSurge:
                        // 感电：多段折线电弧环绕跳跃
                        sprite = GetOrCreateLightningArcSprite();
                        size = new Vector2(52f, 22f);
                        startRadiusRatio = 0.35f;
                        endRadiusRatio = 0.96f;
                        selfSpin = 65f;
                        useSecondary = (i % 2 == 1);
                        break;

                    case ReactionVfxShapeKind.HydroBloom:
                        // 绽放（水）：六瓣翠水花瓣旋转盛开
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(22f, 36f);
                        startRadiusRatio = 0.16f;
                        endRadiusRatio = 1.08f;
                        selfSpin = 45f;
                        useSecondary = (i % 2 == 1);
                        break;

                    case ReactionVfxShapeKind.ElectroBloom:
                        // 绽放（雷）：草系花瓣与紫电折线螺旋交错
                        bool electroArc = (i % 2 == 1);
                        sprite = electroArc ? GetOrCreateLightningArcSprite() : GetOrCreatePetalDiamondSprite();
                        size = electroArc ? new Vector2(48f, 20f) : new Vector2(20f, 34f);
                        startRadiusRatio = 0.20f;
                        endRadiusRatio = 1.18f;
                        selfSpin = electroArc ? -90f : 40f;
                        useSecondary = electroArc;
                        break;

                    case ReactionVfxShapeKind.AnemoSwirl:
                        // 扩散：高速旋切的加粗风切弯弧
                        sprite = GetOrCreateWindSlashSprite();
                        size = new Vector2(68f, 68f);
                        startRadiusRatio = 0.28f;
                        endRadiusRatio = 1.24f;
                        selfSpin = 200f;
                        useSecondary = (i % 2 == 1);
                        break;

                    case ReactionVfxShapeKind.GeoCrystallize:
                        // 结晶：金色晶棱从外侧向中心聚拢定型，形成护盾感
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(18f, 30f);
                        startRadiusRatio = 1.12f;
                        endRadiusRatio = 0.56f;
                        useSecondary = (i % 2 == 1);
                        break;

                    case ReactionVfxShapeKind.FrostLock:
                        // 冻结：六向冰晶先向内凝结锁死，再清脆消散
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(16f, 32f);
                        startRadiusRatio = 1.06f;
                        endRadiusRatio = 0.48f;
                        useSecondary = (i % 2 == 0);
                        break;

                    case ReactionVfxShapeKind.BurningEmber:
                        // 燃烧：炽橙红与灼金余烬外绽，夹杂少量翠绿草元素火花
                        sprite = GetOrCreatePetalDiamondSprite();
                        bool isDendroSpark = (i % 4 == 3);
                        size = isDendroSpark ? new Vector2(14f, 24f) : new Vector2(18f, 34f);
                        startRadiusRatio = 0.22f;
                        endRadiusRatio = isDendroSpark ? 1.26f : 1.16f;
                        selfSpin = isDendroSpark ? 70f : 35f;
                        useSecondary = !isDendroSpark && (i % 2 == 1);
                        if (isDendroSpark)
                        {
                            colorOverride = BurningDendroSpark;
                        }
                        break;

                    default:
                        sprite = GetOrCreatePetalDiamondSprite();
                        size = new Vector2(18f, 28f);
                        startRadiusRatio = 0.25f;
                        endRadiusRatio = 1.0f;
                        useSecondary = false;
                        break;
                }

                Color tint = colorOverride ?? (useSecondary ? spec.SecondaryColor : spec.PrimaryColor);
                Image img = CreateVfxImage($"Orbital_{i}", node.RootRect, sprite, tint, size);
                node.Orbitals.Add(new OrbitalElement
                {
                    Rect = img.rectTransform,
                    Image = img,
                    BaseAngleDeg = angleDeg,
                    StartRadiusRatio = startRadiusRatio,
                    EndRadiusRatio = endRadiusRatio,
                    BaseScale = 1f,
                    SelfSpinDeg = selfSpin,
                    UseSecondaryColor = useSecondary,
                    ColorOverride = colorOverride
                });
            }
        }

        private static void ApplyFrame(ActiveReactionNode node, float u)
        {
            if (node == null || node.Destroyed || node.RootRect == null)
            {
                return;
            }

            ReactionVfxSpec spec = node.Spec;
            float easeOut = 1f - ((1f - u) * (1f - u));
            float fadeIn = Mathf.Clamp01(0.55f + (u / 0.08f));
            float fadeOut = 1f - Mathf.Clamp01((u - 0.58f) / 0.42f);
            float envelopeAlpha = fadeIn * fadeOut;

            // 整体旋转（扩散/感电/绽放/超载等）
            if (spec.HasRotation)
            {
                float rotDeg = spec.RotationSpeedDeg * (u * spec.Duration);
                node.RootRect.localRotation = Quaternion.Euler(0f, 0f, rotDeg);
            }

            // 1. 主冲击环
            if (node.RingRect != null && node.RingImage != null)
            {
                float ringScale = spec.ShapeKind == ReactionVfxShapeKind.GeoCrystallize
                    ? Mathf.Lerp(1.24f, 0.78f, easeOut)
                    : Mathf.Lerp(0.42f, 1.56f, easeOut);
                node.RingRect.localScale = new Vector3(ringScale, ringScale, 1f);
                float ringFadeOut = 1f - Mathf.Clamp01((u - 0.50f) / 0.50f);
                SetImageAlpha(node.RingImage, spec.PrimaryColor.a * fadeIn * ringFadeOut);
            }

            // 2. 次冲击环
            if (node.SecondaryRingRect != null && node.SecondaryRingImage != null)
            {
                float delayU = Mathf.Clamp01((u - 0.06f) / 0.94f);
                float easeDelay = 1f - ((1f - delayU) * (1f - delayU));
                float innerScale = Mathf.Lerp(0.34f, 1.38f, easeDelay);
                node.SecondaryRingRect.localScale = new Vector3(innerScale, innerScale, 1f);
                float innerFadeOut = 1f - Mathf.Clamp01((delayU - 0.48f) / 0.52f);
                SetImageAlpha(node.SecondaryRingImage, spec.SecondaryColor.a * innerFadeOut * 0.95f);
            }

            // 3. 中心星芒 / 冰晶核心
            if (node.CoreRect != null && node.CoreImage != null)
            {
                float coreScale;
                float coreAlpha;
                if (spec.ShapeKind == ReactionVfxShapeKind.FrostLock)
                {
                    // 冻结核心快速凝结并短暂保持晶格形态
                    coreScale = u < 0.35f
                        ? Mathf.Lerp(1.35f, 0.92f, u / 0.35f)
                        : Mathf.Lerp(0.92f, 1.05f, (u - 0.35f) / 0.65f);
                    coreAlpha = (u < 0.60f ? 1f : 1f - ((u - 0.60f) / 0.40f)) * spec.SecondaryColor.a;
                }
                else
                {
                    coreScale = Mathf.Lerp(0.45f, 1.28f, easeOut);
                    coreAlpha = envelopeAlpha * spec.PrimaryColor.a;
                }

                node.CoreRect.localScale = new Vector3(coreScale, coreScale, 1f);
                node.CoreRect.localRotation = Quaternion.Euler(0f, 0f, -u * 65f);
                SetImageAlpha(node.CoreImage, coreAlpha);
            }

            // 4. 环绕/辐射元素件
            for (int i = 0; i < node.Orbitals.Count; i++)
            {
                OrbitalElement item = node.Orbitals[i];
                if (item.Rect == null || item.Image == null)
                {
                    continue;
                }

                float rad = item.BaseAngleDeg * Mathf.Deg2Rad;
                float radius = spec.BaseRadius * Mathf.Lerp(item.StartRadiusRatio, item.EndRadiusRatio, easeOut);
                item.Rect.anchoredPosition = new Vector2(Mathf.Cos(rad) * radius, Mathf.Sin(rad) * radius);

                float itemAngle = item.BaseAngleDeg - 90f + (item.SelfSpinDeg * u);
                item.Rect.localRotation = Quaternion.Euler(0f, 0f, itemAngle);

                float pulseScale = item.BaseScale * Mathf.Lerp(0.72f, 1.15f, Mathf.Sin(u * Mathf.PI));
                // 感电/超载电弧增加高频闪烁感
                float flicker = 1f;
                if (spec.HasArcs && (i % 2 == 1 || spec.ShapeKind == ReactionVfxShapeKind.ElectroSurge))
                {
                    flicker = 0.68f + 0.32f * Mathf.Abs(Mathf.Sin((u * 26f) + i));
                }

                item.Rect.localScale = new Vector3(pulseScale, pulseScale, 1f);
                Color baseColor = item.ColorOverride ?? (item.UseSecondaryColor ? spec.SecondaryColor : spec.PrimaryColor);
                SetImageAlpha(item.Image, baseColor.a * envelopeAlpha * flicker);
            }
        }

        private void DestroyNodeAt(int index)
        {
            if (index < 0 || index >= _activeNodes.Count)
            {
                return;
            }

            ActiveReactionNode node = _activeNodes[index];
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
                overlayCanvas.sortingOrder = ReactionOverlaySortingOrder;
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
        /// 1. 软圆环（64x64 空心柔光环，中心透明不遮挡角色与血条）。
        /// </summary>
        private static Sprite GetOrCreateSoftRingSprite()
        {
            if (_cachedSoftRingSprite != null)
            {
                return _cachedSoftRingSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ReactionVfx_SoftRing_64",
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
                    float band = Mathf.Abs(r - 0.76f);
                    float alpha = Mathf.Exp(-band * band * 24f);
                    if (r > 0.98f)
                    {
                        alpha *= Mathf.Clamp01((1f - r) / 0.02f);
                    }

                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedSoftRingSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedSoftRingSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedSoftRingSprite;
        }

        /// <summary>
        /// 2. 星芒 / 冰晶（64x64 六向尖锐星芒 + 柔和核心光晕）。
        /// </summary>
        private static Sprite GetOrCreateStarburstSprite()
        {
            if (_cachedStarburstSprite != null)
            {
                return _cachedStarburstSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ReactionVfx_Starburst_64",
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
                    float spike = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 3f)), 5f);
                    float rayMask = Mathf.Clamp01(1f - r / (0.28f + 0.68f * spike));
                    float coreGlow = Mathf.Exp(-r * r * 14f) * 0.65f;
                    float alpha = Mathf.Clamp01(Mathf.Max(rayMask * 0.92f, coreGlow));
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedStarburstSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedStarburstSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedStarburstSprite;
        }

        /// <summary>
        /// 3. 花瓣菱片（48x48 细长发光菱片，兼用于花瓣、冰棱、晶屑与蒸汽微粒）。
        /// </summary>
        private static Sprite GetOrCreatePetalDiamondSprite()
        {
            if (_cachedPetalDiamondSprite != null)
            {
                return _cachedPetalDiamondSprite;
            }

            const int size = 48;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ReactionVfx_PetalDiamond_48",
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
                    // 纵向修长菱形 SDF：|u|/0.48 + |v|/0.92 <= 1
                    float diamond = (Mathf.Abs(u) / 0.48f) + (Mathf.Abs(v) / 0.92f);
                    float alpha = Mathf.Clamp01((1f - diamond) / 0.28f);
                    alpha = Mathf.Pow(alpha, 0.85f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedPetalDiamondSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedPetalDiamondSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedPetalDiamondSprite;
        }

        /// <summary>
        /// 4. 折线电弧（64x32 多段锯齿高亮电弧）。
        /// </summary>
        private static Sprite GetOrCreateLightningArcSprite()
        {
            if (_cachedLightningArcSprite != null)
            {
                return _cachedLightningArcSprite;
            }

            const int width = 64;
            const int height = 32;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "ReactionVfx_LightningArc_64x32",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Vector2[] points =
            {
                new Vector2(0.06f, 0.50f),
                new Vector2(0.28f, 0.24f),
                new Vector2(0.46f, 0.72f),
                new Vector2(0.68f, 0.30f),
                new Vector2(0.94f, 0.52f)
            };

            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    var p = new Vector2(u, v);
                    float minDist = float.MaxValue;
                    for (int s = 0; s < points.Length - 1; s++)
                    {
                        float d = DistanceToSegment(p, points[s], points[s + 1]);
                        if (d < minDist)
                        {
                            minDist = d;
                        }
                    }

                    float core = Mathf.Exp(-(minDist * minDist) / 0.0052f);
                    float edgeFade = Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.10f);
                    float alpha = Mathf.Clamp01(core * edgeFade);
                    pixels[(y * width) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedLightningArcSprite = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
            _cachedLightningArcSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedLightningArcSprite;
        }

        /// <summary>
        /// 5. 风切弧（64x64 弯月风刃，用于扩散高速旋转）。
        /// </summary>
        private static Sprite GetOrCreateWindSlashSprite()
        {
            if (_cachedWindSlashSprite != null)
            {
                return _cachedWindSlashSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ReactionVfx_WindSlash_64",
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
                    float angle = Mathf.Atan2(v, u); // -PI..PI
                    // 取右上半弧（angle in [-0.25, 1.85]），加粗中段、两头尖锐收尾
                    float arcCenter = 0.80f;
                    float arcHalfSpan = 1.15f;
                    float angDist = Mathf.Abs(angle - arcCenter);
                    float taper = Mathf.Clamp01(1f - (angDist / arcHalfSpan));
                    float bandWidth = 0.08f + 0.19f * taper;
                    float radialDist = Mathf.Abs(r - 0.70f);
                    float radialMask = Mathf.Clamp01(1f - (radialDist / bandWidth));
                    float alpha = Mathf.Clamp01(Mathf.Pow(radialMask, 0.6f) * Mathf.Pow(taper, 0.55f));
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedWindSlashSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _cachedWindSlashSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedWindSlashSprite;
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq <= 0.000001f)
            {
                return Vector2.Distance(p, a);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 proj = a + (ab * t);
            return Vector2.Distance(p, proj);
        }
    }
}
