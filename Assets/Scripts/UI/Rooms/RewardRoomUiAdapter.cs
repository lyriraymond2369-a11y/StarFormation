using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.UI.Rooms
{
    /// <summary>
    /// T29.3 奖励房间 UI 适配器：
    /// - 当存在 <see cref="DialogueTreeDefinition"/> 时提取开场对话序列供 <see cref="RewardPageView.ShowIntroDialogueBeforeRewards"/> 播放；
    /// - 提交 ClaimReward / SkipReward 给 <see cref="RoomUiRouter.CompleteRoom"/> 并透传 <see cref="RewardRoomPayload"/> 字段。
    /// </summary>
    public sealed class RewardRoomUiAdapter
    {
        private readonly RoomSession _session;
        private readonly RoomUiRouter _router;

        public RoomSession Session => _session;
        public RewardRoomPayload Payload => _session.RewardData;
        public string RoomId => _session.Room.RoomId;
        public string RoomTitle => _session.Room.DisplayName;
        public int BuffChoiceCount => Payload.BuffChoiceCount;
        public double RelicChance => Payload.RelicChance;
        public int CurrencyMin => Payload.CurrencyMin;
        public int CurrencyMax => Payload.CurrencyMax;
        public int RolledCurrency => _session.RolledCurrency;
        public bool RolledRelicEligible => _session.RolledRelicEligible;
        public bool AllowSkip => Payload.AllowSkip;
        public bool HasDialogueTree => Payload.HasDialogueTree;
        public bool IsCompleted => _session.IsCompleted;

        public RewardRoomUiAdapter(RoomSession session, RoomUiRouter router)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (router == null)
            {
                throw new ArgumentNullException(nameof(router));
            }

            if (session.NodeType != MapNodeType.Reward || session.RewardData == null)
            {
                throw new ArgumentException(
                    $"RewardRoomUiAdapter requires a Reward RoomSession with RewardData, got '{session.NodeType}'.",
                    nameof(session));
            }

            _session = session;
            _router = router;
        }

        /// <summary>
        /// 提取开场对话序列：优先扁平化无分支对话树，若缺失或为空则回退至对话树起始节点或 <see cref="RoomDefinition.IntroDialogue"/>。
        /// </summary>
        public IReadOnlyList<string> ExtractIntroDialogueLines()
        {
            if (Payload.HasDialogueTree)
            {
                IReadOnlyList<string> flattened = DialogueTreeNavigator.FlattenLinearLines(Payload.DialogueTree);
                if (flattened.Count > 0)
                {
                    return flattened;
                }

                if (Payload.DialogueTree.TryGetNode(Payload.DialogueTree.StartNodeId, out DialogueNodeDefinition startNode)
                    && !string.IsNullOrWhiteSpace(startNode.Text))
                {
                    return new[] { startNode.Text };
                }
            }

            if (!string.IsNullOrWhiteSpace(_session.Room.IntroDialogue))
            {
                return new[] { _session.Room.IntroDialogue };
            }

            return Array.Empty<string>();
        }

        /// <summary>提交领取奖励结算并透传奖励载荷。</summary>
        public RoomOutcome ClaimReward(string selectedRewardId = null)
        {
            return _router.CompleteRoom(_session, RoomPlayerAction.ForRewardClaim(selectedRewardId));
        }

        /// <summary>提交跳过奖励结算（若房间配置 allowSkip == false 将由核心处理器抛出异常）。</summary>
        public RoomOutcome SkipReward()
        {
            return _router.CompleteRoom(_session, RoomPlayerAction.ForRewardSkip());
        }
    }
}
