using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 战斗终局与进行状态枚举。
    /// </summary>
    public enum BattleOutcome
    {
        Ongoing = 0,
        PlayerWin = 1,
        EnemyWin = 2,
        MaxRoundsReached = 3
    }

    /// <summary>
    /// 单位独立小回合的行动来源分类（区分常规行动、【插队】置顶独立小回合与【回合获取】大回合末额外小回合）。
    /// </summary>
    public enum BattleActionSource
    {
        Normal = 0,
        ActionAdvanceCutIn = 1,
        ExtraTurn = 2
    }

    /// <summary>
    /// 战斗可读性事件分类枚举（T08 统一事件契约）。
    /// </summary>
    public enum CombatEventKind
    {
        Attack = 0,
        ZeroDamage = 1,
        Heal = 2,
        BuffTriggered = 3,
        BossPhaseChanged = 4,
        OverloadTick = 5,
        UnitDefeated = 6
    }

    /// <summary>
    /// 战斗可读性事件只读载荷：
    /// 统一承载普攻、0 伤、治疗、Buff 触发、Boss 阶段切换、P3 过载跳伤与单位阵亡事件。
    /// </summary>
    public sealed class BattleCombatEvent
    {
        public int RoundIndex { get; }
        public int TurnIndex { get; }
        public TeamSide FirstMover { get; }
        public CombatEventKind EventKind { get; }
        public TeamSide AttackerSide { get; }
        public string AttackerId { get; }
        public int AttackerSlot { get; }
        public TeamSide TargetSide { get; }
        public string TargetId { get; }
        public int TargetSlot { get; }
        public int RawAmount { get; }
        public int FinalAmount { get; }
        public int RemainingHp { get; }
        public int MaxHp { get; }
        public IReadOnlyList<string> TriggerTags { get; }
        public int OverloadStacks { get; }
        public string DetailText { get; }
        public bool IsCrit { get; }
        public bool IsBlocked { get; }
        public bool IsPierced { get; }
        public bool IsUltimate { get; }
        public int ShieldAmount { get; }
        public int ShieldAbsorbed { get; }
        public int ShieldMax { get; }
        public ElementType AttachedElement { get; }
        public ElementReactionType ReactionType { get; }
        public bool IsReactionSecondary { get; }
        public bool HasElementStateSnapshot { get; }
        public ElementType TargetAttachedElement { get; }
        public bool TargetIsFrozen { get; }
        public bool TargetIsStealthed { get; }
        public bool TargetIsFocused { get; }
        public bool TargetIsShackled { get; }
        public bool TargetIsBurning { get; }

        /// <summary>
        /// T59 同步表现批次 ID（0 表示独立单发事件；&gt;0 表示同一群攻/扩散/群体状态波次，回放层可同帧并行播完）。
        /// </summary>
        public int ActionBatchId { get; }

        public BattleCombatEvent(
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            CombatEventKind eventKind,
            TeamSide attackerSide,
            string attackerId,
            int attackerSlot,
            TeamSide targetSide,
            string targetId,
            int targetSlot,
            int rawAmount,
            int finalAmount,
            int remainingHp,
            int maxHp,
            IReadOnlyList<string> triggerTags = null,
            int overloadStacks = 0,
            string detailText = "",
            bool isCrit = false,
            bool isBlocked = false,
            bool isPierced = false,
            bool isUltimate = false,
            int shieldAmount = 0,
            int shieldAbsorbed = 0,
            int shieldMax = 0,
            ElementType attachedElement = ElementType.None,
            ElementReactionType reactionType = ElementReactionType.None,
            bool isReactionSecondary = false,
            bool hasElementStateSnapshot = false,
            ElementType targetAttachedElement = ElementType.None,
            bool targetIsFrozen = false,
            bool targetIsStealthed = false,
            bool targetIsFocused = false,
            bool targetIsShackled = false,
            bool targetIsBurning = false,
            int actionBatchId = 0)
        {
            ElementTypeUtility.Validate(attachedElement, nameof(attachedElement));
            ElementReactionTypeUtility.Validate(reactionType, nameof(reactionType));
            ElementTypeUtility.Validate(targetAttachedElement, nameof(targetAttachedElement));
            RoundIndex = roundIndex;
            TurnIndex = turnIndex;
            FirstMover = firstMover;
            EventKind = eventKind;
            AttackerSide = attackerSide;
            AttackerId = attackerId ?? string.Empty;
            AttackerSlot = attackerSlot;
            TargetSide = targetSide;
            TargetId = targetId ?? string.Empty;
            TargetSlot = targetSlot;
            RawAmount = rawAmount;
            FinalAmount = finalAmount;
            RemainingHp = remainingHp;
            MaxHp = maxHp;
            TriggerTags = CopyTags(triggerTags);
            OverloadStacks = overloadStacks;
            DetailText = detailText ?? string.Empty;
            IsCrit = isCrit;
            IsBlocked = isBlocked;
            IsPierced = isPierced;
            IsUltimate = isUltimate;
            ShieldAmount = Math.Max(0, shieldAmount);
            ShieldAbsorbed = Math.Max(0, shieldAbsorbed);
            ShieldMax = Math.Max(ShieldAmount, Math.Max(0, shieldMax));
            AttachedElement = attachedElement;
            ReactionType = reactionType;
            IsReactionSecondary = isReactionSecondary;
            HasElementStateSnapshot = hasElementStateSnapshot;
            TargetAttachedElement = targetAttachedElement;
            TargetIsFrozen = targetIsFrozen;
            TargetIsStealthed = targetIsStealthed;
            TargetIsFocused = targetIsFocused;
            TargetIsShackled = targetIsShackled;
            TargetIsBurning = targetIsBurning;
            ActionBatchId = Math.Max(0, actionBatchId);
        }

        /// <summary>
        /// 返回附带目标当刻元素附着与冻结状态快照的新只读事件实例。
        /// </summary>
        public BattleCombatEvent WithElementState(ElementType attachedElement, bool isFrozen)
        {
            ElementTypeUtility.Validate(attachedElement, nameof(attachedElement));
            return new BattleCombatEvent(
                roundIndex: RoundIndex,
                turnIndex: TurnIndex,
                firstMover: FirstMover,
                eventKind: EventKind,
                attackerSide: AttackerSide,
                attackerId: AttackerId,
                attackerSlot: AttackerSlot,
                targetSide: TargetSide,
                targetId: TargetId,
                targetSlot: TargetSlot,
                rawAmount: RawAmount,
                finalAmount: FinalAmount,
                remainingHp: RemainingHp,
                maxHp: MaxHp,
                triggerTags: TriggerTags,
                overloadStacks: OverloadStacks,
                detailText: DetailText,
                isCrit: IsCrit,
                isBlocked: IsBlocked,
                isPierced: IsPierced,
                isUltimate: IsUltimate,
                shieldAmount: ShieldAmount,
                shieldAbsorbed: ShieldAbsorbed,
                shieldMax: ShieldMax,
                attachedElement: AttachedElement,
                reactionType: ReactionType,
                isReactionSecondary: IsReactionSecondary,
                hasElementStateSnapshot: true,
                targetAttachedElement: attachedElement,
                targetIsFrozen: isFrozen,
                targetIsStealthed: TargetIsStealthed,
                targetIsFocused: TargetIsFocused,
                targetIsShackled: TargetIsShackled,
                targetIsBurning: TargetIsBurning,
                actionBatchId: ActionBatchId);
        }

        /// <summary>返回附带指定同步表现批次 ID 的新只读事件实例。</summary>
        public BattleCombatEvent WithActionBatchId(int actionBatchId)
        {
            return new BattleCombatEvent(
                roundIndex: RoundIndex,
                turnIndex: TurnIndex,
                firstMover: FirstMover,
                eventKind: EventKind,
                attackerSide: AttackerSide,
                attackerId: AttackerId,
                attackerSlot: AttackerSlot,
                targetSide: TargetSide,
                targetId: TargetId,
                targetSlot: TargetSlot,
                rawAmount: RawAmount,
                finalAmount: FinalAmount,
                remainingHp: RemainingHp,
                maxHp: MaxHp,
                triggerTags: TriggerTags,
                overloadStacks: OverloadStacks,
                detailText: DetailText,
                isCrit: IsCrit,
                isBlocked: IsBlocked,
                isPierced: IsPierced,
                isUltimate: IsUltimate,
                shieldAmount: ShieldAmount,
                shieldAbsorbed: ShieldAbsorbed,
                shieldMax: ShieldMax,
                attachedElement: AttachedElement,
                reactionType: ReactionType,
                isReactionSecondary: IsReactionSecondary,
                hasElementStateSnapshot: HasElementStateSnapshot,
                targetAttachedElement: TargetAttachedElement,
                targetIsFrozen: TargetIsFrozen,
                targetIsStealthed: TargetIsStealthed,
                targetIsFocused: TargetIsFocused,
                targetIsShackled: TargetIsShackled,
                targetIsBurning: TargetIsBurning,
                actionBatchId: actionBatchId);
        }

        private static IReadOnlyList<string> CopyTags(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(source[i]))
                {
                    list.Add(source[i]);
                }
            }

            return list.Count == 0 ? (IReadOnlyList<string>)Array.Empty<string>() : new ReadOnlyCollection<string>(list);
        }
    }

    /// <summary>
    /// 单次出手的只读战报记录，用于回放、测试断言与 UI 表现层订阅。
    /// </summary>
    public sealed class BattleActionRecord
    {
        public int RoundIndex { get; }
        public int TurnSequenceInRound { get; }
        public int TurnIndex => TurnSequenceInRound;
        public TeamSide FirstMover { get; }
        public TeamSide ActorTeam { get; }
        public TeamSide AttackerSide => ActorTeam;
        public string ActorId { get; }
        public int ActorSlot { get; }
        public TeamSide TargetSide { get; }
        public string TargetId { get; }
        public int TargetSlot { get; }
        public CombatEventKind EventKind { get; }
        public int RawDamage { get; }
        public int ActualDamage { get; }
        public int TargetRemainingHp { get; }
        public int TargetMaxHp { get; }
        public bool TargetDefeated { get; }
        public IReadOnlyList<string> TriggerTags { get; }
        public bool IsCrit { get; }
        public bool IsBlocked { get; }
        public bool IsPierced { get; }
        public bool IsUltimate { get; }
        public int TargetRemainingShield { get; }
        public int TargetShieldAbsorbed { get; }
        public int TargetMaxShield { get; }
        public ElementType AttachedElement { get; }
        public ElementReactionType ReactionType { get; }

        /// <summary>
        /// T04 向后兼容 11 参构造函数。
        /// </summary>
        public BattleActionRecord(
            int roundIndex,
            int turnSequenceInRound,
            TeamSide actorTeam,
            string actorId,
            int actorSlot,
            string targetId,
            int targetSlot,
            int rawDamage,
            int actualDamage,
            int targetRemainingHp,
            bool targetDefeated)
            : this(
                roundIndex,
                turnSequenceInRound,
                TeamSide.Player,
                actorTeam,
                actorId,
                actorSlot,
                actorTeam == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player,
                targetId,
                targetSlot,
                actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                rawDamage,
                actualDamage,
                targetRemainingHp,
                targetRemainingHp + Math.Max(0, actualDamage),
                targetDefeated,
                null,
                false,
                false,
                false,
                false)
        {
        }

        /// <summary>
        /// T08 向后兼容 16 参构造函数。
        /// </summary>
        public BattleActionRecord(
            int roundIndex,
            int turnSequenceInRound,
            TeamSide firstMover,
            TeamSide actorTeam,
            string actorId,
            int actorSlot,
            TeamSide targetSide,
            string targetId,
            int targetSlot,
            CombatEventKind eventKind,
            int rawDamage,
            int actualDamage,
            int targetRemainingHp,
            int targetMaxHp,
            bool targetDefeated,
            IReadOnlyList<string> triggerTags)
            : this(
                roundIndex,
                turnSequenceInRound,
                firstMover,
                actorTeam,
                actorId,
                actorSlot,
                targetSide,
                targetId,
                targetSlot,
                eventKind,
                rawDamage,
                actualDamage,
                targetRemainingHp,
                targetMaxHp,
                targetDefeated,
                triggerTags,
                false,
                false,
                false,
                false)
        {
        }

        /// <summary>
        /// T14 完整战斗行动记录构造函数（含暴击 / 格挡 / 破击 / 大招判定结果）。
        /// </summary>
        public BattleActionRecord(
            int roundIndex,
            int turnSequenceInRound,
            TeamSide firstMover,
            TeamSide actorTeam,
            string actorId,
            int actorSlot,
            TeamSide targetSide,
            string targetId,
            int targetSlot,
            CombatEventKind eventKind,
            int rawDamage,
            int actualDamage,
            int targetRemainingHp,
            int targetMaxHp,
            bool targetDefeated,
            IReadOnlyList<string> triggerTags,
            bool isCrit,
            bool isBlocked,
            bool isPierced,
            bool isUltimate = false,
            int targetRemainingShield = 0,
            int targetShieldAbsorbed = 0,
            int targetMaxShield = 0,
            ElementType attachedElement = ElementType.None,
            ElementReactionType reactionType = ElementReactionType.None)
        {
            ElementTypeUtility.Validate(attachedElement, nameof(attachedElement));
            ElementReactionTypeUtility.Validate(reactionType, nameof(reactionType));
            RoundIndex = roundIndex;
            TurnSequenceInRound = turnSequenceInRound;
            FirstMover = firstMover;
            ActorTeam = actorTeam;
            ActorId = actorId ?? throw new ArgumentNullException(nameof(actorId));
            ActorSlot = actorSlot;
            TargetSide = targetSide;
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            TargetSlot = targetSlot;
            EventKind = eventKind;
            RawDamage = rawDamage;
            ActualDamage = actualDamage;
            TargetRemainingHp = targetRemainingHp;
            TargetMaxHp = targetMaxHp;
            TargetDefeated = targetDefeated;
            IsCrit = isCrit;
            IsBlocked = isBlocked;
            IsPierced = isPierced;
            IsUltimate = isUltimate;
            TargetRemainingShield = Math.Max(0, targetRemainingShield);
            TargetShieldAbsorbed = Math.Max(0, targetShieldAbsorbed);
            TargetMaxShield = Math.Max(TargetRemainingShield, Math.Max(0, targetMaxShield));
            AttachedElement = attachedElement;
            ReactionType = reactionType;

            if (triggerTags == null || triggerTags.Count == 0)
            {
                TriggerTags = Array.Empty<string>();
            }
            else
            {
                var copy = new List<string>(triggerTags.Count);
                for (int i = 0; i < triggerTags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(triggerTags[i]))
                    {
                        copy.Add(triggerTags[i]);
                    }
                }

                TriggerTags = copy.Count == 0
                    ? (IReadOnlyList<string>)Array.Empty<string>()
                    : new ReadOnlyCollection<string>(copy);
            }
        }
    }

    /// <summary>
    /// 整场战斗结束后的不可变汇总结果。
    /// </summary>
    public sealed class BattleResult
    {
        public BattleOutcome Outcome { get; }
        public TeamSide FirstMover { get; }
        public int TotalRounds { get; }
        public int PlayerTurns { get; }
        public int EnemyTurns { get; }
        public IReadOnlyList<BattleActionRecord> ActionLog { get; }
        public IReadOnlyList<BattleCombatEvent> CombatEvents { get; }

        public BattleResult(
            BattleOutcome outcome,
            TeamSide firstMover,
            int totalRounds,
            int playerTurns,
            int enemyTurns,
            IReadOnlyList<BattleActionRecord> actionLog)
            : this(outcome, firstMover, totalRounds, playerTurns, enemyTurns, actionLog, null)
        {
        }

        public BattleResult(
            BattleOutcome outcome,
            TeamSide firstMover,
            int totalRounds,
            int playerTurns,
            int enemyTurns,
            IReadOnlyList<BattleActionRecord> actionLog,
            IReadOnlyList<BattleCombatEvent> combatEvents)
        {
            Outcome = outcome;
            FirstMover = firstMover;
            TotalRounds = totalRounds;
            PlayerTurns = playerTurns;
            EnemyTurns = enemyTurns;

            var snapshot = actionLog != null
                ? new List<BattleActionRecord>(actionLog)
                : new List<BattleActionRecord>();
            ActionLog = new ReadOnlyCollection<BattleActionRecord>(snapshot);

            var eventSnapshot = combatEvents != null
                ? new List<BattleCombatEvent>(combatEvents)
                : new List<BattleCombatEvent>();
            CombatEvents = new ReadOnlyCollection<BattleCombatEvent>(eventSnapshot);
        }
    }

    /// <summary>
    /// 大招释放钩子契约：允许外部定制大招触发时机、伤害倍率与释放后附加效果。
    /// </summary>
    public interface IBattleUltimateHook
    {
        /// <summary>当单位大招点数已满（IsUltimateReady）时，判定本次出手是否立即释放大招。</summary>
        bool ShouldTriggerUltimate(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover);

        /// <summary>返回本次大招的伤害倍率（如 1.5 表示 150%）。</summary>
        double GetUltimateDamageMultiplier(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover);

        /// <summary>大招伤害结算完成后的回调，可用于附加 Buff、治疗或事件记录。</summary>
        void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            int actualDamage,
            Action<BattleCombatEvent> emitEvent);
    }

    /// <summary>
    /// 默认大招释放钩子实现：满点即放，默认 150% 伤害倍率。
    /// </summary>
    public sealed class DefaultBattleUltimateHook : IBattleUltimateHook
    {
        private readonly double _damageMultiplier;

        public double DamageMultiplier => _damageMultiplier;

        public DefaultBattleUltimateHook(double damageMultiplier = 1.5)
        {
            if (double.IsNaN(damageMultiplier) || double.IsInfinity(damageMultiplier) || damageMultiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(damageMultiplier),
                    damageMultiplier,
                    "Ultimate damage multiplier must be a non-negative finite number.");
            }

            _damageMultiplier = damageMultiplier;
        }

        public bool ShouldTriggerUltimate(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover)
        {
            return actor != null && actor.IsUltimateReady;
        }

        public double GetUltimateDamageMultiplier(ICharacterBase actor, ICharacterBase target, int roundIndex, TeamSide firstMover)
        {
            return _damageMultiplier;
        }

        public void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            int actualDamage,
            Action<BattleCombatEvent> emitEvent)
        {
        }
    }
}
