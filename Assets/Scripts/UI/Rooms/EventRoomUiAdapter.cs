using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Map;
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

    /// <summary>事件选项提交后的结算结果快照（供 EventPageView.ShowOutcomeSequence 与宿主重定向使用）。</summary>
    public sealed class EventRoomResolution
    {
        public string ChoiceId { get; }
        public IReadOnlyList<string> ResultLines { get; }
        public IReadOnlyList<EventOutcomeDefinition> Outcomes { get; }
        public string RedirectTargetRoomId { get; }
        public bool HasRedirect => !string.IsNullOrEmpty(RedirectTargetRoomId);
        public string RewardBanner { get; }
        public RoomOutcome RoomOutcome { get; }

        public EventRoomResolution(
            string choiceId,
            IReadOnlyList<string> resultLines,
            IReadOnlyList<EventOutcomeDefinition> outcomes,
            string redirectTargetRoomId,
            string rewardBanner,
            RoomOutcome roomOutcome)
        {
            ChoiceId = choiceId ?? string.Empty;
            ResultLines = resultLines ?? Array.Empty<string>();
            Outcomes = outcomes ?? Array.Empty<EventOutcomeDefinition>();
            RedirectTargetRoomId = string.IsNullOrWhiteSpace(redirectTargetRoomId) ? null : redirectTargetRoomId.Trim();
            RewardBanner = rewardBanner ?? string.Empty;
            RoomOutcome = roomOutcome;
        }
    }

    /// <summary>
    /// T29.3 事件房间 UI 适配器：
    /// - 当存在 <see cref="DialogueTreeDefinition"/> 时由 <see cref="DialogueTreeNavigator"/> 驱动多段与分支，
    ///   选择分支后收集 Outcomes[] 并提交 <see cref="RoomUiRouter"/> 结算，若含 RedirectToRoom 则向宿主返回目标 roomId；
    /// - 无对话树时无缝兼容原有 EventPageView 选项与 ShowOutcomeSequence 多段结果文本流程。
    /// </summary>
    public sealed class EventRoomUiAdapter
    {
        private readonly RoomSession _session;
        private readonly RoomUiRouter _router;
        private readonly DialogueTreeNavigator _navigator;
        private readonly NarrativeEvaluationContext _narrativeContext;
        private bool _resolved;

        public RoomSession Session => _session;
        public bool UsesDialogueTree => _navigator != null;
        public DialogueTreeNavigator Navigator => _navigator;
        public string RoomId => _session.Room.RoomId;
        public string RoomTitle => _session.Room.DisplayName;
        public bool IsCompleted => _session.IsCompleted || _resolved;

        public bool IsWaitingForChoice => UsesDialogueTree
            ? _navigator.IsAtChoice
            : (!IsCompleted && _session.EventData.Choices.Count > 0);

        public string CurrentSpeakerName => UsesDialogueTree ? _navigator.CurrentNode?.SpeakerName : null;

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

        /// <summary>在对话树模式下推进无分支前导节点。</summary>
        public bool AdvanceDialogue()
        {
            if (!UsesDialogueTree || !_navigator.CanAdvance)
            {
                return false;
            }

            return _navigator.Advance();
        }

        /// <summary>获取当前可交互选项列表。</summary>
        public IReadOnlyList<EventChoiceViewItem> GetCurrentChoices()
        {
            if (UsesDialogueTree)
            {
                if (!_navigator.IsAtChoice || _navigator.CurrentNode == null)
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
                    if (_narrativeContext != null
                        && (choice.ConditionTags.Count > 0 || !string.IsNullOrEmpty(choice.RequirementTag)))
                    {
                        NarrativeConditionResult eval = NarrativeConditionEvaluator.Evaluate(
                            _narrativeContext,
                            choice.ConditionTags,
                            choice.RequirementTag);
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
                if (_narrativeContext != null
                    && (choice.ConditionTags.Count > 0 || !string.IsNullOrEmpty(choice.RequirementTag)))
                {
                    NarrativeConditionResult eval = NarrativeConditionEvaluator.Evaluate(
                        _narrativeContext,
                        choice.ConditionTags,
                        choice.RequirementTag);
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

        /// <summary>按 choiceId 提交事件选项并返回多段结果文本、效果列表与可选重定向目标。</summary>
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

                IReadOnlyList<string> dialogueLines = Array.Empty<string>();
                if (!_navigator.IsFinished && _navigator.CurrentNode != null)
                {
                    dialogueLines = CollectPostChoiceLinearLines();
                }

                RoomOutcome roomOutcome = null;
                if (!_session.IsCompleted && _session.EventData.TryGetChoice(normalizedId, out _))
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

                _resolved = true;
                return new EventRoomResolution(
                    choiceId: normalizedId,
                    resultLines: finalLines,
                    outcomes: finalOutcomes,
                    redirectTargetRoomId: redirectRoomId,
                    rewardBanner: FormatOutcomeBanner(finalOutcomes),
                    roomOutcome: roomOutcome);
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

        private IReadOnlyList<string> CollectPostChoiceLinearLines()
        {
            var lines = new List<string>();
            while (!_navigator.IsFinished && _navigator.CurrentNode != null && !_navigator.IsAtChoice)
            {
                if (!string.IsNullOrWhiteSpace(_navigator.CurrentNode.Text))
                {
                    lines.Add(_navigator.CurrentNode.Text);
                }

                if (!_navigator.Advance())
                {
                    break;
                }
            }

            return lines.Count == 0 ? Array.Empty<string>() : lines.AsReadOnly();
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
                        parts.Add($"遗物({item.TargetId ?? "Relic"})");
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
    }
}
