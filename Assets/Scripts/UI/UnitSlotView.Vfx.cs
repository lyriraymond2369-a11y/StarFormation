using System;
using StarGrid.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class UnitSlotView
    {
        /// <summary>
        /// 开启或关闭 T19 战斗打击感表现反馈（掉血残影、受击闪白、微震与飘字动画）。
        /// 关闭时立即干净复位所有进行中的表现态。
        /// </summary>
        public void SetFeedbackEnabled(bool enabled)
        {
            feedbackEnabled = enabled;
            if (!enabled)
            {
                ResetCombatFeedback();
            }
        }

        /// <summary>
        /// 同步当前战斗回放倍速（1 / 2 / 4），驱动残影追赶、闪白、微震与飘字同步加速。
        /// </summary>
        public void SetFeedbackSpeedMultiplier(float speedMultiplier)
        {
            _feedbackSpeedMultiplier = Mathf.Max(1f, speedMultiplier);
        }

        /// <summary>
        /// 注入由 MainBattleView 统一管理的顶层飘字对象池（未注入时槽位自动回退使用本地对象池）。
        /// </summary>
        public void AttachSharedFloatingTextPool(FloatingCombatTextPool sharedPool)
        {
            _sharedFloatingTextPool = sharedPool;
        }

        /// <summary>
        /// 推进一帧本槽位的表现反馈（掉血残影条追赶、受击闪白还原、局部微震复位及本地飘字池）。
        /// 由 Update(Time.deltaTime) 驱动，也支持 EditMode 单元测试确定性步进。
        /// </summary>
        public void StepFeedback(float deltaTime)
        {
            float safeDt = Mathf.Max(0f, deltaTime);
            float speed = Mathf.Max(1f, _feedbackSpeedMultiplier);

            if (_isHitFlashing)
            {
                _hitFlashRemaining -= safeDt * speed;
                if (_hitFlashRemaining <= 0f)
                {
                    CancelHitFlash(applyBaseline: true);
                }
            }

            if (_microShake.IsActive)
            {
                _microShake.Tick(safeDt, speed);
            }

            if (_hpDelayAnimating)
            {
                float remainingDt = safeDt * speed;
                if (_hpDelayHoldTimer > 0f)
                {
                    if (remainingDt <= _hpDelayHoldTimer)
                    {
                        _hpDelayHoldTimer -= remainingDt;
                        remainingDt = 0f;
                    }
                    else
                    {
                        remainingDt -= _hpDelayHoldTimer;
                        _hpDelayHoldTimer = 0f;
                    }
                }

                if (remainingDt > 0f)
                {
                    float diff = _hpDelayRatio - _displayHpRatio;
                    if (diff <= 0.0005f)
                    {
                        _hpDelayRatio = _displayHpRatio;
                        _hpDelayAnimating = false;
                    }
                    else
                    {
                        float rate = Mathf.Max(hpDelayCatchUpSpeed * 0.4f, diff * hpDelayCatchUpSpeed * 3.0f);
                        _hpDelayRatio = Mathf.MoveTowards(_hpDelayRatio, _displayHpRatio, rate * remainingDt);
                        if (_hpDelayRatio <= _displayHpRatio + 0.0005f)
                        {
                            _hpDelayRatio = _displayHpRatio;
                            _hpDelayAnimating = false;
                        }
                    }

                    ApplyBarFill(hpDelayFillImage, _hpDelayRatio, hpDelayFillColor);
                }
            }

            _localFloatingTextPool?.Tick(safeDt, speed);

            if (_elementBorderActive && _elementBorderMaterial == null && elementBorderOverlay != null)
            {
                _elementBorderFallbackTime += safeDt * speed;
                ApplyElementBorderFallbackTint();
            }

            if (IsStatusFocusedVisible || IsStatusShackledVisible || IsStatusStealthedVisible)
            {
                _statusOverlayAnimTime += safeDt * speed;
                ApplyStatusOverlayPulse();
            }
        }

        /// <summary>
        /// 立即干净复位本槽位的全部战斗表现反馈（闪白还原、震动回基准、残影对齐主血条、回收本地飘字、清空状态覆层并恢复透明度）。
        /// </summary>
        public void ResetCombatFeedback()
        {
            CancelHitFlash(applyBaseline: true);
            _microShake.ResetImmediate();
            SnapHpDelayToCurrent();
            _localFloatingTextPool?.ClearAll();

            _hasReplayStatusState = false;
            _replayIsFocused = false;
            _replayIsShackled = false;
            _replayIsStealthed = false;
            _statusOverlayAnimTime = 0f;
            RefreshStatusEffectOverlays();

            if (floatingFeedbackText != null)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 播放受击闪白、微震、掉血缓冲残影与分类伤害飘字，并更新血量、实时护盾与阵亡态。
        /// </summary>
        public void PlayHitFeedback(
            int actualDamage,
            int remainingHp,
            bool defeated,
            string customLabel = null,
            FloatingFeedbackKind? feedbackKindOverride = null,
            int? remainingShield = null,
            int maxShield = 0,
            int shieldAbsorbed = 0,
            bool isHeavyHit = false)
        {
            if (_boundUnit == null)
            {
                return;
            }

            int nextShield = remainingShield.HasValue
                ? Mathf.Max(0, remainingShield.Value)
                : (defeated ? 0 : _displayShield);
            int nextMaxShield = remainingShield.HasValue
                ? Mathf.Max(nextShield, maxShield)
                : (defeated ? 0 : _displayMaxShield);

            ApplyReplaySnapshot(
                remainingHp,
                _displayMaxHp > 0 ? _displayMaxHp : _boundUnit.MaxHp,
                !defeated,
                nextShield,
                nextMaxShield);

            FloatingFeedbackKind kind = feedbackKindOverride ??
                (actualDamage > 0
                    ? FloatingFeedbackKind.NormalDamage
                    : (shieldAbsorbed > 0 ? FloatingFeedbackKind.ShieldAbsorb : FloatingFeedbackKind.ZeroDamage));

            string label;
            if (!string.IsNullOrEmpty(customLabel))
            {
                label = customLabel;
            }
            else if (actualDamage <= 0)
            {
                label = shieldAbsorbed > 0 ? $"护盾吸收 -{shieldAbsorbed}" : "0 格挡";
            }
            else
            {
                label = $"-{actualDamage}";
            }

            PlayCategorizedFloatingText(label, kind);

            bool hasEffectiveImpact = actualDamage > 0
                || shieldAbsorbed > 0
                || kind == FloatingFeedbackKind.ShieldAbsorb;

            if (feedbackEnabled && hasEffectiveImpact)
            {
                bool heavy = isHeavyHit
                    || kind == FloatingFeedbackKind.CritDamage
                    || kind == FloatingFeedbackKind.PierceDamage;
                TriggerMicroShake(heavy);

                // 单位阵亡时立即保持阵亡底色，绝不残留闪白态
                if (!defeated && _displayAlive)
                {
                    TriggerHitFlash();
                }
            }
        }

        /// <summary>
        /// 触发一次受击短促闪白（连续受击仅刷新计时器，绝不将闪白态误存为原始底色）。
        /// </summary>
        public void TriggerHitFlash()
        {
            if (!feedbackEnabled || !_displayAlive)
            {
                return;
            }

            if (backgroundImage == null && portraitImage == null && hitFlashOverlayImage == null)
            {
                return;
            }

            if (!_isHitFlashing && backgroundImage != null)
            {
                _backgroundBaselineColor = backgroundImage.color;
                _hasBackgroundBaselineColor = true;
            }

            _isHitFlashing = true;
            _hitFlashRemaining = Mathf.Max(0.04f, hitFlashDuration);

            if (backgroundImage != null)
            {
                backgroundImage.color = hitFlashColor;
            }

            EnsureHitFlashOverlayIfNeeded();
            if (hitFlashOverlayImage != null)
            {
                Color overlayColor = hitFlashColor;
                overlayColor.a = hitFlashOverlayAlpha;
                hitFlashOverlayImage.color = overlayColor;
                hitFlashOverlayImage.gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// 触发一次本槽位的局部短促微震（基于静止态缓存的 anchoredPosition 绝对偏移，绝不漂移）。
        /// </summary>
        public void TriggerMicroShake(bool isHeavyHit = false)
        {
            if (!feedbackEnabled)
            {
                return;
            }

            RectTransform targetRect = ResolveShakeTargetRect();
            if (targetRect == null)
            {
                return;
            }

            _microShake.SetTarget(targetRect);
            float amplitude = isHeavyHit ? heavyHitShakeAmplitude : hitShakeAmplitude;
            _microShake.Trigger(amplitude, hitShakeDuration);
        }

        /// <summary>
        /// 播放回合续航等青绿治疗飘字并更新血量与护盾快照（残影条立即对齐主血条）。
        /// </summary>
        public void PlayHealFeedback(
            int healAmount,
            int remainingHp,
            string tagLabel = null,
            int? remainingShield = null,
            int maxShield = 0)
        {
            if (_boundUnit == null || healAmount <= 0)
            {
                return;
            }

            int nextShield = remainingShield.HasValue ? Mathf.Max(0, remainingShield.Value) : _displayShield;
            int nextMaxShield = remainingShield.HasValue ? Mathf.Max(nextShield, maxShield) : _displayMaxShield;

            ApplyReplaySnapshot(
                remainingHp,
                _displayMaxHp > 0 ? _displayMaxHp : _boundUnit.MaxHp,
                true,
                nextShield,
                nextMaxShield);
            SnapHpDelayToCurrent();

            string label = string.IsNullOrWhiteSpace(tagLabel)
                ? $"+{healAmount}"
                : $"{tagLabel} +{healAmount}";
            PlayCategorizedFloatingText(label, FloatingFeedbackKind.Heal);
        }

        /// <summary>
        /// 按分类颜色与缩放倍率播放对象池飘字（普通伤害 / 暴击 / 格挡 / 破击 / 护盾吸收 / 治疗 / Buff / Boss）。
        /// </summary>
        public void PlayCategorizedFloatingText(string message, FloatingFeedbackKind kind)
        {
            ShowFloatingText(
                message,
                ResolveFloatingColor(kind),
                ResolveFloatingScale(kind),
                ResolveFloatingRiseDistance(kind));
        }

        /// <summary>
        /// 显示简短的状态飘字（对象池复用上浮淡出，兼容旧 2 参调用签名）。
        /// </summary>
        public void ShowFloatingText(string message, Color color)
        {
            ShowFloatingText(message, color, 1f, floatingTextRiseDistance);
        }

        /// <summary>
        /// 显示支持缩放与上浮距离的战斗飘字（优先写入共享顶层池，无共享池时自动回退本地池）。
        /// </summary>
        public void ShowFloatingText(string message, Color color, float scale, float riseDistance)
        {
            if (!feedbackEnabled || string.IsNullOrEmpty(message))
            {
                return;
            }

            TMP_Text styleSource = FloatingFeedbackTemplate;
            if (floatingFeedbackText != null && floatingFeedbackText.gameObject.activeSelf)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }

            int anchorKey = GetInstanceID();
            float effectiveDuration = Mathf.Abs(floatingTextDuration - 0.78f) < 0.001f ? 1.35f : floatingTextDuration;
            float duration = Mathf.Max(0.15f, effectiveDuration);

            if (_sharedFloatingTextPool != null)
            {
                Vector3 worldAnchor = ResolveFloatingWorldAnchor();
                _sharedFloatingTextPool.SpawnAtWorldPosition(
                    message,
                    color,
                    worldAnchor,
                    anchorKey,
                    scale,
                    riseDistance,
                    duration,
                    styleSource);
                return;
            }

            RectTransform localContainer = ResolveLocalFloatingContainer();
            if (localContainer == null)
            {
                return;
            }

            if (_localFloatingTextPool == null)
            {
                _localFloatingTextPool = new FloatingCombatTextPool(localContainer, styleSource, maxPoolCapacity: 12);
            }
            else
            {
                _localFloatingTextPool.SetContainer(localContainer, styleSource);
            }

            Vector2 localAnchor = ResolveFloatingLocalAnchor(localContainer);
            _localFloatingTextPool.Spawn(
                message,
                color,
                localAnchor,
                anchorKey,
                scale,
                riseDistance,
                duration,
                styleSource);
        }

        private Color ResolveFloatingColor(FloatingFeedbackKind kind)
        {
            switch (kind)
            {
                case FloatingFeedbackKind.NormalDamage:
                    return floatingDamageColor;
                case FloatingFeedbackKind.CritDamage:
                    return floatingCritColor;
                case FloatingFeedbackKind.BlockDamage:
                    return floatingBlockColor;
                case FloatingFeedbackKind.PierceDamage:
                    return floatingPierceColor;
                case FloatingFeedbackKind.ShieldAbsorb:
                    return floatingShieldAbsorbColor;
                case FloatingFeedbackKind.ZeroDamage:
                    return floatingZeroDamageColor;
                case FloatingFeedbackKind.Heal:
                    return floatingHealColor;
                case FloatingFeedbackKind.BuffTag:
                    return floatingBuffTagColor;
                case FloatingFeedbackKind.BossPhaseOrOverload:
                    return floatingOverloadColor;
                default:
                    return Color.white;
            }
        }

        private float ResolveFloatingScale(FloatingFeedbackKind kind)
        {
            switch (kind)
            {
                case FloatingFeedbackKind.CritDamage:
                    return floatingCritScale;
                case FloatingFeedbackKind.PierceDamage:
                    return 1.12f;
                case FloatingFeedbackKind.BossPhaseOrOverload:
                    return 1.15f;
                case FloatingFeedbackKind.Heal:
                    return 1.04f;
                case FloatingFeedbackKind.BlockDamage:
                case FloatingFeedbackKind.ZeroDamage:
                    return 0.95f;
                default:
                    return 1.0f;
            }
        }

        private float ResolveFloatingRiseDistance(FloatingFeedbackKind kind)
        {
            return kind == FloatingFeedbackKind.CritDamage
                ? floatingTextRiseDistance * 1.2f
                : floatingTextRiseDistance;
        }

        /// <summary>
        /// 强制切换元素附着边框为无 Shader 的纯色 Tint + Alpha 呼吸兜底模式（便于 EditMode 确定性验证与低端兜底）。
        /// </summary>
        public void SetForceElementBorderFallback(bool forceFallback)
        {
            if (_forceElementBorderFallback == forceFallback)
            {
                return;
            }

            _forceElementBorderFallback = forceFallback;
            if (forceFallback)
            {
                DestroyElementBorderMaterial();
                if (elementBorderOverlay != null)
                {
                    elementBorderOverlay.material = null;
                }
            }

            RefreshElementBorderOverlay();
        }

        /// <summary>
        /// 按元素附着与冻结状态解析动态边框颜色与模式（冻结优先级最高，无附着返回 false 表示隐藏）。
        /// </summary>
        public static bool ResolveElementBorderVisual(
            ElementType attachedElement,
            bool isFrozen,
            out Color primaryColor,
            out int patternMode)
        {
            if (isFrozen)
            {
                primaryColor = ElementBorderFrozenColor;
                patternMode = ElementBorderModeCryo;
                return true;
            }

            switch (attachedElement)
            {
                case ElementType.Hydro:
                    primaryColor = ElementBorderHydroColor;
                    patternMode = ElementBorderModeHydro;
                    return true;
                case ElementType.Electro:
                    primaryColor = ElementBorderElectroColor;
                    patternMode = ElementBorderModeElectro;
                    return true;
                case ElementType.Pyro:
                    primaryColor = ElementBorderPyroColor;
                    patternMode = ElementBorderModePyro;
                    return true;
                case ElementType.Dendro:
                    primaryColor = ElementBorderDendroColor;
                    patternMode = ElementBorderModeBreath;
                    return true;
                default:
                    primaryColor = Color.clear;
                    patternMode = ElementBorderModeBreath;
                    return false;
            }
        }

        private void UpdateHpDelayState(float previousRatio, float currentRatio, bool forceSnap)
        {
            if (forceSnap || !_hasInitializedHpDelay || !feedbackEnabled)
            {
                _hpDelayRatio = currentRatio;
                _hpDelayHoldTimer = 0f;
                _hpDelayAnimating = false;
                _hasInitializedHpDelay = true;
                return;
            }

            if (currentRatio < previousRatio - 0.0001f)
            {
                // 扣血：主血条立即下降，残影条保留旧比例短暂停留后平滑追赶
                _hpDelayRatio = Mathf.Max(_hpDelayRatio, previousRatio);
                _hpDelayHoldTimer = hpDelayHoldDuration;
                _hpDelayAnimating = _hpDelayRatio > currentRatio + 0.0005f;
                return;
            }

            if (currentRatio > previousRatio + 0.0001f)
            {
                // 治疗/回血：残影条直接对齐主血条，严禁倒退残留
                _hpDelayRatio = currentRatio;
                _hpDelayHoldTimer = 0f;
                _hpDelayAnimating = false;
            }
        }

        private void SnapHpDelayToCurrent()
        {
            _hpDelayRatio = _displayHpRatio;
            _hpDelayHoldTimer = 0f;
            _hpDelayAnimating = false;
            ApplyBarFill(hpDelayFillImage, _hpDelayRatio, hpDelayFillColor);
        }

        private void EnsureHpDelayBarFallbackIfNeeded()
        {
            if (hpDelayFillImage != null || hpFillImage == null)
            {
                return;
            }

            Transform hpParent = hpFillImage.transform.parent;
            if (hpParent == null)
            {
                return;
            }

            var delayObj = new GameObject("HpDelayFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            delayObj.transform.SetParent(hpParent, false);
            delayObj.transform.SetSiblingIndex(hpFillImage.transform.GetSiblingIndex());

            RectTransform delayRect = delayObj.GetComponent<RectTransform>();
            RectTransform mainRect = hpFillImage.rectTransform;
            delayRect.anchorMin = mainRect.anchorMin;
            delayRect.anchorMax = mainRect.anchorMax;
            delayRect.offsetMin = mainRect.offsetMin;
            delayRect.offsetMax = mainRect.offsetMax;
            delayRect.pivot = mainRect.pivot;

            Image delayImg = delayObj.GetComponent<Image>();
            delayImg.sprite = hpFillImage.sprite;
            delayImg.type = hpFillImage.type;
            delayImg.fillMethod = hpFillImage.fillMethod;
            delayImg.fillOrigin = hpFillImage.fillOrigin;
            delayImg.color = hpDelayFillColor;
            delayImg.raycastTarget = false;

            _runtimeHpDelayFillObject = delayObj;
            hpDelayFillImage = delayImg;
        }

        private void EnsureHitFlashOverlayIfNeeded()
        {
            if (hitFlashOverlayImage != null || portraitImage == null)
            {
                return;
            }

            Transform parent = portraitImage.transform.parent;
            if (parent == null)
            {
                return;
            }

            var overlayObj = new GameObject("HitFlashOverlay_Runtime", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            overlayObj.transform.SetParent(parent, false);
            overlayObj.transform.SetSiblingIndex(portraitImage.transform.GetSiblingIndex() + 1);

            RectTransform overlayRect = overlayObj.GetComponent<RectTransform>();
            RectTransform portraitRect = portraitImage.rectTransform;
            overlayRect.anchorMin = portraitRect.anchorMin;
            overlayRect.anchorMax = portraitRect.anchorMax;
            overlayRect.offsetMin = portraitRect.offsetMin;
            overlayRect.offsetMax = portraitRect.offsetMax;
            overlayRect.pivot = portraitRect.pivot;

            Image overlayImg = overlayObj.GetComponent<Image>();
            overlayImg.color = new Color(hitFlashColor.r, hitFlashColor.g, hitFlashColor.b, 0f);
            overlayImg.raycastTarget = false;
            overlayObj.SetActive(false);

            _runtimeHitFlashOverlayObject = overlayObj;
            hitFlashOverlayImage = overlayImg;
        }

        private void CancelHitFlash(bool applyBaseline)
        {
            bool wasFlashing = _isHitFlashing;
            _isHitFlashing = false;
            _hitFlashRemaining = 0f;

            if (applyBaseline && wasFlashing && backgroundImage != null && _hasBackgroundBaselineColor)
            {
                backgroundImage.color = _backgroundBaselineColor;
            }

            if (hitFlashOverlayImage != null)
            {
                Color c = hitFlashOverlayImage.color;
                c.a = 0f;
                hitFlashOverlayImage.color = c;
                hitFlashOverlayImage.gameObject.SetActive(false);
            }
        }

        private RectTransform ResolveShakeTargetRect()
        {
            if (shakeTargetRect != null)
            {
                return shakeTargetRect;
            }

            return transform as RectTransform;
        }

        private RectTransform ResolveLocalFloatingContainer()
        {
            if (floatingFeedbackText != null && floatingFeedbackText.transform.parent is RectTransform templateParent)
            {
                return templateParent;
            }

            return transform as RectTransform;
        }

        private Vector3 ResolveFloatingWorldAnchor()
        {
            if (floatingFeedbackText != null)
            {
                RectTransform templateRect = floatingFeedbackText.rectTransform;
                return templateRect.TransformPoint(templateRect.rect.center);
            }

            if (transform is RectTransform slotRect)
            {
                return slotRect.TransformPoint(new Vector3(0f, slotRect.rect.height * 0.34f, 0f));
            }

            return transform.position;
        }

        private Vector2 ResolveFloatingLocalAnchor(RectTransform localContainer)
        {
            if (floatingFeedbackText != null && floatingFeedbackText.transform.parent == localContainer)
            {
                return floatingFeedbackText.rectTransform.anchoredPosition;
            }

            if (transform is RectTransform slotRect)
            {
                return new Vector2(0f, slotRect.rect.height * 0.34f);
            }

            return Vector2.zero;
        }

        private void EnsureElementBorderOverlayIfNeeded()
        {
            if (elementBorderOverlay != null)
            {
                elementBorderOverlay.raycastTarget = false;
                return;
            }

            var overlayObj = new GameObject(
                "ElementBorderOverlay_Runtime",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));
            overlayObj.transform.SetParent(transform, false);
            overlayObj.transform.SetAsLastSibling();

            RectTransform overlayRect = overlayObj.GetComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;
            overlayRect.pivot = new Vector2(0.5f, 0.5f);

            Image overlayImg = overlayObj.GetComponent<Image>();
            overlayImg.color = Color.clear;
            overlayImg.raycastTarget = false;
            overlayObj.SetActive(false);

            _runtimeElementBorderOverlayObject = overlayObj;
            elementBorderOverlay = overlayImg;
        }

        private void RefreshElementBorderOverlay()
        {
            Color primaryColor = Color.clear;
            int patternMode = ElementBorderModeBreath;
            ElementType displayElement;
            bool displayFrozen;
            if (_replayMode)
            {
                // 回放模式下仅采信当帧显式推送的元素快照，不再回退读取 _boundUnit 终态或残留附着
                displayElement = _hasReplayElementState ? _replayAttachedElement : ElementType.None;
                displayFrozen = _hasReplayElementState && _replayIsFrozen;
            }
            else
            {
                displayElement = _boundUnit != null ? _boundUnit.AttachedElement : ElementType.None;
                displayFrozen = _boundUnit != null && _boundUnit.IsFrozen;
            }

            bool shouldShow = _boundUnit != null
                && _displayAlive
                && ResolveElementBorderVisual(
                    displayElement,
                    displayFrozen,
                    out primaryColor,
                    out patternMode);

            if (!shouldShow)
            {
                _elementBorderActive = false;
                _elementBorderPrimaryColor = Color.clear;
                _elementBorderPatternMode = ElementBorderModeBreath;
                if (elementBorderOverlay != null)
                {
                    elementBorderOverlay.gameObject.SetActive(false);
                }

                return;
            }

            EnsureElementBorderOverlayIfNeeded();
            if (elementBorderOverlay == null)
            {
                return;
            }

            _elementBorderActive = true;
            _elementBorderPrimaryColor = primaryColor;
            _elementBorderPatternMode = patternMode;

            Shader borderShader = _forceElementBorderFallback ? null : Shader.Find(ElementBorderShaderName);
            if (borderShader != null)
            {
                if (_elementBorderMaterial == null || _elementBorderMaterial.shader != borderShader)
                {
                    DestroyElementBorderMaterial();
                    _elementBorderMaterial = new Material(borderShader)
                    {
                        name = "ElementAttachBorder_RuntimeMat",
                        hideFlags = HideFlags.DontSave
                    };
                }

                _elementBorderMaterial.SetColor(ElementBorderColorPropId, primaryColor);
                _elementBorderMaterial.SetColor(
                    ElementBorderSecondaryColorPropId,
                    ResolveElementBorderSecondaryColor(patternMode, primaryColor));
                _elementBorderMaterial.SetFloat(ElementBorderWidthPropId, 0.055f);
                _elementBorderMaterial.SetFloat(ElementBorderAnimSpeedPropId, ResolveElementBorderAnimSpeed(patternMode));
                _elementBorderMaterial.SetFloat(ElementBorderPatternModePropId, patternMode);

                elementBorderOverlay.material = _elementBorderMaterial;
                elementBorderOverlay.color = Color.white;
            }
            else
            {
                DestroyElementBorderMaterial();
                elementBorderOverlay.material = null;
                ApplyElementBorderFallbackTint();
            }

            elementBorderOverlay.raycastTarget = false;
            elementBorderOverlay.gameObject.SetActive(true);
        }

        private void ApplyElementBorderFallbackTint()
        {
            if (elementBorderOverlay == null)
            {
                return;
            }

            float alpha;
            if (_elementBorderPatternMode == ElementBorderModeCryo)
            {
                alpha = 0.88f;
            }
            else
            {
                float speed = ResolveElementBorderAnimSpeed(_elementBorderPatternMode);
                float wave = Mathf.Sin(_elementBorderFallbackTime * speed * 2.4f) * 0.5f + 0.5f;
                alpha = Mathf.Lerp(0.55f, 0.95f, wave);
            }

            elementBorderOverlay.color = new Color(
                _elementBorderPrimaryColor.r,
                _elementBorderPrimaryColor.g,
                _elementBorderPrimaryColor.b,
                alpha);
        }

        private static Color ResolveElementBorderSecondaryColor(int patternMode, Color primaryColor)
        {
            switch (patternMode)
            {
                case ElementBorderModeHydro:
                    return new Color(0.82f, 0.96f, 1.0f, 1.0f);
                case ElementBorderModeElectro:
                    return new Color(0.95f, 0.80f, 1.0f, 1.0f);
                case ElementBorderModePyro:
                    return new Color(1.0f, 0.86f, 0.42f, 1.0f);
                case ElementBorderModeCryo:
                    return new Color(0.96f, 0.99f, 1.0f, 1.0f);
                default:
                    return Color.Lerp(primaryColor, Color.white, 0.45f);
            }
        }

        private static float ResolveElementBorderAnimSpeed(int patternMode)
        {
            switch (patternMode)
            {
                case ElementBorderModeHydro:
                    return 1.8f;
                case ElementBorderModeElectro:
                    return 2.6f;
                case ElementBorderModePyro:
                    return 1.7f;
                case ElementBorderModeCryo:
                    return 0.0f;
                default:
                    return 1.4f;
            }
        }

        private void DestroyElementBorderMaterial()
        {
            if (_elementBorderMaterial == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(_elementBorderMaterial);
            }
            else
            {
                DestroyImmediate(_elementBorderMaterial);
            }

            _elementBorderMaterial = null;
        }
    }
}
