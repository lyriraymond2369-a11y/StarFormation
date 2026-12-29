using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// T20/T24 独立全屏随机事件页（EventPageView，1920x1200 Tactical Grid 风格）：
    /// - 左列：事件插画占位框（深色描边容器，留待 T26 换图）+ 叙事文本框；
    /// - 右列：4 条带收益/代价标签的选项条（默认 3 条可交互选项 + 1 条特殊锁定槽，外部传入 4 条时全部可交互）；
    /// - 右下角 LEAVE &gt; 离开按钮。
    /// </summary>
    public sealed class EventPageView : MonoBehaviour
    {
        [Header("Optional Pre-bound References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text headerText;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private TMP_Text eventTitleText;
        [SerializeField] private TMP_Text eventSpeakerText;
        [SerializeField] private TMP_Text eventBodyText;
        [SerializeField] private RectTransform optionsContainer;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button returnToStartButton;
        [SerializeField] private TMP_Text fontSourceText;

        private const string LeaveButtonLabel = "LEAVE >";
        private const string ContinueDialogueButtonLabel = "继续 >";
        private const string DecisionSectionHeaderText = "DECISION BRANCHES // 请选择行动方案（收益 / 代价）";
        private const string DialogueSectionHeaderText = "EVENT DIALOGUE // 事件对话推进（点击继续展开行动分支）";

        private readonly List<Button> _optionButtons = new List<Button>(4);
        private readonly List<GameObject> _decorativeOptionRows = new List<GameObject>(1);
        private readonly List<string> _outcomeDialogueLines = new List<string>(4);
        private readonly List<string> _outcomeSpeakerNames = new List<string>(4);
        private GameObject _outcomeRewardBannerRoot;
        private TMP_Text _outcomeRewardBannerText;
        private TMP_Text _continueButtonLabel;
        private TMP_Text _optionsSectionTagText;
        private Button _dialogueAdvanceButton;
        private TMP_Text _dialogueAdvanceButtonLabel;
        private int _outcomeLineIndex;
        private bool _isShowingOutcomeSequence;
        private bool _isDialogueAdvanceMode;
        private bool _initialized;

        public event Action<int> OptionSelected;
        public event Action DialogueAdvanceRequested;
        public event Action ContinueRequested;
        public event Action SettingsRequested;
        public event Action ReturnToStartRequested;

        public bool IsVisible => ResolveRoot().activeSelf;
        public string HeaderText => headerText != null ? headerText.text : string.Empty;
        public string EventTitleText => eventTitleText != null ? eventTitleText.text : string.Empty;
        public string EventSpeakerText => eventSpeakerText != null ? eventSpeakerText.text : string.Empty;
        public string EventBodyText => eventBodyText != null ? eventBodyText.text : string.Empty;
        public int OptionButtonCount => _optionButtons.Count;
        public bool IsDialogueAdvanceMode => _isDialogueAdvanceMode;
        public Button DialogueAdvanceButton => _dialogueAdvanceButton;
        public string DialogueAdvanceButtonText => _dialogueAdvanceButtonLabel != null ? _dialogueAdvanceButtonLabel.text : string.Empty;
        public Button ContinueButton => continueButton;
        public bool IsShowingOutcomeSequence => _isShowingOutcomeSequence;
        public bool HasMoreOutcomeLines => _isShowingOutcomeSequence && _outcomeLineIndex < _outcomeDialogueLines.Count - 1;
        public string OutcomeRewardBannerText => _outcomeRewardBannerText != null ? _outcomeRewardBannerText.text : string.Empty;
        public bool IsOutcomeRewardBannerVisible => _outcomeRewardBannerRoot != null && _outcomeRewardBannerRoot.activeSelf;
        public string ContinueButtonText => _continueButtonLabel != null ? _continueButtonLabel.text : string.Empty;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (continueButton != null)
            {
                continueButton.onClick.RemoveListener(HandleContinueClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.RemoveListener(HandleReturnToStartClicked);
            }

            ClearOptionButtons();
        }

        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

            if (continueButton != null)
            {
                if (_continueButtonLabel == null)
                {
                    _continueButtonLabel = continueButton.GetComponentInChildren<TMP_Text>(true);
                }

                continueButton.onClick.AddListener(HandleContinueClicked);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.AddListener(HandleSettingsClicked);
            }

            if (returnToStartButton != null)
            {
                returnToStartButton.onClick.AddListener(HandleReturnToStartClicked);
            }
        }

        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        public void SetVisible(bool visible)
        {
            InitializeIfNeeded();
            ResolveRoot().SetActive(visible);
        }

        /// <summary>
        /// 渲染事件节点页面左列插画/叙事与右列带收益/代价标签的选项条。
        /// </summary>
        public void RenderEvent(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            string eventTitle = null,
            string eventBody = null,
            IReadOnlyList<string> optionLabels = null)
        {
            InitializeIfNeeded();
            ClearOptionButtons();
            ResetOutcomeSequenceState();
            SetOptionsSectionHeader(DecisionSectionHeaderText);
            SetSpeakerDisplay(null);

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "事件节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  星海奇遇档案"
                    : "> 星海奇遇档案";
            }

            if (eventTitleText != null)
            {
                eventTitleText.text = !string.IsNullOrWhiteSpace(eventTitle)
                    ? eventTitle
                    : "星海遗迹信标遭遇";
            }

            if (eventBodyText != null)
            {
                eventBodyText.text = !string.IsNullOrWhiteSpace(eventBody)
                    ? eventBody
                    : "前方星轨中漂浮着一座沉寂的古星阵信标，微弱的能量波纹仍在有规律地闪烁。\n探测仪显示信标核心封存着高密度星尘与旧时代战术模块，但强行解码可能触发残留防卫脉冲。";
            }

            IReadOnlyList<string> options = optionLabels != null && optionLabels.Count > 0
                ? optionLabels
                : new[]
                {
                    "> 选项一：强行解析星阵信号",
                    "> 选项二：搜集外围散落星尘",
                    "> 选项三：记录坐标后谨慎绕行"
                };

            string[] defaultTags =
            {
                "[收益: 战术强化]  [代价: 轻微风险]",
                "[收益: +星尘补给]  [代价: 无]",
                "[收益: 安全通过]  [代价: 放弃遗迹]",
                "[收益: 隐藏协议]  [代价: 特殊消耗]"
            };

            Color[] defaultTagColors =
            {
                TacticalUiTheme.CyanGlow,
                TacticalUiTheme.AmberBright,
                TacticalUiTheme.EmeraldGlow,
                TacticalUiTheme.VioletGlow
            };

            const int visualRowCount = 4;
            int totalRows = Mathf.Max(visualRowCount, options.Count);
            const float rowWidth = 960f;
            const float rowHeight = 148f;
            const float spacing = 22f;
            float totalHeight = (totalRows * rowHeight) + ((totalRows - 1) * spacing);
            float startY = (totalHeight * 0.5f) - (rowHeight * 0.5f);

            for (int i = 0; i < options.Count; i++)
            {
                int capturedIndex = i;
                string tagText = defaultTags[i % defaultTags.Length];
                Color accent = defaultTagColors[i % defaultTagColors.Length];
                float y = startY - (i * (rowHeight + spacing));

                Button optBtn = CreateEventOptionRow(
                    $"Btn_EventOption_{i}",
                    optionsContainer,
                    new Vector2(0f, y),
                    new Vector2(rowWidth, rowHeight),
                    $"0{i + 1}",
                    options[i],
                    tagText,
                    accent,
                    interactable: true);

                optBtn.onClick.AddListener(() => HandleOptionClicked(capturedIndex));
                _optionButtons.Add(optBtn);
            }

            // 若传入不足 4 条（如默认 3 条），补齐第 4 条特殊锁定槽位以还原 4 条选项条设计稿，同时保持 OptionButtonCount 契约
            for (int i = options.Count; i < totalRows; i++)
            {
                float y = startY - (i * (rowHeight + spacing));
                Button lockedRow = CreateEventOptionRow(
                    $"EventOptionLocked_{i}",
                    optionsContainer,
                    new Vector2(0f, y),
                    new Vector2(rowWidth, rowHeight),
                    $"0{i + 1}",
                    "> 选项四：启动古星阵共鸣协议 [未解锁]",
                    "[锁定] 需持有特定星轨遗物方可触发",
                    TacticalUiTheme.SlateBorder,
                    interactable: false);
                _decorativeOptionRows.Add(lockedRow.gameObject);
            }
        }

        /// <summary>
        /// T57 渲染纯 dialogueTree 事件的线性前导对话推进态：
        /// 左列同步显示事件标题、当前节点说话人与对话正文；
        /// 右列渲染当前节点的“继续 &gt;”推进按钮（点击触发 <see cref="DialogueAdvanceRequested"/>），
        /// 保持右下角 LEAVE &gt; 离开按钮随时可用。
        /// </summary>
        public void RenderDialogueStep(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            string eventTitle,
            string speakerName,
            string eventBody,
            string stepTagText = null,
            string buttonLabel = null)
        {
            InitializeIfNeeded();
            ClearOptionButtons();
            ResetOutcomeSequenceState();
            SetOptionsSectionHeader(DialogueSectionHeaderText);

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "事件节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  星海奇遇档案"
                    : "> 星海奇遇档案";
            }

            if (eventTitleText != null)
            {
                eventTitleText.text = !string.IsNullOrWhiteSpace(eventTitle)
                    ? eventTitle
                    : "星海遗迹信标遭遇";
            }

            SetSpeakerDisplay(speakerName);

            if (eventBodyText != null)
            {
                eventBodyText.text = !string.IsNullOrWhiteSpace(eventBody)
                    ? eventBody
                    : string.Empty;
            }

            string effectiveLabel = !string.IsNullOrWhiteSpace(buttonLabel)
                ? buttonLabel.Trim()
                : ContinueDialogueButtonLabel;
            string effectiveTag = !string.IsNullOrWhiteSpace(stepTagText)
                ? stepTagText.Trim()
                : "[事件对话推进]  点击继续阅读下一段，推进至行动分支";

            Button advanceBtn = CreateEventOptionRow(
                "Btn_DialogueAdvance",
                optionsContainer,
                new Vector2(0f, 160f),
                new Vector2(960f, 160f),
                ">>",
                effectiveLabel,
                effectiveTag,
                TacticalUiTheme.CyanGlow,
                interactable: true,
                out TMP_Text advanceLbl);

            advanceBtn.onClick.AddListener(HandleDialogueAdvanceClicked);
            _dialogueAdvanceButton = advanceBtn;
            _dialogueAdvanceButtonLabel = advanceLbl;
            _isDialogueAdvanceMode = true;
        }

        /// <summary>
        /// T49 / T57 渲染带条件分支解锁/高亮状态的事件选项列表：
        /// 满足条件的专属选项高亮显示并可点击；未满足条件的分支灰显锁定并展示具体缺失原因。
        /// </summary>
        public void RenderEventChoices(
            int layerNumber,
            int totalLayers,
            MapNodeData node,
            string eventTitle,
            string eventBody,
            IReadOnlyList<StarGrid.UI.Rooms.EventChoiceViewItem> choices,
            string speakerName = null)
        {
            InitializeIfNeeded();
            ClearOptionButtons();
            ResetOutcomeSequenceState();
            SetOptionsSectionHeader(DecisionSectionHeaderText);

            if (headerText != null)
            {
                headerText.text = IndependentPageUiHelper.FormatLayerHeader(layerNumber, totalLayers, "事件节点");
            }

            if (subtitleText != null)
            {
                subtitleText.text = node != null
                    ? $"> 节点 {node.NodeId}（Seed: {node.BattleSeed}）  |  星海奇遇档案"
                    : "> 星海奇遇档案";
            }

            if (eventTitleText != null)
            {
                eventTitleText.text = !string.IsNullOrWhiteSpace(eventTitle)
                    ? eventTitle
                    : "星海遗迹信标遭遇";
            }

            SetSpeakerDisplay(speakerName);

            if (eventBodyText != null)
            {
                eventBodyText.text = !string.IsNullOrWhiteSpace(eventBody)
                    ? eventBody
                    : string.Empty;
            }

            int count = choices != null ? choices.Count : 0;
            const int visualRowCount = 4;
            int totalRows = Mathf.Max(visualRowCount, count);
            const float rowWidth = 960f;
            const float rowHeight = 148f;
            const float spacing = 22f;
            float totalHeight = (totalRows * rowHeight) + ((totalRows - 1) * spacing);
            float startY = (totalHeight * 0.5f) - (rowHeight * 0.5f);

            for (int i = 0; i < count; i++)
            {
                StarGrid.UI.Rooms.EventChoiceViewItem item = choices[i];
                int capturedIndex = i;
                float y = startY - (i * (rowHeight + spacing));

                string label = $"> {item.Label}";
                string tagText;
                Color accent;
                if (!item.IsUnlocked)
                {
                    tagText = string.IsNullOrEmpty(item.LockReason)
                        ? "[未解锁] 条件未满足"
                        : $"[未解锁] {item.LockReason}";
                    accent = TacticalUiTheme.SlateBorder;
                }
                else if (item.IsConditional)
                {
                    tagText = "[专属分支已解锁]  [星轨共鸣触发]";
                    accent = TacticalUiTheme.AmberBright;
                }
                else
                {
                    tagText = "[可选分支]";
                    accent = TacticalUiTheme.CyanGlow;
                }

                Button optBtn = CreateEventOptionRow(
                    $"Btn_EventOption_{i}",
                    optionsContainer,
                    new Vector2(0f, y),
                    new Vector2(rowWidth, rowHeight),
                    $"0{i + 1}",
                    label,
                    tagText,
                    accent,
                    interactable: item.IsUnlocked);

                if (item.IsUnlocked)
                {
                    optBtn.onClick.AddListener(() => HandleOptionClicked(capturedIndex));
                }

                _optionButtons.Add(optBtn);
            }
        }

        /// <summary>更新事件结果反馈正文（点击选项后调用，保持旧签名兼容）。</summary>
        public void SetOutcomeBody(string outcomeText, bool disableOptions = true)
        {
            if (eventBodyText != null && !string.IsNullOrWhiteSpace(outcomeText))
            {
                eventBodyText.text = outcomeText;
            }

            if (disableOptions)
            {
                DisableAllOptionButtons();
            }
        }

        /// <summary>
        /// T26.5 / T57 选后多段结果对话队列与底部高亮奖励反馈条：
        /// 禁用选项条，逐句显示结果对话（可选同步更新每句说话人）；若有后续句则右下角主按钮切为“继续 &gt;”，到达末句时恢复为“LEAVE &gt;”。
        /// </summary>
        public void ShowOutcomeSequence(
            IReadOnlyList<string> dialogueLines,
            string rewardBanner = null,
            IReadOnlyList<string> speakerNames = null)
        {
            InitializeIfNeeded();
            DisableAllOptionButtons();

            _outcomeDialogueLines.Clear();
            _outcomeSpeakerNames.Clear();
            if (dialogueLines != null)
            {
                for (int i = 0; i < dialogueLines.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(dialogueLines[i]))
                    {
                        _outcomeDialogueLines.Add(dialogueLines[i]);
                        string spk = speakerNames != null && i < speakerNames.Count ? speakerNames[i] : null;
                        _outcomeSpeakerNames.Add(spk ?? string.Empty);
                    }
                }
            }

            _outcomeLineIndex = 0;
            _isShowingOutcomeSequence = _outcomeDialogueLines.Count > 0;

            if (_isShowingOutcomeSequence)
            {
                if (eventBodyText != null)
                {
                    eventBodyText.text = _outcomeDialogueLines[0];
                }

                if (speakerNames != null)
                {
                    SetSpeakerDisplay(_outcomeSpeakerNames[0]);
                }
            }

            UpdateOutcomeRewardBanner(rewardBanner);
            RefreshContinueButtonLabel();
        }

        private void DisableAllOptionButtons()
        {
            for (int i = 0; i < _optionButtons.Count; i++)
            {
                if (_optionButtons[i] != null)
                {
                    _optionButtons[i].interactable = false;
                }
            }

            if (_dialogueAdvanceButton != null)
            {
                _dialogueAdvanceButton.interactable = false;
            }
        }

        private void ResetOutcomeSequenceState()
        {
            _outcomeDialogueLines.Clear();
            _outcomeSpeakerNames.Clear();
            _outcomeLineIndex = 0;
            _isShowingOutcomeSequence = false;
            UpdateOutcomeRewardBanner(null);
            RefreshContinueButtonLabel();
        }

        private void SetSpeakerDisplay(string speakerName)
        {
            if (eventSpeakerText == null)
            {
                return;
            }

            bool hasSpeaker = !string.IsNullOrWhiteSpace(speakerName);
            eventSpeakerText.text = hasSpeaker ? $"[ {speakerName.Trim()} ]" : string.Empty;
            eventSpeakerText.gameObject.SetActive(hasSpeaker);
        }

        private void SetOptionsSectionHeader(string text)
        {
            if (_optionsSectionTagText != null && !string.IsNullOrWhiteSpace(text))
            {
                _optionsSectionTagText.text = text;
            }
        }

        private void UpdateOutcomeRewardBanner(string rewardBanner)
        {
            bool hasBanner = !string.IsNullOrWhiteSpace(rewardBanner);
            if (_outcomeRewardBannerText != null)
            {
                _outcomeRewardBannerText.text = hasBanner ? rewardBanner : string.Empty;
            }

            if (_outcomeRewardBannerRoot != null)
            {
                _outcomeRewardBannerRoot.SetActive(hasBanner);
            }
        }

        private void RefreshContinueButtonLabel()
        {
            if (_continueButtonLabel != null)
            {
                _continueButtonLabel.text = HasMoreOutcomeLines
                    ? ContinueDialogueButtonLabel
                    : LeaveButtonLabel;
            }
        }

        public bool TryGetOptionButton(int index, out Button button)
        {
            if (index >= 0 && index < _optionButtons.Count)
            {
                button = _optionButtons[index];
                return button != null;
            }

            button = null;
            return false;
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        private void EnsureDefaultLayout()
        {
            GameObject rootObj = ResolveRoot();
            TacticalUiTheme.EnsureFullScreenTacticalRoot(rootObj, addGridBackdrop: true);

            if (headerText == null || subtitleText == null)
            {
                TacticalUiTheme.CreateTopStatusBar(
                    rootObj.transform,
                    fontSourceText,
                    ref headerText,
                    ref subtitleText,
                    ref settingsButton,
                    ref returnToStartButton,
                    IndependentPageUiHelper.FormatLayerHeader(1, 6, "事件节点"),
                    "> 星海奇遇档案",
                    out _,
                    out _);
            }

            if (eventTitleText == null || eventBodyText == null || optionsContainer == null)
            {
                const float outerPad = 40f;
                const float leftColWidth = 760f;
                const float colGap = 36f;

                // 左列容器：插画占位框 + 叙事文本框
                var leftCol = new GameObject("EventLeftColumn", typeof(RectTransform));
                leftCol.transform.SetParent(rootObj.transform, false);
                RectTransform lcRect = leftCol.GetComponent<RectTransform>();
                lcRect.anchorMin = new Vector2(0f, 0f);
                lcRect.anchorMax = new Vector2(0f, 1f);
                lcRect.pivot = new Vector2(0f, 0.5f);
                lcRect.offsetMin = new Vector2(outerPad, 108f);
                lcRect.offsetMax = new Vector2(outerPad + leftColWidth, -(TacticalUiTheme.TopBarHeight + 24f));

                GameObject artwork = TacticalUiTheme.CreateArtworkPlaceholder(
                    "EventIllustrationSlot",
                    leftCol.transform,
                    fontSourceText,
                    "ANOMALY RECORD // 星海遗迹插画",
                    "随机事件插画占位容器（T26 正式美术替换口）",
                    TacticalUiTheme.VioletGlow);
                RectTransform artRect = artwork.GetComponent<RectTransform>();
                artRect.anchorMin = new Vector2(0f, 1f);
                artRect.anchorMax = new Vector2(1f, 1f);
                artRect.pivot = new Vector2(0.5f, 1f);
                artRect.anchoredPosition = Vector2.zero;
                artRect.sizeDelta = new Vector2(0f, 440f);

                Image narrativeBox = TacticalUiTheme.CreatePanel(
                    "EventNarrativePanel",
                    leftCol.transform,
                    TacticalUiTheme.PanelBg,
                    TacticalUiTheme.VioletGlow,
                    2f);
                RectTransform nbRect = narrativeBox.rectTransform;
                nbRect.anchorMin = new Vector2(0f, 0f);
                nbRect.anchorMax = new Vector2(1f, 1f);
                nbRect.offsetMin = Vector2.zero;
                nbRect.offsetMax = new Vector2(0f, -464f);

                if (eventTitleText == null)
                {
                    TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                        "EventTitleText",
                        narrativeBox.transform,
                        fontSourceText,
                        30f,
                        TacticalUiTheme.TextPrimary,
                        TextAlignmentOptions.Left,
                        true,
                        false);
                    RectTransform tRect = titleTmp.rectTransform;
                    tRect.anchorMin = new Vector2(0f, 1f);
                    tRect.anchorMax = new Vector2(1f, 1f);
                    tRect.pivot = new Vector2(0.5f, 1f);
                    tRect.anchoredPosition = new Vector2(0f, -22f);
                    tRect.sizeDelta = new Vector2(-56f, 38f);
                    eventTitleText = titleTmp;
                }

                if (eventSpeakerText == null)
                {
                    TextMeshProUGUI speakerTmp = TacticalUiTheme.CreateText(
                        "EventSpeakerText",
                        narrativeBox.transform,
                        fontSourceText,
                        18f,
                        TacticalUiTheme.CyanGlow,
                        TextAlignmentOptions.Left,
                        true,
                        false);
                    RectTransform sRect = speakerTmp.rectTransform;
                    sRect.anchorMin = new Vector2(0f, 1f);
                    sRect.anchorMax = new Vector2(1f, 1f);
                    sRect.pivot = new Vector2(0.5f, 1f);
                    sRect.anchoredPosition = new Vector2(0f, -64f);
                    sRect.sizeDelta = new Vector2(-56f, 26f);
                    speakerTmp.text = string.Empty;
                    speakerTmp.gameObject.SetActive(false);
                    eventSpeakerText = speakerTmp;
                }

                if (eventBodyText == null)
                {
                    TextMeshProUGUI bodyTmp = TacticalUiTheme.CreateText(
                        "EventBodyText",
                        narrativeBox.transform,
                        fontSourceText,
                        21f,
                        TacticalUiTheme.TextSecondary,
                        TextAlignmentOptions.TopLeft,
                        true,
                        true);
                    RectTransform bRect = bodyTmp.rectTransform;
                    bRect.anchorMin = Vector2.zero;
                    bRect.anchorMax = Vector2.one;
                    bRect.offsetMin = new Vector2(28f, 80f);
                    bRect.offsetMax = new Vector2(-28f, -96f);
                    eventBodyText = bodyTmp;
                }

                // T26.5 底部结果高亮奖励反馈条（默认隐藏，ShowOutcomeSequence 传入 rewardBanner 时亮显）
                if (_outcomeRewardBannerRoot == null)
                {
                    Image bannerBg = TacticalUiTheme.CreatePanel(
                        "OutcomeRewardBanner",
                        narrativeBox.transform,
                        TacticalUiTheme.AmberFill,
                        TacticalUiTheme.AmberBright,
                        1.5f);
                    RectTransform bannerRect = bannerBg.rectTransform;
                    bannerRect.anchorMin = new Vector2(0f, 0f);
                    bannerRect.anchorMax = new Vector2(1f, 0f);
                    bannerRect.pivot = new Vector2(0.5f, 0f);
                    bannerRect.anchoredPosition = new Vector2(0f, 18f);
                    bannerRect.sizeDelta = new Vector2(-48f, 48f);

                    TextMeshProUGUI bannerTmp = TacticalUiTheme.CreateText(
                        "OutcomeRewardBannerText",
                        bannerBg.transform,
                        fontSourceText,
                        19f,
                        TacticalUiTheme.AmberBright,
                        TextAlignmentOptions.Left,
                        true,
                        false);
                    RectTransform btRect = bannerTmp.rectTransform;
                    btRect.anchorMin = Vector2.zero;
                    btRect.anchorMax = Vector2.one;
                    btRect.offsetMin = new Vector2(18f, 4f);
                    btRect.offsetMax = new Vector2(-18f, -4f);
                    bannerTmp.text = string.Empty;

                    _outcomeRewardBannerRoot = bannerBg.gameObject;
                    _outcomeRewardBannerText = bannerTmp;
                    _outcomeRewardBannerRoot.SetActive(false);
                }

                // 右列容器：4 条选项条
                Image rightPanel = TacticalUiTheme.CreatePanel(
                    "EventRightOptionsPanel",
                    rootObj.transform,
                    TacticalUiTheme.PanelBg,
                    TacticalUiTheme.SlateBorder,
                    1.5f);
                RectTransform rpRect = rightPanel.rectTransform;
                rpRect.anchorMin = new Vector2(0f, 0f);
                rpRect.anchorMax = new Vector2(1f, 1f);
                rpRect.offsetMin = new Vector2(outerPad + leftColWidth + colGap, 108f);
                rpRect.offsetMax = new Vector2(-outerPad, -(TacticalUiTheme.TopBarHeight + 24f));

                TextMeshProUGUI optHeader = TacticalUiTheme.CreateText(
                    "OptionsSectionTag",
                    rightPanel.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.CyanGlow,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform ohRect = optHeader.rectTransform;
                ohRect.anchorMin = new Vector2(0f, 1f);
                ohRect.anchorMax = new Vector2(1f, 1f);
                ohRect.pivot = new Vector2(0.5f, 1f);
                ohRect.anchoredPosition = new Vector2(0f, -20f);
                ohRect.sizeDelta = new Vector2(-56f, 26f);
                optHeader.text = DecisionSectionHeaderText;
                _optionsSectionTagText = optHeader;

                if (optionsContainer == null)
                {
                    var optGo = new GameObject("EventOptionsContainer", typeof(RectTransform));
                    optGo.transform.SetParent(rightPanel.transform, false);
                    optionsContainer = optGo.GetComponent<RectTransform>();
                    optionsContainer.anchorMin = new Vector2(0.5f, 0.5f);
                    optionsContainer.anchorMax = new Vector2(0.5f, 0.5f);
                    optionsContainer.pivot = new Vector2(0.5f, 0.5f);
                    optionsContainer.anchoredPosition = new Vector2(0f, -18f);
                    optionsContainer.sizeDelta = new Vector2(980f, 760f);
                }

                // 底部栏 + 右下 LEAVE >
                var bottomBar = new GameObject("EventBottomBar", typeof(RectTransform), typeof(Image));
                bottomBar.transform.SetParent(rootObj.transform, false);
                RectTransform bbRect = bottomBar.GetComponent<RectTransform>();
                bbRect.anchorMin = new Vector2(0f, 0f);
                bbRect.anchorMax = new Vector2(1f, 0f);
                bbRect.pivot = new Vector2(0.5f, 0f);
                bbRect.anchoredPosition = Vector2.zero;
                bbRect.sizeDelta = new Vector2(0f, 92f);
                bottomBar.GetComponent<Image>().color = TacticalUiTheme.BottomBarBg;

                TextMeshProUGUI hintTmp = TacticalUiTheme.CreateText(
                    "EventBottomHint",
                    bottomBar.transform,
                    fontSourceText,
                    18f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.Left,
                    false,
                    false);
                RectTransform hRect = hintTmp.rectTransform;
                hRect.anchorMin = new Vector2(0f, 0.5f);
                hRect.anchorMax = new Vector2(0.7f, 0.5f);
                hRect.pivot = new Vector2(0f, 0.5f);
                hRect.anchoredPosition = new Vector2(40f, 0f);
                hRect.sizeDelta = new Vector2(-40f, 30f);
                hintTmp.text = "> 选择右侧任意事件分支查看结果，或点击右下 LEAVE > 直接离开";

                if (continueButton == null)
                {
                    continueButton = TacticalUiTheme.CreateStyledButton(
                        "Btn_EventContinue",
                        bottomBar.transform,
                        fontSourceText,
                        LeaveButtonLabel,
                        22f,
                        TacticalUiTheme.PrimaryActionBg,
                        TacticalUiTheme.CyanGlow,
                        new Vector2(220f, 54f),
                        out TextMeshProUGUI continueLbl,
                        2f);
                    _continueButtonLabel = continueLbl;
                    RectTransform cRect = continueButton.GetComponent<RectTransform>();
                    cRect.anchorMin = new Vector2(1f, 0.5f);
                    cRect.anchorMax = new Vector2(1f, 0.5f);
                    cRect.pivot = new Vector2(1f, 0.5f);
                    cRect.anchoredPosition = new Vector2(-40f, 0f);
                }
            }
        }

        private Button CreateEventOptionRow(
            string name,
            Transform parent,
            Vector2 anchoredPos,
            Vector2 size,
            string badgeText,
            string optionText,
            string tagText,
            Color accent,
            bool interactable)
        {
            return CreateEventOptionRow(
                name,
                parent,
                anchoredPos,
                size,
                badgeText,
                optionText,
                tagText,
                accent,
                interactable,
                out _);
        }

        private Button CreateEventOptionRow(
            string name,
            Transform parent,
            Vector2 anchoredPos,
            Vector2 size,
            string badgeText,
            string optionText,
            string tagText,
            Color accent,
            bool interactable,
            out TMP_Text mainLabel)
        {
            var rowGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            rowGo.transform.SetParent(parent, false);
            RectTransform rect = rowGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image bg = rowGo.GetComponent<Image>();
            bg.color = interactable ? TacticalUiTheme.CardBg : TacticalUiTheme.LockedBg;

            Outline border = rowGo.GetComponent<Outline>();
            border.effectColor = accent;
            border.effectDistance = new Vector2(2f, -2f);

            // 左侧序号徽章
            Image idxBadge = TacticalUiTheme.CreatePanel(
                "IndexBadge",
                rowGo.transform,
                interactable ? new Color(accent.r * 0.25f, accent.g * 0.25f, accent.b * 0.25f, 0.92f) : TacticalUiTheme.InsetBg,
                accent,
                1.5f);
            RectTransform ibRect = idxBadge.rectTransform;
            ibRect.anchorMin = new Vector2(0f, 0.5f);
            ibRect.anchorMax = new Vector2(0f, 0.5f);
            ibRect.pivot = new Vector2(0f, 0.5f);
            ibRect.anchoredPosition = new Vector2(24f, 0f);
            ibRect.sizeDelta = new Vector2(56f, 56f);

            TextMeshProUGUI idxLbl = TacticalUiTheme.CreateText(
                "IdxText",
                idxBadge.transform,
                fontSourceText,
                24f,
                interactable ? accent : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                false,
                false);
            RectTransform ilRect = idxLbl.rectTransform;
            ilRect.anchorMin = Vector2.zero;
            ilRect.anchorMax = Vector2.one;
            ilRect.offsetMin = Vector2.zero;
            ilRect.offsetMax = Vector2.zero;
            idxLbl.text = badgeText ?? string.Empty;

            // 主选项文案
            TextMeshProUGUI mainLbl = TacticalUiTheme.CreateText(
                "OptionLabel",
                rowGo.transform,
                fontSourceText,
                22f,
                interactable ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                true,
                true);
            RectTransform mlRect = mainLbl.rectTransform;
            mlRect.anchorMin = new Vector2(0f, 1f);
            mlRect.anchorMax = new Vector2(1f, 1f);
            mlRect.pivot = new Vector2(0.5f, 1f);
            mlRect.anchoredPosition = new Vector2(36f, -24f);
            mlRect.sizeDelta = new Vector2(-140f, 44f);
            mainLbl.text = optionText ?? string.Empty;
            mainLabel = mainLbl;

            // 收益/代价标签条
            TextMeshProUGUI tagLbl = TacticalUiTheme.CreateText(
                "OutcomeTag",
                rowGo.transform,
                fontSourceText,
                17f,
                interactable ? accent : TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                false,
                false);
            RectTransform tlRect = tagLbl.rectTransform;
            tlRect.anchorMin = new Vector2(0f, 0f);
            tlRect.anchorMax = new Vector2(1f, 0f);
            tlRect.pivot = new Vector2(0.5f, 0f);
            tlRect.anchoredPosition = new Vector2(36f, 22f);
            tlRect.sizeDelta = new Vector2(-140f, 30f);
            tagLbl.text = tagText;

            Button btn = rowGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.interactable = interactable;
            return btn;
        }

        private void ClearOptionButtons()
        {
            if (_dialogueAdvanceButton != null)
            {
                _dialogueAdvanceButton.onClick.RemoveListener(HandleDialogueAdvanceClicked);
                IndependentPageUiHelper.DestroyChildSafe(_dialogueAdvanceButton.gameObject);
                _dialogueAdvanceButton = null;
            }

            _dialogueAdvanceButtonLabel = null;
            _isDialogueAdvanceMode = false;

            for (int i = 0; i < _optionButtons.Count; i++)
            {
                if (_optionButtons[i] != null)
                {
                    IndependentPageUiHelper.DestroyChildSafe(_optionButtons[i].gameObject);
                }
            }

            _optionButtons.Clear();

            for (int i = 0; i < _decorativeOptionRows.Count; i++)
            {
                IndependentPageUiHelper.DestroyChildSafe(_decorativeOptionRows[i]);
            }

            _decorativeOptionRows.Clear();
        }

        private void HandleOptionClicked(int index)
        {
            OptionSelected?.Invoke(index);
        }

        private void HandleDialogueAdvanceClicked()
        {
            DialogueAdvanceRequested?.Invoke();
        }

        private void HandleContinueClicked()
        {
            if (HasMoreOutcomeLines)
            {
                _outcomeLineIndex++;
                if (eventBodyText != null && _outcomeLineIndex < _outcomeDialogueLines.Count)
                {
                    eventBodyText.text = _outcomeDialogueLines[_outcomeLineIndex];
                }

                if (_outcomeLineIndex < _outcomeSpeakerNames.Count
                    && !string.IsNullOrWhiteSpace(_outcomeSpeakerNames[_outcomeLineIndex]))
                {
                    SetSpeakerDisplay(_outcomeSpeakerNames[_outcomeLineIndex]);
                }

                RefreshContinueButtonLabel();
                return;
            }

            ContinueRequested?.Invoke();
        }

        private void HandleSettingsClicked()
        {
            SettingsRequested?.Invoke();
        }

        private void HandleReturnToStartClicked()
        {
            ReturnToStartRequested?.Invoke();
        }
    }
}
