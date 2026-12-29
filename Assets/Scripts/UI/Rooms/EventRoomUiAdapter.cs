using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;

namespace StarGrid.UI.Rooms
{
    /// <summary>事件选项只读展示项（统一抹平 DialogueTree 分支与传统 EventChoiceDefinition 差异，含 T49 条件解锁状态）。</summary>
    public sealed class EventChoiceViewItem
    {
        public string ChoiceId { get; }
        public string Label { get; }
        public string RequirementTag { get; }
        public IReadOnlyList<string> ConditionTags { get; }
        public bool IsConditional => !string.IsNullOrEmpty(RequirementTag) || ConditionTags.Count > 0;
        public bool IsUnlocked { get; }
        public string LockReason { get; }

        public EventChoiceViewItem(
            string choiceId,
            string label,
            string requirementTag = null,
            IReadOnlyList<string> conditionTags = null,
            bool isUnlocked = true,
            string lockReason = null)
        {
            ChoiceId = choiceId ?? string.Empty;
            Label = label ?? string.Empty;
            RequirementTag = string.IsNullOrWhiteSpace(requirementTag) ? null : requirementTag.Trim();
            ConditionTags = conditionTags ?? Array.Empty<string>();
            IsUnlocked = isUnlocked;
            LockReason = string.IsNullOrWhiteSpace(lockReason) ? string.Empty : lockReason.Trim();
        }
    }

    /// <summary>事件选项提交后的结算结果快照（供 EventPageView.ShowOutcomeSequence、DialogueBoxView 与宿主重定向使用）。</summary>
    public sealed class EventRoomResolution
    {
        public string ChoiceId { get; }
        public IReadOnlyList<string> ResultLines { get; }
        public IReadOnlyList<DialogueNodeDefinition> ResultNodes { get; }
        public IReadOnlyList<EventOutcomeDefinition> Outcomes { get; }
        public string RedirectTargetRoomId { get; }
        public bool HasRedirect => !string.IsNullOrEmpty(RedirectTargetRoomId);
        public bool HasFollowUpChoices { get; }
        public string RewardBanner { get; }
        public RoomOutcome RoomOutcome { get; }

        public EventRoomResolution(
            string choiceId,
            IReadOnlyList<string> resultLines,
            IReadOnlyList<EventOutcomeDefinition> outcomes,
            string redirectTargetRoomId,
            string rewardBanner,
            RoomOutcome roomOutcome,
            IReadOnlyList<DialogueNodeDefinition> resultNodes = null,
            bool hasFollowUpChoices = false)
        {
            ChoiceId = choiceId ?? string.Empty;
            ResultLines = resultLines ?? Array.Empty<string>();
            ResultNodes = resultNodes ?? Array.Empty<DialogueNodeDefinition>();
            Outcomes = outcomes ?? Array.Empty<EventOutcomeDefinition>();
            RedirectTargetRoomId = string.IsNullOrWhiteSpace(redirectTargetRoomId) ? null : redirectTargetRoomId.Trim();
            HasFollowUpChoices = hasFollowUpChoices;
            RewardBanner = rewardBanner ?? string.Empty;
            RoomOutcome = roomOutcome;
        }

        /// <summary>提取与 <see cref="ResultLines"/> 对齐的说话人名称列表（无说话人信息时返回 null）。</summary>
        public IReadOnlyList<string> GetResultSpeakerNames()
        {
            if (ResultNodes == null || ResultNodes.Count == 0)
            {
                return null;
            }

            bool hasAnySpeaker = false;
            var speakers = new string[ResultNodes.Count];
            for (int i = 0; i < ResultNodes.Count; i++)
            {
                string speaker = ResultNodes[i]?.SpeakerName;
                if (!string.IsNullOrWhiteSpace(speaker))
                {
                    hasAnySpeaker = true;
                    speakers[i] = speaker.Trim();
                }
                else
                {
                    speakers[i] = string.Empty;
                }
            }

            return hasAnySpeaker ? Array.AsReadOnly(speakers) : null;
        }
    }

    /// <summary>
    /// T29.3 / T57 事件房间 UI 适配器：
    /// - 当存在 <see cref="DialogueTreeDefinition"/> 时由 <see cref="DialogueTreeNavigator"/> 驱动多段前导对话与分支，
    ///   支持单步 <see cref="AdvanceDialogue"/>、同步跳转至分支节点 <see cref="AdvanceToChoiceOrEndNode"/>、
    ///   选择分支后收集后续节点与 Outcomes[] 并提交 <see cref="RoomUiRouter"/> 结算；
    /// - 无对话树时无缝兼容原有 EventPageView 选项与 ShowOutcomeSequence 多段结果文本流程。
    /// </summary>
    public sealed class EventRoomUiAdapter
    {
        private readonly RoomSession _session;
        private readonly RoomUiRouter _router;
        private readonly DialogueTreeNavigator _navigator;
        private readonly NarrativeEvaluationContext _narrativeContext;
        private int _linearStepIndex = 1;
        private bool _resolved;

        public RoomSession Session => _session;
        public bool UsesDialogueTree => _navigator != null;
        public DialogueTreeNavigator Navigator => _navigator;
        public string RoomId => _session.Room.RoomId;
        public string RoomTitle => _session.Room.DisplayName;
        public bool IsCompleted => _session.IsCompleted || _resolved;

        public bool CanAdvanceDialogue => UsesDialogueTree && !IsCompleted && _navigator.CanAdvance;

        public bool HasNextDialogueNode => UsesDialogueTree
            && !IsCompleted
            && _navigator.CurrentNode != null
            && !_navigator.IsAtChoice
            && !string.IsNullOrEmpty(_navigator.CurrentNode.NextNodeId);

        public bool IsWaitingForChoice => UsesDialogueTree
            ? (!IsCompleted && _navigator.IsAtChoice)
            : (!IsCompleted && _session.EventData.Choices.Count > 0);

        public string CurrentNodeId => UsesDialogueTree ? _navigator.CurrentNode?.NodeId : null;
        public string CurrentSpeakerName => UsesDialogueTree ? _navigator.CurrentNode?.SpeakerName : null;
        public string CurrentPortraitKey => UsesDialogueTree ? _navigator.CurrentNode?.PortraitKey : null;

        public string CurrentBodyText
        {
            get
            {
                if (UsesDialogueTree && _navigator.CurrentNode != null)
                {
                    return _navigator.CurrentNode.Text;
                }

                if (!string.IsNullOrWhiteSpace(_session.EventData.BodyText))
                {
                    return _session.EventData.BodyText;
                }

                return _session.Room.IntroDialogue ?? string.Empty;
            }
        }

        public EventRoomUiAdapter(
            RoomSession session,
            RoomUiRouter router,
            NarrativeEvaluationContext narrativeContext = null)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (router == null)
            {
                throw new ArgumentNullException(nameof(router));
            }

            if (session.NodeType != MapNodeType.Event || session.EventData == null)
            {
                throw new ArgumentException(
                    $"EventRoomUiAdapter requires an Event RoomSession with EventData, got '{session.NodeType}'.",
                    nameof(session));
            }

            _session = session;
            _router = router;
            _narrativeContext = narrativeContext;

            if (session.EventData.HasDialogueTree)
            {
                _navigator = new DialogueTreeNavigator();
                _navigator.Start(session.EventData.DialogueTree);
            }
        }

        /// <summary>在对话树模式下单步推进无分支前导节点；抵达终点结束时返回 false 并标记事件完成。</summary>
        public bool AdvanceDialogue()
        {
            if (!UsesDialogueTree || IsCompleted || !_navigator.CanAdvance)
            {
                return false;
            }

            bool moved = _navigator.Advance();
            if (moved)
            {
                _linearStepIndex++;
            }
            else if (_navigator.IsFinished)
            {
                _resolved = true;
            }

            return moved;
        }

        /// <summary>
        /// T57 在对话树模式下自动推进无分支前导线性节点，直至抵达分支选项节点或终点节点
        /// （用于与 <see cref="DialogueBoxView"/> 播放完开场对话后同步状态）；返回推进步数。
        /// </summary>
        public int AdvanceToChoiceOrEndNode()
        {
            if (!UsesDialogueTree || IsCompleted)
            {
                return 0;
            }

            int steps = 0;
            while (!_navigator.IsFinished
                && _navigator.CurrentNode != null
                && !_navigator.IsAtChoice
                && !string.IsNullOrEmpty(_navigator.CurrentNode.NextNodeId))
            {
                if (!AdvanceDialogue())
                {
                    break;
                }

                steps++;
            }

            return steps;
        }

        /// <summary>
        /// 计算当前线性对话阶段进度（当前段序号与抵达下一分支/终点前的总段数），供 UI 显示推进进度提示。
        /// </summary>
        public bool TryGetLinearStepProgress(out int currentStep, out int totalSteps)
        {
            currentStep = 0;
            totalSteps = 0;

            if (!UsesDialogueTree || IsCompleted || _navigator.CurrentNode == null || _navigator.IsAtChoice)
            {
                return false;
            }

            DialogueTreeDefinition tree = _navigator.Tree;
            int remainingSteps = 0;
            var visited = new HashSet<string>(StringComparer.Ordinal) { _navigator.CurrentNode.NodeId };
            string nextId = _navigator.CurrentNode.NextNodeId;

            while (!string.IsNullOrEmpty(nextId) && visited.Add(nextId))
            {
                if (!tree.TryGetNode(nextId, out DialogueNodeDefinition nextNode) || nextNode == null)
                {
                    break;
                }

                remainingSteps++;
                if (nextNode.Choices.Count > 0)
                {
                    break;
                }

                nextId = nextNode.NextNodeId;
            }

            currentStep = Math.Max(1, _linearStepIndex);
            totalSteps = currentStep + remainingSteps;
            return true;
        }

        /// <summary>格式化当前线性前导对话进度提示标签。</summary>
        public string FormatDialogueProgressTag()
        {
            if (TryGetLinearStepProgress(out int currentStep, out int totalSteps) && totalSteps > currentStep)
            {
                return $"[事件对话 {currentStep}/{totalSteps}]  点击继续阅读下一段，推进至行动分支";
            }

            return "[事件对话推进]  点击继续阅读下一段，推进至行动分支";
        }

        /// <summary>尝试获取当前分支节点下标对应的对话树选项定义（供 <see cref="EventOutcomeExecutor.TryExecuteChoice"/> 复用）。</summary>
        public bool TryGetCurrentDialogueChoice(int optionIndex, out DialogueChoiceNode choice)
        {
            if (UsesDialogueTree && !IsCompleted && _navigator.IsAtChoice && _navigator.CurrentNode != null)
            {
                IReadOnlyList<DialogueChoiceNode> choices = _navigator.CurrentNode.Choices;
                if (optionIndex >= 0 && optionIndex < choices.Count)
                {
                    choice = choices[optionIndex];
                    return true;
                }
            }

            choice = null;
            return false;
        }

        /// <summary>尝试获取当前传统事件下标对应的选项定义（供 <see cref="EventOutcomeExecutor.TryExecuteChoice"/> 复用）。</summary>
        public bool TryGetCurrentLegacyChoice(int optionIndex, out EventChoiceDefinition choice)
        {
            if (!UsesDialogueTree && !IsCompleted && _session.EventData != null)
            {
                IReadOnlyList<EventChoiceDefinition> choices = _session.EventData.Choices;
                if (optionIndex >= 0 && optionIndex < choices.Count)
                {
                    choice = choices[optionIndex];
                    return true;
                }
            }

            choice = null;
            return false;
        }

        /// <summary>获取当前可交互选项列表（使用构造时注入的叙事求值上下文）。</summary>
        public IReadOnlyList<EventChoiceViewItem> GetCurrentChoices()
        {
            return GetCurrentChoices(_narrativeContext);
        }

        /// <summary>按指定（或默认）叙事求值上下文获取当前可交互选项列表。</summary>
        public IReadOnlyList<EventChoiceViewItem> GetCurrentChoices(NarrativeEvaluationContext narrativeContextOverride)
        {
            NarrativeEvaluationContext effectiveContext = narrativeContextOverride ?? _narrativeContext;

            if (UsesDialogueTree)
            {
                if (IsCompleted || !_navigator.IsAtChoice || _navigator.CurrentNode == null)
                {
                    return Array.Empty<EventChoiceViewItem>();
                }

                IReadOnlyList<DialogueChoiceNode> treeChoices = _navigator.CurrentNode.Choices;
                var items = new EventChoiceViewItem[treeChoices.Count];
                for (int i = 0; i < treeChoices.Count; i++)
                {
                    DialogueChoiceNode choice = treeChoices[i];
                    bool unlocked = true;
                    string lockReason = string.Empty;
                    if (effectiveContext != null
                        && (choice.ConditionTags.Count > 0 || !string.IsNullOrEmpty(choice.RequirementTag)))
                    {
                        NarrativeConditionResult eval = EventOutcomeExecutor.EvaluateChoiceConditions(
                            choice,
                            effectiveContext);
                        unlocked = eval.IsSatisfied;
                        lockReason = eval.PrimaryReason;
                    }

                    items[i] = new EventChoiceViewItem(
                        choice.ChoiceId,
                        choice.Label,
                        choice.RequirementTag,
                        choice.ConditionTags,
                        unlocked,
                        lockReason);
                }

                return Array.AsReadOnly(items);
            }

            if (IsCompleted)
            {
                return Array.Empty<EventChoiceViewItem>();
            }

            IReadOnlyList<EventChoiceDefinition> payloadChoices = _session.EventData.Choices;
            if (payloadChoices.Count == 0)
            {
                return Array.Empty<EventChoiceViewItem>();
            }

            var result = new EventChoiceViewItem[payloadChoices.Count];
            for (int i = 0; i < payloadChoices.Count; i++)
            {
                EventChoiceDefinition choice = payloadChoices[i];
                bool unlocked = true;
                string lockReason = string.Empty;
                if (effectiveContext != null
                    && (choice.ConditionTags.Count > 0 || !string.IsNullOrEmpty(choice.RequirementTag)))
                {
                    NarrativeConditionResult eval = EventOutcomeExecutor.EvaluateChoiceConditions(
                        choice,
                        effectiveContext);
                    unlocked = eval.IsSatisfied;
                    lockReason = eval.PrimaryReason;
                }

                result[i] = new EventChoiceViewItem(
                    choice.ChoiceId,
                    choice.Label,
                    choice.RequirementTag,
                    choice.ConditionTags,
                    unlocked,
                    lockReason);
            }

            return Array.AsReadOnly(result);
        }

        /// <summary>提取当前选项显示文本列表，可直接喂给 <see cref="EventPageView.RenderEvent"/>。</summary>
        public IReadOnlyList<string> GetCurrentOptionLabels()
        {
            IReadOnlyList<EventChoiceViewItem> choices = GetCurrentChoices();
            if (choices.Count == 0)
            {
                return Array.Empty<string>();
            }

            var labels = new string[choices.Count];
            for (int i = 0; i < choices.Count; i++)
            {
                labels[i] = $"> {choices[i].Label}";
            }

            return Array.AsReadOnly(labels);
        }

        /// <summary>按选项下标提交选择（与 EventPageView.OptionSelected 事件索引对齐）。</summary>
        public EventRoomResolution SelectChoice(int optionIndex)
        {
            IReadOnlyList<EventChoiceViewItem> choices = GetCurrentChoices();
            if (optionIndex < 0 || optionIndex >= choices.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(optionIndex),
                    optionIndex,
                    $"Option index must be within [0..{choices.Count - 1}].");
            }

            return SelectChoiceById(choices[optionIndex].ChoiceId);
        }

        /// <summary>按 choiceId 提交事件选项并返回多段结果文本、后续节点、效果列表与可选重定向目标。</summary>
        public EventRoomResolution SelectChoiceById(string choiceId)
        {
            if (string.IsNullOrWhiteSpace(choiceId))
            {
                throw new ArgumentException("ChoiceId cannot be null or whitespace.", nameof(choiceId));
            }

            string normalizedId = choiceId.Trim();

            if (UsesDialogueTree)
            {
                IReadOnlyList<EventOutcomeDefinition> branchOutcomes = _navigator.Choose(normalizedId);

                IReadOnlyList<DialogueNodeDefinition> postChoiceNodes = Array.Empty<DialogueNodeDefinition>();
                IReadOnlyList<string> dialogueLines = Array.Empty<string>();
                if (!_navigator.IsFinished && _navigator.CurrentNode != null)
                {
                    postChoiceNodes = CollectPostChoiceLinearNodes();
                    if (postChoiceNodes.Count > 0)
                    {
                        var texts = new string[postChoiceNodes.Count];
                        for (int i = 0; i < postChoiceNodes.Count; i++)
                        {
                            texts[i] = postChoiceNodes[i].Text;
                        }

                        dialogueLines = Array.AsReadOnly(texts);
                    }
                }

                bool hasFollowUpChoices = !_navigator.IsFinished && _navigator.IsAtChoice;

                RoomOutcome roomOutcome = null;
                if (!hasFollowUpChoices
                    && !_session.IsCompleted
                    && (_session.EventData.TryGetChoice(normalizedId, out _)
                        || _session.EventData.TryGetDialogueChoice(normalizedId, out _)))
                {
                    roomOutcome = _router.CompleteRoom(_session, RoomPlayerAction.ForEventChoice(normalizedId));
                }

                IReadOnlyList<EventOutcomeDefinition> finalOutcomes = branchOutcomes.Count > 0
                    ? branchOutcomes
                    : (roomOutcome != null ? roomOutcome.EventOutcomes : Array.Empty<EventOutcomeDefinition>());

                IReadOnlyList<string> finalLines = dialogueLines.Count > 0
                    ? dialogueLines
                    : (roomOutcome != null ? roomOutcome.ResultTexts : Array.Empty<string>());

                string redirectRoomId = roomOutcome?.RedirectTargetRoomId ?? FindRedirectTargetRoomId(finalOutcomes);
                if (roomOutcome == null)
                {
                    RoomOutcomeStatus status = string.IsNullOrEmpty(redirectRoomId)
                        ? RoomOutcomeStatus.Completed
                        : RoomOutcomeStatus.Redirected;

                    roomOutcome = new RoomOutcome(
                        status: status,
                        roomId: _session.Room.RoomId,
                        nodeType: MapNodeType.Event,
                        redirectTargetRoomId: redirectRoomId,
                        selectedChoiceId: normalizedId,
                        resultTexts: finalLines,
                        eventOutcomes: finalOutcomes,
                        summary: $"Event '{_session.Room.DisplayName}' resolved dialogue choice '{normalizedId}'.");
                }

                if (hasFollowUpChoices)
                {
                    _linearStepIndex = 1;
                }
                else
                {
                    _resolved = true;
                }

                return new EventRoomResolution(
                    choiceId: normalizedId,
                    resultLines: finalLines,
                    outcomes: finalOutcomes,
                    redirectTargetRoomId: redirectRoomId,
                    rewardBanner: FormatOutcomeBanner(finalOutcomes),
                    roomOutcome: roomOutcome,
                    resultNodes: postChoiceNodes,
                    hasFollowUpChoices: hasFollowUpChoices);
            }

            RoomOutcome legacyOutcome = _router.CompleteRoom(_session, RoomPlayerAction.ForEventChoice(normalizedId));
            _resolved = true;
            return new EventRoomResolution(
                choiceId: normalizedId,
                resultLines: legacyOutcome.ResultTexts,
                outcomes: legacyOutcome.EventOutcomes,
                redirectTargetRoomId: legacyOutcome.RedirectTargetRoomId,
                rewardBanner: FormatOutcomeBanner(legacyOutcome.EventOutcomes),
                roomOutcome: legacyOutcome);
        }

        private IReadOnlyList<DialogueNodeDefinition> CollectPostChoiceLinearNodes()
        {
            var nodes = new List<DialogueNodeDefinition>();
            while (!_navigator.IsFinished && _navigator.CurrentNode != null && !_navigator.IsAtChoice)
            {
                DialogueNodeDefinition node = _navigator.CurrentNode;
                if (!string.IsNullOrWhiteSpace(node.Text))
                {
                    nodes.Add(node);
                }

                if (!_navigator.Advance())
                {
                    break;
                }
            }

            return nodes.Count == 0 ? Array.Empty<DialogueNodeDefinition>() : nodes.AsReadOnly();
        }

        private static string FindRedirectTargetRoomId(IReadOnlyList<EventOutcomeDefinition> outcomes)
        {
            if (outcomes == null)
            {
                return null;
            }

            for (int i = 0; i < outcomes.Count; i++)
            {
                if (outcomes[i].Kind == EventOutcomeKind.RedirectToRoom)
                {
                    return outcomes[i].TargetId;
                }
            }

            return null;
        }

        private static string FormatOutcomeBanner(IReadOnlyList<EventOutcomeDefinition> outcomes)
        {
            if (outcomes == null || outcomes.Count == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>(outcomes.Count);
            for (int i = 0; i < outcomes.Count; i++)
            {
                EventOutcomeDefinition item = outcomes[i];
                switch (item.Kind)
                {
                    case EventOutcomeKind.GrantBuff:
                        parts.Add($"强化({item.TargetId ?? "Buff"})");
                        break;
                    case EventOutcomeKind.GrantRelic:
                        parts.Add($"遗物({ResolveRelicDisplayName(item.TargetId)})");
                        break;
                    case EventOutcomeKind.ModifyCurrency:
                        string sign = item.Value >= 0 ? "+" : string.Empty;
                        parts.Add($"星尘 {sign}{item.Value.ToString("0.##", CultureInfo.InvariantCulture)}");
                        break;
                    case EventOutcomeKind.HealPercent:
                        parts.Add($"恢复生命 {(item.Value * 100.0).ToString("0.#", CultureInfo.InvariantCulture)}%");
                        break;
                    case EventOutcomeKind.DamagePercent:
                        parts.Add($"承受伤害 {(item.Value * 100.0).ToString("0.#", CultureInfo.InvariantCulture)}%");
                        break;
                    case EventOutcomeKind.RedirectToRoom:
                        parts.Add($"前往目标房间({item.TargetId})");
                        break;
                }
            }

            return parts.Count == 0 ? string.Empty : $"> 结果：{string.Join("  |  ", parts)}";
        }

        private static string ResolveRelicDisplayName(string relicId)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                return "Relic";
            }

            if (RelicCatalog.Default != null
                && RelicCatalog.Default.TryGetById(relicId, out RelicDefinition relic)
                && relic != null
                && !string.IsNullOrWhiteSpace(relic.DisplayName))
            {
                return relic.DisplayName;
            }

            return relicId.Trim();
        }
    }
}
