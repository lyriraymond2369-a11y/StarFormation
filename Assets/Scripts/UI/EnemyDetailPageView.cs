using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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
    public sealed class EnemyDetailPageView : MonoBehaviour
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

        private sealed class SkillSlotHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private SkillSlotKind _kind;
            private Action<SkillSlotKind, Vector2> _onEnter;
            private Action<SkillSlotKind> _onExit;

            public void Bind(
                SkillSlotKind kind,
                Action<SkillSlotKind, Vector2> onEnter,
                Action<SkillSlotKind> onExit)
            {
                _kind = kind;
                _onEnter = onEnter;
                _onExit = onExit;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                Vector2 pos = eventData != null ? eventData.position : Vector2.zero;
                _onEnter?.Invoke(_kind, pos);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _onExit?.Invoke(_kind);
            }
        }

        private sealed class KeywordLinkHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler, IPointerClickHandler
        {
            private TMP_Text _targetText;
            private Func<KeywordCatalog> _catalogProvider;
            private Action<TMP_Text, Action, string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _currentTokenText;

            public void Bind(
                TMP_Text targetText,
                Func<KeywordCatalog> catalogProvider,
                Action<TMP_Text, Action, string, Vector2> onLinkHovered,
                Action onLinkExited)
            {
                _targetText = targetText;
                _catalogProvider = catalogProvider;
                _onLinkHovered = onLinkHovered;
                _onLinkExited = onLinkExited;
            }

            public void ResetState()
            {
                _currentTokenText = null;
            }

            public void ResetStateSilent()
            {
                _currentTokenText = null;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: true);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                ClearHoveredLinkIfNeeded();
            }

            private void EvaluatePointer(PointerEventData eventData, bool forceInvoke)
            {
                if (_targetText == null || eventData == null || !_targetText.gameObject.activeInHierarchy)
                {
                    return;
                }

                string rawText = _targetText.text;
                if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                {
                    ClearHoveredLinkIfNeeded();
                    return;
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0 || _targetText.havePropertiesChanged)
                {
                    _targetText.ForceMeshUpdate();
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    ClearHoveredLinkIfNeeded();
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
                    KeywordCatalog catalog = _catalogProvider != null ? _catalogProvider() : KeywordCatalog.Default;
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkId, catalog, out string tokenText))
                    {
                        if (forceInvoke || !StringComparer.Ordinal.Equals(_currentTokenText, tokenText))
                        {
                            _currentTokenText = tokenText;
                            _onLinkHovered?.Invoke(_targetText, ResetStateSilent, tokenText, eventData.position);
                        }

                        return;
                    }
                }

                ClearHoveredLinkIfNeeded();
            }

            private void ClearHoveredLinkIfNeeded()
            {
                if (_currentTokenText != null)
                {
                    _currentTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }
        }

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

        /// <summary>
        /// 隐藏本页面触发的所有悬停浮窗（技能槽浮窗 + 概念词条浮卡 + 兜底技能卡），并重置链接悬停状态。
        /// </summary>
        public void HideAllHoverPopups()
        {
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();
        }

        /// <summary>
        /// 触发指定技能槽的悬停说明（优先使用共享 UnitHoverTooltipView，缺失时自动降级到运行时 KeywordTooltipCardView）。
        /// </summary>
        public void ShowSkillSlotTooltip(SkillSlotKind kind, Vector2 screenPosition)
        {
            UnitPlacementInfo enemy = FindEnemyById(_selectedUnitId);
            if (enemy == null)
            {
                return;
            }

            CharacterProfile profile = ResolveProfile(enemy);
            string skillTitle;
            string skillDescription;
            IReadOnlyList<CharacterCustomKeyword> customKeywords;

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    skillTitle = $"普攻 · {profile.BasicAttackName}";
                    skillDescription = AppendMultiplierIfUseful(profile.BasicAttackDescription, profile.BasicAttackMultiplier);
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.BasicAttackDescription,
                        profile.BasicAttackName);
                    break;

                case SkillSlotKind.Passive:
                    string passiveName = ResolvePassiveDisplayName(enemy, profile);
                    string passiveDesc = ResolvePassiveDescription(enemy, profile);
                    skillTitle = $"被动 · {passiveName}";
                    skillDescription = passiveDesc;
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        passiveDesc,
                        passiveName);
                    break;

                default:
                    skillTitle = $"大招 · {profile.UltimateName}（【星律】{enemy.MaxUltimatePoints}）";
                    skillDescription = AppendMultiplierIfUseful(profile.UltimateDescription, profile.UltimateMultiplier);
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.UltimateDescription,
                        profile.UltimateName);
                    break;
            }

            HideConceptKeywordTooltip();
            _activeSkillSlotKind = kind;

            if (hoverTooltipView != null)
            {
                hoverTooltipView.ShowSkillSlot(
                    skillTitle,
                    skillDescription,
                    screenPosition,
                    _keywordParser,
                    customKeywords);
                return;
            }

            // 兜底：无外部 UnitHoverTooltipView 时使用 KeywordTooltipCardView.CreateRuntimeFallbackCard 展示完整技能说明
            KeywordTooltipCardView fallbackCard = ResolveOrCreateSkillFallbackCard();
            if (fallbackCard != null)
            {
                string safeName = SanitizeCustomKeywordName(skillTitle);
                string safeDesc = string.IsNullOrWhiteSpace(skillDescription) ? "暂无技能说明。" : skillDescription.Trim();
                var syntheticKeyword = new CharacterCustomKeyword(safeName, safeDesc);
                fallbackCard.BindCustomKeyword(syntheticKeyword, _keywordParser);
                if (fallbackCard.DescriptionText != null)
                {
                    AttachKeywordLinkHoverRelay(fallbackCard.DescriptionText);
                }

                fallbackCard.transform.SetAsLastSibling();
                PositionPopupCard(fallbackCard.transform as RectTransform, screenPosition);
            }
        }

        /// <summary>
        /// 隐藏技能槽悬停浮窗。
        /// </summary>
        public void HideSkillSlotTooltip()
        {
            _activeSkillSlotKind = null;
            hoverTooltipView?.Hide();
            if (_runtimeSkillFallbackCard != null)
            {
                _runtimeSkillFallbackCard.Hide();
            }
        }

        /// <summary>
        /// 显示【星律】【星频】【星御】【七元法则】【共振】或任意已收录词条的动态悬停浮卡。
        /// </summary>
        public void ShowConceptKeywordTooltip(string tokenText, Vector2 screenPosition)
        {
            if (string.IsNullOrWhiteSpace(tokenText))
            {
                HideConceptKeywordTooltip();
                return;
            }

            if (!_keywordParser.TryParseSingleToken(tokenText, out KeywordTextToken parsedToken) || !parsedToken.IsKeyword)
            {
                HideConceptKeywordTooltip();
                return;
            }

            KeywordTooltipCardView card = ResolveOrCreateConceptKeywordCard();
            if (card == null)
            {
                return;
            }

            _activeKeywordTokenText = parsedToken.Text;
            card.SetNonInteractiveTooltipMode(true);
            card.BindToken(parsedToken, _keywordParser);
            card.transform.SetAsLastSibling();
            PositionPopupCard(card.transform as RectTransform, screenPosition);
        }

        /// <summary>
        /// 隐藏概念词条解释浮卡。
        /// </summary>
        public void HideConceptKeywordTooltip()
        {
            Action resetSource = _activeKeywordLinkResetSilent;
            _activeKeywordLinkHost = null;
            _activeKeywordLinkViewport = null;
            _activeKeywordLinkResetSilent = null;
            _activeKeywordTokenText = null;
            resetSource?.Invoke();

            KeywordTooltipCardView card = ResolveExistingConceptKeywordCard();
            if (card != null)
            {
                card.Hide();
            }
        }

        /// <summary>
        /// 每帧离开复检：防止敌人详情页概念词条卡与技能槽浮窗粘屏。
        /// </summary>
        internal void ValidateActiveTooltipsHover(Vector2? pointerScreenPositionOverride = null)
        {
            bool hasConceptPopup = IsConceptKeywordPopupVisible;
            bool hasSharedSkillTooltip = hoverTooltipView != null && hoverTooltipView.IsVisible && _activeSkillSlotKind.HasValue;
            bool hasFallbackSkillTooltip = _runtimeSkillFallbackCard != null && _runtimeSkillFallbackCard.IsVisible && _activeSkillSlotKind.HasValue;
            if (!hasConceptPopup && !hasSharedSkillTooltip && !hasFallbackSkillTooltip)
            {
                return;
            }

            Vector2 pointerPos = Vector2.zero;
            bool hasPointer = pointerScreenPositionOverride.HasValue;
            if (hasPointer)
            {
                pointerPos = pointerScreenPositionOverride.Value;
            }
            else
            {
                hasPointer = KeywordTooltipCardView.TryGetCurrentPointerScreenPosition(out pointerPos);
            }

            if (hasConceptPopup)
            {
                if (_activeKeywordLinkHost == null || !_activeKeywordLinkHost.gameObject.activeInHierarchy)
                {
                    HideConceptKeywordTooltip();
                }
                else if (hasPointer)
                {
                    string rawText = _activeKeywordLinkHost.text;
                    if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                    {
                        HideConceptKeywordTooltip();
                    }
                    else
                    {
                        if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
                        {
                            _activeKeywordLinkHost.ForceMeshUpdate();
                        }

                        if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
                        {
                            HideConceptKeywordTooltip();
                        }
                        else
                        {
                            Canvas canvas = _activeKeywordLinkHost.canvas;
                            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
                            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                                ? rootCanvas.worldCamera
                                : null;

                            if (_activeKeywordLinkViewport != null
                                && !RectTransformUtility.RectangleContainsScreenPoint(_activeKeywordLinkViewport, pointerPos, cam))
                            {
                                HideConceptKeywordTooltip();
                            }
                            else
                            {
                                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_activeKeywordLinkHost, pointerPos, cam);
                                if (linkIndex < 0 || linkIndex >= _activeKeywordLinkHost.textInfo.linkCount)
                                {
                                    HideConceptKeywordTooltip();
                                }
                                else
                                {
                                    TMP_LinkInfo linkInfo = _activeKeywordLinkHost.textInfo.linkInfo[linkIndex];
                                    if (!KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), _keywordParser.Catalog, out string tokenText))
                                    {
                                        HideConceptKeywordTooltip();
                                    }
                                    else if (!StringComparer.Ordinal.Equals(_activeKeywordTokenText, tokenText))
                                    {
                                        ShowConceptKeywordTooltip(tokenText, pointerPos);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if ((hasSharedSkillTooltip || hasFallbackSkillTooltip) && hasPointer)
            {
                RectTransform slotRect = ResolveSkillSlotRect(_activeSkillSlotKind.Value);
                bool inSlot = slotRect != null
                    && slotRect.gameObject.activeInHierarchy
                    && IsScreenPointInRect(slotRect, pointerPos);
                bool inTooltip = (hasSharedSkillTooltip && hoverTooltipView.IsScreenPointInsideTooltipAreas(pointerPos))
                    || (hasFallbackSkillTooltip && IsScreenPointInRect(_runtimeSkillFallbackCard.transform as RectTransform, pointerPos));

                if (!inSlot && !inTooltip)
                {
                    HideSkillSlotTooltip();
                    HideConceptKeywordTooltip();
                }
                else if (hasSharedSkillTooltip && hoverTooltipView.IsHoveredKeywordPopupVisible)
                {
                    hoverTooltipView.ValidateActiveHoveredKeywordLink(pointerPos);
                }
            }
        }

        private RectTransform ResolveSkillSlotRect(SkillSlotKind kind)
        {
            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    return _basicAttackSlot != null ? _basicAttackSlot.RootRect : null;
                case SkillSlotKind.Passive:
                    return _passiveSlot != null ? _passiveSlot.RootRect : null;
                default:
                    return _ultimateSlot != null ? _ultimateSlot.RootRect : null;
            }
        }

        private static bool IsScreenPointInRect(RectTransform rect, Vector2 screenPoint)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy)
            {
                return false;
            }

            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;
            return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, cam);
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

        private void HandleSkillSlotPointerEnter(SkillSlotKind kind, Vector2 screenPosition)
        {
            if (hoverTooltipView != null && hoverTooltipView.IsHoverLocked(screenPosition))
            {
                return;
            }

            ShowSkillSlotTooltip(kind, screenPosition);
        }

        private void HandleSkillSlotPointerExit(SkillSlotKind kind)
        {
            if (hoverTooltipView != null)
            {
                hoverTooltipView.RequestHideFromTrigger();
            }
            else if (_runtimeSkillFallbackCard != null)
            {
                _runtimeSkillFallbackCard.Hide();
            }
        }

        private void HandleConceptKeywordHovered(
            TMP_Text hostText,
            Action resetSourceSilent,
            string tokenText,
            Vector2 screenPosition)
        {
            if (_activeKeywordLinkResetSilent != null && _activeKeywordLinkResetSilent != resetSourceSilent)
            {
                _activeKeywordLinkResetSilent.Invoke();
            }

            _activeKeywordLinkHost = hostText;
            _activeKeywordLinkResetSilent = resetSourceSilent;
            ScrollRect hostScrollRect = hostText != null ? hostText.GetComponentInParent<ScrollRect>() : null;
            _activeKeywordLinkViewport = hostScrollRect != null ? hostScrollRect.viewport : null;

            ShowConceptKeywordTooltip(tokenText, screenPosition);
        }

        private void HandleConceptKeywordHoverExited()
        {
            HideConceptKeywordTooltip();
        }

        private void BuildLayout()
        {
            RectTransform rootRect = TacticalUiTheme.EnsureFullScreenTacticalRoot(gameObject, addGridBackdrop: true);
            Image rootBg = GetComponent<Image>();
            if (rootBg != null)
            {
                rootBg.color = new Color(0.031f, 0.051f, 0.094f, 0.98f);
            }

            // 1. 顶部标题栏（88px 高，左关卡名 + 右上角关闭按钮）
            BuildHeaderBar(rootRect);

            // 2. 主内容容器（扣除顶部栏与四周留白）
            var bodyGo = new GameObject("EnemyDetailBody", typeof(RectTransform));
            bodyGo.transform.SetParent(rootRect, false);
            RectTransform bodyRect = bodyGo.GetComponent<RectTransform>();
            bodyRect.anchorMin = Vector2.zero;
            bodyRect.anchorMax = Vector2.one;
            bodyRect.offsetMin = new Vector2(28f, 24f);
            bodyRect.offsetMax = new Vector2(-28f, -(TacticalUiTheme.TopBarHeight + 20f));

            // 3. 左侧区域（38.5% 宽）：敌方 3x3 九宫格阵法面板
            Image leftPanel = TacticalUiTheme.CreatePanel(
                "LeftEnemyFormationPanel",
                bodyRect,
                DeepBlueBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f),
                1.5f);
            RectTransform leftRect = leftPanel.rectTransform;
            leftRect.anchorMin = new Vector2(0f, 0f);
            leftRect.anchorMax = new Vector2(0.385f, 1f);
            leftRect.offsetMin = Vector2.zero;
            leftRect.offsetMax = new Vector2(-12f, 0f);
            BuildLeftFormationPanel(leftRect);

            // 4. 右侧区域（61.5% 宽）：模块化敌人详情框
            Image rightPanel = TacticalUiTheme.CreatePanel(
                "RightEnemyDetailPanel",
                bodyRect,
                DeepBlueBg,
                new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.40f),
                1.5f);
            RectTransform rightRect = rightPanel.rectTransform;
            rightRect.anchorMin = new Vector2(0.385f, 0f);
            rightRect.anchorMax = new Vector2(1f, 1f);
            rightRect.offsetMin = new Vector2(12f, 0f);
            rightRect.offsetMax = Vector2.zero;
            BuildRightDetailPanel(rightRect);
        }

        private void BuildHeaderBar(RectTransform rootRect)
        {
            var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(rootRect, false);
            RectTransform headerRect = headerGo.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, TacticalUiTheme.TopBarHeight);
            headerGo.GetComponent<Image>().color = TacticalUiTheme.TopBarBg;

            // 底部分割线（敌方红橙发光线）
            var dividerGo = new GameObject("HeaderBottomLine", typeof(RectTransform), typeof(Image));
            dividerGo.transform.SetParent(headerGo.transform, false);
            RectTransform dRect = dividerGo.GetComponent<RectTransform>();
            dRect.anchorMin = new Vector2(0f, 0f);
            dRect.anchorMax = new Vector2(1f, 0f);
            dRect.pivot = new Vector2(0.5f, 0f);
            dRect.anchoredPosition = Vector2.zero;
            dRect.sizeDelta = new Vector2(0f, 2f);
            Image dImg = dividerGo.GetComponent<Image>();
            dImg.color = new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.70f);
            dImg.raycastTarget = false;

            _headerTitleText = TacticalUiTheme.CreateText(
                "HeaderTitleText",
                headerGo.transform,
                fontSourceText,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform titleRect = _headerTitleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 0.5f);
            titleRect.anchorMax = new Vector2(0.75f, 1f);
            titleRect.offsetMin = new Vector2(36f, 0f);
            titleRect.offsetMax = new Vector2(-16f, -10f);
            _headerTitleText.text = "> 敌方星阵详情";

            _headerSubText = TacticalUiTheme.CreateText(
                "HeaderSubText",
                headerGo.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform subRect = _headerSubText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(0.75f, 0.5f);
            subRect.offsetMin = new Vector2(36f, 10f);
            subRect.offsetMax = new Vector2(-16f, 0f);
            _headerSubText.text = "ENEMY FORMATION INTEL";

            _closeButton = TacticalUiTheme.CreateStyledButton(
                "Btn_CloseEnemyDetail",
                headerGo.transform,
                fontSourceText,
                "关闭",
                21f,
                new Color(0.247f, 0.086f, 0.114f, 0.96f),
                EnemyCrimsonAccent,
                new Vector2(128f, 48f),
                out _,
                1.8f);
            RectTransform closeRect = _closeButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 0.5f);
            closeRect.anchorMax = new Vector2(1f, 0.5f);
            closeRect.pivot = new Vector2(1f, 0.5f);
            closeRect.anchoredPosition = new Vector2(-28f, 0f);
            _closeButton.onClick.AddListener(HandleCloseClicked);
        }

        private void BuildLeftFormationPanel(RectTransform leftPanel)
        {
            // 顶部标题条
            var topHeader = new GameObject("FormationHeader", typeof(RectTransform), typeof(Image));
            topHeader.transform.SetParent(leftPanel, false);
            RectTransform topRect = topHeader.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(18f, -86f);
            topRect.offsetMax = new Vector2(-18f, -16f);
            topHeader.GetComponent<Image>().color = ElevatedCardBg;

            Outline headerOutline = topHeader.AddComponent<Outline>();
            headerOutline.effectColor = new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f);
            headerOutline.effectDistance = new Vector2(1.2f, -1.2f);

            TextMeshProUGUI panelTitle = TacticalUiTheme.CreateText(
                "FormationTitle",
                topHeader.transform,
                fontSourceText,
                22f,
                EnemyAmberAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform ptRect = panelTitle.rectTransform;
            ptRect.anchorMin = new Vector2(0f, 0.5f);
            ptRect.anchorMax = new Vector2(1f, 1f);
            ptRect.offsetMin = new Vector2(16f, 0f);
            ptRect.offsetMax = new Vector2(-16f, -6f);
            panelTitle.text = "<b>> 敌方 3×3 阵法编组</b>";

            _formationSummaryText = TacticalUiTheme.CreateText(
                "FormationSummary",
                topHeader.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform psRect = _formationSummaryText.rectTransform;
            psRect.anchorMin = new Vector2(0f, 0f);
            psRect.anchorMax = new Vector2(1f, 0.5f);
            psRect.offsetMin = new Vector2(16f, 6f);
            psRect.offsetMax = new Vector2(-16f, 0f);
            _formationSummaryText.text = "前排 1-3 · 中排 4-6 · 后排 7-9";

            // 列标题栏（列主序：敌方左侧为前排 1-3，中间中排 4-6，右侧后排 7-9）
            var colHeaderRow = new GameObject("ColumnHeaderRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            colHeaderRow.transform.SetParent(leftPanel, false);
            RectTransform chrRect = colHeaderRow.GetComponent<RectTransform>();
            chrRect.anchorMin = new Vector2(0f, 1f);
            chrRect.anchorMax = new Vector2(1f, 1f);
            chrRect.pivot = new Vector2(0.5f, 1f);
            chrRect.offsetMin = new Vector2(18f, -128f);
            chrRect.offsetMax = new Vector2(-18f, -96f);

            HorizontalLayoutGroup chrLayout = colHeaderRow.GetComponent<HorizontalLayoutGroup>();
            chrLayout.spacing = 12f;
            chrLayout.childControlWidth = true;
            chrLayout.childControlHeight = true;
            chrLayout.childForceExpandWidth = true;
            chrLayout.childForceExpandHeight = true;

            string[] columnTitles = { "前排 (1-3)", "中排 (4-6)", "后排 (7-9)" };
            Color[] columnColors = { EnemyCrimsonAccent, EnemyOrangeAccent, EnemyAmberAccent };
            for (int col = 0; col < 3; col++)
            {
                Image badge = TacticalUiTheme.CreatePanel(
                    $"ColBadge_{col}",
                    colHeaderRow.transform,
                    TacticalUiTheme.InsetBg,
                    new Color(columnColors[col].r, columnColors[col].g, columnColors[col].b, 0.50f),
                    1f);
                TextMeshProUGUI colTxt = TacticalUiTheme.CreateText(
                    "Label",
                    badge.transform,
                    fontSourceText,
                    16f,
                    columnColors[col],
                    TextAlignmentOptions.Center,
                    richText: false,
                    wrap: false);
                StretchRect(colTxt.rectTransform, 4f, 2f);
                colTxt.text = columnTitles[col];
            }

            // 3x3 网格容器（严格使用 3 列垂直堆叠，按敌方列主序：第 0 列 1/2/3、第 1 列 4/5/6、第 2 列 7/8/9）
            var gridContainer = new GameObject("EnemyFormationGrid_3x3", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            gridContainer.transform.SetParent(leftPanel, false);
            RectTransform gridRect = gridContainer.GetComponent<RectTransform>();
            gridRect.anchorMin = Vector2.zero;
            gridRect.anchorMax = Vector2.one;
            gridRect.offsetMin = new Vector2(18f, 68f);
            gridRect.offsetMax = new Vector2(-18f, -138f);

            HorizontalLayoutGroup colsLayout = gridContainer.GetComponent<HorizontalLayoutGroup>();
            colsLayout.spacing = 12f;
            colsLayout.childControlWidth = true;
            colsLayout.childControlHeight = true;
            colsLayout.childForceExpandWidth = true;
            colsLayout.childForceExpandHeight = true;

            _gridCells.Clear();
            for (int col = 0; col < 3; col++)
            {
                var colGo = new GameObject($"Column_{col}", typeof(RectTransform), typeof(VerticalLayoutGroup));
                colGo.transform.SetParent(gridContainer.transform, false);
                VerticalLayoutGroup colVlg = colGo.GetComponent<VerticalLayoutGroup>();
                colVlg.spacing = 12f;
                colVlg.childControlWidth = true;
                colVlg.childControlHeight = true;
                colVlg.childForceExpandWidth = true;
                colVlg.childForceExpandHeight = true;

                for (int row = 0; row < 3; row++)
                {
                    int slotIndex = (col * 3) + row + 1; // 列主序：1,2,3 | 4,5,6 | 7,8,9
                    GridCellBinding cell = CreateFormationGridCell(colGo.transform, slotIndex);
                    _gridCells[slotIndex] = cell;
                }
            }

            // 底部提示栏
            Image footerHint = TacticalUiTheme.CreatePanel(
                "FormationFooterHint",
                leftPanel,
                TacticalUiTheme.InsetBg,
                TacticalUiTheme.SlateBorder,
                1f);
            RectTransform fhRect = footerHint.rectTransform;
            fhRect.anchorMin = new Vector2(0f, 0f);
            fhRect.anchorMax = new Vector2(1f, 0f);
            fhRect.pivot = new Vector2(0.5f, 0f);
            fhRect.offsetMin = new Vector2(18f, 16f);
            fhRect.offsetMax = new Vector2(-18f, 56f);

            TextMeshProUGUI hintTxt = TacticalUiTheme.CreateText(
                "HintText",
                footerHint.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            StretchRect(hintTxt.rectTransform, 10f, 4f);
            hintTxt.text = "点击任意在阵敌方格位，右侧即时切换该目标详细情报";
        }

        private GridCellBinding CreateFormationGridCell(Transform parent, int slotIndex)
        {
            var cellGo = new GameObject($"EnemySlot_{slotIndex}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cellGo.transform.SetParent(parent, false);

            Image bg = cellGo.GetComponent<Image>();
            bg.color = EnemyEmptyFill;

            Outline border = cellGo.GetComponent<Outline>();
            border.effectColor = EnemyEmptyBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            Button btn = cellGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            int capturedSlot = slotIndex;
            btn.onClick.AddListener(() => HandleGridCellClicked(capturedSlot));
            SfxController.AttachButtonSfx(btn);

            // 顶部高亮细条
            var accentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(cellGo.transform, false);
            RectTransform accentRect = accentGo.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 1f);
            accentRect.anchorMax = new Vector2(1f, 1f);
            accentRect.pivot = new Vector2(0.5f, 1f);
            accentRect.offsetMin = new Vector2(0f, -4f);
            accentRect.offsetMax = Vector2.zero;
            Image accentImg = accentGo.GetComponent<Image>();
            accentImg.color = EnemyEmptyBorder;
            accentImg.raycastTarget = false;

            // 可选立绘背景图（淡化叠加，无图时隐藏）
            var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            portraitGo.transform.SetParent(cellGo.transform, false);
            RectTransform pRect = portraitGo.GetComponent<RectTransform>();
            pRect.anchorMin = new Vector2(0.08f, 0.24f);
            pRect.anchorMax = new Vector2(0.92f, 0.84f);
            pRect.offsetMin = Vector2.zero;
            pRect.offsetMax = Vector2.zero;
            Image portraitImg = portraitGo.GetComponent<Image>();
            portraitImg.preserveAspect = true;
            portraitImg.color = new Color(1f, 1f, 1f, 0.28f);
            portraitImg.raycastTarget = false;
            portraitGo.SetActive(false);

            // 左上角槽位号 + 星级/Boss 徽标
            TextMeshProUGUI slotTag = TacticalUiTheme.CreateText(
                "SlotTag",
                cellGo.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform stRect = slotTag.rectTransform;
            stRect.anchorMin = new Vector2(0f, 0.78f);
            stRect.anchorMax = new Vector2(1f, 1f);
            stRect.offsetMin = new Vector2(10f, 0f);
            stRect.offsetMax = new Vector2(-10f, -8f);

            // 中部敌人名称
            TextMeshProUGUI nameTxt = TacticalUiTheme.CreateText(
                "EnemyName",
                cellGo.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            RectTransform nRect = nameTxt.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0.44f);
            nRect.anchorMax = new Vector2(1f, 0.80f);
            nRect.offsetMin = new Vector2(8f, 0f);
            nRect.offsetMax = new Vector2(-8f, 0f);
            nameTxt.enableAutoSizing = true;
            nameTxt.fontSizeMin = 14f;
            nameTxt.fontSizeMax = 20f;

            // 职业 + 元素标签
            TextMeshProUGUI metaTxt = TacticalUiTheme.CreateText(
                "EnemyMeta",
                cellGo.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform mRect = metaTxt.rectTransform;
            mRect.anchorMin = new Vector2(0f, 0.25f);
            mRect.anchorMax = new Vector2(1f, 0.46f);
            mRect.offsetMin = new Vector2(6f, 0f);
            mRect.offsetMax = new Vector2(-6f, 0f);

            // 底部 HP 文本 + 血条
            TextMeshProUGUI hpTxt = TacticalUiTheme.CreateText(
                "EnemyHp",
                cellGo.transform,
                fontSourceText,
                14f,
                EnemyCrimsonAccent,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform hRect = hpTxt.rectTransform;
            hRect.anchorMin = new Vector2(0f, 0.11f);
            hRect.anchorMax = new Vector2(1f, 0.26f);
            hRect.offsetMin = new Vector2(6f, 0f);
            hRect.offsetMax = new Vector2(-6f, 0f);

            var hpBarGo = new GameObject("HpBarTrack", typeof(RectTransform), typeof(Image));
            hpBarGo.transform.SetParent(cellGo.transform, false);
            RectTransform trackRect = hpBarGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(10f, 10f);
            trackRect.offsetMax = new Vector2(-10f, 18f);
            Image trackImg = hpBarGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var hpFillGo = new GameObject("HpBarFill", typeof(RectTransform), typeof(Image));
            hpFillGo.transform.SetParent(hpBarGo.transform, false);
            RectTransform fillRect = hpFillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = hpFillGo.GetComponent<Image>();
            fillImg.color = HpBarColor;
            fillImg.raycastTarget = false;

            return new GridCellBinding
            {
                SlotIndex = slotIndex,
                Button = btn,
                Background = bg,
                Border = border,
                AccentBar = accentImg,
                PortraitImage = portraitImg,
                SlotTagText = slotTag,
                NameText = nameTxt,
                MetaText = metaTxt,
                HpText = hpTxt,
                HpBarFill = fillRect,
                HpBarRoot = hpBarGo
            };
        }

        private void BuildRightDetailPanel(RectTransform rightPanel)
        {
            // 1. 顶部核心指标条
            BuildTopMetricsBar(rightPanel);

            // 2. 中部 4 页签内容区（右侧预留 118px 给竖向 Tab 栏，底部预留 150px 给 3 技能槽）
            BuildInfoTab(rightPanel);
            BuildBaseStatsTab(rightPanel);
            BuildSpecialStatsTab(rightPanel);
            BuildDossierTab(rightPanel);

            // 3. 右侧竖向 4 格 Tab 导航栏
            BuildVerticalTabBar(rightPanel);

            // 4. 底部突出技能槽栏（普攻 / 被动 / 大招）
            BuildBottomSkillSlotsBar(rightPanel);
        }

        private void BuildTopMetricsBar(RectTransform rightPanel)
        {
            Image barPanel = TacticalUiTheme.CreatePanel(
                "TopCoreMetricsBar",
                rightPanel,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.55f),
                1.5f);
            RectTransform barRect = barPanel.rectTransform;
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.offsetMin = new Vector2(20f, -124f);
            barRect.offsetMax = new Vector2(-20f, -16f);

            // 左侧敌方红橙发光饰条
            var stripeGo = new GameObject("LeftAccentStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(barPanel.transform, false);
            RectTransform sRect = stripeGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 0f);
            sRect.anchorMax = new Vector2(0f, 1f);
            sRect.pivot = new Vector2(0f, 0.5f);
            sRect.offsetMin = Vector2.zero;
            sRect.offsetMax = new Vector2(6f, 0f);
            Image sImg = stripeGo.GetComponent<Image>();
            sImg.color = EnemyOrangeAccent;
            sImg.raycastTarget = false;

            // 敌人名称
            _topEnemyNameText = TacticalUiTheme.CreateText(
                "TopEnemyName",
                barPanel.transform,
                fontSourceText,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform nameRect = _topEnemyNameText.rectTransform;
            nameRect.anchorMin = new Vector2(0f, 0.5f);
            nameRect.anchorMax = new Vector2(0.64f, 1f);
            nameRect.offsetMin = new Vector2(22f, 2f);
            nameRect.offsetMax = new Vector2(-8f, -10f);
            _topEnemyNameText.enableAutoSizing = true;
            _topEnemyNameText.fontSizeMin = 20f;
            _topEnemyNameText.fontSizeMax = 30f;
            _topEnemyNameText.overflowMode = TextOverflowModes.Ellipsis;

            // 职业 / 元素 / 星级徽章行
            _topMetaBadgesText = TacticalUiTheme.CreateText(
                "TopMetaBadges",
                barPanel.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform metaRect = _topMetaBadgesText.rectTransform;
            metaRect.anchorMin = new Vector2(0f, 0f);
            metaRect.anchorMax = new Vector2(0.64f, 0.5f);
            metaRect.offsetMin = new Vector2(22f, 10f);
            metaRect.offsetMax = new Vector2(-8f, -2f);
            _topMetaBadgesText.enableAutoSizing = true;
            _topMetaBadgesText.fontSizeMin = 13f;
            _topMetaBadgesText.fontSizeMax = 18f;

            // 右侧醒目【星律】上限徽章（接入 <link> 悬停弹窗）
            Image starLawBadge = TacticalUiTheme.CreatePanel(
                "TopStarLawBadge",
                barPanel.transform,
                new Color(0.165f, 0.106f, 0.047f, 0.96f),
                EnemyAmberAccent,
                1.8f);
            RectTransform slRect = starLawBadge.rectTransform;
            slRect.anchorMin = new Vector2(0.66f, 0.14f);
            slRect.anchorMax = new Vector2(1f, 0.86f);
            slRect.offsetMin = new Vector2(0f, 0f);
            slRect.offsetMax = new Vector2(-18f, 0f);

            _topStarLawBadgeText = TacticalUiTheme.CreateText(
                "TopStarLawBadgeText",
                starLawBadge.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            StretchRect(_topStarLawBadgeText.rectTransform, 12f, 6f);
            AttachKeywordLinkHoverRelay(_topStarLawBadgeText);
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

        private void BuildInfoTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("InfoTabRoot", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _infoTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            HorizontalLayoutGroup hlg = panelGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            // 左子栏：立绘 / 战术投影占位框（36%）
            Image portraitCard = TacticalUiTheme.CreatePanel(
                "EnemyPortraitFrame",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(portraitCard.transform, 0.35f);
            LayoutElement portraitLe = portraitCard.gameObject.AddComponent<LayoutElement>();
            portraitLe.flexibleWidth = 0.36f;
            portraitLe.minWidth = 240f;

            var pImgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
            pImgGo.transform.SetParent(portraitCard.transform, false);
            StretchRect(pImgGo.GetComponent<RectTransform>(), 16f, 24f);
            _infoPortraitImage = pImgGo.GetComponent<Image>();
            _infoPortraitImage.preserveAspect = true;
            _infoPortraitImage.raycastTarget = false;
            pImgGo.SetActive(false);

            _infoPortraitFallbackText = TacticalUiTheme.CreateText(
                "PortraitFallback",
                portraitCard.transform,
                fontSourceText,
                26f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            StretchRect(_infoPortraitFallbackText.rectTransform, 18f, 18f);
            _infoPortraitFallbackText.lineSpacing = 8f;

            // 右子栏：敌人定位标题 + 阵位建议 + 专有词条卡片（64%）
            var detailCol = new GameObject("InfoDetailColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
            detailCol.transform.SetParent(panelGo.transform, false);
            LayoutElement detailLe = detailCol.AddComponent<LayoutElement>();
            detailLe.flexibleWidth = 0.64f;
            detailLe.minWidth = 360f;

            VerticalLayoutGroup colVlg = detailCol.GetComponent<VerticalLayoutGroup>();
            colVlg.spacing = 12f;
            colVlg.childControlWidth = true;
            colVlg.childControlHeight = true;
            colVlg.childForceExpandWidth = true;
            colVlg.childForceExpandHeight = false;

            // 定位与阵位建议卡
            Image posCard = TacticalUiTheme.CreatePanel(
                "PositioningSummaryCard",
                detailCol.transform,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.50f),
                1.5f);
            LayoutElement posLe = posCard.gameObject.AddComponent<LayoutElement>();
            posLe.minHeight = 168f;
            posLe.preferredHeight = 176f;

            _infoPositioningText = TacticalUiTheme.CreateText(
                "PositioningText",
                posCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_infoPositioningText.rectTransform, 18f, 14f);
            _infoPositioningText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_infoPositioningText);

            // 专有词条卡片区
            Image customPanel = TacticalUiTheme.CreatePanel(
                "CustomKeywordsPanel",
                detailCol.transform,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement customLe = customPanel.gameObject.AddComponent<LayoutElement>();
            customLe.flexibleHeight = 1f;
            customLe.minHeight = 220f;

            VerticalLayoutGroup customVlg = customPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            customVlg.padding = new RectOffset(16, 16, 12, 14);
            customVlg.spacing = 10f;
            customVlg.childControlWidth = true;
            customVlg.childControlHeight = true;
            customVlg.childForceExpandWidth = true;
            customVlg.childForceExpandHeight = false;

            TextMeshProUGUI customHeader = TacticalUiTheme.CreateText(
                "CustomKeywordsHeader",
                customPanel.transform,
                fontSourceText,
                17f,
                EnemyOrangeAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            customHeader.text = "> 敌方专有词条 // UNIQUE MECHANICS";
            LayoutElement chLe = customHeader.gameObject.AddComponent<LayoutElement>();
            chLe.minHeight = 26f;
            chLe.preferredHeight = 26f;

            var listGo = new GameObject("CustomKeywordListRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            listGo.transform.SetParent(customPanel.transform, false);
            LayoutElement listLe = listGo.AddComponent<LayoutElement>();
            listLe.flexibleHeight = 1f;
            VerticalLayoutGroup listVlg = listGo.GetComponent<VerticalLayoutGroup>();
            listVlg.spacing = 10f;
            listVlg.childControlWidth = true;
            listVlg.childControlHeight = true;
            listVlg.childForceExpandWidth = true;
            listVlg.childForceExpandHeight = false;
            _infoCustomKeywordListRoot = listGo.transform;
        }

        private void BuildBaseStatsTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("BaseStatsTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _baseStatsTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 第一排（3 卡）：HP / ATK / DEF（带比例进度条）
            RectTransform row1 = CreateHorizontalRow("StatsRow1_HpAtkDef", panelGo.transform, 178f, 12f);
            _hpStatCard = CreateStatBarCard(row1, "HP", "生命上限", HpBarColor);
            _atkStatCard = CreateStatBarCard(row1, "ATK", "基础攻击", AtkBarColor);
            _defStatCard = CreateStatBarCard(row1, "DEF", "基础防御", DefBarColor);

            // 第二排（2 卡）：SPD + 【星律】上限（可视化频率格，标签可悬停解释）
            RectTransform row2 = CreateHorizontalRow("StatsRow2_SpdStarLaw", panelGo.transform, 186f, 12f);
            _spdStatCard = CreateStatBarCard(row2, "SPD", "出手速度", SpdBarColor);
            BuildStarLawFrequencyCard(row2);

            // 第三排（全宽）：暴击率 / 防暴率 / 格挡率 / 破击率 四格徽章
            Image rateCard = TacticalUiTheme.CreatePanel(
                "StatsRow3_CombatRates",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.40f),
                1.5f);
            LayoutElement rateLe = rateCard.gameObject.AddComponent<LayoutElement>();
            rateLe.flexibleHeight = 1f;
            rateLe.minHeight = 152f;

            VerticalLayoutGroup rateVlg = rateCard.gameObject.AddComponent<VerticalLayoutGroup>();
            rateVlg.padding = new RectOffset(16, 16, 12, 14);
            rateVlg.spacing = 10f;
            rateVlg.childControlWidth = true;
            rateVlg.childControlHeight = true;
            rateVlg.childForceExpandWidth = true;
            rateVlg.childForceExpandHeight = false;

            TextMeshProUGUI rateHeader = TacticalUiTheme.CreateText(
                "RateHeader",
                rateCard.transform,
                fontSourceText,
                16f,
                EnemyAmberAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            rateHeader.text = "> 攻防概率修正 // COMBAT RATES";
            LayoutElement rhLe = rateHeader.gameObject.AddComponent<LayoutElement>();
            rhLe.minHeight = 24f;
            rhLe.preferredHeight = 24f;

            var badgesRowGo = new GameObject("RatesGridRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            badgesRowGo.transform.SetParent(rateCard.transform, false);
            LayoutElement brLe = badgesRowGo.AddComponent<LayoutElement>();
            brLe.flexibleHeight = 1f;

            HorizontalLayoutGroup brLayout = badgesRowGo.GetComponent<HorizontalLayoutGroup>();
            brLayout.spacing = 10f;
            brLayout.childControlWidth = true;
            brLayout.childControlHeight = true;
            brLayout.childForceExpandWidth = true;
            brLayout.childForceExpandHeight = true;

            _critRateBadge = CreateRateBadge(badgesRowGo.transform, "暴击率", EnemyOrangeAccent);
            _critResistBadge = CreateRateBadge(badgesRowGo.transform, "防暴率", TacticalUiTheme.CyanGlow);
            _blockRateBadge = CreateRateBadge(badgesRowGo.transform, "格挡率", EnemyAmberAccent);
            _pierceRateBadge = CreateRateBadge(badgesRowGo.transform, "破击率", EnemyCrimsonAccent);

            panelGo.SetActive(false);
        }

        private StatBarCardBinding CreateStatBarCard(Transform parent, string codeLabel, string titleLabel, Color barColor)
        {
            Image card = TacticalUiTheme.CreatePanel(
                $"StatCard_{codeLabel}",
                parent,
                ElevatedCardBg,
                new Color(barColor.r, barColor.g, barColor.b, 0.45f),
                1.5f);

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                card.transform,
                fontSourceText,
                16f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 0.72f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.offsetMin = new Vector2(16f, 0f);
            tRect.offsetMax = new Vector2(-16f, -10f);
            titleTmp.text = $"{titleLabel}  [{codeLabel}]";

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                card.transform,
                fontSourceText,
                36f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform vRect = valueTmp.rectTransform;
            vRect.anchorMin = new Vector2(0f, 0.34f);
            vRect.anchorMax = new Vector2(1f, 0.74f);
            vRect.offsetMin = new Vector2(16f, 0f);
            vRect.offsetMax = new Vector2(-16f, 0f);

            TextMeshProUGUI subTmp = TacticalUiTheme.CreateText(
                "SubLabel",
                card.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform sRect = subTmp.rectTransform;
            sRect.anchorMin = new Vector2(0f, 0.18f);
            sRect.anchorMax = new Vector2(1f, 0.36f);
            sRect.offsetMin = new Vector2(16f, 0f);
            sRect.offsetMax = new Vector2(-16f, 0f);

            var trackGo = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(card.transform, false);
            RectTransform trackRect = trackGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(16f, 14f);
            trackRect.offsetMax = new Vector2(-16f, 24f);
            Image trackImg = trackGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(trackGo.transform, false);
            RectTransform fillRect = fillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = new Vector2(0.5f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.color = barColor;
            fillImg.raycastTarget = false;

            return new StatBarCardBinding
            {
                ValueText = valueTmp,
                SubText = subTmp,
                BarFillRect = fillRect
            };
        }

        private void BuildStarLawFrequencyCard(Transform parent)
        {
            Image card = TacticalUiTheme.CreatePanel(
                "StatCard_StarLaw",
                parent,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.65f),
                1.8f);

            _starLawCardLabelText = TacticalUiTheme.CreateText(
                "StarLawLabel",
                card.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform lRect = _starLawCardLabelText.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.72f);
            lRect.anchorMax = new Vector2(0.65f, 1f);
            lRect.offsetMin = new Vector2(16f, 0f);
            lRect.offsetMax = new Vector2(-4f, -10f);
            _starLawCardLabelText.text = FormatKeywordRichText("【星律】上限  (悬停说明)", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardLabelText);

            _starLawCardValueText = TacticalUiTheme.CreateText(
                "StarLawValue",
                card.transform,
                fontSourceText,
                32f,
                EnemyAmberAccent,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform vRect = _starLawCardValueText.rectTransform;
            vRect.anchorMin = new Vector2(0.60f, 0.66f);
            vRect.anchorMax = new Vector2(1f, 1f);
            vRect.offsetMin = new Vector2(0f, 0f);
            vRect.offsetMax = new Vector2(-16f, -8f);

            // 可视化频率格（最多 6 格）
            var pipsRow = new GameObject("StarLawPipsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pipsRow.transform.SetParent(card.transform, false);
            RectTransform pRect = pipsRow.GetComponent<RectTransform>();
            pRect.anchorMin = new Vector2(0f, 0.30f);
            pRect.anchorMax = new Vector2(1f, 0.62f);
            pRect.offsetMin = new Vector2(16f, 0f);
            pRect.offsetMax = new Vector2(-16f, 0f);

            HorizontalLayoutGroup pLayout = pipsRow.GetComponent<HorizontalLayoutGroup>();
            pLayout.spacing = 8f;
            pLayout.childControlWidth = true;
            pLayout.childControlHeight = true;
            pLayout.childForceExpandWidth = true;
            pLayout.childForceExpandHeight = true;

            _starLawPips.Clear();
            for (int i = 0; i < 6; i++)
            {
                Image pip = TacticalUiTheme.CreatePanel($"StarLawPip_{i}", pipsRow.transform, BarTrackBg, TacticalUiTheme.SlateBorder, 1.2f);
                _starLawPips.Add(pip);
            }

            _starLawCardSubText = TacticalUiTheme.CreateText(
                "StarLawSub",
                card.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform subRect = _starLawCardSubText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(1f, 0.28f);
            subRect.offsetMin = new Vector2(16f, 8f);
            subRect.offsetMax = new Vector2(-16f, 0f);
            _starLawCardSubText.text = FormatKeywordRichText("积满【星频】抵达【星律】阈值后释放终极大招", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardSubText);
        }

        private RateBadgeBinding CreateRateBadge(Transform parent, string label, Color accentColor)
        {
            Image cell = TacticalUiTheme.CreatePanel(
                $"RateBadge_{label}",
                parent,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.2f);

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                cell.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform lRect = labelTmp.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.66f);
            lRect.anchorMax = new Vector2(1f, 1f);
            lRect.offsetMin = new Vector2(6f, 0f);
            lRect.offsetMax = new Vector2(-6f, -6f);
            labelTmp.text = label;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                cell.transform,
                fontSourceText,
                26f,
                accentColor,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform vRect = valueTmp.rectTransform;
            vRect.anchorMin = new Vector2(0f, 0.24f);
            vRect.anchorMax = new Vector2(1f, 0.68f);
            vRect.offsetMin = new Vector2(6f, 0f);
            vRect.offsetMax = new Vector2(-6f, 0f);

            TextMeshProUGUI noteTmp = TacticalUiTheme.CreateText(
                "Note",
                cell.transform,
                fontSourceText,
                13f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform nRect = noteTmp.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.26f);
            nRect.offsetMin = new Vector2(6f, 4f);
            nRect.offsetMax = new Vector2(-6f, 0f);

            return new RateBadgeBinding
            {
                ValueText = valueTmp,
                NoteText = noteTmp,
                Border = cell.GetComponent<Outline>()
            };
        }

        private void BuildSpecialStatsTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("SpecialStatsTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _specialStatsTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 上半区：元素属性 + 职业被动（2 张并列卡）
            RectTransform topRow = CreateHorizontalRow("SpecialTopRow", panelGo.transform, 196f, 12f);

            Image elementCard = TacticalUiTheme.CreatePanel(
                "SpecialElementCard",
                topRow,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.50f),
                1.5f);
            _specialElementCardText = TacticalUiTheme.CreateText(
                "SpecialElementText",
                elementCard.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialElementCardText.rectTransform, 16f, 12f);
            _specialElementCardText.lineSpacing = 5f;
            AttachKeywordLinkHoverRelay(_specialElementCardText);

            Image passiveCard = TacticalUiTheme.CreatePanel(
                "SpecialPassiveCard",
                topRow,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.50f),
                1.5f);
            _specialPassiveCardText = TacticalUiTheme.CreateText(
                "SpecialPassiveText",
                passiveCard.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialPassiveCardText.rectTransform, 16f, 12f);
            _specialPassiveCardText.lineSpacing = 5f;
            AttachKeywordLinkHoverRelay(_specialPassiveCardText);

            // 下半区：5 项核心概念词条速查卡（【星频】【星律】【星御】【七元法则】【共振】）
            Image glossaryPanel = TacticalUiTheme.CreatePanel(
                "CoreConceptGlossaryPanel",
                panelGo.transform,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement gLe = glossaryPanel.gameObject.AddComponent<LayoutElement>();
            gLe.flexibleHeight = 1f;
            gLe.minHeight = 300f;

            VerticalLayoutGroup gVlg = glossaryPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            gVlg.padding = new RectOffset(16, 16, 10, 12);
            gVlg.spacing = 8f;
            gVlg.childControlWidth = true;
            gVlg.childControlHeight = true;
            gVlg.childForceExpandWidth = true;
            gVlg.childForceExpandHeight = false;

            TextMeshProUGUI gHeader = TacticalUiTheme.CreateText(
                "GlossaryHeader",
                glossaryPanel.transform,
                fontSourceText,
                16f,
                EnemyOrangeAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            gHeader.text = "> 星阵核心概念速查（悬停词条查看完整规则）";
            LayoutElement ghLe = gHeader.gameObject.AddComponent<LayoutElement>();
            ghLe.minHeight = 24f;
            ghLe.preferredHeight = 24f;

            for (int i = 0; i < CoreConceptKeywordTokens.Length; i++)
            {
                string token = CoreConceptKeywordTokens[i];
                string shortDesc = ResolveConceptShortSummary(token);

                Image rowCard = TacticalUiTheme.CreatePanel(
                    $"ConceptCard_{i}",
                    glossaryPanel.transform,
                    ElevatedCardBg,
                    new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.30f),
                    1f);
                LayoutElement rLe = rowCard.gameObject.AddComponent<LayoutElement>();
                rLe.minHeight = 52f;
                rLe.flexibleHeight = 1f;

                TextMeshProUGUI conceptTmp = TacticalUiTheme.CreateText(
                    "ConceptText",
                    rowCard.transform,
                    fontSourceText,
                    15f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(conceptTmp.rectTransform, 14f, 6f);
                conceptTmp.lineSpacing = 3f;
                conceptTmp.text = FormatKeywordRichText($"{token}  {shortDesc}", _keywordParser);
                AttachKeywordLinkHoverRelay(conceptTmp);
            }

            panelGo.SetActive(false);
        }

        private void BuildDossierTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("DossierTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _dossierTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            Image headerCard = TacticalUiTheme.CreatePanel(
                "DossierHeaderCard",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.55f),
                1.5f);
            LayoutElement hLe = headerCard.gameObject.AddComponent<LayoutElement>();
            hLe.minHeight = 104f;
            hLe.preferredHeight = 108f;

            _dossierHeaderText = TacticalUiTheme.CreateText(
                "DossierHeaderText",
                headerCard.transform,
                fontSourceText,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierHeaderText.rectTransform, 20f, 12f);
            _dossierHeaderText.lineSpacing = 6f;

            Image metaCard = TacticalUiTheme.CreatePanel(
                "DossierMetaCard",
                panelGo.transform,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement mLe = metaCard.gameObject.AddComponent<LayoutElement>();
            mLe.minHeight = 152f;
            mLe.preferredHeight = 160f;

            _dossierMetaText = TacticalUiTheme.CreateText(
                "DossierMetaText",
                metaCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierMetaText.rectTransform, 20f, 14f);
            _dossierMetaText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierMetaText);

            Image archiveCard = TacticalUiTheme.CreatePanel(
                "DossierArchiveCard",
                panelGo.transform,
                DeepBlueBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.45f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(archiveCard.transform, 0.30f);
            LayoutElement aLe = archiveCard.gameObject.AddComponent<LayoutElement>();
            aLe.flexibleHeight = 1f;
            aLe.minHeight = 220f;

            _dossierArchiveBodyText = TacticalUiTheme.CreateText(
                "DossierArchiveBodyText",
                archiveCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierArchiveBodyText.rectTransform, 20f, 16f);
            _dossierArchiveBodyText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierArchiveBodyText);

            panelGo.SetActive(false);
        }

        private void BuildVerticalTabBar(RectTransform rightPanel)
        {
            var barGo = new GameObject("VerticalDetailTabBar", typeof(RectTransform), typeof(VerticalLayoutGroup));
            barGo.transform.SetParent(rightPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.offsetMin = new Vector2(-120f, 152f);
            barRect.offsetMax = new Vector2(-20f, -138f);

            VerticalLayoutGroup vlg = barGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = true;

            _verticalTabs.Clear();
            CreateVerticalTabButton(barGo.transform, DetailTab.Info, "信息");
            CreateVerticalTabButton(barGo.transform, DetailTab.BaseStats, "基础\n属性");
            CreateVerticalTabButton(barGo.transform, DetailTab.SpecialStats, "特殊\n属性");
            CreateVerticalTabButton(barGo.transform, DetailTab.Dossier, "资讯");
        }

        private void CreateVerticalTabButton(Transform parent, DetailTab tab, string label)
        {
            var btnGo = new GameObject($"Tab_{tab}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnGo.transform.SetParent(parent, false);

            Image bg = btnGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.InsetBg;

            Outline border = btnGo.GetComponent<Outline>();
            border.effectColor = TacticalUiTheme.SlateBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            var stripeGo = new GameObject("ActiveStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(btnGo.transform, false);
            RectTransform sRect = stripeGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 0f);
            sRect.anchorMax = new Vector2(0f, 1f);
            sRect.pivot = new Vector2(0f, 0.5f);
            sRect.offsetMin = Vector2.zero;
            sRect.offsetMax = new Vector2(5f, 0f);
            Image stripeImg = stripeGo.GetComponent<Image>();
            stripeImg.color = EnemyOrangeAccent;
            stripeImg.raycastTarget = false;

            TextMeshProUGUI lbl = TacticalUiTheme.CreateText(
                "Label",
                btnGo.transform,
                fontSourceText,
                19f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: true);
            StretchRect(lbl.rectTransform, 8f, 6f);
            lbl.text = label;

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            DetailTab captured = tab;
            btn.onClick.AddListener(() => SwitchTab(captured));
            SfxController.AttachButtonSfx(btn);

            _verticalTabs.Add(new VerticalTabBinding
            {
                Tab = tab,
                Button = btn,
                Background = bg,
                Border = border,
                ActiveStripe = stripeImg,
                LabelText = lbl
            });
        }

        private void BuildBottomSkillSlotsBar(RectTransform rightPanel)
        {
            var barGo = new GameObject("BottomSkillSlotsBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            barGo.transform.SetParent(rightPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(1f, 0f);
            barRect.pivot = new Vector2(0.5f, 0f);
            barRect.offsetMin = new Vector2(20f, 16f);
            barRect.offsetMax = new Vector2(-20f, 138f);

            HorizontalLayoutGroup hlg = barGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            _basicAttackSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.BasicAttack,
                "普攻 // ATK",
                EnemyCrimsonAccent,
                ElevatedCardBg,
                borderThickness: 1.5f,
                flexWeight: 1.0f);

            _passiveSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.Passive,
                "被动 // PSV",
                EnemyOrangeAccent,
                ElevatedCardBg,
                borderThickness: 1.5f,
                flexWeight: 1.0f);

            _ultimateSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.Ultimate,
                "大招 // ULT",
                EnemyAmberAccent,
                new Color(0.169f, 0.094f, 0.047f, 0.97f),
                borderThickness: 2.4f,
                flexWeight: 1.25f);
        }

        private SkillSlotBinding CreateSkillSlot(
            Transform parent,
            SkillSlotKind kind,
            string cornerBadge,
            Color accentColor,
            Color fillColor,
            float borderThickness,
            float flexWeight)
        {
            Image slotBg = TacticalUiTheme.CreatePanel(
                $"SkillSlot_{kind}",
                parent,
                fillColor,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.80f),
                borderThickness,
                raycastTarget: true);
            LayoutElement le = slotBg.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = flexWeight;

            // 顶部高亮细条
            var topBar = new GameObject("TopAccentBar", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(slotBg.transform, false);
            RectTransform tbRect = topBar.GetComponent<RectTransform>();
            tbRect.anchorMin = new Vector2(0f, 1f);
            tbRect.anchorMax = new Vector2(1f, 1f);
            tbRect.pivot = new Vector2(0.5f, 1f);
            tbRect.offsetMin = new Vector2(0f, -4f);
            tbRect.offsetMax = Vector2.zero;
            Image tbImg = topBar.GetComponent<Image>();
            tbImg.color = accentColor;
            tbImg.raycastTarget = false;

            TextMeshProUGUI cornerTxt = TacticalUiTheme.CreateText(
                "CornerBadge",
                slotBg.transform,
                fontSourceText,
                14f,
                accentColor,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform cRect = cornerTxt.rectTransform;
            cRect.anchorMin = new Vector2(0f, 0.68f);
            cRect.anchorMax = new Vector2(0.58f, 1f);
            cRect.offsetMin = new Vector2(14f, 0f);
            cRect.offsetMax = new Vector2(0f, -8f);
            cornerTxt.text = cornerBadge;

            TextMeshProUGUI subBadge = TacticalUiTheme.CreateText(
                "SubBadge",
                slotBg.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform sbRect = subBadge.rectTransform;
            sbRect.anchorMin = new Vector2(0.50f, 0.68f);
            sbRect.anchorMax = new Vector2(1f, 1f);
            sbRect.offsetMin = new Vector2(0f, 0f);
            sbRect.offsetMax = new Vector2(-14f, -8f);
            subBadge.text = "悬停查看详情";

            TextMeshProUGUI nameTxt = TacticalUiTheme.CreateText(
                "SkillName",
                slotBg.transform,
                fontSourceText,
                21f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            RectTransform nRect = nameTxt.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.68f);
            nRect.offsetMin = new Vector2(14f, 10f);
            nRect.offsetMax = new Vector2(-14f, 0f);
            nameTxt.enableAutoSizing = true;
            nameTxt.fontSizeMin = 15f;
            nameTxt.fontSizeMax = 21f;

            SkillSlotHoverRelay relay = slotBg.gameObject.AddComponent<SkillSlotHoverRelay>();
            relay.Bind(kind, HandleSkillSlotPointerEnter, HandleSkillSlotPointerExit);

            return new SkillSlotBinding
            {
                Kind = kind,
                RootRect = slotBg.rectTransform,
                NameText = nameTxt,
                SubBadgeText = subBadge
            };
        }

        private void RefreshFormationGrid()
        {
            for (int slotIndex = GridSlotMapping.MinSlotIndex; slotIndex <= GridSlotMapping.MaxSlotIndex; slotIndex++)
            {
                if (!_gridCells.TryGetValue(slotIndex, out GridCellBinding cell) || cell == null)
                {
                    continue;
                }

                _placementBySlot.TryGetValue(slotIndex, out UnitPlacementInfo enemy);
                cell.BoundEnemy = enemy;

                if (enemy == null)
                {
                    cell.Button.interactable = false;
                    cell.PortraitImage.gameObject.SetActive(false);
                    cell.SlotTagText.text = $"<color=#64748B>#{slotIndex}</color>";
                    cell.NameText.text = "<color=#475569>空位</color>";
                    cell.MetaText.text = string.Empty;
                    cell.HpText.text = string.Empty;
                    cell.HpBarRoot.SetActive(false);
                    continue;
                }

                cell.Button.interactable = true;
                CharacterProfile profile = ResolveProfile(enemy);
                string roleShort = UnitSlotView.FormatRoleShortName(enemy.RoleType);
                string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
                string elementHex = GetElementColorHex(enemy.Element);
                string starTag = RarityTierUtility.FormatLabel(enemy.Rarity);
                string bossPrefix = enemy.IsBoss ? "<color=#F59E0B><b>[BOSS]</b></color> " : string.Empty;

                Sprite cellAvatar = enemy.PortraitSprite != null
                    ? enemy.PortraitSprite
                    : CharacterPortraitLibrary.LoadAvatar(enemy.UnitId);
                if (cellAvatar != null)
                {
                    cell.PortraitImage.preserveAspect = true;
                    cell.PortraitImage.sprite = cellAvatar;
                    cell.PortraitImage.gameObject.SetActive(true);
                }
                else
                {
                    cell.PortraitImage.sprite = null;
                    cell.PortraitImage.gameObject.SetActive(false);
                }

                cell.SlotTagText.text = $"{bossPrefix}<color=#94A3B8>#{slotIndex}</color>  <color=#F59E0B>{starTag}</color>";
                cell.NameText.text = enemy.IsAlive
                    ? $"<b>{profile.DisplayName}</b>"
                    : $"<color=#64748B><s>{profile.DisplayName}</s> (阵亡)</color>";
                cell.MetaText.text = $"{roleShort} · <color={elementHex}>{elementName}</color>";
                cell.HpText.text = enemy.CurrentShield > 0
                    ? $"HP {enemy.CurrentHp}/{enemy.MaxHp} <color=#38BDF8>+{enemy.CurrentShield}</color>"
                    : $"HP {enemy.CurrentHp}/{enemy.MaxHp}";

                cell.HpBarRoot.SetActive(true);
                float ratio = enemy.MaxHp > 0 ? Mathf.Clamp01((float)enemy.CurrentHp / enemy.MaxHp) : 0f;
                cell.HpBarFill.anchorMax = new Vector2(enemy.IsAlive ? Mathf.Max(0.04f, ratio) : 0f, 1f);
            }

            RefreshFormationGridSelectionVisuals();
        }

        private void RefreshFormationGridSelectionVisuals()
        {
            foreach (KeyValuePair<int, GridCellBinding> entry in _gridCells)
            {
                GridCellBinding cell = entry.Value;
                if (cell == null)
                {
                    continue;
                }

                UnitPlacementInfo enemy = cell.BoundEnemy;
                if (enemy == null)
                {
                    cell.Background.color = EnemyEmptyFill;
                    cell.Border.effectColor = EnemyEmptyBorder;
                    cell.Border.effectDistance = new Vector2(1.2f, -1.2f);
                    cell.AccentBar.color = EnemyEmptyBorder;
                    continue;
                }

                bool selected = StringComparer.Ordinal.Equals(enemy.UnitId, _selectedUnitId);
                if (selected)
                {
                    cell.Background.color = EnemySelectedFill;
                    cell.Border.effectColor = EnemyAmberAccent;
                    cell.Border.effectDistance = new Vector2(2.6f, -2.6f);
                    cell.AccentBar.color = EnemyAmberAccent;
                }
                else
                {
                    cell.Background.color = enemy.IsBoss ? EnemyBossFill : EnemyOccupiedFill;
                    cell.Border.effectColor = enemy.IsBoss
                        ? new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.75f)
                        : new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f);
                    cell.Border.effectDistance = new Vector2(1.5f, -1.5f);
                    cell.AccentBar.color = enemy.IsBoss ? EnemyCrimsonAccent : EnemyOrangeAccent;
                }
            }
        }

        private void RefreshVerticalTabVisuals()
        {
            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                VerticalTabBinding tab = _verticalTabs[i];
                if (tab == null)
                {
                    continue;
                }

                bool active = tab.Tab == _currentTab;
                if (tab.Background != null)
                {
                    tab.Background.color = active ? EnemySelectedFill : TacticalUiTheme.InsetBg;
                }

                if (tab.Border != null)
                {
                    tab.Border.effectColor = active ? EnemyOrangeAccent : TacticalUiTheme.SlateBorder;
                }

                if (tab.ActiveStripe != null)
                {
                    tab.ActiveStripe.gameObject.SetActive(active);
                }

                if (tab.LabelText != null)
                {
                    tab.LabelText.color = active ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted;
                }
            }
        }

        private void RenderSelectedEnemyDetail()
        {
            UnitPlacementInfo enemy = FindEnemyById(_selectedUnitId);
            if (enemy == null)
            {
                RenderEmptyDetail();
                return;
            }

            CharacterProfile profile = ResolveProfile(enemy);
            string roleName = UnitSlotView.FormatRoleShortName(enemy.RoleType);
            string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
            string elementHex = GetElementColorHex(enemy.Element);
            string rowLabel = FormatDepthRowLabel(enemy.SlotIndex);

            // 顶部核心指标条
            if (_topEnemyNameText != null)
            {
                string bossTag = enemy.IsBoss ? "<color=#F59E0B>[BOSS]</color> " : string.Empty;
                _topEnemyNameText.text = $"{bossTag}<b>{profile.DisplayName}</b>";
            }

            if (_topMetaBadgesText != null)
            {
                string statusTag = enemy.IsAlive ? "<color=#34D399>作战中</color>" : "<color=#94A3B8>已击破</color>";
                _topMetaBadgesText.text =
                    $"<color=#F97316>[{roleName}]</color>  |  <color={elementHex}>[{elementName}]</color>  |  "
                    + $"<color=#F59E0B>{RarityTierUtility.FormatLabel(enemy.Rarity)}</color>  |  {rowLabel} #{enemy.SlotIndex}  |  {statusTag}";
            }

            if (_topStarLawBadgeText != null)
            {
                string starLawRaw = $"【星律】上限  <b>{enemy.MaxUltimatePoints}</b> 格\n<size=13><color=#CBD5E1>悬停查看规则</color></size>";
                _topStarLawBadgeText.text = FormatKeywordRichText(starLawRaw, _keywordParser);
            }

            // 1. 信息页签
            RenderInfoTab(enemy, profile, roleName, rowLabel);

            // 2. 基础属性页签
            RenderBaseStatsTab(enemy);

            // 3. 特殊属性页签
            RenderSpecialStatsTab(enemy, profile);

            // 4. 资讯页签
            RenderDossierTab(enemy, profile, roleName, elementName, rowLabel);

            // 5. 底部 3 个技能槽
            RenderBottomSkillSlots(enemy, profile);
        }

        private void RenderInfoTab(UnitPlacementInfo enemy, CharacterProfile profile, string roleName, string rowLabel)
        {
            Sprite detailPortrait = enemy.PortraitSprite != null
                ? enemy.PortraitSprite
                : CharacterPortraitLibrary.LoadPortrait(enemy.UnitId);
            if (detailPortrait != null && _infoPortraitImage != null)
            {
                _infoPortraitImage.preserveAspect = true;
                _infoPortraitImage.sprite = detailPortrait;
                _infoPortraitImage.gameObject.SetActive(true);
                if (_infoPortraitFallbackText != null)
                {
                    _infoPortraitFallbackText.gameObject.SetActive(false);
                }
            }
            else
            {
                if (_infoPortraitImage != null)
                {
                    _infoPortraitImage.sprite = null;
                    _infoPortraitImage.gameObject.SetActive(false);
                }

                if (_infoPortraitFallbackText != null)
                {
                    _infoPortraitFallbackText.gameObject.SetActive(true);
                    string bossMark = enemy.IsBoss ? "<color=#F59E0B>[SECTOR BOSS]</color>\n" : "<color=#F97316>[HOSTILE UNIT]</color>\n";
                    _infoPortraitFallbackText.text =
                        $"{bossMark}<b>{profile.DisplayName}</b>\n<size=16><color=#94A3B8>{profile.Title}\n{rowLabel} · #{enemy.SlotIndex}</color></size>";
                }
            }

            if (_infoPositioningText != null)
            {
                string advice = ResolveFormationPositionAdvice(enemy.RoleType, enemy.IsBoss);
                string raw =
                    $"<color=#F59E0B><b>> 敌方定位 // {profile.Title}（{roleName}）</b></color>\n"
                    + $"当前站位：{rowLabel} #{enemy.SlotIndex}\n"
                    + $"战术特征：{advice}\n"
                    + $"能量节奏：通过【星频】充能至【星律】上限（{enemy.MaxUltimatePoints} 格）释放终结技。";
                _infoPositioningText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }

            ClearInfoCustomKeywordCards();
            if (_infoCustomKeywordListRoot == null)
            {
                return;
            }

            if (profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                Image emptyCard = TacticalUiTheme.CreatePanel(
                    "EmptyCustomKeywordCard",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                LayoutElement le = emptyCard.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 76f;
                TextMeshProUGUI emptyTxt = TacticalUiTheme.CreateText(
                    "EmptyText",
                    emptyCard.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(emptyTxt.rectTransform, 14f, 10f);
                emptyTxt.text = "该敌方目标暂无专属词条；请查看底部技能槽与「特殊属性」了解职业被动与【七元法则】交互。";
                AttachKeywordLinkHoverRelay(emptyTxt);
                _infoCustomKeywordCards.Add(emptyCard.gameObject);
                return;
            }

            for (int i = 0; i < profile.CustomKeywords.Count; i++)
            {
                CharacterCustomKeyword kw = profile.CustomKeywords[i];
                if (kw == null)
                {
                    continue;
                }

                Image kwCard = TacticalUiTheme.CreatePanel(
                    $"CustomKeywordCard_{i}",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    new Color(KeywordTooltipCardView.CustomKeywordAccentColor.r, KeywordTooltipCardView.CustomKeywordAccentColor.g, KeywordTooltipCardView.CustomKeywordAccentColor.b, 0.55f),
                    1.2f);
                LayoutElement le = kwCard.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 84f;

                TextMeshProUGUI kwTxt = TacticalUiTheme.CreateText(
                    "CustomKeywordText",
                    kwCard.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.TopLeft,
                    richText: true,
                    wrap: true);
                StretchRect(kwTxt.rectTransform, 14f, 10f);
                kwTxt.lineSpacing = 4f;
                string displayName = KeywordDisplayGlossary.FormatDisplayName(kw.Name);
                string descRich = FormatKeywordRichText(kw.Description, _keywordParser, profile.CustomKeywords);
                kwTxt.text = $"<color={KeywordTooltipCardView.CustomKeywordColorHex}><b>【{displayName}】</b></color>  <color=#94A3B8>[专有词条]</color>\n{descRich}";
                AttachKeywordLinkHoverRelay(kwTxt);
                _infoCustomKeywordCards.Add(kwCard.gameObject);
            }
        }

        private void RenderBaseStatsTab(UnitPlacementInfo enemy)
        {
            float hpBaseline = enemy.IsBoss ? 500f : 240f;
            UpdateStatBarCard(_hpStatCard, $"{enemy.CurrentHp}/{enemy.MaxHp}", enemy.MaxHp, hpBaseline, $"上限基线 {(int)hpBaseline}");
            UpdateStatBarCard(_atkStatCard, enemy.Attack.ToString(CultureInfo.InvariantCulture), enemy.Attack, 45f, "参考基线 45");
            UpdateStatBarCard(_defStatCard, enemy.Defense.ToString(CultureInfo.InvariantCulture), enemy.Defense, 24f, "参考基线 24");
            UpdateStatBarCard(
                _spdStatCard,
                enemy.Speed.ToString(CultureInfo.InvariantCulture),
                enemy.Speed,
                22f,
                enemy.Speed >= 15 ? "高速先手威胁" : (enemy.Speed >= 10 ? "常规出手节奏" : "后手重装节奏"));

            if (_starLawCardValueText != null)
            {
                _starLawCardValueText.text = $"<b>{enemy.MaxUltimatePoints}</b> <size=16><color=#94A3B8>格</color></size>";
            }

            int clampedPips = Mathf.Clamp(enemy.MaxUltimatePoints, 0, _starLawPips.Count);
            for (int i = 0; i < _starLawPips.Count; i++)
            {
                Image pip = _starLawPips[i];
                if (pip == null)
                {
                    continue;
                }

                bool active = i < clampedPips;
                pip.color = active ? EnemyAmberAccent : BarTrackBg;
                Outline pipOutline = pip.GetComponent<Outline>();
                if (pipOutline != null)
                {
                    pipOutline.effectColor = active ? EnemyOrangeAccent : TacticalUiTheme.SlateBorder;
                }
            }

            double defaultCrit = CharacterBase.GetDefaultCritRate(enemy.RoleType);
            double defaultCritResist = CharacterBase.GetDefaultCritResist(enemy.RoleType);
            double defaultBlock = CharacterBase.GetDefaultBlockRate(enemy.RoleType);
            double defaultPierce = CharacterBase.GetDefaultPierceRate(enemy.RoleType);

            UpdateRateBadge(_critRateBadge, enemy.CritRate, Math.Abs(enemy.CritRate - defaultCrit) > 0.0001);
            UpdateRateBadge(_critResistBadge, enemy.CritResist, Math.Abs(enemy.CritResist - defaultCritResist) > 0.0001);
            UpdateRateBadge(_blockRateBadge, enemy.BlockRate, Math.Abs(enemy.BlockRate - defaultBlock) > 0.0001);
            UpdateRateBadge(_pierceRateBadge, enemy.PierceRate, Math.Abs(enemy.PierceRate - defaultPierce) > 0.0001);
        }

        private void RenderSpecialStatsTab(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (_specialElementCardText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
                string elementHex = GetElementColorHex(enemy.Element);
                string attachMode = enemy.Element == ElementType.None
                    ? "无元素相态（纯物理/星阵直伤）"
                    : (enemy.Element.IsDirectlyAttachable()
                        ? "可直接附着型（攻击可挂底元素触发【共振】）"
                        : "干涉触发型（攻击触发既有附着元素反应）");

                string raw =
                    $"<color=#F97316><b>> 元素属性 // ELEMENT</b></color>\n"
                    + $"相态属性：<color={elementHex}><b>{elementName}</b></color>\n"
                    + $"附着特性：{attachMode}\n"
                    + $"法则关联：【七元法则】 / 【共振】";
                _specialElementCardText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }

            if (_specialPassiveCardText != null)
            {
                string passiveName = ResolvePassiveDisplayName(enemy, profile);
                string passiveDesc = ResolvePassiveDescription(enemy, profile);
                string rolePassiveToken = FormatRolePassiveToken(enemy.RoleType);
                string raw =
                    $"<color=#F59E0B><b>> 职业被动 // PASSIVE</b></color>\n"
                    + $"<b>{passiveName}</b>  {rolePassiveToken}\n"
                    + $"{passiveDesc}";
                _specialPassiveCardText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }
        }

        private void RenderDossierTab(
            UnitPlacementInfo enemy,
            CharacterProfile profile,
            string roleName,
            string elementName,
            string rowLabel)
        {
            if (_dossierHeaderText != null)
            {
                string threatLevel = enemy.IsBoss ? "SECTOR BOSS // 极危首领" : "HOSTILE // 星罗遗骸单位";
                _dossierHeaderText.text =
                    $"<color=#F97316><size=15>{threatLevel}</size></color>\n"
                    + $"<b>{profile.DisplayName}</b>  <color=#94A3B8>UNIT-ID: {enemy.UnitId}</color>";
            }

            if (_dossierMetaText != null)
            {
                string metaRaw =
                    $"序列编号：{enemy.UnitId}    |    阵法站位：{rowLabel} #{enemy.SlotIndex}\n"
                    + $"目标定位：{profile.Title}（{roleName}）    |    星级评定：{RarityTierUtility.FormatLabel(enemy.Rarity)}\n"
                    + $"元素谱系：{elementName}（【七元法则】）    |    固有【星律】：{enemy.MaxUltimatePoints} 格 / 【星御】防护";
                _dossierMetaText.text = FormatKeywordRichText(metaRaw, _keywordParser, profile.CustomKeywords);
            }

            if (_dossierArchiveBodyText != null)
            {
                string bodyRaw =
                    "<color=#F59E0B><b>> 星罗遗骸 // REMNANT ARCHIVE</b></color>\n"
                    + $"观测目标「{profile.DisplayName}」归属于失落星域的「星罗遗骸」失控自律编组。"
                    + "其核心回路仍以古老【星频】驱动，当能量累积达到【星律】阈值时，会引发高危【共振】并展开压制打击。\n\n"
                    + "<color=#94A3B8>[ 完整敌方渊源与星罗遗骸解密档案待后续章节剧情接入 ]</color>";
                _dossierArchiveBodyText.text = FormatKeywordRichText(bodyRaw, _keywordParser, profile.CustomKeywords);
            }
        }

        private void RenderBottomSkillSlots(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (_basicAttackSlot != null && _basicAttackSlot.NameText != null)
            {
                _basicAttackSlot.NameText.text = $"<b>{profile.BasicAttackName}</b>";
                if (_basicAttackSlot.SubBadgeText != null)
                {
                    _basicAttackSlot.SubBadgeText.text = $"倍率 {FormatMultiplierPercent(profile.BasicAttackMultiplier)}";
                }
            }

            if (_passiveSlot != null && _passiveSlot.NameText != null)
            {
                _passiveSlot.NameText.text = $"<b>{ResolvePassiveDisplayName(enemy, profile)}</b>";
                if (_passiveSlot.SubBadgeText != null)
                {
                    _passiveSlot.SubBadgeText.text = "固有生效";
                }
            }

            if (_ultimateSlot != null && _ultimateSlot.NameText != null)
            {
                _ultimateSlot.NameText.text = $"<b>{profile.UltimateName}</b>";
                if (_ultimateSlot.SubBadgeText != null)
                {
                    _ultimateSlot.SubBadgeText.text = $"<color=#F59E0B>星律 {enemy.MaxUltimatePoints} 格</color>";
                }
            }
        }

        private void RenderEmptyDetail()
        {
            if (_topEnemyNameText != null)
            {
                _topEnemyNameText.text = "<color=#94A3B8>暂无在阵敌军</color>";
            }

            if (_topMetaBadgesText != null)
            {
                _topMetaBadgesText.text = string.Empty;
            }

            if (_topStarLawBadgeText != null)
            {
                _topStarLawBadgeText.text = string.Empty;
            }

            if (_infoPositioningText != null)
            {
                _infoPositioningText.text = "当前关卡暂无可查看的敌方单位。";
            }

            ClearInfoCustomKeywordCards();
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

        private void AttachKeywordLinkHoverRelay(TMP_Text text)
        {
            if (text == null)
            {
                return;
            }

            text.richText = true;
            text.raycastTarget = true;

            KeywordLinkHoverRelay relay = text.GetComponent<KeywordLinkHoverRelay>();
            if (relay == null)
            {
                relay = text.gameObject.AddComponent<KeywordLinkHoverRelay>();
            }

            relay.Bind(
                text,
                () => _keywordParser.Catalog,
                HandleConceptKeywordHovered,
                HandleConceptKeywordHoverExited);

            if (!_linkHoverRelays.Contains(relay))
            {
                _linkHoverRelays.Add(relay);
            }
        }

        private void ResetLinkHoverRelays()
        {
            for (int i = 0; i < _linkHoverRelays.Count; i++)
            {
                if (_linkHoverRelays[i] != null)
                {
                    _linkHoverRelays[i].ResetState();
                }
            }
        }

        private KeywordTooltipCardView ResolveExistingConceptKeywordCard()
        {
            return conceptKeywordPopupCard != null ? conceptKeywordPopupCard : _runtimeConceptKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateConceptKeywordCard()
        {
            if (conceptKeywordPopupCard != null)
            {
                conceptKeywordPopupCard.SetNonInteractiveTooltipMode(true);
                return conceptKeywordPopupCard;
            }

            if (_runtimeConceptKeywordCard == null)
            {
                Transform parent = ResolvePopupParent();
                _runtimeConceptKeywordCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSourceText,
                    "EnemyDetailKeywordPopup_Runtime");
                _runtimeConceptKeywordCard.SetNonInteractiveTooltipMode(true);
            }

            return _runtimeConceptKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateSkillFallbackCard()
        {
            if (_runtimeSkillFallbackCard == null)
            {
                Transform parent = ResolvePopupParent();
                _runtimeSkillFallbackCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSourceText,
                    "EnemyDetailSkillPopup_Runtime");
                if (_runtimeSkillFallbackCard.DescriptionText != null)
                {
                    AttachKeywordLinkHoverRelay(_runtimeSkillFallbackCard.DescriptionText);
                }
            }

            return _runtimeSkillFallbackCard;
        }

        private static string SanitizeCustomKeywordName(string rawTitle)
        {
            if (string.IsNullOrWhiteSpace(rawTitle))
            {
                return "技能详情";
            }

            var sb = new StringBuilder(rawTitle.Length);
            for (int i = 0; i < rawTitle.Length; i++)
            {
                char ch = rawTitle[i];
                if (ch == '【' || ch == '】' || ch == '[' || ch == ']'
                    || ch == '(' || ch == ')' || ch == '（' || ch == '）'
                    || ch == (char)0x25B6)
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(ch);
                }
            }

            string cleaned = sb.ToString().Trim();
            return cleaned.Length > 0 ? cleaned : "技能详情";
        }

        private Transform ResolvePopupParent()
        {
            Canvas parentCanvas = GetComponentInParent<Canvas>();
            Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            return rootCanvas != null ? rootCanvas.transform : transform;
        }

        private void PositionPopupCard(RectTransform cardRect, Vector2 screenPosition)
        {
            if (cardRect == null)
            {
                return;
            }

            Canvas parentCanvas = GetComponentInParent<Canvas>();
            Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            RectTransform parentRect = cardRect.parent as RectTransform;
            if (parentRect == null)
            {
                cardRect.position = screenPosition + new Vector2(20f, -20f);
                return;
            }

            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPosition, cam, out Vector2 cursorLocal))
            {
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 cardSize = cardRect.rect.size;
                if (cardSize.x <= 0f)
                {
                    cardSize.x = KeywordTooltipCardView.DefaultCardWidth;
                }

                if (cardSize.y <= 0f)
                {
                    cardSize.y = KeywordTooltipCardView.DefaultMinCardHeight;
                }

                const float edgePad = 20f;
                const float offsetX = 22f;
                const float offsetY = 18f;

                float desiredLeft = cursorLocal.x + offsetX;
                if (desiredLeft + cardSize.x > halfParent.x - edgePad)
                {
                    desiredLeft = cursorLocal.x - offsetX - cardSize.x;
                }

                float desiredTop = cursorLocal.y - offsetY;
                if (desiredTop - cardSize.y < -halfParent.y + edgePad)
                {
                    desiredTop = cursorLocal.y + offsetY + cardSize.y;
                }

                float minLeft = -halfParent.x + edgePad;
                float maxLeft = halfParent.x - edgePad - cardSize.x;
                if (maxLeft >= minLeft)
                {
                    desiredLeft = Mathf.Clamp(desiredLeft, minLeft, maxLeft);
                }

                float minTop = -halfParent.y + edgePad + cardSize.y;
                float maxTop = halfParent.y - edgePad;
                if (maxTop >= minTop)
                {
                    desiredTop = Mathf.Clamp(desiredTop, minTop, maxTop);
                }

                Vector2 pivot = cardRect.pivot;
                cardRect.anchoredPosition = new Vector2(
                    desiredLeft + cardSize.x * pivot.x,
                    desiredTop - cardSize.y * (1f - pivot.y));
            }
        }

        private string ResolveConceptShortSummary(string bracketedToken)
        {
            if (_keywordParser.TryParseSingleToken(bracketedToken, out KeywordTextToken token)
                && token.IsKeyword
                && token.Keyword != null)
            {
                return token.Keyword.ShortDescription;
            }

            return string.Empty;
        }

        private void ClearInfoCustomKeywordCards()
        {
            for (int i = 0; i < _infoCustomKeywordCards.Count; i++)
            {
                if (_infoCustomKeywordCards[i] != null)
                {
                    DestroyObjectSafe(_infoCustomKeywordCards[i]);
                }
            }

            _infoCustomKeywordCards.Clear();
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

        private static void UpdateStatBarCard(StatBarCardBinding card, string displayValue, int numericValue, float maxReference, string subLabel)
        {
            if (card == null)
            {
                return;
            }

            if (card.ValueText != null)
            {
                card.ValueText.text = $"<b>{displayValue}</b>";
            }

            if (card.SubText != null)
            {
                card.SubText.text = subLabel ?? string.Empty;
            }

            if (card.BarFillRect != null)
            {
                float ratio = maxReference > 0f ? Mathf.Clamp01(numericValue / maxReference) : 0f;
                card.BarFillRect.anchorMax = new Vector2(Mathf.Max(0.06f, ratio), 1f);
            }
        }

        private static void UpdateRateBadge(RateBadgeBinding badge, double rate, bool isOverridden)
        {
            if (badge == null)
            {
                return;
            }

            if (badge.ValueText != null)
            {
                badge.ValueText.text = $"<b>{FormatRatePercent(rate)}</b>";
            }

            if (badge.NoteText != null)
            {
                badge.NoteText.text = isOverridden ? "专属特化" : "职业默认";
                badge.NoteText.color = isOverridden ? EnemyAmberAccent : TacticalUiTheme.TextMuted;
            }

            if (badge.Border != null)
            {
                badge.Border.effectColor = isOverridden
                    ? new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.75f)
                    : TacticalUiTheme.SlateBorder;
            }
        }

        private static string FormatKeywordRichText(
            string rawText,
            KeywordTextParser parser,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                return string.Empty;
            }

            KeywordParseResult parsed = parser.Parse(rawText);
            return KeywordTooltipCardView.FormatRichText(parsed, customKeywords, includeLinks: true);
        }

        private static string FormatRatePercent(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0.0)
            {
                return "0%";
            }

            double rounded = Math.Round(rate * 100.0, 1, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0.#", CultureInfo.InvariantCulture)}%";
        }

        private static string FormatMultiplierPercent(double multiplier)
        {
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
            {
                return "100%";
            }

            double rounded = Math.Round(multiplier * 100.0, 0, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0", CultureInfo.InvariantCulture)}%";
        }

        private static string AppendMultiplierIfUseful(string description, double multiplier)
        {
            string desc = description ?? string.Empty;
            if (multiplier > 0.0 && Math.Abs(multiplier - 1.0) > 0.001 && desc.IndexOf('%') < 0)
            {
                return $"{desc}（技能倍率 {FormatMultiplierPercent(multiplier)}）";
            }

            return desc;
        }

        private static string FormatDepthRowLabel(int slotIndex)
        {
            if (slotIndex <= 3)
            {
                return "前排";
            }

            if (slotIndex <= 6)
            {
                return "中排";
            }

            return "后排";
        }

        private static string ResolveFormationPositionAdvice(RoleType roleType, bool isBoss)
        {
            if (isBoss)
            {
                return "多阶段核心首领，建议优先处理前排护盾/援护单位，留好爆发与驱散节奏。";
            }

            switch (roleType)
            {
                case RoleType.Tank:
                    return "前排承伤核心，拥有较高防御与格挡，建议以破击、元素反应或穿透伤害快速击穿。";
                case RoleType.DPS:
                    return "高威胁主力输出，身板偏脆但爆发惊人，建议利用点杀或控制打断其【星律】节奏。";
                case RoleType.Speedster:
                    return "高机动先手干扰单位，优先压制我方出手权，建议注意前排承伤与速度差。";
                default:
                    return "攻防均衡的多面手单位，擅长协同阵型维持持续压制。";
            }
        }

        private static string FormatRolePassiveToken(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "【坦克被动】";
                case RoleType.DPS:
                    return "【主攻被动】";
                case RoleType.Speedster:
                    return "【速攻被动】";
                default:
                    return "【均衡被动】";
            }
        }

        private static string ResolvePassiveDisplayName(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.PassiveName))
            {
                return profile.PassiveName;
            }

            return CharacterProfileCatalog.GetRolePassiveName(enemy.RoleType);
        }

        private static string ResolvePassiveDescription(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && !StringComparer.Ordinal.Equals(profile.PassiveDescription, "待实装"))
            {
                return profile.PassiveDescription;
            }

            return CharacterProfileCatalog.GetRolePassiveDescription(enemy.RoleType);
        }

        private static string GetElementColorHex(ElementType element)
        {
            switch (element)
            {
                case ElementType.Pyro:
                    return "#F87171";
                case ElementType.Hydro:
                    return "#38BDF8";
                case ElementType.Electro:
                    return "#C084FC";
                case ElementType.Cryo:
                    return "#67E8F9";
                case ElementType.Anemo:
                    return "#34D399";
                case ElementType.Geo:
                    return "#F59E0B";
                case ElementType.Dendro:
                    return "#84CC16";
                default:
                    return "#CBD5E1";
            }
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
