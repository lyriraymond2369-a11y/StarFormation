using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Effects
{
    /// <summary>
    /// 默认伤害效果解析器：
    /// 维护可组合的 IEffectModifier 列表，按优先级稳定执行所有命中的修饰器，
    /// 集中完成「造成伤害乘区 × 受到伤害乘区」净倍率计算、下限夹紧（>= 0）与四舍五入取整。
    /// </summary>
    public sealed class EffectResolver : IEffectResolver
    {
        /// <summary>基础暴击倍率（200%）。</summary>
        public const double BaseCritMultiplier = 2.0;

        /// <summary>格挡减伤倍率（× 0.5）。</summary>
        public const double BlockDamageMultiplier = 0.5;

        /// <summary>破击增伤倍率（× 1.1）。</summary>
        public const double PierceDamageMultiplier = 1.1;

        /// <summary>确定性概率判定刻度（万分位，0.01% 精度）。</summary>
        public const int ProbabilityResolution = 10000;

        private readonly List<ModifierEntry> _entries = new List<ModifierEntry>();
        private long _nextSequence;

        /// <summary>当前已挂载的只读修饰器快照（按注册顺序）。</summary>
        public IReadOnlyList<IEffectModifier> Modifiers
        {
            get
            {
                if (_entries.Count == 0)
                {
                    return Array.Empty<IEffectModifier>();
                }

                var list = new List<IEffectModifier>(_entries.Count);
                for (int i = 0; i < _entries.Count; i++)
                {
                    list.Add(_entries[i].Modifier);
                }

                return new ReadOnlyCollection<IEffectModifier>(list);
            }
        }

        /// <summary>当前已挂载修饰器数量。</summary>
        public int Count => _entries.Count;

        public EffectResolver()
        {
        }

        public EffectResolver(IEnumerable<IEffectModifier> initialModifiers)
        {
            if (initialModifiers == null)
            {
                throw new ArgumentNullException(nameof(initialModifiers));
            }

            foreach (IEffectModifier modifier in initialModifiers)
            {
                AddModifier(modifier);
            }
        }

        /// <summary>挂载一个效果修饰器。</summary>
        public void AddModifier(IEffectModifier modifier)
        {
            if (modifier == null)
            {
                throw new ArgumentNullException(nameof(modifier));
            }

            _entries.Add(new ModifierEntry(modifier, _nextSequence++));
        }

        /// <summary>便捷方法：按核心词条 ID 为指定单位挂载乘区修饰器。</summary>
        public KeywordDamageModifier AddKeywordEffect(
            string keywordId,
            string unitInstanceId,
            double percentPerStack,
            int stacks = 1,
            int priority = 0,
            KeywordCatalog catalog = null)
        {
            KeywordDamageModifier modifier = KeywordDamageModifier.FromKeywordId(
                keywordId,
                unitInstanceId,
                percentPerStack,
                stacks,
                priority,
                catalog);
            AddModifier(modifier);
            return modifier;
        }

        /// <summary>移除指定修饰器实例。</summary>
        public bool RemoveModifier(IEffectModifier modifier)
        {
            if (modifier == null)
            {
                return false;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Modifier, modifier))
                {
                    _entries.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>移除挂载在指定单位上的所有单体 KeywordDamageModifier。</summary>
        public int RemoveModifiersForUnit(string unitInstanceId)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId) || _entries.Count == 0)
            {
                return 0;
            }

            string targetId = unitInstanceId.Trim();
            int removed = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].Modifier is KeywordDamageModifier kwMod
                    && kwMod.Scope == EffectTargetScope.Unit
                    && StringComparer.Ordinal.Equals(kwMod.TargetUnitId, targetId))
                {
                    _entries.RemoveAt(i);
                    removed++;
                }
            }

            return removed;
        }

        /// <summary>清空全部已挂载的修饰器。</summary>
        public void ClearModifiers()
        {
            _entries.Clear();
        }

        /// <inheritdoc />
        public DamageResolutionResult ResolveDamage(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            int roundIndex = 0,
            TeamSide firstMover = TeamSide.Player)
        {
            return ResolveDamageInternal(attacker, defender, baseDamage, roundIndex, firstMover, out _);
        }

        /// <summary>
        /// 供 BattlePipeline 调用的解析入口：返回本次命中的单次效果修饰器列表，便于在本次出手结束后精确自动移除。
        /// </summary>
        internal DamageResolutionResult ResolveDamageForBattleAction(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            int roundIndex,
            TeamSide firstMover,
            out List<IEffectModifier> triggeredOneShots)
        {
            return ResolveDamageInternal(attacker, defender, baseDamage, roundIndex, firstMover, out triggeredOneShots);
        }

        /// <summary>按引用移除指定修饰器实例集合，返回实际移除数量。</summary>
        internal int RemoveModifierInstances(IReadOnlyList<IEffectModifier> modifiers)
        {
            if (modifiers == null || modifiers.Count == 0 || _entries.Count == 0)
            {
                return 0;
            }

            int removed = 0;
            for (int i = 0; i < modifiers.Count; i++)
            {
                if (RemoveModifier(modifiers[i]))
                {
                    removed++;
                }
            }

            return removed;
        }

        /// <inheritdoc />
        public int ConsumeOneShotModifiers(ICharacterBase actor)
        {
            if (actor == null || _entries.Count == 0)
            {
                return 0;
            }

            int removed = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                IEffectModifier modifier = _entries[i].Modifier;
                if (!modifier.IsOneShot)
                {
                    continue;
                }

                if (modifier is KeywordDamageModifier kwMod)
                {
                    bool matchesActor = kwMod.Scope == EffectTargetScope.Global
                        || (kwMod.Scope == EffectTargetScope.Team && kwMod.TargetTeam == actor.TeamSide)
                        || (kwMod.Scope == EffectTargetScope.Unit && StringComparer.Ordinal.Equals(kwMod.TargetUnitId, actor.InstanceId));
                    if (matchesActor)
                    {
                        _entries.RemoveAt(i);
                        removed++;
                    }
                }
            }

            return removed;
        }

        private DamageResolutionResult ResolveDamageInternal(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            int roundIndex,
            TeamSide firstMover,
            out List<IEffectModifier> triggeredOneShots)
        {
            if (attacker == null)
            {
                throw new ArgumentNullException(nameof(attacker));
            }

            if (defender == null)
            {
                throw new ArgumentNullException(nameof(defender));
            }

            triggeredOneShots = null;
            int safeBase = Math.Max(0, baseDamage);

            // 无任何修饰器时直接零开销透传，确保 100% 向后兼容
            if (_entries.Count == 0)
            {
                return DamageResolutionResult.Passthrough(safeBase);
            }

            var context = new DamageModifierContext(attacker, defender, safeBase, roundIndex, firstMover);

            // 按 Priority 升序稳定排序执行（同优先级保持注册顺序）
            var ordered = new List<ModifierEntry>(_entries);
            ordered.Sort(CompareEntries);

            for (int i = 0; i < ordered.Count; i++)
            {
                IEffectModifier modifier = ordered[i].Modifier;
                if (modifier.AppliesTo(context))
                {
                    modifier.Apply(context);
                    if (modifier.IsOneShot)
                    {
                        if (triggeredOneShots == null)
                        {
                            triggeredOneShots = new List<IEffectModifier>();
                        }

                        triggeredOneShots.Add(modifier);
                    }
                }
            }

            if (!context.HasAnyModifierApplied)
            {
                return DamageResolutionResult.Passthrough(safeBase);
            }

            double outgoingMult = context.NetOutgoingMultiplier;
            double incomingMult = context.NetIncomingMultiplier;
            double netMult = context.NetTotalMultiplier;

            int effectiveBase = context.EffectiveBaseDamage;
            int preShieldDamage = ComputeFinalDamage(effectiveBase, netMult);
            int shieldAbsorbed = Math.Min(preShieldDamage, context.ShieldAmount);
            int finalDamage = Math.Max(0, preShieldDamage - shieldAbsorbed);

            return new DamageResolutionResult(
                baseDamage: safeBase,
                finalDamage: finalDamage,
                outgoingMultiplier: outgoingMult,
                incomingMultiplier: incomingMult,
                netMultiplier: netMult,
                outgoingBonusPercent: context.OutgoingBonusPercent,
                outgoingReductionPercent: context.OutgoingReductionPercent,
                incomingBonusPercent: context.IncomingBonusPercent,
                incomingReductionPercent: context.IncomingReductionPercent,
                hasModifiersApplied: true,
                appliedTags: context.AppliedTags,
                critDamageBonusPercent: context.CritDamageBonusPercent,
                critDamageReductionPercent: context.CritDamageReductionPercent,
                critRateBonusPercent: context.CritRateBonusPercent,
                critRateReductionPercent: context.CritRateReductionPercent,
                blockRateBonusPercent: context.BlockRateBonusPercent,
                blockRateReductionPercent: context.BlockRateReductionPercent,
                pierceRateBonusPercent: context.PierceRateBonusPercent,
                pierceRateReductionPercent: context.PierceRateReductionPercent,
                effectiveBaseDamage: effectiveBase,
                attackFlatBonus: context.AttackFlatBonus,
                attackFlatReduction: context.AttackFlatReduction,
                defenseFlatBonus: context.DefenseFlatBonus,
                defenseFlatReduction: context.DefenseFlatReduction,
                shieldAmount: context.ShieldAmount,
                shieldAbsorbed: shieldAbsorbed);
        }

        /// <summary>
        /// 完整战斗伤害结算：先叠加伤害乘区与暴击/格挡/破击/暴伤修饰词条，再使用可注入随机源独立执行暴击与格挡/破击判定，
        /// 并在本次结算完成后自动移除本次触发的单次效果（暴击蓄力 / 暴击乏力 / 破击蓄力 / 破击乏力）。
        /// </summary>
        public DamageResolutionResult ResolveCombatDamage(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            IRandomSource randomSource,
            int roundIndex = 0,
            TeamSide firstMover = TeamSide.Player,
            double skillMultiplier = 1.0)
        {
            DamageResolutionResult modifierResult = ResolveDamageInternal(
                attacker,
                defender,
                baseDamage,
                roundIndex,
                firstMover,
                out List<IEffectModifier> triggeredOneShots);

            DamageResolutionResult finalResult = ApplyCombatRolls(
                modifierResult,
                attacker,
                defender,
                randomSource,
                skillMultiplier);

            if (triggeredOneShots != null && triggeredOneShots.Count > 0)
            {
                RemoveModifierInstances(triggeredOneShots);
            }

            return finalResult;
        }

        /// <summary>
        /// 在既有乘区解析结果之上独立执行暴击与格挡/破击判定并计算最终伤害。
        /// 当所有有效概率均为 0 且 skillMultiplier == 1.0 时不消耗随机源，结果与原乘区结算 100% 一致。
        /// </summary>
        public static DamageResolutionResult ApplyCombatRolls(
            DamageResolutionResult modifierResult,
            ICharacterBase attacker,
            ICharacterBase defender,
            IRandomSource randomSource,
            double skillMultiplier = 1.0)
        {
            if (modifierResult == null)
            {
                throw new ArgumentNullException(nameof(modifierResult));
            }

            if (attacker == null)
            {
                throw new ArgumentNullException(nameof(attacker));
            }

            if (defender == null)
            {
                throw new ArgumentNullException(nameof(defender));
            }

            if (double.IsNaN(skillMultiplier) || double.IsInfinity(skillMultiplier) || skillMultiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(skillMultiplier),
                    skillMultiplier,
                    "SkillMultiplier must be a non-negative finite number.");
            }

            double effectiveCritRate = Math.Max(
                0.0,
                attacker.CritRate + modifierResult.CritRateBonusPercent - modifierResult.CritRateReductionPercent);
            double critChance = Math.Max(0.0, effectiveCritRate - defender.CritResist);
            bool isCrit = RollProbability(critChance, randomSource);

            double effectiveBlockRate = Math.Max(
                0.0,
                defender.BlockRate + modifierResult.BlockRateBonusPercent - modifierResult.BlockRateReductionPercent);
            double effectivePierceRate = Math.Max(
                0.0,
                attacker.PierceRate + modifierResult.PierceRateBonusPercent - modifierResult.PierceRateReductionPercent);
            double netBlock = effectiveBlockRate - effectivePierceRate;
            bool isBlocked = false;
            bool isPierced = false;
            if (netBlock > 0.0)
            {
                isBlocked = RollProbability(netBlock, randomSource);
            }
            else if (netBlock < 0.0)
            {
                isPierced = RollProbability(Math.Abs(netBlock), randomSource);
            }

            bool isDefaultSkill = Math.Abs(skillMultiplier - 1.0) < 1e-12;
            if (!isCrit && !isBlocked && !isPierced && isDefaultSkill)
            {
                return modifierResult;
            }

            double critMult = isCrit
                ? Math.Max(
                    DamageModifierContext.MinMultiplier,
                    BaseCritMultiplier
                        + attacker.CritDamageBonus
                        + modifierResult.CritDamageBonusPercent
                        - modifierResult.CritDamageReductionPercent)
                : 1.0;

            double blockOrPierceMult = isBlocked
                ? BlockDamageMultiplier
                : (isPierced ? PierceDamageMultiplier : 1.0);

            double totalMultiplier = Math.Max(
                DamageModifierContext.MinMultiplier,
                modifierResult.NetMultiplier * skillMultiplier * critMult * blockOrPierceMult);

            int preShieldDamage = ComputeFinalDamage(modifierResult.EffectiveBaseDamage, totalMultiplier);
            int shieldAbsorbed = Math.Min(preShieldDamage, modifierResult.ShieldAmount);
            int finalDamage = Math.Max(0, preShieldDamage - shieldAbsorbed);

            var tags = new List<string>(modifierResult.AppliedTags.Count + 3);
            for (int i = 0; i < modifierResult.AppliedTags.Count; i++)
            {
                AddUniqueTag(tags, modifierResult.AppliedTags[i]);
            }

            if (isCrit)
            {
                AddUniqueTag(tags, "暴击");
            }

            if (isBlocked)
            {
                AddUniqueTag(tags, "格挡");
            }
            else if (isPierced)
            {
                AddUniqueTag(tags, "破击");
            }

            return new DamageResolutionResult(
                baseDamage: modifierResult.BaseDamage,
                finalDamage: finalDamage,
                outgoingMultiplier: modifierResult.OutgoingMultiplier,
                incomingMultiplier: modifierResult.IncomingMultiplier,
                netMultiplier: totalMultiplier,
                outgoingBonusPercent: modifierResult.OutgoingBonusPercent,
                outgoingReductionPercent: modifierResult.OutgoingReductionPercent,
                incomingBonusPercent: modifierResult.IncomingBonusPercent,
                incomingReductionPercent: modifierResult.IncomingReductionPercent,
                hasModifiersApplied: modifierResult.HasModifiersApplied || isCrit || isBlocked || isPierced || !isDefaultSkill,
                appliedTags: tags,
                critDamageBonusPercent: modifierResult.CritDamageBonusPercent,
                isCrit: isCrit,
                isBlocked: isBlocked,
                isPierced: isPierced,
                critMultiplier: critMult,
                blockOrPierceMultiplier: blockOrPierceMult,
                critDamageReductionPercent: modifierResult.CritDamageReductionPercent,
                critRateBonusPercent: modifierResult.CritRateBonusPercent,
                critRateReductionPercent: modifierResult.CritRateReductionPercent,
                blockRateBonusPercent: modifierResult.BlockRateBonusPercent,
                blockRateReductionPercent: modifierResult.BlockRateReductionPercent,
                pierceRateBonusPercent: modifierResult.PierceRateBonusPercent,
                pierceRateReductionPercent: modifierResult.PierceRateReductionPercent,
                effectiveBaseDamage: modifierResult.EffectiveBaseDamage,
                attackFlatBonus: modifierResult.AttackFlatBonus,
                attackFlatReduction: modifierResult.AttackFlatReduction,
                defenseFlatBonus: modifierResult.DefenseFlatBonus,
                defenseFlatReduction: modifierResult.DefenseFlatReduction,
                shieldAmount: modifierResult.ShieldAmount,
                shieldAbsorbed: shieldAbsorbed);
        }

        /// <summary>
        /// 使用可注入确定性随机源执行 [0, 1] 概率判定（<=0 恒为 false，>=1 恒为 true，均不消耗随机源）。
        /// </summary>
        public static bool RollProbability(double probability, IRandomSource randomSource)
        {
            if (double.IsNaN(probability) || probability <= 0.0)
            {
                return false;
            }

            if (probability >= 1.0)
            {
                return true;
            }

            if (randomSource == null)
            {
                throw new ArgumentNullException(
                    nameof(randomSource),
                    "IRandomSource is required when rolling a probability strictly between 0 and 1.");
            }

            int roll = randomSource.NextInclusive(0, ProbabilityResolution - 1);
            return roll < probability * ProbabilityResolution;
        }

        private static void AddUniqueTag(List<string> tags, string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(tags[i], tag))
                {
                    return;
                }
            }

            tags.Add(tag);
        }

        private static int ComputeFinalDamage(int safeBase, double netMultiplier)
        {
            if (safeBase <= 0 || netMultiplier <= DamageModifierContext.MinMultiplier)
            {
                return 0;
            }

            double scaled = safeBase * netMultiplier;
            if (double.IsNaN(scaled) || scaled <= 0.0)
            {
                return 0;
            }

            if (scaled >= int.MaxValue)
            {
                return int.MaxValue;
            }

            return Math.Max(0, (int)Math.Round(scaled, MidpointRounding.AwayFromZero));
        }

        private static int CompareEntries(ModifierEntry a, ModifierEntry b)
        {
            int priorityCompare = a.Modifier.Priority.CompareTo(b.Modifier.Priority);
            if (priorityCompare != 0)
            {
                return priorityCompare;
            }

            return a.Sequence.CompareTo(b.Sequence);
        }

        private readonly struct ModifierEntry
        {
            public readonly IEffectModifier Modifier;
            public readonly long Sequence;

            public ModifierEntry(IEffectModifier modifier, long sequence)
            {
                Modifier = modifier;
                Sequence = sequence;
            }
        }
    }
}
