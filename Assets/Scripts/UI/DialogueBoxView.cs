using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 叙事对话钩子触发时机（对齐 T48/T49/T53 CharacterDialogueHooksDto 与 specificTriggers.timing）。
    /// </summary>
    public enum DialogueHookTiming
    {
        OnEncounter = 0,
        OnBattleStart = 1,
        OnPostBattle = 2,
        OnResonance = 3,
        OnRoomEnter = 4
    }

    /// <summary>
    /// 对话框打字机状态机阶段。
    /// </summary>
    public enum DialogueTypewriterState
    {
        Idle = 0,
        Typing = 1,
        WaitingForAdvance = 2
    }

    /// <summary>
    /// 单句对话只读数据结构（兼容纯文本、CharacterDialogueHooksDto 与 DialogueTreeModels）。
    /// </summary>
    public sealed class DialogueLineData
    {
        public string SpeakerId { get; }
        public string SpeakerName { get; }
        public string Faction { get; }
        public string Text { get; }
        public Sprite PortraitOverride { get; }

        public DialogueLineData(
            string text,
            string speakerName = null,
            string speakerId = null,
            string faction = null,
            Sprite portraitOverride = null)
        {
            Text = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            SpeakerId = string.IsNullOrWhiteSpace(speakerId) ? null : speakerId.Trim();
            SpeakerName = string.IsNullOrWhiteSpace(speakerName) ? null : speakerName.Trim();
            Faction = string.IsNullOrWhiteSpace(faction) ? null : faction.Trim();
            PortraitOverride = portraitOverride;
        }

        /// <summary>
        /// 从 <see cref="CharacterDefinition"/> 构造带立绘 ID、角色名与阵营标签的对话条目。
        /// </summary>
        public static DialogueLineData FromCharacter(CharacterDefinition character, string text)
        {
            if (character == null)
            {
                return new DialogueLineData(text);
            }

            return new DialogueLineData(
                text: text,
                speakerName: character.DisplayName,
                speakerId: character.UnitId,
                faction: character.Faction);
        }

        /// <summary>
        /// 从 <see cref="DialogueNodeDefinition"/> 构造对话条目，自动按 PortraitKey 补齐角色名与阵营信息。
        /// </summary>
        public static DialogueLineData FromDialogueNode(
            DialogueNodeDefinition node,
            ICharacterDatabase characterDatabase = null)
        {
            if (node == null)
            {
                return new DialogueLineData(string.Empty);
            }

            string speakerId = node.PortraitKey;
            string speakerName = node.SpeakerName;
            string faction = null;

            ICharacterDatabase db = characterDatabase ?? CharacterDatabase.Default;
            if (!string.IsNullOrWhiteSpace(speakerId) && db != null && db.Contains(speakerId))
            {
                CharacterDefinition def = db.GetById(speakerId);
                if (def != null)
                {
                    if (string.IsNullOrWhiteSpace(speakerName))
                    {
                        speakerName = def.DisplayName;
                    }

                    faction = def.Faction;
                }
            }

            return new DialogueLineData(
                text: node.Text,
                speakerName: speakerName,
                speakerId: speakerId,
                faction: faction);
        }
    }

    /// <summary>
    /// T55 通用底部立绘对话框（PC 16:10 1920x1200，深海蓝黑底色 + 青蓝/琥珀金高亮）：
    /// - 经典底部布局：左侧跨框透明立绘（无立绘时降级为旁白/终端占位图标）+ 左上角说话人名牌（含可选阵营标签）+ 底部半透明横条 + 右下角推进提示；
    /// - 支持多句队列、打字机逐字显示、点击面板/Space/Enter 补全或推进、跳过与自动播放开关；
    /// - 直接消费 T48/T49/T53 的 CharacterDialogueHooksDto 与 DialogueTreeModels；
    /// - 严格零 U+25B6 字符，不引入 Unity.InputSystem 程序集依赖。
    /// </summary>
    public sealed class DialogueBoxView : MonoBehaviour, IPointerClickHandler
    {
        public const string DefaultNarratorSpeakerName = "星盘终端";
        public const string ContinuePromptText = "继续 >";
        public const string TypingPromptText = "点击补全 >";
        public const string FinalContinuePromptText = "继续 >";
        public const string AutoPlayWaitingPromptText = "自动播放 >";
        public const string SkipButtonLabel = "跳过 >>";
        public const string AutoPlayOffLabel = "自动: 关";
        public const string AutoPlayOnLabel = "自动: 开";
        public const string PlaceholderCodeLabel = "[ SYS ]";
        public const string PlaceholderCaptionLabel = "终端旁白";

        [Header("Root & Layout References (Optional Pre-bind)")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private Image backdropImage;
        [SerializeField] private RectTransform dialogueBarRect;
        [SerializeField] private Image dialogueBarBackground;
        [SerializeField] private Image topAccentStripe;

        [Header("Left Portrait & Fallback References")]
        [SerializeField] private RectTransform portraitContainerRect;
        [SerializeField] private Image portraitImage;
        [SerializeField] private GameObject placeholderIconRoot;
        [SerializeField] private Image placeholderIconImage;
        [SerializeField] private TMP_Text placeholderCodeText;
        [SerializeField] private TMP_Text placeholderCaptionText;

        [Header("Top-Left Speaker Nameplate References")]
        [SerializeField] private GameObject nameplateRoot;
        [SerializeField] private Image nameplateAccentBar;
        [SerializeField] private TMP_Text speakerNameText;
        [SerializeField] private GameObject factionTagRoot;
        [SerializeField] private Image factionTagBackground;
        [SerializeField] private TMP_Text factionTagText;

        [Header("Dialogue Text & Controls References")]
        [SerializeField] private TMP_Text bodyText;
        [SerializeField] private TMP_Text continueHintText;
        [SerializeField] private Button skipButton;
        [SerializeField] private Button autoPlayButton;
        [SerializeField] private TMP_Text autoPlayButtonLabel;
        [SerializeField] private TMP_Text fontSourceText;

        [Header("Optional Portrait Catalog Override")]
        [SerializeField] private CharacterPortraitCatalog portraitCatalog;

        [Header("Typewriter & Auto-Play Settings")]
        [SerializeField, Min(1f)] private float charactersPerSecond = 42f;
        [SerializeField, Min(0.1f)] private float autoAdvanceDelay = 1.4f;
        [SerializeField] private bool enableKeyboardShortcuts = true;

        private readonly List<DialogueLineData> _queue = new List<DialogueLineData>(8);
        private Action _onComplete;
        private int _currentLineIndex = -1;
        private string _currentFullText = string.Empty;
        private int _totalVisibleCharacters;
        private int _revealedCharacters;
        private float _typewriterAccumulator;
        private float _autoPlayTimer;
        private float _hintPulsePhase;
        private bool _autoPlayEnabled;
        private bool _initialized;
        private DialogueTypewriterState _state = DialogueTypewriterState.Idle;

        private Image _autoPlayButtonBg;
        private Outline _autoPlayButtonOutline;
        private Outline _dialogueBarOutline;
        private Outline _nameplateOutline;

        private static Texture2D _cachedTerminalTexture;
        private static Sprite _cachedTerminalSprite;

        private static bool _keyboardReflectionResolved;
        private static PropertyInfo _inputSystemKeyboardCurrentProperty;
        private static PropertyInfo _inputSystemSpaceKeyProperty;
        private static PropertyInfo _inputSystemEnterKeyProperty;
        private static PropertyInfo _inputSystemNumpadEnterKeyProperty;
        private static PropertyInfo _inputSystemWasPressedThisFrameProperty;

        public event Action SequenceCompleted;
        public event Action<int, DialogueLineData> LineStarted;

        public bool IsVisible => ResolveRoot().activeSelf;
        public bool IsPlaying => _state != DialogueTypewriterState.Idle && _queue.Count > 0;
        public DialogueTypewriterState State => _state;
        public bool IsTyping => _state == DialogueTypewriterState.Typing;
        public bool IsWaitingForAdvance => _state == DialogueTypewriterState.WaitingForAdvance;
        public bool IsAutoPlayEnabled => _autoPlayEnabled;
        public int CurrentLineIndex => _currentLineIndex;
        public int TotalLineCount => _queue.Count;
        public int RevealedCharacterCount => _revealedCharacters;
        public int TotalCharacterCount => _totalVisibleCharacters;
        public string CurrentFullText => _currentFullText;
        public string DisplayedBodyText => bodyText != null ? bodyText.text : string.Empty;
        public string DisplayedSpeakerName => speakerNameText != null ? speakerNameText.text : string.Empty;
        public string DisplayedFactionTag => factionTagText != null ? factionTagText.text : string.Empty;
        public bool IsFactionTagVisible => factionTagRoot != null && factionTagRoot.activeSelf;
        public string ContinueHintText => continueHintText != null ? continueHintText.text : string.Empty;
        public bool IsShowingPortrait => portraitImage != null && portraitImage.gameObject.activeSelf && portraitImage.sprite != null;
        public bool IsShowingPlaceholderIcon => placeholderIconRoot != null && placeholderIconRoot.activeSelf;
        public Sprite CurrentPortraitSprite => portraitImage != null ? portraitImage.sprite : null;
        public Button SkipButton => skipButton;
        public Button AutoPlayButton => autoPlayButton;

        public float CharactersPerSecond
        {
            get => charactersPerSecond;
            set => charactersPerSecond = Mathf.Max(1f, value);
        }

        public float AutoAdvanceDelay
        {
            get => autoAdvanceDelay;
            set => autoAdvanceDelay = Mathf.Max(0.1f, value);
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void Update()
        {
            if (!IsPlaying || !IsVisible)
            {
                return;
            }

            if (enableKeyboardShortcuts && PollAdvanceShortcutPressed())
            {
                AdvanceOrComplete();
                return;
            }

            Tick(Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            if (skipButton != null)
            {
                skipButton.onClick.RemoveListener(HandleSkipClicked);
            }

            if (autoPlayButton != null)
            {
                autoPlayButton.onClick.RemoveListener(HandleAutoPlayClicked);
            }
        }

        /// <summary>
        /// 确保默认层次与按钮绑定就绪（幂等；支持场景预绑与程序化动态构建两种模式）。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            EnsureDefaultLayout();

            if (skipButton != null)
            {
                skipButton.onClick.AddListener(HandleSkipClicked);
            }

            if (autoPlayButton != null)
            {
                _autoPlayButtonBg = autoPlayButton.GetComponent<Image>();
                _autoPlayButtonOutline = autoPlayButton.GetComponent<Outline>();
                if (autoPlayButtonLabel == null)
                {
                    autoPlayButtonLabel = autoPlayButton.GetComponentInChildren<TMP_Text>(true);
                }

                autoPlayButton.onClick.AddListener(HandleAutoPlayClicked);
            }

            if (dialogueBarBackground != null)
            {
                _dialogueBarOutline = dialogueBarBackground.GetComponent<Outline>();
            }

            if (nameplateRoot != null)
            {
                _nameplateOutline = nameplateRoot.GetComponent<Outline>();
            }

            RefreshAutoPlayVisuals();
        }

        /// <summary>注入中文字体源并刷新整个对话框子树，避免缺字警告。</summary>
        public void SetFontSource(TMP_Text source)
        {
            fontSourceText = source;
            TacticalUiTheme.ApplyFontToHierarchy(ResolveRoot(), fontSourceText);
        }

        /// <summary>注入/覆写立绘索引表（支持 Inspector 预设与 EditMode 测试替身）。</summary>
        public void SetPortraitCatalog(CharacterPortraitCatalog catalog)
        {
            portraitCatalog = catalog;
        }

        /// <summary>
        /// 播放多句结构化对话队列；若列表为空或全部为空白文本，则保持隐藏并立即触发 <paramref name="onComplete"/>（零阻塞）。
        /// </summary>
        public void PlaySequence(IReadOnlyList<DialogueLineData> lines, Action onComplete = null)
        {
            InitializeIfNeeded();

            _queue.Clear();
            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    DialogueLineData item = lines[i];
                    if (item != null && !string.IsNullOrWhiteSpace(item.Text))
                    {
                        _queue.Add(item);
                    }
                }
            }

            if (_queue.Count == 0)
            {
                ResetInternalState();
                ResolveRoot().SetActive(false);
                onComplete?.Invoke();
                return;
            }

            _onComplete = onComplete;
            _currentLineIndex = -1;
            _state = DialogueTypewriterState.Idle;
            ResolveRoot().SetActive(true);
            BeginLineAt(0);
        }

        /// <summary>
        /// 播放纯文本多句队列（便捷重载）；空序列立即跳过并触发 <paramref name="onComplete"/>。
        /// </summary>
        public void PlaySequence(
            IReadOnlyList<string> lines,
            Action onComplete = null,
            string defaultSpeakerName = null,
            string defaultSpeakerId = null,
            string defaultFaction = null)
        {
            if (lines == null || lines.Count == 0)
            {
                PlaySequence((IReadOnlyList<DialogueLineData>)null, onComplete);
                return;
            }

            var converted = new List<DialogueLineData>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(lines[i]))
                {
                    converted.Add(new DialogueLineData(
                        text: lines[i],
                        speakerName: defaultSpeakerName,
                        speakerId: defaultSpeakerId,
                        faction: defaultFaction));
                }
            }

            PlaySequence(converted, onComplete);
        }

        /// <summary>
        /// 直接消费 <see cref="DialogueTreeDefinition"/> 线性前缀并播放（自动保留说话人、立绘键与阵营）；空则立即跳过。
        /// </summary>
        public void PlayDialogueTree(
            DialogueTreeDefinition tree,
            Action onComplete = null,
            string startNodeId = null,
            bool includeChoiceNodeLine = true,
            ICharacterDatabase characterDatabase = null)
        {
            IReadOnlyList<DialogueLineData> lines = BuildLinesFromDialogueTree(
                tree,
                startNodeId,
                includeChoiceNodeLine,
                characterDatabase);
            PlaySequence(lines, onComplete);
        }

        /// <summary>
        /// 立即隐藏对话框并清空内部队列状态（不触发未完成的回调，适用于页面强制切换/重置）。
        /// </summary>
        public void Hide()
        {
            InitializeIfNeeded();
            ResetInternalState();
            ResolveRoot().SetActive(false);
        }

        /// <summary>
        /// 推进交互入口（点击面板、按 Space/Enter 或代码测试驱动）：
        /// - 若当前句仍在打字中，则立即补全整句并切为等待推进态；
        /// - 若当前句已补全，则推进至下一句；若已是末句，则隐藏对话框并触发完成回调。
        /// </summary>
        public void AdvanceOrComplete()
        {
            if (!IsPlaying)
            {
                return;
            }

            if (_state == DialogueTypewriterState.Typing)
            {
                CompleteCurrentLineImmediate();
                return;
            }

            if (_state == DialogueTypewriterState.WaitingForAdvance)
            {
                int nextIndex = _currentLineIndex + 1;
                if (nextIndex < _queue.Count)
                {
                    BeginLineAt(nextIndex);
                }
                else
                {
                    FinishSequenceAndInvokeCallback();
                }
            }
        }

        /// <summary>
        /// 跳过剩余全部对话，立即隐藏对话框并触发完成回调。
        /// </summary>
        public void Skip()
        {
            if (!IsPlaying)
            {
                return;
            }

            FinishSequenceAndInvokeCallback();
        }

        /// <summary>切换自动播放开关状态。</summary>
        public void ToggleAutoPlay()
        {
            SetAutoPlay(!_autoPlayEnabled);
        }

        /// <summary>显式设置自动播放开关状态。</summary>
        public void SetAutoPlay(bool enabled)
        {
            _autoPlayEnabled = enabled;
            if (!enabled)
            {
                _autoPlayTimer = 0f;
            }

            RefreshAutoPlayVisuals();
            RefreshContinueHintText();
        }

        /// <summary>
        /// 驱动打字机逐字显示与自动播放计时（由 Update 调用，亦可供 EditMode 单测确定性推进）。
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (!IsPlaying || deltaTime <= 0f)
            {
                return;
            }

            if (_state == DialogueTypewriterState.Typing)
            {
                _typewriterAccumulator += deltaTime * Mathf.Max(1f, charactersPerSecond);
                int charsToReveal = Mathf.FloorToInt(_typewriterAccumulator);
                if (charsToReveal > 0)
                {
                    _typewriterAccumulator -= charsToReveal;
                    int nextRevealed = Mathf.Min(_totalVisibleCharacters, _revealedCharacters + charsToReveal);
                    if (nextRevealed != _revealedCharacters)
                    {
                        _revealedCharacters = nextRevealed;
                        ApplyVisibleBodyText(_revealedCharacters);
                    }

                    if (_revealedCharacters >= _totalVisibleCharacters)
                    {
                        TransitionToWaitingForAdvance();
                    }
                }

                return;
            }

            if (_state == DialogueTypewriterState.WaitingForAdvance)
            {
                _hintPulsePhase += deltaTime * 3.2f;
                if (continueHintText != null)
                {
                    Color c = continueHintText.color;
                    c.a = 0.65f + (0.35f * Mathf.Abs(Mathf.Sin(_hintPulsePhase)));
                    continueHintText.color = c;
                }

                if (_autoPlayEnabled)
                {
                    _autoPlayTimer += deltaTime;
                    if (_autoPlayTimer >= Mathf.Max(0.1f, autoAdvanceDelay))
                    {
                        _autoPlayTimer = 0f;
                        AdvanceOrComplete();
                    }
                }
            }
        }

        /// <inheritdoc />
        public void OnPointerClick(PointerEventData eventData)
        {
            if (!IsPlaying || eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            GameObject pressed = eventData.pointerPressRaycast.gameObject;
            if (IsDescendantOfControlButton(pressed))
            {
                return;
            }

            AdvanceOrComplete();
        }

        // ==================================================================
        // 静态叙事消费辅助（DialogueTreeModels / CharacterDialogueHooksDto / Faction）
        // ==================================================================

        /// <summary>
        /// 将 T48/T49 阵营标识格式化为中文展示名；未知非空标签保留原文。
        /// </summary>
        public static string FormatFactionDisplayName(string faction)
        {
            if (string.IsNullOrWhiteSpace(faction))
            {
                return string.Empty;
            }

            string key = faction.Trim();
            switch (key)
            {
                case "star_compass_accord":
                    return "星盘协议";
                case "oblivion_arbiter":
                    return "寂灭裁决";
                case "clockwork_overmind":
                    return "钟盘旧制";
                case "rift_remnants":
                    return "裂隙遗骸";
                case "star_track_neutrals":
                    return "星轨中立";
                default:
                    return key;
            }
        }

        /// <summary>
        /// 按阵营标识返回主题高亮色（青蓝/琥珀金/猩红/紫罗兰/翠绿）。
        /// </summary>
        public static Color ResolveFactionAccentColor(string faction)
        {
            if (string.IsNullOrWhiteSpace(faction))
            {
                return TacticalUiTheme.CyanGlow;
            }

            switch (faction.Trim())
            {
                case "oblivion_arbiter":
                    return TacticalUiTheme.AmberBright;
                case "clockwork_overmind":
                    return TacticalUiTheme.BossRed;
                case "rift_remnants":
                    return TacticalUiTheme.VioletGlow;
                case "star_track_neutrals":
                    return TacticalUiTheme.EmeraldGlow;
                default:
                    return TacticalUiTheme.CyanGlow;
            }
        }

        /// <summary>
        /// 从 <see cref="DialogueTreeDefinition"/> 抽取可顺序播放的对话条目列表：
        /// 沿 <c>NextNodeId</c> 顺序收集；当遇到含分支选项的节点时，按 <paramref name="includeChoiceNodeLine"/> 决定是否收录该节点导语后停止。
        /// </summary>
        public static IReadOnlyList<DialogueLineData> BuildLinesFromDialogueTree(
            DialogueTreeDefinition tree,
            string startNodeId = null,
            bool includeChoiceNodeLine = true,
            ICharacterDatabase characterDatabase = null)
        {
            if (tree == null)
            {
                return Array.Empty<DialogueLineData>();
            }

            string cursorId = string.IsNullOrWhiteSpace(startNodeId) ? tree.StartNodeId : startNodeId.Trim();
            if (string.IsNullOrEmpty(cursorId))
            {
                return Array.Empty<DialogueLineData>();
            }

            var lines = new List<DialogueLineData>(4);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ICharacterDatabase db = characterDatabase ?? CharacterDatabase.Default;

            while (!string.IsNullOrEmpty(cursorId) && visited.Add(cursorId))
            {
                if (!tree.TryGetNode(cursorId, out DialogueNodeDefinition node) || node == null)
                {
                    break;
                }

                bool hasChoices = node.Choices.Count > 0;
                if (hasChoices && !includeChoiceNodeLine)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(node.Text))
                {
                    lines.Add(DialogueLineData.FromDialogueNode(node, db));
                }

                if (hasChoices)
                {
                    break;
                }

                cursorId = node.NextNodeId;
            }

            return lines.Count == 0 ? Array.Empty<DialogueLineData>() : lines.AsReadOnly();
        }

        /// <summary>
        /// 从我方与敌方单位的 T48/T49/T53 <see cref="CharacterDialogueHooksDto"/> 中按优先级抽取短对话队列：
        /// 1) 优先命中精准触发 <c>specificTriggers</c>（匹配 <paramref name="timing"/> 且 targetId 命中对手/房间 ID）；
        /// 2) 不足 <paramref name="maxLines"/> 时按遭遇/开战/战后/共振时机补充常规台词；
        /// 若全部单位均无匹配对话钩子，返回空列表（调用方直接跳过，零阻塞）。
        /// </summary>
        public static IReadOnlyList<DialogueLineData> BuildLinesFromCharacterHooks(
            IReadOnlyList<string> playerUnitIds,
            IReadOnlyList<string> enemyUnitIds,
            DialogueHookTiming timing,
            string roomId = null,
            ICharacterDatabase characterDatabase = null,
            int maxLines = 2)
        {
            if (maxLines <= 0)
            {
                return Array.Empty<DialogueLineData>();
            }

            ICharacterDatabase db = characterDatabase ?? CharacterDatabase.Default;
            if (db == null)
            {
                return Array.Empty<DialogueLineData>();
            }

            List<CharacterDefinition> playerDefs = ResolveCharacterDefinitions(playerUnitIds, db);
            List<CharacterDefinition> enemyDefs = ResolveCharacterDefinitions(enemyUnitIds, db);
            if (playerDefs.Count == 0 && enemyDefs.Count == 0)
            {
                return Array.Empty<DialogueLineData>();
            }

            var playerIdSet = BuildUnitIdSet(playerDefs);
            var enemyIdSet = BuildUnitIdSet(enemyDefs);
            string normalizedRoomId = string.IsNullOrWhiteSpace(roomId) ? null : roomId.Trim();

            var lines = new List<DialogueLineData>(maxLines);
            var spokenUnits = new HashSet<string>(StringComparer.Ordinal);
            var addedTexts = new HashSet<string>(StringComparer.Ordinal);

            // 1. 精准触发（先敌方主脑/敌军，再我方角色，保证宿敌互动先抛出挑衅再由我方回应）
            CollectSpecificTriggerLines(enemyDefs, playerIdSet, normalizedRoomId, timing, maxLines, lines, spokenUnits, addedTexts);
            CollectSpecificTriggerLines(playerDefs, enemyIdSet, normalizedRoomId, timing, maxLines, lines, spokenUnits, addedTexts);

            if (lines.Count >= maxLines || timing == DialogueHookTiming.OnRoomEnter)
            {
                return lines.Count == 0 ? Array.Empty<DialogueLineData>() : lines.AsReadOnly();
            }

            // 2. 常规钩子回退（优先 Boss / 领衔敌军 + 领衔我方单位）
            bool hasEnemyLine = HasAnyUnitFromSet(spokenUnits, enemyIdSet);
            bool hasPlayerLine = HasAnyUnitFromSet(spokenUnits, playerIdSet);

            if (!hasEnemyLine && enemyDefs.Count > 0 && lines.Count < maxLines)
            {
                CharacterDefinition leadEnemy = FindPreferredSpeaker(enemyDefs, timing, spokenUnits, preferBoss: true);
                if (leadEnemy != null)
                {
                    TryAddGenericHookLine(leadEnemy, timing, lines, spokenUnits, addedTexts);
                }
            }

            if (!hasPlayerLine && playerDefs.Count > 0 && lines.Count < maxLines)
            {
                CharacterDefinition leadPlayer = FindPreferredSpeaker(playerDefs, timing, spokenUnits, preferBoss: false);
                if (leadPlayer != null)
                {
                    TryAddGenericHookLine(leadPlayer, timing, lines, spokenUnits, addedTexts);
                }
            }

            return lines.Count == 0 ? Array.Empty<DialogueLineData>() : lines.AsReadOnly();
        }

        /// <summary>
        /// 统计文本中可见字符数（跳过 TMP 富文本尖括号标签）。
        /// </summary>
        public static int CountVisibleCharacters(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int count = 0;
            bool inTag = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '<')
                {
                    inTag = true;
                    continue;
                }

                if (inTag)
                {
                    if (ch == '>')
                    {
                        inTag = false;
                    }

                    continue;
                }

                count++;
            }

            return count;
        }

        /// <summary>
        /// 截取前 <paramref name="visibleCount"/> 个可见字符（安全保留富文本标签并在需要时闭合常见标签，兼容 -nographics EditMode）。
        /// </summary>
        public static string SliceVisibleText(string text, int visibleCount)
        {
            if (string.IsNullOrEmpty(text) || visibleCount <= 0)
            {
                return string.Empty;
            }

            if (text.IndexOf('<') < 0)
            {
                return visibleCount >= text.Length ? text : text.Substring(0, visibleCount);
            }

            var sb = new StringBuilder(text.Length);
            var openTags = new Stack<string>(4);
            int revealed = 0;
            int i = 0;

            while (i < text.Length && revealed < visibleCount)
            {
                char ch = text[i];
                if (ch == '<')
                {
                    int closeIdx = text.IndexOf('>', i + 1);
                    if (closeIdx > i)
                    {
                        string tag = text.Substring(i, closeIdx - i + 1);
                        sb.Append(tag);
                        TrackRichTextTag(tag, openTags);
                        i = closeIdx + 1;
                        continue;
                    }
                }

                sb.Append(ch);
                revealed++;
                i++;
            }

            while (openTags.Count > 0)
            {
                sb.Append("</").Append(openTags.Pop()).Append('>');
            }

            return sb.ToString();
        }

        // ==================================================================
        // 内部状态机与渲染
        // ==================================================================

        private void BeginLineAt(int index)
        {
            _currentLineIndex = index;
            DialogueLineData line = _queue[index];

            _currentFullText = line.Text ?? string.Empty;
            _totalVisibleCharacters = CountVisibleCharacters(_currentFullText);
            _revealedCharacters = 0;
            _typewriterAccumulator = 0f;
            _autoPlayTimer = 0f;
            _hintPulsePhase = 0f;

            ApplySpeakerAndPortrait(line);

            if (_totalVisibleCharacters <= 0)
            {
                ApplyVisibleBodyText(0);
                TransitionToWaitingForAdvance();
            }
            else
            {
                _state = DialogueTypewriterState.Typing;
                ApplyVisibleBodyText(0);
                RefreshContinueHintText();
            }

            LineStarted?.Invoke(index, line);
        }

        private void CompleteCurrentLineImmediate()
        {
            _revealedCharacters = _totalVisibleCharacters;
            _typewriterAccumulator = 0f;
            ApplyVisibleBodyText(_totalVisibleCharacters);
            TransitionToWaitingForAdvance();
        }

        private void TransitionToWaitingForAdvance()
        {
            _state = DialogueTypewriterState.WaitingForAdvance;
            _autoPlayTimer = 0f;
            _hintPulsePhase = 0f;
            RefreshContinueHintText();
        }

        private void FinishSequenceAndInvokeCallback()
        {
            Action callback = _onComplete;
            ResetInternalState();
            ResolveRoot().SetActive(false);

            SequenceCompleted?.Invoke();
            callback?.Invoke();
        }

        private void ResetInternalState()
        {
            _queue.Clear();
            _onComplete = null;
            _currentLineIndex = -1;
            _currentFullText = string.Empty;
            _totalVisibleCharacters = 0;
            _revealedCharacters = 0;
            _typewriterAccumulator = 0f;
            _autoPlayTimer = 0f;
            _hintPulsePhase = 0f;
            _state = DialogueTypewriterState.Idle;
            if (bodyText != null)
            {
                bodyText.text = string.Empty;
            }
        }

        private void ApplyVisibleBodyText(int visibleCount)
        {
            if (bodyText == null)
            {
                return;
            }

            bodyText.text = visibleCount >= _totalVisibleCharacters
                ? _currentFullText
                : SliceVisibleText(_currentFullText, visibleCount);
        }

        private void ApplySpeakerAndPortrait(DialogueLineData line)
        {
            string resolvedName = line.SpeakerName;
            string resolvedFaction = line.Faction;

            if (!string.IsNullOrWhiteSpace(line.SpeakerId))
            {
                ICharacterDatabase db = CharacterDatabase.Default;
                if (db != null && db.Contains(line.SpeakerId))
                {
                    CharacterDefinition def = db.GetById(line.SpeakerId);
                    if (def != null)
                    {
                        if (string.IsNullOrWhiteSpace(resolvedName))
                        {
                            resolvedName = def.DisplayName;
                        }

                        if (string.IsNullOrWhiteSpace(resolvedFaction))
                        {
                            resolvedFaction = def.Faction;
                        }
                    }
                }
            }

            string finalSpeakerName = string.IsNullOrWhiteSpace(resolvedName)
                ? DefaultNarratorSpeakerName
                : resolvedName.Trim();

            Color accentColor = ResolveFactionAccentColor(resolvedFaction);

            if (nameplateRoot != null)
            {
                nameplateRoot.SetActive(true);
            }

            if (speakerNameText != null)
            {
                speakerNameText.text = finalSpeakerName;
            }

            if (nameplateAccentBar != null)
            {
                nameplateAccentBar.color = accentColor;
            }

            if (topAccentStripe != null)
            {
                topAccentStripe.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.85f);
            }

            if (_nameplateOutline != null)
            {
                _nameplateOutline.effectColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.72f);
            }

            if (_dialogueBarOutline != null)
            {
                _dialogueBarOutline.effectColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.55f);
            }

            string factionDisplay = FormatFactionDisplayName(resolvedFaction);
            bool hasFaction = !string.IsNullOrEmpty(factionDisplay);
            if (factionTagRoot != null)
            {
                factionTagRoot.SetActive(hasFaction);
            }

            if (factionTagText != null)
            {
                factionTagText.text = hasFaction ? $"[{factionDisplay}]" : string.Empty;
                factionTagText.color = accentColor;
            }

            if (factionTagBackground != null)
            {
                factionTagBackground.color = new Color(accentColor.r * 0.22f, accentColor.g * 0.22f, accentColor.b * 0.22f, 0.92f);
            }

            Sprite portraitSprite = ResolvePortraitSprite(line);
            bool hasPortrait = portraitSprite != null;

            if (portraitImage != null)
            {
                portraitImage.sprite = portraitSprite;
                portraitImage.color = Color.white;
                portraitImage.preserveAspect = true;
                portraitImage.gameObject.SetActive(hasPortrait);
            }

            if (placeholderIconRoot != null)
            {
                placeholderIconRoot.SetActive(!hasPortrait);
                if (!hasPortrait && placeholderCaptionText != null)
                {
                    placeholderCaptionText.text = string.IsNullOrWhiteSpace(line.SpeakerName)
                        ? PlaceholderCaptionLabel
                        : finalSpeakerName;
                }
            }
        }

        private Sprite ResolvePortraitSprite(DialogueLineData line)
        {
            if (line == null)
            {
                return null;
            }

            if (line.PortraitOverride != null)
            {
                return line.PortraitOverride;
            }

            if (string.IsNullOrWhiteSpace(line.SpeakerId))
            {
                return null;
            }

            string speakerId = line.SpeakerId.Trim();
            if (portraitCatalog != null)
            {
                if (portraitCatalog.TryGetPortrait(speakerId, out Sprite fromCatalog) && fromCatalog != null)
                {
                    return fromCatalog;
                }

                if (portraitCatalog.TryGetAvatar(speakerId, out Sprite avatarFromCatalog) && avatarFromCatalog != null)
                {
                    return avatarFromCatalog;
                }

                return null;
            }

            return CharacterPortraitLibrary.LoadPortrait(speakerId);
        }

        private void RefreshContinueHintText()
        {
            if (continueHintText == null)
            {
                return;
            }

            if (_state == DialogueTypewriterState.Typing)
            {
                continueHintText.text = TypingPromptText;
                continueHintText.color = TacticalUiTheme.TextMuted;
                return;
            }

            if (_state == DialogueTypewriterState.WaitingForAdvance)
            {
                bool isLast = _currentLineIndex >= _queue.Count - 1;
                if (_autoPlayEnabled)
                {
                    continueHintText.text = AutoPlayWaitingPromptText;
                    continueHintText.color = TacticalUiTheme.CyanGlow;
                }
                else
                {
                    continueHintText.text = isLast ? FinalContinuePromptText : ContinuePromptText;
                    continueHintText.color = TacticalUiTheme.AmberBright;
                }

                return;
            }

            continueHintText.text = string.Empty;
        }

        private void RefreshAutoPlayVisuals()
        {
            if (autoPlayButtonLabel != null)
            {
                autoPlayButtonLabel.text = _autoPlayEnabled ? AutoPlayOnLabel : AutoPlayOffLabel;
                autoPlayButtonLabel.color = _autoPlayEnabled ? TacticalUiTheme.AmberBright : TacticalUiTheme.TextPrimary;
            }

            if (_autoPlayButtonBg != null)
            {
                _autoPlayButtonBg.color = _autoPlayEnabled
                    ? TacticalUiTheme.AmberFill
                    : TacticalUiTheme.SecondaryButtonBg;
            }

            if (_autoPlayButtonOutline != null)
            {
                _autoPlayButtonOutline.effectColor = _autoPlayEnabled
                    ? TacticalUiTheme.AmberGlow
                    : TacticalUiTheme.SlateBorder;
            }
        }

        private void HandleSkipClicked()
        {
            Skip();
        }

        private void HandleAutoPlayClicked()
        {
            ToggleAutoPlay();
        }

        private bool IsDescendantOfControlButton(GameObject candidate)
        {
            if (candidate == null)
            {
                return false;
            }

            Transform t = candidate.transform;
            if (skipButton != null && (t == skipButton.transform || t.IsChildOf(skipButton.transform)))
            {
                return true;
            }

            if (autoPlayButton != null && (t == autoPlayButton.transform || t.IsChildOf(autoPlayButton.transform)))
            {
                return true;
            }

            return false;
        }

        private GameObject ResolveRoot()
        {
            return panelRoot != null ? panelRoot : gameObject;
        }

        // ==================================================================
        // 键盘快捷键轮询（反射优先读取 InputSystem，回退旧 Input，零 Unity.InputSystem 程序集引用）
        // ==================================================================

        private static bool PollAdvanceShortcutPressed()
        {
            if (!_keyboardReflectionResolved)
            {
                _keyboardReflectionResolved = true;
                Type keyboardType = Type.GetType("UnityEngine.InputSystem.Keyboard, Unity.InputSystem");
                if (keyboardType != null)
                {
                    _inputSystemKeyboardCurrentProperty = keyboardType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    _inputSystemSpaceKeyProperty = keyboardType.GetProperty("spaceKey", BindingFlags.Public | BindingFlags.Instance);
                    _inputSystemEnterKeyProperty = keyboardType.GetProperty("enterKey", BindingFlags.Public | BindingFlags.Instance);
                    _inputSystemNumpadEnterKeyProperty = keyboardType.GetProperty("numpadEnterKey", BindingFlags.Public | BindingFlags.Instance);
                    if (_inputSystemSpaceKeyProperty != null)
                    {
                        _inputSystemWasPressedThisFrameProperty = _inputSystemSpaceKeyProperty.PropertyType.GetProperty(
                            "wasPressedThisFrame",
                            BindingFlags.Public | BindingFlags.Instance);
                    }
                }
            }

            if (_inputSystemKeyboardCurrentProperty != null && _inputSystemWasPressedThisFrameProperty != null)
            {
                try
                {
                    object keyboard = _inputSystemKeyboardCurrentProperty.GetValue(null, null);
                    if (keyboard != null)
                    {
                        if (ReadKeyControlPressed(keyboard, _inputSystemSpaceKeyProperty)
                            || ReadKeyControlPressed(keyboard, _inputSystemEnterKeyProperty)
                            || ReadKeyControlPressed(keyboard, _inputSystemNumpadEnterKeyProperty))
                        {
                            return true;
                        }

                        return false;
                    }
                }
                catch (Exception)
                {
                    // Fall through to legacy Input fallback.
                }
            }

            try
            {
                return Input.GetKeyDown(KeyCode.Space)
                    || Input.GetKeyDown(KeyCode.Return)
                    || Input.GetKeyDown(KeyCode.KeypadEnter);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static bool ReadKeyControlPressed(object keyboard, PropertyInfo keyProperty)
        {
            if (keyboard == null || keyProperty == null || _inputSystemWasPressedThisFrameProperty == null)
            {
                return false;
            }

            object keyControl = keyProperty.GetValue(keyboard, null);
            if (keyControl == null)
            {
                return false;
            }

            object pressed = _inputSystemWasPressedThisFrameProperty.GetValue(keyControl, null);
            return pressed is bool flag && flag;
        }

        // ==================================================================
        // 程序化默认布局（经典底部立绘对话框，1920x1200 深海蓝黑 + 青蓝/琥珀金）
        // ==================================================================

        private void EnsureDefaultLayout()
        {
            GameObject rootObj = ResolveRoot();
            RectTransform rootRect = rootObj.GetComponent<RectTransform>();
            if (rootRect == null)
            {
                rootRect = rootObj.AddComponent<RectTransform>();
            }

            if (rootRect.parent != null)
            {
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
                rootRect.localScale = Vector3.one;
            }
            else
            {
                rootRect.anchorMin = new Vector2(0.5f, 0.5f);
                rootRect.anchorMax = new Vector2(0.5f, 0.5f);
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.anchoredPosition = Vector2.zero;
                rootRect.sizeDelta = new Vector2(TacticalUiTheme.ReferenceWidth, TacticalUiTheme.ReferenceHeight);
                rootRect.localScale = Vector3.one;
            }

            if (backdropImage == null)
            {
                backdropImage = rootObj.GetComponent<Image>();
                if (backdropImage == null)
                {
                    backdropImage = rootObj.AddComponent<Image>();
                }

                backdropImage.color = new Color(0.012f, 0.024f, 0.055f, 0.36f);
                backdropImage.raycastTarget = true;
            }

            // 1. 底部半透明横条容器
            if (dialogueBarRect == null)
            {
                Image barPanel = TacticalUiTheme.CreatePanel(
                    "DialogueBar",
                    rootObj.transform,
                    new Color(0.027f, 0.055f, 0.114f, 0.93f),
                    TacticalUiTheme.CyanSoft,
                    borderThickness: 2f,
                    raycastTarget: true);
                dialogueBarBackground = barPanel;
                dialogueBarRect = barPanel.rectTransform;
                dialogueBarRect.anchorMin = new Vector2(0f, 0f);
                dialogueBarRect.anchorMax = new Vector2(1f, 0f);
                dialogueBarRect.pivot = new Vector2(0.5f, 0f);
                dialogueBarRect.anchoredPosition = new Vector2(0f, 28f);
                dialogueBarRect.sizeDelta = new Vector2(-120f, 250f);
            }
            else if (dialogueBarBackground == null)
            {
                dialogueBarBackground = dialogueBarRect.GetComponent<Image>();
            }

            // 顶部高亮细条
            if (topAccentStripe == null)
            {
                var stripeGo = new GameObject("TopAccentStripe", typeof(RectTransform), typeof(Image));
                stripeGo.transform.SetParent(dialogueBarRect, false);
                RectTransform sRect = stripeGo.GetComponent<RectTransform>();
                sRect.anchorMin = new Vector2(0f, 1f);
                sRect.anchorMax = new Vector2(1f, 1f);
                sRect.pivot = new Vector2(0.5f, 1f);
                sRect.anchoredPosition = Vector2.zero;
                sRect.sizeDelta = new Vector2(0f, 3f);
                topAccentStripe = stripeGo.GetComponent<Image>();
                topAccentStripe.color = TacticalUiTheme.CyanGlow;
                topAccentStripe.raycastTarget = false;
            }

            // 2. 左侧跨框立绘位（立绘顶部超出对话框上沿，呈现经典跨框立绘层次）
            if (portraitContainerRect == null)
            {
                var containerGo = new GameObject("PortraitAnchor", typeof(RectTransform));
                containerGo.transform.SetParent(dialogueBarRect, false);
                portraitContainerRect = containerGo.GetComponent<RectTransform>();
                portraitContainerRect.anchorMin = new Vector2(0f, 0f);
                portraitContainerRect.anchorMax = new Vector2(0f, 0f);
                portraitContainerRect.pivot = new Vector2(0.5f, 0f);
                portraitContainerRect.anchoredPosition = new Vector2(210f, 0f);
                portraitContainerRect.sizeDelta = new Vector2(360f, 480f);
            }

            if (portraitImage == null)
            {
                var portraitGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
                portraitGo.transform.SetParent(portraitContainerRect, false);
                RectTransform pRect = portraitGo.GetComponent<RectTransform>();
                pRect.anchorMin = Vector2.zero;
                pRect.anchorMax = Vector2.one;
                pRect.offsetMin = Vector2.zero;
                pRect.offsetMax = Vector2.zero;
                portraitImage = portraitGo.GetComponent<Image>();
                portraitImage.preserveAspect = true;
                portraitImage.raycastTarget = false;
                portraitGo.SetActive(false);
            }

            // 无立绘降级：旁白/终端占位图标面板（收束在对话框左侧内部，避免突兀空白框）
            if (placeholderIconRoot == null)
            {
                Image placeholderPanel = TacticalUiTheme.CreatePanel(
                    "PlaceholderTerminalIcon",
                    portraitContainerRect,
                    TacticalUiTheme.InsetBg,
                    TacticalUiTheme.CyanSoft,
                    borderThickness: 1.5f,
                    raycastTarget: false);
                placeholderIconRoot = placeholderPanel.gameObject;
                RectTransform phRect = placeholderPanel.rectTransform;
                phRect.anchorMin = new Vector2(0.5f, 0f);
                phRect.anchorMax = new Vector2(0.5f, 0f);
                phRect.pivot = new Vector2(0.5f, 0f);
                phRect.anchoredPosition = new Vector2(0f, 26f);
                phRect.sizeDelta = new Vector2(196f, 196f);

                var emblemGo = new GameObject("TerminalEmblem", typeof(RectTransform), typeof(Image));
                emblemGo.transform.SetParent(placeholderIconRoot.transform, false);
                RectTransform eRect = emblemGo.GetComponent<RectTransform>();
                eRect.anchorMin = new Vector2(0.5f, 0.5f);
                eRect.anchorMax = new Vector2(0.5f, 0.5f);
                eRect.pivot = new Vector2(0.5f, 0.5f);
                eRect.anchoredPosition = new Vector2(0f, 18f);
                eRect.sizeDelta = new Vector2(86f, 86f);
                placeholderIconImage = emblemGo.GetComponent<Image>();
                placeholderIconImage.sprite = GetOrCreateTerminalSprite();
                placeholderIconImage.color = TacticalUiTheme.CyanGlow;
                placeholderIconImage.raycastTarget = false;

                placeholderCodeText = TacticalUiTheme.CreateText(
                    "TerminalCodeText",
                    placeholderIconRoot.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.AmberBright,
                    TextAlignmentOptions.Center,
                    richText: false,
                    wrap: false);
                RectTransform codeRect = placeholderCodeText.rectTransform;
                codeRect.anchorMin = new Vector2(0f, 0f);
                codeRect.anchorMax = new Vector2(1f, 0f);
                codeRect.pivot = new Vector2(0.5f, 0f);
                codeRect.anchoredPosition = new Vector2(0f, 40f);
                codeRect.sizeDelta = new Vector2(-16f, 24f);
                placeholderCodeText.text = PlaceholderCodeLabel;

                placeholderCaptionText = TacticalUiTheme.CreateText(
                    "TerminalCaptionText",
                    placeholderIconRoot.transform,
                    fontSourceText,
                    15f,
                    TacticalUiTheme.TextSecondary,
                    TextAlignmentOptions.Center,
                    richText: false,
                    wrap: false);
                RectTransform capRect = placeholderCaptionText.rectTransform;
                capRect.anchorMin = new Vector2(0f, 0f);
                capRect.anchorMax = new Vector2(1f, 0f);
                capRect.pivot = new Vector2(0.5f, 0f);
                capRect.anchoredPosition = new Vector2(0f, 14f);
                capRect.sizeDelta = new Vector2(-16f, 22f);
                placeholderCaptionText.overflowMode = TextOverflowModes.Ellipsis;
                placeholderCaptionText.text = PlaceholderCaptionLabel;
            }

            // 3. 左上角说话人名牌（跨对话框上沿，内含角色名 + 可选阵营标签）
            if (nameplateRoot == null)
            {
                Image nameplateBg = TacticalUiTheme.CreatePanel(
                    "SpeakerNameplate",
                    dialogueBarRect,
                    new Color(0.039f, 0.082f, 0.165f, 0.98f),
                    TacticalUiTheme.CyanGlow,
                    borderThickness: 1.5f,
                    raycastTarget: false);
                nameplateRoot = nameplateBg.gameObject;
                RectTransform nRect = nameplateBg.rectTransform;
                nRect.anchorMin = new Vector2(0f, 1f);
                nRect.anchorMax = new Vector2(0f, 1f);
                nRect.pivot = new Vector2(0f, 0.5f);
                nRect.anchoredPosition = new Vector2(412f, 2f);
                nRect.sizeDelta = new Vector2(540f, 52f);

                var accentGo = new GameObject("NameplateAccentBar", typeof(RectTransform), typeof(Image));
                accentGo.transform.SetParent(nameplateRoot.transform, false);
                RectTransform aRect = accentGo.GetComponent<RectTransform>();
                aRect.anchorMin = new Vector2(0f, 0f);
                aRect.anchorMax = new Vector2(0f, 1f);
                aRect.pivot = new Vector2(0f, 0.5f);
                aRect.anchoredPosition = Vector2.zero;
                aRect.sizeDelta = new Vector2(6f, 0f);
                nameplateAccentBar = accentGo.GetComponent<Image>();
                nameplateAccentBar.color = TacticalUiTheme.CyanGlow;
                nameplateAccentBar.raycastTarget = false;

                var contentGo = new GameObject("NameplateContent", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                contentGo.transform.SetParent(nameplateRoot.transform, false);
                RectTransform cRect = contentGo.GetComponent<RectTransform>();
                cRect.anchorMin = Vector2.zero;
                cRect.anchorMax = Vector2.one;
                cRect.offsetMin = new Vector2(18f, 4f);
                cRect.offsetMax = new Vector2(-14f, -4f);

                HorizontalLayoutGroup layout = contentGo.GetComponent<HorizontalLayoutGroup>();
                layout.childAlignment = TextAnchor.MiddleLeft;
                layout.spacing = 12f;
                layout.childControlWidth = true;
                layout.childControlHeight = true;
                layout.childForceExpandWidth = false;
                layout.childForceExpandHeight = false;

                speakerNameText = TacticalUiTheme.CreateText(
                    "SpeakerNameText",
                    contentGo.transform,
                    fontSourceText,
                    26f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.Left,
                    richText: false,
                    wrap: false);
                speakerNameText.overflowMode = TextOverflowModes.Ellipsis;
                LayoutElement nameLayout = speakerNameText.gameObject.AddComponent<LayoutElement>();
                nameLayout.preferredHeight = 40f;
                nameLayout.flexibleWidth = 1f;
                speakerNameText.text = DefaultNarratorSpeakerName;

                Image factionBg = TacticalUiTheme.CreatePanel(
                    "FactionTagBadge",
                    contentGo.transform,
                    TacticalUiTheme.CyanFill,
                    TacticalUiTheme.CyanSoft,
                    borderThickness: 1f,
                    raycastTarget: false);
                factionTagRoot = factionBg.gameObject;
                factionTagBackground = factionBg;
                LayoutElement tagLayout = factionTagRoot.AddComponent<LayoutElement>();
                tagLayout.minWidth = 110f;
                tagLayout.preferredWidth = 148f;
                tagLayout.preferredHeight = 32f;

                factionTagText = TacticalUiTheme.CreateText(
                    "FactionTagText",
                    factionTagRoot.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.CyanGlow,
                    TextAlignmentOptions.Center,
                    richText: false,
                    wrap: false);
                RectTransform ftRect = factionTagText.rectTransform;
                ftRect.anchorMin = Vector2.zero;
                ftRect.anchorMax = Vector2.one;
                ftRect.offsetMin = new Vector2(8f, 2f);
                ftRect.offsetMax = new Vector2(-8f, -2f);
                factionTagText.overflowMode = TextOverflowModes.Ellipsis;
                factionTagRoot.SetActive(false);
            }

            // 4. 对话正文文本区
            if (bodyText == null)
            {
                bodyText = TacticalUiTheme.CreateText(
                    "DialogueBodyText",
                    dialogueBarRect,
                    fontSourceText,
                    26f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.TopLeft,
                    richText: true,
                    wrap: true);
                RectTransform bRect = bodyText.rectTransform;
                bRect.anchorMin = new Vector2(0f, 0f);
                bRect.anchorMax = new Vector2(1f, 1f);
                bRect.offsetMin = new Vector2(416f, 52f);
                bRect.offsetMax = new Vector2(-42f, -58f);
                bodyText.lineSpacing = 8f;
                bodyText.text = string.Empty;
            }

            // 5. 右上角控制按钮组（自动播放 / 跳过）
            if (autoPlayButton == null || skipButton == null)
            {
                var controlsGo = new GameObject("ControlsGroup", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                controlsGo.transform.SetParent(dialogueBarRect, false);
                RectTransform ctrlRect = controlsGo.GetComponent<RectTransform>();
                ctrlRect.anchorMin = new Vector2(1f, 1f);
                ctrlRect.anchorMax = new Vector2(1f, 1f);
                ctrlRect.pivot = new Vector2(1f, 1f);
                ctrlRect.anchoredPosition = new Vector2(-28f, -12f);
                ctrlRect.sizeDelta = new Vector2(264f, 40f);

                HorizontalLayoutGroup ctrlLayout = controlsGo.GetComponent<HorizontalLayoutGroup>();
                ctrlLayout.childAlignment = TextAnchor.MiddleRight;
                ctrlLayout.spacing = 12f;
                ctrlLayout.childControlWidth = false;
                ctrlLayout.childControlHeight = false;
                ctrlLayout.childForceExpandWidth = false;
                ctrlLayout.childForceExpandHeight = false;

                if (autoPlayButton == null)
                {
                    autoPlayButton = TacticalUiTheme.CreateStyledButton(
                        "Btn_AutoPlay",
                        controlsGo.transform,
                        fontSourceText,
                        AutoPlayOffLabel,
                        17f,
                        TacticalUiTheme.SecondaryButtonBg,
                        TacticalUiTheme.SlateBorder,
                        new Vector2(132f, 38f),
                        out TextMeshProUGUI autoLabel,
                        borderThickness: 1.5f);
                    autoPlayButtonLabel = autoLabel;
                }

                if (skipButton == null)
                {
                    skipButton = TacticalUiTheme.CreateStyledButton(
                        "Btn_SkipDialogue",
                        controlsGo.transform,
                        fontSourceText,
                        SkipButtonLabel,
                        17f,
                        TacticalUiTheme.SecondaryButtonBg,
                        TacticalUiTheme.SlateBorder,
                        new Vector2(114f, 38f),
                        out _,
                        borderThickness: 1.5f);
                }
            }

            // 6. 右下角推进提示（严格使用 ASCII '>' / 中文“继续”，禁用 U+25B6）
            if (continueHintText == null)
            {
                continueHintText = TacticalUiTheme.CreateText(
                    "ContinueHintText",
                    dialogueBarRect,
                    fontSourceText,
                    19f,
                    TacticalUiTheme.AmberBright,
                    TextAlignmentOptions.Right,
                    richText: false,
                    wrap: false);
                RectTransform hRect = continueHintText.rectTransform;
                hRect.anchorMin = new Vector2(1f, 0f);
                hRect.anchorMax = new Vector2(1f, 0f);
                hRect.pivot = new Vector2(1f, 0f);
                hRect.anchoredPosition = new Vector2(-34f, 14f);
                hRect.sizeDelta = new Vector2(240f, 32f);
                continueHintText.text = ContinuePromptText;
            }
        }

        private static Sprite GetOrCreateTerminalSprite()
        {
            if (_cachedTerminalSprite != null)
            {
                return _cachedTerminalSprite;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "DialogueTerminalIcon_64",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[size * size];
            Color clear = new Color(0f, 0f, 0f, 0f);
            Color solid = Color.white;
            Color dim = new Color(1f, 1f, 1f, 0.35f);

            int center = size / 2;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color c = clear;
                    int dx = Mathf.Abs(x - center);
                    int dy = Mathf.Abs(y - center);
                    int manhattan = dx + dy;

                    // 外框四角括号 + 菱形星盘核心
                    bool outerBox = (dx == 26 && dy >= 14 && dy <= 26)
                        || (dy == 26 && dx >= 14 && dx <= 26)
                        || (dx == 25 && dy >= 14 && dy <= 25)
                        || (dy == 25 && dx >= 14 && dx <= 25);
                    bool diamond = manhattan == 16 || manhattan == 17;
                    bool innerCross = (dx <= 1 && dy <= 9) || (dy <= 1 && dx <= 9);
                    bool innerDot = dx <= 3 && dy <= 3;

                    if (outerBox || diamond || innerDot)
                    {
                        c = solid;
                    }
                    else if (innerCross)
                    {
                        c = dim;
                    }

                    pixels[(y * size) + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedTerminalTexture = tex;
            _cachedTerminalSprite = Sprite.Create(
                _cachedTerminalTexture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f);
            _cachedTerminalSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedTerminalSprite;
        }

        // ==================================================================
        // 角色钩子解析私有辅助
        // ==================================================================

        private static List<CharacterDefinition> ResolveCharacterDefinitions(
            IReadOnlyList<string> unitIds,
            ICharacterDatabase db)
        {
            var result = new List<CharacterDefinition>();
            if (unitIds == null || unitIds.Count == 0 || db == null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < unitIds.Count; i++)
            {
                string rawId = unitIds[i];
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    continue;
                }

                string trimmed = rawId.Trim();
                if (!seen.Add(trimmed) || !db.Contains(trimmed))
                {
                    continue;
                }

                CharacterDefinition def = db.GetById(trimmed);
                if (def != null)
                {
                    result.Add(def);
                }
            }

            return result;
        }

        private static HashSet<string> BuildUnitIdSet(List<CharacterDefinition> defs)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                set.Add(defs[i].UnitId);
            }

            return set;
        }

        private static void CollectSpecificTriggerLines(
            List<CharacterDefinition> speakers,
            HashSet<string> opposingUnitIds,
            string roomId,
            DialogueHookTiming timing,
            int maxLines,
            List<DialogueLineData> output,
            HashSet<string> spokenUnits,
            HashSet<string> addedTexts)
        {
            for (int i = 0; i < speakers.Count && output.Count < maxLines; i++)
            {
                CharacterDefinition speaker = speakers[i];
                CharacterDialogueHooksDto hooks = speaker.DialogueHooks;
                if (hooks == null || hooks.SpecificTriggers.Count == 0 || spokenUnits.Contains(speaker.UnitId))
                {
                    continue;
                }

                for (int t = 0; t < hooks.SpecificTriggers.Count; t++)
                {
                    DialogueSpecificTriggerDto trigger = hooks.SpecificTriggers[t];
                    if (trigger == null || !DoesTriggerTimingMatch(trigger.Timing, timing))
                    {
                        continue;
                    }

                    bool targetMatched = (!string.IsNullOrEmpty(roomId) && StringComparer.Ordinal.Equals(trigger.TargetId, roomId))
                        || opposingUnitIds.Contains(trigger.TargetId);
                    if (!targetMatched)
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(trigger.Line) && addedTexts.Add(trigger.Line))
                    {
                        output.Add(DialogueLineData.FromCharacter(speaker, trigger.Line));
                        spokenUnits.Add(speaker.UnitId);
                        break;
                    }
                }
            }
        }

        private static bool DoesTriggerTimingMatch(string rawTiming, DialogueHookTiming expected)
        {
            if (string.IsNullOrWhiteSpace(rawTiming))
            {
                return false;
            }

            string normalized = rawTiming.Trim();
            switch (expected)
            {
                case DialogueHookTiming.OnEncounter:
                    return string.Equals(normalized, "OnEncounter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(normalized, "OnRoomEnter", StringComparison.OrdinalIgnoreCase);
                case DialogueHookTiming.OnBattleStart:
                    return string.Equals(normalized, "OnBattleStart", StringComparison.OrdinalIgnoreCase);
                case DialogueHookTiming.OnPostBattle:
                    return string.Equals(normalized, "OnPostBattle", StringComparison.OrdinalIgnoreCase);
                case DialogueHookTiming.OnResonance:
                    return string.Equals(normalized, "OnResonance", StringComparison.OrdinalIgnoreCase);
                case DialogueHookTiming.OnRoomEnter:
                    return string.Equals(normalized, "OnRoomEnter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(normalized, "OnEncounter", StringComparison.OrdinalIgnoreCase);
                default:
                    return false;
            }
        }

        private static CharacterDefinition FindPreferredSpeaker(
            List<CharacterDefinition> candidates,
            DialogueHookTiming timing,
            HashSet<string> spokenUnits,
            bool preferBoss)
        {
            CharacterDefinition fallback = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                CharacterDefinition candidate = candidates[i];
                if (spokenUnits.Contains(candidate.UnitId))
                {
                    continue;
                }

                IReadOnlyList<string> pool = GetGenericHookLines(candidate.DialogueHooks, timing);
                if (pool == null || pool.Count == 0)
                {
                    continue;
                }

                if (preferBoss && candidate.UnitId.StartsWith("BOSS_", StringComparison.Ordinal))
                {
                    return candidate;
                }

                if (fallback == null)
                {
                    fallback = candidate;
                }
            }

            return fallback;
        }

        private static void TryAddGenericHookLine(
            CharacterDefinition speaker,
            DialogueHookTiming timing,
            List<DialogueLineData> output,
            HashSet<string> spokenUnits,
            HashSet<string> addedTexts)
        {
            IReadOnlyList<string> pool = GetGenericHookLines(speaker.DialogueHooks, timing);
            if (pool == null || pool.Count == 0)
            {
                return;
            }

            for (int i = 0; i < pool.Count; i++)
            {
                string text = pool[i];
                if (!string.IsNullOrWhiteSpace(text) && addedTexts.Add(text))
                {
                    output.Add(DialogueLineData.FromCharacter(speaker, text));
                    spokenUnits.Add(speaker.UnitId);
                    return;
                }
            }
        }

        private static IReadOnlyList<string> GetGenericHookLines(
            CharacterDialogueHooksDto hooks,
            DialogueHookTiming timing)
        {
            if (hooks == null || hooks.IsEmpty)
            {
                return Array.Empty<string>();
            }

            switch (timing)
            {
                case DialogueHookTiming.OnEncounter:
                    return hooks.OnEncounter;
                case DialogueHookTiming.OnBattleStart:
                    return hooks.OnBattleStart;
                case DialogueHookTiming.OnPostBattle:
                    return hooks.OnPostBattle;
                case DialogueHookTiming.OnResonance:
                    return hooks.OnResonance;
                default:
                    return Array.Empty<string>();
            }
        }

        private static bool HasAnyUnitFromSet(HashSet<string> spokenUnits, HashSet<string> targetSet)
        {
            foreach (string id in spokenUnits)
            {
                if (targetSet.Contains(id))
                {
                    return true;
                }
            }

            return false;
        }

        private static void TrackRichTextTag(string tag, Stack<string> openTags)
        {
            if (string.IsNullOrEmpty(tag) || tag.Length < 3 || tag[0] != '<' || tag[tag.Length - 1] != '>')
            {
                return;
            }

            string inner = tag.Substring(1, tag.Length - 2).Trim();
            if (string.IsNullOrEmpty(inner) || inner.EndsWith("/", StringComparison.Ordinal))
            {
                return;
            }

            if (inner[0] == '/')
            {
                if (openTags.Count > 0)
                {
                    openTags.Pop();
                }

                return;
            }

            int eqIdx = inner.IndexOf('=');
            int spaceIdx = inner.IndexOf(' ');
            int endIdx = inner.Length;
            if (eqIdx > 0 && eqIdx < endIdx)
            {
                endIdx = eqIdx;
            }

            if (spaceIdx > 0 && spaceIdx < endIdx)
            {
                endIdx = spaceIdx;
            }

            string tagName = inner.Substring(0, endIdx).Trim();
            if (!string.IsNullOrEmpty(tagName)
                && !string.Equals(tagName, "br", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tagName, "sprite", StringComparison.OrdinalIgnoreCase))
            {
                openTags.Push(tagName);
            }
        }
    }
}
