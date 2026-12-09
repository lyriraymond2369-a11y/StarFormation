using System;
using System.Collections.Generic;
using System.Linq;
using StarFormation.Battle;
using StarFormation.Config;

namespace StarFormation.Formation
{
    public enum PlacementStatus
    {
        Ok,
        EmptyTeam,
        InvalidSlot,
        DuplicateSlot,
        DuplicateUnit,
        TooManyUnits
    }

    public sealed class FormationPlacement
    {
        public int Slot { get; }
        public string UnitId { get; }
        public ElementType UnitElement { get; }

        public FormationPlacement(int slot, string unitId, ElementType unitElement)
        {
            Slot = slot;
            UnitId = unitId;
            UnitElement = unitElement;
        }
    }

    /// <summary>
    /// Structured result of a 2x3 formation evaluation. Contains no user-facing copy; a UI layer maps it.
    /// </summary>
    public sealed class FormationReport
    {
        public PlacementStatus Status { get; }
        public bool IsValid => Status == PlacementStatus.Ok;
        public IReadOnlyList<FormationPlacement> Placements { get; }
        public int TeamSize { get; }

        /// <summary>Enemy vanguard id (first deployed unit in slots 1-3, fallback to first deployed unit).</summary>
        public string VanguardId { get; }
        public ElementType VanguardElement { get; }
        public ElementType CounterElement { get; }
        public int CounterUnitCount { get; }

        public FormationReport(PlacementStatus status, IReadOnlyList<FormationPlacement> placements,
            int teamSize, string vanguardId, ElementType vanguardElement, ElementType counterElement, int counterUnitCount)
        {
            Status = status;
            Placements = placements;
            TeamSize = teamSize;
            VanguardId = vanguardId;
            VanguardElement = vanguardElement;
            CounterElement = counterElement;
            CounterUnitCount = counterUnitCount;
        }
    }

    /// <summary>
    /// Validates a 2x3 formation (slots 1-6) and computes structured counter stats against the enemy vanguard.
    /// Pure logic; does not modify battle rules, formulas, or save state.
    /// </summary>
    public static class FormationPlacementService
    {
        public const int MinSlot = 1;
        public const int MaxSlots = 6; // 2 rows x 3 columns
        public const int VanguardSlotThreshold = 3;

        public static FormationReport Evaluate(IReadOnlyList<FormationEntry> formation, BattleTeam enemy)
        {
            if (formation == null) throw new ArgumentNullException(nameof(formation));
            if (enemy == null) throw new ArgumentNullException(nameof(enemy));
            if (enemy.Formation == null || enemy.Formation.Count == 0)
                throw new ArgumentException("Enemy formation must contain at least one unit.", nameof(enemy));

            if (formation.Count == 0)
                return new FormationReport(PlacementStatus.EmptyTeam, Array.Empty<FormationPlacement>(), 0,
                    null, default, default, 0);

            if (formation.Count > MaxSlots)
                return new FormationReport(PlacementStatus.TooManyUnits, ToPlacements(formation), formation.Count,
                    null, default, default, 0);

            var seenSlots = new HashSet<int>();
            var seenUnitIds = new HashSet<string>();
            foreach (var entry in formation)
            {
                if (entry == null || entry.Unit == null)
                    return new FormationReport(PlacementStatus.InvalidSlot, ToPlacements(formation), formation.Count,
                        null, default, default, 0);
                if (entry.Slot < MinSlot || entry.Slot > MaxSlots)
                    return new FormationReport(PlacementStatus.InvalidSlot, ToPlacements(formation), formation.Count,
                        null, default, default, 0);
                if (!seenSlots.Add(entry.Slot))
                    return new FormationReport(PlacementStatus.DuplicateSlot, ToPlacements(formation), formation.Count,
                        null, default, default, 0);
                if (!seenUnitIds.Add(entry.Unit.Id))
                    return new FormationReport(PlacementStatus.DuplicateUnit, ToPlacements(formation), formation.Count,
                        null, default, default, 0);
            }

            var placements = ToPlacements(formation);
            var vanguard = FindVanguard(enemy.Formation);
            if (vanguard == null)
                throw new ArgumentException("Enemy formation has no usable unit.", nameof(enemy));
            var counterElement = BattleInsightCalculator.CounterTo(vanguard.Unit.Element);
            var counterUnitCount = formation.Count(e => e.Unit.Element == counterElement);

            return new FormationReport(PlacementStatus.Ok, placements, formation.Count,
                vanguard.Unit.Id, vanguard.Unit.Element, counterElement, counterUnitCount);
        }

        private static List<FormationPlacement> ToPlacements(IReadOnlyList<FormationEntry> formation)
        {
            var list = new List<FormationPlacement>(formation.Count);
            for (int i = 0; i < formation.Count; i++)
            {
                FormationEntry entry = formation[i];
                if (entry == null || entry.Unit == null)
                {
                    list.Add(new FormationPlacement(entry == null ? 0 : entry.Slot, null, default));
                    continue;
                }
                list.Add(new FormationPlacement(entry.Slot, entry.Unit.Id, entry.Unit.Element));
            }
            return list;
        }

        private static FormationEntry FindVanguard(IReadOnlyList<FormationEntry> enemyFormation)
        {
            var usable = enemyFormation.Where(e => e != null && e.Unit != null);
            return usable.Where(e => e.Slot <= VanguardSlotThreshold).OrderBy(e => e.Slot).FirstOrDefault()
                ?? usable.OrderBy(e => e.Slot).FirstOrDefault();
        }
    }
}