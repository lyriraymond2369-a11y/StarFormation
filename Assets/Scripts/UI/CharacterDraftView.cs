using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T61 运行时全屏覆盖式选角色界面（PC 16:10 1920x1200，深海蓝黑底色 + 青蓝/琥珀金高亮，零 Unity.InputSystem 依赖）：
    /// - 开局模式：顶部显示 1/4 ~ 4/4 轮次进度，隐藏并禁用「跳过招募」按钮；
    /// - 战后模式：顶部显示战后招募标题，显示并启用「跳过招募」按钮；
    /// - 中部横向展示 1~3 张候选角色卡片（立绘/安全占位、名称、星级、元素属性、定位与核心关键词简述），支持悬停/选中高亮与点击确认。
    /// </summary>
    public sealed class CharacterDraftView : MonoBehaviour
    {
        public event Action<string> CandidateConfirmed;
        public event Action SkipRequested;

        private TMP_Text _fontSource;
        private bool _initialized;

        private TextMeshProUGUI _titleText;
        private TextMeshProUGUI _progressBadgeText;
        private TextMeshProUGUI _subtitleText;
        private TextMeshProUGUI _footerSummaryText;
        private RectTransform _cardsContainer;
        private Button _confirmButton;
        private TextMeshProUGUI _confirmButtonLabel;
        private Button _skipButton;
        private TextMeshProUGUI _skipButtonLabel;

        private readonly List<CandidateCardSlot> _cardSlots = new List<CandidateCardSlot>(3);
        private OpeningDraftState _currentState;
        private string _selectedUnitId;

        public bool IsVisible => gameObject.activeSelf;
        public OpeningDraftState CurrentState => _currentState;
        public string SelectedUnitId => _selectedUnitId;
        public int RenderedCardCount => _cardSlots.Count;
        public bool IsSkipButtonVisible => _skipButton != null && _skipButton.gameObject.activeSelf;
        public bool IsSkipButtonInteractable => _skipButton != null && _skipButton.interactable;
        public bool IsConfirmButtonInteractable => _confirmButton != null && _confirmButton.interactable;
        public string HeaderTitleText => _titleText != null ? _titleText.text : string.Empty;
        public string ProgressBadgeText => _progressBadgeText != null ? _progressBadgeText.text : string.Empty;

        public void SetFontSource(TMP_Text fontSource)
        {
            _fontSource = fontSource;
            if (_initialized)
            {
                TacticalUiTheme.ApplyFontToHierarchy(gameObject, _fontSource);
            }
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            BuildRuntimeLayout();
            TacticalUiTheme.ApplyFontToHierarchy(gameObject, _fontSource);
        }

        public void SetVisible(bool visible)
        {
            if (visible)
            {
                InitializeIfNeeded();
                transform.SetAsLastSibling();
            }

            gameObject.SetActive(visible);
        }

        /// <summary>
        /// 按核心层 <see cref="OpeningDraftState"/> 渲染当前轮次选角界面（开局 1/4~4/4 或战后 3 选 1）。
        /// </summary>
        public void RenderState(OpeningDraftState state, IReadOnlyList<UnitTemplate> currentOwnedRoster = null)
        {
            InitializeIfNeeded();
            _currentState = state;
            _selectedUnitId = null;

            if (state == null)
            {
                ClearCardSlots();
                UpdateActionButtons();
                return;
            }

            bool isOpening = state.Mode == CharacterDraftMode.Opening;
            if (_titleText != null)
            {
                _titleText.text = isOpening ? "开局星灵征召" : "战后星灵招募";
            }

            if (_progressBadgeText != null)
            {
                _progressBadgeText.text = isOpening
                    ? $"{state.CurrentRound}/{state.TotalRounds}"
                    : "战后招募 · 3 选 1";
                _progressBadgeText.color = isOpening ? TacticalUiTheme.AmberBright : TacticalUiTheme.CyanGlow;
            }

            if (_subtitleText != null)
            {
                _subtitleText.text = isOpening
                    ? $"请从下方 3 名候选中选择 1 名星灵加入编队（第 {state.CurrentRound} / {state.TotalRounds} 轮，开局不可跳过）"
                    : "战斗胜利！可从下方候选中招募 1 名新星灵加入备战池，或点击「跳过招募」直接继续。";
            }

            if (_skipButton != null)
            {
                _skipButton.gameObject.SetActive(state.AllowSkip);
                _skipButton.interactable = state.AllowSkip && !state.IsCompleted;
            }

            RebuildCandidateCards(state.CurrentCandidates);
            UpdateFooterSummary(state, currentOwnedRoster);
            UpdateActionButtons();
            TacticalUiTheme.ApplyFontToHierarchy(gameObject, _fontSource);
        }

        /// <summary>选中指定候选卡片（供点击交互与 EditMode 测试调用）。</summary>
        public bool SelectCandidate(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            string normalized = unitId.Trim();
            bool matched = false;
            for (int i = 0; i < _cardSlots.Count; i++)
            {
                bool isSelected = StringComparer.Ordinal.Equals(_cardSlots[i].UnitId, normalized);
                _cardSlots[i].SetSelected(isSelected);
                if (isSelected)
                {
                    matched = true;
                }
            }

            _selectedUnitId = matched ? normalized : null;
            UpdateActionButtons();
            return matched;
        }

        /// <summary>触发当前选中角色的确认招募回调。</summary>
        public bool ConfirmSelected()
        {
            if (string.IsNullOrEmpty(_selectedUnitId))
            {
                return false;
            }

            string confirmedId = _selectedUnitId;
            CandidateConfirmed?.Invoke(confirmedId);
            return true;
        }

        /// <summary>触发跳过招募回调（仅允许跳过时生效）。</summary>
        public bool TriggerSkip()
        {
            if (_currentState == null || !_currentState.AllowSkip || _currentState.IsCompleted)
            {
                return false;
            }

            SkipRequested?.Invoke();
            return true;
        }

        private void BuildRuntimeLayout()
        {
            TacticalUiTheme.EnsureFullScreenTacticalRoot(gameObject, addGridBackdrop: true);

            // 1. 顶部标题与进度栏
            var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(transform, false);
            RectTransform headerRect = headerGo.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.offsetMin = new Vector2(0f, -124f);
            headerRect.offsetMax = Vector2.zero;

            Image headerBg = headerGo.GetComponent<Image>();
            headerBg.color = TacticalUiTheme.TopBarBg;

            var headerLine = new GameObject("HeaderAccentLine", typeof(RectTransform), typeof(Image));
            headerLine.transform.SetParent(headerGo.transform, false);
            RectTransform headerLineRect = headerLine.GetComponent<RectTransform>();
            headerLineRect.anchorMin = new Vector2(0f, 0f);
            headerLineRect.anchorMax = new Vector2(1f, 0f);
            headerLineRect.offsetMin = Vector2.zero;
            headerLineRect.offsetMax = new Vector2(0f, 2f);
            headerLine.GetComponent<Image>().color = TacticalUiTheme.CyanSoft;

            _titleText = TacticalUiTheme.CreateText(
                "TitleText",
                headerGo.transform,
                _fontSource,
                36f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft);
            _titleText.fontStyle = FontStyles.Bold;
            RectTransform titleRect = _titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 0.45f);
            titleRect.anchorMax = new Vector2(0.68f, 1f);
            titleRect.offsetMin = new Vector2(48f, 0f);
            titleRect.offsetMax = new Vector2(0f, -8f);
            _titleText.text = "开局星灵征召";

            _subtitleText = TacticalUiTheme.CreateText(
                "SubtitleText",
                headerGo.transform,
                _fontSource,
                20f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft);
            RectTransform subRect = _subtitleText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(0.75f, 0.48f);
            subRect.offsetMin = new Vector2(48f, 8f);
            subRect.offsetMax = Vector2.zero;

            var badgeGo = new GameObject("ProgressBadge", typeof(RectTransform), typeof(Image), typeof(Outline));
            badgeGo.transform.SetParent(headerGo.transform, false);
            RectTransform badgeRect = badgeGo.GetComponent<RectTransform>();
            badgeRect.anchorMin = new Vector2(1f, 0.5f);
            badgeRect.anchorMax = new Vector2(1f, 0.5f);
            badgeRect.pivot = new Vector2(1f, 0.5f);
            badgeRect.anchoredPosition = new Vector2(-48f, 0f);
            badgeRect.sizeDelta = new Vector2(260f, 60f);
            badgeGo.GetComponent<Image>().color = TacticalUiTheme.InsetBg;
            Outline badgeOutline = badgeGo.GetComponent<Outline>();
            badgeOutline.effectColor = TacticalUiTheme.AmberGlow;
            badgeOutline.effectDistance = new Vector2(2f, -2f);

            _progressBadgeText = TacticalUiTheme.CreateText(
                "ProgressBadgeText",
                badgeGo.transform,
                _fontSource,
                28f,
                TacticalUiTheme.AmberBright,
                TextAlignmentOptions.Center);
            _progressBadgeText.fontStyle = FontStyles.Bold;
            RectTransform badgeTextRect = _progressBadgeText.rectTransform;
            badgeTextRect.anchorMin = Vector2.zero;
            badgeTextRect.anchorMax = Vector2.one;
            badgeTextRect.offsetMin = Vector2.zero;
            badgeTextRect.offsetMax = Vector2.zero;
            _progressBadgeText.text = "1/4";

            // 2. 中部 3 卡横向展示区
            var cardsGo = new GameObject("CardsContainer", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            cardsGo.transform.SetParent(transform, false);
            _cardsContainer = cardsGo.GetComponent<RectTransform>();
            _cardsContainer.anchorMin = new Vector2(0.04f, 0.14f);
            _cardsContainer.anchorMax = new Vector2(0.96f, 0.85f);
            _cardsContainer.offsetMin = Vector2.zero;
            _cardsContainer.offsetMax = Vector2.zero;

            HorizontalLayoutGroup layout = cardsGo.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 36f;
            layout.padding = new RectOffset(24, 24, 18, 18);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            // 3. 底部操作栏（已招募摘要 + 确认招募 + 跳过招募）
            var footerGo = new GameObject("FooterBar", typeof(RectTransform), typeof(Image));
            footerGo.transform.SetParent(transform, false);
            RectTransform footerRect = footerGo.GetComponent<RectTransform>();
            footerRect.anchorMin = new Vector2(0f, 0f);
            footerRect.anchorMax = new Vector2(1f, 0f);
            footerRect.pivot = new Vector2(0.5f, 0f);
            footerRect.offsetMin = Vector2.zero;
            footerRect.offsetMax = new Vector2(0f, 112f);
            footerGo.GetComponent<Image>().color = TacticalUiTheme.BottomBarBg;

            var footerLine = new GameObject("FooterAccentLine", typeof(RectTransform), typeof(Image));
            footerLine.transform.SetParent(footerGo.transform, false);
            RectTransform footerLineRect = footerLine.GetComponent<RectTransform>();
            footerLineRect.anchorMin = new Vector2(0f, 1f);
            footerLineRect.anchorMax = new Vector2(1f, 1f);
            footerLineRect.offsetMin = new Vector2(0f, -2f);
            footerLineRect.offsetMax = Vector2.zero;
            footerLine.GetComponent<Image>().color = TacticalUiTheme.CyanSoft;

            _footerSummaryText = TacticalUiTheme.CreateText(
                "FooterSummaryText",
                footerGo.transform,
                _fontSource,
                21f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft);
            RectTransform summaryRect = _footerSummaryText.rectTransform;
            summaryRect.anchorMin = new Vector2(0f, 0f);
            summaryRect.anchorMax = new Vector2(0.56f, 1f);
            summaryRect.offsetMin = new Vector2(48f, 12f);
            summaryRect.offsetMax = new Vector2(-12f, -12f);

            _skipButton = TacticalUiTheme.CreateStyledButton(
                "SkipDraftButton",
                footerGo.transform,
                _fontSource,
                "跳过招募",
                23f,
                TacticalUiTheme.SecondaryButtonBg,
                TacticalUiTheme.SlateBorder,
                new Vector2(210f, 62f),
                out _skipButtonLabel);
            RectTransform skipRect = _skipButton.GetComponent<RectTransform>();
            skipRect.anchorMin = new Vector2(1f, 0.5f);
            skipRect.anchorMax = new Vector2(1f, 0.5f);
            skipRect.pivot = new Vector2(1f, 0.5f);
            skipRect.anchoredPosition = new Vector2(-316f, 0f);
            _skipButton.onClick.AddListener(() => TriggerSkip());

            _confirmButton = TacticalUiTheme.CreateStyledButton(
                "ConfirmDraftButton",
                footerGo.transform,
                _fontSource,
                $"确认招募 {TacticalUiTheme.ActionArrow}",
                24f,
                TacticalUiTheme.PrimaryActionBg,
                TacticalUiTheme.CyanGlow,
                new Vector2(246f, 62f),
                out _confirmButtonLabel);
            RectTransform confirmRect = _confirmButton.GetComponent<RectTransform>();
            confirmRect.anchorMin = new Vector2(1f, 0.5f);
            confirmRect.anchorMax = new Vector2(1f, 0.5f);
            confirmRect.pivot = new Vector2(1f, 0.5f);
            confirmRect.anchoredPosition = new Vector2(-48f, 0f);
            _confirmButton.onClick.AddListener(() => ConfirmSelected());
        }

        private void RebuildCandidateCards(IReadOnlyList<UnitTemplate> candidates)
        {
            ClearCardSlots();

            if (candidates == null || candidates.Count == 0 || _cardsContainer == null)
            {
                return;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                UnitTemplate candidate = candidates[i];
                if (candidate == null)
                {
                    continue;
                }

                CandidateCardSlot slot = CreateCandidateCard(candidate, i);
                _cardSlots.Add(slot);
            }
        }

        private CandidateCardSlot CreateCandidateCard(UnitTemplate candidate, int index)
        {
            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(
                candidate.UnitId,
                candidate.RoleType,
                TeamSide.Player);

            var cardGo = new GameObject(
                $"DraftCard_{index}_{candidate.UnitId}",
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(Button));
            cardGo.transform.SetParent(_cardsContainer, false);

            RectTransform cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.sizeDelta = new Vector2(520f, 760f);

            Image cardBg = cardGo.GetComponent<Image>();
            cardBg.color = TacticalUiTheme.CardBg;

            Outline cardOutline = cardGo.GetComponent<Outline>();
            cardOutline.effectColor = TacticalUiTheme.SlateBorder;
            cardOutline.effectDistance = new Vector2(2f, -2f);

            // 顶部星级与元素徽标行
            var topRowGo = new GameObject("TopBadges", typeof(RectTransform));
            topRowGo.transform.SetParent(cardGo.transform, false);
            RectTransform topRowRect = topRowGo.GetComponent<RectTransform>();
            topRowRect.anchorMin = new Vector2(0f, 1f);
            topRowRect.anchorMax = new Vector2(1f, 1f);
            topRowRect.pivot = new Vector2(0.5f, 1f);
            topRowRect.offsetMin = new Vector2(20f, -54f);
            topRowRect.offsetMax = new Vector2(-20f, -14f);

            TextMeshProUGUI elementText = TacticalUiTheme.CreateText(
                "ElementTag",
                topRowGo.transform,
                _fontSource,
                20f,
                ResolveElementAccentColor(candidate.Element),
                TextAlignmentOptions.MidlineLeft);
            elementText.fontStyle = FontStyles.Bold;
            RectTransform elemRect = elementText.rectTransform;
            elemRect.anchorMin = new Vector2(0f, 0f);
            elemRect.anchorMax = new Vector2(0.55f, 1f);
            elemRect.offsetMin = Vector2.zero;
            elemRect.offsetMax = Vector2.zero;
            elementText.text = $"[{FormatElementName(candidate.Element)} · {FormatRoleName(candidate.RoleType)}]";

            TextMeshProUGUI rarityText = TacticalUiTheme.CreateText(
                "RarityTag",
                topRowGo.transform,
                _fontSource,
                21f,
                ResolveRarityColor(candidate.Rarity),
                TextAlignmentOptions.MidlineRight);
            rarityText.fontStyle = FontStyles.Bold;
            RectTransform rarRect = rarityText.rectTransform;
            rarRect.anchorMin = new Vector2(0.55f, 0f);
            rarRect.anchorMax = new Vector2(1f, 1f);
            rarRect.offsetMin = Vector2.zero;
            rarRect.offsetMax = Vector2.zero;
            rarityText.text = RarityTierUtility.FormatBracketTag(candidate.Rarity);

            // 立绘展示框（缺失时显示安全占位徽章）
            var portraitFrameGo = new GameObject("PortraitFrame", typeof(RectTransform), typeof(Image), typeof(Outline));
            portraitFrameGo.transform.SetParent(cardGo.transform, false);
            RectTransform frameRect = portraitFrameGo.GetComponent<RectTransform>();
            frameRect.anchorMin = new Vector2(0f, 1f);
            frameRect.anchorMax = new Vector2(1f, 1f);
            frameRect.pivot = new Vector2(0.5f, 1f);
            frameRect.offsetMin = new Vector2(24f, -380f);
            frameRect.offsetMax = new Vector2(-24f, -64f);
            portraitFrameGo.GetComponent<Image>().color = TacticalUiTheme.InsetBg;
            Outline frameOutline = portraitFrameGo.GetComponent<Outline>();
            frameOutline.effectColor = TacticalUiTheme.CyanSoft;
            frameOutline.effectDistance = new Vector2(1f, -1f);

            Sprite portraitSprite = CharacterPortraitLibrary.LoadPortrait(candidate.UnitId)
                ?? CharacterPortraitLibrary.LoadAvatar(candidate.UnitId);

            if (portraitSprite != null)
            {
                var imgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
                imgGo.transform.SetParent(portraitFrameGo.transform, false);
                RectTransform imgRect = imgGo.GetComponent<RectTransform>();
                imgRect.anchorMin = Vector2.zero;
                imgRect.anchorMax = Vector2.one;
                imgRect.offsetMin = new Vector2(8f, 8f);
                imgRect.offsetMax = new Vector2(-8f, -8f);
                Image img = imgGo.GetComponent<Image>();
                img.sprite = portraitSprite;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }
            else
            {
                TextMeshProUGUI placeholderText = TacticalUiTheme.CreateText(
                    "PortraitPlaceholder",
                    portraitFrameGo.transform,
                    _fontSource,
                    32f,
                    TacticalUiTheme.TextSecondary,
                    TextAlignmentOptions.Center);
                placeholderText.fontStyle = FontStyles.Bold;
                RectTransform phRect = placeholderText.rectTransform;
                phRect.anchorMin = Vector2.zero;
                phRect.anchorMax = Vector2.one;
                phRect.offsetMin = new Vector2(12f, 12f);
                phRect.offsetMax = new Vector2(-12f, -12f);
                placeholderText.text = $"{profile.DisplayName}\n<size=20><color=#91A8C4>{FormatElementName(candidate.Element)} / {FormatRoleName(candidate.RoleType)}</color></size>";
            }

            // 角色名称与称号
            TextMeshProUGUI nameText = TacticalUiTheme.CreateText(
                "NameText",
                cardGo.transform,
                _fontSource,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft);
            nameText.fontStyle = FontStyles.Bold;
            RectTransform nameRect = nameText.rectTransform;
            nameRect.anchorMin = new Vector2(0f, 1f);
            nameRect.anchorMax = new Vector2(1f, 1f);
            nameRect.pivot = new Vector2(0.5f, 1f);
            nameRect.offsetMin = new Vector2(24f, -432f);
            nameRect.offsetMax = new Vector2(-24f, -390f);
            nameText.text = string.IsNullOrWhiteSpace(profile.Title)
                ? profile.DisplayName
                : $"{profile.DisplayName}  <size=20><color=#91A8C4>· {profile.Title}</color></size>";

            // 四维基础属性摘要
            TextMeshProUGUI statsText = TacticalUiTheme.CreateText(
                "StatsText",
                cardGo.transform,
                _fontSource,
                19f,
                TacticalUiTheme.CyanGlow,
                TextAlignmentOptions.MidlineLeft);
            RectTransform statsRect = statsText.rectTransform;
            statsRect.anchorMin = new Vector2(0f, 1f);
            statsRect.anchorMax = new Vector2(1f, 1f);
            statsRect.pivot = new Vector2(0.5f, 1f);
            statsRect.offsetMin = new Vector2(24f, -468f);
            statsRect.offsetMax = new Vector2(-24f, -436f);
            statsText.text = $"生命 {candidate.MaxHp}   攻击 {candidate.Attack}   防御 {candidate.Defense}   速度 {candidate.Speed}";

            // 定位与核心关键词简述区
            var descBoxGo = new GameObject("DescriptionBox", typeof(RectTransform), typeof(Image));
            descBoxGo.transform.SetParent(cardGo.transform, false);
            RectTransform descBoxRect = descBoxGo.GetComponent<RectTransform>();
            descBoxRect.anchorMin = new Vector2(0f, 0f);
            descBoxRect.anchorMax = new Vector2(1f, 1f);
            descBoxRect.offsetMin = new Vector2(22f, 58f);
            descBoxRect.offsetMax = new Vector2(-22f, -480f);
            descBoxGo.GetComponent<Image>().color = TacticalUiTheme.InsetBg;

            TextMeshProUGUI descText = TacticalUiTheme.CreateText(
                "KeywordSummaryText",
                descBoxGo.transform,
                _fontSource,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft);
            descText.textWrappingMode = TextWrappingModes.Normal;
            descText.overflowMode = TextOverflowModes.Ellipsis;
            RectTransform descRect = descText.rectTransform;
            descRect.anchorMin = Vector2.zero;
            descRect.anchorMax = Vector2.one;
            descRect.offsetMin = new Vector2(14f, 10f);
            descRect.offsetMax = new Vector2(-14f, -10f);
            descText.text = BuildCandidateBrief(profile);

            // 底部选中状态条
            TextMeshProUGUI stateHintText = TacticalUiTheme.CreateText(
                "SelectionHintText",
                cardGo.transform,
                _fontSource,
                20f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center);
            stateHintText.fontStyle = FontStyles.Bold;
            RectTransform hintRect = stateHintText.rectTransform;
            hintRect.anchorMin = new Vector2(0f, 0f);
            hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(0.5f, 0f);
            hintRect.offsetMin = new Vector2(20f, 12f);
            hintRect.offsetMax = new Vector2(-20f, 48f);
            stateHintText.text = "点击选中该星灵";

            var slot = new CandidateCardSlot(candidate.UnitId, cardGo, cardBg, cardOutline, stateHintText);

            Button cardButton = cardGo.GetComponent<Button>();
            cardButton.transition = Selectable.Transition.None;
            string capturedId = candidate.UnitId;
            cardButton.onClick.AddListener(() => SelectCandidate(capturedId));

            DraftCardHoverRelay hoverRelay = cardGo.AddComponent<DraftCardHoverRelay>();
            hoverRelay.Bind(slot);

            return slot;
        }

        private void UpdateFooterSummary(OpeningDraftState state, IReadOnlyList<UnitTemplate> currentOwnedRoster)
        {
            if (_footerSummaryText == null)
            {
                return;
            }

            if (state.Mode == CharacterDraftMode.Opening)
            {
                var names = new List<string>(state.PickedUnits.Count);
                for (int i = 0; i < state.PickedUnits.Count; i++)
                {
                    CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(
                        state.PickedUnits[i].UnitId,
                        state.PickedUnits[i].RoleType,
                        TeamSide.Player);
                    names.Add(profile.DisplayName);
                }

                string pickedList = names.Count > 0 ? string.Join("、", names) : "尚未选择";
                _footerSummaryText.text = $"开局已选 ({state.PickedUnits.Count}/{state.TotalRounds})：{pickedList}";
            }
            else
            {
                int ownedCount = currentOwnedRoster != null ? currentOwnedRoster.Count : 0;
                _footerSummaryText.text = $"当前备战池持有星灵：{ownedCount} 名  |  选择 1 名招募或跳过";
            }
        }

        private void UpdateActionButtons()
        {
            if (_confirmButton != null)
            {
                bool canConfirm = _currentState != null
                    && !_currentState.IsCompleted
                    && !string.IsNullOrEmpty(_selectedUnitId);
                _confirmButton.interactable = canConfirm;
            }
        }

        private void ClearCardSlots()
        {
            for (int i = 0; i < _cardSlots.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_cardSlots[i].Root);
            }

            _cardSlots.Clear();
        }

        private static string BuildCandidateBrief(CharacterProfile profile)
        {
            var lines = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(profile.PassiveRoleLayer))
            {
                lines.Add($"定位：{profile.PassiveRoleLayer.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                lines.Add($"常驻：{profile.PassivePersistentLayer.Trim()}");
            }
            else if (!string.IsNullOrWhiteSpace(profile.PassiveTriggerLayer))
            {
                lines.Add($"特性：{profile.PassiveTriggerLayer.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(profile.UltimateName))
            {
                string ultDesc = string.IsNullOrWhiteSpace(profile.UltimateDescription)
                    ? string.Empty
                    : profile.UltimateDescription.Trim();
                if (ultDesc.Length > 58)
                {
                    ultDesc = ultDesc.Substring(0, 58) + "...";
                }

                lines.Add($"大招【{profile.UltimateName}】：{ultDesc}");
            }

            return lines.Count > 0 ? string.Join("\n", lines) : "星灵候补成员，可编入九宫格阵型出战。";
        }

        private static string FormatRoleName(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "坦克";
                case RoleType.DPS:
                    return "主攻";
                case RoleType.Speedster:
                    return "速攻";
                case RoleType.Balanced:
                    return "均衡";
                default:
                    return roleType.ToString();
            }
        }

        private static string FormatElementName(ElementType element)
        {
            switch (element)
            {
                case ElementType.Pyro:
                    return "火";
                case ElementType.Hydro:
                    return "水";
                case ElementType.Electro:
                    return "雷";
                case ElementType.Anemo:
                    return "风";
                case ElementType.Cryo:
                    return "冰";
                case ElementType.Dendro:
                    return "草";
                case ElementType.Geo:
                    return "岩";
                default:
                    return "无属性";
            }
        }

        private static Color ResolveElementAccentColor(ElementType element)
        {
            switch (element)
            {
                case ElementType.Pyro:
                    return new Color(0.980f, 0.451f, 0.349f, 1f);
                case ElementType.Hydro:
                    return TacticalUiTheme.CyanGlow;
                case ElementType.Electro:
                    return TacticalUiTheme.VioletGlow;
                case ElementType.Anemo:
                    return TacticalUiTheme.EmeraldGlow;
                case ElementType.Cryo:
                    return new Color(0.620f, 0.890f, 0.980f, 1f);
                case ElementType.Dendro:
                    return new Color(0.451f, 0.863f, 0.431f, 1f);
                case ElementType.Geo:
                    return TacticalUiTheme.AmberBright;
                default:
                    return TacticalUiTheme.TextSecondary;
            }
        }

        private static Color ResolveRarityColor(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return TacticalUiTheme.AmberBright;
                case RarityTier.TwoStar:
                    return TacticalUiTheme.CyanGlow;
                default:
                    return TacticalUiTheme.RelicOneStarAccent;
            }
        }

        private sealed class CandidateCardSlot
        {
            public string UnitId { get; }
            public GameObject Root { get; }
            private readonly Image _background;
            private readonly Outline _outline;
            private readonly TextMeshProUGUI _hintText;
            private bool _selected;
            private bool _hovered;

            public CandidateCardSlot(
                string unitId,
                GameObject root,
                Image background,
                Outline outline,
                TextMeshProUGUI hintText)
            {
                UnitId = unitId;
                Root = root;
                _background = background;
                _outline = outline;
                _hintText = hintText;
                RefreshVisuals();
            }

            public void SetSelected(bool selected)
            {
                _selected = selected;
                RefreshVisuals();
            }

            public void SetHovered(bool hovered)
            {
                _hovered = hovered;
                RefreshVisuals();
            }

            private void RefreshVisuals()
            {
                if (_selected)
                {
                    _background.color = TacticalUiTheme.CardSelectedBg;
                    _outline.effectColor = TacticalUiTheme.AmberBright;
                    _outline.effectDistance = new Vector2(3f, -3f);
                    _hintText.color = TacticalUiTheme.AmberBright;
                    _hintText.text = $"已选中 {TacticalUiTheme.ActionArrow} 点击右下角确认招募";
                }
                else if (_hovered)
                {
                    _background.color = new Color(0.071f, 0.145f, 0.255f, 0.98f);
                    _outline.effectColor = TacticalUiTheme.CyanGlow;
                    _outline.effectDistance = new Vector2(2f, -2f);
                    _hintText.color = TacticalUiTheme.CyanGlow;
                    _hintText.text = "点击选中该星灵";
                }
                else
                {
                    _background.color = TacticalUiTheme.CardBg;
                    _outline.effectColor = TacticalUiTheme.SlateBorder;
                    _outline.effectDistance = new Vector2(2f, -2f);
                    _hintText.color = TacticalUiTheme.TextMuted;
                    _hintText.text = "点击选中该星灵";
                }
            }
        }

        private sealed class DraftCardHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private CandidateCardSlot _slot;

            public void Bind(CandidateCardSlot slot)
            {
                _slot = slot;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _slot?.SetHovered(true);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _slot?.SetHovered(false);
            }
        }
    }
}
