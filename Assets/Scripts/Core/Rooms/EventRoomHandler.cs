using System;
using System.Collections.Generic;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 事件房间处理器（Event），负责选项校验、结果文本/效果输出以及 RedirectToRoom 重定向判定。
    /// 同时兼容传统 event.choices 与新版纯 event.dialogueTree 事件房间。
    /// </summary>
    public sealed class EventRoomHandler : IRoomHandler
    {
        public MapNodeType NodeType => MapNodeType.Event;

        public RoomSession Start(RoomContext ctx)
        {
            if (ctx == null)
            {
                throw new ArgumentNullException(nameof(ctx));
            }

            if (ctx.Room.NodeType != MapNodeType.Event)
            {
                throw new InvalidOperationException(
                    $"EventRoomHandler cannot start room '{ctx.Room.RoomId}' of type '{ctx.Room.NodeType}'.");
            }

            if (ctx.Room.EventPayload == null)
            {
                throw new InvalidOperationException(
                    $"Event room '{ctx.Room.RoomId}' is missing EventRoomPayload.");
            }

            string sessionId = $"{ctx.Room.RoomId}#{ctx.Layer}#{ctx.Seed}";
            return new RoomSession(
                sessionId: sessionId,
                context: ctx,
                eventData: ctx.Room.EventPayload);
        }

        public RoomOutcome Complete(RoomSession session, RoomPlayerAction action)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (session.NodeType != MapNodeType.Event)
            {
                throw new InvalidOperationException(
                    $"EventRoomHandler cannot complete session '{session.SessionId}' of type '{session.NodeType}'.");
            }

            if (action.Kind != RoomPlayerActionKind.SelectEventChoice)
            {
                throw new InvalidOperationException(
                    $"Event room '{session.Room.RoomId}' requires action kind '{RoomPlayerActionKind.SelectEventChoice}', got '{action.Kind}'.");
            }

            EventRoomPayload payload = session.EventData;
            if (payload == null)
            {
                throw new InvalidOperationException(
                    $"Event room session '{session.SessionId}' has no EventRoomPayload.");
            }

            string resolvedChoiceId;
            IReadOnlyList<string> resolvedTexts;
            IReadOnlyList<EventOutcomeDefinition> resolvedOutcomes;

            if (payload.TryGetChoice(action.ChoiceId, out EventChoiceDefinition choice))
            {
                resolvedChoiceId = choice.ChoiceId;
                resolvedTexts = choice.ResultTexts;
                resolvedOutcomes = choice.Outcomes;
            }
            else if (payload.TryGetDialogueChoice(action.ChoiceId, out DialogueChoiceNode treeChoice))
            {
                resolvedChoiceId = treeChoice.ChoiceId;
                resolvedTexts = CollectDialogueResultTexts(payload.DialogueTree, treeChoice.NextNodeId);
                resolvedOutcomes = treeChoice.Outcomes;
            }
            else
            {
                throw new ArgumentException(
                    $"Choice '{action.ChoiceId}' does not exist in event room '{session.Room.RoomId}'.",
                    nameof(action));
            }

            session.MarkCompleted();

            string redirectRoomId = null;
            for (int i = 0; i < resolvedOutcomes.Count; i++)
            {
                EventOutcomeDefinition outcome = resolvedOutcomes[i];
                if (outcome.Kind == EventOutcomeKind.RedirectToRoom)
                {
                    redirectRoomId = outcome.TargetId;
                    break;
                }
            }

            RoomOutcomeStatus status = string.IsNullOrEmpty(redirectRoomId)
                ? RoomOutcomeStatus.Completed
                : RoomOutcomeStatus.Redirected;

            string summary = status == RoomOutcomeStatus.Redirected
                ? $"Event '{session.Room.DisplayName}' choice '{resolvedChoiceId}' redirected to '{redirectRoomId}'."
                : $"Event '{session.Room.DisplayName}' resolved choice '{resolvedChoiceId}'.";

            return new RoomOutcome(
                status: status,
                roomId: session.Room.RoomId,
                nodeType: MapNodeType.Event,
                redirectTargetRoomId: redirectRoomId,
                selectedChoiceId: resolvedChoiceId,
                resultTexts: resolvedTexts,
                eventOutcomes: resolvedOutcomes,
                summary: summary);
        }

        private static IReadOnlyList<string> CollectDialogueResultTexts(
            DialogueTreeDefinition tree,
            string startNodeId)
        {
            if (tree == null || string.IsNullOrWhiteSpace(startNodeId))
            {
                return Array.Empty<string>();
            }

            var lines = new List<string>(2);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string cursor = startNodeId.Trim();

            while (!string.IsNullOrEmpty(cursor) && visited.Add(cursor))
            {
                if (!tree.TryGetNode(cursor, out DialogueNodeDefinition node) || node == null)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(node.Text))
                {
                    lines.Add(node.Text);
                }

                if (node.Choices.Count > 0)
                {
                    break;
                }

                cursor = node.NextNodeId;
            }

            return lines.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(lines.ToArray());
        }
    }
}
