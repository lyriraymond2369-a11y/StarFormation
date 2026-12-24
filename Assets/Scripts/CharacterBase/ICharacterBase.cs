using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 角色实体对外契约，统一约束身份标识、九宫格站位、属性访问（继承 IAttribute）、
    /// 生命周期入口与状态变更事件；外部系统应优先依赖本接口而非具体实现类。
    /// </summary>
    public interface ICharacterBase : IAttribute
    {
        /// <summary>实体唯一实例标识。</summary>
        string InstanceId { get; }

        /// <summary>职业定位。</summary>
        RoleType RoleType { get; }

        /// <summary>所属阵营。</summary>
        TeamSide TeamSide { get; }

        /// <summary>九宫格槽位编号（1–9，从左到右、从上到下）。</summary>
        int SlotIndex { get; }

        /// <summary>九宫格行索引（0–2）。</summary>
        int Row { get; }

        /// <summary>九宫格列索引（0–2）。</summary>
        int Col { get; }

        /// <summary>站位是否已锁定（战斗期锁定后不可修改 SlotIndex）。</summary>
        bool IsSlotLocked { get; }

        /// <summary>暴击率（小数形式，如 0.25 表示 25%，默认 0）。</summary>
        double CritRate => 0.0;

        /// <summary>防暴率/抗暴击率（小数形式，默认 0）。</summary>
        double CritResist => 0.0;

        /// <summary>格挡率（小数形式，默认 0）。</summary>
        double BlockRate => 0.0;

        /// <summary>破击率（小数形式，默认 0）。</summary>
        double PierceRate => 0.0;

        /// <summary>暴击伤害加成（小数形式，直接加在 200% 基础暴击倍率上，默认 0）。</summary>
        double CritDamageBonus => 0.0;

        /// <summary>当前累计大招点数（运行时状态，默认 0）。</summary>
        int CurrentUltimatePoints => 0;

        /// <summary>大招就绪所需点数上限（主攻 DPS 默认 6，均衡/坦克默认 5，速攻默认 4）。</summary>
        int MaxUltimatePoints => RoleType == RoleType.DPS
            ? 6
            : (RoleType == RoleType.Balanced || RoleType == RoleType.Tank ? 5 : 4);

        /// <summary>大招是否已积满就绪。</summary>
        bool IsUltimateReady => MaxUltimatePoints > 0 && CurrentUltimatePoints >= MaxUltimatePoints;

        /// <summary>当前剩余护盾值（运行时状态，>= 0，默认 0）。</summary>
        int CurrentShield => 0;

        /// <summary>当前护盾峰值/上限（用于按比例显示护盾条；无盾时为 0，默认 0）。</summary>
        int MaxShield => 0;

        /// <summary>增加护盾值（仅存活单位生效），返回实际增加的护盾量。</summary>
        int GainShield(int amount) => 0;

        /// <summary>使用当前护盾吸收即将到来的伤害，返回实际吸收量并扣减剩余护盾。</summary>
        int AbsorbDamageWithShield(int incomingDamage) => 0;

        /// <summary>清空当前护盾值与护盾峰值。</summary>
        void ClearShield() { }

        /// <summary>角色天生元素属性（默认 ElementType.None）。</summary>
        ElementType Element => ElementType.None;

        /// <summary>当前附着在单位身上的实时元素状态（初始为 ElementType.None）。</summary>
        ElementType AttachedElement => ElementType.None;

        /// <summary>
        /// 受控施加元素附着：ElementType.None 不覆盖已有附着（需清空时请调用 ClearElementAttachment）；
        /// T20 仅更新附着状态，暂不触发元素反应。
        /// </summary>
        void ApplyElementAttachment(ElementType element) { }

        /// <summary>清空当前单位身上的元素附着状态。</summary>
        void ClearElementAttachment() { }

        /// <summary>单位元素附着状态发生实际变更时触发：(self, previousElement, currentElement)。</summary>
        event Action<ICharacterBase, ElementType, ElementType> ElementAttachmentChanged
        {
            add { }
            remove { }
        }

        /// <summary>增加大招点数（上限钳制至 MaxUltimatePoints），返回实际增加的点数。</summary>
        int GainUltimatePoints(int amount) => 0;

        /// <summary>降低大招点数（下限钳制至 0），返回实际降低的点数。</summary>
        int LoseUltimatePoints(int amount) => 0;

        /// <summary>尝试消耗全部大招点数以释放大招；若尚未就绪则返回 false 且不扣点。</summary>
        bool TryConsumeUltimatePoints() => false;

        /// <summary>重置大招点数为 0。</summary>
        void ResetUltimatePoints() { }

        /// <summary>HP 实际发生变化时触发：(self, previousHp, currentHp)。</summary>
        event Action<ICharacterBase, int, int> HpChanged;

        /// <summary>HP 从大于 0 降为 0 时触发（单次阵亡仅触发一次；复活后再次阵亡会重新触发）。</summary>
        event Action<ICharacterBase> Died;

        /// <summary>已阵亡单位经由 Revive 恢复为存活态时触发：(self, restoredHp)。</summary>
        event Action<ICharacterBase, int> Revived;

        /// <summary>单位回合开始时触发（阵亡单位不触发）。</summary>
        event Action<ICharacterBase> TurnStarted;

        /// <summary>单位回合结束时触发（阵亡单位不触发）。</summary>
        event Action<ICharacterBase> TurnEnded;

        /// <summary>布阵期槽位变更时触发：(self, previousSlot, currentSlot)。</summary>
        event Action<ICharacterBase, int, int> SlotChanged;

        /// <summary>布阵期调整九宫格槽位编号（1–9）；战斗期锁定时抛出 InvalidOperationException。</summary>
        void SetSlotIndex(int slotIndex);

        /// <summary>进入战斗时锁定槽位，后续不可再变更站位。</summary>
        void LockSlot();

        /// <summary>单位回合开始生命周期入口。</summary>
        void OnTurnStart();

        /// <summary>单位回合结束生命周期入口。</summary>
        void OnTurnEnd();

        /// <summary>清理所有外部事件订阅，防止战斗结束或销毁后的引用残留。</summary>
        void Cleanup();
    }
}
