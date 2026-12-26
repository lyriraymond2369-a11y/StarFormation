using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 高级职业位掩码（可与互斥的 <see cref="RoleType"/> 叠加使用，支持多选位运算）。
    /// 仅做枚举、数据契约与只读概念词条落位，暂不实装战斗逻辑。
    /// </summary>
    [Flags]
    public enum AdvancedRoleFlags
    {
        None = 0,
        StarAwakener = 1 << 0, // 星启：收集星辰触发星启，转换形态
        StarSeer = 1 << 1      // 星视：上阵并存活时给队友带来永久增益
    }

    /// <summary>
    /// <see cref="AdvancedRoleFlags"/> 位掩码合法性校验工具。
    /// </summary>
    public static class AdvancedRoleFlagsUtility
    {
        public const AdvancedRoleFlags AllValidFlags =
            AdvancedRoleFlags.StarAwakener | AdvancedRoleFlags.StarSeer;

        public static bool IsValid(AdvancedRoleFlags flags)
        {
            return ((int)flags & ~(int)AllValidFlags) == 0;
        }

        public static void Validate(AdvancedRoleFlags flags, string paramName)
        {
            if (!IsValid(flags))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    flags,
                    "Invalid AdvancedRoleFlags bitmask.");
            }
        }
    }
}
