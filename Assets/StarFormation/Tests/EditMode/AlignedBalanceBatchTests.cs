using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;

namespace StarFormation.Tests
{
    public sealed class AlignedBalanceBatchTests
    {
        private sealed class BatchStats
        {
            public int Wins, Losses, Timeouts, MinTurns = int.MaxValue, MaxTurns;
            public long TotalTurns, ElapsedTicks;
            public double LinkContributionSum;
        }

        private static readonly Dictionary<string, BattleUnitDefinition> Base = new()
        {
            ["solar_01"] = new("solar_01", "日·煌", ElementType.Solar, 760, 130, 40, 100),
            ["solar_02"] = new("solar_02", "日·灼", ElementType.Solar, 830, 115, 50, 85),
            ["lunar_01"] = new("lunar_01", "月·潮", ElementType.Lunar, 1000, 85, 80, 55),
            ["lunar_02"] = new("lunar_02", "月·渊", ElementType.Lunar, 960, 92, 70, 65),
            ["astral_01"] = new("astral_01", "星·芒", ElementType.Astral, 870, 105, 60, 78),
            ["astral_02"] = new("astral_02", "星·轨", ElementType.Astral, 850, 110, 55, 90)
        };

        private static BattleUnitDefinition AtLevel(string id, int level, float statScale = 1f)
        {
            BattleUnitDefinition value = Base[id];
            float growth = 1f + 0.12f * (level - 1);
            return new BattleUnitDefinition(value.Id, value.DisplayName, value.Element,
                Math.Max(1, (int)Math.Floor(value.MaxHp * growth * statScale)),
                Math.Max(1, (int)Math.Floor(value.Attack * growth * statScale)),
                Math.Max(0, (int)Math.Floor(value.Defense * growth * statScale)),
                value.Speed, 1f, 2f);
        }

        private static BattleTeam Team(int level, bool chains, params (int slot, string id)[] entries)
            => new(entries.Select(e => new FormationEntry(e.slot, AtLevel(e.id, level))).ToArray(), chains);

        private static BattleTeam Enemy(int level, float scale, params (int slot, string id)[] entries)
            => new(entries.Select(e => new FormationEntry(e.slot, AtLevel(e.id, level, scale))).ToArray(), true);

        [Test]
        public void DamageExample_AlignedRuleProduces181()
        {
            var attacker = new BattleUnitDefinition("example_solar", "日·煌 Lv5", ElementType.Solar, 1125, 192, 59, 100);
            var defender = new BattleUnitDefinition("example_lunar", "月·潮 Lv5", ElementType.Lunar, 1480, 126, 118, 55);
            var result = new BattleSimulator().Simulate(new BattleRequest(
                new BattleTeam(new[] { new FormationEntry(1, attacker) }),
                new BattleTeam(new[] { new FormationEntry(1, defender) }),
                new BattleRules(damageVariance: 0f, maxTurns: 1), 0));
            DamageEvent first = result.Events.OfType<DamageEvent>().First(e => e.SourceSide == BattleSide.Player);
            Assert.That(first.Amount, Is.EqualTo(181));
        }

        [Test]
        public void BatchSimulation_AlignedDeepSeekValues()
        {
            const int samples = 1000;
            var rules = new BattleRules();
            Run("S1-1 expected", Team(1, true, (1, "solar_01")), Enemy(1, 0.70f, (1, "solar_02")), rules, samples);
            Run("S1-2 expected", Team(2, true, (1, "solar_01"), (2, "lunar_01")), Enemy(2, 0.80f, (1, "solar_02"), (2, "astral_01")), rules, samples);
            Run("S1-3 linked", Team(3, true, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), Enemy(3, 0.90f, (1, "solar_01"), (2, "astral_02"), (3, "lunar_02")), rules, samples);
            Run("S1-3 same formation chain OFF", Team(3, false, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), Enemy(3, 0.90f, (1, "solar_01"), (2, "astral_02"), (3, "lunar_02")), rules, samples);

            BattleTeam s14Enemy = Enemy(4, 0.95f, (1, "lunar_01"), (2, "lunar_02"), (3, "astral_01"));
            Run("S1-4 two counters linked", Team(4, true, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), s14Enemy, rules, samples);
            Run("S1-4 same formation chain OFF", Team(4, false, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), s14Enemy, rules, samples);
            Run("S1-4 one counter mixed", Team(4, true, (1, "solar_01"), (2, "lunar_01"), (4, "astral_01")), s14Enemy, rules, samples);
            Run("S1-4 zero counter astral pair", Team(4, true, (1, "astral_01"), (2, "astral_02"), (4, "lunar_01")), s14Enemy, rules, samples);

            BattleTeam s15Enemy = Enemy(5, 0.95f, (1, "astral_01"), (2, "solar_01"), (3, "lunar_01"));
            Run("S1-5 two lunar linked", Team(5, true, (1, "lunar_01"), (2, "lunar_02"), (4, "solar_01")), s15Enemy, rules, samples);
            Run("S1-5 same formation chain OFF", Team(5, false, (1, "lunar_01"), (2, "lunar_02"), (4, "solar_01")), s15Enemy, rules, samples);
            Run("S1-5 wrong solar pair", Team(5, true, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), s15Enemy, rules, samples);
            Run("S1-5 astral pair", Team(5, true, (1, "astral_01"), (2, "astral_02"), (4, "lunar_01")), s15Enemy, rules, samples);

            Run("EXTREME Lv15 lunar mirror", Team(15, true, (1, "lunar_01"), (2, "lunar_02"), (4, "solar_01")),
                Enemy(15, 1f, (1, "lunar_01"), (2, "lunar_02"), (4, "solar_01")), rules, samples);
        }

        [Test]
        public void FinalStageAcceptance_UsesCounterVanguardCriteria()
        {
            const int samples = 120;
            var rules = new BattleRules();
            BattleTeam s14Enemy = Enemy(4, 0.95f, (1, "lunar_01"), (2, "lunar_02"), (3, "astral_01"));
            var s14Layouts = new[]
            {
                Team(4, true, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")),
                Team(4, true, (1, "solar_01"), (3, "solar_02"), (5, "lunar_01")),
                Team(4, true, (1, "solar_01"), (2, "lunar_01"), (5, "solar_02"))
            };
            Assert.That(s14Layouts.All(team => Wins(team, s14Enemy, rules, samples) == samples), Is.True,
                "S1-4 two Solar counters must win in all three audited layouts.");
            Assert.That(Wins(Team(4, true, (1, "solar_01"), (2, "lunar_01"), (4, "astral_01")), s14Enemy, rules, samples), Is.LessThanOrEqualTo(48));
            Assert.That(Wins(Team(4, true, (1, "astral_01"), (2, "astral_02"), (4, "lunar_01")), s14Enemy, rules, samples), Is.Zero);

            BattleTeam s15Enemy = Enemy(5, 0.95f, (1, "astral_01"), (2, "solar_01"), (3, "lunar_01"));
            Assert.That(Wins(Team(5, true, (1, "lunar_01"), (2, "lunar_02"), (4, "solar_01")), s15Enemy, rules, samples), Is.EqualTo(samples));
            Assert.That(Wins(Team(5, true, (1, "astral_01"), (2, "astral_02"), (4, "lunar_01")), s15Enemy, rules, samples), Is.EqualTo(samples));
            Assert.That(Wins(Team(5, true, (1, "solar_01"), (2, "solar_02"), (4, "lunar_01")), s15Enemy, rules, samples), Is.LessThanOrEqualTo(48));
        }

        private static int Wins(BattleTeam player, BattleTeam enemy, BattleRules rules, int samples)
        {
            int wins = 0;
            for (int seed = 0; seed < samples; seed++)
                if (new BattleSimulator().Simulate(new BattleRequest(player, enemy, rules, seed)).Outcome == BattleOutcome.PlayerVictory) wins++;
            return wins;
        }

        private static void Run(string label, BattleTeam player, BattleTeam enemy, BattleRules rules, int samples)
        {
            var stats = new BatchStats();
            var stopwatch = Stopwatch.StartNew();
            for (int seed = 0; seed < samples; seed++)
            {
                BattleResult result = new BattleSimulator().Simulate(new BattleRequest(player, enemy, rules, seed));
                if (result.Outcome == BattleOutcome.PlayerVictory) stats.Wins++; else stats.Losses++;
                if (result.EndReason == BattleEndReason.TurnLimit) stats.Timeouts++;
                stats.TotalTurns += result.Turns;
                stats.MinTurns = Math.Min(stats.MinTurns, result.Turns);
                stats.MaxTurns = Math.Max(stats.MaxTurns, result.Turns);
                DamageEvent[] playerDamage = result.Events.OfType<DamageEvent>().Where(e => e.SourceSide == BattleSide.Player).ToArray();
                double totalDamage = playerDamage.Sum(e => (double)e.Amount);
                double linkDamage = playerDamage.Sum(e => e.Amount * e.LinkBonus / (1d + e.LinkBonus));
                stats.LinkContributionSum += totalDamage <= 0 ? 0 : linkDamage / totalDamage;
            }
            stopwatch.Stop(); stats.ElapsedTicks = stopwatch.ElapsedTicks;
            double elapsedMs = stats.ElapsedTicks * 1000d / Stopwatch.Frequency;
            TestContext.Out.WriteLine($"{label}|W={stats.Wins}/{samples}|L={stats.Losses}|TO={stats.Timeouts}|" +
                $"turns={stats.TotalTurns / (double)samples:0.00}[{stats.MinTurns},{stats.MaxTurns}]|" +
                $"link={stats.LinkContributionSum / samples:P2}|cpu={elapsedMs:0.00}ms|perBattle={elapsedMs / samples:0.0000}ms");
        }
    }
}
