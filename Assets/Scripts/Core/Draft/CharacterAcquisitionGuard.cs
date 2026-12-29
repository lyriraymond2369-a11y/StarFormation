using System;
using System.Collections.Generic;
using StarGrid.Core;

namespace StarGrid.Core.Draft
{
    /// <summary>
    /// 角色获取渠道枚举（T61 主线 4：全渠道硬收口单一事实源）。
    /// 仅放行：开局 4 轮选角（OpeningDraft）、战后选角（PostBattleDraft）以及显式携带特殊词条的 Event（EventSpecial）。
    /// 其余渠道（Shop / Reward / Rest / EventPlain）一律硬拦截。
    /// </summary>
    public enum CharacterAcquisitionSource
    {
        /// <summary>开局 4 次「3 选 1」选角（仅限第 1..4 轮）。</summary>
        OpeningDraft = 0,

        /// <summary>战斗（Battle / Elite / Boss）胜利结算后的 1 次「3 选 1」或跳过。</summary>
        PostBattleDraft = 1,

        /// <summary>显式携带特殊招募词条（allow_recruit / grant_character）的特殊事件。</summary>
        EventSpecial = 2,

        /// <summary>商店渠道（硬拦截，禁止直接购买或发放角色）。</summary>
        Shop = 3,

        /// <summary>普通奖励节点 / 奖励池渠道（硬拦截，禁止直接发放角色）。</summary>
        Reward = 4,

        /// <summary>休整节点渠道（硬拦截，禁止发放角色）。</summary>
        Rest = 5,

        /// <summary>未携带特殊招募词条的普通事件渠道（硬拦截）。</summary>
        EventPlain = 6
    }

    /// <summary>
    /// 角色获取守卫拦截原因分类。
    /// </summary>
    public enum CharacterAcquisitionDenialReason
    {
        None = 0,
        ChannelLockedShop = 1,
        ChannelLockedReward = 2,
        ChannelLockedRest = 3,
        ChannelLockedPlainEvent = 4,
        MissingSpecialEventTag = 5,
        OpeningDraftRoundOutOfRange = 6,
        NotInPostBattlePhase = 7,
        InvalidUnitId = 8,
        DuplicateUnitAlreadyOwned = 9,
        UnknownSource = 10
    }

    /// <summary>
    /// 角色获取校验上下文（不可变，纯 C# 零 UnityEngine 依赖）。
    /// </summary>
    public sealed class CharacterAcquisitionContext
    {
        public CharacterAcquisitionSource Source { get; }

        /// <summary>开局选角轮次（1-based，合法范围 1..4；仅 OpeningDraft 使用）。</summary>
        public int? OpeningDraftRoundIndex { get; }

        /// <summary>是否处于战斗胜利结算阶段（仅 PostBattleDraft 使用）。</summary>
        public bool IsPostBattleSettlement { get; }

        /// <summary>事件携带的标签/词条集合（仅 EventSpecial / EventPlain 校验特殊招募词条使用）。</summary>
        public IReadOnlyList<string> EventTags { get; }

        public CharacterAcquisitionContext(
            CharacterAcquisitionSource source,
            int? openingDraftRoundIndex = null,
            bool isPostBattleSettlement = false,
            IEnumerable<string> eventTags = null)
        {
            Source = source;
            OpeningDraftRoundIndex = openingDraftRoundIndex;
            IsPostBattleSettlement = isPostBattleSettlement;
            EventTags = NormalizeTags(eventTags);
        }

        public static CharacterAcquisitionContext ForOpeningDraft(int roundNumber)
        {
            return new CharacterAcquisitionContext(
                CharacterAcquisitionSource.OpeningDraft,
                openingDraftRoundIndex: roundNumber);
        }

        public static CharacterAcquisitionContext ForPostBattleDraft(bool isPostBattleSettlement = true)
        {
            return new CharacterAcquisitionContext(
                CharacterAcquisitionSource.PostBattleDraft,
                isPostBattleSettlement: isPostBattleSettlement);
        }

        /// <summary>
        /// 构造事件角色获取上下文：当 <paramref name="eventTags"/> 包含约定的特殊招募词条
        ///（<see cref="CharacterAcquisitionGuard.SpecialEventRecruitTag"/> 或
        /// <see cref="CharacterAcquisitionGuard.SpecialEventGrantCharacterTag"/>）时归类为
        /// <see cref="CharacterAcquisitionSource.EventSpecial"/>，否则归类为
        /// <see cref="CharacterAcquisitionSource.EventPlain"/>。
        /// </summary>
        public static CharacterAcquisitionContext ForEvent(IEnumerable<string> eventTags)
        {
            IReadOnlyList<string> normalized = NormalizeTags(eventTags);
            CharacterAcquisitionSource source = CharacterAcquisitionGuard.HasSpecialRecruitTag(normalized)
                ? CharacterAcquisitionSource.EventSpecial
                : CharacterAcquisitionSource.EventPlain;
            return new CharacterAcquisitionContext(source, eventTags: normalized);
        }

        public static CharacterAcquisitionContext ForEventSpecial(IEnumerable<string> eventTags)
        {
            return new CharacterAcquisitionContext(
                CharacterAcquisitionSource.EventSpecial,
                eventTags: eventTags);
        }

        public static CharacterAcquisitionContext ForShop()
        {
            return new CharacterAcquisitionContext(CharacterAcquisitionSource.Shop);
        }

        public static CharacterAcquisitionContext ForReward()
        {
            return new CharacterAcquisitionContext(CharacterAcquisitionSource.Reward);
        }

        public static CharacterAcquisitionContext ForRest()
        {
            return new CharacterAcquisitionContext(CharacterAcquisitionSource.Rest);
        }

        private static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags)
        {
            if (tags == null)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>();
            foreach (string tag in tags)
            {
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    list.Add(tag.Trim());
                }
            }

            return list.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(list.ToArray());
        }
    }

    /// <summary>
    /// 角色获取守卫判定结果（不可变只读）。
    /// </summary>
    public sealed class CharacterAcquisitionDecision
    {
        public bool IsAllowed { get; }
        public CharacterAcquisitionSource Source { get; }
        public CharacterAcquisitionDenialReason DenialReason { get; }
        public string UnitId { get; }
        public string DiagnosticMessage { get; }

        public CharacterAcquisitionDecision(
            bool isAllowed,
            CharacterAcquisitionSource source,
            CharacterAcquisitionDenialReason denialReason,
            string unitId,
            string diagnosticMessage)
        {
            IsAllowed = isAllowed;
            Source = source;
            DenialReason = denialReason;
            UnitId = string.IsNullOrWhiteSpace(unitId) ? string.Empty : unitId.Trim();
            DiagnosticMessage = diagnosticMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// T61 角色获取全渠道硬收口守卫（纯 C#，零 UnityEngine 依赖）：
    /// - 放行：OpeningDraft（1..4 轮）、PostBattleDraft（战后结算阶段）、EventSpecial（必须显式携带 allow_recruit 或 grant_character）；
    /// - 硬拦截：Shop、普通 Reward、Rest 以及未携带特殊词条的 Event，返回结构化拒绝原因与可读诊断日志。
    /// </summary>
    public static class CharacterAcquisitionGuard
    {
        /// <summary>特殊事件放行角色获取的约定词条常量 1（大小写不敏感）。</summary>
        public const string SpecialEventRecruitTag = "allow_recruit";

        /// <summary>特殊事件放行角色获取的约定词条常量 2（大小写不敏感）。</summary>
        public const string SpecialEventGrantCharacterTag = "grant_character";

        /// <summary>检查单个标签是否为约定的特殊事件角色获取词条。</summary>
        public static bool IsSpecialRecruitTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return false;
            }

            string trimmed = tag.Trim();
            return StringComparer.OrdinalIgnoreCase.Equals(trimmed, SpecialEventRecruitTag)
                || StringComparer.OrdinalIgnoreCase.Equals(trimmed, SpecialEventGrantCharacterTag);
        }

        /// <summary>检查事件标签集合中是否包含至少一个约定的特殊事件角色获取词条。</summary>
        public static bool HasSpecialRecruitTag(IEnumerable<string> tags)
        {
            if (tags == null)
            {
                return false;
            }

            foreach (string tag in tags)
            {
                if (IsSpecialRecruitTag(tag))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 校验一次角色获取请求是否符合全渠道硬收口规则。
        /// </summary>
        public static CharacterAcquisitionDecision Evaluate(
            CharacterAcquisitionContext context,
            string unitId = null,
            IEnumerable<string> ownedUnitIds = null)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            string normalizedUnitId = string.IsNullOrWhiteSpace(unitId) ? string.Empty : unitId.Trim();

            switch (context.Source)
            {
                case CharacterAcquisitionSource.Shop:
                    return Deny(
                        context.Source,
                        CharacterAcquisitionDenialReason.ChannelLockedShop,
                        normalizedUnitId,
                        $"[CharacterAcquisitionGuard] 拦截：商店渠道（Shop）禁止获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");

                case CharacterAcquisitionSource.Reward:
                    return Deny(
                        context.Source,
                        CharacterAcquisitionDenialReason.ChannelLockedReward,
                        normalizedUnitId,
                        $"[CharacterAcquisitionGuard] 拦截：普通奖励渠道（Reward）禁止获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");

                case CharacterAcquisitionSource.Rest:
                    return Deny(
                        context.Source,
                        CharacterAcquisitionDenialReason.ChannelLockedRest,
                        normalizedUnitId,
                        $"[CharacterAcquisitionGuard] 拦截：休整渠道（Rest）禁止获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");

                case CharacterAcquisitionSource.EventPlain:
                    return Deny(
                        context.Source,
                        CharacterAcquisitionDenialReason.ChannelLockedPlainEvent,
                        normalizedUnitId,
                        $"[CharacterAcquisitionGuard] 拦截：普通事件（EventPlain）未携带特殊词条 '{SpecialEventRecruitTag}' / '{SpecialEventGrantCharacterTag}'，禁止获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");

                case CharacterAcquisitionSource.EventSpecial:
                    if (!HasSpecialRecruitTag(context.EventTags))
                    {
                        return Deny(
                            context.Source,
                            CharacterAcquisitionDenialReason.MissingSpecialEventTag,
                            normalizedUnitId,
                            $"[CharacterAcquisitionGuard] 拦截：EventSpecial 缺少显式特殊词条 '{SpecialEventRecruitTag}' 或 '{SpecialEventGrantCharacterTag}'，禁止获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");
                    }

                    break;

                case CharacterAcquisitionSource.OpeningDraft:
                    if (!context.OpeningDraftRoundIndex.HasValue
                        || context.OpeningDraftRoundIndex.Value < 1
                        || context.OpeningDraftRoundIndex.Value > CharacterDraftService.OpeningTotalRounds)
                    {
                        return Deny(
                            context.Source,
                            CharacterAcquisitionDenialReason.OpeningDraftRoundOutOfRange,
                            normalizedUnitId,
                            $"[CharacterAcquisitionGuard] 拦截：开局选角轮次超出合法范围 [1..{CharacterDraftService.OpeningTotalRounds}]（当前：{context.OpeningDraftRoundIndex?.ToString() ?? "null"}）。");
                    }

                    break;

                case CharacterAcquisitionSource.PostBattleDraft:
                    if (!context.IsPostBattleSettlement)
                    {
                        return Deny(
                            context.Source,
                            CharacterAcquisitionDenialReason.NotInPostBattlePhase,
                            normalizedUnitId,
                            $"[CharacterAcquisitionGuard] 拦截：当前不处于战后结算阶段，禁止通过 PostBattleDraft 获取角色（目标：{FormatUnitLabel(normalizedUnitId)}）。");
                    }

                    break;

                default:
                    return Deny(
                        context.Source,
                        CharacterAcquisitionDenialReason.UnknownSource,
                        normalizedUnitId,
                        $"[CharacterAcquisitionGuard] 拦截：未知角色获取渠道 '{context.Source}'。");
            }

            if (!string.IsNullOrEmpty(normalizedUnitId) && ownedUnitIds != null)
            {
                foreach (string ownedId in ownedUnitIds)
                {
                    if (!string.IsNullOrWhiteSpace(ownedId)
                        && StringComparer.Ordinal.Equals(ownedId.Trim(), normalizedUnitId))
                    {
                        return Deny(
                            context.Source,
                            CharacterAcquisitionDenialReason.DuplicateUnitAlreadyOwned,
                            normalizedUnitId,
                            $"[CharacterAcquisitionGuard] 拦截：角色 '{normalizedUnitId}' 已在当前持有池中，跳过重复添加。");
                    }
                }
            }

            return new CharacterAcquisitionDecision(
                isAllowed: true,
                source: context.Source,
                denialReason: CharacterAcquisitionDenialReason.None,
                unitId: normalizedUnitId,
                diagnosticMessage: $"[CharacterAcquisitionGuard] 放行：渠道 {context.Source} 允许获取角色 {FormatUnitLabel(normalizedUnitId)}。");
        }

        /// <summary>
        /// 经由硬收口守卫校验后，将角色模板加入指定 <see cref="SpriteDraftService"/> 持有池；
        /// 被拦截时绝不修改持有池，并通过 <paramref name="diagnosticSink"/> 输出诊断信息。
        /// </summary>
        public static bool TryAcquireUnit(
            SpriteDraftService rosterService,
            UnitTemplate candidate,
            CharacterAcquisitionContext context,
            out CharacterAcquisitionDecision decision,
            Action<string> diagnosticSink = null)
        {
            if (rosterService == null)
            {
                throw new ArgumentNullException(nameof(rosterService));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            if (candidate == null)
            {
                decision = Deny(
                    context.Source,
                    CharacterAcquisitionDenialReason.InvalidUnitId,
                    string.Empty,
                    "[CharacterAcquisitionGuard] 拦截：候选角色模板为空。");
                diagnosticSink?.Invoke(decision.DiagnosticMessage);
                return false;
            }

            var ownedIds = new string[rosterService.Roster.Count];
            for (int i = 0; i < rosterService.Roster.Count; i++)
            {
                ownedIds[i] = rosterService.Roster[i].UnitId;
            }

            decision = Evaluate(context, candidate.UnitId, ownedIds);
            if (!decision.IsAllowed)
            {
                diagnosticSink?.Invoke(decision.DiagnosticMessage);
                return false;
            }

            bool added = rosterService.TryAddToPool(candidate);
            if (!added)
            {
                decision = Deny(
                    context.Source,
                    CharacterAcquisitionDenialReason.DuplicateUnitAlreadyOwned,
                    candidate.UnitId,
                    $"[CharacterAcquisitionGuard] 拦截：角色 '{candidate.UnitId}' 已存在于备战池中。");
                diagnosticSink?.Invoke(decision.DiagnosticMessage);
                return false;
            }

            return true;
        }

        private static CharacterAcquisitionDecision Deny(
            CharacterAcquisitionSource source,
            CharacterAcquisitionDenialReason reason,
            string unitId,
            string message)
        {
            return new CharacterAcquisitionDecision(
                isAllowed: false,
                source: source,
                denialReason: reason,
                unitId: unitId,
                diagnosticMessage: message);
        }

        private static string FormatUnitLabel(string unitId)
        {
            return string.IsNullOrEmpty(unitId) ? "<未指定>" : unitId;
        }
    }
}
