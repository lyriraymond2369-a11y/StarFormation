using System;
using System.Collections.Generic;
using StarGrid.Core.Character;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    public sealed partial class BattlePipeline
    {
        /// <summary>
        /// T38 倍率池解析器：
        /// 1) 初始目标按 SkillMultiplierMode 分配倍率（PerTarget 每目标满倍率 / SplitTotal 总倍率均摊）；
        /// 2) 【群攻-N】在基础倍率 base 外追加 N 份等额倍率，按合法候选池无放回补充最多 N 名不同目标，
        ///    人数不足时溢出份全部累加到最前方（索敌顺位第 1 位）目标上；
        /// 3) 【集中】倍率化：在伤害计算前对每个份额调用 ResolveFocusRedirectTarget（遵守 隐身 > 集中），
        ///    将受保护队友的倍率份合并累加到集中持有者名下，确保每名实际承伤单位仅按最终合并倍率结算 1 次伤害。
        /// </summary>
        public List<MultiplierShare> ResolveMultiplierShares(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> initialTargets,
            IReadOnlyList<ICharacterBase> opponents,
            double baseMultiplier,
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget,
            int aoeExtraCount = 0)
        {
            var mergedResult = new List<MultiplierShare>();
            if (!IsUnitAlive(actor) || initialTargets == null || initialTargets.Count == 0)
            {
                return mergedResult;
            }

            if (double.IsNaN(baseMultiplier) || double.IsInfinity(baseMultiplier) || baseMultiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(baseMultiplier), baseMultiplier, "Base multiplier must be non-negative and finite.");
            }

            if (aoeExtraCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(aoeExtraCount), aoeExtraCount, "AoeExtraCount must be non-negative.");
            }

            var aliveInitial = new List<ICharacterBase>(initialTargets.Count);
            var includedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < initialTargets.Count; i++)
            {
                ICharacterBase target = initialTargets[i];
                if (IsUnitAlive(target) && includedIds.Add(target.InstanceId))
                {
                    aliveInitial.Add(target);
                }
            }

            if (aliveInitial.Count == 0)
            {
                return mergedResult;
            }

            double initialPerTargetMultiplier = multiplierMode == SkillMultiplierMode.SplitTotal
                ? baseMultiplier / aliveInitial.Count
                : baseMultiplier;

            var rawTargets = new List<ICharacterBase>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawMultipliers = new List<double>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawIsAoeExtra = new List<bool>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawHasAoeOverflow = new List<bool>(aliveInitial.Count + Math.Max(0, aoeExtraCount));

            for (int i = 0; i < aliveInitial.Count; i++)
            {
                rawTargets.Add(aliveInitial[i]);
                rawMultipliers.Add(initialPerTargetMultiplier);
                rawIsAoeExtra.Add(false);
                rawHasAoeOverflow.Add(false);
            }

            // Step 2: 【群攻-N】倍率延伸
            if (aoeExtraCount > 0)
            {
                List<ICharacterBase> eligibleCandidates = AttackTargetPatternResolver.FilterEligibleEnemies(
                    actor,
                    opponents ?? aliveInitial,
                    _config.Rows,
                    _config.Cols);

                var otherAlive = new List<ICharacterBase>(eligibleCandidates.Count);
                for (int i = 0; i < eligibleCandidates.Count; i++)
                {
                    if (!includedIds.Contains(eligibleCandidates[i].InstanceId))
                    {
                        otherAlive.Add(eligibleCandidates[i]);
                    }
                }

                int pickCount = Math.Min(aoeExtraCount, otherAlive.Count);
                int overflowCount = aoeExtraCount - pickCount;

                for (int i = 0; i < pickCount; i++)
                {
                    int pickIndex = i < otherAlive.Count - 1
                        ? _randomSource.NextInclusive(i, otherAlive.Count - 1)
                        : i;
                    ICharacterBase chosen = otherAlive[pickIndex];
                    otherAlive[pickIndex] = otherAlive[i];
                    otherAlive[i] = chosen;

                    includedIds.Add(chosen.InstanceId);
                    rawTargets.Add(chosen);
                    rawMultipliers.Add(baseMultiplier);
                    rawIsAoeExtra.Add(true);
                    rawHasAoeOverflow.Add(false);
                }

                if (overflowCount > 0)
                {
                    ICharacterBase frontmost = null;
                    IReadOnlyList<ICharacterBase> frontCandidates = AttackTargetPatternResolver.ResolveTargets(
                        AttackTargetPattern.FrontOne,
                        actor,
                        eligibleCandidates,
                        _config.Rows,
                        _config.Cols);
                    if (frontCandidates.Count > 0)
                    {
                        frontmost = frontCandidates[0];
                    }
                    else
                    {
                        frontmost = rawTargets[0];
                    }

                    double overflowMultiplier = baseMultiplier * overflowCount;
                    int existingIndex = -1;
                    for (int i = 0; i < rawTargets.Count; i++)
                    {
                        if (StringComparer.Ordinal.Equals(rawTargets[i].InstanceId, frontmost.InstanceId))
                        {
                            existingIndex = i;
                            break;
                        }
                    }

                    if (existingIndex >= 0)
                    {
                        rawMultipliers[existingIndex] += overflowMultiplier;
                        rawHasAoeOverflow[existingIndex] = true;
                    }
                    else
                    {
                        rawTargets.Add(frontmost);
                        rawMultipliers.Add(overflowMultiplier);
                        rawIsAoeExtra.Add(true);
                        rawHasAoeOverflow.Add(true);
                    }
                }
            }

            // Step 3: 【集中】倍率化（伤害结算前合并受保护队友的倍率份到集中持有者）
            var receiverIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var mergedTargets = new List<ICharacterBase>(rawTargets.Count);
            var mergedMultipliers = new List<double>(rawTargets.Count);
            var mergedFocusFlags = new List<bool>(rawTargets.Count);
            var mergedAoeExtraFlags = new List<bool>(rawTargets.Count);
            var mergedOverflowFlags = new List<bool>(rawTargets.Count);

            for (int i = 0; i < rawTargets.Count; i++)
            {
                ICharacterBase intended = rawTargets[i];
                ICharacterBase receiver = ResolveFocusRedirectTarget(intended);
                bool redirected = !ReferenceEquals(receiver, intended)
                    && !StringComparer.Ordinal.Equals(receiver.InstanceId, intended.InstanceId);

                if (receiverIndexMap.TryGetValue(receiver.InstanceId, out int idx))
                {
                    mergedMultipliers[idx] += rawMultipliers[i];
                    mergedFocusFlags[idx] = mergedFocusFlags[idx] || redirected;
                    mergedAoeExtraFlags[idx] = mergedAoeExtraFlags[idx] && rawIsAoeExtra[i];
                    mergedOverflowFlags[idx] = mergedOverflowFlags[idx] || rawHasAoeOverflow[i];
                }
                else
                {
                    receiverIndexMap[receiver.InstanceId] = mergedTargets.Count;
                    mergedTargets.Add(receiver);
                    mergedMultipliers.Add(rawMultipliers[i]);
                    mergedFocusFlags.Add(redirected);
                    mergedAoeExtraFlags.Add(rawIsAoeExtra[i]);
                    mergedOverflowFlags.Add(rawHasAoeOverflow[i]);
                }
            }

            for (int i = 0; i < mergedTargets.Count; i++)
            {
                mergedResult.Add(new MultiplierShare(
                    target: mergedTargets[i],
                    multiplier: mergedMultipliers[i],
                    isFocusRedirected: mergedFocusFlags[i],
                    isAoeExtra: mergedAoeExtraFlags[i],
                    hasAoeOverflow: mergedOverflowFlags[i]));
            }

            return mergedResult;
        }

        private void ExecutePrimaryAction(
            ICharacterBase actor,
            ICharacterBase fallbackPrimaryTarget,
            List<ICharacterBase> opponents,
            int turnSequenceInRound,
            out bool isUltimate,
            IReadOnlyList<string> extraTags = null)
        {
            isUltimate = false;
            if (!IsUnitAlive(actor))
            {
                return;
            }

            double skillMultiplier = 1.0;
            if (_enableAutoUltimate && actor.IsUltimateReady)
            {
                bool shouldTrigger = _ultimateHook == null
                    || _ultimateHook.ShouldTriggerUltimate(actor, fallbackPrimaryTarget, _currentRound, _firstMover);
                if (shouldTrigger && actor.TryConsumeUltimatePoints())
                {
                    isUltimate = true;
                    skillMultiplier = _ultimateHook != null
                        ? _ultimateHook.GetUltimateDamageMultiplier(actor, fallbackPrimaryTarget, _currentRound, _firstMover)
                        : (_passiveRuntime.TryResolveStructuredUltimateMultiplier(actor, out double structuredMultiplier)
                            ? structuredMultiplier
                            : DefaultUltimateDamageMultiplier);

                    // T25.8 大招攻击判定前结构化效果（如【破击蓄力-20】）
                    _passiveRuntime.OnUltimateStart(
                        actor,
                        fallbackPrimaryTarget,
                        _currentRound,
                        turnSequenceInRound,
                        _firstMover,
                        _playerUnits,
                        _enemyUnits,
                        EmitCombatEvent);

                    DispatchEffectHook(
                        CombatTriggerTiming.OnUltimateStart,
                        sourceUnit: actor,
                        attacker: actor,
                        targetUnit: fallbackPrimaryTarget,
                        primaryTarget: fallbackPrimaryTarget);
                }
            }

            if (!isUltimate && _passiveRuntime.TryResolveStructuredBasicAttackMultiplier(actor, out double structuredBasicMultiplier))
            {
                skillMultiplier = structuredBasicMultiplier;
            }

            AttackTargetPattern? targetPattern = null;
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget;
            if (actor is CharacterBase concreteActor && concreteActor.Profile != null)
            {
                targetPattern = isUltimate
                    ? concreteActor.Profile.UltimateTargetPattern
                    : concreteActor.Profile.BasicAttackTargetPattern;
                multiplierMode = isUltimate
                    ? concreteActor.Profile.UltimateMultiplierMode
                    : concreteActor.Profile.BasicAttackMultiplierMode;
            }

            IReadOnlyList<ICharacterBase> initialTargets;
            if (targetPattern.HasValue)
            {
                initialTargets = AttackTargetPatternResolver.ResolveTargets(
                    targetPattern.Value,
                    actor,
                    opponents,
                    _config.Rows,
                    _config.Cols);
            }
            else
            {
                initialTargets = IsUnitAlive(fallbackPrimaryTarget)
                    ? new[] { fallbackPrimaryTarget }
                    : Array.Empty<ICharacterBase>();
            }

            if (initialTargets.Count == 0)
            {
                return;
            }

            int aoeExtraCount = ResolveUnitAoeExtraCount(actor, isUltimate);
            List<MultiplierShare> shares = ResolveMultiplierShares(
                actor,
                initialTargets,
                opponents,
                skillMultiplier,
                multiplierMode,
                aoeExtraCount);

            int previousBatchId = _activeActionBatchId;
            if (shares.Count > 1)
            {
                _activeActionBatchId = ++_nextActionBatchId;
            }

            try
            {
                for (int i = 0; i < shares.Count; i++)
                {
                    if (_outcome != BattleOutcome.Ongoing || !IsUnitAlive(actor))
                    {
                        break;
                    }

                    MultiplierShare share = shares[i];
                    if (!IsUnitAlive(share.Target))
                    {
                        continue;
                    }

                    List<string> shareTags = null;
                    if (extraTags != null && extraTags.Count > 0)
                    {
                        shareTags = new List<string>(extraTags.Count + 2);
                        for (int t = 0; t < extraTags.Count; t++)
                        {
                            AddUniqueTag(shareTags, extraTags[t]);
                        }
                    }

                    if (isUltimate)
                    {
                        if (shareTags == null)
                        {
                            shareTags = new List<string>(3);
                        }

                        AddUniqueTag(shareTags, "大招");
                    }

                    if (share.IsAoeExtra || share.HasAoeOverflow)
                    {
                        if (shareTags == null)
                        {
                            shareTags = new List<string>(2);
                        }

                        AddUniqueTag(shareTags, "群攻");
                    }

                    bool isSplashShare = share.IsAoeExtra || share.HasAoeOverflow;
                    AttackSkillKind skillKind = isUltimate
                        ? AttackSkillKind.Ultimate
                        : (isSplashShare ? AttackSkillKind.Splash : AttackSkillKind.BasicAttack);

                    var attackRequest = new AttackRequest(
                        attacker: actor,
                        target: share.Target,
                        primaryTarget: share.Target,
                        skillKind: skillKind,
                        element: ElementType.None,
                        skillMultiplier: share.Multiplier,
                        isBasicAttack: !isUltimate && !isSplashShare,
                        isUltimate: isUltimate,
                        isAssist: false,
                        isSplash: isSplashShare,
                        sourceLabel: isUltimate ? "PrimaryUltimate" : "PrimaryBasicAttack",
                        sourceTags: shareTags,
                        isFocusRedirected: share.IsFocusRedirected,
                        grantActorAttackPoints: !isUltimate && i == 0,
                        turnSequenceInRound: turnSequenceInRound);

                    ExecuteResolvedStrike(attackRequest);
                }
            }
            finally
            {
                _activeActionBatchId = previousBatchId;
            }
        }

        private void ExecuteAttackStrike(
            ICharacterBase actor,
            ICharacterBase intendedTarget,
            int turnSequenceInRound,
            bool allowUltimate,
            IReadOnlyList<string> extraTags,
            out bool isUltimate)
        {
            isUltimate = false;
            if (!IsUnitAlive(actor) || !IsUnitAlive(intendedTarget))
            {
                return;
            }

            double skillMultiplier = 1.0;
            List<string> strikeTags = null;
            if (extraTags != null && extraTags.Count > 0)
            {
                strikeTags = new List<string>(extraTags.Count + 2);
                for (int i = 0; i < extraTags.Count; i++)
                {
                    AddUniqueTag(strikeTags, extraTags[i]);
                }
            }

            if (allowUltimate && _enableAutoUltimate && actor.IsUltimateReady)
            {
                bool shouldTrigger = _ultimateHook == null
                    || _ultimateHook.ShouldTriggerUltimate(actor, intendedTarget, _currentRound, _firstMover);
                if (shouldTrigger && actor.TryConsumeUltimatePoints())
                {
                    isUltimate = true;
                    skillMultiplier = _ultimateHook != null
                        ? _ultimateHook.GetUltimateDamageMultiplier(actor, intendedTarget, _currentRound, _firstMover)
                        : (_passiveRuntime.TryResolveStructuredUltimateMultiplier(actor, out double structuredMultiplier)
                            ? structuredMultiplier
                            : DefaultUltimateDamageMultiplier);
                    if (strikeTags == null)
                    {
                        strikeTags = new List<string> { "大招" };
                    }
                    else
                    {
                        AddUniqueTag(strikeTags, "大招");
                    }

                    _passiveRuntime.OnUltimateStart(
                        actor,
                        intendedTarget,
                        _currentRound,
                        turnSequenceInRound,
                        _firstMover,
                        _playerUnits,
                        _enemyUnits,
                        EmitCombatEvent);

                    DispatchEffectHook(
                        CombatTriggerTiming.OnUltimateStart,
                        sourceUnit: actor,
                        attacker: actor,
                        targetUnit: intendedTarget,
                        primaryTarget: intendedTarget);
                }
            }

            if (!isUltimate && _passiveRuntime.TryResolveStructuredBasicAttackMultiplier(actor, out double structuredBasicMultiplier))
            {
                skillMultiplier = structuredBasicMultiplier;
            }

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(intendedTarget);
            bool isFocusRedirected = !ReferenceEquals(damageReceiver, intendedTarget)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, intendedTarget.InstanceId);

            bool isAssistStrike = HasTag(strikeTags, "连携");
            bool isFollowUpStrike = HasTag(strikeTags, "连击");
            AttackSkillKind strikeSkillKind = isUltimate
                ? AttackSkillKind.Ultimate
                : (isAssistStrike
                    ? AttackSkillKind.Assist
                    : (isFollowUpStrike ? AttackSkillKind.FollowUp : AttackSkillKind.BasicAttack));

            var attackRequest = new AttackRequest(
                attacker: actor,
                target: damageReceiver,
                primaryTarget: intendedTarget,
                skillKind: strikeSkillKind,
                element: ElementType.None,
                skillMultiplier: skillMultiplier,
                isBasicAttack: !isUltimate && !isAssistStrike && !isFollowUpStrike,
                isUltimate: isUltimate,
                isAssist: isAssistStrike,
                isSplash: false,
                sourceLabel: isAssistStrike ? "AssistAttack" : (isUltimate ? "UltimateStrike" : "AttackStrike"),
                sourceTags: strikeTags,
                isFocusRedirected: isFocusRedirected,
                grantActorAttackPoints: !isUltimate,
                turnSequenceInRound: turnSequenceInRound);

            ExecuteResolvedStrike(attackRequest);
        }

        private static bool HasTag(IReadOnlyList<string> tags, string targetTag)
        {
            if (tags == null || tags.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(tags[i], targetTag))
                {
                    return true;
                }
            }

            return false;
        }

        private AttackOutcome ExecuteResolvedStrike(AttackRequest request)
        {
            if (request == null)
            {
                return AttackOutcome.Empty;
            }

            ICharacterBase actor = request.Attacker;
            ICharacterBase intendedTarget = request.PrimaryTarget ?? request.Target;
            ICharacterBase damageReceiver = request.Target;
            bool isFocusRedirected = request.IsFocusRedirected;
            double skillMultiplier = request.SkillMultiplier;
            bool isUltimate = request.IsUltimate;
            int turnSequenceInRound = request.TurnSequenceInRound;
            IReadOnlyList<string> extraTags = request.SourceTags;
            bool grantActorAttackPoints = request.GrantActorAttackPoints;

            if (!IsUnitAlive(actor) || !IsUnitAlive(damageReceiver))
            {
                return AttackOutcome.Empty;
            }

            List<string> appliedStatusTags = null;
            List<string> clearedStatusTags = null;

            int baseRawDamage = _damageCalculator.CalculateDamage(actor, intendedTarget);
            List<string> triggerTags = null;
            if (extraTags != null && extraTags.Count > 0)
            {
                triggerTags = new List<string>(extraTags.Count + 2);
                for (int i = 0; i < extraTags.Count; i++)
                {
                    AddUniqueTag(triggerTags, extraTags[i]);
                }
            }

            // T39 单次【战役激增-X】挂在单位自身时的攻击力倍率加成结算
            double unitBattleSurgeRate = actor.BattleSurgeBonusRate;
            if (unitBattleSurgeRate > 0.0)
            {
                int surgedAttack = Math.Max(
                    0,
                    (int)Math.Round(actor.Attack * (1.0 + unitBattleSurgeRate), MidpointRounding.AwayFromZero));
                int attackDelta = Math.Max(0, surgedAttack - actor.Attack);
                if (baseRawDamage > 0)
                {
                    baseRawDamage = Math.Max(0, baseRawDamage + attackDelta);
                }
                else
                {
                    int surgedDamage = Math.Max(0, surgedAttack - intendedTarget.Defense);
                    if (surgedDamage > baseRawDamage)
                    {
                        baseRawDamage = surgedDamage;
                    }
                }

                int surgePercent = (int)Math.Round(unitBattleSurgeRate * 100.0, MidpointRounding.AwayFromZero);
                if (surgePercent > 0)
                {
                    if (triggerTags == null)
                    {
                        triggerTags = new List<string> { $"战役激增-{surgePercent}" };
                    }
                    else
                    {
                        AddUniqueTag(triggerTags, $"战役激增-{surgePercent}");
                    }
                }
            }

            int rawDamage = baseRawDamage;

            if (_buffHook != null)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string>();
                }

                rawDamage = _buffHook.ModifyDamage(actor, intendedTarget, baseRawDamage, _currentRound, _firstMover, triggerTags);
            }

            EffectResolver concreteEffectResolver = _effectResolver as EffectResolver;
            List<IEffectModifier> triggeredOneShots = null;
            DamageResolutionResult baseResolution;
            if (concreteEffectResolver != null)
            {
                baseResolution = concreteEffectResolver.ResolveDamageForBattleAction(
                    actor,
                    intendedTarget,
                    rawDamage,
                    _currentRound,
                    _firstMover,
                    out triggeredOneShots);
            }
            else if (_effectResolver != null)
            {
                baseResolution = _effectResolver.ResolveDamage(actor, intendedTarget, rawDamage, _currentRound, _firstMover);
            }
            else
            {
                baseResolution = DamageResolutionResult.Passthrough(rawDamage);
            }

            // T21 / T21.1 元素反应命中前识别：冻结目标视同附着冰元素；蒸发（+50%）/ 融化（+100%）与超导（+50% 受伤提升）
            ElementType attackElement = ResolveAttackElement(actor, isUltimate, baseResolution);
            ElementType targetEffectiveBeforeHit = intendedTarget.EffectiveAttachedElement;
            bool targetWasFrozenBeforeHit = intendedTarget.IsFrozen;
            ElementReactionType reaction = _enableElementReactions
                ? ElementReactionResolver.ResolveReaction(attackElement, targetEffectiveBeforeHit)
                : ElementReactionType.None;

            double reactionDamageUp = ElementReactionResolver.GetAmplifyingDamageUpPercent(reaction);
            double superconductTakenUp = intendedTarget.SuperconductVulnerabilityTurns > 0
                ? ElementReactionResolver.SuperconductDamageTakenUpPercent
                : 0.0;

            if (reactionDamageUp > 0.0 || superconductTakenUp > 0.0)
            {
                baseResolution = ApplyElementalMultipliers(
                    baseResolution,
                    reactionDamageUp,
                    superconductTakenUp,
                    reaction);
            }

            bool targetHadBlockPower = intendedTarget.BlockPowerBonusRate > 0.0;
            bool actorHadCritCharge = actor.CritChargeBonusRate > 0.0;
            bool actorHadPierceCharge = actor.PierceChargeBonusRate > 0.0;
            DamageResolutionResult finalResolution = EffectResolver.ApplyCombatRolls(
                baseResolution,
                actor,
                intendedTarget,
                _randomSource,
                skillMultiplier);

            rawDamage = finalResolution.FinalDamage;

            if (targetHadBlockPower && finalResolution.IsBlocked)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "格挡之力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "格挡之力");
                }
            }

            if (actorHadCritCharge && finalResolution.IsCrit)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "暴击蓄力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "暴击蓄力");
                }
            }

            if (actorHadPierceCharge && finalResolution.IsPierced)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "破击蓄力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "破击蓄力");
                }
            }

            if (finalResolution.AppliedTags.Count > 0)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string>(finalResolution.AppliedTags.Count);
                }

                for (int i = 0; i < finalResolution.AppliedTags.Count; i++)
                {
                    AddUniqueTag(triggerTags, finalResolution.AppliedTags[i]);
                }
            }

            // T38【集中】倍率化已在 ResolveMultiplierShares 或 ExecuteAttackStrike 提前解析完成
            if (isFocusRedirected)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "集中转移" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "集中转移");
                }
            }

            DispatchEffectHook(
                CombatTriggerTiming.OnBeforeDamaged,
                sourceUnit: damageReceiver,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: rawDamage,
                reactionType: reaction);

            int unitShieldPeakBeforeHit = damageReceiver.MaxShield;
            int unitShieldAbsorbed = damageReceiver.AbsorbDamageWithShield(rawDamage);
            int hpDamage = Math.Max(0, rawDamage - unitShieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);

            DispatchEffectHook(
                CombatTriggerTiming.OnAfterDamaged,
                sourceUnit: damageReceiver,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: actualDamage,
                reactionType: reaction);

            DispatchEffectHook(
                isUltimate ? CombatTriggerTiming.OnUltimateHit : CombatTriggerTiming.OnBasicAttackHit,
                sourceUnit: actor,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: actualDamage,
                reactionType: reaction);

            // T28.1【死亡复生-X】致死伤害拦截检查：已于阵亡判定前恢复 HP 并清空阵亡标记，记录清晰标签与事件
            bool deathReviveTriggered = damageReceiver.TryConsumePendingDeathRevive(
                out int deathRevivePercent,
                out int deathReviveRestoredHp);
            if (deathReviveTriggered)
            {
                string reviveTag = $"死亡复生-{deathRevivePercent}";
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { reviveTag };
                }
                else
                {
                    AddUniqueTag(triggerTags, reviveTag);
                }
            }

            // T23.3【格挡之力】单次受击结算完成后立即解除（无论本次是否格挡成功或伤害是否为 0）
            intendedTarget.ConsumeBlockPowerOnHit();
            if (isFocusRedirected)
            {
                damageReceiver.ConsumeBlockPowerOnHit();
            }

            // T25.8【破击蓄力】与【暴击蓄力】与 T39【战役激增】单次攻击判定完成后立即解除
            actor.ConsumePierceChargeOnAttack();
            actor.ConsumeCritChargeOnAttack();
            actor.ConsumeBattleSurgeOnAttack();

            int totalShieldAbsorbed = finalResolution.ShieldAbsorbed + unitShieldAbsorbed;
            int modifierRemainingShield = Math.Max(0, finalResolution.ShieldAmount - finalResolution.ShieldAbsorbed);
            int targetRemainingShield = damageReceiver.CurrentShield + modifierRemainingShield;
            int targetMaxShield = targetRemainingShield > 0
                ? Math.Max(targetRemainingShield, Math.Max(unitShieldPeakBeforeHit, damageReceiver.MaxShield) + finalResolution.ShieldAmount)
                : 0;

            if (unitShieldAbsorbed > 0)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "护盾" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "护盾");
                }
            }

            // 单次效果（暴击蓄力 / 暴击乏力 / 破击蓄力 / 破击乏力）在本次出手判定完成后自动移除，
            // 避免影响后续出手，也不误伤 OnAttackResolved / OnUltimateResolved 新附加的单次效果。
            if (concreteEffectResolver != null)
            {
                if (triggeredOneShots != null && triggeredOneShots.Count > 0)
                {
                    concreteEffectResolver.RemoveModifierInstances(triggeredOneShots);
                }
            }
            else if (_effectResolver != null)
            {
                _effectResolver.ConsumeOneShotModifiers(actor);
            }

            int targetRemainingHp = damageReceiver.CurrentHp;
            int targetMaxHp = damageReceiver.MaxHp;
            bool targetDefeated = !damageReceiver.IsAlive;
            CombatEventKind eventKind = actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack;

            bool actorReachedFullPoints = false;
            if (grantActorAttackPoints && !isUltimate && actor.IsAlive)
            {
                int ultimatePointsGain = finalResolution.IsPierced ? 2 : 1;
                int actorGained = actor.GainUltimatePoints(ultimatePointsGain);
                if (actorGained > 0 && actor.CurrentUltimatePoints == actor.MaxUltimatePoints)
                {
                    actorReachedFullPoints = true;
                }
            }

            // 受击获取点数（T16）：攻击结算命中后，实际承伤方存活时获得 +1 大招点数（受职业上限夹紧不溢出，阵亡不加点）。
            bool receiverReachedFullPoints = false;
            if (damageReceiver.IsAlive)
            {
                int receiverGained = damageReceiver.GainUltimatePoints(1);
                if (receiverGained > 0 && damageReceiver.CurrentUltimatePoints == damageReceiver.MaxUltimatePoints)
                {
                    receiverReachedFullPoints = true;
                }
            }

            // 结算本次出手命中的大招点数词条（kw_point_gain / kw_point_loss / kw_point_drain）。
            int actorPointsBeforeEffects = actor.CurrentUltimatePoints;
            int receiverPointsBeforeEffects = damageReceiver.CurrentUltimatePoints;
            EffectResolver.ApplyUltimatePointEffects(actor, damageReceiver, finalResolution);
            if (actor.IsAlive
                && actor.CurrentUltimatePoints > actorPointsBeforeEffects
                && actor.CurrentUltimatePoints == actor.MaxUltimatePoints)
            {
                actorReachedFullPoints = true;
            }

            if (damageReceiver.IsAlive
                && damageReceiver.CurrentUltimatePoints > receiverPointsBeforeEffects
                && damageReceiver.CurrentUltimatePoints == damageReceiver.MaxUltimatePoints)
            {
                receiverReachedFullPoints = true;
            }

            // T21 / T21.1 元素消耗与附着更新：触发反应时清除目标原附着并解除冻结；未触发反应时仅水/火/雷/草可直接附着
            // T44 燃烧解除：受到水（Hydro）或冰（Cryo）元素附着/命中时立刻解除【燃烧】
            bool burningExtinguished = false;
            if (attackElement == ElementType.Hydro || attackElement == ElementType.Cryo)
            {
                if (damageReceiver.IsAlive && damageReceiver.IsBurning)
                {
                    damageReceiver.ClearBurning();
                    burningExtinguished = true;
                }

                if (reaction != ElementReactionType.None
                    && intendedTarget.IsAlive
                    && intendedTarget.IsBurning
                    && !ReferenceEquals(intendedTarget, damageReceiver))
                {
                    intendedTarget.ClearBurning();
                }
            }

            if (reaction != ElementReactionType.None)
            {
                // T79：目标处于【冻结】或附着冰元素时，仅【融化】会消耗解除冰附着与冻结；
                // 【结晶】/【超导】/【扩散】等仍正常结算反应效果，但保留冰附着与【冻结】。
                if (ElementReactionResolver.ShouldConsumeTargetElementOnReaction(
                    reaction,
                    targetEffectiveBeforeHit,
                    targetWasFrozenBeforeHit))
                {
                    if (intendedTarget.IsAlive)
                    {
                        intendedTarget.ClearElementAttachment();
                        intendedTarget.ClearFreeze();
                    }

                    if (clearedStatusTags == null)
                    {
                        clearedStatusTags = new List<string>(2);
                    }

                    AddUniqueTag(clearedStatusTags, "元素附着");
                }

                if (triggerTags == null)
                {
                    triggerTags = new List<string>(2);
                }

                AddUniqueTag(triggerTags, ElementReactionTypeUtility.FormatDisplayName(reaction));
            }
            else if (attackElement != ElementType.None)
            {
                if (ElementTypeUtility.IsDirectlyAttachable(attackElement))
                {
                    if (damageReceiver.IsAlive)
                    {
                        damageReceiver.ApplyElementAttachment(attackElement);
                    }

                    string attachTag = $"元素附着-{ElementTypeUtility.FormatDisplayName(attackElement)}";
                    if (appliedStatusTags == null)
                    {
                        appliedStatusTags = new List<string>(1);
                    }

                    AddUniqueTag(appliedStatusTags, attachTag);

                    if (triggerTags == null)
                    {
                        triggerTags = new List<string>(1);
                    }

                    AddUniqueTag(triggerTags, attachTag);
                }
            }

            if (burningExtinguished)
            {
                if (clearedStatusTags == null)
                {
                    clearedStatusTags = new List<string>(1);
                }

                AddUniqueTag(clearedStatusTags, "燃烧解除");

                if (triggerTags == null)
                {
                    triggerTags = new List<string>(1);
                }

                AddUniqueTag(triggerTags, "燃烧解除");
            }

            var record = new BattleActionRecord(
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actor.TeamSide,
                actor.InstanceId,
                actor.SlotIndex,
                damageReceiver.TeamSide,
                damageReceiver.InstanceId,
                damageReceiver.SlotIndex,
                eventKind,
                rawDamage,
                actualDamage,
                targetRemainingHp,
                targetMaxHp,
                targetDefeated,
                triggerTags,
                finalResolution.IsCrit,
                finalResolution.IsBlocked,
                finalResolution.IsPierced,
                isUltimate,
                targetRemainingShield,
                totalShieldAbsorbed,
                targetMaxShield,
                attackElement,
                reaction);

            _actionLog.Add(record);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: eventKind,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: rawDamage,
                finalAmount: actualDamage,
                remainingHp: targetRemainingHp,
                maxHp: targetMaxHp,
                triggerTags: triggerTags,
                isCrit: finalResolution.IsCrit,
                isBlocked: finalResolution.IsBlocked,
                isPierced: finalResolution.IsPierced,
                isUltimate: isUltimate,
                shieldAmount: targetRemainingShield,
                shieldAbsorbed: totalShieldAbsorbed,
                shieldMax: targetMaxShield,
                attachedElement: attackElement,
                reactionType: reaction,
                isReactionSecondary: false,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled,
                targetIsBurning: damageReceiver.IsAlive && damageReceiver.IsBurning));

            if (deathReviveTriggered)
            {
                EmitDeathReviveEvent(damageReceiver, deathRevivePercent, deathReviveRestoredHp, turnSequenceInRound);
            }

            _buffHook?.OnAttackResolved(
                actor,
                damageReceiver,
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actualDamage,
                EmitCombatEvent);

            if (isUltimate)
            {
                _ultimateHook?.OnUltimateResolved(
                    actor,
                    damageReceiver,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    actualDamage,
                    EmitCombatEvent);
            }

            if (targetDefeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: rawDamage,
                    finalAmount: actualDamage,
                    triggerTags: triggerTags,
                    reactionType: reaction);
            }

            // T21 / T21.1 反应后置效果结算（超导 / 超载 / 感电 / 绽放 / 扩散 / 结晶 / 冻结），二次溅射可递归触发反应（受 MaxReactionRecursionDepth 保护）
            if (reaction != ElementReactionType.None)
            {
                ExecutePostHitReactionEffects(
                    reaction,
                    actor,
                    damageReceiver,
                    rawDamage,
                    targetEffectiveBeforeHit,
                    turnSequenceInRound,
                    recursionDepth: 0);

                DispatchEffectHook(
                    CombatTriggerTiming.OnElementReaction,
                    sourceUnit: actor,
                    attacker: actor,
                    targetUnit: damageReceiver,
                    primaryTarget: intendedTarget,
                    damageAmount: actualDamage,
                    reactionType: reaction);
            }

            ActionExecuted?.Invoke(record);

            // T39 造成伤害后钩子（如【九重齿轮主脑】阶段三：每次造成伤害后获得【伤害提升-15】和【战役激增-50】）
            int dealtDamage = actualDamage + unitShieldAbsorbed;
            if (dealtDamage > 0 && IsUnitAlive(actor))
            {
                _passiveRuntime.OnAfterDamageDealt(
                    actor,
                    damageReceiver,
                    dealtDamage,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    EmitCombatEvent);
            }

            // T25.8【时空断裂】：大招命中判定为破击时，受击伤害结算完毕后追加 1 次本次实际伤害 100% 的后续伤害
            if (isUltimate
                && actualDamage > 0
                && _passiveRuntime.ShouldApplySpacetimeRuptureOnUltimateHit(actor, finalResolution.IsPierced))
            {
                ExecuteSpacetimeRuptureFollowUp(actor, damageReceiver, actualDamage, turnSequenceInRound);
            }

            // T25.9 大招命中结构化效果（如【融金裂石】给受击方附加【灵力枷锁】）
            if (isUltimate && IsUnitAlive(damageReceiver))
            {
                _passiveRuntime.OnUltimateHit(
                    actor,
                    damageReceiver,
                    finalResolution.IsPierced,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    _playerUnits,
                    _enemyUnits,
                    EmitCombatEvent,
                    (shackleSource, shackleTarget) => ApplySpiritShackle(shackleSource, shackleTarget));
            }

            // T25.8【时空流转】：己方单位受击时，若其正后方（同横排下一列）有存活的【时空流转】持有者，对其施加【点数汲取-1】
            ICharacterBase spacetimeFlowHolder = null;
            bool spacetimeFlowHolderReachedFullPoints = false;
            if (_outcome == BattleOutcome.Ongoing)
            {
                TryTriggerSpacetimeFlowOnHit(
                    damageReceiver,
                    turnSequenceInRound,
                    out spacetimeFlowHolder,
                    out spacetimeFlowHolderReachedFullPoints);
            }

            // T25.7 若未传入自定义 ultimateHook，Core 内部默认执行 Schema v2 大招结构化 effects（如【鎏金敕令】）
            if (isUltimate && _ultimateHook == null)
            {
                _passiveRuntime.OnUltimateResolved(
                    actor,
                    damageReceiver,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    _playerUnits,
                    _enemyUnits,
                    EmitCombatEvent,
                    (assistActor, preferredTarget) => ExecuteAssistAttack(
                        assistActor,
                        preferredTarget,
                        turnSequenceInRound,
                        fromReserve: false));
            }

            if (isUltimate)
            {
                DispatchEffectHook(
                    CombatTriggerTiming.OnUltimateResolved,
                    sourceUnit: actor,
                    attacker: actor,
                    targetUnit: damageReceiver,
                    primaryTarget: intendedTarget,
                    damageAmount: actualDamage,
                    reactionType: reaction);
            }

            // T25.8【时空追溯】：获取大招点数时若当前点数 == 最大点数，立即获得【连携】（受 MaxAssistDepth = 8 保护）
            if (actorReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(actor, turnSequenceInRound);
            }

            if (receiverReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(damageReceiver, turnSequenceInRound);
            }

            if (spacetimeFlowHolderReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(spacetimeFlowHolder, turnSequenceInRound);
            }

            return new AttackOutcome(
                request: request,
                rawDamage: baseRawDamage,
                finalDamage: rawDamage,
                isCrit: finalResolution.IsCrit,
                isBlocked: finalResolution.IsBlocked,
                isPierced: finalResolution.IsPierced,
                shieldAbsorbed: totalShieldAbsorbed,
                actualHpDamage: actualDamage,
                targetRemainingHp: targetRemainingHp,
                targetRemainingShield: targetRemainingShield,
                attackElement: attackElement,
                triggeredReaction: reaction,
                targetDefeated: targetDefeated,
                appliedStatusTags: appliedStatusTags,
                clearedStatusTags: clearedStatusTags,
                triggerTags: triggerTags);
        }

        private bool ExecuteAssistAttack(
            ICharacterBase actor,
            ICharacterBase preferredTarget,
            int turnSequenceInRound,
            bool fromReserve)
        {
            if (_outcome != BattleOutcome.Ongoing
                || !IsUnitAlive(actor)
                || _currentTurnAssistCount >= MaxAssistDepth
                || !CanUnitTriggerAssistInCurrentRound(actor))
            {
                return false;
            }

            List<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player ? _enemyUnits : _playerUnits;
            ICharacterBase assistTarget = null;
            if (preferredTarget != null && IsUnitAlive(preferredTarget) && preferredTarget.TeamSide != actor.TeamSide)
            {
                assistTarget = preferredTarget;
            }
            else if (!_targetSelector.TrySelectTarget(actor, opponents, out assistTarget) || !IsUnitAlive(assistTarget))
            {
                return false;
            }

            _currentTurnAssistCount++;
            _unitAssistCountsInRound[actor.InstanceId] = GetUnitAssistCountInCurrentRound(actor.InstanceId) + 1;
            IReadOnlyList<string> assistTags = fromReserve
                ? (IReadOnlyList<string>)new[] { "连携", "连携储备" }
                : new[] { "连携" };

            ExecuteAttackStrike(
                actor,
                assistTarget,
                turnSequenceInRound,
                allowUltimate: false,
                extraTags: assistTags,
                out _);

            return true;
        }

        private int ResolveUnitMultiHitCount(ICharacterBase actor, bool isUltimate)
        {
            int bonus = actor != null ? Math.Max(0, actor.BonusMultiHitCount) : 0;
            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitMultiHitCounts.TryGetValue(actor.InstanceId, out int configured)
                && configured > 0)
            {
                return configured + bonus;
            }

            return ExtractPositiveKeywordParamFromProfile(actor, isUltimate, KeywordEffectIds.MultiHit) + bonus;
        }

        private int ResolveUnitAoeExtraCount(ICharacterBase actor, bool isUltimate)
        {
            int bonus = actor != null ? Math.Max(0, actor.BonusAoeExtraCount) : 0;
            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitAoeExtraCounts.TryGetValue(actor.InstanceId, out int configured)
                && configured > 0)
            {
                return configured + bonus;
            }

            return ExtractPositiveKeywordParamFromProfile(actor, isUltimate, KeywordEffectIds.AoeExtra) + bonus;
        }

        private int ExtractPositiveKeywordParamFromProfile(ICharacterBase actor, bool isUltimate, string keywordId)
        {
            if (actor is CharacterBase characterBase && characterBase.Profile != null)
            {
                string skillDesc = isUltimate
                    ? characterBase.Profile.UltimateDescription
                    : characterBase.Profile.BasicAttackDescription;
                if (!string.IsNullOrWhiteSpace(skillDesc))
                {
                    KeywordParseResult parsed = _keywordParser.Parse(skillDesc, maxExpandDepth: 0);
                    for (int i = 0; i < parsed.Tokens.Count; i++)
                    {
                        KeywordTextToken token = parsed.Tokens[i];
                        if (token.IsKeyword
                            && StringComparer.Ordinal.Equals(token.Keyword.Id, keywordId)
                            && token.NumericValue.HasValue
                            && token.NumericValue.Value > 0)
                        {
                            return token.NumericValue.Value;
                        }
                    }
                }
            }

            return 0;
        }

        private void ExecuteSpacetimeRuptureFollowUp(
            ICharacterBase actor,
            ICharacterBase originalTarget,
            int followUpDamage,
            int turnSequenceInRound)
        {
            if (originalTarget == null || followUpDamage <= 0)
            {
                return;
            }

            ICharacterBase ruptureTarget = IsUnitAlive(originalTarget)
                ? originalTarget
                : FindFirstAliveUnitBehindInSameRow(originalTarget);
            if (!IsUnitAlive(ruptureTarget))
            {
                return;
            }

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(ruptureTarget);
            bool focusRedirected = !ReferenceEquals(damageReceiver, ruptureTarget)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, ruptureTarget.InstanceId);

            int shieldPeakBefore = damageReceiver.MaxShield;
            int shieldAbsorbed = damageReceiver.AbsorbDamageWithShield(followUpDamage);
            int hpDamage = Math.Max(0, followUpDamage - shieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);
            bool ruptureRevived = damageReceiver.TryConsumePendingDeathRevive(
                out int ruptureRevivePct,
                out int ruptureReviveHp);
            bool defeated = !damageReceiver.IsAlive;

            var tagList = new List<string>(3) { CharacterPassiveRuntime.SpacetimeRuptureTag };
            if (focusRedirected)
            {
                tagList.Add("集中转移");
            }

            if (ruptureRevived)
            {
                tagList.Add($"死亡复生-{ruptureRevivePct}");
            }

            string[] tags = tagList.ToArray();

            int remainingShield = damageReceiver.CurrentShield;
            int maxShield = remainingShield > 0
                ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, damageReceiver.MaxShield))
                : 0;

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: followUpDamage,
                finalAmount: actualDamage,
                remainingHp: damageReceiver.CurrentHp,
                maxHp: damageReceiver.MaxHp,
                triggerTags: tags,
                detailText: CharacterPassiveRuntime.SpacetimeRuptureTag,
                shieldAmount: remainingShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: maxShield,
                attachedElement: ElementType.None,
                reactionType: ElementReactionType.None,
                isReactionSecondary: true,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled,
                targetIsBurning: damageReceiver.IsAlive && damageReceiver.IsBurning));

            if (ruptureRevived)
            {
                EmitDeathReviveEvent(damageReceiver, ruptureRevivePct, ruptureReviveHp, turnSequenceInRound);
            }

            if (defeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: followUpDamage,
                    finalAmount: actualDamage,
                    triggerTags: tags,
                    reactionType: ElementReactionType.None,
                    detailText: CharacterPassiveRuntime.SpacetimeRuptureTag,
                    isReactionSecondary: true);
            }
        }

        private ICharacterBase FindFirstAliveUnitBehindInSameRow(ICharacterBase unit)
        {
            if (unit == null)
            {
                return null;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(unit.TeamSide);
            int row = (unit.SlotIndex - 1) % _config.Rows;
            int col = (unit.SlotIndex - 1) / _config.Rows;

            for (int nextCol = col + 1; nextCol < _config.Cols; nextCol++)
            {
                ICharacterBase candidate = FindAliveUnitAt(teamUnits, row, nextCol);
                if (candidate != null)
                {
                    return candidate;
                }
            }

            return null;
        }

        private void TryTriggerSpacetimeFlowOnHit(
            ICharacterBase hitFrontUnit,
            int turnSequenceInRound,
            out ICharacterBase holder,
            out bool holderReachedFullPoints)
        {
            holder = null;
            holderReachedFullPoints = false;
            if (hitFrontUnit == null)
            {
                return;
            }

            int row = (hitFrontUnit.SlotIndex - 1) % _config.Rows;
            int col = (hitFrontUnit.SlotIndex - 1) / _config.Rows;
            List<ICharacterBase> teamUnits = GetTeamUnits(hitFrontUnit.TeamSide);
            ICharacterBase behindUnit = FindAliveUnitAt(teamUnits, row, col + 1);
            if (!IsUnitAlive(behindUnit) || !_passiveRuntime.IsSpacetimeFlowActive(behindUnit))
            {
                return;
            }

            if (hitFrontUnit.IsImmuneToPointDrain)
            {
                return;
            }

            holder = behindUnit;
            UltimatePointEffectResult drainResult = EffectResolver.ResolvePointDrain(behindUnit, hitFrontUnit, 1);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: behindUnit.TeamSide,
                attackerId: behindUnit.InstanceId,
                attackerSlot: behindUnit.SlotIndex,
                targetSide: hitFrontUnit.TeamSide,
                targetId: hitFrontUnit.InstanceId,
                targetSlot: hitFrontUnit.SlotIndex,
                rawAmount: 1,
                finalAmount: drainResult.SourcePointsGained,
                remainingHp: hitFrontUnit.CurrentHp,
                maxHp: hitFrontUnit.MaxHp,
                triggerTags: new[] { CharacterPassiveRuntime.SpacetimeFlowTag, "点数汲取-1" },
                detailText: $"{CharacterPassiveRuntime.SpacetimeFlowTag} 点数汲取-1",
                shieldAmount: hitFrontUnit.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: hitFrontUnit.MaxShield));

            if (drainResult.SourcePointsGained > 0
                && behindUnit.MaxUltimatePoints > 0
                && behindUnit.CurrentUltimatePoints == behindUnit.MaxUltimatePoints)
            {
                holderReachedFullPoints = true;
            }
        }

        private void TryTriggerSpacetimeTrace(ICharacterBase unit, int turnSequenceInRound)
        {
            if (_outcome != BattleOutcome.Ongoing
                || !IsUnitAlive(unit)
                || !_passiveRuntime.IsSpacetimeTraceActive(unit)
                || unit.MaxUltimatePoints <= 0
                || unit.CurrentUltimatePoints != unit.MaxUltimatePoints
                || _currentTurnAssistCount >= MaxAssistDepth
                || !CanUnitTriggerAssistInCurrentRound(unit))
            {
                return;
            }

            List<ICharacterBase> opponents = unit.TeamSide == TeamSide.Player ? _enemyUnits : _playerUnits;
            if (!HasAliveUnit(opponents))
            {
                return;
            }

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: unit.TeamSide,
                attackerId: unit.InstanceId,
                attackerSlot: unit.SlotIndex,
                targetSide: unit.TeamSide,
                targetId: unit.InstanceId,
                targetSlot: unit.SlotIndex,
                rawAmount: unit.CurrentUltimatePoints,
                finalAmount: unit.CurrentUltimatePoints,
                remainingHp: unit.CurrentHp,
                maxHp: unit.MaxHp,
                triggerTags: new[] { CharacterPassiveRuntime.SpacetimeTraceTag, "连携" },
                detailText: $"{CharacterPassiveRuntime.SpacetimeTraceTag} 连携",
                shieldAmount: unit.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: unit.MaxShield));

            ExecuteAssistAttack(unit, preferredTarget: null, turnSequenceInRound, fromReserve: false);
        }

    }
}
