using System;
using System.Collections.Generic;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Effects
{
    /// <summary>
    /// 核心词条效果唯一 ID 常量（与 KeywordCatalog.Default 保持单一事实源一致）。
    /// </summary>
    public static class KeywordEffectIds
    {
        /// <summary>伤害提升：增加攻击方造成的伤害百分比，支持叠层累加。</summary>
        public const string DamageUp = "kw_dmg_up";

        /// <summary>伤害降低：降低攻击方造成的伤害百分比，支持叠层累加。</summary>
        public const string DamageDown = "kw_dmg_down";

        /// <summary>受伤提升：增加受击方受到的伤害百分比，支持叠层累加。</summary>
        public const string DamageTakenUp = "kw_dmg_taken_up";

        /// <summary>受伤降低：降低受击方受到的伤害百分比，支持叠层累加。</summary>
        public const string DamageTakenDown = "kw_dmg_taken_down";

        /// <summary>暴伤提升：直接叠加在 200% 基础暴击倍率上的暴击伤害加成，支持叠层累加。</summary>
        public const string CritDamageUp = "kw_crit_dmg_up";

        /// <summary>暴伤降低：直接扣除 200% 基础暴击倍率的暴击伤害减益，支持叠层累加。</summary>
        public const string CritDamageDown = "kw_crit_dmg_down";

        /// <summary>格挡强化：常驻提高受击方格挡率，支持叠层累加。</summary>
        public const string BlockRateUp = "kw_block_up";

        /// <summary>格挡削弱：常驻降低受击方格挡率，支持叠层累加。</summary>
        public const string BlockRateDown = "kw_block_down";

        /// <summary>暴击提升：常驻提高攻击方暴击率，支持叠层累加。</summary>
        public const string CritRateUp = "kw_crit_rate_up";

        /// <summary>暴击降低：常驻降低攻击方暴击率，支持叠层累加。</summary>
        public const string CritRateDown = "kw_crit_rate_down";

        /// <summary>破击提升：常驻提高攻击方破击率，支持叠层累加。</summary>
        public const string PierceRateUp = "kw_pierce_rate_up";

        /// <summary>破击降低：常驻降低攻击方破击率，支持叠层累加。</summary>
        public const string PierceRateDown = "kw_pierce_rate_down";

        /// <summary>暴击蓄力（单次）：下次出手前临时提高暴击率，本次出手结束后自动移除。</summary>
        public const string CritCharge = "kw_crit_charge";

        /// <summary>暴击乏力（单次）：下次出手前临时降低暴击率，本次出手结束后自动移除。</summary>
        public const string CritFatigue = "kw_crit_fatigue";

        /// <summary>破击蓄力（单次）：下次出手前临时提高破击率，本次出手结束后自动移除。</summary>
        public const string PierceCharge = "kw_pierce_charge";

        /// <summary>破击乏力（单次）：下次出手前临时降低破击率，本次出手结束后自动移除。</summary>
        public const string PierceFatigue = "kw_pierce_fatigue";

        /// <summary>攻击提升：提高攻击力对应数值，支持叠层累加。</summary>
        public const string AttackUp = "kw_atk_up";

        /// <summary>攻击降低：降低攻击力对应数值，支持叠层累加。</summary>
        public const string AttackDown = "kw_atk_down";

        /// <summary>防御提升：提高防御力对应数值，支持叠层累加。</summary>
        public const string DefenseUp = "kw_def_up";

        /// <summary>防御降低：降低防御力对应数值，支持叠层累加。</summary>
        public const string DefenseDown = "kw_def_down";

        /// <summary>护盾：获得可吸收等量伤害的护盾值，支持叠层累加。</summary>
        public const string Shield = "kw_shield";

        /// <summary>点数获取：获得对应数量的大招点数，受职业上限夹紧，支持叠层累加。</summary>
        public const string PointGain = "kw_point_gain";

        /// <summary>点数降低：使目标降低对应数量的大招点数，下限 0，支持叠层累加。</summary>
        public const string PointLoss = "kw_point_loss";

        /// <summary>点数汲取：汲取目标大招点数转移给自身；目标无点数时自身改为获取折半向下取整的点数。</summary>
        public const string PointDrain = "kw_point_drain";

        /// <summary>主攻职业被动词条 ID。</summary>
        public const string PassiveDps = "kw_passive_dps";

        /// <summary>坦克职业被动词条 ID。</summary>
        public const string PassiveTank = "kw_passive_tank";

        /// <summary>均衡职业被动词条 ID。</summary>
        public const string PassiveBalanced = "kw_passive_balanced";

        /// <summary>速攻职业被动词条 ID。</summary>
        public const string PassiveSpeedster = "kw_passive_speedster";

        /// <summary>元素附着：给当前攻击附着自身局内当前属性（默认原生元素，受【元素转化】影响）。</summary>
        public const string ElementAttach = "kw_element_attach";

        /// <summary>元素转化：将自身局内当前属性临时转化为指定元素（持续 1 个完整大回合）。</summary>
        public const string ElementConvert = "kw_element_convert";

        /// <summary>死亡复生：可叠加多层（FIFO），致死伤害后拦截阵亡并按最大生命值百分比恢复 HP。</summary>
        public const string DeathRevive = "kw_death_revive";

        /// <summary>战役激增（单次）：本次攻击结算时攻击力倍率增加 X%，出手后自动移除。</summary>
        public const string BattleSurge = "kw_battle_surge";

        /// <summary>元素摆脱：附着元素后，经过指定数量的完整大回合自动清除当前元素。</summary>
        public const string ElementClear = "kw_element_clear";

        /// <summary>冻结：冰+水触发的控制状态，取消下次出手并解除冻结；冻结期间视同附着冰。</summary>
        public const string Freeze = "kw_freeze";

        /// <summary>电流感应：感电反应施加的导电标记状态。</summary>
        public const string ElectroCharged = "kw_electro_charged";

        /// <summary>寄生：每个己方小回合开始时受到对应点数的伤害，并使施加者获得等量生命补给。</summary>
        public const string Parasite = "kw_parasite";

        /// <summary>结晶护盾：结晶反应触发后攻击者获得本次伤害 50% 的护盾。</summary>
        public const string CrystalShield = "kw_crystal_shield";

        /// <summary>生命补给：恢复对应固定点数的生命值（不超过最大生命值）。</summary>
        public const string HpSupply = "kw_hp_supply";

        /// <summary>生命恢复：按自身最大生命值的对应百分比恢复生命值（不超过最大生命值）。</summary>
        public const string HpRegen = "kw_hp_regen";

        /// <summary>连携：在当前小回合立即追加攻击 1 次。</summary>
        public const string AssistAttack = "kw_assist_attack";

        /// <summary>连携储备：自己出手后消耗 1 层并立即获得 1 次【连携】。</summary>
        public const string AssistReserve = "kw_assist_reserve";

        /// <summary>连击：本次攻击额外对当前主目标追加攻击 N 次。</summary>
        public const string MultiHit = "kw_multi_hit";

        /// <summary>群攻：除主目标外无放回随机攻击 N 名其他存活敌方，溢出次数改打最前方存活敌方。</summary>
        public const string AoeExtra = "kw_aoe_extra";

        /// <summary>集中：将覆盖范围内队友即将承受的伤害全部转移到持有者身上（同阵营最多 1 个）。</summary>
        public const string FocusRedirect = "kw_focus_redirect";

        /// <summary>点数储备：最多 1 层，出手前消耗并充满大招点数至上限。</summary>
        public const string PointReserve = "kw_point_reserve";

        /// <summary>灵力枷锁：最多 1 层，跳过下次出手并解除，不作为冰底参与元素反应。</summary>
        public const string SpiritShackle = "kw_spirit_shackle";

        /// <summary>枷锁抵抗：可叠加，受【灵力枷锁】施加时消耗 1 层完全抵抗。</summary>
        public const string ShackleResist = "kw_shackle_resist";

        /// <summary>固伤提升：乘区结算后伤害固定增加 X 点，支持叠层累加。</summary>
        public const string FlatDamageUp = "kw_flat_dmg_up";

        /// <summary>固伤降低：乘区结算后伤害固定降低 X 点（最低钳制为 0），支持叠层累加。</summary>
        public const string FlatDamageDown = "kw_flat_dmg_down";

        /// <summary>生命提升：当前生命与生命值上限同时提升 X%。</summary>
        public const string HpBoost = "kw_hp_boost";

        /// <summary>格挡之力：临时提高自身格挡率 X%，受击后立即解除。</summary>
        public const string BlockPower = "kw_block_power";

        /// <summary>隐身：常规索敌退居末位，全员隐身时仍按横排顺位受击，阵亡自动移除。</summary>
        public const string Stealth = "kw_stealth";

        /// <summary>回合获取：大回合末尾额外获取对应数量的小回合，按本轮原有行动顺序轮流出手，阵亡时清零。</summary>
        public const string ExtraTurn = "kw_extra_turn";

        /// <summary>boss特性：开战自动获得【伤害提升-15】【连击-1】【群攻-1】，并可作为具有【boss特性】的角色被技能目标规则锁定。</summary>
        public const string BossTrait = "kw_boss_trait";

        /// <summary>疗愈衰减：使自身受到的【生命补给】【生命恢复】治疗效果降低对应百分比（最高降低 100%）。</summary>
        public const string HealReduction = "kw_heal_reduction";

        /// <summary>燃烧：火+草（可逆向）触发，每个完整小回合扣除最大生命值 5%，受到水或冰元素附着或新的完整大回合开始时解除。</summary>
        public const string Burning = "kw_burning";

        /// <summary>速度提升：仅在战斗开始时生效，提高速度对应数值并参与先手计算，战斗进行中不可动态获得。</summary>
        public const string SpeedUp = "kw_spd_up";

        /// <summary>速度降低：仅在战斗开始时生效，降低速度对应数值并参与先手计算，战斗进行中不可动态获得。</summary>
        public const string SpeedDown = "kw_spd_down";
    }

    /// <summary>
    /// 伤害修饰乘区通道分类。
    /// </summary>
    public enum DamageModifierChannel
    {
        /// <summary>攻击方造成伤害乘区（伤害提升 / 伤害降低）。</summary>
        OutgoingDamage = 0,

        /// <summary>受击方受到伤害乘区（受伤提升 / 受伤降低）。</summary>
        IncomingDamage = 1
    }

    /// <summary>
    /// 只读效果定义元数据（不可变值对象，可与 KeywordCatalog 关联）。
    /// </summary>
    public sealed class EffectDefinition
    {
        private readonly string _effectId;
        private readonly string _keywordId;
        private readonly string _displayName;
        private readonly DamageModifierChannel _channel;
        private readonly bool _isStackable;
        private readonly int _maxStacks;
        private readonly string _description;
        private readonly bool _isOneShot;

        /// <summary>效果全局唯一标识。</summary>
        public string EffectId => _effectId;

        /// <summary>关联词条 ID（与 KeywordCatalog 对齐，非词条效果可为空串）。</summary>
        public string KeywordId => _keywordId;

        /// <summary>可读显示名（用于战报 TriggerTags 与 UI 展示）。</summary>
        public string DisplayName => _displayName;

        /// <summary>所属伤害修饰乘区通道。</summary>
        public DamageModifierChannel Channel => _channel;

        /// <summary>是否支持叠层累加。</summary>
        public bool IsStackable => _isStackable;

        /// <summary>最大叠层上限（0 表示无上限）。</summary>
        public int MaxStacks => _maxStacks;

        /// <summary>效果规则说明。</summary>
        public string Description => _description;

        /// <summary>是否为单次出手效果（出手前注入判定，本次出手结束后自动移除）。</summary>
        public bool IsOneShot => _isOneShot;

        public EffectDefinition(
            string effectId,
            string displayName,
            DamageModifierChannel channel,
            string keywordId = "",
            bool isStackable = true,
            int maxStacks = 0,
            string description = "",
            bool isOneShot = false)
        {
            if (effectId == null)
            {
                throw new ArgumentNullException(nameof(effectId));
            }

            if (string.IsNullOrWhiteSpace(effectId))
            {
                throw new ArgumentException("EffectId cannot be empty or whitespace.", nameof(effectId));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (!Enum.IsDefined(typeof(DamageModifierChannel), channel))
            {
                throw new ArgumentOutOfRangeException(nameof(channel), channel, "Invalid DamageModifierChannel.");
            }

            if (maxStacks < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStacks), maxStacks, "MaxStacks cannot be negative.");
            }

            _effectId = effectId.Trim();
            _keywordId = string.IsNullOrWhiteSpace(keywordId) ? string.Empty : keywordId.Trim();
            _displayName = displayName.Trim();
            _channel = channel;
            _isStackable = isStackable;
            _maxStacks = maxStacks;
            _description = description == null ? string.Empty : description.Trim();
            _isOneShot = isOneShot;
        }

        /// <summary>
        /// 基于 KeywordCatalog 创建 4 个核心乘区词条的只读效果定义表。
        /// </summary>
        public static IReadOnlyDictionary<string, EffectDefinition> CreateCoreDamageDefinitions(KeywordCatalog catalog = null)
        {
            KeywordCatalog source = catalog ?? KeywordCatalog.Default;

            var dict = new Dictionary<string, EffectDefinition>(4, StringComparer.Ordinal)
            {
                {
                    KeywordEffectIds.DamageUp,
                    BuildFromKeyword(source, KeywordEffectIds.DamageUp, "伤害提升", DamageModifierChannel.OutgoingDamage)
                },
                {
                    KeywordEffectIds.DamageDown,
                    BuildFromKeyword(source, KeywordEffectIds.DamageDown, "伤害降低", DamageModifierChannel.OutgoingDamage)
                },
                {
                    KeywordEffectIds.DamageTakenUp,
                    BuildFromKeyword(source, KeywordEffectIds.DamageTakenUp, "受伤提升", DamageModifierChannel.IncomingDamage)
                },
                {
                    KeywordEffectIds.DamageTakenDown,
                    BuildFromKeyword(source, KeywordEffectIds.DamageTakenDown, "受伤降低", DamageModifierChannel.IncomingDamage)
                }
            };

            return dict;
        }

        /// <summary>
        /// 基于 KeywordCatalog 创建全部 27 项战斗效果（4 核心乘区 + 8 常驻效果 + 5 单次效果 + 5 属性与护盾效果 + 3 大招点数效果 + 2 固伤加减效果）的只读效果定义表。
        /// </summary>
        public static IReadOnlyDictionary<string, EffectDefinition> CreateAllEffectDefinitions(KeywordCatalog catalog = null)
        {
            KeywordCatalog source = catalog ?? KeywordCatalog.Default;

            var dict = new Dictionary<string, EffectDefinition>(27, StringComparer.Ordinal)
            {
                { KeywordEffectIds.DamageUp, BuildFromKeyword(source, KeywordEffectIds.DamageUp, "伤害提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.DamageDown, BuildFromKeyword(source, KeywordEffectIds.DamageDown, "伤害降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.DamageTakenUp, BuildFromKeyword(source, KeywordEffectIds.DamageTakenUp, "受伤提升", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.DamageTakenDown, BuildFromKeyword(source, KeywordEffectIds.DamageTakenDown, "受伤降低", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.CritDamageUp, BuildFromKeyword(source, KeywordEffectIds.CritDamageUp, "暴伤提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.CritDamageDown, BuildFromKeyword(source, KeywordEffectIds.CritDamageDown, "暴伤降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.BlockRateUp, BuildFromKeyword(source, KeywordEffectIds.BlockRateUp, "格挡强化", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.BlockRateDown, BuildFromKeyword(source, KeywordEffectIds.BlockRateDown, "格挡削弱", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.CritRateUp, BuildFromKeyword(source, KeywordEffectIds.CritRateUp, "暴击提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.CritRateDown, BuildFromKeyword(source, KeywordEffectIds.CritRateDown, "暴击降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.PierceRateUp, BuildFromKeyword(source, KeywordEffectIds.PierceRateUp, "破击提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.PierceRateDown, BuildFromKeyword(source, KeywordEffectIds.PierceRateDown, "破击降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.CritCharge, BuildFromKeyword(source, KeywordEffectIds.CritCharge, "暴击蓄力", DamageModifierChannel.OutgoingDamage, isOneShot: true) },
                { KeywordEffectIds.CritFatigue, BuildFromKeyword(source, KeywordEffectIds.CritFatigue, "暴击乏力", DamageModifierChannel.OutgoingDamage, isOneShot: true) },
                { KeywordEffectIds.PierceCharge, BuildFromKeyword(source, KeywordEffectIds.PierceCharge, "破击蓄力", DamageModifierChannel.OutgoingDamage, isOneShot: true) },
                { KeywordEffectIds.PierceFatigue, BuildFromKeyword(source, KeywordEffectIds.PierceFatigue, "破击乏力", DamageModifierChannel.OutgoingDamage, isOneShot: true) },
                { KeywordEffectIds.BattleSurge, BuildFromKeyword(source, KeywordEffectIds.BattleSurge, "战役激增", DamageModifierChannel.OutgoingDamage, isOneShot: true) },
                { KeywordEffectIds.AttackUp, BuildFromKeyword(source, KeywordEffectIds.AttackUp, "攻击提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.AttackDown, BuildFromKeyword(source, KeywordEffectIds.AttackDown, "攻击降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.DefenseUp, BuildFromKeyword(source, KeywordEffectIds.DefenseUp, "防御提升", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.DefenseDown, BuildFromKeyword(source, KeywordEffectIds.DefenseDown, "防御降低", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.Shield, BuildFromKeyword(source, KeywordEffectIds.Shield, "护盾", DamageModifierChannel.IncomingDamage) },
                { KeywordEffectIds.PointGain, BuildFromKeyword(source, KeywordEffectIds.PointGain, "点数获取", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.PointLoss, BuildFromKeyword(source, KeywordEffectIds.PointLoss, "点数降低", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.PointDrain, BuildFromKeyword(source, KeywordEffectIds.PointDrain, "点数汲取", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.FlatDamageUp, BuildFromKeyword(source, KeywordEffectIds.FlatDamageUp, "固伤提升", DamageModifierChannel.OutgoingDamage) },
                { KeywordEffectIds.FlatDamageDown, BuildFromKeyword(source, KeywordEffectIds.FlatDamageDown, "固伤降低", DamageModifierChannel.IncomingDamage) }
            };

            return dict;
        }

        private static EffectDefinition BuildFromKeyword(
            KeywordCatalog catalog,
            string keywordId,
            string fallbackDisplayName,
            DamageModifierChannel channel,
            bool isOneShot = false)
        {
            if (catalog != null && catalog.TryGetById(keywordId, out KeywordDefinition kw))
            {
                return new EffectDefinition(
                    effectId: kw.Id,
                    displayName: kw.DisplayName,
                    channel: channel,
                    keywordId: kw.Id,
                    isStackable: kw.IsStackable,
                    maxStacks: 0,
                    description: kw.ShortDescription,
                    isOneShot: isOneShot);
            }

            return new EffectDefinition(
                effectId: keywordId,
                displayName: fallbackDisplayName,
                channel: channel,
                keywordId: keywordId,
                isStackable: true,
                maxStacks: 0,
                description: string.Empty,
                isOneShot: isOneShot);
        }
    }
}
