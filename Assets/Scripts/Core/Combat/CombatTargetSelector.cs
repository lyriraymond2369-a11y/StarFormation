using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 统一空间目标选择器枚举（纯 C#，零 UnityEngine 依赖）。
    /// 供战斗房间规则（CombatRoomRuleDefinition）、角色结构化效果条目与效果钩子总线共用；
    /// 保留既有 <see cref="StarGrid.Core.Effects.EffectTargetScope"/>（Unit/Team/Global）不动。
    /// </summary>
    public enum CombatTargetSelector
    {
        /// <summary>未指定。</summary>
        None = 0,

        /// <summary>自己。</summary>
        Self = 1,

        /// <summary>攻击者。</summary>
        Attacker = 2,

        /// <summary>受击者 / 当前主目标。</summary>
        PrimaryTarget = 3,

        /// <summary>自己前方一位（同横排前一列，前排单位无前方返回空）。</summary>
        SelfFrontOne = 4,

        /// <summary>自己后方一位（同横排后一列，后排单位无后方返回空）。</summary>
        SelfBehindOne = 5,

        /// <summary>自己上下左右十字相邻。</summary>
        SelfAdjacent = 6,

        /// <summary>自己周围九宫格 8 格。</summary>
        SelfSurrounding = 7,

        /// <summary>自己同行（同一横排）。</summary>
        SelfSameRow = 8,

        /// <summary>自己同列（同一前/中/后排纵列）。</summary>
        SelfSameColumn = 9,

        /// <summary>受击者前方一位（同横排前一列，前排单位无前方返回空）。</summary>
        TargetFrontOne = 10,

        /// <summary>受击者后方一位（同横排后一列，后排单位无后方返回空）。</summary>
        TargetBehindOne = 11,

        /// <summary>受击者上下左右十字相邻。</summary>
        TargetAdjacent = 12,

        /// <summary>受击者周围九宫格 8 格。</summary>
        TargetSurrounding = 13,

        /// <summary>受击者同行（同一横排）。</summary>
        TargetSameRow = 14,

        /// <summary>受击者同列（同一前/中/后排纵列）。</summary>
        TargetSameColumn = 15,

        /// <summary>全部存活友方。</summary>
        AllAliveAllies = 16,

        /// <summary>全部存活敌方。</summary>
        AllAliveEnemies = 17,

        /// <summary>我方前排（列主序 0/1/2，对应槽位 1/2/3）。</summary>
        FrontRowAllies = 18,

        /// <summary>我方中排（列主序 3/4/5，对应槽位 4/5/6）。</summary>
        MidRowAllies = 19,

        /// <summary>我方后排（列主序 6/7/8，对应槽位 7/8/9）。</summary>
        BackRowAllies = 20,

        /// <summary>敌方前排（列主序 0/1/2，对应槽位 1/2/3）。</summary>
        FrontRowEnemies = 21,

        /// <summary>敌方中排（列主序 3/4/5，对应槽位 4/5/6）。</summary>
        MidRowEnemies = 22,

        /// <summary>敌方后排（列主序 6/7/8，对应槽位 7/8/9）。</summary>
        BackRowEnemies = 23,

        /// <summary>全场全部存活单位。</summary>
        AllAliveUnits = 24,

        /// <summary>当前血量比例最低存活友方。</summary>
        LowestHpAlly = 25,

        /// <summary>当前攻击力最高存活敌方。</summary>
        HighestAtkEnemy = 26,

        /// <summary>自定义 / 未来扩展（保留 rawTargetScope 不崩溃）。</summary>
        Custom = 27
    }

    /// <summary>
    /// <see cref="CombatTargetSelector"/> 解析、常见别名兼容与中文可读名映射工具（纯 C#，零引擎依赖）。
    /// </summary>
    public static class CombatTargetSelectorHelper
    {
        private static readonly IReadOnlyDictionary<string, CombatTargetSelector> AliasMap =
            new ReadOnlyDictionary<string, CombatTargetSelector>(
                new Dictionary<string, CombatTargetSelector>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Victim"] = CombatTargetSelector.PrimaryTarget,
                    ["Defender"] = CombatTargetSelector.PrimaryTarget,
                    ["Target"] = CombatTargetSelector.PrimaryTarget,
                    ["AllAllies"] = CombatTargetSelector.AllAliveAllies,
                    ["AllEnemies"] = CombatTargetSelector.AllAliveEnemies,
                    ["AllUnits"] = CombatTargetSelector.AllAliveUnits,
                    ["SelfFront"] = CombatTargetSelector.SelfFrontOne,
                    ["SelfBehind"] = CombatTargetSelector.SelfBehindOne,
                    ["TargetFront"] = CombatTargetSelector.TargetFrontOne,
                    ["TargetBehind"] = CombatTargetSelector.TargetBehindOne
                });

        /// <summary>只读常见别名映射表（大小写不敏感）。</summary>
        public static IReadOnlyDictionary<string, CombatTargetSelector> Aliases => AliasMap;

        /// <summary>
        /// 将目标范围字符串解析为 <see cref="CombatTargetSelector"/>：
        /// 1. 大小写不敏感匹配标准枚举名；
        /// 2. 兼容常见别名（如 Victim -> PrimaryTarget）；
        /// 3. 未知值不抛异常，返回 <see cref="CombatTargetSelector.Custom"/> 并输出可读 <paramref name="warning"/>。
        /// </summary>
        public static CombatTargetSelector ParseOrCustom(string raw, out string warning)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                warning = "Target selector is null or whitespace; mapped to CombatTargetSelector.None.";
                return CombatTargetSelector.None;
            }

            string trimmed = raw.Trim();

            if (AliasMap.TryGetValue(trimmed, out CombatTargetSelector aliased))
            {
                warning = null;
                return aliased;
            }

            if (!IsNumericToken(trimmed)
                && Enum.TryParse(trimmed, ignoreCase: true, out CombatTargetSelector parsed)
                && Enum.IsDefined(typeof(CombatTargetSelector), parsed))
            {
                warning = null;
                return parsed;
            }

            warning = $"Unknown CombatTargetSelector '{trimmed}'; mapped to CombatTargetSelector.Custom (raw value preserved).";
            return CombatTargetSelector.Custom;
        }

        /// <summary>返回 <see cref="CombatTargetSelector"/> 对应的中文可读显示名。</summary>
        public static string GetDisplayName(CombatTargetSelector selector)
        {
            switch (selector)
            {
                case CombatTargetSelector.None:
                    return "未指定";
                case CombatTargetSelector.Self:
                    return "自己";
                case CombatTargetSelector.Attacker:
                    return "攻击者";
                case CombatTargetSelector.PrimaryTarget:
                    return "受击者";
                case CombatTargetSelector.SelfFrontOne:
                    return "自己前方一位";
                case CombatTargetSelector.SelfBehindOne:
                    return "自己后方一位";
                case CombatTargetSelector.SelfAdjacent:
                    return "自己十字相邻";
                case CombatTargetSelector.SelfSurrounding:
                    return "自己周围八格";
                case CombatTargetSelector.SelfSameRow:
                    return "自己同行";
                case CombatTargetSelector.SelfSameColumn:
                    return "自己同列";
                case CombatTargetSelector.TargetFrontOne:
                    return "受击者前方一位";
                case CombatTargetSelector.TargetBehindOne:
                    return "受击者后方一位";
                case CombatTargetSelector.TargetAdjacent:
                    return "受击者十字相邻";
                case CombatTargetSelector.TargetSurrounding:
                    return "受击者周围八格";
                case CombatTargetSelector.TargetSameRow:
                    return "受击者同行";
                case CombatTargetSelector.TargetSameColumn:
                    return "受击者同列";
                case CombatTargetSelector.AllAliveAllies:
                    return "全部存活友方";
                case CombatTargetSelector.AllAliveEnemies:
                    return "全部存活敌方";
                case CombatTargetSelector.FrontRowAllies:
                    return "我方前排";
                case CombatTargetSelector.MidRowAllies:
                    return "我方中排";
                case CombatTargetSelector.BackRowAllies:
                    return "我方后排";
                case CombatTargetSelector.FrontRowEnemies:
                    return "敌方前排";
                case CombatTargetSelector.MidRowEnemies:
                    return "敌方中排";
                case CombatTargetSelector.BackRowEnemies:
                    return "敌方后排";
                case CombatTargetSelector.AllAliveUnits:
                    return "全场存活单位";
                case CombatTargetSelector.LowestHpAlly:
                    return "最低血量比例友方";
                case CombatTargetSelector.HighestAtkEnemy:
                    return "最高攻击力敌方";
                case CombatTargetSelector.Custom:
                    return "自定义目标";
                default:
                    return "未知目标";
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

    /// <summary>
    /// 基于现有 <see cref="GridFormation"/> 列主序九宫格规则（前排 Col=0 / 槽位 1-3，中排 Col=1 / 槽位 4-6，后排 Col=2 / 槽位 7-9）
    /// 的纯 C# 空间目标解析器。严格执行边界裁剪、空位/阵亡跳过、去重与稳定排序。
    /// </summary>
    public static class CombatTargetSelectorResolver
    {
        private const int DefaultRows = 3;
        private const int DefaultCols = 3;

        /// <summary>
        /// 按指定 <see cref="CombatTargetSelector"/> 与 <see cref="CombatEffectContext"/> 解析最终存活目标集合。
        /// </summary>
        public static IReadOnlyList<ICharacterBase> Resolve(
            CombatTargetSelector selector,
            CombatEffectContext context)
        {
            if (context == null || selector == CombatTargetSelector.None || selector == CombatTargetSelector.Custom)
            {
                return Array.Empty<ICharacterBase>();
            }

            switch (selector)
            {
                case CombatTargetSelector.Self:
                    return SingleIfAlive(context.SourceUnit);

                case CombatTargetSelector.Attacker:
                    return SingleIfAlive(context.Attacker);

                case CombatTargetSelector.PrimaryTarget:
                    return SingleIfAlive(context.PrimaryTarget ?? context.TargetUnit);

                case CombatTargetSelector.SelfFrontOne:
                    return ResolveOffsetFromAnchor(context.SourceUnit, rowDelta: 0, colDelta: -1, context);

                case CombatTargetSelector.SelfBehindOne:
                    return ResolveOffsetFromAnchor(context.SourceUnit, rowDelta: 0, colDelta: 1, context);

                case CombatTargetSelector.SelfAdjacent:
                    return ResolveAdjacentFromAnchor(context.SourceUnit, context);

                case CombatTargetSelector.SelfSurrounding:
                    return ResolveSurroundingFromAnchor(context.SourceUnit, context);

                case CombatTargetSelector.SelfSameRow:
                    return ResolveSameRowFromAnchor(context.SourceUnit, context);

                case CombatTargetSelector.SelfSameColumn:
                    return ResolveSameColumnFromAnchor(context.SourceUnit, context);

                case CombatTargetSelector.TargetFrontOne:
                    return ResolveOffsetFromAnchor(context.PrimaryTarget ?? context.TargetUnit, rowDelta: 0, colDelta: -1, context);

                case CombatTargetSelector.TargetBehindOne:
                    return ResolveOffsetFromAnchor(context.PrimaryTarget ?? context.TargetUnit, rowDelta: 0, colDelta: 1, context);

                case CombatTargetSelector.TargetAdjacent:
                    return ResolveAdjacentFromAnchor(context.PrimaryTarget ?? context.TargetUnit, context);

                case CombatTargetSelector.TargetSurrounding:
                    return ResolveSurroundingFromAnchor(context.PrimaryTarget ?? context.TargetUnit, context);

                case CombatTargetSelector.TargetSameRow:
                    return ResolveSameRowFromAnchor(context.PrimaryTarget ?? context.TargetUnit, context);

                case CombatTargetSelector.TargetSameColumn:
                    return ResolveSameColumnFromAnchor(context.PrimaryTarget ?? context.TargetUnit, context);

                case CombatTargetSelector.AllAliveAllies:
                    return CollectAliveSorted(GetAllyUnits(context));

                case CombatTargetSelector.AllAliveEnemies:
                    return CollectAliveSorted(GetEnemyUnits(context));

                case CombatTargetSelector.FrontRowAllies:
                    return ResolveTeamColumn(GetAllyUnits(context), GetAllyFormation(context), targetCol: 0);

                case CombatTargetSelector.MidRowAllies:
                    return ResolveTeamColumn(GetAllyUnits(context), GetAllyFormation(context), targetCol: 1);

                case CombatTargetSelector.BackRowAllies:
                    return ResolveTeamColumn(GetAllyUnits(context), GetAllyFormation(context), targetCol: 2);

                case CombatTargetSelector.FrontRowEnemies:
                    return ResolveTeamColumn(GetEnemyUnits(context), GetEnemyFormation(context), targetCol: 0);

                case CombatTargetSelector.MidRowEnemies:
                    return ResolveTeamColumn(GetEnemyUnits(context), GetEnemyFormation(context), targetCol: 1);

                case CombatTargetSelector.BackRowEnemies:
                    return ResolveTeamColumn(GetEnemyUnits(context), GetEnemyFormation(context), targetCol: 2);

                case CombatTargetSelector.AllAliveUnits:
                    return ResolveAllAliveUnits(context);

                case CombatTargetSelector.LowestHpAlly:
                    return ResolveLowestHpAlly(GetAllyUnits(context));

                case CombatTargetSelector.HighestAtkEnemy:
                    return ResolveHighestAtkEnemy(GetEnemyUnits(context));

                default:
                    return Array.Empty<ICharacterBase>();
            }
        }

        private static IReadOnlyList<ICharacterBase> SingleIfAlive(ICharacterBase unit)
        {
            if (!IsUnitAlive(unit))
            {
                return Array.Empty<ICharacterBase>();
            }

            return new[] { unit };
        }

        private static IReadOnlyList<ICharacterBase> ResolveOffsetFromAnchor(
            ICharacterBase anchor,
            int rowDelta,
            int colDelta,
            CombatEffectContext context)
        {
            if (anchor == null)
            {
                return Array.Empty<ICharacterBase>();
            }

            IReadOnlyList<ICharacterBase> teamUnits = GetUnitsForSide(context, anchor.TeamSide);
            IGridFormation formation = GetFormationForSide(context, anchor.TeamSide);
            GetGridDimensions(formation, out int rows, out int cols);

            if (!TryGetCoord(anchor, rows, cols, out int anchorRow, out int anchorCol))
            {
                return Array.Empty<ICharacterBase>();
            }

            int targetRow = anchorRow + rowDelta;
            int targetCol = anchorCol + colDelta;
            if (targetRow < 0 || targetRow >= rows || targetCol < 0 || targetCol >= cols)
            {
                return Array.Empty<ICharacterBase>();
            }

            int targetSlot = ToSlotIndex(targetRow, targetCol, rows);
            ICharacterBase found = FindAliveUnitAtSlot(teamUnits, targetSlot);
            return found != null ? new[] { found } : Array.Empty<ICharacterBase>();
        }

        private static IReadOnlyList<ICharacterBase> ResolveAdjacentFromAnchor(
            ICharacterBase anchor,
            CombatEffectContext context)
        {
            if (anchor == null)
            {
                return Array.Empty<ICharacterBase>();
            }

            IReadOnlyList<ICharacterBase> teamUnits = GetUnitsForSide(context, anchor.TeamSide);
            IGridFormation formation = GetFormationForSide(context, anchor.TeamSide);
            GetGridDimensions(formation, out int rows, out int cols);

            if (!TryGetCoord(anchor, rows, cols, out int anchorRow, out int anchorCol))
            {
                return Array.Empty<ICharacterBase>();
            }

            var targetSlots = new HashSet<int>();
            AddSlotIfInBounds(targetSlots, anchorRow - 1, anchorCol, rows, cols);
            AddSlotIfInBounds(targetSlots, anchorRow + 1, anchorCol, rows, cols);
            AddSlotIfInBounds(targetSlots, anchorRow, anchorCol - 1, rows, cols);
            AddSlotIfInBounds(targetSlots, anchorRow, anchorCol + 1, rows, cols);

            return CollectAliveMatchingSlots(teamUnits, targetSlots);
        }

        private static IReadOnlyList<ICharacterBase> ResolveSurroundingFromAnchor(
            ICharacterBase anchor,
            CombatEffectContext context)
        {
            if (anchor == null)
            {
                return Array.Empty<ICharacterBase>();
            }

            IReadOnlyList<ICharacterBase> teamUnits = GetUnitsForSide(context, anchor.TeamSide);
            IGridFormation formation = GetFormationForSide(context, anchor.TeamSide);
            GetGridDimensions(formation, out int rows, out int cols);

            if (!TryGetCoord(anchor, rows, cols, out int anchorRow, out int anchorCol))
            {
                return Array.Empty<ICharacterBase>();
            }

            var targetSlots = new HashSet<int>();
            for (int dr = -1; dr <= 1; dr++)
            {
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0)
                    {
                        continue;
                    }

                    AddSlotIfInBounds(targetSlots, anchorRow + dr, anchorCol + dc, rows, cols);
                }
            }

            return CollectAliveMatchingSlots(teamUnits, targetSlots);
        }

        private static IReadOnlyList<ICharacterBase> ResolveSameRowFromAnchor(
            ICharacterBase anchor,
            CombatEffectContext context)
        {
            if (anchor == null)
            {
                return Array.Empty<ICharacterBase>();
            }

            IReadOnlyList<ICharacterBase> teamUnits = GetUnitsForSide(context, anchor.TeamSide);
            IGridFormation formation = GetFormationForSide(context, anchor.TeamSide);
            GetGridDimensions(formation, out int rows, out int cols);

            if (!TryGetCoord(anchor, rows, cols, out int anchorRow, out _))
            {
                return Array.Empty<ICharacterBase>();
            }

            var targetSlots = new HashSet<int>();
            for (int col = 0; col < cols; col++)
            {
                targetSlots.Add(ToSlotIndex(anchorRow, col, rows));
            }

            return CollectAliveMatchingSlots(teamUnits, targetSlots);
        }

        private static IReadOnlyList<ICharacterBase> ResolveSameColumnFromAnchor(
            ICharacterBase anchor,
            CombatEffectContext context)
        {
            if (anchor == null)
            {
                return Array.Empty<ICharacterBase>();
            }

            IReadOnlyList<ICharacterBase> teamUnits = GetUnitsForSide(context, anchor.TeamSide);
            IGridFormation formation = GetFormationForSide(context, anchor.TeamSide);
            GetGridDimensions(formation, out int rows, out int cols);

            if (!TryGetCoord(anchor, rows, cols, out _, out int anchorCol))
            {
                return Array.Empty<ICharacterBase>();
            }

            return ResolveTeamColumn(teamUnits, formation, anchorCol);
        }

        private static IReadOnlyList<ICharacterBase> ResolveTeamColumn(
            IReadOnlyList<ICharacterBase> teamUnits,
            IGridFormation formation,
            int targetCol)
        {
            if (teamUnits == null || teamUnits.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            GetGridDimensions(formation, out int rows, out int cols);
            if (targetCol < 0 || targetCol >= cols)
            {
                return Array.Empty<ICharacterBase>();
            }

            var targetSlots = new HashSet<int>();
            for (int row = 0; row < rows; row++)
            {
                targetSlots.Add(ToSlotIndex(row, targetCol, rows));
            }

            return CollectAliveMatchingSlots(teamUnits, targetSlots);
        }

        private static IReadOnlyList<ICharacterBase> ResolveAllAliveUnits(CombatEffectContext context)
        {
            var result = new List<ICharacterBase>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            AppendAliveSorted(context.PlayerUnits, result, seenIds);
            AppendAliveSorted(context.EnemyUnits, result, seenIds);

            return result.Count == 0 ? Array.Empty<ICharacterBase>() : result;
        }

        private static IReadOnlyList<ICharacterBase> ResolveLowestHpAlly(IReadOnlyList<ICharacterBase> allies)
        {
            if (allies == null || allies.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            ICharacterBase best = null;
            double bestRatio = double.PositiveInfinity;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < allies.Count; i++)
            {
                ICharacterBase unit = allies[i];
                if (!IsUnitAlive(unit) || !seenIds.Add(unit.InstanceId))
                {
                    continue;
                }

                double ratio = unit.MaxHp > 0 ? (double)unit.CurrentHp / unit.MaxHp : 0.0;
                if (best == null
                    || ratio < bestRatio - 1e-9
                    || (Math.Abs(ratio - bestRatio) <= 1e-9 && CompareUnitOrder(unit, best) < 0))
                {
                    best = unit;
                    bestRatio = ratio;
                }
            }

            return best != null ? new[] { best } : Array.Empty<ICharacterBase>();
        }

        private static IReadOnlyList<ICharacterBase> ResolveHighestAtkEnemy(IReadOnlyList<ICharacterBase> enemies)
        {
            if (enemies == null || enemies.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            ICharacterBase best = null;
            int bestAtk = int.MinValue;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < enemies.Count; i++)
            {
                ICharacterBase unit = enemies[i];
                if (!IsUnitAlive(unit) || !seenIds.Add(unit.InstanceId))
                {
                    continue;
                }

                if (best == null
                    || unit.Attack > bestAtk
                    || (unit.Attack == bestAtk && CompareUnitOrder(unit, best) < 0))
                {
                    best = unit;
                    bestAtk = unit.Attack;
                }
            }

            return best != null ? new[] { best } : Array.Empty<ICharacterBase>();
        }

        private static IReadOnlyList<ICharacterBase> CollectAliveSorted(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null || units.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            var result = new List<ICharacterBase>(units.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            AppendAliveSorted(units, result, seenIds);
            return result.Count == 0 ? Array.Empty<ICharacterBase>() : result;
        }

        private static void AppendAliveSorted(
            IReadOnlyList<ICharacterBase> units,
            List<ICharacterBase> destination,
            HashSet<string> seenIds)
        {
            if (units == null || units.Count == 0)
            {
                return;
            }

            var batch = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit) && seenIds.Add(unit.InstanceId))
                {
                    batch.Add(unit);
                }
            }

            batch.Sort(CompareUnitOrder);
            destination.AddRange(batch);
        }

        private static IReadOnlyList<ICharacterBase> CollectAliveMatchingSlots(
            IReadOnlyList<ICharacterBase> units,
            HashSet<int> targetSlots)
        {
            if (units == null || units.Count == 0 || targetSlots.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            var result = new List<ICharacterBase>(targetSlots.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit)
                    && targetSlots.Contains(unit.SlotIndex)
                    && seenIds.Add(unit.InstanceId))
                {
                    result.Add(unit);
                }
            }

            if (result.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            result.Sort(CompareUnitOrder);
            return result;
        }

        private static ICharacterBase FindAliveUnitAtSlot(IReadOnlyList<ICharacterBase> units, int slotIndex)
        {
            if (units == null || units.Count == 0)
            {
                return null;
            }

            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit) && unit.SlotIndex == slotIndex)
                {
                    return unit;
                }
            }

            return null;
        }

        private static TeamSide ResolveReferenceAllySide(CombatEffectContext context)
        {
            if (context.SourceUnit != null)
            {
                return context.SourceUnit.TeamSide;
            }

            if (context.Attacker != null)
            {
                return context.Attacker.TeamSide;
            }

            return TeamSide.Player;
        }

        private static IReadOnlyList<ICharacterBase> GetAllyUnits(CombatEffectContext context)
        {
            return GetUnitsForSide(context, ResolveReferenceAllySide(context));
        }

        private static IReadOnlyList<ICharacterBase> GetEnemyUnits(CombatEffectContext context)
        {
            TeamSide allySide = ResolveReferenceAllySide(context);
            TeamSide enemySide = allySide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player;
            return GetUnitsForSide(context, enemySide);
        }

        private static IGridFormation GetAllyFormation(CombatEffectContext context)
        {
            return GetFormationForSide(context, ResolveReferenceAllySide(context));
        }

        private static IGridFormation GetEnemyFormation(CombatEffectContext context)
        {
            TeamSide allySide = ResolveReferenceAllySide(context);
            TeamSide enemySide = allySide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player;
            return GetFormationForSide(context, enemySide);
        }

        private static IReadOnlyList<ICharacterBase> GetUnitsForSide(CombatEffectContext context, TeamSide side)
        {
            return side == TeamSide.Player ? context.PlayerUnits : context.EnemyUnits;
        }

        private static IGridFormation GetFormationForSide(CombatEffectContext context, TeamSide side)
        {
            return side == TeamSide.Player ? context.PlayerFormation : context.EnemyFormation;
        }

        private static void GetGridDimensions(IGridFormation formation, out int rows, out int cols)
        {
            if (formation != null && formation.Rows > 0 && formation.Cols > 0)
            {
                rows = formation.Rows;
                cols = formation.Cols;
            }
            else
            {
                rows = DefaultRows;
                cols = DefaultCols;
            }
        }

        private static bool TryGetCoord(ICharacterBase unit, int rows, int cols, out int row, out int col)
        {
            int totalSlots = rows * cols;
            if (unit.SlotIndex >= 1 && unit.SlotIndex <= totalSlots)
            {
                var coord = new GridCoord(unit.SlotIndex, rows);
                row = coord.Row;
                col = coord.Col;
                return row >= 0 && row < rows && col >= 0 && col < cols;
            }

            row = -1;
            col = -1;
            return false;
        }

        private static int ToSlotIndex(int row, int col, int rows)
        {
            return col * rows + row + 1;
        }

        private static void AddSlotIfInBounds(HashSet<int> slots, int row, int col, int rows, int cols)
        {
            if (row >= 0 && row < rows && col >= 0 && col < cols)
            {
                slots.Add(ToSlotIndex(row, col, rows));
            }
        }

        private static bool IsUnitAlive(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }

        private static int CompareUnitOrder(ICharacterBase a, ICharacterBase b)
        {
            int slotCmp = a.SlotIndex.CompareTo(b.SlotIndex);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            return StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId);
        }
    }
}
