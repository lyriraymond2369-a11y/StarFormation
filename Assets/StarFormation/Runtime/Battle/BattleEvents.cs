using StarFormation.Config;

namespace StarFormation.Battle
{
    public abstract class BattleEvent
    {
        public int Turn { get; }
        protected BattleEvent(int turn) { Turn = turn; }
    }

    public sealed class BattleStartedEvent : BattleEvent
    { public int Seed { get; } public BattleStartedEvent(int seed) : base(0) { Seed = seed; } }

    public sealed class TurnStartedEvent : BattleEvent
    { public TurnStartedEvent(int turn) : base(turn) { } }

    public sealed class ActionEvent : BattleEvent
    {
        public BattleSide Side { get; } public string ActorId { get; } public int ActorSlot { get; }
        public string TargetId { get; } public int TargetSlot { get; } public bool IsUltimate { get; }
        public ActionEvent(int turn, BattleSide side, string actorId, int actorSlot, string targetId, int targetSlot, bool isUltimate) : base(turn)
        { Side = side; ActorId = actorId; ActorSlot = actorSlot; TargetId = targetId; TargetSlot = targetSlot; IsUltimate = isUltimate; }
    }

    public sealed class DamageEvent : BattleEvent
    {
        public BattleSide SourceSide { get; } public string SourceId { get; } public int SourceSlot { get; } public string TargetId { get; }
        public int TargetSlot { get; } public int Amount { get; } public int RemainingHp { get; }
        public ElementType SourceElement { get; } public ElementType TargetElement { get; }
        public float LinkBonus { get; }
        public DamageEvent(int turn, BattleSide sourceSide, string sourceId, int sourceSlot, string targetId, int targetSlot,
            int amount, int remainingHp, ElementType sourceElement, ElementType targetElement, float linkBonus) : base(turn)
        { SourceSide = sourceSide; SourceId = sourceId; SourceSlot = sourceSlot; TargetId = targetId; TargetSlot = targetSlot; Amount = amount; RemainingHp = remainingHp; SourceElement = sourceElement; TargetElement = targetElement; LinkBonus = linkBonus; }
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
        public BattleSide Side { get; } public int Slot { get; } public int LinkCount { get; } public float AttackBonus { get; }
        public StarChainChangedEvent(int turn, BattleSide side, int slot, int linkCount, float attackBonus) : base(turn)
        { Side = side; Slot = slot; LinkCount = linkCount; AttackBonus = attackBonus; }
    }

    public sealed class TurnEndedEvent : BattleEvent
    { public TurnEndedEvent(int turn) : base(turn) { } }

    public sealed class BattleEndedEvent : BattleEvent
    {
        public BattleOutcome Outcome { get; } public BattleEndReason Reason { get; }
        public BattleEndedEvent(int turn, BattleOutcome outcome, BattleEndReason reason) : base(turn) { Outcome = outcome; Reason = reason; }
    }
}
