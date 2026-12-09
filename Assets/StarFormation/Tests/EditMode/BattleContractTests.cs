using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;

namespace StarFormation.Tests
{
    public sealed class BattleContractTests
    {
        private static BattleUnitDefinition Unit(string id, ElementType element, int hp, int attack, int defense, int speed)
            => new(id, id, element, hp, attack, defense, speed, 1d, 2d);
        private static FormationEntry At(int slot, BattleUnitDefinition unit) => new(slot, unit);
        private static BattleTeam Team(params FormationEntry[] entries) => new(entries);

        [Test]
        public void StatScaling_UsesSequentialFloor_AndNeverScalesSpeed()
        {
            var baseUnit = Unit("solar_01", ElementType.Solar, 760, 130, 40, 100);
            BattleUnitDefinition level5 = BattleStatScaler.Scale(baseUnit, 5);
            Assert.That(level5.MaxHp, Is.EqualTo(1124));
            Assert.That(level5.Attack, Is.EqualTo(192));
            Assert.That(level5.Defense, Is.EqualTo(59));
            BattleUnitDefinition enemy = BattleStatScaler.Scale(baseUnit, 5, 0.95d);
            Assert.That(enemy.MaxHp, Is.EqualTo(1067));
            Assert.That(enemy.Attack, Is.EqualTo(182));
            Assert.That(enemy.Defense, Is.EqualTo(56));
            Assert.That(enemy.Speed, Is.EqualTo(100));
        }

        [Test]
        public void EventContract_ContainsSnapshotsDamageFlagsChainBreakAndSummary()
        {
            var linkedA = Unit("solar_a", ElementType.Solar, 1, 20, 0, 1);
            var linkedB = Unit("solar_b", ElementType.Solar, 1000, 20, 0, 1);
            var killer = Unit("astral_killer", ElementType.Astral, 1000, 1000, 0, 100);
            BattleResult result = new BattleSimulator().Simulate(new BattleRequest(
                Team(At(1, linkedA), At(2, linkedB)), Team(At(1, killer)), new BattleRules(damageVariance: 0d), 5));

            BattleStartedEvent start = result.Events.OfType<BattleStartedEvent>().Single();
            Assert.That(start.Units, Has.Count.EqualTo(3));
            Assert.That(start.Units.Single(u => u.UnitId == "solar_a").LinkBonus, Is.EqualTo(0.2d));
            DamageEvent damage = result.Events.OfType<DamageEvent>().First();
            Assert.That(damage.CounterRelation, Is.EqualTo(CounterRelation.Advantage));
            Assert.That(damage.IsUltimate, Is.False);
            Assert.That(damage.VarianceMultiplier, Is.EqualTo(1d));
            Assert.That(result.Events.OfType<ChainBrokenEvent>().Any(e => e.Side == BattleSide.Player && e.SlotA == 1 && e.SlotB == 2));
            Assert.That(result.Summary.EnemyTotalDamage, Is.GreaterThan(0));
            Assert.That(result.Summary.PlayerSurvivors, Is.EqualTo(0));
            Assert.That(result.Events.OfType<BattleEndedEvent>().Single().Summary, Is.SameAs(result.Summary));
        }

        [Test]
        public void UltimateDamageEvent_IsMarkedAndSummaryAggregatesLinkContribution()
        {
            var attacker = Unit("solar_a", ElementType.Solar, 10000, 20, 0, 100);
            var partner = Unit("solar_b", ElementType.Solar, 10000, 20, 0, 90);
            var wall = Unit("lunar_wall", ElementType.Lunar, 100000, 1, 1000, 1);
            BattleResult result = new BattleSimulator().Simulate(new BattleRequest(
                Team(At(1, attacker), At(2, partner)), Team(At(1, wall)), new BattleRules(damageVariance: 0d, maxTurns: 6), 0));
            Assert.That(result.Events.OfType<DamageEvent>().Any(e => e.SourceId == "solar_a" && e.IsUltimate));
            Assert.That(result.Summary.PlayerTotalDamage, Is.EqualTo(result.Events.OfType<DamageEvent>()
                .Where(e => e.SourceSide == BattleSide.Player).Sum(e => e.Amount)));
            Assert.That(result.Summary.PlayerLinkContributionPercent, Is.GreaterThan(0d));
            Assert.That(double.IsNaN(result.Summary.PlayerLinkContributionPercent), Is.False);
        }

        [Test]
        public void InsightModels_ExposeVanguardCounterAndRoundsSavedCopy()
        {
            var solarA = Unit("solar_a", ElementType.Solar, 760, 130, 40, 100);
            var solarB = Unit("solar_b", ElementType.Solar, 830, 115, 50, 85);
            var lunar = Unit("lunar", ElementType.Lunar, 1000, 85, 80, 55);
            BattleTeam player = Team(At(1, solarA), At(2, solarB), At(4, lunar));
            BattleTeam enemy = Team(At(1, lunar), At(2, solarA));
            VanguardCounterInsight insight = BattleInsightCalculator.BuildVanguardInsight(player, enemy);
            Assert.That(insight.CounterElement, Is.EqualTo(ElementType.Solar));
            Assert.That(insight.CounterUnitCount, Is.EqualTo(2));
            Assert.That(insight.FormationLabel, Is.EqualTo("本队克制敌方先锋：2 / 3"));
            Assert.That(insight.TutorialPrompt, Does.Contain("敌方先锋"));

            var request = new BattleRequest(player, enemy, new BattleRules(), 0);
            BattleResult result = new BattleSimulator().Simulate(request);
            SettlementInsight settlement = BattleInsightCalculator.BuildSettlementInsight(request, result);
            Assert.That(settlement.RoundsSavedByChains, Is.GreaterThanOrEqualTo(0));
            Assert.That(settlement.ChainEfficiencyLabel, Does.StartWith("本场星链节省约"));
        }
    }
}
