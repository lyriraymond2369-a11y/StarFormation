using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Effects
{
    /// <summary>
    /// 伤害修饰乘区结算上下文：
    /// 集中收口攻击方造成伤害乘区（伤害提升/伤害降低）与受击方受到伤害乘区（受伤提升/受伤降低）的累加与下限夹紧，
    /// 保证任何叠层减伤都不会算出负倍率或负伤害。
    /// </summary>
    public sealed class DamageModifierContext
    {
        /// <summary>乘区倍率硬下限（夹紧至 >= 0.0，防止负伤害变成回血）。</summary>
        public const double MinMultiplier = 0.0;

        private readonly ICharacterBase _attacker;
        private readonly ICharacterBase _defender;
        private readonly int _baseDamage;
        private readonly int _roundIndex;
        private readonly TeamSide _firstMover;
        private readonly List<string> _appliedTags = new List<string>();
        private readonly ReadOnlyCollection<string> _readOnlyAppliedTags;

        private double _outgoingBonusPercent;
        private double _outgoingReductionPercent;
        private double _incomingBonusPercent;
        private double _incomingReductionPercent;
        private double _critDamageBonusPercent;
        private bool _hasAnyModifierApplied;

        /// <summary>攻击方单位。</summary>
        public ICharacterBase Attacker => _attacker;

        /// <summary>受击方单位。</summary>
        public ICharacterBase Defender => _defender;

        /// <summary>进入乘区结算前的基础伤害（已夹紧 >= 0）。</summary>
        public int BaseDamage => _baseDamage;

        /// <summary>当前大回合序号。</summary>
        public int RoundIndex => _roundIndex;

        /// <summary>本场战斗先手阵营。</summary>
        public TeamSide FirstMover => _firstMover;

        /// <summary>攻击方累计「伤害提升」百分比总和（如 0.80 表示 +80%）。</summary>
        public double OutgoingBonusPercent => _outgoingBonusPercent;

        /// <summary>攻击方累计「伤害降低」百分比总和（如 0.30 表示 -30%）。</summary>
        public double OutgoingReductionPercent => _outgoingReductionPercent;

        /// <summary>受击方累计「受伤提升」百分比总和（如 0.80 表示 +80%）。</summary>
        public double IncomingBonusPercent => _incomingBonusPercent;

        /// <summary>受击方累计「受伤降低」百分比总和（如 0.30 表示 -30%）。</summary>
        public double IncomingReductionPercent => _incomingReductionPercent;

        /// <summary>攻击方累计「暴伤提升」百分比总和（直接叠加在 200% 基础暴击倍率上，如 0.50 表示 +50%）。</summary>
        public double CritDamageBonusPercent => _critDamageBonusPercent;

        /// <summary>是否至少有一个修饰器参与了本次上下文结算。</summary>
        public bool HasAnyModifierApplied => _hasAnyModifierApplied;

        /// <summary>
        /// 攻击方造成伤害净倍率 = Max(0, 1 + 伤害提升总和 - 伤害降低总和)。
        /// </summary>
        public double NetOutgoingMultiplier =>
            Math.Max(MinMultiplier, 1.0 + _outgoingBonusPercent - _outgoingReductionPercent);

        /// <summary>
        /// 受击方受到伤害净倍率 = Max(0, 1 + 受伤提升总和 - 受伤降低总和)。
        /// </summary>
        public double NetIncomingMultiplier =>
            Math.Max(MinMultiplier, 1.0 + _incomingBonusPercent - _incomingReductionPercent);

        /// <summary>
        /// 综合净伤害倍率 = Max(0, NetOutgoingMultiplier * NetIncomingMultiplier)。
        /// </summary>
        public double NetTotalMultiplier =>
            Math.Max(MinMultiplier, NetOutgoingMultiplier * NetIncomingMultiplier);

        /// <summary>本次结算命中的修饰器可读标签列表（已去重、保持命中顺序）。</summary>
        public IReadOnlyList<string> AppliedTags => _readOnlyAppliedTags;

        public DamageModifierContext(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseDamage,
            int roundIndex = 0,
            TeamSide firstMover = TeamSide.Player)
        {
            _attacker = attacker ?? throw new ArgumentNullException(nameof(attacker));
            _defender = defender ?? throw new ArgumentNullException(nameof(defender));
            _baseDamage = Math.Max(0, baseDamage);
            _roundIndex = roundIndex;
            _firstMover = firstMover;
            _readOnlyAppliedTags = new ReadOnlyCollection<string>(_appliedTags);
        }

        /// <summary>累加攻击方「伤害提升」百分比（非负有限小数，如 0.25 表示 +25%）。</summary>
        public void AddDamageUpPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _outgoingBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「伤害降低」百分比（非负有限小数，如 0.30 表示 -30%）。</summary>
        public void AddDamageDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _outgoingReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「受伤提升」百分比（非负有限小数，如 0.50 表示 +50%）。</summary>
        public void AddDamageTakenUpPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _incomingBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「受伤降低」百分比（非负有限小数，如 0.30 表示 -30%）。</summary>
        public void AddDamageTakenDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _incomingReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「暴伤提升」百分比（非负有限小数，直接加在 200% 基础暴击倍率上，如 0.50 表示 +50%）。</summary>
        public void AddCritDamageBonusPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _critDamageBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>追加去重后的触发标签。</summary>
        public void AddTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return;
            }

            string trimmed = tag.Trim();
            for (int i = 0; i < _appliedTags.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_appliedTags[i], trimmed))
                {
                    return;
                }
            }

            _appliedTags.Add(trimmed);
        }

        private static void ValidateNonNegativeFinite(double value, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    "Modifier percent must be a non-negative finite number.");
            }
        }
    }

    /// <summary>
    /// 伤害修饰乘区结算后的不可变结果快照。
    /// </summary>
    public sealed class DamageResolutionResult
    {
        private readonly int _baseDamage;
        private readonly int _finalDamage;
        private readonly double _outgoingMultiplier;
        private readonly double _incomingMultiplier;
        private readonly double _netMultiplier;
        private readonly double _outgoingBonusPercent;
        private readonly double _outgoingReductionPercent;
        private readonly double _incomingBonusPercent;
        private readonly double _incomingReductionPercent;
        private readonly double _critDamageBonusPercent;
        private readonly bool _isCrit;
        private readonly bool _isBlocked;
        private readonly bool _isPierced;
        private readonly double _critMultiplier;
        private readonly double _blockOrPierceMultiplier;
        private readonly bool _hasModifiersApplied;
        private readonly IReadOnlyList<string> _appliedTags;

        public int BaseDamage => _baseDamage;
        public int FinalDamage => _finalDamage;
        public double OutgoingMultiplier => _outgoingMultiplier;
        public double IncomingMultiplier => _incomingMultiplier;
        public double NetMultiplier => _netMultiplier;
        public double OutgoingBonusPercent => _outgoingBonusPercent;
        public double OutgoingReductionPercent => _outgoingReductionPercent;
        public double IncomingBonusPercent => _incomingBonusPercent;
        public double IncomingReductionPercent => _incomingReductionPercent;
        public double CritDamageBonusPercent => _critDamageBonusPercent;
        public bool IsCrit => _isCrit;
        public bool IsBlocked => _isBlocked;
        public bool IsPierced => _isPierced;
        public double CritMultiplier => _critMultiplier;
        public double BlockOrPierceMultiplier => _blockOrPierceMultiplier;
        public bool HasModifiersApplied => _hasModifiersApplied;
        public IReadOnlyList<string> AppliedTags => _appliedTags;

        public DamageResolutionResult(
            int baseDamage,
            int finalDamage,
            double outgoingMultiplier,
            double incomingMultiplier,
            double netMultiplier,
            double outgoingBonusPercent,
            double outgoingReductionPercent,
            double incomingBonusPercent,
            double incomingReductionPercent,
            bool hasModifiersApplied,
            IReadOnlyList<string> appliedTags,
            double critDamageBonusPercent = 0.0,
            bool isCrit = false,
            bool isBlocked = false,
            bool isPierced = false,
            double critMultiplier = 1.0,
            double blockOrPierceMultiplier = 1.0)
        {
            _baseDamage = Math.Max(0, baseDamage);
            _finalDamage = Math.Max(0, finalDamage);
            _outgoingMultiplier = Math.Max(DamageModifierContext.MinMultiplier, outgoingMultiplier);
            _incomingMultiplier = Math.Max(DamageModifierContext.MinMultiplier, incomingMultiplier);
            _netMultiplier = Math.Max(DamageModifierContext.MinMultiplier, netMultiplier);
            _outgoingBonusPercent = outgoingBonusPercent;
            _outgoingReductionPercent = outgoingReductionPercent;
            _incomingBonusPercent = incomingBonusPercent;
            _incomingReductionPercent = incomingReductionPercent;
            _critDamageBonusPercent = Math.Max(0.0, critDamageBonusPercent);
            _isCrit = isCrit;
            _isBlocked = isBlocked;
            _isPierced = isPierced;
            _critMultiplier = Math.Max(DamageModifierContext.MinMultiplier, critMultiplier);
            _blockOrPierceMultiplier = Math.Max(DamageModifierContext.MinMultiplier, blockOrPierceMultiplier);
            _hasModifiersApplied = hasModifiersApplied;

            if (appliedTags == null || appliedTags.Count == 0)
            {
                _appliedTags = Array.Empty<string>();
            }
            else
            {
                var copy = new List<string>(appliedTags.Count);
                for (int i = 0; i < appliedTags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(appliedTags[i]))
                    {
                        copy.Add(appliedTags[i]);
                    }
                }

                _appliedTags = copy.Count == 0
                    ? (IReadOnlyList<string>)Array.Empty<string>()
                    : new ReadOnlyCollection<string>(copy);
            }
        }

        /// <summary>构造无任何修饰器生效时的透传结果快照。</summary>
        public static DamageResolutionResult Passthrough(int baseDamage)
        {
            int safeBase = Math.Max(0, baseDamage);
            return new DamageResolutionResult(
                baseDamage: safeBase,
                finalDamage: safeBase,
                outgoingMultiplier: 1.0,
                incomingMultiplier: 1.0,
                netMultiplier: 1.0,
                outgoingBonusPercent: 0.0,
                outgoingReductionPercent: 0.0,
                incomingBonusPercent: 0.0,
                incomingReductionPercent: 0.0,
                hasModifiersApplied: false,
                appliedTags: Array.Empty<string>());
        }
    }
}
