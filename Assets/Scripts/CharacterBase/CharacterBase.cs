using System;
using StarGrid.Core.Character;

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

        private static readonly IRandomSource DefaultRandomSource = new ThreadSafeDefaultRandomSource();

        private readonly string _instanceId;
        private readonly RoleType _roleType;
        private readonly TeamSide _teamSide;
        private readonly CharacterProfile _profile;

        private int _slotIndex;
        private bool _isSlotLocked;

        private int _maxHp;
        private int _currentHp;
        private int _attack;
        private int _defense;
        private int _speed;
        private bool _deathRaised;

        /// <summary>实体唯一实例标识。</summary>
        public string InstanceId => _instanceId;

        /// <summary>职业定位。</summary>
        public RoleType RoleType => _roleType;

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
            CharacterProfile profile = null)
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

            _instanceId = string.IsNullOrWhiteSpace(instanceId)
                ? Guid.NewGuid().ToString("N")
                : instanceId;
            _roleType = roleType;
            _teamSide = teamSide;
            _profile = profile ?? CharacterProfileCatalog.Default.Resolve(_instanceId, _roleType, _teamSide);
            _slotIndex = slotIndex;
            _isSlotLocked = false;

            IRandomSource effectiveRandom = randomSource ?? DefaultRandomSource;
            RoleAttributeTemplate template = RoleAttributeTemplates.Get(roleType);
            _maxHp = ResolveStat(template.BaseMaxHp, template.MaxHpVariance, maxHpOverride, 1, nameof(maxHpOverride), effectiveRandom);
            _attack = ResolveStat(template.BaseAttack, template.AttackVariance, attackOverride, 0, nameof(attackOverride), effectiveRandom);
            _defense = ResolveStat(template.BaseDefense, template.DefenseVariance, defenseOverride, 0, nameof(defenseOverride), effectiveRandom);
            _speed = ResolveStat(template.BaseSpeed, template.SpeedVariance, speedOverride, 0, nameof(speedOverride), effectiveRandom);
            _currentHp = _maxHp;
            _deathRaised = false;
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

            RaiseDeathIfNeeded();
            return appliedDamage;
        }

        /// <summary>
        /// 受控治疗；已阵亡单位不会恢复生命。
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

            int previousHp = _currentHp;
            long nextHp = (long)_currentHp + amount;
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
                _deathRaised = true;
                Died?.Invoke(this);
            }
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
