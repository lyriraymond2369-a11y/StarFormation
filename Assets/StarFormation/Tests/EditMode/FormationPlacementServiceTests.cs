using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;
using StarFormation.Formation;

namespace StarFormation.Tests
{
    public sealed class FormationPlacementServiceTests
    {
        private static BattleUnitDefinition Unit(string id, ElementType element, int hp = 100, int attack = 10,
            int defense = 0, int speed = 10)
            => new(id, id, element, hp, attack, defense, speed, 1d, 2d);

        private static FormationEntry At(int slot, BattleUnitDefinition unit) => new(slot, unit);
        private static BattleTeam Team(params FormationEntry[] entries) => new(entries);

        // FormationEntry rejects out-of-range slots in its constructor, so to exercise the service's
        // defensive slot-range branch we build a valid entry and then overwrite the backing field.
        private static FormationEntry EntryWithRawSlot(int rawSlot, BattleUnitDefinition unit)
        {
            var entry = new FormationEntry(1, unit);
            typeof(FormationEntry)
                .GetField("<Slot>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(entry, rawSlot);
            return entry;
        }

        private static readonly BattleUnitDefinition SolarA = Unit("solar_a", ElementType.Solar);
        private static readonly BattleUnitDefinition SolarB = Unit("solar_b", ElementType.Solar);
        private static readonly BattleUnitDefinition LunarA = Unit("lunar_a", ElementType.Lunar);
        private static readonly BattleUnitDefinition AstralA = Unit("astral_a", ElementType.Astral);
        private static readonly BattleUnitDefinition AstralB = Unit("astral_b", ElementType.Astral);
        private static readonly BattleUnitDefinition AstralC = Unit("astral_c", ElementType.Astral);

        [Test]
        public void Evaluate_Valid2x3Formation_ReturnsOkAndCounterStats()
        {
            // Enemy vanguard is Lunar at slot 1; Solar counters Lunar.
            var enemy = Team(At(1, LunarA), At(2, SolarA));
            var formation = new List<FormationEntry>
            {
                At(1, AstralA), At(2, AstralB), At(3, SolarA),
                At(4, SolarB), At(5, LunarA), At(6, AstralC)
            };

            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.Ok));
            Assert.That(report.IsValid, Is.True);
            Assert.That(report.TeamSize, Is.EqualTo(6));
            Assert.That(report.Placements, Has.Count.EqualTo(6));
            Assert.That(report.VanguardId, Is.EqualTo("lunar_a"));
            Assert.That(report.VanguardElement, Is.EqualTo(ElementType.Lunar));
            Assert.That(report.CounterElement, Is.EqualTo(ElementType.Solar));
            // Solar units in player team: slots 3,4 => 2
            Assert.That(report.CounterUnitCount, Is.EqualTo(2));
        }

        [Test]
        public void Evaluate_EmptyTeam_ReturnsEmptyTeam()
        {
            var enemy = Team(At(1, LunarA));
            var report = FormationPlacementService.Evaluate(Array.Empty<FormationEntry>(), enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.EmptyTeam));
            Assert.That(report.IsValid, Is.False);
            Assert.That(report.TeamSize, Is.Zero);
            Assert.That(report.Placements, Is.Empty);
        }

        [Test]
        public void Evaluate_TooManyUnits_ReturnsTooManyUnits()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry>
            {
                At(1, Unit("u1", ElementType.Solar)), At(2, Unit("u2", ElementType.Solar)),
                At(3, Unit("u3", ElementType.Solar)), At(4, Unit("u4", ElementType.Solar)),
                At(5, Unit("u5", ElementType.Solar)), At(6, Unit("u6", ElementType.Solar)),
                At(1, Unit("u7", ElementType.Solar))
            };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.TooManyUnits));
            Assert.That(report.IsValid, Is.False);
            Assert.That(report.TeamSize, Is.EqualTo(7));
        }

        [Test]
        public void Evaluate_InvalidSlotAbove6_ReturnsInvalidSlot()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry> { EntryWithRawSlot(7, SolarA) };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.InvalidSlot));
            Assert.That(report.IsValid, Is.False);
        }

        [Test]
        public void Evaluate_InvalidSlotBelow1_ReturnsInvalidSlot()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry> { EntryWithRawSlot(0, SolarA) };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.InvalidSlot));
            Assert.That(report.IsValid, Is.False);
        }

        [Test]
        public void Evaluate_DuplicateSlot_ReturnsDuplicateSlot()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry> { At(1, SolarA), At(1, AstralA) };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.DuplicateSlot));
            Assert.That(report.IsValid, Is.False);
        }

        [Test]
        public void Evaluate_DuplicateUnitId_ReturnsDuplicateUnit()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry> { At(1, SolarA), At(2, SolarA) };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.DuplicateUnit));
            Assert.That(report.IsValid, Is.False);
        }

        [Test]
        public void Evaluate_FormationNull_ThrowsArgumentNullException()
        {
            var enemy = Team(At(1, LunarA));
            Assert.Throws<ArgumentNullException>(() => FormationPlacementService.Evaluate(null, enemy));
        }

        [Test]
        public void Evaluate_EnemyNull_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => FormationPlacementService.Evaluate(
                new List<FormationEntry> { At(1, SolarA) }, null));
        }

        [Test]
        public void Evaluate_EnemyEmpty_ThrowsArgumentException()
        {
            var enemy = new BattleTeam(Array.Empty<FormationEntry>(), true);
            Assert.Throws<ArgumentException>(() => FormationPlacementService.Evaluate(
                new List<FormationEntry> { At(1, SolarA) }, enemy));
        }

        [Test]
        public void Evaluate_VanguardFallback_WhenNoFrontSlots()
        {
            // Enemy has no units in slots 1-3; vanguard falls back to first deployed unit (slot 4).
            var enemy = Team(At(4, LunarA), At(5, AstralA));
            var formation = new List<FormationEntry> { At(1, SolarA) };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.Ok));
            Assert.That(report.VanguardId, Is.EqualTo("lunar_a"));
            Assert.That(report.VanguardElement, Is.EqualTo(ElementType.Lunar));
            // Lunar is countered by Solar (CounterTo: Lunar -> Solar).
            Assert.That(report.CounterElement, Is.EqualTo(ElementType.Solar));
        }

        [Test]
        public void Evaluate_CounterStats_SolarVanguard_AstralCounter()
        {
            var enemy = Team(At(1, SolarA));
            var formation = new List<FormationEntry>
            {
                At(1, AstralA), At(2, AstralB), At(3, LunarA)
            };
            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.Ok));
            Assert.That(report.VanguardElement, Is.EqualTo(ElementType.Solar));
            Assert.That(report.CounterElement, Is.EqualTo(ElementType.Astral));
            Assert.That(report.CounterUnitCount, Is.EqualTo(2));
        }

        [Test]
        public void Evaluate_NullEntryInPlayerFormation_ReturnsInvalidSlotWithoutThrowing()
        {
            var enemy = Team(At(1, LunarA));
            var formation = new List<FormationEntry> { At(1, SolarA), null };

            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.InvalidSlot));
            Assert.That(report.IsValid, Is.False);
        }

        [Test]
        public void Evaluate_EnemyWithNullEntry_UsesRemainingUsableUnit()
        {
            var enemy = new BattleTeam(new FormationEntry[] { null, At(1, LunarA) }, true);
            var formation = new List<FormationEntry> { At(1, SolarA) };

            var report = FormationPlacementService.Evaluate(formation, enemy);

            Assert.That(report.Status, Is.EqualTo(PlacementStatus.Ok));
            Assert.That(report.VanguardId, Is.EqualTo("lunar_a"));
            Assert.That(report.CounterElement, Is.EqualTo(ElementType.Solar));
        }
    }
}