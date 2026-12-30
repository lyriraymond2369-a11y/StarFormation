using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 角色立绘静态映射项（用于 Inspector 配置 UnitId -> Sprite）。
    /// </summary>
    [Serializable]
    public struct CharacterPortraitEntry
    {
        public string unitId;
        public Sprite portraitSprite;
    }

    /// <summary>
    /// 角色信息页视图（characterinfopage，T26.6 模块化重构）：
    /// - 顶部核心指标条：角色名、定位/元素/星级标签、综合评分与【星律】上限徽章（接入词条悬停解释）；
    /// - 中部四页签内容区 + 右侧竖向 Tab 栏（信息 / 基础属性 3-2-1 卡片网格 / 特殊属性与 5 项概念词条速查 / 资讯档案）；
    /// - 底部强化技能槽栏（普攻 / 被动 / 大招，保留 SkillSlotHoverRelay 完整技能说明与二级词条浮窗）；
    /// - 右侧 3 列 ScrollRect 角色池容器（动态绑定玩家已拥有 Roster）；
    /// - 完全兼容既有 Inspector 序列化字段、LeftViewMode 与 BuildStatsSummaryText 静态签名。
    /// </summary>
    public sealed partial class CharacterInfoPageView : MonoBehaviour
    {
        public const string PassiveSlotSimpleLabel = "被动";

        public enum LeftViewMode
        {
            Info = 0,
            Stats = 1
        }

        public enum DetailTabKind
        {
            Info = 0,
            BaseStats = 1,
            SpecialStats = 2,
            Dossier = 3
        }

        public enum SkillSlotKind
        {
            BasicAttack = 0,
            Passive = 1,
            Ultimate = 2
        }

        private static readonly string[] CoreConceptKeywordTokens =
        {
            "【星频】",
            "【星律】",
            "【星御】",
            "【七元法则】",
            "【共振】"
        };

        private static readonly Color DeepCardBg = new Color(0.043f, 0.071f, 0.125f, 0.96f);      // #0B1220
        private static readonly Color ElevatedCardBg = new Color(0.059f, 0.102f, 0.180f, 0.97f);
        private static readonly Color CyanAccent = new Color(0.133f, 0.827f, 0.933f, 1.0f);       // #22D3EE
        private static readonly Color AmberAccent = new Color(0.961f, 0.620f, 0.043f, 1.0f);      // #F59E0B
        private static readonly Color HpBarColor = new Color(0.204f, 0.827f, 0.600f, 1.0f);       // #34D399
        private static readonly Color AtkBarColor = new Color(0.973f, 0.443f, 0.443f, 1.0f);      // #F87171
        private static readonly Color DefBarColor = new Color(0.220f, 0.741f, 0.973f, 1.0f);      // #38BDF8
        private static readonly Color SpdBarColor = new Color(0.655f, 0.545f, 0.980f, 1.0f);      // #A78BFA
        private static readonly Color BarTrackBg = new Color(0.094f, 0.145f, 0.243f, 0.95f);

        private sealed class RosterItemBinding
        {
            public GameObject Root;
            public Button Button;
            public Image PortraitImage;
            public TMP_Text LabelText;
            public Image BorderImage;
            public string UnitId;
        }

        private sealed class VerticalTabButtonBinding
        {
            public DetailTabKind Kind;
            public Button Button;
            public Image Background;
            public Outline Border;
            public Image AccentStripe;
            public TMP_Text LabelText;
        }

        private sealed class StatBarCardBinding
        {
            public TMP_Text ValueText;
            public TMP_Text SubText;
            public RectTransform BarFillRect;
        }

        private sealed class RateBadgeBinding
        {
            public TMP_Text ValueText;
            public TMP_Text NoteText;
            public Outline Border;
        }

        [Header("Page Root & Header")]
        [SerializeField] private GameObject pageRoot;
        [SerializeField] private Button closeButton;

        [Header("Left Panel - Header & View Toggle")]
        [SerializeField] private TMP_Text displayNameText;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button viewToggleButton;
        [SerializeField] private TMP_Text viewToggleButtonLabel;
        [SerializeField] private GameObject infoPanelRoot;
        [SerializeField] private GameObject statsPanelRoot;

        [Header("Left Panel - Portrait & Fallback")]
        [SerializeField] private Image portraitImage;
        [SerializeField] private TMP_Text portraitFallbackNameText;

        [Header("Left Panel - Stats View")]
        [SerializeField] private TMP_Text statsSummaryText;

        [Header("Left Panel - Skill Hover Slots")]
        [SerializeField] private RectTransform basicAttackSlot;
        [SerializeField] private TMP_Text basicAttackSlotLabel;
        [SerializeField] private RectTransform passiveSlot;
        [SerializeField] private TMP_Text passiveSlotLabel;
        [SerializeField] private RectTransform ultimateSlot;
        [SerializeField] private TMP_Text ultimateSlotLabel;
        [SerializeField] private UnitHoverTooltipView hoverTooltipView;
        [SerializeField] private KeywordTooltipCardView conceptKeywordPopupCard;

        [Header("Right Panel - 3-Column Roster Scroll Pool")]
        [SerializeField] private ScrollRect rosterScrollRect;
        [SerializeField] private RectTransform rosterContentRoot;
        [SerializeField] private GridLayoutGroup rosterGridLayout;
        [SerializeField] private Button rosterItemTemplate;
        [SerializeField] private int rosterColumnCount = 3;

        [Header("Portrait Mapping (Optional)")]
        [SerializeField] private CharacterPortraitEntry[] portraitEntries;

        [Header("Selection Visual Palette")]
        [SerializeField] private Color itemNormalBorderColor = new Color(0.278f, 0.333f, 0.412f, 0.85f);
        [SerializeField] private Color itemSelectedBorderColor = new Color(0.220f, 0.741f, 0.973f, 1.0f);

        private readonly List<UnitTemplate> _roster = new List<UnitTemplate>();
        private readonly List<RosterItemBinding> _spawnedItems = new List<RosterItemBinding>();
        private readonly Dictionary<string, Sprite> _portraitLookup = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private readonly List<KeywordLinkHoverRelay> _linkHoverRelays = new List<KeywordLinkHoverRelay>();
        private readonly List<VerticalTabButtonBinding> _verticalTabs = new List<VerticalTabButtonBinding>();
        private readonly List<GameObject> _infoCustomKeywordCards = new List<GameObject>();
        private readonly List<Image> _starLawPipImages = new List<Image>();

        private Func<string, Sprite> _externalPortraitResolver;
        private LeftViewMode _currentViewMode = LeftViewMode.Info;
        private DetailTabKind _currentDetailTab = DetailTabKind.Info;
        private string _selectedUnitId;
        private bool _initialized;
        private bool _modularLayoutBuilt;
        private bool _skillSlotsEnhanced;

        // 动态构建的模块引用
        private KeywordTooltipCardView _runtimeConceptKeywordCard;
        private SkillSlotKind? _activeSkillSlotKind;
        private TMP_Text _activeKeywordLinkHost;
        private RectTransform _activeKeywordLinkViewport;
        private Action _activeKeywordLinkResetSilent;
        private string _activeKeywordTokenText;
        private TMP_Text _topUnitNameText;
        private TMP_Text _topMetaTagsText;
        private TMP_Text _topCombatRatingText;
        private TMP_Text _topStarLawBadgeText;
        private GameObject _infoDetailColumnRoot;
        private TMP_Text _infoRoleSummaryText;
        private Transform _infoCustomKeywordListRoot;
        private GameObject _modularStatsGridRoot;
        private StatBarCardBinding _hpStatCard;
        private StatBarCardBinding _atkStatCard;
        private StatBarCardBinding _defStatCard;
        private StatBarCardBinding _spdStatCard;
        private TMP_Text _starLawCardLabelText;
        private TMP_Text _starLawCardValueText;
        private TMP_Text _starLawCardSubText;
        private RateBadgeBinding _critRateBadge;
        private RateBadgeBinding _critResistBadge;
        private RateBadgeBinding _blockRateBadge;
        private RateBadgeBinding _pierceRateBadge;
        private GameObject _specialStatsPanelRoot;
        private TMP_Text _specialElementCardText;
        private TMP_Text _specialPassiveCardText;
        private GameObject _dossierPanelRoot;
        private TMP_Text _dossierHeaderText;
        private TMP_Text _dossierMetaText;
        private TMP_Text _dossierArchiveBodyText;
        private TMP_Text _ultimateSlotCostBadgeText;

        public event Action CloseRequested;
        public event Action<string> CharacterSelected;

        /// <summary>当前左侧视图模式（信息视图 / 数值视图，向后兼容）。</summary>
        public LeftViewMode CurrentViewMode => _currentViewMode;

        /// <summary>当前右侧竖向导航激活的详情页签（信息 / 基础属性 / 特殊属性 / 资讯）。</summary>
        public DetailTabKind CurrentDetailTab => _currentDetailTab;

        /// <summary>当前选中的角色 UnitId。</summary>
        public string SelectedUnitId => _selectedUnitId;

        /// <summary>页面当前是否处于显示状态。</summary>
        public bool IsVisible => (pageRoot != null ? pageRoot : gameObject).activeSelf;

        /// <summary>当前概念词条悬停浮卡是否处于可见状态。</summary>
        public bool IsConceptKeywordPopupVisible
        {
            get
            {
                KeywordTooltipCardView card = ResolveExistingConceptKeywordCard();
                return card != null && card.IsVisible;
            }
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void LateUpdate()
        {
            ValidateActiveTooltipsHover();
        }

        private void OnDisable()
        {
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();
        }

        private void OnDestroy()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(HandleCloseClicked);
            }

            if (viewToggleButton != null)
            {
                viewToggleButton.onClick.RemoveListener(HandleViewToggleClicked);
            }

            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                if (_verticalTabs[i] != null && _verticalTabs[i].Button != null)
                {
                    _verticalTabs[i].Button.onClick.RemoveAllListeners();
                }
            }

            _verticalTabs.Clear();
            ClearSpawnedRosterItems();
            ClearInfoCustomKeywordCards();

            if (_runtimeConceptKeywordCard != null)
            {
                DestroyObjectSafe(_runtimeConceptKeywordCard.gameObject);
                _runtimeConceptKeywordCard = null;
            }
        }

        /// <summary>
        /// 幂等初始化页面按钮、3 列网格布局、概念词条悬停监听、模块化多卡布局与底部 3 个技能悬停槽。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            if (pageRoot == null)
            {
                pageRoot = gameObject;
            }

            RebuildPortraitLookup();

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(HandleCloseClicked);
            }

            if (viewToggleButton != null)
            {
                viewToggleButton.onClick.AddListener(HandleViewToggleClicked);
            }

            if (rosterItemTemplate != null)
            {
                rosterItemTemplate.gameObject.SetActive(false);
            }

            if (statsSummaryText != null)
            {
                AttachKeywordLinkHoverRelay(statsSummaryText);
            }

            ConfigureRosterGridLayout();
            BindSkillHoverSlot(basicAttackSlot, basicAttackSlotLabel, SkillSlotKind.BasicAttack);
            BindSkillHoverSlot(passiveSlot, passiveSlotLabel, SkillSlotKind.Passive);
            BindSkillHoverSlot(ultimateSlot, ultimateSlotLabel, SkillSlotKind.Ultimate);
            ConfigurePassiveSlotMinimalDisplay();
            BuildModularLayoutIfNeeded();
            EnhanceSkillSlotsVisuals();

            SelectDetailTab(DetailTabKind.Info);
        }

        /// <summary>
        /// 注入外部悬停浮窗视图（仅在 Inspector 未连线 hoverTooltipView 时作为空值兜底）。
        /// </summary>
        public void SetHoverTooltipViewIfMissing(UnitHoverTooltipView fallbackTooltipView)
        {
            if (hoverTooltipView == null && fallbackTooltipView != null)
            {
                hoverTooltipView = fallbackTooltipView;
            }
        }

        /// <summary>
        /// 打开角色信息页并动态绑定当前玩家已拥有的 Roster。
        /// </summary>
        public void Open(
            IReadOnlyList<UnitTemplate> roster,
            string initialSelectedUnitId = null,
            Func<string, Sprite> portraitResolver = null)
        {
            InitializeIfNeeded();
            _externalPortraitResolver = portraitResolver;

            BindRoster(roster, initialSelectedUnitId);
            SelectDetailTab(DetailTabKind.Info);

            if (pageRoot != null)
            {
                pageRoot.SetActive(true);
                if (pageRoot.transform.parent != null)
                {
                    pageRoot.transform.SetAsLastSibling();
                }
            }

            if (rosterScrollRect != null)
            {
                rosterScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        /// <summary>
        /// 关闭角色信息页并隐藏可能残留的悬停浮窗与词条解释卡。
        /// </summary>
        public void Close()
        {
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();

            if (pageRoot != null)
            {
                pageRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 设置页面显隐。
        /// </summary>
        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();

            if (!visible)
            {
                Close();
                return;
            }

            if (pageRoot != null)
            {
                pageRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 动态绑定玩家已拥有角色列表到右侧 3 列 ScrollRect 容器，并选中目标角色（默认首位）。
        /// </summary>
        public void BindRoster(IReadOnlyList<UnitTemplate> roster, string selectedUnitId = null)
        {
            InitializeIfNeeded();
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();

            _roster.Clear();
            if (roster != null)
            {
                for (int i = 0; i < roster.Count; i++)
                {
                    if (roster[i] != null)
                    {
                        _roster.Add(roster[i]);
                    }
                }
            }

            RebuildRosterItems();

            if (_roster.Count == 0)
            {
                _selectedUnitId = null;
                RenderEmptyLeftPanel();
                return;
            }

            string targetId = !string.IsNullOrWhiteSpace(selectedUnitId) && ContainsUnit(selectedUnitId)
                ? selectedUnitId
                : _roster[0].UnitId;

            SelectUnit(targetId);
        }

        /// <summary>
        /// 切换左侧当前选中角色并刷新立绘/回退名称、模块化多卡内容与右侧高亮。
        /// </summary>
        public void SelectUnit(string unitId)
        {
            InitializeIfNeeded();
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();

            UnitTemplate selected = FindUnit(unitId);
            if (selected == null)
            {
                _selectedUnitId = null;
                RenderEmptyLeftPanel();
                RefreshRosterItemSelectionVisuals();
                return;
            }

            _selectedUnitId = selected.UnitId;
            RenderSelectedUnit(selected);
            RefreshRosterItemSelectionVisuals();
            CharacterSelected?.Invoke(_selectedUnitId);
        }

        /// <summary>
        /// 切换左侧信息视图与数值视图（与右侧竖向 Tab 栏保持同步）。
        /// </summary>
        public void ToggleViewMode()
        {
            InitializeIfNeeded();
            LeftViewMode nextMode = _currentViewMode == LeftViewMode.Info
                ? LeftViewMode.Stats
                : LeftViewMode.Info;
            ApplyViewMode(nextMode);
        }

        /// <summary>
        /// 显式设置左侧视图模式（信息视图 / 数值视图，向后兼容）。
        /// </summary>
        public void ApplyViewMode(LeftViewMode mode)
        {
            SelectDetailTab(mode == LeftViewMode.Stats ? DetailTabKind.BaseStats : DetailTabKind.Info);
        }

        /// <summary>
        /// 切换右侧竖向导航页签（信息 / 基础属性 / 特殊属性 / 资讯）。
        /// </summary>
        public void SelectDetailTab(DetailTabKind tab)
        {
            _currentDetailTab = tab;
            if (tab == DetailTabKind.Info)
            {
                _currentViewMode = LeftViewMode.Info;
            }
            else if (tab == DetailTabKind.BaseStats)
            {
                _currentViewMode = LeftViewMode.Stats;
            }

            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();

            if (infoPanelRoot != null)
            {
                infoPanelRoot.SetActive(tab == DetailTabKind.Info);
            }

            if (statsPanelRoot != null)
            {
                statsPanelRoot.SetActive(tab == DetailTabKind.BaseStats);
            }

            if (_specialStatsPanelRoot != null)
            {
                _specialStatsPanelRoot.SetActive(tab == DetailTabKind.SpecialStats);
            }

            if (_dossierPanelRoot != null)
            {
                _dossierPanelRoot.SetActive(tab == DetailTabKind.Dossier);
            }

            if (viewToggleButtonLabel != null)
            {
                viewToggleButtonLabel.text = _currentViewMode == LeftViewMode.Info
                    ? "切换数值视图"
                    : "切换信息视图";
            }

            RefreshVerticalTabVisuals();
        }

        /// <summary>
        /// 按 UnitId 解析角色详情大图 Sprite（优先外部解析器与 Inspector 映射表，未提供时自动回退至 CharacterPortraitLibrary.LoadPortrait）。
        /// </summary>
        public Sprite ResolvePortraitSprite(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            Sprite configured = ResolveConfiguredPortraitSprite(unitId);
            if (configured != null)
            {
                return configured;
            }

            return CharacterPortraitLibrary.LoadPortrait(unitId);
        }

        /// <summary>
        /// 按 UnitId 解析角色列表小头像 Sprite（优先自动加载 CharacterPortraitLibrary.LoadAvatar，未命中时回退显式映射）。
        /// </summary>
        public Sprite ResolveAvatarSprite(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            Sprite avatar = CharacterPortraitLibrary.LoadAvatar(unitId);
            if (avatar != null)
            {
                return avatar;
            }

            return ResolveConfiguredPortraitSprite(unitId);
        }

        private Sprite ResolveConfiguredPortraitSprite(string unitId)
        {
            if (_externalPortraitResolver != null)
            {
                Sprite resolved = _externalPortraitResolver(unitId);
                if (resolved != null)
                {
                    return resolved;
                }
            }

            _portraitLookup.TryGetValue(unitId.Trim(), out Sprite configured);
            return configured;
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

        private static void DestroyObjectSafe(GameObject target)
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

        private bool ContainsUnit(string unitId)
        {
            return FindUnit(unitId) != null;
        }

        private static RarityTier ResolveEffectiveRarity(UnitTemplate unit, CharacterProfile profile)
        {
            if (unit != null && unit.Rarity != RarityTier.OneStar)
            {
                return unit.Rarity;
            }

            return profile != null ? profile.Rarity : RarityTier.OneStar;
        }

        private UnitTemplate FindUnit(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_roster[i].UnitId, unitId))
                {
                    return _roster[i];
                }
            }

            return null;
        }
    }
}
