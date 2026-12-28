using System;
using System.Collections.Generic;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 攻击技能空间索敌模式枚举（纯 C#，零 UnityEngine 依赖）。
    /// 独立于既有 <see cref="CombatTargetSelector"/>，避免与 FrontRowEnemies 的纵列语义冲突。
    /// 坐标系沿用九宫格列主序：
    /// - 横排 Row = (SlotIndex - 1) % Rows：第 0 排 {1,4,7}，第 1 排 {2,5,8}，第 2 排 {3,6,9}；
    /// - 纵列 Col = (SlotIndex - 1) / Rows：前排 Col=0 {1,2,3}，中排 Col=1 {4,5,6}，后排 Col=2 {7,8,9}。
    /// </summary>
    public enum AttackTargetPattern
    {
        /// <summary>按横排顺位 + 列 0->1->2 取第 1 名存活合法敌方。</summary>
        FrontOne = 0,

        /// <summary>按横排顺位 + 列 0->1->2 顺延取前 2 名存活合法敌方（不足 2 人有多少取多少）。</summary>
        FrontTwo = 1,

        /// <summary>先按 FrontOne 取首个目标，命中其所在整条横排全部存活合法敌方。</summary>
        FrontRow = 2,

        /// <summary>按横排顺位 + 列 2->1->0 取第 1 名存活合法敌方。</summary>
        BackOne = 3,

        /// <summary>按横排顺位 + 列 2->1->0 顺延取前 2 名存活合法敌方（不足 2 人有多少取多少）。</summary>
        BackTwo = 4,

        /// <summary>先按 BackOne 取首个目标，命中其所在整条横排全部存活合法敌方。</summary>
        BackRow = 5,

        /// <summary>按列 0->1->2 找首个至少含 1 名存活合法敌方的纵列，命中该列全部存活合法敌方。</summary>
        FrontColumn = 6,

        /// <summary>按列 2->1->0 找首个至少含 1 名存活合法敌方的纵列，命中该列全部存活合法敌方。</summary>
        BackColumn = 7,

        /// <summary>忽略攻击者横排，按 SlotIndex 1->9 取第 1 名存活合法敌方。</summary>
        FirstEnemy = 8,

        /// <summary>忽略攻击者横排，按 SlotIndex 9->1 取第 1 名存活合法敌方。</summary>
        LastEnemy = 9,

        /// <summary>命中全部存活合法敌方（按 SlotIndex 升序）。</summary>
        AllEnemies = 10,

        /// <summary>按当前血量比例（CurrentHp / MaxHp）升序取第 1 名存活合法敌方（平局按 SlotIndex 升序）。</summary>
        LowestHpEnemy = 11,

        /// <summary>按攻击力（Attack）降序取第 1 名存活合法敌方（平局按 SlotIndex 升序）。</summary>
        HighestAtkEnemy = 12
    }

    /// <summary>
    /// 技能倍率分配模式（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public enum SkillMultiplierMode
    {
        /// <summary>默认模式：每个目标各按完整技能倍率计算。</summary>
        PerTarget = 0,

        /// <summary>合计倍率模式：将技能总倍率均摊给所有初始目标（totalMultiplier / targets.Count）。</summary>
        SplitTotal = 1
    }

    /// <summary>
    /// 倍率池结算后的单目标最终承伤份额（不可变只读值类型，纯 C#）。
    /// </summary>
    public readonly struct MultiplierShare
    {
        private readonly ICharacterBase _target;
        private readonly double _multiplier;
        private readonly bool _isFocusRedirected;
        private readonly bool _isAoeExtra;
        private readonly bool _hasAoeOverflow;

        /// <summary>最终实际承伤目标（已完成【集中】倍率合并）。</summary>
        public ICharacterBase Target => _target;

        /// <summary>该目标本次应结算的最终合并倍率。</summary>
        public double Multiplier => _multiplier;

        /// <summary>该目标是否承接了来自受保护队友的【集中】转移倍率。</summary>
        public bool IsFocusRedirected => _isFocusRedirected;

        /// <summary>该目标是否为【群攻-N】补充的额外目标。</summary>
        public bool IsAoeExtra => _isAoeExtra;

        /// <summary>该目标是否吸收了【群攻-N】人数不足时溢出的倍率份额。</summary>
        public bool HasAoeOverflow => _hasAoeOverflow;

        public MultiplierShare(
            ICharacterBase target,
            double multiplier,
            bool isFocusRedirected = false,
            bool isAoeExtra = false,
            bool hasAoeOverflow = false)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "Multiplier must be a non-negative finite number.");
            }

            _multiplier = multiplier;
            _isFocusRedirected = isFocusRedirected;
            _isAoeExtra = isAoeExtra;
            _hasAoeOverflow = hasAoeOverflow;
        }
    }

    /// <summary>
    /// <see cref="AttackTargetPattern"/> 静态解析工具与【隐身屏蔽】统一判定器（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class AttackTargetPatternResolver
    {
        private const int DefaultRows = 3;
        private const int DefaultCols = 3;

        /// <summary>
        /// 统一判定指定单位当前是否处于“被隐身屏蔽”状态（规则：隐身 > 集中）。
        /// 同阵营只要存在 &gt;= 1 名未隐身存活单位，隐身单位即处于被隐身屏蔽状态；
        /// 当同阵营所有存活单位均隐身时，返回 false（正常回退允许命中与集中生效）。
        /// </summary>
        public static bool IsShieldedByStealth(ICharacterBase unit, IReadOnlyList<ICharacterBase> sameTeamUnits)
        {
            if (!IsAliveUnit(unit) || !unit.IsStealthed || sameTeamUnits == null || sameTeamUnits.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < sameTeamUnits.Count; i++)
            {
                ICharacterBase ally = sameTeamUnits[i];
                if (IsAliveUnit(ally)
                    && ally.TeamSide == unit.TeamSide
                    && !ally.IsStealthed)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 从候选单位列表中提取全部存活且合法槽位的敌方单位，并执行隐身硬过滤：
        /// 若敌方存在任意非隐身存活单位，剔除所有 IsStealthed 单位；全隐身时保留全部隐身存活敌方。
        /// </summary>
        public static List<ICharacterBase> FilterEligibleEnemies(
            ICharacterBase attacker,
            IReadOnlyList<ICharacterBase> candidates,
            int rows = DefaultRows,
            int cols = DefaultCols)
        {
            var result = new List<ICharacterBase>();
            if (attacker == null || candidates == null || candidates.Count == 0 || rows <= 0 || cols <= 0)
            {
                return result;
            }

            int totalSlots = rows * cols;
            var aliveEnemies = new List<ICharacterBase>(candidates.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < candidates.Count; i++)
            {
                ICharacterBase candidate = candidates[i];
                if (!IsValidEnemyCandidate(attacker, candidate, totalSlots))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(candidate.InstanceId) && !seenIds.Add(candidate.InstanceId))
                {
                    continue;
                }

                aliveEnemies.Add(candidate);
            }

            if (aliveEnemies.Count == 0)
            {
                return result;
            }

            for (int i = 0; i < aliveEnemies.Count; i++)
            {
                ICharacterBase enemy = aliveEnemies[i];
                if (!IsShieldedByStealth(enemy, aliveEnemies))
                {
                    result.Add(enemy);
                }
            }

            return result;
        }

        /// <summary>
        /// 按指定 <see cref="AttackTargetPattern"/> 解析本次攻击的合法存活敌方目标列表（已硬过滤隐身）。
        /// </summary>
        public static IReadOnlyList<ICharacterBase> ResolveTargets(
            AttackTargetPattern pattern,
            ICharacterBase attacker,
            IReadOnlyList<ICharacterBase> candidates,
            int rows = DefaultRows,
            int cols = DefaultCols)
        {
            if (!Enum.IsDefined(typeof(AttackTargetPattern), pattern))
            {
                throw new ArgumentOutOfRangeException(nameof(pattern), pattern, "Invalid AttackTargetPattern.");
            }

            if (rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), rows, "Rows must be greater than 0.");
            }

            if (cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cols), cols, "Cols must be greater than 0.");
            }

            int totalSlots = rows * cols;
            if (!IsValidAttacker(attacker, totalSlots) || candidates == null || candidates.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            List<ICharacterBase> eligible = FilterEligibleEnemies(attacker, candidates, rows, cols);
            if (eligible.Count == 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            int attackerRow = new GridCoord(attacker.SlotIndex, rows).Row;

            switch (pattern)
            {
                case AttackTargetPattern.FrontOne:
                    SortByRowAndColumn(eligible, attackerRow, rows, backToFront: false);
                    return new[] { eligible[0] };

                case AttackTargetPattern.FrontTwo:
                    SortByRowAndColumn(eligible, attackerRow, rows, backToFront: false);
                    return TakeUpTo(eligible, 2);

                case AttackTargetPattern.FrontRow:
                    return ResolveHorizontalRow(eligible, attackerRow, rows, backToFront: false);

                case AttackTargetPattern.BackOne:
                    SortByRowAndColumn(eligible, attackerRow, rows, backToFront: true);
                    return new[] { eligible[0] };

                case AttackTargetPattern.BackTwo:
                    SortByRowAndColumn(eligible, attackerRow, rows, backToFront: true);
                    return TakeUpTo(eligible, 2);

                case AttackTargetPattern.BackRow:
                    return ResolveHorizontalRow(eligible, attackerRow, rows, backToFront: true);

                case AttackTargetPattern.FrontColumn:
                    return ResolveFirstNonEmptyColumn(eligible, rows, cols, backToFront: false);

                case AttackTargetPattern.BackColumn:
                    return ResolveFirstNonEmptyColumn(eligible, rows, cols, backToFront: true);

                case AttackTargetPattern.FirstEnemy:
                    eligible.Sort(CompareSlotAscending);
                    return new[] { eligible[0] };

                case AttackTargetPattern.LastEnemy:
                    eligible.Sort(CompareSlotDescending);
                    return new[] { eligible[0] };

                case AttackTargetPattern.AllEnemies:
                    eligible.Sort(CompareSlotAscending);
                    return eligible;

                case AttackTargetPattern.LowestHpEnemy:
                    return ResolveLowestHpEnemy(eligible);

                case AttackTargetPattern.HighestAtkEnemy:
                    return ResolveHighestAtkEnemy(eligible);

                default:
                    return Array.Empty<ICharacterBase>();
            }
        }

        private static IReadOnlyList<ICharacterBase> ResolveHorizontalRow(
            List<ICharacterBase> eligible,
            int attackerRow,
            int rows,
            bool backToFront)
        {
            SortByRowAndColumn(eligible, attackerRow, rows, backToFront);
            int targetRow = new GridCoord(eligible[0].SlotIndex, rows).Row;

            var result = new List<ICharacterBase>();
            for (int i = 0; i < eligible.Count; i++)
            {
                if (new GridCoord(eligible[i].SlotIndex, rows).Row == targetRow)
                {
                    result.Add(eligible[i]);
                }
            }

            return result;
        }

        private static IReadOnlyList<ICharacterBase> ResolveFirstNonEmptyColumn(
            List<ICharacterBase> eligible,
            int rows,
            int cols,
            bool backToFront)
        {
            int startCol = backToFront ? cols - 1 : 0;
            int step = backToFront ? -1 : 1;

            for (int col = startCol; col >= 0 && col < cols; col += step)
            {
                var columnUnits = new List<ICharacterBase>();
                for (int i = 0; i < eligible.Count; i++)
                {
                    if (new GridCoord(eligible[i].SlotIndex, rows).Col == col)
                    {
                        columnUnits.Add(eligible[i]);
                    }
                }

                if (columnUnits.Count > 0)
                {
                    columnUnits.Sort(CompareSlotAscending);
                    return columnUnits;
                }
            }

            return Array.Empty<ICharacterBase>();
        }

        private static IReadOnlyList<ICharacterBase> ResolveLowestHpEnemy(List<ICharacterBase> eligible)
        {
            ICharacterBase best = eligible[0];
            double bestRatio = GetHpRatio(best);

            for (int i = 1; i < eligible.Count; i++)
            {
                ICharacterBase unit = eligible[i];
                double ratio = GetHpRatio(unit);
                if (ratio < bestRatio - 1e-9
                    || (Math.Abs(ratio - bestRatio) <= 1e-9 && CompareSlotAscending(unit, best) < 0))
                {
                    best = unit;
                    bestRatio = ratio;
                }
            }

            return new[] { best };
        }

        private static IReadOnlyList<ICharacterBase> ResolveHighestAtkEnemy(List<ICharacterBase> eligible)
        {
            ICharacterBase best = eligible[0];
            int bestAtk = best.Attack;

            for (int i = 1; i < eligible.Count; i++)
            {
                ICharacterBase unit = eligible[i];
                if (unit.Attack > bestAtk
                    || (unit.Attack == bestAtk && CompareSlotAscending(unit, best) < 0))
                {
                    best = unit;
                    bestAtk = unit.Attack;
                }
            }

            return new[] { best };
        }

        private static void SortByRowAndColumn(
            List<ICharacterBase> units,
            int attackerRow,
            int rows,
            bool backToFront)
        {
            units.Sort((a, b) =>
            {
                var coordA = new GridCoord(a.SlotIndex, rows);
                var coordB = new GridCoord(b.SlotIndex, rows);

                int rowRankA = RowPriorityTargetSelector.GetRowPriorityRank(attackerRow, coordA.Row);
                int rowRankB = RowPriorityTargetSelector.GetRowPriorityRank(attackerRow, coordB.Row);
                int rowCmp = rowRankA.CompareTo(rowRankB);
                if (rowCmp != 0)
                {
                    return rowCmp;
                }

                int colCmp = backToFront
                    ? coordB.Col.CompareTo(coordA.Col)
                    : coordA.Col.CompareTo(coordB.Col);
                if (colCmp != 0)
                {
                    return colCmp;
                }

                return CompareSlotAscending(a, b);
            });
        }

        private static IReadOnlyList<ICharacterBase> TakeUpTo(List<ICharacterBase> sorted, int maxCount)
        {
            int count = Math.Min(maxCount, sorted.Count);
            if (count <= 0)
            {
                return Array.Empty<ICharacterBase>();
            }

            var result = new ICharacterBase[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = sorted[i];
            }

            return result;
        }

        private static double GetHpRatio(ICharacterBase unit)
        {
            return unit.MaxHp > 0 ? (double)unit.CurrentHp / unit.MaxHp : 0.0;
        }

        private static bool IsAliveUnit(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }

        private static bool IsValidAttacker(ICharacterBase attacker, int totalSlots)
        {
            return IsAliveUnit(attacker) && attacker.SlotIndex >= 1 && attacker.SlotIndex <= totalSlots;
        }

        private static bool IsValidEnemyCandidate(ICharacterBase attacker, ICharacterBase candidate, int totalSlots)
        {
            return IsAliveUnit(candidate)
                && candidate.TeamSide != attacker.TeamSide
                && candidate.SlotIndex >= 1
                && candidate.SlotIndex <= totalSlots;
        }

        private static int CompareSlotAscending(ICharacterBase a, ICharacterBase b)
        {
            int slotCmp = a.SlotIndex.CompareTo(b.SlotIndex);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            return StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId);
        }

        private static int CompareSlotDescending(ICharacterBase a, ICharacterBase b)
        {
            int slotCmp = b.SlotIndex.CompareTo(a.SlotIndex);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            return StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId);
        }
    }
}
