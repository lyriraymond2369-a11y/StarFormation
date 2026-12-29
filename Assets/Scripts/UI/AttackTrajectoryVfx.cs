using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 攻击轨迹视觉档位（按攻击方与攻击类型区分配色、粗细与飞行时长）。
    /// </summary>
    public enum AttackTrajectoryStyle
    {
        PlayerBasic = 0,
        EnemyAttack = 1,
        UltimateOrAssist = 2
    }

    /// <summary>
    /// 单档位轨迹样式参数（配色、尺寸、拖尾占比与基础飞行时长）。
    /// </summary>
    public readonly struct AttackTrajectoryStyleSpec
    {
        public readonly Color OuterBeamColor;
        public readonly Color CoreBeamColor;
        public readonly Color ArrowHeadColor;
        public readonly Color PulseColor;
        public readonly float OuterThickness;
        public readonly float CoreThickness;
        public readonly float ArrowHeadWidth;
        public readonly float ArrowHeadHeight;
        public readonly float PulseSize;
        public readonly float TrailLengthRatio;
        public readonly float FlightDuration;
        public readonly float ImpactFadeDuration;

        public AttackTrajectoryStyleSpec(
            Color outerBeamColor,
            Color coreBeamColor,
            Color arrowHeadColor,
            Color pulseColor,
            float outerThickness,
            float coreThickness,
            float arrowHeadWidth,
            float arrowHeadHeight,
            float pulseSize,
            float trailLengthRatio,
            float flightDuration,
            float impactFadeDuration)
        {
            OuterBeamColor = outerBeamColor;
            CoreBeamColor = coreBeamColor;
            ArrowHeadColor = arrowHeadColor;
            PulseColor = pulseColor;
            OuterThickness = outerThickness;
            CoreThickness = coreThickness;
            ArrowHeadWidth = arrowHeadWidth;
            ArrowHeadHeight = arrowHeadHeight;
            PulseSize = pulseSize;
            TrailLengthRatio = trailLengthRatio;
            FlightDuration = flightDuration;
            ImpactFadeDuration = impactFadeDuration;
        }
    }

    /// <summary>
    /// T25 战斗回放攻击箭头 / 轨迹 VFX 独立薄壳组件：
    /// 1. 运行时自动在 MainBattleView / 顶层 Canvas 上创建独立的 TrajectoryOverlay（raycastTarget = false），无需改动场景；
    /// 2. 全部箭头与光束采用程序化 Texture2D + Image / RectTransform 旋转与缩放绘制，严禁使用 U+25B6 符号；
    /// 3. 按我方普攻（青/白细光束）、敌方攻击（红/橙细光束）、大招/连携（琥珀金加粗光束）区分表现；
    /// 4. 命中瞬间立刻结束等待以触发受击反馈，残影与命中闪光非阻塞淡出；支持 ClearAll() 瞬间清空。
    /// </summary>
    public sealed class AttackTrajectoryVfx : MonoBehaviour
    {
        private sealed class ActiveTrajectoryNode
        {
            public GameObject Root;
            public RectTransform OuterBeamRect;
            public Image OuterBeamImage;
            public RectTransform CoreBeamRect;
            public Image CoreBeamImage;
            public RectTransform ArrowHeadRect;
            public Image ArrowHeadImage;
            public RectTransform LaunchPulseRect;
            public Image LaunchPulseImage;
            public RectTransform ImpactPulseRect;
            public Image ImpactPulseImage;
            public AttackTrajectoryStyleSpec Spec;
            public Vector2 StartLocal;
            public Vector2 EndLocal;
            public float AngleDeg;
            public bool IsFadingOut;
            public float FadeElapsed;
            public float FadeDuration;
            public bool Destroyed;
        }

        private static readonly Color PlayerCoreColor = new Color(0.920f, 0.980f, 1.000f, 1.0f);
        private static readonly Color EnemyCoreColor = new Color(1.000f, 0.580f, 0.240f, 1.0f);
        private static readonly Color EnemyArrowColor = new Color(1.000f, 0.420f, 0.280f, 1.0f);
        private static readonly Color UltimateCoreColor = new Color(1.000f, 0.945f, 0.720f, 1.0f);

        private static Sprite _cachedBeamSprite;
        private static Sprite _cachedArrowHeadSprite;
        private static Sprite _cachedPulseDiamondSprite;

        private readonly List<ActiveTrajectoryNode> _activeNodes = new List<ActiveTrajectoryNode>();
        private RectTransform _overlayRect;
        private GameObject _runtimeOverlayObject;
        private float _lastSpeedMultiplier = 1f;

        /// <summary>当前场上存活的轨迹节点数量（含飞行中与命中淡出中）。</summary>
        public int ActiveNodeCount => _activeNodes.Count;

        /// <summary>运行时创建的顶层轨迹覆盖层容器（只读）。</summary>
        public RectTransform OverlayRect => _overlayRect;

        /// <summary>
        /// 获取指定攻击档位的配色、尺寸与飞行时长规范。
        /// </summary>
        public static AttackTrajectoryStyleSpec GetStyleSpec(AttackTrajectoryStyle style)
        {
            switch (style)
            {
                case AttackTrajectoryStyle.EnemyAttack:
                    return new AttackTrajectoryStyleSpec(
                        outerBeamColor: new Color(TacticalUiTheme.BossRed.r, TacticalUiTheme.BossRed.g, TacticalUiTheme.BossRed.b, 0.92f),
                        coreBeamColor: EnemyCoreColor,
                        arrowHeadColor: EnemyArrowColor,
                        pulseColor: TacticalUiTheme.BossRed,
                        outerThickness: 8f,
                        coreThickness: 3.2f,
                        arrowHeadWidth: 22f,
                        arrowHeadHeight: 16f,
                        pulseSize: 24f,
                        trailLengthRatio: 0.56f,
                        flightDuration: 0.35f,
                        impactFadeDuration: 0.24f);

                case AttackTrajectoryStyle.UltimateOrAssist:
                    return new AttackTrajectoryStyleSpec(
                        outerBeamColor: new Color(TacticalUiTheme.AmberGlow.r, TacticalUiTheme.AmberGlow.g, TacticalUiTheme.AmberGlow.b, 0.96f),
                        coreBeamColor: UltimateCoreColor,
                        arrowHeadColor: TacticalUiTheme.AmberBright,
                        pulseColor: TacticalUiTheme.AmberBright,
                        outerThickness: 14f,
                        coreThickness: 6.0f,
                        arrowHeadWidth: 30f,
                        arrowHeadHeight: 22f,
                        pulseSize: 36f,
                        trailLengthRatio: 0.72f,
                        flightDuration: 0.46f,
                        impactFadeDuration: 0.32f);

                default: // PlayerBasic
                    return new AttackTrajectoryStyleSpec(
                        outerBeamColor: new Color(TacticalUiTheme.CyanGlow.r, TacticalUiTheme.CyanGlow.g, TacticalUiTheme.CyanGlow.b, 0.90f),
                        coreBeamColor: PlayerCoreColor,
                        arrowHeadColor: TacticalUiTheme.CyanGlow,
                        pulseColor: TacticalUiTheme.CyanGlow,
                        outerThickness: 8f,
                        coreThickness: 3.2f,
                        arrowHeadWidth: 22f,
                        arrowHeadHeight: 16f,
                        pulseSize: 24f,
                        trailLengthRatio: 0.56f,
                        flightDuration: 0.34f,
                        impactFadeDuration: 0.24f);
            }
        }

        /// <summary>
        /// 确保顶层 TrajectoryOverlay 已就绪（挂载于宿主所在顶层 Canvas 下，禁止拦截射线）。
        /// </summary>
        public RectTransform EnsureOverlay(Transform hostRoot)
        {
            if (_overlayRect != null)
            {
                _overlayRect.SetAsLastSibling();
                return _overlayRect;
            }

            Transform resolvedHost = hostRoot != null ? hostRoot : transform;
            Canvas parentCanvas = resolvedHost != null ? resolvedHost.GetComponentInParent<Canvas>() : null;
            Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            Transform overlayParent = rootCanvas != null ? rootCanvas.transform : resolvedHost;

            if (overlayParent == null)
            {
                return null;
            }

            Transform existing = overlayParent.Find("TrajectoryOverlay");
            if (existing != null)
            {
                _overlayRect = existing as RectTransform ?? existing.GetComponent<RectTransform>();
                ConfigureOverlayContainer(_overlayRect);
                _overlayRect.SetAsLastSibling();
                return _overlayRect;
            }

            var overlayGo = new GameObject("TrajectoryOverlay", typeof(RectTransform), typeof(CanvasGroup));
            overlayGo.transform.SetParent(overlayParent, false);
            _runtimeOverlayObject = overlayGo;
            _overlayRect = overlayGo.GetComponent<RectTransform>();
            ConfigureOverlayContainer(_overlayRect);
            _overlayRect.SetAsLastSibling();
            return _overlayRect;
        }

        /// <summary>
        /// 从攻击者槽位发射一条 Tactical 光束/箭头轨迹飞向受击者槽位；
        /// 协程在光束抵达命中瞬间立即返回，以便调用方精准触发扣血、飘字、闪白与微震。
        /// 飞行过程使用 unscaledDeltaTime 并受当前倍速与跳过/取消回调控制。
        /// </summary>
        public IEnumerator PlayTrajectoryRoutine(
            UnitSlotView attackerSlot,
            UnitSlotView targetSlot,
            AttackTrajectoryStyle style,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (attackerSlot == null || targetSlot == null || ReferenceEquals(attackerSlot, targetSlot))
            {
                yield break;
            }

            if (shouldCancel != null && shouldCancel())
            {
                yield break;
            }

            RectTransform overlay = EnsureOverlay(overlayHost != null ? overlayHost : attackerSlot.transform);
            if (overlay == null)
            {
                yield break;
            }

            if (!TryGetSlotLocalCenter(attackerSlot, overlay, out Vector2 startLocal)
                || !TryGetSlotLocalCenter(targetSlot, overlay, out Vector2 endLocal))
            {
                yield break;
            }

            Vector2 delta = endLocal - startLocal;
            float distance = delta.magnitude;
            if (distance < 1f)
            {
                yield break;
            }

            AttackTrajectoryStyleSpec spec = GetStyleSpec(style);
            float angleDeg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            ActiveTrajectoryNode node = SpawnNode(overlay, spec, startLocal, endLocal, angleDeg);
            _activeNodes.Add(node);

            float elapsed = 0f;
            float duration = Mathf.Max(0.05f, spec.FlightDuration);

            // 初始帧渲染起手闪光与起点光束
            ApplyFlightFrame(node, 0f);

            while (!node.Destroyed && elapsed < duration)
            {
                if (shouldCancel != null && shouldCancel())
                {
                    DestroyNode(node);
                    yield break;
                }

                float speed = speedMultiplierProvider != null
                    ? Mathf.Max(1f, speedMultiplierProvider())
                    : 1f;
                _lastSpeedMultiplier = speed;

                elapsed += Time.unscaledDeltaTime * speed;
                float u = Mathf.Clamp01(elapsed / duration);
                ApplyFlightFrame(node, u);

                if (u >= 1f)
                {
                    break;
                }

                yield return null;
            }

            if (node.Destroyed)
            {
                yield break;
            }

            if (shouldCancel != null && shouldCancel())
            {
                DestroyNode(node);
                yield break;
            }

            // 抵达命中瞬间：切换为非阻塞淡出态（展开命中菱形闪光）并立刻返回，让受击反馈零延迟触发
            BeginImpactFadeOut(node);
        }

        /// <summary>
        /// T59 群攻多箭头同步发射协程：
        /// 从施法者槽位同时拉出指向全部目标的多条光束/箭头并同步飞行、同帧抵达命中，
        /// 抵达瞬间全部切为非阻塞淡出态并立刻返回，由调用方同帧触发全部目标的扣血、飘字、闪白与微震。
        /// </summary>
        public IEnumerator PlayBatchTrajectoriesRoutine(
            UnitSlotView attackerSlot,
            IReadOnlyList<UnitSlotView> targetSlots,
            AttackTrajectoryStyle style,
            Transform overlayHost = null,
            Func<float> speedMultiplierProvider = null,
            Func<bool> shouldCancel = null)
        {
            if (attackerSlot == null || targetSlots == null || targetSlots.Count == 0)
            {
                yield break;
            }

            if (shouldCancel != null && shouldCancel())
            {
                yield break;
            }

            RectTransform overlay = EnsureOverlay(overlayHost != null ? overlayHost : attackerSlot.transform);
            if (overlay == null)
            {
                yield break;
            }

            if (!TryGetSlotLocalCenter(attackerSlot, overlay, out Vector2 startLocal))
            {
                yield break;
            }

            AttackTrajectoryStyleSpec spec = GetStyleSpec(style);
            var batchNodes = new List<ActiveTrajectoryNode>(targetSlots.Count);
            var seenTargets = new HashSet<UnitSlotView>();

            for (int i = 0; i < targetSlots.Count; i++)
            {
                UnitSlotView targetSlot = targetSlots[i];
                if (targetSlot == null
                    || ReferenceEquals(attackerSlot, targetSlot)
                    || !seenTargets.Add(targetSlot))
                {
                    continue;
                }

                if (!TryGetSlotLocalCenter(targetSlot, overlay, out Vector2 endLocal))
                {
                    continue;
                }

                Vector2 delta = endLocal - startLocal;
                if (delta.magnitude < 1f)
                {
                    continue;
                }

                float angleDeg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
                ActiveTrajectoryNode node = SpawnNode(overlay, spec, startLocal, endLocal, angleDeg);
                _activeNodes.Add(node);
                batchNodes.Add(node);
                ApplyFlightFrame(node, 0f);
            }

            if (batchNodes.Count == 0)
            {
                yield break;
            }

            float elapsed = 0f;
            float duration = Mathf.Max(0.05f, spec.FlightDuration);

            while (elapsed < duration)
            {
                if (shouldCancel != null && shouldCancel())
                {
                    for (int i = 0; i < batchNodes.Count; i++)
                    {
                        DestroyNode(batchNodes[i]);
                    }

                    yield break;
                }

                bool anyAlive = false;
                for (int i = 0; i < batchNodes.Count; i++)
                {
                    if (!batchNodes[i].Destroyed)
                    {
                        anyAlive = true;
                        break;
                    }
                }

                if (!anyAlive)
                {
                    yield break;
                }

                float speed = speedMultiplierProvider != null
                    ? Mathf.Max(1f, speedMultiplierProvider())
                    : 1f;
                _lastSpeedMultiplier = speed;

                elapsed += Time.unscaledDeltaTime * speed;
                float u = Mathf.Clamp01(elapsed / duration);
                for (int i = 0; i < batchNodes.Count; i++)
                {
                    ApplyFlightFrame(batchNodes[i], u);
                }

                if (u >= 1f)
                {
                    break;
                }

                yield return null;
            }

            if (shouldCancel != null && shouldCancel())
            {
                for (int i = 0; i < batchNodes.Count; i++)
                {
                    DestroyNode(batchNodes[i]);
                }

                yield break;
            }

            // 全部箭头同帧命中并统一切换为非阻塞淡出态
            for (int i = 0; i < batchNodes.Count; i++)
            {
                BeginImpactFadeOut(batchNodes[i]);
            }
        }

        /// <summary>
        /// 立即清空场上所有残留轨迹节点（用于跳过战斗、切页与禁用清理）。
        /// </summary>
        public void ClearAll()
        {
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveTrajectoryNode node = _activeNodes[i];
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

            float dt = Time.unscaledDeltaTime * Mathf.Max(1f, _lastSpeedMultiplier);
            for (int i = _activeNodes.Count - 1; i >= 0; i--)
            {
                ActiveTrajectoryNode node = _activeNodes[i];
                if (node == null || node.Destroyed || node.Root == null)
                {
                    _activeNodes.RemoveAt(i);
                    continue;
                }

                if (!node.IsFadingOut)
                {
                    continue;
                }

                node.FadeElapsed += dt;
                float progress = Mathf.Clamp01(node.FadeElapsed / Mathf.Max(0.02f, node.FadeDuration));
                float alpha = 1f - progress;

                SetImageAlpha(node.OuterBeamImage, node.Spec.OuterBeamColor.a * alpha * 0.85f);
                SetImageAlpha(node.CoreBeamImage, node.Spec.CoreBeamColor.a * alpha);
                SetImageAlpha(node.ArrowHeadImage, node.Spec.ArrowHeadColor.a * alpha);

                if (node.ImpactPulseRect != null && node.ImpactPulseImage != null)
                {
                    float scale = Mathf.Lerp(0.85f, 1.75f, progress);
                    node.ImpactPulseRect.localScale = new Vector3(scale, scale, 1f);
                    SetImageAlpha(node.ImpactPulseImage, node.Spec.PulseColor.a * alpha);
                }

                if (progress >= 1f)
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

        private static void ConfigureOverlayContainer(RectTransform rect)
        {
            if (rect == null)
            {
                return;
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

            cg.interactable = false;
            cg.blocksRaycasts = false;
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

        private ActiveTrajectoryNode SpawnNode(
            RectTransform overlay,
            AttackTrajectoryStyleSpec spec,
            Vector2 startLocal,
            Vector2 endLocal,
            float angleDeg)
        {
            var rootGo = new GameObject("AttackTrajectoryNode", typeof(RectTransform));
            rootGo.transform.SetParent(overlay, false);
            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.anchoredPosition = Vector2.zero;
            rootRect.sizeDelta = Vector2.zero;
            rootRect.localScale = Vector3.one;

            Quaternion beamRotation = Quaternion.Euler(0f, 0f, angleDeg);
            Sprite beamSprite = GetOrCreateBeamSprite();
            Sprite arrowSprite = GetOrCreateArrowHeadSprite();
            Sprite pulseSprite = GetOrCreatePulseDiamondSprite();

            Image launchPulse = CreateTrajectoryImage(
                "LaunchPulse",
                rootRect,
                pulseSprite,
                spec.PulseColor,
                new Vector2(spec.PulseSize, spec.PulseSize),
                new Vector2(0.5f, 0.5f));
            launchPulse.rectTransform.anchoredPosition = startLocal;

            Image outerBeam = CreateTrajectoryImage(
                "OuterBeam",
                rootRect,
                beamSprite,
                spec.OuterBeamColor,
                new Vector2(1f, spec.OuterThickness),
                new Vector2(0f, 0.5f));
            outerBeam.rectTransform.localRotation = beamRotation;

            Image coreBeam = CreateTrajectoryImage(
                "CoreBeam",
                rootRect,
                beamSprite,
                spec.CoreBeamColor,
                new Vector2(1f, spec.CoreThickness),
                new Vector2(0f, 0.5f));
            coreBeam.rectTransform.localRotation = beamRotation;

            Image arrowHead = CreateTrajectoryImage(
                "ArrowHead",
                rootRect,
                arrowSprite,
                spec.ArrowHeadColor,
                new Vector2(spec.ArrowHeadWidth, spec.ArrowHeadHeight),
                new Vector2(0.75f, 0.5f));
            arrowHead.rectTransform.localRotation = beamRotation;

            Image impactPulse = CreateTrajectoryImage(
                "ImpactPulse",
                rootRect,
                pulseSprite,
                spec.PulseColor,
                new Vector2(spec.PulseSize * 1.15f, spec.PulseSize * 1.15f),
                new Vector2(0.5f, 0.5f));
            impactPulse.rectTransform.anchoredPosition = endLocal;
            impactPulse.gameObject.SetActive(false);

            return new ActiveTrajectoryNode
            {
                Root = rootGo,
                OuterBeamRect = outerBeam.rectTransform,
                OuterBeamImage = outerBeam,
                CoreBeamRect = coreBeam.rectTransform,
                CoreBeamImage = coreBeam,
                ArrowHeadRect = arrowHead.rectTransform,
                ArrowHeadImage = arrowHead,
                LaunchPulseRect = launchPulse.rectTransform,
                LaunchPulseImage = launchPulse,
                ImpactPulseRect = impactPulse.rectTransform,
                ImpactPulseImage = impactPulse,
                Spec = spec,
                StartLocal = startLocal,
                EndLocal = endLocal,
                AngleDeg = angleDeg,
                IsFadingOut = false,
                FadeElapsed = 0f,
                FadeDuration = spec.ImpactFadeDuration,
                Destroyed = false
            };
        }

        private static Image CreateTrajectoryImage(
            string name,
            Transform parent,
            Sprite sprite,
            Color color,
            Vector2 size,
            Vector2 pivot)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;

            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static void ApplyFlightFrame(ActiveTrajectoryNode node, float normalizedTime)
        {
            if (node == null || node.Destroyed)
            {
                return;
            }

            // 利落的快起稳落缓动（ease-out quadratic-cubic 混合），起手迅速、命中干脆
            float inv = 1f - normalizedTime;
            float headProgress = 1f - (inv * inv * Mathf.Sqrt(inv));
            float tailProgress = Mathf.Max(0f, headProgress - node.Spec.TrailLengthRatio);

            Vector2 headPos = Vector2.LerpUnclamped(node.StartLocal, node.EndLocal, headProgress);
            Vector2 tailPos = Vector2.LerpUnclamped(node.StartLocal, node.EndLocal, tailProgress);
            float segmentLength = Mathf.Max(4f, Vector2.Distance(tailPos, headPos));

            node.OuterBeamRect.anchoredPosition = tailPos;
            node.OuterBeamRect.sizeDelta = new Vector2(segmentLength, node.Spec.OuterThickness);

            node.CoreBeamRect.anchoredPosition = tailPos;
            node.CoreBeamRect.sizeDelta = new Vector2(segmentLength, node.Spec.CoreThickness);

            node.ArrowHeadRect.anchoredPosition = headPos;

            // 起手闪光在前半段迅速扩散淡出
            if (node.LaunchPulseRect != null && node.LaunchPulseImage != null)
            {
                float launchU = Mathf.Clamp01(normalizedTime / 0.42f);
                float launchScale = Mathf.Lerp(0.65f, 1.45f, launchU);
                node.LaunchPulseRect.localScale = new Vector3(launchScale, launchScale, 1f);
                SetImageAlpha(node.LaunchPulseImage, node.Spec.PulseColor.a * (1f - launchU));
            }
        }

        private static void BeginImpactFadeOut(ActiveTrajectoryNode node)
        {
            if (node == null || node.Destroyed)
            {
                return;
            }

            ApplyFlightFrame(node, 1f);
            if (node.LaunchPulseImage != null)
            {
                node.LaunchPulseImage.gameObject.SetActive(false);
            }

            if (node.ImpactPulseImage != null)
            {
                node.ImpactPulseImage.gameObject.SetActive(true);
                node.ImpactPulseRect.anchoredPosition = node.EndLocal;
                node.ImpactPulseRect.localScale = new Vector3(0.85f, 0.85f, 1f);
                SetImageAlpha(node.ImpactPulseImage, node.Spec.PulseColor.a);
            }

            node.IsFadingOut = true;
            node.FadeElapsed = 0f;
        }

        private void DestroyNode(ActiveTrajectoryNode node)
        {
            if (node == null)
            {
                return;
            }

            int index = _activeNodes.IndexOf(node);
            if (index >= 0)
            {
                DestroyNodeAt(index);
            }
            else
            {
                node.Destroyed = true;
                if (node.Root != null)
                {
                    SafeDestroyObject(node.Root);
                    node.Root = null;
                }
            }
        }

        private void DestroyNodeAt(int index)
        {
            if (index < 0 || index >= _activeNodes.Count)
            {
                return;
            }

            ActiveTrajectoryNode node = _activeNodes[index];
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
        /// 程序化发光光束精灵：尾部柔和渐隐，头部高亮锐利，纵向柔边发光。
        /// </summary>
        private static Sprite GetOrCreateBeamSprite()
        {
            if (_cachedBeamSprite != null)
            {
                return _cachedBeamSprite;
            }

            const int width = 32;
            const int height = 16;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "TacticalTrajectoryBeam_32x16",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[width * height];
            float halfH = (height - 1) * 0.5f;
            for (int y = 0; y < height; y++)
            {
                float dy = Mathf.Abs((y - halfH) / halfH);
                float verticalAlpha = Mathf.Pow(Mathf.Clamp01(1f - dy), 1.6f);
                for (int x = 0; x < width; x++)
                {
                    float u = x / (float)(width - 1);
                    float horizontalAlpha = Mathf.Pow(u, 0.75f);
                    float alpha = verticalAlpha * horizontalAlpha;
                    pixels[(y * width) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedBeamSprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, width, height),
                new Vector2(0f, 0.5f),
                100f);
            _cachedBeamSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedBeamSprite;
        }

        /// <summary>
        /// 程序化 Tactical 箭头精灵（向右尖锐三角箭簇 + 微凹尾翼，严禁依赖字体符号）。
        /// </summary>
        private static Sprite GetOrCreateArrowHeadSprite()
        {
            if (_cachedArrowHeadSprite != null)
            {
                return _cachedArrowHeadSprite;
            }

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "TacticalTrajectoryArrowHead_32",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = ((y + 0.5f) / size) * 2f - 1f; // -1..1
                float absV = Mathf.Abs(v);
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size; // 0..1, tip at u = 1
                    // 三角外边界：absV <= (1 - u) * 0.96；尾翼内凹：u >= 0.28 - absV * 0.24
                    float outerEdge = (1f - u) * 0.96f - absV;
                    float tailNotch = u - (0.28f - absV * 0.24f);
                    float sdf = Mathf.Min(outerEdge, tailNotch);
                    float alpha = Mathf.Clamp01((sdf + 0.05f) / 0.08f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedArrowHeadSprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.75f, 0.5f),
                100f);
            _cachedArrowHeadSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedArrowHeadSprite;
        }

        /// <summary>
        /// 程序化起手/命中菱形脉冲精灵。
        /// </summary>
        private static Sprite GetOrCreatePulseDiamondSprite()
        {
            if (_cachedPulseDiamondSprite != null)
            {
                return _cachedPulseDiamondSprite;
            }

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "TacticalTrajectoryPulse_32",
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
                    float manhattan = Mathf.Abs(u) + Mathf.Abs(v);
                    // 菱形外框 + 亮芯
                    float core = Mathf.Clamp01(1f - manhattan / 0.45f);
                    float ringDist = Mathf.Abs(manhattan - 0.72f);
                    float ring = Mathf.Clamp01(1f - ringDist / 0.16f);
                    float alpha = Mathf.Clamp01(Mathf.Max(core * 0.85f, ring));
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedPulseDiamondSprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f);
            _cachedPulseDiamondSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedPulseDiamondSprite;
        }
    }
}
