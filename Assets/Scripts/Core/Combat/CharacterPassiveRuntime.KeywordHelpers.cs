using System;
using System.Collections.Generic;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    public sealed partial class CharacterPassiveRuntime
    {
        /// <summary>
        /// 从指定文案中提取所有有效【生命提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractHpBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.HpBoost)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【暴击提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractCritRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.CritRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【伤害提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractDamageUpPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.DamageUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【破击提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractPierceRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.PierceRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【受伤降低-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractDamageTakenDownPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.DamageTakenDown)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【格挡强化-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractBlockRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.BlockRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 检测文案中是否声明了对指定词条的免疫（如“免疫【点数汲取】【点数降低】”、“免疫【点数汲取】、【点数降低】”）。
        /// </summary>
        public static bool HasImmunityToKeyword(string text, string keywordName)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            string targetKeyword = keywordName.Trim();
            int searchIndex = 0;
            while (searchIndex < text.Length)
            {
                int immunePos = text.IndexOf("免疫", searchIndex, StringComparison.Ordinal);
                if (immunePos < 0)
                {
                    return false;
                }

                int cursor = immunePos + 2;
                while (cursor < text.Length)
                {
                    char c = text[cursor];
                    if (char.IsWhiteSpace(c) || c == '、' || c == '/' || c == '和' || c == '与' || c == '及')
                    {
                        cursor++;
                        continue;
                    }

                    if (c == '【')
                    {
                        int closeIndex = text.IndexOf('】', cursor + 1);
                        if (closeIndex < 0)
                        {
                            break;
                        }

                        string tokenContent = text.Substring(cursor + 1, closeIndex - cursor - 1).Trim();
                        if (StringComparer.Ordinal.Equals(tokenContent, targetKeyword))
                        {
                            return true;
                        }

                        cursor = closeIndex + 1;
                        continue;
                    }

                    break;
                }

                searchIndex = immunePos + 2;
            }

            return false;
        }

        /// <summary>
        /// 通用常驻【暴击提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyCritRateBoostPercent"/> 常驻提升暴击率，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyCritRateBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyCritRateBoostPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string critTag = $"暴击提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { critTag }
                : new[] { sourcePassiveTag, critTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? critTag
                    : $"{sourcePassiveTag} {critTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用常驻【伤害提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyDamageUpPercent"/> 常驻提升造成伤害比例，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyDamageUp(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyDamageUpPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string dmgTag = $"伤害提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { dmgTag }
                : new[] { sourcePassiveTag, dmgTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? dmgTag
                    : $"{sourcePassiveTag} {dmgTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用常驻【受伤降低-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyDamageTakenDownPercent"/> 叠加受击减伤比例，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyDamageTakenDown(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyDamageTakenDownPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string tag = $"受伤降低-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { tag }
                : new[] { sourcePassiveTag, tag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? tag
                    : $"{sourcePassiveTag} {tag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用【破击提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyPierceRateBoostPercent"/> 常驻提升破击率，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyPierceRateBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyPierceRateBoostPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string pierceTag = $"破击提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { pierceTag }
                : new[] { sourcePassiveTag, pierceTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? pierceTag
                    : $"{sourcePassiveTag} {pierceTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用【生命提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyHpBoostPercent"/> 同步提升 MaxHp 与 CurrentHp，
        /// 并发出携带最新 RemainingHp / MaxHp / ShieldAmount / ShieldMax 的 BuffTriggered 事件。
        /// </summary>
        public static int ApplyHpBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0;
            }

            int appliedDelta = target.ApplyHpBoostPercent(percent);
            if (appliedDelta <= 0)
            {
                return 0;
            }

            string hpBoostTag = $"生命提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { hpBoostTag }
                : new[] { sourcePassiveTag, hpBoostTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? $"{hpBoostTag} +{appliedDelta}"
                    : $"{sourcePassiveTag} 生命+{appliedDelta}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: appliedDelta,
                finalAmount: appliedDelta,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 计算【灵盾-X】的护盾数值：按目标最大生命值的 X% 四舍五入（AwayFromZero）。
        /// </summary>
        public static int CalculateSpiritShieldAmount(int maxHp, int percent)
        {
            if (maxHp <= 0 || percent <= 0)
            {
                return 0;
            }

            return (int)Math.Round(maxHp * (percent / 100.0), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 通用【灵盾-X】加盾结算辅助方法：
        /// 对存活目标施加按最大生命值百分比计算的护盾，并发出携带最新 ShieldAmount / ShieldMax 的 BuffTriggered 事件。
        /// </summary>
        public static int ApplySpiritShield(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0;
            }

            int shieldGain = CalculateSpiritShieldAmount(target.MaxHp, percent);
            if (shieldGain <= 0)
            {
                return 0;
            }

            int actualGained = CombatEffectExecutor.AddShield(target, shieldGain);
            if (actualGained <= 0)
            {
                return 0;
            }

            string spiritShieldTag = $"灵盾-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { spiritShieldTag }
                : new[] { sourcePassiveTag, spiritShieldTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? $"{spiritShieldTag} +{actualGained}"
                    : $"{sourcePassiveTag} 灵盾+{actualGained}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: shieldGain,
                finalAmount: actualGained,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return actualGained;
        }
    }
}
