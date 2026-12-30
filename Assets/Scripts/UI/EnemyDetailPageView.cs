using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 敌方（或任意单阵营）九宫格阵位只读快照，供 <see cref="EnemyDetailPageView"/> 展示 3x3 阵法与模块化属性详情。
    /// 完全位于 StarGrid.UI 表现层，不侵入 StarGrid.Core。
    /// </summary>
    public sealed class UnitPlacementInfo
    {
        public string UnitId { get; }
        public int SlotIndex { get; }
        public RoleType RoleType { get; }
        public TeamSide TeamSide { get; }
        public int MaxHp { get; }
        public int CurrentHp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public int Speed { get; }
        public bool IsAlive { get; }
        public bool IsBoss { get; }
        public RarityTier Rarity { get; }
        public ElementType Element { get; }
        public double CritRate { get; }
        public double CritResist { get; }
        public double BlockRate { get; }
        public double PierceRate { get; }
        public int MaxUltimatePoints { get; }
        public int CurrentUltimatePoints { get; }
        public int CurrentShield { get; }
        public Sprite PortraitSprite { get; }

        public UnitPlacementInfo(
            string unitId,
            int slotIndex,
            RoleType roleType,
            int maxHp,
            int attack,
            int defense,
            int speed,
            int? currentHp = null,
            bool? isAlive = null,
            bool isBoss = false,
            RarityTier rarity = RarityTier.OneStar,
            ElementType element = ElementType.None,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            int currentUltimatePoints = 0,
            int currentShield = 0,
            Sprite portraitSprite = null,
            TeamSide teamSide = TeamSide.Enemy)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                throw new ArgumentException("UnitId cannot be null or whitespace.", nameof(unitId));
            }

            if (slotIndex < GridSlotMapping.MinSlotIndex || slotIndex > GridSlotMapping.MaxSlotIndex)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(slotIndex),
                    slotIndex,
                    $"SlotIndex must be in range [{GridSlotMapping.MinSlotIndex}, {GridSlotMapping.MaxSlotIndex}].");
            }

            UnitId = unitId.Trim();
            SlotIndex = slotIndex;
            RoleType = roleType;
            TeamSide = teamSide;
            MaxHp = Math.Max(1, maxHp);
            int resolvedCurrentHp = currentHp.HasValue ? Math.Max(0, Math.Min(MaxHp, currentHp.Value)) : MaxHp;
            CurrentHp = resolvedCurrentHp;
            Attack = Math.Max(0, attack);
            Defense = Math.Max(0, defense);
            Speed = Math.Max(0, speed);
            IsAlive = isAlive ?? (resolvedCurrentHp > 0);
            IsBoss = isBoss || IsBossIdentifier(UnitId);
            Rarity = rarity;
            Element = element;
            CritRate = critRate ?? CharacterBase.GetDefaultCritRate(roleType);
            CritResist = critResist ?? CharacterBase.GetDefaultCritResist(roleType);
            BlockRate = blockRate ?? CharacterBase.GetDefaultBlockRate(roleType);
            PierceRate = pierceRate ?? CharacterBase.GetDefaultPierceRate(roleType);
            MaxUltimatePoints = maxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(roleType);
            CurrentUltimatePoints = Math.Max(0, currentUltimatePoints);
            CurrentShield = Math.Max(0, currentShield);
            PortraitSprite = portraitSprite;
        }

        /// <summary>
        /// 从运行时 <see cref="ICharacterBase"/> 实体直接投影构建阵位快照。
        /// </summary>
        public static UnitPlacementInfo FromCharacter(
            ICharacterBase unit,
            bool isBoss = false,
            RarityTier? rarityOverride = null,
            Sprite portraitSprite = null)
        {
            if (unit == null)
            {
                throw new ArgumentNullException(nameof(unit));
            }

            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            bool resolvedBoss = isBoss || IsBossIdentifier(unit.InstanceId);
            RarityTier resolvedRarity = rarityOverride
                ?? (resolvedBoss
                    ? RarityTier.ThreeStar
                    : (profile != null ? profile.Rarity : RarityTier.OneStar));
            ElementType resolvedElement = unit.Element != ElementType.None
                ? unit.Element
                : (profile != null ? profile.Element : ElementType.None);

            return new UnitPlacementInfo(
                unitId: unit.InstanceId,
                slotIndex: unit.SlotIndex,
                roleType: unit.RoleType,
                maxHp: unit.MaxHp,
                attack: unit.Attack,
                defense: unit.Defense,
                speed: unit.Speed,
                currentHp: unit.CurrentHp,
                isAlive: unit.IsAlive,
                isBoss: resolvedBoss,
                rarity: resolvedRarity,
                element: resolvedElement,
                critRate: unit.CritRate,
                critResist: unit.CritResist,
                blockRate: unit.BlockRate,
                pierceRate: unit.PierceRate,
                maxUltimatePoints: unit.MaxUltimatePoints,
                currentUltimatePoints: unit.CurrentUltimatePoints,
                currentShield: unit.CurrentShield,
                portraitSprite: portraitSprite,
                teamSide: unit.TeamSide);
        }

        private static bool IsBossIdentifier(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            return unitId.IndexOf("BOSS", StringComparison.OrdinalIgnoreCase) >= 0
                || unitId.IndexOf("主脑", StringComparison.Ordinal) >= 0;
        }
    }

    /// <summary>
    /// T27.1 敌人详情全屏覆盖页（1920x1200，左 3x3 敌方阵法 + 右模块化详情框）：
    /// - 沿用 TacticalUiTheme 深蓝底（#0B1220），敌方强调色偏红橙/琥珀金（#F97316 / #F87171 / #F59E0B）；
    /// - 左侧 38% 宽：敌方列主序 3x3 九宫格阵法（前排 1-3 / 中排 4-6 / 后排 7-9），点击在阵敌人高亮并切换右侧详情；
    /// - 右侧 62% 宽：顶部核心指标条（含可悬停【星律】徽章）+ 中部 4 页签（信息 / 基础属性 3-2-1 网格 / 特殊属性与 5 项核心概念速查 / 资讯档案）+ 右侧竖向 Tab 栏 + 底部 3 技能槽（普攻 / 被动 / 大招，悬停弹出完整说明与二级词条浮窗）；
    /// - 严禁使用 \u25B6，统一使用 ASCII '>' 或中文。
    /// </summary>
    public sealed partial class EnemyDetailPageView : MonoBehaviour
    {
        public enum DetailTab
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

        // 敌方专属深空科幻色板（#0B1220 深蓝底 + 红橙/琥珀金敌方阵营强调）
        private static readonly Color DeepBlueBg = new Color(0.043f, 0.071f, 0.125f, 0.97f);          // #0B1220
        private static readonly Color ElevatedCardBg = new Color(0.063f, 0.098f, 0.169f, 0.97f);
        private static readonly Color EnemyOrangeAccent = new Color(0.976f, 0.451f, 0.086f, 1.0f);    // #F97316
        private static readonly Color EnemyCrimsonAccent = new Color(0.973f, 0.443f, 0.443f, 1.0f);   // #F87171
        private static readonly Color EnemyAmberAccent = new Color(0.961f, 0.620f, 0.043f, 1.0f);     // #F59E0B
        private static readonly Color EnemySelectedFill = new Color(0.286f, 0.118f, 0.118f, 0.98f);
        private static readonly Color EnemyOccupiedFill = new Color(0.145f, 0.086f, 0.125f, 0.96f);
        private static readonly Color EnemyBossFill = new Color(0.235f, 0.078f, 0.106f, 0.97f);
        private static readonly Color EnemyEmptyFill = new Color(0.039f, 0.063f, 0.114f, 0.72f);
        private static readonly Color EnemyEmptyBorder = new Color(0.220f, 0.290f, 0.392f, 0.45f);
        private static readonly Color HpBarColor = new Color(0.973f, 0.443f, 0.443f, 1.0f);           // #F87171
        private static readonly Color AtkBarColor = new Color(0.976f, 0.451f, 0.086f, 1.0f);          // #F97316
        private static readonly Color DefBarColor = new Color(0.961f, 0.620f, 0.043f, 1.0f);          // #F59E0B
        private static readonly Color SpdBarColor = new Color(0.655f, 0.545f, 0.980f, 1.0f);          // #A78BFA
        private static readonly Color BarTrackBg = new Color(0.094f, 0.145f, 0.243f, 0.95f);

        private sealed class GridCellBinding
        {
            public int SlotIndex;
            public Button Button;
            public Image Background;
            public Outline Border;
            public Image AccentBar;
            public Image PortraitImage;
            public TMP_Text SlotTagText;
            public TMP_Text NameText;
            public TMP_Text MetaText;
            public TMP_Text HpText;
            public RectTransform HpBarFill;
            public GameObject HpBarRoot;
            public UnitPlacementInfo BoundEnemy;
        }

        private sealed class VerticalTabBinding
        {
            public DetailTab Tab;
            public Button Button;
            public Image Background;
            public Outline Border;
            public Image ActiveStripe;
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

        private sealed class SkillSlotBinding
        {
            public SkillSlotKind Kind;
            public RectTransform RootRect;
            public TMP_Text NameText;
            public TMP_Text SubBadgeText;
        }

        [Header("Optional External References")]
        [SerializeField] private UnitHoverTooltipView hoverTooltipView;
        [SerializeField] private KeywordTooltipCardView conceptKeywordPopupCard;
        [SerializeField] private TMP_Text fontSourceText;

        private readonly List<UnitPlacementInfo> _enemyPlacements = new List<UnitPlacementInfo>();
        private readonly Dictionary<int, UnitPlacementInfo> _placementBySlot = new Dictionary<int, UnitPlacementInfo>(GridSlotMapping.SlotCount);
        private readonly Dictionary<int, GridCellBinding> _gridCells = new Dictionary<int, GridCellBinding>(GridSlotMapping.SlotCount);
        private readonly List<VerticalTabBinding> _verticalTabs = new List<VerticalTabBinding>(4);
        private readonly List<Image> _starLawPips = new List<Image>(6);
        private readonly List<GameObject> _infoCustomKeywordCards = new List<GameObject>();
        private readonly List<KeywordLinkHoverRelay> _linkHoverRelays = new List<KeywordLinkHoverRelay>();
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);

        private Func<string, CharacterProfile> _profileResolver;
        private KeywordTooltipCardView _runtimeConceptKeywordCard;
        private KeywordTooltipCardView _runtimeSkillFallbackCard;
        private SkillSlotKind? _activeSkillSlotKind;
        private TMP_Text _activeKeywordLinkHost;
        private RectTransform _activeKeywordLinkViewport;
        private Action _activeKeywordLinkResetSilent;
        private string _activeKeywordTokenText;

        private bool _initialized;
        private string _stageTitle = string.Empty;
        private string _selectedUnitId;
        private DetailTab _currentTab = DetailTab.Info;

        // 顶部栏
        private TMP_Text _headerTitleText;
        private TMP_Text _headerSubText;
        private Button _closeButton;

        // 左侧 3x3 阵法区
        private TMP_Text _formationSummaryText;

        // 右侧顶部核心指标条
        private TMP_Text _topEnemyNameText;
        private TMP_Text _topMetaBadgesText;
        private TMP_Text _topStarLawBadgeText;

        // 右侧 4 个页签根节点与绑定
        private GameObject _infoTabRoot;
        private Image _infoPortraitImage;
        private TMP_Text _infoPortraitFallbackText;
        private TMP_Text _infoPositioningText;
        private Transform _infoCustomKeywordListRoot;

        private GameObject _baseStatsTabRoot;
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

        private GameObject _specialStatsTabRoot;
        private TMP_Text _specialElementCardText;
        private TMP_Text _specialPassiveCardText;

        private GameObject _dossierTabRoot;
        private TMP_Text _dossierHeaderText;
        private TMP_Text _dossierMetaText;
        private TMP_Text _dossierArchiveBodyText;

        // 底部 3 个技能槽
        private SkillSlotBinding _basicAttackSlot;
        private SkillSlotBinding _passiveSlot;
        private SkillSlotBinding _ultimateSlot;

        public event Action CloseRequested;
        public event Action<string> EnemySelected;

        /// <summary>页面当前是否处于可见状态。</summary>
        public bool IsVisible => gameObject.activeSelf;

        /// <summary>当前选中的敌方 UnitId（无敌人时为 null）。</summary>
        public string SelectedUnitId => _selectedUnitId;

        /// <summary>当前激活的详情页签。</summary>
        public DetailTab CurrentTab => _currentTab;

        /// <summary>当前已渲染在 3x3 阵法中的敌方单位数量。</summary>
        public int RenderedEnemyCount => _placementBySlot.Count;

        /// <summary>当前显示的关卡/节点标题。</summary>
        public string CurrentStageTitle => _stageTitle;

        /// <summary>当前概念词条解释浮卡是否可见。</summary>
        public bool IsConceptKeywordPopupVisible
        {
            get
            {
                KeywordTooltipCardView card = ResolveExistingConceptKeywordCard();
                return card != null && card.IsVisible;
            }
        }

        /// <summary>当前顶部【星律】徽章富文本内容（只读，便于核验词条链接）。</summary>
        public string DisplayedTopStarLawText => _topStarLawBadgeText != null ? _topStarLawBadgeText.text : string.Empty;

        /// <summary>当前特殊属性页签元素卡富文本内容（只读）。</summary>
        public string DisplayedSpecialElementText => _specialElementCardText != null ? _specialElementCardText.text : string.Empty;

        /// <summary>当前特殊属性页签被动卡富文本内容（只读）。</summary>
        public string DisplayedSpecialPassiveText => _specialPassiveCardText != null ? _specialPassiveCardText.text : string.Empty;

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
            HideAllHoverPopups();
        }

        private void OnDestroy()
        {
            if (_closeButton != null)
            {
                _closeButton.onClick.RemoveListener(HandleCloseClicked);
            }

            foreach (GridCellBinding cell in _gridCells.Values)
            {
                if (cell != null && cell.Button != null)
                {
                    cell.Button.onClick.RemoveAllListeners();
                }
            }

            _gridCells.Clear();

            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                if (_verticalTabs[i] != null && _verticalTabs[i].Button != null)
                {
                    _verticalTabs[i].Button.onClick.RemoveAllListeners();
                }
            }

            _verticalTabs.Clear();
            ClearInfoCustomKeywordCards();

            if (_runtimeConceptKeywordCard != null)
            {
                DestroyObjectSafe(_runtimeConceptKeywordCard.gameObject);
                _runtimeConceptKeywordCard = null;
            }

            if (_runtimeSkillFallbackCard != null)
            {
                DestroyObjectSafe(_runtimeSkillFallbackCard.gameObject);
                _runtimeSkillFallbackCard = null;
            }
        }

        /// <summary>
        /// 注入中文字体源（应在 InitializeIfNeeded 前调用，或调用后自动同步所有子节点字体）。
        /// </summary>
        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            if (_initialized && source != null)
            {
                TacticalUiTheme.ApplyFontToHierarchy(gameObject, source);
            }
        }

        /// <summary>
        /// 注入共享的技能悬停浮窗（若未在 Inspector 配置）。
        /// </summary>
        public void SetHoverTooltipViewIfMissing(UnitHoverTooltipView tooltipView)
        {
            if (hoverTooltipView == null && tooltipView != null)
            {
                hoverTooltipView = tooltipView;
            }
        }

        /// <summary>
        /// 幂等构建 1920x1200 全屏敌人详情界面（左 3x3 敌方阵法 + 右模块化详情框）。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            BuildLayout();
        }

        /// <summary>
        /// 打开敌人详情界面并绑定当前关卡敌方 3x3 阵位数据。
        /// 默认选中首个在阵/存活敌人（若有 Boss 优先选中 Boss）。
        /// </summary>
        public void Open(
            string stageTitle,
            IReadOnlyList<UnitPlacementInfo> enemyPlacements,
            Func<string, CharacterProfile> profileResolver = null)
        {
            InitializeIfNeeded();
            HideAllHoverPopups();

            _stageTitle = string.IsNullOrWhiteSpace(stageTitle) ? "敌方星阵详情" : stageTitle.Trim();
            _profileResolver = profileResolver;
            _enemyPlacements.Clear();
            _placementBySlot.Clear();

            if (enemyPlacements != null)
            {
                for (int i = 0; i < enemyPlacements.Count; i++)
                {
                    UnitPlacementInfo placement = enemyPlacements[i];
                    if (placement == null)
                    {
                        continue;
                    }

                    if (placement.SlotIndex < GridSlotMapping.MinSlotIndex || placement.SlotIndex > GridSlotMapping.MaxSlotIndex)
                    {
                        continue;
                    }

                    _enemyPlacements.Add(placement);
                    _placementBySlot[placement.SlotIndex] = placement;
                }
            }

            if (_headerTitleText != null)
            {
                _headerTitleText.text = $"<color=#F97316>></color> {_stageTitle}";
            }

            int aliveCount = CountAliveEnemies();
            if (_headerSubText != null)
            {
                _headerSubText.text = $"ENEMY FORMATION INTEL // 在阵敌军 {_placementBySlot.Count} 名（存活 {aliveCount}）";
            }

            if (_formationSummaryText != null)
            {
                _formationSummaryText.text = $"敌方九宫格阵法  |  前排 1-3 · 中排 4-6 · 后排 7-9  |  共 {_placementBySlot.Count} 名";
            }

            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            UnitPlacementInfo defaultSelection = ResolveDefaultSelectedEnemy();
            _selectedUnitId = defaultSelection != null ? defaultSelection.UnitId : null;
            _currentTab = DetailTab.Info;

            RefreshFormationGrid();
            SwitchTab(_currentTab);
            RenderSelectedEnemyDetail();
        }

        /// <summary>
        /// 便捷重载：直接传入运行时 <see cref="ICharacterBase"/> 敌方列表打开敌人详情界面。
        /// </summary>
        public void Open(
            string stageTitle,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Func<string, CharacterProfile> profileResolver = null)
        {
            var placements = new List<UnitPlacementInfo>();
            if (enemyUnits != null)
            {
                for (int i = 0; i < enemyUnits.Count; i++)
                {
                    ICharacterBase unit = enemyUnits[i];
                    if (unit != null)
                    {
                        placements.Add(UnitPlacementInfo.FromCharacter(unit));
                    }
                }
            }

            Open(stageTitle, placements, profileResolver);
        }

        /// <summary>
        /// 关闭敌人详情界面并自动隐藏所有残留悬停浮窗。
        /// </summary>
        public void Close()
        {
            HideAllHoverPopups();
            gameObject.SetActive(false);
        }

        /// <summary>
        /// 按 UnitId 选中在阵敌人并刷新左侧高亮与右侧模块化详情。
        /// </summary>
        public bool SelectUnitById(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            UnitPlacementInfo target = FindEnemyById(unitId.Trim());
            if (target == null)
            {
                return false;
            }

            HideAllHoverPopups();
            _selectedUnitId = target.UnitId;
            RefreshFormationGridSelectionVisuals();
            RenderSelectedEnemyDetail();
            EnemySelected?.Invoke(_selectedUnitId);
            return true;
        }

        /// <summary>
        /// 切换右侧详情模块页签（信息 / 基础属性 / 特殊属性 / 资讯），切换时自动隐藏残留浮窗。
        /// </summary>
        public void SwitchTab(DetailTab tab)
        {
            InitializeIfNeeded();
            HideAllHoverPopups();
            _currentTab = tab;

            if (_infoTabRoot != null)
            {
                _infoTabRoot.SetActive(tab == DetailTab.Info);
            }

            if (_baseStatsTabRoot != null)
            {
                _baseStatsTabRoot.SetActive(tab == DetailTab.BaseStats);
            }

            if (_specialStatsTabRoot != null)
            {
                _specialStatsTabRoot.SetActive(tab == DetailTab.SpecialStats);
            }

            if (_dossierTabRoot != null)
            {
                _dossierTabRoot.SetActive(tab == DetailTab.Dossier);
            }

            RefreshVerticalTabVisuals();
        }

        private void HandleCloseClicked()
        {
            Close();
            CloseRequested?.Invoke();
        }

        private void HandleGridCellClicked(int slotIndex)
        {
            if (_placementBySlot.TryGetValue(slotIndex, out UnitPlacementInfo enemy) && enemy != null)
            {
                SelectUnitById(enemy.UnitId);
            }
        }

        private static void ConfigureMiddleContentRect(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(20f, 152f);
            rect.offsetMax = new Vector2(-132f, -138f);
        }

        private UnitPlacementInfo ResolveDefaultSelectedEnemy()
        {
            // 优先选中存活 Boss
            for (int i = 0; i < _enemyPlacements.Count; i++)
            {
                UnitPlacementInfo unit = _enemyPlacements[i];
                if (unit != null && unit.IsBoss && unit.IsAlive)
                {
                    return unit;
                }
            }

            // 其次选中任意 Boss
            for (int i = 0; i < _enemyPlacements.Count; i++)
            {
                UnitPlacementInfo unit = _enemyPlacements[i];
                if (unit != null && unit.IsBoss)
                {
                    return unit;
                }
            }

            // 其次按槽位顺位选中第一个存活敌人
            for (int slot = GridSlotMapping.MinSlotIndex; slot <= GridSlotMapping.MaxSlotIndex; slot++)
            {
                if (_placementBySlot.TryGetValue(slot, out UnitPlacementInfo unit) && unit != null && unit.IsAlive)
                {
                    return unit;
                }
            }

            // 最后兜底选中第一个在阵敌人
            for (int slot = GridSlotMapping.MinSlotIndex; slot <= GridSlotMapping.MaxSlotIndex; slot++)
            {
                if (_placementBySlot.TryGetValue(slot, out UnitPlacementInfo unit) && unit != null)
                {
                    return unit;
                }
            }

            return null;
        }

        private UnitPlacementInfo FindEnemyById(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            for (int i = 0; i < _enemyPlacements.Count; i++)
            {
                UnitPlacementInfo unit = _enemyPlacements[i];
                if (unit != null && StringComparer.Ordinal.Equals(unit.UnitId, unitId))
                {
                    return unit;
                }
            }

            return null;
        }

        private int CountAliveEnemies()
        {
            int count = 0;
            foreach (UnitPlacementInfo enemy in _placementBySlot.Values)
            {
                if (enemy != null && enemy.IsAlive)
                {
                    count++;
                }
            }

            return count;
        }

        private CharacterProfile ResolveProfile(UnitPlacementInfo enemy)
        {
            if (_profileResolver != null)
            {
                CharacterProfile resolved = _profileResolver(enemy.UnitId);
                if (resolved != null)
                {
                    return resolved;
                }
            }

            return CharacterProfileCatalog.Default.Resolve(enemy.UnitId, enemy.RoleType, enemy.TeamSide);
        }

        private static RectTransform CreateHorizontalRow(string name, Transform parent, float preferredHeight, float spacing)
        {
            var rowGo = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            rowGo.transform.SetParent(parent, false);
            LayoutElement le = rowGo.AddComponent<LayoutElement>();
            le.minHeight = preferredHeight;
            le.preferredHeight = preferredHeight;

            HorizontalLayoutGroup hlg = rowGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            return rowGo.GetComponent<RectTransform>();
        }

        private static void StretchRect(RectTransform rect, float padX, float padY)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(padX, padY);
            rect.offsetMax = new Vector2(-padX, -padY);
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
    }
}
