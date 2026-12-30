using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using StarGrid.Core.Stage;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 主界面与弹窗薄壳视图（对齐 Axure 五页布局：mainpage / combatpage / deploypage / choosebuffpage / combatoverpage / levelrulepage）：
    /// 负责双棋盘 18 格槽位镜像绑定、顶部三段式攻击队列与回合计数、悬停角色属性与 Buff 浮窗、
    /// 战后 3 选 1 卡片元数据绑定、布阵保存/退出分离及战斗结算双按钮交互。
    /// 不持有任何战斗规则逻辑，仅转发用户交互事件给 GameSessionPresenter。
    /// </summary>
    public sealed class MainBattleView : MonoBehaviour
    {
        [Header("Main Battle Grids (Row-Major 9 Slots Each)")]
        [SerializeField] private Transform playerGridRoot;
        [SerializeField] private UnitSlotView[] playerSlots;
        [SerializeField] private Transform enemyGridRoot;
        [SerializeField] private UnitSlotView[] enemySlots;

        [Header("HUD Badges & Header")]
        [SerializeField] private TMP_Text playerSpeedText;
        [SerializeField] private TMP_Text enemySpeedText;
        [SerializeField] private TMP_Text firstMoverText;
        [SerializeField] private TMP_Text headerStatusText;
        [SerializeField] private TMP_Text battleToastText;

        [Header("Side Buff / Debuff Bars (Legacy / MainPage)")]
        [SerializeField] private TMP_Text playerBuffListText;
        [SerializeField] private TMP_Text playerRelicListText;
        [SerializeField] private TMP_Text enemyBuffListText;

        [Header("T08 CombatPage HUD")]
        [SerializeField] private GameObject combatHudRoot;
        [SerializeField] private CombatTurnQueueView turnQueueView;
        [SerializeField] private UnitHoverTooltipView hoverTooltipView;
        [SerializeField] private BattleLogPanelView battleLogPanel;
        [SerializeField] private Button skipBattleButton;
        [SerializeField] private GameObject[] mainPageOnlyObjects;

        [Header("Primary Action Buttons (MainPage)")]
        [SerializeField] private Button deployButton;
        [SerializeField] private Button startBattleButton;
        [SerializeField] private Button stageRulesButton;
        [SerializeField] private Button characterInfoButton;
        [SerializeField] private Button enemyDetailButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private Button settingsButton;

        [Header("Modal: Panel_Deploy (deploypage)")]
        [SerializeField] private GameObject panelDeploy;
        [SerializeField] private Transform deployGridRoot;
        [SerializeField] private UnitSlotView[] deploySlots;
        [SerializeField] private Button[] rosterButtons;
        [SerializeField] private Image[] rosterButtonPortraits;
        [SerializeField] private TMP_Text[] rosterButtonLabels;
        [SerializeField] private CharacterPortraitEntry[] portraitEntries;
        [SerializeField] private TMP_Text deploySummaryText;
        [SerializeField] private TMP_Text deploySpeedText;
        [SerializeField] private TMP_Text deployCountText;
        [SerializeField] private TMP_Text deployBuffListText;
        [SerializeField] private Button deployConfirmButton;
        [SerializeField] private Button deployExitButton;

        [Header("T15 Deploy Drag & Badge (Optional)")]
        [SerializeField] private DeployRosterCardView[] rosterCards;
        [SerializeField] private GameObject[] rosterDeployedBadges;
        [SerializeField] private RectTransform rosterDropZoneRect;
        [SerializeField] private RectTransform deployDragGhostRoot;
        [SerializeField] private Image deployDragGhostPortrait;
        [SerializeField] private TMP_Text deployDragGhostLabel;

        [Header("Modal: Panel_StageRules (levelrulepage)")]
        [SerializeField] private GameObject panelStageRules;
        [SerializeField] private TMP_Text stageRulesTitleText;
        [SerializeField] private TMP_Text stageRulesBodyText;
        [SerializeField] private Button stageRulesCloseButton;

        [Header("Modal: Panel_BuffDraft (choosebuffpage)")]
        [SerializeField] private GameObject panelBuffDraft;
        [SerializeField] private TMP_Text buffDraftTitleText;
        [SerializeField] private GameObject buffChoiceCardsRoot;
        [SerializeField] private BuffChoiceCardView[] buffChoiceCards;
        [SerializeField] private Button[] buffChoiceButtons;
        [SerializeField] private TMP_Text[] buffChoiceLabels;
        [SerializeField] private Button buffDraftCloseButton;
        [SerializeField] private Button skipBuffButton;
        [SerializeField] private bool allowSkipBuffChoice;

        [Header("Modal: Panel_Result (combatoverpage)")]
        [SerializeField] private GameObject panelResult;
        [SerializeField] private TMP_Text resultTitleText;
        [SerializeField] private TMP_Text resultSummaryText;
        [SerializeField] private Button restartButton;
        [SerializeField] private TMP_Text restartButtonLabel;
        [SerializeField] private Button resultReturnMainButton;

        [Header("T19 Combat Feedback (Optional)")]
        [SerializeField] private RectTransform boardShakeTargetRect;
        [SerializeField] private RectTransform floatingTextLayerRoot;
        [SerializeField] private bool combatFeedbackEnabled = true;
        [SerializeField, Range(0f, 20f)] private float boardShakeAmplitude = 8f;
        [SerializeField, Range(0.05f, 0.40f)] private float boardShakeDuration = 0.18f;
        [SerializeField, Range(4, 64)] private int floatingTextPoolCapacity = 32;

        private enum DeployDragSourceKind
        {
            None = 0,
            RosterCard = 1,
            DeploySlot = 2
        }

        private struct ActiveDeployDrag
        {
            public DeployDragSourceKind SourceKind;
            public string UnitId;
            public int SourceSlotIndex;
            public bool DropHandled;

            public bool IsActive => SourceKind != DeployDragSourceKind.None;
        }

        private sealed class StageRulesLinkHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler
        {
            public const string RelicLinkPrefix = "relic:";

            private TMP_Text _targetText;
            private Func<KeywordCatalog> _catalogProvider;
            private Action<string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private Action<string, Vector2> _onRelicLinkHovered;
            private Action _onRelicLinkExited;
            private string _activeTokenText;
            private string _activeRelicId;

            public void Bind(
                TMP_Text targetText,
                Func<KeywordCatalog> catalogProvider,
                Action<string, Vector2> onLinkHovered,
                Action onLinkExited,
                Action<string, Vector2> onRelicLinkHovered = null,
                Action onRelicLinkExited = null)
            {
                _targetText = targetText;
                _catalogProvider = catalogProvider;
                _onLinkHovered = onLinkHovered;
                _onLinkExited = onLinkExited;
                _onRelicLinkHovered = onRelicLinkHovered;
                _onRelicLinkExited = onRelicLinkExited;
            }

            public void ResetState()
            {
                if (_activeTokenText != null)
                {
                    _activeTokenText = null;
                    _onLinkExited?.Invoke();
                }

                if (_activeRelicId != null)
                {
                    _activeRelicId = null;
                    _onRelicLinkExited?.Invoke();
                }
            }

            public void ResetStateSilent()
            {
                _activeTokenText = null;
                _activeRelicId = null;
            }

            private void OnDisable()
            {
                ResetState();
            }

            private void Update()
            {
                if ((_activeTokenText != null || _activeRelicId != null)
                    && (_targetText == null || !_targetText.gameObject.activeInHierarchy))
                {
                    ResetState();
                }
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                EvaluatePointer(eventData);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                EvaluatePointer(eventData);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                ResetState();
            }

            private void EvaluatePointer(PointerEventData eventData)
            {
                if (_targetText == null || eventData == null || !_targetText.gameObject.activeInHierarchy)
                {
                    ResetState();
                    return;
                }

                string rawText = _targetText.text;
                if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                {
                    ResetState();
                    return;
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    _targetText.ForceMeshUpdate();
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    ResetState();
                    return;
                }

                Canvas canvas = _targetText.canvas;
                Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
                Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? (eventData.enterEventCamera != null
                        ? eventData.enterEventCamera
                        : (eventData.pressEventCamera != null ? eventData.pressEventCamera : rootCanvas.worldCamera))
                    : null;

                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_targetText, eventData.position, cam);
                if (linkIndex >= 0 && linkIndex < _targetText.textInfo.linkCount)
                {
                    TMP_LinkInfo linkInfo = _targetText.textInfo.linkInfo[linkIndex];
                    string linkId = linkInfo.GetLinkID();
                    if (_onRelicLinkHovered != null
                        && !string.IsNullOrEmpty(linkId)
                        && linkId.StartsWith(RelicLinkPrefix, StringComparison.Ordinal))
                    {
                        string relicId = linkId.Substring(RelicLinkPrefix.Length);
                        if (_activeTokenText != null)
                        {
                            _activeTokenText = null;
                            _onLinkExited?.Invoke();
                        }

                        if (!StringComparer.Ordinal.Equals(_activeRelicId, relicId))
                        {
                            _activeRelicId = relicId;
                            _onRelicLinkHovered.Invoke(relicId, eventData.position);
                        }

                        return;
                    }

                    KeywordCatalog catalog = _catalogProvider != null ? _catalogProvider() : KeywordCatalog.Default;
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkId, catalog, out string tokenText))
                    {
                        if (_activeRelicId != null)
                        {
                            _activeRelicId = null;
                            _onRelicLinkExited?.Invoke();
                        }

                        if (!StringComparer.Ordinal.Equals(_activeTokenText, tokenText))
                        {
                            _activeTokenText = tokenText;
                            _onLinkHovered?.Invoke(tokenText, eventData.position);
                        }

                        return;
                    }
                }

                ResetState();
            }
        }

        private readonly Dictionary<int, UnitSlotView> _playerSlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly Dictionary<int, UnitSlotView> _enemySlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly Dictionary<int, UnitSlotView> _deploySlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly List<string> _rosterUnitIds = new List<string>();
        private readonly List<DeployRosterCardView> _resolvedRosterCards = new List<DeployRosterCardView>();
        private readonly List<string> _buffChoiceIds = new List<string>();
        private readonly Dictionary<string, Sprite> _portraitLookup = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, RelicDefinition> _ownedRelicsById = new Dictionary<string, RelicDefinition>(StringComparer.Ordinal);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser();
        private readonly Dictionary<BuffChoiceCardView, Action<string, Vector2>> _buffCardHoverHandlers =
            new Dictionary<BuffChoiceCardView, Action<string, Vector2>>();
        private readonly Dictionary<RectTransform, Vector2> _buffChoiceInitialPositions =
            new Dictionary<RectTransform, Vector2>();
        private bool _buffChoiceAlignmentCaptured;
        private TextAnchor _buffChoiceDefaultAlignment = TextAnchor.MiddleCenter;

        private static bool _pointerReflectionResolved;
        private static PropertyInfo _inputSystemPointerCurrentProperty;
        private static PropertyInfo _inputSystemPointerPositionProperty;
        private static MethodInfo _inputSystemPositionReadValueMethod;

        private Canvas _rootCanvas;
        private RectTransform _runtimeDragGhostRoot;
        private Image _runtimeDragGhostPortrait;
        private TMP_Text _runtimeDragGhostLabel;
        private Button _runtimeSkipBuffButton;
        private Button _runtimeEnemyDetailButton;
        private KeywordTooltipCardView _runtimeBuffKeywordPopup;
        private UnitHoverTooltipView _runtimeRelicHoverTooltip;
        private StageRulesLinkHoverRelay _stageRulesLinkRelay;
        private StageRulesLinkHoverRelay _playerBuffLinkRelay;
        private StageRulesLinkHoverRelay _playerRelicLinkRelay;
        private StageRulesLinkHoverRelay _enemyBuffLinkRelay;
        private StageRulesLinkHoverRelay _deployBuffLinkRelay;
        private TMP_Text _activeKeywordLinkHost;
        private RectTransform _activeKeywordLinkViewport;
        private KeywordCatalog _activeKeywordLinkCatalog;
        private Action _activeKeywordLinkResetSilent;
        private string _activeKeywordTokenText;
        private ActiveDeployDrag _activeDeployDrag;
        private bool _initialized;
        private bool _battleSceneHudVisible = true;
        private bool _combatHudVisible;
        private bool _canDeployInteractable = true;
        private ScrollRect _playerBuffScrollRect;
        private GameObject _playerBuffScrollRoot;
        private ScrollRect _playerRelicScrollRect;
        private GameObject _playerRelicScrollRoot;
        private ScrollRect _enemyBuffScrollRect;
        private GameObject _enemyBuffScrollRoot;
        private readonly UiMicroShake _boardMicroShake = new UiMicroShake();
        private FloatingCombatTextPool _sharedFloatingTextPool;
        private RectTransform _runtimeFloatingTextLayerRoot;
        private float _feedbackSpeedMultiplier = 1f;

        /// <summary>主战斗界面的悬停提示浮窗引用（供外部只读复用）。</summary>
        public UnitHoverTooltipView HoverTooltipView => hoverTooltipView;

        /// <summary>提供给独立页面基座复用的默认 TMP 字体来源（优先取主标题或提示文本）。</summary>
        public TMP_Text FontSourceText => headerStatusText != null ? headerStatusText : battleToastText;

        /// <summary>当前战斗主界面 HUD（标题、速度栏、先手方、底部按钮、棋盘格）是否处于显示态。</summary>
        public bool IsBattleSceneHudVisible => _battleSceneHudVisible;

        /// <summary>T19 战斗打击感反馈总开关状态（只读）。</summary>
        public bool IsCombatFeedbackEnabled => combatFeedbackEnabled;

        /// <summary>当前棋盘容器是否处于微震状态（只读）。</summary>
        public bool IsBoardShaking => _boardMicroShake.IsActive;

        /// <summary>共享飘字池当前活跃飘字数量（只读）。</summary>
        public int ActiveFloatingTextCount => _sharedFloatingTextPool != null ? _sharedFloatingTextPool.ActiveCount : 0;

        /// <summary>共享飘字池累计分配节点总数（用于对象池复用验证）。</summary>
        public int PooledFloatingTextCount => _sharedFloatingTextPool != null ? _sharedFloatingTextPool.TotalAllocatedCount : 0;

        /// <summary>当前关卡规则弹窗正文的富文本内容（只读）。</summary>
        public string DisplayedStageRulesBody => stageRulesBodyText != null ? stageRulesBodyText.text : string.Empty;

        /// <summary>当前规则/Buff 词条悬停说明浮卡是否可见。</summary>
        public bool IsFloatingKeywordPopupVisible => _runtimeBuffKeywordPopup != null && _runtimeBuffKeywordPopup.IsVisible;

        /// <summary>当前生效的拒绝/跳过 Buff 按钮（优先返回 Inspector 配置项，未配置时返回运行时兜底创建的按钮）。</summary>
        public Button ResolvedSkipBuffButton => skipBuffButton != null ? skipBuffButton : _runtimeSkipBuffButton;

        /// <summary>当前生效的「敌方详情」入口按钮（优先返回 Inspector 配置项，未配置时返回运行时自动创建的按钮）。</summary>
        public Button ResolvedEnemyDetailButton => enemyDetailButton != null ? enemyDetailButton : _runtimeEnemyDetailButton;

        public event Action DeployRequested;
        public event Action StartBattleRequested;
        public event Action StageRulesRequested;
        public event Action CharacterInfoRequested;
        public event Action EnemyDetailRequested;
        public event Action ReturnToStartRequested;
        public event Action SettingsRequested;
        public event Action StageRulesCloseRequested;
        public event Action DeployConfirmRequested;
        public event Action DeployExitRequested;
        public event Action<int> DeploySlotClicked;
        public event Action<string> RosterUnitClicked;
        public event Action<string, int> RosterUnitDroppedOnDeploySlot;
        public event Action<int, int> DeploySlotDroppedOnDeploySlot;
        public event Action<int> DeploySlotDraggedOutToRoster;
        public event Action<string> BuffChoiceSelected;
        public event Action BuffDraftCloseRequested;
        public event Action SkipBuffRequested;
        public event Action RestartRequested;
        public event Action ResultPrimaryActionRequested;
        public event Action ResultReturnMainRequested;
        public event Action SkipBattleRequested;
        public event Action<UnitSlotView, Vector2> SlotHovered;
        public event Action<UnitSlotView> SlotHoverExited;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void Update()
        {
            StepCombatFeedback(Time.deltaTime);
        }

        private void LateUpdate()
        {
            ValidateActiveKeywordPopupHover();
        }

        private void OnDisable()
        {
            HideBuffKeywordPopup();
            HideRelicHoverTooltip();
            ResetAllCombatFeedback();
        }

        private void OnDestroy()
        {
            ResetAllCombatFeedback();
            CancelActiveDeployDrag();
            UnbindButtonListeners();
            UnbindRosterCardListeners();
            UnbindSlotListeners(_playerSlotByIndex.Values);
            UnbindSlotListeners(_enemySlotByIndex.Values);
            UnbindSlotListeners(_deploySlotByIndex.Values);

            _sharedFloatingTextPool?.Dispose();
            _sharedFloatingTextPool = null;

            if (_runtimeFloatingTextLayerRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeFloatingTextLayerRoot.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeFloatingTextLayerRoot.gameObject);
                }

                _runtimeFloatingTextLayerRoot = null;
            }

            if (_runtimeDragGhostRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeDragGhostRoot.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeDragGhostRoot.gameObject);
                }

                _runtimeDragGhostRoot = null;
            }

            if (_runtimeSkipBuffButton != null)
            {
                _runtimeSkipBuffButton.onClick.RemoveListener(OnSkipBuffClicked);
                if (Application.isPlaying)
                {
                    Destroy(_runtimeSkipBuffButton.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeSkipBuffButton.gameObject);
                }

                _runtimeSkipBuffButton = null;
            }

            if (_runtimeEnemyDetailButton != null)
            {
                _runtimeEnemyDetailButton.onClick.RemoveListener(HandleEnemyDetailClicked);
                if (Application.isPlaying)
                {
                    Destroy(_runtimeEnemyDetailButton.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeEnemyDetailButton.gameObject);
                }

                _runtimeEnemyDetailButton = null;
            }

            if (_runtimeBuffKeywordPopup != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeBuffKeywordPopup.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeBuffKeywordPopup.gameObject);
                }

                _runtimeBuffKeywordPopup = null;
            }

            if (_runtimeRelicHoverTooltip != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeRelicHoverTooltip.gameObject);
                }
                else
                {
                    DestroyImmediate(_runtimeRelicHoverTooltip.gameObject);
                }

                _runtimeRelicHoverTooltip = null;
            }
        }

        /// <summary>
        /// 初始化所有槽位镜像映射与按钮监听（幂等）。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            _rootCanvas = GetComponentInParent<Canvas>();

            RebuildPortraitLookup();
            ResolveAndConfigureGridSlots(TeamSide.Player, playerGridRoot, ref playerSlots, _playerSlotByIndex, false, true);
            ResolveAndConfigureGridSlots(TeamSide.Enemy, enemyGridRoot, ref enemySlots, _enemySlotByIndex, false, true);
            ResolveAndConfigureGridSlots(TeamSide.Player, deployGridRoot, ref deploySlots, _deploySlotByIndex, true, false);
            ResolveAndConfigureRosterCards();
            EnsureSideBuffScrollWrappers();
            EnsureSideBuffLinkHoverRelays();
            HideDeployBuffBarIfPresent();
            EnsureSharedFloatingTextPool();
            AttachFeedbackStateToMainSlots();
            EnsureEnemyDetailButton();

            BindButtonListeners();
            HideDeployDragGhost();
            HideAllModals();
            SetCombatHudVisible(false);
            HideUnitHoverTooltip();
            SetBattleToast(string.Empty);
        }

        /// <summary>
        /// 按阵营渲染当前棋盘上的全部单位（同时同步布阵弹窗中的我方 3×3 视图）。
        /// </summary>
        public void RenderBoard(
            TeamSide teamSide,
            IReadOnlyList<ICharacterBase> units,
            Func<ICharacterBase, string> titleSelector = null,
            Func<ICharacterBase, Sprite> portraitSelector = null)
        {
            InitializeIfNeeded();

            Func<ICharacterBase, Sprite> resolvedPortraitSelector = portraitSelector ?? ResolvePortraitForUnit;

            Dictionary<int, UnitSlotView> targetLookup = teamSide == TeamSide.Player
                ? _playerSlotByIndex
                : _enemySlotByIndex;

            BindLookupToUnits(targetLookup, units, titleSelector, resolvedPortraitSelector);

            if (teamSide == TeamSide.Player && _deploySlotByIndex.Count > 0)
            {
                BindLookupToUnits(_deploySlotByIndex, units, titleSelector, resolvedPortraitSelector);
            }
        }

        /// <summary>
        /// 统一切换主棋盘全部 18 个槽位的回放模式。
        /// </summary>
        public void SetBattleReplayMode(bool isReplayMode)
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot.SetReplayMode(isReplayMode);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot.SetReplayMode(isReplayMode);
            }
        }

        /// <summary>
        /// 切换整个战斗主界面的 HUD 与棋盘显隐（进入 Reward / Event / Shop / Rest / NextNodeChoice 等独立页面时设为 false，
        /// 确保顶部不再残留“第 X 关 | R6”、速度栏、先手方、底部按钮或棋盘格）。
        /// </summary>
        public void SetBattleSceneHudVisible(bool visible)
        {
            _battleSceneHudVisible = visible;

            if (!visible)
            {
                _combatHudVisible = false;
                HideUnitHoverTooltip();
                HideRelicHoverTooltip();
                HideBuffKeywordPopup();
                ClearAllActingHighlights();
                if (combatHudRoot != null)
                {
                    SetObjectActiveSafely(combatHudRoot, false);
                }

                if (skipBattleButton != null)
                {
                    SetObjectActiveSafely(skipBattleButton.gameObject, false);
                }
            }

            SetComponentObjectActiveSafely(headerStatusText, visible);
            SetComponentObjectActiveSafely(playerSpeedText, visible);
            SetComponentObjectActiveSafely(enemySpeedText, visible);
            SetComponentObjectActiveSafely(firstMoverText, visible);
            SetObjectActiveSafely(_playerBuffScrollRoot, visible);
            SetObjectActiveSafely(_playerRelicScrollRoot, visible);
            SetObjectActiveSafely(_enemyBuffScrollRoot, visible);
            SetComponentObjectActiveSafely(playerBuffListText, visible);
            SetComponentObjectActiveSafely(playerRelicListText, visible);
            SetComponentObjectActiveSafely(enemyBuffListText, visible);
            if (!visible)
            {
                SetComponentObjectActiveSafely(battleToastText, false);
            }

            SetComponentObjectActiveSafely(playerGridRoot, visible);
            SetComponentObjectActiveSafely(enemyGridRoot, visible);
            SetComponentObjectActiveSafely(deployButton, visible);
            SetComponentObjectActiveSafely(startBattleButton, visible);
            SetComponentObjectActiveSafely(stageRulesButton, visible);
            SetComponentObjectActiveSafely(returnToStartButton, visible);
            SetComponentObjectActiveSafely(settingsButton, visible);
            RefreshPrepOnlyButtonsState();

            if (mainPageOnlyObjects != null)
            {
                bool showMainPageObjects = visible && !_combatHudVisible;
                foreach (GameObject mainPageObject in mainPageOnlyObjects)
                {
                    SetObjectActiveSafely(mainPageObject, showMainPageObjects);
                }
            }
        }

        private void SetComponentObjectActiveSafely(Component component, bool active)
        {
            if (component != null)
            {
                SetObjectActiveSafely(component.gameObject, active);
            }
        }

        private void SetObjectActiveSafely(GameObject target, bool active)
        {
            if (target != null && target != gameObject)
            {
                target.SetActive(active);
            }
        }

        /// <summary>
        /// 切换 combatpage 专属 HUD（顶部攻击队列、跳过按钮等）显隐。
        /// 同步在战斗演算阶段隐藏并禁用备战专属入口（角色信息 / 敌方详情）。
        /// </summary>
        public void SetCombatHudVisible(bool visible)
        {
            _combatHudVisible = visible;
            bool effectiveVisible = visible && _battleSceneHudVisible;
            if (combatHudRoot != null)
            {
                SetObjectActiveSafely(combatHudRoot, effectiveVisible);
            }

            if (skipBattleButton != null)
            {
                SetObjectActiveSafely(skipBattleButton.gameObject, effectiveVisible);
                skipBattleButton.interactable = effectiveVisible;
            }

            if (!effectiveVisible)
            {
                HideUnitHoverTooltip();
            }

            RefreshPrepOnlyButtonsState();

            if (mainPageOnlyObjects != null)
            {
                bool showMainPageObjects = _battleSceneHudVisible && !_combatHudVisible;
                foreach (GameObject mainPageObject in mainPageOnlyObjects)
                {
                    SetObjectActiveSafely(mainPageObject, showMainPageObjects);
                }
            }
        }

        private void RefreshPrepOnlyButtonsState()
        {
            bool showPrepOnlyButtons = _battleSceneHudVisible && !_combatHudVisible;
            bool canInteract = _canDeployInteractable && !_combatHudVisible;

            SetComponentObjectActiveSafely(characterInfoButton, showPrepOnlyButtons);
            if (characterInfoButton != null)
            {
                characterInfoButton.interactable = canInteract;
            }

            Button resolvedEnemyDetail = ResolvedEnemyDetailButton;
            SetComponentObjectActiveSafely(resolvedEnemyDetail, showPrepOnlyButtons);
            if (resolvedEnemyDetail != null)
            {
                resolvedEnemyDetail.interactable = canInteract;
            }
        }

        /// <summary>
        /// 更新顶部三段式攻击队列与大回合数 R{n}。
        /// </summary>
        public void UpdateCombatTurnQueue(
            int roundIndex,
            TeamSide firstMover,
            IReadOnlyList<CombatTurnQueueView.QueueUnitEntry> alivePlayers,
            IReadOnlyList<CombatTurnQueueView.QueueUnitEntry> aliveEnemies,
            TeamSide? activeTeam = null,
            int activeSlot = 0)
        {
            if (turnQueueView == null)
            {
                return;
            }

            turnQueueView.UpdateRoundAndFirstMover(roundIndex, firstMover);
            turnQueueView.UpdateQueues(alivePlayers, aliveEnemies, activeTeam, activeSlot);
        }

        /// <summary>
        /// 清空战斗日志面板。
        /// </summary>
        public void ClearBattleLog()
        {
            if (battleLogPanel != null)
            {
                battleLogPanel.ClearLog();
            }
        }

        /// <summary>
        /// 追加一条可读性战斗事件到日志面板。
        /// </summary>
        public void AppendBattleLogEvent(BattleCombatEvent combatEvent)
        {
            if (battleLogPanel != null)
            {
                battleLogPanel.AppendEvent(combatEvent);
            }
        }

        /// <summary>
        /// 显示悬停角色属性与 Buff/Debuff 浮动窗。
        /// </summary>
        public void ShowUnitHoverTooltip(
            string title,
            string statsLine,
            IReadOnlyList<string> buffLines,
            Vector2 screenPosition)
        {
            if (hoverTooltipView != null && (combatHudRoot == null || combatHudRoot.activeInHierarchy))
            {
                hoverTooltipView.Show(title, statsLine, buffLines, screenPosition);
            }
        }

        /// <summary>
        /// T12 升级：显示悬停角色档案、高亮 [词条] 技能描述、Buff/Debuff 及侧边词条说明卡。
        /// </summary>
        public void ShowUnitHoverTooltip(
            string title,
            string statsLine,
            CharacterProfile profile,
            IReadOnlyList<string> buffLines,
            Vector2 screenPosition)
        {
            if (hoverTooltipView != null && (combatHudRoot == null || combatHudRoot.activeInHierarchy))
            {
                hoverTooltipView.Show(title, statsLine, profile, buffLines, screenPosition);
            }
        }

        /// <summary>
        /// 触发源指针移出时请求延迟隐藏悬停角色浮动窗（移入主浮窗或侧边卡时保持显示）。
        /// </summary>
        public void RequestHideUnitHoverTooltip()
        {
            if (hoverTooltipView != null)
            {
                hoverTooltipView.RequestHideFromTrigger();
            }
        }

        /// <summary>
        /// 立即隐藏悬停角色浮动窗。
        /// </summary>
        public void HideUnitHoverTooltip()
        {
            if (hoverTooltipView != null)
            {
                hoverTooltipView.Hide();
            }
        }

        /// <summary>
        /// 获取主界面指定阵营与逻辑槽位（1..9）对应的槽位视图。
        /// </summary>
        public UnitSlotView GetMainSlotView(TeamSide teamSide, int slotIndex)
        {
            Dictionary<int, UnitSlotView> lookup = teamSide == TeamSide.Player
                ? _playerSlotByIndex
                : _enemySlotByIndex;

            lookup.TryGetValue(slotIndex, out UnitSlotView view);
            return view;
        }

        /// <summary>
        /// 清除主界面全部 18 格的出手与受击高亮态。
        /// </summary>
        public void ClearAllActingHighlights()
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot.SetActingHighlight(false);
                slot.SetTargetHighlight(false);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot.SetActingHighlight(false);
                slot.SetTargetHighlight(false);
            }
        }

        /// <summary>
        /// 统一开启或关闭棋盘与全部 18 格的 T19 战斗打击感反馈（关闭时立即干净复位）。
        /// </summary>
        public void SetFeedbackEnabled(bool enabled)
        {
            combatFeedbackEnabled = enabled;

            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot?.SetFeedbackEnabled(enabled);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot?.SetFeedbackEnabled(enabled);
            }

            foreach (UnitSlotView slot in _deploySlotByIndex.Values)
            {
                slot?.SetFeedbackEnabled(enabled);
            }

            if (!enabled)
            {
                ResetAllCombatFeedback();
            }
        }

        /// <summary>
        /// 同步当前战斗演出倍速（1 / 2 / 4）至棋盘震动、共享飘字池及全部 18 个主战斗槽位。
        /// </summary>
        public void SetFeedbackSpeedMultiplier(float speedMultiplier)
        {
            _feedbackSpeedMultiplier = Mathf.Max(1f, speedMultiplier);

            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot?.SetFeedbackSpeedMultiplier(_feedbackSpeedMultiplier);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot?.SetFeedbackSpeedMultiplier(_feedbackSpeedMultiplier);
            }
        }

        /// <summary>
        /// 触发暴击 / 破击 / 大招 / Boss 阶段切换时的轻微棋盘容器震动（基于基准 anchoredPosition 绝对偏移复位）。
        /// </summary>
        public void PlayBoardShake(float amplitudeOverride = -1f, float durationOverride = -1f)
        {
            if (!combatFeedbackEnabled)
            {
                return;
            }

            if (boardShakeTargetRect != null)
            {
                _boardMicroShake.SetTarget(boardShakeTargetRect);
            }
            else
            {
                _boardMicroShake.SetTargets(
                    playerGridRoot as RectTransform,
                    enemyGridRoot as RectTransform);
            }

            float amplitude = amplitudeOverride > 0f ? amplitudeOverride : boardShakeAmplitude;
            float duration = durationOverride > 0f ? durationOverride : boardShakeDuration;
            _boardMicroShake.Trigger(amplitude, duration);
        }

        /// <summary>
        /// 推进棋盘微震与共享飘字对象池动画（由 Update 驱动，亦供 EditMode 单测确定性步进）。
        /// </summary>
        public void StepCombatFeedback(float deltaTime)
        {
            float safeDt = Mathf.Max(0f, deltaTime);
            float speed = Mathf.Max(1f, _feedbackSpeedMultiplier);

            if (_boardMicroShake.IsActive)
            {
                _boardMicroShake.Tick(safeDt, speed);
            }

            _sharedFloatingTextPool?.Tick(safeDt, speed);
        }

        /// <summary>
        /// 统一复位棋盘微震、回收隐藏全部共享飘字，并复位 18 个主槽位的闪白、微震与掉血残影条。
        /// 用于 Skip、战斗结束、开局重置、切关与页面失活。
        /// </summary>
        public void ResetAllCombatFeedback()
        {
            _boardMicroShake.ResetImmediate();
            _sharedFloatingTextPool?.ClearAll();

            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot?.ResetCombatFeedback();
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot?.ResetCombatFeedback();
            }
        }

        /// <summary>
        /// 更新双方存活速度总和与先手方标签（速度相同时显示我方先手）。
        /// </summary>
        public void UpdateSpeedAndFirstMover(int playerSpeedSum, int enemySpeedSum)
        {
            if (playerSpeedText != null)
            {
                playerSpeedText.text = $"我方速度：{playerSpeedSum}";
            }

            if (deploySpeedText != null)
            {
                deploySpeedText.text = $"我方速度：{playerSpeedSum}";
            }

            if (enemySpeedText != null)
            {
                enemySpeedText.text = $"敌方速度：{enemySpeedSum}";
            }

            TeamSide firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;
            if (firstMoverText != null)
            {
                firstMoverText.text = firstMover == TeamSide.Player ? "先手方：我方" : "先手方：敌方";
            }
        }

        /// <summary>
        /// 根据存活单位列表重算并刷新速度与先手显示。
        /// </summary>
        public void UpdateSpeedAndFirstMoverFromUnits(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits)
        {
            UpdateSpeedAndFirstMover(SumAliveSpeed(playerUnits), SumAliveSpeed(enemyUnits));
        }

        /// <summary>
        /// 更新顶部状态条（关号、回合数、Boss 阶段）。
        /// </summary>
        public void UpdateHeaderStatus(int stageIndex, int roundIndex, BossPhase? bossPhase = null)
        {
            if (headerStatusText == null)
            {
                return;
            }

            string stageText = stageIndex > 0 ? $"第 {stageIndex} 关" : "备战中";
            string roundText = $"R{Mathf.Max(0, roundIndex)}";

            if (bossPhase.HasValue)
            {
                string phaseLabel = FormatBossPhase(bossPhase.Value);
                headerStatusText.text = $"{stageText} | {roundText} | Boss {phaseLabel}";
            }
            else
            {
                headerStatusText.text = $"{stageText} | {roundText}";
            }
        }

        /// <summary>
        /// 显示简短战况提示（如 Boss 阶段切换或过载伤害提示）。
        /// </summary>
        public void SetBattleToast(string message)
        {
            if (battleToastText == null)
            {
                return;
            }

            bool hasMessage = !string.IsNullOrEmpty(message);
            battleToastText.text = hasMessage ? message : string.Empty;
            battleToastText.gameObject.SetActive(hasMessage);
        }

        /// <summary>
        /// 渲染左侧我方永久 Buff 竖条（同步更新 deploypage 左侧 Buff 栏）。
        /// </summary>
        public void UpdatePlayerBuffBar(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            UpdatePlayerBuffBar(activeBuffs, null);
        }

        /// <summary>
        /// 渲染左侧我方永久 Buff 与已持有遗物列表（若未单独连线 playerRelicListText，则自动追加简洁遗物文本段）。
        /// </summary>
        public void UpdatePlayerBuffBar(
            IReadOnlyList<BuffDefinition> activeBuffs,
            IReadOnlyList<RelicDefinition> ownedRelics)
        {
            EnsureSideBuffScrollWrappers();
            EnsureSideBuffLinkHoverRelays();
            CacheOwnedRelicsLookup(ownedRelics);

            string formattedBuffs = FormatPlayerBuffText(activeBuffs);
            UpdatePlayerRelicBar(ownedRelics);

            string combinedText = formattedBuffs;
            if (playerRelicListText == null && ownedRelics != null && ownedRelics.Count > 0)
            {
                combinedText = $"{formattedBuffs}\n\n{FormatPlayerRelicRichText(ownedRelics)}";
            }

            if (playerBuffListText != null)
            {
                playerBuffListText.richText = true;
                playerBuffListText.raycastTarget = true;
                playerBuffListText.text = combinedText;
                RefreshScrollableTextLayout(_playerBuffScrollRect, playerBuffListText);
            }

            // T76：移除布阵页左侧 Buff 池 UI，防止长列表与九宫格/遗物重叠
            HideDeployBuffBarIfPresent();
        }

        /// <summary>
        /// 单独更新已持有遗物文本展示位（如 Inspector 已连线 playerRelicListText）。
        /// </summary>
        public void UpdatePlayerRelicBar(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            CacheOwnedRelicsLookup(ownedRelics);
            if (playerRelicListText == null)
            {
                return;
            }

            EnsureSideBuffScrollWrappers();
            EnsureKeywordLinkHoverRelay(playerRelicListText, ref _playerRelicLinkRelay);
            playerRelicListText.richText = true;
            playerRelicListText.raycastTarget = true;
            playerRelicListText.text = FormatPlayerRelicRichText(ownedRelics);
            RefreshScrollableTextLayout(_playerRelicScrollRect, playerRelicListText);
        }

        /// <summary>
        /// 格式化已持有遗物的简洁中文文本列表（使用 ASCII > 与 1星/2星/3星，严禁使用 \u25B6）。
        /// </summary>
        public static string FormatPlayerRelicText(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            if (ownedRelics == null || ownedRelics.Count == 0)
            {
                return "> 遗物：暂无";
            }

            var sb = new StringBuilder();
            sb.Append("> 遗物（").Append(ownedRelics.Count).Append("）：");
            for (int i = 0; i < ownedRelics.Count; i++)
            {
                RelicDefinition relic = ownedRelics[i];
                if (relic == null)
                {
                    continue;
                }

                string mechanismTag = TacticalUiTheme.NormalizeSpecialMechanismTag(relic.SpecialMechanismTag);
                string tagText = !string.IsNullOrEmpty(mechanismTag) ? mechanismTag : relic.EffectTag;
                sb.AppendLine();
                sb.Append("- ")
                    .Append(relic.DisplayName)
                    .Append(' ')
                    .Append(RarityTierUtility.FormatBracketTag(relic.Rarity))
                    .Append(' ')
                    .Append(tagText);
            }

            return sb.ToString();
        }

        /// <summary>
        /// T52 格式化已持有遗物富文本列表（带 1★/2★/3★ 高对比色角标、3★ SpecialMechanismTag 及遗物悬停链接）。
        /// </summary>
        private string FormatPlayerRelicRichText(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            if (ownedRelics == null || ownedRelics.Count == 0)
            {
                return "> 遗物：暂无";
            }

            var sb = new StringBuilder();
            sb.Append("> 遗物（").Append(ownedRelics.Count).Append("）：");
            for (int i = 0; i < ownedRelics.Count; i++)
            {
                RelicDefinition relic = ownedRelics[i];
                if (relic == null)
                {
                    continue;
                }

                string starRich = TacticalUiTheme.FormatRelicStarBadgeRichText(relic.Rarity, includeMechanismHint: false);
                string mechanismTag = TacticalUiTheme.NormalizeSpecialMechanismTag(relic.SpecialMechanismTag);
                string tagRich = !string.IsNullOrEmpty(mechanismTag)
                    ? TacticalUiTheme.FormatSpecialMechanismRichText(mechanismTag)
                    : FormatKeywordRichText(relic.EffectTag);

                sb.AppendLine();
                sb.Append("- <link=\"")
                    .Append(StageRulesLinkHoverRelay.RelicLinkPrefix)
                    .Append(relic.RelicId)
                    .Append("\">")
                    .Append(starRich)
                    .Append(" <b>")
                    .Append(relic.DisplayName)
                    .Append("</b></link> ")
                    .Append(tagRich);
            }

            return sb.ToString();
        }

        private void CacheOwnedRelicsLookup(IReadOnlyList<RelicDefinition> ownedRelics)
        {
            _ownedRelicsById.Clear();
            if (ownedRelics == null)
            {
                return;
            }

            for (int i = 0; i < ownedRelics.Count; i++)
            {
                RelicDefinition relic = ownedRelics[i];
                if (relic != null && !string.IsNullOrWhiteSpace(relic.RelicId))
                {
                    _ownedRelicsById[relic.RelicId] = relic;
                }
            }
        }

        /// <summary>
        /// 渲染右侧敌方状态/Boss 机制竖条。
        /// </summary>
        public void UpdateEnemyBuffBar(IReadOnlyList<string> enemyStatuses)
        {
            if (enemyBuffListText == null)
            {
                return;
            }

            EnsureSideBuffScrollWrappers();
            EnsureKeywordLinkHoverRelay(enemyBuffListText, ref _enemyBuffLinkRelay);
            enemyBuffListText.richText = true;
            enemyBuffListText.raycastTarget = true;

            if (enemyStatuses == null || enemyStatuses.Count == 0)
            {
                enemyBuffListText.text = "暂无敌方增益";
                RefreshScrollableTextLayout(_enemyBuffScrollRect, enemyBuffListText);
                return;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < enemyStatuses.Count; i++)
            {
                string status = enemyStatuses[i];
                if (string.IsNullOrWhiteSpace(status))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append("• ").Append(FormatKeywordRichText(status));
            }

            enemyBuffListText.text = sb.Length > 0 ? sb.ToString() : "暂无敌方增益";
            RefreshScrollableTextLayout(_enemyBuffScrollRect, enemyBuffListText);
        }

        /// <summary>
        /// 控制主按钮可交互状态（战斗中禁用布阵、开始战斗、角色信息与敌方详情）。
        /// </summary>
        public void SetPrimaryButtonsInteractable(bool canDeploy, bool canStartBattle)
        {
            _canDeployInteractable = canDeploy;
            bool effectiveCanDeploy = canDeploy && !_combatHudVisible;
            bool effectiveCanStart = canStartBattle && !_combatHudVisible;

            if (deployButton != null)
            {
                deployButton.interactable = effectiveCanDeploy;
            }

            if (startBattleButton != null)
            {
                startBattleButton.interactable = effectiveCanStart;
            }

            if (characterInfoButton != null)
            {
                characterInfoButton.interactable = effectiveCanDeploy;
            }

            Button resolvedEnemyDetail = ResolvedEnemyDetailButton;
            if (resolvedEnemyDetail != null)
            {
                resolvedEnemyDetail.interactable = effectiveCanDeploy;
            }
        }

        /// <summary>
        /// 打开或关闭布阵弹窗。
        /// </summary>
        public void SetDeployModalVisible(bool visible)
        {
            HideBuffKeywordPopup();
            if (!visible)
            {
                CancelActiveDeployDrag();
            }

            if (panelDeploy != null)
            {
                panelDeploy.SetActive(visible);
                if (visible)
                {
                    HideDeployBuffBarIfPresent();
                }
            }
        }

        /// <summary>
        /// 获取指定角色在备战池中对应的卡片视图（可空）。
        /// </summary>
        public DeployRosterCardView GetRosterCardView(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            for (int i = 0; i < _resolvedRosterCards.Count; i++)
            {
                DeployRosterCardView card = _resolvedRosterCards[i];
                if (card != null && StringComparer.Ordinal.Equals(card.UnitId, unitId))
                {
                    return card;
                }
            }

            return null;
        }

        /// <summary>
        /// 按 UnitId 同步指定备战池角色卡片的「已上阵」角标状态。
        /// </summary>
        public void SetRosterDeployedBadge(string unitId, bool isDeployed)
        {
            DeployRosterCardView card = GetRosterCardView(unitId);
            card?.SetDeployedBadge(isDeployed);
        }

        /// <summary>
        /// 刷新布阵弹窗中的可上阵角色列表、上阵人数 X/5、已上阵角标与提示信息。
        /// </summary>
        public void RenderDeployRoster(
            IReadOnlyList<UnitTemplate> roster,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            string selectedUnitId,
            int maxDeployedUnits)
        {
            InitializeIfNeeded();
            _rosterUnitIds.Clear();

            var deployedUnitToSlot = new Dictionary<string, int>(StringComparer.Ordinal);
            if (deployedSnapshot != null)
            {
                foreach (KeyValuePair<int, string> entry in deployedSnapshot)
                {
                    if (!string.IsNullOrWhiteSpace(entry.Value))
                    {
                        deployedUnitToSlot[entry.Value] = entry.Key;
                    }
                }
            }

            int deployedCount = deployedUnitToSlot.Count;
            if (deployCountText != null)
            {
                deployCountText.text = $"上阵人数：{deployedCount} / {maxDeployedUnits}";
            }

            if (deploySummaryText != null)
            {
                string selectedHint = string.IsNullOrEmpty(selectedUnitId)
                    ? "可拖拽角色上阵/换位/拖回备战池下阵，或点击角色与格子布阵。"
                    : $"当前选中：{selectedUnitId}（点击目标格放置或换位，也可直接拖拽）";
                deploySummaryText.text = $"已上阵：{deployedCount} / {maxDeployedUnits}  |  {selectedHint}";
            }

            foreach (KeyValuePair<int, UnitSlotView> kvp in _deploySlotByIndex)
            {
                bool isSelectedSlot = !string.IsNullOrEmpty(selectedUnitId)
                    && kvp.Value.BoundUnit != null
                    && StringComparer.Ordinal.Equals(kvp.Value.BoundUnit.InstanceId, selectedUnitId);
                kvp.Value.SetSelectedHighlight(isSelectedSlot);
            }

            if (rosterButtons == null)
            {
                return;
            }

            int rosterCount = roster != null ? roster.Count : 0;
            for (int i = 0; i < rosterButtons.Length; i++)
            {
                Button btn = rosterButtons[i];
                DeployRosterCardView card = i < _resolvedRosterCards.Count ? _resolvedRosterCards[i] : null;
                if (btn == null)
                {
                    _rosterUnitIds.Add(string.Empty);
                    card?.ClearBinding();
                    continue;
                }

                if (i < rosterCount && roster[i] != null)
                {
                    UnitTemplate unit = roster[i];
                    _rosterUnitIds.Add(unit.UnitId);
                    btn.gameObject.SetActive(true);

                    bool isSelected = StringComparer.Ordinal.Equals(unit.UnitId, selectedUnitId);
                    bool isDeployed = deployedUnitToSlot.ContainsKey(unit.UnitId);
                    CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
                    Sprite portrait = ResolvePortraitByUnitId(unit.UnitId);

                    Image portraitImg = rosterButtonPortraits != null && i < rosterButtonPortraits.Length
                        ? rosterButtonPortraits[i]
                        : null;
                    bool hasPortrait = portraitImg != null && portrait != null;
                    if (portraitImg != null)
                    {
                        portraitImg.sprite = portrait;
                        portraitImg.gameObject.SetActive(hasPortrait);
                    }

                    if (rosterButtonLabels != null && i < rosterButtonLabels.Length && rosterButtonLabels[i] != null)
                    {
                        string prefix = isSelected ? "> " : string.Empty;
                        string rarityTag = RarityTierUtility.FormatBracketTag(unit.Rarity);
                        rosterButtonLabels[i].text = hasPortrait
                            ? $"{prefix}{rarityTag} HP {unit.MaxHp}"
                            : $"{prefix}{profile.DisplayName} {rarityTag}\nHP {unit.MaxHp}";
                    }

                    card?.BindRosterUnit(unit.UnitId, profile.DisplayName, portrait, isDeployed, unit.Rarity);
                }
                else
                {
                    _rosterUnitIds.Add(string.Empty);
                    card?.ClearBinding();
                    btn.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// 打开关卡规则说明弹窗（levelrulepage，开启 Rich Text 并接入 【效果-数值】 词条悬停解析）。
        /// </summary>
        public void ShowStageRulesModal(string title, string body)
        {
            InitializeIfNeeded();
            HideBuffKeywordPopup();
            EnsureStageRulesLinkHoverRelay();

            if (stageRulesTitleText != null)
            {
                stageRulesTitleText.text = title ?? string.Empty;
            }

            if (stageRulesBodyText != null)
            {
                stageRulesBodyText.richText = true;
                stageRulesBodyText.raycastTarget = true;
                stageRulesBodyText.textWrappingMode = TextWrappingModes.Normal;
                stageRulesBodyText.overflowMode = TextOverflowModes.Overflow;
                if (stageRulesBodyText.lineSpacing < 8f)
                {
                    stageRulesBodyText.lineSpacing = 8f;
                }

                KeywordParseResult parsed = _keywordParser.Parse(body ?? string.Empty, 0);
                stageRulesBodyText.text = KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
            }

            if (panelStageRules != null)
            {
                CanvasGroup modalCg = panelStageRules.GetComponent<CanvasGroup>();
                if (modalCg != null)
                {
                    modalCg.blocksRaycasts = true;
                    modalCg.interactable = true;
                }

                panelStageRules.SetActive(true);
            }

            if (stageRulesBodyText != null && stageRulesBodyText.gameObject.activeInHierarchy)
            {
                stageRulesBodyText.ForceMeshUpdate();
            }
        }

        /// <summary>
        /// 关闭关卡规则说明弹窗并清理悬停词条浮卡。
        /// </summary>
        public void HideStageRulesModal()
        {
            _stageRulesLinkRelay?.ResetState();
            HideBuffKeywordPopup();

            if (panelStageRules != null)
            {
                panelStageRules.SetActive(false);
            }
        }

        /// <summary>
        /// 显示战后 3 选 1 永久 Buff 弹窗或 T77 单选项共鸣弹窗（choosebuffpage，支持 BuffChoiceCardView 或旧版按钮标签，以及可选拒绝/跳过按钮）。
        /// </summary>
        public void ShowBuffDraftModal(
            int clearedStageIndex,
            IReadOnlyList<BuffDefinition> choices,
            Func<string, int> stackCountProvider = null,
            Func<BuffSeries, int> seriesOwnedCountProvider = null,
            bool allowSkip = true,
            string titleOverride = null)
        {
            InitializeIfNeeded();
            _buffChoiceIds.Clear();
            HideBuffKeywordPopup();

            if (buffDraftTitleText != null)
            {
                buffDraftTitleText.text = !string.IsNullOrWhiteSpace(titleOverride) ? titleOverride.Trim() : "选择Buff";
            }

            if (buffDraftCloseButton != null)
            {
                buffDraftCloseButton.gameObject.SetActive(allowSkip && allowSkipBuffChoice);
            }

            Button effectiveSkipButton = EnsureSkipBuffButton();
            if (effectiveSkipButton != null)
            {
                effectiveSkipButton.gameObject.SetActive(allowSkip);
                effectiveSkipButton.interactable = allowSkip;
            }

            int choiceCount = choices != null ? choices.Count : 0;
            bool useChoiceCards = Array.Exists(buffChoiceCards ?? Array.Empty<BuffChoiceCardView>(), card => card != null);
            if (buffChoiceCardsRoot != null)
            {
                buffChoiceCardsRoot.SetActive(useChoiceCards);
            }

            if (useChoiceCards)
            {
                for (int i = 0; i < buffChoiceCards.Length; i++)
                {
                    BuffChoiceCardView card = buffChoiceCards[i];
                    if (card == null)
                    {
                        continue;
                    }

                    if (i < choiceCount && choices[i] != null)
                    {
                        BuffDefinition buff = choices[i];
                        int currentStacks = stackCountProvider != null ? stackCountProvider(buff.Id) : 0;
                        card.Bind(buff, currentStacks, _keywordParser, seriesOwnedCountProvider);
                    }
                    else
                    {
                        card.Bind(null, 0, _keywordParser, seriesOwnedCountProvider);
                    }
                }
            }

            if (buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    Button btn = buffChoiceButtons[i];
                    if (btn == null)
                    {
                        continue;
                    }

                    if (useChoiceCards)
                    {
                        btn.gameObject.SetActive(false);
                        continue;
                    }

                    if (i < choiceCount && choices[i] != null)
                    {
                        BuffDefinition buff = choices[i];
                        _buffChoiceIds.Add(buff.BuffId);
                        btn.gameObject.SetActive(true);

                        if (buffChoiceLabels != null && i < buffChoiceLabels.Length && buffChoiceLabels[i] != null)
                        {
                            int currentStacks = stackCountProvider != null ? stackCountProvider(buff.Id) : 0;
                            string stackInfo = buff.MaxStacks > 0
                                ? $"{currentStacks}/{buff.MaxStacks}"
                                : $"{currentStacks}/不限";
                            string badgeMeta = TacticalUiTheme.FormatBuffBadgePlainText(buff, seriesOwnedCountProvider);
                            string formattedDesc = KeywordTooltipCardView.FormatRichText(
                                _keywordParser.Parse(buff.Description, 0),
                                includeLinks: false);
                            buffChoiceLabels[i].text =
                                $"<size=30>{buff.DisplayName}</size>\n<size=18>[{badgeMeta} | {buff.ScopeText} | 层数 {stackInfo}]</size>\n\n{formattedDesc}";
                        }
                    }
                    else
                    {
                        _buffChoiceIds.Add(string.Empty);
                        btn.gameObject.SetActive(false);
                    }
                }
            }

            ApplyBuffDraftCardLayout(choiceCount, useChoiceCards);

            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(true);
            }
        }

        private void ApplyBuffDraftCardLayout(int choiceCount, bool useChoiceCards)
        {
            if (useChoiceCards && buffChoiceCards != null)
            {
                HorizontalLayoutGroup hlg = buffChoiceCardsRoot != null
                    ? buffChoiceCardsRoot.GetComponent<HorizontalLayoutGroup>()
                    : null;

                if (hlg != null)
                {
                    if (!_buffChoiceAlignmentCaptured)
                    {
                        _buffChoiceDefaultAlignment = hlg.childAlignment;
                        _buffChoiceAlignmentCaptured = true;
                    }

                    hlg.childAlignment = choiceCount == 1 ? TextAnchor.MiddleCenter : _buffChoiceDefaultAlignment;
                    RectTransform rootRect = buffChoiceCardsRoot.GetComponent<RectTransform>();
                    if (rootRect != null)
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(rootRect);
                    }
                }
                else
                {
                    for (int i = 0; i < buffChoiceCards.Length; i++)
                    {
                        BuffChoiceCardView card = buffChoiceCards[i];
                        if (card == null)
                        {
                            continue;
                        }

                        RectTransform rect = card.GetComponent<RectTransform>();
                        if (rect == null)
                        {
                            continue;
                        }

                        if (!_buffChoiceInitialPositions.TryGetValue(rect, out Vector2 initialPos))
                        {
                            initialPos = rect.anchoredPosition;
                            _buffChoiceInitialPositions[rect] = initialPos;
                        }

                        rect.anchoredPosition = choiceCount == 1 && i == 0
                            ? new Vector2(0f, initialPos.y)
                            : initialPos;
                    }
                }
            }
            else if (!useChoiceCards && buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    Button btn = buffChoiceButtons[i];
                    if (btn == null)
                    {
                        continue;
                    }

                    RectTransform rect = btn.GetComponent<RectTransform>();
                    if (rect == null)
                    {
                        continue;
                    }

                    if (rect.parent != null && rect.parent.GetComponent<HorizontalLayoutGroup>() != null)
                    {
                        continue;
                    }

                    if (!_buffChoiceInitialPositions.TryGetValue(rect, out Vector2 initialPos))
                    {
                        initialPos = rect.anchoredPosition;
                        _buffChoiceInitialPositions[rect] = initialPos;
                    }

                    rect.anchoredPosition = choiceCount == 1 && i == 0
                        ? new Vector2(0f, initialPos.y)
                        : initialPos;
                }
            }
        }

        /// <summary>
        /// 拒绝/跳过本轮 Buff 选择回调（供 Inspector 按钮 OnClick、运行时兜底跳过按钮或外部直接调用）。
        /// </summary>
        public void OnSkipBuffClicked()
        {
            HideBuffKeywordPopup();
            SkipBuffRequested?.Invoke();
        }

        /// <summary>
        /// 隐藏战后 3 选 1 永久 Buff 弹窗。
        /// </summary>
        public void HideBuffDraftModal()
        {
            HideBuffKeywordPopup();
            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(false);
            }
        }

        /// <summary>
        /// 显示通关胜利或挑战失败结算弹窗（combatoverpage：支持自定义主操作按钮文案与返回主界面按钮）。
        /// </summary>
        public void ShowResultModal(bool isWin, string summary, string primaryButtonText = null)
        {
            HideBuffKeywordPopup();
            if (resultTitleText != null)
            {
                resultTitleText.text = isWin ? "战斗结果：Win" : "战斗结果：Lose";
            }

            if (resultSummaryText != null)
            {
                resultSummaryText.text = summary ?? string.Empty;
            }

            if (restartButtonLabel != null)
            {
                restartButtonLabel.text = !string.IsNullOrWhiteSpace(primaryButtonText)
                    ? primaryButtonText
                    : (isWin ? "下一关" : "重新开始");
            }

            if (panelResult != null)
            {
                panelResult.SetActive(true);
            }
        }

        /// <summary>
        /// 隐藏全部弹窗。
        /// </summary>
        public void HideAllModals()
        {
            _stageRulesLinkRelay?.ResetState();
            HideBuffKeywordPopup();

            if (panelDeploy != null)
            {
                panelDeploy.SetActive(false);
            }

            if (panelStageRules != null)
            {
                panelStageRules.SetActive(false);
            }

            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(false);
            }

            if (panelResult != null)
            {
                panelResult.SetActive(false);
            }
        }

        public static int SumAliveSpeed(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (unit != null && unit.IsAlive && unit.CurrentHp > 0)
                {
                    total += unit.Speed;
                }
            }

            return total;
        }

        private string FormatKeywordRichText(string rawText)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                return string.Empty;
            }

            KeywordParseResult parsed = _keywordParser.Parse(rawText, 0);
            return KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
        }

        private string FormatPlayerBuffText(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            if (activeBuffs == null || activeBuffs.Count == 0)
            {
                return "暂无生效 Buff";
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var ordered = new List<BuffDefinition>();

            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition buff = activeBuffs[i];
                if (buff == null)
                {
                    continue;
                }

                if (!counts.TryGetValue(buff.BuffId, out int c))
                {
                    ordered.Add(buff);
                }

                counts[buff.BuffId] = c + 1;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < ordered.Count; i++)
            {
                BuffDefinition buff = ordered[i];
                int stacks = counts[buff.BuffId];
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append("• ").Append(buff.DisplayName);
                if (stacks > 1)
                {
                    sb.Append(" x").Append(stacks);
                }

                sb.Append(" [").Append(buff.ScopeText).Append(']');
                if (!string.IsNullOrWhiteSpace(buff.Description))
                {
                    sb.Append("\n  ").Append(FormatKeywordRichText(buff.Description));
                }
            }

            return sb.Length > 0 ? sb.ToString() : "暂无生效 Buff";
        }

        private void ResolveAndConfigureGridSlots(
            TeamSide side,
            Transform gridRoot,
            ref UnitSlotView[] slotArray,
            Dictionary<int, UnitSlotView> lookup,
            bool bindClickForDeploy,
            bool bindHoverForTooltip)
        {
            lookup.Clear();

            if ((slotArray == null || slotArray.Length == 0) && gridRoot != null)
            {
                slotArray = gridRoot.GetComponentsInChildren<UnitSlotView>(true);
            }

            if (slotArray == null)
            {
                return;
            }

            int count = Mathf.Min(slotArray.Length, GridSlotMapping.SlotCount);
            for (int linearIndex = 0; linearIndex < count; linearIndex++)
            {
                UnitSlotView slotView = slotArray[linearIndex];
                if (slotView == null)
                {
                    continue;
                }

                int mappedSlotIndex = GridSlotMapping.ToSlotIndexFromLinearIndex(side, linearIndex);
                slotView.ConfigureSlot(side, mappedSlotIndex);
                slotView.SetDragEnabled(bindClickForDeploy);
                lookup[mappedSlotIndex] = slotView;

                if (bindClickForDeploy)
                {
                    slotView.Clicked += HandleDeploySlotClicked;
                    slotView.DragStarted += HandleDeploySlotDragStarted;
                    slotView.Dragging += HandleDeploySlotDragging;
                    slotView.DragEnded += HandleDeploySlotDragEnded;
                    slotView.DroppedOnSlot += HandleDeploySlotDropped;
                    slotView.DragPointerEntered += HandleDeploySlotDragPointerEntered;
                    slotView.DragPointerExited += HandleDeploySlotDragPointerExited;
                }

                if (bindHoverForTooltip)
                {
                    slotView.Hovered += HandleSlotHovered;
                    slotView.HoverExited += HandleSlotHoverExited;
                }
            }
        }

        private static void BindLookupToUnits(
            Dictionary<int, UnitSlotView> lookup,
            IReadOnlyList<ICharacterBase> units,
            Func<ICharacterBase, string> titleSelector,
            Func<ICharacterBase, Sprite> portraitSelector)
        {
            var unitBySlot = new Dictionary<int, ICharacterBase>(GridSlotMapping.SlotCount);
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    ICharacterBase unit = units[i];
                    if (unit != null)
                    {
                        unitBySlot[unit.SlotIndex] = unit;
                    }
                }
            }

            foreach (KeyValuePair<int, UnitSlotView> kvp in lookup)
            {
                if (unitBySlot.TryGetValue(kvp.Key, out ICharacterBase unit))
                {
                    string title = titleSelector != null ? titleSelector(unit) : null;
                    Sprite portrait = portraitSelector != null ? portraitSelector(unit) : null;
                    kvp.Value.BindUnit(unit, title, portrait);
                }
                else
                {
                    kvp.Value.UnbindUnit();
                }
            }
        }

        private void RebuildPortraitLookup()
        {
            _portraitLookup.Clear();
            if (portraitEntries == null)
            {
                return;
            }

            for (int i = 0; i < portraitEntries.Length; i++)
            {
                CharacterPortraitEntry entry = portraitEntries[i];
                if (!string.IsNullOrWhiteSpace(entry.unitId) && entry.portraitSprite != null)
                {
                    _portraitLookup[entry.unitId.Trim()] = entry.portraitSprite;
                }
            }
        }

        private Sprite ResolvePortraitForUnit(ICharacterBase unit)
        {
            return unit != null ? ResolvePortraitByUnitId(unit.InstanceId) : null;
        }

        private Sprite ResolvePortraitByUnitId(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            _portraitLookup.TryGetValue(unitId.Trim(), out Sprite sprite);
            return sprite;
        }

        private void BindButtonListeners()
        {
            if (deployButton != null)
            {
                deployButton.onClick.AddListener(HandleDeployButtonClicked);
            }

            if (startBattleButton != null)
            {
                startBattleButton.onClick.AddListener(HandleStartBattleClicked);
            }

            if (stageRulesButton != null)
            {
                stageRulesButton.onClick.AddListener(HandleStageRulesClicked);
            }

            if (characterInfoButton != null)
            {
                characterInfoButton.onClick.AddListener(HandleCharacterInfoClicked);
            }

            Button resolvedEnemyDetail = ResolvedEnemyDetailButton;
            if (resolvedEnemyDetail != null)
            {
                resolvedEnemyDetail.onClick.AddListener(HandleEnemyDetailClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (stageRulesCloseButton != null)
            {
                stageRulesCloseButton.onClick.AddListener(HandleStageRulesCloseClicked);
            }

            if (deployConfirmButton != null)
            {
                deployConfirmButton.onClick.AddListener(HandleDeployConfirmClicked);
            }

            if (deployExitButton != null)
            {
                deployExitButton.onClick.AddListener(HandleDeployExitClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(HandleRestartClicked);
            }

            if (resultReturnMainButton != null)
            {
                resultReturnMainButton.onClick.AddListener(HandleResultReturnMainClicked);
            }

            if (skipBattleButton != null)
            {
                skipBattleButton.onClick.AddListener(HandleSkipBattleClicked);
            }

            if (buffDraftCloseButton != null)
            {
                buffDraftCloseButton.onClick.AddListener(HandleBuffDraftCloseClicked);
            }

            if (skipBuffButton != null)
            {
                skipBuffButton.onClick.AddListener(OnSkipBuffClicked);
            }

            if (buffChoiceCards != null)
            {
                for (int i = 0; i < buffChoiceCards.Length; i++)
                {
                    BuffChoiceCardView card = buffChoiceCards[i];
                    if (card != null)
                    {
                        BuffChoiceCardView capturedCard = card;
                        Action<string, Vector2> hoverHandler = (tokenText, screenPos) =>
                            ShowKeywordLinkPopup(
                                capturedCard.DescriptionText,
                                capturedCard.ResetKeywordHoverStateSilent,
                                capturedCard.ActiveKeywordCatalog,
                                tokenText,
                                screenPos);
                        _buffCardHoverHandlers[capturedCard] = hoverHandler;
                        capturedCard.Selected += HandleBuffCardSelected;
                        capturedCard.KeywordTokenHovered += hoverHandler;
                        capturedCard.KeywordTokenHoverExited += HandleBuffCardKeywordHoverExited;
                    }
                }
            }

            if (rosterButtons != null)
            {
                for (int i = 0; i < rosterButtons.Length; i++)
                {
                    int capturedIndex = i;
                    if (rosterButtons[i] != null)
                    {
                        rosterButtons[i].onClick.AddListener(() => HandleRosterButtonClicked(capturedIndex));
                    }
                }
            }

            if (buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    int capturedIndex = i;
                    if (buffChoiceButtons[i] != null)
                    {
                        buffChoiceButtons[i].onClick.AddListener(() => HandleBuffChoiceClicked(capturedIndex));
                    }
                }
            }
        }

        private void UnbindButtonListeners()
        {
            if (deployButton != null)
            {
                deployButton.onClick.RemoveListener(HandleDeployButtonClicked);
            }

            if (startBattleButton != null)
            {
                startBattleButton.onClick.RemoveListener(HandleStartBattleClicked);
            }

            if (stageRulesButton != null)
            {
                stageRulesButton.onClick.RemoveListener(HandleStageRulesClicked);
            }

            if (characterInfoButton != null)
            {
                characterInfoButton.onClick.RemoveListener(HandleCharacterInfoClicked);
            }

            Button resolvedEnemyDetail = ResolvedEnemyDetailButton;
            if (resolvedEnemyDetail != null)
            {
                resolvedEnemyDetail.onClick.RemoveListener(HandleEnemyDetailClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (stageRulesCloseButton != null)
            {
                stageRulesCloseButton.onClick.RemoveListener(HandleStageRulesCloseClicked);
            }

            if (deployConfirmButton != null)
            {
                deployConfirmButton.onClick.RemoveListener(HandleDeployConfirmClicked);
            }

            if (deployExitButton != null)
            {
                deployExitButton.onClick.RemoveListener(HandleDeployExitClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveListener(HandleRestartClicked);
            }

            if (resultReturnMainButton != null)
            {
                resultReturnMainButton.onClick.RemoveListener(HandleResultReturnMainClicked);
            }

            if (skipBattleButton != null)
            {
                skipBattleButton.onClick.RemoveListener(HandleSkipBattleClicked);
            }

            if (buffDraftCloseButton != null)
            {
                buffDraftCloseButton.onClick.RemoveListener(HandleBuffDraftCloseClicked);
            }

            if (skipBuffButton != null)
            {
                skipBuffButton.onClick.RemoveListener(OnSkipBuffClicked);
            }

            if (buffChoiceCards != null)
            {
                for (int i = 0; i < buffChoiceCards.Length; i++)
                {
                    BuffChoiceCardView card = buffChoiceCards[i];
                    if (card != null)
                    {
                        card.Selected -= HandleBuffCardSelected;
                        if (_buffCardHoverHandlers.TryGetValue(card, out Action<string, Vector2> hoverHandler))
                        {
                            card.KeywordTokenHovered -= hoverHandler;
                            _buffCardHoverHandlers.Remove(card);
                        }

                        card.KeywordTokenHoverExited -= HandleBuffCardKeywordHoverExited;
                    }
                }
            }

            _buffCardHoverHandlers.Clear();

            if (rosterButtons != null)
            {
                for (int i = 0; i < rosterButtons.Length; i++)
                {
                    if (rosterButtons[i] != null)
                    {
                        rosterButtons[i].onClick.RemoveAllListeners();
                    }
                }
            }

            if (buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    if (buffChoiceButtons[i] != null)
                    {
                        buffChoiceButtons[i].onClick.RemoveAllListeners();
                    }
                }
            }
        }

        private void UnbindSlotListeners(IEnumerable<UnitSlotView> slots)
        {
            if (slots == null)
            {
                return;
            }

            foreach (UnitSlotView slot in slots)
            {
                if (slot != null)
                {
                    slot.Clicked -= HandleDeploySlotClicked;
                    slot.DragStarted -= HandleDeploySlotDragStarted;
                    slot.Dragging -= HandleDeploySlotDragging;
                    slot.DragEnded -= HandleDeploySlotDragEnded;
                    slot.DroppedOnSlot -= HandleDeploySlotDropped;
                    slot.DragPointerEntered -= HandleDeploySlotDragPointerEntered;
                    slot.DragPointerExited -= HandleDeploySlotDragPointerExited;
                    slot.Hovered -= HandleSlotHovered;
                    slot.HoverExited -= HandleSlotHoverExited;
                    slot.UnbindUnit();
                }
            }
        }

        private void ResolveAndConfigureRosterCards()
        {
            UnbindRosterCardListeners();
            _resolvedRosterCards.Clear();

            if (rosterButtons == null || rosterButtons.Length == 0)
            {
                return;
            }

            for (int i = 0; i < rosterButtons.Length; i++)
            {
                Button btn = rosterButtons[i];
                DeployRosterCardView card = null;

                if (rosterCards != null && i < rosterCards.Length && rosterCards[i] != null)
                {
                    card = rosterCards[i];
                }
                else if (btn != null)
                {
                    card = btn.GetComponent<DeployRosterCardView>();
                    if (card == null)
                    {
                        card = btn.gameObject.AddComponent<DeployRosterCardView>();
                    }
                }

                if (card != null)
                {
                    GameObject externalBadge = rosterDeployedBadges != null && i < rosterDeployedBadges.Length
                        ? rosterDeployedBadges[i]
                        : null;
                    TMP_Text fontSource = rosterButtonLabels != null && i < rosterButtonLabels.Length
                        ? rosterButtonLabels[i]
                        : null;
                    card.ConfigureBadgeFallback(externalBadge, fontSource);
                    card.DragStarted += HandleRosterCardDragStarted;
                    card.Dragging += HandleRosterCardDragging;
                    card.DragEnded += HandleRosterCardDragEnded;
                    card.DroppedOnCard += HandleRosterCardDropped;
                }

                _resolvedRosterCards.Add(card);
            }
        }

        private void UnbindRosterCardListeners()
        {
            for (int i = 0; i < _resolvedRosterCards.Count; i++)
            {
                DeployRosterCardView card = _resolvedRosterCards[i];
                if (card != null)
                {
                    card.DragStarted -= HandleRosterCardDragStarted;
                    card.Dragging -= HandleRosterCardDragging;
                    card.DragEnded -= HandleRosterCardDragEnded;
                    card.DroppedOnCard -= HandleRosterCardDropped;
                }
            }
        }

        private void HandleDeployButtonClicked() => DeployRequested?.Invoke();
        private void HandleStartBattleClicked() => StartBattleRequested?.Invoke();
        private void HandleStageRulesClicked() => StageRulesRequested?.Invoke();
        private void HandleCharacterInfoClicked()
        {
            if (_combatHudVisible || !_battleSceneHudVisible)
            {
                return;
            }

            CharacterInfoRequested?.Invoke();
        }

        private void HandleEnemyDetailClicked()
        {
            if (_combatHudVisible || !_battleSceneHudVisible)
            {
                return;
            }

            EnemyDetailRequested?.Invoke();
        }

        private void EnsureEnemyDetailButton()
        {
            if (enemyDetailButton != null || _runtimeEnemyDetailButton != null)
            {
                return;
            }

            Transform buttonParent = transform;
            bool insideLayoutGroup = false;
            int siblingIndex = -1;

            if (characterInfoButton != null && characterInfoButton.transform.parent != null)
            {
                // 与角色信息按钮保持同一父节点（如 MainPageRoot 或顶部栏 LayoutGroup），
                // 避免挂入 combatHudRoot（备战期关闭、战斗期开启的反向生命周期）
                buttonParent = characterInfoButton.transform.parent;
                if (buttonParent.GetComponent<LayoutGroup>() != null)
                {
                    insideLayoutGroup = true;
                    siblingIndex = characterInfoButton.transform.GetSiblingIndex() + 1;
                }
            }
            else if (enemyGridRoot != null && enemyGridRoot.parent != null)
            {
                buttonParent = enemyGridRoot.parent;
            }
            else if (combatHudRoot != null && combatHudRoot.transform.parent != null)
            {
                // 归入 combatHudRoot 的父节点（MainPageRoot），避免覆盖在独立全屏页之上且不受 combatHudRoot 战斗期开关反向影响
                buttonParent = combatHudRoot.transform.parent;
            }

            _runtimeEnemyDetailButton = TacticalUiTheme.CreateStyledButton(
                "Btn_EnemyDetail_Runtime",
                buttonParent,
                FontSourceText,
                "敌方详情",
                19f,
                new Color(0.247f, 0.094f, 0.118f, 0.96f),
                new Color(0.976f, 0.451f, 0.086f, 0.95f),
                new Vector2(144f, 44f),
                out TextMeshProUGUI label,
                1.8f);
            TacticalUiTheme.ConfigureHeaderButtonLabel(label, 14f, 19f);

            if (insideLayoutGroup)
            {
                if (siblingIndex >= 0 && siblingIndex <= buttonParent.childCount)
                {
                    _runtimeEnemyDetailButton.transform.SetSiblingIndex(siblingIndex);
                }

                TacticalUiTheme.ConfigureHeaderRightItem(_runtimeEnemyDetailButton.gameObject, 112f, 144f, 44f);
            }
            else
            {
                RectTransform btnRect = _runtimeEnemyDetailButton.GetComponent<RectTransform>();
                btnRect.anchorMin = new Vector2(1f, 1f);
                btnRect.anchorMax = new Vector2(1f, 1f);
                btnRect.pivot = new Vector2(1f, 1f);
                btnRect.anchoredPosition = new Vector2(-28f, -104f);
                btnRect.sizeDelta = new Vector2(144f, 44f);
            }

            _runtimeEnemyDetailButton.gameObject.SetActive(_battleSceneHudVisible && !_combatHudVisible);
            _runtimeEnemyDetailButton.interactable = _canDeployInteractable && !_combatHudVisible;
        }
        private void HandleReturnToStartClicked()
        {
            HideBuffKeywordPopup();
            ReturnToStartRequested?.Invoke();
        }

        private void HandleSettingsClicked()
        {
            HideBuffKeywordPopup();
            SettingsRequested?.Invoke();
        }

        private void HandleStageRulesCloseClicked()
        {
            HideBuffKeywordPopup();
            StageRulesCloseRequested?.Invoke();
        }

        private void HandleDeployConfirmClicked() => DeployConfirmRequested?.Invoke();
        private void HandleDeployExitClicked() => DeployExitRequested?.Invoke();
        private void HandleSkipBattleClicked() => SkipBattleRequested?.Invoke();

        private void HandleBuffDraftCloseClicked()
        {
            HideBuffKeywordPopup();
            BuffDraftCloseRequested?.Invoke();
        }

        private void HandleResultReturnMainClicked()
        {
            HideBuffKeywordPopup();
            ResultReturnMainRequested?.Invoke();
        }

        private void HandleRestartClicked()
        {
            ResultPrimaryActionRequested?.Invoke();
            RestartRequested?.Invoke();
        }

        private void HandleBuffCardSelected(string buffId)
        {
            HideBuffKeywordPopup();
            if (!string.IsNullOrEmpty(buffId))
            {
                BuffChoiceSelected?.Invoke(buffId);
            }
        }

        private void EnsureSideBuffLinkHoverRelays()
        {
            EnsureKeywordLinkHoverRelay(playerBuffListText, ref _playerBuffLinkRelay);
            if (playerRelicListText != null && playerRelicListText != playerBuffListText)
            {
                EnsureKeywordLinkHoverRelay(playerRelicListText, ref _playerRelicLinkRelay);
            }

            EnsureKeywordLinkHoverRelay(enemyBuffListText, ref _enemyBuffLinkRelay);
            // T76：布阵页左侧 Buff 池已移除，不再为 deployBuffListText 绑定悬停中继
        }

        /// <summary>
        /// T76：隐藏布阵页（Panel_Deploy）左侧的「我方 Buff 及 Debuff」面板容器（含其内部文本与遗物拼接），
        /// 避免与中间九宫格、角色立绘及右侧角色池产生文字重叠；主战斗界面左侧 Buff 栏保持不变。
        /// </summary>
        private void HideDeployBuffBarIfPresent()
        {
            GameObject barRoot = ResolveDeployBuffBarContainer();
            if (barRoot != null && barRoot.activeSelf)
            {
                barRoot.SetActive(false);
            }

            if (deployBuffListText != null)
            {
                deployBuffListText.text = string.Empty;
                deployBuffListText.raycastTarget = false;
                if (barRoot == null && deployBuffListText.gameObject.activeSelf)
                {
                    deployBuffListText.gameObject.SetActive(false);
                }
            }
        }

        private GameObject ResolveDeployBuffBarContainer()
        {
            if (deployBuffListText != null && panelDeploy != null)
            {
                Transform cursor = deployBuffListText.transform;
                while (cursor != null && cursor.parent != null)
                {
                    if (cursor.parent == panelDeploy.transform)
                    {
                        return cursor.gameObject;
                    }

                    cursor = cursor.parent;
                }
            }

            if (panelDeploy != null)
            {
                Transform namedBar = panelDeploy.transform.Find("DeployBuffBar");
                if (namedBar != null)
                {
                    return namedBar.gameObject;
                }
            }

            return null;
        }

        private void EnsureStageRulesLinkHoverRelay()
        {
            EnsureKeywordLinkHoverRelay(stageRulesBodyText, ref _stageRulesLinkRelay);
        }

        private void EnsureKeywordLinkHoverRelay(TMP_Text targetText, ref StageRulesLinkHoverRelay cachedRelay)
        {
            if (targetText == null)
            {
                return;
            }

            targetText.richText = true;
            targetText.raycastTarget = true;

            if (cachedRelay == null)
            {
                cachedRelay = targetText.GetComponent<StageRulesLinkHoverRelay>();
                if (cachedRelay == null)
                {
                    cachedRelay = targetText.gameObject.AddComponent<StageRulesLinkHoverRelay>();
                }
            }

            TMP_Text capturedText = targetText;
            StageRulesLinkHoverRelay capturedRelay = cachedRelay;
            cachedRelay.Bind(
                targetText,
                () => _keywordParser.Catalog,
                (tokenText, screenPosition) => ShowKeywordLinkPopup(
                    capturedText,
                    capturedRelay.ResetStateSilent,
                    _keywordParser.Catalog,
                    tokenText,
                    screenPosition),
                HandleBuffCardKeywordHoverExited,
                HandleRelicLinkHovered,
                HandleRelicLinkHoverExited);
        }

        private void HandleRelicLinkHovered(string relicId, Vector2 screenPosition)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                return;
            }

            if (!_ownedRelicsById.TryGetValue(relicId, out RelicDefinition relic)
                && !RelicCatalog.Default.TryGetById(relicId, out relic))
            {
                return;
            }

            HideBuffKeywordPopup();
            ShowRelicHoverTooltip(relic, screenPosition);
        }

        private void HandleRelicLinkHoverExited()
        {
            if (hoverTooltipView != null && hoverTooltipView.ActiveRelic != null)
            {
                hoverTooltipView.RequestHideFromTrigger();
            }

            if (_runtimeRelicHoverTooltip != null && _runtimeRelicHoverTooltip.ActiveRelic != null)
            {
                _runtimeRelicHoverTooltip.RequestHideFromTrigger();
            }
        }

        /// <summary>显示遗物悬停详情浮窗（优先复用已连线且活跃父级下的 UnitHoverTooltipView，否则创建运行时兜底浮窗）。</summary>
        public void ShowRelicHoverTooltip(RelicDefinition relic, Vector2 screenPosition)
        {
            if (relic == null)
            {
                return;
            }

            UnitHoverTooltipView targetTooltip = ResolveOrCreateRelicHoverTooltip();
            targetTooltip?.ShowRelic(relic, screenPosition, _keywordParser);
        }

        private UnitHoverTooltipView ResolveOrCreateRelicHoverTooltip()
        {
            if (hoverTooltipView != null
                && (hoverTooltipView.transform.parent == null || hoverTooltipView.transform.parent.gameObject.activeInHierarchy))
            {
                return hoverTooltipView;
            }

            if (_runtimeRelicHoverTooltip == null)
            {
                if (_rootCanvas == null)
                {
                    _rootCanvas = GetComponentInParent<Canvas>();
                }

                Transform parent = _rootCanvas != null ? _rootCanvas.transform : transform;
                _runtimeRelicHoverTooltip = UnitHoverTooltipView.CreateRuntimeFallbackTooltip(
                    parent,
                    FontSourceText,
                    "MainBattleRelicHoverTooltip_Runtime");
            }

            return _runtimeRelicHoverTooltip;
        }

        private void HideRelicHoverTooltip()
        {
            if (hoverTooltipView != null && hoverTooltipView.ActiveRelic != null)
            {
                hoverTooltipView.Hide();
            }

            if (_runtimeRelicHoverTooltip != null)
            {
                _runtimeRelicHoverTooltip.Hide();
            }
        }

        private void HandleBuffCardKeywordHovered(string tokenText, Vector2 screenPosition)
        {
            ShowKeywordLinkPopup(null, null, _keywordParser.Catalog, tokenText, screenPosition);
        }

        private void ShowKeywordLinkPopup(
            TMP_Text hostText,
            Action resetSourceSilent,
            KeywordCatalog catalog,
            string tokenText,
            Vector2 screenPosition)
        {
            KeywordCatalog effectiveCatalog = catalog ?? _keywordParser.Catalog ?? KeywordCatalog.Default;
            KeywordTextParser activeParser = ReferenceEquals(effectiveCatalog, _keywordParser.Catalog)
                ? _keywordParser
                : new KeywordTextParser(effectiveCatalog);

            if (!activeParser.TryParseSingleToken(tokenText, out KeywordTextToken token)
                || !token.IsKeyword
                || KeywordTooltipCardView.IsGenericRolePassiveKeyword(token.Keyword))
            {
                HideBuffKeywordPopup();
                return;
            }

            if (_activeKeywordLinkResetSilent != null && _activeKeywordLinkResetSilent != resetSourceSilent)
            {
                _activeKeywordLinkResetSilent.Invoke();
            }

            _activeKeywordLinkHost = hostText;
            _activeKeywordLinkCatalog = effectiveCatalog;
            _activeKeywordLinkResetSilent = resetSourceSilent;
            _activeKeywordTokenText = tokenText;
            ScrollRect hostScrollRect = hostText != null ? hostText.GetComponentInParent<ScrollRect>() : null;
            _activeKeywordLinkViewport = hostScrollRect != null ? hostScrollRect.viewport : null;

            if (_runtimeBuffKeywordPopup == null)
            {
                if (_rootCanvas == null)
                {
                    _rootCanvas = GetComponentInParent<Canvas>();
                }

                Transform parent = _rootCanvas != null
                    ? _rootCanvas.transform
                    : (panelBuffDraft != null ? panelBuffDraft.transform : transform);
                TMP_Text fontSource = stageRulesBodyText != null
                    ? stageRulesBodyText
                    : (playerBuffListText != null
                        ? playerBuffListText
                        : (buffDraftTitleText != null
                            ? buffDraftTitleText
                            : (buffChoiceLabels != null && buffChoiceLabels.Length > 0 ? buffChoiceLabels[0] : null)));

                _runtimeBuffKeywordPopup = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSource,
                    "BuffKeywordPopup_Runtime");
                _runtimeBuffKeywordPopup.SetNonInteractiveTooltipMode(true);
            }

            _runtimeBuffKeywordPopup.SetNonInteractiveTooltipMode(true);
            _runtimeBuffKeywordPopup.BindToken(token, activeParser);
            ConfigureBuffKeywordPopupNonBlocking(_runtimeBuffKeywordPopup);

            RectTransform popupRect = _runtimeBuffKeywordPopup.transform as RectTransform;
            if (popupRect != null)
            {
                popupRect.SetAsLastSibling();
                if (popupRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(popupRect);
                }

                PositionBuffKeywordPopup(popupRect, screenPosition);
            }
        }

        private static void ConfigureBuffKeywordPopupNonBlocking(KeywordTooltipCardView popup)
        {
            if (popup == null)
            {
                return;
            }

            CanvasGroup cg = popup.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = popup.gameObject.AddComponent<CanvasGroup>();
            }

            cg.blocksRaycasts = false;
            cg.interactable = false;

            Graphic[] graphics = popup.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].raycastTarget = false;
                }
            }
        }

        private void HandleBuffCardKeywordHoverExited()
        {
            HideBuffKeywordPopup();
        }

        private void HideBuffKeywordPopup()
        {
            Action resetSource = _activeKeywordLinkResetSilent;
            _activeKeywordLinkHost = null;
            _activeKeywordLinkViewport = null;
            _activeKeywordLinkCatalog = null;
            _activeKeywordLinkResetSilent = null;
            _activeKeywordTokenText = null;
            resetSource?.Invoke();

            if (_runtimeBuffKeywordPopup != null)
            {
                _runtimeBuffKeywordPopup.Hide();
            }
        }

        /// <summary>
        /// 每帧复检当前浮窗宿主文本的激活状态与指针是否仍在有效关键词链接内，
        /// 防止因滚动、节点隐藏或射线边界抖动导致的弹窗粘屏残留。
        /// </summary>
        internal void ValidateActiveKeywordPopupHover(Vector2? pointerScreenPositionOverride = null)
        {
            if (_runtimeBuffKeywordPopup == null || !_runtimeBuffKeywordPopup.IsVisible)
            {
                return;
            }

            if (_activeKeywordLinkHost == null || !_activeKeywordLinkHost.gameObject.activeInHierarchy)
            {
                HideBuffKeywordPopup();
                return;
            }

            Vector2 pointerPos;
            if (pointerScreenPositionOverride.HasValue)
            {
                pointerPos = pointerScreenPositionOverride.Value;
            }
            else if (!TryGetCurrentPointerScreenPosition(out pointerPos))
            {
                return;
            }

            string rawText = _activeKeywordLinkHost.text;
            if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
            {
                HideBuffKeywordPopup();
                return;
            }

            if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
            {
                _activeKeywordLinkHost.ForceMeshUpdate();
            }

            if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
            {
                HideBuffKeywordPopup();
                return;
            }

            Canvas canvas = _activeKeywordLinkHost.canvas;
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;

            if (_activeKeywordLinkViewport != null
                && !RectTransformUtility.RectangleContainsScreenPoint(_activeKeywordLinkViewport, pointerPos, cam))
            {
                HideBuffKeywordPopup();
                return;
            }

            int linkIndex = TMP_TextUtilities.FindIntersectingLink(_activeKeywordLinkHost, pointerPos, cam);
            if (linkIndex < 0 || linkIndex >= _activeKeywordLinkHost.textInfo.linkCount)
            {
                HideBuffKeywordPopup();
                return;
            }

            TMP_LinkInfo linkInfo = _activeKeywordLinkHost.textInfo.linkInfo[linkIndex];
            KeywordCatalog catalog = _activeKeywordLinkCatalog ?? _keywordParser.Catalog ?? KeywordCatalog.Default;
            if (!KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), catalog, out string tokenText))
            {
                HideBuffKeywordPopup();
                return;
            }

            KeywordTextParser activeParser = ReferenceEquals(catalog, _keywordParser.Catalog)
                ? _keywordParser
                : new KeywordTextParser(catalog);
            if (!activeParser.TryParseSingleToken(tokenText, out KeywordTextToken token)
                || !token.IsKeyword
                || KeywordTooltipCardView.IsGenericRolePassiveKeyword(token.Keyword))
            {
                HideBuffKeywordPopup();
                return;
            }

            if (!StringComparer.Ordinal.Equals(_activeKeywordTokenText, tokenText))
            {
                ShowKeywordLinkPopup(
                    _activeKeywordLinkHost,
                    _activeKeywordLinkResetSilent,
                    catalog,
                    tokenText,
                    pointerPos);
            }
        }

        private static bool TryGetCurrentPointerScreenPosition(out Vector2 screenPosition)
        {
            if (!_pointerReflectionResolved)
            {
                _pointerReflectionResolved = true;
                Type pointerType = Type.GetType("UnityEngine.InputSystem.Pointer, Unity.InputSystem");
                if (pointerType != null)
                {
                    _inputSystemPointerCurrentProperty = pointerType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    _inputSystemPointerPositionProperty = pointerType.GetProperty("position", BindingFlags.Public | BindingFlags.Instance);
                    if (_inputSystemPointerPositionProperty != null)
                    {
                        _inputSystemPositionReadValueMethod = _inputSystemPointerPositionProperty.PropertyType.GetMethod(
                            "ReadValue",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            Type.EmptyTypes,
                            null);
                    }
                }
            }

            if (_inputSystemPointerCurrentProperty != null
                && _inputSystemPointerPositionProperty != null
                && _inputSystemPositionReadValueMethod != null)
            {
                try
                {
                    object currentPointer = _inputSystemPointerCurrentProperty.GetValue(null, null);
                    if (currentPointer != null)
                    {
                        object positionControl = _inputSystemPointerPositionProperty.GetValue(currentPointer, null);
                        if (positionControl != null)
                        {
                            object value = _inputSystemPositionReadValueMethod.Invoke(positionControl, null);
                            if (value is Vector2 vec)
                            {
                                screenPosition = vec;
                                return true;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Fall through to legacy input fallback.
                }
            }

            try
            {
                Vector3 legacyMousePos = Input.mousePosition;
                screenPosition = new Vector2(legacyMousePos.x, legacyMousePos.y);
                return true;
            }
            catch (InvalidOperationException)
            {
                screenPosition = Vector2.zero;
                return false;
            }
        }

        private void PositionBuffKeywordPopup(RectTransform popupRect, Vector2 screenPosition)
        {
            if (popupRect == null)
            {
                return;
            }

            Vector2 targetPos = screenPosition + new Vector2(18f, -18f);
            RectTransform parentRect = popupRect.parent as RectTransform;
            if (parentRect == null)
            {
                popupRect.position = targetPos;
                return;
            }

            Camera cam = _rootCanvas != null && _rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _rootCanvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, targetPos, cam, out Vector2 localPoint))
            {
                const float padding = 16f;
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 size = popupRect.rect.size;
                Vector2 pivot = popupRect.pivot;

                float minX = -halfParent.x + padding + size.x * pivot.x;
                float maxX = halfParent.x - padding - size.x * (1f - pivot.x);
                float minY = -halfParent.y + padding + size.y * pivot.y;
                float maxY = halfParent.y - padding - size.y * (1f - pivot.y);

                if (maxX >= minX)
                {
                    localPoint.x = Mathf.Clamp(localPoint.x, minX, maxX);
                }

                if (maxY >= minY)
                {
                    localPoint.y = Mathf.Clamp(localPoint.y, minY, maxY);
                }

                popupRect.anchoredPosition = localPoint;
            }
        }

        private Button EnsureSkipBuffButton()
        {
            if (skipBuffButton != null)
            {
                return skipBuffButton;
            }

            if (_runtimeSkipBuffButton != null || panelBuffDraft == null)
            {
                return _runtimeSkipBuffButton;
            }

            var btnGo = new GameObject(
                "Btn_SkipBuff_Runtime",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button));
            btnGo.transform.SetParent(panelBuffDraft.transform, false);

            RectTransform rect = btnGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 36f);
            rect.sizeDelta = new Vector2(240f, 52f);

            Image bg = btnGo.GetComponent<Image>();
            bg.color = new Color(0.180f, 0.235f, 0.333f, 0.94f);

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(OnSkipBuffClicked);

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(btnGo.transform, false);
            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(12f, 6f);
            labelRect.offsetMax = new Vector2(-12f, -6f);

            TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
            TMP_Text fontSource = buffDraftTitleText != null
                ? buffDraftTitleText
                : (buffChoiceLabels != null && buffChoiceLabels.Length > 0 ? buffChoiceLabels[0] : null);
            if (fontSource != null)
            {
                if (fontSource.font != null)
                {
                    tmp.font = fontSource.font;
                }

                if (fontSource.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                }
            }

            tmp.text = "> 拒绝 / 跳过";
            tmp.fontSize = 22f;
            tmp.color = new Color(0.886f, 0.910f, 0.941f, 1f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            _runtimeSkipBuffButton = btn;
            return _runtimeSkipBuffButton;
        }

        private void HandleSlotHovered(UnitSlotView slotView, Vector2 screenPosition)
        {
            if (slotView != null)
            {
                SlotHovered?.Invoke(slotView, screenPosition);
            }
        }

        private void HandleSlotHoverExited(UnitSlotView slotView)
        {
            SlotHoverExited?.Invoke(slotView);
        }

        private void HandleDeploySlotClicked(UnitSlotView slotView)
        {
            if (slotView != null)
            {
                DeploySlotClicked?.Invoke(slotView.SlotIndex);
            }
        }

        private void HandleRosterButtonClicked(int index)
        {
            if (index >= 0
                && index < _resolvedRosterCards.Count
                && _resolvedRosterCards[index] != null
                && _resolvedRosterCards[index].ShouldSuppressClick)
            {
                return;
            }

            if (index >= 0 && index < _rosterUnitIds.Count && !string.IsNullOrEmpty(_rosterUnitIds[index]))
            {
                RosterUnitClicked?.Invoke(_rosterUnitIds[index]);
            }
        }

        private void HandleRosterCardDragStarted(DeployRosterCardView card, PointerEventData eventData)
        {
            if (card == null || string.IsNullOrWhiteSpace(card.UnitId))
            {
                return;
            }

            ClearAllDeployDropHighlights();
            _activeDeployDrag = new ActiveDeployDrag
            {
                SourceKind = DeployDragSourceKind.RosterCard,
                UnitId = card.UnitId,
                SourceSlotIndex = 0,
                DropHandled = false
            };

            ShowDeployDragGhost(card.DisplayName, card.PortraitSprite, eventData != null ? eventData.position : Vector2.zero);
        }

        private void HandleRosterCardDragging(DeployRosterCardView card, PointerEventData eventData)
        {
            if (!_activeDeployDrag.IsActive || eventData == null)
            {
                return;
            }

            UpdateDeployDragGhostPosition(eventData.position);
        }

        private void HandleRosterCardDragEnded(DeployRosterCardView card, PointerEventData eventData)
        {
            CompleteDeployDragWithFallback(eventData);
        }

        private void HandleRosterCardDropped(DeployRosterCardView targetCard, PointerEventData eventData)
        {
            if (!_activeDeployDrag.IsActive || _activeDeployDrag.SourceKind != DeployDragSourceKind.DeploySlot)
            {
                return;
            }

            int sourceSlot = _activeDeployDrag.SourceSlotIndex;
            _activeDeployDrag.DropHandled = true;
            CancelActiveDeployDrag();
            DeploySlotDraggedOutToRoster?.Invoke(sourceSlot);
        }

        private void HandleDeploySlotDragStarted(UnitSlotView slotView, PointerEventData eventData)
        {
            if (slotView == null || !slotView.HasUnit)
            {
                return;
            }

            ClearAllDeployDropHighlights();
            ICharacterBase boundUnit = slotView.BoundUnit;
            string displayName = CharacterProfileCatalog.ResolveForUnit(boundUnit).DisplayName;
            Sprite portrait = slotView.PortraitSprite != null
                ? slotView.PortraitSprite
                : ResolvePortraitForUnit(boundUnit);

            _activeDeployDrag = new ActiveDeployDrag
            {
                SourceKind = DeployDragSourceKind.DeploySlot,
                UnitId = boundUnit.InstanceId,
                SourceSlotIndex = slotView.SlotIndex,
                DropHandled = false
            };

            ShowDeployDragGhost(displayName, portrait, eventData != null ? eventData.position : Vector2.zero);
        }

        private void HandleDeploySlotDragging(UnitSlotView slotView, PointerEventData eventData)
        {
            if (!_activeDeployDrag.IsActive || eventData == null)
            {
                return;
            }

            UpdateDeployDragGhostPosition(eventData.position);
        }

        private void HandleDeploySlotDragEnded(UnitSlotView slotView, PointerEventData eventData)
        {
            CompleteDeployDragWithFallback(eventData);
        }

        private void HandleDeploySlotDropped(UnitSlotView targetSlot, PointerEventData eventData)
        {
            if (!_activeDeployDrag.IsActive || targetSlot == null)
            {
                return;
            }

            ActiveDeployDrag drag = _activeDeployDrag;
            _activeDeployDrag.DropHandled = true;
            CancelActiveDeployDrag();
            DispatchDeployDropToSlot(drag, targetSlot.SlotIndex);
        }

        private void HandleDeploySlotDragPointerEntered(UnitSlotView slotView)
        {
            if (!_activeDeployDrag.IsActive || slotView == null)
            {
                return;
            }

            ClearAllDeployDropHighlights();
            slotView.SetDropTargetHighlight(true);
        }

        private void HandleDeploySlotDragPointerExited(UnitSlotView slotView)
        {
            if (slotView != null)
            {
                slotView.SetDropTargetHighlight(false);
            }
        }

        private void CompleteDeployDragWithFallback(PointerEventData eventData)
        {
            if (!_activeDeployDrag.IsActive)
            {
                CancelActiveDeployDrag();
                return;
            }

            ActiveDeployDrag drag = _activeDeployDrag;
            CancelActiveDeployDrag();

            if (drag.DropHandled || eventData == null)
            {
                return;
            }

            Camera eventCamera = ResolveCanvasEventCamera(eventData);
            if (TryFindDeploySlotAtScreenPoint(eventData.position, eventCamera, out UnitSlotView hitSlot))
            {
                DispatchDeployDropToSlot(drag, hitSlot.SlotIndex);
                return;
            }

            if (drag.SourceKind == DeployDragSourceKind.DeploySlot
                && IsScreenPointOverRosterArea(eventData.position, eventCamera))
            {
                DeploySlotDraggedOutToRoster?.Invoke(drag.SourceSlotIndex);
            }
        }

        private void DispatchDeployDropToSlot(ActiveDeployDrag drag, int targetSlotIndex)
        {
            if (drag.SourceKind == DeployDragSourceKind.RosterCard)
            {
                if (!string.IsNullOrWhiteSpace(drag.UnitId))
                {
                    RosterUnitDroppedOnDeploySlot?.Invoke(drag.UnitId, targetSlotIndex);
                }

                return;
            }

            if (drag.SourceKind == DeployDragSourceKind.DeploySlot && drag.SourceSlotIndex != targetSlotIndex)
            {
                DeploySlotDroppedOnDeploySlot?.Invoke(drag.SourceSlotIndex, targetSlotIndex);
            }
        }

        private void CancelActiveDeployDrag()
        {
            _activeDeployDrag = default;
            ClearAllDeployDropHighlights();
            HideDeployDragGhost();

            for (int i = 0; i < _resolvedRosterCards.Count; i++)
            {
                _resolvedRosterCards[i]?.CancelDragVisual();
            }

            foreach (UnitSlotView slot in _deploySlotByIndex.Values)
            {
                slot?.CancelDragVisual();
            }
        }

        private void ClearAllDeployDropHighlights()
        {
            foreach (UnitSlotView slot in _deploySlotByIndex.Values)
            {
                slot?.SetDropTargetHighlight(false);
            }
        }

        private bool TryFindDeploySlotAtScreenPoint(Vector2 screenPoint, Camera eventCamera, out UnitSlotView matchedSlot)
        {
            foreach (UnitSlotView slot in _deploySlotByIndex.Values)
            {
                if (slot == null || !slot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                RectTransform rect = slot.transform as RectTransform;
                if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, eventCamera))
                {
                    matchedSlot = slot;
                    return true;
                }
            }

            matchedSlot = null;
            return false;
        }

        private bool IsScreenPointOverRosterArea(Vector2 screenPoint, Camera eventCamera)
        {
            if (rosterDropZoneRect != null
                && rosterDropZoneRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(rosterDropZoneRect, screenPoint, eventCamera))
            {
                return true;
            }

            if (rosterButtons == null || rosterButtons.Length == 0)
            {
                return false;
            }

            Transform sharedParent = null;
            for (int i = 0; i < rosterButtons.Length; i++)
            {
                Button btn = rosterButtons[i];
                if (btn == null || !btn.gameObject.activeInHierarchy)
                {
                    continue;
                }

                RectTransform btnRect = btn.transform as RectTransform;
                if (btnRect != null && RectTransformUtility.RectangleContainsScreenPoint(btnRect, screenPoint, eventCamera))
                {
                    return true;
                }

                if (sharedParent == null)
                {
                    sharedParent = btn.transform.parent;
                }
            }

            if (sharedParent != null
                && sharedParent != deployGridRoot
                && (panelDeploy == null || sharedParent != panelDeploy.transform))
            {
                RectTransform parentRect = sharedParent as RectTransform;
                if (parentRect != null && RectTransformUtility.RectangleContainsScreenPoint(parentRect, screenPoint, eventCamera))
                {
                    return true;
                }
            }

            return false;
        }

        private Camera ResolveCanvasEventCamera(PointerEventData eventData)
        {
            if (eventData != null && eventData.pressEventCamera != null)
            {
                return eventData.pressEventCamera;
            }

            if (_rootCanvas == null)
            {
                _rootCanvas = GetComponentInParent<Canvas>();
            }

            if (_rootCanvas == null || _rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                return null;
            }

            return _rootCanvas.worldCamera;
        }

        private void ShowDeployDragGhost(string displayName, Sprite portrait, Vector2 screenPosition)
        {
            RectTransform ghostRoot = ResolveOrCreateDragGhost(out Image ghostPortrait, out TMP_Text ghostLabel);
            if (ghostRoot == null)
            {
                return;
            }

            bool hasPortrait = ghostPortrait != null && portrait != null;
            if (ghostPortrait != null)
            {
                ghostPortrait.sprite = portrait;
                ghostPortrait.gameObject.SetActive(hasPortrait);
            }

            if (ghostLabel != null)
            {
                ghostLabel.text = displayName ?? string.Empty;
                ghostLabel.gameObject.SetActive(!hasPortrait || ghostPortrait == null);
            }

            ghostRoot.gameObject.SetActive(true);
            ghostRoot.SetAsLastSibling();
            UpdateDeployDragGhostPosition(screenPosition);
        }

        private void HideDeployDragGhost()
        {
            if (deployDragGhostRoot != null)
            {
                deployDragGhostRoot.gameObject.SetActive(false);
            }

            if (_runtimeDragGhostRoot != null)
            {
                _runtimeDragGhostRoot.gameObject.SetActive(false);
            }
        }

        private void UpdateDeployDragGhostPosition(Vector2 screenPosition)
        {
            RectTransform ghostRoot = deployDragGhostRoot != null ? deployDragGhostRoot : _runtimeDragGhostRoot;
            if (ghostRoot == null || !ghostRoot.gameObject.activeSelf)
            {
                return;
            }

            if (_rootCanvas == null)
            {
                _rootCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform parentRect = ghostRoot.parent as RectTransform;
            if (parentRect == null)
            {
                ghostRoot.position = screenPosition;
                return;
            }

            Camera cam = _rootCanvas != null && _rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _rootCanvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPosition, cam, out Vector2 localPoint))
            {
                ghostRoot.anchoredPosition = localPoint;
            }
        }

        private RectTransform ResolveOrCreateDragGhost(out Image ghostPortrait, out TMP_Text ghostLabel)
        {
            if (deployDragGhostRoot != null)
            {
                CanvasGroup cg = deployDragGhostRoot.GetComponent<CanvasGroup>();
                if (cg == null)
                {
                    cg = deployDragGhostRoot.gameObject.AddComponent<CanvasGroup>();
                }

                cg.blocksRaycasts = false;
                cg.interactable = false;

                ghostPortrait = deployDragGhostPortrait;
                ghostLabel = deployDragGhostLabel;
                return deployDragGhostRoot;
            }

            if (_runtimeDragGhostRoot == null)
            {
                if (_rootCanvas == null)
                {
                    _rootCanvas = GetComponentInParent<Canvas>();
                }

                Transform parent = _rootCanvas != null
                    ? _rootCanvas.transform
                    : (panelDeploy != null ? panelDeploy.transform : transform);

                var ghostGo = new GameObject(
                    "DeployDragGhost_Runtime",
                    typeof(RectTransform),
                    typeof(CanvasGroup),
                    typeof(Image));
                ghostGo.transform.SetParent(parent, false);

                _runtimeDragGhostRoot = ghostGo.GetComponent<RectTransform>();
                _runtimeDragGhostRoot.sizeDelta = new Vector2(116f, 116f);

                CanvasGroup cg = ghostGo.GetComponent<CanvasGroup>();
                cg.alpha = 0.86f;
                cg.blocksRaycasts = false;
                cg.interactable = false;

                Image bg = ghostGo.GetComponent<Image>();
                bg.color = new Color(0.118f, 0.227f, 0.373f, 0.92f);
                bg.raycastTarget = false;

                var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                portraitGo.transform.SetParent(ghostGo.transform, false);
                RectTransform portraitRect = portraitGo.GetComponent<RectTransform>();
                portraitRect.anchorMin = Vector2.zero;
                portraitRect.anchorMax = Vector2.one;
                portraitRect.offsetMin = new Vector2(6f, 6f);
                portraitRect.offsetMax = new Vector2(-6f, -6f);
                _runtimeDragGhostPortrait = portraitGo.GetComponent<Image>();
                _runtimeDragGhostPortrait.preserveAspect = true;
                _runtimeDragGhostPortrait.raycastTarget = false;

                var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                labelGo.transform.SetParent(ghostGo.transform, false);
                RectTransform labelRect = labelGo.GetComponent<RectTransform>();
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = new Vector2(8f, 8f);
                labelRect.offsetMax = new Vector2(-8f, -8f);
                TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
                TMP_Text fontSource = deploySummaryText != null
                    ? deploySummaryText
                    : (rosterButtonLabels != null && rosterButtonLabels.Length > 0 ? rosterButtonLabels[0] : null);
                if (fontSource != null)
                {
                    if (fontSource.font != null)
                    {
                        tmp.font = fontSource.font;
                    }

                    if (fontSource.fontSharedMaterial != null)
                    {
                        tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                    }
                }

                tmp.fontSize = 18f;
                tmp.color = Color.white;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.raycastTarget = false;
                _runtimeDragGhostLabel = tmp;

                ghostGo.SetActive(false);
            }

            ghostPortrait = _runtimeDragGhostPortrait;
            ghostLabel = _runtimeDragGhostLabel;
            return _runtimeDragGhostRoot;
        }

        private void HandleBuffChoiceClicked(int index)
        {
            if (index >= 0 && index < _buffChoiceIds.Count && !string.IsNullOrEmpty(_buffChoiceIds[index]))
            {
                BuffChoiceSelected?.Invoke(_buffChoiceIds[index]);
            }
        }

        private void EnsureSideBuffScrollWrappers()
        {
            EnsureScrollableBuffPool(
                playerBuffListText,
                "PlayerBuffScrollView_Runtime",
                ref _playerBuffScrollRect,
                ref _playerBuffScrollRoot);

            if (playerRelicListText != null && playerRelicListText != playerBuffListText)
            {
                EnsureScrollableBuffPool(
                    playerRelicListText,
                    "PlayerRelicScrollView_Runtime",
                    ref _playerRelicScrollRect,
                    ref _playerRelicScrollRoot);
            }

            EnsureScrollableBuffPool(
                enemyBuffListText,
                "EnemyBuffScrollView_Runtime",
                ref _enemyBuffScrollRect,
                ref _enemyBuffScrollRoot);
        }

        private static void EnsureScrollableBuffPool(
            TMP_Text targetText,
            string scrollViewName,
            ref ScrollRect cachedScrollRect,
            ref GameObject cachedScrollRoot)
        {
            if (targetText == null || cachedScrollRect != null)
            {
                return;
            }

            RectTransform targetRect = targetText.rectTransform;
            if (targetRect == null)
            {
                return;
            }

            ScrollRect existingScroll = targetText.GetComponentInParent<ScrollRect>();
            if (existingScroll != null && existingScroll.content == targetRect)
            {
                ConfigureScrollRectDefaults(existingScroll);
                if (existingScroll.viewport != null && existingScroll.viewport.GetComponent<RectMask2D>() == null)
                {
                    existingScroll.viewport.gameObject.AddComponent<RectMask2D>();
                }

                ConfigureScrollableTextContent(targetText);
                cachedScrollRect = existingScroll;
                cachedScrollRoot = existingScroll.gameObject;
                return;
            }

            Transform originalParent = targetRect.parent;
            if (originalParent == null)
            {
                return;
            }

            int originalSiblingIndex = targetRect.GetSiblingIndex();

            var scrollGo = new GameObject(
                scrollViewName,
                typeof(RectTransform),
                typeof(Image),
                typeof(ScrollRect));
            scrollGo.transform.SetParent(originalParent, false);
            scrollGo.transform.SetSiblingIndex(originalSiblingIndex);

            RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
            scrollRectTransform.anchorMin = targetRect.anchorMin;
            scrollRectTransform.anchorMax = targetRect.anchorMax;
            scrollRectTransform.pivot = targetRect.pivot;
            scrollRectTransform.anchoredPosition = targetRect.anchoredPosition;
            scrollRectTransform.sizeDelta = targetRect.sizeDelta;
            scrollRectTransform.offsetMin = targetRect.offsetMin;
            scrollRectTransform.offsetMax = targetRect.offsetMax;
            scrollRectTransform.localScale = Vector3.one;
            scrollRectTransform.localRotation = Quaternion.identity;

            LayoutElement existingLayout = targetText.GetComponent<LayoutElement>();
            if (existingLayout != null)
            {
                LayoutElement copiedLayout = scrollGo.AddComponent<LayoutElement>();
                copiedLayout.minWidth = existingLayout.minWidth;
                copiedLayout.minHeight = existingLayout.minHeight;
                copiedLayout.preferredWidth = existingLayout.preferredWidth;
                copiedLayout.preferredHeight = existingLayout.preferredHeight;
                copiedLayout.flexibleWidth = existingLayout.flexibleWidth;
                copiedLayout.flexibleHeight = existingLayout.flexibleHeight;
                copiedLayout.ignoreLayout = existingLayout.ignoreLayout;
                existingLayout.enabled = false;
            }

            // 透明底图用于接收整块区域的滚轮与拖拽射线，避免空白处无法滚动
            Image hitArea = scrollGo.GetComponent<Image>();
            hitArea.color = new Color(0f, 0f, 0f, 0f);
            hitArea.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform viewportRect = viewportGo.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.pivot = new Vector2(0.5f, 1f);
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewportRect.localScale = Vector3.one;

            targetText.transform.SetParent(viewportRect, false);
            ConfigureScrollableTextContent(targetText);

            ScrollRect scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = targetRect;
            ConfigureScrollRectDefaults(scrollRect);

            cachedScrollRect = scrollRect;
            cachedScrollRoot = scrollGo;
        }

        private static void ConfigureScrollRectDefaults(ScrollRect scrollRect)
        {
            if (scrollRect == null)
            {
                return;
            }

            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.135f;
            scrollRect.scrollSensitivity = Mathf.Max(scrollRect.scrollSensitivity, 32f);
        }

        private static void ConfigureScrollableTextContent(TMP_Text targetText)
        {
            if (targetText == null)
            {
                return;
            }

            RectTransform rect = targetText.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.offsetMin = new Vector2(0f, rect.offsetMin.y);
            rect.offsetMax = new Vector2(0f, 0f);
            rect.localScale = Vector3.one;

            targetText.textWrappingMode = TextWrappingModes.Normal;
            targetText.overflowMode = TextOverflowModes.Overflow;
            targetText.richText = true;
            targetText.raycastTarget = true;

            ContentSizeFitter fitter = targetText.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = targetText.gameObject.AddComponent<ContentSizeFitter>();
            }

            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private static void RefreshScrollableTextLayout(ScrollRect scrollRect, TMP_Text targetText)
        {
            if (targetText == null)
            {
                return;
            }

            if (targetText.gameObject.activeInHierarchy)
            {
                targetText.ForceMeshUpdate();
                LayoutRebuilder.ForceRebuildLayoutImmediate(targetText.rectTransform);
            }

            if (scrollRect != null)
            {
                scrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void EnsureSharedFloatingTextPool()
        {
            RectTransform container = ResolveOrCreateFloatingTextLayerRoot();
            if (container == null)
            {
                return;
            }

            TMP_Text fontTemplate = ResolveFloatingTextFontTemplate();
            if (_sharedFloatingTextPool == null)
            {
                _sharedFloatingTextPool = new FloatingCombatTextPool(
                    container,
                    fontTemplate,
                    Mathf.Max(4, floatingTextPoolCapacity));
            }
            else
            {
                _sharedFloatingTextPool.SetContainer(container, fontTemplate);
            }
        }

        private void AttachFeedbackStateToMainSlots()
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                if (slot == null)
                {
                    continue;
                }

                slot.AttachSharedFloatingTextPool(_sharedFloatingTextPool);
                slot.SetFeedbackEnabled(combatFeedbackEnabled);
                slot.SetFeedbackSpeedMultiplier(_feedbackSpeedMultiplier);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                if (slot == null)
                {
                    continue;
                }

                slot.AttachSharedFloatingTextPool(_sharedFloatingTextPool);
                slot.SetFeedbackEnabled(combatFeedbackEnabled);
                slot.SetFeedbackSpeedMultiplier(_feedbackSpeedMultiplier);
            }
        }

        private RectTransform ResolveOrCreateFloatingTextLayerRoot()
        {
            if (floatingTextLayerRoot != null)
            {
                return floatingTextLayerRoot;
            }

            if (_runtimeFloatingTextLayerRoot != null)
            {
                return _runtimeFloatingTextLayerRoot;
            }

            Transform parent = null;
            int siblingIndex = -1;

            if (playerGridRoot != null && enemyGridRoot != null && playerGridRoot.parent == enemyGridRoot.parent && playerGridRoot.parent != null)
            {
                parent = playerGridRoot.parent;
                siblingIndex = Mathf.Max(playerGridRoot.GetSiblingIndex(), enemyGridRoot.GetSiblingIndex()) + 1;
            }
            else if (playerGridRoot != null && playerGridRoot.parent != null)
            {
                parent = playerGridRoot.parent;
                siblingIndex = playerGridRoot.GetSiblingIndex() + 1;
            }
            else if (enemyGridRoot != null && enemyGridRoot.parent != null)
            {
                parent = enemyGridRoot.parent;
                siblingIndex = enemyGridRoot.GetSiblingIndex() + 1;
            }
            else if (transform is RectTransform)
            {
                parent = transform;
            }

            if (parent == null)
            {
                return null;
            }

            var layerGo = new GameObject("FloatingCombatTextLayer_Runtime", typeof(RectTransform));
            layerGo.transform.SetParent(parent, false);
            if (siblingIndex >= 0 && siblingIndex < parent.childCount)
            {
                layerGo.transform.SetSiblingIndex(siblingIndex);
            }

            RectTransform rect = layerGo.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.pivot = new Vector2(0.5f, 0.5f);

            _runtimeFloatingTextLayerRoot = rect;
            return _runtimeFloatingTextLayerRoot;
        }

        private TMP_Text ResolveFloatingTextFontTemplate()
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                if (slot != null && slot.FloatingFeedbackTemplate != null)
                {
                    return slot.FloatingFeedbackTemplate;
                }
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                if (slot != null && slot.FloatingFeedbackTemplate != null)
                {
                    return slot.FloatingFeedbackTemplate;
                }
            }

            if (battleToastText != null)
            {
                return battleToastText;
            }

            if (headerStatusText != null)
            {
                return headerStatusText;
            }

            return playerSpeedText;
        }

        private static string FormatBossPhase(BossPhase phase)
        {
            switch (phase)
            {
                case BossPhase.Phase1:
                    return "P1";
                case BossPhase.Phase2:
                    return "P2";
                case BossPhase.Phase3:
                    return "P3";
                default:
                    return phase.ToString();
            }
        }
    }
}
