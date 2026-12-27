using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.UI.Rooms
{
    /// <summary>
    /// T29.3 战斗房间轻量透传适配器：
    /// 从 Battle / Elite / Boss <see cref="RoomSession"/> 提取 enemySlots、rewardTier、bossPhaseProfileId 与 combat.rules
    /// （透传供后续 T31 RoomRuleDispatcher 真实执行）。
    /// </summary>
    public sealed class CombatRoomUiAdapter
    {
        private readonly RoomSession _session;
        private readonly RoomUiRouter _router;

        public RoomSession Session => _session;
        public string RoomId => _session.Room.RoomId;
        public string DisplayName => _session.Room.DisplayName;
        public MapNodeType NodeType => _session.NodeType;
        public string BgmKey => _session.Room.BgmKey;
        public string IntroDialogue => _session.Room.IntroDialogue ?? string.Empty;
        public IReadOnlyList<CombatEnemySlot> EnemySlots => _session.CombatSnapshot.EnemySlots;
        public MapNodeType RewardTier => _session.CombatSnapshot.RewardTier;
        public string BossPhaseProfileId => _session.CombatSnapshot.BossPhaseProfileId;
        public bool IsBossEncounter => _session.CombatSnapshot.IsBossEncounter;
        public IReadOnlyList<CombatRoomRuleDefinition> Rules => _session.Room.CombatPayload.Rules;
        public bool IsCompleted => _session.IsCompleted;

        public CombatRoomUiAdapter(RoomSession session, RoomUiRouter router = null)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (!session.Room.IsCombatRoom || session.CombatSnapshot == null || session.Room.CombatPayload == null)
            {
                throw new ArgumentException(
                    $"CombatRoomUiAdapter requires a combat RoomSession with CombatSnapshot and CombatPayload, got '{session.NodeType}'.",
                    nameof(session));
            }

            _session = session;
            _router = router;
        }

        /// <summary>提交战斗胜负结算。</summary>
        public RoomOutcome CompleteCombat(bool victory)
        {
            if (_router == null)
            {
                throw new InvalidOperationException("CombatRoomUiAdapter requires a RoomUiRouter to complete combat.");
            }

            return _router.CompleteRoom(_session, RoomPlayerAction.ForCombat(victory));
        }
    }
}
