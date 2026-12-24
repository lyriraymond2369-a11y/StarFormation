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

        private readonly IGameConfig _config;
        private readonly ITargetSelector _targetSelector;
        private readonly IDamageCalculator _damageCalculator;
        private readonly IBattleBuffHook _buffHook;
        private readonly IEffectResolver _effectResolver;
        private readonly IRandomSource _randomSource;
        private readonly IBattleUltimateHook _ultimateHook;
        private readonly int _totalSlots;

        private bool _enableAutoUltimate;

        private readonly List<ICharacterBase> _playerUnits = new List<ICharacterBase>();
        private readonly List<ICharacterBase> _enemyUnits = new List<ICharacterBase>();
        private readonly List<BattleActionRecord> _actionLog = new List<BattleActionRecord>();
        private readonly ReadOnlyCollection<BattleActionRecord> _readOnlyActionLog;
        private readonly List<BattleCombatEvent> _combatEvents = new List<BattleCombatEvent>();
        private readonly ReadOnlyCollection<BattleCombatEvent> _readOnlyCombatEvents;
        private readonly Dictionary<string, ElementType> _unitAttackElements = new Dictionary<string, ElementType>(StringComparer.Ordinal);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);

        private bool _isInitialized;
        private bool _battleEndedRaised;
        private BattleOutcome _outcome = BattleOutcome.Ongoing;
        private TeamSide _firstMover = TeamSide.Player;
        private int _currentRound;
        private int _playerTurnCount;
        private int _enemyTurnCount;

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

        /// <summary>是否允许在单位大招点数集满时于管线内自动触发大招结算并扣点（默认 false 以保持基线兼容）。</summary>
        public bool EnableAutoUltimate => _enableAutoUltimate;

        /// <summary>设置是否允许在管线内自动触发大招结算及扣点。</summary>
        public void SetAutoUltimateEnabled(bool enabled)
        {
            _enableAutoUltimate = enabled;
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
                validatedPlayers[i].LockSlot();
            }

            for (int i = 0; i < validatedEnemies.Count; i++)
            {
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
            _battleEndedRaised = false;
            _isInitialized = true;

            long playerSpeedSum = SumAliveSpeed(_playerUnits);
            long enemySpeedSum = SumAliveSpeed(_enemyUnits);
            _firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;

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

            List<ICharacterBase> playerQueue = BuildSortedAliveQueue(_playerUnits);
            List<ICharacterBase> enemyQueue = BuildSortedAliveQueue(_enemyUnits);

            List<ICharacterBase> firstQueue = _firstMover == TeamSide.Player ? playerQueue : enemyQueue;
            List<ICharacterBase> secondQueue = _firstMover == TeamSide.Player ? enemyQueue : playerQueue;

            int turnSequenceInRound = 0;
            int maxPairs = Math.Max(firstQueue.Count, secondQueue.Count);

            for (int i = 0; i < maxPairs; i++)
            {
                if (i < firstQueue.Count)
                {
                    ExecuteActorTurn(firstQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }

                if (i < secondQueue.Count)
                {
                    ExecuteActorTurn(secondQueue[i], ref turnSequenceInRound);
                    if (_outcome != BattleOutcome.Ongoing)
                    {
                        return true;
                    }
                }
            }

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

            IReadOnlyList<ICharacterBase> opponents = actor.TeamSide == TeamSide.Player
                ? _enemyUnits
                : _playerUnits;

            if (!_targetSelector.TrySelectTarget(actor, opponents, out ICharacterBase target) || target == null)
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

            int baseRawDamage = _damageCalculator.CalculateDamage(actor, target);
            List<string> triggerTags = null;
            int rawDamage = baseRawDamage;

            bool isUltimate = false;
            double skillMultiplier = 1.0;
            if (_enableAutoUltimate && actor.IsUltimateReady)
            {
                bool shouldTrigger = _ultimateHook == null
                    || _ultimateHook.ShouldTriggerUltimate(actor, target, _currentRound, _firstMover);
                if (shouldTrigger && actor.TryConsumeUltimatePoints())
                {
                    isUltimate = true;
                    skillMultiplier = _ultimateHook != null
                        ? _ultimateHook.GetUltimateDamageMultiplier(actor, target, _currentRound, _firstMover)
                        : DefaultUltimateDamageMultiplier;
                    triggerTags = new List<string> { "大招" };
                }
            }

            if (_buffHook != null)
            {
                if (triggerTags == null)
                {
                    triggerTags = new List<string>();
                }

                rawDamage = _buffHook.ModifyDamage(actor, target, baseRawDamage, _currentRound, _firstMover, triggerTags);
            }

            EffectResolver concreteEffectResolver = _effectResolver as EffectResolver;
            List<IEffectModifier> triggeredOneShots = null;
            DamageResolutionResult baseResolution;
            if (concreteEffectResolver != null)
            {
                baseResolution = concreteEffectResolver.ResolveDamageForBattleAction(
                    actor,
                    target,
                    rawDamage,
                    _currentRound,
                    _firstMover,
                    out triggeredOneShots);
            }
            else if (_effectResolver != null)
            {
                baseResolution = _effectResolver.ResolveDamage(actor, target, rawDamage, _currentRound, _firstMover);
            }
            else
            {
                baseResolution = DamageResolutionResult.Passthrough(rawDamage);
            }

            DamageResolutionResult finalResolution = EffectResolver.ApplyCombatRolls(
                baseResolution,
                actor,
                target,
                _randomSource,
                skillMultiplier);

            rawDamage = finalResolution.FinalDamage;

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

            int unitShieldPeakBeforeHit = target.MaxShield;
            int unitShieldAbsorbed = target.AbsorbDamageWithShield(rawDamage);
            int hpDamage = Math.Max(0, rawDamage - unitShieldAbsorbed);
            int actualDamage = target.TakeDamage(hpDamage);

            int totalShieldAbsorbed = finalResolution.ShieldAbsorbed + unitShieldAbsorbed;
            int modifierRemainingShield = Math.Max(0, finalResolution.ShieldAmount - finalResolution.ShieldAbsorbed);
            int targetRemainingShield = target.CurrentShield + modifierRemainingShield;
            int targetMaxShield = targetRemainingShield > 0
                ? Math.Max(targetRemainingShield, Math.Max(unitShieldPeakBeforeHit, target.MaxShield) + finalResolution.ShieldAmount)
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

            int targetRemainingHp = target.CurrentHp;
            int targetMaxHp = target.MaxHp;
            bool targetDefeated = !target.IsAlive;
            CombatEventKind eventKind = actualDamage == 0 ? CombatEventKind.ZeroDamage : CombatEventKind.Attack;

            if (!isUltimate && actor.IsAlive)
            {
                int ultimatePointsGain = finalResolution.IsPierced ? 2 : 1;
                actor.GainUltimatePoints(ultimatePointsGain);
            }

            // 受击获取点数（T16）：攻击结算命中后，受击方存活时获得 +1 大招点数（受职业上限夹紧不溢出，阵亡不加点）。
            if (target.IsAlive)
            {
                target.GainUltimatePoints(1);
            }

            // 结算本次出手命中的大招点数词条（kw_point_gain / kw_point_loss / kw_point_drain）。
            EffectResolver.ApplyUltimatePointEffects(actor, target, finalResolution);

            // T20 元素附着最小透传：本次攻击携带非 None 附着元素命中目标时，更新目标 AttachedElement（暂不结算元素反应）。
            ElementType attackElement = ResolveAttackElement(actor, isUltimate, finalResolution);
            if (attackElement != ElementType.None)
            {
                if (target.IsAlive)
                {
                    target.ApplyElementAttachment(attackElement);
                }

                if (triggerTags == null)
                {
                    triggerTags = new List<string>(1);
                }

                AddUniqueTag(triggerTags, $"元素附着-{ElementTypeUtility.FormatDisplayName(attackElement)}");
            }

            var record = new BattleActionRecord(
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actor.TeamSide,
                actor.InstanceId,
                actor.SlotIndex,
                target.TeamSide,
                target.InstanceId,
                target.SlotIndex,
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
                attackElement);

            _actionLog.Add(record);

            EmitCombatEvent(new BattleCombatEvent(
                roundIndex: _currentRound,
                turnIndex: turnSequenceInRound,
                firstMover: _firstMover,
                eventKind: eventKind,
                attackerSide: actor.TeamSide,
                attackerId: actor.InstanceId,
                attackerSlot: actor.SlotIndex,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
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
                attachedElement: attackElement));

            _buffHook?.OnAttackResolved(
                actor,
                target,
                _currentRound,
                turnSequenceInRound,
                _firstMover,
                actualDamage,
                EmitCombatEvent);

            if (isUltimate)
            {
                _ultimateHook?.OnUltimateResolved(
                    actor,
                    target,
                    _currentRound,
                    turnSequenceInRound,
                    _firstMover,
                    actualDamage,
                    EmitCombatEvent);
            }

            if (targetDefeated)
            {
                EmitCombatEvent(new BattleCombatEvent(
                    roundIndex: _currentRound,
                    turnIndex: turnSequenceInRound,
                    firstMover: _firstMover,
                    eventKind: CombatEventKind.UnitDefeated,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: target.TeamSide,
                    targetId: target.InstanceId,
                    targetSlot: target.SlotIndex,
                    rawAmount: rawDamage,
                    finalAmount: actualDamage,
                    remainingHp: 0,
                    maxHp: targetMaxHp,
                    triggerTags: triggerTags));
            }

            ActionExecuted?.Invoke(record);

            actor.OnTurnEnd();

            EvaluateWipeoutOutcome();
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

            if (actor is CharacterBase characterBase && characterBase.Profile != null)
            {
                string skillDesc = isUltimate
                    ? characterBase.Profile.UltimateDescription
                    : characterBase.Profile.BasicAttackDescription;
                if (_keywordParser.TryExtractElementAttachment(skillDesc, out ElementType skillElement))
                {
                    return skillElement;
                }
            }

            if (actor != null && actor.Element != ElementType.None)
            {
                return actor.Element;
            }

            return ElementType.None;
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
            BattleEnded?.Invoke(_outcome);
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
