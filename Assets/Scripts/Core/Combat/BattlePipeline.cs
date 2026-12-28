using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 纯 C# 自动战斗调度器与伤害结算管线：
    /// 负责战前校验与站位锁定、存活速度总和先手判定、槽位升序压缩顺位交替出手、
    /// 双轨回合计数（大回合 + 阵营小回合）、可读性战斗事件流以及即时全灭与回合上限终局判定。
    /// </summary>
    public sealed class BattlePipeline
    {
        /// <summary>未注入自定义大招钩子时，开启自动大招的默认伤害倍率（150%）。</summary>
        public const double DefaultUltimateDamageMultiplier = 1.5;

        /// <summary>二次元素反应溅射递归判定的最大深度上限（防极端构筑栈溢出死循环）。</summary>
        public const int MaxReactionRecursionDepth = 8;

        /// <summary>单小回合内【连携】触发的最大次数/深度上限（防反击/拉人无限递归死循环）。</summary>
        public const int MaxAssistDepth = 8;

        /// <summary>单大回合末尾【回合获取】额外小回合的最大执行次数上限（防无限循环）。</summary>
        public const int MaxExtraTurnsPerRound = 16;

        private readonly IGameConfig _config;
        private readonly ITargetSelector _targetSelector;
        private readonly IDamageCalculator _damageCalculator;
        private readonly IBattleBuffHook _buffHook;
        private readonly IEffectResolver _effectResolver;
        private readonly IRandomSource _randomSource;
        private readonly IBattleUltimateHook _ultimateHook;
        private readonly int _totalSlots;
        private CombatEffectHookBus _hookBus;

        private bool _enableAutoUltimate;
        private bool _enableElementReactions = true;

        private readonly List<ICharacterBase> _playerUnits = new List<ICharacterBase>();
        private readonly List<ICharacterBase> _enemyUnits = new List<ICharacterBase>();
        private readonly List<BattleActionRecord> _actionLog = new List<BattleActionRecord>();
        private readonly ReadOnlyCollection<BattleActionRecord> _readOnlyActionLog;
        private readonly List<BattleCombatEvent> _combatEvents = new List<BattleCombatEvent>();
        private readonly ReadOnlyCollection<BattleCombatEvent> _readOnlyCombatEvents;
        private readonly Dictionary<string, ElementType> _unitAttackElements = new Dictionary<string, ElementType>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _unitMultiHitCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _unitAoeExtraCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);
        private readonly CharacterPassiveRuntime _passiveRuntime = new CharacterPassiveRuntime();

        private bool _isInitialized;
        private bool _battleEndedRaised;
        private BattleOutcome _outcome = BattleOutcome.Ongoing;
        private TeamSide _firstMover = TeamSide.Player;
        private int _currentRound;
        private int _playerTurnCount;
        private int _enemyTurnCount;
        private int _currentTurnAssistCount;
        private int _activeTurnSequenceInRound;

        /// <summary>当前战斗结果状态。</summary>
        public BattleOutcome Outcome => _outcome;

        /// <summary>本场战斗先手阵营（按双方开战存活单位 Speed 总和判定，平局我方先）。</summary>
        public TeamSide FirstMover => _firstMover;

        /// <summary>当前已推进的大回合数。</summary>
        public int CurrentRound => _currentRound;

        /// <summary>我方累计实际出手次数（小回合数）。</summary>
        public int PlayerTurnCount => _playerTurnCount;

        /// <summary>敌方累计实际出手次数（小回合数）。</summary>
        public int EnemyTurnCount => _enemyTurnCount;

        /// <summary>本场战斗的只读出手日志视图。</summary>
        public IReadOnlyList<BattleActionRecord> ActionLog => _readOnlyActionLog;

        /// <summary>本场战斗的只读可读性事件流视图（含普攻、0 伤、治疗、Buff 触发、Boss 阶段与过载、阵亡）。</summary>
        public IReadOnlyList<BattleCombatEvent> CombatEvents => _readOnlyCombatEvents;

        /// <summary>本场战斗的角色专有被动运行时状态（含【金盾鎏辉】等激活查询）。</summary>
        public CharacterPassiveRuntime PassiveRuntime => _passiveRuntime;

        /// <summary>可选的统一战斗效果钩子总线（默认 null，未挂载时零分配且不改变既有行为）。</summary>
        public CombatEffectHookBus EffectHookBus => _hookBus;

        /// <summary>挂载或卸载统一战斗效果钩子总线（传入 null 卸载）。</summary>
        public void SetEffectHookBus(CombatEffectHookBus hookBus)
        {
            _hookBus = hookBus;
        }

        /// <summary>是否允许在单位大招点数集满时于管线内自动触发大招结算并扣点（默认 false 以保持基线兼容）。</summary>
        public bool EnableAutoUltimate => _enableAutoUltimate;

        /// <summary>设置是否允许在管线内自动触发大招结算及扣点。</summary>
        public void SetAutoUltimateEnabled(bool enabled)
        {
            _enableAutoUltimate = enabled;
        }

        /// <summary>是否启用 T21 元素反应结算（默认 true）。</summary>
        public bool EnableElementReactions => _enableElementReactions;

        /// <summary>设置是否启用 T21 元素反应结算。</summary>
        public void SetElementReactionsEnabled(bool enabled)
        {
            _enableElementReactions = enabled;
        }

        /// <summary>
        /// 为指定单位设置本次战斗的临时攻击附着元素标记（传入 None 则移除该单位的临时标记）。
        /// 命中目标时将调用目标的 ApplyElementAttachment（T20 仅附着，不结算元素反应）。
        /// </summary>
        public void SetUnitAttackElement(string unitInstanceId, ElementType element)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                throw new ArgumentException("UnitInstanceId cannot be null or whitespace.", nameof(unitInstanceId));
            }

            ElementTypeUtility.Validate(element, nameof(element));
            string normalizedId = unitInstanceId.Trim();
            if (element == ElementType.None)
            {
                _unitAttackElements.Remove(normalizedId);
            }
            else
            {
                _unitAttackElements[normalizedId] = element;
            }
        }

        /// <summary>清空所有通过 SetUnitAttackElement 注册的临时攻击附着元素标记。</summary>
        public void ClearUnitAttackElements()
        {
            _unitAttackElements.Clear();
        }

        /// <summary>
        /// 为指定单位配置本次战斗的【连击-N】额外对主目标攻击次数（传入 0 则移除配置）。
        /// </summary>
        public void SetUnitMultiHitCount(string unitInstanceId, int extraHits)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                throw new ArgumentException("UnitInstanceId cannot be null or whitespace.", nameof(unitInstanceId));
            }

            if (extraHits < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(extraHits), extraHits, "MultiHit extraHits must be non-negative.");
            }

            string normalizedId = unitInstanceId.Trim();
            if (extraHits == 0)
            {
                _unitMultiHitCounts.Remove(normalizedId);
            }
            else
            {
                _unitMultiHitCounts[normalizedId] = extraHits;
            }
        }

        /// <summary>清空所有通过 SetUnitMultiHitCount 注册的【连击-N】配置。</summary>
        public void ClearUnitMultiHitCounts()
        {
            _unitMultiHitCounts.Clear();
        }

        /// <summary>
        /// 为指定单位配置本次战斗的【群攻-N】额外随机攻击敌方次数（传入 0 则移除配置）。
        /// </summary>
        public void SetUnitAoeExtraCount(string unitInstanceId, int extraTargets)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                throw new ArgumentException("UnitInstanceId cannot be null or whitespace.", nameof(unitInstanceId));
            }

            if (extraTargets < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(extraTargets), extraTargets, "AoeExtra extraTargets must be non-negative.");
            }

            string normalizedId = unitInstanceId.Trim();
            if (extraTargets == 0)
            {
                _unitAoeExtraCounts.Remove(normalizedId);
            }
            else
            {
                _unitAoeExtraCounts[normalizedId] = extraTargets;
            }
        }

        /// <summary>清空所有通过 SetUnitAoeExtraCount 注册的【群攻-N】配置。</summary>
        public void ClearUnitAoeExtraCounts()
        {
            _unitAoeExtraCounts.Clear();
        }

        /// <summary>
        /// 为指定单位施加同阵营唯一的【集中】（新施加会先清除同阵营旧持有者的【集中】）。
        /// 传入 FocusMode.None 等价于清除该单位的【集中】。
        /// </summary>
        public void ApplyFocus(ICharacterBase holder, FocusMode mode)
        {
            if (holder == null)
            {
                throw new ArgumentNullException(nameof(holder));
            }

            FocusModeUtility.Validate(mode, nameof(mode));
            if (mode == FocusMode.None)
            {
                holder.ClearFocus();
                return;
            }

            if (!IsUnitAlive(holder))
            {
                return;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(holder.TeamSide);
            CharacterBase.ApplyTeamFocus(holder, mode, teamUnits);

            if (_isInitialized)
            {
                string modeName = FocusModeUtility.FormatDisplayName(mode);
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: holder.TeamSide,
                    attackerId: holder.InstanceId,
                    attackerSlot: holder.SlotIndex,
                    targetSide: holder.TeamSide,
                    targetId: holder.InstanceId,
                    targetSlot: holder.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: holder.CurrentHp,
                    maxHp: holder.MaxHp,
                    triggerTags: new[] { "集中", $"集中-{modeName}" },
                    detailText: $"集中-{modeName}",
                    shieldAmount: holder.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: holder.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: holder.AttachedElement,
                    targetIsFrozen: holder.IsFrozen,
                    targetIsStealthed: holder.IsStealthed,
                    targetIsFocused: holder.HasFocus,
                    targetIsShackled: holder.IsSpiritShackled));
            }
        }

        /// <summary>
        /// 对目标单位施加【灵力枷锁】：
        /// 若目标持有【枷锁抵抗】>= 1 层，则自动消耗 1 层抵抗并记录【枷锁抵抗】事件；
        /// 否则挂载【灵力枷锁】并记录【灵力枷锁】事件。
        /// </summary>
        public bool ApplySpiritShackle(ICharacterBase source, ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!IsUnitAlive(target))
            {
                return false;
            }

            bool hadResist = target.ShackleResistStacks > 0;
            bool applied = target.ApplySpiritShackle();

            if (_isInitialized)
            {
                TeamSide sourceSide = source != null ? source.TeamSide : (target.TeamSide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player);
                string sourceId = source != null ? source.InstanceId : string.Empty;
                int sourceSlot = source != null ? source.SlotIndex : 0;

                if (!applied && hadResist)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: _activeTurnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: sourceSide,
                        attackerId: sourceId,
                        attackerSlot: sourceSlot,
                        targetSide: target.TeamSide,
                        targetId: target.InstanceId,
                        targetSlot: target.SlotIndex,
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: target.CurrentHp,
                        maxHp: target.MaxHp,
                        triggerTags: new[] { "枷锁抵抗", "灵力枷锁" },
                        detailText: "枷锁抵抗",
                        shieldAmount: target.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: target.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: target.AttachedElement,
                        targetIsFrozen: target.IsFrozen,
                        targetIsStealthed: target.IsStealthed,
                        targetIsFocused: target.HasFocus,
                        targetIsShackled: target.IsSpiritShackled));
                }
                else if (applied)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: _activeTurnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: sourceSide,
                        attackerId: sourceId,
                        attackerSlot: sourceSlot,
                        targetSide: target.TeamSide,
                        targetId: target.InstanceId,
                        targetSlot: target.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: target.CurrentHp,
                        maxHp: target.MaxHp,
                        triggerTags: new[] { "灵力枷锁" },
                        detailText: "灵力枷锁",
                        shieldAmount: target.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: target.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: target.AttachedElement,
                        targetIsFrozen: target.IsFrozen,
                        targetIsStealthed: target.IsStealthed,
                        targetIsFocused: target.HasFocus,
                        targetIsShackled: target.IsSpiritShackled));
                }
            }

            return applied;
        }

        /// <summary>
        /// 为目标单位施加【隐身】状态（常规索敌退居末位，全员隐身时仍按横排顺位受击，阵亡自动移除）。
        /// </summary>
        public bool ApplyStealth(ICharacterBase source, ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!IsUnitAlive(target))
            {
                return false;
            }

            bool wasStealthed = target.IsStealthed;
            target.ApplyStealth();

            if (_isInitialized && !wasStealthed && target.IsStealthed)
            {
                TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
                string sourceId = source != null ? source.InstanceId : target.InstanceId;
                int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: sourceSide,
                    attackerId: sourceId,
                    attackerSlot: sourceSlot,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: new[] { "隐身" },
                    detailText: "隐身",
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.AttachedElement,
                    targetIsFrozen: target.IsFrozen,
                    targetIsStealthed: target.IsStealthed,
                    targetIsFocused: target.HasFocus,
                    targetIsShackled: target.IsSpiritShackled));
            }

            return target.IsStealthed;
        }

        /// <summary>
        /// 显式解除目标单位的【隐身】状态。
        /// </summary>
        public bool ClearStealth(ICharacterBase target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            bool wasStealthed = target.IsStealthed;
            target.ClearStealth();

            if (_isInitialized && wasStealthed)
            {
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: _activeTurnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: target.TeamSide,
                    attackerId: target.InstanceId,
                    attackerSlot: target.SlotIndex,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: 0,
                    finalAmount: 0,
                    remainingHp: target.CurrentHp,
                    maxHp: target.MaxHp,
                    triggerTags: new[] { "隐身解除" },
                    detailText: "隐身解除",
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.IsAlive ? target.AttachedElement : ElementType.None,
                    targetIsFrozen: target.IsAlive && target.IsFrozen,
                    targetIsStealthed: false,
                    targetIsFocused: target.IsAlive && target.HasFocus,
                    targetIsShackled: target.IsAlive && target.IsSpiritShackled));
            }

            return wasStealthed;
        }

        /// <summary>
        /// 立即为指定单位触发 1 次【连携】追加攻击（反击与拉人统一入口），受单小回合 MaxAssistDepth (8) 保护。
        /// </summary>
        public bool TriggerAssistAttack(ICharacterBase actor, ICharacterBase preferredTarget = null)
        {
            EnsureInitialized();
            if (_outcome != BattleOutcome.Ongoing || !IsUnitAlive(actor))
            {
                return false;
            }

            bool triggered = ExecuteAssistAttack(actor, preferredTarget, _activeTurnSequenceInRound, fromReserve: false);
            if (triggered)
            {
                EvaluateWipeoutOutcome();
            }

            return triggered;
        }

        /// <summary>每次单位完成攻击结算并记录战报后触发。</summary>
        public event Action<BattleActionRecord> ActionExecuted;

        /// <summary>每产生一条可读性战斗事件时触发。</summary>
        public event Action<BattleCombatEvent> CombatEventRecorded;

        /// <summary>战斗进入非 Ongoing 终局状态时触发（每场战斗最多触发一次）。</summary>
        public event Action<BattleOutcome> BattleEnded;

        /// <summary>
        /// 构造战斗管线实例，支持依赖注入自定义配置、索敌器与伤害计算器（T04 向后兼容构造）。
        /// </summary>
        public BattlePipeline(
            IGameConfig config = null,
            ITargetSelector targetSelector = null,
            IDamageCalculator damageCalculator = null)
            : this(config, targetSelector, damageCalculator, null, null)
        {
        }

        /// <summary>
        /// 构造战斗管线实例，支持额外注入局内 Buff 触发钩子（T08 扩展构造）。
        /// </summary>
        public BattlePipeline(
            IGameConfig config,
            ITargetSelector targetSelector,
            IDamageCalculator damageCalculator,
            IBattleBuffHook buffHook)
            : this(config, targetSelector, damageCalculator, buffHook, null)
        {
        }

        /// <summary>
        /// 构造战斗管线实例，支持额外注入局内 Buff 触发钩子与模块化伤害效果解析器（T13 扩展构造）。
        /// </summary>
        public BattlePipeline(
            IGameConfig config,
            ITargetSelector targetSelector,
            IDamageCalculator damageCalculator,
            IBattleBuffHook buffHook,
            IEffectResolver effectResolver)
            : this(config, targetSelector, damageCalculator, buffHook, effectResolver, null, null, false)
        {
        }

        /// <summary>
        /// 构造战斗管线实例，支持注入确定性战斗随机源（用于暴击/格挡/破击判定）与大招释放钩子（T14 扩展构造）。
        /// </summary>
        public BattlePipeline(
            IGameConfig config,
            ITargetSelector targetSelector,
            IDamageCalculator damageCalculator,
            IBattleBuffHook buffHook,
            IEffectResolver effectResolver,
            IRandomSource randomSource,
            IBattleUltimateHook ultimateHook = null,
            bool enableAutoUltimate = false)
        {
            _config = config ?? GameConfig.Default;

            if (_config.Rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), _config.Rows, "Config Rows must be greater than 0.");
            }

            if (_config.Cols <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(config), _config.Cols, "Config Cols must be greater than 0.");
            }

            long totalSlots = (long)_config.Rows * _config.Cols;
            if (totalSlots > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(config), totalSlots, "Total grid slots exceeds Int32.MaxValue.");
            }

            _totalSlots = (int)totalSlots;
            _targetSelector = targetSelector ?? new RowPriorityTargetSelector(_config);
            _damageCalculator = damageCalculator ?? new DefaultDamageCalculator();
            _buffHook = buffHook;
            _effectResolver = effectResolver;
            _randomSource = randomSource ?? new SeededRandomSource(Guid.NewGuid().GetHashCode());
            _ultimateHook = ultimateHook;
            _enableAutoUltimate = enableAutoUltimate || ultimateHook != null;
            _readOnlyActionLog = new ReadOnlyCollection<BattleActionRecord>(_actionLog);
            _readOnlyCombatEvents = new ReadOnlyCollection<BattleCombatEvent>(_combatEvents);
        }

        /// <summary>
        /// 初始化一场战斗：校验双方参战单位合法性、锁定所有单位站位、重置计数与日志、
        /// 判定先手阵营并处理开战即全灭边界。
        /// </summary>
        public void Initialize(IReadOnlyList<ICharacterBase> playerUnits, IReadOnlyList<ICharacterBase> enemyUnits)
        {
            Initialize(playerUnits, enemyUnits, clearResidualElementalStatuses: false);
        }

        /// <summary>
        /// 初始化一场战斗：支持在开战前显式清空敌我单位可能残留的元素附着、冻结与元素反应持续状态，
        /// 避免跨关卡复用单位实例时产生状态残留（默认重载保持 false 以兼容预置元素底的单元测试夹具）。
        /// </summary>
        public void Initialize(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            bool clearResidualElementalStatuses)
        {
            if (playerUnits == null)
            {
                throw new ArgumentNullException(nameof(playerUnits));
            }

            if (enemyUnits == null)
            {
                throw new ArgumentNullException(nameof(enemyUnits));
            }

            var globalInstanceIds = new HashSet<string>(StringComparer.Ordinal);
            var validatedPlayers = ValidateTeamUnits(playerUnits, TeamSide.Player, nameof(playerUnits), globalInstanceIds);
            var validatedEnemies = ValidateTeamUnits(enemyUnits, TeamSide.Enemy, nameof(enemyUnits), globalInstanceIds);

            for (int i = 0; i < validatedPlayers.Count; i++)
            {
                if (clearResidualElementalStatuses)
                {
                    validatedPlayers[i].ClearAllElementalStatuses();
                }

                validatedPlayers[i].LockSlot();
            }

            for (int i = 0; i < validatedEnemies.Count; i++)
            {
                if (clearResidualElementalStatuses)
                {
                    validatedEnemies[i].ClearAllElementalStatuses();
                }

                validatedEnemies[i].LockSlot();
            }

            _playerUnits.Clear();
            _playerUnits.AddRange(validatedPlayers);
            _enemyUnits.Clear();
            _enemyUnits.AddRange(validatedEnemies);
            _actionLog.Clear();
            _combatEvents.Clear();
            _buffHook?.ResetForBattle();

            _currentRound = 0;
            _playerTurnCount = 0;
            _enemyTurnCount = 0;
            _currentTurnAssistCount = 0;
            _activeTurnSequenceInRound = 0;
            _battleEndedRaised = false;
            _isInitialized = true;

            EnforceSingleFocusPerTeam(_playerUnits);
            EnforceSingleFocusPerTeam(_enemyUnits);

            long playerSpeedSum = SumAliveSpeed(_playerUnits);
            long enemySpeedSum = SumAliveSpeed(_enemyUnits);
            _firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;

            _passiveRuntime.InitializeForBattle(_playerUnits, _enemyUnits, _firstMover, EmitCombatEvent);

            DispatchEffectHook(CombatTriggerTiming.OnBattleStart);

            if (!HasAliveUnit(_playerUnits))
            {
                _outcome = BattleOutcome.EnemyWin;
                RaiseBattleEndedIfNeeded();
            }
            else if (!HasAliveUnit(_enemyUnits))
            {
                _outcome = BattleOutcome.PlayerWin;
                RaiseBattleEndedIfNeeded();
            }
            else
            {
                _outcome = BattleOutcome.Ongoing;
            }
        }

        /// <summary>
        /// 向统一可读性事件流追加外部事件（如 Stage 3 Boss 阶段切换与 P3 过载跳伤），保持时间顺序一致。
        /// </summary>
        public void RecordExternalEvent(BattleCombatEvent combatEvent)
        {
            if (combatEvent == null)
            {
                throw new ArgumentNullException(nameof(combatEvent));
            }

            EmitCombatEvent(combatEvent);
        }

        /// <summary>
        /// 执行 1 个大回合；若战斗已结束则返回 false。
        /// </summary>
        public bool StepRound()
        {
            EnsureInitialized();

            if (_outcome != BattleOutcome.Ongoing)
            {
                return false;
            }

            _currentRound++;

            _buffHook?.OnRoundStart(_currentRound, _firstMover, _playerUnits, _enemyUnits, EmitCombatEvent);
            _passiveRuntime.OnRoundStart(_currentRound, _firstMover, _playerUnits, _enemyUnits, EmitCombatEvent);
            DispatchEffectHook(CombatTriggerTiming.OnFullRoundStart);

            List<ICharacterBase> playerQueue = BuildSortedAliveQueue(_playerUnits);
            List<ICharacterBase> enemyQueue = BuildSortedAliveQueue(_enemyUnits);

            List<ICharacterBase> firstQueue = _firstMover == TeamSide.Player ? playerQueue : enemyQueue;
            List<ICharacterBase> secondQueue = _firstMover == TeamSide.Player ? enemyQueue : playerQueue;

            int turnSequenceInRound = 0;
            int maxPairs = Math.Max(firstQueue.Count, secondQueue.Count);
            var roundOrder = new List<ICharacterBase>(firstQueue.Count + secondQueue.Count);

            for (int i = 0; i < maxPairs; i++)
            {
                if (i < firstQueue.Count)
                {
                    roundOrder.Add(firstQueue[i]);
                    ExecuteActorTurn(firstQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }

                if (i < secondQueue.Count)
                {
                    roundOrder.Add(secondQueue[i]);
                    ExecuteActorTurn(secondQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }
            }

            // T39【回合获取-X】：大回合末尾按本轮原有行动顺序轮流执行额外小回合（各扣 1 层直至全部归零，受安全上限保护）
            int extraTurnsExecuted = 0;
            while (_outcome == BattleOutcome.Ongoing && extraTurnsExecuted < MaxExtraTurnsPerRound)
            {
                bool anyExecutedInPass = false;
                for (int i = 0; i < roundOrder.Count; i++)
                {
                    if (_outcome != BattleOutcome.Ongoing || extraTurnsExecuted >= MaxExtraTurnsPerRound)
                    {
                        break;
                    }

                    ICharacterBase candidate = roundOrder[i];
                    if (!IsUnitAlive(candidate) || candidate.ExtraTurnStacks <= 0)
                    {
                        continue;
                    }

                    if (!candidate.ConsumeExtraTurn())
                    {
                        continue;
                    }

                    anyExecutedInPass = true;
                    extraTurnsExecuted++;
                    ExecuteActorTurn(candidate, ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }

                if (!anyExecutedInPass)
                {
                    break;
                }
            }

            // T21.1 完整大回合（Round）结束：统一清空所有存活单位的元素附着（不解除冻结）
            ProcessFullRoundEndElementClear();

            // T28.1 完整大回合（Round）结束：独立递减【元素转化】剩余回合数并在归零时解除（不与【元素摆脱】共用计时器）
            ProcessFullRoundEndElementConvert();

            DispatchEffectHook(CombatTriggerTiming.OnFullRoundEnd);

            EvaluateWipeoutOutcome();
            if (_outcome == BattleOutcome.Ongoing && _config.MaxRounds > 0 && _currentRound >= _config.MaxRounds)
            {
                _outcome = BattleOutcome.MaxRoundsReached;
                RaiseBattleEndedIfNeeded();
            }

            return true;
        }

        /// <summary>
        /// 循环推进大回合直至战斗进入终局状态，并返回不可变战斗结果快照。
        /// </summary>
        public BattleResult RunToEnd()
        {
            EnsureInitialized();

            while (_outcome == BattleOutcome.Ongoing)
            {
                if (!StepRound())
                {
                    break;
                }
            }

            return new BattleResult(
                _outcome,
                _firstMover,
                _currentRound,
                _playerTurnCount,
                _enemyTurnCount,
                _actionLog,
                _combatEvents);
        }

        private void EnsureInitialized()
        {
            if (!_isInitialized)
            {
                throw new InvalidOperationException("BattlePipeline must be initialized before stepping or running a battle.");
            }
        }

        private List<ICharacterBase> ValidateTeamUnits(
            IReadOnlyList<ICharacterBase> units,
            TeamSide expectedTeam,
            string paramName,
            HashSet<string> globalInstanceIds)
        {
            var result = new List<ICharacterBase>(units.Count);
            var teamSlots = new HashSet<int>();

            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (unit == null)
                {
                    continue;
                }

                if (unit.TeamSide != expectedTeam)
                {
                    throw new ArgumentException(
                        $"Unit '{unit.InstanceId}' has TeamSide '{unit.TeamSide}', expected '{expectedTeam}'.",
                        paramName);
                }

                if (unit.SlotIndex < 1 || unit.SlotIndex > _totalSlots)
                {
                    throw new ArgumentException(
                        $"Unit '{unit.InstanceId}' has out-of-range SlotIndex {unit.SlotIndex}. Valid range is [1, {_totalSlots}].",
                        paramName);
                }

                if (!teamSlots.Add(unit.SlotIndex))
                {
                    throw new ArgumentException(
                        $"Duplicate SlotIndex {unit.SlotIndex} detected in team '{expectedTeam}'.",
                        paramName);
                }

                if (string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    throw new ArgumentException("Unit InstanceId cannot be null or whitespace.", paramName);
                }

                if (!globalInstanceIds.Add(unit.InstanceId))
                {
                    throw new ArgumentException(
                        $"Duplicate InstanceId '{unit.InstanceId}' detected across battle units.",
                        paramName);
                }

                result.Add(unit);
            }

            return result;
        }

        private void ExecuteActorTurn(ICharacterBase actor, ref int turnSequenceInRound)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            List<ICharacterBase> actorTeamUnits = actor.TeamSide == TeamSide.Player
                ? _playerUnits
                : _enemyUnits;
            List<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player
                ? _enemyUnits
                : _playerUnits;

            if (!HasAliveUnit(opponents))
            {
                return;
            }

            // T21 / T21.1 己方小回合开始状态推进：结算【寄生-X】跳伤与【生命补给】及超导【受伤提升-50】倒计时
            // （【元素摆脱】已改为完整大回合结束统一清空，不在此处提前清除附着）
            ProcessTeamSmallTurnStart(actorTeamUnits, turnSequenceInRound);
            if (_outcome != BattleOutcome.Ongoing || !IsUnitAlive(actor))
            {
                return;
            }

            // T21.1 冻结控制：轮到该单位出手时取消本次出手并解除冻结
            if (actor.ConsumeFreezeOnTurnStart())
            {
                turnSequenceInRound++;
                _activeTurnSequenceInRound = turnSequenceInRound;
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: actor.TeamSide,
                    targetId: actor.InstanceId,
                    targetSlot: actor.SlotIndex,
                    rawAmount: 0,
                    finalAmount: 0,
                    remainingHp: actor.CurrentHp,
                    maxHp: actor.MaxHp,
                    triggerTags: new[] { "冻结", "跳过出手" },
                    detailText: "冻结跳过出手",
                    shieldAmount: actor.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: actor.MaxShield,
                    attachedElement: ElementType.None,
                    reactionType: ElementReactionType.Freeze,
                    isReactionSecondary: true,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: actor.AttachedElement,
                    targetIsFrozen: actor.IsFrozen,
                    targetIsStealthed: actor.IsStealthed,
                    targetIsFocused: actor.HasFocus,
                    targetIsShackled: actor.IsSpiritShackled));
                EvaluateWipeoutOutcome();
                return;
            }

            // T23 灵力枷锁控制：效果等同于无冰元素附着的冻结，跳过本次出手并解除（不参与冰底元素反应）
            if (actor.ConsumeSpiritShackleOnTurnStart())
            {
                turnSequenceInRound++;
                _activeTurnSequenceInRound = turnSequenceInRound;
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: actor.TeamSide,
                    targetId: actor.InstanceId,
                    targetSlot: actor.SlotIndex,
                    rawAmount: 0,
                    finalAmount: 0,
                    remainingHp: actor.CurrentHp,
                    maxHp: actor.MaxHp,
                    triggerTags: new[] { "灵力枷锁", "跳过出手" },
                    detailText: "灵力枷锁跳过出手",
                    shieldAmount: actor.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: actor.MaxShield,
                    attachedElement: ElementType.None,
                    reactionType: ElementReactionType.None,
                    isReactionSecondary: false,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: actor.AttachedElement,
                    targetIsFrozen: actor.IsFrozen,
                    targetIsStealthed: actor.IsStealthed,
                    targetIsFocused: actor.HasFocus,
                    targetIsShackled: actor.IsSpiritShackled));
                EvaluateWipeoutOutcome();
                return;
            }

            if (!_targetSelector.TrySelectTarget(actor, opponents, out ICharacterBase primaryTarget) || primaryTarget == null)
            {
                return;
            }

            actor.OnTurnStart();

            if (actor.TeamSide == TeamSide.Player)
            {
                _playerTurnCount++;
            }
            else
            {
                _enemyTurnCount++;
            }

            turnSequenceInRound++;
            _activeTurnSequenceInRound = turnSequenceInRound;
            _currentTurnAssistCount = 0;

            DispatchEffectHook(
                CombatTriggerTiming.OnBeforeAction,
                sourceUnit: actor,
                attacker: actor,
                targetUnit: primaryTarget,
                primaryTarget: primaryTarget);

            // T23 点数储备：出手前消耗 1 层并将大招点数充满至上限
            int pointsBeforeReserve = actor.CurrentUltimatePoints;
            if (actor.ConsumePointReserveOnTurnStart())
            {
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: actor.TeamSide,
                    targetId: actor.InstanceId,
                    targetSlot: actor.SlotIndex,
                    rawAmount: actor.MaxUltimatePoints,
                    finalAmount: actor.CurrentUltimatePoints,
                    remainingHp: actor.CurrentHp,
                    maxHp: actor.MaxHp,
                    triggerTags: new[] { "点数储备" },
                    detailText: "点数储备充满大招点数",
                    shieldAmount: actor.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: actor.MaxShield));

                if (actor.CurrentUltimatePoints > pointsBeforeReserve
                    && actor.CurrentUltimatePoints == actor.MaxUltimatePoints)
                {
                    TryTriggerSpacetimeTrace(actor, turnSequenceInRound);
                }
            }

            ExecutePrimaryAction(
                actor,
                primaryTarget,
                opponents,
                turnSequenceInRound,
                out bool wasUltimate);

            // T23【连击-N】：额外对当前主目标追加攻击 N 次
            int multiHitCount = ResolveUnitMultiHitCount(actor, wasUltimate);
            for (int hit = 0; hit < multiHitCount; hit++)
            {
                if (_outcome != BattleOutcome.Ongoing
                    || !IsUnitAlive(actor)
                    || !IsUnitAlive(primaryTarget)
                    || !HasAliveUnit(opponents))
                {
                    break;
                }

                ExecuteAttackStrike(
                    actor,
                    primaryTarget,
                    turnSequenceInRound,
                    allowUltimate: false,
                    extraTags: new[] { "连击" },
                    out _);
            }

            // T23【连携储备】：自己出手后若持有连携储备，消耗 1 层立即触发 1 次【连携】
            if (_outcome == BattleOutcome.Ongoing
                && IsUnitAlive(actor)
                && HasAliveUnit(opponents)
                && actor.AssistReserveStacks > 0
                && _currentTurnAssistCount < MaxAssistDepth
                && actor.ConsumeAssistReserve())
            {
                ExecuteAssistAttack(actor, preferredTarget: null, turnSequenceInRound, fromReserve: true);
            }

            actor.OnTurnEnd();

            DispatchEffectHook(
                CombatTriggerTiming.OnAfterAction,
                sourceUnit: actor,
                attacker: actor,
                targetUnit: primaryTarget,
                primaryTarget: primaryTarget);

            // 终局判定统一放在 TurnEnded 之后，保持既有事件顺序（ActionExecuted → TurnEnded → BattleEnded）
            EvaluateWipeoutOutcome();
        }

        /// <summary>
        /// T38 倍率池解析器：
        /// 1) 初始目标按 SkillMultiplierMode 分配倍率（PerTarget 每目标满倍率 / SplitTotal 总倍率均摊）；
        /// 2) 【群攻-N】在基础倍率 base 外追加 N 份等额倍率，按合法候选池无放回补充最多 N 名不同目标，
        ///    人数不足时溢出份全部累加到最前方（索敌顺位第 1 位）目标上；
        /// 3) 【集中】倍率化：在伤害计算前对每个份额调用 ResolveFocusRedirectTarget（遵守 隐身 > 集中），
        ///    将受保护队友的倍率份合并累加到集中持有者名下，确保每名实际承伤单位仅按最终合并倍率结算 1 次伤害。
        /// </summary>
        public List<MultiplierShare> ResolveMultiplierShares(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> initialTargets,
            IReadOnlyList<ICharacterBase> opponents,
            double baseMultiplier,
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget,
            int aoeExtraCount = 0)
        {
            var mergedResult = new List<MultiplierShare>();
            if (!IsUnitAlive(actor) || initialTargets == null || initialTargets.Count == 0)
            {
                return mergedResult;
            }

            if (double.IsNaN(baseMultiplier) || double.IsInfinity(baseMultiplier) || baseMultiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(baseMultiplier), baseMultiplier, "Base multiplier must be non-negative and finite.");
            }

            if (aoeExtraCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(aoeExtraCount), aoeExtraCount, "AoeExtraCount must be non-negative.");
            }

            var aliveInitial = new List<ICharacterBase>(initialTargets.Count);
            var includedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < initialTargets.Count; i++)
            {
                ICharacterBase target = initialTargets[i];
                if (IsUnitAlive(target) && includedIds.Add(target.InstanceId))
                {
                    aliveInitial.Add(target);
                }
            }

            if (aliveInitial.Count == 0)
            {
                return mergedResult;
            }

            double initialPerTargetMultiplier = multiplierMode == SkillMultiplierMode.SplitTotal
                ? baseMultiplier / aliveInitial.Count
                : baseMultiplier;

            var rawTargets = new List<ICharacterBase>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawMultipliers = new List<double>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawIsAoeExtra = new List<bool>(aliveInitial.Count + Math.Max(0, aoeExtraCount));
            var rawHasAoeOverflow = new List<bool>(aliveInitial.Count + Math.Max(0, aoeExtraCount));

            for (int i = 0; i < aliveInitial.Count; i++)
            {
                rawTargets.Add(aliveInitial[i]);
                rawMultipliers.Add(initialPerTargetMultiplier);
                rawIsAoeExtra.Add(false);
                rawHasAoeOverflow.Add(false);
            }

            // Step 2: 【群攻-N】倍率延伸
            if (aoeExtraCount > 0)
            {
                List<ICharacterBase> eligibleCandidates = AttackTargetPatternResolver.FilterEligibleEnemies(
                    actor,
                    opponents ?? aliveInitial,
                    _config.Rows,
                    _config.Cols);

                var otherAlive = new List<ICharacterBase>(eligibleCandidates.Count);
                for (int i = 0; i < eligibleCandidates.Count; i++)
                {
                    if (!includedIds.Contains(eligibleCandidates[i].InstanceId))
                    {
                        otherAlive.Add(eligibleCandidates[i]);
                    }
                }

                int pickCount = Math.Min(aoeExtraCount, otherAlive.Count);
                int overflowCount = aoeExtraCount - pickCount;

                for (int i = 0; i < pickCount; i++)
                {
                    int pickIndex = i < otherAlive.Count - 1
                        ? _randomSource.NextInclusive(i, otherAlive.Count - 1)
                        : i;
                    ICharacterBase chosen = otherAlive[pickIndex];
                    otherAlive[pickIndex] = otherAlive[i];
                    otherAlive[i] = chosen;

                    includedIds.Add(chosen.InstanceId);
                    rawTargets.Add(chosen);
                    rawMultipliers.Add(baseMultiplier);
                    rawIsAoeExtra.Add(true);
                    rawHasAoeOverflow.Add(false);
                }

                if (overflowCount > 0)
                {
                    ICharacterBase frontmost = null;
                    IReadOnlyList<ICharacterBase> frontCandidates = AttackTargetPatternResolver.ResolveTargets(
                        AttackTargetPattern.FrontOne,
                        actor,
                        eligibleCandidates,
                        _config.Rows,
                        _config.Cols);
                    if (frontCandidates.Count > 0)
                    {
                        frontmost = frontCandidates[0];
                    }
                    else
                    {
                        frontmost = rawTargets[0];
                    }

                    double overflowMultiplier = baseMultiplier * overflowCount;
                    int existingIndex = -1;
                    for (int i = 0; i < rawTargets.Count; i++)
                    {
                        if (StringComparer.Ordinal.Equals(rawTargets[i].InstanceId, frontmost.InstanceId))
                        {
                            existingIndex = i;
                            break;
                        }
                    }

                    if (existingIndex >= 0)
                    {
                        rawMultipliers[existingIndex] += overflowMultiplier;
                        rawHasAoeOverflow[existingIndex] = true;
                    }
                    else
                    {
                        rawTargets.Add(frontmost);
                        rawMultipliers.Add(overflowMultiplier);
                        rawIsAoeExtra.Add(true);
                        rawHasAoeOverflow.Add(true);
                    }
                }
            }

            // Step 3: 【集中】倍率化（伤害结算前合并受保护队友的倍率份到集中持有者）
            var receiverIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var mergedTargets = new List<ICharacterBase>(rawTargets.Count);
            var mergedMultipliers = new List<double>(rawTargets.Count);
            var mergedFocusFlags = new List<bool>(rawTargets.Count);
            var mergedAoeExtraFlags = new List<bool>(rawTargets.Count);
            var mergedOverflowFlags = new List<bool>(rawTargets.Count);

            for (int i = 0; i < rawTargets.Count; i++)
            {
                ICharacterBase intended = rawTargets[i];
                ICharacterBase receiver = ResolveFocusRedirectTarget(intended);
                bool redirected = !ReferenceEquals(receiver, intended)
                    && !StringComparer.Ordinal.Equals(receiver.InstanceId, intended.InstanceId);

                if (receiverIndexMap.TryGetValue(receiver.InstanceId, out int idx))
                {
                    mergedMultipliers[idx] += rawMultipliers[i];
                    mergedFocusFlags[idx] = mergedFocusFlags[idx] || redirected;
                    mergedAoeExtraFlags[idx] = mergedAoeExtraFlags[idx] && rawIsAoeExtra[i];
                    mergedOverflowFlags[idx] = mergedOverflowFlags[idx] || rawHasAoeOverflow[i];
                }
                else
                {
                    receiverIndexMap[receiver.InstanceId] = mergedTargets.Count;
                    mergedTargets.Add(receiver);
                    mergedMultipliers.Add(rawMultipliers[i]);
                    mergedFocusFlags.Add(redirected);
                    mergedAoeExtraFlags.Add(rawIsAoeExtra[i]);
                    mergedOverflowFlags.Add(rawHasAoeOverflow[i]);
                }
            }

            for (int i = 0; i < mergedTargets.Count; i++)
            {
                mergedResult.Add(new MultiplierShare(
                    target: mergedTargets[i],
                    multiplier: mergedMultipliers[i],
                    isFocusRedirected: mergedFocusFlags[i],
                    isAoeExtra: mergedAoeExtraFlags[i],
                    hasAoeOverflow: mergedOverflowFlags[i]));
            }

            return mergedResult;
        }

        private void ExecutePrimaryAction(
            ICharacterBase actor,
            ICharacterBase fallbackPrimaryTarget,
            List<ICharacterBase> opponents,
            int turnSequenceInRound,
            out bool isUltimate)
        {
            isUltimate = false;
            if (!IsUnitAlive(actor))
            {
                return;
            }

            double skillMultiplier = 1.0;
            if (_enableAutoUltimate && actor.IsUltimateReady)
            {
                bool shouldTrigger = _ultimateHook == null
                    || _ultimateHook.ShouldTriggerUltimate(actor, fallbackPrimaryTarget, _currentRound, _firstMover);
                if (shouldTrigger && actor.TryConsumeUltimatePoints())
                {
                    isUltimate = true;
                    skillMultiplier = _ultimateHook != null
                        ? _ultimateHook.GetUltimateDamageMultiplier(actor, fallbackPrimaryTarget, _currentRound, _firstMover)
                        : (_passiveRuntime.TryResolveStructuredUltimateMultiplier(actor, out double structuredMultiplier)
                            ? structuredMultiplier
                            : DefaultUltimateDamageMultiplier);

                    // T25.8 大招攻击判定前结构化效果（如【破击蓄力-20】）
                    _passiveRuntime.OnUltimateStart(
                        actor,
                        fallbackPrimaryTarget,
                        _currentRound,
                        turnSequenceInRound,
                        _firstMover,
                        _playerUnits,
                        _enemyUnits,
                        EmitCombatEvent);

                    DispatchEffectHook(
                        CombatTriggerTiming.OnUltimateStart,
                        sourceUnit: actor,
                        attacker: actor,
                        targetUnit: fallbackPrimaryTarget,
                        primaryTarget: fallbackPrimaryTarget);
                }
            }

            if (!isUltimate && _passiveRuntime.TryResolveStructuredBasicAttackMultiplier(actor, out double structuredBasicMultiplier))
            {
                skillMultiplier = structuredBasicMultiplier;
            }

            AttackTargetPattern? targetPattern = null;
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget;
            if (actor is CharacterBase concreteActor && concreteActor.Profile != null)
            {
                targetPattern = isUltimate
                    ? concreteActor.Profile.UltimateTargetPattern
                    : concreteActor.Profile.BasicAttackTargetPattern;
                multiplierMode = isUltimate
                    ? concreteActor.Profile.UltimateMultiplierMode
                    : concreteActor.Profile.BasicAttackMultiplierMode;
            }

            IReadOnlyList<ICharacterBase> initialTargets;
            if (targetPattern.HasValue)
            {
                initialTargets = AttackTargetPatternResolver.ResolveTargets(
                    targetPattern.Value,
                    actor,
                    opponents,
                    _config.Rows,
                    _config.Cols);
            }
            else
            {
                initialTargets = IsUnitAlive(fallbackPrimaryTarget)
                    ? new[] { fallbackPrimaryTarget }
                    : Array.Empty<ICharacterBase>();
            }

            if (initialTargets.Count == 0)
            {
                return;
            }

            int aoeExtraCount = ResolveUnitAoeExtraCount(actor, isUltimate);
            List<MultiplierShare> shares = ResolveMultiplierShares(
                actor,
                initialTargets,
                opponents,
                skillMultiplier,
                multiplierMode,
                aoeExtraCount);

            for (int i = 0; i < shares.Count; i++)
            {
                if (_outcome != BattleOutcome.Ongoing || !IsUnitAlive(actor))
                {
                    break;
                }

                MultiplierShare share = shares[i];
                if (!IsUnitAlive(share.Target))
                {
                    continue;
                }

                List<string> shareTags = null;
                if (isUltimate)
                {
                    shareTags = new List<string>(3) { "大招" };
                }

                if (share.IsAoeExtra || share.HasAoeOverflow)
                {
                    if (shareTags == null)
                    {
                        shareTags = new List<string>(2);
                    }

                    AddUniqueTag(shareTags, "群攻");
                }

                ExecuteResolvedStrike(
                    actor,
                    intendedTarget: share.Target,
                    damageReceiver: share.Target,
                    isFocusRedirected: share.IsFocusRedirected,
                    skillMultiplier: share.Multiplier,
                    isUltimate: isUltimate,
                    turnSequenceInRound: turnSequenceInRound,
                    extraTags: shareTags,
                    grantActorAttackPoints: !isUltimate && i == 0);
            }
        }

        private void ExecuteAttackStrike(
            ICharacterBase actor,
            ICharacterBase intendedTarget,
            int turnSequenceInRound,
            bool allowUltimate,
            IReadOnlyList<string> extraTags,
            out bool isUltimate)
        {
            isUltimate = false;
            if (!IsUnitAlive(actor) || !IsUnitAlive(intendedTarget))
            {
                return;
            }

            double skillMultiplier = 1.0;
            List<string> strikeTags = null;
            if (extraTags != null && extraTags.Count > 0)
            {
                strikeTags = new List<string>(extraTags.Count + 2);
                for (int i = 0; i < extraTags.Count; i++)
                {
                    AddUniqueTag(strikeTags, extraTags[i]);
                }
            }

            if (allowUltimate && _enableAutoUltimate && actor.IsUltimateReady)
            {
                bool shouldTrigger = _ultimateHook == null
                    || _ultimateHook.ShouldTriggerUltimate(actor, intendedTarget, _currentRound, _firstMover);
                if (shouldTrigger && actor.TryConsumeUltimatePoints())
                {
                    isUltimate = true;
                    skillMultiplier = _ultimateHook != null
                        ? _ultimateHook.GetUltimateDamageMultiplier(actor, intendedTarget, _currentRound, _firstMover)
                        : (_passiveRuntime.TryResolveStructuredUltimateMultiplier(actor, out double structuredMultiplier)
                            ? structuredMultiplier
                            : DefaultUltimateDamageMultiplier);
                    if (strikeTags == null)
                    {
                        strikeTags = new List<string> { "大招" };
                    }
                    else
                    {
                        AddUniqueTag(strikeTags, "大招");
                    }

                    _passiveRuntime.OnUltimateStart(
                        actor,
                        intendedTarget,
                        _currentRound,
                        turnSequenceInRound,
                        _firstMover,
                        _playerUnits,
                        _enemyUnits,
                        EmitCombatEvent);

                    DispatchEffectHook(
                        CombatTriggerTiming.OnUltimateStart,
                        sourceUnit: actor,
                        attacker: actor,
                        targetUnit: intendedTarget,
                        primaryTarget: intendedTarget);
                }
            }

            if (!isUltimate && _passiveRuntime.TryResolveStructuredBasicAttackMultiplier(actor, out double structuredBasicMultiplier))
            {
                skillMultiplier = structuredBasicMultiplier;
            }

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(intendedTarget);
            bool isFocusRedirected = !ReferenceEquals(damageReceiver, intendedTarget)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, intendedTarget.InstanceId);

            ExecuteResolvedStrike(
                actor,
                intendedTarget: intendedTarget,
                damageReceiver: damageReceiver,
                isFocusRedirected: isFocusRedirected,
                skillMultiplier: skillMultiplier,
                isUltimate: isUltimate,
                turnSequenceInRound: turnSequenceInRound,
                extraTags: strikeTags,
                grantActorAttackPoints: !isUltimate);
        }

        private void ExecuteResolvedStrike(
            ICharacterBase actor,
            ICharacterBase intendedTarget,
            ICharacterBase damageReceiver,
            bool isFocusRedirected,
            double skillMultiplier,
            bool isUltimate,
            int turnSequenceInRound,
            IReadOnlyList<string> extraTags,
            bool grantActorAttackPoints)
        {
            if (!IsUnitAlive(actor) || !IsUnitAlive(damageReceiver))
            {
                return;
            }

            int baseRawDamage = _damageCalculator.CalculateDamage(actor, intendedTarget);
            List<string> triggerTags = null;
            if (extraTags != null && extraTags.Count > 0)
            {
                triggerTags = new List<string>(extraTags.Count + 2);
                for (int i = 0; i < extraTags.Count; i++)
                {
                    AddUniqueTag(triggerTags, extraTags[i]);
                }
            }

            // T39 单次【战役激增-X】挂在单位自身时的攻击力倍率加成结算
            double unitBattleSurgeRate = actor.BattleSurgeBonusRate;
            if (unitBattleSurgeRate > 0.0)
            {
                int surgedAttack = Math.Max(
                    0,
                    (int)Math.Round(actor.Attack * (1.0 + unitBattleSurgeRate), MidpointRounding.AwayFromZero));
                int attackDelta = Math.Max(0, surgedAttack - actor.Attack);
                if (baseRawDamage > 0)
                {
                    baseRawDamage = Math.Max(0, baseRawDamage + attackDelta);
                }
                else
                {
                    int surgedDamage = Math.Max(0, surgedAttack - intendedTarget.Defense);
                    if (surgedDamage > baseRawDamage)
                    {
                        baseRawDamage = surgedDamage;
                    }
                }

                int surgePercent = (int)Math.Round(unitBattleSurgeRate * 100.0, MidpointRounding.AwayFromZero);
                if (surgePercent > 0)
                {
                    if (triggerTags == null)
                    {
                        triggerTags = new List<string> { $"战役激增-{surgePercent}" };
                    }
                    else
                    {
                        AddUniqueTag(triggerTags, $"战役激增-{surgePercent}");
                    }
                }
            }

            int rawDamage = baseRawDamage;

            if (_buffHook != null)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string>();
                }

                rawDamage = _buffHook.ModifyDamage(actor, intendedTarget, baseRawDamage, _currentRound, _firstMover, triggerTags);
            }

            EffectResolver concreteEffectResolver = _effectResolver as EffectResolver;
            List<IEffectModifier> triggeredOneShots = null;
            DamageResolutionResult baseResolution;
            if (concreteEffectResolver != null)
            {
                baseResolution = concreteEffectResolver.ResolveDamageForBattleAction(
                    actor,
                    intendedTarget,
                    rawDamage,
                    _currentRound,
                    _firstMover,
                    out triggeredOneShots);
            }
            else if (_effectResolver != null)
            {
                baseResolution = _effectResolver.ResolveDamage(actor, intendedTarget, rawDamage, _currentRound, _firstMover);
            }
            else
            {
                baseResolution = DamageResolutionResult.Passthrough(rawDamage);
            }

            // T21 / T21.1 元素反应命中前识别：冻结目标视同附着冰元素；蒸发（+50%）/ 融化（+100%）与超导（+50% 受伤提升）
            ElementType attackElement = ResolveAttackElement(actor, isUltimate, baseResolution);
            ElementType targetEffectiveBeforeHit = intendedTarget.EffectiveAttachedElement;
            ElementReactionType reaction = _enableElementReactions
                ? ElementReactionResolver.ResolveReaction(attackElement, targetEffectiveBeforeHit)
                : ElementReactionType.None;

            double reactionDamageUp = ElementReactionResolver.GetAmplifyingDamageUpPercent(reaction);
            double superconductTakenUp = intendedTarget.SuperconductVulnerabilityTurns > 0
                ? ElementReactionResolver.SuperconductDamageTakenUpPercent
                : 0.0;

            if (reactionDamageUp > 0.0 || superconductTakenUp > 0.0)
            {
                baseResolution = ApplyElementalMultipliers(
                    baseResolution,
                    reactionDamageUp,
                    superconductTakenUp,
                    reaction);
            }

            bool targetHadBlockPower = intendedTarget.BlockPowerBonusRate > 0.0;
            bool actorHadCritCharge = actor.CritChargeBonusRate > 0.0;
            bool actorHadPierceCharge = actor.PierceChargeBonusRate > 0.0;
            DamageResolutionResult finalResolution = EffectResolver.ApplyCombatRolls(
                baseResolution,
                actor,
                intendedTarget,
                _randomSource,
                skillMultiplier);

            rawDamage = finalResolution.FinalDamage;

            if (targetHadBlockPower && finalResolution.IsBlocked)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "格挡之力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "格挡之力");
                }
            }

            if (actorHadCritCharge && finalResolution.IsCrit)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "暴击蓄力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "暴击蓄力");
                }
            }

            if (actorHadPierceCharge && finalResolution.IsPierced)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "破击蓄力" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "破击蓄力");
                }
            }

            if (finalResolution.AppliedTags.Count > 0)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string>(finalResolution.AppliedTags.Count);
                }

                for (int i = 0; i < finalResolution.AppliedTags.Count; i++)
                {
                    AddUniqueTag(triggerTags, finalResolution.AppliedTags[i]);
                }
            }

            // T38【集中】倍率化已在 ResolveMultiplierShares 或 ExecuteAttackStrike 提前解析完成
            if (isFocusRedirected)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "集中转移" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "集中转移");
                }
            }

            DispatchEffectHook(
                CombatTriggerTiming.OnBeforeDamaged,
                sourceUnit: damageReceiver,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: rawDamage,
                reactionType: reaction);

            int unitShieldPeakBeforeHit = damageReceiver.MaxShield;
            int unitShieldAbsorbed = damageReceiver.AbsorbDamageWithShield(rawDamage);
            int hpDamage = Math.Max(0, rawDamage - unitShieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);

            DispatchEffectHook(
                CombatTriggerTiming.OnAfterDamaged,
                sourceUnit: damageReceiver,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: actualDamage,
                reactionType: reaction);

            DispatchEffectHook(
                isUltimate ? CombatTriggerTiming.OnUltimateHit : CombatTriggerTiming.OnBasicAttackHit,
                sourceUnit: actor,
                attacker: actor,
                targetUnit: damageReceiver,
                primaryTarget: intendedTarget,
                damageAmount: actualDamage,
                reactionType: reaction);

            // T28.1【死亡复生-X】致死伤害拦截检查：已于阵亡判定前恢复 HP 并清空阵亡标记，记录清晰标签与事件
            bool deathReviveTriggered = damageReceiver.TryConsumePendingDeathRevive(
                out int deathRevivePercent,
                out int deathReviveRestoredHp);
            if (deathReviveTriggered)
            {
                string reviveTag = $"死亡复生-{deathRevivePercent}";
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { reviveTag };
                }
                else
                {
                    AddUniqueTag(triggerTags, reviveTag);
                }
            }

            // T23.3【格挡之力】单次受击结算完成后立即解除（无论本次是否格挡成功或伤害是否为 0）
            intendedTarget.ConsumeBlockPowerOnHit();
            if (isFocusRedirected)
            {
                damageReceiver.ConsumeBlockPowerOnHit();
            }

            // T25.8【破击蓄力】与【暴击蓄力】与 T39【战役激增】单次攻击判定完成后立即解除
            actor.ConsumePierceChargeOnAttack();
            actor.ConsumeCritChargeOnAttack();
            actor.ConsumeBattleSurgeOnAttack();

            int totalShieldAbsorbed = finalResolution.ShieldAbsorbed + unitShieldAbsorbed;
            int modifierRemainingShield = Math.Max(0, finalResolution.ShieldAmount - finalResolution.ShieldAbsorbed);
            int targetRemainingShield = damageReceiver.CurrentShield + modifierRemainingShield;
            int targetMaxShield = targetRemainingShield > 0
                ? Math.Max(targetRemainingShield, Math.Max(unitShieldPeakBeforeHit, damageReceiver.MaxShield) + finalResolution.ShieldAmount)
                : 0;

            if (unitShieldAbsorbed > 0)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string> { "护盾" };
                }
                else
                {
                    AddUniqueTag(triggerTags, "护盾");
                }
            }

            // 单次效果（暴击蓄力 / 暴击乏力 / 破击蓄力 / 破击乏力）在本次出手判定完成后自动移除，
            // 避免影响后续出手，也不误伤 OnAttackResolved / OnUltimateResolved 新附加的单次效果。
            if (concreteEffectResolver != null)
            {
                if (triggeredOneShots != null && triggeredOneShots.Count > 0)
                {
                    concreteEffectResolver.RemoveModifierInstances(triggeredOneShots);
                }
            }
            else if (_effectResolver != null)
            {
                _effectResolver.ConsumeOneShotModifiers(actor);
            }

            int targetRemainingHp = damageReceiver.CurrentHp;
            int targetMaxHp = damageReceiver.MaxHp;
            bool targetDefeated = !damageReceiver.IsAlive;
            CombatEventKind eventKind = actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack;

            bool actorReachedFullPoints = false;
            if (grantActorAttackPoints && !isUltimate && actor.IsAlive)
            {
                int ultimatePointsGain = finalResolution.IsPierced ? 2 : 1;
                int actorGained = actor.GainUltimatePoints(ultimatePointsGain);
                if (actorGained > 0 && actor.CurrentUltimatePoints == actor.MaxUltimatePoints)
                {
                    actorReachedFullPoints = true;
                }
            }

            // 受击获取点数（T16）：攻击结算命中后，实际承伤方存活时获得 +1 大招点数（受职业上限夹紧不溢出，阵亡不加点）。
            bool receiverReachedFullPoints = false;
            if (damageReceiver.IsAlive)
            {
                int receiverGained = damageReceiver.GainUltimatePoints(1);
                if (receiverGained > 0 && damageReceiver.CurrentUltimatePoints == damageReceiver.MaxUltimatePoints)
                {
                    receiverReachedFullPoints = true;
                }
            }

            // 结算本次出手命中的大招点数词条（kw_point_gain / kw_point_loss / kw_point_drain）。
            int actorPointsBeforeEffects = actor.CurrentUltimatePoints;
            int receiverPointsBeforeEffects = damageReceiver.CurrentUltimatePoints;
            EffectResolver.ApplyUltimatePointEffects(actor, damageReceiver, finalResolution);
            if (actor.IsAlive
                && actor.CurrentUltimatePoints > actorPointsBeforeEffects
                && actor.CurrentUltimatePoints == actor.MaxUltimatePoints)
            {
                actorReachedFullPoints = true;
            }

            if (damageReceiver.IsAlive
                && damageReceiver.CurrentUltimatePoints > receiverPointsBeforeEffects
                && damageReceiver.CurrentUltimatePoints == damageReceiver.MaxUltimatePoints)
            {
                receiverReachedFullPoints = true;
            }

            // T21 / T21.1 元素消耗与附着更新：触发反应时清除目标原附着并解除冻结；未触发反应时仅水/火/雷/草可直接附着
            if (reaction != ElementReactionType.None)
            {
                if (intendedTarget.IsAlive)
                {
                    intendedTarget.ClearElementAttachment();
                    intendedTarget.ClearFreeze();
                }

                if (triggerTags == null)
                {
                    triggerTags = new List<string>(2);
                }

                AddUniqueTag(triggerTags, ElementReactionTypeUtility.FormatDisplayName(reaction));
            }
            else if (attackElement != ElementType.None)
            {
                if (ElementTypeUtility.IsDirectlyAttachable(attackElement))
                {
                    if (damageReceiver.IsAlive)
                    {
                        damageReceiver.ApplyElementAttachment(attackElement);
                    }

                    if (triggerTags == null)
                    {
                        triggerTags = new List<string>(1);
                    }

                    AddUniqueTag(triggerTags, $"元素附着-{ElementTypeUtility.FormatDisplayName(attackElement)}");
                }
            }

            var record = new BattleActionRecord(
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actor.TeamSide,
                actor.InstanceId,
                actor.SlotIndex,
                damageReceiver.TeamSide,
                damageReceiver.InstanceId,
                damageReceiver.SlotIndex,
                eventKind,
                rawDamage,
                actualDamage,
                targetRemainingHp,
                targetMaxHp,
                targetDefeated,
                triggerTags,
                finalResolution.IsCrit,
                finalResolution.IsBlocked,
                finalResolution.IsPierced,
                isUltimate,
                targetRemainingShield,
                totalShieldAbsorbed,
                targetMaxShield,
                attackElement,
                reaction);

            _actionLog.Add(record);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: eventKind,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: rawDamage,
                finalAmount: actualDamage,
                remainingHp: targetRemainingHp,
                maxHp: targetMaxHp,
                triggerTags: triggerTags,
                isCrit: finalResolution.IsCrit,
                isBlocked: finalResolution.IsBlocked,
                isPierced: finalResolution.IsPierced,
                isUltimate: isUltimate,
                shieldAmount: targetRemainingShield,
                shieldAbsorbed: totalShieldAbsorbed,
                shieldMax: targetMaxShield,
                attachedElement: attackElement,
                reactionType: reaction,
                isReactionSecondary: false,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled));

            if (deathReviveTriggered)
            {
                EmitDeathReviveEvent(damageReceiver, deathRevivePercent, deathReviveRestoredHp, turnSequenceInRound);
            }

            _buffHook?.OnAttackResolved(
                actor,
                damageReceiver,
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actualDamage,
                EmitCombatEvent);

            if (isUltimate)
            {
                _ultimateHook?.OnUltimateResolved(
                    actor,
                    damageReceiver,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    actualDamage,
                    EmitCombatEvent);
            }

            if (targetDefeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: rawDamage,
                    finalAmount: actualDamage,
                    triggerTags: triggerTags,
                    reactionType: reaction);
            }

            // T21 / T21.1 反应后置效果结算（超导 / 超载 / 感电 / 绽放 / 扩散 / 结晶 / 冻结），二次溅射可递归触发反应（受 MaxReactionRecursionDepth 保护）
            if (reaction != ElementReactionType.None)
            {
                ExecutePostHitReactionEffects(
                    reaction,
                    actor,
                    damageReceiver,
                    rawDamage,
                    targetEffectiveBeforeHit,
                    turnSequenceInRound,
                    recursionDepth: 0);

                DispatchEffectHook(
                    CombatTriggerTiming.OnElementReaction,
                    sourceUnit: actor,
                    attacker: actor,
                    targetUnit: damageReceiver,
                    primaryTarget: intendedTarget,
                    damageAmount: actualDamage,
                    reactionType: reaction);
            }

            ActionExecuted?.Invoke(record);

            // T39 造成伤害后钩子（如【九重齿轮主脑】阶段三：每次造成伤害后获得【伤害提升-15】和【战役激增-50】）
            int dealtDamage = actualDamage + unitShieldAbsorbed;
            if (dealtDamage > 0 && IsUnitAlive(actor))
            {
                _passiveRuntime.OnAfterDamageDealt(
                    actor,
                    damageReceiver,
                    dealtDamage,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    EmitCombatEvent);
            }

            // T25.8【时空断裂】：大招命中判定为破击时，受击伤害结算完毕后追加 1 次本次实际伤害 100% 的后续伤害
            if (isUltimate
                && actualDamage > 0
                && _passiveRuntime.ShouldApplySpacetimeRuptureOnUltimateHit(actor, finalResolution.IsPierced))
            {
                ExecuteSpacetimeRuptureFollowUp(actor, damageReceiver, actualDamage, turnSequenceInRound);
            }

            // T25.9 大招命中结构化效果（如【融金裂石】给受击方附加【灵力枷锁】）
            if (isUltimate && IsUnitAlive(damageReceiver))
            {
                _passiveRuntime.OnUltimateHit(
                    actor,
                    damageReceiver,
                    finalResolution.IsPierced,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    _playerUnits,
                    _enemyUnits,
                    EmitCombatEvent,
                    (shackleSource, shackleTarget) => ApplySpiritShackle(shackleSource, shackleTarget));
            }

            // T25.8【时空流转】：己方单位受击时，若其正后方（同横排下一列）有存活的【时空流转】持有者，对其施加【点数汲取-1】
            ICharacterBase spacetimeFlowHolder = null;
            bool spacetimeFlowHolderReachedFullPoints = false;
            if (_outcome == BattleOutcome.Ongoing)
            {
                TryTriggerSpacetimeFlowOnHit(
                    damageReceiver,
                    turnSequenceInRound,
                    out spacetimeFlowHolder,
                    out spacetimeFlowHolderReachedFullPoints);
            }

            // T25.7 若未传入自定义 ultimateHook，Core 内部默认执行 Schema v2 大招结构化 effects（如【鎏金敕令】）
            if (isUltimate && _ultimateHook == null)
            {
                _passiveRuntime.OnUltimateResolved(
                    actor,
                    damageReceiver,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    _playerUnits,
                    _enemyUnits,
                    EmitCombatEvent,
                    (assistActor, preferredTarget) => ExecuteAssistAttack(
                        assistActor,
                        preferredTarget,
                        turnSequenceInRound,
                        fromReserve: false));
            }

            if (isUltimate)
            {
                DispatchEffectHook(
                    CombatTriggerTiming.OnUltimateResolved,
                    sourceUnit: actor,
                    attacker: actor,
                    targetUnit: damageReceiver,
                    primaryTarget: intendedTarget,
                    damageAmount: actualDamage,
                    reactionType: reaction);
            }

            // T25.8【时空追溯】：获取大招点数时若当前点数 == 最大点数，立即获得【连携】（受 MaxAssistDepth = 8 保护）
            if (actorReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(actor, turnSequenceInRound);
            }

            if (receiverReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(damageReceiver, turnSequenceInRound);
            }

            if (spacetimeFlowHolderReachedFullPoints)
            {
                TryTriggerSpacetimeTrace(spacetimeFlowHolder, turnSequenceInRound);
            }
        }

        private bool ExecuteAssistAttack(
            ICharacterBase actor,
            ICharacterBase preferredTarget,
            int turnSequenceInRound,
            bool fromReserve)
        {
            if (_outcome != BattleOutcome.Ongoing || !IsUnitAlive(actor) || _currentTurnAssistCount >= MaxAssistDepth)
            {
                return false;
            }

            List<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player ? _enemyUnits : _playerUnits;
            ICharacterBase assistTarget = null;
            if (preferredTarget != null && IsUnitAlive(preferredTarget) && preferredTarget.TeamSide != actor.TeamSide)
            {
                assistTarget = preferredTarget;
            }
            else if (!_targetSelector.TrySelectTarget(actor, opponents, out assistTarget) || !IsUnitAlive(assistTarget))
            {
                return false;
            }

            _currentTurnAssistCount++;
            IReadOnlyList<string> assistTags = fromReserve
                ? (IReadOnlyList<string>)new[] { "连携", "连携储备" }
                : new[] { "连携" };

            ExecuteAttackStrike(
                actor,
                assistTarget,
                turnSequenceInRound,
                allowUltimate: false,
                extraTags: assistTags,
                out _);

            return true;
        }

        internal ICharacterBase ResolveFocusRedirectTarget(ICharacterBase intendedTarget)
        {
            if (!IsUnitAlive(intendedTarget))
            {
                return intendedTarget;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(intendedTarget.TeamSide);
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase candidate = teamUnits[i];
                if (IsUnitAlive(candidate)
                    && candidate.FocusMode != FocusMode.None
                    && !AttackTargetPatternResolver.IsShieldedByStealth(candidate, teamUnits)
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, intendedTarget.InstanceId)
                    && IsCoveredByFocus(candidate, intendedTarget, _config.Rows))
                {
                    return candidate;
                }
            }

            return intendedTarget;
        }

        internal static bool IsCoveredByFocus(ICharacterBase focusHolder, ICharacterBase teammate, int gridRows)
        {
            if (focusHolder == null || teammate == null || focusHolder.FocusMode == FocusMode.None)
            {
                return false;
            }

            if (focusHolder.TeamSide != teammate.TeamSide)
            {
                return false;
            }

            if (StringComparer.Ordinal.Equals(focusHolder.InstanceId, teammate.InstanceId))
            {
                return false;
            }

            int rows = Math.Max(1, gridRows);
            int holderRow = (focusHolder.SlotIndex - 1) % rows;
            int holderCol = (focusHolder.SlotIndex - 1) / rows;
            int targetRow = (teammate.SlotIndex - 1) % rows;
            int targetCol = (teammate.SlotIndex - 1) / rows;

            switch (focusHolder.FocusMode)
            {
                case FocusMode.All:
                    return true;
                case FocusMode.Horizontal:
                    // 九宫格列主序：横向（同行）= {1,4,7} / {2,5,8} / {3,6,9}
                    return holderRow == targetRow;
                case FocusMode.Vertical:
                    // 九宫格列主序：纵向（同列/同排位线）= {1,2,3} / {4,5,6} / {7,8,9}
                    return holderCol == targetCol;
                default:
                    return false;
            }
        }

        private static void EnforceSingleFocusPerTeam(List<ICharacterBase> teamUnits)
        {
            ICharacterBase latestHolder = null;
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (IsUnitAlive(unit) && unit.FocusMode != FocusMode.None)
                {
                    if (latestHolder != null)
                    {
                        latestHolder.ClearFocus();
                    }

                    latestHolder = unit;
                }
            }
        }

        private int ResolveUnitMultiHitCount(ICharacterBase actor, bool isUltimate)
        {
            int bonus = actor != null ? Math.Max(0, actor.BonusMultiHitCount) : 0;
            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitMultiHitCounts.TryGetValue(actor.InstanceId, out int configured)
                && configured > 0)
            {
                return configured + bonus;
            }

            return ExtractPositiveKeywordParamFromProfile(actor, isUltimate, KeywordEffectIds.MultiHit) + bonus;
        }

        private int ResolveUnitAoeExtraCount(ICharacterBase actor, bool isUltimate)
        {
            int bonus = actor != null ? Math.Max(0, actor.BonusAoeExtraCount) : 0;
            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitAoeExtraCounts.TryGetValue(actor.InstanceId, out int configured)
                && configured > 0)
            {
                return configured + bonus;
            }

            return ExtractPositiveKeywordParamFromProfile(actor, isUltimate, KeywordEffectIds.AoeExtra) + bonus;
        }

        private int ExtractPositiveKeywordParamFromProfile(ICharacterBase actor, bool isUltimate, string keywordId)
        {
            if (actor is CharacterBase characterBase && characterBase.Profile != null)
            {
                string skillDesc = isUltimate
                    ? characterBase.Profile.UltimateDescription
                    : characterBase.Profile.BasicAttackDescription;
                if (!string.IsNullOrWhiteSpace(skillDesc))
                {
                    KeywordParseResult parsed = _keywordParser.Parse(skillDesc, maxExpandDepth: 0);
                    for (int i = 0; i < parsed.Tokens.Count; i++)
                    {
                        KeywordTextToken token = parsed.Tokens[i];
                        if (token.IsKeyword
                            && StringComparer.Ordinal.Equals(token.Keyword.Id, keywordId)
                            && token.NumericValue.HasValue
                            && token.NumericValue.Value > 0)
                        {
                            return token.NumericValue.Value;
                        }
                    }
                }
            }

            return 0;
        }

        private void ProcessTeamSmallTurnStart(List<ICharacterBase> teamUnits, int turnSequenceInRound)
        {
            List<ICharacterBase> aliveUnits = BuildSortedAliveQueue(teamUnits);
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                ICharacterBase unit = aliveUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
                }

                OwnerSmallTurnTickResult tick = unit.TickOwnerSmallTurnStart();
                if (!tick.ParasiteTriggered || tick.ParasiteDamage <= 0)
                {
                    continue;
                }

                ICharacterBase source = FindUnitById(tick.ParasiteSourceUnitId);
                TeamSide sourceSide = source != null
                    ? source.TeamSide
                    : (unit.TeamSide == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player);
                string sourceId = source != null ? source.InstanceId : tick.ParasiteSourceUnitId;
                int sourceSlot = source != null ? source.SlotIndex : 0;

                int actualDamage = unit.TakeDamage(tick.ParasiteDamage);
                bool parasiteRevived = unit.TryConsumePendingDeathRevive(
                    out int parasiteRevivePct,
                    out int parasiteReviveHp);
                string parasiteTag = $"寄生-{tick.ParasiteDamage}";
                var parasiteTags = parasiteRevived
                    ? new[] { parasiteTag, $"死亡复生-{parasiteRevivePct}" }
                    : new[] { parasiteTag };

                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                    attackerSide: sourceSide,
                    attackerId: sourceId,
                    attackerSlot: sourceSlot,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: tick.ParasiteDamage,
                    finalAmount: actualDamage,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: parasiteTags,
                    detailText: parasiteTag,
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    attachedElement: ElementType.None,
                    reactionType: tick.ParasiteReactionType,
                    isReactionSecondary: true,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.IsAlive ? unit.AttachedElement : ElementType.None,
                    targetIsFrozen: unit.IsAlive && unit.IsFrozen,
                    targetIsStealthed: unit.IsAlive && unit.IsStealthed,
                    targetIsFocused: unit.IsAlive && unit.HasFocus,
                    targetIsShackled: unit.IsAlive && unit.IsSpiritShackled));

                if (parasiteRevived)
                {
                    EmitDeathReviveEvent(unit, parasiteRevivePct, parasiteReviveHp, turnSequenceInRound);
                }

                if (!unit.IsAlive)
                {
                    HandleUnitDefeated(
                        defeatedUnit: unit,
                        attackerSide: sourceSide,
                        attackerId: sourceId,
                        attackerSlot: sourceSlot,
                        turnSequenceInRound: turnSequenceInRound,
                        rawAmount: tick.ParasiteDamage,
                        finalAmount: actualDamage,
                        triggerTags: parasiteTags,
                        reactionType: tick.ParasiteReactionType,
                        detailText: parasiteTag,
                        isReactionSecondary: true);
                }

                // 施加该寄生的攻击者若存活则同步获得等量【生命补给-X】，若已阵亡则跳过回血
                if (source != null && IsUnitAlive(source))
                {
                    int actualHeal = source.Heal(tick.ParasiteDamage);
                    if (actualHeal > 0)
                    {
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.Heal,
                            attackerSide: source.TeamSide,
                            attackerId: source.InstanceId,
                            attackerSlot: source.SlotIndex,
                            targetSide: source.TeamSide,
                            targetId: source.InstanceId,
                            targetSlot: source.SlotIndex,
                            rawAmount: tick.ParasiteDamage,
                            finalAmount: actualHeal,
                            remainingHp: source.CurrentHp,
                            maxHp: source.MaxHp,
                            triggerTags: new[] { $"生命补给-{tick.ParasiteDamage}", parasiteTag },
                            detailText: $"生命补给 +{actualHeal}",
                            shieldAmount: source.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: source.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: tick.ParasiteReactionType,
                            isReactionSecondary: true));
                    }
                }
            }

            EvaluateWipeoutOutcome();
        }

        private void ProcessFullRoundEndElementClear()
        {
            ProcessTeamFullRoundEndElementClear(_playerUnits);
            ProcessTeamFullRoundEndElementClear(_enemyUnits);
        }

        private void ProcessTeamFullRoundEndElementClear(List<ICharacterBase> teamUnits)
        {
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
                }

                ElementType beforeElement = unit.AttachedElement;
                bool beforeFrozen = unit.IsFrozen;
                bool cleared = unit.TickFullRoundEnd();
                if (cleared || beforeElement != unit.AttachedElement || beforeFrozen != unit.IsFrozen)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: _activeTurnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: unit.TeamSide,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: 0,
                        maxHp: 0,
                        triggerTags: new[] { "元素摆脱" },
                        detailText: string.Empty,
                        attachedElement: ElementType.None,
                        reactionType: ElementReactionType.None,
                        isReactionSecondary: false,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: unit.AttachedElement,
                        targetIsFrozen: unit.IsFrozen,
                        targetIsStealthed: unit.IsStealthed,
                        targetIsFocused: unit.HasFocus,
                        targetIsShackled: unit.IsSpiritShackled));
                }
            }
        }

        private void ProcessFullRoundEndElementConvert()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (IsUnitAlive(unit))
                {
                    unit.TickElementConvertFullRoundEnd();
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (IsUnitAlive(unit))
                {
                    unit.TickElementConvertFullRoundEnd();
                }
            }
        }

        private void EmitDeathReviveEvent(
            ICharacterBase unit,
            int restorePercent,
            int restoredHp,
            int turnSequenceInRound)
        {
            string reviveTag = $"死亡复生-{restorePercent}";
            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.Heal,
                attackerSide: unit.TeamSide,
                attackerId: unit.InstanceId,
                attackerSlot: unit.SlotIndex,
                targetSide: unit.TeamSide,
                targetId: unit.InstanceId,
                targetSlot: unit.SlotIndex,
                rawAmount: restoredHp,
                finalAmount: restoredHp,
                remainingHp: unit.CurrentHp,
                maxHp: unit.MaxHp,
                triggerTags: new[] { reviveTag },
                detailText: $"{reviveTag} +{restoredHp}",
                shieldAmount: unit.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: unit.MaxShield));

            _passiveRuntime.OnUnitDeathRevived(
                unit,
                GetTeamUnits(unit.TeamSide),
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                EmitCombatEvent);
        }

        private void ExecutePostHitReactionEffects(
            ElementReactionType reaction,
            ICharacterBase actor,
            ICharacterBase target,
            int referenceDamage,
            ElementType targetEffectiveBeforeHit,
            int turnSequenceInRound,
            int recursionDepth)
        {
            switch (reaction)
            {
                case ElementReactionType.Freeze:
                {
                    if (IsUnitAlive(target))
                    {
                        target.ApplyFreeze();
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: target.TeamSide,
                            targetId: target.InstanceId,
                            targetSlot: target.SlotIndex,
                            rawAmount: 1,
                            finalAmount: 1,
                            remainingHp: target.CurrentHp,
                            maxHp: target.MaxHp,
                            triggerTags: new[] { "冻结" },
                            detailText: "冻结",
                            shieldAmount: target.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: target.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Freeze,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: target.AttachedElement,
                            targetIsFrozen: target.IsFrozen,
                            targetIsStealthed: target.IsStealthed,
                            targetIsFocused: target.HasFocus,
                            targetIsShackled: target.IsSpiritShackled));
                    }

                    break;
                }

                case ElementReactionType.Superconduct:
                {
                    if (IsUnitAlive(target))
                    {
                        target.ApplySuperconductVulnerability(ElementReactionResolver.SuperconductDurationTurns);
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: target.TeamSide,
                            targetId: target.InstanceId,
                            targetSlot: target.SlotIndex,
                            rawAmount: ElementReactionResolver.SuperconductDurationTurns,
                            finalAmount: ElementReactionResolver.SuperconductDurationTurns,
                            remainingHp: target.CurrentHp,
                            maxHp: target.MaxHp,
                            triggerTags: new[] { "超导", "受伤提升-50" },
                            detailText: "超导 受伤提升-50",
                            shieldAmount: target.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: target.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Superconduct,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: target.AttachedElement,
                            targetIsFrozen: target.IsFrozen,
                            targetIsStealthed: target.IsStealthed,
                            targetIsFocused: target.HasFocus,
                            targetIsShackled: target.IsSpiritShackled));
                    }

                    break;
                }

                case ElementReactionType.Overload:
                {
                    int splashDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.OverloadSplashDamageRatio);
                    var victims = new List<ICharacterBase>(5);
                    // 受击目标本身不重复吃超载
                    var seenIds = new HashSet<string>(StringComparer.Ordinal) { target.InstanceId };
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);

                    // 保留攻击方自身 50% 自伤（若攻击方与受击目标非同一人）
                    TryAddAliveVictim(actor, victims, seenIds);

                    int targetRow = (target.SlotIndex - 1) % _config.Rows;
                    int targetCol = (target.SlotIndex - 1) / _config.Rows;
                    // 受击目标周围前后上下 4 格存活角色（列主序：前=col-1，后=col+1，上=row-1，下=row+1）
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol - 1), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol + 1), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow - 1, targetCol), victims, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow + 1, targetCol), victims, seenIds);

                    var overloadTags = new[] { "超载", "元素附着-火" };
                    for (int i = 0; i < victims.Count; i++)
                    {
                        ApplySecondaryReactionHit(
                            actor: actor,
                            victim: victims[i],
                            damage: splashDamage,
                            reaction: ElementReactionType.Overload,
                            secondaryAttachment: ElementType.Pyro,
                            tags: overloadTags,
                            detailText: "超载溅射",
                            turnSequenceInRound: turnSequenceInRound,
                            recursionDepth: recursionDepth);
                    }

                    break;
                }

                case ElementReactionType.ElectroCharged:
                {
                    if (IsUnitAlive(target))
                    {
                        target.ApplyElectroChargedMark();
                    }

                    int chainDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.ElectroChargedChainDamageRatio);
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);
                    List<ICharacterBase> aliveTargets = BuildSortedAliveQueue(targetTeamUnits);
                    var chainTags = new[] { "感电", "电流感应" };

                    for (int i = 0; i < aliveTargets.Count; i++)
                    {
                        ICharacterBase candidate = aliveTargets[i];
                        // 本次受击目标本身已由主攻击结算 100% 伤害，按实际结算去重避免重复扣血
                        if (StringComparer.Ordinal.Equals(candidate.InstanceId, target.InstanceId))
                        {
                            continue;
                        }

                        if (!candidate.HasElectroChargedMark)
                        {
                            continue;
                        }

                        ApplySecondaryReactionHit(
                            actor: actor,
                            victim: candidate,
                            damage: chainDamage,
                            reaction: ElementReactionType.ElectroCharged,
                            secondaryAttachment: ElementType.None,
                            tags: chainTags,
                            detailText: "感电传导",
                            turnSequenceInRound: turnSequenceInRound,
                            recursionDepth: recursionDepth);
                    }

                    break;
                }

                case ElementReactionType.BloomHydro:
                {
                    ApplyBloomReaction(
                        actor: actor,
                        target: target,
                        reaction: ElementReactionType.BloomHydro,
                        parasiteDamage: ElementReactionResolver.BloomHydroParasiteDamage,
                        durationTurns: ElementReactionResolver.BloomHydroDurationTurns,
                        healAmount: ElementReactionResolver.BloomHydroHealAmount,
                        turnSequenceInRound: turnSequenceInRound);
                    break;
                }

                case ElementReactionType.BloomElectro:
                {
                    ApplyBloomReaction(
                        actor: actor,
                        target: target,
                        reaction: ElementReactionType.BloomElectro,
                        parasiteDamage: ElementReactionResolver.BloomElectroParasiteDamage,
                        durationTurns: ElementReactionResolver.BloomElectroDurationTurns,
                        healAmount: ElementReactionResolver.BloomElectroHealAmount,
                        turnSequenceInRound: turnSequenceInRound);
                    break;
                }

                case ElementReactionType.Swirl:
                {
                    if (targetEffectiveBeforeHit == ElementType.None)
                    {
                        break;
                    }

                    int swirlDamage = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.SwirlSplashDamageRatio);
                    int targetRow = (target.SlotIndex - 1) % _config.Rows;
                    int targetCol = (target.SlotIndex - 1) / _config.Rows;

                    var neighbors = new List<ICharacterBase>(4);
                    var seenIds = new HashSet<string>(StringComparer.Ordinal) { target.InstanceId };
                    List<ICharacterBase> targetTeamUnits = GetTeamUnits(target.TeamSide);
                    // 目标周围角色（前、后、上、下）
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol - 1), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow, targetCol + 1), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow - 1, targetCol), neighbors, seenIds);
                    TryAddAliveVictim(FindAliveUnitAt(targetTeamUnits, targetRow + 1, targetCol), neighbors, seenIds);

                    var swirlTags = new[]
                    {
                        "扩散",
                        $"元素附着-{ElementTypeUtility.FormatDisplayName(targetEffectiveBeforeHit)}"
                    };

                    for (int i = 0; i < neighbors.Count; i++)
                    {
                        ApplySecondaryReactionHit(
                            actor: actor,
                            victim: neighbors[i],
                            damage: swirlDamage,
                            reaction: ElementReactionType.Swirl,
                            secondaryAttachment: targetEffectiveBeforeHit,
                            tags: swirlTags,
                            detailText: "扩散溅射",
                            turnSequenceInRound: turnSequenceInRound,
                            recursionDepth: recursionDepth);
                    }

                    break;
                }

                case ElementReactionType.Crystallize:
                {
                    if (!IsUnitAlive(actor))
                    {
                        break;
                    }

                    int shieldGain = ElementReactionResolver.ScaleReactionAmount(
                        referenceDamage,
                        ElementReactionResolver.CrystallizeShieldRatio);
                    int actualGained = shieldGain > 0 ? actor.GainShield(shieldGain) : 0;
                    if (actualGained > 0)
                    {
                        EmitCombatEvent(new BattleCombatEvent(
                            roundIndex: _currentRound,
                            turnIndex: turnSequenceInRound,
                            firstMover: _firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: actor.TeamSide,
                            attackerId: actor.InstanceId,
                            attackerSlot: actor.SlotIndex,
                            targetSide: actor.TeamSide,
                            targetId: actor.InstanceId,
                            targetSlot: actor.SlotIndex,
                            rawAmount: shieldGain,
                            finalAmount: actualGained,
                            remainingHp: actor.CurrentHp,
                            maxHp: actor.MaxHp,
                            triggerTags: new[] { "结晶", "结晶护盾" },
                            detailText: $"结晶护盾 +{actualGained}",
                            shieldAmount: actor.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: actor.MaxShield,
                            attachedElement: ElementType.None,
                            reactionType: ElementReactionType.Crystallize,
                            isReactionSecondary: true,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: actor.AttachedElement,
                            targetIsFrozen: actor.IsFrozen,
                            targetIsStealthed: actor.IsStealthed,
                            targetIsFocused: actor.HasFocus,
                            targetIsShackled: actor.IsSpiritShackled));
                    }

                    break;
                }
            }
        }

        private void ApplyBloomReaction(
            ICharacterBase actor,
            ICharacterBase target,
            ElementReactionType reaction,
            int parasiteDamage,
            int durationTurns,
            int healAmount,
            int turnSequenceInRound)
        {
            string reactionName = ElementReactionTypeUtility.FormatDisplayName(reaction);
            if (IsUnitAlive(target))
            {
                target.ApplyParasite(parasiteDamage, durationTurns, actor.InstanceId, reaction);
            }

            if (IsUnitAlive(actor) && healAmount > 0)
            {
                int actualHeal = actor.Heal(healAmount);
                if (actualHeal > 0)
                {
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: turnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.Heal,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: actor.TeamSide,
                        targetId: actor.InstanceId,
                        targetSlot: actor.SlotIndex,
                        rawAmount: healAmount,
                        finalAmount: actualHeal,
                        remainingHp: actor.CurrentHp,
                        maxHp: actor.MaxHp,
                        triggerTags: new[] { reactionName, $"生命补给-{healAmount}" },
                        detailText: $"生命补给 +{actualHeal}",
                        shieldAmount: actor.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: actor.MaxShield,
                        attachedElement: ElementType.None,
                        reactionType: reaction,
                        isReactionSecondary: true));
                }
            }
        }

        private void ApplySecondaryReactionHit(
            ICharacterBase actor,
            ICharacterBase victim,
            int damage,
            ElementReactionType reaction,
            ElementType secondaryAttachment,
            IReadOnlyList<string> tags,
            string detailText,
            int turnSequenceInRound,
            int recursionDepth)
        {
            if (!IsUnitAlive(victim))
            {
                return;
            }

            // T21.1 二次溅射允许递归进入元素反应判定（受 MaxReactionRecursionDepth = 8 保护）
            ElementType victimEffectiveBeforeHit = victim.EffectiveAttachedElement;
            ElementReactionType chainedReaction = (_enableElementReactions
                && secondaryAttachment != ElementType.None
                && recursionDepth < MaxReactionRecursionDepth)
                ? ElementReactionResolver.ResolveReaction(secondaryAttachment, victimEffectiveBeforeHit)
                : ElementReactionType.None;

            double chainedDamageUp = ElementReactionResolver.GetAmplifyingDamageUpPercent(chainedReaction);
            double victimSuperconductTakenUp = victim.HasSuperconductVulnerability
                ? ElementReactionResolver.SuperconductDamageTakenUpPercent
                : 0.0;
            double totalMultiplier = (1.0 + chainedDamageUp) * (1.0 + victimSuperconductTakenUp);
            int safeDamage = totalMultiplier > 1.0
                ? ElementReactionResolver.ScaleReactionAmount(Math.Max(0, damage), totalMultiplier)
                : Math.Max(0, damage);

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(victim);
            bool focusRedirected = !ReferenceEquals(damageReceiver, victim)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, victim.InstanceId);

            int shieldPeakBefore = damageReceiver.MaxShield;
            int shieldAbsorbed = damageReceiver.AbsorbDamageWithShield(safeDamage);
            int hpDamage = Math.Max(0, safeDamage - shieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);
            bool secondaryRevived = damageReceiver.TryConsumePendingDeathRevive(
                out int secondaryRevivePct,
                out int secondaryReviveHp);
            bool defeated = !damageReceiver.IsAlive;

            if (chainedReaction != ElementReactionType.None)
            {
                if (victim.IsAlive)
                {
                    victim.ClearElementAttachment();
                    victim.ClearFreeze();
                }
            }
            else if (!defeated && ElementTypeUtility.IsDirectlyAttachable(secondaryAttachment))
            {
                damageReceiver.ApplyElementAttachment(secondaryAttachment);
            }

            ElementReactionType emittedReaction = chainedReaction != ElementReactionType.None
                ? chainedReaction
                : reaction;
            IReadOnlyList<string> emittedTags = tags;
            string emittedDetail = detailText;
            if (chainedReaction != ElementReactionType.None || victimSuperconductTakenUp > 0.0 || focusRedirected || secondaryRevived)
            {
                var mergedTags = new List<string>((tags != null ? tags.Count : 0) + 4);
                if (tags != null)
                {
                    for (int i = 0; i < tags.Count; i++)
                    {
                        AddUniqueTag(mergedTags, tags[i]);
                    }
                }

                if (focusRedirected)
                {
                    AddUniqueTag(mergedTags, "集中转移");
                }

                if (secondaryRevived)
                {
                    AddUniqueTag(mergedTags, $"死亡复生-{secondaryRevivePct}");
                }

                if (victimSuperconductTakenUp > 0.0)
                {
                    AddUniqueTag(mergedTags, "受伤提升-50");
                }

                if (chainedReaction != ElementReactionType.None)
                {
                    string chainedName = ElementReactionTypeUtility.FormatDisplayName(chainedReaction);
                    AddUniqueTag(mergedTags, chainedName);
                    emittedDetail = string.IsNullOrWhiteSpace(detailText)
                        ? chainedName
                        : $"{detailText}->{chainedName}";
                }

                emittedTags = mergedTags;
            }

            int remainingShield = damageReceiver.CurrentShield;
            int maxShield = remainingShield > 0
                ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, damageReceiver.MaxShield))
                : 0;

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: safeDamage,
                finalAmount: actualDamage,
                remainingHp: damageReceiver.CurrentHp,
                maxHp: damageReceiver.MaxHp,
                triggerTags: emittedTags,
                detailText: emittedDetail,
                shieldAmount: remainingShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: maxShield,
                attachedElement: secondaryAttachment,
                reactionType: emittedReaction,
                isReactionSecondary: true,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled));

            if (secondaryRevived)
            {
                EmitDeathReviveEvent(damageReceiver, secondaryRevivePct, secondaryReviveHp, turnSequenceInRound);
            }

            if (defeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: safeDamage,
                    finalAmount: actualDamage,
                    triggerTags: emittedTags,
                    reactionType: emittedReaction,
                    detailText: emittedDetail,
                    isReactionSecondary: true);
            }

            if (chainedReaction != ElementReactionType.None)
            {
                ExecutePostHitReactionEffects(
                    reaction: chainedReaction,
                    actor: actor,
                    target: damageReceiver,
                    referenceDamage: safeDamage,
                    targetEffectiveBeforeHit: victimEffectiveBeforeHit,
                    turnSequenceInRound: turnSequenceInRound,
                    recursionDepth: recursionDepth + 1);
            }
        }

        private List<ICharacterBase> GetTeamUnits(TeamSide side)
        {
            return side == TeamSide.Player ? _playerUnits : _enemyUnits;
        }

        private static DamageResolutionResult ApplyElementalMultipliers(
            DamageResolutionResult baseResolution,
            double extraOutgoingBonus,
            double extraIncomingBonus,
            ElementReactionType reaction)
        {
            double nextOutgoingBonus = baseResolution.OutgoingBonusPercent + extraOutgoingBonus;
            double nextIncomingBonus = baseResolution.IncomingBonusPercent + extraIncomingBonus;
            double nextOutgoingMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                1.0 + nextOutgoingBonus - baseResolution.OutgoingReductionPercent);
            double nextIncomingMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                1.0 + nextIncomingBonus - baseResolution.IncomingReductionPercent);
            double nextNetMult = Math.Max(
                DamageModifierContext.MinMultiplier,
                nextOutgoingMult * nextIncomingMult);

            int multipliedDamage = ElementReactionResolver.ScaleReactionAmount(
                baseResolution.EffectiveBaseDamage,
                nextNetMult);
            int preShield = EffectResolver.ApplyFlatDamageModifiers(
                multipliedDamage,
                baseResolution.FlatDamageUp,
                baseResolution.FlatDamageDown);
            int shieldAbsorbed = Math.Min(preShield, baseResolution.ShieldAmount);
            int finalDamage = Math.Max(0, preShield - shieldAbsorbed);

            var tags = new List<string>(baseResolution.AppliedTags.Count + 2);
            for (int i = 0; i < baseResolution.AppliedTags.Count; i++)
            {
                AddUniqueTag(tags, baseResolution.AppliedTags[i]);
            }

            if (extraOutgoingBonus > 0.0 && reaction != ElementReactionType.None)
            {
                AddUniqueTag(tags, ElementReactionTypeUtility.FormatDisplayName(reaction));
            }

            if (extraIncomingBonus > 0.0)
            {
                AddUniqueTag(tags, "受伤提升-50");
            }

            return new DamageResolutionResult(
                baseDamage: baseResolution.BaseDamage,
                finalDamage: finalDamage,
                outgoingMultiplier: nextOutgoingMult,
                incomingMultiplier: nextIncomingMult,
                netMultiplier: nextNetMult,
                outgoingBonusPercent: nextOutgoingBonus,
                outgoingReductionPercent: baseResolution.OutgoingReductionPercent,
                incomingBonusPercent: nextIncomingBonus,
                incomingReductionPercent: baseResolution.IncomingReductionPercent,
                hasModifiersApplied: true,
                appliedTags: tags,
                critDamageBonusPercent: baseResolution.CritDamageBonusPercent,
                isCrit: baseResolution.IsCrit,
                isBlocked: baseResolution.IsBlocked,
                isPierced: baseResolution.IsPierced,
                critMultiplier: baseResolution.CritMultiplier,
                blockOrPierceMultiplier: baseResolution.BlockOrPierceMultiplier,
                critDamageReductionPercent: baseResolution.CritDamageReductionPercent,
                critRateBonusPercent: baseResolution.CritRateBonusPercent,
                critRateReductionPercent: baseResolution.CritRateReductionPercent,
                blockRateBonusPercent: baseResolution.BlockRateBonusPercent,
                blockRateReductionPercent: baseResolution.BlockRateReductionPercent,
                pierceRateBonusPercent: baseResolution.PierceRateBonusPercent,
                pierceRateReductionPercent: baseResolution.PierceRateReductionPercent,
                effectiveBaseDamage: baseResolution.EffectiveBaseDamage,
                attackFlatBonus: baseResolution.AttackFlatBonus,
                attackFlatReduction: baseResolution.AttackFlatReduction,
                defenseFlatBonus: baseResolution.DefenseFlatBonus,
                defenseFlatReduction: baseResolution.DefenseFlatReduction,
                shieldAmount: baseResolution.ShieldAmount,
                shieldAbsorbed: shieldAbsorbed,
                pointGainAmount: baseResolution.PointGainAmount,
                pointLossAmount: baseResolution.PointLossAmount,
                pointDrainAmount: baseResolution.PointDrainAmount,
                attachedElement: baseResolution.AttachedElement,
                flatDamageUp: baseResolution.FlatDamageUp,
                flatDamageDown: baseResolution.FlatDamageDown,
                attackMultiplierBonusPercent: baseResolution.AttackMultiplierBonusPercent);
        }

        private ICharacterBase FindUnitById(string instanceId)
        {
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                return null;
            }

            for (int i = 0; i < _playerUnits.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_playerUnits[i].InstanceId, instanceId))
                {
                    return _playerUnits[i];
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_enemyUnits[i].InstanceId, instanceId))
                {
                    return _enemyUnits[i];
                }
            }

            return null;
        }

        private ICharacterBase FindAliveUnitAt(List<ICharacterBase> teamUnits, int row, int col)
        {
            if (teamUnits == null
                || row < 0 || row >= _config.Rows
                || col < 0 || col >= _config.Cols)
            {
                return null;
            }

            int targetSlot = (col * _config.Rows) + row + 1;
            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (IsUnitAlive(unit) && unit.SlotIndex == targetSlot)
                {
                    return unit;
                }
            }

            return null;
        }

        private static void TryAddAliveVictim(
            ICharacterBase unit,
            List<ICharacterBase> destination,
            HashSet<string> seenIds)
        {
            if (IsUnitAlive(unit) && seenIds.Add(unit.InstanceId))
            {
                destination.Add(unit);
            }
        }

        private ElementType ResolveAttackElement(
            ICharacterBase actor,
            bool isUltimate,
            DamageResolutionResult resolution)
        {
            if (resolution != null && resolution.AttachedElement != ElementType.None)
            {
                return resolution.AttachedElement;
            }

            if (actor != null
                && !string.IsNullOrWhiteSpace(actor.InstanceId)
                && _unitAttackElements.TryGetValue(actor.InstanceId, out ElementType overrideElement)
                && overrideElement != ElementType.None)
            {
                return overrideElement;
            }

            if (isUltimate
                && _passiveRuntime.TryResolveStructuredUltimateAttackElement(actor, out ElementType structuredElement))
            {
                return actor != null && actor.ConvertedElement != ElementType.None
                    ? actor.EffectiveElement
                    : structuredElement;
            }

            if (!isUltimate
                && _passiveRuntime.TryResolveStructuredBasicAttackElement(actor, out ElementType structuredBasicElement))
            {
                return actor != null && actor.ConvertedElement != ElementType.None
                    ? actor.EffectiveElement
                    : structuredBasicElement;
            }

            if (actor is CharacterBase characterBase && characterBase.Profile != null)
            {
                string skillDesc = isUltimate
                    ? characterBase.Profile.UltimateDescription
                    : characterBase.Profile.BasicAttackDescription;
                if (_keywordParser.HasElementAttachmentKeyword(skillDesc) && actor.EffectiveElement != ElementType.None)
                {
                    return actor.EffectiveElement;
                }
            }

            if (actor != null && actor.EffectiveElement != ElementType.None)
            {
                return actor.EffectiveElement;
            }

            return ElementType.None;
        }

        private void ExecuteSpacetimeRuptureFollowUp(
            ICharacterBase actor,
            ICharacterBase originalTarget,
            int followUpDamage,
            int turnSequenceInRound)
        {
            if (originalTarget == null || followUpDamage <= 0)
            {
                return;
            }

            ICharacterBase ruptureTarget = IsUnitAlive(originalTarget)
                ? originalTarget
                : FindFirstAliveUnitBehindInSameRow(originalTarget);
            if (!IsUnitAlive(ruptureTarget))
            {
                return;
            }

            ICharacterBase damageReceiver = ResolveFocusRedirectTarget(ruptureTarget);
            bool focusRedirected = !ReferenceEquals(damageReceiver, ruptureTarget)
                && !StringComparer.Ordinal.Equals(damageReceiver.InstanceId, ruptureTarget.InstanceId);

            int shieldPeakBefore = damageReceiver.MaxShield;
            int shieldAbsorbed = damageReceiver.AbsorbDamageWithShield(followUpDamage);
            int hpDamage = Math.Max(0, followUpDamage - shieldAbsorbed);
            int actualDamage = damageReceiver.TakeDamage(hpDamage);
            bool ruptureRevived = damageReceiver.TryConsumePendingDeathRevive(
                out int ruptureRevivePct,
                out int ruptureReviveHp);
            bool defeated = !damageReceiver.IsAlive;

            var tagList = new List<string>(3) { CharacterPassiveRuntime.SpacetimeRuptureTag };
            if (focusRedirected)
            {
                tagList.Add("集中转移");
            }

            if (ruptureRevived)
            {
                tagList.Add($"死亡复生-{ruptureRevivePct}");
            }

            string[] tags = tagList.ToArray();

            int remainingShield = damageReceiver.CurrentShield;
            int maxShield = remainingShield > 0
                ? Math.Max(remainingShield, Math.Max(shieldPeakBefore, damageReceiver.MaxShield))
                : 0;

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: damageReceiver.TeamSide,
                targetId: damageReceiver.InstanceId,
                targetSlot: damageReceiver.SlotIndex,
                rawAmount: followUpDamage,
                finalAmount: actualDamage,
                remainingHp: damageReceiver.CurrentHp,
                maxHp: damageReceiver.MaxHp,
                triggerTags: tags,
                detailText: CharacterPassiveRuntime.SpacetimeRuptureTag,
                shieldAmount: remainingShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: maxShield,
                attachedElement: ElementType.None,
                reactionType: ElementReactionType.None,
                isReactionSecondary: true,
                hasElementStateSnapshot: true,
                targetAttachedElement: damageReceiver.IsAlive ? damageReceiver.AttachedElement : ElementType.None,
                targetIsFrozen: damageReceiver.IsAlive && damageReceiver.IsFrozen,
                targetIsStealthed: damageReceiver.IsAlive && damageReceiver.IsStealthed,
                targetIsFocused: damageReceiver.IsAlive && damageReceiver.HasFocus,
                targetIsShackled: damageReceiver.IsAlive && damageReceiver.IsSpiritShackled));

            if (ruptureRevived)
            {
                EmitDeathReviveEvent(damageReceiver, ruptureRevivePct, ruptureReviveHp, turnSequenceInRound);
            }

            if (defeated)
            {
                HandleUnitDefeated(
                    defeatedUnit: damageReceiver,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    turnSequenceInRound: turnSequenceInRound,
                    rawAmount: followUpDamage,
                    finalAmount: actualDamage,
                    triggerTags: tags,
                    reactionType: ElementReactionType.None,
                    detailText: CharacterPassiveRuntime.SpacetimeRuptureTag,
                    isReactionSecondary: true);
            }
        }

        private ICharacterBase FindFirstAliveUnitBehindInSameRow(ICharacterBase unit)
        {
            if (unit == null)
            {
                return null;
            }

            List<ICharacterBase> teamUnits = GetTeamUnits(unit.TeamSide);
            int row = (unit.SlotIndex - 1) % _config.Rows;
            int col = (unit.SlotIndex - 1) / _config.Rows;

            for (int nextCol = col + 1; nextCol < _config.Cols; nextCol++)
            {
                ICharacterBase candidate = FindAliveUnitAt(teamUnits, row, nextCol);
                if (candidate != null)
                {
                    return candidate;
                }
            }

            return null;
        }

        private void TryTriggerSpacetimeFlowOnHit(
            ICharacterBase hitFrontUnit,
            int turnSequenceInRound,
            out ICharacterBase holder,
            out bool holderReachedFullPoints)
        {
            holder = null;
            holderReachedFullPoints = false;
            if (hitFrontUnit == null)
            {
                return;
            }

            int row = (hitFrontUnit.SlotIndex - 1) % _config.Rows;
            int col = (hitFrontUnit.SlotIndex - 1) / _config.Rows;
            List<ICharacterBase> teamUnits = GetTeamUnits(hitFrontUnit.TeamSide);
            ICharacterBase behindUnit = FindAliveUnitAt(teamUnits, row, col + 1);
            if (!IsUnitAlive(behindUnit) || !_passiveRuntime.IsSpacetimeFlowActive(behindUnit))
            {
                return;
            }

            if (hitFrontUnit.IsImmuneToPointDrain)
            {
                return;
            }

            holder = behindUnit;
            UltimatePointEffectResult drainResult = EffectResolver.ResolvePointDrain(behindUnit, hitFrontUnit, 1);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: behindUnit.TeamSide,
                attackerId: behindUnit.InstanceId,
                attackerSlot: behindUnit.SlotIndex,
                targetSide: hitFrontUnit.TeamSide,
                targetId: hitFrontUnit.InstanceId,
                targetSlot: hitFrontUnit.SlotIndex,
                rawAmount: 1,
                finalAmount: drainResult.SourcePointsGained,
                remainingHp: hitFrontUnit.CurrentHp,
                maxHp: hitFrontUnit.MaxHp,
                triggerTags: new[] { CharacterPassiveRuntime.SpacetimeFlowTag, "点数汲取-1" },
                detailText: $"{CharacterPassiveRuntime.SpacetimeFlowTag} 点数汲取-1",
                shieldAmount: hitFrontUnit.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: hitFrontUnit.MaxShield));

            if (drainResult.SourcePointsGained > 0
                && behindUnit.MaxUltimatePoints > 0
                && behindUnit.CurrentUltimatePoints == behindUnit.MaxUltimatePoints)
            {
                holderReachedFullPoints = true;
            }
        }

        private void TryTriggerSpacetimeTrace(ICharacterBase unit, int turnSequenceInRound)
        {
            if (_outcome != BattleOutcome.Ongoing
                || !IsUnitAlive(unit)
                || !_passiveRuntime.IsSpacetimeTraceActive(unit)
                || unit.MaxUltimatePoints <= 0
                || unit.CurrentUltimatePoints != unit.MaxUltimatePoints
                || _currentTurnAssistCount >= MaxAssistDepth)
            {
                return;
            }

            List<ICharacterBase> opponents = unit.TeamSide == TeamSide.Player ? _enemyUnits : _playerUnits;
            if (!HasAliveUnit(opponents))
            {
                return;
            }

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: unit.TeamSide,
                attackerId: unit.InstanceId,
                attackerSlot: unit.SlotIndex,
                targetSide: unit.TeamSide,
                targetId: unit.InstanceId,
                targetSlot: unit.SlotIndex,
                rawAmount: unit.CurrentUltimatePoints,
                finalAmount: unit.CurrentUltimatePoints,
                remainingHp: unit.CurrentHp,
                maxHp: unit.MaxHp,
                triggerTags: new[] { CharacterPassiveRuntime.SpacetimeTraceTag, "连携" },
                detailText: $"{CharacterPassiveRuntime.SpacetimeTraceTag} 连携",
                shieldAmount: unit.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: unit.MaxShield));

            ExecuteAssistAttack(unit, preferredTarget: null, turnSequenceInRound, fromReserve: false);
        }

        private void HandleUnitDefeated(
            ICharacterBase defeatedUnit,
            TeamSide attackerSide,
            string attackerId,
            int attackerSlot,
            int turnSequenceInRound,
            int rawAmount,
            int finalAmount,
            IReadOnlyList<string> triggerTags,
            ElementReactionType reactionType,
            string detailText = "",
            bool isReactionSecondary = false)
        {
            ICharacterBase attackerUnit = FindUnitById(attackerSide, attackerId);
            DispatchEffectHook(
                CombatTriggerTiming.OnBeforeDeath,
                sourceUnit: defeatedUnit,
                attacker: attackerUnit,
                targetUnit: defeatedUnit,
                primaryTarget: defeatedUnit,
                damageAmount: finalAmount,
                reactionType: reactionType);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: CombatEventKind.UnitDefeated,
                attackerSide: attackerSide,
                attackerId: attackerId,
                attackerSlot: attackerSlot,
                targetSide: defeatedUnit.TeamSide,
                targetId: defeatedUnit.InstanceId,
                targetSlot: defeatedUnit.SlotIndex,
                rawAmount: rawAmount,
                finalAmount: finalAmount,
                remainingHp: 0,
                maxHp: defeatedUnit.MaxHp,
                triggerTags: triggerTags,
                detailText: detailText,
                reactionType: reactionType,
                isReactionSecondary: isReactionSecondary,
                hasElementStateSnapshot: true,
                targetAttachedElement: ElementType.None,
                targetIsFrozen: false,
                targetIsStealthed: false,
                targetIsFocused: false,
                targetIsShackled: false));

            _passiveRuntime.OnUnitDefeated(
                defeatedUnit,
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                _playerUnits,
                _enemyUnits,
                EmitCombatEvent);

            DispatchEffectHook(
                CombatTriggerTiming.OnUnitDefeated,
                sourceUnit: defeatedUnit,
                attacker: attackerUnit,
                targetUnit: defeatedUnit,
                primaryTarget: defeatedUnit,
                damageAmount: finalAmount,
                reactionType: reactionType);
        }

        private void EmitCombatEvent(BattleCombatEvent combatEvent)
        {
            _combatEvents.Add(combatEvent);
            CombatEventRecorded?.Invoke(combatEvent);
        }

        private void EvaluateWipeoutOutcome()
        {
            if (_outcome != BattleOutcome.Ongoing)
            {
                return;
            }

            if (!HasAliveUnit(_playerUnits))
            {
                _outcome = BattleOutcome.EnemyWin;
                RaiseBattleEndedIfNeeded();
            }
            else if (!HasAliveUnit(_enemyUnits))
            {
                _outcome = BattleOutcome.PlayerWin;
                RaiseBattleEndedIfNeeded();
            }
        }

        private void RaiseBattleEndedIfNeeded()
        {
            if (_battleEndedRaised || _outcome == BattleOutcome.Ongoing)
            {
                return;
            }

            _battleEndedRaised = true;
            DispatchEffectHook(CombatTriggerTiming.OnBattleEnd);
            BattleEnded?.Invoke(_outcome);
        }

        private void DispatchEffectHook(
            CombatTriggerTiming timing,
            ICharacterBase sourceUnit = null,
            ICharacterBase attacker = null,
            ICharacterBase targetUnit = null,
            ICharacterBase primaryTarget = null,
            int damageAmount = 0,
            ElementReactionType reactionType = ElementReactionType.None)
        {
            if (_hookBus == null || !_hookBus.HasHooksFor(timing))
            {
                return;
            }

            var context = new CombatEffectContext(
                timing: timing,
                roundIndex: _currentRound,
                sourceUnit: sourceUnit,
                attacker: attacker,
                targetUnit: targetUnit,
                primaryTarget: primaryTarget ?? targetUnit,
                playerUnits: _playerUnits,
                enemyUnits: _enemyUnits,
                playerFormation: null,
                enemyFormation: null,
                damageAmount: damageAmount,
                reactionType: reactionType,
                triggerAssistAttack: (assistActor, preferred) => ExecuteAssistAttack(
                    assistActor,
                    preferred,
                    _activeTurnSequenceInRound,
                    fromReserve: false),
                firstMover: _firstMover,
                emitCombatEvent: EmitCombatEvent);

            _hookBus.Dispatch(timing, context);
        }

        private ICharacterBase FindUnitById(TeamSide side, string instanceId)
        {
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                return null;
            }

            List<ICharacterBase> units = side == TeamSide.Player ? _playerUnits : _enemyUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(units[i].InstanceId, instanceId))
                {
                    return units[i];
                }
            }

            return null;
        }

        private static List<ICharacterBase> BuildSortedAliveQueue(List<ICharacterBase> units)
        {
            var alive = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit))
                {
                    alive.Add(unit);
                }
            }

            alive.Sort(CompareBySlotIndexAscending);
            return alive;
        }

        private static int CompareBySlotIndexAscending(ICharacterBase a, ICharacterBase b)
        {
            return a.SlotIndex.CompareTo(b.SlotIndex);
        }

        private static long SumAliveSpeed(List<ICharacterBase> units)
        {
            long sum = 0;
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit))
                {
                    sum += unit.Speed;
                }
            }

            return sum;
        }

        private static bool HasAliveUnit(List<ICharacterBase> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                if (IsUnitAlive(units[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsUnitAlive(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }

        private static void AddUniqueTag(List<string> tags, string tag)
        {
            if (tags == null || string.IsNullOrWhiteSpace(tag))
            {
                return;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(tags[i], tag))
                {
                    return;
                }
            }

            tags.Add(tag);
        }
    }
}
