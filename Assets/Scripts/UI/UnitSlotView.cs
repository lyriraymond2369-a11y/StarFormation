using System;
using System.Collections;
using StarGrid.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 单个九宫格槽位视图：展示槽位编号、职业简称、HP 条与数值、速度值，
    /// 并负责受击闪白、飘字、阵亡置灰与当前出手高亮等纯表现反馈。
    /// 仅通过 ICharacterBase 契约读取快照并订阅事件。
    /// </summary>
    public sealed class UnitSlotView : MonoBehaviour
    {
        [Header("Slot Identity")]
        [SerializeField] private TeamSide teamSide = TeamSide.Player;
        [SerializeField, Range(1, 9)] private int slotIndex = 1;

        [Header("UI References")]
        [SerializeField] private Button slotButton;
        [SerializeField] private Image backgroundImage;
        [SerializeField] private Image borderImage;
        [SerializeField] private Image hpFillImage;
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
        [SerializeField] private Color selectedHighlightColor = new Color(0.204f, 0.827f, 0.600f, 1.0f); // Emerald glow
        [SerializeField] private Color hitFlashColor = new Color(1.0f, 1.0f, 1.0f, 0.95f);
        [SerializeField] private Color defeatedBackgroundColor = new Color(0.145f, 0.165f, 0.200f, 0.60f);
        [SerializeField] private Color defeatedBorderColor = new Color(0.392f, 0.455f, 0.545f, 0.55f);
        [SerializeField] private Color hpHealthyColor = new Color(0.133f, 0.773f, 0.369f, 1.0f);
        [SerializeField] private Color hpWarningColor = new Color(0.961f, 0.620f, 0.043f, 1.0f);
        [SerializeField] private Color hpCriticalColor = new Color(0.937f, 0.267f, 0.267f, 1.0f);

        private ICharacterBase _boundUnit;
        private string _displayTitleOverride;
        private bool _replayMode;
        private bool _isActing;
        private bool _isSelected;
        private bool _displayAlive;
        private int _displayHp;
        private int _displayMaxHp;
        private int _displaySpeed;
        private Coroutine _hitFlashRoutine;
        private Coroutine _floatingTextRoutine;

        public TeamSide TeamSide => teamSide;
        public int SlotIndex => slotIndex;
        public ICharacterBase BoundUnit => _boundUnit;
        public bool HasUnit => _boundUnit != null;

        public event Action<UnitSlotView> Clicked;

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

        private void OnDestroy()
        {
            if (slotButton != null)
            {
                slotButton.onClick.RemoveListener(HandleSlotClicked);
            }

            UnbindUnit();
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
        /// 设置是否处于战斗回放模式：回放期暂停核心事件的瞬时覆盖，改由 ActionLog 逐条驱动表现。
        /// </summary>
        public void SetReplayMode(bool isReplayMode)
        {
            _replayMode = isReplayMode;
        }

        /// <summary>
        /// 绑定角色接口实例并订阅生命周期与血量事件。
        /// </summary>
        public void BindUnit(ICharacterBase unit, string displayTitleOverride = null)
        {
            UnbindUnit();

            _boundUnit = unit;
            _displayTitleOverride = displayTitleOverride;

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
                _boundUnit = null;
            }

            _displayTitleOverride = null;
            _isActing = false;
            _displayAlive = false;
            _displayHp = 0;
            _displayMaxHp = 0;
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
            RefreshVisualState();
        }

        /// <summary>
        /// 在战斗回放期按战报记录更新本槽位的血量与存活展示。
        /// </summary>
        public void ApplyReplaySnapshot(int currentHp, int maxHp, bool isAlive)
        {
            _displayMaxHp = Mathf.Max(1, maxHp);
            _displayHp = Mathf.Clamp(currentHp, 0, _displayMaxHp);
            _displayAlive = isAlive && _displayHp > 0;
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
        /// 设置布阵选中高亮态。
        /// </summary>
        public void SetSelectedHighlight(bool selected)
        {
            _isSelected = selected;
            RefreshVisualState();
        }

        /// <summary>
        /// 播放受击闪白、伤害飘字并更新血量与阵亡态。
        /// </summary>
        public void PlayHitFeedback(int actualDamage, int remainingHp, bool defeated, string customLabel = null)
        {
            if (_boundUnit == null)
            {
                return;
            }

            ApplyReplaySnapshot(remainingHp, _displayMaxHp > 0 ? _displayMaxHp : _boundUnit.MaxHp, !defeated);

            string label;
            if (!string.IsNullOrEmpty(customLabel))
            {
                label = customLabel;
            }
            else if (actualDamage <= 0)
            {
                label = "0";
            }
            else
            {
                label = $"-{actualDamage}";
            }

            ShowFloatingText(label, actualDamage > 0 ? hpCriticalColor : Color.white);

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

        private void HandleSlotClicked()
        {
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
            _displayAlive = false;
            _isActing = false;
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

            if (!hasUnit)
            {
                if (roleLabelText != null)
                {
                    roleLabelText.text = string.Empty;
                }

                if (hpText != null)
                {
                    hpText.text = string.Empty;
                }

                if (speedText != null)
                {
                    speedText.text = string.Empty;
                }

                if (hpFillImage != null)
                {
                    hpFillImage.fillAmount = 0f;
                }

                if (backgroundImage != null)
                {
                    backgroundImage.color = emptyBackgroundColor;
                }

                if (borderImage != null)
                {
                    borderImage.color = _isSelected ? selectedHighlightColor : emptyBorderColor;
                }

                if (slotCanvasGroup != null)
                {
                    slotCanvasGroup.alpha = 1f;
                }

                return;
            }

            string title = !string.IsNullOrEmpty(_displayTitleOverride)
                ? _displayTitleOverride
                : FormatRoleShortName(_boundUnit.RoleType);

            if (roleLabelText != null)
            {
                roleLabelText.text = _displayAlive ? title : $"{title}(阵亡)";
            }

            int safeMaxHp = Mathf.Max(1, _displayMaxHp);
            float hpRatio = Mathf.Clamp01((float)_displayHp / safeMaxHp);

            if (hpFillImage != null)
            {
                hpFillImage.fillAmount = hpRatio;
                hpFillImage.color = ResolveHpColor(hpRatio);
            }

            if (hpText != null)
            {
                hpText.text = $"{_displayHp}/{safeMaxHp}";
            }

            if (speedText != null)
            {
                speedText.text = $"SPD {_displaySpeed}";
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
                if (_isActing)
                {
                    borderImage.color = actingHighlightColor;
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
                slotCanvasGroup.alpha = _displayAlive ? 1f : 0.45f;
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
            yield return new WaitForSeconds(0.65f);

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
