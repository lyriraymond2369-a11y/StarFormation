using System;
using System.Collections;
using StarGrid.Core;
using StarGrid.Core.Character;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 飘字分类（普通伤害 / 0 伤格挡 / 治疗 / Buff 短标签 / Boss 阶段与过载）。
    /// </summary>
    public enum FloatingFeedbackKind
    {
        NormalDamage = 0,
        ZeroDamage = 1,
        Heal = 2,
        BuffTag = 3,
        BossPhaseOrOverload = 4
    }

    /// <summary>
    /// 单个九宫格槽位视图：精简展示角色图片（无图时回退显示 DisplayName）+ 血量，
    /// 并负责受击闪白、分类飘字、阵亡置灰、攻击/受击高亮与鼠标悬停事件转发。
    /// 仅通过 ICharacterBase 契约读取快照并订阅事件。
    /// </summary>
    public sealed class UnitSlotView : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IDropHandler
    {
        [Header("Slot Identity")]
        [SerializeField] private TeamSide teamSide = TeamSide.Player;
        [SerializeField, Range(1, 9)] private int slotIndex = 1;

        [Header("UI References")]
        [SerializeField] private Button slotButton;
        [SerializeField] private Image backgroundImage;
        [SerializeField] private Image borderImage;
        [SerializeField] private Image portraitImage;
        [SerializeField] private Image hpBarBackgroundImage;
        [SerializeField] private Image hpFillImage;
        [SerializeField] private GameObject shieldBarRoot;
        [SerializeField] private Image shieldBarBackgroundImage;
        [SerializeField] private Image shieldFillImage;
        [SerializeField] private GameObject unitContentRoot;
        [SerializeField] private TMP_Text slotNumberText;
        [SerializeField] private TMP_Text roleLabelText;
        [SerializeField] private TMP_Text hpText;
        [SerializeField] private TMP_Text speedText;
        [SerializeField] private TMP_Text floatingFeedbackText;
        [SerializeField] private CanvasGroup slotCanvasGroup;

        [Header("Minimal Glowing Palette")]
        [SerializeField] private Color emptyBackgroundColor = new Color(0.118f, 0.161f, 0.231f, 0.72f); // #1E293B
        [SerializeField] private Color emptyBorderColor = new Color(0.278f, 0.333f, 0.412f, 0.65f);
        [SerializeField] private Color playerBackgroundColor = new Color(0.118f, 0.227f, 0.373f, 0.90f);
        [SerializeField] private Color playerBorderColor = new Color(0.220f, 0.741f, 0.973f, 0.95f); // Cyan glow
        [SerializeField] private Color enemyBackgroundColor = new Color(0.290f, 0.133f, 0.204f, 0.90f);
        [SerializeField] private Color enemyBorderColor = new Color(0.984f, 0.443f, 0.522f, 0.95f); // Rose glow
        [SerializeField] private Color actingHighlightColor = new Color(0.992f, 0.878f, 0.278f, 1.0f); // Gold glow
        [SerializeField] private Color targetHighlightColor = new Color(0.976f, 0.451f, 0.086f, 1.0f); // Orange-crimson target glow
        [SerializeField] private Color selectedHighlightColor = new Color(0.204f, 0.827f, 0.600f, 1.0f); // Emerald glow
        [SerializeField] private Color dropTargetHighlightColor = new Color(0.984f, 0.749f, 0.141f, 1.0f); // Amber drop glow
        [SerializeField] private Color hitFlashColor = new Color(1.0f, 1.0f, 1.0f, 0.95f);
        [SerializeField] private Color defeatedBackgroundColor = new Color(0.145f, 0.165f, 0.200f, 0.60f);
        [SerializeField] private Color defeatedBorderColor = new Color(0.392f, 0.455f, 0.545f, 0.55f);
        [SerializeField] private Color hpHealthyColor = new Color(0.133f, 0.773f, 0.369f, 1.0f);
        [SerializeField] private Color hpWarningColor = new Color(0.961f, 0.620f, 0.043f, 1.0f);
        [SerializeField] private Color hpCriticalColor = new Color(0.937f, 0.267f, 0.267f, 1.0f);
        [SerializeField] private Color barTrackBackgroundColor = new Color(0.055f, 0.082f, 0.145f, 0.92f); // 深色背景槽 #0E1525
        [SerializeField] private Color shieldFillColor = new Color(0.220f, 0.882f, 0.973f, 1.0f); // 青蓝护盾条 #38E1F8
        [SerializeField] private bool hideShieldBarWhenEmpty = true;

        [Header("Floating Feedback Palette")]
        [SerializeField] private Color floatingDamageColor = new Color(0.973f, 0.443f, 0.443f, 1.0f); // #F87171
        [SerializeField] private Color floatingZeroDamageColor = new Color(0.886f, 0.910f, 0.941f, 1.0f); // #E2E8F0
        [SerializeField] private Color floatingHealColor = new Color(0.204f, 0.827f, 0.600f, 1.0f); // #34D399
        [SerializeField] private Color floatingBuffTagColor = new Color(0.984f, 0.749f, 0.141f, 1.0f); // #FBBF24
        [SerializeField] private Color floatingOverloadColor = new Color(0.753f, 0.518f, 0.988f, 1.0f); // #C084FC

        private ICharacterBase _boundUnit;
        private string _displayTitleOverride;
        private Sprite _portraitSprite;
        private bool _replayMode;
        private bool _isActing;
        private bool _isTargetHighlighted;
        private bool _isSelected;
        private bool _isDropTargetHighlighted;
        private bool _dragEnabled;
        private bool _isDragging;
        private int _suppressClickUntilFrame = -1;
        private bool _displayAlive;
        private int _displayHp;
        private int _displayMaxHp;
        private int _displayShield;
        private int _displayMaxShield;
        private float _displayHpRatio;
        private float _displayShieldRatio;
        private int _displaySpeed;
        private GameObject _runtimeShieldBarRoot;
        private Coroutine _hitFlashRoutine;
        private Coroutine _floatingTextRoutine;

        public TeamSide TeamSide => teamSide;
        public int SlotIndex => slotIndex;
        public ICharacterBase BoundUnit => _boundUnit;
        public bool HasUnit => _boundUnit != null;
        public Sprite PortraitSprite => _portraitSprite;
        public bool IsDragEnabled => _dragEnabled;
        public bool IsDragging => _isDragging;
        public int DisplayHp => _displayHp;
        public int DisplayMaxHp => _displayMaxHp;
        public int DisplayShield => _displayShield;
        public int DisplayMaxShield => _displayMaxShield;
        public float DisplayHpRatio => _displayHpRatio;
        public float DisplayShieldRatio => _displayShieldRatio;
        public bool IsShieldBarVisible => ResolveShieldBarRoot() != null && ResolveShieldBarRoot().activeSelf;
        public bool DisplayAlive => _displayAlive;

        public event Action<UnitSlotView> Clicked;
        public event Action<UnitSlotView, Vector2> Hovered;
        public event Action<UnitSlotView> HoverExited;
        public event Action<UnitSlotView, PointerEventData> DragStarted;
        public event Action<UnitSlotView, PointerEventData> Dragging;
        public event Action<UnitSlotView, PointerEventData> DragEnded;
        public event Action<UnitSlotView, PointerEventData> DroppedOnSlot;
        public event Action<UnitSlotView> DragPointerEntered;
        public event Action<UnitSlotView> DragPointerExited;

        private void Awake()
        {
            if (slotButton != null)
            {
                slotButton.onClick.AddListener(HandleSlotClicked);
            }

            if (floatingFeedbackText != null)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }

            RefreshSlotNumberLabel();
        }

        private void OnDisable()
        {
            if (_isDragging)
            {
                _isDragging = false;
                _isDropTargetHighlighted = false;
                RefreshVisualState();
                DragEnded?.Invoke(this, null);
            }
            else if (_isDropTargetHighlighted)
            {
                _isDropTargetHighlighted = false;
                RefreshVisualState();
            }
        }

        private void OnDestroy()
        {
            if (slotButton != null)
            {
                slotButton.onClick.RemoveListener(HandleSlotClicked);
            }

            UnbindUnit();

            if (_runtimeShieldBarRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeShieldBarRoot);
                }
                else
                {
                    DestroyImmediate(_runtimeShieldBarRoot);
                }

                _runtimeShieldBarRoot = null;
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_dragEnabled)
            {
                DragPointerEntered?.Invoke(this);
            }

            if (_boundUnit != null && eventData != null)
            {
                Hovered?.Invoke(this, eventData.position);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_dragEnabled)
            {
                DragPointerExited?.Invoke(this);
            }

            HoverExited?.Invoke(this);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_dragEnabled
                || _boundUnit == null
                || eventData == null
                || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _isDragging = true;
            _suppressClickUntilFrame = Time.frameCount + 1;
            RefreshVisualState();
            DragStarted?.Invoke(this, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _suppressClickUntilFrame = Time.frameCount + 1;
            Dragging?.Invoke(this, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;
            _suppressClickUntilFrame = Time.frameCount;
            RefreshVisualState();
            DragEnded?.Invoke(this, eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (!_dragEnabled)
            {
                return;
            }

            DroppedOnSlot?.Invoke(this, eventData);
        }

        /// <summary>
        /// 配置该槽位所属阵营与核心层逻辑编号（1..9）。
        /// </summary>
        public void ConfigureSlot(TeamSide side, int index)
        {
            teamSide = side;
            slotIndex = Mathf.Clamp(index, GridSlotMapping.MinSlotIndex, GridSlotMapping.MaxSlotIndex);
            RefreshSlotNumberLabel();
            RefreshVisualState();
        }

        /// <summary>
        /// 设置是否处于战斗回放模式：回放期暂停核心事件的瞬时覆盖，改由事件流逐条驱动表现。
        /// </summary>
        public void SetReplayMode(bool isReplayMode)
        {
            _replayMode = isReplayMode;
        }

        /// <summary>
        /// 绑定角色接口实例并订阅生命周期与血量事件（支持可选角色立绘，无图自动回退 DisplayName）。
        /// </summary>
        public void BindUnit(ICharacterBase unit, string displayTitleOverride = null, Sprite portraitSprite = null)
        {
            UnbindUnit();

            _boundUnit = unit;
            _displayTitleOverride = displayTitleOverride;
            _portraitSprite = portraitSprite;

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

            StopFeedbackCoroutines();
            RefreshVisualState();
        }

        /// <summary>
        /// 立即从已绑定单位的只读属性同步显示快照。
        /// </summary>
        public void SyncFromBoundUnit()
        {
            if (_boundUnit == null)
            {
                RefreshVisualState();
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
            RefreshVisualState();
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
            RefreshVisualState();
        }

        /// <summary>
        /// 设置当前出手高亮态。
        /// </summary>
        public void SetActingHighlight(bool active)
        {
            _isActing = active;
            RefreshVisualState();
        }

        /// <summary>
        /// 设置受击目标高亮态（与出手高亮区分，便于辨识“谁打谁”）。
        /// </summary>
        public void SetTargetHighlight(bool active)
        {
            _isTargetHighlighted = active;
            RefreshVisualState();
        }

        /// <summary>
        /// 设置布阵选中高亮态。
        /// </summary>
        public void SetSelectedHighlight(bool selected)
        {
            _isSelected = selected;
            RefreshVisualState();
        }

        /// <summary>
        /// 启用或禁用该槽位的布阵拖拽交互（仅布阵弹窗棋盘开启，主战斗棋盘保持关闭）。
        /// </summary>
        public void SetDragEnabled(bool enabled)
        {
            _dragEnabled = enabled;
            if (!enabled)
            {
                CancelDragVisual();
            }
        }

        /// <summary>
        /// 设置拖拽悬停投放目标高亮态。
        /// </summary>
        public void SetDropTargetHighlight(bool highlighted)
        {
            if (_isDropTargetHighlighted == highlighted)
            {
                return;
            }

            _isDropTargetHighlighted = highlighted;
            RefreshVisualState();
        }

        /// <summary>
        /// 清除本槽位的拖拽态与投放高亮态。
        /// </summary>
        public void CancelDragVisual()
        {
            _isDragging = false;
            _isDropTargetHighlighted = false;
            RefreshVisualState();
        }

        /// <summary>
        /// 播放受击闪白、分类伤害飘字并更新血量、实时护盾与阵亡态。
        /// </summary>
        public void PlayHitFeedback(
            int actualDamage,
            int remainingHp,
            bool defeated,
            string customLabel = null,
            FloatingFeedbackKind? feedbackKindOverride = null,
            int? remainingShield = null,
            int maxShield = 0)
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
                (actualDamage > 0 ? FloatingFeedbackKind.NormalDamage : FloatingFeedbackKind.ZeroDamage);

            string label;
            if (!string.IsNullOrEmpty(customLabel))
            {
                label = customLabel;
            }
            else if (actualDamage <= 0)
            {
                label = "0 格挡";
            }
            else
            {
                label = $"-{actualDamage}";
            }

            PlayCategorizedFloatingText(label, kind);

            if (isActiveAndEnabled && backgroundImage != null)
            {
                if (_hitFlashRoutine != null)
                {
                    StopCoroutine(_hitFlashRoutine);
                }

                _hitFlashRoutine = StartCoroutine(HitFlashCoroutine());
            }
        }

        /// <summary>
        /// 播放回合续航等青绿治疗飘字并更新血量与护盾快照。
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
            string label = string.IsNullOrWhiteSpace(tagLabel)
                ? $"+{healAmount}"
                : $"{tagLabel} +{healAmount}";
            PlayCategorizedFloatingText(label, FloatingFeedbackKind.Heal);
        }

        /// <summary>
        /// 按分类颜色播放飘字（伤害 / 0 伤 / 治疗 / Buff 标签 / Boss 过载）。
        /// </summary>
        public void PlayCategorizedFloatingText(string message, FloatingFeedbackKind kind)
        {
            ShowFloatingText(message, ResolveFloatingColor(kind));
        }

        /// <summary>
        /// 显示简短的状态飘字（如闪避、过载等）。
        /// </summary>
        public void ShowFloatingText(string message, Color color)
        {
            if (floatingFeedbackText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            floatingFeedbackText.text = message;
            floatingFeedbackText.color = color;
            floatingFeedbackText.gameObject.SetActive(true);

            if (isActiveAndEnabled)
            {
                if (_floatingTextRoutine != null)
                {
                    StopCoroutine(_floatingTextRoutine);
                }

                _floatingTextRoutine = StartCoroutine(HideFloatingTextCoroutine());
            }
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

        private Color ResolveFloatingColor(FloatingFeedbackKind kind)
        {
            switch (kind)
            {
                case FloatingFeedbackKind.NormalDamage:
                    return floatingDamageColor;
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

        private void HandleSlotClicked()
        {
            if (_isDragging || Time.frameCount <= _suppressClickUntilFrame)
            {
                return;
            }

            Clicked?.Invoke(this);
        }

        private void HandleUnitHpChanged(ICharacterBase unit, int previousHp, int currentHp)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayHp = currentHp;
            _displayMaxHp = unit.MaxHp;
            _displayAlive = unit.IsAlive && currentHp > 0;
            RefreshVisualState();
        }

        private void HandleUnitDied(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayHp = 0;
            _displayShield = 0;
            _displayMaxShield = 0;
            _displayAlive = false;
            _isActing = false;
            _isTargetHighlighted = false;
            RefreshVisualState();
        }

        private void HandleUnitShieldChanged(ICharacterBase unit, int previousShield, int currentShield)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayShield = _displayAlive ? Mathf.Max(0, currentShield) : 0;
            _displayMaxShield = _displayShield > 0
                ? Mathf.Max(_displayShield, unit.MaxShield)
                : 0;
            RefreshVisualState();
        }

        private void HandleUnitTurnStarted(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            SetActingHighlight(true);
        }

        private void HandleUnitTurnEnded(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            SetActingHighlight(false);
        }

        private void HandleUnitSlotChanged(ICharacterBase unit, int previousSlot, int currentSlot)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void RefreshSlotNumberLabel()
        {
            if (slotNumberText != null)
            {
                slotNumberText.text = slotIndex.ToString();
            }
        }

        private void RefreshVisualState()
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
                speedText.text = string.Empty;
                speedText.gameObject.SetActive(false);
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
                ApplyBarFill(hpFillImage, 0f, hpHealthyColor);
                ApplyBarFill(shieldFillImage, 0f, shieldFillColor);
                SetShieldBarVisible(false);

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

                return;
            }

            string displayName = !string.IsNullOrEmpty(_displayTitleOverride)
                ? _displayTitleOverride
                : CharacterProfileCatalog.ResolveForUnit(_boundUnit).DisplayName;

            bool hasPortrait = portraitImage != null && _portraitSprite != null;
            if (portraitImage != null)
            {
                portraitImage.sprite = _portraitSprite;
                portraitImage.gameObject.SetActive(hasPortrait);
            }

            if (roleLabelText != null)
            {
                roleLabelText.text = displayName;
                roleLabelText.gameObject.SetActive(!hasPortrait);
            }

            EnsureShieldBarFallbackIfNeeded();

            int safeMaxHp = Mathf.Max(1, _displayMaxHp);
            float hpRatio = Mathf.Clamp01((float)_displayHp / safeMaxHp);
            _displayHpRatio = hpRatio;

            if (hpBarBackgroundImage != null)
            {
                hpBarBackgroundImage.color = barTrackBackgroundColor;
            }

            ApplyBarFill(hpFillImage, hpRatio, ResolveHpColor(hpRatio));

            bool hasShield = _displayAlive && _displayShield > 0;
            int shieldDenominator = Mathf.Max(1, Mathf.Max(safeMaxHp, _displayMaxShield));
            float shieldRatio = hasShield ? Mathf.Clamp01((float)_displayShield / shieldDenominator) : 0f;
            _displayShieldRatio = shieldRatio;

            if (shieldBarBackgroundImage != null)
            {
                shieldBarBackgroundImage.color = barTrackBackgroundColor;
            }

            bool showShieldBar = hasShield || !hideShieldBarWhenEmpty;
            SetShieldBarVisible(showShieldBar);
            ApplyBarFill(shieldFillImage, shieldRatio, shieldFillColor);

            if (hpText != null)
            {
                hpText.text = hasShield
                    ? $"{_displayHp}/{safeMaxHp} (+{_displayShield})"
                    : $"{_displayHp}/{safeMaxHp}";
            }

            if (backgroundImage != null)
            {
                if (!_displayAlive)
                {
                    backgroundImage.color = defeatedBackgroundColor;
                }
                else
                {
                    backgroundImage.color = teamSide == TeamSide.Player
                        ? playerBackgroundColor
                        : enemyBackgroundColor;
                }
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

        private void EnsureShieldBarFallbackIfNeeded()
        {
            if (shieldFillImage != null || hpFillImage == null)
            {
                return;
            }

            RectTransform hpBgRect = hpFillImage.transform.parent as RectTransform;
            RectTransform unitRootRect = hpBgRect != null ? hpBgRect.parent as RectTransform : null;
            if (hpBgRect == null || unitRootRect == null)
            {
                return;
            }

            if (hpBarBackgroundImage == null)
            {
                hpBarBackgroundImage = hpBgRect.GetComponent<Image>();
            }

            var bgObj = new GameObject("ShieldBarBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bgObj.transform.SetParent(unitRootRect, false);
            bgObj.transform.SetSiblingIndex(hpBgRect.GetSiblingIndex() + 1);

            RectTransform bgRect = bgObj.GetComponent<RectTransform>();
            float gap = 0.015f;
            float shieldHeight = 0.065f;
            float maxY = Mathf.Max(shieldHeight + 0.01f, hpBgRect.anchorMin.y - gap);
            float minY = Mathf.Max(0.01f, maxY - shieldHeight);
            bgRect.anchorMin = new Vector2(hpBgRect.anchorMin.x, minY);
            bgRect.anchorMax = new Vector2(hpBgRect.anchorMax.x, maxY);
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
            bgRect.pivot = new Vector2(0.5f, 0.5f);

            Image bgImage = bgObj.GetComponent<Image>();
            bgImage.color = barTrackBackgroundColor;
            bgImage.raycastTarget = false;

            var fillObj = new GameObject("ShieldFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillObj.transform.SetParent(bgObj.transform, false);

            RectTransform fillRect = fillObj.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = new Vector2(0f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            fillRect.pivot = new Vector2(0.5f, 0.5f);

            Image fillImage = fillObj.GetComponent<Image>();
            fillImage.color = shieldFillColor;
            fillImage.raycastTarget = false;

            _runtimeShieldBarRoot = bgObj;
            shieldBarRoot = bgObj;
            shieldBarBackgroundImage = bgImage;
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

        private IEnumerator HitFlashCoroutine()
        {
            if (backgroundImage != null)
            {
                backgroundImage.color = hitFlashColor;
            }

            yield return new WaitForSeconds(0.12f);

            _hitFlashRoutine = null;
            RefreshVisualState();
        }

        private IEnumerator HideFloatingTextCoroutine()
        {
            yield return new WaitForSeconds(0.75f);

            if (floatingFeedbackText != null)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }

            _floatingTextRoutine = null;
        }

        private void StopFeedbackCoroutines()
        {
            if (_hitFlashRoutine != null)
            {
                StopCoroutine(_hitFlashRoutine);
                _hitFlashRoutine = null;
            }

            if (_floatingTextRoutine != null)
            {
                StopCoroutine(_floatingTextRoutine);
                _floatingTextRoutine = null;
            }

            if (floatingFeedbackText != null)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }
        }
    }
}
