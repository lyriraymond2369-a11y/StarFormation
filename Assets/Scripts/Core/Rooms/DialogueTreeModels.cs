using System;
using System.Collections.Generic;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 对话树节点中的分支选项定义（不可变 DTO，复用 <see cref="EventOutcomeDefinition"/>）。
    /// </summary>
    public sealed class DialogueChoiceNode
    {
        public string ChoiceId { get; }
        public string Label { get; }
        public string RequirementTag { get; }
        public IReadOnlyList<string> ConditionTags { get; }
        public string NextNodeId { get; }
        public IReadOnlyList<EventOutcomeDefinition> Outcomes { get; }

        public DialogueChoiceNode(
            string choiceId,
            string label,
            string requirementTag = null,
            string nextNodeId = null,
            IReadOnlyList<EventOutcomeDefinition> outcomes = null,
            IReadOnlyList<string> conditionTags = null)
        {
            if (string.IsNullOrWhiteSpace(choiceId))
            {
                throw new RoomDataValidationException(
                    "Dialogue choice choiceId cannot be null or whitespace.",
                    "choiceId");
            }

            if (string.IsNullOrWhiteSpace(label))
            {
                throw new RoomDataValidationException(
                    "Dialogue choice label cannot be null or whitespace.",
                    "label");
            }

            EventOutcomeDefinition[] outcomeCopy;
            if (outcomes == null || outcomes.Count == 0)
            {
                outcomeCopy = Array.Empty<EventOutcomeDefinition>();
            }
            else
            {
                outcomeCopy = new EventOutcomeDefinition[outcomes.Count];
                for (int i = 0; i < outcomes.Count; i++)
                {
                    if (outcomes[i] == null)
                    {
                        throw new RoomDataValidationException(
                            $"Dialogue choice '{choiceId.Trim()}' has null outcomes[{i}].",
                            $"outcomes[{i}]");
                    }

                    outcomeCopy[i] = outcomes[i];
                }
            }

            ChoiceId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(choiceId.Trim(), "choiceId");
            Label = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(label.Trim(), "label");
            RequirementTag = string.IsNullOrWhiteSpace(requirementTag)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(requirementTag.Trim(), "requirementTag");
            ConditionTags = RoomNarrativeValidationHelper.NormalizeConditionTags(conditionTags, "conditionTags");
            NextNodeId = string.IsNullOrWhiteSpace(nextNodeId)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(nextNodeId.Trim(), "nextNodeId");
            Outcomes = outcomeCopy.Length == 0 ? Array.Empty<EventOutcomeDefinition>() : Array.AsReadOnly(outcomeCopy);
        }
    }

    /// <summary>
    /// 对话树单个节点定义（不可变 DTO），支持线性推进（nextNodeId）或分支选项（choices）。
    /// </summary>
    public sealed class DialogueNodeDefinition
    {
        public string NodeId { get; }
        public string SpeakerName { get; }
        public string PortraitKey { get; }
        public string Text { get; }
        public string NextNodeId { get; }
        public IReadOnlyList<DialogueChoiceNode> Choices { get; }

        /// <summary>无 nextNodeId 且无 choices 时为 true，表示对话终点节点。</summary>
        public bool IsEnd => string.IsNullOrEmpty(NextNodeId) && Choices.Count == 0;

        public DialogueNodeDefinition(
            string nodeId,
            string text,
            string speakerName = null,
            string portraitKey = null,
            string nextNodeId = null,
            IReadOnlyList<DialogueChoiceNode> choices = null)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new RoomDataValidationException(
                    "Dialogue node nodeId cannot be null or whitespace.",
                    "nodeId");
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                throw new RoomDataValidationException(
                    $"Dialogue node '{nodeId.Trim()}' text cannot be null or whitespace.",
                    "text");
            }

            DialogueChoiceNode[] choiceCopy;
            if (choices == null || choices.Count == 0)
            {
                choiceCopy = Array.Empty<DialogueChoiceNode>();
            }
            else
            {
                var seenChoiceIds = new HashSet<string>(StringComparer.Ordinal);
                choiceCopy = new DialogueChoiceNode[choices.Count];
                for (int i = 0; i < choices.Count; i++)
                {
                    DialogueChoiceNode choice = choices[i];
                    if (choice == null)
                    {
                        throw new RoomDataValidationException(
                            $"Dialogue node '{nodeId.Trim()}' has null choices[{i}].",
                            $"choices[{i}]");
                    }

                    if (!seenChoiceIds.Add(choice.ChoiceId))
                    {
                        throw new RoomDataValidationException(
                            $"Dialogue node '{nodeId.Trim()}' has duplicate choiceId '{choice.ChoiceId}'.",
                            $"choices[{i}].choiceId");
                    }

                    choiceCopy[i] = choice;
                }
            }

            NodeId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(nodeId.Trim(), "nodeId");
            SpeakerName = string.IsNullOrWhiteSpace(speakerName)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(speakerName.Trim(), "speakerName");
            PortraitKey = string.IsNullOrWhiteSpace(portraitKey)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(portraitKey.Trim(), "portraitKey");
            Text = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(text.Trim(), "text");
            NextNodeId = string.IsNullOrWhiteSpace(nextNodeId)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(nextNodeId.Trim(), "nextNodeId");
            Choices = choiceCopy.Length == 0 ? Array.Empty<DialogueChoiceNode>() : Array.AsReadOnly(choiceCopy);
        }
    }

    /// <summary>
    /// 事件/奖励房间共用的对话树定义（不可变 DTO）。
    /// 构造期强制校验：startNodeId 存在、nodeId 与树内 choiceId 全局唯一、所有非空 nextNodeId 无断链、无无出口纯环路（允许分支汇聚）。
    /// </summary>
    public sealed class DialogueTreeDefinition
    {
        private readonly Dictionary<string, DialogueNodeDefinition> _nodesById;
        private readonly Dictionary<string, DialogueChoiceNode> _choicesById;
        private readonly Dictionary<string, DialogueNodeDefinition> _choiceOwnerById;

        public string StartNodeId { get; }
        public IReadOnlyList<DialogueNodeDefinition> Nodes { get; }

        public DialogueTreeDefinition(string startNodeId, IReadOnlyList<DialogueNodeDefinition> nodes)
        {
            if (string.IsNullOrWhiteSpace(startNodeId))
            {
                throw new RoomDataValidationException(
                    "Dialogue tree startNodeId cannot be null or whitespace.",
                    "dialogueTree.startNodeId");
            }

            string normalizedStart = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(
                startNodeId.Trim(),
                "dialogueTree.startNodeId");

            if (nodes == null || nodes.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Dialogue tree must contain at least one node.",
                    "dialogueTree.nodes");
            }

            var nodeCopy = new DialogueNodeDefinition[nodes.Count];
            var byId = new Dictionary<string, DialogueNodeDefinition>(nodes.Count, StringComparer.Ordinal);
            var choicesById = new Dictionary<string, DialogueChoiceNode>(StringComparer.Ordinal);
            var choiceOwnerById = new Dictionary<string, DialogueNodeDefinition>(StringComparer.Ordinal);

            for (int i = 0; i < nodes.Count; i++)
            {
                DialogueNodeDefinition node = nodes[i];
                if (node == null)
                {
                    throw new RoomDataValidationException(
                        $"Dialogue tree node at index {i} cannot be null.",
                        $"dialogueTree.nodes[{i}]");
                }

                if (byId.ContainsKey(node.NodeId))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate dialogue nodeId '{node.NodeId}'.",
                        $"dialogueTree.nodes[{i}].nodeId");
                }

                byId.Add(node.NodeId, node);
                nodeCopy[i] = node;

                for (int c = 0; c < node.Choices.Count; c++)
                {
                    DialogueChoiceNode choice = node.Choices[c];
                    if (choiceOwnerById.TryGetValue(choice.ChoiceId, out DialogueNodeDefinition existingOwner))
                    {
                        throw new RoomDataValidationException(
                            $"Duplicate dialogue choiceId '{choice.ChoiceId}' in dialogue tree (already defined on node '{existingOwner.NodeId}').",
                            $"dialogueTree.nodes[{i}].choices[{c}].choiceId");
                    }

                    choicesById.Add(choice.ChoiceId, choice);
                    choiceOwnerById.Add(choice.ChoiceId, node);
                }
            }

            if (!byId.ContainsKey(normalizedStart))
            {
                throw new RoomDataValidationException(
                    $"Dialogue tree startNodeId '{normalizedStart}' does not exist in nodes.",
                    "dialogueTree.startNodeId");
            }

            // 1. 断链检查：所有非空 nextNodeId 必须指向已存在的节点
            for (int i = 0; i < nodeCopy.Length; i++)
            {
                DialogueNodeDefinition node = nodeCopy[i];
                if (!string.IsNullOrEmpty(node.NextNodeId) && !byId.ContainsKey(node.NextNodeId))
                {
                    throw new RoomDataValidationException(
                        $"Dialogue node '{node.NodeId}' references missing nextNodeId '{node.NextNodeId}'.",
                        $"dialogueTree.nodes[{i}].nextNodeId");
                }

                for (int c = 0; c < node.Choices.Count; c++)
                {
                    DialogueChoiceNode choice = node.Choices[c];
                    if (!string.IsNullOrEmpty(choice.NextNodeId) && !byId.ContainsKey(choice.NextNodeId))
                    {
                        throw new RoomDataValidationException(
                            $"Dialogue node '{node.NodeId}' choice '{choice.ChoiceId}' references missing nextNodeId '{choice.NextNodeId}'.",
                            $"dialogueTree.nodes[{i}].choices[{c}].nextNodeId");
                    }
                }
            }

            // 2. 防死循环检查：允许分支汇聚，但任何节点都必须能抵达至少一个终点（IsEnd 或某选项 nextNodeId 为空）
            ValidateNoDeadLoops(nodeCopy);

            StartNodeId = normalizedStart;
            Nodes = Array.AsReadOnly(nodeCopy);
            _nodesById = byId;
            _choicesById = choicesById;
            _choiceOwnerById = choiceOwnerById;
        }

        /// <summary>按 nodeId 检索对话节点。</summary>
        public bool TryGetNode(string nodeId, out DialogueNodeDefinition node)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                return _nodesById.TryGetValue(nodeId.Trim(), out node);
            }

            node = null;
            return false;
        }

        /// <summary>按树内唯一 choiceId 检索对话选项。</summary>
        public bool TryGetChoice(string choiceId, out DialogueChoiceNode choice)
        {
            if (!string.IsNullOrWhiteSpace(choiceId))
            {
                return _choicesById.TryGetValue(choiceId.Trim(), out choice);
            }

            choice = null;
            return false;
        }

        /// <summary>按树内唯一 choiceId 检索所属节点与对话选项。</summary>
        public bool TryGetChoice(
            string choiceId,
            out DialogueNodeDefinition ownerNode,
            out DialogueChoiceNode choice)
        {
            if (!string.IsNullOrWhiteSpace(choiceId))
            {
                string trimmed = choiceId.Trim();
                if (_choicesById.TryGetValue(trimmed, out choice)
                    && _choiceOwnerById.TryGetValue(trimmed, out ownerNode))
                {
                    return true;
                }
            }

            ownerNode = null;
            choice = null;
            return false;
        }

        /// <summary>从 <see cref="StartNodeId"/> 广度优先收集所有可达节点 ID 集合。</summary>
        public HashSet<string> CollectReachableNodeIds()
        {
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            if (reachable.Add(StartNodeId))
            {
                queue.Enqueue(StartNodeId);
            }

            while (queue.Count > 0)
            {
                string currentId = queue.Dequeue();
                if (!_nodesById.TryGetValue(currentId, out DialogueNodeDefinition node))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(node.NextNodeId) && reachable.Add(node.NextNodeId))
                {
                    queue.Enqueue(node.NextNodeId);
                }

                for (int c = 0; c < node.Choices.Count; c++)
                {
                    string target = node.Choices[c].NextNodeId;
                    if (!string.IsNullOrEmpty(target) && reachable.Add(target))
                    {
                        queue.Enqueue(target);
                    }
                }
            }

            return reachable;
        }

        private static void ValidateNoDeadLoops(DialogueNodeDefinition[] nodes)
        {
            var reverseEdges = new Dictionary<string, List<string>>(nodes.Length, StringComparer.Ordinal);
            var canReachExit = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();

            for (int i = 0; i < nodes.Length; i++)
            {
                reverseEdges[nodes[i].NodeId] = new List<string>();
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                DialogueNodeDefinition node = nodes[i];
                bool hasDirectExit = node.IsEnd;

                if (!string.IsNullOrEmpty(node.NextNodeId))
                {
                    reverseEdges[node.NextNodeId].Add(node.NodeId);
                }

                for (int c = 0; c < node.Choices.Count; c++)
                {
                    string target = node.Choices[c].NextNodeId;
                    if (string.IsNullOrEmpty(target))
                    {
                        hasDirectExit = true;
                    }
                    else
                    {
                        reverseEdges[target].Add(node.NodeId);
                    }
                }

                if (hasDirectExit && canReachExit.Add(node.NodeId))
                {
                    queue.Enqueue(node.NodeId);
                }
            }

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                List<string> predecessors = reverseEdges[current];
                for (int i = 0; i < predecessors.Count; i++)
                {
                    if (canReachExit.Add(predecessors[i]))
                    {
                        queue.Enqueue(predecessors[i]);
                    }
                }
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                if (!canReachExit.Contains(nodes[i].NodeId))
                {
                    throw new RoomDataValidationException(
                        $"Dialogue tree contains a dead loop with no exit reachable from node '{nodes[i].NodeId}'.",
                        $"dialogueTree.nodes[{i}].nodeId");
                }
            }
        }
    }
}
