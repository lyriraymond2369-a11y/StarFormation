using System;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Effects
{
    /// <summary>
    /// 战斗效果修饰器类型枚举（4 项伤害乘区 + 8 项常驻暴击/格挡/破击/暴伤效果 + 4 项单次蓄力/乏力效果）。
    /// </summary>
    public enum KeywordDamageModifierKind
    {
        /// <summary>kw_dmg_up：增加攻击方造成的伤害百分比。</summary>
        DamageUp = 0,

        /// <summary>kw_dmg_down：降低攻击方造成的伤害百分比。</summary>
        DamageDown = 1,

        /// <summary>kw_dmg_taken_up：增加受击方受到的伤害百分比。</summary>
        DamageTakenUp = 2,

        /// <summary>kw_dmg_taken_down：降低受击方受到的伤害百分比。</summary>
        DamageTakenDown = 3,

        /// <summary>kw_crit_dmg_up：直接叠加在 200% 基础暴击倍率上的暴击伤害加成。</summary>
        CritDamageUp = 4,

        /// <summary>kw_crit_dmg_down：直接从 200% 基础暴击倍率扣除的暴击伤害减益。</summary>
        CritDamageDown = 5,

        /// <summary>kw_block_up：常驻提高受击方格挡率。</summary>
        BlockRateUp = 6,

        /// <summary>kw_block_down：常驻降低受击方格挡率。</summary>
        BlockRateDown = 7,

        /// <summary>kw_crit_rate_up：常驻提高攻击方暴击率。</summary>
        CritRateUp = 8,

        /// <summary>kw_crit_rate_down：常驻降低攻击方暴击率。</summary>
        CritRateDown = 9,

        /// <summary>kw_pierce_rate_up：常驻提高攻击方破击率。</summary>
        PierceRateUp = 10,

        /// <summary>kw_pierce_rate_down：常驻降低攻击方破击率。</summary>
        PierceRateDown = 11,

        /// <summary>kw_crit_charge（单次）：下次出手前临时提高暴击率，本次出手结束后自动移除。</summary>
        CritCharge = 12,

        /// <summary>kw_crit_fatigue（单次）：下次出手前临时降低暴击率，本次出手结束后自动移除。</summary>
        CritFatigue = 13,

        /// <summary>kw_pierce_charge（单次）：下次出手前临时提高破击率，本次出手结束后自动移除。</summary>
        PierceCharge = 14,

        /// <summary>kw_pierce_fatigue（单次）：下次出手前临时降低破击率，本次出手结束后自动移除。</summary>
        PierceFatigue = 15,

        /// <summary>kw_atk_up：提高攻击方攻击力固定值（如 【攻击提升-8】）。</summary>
        AttackUp = 16,

        /// <summary>kw_atk_down：降低攻击方攻击力固定值（如 【攻击降低-8】）。</summary>
        AttackDown = 17,

        /// <summary>kw_def_up：提高受击方防御力固定值（如 【防御提升-6】）。</summary>
        DefenseUp = 18,

        /// <summary>kw_def_down：降低受击方防御力固定值（如 【防御降低-6】）。</summary>
        DefenseDown = 19,

        /// <summary>kw_shield：为受击方提供可吸收等量伤害的护盾值（如 【护盾-400】）。</summary>
        Shield = 20,

        /// <summary>kw_point_gain：攻击结算后为自身增加大招点数（如 【点数获取-2】）。</summary>
        PointGain = 21,

        /// <summary>kw_point_loss：攻击结算后使目标降低大招点数（如 【点数降低-2】）。</summary>
        PointLoss = 22,

        /// <summary>kw_point_drain：攻击结算后汲取目标大招点数（如 【点数汲取-2】）。</summary>
        PointDrain = 23,

        /// <summary>kw_flat_dmg_up：乘区结算后固定增加伤害点数（如 【固伤提升-20】）。</summary>
        FlatDamageUp = 24,

        /// <summary>kw_flat_dmg_down：乘区结算后固定降低伤害点数，最低钳制为 0（如 【固伤降低-15】）。</summary>
        FlatDamageDown = 25,

        /// <summary>kw_battle_surge（单次）：本次攻击结算时攻击力倍率增加 X%，本次出手结束后自动移除（如 【战役激增-25】）。</summary>
        BattleSurge = 26
    }

    /// <summary>
    /// 效果修饰器的生效目标作用域。
    /// </summary>
    public enum EffectTargetScope
    {
        /// <summary>仅对指定 InstanceId 的单个单位生效。</summary>
        Unit = 0,

        /// <summary>对指定阵营的全部单位生效。</summary>
        Team = 1,

        /// <summary>对全场所有单位生效。</summary>
        Global = 2
    }

    /// <summary>
    /// 不可变的核心乘区词条伤害修饰器：
    /// 承载 kw_dmg_up / kw_dmg_down / kw_dmg_taken_up / kw_dmg_taken_down 的真实乘区结算与叠层累加。
    /// </summary>
    public sealed class KeywordDamageModifier : IEffectModifier
    {
        private readonly KeywordDamageModifierKind _kind;
        private readonly string _effectId;
        private readonly string _displayName;
        private readonly EffectTargetScope _scope;
        private readonly string _targetUnitId;
        private readonly TeamSide _targetTeam;
        private readonly double _percentPerStack;
        private readonly int _stacks;
        private readonly int _priority;
        private readonly DamageModifierChannel _channel;

        /// <summary>核心词条类型。</summary>
        public KeywordDamageModifierKind Kind => _kind;

        /// <summary>当前修饰器绑定的结算通道（OutgoingDamage = 匹配攻击方，IncomingDamage = 匹配受击方）。</summary>
        public DamageModifierChannel Channel => _channel;

        /// <inheritdoc />
        public string EffectId => _effectId;

        /// <inheritdoc />
        public string DisplayName => _displayName;

        /// <inheritdoc />
        public int Priority => _priority;

        /// <inheritdoc />
        public bool IsOneShot => IsOneShotKind(_kind);

        /// <summary>目标作用域（单体 / 阵营 / 全局）。</summary>
        public EffectTargetScope Scope => _scope;

        /// <summary>单体作用域绑定的单位 InstanceId（非 Unit 作用域时为空串）。</summary>
        public string TargetUnitId => _targetUnitId;

        /// <summary>阵营作用域绑定的阵营。</summary>
        public TeamSide TargetTeam => _targetTeam;

        /// <summary>单层百分比幅度（非负小数，如 0.25 表示 25%）。</summary>
        public double PercentPerStack => _percentPerStack;

        /// <summary>当前叠加层数（>= 1）。</summary>
        public int Stacks => _stacks;

        /// <summary>总百分比贡献（PercentPerStack * Stacks）。</summary>
        public double TotalPercent => _percentPerStack * _stacks;

        public KeywordDamageModifier(
            KeywordDamageModifierKind kind,
            string targetUnitId,
            double percentPerStack,
            int stacks = 1,
            int priority = 0,
            KeywordCatalog catalog = null,
            DamageModifierChannel? channelOverride = null)
            : this(
                kind,
                EffectTargetScope.Unit,
                targetUnitId,
                TeamSide.Player,
                percentPerStack,
                stacks,
                priority,
                catalog,
                channelOverride)
        {
        }

        public KeywordDamageModifier(
            KeywordDamageModifierKind kind,
            EffectTargetScope scope,
            string targetUnitId,
            TeamSide targetTeam,
            double percentPerStack,
            int stacks = 1,
            int priority = 0,
            KeywordCatalog catalog = null,
            DamageModifierChannel? channelOverride = null)
        {
            if (!Enum.IsDefined(typeof(KeywordDamageModifierKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Invalid KeywordDamageModifierKind.");
            }

            if (!Enum.IsDefined(typeof(EffectTargetScope), scope))
            {
                throw new ArgumentOutOfRangeException(nameof(scope), scope, "Invalid EffectTargetScope.");
            }

            if (channelOverride.HasValue && !Enum.IsDefined(typeof(DamageModifierChannel), channelOverride.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(channelOverride), channelOverride.Value, "Invalid DamageModifierChannel.");
            }

            if (scope == EffectTargetScope.Unit && string.IsNullOrWhiteSpace(targetUnitId))
            {
                throw new ArgumentException(
                    "TargetUnitId cannot be null or whitespace when Scope is Unit.",
                    nameof(targetUnitId));
            }

            if (double.IsNaN(percentPerStack) || double.IsInfinity(percentPerStack) || percentPerStack < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(percentPerStack),
                    percentPerStack,
                    "PercentPerStack must be a non-negative finite number.");
            }

            if (stacks <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stacks), stacks, "Stacks must be at least 1.");
            }

            _kind = kind;
            _effectId = ToKeywordId(kind);
            _displayName = ResolveDisplayName(_effectId, kind, catalog ?? KeywordCatalog.Default);
            _scope = scope;
            _targetUnitId = scope == EffectTargetScope.Unit ? targetUnitId.Trim() : string.Empty;
            _targetTeam = targetTeam;
            _percentPerStack = percentPerStack;
            _stacks = stacks;
            _priority = priority;
            _channel = channelOverride ?? (IsOutgoingKind(kind) ? DamageModifierChannel.OutgoingDamage : DamageModifierChannel.IncomingDamage);
        }

        /// <summary>返回叠层增加后的新不可变修饰器实例。</summary>
        public KeywordDamageModifier WithAddedStacks(int additionalStacks)
        {
            if (additionalStacks <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(additionalStacks),
                    additionalStacks,
                    "AdditionalStacks must be positive.");
            }

            return new KeywordDamageModifier(
                _kind,
                _scope,
                _targetUnitId,
                _targetTeam,
                _percentPerStack,
                checked(_stacks + additionalStacks),
                _priority,
                catalog: null,
                channelOverride: _channel);
        }

        /// <inheritdoc />
        public bool AppliesTo(DamageModifierContext context)
        {
            if (context == null)
            {
                return false;
            }

            ICharacterBase relevantUnit = _channel == DamageModifierChannel.OutgoingDamage
                ? context.Attacker
                : context.Defender;
            if (relevantUnit == null)
            {
                return false;
            }

            switch (_scope)
            {
                case EffectTargetScope.Unit:
                    return StringComparer.Ordinal.Equals(relevantUnit.InstanceId, _targetUnitId);
                case EffectTargetScope.Team:
                    return relevantUnit.TeamSide == _targetTeam;
                case EffectTargetScope.Global:
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc />
        public void Apply(DamageModifierContext context)
        {
            if (context == null || !AppliesTo(context))
            {
                return;
            }

            double contribution = TotalPercent;
            switch (_kind)
            {
                case KeywordDamageModifierKind.DamageUp:
                    context.AddDamageUpPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.DamageDown:
                    context.AddDamageDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.DamageTakenUp:
                    context.AddDamageTakenUpPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.DamageTakenDown:
                    context.AddDamageTakenDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.CritDamageUp:
                    context.AddCritDamageBonusPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.CritDamageDown:
                    context.AddCritDamageDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.BlockRateUp:
                    context.AddBlockRateUpPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.BlockRateDown:
                    context.AddBlockRateDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.CritRateUp:
                case KeywordDamageModifierKind.CritCharge:
                    context.AddCritRateUpPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.CritRateDown:
                case KeywordDamageModifierKind.CritFatigue:
                    context.AddCritRateDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.PierceRateUp:
                case KeywordDamageModifierKind.PierceCharge:
                    context.AddPierceRateUpPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.PierceRateDown:
                case KeywordDamageModifierKind.PierceFatigue:
                    context.AddPierceRateDownPercent(contribution, _displayName);
                    break;
                case KeywordDamageModifierKind.AttackUp:
                    context.AddAttackFlatBonus(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.AttackDown:
                    context.AddAttackFlatReduction(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.DefenseUp:
                    context.AddDefenseFlatBonus(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.DefenseDown:
                    context.AddDefenseFlatReduction(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.Shield:
                    context.AddShieldAmount(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.PointGain:
                    context.AddPointGain(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.PointLoss:
                    context.AddPointLoss(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.PointDrain:
                    context.AddPointDrain(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.FlatDamageUp:
                    context.AddFlatDamageUp(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.FlatDamageDown:
                    context.AddFlatDamageDown(ToFlatInt(contribution), _displayName);
                    break;
                case KeywordDamageModifierKind.BattleSurge:
                    context.AddAttackMultiplierBonusPercent(contribution, _displayName);
                    break;
            }
        }

        /// <summary>创建单体「伤害提升」(kw_dmg_up) 修饰器。</summary>
        public static KeywordDamageModifier DamageUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DamageUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「伤害降低」(kw_dmg_down) 修饰器。</summary>
        public static KeywordDamageModifier DamageDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DamageDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「受伤提升」(kw_dmg_taken_up) 修饰器。</summary>
        public static KeywordDamageModifier DamageTakenUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DamageTakenUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「受伤降低」(kw_dmg_taken_down) 修饰器。</summary>
        public static KeywordDamageModifier DamageTakenDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DamageTakenDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「暴伤提升」(kw_crit_dmg_up) 修饰器。</summary>
        public static KeywordDamageModifier CritDamageUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritDamageUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「暴伤降低」(kw_crit_dmg_down) 修饰器。</summary>
        public static KeywordDamageModifier CritDamageDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritDamageDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「格挡强化」(kw_block_up) 修饰器。</summary>
        public static KeywordDamageModifier BlockRateUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.BlockRateUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「格挡削弱」(kw_block_down) 修饰器。</summary>
        public static KeywordDamageModifier BlockRateDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.BlockRateDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「暴击提升」(kw_crit_rate_up) 修饰器。</summary>
        public static KeywordDamageModifier CritRateUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritRateUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「暴击降低」(kw_crit_rate_down) 修饰器。</summary>
        public static KeywordDamageModifier CritRateDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritRateDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「破击提升」(kw_pierce_rate_up) 修饰器。</summary>
        public static KeywordDamageModifier PierceRateUp(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PierceRateUp, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「破击降低」(kw_pierce_rate_down) 修饰器。</summary>
        public static KeywordDamageModifier PierceRateDown(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PierceRateDown, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体单次「暴击蓄力」(kw_crit_charge) 修饰器。</summary>
        public static KeywordDamageModifier CritCharge(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritCharge, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体单次「暴击乏力」(kw_crit_fatigue) 修饰器。</summary>
        public static KeywordDamageModifier CritFatigue(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.CritFatigue, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体单次「破击蓄力」(kw_pierce_charge) 修饰器。</summary>
        public static KeywordDamageModifier PierceCharge(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PierceCharge, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体单次「破击乏力」(kw_pierce_fatigue) 修饰器。</summary>
        public static KeywordDamageModifier PierceFatigue(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PierceFatigue, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体单次「战役激增」(kw_battle_surge) 修饰器（percentPerStack 如 0.25 代表 +25% 攻击力倍率）。</summary>
        public static KeywordDamageModifier BattleSurge(string unitInstanceId, double percentPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.BattleSurge, unitInstanceId, percentPerStack, stacks, priority);
        }

        /// <summary>创建单体「攻击提升」(kw_atk_up) 固定值修饰器。</summary>
        public static KeywordDamageModifier AttackUp(string unitInstanceId, int flatAmountPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.AttackUp, unitInstanceId, flatAmountPerStack, stacks, priority);
        }

        /// <summary>创建单体「攻击降低」(kw_atk_down) 固定值修饰器。</summary>
        public static KeywordDamageModifier AttackDown(string unitInstanceId, int flatAmountPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.AttackDown, unitInstanceId, flatAmountPerStack, stacks, priority);
        }

        /// <summary>创建单体「防御提升」(kw_def_up) 固定值修饰器。</summary>
        public static KeywordDamageModifier DefenseUp(string unitInstanceId, int flatAmountPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DefenseUp, unitInstanceId, flatAmountPerStack, stacks, priority);
        }

        /// <summary>创建单体「防御降低」(kw_def_down) 固定值修饰器。</summary>
        public static KeywordDamageModifier DefenseDown(string unitInstanceId, int flatAmountPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.DefenseDown, unitInstanceId, flatAmountPerStack, stacks, priority);
        }

        /// <summary>创建单体「护盾」(kw_shield) 吸收值修饰器（如 【护盾-400】 = 400 点护盾）。</summary>
        public static KeywordDamageModifier Shield(string unitInstanceId, int shieldAmountPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.Shield, unitInstanceId, shieldAmountPerStack, stacks, priority);
        }

        /// <summary>创建单体「点数获取」(kw_point_gain) 修饰器（如 【点数获取-2】 = +2 大招点）。</summary>
        public static KeywordDamageModifier PointGain(string unitInstanceId, int pointsPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PointGain, unitInstanceId, pointsPerStack, stacks, priority);
        }

        /// <summary>创建单体「点数降低」(kw_point_loss) 修饰器（如 【点数降低-2】 = 目标 -2 大招点）。</summary>
        public static KeywordDamageModifier PointLoss(string unitInstanceId, int pointsPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PointLoss, unitInstanceId, pointsPerStack, stacks, priority);
        }

        /// <summary>创建单体「点数汲取」(kw_point_drain) 修饰器（如 【点数汲取-2】 = 汲取目标 2 大招点）。</summary>
        public static KeywordDamageModifier PointDrain(string unitInstanceId, int pointsPerStack, int stacks = 1, int priority = 0)
        {
            return new KeywordDamageModifier(KeywordDamageModifierKind.PointDrain, unitInstanceId, pointsPerStack, stacks, priority);
        }

        /// <summary>创建单体「固伤提升」(kw_flat_dmg_up) 修饰器（默认绑定攻击方，可经 channelOverride 绑定受击方）。</summary>
        public static KeywordDamageModifier FlatDamageUp(
            string unitInstanceId,
            int flatAmountPerStack,
            int stacks = 1,
            int priority = 0,
            DamageModifierChannel? channelOverride = null)
        {
            return new KeywordDamageModifier(
                KeywordDamageModifierKind.FlatDamageUp,
                unitInstanceId,
                flatAmountPerStack,
                stacks,
                priority,
                catalog: null,
                channelOverride: channelOverride);
        }

        /// <summary>创建单体「固伤降低」(kw_flat_dmg_down) 修饰器（默认绑定受击方，可经 channelOverride 绑定攻击方）。</summary>
        public static KeywordDamageModifier FlatDamageDown(
            string unitInstanceId,
            int flatAmountPerStack,
            int stacks = 1,
            int priority = 0,
            DamageModifierChannel? channelOverride = null)
        {
            return new KeywordDamageModifier(
                KeywordDamageModifierKind.FlatDamageDown,
                unitInstanceId,
                flatAmountPerStack,
                stacks,
                priority,
                catalog: null,
                channelOverride: channelOverride);
        }

        /// <summary>判断指定效果类型是否为百分比类修饰器（需要按 /100.0 换算为小数倍率）；固定数值与点数类返回 false。</summary>
        public static bool IsPercentageKind(KeywordDamageModifierKind kind)
        {
            return kind != KeywordDamageModifierKind.AttackUp
                && kind != KeywordDamageModifierKind.AttackDown
                && kind != KeywordDamageModifierKind.DefenseUp
                && kind != KeywordDamageModifierKind.DefenseDown
                && kind != KeywordDamageModifierKind.Shield
                && kind != KeywordDamageModifierKind.PointGain
                && kind != KeywordDamageModifierKind.PointLoss
                && kind != KeywordDamageModifierKind.PointDrain
                && kind != KeywordDamageModifierKind.FlatDamageUp
                && kind != KeywordDamageModifierKind.FlatDamageDown;
        }

        /// <summary>按词条 ID 创建阵营作用域修饰器（对指定阵营全体生效）。</summary>
        public static KeywordDamageModifier FromKeywordIdForTeam(
            string keywordId,
            TeamSide targetTeam,
            double valuePerStack,
            int stacks = 1,
            int priority = 0,
            KeywordCatalog catalog = null)
        {
            if (string.IsNullOrWhiteSpace(keywordId))
            {
                throw new ArgumentException("KeywordId cannot be null or whitespace.", nameof(keywordId));
            }

            if (!TryParseKind(keywordId.Trim(), out KeywordDamageModifierKind kind))
            {
                throw new ArgumentException($"Unsupported damage modifier keywordId '{keywordId}'.", nameof(keywordId));
            }

            return new KeywordDamageModifier(
                kind,
                EffectTargetScope.Team,
                string.Empty,
                targetTeam,
                valuePerStack,
                stacks,
                priority,
                catalog);
        }

        /// <summary>判断指定效果类型是否为单次出手效果（出手结束后自动移除）。</summary>
        public static bool IsOneShotKind(KeywordDamageModifierKind kind)
        {
            return kind == KeywordDamageModifierKind.CritCharge
                || kind == KeywordDamageModifierKind.CritFatigue
                || kind == KeywordDamageModifierKind.PierceCharge
                || kind == KeywordDamageModifierKind.PierceFatigue
                || kind == KeywordDamageModifierKind.BattleSurge;
        }

        /// <summary>按词条 ID 创建单体修饰器（支持全部 16 项战斗效果词条 ID）。</summary>
        public static KeywordDamageModifier FromKeywordId(
            string keywordId,
            string unitInstanceId,
            double percentPerStack,
            int stacks = 1,
            int priority = 0,
            KeywordCatalog catalog = null)
        {
            if (string.IsNullOrWhiteSpace(keywordId))
            {
                throw new ArgumentException("KeywordId cannot be null or whitespace.", nameof(keywordId));
            }

            if (!TryParseKind(keywordId.Trim(), out KeywordDamageModifierKind kind))
            {
                throw new ArgumentException($"Unsupported damage modifier keywordId '{keywordId}'.", nameof(keywordId));
            }

            return new KeywordDamageModifier(kind, unitInstanceId, percentPerStack, stacks, priority, catalog);
        }

        /// <summary>尝试将词条 ID 映射为战斗效果修饰器类型。</summary>
        public static bool TryParseKind(string keywordId, out KeywordDamageModifierKind kind)
        {
            if (string.IsNullOrWhiteSpace(keywordId))
            {
                kind = default;
                return false;
            }

            switch (keywordId.Trim())
            {
                case KeywordEffectIds.DamageUp:
                    kind = KeywordDamageModifierKind.DamageUp;
                    return true;
                case KeywordEffectIds.DamageDown:
                    kind = KeywordDamageModifierKind.DamageDown;
                    return true;
                case KeywordEffectIds.DamageTakenUp:
                    kind = KeywordDamageModifierKind.DamageTakenUp;
                    return true;
                case KeywordEffectIds.DamageTakenDown:
                    kind = KeywordDamageModifierKind.DamageTakenDown;
                    return true;
                case KeywordEffectIds.CritDamageUp:
                    kind = KeywordDamageModifierKind.CritDamageUp;
                    return true;
                case KeywordEffectIds.CritDamageDown:
                    kind = KeywordDamageModifierKind.CritDamageDown;
                    return true;
                case KeywordEffectIds.BlockRateUp:
                    kind = KeywordDamageModifierKind.BlockRateUp;
                    return true;
                case KeywordEffectIds.BlockRateDown:
                    kind = KeywordDamageModifierKind.BlockRateDown;
                    return true;
                case KeywordEffectIds.CritRateUp:
                    kind = KeywordDamageModifierKind.CritRateUp;
                    return true;
                case KeywordEffectIds.CritRateDown:
                    kind = KeywordDamageModifierKind.CritRateDown;
                    return true;
                case KeywordEffectIds.PierceRateUp:
                    kind = KeywordDamageModifierKind.PierceRateUp;
                    return true;
                case KeywordEffectIds.PierceRateDown:
                    kind = KeywordDamageModifierKind.PierceRateDown;
                    return true;
                case KeywordEffectIds.CritCharge:
                    kind = KeywordDamageModifierKind.CritCharge;
                    return true;
                case KeywordEffectIds.CritFatigue:
                    kind = KeywordDamageModifierKind.CritFatigue;
                    return true;
                case KeywordEffectIds.PierceCharge:
                    kind = KeywordDamageModifierKind.PierceCharge;
                    return true;
                case KeywordEffectIds.PierceFatigue:
                    kind = KeywordDamageModifierKind.PierceFatigue;
                    return true;
                case KeywordEffectIds.AttackUp:
                    kind = KeywordDamageModifierKind.AttackUp;
                    return true;
                case KeywordEffectIds.AttackDown:
                    kind = KeywordDamageModifierKind.AttackDown;
                    return true;
                case KeywordEffectIds.DefenseUp:
                    kind = KeywordDamageModifierKind.DefenseUp;
                    return true;
                case KeywordEffectIds.DefenseDown:
                    kind = KeywordDamageModifierKind.DefenseDown;
                    return true;
                case KeywordEffectIds.Shield:
                    kind = KeywordDamageModifierKind.Shield;
                    return true;
                case KeywordEffectIds.PointGain:
                    kind = KeywordDamageModifierKind.PointGain;
                    return true;
                case KeywordEffectIds.PointLoss:
                    kind = KeywordDamageModifierKind.PointLoss;
                    return true;
                case KeywordEffectIds.PointDrain:
                    kind = KeywordDamageModifierKind.PointDrain;
                    return true;
                case KeywordEffectIds.FlatDamageUp:
                    kind = KeywordDamageModifierKind.FlatDamageUp;
                    return true;
                case KeywordEffectIds.FlatDamageDown:
                    kind = KeywordDamageModifierKind.FlatDamageDown;
                    return true;
                case KeywordEffectIds.BattleSurge:
                    kind = KeywordDamageModifierKind.BattleSurge;
                    return true;
                default:
                    kind = default;
                    return false;
            }
        }

        /// <summary>获取战斗效果类型对应的标准 KeywordId。</summary>
        public static string ToKeywordId(KeywordDamageModifierKind kind)
        {
            switch (kind)
            {
                case KeywordDamageModifierKind.DamageUp:
                    return KeywordEffectIds.DamageUp;
                case KeywordDamageModifierKind.DamageDown:
                    return KeywordEffectIds.DamageDown;
                case KeywordDamageModifierKind.DamageTakenUp:
                    return KeywordEffectIds.DamageTakenUp;
                case KeywordDamageModifierKind.DamageTakenDown:
                    return KeywordEffectIds.DamageTakenDown;
                case KeywordDamageModifierKind.CritDamageUp:
                    return KeywordEffectIds.CritDamageUp;
                case KeywordDamageModifierKind.CritDamageDown:
                    return KeywordEffectIds.CritDamageDown;
                case KeywordDamageModifierKind.BlockRateUp:
                    return KeywordEffectIds.BlockRateUp;
                case KeywordDamageModifierKind.BlockRateDown:
                    return KeywordEffectIds.BlockRateDown;
                case KeywordDamageModifierKind.CritRateUp:
                    return KeywordEffectIds.CritRateUp;
                case KeywordDamageModifierKind.CritRateDown:
                    return KeywordEffectIds.CritRateDown;
                case KeywordDamageModifierKind.PierceRateUp:
                    return KeywordEffectIds.PierceRateUp;
                case KeywordDamageModifierKind.PierceRateDown:
                    return KeywordEffectIds.PierceRateDown;
                case KeywordDamageModifierKind.CritCharge:
                    return KeywordEffectIds.CritCharge;
                case KeywordDamageModifierKind.CritFatigue:
                    return KeywordEffectIds.CritFatigue;
                case KeywordDamageModifierKind.PierceCharge:
                    return KeywordEffectIds.PierceCharge;
                case KeywordDamageModifierKind.PierceFatigue:
                    return KeywordEffectIds.PierceFatigue;
                case KeywordDamageModifierKind.AttackUp:
                    return KeywordEffectIds.AttackUp;
                case KeywordDamageModifierKind.AttackDown:
                    return KeywordEffectIds.AttackDown;
                case KeywordDamageModifierKind.DefenseUp:
                    return KeywordEffectIds.DefenseUp;
                case KeywordDamageModifierKind.DefenseDown:
                    return KeywordEffectIds.DefenseDown;
                case KeywordDamageModifierKind.Shield:
                    return KeywordEffectIds.Shield;
                case KeywordDamageModifierKind.PointGain:
                    return KeywordEffectIds.PointGain;
                case KeywordDamageModifierKind.PointLoss:
                    return KeywordEffectIds.PointLoss;
                case KeywordDamageModifierKind.PointDrain:
                    return KeywordEffectIds.PointDrain;
                case KeywordDamageModifierKind.FlatDamageUp:
                    return KeywordEffectIds.FlatDamageUp;
                case KeywordDamageModifierKind.FlatDamageDown:
                    return KeywordEffectIds.FlatDamageDown;
                case KeywordDamageModifierKind.BattleSurge:
                    return KeywordEffectIds.BattleSurge;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Invalid KeywordDamageModifierKind.");
            }
        }

        private static int ToFlatInt(double value)
        {
            if (double.IsNaN(value) || value <= 0.0)
            {
                return 0;
            }

            if (value >= int.MaxValue)
            {
                return int.MaxValue;
            }

            return Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
        }

        private static bool IsOutgoingKind(KeywordDamageModifierKind kind)
        {
            return kind != KeywordDamageModifierKind.DamageTakenUp
                && kind != KeywordDamageModifierKind.DamageTakenDown
                && kind != KeywordDamageModifierKind.BlockRateUp
                && kind != KeywordDamageModifierKind.BlockRateDown
                && kind != KeywordDamageModifierKind.DefenseUp
                && kind != KeywordDamageModifierKind.DefenseDown
                && kind != KeywordDamageModifierKind.Shield
                && kind != KeywordDamageModifierKind.FlatDamageDown;
        }

        private static string ResolveDisplayName(string keywordId, KeywordDamageModifierKind kind, KeywordCatalog catalog)
        {
            if (catalog != null && catalog.TryGetById(keywordId, out KeywordDefinition def))
            {
                return def.DisplayName;
            }

            switch (kind)
            {
                case KeywordDamageModifierKind.DamageUp:
                    return "伤害提升";
                case KeywordDamageModifierKind.DamageDown:
                    return "伤害降低";
                case KeywordDamageModifierKind.DamageTakenUp:
                    return "受伤提升";
                case KeywordDamageModifierKind.DamageTakenDown:
                    return "受伤降低";
                case KeywordDamageModifierKind.CritDamageUp:
                    return "暴伤提升";
                case KeywordDamageModifierKind.CritDamageDown:
                    return "暴伤降低";
                case KeywordDamageModifierKind.BlockRateUp:
                    return "格挡强化";
                case KeywordDamageModifierKind.BlockRateDown:
                    return "格挡削弱";
                case KeywordDamageModifierKind.CritRateUp:
                    return "暴击提升";
                case KeywordDamageModifierKind.CritRateDown:
                    return "暴击降低";
                case KeywordDamageModifierKind.PierceRateUp:
                    return "破击提升";
                case KeywordDamageModifierKind.PierceRateDown:
                    return "破击降低";
                case KeywordDamageModifierKind.CritCharge:
                    return "暴击蓄力";
                case KeywordDamageModifierKind.CritFatigue:
                    return "暴击乏力";
                case KeywordDamageModifierKind.PierceCharge:
                    return "破击蓄力";
                case KeywordDamageModifierKind.PierceFatigue:
                    return "破击乏力";
                case KeywordDamageModifierKind.AttackUp:
                    return "攻击提升";
                case KeywordDamageModifierKind.AttackDown:
                    return "攻击降低";
                case KeywordDamageModifierKind.DefenseUp:
                    return "防御提升";
                case KeywordDamageModifierKind.DefenseDown:
                    return "防御降低";
                case KeywordDamageModifierKind.Shield:
                    return "护盾";
                case KeywordDamageModifierKind.PointGain:
                    return "点数获取";
                case KeywordDamageModifierKind.PointLoss:
                    return "点数降低";
                case KeywordDamageModifierKind.PointDrain:
                    return "点数汲取";
                case KeywordDamageModifierKind.FlatDamageUp:
                    return "固伤提升";
                case KeywordDamageModifierKind.FlatDamageDown:
                    return "固伤降低";
                case KeywordDamageModifierKind.BattleSurge:
                    return "战役激增";
                default:
                    return keywordId;
            }
        }
    }
}
