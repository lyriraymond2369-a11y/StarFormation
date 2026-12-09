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
            public int LinkCount; public float LinkBonus;
        }

        public BattleResult Simulate(BattleRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var player = BuildTeam(request.Player, BattleSide.Player, request.Rules.MaxDeployCount);
            var enemy = BuildTeam(request.Enemy, BattleSide.Enemy, 6);
            var events = new List<BattleEvent> { new BattleStartedEvent(request.Seed) };
            var rng = new Random(request.Seed);
            RecalculateChains(player, request.Player.EnableStarChains, request.Rules, 0, events);
            RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, 0, events);

            for (int turn = 1; turn <= request.Rules.MaxTurns; turn++)
            {
                events.Add(new TurnStartedEvent(turn));
                var actionOrder = player.Concat(enemy)
                    .Where(u => u.IsAlive)
                    .OrderByDescending(u => u.Definition.Speed)
                    .ThenBy(u => u.Slot)
                    .ThenBy(u => u.Side)
                    .ToList();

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
                        float centerMultiplier = actor.Slot == 2 ? 1f + request.Rules.CenterSlotEnergyBonus : 1f;
                        int gain = (int)Math.Round(request.Rules.EnergyPerAction * centerMultiplier, MidpointRounding.AwayFromZero);
                        actor.Energy = Math.Min(request.Rules.EnergyMax, actor.Energy + gain);
                    }
                    events.Add(new EnergyChangedEvent(turn, actor.Side, actor.Definition.Id, actor.Slot, beforeEnergy, actor.Energy));

                    float power = ultimate ? actor.Definition.UltimatePower : actor.Definition.NormalPower;
                    float counter = GetCounterMultiplier(actor.Definition.Element, target.Definition.Element, request.Rules);
                    float mitigation = request.Rules.DefenseSoftCap / (target.Definition.Defense + request.Rules.DefenseSoftCap);
                    double variance = 1d + ((rng.NextDouble() * 2d - 1d) * request.Rules.DamageVariance);
                    double rawDamage = actor.Definition.Attack * power * counter * (1f + actor.LinkBonus) * mitigation * variance;
                    int damage = Math.Max(1, (int)Math.Floor(rawDamage));
                    target.Hp = Math.Max(0, target.Hp - damage);
                    events.Add(new DamageEvent(turn, actor.Side, actor.Definition.Id, actor.Slot, target.Definition.Id, target.Slot,
                        damage, target.Hp, actor.Definition.Element, target.Definition.Element, actor.LinkBonus));
                    if (!target.IsAlive)
                    {
                        events.Add(new DeathEvent(turn, target.Side, target.Definition.Id, target.Slot));
                        RecalculateChains(player, request.Player.EnableStarChains, request.Rules, turn, events);
                        RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, turn, events);
                    }

                    if (enemy.All(u => !u.IsAlive))
                        return End(BattleOutcome.PlayerVictory, BattleEndReason.AllEnemiesDefeated, turn, events);
                    if (player.All(u => !u.IsAlive))
                        return End(BattleOutcome.PlayerDefeat, BattleEndReason.AllPlayersDefeated, turn, events);
                }

                RecalculateChains(player, request.Player.EnableStarChains, request.Rules, turn, events);
                RecalculateChains(enemy, request.Enemy.EnableStarChains, request.Rules, turn, events);
                events.Add(new TurnEndedEvent(turn));
            }
            return End(BattleOutcome.PlayerDefeat, BattleEndReason.TurnLimit, request.Rules.MaxTurns, events);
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

        private static void RecalculateChains(List<UnitState> team, bool enabled, BattleRules rules, int turn, List<BattleEvent> events)
        {
            var occupied = team.Where(u => u.IsAlive).ToDictionary(u => u.Slot, u => u.Definition.Element);
            StarChainResult result = StarChainCalculator.Calculate(occupied, enabled ? rules.BaseLinkBonus : 0f);
            foreach (UnitState unit in team.Where(u => u.IsAlive))
            {
                int oldCount = unit.LinkCount; float oldBonus = unit.LinkBonus;
                unit.LinkCount = result.LinkCounts[unit.Slot];
                unit.LinkBonus = result.AttackBonuses[unit.Slot];
                if (turn == 0 || oldCount != unit.LinkCount || Math.Abs(oldBonus - unit.LinkBonus) > 0.0001f)
                    events.Add(new StarChainChangedEvent(turn, unit.Side, unit.Slot, unit.LinkCount, unit.LinkBonus));
            }
        }

        private static float GetCounterMultiplier(ElementType attacker, ElementType defender, BattleRules rules)
        {
            bool counters = (attacker == ElementType.Solar && defender == ElementType.Lunar) ||
                            (attacker == ElementType.Lunar && defender == ElementType.Astral) ||
                            (attacker == ElementType.Astral && defender == ElementType.Solar);
            if (counters) return rules.CounterMultiplier;
            bool countered = (defender == ElementType.Solar && attacker == ElementType.Lunar) ||
                             (defender == ElementType.Lunar && attacker == ElementType.Astral) ||
                             (defender == ElementType.Astral && attacker == ElementType.Solar);
            return countered ? rules.CounteredMultiplier : 1f;
        }

        private static BattleResult End(BattleOutcome outcome, BattleEndReason reason, int turn, List<BattleEvent> events)
        {
            events.Add(new BattleEndedEvent(turn, outcome, reason));
            return new BattleResult(outcome, reason, turn, events);
        }
    }
}
