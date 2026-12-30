using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Character;
using StarGrid.Core.Effects;

namespace StarGrid.Core.Combat
{
    public sealed partial class CharacterPassiveRuntime
    {
        private static void GrantStructuredKeyword(
            string keyword,
            double? value,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase effectTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            if (CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(keyword))
            {
                // 速度提升/降低仅允许战斗开始时（roundIndex <= 0）生效，战斗进行中严禁动态获得
                if (roundIndex > 0)
                {
                    return;
                }

                int speedAmount = value.HasValue
                    ? Math.Max(0, (int)Math.Round(value.Value, MidpointRounding.AwayFromZero))
                    : 0;
                if (speedAmount > 0)
                {
                    string normalizedName = StringComparer.Ordinal.Equals(keyword, "kw_spd_down")
                        ? "速度降低"
                        : (StringComparer.Ordinal.Equals(keyword, "kw_spd_up") ? "速度提升" : keyword);
                    CombatEffectExecutor.ApplyParsedKeywordStatus(
                        new[] { effectTarget },
                        normalizedName,
                        speedAmount,
                        onApplied: (target, appliedKw, raw, final) => EmitStructuredBuffEvent(
                            roundIndex,
                            turnIndex,
                            firstMover,
                            actor,
                            target,
                            raw,
                            final,
                            BuildStructuredTags(sourceSkillTag, $"{appliedKw}-{raw}"),
                            BuildStructuredDetail(sourceSkillTag, $"{appliedKw}-{raw}"),
                            emitEvent));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数储备"))
            {
                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "点数储备",
                    1,
                    onApplied: (target, _, raw, final) => EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        target,
                        raw,
                        final,
                        BuildStructuredTags(sourceSkillTag, "点数储备"),
                        BuildStructuredDetail(sourceSkillTag, "点数储备"),
                        emitEvent));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数汲取")
                || keyword.StartsWith("点数汲取-", StringComparison.Ordinal))
            {
                int drainAmount = ParseStructuredPointDrainAmount(keyword, value);
                if (drainAmount <= 0
                    || actor == null
                    || !IsUnitAlive(actor)
                    || effectTarget == null
                    || effectTarget.IsImmuneToPointDrain)
                {
                    return;
                }

                UltimatePointEffectResult drainResult = EffectResolver.ResolvePointDrain(actor, effectTarget, drainAmount);
                string drainTag = $"点数汲取-{drainAmount}";
                EmitStructuredBuffEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    drainAmount,
                    drainResult.SourcePointsGained,
                    BuildStructuredTags(sourceSkillTag, drainTag),
                    BuildStructuredDetail(sourceSkillTag, drainTag),
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "连携"))
            {
                triggerAssistAttack?.Invoke(effectTarget, null);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, CombatEffectExecutor.CutInKeywordDisplayName)
                || StringComparer.Ordinal.Equals(keyword, CombatEffectExecutor.CutInKeywordId))
            {
                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    CombatEffectExecutor.CutInKeywordDisplayName,
                    1,
                    onApplied: (target, _, raw, final) => EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        target,
                        raw,
                        final,
                        BuildStructuredTags(sourceSkillTag, CombatEffectExecutor.CutInKeywordDisplayName),
                        BuildStructuredDetail(sourceSkillTag, CombatEffectExecutor.CutInKeywordDisplayName),
                        emitEvent));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "连携储备"))
            {
                int stacks = value.HasValue
                    ? Math.Max(1, (int)Math.Round(value.Value, MidpointRounding.AwayFromZero))
                    : 1;
                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "连携储备",
                    stacks,
                    onApplied: (target, _, raw, added) => EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        target,
                        raw,
                        added,
                        BuildStructuredTags(sourceSkillTag, "连携储备"),
                        string.IsNullOrWhiteSpace(sourceSkillTag)
                            ? $"连携储备 +{added}"
                            : $"{sourceSkillTag} 连携储备+{added}",
                        emitEvent));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "枷锁抵抗"))
            {
                int stacks = value.HasValue
                    ? Math.Max(1, (int)Math.Round(value.Value, MidpointRounding.AwayFromZero))
                    : 1;
                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "枷锁抵抗",
                    stacks,
                    onApplied: (target, _, raw, added) => EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        target,
                        raw,
                        added,
                        BuildStructuredTags(sourceSkillTag, "枷锁抵抗"),
                        string.IsNullOrWhiteSpace(sourceSkillTag)
                            ? $"枷锁抵抗 +{added}"
                            : $"{sourceSkillTag} 枷锁抵抗+{added}",
                        emitEvent));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "灵力枷锁"))
            {
                if (applySpiritShackle != null)
                {
                    applySpiritShackle(actor, effectTarget);
                    return;
                }

                bool hadResist = effectTarget.ShackleResistStacks > 0;
                bool applied = effectTarget.ApplySpiritShackle();
                if (!applied && hadResist)
                {
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        0,
                        0,
                        new[] { "枷锁抵抗", "灵力枷锁" },
                        "枷锁抵抗",
                        emitEvent);
                }
                else if (applied)
                {
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        1,
                        1,
                        BuildStructuredTags(sourceSkillTag, "灵力枷锁"),
                        BuildStructuredDetail(sourceSkillTag, "灵力枷锁"),
                        emitEvent);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数获取")
                || keyword.StartsWith("点数获取-", StringComparison.Ordinal))
            {
                int gainAmount = ParseStructuredKeywordIntAmount(keyword, "点数获取-", value, defaultAmount: 1);
                if (gainAmount <= 0)
                {
                    return;
                }

                int gained = CombatEffectExecutor.ModifyPoints(effectTarget, gainAmount);
                string gainTag = $"点数获取-{gainAmount}";
                EmitStructuredBuffEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    gainAmount,
                    gained,
                    BuildStructuredTags(sourceSkillTag, gainTag),
                    BuildStructuredDetail(sourceSkillTag, gainTag),
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数降低")
                || keyword.StartsWith("点数降低-", StringComparison.Ordinal))
            {
                int lossAmount = ParseStructuredKeywordIntAmount(keyword, "点数降低-", value, defaultAmount: 1);
                if (lossAmount <= 0 || effectTarget.IsImmuneToPointLoss)
                {
                    return;
                }

                int signedDelta = CombatEffectExecutor.ModifyPoints(effectTarget, -lossAmount);
                int actualLost = Math.Max(0, -signedDelta);
                string lossTag = $"点数降低-{lossAmount}";
                EmitStructuredBuffEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    lossAmount,
                    actualLost,
                    BuildStructuredTags(sourceSkillTag, lossTag),
                    BuildStructuredDetail(sourceSkillTag, lossTag),
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "疗愈衰减")
                || keyword.StartsWith("疗愈衰减-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "疗愈衰减-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyHealReductionPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string healRedTag = $"疗愈衰减-{percent}";
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        percent,
                        appliedPercent,
                        BuildStructuredTags(sourceSkillTag, healRedTag),
                        BuildStructuredDetail(sourceSkillTag, healRedTag),
                        emitEvent);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "隐身"))
            {
                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "隐身",
                    1,
                    onApplied: (target, _, raw, final) =>
                    {
                        if (target.IsStealthed)
                        {
                            EmitStructuredBuffEvent(
                                roundIndex,
                                turnIndex,
                                firstMover,
                                actor,
                                target,
                                raw,
                                final,
                                BuildStructuredTags(sourceSkillTag, "隐身"),
                                BuildStructuredDetail(sourceSkillTag, "隐身"),
                                emitEvent,
                                includeElementStateSnapshot: true);
                        }
                    });
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命恢复")
                || keyword.StartsWith("生命恢复-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "生命恢复-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double ratio = percent / 100.0;
                int rawHeal = ElementReactionResolver.ScaleReactionAmount(effectTarget.MaxHp, ratio);
                int actualHeal = CombatEffectExecutor.HealUnitByMaxHpPercent(effectTarget, ratio);
                string regenTag = $"生命恢复-{percent}";
                EmitStructuredHealEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    rawHeal,
                    actualHeal,
                    BuildStructuredTags(sourceSkillTag, regenTag),
                    string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"生命恢复 +{actualHeal}"
                        : $"{sourceSkillTag} 生命恢复+{actualHeal}",
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "暴击蓄力")
                || keyword.StartsWith("暴击蓄力-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "暴击蓄力-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "暴击蓄力",
                    percent,
                    onApplied: (target, _, raw, final) =>
                    {
                        string critChargeTag = $"暴击蓄力-{raw}";
                        EmitStructuredBuffEvent(
                            roundIndex,
                            turnIndex,
                            firstMover,
                            actor,
                            target,
                            raw,
                            final,
                            BuildStructuredTags(sourceSkillTag, critChargeTag),
                            BuildStructuredDetail(sourceSkillTag, critChargeTag),
                            emitEvent);
                    });
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "受伤提升")
                || keyword.StartsWith("受伤提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "受伤提升-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyDamageTakenUpPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string vulnTag = $"受伤提升-{percent}";
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        percent,
                        appliedPercent,
                        BuildStructuredTags(sourceSkillTag, vulnTag),
                        BuildStructuredDetail(sourceSkillTag, vulnTag),
                        emitEvent);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "灵盾")
                || keyword.StartsWith("灵盾-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "灵盾-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplySpiritShield(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命补给")
                || keyword.StartsWith("生命补给-", StringComparison.Ordinal))
            {
                int healAmount = ParseStructuredKeywordIntAmount(keyword, "生命补给-", value, defaultAmount: 0);
                if (healAmount <= 0)
                {
                    return;
                }

                int actualHeal = CombatEffectExecutor.HealUnit(effectTarget, healAmount);
                string supplyTag = $"生命补给-{healAmount}";
                EmitStructuredHealEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    healAmount,
                    actualHeal,
                    BuildStructuredTags(sourceSkillTag, supplyTag),
                    string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"生命补给 +{actualHeal}"
                        : $"{sourceSkillTag} 生命补给+{actualHeal}",
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "护盾")
                || keyword.StartsWith("护盾-", StringComparison.Ordinal))
            {
                int shieldAmount = ParseStructuredKeywordIntAmount(keyword, "护盾-", value, defaultAmount: 0);
                if (shieldAmount <= 0)
                {
                    return;
                }

                int actualShield = CombatEffectExecutor.AddShield(effectTarget, shieldAmount);
                string shieldTag = $"护盾-{shieldAmount}";
                EmitStructuredBuffEvent(
                    roundIndex,
                    turnIndex,
                    firstMover,
                    actor,
                    effectTarget,
                    shieldAmount,
                    actualShield,
                    BuildStructuredTags(sourceSkillTag, shieldTag),
                    string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"护盾 +{actualShield}"
                        : $"{sourceSkillTag} 护盾+{actualShield}",
                    emitEvent);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "伤害提升")
                || keyword.StartsWith("伤害提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "伤害提升-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyDamageUp(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "受伤降低")
                || keyword.StartsWith("受伤降低-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "受伤降低-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyDamageTakenDown(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命提升")
                || keyword.StartsWith("生命提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "生命提升-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyHpBoost(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "格挡强化")
                || keyword.StartsWith("格挡强化-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "格挡强化-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyBlockRateBoostPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string blockUpTag = $"格挡强化-{percent}";
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        percent,
                        appliedPercent,
                        BuildStructuredTags(sourceSkillTag, blockUpTag),
                        BuildStructuredDetail(sourceSkillTag, blockUpTag),
                        emitEvent);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "死亡复生")
                || keyword.StartsWith("死亡复生-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "死亡复生-", value, defaultAmount: 100);
                if (percent <= 0)
                {
                    return;
                }

                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "死亡复生",
                    percent,
                    onApplied: (target, _, raw, _) =>
                    {
                        string reviveTag = $"死亡复生-{raw}";
                        EmitStructuredBuffEvent(
                            roundIndex,
                            turnIndex,
                            firstMover,
                            actor,
                            target,
                            raw,
                            target.DeathReviveStacks,
                            BuildStructuredTags(sourceSkillTag, reviveTag),
                            BuildStructuredDetail(sourceSkillTag, reviveTag),
                            emitEvent);
                    });
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "战役激增")
                || keyword.StartsWith("战役激增-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "战役激增-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "战役激增",
                    percent,
                    onApplied: (target, _, raw, final) =>
                    {
                        string surgeTag = $"战役激增-{raw}";
                        EmitStructuredBuffEvent(
                            roundIndex,
                            turnIndex,
                            firstMover,
                            actor,
                            target,
                            raw,
                            final,
                            BuildStructuredTags(sourceSkillTag, surgeTag),
                            BuildStructuredDetail(sourceSkillTag, surgeTag),
                            emitEvent);
                    });
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "回合获取")
                || keyword.StartsWith("回合获取-", StringComparison.Ordinal))
            {
                int turns = ParseStructuredKeywordIntAmount(keyword, "回合获取-", value, defaultAmount: 1);
                if (turns <= 0)
                {
                    return;
                }

                CombatEffectExecutor.ApplyParsedKeywordStatus(
                    new[] { effectTarget },
                    "回合获取",
                    turns,
                    onApplied: (target, _, raw, added) =>
                    {
                        string extraTurnTag = $"回合获取-{raw}";
                        EmitStructuredBuffEvent(
                            roundIndex,
                            turnIndex,
                            firstMover,
                            actor,
                            target,
                            raw,
                            added,
                            BuildStructuredTags(sourceSkillTag, extraTurnTag),
                            BuildStructuredDetail(sourceSkillTag, extraTurnTag),
                            emitEvent);
                    });
                return;
            }

            if (keyword.StartsWith("集中-", StringComparison.Ordinal))
            {
                string modeSuffix = keyword.Substring("集中-".Length).Trim();
                FocusMode focusMode = FocusMode.None;
                if (StringComparer.Ordinal.Equals(modeSuffix, "全体"))
                {
                    focusMode = FocusMode.All;
                }
                else if (StringComparer.Ordinal.Equals(modeSuffix, "横向"))
                {
                    focusMode = FocusMode.Horizontal;
                }
                else if (StringComparer.Ordinal.Equals(modeSuffix, "纵向"))
                {
                    focusMode = FocusMode.Vertical;
                }

                if (focusMode != FocusMode.None)
                {
                    CharacterBase.ApplyTeamFocus(effectTarget, focusMode, allyTeamUnits);
                    if (focusMode == FocusMode.All
                        && (IsPanYanHuangJin(actor) || StringComparer.Ordinal.Equals(sourceSkillTag, "鎏金敕令"))
                        && ReferenceEquals(effectTarget, actor))
                    {
                        effectTarget.SetFocusClearsOnShieldDepleted(true);
                    }

                    string focusTag = $"集中-{modeSuffix}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "集中", focusTag }
                        : new[] { sourceSkillTag, "集中", focusTag };
                    EmitStructuredBuffEvent(
                        roundIndex,
                        turnIndex,
                        firstMover,
                        actor,
                        effectTarget,
                        1,
                        1,
                        tags,
                        BuildStructuredDetail(sourceSkillTag, focusTag),
                        emitEvent,
                        includeElementStateSnapshot: true);
                }
            }
        }

        private static string[] BuildStructuredTags(string sourceSkillTag, string keywordTag)
        {
            return string.IsNullOrWhiteSpace(sourceSkillTag)
                ? new[] { keywordTag }
                : new[] { sourceSkillTag, keywordTag };
        }

        private static string BuildStructuredDetail(string sourceSkillTag, string keywordTag)
        {
            return string.IsNullOrWhiteSpace(sourceSkillTag)
                ? keywordTag
                : $"{sourceSkillTag} {keywordTag}";
        }

        private static void EmitStructuredBuffEvent(
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            ICharacterBase actor,
            ICharacterBase target,
            int rawAmount,
            int finalAmount,
            IReadOnlyList<string> triggerTags,
            string detailText,
            Action<BattleCombatEvent> emitEvent,
            bool includeElementStateSnapshot = false)
        {
            if (emitEvent == null)
            {
                return;
            }

            if (includeElementStateSnapshot)
            {
                emitEvent(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: rawAmount,
                    finalAmount: finalAmount,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: triggerTags,
                    detailText: detailText,
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.AttachedElement,
                    targetIsFrozen: target.IsFrozen,
                    targetIsStealthed: target.IsStealthed,
                    targetIsFocused: target.HasFocus,
                    targetIsShackled: target.IsSpiritShackled));
                return;
            }

            emitEvent(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: rawAmount,
                finalAmount: finalAmount,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                detailText: detailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));
        }

        private static void EmitStructuredHealEvent(
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            ICharacterBase actor,
            ICharacterBase target,
            int rawAmount,
            int finalAmount,
            IReadOnlyList<string> triggerTags,
            string detailText,
            Action<BattleCombatEvent> emitEvent)
        {
            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.Heal,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: rawAmount,
                finalAmount: finalAmount,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                detailText: detailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));
        }

        private static int ParseStructuredKeywordIntAmount(
            string keyword,
            string prefix,
            double? value,
            int defaultAmount)
        {
            if (!string.IsNullOrEmpty(keyword) && keyword.StartsWith(prefix, StringComparison.Ordinal))
            {
                string suffix = keyword.Substring(prefix.Length).Trim();
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed > 0 ? parsed : 0;
                }
            }

            if (value.HasValue)
            {
                int rounded = (int)Math.Round(value.Value, MidpointRounding.AwayFromZero);
                return rounded > 0 ? rounded : 0;
            }

            return defaultAmount;
        }

        private static int ParseStructuredPointDrainAmount(string keyword, double? value)
        {
            const string Prefix = "点数汲取-";
            if (!string.IsNullOrEmpty(keyword) && keyword.StartsWith(Prefix, StringComparison.Ordinal))
            {
                string suffix = keyword.Substring(Prefix.Length).Trim();
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed > 0 ? parsed : 0;
                }
            }

            if (value.HasValue)
            {
                int rounded = (int)Math.Round(value.Value, MidpointRounding.AwayFromZero);
                return rounded > 0 ? rounded : 0;
            }

            return 1;
        }
    }
}
