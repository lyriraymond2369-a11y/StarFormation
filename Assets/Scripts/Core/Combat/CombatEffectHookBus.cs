using System;
using System.Collections.Generic;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 统一战斗效果钩子契约（纯 C#，零 UnityEngine 依赖）。
    /// 供战斗房间规则、遗物、角色被动等在统一生命周期节点挂载与分发执行。
    /// </summary>
    public interface ICombatEffectHook
    {
        /// <summary>钩子全局唯一标识（用于注册去重与注销）。</summary>
        string HookId { get; }

        /// <summary>监听的战斗触发时机。</summary>
        CombatTriggerTiming TriggerTiming { get; }

        /// <summary>执行优先级（数值越小越先执行；同优先级按注册先后顺序执行）。</summary>
        int Priority { get; }

        /// <summary>判断当前上下文是否满足触发条件。</summary>
        bool CanTrigger(CombatEffectContext context);

        /// <summary>执行钩子效果。</summary>
        void Execute(CombatEffectContext context);
    }

    /// <summary>
    /// 效果钩子分发时的只读轻量上下文（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class CombatEffectContext
    {
        /// <summary>当前触发的战斗时机。</summary>
        public CombatTriggerTiming Timing { get; }

        /// <summary>当前大回合序号（战前为 0，第 1 回合起为 1..N）。</summary>
        public int RoundIndex { get; }

        /// <summary>当前事件或效果的发起/主体单位（可为 null，例如全局房间规则）。</summary>
        public ICharacterBase SourceUnit { get; }

        /// <summary>当前攻击方单位（无攻击上下文时为 null）。</summary>
        public ICharacterBase Attacker { get; }

        /// <summary>当前目标/受击单位（可为 null）。</summary>
        public ICharacterBase TargetUnit { get; }

        /// <summary>当前主目标单位（可为 null，未指定时回退 TargetUnit）。</summary>
        public ICharacterBase PrimaryTarget { get; }

        /// <summary>我方参战单位只读列表。</summary>
        public IReadOnlyList<ICharacterBase> PlayerUnits { get; }

        /// <summary>敌方参战单位只读列表。</summary>
        public IReadOnlyList<ICharacterBase> EnemyUnits { get; }

        /// <summary>我方布阵容器（可选，供空间目标解析获取非默认棋盘尺寸）。</summary>
        public IGridFormation PlayerFormation { get; }

        /// <summary>敌方布阵容器（可选，供空间目标解析获取非默认棋盘尺寸）。</summary>
        public IGridFormation EnemyFormation { get; }

        /// <summary>伤害参考值（受击前为待结算伤害，受击后为实际造成伤害）。</summary>
        public int DamageAmount { get; }

        /// <summary>元素反应类型（元素反应触发后参考，默认 None）。</summary>
        public ElementReactionType ReactionType { get; }

        /// <summary>可选诊断告警/日志回调（纯 C# 委托，不依赖 Unity Debug.Log）。</summary>
        public Action<string> DiagnosticSink { get; }

        /// <summary>可选【连携】触发回调（由 BattlePipeline 注入，供房间规则或外部钩子触发连携追加攻击）。</summary>
        public Func<ICharacterBase, ICharacterBase, bool> TriggerAssistAttack { get; }

        /// <summary>本场战斗先手阵营（供房间规则等外部钩子记录统一事件流）。</summary>
        public TeamSide FirstMover { get; }

        /// <summary>可选统一战斗事件写入回调（由 BattlePipeline 注入，供房间规则同步 HP 上限/护盾/动态增伤快照）。</summary>
        public Action<BattleCombatEvent> EmitCombatEvent { get; }

        /// <summary>可选【插队】施加回调（由 BattlePipeline 注入，带防自重入、每回合安全上限与事件记录）。</summary>
        public Func<ICharacterBase, bool> ApplyCutIn { get; }

        /// <summary>当前小回合的行动来源（Normal / ActionAdvanceCutIn / ExtraTurn）。</summary>
        public BattleActionSource ActionSource { get; }

        public CombatEffectContext(
            CombatTriggerTiming timing,
            int roundIndex = 0,
            ICharacterBase sourceUnit = null,
            ICharacterBase attacker = null,
            ICharacterBase targetUnit = null,
            ICharacterBase primaryTarget = null,
            IReadOnlyList<ICharacterBase> playerUnits = null,
            IReadOnlyList<ICharacterBase> enemyUnits = null,
            IGridFormation playerFormation = null,
            IGridFormation enemyFormation = null,
            int damageAmount = 0,
            ElementReactionType reactionType = ElementReactionType.None,
            Action<string> diagnosticSink = null,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack = null,
            TeamSide firstMover = TeamSide.Player,
            Action<BattleCombatEvent> emitCombatEvent = null,
            Func<ICharacterBase, bool> applyCutIn = null,
            BattleActionSource actionSource = BattleActionSource.Normal)
        {
            Timing = timing;
            RoundIndex = roundIndex;
            SourceUnit = sourceUnit;
            Attacker = attacker;
            TargetUnit = targetUnit;
            PrimaryTarget = primaryTarget ?? targetUnit;
            PlayerUnits = playerUnits ?? Array.Empty<ICharacterBase>();
            EnemyUnits = enemyUnits ?? Array.Empty<ICharacterBase>();
            PlayerFormation = playerFormation;
            EnemyFormation = enemyFormation;
            DamageAmount = damageAmount;
            ReactionType = reactionType;
            DiagnosticSink = diagnosticSink;
            TriggerAssistAttack = triggerAssistAttack;
            FirstMover = firstMover;
            EmitCombatEvent = emitCombatEvent;
            ApplyCutIn = applyCutIn;
            ActionSource = actionSource;
        }

        /// <summary>若配置了诊断回调，则写入一条可读告警或日志。</summary>
        public void ReportDiagnostic(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                DiagnosticSink?.Invoke(message);
            }
        }
    }

    /// <summary>
    /// 统一战斗效果钩子总线（纯 C#，零 UnityEngine 依赖）。
    /// 按 <see cref="CombatTriggerTiming"/> 分桶存放已注册钩子：空桶 O(1) 返回、按 Priority 升序 + 注册顺序稳定分发，
    /// 并默认启用单钩子异常隔离（可选 strictMode 供单测直接抛出异常）。
    /// </summary>
    public sealed class CombatEffectHookBus
    {
        private sealed class HookRegistration
        {
            public ICombatEffectHook Hook { get; }
            public long RegistrationOrder { get; }

            public HookRegistration(ICombatEffectHook hook, long registrationOrder)
            {
                Hook = hook;
                RegistrationOrder = registrationOrder;
            }
        }

        private readonly Dictionary<CombatTriggerTiming, List<HookRegistration>> _buckets =
            new Dictionary<CombatTriggerTiming, List<HookRegistration>>();
        private readonly Dictionary<string, CombatTriggerTiming> _hookIdToTiming =
            new Dictionary<string, CombatTriggerTiming>(StringComparer.Ordinal);
        private readonly bool _strictMode;
        private readonly Action<string> _diagnosticSink;
        private long _nextRegistrationOrder;

        /// <summary>是否处于严格模式（true 时单个钩子抛异常直接上抛，false 时记录诊断并继续执行后续钩子）。</summary>
        public bool StrictMode => _strictMode;

        /// <summary>当前已注册的钩子总数。</summary>
        public int RegisteredHookCount => _hookIdToTiming.Count;

        public CombatEffectHookBus(bool strictMode = false, Action<string> diagnosticSink = null)
        {
            _strictMode = strictMode;
            _diagnosticSink = diagnosticSink;
        }

        /// <summary>O(1) 判断指定触发时机桶内是否存在已注册钩子。</summary>
        public bool HasHooksFor(CombatTriggerTiming timing)
        {
            return _buckets.TryGetValue(timing, out List<HookRegistration> bucket) && bucket.Count > 0;
        }

        /// <summary>注册效果钩子；若存在相同 HookId 则先注销旧实例再重新按优先级插入。</summary>
        public void Register(ICombatEffectHook hook)
        {
            if (hook == null)
            {
                throw new ArgumentNullException(nameof(hook));
            }

            if (string.IsNullOrWhiteSpace(hook.HookId))
            {
                throw new ArgumentException("HookId cannot be null or whitespace.", nameof(hook));
            }

            if (!Enum.IsDefined(typeof(CombatTriggerTiming), hook.TriggerTiming))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(hook),
                    hook.TriggerTiming,
                    "Hook TriggerTiming is not a defined CombatTriggerTiming value.");
            }

            string normalizedId = hook.HookId.Trim();
            if (_hookIdToTiming.ContainsKey(normalizedId))
            {
                Unregister(normalizedId);
            }

            if (!_buckets.TryGetValue(hook.TriggerTiming, out List<HookRegistration> bucket))
            {
                bucket = new List<HookRegistration>();
                _buckets[hook.TriggerTiming] = bucket;
            }

            var registration = new HookRegistration(hook, _nextRegistrationOrder++);
            bucket.Add(registration);
            bucket.Sort(CompareRegistrations);
            _hookIdToTiming[normalizedId] = hook.TriggerTiming;
        }

        /// <summary>按 HookId 注销已注册钩子，成功移除返回 true。</summary>
        public bool Unregister(string hookId)
        {
            if (string.IsNullOrWhiteSpace(hookId))
            {
                return false;
            }

            string normalizedId = hookId.Trim();
            if (!_hookIdToTiming.TryGetValue(normalizedId, out CombatTriggerTiming timing))
            {
                return false;
            }

            _hookIdToTiming.Remove(normalizedId);
            if (_buckets.TryGetValue(timing, out List<HookRegistration> bucket))
            {
                for (int i = bucket.Count - 1; i >= 0; i--)
                {
                    if (StringComparer.Ordinal.Equals(bucket[i].Hook.HookId.Trim(), normalizedId))
                    {
                        bucket.RemoveAt(i);
                        break;
                    }
                }

                if (bucket.Count == 0)
                {
                    _buckets.Remove(timing);
                }
            }

            return true;
        }

        /// <summary>清空全部已注册钩子。</summary>
        public void Clear()
        {
            _buckets.Clear();
            _hookIdToTiming.Clear();
        }

        /// <summary>
        /// 分发指定时机的所有钩子：空桶 O(1) 返回；按 Priority 升序与注册先后顺序执行；
        /// 非严格模式下捕获单钩子异常并输出诊断信息，不影响后续钩子继续执行。
        /// </summary>
        public void Dispatch(CombatTriggerTiming timing, CombatEffectContext context)
        {
            if (!_buckets.TryGetValue(timing, out List<HookRegistration> bucket) || bucket.Count == 0)
            {
                return;
            }

            // 拍快照，避免钩子执行期间 Register/Unregister 破坏遍历
            var snapshot = new HookRegistration[bucket.Count];
            bucket.CopyTo(snapshot);

            for (int i = 0; i < snapshot.Length; i++)
            {
                ICombatEffectHook hook = snapshot[i].Hook;
                if (_strictMode)
                {
                    if (hook.CanTrigger(context))
                    {
                        hook.Execute(context);
                    }

                    continue;
                }

                try
                {
                    if (hook.CanTrigger(context))
                    {
                        hook.Execute(context);
                    }
                }
                catch (Exception ex)
                {
                    string message =
                        $"[CombatEffectHookBus] Hook '{hook.HookId}' threw {ex.GetType().Name} at {timing}: {ex.Message}";
                    context?.ReportDiagnostic(message);
                    _diagnosticSink?.Invoke(message);
                }
            }
        }

        private static int CompareRegistrations(HookRegistration a, HookRegistration b)
        {
            int priorityCmp = a.Hook.Priority.CompareTo(b.Hook.Priority);
            if (priorityCmp != 0)
            {
                return priorityCmp;
            }

            return a.RegistrationOrder.CompareTo(b.RegistrationOrder);
        }
    }
}
