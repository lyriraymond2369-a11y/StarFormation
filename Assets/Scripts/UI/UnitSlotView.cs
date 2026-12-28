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

        private void HandleUnitElementAttachmentChanged(ICharacterBase unit, ElementType previousElement, ElementType currentElement)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void HandleUnitFreezeStateChanged(ICharacterBase unit, bool isFrozen)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void HandleUnitBurningStateChanged(ICharacterBase unit, bool isBurning)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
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
