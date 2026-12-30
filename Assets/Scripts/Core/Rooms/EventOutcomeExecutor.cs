using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 事件房间结算执行报告（不可变只读，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class EventOutcomeExecutionReport
    {
        public int TotalHealed { get; }
        public int TotalDamage { get; }
        public int CurrencyDelta { get; }
        public int FinalCurrency { get; }
        public IReadOnlyList<string> GrantedBuffIds { get; }
        public IReadOnlyList<string> GrantedRelicIds { get; }
        public IReadOnlyList<string> GrantedCharacterIds { get; }
        public string RedirectTargetRoomId { get; }
        public bool HasRedirect => !string.IsNullOrEmpty(RedirectTargetRoomId);
        public IReadOnlyList<string> Warnings { get; }

        public EventOutcomeExecutionReport(
            int totalHealed,
            int totalDamage,
            int currencyDelta,
            int finalCurrency,
            IReadOnlyList<string> grantedBuffIds,
            IReadOnlyList<string> grantedRelicIds,
            string redirectTargetRoomId,
            IReadOnlyList<string> warnings,
            IReadOnlyList<string> grantedCharacterIds = null)
        {
            TotalHealed = totalHealed;
            TotalDamage = totalDamage;
            CurrencyDelta = currencyDelta;
            FinalCurrency = finalCurrency;
            GrantedBuffIds = grantedBuffIds ?? Array.Empty<string>();
            GrantedRelicIds = grantedRelicIds ?? Array.Empty<string>();
            GrantedCharacterIds = grantedCharacterIds ?? Array.Empty<string>();
            RedirectTargetRoomId = string.IsNullOrWhiteSpace(redirectTargetRoomId) ? null : redirectTargetRoomId.Trim();
            Warnings = warnings ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// T49 / T56 事件房间统一结算执行器（纯 C#，零 UnityEngine 依赖）：
    /// - 复用 <see cref="NarrativeConditionEvaluator"/> 求值选项前置条件（`conditionTags` 与旧 `requirementTag`）；
    /// - 复用 <see cref="CombatEffectExecutor"/> 结算编队恢复（`HealPercent`）与反噬伤害（`DamagePercent`），
    ///   并落地永久 Buff（`GrantBuff`）、遗物背包（`GrantRelic`）、星尘货币（`ModifyCurrency`）与隐藏战斗重定向（`RedirectToRoom`）。
    /// </summary>
    public static class EventOutcomeExecutor
    {
        /// <summary>
        /// 复用 <see cref="NarrativeConditionEvaluator"/> 求值对话树选项的前置条件。
        /// </summary>
        public static NarrativeConditionResult EvaluateChoiceConditions(
            DialogueChoiceNode choice,
            NarrativeEvaluationContext narrativeContext)
        {
            if (choice == null)
            {
                throw new ArgumentNullException(nameof(choice));
            }

            return NarrativeConditionEvaluator.Evaluate(
                narrativeContext,
                choice.ConditionTags,
                choice.RequirementTag);
        }

        /// <summary>
        /// 复用 <see cref="NarrativeConditionEvaluator"/> 求值传统事件选项的前置条件。
        /// </summary>
        public static NarrativeConditionResult EvaluateChoiceConditions(
            EventChoiceDefinition choice,
            NarrativeEvaluationContext narrativeContext)
        {
            if (choice == null)
            {
                throw new ArgumentNullException(nameof(choice));
            }

            return NarrativeConditionEvaluator.Evaluate(
                narrativeContext,
                choice.ConditionTags,
                choice.RequirementTag);
        }

        /// <summary>
        /// 先按 <see cref="NarrativeConditionEvaluator"/> 校验对话树选项条件，满足时再结算 <see cref="DialogueChoiceNode.Outcomes"/>；
        /// 条件不满足时返回 <c>false</c> 且不产生任何状态变更。
        /// 若包含 <see cref="EventOutcomeKind.GrantCharacter"/>，必须携带特殊招募词条（<c>allow_recruit</c> / <c>grant_character</c>），
        /// 否则经由 <see cref="CharacterAcquisitionGuard"/> 硬拦截且不向队伍追加角色。
        /// </summary>
        public static bool TryExecuteChoice(
            DialogueChoiceNode choice,
            NarrativeEvaluationContext narrativeContext,
            IReadOnlyList<ICharacterBase> partyUnits,
            BuffSystem buffSystem,
            RelicInventory relicInventory,
            ref int currency,
            out EventOutcomeExecutionReport report,
            out NarrativeConditionResult conditionResult,
            RelicCatalog relicCatalog = null,
            SpriteDraftService rosterService = null,
            CharacterTemplateCatalog characterCatalog = null,
            IEnumerable<string> eventSpecialTags = null)
        {
            if (choice == null)
            {
                throw new ArgumentNullException(nameof(choice));
            }

            conditionResult = EvaluateChoiceConditions(choice, narrativeContext);
            if (!conditionResult.IsSatisfied)
            {
                report = new EventOutcomeExecutionReport(
                    totalHealed: 0,
                    totalDamage: 0,
                    currencyDelta: 0,
                    finalCurrency: currency,
                    grantedBuffIds: Array.Empty<string>(),
                    grantedRelicIds: Array.Empty<string>(),
                    redirectTargetRoomId: null,
                    warnings: conditionResult.Warnings,
                    grantedCharacterIds: Array.Empty<string>());
                return false;
            }

            IReadOnlyList<string> mergedTags = MergeEventSpecialTags(choice.ConditionTags, choice.RequirementTag, eventSpecialTags);
            report = Execute(
                choice.Outcomes,
                partyUnits,
                buffSystem,
                relicInventory,
                ref currency,
                relicCatalog,
                rosterService,
                characterCatalog,
                mergedTags);
            return true;
        }

        /// <summary>
        /// 先按 <see cref="NarrativeConditionEvaluator"/> 校验传统事件选项条件，满足时再结算 <see cref="EventChoiceDefinition.Outcomes"/>；
        /// 条件不满足时返回 <c>false</c> 且不产生任何状态变更。
        /// </summary>
        public static bool TryExecuteChoice(
            EventChoiceDefinition choice,
            NarrativeEvaluationContext narrativeContext,
            IReadOnlyList<ICharacterBase> partyUnits,
            BuffSystem buffSystem,
            RelicInventory relicInventory,
            ref int currency,
            out EventOutcomeExecutionReport report,
            out NarrativeConditionResult conditionResult,
            RelicCatalog relicCatalog = null,
            SpriteDraftService rosterService = null,
            CharacterTemplateCatalog characterCatalog = null,
            IEnumerable<string> eventSpecialTags = null)
        {
            if (choice == null)
            {
                throw new ArgumentNullException(nameof(choice));
            }

            conditionResult = EvaluateChoiceConditions(choice, narrativeContext);
            if (!conditionResult.IsSatisfied)
            {
                report = new EventOutcomeExecutionReport(
                    totalHealed: 0,
                    totalDamage: 0,
                    currencyDelta: 0,
                    finalCurrency: currency,
                    grantedBuffIds: Array.Empty<string>(),
                    grantedRelicIds: Array.Empty<string>(),
                    redirectTargetRoomId: null,
                    warnings: conditionResult.Warnings,
                    grantedCharacterIds: Array.Empty<string>());
                return false;
            }

            IReadOnlyList<string> mergedTags = MergeEventSpecialTags(choice.ConditionTags, choice.RequirementTag, eventSpecialTags);
            report = Execute(
                choice.Outcomes,
                partyUnits,
                buffSystem,
                relicInventory,
                ref currency,
                relicCatalog,
                rosterService,
                characterCatalog,
                mergedTags);
            return true;
        }

        public static EventOutcomeExecutionReport Execute(
            IReadOnlyList<EventOutcomeDefinition> outcomes,
            IReadOnlyList<ICharacterBase> partyUnits,
            BuffSystem buffSystem,
            RelicInventory relicInventory,
            ref int currency,
            RelicCatalog relicCatalog = null,
            SpriteDraftService rosterService = null,
            CharacterTemplateCatalog characterCatalog = null,
            IEnumerable<string> eventSpecialTags = null)
        {
            if (outcomes == null || outcomes.Count == 0)
            {
                return new EventOutcomeExecutionReport(
                    totalHealed: 0,
                    totalDamage: 0,
                    currencyDelta: 0,
                    finalCurrency: currency,
                    grantedBuffIds: Array.Empty<string>(),
                    grantedRelicIds: Array.Empty<string>(),
                    redirectTargetRoomId: null,
                    warnings: Array.Empty<string>(),
                    grantedCharacterIds: Array.Empty<string>());
            }

            RelicCatalog effectiveRelicCatalog = relicCatalog ?? RelicCatalog.Default;
            CharacterTemplateCatalog effectiveCharacterCatalog = characterCatalog ?? CharacterTemplateCatalog.Default;
            int totalHealed = 0;
            int totalDamage = 0;
            int initialCurrency = currency;
            var grantedBuffs = new List<string>();
            var grantedRelics = new List<string>();
            var grantedCharacters = new List<string>();
            var warnings = new List<string>();
            string redirectRoomId = null;

            for (int i = 0; i < outcomes.Count; i++)
            {
                EventOutcomeDefinition item = outcomes[i];
                if (item == null)
                {
                    continue;
                }

                switch (item.Kind)
                {
                    case EventOutcomeKind.HealPercent:
                        if (partyUnits != null)
                        {
                            for (int u = 0; u < partyUnits.Count; u++)
                            {
                                ICharacterBase unit = partyUnits[u];
                                if (unit != null && unit.IsAlive)
                                {
                                    totalHealed += CombatEffectExecutor.HealUnitByMaxHpPercent(unit, item.Value);
                                }
                            }
                        }

                        break;

                    case EventOutcomeKind.DamagePercent:
                        if (partyUnits != null)
                        {
                            for (int u = 0; u < partyUnits.Count; u++)
                            {
                                ICharacterBase unit = partyUnits[u];
                                if (unit != null && unit.IsAlive)
                                {
                                    // 事件反噬伤害默认先由护盾承接，复用 CombatEffectExecutor；且不低于 1 HP 保底避免非战斗房间直接团灭
                                    int rawDamage = (int)Math.Round(
                                        unit.MaxHp * CombatEffectExecutor.NormalizePercentRatio(item.Value),
                                        MidpointRounding.AwayFromZero);
                                    int maxSafeDamage = Math.Max(0, unit.CurrentHp + unit.CurrentShield - 1);
                                    int clampedDamage = Math.Min(rawDamage, maxSafeDamage);
                                    if (clampedDamage > 0)
                                    {
                                        totalDamage += CombatEffectExecutor.DealDirectDamage(unit, clampedDamage, bypassShield: false);
                                    }
                                }
                            }
                        }

                        break;

                    case EventOutcomeKind.ModifyCurrency:
                        int delta = (int)Math.Round(item.Value, MidpointRounding.AwayFromZero);
                        currency = Math.Max(0, currency + delta);
                        break;

                    case EventOutcomeKind.GrantBuff:
                        if (string.IsNullOrWhiteSpace(item.TargetId))
                        {
                            warnings.Add("GrantBuff outcome has empty targetId; skipped.");
                        }
                        else if (buffSystem == null)
                        {
                            warnings.Add($"Cannot grant buff '{item.TargetId}' because BuffSystem is null.");
                        }
                        else
                        {
                            int stacks = item.Value >= 1.0
                                ? (int)Math.Round(item.Value, MidpointRounding.AwayFromZero)
                                : 1;
                            for (int s = 0; s < stacks; s++)
                            {
                                if (buffSystem.TryGrantBuffDirect(item.TargetId, out BuffDefinition granted))
                                {
                                    grantedBuffs.Add(granted.BuffId);
                                }
                                else
                                {
                                    warnings.Add($"Failed to grant buff '{item.TargetId}' (not in pool or max stacks reached).");
                                    break;
                                }
                            }
                        }

                        break;

                    case EventOutcomeKind.GrantRelic:
                        if (string.IsNullOrWhiteSpace(item.TargetId))
                        {
                            warnings.Add("GrantRelic outcome has empty targetId; skipped.");
                        }
                        else if (relicInventory == null)
                        {
                            warnings.Add($"Cannot grant relic '{item.TargetId}' because RelicInventory is null.");
                        }
                        else if (effectiveRelicCatalog.TryGetById(item.TargetId, out RelicDefinition relic))
                        {
                            if (relicInventory.TryAdd(relic))
                            {
                                grantedRelics.Add(relic.RelicId);
                            }
                            else
                            {
                                warnings.Add($"Relic '{item.TargetId}' is already owned.");
                            }
                        }
                        else
                        {
                            warnings.Add($"Relic '{item.TargetId}' was not found in RelicCatalog.");
                        }

                        break;

                    case EventOutcomeKind.RedirectToRoom:
                        if (string.IsNullOrEmpty(redirectRoomId) && !string.IsNullOrWhiteSpace(item.TargetId))
                        {
                            redirectRoomId = item.TargetId.Trim();
                        }

                        break;

                    case EventOutcomeKind.GrantCharacter:
                        HandleGrantCharacterOutcome(
                            item,
                            eventSpecialTags,
                            rosterService,
                            effectiveCharacterCatalog,
                            grantedCharacters,
                            warnings);
                        break;
                }
            }

            return new EventOutcomeExecutionReport(
                totalHealed: totalHealed,
                totalDamage: totalDamage,
                currencyDelta: currency - initialCurrency,
                finalCurrency: currency,
                grantedBuffIds: grantedBuffs.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(grantedBuffs.ToArray()),
                grantedRelicIds: grantedRelics.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(grantedRelics.ToArray()),
                redirectTargetRoomId: redirectRoomId,
                warnings: warnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warnings.ToArray()),
                grantedCharacterIds: grantedCharacters.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(grantedCharacters.ToArray()));
        }

        private static void HandleGrantCharacterOutcome(
            EventOutcomeDefinition item,
            IEnumerable<string> eventSpecialTags,
            SpriteDraftService rosterService,
            CharacterTemplateCatalog characterCatalog,
            List<string> grantedCharacters,
            List<string> warnings)
        {
            CharacterAcquisitionContext context = CharacterAcquisitionContext.ForEvent(eventSpecialTags);
            CharacterAcquisitionDecision preCheck = CharacterAcquisitionGuard.Evaluate(context, item.TargetId);
            if (!preCheck.IsAllowed)
            {
                warnings.Add(preCheck.DiagnosticMessage);
                return;
            }

            if (string.IsNullOrWhiteSpace(item.TargetId))
            {
                warnings.Add("GrantCharacter outcome has empty targetId; skipped.");
                return;
            }

            if (rosterService == null)
            {
                warnings.Add($"Cannot grant character '{item.TargetId}' because SpriteDraftService is null.");
                return;
            }

            if (!characterCatalog.TryGetDefinition(item.TargetId, out CharacterDefinition definition))
            {
                warnings.Add($"Character '{item.TargetId}' was not found in CharacterTemplateCatalog.");
                return;
            }

            UnitTemplate template = definition.ToUnitTemplate();
            if (CharacterAcquisitionGuard.TryAcquireUnit(
                rosterService,
                template,
                context,
                out _,
                diagnostic => warnings.Add(diagnostic)))
            {
                grantedCharacters.Add(template.UnitId);
            }
        }

        private static IReadOnlyList<string> MergeEventSpecialTags(
            IReadOnlyList<string> choiceConditionTags,
            string choiceRequirementTag,
            IEnumerable<string> explicitSpecialTags)
        {
            var merged = new List<string>();
            if (choiceConditionTags != null)
            {
                for (int i = 0; i < choiceConditionTags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(choiceConditionTags[i]))
                    {
                        merged.Add(choiceConditionTags[i].Trim());
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(choiceRequirementTag))
            {
                merged.Add(choiceRequirementTag.Trim());
            }

            if (explicitSpecialTags != null)
            {
                foreach (string tag in explicitSpecialTags)
                {
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        merged.Add(tag.Trim());
                    }
                }
            }

            return merged.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(merged.ToArray());
        }
    }
}
