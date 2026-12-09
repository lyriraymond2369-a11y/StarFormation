using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarFormation.Battle;
using StarFormation.Config;
using UnityEditor;

namespace StarFormation.Tests
{
    public sealed class BattleSimulatorTests
    {
        private static BattleUnitDefinition Unit(string id, ElementType element = ElementType.Solar,
            int hp = 1000, int attack = 100, int defense = 50, int speed = 50, float ultimate = 2.0f)
            => new(id, id, element, hp, attack, defense, speed, 1f, ultimate);
        private static BattleTeam Team(params FormationEntry[] entries) => new(entries);
        private static FormationEntry At(int slot, BattleUnitDefinition unit) => new(slot, unit);

        [Test]
        public void DefaultScriptableObjectConfigs_AreCompleteAndValid()
        {
            string[] spiritGuids = AssetDatabase.FindAssets("t:StarSpiritConfig", new[] { "Assets/StarFormation/Configs" });
            Assert.That(spiritGuids, Has.Length.EqualTo(6));
            foreach (string guid in spiritGuids)
            {
                var spirit = AssetDatabase.LoadAssetAtPath<StarSpiritConfig>(AssetDatabase.GUIDToAssetPath(guid));
                Assert.DoesNotThrow(spirit.ValidateOrThrow, spirit.name);
                Assert.DoesNotThrow(() => spirit.ToBattleDefinition(), spirit.name);
            }
            var global = AssetDatabase.LoadAssetAtPath<BattleGlobalConfig>("Assets/StarFormation/Configs/Battle/BattleGlobalConfig.asset");
            Assert.That(global, Is.Not.Null);
            Assert.DoesNotThrow(() => global.ToRules());
        }

        [Test]
        public void FixedSeed_ProducesIdenticalEventStream()
        {
            var request = new BattleRequest(Team(At(1, Unit("p", attack: 120))), Team(At(1, Unit("e"))), new BattleRules(), 42);
            BattleResult a = new BattleSimulator().Simulate(request);
            BattleResult b = new BattleSimulator().Simulate(request);
            CollectionAssert.AreEqual(a.Events.Select(Describe), b.Events.Select(Describe));
        }

        [Test]
        public void FrontRow_AlwaysTakesDamageBeforeBackRow()
        {
            var player = Team(At(1, Unit("attacker", attack: 200, speed: 100)));
            var enemy = Team(At(1, Unit("front", hp: 500)), At(4, Unit("back", hp: 500)));
            var result = new BattleSimulator().Simulate(new BattleRequest(player, enemy, new BattleRules(damageVariance: 0), 1));
            var enemyHits = result.Events.OfType<DamageEvent>().Where(e => e.SourceSide == BattleSide.Player).ToList();
            int firstBackHit = enemyHits.FindIndex(e => e.TargetId == "back");
            Assert.That(firstBackHit, Is.GreaterThan(0));
            Assert.That(enemyHits.Take(firstBackHit).All(e => e.TargetId == "front"));
            Assert.That(result.Events.OfType<DeathEvent>().Any(e => e.UnitId == "front"));
        }

        [Test]
        public void Energy_FourNormalActionsThenUltimate_AndCenterGainsBonus()
        {
            var rules = new BattleRules(damageVariance: 0, maxTurns: 8);
            var player = Team(At(1, Unit("normal", hp: 10000, attack: 10, speed: 100)), At(2, Unit("center", hp: 10000, attack: 10, speed: 90)));
            var enemy = Team(At(1, Unit("wall", hp: 100000, attack: 1, defense: 1000, speed: 1)));
            var result = new BattleSimulator().Simulate(new BattleRequest(player, enemy, rules, 7));
            var actions = result.Events.OfType<ActionEvent>().Where(e => e.ActorId == "normal").Take(5).ToList();
            CollectionAssert.AreEqual(new[] { false, false, false, false, true }, actions.Select(a => a.IsUltimate));
            Assert.That(result.Events.OfType<EnergyChangedEvent>().First(e => e.UnitId == "center").After, Is.EqualTo(30));
            Assert.That(result.Events.OfType<EnergyChangedEvent>().First(e => e.UnitId == "normal").After, Is.EqualTo(25));
        }

        [Test]
        public void StarChains_OrthogonalStackAndDiagonalDoesNotLink()
        {
            var orthogonal = StarChainCalculator.Calculate(new Dictionary<int, ElementType>
            { [1] = ElementType.Solar, [2] = ElementType.Solar, [4] = ElementType.Solar }, 0.08f);
            Assert.That(orthogonal.LinkCounts[1], Is.EqualTo(2));
            Assert.That(orthogonal.AttackBonuses[1], Is.EqualTo(0.16f).Within(0.0001f));
            Assert.That(orthogonal.AttackBonuses[2], Is.EqualTo(0.08f).Within(0.0001f));
            var diagonal = StarChainCalculator.Calculate(new Dictionary<int, ElementType>
            { [1] = ElementType.Solar, [5] = ElementType.Solar }, 0.08f);
            Assert.That(diagonal.Links, Is.Empty);
        }

        [Test]
        public void Death_BreaksChainAtTurnEndForNextTurn()
        {
            var glass = Unit("glass", hp: 1, attack: 10, speed: 1);
            var survivor = Unit("survivor", hp: 1000, attack: 10, speed: 1);
            var killer = Unit("killer", hp: 1000, attack: 1000, speed: 100);
            var result = new BattleSimulator().Simulate(new BattleRequest(
                Team(At(1, glass), At(2, survivor)), Team(At(1, killer)), new BattleRules(damageVariance: 0), 2));
            var broken = result.Events.OfType<StarChainChangedEvent>()
                .FirstOrDefault(e => e.Side == BattleSide.Player && e.Slot == 2 && e.Turn == 1);
            Assert.That(broken, Is.Not.Null);
            Assert.That(broken.LinkCount, Is.Zero);
            Assert.That(broken.AttackBonus, Is.Zero);
        }

        [Test]
        public void TurnLimit_IsPlayerDefeatAtExactlyThirtyTurns()
        {
            var tank = Unit("tank", hp: 1000000, attack: 1, defense: 100000, speed: 10);
            var result = new BattleSimulator().Simulate(new BattleRequest(Team(At(1, tank)), Team(At(1, tank)), new BattleRules(damageVariance: 0, maxTurns: 30), 9));
            Assert.That(result.Outcome, Is.EqualTo(BattleOutcome.PlayerDefeat));
            Assert.That(result.EndReason, Is.EqualTo(BattleEndReason.TurnLimit));
            Assert.That(result.Turns, Is.EqualTo(30));
            Assert.That(result.Events.OfType<TurnStartedEvent>().Count(), Is.EqualTo(30));
        }

        [Test]
        public void MultiFormationSimulation_PrintsDeterministicSummary()
        {
            var solar1 = Unit("solar1", ElementType.Solar, 760, 130, 40, 100);
            var solar2 = Unit("solar2", ElementType.Solar, 830, 115, 50, 85);
            var lunar1 = Unit("lunar1", ElementType.Lunar, 1000, 85, 80, 55);
            var lunar2 = Unit("lunar2", ElementType.Lunar, 960, 92, 70, 65);
            var astral1 = Unit("astral1", ElementType.Astral, 870, 105, 60, 78);
            var astral2 = Unit("astral2", ElementType.Astral, 850, 110, 55, 90);
            var formations = new Dictionary<string, BattleTeam>
            {
                ["SolarChain"] = Team(At(1, solar1), At(2, solar2), At(4, lunar1)),
                ["Mixed"] = Team(At(1, solar1), At(2, lunar1), At(4, astral1)),
                ["AstralChain"] = Team(At(1, astral1), At(2, astral2), At(4, solar1))
            };
            var enemies = new Dictionary<string, BattleTeam>
            {
                ["SolarFront"] = Team(At(1, solar1), At(2, solar2), At(3, lunar1)),
                ["LunarFront"] = Team(At(1, lunar1), At(2, lunar2), At(3, astral1)),
                ["MixedFront"] = Team(At(1, solar1), At(2, lunar1), At(3, astral1))
            };
            var rules = new BattleRules();
            foreach (var player in formations)
            foreach (var enemy in enemies)
            {
                int wins = 0, turns = 0;
                for (int seed = 0; seed < 20; seed++)
                {
                    BattleResult result = new BattleSimulator().Simulate(new BattleRequest(player.Value, enemy.Value, rules, seed));
                    if (result.Outcome == BattleOutcome.PlayerVictory) wins++;
                    turns += result.Turns;
                }
                TestContext.Out.WriteLine($"{player.Key} vs {enemy.Key}: wins={wins}/20, avgTurns={turns / 20f:0.0}");
            }
            BattleResult sample = new BattleSimulator().Simulate(new BattleRequest(
                formations["SolarChain"], enemies["MixedFront"], rules, 0));
            TestContext.Out.WriteLine("Sample SolarChain vs MixedFront, seed=0:");
            foreach (BattleEvent battleEvent in sample.Events.Take(18))
                TestContext.Out.WriteLine("  " + Describe(battleEvent));
            Assert.Pass();
        }

        private static string Describe(BattleEvent e) => e switch
        {
            DamageEvent d => $"D:{d.Turn}:{d.SourceId}@{d.SourceSlot}:{d.TargetId}@{d.TargetSlot}:{d.Amount}:{d.RemainingHp}",
            ActionEvent a => $"A:{a.Turn}:{a.ActorId}:{a.TargetId}:{a.IsUltimate}",
            EnergyChangedEvent n => $"E:{n.Turn}:{n.UnitId}:{n.Before}:{n.After}",
            DeathEvent d => $"X:{d.Turn}:{d.UnitId}",
            BattleEndedEvent b => $"B:{b.Turn}:{b.Outcome}:{b.Reason}",
            _ => $"{e.GetType().Name}:{e.Turn}"
        };
    }
}
