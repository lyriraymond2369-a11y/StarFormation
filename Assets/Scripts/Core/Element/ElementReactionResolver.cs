using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 纯 C# 元素反应方向性解析器与核心规则常量（sealed，零 UnityEngine 依赖）：
    /// 约定 X + Y 表示「攻击携带 X 元素」命中「目标已附着（或冻结视同冰）Y 元素」：
    /// - 可逆向：蒸发（水/火）、融化（火/冰，T82 支持冰打火逆向）、超导（冰/雷）、超载（火/雷）、感电（水/雷）、绽放（草/水，草/雷）、燃烧（火/草）；
    /// - 不可逆向：冻结（仅冰+水）、扩散（仅风+水/火/雷/冰）、结晶（仅岩+水/火/雷/冰）；
    /// - 风+草 / 岩+草 / 岩+风 / 风+岩 / 同元素 / 任一方为 None：不触发反应（返回 None）。
    /// </summary>
    public sealed class ElementReactionResolver
    {
        /// <summary>全局默认【元素摆脱-1】持续完整大回合数（T21.1：每个完整大回合结束时统一清空所有存活单位的元素附着）。</summary>
        public const int DefaultElementClearTurns = 1;

        /// <summary>蒸发伤害提升百分比（【伤害提升-50】）。</summary>
        public const double VaporizeDamageUpPercent = 0.50;

        /// <summary>融化伤害提升百分比（【伤害提升-100】）。</summary>
        public const double MeltDamageUpPercent = 1.00;

        /// <summary>超导施加的【受伤提升-50】百分比。</summary>
        public const double SuperconductDamageTakenUpPercent = 0.50;

        /// <summary>超导【受伤提升-50】持续己方小回合数。</summary>
        public const int SuperconductDurationTurns = 4;

        /// <summary>超载二次火伤溅射比例（本次伤害 50%）。</summary>
        public const double OverloadSplashDamageRatio = 0.50;

        /// <summary>感电传导伤害比例——带有【电流感应】的目标（本次伤害 100%）。</summary>
        public const double ElectroChargedChainDamageRatio = 1.00;

        /// <summary>T82 感电传导伤害比例——带有水附着或雷附着（无【电流感应】）的目标（本次伤害 50%）。</summary>
        public const double ElectroChargedAttachedDamageRatio = 0.50;

        /// <summary>水绽放【寄生-20】每己方小回合固定伤害。</summary>
        public const int BloomHydroParasiteDamage = 20;

        /// <summary>水绽放【寄生-20】持续己方小回合数。</summary>
        public const int BloomHydroDurationTurns = 3;

        /// <summary>水绽放同步【生命补给-20】固定治疗量。</summary>
        public const int BloomHydroHealAmount = 20;

        /// <summary>雷绽放【寄生-30】每己方小回合固定伤害。</summary>
        public const int BloomElectroParasiteDamage = 30;

        /// <summary>雷绽放【寄生-30】持续己方小回合数。</summary>
        public const int BloomElectroDurationTurns = 2;

        /// <summary>雷绽放同步【生命补给-30】固定治疗量。</summary>
        public const int BloomElectroHealAmount = 30;

        /// <summary>扩散周围目标溅射比例（本次伤害 50%）。</summary>
        public const double SwirlSplashDamageRatio = 0.50;

        /// <summary>结晶攻击者获取护盾比例（T82：本次伤害 100%）。</summary>
        public const double CrystallizeShieldRatio = 1.00;

        /// <summary>燃烧每完整小回合扣除最大生命值百分比（5%）。</summary>
        public const int BurningMaxHpPercent = 5;

        /// <summary>燃烧每完整小回合扣除最大生命值比例（0.05）。</summary>
        public const double BurningDamageMaxHpRatio = 0.05;

        private static readonly ElementReactionResolver DefaultInstance = new ElementReactionResolver();

        /// <summary>默认无状态解析器单例。</summary>
        public static ElementReactionResolver Default => DefaultInstance;

        /// <summary>
        /// 严格按 T21 第 3 节方向性表解析「攻击元素 attackElement 命中 目标已附着元素 targetElement」的反应结果。
        /// </summary>
        public static ElementReactionType ResolveReaction(ElementType attackElement, ElementType targetElement)
        {
            ElementTypeUtility.Validate(attackElement, nameof(attackElement));
            ElementTypeUtility.Validate(targetElement, nameof(targetElement));

            if (attackElement == ElementType.None
                || targetElement == ElementType.None
                || attackElement == targetElement)
            {
                return ElementReactionType.None;
            }

            // 1) 蒸发：水+火 / 火+水（可逆向）
            if ((attackElement == ElementType.Hydro && targetElement == ElementType.Pyro)
                || (attackElement == ElementType.Pyro && targetElement == ElementType.Hydro))
            {
                return ElementReactionType.Vaporize;
            }

            // 2) 融化：火+冰 / 冰+火（T82 支持逆向触发）
            if ((attackElement == ElementType.Pyro && targetElement == ElementType.Cryo)
                || (attackElement == ElementType.Cryo && targetElement == ElementType.Pyro))
            {
                return ElementReactionType.Melt;
            }

            // 3) 超导：冰+雷 / 雷+冰（可逆向）
            if ((attackElement == ElementType.Cryo && targetElement == ElementType.Electro)
                || (attackElement == ElementType.Electro && targetElement == ElementType.Cryo))
            {
                return ElementReactionType.Superconduct;
            }

            // 4) 超载：火+雷 / 雷+火（可逆向）
            if ((attackElement == ElementType.Pyro && targetElement == ElementType.Electro)
                || (attackElement == ElementType.Electro && targetElement == ElementType.Pyro))
            {
                return ElementReactionType.Overload;
            }

            // 5) 感电：水+雷 / 雷+水（可逆向）
            if ((attackElement == ElementType.Hydro && targetElement == ElementType.Electro)
                || (attackElement == ElementType.Electro && targetElement == ElementType.Hydro))
            {
                return ElementReactionType.ElectroCharged;
            }

            // 6) 绽放（水）：草+水 / 水+草（可逆向）
            if ((attackElement == ElementType.Dendro && targetElement == ElementType.Hydro)
                || (attackElement == ElementType.Hydro && targetElement == ElementType.Dendro))
            {
                return ElementReactionType.BloomHydro;
            }

            // 7) 绽放（雷）：草+雷 / 雷+草（可逆向）
            if ((attackElement == ElementType.Dendro && targetElement == ElementType.Electro)
                || (attackElement == ElementType.Electro && targetElement == ElementType.Dendro))
            {
                return ElementReactionType.BloomElectro;
            }

            // 8) 冻结：仅 冰+水（不可逆向；水+冰 返回 None）
            if (attackElement == ElementType.Cryo && targetElement == ElementType.Hydro)
            {
                return ElementReactionType.Freeze;
            }

            // 9) 扩散：仅 风+X（X 为水/火/雷/冰，不含草；不可逆向，且风+岩 / 岩+风不触发反应）
            if (attackElement == ElementType.Anemo && IsSwirlOrCrystallizeTarget(targetElement))
            {
                return ElementReactionType.Swirl;
            }

            // 10) 结晶：仅 岩+X（X 为水/火/雷/冰，不含草；不可逆向，且岩+风 / 风+岩不触发反应）
            if (attackElement == ElementType.Geo && IsSwirlOrCrystallizeTarget(targetElement))
            {
                return ElementReactionType.Crystallize;
            }

            // 11) 燃烧：火+草 / 草+火（可逆向）
            if ((attackElement == ElementType.Pyro && targetElement == ElementType.Dendro)
                || (attackElement == ElementType.Dendro && targetElement == ElementType.Pyro))
            {
                return ElementReactionType.Burning;
            }

            return ElementReactionType.None;
        }

        /// <summary>返回增幅反应（蒸发/融化）向本次攻击注入的【伤害提升】小数倍率；非增幅反应返回 0。</summary>
        public static double GetAmplifyingDamageUpPercent(ElementReactionType reaction)
        {
            switch (reaction)
            {
                case ElementReactionType.Vaporize:
                    return VaporizeDamageUpPercent;
                case ElementReactionType.Melt:
                    return MeltDamageUpPercent;
                default:
                    return 0.0;
            }
        }

        /// <summary>按比例（如 50% / 100%）计算二次溅射伤害或结晶护盾数值（四舍五入 AwayFromZero，下限 0）。</summary>
        public static int ScaleReactionAmount(int baseAmount, double ratio)
        {
            if (baseAmount <= 0 || double.IsNaN(ratio) || double.IsInfinity(ratio) || ratio <= 0.0)
            {
                return 0;
            }

            double scaled = baseAmount * ratio;
            if (scaled >= int.MaxValue)
            {
                return int.MaxValue;
            }

            return Math.Max(0, (int)Math.Round(scaled, MidpointRounding.AwayFromZero));
        }

        /// <summary>计算【燃烧】单次完整小回合持续扣血量：最大生命值 5% 向下取整，最低 1 点（maxHp &lt;= 0 返回 0）。</summary>
        public static int CalculateBurningDamage(int maxHp)
        {
            if (maxHp <= 0)
            {
                return 0;
            }

            long raw = (long)maxHp * BurningMaxHpPercent / 100L;
            if (raw >= int.MaxValue)
            {
                return int.MaxValue;
            }

            return Math.Max(1, (int)raw);
        }

        /// <summary>实例委托入口，便于通过实例或接口风格调用。</summary>
        public ElementReactionType Resolve(ElementType attackElement, ElementType targetElement)
        {
            return ResolveReaction(attackElement, targetElement);
        }

        /// <summary>
        /// 判断目标元素是否可被扩散/结晶响应（T21.1：仅水/火/雷/冰，不含草/风/岩）。
        /// </summary>
        public static bool IsSwirlOrCrystallizeTarget(ElementType targetElement)
        {
            return targetElement == ElementType.Hydro
                || targetElement == ElementType.Pyro
                || targetElement == ElementType.Electro
                || targetElement == ElementType.Cryo;
        }

        /// <summary>
        /// T79 / T82：判断触发元素反应时是否应消耗并清除目标身上的元素附着与【冻结】状态。
        /// 1) T82：【结晶】触发时不再消耗/清除目标原有元素附着（任意底元素均保留）；
        /// 2) T79：当目标处于【冻结】或有效底元素为冰（Cryo）时，仅【融化】可消耗并解除冰元素附着与【冻结】；
        ///    【超导】、【扩散】等其他反应正常结算反应效果，但保留目标身上的冰元素附着与【冻结】。
        /// </summary>
        public static bool ShouldConsumeTargetElementOnReaction(
            ElementReactionType reaction,
            ElementType targetEffectiveElement,
            bool targetWasFrozen)
        {
            if (reaction == ElementReactionType.None || reaction == ElementReactionType.Crystallize)
            {
                return false;
            }

            if (targetWasFrozen || targetEffectiveElement == ElementType.Cryo)
            {
                return reaction == ElementReactionType.Melt;
            }

            return true;
        }
    }
}
