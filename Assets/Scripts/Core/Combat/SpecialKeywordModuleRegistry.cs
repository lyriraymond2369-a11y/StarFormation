using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 特殊机制词条模块注册与分发中心（纯 C#，零 UnityEngine 依赖）。
    /// 同时维护按 <see cref="CombatTriggerTiming"/> 与按
    /// (<see cref="CombatTriggerTiming"/>, <see cref="SpecialKeywordApplierKind"/>) 的双层索引；
    /// 注册阶段强制执行：零重复、零非法枚举、以及 T59 速度降低类仅限 <see cref="CombatTriggerTiming.OnBattleStart"/> 静态防线。
    /// </summary>
    public sealed class SpecialKeywordModuleRegistry
    {
        private readonly struct TimingApplierKey : IEquatable<TimingApplierKey>
        {
            public CombatTriggerTiming Timing { get; }
            public SpecialKeywordApplierKind ApplierKind { get; }

            public TimingApplierKey(CombatTriggerTiming timing, SpecialKeywordApplierKind applierKind)
            {
                Timing = timing;
                ApplierKind = applierKind;
            }

            public bool Equals(TimingApplierKey other)
            {
                return Timing == other.Timing && ApplierKind == other.ApplierKind;
            }

            public override bool Equals(object obj)
            {
                return obj is TimingApplierKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((int)Timing * 397) ^ (int)ApplierKind;
                }
            }
        }

        private sealed class ModuleRegistration
        {
            public ISpecialKeywordModule Module { get; }
            public long Order { get; }

            public ModuleRegistration(ISpecialKeywordModule module, long order)
            {
                Module = module;
                Order = order;
            }
        }

        private readonly Dictionary<string, ModuleRegistration> _modulesById =
            new Dictionary<string, ModuleRegistration>(StringComparer.Ordinal);
        private readonly List<ISpecialKeywordModule> _allModules = new List<ISpecialKeywordModule>();
        private readonly ReadOnlyCollection<ISpecialKeywordModule> _readOnlyAllModules;
        private readonly Dictionary<CombatTriggerTiming, List<ModuleRegistration>> _byTiming =
            new Dictionary<CombatTriggerTiming, List<ModuleRegistration>>();
        private readonly Dictionary<TimingApplierKey, List<ModuleRegistration>> _byTimingAndApplier =
            new Dictionary<TimingApplierKey, List<ModuleRegistration>>();

        private long _nextOrder;

        /// <summary>当前已注册的特殊词条模块数量。</summary>
        public int Count => _modulesById.Count;

        /// <summary>当前已注册的全部特殊词条模块只读列表。</summary>
        public IReadOnlyList<ISpecialKeywordModule> AllModules => _readOnlyAllModules;

        public SpecialKeywordModuleRegistry()
        {
            _readOnlyAllModules = new ReadOnlyCollection<ISpecialKeywordModule>(_allModules);
        }

        /// <summary>创建并预注册全部内置特殊词条模块的默认注册表。</summary>
        public static SpecialKeywordModuleRegistry CreateDefault()
        {
            var registry = new SpecialKeywordModuleRegistry();
            registry.Register(new SpacetimeRuptureSpecialKeywordModule());
            registry.Register(new SpacetimeFlowSpecialKeywordModule());
            registry.Register(new SpacetimeTraceSpecialKeywordModule());
            registry.Register(new GoldenShieldGlowSpecialKeywordModule());
            registry.Register(new BossTraitSpecialKeywordModule());
            registry.Register(new VoidFuseSpecialKeywordModule());
            registry.Register(new CutInSpecialKeywordModule());
            registry.Register(new ExtraTurnSpecialKeywordModule());
            return registry;
        }

        /// <summary>
        /// 注册单个特殊词条模块。
        /// 严格校验：
        /// 1) 非空且 ModuleId / KeywordName 非空白；
        /// 2) ModuleId 零重复；
        /// 3) SupportedTimings 与 SupportedAppliers 非空、零重复、零非法枚举且禁止 None；
        /// 4) T59 静态防线：凡标记为速度降低类效果（或词条名命中速度降低/速度提升规则）严禁绑定非 OnBattleStart 时机。
        /// </summary>
        public void Register(ISpecialKeywordModule module)
        {
            if (module == null)
            {
                throw new ArgumentNullException(nameof(module));
            }

            if (string.IsNullOrWhiteSpace(module.ModuleId))
            {
                throw new ArgumentException("Special keyword module ModuleId cannot be null or whitespace.", nameof(module));
            }

            if (string.IsNullOrWhiteSpace(module.KeywordName))
            {
                throw new ArgumentException("Special keyword module KeywordName cannot be null or whitespace.", nameof(module));
            }

            string normalizedId = module.ModuleId.Trim();
            if (_modulesById.ContainsKey(normalizedId))
            {
                throw new InvalidOperationException(
                    $"Duplicate special keyword module registration detected for ModuleId '{normalizedId}'.");
            }

            IReadOnlyList<CombatTriggerTiming> timings = module.SupportedTimings;
            if (timings == null || timings.Count == 0)
            {
                throw new ArgumentException(
                    $"Special keyword module '{normalizedId}' must declare at least one CombatTriggerTiming.",
                    nameof(module));
            }

            IReadOnlyList<SpecialKeywordApplierKind> appliers = module.SupportedAppliers;
            if (appliers == null || appliers.Count == 0)
            {
                throw new ArgumentException(
                    $"Special keyword module '{normalizedId}' must declare at least one SpecialKeywordApplierKind.",
                    nameof(module));
            }

            bool isSpeedRestricted = module.IsSpeedReductionEffect
                || IsSpeedReductionKeywordName(module.KeywordName);

            var validatedTimings = new List<CombatTriggerTiming>(timings.Count);
            var seenTimings = new HashSet<CombatTriggerTiming>();
            for (int i = 0; i < timings.Count; i++)
            {
                CombatTriggerTiming timing = timings[i];
                if (!Enum.IsDefined(typeof(CombatTriggerTiming), timing) || timing == CombatTriggerTiming.None)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(module),
                        timing,
                        $"Special keyword module '{normalizedId}' contains invalid CombatTriggerTiming '{timing}'.");
                }

                if (!seenTimings.Add(timing))
                {
                    throw new ArgumentException(
                        $"Special keyword module '{normalizedId}' declares duplicate CombatTriggerTiming '{timing}'.",
                        nameof(module));
                }

                if (isSpeedRestricted && timing != CombatTriggerTiming.OnBattleStart)
                {
                    throw new InvalidOperationException(
                        $"[T59] Speed reduction special keyword module '{normalizedId}' ('{module.KeywordName}') " +
                        $"cannot bind to '{timing}'; only CombatTriggerTiming.OnBattleStart is allowed.");
                }

                validatedTimings.Add(timing);
            }

            var validatedAppliers = new List<SpecialKeywordApplierKind>(appliers.Count);
            var seenAppliers = new HashSet<SpecialKeywordApplierKind>();
            for (int i = 0; i < appliers.Count; i++)
            {
                SpecialKeywordApplierKind applier = appliers[i];
                if (!SpecialKeywordApplierKindHelper.IsValidActive(applier))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(module),
                        applier,
                        $"Special keyword module '{normalizedId}' contains invalid SpecialKeywordApplierKind '{applier}'.");
                }

                if (!seenAppliers.Add(applier))
                {
                    throw new ArgumentException(
                        $"Special keyword module '{normalizedId}' declares duplicate SpecialKeywordApplierKind '{applier}'.",
                        nameof(module));
                }

                validatedAppliers.Add(applier);
            }

            var registration = new ModuleRegistration(module, _nextOrder++);
            _modulesById[normalizedId] = registration;
            _allModules.Add(module);

            for (int t = 0; t < validatedTimings.Count; t++)
            {
                CombatTriggerTiming timing = validatedTimings[t];
                if (!_byTiming.TryGetValue(timing, out List<ModuleRegistration> timingBucket))
                {
                    timingBucket = new List<ModuleRegistration>();
                    _byTiming[timing] = timingBucket;
                }

                timingBucket.Add(registration);
                timingBucket.Sort(CompareRegistrations);

                for (int a = 0; a < validatedAppliers.Count; a++)
                {
                    var key = new TimingApplierKey(timing, validatedAppliers[a]);
                    if (!_byTimingAndApplier.TryGetValue(key, out List<ModuleRegistration> pairBucket))
                    {
                        pairBucket = new List<ModuleRegistration>();
                        _byTimingAndApplier[key] = pairBucket;
                    }

                    pairBucket.Add(registration);
                    pairBucket.Sort(CompareRegistrations);
                }
            }
        }

        /// <summary>按 ModuleId 查询已注册模块。</summary>
        public bool TryGetModule(string moduleId, out ISpecialKeywordModule module)
        {
            if (!string.IsNullOrWhiteSpace(moduleId)
                && _modulesById.TryGetValue(moduleId.Trim(), out ModuleRegistration reg))
            {
                module = reg.Module;
                return true;
            }

            module = null;
            return false;
        }

        /// <summary>判断是否已注册指定 ModuleId 的模块。</summary>
        public bool ContainsModule(string moduleId)
        {
            return !string.IsNullOrWhiteSpace(moduleId) && _modulesById.ContainsKey(moduleId.Trim());
        }

        /// <summary>按触发时机查询所有已注册模块（按 Priority 与注册顺序稳定排序）。</summary>
        public IReadOnlyList<ISpecialKeywordModule> GetModulesForTiming(CombatTriggerTiming timing)
        {
            if (!_byTiming.TryGetValue(timing, out List<ModuleRegistration> bucket) || bucket.Count == 0)
            {
                return Array.Empty<ISpecialKeywordModule>();
            }

            var result = new ISpecialKeywordModule[bucket.Count];
            for (int i = 0; i < bucket.Count; i++)
            {
                result[i] = bucket[i].Module;
            }

            return result;
        }

        /// <summary>按 (触发时机, 施与者枚举) 组合键查询所有已注册模块。</summary>
        public IReadOnlyList<ISpecialKeywordModule> GetModulesFor(
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind)
        {
            var key = new TimingApplierKey(timing, applierKind);
            if (!_byTimingAndApplier.TryGetValue(key, out List<ModuleRegistration> bucket) || bucket.Count == 0)
            {
                return Array.Empty<ISpecialKeywordModule>();
            }

            var result = new ISpecialKeywordModule[bucket.Count];
            for (int i = 0; i < bucket.Count; i++)
            {
                result[i] = bucket[i].Module;
            }

            return result;
        }

        /// <summary>
        /// 按触发时机分发执行模块；若 <paramref name="context"/> 指定了非 None 的 <see cref="SpecialKeywordContext.ApplierKind"/>，
        /// 则自动收敛至 (timing, applierKind) 索引桶。返回实际生效的模块数量。
        /// </summary>
        public int Dispatch(CombatTriggerTiming timing, SpecialKeywordContext context)
        {
            if (context == null)
            {
                return 0;
            }

            if (context.ApplierKind != SpecialKeywordApplierKind.None)
            {
                return Dispatch(timing, context.ApplierKind, context);
            }

            if (!_byTiming.TryGetValue(timing, out List<ModuleRegistration> bucket) || bucket.Count == 0)
            {
                return 0;
            }

            return ExecuteBucket(bucket, context);
        }

        /// <summary>
        /// 按 (<see cref="CombatTriggerTiming"/>, <see cref="SpecialKeywordApplierKind"/>) 组合键精确分发执行模块。
        /// 返回实际生效的模块数量。
        /// </summary>
        public int Dispatch(
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind,
            SpecialKeywordContext context)
        {
            if (context == null)
            {
                return 0;
            }

            var key = new TimingApplierKey(timing, applierKind);
            if (!_byTimingAndApplier.TryGetValue(key, out List<ModuleRegistration> bucket) || bucket.Count == 0)
            {
                return 0;
            }

            return ExecuteBucket(bucket, context);
        }

        /// <summary>
        /// 按指定 ModuleId 精确分发单个已注册模块（用于现有管线在固定结算点零顺序漂移地委托执行）。
        /// </summary>
        public bool TryDispatchModule(string moduleId, SpecialKeywordContext context)
        {
            if (context == null || string.IsNullOrWhiteSpace(moduleId))
            {
                return false;
            }

            if (!_modulesById.TryGetValue(moduleId.Trim(), out ModuleRegistration reg))
            {
                return false;
            }

            ISpecialKeywordModule module = reg.Module;
            if (!SupportsTiming(module, context.Timing))
            {
                return false;
            }

            if (context.ApplierKind != SpecialKeywordApplierKind.None
                && !SupportsApplier(module, context.ApplierKind))
            {
                return false;
            }

            return module.CanExecute(context) && module.Execute(context);
        }

        /// <summary>按词条名与触发时机/施与者分发匹配模块，返回实际生效的模块数量。</summary>
        public int DispatchByKeyword(
            string keywordName,
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind,
            SpecialKeywordContext context)
        {
            if (context == null || string.IsNullOrWhiteSpace(keywordName))
            {
                return 0;
            }

            List<ModuleRegistration> bucket;
            if (applierKind != SpecialKeywordApplierKind.None)
            {
                var key = new TimingApplierKey(timing, applierKind);
                if (!_byTimingAndApplier.TryGetValue(key, out bucket) || bucket.Count == 0)
                {
                    return 0;
                }
            }
            else if (!_byTiming.TryGetValue(timing, out bucket) || bucket.Count == 0)
            {
                return 0;
            }

            string normalizedKeyword = keywordName.Trim();
            int executed = 0;
            var snapshot = new ModuleRegistration[bucket.Count];
            bucket.CopyTo(snapshot);

            for (int i = 0; i < snapshot.Length; i++)
            {
                ISpecialKeywordModule module = snapshot[i].Module;
                if (StringComparer.Ordinal.Equals(module.KeywordName, normalizedKeyword)
                    && module.CanExecute(context)
                    && module.Execute(context))
                {
                    executed++;
                }
            }

            return executed;
        }

        /// <summary>按 ModuleId 注销模块，成功移除返回 true。</summary>
        public bool Unregister(string moduleId)
        {
            if (string.IsNullOrWhiteSpace(moduleId))
            {
                return false;
            }

            string normalizedId = moduleId.Trim();
            if (!_modulesById.TryGetValue(normalizedId, out ModuleRegistration reg))
            {
                return false;
            }

            _modulesById.Remove(normalizedId);
            _allModules.Remove(reg.Module);

            foreach (KeyValuePair<CombatTriggerTiming, List<ModuleRegistration>> pair in _byTiming)
            {
                pair.Value.Remove(reg);
            }

            foreach (KeyValuePair<TimingApplierKey, List<ModuleRegistration>> pair in _byTimingAndApplier)
            {
                pair.Value.Remove(reg);
            }

            return true;
        }

        /// <summary>清空全部已注册模块。</summary>
        public void Clear()
        {
            _modulesById.Clear();
            _allModules.Clear();
            _byTiming.Clear();
            _byTimingAndApplier.Clear();
        }

        private static int ExecuteBucket(List<ModuleRegistration> bucket, SpecialKeywordContext context)
        {
            int executed = 0;
            var snapshot = new ModuleRegistration[bucket.Count];
            bucket.CopyTo(snapshot);

            for (int i = 0; i < snapshot.Length; i++)
            {
                ISpecialKeywordModule module = snapshot[i].Module;
                if (module.CanExecute(context) && module.Execute(context))
                {
                    executed++;
                }
            }

            return executed;
        }

        private static bool SupportsTiming(ISpecialKeywordModule module, CombatTriggerTiming timing)
        {
            IReadOnlyList<CombatTriggerTiming> timings = module.SupportedTimings;
            for (int i = 0; i < timings.Count; i++)
            {
                if (timings[i] == timing)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool SupportsApplier(ISpecialKeywordModule module, SpecialKeywordApplierKind applierKind)
        {
            IReadOnlyList<SpecialKeywordApplierKind> appliers = module.SupportedAppliers;
            for (int i = 0; i < appliers.Count; i++)
            {
                if (appliers[i] == applierKind)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSpeedReductionKeywordName(string keywordName)
        {
            if (string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            string trimmed = keywordName.Trim();
            return CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(trimmed)
                || trimmed.IndexOf("速度降低", StringComparison.Ordinal) >= 0;
        }

        private static int CompareRegistrations(ModuleRegistration a, ModuleRegistration b)
        {
            int priorityCmp = a.Module.Priority.CompareTo(b.Module.Priority);
            if (priorityCmp != 0)
            {
                return priorityCmp;
            }

            return a.Order.CompareTo(b.Order);
        }
    }
}
