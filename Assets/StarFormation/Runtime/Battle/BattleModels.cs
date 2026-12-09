using System;
using System.Collections.Generic;
using StarFormation.Config;

namespace StarFormation.Battle
{
    public enum BattleSide { Player, Enemy }
    public enum BattleOutcome { PlayerVictory, PlayerDefeat }
    public enum BattleEndReason { AllEnemiesDefeated, AllPlayersDefeated, TurnLimit }
    public enum CounterRelation { Countered = -1, Neutral = 0, Advantage = 1 }

    public sealed class BattleRules
    {
        public double CounterMultiplier { get; }
        public double CounteredMultiplier { get; }
        public int EnergyPerAction { get; }
        public int EnergyMax { get; }
        public double DefenseSoftCap { get; }
        public double DamageVariance { get; }
        public int MaxTurns { get; }
        public double BaseLinkBonus { get; }
        public double CenterSlotEnergyBonus { get; }
        public int MaxDeployCount { get; }

        public BattleRules(double counterMultiplier = 1.5d, double counteredMultiplier = 0.75d,
            int energyPerAction = 25, int energyMax = 100, double defenseSoftCap = 200d,
            double damageVariance = 0.05d, int maxTurns = 30, double baseLinkBonus = 0.20d,
            double centerSlotEnergyBonus = 0.20d, int maxDeployCount = 3)
        {
            if (counterMultiplier <= 0 || counteredMultiplier <= 0 || energyPerAction <= 0 || energyMax <= 0 ||
                defenseSoftCap <= 0 || damageVariance < 0 || damageVariance > 1 || maxTurns <= 0 ||
                baseLinkBonus < 0 || centerSlotEnergyBonus < 0 || maxDeployCount < 1 || maxDeployCount > 6)
                throw new ArgumentOutOfRangeException(nameof(counterMultiplier), "Battle rules contain invalid values.");
            CounterMultiplier = counterMultiplier;
            CounteredMultiplier = counteredMultiplier;
            EnergyPerAction = energyPerAction;
            EnergyMax = energyMax;
            DefenseSoftCap = defenseSoftCap;
            DamageVariance = damageVariance;
            MaxTurns = maxTurns;
            BaseLinkBonus = baseLinkBonus;
            CenterSlotEnergyBonus = centerSlotEnergyBonus;
            MaxDeployCount = maxDeployCount;
        }
    }

    public sealed class BattleUnitDefinition
    {
        public string Id { get; }
        public string DisplayName { get; }
        public ElementType Element { get; }
        public int MaxHp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public int Speed { get; }
        public double NormalPower { get; }
        public double UltimatePower { get; }

        public BattleUnitDefinition(string id, string displayName, ElementType element, int maxHp, int attack,
            int defense, int speed, double normalPower = 1d, double ultimatePower = 2.0d)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Unit id is required.", nameof(id));
            if (maxHp <= 0 || attack <= 0 || defense < 0 || speed <= 0 || normalPower <= 0 || ultimatePower <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxHp), $"{id}: unit stats must be valid.");
            Id = id; DisplayName = displayName ?? id; Element = element; MaxHp = maxHp; Attack = attack;
            Defense = defense; Speed = speed; NormalPower = normalPower; UltimatePower = ultimatePower;
        }
    }

    public sealed class FormationEntry
    {
        public int Slot { get; }
        public BattleUnitDefinition Unit { get; }
        public FormationEntry(int slot, BattleUnitDefinition unit)
        {
            if (slot < 1 || slot > 6) throw new ArgumentOutOfRangeException(nameof(slot), "Slot must be 1-6.");
            Unit = unit ?? throw new ArgumentNullException(nameof(unit));
            Slot = slot;
        }
    }

    public sealed class BattleTeam
    {
        public IReadOnlyList<FormationEntry> Formation { get; }
        public bool EnableStarChains { get; }
        public BattleTeam(IReadOnlyList<FormationEntry> formation, bool enableStarChains = true)
        {
            Formation = formation ?? throw new ArgumentNullException(nameof(formation));
            EnableStarChains = enableStarChains;
        }
    }

    public sealed class BattleRequest
    {
        public BattleTeam Player { get; }
        public BattleTeam Enemy { get; }
        public BattleRules Rules { get; }
        public int Seed { get; }
        public BattleRequest(BattleTeam player, BattleTeam enemy, BattleRules rules, int seed)
        { Player = player; Enemy = enemy; Rules = rules ?? throw new ArgumentNullException(nameof(rules)); Seed = seed; }
    }

    public sealed class BattleResult
    {
        public BattleOutcome Outcome { get; }
        public BattleEndReason EndReason { get; }
        public int Turns { get; }
        public IReadOnlyList<BattleEvent> Events { get; }
        public BattleSummary Summary { get; }
        public BattleResult(BattleOutcome outcome, BattleEndReason reason, int turns, IReadOnlyList<BattleEvent> events, BattleSummary summary)
        { Outcome = outcome; EndReason = reason; Turns = turns; Events = events; Summary = summary; }
    }

    public sealed class BattleSummary
    {
        public int PlayerTotalDamage { get; }
        public int EnemyTotalDamage { get; }
        public double PlayerLinkContributionPercent { get; }
        public double EnemyLinkContributionPercent { get; }
        public int PlayerSurvivors { get; }
        public int EnemySurvivors { get; }
        public BattleSummary(int playerDamage, int enemyDamage, double playerLinkContributionPercent,
            double enemyLinkContributionPercent, int playerSurvivors, int enemySurvivors)
        {
            PlayerTotalDamage = playerDamage; EnemyTotalDamage = enemyDamage;
            PlayerLinkContributionPercent = playerLinkContributionPercent;
            EnemyLinkContributionPercent = enemyLinkContributionPercent;
            PlayerSurvivors = playerSurvivors; EnemySurvivors = enemySurvivors;
        }
    }
}
