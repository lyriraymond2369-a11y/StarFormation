using System;
using System.Collections.Generic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 特殊词条模块执行上下文（纯 C# 只读对象，零 UnityEngine 依赖）。
    /// 携带触发时机、施与者定位、参与单位/阵营、战斗上下文与事件回调等必要引用。
    /// </summary>
    public sealed class SpecialKeywordContext
    {
        /// <summary>本次分发的战斗触发时机（直接复用 <see cref="CombatTriggerTiming"/>）。</summary>
        public CombatTriggerTiming Timing { get; }

        /// <summary>本次分发的施与者/作用定位（未指定时为 <see cref="SpecialKeywordApplierKind.None"/>）。</summary>
        public SpecialKeywordApplierKind ApplierKind { get; }

        /// <summary>当前大回合序号（战前初始化为 0，第 1 回合起为 1..N）。</summary>
        public int RoundIndex { get; }

        /// <summary>当前小回合序号（战前或大回合开始时为 0）。</summary>
        public int TurnIndex { get; }

        /// <summary>本场战斗先手阵营。</summary>
        public TeamSide FirstMover { get; }

        /// <summary>当前行动/触发主体单位（如大招施放者、被动持有者、阵亡者）。</summary>
        public ICharacterBase Actor { get; }

        /// <summary>当前直接目标或受击单位。</summary>
        public ICharacterBase Target { get; }

        /// <summary>发起攻击的单位（若未单独提供则回退 <see cref="Actor"/>）。</summary>
        public ICharacterBase Attacker { get; }

        /// <summary>主体的己方阵营单位只读列表。</summary>
        public IReadOnlyList<ICharacterBase> AllyTeam { get; }

        /// <summary>主体的敌方阵营单位只读列表。</summary>
        public IReadOnlyList<ICharacterBase> EnemyTeam { get; }

        /// <summary>我方参战单位只读列表（可选）。</summary>
        public IReadOnlyList<ICharacterBase> PlayerUnits { get; }

        /// <summary>敌方参战单位只读列表（可选）。</summary>
        public IReadOnlyList<ICharacterBase> EnemyUnits { get; }

        /// <summary>可选通用战斗效果上下文（供【融合】等需要钩子上下文的模块复用）。</summary>
        public CombatEffectContext BattleContext { get; }

        /// <summary>统一战斗可读性事件发射回调。</summary>
        public Action<BattleCombatEvent> EventEmitter { get; }

        /// <summary>角色被动运行时实例（供查询激活状态与 Boss 阶段状态）。</summary>
        public CharacterPassiveRuntime PassiveRuntime { get; }

        /// <summary>【虚无】与【融合】运行时实例（可选，供【融合】模块桥接）。</summary>
        public VoidFuseRuntime VoidFuseRuntime { get; }

        /// <summary>关联伤害数值（如大招实际伤害、造成伤害总额）。</summary>
        public int DamageAmount { get; }

        /// <summary>施放大招前消耗的点数（供【时空追溯】结算战役激增倍率）。</summary>
        public int ConsumedPoints { get; }

        /// <summary>本次攻击是否触发破击（供【时空断裂】判定）。</summary>
        public bool IsPierced { get; }

        /// <summary>本次攻击是否为大招（供【时空断裂】判定）。</summary>
        public bool IsUltimate { get; }

        /// <summary>是否处于【死亡复生】触发节点（供【boss特性】阶段切换判定）。</summary>
        public bool IsDeathRevived { get; }

        /// <summary>当前战斗是否仍在进行中（Ongoing）。</summary>
        public bool IsBattleOngoing { get; }

        /// <summary>附加的额外小回合层数（供【回合获取】轻量适配使用，默认 1）。</summary>
        public int ExtraTurnCount { get; }

        /// <summary>可选子阶段标识（用于在同一触发时机下精细区分内部步骤，保持既有事件顺序）。</summary>
        public string SubAction { get; }

        /// <summary>可选【集中】承伤重定向解析委托（由 BattlePipeline 注入）。</summary>
        public Func<ICharacterBase, ICharacterBase> ResolveFocusRedirect { get; }

        /// <summary>可选同横排后方首个存活单位查找委托（由 BattlePipeline 注入）。</summary>
        public Func<ICharacterBase, ICharacterBase> FindRowNextEnemy { get; }

        /// <summary>可选【死亡复生】事件发射委托：(unit, revivePercent, restoredHp, turnSequenceInRound)。</summary>
        public Action<ICharacterBase, int, int, int> EmitDeathReviveEvent { get; }

        /// <summary>
        /// 可选单位阵亡处理委托：
        /// (defeatedUnit, attackerSide, attackerId, attackerSlot, turnSequenceInRound, rawAmount, finalAmount, triggerTags, reactionType, detailText, isReactionSecondary)。
        /// </summary>
        public Action<ICharacterBase, TeamSide, string, int, int, int, int, IReadOnlyList<string>, ElementReactionType, string, bool> HandleUnitDefeated { get; }

        /// <summary>可选【插队】施加委托：(target, source) -> applied。</summary>
        public Func<ICharacterBase, ICharacterBase, bool> ApplyCutIn { get; }

        public SpecialKeywordContext(
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind = SpecialKeywordApplierKind.None,
            int roundIndex = 0,
            int turnIndex = 0,
            TeamSide firstMover = TeamSide.Player,
            ICharacterBase actor = null,
            ICharacterBase target = null,
            ICharacterBase attacker = null,
            IReadOnlyList<ICharacterBase> allyTeam = null,
            IReadOnlyList<ICharacterBase> enemyTeam = null,
            IReadOnlyList<ICharacterBase> playerUnits = null,
            IReadOnlyList<ICharacterBase> enemyUnits = null,
            CombatEffectContext battleContext = null,
            Action<BattleCombatEvent> eventEmitter = null,
            CharacterPassiveRuntime passiveRuntime = null,
            VoidFuseRuntime voidFuseRuntime = null,
            int damageAmount = 0,
            int consumedPoints = 0,
            bool isPierced = false,
            bool isUltimate = false,
            bool isDeathRevived = false,
            bool isBattleOngoing = true,
            int extraTurnCount = 1,
            string subAction = null,
            Func<ICharacterBase, ICharacterBase> resolveFocusRedirect = null,
            Func<ICharacterBase, ICharacterBase> findRowNextEnemy = null,
            Action<ICharacterBase, int, int, int> emitDeathReviveEvent = null,
            Action<ICharacterBase, TeamSide, string, int, int, int, int, IReadOnlyList<string>, ElementReactionType, string, bool> handleUnitDefeated = null,
            Func<ICharacterBase, ICharacterBase, bool> applyCutIn = null)
        {
            Timing = timing;
            ApplierKind = applierKind;
            RoundIndex = roundIndex;
            TurnIndex = turnIndex;
            FirstMover = firstMover;
            Actor = actor;
            Target = target;
            Attacker = attacker ?? actor;
            AllyTeam = allyTeam ?? Array.Empty<ICharacterBase>();
            EnemyTeam = enemyTeam ?? Array.Empty<ICharacterBase>();
            PlayerUnits = playerUnits ?? Array.Empty<ICharacterBase>();
            EnemyUnits = enemyUnits ?? Array.Empty<ICharacterBase>();
            BattleContext = battleContext;
            EventEmitter = eventEmitter;
            PassiveRuntime = passiveRuntime;
            VoidFuseRuntime = voidFuseRuntime;
            DamageAmount = damageAmount;
            ConsumedPoints = consumedPoints;
            IsPierced = isPierced;
            IsUltimate = isUltimate;
            IsDeathRevived = isDeathRevived;
            IsBattleOngoing = isBattleOngoing;
            ExtraTurnCount = extraTurnCount;
            SubAction = subAction;
            ResolveFocusRedirect = resolveFocusRedirect;
            FindRowNextEnemy = findRowNextEnemy;
            EmitDeathReviveEvent = emitDeathReviveEvent;
            HandleUnitDefeated = handleUnitDefeated;
            ApplyCutIn = applyCutIn;
        }
    }

    /// <summary>
    /// 特殊机制词条模块契约（纯 C#，零 UnityEngine 依赖）。
    /// 仅服务于特殊机制词条（如【时空断裂】【时空流转】【时空追溯】【金盾鎏辉】【boss特性】【融合】【插队】【回合获取】），
    /// 不侵入普通数值/状态词条（KeywordCatalog / EffectResolver）。
    /// </summary>
    public interface ISpecialKeywordModule
    {
        /// <summary>模块全局唯一标识（注册时严格校验零重复）。</summary>
        string ModuleId { get; }

        /// <summary>对应的特殊词条标准名称（不含中文方括号，如 "时空断裂"、"boss特性"）。</summary>
        string KeywordName { get; }

        /// <summary>模块绑定的战斗触发时机列表（至少 1 项，直接复用 <see cref="CombatTriggerTiming"/>）。</summary>
        IReadOnlyList<CombatTriggerTiming> SupportedTimings { get; }

        /// <summary>模块支持的施与者/作用目标定位列表（至少 1 项）。</summary>
        IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers { get; }

        /// <summary>
        /// T59 静态防线标记：若该模块属于速度降低类效果，必须标记为 true，
        /// 注册器将静态拒绝其绑定任何非 <see cref="CombatTriggerTiming.OnBattleStart"/> 的触发时机。
        /// </summary>
        bool IsSpeedReductionEffect { get; }

        /// <summary>同触发时机内的执行优先级（数值越小越先执行；同优先级按注册先后顺序）。</summary>
        int Priority { get; }

        /// <summary>判断当前上下文是否满足该特殊词条的触发前置条件。</summary>
        bool CanExecute(SpecialKeywordContext context);

        /// <summary>执行该特殊词条逻辑；实际生效返回 true，未生效或跳过返回 false。</summary>
        bool Execute(SpecialKeywordContext context);
    }
}
