using System;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 战斗类房间共享抽象基类，统一封装槽位校验、奖励档位与敌军编组快照打包及胜负结算逻辑。
    /// </summary>
    public abstract class CombatRoomHandlerBase : IRoomHandler
    {
        public abstract MapNodeType NodeType { get; }

        protected virtual bool IsBossEncounter => false;

        public RoomSession Start(RoomContext ctx)
        {
            if (ctx == null)
            {
                throw new ArgumentNullException(nameof(ctx));
            }

            if (ctx.Room.NodeType != NodeType)
            {
                throw new InvalidOperationException(
                    $"Handler '{GetType().Name}' handles '{NodeType}', cannot start room '{ctx.Room.RoomId}' of type '{ctx.Room.NodeType}'.");
            }

            CombatRoomPayload payload = ctx.Room.CombatPayload;
            if (payload == null)
            {
                throw new InvalidOperationException(
                    $"Combat room '{ctx.Room.RoomId}' is missing CombatRoomPayload.");
            }

            string bossProfileId = ResolveBossPhaseProfileId(payload);
            var snapshot = new CombatFormationSnapshot(
                enemySlots: payload.EnemySlots,
                rewardTier: payload.RewardTier,
                bossPhaseProfileId: bossProfileId,
                isBossEncounter: IsBossEncounter);

            string sessionId = $"{ctx.Room.RoomId}#{ctx.Layer}#{ctx.Seed}";
            return new RoomSession(
                sessionId: sessionId,
                context: ctx,
                combatSnapshot: snapshot);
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

            if (session.NodeType != NodeType)
            {
                throw new InvalidOperationException(
                    $"Handler '{GetType().Name}' cannot complete session '{session.SessionId}' of type '{session.NodeType}'.");
            }

            if (action.Kind != RoomPlayerActionKind.CompleteCombat)
            {
                throw new InvalidOperationException(
                    $"Combat room '{session.Room.RoomId}' requires action kind '{RoomPlayerActionKind.CompleteCombat}', got '{action.Kind}'.");
            }

            if (session.CombatSnapshot == null)
            {
                throw new InvalidOperationException(
                    $"Combat room session '{session.SessionId}' has no CombatFormationSnapshot.");
            }

            session.MarkCompleted();

            if (!action.Victory)
            {
                return new RoomOutcome(
                    status: RoomOutcomeStatus.Failed,
                    roomId: session.Room.RoomId,
                    nodeType: NodeType,
                    bossPhaseProfileId: session.CombatSnapshot.BossPhaseProfileId,
                    summary: $"Defeated in {NodeType} room '{session.Room.DisplayName}'.");
            }

            return new RoomOutcome(
                status: RoomOutcomeStatus.Completed,
                roomId: session.Room.RoomId,
                nodeType: NodeType,
                grantedRewardTier: session.CombatSnapshot.RewardTier,
                bossPhaseProfileId: session.CombatSnapshot.BossPhaseProfileId,
                summary: $"Cleared {NodeType} room '{session.Room.DisplayName}' (rewardTier: {session.CombatSnapshot.RewardTier}).");
        }

        protected virtual string ResolveBossPhaseProfileId(CombatRoomPayload payload)
        {
            return null;
        }
    }

    /// <summary>普通战斗房间处理器（Battle）。</summary>
    public sealed class NormalBattleRoomHandler : CombatRoomHandlerBase
    {
        public override MapNodeType NodeType => MapNodeType.Battle;
    }

    /// <summary>精英战斗房间处理器（Elite）。</summary>
    public sealed class EliteBattleRoomHandler : CombatRoomHandlerBase
    {
        public override MapNodeType NodeType => MapNodeType.Elite;
    }

    /// <summary>
    /// Boss 战斗房间处理器（Boss），透传 <see cref="CombatRoomPayload.BossPhaseProfileId"/> 供后续 BossPhaseController 挂接。
    /// </summary>
    public sealed class BossBattleRoomHandler : CombatRoomHandlerBase
    {
        public override MapNodeType NodeType => MapNodeType.Boss;

        protected override bool IsBossEncounter => true;

        protected override string ResolveBossPhaseProfileId(CombatRoomPayload payload)
        {
            return payload.BossPhaseProfileId;
        }
    }
}
