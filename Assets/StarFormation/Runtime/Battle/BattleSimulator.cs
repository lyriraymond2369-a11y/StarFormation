using System;
using System.Collections.Generic;
using System.Linq;
using StarFormation.Config;

namespace StarFormation.Battle
{
    public sealed class BattleSimulator
    {
        private sealed class UnitState
        {
            public BattleSide Side; public int Slot; public BattleUnitDefinition Definition;
            public int Hp; public int Energy; public bool IsAlive => Hp > 0;
            public int LinkCount; public double LinkBonus;
        }

        private sealed class Aggregate
        {
            public int PlayerDamage, EnemyDamage;
            public double PlayerLinkDamage, EnemyLinkDamage;
        }

        public BattleResult Simulate(BattleRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var player = BuildTeam(request.Player, BattleSide.Player, request.Rules.MaxDeployCount);
            var enemy = BuildTeam(request.Enemy, BattleSide.Enemy, 6);
            var events = new List<BattleEvent>();
            var aggregate = new Aggregate();
            var rng = new Random(request.Seed);
            var playerLinks = new HashSet<string>();
            var enemyLinks = new HashSet<string>();
            playerLinks = RecalculateChains(player, request.Player.EnableStarChains, request.Rules, 0, events, playerLinks, false);
            enemyLinks = RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, 0, events, enemyLinks, false);
            events.Insert(0, new BattleStartedEvent(request.Seed, Snapshot(player.Concat(enemy))));

            for (int turn = 1; turn <= request.Rules.MaxTurns; turn++)
            {
                events.Add(new TurnStartedEvent(turn));
                var actionOrder = player.Concat(enemy).Where(u => u.IsAlive)
                    .OrderByDescending(u => u.Definition.Speed).ThenBy(u => u.Slot).ThenBy(u => u.Side).ToList();

                foreach (UnitState actor in actionOrder)
                {
                    if (!actor.IsAlive) continue;
                    List<UnitState> opponents = actor.Side == BattleSide.Player ? enemy : player;
                    UnitState target = SelectFrontFirst(opponents);
                    if (target == null) break;

                    bool ultimate = actor.Energy >= request.Rules.EnergyMax;
                    events.Add(new ActionEvent(turn, actor.Side, actor.Definition.Id, actor.Slot,
                        target.Definition.Id, target.Slot, ultimate));
                    int beforeEnergy = actor.Energy;
                    if (ultimate) actor.Energy = 0;
                    else
                    {
                        double centerMultiplier = actor.Slot == 2 ? 1d + request.Rules.CenterSlotEnergyBonus : 1d;
                        int gain = (int)Math.Floor(request.Rules.EnergyPerAction * centerMultiplier);
                        actor.Energy = Math.Min(request.Rules.EnergyMax, actor.Energy + gain);
                    }
                    events.Add(new EnergyChangedEvent(turn, actor.Side, actor.Definition.Id, actor.Slot, beforeEnergy, actor.Energy));

                    double power = ultimate ? actor.Definition.UltimatePower : actor.Definition.NormalPower;
                    CounterRelation relation = GetCounterRelation(actor.Definition.Element, target.Definition.Element);
                    double counter = relation == CounterRelation.Advantage ? request.Rules.CounterMultiplier :
                        relation == CounterRelation.Countered ? request.Rules.CounteredMultiplier : 1d;
                    double mitigation = request.Rules.DefenseSoftCap / (target.Definition.Defense + request.Rules.DefenseSoftCap);
                    double variance = 1d + ((rng.NextDouble() * 2d - 1d) * request.Rules.DamageVariance);
                    double rawDamage = actor.Definition.Attack * power * counter * (1d + actor.LinkBonus) * mitigation * variance;
                    int damage = Math.Max(1, (int)Math.Floor(rawDamage));
                    target.Hp = Math.Max(0, target.Hp - damage);
                    events.Add(new DamageEvent(turn, actor.Side, actor.Definition.Id, actor.Slot, target.Definition.Id, target.Slot,
                        damage, target.Hp, actor.Definition.Element, target.Definition.Element, ultimate, relation, actor.LinkBonus, variance));
                    AddDamage(aggregate, actor.Side, damage, actor.LinkBonus);

                    if (!target.IsAlive)
                    {
                        events.Add(new DeathEvent(turn, target.Side, target.Definition.Id, target.Slot));
                        playerLinks = RecalculateChains(player, request.Player.EnableStarChains, request.Rules, turn, events, playerLinks, true);
                        enemyLinks = RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, turn, events, enemyLinks, true);
                    }

                    if (enemy.All(u => !u.IsAlive))
                        return End(BattleOutcome.PlayerVictory, BattleEndReason.AllEnemiesDefeated, turn, events, aggregate, player, enemy);
                    if (player.All(u => !u.IsAlive))
                        return End(BattleOutcome.PlayerDefeat, BattleEndReason.AllPlayersDefeated, turn, events, aggregate, player, enemy);
                }

                playerLinks = RecalculateChains(player, request.Player.EnableStarChains, request.Rules, turn, events, playerLinks, true);
                enemyLinks = RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, turn, events, enemyLinks, true);
                events.Add(new TurnEndedEvent(turn));
            }
            return End(BattleOutcome.PlayerDefeat, BattleEndReason.TurnLimit, request.Rules.MaxTurns, events, aggregate, player, enemy);
        }

        public static CounterRelation GetCounterRelation(ElementType attacker, ElementType defender)
        {
            if ((attacker == ElementType.Solar && defender == ElementType.Lunar) ||
                (attacker == ElementType.Lunar && defender == ElementType.Astral) ||
                (attacker == ElementType.Astral && defender == ElementType.Solar)) return CounterRelation.Advantage;
            if (attacker == defender) return CounterRelation.Neutral;
            return CounterRelation.Countered;
        }

        private static List<UnitState> BuildTeam(BattleTeam team, BattleSide side, int maxCount)
        {
            if (team == null || team.Formation == null || team.Formation.Count == 0)
                throw new ArgumentException($"{side} formation must contain at least one unit.");
            if (team.Formation.Count > maxCount) throw new ArgumentException($"{side} exceeds deploy limit {maxCount}.");
            if (team.Formation.Select(e => e.Slot).Distinct().Count() != team.Formation.Count)
                throw new ArgumentException($"{side} formation contains duplicate slots.");
            if (team.Formation.Select(e => e.Unit.Id).Distinct().Count() != team.Formation.Count)
                throw new ArgumentException($"{side} formation contains duplicate spirit ids.");
            return team.Formation.Select(e => new UnitState
            { Side = side, Slot = e.Slot, Definition = e.Unit, Hp = e.Unit.MaxHp }).ToList();
        }

        private static UnitState SelectFrontFirst(IEnumerable<UnitState> opponents)
        {
            UnitState front = opponents.Where(u => u.IsAlive && u.Slot <= 3).OrderBy(u => u.Slot).FirstOrDefault();
            return front ?? opponents.Where(u => u.IsAlive).OrderBy(u => u.Slot).FirstOrDefault();
        }

        private static HashSet<string> RecalculateChains(List<UnitState> team, bool enabled, BattleRules rules, int turn,
            List<BattleEvent> events, HashSet<string> previousLinks, bool emitBreaks)
        {
            var occupied = team.Where(u => u.IsAlive).ToDictionary(u => u.Slot, u => u.Definition.Element);
            StarChainResult result = enabled
                ? StarChainCalculator.Calculate(occupied, rules.BaseLinkBonus)
                : new StarChainResult(Array.Empty<StarChainLink>(),
                    occupied.Keys.ToDictionary(slot => slot, _ => 0),
                    occupied.Keys.ToDictionary(slot => slot, _ => 0d));
            var currentLinks = new HashSet<string>(result.Links.Select(l => Key(l.SlotA, l.SlotB)));
            if (emitBreaks)
            {
                BattleSide side = team[0].Side;
                foreach (string removed in previousLinks.Except(currentLinks))
                {
                    string[] values = removed.Split('-');
                    events.Add(new ChainBrokenEvent(turn, side, int.Parse(values[0]), int.Parse(values[1])));
                }
            }
            foreach (UnitState unit in team.Where(u => u.IsAlive))
            {
                int oldCount = unit.LinkCount; double oldBonus = unit.LinkBonus;
                unit.LinkCount = result.LinkCounts[unit.Slot]; unit.LinkBonus = result.AttackBonuses[unit.Slot];
                if (turn == 0 || oldCount != unit.LinkCount || Math.Abs(oldBonus - unit.LinkBonus) > 0.0000001d)
                    events.Add(new StarChainChangedEvent(turn, unit.Side, unit.Slot, unit.LinkCount, unit.LinkBonus));
            }
            return currentLinks;
        }

        private static string Key(int a, int b) => a < b ? $"{a}-{b}" : $"{b}-{a}";

        private static IReadOnlyList<BattleUnitSnapshot> Snapshot(IEnumerable<UnitState> units) => units
            .OrderBy(u => u.Side).ThenBy(u => u.Slot)
            .Select(u => new BattleUnitSnapshot(u.Side, u.Definition.Id, u.Definition.DisplayName, u.Slot,
                u.Definition.Element, u.Definition.MaxHp, u.Definition.Attack, u.Definition.Defense,
                u.Definition.Speed, u.Energy, u.LinkCount, u.LinkBonus)).ToList();

        private static void AddDamage(Aggregate aggregate, BattleSide side, int damage, double linkBonus)
        {
            double contribution = damage * linkBonus / (1d + linkBonus);
            if (side == BattleSide.Player) { aggregate.PlayerDamage += damage; aggregate.PlayerLinkDamage += contribution; }
            else { aggregate.EnemyDamage += damage; aggregate.EnemyLinkDamage += contribution; }
        }

        private static BattleResult End(BattleOutcome outcome, BattleEndReason reason, int turn, List<BattleEvent> events,
            Aggregate aggregate, List<UnitState> player, List<UnitState> enemy)
        {
            var summary = new BattleSummary(aggregate.PlayerDamage, aggregate.EnemyDamage,
                aggregate.PlayerDamage == 0 ? 0d : aggregate.PlayerLinkDamage / aggregate.PlayerDamage,
                aggregate.EnemyDamage == 0 ? 0d : aggregate.EnemyLinkDamage / aggregate.EnemyDamage,
                player.Count(u => u.IsAlive), enemy.Count(u => u.IsAlive));
            events.Add(new BattleEndedEvent(turn, outcome, reason, summary));
            return new BattleResult(outcome, reason, turn, events, summary);
        }
    }
}
