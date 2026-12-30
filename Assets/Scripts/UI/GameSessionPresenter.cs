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
    public sealed partial class GameSessionPresenter : MonoBehaviour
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

        [Header("T55 Narrative Dialogue Box (Optional)")]
        [SerializeField] private DialogueBoxView dialogueBoxView;

        [Header("T61 Character Draft View (Optional)")]
        [SerializeField] private CharacterDraftView characterDraftView;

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
        private bool _pendingNextActAfterResultModal;
        private string _pendingNextActMapId;
        private RunProgressionState _runProgression = new RunProgressionState();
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
        private CharacterDraftService _characterDraftService;
        private bool _characterDraftEventsBound;
        private bool _useInteractiveCharacterDraft;
        private Action _pendingAfterCharacterDraftAction;
        private BuffResonanceStageDefinition _activeResonanceModalStage;
        private Action _pendingAfterResonanceAction;
        private SessionPageType? _resonanceReturnPage;
        private int _shopPlaceholderCurrency = 120;
        private bool _combatFeedbackEnabled = true;
        private RoomUiRouter _roomUiRouter;
        private RoomSession _activeRoomSession;
        private CombatRoomUiAdapter _activeCombatRoomAdapter;
        private EventRoomUiAdapter _activeEventRoomAdapter;
        private int _activeEventLayerNumber;
        private int _activeEventTotalLayers;
        private MapNodeData _activeEventNode;
        private ShopRoomController _activeShopRoomController;
        private int _activeShopLayerNumber;
        private int _activeShopTotalLayers;
        private MapNodeData _activeShopNode;
        private RestRoomController _activeRestRoomController;
        private readonly ShopBuffFusionService _shopBuffFusionService = new ShopBuffFusionService();
        private readonly NextBattlePrepState _nextBattlePrepState = new NextBattlePrepState();
        private readonly HashSet<string> _seenNarrativeThreads = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _recentOfferedBuffIds = new HashSet<string>(StringComparer.Ordinal);
        private int _noRelicStreakCount;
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

        /// <summary>T49/T59 当前局星尘货币余额（供商店购买与事件结算共用）。</summary>
        public int ShopCurrency => _shopPlaceholderCurrency;

        /// <summary>T49/T59 当前激活的商店房间控制器（非商店页时为 null）。</summary>
        public ShopRoomController ActiveShopRoomController => _activeShopRoomController;

        /// <summary>T67 当前激活的休整房间控制器（非休整页时为 null）。</summary>
        public RestRoomController ActiveRestRoomController => _activeRestRoomController;

        /// <summary>T69/T78 当前局共享的 Buff 融合服务（商店递增计次，休整区免扣星尘且不计次）。</summary>
        public ShopBuffFusionService ShopBuffFusionService => _shopBuffFusionService;

        /// <summary>T67 待注入下一场战斗的临时战备增益容器（战后自动清除）。</summary>
        public NextBattlePrepState NextBattlePrepState => _nextBattlePrepState;

        /// <summary>T29.3 当前房间透传的 BGM 键名。</summary>
        public string ActiveRoomBgmKey => _activeRoomBgmKey;

        /// <summary>T85 多幕推进与终局状态契约（维护 ActOrder、已击败关底 Boss、虚无侵蚀度与四重结局）。</summary>
        public RunProgressionState RunProgression => _runProgression;

        /// <summary>T29.3 事件结算产出的重定向目标房间 ID（无重定向时为 null）。</summary>
        public string PendingRedirectRoomId => _pendingRedirectRoomId;

        /// <summary>T77 当前是否正处于单选项系列共鸣弹窗待领取状态。</summary>
        public bool IsResonanceChoiceActive => _activeResonanceModalStage != null;

        /// <summary>T77 当前展示中的单选项共鸣阶梯定义（未激活共鸣弹窗时为 null）。</summary>
        public BuffResonanceStageDefinition ActiveResonanceModalStage => _activeResonanceModalStage;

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

        /// <summary>T55 通用底部立绘对话框视图引用（只读，未挂载时为 null）。</summary>
        public DialogueBoxView DialogueBox => dialogueBoxView;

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
            if (dialogueBoxView != null)
            {
                dialogueBoxView.SetFontSource(mainBattleView.FontSourceText);
                dialogueBoxView.InitializeIfNeeded();
                dialogueBoxView.Hide();
            }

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
            _pendingNextActAfterResultModal = false;
            _pendingNextActMapId = null;
            _runProgression = new RunProgressionState();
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
            dialogueBoxView?.Hide();
            characterDraftView?.SetVisible(false);
            _characterDraftService = null;
            _pendingAfterCharacterDraftAction = null;
            _nextBattlePrepState.Clear();
            _shopBuffFusionService.ResetCompletedFusionsCount();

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

        /// <summary>T61 是否启用交互式开局 4×3 选 1 与战后选角界面（从标题页“开始游戏”进入时自动开启）。</summary>
        public bool UseInteractiveCharacterDraft
        {
            get => _useInteractiveCharacterDraft;
            set => _useInteractiveCharacterDraft = value;
        }

        /// <summary>T61 当前激活的选角色核心状态机（无进行中选角时可为 null）。</summary>
        public CharacterDraftService ActiveCharacterDraftService => _characterDraftService;

        /// <summary>T61 当前绑定的运行时选角色视图。</summary>
        public CharacterDraftView CharacterDraftView => characterDraftView;

        /// <summary>T61 当前是否正处于选角色阶段（开局 4 轮或战后 1 轮）。</summary>
        public bool IsCharacterDraftActive => _characterDraftService != null && _characterDraftService.IsActive;

        /// <summary>动态绑定或替换 T61 选角色视图（支持场景预绑定与测试注入）。</summary>
        public void SetCharacterDraftView(CharacterDraftView view)
        {
            if (ReferenceEquals(characterDraftView, view))
            {
                return;
            }

            UnbindCharacterDraftEvents();
            characterDraftView = view;
            if (characterDraftView != null && mainBattleView != null)
            {
                characterDraftView.SetFontSource(mainBattleView.FontSourceText);
            }

            if (isActiveAndEnabled)
            {
                BindCharacterDraftEvents();
            }
        }

        /// <summary>
        /// 动态绑定或替换 T55 通用底部对话框视图（支持场景预绑定与测试注入）。
        /// </summary>
        public void SetDialogueBoxView(DialogueBoxView view)
        {
            dialogueBoxView = view;
            if (dialogueBoxView != null && mainBattleView != null)
            {
                dialogueBoxView.SetFontSource(mainBattleView.FontSourceText);
            }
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

            dialogueBoxView?.Hide();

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

            if (targetPage == SessionPageType.Event && dialogueBoxView != null)
            {
                TryPlayActiveEventIntroDialogue(HandleActiveEventIntroDialogueCompleted);
            }

            if (previous != targetPage)
            {
                ActivePageChanged?.Invoke(previous, targetPage);
            }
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

        private void InitializeSessionCoreServices(int sessionSeed, bool emptyStarterRoster = false)
        {
            StopPlaybackIfRunning();
            DetachStageManagerEvents();

            _isBattlePlaying = false;
            _skipRequested = false;
            _pendingNextStageAfterResultModal = false;
            _pendingNextActAfterResultModal = false;
            _pendingNextActMapId = null;
            _runProgression = new RunProgressionState();
            _selectedRosterUnitId = null;
            _displayedOverloadStacks = 0;
            _displayedBossPhase = null;
            _lastSessionSeed = sessionSeed;
            _pendingRewardBundle = null;
            _shopPlaceholderCurrency = 120;
            _nextBattlePrepState.Clear();
            _shopBuffFusionService.ResetCompletedFusionsCount();
            _characterDraftService = null;
            _pendingAfterCharacterDraftAction = null;
            characterDraftView?.SetVisible(false);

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

            IReadOnlyList<UnitTemplate> starterRoster = emptyStarterRoster
                ? Array.Empty<UnitTemplate>()
                : RollStarterRosterWithFrontlineGuarantee(
                    _characterCatalog.CreateUnitTemplates(),
                    _random,
                    _config,
                    StarterTeamSize);
            _draftService = new SpriteDraftService(starterRoster, _random, _config);
            _buffSystem = new BuffSystem(BuildSessionBuffPool(), _random);
            _activeResonanceModalStage = null;
            _pendingAfterResonanceAction = null;
            _resonanceReturnPage = null;
            _battleBuffRuntime = new BattleBuffRuntime(_buffSystem);
            _effectResolver = new EffectResolver();

            DeployInitialStarterFormation();

            mainBattleView?.HideAllModals();
            dialogueBoxView?.Hide();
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
            TryPlayCombatHookDialogue(DialogueHookTiming.OnEncounter);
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
        /// 构建实战关间 Buff 池：
        /// 1) 当默认 Buff 池为空时安全返回空池；
        /// 2) 当默认 Buff 池为新版 Schema v2 系列 Buff 池（含 IsSeriesBuff 条目）时直接返回该池（不混入旧版 v1 关键词垫片）；
        /// 3) 当回退至内置旧版 v1 Buff 池时保留并追加关键词驱动的 EffectResolver 专属 Buff（保持既有 v1 回归单测兼容）。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> BuildSessionBuffPool()
        {
            IReadOnlyList<BuffDefinition> basePool = BuffCatalog.CreateDefaultPool();
            if (basePool == null || basePool.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            for (int i = 0; i < basePool.Count; i++)
            {
                if (basePool[i] != null && basePool[i].IsSeriesBuff)
                {
                    return basePool;
                }
            }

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
                if (buff == null || buff.IsSeriesBuff || string.IsNullOrWhiteSpace(buff.Description))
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
