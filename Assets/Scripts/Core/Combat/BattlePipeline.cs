using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 纯 C# 自动战斗调度器与伤害结算管线：
    /// 负责战前校验与站位锁定、存活速度总和先手判定、槽位升序压缩顺位交替出手、
    /// 双轨回合计数（大回合 + 阵营小回合）、可读性战斗事件流以及即时全灭与回合上限终局判定。
    /// </summary>
    public sealed partial class BattlePipeline
    {
        /// <summary>未注入自定义大招钩子时，开启自动大招的默认伤害倍率（150%）。</summary>
        public const double DefaultUltimateDamageMultiplier = 1.5;

        /// <summary>二次元素反应溅射递归判定的最大深度上限（防极端构筑栈溢出死循环）。</summary>
        public const int MaxReactionRecursionDepth = 8;

        /// <summary>单小回合内【连携】触发的最大次数/深度上限（防反击/拉人无限递归死循环）。</summary>
        public const int MaxAssistDepth = 8;

        /// <summary>T82 每个完整大回合内，每名角色最多触发的【连携】次数上限（含【超导】赋予的【连携】）。</summary>
        public const int MaxAssistsPerUnitPerRound = 4;

        /// <summary>单大回合末尾【回合获取】额外小回合的最大执行次数上限（防无限循环）。</summary>
        public const int MaxExtraTurnsPerRound = 16;

        /// <summary>单大回合内【插队】独立小回合的最大执行次数上限（防双单位互拉等无限循环）。</summary>
        public const int MaxCutInsPerRound = 16;

        private readonly IGameConfig _config;
        private readonly ITargetSelector _targetSelector;
        private readonly IDamageCalculator _damageCalculator;
        private readonly IBattleBuffHook _buffHook;
        private readonly IEffectResolver _effectResolver;
        private readonly IRandomSource _randomSource;
        private readonly IBattleUltimateHook _ultimateHook;
        private readonly int _totalSlots;
        private CombatEffectHookBus _hookBus;
        private bool _ownsInternalHookBus;
        private IReadOnlyList<RelicDefinition> _ownedRelics = Array.Empty<RelicDefinition>();
        private RelicEffectDispatcher _relicEffectDispatcher;
        private IReadOnlyList<BuffDefinition> _explicitActiveBuffs;
        private VoidFuseRuntime _voidFuseRuntime;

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
        private readonly Dictionary<string, int> _unitAssistCountsInRound = new Dictionary<string, int>(StringComparer.Ordinal);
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
        private int _nextActionBatchId;
        private int _activeActionBatchId;
        private string _activeCutInActorId;
        private BattleActionSource _activeActionSource = BattleActionSource.Normal;
        private int _cutInsExecutedInCurrentRound;
        private int _totalCutInTurnsExecuted;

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

        /// <summary>当前正在执行的小回合行动来源（常规 / 插队 / 回合获取）。</summary>
        public BattleActionSource ActiveActionSource => _activeActionSource;

        /// <summary>本场战斗累计实际执行的【插队】独立小回合次数。</summary>
        public int CutInTurnCount => _totalCutInTurnsExecuted;

        /// <summary>本场战斗的只读出手日志视图。</summary>
        public IReadOnlyList<BattleActionRecord> ActionLog => _readOnlyActionLog;

        /// <summary>本场战斗的只读可读性事件流视图（含普攻、0 伤、治疗、Buff 触发、Boss 阶段与过载、阵亡）。</summary>
        public IReadOnlyList<BattleCombatEvent> CombatEvents => _readOnlyCombatEvents;

        /// <summary>本场战斗的角色专有被动运行时状态（含【金盾鎏辉】等激活查询）。</summary>
        public CharacterPassiveRuntime PassiveRuntime => _passiveRuntime;

        /// <summary>可选的统一战斗效果钩子总线（默认 null，未挂载时零分配且不改变既有行为）。</summary>
        public CombatEffectHookBus EffectHookBus => _hookBus;

        /// <summary>当前挂载的已持有遗物只读列表（默认空列表）。</summary>
        public IReadOnlyList<RelicDefinition> OwnedRelics => _ownedRelics;

        /// <summary>T87/T88：当前战斗的【虚无】与【融合】运行时实例（未持有虚无系 Buff 且未持有可被【融合】逆转的虚无遗物时为 null）。</summary>
        public VoidFuseRuntime VoidFuseRuntime => _voidFuseRuntime;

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
        /// T82 查询指定角色在当前大回合内已触发的【连携】次数（每完整大回合开始与开战初始化时重置）。
        /// </summary>
        public int GetUnitAssistCountInCurrentRound(string unitInstanceId)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return 0;
            }

            return _unitAssistCountsInRound.TryGetValue(unitInstanceId.Trim(), out int count) ? count : 0;
        }

        private bool CanUnitTriggerAssistInCurrentRound(ICharacterBase actor)
        {
            if (!IsUnitAlive(actor) || string.IsNullOrWhiteSpace(actor.InstanceId))
            {
                return false;
            }

            return GetUnitAssistCountInCurrentRound(actor.InstanceId) < MaxAssistsPerUnitPerRound;
        }

        /// <summary>
        /// 立即为指定单位触发 1 次【连携】追加攻击（反击与拉人统一入口），受单小回合 MaxAssistDepth (8) 与单大回合每角色 MaxAssistsPerUnitPerRound (4) 保护。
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

        /// <summary>
        /// 为指定存活单位施加【插队】标记（不可叠层，单单位上限 1 层）：
        /// 1) 死亡单位、重复施加或正处于自身【插队】小回合内的单位（防自重入）安全忽略并返回 false；
        /// 2) 达到单大回合 MaxCutInsPerRound 安全上限时安全忽略并返回 false；
        /// 3) 施加成功后将在当前行动结算完毕、下一个待行动角色开始前立刻置顶获得独立完整小回合。
        /// </summary>
        public bool ApplyCutIn(ICharacterBase target, ICharacterBase source = null)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!IsUnitAlive(target))
            {
                return false;
            }

            if (_isInitialized && _outcome != BattleOutcome.Ongoing)
            {
                return false;
            }

            // 防自重入：单位在自身【插队】小回合内禁止再次给自己施加【插队】
            if (!string.IsNullOrEmpty(_activeCutInActorId)
                && StringComparer.Ordinal.Equals(_activeCutInActorId, target.InstanceId))
            {
                return false;
            }

            // 单大回合安全上限保护
            if (_cutInsExecutedInCurrentRound >= MaxCutInsPerRound)
            {
                return false;
            }

            if (!target.ApplyCutIn())
            {
                return false;
            }

            if (_isInitialized)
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
                    triggerTags: new[] { CombatEffectExecutor.CutInKeywordDisplayName },
                    detailText: "获得插队",
                    shieldAmount: target.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: target.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: target.AttachedElement,
                    targetIsFrozen: target.IsFrozen,
                    targetIsStealthed: target.IsStealthed,
                    targetIsFocused: target.HasFocus,
                    targetIsShackled: target.IsSpiritShackled,
                    targetIsBurning: target.IsBurning));
            }

            return true;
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
            Initialize(playerUnits, enemyUnits, clearResidualElementalStatuses: false, ownedRelics: null);
        }

        /// <summary>
        /// 初始化一场战斗：支持在开战前显式清空敌我单位可能残留的元素附着、冻结与元素反应持续状态，
        /// 避免跨关卡复用单位实例时产生状态残留（默认重载保持 false 以兼容预置元素底的单元测试夹具），
        /// 并可选挂载玩家已持有遗物列表以注册模块化触发效果。
        /// </summary>
        public void Initialize(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            bool clearResidualElementalStatuses,
            IReadOnlyList<RelicDefinition> ownedRelics = null)
        {
            if (ownedRelics != null)
            {
                SetOwnedRelics(ownedRelics);
            }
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
            _unitAssistCountsInRound.Clear();
            _activeTurnSequenceInRound = 0;
            _nextActionBatchId = 0;
            _activeActionBatchId = 0;
            _activeCutInActorId = null;
            _activeActionSource = BattleActionSource.Normal;
            _cutInsExecutedInCurrentRound = 0;
            _totalCutInTurnsExecuted = 0;
            _battleEndedRaised = false;
            _isInitialized = true;

            EnforceSingleFocusPerTeam(_playerUnits);
            EnforceSingleFocusPerTeam(_enemyUnits);

            long playerSpeedSum = SumAliveSpeed(_playerUnits);
            long enemySpeedSum = SumAliveSpeed(_enemyUnits);
            _firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;

            _passiveRuntime.InitializeForBattle(_playerUnits, _enemyUnits, _firstMover, EmitCombatEvent);

            RegisterVoidFuseHooksForBattle();
            RegisterOwnedRelicHooksForBattle();

            DispatchEffectHook(CombatTriggerTiming.OnBattleStart);

            // 若开战词条/遗物修改了双方单位速度（如【速度提升-X】/【速度降低-X】），立即以最新速度总和刷新先手阵营
            long updatedPlayerSpeedSum = SumAliveSpeed(_playerUnits);
            long updatedEnemySpeedSum = SumAliveSpeed(_enemyUnits);
            _firstMover = updatedPlayerSpeedSum >= updatedEnemySpeedSum ? TeamSide.Player : TeamSide.Enemy;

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
            _cutInsExecutedInCurrentRound = 0;
            _unitAssistCountsInRound.Clear();

            // T44 新的完整大回合开始时自动解除所有存活单位的【燃烧】状态
            ProcessFullRoundStartClearBurning();

            _buffHook?.OnRoundStart(_currentRound, _firstMover, _playerUnits, _enemyUnits, EmitCombatEvent);
            _passiveRuntime.OnRoundStart(_currentRound, _firstMover, _playerUnits, _enemyUnits, EmitCombatEvent);
            DispatchEffectHook(CombatTriggerTiming.OnFullRoundStart);
            EvaluateWipeoutOutcome();
            if (_outcome != BattleOutcome.Ongoing)
            {
                return true;
            }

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
                }

                if (i < secondQueue.Count)
                {
                    roundOrder.Add(secondQueue[i]);
                }
            }

            // T74【插队】：若战前/OnBattleStart/OnFullRoundStart 已有单位持有【插队】，在首位常规行动者前立即置顶处理
            DrainPendingCutIns(ref turnSequenceInRound);
            if (_outcome != BattleOutcome.Ongoing)
            {
                return true;
            }

            for (int i = 0; i < roundOrder.Count; i++)
            {
                ExecuteActorTurn(roundOrder[i], ref turnSequenceInRound, BattleActionSource.Normal);
                if (_outcome != BattleOutcome.Ongoing)
                {
                    return true;
                }

                // T74【插队】：当前行动结算完毕、下一个待行动角色开始前，立即置顶处理全部待插队单位
                DrainPendingCutIns(ref turnSequenceInRound);
                if (_outcome != BattleOutcome.Ongoing)
                {
                    return true;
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
                    ExecuteActorTurn(candidate, ref turnSequenceInRound, BattleActionSource.ExtraTurn);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }

                    DrainPendingCutIns(ref turnSequenceInRound);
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

        private void DrainPendingCutIns(ref int turnSequenceInRound)
        {
            int skippedGuard = 0;
            int maxSkipIterations = Math.Max(16, (_playerUnits.Count + _enemyUnits.Count) * 4);

            while (_outcome == BattleOutcome.Ongoing)
            {
                ICharacterBase nextCutIn = SelectNextPendingCutInUnit();
                if (nextCutIn == null)
                {
                    break;
                }

                if (_cutInsExecutedInCurrentRound >= MaxCutInsPerRound)
                {
                    ClearAllPendingCutIns();
                    break;
                }

                if (!IsUnitAlive(nextCutIn))
                {
                    nextCutIn.ClearCutIn();
                    if (++skippedGuard >= maxSkipIterations)
                    {
                        ClearAllPendingCutIns();
                        break;
                    }

                    continue;
                }

                if (!nextCutIn.ConsumeCutIn())
                {
                    if (++skippedGuard >= maxSkipIterations)
                    {
                        ClearAllPendingCutIns();
                        break;
                    }

                    continue;
                }

                // 冻结 / 灵力枷锁等无法行动单位：消耗【插队】标记后安全跳过（不卡行动队列、不提前解除控制）
                if (nextCutIn.IsFrozen || nextCutIn.IsSpiritShackled)
                {
                    string controlTag = nextCutIn.IsFrozen ? "冻结" : "灵力枷锁";
                    EmitCombatEvent(new BattleCombatEvent(
                        roundIndex: _currentRound,
                        turnIndex: turnSequenceInRound,
                        firstMover: _firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: nextCutIn.TeamSide,
                        attackerId: nextCutIn.InstanceId,
                        attackerSlot: nextCutIn.SlotIndex,
                        targetSide: nextCutIn.TeamSide,
                        targetId: nextCutIn.InstanceId,
                        targetSlot: nextCutIn.SlotIndex,
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: nextCutIn.CurrentHp,
                        maxHp: nextCutIn.MaxHp,
                        triggerTags: new[] { CombatEffectExecutor.CutInKeywordDisplayName, controlTag, "无法行动跳过" },
                        detailText: $"插队跳过（{controlTag}无法行动）",
                        shieldAmount: nextCutIn.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: nextCutIn.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: nextCutIn.AttachedElement,
                        targetIsFrozen: nextCutIn.IsFrozen,
                        targetIsStealthed: nextCutIn.IsStealthed,
                        targetIsFocused: nextCutIn.HasFocus,
                        targetIsShackled: nextCutIn.IsSpiritShackled,
                        targetIsBurning: nextCutIn.IsBurning));

                    if (++skippedGuard >= maxSkipIterations)
                    {
                        ClearAllPendingCutIns();
                        break;
                    }

                    continue;
                }

                _cutInsExecutedInCurrentRound++;
                _totalCutInTurnsExecuted++;

                string previousCutInActorId = _activeCutInActorId;
                _activeCutInActorId = nextCutIn.InstanceId;
                try
                {
                    ExecuteActorTurn(nextCutIn, ref turnSequenceInRound, BattleActionSource.ActionAdvanceCutIn);
                }
                finally
                {
                    _activeCutInActorId = previousCutInActorId;

                    // 防自重入兜底：即使外部绕过 pipeline.ApplyCutIn 直接调用 nextCutIn.ApplyCutIn()，
                    // 也严禁在自身【插队】小回合内无限连续触发自身【插队】
                    if (nextCutIn.HasCutIn)
                    {
                        nextCutIn.ClearCutIn();
                    }
                }
            }
        }

        private ICharacterBase SelectNextPendingCutInUnit()
        {
            ICharacterBase best = null;
            ConsiderCutInCandidates(_playerUnits, ref best);
            ConsiderCutInCandidates(_enemyUnits, ref best);
            return best;
        }

        private void ConsiderCutInCandidates(List<ICharacterBase> units, ref ICharacterBase best)
        {
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase candidate = units[i];
                if (candidate == null || !candidate.HasCutIn)
                {
                    continue;
                }

                if (!IsUnitAlive(candidate))
                {
                    candidate.ClearCutIn();
                    continue;
                }

                if (best == null || CompareCutInPriority(candidate, best) < 0)
                {
                    best = candidate;
                }
            }
        }

        private int CompareCutInPriority(ICharacterBase a, ICharacterBase b)
        {
            // 1) 速度降序（高速单位优先出队）
            int speedCmp = b.Speed.CompareTo(a.Speed);
            if (speedCmp != 0)
            {
                return speedCmp;
            }

            // 2) 速度相同时，当前先手阵营（_firstMover）优先
            bool aFirst = a.TeamSide == _firstMover;
            bool bFirst = b.TeamSide == _firstMover;
            if (aFirst != bFirst)
            {
                return aFirst ? -1 : 1;
            }

            // 3) 同阵营同速度按槽位升序
            int slotCmp = a.SlotIndex.CompareTo(b.SlotIndex);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            return StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId);
        }

        private void ClearAllPendingCutIns()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                if (_playerUnits[i] != null && _playerUnits[i].HasCutIn)
                {
                    _playerUnits[i].ClearCutIn();
                }
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                if (_enemyUnits[i] != null && _enemyUnits[i].HasCutIn)
                {
                    _enemyUnits[i].ClearCutIn();
                }
            }
        }

        private void ExecuteActorTurn(
            ICharacterBase actor,
            ref int turnSequenceInRound,
            BattleActionSource actionSource = BattleActionSource.Normal)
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

            BattleActionSource previousActionSource = _activeActionSource;
            _activeActionSource = actionSource;
            try
            {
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

                if (actionSource == BattleActionSource.ActionAdvanceCutIn)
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
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: actor.CurrentHp,
                        maxHp: actor.MaxHp,
                        triggerTags: new[] { CombatEffectExecutor.CutInKeywordDisplayName },
                        detailText: "插队立即行动",
                        shieldAmount: actor.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: actor.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: actor.AttachedElement,
                        targetIsFrozen: actor.IsFrozen,
                        targetIsStealthed: actor.IsStealthed,
                        targetIsFocused: actor.HasFocus,
                        targetIsShackled: actor.IsSpiritShackled,
                        targetIsBurning: actor.IsBurning));
                }

                DispatchEffectHook(
                    CombatTriggerTiming.OnBeforeAction,
                    sourceUnit: actor,
                    attacker: actor,
                    targetUnit: primaryTarget,
                    primaryTarget: primaryTarget);

                // T23 点数储备：出手前消耗 1 层并将大招点数充满至上限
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
                }

                IReadOnlyList<string> primaryActionExtraTags = actionSource == BattleActionSource.ActionAdvanceCutIn
                    ? (IReadOnlyList<string>)new[] { CombatEffectExecutor.CutInKeywordDisplayName }
                    : null;

                ExecutePrimaryAction(
                    actor,
                    primaryTarget,
                    opponents,
                    turnSequenceInRound,
                    out bool wasUltimate,
                    primaryActionExtraTags);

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

                // T23【连携储备】：自己出手后若持有连携储备，消耗 1 层立即触发 1 次【连携】（T82：受单大回合每角色 4 次上限约束）
                if (_outcome == BattleOutcome.Ongoing
                    && IsUnitAlive(actor)
                    && HasAliveUnit(opponents)
                    && actor.AssistReserveStacks > 0
                    && _currentTurnAssistCount < MaxAssistDepth
                    && CanUnitTriggerAssistInCurrentRound(actor)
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

                // T44 完整小回合结束结算：所有存活【燃烧】单位扣除最大生命值 5%（向下取整，最低 1 点）
                ProcessFullMinorTurnEndBurning(turnSequenceInRound);

                // 终局判定统一放在 TurnEnded 之后，保持既有事件顺序（ActionExecuted → TurnEnded → BattleEnded）
                EvaluateWipeoutOutcome();
            }
            finally
            {
                _activeActionSource = previousActionSource;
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

            DispatchEffectHook(
                CombatTriggerTiming.OnBeforeDeath,
                sourceUnit: unit,
                attacker: null,
                targetUnit: unit,
                primaryTarget: unit,
                damageAmount: restoredHp);
        }

        private List<ICharacterBase> GetTeamUnits(TeamSide side)
        {
            return side == TeamSide.Player ? _playerUnits : _enemyUnits;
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
            if (combatEvent != null && combatEvent.ActionBatchId == 0 && _activeActionBatchId > 0)
            {
                combatEvent = combatEvent.WithActionBatchId(_activeActionBatchId);
            }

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
