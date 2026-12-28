using System;
using System.Collections.Generic;
using StarGrid.Core.Config;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 横排顺位索敌器默认实现：
    /// 优先同横排，其次上方横排（由近到远），再次下方横排（由近到远）；
    /// 同横排内按槽位编号 SlotIndex 升序取首个存活敌方目标。
    /// </summary>
    public sealed class RowPriorityTargetSelector : ITargetSelector
    {
        private const int DefaultRows = 3;
        private const int DefaultCols = 3;

        private readonly int _rows;
        private readonly int _cols;
        private readonly int _totalSlots;

        /// <summary>
        /// 使用默认 3×3 网格规格构造横排顺位索敌器。
        /// </summary>
        public RowPriorityTargetSelector()
        {
            _rows = DefaultRows;
            _cols = DefaultCols;
            _totalSlots = _rows * _cols;
        }

        /// <summary>
        /// 使用指定全局配置构造横排顺位索敌器。
        /// </summary>
        /// <param name="config">全局游戏配置，不能为 null，且 Rows / Cols 必须大于 0。</param>
        public RowPriorityTargetSelector(IGameConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (config.Rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), config.Rows, "Rows must be greater than 0.");
            }

            if (config.Cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), config.Cols, "Cols must be greater than 0.");
            }

            _rows = config.Rows;
            _cols = config.Cols;
            _totalSlots = _rows * _cols;
        }

        /// <inheritdoc />
        public ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates)
        {
            if (!IsValidAttacker(attacker) || candidates == null || candidates.Count == 0)
            {
                return null;
            }

            var attackerCoord = new GridCoord(attacker.SlotIndex, _rows);
            int attackerRow = attackerCoord.Row;

            ICharacterBase bestTarget = null;
            int bestStealthRank = int.MaxValue;
            int bestRowRank = int.MaxValue;
            int bestSlotIndex = int.MaxValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                ICharacterBase candidate = candidates[i];
                if (!IsValidCandidate(attacker, candidate))
                {
                    continue;
                }

                int stealthRank = candidate.IsStealthed ? 1 : 0;
                var candidateCoord = new GridCoord(candidate.SlotIndex, _rows);
                int rowRank = GetRowPriorityRank(attackerRow, candidateCoord.Row);

                if (stealthRank < bestStealthRank
                    || (stealthRank == bestStealthRank && rowRank < bestRowRank)
                    || (stealthRank == bestStealthRank && rowRank == bestRowRank && candidate.SlotIndex < bestSlotIndex))
                {
                    bestTarget = candidate;
                    bestStealthRank = stealthRank;
                    bestRowRank = rowRank;
                    bestSlotIndex = candidate.SlotIndex;
                }
            }

            return bestTarget;
        }

        /// <inheritdoc />
        public bool TrySelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates, out ICharacterBase target)
        {
            target = SelectTarget(attacker, candidates);
            return target != null;
        }

        private bool IsValidAttacker(ICharacterBase attacker)
        {
            return attacker != null
                && attacker.IsAlive
                && attacker.CurrentHp > 0
                && IsValidSlot(attacker.SlotIndex);
        }

        private bool IsValidCandidate(ICharacterBase attacker, ICharacterBase candidate)
        {
            return candidate != null
                && candidate.TeamSide != attacker.TeamSide
                && candidate.IsAlive
                && candidate.CurrentHp > 0
                && IsValidSlot(candidate.SlotIndex);
        }

        private bool IsValidSlot(int slotIndex)
        {
            return slotIndex >= 1 && slotIndex <= _totalSlots;
        }

        internal static int GetRowPriorityRank(int attackerRow, int candidateRow)
        {
            if (candidateRow == attackerRow)
            {
                return 0;
            }

            if (candidateRow < attackerRow)
            {
                return attackerRow - candidateRow;
            }

            return candidateRow;
        }
    }
}
