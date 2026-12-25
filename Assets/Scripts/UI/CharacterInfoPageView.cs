using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// 角色信息页视图（characterinfopage）：
    /// 左侧展示角色名、信息视图/数值视图切换按钮、立绘（无图回退显示 DisplayName）、
    /// 底部 3 个技能悬停触发槽（普攻 / 被动 / 大招，接入 UnitHoverTooltipView）；
    /// 右侧为 ScrollRect 驱动的 3 列角色池容器（动态绑定玩家已拥有 Roster）；
    /// 右上角 closeButton 关闭页面。
    /// </summary>
    public sealed class CharacterInfoPageView : MonoBehaviour
    {
        public const string PassiveSlotSimpleLabel = "被动";

        public enum LeftViewMode
        {
            Info = 0,
            Stats = 1
        }

        public enum SkillSlotKind
        {
            BasicAttack = 0,
            Passive = 1,
            Ultimate = 2
        }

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

        private sealed class RosterItemBinding
        {
            public GameObject Root;
            public Button Button;
            public Image PortraitImage;
            public TMP_Text LabelText;
            public Image BorderImage;
            public string UnitId;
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
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser();

        private Func<string, Sprite> _externalPortraitResolver;
        private LeftViewMode _currentViewMode = LeftViewMode.Info;
        private string _selectedUnitId;
        private bool _initialized;

        public event Action CloseRequested;
        public event Action<string> CharacterSelected;

        /// <summary>当前左侧视图模式（信息视图 / 数值视图）。</summary>
        public LeftViewMode CurrentViewMode => _currentViewMode;

        /// <summary>当前选中的角色 UnitId。</summary>
        public string SelectedUnitId => _selectedUnitId;

        /// <summary>页面当前是否处于显示状态。</summary>
        public bool IsVisible => (pageRoot != null ? pageRoot : gameObject).activeSelf;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDisable()
        {
            HideSkillSlotTooltip();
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

            ClearSpawnedRosterItems();
        }

        /// <summary>
        /// 幂等初始化页面按钮、3 列网格布局与底部 3 个技能悬停槽。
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

            ConfigureRosterGridLayout();
            BindSkillHoverSlot(basicAttackSlot, basicAttackSlotLabel, SkillSlotKind.BasicAttack);
            BindSkillHoverSlot(passiveSlot, passiveSlotLabel, SkillSlotKind.Passive);
            BindSkillHoverSlot(ultimateSlot, ultimateSlotLabel, SkillSlotKind.Ultimate);
            ConfigurePassiveSlotMinimalDisplay();

            ApplyViewMode(LeftViewMode.Info);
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
            ApplyViewMode(LeftViewMode.Info);

            if (pageRoot != null)
            {
                pageRoot.SetActive(true);
            }

            if (rosterScrollRect != null)
            {
                rosterScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        /// <summary>
        /// 关闭角色信息页并隐藏可能残留的悬停浮窗。
        /// </summary>
        public void Close()
        {
            hoverTooltipView?.Hide();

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
            hoverTooltipView?.Hide();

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
        /// 切换左侧当前选中角色并刷新立绘/回退名称、信息视图、数值视图与右侧高亮。
        /// </summary>
        public void SelectUnit(string unitId)
        {
            InitializeIfNeeded();
            hoverTooltipView?.Hide();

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
        /// 切换左侧信息视图与数值视图。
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
        /// 显式设置左侧视图模式（信息视图 / 数值视图）。
        /// </summary>
        public void ApplyViewMode(LeftViewMode mode)
        {
            _currentViewMode = mode;
            hoverTooltipView?.Hide();

            bool showInfo = mode == LeftViewMode.Info;
            if (infoPanelRoot != null)
            {
                infoPanelRoot.SetActive(showInfo);
            }

            if (statsPanelRoot != null)
            {
                statsPanelRoot.SetActive(!showInfo);
            }

            if (viewToggleButtonLabel != null)
            {
                viewToggleButtonLabel.text = showInfo ? "切换数值视图" : "切换信息视图";
            }
        }

        /// <summary>
        /// 主动触发指定技能槽悬停显示（同时供指针事件与测试调用）。
        /// </summary>
        public void ShowSkillSlotTooltip(SkillSlotKind kind, Vector2 screenPosition)
        {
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
                    string rawUltimateDesc = !string.IsNullOrWhiteSpace(profile.UltimateDescription)
                        && profile.UltimateDescription.IndexOf("待实装", StringComparison.Ordinal) >= 0
                        ? profile.UltimateDescription
                        : $"{profile.UltimateDescription}（大招·待实装）";
                    slotDescription = $"{CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier)}\n{rawUltimateDesc}";
                    break;
            }

            hoverTooltipView.ShowSkillSlot(
                slotTitle,
                slotDescription,
                screenPosition,
                _keywordParser,
                profile.CustomKeywords);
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
                + $"大招点数上限：{maxUltimatePoints}";
        }

        /// <summary>
        /// 隐藏技能槽悬停浮窗。
        /// </summary>
        public void HideSkillSlotTooltip()
        {
            hoverTooltipView?.Hide();
        }

        /// <summary>
        /// 按 UnitId 解析角色立绘 Sprite（优先外部解析器，其次 Inspector 映射表）。
        /// </summary>
        public Sprite ResolvePortraitSprite(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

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
                statsSummaryText.text = BuildStatsSummaryText(unit, profile);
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

            Sprite portrait = ResolvePortraitSprite(unit.UnitId);
            bool hasPortrait = portrait != null && portraitImg != null;

            if (portraitImg != null)
            {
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
                    if (Application.isPlaying)
                    {
                        Destroy(item.Root);
                    }
                    else
                    {
                        DestroyImmediate(item.Root);
                    }
                }
            }

            _spawnedItems.Clear();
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
