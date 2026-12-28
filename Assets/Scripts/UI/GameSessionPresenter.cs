using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Grid;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using StarGrid.UI.Rooms;
using TMPro;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 整局 3 关试玩流程编排器（纯表现层薄壳控制器）：
    /// 协调 StageManager、IGridFormation、SpriteDraftService、BuffSystem、BattleBuffRuntime、
    /// BattlePipeline 与 MainBattleView，驱动 T08 可读性事件流回放、攻击队列、悬停浮窗、跳过回放、
    /// 布阵保存/取消与结算双按钮流转。
    /// </summary>
    public sealed class GameSessionPresenter : MonoBehaviour
    {
        public const string GameRulesModalTitle = "游戏规则";
        public const string EmptyFormationPromptText = "请先点击布阵上阵角色";
        public const int StarterTeamSize = 4;

        private const string BossUnitId = "BOSS_九重齿轮主脑";
        private const string DefaultStage3BossRoomId = "ROOM_BOSS_S3_九重齿轮主脑";
        private const string DefaultStage3BossRoomResourcePath = "Data/Rooms/Boss/ROOM_BOSS_S3_九重齿轮主脑";
        private static readonly IReadOnlyDictionary<int, string> EmptyDeployedSnapshot = new Dictionary<int, string>(0);

        [Header("View Reference")]
        [SerializeField] private MainBattleView mainBattleView;

        [Header("T11 StartPage & Settings References")]
        [SerializeField] private StartPageView startPageView;
        [SerializeField] private SettingsPanelView settingsPanelView;
        [SerializeField] private CharacterInfoPageView characterInfoPageView;
        [SerializeField] private EnemyDetailPageView enemyDetailPageView;
        [SerializeField] private GameObject mainPageRoot;

        [Header("T17 Node Map Reference")]
        [SerializeField] private NodeMapPageView nodeMapPageView;

        [Header("T32.1 Large Node Map Configuration")]
        [SerializeField] private bool useLargeNodeMapByDefault = true;
        [SerializeField] private string defaultMapConfigId = MapConfigCatalog.DefaultAct1MapId;

        [Header("T20 Independent Page References (Optional)")]
        [SerializeField] private NextNodeChoicePageView nextNodeChoicePageView;
        [SerializeField] private RewardPageView rewardPageView;
        [SerializeField] private EventPageView eventPageView;
        [SerializeField] private ShopPageView shopPageView;
        [SerializeField] private RestPageView restPageView;

        [Header("T26.0 Audio / BGM & SFX References (Optional)")]
        [SerializeField] private BgmController bgmController;
        [SerializeField] private AudioClip mainMenuBgmClip;
        [SerializeField] private SfxController sfxController;

        [Header("T25 Attack Trajectory VFX (Optional)")]
        [SerializeField] private AttackTrajectoryVfx attackTrajectoryVfx;

        [Header("T34 Element Reaction VFX (Optional)")]
        [SerializeField] private ElementReactionVfx elementReactionVfx;

        [Header("T35 Status Effect VFX (Optional)")]
        [SerializeField] private StatusEffectVfx statusEffectVfx;

        [Header("Session & Playback Settings")]
        [SerializeField] private int maxRoundsPerBattle = 50;
        [SerializeField, Min(0.05f)] private float actionHighlightDuration = 0.34f;
        [SerializeField, Min(0.05f)] private float actionIntervalDuration = 0.46f;
        [SerializeField, Min(0.1f)] private float phaseToastDuration = 1.05f;

        private IGameConfig _config;
        private IRandomSource _random;
        private StageManager _stageManager;
        private GridFormation _playerFormationStorage;
        private IGridFormation _playerFormation;
        private CharacterTemplateCatalog _characterCatalog;
        private RelicCatalog _relicCatalog;
        private RelicInventory _relicInventory;
        private RewardPoolResolver _rewardPoolResolver;
        private NodeRewardBundle _pendingRewardBundle;
        private SpriteDraftService _draftService;
        private BuffSystem _buffSystem;
        private BattleBuffRuntime _battleBuffRuntime;
        private EffectResolver _effectResolver;
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private BossPhaseController _bossPhaseController;

        private readonly List<ICharacterBase> _playerUnits = new List<ICharacterBase>();
        private readonly List<ICharacterBase> _enemyUnits = new List<ICharacterBase>();
        private readonly Dictionary<int, string> _deployBackupSnapshot = new Dictionary<int, string>();

        private ICharacterBase _currentBoss;
        private string _selectedRosterUnitId;
        private bool _isBattlePlaying;
        private bool _skipRequested;
        private bool _pendingNextStageAfterResultModal;
        private int _displayedOverloadStacks;
        private int _displayedBossDeathReviveStacks;
        private int _displayedAliveEnemyCount;
        private BossPhase? _displayedBossPhase;
        private Coroutine _playbackRoutine;
        private GameSettingsStorage _settingsStorage;
        private GameSettings _currentSettings = GameSettings.Default;
        private RunMapController _runMapController;
        private RunStepController _runStepController;
        private MapNodeData _activeMapNode;
        private MapBattleLaunchContext _activeMapBattleContext;
        private bool _isNodeMapMode;
        private bool _isStepChoiceMode;
        private SessionPageType _activePage = SessionPageType.Start;
        private int _lastSessionSeed;
        private int _lastAppliedBattleSeed;
        private bool _nodeMapEventsBound;
        private bool _nextNodeChoiceEventsBound;
        private bool _rewardPageEventsBound;
        private bool _eventPageEventsBound;
        private bool _shopPageEventsBound;
        private bool _restPageEventsBound;
        private bool _enemyDetailEventsBound;
        private int _shopPlaceholderCurrency = 120;
        private bool _combatFeedbackEnabled = true;
        private RoomUiRouter _roomUiRouter;
        private RoomSession _activeRoomSession;
        private CombatRoomUiAdapter _activeCombatRoomAdapter;
        private EventRoomUiAdapter _activeEventRoomAdapter;
        private RewardRoomUiAdapter _activeRewardRoomAdapter;
        private string _activeRoomBgmKey;
        private string _pendingRedirectRoomId;
        private BossPhaseProfileCatalog _bossPhaseCatalog;
        private RoomDefinition _cachedDefaultStage3BossRoom;
        private IReadOnlyList<CombatRoomRuleDefinition> _lastEffectiveCombatRoomRules = Array.Empty<CombatRoomRuleDefinition>();
        private readonly List<string> _lastRoomRuleDiagnostics = new List<string>();
        private readonly List<string> _lastRegisteredRoomRuleHookIds = new List<string>();
        private string _lastAppliedBossPhaseProfileId;
        private BossPhaseConfigDto _lastAppliedBossPhaseConfig;

        /// <summary>T29.3 当前房间 UI 路由器（默认挂载 RoomDatabase.Default 与 RoomRegistry.CreateDefault()）。</summary>
        public RoomUiRouter RoomUiRouter => GetOrCreateRoomUiRouter();

        /// <summary>T29.3 当前激活的房间会话（无匹配房间回退旧流程时为 null）。</summary>
        public RoomSession ActiveRoomSession => _activeRoomSession;

        /// <summary>T29.3 当前战斗房间透传适配器（非战斗或未匹配房间时为 null）。</summary>
        public CombatRoomUiAdapter ActiveCombatRoomAdapter => _activeCombatRoomAdapter;

        /// <summary>T29.3 当前事件房间适配器（非事件或未匹配房间时为 null）。</summary>
        public EventRoomUiAdapter ActiveEventRoomAdapter => _activeEventRoomAdapter;

        /// <summary>T29.3 当前奖励房间适配器（非奖励或未匹配房间时为 null）。</summary>
        public RewardRoomUiAdapter ActiveRewardRoomAdapter => _activeRewardRoomAdapter;

        /// <summary>T29.3 当前房间透传的 BGM 键名。</summary>
        public string ActiveRoomBgmKey => _activeRoomBgmKey;

        /// <summary>T29.3 事件结算产出的重定向目标房间 ID（无重定向时为 null）。</summary>
        public string PendingRedirectRoomId => _pendingRedirectRoomId;

        /// <summary>T29.3 当前战斗房间的环境规则透传列表（T31.2 由 SimulateCurrentStageBattle 挂载至 RoomRuleDispatcher 执行）。</summary>
        public IReadOnlyList<CombatRoomRuleDefinition> ActiveCombatRoomRules =>
            _activeCombatRoomAdapter != null ? _activeCombatRoomAdapter.Rules : Array.Empty<CombatRoomRuleDefinition>();

        /// <summary>T29.3 当前战斗房间的 Boss 阶段配置 ID 透传。</summary>
        public string ActiveBossPhaseProfileId => _activeCombatRoomAdapter?.BossPhaseProfileId;

        /// <summary>T31.2 最近一次战斗模拟产生的房间规则与 Boss 配置档诊断告警。</summary>
        public IReadOnlyList<string> LastRoomRuleDiagnostics => _lastRoomRuleDiagnostics;

        /// <summary>T31.2 最近一次战斗模拟成功挂载的房间规则钩子 ID 列表。</summary>
        public IReadOnlyList<string> LastRegisteredRoomRuleHookIds => _lastRegisteredRoomRuleHookIds;

        /// <summary>T31.2 最近一次构建 Boss 时尝试解析的 BossPhaseProfileId。</summary>
        public string LastAppliedBossPhaseProfileId => _lastAppliedBossPhaseProfileId;

        /// <summary>T31.2 最近一次构建 Boss 时实际注入 BossPhaseController 的配置 DTO（未匹配或回退默认时为 null）。</summary>
        public BossPhaseConfigDto LastAppliedBossPhaseConfig => _lastAppliedBossPhaseConfig;

        /// <summary>可选注入自定义 RoomUiRouter（供单测替换替身数据库或处理器）。</summary>
        public void SetRoomUiRouter(RoomUiRouter router)
        {
            _roomUiRouter = router;
            ClearActiveRoomState();
        }

        /// <summary>T31.2 可选注入自定义 BossPhaseProfileCatalog（供单测替换配置档目录）。</summary>
        public void SetBossPhaseCatalog(BossPhaseProfileCatalog catalog)
        {
            _bossPhaseCatalog = catalog;
        }

        /// <summary>当前生效的玩家设置（只读契约）。</summary>
        public IGameSettings CurrentSettings => _currentSettings;

        /// <summary>T19 战斗打击感反馈总开关状态（只读）。</summary>
        public bool IsCombatFeedbackEnabled => _combatFeedbackEnabled;

        /// <summary>当前战斗演出倍速（1 / 2 / 4），仅影响表现层等待时长。</summary>
        public int BattleSpeedMultiplier => _currentSettings != null
            ? _currentSettings.BattleSpeedMultiplier
            : GameSettingsValidator.DefaultBattleSpeedMultiplier;

        /// <summary>当前生效的关键词效果解析器（与关间 Buff 池联动）。</summary>
        public IEffectResolver ActiveEffectResolver => _effectResolver;

        /// <summary>当前局绑定的 Roguelike 节点地图控制器（仅节点地图模式下非空）。</summary>
        public IRunMapController RunMapController => _runMapController;

        /// <summary>当前进入中的地图节点（未进入任何节点时为 null）。</summary>
        public MapNodeData ActiveMapNode => _activeMapNode;

        /// <summary>当前战斗类节点的桥接启动上下文（含 battleSeed 与遭遇档位）。</summary>
        public MapBattleLaunchContext ActiveMapBattleContext => _activeMapBattleContext;

        /// <summary>当前是否运行在 T17 Roguelike 节点地图流程模式下。</summary>
        public bool IsNodeMapMode => _isNodeMapMode;

        /// <summary>当前是否运行在 T20 每层 2–3 选 1 选关卡片模式下。</summary>
        public bool IsStepChoiceMode => _isStepChoiceMode;

        /// <summary>当前激活的顶层互斥界面路由状态。</summary>
        public SessionPageType ActivePage => _activePage;

        /// <summary>当前局绑定的 T20 每层选关推进控制器（仅每层选关模式下非空）。</summary>
        public IRunStepController RunStepController => _runStepController;

        /// <summary>T20 下一关选关页视图引用（只读）。</summary>
        public NextNodeChoicePageView NextNodeChoicePage => nextNodeChoicePageView;

        /// <summary>T20 独立奖励页视图引用（只读）。</summary>
        public RewardPageView RewardPage => rewardPageView;

        /// <summary>T20 独立事件页视图引用（只读）。</summary>
        public EventPageView EventPage => eventPageView;

        /// <summary>T20 独立商店页视图引用（只读）。</summary>
        public ShopPageView ShopPage => shopPageView;

        /// <summary>T20 独立休整页视图引用（只读）。</summary>
        public RestPageView RestPage => restPageView;

        /// <summary>T27.1 敌方详情独立覆盖页视图引用（只读）。</summary>
        public EnemyDetailPageView EnemyDetailPage => enemyDetailPageView;

        /// <summary>T26.0 主页面 BGM 控制器引用（只读，供设置弹窗复用音量/静音接口）。</summary>
        public BgmController BgmController => bgmController;

        /// <summary>T26.4 表现层 SFX 控制器引用（只读，供设置弹窗与外部复用音量/静音接口）。</summary>
        public SfxController SfxController => sfxController;

        /// <summary>当前局已持有的遗物只读列表（防重复获取）。</summary>
        public IReadOnlyList<RelicDefinition> OwnedRelics => _relicInventory != null
            ? _relicInventory.OwnedRelics
            : Array.Empty<RelicDefinition>();

        /// <summary>当前局玩家已持有的备战池角色列表（只读）。</summary>
        public IReadOnlyList<UnitTemplate> PlayerRoster => _draftService != null
            ? _draftService.Roster
            : Array.Empty<UnitTemplate>();

        /// <summary>当前我方已布阵槽位快照（只读）。</summary>
        public IReadOnlyDictionary<int, string> PlayerDeployedSnapshot => _playerFormation != null
            ? _playerFormation.GetDeployedSnapshot()
            : EmptyDeployedSnapshot;

        /// <summary>最近一次结算解析得到的节点分档奖励方案（只读）。</summary>
        public NodeRewardBundle PendingRewardBundle => _pendingRewardBundle;

        /// <summary>当前局使用的初始会话随机种子。</summary>
        public int LastSessionSeed => _lastSessionSeed;

        /// <summary>最近一次由节点地图下发并生效的战斗随机种子。</summary>
        public int LastAppliedBattleSeed => _lastAppliedBattleSeed;

        /// <summary>选中 Battle / Elite / Boss 节点并即将进入战斗时触发（携带 battleSeed）。</summary>
        public event Action<MapBattleLaunchContext> MapBattleLaunching;

        /// <summary>选中 Event / Rest / Shop 节点时触发占位回调（为 T18 留口）。</summary>
        public event Action<MapNodeData> MapPlaceholderNodeEntered;

        /// <summary>选中 Reward 节点并打开直领奖励弹窗时触发（携带节点与已解析的奖励包）。</summary>
        public event Action<MapNodeData, NodeRewardBundle> MapRewardNodeEntered;

        /// <summary>顶层互斥界面发生切换时触发：(previousPage, currentPage)。</summary>
        public event Action<SessionPageType, SessionPageType> ActivePageChanged;

        /// <summary>在 T20 每层选关模式下选中并进入某个节点时触发。</summary>
        public event Action<MapNodeData> StepChoiceNodeEntered;

        private sealed class BossStageDamageCalculator : IDamageCalculator
        {
            private readonly DefaultDamageCalculator _inner = new DefaultDamageCalculator();
            private readonly ICharacterBase _boss;
            private readonly BossPhaseController _phaseController;
            private readonly Func<int> _getCurrentRound;

            public BossStageDamageCalculator(
                ICharacterBase boss,
                BossPhaseController phaseController,
                Func<int> getCurrentRound)
            {
                _boss = boss;
                _phaseController = phaseController;
                _getCurrentRound = getCurrentRound;
            }

            public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
            {
                if (_boss != null
                    && _phaseController != null
                    && ReferenceEquals(defender, _boss)
                    && _phaseController.IsPhaseShiftDodgeActive(_getCurrentRound()))
                {
                    return 0;
                }

                return _inner.CalculateDamage(attacker, defender);
            }
        }

        private void Awake()
        {
            if (mainBattleView == null)
            {
                mainBattleView = GetComponent<MainBattleView>();
            }

            _settingsStorage = new GameSettingsStorage();
            _currentSettings = _settingsStorage.Load();
            GameSettingsStorage.ApplyToUnity(_currentSettings, bgmController, sfxController);
        }

        private void OnEnable()
        {
            if (mainBattleView != null)
            {
                mainBattleView.DeployRequested += HandleDeployRequested;
                mainBattleView.StartBattleRequested += HandleStartBattleRequested;
                mainBattleView.StageRulesRequested += HandleStageRulesRequested;
                mainBattleView.CharacterInfoRequested += HandleCharacterInfoRequested;
                mainBattleView.EnemyDetailRequested += HandleEnemyDetailRequested;
                mainBattleView.ReturnToStartRequested += HandleReturnToStartRequested;
                mainBattleView.SettingsRequested += HandleSettingsRequested;
                mainBattleView.StageRulesCloseRequested += HandleStageRulesCloseRequested;
                mainBattleView.DeployConfirmRequested += HandleDeployConfirmRequested;
                mainBattleView.DeployExitRequested += HandleDeployExitRequested;
                mainBattleView.DeploySlotClicked += HandleDeploySlotClicked;
                mainBattleView.RosterUnitClicked += HandleRosterUnitClicked;
                mainBattleView.RosterUnitDroppedOnDeploySlot += HandleRosterUnitDroppedOnDeploySlot;
                mainBattleView.DeploySlotDroppedOnDeploySlot += HandleDeploySlotDroppedOnDeploySlot;
                mainBattleView.DeploySlotDraggedOutToRoster += HandleDeploySlotDraggedOutToRoster;
                mainBattleView.BuffChoiceSelected += HandleBuffChoiceSelected;
                mainBattleView.BuffDraftCloseRequested += HandleBuffDraftCloseRequested;
                mainBattleView.SkipBuffRequested += HandleSkipBuffRequested;
                mainBattleView.ResultPrimaryActionRequested += HandleResultPrimaryActionRequested;
                mainBattleView.ResultReturnMainRequested += HandleResultReturnMainRequested;
                mainBattleView.SkipBattleRequested += HandleSkipBattleRequested;
                mainBattleView.SlotHovered += HandleSlotHovered;
                mainBattleView.SlotHoverExited += HandleSlotHoverExited;
            }

            if (startPageView != null)
            {
                startPageView.StartGameRequested += HandleStartGameRequested;
                startPageView.GameRulesRequested += HandleGameRulesRequested;
                startPageView.SettingsRequested += HandleSettingsRequested;
                startPageView.QuitGameRequested += HandleQuitGameRequested;
            }

            if (settingsPanelView != null)
            {
                settingsPanelView.SaveRequested += HandleSettingsSaveRequested;
                settingsPanelView.CloseRequested += HandleSettingsCloseRequested;
                settingsPanelView.DraftChanged += HandleSettingsDraftChanged;
            }

            if (characterInfoPageView != null)
            {
                characterInfoPageView.CloseRequested += HandleCharacterInfoCloseRequested;
            }

            BindNodeMapViewEvents();
            BindIndependentPageEvents();
            BindEnemyDetailPageEvents();
            AttachUiButtonSfxToAllViews();
        }

        private void Start()
        {
            if (mainBattleView == null)
            {
                Debug.LogError("[GameSessionPresenter] MainBattleView reference is missing.");
                return;
            }

            mainBattleView.InitializeIfNeeded();
            mainBattleView.SetFeedbackEnabled(_combatFeedbackEnabled);
            mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
            startPageView?.InitializeIfNeeded();
            settingsPanelView?.InitializeIfNeeded();
            settingsPanelView?.SetVisible(false);
            characterInfoPageView?.InitializeIfNeeded();
            characterInfoPageView?.SetVisible(false);
            if (enemyDetailPageView != null)
            {
                enemyDetailPageView.SetFontSource(mainBattleView.FontSourceText);
                enemyDetailPageView.InitializeIfNeeded();
                enemyDetailPageView.Close();
            }

            nodeMapPageView?.SetFontSource(mainBattleView.FontSourceText);
            nodeMapPageView?.InitializeIfNeeded();
            nodeMapPageView?.SetVisible(false);
            EnsureIndependentPagesIfNeeded();
            HideAllIndependentPages();
            EnsureSfxController();
            AttachUiButtonSfxToAllViews();

            if (startPageView != null)
            {
                EnterStartPage();
            }
            else
            {
                StartStepChoiceRun();
            }
        }

        private void OnDisable()
        {
            if (mainBattleView != null)
            {
                mainBattleView.DeployRequested -= HandleDeployRequested;
                mainBattleView.StartBattleRequested -= HandleStartBattleRequested;
                mainBattleView.StageRulesRequested -= HandleStageRulesRequested;
                mainBattleView.CharacterInfoRequested -= HandleCharacterInfoRequested;
                mainBattleView.EnemyDetailRequested -= HandleEnemyDetailRequested;
                mainBattleView.ReturnToStartRequested -= HandleReturnToStartRequested;
                mainBattleView.SettingsRequested -= HandleSettingsRequested;
                mainBattleView.StageRulesCloseRequested -= HandleStageRulesCloseRequested;
                mainBattleView.DeployConfirmRequested -= HandleDeployConfirmRequested;
                mainBattleView.DeployExitRequested -= HandleDeployExitRequested;
                mainBattleView.DeploySlotClicked -= HandleDeploySlotClicked;
                mainBattleView.RosterUnitClicked -= HandleRosterUnitClicked;
                mainBattleView.RosterUnitDroppedOnDeploySlot -= HandleRosterUnitDroppedOnDeploySlot;
                mainBattleView.DeploySlotDroppedOnDeploySlot -= HandleDeploySlotDroppedOnDeploySlot;
                mainBattleView.DeploySlotDraggedOutToRoster -= HandleDeploySlotDraggedOutToRoster;
                mainBattleView.BuffChoiceSelected -= HandleBuffChoiceSelected;
                mainBattleView.BuffDraftCloseRequested -= HandleBuffDraftCloseRequested;
                mainBattleView.SkipBuffRequested -= HandleSkipBuffRequested;
                mainBattleView.ResultPrimaryActionRequested -= HandleResultPrimaryActionRequested;
                mainBattleView.ResultReturnMainRequested -= HandleResultReturnMainRequested;
                mainBattleView.SkipBattleRequested -= HandleSkipBattleRequested;
                mainBattleView.SlotHovered -= HandleSlotHovered;
                mainBattleView.SlotHoverExited -= HandleSlotHoverExited;
            }

            if (startPageView != null)
            {
                startPageView.StartGameRequested -= HandleStartGameRequested;
                startPageView.GameRulesRequested -= HandleGameRulesRequested;
                startPageView.SettingsRequested -= HandleSettingsRequested;
                startPageView.QuitGameRequested -= HandleQuitGameRequested;
            }

            if (settingsPanelView != null)
            {
                settingsPanelView.SaveRequested -= HandleSettingsSaveRequested;
                settingsPanelView.CloseRequested -= HandleSettingsCloseRequested;
                settingsPanelView.DraftChanged -= HandleSettingsDraftChanged;
            }

            if (characterInfoPageView != null)
            {
                characterInfoPageView.CloseRequested -= HandleCharacterInfoCloseRequested;
            }

            UnbindNodeMapViewEvents();
            UnbindIndependentPageEvents();
            UnbindEnemyDetailPageEvents();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
        }

        private void OnDestroy()
        {
            StopPlaybackIfRunning();
            DetachStageManagerEvents();
            CleanupUnitList(_playerUnits);
            CleanupUnitList(_enemyUnits);
        }

        /// <summary>
        /// 进入标题主界面（startpage），停止进行中的战斗回放并隐藏战前/战斗弹窗。
        /// </summary>
        public void EnterStartPage()
        {
            StopPlaybackIfRunning();

            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _selectedRosterUnitId = null;
            _isNodeMapMode = false;
            _isStepChoiceMode = false;
            _runStepController = null;
            _activeMapNode = null;
            _activeMapBattleContext = null;

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearAllActingHighlights();
            settingsPanelView?.Close();
            characterInfoPageView?.Close();
            enemyDetailPageView?.Close();
            nodeMapPageView?.SetVisible(false);

            startPageView?.HideGameRulesModal();
            SwitchActivePage(SessionPageType.Start);
        }

        /// <summary>
        /// 打开设置页（settingpage）并同步当前生效设置。
        /// </summary>
        public void OpenSettings(SettingsTab initialTab = SettingsTab.Audio)
        {
            if (settingsPanelView == null)
            {
                return;
            }

            settingsPanelView.Open(_currentSettings, initialTab);
        }

        /// <summary>
        /// 关闭设置页（settingpage）。
        /// </summary>
        public void CloseSettings()
        {
            settingsPanelView?.Close();
            GameSettingsStorage.ApplyAudioToControllers(_currentSettings, bgmController, sfxController);
        }

        /// <summary>
        /// 开启或关闭 T19 基础战斗表现反馈（掉血残影、战斗飘字、受击闪白、轻度微震）。
        /// </summary>
        public void SetFeedbackEnabled(bool enabled)
        {
            _combatFeedbackEnabled = enabled;
            mainBattleView?.SetFeedbackEnabled(enabled);
        }

        /// <summary>
        /// 校验、应用并持久化玩家设置。
        /// </summary>
        public bool ApplyAndSaveSettings(IGameSettings settings)
        {
            _currentSettings = GameSettingsValidator.Sanitize(settings);
            GameSettingsStorage.ApplyToUnity(_currentSettings, bgmController, sfxController);
            mainBattleView?.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);

            if (_settingsStorage == null)
            {
                _settingsStorage = new GameSettingsStorage();
            }

            return _settingsStorage.Save(_currentSettings);
        }

        /// <summary>
        /// 重置并开启一轮全新的 3 关试玩流程。
        /// </summary>
        public void StartNewRun()
        {
            StartNewRun(Environment.TickCount ^ GetInstanceID());
        }

        /// <summary>
        /// 使用显式确定性会话种子重置并开启一轮全新的 3 关试玩流程（同种子复现完全一致的开局阵容与奖励序列）。
        /// </summary>
        public void StartNewRun(int sessionSeed)
        {
            InitializeSessionCoreServices(sessionSeed);

            _isNodeMapMode = false;
            _isStepChoiceMode = false;
            _runMapController = null;
            _runStepController = null;
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;

            nodeMapPageView?.SetVisible(false);
            SwitchActivePage(SessionPageType.Battle);
            _stageManager.StartRun();
        }

        /// <summary>
        /// 动态绑定或替换 T20 独立页面视图（支持场景预绑定与测试注入）。
        /// </summary>
        public void SetNextNodeChoicePageView(NextNodeChoicePageView view)
        {
            if (ReferenceEquals(nextNodeChoicePageView, view))
            {
                return;
            }

            UnbindNextNodeChoiceEvents();
            nextNodeChoicePageView = view;
            if (isActiveAndEnabled)
            {
                BindNextNodeChoiceEvents();
            }
        }

        public void SetRewardPageView(RewardPageView view)
        {
            if (ReferenceEquals(rewardPageView, view))
            {
                return;
            }

            UnbindRewardPageEvents();
            rewardPageView = view;
            if (isActiveAndEnabled)
            {
                BindRewardPageEvents();
            }
        }

        public void SetEventPageView(EventPageView view)
        {
            if (ReferenceEquals(eventPageView, view))
            {
                return;
            }

            UnbindEventPageEvents();
            eventPageView = view;
            if (isActiveAndEnabled)
            {
                BindEventPageEvents();
            }
        }

        public void SetShopPageView(ShopPageView view)
        {
            if (ReferenceEquals(shopPageView, view))
            {
                return;
            }

            UnbindShopPageEvents();
            shopPageView = view;
            if (isActiveAndEnabled)
            {
                BindShopPageEvents();
            }
        }

        public void SetRestPageView(RestPageView view)
        {
            if (ReferenceEquals(restPageView, view))
            {
                return;
            }

            UnbindRestPageEvents();
            restPageView = view;
            if (isActiveAndEnabled)
            {
                BindRestPageEvents();
            }
        }

        /// <summary>
        /// 开启一轮全新的 T20 每层 2–3 选 1 闯关流程（主流程入口，取代原 DAG 路线图展示）。
        /// 第 1 层固定单起点 Battle，中间层每次产出 2–3 个不重复类型候选并内置 Event/Reward 保底计数器，末层固定唯一 Boss。
        /// </summary>
        public void StartStepChoiceRun(NextNodeChoiceConfig stepConfig = null)
        {
            NextNodeChoiceConfig effectiveConfig = stepConfig
                ?? NextNodeChoiceConfig.Default.WithSeed(Environment.TickCount ^ GetInstanceID());

            InitializeSessionCoreServices(effectiveConfig.Seed);

            _isNodeMapMode = false;
            _runMapController = null;
            _isStepChoiceMode = true;
            _runStepController = new RunStepController(effectiveConfig);
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;
            _shopPlaceholderCurrency = 120;

            nodeMapPageView?.SetVisible(false);
            EnsureIndependentPagesIfNeeded();
            RenderCurrentStepChoicesPage();
            SwitchActivePage(SessionPageType.NextNodeChoice);
        }

        /// <summary>
        /// 在 T20 每层选关模式下选中一个下一关候选节点并路由至对应的独立页面或战斗界面。
        /// </summary>
        public bool TrySelectNextNodeChoice(string nodeId)
        {
            if (!_isStepChoiceMode || _runStepController == null || _isBattlePlaying)
            {
                return false;
            }

            if (!_runStepController.TrySelectChoice(nodeId, out MapNodeData node))
            {
                return false;
            }

            _activeMapNode = node;
            StepChoiceNodeEntered?.Invoke(node);

            if (node.IsCombatNode)
            {
                MapBattleLaunchContext context = MapBattleLaunchContext.FromNode(node, _runStepController.TotalLayers);
                _activeMapBattleContext = context;
                _lastAppliedBattleSeed = context.BattleSeed;
                _random = new SeededRandomSource(context.BattleSeed);
                TryStartActiveRoom(node.NodeType, node.LayerIndex + 1, context.BattleSeed);

                MapBattleLaunching?.Invoke(context);

                SwitchActivePage(SessionPageType.Battle);
                PrepareMapCombatEncounter(context);
                return true;
            }

            _activeMapBattleContext = null;
            _random = new SeededRandomSource(node.BattleSeed);
            EnsureIndependentPagesIfNeeded();

            int layerNumber = node.LayerIndex + 1;
            int totalLayers = _runStepController.TotalLayers;

            switch (node.NodeType)
            {
                case MapNodeType.Reward:
                    TryStartActiveRoom(MapNodeType.Reward, layerNumber, node.BattleSeed);
                    OpenIndependentRewardPage(node.NodeType, layerNumber, totalLayers, "奖励节点", node);
                    return true;

                case MapNodeType.Event:
                    if (TryStartActiveRoom(MapNodeType.Event, layerNumber, node.BattleSeed)
                        && _activeEventRoomAdapter != null)
                    {
                        eventPageView?.RenderEvent(
                            layerNumber,
                            totalLayers,
                            node,
                            _activeEventRoomAdapter.RoomTitle,
                            _activeEventRoomAdapter.CurrentBodyText,
                            _activeEventRoomAdapter.GetCurrentOptionLabels());
                    }
                    else
                    {
                        eventPageView?.RenderEvent(layerNumber, totalLayers, node);
                    }

                    SwitchActivePage(SessionPageType.Event);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Shop:
                    shopPageView?.RenderShop(layerNumber, totalLayers, node, _shopPlaceholderCurrency);
                    SwitchActivePage(SessionPageType.Shop);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Rest:
                    restPageView?.RenderRest(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Rest);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                default:
                    CompleteActiveStepNodeAndShowNextChoices();
                    return true;
            }
        }

        /// <summary>
        /// 完成当前 T20 每层选关节点并切换回独立选关页展示下一层 2–3 选 1 卡片。
        /// </summary>
        public bool CompleteActiveStepNodeAndShowNextChoices()
        {
            if (!_isStepChoiceMode || _runStepController == null || !_runStepController.IsNodeInProgress)
            {
                return false;
            }

            if (!_runStepController.CompleteCurrentNode())
            {
                return false;
            }

            CompleteActiveCombatRoomIfPending(victory: true);
            ClearActiveRoomState();
            _activeMapNode = null;
            _activeMapBattleContext = null;

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearAllActingHighlights();

            EnsureIndependentPagesIfNeeded();
            RenderCurrentStepChoicesPage();
            SwitchActivePage(SessionPageType.NextNodeChoice);
            return true;
        }

        /// <summary>
        /// 顶层互斥页面路由：同一时刻仅激活 1 个主内容页，进入任何非战斗独立页面时强制隐藏 MainBattleView 战斗 HUD。
        /// </summary>
        public void SwitchActivePage(SessionPageType targetPage)
        {
            SessionPageType previous = _activePage;
            _activePage = targetPage;

            bool isBattleSceneVisible = targetPage == SessionPageType.Battle;
            bool showMainPageRoot = targetPage == SessionPageType.Battle || targetPage == SessionPageType.Result;

            if (targetPage != SessionPageType.Battle)
            {
                if (_playbackRoutine != null)
                {
                    StopPlaybackIfRunning();
                    _isBattlePlaying = false;
                    _skipRequested = false;
                }

                attackTrajectoryVfx?.ClearAll();
                elementReactionVfx?.ClearAll();
                statusEffectVfx?.ClearAll();
                sfxController?.ClearAll();
            }

            if (targetPage != SessionPageType.Battle && targetPage != SessionPageType.Result)
            {
                mainBattleView?.HideAllModals();
            }

            mainBattleView?.SetBattleSceneHudVisible(isBattleSceneVisible);

            if (mainPageRoot != null)
            {
                mainPageRoot.SetActive(showMainPageRoot);
            }

            startPageView?.SetVisible(targetPage == SessionPageType.Start);

            if (!_isNodeMapMode)
            {
                nodeMapPageView?.SetVisible(false);
            }

            nextNodeChoicePageView?.SetVisible(targetPage == SessionPageType.NextNodeChoice);
            rewardPageView?.SetVisible(targetPage == SessionPageType.Reward);
            eventPageView?.SetVisible(targetPage == SessionPageType.Event);
            shopPageView?.SetVisible(targetPage == SessionPageType.Shop);
            restPageView?.SetVisible(targetPage == SessionPageType.Rest);

            UpdateBgmForPage(targetPage);

            if (previous != targetPage)
            {
                ActivePageChanged?.Invoke(previous, targetPage);
            }
        }

        private void UpdateBgmForPage(SessionPageType targetPage, MapNodeType? explicitNodeType = null)
        {
            MapNodeType? nodeType = explicitNodeType ?? ResolveCurrentNodeTypeForBgm(targetPage);
            BgmTrackId? track = BgmController.ResolveTrackForPage(targetPage, nodeType);
            if (!track.HasValue)
            {
                return;
            }

            BgmController controller = EnsureBgmController();
            if (controller == null)
            {
                return;
            }

            if (track.Value == BgmTrackId.MainMenu && mainMenuBgmClip != null)
            {
                controller.PlayBgm(mainMenuBgmClip);
                return;
            }

            controller.PlayTrack(track);
        }

        private void PlayResultStinger(bool isVictory)
        {
            BgmController controller = EnsureBgmController();
            controller?.PlayStinger(isVictory ? BgmTrackId.StingerVictory : BgmTrackId.StingerDefeat);
        }

        private MapNodeType? ResolveCurrentNodeTypeForBgm(SessionPageType targetPage)
        {
            if (targetPage != SessionPageType.Battle)
            {
                return _activeMapNode != null ? (MapNodeType?)_activeMapNode.NodeType : null;
            }

            if (_activeMapNode != null)
            {
                return _activeMapNode.NodeType;
            }

            if (_activeMapBattleContext != null)
            {
                if (_activeMapBattleContext.IsBoss)
                {
                    return MapNodeType.Boss;
                }

                if (_activeMapBattleContext.IsElite)
                {
                    return MapNodeType.Elite;
                }

                return MapNodeType.Battle;
            }

            if (_stageManager != null && _config != null && _stageManager.CurrentStageIndex >= _config.TotalStages)
            {
                return MapNodeType.Boss;
            }

            return MapNodeType.Battle;
        }

        private BgmController EnsureBgmController()
        {
            if (bgmController == null)
            {
                bgmController = GetComponent<BgmController>();
                if (bgmController == null)
                {
                    bgmController = gameObject.AddComponent<BgmController>();
                }
            }

            if (bgmController != null && _currentSettings != null)
            {
                bgmController.SetVolume(_currentSettings.BgmVolume);
            }

            return bgmController;
        }

        private SfxController EnsureSfxController()
        {
            if (sfxController == null)
            {
                sfxController = GetComponent<SfxController>();
                if (sfxController == null)
                {
                    sfxController = gameObject.AddComponent<SfxController>();
                }
            }

            if (sfxController != null && _currentSettings != null)
            {
                sfxController.SetVolume(_currentSettings.SfxVolume);
            }

            return sfxController;
        }

        private void AttachUiButtonSfxToAllViews()
        {
            SfxController sfx = EnsureSfxController();
            if (sfx == null)
            {
                return;
            }

            SfxController.AttachButtonsUnder(startPageView != null ? startPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(mainBattleView != null ? mainBattleView.transform : null, sfx);
            SfxController.AttachButtonsUnder(settingsPanelView != null ? settingsPanelView.transform : null, sfx);
            SfxController.AttachButtonsUnder(characterInfoPageView != null ? characterInfoPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(enemyDetailPageView != null ? enemyDetailPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(nodeMapPageView != null ? nodeMapPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(nextNodeChoicePageView != null ? nextNodeChoicePageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(rewardPageView != null ? rewardPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(eventPageView != null ? eventPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(shopPageView != null ? shopPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(restPageView != null ? restPageView.transform : null, sfx);
        }

        /// <summary>
        /// 动态绑定或替换节点地图页面视图（支持场景预绑定与测试注入）。
        /// </summary>
        public void SetNodeMapPageView(NodeMapPageView view)
        {
            if (ReferenceEquals(nodeMapPageView, view))
            {
                return;
            }

            UnbindNodeMapViewEvents();
            nodeMapPageView = view;
            if (isActiveAndEnabled)
            {
                BindNodeMapViewEvents();
            }
        }

        /// <summary>是否在新开局节点地图模式下默认启用 MapConfigCatalog 中的 11~13 层大地图配置。</summary>
        public bool UseLargeNodeMapByDefault
        {
            get => useLargeNodeMapByDefault;
            set => useLargeNodeMapByDefault = value;
        }

        /// <summary>默认大地图配置 ID（对应 MapConfigCatalog 中的 mapId，默认 MAP_DEFAULT_ACT1）。</summary>
        public string DefaultMapConfigId
        {
            get => defaultMapConfigId;
            set => defaultMapConfigId = string.IsNullOrWhiteSpace(value)
                ? MapConfigCatalog.DefaultAct1MapId
                : value.Trim();
        }

        /// <summary>
        /// 按 MapConfigCatalog 中的 <paramref name="mapId"/> 开启一轮大地图闯关流程。
        /// </summary>
        public void StartNodeMapRunById(string mapId, int? seed = null)
        {
            int effectiveSeed = seed ?? (Environment.TickCount ^ GetInstanceID());
            IMapConfig resolved = !string.IsNullOrWhiteSpace(mapId)
                && MapConfigCatalog.Default.TryGetById(mapId, out MapConfigDefinition def)
                ? def.WithSeed(effectiveSeed)
                : ResolveDefaultMapConfig(effectiveSeed);

            StartNodeMapRun(resolved);
        }

        private IMapConfig ResolveDefaultMapConfig(int seed)
        {
            if (useLargeNodeMapByDefault
                && MapConfigCatalog.Default.TryGetById(defaultMapConfigId, out MapConfigDefinition def))
            {
                return def.WithSeed(seed);
            }

            return MapConfig.Default.WithSeed(seed);
        }

        /// <summary>
        /// 开启一轮全新的 T17/T32.1 Roguelike 节点地图闯关流程。
        /// 显式传入 <paramref name="mapConfig"/> 时严格使用该配置（完整兼容 6 层旧路径）；
        /// 未传入时按 <see cref="UseLargeNodeMapByDefault"/> 从 <see cref="MapConfigCatalog"/> 读取大地图配置或回退 6 层默认配置。
        /// </summary>
        public void StartNodeMapRun(IMapConfig mapConfig = null)
        {
            IMapConfig effectiveConfig = mapConfig
                ?? ResolveDefaultMapConfig(Environment.TickCount ^ GetInstanceID());

            InitializeSessionCoreServices(effectiveConfig.Seed);

            var generator = new RunMapGenerator();
            RunMapData mapData = generator.Generate(effectiveConfig);
            _runMapController = new RunMapController(mapData);
            _isNodeMapMode = true;
            _isStepChoiceMode = false;
            _runStepController = null;
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;

            HideAllIndependentPages();
            UpdateBgmForPage(SessionPageType.NextNodeChoice);
            mainBattleView?.SetBattleSceneHudVisible(false);
            SetMainPageRootVisibleForMap(false);
            if (nodeMapPageView != null)
            {
                nodeMapPageView.InitializeIfNeeded();
                nodeMapPageView.HidePlaceholderModal();
                nodeMapPageView.RenderMap(_runMapController);
                nodeMapPageView.SetVisible(true);
            }
        }

        /// <summary>
        /// 尝试进入节点地图中的目标节点：
        /// Battle / Elite / Boss 节点传递对应 battleSeed 并进入战斗准备界面；
        /// Reward 节点无需战斗，直接走 RewardPoolResolver 弹出 Buff 3 选 1 / 遗物奖励弹窗；
        /// Event / Rest / Shop 节点触发占位回调并弹出占位视图。
        /// </summary>
        public bool TrySelectMapNode(string nodeId)
        {
            if (!_isNodeMapMode || _runMapController == null || _isBattlePlaying)
            {
                return false;
            }

            if (!_runMapController.TryEnterNode(nodeId))
            {
                return false;
            }

            MapNodeData node = _runMapController.Map.GetNode(nodeId);
            _activeMapNode = node;

            if (node.IsCombatNode)
            {
                MapBattleLaunchContext context = MapBattleLaunchContext.FromNode(node, _runMapController.Map.LayerCount);
                _activeMapBattleContext = context;
                _lastAppliedBattleSeed = context.BattleSeed;
                _random = new SeededRandomSource(context.BattleSeed);
                TryStartActiveRoom(node.NodeType, node.LayerIndex + 1, context.BattleSeed);

                MapBattleLaunching?.Invoke(context);

                nodeMapPageView?.SetVisible(false);
                SetMainPageRootVisibleForMap(true);
                mainBattleView?.SetBattleSceneHudVisible(true);
                UpdateBgmForPage(SessionPageType.Battle, node.NodeType);
                PrepareMapCombatEncounter(context);
                return true;
            }

            if (node.NodeType == MapNodeType.Reward)
            {
                _activeMapBattleContext = null;
                _random = new SeededRandomSource(node.BattleSeed);
                TryStartActiveRoom(MapNodeType.Reward, node.LayerIndex + 1, node.BattleSeed);

                nodeMapPageView?.SetVisible(false);
                SetMainPageRootVisibleForMap(true);
                mainBattleView?.HideAllModals();
                mainBattleView?.SetCombatHudVisible(false);
                mainBattleView?.SetBattleSceneHudVisible(false);
                mainBattleView?.HideUnitHoverTooltip();
                mainBattleView?.SetPrimaryButtonsInteractable(false, false);

                UpdateBgmForPage(SessionPageType.Reward, node.NodeType);
                OpenRewardNodeDraft(node);
                return true;
            }

            _activeMapBattleContext = null;
            _random = new SeededRandomSource(node.BattleSeed);
            EnsureIndependentPagesIfNeeded();
            nodeMapPageView?.HidePlaceholderModal();
            nodeMapPageView?.SetVisible(false);
            SetMainPageRootVisibleForMap(false);

            int layerNumber = node.LayerIndex + 1;
            int totalLayers = _runMapController.Map.LayerCount;

            switch (node.NodeType)
            {
                case MapNodeType.Event:
                    if (TryStartActiveRoom(MapNodeType.Event, layerNumber, node.BattleSeed)
                        && _activeEventRoomAdapter != null)
                    {
                        eventPageView?.RenderEvent(
                            layerNumber,
                            totalLayers,
                            node,
                            _activeEventRoomAdapter.RoomTitle,
                            _activeEventRoomAdapter.CurrentBodyText,
                            _activeEventRoomAdapter.GetCurrentOptionLabels());
                    }
                    else
                    {
                        eventPageView?.RenderEvent(layerNumber, totalLayers, node);
                    }

                    SwitchActivePage(SessionPageType.Event);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Shop:
                    shopPageView?.RenderShop(layerNumber, totalLayers, node, _shopPlaceholderCurrency);
                    SwitchActivePage(SessionPageType.Shop);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Rest:
                    restPageView?.RenderRest(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Rest);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                default:
                    CompleteActivePlaceholderNode();
                    return true;
            }
        }

        /// <summary>
        /// 完成当前处于非战斗独立页面（Event / Rest / Shop）的大地图节点并返回大地图可选下一跳状态。
        /// </summary>
        public bool CompleteActivePlaceholderNode()
        {
            if (!_isNodeMapMode
                || _runMapController == null
                || _activeMapNode == null
                || _activeMapNode.IsCombatNode
                || _activeMapNode.NodeType == MapNodeType.Reward
                || !_runMapController.IsCurrentNodeInProgress)
            {
                return false;
            }

            if (!_runMapController.CompleteCurrentNode())
            {
                return false;
            }

            ClearActiveRoomState();
            _activeMapNode = null;
            _activeMapBattleContext = null;
            HideAllIndependentPages();
            SetMainPageRootVisibleForMap(false);
            nodeMapPageView?.HidePlaceholderModal();
            nodeMapPageView?.RenderMap(_runMapController);
            nodeMapPageView?.SetVisible(true);
            UpdateBgmForPage(SessionPageType.NextNodeChoice);
            return true;
        }

        private void InitializeSessionCoreServices(int sessionSeed)
        {
            StopPlaybackIfRunning();
            DetachStageManagerEvents();

            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _selectedRosterUnitId = null;
            _displayedOverloadStacks = 0;
            _displayedBossPhase = null;
            _lastSessionSeed = sessionSeed;
            _pendingRewardBundle = null;

            _config = new GameConfig(
                rows: GameConfig.DefaultRows,
                cols: GameConfig.DefaultCols,
                maxDeployedUnits: GameConfig.DefaultMaxDeployedUnits,
                totalStages: GameConfig.DefaultTotalStages,
                maxRounds: Mathf.Max(0, maxRoundsPerBattle));

            _random = new SeededRandomSource(sessionSeed);
            _stageManager = new StageManager(_config);
            _stageManager.StateChanged += HandleStageStateChanged;

            _playerFormationStorage = new GridFormation(_config);
            _playerFormation = _playerFormationStorage;

            _characterCatalog = CharacterTemplateCatalog.Default;
            _relicCatalog = RelicCatalog.Default;
            _relicInventory = new RelicInventory();
            _rewardPoolResolver = new RewardPoolResolver(_relicCatalog);

            IReadOnlyList<UnitTemplate> starterRoster = RollStarterRosterWithFrontlineGuarantee(
                _characterCatalog.CreateUnitTemplates(),
                _random,
                _config,
                StarterTeamSize);
            _draftService = new SpriteDraftService(starterRoster, _random, _config);
            _buffSystem = new BuffSystem(BuildSessionBuffPool(), _random);
            _battleBuffRuntime = new BattleBuffRuntime(_buffSystem);
            _effectResolver = new EffectResolver();

            DeployInitialStarterFormation();

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            characterInfoPageView?.Close();
            enemyDetailPageView?.Close();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearBattleLog();
            mainBattleView?.SetBattleToast(string.Empty);
            mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, _relicInventory.OwnedRelics);
        }

        private void HandleStageStateChanged(StageState previousState, StageState currentState)
        {
            switch (currentState)
            {
                case StageState.Stage1:
                case StageState.Stage2:
                case StageState.Stage3:
                    PrepareStage(_stageManager.CurrentStageIndex);
                    break;

                case StageState.Win:
                    _pendingNextStageAfterResultModal = false;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    PlayResultStinger(true);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已击破【九重齿轮主脑】并完成全部 {_config.TotalStages} 关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}  |  已持有遗物：{OwnedRelics.Count}",
                        "重新开始");
                    break;

                case StageState.GameOver:
                    _pendingNextStageAfterResultModal = false;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    PlayResultStinger(false);
                    mainBattleView.ShowResultModal(
                        false,
                        $"在第 {_stageManager.CurrentStageIndex} 关战败。\n点击“重新开始”再次挑战，或返回主界面。",
                        "重新开始");
                    break;
            }
        }

        private void PrepareStage(int stageIndex)
        {
            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _selectedRosterUnitId = null;
            _displayedOverloadStacks = 0;

            UpdateBgmForPage(
                SessionPageType.Battle,
                _config != null && stageIndex >= _config.TotalStages ? MapNodeType.Boss : MapNodeType.Battle);

            _playerFormationStorage.UnlockFormation();

            RebuildPlayerUnitsFromFormation();
            BuildEnemyUnitsForStage(stageIndex);
            _displayedBossPhase = _bossPhaseController != null ? (BossPhase?)_bossPhaseController.CurrentPhase : null;
            _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
            _displayedAliveEnemyCount = CountAliveUnits(_enemyUnits);

            mainBattleView.SetBattleReplayMode(false);
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.SetCombatHudVisible(false);
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                stageIndex,
                _displayedBossPhase,
                _displayedBossDeathReviveStacks,
                _displayedAliveEnemyCount,
                ResolveEffectiveCombatRoomRules(stageIndex)));
            mainBattleView.UpdateHeaderStatus(stageIndex, 0, _displayedBossPhase);
            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast($"第 {stageIndex} 关备战中：{EmptyFormationPromptText}");
            }
            else if (stageIndex > 1)
            {
                mainBattleView.SetBattleToast($"第 {stageIndex} 关备战中：已沿用上一关阵型，可点击“布阵”调整站位，或直接开始战斗");
            }
            else
            {
                mainBattleView.SetBattleToast($"第 {stageIndex} 关备战中：可点击“布阵”调整站位，或直接开始战斗");
            }

            RefreshPrimaryButtonsState();
        }

        private void HandleDeployRequested()
        {
            if (_isBattlePlaying || _playerFormation == null || _playerFormationStorage.IsLocked)
            {
                return;
            }

            CaptureDeployBackupSnapshot();
            _selectedRosterUnitId = null;
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.SetDeployModalVisible(true);
            RefreshDeployModalView();
        }

        private void HandleDeployConfirmRequested()
        {
            _deployBackupSnapshot.Clear();
            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(false);
            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
            }
            else
            {
                mainBattleView.SetBattleToast($"已上阵 {_playerUnits.Count} 名角色，可点击“开始战斗”");
            }

            RefreshPrimaryButtonsState();
        }

        private void HandleDeployExitRequested()
        {
            RestoreDeployBackupSnapshot();
            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(false);
            SyncAfterFormationEdited();
        }

        private void HandleRosterUnitClicked(string unitId)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            _selectedRosterUnitId = StringComparer.Ordinal.Equals(_selectedRosterUnitId, unitId)
                ? null
                : unitId;

            RefreshDeployModalView();
        }

        private void HandleDeploySlotClicked(int slotIndex)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            bool hasOccupant = _playerFormation.TryGetUnitAt(slotIndex, out string occupantId);

            if (string.IsNullOrEmpty(_selectedRosterUnitId))
            {
                if (hasOccupant)
                {
                    _playerFormation.TryRemove(slotIndex);
                    SyncAfterFormationEdited();
                }

                return;
            }

            int selectedCurrentSlot = FindDeployedSlot(_selectedRosterUnitId);

            if (hasOccupant && StringComparer.Ordinal.Equals(occupantId, _selectedRosterUnitId))
            {
                _playerFormation.TryRemove(slotIndex);
                _selectedRosterUnitId = null;
                SyncAfterFormationEdited();
                return;
            }

            if (!hasOccupant)
            {
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                }

                if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex) && selectedCurrentSlot > 0)
                {
                    _playerFormation.TryDeploy(_selectedRosterUnitId, selectedCurrentSlot);
                }
            }
            else
            {
                _playerFormation.TryRemove(slotIndex);
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                    _playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex);
                    _playerFormation.TryDeploy(occupantId, selectedCurrentSlot);
                }
                else
                {
                    if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex))
                    {
                        _playerFormation.TryDeploy(occupantId, slotIndex);
                    }
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleRosterUnitDroppedOnDeploySlot(string unitId, int targetSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked
                || string.IsNullOrWhiteSpace(unitId))
            {
                return;
            }

            if (targetSlotIndex < GridSlotMapping.MinSlotIndex || targetSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (!BuildRosterLookup().ContainsKey(unitId))
            {
                return;
            }

            int sourceSlot = FindDeployedSlot(unitId);
            bool hasOccupant = _playerFormation.TryGetUnitAt(targetSlotIndex, out string occupantId);

            if (hasOccupant && StringComparer.Ordinal.Equals(occupantId, unitId))
            {
                _selectedRosterUnitId = null;
                RefreshDeployModalView();
                return;
            }

            if (!hasOccupant)
            {
                if (sourceSlot > 0)
                {
                    _playerFormation.TryRemove(sourceSlot);
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        _playerFormation.TryDeploy(unitId, sourceSlot);
                    }
                }
                else
                {
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        mainBattleView.SetBattleToast(
                            $"已达最大上阵人数（{_playerFormation.MaxDeployedUnits}/{_playerFormation.MaxDeployedUnits}），可拖至已占格替换或先下阵角色。");
                        _selectedRosterUnitId = null;
                        RefreshDeployModalView();
                        return;
                    }
                }
            }
            else
            {
                _playerFormation.TryRemove(targetSlotIndex);
                if (sourceSlot > 0)
                {
                    _playerFormation.TryRemove(sourceSlot);
                    bool deployedDragged = _playerFormation.TryDeploy(unitId, targetSlotIndex);
                    bool deployedOccupant = _playerFormation.TryDeploy(occupantId, sourceSlot);
                    if (!deployedDragged || !deployedOccupant)
                    {
                        _playerFormation.TryRemove(targetSlotIndex);
                        _playerFormation.TryRemove(sourceSlot);
                        _playerFormation.TryDeploy(occupantId, targetSlotIndex);
                        _playerFormation.TryDeploy(unitId, sourceSlot);
                    }
                }
                else
                {
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        _playerFormation.TryDeploy(occupantId, targetSlotIndex);
                    }
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleDeploySlotDroppedOnDeploySlot(int sourceSlotIndex, int targetSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked)
            {
                return;
            }

            if (sourceSlotIndex == targetSlotIndex
                || sourceSlotIndex < GridSlotMapping.MinSlotIndex
                || sourceSlotIndex > GridSlotMapping.MaxSlotIndex
                || targetSlotIndex < GridSlotMapping.MinSlotIndex
                || targetSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (!_playerFormation.TryGetUnitAt(sourceSlotIndex, out string sourceUnitId)
                || string.IsNullOrWhiteSpace(sourceUnitId))
            {
                return;
            }

            bool hasTargetOccupant = _playerFormation.TryGetUnitAt(targetSlotIndex, out string targetUnitId);
            _playerFormation.TryRemove(sourceSlotIndex);

            if (!hasTargetOccupant)
            {
                if (!_playerFormation.TryDeploy(sourceUnitId, targetSlotIndex))
                {
                    _playerFormation.TryDeploy(sourceUnitId, sourceSlotIndex);
                }
            }
            else
            {
                _playerFormation.TryRemove(targetSlotIndex);
                bool deployedSource = _playerFormation.TryDeploy(sourceUnitId, targetSlotIndex);
                bool deployedTarget = _playerFormation.TryDeploy(targetUnitId, sourceSlotIndex);
                if (!deployedSource || !deployedTarget)
                {
                    _playerFormation.TryRemove(targetSlotIndex);
                    _playerFormation.TryRemove(sourceSlotIndex);
                    _playerFormation.TryDeploy(sourceUnitId, sourceSlotIndex);
                    _playerFormation.TryDeploy(targetUnitId, targetSlotIndex);
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleDeploySlotDraggedOutToRoster(int sourceSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked)
            {
                return;
            }

            if (sourceSlotIndex < GridSlotMapping.MinSlotIndex || sourceSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (_playerFormation.TryRemove(sourceSlotIndex))
            {
                _selectedRosterUnitId = null;
                SyncAfterFormationEdited();
            }
        }

        private void HandleStageRulesRequested()
        {
            int stageIndex = GetCurrentEncounterStageIndex();
            string title = $"第 {stageIndex} 关规则说明";
            string roomDisplayName = ResolveCurrentStageRulesRoomDisplayName(stageIndex);
            IReadOnlyList<CombatRoomRuleDefinition> roomRules = ResolveEffectiveCombatRoomRules(stageIndex);
            string body = BuildStageRulesDescription(stageIndex, roomDisplayName, roomRules, _enemyUnits);
            mainBattleView.ShowStageRulesModal(title, body);
        }

        private string ResolveCurrentStageRulesRoomDisplayName(int stageIndex)
        {
            if (_activeRoomSession?.Room != null && !string.IsNullOrWhiteSpace(_activeRoomSession.Room.DisplayName))
            {
                return _activeRoomSession.Room.DisplayName.Trim();
            }

            if (stageIndex >= 3 || _currentBoss != null)
            {
                RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                if (defaultBossRoom != null && !string.IsNullOrWhiteSpace(defaultBossRoom.DisplayName))
                {
                    return defaultBossRoom.DisplayName.Trim();
                }
            }

            return null;
        }

        private void HandleStageRulesCloseRequested()
        {
            mainBattleView.HideStageRulesModal();
        }

        private void HandleCharacterInfoRequested()
        {
            if (_isBattlePlaying
                || (_playerFormationStorage != null && _playerFormationStorage.IsLocked)
                || _draftService == null
                || characterInfoPageView == null)
            {
                return;
            }

            mainBattleView.HideUnitHoverTooltip();
            UnitHoverTooltipView sharedTooltip = mainBattleView.HoverTooltipView;
            if (sharedTooltip != null
                && (sharedTooltip.transform.parent == null || sharedTooltip.transform.parent.gameObject.activeInHierarchy))
            {
                characterInfoPageView.SetHoverTooltipViewIfMissing(sharedTooltip);
            }

            characterInfoPageView.Open(_draftService.Roster);
        }

        private void HandleCharacterInfoCloseRequested()
        {
            characterInfoPageView?.Close();
        }

        private void HandleEnemyDetailRequested()
        {
            if (_isBattlePlaying || (_playerFormationStorage != null && _playerFormationStorage.IsLocked))
            {
                return;
            }

            if (_enemyUnits.Count == 0)
            {
                mainBattleView?.SetBattleToast("当前暂无在阵敌军可查看。");
                return;
            }

            mainBattleView?.HideUnitHoverTooltip();
            EnsureEnemyDetailPageIfNeeded();
            if (enemyDetailPageView == null)
            {
                return;
            }

            UnitHoverTooltipView sharedTooltip = mainBattleView != null ? mainBattleView.HoverTooltipView : null;
            // 仅当共享浮窗与敌人详情页处于同一父节点下时才注入，避免跨父级（MainPageRoot vs MainCanvas）被全屏背景遮挡
            if (sharedTooltip != null
                && sharedTooltip.transform.parent == enemyDetailPageView.transform.parent
                && (sharedTooltip.transform.parent == null || sharedTooltip.transform.parent.gameObject.activeInHierarchy))
            {
                enemyDetailPageView.SetHoverTooltipViewIfMissing(sharedTooltip);
            }

            var placements = new List<UnitPlacementInfo>(_enemyUnits.Count);
            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (unit == null)
                {
                    continue;
                }

                bool isBoss = _currentBoss != null && ReferenceEquals(unit, _currentBoss);
                placements.Add(UnitPlacementInfo.FromCharacter(unit, isBoss: isBoss));
            }

            string stageTitle = BuildEnemyDetailStageTitle();
            enemyDetailPageView.Open(stageTitle, placements, ResolveEnemyProfileForDetail);
        }

        private void HandleEnemyDetailCloseRequested()
        {
            enemyDetailPageView?.Close();
        }

        private void EnsureEnemyDetailPageIfNeeded()
        {
            if (enemyDetailPageView == null)
            {
                Transform parent = ResolveIndependentPageParent();
                TMP_Text fontSource = mainBattleView != null ? mainBattleView.FontSourceText : null;
                var go = new GameObject("EnemyDetailPage_Runtime", typeof(RectTransform));
                go.SetActive(false);
                go.transform.SetParent(parent, false);

                if (settingsPanelView != null && settingsPanelView.transform.parent == parent)
                {
                    go.transform.SetSiblingIndex(settingsPanelView.transform.GetSiblingIndex());
                }

                enemyDetailPageView = go.AddComponent<EnemyDetailPageView>();
                enemyDetailPageView.SetFontSource(fontSource);
                enemyDetailPageView.InitializeIfNeeded();
            }
            else
            {
                enemyDetailPageView.SetFontSource(mainBattleView != null ? mainBattleView.FontSourceText : null);
                enemyDetailPageView.InitializeIfNeeded();
            }

            BindEnemyDetailPageEvents();
            AttachUiButtonSfxToAllViews();
        }

        private void BindEnemyDetailPageEvents()
        {
            if (_enemyDetailEventsBound || enemyDetailPageView == null)
            {
                return;
            }

            enemyDetailPageView.CloseRequested += HandleEnemyDetailCloseRequested;
            _enemyDetailEventsBound = true;
        }

        private void UnbindEnemyDetailPageEvents()
        {
            if (!_enemyDetailEventsBound || enemyDetailPageView == null)
            {
                return;
            }

            enemyDetailPageView.CloseRequested -= HandleEnemyDetailCloseRequested;
            _enemyDetailEventsBound = false;
        }

        private string BuildEnemyDetailStageTitle()
        {
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapNode != null)
            {
                string nodeLabel = IndependentPageUiHelper.FormatNodeDisplayName(_activeMapNode.NodeType);
                return $"第 {_activeMapNode.LayerIndex + 1} 层 · {nodeLabel} · 敌方详情";
            }

            int stageIndex = _stageManager != null && _stageManager.CurrentStageIndex > 0
                ? _stageManager.CurrentStageIndex
                : 1;
            return $"第 {stageIndex} 关 · 敌方星阵详情";
        }

        private CharacterProfile ResolveEnemyProfileForDetail(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (unit != null && StringComparer.Ordinal.Equals(unit.InstanceId, unitId))
                {
                    return CharacterProfileCatalog.ResolveForUnit(unit);
                }
            }

            return CharacterProfileCatalog.Default.Resolve(unitId, RoleType.Balanced, TeamSide.Enemy);
        }

        private void HandleStartBattleRequested()
        {
            if (_isBattlePlaying || _stageManager == null)
            {
                return;
            }

            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
                return;
            }

            _isBattlePlaying = true;
            _skipRequested = false;
            mainBattleView.HideAllModals();
            characterInfoPageView?.Close();
            enemyDetailPageView?.Close();
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.ClearBattleLog();
            mainBattleView.SetPrimaryButtonsInteractable(false, false);

            _playerFormation.LockFormation();
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapBattleContext != null)
            {
                _lastAppliedBattleSeed = _activeMapBattleContext.BattleSeed;
                _random = new SeededRandomSource(_activeMapBattleContext.BattleSeed);
                RebuildPlayerUnitsFromFormation();
                BuildEnemyUnitsForEncounter(
                    _activeMapBattleContext.EncounterStageIndex,
                    _activeMapBattleContext.IsElite);
            }
            else
            {
                RebuildPlayerUnitsFromFormation();
                BuildEnemyUnitsForStage(_stageManager.CurrentStageIndex);
            }

            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.SetFeedbackEnabled(_combatFeedbackEnabled);
            mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
            mainBattleView.SetBattleReplayMode(true);
            mainBattleView.SetCombatHudVisible(true);

            int preBattlePlayerSpeed = MainBattleView.SumAliveSpeed(_playerUnits);
            int preBattleEnemySpeed = MainBattleView.SumAliveSpeed(_enemyUnits);
            Dictionary<(TeamSide, int), int> unitSpeedByKey = CaptureInitialUnitSpeeds();
            List<CombatTurnQueueView.QueueUnitEntry> initialPlayerQueue = BuildQueueEntries(_playerUnits);
            List<CombatTurnQueueView.QueueUnitEntry> initialEnemyQueue = BuildQueueEntries(_enemyUnits);

            BattleResult result = SimulateCurrentStageBattle();

            _playbackRoutine = StartCoroutine(PlayBattleRoutine(
                result,
                preBattlePlayerSpeed,
                preBattleEnemySpeed,
                unitSpeedByKey,
                initialPlayerQueue,
                initialEnemyQueue));
        }

        private void HandleSkipBattleRequested()
        {
            if (_isBattlePlaying)
            {
                _skipRequested = true;
                attackTrajectoryVfx?.ClearAll();
                elementReactionVfx?.ClearAll();
                statusEffectVfx?.ClearAll();
                sfxController?.ClearAll();
                mainBattleView?.ResetAllCombatFeedback();
            }
        }

        private void HandleBuffChoiceSelected(string buffId)
        {
            if (_buffSystem == null || !_buffSystem.ApplyChoice(buffId))
            {
                return;
            }

            if (_activeRewardRoomAdapter != null && !_activeRewardRoomAdapter.IsCompleted)
            {
                _activeRewardRoomAdapter.ClaimReward(buffId);
            }

            _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
            mainBattleView?.HideBuffDraftModal();
            mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);

            TryRecruitNewRosterUnit(GetCurrentEncounterStageIndex());
            if (_isStepChoiceMode)
            {
                CompleteActiveStepNodeAndShowNextChoices();
                return;
            }

            if (_isNodeMapMode)
            {
                CompleteActiveCombatNodeAndReturnToMap();
                return;
            }

            _stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
        }

        /// <summary>
        /// 拒绝/跳过本轮 Buff 选择并正常进入下一阶段（供按钮回调或外部直接调用）。
        /// </summary>
        public void OnSkipBuffClicked()
        {
            HandleSkipBuffRequested();
        }

        private void HandleSkipBuffRequested()
        {
            if (_stageManager == null || _isBattlePlaying)
            {
                return;
            }

            _buffSystem?.SkipCurrentChoices();
            if (_activeRewardRoomAdapter != null
                && !_activeRewardRoomAdapter.IsCompleted
                && _activeRewardRoomAdapter.AllowSkip)
            {
                _activeRewardRoomAdapter.SkipReward();
            }
            mainBattleView?.HideBuffDraftModal();
            mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);

            TryRecruitNewRosterUnit(GetCurrentEncounterStageIndex());
            if (_isStepChoiceMode)
            {
                CompleteActiveStepNodeAndShowNextChoices();
                return;
            }

            if (_isNodeMapMode)
            {
                CompleteActiveCombatNodeAndReturnToMap();
                return;
            }

            _stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
        }

        private void HandleBuffDraftCloseRequested()
        {
            HandleSkipBuffRequested();
        }

        private void HandleResultPrimaryActionRequested()
        {
            if (_pendingNextStageAfterResultModal)
            {
                _pendingNextStageAfterResultModal = false;
                mainBattleView.HideAllModals();
                if (_isStepChoiceMode)
                {
                    MapNodeType rewardTier = GetCurrentRewardNodeType();
                    int layerNumber = _activeMapNode != null ? _activeMapNode.LayerIndex + 1 : 1;
                    int totalLayers = _runStepController != null ? _runStepController.TotalLayers : NextNodeChoiceConfig.DefaultTotalLayers;
                    string title = $"{FormatRewardNodeTierLabel(rewardTier)}奖励";
                    OpenIndependentRewardPage(rewardTier, layerNumber, totalLayers, title, _activeMapNode);
                    return;
                }

                OpenPostStageBuffChoice(GetCurrentEncounterStageIndex());
                return;
            }

            if (_isStepChoiceMode)
            {
                StartStepChoiceRun();
                return;
            }

            if (_isNodeMapMode)
            {
                StartNodeMapRun();
                return;
            }

            StartNewRun();
        }

        private void HandleResultReturnMainRequested()
        {
            HandleReturnToStartRequested();
        }

        private void HandleStartGameRequested()
        {
            settingsPanelView?.Close();
            startPageView?.HideGameRulesModal();
            startPageView?.SetVisible(false);

            if (useLargeNodeMapByDefault && nodeMapPageView != null)
            {
                StartNodeMapRun();
                return;
            }

            StartStepChoiceRun();
        }

        private void HandleGameRulesRequested()
        {
            startPageView?.ShowGameRulesModal(GameRulesModalTitle, BuildGameRulesDescription());
        }

        private void HandleReturnToStartRequested()
        {
            if (startPageView != null)
            {
                EnterStartPage();
                return;
            }

            StartNewRun();
        }

        private void HandleSettingsRequested()
        {
            OpenSettings();
        }

        private void HandleSettingsSaveRequested(GameSettings newSettings)
        {
            bool saved = ApplyAndSaveSettings(newSettings);
            settingsPanelView?.ShowStatusMessage(saved ? "已保存并应用" : "已应用（本地保存失败）");
        }

        private void HandleSettingsCloseRequested()
        {
            CloseSettings();
        }

        private void HandleSettingsDraftChanged(GameSettings draftSettings)
        {
            GameSettingsStorage.ApplyAudioToControllers(draftSettings, bgmController, sfxController);
        }

        private void HandleQuitGameRequested()
        {
            StartPageView.QuitApplication();
        }

        private void HandleSlotHovered(UnitSlotView slotView, Vector2 screenPosition)
        {
            if (slotView == null || slotView.BoundUnit == null || mainBattleView == null)
            {
                return;
            }

            ICharacterBase unit = slotView.BoundUnit;
            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            string rowName = FormatColumnName(unit.Col);
            string rarityTag = RarityTierUtility.FormatBracketTag(profile.Rarity);
            string title = $"{profile.DisplayName} {rarityTag} · {profile.Title} ({rowName} #{unit.SlotIndex})";
            string statsLine = UnitHoverTooltipView.BuildUnitStatsLine(
                unit,
                slotView.DisplayHp,
                slotView.DisplayMaxHp,
                slotView.DisplayShield);

            var buffLines = new List<string>();
            if (unit.TeamSide == TeamSide.Player && _buffSystem != null)
            {
                IReadOnlyDictionary<int, string> snapshot = _playerFormation != null
                    ? _playerFormation.GetDeployedSnapshot()
                    : null;
                IReadOnlyList<BuffStackSummary> summaries = _buffSystem.GetApplicableBuffSummariesForUnit(unit, snapshot, _config.Rows);
                for (int i = 0; i < summaries.Count; i++)
                {
                    BuffStackSummary s = summaries[i];
                    string stackTag = s.Definition.MaxStacks > 0
                        ? $"({s.Stacks}/{s.Definition.MaxStacks})"
                        : $"(x{s.Stacks})";
                    buffLines.Add($"{s.Definition.DisplayName} {stackTag}：{s.Definition.Description}");
                }

                if (_battleBuffRuntime != null)
                {
                    int fervorStacks = _battleBuffRuntime.GetUnitFervorStacks(unit.InstanceId);
                    if (fervorStacks > 0)
                    {
                        buffLines.Add($"本场战意叠层：x{fervorStacks}");
                    }
                }

                if (_displayedOverloadStacks > 0)
                {
                    buffLines.Add($"[Debuff] Boss 过载 x{_displayedOverloadStacks}：每回合承受 {5 * _displayedOverloadStacks}% 最大生命跳伤");
                }
            }
            else if (unit.TeamSide == TeamSide.Enemy && _currentBoss != null && ReferenceEquals(unit, _currentBoss))
            {
                int encounterStage = GetCurrentEncounterStageIndex();
                IReadOnlyList<string> bossStatuses = BuildEnemyStatusList(
                    encounterStage,
                    _displayedBossPhase,
                    _displayedBossDeathReviveStacks,
                    _displayedAliveEnemyCount,
                    ResolveEffectiveCombatRoomRules(encounterStage));
                for (int i = 0; i < bossStatuses.Count; i++)
                {
                    buffLines.Add(bossStatuses[i]);
                }
            }

            if (unit.IsAlive && unit.IsBurning)
            {
                buffLines.Add("[Debuff] 【燃烧】：每个完整小回合扣除最大生命值 5%，受到水或冰元素附着或新的完整大回合开始时解除");
            }

            mainBattleView.ShowUnitHoverTooltip(title, statsLine, profile, buffLines, screenPosition);
        }

        private void HandleSlotHoverExited(UnitSlotView slotView)
        {
            mainBattleView?.RequestHideUnitHoverTooltip();
        }

        private BattleResult SimulateCurrentStageBattle()
        {
            _lastRoomRuleDiagnostics.Clear();
            _lastRegisteredRoomRuleHookIds.Clear();

            BattlePipeline pipeline = null;
            IDamageCalculator damageCalculator = _bossPhaseController != null
                ? (IDamageCalculator)new BossStageDamageCalculator(_currentBoss, _bossPhaseController, () => pipeline.CurrentRound)
                : new DefaultDamageCalculator();

            _effectResolver = BuildEffectResolverFromActiveBuffs(
                _buffSystem != null ? _buffSystem.ActiveBuffs : null,
                _keywordParser);

            pipeline = new BattlePipeline(
                _config,
                new RowPriorityTargetSelector(_config),
                damageCalculator,
                _battleBuffRuntime,
                _effectResolver,
                _random,
                ultimateHook: null,
                enableAutoUltimate: true);

            CombatEffectHookBus roomRuleHookBus = null;
            RoomRuleDispatcher roomRuleDispatcher = null;
            IReadOnlyList<CombatRoomRuleDefinition> activeRules = ResolveEffectiveCombatRoomRules(GetCurrentEncounterStageIndex());
            _lastEffectiveCombatRoomRules = activeRules ?? Array.Empty<CombatRoomRuleDefinition>();
            if (activeRules != null && activeRules.Count > 0)
            {
                roomRuleHookBus = new CombatEffectHookBus();
                roomRuleDispatcher = new RoomRuleDispatcher(message =>
                {
                    _lastRoomRuleDiagnostics.Add(message);
                    Debug.LogWarning(message);
                });

                IReadOnlyList<string> registeredIds = roomRuleDispatcher.RegisterRules(roomRuleHookBus, activeRules);
                for (int i = 0; i < registeredIds.Count; i++)
                {
                    _lastRegisteredRoomRuleHookIds.Add(registeredIds[i]);
                }

                pipeline.SetEffectHookBus(roomRuleHookBus);
            }

            Action<BossPhaseTransition> onPhaseChanged = transition =>
            {
                string phaseTag = _bossPhaseController != null && _bossPhaseController.TransitionMode == BossPhaseTransitionMode.DeathReviveCount
                    ? (transition.To == BossPhase.Phase2 ? "战役激增-100" : "伤害提升-15")
                    : (transition.To == BossPhase.Phase2 ? "相位偏移" : "过载");
                pipeline.RecordExternalEvent(new BattleCombatEvent(
                    roundIndex: pipeline.CurrentRound,
                    turnIndex: 0,
                    firstMover: pipeline.FirstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: TeamSide.Enemy,
                    attackerId: BossUnitId,
                    attackerSlot: _currentBoss != null ? _currentBoss.SlotIndex : 0,
                    targetSide: TeamSide.Enemy,
                    targetId: BossUnitId,
                    targetSlot: _currentBoss != null ? _currentBoss.SlotIndex : 0,
                    rawAmount: transition.HpPercent,
                    finalAmount: (int)transition.To,
                    remainingHp: _currentBoss != null ? _currentBoss.CurrentHp : 0,
                    maxHp: _currentBoss != null ? _currentBoss.MaxHp : 0,
                    triggerTags: new[] { phaseTag },
                    overloadStacks: _bossPhaseController != null ? _bossPhaseController.OverloadStacks : 0,
                    detailText: BuildBossTransitionMessage(transition),
                    shieldAmount: _currentBoss != null ? _currentBoss.CurrentShield : 0,
                    shieldAbsorbed: 0,
                    shieldMax: _currentBoss != null ? _currentBoss.MaxShield : 0));
            };

            if (_bossPhaseController != null)
            {
                _bossPhaseController.PhaseChanged += onPhaseChanged;
            }

            Action<BattleActionRecord> onActionExecuted = _ =>
            {
                _bossPhaseController?.EvaluatePhase();
            };

            pipeline.ActionExecuted += onActionExecuted;

            try
            {
                pipeline.Initialize(
                    _playerUnits,
                    _enemyUnits,
                    clearResidualElementalStatuses: true,
                    ownedRelics: OwnedRelics);

                while (pipeline.Outcome == BattleOutcome.Ongoing)
                {
                    if (!pipeline.StepRound())
                    {
                        break;
                    }

                    if (pipeline.Outcome == BattleOutcome.Ongoing
                        && _bossPhaseController != null
                        && _bossPhaseController.TransitionMode == BossPhaseTransitionMode.HpRatio
                        && _currentBoss != null
                        && _currentBoss.IsAlive
                        && _bossPhaseController.CurrentPhase == BossPhase.Phase3)
                    {
                        int stacks = _bossPhaseController.AdvanceOverloadStack();

                        for (int i = 0; i < _playerUnits.Count; i++)
                        {
                            ICharacterBase playerUnit = _playerUnits[i];
                            if (playerUnit == null || !playerUnit.IsAlive)
                            {
                                continue;
                            }

                            int tickDamage = _bossPhaseController.ComputeOverloadTickDamage(playerUnit);
                            int shieldPeakBefore = playerUnit.MaxShield;
                            int shieldAbsorbed = playerUnit.AbsorbDamageWithShield(tickDamage);
                            int hpDamage = Math.Max(0, tickDamage - shieldAbsorbed);
                            int actual = playerUnit.TakeDamage(hpDamage);
                            int remainingShield = playerUnit.CurrentShield;
                            int maxShield = remainingShield > 0 ? Math.Max(shieldPeakBefore, playerUnit.MaxShield) : 0;
                            pipeline.RecordExternalEvent(new BattleCombatEvent(
                                roundIndex: pipeline.CurrentRound,
                                turnIndex: 0,
                                firstMover: pipeline.FirstMover,
                                eventKind: CombatEventKind.OverloadTick,
                                attackerSide: TeamSide.Enemy,
                                attackerId: BossUnitId,
                                attackerSlot: _currentBoss.SlotIndex,
                                targetSide: TeamSide.Player,
                                targetId: playerUnit.InstanceId,
                                targetSlot: playerUnit.SlotIndex,
                                rawAmount: tickDamage,
                                finalAmount: actual,
                                remainingHp: playerUnit.CurrentHp,
                                maxHp: playerUnit.MaxHp,
                                triggerTags: new[] { "过载" },
                                overloadStacks: stacks,
                                detailText: $"过载 x{stacks}",
                                shieldAmount: remainingShield,
                                shieldAbsorbed: shieldAbsorbed,
                                shieldMax: maxShield));

                            if (!playerUnit.IsAlive)
                            {
                                pipeline.RecordExternalEvent(new BattleCombatEvent(
                                    roundIndex: pipeline.CurrentRound,
                                    turnIndex: 0,
                                    firstMover: pipeline.FirstMover,
                                    eventKind: CombatEventKind.UnitDefeated,
                                    attackerSide: TeamSide.Enemy,
                                    attackerId: BossUnitId,
                                    attackerSlot: _currentBoss.SlotIndex,
                                    targetSide: TeamSide.Player,
                                    targetId: playerUnit.InstanceId,
                                    targetSlot: playerUnit.SlotIndex,
                                    rawAmount: tickDamage,
                                    finalAmount: actual,
                                    remainingHp: 0,
                                    maxHp: playerUnit.MaxHp,
                                    triggerTags: new[] { "过载" },
                                    overloadStacks: stacks));
                            }
                        }
                    }
                }

                return pipeline.RunToEnd();
            }
            finally
            {
                pipeline.ActionExecuted -= onActionExecuted;
                if (_bossPhaseController != null)
                {
                    _bossPhaseController.PhaseChanged -= onPhaseChanged;
                }

                if (roomRuleDispatcher != null && roomRuleHookBus != null)
                {
                    roomRuleDispatcher.UnregisterAll(roomRuleHookBus);
                }

                pipeline.SetEffectHookBus(null);
            }
        }

        private IEnumerator PlayBattleRoutine(
            BattleResult result,
            int playerSpeedSum,
            int enemySpeedSum,
            Dictionary<(TeamSide, int), int> unitSpeedByKey,
            List<CombatTurnQueueView.QueueUnitEntry> alivePlayerQueue,
            List<CombatTurnQueueView.QueueUnitEntry> aliveEnemyQueue)
        {
            int stageIndex = GetCurrentEncounterStageIndex();
            _displayedBossPhase = _currentBoss != null ? (BossPhase?)BossPhase.Phase1 : null;
            _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
            _displayedAliveEnemyCount = aliveEnemyQueue != null ? aliveEnemyQueue.Count : CountAliveUnits(_enemyUnits);
            _displayedOverloadStacks = 0;

            // T40: 战前先将 Round 0（OnBattleStart）的 HP 上限/护盾快照同步到 UI 血条，确保【生命提升-50】等开战强化在首回合前即刻可见
            IReadOnlyList<BattleCombatEvent> events = result.CombatEvents;
            for (int preIndex = 0; preIndex < events.Count; preIndex++)
            {
                BattleCombatEvent preEvent = events[preIndex];
                if (preEvent.RoundIndex > 0)
                {
                    break;
                }

                if (preEvent.EventKind == CombatEventKind.BuffTriggered
                    && (preEvent.MaxHp > 0 || preEvent.ShieldAmount > 0))
                {
                    UnitSlotView preSlot = mainBattleView.GetMainSlotView(preEvent.TargetSide, preEvent.TargetSlot);
                    if (preSlot != null)
                    {
                        int maxHp = preEvent.MaxHp > 0 ? preEvent.MaxHp : preSlot.DisplayMaxHp;
                        int hp = preEvent.MaxHp > 0 ? preEvent.RemainingHp : preSlot.DisplayHp;
                        bool alive = preEvent.MaxHp > 0 ? preEvent.RemainingHp > 0 : preSlot.DisplayAlive;
                        preSlot.ApplyReplaySnapshot(hp, maxHp, alive, preEvent.ShieldAmount, preEvent.ShieldMax);
                    }
                }
            }

            mainBattleView.SetFeedbackEnabled(_combatFeedbackEnabled);
            mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
            mainBattleView.UpdateSpeedAndFirstMover(playerSpeedSum, enemySpeedSum);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                stageIndex,
                _displayedBossPhase,
                _displayedBossDeathReviveStacks,
                _displayedAliveEnemyCount,
                _lastEffectiveCombatRoomRules));
            mainBattleView.UpdateCombatTurnQueue(0, result.FirstMover, alivePlayerQueue, aliveEnemyQueue);
            mainBattleView.SetBattleToast(result.FirstMover == TeamSide.Player
                ? "战斗开始！我方速度占优，获得先手！"
                : "战斗开始！敌方速度占优，敌方先手！");

            if (!_skipRequested)
            {
                yield return WaitForPlaybackOrSkip(actionIntervalDuration);
            }

            for (int i = 0; i < events.Count; i++)
            {
                BattleCombatEvent e = events[i];
                mainBattleView.AppendBattleLogEvent(e);

                if (_skipRequested)
                {
                    continue;
                }

                mainBattleView.SetFeedbackSpeedMultiplier(BattleSpeedMultiplier);
                mainBattleView.UpdateHeaderStatus(stageIndex, e.RoundIndex, _displayedBossPhase);

                switch (e.EventKind)
                {
                    case CombatEventKind.Heal:
                    {
                        UnitSlotView targetSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        if (targetSlot != null)
                        {
                            string tag = e.TriggerTags.Count > 0 ? e.TriggerTags[0] : "续航";
                            targetSlot.PlayHealFeedback(e.FinalAmount, e.RemainingHp, tag, e.ShieldAmount, e.ShieldMax);
                            if (e.HasElementStateSnapshot)
                            {
                                targetSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                targetSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }
                        }

                        yield return WaitForPlaybackOrSkip(actionHighlightDuration * 0.8f);
                        break;
                    }

                    case CombatEventKind.Attack:
                    case CombatEventKind.ZeroDamage:
                    {
                        UnitSlotView actorSlot = mainBattleView.GetMainSlotView(e.AttackerSide, e.AttackerSlot);
                        UnitSlotView targetSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        bool isReactionSecondaryHit = e.IsReactionSecondary && e.ReactionType != ElementReactionType.None;

                        mainBattleView.ClearAllActingHighlights();
                        mainBattleView.UpdateCombatTurnQueue(
                            e.RoundIndex,
                            e.FirstMover,
                            alivePlayerQueue,
                            aliveEnemyQueue,
                            e.AttackerSide,
                            e.AttackerSlot);

                        if (actorSlot != null && !isReactionSecondaryHit)
                        {
                            actorSlot.SetActingHighlight(true);
                        }

                        if (targetSlot != null)
                        {
                            targetSlot.SetTargetHighlight(true);
                        }

                        if (!_skipRequested && !isReactionSecondaryHit)
                        {
                            SfxId? castSfx = ResolveAttackCastSfx(e);
                            if (castSfx.HasValue)
                            {
                                EnsureSfxController()?.Play(castSfx.Value);
                            }
                        }

                        if (isReactionSecondaryHit)
                        {
                            // 扩散/超载/感电等反应副目标溅射不再重飞普通攻击箭头，仅留紧凑波纹传导拍点
                            yield return WaitForPlaybackOrSkip(0.10f);
                        }
                        else if (!_skipRequested
                            && actorSlot != null
                            && targetSlot != null
                            && !ReferenceEquals(actorSlot, targetSlot))
                        {
                            AttackTrajectoryVfx trajectoryVfx = EnsureAttackTrajectoryVfx();
                            if (trajectoryVfx != null)
                            {
                                AttackTrajectoryStyle trajectoryStyle = ResolveAttackTrajectoryStyle(e);
                                Transform overlayHost = mainBattleView != null ? mainBattleView.transform : transform;
                                yield return trajectoryVfx.PlayTrajectoryRoutine(
                                    actorSlot,
                                    targetSlot,
                                    trajectoryStyle,
                                    overlayHost,
                                    () => BattleSpeedMultiplier,
                                    () => _skipRequested);
                            }
                            else
                            {
                                yield return WaitForPlaybackOrSkip(actionHighlightDuration);
                            }
                        }
                        else
                        {
                            yield return WaitForPlaybackOrSkip(actionHighlightDuration);
                        }

                        if (!_skipRequested && targetSlot != null)
                        {
                            if (e.MaxHp > 0 && targetSlot.DisplayMaxHp != e.MaxHp)
                            {
                                targetSlot.ApplyReplaySnapshot(
                                    targetSlot.DisplayHp,
                                    e.MaxHp,
                                    targetSlot.DisplayAlive,
                                    targetSlot.DisplayShield,
                                    targetSlot.DisplayMaxShield);
                            }

                            bool isBossPhaseDodge = e.EventKind == CombatEventKind.ZeroDamage
                                && (_bossPhaseController == null || _bossPhaseController.TransitionMode == BossPhaseTransitionMode.HpRatio)
                                && _displayedBossPhase == BossPhase.Phase2
                                && e.TargetSide == TeamSide.Enemy
                                && _currentBoss != null
                                && e.TargetSlot == _currentBoss.SlotIndex
                                && e.RoundIndex % 2 == 0;

                            ResolveAttackFloatingFeedback(
                                e,
                                isBossPhaseDodge,
                                out string primaryLabel,
                                out FloatingFeedbackKind primaryKind,
                                out string secondaryShieldLabel);

                            bool isHeavyImpact = !isBossPhaseDodge
                                && !isReactionSecondaryHit
                                && (e.FinalAmount > 0 || e.ShieldAbsorbed > 0)
                                && (e.IsCrit || e.IsPierced || e.IsUltimate);

                            targetSlot.PlayHitFeedback(
                                e.FinalAmount,
                                e.RemainingHp,
                                e.RemainingHp <= 0,
                                primaryLabel,
                                primaryKind,
                                e.ShieldAmount,
                                e.ShieldMax,
                                e.ShieldAbsorbed,
                                isHeavyImpact);

                            if (e.HasElementStateSnapshot)
                            {
                                targetSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                targetSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }

                            if (HasEventTag(e, "集中转移") && actorSlot != null && targetSlot != null)
                            {
                                Transform statusHost = mainBattleView != null ? mainBattleView.transform : transform;
                                EnsureStatusEffectVfx()?.PlayFocusRedirectBeam(
                                    actorSlot,
                                    targetSlot,
                                    statusHost,
                                    () => BattleSpeedMultiplier,
                                    () => _skipRequested);
                            }

                            if (!string.IsNullOrEmpty(secondaryShieldLabel))
                            {
                                targetSlot.PlayCategorizedFloatingText(secondaryShieldLabel, FloatingFeedbackKind.ShieldAbsorb);
                            }

                            if (e.ReactionType != ElementReactionType.None)
                            {
                                ElementReactionVfx reactionVfx = EnsureElementReactionVfx();
                                Transform reactionHost = mainBattleView != null ? mainBattleView.transform : transform;

                                if (isReactionSecondaryHit)
                                {
                                    // 受扩散/超载/感电等波及的副目标槽位直接播放精简反应波纹
                                    reactionVfx?.PlaySecondaryRipple(
                                        targetSlot,
                                        e.ReactionType,
                                        reactionHost,
                                        () => BattleSpeedMultiplier,
                                        () => _skipRequested);
                                }
                                else
                                {
                                    targetSlot.PlayCategorizedFloatingText(
                                        ElementReactionTypeUtility.FormatDisplayName(e.ReactionType),
                                        FloatingFeedbackKind.BuffTag);

                                    reactionVfx?.PlayReaction(
                                        targetSlot,
                                        e.ReactionType,
                                        reactionHost,
                                        () => BattleSpeedMultiplier,
                                        () => _skipRequested);

                                    ReactionVfxSpec reactionSpec = ElementReactionVfx.GetStyleSpec(e.ReactionType);
                                    if (reactionSpec.HasBoardShake && !isHeavyImpact && mainBattleView != null)
                                    {
                                        mainBattleView.PlayBoardShake(
                                            reactionSpec.BoardShakeAmplitude,
                                            reactionSpec.BoardShakeDuration);
                                    }
                                }
                            }

                            SfxController sfx = EnsureSfxController();
                            if (sfx != null)
                            {
                                if (!isBossPhaseDodge)
                                {
                                    sfx.PlayHitSfx(e.IsCrit, e.IsPierced, e.IsBlocked);
                                }

                                if (e.ShieldAbsorbed > 0 && e.ShieldAmount <= 0)
                                {
                                    sfx.Play(SfxId.ShieldBreak);
                                }

                                if (!e.IsReactionSecondary && e.ReactionType != ElementReactionType.None)
                                {
                                    sfx.Play(SfxId.ElementReaction);
                                }

                                if (HasFreqGainTag(e))
                                {
                                    sfx.Play(SfxId.FreqGain, 0.85f);
                                }
                            }

                            if (isHeavyImpact)
                            {
                                float shakeAmp = e.IsUltimate ? 9f : (e.IsCrit ? 8f : 7f);
                                float shakeDur = e.IsUltimate ? 0.20f : 0.17f;
                                mainBattleView.PlayBoardShake(shakeAmp, shakeDur);
                            }
                        }

                        float effectiveInterval = Mathf.Abs(actionIntervalDuration - 0.25f) < 0.001f
                            ? 0.46f
                            : actionIntervalDuration;
                        if (isReactionSecondaryHit)
                        {
                            effectiveInterval = Mathf.Min(effectiveInterval, 0.22f);
                        }
                        else if (e.ReactionType != ElementReactionType.None)
                        {
                            effectiveInterval = Mathf.Min(effectiveInterval, 0.26f);
                        }

                        yield return WaitForPlaybackOrSkip(effectiveInterval);

                        if (actorSlot != null)
                        {
                            actorSlot.SetActingHighlight(false);
                        }

                        if (targetSlot != null)
                        {
                            targetSlot.SetTargetHighlight(false);
                        }
                        break;
                    }

                    case CombatEventKind.BuffTriggered:
                    {
                        UnitSlotView slot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        if (slot != null)
                        {
                            if (e.MaxHp > 0 || e.ShieldAmount > 0 || e.ShieldAbsorbed > 0)
                            {
                                int maxHp = e.MaxHp > 0 ? e.MaxHp : slot.DisplayMaxHp;
                                int hp = e.MaxHp > 0 ? e.RemainingHp : slot.DisplayHp;
                                bool alive = e.MaxHp > 0 ? e.RemainingHp > 0 : slot.DisplayAlive;
                                slot.ApplyReplaySnapshot(hp, maxHp, alive, e.ShieldAmount, e.ShieldMax);
                            }

                            if (e.HasElementStateSnapshot)
                            {
                                slot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                slot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }

                            PlayStatusBuffTriggeredVfx(e, slot);

                            if (!string.IsNullOrEmpty(e.DetailText))
                            {
                                slot.PlayCategorizedFloatingText(e.DetailText, FloatingFeedbackKind.BuffTag);
                            }
                        }

                        SfxId? buffSfx = ResolveBuffTriggeredSfx(e);
                        if (buffSfx.HasValue)
                        {
                            EnsureSfxController()?.Play(buffSfx.Value);
                        }

                        break;
                    }

                    case CombatEventKind.BossPhaseChanged:
                    {
                        _displayedBossPhase = (BossPhase)e.FinalAmount;
                        _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
                        mainBattleView.UpdateHeaderStatus(stageIndex, e.RoundIndex, _displayedBossPhase);
                        mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                            stageIndex,
                            _displayedBossPhase,
                            _displayedBossDeathReviveStacks,
                            _displayedAliveEnemyCount,
                            _lastEffectiveCombatRoomRules));
                        mainBattleView.SetBattleToast(e.DetailText);
                        mainBattleView.PlayBoardShake(9.5f, 0.22f);

                        if (_currentBoss != null)
                        {
                            UnitSlotView bossSlot = mainBattleView.GetMainSlotView(TeamSide.Enemy, _currentBoss.SlotIndex);
                            if (bossSlot != null)
                            {
                                if (e.MaxHp > 0)
                                {
                                    bossSlot.ApplyReplaySnapshot(e.RemainingHp, e.MaxHp, e.RemainingHp > 0, e.ShieldAmount, e.ShieldMax);
                                }

                                if (e.HasElementStateSnapshot)
                                {
                                    bossSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                    bossSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                                }

                                bossSlot.PlayCategorizedFloatingText($"Boss {_displayedBossPhase}", FloatingFeedbackKind.BossPhaseOrOverload);
                            }
                        }

                        yield return WaitForPlaybackOrSkip(phaseToastDuration);
                        break;
                    }

                    case CombatEventKind.OverloadTick:
                    {
                        if (_displayedOverloadStacks != e.OverloadStacks)
                        {
                            _displayedOverloadStacks = e.OverloadStacks;
                            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                                stageIndex,
                                _displayedBossPhase,
                                _displayedBossDeathReviveStacks,
                                _displayedAliveEnemyCount,
                                _lastEffectiveCombatRoomRules));
                            mainBattleView.SetBattleToast($"Boss【过载】第 {_displayedOverloadStacks} 层触发，对我方全体造成跳伤！");
                        }

                        UnitSlotView targetSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        if (targetSlot != null)
                        {
                            bool fullyAbsorbed = e.ShieldAbsorbed > 0 && e.FinalAmount <= 0;
                            string overloadLabel = fullyAbsorbed
                                ? $"护盾吸收 -{e.ShieldAbsorbed}"
                                : $"过载 x{e.OverloadStacks} -{e.FinalAmount}";
                            FloatingFeedbackKind overloadKind = fullyAbsorbed
                                ? FloatingFeedbackKind.ShieldAbsorb
                                : FloatingFeedbackKind.BossPhaseOrOverload;

                            targetSlot.PlayHitFeedback(
                                e.FinalAmount,
                                e.RemainingHp,
                                e.RemainingHp <= 0,
                                overloadLabel,
                                overloadKind,
                                e.ShieldAmount,
                                e.ShieldMax,
                                e.ShieldAbsorbed);

                            if (e.HasElementStateSnapshot)
                            {
                                targetSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                targetSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }

                            if (!fullyAbsorbed && e.ShieldAbsorbed > 0)
                            {
                                targetSlot.PlayCategorizedFloatingText($"护盾 -{e.ShieldAbsorbed}", FloatingFeedbackKind.ShieldAbsorb);
                            }

                            SfxController overloadSfx = EnsureSfxController();
                            if (overloadSfx != null)
                            {
                                if (e.ShieldAbsorbed > 0 && e.ShieldAmount <= 0)
                                {
                                    overloadSfx.Play(SfxId.ShieldBreak);
                                }
                                else
                                {
                                    overloadSfx.Play(SfxId.HitNormal, 0.75f);
                                }
                            }
                        }

                        yield return WaitForPlaybackOrSkip(actionHighlightDuration * 0.6f);
                        break;
                    }

                    case CombatEventKind.UnitDefeated:
                    {
                        EnsureSfxController()?.Play(SfxId.UnitDefeat);

                        UnitSlotView defeatedSlot = mainBattleView.GetMainSlotView(e.TargetSide, e.TargetSlot);
                        if (defeatedSlot != null)
                        {
                            int maxHp = e.MaxHp > 0 ? e.MaxHp : defeatedSlot.DisplayMaxHp;
                            defeatedSlot.ApplyReplaySnapshot(0, maxHp, false, 0, 0);
                            if (e.HasElementStateSnapshot)
                            {
                                defeatedSlot.ApplyReplayElementState(e.TargetAttachedElement, e.TargetIsFrozen);
                                defeatedSlot.ApplyReplayStatusState(e.TargetIsFocused, e.TargetIsShackled, e.TargetIsStealthed, e.TargetIsBurning);
                            }
                        }

                        RemoveFromQueue(e.TargetSide == TeamSide.Player ? alivePlayerQueue : aliveEnemyQueue, e.TargetSlot);
                        if (e.TargetSide == TeamSide.Enemy)
                        {
                            _displayedAliveEnemyCount = aliveEnemyQueue.Count;
                            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                                stageIndex,
                                _displayedBossPhase,
                                _displayedBossDeathReviveStacks,
                                _displayedAliveEnemyCount,
                                _lastEffectiveCombatRoomRules));
                        }
                        if (unitSpeedByKey.TryGetValue((e.TargetSide, e.TargetSlot), out int lostSpeed))
                        {
                            unitSpeedByKey.Remove((e.TargetSide, e.TargetSlot));
                            if (e.TargetSide == TeamSide.Player)
                            {
                                playerSpeedSum = Mathf.Max(0, playerSpeedSum - lostSpeed);
                            }
                            else
                            {
                                enemySpeedSum = Mathf.Max(0, enemySpeedSum - lostSpeed);
                            }

                            mainBattleView.UpdateSpeedAndFirstMover(playerSpeedSum, enemySpeedSum);
                        }

                        mainBattleView.UpdateCombatTurnQueue(
                            e.RoundIndex,
                            e.FirstMover,
                            alivePlayerQueue,
                            aliveEnemyQueue);
                        break;
                    }
                }
            }

            // 同步所有单位最终状态并彻底复位全部战斗表现反馈（兼容跳过按钮）
            SyncAllSlotsToFinalState();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            if (_skipRequested)
            {
                sfxController?.ClearAll();
            }
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.SetBattleReplayMode(false);
            mainBattleView.SetCombatHudVisible(false);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);

            _playbackRoutine = null;
            _isBattlePlaying = false;
            _skipRequested = false;

            HandleBattlePlaybackFinished(result);
        }

        private void SyncAllSlotsToFinalState()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase u = _playerUnits[i];
                UnitSlotView slot = mainBattleView.GetMainSlotView(TeamSide.Player, u.SlotIndex);
                slot?.SyncFromBoundUnit();
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase u = _enemyUnits[i];
                UnitSlotView slot = mainBattleView.GetMainSlotView(TeamSide.Enemy, u.SlotIndex);
                slot?.SyncFromBoundUnit();
            }
        }

        private void HandleBattlePlaybackFinished(BattleResult result)
        {
            mainBattleView.SetBattleToast(string.Empty);

            if (_isStepChoiceMode)
            {
                if (result.Outcome == BattleOutcome.PlayerWin)
                {
                    if (_activeMapBattleContext != null && _activeMapBattleContext.IsBoss)
                    {
                        RelicDefinition bossRelic = ResolveAndGrantBossVictoryReward();
                        string relicLine = bossRelic != null
                            ? $"\n获得 Boss 遗物：{bossRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossRelic.Rarity)}（已持有 {OwnedRelics.Count} 件）"
                            : $"\n已持有遗物：{OwnedRelics.Count} 件";

                        _runStepController?.CompleteCurrentNode();
                        _activeMapNode = null;
                        _activeMapBattleContext = null;
                        _pendingNextStageAfterResultModal = false;
                        mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                        mainBattleView.SetPrimaryButtonsInteractable(false, false);
                        SwitchActivePage(SessionPageType.Result);
                        PlayResultStinger(true);
                        mainBattleView.ShowResultModal(
                            true,
                            $"已击破【九重齿轮主脑】并完成全部 {_runStepController?.TotalLayers ?? NextNodeChoiceConfig.DefaultTotalLayers} 层星阵闯关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}{relicLine}",
                            "重新开始");
                        return;
                    }

                    _pendingNextStageAfterResultModal = true;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    string stepTypeLabel = _activeMapNode != null
                        ? IndependentPageUiHelper.FormatNodeDisplayName(_activeMapNode.NodeType)
                        : "普通战斗";
                    int layerNum = _activeMapNode != null ? _activeMapNode.LayerIndex + 1 : 1;
                    int totalLayers = _runStepController != null ? _runStepController.TotalLayers : NextNodeChoiceConfig.DefaultTotalLayers;
                    SwitchActivePage(SessionPageType.Result);
                    PlayResultStinger(true);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已通过第 {layerNum} / {totalLayers} 层（{stepTypeLabel}）。\n点击“下一关”前往独立奖励页领取强化。",
                        "下一关");
                    return;
                }

                _pendingNextStageAfterResultModal = false;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                SwitchActivePage(SessionPageType.Result);
                PlayResultStinger(false);
                mainBattleView.ShowResultModal(
                    false,
                    $"在节点 {_activeMapNode?.NodeId ?? string.Empty} 战败。\n点击“重新开始”再次挑战，或返回主界面。",
                    "重新开始");
                return;
            }

            if (_isNodeMapMode)
            {
                if (result.Outcome == BattleOutcome.PlayerWin)
                {
                    if (_activeMapBattleContext != null && _activeMapBattleContext.IsBoss)
                    {
                        RelicDefinition bossRelic = ResolveAndGrantBossVictoryReward();
                        string relicLine = bossRelic != null
                            ? $"\n获得 Boss 遗物：{bossRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossRelic.Rarity)}（已持有 {OwnedRelics.Count} 件）"
                            : $"\n已持有遗物：{OwnedRelics.Count} 件";

                        _runMapController?.CompleteCurrentNode();
                        _activeMapNode = null;
                        _activeMapBattleContext = null;
                        _pendingNextStageAfterResultModal = false;
                        mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                        mainBattleView.SetPrimaryButtonsInteractable(false, false);
                        PlayResultStinger(true);
                        mainBattleView.ShowResultModal(
                            true,
                            $"已击破【九重齿轮主脑】并完成本次航图闯关！\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}{relicLine}",
                            "重新开始");
                        return;
                    }

                    _pendingNextStageAfterResultModal = true;
                    mainBattleView.SetPrimaryButtonsInteractable(false, false);
                    string nodeTypeLabel = _activeMapNode != null
                        ? NodeMapPageView.FormatNodeTypeLabel(_activeMapNode.NodeType)
                        : "战斗";
                    PlayResultStinger(true);
                    mainBattleView.ShowResultModal(
                        true,
                        $"已通过节点 {_activeMapNode?.NodeId ?? string.Empty}（{nodeTypeLabel}）。\n点击“下一关”领取节点奖励并返回航图。",
                        "下一关");
                    return;
                }

                _pendingNextStageAfterResultModal = false;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                PlayResultStinger(false);
                mainBattleView.ShowResultModal(
                    false,
                    $"在节点 {_activeMapNode?.NodeId ?? string.Empty} 战败。\n点击“重新开始”再次挑战，或返回主界面。",
                    "重新开始");
                return;
            }

            int stageIndex = _stageManager.CurrentStageIndex;

            if (result.Outcome == BattleOutcome.PlayerWin && stageIndex < _config.TotalStages)
            {
                _pendingNextStageAfterResultModal = true;
                mainBattleView.SetPrimaryButtonsInteractable(false, false);
                PlayResultStinger(true);
                mainBattleView.ShowResultModal(
                    true,
                    $"已通过第 {stageIndex} 关。\n点击“下一关”选择 1 项永久 Buff。",
                    "下一关");
                return;
            }

            _stageManager.AdvanceAfterBattle(result.Outcome);
        }

        private void PrepareMapCombatEncounter(MapBattleLaunchContext context)
        {
            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _selectedRosterUnitId = null;
            _displayedOverloadStacks = 0;

            _playerFormationStorage.UnlockFormation();

            RebuildPlayerUnitsFromFormation();
            BuildEnemyUnitsForEncounter(context.EncounterStageIndex, context.IsElite);
            _displayedBossPhase = _bossPhaseController != null ? (BossPhase?)_bossPhaseController.CurrentPhase : null;
            _displayedBossDeathReviveStacks = ResolveRemainingDeathReviveStacks(_displayedBossPhase);
            _displayedAliveEnemyCount = CountAliveUnits(_enemyUnits);

            if (mainBattleView == null)
            {
                return;
            }

            mainBattleView.SetBattleReplayMode(false);
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            mainBattleView.ResetAllCombatFeedback();
            mainBattleView.SetCombatHudVisible(false);
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.ClearAllActingHighlights();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.RenderBoard(TeamSide.Enemy, _enemyUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.UpdateEnemyBuffBar(BuildEnemyStatusList(
                context.EncounterStageIndex,
                _displayedBossPhase,
                _displayedBossDeathReviveStacks,
                _displayedAliveEnemyCount,
                ResolveEffectiveCombatRoomRules(context.EncounterStageIndex)));
            mainBattleView.UpdateHeaderStatus(context.EncounterStageIndex, 0, _displayedBossPhase);
            mainBattleView.SetBattleToast(_playerUnits.Count > 0
                ? $"> 节点 {context.NodeId}（{NodeMapPageView.FormatNodeTypeLabel(context.NodeType)}，Seed: {context.BattleSeed}）备战中"
                : $"> 节点 {context.NodeId}（{NodeMapPageView.FormatNodeTypeLabel(context.NodeType)}）备战中：{EmptyFormationPromptText}");
            RefreshPrimaryButtonsState();
        }

        private void CompleteActiveCombatNodeAndReturnToMap()
        {
            CompleteActiveCombatRoomIfPending(victory: true);
            ClearActiveRoomState();
            _runMapController?.CompleteCurrentNode();
            _activeMapNode = null;
            _activeMapBattleContext = null;

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearAllActingHighlights();
            SetMainPageRootVisibleForMap(false);

            if (nodeMapPageView != null && _runMapController != null)
            {
                nodeMapPageView.RenderMap(_runMapController);
                nodeMapPageView.SetVisible(true);
            }
        }

        private void BuildEnemyUnitsForEncounter(int stageIndex, bool isElite)
        {
            if (!isElite || stageIndex >= 3)
            {
                BuildEnemyUnitsForStage(stageIndex);
                return;
            }

            CleanupUnitList(_enemyUnits);
            _currentBoss = null;
            _bossPhaseController = null;

            // 精英节点基于第 2 关敌军编组进行小幅精英数值强化（保持角色档案 ID 完整映射）
            _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S2_重甲卫士A", 200, 24, 16, 9));
            _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, _random, "S2_重甲卫士B", 200, 24, 16, 9));
            _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 5, _random, "S2_裂隙炮手", 132, 37, 9, 14));
            _enemyUnits.Add(new CharacterBase(RoleType.Speedster, TeamSide.Enemy, 8, _random, "S2_脉冲斥候", 115, 28, 8, 21));
        }

        private int GetCurrentEncounterStageIndex()
        {
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapBattleContext != null)
            {
                return _activeMapBattleContext.EncounterStageIndex;
            }

            return _stageManager != null && _stageManager.CurrentStageIndex > 0
                ? _stageManager.CurrentStageIndex
                : 1;
        }

        private void BindNodeMapViewEvents()
        {
            if (nodeMapPageView == null || _nodeMapEventsBound)
            {
                return;
            }

            nodeMapPageView.NodeSelected += HandleMapNodeSelected;
            nodeMapPageView.PlaceholderContinueRequested += HandleMapPlaceholderContinueRequested;
            nodeMapPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            nodeMapPageView.SettingsRequested += HandleSettingsRequested;
            _nodeMapEventsBound = true;
        }

        private void UnbindNodeMapViewEvents()
        {
            if (nodeMapPageView == null || !_nodeMapEventsBound)
            {
                return;
            }

            nodeMapPageView.NodeSelected -= HandleMapNodeSelected;
            nodeMapPageView.PlaceholderContinueRequested -= HandleMapPlaceholderContinueRequested;
            nodeMapPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            nodeMapPageView.SettingsRequested -= HandleSettingsRequested;
            _nodeMapEventsBound = false;
        }

        private void HandleMapNodeSelected(string nodeId)
        {
            TrySelectMapNode(nodeId);
        }

        private void HandleMapPlaceholderContinueRequested()
        {
            CompleteActivePlaceholderNode();
        }

        private void SetMainPageRootVisibleForMap(bool visible)
        {
            if (mainPageRoot == null)
            {
                return;
            }

            if (!visible && nodeMapPageView != null && nodeMapPageView.transform.IsChildOf(mainPageRoot.transform))
            {
                return;
            }

            mainPageRoot.SetActive(visible);
        }

        private MapNodeType GetCurrentRewardNodeType()
        {
            return (_isNodeMapMode || _isStepChoiceMode) && _activeMapNode != null
                ? _activeMapNode.NodeType
                : MapNodeType.Battle;
        }

        private void EnsureIndependentPagesIfNeeded()
        {
            Transform parent = ResolveIndependentPageParent();
            TMP_Text fontSource = mainBattleView != null ? mainBattleView.FontSourceText : null;

            if (nextNodeChoicePageView == null)
            {
                nextNodeChoicePageView = CreateRuntimePage<NextNodeChoicePageView>("NextNodeChoicePage_Runtime", parent, fontSource);
            }
            else
            {
                nextNodeChoicePageView.SetFontSource(fontSource);
                nextNodeChoicePageView.InitializeIfNeeded();
            }

            if (rewardPageView == null)
            {
                rewardPageView = CreateRuntimePage<RewardPageView>("RewardPage_Runtime", parent, fontSource);
            }
            else
            {
                rewardPageView.SetFontSource(fontSource);
                rewardPageView.InitializeIfNeeded();
            }

            if (eventPageView == null)
            {
                eventPageView = CreateRuntimePage<EventPageView>("EventPage_Runtime", parent, fontSource);
            }
            else
            {
                eventPageView.SetFontSource(fontSource);
                eventPageView.InitializeIfNeeded();
            }

            if (shopPageView == null)
            {
                shopPageView = CreateRuntimePage<ShopPageView>("ShopPage_Runtime", parent, fontSource);
            }
            else
            {
                shopPageView.SetFontSource(fontSource);
                shopPageView.InitializeIfNeeded();
            }

            if (restPageView == null)
            {
                restPageView = CreateRuntimePage<RestPageView>("RestPage_Runtime", parent, fontSource);
            }
            else
            {
                restPageView.SetFontSource(fontSource);
                restPageView.InitializeIfNeeded();
            }

            BindIndependentPageEvents();
            AttachUiButtonSfxToAllViews();
        }

        private T CreateRuntimePage<T>(string objectName, Transform parent, TMP_Text fontSource) where T : MonoBehaviour
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(parent, false);

            // 若与 SettingsPanel 同级，则把独立页面放在 SettingsPanel 之前，确保设置弹窗始终盖在最顶层
            if (settingsPanelView != null && settingsPanelView.transform.parent == parent)
            {
                go.transform.SetSiblingIndex(settingsPanelView.transform.GetSiblingIndex());
            }

            // 先保持 inactive 再 AddComponent，确保先注入中文字体源再执行 InitializeIfNeeded 构建 TMP_Text，
            // 彻底避免 Awake 早于 SetFontSource 导致 FooterStatusText 等节点使用 LiberationSans SDF 报缺字黄字。
            T view = go.AddComponent<T>();
            if (view is NextNodeChoicePageView choiceView)
            {
                choiceView.SetFontSource(fontSource);
                choiceView.InitializeIfNeeded();
            }
            else if (view is RewardPageView rewardView)
            {
                rewardView.SetFontSource(fontSource);
                rewardView.InitializeIfNeeded();
            }
            else if (view is EventPageView eventView)
            {
                eventView.SetFontSource(fontSource);
                eventView.InitializeIfNeeded();
            }
            else if (view is ShopPageView shopView)
            {
                shopView.SetFontSource(fontSource);
                shopView.InitializeIfNeeded();
            }
            else if (view is RestPageView restView)
            {
                restView.SetFontSource(fontSource);
                restView.InitializeIfNeeded();
            }

            return view;
        }

        private Transform ResolveIndependentPageParent()
        {
            if (mainPageRoot != null && mainPageRoot.transform.parent != null)
            {
                return mainPageRoot.transform.parent;
            }

            if (startPageView != null && startPageView.transform.parent != null)
            {
                return startPageView.transform.parent;
            }

            if (nodeMapPageView != null && nodeMapPageView.transform.parent != null)
            {
                return nodeMapPageView.transform.parent;
            }

            Canvas canvas = mainBattleView != null ? mainBattleView.GetComponentInParent<Canvas>() : GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                return canvas.transform;
            }

            return transform;
        }

        private void HideAllIndependentPages()
        {
            nextNodeChoicePageView?.SetVisible(false);
            rewardPageView?.SetVisible(false);
            eventPageView?.SetVisible(false);
            shopPageView?.SetVisible(false);
            restPageView?.SetVisible(false);
        }

        private void RenderCurrentStepChoicesPage()
        {
            if (_runStepController == null || nextNodeChoicePageView == null)
            {
                return;
            }

            int layerNumber = Mathf.Clamp(_runStepController.NextLayerIndex + 1, 1, _runStepController.TotalLayers);
            nextNodeChoicePageView.RenderChoices(
                layerNumber,
                _runStepController.TotalLayers,
                _runStepController.CurrentChoices);
        }

        private void OpenIndependentRewardPage(
            MapNodeType rewardTier,
            int layerNumber,
            int totalLayers,
            string pageTitle,
            MapNodeData sourceNode)
        {
            EnsureIndependentPagesIfNeeded();
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null)
            {
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                    rewardTier,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds());
            }
            else
            {
                int choiceCount = _activeRewardRoomAdapter != null && _activeRewardRoomAdapter.BuffChoiceCount > 0
                    ? _activeRewardRoomAdapter.BuffChoiceCount
                    : 3;
                _pendingRewardBundle = new NodeRewardBundle(rewardTier, _buffSystem.RollChoices(choiceCount));
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);

            if (_activeRewardRoomAdapter != null)
            {
                IReadOnlyList<string> roomIntroLines = _activeRewardRoomAdapter.ExtractIntroDialogueLines();
                string effectiveRoomTitle = !string.IsNullOrWhiteSpace(_activeRewardRoomAdapter.RoomTitle)
                    ? _activeRewardRoomAdapter.RoomTitle
                    : pageTitle;

                rewardPageView?.RenderRewards(
                    layerNumber,
                    totalLayers,
                    effectiveRoomTitle,
                    _pendingRewardBundle.BuffChoices,
                    _buffSystem.GetStackCount,
                    addedRelic ? grantedRelic : null,
                    introDialogue: null);

                if (roomIntroLines.Count > 0)
                {
                    rewardPageView?.ShowIntroDialogueBeforeRewards(effectiveRoomTitle, roomIntroLines);
                }
            }
            else
            {
                string introDialogue = rewardTier == MapNodeType.Reward
                    ? "检测到残存信标补给信号……恒星钟盘已锁定漂浮于星轨间的星尘与祝福核心。"
                    : "敌方阵列已瓦解，恒星钟盘正在回收逸散的星尘与战术祝福……";

                rewardPageView?.RenderRewards(
                    layerNumber,
                    totalLayers,
                    pageTitle,
                    _pendingRewardBundle.BuffChoices,
                    _buffSystem.GetStackCount,
                    addedRelic ? grantedRelic : null,
                    introDialogue: introDialogue);
            }

            SwitchActivePage(SessionPageType.Reward);

            if (sourceNode != null && sourceNode.NodeType == MapNodeType.Reward)
            {
                MapRewardNodeEntered?.Invoke(sourceNode, _pendingRewardBundle);
            }
        }

        private void BindIndependentPageEvents()
        {
            BindNextNodeChoiceEvents();
            BindRewardPageEvents();
            BindEventPageEvents();
            BindShopPageEvents();
            BindRestPageEvents();
        }

        private void UnbindIndependentPageEvents()
        {
            UnbindNextNodeChoiceEvents();
            UnbindRewardPageEvents();
            UnbindEventPageEvents();
            UnbindShopPageEvents();
            UnbindRestPageEvents();
        }

        private void BindNextNodeChoiceEvents()
        {
            if (nextNodeChoicePageView == null || _nextNodeChoiceEventsBound)
            {
                return;
            }

            nextNodeChoicePageView.ChoiceSelected += HandleNextNodeChoiceSelected;
            nextNodeChoicePageView.SettingsRequested += HandleSettingsRequested;
            nextNodeChoicePageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _nextNodeChoiceEventsBound = true;
        }

        private void UnbindNextNodeChoiceEvents()
        {
            if (nextNodeChoicePageView == null || !_nextNodeChoiceEventsBound)
            {
                return;
            }

            nextNodeChoicePageView.ChoiceSelected -= HandleNextNodeChoiceSelected;
            nextNodeChoicePageView.SettingsRequested -= HandleSettingsRequested;
            nextNodeChoicePageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _nextNodeChoiceEventsBound = false;
        }

        private void BindRewardPageEvents()
        {
            if (rewardPageView == null || _rewardPageEventsBound)
            {
                return;
            }

            rewardPageView.BuffSelected += HandleBuffChoiceSelected;
            rewardPageView.SkipRequested += HandleSkipBuffRequested;
            rewardPageView.SettingsRequested += HandleSettingsRequested;
            rewardPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _rewardPageEventsBound = true;
        }

        private void UnbindRewardPageEvents()
        {
            if (rewardPageView == null || !_rewardPageEventsBound)
            {
                return;
            }

            rewardPageView.BuffSelected -= HandleBuffChoiceSelected;
            rewardPageView.SkipRequested -= HandleSkipBuffRequested;
            rewardPageView.SettingsRequested -= HandleSettingsRequested;
            rewardPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _rewardPageEventsBound = false;
        }

        private void BindEventPageEvents()
        {
            if (eventPageView == null || _eventPageEventsBound)
            {
                return;
            }

            eventPageView.OptionSelected += HandleEventOptionSelected;
            eventPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            eventPageView.SettingsRequested += HandleSettingsRequested;
            eventPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _eventPageEventsBound = true;
        }

        private void UnbindEventPageEvents()
        {
            if (eventPageView == null || !_eventPageEventsBound)
            {
                return;
            }

            eventPageView.OptionSelected -= HandleEventOptionSelected;
            eventPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            eventPageView.SettingsRequested -= HandleSettingsRequested;
            eventPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _eventPageEventsBound = false;
        }

        private void BindShopPageEvents()
        {
            if (shopPageView == null || _shopPageEventsBound)
            {
                return;
            }

            shopPageView.ItemPurchaseRequested += HandleShopItemPurchaseRequested;
            shopPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            shopPageView.SettingsRequested += HandleSettingsRequested;
            shopPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _shopPageEventsBound = true;
        }

        private void UnbindShopPageEvents()
        {
            if (shopPageView == null || !_shopPageEventsBound)
            {
                return;
            }

            shopPageView.ItemPurchaseRequested -= HandleShopItemPurchaseRequested;
            shopPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            shopPageView.SettingsRequested -= HandleSettingsRequested;
            shopPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _shopPageEventsBound = false;
        }

        private void BindRestPageEvents()
        {
            if (restPageView == null || _restPageEventsBound)
            {
                return;
            }

            restPageView.HealRequested += HandleRestHealRequested;
            restPageView.EnhanceRequested += HandleRestEnhanceRequested;
            restPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            restPageView.SettingsRequested += HandleSettingsRequested;
            restPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _restPageEventsBound = true;
        }

        private void UnbindRestPageEvents()
        {
            if (restPageView == null || !_restPageEventsBound)
            {
                return;
            }

            restPageView.HealRequested -= HandleRestHealRequested;
            restPageView.EnhanceRequested -= HandleRestEnhanceRequested;
            restPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            restPageView.SettingsRequested -= HandleSettingsRequested;
            restPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _restPageEventsBound = false;
        }

        private void HandleNextNodeChoiceSelected(string nodeId)
        {
            TrySelectNextNodeChoice(nodeId);
        }

        private void HandleEventOptionSelected(int optionIndex)
        {
            if (_activeEventRoomAdapter != null && _activeEventRoomAdapter.IsWaitingForChoice)
            {
                IReadOnlyList<EventChoiceViewItem> choices = _activeEventRoomAdapter.GetCurrentChoices();
                if (optionIndex >= 0 && optionIndex < choices.Count)
                {
                    EventRoomResolution resolution = _activeEventRoomAdapter.SelectChoice(optionIndex);
                    if (resolution.HasRedirect)
                    {
                        _pendingRedirectRoomId = resolution.RedirectTargetRoomId;
                    }

                    eventPageView?.ShowOutcomeSequence(resolution.ResultLines, resolution.RewardBanner);
                    return;
                }
            }

            string[] dialogueLines;
            string rewardBanner;

            switch (optionIndex)
            {
                case 0:
                    dialogueLines = new[]
                    {
                        "> 已选择事件分支 1：恒星钟盘完成共振解码，残存星御阵列向编队同步了旧时代战术铭文。"
                    };
                    rewardBanner = "> 获得：战术强化记录（恒星钟盘解析完成）";
                    break;

                case 1:
                    dialogueLines = new[]
                    {
                        "> 已选择事件分支 2：采集艇沿星轨外缘回收了高纯度星尘结晶，未惊动遗迹防卫脉冲。"
                    };
                    rewardBanner = "> 获得：+50 星尘补给记录";
                    break;

                default:
                    dialogueLines = new[]
                    {
                        $"> 已选择事件分支 {optionIndex + 1}：舰队校准恒星钟盘航向并标记遗迹坐标，维持星御稳态安全绕行。"
                    };
                    rewardBanner = "> 状态：编队星御完好，已安全通过星域";
                    break;
            }

            eventPageView?.ShowOutcomeSequence(dialogueLines, rewardBanner);
        }

        private void HandleShopItemPurchaseRequested(int slotIndex)
        {
            int fallbackPrice = slotIndex == 0 ? 50 : (slotIndex == 1 ? 90 : 40);
            int price = shopPageView != null && shopPageView.GetItemPrice(slotIndex) > 0
                ? shopPageView.GetItemPrice(slotIndex)
                : fallbackPrice;

            if (shopPageView != null && shopPageView.GetRemainingStock(slotIndex) <= 0)
            {
                shopPageView.SetStatusMessage($"> 商店槽位 {slotIndex + 1} 商品已售罄。");
                return;
            }

            if (_shopPlaceholderCurrency < price)
            {
                shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                shopPageView?.SetStatusMessage(
                    $"> 星尘不足：购买槽位 {slotIndex + 1} 需要 {price} 星尘，当前仅持有 {_shopPlaceholderCurrency} 星尘。");
                return;
            }

            _shopPlaceholderCurrency -= price;
            shopPageView?.MarkItemPurchased(
                slotIndex,
                $"> 已选购商店槽位 {slotIndex + 1}（消耗 {price} 星尘），剩余 {_shopPlaceholderCurrency} 星尘。");
            shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
        }

        private void HandleRestHealRequested()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (unit != null && unit.IsAlive)
                {
                    unit.Heal(unit.MaxHp);
                }
            }

            restPageView?.SetRestFeedback(
                "> 全队已完成休整恢复（状态已整备完毕），请点击“离开并继续”前往下一层。",
                disableActionButtons: true);
        }

        private void HandleRestEnhanceRequested()
        {
            restPageView?.SetRestFeedback(
                "> 战备强化已登记（强化基座占位生效），请点击“离开并继续”前往下一层。",
                disableActionButtons: true);
        }

        private void HandleIndependentNonCombatContinueRequested()
        {
            if (_isNodeMapMode)
            {
                CompleteActivePlaceholderNode();
                return;
            }

            CompleteActiveStepNodeAndShowNextChoices();
        }

        private RelicDefinition ResolveAndGrantBossVictoryReward()
        {
            if (_rewardPoolResolver == null || _buffSystem == null || _random == null)
            {
                return null;
            }

            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                MapNodeType.Boss,
                _buffSystem,
                _random,
                _relicInventory?.OwnedRelicIds,
                catalog.CreateUnitTemplates(),
                GetOwnedUnitIds());

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            if (grantedRelic != null && _relicInventory != null)
            {
                _relicInventory.TryAdd(grantedRelic);
            }

            return grantedRelic;
        }

        private void OpenRewardNodeDraft(MapNodeData node)
        {
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null)
            {
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                    MapNodeType.Reward,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds());
            }
            else
            {
                int choiceCount = _activeRewardRoomAdapter != null && _activeRewardRoomAdapter.BuffChoiceCount > 0
                    ? _activeRewardRoomAdapter.BuffChoiceCount
                    : 3;
                _pendingRewardBundle = new NodeRewardBundle(MapNodeType.Reward, _buffSystem.RollChoices(choiceCount));
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);

            string roomIntro = _activeRoomSession != null
                ? GetOrCreateRoomUiRouter().ResolveIntroDialogue(_activeRoomSession)
                : string.Empty;

            string toast = addedRelic
                ? $"> 奖励节点 {node.NodeId}：获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，请选择 1 项永久 Buff"
                : (!string.IsNullOrWhiteSpace(roomIntro)
                    ? $"> 奖励节点 {node.NodeId}：{roomIntro}"
                    : $"> 奖励节点 {node.NodeId}：请选择 1 项永久强化 Buff");
            mainBattleView?.SetBattleToast(toast);
            mainBattleView?.ShowBuffDraftModal(node.LayerIndex + 1, _pendingRewardBundle.BuffChoices, _buffSystem.GetStackCount);
            MapRewardNodeEntered?.Invoke(node, _pendingRewardBundle);
        }

        private RoomUiRouter GetOrCreateRoomUiRouter()
        {
            if (_roomUiRouter == null)
            {
                _roomUiRouter = new RoomUiRouter(RoomDatabase.Default, RoomRegistry.CreateDefault());
            }

            return _roomUiRouter;
        }

        private void ClearActiveRoomState()
        {
            _activeRoomSession = null;
            _activeCombatRoomAdapter = null;
            _activeEventRoomAdapter = null;
            _activeRewardRoomAdapter = null;
            _activeRoomBgmKey = null;
            _pendingRedirectRoomId = null;
        }

        private bool TryStartActiveRoom(MapNodeType nodeType, int layer, int seed, string preferredRoomId = null)
        {
            ClearActiveRoomState();

            RoomUiRouter router = GetOrCreateRoomUiRouter();
            if (!router.TryStartRoom(nodeType, layer, seed, preferredRoomId, out RoomSession session))
            {
                return false;
            }

            _activeRoomSession = session;
            _activeRoomBgmKey = router.ResolveBgmKey(session);

            if (session.Room.IsCombatRoom)
            {
                _activeCombatRoomAdapter = new CombatRoomUiAdapter(session, router);
            }
            else if (session.NodeType == MapNodeType.Event)
            {
                _activeEventRoomAdapter = new EventRoomUiAdapter(session, router);
            }
            else if (session.NodeType == MapNodeType.Reward)
            {
                _activeRewardRoomAdapter = new RewardRoomUiAdapter(session, router);
            }

            return true;
        }

        private void CompleteActiveCombatRoomIfPending(bool victory)
        {
            if (_activeCombatRoomAdapter == null || _activeCombatRoomAdapter.IsCompleted)
            {
                return;
            }

            _activeCombatRoomAdapter.CompleteCombat(victory);
        }

        private void OpenPostStageBuffChoice(int clearedStageIndex)
        {
            MapNodeType nodeType = GetCurrentRewardNodeType();
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null)
            {
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                    nodeType,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds());
            }
            else
            {
                _pendingRewardBundle = new NodeRewardBundle(nodeType, _buffSystem.RollChoices(3));
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);

            string tierLabel = FormatRewardNodeTierLabel(nodeType);
            string toast = addedRelic
                ? $"{tierLabel}胜利！获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，请选择 1 项永久 Buff"
                : $"第 {clearedStageIndex} 关（{tierLabel}）胜利！请选择 1 项永久强化 Buff";
            mainBattleView.SetBattleToast(toast);
            mainBattleView.ShowBuffDraftModal(clearedStageIndex, _pendingRewardBundle.BuffChoices, _buffSystem.GetStackCount);
        }

        private void SyncAfterFormationEdited()
        {
            RebuildPlayerUnitsFromFormation();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            if (_playerUnits.Count == 0 && !_isBattlePlaying)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
            }

            RefreshDeployModalView();
            RefreshPrimaryButtonsState();
        }

        private void RefreshDeployModalView()
        {
            if (mainBattleView == null || _draftService == null || _playerFormation == null)
            {
                return;
            }

            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.RenderDeployRoster(
                _draftService.Roster,
                _playerFormation.GetDeployedSnapshot(),
                _selectedRosterUnitId,
                _playerFormation.MaxDeployedUnits);
        }

        private void RefreshPrimaryButtonsState()
        {
            bool canDeploy = !_isBattlePlaying && _playerFormationStorage != null && !_playerFormationStorage.IsLocked;
            bool canStart = canDeploy && _playerUnits.Count > 0;
            mainBattleView.SetPrimaryButtonsInteractable(canDeploy, canStart);
        }

        private void CaptureDeployBackupSnapshot()
        {
            _deployBackupSnapshot.Clear();
            IReadOnlyDictionary<int, string> current = _playerFormation.GetDeployedSnapshot();
            foreach (KeyValuePair<int, string> kvp in current)
            {
                _deployBackupSnapshot[kvp.Key] = kvp.Value;
            }
        }

        private void RestoreDeployBackupSnapshot()
        {
            if (_playerFormation == null || _playerFormationStorage.IsLocked)
            {
                return;
            }

            IReadOnlyDictionary<int, string> current = _playerFormation.GetDeployedSnapshot();
            var slotsToClear = new List<int>(current.Keys);
            for (int i = 0; i < slotsToClear.Count; i++)
            {
                _playerFormation.TryRemove(slotsToClear[i]);
            }

            foreach (KeyValuePair<int, string> kvp in _deployBackupSnapshot)
            {
                _playerFormation.TryDeploy(kvp.Value, kvp.Key);
            }

            _deployBackupSnapshot.Clear();
        }

        private void RebuildPlayerUnitsFromFormation()
        {
            CleanupUnitList(_playerUnits);

            IReadOnlyDictionary<int, string> snapshot = _playerFormation.GetDeployedSnapshot();
            Dictionary<string, UnitTemplate> rosterMap = BuildRosterLookup();

            foreach (KeyValuePair<int, string> entry in snapshot)
            {
                if (!rosterMap.TryGetValue(entry.Value, out UnitTemplate template))
                {
                    continue;
                }

                StatBonus buffBonus = _buffSystem.ComputeUnitBonus(entry.Key, snapshot, _config.Rows);
                StatBonus relicBonus = _relicInventory != null ? _relicInventory.ComputeTotalStatBonus() : default;
                int maxHp = Math.Max(
                    1,
                    (int)Math.Round(template.MaxHp * (1.0 + buffBonus.MaxHpPercent + relicBonus.MaxHpPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.MaxHpFlat
                        + relicBonus.MaxHpFlat);
                int attack = Math.Max(
                    0,
                    (int)Math.Round(template.Attack * (1.0 + buffBonus.AttackPercent + relicBonus.AttackPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.AttackFlat
                        + relicBonus.AttackFlat);
                int defense = Math.Max(0, template.Defense + buffBonus.DefenseFlat + relicBonus.DefenseFlat);
                int speed = Math.Max(
                    0,
                    (int)Math.Round(template.Speed * (1.0 + buffBonus.SpeedPercent + relicBonus.SpeedPercent), MidpointRounding.AwayFromZero)
                        + buffBonus.SpeedFlat
                        + relicBonus.SpeedFlat);

                ICharacterBase unit = CharacterBase.FromTemplate(
                    template: template,
                    teamSide: TeamSide.Player,
                    slotIndex: entry.Key,
                    randomSource: _random,
                    maxHpOverride: maxHp,
                    attackOverride: attack,
                    defenseOverride: defense,
                    speedOverride: speed);

                _playerUnits.Add(unit);
            }
        }

        private BossPhaseConfigDto ResolveBossPhaseConfig(string profileId, out string diagnosticWarning)
        {
            diagnosticWarning = null;
            if (string.IsNullOrWhiteSpace(profileId))
            {
                return null;
            }

            string trimmedId = profileId.Trim();
            BossPhaseProfileCatalog catalog = _bossPhaseCatalog ?? BossPhaseProfileCatalog.Default;
            if (catalog != null && catalog.TryGetById(trimmedId, out BossPhaseProfileDefinition profile))
            {
                return profile.PhaseConfig;
            }

            diagnosticWarning = $"[BossPhaseProfile] ProfileId '{trimmedId}' not found in BossPhaseProfileCatalog; falling back to default BossPhaseController thresholds.";
            return null;
        }

        private void BuildEnemyUnitsForStage(int stageIndex)
        {
            CleanupUnitList(_enemyUnits);
            _currentBoss = null;
            _bossPhaseController = null;
            _lastAppliedBossPhaseProfileId = null;
            _lastAppliedBossPhaseConfig = null;

            switch (stageIndex)
            {
                case 1:
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S1_铁盾哨兵", 145, 20, 12, 8));
                    _enemyUnits.Add(new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 2, _random, "S1_齿轮步兵", 120, 22, 10, 10));
                    _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 4, _random, "S1_星火射手", 95, 28, 6, 12));
                    break;

                case 2:
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S2_重甲卫士A", 175, 22, 15, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, _random, "S2_重甲卫士B", 175, 22, 15, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Enemy, 5, _random, "S2_裂隙炮手", 115, 34, 8, 13));
                    _enemyUnits.Add(new CharacterBase(RoleType.Speedster, TeamSide.Enemy, 8, _random, "S2_脉冲斥候", 100, 25, 7, 20));
                    break;

                default:
                    // T40: 同步 T39 第 3 关 Boss 阵容（0-based 0/1/2/4 对应 1-based 槽位 1/2/3/5）：三只齿轮小怪 + 九重齿轮主脑
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, _random, "S3_破碎的齿轮", 165, 20, 11, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, _random, "S3_生锈的齿轮", 170, 19, 12, 9));
                    _enemyUnits.Add(new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 3, _random, "S3_完整的齿轮", 155, 22, 10, 11));
                    _currentBoss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, _random, BossUnitId, 600, 34, 12, 15);
                    _enemyUnits.Add(_currentBoss);
                    string profileId = ActiveBossPhaseProfileId;
                    if (string.IsNullOrWhiteSpace(profileId))
                    {
                        RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                        profileId = defaultBossRoom?.CombatPayload?.BossPhaseProfileId
                            ?? BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId;
                    }
                    BossPhaseConfigDto phaseConfig = ResolveBossPhaseConfig(profileId, out string bossWarning);
                    _lastAppliedBossPhaseProfileId = !string.IsNullOrWhiteSpace(profileId) ? profileId.Trim() : null;
                    _lastAppliedBossPhaseConfig = phaseConfig;
                    if (!string.IsNullOrEmpty(bossWarning))
                    {
                        _lastRoomRuleDiagnostics.Add(bossWarning);
                        Debug.LogWarning(bossWarning);
                    }
                    _bossPhaseController = new BossPhaseController(_currentBoss, phaseConfig);
                    break;
            }
        }

        private void DeployInitialStarterFormation()
        {
            // T18.1：新局 / 第 1 关开局保持空阵型，不再自动 TryDeploy 任何角色；
            // 随机抽取（含前排候选保底）的开局备战池完整保留在 _draftService 中，
            // 玩家通过点击“布阵”手动上阵至少 1 名角色后解锁“开始战斗”，后续关卡自动沿用阵型。
        }

        private void TryRecruitNewRosterUnit(int clearedStageIndex)
        {
            if (_draftService == null)
            {
                return;
            }

            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            RewardPoolResolver resolver = _rewardPoolResolver ?? new RewardPoolResolver(_relicCatalog ?? RelicCatalog.Default);
            IReadOnlyList<string> ownedIds = GetOwnedUnitIds();

            UnitTemplate newRecruit = _pendingRewardBundle?.RecruitCandidate;
            if (newRecruit == null || ContainsUnitId(ownedIds, newRecruit.UnitId))
            {
                newRecruit = resolver.RollRecruitCandidate(
                    GetCurrentRewardNodeType(),
                    catalog.CreateUnitTemplates(),
                    ownedIds,
                    _random);
            }

            _pendingRewardBundle = null;

            if (newRecruit != null && _draftService.TryAddToPool(newRecruit))
            {
                CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(
                    newRecruit.UnitId,
                    newRecruit.RoleType,
                    TeamSide.Player);
                mainBattleView?.SetBattleToast(
                    $"新援军【{profile.DisplayName} {RarityTierUtility.FormatBracketTag(newRecruit.Rarity)}】已加入备战池！可点击“布阵”编入阵型。");
            }
        }

        /// <summary>
        /// 从单点角色目录经 SpriteDraftService.RollUniqueCandidates 无放回随机抽取开局角色，
        /// 并保证至少包含 1 名 Tank 或 Balanced（避免纯脆皮开局），全程走注入的 IRandomSource。
        /// </summary>
        public static IReadOnlyList<UnitTemplate> RollStarterRosterWithFrontlineGuarantee(
            IReadOnlyList<UnitTemplate> fullPool,
            IRandomSource random,
            IGameConfig config = null,
            int starterCount = StarterTeamSize)
        {
            if (fullPool == null)
            {
                throw new ArgumentNullException(nameof(fullPool));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (starterCount <= 0 || fullPool.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var poolDraft = new SpriteDraftService(fullPool, random, config);
            IReadOnlyList<UnitTemplate> rolled = poolDraft.RollUniqueCandidates(starterCount);
            if (rolled.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var selected = new List<UnitTemplate>(rolled.Count);
            bool hasFrontline = false;
            var selectedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rolled.Count; i++)
            {
                UnitTemplate unit = rolled[i];
                selected.Add(unit);
                selectedIds.Add(unit.UnitId);
                if (IsFrontlineRole(unit.RoleType))
                {
                    hasFrontline = true;
                }
            }

            if (!hasFrontline)
            {
                var remainingFrontline = new List<UnitTemplate>();
                for (int i = 0; i < fullPool.Count; i++)
                {
                    UnitTemplate candidate = fullPool[i];
                    if (candidate != null
                        && !selectedIds.Contains(candidate.UnitId)
                        && IsFrontlineRole(candidate.RoleType))
                    {
                        remainingFrontline.Add(candidate);
                    }
                }

                if (remainingFrontline.Count > 0)
                {
                    int pickIndex = random.NextInclusive(0, remainingFrontline.Count - 1);
                    selected[selected.Count - 1] = remainingFrontline[pickIndex];
                }
            }

            return selected.AsReadOnly();
        }

        private static bool IsFrontlineRole(RoleType roleType)
        {
            return roleType == RoleType.Tank || roleType == RoleType.Balanced;
        }

        private IReadOnlyList<string> GetOwnedUnitIds()
        {
            if (_draftService == null || _draftService.Roster.Count == 0)
            {
                return Array.Empty<string>();
            }

            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            var ids = new string[roster.Count];
            for (int i = 0; i < roster.Count; i++)
            {
                ids[i] = roster[i].UnitId;
            }

            return ids;
        }

        private static bool ContainsUnitId(IReadOnlyList<string> ids, string unitId)
        {
            if (ids == null || string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(ids[i], unitId))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatRewardNodeTierLabel(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Elite:
                    return "精英节点";
                case MapNodeType.Boss:
                    return "Boss 节点";
                case MapNodeType.Reward:
                    return "奖励节点";
                default:
                    return "普通战斗";
            }
        }

        private Dictionary<string, UnitTemplate> BuildRosterLookup()
        {
            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            var map = new Dictionary<string, UnitTemplate>(roster.Count, StringComparer.Ordinal);
            for (int i = 0; i < roster.Count; i++)
            {
                map[roster[i].UnitId] = roster[i];
            }

            return map;
        }

        private Dictionary<(TeamSide, int), int> CaptureInitialUnitSpeeds()
        {
            var map = new Dictionary<(TeamSide, int), int>(_playerUnits.Count + _enemyUnits.Count);
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase u = _playerUnits[i];
                if (u != null && u.IsAlive)
                {
                    map[(TeamSide.Player, u.SlotIndex)] = u.Speed;
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase u = _enemyUnits[i];
                if (u != null && u.IsAlive)
                {
                    map[(TeamSide.Enemy, u.SlotIndex)] = u.Speed;
                }
            }

            return map;
        }

        private static List<CombatTurnQueueView.QueueUnitEntry> BuildQueueEntries(List<ICharacterBase> units)
        {
            var alive = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsAlive)
                {
                    alive.Add(units[i]);
                }
            }

            alive.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            var entries = new List<CombatTurnQueueView.QueueUnitEntry>(alive.Count);
            for (int i = 0; i < alive.Count; i++)
            {
                entries.Add(new CombatTurnQueueView.QueueUnitEntry(alive[i].SlotIndex, FormatUnitTitle(alive[i])));
            }

            return entries;
        }

        private static void RemoveFromQueue(List<CombatTurnQueueView.QueueUnitEntry> queue, int slotIndex)
        {
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (queue[i].SlotIndex == slotIndex)
                {
                    queue.RemoveAt(i);
                }
            }
        }

        private int FindDeployedSlot(string unitId)
        {
            IReadOnlyDictionary<int, string> snapshot = _playerFormation.GetDeployedSnapshot();
            foreach (KeyValuePair<int, string> entry in snapshot)
            {
                if (StringComparer.Ordinal.Equals(entry.Value, unitId))
                {
                    return entry.Key;
                }
            }

            return 0;
        }

        /// <summary>
        /// 按攻击战报事件解析主飘字文案、分类着色与可选副飘字（护盾部分吸收时独立错位弹出）。
        /// 统一使用纯中文与 ASCII 符号，严禁引入字体未收录特殊符号。
        /// </summary>
        public static void ResolveAttackFloatingFeedback(
            BattleCombatEvent e,
            bool isBossPhaseDodge,
            out string primaryLabel,
            out FloatingFeedbackKind primaryKind,
            out string secondaryShieldLabel)
        {
            secondaryShieldLabel = null;

            if (e == null)
            {
                primaryLabel = string.Empty;
                primaryKind = FloatingFeedbackKind.NormalDamage;
                return;
            }

            if (isBossPhaseDodge)
            {
                primaryLabel = "相位偏移";
                primaryKind = FloatingFeedbackKind.ZeroDamage;
                return;
            }

            if (e.FinalAmount <= 0)
            {
                if (e.ShieldAbsorbed > 0)
                {
                    primaryLabel = $"护盾吸收 -{e.ShieldAbsorbed}";
                    primaryKind = FloatingFeedbackKind.ShieldAbsorb;
                    return;
                }

                if (e.IsBlocked)
                {
                    primaryLabel = "格挡 -0";
                    primaryKind = FloatingFeedbackKind.BlockDamage;
                    return;
                }

                primaryLabel = "0 格挡";
                primaryKind = FloatingFeedbackKind.ZeroDamage;
                return;
            }

            if (e.ShieldAbsorbed > 0)
            {
                secondaryShieldLabel = $"护盾 -{e.ShieldAbsorbed}";
            }

            if (e.IsCrit)
            {
                primaryKind = FloatingFeedbackKind.CritDamage;
                if (e.IsUltimate)
                {
                    primaryLabel = $"大招暴击 -{e.FinalAmount}";
                }
                else if (e.IsPierced)
                {
                    primaryLabel = $"暴击破击 -{e.FinalAmount}";
                }
                else
                {
                    primaryLabel = $"暴击 -{e.FinalAmount}";
                }

                return;
            }

            if (e.IsPierced)
            {
                primaryKind = FloatingFeedbackKind.PierceDamage;
                primaryLabel = e.IsUltimate
                    ? $"大招破击 -{e.FinalAmount}"
                    : $"破击 -{e.FinalAmount}";
                return;
            }

            if (e.IsBlocked)
            {
                primaryKind = FloatingFeedbackKind.BlockDamage;
                primaryLabel = $"格挡 -{e.FinalAmount}";
                return;
            }

            primaryKind = FloatingFeedbackKind.NormalDamage;
            if (e.IsReactionSecondary && e.ReactionType != ElementReactionType.None)
            {
                string reactionLabel = (!string.IsNullOrWhiteSpace(e.DetailText)
                    && e.DetailText.StartsWith("寄生", StringComparison.Ordinal))
                    ? "寄生"
                    : ElementReactionTypeUtility.FormatDisplayName(e.ReactionType);
                primaryLabel = $"{reactionLabel} -{e.FinalAmount}";
                return;
            }

            primaryLabel = e.IsUltimate
                ? $"大招 -{e.FinalAmount}"
                : $"-{e.FinalAmount}";
        }

        private IEnumerator WaitForPlaybackOrSkip(float baseDuration)
        {
            float elapsed = 0f;
            float targetDuration = Mathf.Max(0.01f, baseDuration);
            while (!_skipRequested && elapsed < targetDuration)
            {
                float speed = Mathf.Max(1, BattleSpeedMultiplier);
                mainBattleView?.SetFeedbackSpeedMultiplier(speed);
                elapsed += Time.deltaTime * speed;
                yield return null;
            }
        }

        /// <summary>
        /// 按攻击事件解析 T25 轨迹光束视觉档位：大招/连携使用琥珀金加粗光束，其余按敌我阵营区分。
        /// </summary>
        public static AttackTrajectoryStyle ResolveAttackTrajectoryStyle(BattleCombatEvent e)
        {
            if (e == null)
            {
                return AttackTrajectoryStyle.PlayerBasic;
            }

            if (e.IsUltimate || IsAssistOrFollowUpEvent(e))
            {
                return AttackTrajectoryStyle.UltimateOrAssist;
            }

            return e.AttackerSide == TeamSide.Enemy
                ? AttackTrajectoryStyle.EnemyAttack
                : AttackTrajectoryStyle.PlayerBasic;
        }

        /// <summary>
        /// 按攻击事件解析出手起手音效（大招 / 连携 / 普攻；元素反应二次溅射返回 null）。
        /// </summary>
        public static SfxId? ResolveAttackCastSfx(BattleCombatEvent e)
        {
            if (e == null || e.IsReactionSecondary)
            {
                return null;
            }

            if (e.IsUltimate)
            {
                return SfxId.UltimateCast;
            }

            if (IsAssistOrFollowUpEvent(e))
            {
                return SfxId.AssistTrigger;
            }

            return SfxId.AttackCast;
        }

        /// <summary>
        /// 按 BuffTriggered 事件解析对应音效（护盾获得 / 星频获取汲取 / 连携触发 / 元素反应）。
        /// </summary>
        public static SfxId? ResolveBuffTriggeredSfx(BattleCombatEvent e)
        {
            if (e == null)
            {
                return null;
            }

            if (ContainsAnyEventText(e, "星御", "曜盾", "护盾", "灵盾", "结晶护盾")
                || (e.ShieldAmount > 0 && e.ShieldAbsorbed == 0))
            {
                return SfxId.ShieldGain;
            }

            if (HasFreqGainTag(e))
            {
                return SfxId.FreqGain;
            }

            if (IsAssistOrFollowUpEvent(e))
            {
                return SfxId.AssistTrigger;
            }

            if (e.ReactionType != ElementReactionType.None
                || ContainsAnyEventText(e, "元素反应", "结晶"))
            {
                return SfxId.ElementReaction;
            }

            return null;
        }

        private static bool HasFreqGainTag(BattleCombatEvent e)
        {
            return ContainsAnyEventText(e, "星频", "点数获取", "点数汲取", "点数储备", "大招点数");
        }

        private static bool ContainsAnyEventText(BattleCombatEvent e, params string[] keywords)
        {
            if (e == null || keywords == null || keywords.Length == 0)
            {
                return false;
            }

            if (e.TriggerTags != null)
            {
                for (int i = 0; i < e.TriggerTags.Count; i++)
                {
                    string tag = e.TriggerTags[i];
                    if (string.IsNullOrEmpty(tag))
                    {
                        continue;
                    }

                    for (int k = 0; k < keywords.Length; k++)
                    {
                        if (tag.IndexOf(keywords[k], StringComparison.Ordinal) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(e.DetailText))
            {
                for (int k = 0; k < keywords.Length; k++)
                {
                    if (e.DetailText.IndexOf(keywords[k], StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsAssistOrFollowUpEvent(BattleCombatEvent e)
        {
            if (e == null)
            {
                return false;
            }

            if (e.TriggerTags != null)
            {
                for (int i = 0; i < e.TriggerTags.Count; i++)
                {
                    string tag = e.TriggerTags[i];
                    if (!string.IsNullOrEmpty(tag)
                        && tag.IndexOf("连携", StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            return !string.IsNullOrEmpty(e.DetailText)
                && e.DetailText.IndexOf("连携", StringComparison.Ordinal) >= 0;
        }

        private AttackTrajectoryVfx EnsureAttackTrajectoryVfx()
        {
            if (attackTrajectoryVfx != null)
            {
                return attackTrajectoryVfx;
            }

            attackTrajectoryVfx = GetComponent<AttackTrajectoryVfx>();
            if (attackTrajectoryVfx != null)
            {
                return attackTrajectoryVfx;
            }

            if (mainBattleView != null)
            {
                attackTrajectoryVfx = mainBattleView.GetComponent<AttackTrajectoryVfx>();
                if (attackTrajectoryVfx == null)
                {
                    attackTrajectoryVfx = mainBattleView.gameObject.AddComponent<AttackTrajectoryVfx>();
                }

                return attackTrajectoryVfx;
            }

            attackTrajectoryVfx = gameObject.AddComponent<AttackTrajectoryVfx>();
            return attackTrajectoryVfx;
        }

        private ElementReactionVfx EnsureElementReactionVfx()
        {
            if (elementReactionVfx != null)
            {
                return elementReactionVfx;
            }

            elementReactionVfx = GetComponent<ElementReactionVfx>();
            if (elementReactionVfx != null)
            {
                return elementReactionVfx;
            }

            if (mainBattleView != null)
            {
                elementReactionVfx = mainBattleView.GetComponent<ElementReactionVfx>();
                if (elementReactionVfx == null)
                {
                    elementReactionVfx = mainBattleView.gameObject.AddComponent<ElementReactionVfx>();
                }

                return elementReactionVfx;
            }

            elementReactionVfx = gameObject.AddComponent<ElementReactionVfx>();
            return elementReactionVfx;
        }

        private StatusEffectVfx EnsureStatusEffectVfx()
        {
            if (statusEffectVfx != null)
            {
                return statusEffectVfx;
            }

            statusEffectVfx = GetComponent<StatusEffectVfx>();
            if (statusEffectVfx != null)
            {
                return statusEffectVfx;
            }

            if (mainBattleView != null)
            {
                statusEffectVfx = mainBattleView.GetComponent<StatusEffectVfx>();
                if (statusEffectVfx == null)
                {
                    statusEffectVfx = mainBattleView.gameObject.AddComponent<StatusEffectVfx>();
                }

                return statusEffectVfx;
            }

            statusEffectVfx = gameObject.AddComponent<StatusEffectVfx>();
            return statusEffectVfx;
        }

        private void PlayStatusBuffTriggeredVfx(BattleCombatEvent e, UnitSlotView slot)
        {
            if (e == null || slot == null || _skipRequested)
            {
                return;
            }

            StatusEffectVfx vfx = EnsureStatusEffectVfx();
            if (vfx == null)
            {
                return;
            }

            Transform statusHost = mainBattleView != null ? mainBattleView.transform : transform;
            if (HasEventTag(e, "集中"))
            {
                vfx.PlayFocusApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }

            if (HasEventTag(e, "灵力枷锁"))
            {
                if (HasEventTag(e, "跳过出手"))
                {
                    vfx.PlayShackleBreak(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
                }
                else if (!HasEventTag(e, "枷锁抵抗"))
                {
                    vfx.PlayShackleApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
                }
            }

            if (HasEventTag(e, "隐身"))
            {
                vfx.PlayStealthApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
            else if (HasEventTag(e, "隐身解除"))
            {
                vfx.PlayStealthBreak(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }

            if (HasEventTag(e, "燃烧"))
            {
                vfx.PlayBurningApplied(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
            else if (HasEventTag(e, "燃烧解除"))
            {
                vfx.PlayBurningCleared(slot, statusHost, () => BattleSpeedMultiplier, () => _skipRequested);
            }
        }

        private static bool HasEventTag(BattleCombatEvent e, string tag)
        {
            if (e == null || string.IsNullOrEmpty(tag) || e.TriggerTags == null)
            {
                return false;
            }

            for (int i = 0; i < e.TriggerTags.Count; i++)
            {
                if (string.Equals(e.TriggerTags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void StopPlaybackIfRunning()
        {
            if (_playbackRoutine != null)
            {
                StopCoroutine(_playbackRoutine);
                _playbackRoutine = null;
            }

            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
        }

        private void DetachStageManagerEvents()
        {
            if (_stageManager != null)
            {
                _stageManager.StateChanged -= HandleStageStateChanged;
            }
        }

        private static void CleanupUnitList(List<ICharacterBase> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                units[i]?.Cleanup();
            }

            units.Clear();
        }

        private static string FormatColumnName(int col)
        {
            switch (col)
            {
                case 0:
                    return "前排";
                case 1:
                    return "中排";
                case 2:
                    return "后排";
                default:
                    return $"列{col}";
            }
        }

        private static string FormatUnitTitle(ICharacterBase unit)
        {
            if (unit == null)
            {
                return string.Empty;
            }

            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            return profile.DisplayName;
        }

        private RoomDefinition ResolveDefaultStage3BossRoom()
        {
            if (RoomDatabase.Default != null
                && RoomDatabase.Default.TryGetRoom(DefaultStage3BossRoomId, out RoomDefinition fromDatabase))
            {
                return fromDatabase;
            }

            if (_cachedDefaultStage3BossRoom != null)
            {
                return _cachedDefaultStage3BossRoom;
            }

            TextAsset bossRoomAsset = Resources.Load<TextAsset>(DefaultStage3BossRoomResourcePath);
            if (bossRoomAsset == null || string.IsNullOrWhiteSpace(bossRoomAsset.text))
            {
                return null;
            }

            try
            {
                _cachedDefaultStage3BossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                    bossRoomAsset.text,
                    DefaultStage3BossRoomId + ".json");
                return _cachedDefaultStage3BossRoom;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StarGrid] 解析默认第 3 关 Boss 房间失败：{ex.Message}");
                return null;
            }
        }

        private IReadOnlyList<CombatRoomRuleDefinition> ResolveEffectiveCombatRoomRules(int stageIndex)
        {
            IReadOnlyList<CombatRoomRuleDefinition> activeRules = ActiveCombatRoomRules;
            if (activeRules != null && activeRules.Count > 0)
            {
                return activeRules;
            }

            if (stageIndex >= 3 || _currentBoss != null)
            {
                RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                if (defaultBossRoom?.CombatPayload?.Rules != null && defaultBossRoom.CombatPayload.Rules.Count > 0)
                {
                    return defaultBossRoom.CombatPayload.Rules;
                }
            }

            return Array.Empty<CombatRoomRuleDefinition>();
        }

        private static int CountAliveUnits(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsAlive)
                {
                    count++;
                }
            }

            return count;
        }

        private static int ResolveRemainingDeathReviveStacks(BossPhase? bossPhase)
        {
            if (!bossPhase.HasValue)
            {
                return 0;
            }

            switch (bossPhase.Value)
            {
                case BossPhase.Phase1:
                    return 2;
                case BossPhase.Phase2:
                    return 1;
                default:
                    return 0;
            }
        }

        private static IReadOnlyList<string> BuildEnemyStatusList(
            int stageIndex,
            BossPhase? bossPhase,
            int remainingDeathReviveStacks,
            int aliveEnemyCount,
            IReadOnlyList<CombatRoomRuleDefinition> activeRoomRules)
        {
            bool hasBossStatus = stageIndex >= 3 && bossPhase.HasValue;
            bool hasRules = activeRoomRules != null && activeRoomRules.Count > 0;
            if (!hasBossStatus && !hasRules)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>();
            if (hasBossStatus)
            {
                int clampedStacks = Math.Max(0, remainingDeathReviveStacks);
                list.Add($"九重齿轮主脑（3阶段Boss · 剩余【死亡复生-50】×{clampedStacks}）");
                switch (bossPhase.Value)
                {
                    case BossPhase.Phase1:
                        list.Add("当前 P1：持有【集中-全体】与【boss特性】（伤害提升-15 / 连击-1 / 群攻-1）");
                        break;
                    case BossPhase.Phase2:
                        list.Add("当前 P2：已清除【集中-全体】，触发【战役激增-100】");
                        break;
                    case BossPhase.Phase3:
                        list.Add("当前 P3：每次造成伤害后获得【伤害提升-15】与【战役激增-50】");
                        break;
                }
            }

            if (hasRules)
            {
                for (int i = 0; i < activeRoomRules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = activeRoomRules[i];
                    if (rule == null || !rule.IsEnabled)
                    {
                        continue;
                    }

                    string ruleName = !string.IsNullOrWhiteSpace(rule.DisplayName)
                        ? rule.DisplayName.Trim()
                        : rule.RuleId;
                    string summary = !string.IsNullOrWhiteSpace(rule.Description)
                        ? rule.Description.Trim()
                        : ruleName;

                    bool isDynamicPerAlive = rule.ExtraParams != null
                        && rule.ExtraParams.TryGetValue("dynamicPerAliveTarget", out string rawFlag)
                        && string.Equals(rawFlag?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

                    bool excludeBossTraitFromCount = rule.ExtraParams != null
                        && rule.ExtraParams.TryGetValue("excludeBossTraitFromCount", out string rawExcludeBoss)
                        && string.Equals(rawExcludeBoss?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

                    if (isDynamicPerAlive && rule.Value.HasValue && aliveEnemyCount >= 0)
                    {
                        int perUnit = (int)Math.Round(rule.Value.Value, MidpointRounding.AwayFromZero);
                        int countedEnemies = excludeBossTraitFromCount && hasBossStatus
                            ? Math.Max(0, aliveEnemyCount - 1)
                            : aliveEnemyCount;
                        int currentBonus = countedEnemies * perUnit;
                        string countLabel = excludeBossTraitFromCount
                            ? $"当前存活 {countedEnemies} 枚非Boss齿轮"
                            : $"当前存活 {countedEnemies} 敌";
                        list.Add($"[房间规则] {ruleName}（{countLabel}，伤害+{currentBonus}%）：{summary}");
                    }
                    else
                    {
                        list.Add($"[房间规则] {ruleName}：{summary}");
                    }
                }
            }

            return list;
        }

        private static string BuildBossTransitionMessage(BossPhaseTransition transition)
        {
            if (transition.To == BossPhase.Phase2)
            {
                return "九重齿轮主脑触发第 1 次【死亡复生-50】，进入 P2：清除【集中-全体】并获得【战役激增-100】！";
            }

            if (transition.To == BossPhase.Phase3)
            {
                return "九重齿轮主脑触发第 2 次【死亡复生-50】，进入 P3：每次造成伤害后获得【伤害提升-15】与【战役激增-50】！";
            }

            return "九重齿轮主脑进入 P1：持有【集中-全体】与【boss特性】！";
        }

        /// <summary>
        /// 通用游戏规则说明（供开始界面「游戏规则」弹窗调用，已从关卡规则中抽离）。
        /// </summary>
        public static string BuildGameRulesDescription()
        {
            return "> 核心对战规则\n"
                + "1. 先手判定：双方存活单位速度（SPD）总和较高的一方先手（速度相同时我方先手）；每方按槽位顺序（1-9）依次行动。\n"
                + "2. 横排顺位索敌：每次攻击优先锁定敌方同横排最靠前（前排 > 中排 > 后排）的存活目标；同横排清空后按第 1/2/3 行顺延索敌。\n"
                + "3. 暴击 / 格挡 / 破击：实际暴击率 = Max(0, 暴击率 - 目标防暴率)，格挡命中时受击伤害 ×50%，破击命中时伤害 ×110% 且额外 +1 星频。\n"
                + "4. 战后 3 选 1 奖励：每关胜利后可从 3 项永久 Buff 中任选 1 项强化全队（也可跳过），并解锁 1 名新援军加入备战池。\n"
                + "5. 战前备战：开战前可点击“布阵”调整上阵精灵与 3×3 九宫格站位，点击“角色信息”查看角色数值与技能详情。";
        }

        /// <summary>
        /// 数据驱动关卡规则说明：直读当前房间规则（<paramref name="roomRules"/>）与敌方阵容（<paramref name="enemyUnits"/>），
        /// 消除静态文案与 JSON 数据漂移；保留 【关键词-数值】 包裹格式供富文本着色与悬停提示。
        /// 若房间规则与敌方阵容均为空，则回退至静态默认说明。
        /// </summary>
        public static string BuildStageRulesDescription(
            int stageIndex,
            string roomDisplayName,
            IReadOnlyList<CombatRoomRuleDefinition> roomRules,
            IReadOnlyList<ICharacterBase> enemyUnits)
        {
            var enabledRules = new List<CombatRoomRuleDefinition>();
            if (roomRules != null)
            {
                for (int i = 0; i < roomRules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = roomRules[i];
                    if (rule != null && rule.IsEnabled)
                    {
                        enabledRules.Add(rule);
                    }
                }
            }

            var validEnemies = new List<ICharacterBase>();
            if (enemyUnits != null)
            {
                for (int i = 0; i < enemyUnits.Count; i++)
                {
                    if (enemyUnits[i] != null)
                    {
                        validEnemies.Add(enemyUnits[i]);
                    }
                }
            }

            if (enabledRules.Count == 0 && validEnemies.Count == 0)
            {
                return BuildStageRulesDescription(stageIndex);
            }

            string resolvedRoomName = string.IsNullOrWhiteSpace(roomDisplayName)
                ? GetDefaultStageDisplayName(stageIndex)
                : roomDisplayName.Trim();

            var sb = new StringBuilder();
            sb.Append("> 第 ").Append(stageIndex).Append(" 关：").Append(resolvedRoomName);

            // 区块一：环境规则（无有效规则时省略该段）
            if (enabledRules.Count > 0)
            {
                sb.Append('\n').Append("> 环境规则");
                for (int i = 0; i < enabledRules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = enabledRules[i];
                    sb.Append('\n').Append(i + 1).Append(". ").Append(rule.DisplayName);
                    if (!string.IsNullOrWhiteSpace(rule.Description))
                    {
                        sb.Append("：").Append(rule.Description);
                    }
                }
            }

            // 区块二：敌方阵容与大招（优先展示存活敌方，若全灭则回退初始集合；按槽位升序并按名称去重）
            if (validEnemies.Count > 0)
            {
                var displayEnemies = new List<ICharacterBase>(validEnemies.Count);
                for (int i = 0; i < validEnemies.Count; i++)
                {
                    if (validEnemies[i].IsAlive)
                    {
                        displayEnemies.Add(validEnemies[i]);
                    }
                }

                if (displayEnemies.Count == 0)
                {
                    displayEnemies.AddRange(validEnemies);
                }

                displayEnemies.Sort((a, b) =>
                {
                    int slotCompare = a.SlotIndex.CompareTo(b.SlotIndex);
                    if (slotCompare != 0)
                    {
                        return slotCompare;
                    }

                    return StringComparer.Ordinal.Compare(a.InstanceId ?? string.Empty, b.InstanceId ?? string.Empty);
                });

                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var unitLines = new List<string>(displayEnemies.Count);

                for (int i = 0; i < displayEnemies.Count; i++)
                {
                    ICharacterBase unit = displayEnemies[i];
                    CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
                    string unitDisplayName = !string.IsNullOrWhiteSpace(profile.DisplayName)
                        ? profile.DisplayName.Trim()
                        : (unit.InstanceId ?? "未知敌方");

                    if (!seenKeys.Add(unitDisplayName))
                    {
                        continue;
                    }

                    string passiveSummary = BuildStageRulesPassiveSummary(profile);
                    string ultimateDesc = string.IsNullOrWhiteSpace(profile.UltimateDescription)
                        ? string.Empty
                        : profile.UltimateDescription.Trim();
                    string ultimateName = string.IsNullOrWhiteSpace(profile.UltimateName)
                        ? string.Empty
                        : profile.UltimateName.Trim();

                    var detailParts = new List<string>(2);
                    if (!string.IsNullOrEmpty(passiveSummary))
                    {
                        detailParts.Add("被动：" + passiveSummary);
                    }

                    if (!string.IsNullOrEmpty(ultimateDesc))
                    {
                        string ultimateLabel = !string.IsNullOrEmpty(ultimateName)
                            ? $"大招（{ultimateName}）：{ultimateDesc}"
                            : $"大招：{ultimateDesc}";
                        detailParts.Add(ultimateLabel);
                    }

                    string detailText = detailParts.Count > 0
                        ? string.Join(" | ", detailParts)
                        : "无特殊技能说明";

                    unitLines.Add($"{unitLines.Count + 1}. {unitDisplayName}：{detailText}");
                }

                if (unitLines.Count > 0)
                {
                    sb.Append('\n').Append("> 敌方阵容与大招");
                    for (int i = 0; i < unitLines.Count; i++)
                    {
                        sb.Append('\n').Append(unitLines[i]);
                    }
                }
            }

            return sb.ToString();
        }

        private static string GetDefaultStageDisplayName(int stageIndex)
        {
            switch (stageIndex)
            {
                case 1:
                    return "前哨巡逻队";
                case 2:
                    return "重甲护卫阵";
                default:
                    return "九重齿轮主脑（终局 Boss 战）";
            }
        }

        private static string BuildStageRulesPassiveSummary(CharacterProfile profile)
        {
            if (profile == null)
            {
                return string.Empty;
            }

            var layers = new List<string>(3);
            AppendTrimmedPassiveLayer(layers, profile.PassiveRoleLayer);
            AppendTrimmedPassiveLayer(layers, profile.PassivePersistentLayer);
            AppendTrimmedPassiveLayer(layers, profile.PassiveTriggerLayer);

            if (layers.Count > 0)
            {
                return string.Join("；", layers);
            }

            if (!string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && !StringComparer.Ordinal.Equals(profile.PassiveDescription.Trim(), "待实装"))
            {
                return profile.PassiveDescription.Trim();
            }

            return string.Empty;
        }

        private static void AppendTrimmedPassiveLayer(List<string> target, string rawLayer)
        {
            if (string.IsNullOrWhiteSpace(rawLayer))
            {
                return;
            }

            string cleaned = rawLayer.Trim().TrimEnd(';', '；');
            if (!string.IsNullOrEmpty(cleaned))
            {
                target.Add(cleaned);
            }
        }

        /// <summary>
        /// 各关卡独立规则说明（Stage 1 / 2 / 3 各自独立分条，内嵌 【效果-数值】 词条供 Rich Text 悬停解析）。
        /// </summary>
        public static string BuildStageRulesDescription(int stageIndex)
        {
            switch (stageIndex)
            {
                case 1:
                    return "> 第 1 关：前哨巡逻队\n"
                        + "1. 前哨防线：敌方前排由铁盾哨兵与齿轮步兵驻守，常驻【防御提升-6】与【受伤降低-20】以延缓正面推进。\n"
                        + "2. 中排火力点：星火射手依托前排掩护输出，常驻【伤害提升-20】并在偶数回合触发【暴击蓄力-40】压低前排血线。\n"
                        + "3. 破阵要点：建议将主力输出对位第 1 / 2 横排，优先击穿哨兵防线并叠加【受伤提升-30】快速收割中排射手。";

                case 2:
                    return "> 第 2 关：重甲护卫阵\n"
                        + "1. 双坦壁垒：敌方上下两路前排均部署重甲卫士，常驻【受伤降低-20】与【格挡强化-20】，受击还会施加【暴击乏力-40】压制我方暴击。\n"
                        + "2. 中后排协同：中排裂隙炮手凭借【暴伤提升-25】与【伤害提升-25】持续倾泻重火；后排脉冲斥候凭高速抢占先手并携带【攻击提升-8】。\n"
                        + "3. 破阵要点：中路（第 2 横排）无敌方前排阻挡，可集中火力穿透中路直击裂隙炮手，并为前排配置【护盾-180】稳固阵线。";

                default:
                    return "> 第 3 关：九重齿轮主脑（终局 Boss 战）\n"
                        + "1. 齿轮阵列与房间强化：三枚齿轮构件（破碎/生锈/完整的齿轮）护卫主脑；开战全敌获得【生命提升-50】【受伤降低-15】【格挡强化-30】，完整大回合按非Boss存活齿轮数施加【灵盾-5】（齿轮相生）并实时提供每枚非Boss存活齿轮【伤害提升-5】（齿轮协力），主脑出手后使存活齿轮触发【连携】（主脑协战）。\n"
                        + "2. 主脑三阶段（死亡复生切换）：九重齿轮主脑开战持有 2 层【死亡复生-50】与【boss特性】；P1 获得【集中-全体】，第 1 次复生进入 P2 清除【集中-全体】并获得【战役激增-100】，第 2 次复生进入 P3 每次造成伤害后获得【伤害提升-15】与【战役激增-50】。\n"
                        + "3. 破阵要点：优先击破三枚齿轮构件可同时削弱【齿轮协力】增伤与【齿轮相生】灵盾，并阻断其支援（破碎的齿轮：大招使主脑【生命恢复-5】；生锈的齿轮：大招使主脑【灵盾-5】；完整的齿轮：大招攻击敌方全体）；击破主脑 2 次复生并清空敌阵即可通关！";
            }
        }

        /// <summary>
        /// 构建实战关间 Buff 池：完整保留默认 18 项基础/协同/节奏/破防 Buff，
        /// 并追加关键词驱动的 EffectResolver 专属 Buff（含伤害乘区、暴击/破击/格挡与 T16 点数词条）。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> BuildSessionBuffPool()
        {
            IReadOnlyList<BuffDefinition> basePool = BuffCatalog.CreateDefaultPool();
            var combined = new List<BuffDefinition>(basePool.Count + 7);
            for (int i = 0; i < basePool.Count; i++)
            {
                combined.Add(basePool[i]);
            }

            // 以下关键词 Buff 的数值 Value 为 0，由 BuildEffectResolverFromActiveBuffs 解析描述中的 【关键词-数值】
            // 并注册至 EffectResolver，避免与 BuffSystem.ComputeUnitBonus / BattleBuffRuntime 重复叠加。
            combined.Add(new BuffDefinition(
                buffId: "buff_kw_dmg_up_15",
                displayName: "星爆增幅",
                effectType: BuffEffectType.GlobalAttackFlat,
                value: 0,
                description: "全队获得 【伤害提升-15】",
                category: BuffCategory.BaseStat,
                scopeText: "全队",
                maxStacks: 3,
                triggerTag: "伤害提升",
                rarity: RarityTier.TwoStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_dmg_taken_down_15",
                displayName: "偏折力场",
                effectType: BuffEffectType.GlobalDefenseFlat,
                value: 0,
                description: "全队获得 【受伤降低-15】",
                category: BuffCategory.BaseStat,
                scopeText: "全队",
                maxStacks: 3,
                triggerTag: "受伤降低",
                rarity: RarityTier.TwoStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_crit_up_20",
                displayName: "弱点锁定",
                effectType: BuffEffectType.GlobalAttackFlat,
                value: 0,
                description: "全队获得 【暴击提升-20】 与 【暴伤提升-25】",
                category: BuffCategory.ArmorBreakFervor,
                scopeText: "全队",
                maxStacks: 2,
                triggerTag: "暴击提升",
                rarity: RarityTier.ThreeStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_pierce_up_20",
                displayName: "贯星破阵",
                effectType: BuffEffectType.GlobalAttackFlat,
                value: 0,
                description: "全队获得 【破击提升-20】",
                category: BuffCategory.ArmorBreakFervor,
                scopeText: "全队",
                maxStacks: 3,
                triggerTag: "破击提升",
                rarity: RarityTier.TwoStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_block_up_20",
                displayName: "星幕格挡",
                effectType: BuffEffectType.GlobalDefenseFlat,
                value: 0,
                description: "全队获得 【格挡强化-20】",
                category: BuffCategory.FormationSynergy,
                scopeText: "全队",
                maxStacks: 3,
                triggerTag: "格挡强化",
                rarity: RarityTier.TwoStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_point_gain_1",
                displayName: "星能充盈",
                effectType: BuffEffectType.GlobalAttackFlat,
                value: 0,
                description: "我方攻击命中后自身获得 【点数获取-1】",
                category: BuffCategory.ConditionalRhythm,
                scopeText: "全队",
                maxStacks: 2,
                triggerTag: "点数获取",
                rarity: RarityTier.ThreeStar));

            combined.Add(new BuffDefinition(
                buffId: "buff_kw_point_drain_1",
                displayName: "星能虹吸",
                effectType: BuffEffectType.GlobalAttackFlat,
                value: 0,
                description: "我方攻击命中后对目标施加 【点数汲取-1】",
                category: BuffCategory.ConditionalRhythm,
                scopeText: "全队",
                maxStacks: 2,
                triggerTag: "点数汲取",
                rarity: RarityTier.ThreeStar));

            return combined.AsReadOnly();
        }

        /// <summary>
        /// 将当前已生效的关间永久 Buff 列表解析并挂载到关键词 EffectResolver：
        /// 仅解析需要由 EffectResolver 结算的关键词令牌，并对已由 ComputeUnitBonus / BattleBuffRuntime 结算的
        /// 传统数值 Buff（Value != 0 的攻防/护盾类）自动去重，确保零重复叠加。
        /// </summary>
        public static EffectResolver BuildEffectResolverFromActiveBuffs(
            IReadOnlyList<BuffDefinition> activeBuffs,
            KeywordTextParser parser = null)
        {
            var resolver = new EffectResolver();
            if (activeBuffs == null || activeBuffs.Count == 0)
            {
                return resolver;
            }

            KeywordTextParser effectiveParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition buff = activeBuffs[i];
                if (buff == null || string.IsNullOrWhiteSpace(buff.Description))
                {
                    continue;
                }

                bool handledByLegacyStatOrRuntime = Math.Abs(buff.Value) > 1e-12;
                KeywordParseResult parsed = effectiveParser.Parse(buff.Description, maxExpandDepth: 0);
                for (int t = 0; t < parsed.Tokens.Count; t++)
                {
                    KeywordTextToken token = parsed.Tokens[t];
                    if (!token.IsKeyword
                        || !token.NumericValue.HasValue
                        || token.NumericValue.Value <= 0)
                    {
                        continue;
                    }

                    if (!KeywordDamageModifier.TryParseKind(token.Keyword.Id, out KeywordDamageModifierKind kind))
                    {
                        continue;
                    }

                    // 传统非零 Value 的攻防/护盾类 Buff 已由 ComputeUnitBonus 或 BattleBuffRuntime 结算，避免重复计算
                    if (handledByLegacyStatOrRuntime && IsLegacyStatOrShieldKind(kind))
                    {
                        continue;
                    }

                    double modifierValue = KeywordDamageModifier.IsPercentageKind(kind)
                        ? token.NumericValue.Value / 100.0
                        : token.NumericValue.Value;

                    TeamSide targetTeam = IsEnemyIncomingDebuffKind(kind)
                        ? TeamSide.Enemy
                        : TeamSide.Player;

                    resolver.AddTeamKeywordEffect(
                        token.Keyword.Id,
                        targetTeam,
                        modifierValue,
                        stacks: 1,
                        priority: 0,
                        catalog: effectiveParser.Catalog);
                }
            }

            return resolver;
        }

        private static bool IsLegacyStatOrShieldKind(KeywordDamageModifierKind kind)
        {
            return kind == KeywordDamageModifierKind.AttackUp
                || kind == KeywordDamageModifierKind.AttackDown
                || kind == KeywordDamageModifierKind.DefenseUp
                || kind == KeywordDamageModifierKind.DefenseDown
                || kind == KeywordDamageModifierKind.Shield;
        }

        private static bool IsEnemyIncomingDebuffKind(KeywordDamageModifierKind kind)
        {
            return kind == KeywordDamageModifierKind.DamageTakenUp
                || kind == KeywordDamageModifierKind.BlockRateDown
                || kind == KeywordDamageModifierKind.DefenseDown;
        }
    }
}
