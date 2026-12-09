using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;
using UnityEngine;

namespace StarFormation.Tests
{
    public sealed class ParityTraceExportTests
    {
        [Test]
        public void ExportDeterministicZeroVarianceTrace()
        {
            BattleUnitDefinition Base(string id) => id switch
            {
                "solar_01" => new(id, "日·煌", ElementType.Solar, 760, 130, 40, 100),
                "solar_02" => new(id, "日·灼", ElementType.Solar, 830, 115, 50, 85),
                "lunar_01" => new(id, "月·潮", ElementType.Lunar, 1000, 85, 80, 55),
                "lunar_02" => new(id, "月·渊", ElementType.Lunar, 960, 92, 70, 65),
                "astral_01" => new(id, "星·芒", ElementType.Astral, 870, 105, 60, 78),
                _ => throw new ArgumentOutOfRangeException(nameof(id))
            };
            FormationEntry P(int slot, string id) => new(slot, BattleStatScaler.Scale(Base(id), 4));
            FormationEntry E(int slot, string id) => new(slot, BattleStatScaler.Scale(Base(id), 4, 0.95d));
            var request = new BattleRequest(
                new BattleTeam(new[] { P(1, "solar_01"), P(2, "solar_02"), P(4, "lunar_01") }, true),
                new BattleTeam(new[] { E(1, "lunar_01"), E(2, "lunar_02"), E(3, "astral_01") }, false),
                new BattleRules(damageVariance: 0d), 17);
            BattleResult result = new BattleSimulator().Simulate(request);
            string project = Directory.GetParent(Application.dataPath)!.FullName;
            string directory = Path.Combine(project, "Temp", "Parity");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "unity_trace.tsv");
            File.WriteAllLines(path, result.Events.Select(Serialize));
            Assert.That(File.Exists(path));
            Assert.That(result.Events.OfType<DamageEvent>(), Is.Not.Empty);
            TestContext.Out.WriteLine(path);
        }

        private static string Serialize(BattleEvent value)
        {
            string F(double number) => number.ToString("0.000000", CultureInfo.InvariantCulture);
            return value switch
            {
                BattleStartedEvent e => "START\t" + e.Seed + "\n" + string.Join("\n", e.Units.Select(u =>
                    $"SNAP\t{u.Side}\t{u.Slot}\t{u.UnitId}\t{u.MaxHp}\t{u.Attack}\t{u.Defense}\t{u.Speed}\t{u.InitialEnergy}\t{u.LinkCount}\t{F(u.LinkBonus)}")),
                TurnStartedEvent e => $"TURN_START\t{e.Turn}",
                ActionEvent e => $"ACTION\t{e.Turn}\t{e.Side}\t{e.ActorSlot}\t{e.TargetSlot}\t{e.IsUltimate}",
                EnergyChangedEvent e => $"ENERGY\t{e.Turn}\t{e.Side}\t{e.Slot}\t{e.Before}\t{e.After}",
                DamageEvent e => $"DAMAGE\t{e.Turn}\t{e.SourceSide}\t{e.SourceSlot}\t{e.TargetSlot}\t{e.Amount}\t{e.RemainingHp}\t{e.IsUltimate}\t{e.CounterRelation}\t{F(e.LinkBonus)}",
                DeathEvent e => $"DEATH\t{e.Turn}\t{e.Side}\t{e.Slot}",
                ChainBrokenEvent e => $"CHAIN_BREAK\t{e.Turn}\t{e.Side}\t{e.SlotA}\t{e.SlotB}",
                StarChainChangedEvent e => $"CHAIN_CHANGE\t{e.Turn}\t{e.Side}\t{e.Slot}\t{e.LinkCount}\t{F(e.AttackBonus)}",
                TurnEndedEvent e => $"TURN_END\t{e.Turn}",
                BattleEndedEvent e => $"END\t{e.Turn}\t{e.Outcome}\t{e.Reason}\t{e.Summary.PlayerTotalDamage}\t{e.Summary.EnemyTotalDamage}\t{F(e.Summary.PlayerLinkContributionPercent)}\t{e.Summary.PlayerSurvivors}\t{e.Summary.EnemySurvivors}",
                _ => throw new NotSupportedException(value.GetType().Name)
            };
        }
    }
}
