using System.Collections.Generic;
using StarFormation.Config;

namespace StarFormation.Battle
{
    public abstract class BattleEvent
    {
        public int Turn { get; }
        protected BattleEvent(int turn) { Turn = turn; }
    }

    public sealed class BattleUnitSnapshot
    {
        public BattleSide Side { get; } public string UnitId { get; } public string DisplayName { get; }
        public int Slot { get; } public ElementType Element { get; } public int MaxHp { get; }
        public int Attack { get; } public int Defense { get; } public int Speed { get; }
        public int InitialEnergy { get; } public int LinkCount { get; } public double LinkBonus { get; }
        public BattleUnitSnapshot(BattleSide side, string unitId, string displayName, int slot, ElementType element,
            int maxHp, int attack, int defense, int speed, int initialEnergy, int linkCount, double linkBonus)
        { Side = side; UnitId = unitId; DisplayName = displayName; Slot = slot; Element = element; MaxHp = maxHp;
          Attack = attack; Defense = defense; Speed = speed; InitialEnergy = initialEnergy; LinkCount = linkCount; LinkBonus = linkBonus; }
    }

    public sealed class BattleStartedEvent : BattleEvent
    {
        public int Seed { get; } public IReadOnlyList<BattleUnitSnapshot> Units { get; }
        public BattleStartedEvent(int seed, IReadOnlyList<BattleUnitSnapshot> units) : base(0) { Seed = seed; Units = units; }
    }

    public sealed class TurnStartedEvent : BattleEvent { public TurnStartedEvent(int turn) : base(turn) { } }

    public sealed class ActionEvent : BattleEvent
    {
        public BattleSide Side { get; } public string ActorId { get; } public int ActorSlot { get; }
        public string TargetId { get; } public int TargetSlot { get; } public bool IsUltimate { get; }
        public ActionEvent(int turn, BattleSide side, string actorId, int actorSlot, string targetId, int targetSlot, bool isUltimate) : base(turn)
        { Side = side; ActorId = actorId; ActorSlot = actorSlot; TargetId = targetId; TargetSlot = targetSlot; IsUltimate = isUltimate; }
    }

    public sealed class DamageEvent : BattleEvent
    {
        public BattleSide SourceSide { get; } public string SourceId { get; } public int SourceSlot { get; }
        public string TargetId { get; } public int TargetSlot { get; } public int Amount { get; } public int RemainingHp { get; }
        public ElementType SourceElement { get; } public ElementType TargetElement { get; }
        public bool IsUltimate { get; } public CounterRelation CounterRelation { get; }
        public double LinkBonus { get; } public double VarianceMultiplier { get; }
        public DamageEvent(int turn, BattleSide sourceSide, string sourceId, int sourceSlot, string targetId, int targetSlot,
            int amount, int remainingHp, ElementType sourceElement, ElementType targetElement, bool isUltimate,
            CounterRelation counterRelation, double linkBonus, double varianceMultiplier) : base(turn)
        { SourceSide = sourceSide; SourceId = sourceId; SourceSlot = sourceSlot; TargetId = targetId; TargetSlot = targetSlot;
          Amount = amount; RemainingHp = remainingHp; SourceElement = sourceElement; TargetElement = targetElement;
          IsUltimate = isUltimate; CounterRelation = counterRelation; LinkBonus = linkBonus; VarianceMultiplier = varianceMultiplier; }
    }

    public sealed class EnergyChangedEvent : BattleEvent
    {
        public BattleSide Side { get; } public string UnitId { get; } public int Slot { get; } public int Before { get; } public int After { get; }
        public EnergyChangedEvent(int turn, BattleSide side, string unitId, int slot, int before, int after) : base(turn)
        { Side = side; UnitId = unitId; Slot = slot; Before = before; After = after; }
    }

    public sealed class DeathEvent : BattleEvent
    {
        public BattleSide Side { get; } public string UnitId { get; } public int Slot { get; }
        public DeathEvent(int turn, BattleSide side, string unitId, int slot) : base(turn) { Side = side; UnitId = unitId; Slot = slot; }
    }

    public sealed class StarChainChangedEvent : BattleEvent
    {
        public BattleSide Side { get; } public int Slot { get; } public int LinkCount { get; } public double AttackBonus { get; }
        public StarChainChangedEvent(int turn, BattleSide side, int slot, int linkCount, double attackBonus) : base(turn)
        { Side = side; Slot = slot; LinkCount = linkCount; AttackBonus = attackBonus; }
    }

    public sealed class ChainBrokenEvent : BattleEvent
    {
        public BattleSide Side { get; } public int SlotA { get; } public int SlotB { get; }
        public ChainBrokenEvent(int turn, BattleSide side, int slotA, int slotB) : base(turn) { Side = side; SlotA = slotA; SlotB = slotB; }
    }

    public sealed class TurnEndedEvent : BattleEvent { public TurnEndedEvent(int turn) : base(turn) { } }

    public sealed class BattleEndedEvent : BattleEvent
    {
        public BattleOutcome Outcome { get; } public BattleEndReason Reason { get; } public BattleSummary Summary { get; }
        public BattleEndedEvent(int turn, BattleOutcome outcome, BattleEndReason reason, BattleSummary summary) : base(turn)
        { Outcome = outcome; Reason = reason; Summary = summary; }
    }
}
