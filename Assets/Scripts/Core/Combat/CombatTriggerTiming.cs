using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 统一战斗触发时机枚举（纯 C#，零 UnityEngine 依赖）。
    /// 供角色结构化效果条目（CharacterEffectEntryDto）与战斗房间规则（CombatRoomRuleDefinition）共用。
    /// </summary>
    public enum CombatTriggerTiming
    {
        /// <summary>未指定或无效占位。</summary>
        None = 0,

        /// <summary>战斗开始时（双方入阵后、第 1 回合前）。</summary>
        OnBattleStart = 1,

        /// <summary>战斗结束时（胜负已定后）。</summary>
        OnBattleEnd = 2,

        /// <summary>完整大回合开始前（本轮所有人行动前）。</summary>
        OnFullRoundStart = 3,

        /// <summary>完整大回合结束后（本轮所有人行动后）。</summary>
        OnFullRoundEnd = 4,

        /// <summary>单位出手前（普攻或大招执行前）。</summary>
        OnBeforeAction = 5,

        /// <summary>单位出手后（普攻或大招执行后）。</summary>
        OnAfterAction = 6,

        /// <summary>普攻命中时。</summary>
        OnBasicAttackHit = 7,

        /// <summary>大招开始施放时。</summary>
        OnUltimateStart = 8,

        /// <summary>大招命中时。</summary>
        OnUltimateHit = 9,

        /// <summary>大招全部结算完毕后。</summary>
        OnUltimateResolved = 10,

        /// <summary>受击前（即将结算伤害前）。</summary>
        OnBeforeDamaged = 11,

        /// <summary>受击后（伤害已扣血或扣护盾后）。</summary>
        OnAfterDamaged = 12,

        /// <summary>触发元素反应后。</summary>
        OnElementReaction = 13,

        /// <summary>单位死亡前（可用于免死或复生判定）。</summary>
        OnBeforeDeath = 14,

        /// <summary>单位被击败或死亡后。</summary>
        OnUnitDefeated = 15,

        /// <summary>自定义或未来扩展触发器（搭配原始触发器字符串保留原值不崩溃）。</summary>
        Custom = 16
    }

    /// <summary>
    /// <see cref="CombatTriggerTiming"/> 解析、旧别名兼容与中文可读名映射工具（纯 C#，零引擎依赖）。
    /// </summary>
    public static class CombatTriggerTimingHelper
    {
        private static readonly IReadOnlyDictionary<string, CombatTriggerTiming> LegacyAliasMap =
            new ReadOnlyDictionary<string, CombatTriggerTiming>(
                new Dictionary<string, CombatTriggerTiming>(StringComparer.OrdinalIgnoreCase)
                {
                    ["OnRoundStart"] = CombatTriggerTiming.OnFullRoundStart,
                    ["OnRoundEnd"] = CombatTriggerTiming.OnFullRoundEnd,
                    ["OnDamaged"] = CombatTriggerTiming.OnAfterDamaged,
                    ["OnHit"] = CombatTriggerTiming.OnBasicAttackHit,
                    ["OnDeath"] = CombatTriggerTiming.OnUnitDefeated,
                    ["OnTurnStart"] = CombatTriggerTiming.OnBeforeAction,
                    ["OnTurnEnd"] = CombatTriggerTiming.OnAfterAction
                });

        /// <summary>只读旧别名映射表（大小写不敏感）。</summary>
        public static IReadOnlyDictionary<string, CombatTriggerTiming> LegacyAliases => LegacyAliasMap;

        /// <summary>
        /// 将触发器字符串解析为 <see cref="CombatTriggerTiming"/>：
        /// 1. 大小写不敏感匹配标准枚举名；
        /// 2. 兼容历史别名（如 OnRoundStart -> OnFullRoundStart、OnDamaged -> OnAfterDamaged）；
        /// 3. 未知值不抛异常，返回 <see cref="CombatTriggerTiming.Custom"/> 并通过 <paramref name="warning"/> 输出可读诊断信息。
        /// </summary>
        public static CombatTriggerTiming ParseOrCustom(string raw, out string warning)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                warning = "Trigger timing is null or whitespace; mapped to CombatTriggerTiming.None.";
                return CombatTriggerTiming.None;
            }

            string trimmed = raw.Trim();

            if (LegacyAliasMap.TryGetValue(trimmed, out CombatTriggerTiming aliased))
            {
                warning = null;
                return aliased;
            }

            // 拒绝纯数字字符串误匹配整数枚举值，保证仅按名称解析
            if (!IsNumericToken(trimmed)
                && Enum.TryParse(trimmed, ignoreCase: true, out CombatTriggerTiming parsed)
                && Enum.IsDefined(typeof(CombatTriggerTiming), parsed))
            {
                warning = null;
                return parsed;
            }

            warning = $"Unknown CombatTriggerTiming '{trimmed}'; mapped to CombatTriggerTiming.Custom (raw value preserved).";
            return CombatTriggerTiming.Custom;
        }

        /// <summary>返回 <see cref="CombatTriggerTiming"/> 对应的中文可读显示名。</summary>
        public static string GetDisplayName(CombatTriggerTiming timing)
        {
            switch (timing)
            {
                case CombatTriggerTiming.None:
                    return "未指定";
                case CombatTriggerTiming.OnBattleStart:
                    return "战斗开始时";
                case CombatTriggerTiming.OnBattleEnd:
                    return "战斗结束时";
                case CombatTriggerTiming.OnFullRoundStart:
                    return "完整大回合前";
                case CombatTriggerTiming.OnFullRoundEnd:
                    return "完整大回合后";
                case CombatTriggerTiming.OnBeforeAction:
                    return "出手前";
                case CombatTriggerTiming.OnAfterAction:
                    return "出手后";
                case CombatTriggerTiming.OnBasicAttackHit:
                    return "普攻命中时";
                case CombatTriggerTiming.OnUltimateStart:
                    return "大招施放时";
                case CombatTriggerTiming.OnUltimateHit:
                    return "大招命中时";
                case CombatTriggerTiming.OnUltimateResolved:
                    return "大招结算后";
                case CombatTriggerTiming.OnBeforeDamaged:
                    return "受击前";
                case CombatTriggerTiming.OnAfterDamaged:
                    return "受击后";
                case CombatTriggerTiming.OnElementReaction:
                    return "元素反应后";
                case CombatTriggerTiming.OnBeforeDeath:
                    return "死亡前";
                case CombatTriggerTiming.OnUnitDefeated:
                    return "单位阵亡后";
                case CombatTriggerTiming.Custom:
                    return "自定义触发器";
                default:
                    return "未知触发器";
            }
        }

        private static bool IsNumericToken(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int start = (value[0] == '+' || value[0] == '-') ? 1 : 0;
            if (start >= value.Length)
            {
                return false;
            }

            for (int i = start; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }
    }
}
