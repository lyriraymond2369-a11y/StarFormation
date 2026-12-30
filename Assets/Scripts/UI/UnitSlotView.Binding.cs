using System;
using StarGrid.Core;
using StarGrid.Core.Character;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class UnitSlotView
    {
        /// <summary>
        /// 绑定角色接口实例并订阅生命周期与血量事件（未显式传入立绘时自动按 UnitId 加载头像，无图自动回退 DisplayName）。
        /// </summary>
        public void BindUnit(ICharacterBase unit, string displayTitleOverride = null, Sprite portraitSprite = null)
        {
            UnbindUnit();

            _boundUnit = unit;
            _displayTitleOverride = displayTitleOverride;
            _portraitSprite = portraitSprite != null
                ? portraitSprite
                : (_boundUnit != null
                    ? CharacterPortraitLibrary.LoadAvatar(ResolveUnitPortraitKey(_boundUnit))
                    : null);

            if (_boundUnit == null)
            {
                RefreshVisualState();
                return;
            }

            _boundUnit.HpChanged += HandleUnitHpChanged;
            _boundUnit.Died += HandleUnitDied;
            _boundUnit.TurnStarted += HandleUnitTurnStarted;
            _boundUnit.TurnEnded += HandleUnitTurnEnded;
            _boundUnit.SlotChanged += HandleUnitSlotChanged;
            _boundUnit.ElementAttachmentChanged += HandleUnitElementAttachmentChanged;
            _boundUnit.FreezeStateChanged += HandleUnitFreezeStateChanged;
            _boundUnit.BurningStateChanged += HandleUnitBurningStateChanged;
            if (_boundUnit is CharacterBase characterBase)
            {
                characterBase.ShieldChanged += HandleUnitShieldChanged;
            }

            SyncFromBoundUnit();
        }

        /// <summary>
        /// 解除当前单位绑定并退订所有事件，恢复为空槽状态。
        /// </summary>
        public void UnbindUnit()
        {
            if (_boundUnit != null)
            {
                _boundUnit.HpChanged -= HandleUnitHpChanged;
                _boundUnit.Died -= HandleUnitDied;
                _boundUnit.TurnStarted -= HandleUnitTurnStarted;
                _boundUnit.TurnEnded -= HandleUnitTurnEnded;
                _boundUnit.SlotChanged -= HandleUnitSlotChanged;
                _boundUnit.ElementAttachmentChanged -= HandleUnitElementAttachmentChanged;
                _boundUnit.FreezeStateChanged -= HandleUnitFreezeStateChanged;
                _boundUnit.BurningStateChanged -= HandleUnitBurningStateChanged;
                if (_boundUnit is CharacterBase characterBase)
                {
                    characterBase.ShieldChanged -= HandleUnitShieldChanged;
                }

                _boundUnit = null;
            }

            _displayTitleOverride = null;
            _portraitSprite = null;
            _isActing = false;
            _isTargetHighlighted = false;
            _displayAlive = false;
            _displayHp = 0;
            _displayMaxHp = 0;
            _displayShield = 0;
            _displayMaxShield = 0;
            _displayHpRatio = 0f;
            _displayShieldRatio = 0f;
            _displaySpeed = 0;
            _hasInitializedHpDelay = false;
            _hasReplayElementState = false;
            _replayAttachedElement = ElementType.None;
            _replayIsFrozen = false;
            _hasReplayStatusState = false;
            _replayIsFocused = false;
            _replayIsShackled = false;
            _replayIsStealthed = false;
            _replayIsBurning = false;

            ResetCombatFeedback();
            RefreshVisualState(snapHpDelay: true);
        }

        /// <summary>
        /// 立即从已绑定单位的只读属性同步显示快照（残影条直接对齐主血条，严禁残留）。
        /// </summary>
        public void SyncFromBoundUnit()
        {
            if (_boundUnit == null)
            {
                RefreshVisualState(snapHpDelay: true);
                return;
            }

            _displayHp = _boundUnit.CurrentHp;
            _displayMaxHp = _boundUnit.MaxHp;
            _displaySpeed = _boundUnit.Speed;
            _displayAlive = _boundUnit.IsAlive && _boundUnit.CurrentHp > 0;
            _displayShield = _displayAlive ? Mathf.Max(0, _boundUnit.CurrentShield) : 0;
            _displayMaxShield = _displayShield > 0
                ? Mathf.Max(_displayShield, _boundUnit.MaxShield)
                : 0;
            RefreshVisualState(snapHpDelay: true);
        }

        /// <summary>
        /// 在战斗回放期按战报记录更新本槽位的血量与存活展示（兼容旧 3 参签名，护盾值归零）。
        /// </summary>
        public void ApplyReplaySnapshot(int currentHp, int maxHp, bool isAlive)
        {
            ApplyReplaySnapshot(currentHp, maxHp, isAlive, 0, 0);
        }

        /// <summary>
        /// 在战斗回放期按战报记录更新本槽位的血量、实时护盾值与存活展示。
        /// </summary>
        public void ApplyReplaySnapshot(
            int currentHp,
            int maxHp,
            bool isAlive,
            int currentShield,
            int maxShield = 0)
        {
            _displayMaxHp = Mathf.Max(1, maxHp);
            _displayHp = Mathf.Clamp(currentHp, 0, _displayMaxHp);
            _displayAlive = isAlive && _displayHp > 0;
            _displayShield = _displayAlive ? Mathf.Max(0, currentShield) : 0;
            _displayMaxShield = _displayShield > 0
                ? Mathf.Max(_displayShield, maxShield)
                : 0;
            RefreshVisualState(snapHpDelay: false);
        }

        public static string FormatRoleShortName(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "坦克";
                case RoleType.DPS:
                    return "输出";
                case RoleType.Balanced:
                    return "均衡";
                case RoleType.Speedster:
                    return "速攻";
                default:
                    return roleType.ToString();
            }
        }

        /// <summary>
        /// 格式化当前单位的简洁元素附着与反应状态标签（禁 \u25B6，无状态时返回空串）。
        /// </summary>
        public static string FormatElementalStatusTag(ICharacterBase unit)
        {
            if (unit == null || !unit.IsAlive)
            {
                return string.Empty;
            }

            var sb = new System.Text.StringBuilder();
            if (unit.AttachedElement != ElementType.None)
            {
                sb.Append('[').Append(ElementTypeUtility.FormatDisplayName(unit.AttachedElement)).Append(']');
            }

            if (unit.IsFrozen)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("[冻结]");
            }

            if (unit.IsBurning)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("[燃烧]");
            }

            if (unit.HasElectroChargedMark)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("[电流感应]");
            }

            if (unit.HasParasite)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("[寄生-").Append(unit.ParasiteEffect.DamagePerTurn).Append(']');
            }

            if (unit.HasSuperconductVulnerability)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("[超导]");
            }

            return sb.ToString();
        }

        /// <summary>
        /// 解析单位对应的立绘/头像资源键（敌我通用）：优先匹配目录中的 UnitId，其次经 CharacterProfileCatalog 反查，最后回退 InstanceId。
        /// </summary>
        public static string ResolveUnitPortraitKey(ICharacterBase unit)
        {
            if (unit == null)
            {
                return null;
            }

            string instanceId = string.IsNullOrWhiteSpace(unit.InstanceId) ? null : unit.InstanceId.Trim();
            CharacterProfileCatalog catalog = CharacterProfileCatalog.Default;

            if (!string.IsNullOrEmpty(instanceId) && catalog.TryGetProfile(instanceId, out _))
            {
                return instanceId;
            }

            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            if (profile != null && catalog.ProfilesByUnitId != null)
            {
                foreach (var entry in catalog.ProfilesByUnitId)
                {
                    if (ReferenceEquals(entry.Value, profile)
                        || StringComparer.Ordinal.Equals(entry.Value.DisplayName, profile.DisplayName))
                    {
                        return entry.Key;
                    }
                }
            }

            return instanceId;
        }

        private void RefreshSlotNumberLabel()
        {
            if (slotNumberText != null)
            {
                slotNumberText.text = slotIndex.ToString();
            }
        }

        private void RefreshVisualState(bool snapHpDelay = false)
        {
            RefreshSlotNumberLabel();

            bool hasUnit = _boundUnit != null;
            if (unitContentRoot != null)
            {
                unitContentRoot.SetActive(hasUnit);
            }

            if (slotNumberText != null)
            {
                slotNumberText.gameObject.SetActive(!hasUnit);
            }

            if (speedText != null)
            {
                string elementalStatus = hasUnit && _displayAlive
                    ? FormatElementalStatusTag(_boundUnit)
                    : string.Empty;
                bool hasElementalStatus = !string.IsNullOrEmpty(elementalStatus);
                speedText.text = elementalStatus;
                speedText.gameObject.SetActive(hasElementalStatus);
            }

            if (!hasUnit)
            {
                if (portraitImage != null)
                {
                    portraitImage.sprite = null;
                    portraitImage.gameObject.SetActive(false);
                }

                if (roleLabelText != null)
                {
                    roleLabelText.text = string.Empty;
                    roleLabelText.gameObject.SetActive(false);
                }

                if (hpText != null)
                {
                    hpText.text = string.Empty;
                }

                _displayHpRatio = 0f;
                _displayShieldRatio = 0f;
                _hpDelayRatio = 0f;
                _hpDelayHoldTimer = 0f;
                _hpDelayAnimating = false;
                _hasInitializedHpDelay = false;

                ApplyBarFill(hpDelayFillImage, 0f, hpDelayFillColor);
                ApplyBarFill(hpFillImage, 0f, hpHealthyColor);
                ApplyBarFill(shieldFillImage, 0f, shieldFillColor);
                SetShieldBarVisible(false);

                CancelHitFlash(applyBaseline: false);
                _backgroundBaselineColor = emptyBackgroundColor;
                _hasBackgroundBaselineColor = true;
                if (backgroundImage != null)
                {
                    backgroundImage.color = emptyBackgroundColor;
                }

                if (borderImage != null)
                {
                    if (_isDropTargetHighlighted)
                    {
                        borderImage.color = dropTargetHighlightColor;
                    }
                    else
                    {
                        borderImage.color = _isSelected ? selectedHighlightColor : emptyBorderColor;
                    }
                }

                if (slotCanvasGroup != null)
                {
                    slotCanvasGroup.alpha = 1f;
                }

                RefreshElementBorderOverlay();
                return;
            }

            string displayName = !string.IsNullOrEmpty(_displayTitleOverride)
                ? _displayTitleOverride
                : CharacterProfileCatalog.ResolveForUnit(_boundUnit).DisplayName;

            EnsurePortraitImageFallbackIfNeeded();
            bool hasPortrait = portraitImage != null && _portraitSprite != null;
            if (portraitImage != null)
            {
                portraitImage.preserveAspect = true;
                portraitImage.sprite = _portraitSprite;
                portraitImage.gameObject.SetActive(hasPortrait);
            }

            if (roleLabelText != null)
            {
                roleLabelText.text = displayName;
                roleLabelText.gameObject.SetActive(!hasPortrait);
            }

            EnsureHpDelayBarFallbackIfNeeded();
            EnsureShieldBarFallbackIfNeeded();

            int safeMaxHp = Mathf.Max(1, _displayMaxHp);
            float previousHpRatio = _displayHpRatio;
            float hpRatio = Mathf.Clamp01((float)_displayHp / safeMaxHp);
            _displayHpRatio = hpRatio;

            UpdateHpDelayState(previousHpRatio, hpRatio, snapHpDelay);

            if (hpBarBackgroundImage != null)
            {
                hpBarBackgroundImage.color = barTrackBackgroundColor;
            }

            ApplyBarFill(hpDelayFillImage, _hpDelayRatio, hpDelayFillColor);
            ApplyBarFill(hpFillImage, hpRatio, ResolveHpColor(hpRatio));

            bool hasShield = _displayAlive && _displayShield > 0;
            float shieldRatio = hasShield ? Mathf.Clamp01((float)_displayShield / safeMaxHp) : 0f;
            _displayShieldRatio = shieldRatio;

            if (shieldBarBackgroundImage != null)
            {
                shieldBarBackgroundImage.color = barTrackBackgroundColor;
            }

            // 护盾 <= 0 时自动隐藏白色护盾覆盖条；护盾 >= MaxHp 时严格封顶为 100% 不溢出父容器
            bool showShieldBar = hasShield;
            SetShieldBarVisible(showShieldBar);
            ApplyBarFill(shieldFillImage, shieldRatio, shieldFillColor);

            if (hpText != null)
            {
                hpText.text = hasShield
                    ? $"{_displayHp}/{safeMaxHp} (+{_displayShield})"
                    : $"{_displayHp}/{safeMaxHp}";
            }

            Color desiredBackgroundColor = !_displayAlive
                ? defeatedBackgroundColor
                : (teamSide == TeamSide.Player ? playerBackgroundColor : enemyBackgroundColor);

            _backgroundBaselineColor = desiredBackgroundColor;
            _hasBackgroundBaselineColor = true;

            if (!_displayAlive && _isHitFlashing)
            {
                CancelHitFlash(applyBaseline: false);
            }

            if (backgroundImage != null && !_isHitFlashing)
            {
                backgroundImage.color = desiredBackgroundColor;
            }

            if (borderImage != null)
            {
                if (_isDropTargetHighlighted)
                {
                    borderImage.color = dropTargetHighlightColor;
                }
                else if (_isActing)
                {
                    borderImage.color = actingHighlightColor;
                }
                else if (_isTargetHighlighted)
                {
                    borderImage.color = targetHighlightColor;
                }
                else if (_isSelected)
                {
                    borderImage.color = selectedHighlightColor;
                }
                else if (!_displayAlive)
                {
                    borderImage.color = defeatedBorderColor;
                }
                else
                {
                    borderImage.color = teamSide == TeamSide.Player
                        ? playerBorderColor
                        : enemyBorderColor;
                }
            }

            if (slotCanvasGroup != null)
            {
                if (_isDragging)
                {
                    slotCanvasGroup.alpha = 0.55f;
                }
                else
                {
                    slotCanvasGroup.alpha = _displayAlive ? 1f : 0.45f;
                }
            }

            RefreshElementBorderOverlay();
            RefreshStatusEffectOverlays();
        }

        private void RefreshStatusEffectOverlays()
        {
            bool aliveAndPresent = _boundUnit != null && _displayAlive;
            bool showFocus;
            bool showShackle;
            bool showStealth;
            bool showBurning;

            if (!aliveAndPresent)
            {
                showFocus = false;
                showShackle = false;
                showStealth = false;
                showBurning = false;
            }
            else if (_replayMode || _hasReplayStatusState)
            {
                showFocus = _hasReplayStatusState && _replayIsFocused;
                showShackle = _hasReplayStatusState && _replayIsShackled;
                showStealth = _hasReplayStatusState && _replayIsStealthed;
                showBurning = _hasReplayStatusState && _replayIsBurning;
            }
            else
            {
                showFocus = _boundUnit.HasFocus;
                showShackle = _boundUnit.IsSpiritShackled;
                showStealth = _boundUnit.IsStealthed;
                showBurning = _boundUnit.IsBurning;
            }

            if (showFocus)
            {
                Image focusImg = EnsureStatusOverlayImage(
                    ref _runtimeFocusOverlayObject,
                    ref _focusOverlayImage,
                    "StatusFocusOverlay",
                    StatusEffectVfx.GetOrCreateFocusCornerSprite(),
                    FocusOverlayColor);
                if (focusImg != null)
                {
                    focusImg.gameObject.SetActive(true);
                }
            }
            else if (_focusOverlayImage != null)
            {
                _focusOverlayImage.gameObject.SetActive(false);
            }

            if (showShackle)
            {
                Image shackleImg = EnsureStatusOverlayImage(
                    ref _runtimeShackleOverlayObject,
                    ref _shackleOverlayImage,
                    "StatusShackleOverlay",
                    StatusEffectVfx.GetOrCreateShackleCrossSprite(),
                    ShackleOverlayColor);
                if (shackleImg != null)
                {
                    shackleImg.gameObject.SetActive(true);
                }
            }
            else if (_shackleOverlayImage != null)
            {
                _shackleOverlayImage.gameObject.SetActive(false);
            }

            if (showStealth)
            {
                Image stealthImg = EnsureStatusOverlayImage(
                    ref _runtimeStealthOverlayObject,
                    ref _stealthOverlayImage,
                    "StatusStealthOverlay",
                    StatusEffectVfx.GetOrCreateDashedFrameSprite(),
                    StealthOverlayColor);
                if (stealthImg != null)
                {
                    stealthImg.gameObject.SetActive(true);
                }
            }
            else if (_stealthOverlayImage != null)
            {
                _stealthOverlayImage.gameObject.SetActive(false);
            }

            if (showBurning)
            {
                Image burningImg = EnsureStatusOverlayImage(
                    ref _runtimeBurningOverlayObject,
                    ref _burningOverlayImage,
                    "StatusBurningOverlay",
                    StatusEffectVfx.GetOrCreateBurningFlameSprite(),
                    BurningOverlayColor);
                if (burningImg != null)
                {
                    burningImg.gameObject.SetActive(true);
                }
            }
            else if (_burningOverlayImage != null)
            {
                _burningOverlayImage.gameObject.SetActive(false);
            }

            // 同步隐身半透明淡化（约 0.45）及清除后恢复 1.0
            if (slotCanvasGroup != null)
            {
                if (_isDragging)
                {
                    slotCanvasGroup.alpha = 0.55f;
                }
                else if (!_displayAlive)
                {
                    slotCanvasGroup.alpha = 0.45f;
                }
                else
                {
                    slotCanvasGroup.alpha = showStealth ? StealthCardAlpha : 1f;
                }
            }

            if (portraitImage != null)
            {
                Color portraitColor = portraitImage.color;
                portraitColor.a = (aliveAndPresent && showStealth) ? StealthCardAlpha : 1f;
                portraitImage.color = portraitColor;
            }

            ApplyStatusOverlayPulse();
        }

        private Image EnsureStatusOverlayImage(
            ref GameObject runtimeObj,
            ref Image cachedImage,
            string objectName,
            Sprite sprite,
            Color baseColor)
        {
            if (cachedImage != null)
            {
                return cachedImage;
            }

            Transform existing = transform.Find(objectName);
            GameObject go;
            if (existing != null)
            {
                go = existing.gameObject;
            }
            else
            {
                go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
                go.transform.SetParent(transform, false);
                runtimeObj = go;
            }

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;

            Image img = go.GetComponent<Image>() ?? go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = baseColor;
            img.raycastTarget = false;
            cachedImage = img;
            return cachedImage;
        }

        private void ApplyStatusOverlayPulse()
        {
            if (_focusOverlayImage != null && _focusOverlayImage.gameObject.activeSelf)
            {
                float wave = Mathf.Sin(_statusOverlayAnimTime * 3.4f) * 0.5f + 0.5f;
                Color c = FocusOverlayColor;
                c.a = Mathf.Lerp(0.58f, 0.96f, wave);
                _focusOverlayImage.color = c;
            }

            if (_shackleOverlayImage != null && _shackleOverlayImage.gameObject.activeSelf)
            {
                float wave = Mathf.Sin(_statusOverlayAnimTime * 2.6f) * 0.5f + 0.5f;
                Color c = ShackleOverlayColor;
                c.a = Mathf.Lerp(0.68f, 0.96f, wave);
                _shackleOverlayImage.color = c;
            }

            if (_stealthOverlayImage != null && _stealthOverlayImage.gameObject.activeSelf)
            {
                float wave = Mathf.Sin(_statusOverlayAnimTime * 2.8f) * 0.5f + 0.5f;
                Color c = StealthOverlayColor;
                c.a = Mathf.Lerp(0.42f, 0.88f, wave);
                _stealthOverlayImage.color = c;
            }

            if (_burningOverlayImage != null && _burningOverlayImage.gameObject.activeSelf)
            {
                float wave = Mathf.Sin(_statusOverlayAnimTime * 6.2f) * 0.5f + 0.5f;
                Color c = BurningOverlayColor;
                c.a = Mathf.Lerp(0.54f, 0.96f, wave);
                _burningOverlayImage.color = c;
            }
        }

        private Color ResolveHpColor(float ratio)
        {
            if (ratio > 0.66f)
            {
                return hpHealthyColor;
            }

            if (ratio > 0.33f)
            {
                return hpWarningColor;
            }

            return hpCriticalColor;
        }

        private GameObject ResolveShieldBarRoot()
        {
            if (shieldBarRoot != null)
            {
                return shieldBarRoot;
            }

            if (shieldBarBackgroundImage != null)
            {
                return shieldBarBackgroundImage.gameObject;
            }

            return shieldFillImage != null ? shieldFillImage.gameObject : null;
        }

        private void SetShieldBarVisible(bool visible)
        {
            GameObject root = ResolveShieldBarRoot();
            if (root != null)
            {
                root.SetActive(visible);
            }
        }

        private void EnsurePortraitImageFallbackIfNeeded()
        {
            if (portraitImage != null || _portraitSprite == null)
            {
                return;
            }

            Transform parent = unitContentRoot != null ? unitContentRoot.transform : transform;
            var portraitObj = new GameObject(
                "PortraitImage_Runtime",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));
            portraitObj.transform.SetParent(parent, false);

            // 置于 backgroundImage 之上，且位于 hpBar / shieldBar / floatingFeedbackText / elementBorderOverlay 之下
            if (backgroundImage != null && backgroundImage.transform.parent == parent)
            {
                portraitObj.transform.SetSiblingIndex(backgroundImage.transform.GetSiblingIndex() + 1);
            }
            else
            {
                portraitObj.transform.SetAsFirstSibling();
            }

            RectTransform portraitRect = portraitObj.GetComponent<RectTransform>();
            // 居中填充立绘区域，底部留出血条与血量文字空间，顶部留出边缘余量
            portraitRect.anchorMin = new Vector2(0.06f, 0.48f);
            portraitRect.anchorMax = new Vector2(0.94f, 0.94f);
            portraitRect.offsetMin = Vector2.zero;
            portraitRect.offsetMax = Vector2.zero;
            portraitRect.pivot = new Vector2(0.5f, 0.5f);

            Image img = portraitObj.GetComponent<Image>();
            img.color = Color.white;
            img.raycastTarget = false;
            img.preserveAspect = true;

            _runtimePortraitImageObject = portraitObj;
            portraitImage = img;
        }

        private void EnsureShieldBarFallbackIfNeeded()
        {
            if (shieldFillImage != null || hpFillImage == null)
            {
                return;
            }

            RectTransform hpBgRect = hpFillImage.transform.parent as RectTransform;
            if (hpBgRect == null)
            {
                return;
            }

            if (hpBarBackgroundImage == null)
            {
                hpBarBackgroundImage = hpBgRect.GetComponent<Image>();
            }

            // 白色护盾覆盖条直接叠加在 HP 填充条之上（同父容器、位于 hpFillImage 之后），避免溢出血条边界
            var fillObj = new GameObject("ShieldOverlayFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillObj.transform.SetParent(hpBgRect, false);
            fillObj.transform.SetSiblingIndex(hpFillImage.transform.GetSiblingIndex() + 1);

            RectTransform fillRect = fillObj.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = new Vector2(0f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            fillRect.pivot = new Vector2(0f, 0.5f);

            Image fillImage = fillObj.GetComponent<Image>();
            fillImage.sprite = hpFillImage.sprite;
            fillImage.type = hpFillImage.type;
            fillImage.fillMethod = hpFillImage.fillMethod;
            fillImage.fillOrigin = hpFillImage.fillOrigin;
            fillImage.color = shieldFillColor;
            fillImage.raycastTarget = false;
            fillObj.SetActive(false);

            _runtimeShieldBarRoot = fillObj;
            shieldBarRoot = fillObj;
            shieldFillImage = fillImage;
        }

        private static void ApplyBarFill(Image fillImage, float ratio, Color fillColor)
        {
            if (fillImage == null)
            {
                return;
            }

            float clamped = Mathf.Clamp01(ratio);
            fillImage.color = fillColor;
            fillImage.fillAmount = clamped;

            RectTransform rt = fillImage.rectTransform;
            if (rt != null)
            {
                // Unity UGUI Image.Type.Filled 在未绑定 Sprite (m_Sprite == null) 时会退化为满宽绘制并忽略 fillAmount；
                // 因此当无 Sprite 或非 Filled 模式时，直接按水平锚点 [0, clamped] 驱动血条/护盾条长度。
                if (fillImage.sprite == null || fillImage.type != Image.Type.Filled)
                {
                    rt.anchorMin = new Vector2(0f, 0f);
                    rt.anchorMax = new Vector2(clamped, 1f);
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                }
                else
                {
                    rt.anchorMin = new Vector2(0f, 0f);
                    rt.anchorMax = new Vector2(1f, 1f);
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                }
            }
        }
    }
}
