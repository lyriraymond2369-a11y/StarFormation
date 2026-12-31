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

        /// <summary>高级职业位掩码（可与 RoleType 叠加，默认 None）。</summary>
        AdvancedRoleFlags AdvancedRoleFlags => AdvancedRoleFlags.None;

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

        /// <summary>【暴击蓄力】提供的临时暴击率加成（小数形式，默认 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        double CritChargeBonusRate => 0.0;

        /// <summary>【暴击乏力】提供的临时暴击率削减（小数形式，默认 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        double CritFatiguePenaltyRate => 0.0;

        /// <summary>常驻【暴击降低-X】累计暴击率削减（小数形式，默认 0）。</summary>
        double CritRateDownRate => 0.0;

        /// <summary>防暴率/抗暴击率（小数形式，默认 0）。</summary>
        double CritResist => 0.0;

        /// <summary>格挡率（小数形式，默认 0）。</summary>
        double BlockRate => 0.0;

        /// <summary>【格挡之力】提供的临时格挡率加成（小数形式，默认 0，受击后立即解除，阵亡时清空）。</summary>
        double BlockPowerBonusRate => 0.0;

        /// <summary>常驻【格挡削弱-X】累计格挡率削减（小数形式，默认 0）。</summary>
        double BlockRateDownRate => 0.0;

        /// <summary>当前有效格挡率（基础格挡率 + 格挡之力临时加成 - 格挡削弱，钳制在 [0.0, 1.0]）。</summary>
        double EffectiveBlockRate => Math.Min(1.0, Math.Max(0.0, BlockRate + BlockPowerBonusRate - BlockRateDownRate));

        /// <summary>破击率（小数形式，默认 0）。</summary>
        double PierceRate => 0.0;

        /// <summary>【破击蓄力】提供的临时破击率加成（小数形式，默认 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        double PierceChargeBonusRate => 0.0;

        /// <summary>【破击乏力】提供的临时破击率削减（小数形式，默认 0，本次攻击结束后立即移除，阵亡时清空）。</summary>
        double PierceFatiguePenaltyRate => 0.0;

        /// <summary>常驻【破击降低-X】累计破击率削减（小数形式，默认 0）。</summary>
        double PierceRateDownRate => 0.0;

        /// <summary>暴击伤害加成（小数形式，直接加在 200% 基础暴击倍率上，默认 0）。</summary>
        double CritDamageBonus => 0.0;

        /// <summary>常驻【暴伤降低-X】累计暴击伤害削减（小数形式，默认 0）。</summary>
        double CritDamageDownRate => 0.0;

        /// <summary>常驻【伤害提升-X】与动态伤害提升之和（小数形式，如 0.15 代表造成伤害提升 15%，默认 0）。</summary>
        double DamageUpRate => 0.0;

        /// <summary>常驻【伤害降低-X】累计伤害削减比例（小数形式，如 0.15 代表造成伤害降低 15%，默认 0）。</summary>
        double DamageDownRate => 0.0;

        /// <summary>动态【伤害提升-X】比例（如房间【齿轮协力】按存活敌人数实时计算，阵亡时清零，默认 0）。</summary>
        double DynamicDamageUpRate => 0.0;

        /// <summary>单次【战役激增-X】攻击力倍率加成比例（小数形式，如 1.0 代表 +100% 攻击力倍率，本次攻击后自动移除，默认 0）。</summary>
        double BattleSurgeBonusRate => 0.0;

        /// <summary>常驻【受伤降低-X】减伤比例（小数形式，如 0.20 代表受击伤害降低 20%，默认 0）。</summary>
        double DamageTakenDownRate => 0.0;

        /// <summary>【受伤提升-X】易伤比例（小数形式，如 0.15 代表受到的伤害提升 15%，默认 0）。</summary>
        double DamageTakenUpRate => 0.0;

        /// <summary>【疗愈衰减-X】治疗效果削减比例（小数形式，钳制在 [0.0, 1.0]，如 0.30 代表受到的治疗降低 30%，默认 0）。</summary>
        double HealReductionRate => 0.0;

        /// <summary>常驻【固伤提升-X】固定增加伤害点数（在乘区结算后、护盾吸收前加算，默认 0）。</summary>
        int FlatDamageUpAmount => 0;

        /// <summary>常驻【固伤降低-X】固定降低伤害点数（在乘区结算后、护盾吸收前扣减，最低钳制为 0，默认 0）。</summary>
        int FlatDamageDownAmount => 0;

        /// <summary>是否免疫【点数汲取】（默认 false）。</summary>
        bool IsImmuneToPointDrain => false;

        /// <summary>是否免疫【点数降低】（默认 false）。</summary>
        bool IsImmuneToPointLoss => false;

        /// <summary>当前累计大招点数（运行时状态，默认 0）。</summary>
        int CurrentUltimatePoints => 0;

        /// <summary>大招就绪所需点数上限（主攻 DPS 默认 6，均衡/坦克默认 5，速攻默认 4）。</summary>
        int MaxUltimatePoints => RoleType == RoleType.DPS
            ? 6
            : (RoleType == RoleType.Balanced || RoleType == RoleType.Tank ? 5 : 4);

        /// <summary>大招是否已积满就绪。</summary>
        bool IsUltimateReady => MaxUltimatePoints > 0 && CurrentUltimatePoints >= MaxUltimatePoints;

        /// <summary>是否取消大招点数获取上限（默认 false；为 true 时 GainUltimatePoints 不受 MaxUltimatePoints 截断，仅防 int 溢出）。</summary>
        bool UncapUltimatePoints => false;

        /// <summary>受控方法：启用/关闭大招点数无上限获取（默认空实现）。</summary>
        void SetUncappedUltimatePoints(bool uncapped) { }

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

        /// <summary>【元素转化-X】赋予的临时转化元素（未转化时为 ElementType.None）。</summary>
        ElementType ConvertedElement => ElementType.None;

        /// <summary>【元素转化-X】剩余完整大回合数（未转化时为 0，默认 1）。</summary>
        int ElementConvertRemainingRounds => 0;

        /// <summary>运行时有效元素：存在【元素转化】时优先返回转化元素，否则返回原生元素。</summary>
        ElementType EffectiveElement => ConvertedElement != ElementType.None ? ConvertedElement : Element;

        /// <summary>施加【元素转化-X】（仅存活单位生效；重新施加覆盖为新元素并刷新完整大回合数，默认 1）。</summary>
        void ApplyElementConvert(ElementType element, int durationRounds = 1) { }

        /// <summary>显式解除【元素转化】状态。</summary>
        void ClearElementConvert() { }

        /// <summary>
        /// 完整大回合结束时独立递减【元素转化】剩余回合数并在归零时解除（不与【元素摆脱】共用计时器）；
        /// 若本次解除转化则返回 true，否则返回 false。
        /// </summary>
        bool TickElementConvertFullRoundEnd() => false;

        /// <summary>当前持有的【死亡复生-X】层数（先进先出队列）。</summary>
        int DeathReviveStacks => 0;

        /// <summary>当前是否持有【死亡复生-X】保护层。</summary>
        bool HasDeathRevive => DeathReviveStacks > 0;

        /// <summary>叠加 1 层【死亡复生-X】（restorePercent 需为正整数，如 30 代表恢复至最大生命值 30%）。</summary>
        void AddDeathRevive(int restorePercent) { }

        /// <summary>清空全部【死亡复生-X】层数。</summary>
        void ClearDeathRevive() { }

        /// <summary>
        /// 读取并消费最近一次致死伤害触发的【死亡复生-X】拦截记录（供 BattlePipeline 写入日志/标签与事件）；
        /// 若存在待消费记录则返回 true 并输出触发百分比与恢复后的 HP。
        /// </summary>
        bool TryConsumePendingDeathRevive(out int restorePercent, out int restoredHp)
        {
            restorePercent = 0;
            restoredHp = 0;
            return false;
        }

        /// <summary>当前附着在单位身上的实时元素状态（初始为 ElementType.None，仅水/火/雷/草可直接附着）。</summary>
        ElementType AttachedElement => ElementType.None;

        /// <summary>当前单位是否处于【冻结】状态。</summary>
        bool IsFrozen => false;

        /// <summary>当前单位是否处于【燃烧】状态（火+草可逆向触发，不可叠加）。</summary>
        bool IsBurning => false;

        /// <summary>用于元素反应判定的有效底元素：若处于【冻结】则视同 ElementType.Cryo，否则返回 AttachedElement。</summary>
        ElementType EffectiveAttachedElement => IsFrozen ? ElementType.Cryo : AttachedElement;

        /// <summary>
        /// 受控施加元素附着：仅可直接附着元素（水/火/雷/草）生效；
        /// None 或风/岩/冰不写入也不覆盖已有附着（需清空时请调用 ClearElementAttachment）；
        /// 同时重置【元素摆脱-N】完整大回合倒计时。
        /// </summary>
        void ApplyElementAttachment(ElementType element) { }

        /// <summary>清空当前单位身上的元素附着状态并归零【元素摆脱】倒计时。</summary>
        void ClearElementAttachment() { }

        /// <summary>施加【冻结】状态（仅存活单位生效；下次轮到该单位出手时取消出手并解除冻结）。</summary>
        void ApplyFreeze() { }

        /// <summary>显式解除【冻结】状态。</summary>
        void ClearFreeze() { }

        /// <summary>施加【燃烧】状态（仅存活单位生效，不可叠加，重复施加保持/刷新）。</summary>
        void ApplyBurning() { }

        /// <summary>显式解除【燃烧】状态。</summary>
        void ClearBurning() { }

        /// <summary>
        /// 单位回合行动开始时检查并消耗【冻结】：
        /// 若当前存活且处于冻结，则解除冻结并返回 true（表示本次出手应取消）；否则返回 false。
        /// </summary>
        bool ConsumeFreezeOnTurnStart() => false;

        /// <summary>【元素摆脱-N】配置的完整大回合阈值（默认 1，即每完成 1 个完整大回合清空附着）。</summary>
        int ElementClearMaxTurns => ElementReactionResolver.DefaultElementClearTurns;

        /// <summary>当前附着元素距离【元素摆脱】自动清除的剩余完整大回合数（无附着时为 0）。</summary>
        int ElementClearRemainingTurns => 0;

        /// <summary>超导反应施加的【受伤提升-50】剩余己方小回合数（0 表示未生效）。</summary>
        int SuperconductVulnerabilityTurns => 0;

        /// <summary>当前是否处于超导【受伤提升-50】易伤状态。</summary>
        bool HasSuperconductVulnerability => SuperconductVulnerabilityTurns > 0;

        /// <summary>当前是否拥有感电反应施加的【电流感应】标记。</summary>
        bool HasElectroChargedMark => false;

        /// <summary>当前挂载的【寄生-X】持续状态只读快照。</summary>
        ParasiteEffect ParasiteEffect => ParasiteEffect.None;

        /// <summary>当前是否处于【寄生-X】生效状态。</summary>
        bool HasParasite => ParasiteEffect.IsActive;

        /// <summary>配置当前单位的【元素摆脱-N】完整大回合上限（N &gt;= 1）。</summary>
        void SetElementClearTurns(int turns) { }

        /// <summary>按最大生命值百分比受控治疗（对应【生命恢复-X】，maxHpRatio 为小数比例，如 0.20 代表 MaxHp × 20%）。</summary>
        int HealByMaxHpPercent(double maxHpRatio) => 0;

        /// <summary>
        /// 施加【生命提升-X】：仅存活单位生效，增量 delta = Round(MaxHp * percent / 100.0)，
        /// MaxHp 与 CurrentHp 同步增加 delta 并触发对应事件；percent &lt;= 0 或单位已阵亡时安全返回 0。
        /// </summary>
        int ApplyHpBoostPercent(int percent) => 0;

        /// <summary>施加常驻【攻击提升-X】（仅存活单位生效，直接提升 Attack 固定点数，返回实际增量）。</summary>
        int ApplyAttackUpFlat(int amount) => 0;

        /// <summary>施加常驻【攻击降低-X】（仅存活单位生效，直接降低 Attack 固定点数，最低降至 0，返回实际降幅）。</summary>
        int ApplyAttackDownFlat(int amount) => 0;

        /// <summary>施加常驻【防御提升-X】（仅存活单位生效，直接提升 Defense 固定点数，返回实际增量）。</summary>
        int ApplyDefenseUpFlat(int amount) => 0;

        /// <summary>施加常驻【防御降低-X】（仅存活单位生效，直接降低 Defense 固定点数，最低降至 0，返回实际降幅）。</summary>
        int ApplyDefenseDownFlat(int amount) => 0;

        /// <summary>施加开战【速度提升-X】（仅存活单位且仅限战斗开始阶段生效，直接提升 Speed 固定点数，返回实际增量）。</summary>
        int ApplySpeedUpFlat(int amount) => 0;

        /// <summary>施加开战【速度降低-X】（仅存活单位且仅限战斗开始阶段生效，直接降低 Speed 固定点数，最低降至 0，返回实际降幅）。</summary>
        int ApplySpeedDownFlat(int amount) => 0;

        /// <summary>施加常驻【固伤提升-X】（仅存活单位生效，叠加至 FlatDamageUpAmount，返回实际增量）。</summary>
        int ApplyFlatDamageUp(int amount) => 0;

        /// <summary>施加常驻【固伤降低-X】（仅存活单位生效，叠加至 FlatDamageDownAmount，返回实际增量）。</summary>
        int ApplyFlatDamageDown(int amount) => 0;

        /// <summary>
        /// 施加【格挡之力-X】临时格挡率加成（bonusRate 为小数形式，如 0.30 代表 +30% 格挡率；仅存活单位生效）。
        /// </summary>
        void ApplyBlockPower(double bonusRate) { }

        /// <summary>
        /// 单次受击结算完成后解除【格挡之力】，将 BlockPowerBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        bool ConsumeBlockPowerOnHit() => false;

        /// <summary>
        /// 施加常驻【暴击提升-X】（仅存活单位生效，按 percent / 100.0 提升 CritRate 并钳制在 [0.0, 1.0]），返回实际增加的小数幅度。
        /// </summary>
        double ApplyCritRateBoostPercent(int percent) => 0.0;

        /// <summary>
        /// 施加常驻【暴伤提升-X】（仅存活单位生效，按 percent / 100.0 叠加至 CritDamageBonus），返回实际增加的小数幅度。
        /// </summary>
        double ApplyCritDamageBoostPercent(int percent) => 0.0;

        /// <summary>
        /// 施加单次【暴击蓄力-X】临时暴击率加成（bonusRate 为小数形式，如 0.40 代表 +40% 暴击率；仅存活单位生效）。
        /// </summary>
        void ApplyCritCharge(double bonusRate) { }

        /// <summary>
        /// 施加单次【暴击蓄力-X】临时暴击率加成（percent 为整数百分比，如 40 代表 +40% 暴击率；仅存活单位生效）。
        /// </summary>
        void ApplyCritCharge(int percent) => ApplyCritCharge(percent / 100.0);

        /// <summary>
        /// 单次攻击判定完成后解除【暴击蓄力】，将 CritChargeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        bool ConsumeCritChargeOnAttack() => false;

        /// <summary>
        /// 施加常驻【伤害提升-X】（仅存活单位生效，按 percent / 100.0 叠加至 DamageUpRate），返回实际增加的小数幅度。
        /// </summary>
        double ApplyDamageUpPercent(int percent) => 0.0;

        /// <summary>
        /// 设置动态【伤害提升-X】比例（如【齿轮协力】按存活人数实时刷新，仅存活单位生效，传 0 清零）。
        /// </summary>
        void SetDynamicDamageUpRate(double rate) { }

        /// <summary>
        /// 施加常驻【格挡强化-X】（仅存活单位生效，按 percent / 100.0 提升 BlockRate 并钳制在 [0.0, 1.0]），返回实际增加的小数幅度。
        /// </summary>
        double ApplyBlockRateBoostPercent(int percent) => 0.0;

        /// <summary>
        /// 施加单次【战役激增-X】攻击力倍率加成（bonusRate 为小数形式，如 1.0 代表 +100%；仅存活单位生效，本次攻击后自动移除）。
        /// </summary>
        void ApplyBattleSurge(double bonusRate) { }

        /// <summary>
        /// 施加单次【战役激增-X】攻击力倍率加成（percent 为整数百分比，如 100 代表 +100%；仅存活单位生效）。
        /// </summary>
        void ApplyBattleSurge(int percent) => ApplyBattleSurge(percent / 100.0);

        /// <summary>
        /// 单次攻击判定完成后解除【战役激增】，将 BattleSurgeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        bool ConsumeBattleSurgeOnAttack() => false;

        /// <summary>大回合末尾可额外执行的小回合数（【回合获取-X】，可叠加，阵亡时清零）。</summary>
        int ExtraTurnStacks => 0;

        /// <summary>增加【回合获取】层数（仅存活单位生效），返回实际增加层数。</summary>
        int AddExtraTurns(int count = 1) => 0;

        /// <summary>消耗 1 层【回合获取】；若当前存活且层数 >= 1 则扣减 1 层并返回 true。</summary>
        bool ConsumeExtraTurn() => false;

        /// <summary>清空【回合获取】层数。</summary>
        void ClearExtraTurns() { }

        /// <summary>当前是否持有【插队】标记（不可叠层，单单位上限 1 层；触发后立即消耗，阵亡时清零）。</summary>
        bool HasCutIn => false;

        /// <summary>当前持有的【插队】层数（不可叠层，上限 1：0 表示未持有，1 表示已持有）。</summary>
        int CutInStacks => HasCutIn ? 1 : 0;

        /// <summary>施加【插队】标记（不可叠层，仅存活单位生效；已持有或已阵亡时忽略并返回 false）。</summary>
        bool ApplyCutIn() => false;

        /// <summary>消耗【插队】标记；若当前存活且持有标记则清除并返回 true，否则安全清零并返回 false。</summary>
        bool ConsumeCutIn() => false;

        /// <summary>显式清除【插队】标记。</summary>
        void ClearCutIn() { }

        /// <summary>是否具有【boss特性】（可被 AllyWithBossTrait 目标规则锁定，开战获得伤害提升-15/连击-1/群攻-1）。</summary>
        bool HasBossTrait => false;

        /// <summary>设置是否具有【boss特性】。</summary>
        void SetBossTrait(bool hasBossTrait) { }

        /// <summary>单位常驻附加的【连击-N】次数（如【boss特性】赋予的连击-1）。</summary>
        int BonusMultiHitCount => 0;

        /// <summary>增加单位常驻附加的【连击-N】次数。</summary>
        void AddMultiHitBonus(int count) { }

        /// <summary>单位常驻附加的【群攻-N】份数（如【boss特性】赋予的群攻-1）。</summary>
        int BonusAoeExtraCount => 0;

        /// <summary>增加单位常驻附加的【群攻-N】份数。</summary>
        void AddAoeExtraBonus(int count) { }

        /// <summary>
        /// 施加常驻【破击提升-X】（仅存活单位生效，按 percent / 100.0 提升 PierceRate 并钳制在 [0.0, 1.0]），返回实际增加的小数幅度。
        /// </summary>
        double ApplyPierceRateBoostPercent(int percent) => 0.0;

        /// <summary>
        /// 施加单次【破击蓄力-X】临时破击率加成（bonusRate 为小数形式，如 0.20 代表 +20% 破击率；仅存活单位生效）。
        /// </summary>
        void ApplyPierceCharge(double bonusRate) { }

        /// <summary>
        /// 单次攻击判定完成后解除【破击蓄力】，将 PierceChargeBonusRate 归零；
        /// 若原本存在临时加成则返回 true，否则返回 false。
        /// </summary>
        bool ConsumePierceChargeOnAttack() => false;

        /// <summary>
        /// 施加常驻【受伤降低-X】（仅存活单位生效，按 percent / 100.0 叠加至 DamageTakenDownRate 并钳制在 [0.0, 0.60]），返回实际增加的小数幅度。
        /// </summary>
        double ApplyDamageTakenDownPercent(int percent) => 0.0;

        /// <summary>
        /// 施加【受伤提升-X】（仅存活单位生效，按 percent / 100.0 叠加至 DamageTakenUpRate），返回实际增加的小数幅度。
        /// </summary>
        double ApplyDamageTakenUpPercent(int percent) => 0.0;

        /// <summary>
        /// 施加【疗愈衰减-X】（仅存活单位生效，按 percent / 100.0 叠加至 HealReductionRate 并钳制在 [0.0, 1.0]），返回实际增加的小数幅度。
        /// </summary>
        double ApplyHealReductionPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【疗愈衰减-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveHealReductionPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【受伤提升-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveDamageTakenUpPercent(int percent) => 0.0;

        /// <summary>施加常驻【伤害降低-X】（仅存活单位生效，按 percent / 100.0 叠加至 DamageDownRate），返回实际增加的小数幅度。</summary>
        double ApplyDamageDownPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【伤害降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveDamageDownPercent(int percent) => 0.0;

        /// <summary>施加常驻【暴击降低-X】（仅存活单位生效，按 percent / 100.0 叠加至 CritRateDownRate），返回实际增加的小数幅度。</summary>
        double ApplyCritRateDownPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【暴击降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveCritRateDownPercent(int percent) => 0.0;

        /// <summary>施加常驻【暴伤降低-X】（仅存活单位生效，按 percent / 100.0 叠加至 CritDamageDownRate），返回实际增加的小数幅度。</summary>
        double ApplyCritDamageDownPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【暴伤降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveCritDamageDownPercent(int percent) => 0.0;

        /// <summary>施加【暴击乏力-X】临时暴击率削减（percent 为整数百分比，仅存活单位生效）。</summary>
        void ApplyCritFatigue(int percent) { }

        /// <summary>解除或削减【暴击乏力-X】（传入 <= 0 时全部清空），返回实际移除的小数幅度。</summary>
        double RemoveCritFatigue(int percent = 0) => 0.0;

        /// <summary>施加常驻【破击降低-X】（仅存活单位生效，按 percent / 100.0 叠加至 PierceRateDownRate），返回实际增加的小数幅度。</summary>
        double ApplyPierceRateDownPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【破击降低-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemovePierceRateDownPercent(int percent) => 0.0;

        /// <summary>施加【破击乏力-X】临时破击率削减（percent 为整数百分比，仅存活单位生效）。</summary>
        void ApplyPierceFatigue(int percent) { }

        /// <summary>解除或削减【破击乏力-X】（传入 <= 0 时全部清空），返回实际移除的小数幅度。</summary>
        double RemovePierceFatigue(int percent = 0) => 0.0;

        /// <summary>施加常驻【格挡削弱-X】（仅存活单位生效，按 percent / 100.0 叠加至 BlockRateDownRate），返回实际增加的小数幅度。</summary>
        double ApplyBlockRateDownPercent(int percent) => 0.0;

        /// <summary>移除指定幅度的【格挡削弱-X】（最低降至 0），返回实际移除的小数幅度。</summary>
        double RemoveBlockRateDownPercent(int percent) => 0.0;

        /// <summary>设置是否免疫【点数汲取】。</summary>
        void SetPointDrainImmunity(bool immune) { }

        /// <summary>设置是否免疫【点数降低】。</summary>
        void SetPointLossImmunity(bool immune) { }

        /// <summary>施加或刷新超导【受伤提升-50】持续状态（默认 4 个己方小回合）。</summary>
        void ApplySuperconductVulnerability(int durationTurns = ElementReactionResolver.SuperconductDurationTurns) { }

        /// <summary>清除超导【受伤提升-50】状态。</summary>
        void ClearSuperconductVulnerability() { }

        /// <summary>施加感电【电流感应】标记（仅存活单位生效）。</summary>
        void ApplyElectroChargedMark() { }

        /// <summary>清除感电【电流感应】标记。</summary>
        void ClearElectroChargedMark() { }

        /// <summary>施加或刷新绽放【寄生-X】状态（仅存活单位生效）。</summary>
        void ApplyParasite(
            int damagePerTurn,
            int durationTurns,
            string sourceUnitId,
            ElementReactionType sourceReactionType = ElementReactionType.BloomHydro) { }

        /// <summary>清除【寄生-X】状态。</summary>
        void ClearParasite() { }

        /// <summary>
        /// 推进当前单位所属方 1 个己方小回合开始的状态结算：
        /// 触发【寄生-X】跳伤判定并倒计时，同时推进超导【受伤提升-50】剩余回合数（不再在此处推进【元素摆脱】）。
        /// </summary>
        OwnerSmallTurnTickResult TickOwnerSmallTurnStart() => default;

        /// <summary>
        /// 推进 1 个完整大回合（Round）结束时的【元素摆脱】结算：
        /// 倒计时归零时清空当前附着元素并返回 true（T79：不解除【冻结】，且排除冰元素附着）。
        /// </summary>
        bool TickFullRoundEnd()
        {
            if (AttachedElement != ElementType.None && AttachedElement != ElementType.Cryo)
            {
                ClearElementAttachment();
                return true;
            }

            return false;
        }

        /// <summary>清空全部元素附着与元素反应持续状态（附着、冻结、超导、电流感应、寄生）。</summary>
        void ClearAllElementalStatuses() { }

        /// <summary>当前【连携储备】叠层数（可叠加，出手后消耗 1 层立即触发 1 次【连携】）。</summary>
        int AssistReserveStacks => 0;

        /// <summary>当前【集中】伤害转移范围模式（同阵营同时最多 1 名单位持有，阵亡自动清除）。</summary>
        FocusMode FocusMode => FocusMode.None;

        /// <summary>当前是否持有【集中】状态。</summary>
        bool HasFocus => FocusMode != FocusMode.None;

        /// <summary>护盾值归零时是否自动取消【集中】状态（默认 false）。</summary>
        bool ClearFocusWhenShieldDepleted => false;

        /// <summary>受控方法：设置护盾归零时是否自动取消【集中】状态（默认空实现）。</summary>
        void SetFocusClearsOnShieldDepleted(bool enabled) { }

        /// <summary>当前是否持有【点数储备】（最多 1 层，出手前消耗并充满大招点数至 MaxUltimatePoints）。</summary>
        bool HasPointReserve => false;

        /// <summary>当前是否处于【灵力枷锁】状态（最多 1 层，跳过下次出手并解除，不作为冰底参与元素反应）。</summary>
        bool IsSpiritShackled => false;

        /// <summary>当前是否处于【隐身】状态（常规索敌退居末位，全员隐身时仍按横排顺位受击，阵亡自动移除）。</summary>
        bool IsStealthed => false;

        /// <summary>当前【枷锁抵抗】叠层数（可叠加，受【灵力枷锁】施加时消耗 1 层完全抵抗）。</summary>
        int ShackleResistStacks => 0;

        /// <summary>增加【连携储备】叠层（仅存活单位生效），返回实际增加层数。</summary>
        int AddAssistReserve(int stacks = 1) => 0;

        /// <summary>消耗 1 层【连携储备】；若当前存活且层数 >= 1 则扣减 1 层并返回 true。</summary>
        bool ConsumeAssistReserve() => false;

        /// <summary>清空【连携储备】叠层。</summary>
        void ClearAssistReserve() { }

        /// <summary>施加【集中】范围模式（仅存活单位生效；传入 FocusMode.None 等价于 ClearFocus）。</summary>
        void ApplyFocus(FocusMode mode) { }

        /// <summary>清除【集中】状态。</summary>
        void ClearFocus() { }

        /// <summary>施加【点数储备】（最多 1 层，仅存活单位生效）。</summary>
        void ApplyPointReserve() { }

        /// <summary>清除【点数储备】状态。</summary>
        void ClearPointReserve() { }

        /// <summary>
        /// 单位出手前检查并消耗【点数储备】：
        /// 若当前存活且持有【点数储备】，则清除状态并将大招点数充满至 MaxUltimatePoints 后返回 true。
        /// </summary>
        bool ConsumePointReserveOnTurnStart() => false;

        /// <summary>增加【枷锁抵抗】叠层（仅存活单位生效），返回实际增加层数。</summary>
        int AddShackleResist(int stacks = 1) => 0;

        /// <summary>清空【枷锁抵抗】叠层。</summary>
        void ClearShackleResist() { }

        /// <summary>
        /// 施加【灵力枷锁】（最多 1 层，仅存活单位生效）：
        /// 若自身存在【枷锁抵抗】>= 1 层，则自动消耗 1 层完全抵抗并返回 false；否则挂载【灵力枷锁】并返回 true。
        /// </summary>
        bool ApplySpiritShackle() => false;

        /// <summary>显式清除【灵力枷锁】状态。</summary>
        void ClearSpiritShackle() { }

        /// <summary>施加【隐身】状态（仅存活单位生效；阵亡时自动移除）。</summary>
        void ApplyStealth() { }

        /// <summary>显式清除【隐身】状态。</summary>
        void ClearStealth() { }

        /// <summary>
        /// 单位回合行动开始时检查并消耗【灵力枷锁】：
        /// 若当前存活且处于【灵力枷锁】，则解除状态并返回 true（取消本次出手）；否则返回 false。
        /// </summary>
        bool ConsumeSpiritShackleOnTurnStart() => false;

        /// <summary>清空全部 T23 战斗战术状态（连携储备、集中、点数储备、灵力枷锁、枷锁抵抗）。</summary>
        void ClearAllTacticalStatuses() { }

        /// <summary>单位元素附着状态发生实际变更时触发：(self, previousElement, currentElement)。</summary>
        event Action<ICharacterBase, ElementType, ElementType> ElementAttachmentChanged
        {
            add { }
            remove { }
        }

        /// <summary>单位冻结状态发生实际变更时触发：(self, isFrozen)。</summary>
        event Action<ICharacterBase, bool> FreezeStateChanged
        {
            add { }
            remove { }
        }

        /// <summary>单位燃烧状态发生实际变更时触发：(self, isBurning)。</summary>
        event Action<ICharacterBase, bool> BurningStateChanged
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
