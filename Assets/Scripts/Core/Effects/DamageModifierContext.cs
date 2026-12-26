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
        private double _critDamageReductionPercent;
        private double _critRateBonusPercent;
        private double _critRateReductionPercent;
        private double _blockRateBonusPercent;
        private double _blockRateReductionPercent;
        private double _pierceRateBonusPercent;
        private double _pierceRateReductionPercent;
        private int _attackFlatBonus;
        private int _attackFlatReduction;
        private double _attackMultiplierBonusPercent;
        private int _defenseFlatBonus;
        private int _defenseFlatReduction;
        private int _shieldAmount;
        private int _pointGainAmount;
        private int _pointLossAmount;
        private int _pointDrainAmount;
        private int _flatDamageUp;
        private int _flatDamageDown;
        private ElementType _attachedElement;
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

        /// <summary>攻击方累计「暴伤降低」百分比总和（直接扣除 200% 基础暴击倍率，如 0.50 表示 -50%）。</summary>
        public double CritDamageReductionPercent => _critDamageReductionPercent;

        /// <summary>攻击方累计暴击率加成总和（含常驻「暴击提升」与单次「暴击蓄力」）。</summary>
        public double CritRateBonusPercent => _critRateBonusPercent;

        /// <summary>攻击方累计暴击率减益总和（含常驻「暴击降低」与单次「暴击乏力」）。</summary>
        public double CritRateReductionPercent => _critRateReductionPercent;

        /// <summary>受击方累计「格挡强化」百分比总和。</summary>
        public double BlockRateBonusPercent => _blockRateBonusPercent;

        /// <summary>受击方累计「格挡削弱」百分比总和。</summary>
        public double BlockRateReductionPercent => _blockRateReductionPercent;

        /// <summary>攻击方累计破击率加成总和（含常驻「破击提升」与单次「破击蓄力」）。</summary>
        public double PierceRateBonusPercent => _pierceRateBonusPercent;

        /// <summary>攻击方累计破击率减益总和（含常驻「破击降低」与单次「破击乏力」）。</summary>
        public double PierceRateReductionPercent => _pierceRateReductionPercent;

        /// <summary>攻击方累计「攻击提升」固定值总和。</summary>
        public int AttackFlatBonus => _attackFlatBonus;

        /// <summary>攻击方累计「攻击降低」固定值总和。</summary>
        public int AttackFlatReduction => _attackFlatReduction;

        /// <summary>攻击方累计「战役激增」(kw_battle_surge) 攻击力倍率加成百分比总和（如 0.25 表示攻击力 ×1.25）。</summary>
        public double AttackMultiplierBonusPercent => _attackMultiplierBonusPercent;

        /// <summary>受击方累计「防御提升」固定值总和。</summary>
        public int DefenseFlatBonus => _defenseFlatBonus;

        /// <summary>受击方累计「防御降低」固定值总和。</summary>
        public int DefenseFlatReduction => _defenseFlatReduction;

        /// <summary>受击方累计「护盾」吸收值总和。</summary>
        public int ShieldAmount => _shieldAmount;

        /// <summary>攻击方累计「点数获取」大招点数总和。</summary>
        public int PointGainAmount => _pointGainAmount;

        /// <summary>攻击方对目标施加的累计「点数降低」大招点数总和。</summary>
        public int PointLossAmount => _pointLossAmount;

        /// <summary>攻击方对目标施加的累计「点数汲取」大招点数总和。</summary>
        public int PointDrainAmount => _pointDrainAmount;

        /// <summary>
        /// 累计「固伤提升」(kw_flat_dmg_up) 固定点数总和：
        /// 在最终乘区（含暴击/格挡/破击/技能倍率）计算完成后、护盾吸收之前执行 + FlatDamageUp - FlatDamageDown，并按 Math.Max(0, ...) 钳制。
        /// </summary>
        public int FlatDamageUp => _flatDamageUp;

        /// <summary>
        /// 累计「固伤降低」(kw_flat_dmg_down) 固定点数总和：
        /// 在最终乘区（含暴击/格挡/破击/技能倍率）计算完成后、护盾吸收之前执行 + FlatDamageUp - FlatDamageDown，并按 Math.Max(0, ...) 钳制。
        /// </summary>
        public int FlatDamageDown => _flatDamageDown;

        /// <summary>本次攻击通过修饰器附加的附着元素（默认 ElementType.None）。</summary>
        public ElementType AttachedElement => _attachedElement;

        /// <summary>应用攻击/防御固定值与【战役激增】攻击倍率修饰后的有效基础伤害（下限 0；无攻防修饰时与 BaseDamage 严格一致）。</summary>
        public int EffectiveBaseDamage
        {
            get
            {
                if (_attackFlatBonus == 0
                    && _attackFlatReduction == 0
                    && _attackMultiplierBonusPercent == 0.0
                    && _defenseFlatBonus == 0
                    && _defenseFlatReduction == 0)
                {
                    return _baseDamage;
                }

                int flatAdjustedAttack = Math.Max(0, _attacker.Attack + _attackFlatBonus - _attackFlatReduction);
                int effectiveAttack = _attackMultiplierBonusPercent > 0.0
                    ? Math.Max(0, (int)Math.Round(flatAdjustedAttack * (1.0 + _attackMultiplierBonusPercent), MidpointRounding.AwayFromZero))
                    : flatAdjustedAttack;
                int effectiveDefense = Math.Max(0, _defender.Defense + _defenseFlatBonus - _defenseFlatReduction);
                int attackDelta = effectiveAttack - _attacker.Attack;
                int defenseDelta = effectiveDefense - _defender.Defense;
                return Math.Max(0, _baseDamage + attackDelta - defenseDelta);
            }
        }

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

        /// <summary>累加攻击方「暴伤降低」百分比（非负有限小数，直接从暴击倍率扣除，如 0.50 表示 -50%）。</summary>
        public void AddCritDamageDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _critDamageReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方暴击率提升百分比（用于「暴击提升」与单次「暴击蓄力」）。</summary>
        public void AddCritRateUpPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _critRateBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方暴击率降低百分比（用于「暴击降低」与单次「暴击乏力」）。</summary>
        public void AddCritRateDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _critRateReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「格挡强化」百分比。</summary>
        public void AddBlockRateUpPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _blockRateBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「格挡削弱」百分比。</summary>
        public void AddBlockRateDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _blockRateReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方破击率提升百分比（用于「破击提升」与单次「破击蓄力」）。</summary>
        public void AddPierceRateUpPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _pierceRateBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方破击率降低百分比（用于「破击降低」与单次「破击乏力」）。</summary>
        public void AddPierceRateDownPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _pierceRateReductionPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「攻击提升」固定值（非负整数）。</summary>
        public void AddAttackFlatBonus(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _attackFlatBonus = checked(_attackFlatBonus + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「攻击降低」固定值（非负整数）。</summary>
        public void AddAttackFlatReduction(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _attackFlatReduction = checked(_attackFlatReduction + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「战役激增」(kw_battle_surge) 攻击力倍率加成百分比（非负有限小数，如 0.25 表示攻击力 ×1.25）。</summary>
        public void AddAttackMultiplierBonusPercent(double percent, string tag = null)
        {
            ValidateNonNegativeFinite(percent, nameof(percent));
            _attackMultiplierBonusPercent += percent;
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「防御提升」固定值（非负整数）。</summary>
        public void AddDefenseFlatBonus(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _defenseFlatBonus = checked(_defenseFlatBonus + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「防御降低」固定值（非负整数）。</summary>
        public void AddDefenseFlatReduction(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _defenseFlatReduction = checked(_defenseFlatReduction + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加受击方「护盾」吸收值（非负整数，如 【护盾-400】 = 400 点护盾）。</summary>
        public void AddShieldAmount(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _shieldAmount = checked(_shieldAmount + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加攻击方「点数获取」大招点数（非负整数，如 【点数获取-2】 = +2 点）。</summary>
        public void AddPointGain(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _pointGainAmount = checked(_pointGainAmount + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加对目标施加的「点数降低」大招点数（非负整数，如 【点数降低-2】 = 目标 -2 点）。</summary>
        public void AddPointLoss(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _pointLossAmount = checked(_pointLossAmount + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>累加对目标施加的「点数汲取」大招点数（非负整数，如 【点数汲取-2】 = 汲取目标 2 点）。</summary>
        public void AddPointDrain(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _pointDrainAmount = checked(_pointDrainAmount + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>
        /// 累加「固伤提升」(kw_flat_dmg_up) 固定点数（非负整数，如 【固伤提升-20】 = +20 点）。
        /// 结算阶段：所有乘区计算完成后执行 + FlatDamageUp - FlatDamageDown 并钳制 >= 0（护盾吸收之前）。
        /// </summary>
        public void AddFlatDamageUp(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _flatDamageUp = checked(_flatDamageUp + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>
        /// 累加「固伤降低」(kw_flat_dmg_down) 固定点数（非负整数，如 【固伤降低-15】 = -15 点）。
        /// 结算阶段：所有乘区计算完成后执行 + FlatDamageUp - FlatDamageDown 并钳制 >= 0（护盾吸收之前）。
        /// </summary>
        public void AddFlatDamageDown(int amount, string tag = null)
        {
            ValidateNonNegativeInt(amount, nameof(amount));
            _flatDamageDown = checked(_flatDamageDown + amount);
            _hasAnyModifierApplied = true;
            AddTag(tag);
        }

        /// <summary>设置本次攻击携带的附着元素（非 None 时生效；T20 地基暂不触发元素反应）。</summary>
        public void SetAttachedElement(ElementType element, string tag = null)
        {
            ElementTypeUtility.Validate(element, nameof(element));
            if (element == ElementType.None)
            {
                return;
            }

            _attachedElement = element;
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

        private static void ValidateNonNegativeInt(int value, string paramName)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    "Modifier amount must be a non-negative integer.");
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
        private readonly double _critDamageReductionPercent;
        private readonly double _critRateBonusPercent;
        private readonly double _critRateReductionPercent;
        private readonly double _blockRateBonusPercent;
        private readonly double _blockRateReductionPercent;
        private readonly double _pierceRateBonusPercent;
        private readonly double _pierceRateReductionPercent;
        private readonly int _effectiveBaseDamage;
        private readonly int _attackFlatBonus;
        private readonly int _attackFlatReduction;
        private readonly double _attackMultiplierBonusPercent;
        private readonly int _defenseFlatBonus;
        private readonly int _defenseFlatReduction;
        private readonly int _shieldAmount;
        private readonly int _shieldAbsorbed;
        private readonly int _pointGainAmount;
        private readonly int _pointLossAmount;
        private readonly int _pointDrainAmount;
        private readonly int _flatDamageUp;
        private readonly int _flatDamageDown;
        private readonly ElementType _attachedElement;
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
        public double CritDamageReductionPercent => _critDamageReductionPercent;
        public double CritRateBonusPercent => _critRateBonusPercent;
        public double CritRateReductionPercent => _critRateReductionPercent;
        public double BlockRateBonusPercent => _blockRateBonusPercent;
        public double BlockRateReductionPercent => _blockRateReductionPercent;
        public double PierceRateBonusPercent => _pierceRateBonusPercent;
        public double PierceRateReductionPercent => _pierceRateReductionPercent;
        public int EffectiveBaseDamage => _effectiveBaseDamage;
        public int AttackFlatBonus => _attackFlatBonus;
        public int AttackFlatReduction => _attackFlatReduction;
        public double AttackMultiplierBonusPercent => _attackMultiplierBonusPercent;
        public int DefenseFlatBonus => _defenseFlatBonus;
        public int DefenseFlatReduction => _defenseFlatReduction;
        public int ShieldAmount => _shieldAmount;
        public int ShieldAbsorbed => _shieldAbsorbed;
        public int PointGainAmount => _pointGainAmount;
        public int PointLossAmount => _pointLossAmount;
        public int PointDrainAmount => _pointDrainAmount;
        public int FlatDamageUp => _flatDamageUp;
        public int FlatDamageDown => _flatDamageDown;
        public ElementType AttachedElement => _attachedElement;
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
            double blockOrPierceMultiplier = 1.0,
            double critDamageReductionPercent = 0.0,
            double critRateBonusPercent = 0.0,
            double critRateReductionPercent = 0.0,
            double blockRateBonusPercent = 0.0,
            double blockRateReductionPercent = 0.0,
            double pierceRateBonusPercent = 0.0,
            double pierceRateReductionPercent = 0.0,
            int? effectiveBaseDamage = null,
            int attackFlatBonus = 0,
            int attackFlatReduction = 0,
            int defenseFlatBonus = 0,
            int defenseFlatReduction = 0,
            int shieldAmount = 0,
            int shieldAbsorbed = 0,
            int pointGainAmount = 0,
            int pointLossAmount = 0,
            int pointDrainAmount = 0,
            ElementType attachedElement = ElementType.None,
            int flatDamageUp = 0,
            int flatDamageDown = 0,
            double attackMultiplierBonusPercent = 0.0)
        {
            ElementTypeUtility.Validate(attachedElement, nameof(attachedElement));
            _baseDamage = Math.Max(0, baseDamage);
            _effectiveBaseDamage = effectiveBaseDamage.HasValue ? Math.Max(0, effectiveBaseDamage.Value) : _baseDamage;
            _finalDamage = Math.Max(0, finalDamage);
            _outgoingMultiplier = Math.Max(DamageModifierContext.MinMultiplier, outgoingMultiplier);
            _incomingMultiplier = Math.Max(DamageModifierContext.MinMultiplier, incomingMultiplier);
            _netMultiplier = Math.Max(DamageModifierContext.MinMultiplier, netMultiplier);
            _outgoingBonusPercent = outgoingBonusPercent;
            _outgoingReductionPercent = outgoingReductionPercent;
            _incomingBonusPercent = incomingBonusPercent;
            _incomingReductionPercent = incomingReductionPercent;
            _critDamageBonusPercent = Math.Max(0.0, critDamageBonusPercent);
            _critDamageReductionPercent = Math.Max(0.0, critDamageReductionPercent);
            _critRateBonusPercent = Math.Max(0.0, critRateBonusPercent);
            _critRateReductionPercent = Math.Max(0.0, critRateReductionPercent);
            _blockRateBonusPercent = Math.Max(0.0, blockRateBonusPercent);
            _blockRateReductionPercent = Math.Max(0.0, blockRateReductionPercent);
            _pierceRateBonusPercent = Math.Max(0.0, pierceRateBonusPercent);
            _pierceRateReductionPercent = Math.Max(0.0, pierceRateReductionPercent);
            _attackFlatBonus = Math.Max(0, attackFlatBonus);
            _attackFlatReduction = Math.Max(0, attackFlatReduction);
            _attackMultiplierBonusPercent = Math.Max(0.0, attackMultiplierBonusPercent);
            _defenseFlatBonus = Math.Max(0, defenseFlatBonus);
            _defenseFlatReduction = Math.Max(0, defenseFlatReduction);
            _shieldAmount = Math.Max(0, shieldAmount);
            _shieldAbsorbed = Math.Max(0, shieldAbsorbed);
            _pointGainAmount = Math.Max(0, pointGainAmount);
            _pointLossAmount = Math.Max(0, pointLossAmount);
            _pointDrainAmount = Math.Max(0, pointDrainAmount);
            _flatDamageUp = Math.Max(0, flatDamageUp);
            _flatDamageDown = Math.Max(0, flatDamageDown);
            _attachedElement = attachedElement;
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
