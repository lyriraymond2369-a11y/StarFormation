using System;
using System.Collections.Generic;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;

namespace StarGrid.Core
{
    /// <summary>
    /// 战斗运行时纯逻辑实体基类，统一承载玩家精灵、普通小怪与 Boss 实体。
    /// 实现 ICharacterBase（继承 IAttribute）契约；内部可变状态严格私有化，零 UnityEngine 依赖。
    /// </summary>
    public class CharacterBase : ICharacterBase
    {
        public const int MinSlotIndex = 1;
        public const int MaxSlotIndex = 9;
        public const int GridRows = 3;
        public const int GridColumns = 3;
        public const int DefaultDpsMaxUltimatePoints = 6;
        public const int DefaultBalancedMaxUltimatePoints = 5;
        public const int DefaultTankMaxUltimatePoints = 5;
        public const int DefaultSpeedsterMaxUltimatePoints = 4;
        public const int DefaultOtherMaxUltimatePoints = 4;

        private static readonly IRandomSource DefaultRandomSource = new ThreadSafeDefaultRandomSource();

        private readonly string _instanceId;
        private readonly RoleType _roleType;
        private readonly AdvancedRoleFlags _advancedRoleFlags;
        private readonly TeamSide _teamSide;
        private readonly CharacterProfile _profile;

        private int _slotIndex;
        private bool _isSlotLocked;

        private int _maxHp;
        private int _currentHp;
        private int _attack;
        private int _defense;
        private int _speed;
        private double _critRate;
        private readonly double _critResist;
        private double _blockRate;
        private double _pierceRate;
        private double _critDamageBonus;
        private readonly int _maxUltimatePoints;
        private int _currentUltimatePoints;
        private bool _uncapUltimatePoints;
        private int _currentShield;
        private int _maxShield;
        private ElementType _attachedElement;
        private ElementType _convertedElement;
        private int _elementConvertRemainingRounds;
        private readonly Queue<int> _deathRevivePercents = new Queue<int>();
        private bool _hasPendingDeathRevive;
        private int _pendingDeathRevivePercent;
        private int _pendingDeathReviveRestoredHp;
        private bool _isFrozen;
        private bool _isBurning;
        private int _elementClearMaxTurns;
        private int _elementClearRemainingTurns;
        private int _superconductVulnerabilityTurns;
        private bool _hasElectroChargedMark;
        private ParasiteEffect _parasiteEffect;
        private int _assistReserveStacks;
        private FocusMode _focusMode;
        private bool _clearFocusWhenShieldDepleted;
        private bool _hasPointReserve;
        private bool _isSpiritShackled;
        private bool _isStealthed;
        private int _shackleResistStacks;
        private double _blockPowerBonusRate;
        private double _blockRateDownRate;
        private double _critChargeBonusRate;
        private double _critFatiguePenaltyRate;
        private double _critRateDownRate;
        private double _critDamageDownRate;
        private double _pierceChargeBonusRate;
        private double _pierceFatiguePenaltyRate;
        private double _pierceRateDownRate;
        private double _battleSurgeBonusRate;
        private double _damageUpRate;
        private double _damageDownRate;
        private double _dynamicDamageUpRate;
        private double _damageTakenDownRate;
        private double _damageTakenUpRate;
        private double _healReductionRate;
        private int _flatDamageUpAmount;
        private int _flatDamageDownAmount;
        private int _extraTurnStacks;
        private bool _hasCutIn;
        private bool _hasBossTrait;
        private int _bonusMultiHitCount;
        private int _bonusAoeExtraCount;
        private bool _isImmuneToPointDrain;
        private bool _isImmuneToPointLoss;
        private bool _deathRaised;

        /// <summary>实体唯一实例标识。</summary>
        public string InstanceId => _instanceId;

        /// <summary>职业定位。</summary>
        public RoleType RoleType => _roleType;

        /// <summary>高级职业位掩码（可与 RoleType 叠加，默认 None）。</summary>
        public AdvancedRoleFlags AdvancedRoleFlags => _advancedRoleFlags;

        /// <summary>所属阵营。</summary>
        public TeamSide TeamSide => _teamSide;

        /// <summary>只读角色身份与技能档案（非空，未显式传入时按默认目录确定性解析）。</summary>
        public CharacterProfile Profile => _profile;

        /// <summary>九宫格槽位编号（1–9，列主序：前排 1/2/3、中排 4/5/6、后排 7/8/9）。</summary>
        public int SlotIndex => _slotIndex;

        /// <summary>九宫格行索引（0–2：0=上排 1/4/7，1=中排 2/5/8，2=下排 3/6/9）。</summary>
        public int Row => (_slotIndex - 1) % GridRows;

        /// <summary>九宫格列索引（0–2：0=前排 1/2/3，1=中排 4/5/6，2=后排 7/8/9）。</summary>
        public int Col => (_slotIndex - 1) / GridRows;

        /// <summary>站位是否已锁定（战斗期锁定后不可修改 SlotIndex）。</summary>
        public bool IsSlotLocked => _isSlotLocked;

        public int MaxHp => _maxHp;
        public int CurrentHp => _currentHp;
        public int Attack => _attack;
        public int Defense => _defense;
        public int Speed => _speed;
        public bool IsAlive => _currentHp > 0;

        /// <summary>暴击率（小数形式，未显式传参时按职业固定默认值初始化）。</summary>
        public double CritRate => _critRate;

        /// <summary>【暴击蓄力】提供的临时暴击率加成（小数形式，初始 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        public double CritChargeBonusRate => _critChargeBonusRate;

        /// <summary>【暴击乏力】提供的临时暴击率削减（小数形式，初始 0，阵亡或逆转时清空）。</summary>
        public double CritFatiguePenaltyRate => _critFatiguePenaltyRate;

        /// <summary>常驻【暴击降低-X】累计暴击率削减（小数形式，初始 0）。</summary>
        public double CritRateDownRate => _critRateDownRate;

        /// <summary>防暴率（小数形式，未显式传参时按职业固定默认值初始化）。</summary>
        public double CritResist => _critResist;

        /// <summary>格挡率（小数形式，未显式传参时按职业固定默认值初始化）。</summary>
        public double BlockRate => _blockRate;

        /// <summary>【格挡之力】提供的临时格挡率加成（小数形式，初始 0，受击后立即解除，阵亡时清空）。</summary>
        public double BlockPowerBonusRate => _blockPowerBonusRate;

        /// <summary>常驻【格挡削弱-X】累计格挡率削减（小数形式，初始 0）。</summary>
        public double BlockRateDownRate => _blockRateDownRate;

        /// <summary>当前有效格挡率（基础格挡率 + 格挡之力临时加成 - 格挡削弱，钳制在 [0.0, 1.0]）。</summary>
        public double EffectiveBlockRate => Math.Min(1.0, Math.Max(0.0, _blockRate + _blockPowerBonusRate - _blockRateDownRate));

        /// <summary>破击率（小数形式，未显式传参时按职业固定默认值初始化）。</summary>
        public double PierceRate => _pierceRate;

        /// <summary>【破击蓄力】提供的临时破击率加成（小数形式，初始 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        public double PierceChargeBonusRate => _pierceChargeBonusRate;

        /// <summary>【破击乏力】提供的临时破击率削减（小数形式，初始 0，阵亡或逆转时清空）。</summary>
        public double PierceFatiguePenaltyRate => _pierceFatiguePenaltyRate;

        /// <summary>常驻【破击降低-X】累计破击率削减（小数形式，初始 0）。</summary>
        public double PierceRateDownRate => _pierceRateDownRate;

        /// <summary>暴击伤害加成（直接加在 200% 基础暴击倍率上，默认 0）。</summary>
        public double CritDamageBonus => _critDamageBonus;

        /// <summary>常驻【暴伤降低-X】累计暴击伤害削减（小数形式，初始 0）。</summary>
        public double CritDamageDownRate => _critDamageDownRate;

        /// <summary>常驻【伤害提升-X】与动态伤害提升之和（小数形式，如 0.15 代表造成伤害提升 15%，默认 0）。</summary>
        public double DamageUpRate => _damageUpRate + _dynamicDamageUpRate;

        /// <summary>常驻【伤害降低-X】累计伤害削减比例（小数形式，初始 0）。</summary>
        public double DamageDownRate => _damageDownRate;

        /// <summary>动态【伤害提升-X】比例（如房间【齿轮协力】按存活敌人数实时计算，阵亡时清零，默认 0）。</summary>
        public double DynamicDamageUpRate => _dynamicDamageUpRate;

        /// <summary>单次【战役激增-X】攻击力倍率加成比例（小数形式，如 1.0 代表 +100% 攻击力倍率，本次攻击后自动移除，默认 0）。</summary>
        public double BattleSurgeBonusRate => _battleSurgeBonusRate;

        /// <summary>大回合末尾可额外执行的小回合数（【回合获取-X】，可叠加，阵亡时清零）。</summary>
        public int ExtraTurnStacks => _extraTurnStacks;

        /// <summary>当前是否持有【插队】标记（不可叠层，单单位上限 1 层；触发后立即消耗，阵亡时清零）。</summary>
        public bool HasCutIn => _hasCutIn;

        /// <summary>当前持有的【插队】层数（不可叠层，上限 1：0 表示未持有，1 表示已持有）。</summary>
        public int CutInStacks => _hasCutIn ? 1 : 0;

        /// <summary>是否具有【boss特性】。</summary>
        public bool HasBossTrait => _hasBossTrait;

        /// <summary>单位常驻附加的【连击-N】次数。</summary>
        public int BonusMultiHitCount => _bonusMultiHitCount;

        /// <summary>单位常驻附加的【群攻-N】份数。</summary>
        public int BonusAoeExtraCount => _bonusAoeExtraCount;

        /// <summary>常驻【受伤降低-X】减伤比例（小数形式，如 0.20 代表受击伤害降低 20%，默认 0）。</summary>
        public double DamageTakenDownRate => _damageTakenDownRate;

        /// <summary>【受伤提升-X】易伤比例（小数形式，如 0.15 代表受到的伤害提升 15%，默认 0）。</summary>
        public double DamageTakenUpRate => _damageTakenUpRate;

        /// <summary>【疗愈衰减-X】治疗效果削减比例（小数形式，钳制在 [0.0, 1.0]，如 0.30 代表受到的治疗降低 30%，默认 0）。</summary>
        public double HealReductionRate => _healReductionRate;

        /// <summary>常驻【固伤提升-X】固定增加伤害点数（在乘区结算后、护盾吸收前加算，默认 0）。</summary>
        public int FlatDamageUpAmount => _flatDamageUpAmount;

        /// <summary>常驻【固伤降低-X】固定降低伤害点数（在乘区结算后、护盾吸收前扣减，最低钳制为 0，默认 0）。</summary>
        public int FlatDamageDownAmount => _flatDamageDownAmount;

        /// <summary>是否免疫【点数汲取】。</summary>
        public bool IsImmuneToPointDrain => _isImmuneToPointDrain;

        /// <summary>是否免疫【点数降低】。</summary>
        public bool IsImmuneToPointLoss => _isImmuneToPointLoss;

        /// <summary>当前累计大招点数（运行时状态，初始 0）。</summary>
        public int CurrentUltimatePoints => _currentUltimatePoints;

        /// <summary>大招就绪所需点数上限（主攻 DPS 默认 6，均衡/坦克默认 5，速攻默认 4）。</summary>
        public int MaxUltimatePoints => _maxUltimatePoints;

        /// <summary>大招是否已积满就绪。</summary>
        public bool IsUltimateReady => _maxUltimatePoints > 0 && _currentUltimatePoints >= _maxUltimatePoints;

        /// <summary>是否取消大招点数获取上限（默认 false；为 true 时 GainUltimatePoints 不受 MaxUltimatePoints 截断，仅防 int 溢出）。</summary>
        public bool UncapUltimatePoints => _uncapUltimatePoints;

        /// <summary>受控方法：启用/关闭大招点数无上限获取（如【时空追溯】开战激活）。</summary>
        public void SetUncappedUltimatePoints(bool uncapped)
        {
            _uncapUltimatePoints = uncapped;
        }

        /// <summary>当前剩余护盾值（运行时状态，初始 0）。</summary>
        public int CurrentShield => _currentShield;

        /// <summary>当前护盾峰值/上限（无盾时为 0）。</summary>
        public int MaxShield => _maxShield;

        /// <summary>角色天生元素属性（来源于只读档案，默认 ElementType.None）。</summary>
        public ElementType Element => _profile != null ? _profile.Element : ElementType.None;

        /// <summary>【元素转化-X】赋予的临时转化元素（未转化时为 ElementType.None）。</summary>
        public ElementType ConvertedElement => _convertedElement;

        /// <summary>【元素转化-X】剩余完整大回合数（未转化时为 0，默认 1）。</summary>
        public int ElementConvertRemainingRounds => _elementConvertRemainingRounds;

        /// <summary>运行时有效元素：存在【元素转化】时优先返回转化元素，否则返回原生元素。</summary>
        public ElementType EffectiveElement => _convertedElement != ElementType.None ? _convertedElement : Element;

        /// <summary>当前持有的【死亡复生-X】层数（先进先出队列）。</summary>
        public int DeathReviveStacks => _deathRevivePercents.Count;

        /// <summary>当前是否持有【死亡复生-X】保护层。</summary>
        public bool HasDeathRevive => _deathRevivePercents.Count > 0;

        /// <summary>当前附着在单位身上的实时元素状态（初始为 ElementType.None，仅水/火/雷/草可直接附着）。</summary>
        public ElementType AttachedElement => _attachedElement;

        /// <summary>当前单位是否处于【冻结】状态。</summary>
        public bool IsFrozen => _isFrozen;

        /// <summary>当前单位是否处于【燃烧】状态（火+草可逆向触发，不可叠加）。</summary>
        public bool IsBurning => _isBurning;

        /// <summary>用于元素反应判定的有效底元素：若处于【冻结】则视同 ElementType.Cryo，否则返回 AttachedElement。</summary>
        public ElementType EffectiveAttachedElement => _isFrozen ? ElementType.Cryo : _attachedElement;

        /// <summary>【元素摆脱-N】配置的完整大回合阈值（默认 1）。</summary>
        public int ElementClearMaxTurns => _elementClearMaxTurns;

        /// <summary>当前附着元素距离【元素摆脱】自动清除的剩余完整大回合数（无附着时为 0）。</summary>
        public int ElementClearRemainingTurns => _elementClearRemainingTurns;

        /// <summary>超导反应施加的【受伤提升-50】剩余己方小回合数（0 表示未生效）。</summary>
        public int SuperconductVulnerabilityTurns => _superconductVulnerabilityTurns;

        /// <summary>当前是否处于超导【受伤提升-50】易伤状态。</summary>
        public bool HasSuperconductVulnerability => _superconductVulnerabilityTurns > 0;

        /// <summary>当前是否拥有感电反应施加的【电流感应】标记。</summary>
        public bool HasElectroChargedMark => _hasElectroChargedMark;

        /// <summary>当前挂载的【寄生-X】持续状态只读快照。</summary>
        public ParasiteEffect ParasiteEffect => _parasiteEffect;

        /// <summary>当前是否处于【寄生-X】生效状态。</summary>
        public bool HasParasite => _parasiteEffect.IsActive;

        /// <summary>当前【连携储备】叠层数（可叠加，出手后消耗 1 层立即触发 1 次【连携】）。</summary>
        public int AssistReserveStacks => _assistReserveStacks;

        /// <summary>当前【集中】伤害转移范围模式（同阵营同时最多 1 名单位持有，阵亡自动清除）。</summary>
        public FocusMode FocusMode => _focusMode;

        /// <summary>当前是否持有【集中】状态。</summary>
        public bool HasFocus => _focusMode != FocusMode.None;

        /// <summary>护盾值归零时是否自动取消【集中】状态（默认 false）。</summary>
        public bool ClearFocusWhenShieldDepleted => _clearFocusWhenShieldDepleted;

        /// <summary>受控方法：设置护盾归零时是否自动取消【集中】状态。</summary>
        public void SetFocusClearsOnShieldDepleted(bool enabled)
        {
            _clearFocusWhenShieldDepleted = enabled;
        }

        /// <summary>当前是否持有【点数储备】（最多 1 层，出手前消耗并充满大招点数至 MaxUltimatePoints）。</summary>
        public bool HasPointReserve => _hasPointReserve;

        /// <summary>当前是否处于【灵力枷锁】状态（最多 1 层，跳过下次出手并解除，不作为冰底参与元素反应）。</summary>
        public bool IsSpiritShackled => _isSpiritShackled;

        /// <summary>当前是否处于【隐身】状态（常规索敌退居末位，全员隐身时仍按横排顺位受击，阵亡自动移除）。</summary>
        public bool IsStealthed => _isStealthed;

        /// <summary>当前【枷锁抵抗】叠层数（可叠加，受【灵力枷锁】施加时消耗 1 层完全抵抗）。</summary>
        public int ShackleResistStacks => _shackleResistStacks;

        /// <summary>按职业获取默认大招点数上限（主攻 DPS=6，均衡 Balanced=5，坦克 Tank=5，速攻 Speedster=4）。</summary>
        public static int GetDefaultMaxUltimatePoints(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.DPS:
                    return DefaultDpsMaxUltimatePoints;
                case RoleType.Balanced:
                    return DefaultBalancedMaxUltimatePoints;
                case RoleType.Tank:
                    return DefaultTankMaxUltimatePoints;
                case RoleType.Speedster:
                    return DefaultSpeedsterMaxUltimatePoints;
                default:
                    return DefaultOtherMaxUltimatePoints;
            }
        }

        /// <summary>按职业获取固定默认暴击率。</summary>
        public static double GetDefaultCritRate(RoleType roleType) => RoleAttributeTemplates.Get(roleType).BaseCritRate;

        /// <summary>按职业获取固定默认防暴率。</summary>
        public static double GetDefaultCritResist(RoleType roleType) => RoleAttributeTemplates.Get(roleType).BaseCritResist;

        /// <summary>按职业获取固定默认格挡率。</summary>
        public static double GetDefaultBlockRate(RoleType roleType) => RoleAttributeTemplates.Get(roleType).BaseBlockRate;

        /// <summary>按职业获取固定默认破击率。</summary>
        public static double GetDefaultPierceRate(RoleType roleType) => RoleAttributeTemplates.Get(roleType).BasePierceRate;

        /// <summary>HP 实际发生变化时触发：(self, previousHp, currentHp)。</summary>
        public event Action<ICharacterBase, int, int> HpChanged;

        /// <summary>HP 从大于 0 降为 0 时触发（单次阵亡仅触发一次；复活后再次阵亡会重新触发）。</summary>
        public event Action<ICharacterBase> Died;

        /// <summary>已阵亡单位经由 Revive 恢复为存活态时触发：(self, restoredHp)。</summary>
        public event Action<ICharacterBase, int> Revived;

        /// <summary>单位回合开始时触发（阵亡单位不触发）。</summary>
        public event Action<ICharacterBase> TurnStarted;

        /// <summary>单位回合结束时触发（阵亡单位不触发）。</summary>
        public event Action<ICharacterBase> TurnEnded;

        /// <summary>布阵期槽位变更时触发：(self, previousSlot, currentSlot)。</summary>
        public event Action<ICharacterBase, int, int> SlotChanged;

        /// <summary>大招点数发生变化时触发：(self, previousPoints, currentPoints)。</summary>
        public event Action<ICharacterBase, int, int> UltimatePointsChanged;

        /// <summary>护盾值发生变化时触发：(self, previousShield, currentShield)。</summary>
        public event Action<ICharacterBase, int, int> ShieldChanged;

        /// <summary>单位实时元素附着状态发生变化时触发：(self, previousElement, currentElement)。</summary>
        public event Action<ICharacterBase, ElementType, ElementType> ElementAttachmentChanged;

        /// <summary>单位冻结状态发生变化时触发：(self, isFrozen)。</summary>
        public event Action<ICharacterBase, bool> FreezeStateChanged;

        /// <summary>单位燃烧状态发生变化时触发：(self, isBurning)。</summary>
        public event Action<ICharacterBase, bool> BurningStateChanged;

        /// <summary>
        /// 构造并初始化角色属性。
        /// 手动传入 override 值时严格对齐作者设定值且不触发随机浮动（也不会消耗随机源调用）；
        /// 未手动覆盖的项默认触发随机浮动；单元测试可显式注入固定种子 IRandomSource 以复现结果。
        /// </summary>
        public CharacterBase(
            RoleType roleType,
            TeamSide teamSide,
            int slotIndex,
            IRandomSource randomSource = null,
            string instanceId = null,
            int? maxHpOverride = null,
            int? attackOverride = null,
            int? defenseOverride = null,
            int? speedOverride = null,
            CharacterProfile profile = null,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            double critDamageBonus = 0.0,
            int? maxUltimatePointsOverride = null,
            AdvancedRoleFlags? advancedRoleFlags = null)
        {
            if (!Enum.IsDefined(typeof(RoleType), roleType))
            {
                throw new ArgumentOutOfRangeException(nameof(roleType), roleType, "Invalid RoleType.");
            }

            if (!Enum.IsDefined(typeof(TeamSide), teamSide))
            {
                throw new ArgumentOutOfRangeException(nameof(teamSide), teamSide, "Invalid TeamSide.");
            }

            ValidateSlotIndex(slotIndex);

            RoleAttributeTemplate template = RoleAttributeTemplates.Get(roleType);
            double resolvedCritRate = critRate ?? template.BaseCritRate;
            double resolvedCritResist = critResist ?? template.BaseCritResist;
            double resolvedBlockRate = blockRate ?? template.BaseBlockRate;
            double resolvedPierceRate = pierceRate ?? template.BasePierceRate;

            ValidateProbabilityRate(resolvedCritRate, nameof(critRate));
            ValidateProbabilityRate(resolvedCritResist, nameof(critResist));
            ValidateProbabilityRate(resolvedBlockRate, nameof(blockRate));
            ValidateProbabilityRate(resolvedPierceRate, nameof(pierceRate));
            ValidateNonNegativeFiniteRate(critDamageBonus, nameof(critDamageBonus));

            if (maxUltimatePointsOverride.HasValue && maxUltimatePointsOverride.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxUltimatePointsOverride),
                    maxUltimatePointsOverride.Value,
                    "MaxUltimatePointsOverride must be greater than 0.");
            }

            _instanceId = string.IsNullOrWhiteSpace(instanceId)
                ? Guid.NewGuid().ToString("N")
                : instanceId;
            _roleType = roleType;
            _teamSide = teamSide;
            _profile = profile ?? CharacterProfileCatalog.Default.Resolve(_instanceId, _roleType, _teamSide);
            AdvancedRoleFlags resolvedAdvancedFlags = advancedRoleFlags ?? (_profile != null ? _profile.AdvancedRoleFlags : AdvancedRoleFlags.None);
            AdvancedRoleFlagsUtility.Validate(resolvedAdvancedFlags, nameof(advancedRoleFlags));
            _advancedRoleFlags = resolvedAdvancedFlags;
            _slotIndex = slotIndex;
            _isSlotLocked = false;

            IRandomSource effectiveRandom = randomSource ?? DefaultRandomSource;
            _maxHp = ResolveStat(template.BaseMaxHp, template.MaxHpVariance, maxHpOverride, 1, nameof(maxHpOverride), effectiveRandom);
            _attack = ResolveStat(template.BaseAttack, template.AttackVariance, attackOverride, 0, nameof(attackOverride), effectiveRandom);
            _defense = ResolveStat(template.BaseDefense, template.DefenseVariance, defenseOverride, 0, nameof(defenseOverride), effectiveRandom);
            _speed = ResolveStat(template.BaseSpeed, template.SpeedVariance, speedOverride, 0, nameof(speedOverride), effectiveRandom);
            _critRate = resolvedCritRate;
            _critResist = resolvedCritResist;
            _blockRate = resolvedBlockRate;
            _pierceRate = resolvedPierceRate;
            _critDamageBonus = critDamageBonus;
            _maxUltimatePoints = maxUltimatePointsOverride ?? GetDefaultMaxUltimatePoints(roleType);
            _currentUltimatePoints = 0;
            _currentShield = 0;
            _maxShield = 0;
            _attachedElement = ElementType.None;
            _convertedElement = ElementType.None;
            _elementConvertRemainingRounds = 0;
            _hasPendingDeathRevive = false;
            _pendingDeathRevivePercent = 0;
            _pendingDeathReviveRestoredHp = 0;
            _isFrozen = false;
            _isBurning = false;
            _elementClearMaxTurns = ResolveInitialElementClearTurns(_profile);
            _elementClearRemainingTurns = 0;
            _superconductVulnerabilityTurns = 0;
            _hasElectroChargedMark = false;
            _parasiteEffect = ParasiteEffect.None;
            _assistReserveStacks = 0;
            _focusMode = FocusMode.None;
            _clearFocusWhenShieldDepleted = false;
            _hasPointReserve = false;
            _isSpiritShackled = false;
            _isStealthed = false;
            _shackleResistStacks = 0;
            _blockPowerBonusRate = 0.0;
            _blockRateDownRate = 0.0;
            _critChargeBonusRate = 0.0;
            _critFatiguePenaltyRate = 0.0;
            _critRateDownRate = 0.0;
            _critDamageDownRate = 0.0;
            _pierceChargeBonusRate = 0.0;
            _pierceFatiguePenaltyRate = 0.0;
            _pierceRateDownRate = 0.0;
            _damageUpRate = 0.0;
            _damageDownRate = 0.0;
            _damageTakenDownRate = 0.0;
            _damageTakenUpRate = 0.0;
            _healReductionRate = 0.0;
            _isImmuneToPointDrain = ResolveInitialKeywordImmunity(_profile, "点数汲取");
            _isImmuneToPointLoss = ResolveInitialKeywordImmunity(_profile, "点数降低");
            _currentHp = _maxHp;
            _deathRaised = false;
        }

        /// <summary>
        /// 从只读 <see cref="UnitTemplate"/> 实例化战斗角色：
        /// 模板携带的非 null 覆写值（暴击率/防暴率/格挡率/破击率/大招点数上限）直接覆盖生效；
        /// 为 null 时回退到职业默认模板值；四维默认采用模板固定值（亦允许调用方传入加成后覆写值）。
        /// </summary>
        public static CharacterBase FromTemplate(
            UnitTemplate template,
            TeamSide teamSide,
            int slotIndex,
            IRandomSource randomSource = null,
            int? maxHpOverride = null,
            int? attackOverride = null,
            int? defenseOverride = null,
            int? speedOverride = null,
            CharacterProfile profile = null,
            double critDamageBonus = 0.0)
        {
            if (template == null)
            {
                throw new ArgumentNullException(nameof(template));
            }

            return new CharacterBase(
                roleType: template.RoleType,
                teamSide: teamSide,
                slotIndex: slotIndex,
                randomSource: randomSource,
                instanceId: template.UnitId,
                maxHpOverride: maxHpOverride ?? template.MaxHp,
                attackOverride: attackOverride ?? template.Attack,
                defenseOverride: defenseOverride ?? template.Defense,
                speedOverride: speedOverride ?? template.Speed,
                profile: profile,
                critRate: template.CritRate,
                critResist: template.CritResist,
                blockRate: template.BlockRate,
                pierceRate: template.PierceRate,
                critDamageBonus: critDamageBonus,
                maxUltimatePointsOverride: template.MaxUltimatePoints,
                advancedRoleFlags: template.AdvancedRoleFlags);
        }

        /// <summary>
        /// 应用外部已计算完成的最终伤害；内部仅执行 HP 扣减、[0, MaxHp] 钳制与阵亡判定。
        /// </summary>
        public int TakeDamage(int finalDamage)
        {
            if (finalDamage < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(finalDamage),
                    finalDamage,
                    "finalDamage must be non-negative.");
            }

            if (!IsAlive || finalDamage == 0)
            {
                return 0;
            }

            int previousHp = _currentHp;
            long nextHp = (long)_currentHp - finalDamage;
            _currentHp = nextHp <= 0L ? 0 : (int)nextHp;
            ClampHpValue();

            int appliedDamage = previousHp - _currentHp;
            if (appliedDamage != 0)
            {
                HpChanged?.Invoke(this, previousHp, _currentHp);
            }

            if (_currentHp == 0 && _deathRevivePercents.Count > 0)
            {
                int restorePercent = _deathRevivePercents.Dequeue();
                int computedHp = ElementReactionResolver.ScaleReactionAmount(_maxHp, restorePercent / 100.0);
                int restoredHp = Math.Min(_maxHp, Math.Max(1, computedHp));
                _currentHp = restoredHp;
                _deathRaised = false;
                _hasPendingDeathRevive = true;
                _pendingDeathRevivePercent = restorePercent;
                _pendingDeathReviveRestoredHp = restoredHp;
                HpChanged?.Invoke(this, 0, _currentHp);
                return appliedDamage;
            }

            RaiseDeathIfNeeded();
            return appliedDamage;
        }

        /// <summary>
        /// 受控治疗（对应【生命补给】；【生命恢复】亦经此方法结算，统一受【疗愈衰减】削减）；已阵亡单位不会恢复生命。
        /// </summary>
        public int Heal(int amount)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amount),
                    amount,
                    "Heal amount must be non-negative.");
            }

            if (!IsAlive || amount == 0)
            {
                return 0;
            }

            double effectiveMultiplier = Math.Max(0.0, Math.Min(1.0, 1.0 - _healReductionRate));
            int effectiveAmount = effectiveMultiplier >= 1.0
                ? amount
                : (effectiveMultiplier <= 0.0
                    ? 0
                    : (int)Math.Round(amount * effectiveMultiplier, MidpointRounding.AwayFromZero));

            if (effectiveAmount <= 0)
            {
                return 0;
            }

            int previousHp = _currentHp;
            long nextHp = (long)_currentHp + effectiveAmount;
            _currentHp = nextHp >= _maxHp ? _maxHp : (int)nextHp;
            ClampHpValue();

            int actualHeal = _currentHp - previousHp;
            if (actualHeal != 0)
            {
                HpChanged?.Invoke(this, previousHp, _currentHp);
            }

            return actualHeal;
        }

        /// <summary>
        /// 施加【疗愈衰减-X】：仅存活单位生效，按 percent / 100.0 叠加至 HealReductionRate 并钳制在 [0.0, 1.0]，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyHealReductionPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _healReductionRate;
            double next = Math.Min(1.0, Math.Max(0.0, _healReductionRate + (percent / 100.0)));
            _healReductionRate = next;
            return Math.Max(0.0, _healReductionRate - previous);
        }

        /// <summary>移除指定幅度的【疗愈衰减-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveHealReductionPercent(int percent)
        {
            if (percent <= 0 || _healReductionRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _healReductionRate;
            _healReductionRate = Math.Max(0.0, _healReductionRate - (percent / 100.0));
            return Math.Max(0.0, previous - _healReductionRate);
        }

        /// <summary>移除指定幅度的【受伤提升-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveDamageTakenUpPercent(int percent)
        {
            if (percent <= 0 || _damageTakenUpRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _damageTakenUpRate;
            _damageTakenUpRate = Math.Max(0.0, _damageTakenUpRate - (percent / 100.0));
            return Math.Max(0.0, previous - _damageTakenUpRate);
        }

        /// <summary>施加常驻【伤害降低-X】（仅存活单位生效），返回实际增加的小数幅度。</summary>
        public double ApplyDamageDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _damageDownRate;
            _damageDownRate = Math.Max(0.0, _damageDownRate + (percent / 100.0));
            return Math.Max(0.0, _damageDownRate - previous);
        }

        /// <summary>移除指定幅度的【伤害降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveDamageDownPercent(int percent)
        {
            if (percent <= 0 || _damageDownRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _damageDownRate;
            _damageDownRate = Math.Max(0.0, _damageDownRate - (percent / 100.0));
            return Math.Max(0.0, previous - _damageDownRate);
        }

        /// <summary>施加常驻【暴击降低-X】（仅存活单位生效），返回实际增加的小数幅度。</summary>
        public double ApplyCritRateDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _critRateDownRate;
            _critRateDownRate = Math.Max(0.0, _critRateDownRate + (percent / 100.0));
            return Math.Max(0.0, _critRateDownRate - previous);
        }

        /// <summary>移除指定幅度的【暴击降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveCritRateDownPercent(int percent)
        {
            if (percent <= 0 || _critRateDownRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _critRateDownRate;
            _critRateDownRate = Math.Max(0.0, _critRateDownRate - (percent / 100.0));
            return Math.Max(0.0, previous - _critRateDownRate);
        }

        /// <summary>施加常驻【暴伤降低-X】（仅存活单位生效），返回实际增加的小数幅度。</summary>
        public double ApplyCritDamageDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _critDamageDownRate;
            _critDamageDownRate = Math.Max(0.0, _critDamageDownRate + (percent / 100.0));
            return Math.Max(0.0, _critDamageDownRate - previous);
        }

        /// <summary>移除指定幅度的【暴伤降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveCritDamageDownPercent(int percent)
        {
            if (percent <= 0 || _critDamageDownRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _critDamageDownRate;
            _critDamageDownRate = Math.Max(0.0, _critDamageDownRate - (percent / 100.0));
            return Math.Max(0.0, previous - _critDamageDownRate);
        }

        /// <summary>施加【暴击乏力-X】临时暴击率削减（仅存活单位生效）。</summary>
        public void ApplyCritFatigue(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return;
            }

            _critFatiguePenaltyRate = Math.Min(1.0, _critFatiguePenaltyRate + (percent / 100.0));
        }

        /// <summary>解除或削减【暴击乏力-X】（传入 &lt;= 0 时清空），返回实际移除的小数幅度。</summary>
        public double RemoveCritFatigue(int percent = 0)
        {
            if (_critFatiguePenaltyRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _critFatiguePenaltyRate;
            _critFatiguePenaltyRate = percent <= 0
                ? 0.0
                : Math.Max(0.0, _critFatiguePenaltyRate - (percent / 100.0));
            return Math.Max(0.0, previous - _critFatiguePenaltyRate);
        }

        /// <summary>施加常驻【破击降低-X】（仅存活单位生效），返回实际增加的小数幅度。</summary>
        public double ApplyPierceRateDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _pierceRateDownRate;
            _pierceRateDownRate = Math.Max(0.0, _pierceRateDownRate + (percent / 100.0));
            return Math.Max(0.0, _pierceRateDownRate - previous);
        }

        /// <summary>移除指定幅度的【破击降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemovePierceRateDownPercent(int percent)
        {
            if (percent <= 0 || _pierceRateDownRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _pierceRateDownRate;
            _pierceRateDownRate = Math.Max(0.0, _pierceRateDownRate - (percent / 100.0));
            return Math.Max(0.0, previous - _pierceRateDownRate);
        }

        /// <summary>施加【破击乏力-X】临时破击率削减（仅存活单位生效）。</summary>
        public void ApplyPierceFatigue(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return;
            }

            _pierceFatiguePenaltyRate = Math.Min(1.0, _pierceFatiguePenaltyRate + (percent / 100.0));
        }

        /// <summary>解除或削减【破击乏力-X】（传入 &lt;= 0 时清空），返回实际移除的小数幅度。</summary>
        public double RemovePierceFatigue(int percent = 0)
        {
            if (_pierceFatiguePenaltyRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _pierceFatiguePenaltyRate;
            _pierceFatiguePenaltyRate = percent <= 0
                ? 0.0
                : Math.Max(0.0, _pierceFatiguePenaltyRate - (percent / 100.0));
            return Math.Max(0.0, previous - _pierceFatiguePenaltyRate);
        }

        /// <summary>施加常驻【格挡削弱-X】（仅存活单位生效），返回实际增加的小数幅度。</summary>
        public double ApplyBlockRateDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _blockRateDownRate;
            _blockRateDownRate = Math.Max(0.0, _blockRateDownRate + (percent / 100.0));
            return Math.Max(0.0, _blockRateDownRate - previous);
        }

        /// <summary>移除指定幅度的【格挡削弱-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        public double RemoveBlockRateDownPercent(int percent)
        {
            if (percent <= 0 || _blockRateDownRate <= 0.0)
            {
                return 0.0;
            }

            double previous = _blockRateDownRate;
            _blockRateDownRate = Math.Max(0.0, _blockRateDownRate - (percent / 100.0));
            return Math.Max(0.0, previous - _blockRateDownRate);
        }

        /// <summary>
        /// 按最大生命值百分比受控治疗（对应【生命恢复-X】，maxHpRatio 为小数比例，如 0.20 代表 MaxHp × 20%，四舍五入 AwayFromZero）。
        /// 已阵亡单位不会恢复生命。
        /// </summary>
        public int HealByMaxHpPercent(double maxHpRatio)
        {
            ValidateNonNegativeFiniteRate(maxHpRatio, nameof(maxHpRatio));

            if (!IsAlive || maxHpRatio == 0.0)
            {
                return 0;
            }

            int amount = ElementReactionResolver.ScaleReactionAmount(_maxHp, maxHpRatio);
            return Heal(amount);
        }

        /// <summary>
        /// 施加【生命提升-X】：仅存活单位生效；
        /// 按 delta = Round(MaxHp * percent / 100.0, AwayFromZero) 同步提升 MaxHp 与 CurrentHp，
        /// 保证结果不超出新 MaxHp 且不复活阵亡单位；percent &lt;= 0 时安全返回 0。
        /// </summary>
        public int ApplyHpBoostPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0;
            }

            int delta = (int)Math.Round(_maxHp * (percent / 100.0), MidpointRounding.AwayFromZero);
            if (delta <= 0)
            {
                return 0;
            }

            int previousMaxHp = _maxHp;
            int previousHp = _currentHp;

            long nextMaxHp = (long)_maxHp + delta;
            _maxHp = nextMaxHp >= int.MaxValue ? int.MaxValue : (int)nextMaxHp;

            int appliedDelta = _maxHp - previousMaxHp;
            if (appliedDelta <= 0)
            {
                return 0;
            }

            long nextHp = (long)_currentHp + appliedDelta;
            _currentHp = nextHp >= _maxHp ? _maxHp : (int)nextHp;
            ClampHpValue();

            if (_currentHp != previousHp)
            {
                HpChanged?.Invoke(this, previousHp, _currentHp);
            }

            return appliedDelta;
        }

        /// <summary>施加常驻【攻击提升-X】（仅存活单位生效，直接提升 Attack 固定点数，返回实际增量）。</summary>
        public int ApplyAttackUpFlat(int amount)
        {
            if (!IsAlive || amount <= 0)
            {
                return 0;
            }

            int previous = _attack;
            long next = (long)_attack + amount;
            _attack = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _attack - previous;
        }

        /// <summary>施加常驻【攻击降低-X】（仅存活单位生效，直接降低 Attack 固定点数，最低降至 0，返回实际降幅）。</summary>
        public int ApplyAttackDownFlat(int amount)
        {
            if (!IsAlive || amount <= 0 || _attack <= 0)
            {
                return 0;
            }

            int previous = _attack;
            long next = (long)_attack - amount;
            _attack = next <= 0 ? 0 : (int)next;
            return previous - _attack;
        }

        /// <summary>施加常驻【防御提升-X】（仅存活单位生效，直接提升 Defense 固定点数，返回实际增量）。</summary>
        public int ApplyDefenseUpFlat(int amount)
        {
            if (!IsAlive || amount <= 0)
            {
                return 0;
            }

            int previous = _defense;
            long next = (long)_defense + amount;
            _defense = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _defense - previous;
        }

        /// <summary>施加常驻【防御降低-X】（仅存活单位生效，直接降低 Defense 固定点数，最低降至 0，返回实际降幅）。</summary>
        public int ApplyDefenseDownFlat(int amount)
        {
            if (!IsAlive || amount <= 0 || _defense <= 0)
            {
                return 0;
            }

            int previous = _defense;
            long next = (long)_defense - amount;
            _defense = next <= 0 ? 0 : (int)next;
            return previous - _defense;
        }

        /// <summary>施加开战【速度提升-X】（仅存活单位且仅限战斗开始阶段生效，直接提升 Speed 固定点数，返回实际增量）。</summary>
        public int ApplySpeedUpFlat(int amount)
        {
            if (!IsAlive || amount <= 0)
            {
                return 0;
            }

            int previous = _speed;
            long next = (long)_speed + amount;
            _speed = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _speed - previous;
        }

        /// <summary>施加开战【速度降低-X】（仅存活单位且仅限战斗开始阶段生效，直接降低 Speed 固定点数，最低降至 0，返回实际降幅）。</summary>
        public int ApplySpeedDownFlat(int amount)
        {
            if (!IsAlive || amount <= 0 || _speed <= 0)
            {
                return 0;
            }

            int previous = _speed;
            long next = (long)_speed - amount;
            _speed = next <= 0 ? 0 : (int)next;
            return previous - _speed;
        }

        /// <summary>施加常驻【固伤提升-X】（仅存活单位生效，叠加至 FlatDamageUpAmount，返回实际增量）。</summary>
        public int ApplyFlatDamageUp(int amount)
        {
            if (!IsAlive || amount <= 0)
            {
                return 0;
            }

            int previous = _flatDamageUpAmount;
            long next = (long)_flatDamageUpAmount + amount;
            _flatDamageUpAmount = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _flatDamageUpAmount - previous;
        }

        /// <summary>施加常驻【固伤降低-X】（仅存活单位生效，叠加至 FlatDamageDownAmount，返回实际增量）。</summary>
        public int ApplyFlatDamageDown(int amount)
        {
            if (!IsAlive || amount <= 0)
            {
                return 0;
            }

            int previous = _flatDamageDownAmount;
            long next = (long)_flatDamageDownAmount + amount;
            _flatDamageDownAmount = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _flatDamageDownAmount - previous;
        }

        /// <summary>
        /// 施加【格挡之力-X】临时格挡率加成（bonusRate 为小数形式，如 0.30 代表 +30% 格挡率）：
        /// 仅存活单位生效，bonusRate &lt;= 0 时安全忽略，有效格挡率读取时钳制在 [0.0, 1.0]。
        /// </summary>
        public void ApplyBlockPower(double bonusRate)
        {
            if (double.IsNaN(bonusRate) || double.IsInfinity(bonusRate))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bonusRate),
                    bonusRate,
                    "BlockPower bonusRate must be a finite number.");
            }

            if (!IsAlive || bonusRate <= 0.0)
            {
                return;
            }

            _blockPowerBonusRate = Math.Min(1.0, _blockPowerBonusRate + bonusRate);
        }

        /// <summary>
        /// 单次受击结算完成后解除【格挡之力】，将 BlockPowerBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        public bool ConsumeBlockPowerOnHit()
        {
            if (_blockPowerBonusRate <= 0.0)
            {
                _blockPowerBonusRate = 0.0;
                return false;
            }

            _blockPowerBonusRate = 0.0;
            return true;
        }

        /// <summary>
        /// 施加常驻【暴击提升-X】：仅存活单位生效，按 percent / 100.0 提升 CritRate 并钳制在 [0.0, 1.0]，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyCritRateBoostPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _critRate;
            double next = Math.Min(1.0, Math.Max(0.0, _critRate + (percent / 100.0)));
            _critRate = next;
            return Math.Max(0.0, _critRate - previous);
        }

        /// <summary>
        /// 施加常驻【暴伤提升-X】：仅存活单位生效，按 percent / 100.0 叠加至 CritDamageBonus，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyCritDamageBoostPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _critDamageBonus;
            double next = Math.Max(0.0, _critDamageBonus + (percent / 100.0));
            _critDamageBonus = next;
            return Math.Max(0.0, _critDamageBonus - previous);
        }

        /// <summary>
        /// 施加单次【暴击蓄力-X】临时暴击率加成（bonusRate 为小数形式，如 0.40 代表 +40% 暴击率）：
        /// 仅存活单位生效，bonusRate &lt;= 0 时安全忽略，单次攻击判定完成后由管线自动解除。
        /// </summary>
        public void ApplyCritCharge(double bonusRate)
        {
            if (double.IsNaN(bonusRate) || double.IsInfinity(bonusRate))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bonusRate),
                    bonusRate,
                    "CritCharge bonusRate must be a finite number.");
            }

            if (!IsAlive || bonusRate <= 0.0)
            {
                return;
            }

            _critChargeBonusRate = Math.Min(1.0, _critChargeBonusRate + bonusRate);
        }

        /// <summary>
        /// 施加单次【暴击蓄力-X】临时暴击率加成（percent 为整数百分比，如 40 代表 +40% 暴击率）：
        /// 仅存活单位生效，percent &lt;= 0 时安全忽略，单次攻击判定完成后由管线自动解除。
        /// </summary>
        public void ApplyCritCharge(int percent)
        {
            if (percent <= 0)
            {
                return;
            }

            ApplyCritCharge(percent / 100.0);
        }

        /// <summary>
        /// 单次攻击判定完成后解除【暴击蓄力】，将 CritChargeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        public bool ConsumeCritChargeOnAttack()
        {
            if (_critChargeBonusRate <= 0.0)
            {
                _critChargeBonusRate = 0.0;
                return false;
            }

            _critChargeBonusRate = 0.0;
            return true;
        }

        /// <summary>
        /// 施加常驻【伤害提升-X】：仅存活单位生效，按 percent / 100.0 叠加至 DamageUpRate，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyDamageUpPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _damageUpRate;
            double next = Math.Max(0.0, _damageUpRate + (percent / 100.0));
            _damageUpRate = next;
            return Math.Max(0.0, _damageUpRate - previous);
        }

        /// <summary>
        /// 设置动态【伤害提升-X】比例（如【齿轮协力】按存活人数实时刷新，仅存活单位生效，传 0 清零）。
        /// </summary>
        public void SetDynamicDamageUpRate(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0.0 || !IsAlive)
            {
                _dynamicDamageUpRate = 0.0;
                return;
            }

            _dynamicDamageUpRate = rate;
        }

        /// <summary>
        /// 施加常驻【格挡强化-X】：仅存活单位生效，按 percent / 100.0 提升 BlockRate 并钳制在 [0.0, 1.0]，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyBlockRateBoostPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _blockRate;
            double next = Math.Min(1.0, Math.Max(0.0, _blockRate + (percent / 100.0)));
            _blockRate = next;
            return Math.Max(0.0, _blockRate - previous);
        }

        /// <summary>
        /// 施加单次【战役激增-X】攻击力倍率加成（bonusRate 为小数形式，如 1.0 代表 +100%）：
        /// 仅存活单位生效，bonusRate &lt;= 0 时安全忽略，单次攻击判定完成后由管线自动解除。
        /// </summary>
        public void ApplyBattleSurge(double bonusRate)
        {
            if (double.IsNaN(bonusRate) || double.IsInfinity(bonusRate))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bonusRate),
                    bonusRate,
                    "BattleSurge bonusRate must be a finite number.");
            }

            if (!IsAlive || bonusRate <= 0.0)
            {
                return;
            }

            _battleSurgeBonusRate += bonusRate;
        }

        /// <summary>
        /// 施加单次【战役激增-X】攻击力倍率加成（percent 为整数百分比，如 100 代表 +100%）。
        /// </summary>
        public void ApplyBattleSurge(int percent)
        {
            if (percent <= 0)
            {
                return;
            }

            ApplyBattleSurge(percent / 100.0);
        }

        /// <summary>
        /// 单次攻击判定完成后解除【战役激增】，将 BattleSurgeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        public bool ConsumeBattleSurgeOnAttack()
        {
            if (_battleSurgeBonusRate <= 0.0)
            {
                _battleSurgeBonusRate = 0.0;
                return false;
            }

            _battleSurgeBonusRate = 0.0;
            return true;
        }

        /// <summary>增加【回合获取】层数（仅存活单位生效），返回实际增加层数。</summary>
        public int AddExtraTurns(int count = 1)
        {
            if (!IsAlive || count <= 0)
            {
                return 0;
            }

            int previous = _extraTurnStacks;
            long next = (long)_extraTurnStacks + count;
            _extraTurnStacks = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _extraTurnStacks - previous;
        }

        /// <summary>消耗 1 层【回合获取】；若当前存活且层数 >= 1 则扣减 1 层并返回 true。</summary>
        public bool ConsumeExtraTurn()
        {
            if (!IsAlive || _extraTurnStacks <= 0)
            {
                return false;
            }

            _extraTurnStacks--;
            return true;
        }

        /// <summary>清空【回合获取】层数。</summary>
        public void ClearExtraTurns()
        {
            _extraTurnStacks = 0;
        }

        /// <summary>施加【插队】标记（不可叠层，仅存活单位生效；若已持有或已阵亡则忽略并返回 false）。</summary>
        public bool ApplyCutIn()
        {
            if (!IsAlive || _hasCutIn)
            {
                return false;
            }

            _hasCutIn = true;
            return true;
        }

        /// <summary>消耗【插队】标记；若当前存活且持有标记则清除并返回 true，否则安全清零并返回 false。</summary>
        public bool ConsumeCutIn()
        {
            if (!_hasCutIn)
            {
                return false;
            }

            _hasCutIn = false;
            return IsAlive;
        }

        /// <summary>显式清除【插队】标记。</summary>
        public void ClearCutIn()
        {
            _hasCutIn = false;
        }

        /// <summary>设置是否具有【boss特性】。</summary>
        public void SetBossTrait(bool hasBossTrait)
        {
            _hasBossTrait = hasBossTrait;
        }

        /// <summary>增加单位常驻附加的【连击-N】次数。</summary>
        public void AddMultiHitBonus(int count)
        {
            if (!IsAlive || count <= 0)
            {
                return;
            }

            long next = (long)_bonusMultiHitCount + count;
            _bonusMultiHitCount = next >= int.MaxValue ? int.MaxValue : (int)next;
        }

        /// <summary>增加单位常驻附加的【群攻-N】份数。</summary>
        public void AddAoeExtraBonus(int count)
        {
            if (!IsAlive || count <= 0)
            {
                return;
            }

            long next = (long)_bonusAoeExtraCount + count;
            _bonusAoeExtraCount = next >= int.MaxValue ? int.MaxValue : (int)next;
        }

        /// <summary>
        /// 施加常驻【破击提升-X】：仅存活单位生效，按 percent / 100.0 提升 PierceRate 并钳制在 [0.0, 1.0]，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyPierceRateBoostPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _pierceRate;
            double next = Math.Min(1.0, Math.Max(0.0, _pierceRate + (percent / 100.0)));
            _pierceRate = next;
            return Math.Max(0.0, _pierceRate - previous);
        }

        /// <summary>
        /// 施加单次【破击蓄力-X】临时破击率加成（bonusRate 为小数形式，如 0.20 代表 +20% 破击率）：
        /// 仅存活单位生效，bonusRate &lt;= 0 时安全忽略，单次攻击判定完成后由管线自动解除。
        /// </summary>
        public void ApplyPierceCharge(double bonusRate)
        {
            if (double.IsNaN(bonusRate) || double.IsInfinity(bonusRate))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bonusRate),
                    bonusRate,
                    "PierceCharge bonusRate must be a finite number.");
            }

            if (!IsAlive || bonusRate <= 0.0)
            {
                return;
            }

            _pierceChargeBonusRate = Math.Min(1.0, _pierceChargeBonusRate + bonusRate);
        }

        /// <summary>
        /// 单次攻击判定完成后解除【破击蓄力】，将 PierceChargeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        public bool ConsumePierceChargeOnAttack()
        {
            if (_pierceChargeBonusRate <= 0.0)
            {
                _pierceChargeBonusRate = 0.0;
                return false;
            }

            _pierceChargeBonusRate = 0.0;
            return true;
        }

        /// <summary>
        /// 施加常驻【受伤降低-X】：仅存活单位生效，按 percent / 100.0 叠加至 DamageTakenDownRate 并钳制在 [0.0, 0.60]（最高 60%），
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyDamageTakenDownPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _damageTakenDownRate;
            double next = Math.Min(0.60, Math.Max(0.0, _damageTakenDownRate + (percent / 100.0)));
            _damageTakenDownRate = next;
            return Math.Max(0.0, _damageTakenDownRate - previous);
        }

        /// <summary>
        /// 施加【受伤提升-X】：仅存活单位生效，按 percent / 100.0 叠加至 DamageTakenUpRate，
        /// 返回实际增加的小数幅度；percent &lt;= 0 或已阵亡时安全返回 0。
        /// </summary>
        public double ApplyDamageTakenUpPercent(int percent)
        {
            if (!IsAlive || percent <= 0)
            {
                return 0.0;
            }

            double previous = _damageTakenUpRate;
            double next = Math.Max(0.0, _damageTakenUpRate + (percent / 100.0));
            _damageTakenUpRate = next;
            return Math.Max(0.0, _damageTakenUpRate - previous);
        }

        /// <summary>设置是否免疫【点数汲取】。</summary>
        public void SetPointDrainImmunity(bool immune)
        {
            _isImmuneToPointDrain = immune;
        }

        /// <summary>设置是否免疫【点数降低】。</summary>
        public void SetPointLossImmunity(bool immune)
        {
            _isImmuneToPointLoss = immune;
        }

        /// <summary>
        /// 复活已阵亡单位并恢复为存活态，HP 钳制在 [1, MaxHp]；
        /// 存活单位调用时不产生任何副作用并返回 0。
        /// </summary>
        public int Revive(int hp)
        {
            if (IsAlive)
            {
                return 0;
            }

            int clampedHp;
            if (hp <= 1)
            {
                clampedHp = 1;
            }
            else if (hp >= _maxHp)
            {
                clampedHp = _maxHp;
            }
            else
            {
                clampedHp = hp;
            }

            int previousHp = _currentHp;
            _currentHp = clampedHp;
            _deathRaised = false;

            HpChanged?.Invoke(this, previousHp, _currentHp);
            Revived?.Invoke(this, _currentHp);
            return _currentHp;
        }

        /// <summary>
        /// 将 CurrentHp 钳制到 [0, MaxHp]，并在必要时同步派发变更与阵亡事件。
        /// </summary>
        public void ClampHp()
        {
            int previousHp = _currentHp;
            ClampHpValue();

            if (_currentHp != previousHp)
            {
                HpChanged?.Invoke(this, previousHp, _currentHp);
            }

            RaiseDeathIfNeeded();
        }

        /// <summary>
        /// 布阵期调整九宫格槽位编号（1–9）；战斗期锁定时抛出 InvalidOperationException。
        /// </summary>
        public void SetSlotIndex(int slotIndex)
        {
            if (_isSlotLocked)
            {
                throw new InvalidOperationException(
                    $"Cannot change slot index while locked (InstanceId={_instanceId}, CurrentSlot={_slotIndex}).");
            }

            ValidateSlotIndex(slotIndex);

            if (_slotIndex == slotIndex)
            {
                return;
            }

            int previousSlot = _slotIndex;
            _slotIndex = slotIndex;
            SlotChanged?.Invoke(this, previousSlot, _slotIndex);
        }

        /// <summary>
        /// 进入战斗时锁定槽位，后续不可再变更站位。
        /// </summary>
        public void LockSlot()
        {
            _isSlotLocked = true;
        }

        /// <summary>
        /// 单位回合开始生命周期入口。
        /// </summary>
        public virtual void OnTurnStart()
        {
            if (!IsAlive)
            {
                return;
            }

            TurnStarted?.Invoke(this);
        }

        /// <summary>
        /// 单位回合结束生命周期入口。
        /// </summary>
        public virtual void OnTurnEnd()
        {
            if (!IsAlive)
            {
                return;
            }

            TurnEnded?.Invoke(this);
        }

        /// <summary>
        /// 增加大招点数（UncapUltimatePoints 为 false 时上限钳制至 MaxUltimatePoints；为 true 时仅防 int 溢出）；
        /// 已阵亡或已达上限时不增加，返回实际增加的点数。
        /// </summary>
        public int GainUltimatePoints(int amount)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amount),
                    amount,
                    "Ultimate points gain amount must be non-negative.");
            }

            if (!IsAlive || amount == 0 || (!_uncapUltimatePoints && _currentUltimatePoints >= _maxUltimatePoints))
            {
                return 0;
            }

            int previous = _currentUltimatePoints;
            long next = (long)_currentUltimatePoints + amount;
            if (_uncapUltimatePoints)
            {
                _currentUltimatePoints = next >= int.MaxValue ? int.MaxValue : (int)next;
            }
            else
            {
                _currentUltimatePoints = next >= _maxUltimatePoints ? _maxUltimatePoints : (int)next;
            }

            int gained = _currentUltimatePoints - previous;
            if (gained != 0)
            {
                UltimatePointsChanged?.Invoke(this, previous, _currentUltimatePoints);
            }

            return gained;
        }

        /// <summary>
        /// 降低大招点数（下限钳制至 0）；已阵亡或当前为 0 时不降低，返回实际降低的点数。
        /// </summary>
        public int LoseUltimatePoints(int amount)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amount),
                    amount,
                    "Ultimate points loss amount must be non-negative.");
            }

            if (!IsAlive || amount == 0 || _currentUltimatePoints <= 0)
            {
                return 0;
            }

            int previous = _currentUltimatePoints;
            long next = (long)_currentUltimatePoints - amount;
            _currentUltimatePoints = next <= 0L ? 0 : (int)next;

            int lost = previous - _currentUltimatePoints;
            if (lost != 0)
            {
                UltimatePointsChanged?.Invoke(this, previous, _currentUltimatePoints);
            }

            return lost;
        }

        /// <summary>
        /// 尝试消耗全部大招点数以释放大招；若单位已阵亡或尚未就绪则返回 false 且不扣点。
        /// </summary>
        public bool TryConsumeUltimatePoints()
        {
            if (!IsAlive || !IsUltimateReady)
            {
                return false;
            }

            int previous = _currentUltimatePoints;
            _currentUltimatePoints = 0;
            UltimatePointsChanged?.Invoke(this, previous, 0);
            return true;
        }

        /// <summary>
        /// 重置大招点数为 0。
        /// </summary>
        public void ResetUltimatePoints()
        {
            if (_currentUltimatePoints == 0)
            {
                return;
            }

            int previous = _currentUltimatePoints;
            _currentUltimatePoints = 0;
            UltimatePointsChanged?.Invoke(this, previous, 0);
        }

        /// <summary>
        /// 为存活单位叠加护盾值并更新当前护盾峰值，返回实际增加的护盾量。
        /// </summary>
        public int GainShield(int amount)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amount),
                    amount,
                    "Shield gain amount must be non-negative.");
            }

            if (!IsAlive || amount == 0)
            {
                return 0;
            }

            int previous = _currentShield;
            long next = (long)_currentShield + amount;
            _currentShield = next >= int.MaxValue ? int.MaxValue : (int)next;
            if (_currentShield > _maxShield)
            {
                _maxShield = _currentShield;
            }

            int gained = _currentShield - previous;
            if (gained != 0)
            {
                ShieldChanged?.Invoke(this, previous, _currentShield);
            }

            return gained;
        }

        /// <summary>
        /// 使用当前护盾吸收即将到来的伤害，返回实际吸收量并实时扣减剩余护盾；破盾归零时同步重置峰值。
        /// </summary>
        public int AbsorbDamageWithShield(int incomingDamage)
        {
            if (incomingDamage < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(incomingDamage),
                    incomingDamage,
                    "Incoming damage for shield absorption must be non-negative.");
            }

            if (!IsAlive || incomingDamage == 0 || _currentShield <= 0)
            {
                return 0;
            }

            int previous = _currentShield;
            int absorbed = Math.Min(incomingDamage, _currentShield);
            _currentShield -= absorbed;
            if (_currentShield == 0)
            {
                _maxShield = 0;
                if (_clearFocusWhenShieldDepleted)
                {
                    _clearFocusWhenShieldDepleted = false;
                    ClearFocus();
                }
            }

            if (absorbed != 0)
            {
                ShieldChanged?.Invoke(this, previous, _currentShield);
            }

            return absorbed;
        }

        /// <summary>
        /// 清空当前护盾值与护盾峰值。
        /// </summary>
        public void ClearShield()
        {
            if (_currentShield == 0 && _maxShield == 0)
            {
                if (_clearFocusWhenShieldDepleted)
                {
                    _clearFocusWhenShieldDepleted = false;
                    ClearFocus();
                }

                return;
            }

            int previous = _currentShield;
            _currentShield = 0;
            _maxShield = 0;
            if (_clearFocusWhenShieldDepleted)
            {
                _clearFocusWhenShieldDepleted = false;
                ClearFocus();
            }

            if (previous != 0)
            {
                ShieldChanged?.Invoke(this, previous, 0);
            }
        }

        /// <summary>
        /// 受控施加元素附着并刷新【元素摆脱-N】完整大回合倒计时：
        /// 1) 传入非法枚举值抛出 ArgumentOutOfRangeException；
        /// 2) 仅水/火/雷/草允许直接附着（T21.1：风/岩/冰与 None 不写入也不覆盖已有附着；如需主动清除请调用 ClearElementAttachment）；
        /// 3) 附着元素发生实际变更时更新 AttachedElement 并触发 ElementAttachmentChanged 事件。
        /// </summary>
        public void ApplyElementAttachment(ElementType element)
        {
            ElementTypeUtility.Validate(element, nameof(element));

            if (!IsAlive)
            {
                return;
            }

            // T44 燃烧解除规则：受到水（Hydro）或冰（Cryo）元素附着时立刻解除【燃烧】
            if (element == ElementType.Hydro || element == ElementType.Cryo)
            {
                ClearBurning();
            }

            if (!ElementTypeUtility.IsDirectlyAttachable(element))
            {
                return;
            }

            ElementType previous = _attachedElement;
            _attachedElement = element;
            _elementClearRemainingTurns = _elementClearMaxTurns;

            if (previous != _attachedElement)
            {
                ElementAttachmentChanged?.Invoke(this, previous, _attachedElement);
            }
        }

        /// <summary>
        /// 显式清空当前单位身上的元素附着状态并归零【元素摆脱】倒计时；若原本非 None 则触发 ElementAttachmentChanged 事件。
        /// </summary>
        public void ClearElementAttachment()
        {
            _elementClearRemainingTurns = 0;
            if (_attachedElement == ElementType.None)
            {
                return;
            }

            ElementType previous = _attachedElement;
            _attachedElement = ElementType.None;
            ElementAttachmentChanged?.Invoke(this, previous, ElementType.None);
        }

        /// <summary>施加【冻结】状态（仅存活单位生效；冻结目标在反应判定中视同附着冰，且下次出手被取消并解除冻结）。</summary>
        public void ApplyFreeze()
        {
            if (!IsAlive || _isFrozen)
            {
                return;
            }

            _isFrozen = true;
            FreezeStateChanged?.Invoke(this, true);
        }

        /// <summary>显式解除【冻结】状态。</summary>
        public void ClearFreeze()
        {
            if (!_isFrozen)
            {
                return;
            }

            _isFrozen = false;
            FreezeStateChanged?.Invoke(this, false);
        }

        /// <summary>施加【燃烧】状态（仅存活单位生效，不可叠加，重复施加保持/刷新）。</summary>
        public void ApplyBurning()
        {
            if (!IsAlive || _isBurning)
            {
                return;
            }

            _isBurning = true;
            BurningStateChanged?.Invoke(this, true);
        }

        /// <summary>显式解除【燃烧】状态。</summary>
        public void ClearBurning()
        {
            if (!_isBurning)
            {
                return;
            }

            _isBurning = false;
            BurningStateChanged?.Invoke(this, false);
        }

        /// <summary>
        /// 单位回合行动开始时检查并消耗【冻结】：
        /// 若当前存活且处于冻结，则解除冻结并返回 true（取消本次出手）；否则返回 false。
        /// </summary>
        public bool ConsumeFreezeOnTurnStart()
        {
            if (!IsAlive || !_isFrozen)
            {
                return false;
            }

            _isFrozen = false;
            FreezeStateChanged?.Invoke(this, false);
            return true;
        }

        /// <summary>
        /// 配置【元素摆脱-N】所需的完整大回合数（至少为 1）；若当前已附着元素，剩余回合数不会超过新的上限。
        /// </summary>
        public void SetElementClearTurns(int turns)
        {
            if (turns <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(turns),
                    turns,
                    "ElementClearMaxTurns must be at least 1.");
            }

            _elementClearMaxTurns = turns;
            if (_attachedElement != ElementType.None && _elementClearRemainingTurns > turns)
            {
                _elementClearRemainingTurns = turns;
            }
        }

        /// <summary>
        /// 施加或刷新超导【受伤提升-50】持续状态（仅存活单位生效；默认 4 个己方小回合）。
        /// </summary>
        public void ApplySuperconductVulnerability(int durationTurns = ElementReactionResolver.SuperconductDurationTurns)
        {
            if (durationTurns < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(durationTurns),
                    durationTurns,
                    "Superconduct duration turns must be non-negative.");
            }

            if (!IsAlive || durationTurns == 0)
            {
                return;
            }

            _superconductVulnerabilityTurns = durationTurns;
        }

        /// <summary>清除超导【受伤提升-50】状态。</summary>
        public void ClearSuperconductVulnerability()
        {
            _superconductVulnerabilityTurns = 0;
        }

        /// <summary>施加感电【电流感应】标记（仅存活单位生效）。</summary>
        public void ApplyElectroChargedMark()
        {
            if (!IsAlive)
            {
                return;
            }

            _hasElectroChargedMark = true;
        }

        /// <summary>清除感电【电流感应】标记。</summary>
        public void ClearElectroChargedMark()
        {
            _hasElectroChargedMark = false;
        }

        /// <summary>施加或刷新绽放【寄生-X】持续状态（仅存活单位生效）。</summary>
        public void ApplyParasite(
            int damagePerTurn,
            int durationTurns,
            string sourceUnitId,
            ElementReactionType sourceReactionType = ElementReactionType.BloomHydro)
        {
            if (damagePerTurn < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(damagePerTurn),
                    damagePerTurn,
                    "Parasite damagePerTurn must be non-negative.");
            }

            if (durationTurns < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(durationTurns),
                    durationTurns,
                    "Parasite durationTurns must be non-negative.");
            }

            ElementReactionTypeUtility.Validate(sourceReactionType, nameof(sourceReactionType));

            if (!IsAlive || damagePerTurn == 0 || durationTurns == 0)
            {
                return;
            }

            _parasiteEffect = new ParasiteEffect(damagePerTurn, durationTurns, sourceUnitId, sourceReactionType);
        }

        /// <summary>清除【寄生-X】状态。</summary>
        public void ClearParasite()
        {
            _parasiteEffect = ParasiteEffect.None;
        }

        /// <summary>
        /// 推进当前单位所属方 1 个己方小回合开始时的元素状态：
        /// 1) 若存在【寄生-X】，记录本次应触发的寄生跳伤与施加者并递减 1 个己方小回合；
        /// 2) 若存在超导【受伤提升-50】，递减 1 个己方小回合；
        /// 注：T21.1 起【元素摆脱】改为完整大回合（Round）结束统一结算，此处不再递减或清除附着元素。
        /// </summary>
        public OwnerSmallTurnTickResult TickOwnerSmallTurnStart()
        {
            if (!IsAlive)
            {
                return default;
            }

            bool parasiteTriggered = false;
            int parasiteDamage = 0;
            string parasiteSourceId = string.Empty;
            ElementReactionType parasiteReactionType = ElementReactionType.None;
            int parasiteRemainingAfterTick = 0;

            if (_parasiteEffect.IsActive)
            {
                parasiteTriggered = true;
                parasiteDamage = _parasiteEffect.DamagePerTurn;
                parasiteSourceId = _parasiteEffect.SourceUnitId;
                parasiteReactionType = _parasiteEffect.SourceReactionType;

                int nextParasiteTurns = _parasiteEffect.RemainingTurns - 1;
                parasiteRemainingAfterTick = Math.Max(0, nextParasiteTurns);
                _parasiteEffect = nextParasiteTurns > 0
                    ? new ParasiteEffect(parasiteDamage, nextParasiteTurns, parasiteSourceId, parasiteReactionType)
                    : ParasiteEffect.None;
            }

            bool superconductExpired = false;
            if (_superconductVulnerabilityTurns > 0)
            {
                _superconductVulnerabilityTurns--;
                if (_superconductVulnerabilityTurns <= 0)
                {
                    _superconductVulnerabilityTurns = 0;
                    superconductExpired = true;
                }
            }

            return new OwnerSmallTurnTickResult(
                elementCleared: false,
                clearedElement: ElementType.None,
                superconductExpired: superconductExpired,
                parasiteTriggered: parasiteTriggered,
                parasiteDamage: parasiteDamage,
                parasiteSourceUnitId: parasiteSourceId,
                parasiteReactionType: parasiteReactionType,
                parasiteRemainingTurnsAfterTick: parasiteRemainingAfterTick);
        }

        /// <summary>
        /// 推进 1 个完整大回合（Round）结束时的【元素摆脱】结算：
        /// 倒计时归零时清空当前附着元素并返回 true（T79：不解除【冻结】，且排除冰元素附着）。
        /// </summary>
        public bool TickFullRoundEnd()
        {
            if (!IsAlive || _attachedElement == ElementType.None || _attachedElement == ElementType.Cryo)
            {
                return false;
            }

            if (_elementClearRemainingTurns > 1)
            {
                _elementClearRemainingTurns--;
                return false;
            }

            ClearElementAttachment();
            return true;
        }

        /// <summary>
        /// 施加【元素转化-X】（仅存活单位生效；重新施加覆盖为新元素并刷新完整大回合数，默认 1；传入 None 等价于解除转化）。
        /// </summary>
        public void ApplyElementConvert(ElementType element, int durationRounds = 1)
        {
            ElementTypeUtility.Validate(element, nameof(element));
            if (durationRounds <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(durationRounds),
                    durationRounds,
                    "ElementConvert durationRounds must be at least 1.");
            }

            if (element == ElementType.None)
            {
                ClearElementConvert();
                return;
            }

            if (!IsAlive)
            {
                return;
            }

            _convertedElement = element;
            _elementConvertRemainingRounds = durationRounds;
        }

        /// <summary>显式解除【元素转化】状态。</summary>
        public void ClearElementConvert()
        {
            _convertedElement = ElementType.None;
            _elementConvertRemainingRounds = 0;
        }

        /// <summary>
        /// 完整大回合结束时独立递减【元素转化】剩余回合数并在归零时解除（不与【元素摆脱】共用计时器）；
        /// 若本次解除转化则返回 true，否则返回 false。
        /// </summary>
        public bool TickElementConvertFullRoundEnd()
        {
            if (!IsAlive || _convertedElement == ElementType.None)
            {
                return false;
            }

            if (_elementConvertRemainingRounds > 1)
            {
                _elementConvertRemainingRounds--;
                return false;
            }

            ClearElementConvert();
            return true;
        }

        /// <summary>叠加 1 层【死亡复生-X】（先进先出队列；restorePercent 需为正整数，仅存活单位生效）。</summary>
        public void AddDeathRevive(int restorePercent)
        {
            if (restorePercent <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(restorePercent),
                    restorePercent,
                    "DeathRevive restorePercent must be positive.");
            }

            if (!IsAlive)
            {
                return;
            }

            _deathRevivePercents.Enqueue(restorePercent);
        }

        /// <summary>清空全部【死亡复生-X】层数与待消费拦截记录。</summary>
        public void ClearDeathRevive()
        {
            _deathRevivePercents.Clear();
            _hasPendingDeathRevive = false;
            _pendingDeathRevivePercent = 0;
            _pendingDeathReviveRestoredHp = 0;
        }

        /// <summary>读取并消费最近一次致死伤害触发的【死亡复生-X】拦截记录。</summary>
        public bool TryConsumePendingDeathRevive(out int restorePercent, out int restoredHp)
        {
            if (!_hasPendingDeathRevive)
            {
                restorePercent = 0;
                restoredHp = 0;
                return false;
            }

            restorePercent = _pendingDeathRevivePercent;
            restoredHp = _pendingDeathReviveRestoredHp;
            _hasPendingDeathRevive = false;
            _pendingDeathRevivePercent = 0;
            _pendingDeathReviveRestoredHp = 0;
            return true;
        }

        /// <summary>清空全部元素附着与元素反应持续状态（附着、转化、冻结、燃烧、超导、电流感应、寄生）。</summary>
        public void ClearAllElementalStatuses()
        {
            ClearElementAttachment();
            ClearElementConvert();
            ClearFreeze();
            ClearBurning();
            _superconductVulnerabilityTurns = 0;
            _hasElectroChargedMark = false;
            _parasiteEffect = ParasiteEffect.None;
        }

        /// <summary>增加【连携储备】叠层（可叠加，仅存活单位生效），返回实际增加层数。</summary>
        public int AddAssistReserve(int stacks = 1)
        {
            if (stacks < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(stacks),
                    stacks,
                    "AssistReserve stacks must be non-negative.");
            }

            if (!IsAlive || stacks == 0)
            {
                return 0;
            }

            int previous = _assistReserveStacks;
            long next = (long)_assistReserveStacks + stacks;
            _assistReserveStacks = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _assistReserveStacks - previous;
        }

        /// <summary>消耗 1 层【连携储备】；若当前存活且层数 >= 1 则扣减 1 层并返回 true。</summary>
        public bool ConsumeAssistReserve()
        {
            if (!IsAlive || _assistReserveStacks <= 0)
            {
                return false;
            }

            _assistReserveStacks--;
            return true;
        }

        /// <summary>清空【连携储备】叠层。</summary>
        public void ClearAssistReserve()
        {
            _assistReserveStacks = 0;
        }

        /// <summary>施加【集中】范围模式（仅存活单位生效；传入 FocusMode.None 等价于 ClearFocus）。</summary>
        public void ApplyFocus(FocusMode mode)
        {
            FocusModeUtility.Validate(mode, nameof(mode));
            if (mode == FocusMode.None)
            {
                ClearFocus();
                return;
            }

            if (!IsAlive)
            {
                return;
            }

            _focusMode = mode;
            _clearFocusWhenShieldDepleted = false;
        }

        /// <summary>
        /// 同阵营唯一施加【集中】：先清除同阵营其他单位的【集中】，再为目标持有者施加指定模式。
        /// </summary>
        public static void ApplyTeamFocus(
            ICharacterBase holder,
            FocusMode mode,
            System.Collections.Generic.IReadOnlyList<ICharacterBase> teamUnits)
        {
            if (holder == null)
            {
                throw new ArgumentNullException(nameof(holder));
            }

            FocusModeUtility.Validate(mode, nameof(mode));
            if (mode == FocusMode.None)
            {
                holder.ClearFocus();
                return;
            }

            if (!holder.IsAlive)
            {
                return;
            }

            if (teamUnits != null)
            {
                for (int i = 0; i < teamUnits.Count; i++)
                {
                    ICharacterBase unit = teamUnits[i];
                    if (unit != null
                        && unit.TeamSide == holder.TeamSide
                        && !StringComparer.Ordinal.Equals(unit.InstanceId, holder.InstanceId)
                        && unit.FocusMode != FocusMode.None)
                    {
                        unit.ClearFocus();
                    }
                }
            }

            holder.ApplyFocus(mode);
        }

        /// <summary>清除【集中】状态。</summary>
        public void ClearFocus()
        {
            _focusMode = FocusMode.None;
            _clearFocusWhenShieldDepleted = false;
        }

        /// <summary>施加【点数储备】（最多 1 层，仅存活单位生效）。</summary>
        public void ApplyPointReserve()
        {
            if (!IsAlive)
            {
                return;
            }

            _hasPointReserve = true;
        }

        /// <summary>清除【点数储备】状态。</summary>
        public void ClearPointReserve()
        {
            _hasPointReserve = false;
        }

        /// <summary>
        /// 单位出手前检查并消耗【点数储备】：
        /// 若当前存活且持有【点数储备】，则清除状态并将大招点数充满至 MaxUltimatePoints 后返回 true。
        /// </summary>
        public bool ConsumePointReserveOnTurnStart()
        {
            if (!IsAlive || !_hasPointReserve)
            {
                return false;
            }

            _hasPointReserve = false;
            int missingPoints = _maxUltimatePoints - _currentUltimatePoints;
            if (missingPoints > 0)
            {
                GainUltimatePoints(missingPoints);
            }

            return true;
        }

        /// <summary>增加【枷锁抵抗】叠层（可叠加，仅存活单位生效），返回实际增加层数。</summary>
        public int AddShackleResist(int stacks = 1)
        {
            if (stacks < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(stacks),
                    stacks,
                    "ShackleResist stacks must be non-negative.");
            }

            if (!IsAlive || stacks == 0)
            {
                return 0;
            }

            int previous = _shackleResistStacks;
            long next = (long)_shackleResistStacks + stacks;
            _shackleResistStacks = next >= int.MaxValue ? int.MaxValue : (int)next;
            return _shackleResistStacks - previous;
        }

        /// <summary>清空【枷锁抵抗】叠层。</summary>
        public void ClearShackleResist()
        {
            _shackleResistStacks = 0;
        }

        /// <summary>
        /// 施加【灵力枷锁】（最多 1 层，仅存活单位生效）：
        /// 若自身存在【枷锁抵抗】>= 1 层，则自动消耗 1 层完全抵抗并返回 false；否则挂载【灵力枷锁】并返回 true。
        /// 注意：与【冻结】不同，【灵力枷锁】在元素反应判定中不视同冰元素底。
        /// </summary>
        public bool ApplySpiritShackle()
        {
            if (!IsAlive)
            {
                return false;
            }

            if (_shackleResistStacks > 0)
            {
                _shackleResistStacks--;
                return false;
            }

            _isSpiritShackled = true;
            return true;
        }

        /// <summary>显式清除【灵力枷锁】状态。</summary>
        public void ClearSpiritShackle()
        {
            _isSpiritShackled = false;
        }

        /// <summary>施加【隐身】状态（仅存活单位生效；阵亡时自动移除）。</summary>
        public void ApplyStealth()
        {
            if (!IsAlive)
            {
                return;
            }

            _isStealthed = true;
        }

        /// <summary>显式清除【隐身】状态。</summary>
        public void ClearStealth()
        {
            _isStealthed = false;
        }

        /// <summary>
        /// 单位回合行动开始时检查并消耗【灵力枷锁】：
        /// 若当前存活且处于【灵力枷锁】，则解除状态并返回 true（取消本次出手）；否则返回 false。
        /// </summary>
        public bool ConsumeSpiritShackleOnTurnStart()
        {
            if (!IsAlive || !_isSpiritShackled)
            {
                return false;
            }

            _isSpiritShackled = false;
            return true;
        }

        /// <summary>清空全部 T23 战斗战术状态（连携储备、集中、点数储备、灵力枷锁、枷锁抵抗、格挡之力、破击蓄力）。</summary>
        public void ClearAllTacticalStatuses()
        {
            _assistReserveStacks = 0;
            _focusMode = FocusMode.None;
            _clearFocusWhenShieldDepleted = false;
            _hasPointReserve = false;
            _isSpiritShackled = false;
            _isStealthed = false;
            _shackleResistStacks = 0;
            _blockPowerBonusRate = 0.0;
            _blockRateDownRate = 0.0;
            _critChargeBonusRate = 0.0;
            _critFatiguePenaltyRate = 0.0;
            _critRateDownRate = 0.0;
            _critDamageDownRate = 0.0;
            _pierceChargeBonusRate = 0.0;
            _pierceFatiguePenaltyRate = 0.0;
            _pierceRateDownRate = 0.0;
            _battleSurgeBonusRate = 0.0;
            _damageDownRate = 0.0;
            _dynamicDamageUpRate = 0.0;
            _healReductionRate = 0.0;
            _extraTurnStacks = 0;
            _hasCutIn = false;
            ClearDeathRevive();
        }

        /// <summary>
        /// 清理所有外部事件订阅，防止战斗结束或销毁后的引用残留。
        /// </summary>
        public virtual void Cleanup()
        {
            HpChanged = null;
            Died = null;
            Revived = null;
            TurnStarted = null;
            TurnEnded = null;
            SlotChanged = null;
            UltimatePointsChanged = null;
            ShieldChanged = null;
            ElementAttachmentChanged = null;
            FreezeStateChanged = null;
            BurningStateChanged = null;
        }

        private void ClampHpValue()
        {
            if (_currentHp < 0)
            {
                _currentHp = 0;
            }
            else if (_currentHp > _maxHp)
            {
                _currentHp = _maxHp;
            }
        }

        private void RaiseDeathIfNeeded()
        {
            if (_currentHp == 0 && !_deathRaised)
            {
                ClearShield();
                ClearAllElementalStatuses();
                ClearAllTacticalStatuses();
                _deathRaised = true;
                Died?.Invoke(this);
            }
        }

        private static int ResolveInitialElementClearTurns(CharacterProfile profile)
        {
            if (profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && profile.PassiveDescription.IndexOf("元素摆脱-", StringComparison.Ordinal) >= 0)
            {
                var parser = new KeywordTextParser(KeywordCatalog.Default);
                if (parser.TryExtractElementClearTurns(profile.PassiveDescription, out int turns) && turns > 0)
                {
                    return turns;
                }
            }

            return ElementReactionResolver.DefaultElementClearTurns;
        }

        private static bool ResolveInitialKeywordImmunity(CharacterProfile profile, string keywordName)
        {
            if (profile == null || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            string text = profile.HasStructuredPassive
                ? profile.PassivePersistentLayer
                : profile.PassiveDescription;
            return CharacterPassiveRuntime.HasImmunityToKeyword(text, keywordName);
        }

        private static int ResolveStat(
            int baseValue,
            int variance,
            int? manualOverride,
            int minValue,
            string paramName,
            IRandomSource randomSource)
        {
            if (manualOverride.HasValue)
            {
                if (manualOverride.Value < minValue)
                {
                    throw new ArgumentOutOfRangeException(
                        paramName,
                        manualOverride.Value,
                        $"{paramName} must be greater than or equal to {minValue}.");
                }

                return manualOverride.Value;
            }

            return Math.Max(minValue, RollStat(baseValue, variance, randomSource));
        }

        private static int RollStat(int baseValue, int variance, IRandomSource randomSource)
        {
            if (randomSource == null || variance <= 0)
            {
                return baseValue;
            }

            return baseValue + randomSource.NextInclusive(-variance, variance);
        }

        private static void ValidateSlotIndex(int slotIndex)
        {
            if (slotIndex < MinSlotIndex || slotIndex > MaxSlotIndex)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(slotIndex),
                    slotIndex,
                    $"SlotIndex must be between {MinSlotIndex} and {MaxSlotIndex}.");
            }
        }

        private static void ValidateProbabilityRate(double value, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > 1.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a finite probability within [0.0, 1.0].");
            }
        }

        private static void ValidateNonNegativeFiniteRate(double value, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a non-negative finite number.");
            }
        }

        private sealed class ThreadSafeDefaultRandomSource : IRandomSource
        {
            private readonly object _sync = new object();
            private readonly SeededRandomSource _inner = new SeededRandomSource(Guid.NewGuid().GetHashCode());

            public int NextInclusive(int min, int max)
            {
                lock (_sync)
                {
                    return _inner.NextInclusive(min, max);
                }
            }
        }
    }
}
