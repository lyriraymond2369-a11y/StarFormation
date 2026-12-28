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
    public sealed class CharacterInfoPageView : MonoBehaviour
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
                Vector2 position = eventData != null ? eventData.position : Vector2.zero;
                _onEnter?.Invoke(_kind, position);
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
        /// 主动触发指定技能槽悬停显示（同时供指针事件与测试调用）。
        /// </summary>
        public void ShowSkillSlotTooltip(SkillSlotKind kind, Vector2 screenPosition)
        {
            HideConceptKeywordTooltip();

            if (hoverTooltipView == null)
            {
                return;
            }

            UnitTemplate unit = FindUnit(_selectedUnitId);
            if (unit == null)
            {
                return;
            }

            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            string slotTitle;
            string slotDescription;

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    slotTitle = $"> 普攻：{profile.BasicAttackName}";
                    slotDescription = $"{CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier)}\n{profile.BasicAttackDescription}";
                    break;

                case SkillSlotKind.Passive:
                    string passiveName = ResolvePassiveDisplayName(unit, profile);
                    string passiveDesc = ResolvePassiveDescription(unit, profile);
                    slotTitle = $"> 被动：{passiveName}";
                    slotDescription = passiveDesc;
                    break;

                default:
                    slotTitle = $"> 大招：{profile.UltimateName}";
                    bool isUltimateImplemented = UnitHoverTooltipView.IsUltimateImplemented(profile);
                    string rawUltimateDesc = isUltimateImplemented
                        || (!string.IsNullOrWhiteSpace(profile.UltimateDescription)
                            && profile.UltimateDescription.IndexOf("待实装", StringComparison.Ordinal) >= 0)
                        ? profile.UltimateDescription
                        : $"{profile.UltimateDescription}（大招·待实装）";
                    slotDescription = $"{CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier)}\n{rawUltimateDesc}";
                    break;
            }

            _activeSkillSlotKind = kind;
            hoverTooltipView.ShowSkillSlot(
                slotTitle,
                slotDescription,
                screenPosition,
                _keywordParser,
                profile.CustomKeywords);
        }

        /// <summary>
        /// 弹出概念/通用词条悬停说明浮卡（支持【星律】/【星频】/【星御】/【七元法则】/【共振】及全量 KeywordCatalog 词条）。
        /// </summary>
        public bool ShowConceptKeywordTooltip(string tokenText, Vector2 screenPosition)
        {
            if (string.IsNullOrWhiteSpace(tokenText))
            {
                HideConceptKeywordTooltip();
                return false;
            }

            if (!_keywordParser.TryParseSingleToken(tokenText, out KeywordTextToken token) || !token.IsKeyword)
            {
                HideConceptKeywordTooltip();
                return false;
            }

            KeywordTooltipCardView card = ResolveOrCreateConceptKeywordCard();
            if (card == null)
            {
                return false;
            }

            _activeKeywordTokenText = token.Text;
            card.SetNonInteractiveTooltipMode(true);
            card.BindToken(token, _keywordParser);
            RectTransform cardRect = card.transform as RectTransform;
            if (cardRect != null)
            {
                cardRect.SetAsLastSibling();
                if (cardRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
                }

                PositionConceptKeywordCard(cardRect, screenPosition);
            }

            return true;
        }

        /// <summary>
        /// 隐藏角色信息页内的概念词条悬停浮卡。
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
        /// 将包含 【词条名】 的文本转为带可交互 &lt;link&gt; 的 TMP 富文本（默认使用 KeywordCatalog.Default）。
        /// </summary>
        public static string FormatKeywordRichText(string rawText, KeywordTextParser parser = null)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                return string.Empty;
            }

            KeywordTextParser effectiveParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = effectiveParser.Parse(rawText, 0);
            return KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
        }

        /// <summary>
        /// 按单位基础四维、二级战斗率与【星律】上限计算展示用综合评分（纯确定性表现值）。
        /// </summary>
        public static int CalculateCombatRating(UnitTemplate unit)
        {
            if (unit == null)
            {
                return 0;
            }

            double critRate = unit.CritRate ?? CharacterBase.GetDefaultCritRate(unit.RoleType);
            double critResist = unit.CritResist ?? CharacterBase.GetDefaultCritResist(unit.RoleType);
            double blockRate = unit.BlockRate ?? CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double pierceRate = unit.PierceRate ?? CharacterBase.GetDefaultPierceRate(unit.RoleType);
            int starLaw = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);

            double score = unit.MaxHp * 2.2
                + unit.Attack * 18.0
                + unit.Defense * 22.0
                + unit.Speed * 16.0
                + (critRate + critResist + blockRate + pierceRate) * 420.0
                + Math.Max(1, 9 - starLaw) * 24.0;
            return Math.Max(0, (int)Math.Round(score, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// 提取角色指定技能/被动槽位文案中引用的专有词条（按出现顺序去重，不含全局普通词条）。
        /// </summary>
        public static IReadOnlyList<CharacterCustomKeyword> ExtractSlotCustomKeywords(
            CharacterProfile profile,
            SkillSlotKind kind)
        {
            if (profile == null || profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.BasicAttackDescription,
                        profile.BasicAttackName);

                case SkillSlotKind.Passive:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.PassiveDescription,
                        profile.PassiveName);

                default:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.UltimateDescription,
                        profile.UltimateName);
            }
        }

        /// <summary>
        /// 格式化百分比数值（如 0.20 -> "20%"，0.125 -> "12.5%"）。
        /// </summary>
        public static string FormatRatePercent(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0.0)
            {
                return "0%";
            }

            double rounded = Math.Round(rate * 100.0, 1, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0.#", CultureInfo.InvariantCulture)}%";
        }

        /// <summary>
        /// 生成左侧「数值视图」的完整摘要文本（含 T14.5 暴击率/防暴率/格挡率/破击率与大招点数上限）。
        /// 保留纯文本返回格式以兼容既有单测断言。
        /// </summary>
        public static string BuildStatsSummaryText(UnitTemplate unit, CharacterProfile profile)
        {
            if (unit == null)
            {
                return string.Empty;
            }

            CharacterProfile effectiveProfile = profile
                ?? CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            RarityTier effectiveRarity = ResolveEffectiveRarity(unit, effectiveProfile);
            string roleName = UnitSlotView.FormatRoleShortName(unit.RoleType);
            double resolvedCritRate = unit.CritRate ?? CharacterBase.GetDefaultCritRate(unit.RoleType);
            double resolvedCritResist = unit.CritResist ?? CharacterBase.GetDefaultCritResist(unit.RoleType);
            double resolvedBlockRate = unit.BlockRate ?? CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double resolvedPierceRate = unit.PierceRate ?? CharacterBase.GetDefaultPierceRate(unit.RoleType);
            int maxUltimatePoints = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);

            string critRate = FormatRatePercent(resolvedCritRate);
            string critResist = FormatRatePercent(resolvedCritResist);
            string blockRate = FormatRatePercent(resolvedBlockRate);
            string pierceRate = FormatRatePercent(resolvedPierceRate);

            return $"定位：{effectiveProfile.Title} ({roleName})\n"
                + $"星级：{RarityTierUtility.FormatLabel(effectiveRarity)}\n"
                + $"HP：{unit.MaxHp}\n"
                + $"ATK：{unit.Attack}\n"
                + $"DEF：{unit.Defense}\n"
                + $"SPD：{unit.Speed}\n"
                + $"暴击率：{critRate}\n"
                + $"防暴率：{critResist}\n"
                + $"格挡率：{blockRate}\n"
                + $"破击率：{pierceRate}\n"
                + $"【星律】：{maxUltimatePoints}";
        }

        /// <summary>
        /// 隐藏技能槽悬停浮窗。
        /// </summary>
        public void HideSkillSlotTooltip()
        {
            _activeSkillSlotKind = null;
            hoverTooltipView?.Hide();
        }

        /// <summary>
        /// 每帧离开复检：
        /// 1) 概念/二级词条解释卡可见时，若宿主 TMP_Text 失活或鼠标不再命中当前 &lt;link&gt;，当帧立即隐藏并静默重置 Relay；
        /// 2) 技能浮窗可见时，若鼠标既不在触发该浮窗的技能槽上、也不在技能浮窗自身矩形内，当帧立即隐藏技能浮窗及二级词条卡。
        /// </summary>
        internal void ValidateActiveTooltipsHover(Vector2? pointerScreenPositionOverride = null)
        {
            bool hasConceptPopup = IsConceptKeywordPopupVisible;
            bool hasSkillTooltip = hoverTooltipView != null && hoverTooltipView.IsVisible && _activeSkillSlotKind.HasValue;
            if (!hasConceptPopup && !hasSkillTooltip)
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

            if (hasSkillTooltip && hasPointer)
            {
                RectTransform slotRect = ResolveSkillSlotRect(_activeSkillSlotKind.Value);
                bool inSlot = slotRect != null
                    && slotRect.gameObject.activeInHierarchy
                    && IsScreenPointInRect(slotRect, pointerPos);
                bool inTooltip = hoverTooltipView.IsScreenPointInsideTooltipAreas(pointerPos);

                if (!inSlot && !inTooltip)
                {
                    HideSkillSlotTooltip();
                    HideConceptKeywordTooltip();
                }
                else if (hoverTooltipView.IsHoveredKeywordPopupVisible)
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
                    return basicAttackSlot;
                case SkillSlotKind.Passive:
                    return passiveSlot;
                default:
                    return ultimateSlot;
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

        private void HandleCloseClicked()
        {
            Close();
            CloseRequested?.Invoke();
        }

        private void HandleViewToggleClicked()
        {
            ToggleViewMode();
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
            hoverTooltipView?.RequestHideFromTrigger();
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
                Canvas parentCanvas = GetComponentInParent<Canvas>();
                Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
                Transform parent = rootCanvas != null
                    ? rootCanvas.transform
                    : (pageRoot != null ? pageRoot.transform : transform);
                TMP_Text fontSource = ResolveFontSource();

                _runtimeConceptKeywordCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSource,
                    "CharacterInfoKeywordPopup_Runtime");
                _runtimeConceptKeywordCard.SetNonInteractiveTooltipMode(true);
            }

            return _runtimeConceptKeywordCard;
        }

        private void PositionConceptKeywordCard(RectTransform cardRect, Vector2 screenPosition)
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

        private TMP_Text ResolveFontSource()
        {
            if (statsSummaryText != null)
            {
                return statsSummaryText;
            }

            if (displayNameText != null)
            {
                return displayNameText;
            }

            if (titleText != null)
            {
                return titleText;
            }

            return basicAttackSlotLabel;
        }

        private RectTransform ResolveLeftPanelRect()
        {
            if (infoPanelRoot != null && infoPanelRoot.transform.parent is RectTransform infoParent)
            {
                return infoParent;
            }

            if (statsPanelRoot != null && statsPanelRoot.transform.parent is RectTransform statsParent)
            {
                return statsParent;
            }

            if (displayNameText != null && displayNameText.transform.parent is RectTransform nameParent)
            {
                return nameParent;
            }

            return null;
        }

        private void BuildModularLayoutIfNeeded()
        {
            if (_modularLayoutBuilt)
            {
                return;
            }

            RectTransform leftPanel = ResolveLeftPanelRect();
            if (leftPanel == null)
            {
                return;
            }

            _modularLayoutBuilt = true;
            TMP_Text fontSource = ResolveFontSource();

            // 1. 顶部核心指标条
            BuildTopMetricsBar(leftPanel, fontSource);

            // 2. 调整中部主内容容器尺寸，为右侧竖向 Tab 栏留出 114px 专属列宽
            ConfigureMainContentRect(infoPanelRoot != null ? infoPanelRoot.transform as RectTransform : null);
            ConfigureMainContentRect(statsPanelRoot != null ? statsPanelRoot.transform as RectTransform : null);

            // 3. 重构「信息」页签：左立绘框 + 右定位/专有词条卡
            BuildInfoTabLayout(fontSource);

            // 4. 构建「基础属性」3-2-1 模块化卡片网格
            BuildModularStatsGrid(fontSource);

            // 5. 构建「特殊属性」与「资讯」两个新增页签
            BuildSpecialStatsTab(leftPanel, fontSource);
            BuildDossierTab(leftPanel, fontSource);

            // 6. 构建右侧 4 格竖向 Tab 导航栏（位于主信息区与右侧角色池之间）
            BuildVerticalTabBar(leftPanel, fontSource);
        }

        private static void ConfigureMainContentRect(RectTransform contentRect)
        {
            if (contentRect == null)
            {
                return;
            }

            contentRect.anchorMin = Vector2.zero;
            contentRect.anchorMax = Vector2.one;
            contentRect.pivot = new Vector2(0.5f, 0.5f);
            contentRect.offsetMin = new Vector2(24f, 152f);
            contentRect.offsetMax = new Vector2(-134f, -138f);
        }

        private void BuildTopMetricsBar(RectTransform leftPanel, TMP_Text fontSource)
        {
            // 隐藏旧场景纯文本标题节点避免与顶部指标条重叠（渲染时仍继续更新其 text 保持兼容）
            if (displayNameText != null)
            {
                displayNameText.gameObject.SetActive(false);
            }

            if (titleText != null)
            {
                titleText.gameObject.SetActive(false);
            }

            Image barPanel = TacticalUiTheme.CreatePanel(
                "TopCoreMetricsBar",
                leftPanel,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.45f),
                1.5f);
            RectTransform barRect = barPanel.rectTransform;
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.offsetMin = new Vector2(24f, -126f);
            barRect.offsetMax = new Vector2(-24f, -12f);

            // 左侧发光饰条
            var accentGo = new GameObject("LeftAccentStripe", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(barPanel.transform, false);
            RectTransform accentRect = accentGo.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.offsetMin = Vector2.zero;
            accentRect.offsetMax = new Vector2(5f, 0f);
            Image accentImg = accentGo.GetComponent<Image>();
            accentImg.color = CyanAccent;
            accentImg.raycastTarget = false;

            // 左侧：角色名 + 定位/元素/星级标签
            _topUnitNameText = TacticalUiTheme.CreateText(
                "TopUnitName",
                barPanel.transform,
                fontSource,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform nameRect = _topUnitNameText.rectTransform;
            nameRect.anchorMin = new Vector2(0f, 0.5f);
            nameRect.anchorMax = new Vector2(0.46f, 1f);
            nameRect.offsetMin = new Vector2(22f, 2f);
            nameRect.offsetMax = new Vector2(-8f, -10f);
            _topUnitNameText.enableAutoSizing = true;
            _topUnitNameText.fontSizeMin = 20f;
            _topUnitNameText.fontSizeMax = 30f;
            _topUnitNameText.overflowMode = TextOverflowModes.Ellipsis;

            _topMetaTagsText = TacticalUiTheme.CreateText(
                "TopMetaTags",
                barPanel.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform metaRect = _topMetaTagsText.rectTransform;
            metaRect.anchorMin = new Vector2(0f, 0f);
            metaRect.anchorMax = new Vector2(0.46f, 0.5f);
            metaRect.offsetMin = new Vector2(22f, 10f);
            metaRect.offsetMax = new Vector2(-8f, -2f);
            _topMetaTagsText.enableAutoSizing = true;
            _topMetaTagsText.fontSizeMin = 14f;
            _topMetaTagsText.fontSizeMax = 18f;
            _topMetaTagsText.overflowMode = TextOverflowModes.Ellipsis;

            // 中右：综合评分徽章（琥珀金）
            Image ratingBadge = TacticalUiTheme.CreatePanel(
                "CombatRatingBadge",
                barPanel.transform,
                ElevatedCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.65f),
                1.5f);
            RectTransform ratingRect = ratingBadge.rectTransform;
            ratingRect.anchorMin = new Vector2(0.47f, 0f);
            ratingRect.anchorMax = new Vector2(0.63f, 1f);
            ratingRect.offsetMin = new Vector2(4f, 14f);
            ratingRect.offsetMax = new Vector2(-4f, -14f);

            _topCombatRatingText = TacticalUiTheme.CreateText(
                "CombatRatingText",
                ratingBadge.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            StretchRect(_topCombatRatingText.rectTransform, 8f, 6f);

            // 中右：【星律】上限徽章（青色，支持悬停解释）
            Image starLawBadge = TacticalUiTheme.CreatePanel(
                "StarLawCapBadge",
                barPanel.transform,
                ElevatedCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.70f),
                1.5f);
            RectTransform starLawRect = starLawBadge.rectTransform;
            starLawRect.anchorMin = new Vector2(0.64f, 0f);
            starLawRect.anchorMax = new Vector2(0.80f, 1f);
            starLawRect.offsetMin = new Vector2(4f, 14f);
            starLawRect.offsetMax = new Vector2(-4f, -14f);

            _topStarLawBadgeText = TacticalUiTheme.CreateText(
                "StarLawBadgeText",
                starLawBadge.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            StretchRect(_topStarLawBadgeText.rectTransform, 8f, 6f);
            AttachKeywordLinkHoverRelay(_topStarLawBadgeText);

            // 兼容并美化原有 ViewToggleButton（置顶对齐右上角）
            if (viewToggleButton != null)
            {
                RectTransform toggleRect = viewToggleButton.transform as RectTransform;
                if (toggleRect != null)
                {
                    toggleRect.SetParent(barPanel.transform, false);
                    toggleRect.anchorMin = new Vector2(0.81f, 0f);
                    toggleRect.anchorMax = new Vector2(1f, 1f);
                    toggleRect.pivot = new Vector2(0.5f, 0.5f);
                    toggleRect.offsetMin = new Vector2(8f, 22f);
                    toggleRect.offsetMax = new Vector2(-14f, -22f);
                }

                Image toggleBg = viewToggleButton.GetComponent<Image>();
                if (toggleBg != null)
                {
                    toggleBg.color = TacticalUiTheme.SecondaryButtonBg;
                }

                Outline toggleOutline = viewToggleButton.GetComponent<Outline>();
                if (toggleOutline == null)
                {
                    toggleOutline = viewToggleButton.gameObject.AddComponent<Outline>();
                }

                toggleOutline.effectColor = TacticalUiTheme.SlateBorder;
                toggleOutline.effectDistance = new Vector2(1.5f, -1.5f);
                if (viewToggleButtonLabel != null)
                {
                    viewToggleButtonLabel.fontSize = 17f;
                    viewToggleButtonLabel.color = TacticalUiTheme.TextPrimary;
                }
            }
        }

        private void BuildInfoTabLayout(TMP_Text fontSource)
        {
            if (infoPanelRoot == null)
            {
                return;
            }

            // 左侧立绘展示框（占 56% 宽）
            Image portraitFrame = TacticalUiTheme.CreatePanel(
                "PortraitShowcaseFrame",
                infoPanelRoot.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.42f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(portraitFrame.transform, 0.40f);
            RectTransform pfRect = portraitFrame.rectTransform;
            pfRect.anchorMin = new Vector2(0f, 0f);
            pfRect.anchorMax = new Vector2(0.56f, 1f);
            pfRect.offsetMin = Vector2.zero;
            pfRect.offsetMax = new Vector2(-8f, 0f);

            if (portraitImage != null)
            {
                portraitImage.transform.SetParent(portraitFrame.transform, false);
                StretchRect(portraitImage.rectTransform, 18f, 18f);
                portraitImage.preserveAspect = true;
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.transform.SetParent(portraitFrame.transform, false);
                StretchRect(portraitFallbackNameText.rectTransform, 24f, 24f);
                portraitFallbackNameText.color = TacticalUiTheme.TextPrimary;
            }

            // 右侧定位 + 专有词条列（占 44% 宽）
            var detailColGo = new GameObject("InfoDetailColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
            detailColGo.transform.SetParent(infoPanelRoot.transform, false);
            _infoDetailColumnRoot = detailColGo;
            RectTransform colRect = detailColGo.GetComponent<RectTransform>();
            colRect.anchorMin = new Vector2(0.56f, 0f);
            colRect.anchorMax = new Vector2(1f, 1f);
            colRect.offsetMin = new Vector2(8f, 0f);
            colRect.offsetMax = Vector2.zero;

            VerticalLayoutGroup colLayout = detailColGo.GetComponent<VerticalLayoutGroup>();
            colLayout.spacing = 12f;
            colLayout.childControlWidth = true;
            colLayout.childControlHeight = true;
            colLayout.childForceExpandWidth = true;
            colLayout.childForceExpandHeight = false;

            // 上卡：角色定位与星阵简介
            Image roleCard = TacticalUiTheme.CreatePanel(
                "InfoRoleSummaryCard",
                detailColGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement roleCardLe = roleCard.gameObject.AddComponent<LayoutElement>();
            roleCardLe.minHeight = 168f;
            roleCardLe.preferredHeight = 186f;

            _infoRoleSummaryText = TacticalUiTheme.CreateText(
                "InfoRoleSummaryText",
                roleCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_infoRoleSummaryText.rectTransform, 16f, 14f);
            _infoRoleSummaryText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_infoRoleSummaryText);

            // 下卡：角色专有词条区
            Image customKeywordsPanel = TacticalUiTheme.CreatePanel(
                "InfoCustomKeywordsCard",
                detailColGo.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.45f),
                1.5f);
            LayoutElement customPanelLe = customKeywordsPanel.gameObject.AddComponent<LayoutElement>();
            customPanelLe.flexibleHeight = 1f;
            customPanelLe.minHeight = 220f;

            VerticalLayoutGroup customVlg = customKeywordsPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            customVlg.padding = new RectOffset(16, 16, 14, 14);
            customVlg.spacing = 10f;
            customVlg.childControlWidth = true;
            customVlg.childControlHeight = true;
            customVlg.childForceExpandWidth = true;
            customVlg.childForceExpandHeight = false;

            TextMeshProUGUI customHeader = TacticalUiTheme.CreateText(
                "CustomKeywordsHeader",
                customKeywordsPanel.transform,
                fontSource,
                18f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            customHeader.text = "> 角色专有词条 // EXCLUSIVE";
            LayoutElement headerLe = customHeader.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 28f;
            headerLe.preferredHeight = 28f;

            var listGo = new GameObject("CustomKeywordsList", typeof(RectTransform), typeof(VerticalLayoutGroup));
            listGo.transform.SetParent(customKeywordsPanel.transform, false);
            VerticalLayoutGroup listVlg = listGo.GetComponent<VerticalLayoutGroup>();
            listVlg.spacing = 8f;
            listVlg.childControlWidth = true;
            listVlg.childControlHeight = true;
            listVlg.childForceExpandWidth = true;
            listVlg.childForceExpandHeight = false;
            LayoutElement listLe = listGo.AddComponent<LayoutElement>();
            listLe.flexibleHeight = 1f;
            _infoCustomKeywordListRoot = listGo.transform;
        }

        private void BuildModularStatsGrid(TMP_Text fontSource)
        {
            if (statsPanelRoot == null)
            {
                return;
            }

            if (statsSummaryText != null)
            {
                statsSummaryText.gameObject.SetActive(false);
            }

            var gridGo = new GameObject("ModularStatsGrid_3_2_1", typeof(RectTransform), typeof(VerticalLayoutGroup));
            gridGo.transform.SetParent(statsPanelRoot.transform, false);
            _modularStatsGridRoot = gridGo;
            StretchRect(gridGo.GetComponent<RectTransform>(), 0f, 0f);

            VerticalLayoutGroup rootVlg = gridGo.GetComponent<VerticalLayoutGroup>();
            rootVlg.spacing = 14f;
            rootVlg.childControlWidth = true;
            rootVlg.childControlHeight = true;
            rootVlg.childForceExpandWidth = true;
            rootVlg.childForceExpandHeight = false;

            // 第一排：3 张紧凑卡（HP / ATK / DEF）
            RectTransform row1 = CreateHorizontalRow("Row1_CoreTriad", gridGo.transform, 198f, 14f);
            _hpStatCard = CreateStatBarCard("StatCard_HP", row1, fontSource, "生命上限 // HP", HpBarColor);
            _atkStatCard = CreateStatBarCard("StatCard_ATK", row1, fontSource, "基础攻击 // ATK", AtkBarColor);
            _defStatCard = CreateStatBarCard("StatCard_DEF", row1, fontSource, "基础防御 // DEF", DefBarColor);

            // 第二排：2 张横卡（SPD + 【星律】上限）
            RectTransform row2 = CreateHorizontalRow("Row2_SpeedAndStarLaw", gridGo.transform, 198f, 14f);
            _spdStatCard = CreateStatBarCard("StatCard_SPD", row2, fontSource, "行动速度 // SPD", SpdBarColor);
            BuildStarLawCard(row2, fontSource);

            // 第三排：1 张全宽横卡（暴击率 / 防暴率 / 格挡率 / 破击率）
            Image row3Card = TacticalUiTheme.CreatePanel(
                "Row3_CombatRatesCard",
                gridGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement row3Le = row3Card.gameObject.AddComponent<LayoutElement>();
            row3Le.minHeight = 188f;
            row3Le.flexibleHeight = 1f;

            VerticalLayoutGroup row3Vlg = row3Card.gameObject.AddComponent<VerticalLayoutGroup>();
            row3Vlg.padding = new RectOffset(18, 18, 14, 16);
            row3Vlg.spacing = 12f;
            row3Vlg.childControlWidth = true;
            row3Vlg.childControlHeight = true;
            row3Vlg.childForceExpandWidth = true;
            row3Vlg.childForceExpandHeight = false;

            TextMeshProUGUI ratesHeader = TacticalUiTheme.CreateText(
                "RatesHeader",
                row3Card.transform,
                fontSource,
                18f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            ratesHeader.text = "> 战术对抗比率 // COMBAT RATES";
            LayoutElement ratesHeaderLe = ratesHeader.gameObject.AddComponent<LayoutElement>();
            ratesHeaderLe.minHeight = 26f;
            ratesHeaderLe.preferredHeight = 26f;

            RectTransform ratesRow = CreateHorizontalRow("RatesGridRow", row3Card.transform, 118f, 12f);
            LayoutElement ratesRowLe = ratesRow.GetComponent<LayoutElement>();
            ratesRowLe.flexibleHeight = 1f;

            _critRateBadge = CreateRateBadgeCell("Badge_CritRate", ratesRow, fontSource, "暴击率", AtkBarColor);
            _critResistBadge = CreateRateBadgeCell("Badge_CritResist", ratesRow, fontSource, "防暴率", DefBarColor);
            _blockRateBadge = CreateRateBadgeCell("Badge_BlockRate", ratesRow, fontSource, "格挡率", HpBarColor);
            _pierceRateBadge = CreateRateBadgeCell("Badge_PierceRate", ratesRow, fontSource, "破击率", AmberAccent);
        }

        private static RectTransform CreateHorizontalRow(string name, Transform parent, float preferredHeight, float spacing)
        {
            var rowGo = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            rowGo.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = rowGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            LayoutElement le = rowGo.GetComponent<LayoutElement>();
            le.minHeight = preferredHeight;
            le.preferredHeight = preferredHeight;
            return rowGo.GetComponent<RectTransform>();
        }

        private StatBarCardBinding CreateStatBarCard(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string title,
            Color accentColor)
        {
            Image card = TacticalUiTheme.CreatePanel(
                name,
                parent,
                DeepCardBg,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.48f),
                1.5f);

            var topBar = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(card.transform, false);
            RectTransform topRect = topBar.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(0f, -4f);
            topRect.offsetMax = Vector2.zero;
            Image topImg = topBar.GetComponent<Image>();
            topImg.color = accentColor;
            topImg.raycastTarget = false;

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                card.transform,
                fontSource,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(18f, -40f);
            titleRect.offsetMax = new Vector2(-18f, -14f);
            titleTmp.text = title;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                card.transform,
                fontSource,
                40f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform valRect = valueTmp.rectTransform;
            valRect.anchorMin = new Vector2(0f, 0.36f);
            valRect.anchorMax = new Vector2(1f, 0.78f);
            valRect.offsetMin = new Vector2(18f, 0f);
            valRect.offsetMax = new Vector2(-18f, 0f);

            TextMeshProUGUI subTmp = TacticalUiTheme.CreateText(
                "Sub",
                card.transform,
                fontSource,
                15f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Right,
                richText: false,
                wrap: false);
            RectTransform subRect = subTmp.rectTransform;
            subRect.anchorMin = new Vector2(0.45f, 0.38f);
            subRect.anchorMax = new Vector2(1f, 0.72f);
            subRect.offsetMin = new Vector2(0f, 0f);
            subRect.offsetMax = new Vector2(-18f, 0f);

            // 比例进度条
            var trackGo = new GameObject("BarTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(card.transform, false);
            RectTransform trackRect = trackGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(18f, 22f);
            trackRect.offsetMax = new Vector2(-18f, 34f);
            Image trackImg = trackGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("BarFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(trackGo.transform, false);
            RectTransform fillRect = fillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(0.5f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.color = accentColor;
            fillImg.raycastTarget = false;

            return new StatBarCardBinding
            {
                ValueText = valueTmp,
                SubText = subTmp,
                BarFillRect = fillRect
            };
        }

        private void BuildStarLawCard(Transform parent, TMP_Text fontSource)
        {
            Image card = TacticalUiTheme.CreatePanel(
                "StatCard_StarLaw",
                parent,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.65f),
                1.5f);

            var topBar = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(card.transform, false);
            RectTransform topRect = topBar.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(0f, -4f);
            topRect.offsetMax = Vector2.zero;
            Image topImg = topBar.GetComponent<Image>();
            topImg.color = AmberAccent;
            topImg.raycastTarget = false;

            _starLawCardLabelText = TacticalUiTheme.CreateText(
                "StarLawLabel",
                card.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform lblRect = _starLawCardLabelText.rectTransform;
            lblRect.anchorMin = new Vector2(0f, 1f);
            lblRect.anchorMax = new Vector2(1f, 1f);
            lblRect.offsetMin = new Vector2(18f, -42f);
            lblRect.offsetMax = new Vector2(-18f, -12f);
            _starLawCardLabelText.text = FormatKeywordRichText("【星律】上限 // STAR LAW", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardLabelText);

            _starLawCardValueText = TacticalUiTheme.CreateText(
                "StarLawValue",
                card.transform,
                fontSource,
                38f,
                AmberAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform valRect = _starLawCardValueText.rectTransform;
            valRect.anchorMin = new Vector2(0f, 0.36f);
            valRect.anchorMax = new Vector2(0.45f, 0.78f);
            valRect.offsetMin = new Vector2(18f, 0f);
            valRect.offsetMax = new Vector2(0f, 0f);

            _starLawCardSubText = TacticalUiTheme.CreateText(
                "StarLawSub",
                card.transform,
                fontSource,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform subRect = _starLawCardSubText.rectTransform;
            subRect.anchorMin = new Vector2(0.42f, 0.36f);
            subRect.anchorMax = new Vector2(1f, 0.78f);
            subRect.offsetMin = new Vector2(0f, 0f);
            subRect.offsetMax = new Vector2(-18f, 0f);
            _starLawCardSubText.text = FormatKeywordRichText("充满【星频】释放终极技", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardSubText);

            // 可视化频率格（最多 8 格）
            var pipRowGo = new GameObject("StarLawFrequencyPips", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pipRowGo.transform.SetParent(card.transform, false);
            RectTransform pipRect = pipRowGo.GetComponent<RectTransform>();
            pipRect.anchorMin = new Vector2(0f, 0f);
            pipRect.anchorMax = new Vector2(1f, 0f);
            pipRect.pivot = new Vector2(0.5f, 0f);
            pipRect.offsetMin = new Vector2(18f, 20f);
            pipRect.offsetMax = new Vector2(-18f, 38f);

            HorizontalLayoutGroup pipHlg = pipRowGo.GetComponent<HorizontalLayoutGroup>();
            pipHlg.spacing = 6f;
            pipHlg.childControlWidth = true;
            pipHlg.childControlHeight = true;
            pipHlg.childForceExpandWidth = true;
            pipHlg.childForceExpandHeight = true;

            _starLawPipImages.Clear();
            for (int i = 0; i < 8; i++)
            {
                Image pip = TacticalUiTheme.CreatePanel(
                    $"Pip_{i + 1}",
                    pipRowGo.transform,
                    BarTrackBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                _starLawPipImages.Add(pip);
            }
        }

        private RateBadgeBinding CreateRateBadgeCell(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string label,
            Color accentColor)
        {
            Image cell = TacticalUiTheme.CreatePanel(
                name,
                parent,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                cell.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform lRect = labelTmp.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.65f);
            lRect.anchorMax = new Vector2(1f, 1f);
            lRect.offsetMin = new Vector2(6f, 0f);
            lRect.offsetMax = new Vector2(-6f, -8f);
            labelTmp.text = label;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                cell.transform,
                fontSource,
                28f,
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
                fontSource,
                13f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform nRect = noteTmp.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.26f);
            nRect.offsetMin = new Vector2(6f, 6f);
            nRect.offsetMax = new Vector2(-6f, 0f);

            return new RateBadgeBinding
            {
                ValueText = valueTmp,
                NoteText = noteTmp,
                Border = cell.GetComponent<Outline>()
            };
        }

        private void BuildSpecialStatsTab(RectTransform leftPanel, TMP_Text fontSource)
        {
            var panelGo = new GameObject("SpecialStatsPanelRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(leftPanel, false);
            _specialStatsPanelRoot = panelGo;
            ConfigureMainContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 上半区：元素相态 + 职业被动（2 张并列卡）
            RectTransform topRow = CreateHorizontalRow("SpecialTopRow", panelGo.transform, 212f, 12f);

            Image elementCard = TacticalUiTheme.CreatePanel(
                "SpecialElementCard",
                topRow,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.50f),
                1.5f);
            _specialElementCardText = TacticalUiTheme.CreateText(
                "SpecialElementText",
                elementCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialElementCardText.rectTransform, 16f, 14f);
            _specialElementCardText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_specialElementCardText);

            Image passiveCard = TacticalUiTheme.CreatePanel(
                "SpecialPassiveCard",
                topRow,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.50f),
                1.5f);
            _specialPassiveCardText = TacticalUiTheme.CreateText(
                "SpecialPassiveText",
                passiveCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialPassiveCardText.rectTransform, 16f, 14f);
            _specialPassiveCardText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_specialPassiveCardText);

            // 下半区：5 项核心概念词条速查卡（全部接入悬停解释）
            Image glossaryPanel = TacticalUiTheme.CreatePanel(
                "CoreConceptGlossaryPanel",
                panelGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement glossaryLe = glossaryPanel.gameObject.AddComponent<LayoutElement>();
            glossaryLe.flexibleHeight = 1f;
            glossaryLe.minHeight = 320f;

            VerticalLayoutGroup glossaryVlg = glossaryPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            glossaryVlg.padding = new RectOffset(16, 16, 12, 14);
            glossaryVlg.spacing = 8f;
            glossaryVlg.childControlWidth = true;
            glossaryVlg.childControlHeight = true;
            glossaryVlg.childForceExpandWidth = true;
            glossaryVlg.childForceExpandHeight = false;

            TextMeshProUGUI glossaryHeader = TacticalUiTheme.CreateText(
                "GlossaryHeader",
                glossaryPanel.transform,
                fontSource,
                17f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            glossaryHeader.text = "> 星阵核心概念速查（悬停词条查看完整规则）";
            LayoutElement headerLe = glossaryHeader.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 26f;
            headerLe.preferredHeight = 26f;

            for (int i = 0; i < CoreConceptKeywordTokens.Length; i++)
            {
                string token = CoreConceptKeywordTokens[i];
                string shortDesc = ResolveConceptShortSummary(token);

                Image rowCard = TacticalUiTheme.CreatePanel(
                    $"ConceptCard_{i}",
                    glossaryPanel.transform,
                    ElevatedCardBg,
                    new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.30f),
                    1f);
                LayoutElement rowLe = rowCard.gameObject.AddComponent<LayoutElement>();
                rowLe.minHeight = 56f;
                rowLe.flexibleHeight = 1f;

                TextMeshProUGUI conceptTmp = TacticalUiTheme.CreateText(
                    "ConceptText",
                    rowCard.transform,
                    fontSource,
                    16f,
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

        private void BuildDossierTab(RectTransform leftPanel, TMP_Text fontSource)
        {
            var panelGo = new GameObject("DossierPanelRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(leftPanel, false);
            _dossierPanelRoot = panelGo;
            ConfigureMainContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 顶部序列编号卡
            Image headerCard = TacticalUiTheme.CreatePanel(
                "DossierHeaderCard",
                panelGo.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.55f),
                1.5f);
            LayoutElement headerLe = headerCard.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 112f;
            headerLe.preferredHeight = 112f;

            _dossierHeaderText = TacticalUiTheme.CreateText(
                "DossierHeaderText",
                headerCard.transform,
                fontSource,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierHeaderText.rectTransform, 20f, 12f);
            _dossierHeaderText.lineSpacing = 6f;

            // 中部观测元数据卡
            Image metaCard = TacticalUiTheme.CreatePanel(
                "DossierMetaCard",
                panelGo.transform,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement metaLe = metaCard.gameObject.AddComponent<LayoutElement>();
            metaLe.minHeight = 156f;
            metaLe.preferredHeight = 164f;

            _dossierMetaText = TacticalUiTheme.CreateText(
                "DossierMetaText",
                metaCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierMetaText.rectTransform, 20f, 16f);
            _dossierMetaText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierMetaText);

            // 底部背景档案占位卡（对齐世界观冷峻科幻风格）
            Image archiveCard = TacticalUiTheme.CreatePanel(
                "DossierArchiveCard",
                panelGo.transform,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.40f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(archiveCard.transform, 0.30f);
            LayoutElement archiveLe = archiveCard.gameObject.AddComponent<LayoutElement>();
            archiveLe.flexibleHeight = 1f;
            archiveLe.minHeight = 240f;

            _dossierArchiveBodyText = TacticalUiTheme.CreateText(
                "DossierArchiveBodyText",
                archiveCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierArchiveBodyText.rectTransform, 20f, 18f);
            _dossierArchiveBodyText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierArchiveBodyText);

            panelGo.SetActive(false);
        }

        private void BuildVerticalTabBar(RectTransform leftPanel, TMP_Text fontSource)
        {
            var barGo = new GameObject("VerticalDetailTabBar", typeof(RectTransform), typeof(VerticalLayoutGroup));
            barGo.transform.SetParent(leftPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.offsetMin = new Vector2(-124f, 152f);
            barRect.offsetMax = new Vector2(-20f, -138f);

            VerticalLayoutGroup vlg = barGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = true;

            _verticalTabs.Clear();
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.Info, "信息");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.BaseStats, "基础\n属性");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.SpecialStats, "特殊\n属性");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.Dossier, "资讯");
        }

        private void CreateVerticalTabButton(
            Transform parent,
            TMP_Text fontSource,
            DetailTabKind kind,
            string label)
        {
            var btnGo = new GameObject($"Tab_{kind}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnGo.transform.SetParent(parent, false);

            Image bg = btnGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.InsetBg;

            Outline border = btnGo.GetComponent<Outline>();
            border.effectColor = TacticalUiTheme.SlateBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            var stripeGo = new GameObject("ActiveStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(btnGo.transform, false);
            RectTransform stripeRect = stripeGo.GetComponent<RectTransform>();
            stripeRect.anchorMin = new Vector2(0f, 0f);
            stripeRect.anchorMax = new Vector2(0f, 1f);
            stripeRect.pivot = new Vector2(0f, 0.5f);
            stripeRect.offsetMin = Vector2.zero;
            stripeRect.offsetMax = new Vector2(5f, 0f);
            Image stripeImg = stripeGo.GetComponent<Image>();
            stripeImg.color = CyanAccent;
            stripeImg.raycastTarget = false;

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                btnGo.transform,
                fontSource,
                20f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: true);
            StretchRect(labelTmp.rectTransform, 8f, 6f);
            labelTmp.text = label;

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            DetailTabKind capturedKind = kind;
            btn.onClick.AddListener(() => SelectDetailTab(capturedKind));
            SfxController.AttachButtonSfx(btn);

            _verticalTabs.Add(new VerticalTabButtonBinding
            {
                Kind = kind,
                Button = btn,
                Background = bg,
                Border = border,
                AccentStripe = stripeImg,
                LabelText = labelTmp
            });
        }

        private void RefreshVerticalTabVisuals()
        {
            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                VerticalTabButtonBinding tab = _verticalTabs[i];
                if (tab == null)
                {
                    continue;
                }

                bool active = tab.Kind == _currentDetailTab;
                if (tab.Background != null)
                {
                    tab.Background.color = active ? TacticalUiTheme.CardSelectedBg : TacticalUiTheme.InsetBg;
                }

                if (tab.Border != null)
                {
                    tab.Border.effectColor = active ? CyanAccent : TacticalUiTheme.SlateBorder;
                }

                if (tab.AccentStripe != null)
                {
                    tab.AccentStripe.gameObject.SetActive(active);
                }

                if (tab.LabelText != null)
                {
                    tab.LabelText.color = active ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted;
                }
            }
        }

        private void EnhanceSkillSlotsVisuals()
        {
            if (_skillSlotsEnhanced)
            {
                return;
            }

            if (basicAttackSlot == null && passiveSlot == null && ultimateSlot == null)
            {
                return;
            }

            _skillSlotsEnhanced = true;
            TMP_Text fontSource = ResolveFontSource();

            ApplySkillSlotVisualChrome(
                basicAttackSlot,
                fontSource,
                "普攻 // ATK",
                CyanAccent,
                DeepCardBg,
                borderThickness: 1.5f);

            ApplySkillSlotVisualChrome(
                passiveSlot,
                fontSource,
                "被动 // PSV",
                HpBarColor,
                DeepCardBg,
                borderThickness: 1.5f);

            ApplySkillSlotVisualChrome(
                ultimateSlot,
                fontSource,
                "终极 // ULT",
                AmberAccent,
                new Color(0.118f, 0.086f, 0.047f, 0.96f),
                borderThickness: 2.2f);

            if (ultimateSlot != null)
            {
                _ultimateSlotCostBadgeText = TacticalUiTheme.CreateText(
                    "UltimateStarLawTag",
                    ultimateSlot,
                    fontSource,
                    14f,
                    AmberAccent,
                    TextAlignmentOptions.Right,
                    richText: true,
                    wrap: false);
                RectTransform costRect = _ultimateSlotCostBadgeText.rectTransform;
                costRect.anchorMin = new Vector2(0.5f, 1f);
                costRect.anchorMax = new Vector2(1f, 1f);
                costRect.offsetMin = new Vector2(0f, -28f);
                costRect.offsetMax = new Vector2(-12f, -6f);
                _ultimateSlotCostBadgeText.raycastTarget = false;
            }
        }

        private static void ApplySkillSlotVisualChrome(
            RectTransform slotRect,
            TMP_Text fontSource,
            string cornerBadge,
            Color accentColor,
            Color fillColor,
            float borderThickness)
        {
            if (slotRect == null)
            {
                return;
            }

            Image bg = slotRect.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = fillColor;
                bg.raycastTarget = true;
            }

            Outline outline = slotRect.GetComponent<Outline>();
            if (outline == null)
            {
                outline = slotRect.gameObject.AddComponent<Outline>();
            }

            outline.effectColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.78f);
            outline.effectDistance = new Vector2(borderThickness, -borderThickness);

            Transform existingBar = slotRect.Find("SkillSlotTopAccent");
            if (existingBar == null)
            {
                var barGo = new GameObject("SkillSlotTopAccent", typeof(RectTransform), typeof(Image));
                barGo.transform.SetParent(slotRect, false);
                RectTransform barRect = barGo.GetComponent<RectTransform>();
                barRect.anchorMin = new Vector2(0f, 1f);
                barRect.anchorMax = new Vector2(1f, 1f);
                barRect.pivot = new Vector2(0.5f, 1f);
                barRect.offsetMin = new Vector2(0f, -4f);
                barRect.offsetMax = Vector2.zero;
                Image barImg = barGo.GetComponent<Image>();
                barImg.color = accentColor;
                barImg.raycastTarget = false;
            }

            Transform existingBadge = slotRect.Find("SkillSlotCornerBadge");
            if (existingBadge == null)
            {
                TextMeshProUGUI badge = TacticalUiTheme.CreateText(
                    "SkillSlotCornerBadge",
                    slotRect,
                    fontSource,
                    14f,
                    accentColor,
                    TextAlignmentOptions.Left,
                    richText: false,
                    wrap: false);
                RectTransform badgeRect = badge.rectTransform;
                badgeRect.anchorMin = new Vector2(0f, 1f);
                badgeRect.anchorMax = new Vector2(0.65f, 1f);
                badgeRect.offsetMin = new Vector2(12f, -28f);
                badgeRect.offsetMax = new Vector2(0f, -6f);
                badge.text = cornerBadge;
                badge.raycastTarget = false;
            }
        }

        private void ConfigurePassiveSlotMinimalDisplay()
        {
            if (passiveSlotLabel == null)
            {
                return;
            }

            bool hidSiblingHeader = false;
            if (passiveSlot != null)
            {
                TMP_Text[] childTexts = passiveSlot.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < childTexts.Length; i++)
                {
                    TMP_Text childText = childTexts[i];
                    if (childText == null || childText == passiveSlotLabel)
                    {
                        continue;
                    }

                    childText.gameObject.SetActive(false);
                    hidSiblingHeader = true;
                }
            }

            if (hidSiblingHeader)
            {
                RectTransform labelRect = passiveSlotLabel.rectTransform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.anchoredPosition = Vector2.zero;
                labelRect.sizeDelta = new Vector2(-16f, -16f);
                passiveSlotLabel.alignment = TextAlignmentOptions.Center;
            }

            passiveSlotLabel.text = PassiveSlotSimpleLabel;
        }

        private void BindSkillHoverSlot(RectTransform slotRect, TMP_Text fallbackLabel, SkillSlotKind kind)
        {
            RectTransform targetRect = slotRect != null
                ? slotRect
                : (fallbackLabel != null ? fallbackLabel.rectTransform : null);

            if (targetRect == null)
            {
                return;
            }

            EnsureRaycastableSlot(targetRect, fallbackLabel);

            SkillSlotHoverRelay relay = targetRect.GetComponent<SkillSlotHoverRelay>();
            if (relay == null)
            {
                relay = targetRect.gameObject.AddComponent<SkillSlotHoverRelay>();
            }

            relay.Bind(kind, HandleSkillSlotPointerEnter, HandleSkillSlotPointerExit);
        }

        private static void EnsureRaycastableSlot(RectTransform slotRect, TMP_Text fallbackLabel)
        {
            Graphic selfGraphic = slotRect.GetComponent<Graphic>();
            if (selfGraphic != null)
            {
                selfGraphic.raycastTarget = true;
                return;
            }

            Graphic[] childGraphics = slotRect.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < childGraphics.Length; i++)
            {
                if (childGraphics[i] != null && childGraphics[i].raycastTarget)
                {
                    return;
                }
            }

            if (fallbackLabel != null)
            {
                fallbackLabel.raycastTarget = true;
            }
        }

        private void ConfigureRosterGridLayout()
        {
            if (rosterGridLayout == null && rosterContentRoot != null)
            {
                rosterGridLayout = rosterContentRoot.GetComponent<GridLayoutGroup>();
            }

            if (rosterGridLayout != null)
            {
                rosterGridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                rosterGridLayout.constraintCount = Mathf.Max(1, rosterColumnCount);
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

        private void RenderSelectedUnit(UnitTemplate unit)
        {
            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            RarityTier rarity = ResolveEffectiveRarity(unit, profile);
            ElementType element = ResolveEffectiveElement(unit, profile);
            string roleName = UnitSlotView.FormatRoleShortName(unit.RoleType);
            int maxUltimatePoints = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);
            int combatRating = CalculateCombatRating(unit);

            // 保持既有序列化文本字段赋值（兼容历史引用）
            if (displayNameText != null)
            {
                displayNameText.text = profile.DisplayName;
            }

            if (titleText != null)
            {
                titleText.richText = true;
                titleText.text = $"{profile.Title} · {RarityTierUtility.FormatRichTextLabel(rarity)}";
            }

            Sprite portrait = ResolvePortraitSprite(unit.UnitId);
            bool hasPortrait = portrait != null;

            if (portraitImage != null)
            {
                portraitImage.preserveAspect = true;
                portraitImage.sprite = portrait;
                portraitImage.gameObject.SetActive(hasPortrait);
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.text = profile.DisplayName;
                portraitFallbackNameText.gameObject.SetActive(!hasPortrait);
            }

            if (statsSummaryText != null)
            {
                string plainSummary = BuildStatsSummaryText(unit, profile);
                statsSummaryText.richText = true;
                statsSummaryText.text = FormatKeywordRichText(plainSummary, _keywordParser);
            }

            if (basicAttackSlotLabel != null)
            {
                basicAttackSlotLabel.text = profile.BasicAttackName;
            }

            if (passiveSlotLabel != null)
            {
                passiveSlotLabel.text = PassiveSlotSimpleLabel;
            }

            if (ultimateSlotLabel != null)
            {
                ultimateSlotLabel.text = profile.UltimateName;
            }

            if (_ultimateSlotCostBadgeText != null)
            {
                _ultimateSlotCostBadgeText.text = $"星律 {maxUltimatePoints}";
            }

            // 刷新 T26.6 模块化内容
            RenderTopMetricsBar(profile, rarity, element, roleName, combatRating, maxUltimatePoints);
            RenderInfoTabDetails(unit, profile, rarity, element, roleName);
            RenderModularStatsCards(unit, maxUltimatePoints);
            RenderSpecialStatsTab(unit, profile, element);
            RenderDossierTab(unit, profile, rarity, element, roleName, maxUltimatePoints);
        }

        private void RenderTopMetricsBar(
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName,
            int combatRating,
            int maxUltimatePoints)
        {
            if (_topUnitNameText != null)
            {
                _topUnitNameText.text = $"<b>{profile.DisplayName}</b>";
            }

            if (_topMetaTagsText != null)
            {
                string elementColorHex = GetElementColorHex(element);
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string rarityRich = RarityTierUtility.FormatRichTextLabel(rarity);
                _topMetaTagsText.text =
                    $"{profile.Title}  |  <color=#22D3EE>{roleName}</color>  |  "
                    + $"<color={elementColorHex}>{elementName}相态</color>  |  {rarityRich}";
            }

            if (_topCombatRatingText != null)
            {
                _topCombatRatingText.text =
                    $"<color=#94A3B8><size=14>综合评分</size></color>\n"
                    + $"<color=#F59E0B><size=26><b>{combatRating}</b></size></color>";
            }

            if (_topStarLawBadgeText != null)
            {
                string rawBadge = $"【星律】上限\n<color=#22D3EE><size=26><b>{maxUltimatePoints}</b></size></color>";
                _topStarLawBadgeText.text = FormatKeywordRichText(rawBadge, _keywordParser);
            }
        }

        private void RenderInfoTabDetails(
            UnitTemplate unit,
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName)
        {
            if (_infoRoleSummaryText != null)
            {
                string passiveName = ResolvePassiveDisplayName(unit, profile);
                string elementHex = GetElementColorHex(element);
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string summary =
                    $"<color=#22D3EE><b>> 战术定位</b></color>\n"
                    + $"定位：{profile.Title}（{roleName}）  |  星级：{RarityTierUtility.FormatLabel(rarity)}\n"
                    + $"相态：<color={elementHex}><b>{elementName}</b></color>（归属【七元法则】）\n"
                    + $"核心被动：{passiveName}\n"
                    + $"普攻倍率：{CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier)}";
                _infoRoleSummaryText.text = FormatKeywordRichText(summary, _keywordParser);
            }

            if (_infoCustomKeywordListRoot == null)
            {
                return;
            }

            ClearInfoCustomKeywordCards();
            TMP_Text fontSource = ResolveFontSource();

            if (profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                Image emptyCard = TacticalUiTheme.CreatePanel(
                    "NoCustomKeywordCard",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                LayoutElement emptyLe = emptyCard.gameObject.AddComponent<LayoutElement>();
                emptyLe.minHeight = 76f;

                TextMeshProUGUI emptyText = TacticalUiTheme.CreateText(
                    "EmptyText",
                    emptyCard.transform,
                    fontSource,
                    16f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(emptyText.rectTransform, 14f, 10f);
                emptyText.text = FormatKeywordRichText(
                    "当前星灵采用标准星阵构型，无独立专有词条。\n可悬停下方技能槽或切换至「特殊属性」查看【星律】【星频】等规则。",
                    _keywordParser);
                AttachKeywordLinkHoverRelay(emptyText);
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
                    new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.55f),
                    1.2f);
                LayoutElement kwLe = kwCard.gameObject.AddComponent<LayoutElement>();
                kwLe.minHeight = 82f;

                TextMeshProUGUI kwText = TacticalUiTheme.CreateText(
                    "CustomKeywordText",
                    kwCard.transform,
                    fontSource,
                    16f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.TopLeft,
                    richText: true,
                    wrap: true);
                StretchRect(kwText.rectTransform, 14f, 10f);
                kwText.lineSpacing = 4f;
                string displayName = KeywordDisplayGlossary.FormatDisplayName(kw.Name);
                string formattedDesc = FormatKeywordRichText(kw.Description, _keywordParser);
                kwText.text = $"<color=#22D3EE><b>【{displayName}】</b></color>\n{formattedDesc}";
                AttachKeywordLinkHoverRelay(kwText);
                _infoCustomKeywordCards.Add(kwCard.gameObject);
            }
        }

        private void RenderModularStatsCards(UnitTemplate unit, int maxUltimatePoints)
        {
            if (_modularStatsGridRoot == null)
            {
                return;
            }

            UpdateStatBarCard(_hpStatCard, unit.MaxHp, 240f, "基线 240");
            UpdateStatBarCard(_atkStatCard, unit.Attack, 45f, "基线 45");
            UpdateStatBarCard(_defStatCard, unit.Defense, 24f, "基线 24");
            UpdateStatBarCard(_spdStatCard, unit.Speed, 20f, unit.Speed >= 14 ? "先手高速" : (unit.Speed >= 10 ? "标准节奏" : "稳健后手"));

            if (_starLawCardValueText != null)
            {
                _starLawCardValueText.text = $"<b>{maxUltimatePoints}</b> <size=18><color=#94A3B8>格</color></size>";
            }

            int clampedPips = Mathf.Clamp(maxUltimatePoints, 0, _starLawPipImages.Count);
            for (int i = 0; i < _starLawPipImages.Count; i++)
            {
                Image pip = _starLawPipImages[i];
                if (pip == null)
                {
                    continue;
                }

                bool active = i < clampedPips;
                pip.color = active ? AmberAccent : BarTrackBg;
                Outline pipOutline = pip.GetComponent<Outline>();
                if (pipOutline != null)
                {
                    pipOutline.effectColor = active ? CyanAccent : TacticalUiTheme.SlateBorder;
                }
            }

            double defaultCrit = CharacterBase.GetDefaultCritRate(unit.RoleType);
            double defaultCritResist = CharacterBase.GetDefaultCritResist(unit.RoleType);
            double defaultBlock = CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double defaultPierce = CharacterBase.GetDefaultPierceRate(unit.RoleType);

            double resolvedCrit = unit.CritRate ?? defaultCrit;
            double resolvedCritResist = unit.CritResist ?? defaultCritResist;
            double resolvedBlock = unit.BlockRate ?? defaultBlock;
            double resolvedPierce = unit.PierceRate ?? defaultPierce;

            UpdateRateBadge(_critRateBadge, resolvedCrit, unit.CritRate.HasValue && Math.Abs(resolvedCrit - defaultCrit) > 0.0001);
            UpdateRateBadge(_critResistBadge, resolvedCritResist, unit.CritResist.HasValue && Math.Abs(resolvedCritResist - defaultCritResist) > 0.0001);
            UpdateRateBadge(_blockRateBadge, resolvedBlock, unit.BlockRate.HasValue && Math.Abs(resolvedBlock - defaultBlock) > 0.0001);
            UpdateRateBadge(_pierceRateBadge, resolvedPierce, unit.PierceRate.HasValue && Math.Abs(resolvedPierce - defaultPierce) > 0.0001);
        }

        private static void UpdateStatBarCard(StatBarCardBinding card, int value, float maxReference, string subLabel)
        {
            if (card == null)
            {
                return;
            }

            if (card.ValueText != null)
            {
                card.ValueText.text = $"<b>{value}</b>";
            }

            if (card.SubText != null)
            {
                card.SubText.text = subLabel ?? string.Empty;
            }

            if (card.BarFillRect != null)
            {
                float ratio = maxReference > 0f ? Mathf.Clamp01(value / maxReference) : 0f;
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
                badge.NoteText.color = isOverridden ? CyanAccent : TacticalUiTheme.TextMuted;
            }

            if (badge.Border != null)
            {
                badge.Border.effectColor = isOverridden
                    ? new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.70f)
                    : TacticalUiTheme.SlateBorder;
            }
        }

        private void RenderSpecialStatsTab(UnitTemplate unit, CharacterProfile profile, ElementType element)
        {
            if (_specialElementCardText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string elementHex = GetElementColorHex(element);
                string attachMode = element == ElementType.None
                    ? "无元素相态（纯物理/星阵直伤）"
                    : (element.IsDirectlyAttachable()
                        ? "可直接附着型（先手铺底触发【共振】反应）"
                        : "干涉触发型（攻击携带以引爆既有附着）");

                string raw =
                    $"<color=#22D3EE><b>> 元素相态 // ELEMENT</b></color>\n"
                    + $"相态属性：<color={elementHex}><b>{elementName}</b></color>\n"
                    + $"作用机制：{attachMode}\n"
                    + $"关联体系：【七元法则】 / 【共振】";
                _specialElementCardText.text = FormatKeywordRichText(raw, _keywordParser);
            }

            if (_specialPassiveCardText != null)
            {
                string passiveName = ResolvePassiveDisplayName(unit, profile);
                string passiveDesc = ResolvePassiveDescription(unit, profile);
                string raw =
                    $"<color=#F59E0B><b>> 职业与固有被动 // PASSIVE</b></color>\n"
                    + $"<b>{passiveName}</b>\n"
                    + $"{passiveDesc}";
                _specialPassiveCardText.text = FormatKeywordRichText(raw, _keywordParser);
            }
        }

        private void RenderDossierTab(
            UnitTemplate unit,
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName,
            int maxUltimatePoints)
        {
            if (_dossierHeaderText != null)
            {
                _dossierHeaderText.text =
                    $"<color=#22D3EE><size=15>STAR-ARCHIVE // 序列档案</size></color>\n"
                    + $"<b>{profile.DisplayName}</b>  <color=#94A3B8>UNIT-ID: {unit.UnitId}</color>";
            }

            if (_dossierMetaText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string metaRaw =
                    $"序列代号：{unit.UnitId}    |    编队职能：{profile.Title}（{roleName}）\n"
                    + $"星级评定：{RarityTierUtility.FormatLabel(rarity)}    |    相态谱系：{elementName}（【七元法则】）\n"
                    + $"固有【星律】：{maxUltimatePoints} 格    |    同步能源：【星频】 / 防护壁垒：【星御】";
                _dossierMetaText.text = FormatKeywordRichText(metaRaw, _keywordParser);
            }

            if (_dossierArchiveBodyText != null)
            {
                string bodyRaw =
                    "<color=#F59E0B><b>> 观测记录 // DOSSIER LOG</b></color>\n"
                    + $"目标个体「{profile.DisplayName}」已登记入九宫星阵编队序列。"
                    + "实战中通过积攒【星频】抵达固有【星律】阈值，可触发高维【共振】并展开终极战术投影。\n\n"
                    + "<color=#94A3B8>[ 完整背景故事与星域观测档案解密中 // 待 T26 剧情文案接入 ]</color>";
                _dossierArchiveBodyText.text = FormatKeywordRichText(bodyRaw, _keywordParser);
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

        private static ElementType ResolveEffectiveElement(UnitTemplate unit, CharacterProfile profile)
        {
            if (unit != null && unit.Element != ElementType.None)
            {
                return unit.Element;
            }

            return profile != null ? profile.Element : ElementType.None;
        }

        private static string ResolvePassiveDisplayName(UnitTemplate unit, CharacterProfile profile)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.PassiveName))
            {
                return profile.PassiveName;
            }

            return CharacterProfileCatalog.GetRolePassiveName(unit.RoleType);
        }

        private static string ResolvePassiveDescription(UnitTemplate unit, CharacterProfile profile)
        {
            if (profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && !StringComparer.Ordinal.Equals(profile.PassiveDescription, "待实装"))
            {
                return profile.PassiveDescription;
            }

            return CharacterProfileCatalog.GetRolePassiveDescription(unit.RoleType);
        }

        private void RenderEmptyLeftPanel()
        {
            if (displayNameText != null)
            {
                displayNameText.text = string.Empty;
            }

            if (titleText != null)
            {
                titleText.text = string.Empty;
            }

            if (portraitImage != null)
            {
                portraitImage.sprite = null;
                portraitImage.gameObject.SetActive(false);
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.text = string.Empty;
                portraitFallbackNameText.gameObject.SetActive(false);
            }

            if (statsSummaryText != null)
            {
                statsSummaryText.text = string.Empty;
            }

            if (basicAttackSlotLabel != null)
            {
                basicAttackSlotLabel.text = string.Empty;
            }

            if (passiveSlotLabel != null)
            {
                passiveSlotLabel.text = string.Empty;
            }

            if (ultimateSlotLabel != null)
            {
                ultimateSlotLabel.text = string.Empty;
            }

            if (_topUnitNameText != null)
            {
                _topUnitNameText.text = string.Empty;
            }

            if (_topMetaTagsText != null)
            {
                _topMetaTagsText.text = string.Empty;
            }

            if (_topCombatRatingText != null)
            {
                _topCombatRatingText.text = string.Empty;
            }

            if (_topStarLawBadgeText != null)
            {
                _topStarLawBadgeText.text = string.Empty;
            }

            if (_infoRoleSummaryText != null)
            {
                _infoRoleSummaryText.text = string.Empty;
            }

            ClearInfoCustomKeywordCards();

            if (_specialElementCardText != null)
            {
                _specialElementCardText.text = string.Empty;
            }

            if (_specialPassiveCardText != null)
            {
                _specialPassiveCardText.text = string.Empty;
            }

            if (_dossierHeaderText != null)
            {
                _dossierHeaderText.text = string.Empty;
            }

            if (_dossierMetaText != null)
            {
                _dossierMetaText.text = string.Empty;
            }

            if (_dossierArchiveBodyText != null)
            {
                _dossierArchiveBodyText.text = string.Empty;
            }

            if (_ultimateSlotCostBadgeText != null)
            {
                _ultimateSlotCostBadgeText.text = string.Empty;
            }
        }

        private void RebuildRosterItems()
        {
            ClearSpawnedRosterItems();

            RectTransform parent = rosterContentRoot != null
                ? rosterContentRoot
                : (rosterScrollRect != null ? rosterScrollRect.content : null);

            if (parent == null)
            {
                return;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                UnitTemplate unit = _roster[i];
                CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
                RosterItemBinding item = CreateRosterItem(parent, unit, profile);
                if (item != null)
                {
                    _spawnedItems.Add(item);
                }
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(parent);
        }

        private RosterItemBinding CreateRosterItem(RectTransform parent, UnitTemplate unit, CharacterProfile profile)
        {
            Button itemButton;
            if (rosterItemTemplate != null)
            {
                itemButton = Instantiate(rosterItemTemplate, parent);
                itemButton.gameObject.SetActive(true);
            }
            else
            {
                var itemGo = new GameObject($"RosterItem_{unit.UnitId}", typeof(RectTransform), typeof(Image), typeof(Button));
                itemGo.transform.SetParent(parent, false);
                itemButton = itemGo.GetComponent<Button>();

                var textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                textGo.transform.SetParent(itemGo.transform, false);
                RectTransform textRect = textGo.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(8f, 8f);
                textRect.offsetMax = new Vector2(-8f, -8f);
                TextMeshProUGUI tmp = textGo.GetComponent<TextMeshProUGUI>();
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontSize = 20f;
            }

            Image portraitImg = FindChildPortraitImage(itemButton);
            TMP_Text labelText = itemButton.GetComponentInChildren<TMP_Text>(true);
            Image borderImg = itemButton.GetComponent<Image>();

            Sprite portrait = ResolveAvatarSprite(unit.UnitId);
            bool hasPortrait = portrait != null && portraitImg != null;

            if (portraitImg != null)
            {
                portraitImg.preserveAspect = true;
                portraitImg.sprite = portrait;
                portraitImg.gameObject.SetActive(hasPortrait);
            }

            if (labelText != null)
            {
                RarityTier rarity = ResolveEffectiveRarity(unit, profile);
                labelText.text = $"{profile.DisplayName}\n{RarityTierUtility.FormatBracketTag(rarity)}";
                labelText.gameObject.SetActive(!hasPortrait);
            }

            string capturedUnitId = unit.UnitId;
            itemButton.onClick.RemoveAllListeners();
            itemButton.onClick.AddListener(() => SelectUnit(capturedUnitId));

            return new RosterItemBinding
            {
                Root = itemButton.gameObject,
                Button = itemButton,
                PortraitImage = portraitImg,
                LabelText = labelText,
                BorderImage = borderImg,
                UnitId = capturedUnitId
            };
        }

        private static Image FindChildPortraitImage(Button button)
        {
            if (button == null)
            {
                return null;
            }

            Image[] images = button.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img != null && img.gameObject != button.gameObject)
                {
                    return img;
                }
            }

            return null;
        }

        private void RefreshRosterItemSelectionVisuals()
        {
            for (int i = 0; i < _spawnedItems.Count; i++)
            {
                RosterItemBinding item = _spawnedItems[i];
                if (item == null)
                {
                    continue;
                }

                bool isSelected = StringComparer.Ordinal.Equals(item.UnitId, _selectedUnitId);
                if (item.BorderImage != null)
                {
                    item.BorderImage.color = isSelected ? itemSelectedBorderColor : itemNormalBorderColor;
                }

                if (item.LabelText != null && item.LabelText.gameObject.activeSelf)
                {
                    UnitTemplate unit = FindUnit(item.UnitId);
                    if (unit != null)
                    {
                        CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
                        RarityTier rarity = ResolveEffectiveRarity(unit, profile);
                        string prefix = isSelected ? "> " : string.Empty;
                        item.LabelText.text = $"{prefix}{profile.DisplayName}\n{RarityTierUtility.FormatBracketTag(rarity)}";
                    }
                }
            }
        }

        private void ClearSpawnedRosterItems()
        {
            for (int i = 0; i < _spawnedItems.Count; i++)
            {
                RosterItemBinding item = _spawnedItems[i];
                if (item != null && item.Button != null)
                {
                    item.Button.onClick.RemoveAllListeners();
                }

                if (item != null && item.Root != null)
                {
                    DestroyObjectSafe(item.Root);
                }
            }

            _spawnedItems.Clear();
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
