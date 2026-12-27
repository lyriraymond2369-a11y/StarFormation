using System;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 奖励房间处理器（Reward），按上下文种子确定性抽取货币与遗物判定，并透传 buffChoiceCount/relicChance/allowSkip。
    /// </summary>
    public sealed class RewardRoomHandler : IRoomHandler
    {
        public MapNodeType NodeType => MapNodeType.Reward;

        public RoomSession Start(RoomContext ctx)
        {
            if (ctx == null)
            {
                throw new ArgumentNullException(nameof(ctx));
            }

            if (ctx.Room.NodeType != MapNodeType.Reward)
            {
                throw new InvalidOperationException(
                    $"RewardRoomHandler cannot start room '{ctx.Room.RoomId}' of type '{ctx.Room.NodeType}'.");
            }

            RewardRoomPayload payload = ctx.Room.RewardPayload;
            if (payload == null)
            {
                throw new InvalidOperationException(
                    $"Reward room '{ctx.Room.RoomId}' is missing RewardRoomPayload.");
            }

            var rng = new Random(ctx.Seed);
            int rolledCurrency = payload.CurrencyMin == payload.CurrencyMax
                ? payload.CurrencyMin
                : rng.Next(payload.CurrencyMin, payload.CurrencyMax + 1);

            bool rolledRelicEligible = payload.RelicChance >= 1.0
                || (payload.RelicChance > 0.0 && rng.NextDouble() < payload.RelicChance);

            string sessionId = $"{ctx.Room.RoomId}#{ctx.Layer}#{ctx.Seed}";
            return new RoomSession(
                sessionId: sessionId,
                context: ctx,
                rewardData: payload,
                rolledCurrency: rolledCurrency,
                rolledRelicEligible: rolledRelicEligible);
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

            if (session.NodeType != MapNodeType.Reward)
            {
                throw new InvalidOperationException(
                    $"RewardRoomHandler cannot complete session '{session.SessionId}' of type '{session.NodeType}'.");
            }

            RewardRoomPayload payload = session.RewardData;
            if (payload == null)
            {
                throw new InvalidOperationException(
                    $"Reward room session '{session.SessionId}' has no RewardRoomPayload.");
            }

            bool isSkip = action.Kind == RoomPlayerActionKind.SkipReward || action.SkipReward;
            if (isSkip)
            {
                if (!payload.AllowSkip)
                {
                    throw new InvalidOperationException(
                        $"Reward room '{session.Room.RoomId}' does not allow skipping.");
                }

                session.MarkCompleted();
                return new RoomOutcome(
                    status: RoomOutcomeStatus.Skipped,
                    roomId: session.Room.RoomId,
                    nodeType: MapNodeType.Reward,
                    buffChoiceCount: payload.BuffChoiceCount,
                    relicChance: payload.RelicChance,
                    grantedCurrency: 0,
                    relicGranted: false,
                    allowSkip: payload.AllowSkip,
                    summary: $"Skipped reward room '{session.Room.DisplayName}'.");
            }

            if (action.Kind != RoomPlayerActionKind.ClaimReward)
            {
                throw new InvalidOperationException(
                    $"Reward room '{session.Room.RoomId}' requires action kind '{RoomPlayerActionKind.ClaimReward}' or '{RoomPlayerActionKind.SkipReward}', got '{action.Kind}'.");
            }

            session.MarkCompleted();
            return new RoomOutcome(
                status: RoomOutcomeStatus.Completed,
                roomId: session.Room.RoomId,
                nodeType: MapNodeType.Reward,
                buffChoiceCount: payload.BuffChoiceCount,
                relicChance: payload.RelicChance,
                grantedCurrency: session.RolledCurrency,
                relicGranted: session.RolledRelicEligible,
                allowSkip: payload.AllowSkip,
                selectedRewardId: action.SelectedRewardId,
                summary: $"Claimed reward room '{session.Room.DisplayName}' (currency: {session.RolledCurrency}, buffChoices: {payload.BuffChoiceCount}).");
        }
    }
}
