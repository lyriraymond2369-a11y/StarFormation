using System;
using System.Collections.Generic;
using StarGrid.Core.Rooms;

namespace StarGrid.UI.Rooms
{
    /// <summary>
    /// T29.3 对话树运行态推进器（纯 C# 无 MonoBehaviour 耦合，便于 EditMode 直接单测）：
    /// 封装 <see cref="DialogueTreeDefinition"/> 的当前节点、线性推进、分支选择与线性文本扁平化。
    /// </summary>
    public sealed class DialogueTreeNavigator
    {
        public DialogueTreeDefinition Tree { get; private set; }
        public DialogueNodeDefinition CurrentNode { get; private set; }
        public bool IsStarted => Tree != null;
        public bool IsFinished { get; private set; }
        public bool IsAtChoice => !IsFinished && CurrentNode != null && CurrentNode.Choices.Count > 0;
        public bool CanAdvance => !IsFinished && CurrentNode != null && !IsAtChoice;

        /// <summary>从指定对话树的起始节点开始推进。</summary>
        public void Start(DialogueTreeDefinition tree)
        {
            if (tree == null)
            {
                throw new ArgumentNullException(nameof(tree));
            }

            if (!tree.TryGetNode(tree.StartNodeId, out DialogueNodeDefinition startNode))
            {
                throw new InvalidOperationException(
                    $"Dialogue tree startNodeId '{tree.StartNodeId}' was not found.");
            }

            Tree = tree;
            CurrentNode = startNode;
            IsFinished = false;
        }

        /// <summary>
        /// 无分支节点推进：若存在 <c>NextNodeId</c> 则进入下一节点并返回 <c>true</c>；
        /// 若当前已是终点节点则标记对话结束并返回 <c>false</c>。
        /// </summary>
        public bool Advance()
        {
            if (!IsStarted)
            {
                throw new InvalidOperationException("DialogueTreeNavigator has not been started.");
            }

            if (IsFinished)
            {
                return false;
            }

            if (IsAtChoice)
            {
                throw new InvalidOperationException(
                    $"Dialogue node '{CurrentNode.NodeId}' has choices; call Choose(choiceId) instead of Advance().");
            }

            if (string.IsNullOrEmpty(CurrentNode.NextNodeId))
            {
                CurrentNode = null;
                IsFinished = true;
                return false;
            }

            if (!Tree.TryGetNode(CurrentNode.NextNodeId, out DialogueNodeDefinition nextNode))
            {
                throw new InvalidOperationException(
                    $"Dialogue node '{CurrentNode.NodeId}' references missing nextNodeId '{CurrentNode.NextNodeId}'.");
            }

            CurrentNode = nextNode;
            return true;
        }

        /// <summary>
        /// 在分支节点上选中指定 <paramref name="choiceId"/>，返回该分支的 Outcomes[] 并推进到目标节点；
        /// 若该分支无 <c>NextNodeId</c> 则标记对话结束。非法 <paramref name="choiceId"/> 抛出异常。
        /// </summary>
        public IReadOnlyList<EventOutcomeDefinition> Choose(string choiceId)
        {
            if (!IsStarted)
            {
                throw new InvalidOperationException("DialogueTreeNavigator has not been started.");
            }

            if (IsFinished || CurrentNode == null)
            {
                throw new InvalidOperationException("Dialogue has already finished.");
            }

            if (!IsAtChoice)
            {
                throw new InvalidOperationException(
                    $"Dialogue node '{CurrentNode.NodeId}' does not contain any choices.");
            }

            if (string.IsNullOrWhiteSpace(choiceId))
            {
                throw new ArgumentException("ChoiceId cannot be null or whitespace.", nameof(choiceId));
            }

            string trimmed = choiceId.Trim();
            DialogueChoiceNode matched = null;
            for (int i = 0; i < CurrentNode.Choices.Count; i++)
            {
                DialogueChoiceNode candidate = CurrentNode.Choices[i];
                if (string.Equals(candidate.ChoiceId, trimmed, StringComparison.Ordinal))
                {
                    matched = candidate;
                    break;
                }
            }

            if (matched == null)
            {
                throw new ArgumentException(
                    $"Choice '{trimmed}' was not found on dialogue node '{CurrentNode.NodeId}'.",
                    nameof(choiceId));
            }

            if (string.IsNullOrEmpty(matched.NextNodeId))
            {
                CurrentNode = null;
                IsFinished = true;
            }
            else
            {
                if (!Tree.TryGetNode(matched.NextNodeId, out DialogueNodeDefinition nextNode))
                {
                    throw new InvalidOperationException(
                        $"Choice '{matched.ChoiceId}' references missing nextNodeId '{matched.NextNodeId}'.");
                }

                CurrentNode = nextNode;
            }

            return matched.Outcomes;
        }

        /// <summary>
        /// 仅在当前对话树为无分支线性节点链时输出字符串列表，便于直接传给
        /// <see cref="RewardPageView.ShowIntroDialogueBeforeRewards"/> 或 <see cref="EventPageView.ShowOutcomeSequence"/>；
        /// 若路径上存在分支节点则返回空列表。
        /// </summary>
        public IReadOnlyList<string> FlattenLinearLines()
        {
            return FlattenLinearLines(Tree);
        }

        /// <summary>静态扁平化指定无分支线性对话树；若树为空或路径含分支则返回空列表。</summary>
        public static IReadOnlyList<string> FlattenLinearLines(DialogueTreeDefinition tree)
        {
            if (tree == null)
            {
                return Array.Empty<string>();
            }

            return FlattenLinearLinesFrom(tree, tree.StartNodeId);
        }

        /// <summary>从指定节点开始扁平化无分支线性子链（如分支选择后的多段结果对话）。</summary>
        public static IReadOnlyList<string> FlattenLinearLinesFrom(DialogueTreeDefinition tree, string startNodeId)
        {
            if (tree == null || string.IsNullOrWhiteSpace(startNodeId))
            {
                return Array.Empty<string>();
            }

            var lines = new List<string>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string cursorId = startNodeId.Trim();

            while (!string.IsNullOrEmpty(cursorId))
            {
                if (!visited.Add(cursorId))
                {
                    return Array.Empty<string>();
                }

                if (!tree.TryGetNode(cursorId, out DialogueNodeDefinition node))
                {
                    return Array.Empty<string>();
                }

                if (node.Choices.Count > 0)
                {
                    return Array.Empty<string>();
                }

                if (!string.IsNullOrWhiteSpace(node.Text))
                {
                    lines.Add(node.Text);
                }

                cursorId = node.NextNodeId;
            }

            return lines.Count == 0 ? Array.Empty<string>() : lines.AsReadOnly();
        }
    }
}
