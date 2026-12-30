using System;
using StarGrid.Core;
using StarGrid.Core.Character;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 飘字分类（普通伤害 / 0 伤格挡 / 治疗 / Buff 短标签 / Boss 阶段与过载 / 暴击 / 格挡 / 破击 / 护盾吸收）。
    /// </summary>
    public enum FloatingFeedbackKind
    {
        NormalDamage = 0,
        ZeroDamage = 1,
        Heal = 2,
        BuffTag = 3,
        BossPhaseOrOverload = 4,
        CritDamage = 5,
        BlockDamage = 6,
        PierceDamage = 7,
        ShieldAbsorb = 8
    }

    /// <summary>
    /// 单个九宫格槽位视图：精简展示角色图片（无图时回退显示 DisplayName）+ 血量，
    /// 并负责受击闪白、分类飘字、阵亡置灰、攻击/受击高亮与鼠标悬停事件转发。
    /// 仅通过 ICharacterBase 契约读取快照并订阅事件。
    /// </summary>
    public sealed partial class UnitSlotView : MonoBehaviour,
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
        [SerializeField] private Image elementBorderOverlay;
        [SerializeField] private Image portraitImage;
        [SerializeField] private Image hpBarBackgroundImage;
        [SerializeField] private Image hpDelayFillImage;
        [SerializeField] private Image hpFillImage;
        [SerializeField] private Image hitFlashOverlayImage;
        [SerializeField] private RectTransform shakeTargetRect;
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
        [SerializeField] private Color actingHighlightColor = new Color(0.996f, 0.941f, 0.541f, 1.0f); // #FEF08A 亮金白，便于与火元素边框 #F97316 区分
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
        [SerializeField] private Color shieldFillColor = new Color(0.949f, 0.969f, 1.0f, 0.92f); // 高对比白色护盾覆盖条 #F2F7FF (Alpha 0.92)
        [SerializeField] private bool hideShieldBarWhenEmpty = true;

        [Header("Floating Feedback Palette")]
        [SerializeField] private Color floatingDamageColor = new Color(0.973f, 0.443f, 0.443f, 1.0f); // #F87171
        [SerializeField] private Color floatingCritColor = new Color(1.0f, 0.690f, 0.125f, 1.0f); // #FFB020 金橙暴击
        [SerializeField] private Color floatingBlockColor = new Color(0.220f, 0.741f, 0.973f, 1.0f); // #38BDF8 青蓝格挡
        [SerializeField] private Color floatingPierceColor = new Color(0.910f, 0.475f, 0.976f, 1.0f); // #E879F9 品红破击
        [SerializeField] private Color floatingShieldAbsorbColor = new Color(0.404f, 0.910f, 0.976f, 1.0f); // #67E8F9 护盾吸收
        [SerializeField] private Color floatingZeroDamageColor = new Color(0.886f, 0.910f, 0.941f, 1.0f); // #E2E8F0
        [SerializeField] private Color floatingHealColor = new Color(0.204f, 0.827f, 0.600f, 1.0f); // #34D399
        [SerializeField] private Color floatingBuffTagColor = new Color(0.984f, 0.749f, 0.141f, 1.0f); // #FBBF24
        [SerializeField] private Color floatingOverloadColor = new Color(0.753f, 0.518f, 0.988f, 1.0f); // #C084FC

        [Header("T19 Combat Feedback Settings")]
        [SerializeField] private bool feedbackEnabled = true;
        [SerializeField] private Color hpDelayFillColor = new Color(1.0f, 0.953f, 0.769f, 0.90f); // #FFF3C4 柔和浅黄白残影
        [SerializeField, Min(0f)] private float hpDelayHoldDuration = 0.15f;
        [SerializeField, Min(0.1f)] private float hpDelayCatchUpSpeed = 1.5f;
        [SerializeField, Range(0.05f, 0.25f)] private float hitFlashDuration = 0.10f;
        [SerializeField, Range(0f, 1f)] private float hitFlashOverlayAlpha = 0.55f;
        [SerializeField, Range(0f, 20f)] private float hitShakeAmplitude = 6f;
        [SerializeField, Range(0f, 20f)] private float heavyHitShakeAmplitude = 8f;
        [SerializeField, Range(0.04f, 0.30f)] private float hitShakeDuration = 0.12f;
        [SerializeField, Min(0.15f)] private float floatingTextDuration = 1.35f;
        [SerializeField, Min(12f)] private float floatingTextRiseDistance = 46f;
        [SerializeField, Range(1.0f, 1.8f)] private float floatingCritScale = 1.32f;

        private const string ElementBorderShaderName = "UI/ElementAttachBorder";
        public const int ElementBorderModeBreath = 0;
        public const int ElementBorderModeHydro = 1;
        public const int ElementBorderModeElectro = 2;
        public const int ElementBorderModePyro = 3;
        public const int ElementBorderModeCryo = 4;

        private static readonly Color ElementBorderFrozenColor = new Color32(0xBA, 0xE6, 0xFD, 0xFF); // #BAE6FD
        private static readonly Color ElementBorderHydroColor = new Color32(0x38, 0xBD, 0xF8, 0xFF);  // #38BDF8
        private static readonly Color ElementBorderElectroColor = new Color32(0xA8, 0x55, 0xF7, 0xFF); // #A855F7
        private static readonly Color ElementBorderPyroColor = new Color32(0xF9, 0x73, 0x16, 0xFF);   // #F97316
        private static readonly Color ElementBorderDendroColor = new Color32(0x4A, 0xDE, 0x80, 0xFF); // #4ADE80

        private static readonly int ElementBorderColorPropId = Shader.PropertyToID("_Color");
        private static readonly int ElementBorderSecondaryColorPropId = Shader.PropertyToID("_SecondaryColor");
        private static readonly int ElementBorderWidthPropId = Shader.PropertyToID("_BorderWidth");
        private static readonly int ElementBorderAnimSpeedPropId = Shader.PropertyToID("_AnimSpeed");
        private static readonly int ElementBorderPatternModePropId = Shader.PropertyToID("_PatternMode");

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
        private GameObject _runtimePortraitImageObject;
        private GameObject _runtimeShieldBarRoot;
        private GameObject _runtimeHpDelayFillObject;
        private GameObject _runtimeHitFlashOverlayObject;
        private GameObject _runtimeElementBorderOverlayObject;
        private GameObject _runtimeFocusOverlayObject;
        private Image _focusOverlayImage;
        private GameObject _runtimeShackleOverlayObject;
        private Image _shackleOverlayImage;
        private GameObject _runtimeStealthOverlayObject;
        private Image _stealthOverlayImage;
        private GameObject _runtimeBurningOverlayObject;
        private Image _burningOverlayImage;
        private Material _elementBorderMaterial;
        private bool _elementBorderActive;
        private Color _elementBorderPrimaryColor = Color.clear;
        private int _elementBorderPatternMode;
        private float _elementBorderFallbackTime;
        private bool _forceElementBorderFallback;
        private bool _hasReplayElementState;
        private ElementType _replayAttachedElement;
        private bool _replayIsFrozen;
        private bool _hasReplayStatusState;
        private bool _replayIsFocused;
        private bool _replayIsShackled;
        private bool _replayIsStealthed;
        private bool _replayIsBurning;
        private float _statusOverlayAnimTime;
        private const float StealthCardAlpha = 0.45f;
        private static readonly Color FocusOverlayColor = new Color(1.000f, 0.800f, 0.240f, 0.92f);
        private static readonly Color ShackleOverlayColor = new Color(0.680f, 0.340f, 0.980f, 0.90f);
        private static readonly Color StealthOverlayColor = new Color(0.700f, 0.900f, 1.000f, 0.82f);
        private static readonly Color BurningOverlayColor = new Color(1.000f, 0.420f, 0.169f, 0.88f);
        private float _feedbackSpeedMultiplier = 1f;
        private float _hpDelayRatio;
        private float _hpDelayHoldTimer;
        private bool _hpDelayAnimating;
        private bool _hasInitializedHpDelay;
        private bool _isHitFlashing;
        private float _hitFlashRemaining;
        private Color _backgroundBaselineColor;
        private bool _hasBackgroundBaselineColor;
        private readonly UiMicroShake _microShake = new UiMicroShake();
        private FloatingCombatTextPool _sharedFloatingTextPool;
        private FloatingCombatTextPool _localFloatingTextPool;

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
        public float DisplayHpDelayRatio => _hpDelayRatio;
        public float DisplayShieldRatio => _displayShieldRatio;
        public bool IsShieldBarVisible => ResolveShieldBarRoot() != null && ResolveShieldBarRoot().activeSelf;
        public bool DisplayAlive => _displayAlive;
        public bool IsFeedbackEnabled => feedbackEnabled;
        public bool IsHpDelayAnimating => _hpDelayAnimating;
        public bool IsHitFlashing => _isHitFlashing;
        public bool IsMicroShaking => _microShake.IsActive;
        public int LocalActiveFloatingTextCount => _localFloatingTextPool != null ? _localFloatingTextPool.ActiveCount : 0;
        public Image ResolvedPortraitImage => portraitImage;
        public Image ResolvedHpDelayFillImage => hpDelayFillImage;
        public Image ResolvedElementBorderOverlay => elementBorderOverlay;
        public bool IsElementBorderVisible => elementBorderOverlay != null && elementBorderOverlay.gameObject.activeSelf;
        public bool IsStatusFocusedVisible => _focusOverlayImage != null && _focusOverlayImage.gameObject.activeSelf;
        public bool IsStatusShackledVisible => _shackleOverlayImage != null && _shackleOverlayImage.gameObject.activeSelf;
        public bool IsStatusStealthedVisible => _stealthOverlayImage != null && _stealthOverlayImage.gameObject.activeSelf;
        public bool IsStatusBurningVisible => _burningOverlayImage != null && _burningOverlayImage.gameObject.activeSelf;
        public Color CurrentElementBorderColor => _elementBorderPrimaryColor;
        public int CurrentElementBorderPatternMode => _elementBorderPatternMode;
        public bool IsUsingElementBorderShader => _elementBorderMaterial != null;
        public TMP_Text FloatingFeedbackTemplate => floatingFeedbackText != null
            ? floatingFeedbackText
            : (roleLabelText != null ? roleLabelText : hpText);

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
            // 兼容旧场景 YAML 中已序列化的青蓝护盾色，运行时自动升级为高对比白色覆盖条 #F2F7FF (Alpha 0.92)
            if (Mathf.Abs(shieldFillColor.r - 0.220f) < 0.02f
                && Mathf.Abs(shieldFillColor.g - 0.882f) < 0.02f
                && Mathf.Abs(shieldFillColor.b - 0.973f) < 0.02f)
            {
                shieldFillColor = new Color(0.949f, 0.969f, 1.0f, 0.92f);
            }

            if (slotButton != null)
            {
                slotButton.onClick.AddListener(HandleSlotClicked);
            }

            if (portraitImage != null)
            {
                portraitImage.preserveAspect = true;
            }

            if (floatingFeedbackText != null)
            {
                floatingFeedbackText.gameObject.SetActive(false);
            }

            if (hitFlashOverlayImage != null)
            {
                hitFlashOverlayImage.raycastTarget = false;
                hitFlashOverlayImage.gameObject.SetActive(false);
            }

            if (elementBorderOverlay != null)
            {
                elementBorderOverlay.raycastTarget = false;
                elementBorderOverlay.gameObject.SetActive(false);
            }

            RefreshSlotNumberLabel();
        }

        private void Update()
        {
            StepFeedback(Time.deltaTime);
        }

        private void OnDisable()
        {
            ResetCombatFeedback();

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

            _localFloatingTextPool?.Dispose();
            _localFloatingTextPool = null;
            _sharedFloatingTextPool = null;

            DestroyRuntimeObject(ref _runtimePortraitImageObject);
            DestroyRuntimeObject(ref _runtimeShieldBarRoot);
            DestroyRuntimeObject(ref _runtimeHpDelayFillObject);
            DestroyRuntimeObject(ref _runtimeHitFlashOverlayObject);
            DestroyElementBorderMaterial();
            DestroyRuntimeObject(ref _runtimeElementBorderOverlayObject);
            DestroyRuntimeObject(ref _runtimeFocusOverlayObject);
            _focusOverlayImage = null;
            DestroyRuntimeObject(ref _runtimeShackleOverlayObject);
            _shackleOverlayImage = null;
            DestroyRuntimeObject(ref _runtimeStealthOverlayObject);
            _stealthOverlayImage = null;
            DestroyRuntimeObject(ref _runtimeBurningOverlayObject);
            _burningOverlayImage = null;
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
        /// 切换回放模式时重置回放态元素快照，离开回放时立即恢复实时元素边框。
        /// </summary>
        public void SetReplayMode(bool isReplayMode)
        {
            _replayMode = isReplayMode;
            _hasReplayElementState = false;
            _replayAttachedElement = ElementType.None;
            _replayIsFrozen = false;
            _hasReplayStatusState = false;
            _replayIsFocused = false;
            _replayIsShackled = false;
            _replayIsStealthed = false;
            _replayIsBurning = false;
            RefreshElementBorderOverlay();
            RefreshStatusEffectOverlays();
        }

        /// <summary>
        /// 进入战斗回放模式并清空上一轮残留的回放元素快照。
        /// </summary>
        public void BeginReplay()
        {
            SetReplayMode(true);
        }

        /// <summary>
        /// 离开战斗回放模式、清空回放元素快照并立即刷新为绑定单位的实时元素边框状态。
        /// </summary>
        public void EndReplay()
        {
            SetReplayMode(false);
        }

        /// <summary>
        /// 在战斗回放期按当前事件快照同步本槽位的元素附着与冻结动态边框。
        /// </summary>
        public void ApplyReplayElementState(ElementType attachedElement, bool isFrozen)
        {
            _hasReplayElementState = true;
            _replayAttachedElement = attachedElement;
            _replayIsFrozen = isFrozen;
            RefreshElementBorderOverlay();
        }

        /// <summary>
        /// 在战斗回放期按当前事件快照同步本槽位的【集中 / 灵力枷锁 / 隐身 / 燃烧】常驻视觉。
        /// </summary>
        public void ApplyReplayStatusState(bool isFocused, bool isShackled, bool isStealthed, bool isBurning = false)
        {
            _hasReplayStatusState = true;
            _replayIsFocused = isFocused;
            _replayIsShackled = isShackled;
            _replayIsStealthed = isStealthed;
            _replayIsBurning = isBurning;
            RefreshStatusEffectOverlays();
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

        private static void DestroyRuntimeObject(ref GameObject runtimeObj)
        {
            if (runtimeObj == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(runtimeObj);
            }
            else
            {
                DestroyImmediate(runtimeObj);
            }

            runtimeObj = null;
        }
    }
}
