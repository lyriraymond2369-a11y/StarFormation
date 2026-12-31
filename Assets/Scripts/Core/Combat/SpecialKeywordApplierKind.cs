using System;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 特殊词条施与者 / 作用目标定位枚举（纯 C#，零 UnityEngine 依赖）。
    /// 与 <see cref="CombatTriggerTiming"/> 联合索引特殊词条模块化分发。
    /// </summary>
    public enum SpecialKeywordApplierKind
    {
        /// <summary>未指定或无效占位。</summary>
        None = 0,

        /// <summary>施与者/触发主体自身。</summary>
        Self = 1,

        /// <summary>当前技能或事件的直接目标单位。</summary>
        Target = 2,

        /// <summary>同横排后方下一名存活敌方单位（如【时空断裂】原目标阵亡时顺延）。</summary>
        RowNextEnemy = 3,

        /// <summary>发起本次攻击的攻击方单位。</summary>
        Attacker = 4,

        /// <summary>己方全体（通常仅限存活友方单位）。</summary>
        AllyTeam = 5,

        /// <summary>敌方全体（通常仅限存活敌方单位）。</summary>
        EnemyTeam = 6,

        /// <summary>敌方随机存活单体。</summary>
        RandomEnemy = 7,

        /// <summary>Boss 系统级特性与多阶段调度。</summary>
        BossSystem = 8
    }

    /// <summary>
    /// <see cref="SpecialKeywordApplierKind"/> 枚举校验与可读名辅助工具（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class SpecialKeywordApplierKindHelper
    {
        /// <summary>判断是否为已定义且非 <see cref="SpecialKeywordApplierKind.None"/> 的有效施与者枚举。</summary>
        public static bool IsValidActive(SpecialKeywordApplierKind kind)
        {
            return kind != SpecialKeywordApplierKind.None
                && Enum.IsDefined(typeof(SpecialKeywordApplierKind), kind);
        }

        /// <summary>返回 <see cref="SpecialKeywordApplierKind"/> 对应的中文可读名。</summary>
        public static string GetDisplayName(SpecialKeywordApplierKind kind)
        {
            switch (kind)
            {
                case SpecialKeywordApplierKind.None:
                    return "未指定";
                case SpecialKeywordApplierKind.Self:
                    return "自身";
                case SpecialKeywordApplierKind.Target:
                    return "目标";
                case SpecialKeywordApplierKind.RowNextEnemy:
                    return "同排后方敌方";
                case SpecialKeywordApplierKind.Attacker:
                    return "攻击方";
                case SpecialKeywordApplierKind.AllyTeam:
                    return "己方全体";
                case SpecialKeywordApplierKind.EnemyTeam:
                    return "敌方全体";
                case SpecialKeywordApplierKind.RandomEnemy:
                    return "随机敌方";
                case SpecialKeywordApplierKind.BossSystem:
                    return "Boss系统";
                default:
                    return "未知施与者";
            }
        }
    }
}
