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
            if (attacker == null)
            {
                throw new ArgumentNullException(nameof(attacker));
            }

            if (defender == null)
            {
                throw new ArgumentNullException(nameof(defender));
            }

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
                }
            }

            if (!context.HasAnyModifierApplied)
            {
                return DamageResolutionResult.Passthrough(safeBase);
            }

            double outgoingMult = context.NetOutgoingMultiplier;
            double incomingMult = context.NetIncomingMultiplier;
            double netMult = context.NetTotalMultiplier;

            int finalDamage = ComputeFinalDamage(safeBase, netMult);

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
                appliedTags: context.AppliedTags);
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
