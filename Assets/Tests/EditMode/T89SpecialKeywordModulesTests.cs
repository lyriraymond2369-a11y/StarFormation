using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T89 特殊词条模块化 EditMode 专项验收测试：
    /// 1) SpecialKeywordModuleRegistry 契约与静态防线：重复 ModuleId、重复 Timing/Applier 声明、
    ///    非法/None 枚举校验、T59 速度降低/速度提升类仅限 OnBattleStart 静态拦截、双层索引与生命周期；
    /// 2) 6+2 内置特殊词条模块独立分发：
    ///    【时空断裂】OnUltimateHit -> Target/RowNextEnemy（原目标存活打原目标、阵亡顺延同排后方首个存活敌方、无目标安全跳过）；
    ///    【时空流转】OnAfterDamaged -> Self（存活持有者按槽位顺序各获 1 点，阵亡/战斗终止跳过）；
    ///    【时空追溯】OnUltimateStart -> Self（按消耗点数获得战役激增-50/点）；
    ///    【金盾鎏辉】OnBattleStart / OnFullRoundStart / OnUnitDefeated -> AllyTeam；
    ///    【boss特性】OnBattleStart / OnAfterDamaged -> BossSystem（开战增益与九重齿轮主脑 P1->P2->P3 阶段切换）；
    ///    【融合】VoidFuseSpecialKeywordModule 桥接 ExecuteForSpecialModule(...)，并与 T87/T88 钩子总线行为等价；
    ///    【插队】/【回合获取】轻量注册适配，且与原行动队列顺序保持一致。
    /// 本文件仅新增测试，不修改任何 StarGrid.Core 生产代码。
    /// </summary>
    [TestFixture]
    public sealed class T89SpecialKeywordModulesTests
    {
        private sealed class ZeroRollRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max) => min;

            public double NextDouble() => 0.999999;
        }

        private sealed class StubModule : ISpecialKeywordModule
        {
            public string ModuleId { get; set; } = "stub_module";
            public string KeywordName { get; set; } = "测试词条";
            public IReadOnlyList<CombatTriggerTiming> SupportedTimings { get; set; } = new[] { CombatTriggerTiming.OnBattleStart };
            public IReadOnlyList<SpecialKeywordApplierKind> SupportedAppliers { get; set; } = new[] { SpecialKeywordApplierKind.Self };
            public bool IsSpeedReductionEffect { get; set; }
            public int Priority { get; set; }
            public Func<SpecialKeywordContext, bool> CanExecuteHandler { get; set; }
            public Func<SpecialKeywordContext, bool> ExecuteHandler { get; set; }
            public int ExecuteCallCount { get; private set; }

            public bool CanExecute(SpecialKeywordContext context)
            {
                return CanExecuteHandler == null || CanExecuteHandler(context);
            }

            public bool Execute(SpecialKeywordContext context)
            {
                ExecuteCallCount++;
                return ExecuteHandler == null || ExecuteHandler(context);
            }
        }

        private sealed class TestHook : ICombatEffectHook
        {
            private readonly Action<CombatEffectContext> _execute;
            private readonly Func<CombatEffectContext, bool> _canTrigger;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming { get; }
            public int Priority { get; }

            public TestHook(
                string hookId,
                CombatTriggerTiming triggerTiming,
                Action<CombatEffectContext> execute,
                Func<CombatEffectContext, bool> canTrigger = null,
                int priority = 0)
            {
                HookId = hookId;
                TriggerTiming = triggerTiming;
                Priority = priority;
                _execute = execute;
                _canTrigger = canTrigger ?? (_ => true);
            }

            public bool CanTrigger(CombatEffectContext context) => _canTrigger(context);

            public void Execute(CombatEffectContext context) => _execute(context);
        }

        private static CharacterDefinition GetDefinition(string unitId)
        {
            Assert.IsTrue(
                CharacterTemplateCatalog.Default.TryGetDefinition(unitId, out CharacterDefinition definition),
                "CharacterTemplateCatalog 缺少角色：" + unitId);
            return definition;
        }

        private static CharacterBase CreateUnitFromDefinition(
            CharacterDefinition def,
            TeamSide side,
            int slot,
            string instanceIdOverride = null,
            int? maxHpOverride = null)
        {
            return new CharacterBase(
                roleType: def.RoleType,
                teamSide: side,
                slotIndex: slot,
                randomSource: new ZeroRollRandomSource(),
                instanceId: instanceIdOverride ?? def.UnitId,
                maxHpOverride: maxHpOverride ?? def.MaxHp,
                attackOverride: def.Attack,
                defenseOverride: def.Defense,
                speedOverride: def.Speed,
                profile: def.ToCharacterProfile(),
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: def.PierceRate,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        private static CharacterBase CreateSimpleUnit(
            string id,
            TeamSide side,
            int slot,
            int hp = 1000,
            int atk = 0,
            int def = 0,
            int spd = 10,
            RoleType role = RoleType.Tank,
            CharacterProfile profile = null,
            int? maxUltimatePoints = null)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slot,
                randomSource: new ZeroRollRandomSource(),
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static BattlePipeline CreatePipeline()
        {
            return new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: new RowPriorityTargetSelector(GameConfig.Default),
                damageCalculator: new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new ZeroRollRandomSource(),
                ultimateHook: null,
                enableAutoUltimate: false);
        }

        private static SpecialKeywordModuleRegistry CreateSingleModuleRegistry(ISpecialKeywordModule module)
        {
            var registry = new SpecialKeywordModuleRegistry();
            registry.Register(module);
            return registry;
        }

        private static bool HasTag(BattleCombatEvent combatEvent, string tag)
        {
            return combatEvent != null
                && combatEvent.TriggerTags != null
                && combatEvent.TriggerTags.Any(t => string.Equals(t, tag, StringComparison.Ordinal));
        }

        private static bool HasTag(BattleActionRecord record, string tag)
        {
            return record != null
                && record.TriggerTags != null
                && record.TriggerTags.Any(t => string.Equals(t, tag, StringComparison.Ordinal));
        }

        private static void AssertModuleMetadata(
            SpecialKeywordModuleRegistry registry,
            string moduleId,
            string keywordName,
            Type expectedType,
            CombatTriggerTiming[] expectedTimings,
            SpecialKeywordApplierKind[] expectedAppliers,
            int expectedPriority)
        {
            Assert.IsTrue(registry.TryGetModule(moduleId, out ISpecialKeywordModule module), "缺少模块：" + moduleId);
            Assert.IsTrue(registry.ContainsModule(moduleId), "ContainsModule 应为 true：" + moduleId);
            Assert.AreEqual(expectedType, module.GetType(), "模块类型不匹配：" + moduleId);
            Assert.AreEqual(moduleId, module.ModuleId);
            Assert.AreEqual(keywordName, module.KeywordName);
            Assert.IsFalse(module.IsSpeedReductionEffect, "内置模块不应标记为速度降低类：" + moduleId);
            Assert.AreEqual(expectedPriority, module.Priority, "优先级不匹配：" + moduleId);
            CollectionAssert.AreEqual(expectedTimings, module.SupportedTimings.ToArray(), "触发时机不匹配：" + moduleId);
            CollectionAssert.AreEqual(expectedAppliers, module.SupportedAppliers.ToArray(), "施与者不匹配：" + moduleId);
        }

        private static void AssertVoidFuseRecordEqual(VoidFuseRecord expected, VoidFuseRecord actual)
        {
            Assert.AreEqual(expected.RoundIndex, actual.RoundIndex);
            Assert.AreEqual(expected.SourceTag, actual.SourceTag);
            Assert.AreEqual(expected.TargetUnitId, actual.TargetUnitId);
            Assert.AreEqual(expected.SourceDebuffKeyword, actual.SourceDebuffKeyword);
            Assert.AreEqual(expected.SourceDebuffValue, actual.SourceDebuffValue);
            Assert.AreEqual(expected.InvertedBuffKeyword, actual.InvertedBuffKeyword);
            Assert.AreEqual(expected.InvertedBuffValue, actual.InvertedBuffValue);
            Assert.AreEqual(expected.InvertRatioPercent, actual.InvertRatioPercent);
            Assert.AreEqual(expected.IsFallbackMapping, actual.IsFallbackMapping);
            Assert.AreEqual(expected.ReflectedToEnemies, actual.ReflectedToEnemies);
            Assert.AreEqual(expected.ReflectedEnemyCount, actual.ReflectedEnemyCount);
            Assert.AreEqual(expected.SummaryText, actual.SummaryText);
        }

        private static CombatEffectContext CreateEffectContext(
            CombatTriggerTiming timing,
            int roundIndex,
            ICharacterBase source,
            ICharacterBase target,
            IReadOnlyList<ICharacterBase> players,
            IReadOnlyList<ICharacterBase> enemies,
            Action<BattleCombatEvent> emit)
        {
            return new CombatEffectContext(
                timing: timing,
                roundIndex: roundIndex,
                sourceUnit: source,
                targetUnit: target,
                primaryTarget: target,
                playerUnits: players,
                enemyUnits: enemies,
                firstMover: TeamSide.Player,
                emitCombatEvent: emit);
        }

        private static SpecialKeywordContext CreateVoidFuseContext(
            CombatTriggerTiming timing,
            SpecialKeywordApplierKind applierKind,
            int roundIndex,
            ICharacterBase actor,
            ICharacterBase target,
            IReadOnlyList<ICharacterBase> allyTeam,
            IReadOnlyList<ICharacterBase> enemyTeam,
            CombatEffectContext effectContext,
            VoidFuseRuntime runtime,
            Action<BattleCombatEvent> emit)
        {
            return new SpecialKeywordContext(
                timing: timing,
                applierKind: applierKind,
                roundIndex: roundIndex,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                actor: actor,
                target: target,
                attacker: actor,
                allyTeam: allyTeam,
                enemyTeam: enemyTeam,
                playerUnits: allyTeam,
                enemyUnits: enemyTeam,
                battleContext: effectContext,
                eventEmitter: emit,
                voidFuseRuntime: runtime,
                isBattleOngoing: true);
        }

        private static VoidFuseRuntime CreateVoidFuseRuntimeWithHooks(
            ResonanceTierThreshold tier,
            out CombatEffectHookBus bus,
            out IReadOnlyList<string> hookIds)
        {
            var runtime = new VoidFuseRuntime(new ZeroRollRandomSource());
            bus = new CombatEffectHookBus(strictMode: true);
            hookIds = runtime.RegisterHooks(bus, Array.Empty<BuffDefinition>(), tier);
            return runtime;
        }

        private static SpecialKeywordContext CreateRuptureContext(
            ICharacterBase actor,
            ICharacterBase target,
            CharacterPassiveRuntime runtime,
            SpecialKeywordApplierKind applierKind,
            IReadOnlyList<ICharacterBase> allyTeam,
            IReadOnlyList<ICharacterBase> enemyTeam,
            List<BattleCombatEvent> events,
            int damageAmount = 200,
            bool isUltimate = true,
            bool isPierced = true,
            Func<ICharacterBase, ICharacterBase> findRowNextEnemy = null,
            Func<ICharacterBase, ICharacterBase> resolveFocusRedirect = null,
            Action<ICharacterBase, int, int, int> emitDeathReviveEvent = null,
            Action<ICharacterBase, TeamSide, string, int, int, int, int, IReadOnlyList<string>, ElementReactionType, string, bool> handleUnitDefeated = null)
        {
            return new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUltimateHit,
                applierKind: applierKind,
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                actor: actor,
                target: target,
                attacker: actor,
                allyTeam: allyTeam,
                enemyTeam: enemyTeam,
                playerUnits: allyTeam,
                enemyUnits: enemyTeam,
                eventEmitter: events != null ? events.Add : (Action<BattleCombatEvent>)null,
                passiveRuntime: runtime,
                damageAmount: damageAmount,
                isPierced: isPierced,
                isUltimate: isUltimate,
                isBattleOngoing: true,
                findRowNextEnemy: findRowNextEnemy,
                resolveFocusRedirect: resolveFocusRedirect,
                emitDeathReviveEvent: emitDeathReviveEvent,
                handleUnitDefeated: handleUnitDefeated);
        }

        // ==================================================================
        // 1) SpecialKeywordModuleRegistry 契约与静态防线
        // ==================================================================

        [Test]
        public void T89_Registry_CreateDefault_RegistersAllEightBuiltInModules_WithExpectedMetadata()
        {
            SpecialKeywordModuleRegistry registry = SpecialKeywordModuleRegistry.CreateDefault();

            Assert.AreEqual(8, registry.Count, "默认注册表应注册 6+2 共 8 个内置特殊词条模块。");
            Assert.AreEqual(8, registry.AllModules.Count);
            Assert.AreEqual(8, registry.AllModules.Select(m => m.ModuleId).Distinct(StringComparer.Ordinal).Count(), "ModuleId 应全局唯一。");
            Assert.AreEqual(8, registry.AllModules.Select(m => m.KeywordName).Distinct(StringComparer.Ordinal).Count(), "KeywordName 应各不相同。");

            CombatTriggerTiming[] cutInLikeTimings =
            {
                CombatTriggerTiming.OnBattleStart,
                CombatTriggerTiming.OnFullRoundStart,
                CombatTriggerTiming.OnBeforeAction,
                CombatTriggerTiming.OnAfterAction,
                CombatTriggerTiming.OnBasicAttackHit,
                CombatTriggerTiming.OnUltimateStart,
                CombatTriggerTiming.OnUltimateHit,
                CombatTriggerTiming.OnUltimateResolved,
                CombatTriggerTiming.OnAfterDamaged,
                CombatTriggerTiming.OnElementReaction,
                CombatTriggerTiming.OnUnitDefeated
            };
            SpecialKeywordApplierKind[] cutInLikeAppliers =
            {
                SpecialKeywordApplierKind.Self,
                SpecialKeywordApplierKind.Target,
                SpecialKeywordApplierKind.AllyTeam
            };

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.SpacetimeRupture,
                CharacterPassiveRuntime.SpacetimeRuptureTag,
                typeof(SpacetimeRuptureSpecialKeywordModule),
                new[] { CombatTriggerTiming.OnUltimateHit },
                new[] { SpecialKeywordApplierKind.Target, SpecialKeywordApplierKind.RowNextEnemy },
                100);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.SpacetimeFlow,
                CharacterPassiveRuntime.SpacetimeFlowTag,
                typeof(SpacetimeFlowSpecialKeywordModule),
                new[] { CombatTriggerTiming.OnAfterDamaged },
                new[] { SpecialKeywordApplierKind.Self },
                110);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.SpacetimeTrace,
                CharacterPassiveRuntime.SpacetimeTraceTag,
                typeof(SpacetimeTraceSpecialKeywordModule),
                new[] { CombatTriggerTiming.OnUltimateStart },
                new[] { SpecialKeywordApplierKind.Self },
                100);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.GoldenShieldGlow,
                CharacterPassiveRuntime.GoldenShieldGlowTag,
                typeof(GoldenShieldGlowSpecialKeywordModule),
                new[]
                {
                    CombatTriggerTiming.OnBattleStart,
                    CombatTriggerTiming.OnFullRoundStart,
                    CombatTriggerTiming.OnUnitDefeated
                },
                new[] { SpecialKeywordApplierKind.AllyTeam },
                100);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.BossTrait,
                CharacterPassiveRuntime.BossTraitTag,
                typeof(BossTraitSpecialKeywordModule),
                new[]
                {
                    CombatTriggerTiming.OnBattleStart,
                    CombatTriggerTiming.OnAfterDamaged
                },
                new[] { SpecialKeywordApplierKind.BossSystem },
                100);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.VoidFuse,
                "融合",
                typeof(VoidFuseSpecialKeywordModule),
                new[]
                {
                    CombatTriggerTiming.OnBattleStart,
                    CombatTriggerTiming.OnFullRoundStart,
                    CombatTriggerTiming.OnAfterDamaged
                },
                new[]
                {
                    SpecialKeywordApplierKind.Self,
                    SpecialKeywordApplierKind.RandomEnemy,
                    SpecialKeywordApplierKind.EnemyTeam
                },
                120);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.CutIn,
                CombatEffectExecutor.CutInKeywordDisplayName,
                typeof(CutInSpecialKeywordModule),
                cutInLikeTimings,
                cutInLikeAppliers,
                150);

            AssertModuleMetadata(
                registry,
                SpecialKeywordModuleIds.ExtraTurn,
                "回合获取",
                typeof(ExtraTurnSpecialKeywordModule),
                cutInLikeTimings,
                cutInLikeAppliers,
                160);
        }

        [Test]
        public void T89_Registry_Register_RejectsNullBlankAndDuplicateModuleIds()
        {
            var registry = new SpecialKeywordModuleRegistry();

            Assert.Throws<ArgumentNullException>(() => registry.Register(null), "null 模块应抛出 ArgumentNullException。");
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule { ModuleId = string.Empty }), "空 ModuleId 应抛出 ArgumentException。");
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule { ModuleId = "   " }), "空白 ModuleId 应抛出 ArgumentException。");
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule { ModuleId = "T89_BLANK_NAME", KeywordName = " " }), "空白 KeywordName 应抛出 ArgumentException。");
            Assert.AreEqual(0, registry.Count, "校验失败的模块不应写入注册表。");

            var first = new StubModule { ModuleId = "T89_DUP_MODULE", KeywordName = "重复模块" };
            registry.Register(first);
            Assert.AreEqual(1, registry.Count);

            Assert.Throws<InvalidOperationException>(
                () => registry.Register(new StubModule { ModuleId = "T89_DUP_MODULE", KeywordName = "重复模块2" }),
                "重复 ModuleId 应抛出 InvalidOperationException。");
            Assert.Throws<InvalidOperationException>(
                () => registry.Register(new StubModule { ModuleId = "  T89_DUP_MODULE  ", KeywordName = "重复模块3" }),
                "去除首尾空白后的重复 ModuleId 也应被拒绝。");
            Assert.AreEqual(1, registry.Count);
        }

        [Test]
        public void T89_Registry_Register_RejectsInvalidNoneAndDuplicateTimingsOrAppliers()
        {
            var registry = new SpecialKeywordModuleRegistry();
            int seq = 0;

            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_T_NULL_" + seq++,
                SupportedTimings = null
            }));
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_T_EMPTY_" + seq++,
                SupportedTimings = Array.Empty<CombatTriggerTiming>()
            }));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_T_NONE_" + seq++,
                SupportedTimings = new[] { CombatTriggerTiming.OnBattleStart, CombatTriggerTiming.None }
            }));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_T_INVALID_" + seq++,
                SupportedTimings = new[] { (CombatTriggerTiming)999 }
            }));
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_T_DUP_" + seq++,
                SupportedTimings = new[] { CombatTriggerTiming.OnBattleStart, CombatTriggerTiming.OnBattleStart }
            }));

            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_A_NULL_" + seq++,
                SupportedAppliers = null
            }));
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_A_EMPTY_" + seq++,
                SupportedAppliers = Array.Empty<SpecialKeywordApplierKind>()
            }));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_A_NONE_" + seq++,
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self, SpecialKeywordApplierKind.None }
            }));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_A_INVALID_" + seq++,
                SupportedAppliers = new[] { (SpecialKeywordApplierKind)999 }
            }));
            Assert.Throws<ArgumentException>(() => registry.Register(new StubModule
            {
                ModuleId = "T89_A_DUP_" + seq++,
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self, SpecialKeywordApplierKind.Self }
            }));

            Assert.AreEqual(0, registry.Count, "所有非法注册均应保持注册表为空。");
        }

        [Test]
        public void T89_Registry_T59StaticDefense_SpeedReductionOrSpeedNamedOnlyAllowedOnBattleStart()
        {
            var flaggedRegistry = new SpecialKeywordModuleRegistry();

            InvalidOperationException flaggedException = Assert.Throws<InvalidOperationException>(
                () => flaggedRegistry.Register(new StubModule
                {
                    ModuleId = "T89_SPEED_FLAG_AFTER",
                    KeywordName = "测试减速机制",
                    IsSpeedReductionEffect = true,
                    SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged }
                }),
                "标记 IsSpeedReductionEffect=true 且绑定非 OnBattleStart 必须被 T59 静态防线拦截。");
            StringAssert.Contains("[T59]", flaggedException.Message);
            Assert.AreEqual(0, flaggedRegistry.Count, "被拦截模块不应部分写入。");

            Assert.Throws<InvalidOperationException>(
                () => flaggedRegistry.Register(new StubModule
                {
                    ModuleId = "T89_SPEED_FLAG_MULTI",
                    KeywordName = "测试减速机制",
                    IsSpeedReductionEffect = true,
                    SupportedTimings = new[]
                    {
                        CombatTriggerTiming.OnBattleStart,
                        CombatTriggerTiming.OnFullRoundStart
                    }
                }),
                "多触发时机中包含任意非 OnBattleStart 时机也应整体拒绝。");
            Assert.AreEqual(0, flaggedRegistry.Count);

            Assert.DoesNotThrow(
                () => flaggedRegistry.Register(new StubModule
                {
                    ModuleId = "T89_SPEED_FLAG_OK",
                    KeywordName = "测试减速机制",
                    IsSpeedReductionEffect = true,
                    SupportedTimings = new[] { CombatTriggerTiming.OnBattleStart }
                }),
                "速度降低类模块仅绑定 OnBattleStart 应允许注册。");
            Assert.AreEqual(1, flaggedRegistry.Count);

            string[] restrictedKeywordNames =
            {
                "速度降低",
                "速度降低-20",
                "群体速度降低",
                "速度提升",
                "kw_spd_up",
                "kw_spd_down"
            };
            for (int i = 0; i < restrictedKeywordNames.Length; i++)
            {
                var registry = new SpecialKeywordModuleRegistry();
                string keywordName = restrictedKeywordNames[i];
                InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                    () => registry.Register(new StubModule
                    {
                        ModuleId = "T89_SPEED_NAME_" + i,
                        KeywordName = keywordName,
                        IsSpeedReductionEffect = false,
                        SupportedTimings = new[] { CombatTriggerTiming.OnFullRoundStart }
                    }),
                    "词条名命中速度降低/速度提升规则时应被拦截：" + keywordName);
                StringAssert.Contains("[T59]", exception.Message);
                Assert.AreEqual(0, registry.Count);
            }

            var allowedNamedRegistry = new SpecialKeywordModuleRegistry();
            Assert.DoesNotThrow(
                () => allowedNamedRegistry.Register(new StubModule
                {
                    ModuleId = "T89_SPEED_NAME_OK",
                    KeywordName = "速度提升",
                    IsSpeedReductionEffect = false,
                    SupportedTimings = new[] { CombatTriggerTiming.OnBattleStart }
                }),
                "速度提升词条绑定 OnBattleStart 应允许注册。");
            Assert.AreEqual(1, allowedNamedRegistry.Count);

            var normalRegistry = new SpecialKeywordModuleRegistry();
            Assert.DoesNotThrow(
                () => normalRegistry.Register(new StubModule
                {
                    ModuleId = "T89_NORMAL_TIMING_OK",
                    KeywordName = "普通词条",
                    SupportedTimings = new[] { CombatTriggerTiming.OnFullRoundStart }
                }));
            Assert.AreEqual(1, normalRegistry.Count);
        }

        [Test]
        public void T89_ApplierKindHelper_ValidatesNoneInvalidAndProvidesDisplayNames()
        {
            Assert.IsFalse(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.None));
            Assert.IsFalse(SpecialKeywordApplierKindHelper.IsValidActive((SpecialKeywordApplierKind)999));
            Assert.IsFalse(SpecialKeywordApplierKindHelper.IsValidActive((SpecialKeywordApplierKind)(-1)));

            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.Self));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.Target));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.RowNextEnemy));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.Attacker));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.AllyTeam));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.EnemyTeam));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.RandomEnemy));
            Assert.IsTrue(SpecialKeywordApplierKindHelper.IsValidActive(SpecialKeywordApplierKind.BossSystem));

            Assert.AreEqual("未指定", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.None));
            Assert.AreEqual("自身", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.Self));
            Assert.AreEqual("目标", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.Target));
            Assert.AreEqual("同排后方敌方", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.RowNextEnemy));
            Assert.AreEqual("攻击方", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.Attacker));
            Assert.AreEqual("己方全体", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.AllyTeam));
            Assert.AreEqual("敌方全体", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.EnemyTeam));
            Assert.AreEqual("随机敌方", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.RandomEnemy));
            Assert.AreEqual("Boss系统", SpecialKeywordApplierKindHelper.GetDisplayName(SpecialKeywordApplierKind.BossSystem));
            Assert.AreEqual("未知施与者", SpecialKeywordApplierKindHelper.GetDisplayName((SpecialKeywordApplierKind)999));
        }

        [Test]
        public void T89_Registry_IndexingDispatchPriorityKeywordLookupAndLifecycle()
        {
            var log = new List<string>();
            var m1 = new StubModule
            {
                ModuleId = "T89_M1",
                KeywordName = "k1",
                Priority = 20,
                SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self },
                ExecuteHandler = _ => { log.Add("m1"); return true; }
            };
            var m2 = new StubModule
            {
                ModuleId = "T89_M2",
                KeywordName = "k2",
                Priority = 10,
                SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self, SpecialKeywordApplierKind.Target },
                ExecuteHandler = _ => { log.Add("m2"); return true; }
            };
            var m3 = new StubModule
            {
                ModuleId = "T89_M3",
                KeywordName = "k2",
                Priority = 10,
                SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Target },
                ExecuteHandler = _ => { log.Add("m3"); return true; }
            };
            var m5 = new StubModule
            {
                ModuleId = "T89_M5",
                KeywordName = "k5",
                Priority = 5,
                SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self },
                ExecuteHandler = _ => { log.Add("m5"); return false; }
            };
            var otherTiming = new StubModule
            {
                ModuleId = "T89_OTHER_TIMING",
                KeywordName = "k4",
                Priority = 1,
                SupportedTimings = new[] { CombatTriggerTiming.OnBattleStart },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self },
                ExecuteHandler = _ => { log.Add("other"); return true; }
            };

            var registry = new SpecialKeywordModuleRegistry();
            registry.Register(m1);
            registry.Register(m2);
            registry.Register(m3);
            registry.Register(m5);
            registry.Register(otherTiming);

            Assert.AreEqual(5, registry.Count);
            Assert.AreEqual(0, registry.GetModulesForTiming(CombatTriggerTiming.OnUltimateStart).Count);
            Assert.AreEqual(0, registry.GetModulesFor(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem).Count);

            CollectionAssert.AreEqual(
                new[] { "T89_M5", "T89_M2", "T89_M3", "T89_M1" },
                registry.GetModulesForTiming(CombatTriggerTiming.OnAfterDamaged).Select(m => m.ModuleId).ToArray(),
                "按时机索引应按 Priority 升序、同优先级按注册顺序稳定排序。");
            CollectionAssert.AreEqual(
                new[] { "T89_M5", "T89_M2", "T89_M1" },
                registry.GetModulesFor(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self).Select(m => m.ModuleId).ToArray());
            CollectionAssert.AreEqual(
                new[] { "T89_M2", "T89_M3" },
                registry.GetModulesFor(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Target).Select(m => m.ModuleId).ToArray());

            log.Clear();
            int executed = registry.Dispatch(
                CombatTriggerTiming.OnAfterDamaged,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged));
            Assert.AreEqual(3, executed, "Dispatch 返回实际生效数量：m5 返回 false 不计入，m2/m3/m1 共 3 个。");
            CollectionAssert.AreEqual(new[] { "m5", "m2", "m3", "m1" }, log);

            log.Clear();
            executed = registry.Dispatch(
                CombatTriggerTiming.OnAfterDamaged,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Self));
            Assert.AreEqual(2, executed);
            CollectionAssert.AreEqual(new[] { "m5", "m2", "m1" }, log, "上下文 ApplierKind=Self 时应自动收敛到 (Timing, Self) 索引桶。");

            log.Clear();
            executed = registry.Dispatch(
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Target));
            Assert.AreEqual(2, executed);
            CollectionAssert.AreEqual(new[] { "m2", "m3" }, log);

            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, (SpecialKeywordContext)null));
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Target, null));

            log.Clear();
            int keywordExecuted = registry.DispatchByKeyword(
                "k2",
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Target));
            Assert.AreEqual(2, keywordExecuted);
            CollectionAssert.AreEqual(new[] { "m2", "m3" }, log);
            log.Clear();
            Assert.AreEqual(0, registry.DispatchByKeyword(
                "missing_keyword",
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged)));
            Assert.AreEqual(0, log.Count);

            log.Clear();
            Assert.IsFalse(registry.TryDispatchModule(
                "T89_M1",
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Target)),
                "模块未声明 Target 施与者时 TryDispatchModule 应返回 false。");
            Assert.IsFalse(registry.TryDispatchModule(
                "T89_M1",
                new SpecialKeywordContext(CombatTriggerTiming.OnBattleStart, applierKind: SpecialKeywordApplierKind.Self)),
                "模块未声明 OnBattleStart 时机时 TryDispatchModule 应返回 false。");
            Assert.AreEqual(0, log.Count);

            Assert.IsTrue(registry.TryDispatchModule(
                "T89_M1",
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Self)));
            CollectionAssert.AreEqual(new[] { "m1" }, log);
            Assert.IsFalse(registry.TryDispatchModule("NO_SUCH_MODULE", new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged)));

            var canExecuteFalse = new StubModule
            {
                ModuleId = "T89_CAN_FALSE",
                KeywordName = "k6",
                Priority = 50,
                SupportedTimings = new[] { CombatTriggerTiming.OnAfterDamaged },
                SupportedAppliers = new[] { SpecialKeywordApplierKind.Self },
                CanExecuteHandler = _ => false,
                ExecuteHandler = _ => { log.Add("can_false"); return true; }
            };
            registry.Register(canExecuteFalse);
            log.Clear();
            int afterCanFalse = registry.Dispatch(
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Self,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged, applierKind: SpecialKeywordApplierKind.Self));
            Assert.AreEqual(2, afterCanFalse, "CanExecute=false 的模块不计入实际生效数量。");
            CollectionAssert.DoesNotContain("can_false", log);
            Assert.AreEqual(0, canExecuteFalse.ExecuteCallCount, "CanExecute=false 时不应调用 Execute。");

            Assert.IsTrue(registry.Unregister("T89_M2"));
            Assert.IsFalse(registry.Unregister("T89_M2"));
            Assert.IsFalse(registry.ContainsModule("T89_M2"));
            CollectionAssert.DoesNotContain(
                "T89_M2",
                registry.GetModulesForTiming(CombatTriggerTiming.OnAfterDamaged).Select(m => m.ModuleId).ToArray());
            CollectionAssert.DoesNotContain(
                "T89_M2",
                registry.GetModulesFor(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self)
                    .Select(m => m.ModuleId)
                    .ToArray());

            registry.Clear();
            Assert.AreEqual(0, registry.Count);
            Assert.AreEqual(0, registry.AllModules.Count);
            Assert.AreEqual(0, registry.GetModulesForTiming(CombatTriggerTiming.OnAfterDamaged).Count);
            Assert.AreEqual(0, registry.Dispatch(
                CombatTriggerTiming.OnAfterDamaged,
                new SpecialKeywordContext(CombatTriggerTiming.OnAfterDamaged)));
        }

        // ==================================================================
        // 2) 内置特殊词条模块独立分发
        // ==================================================================

        [Test]
        public void T89_SpacetimeRupture_AliveTarget_DispatchesToTarget_AndSkipsRowFallback()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
            CharacterBase target = CreateSimpleUnit("T89_RUP_ALIVE_TARGET", TeamSide.Enemy, slot: 1, hp: 1000);
            CharacterBase behind = CreateSimpleUnit("T89_RUP_BEHIND", TeamSide.Enemy, slot: 4, hp: 1000);
            var runtime = new CharacterPassiveRuntime();
            var events = new List<BattleCombatEvent>();
            bool rowNextCalled = false;

            SpecialKeywordContext context = CreateRuptureContext(
                actor: jiMie,
                target: target,
                runtime: runtime,
                applierKind: SpecialKeywordApplierKind.Target,
                allyTeam: new ICharacterBase[] { jiMie },
                enemyTeam: new ICharacterBase[] { target, behind },
                events: events,
                damageAmount: 200,
                isUltimate: true,
                isPierced: true,
                findRowNextEnemy: _ =>
                {
                    rowNextCalled = true;
                    return behind;
                });

            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(new SpacetimeRuptureSpecialKeywordModule());
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, context));
            Assert.IsFalse(rowNextCalled, "原目标存活时应直接命中目标，不得触发同排顺延查找。");
            Assert.AreEqual(800, target.CurrentHp, "【时空断裂】应对存活目标追加 100% 本次实际伤害。");
            Assert.AreEqual(1000, behind.CurrentHp, "同排后方敌方不应受伤。");
            Assert.AreEqual(1, events.Count);
            BattleCombatEvent ruptureEvent = events[0];
            Assert.AreEqual(CombatEventKind.Attack, ruptureEvent.EventKind);
            Assert.AreEqual("T89_RUP_ALIVE_TARGET", ruptureEvent.TargetId);
            Assert.AreEqual("寂灭_时空", ruptureEvent.AttackerId);
            Assert.AreEqual(200, ruptureEvent.RawAmount);
            Assert.AreEqual(200, ruptureEvent.FinalAmount);
            Assert.AreEqual(800, ruptureEvent.RemainingHp);
            Assert.AreEqual(1000, ruptureEvent.MaxHp);
            Assert.IsTrue(HasTag(ruptureEvent, CharacterPassiveRuntime.SpacetimeRuptureTag));
            Assert.AreEqual(CharacterPassiveRuntime.SpacetimeRuptureTag, ruptureEvent.DetailText);
            Assert.IsTrue(ruptureEvent.IsReactionSecondary);
            Assert.AreEqual(1, ruptureEvent.RoundIndex);
            Assert.AreEqual(2, ruptureEvent.TurnIndex);
        }

        [Test]
        public void T89_SpacetimeRupture_DeadTarget_FallsBackToRowNextEnemy_OrSkipsSafely()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(new SpacetimeRuptureSpecialKeywordModule());

            // 分支 1：原目标已阵亡，顺延同排后方首个存活敌方
            {
                CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
                CharacterBase deadTarget = CreateSimpleUnit("T89_RUP_DEAD_TARGET", TeamSide.Enemy, slot: 1, hp: 100);
                deadTarget.TakeDamage(100);
                CharacterBase behind = CreateSimpleUnit("T89_RUP_NEXT", TeamSide.Enemy, slot: 4, hp: 1000);
                Assert.IsFalse(deadTarget.IsAlive);

                var events = new List<BattleCombatEvent>();
                ICharacterBase requestedTarget = null;
                SpecialKeywordContext context = CreateRuptureContext(
                    actor: jiMie,
                    target: deadTarget,
                    runtime: new CharacterPassiveRuntime(),
                    applierKind: SpecialKeywordApplierKind.RowNextEnemy,
                    allyTeam: new ICharacterBase[] { jiMie },
                    enemyTeam: new ICharacterBase[] { deadTarget, behind },
                    events: events,
                    damageAmount: 150,
                    isUltimate: true,
                    isPierced: true,
                    findRowNextEnemy: t =>
                    {
                        requestedTarget = t;
                        return behind;
                    });

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.RowNextEnemy, context));
                Assert.AreSame(deadTarget, requestedTarget, "顺延查找应传入原目标以确定同排后方。");
                Assert.AreEqual(0, deadTarget.CurrentHp);
                Assert.AreEqual(850, behind.CurrentHp, "应命中同排后方首个存活敌方 150 点伤害。");
                Assert.AreEqual(1, events.Count);
                Assert.AreEqual("T89_RUP_NEXT", events[0].TargetId);
                Assert.AreEqual(150, events[0].RawAmount);
                Assert.AreEqual(150, events[0].FinalAmount);
                Assert.IsTrue(HasTag(events[0], CharacterPassiveRuntime.SpacetimeRuptureTag));
            }

            // 分支 2：原目标阵亡且同排后方无存活目标 -> 安全跳过，不产生事件/伤害
            {
                CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
                CharacterBase deadTarget = CreateSimpleUnit("T89_RUP_DEAD_NO_NEXT", TeamSide.Enemy, slot: 1, hp: 100);
                deadTarget.TakeDamage(100);
                CharacterBase unrelated = CreateSimpleUnit("T89_RUP_UNRELATED", TeamSide.Enemy, slot: 2, hp: 1000);
                var events = new List<BattleCombatEvent>();
                bool rowNextCalled = false;

                SpecialKeywordContext context = CreateRuptureContext(
                    actor: jiMie,
                    target: deadTarget,
                    runtime: new CharacterPassiveRuntime(),
                    applierKind: SpecialKeywordApplierKind.RowNextEnemy,
                    allyTeam: new ICharacterBase[] { jiMie },
                    enemyTeam: new ICharacterBase[] { deadTarget, unrelated },
                    events: events,
                    damageAmount: 150,
                    isUltimate: true,
                    isPierced: true,
                    findRowNextEnemy: _ =>
                    {
                        rowNextCalled = true;
                        return null;
                    });

                Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.RowNextEnemy, context));
                Assert.IsTrue(rowNextCalled, "原目标阵亡时仍应尝试查找同排后方存活目标。");
                Assert.AreEqual(0, events.Count, "无合法顺延目标时不应产生战斗事件。");
                Assert.AreEqual(1000, unrelated.CurrentHp, "不同横排的敌方不应被误伤。");
            }
        }

        [Test]
        public void T89_SpacetimeRupture_GuardsRejectNonPiercedNonUltimateZeroDamageAndNonHolder()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T89_RUP_GUARD_ENEMY", TeamSide.Enemy, slot: 1, hp: 1000);
            var registry = CreateSingleModuleRegistry(new SpacetimeRuptureSpecialKeywordModule());
            var runtime = new CharacterPassiveRuntime();

            SpecialKeywordContext nonPiercedContext = CreateRuptureContext(
                jiMie, enemy, runtime, SpecialKeywordApplierKind.Target,
                new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy },
                new List<BattleCombatEvent>(), damageAmount: 200, isUltimate: true, isPierced: false);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, nonPiercedContext));
            Assert.AreEqual(1000, enemy.CurrentHp, "未破击不应触发【时空断裂】。");

            SpecialKeywordContext nonUltimateContext = CreateRuptureContext(
                jiMie, enemy, runtime, SpecialKeywordApplierKind.Target,
                new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy },
                new List<BattleCombatEvent>(), damageAmount: 200, isUltimate: false, isPierced: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, nonUltimateContext));
            Assert.AreEqual(1000, enemy.CurrentHp, "非大招伤害不应触发【时空断裂】。");

            SpecialKeywordContext zeroDamageContext = CreateRuptureContext(
                jiMie, enemy, runtime, SpecialKeywordApplierKind.Target,
                new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy },
                new List<BattleCombatEvent>(), damageAmount: 0, isUltimate: true, isPierced: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, zeroDamageContext));
            Assert.AreEqual(1000, enemy.CurrentHp, "0 伤害不应触发【时空断裂】。");

            CharacterBase ordinary = CreateSimpleUnit("T89_RUP_ORDINARY", TeamSide.Player, slot: 2, hp: 1000, atk: 30);
            SpecialKeywordContext nonHolderContext = CreateRuptureContext(
                ordinary, enemy, runtime, SpecialKeywordApplierKind.Target,
                new ICharacterBase[] { ordinary }, new ICharacterBase[] { enemy },
                new List<BattleCombatEvent>(), damageAmount: 200, isUltimate: true, isPierced: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, nonHolderContext));
            Assert.AreEqual(1000, enemy.CurrentHp, "未持有【时空断裂】的角色不应触发后续伤害。");
        }

        [Test]
        public void T89_SpacetimeRupture_BridgesFocusRedirect_DefeatCallback_AndDeathReviveCallback()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(new SpacetimeRuptureSpecialKeywordModule());

            // 场景 A：原目标存活但被【集中】重定向到承伤单位，需遵守护盾吸收与【集中转移】标签
            {
                CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
                CharacterBase target = CreateSimpleUnit("T89_RUP_FOCUS_TARGET", TeamSide.Enemy, slot: 1, hp: 1000);
                CharacterBase focusTank = CreateSimpleUnit("T89_RUP_FOCUS_TANK", TeamSide.Enemy, slot: 2, hp: 500);
                focusTank.GainShield(50);
                var events = new List<BattleCombatEvent>();
                bool defeatedCallbackCalled = false;
                int reviveCallbackCalls = 0;

                SpecialKeywordContext context = CreateRuptureContext(
                    actor: jiMie,
                    target: target,
                    runtime: new CharacterPassiveRuntime(),
                    applierKind: SpecialKeywordApplierKind.Target,
                    allyTeam: new ICharacterBase[] { jiMie },
                    enemyTeam: new ICharacterBase[] { target, focusTank },
                    events: events,
                    damageAmount: 150,
                    isUltimate: true,
                    isPierced: true,
                    resolveFocusRedirect: _ => focusTank,
                    emitDeathReviveEvent: (unit, pct, restored, turn) => reviveCallbackCalls++,
                    handleUnitDefeated: (unit, side, attackerId, attackerSlot, turn, raw, final, tags, reaction, detail, secondary) =>
                    {
                        defeatedCallbackCalled = true;
                    });

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, context));
                Assert.AreEqual(1000, target.CurrentHp, "被重定向后原目标不应受伤。");
                Assert.AreEqual(50, events[0].ShieldAbsorbed);
                Assert.AreEqual(0, focusTank.CurrentShield, "护盾应先吸收 50 点伤害。");
                Assert.AreEqual(400, focusTank.CurrentHp, "剩余 100 点伤害应由承伤单位承受。");
                Assert.AreEqual(1, events.Count);
                Assert.AreEqual("T89_RUP_FOCUS_TANK", events[0].TargetId);
                Assert.IsTrue(HasTag(events[0], CharacterPassiveRuntime.SpacetimeRuptureTag));
                Assert.IsTrue(HasTag(events[0], "集中转移"));
                Assert.IsFalse(defeatedCallbackCalled);
                Assert.AreEqual(0, reviveCallbackCalls);
            }

            // 场景 B：后续伤害击败目标 -> 触发 HandleUnitDefeated 回调
            {
                CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
                CharacterBase fragile = CreateSimpleUnit("T89_RUP_FRAGILE", TeamSide.Enemy, slot: 1, hp: 100);
                var events = new List<BattleCombatEvent>();
                int defeatCalls = 0;
                ICharacterBase defeatedUnit = null;
                TeamSide defeatedAttackerSide = TeamSide.Enemy;
                string defeatedAttackerId = null;
                int defeatedFinal = -1;
                bool revivedCallbackCalled = false;

                SpecialKeywordContext context = CreateRuptureContext(
                    actor: jiMie,
                    target: fragile,
                    runtime: new CharacterPassiveRuntime(),
                    applierKind: SpecialKeywordApplierKind.Target,
                    allyTeam: new ICharacterBase[] { jiMie },
                    enemyTeam: new ICharacterBase[] { fragile },
                    events: events,
                    damageAmount: 200,
                    isUltimate: true,
                    isPierced: true,
                    emitDeathReviveEvent: (unit, pct, restored, turn) => revivedCallbackCalled = true,
                    handleUnitDefeated: (unit, side, attackerId, attackerSlot, turn, raw, final, tags, reaction, detail, secondary) =>
                    {
                        defeatCalls++;
                        defeatedUnit = unit;
                        defeatedAttackerSide = side;
                        defeatedAttackerId = attackerId;
                        defeatedFinal = final;
                    });

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, context));
                Assert.IsFalse(fragile.IsAlive, "100 血目标承受 200 后续伤害应阵亡。");
                Assert.AreEqual(1, defeatCalls);
                Assert.AreSame(fragile, defeatedUnit);
                Assert.AreEqual(TeamSide.Player, defeatedAttackerSide);
                Assert.AreEqual("寂灭_时空", defeatedAttackerId);
                Assert.AreEqual(100, defeatedFinal, "击败回调 finalAmount 应为实际扣除的生命值。");
                Assert.IsFalse(revivedCallbackCalled);
                Assert.AreEqual(1, events.Count);
            Assert.AreEqual(200, events[0].RawAmount, "事件原始伤害应为后续伤害输入值 200。");
            Assert.AreEqual(100, events[0].FinalAmount);
                Assert.AreEqual(0, events[0].RemainingHp);
            }

            // 场景 C：后续伤害触发【死亡复生】-> 发出复生事件标签并调用复生回调，不触发击败回调
            {
                CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
                CharacterBase revivable = CreateSimpleUnit("T89_RUP_REVIVE", TeamSide.Enemy, slot: 1, hp: 100);
                revivable.AddDeathRevive(50);
                var events = new List<BattleCombatEvent>();
                int reviveCalls = 0;
                int revivePercent = 0;
                int reviveRestored = 0;
                bool defeatedCallbackCalled = false;

                SpecialKeywordContext context = CreateRuptureContext(
                    actor: jiMie,
                    target: revivable,
                    runtime: new CharacterPassiveRuntime(),
                    applierKind: SpecialKeywordApplierKind.Target,
                    allyTeam: new ICharacterBase[] { jiMie },
                    enemyTeam: new ICharacterBase[] { revivable },
                    events: events,
                    damageAmount: 200,
                    isUltimate: true,
                    isPierced: true,
                    emitDeathReviveEvent: (unit, pct, restored, turn) =>
                    {
                        reviveCalls++;
                        revivePercent = pct;
                        reviveRestored = restored;
                    },
                    handleUnitDefeated: (unit, side, attackerId, attackerSlot, turn, raw, final, tags, reaction, detail, secondary) =>
                    {
                        defeatedCallbackCalled = true;
                    });

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateHit, SpecialKeywordApplierKind.Target, context));
                Assert.IsTrue(revivable.IsAlive, "持有【死亡复生-50】的单位不应直接阵亡。");
                Assert.AreEqual(50, revivable.CurrentHp, "100 MaxHp 的 50% 复生应恢复至 50 血。");
                Assert.AreEqual(1, reviveCalls);
                Assert.AreEqual(50, revivePercent);
                Assert.AreEqual(50, reviveRestored);
                Assert.IsFalse(defeatedCallbackCalled);
                Assert.AreEqual(1, events.Count);
                Assert.IsTrue(HasTag(events[0], "死亡复生-50"));
                Assert.AreEqual(50, events[0].RemainingHp);
            }
        }

        [Test]
        public void T89_SpacetimeFlow_DispatchesToSelf_AllAliveHoldersGainOnePointInSlotOrder()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            CharacterBase holderS1 = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1, instanceIdOverride: "T89_FLOW_S1");
            CharacterBase holderS4 = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 4, instanceIdOverride: "T89_FLOW_S4");
            CharacterBase victim = CreateSimpleUnit("T89_FLOW_VICTIM", TeamSide.Player, slot: 7, hp: 500);
            CharacterBase enemy = CreateSimpleUnit("T89_FLOW_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000);

            var runtime = new CharacterPassiveRuntime();
            runtime.InitializeForBattle(
                new ICharacterBase[] { holderS4, victim, holderS1 },
                new ICharacterBase[] { enemy });

            Assert.IsTrue(runtime.IsSpacetimeFlowActive(holderS1));
            Assert.IsTrue(runtime.IsSpacetimeFlowActive(holderS4));
            Assert.IsFalse(runtime.IsSpacetimeFlowActive(victim));

            var registry = CreateSingleModuleRegistry(new SpacetimeFlowSpecialKeywordModule());
            var allyTeam = new ICharacterBase[] { holderS4, victim, holderS1 };
            var enemyTeam = new ICharacterBase[] { enemy };
            var events = new List<BattleCombatEvent>();
            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.Self,
                roundIndex: 1,
                turnIndex: 3,
                firstMover: TeamSide.Player,
                actor: victim,
                target: victim,
                allyTeam: allyTeam,
                enemyTeam: enemyTeam,
                playerUnits: allyTeam,
                enemyUnits: enemyTeam,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);

            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, context));
            Assert.AreEqual(1, holderS1.CurrentUltimatePoints, "槽位 1 持有者应获得 1 点大招点数。");
            Assert.AreEqual(1, holderS4.CurrentUltimatePoints, "槽位 4 持有者应获得 1 点大招点数。");
            Assert.AreEqual(0, victim.CurrentUltimatePoints, "非【时空流转】持有者不应获得点数。");
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual("T89_FLOW_S1", events[0].AttackerId, "【时空流转】结算应按槽位升序逐个施放。");
            Assert.AreEqual("T89_FLOW_S4", events[1].AttackerId);
            for (int i = 0; i < events.Count; i++)
            {
                Assert.AreEqual(CombatEventKind.BuffTriggered, events[i].EventKind);
                Assert.AreEqual(events[i].AttackerId, events[i].TargetId);
                Assert.AreEqual(1, events[i].RawAmount);
                Assert.AreEqual(1, events[i].FinalAmount);
                Assert.IsTrue(HasTag(events[i], "时空流转"));
                Assert.IsTrue(HasTag(events[i], "点数获取-1"));
                Assert.AreEqual(1, events[i].RoundIndex);
                Assert.AreEqual(3, events[i].TurnIndex);
            }

            // 阵亡持有者跳过，其余存活持有者继续生效
            holderS1.TakeDamage(holderS1.MaxHp);
            Assert.IsFalse(holderS1.IsAlive);
            events.Clear();
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, context));
            Assert.AreEqual(1, holderS1.CurrentUltimatePoints, "阵亡持有者不应再获得点数。");
            Assert.AreEqual(2, holderS4.CurrentUltimatePoints);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual("T89_FLOW_S4", events[0].AttackerId);

            // 战斗结束后不应再触发
            events.Clear();
            var endedContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: victim,
                target: victim,
                allyTeam: allyTeam,
                enemyTeam: enemyTeam,
                playerUnits: allyTeam,
                enemyUnits: enemyTeam,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: false);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, endedContext));
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(2, holderS4.CurrentUltimatePoints);
        }

        [Test]
        public void T89_SpacetimeTrace_DispatchesOnUltimateStart_GrantsBattleSurgePerConsumedPoint()
        {
            CharacterDefinition jiMieDef = GetDefinition("寂灭_时空");
            CharacterBase jiMie = CreateUnitFromDefinition(jiMieDef, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T89_TRACE_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000);
            var runtime = new CharacterPassiveRuntime();
            runtime.InitializeForBattle(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            Assert.IsTrue(runtime.IsSpacetimeTraceActive(jiMie));

            var registry = CreateSingleModuleRegistry(new SpacetimeTraceSpecialKeywordModule());
            var events = new List<BattleCombatEvent>();
            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUltimateStart,
                applierKind: SpecialKeywordApplierKind.Self,
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                actor: jiMie,
                allyTeam: new ICharacterBase[] { jiMie },
                enemyTeam: new ICharacterBase[] { enemy },
                playerUnits: new ICharacterBase[] { jiMie },
                enemyUnits: new ICharacterBase[] { enemy },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                consumedPoints: 3,
                isUltimate: true,
                isBattleOngoing: true);

            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUltimateStart, SpecialKeywordApplierKind.Self, context));
            Assert.AreEqual(1.5, jiMie.BattleSurgeBonusRate, 1e-9, "消耗 3 点应获得 3 × 50% = 150% 战役激增。");
            Assert.AreEqual(1, events.Count);
            BattleCombatEvent traceEvent = events[0];
            Assert.AreEqual(CombatEventKind.BuffTriggered, traceEvent.EventKind);
            Assert.AreEqual("寂灭_时空", traceEvent.AttackerId);
            Assert.AreEqual("寂灭_时空", traceEvent.TargetId);
            Assert.AreEqual(150, traceEvent.RawAmount);
            Assert.AreEqual(150, traceEvent.FinalAmount);
            Assert.IsTrue(HasTag(traceEvent, "时空追溯"));
            Assert.IsTrue(HasTag(traceEvent, "战役激增-150"));
            StringAssert.Contains("消耗3点", traceEvent.DetailText);

            var zeroPointContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUltimateStart,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: jiMie,
                allyTeam: new ICharacterBase[] { jiMie },
                enemyTeam: new ICharacterBase[] { enemy },
                playerUnits: new ICharacterBase[] { jiMie },
                enemyUnits: new ICharacterBase[] { enemy },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                consumedPoints: 0,
                isUltimate: true,
                isBattleOngoing: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateStart, SpecialKeywordApplierKind.Self, zeroPointContext));
            Assert.AreEqual(1, events.Count, "消耗 0 点不应触发【时空追溯】。");
            Assert.AreEqual(1.5, jiMie.BattleSurgeBonusRate, 1e-9);

            CharacterBase ordinary = CreateSimpleUnit("T89_TRACE_ORDINARY", TeamSide.Player, slot: 2, hp: 1000, atk: 10);
            var nonHolderContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUltimateStart,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: ordinary,
                allyTeam: new ICharacterBase[] { ordinary },
                enemyTeam: new ICharacterBase[] { enemy },
                playerUnits: new ICharacterBase[] { ordinary },
                enemyUnits: new ICharacterBase[] { enemy },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                consumedPoints: 2,
                isUltimate: true,
                isBattleOngoing: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnUltimateStart, SpecialKeywordApplierKind.Self, nonHolderContext));
            Assert.AreEqual(0.0, ordinary.BattleSurgeBonusRate, 1e-9, "未持有【时空追溯】的单位不应获得战役激增。");
        }

        [Test]
        public void T89_GoldenShieldGlow_DispatchesBattleStartScanFullRoundShieldAndDefeatShield()
        {
            CharacterDefinition panYanDef = GetDefinition("星灵_磐岩黄金");
            CharacterBase front = CreateUnitFromDefinition(panYanDef, TeamSide.Player, slot: 1, instanceIdOverride: "T89_PANYAN_FRONT");
            CharacterBase mid = CreateUnitFromDefinition(panYanDef, TeamSide.Player, slot: 4, instanceIdOverride: "T89_PANYAN_MID");
            CharacterBase ally = CreateSimpleUnit("T89_GOLD_ALLY", TeamSide.Player, slot: 2, hp: 500);
            var runtime = new CharacterPassiveRuntime();
            var registry = CreateSingleModuleRegistry(new GoldenShieldGlowSpecialKeywordModule());
            var events = new List<BattleCombatEvent>();
            var team = new ICharacterBase[] { front, mid, ally };

            var battleStartContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBattleStart,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: 0,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                allyTeam: team,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.AllyTeam, battleStartContext));
            Assert.IsTrue(runtime.IsGoldenShieldGlowActive(front), "前排（Col==0）的【磐岩·黄金】应激活【金盾鎏辉】。");
            Assert.IsTrue(runtime.HasAnyActiveGoldenShieldGlow);
            Assert.IsFalse(runtime.IsGoldenShieldGlowActive(mid), "中排（Col==1）的【磐岩·黄金】不应激活【金盾鎏辉】。");
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.AllyTeam, battleStartContext), "重复开战扫描不应重复激活。");

            // 第 1 个完整大回合开始：己方存活全体获得【灵盾-20】
            events.Clear();
            var roundOneContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnFullRoundStart,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: 1,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                allyTeam: team,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnFullRoundStart, SpecialKeywordApplierKind.AllyTeam, roundOneContext));
            Assert.AreEqual(39, front.CurrentShield, "196 MaxHp × 20% = 39.2，四舍五入为 39。");
            Assert.AreEqual(39, mid.CurrentShield, "非激活者仍是己方存活成员，应同样获得【灵盾-20】。");
            Assert.AreEqual(100, ally.CurrentShield, "500 MaxHp × 20% = 100。");
            Assert.AreEqual(3, events.Count, "已激活单位（前排）应为己方 3 名存活成员各发出 1 条灵盾事件。");
            Assert.AreEqual("T89_PANYAN_FRONT", events[0].TargetId, "存活成员按槽位升序结算。");
            Assert.AreEqual("T89_GOLD_ALLY", events[1].TargetId);
            Assert.AreEqual("T89_PANYAN_MID", events[2].TargetId);
            Assert.AreEqual(39, events[0].RawAmount);
            Assert.AreEqual(39, events[0].FinalAmount);
            Assert.AreEqual(100, events[1].RawAmount);
            Assert.AreEqual(100, events[1].FinalAmount);

            // 第 2 个完整大回合不再触发
            events.Clear();
            var roundTwoContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnFullRoundStart,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: 2,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                allyTeam: team,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnFullRoundStart, SpecialKeywordApplierKind.AllyTeam, roundTwoContext));
            Assert.AreEqual(39, front.CurrentShield);
            Assert.AreEqual(39, mid.CurrentShield);
            Assert.AreEqual(100, ally.CurrentShield);

            // 已激活单位阵亡：为己方其余存活全体再施加【灵盾-20】
            front.TakeDamage(9999);
            Assert.IsFalse(front.IsAlive);
            events.Clear();
            var defeatedContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUnitDefeated,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: 1,
                turnIndex: 4,
                firstMover: TeamSide.Player,
                actor: front,
                allyTeam: team,
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnUnitDefeated, SpecialKeywordApplierKind.AllyTeam, defeatedContext));
            Assert.AreEqual(0, front.CurrentShield, "阵亡会清零护盾，且已阵亡单位不应再获得新护盾。");
            Assert.AreEqual(78, mid.CurrentShield, "中排存活友方应再获 39 点灵盾（39 -> 78）。");
            Assert.AreEqual(200, ally.CurrentShield, "500 血存活友方应再获 100 点灵盾（100 -> 200）。");
            Assert.AreEqual(2, events.Count, "阵亡触发应为己方 2 名存活成员各发出 1 条灵盾事件。");
            Assert.AreEqual("T89_GOLD_ALLY", events[0].TargetId, "存活友方按槽位升序结算：槽位 2 先于槽位 4。");
            Assert.AreEqual("T89_PANYAN_MID", events[1].TargetId);
            foreach (BattleCombatEvent ev in events)
            {
                Assert.AreEqual(CombatEventKind.BuffTriggered, ev.EventKind);
                Assert.IsTrue(HasTag(ev, CharacterPassiveRuntime.GoldenShieldGlowTag));
                Assert.IsTrue(HasTag(ev, "灵盾-20"));
            }
        }

        [Test]
        public void T89_BossTrait_OnBattleStart_DispatchesOnce_AndIgnoresNonBoss()
        {
            CharacterBase boss = CreateSimpleUnit("T89_BOSS_TRAIT", TeamSide.Enemy, slot: 1, hp: 500, atk: 40, spd: 20);
            boss.SetBossTrait(true);
            var runtime = new CharacterPassiveRuntime();
            var registry = CreateSingleModuleRegistry(new BossTraitSpecialKeywordModule());
            var events = new List<BattleCombatEvent>();

            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBattleStart,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: 0,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                actor: boss,
                allyTeam: new ICharacterBase[] { boss },
                enemyTeam: Array.Empty<ICharacterBase>(),
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);

            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.BossSystem, context));
            Assert.AreEqual(0.15, boss.DamageUpRate, 1e-9, "【boss特性】开战应施加【伤害提升-15】。");
            Assert.AreEqual(1, boss.BonusMultiHitCount, "【boss特性】开战应施加【连击-1】。");
            Assert.AreEqual(1, boss.BonusAoeExtraCount, "【boss特性】开战应施加【群攻-1】。");
            Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "boss特性") && HasTag(e, "连击-1")
                && e.RawAmount == 1 && e.FinalAmount == 1
                && e.AttackerId == "T89_BOSS_TRAIT" && e.TargetId == "T89_BOSS_TRAIT"));
            Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "boss特性") && HasTag(e, "群攻-1")
                && e.RawAmount == 1 && e.FinalAmount == 1));
            Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "伤害提升-15") && e.TargetId == "T89_BOSS_TRAIT"));

            int eventsAfterFirst = events.Count;
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.BossSystem, context));
            Assert.AreEqual(0.15, boss.DamageUpRate, 1e-9, "重复开战分发不应叠加【伤害提升-15】。");
            Assert.AreEqual(1, boss.BonusMultiHitCount);
            Assert.AreEqual(1, boss.BonusAoeExtraCount);
            Assert.AreEqual(eventsAfterFirst, events.Count);

            CharacterBase ordinary = CreateSimpleUnit("T89_NOT_BOSS", TeamSide.Enemy, slot: 2, hp: 500, atk: 10);
            var ordinaryContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBattleStart,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                actor: ordinary,
                allyTeam: new ICharacterBase[] { ordinary },
                enemyTeam: Array.Empty<ICharacterBase>(),
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.BossSystem, ordinaryContext));
            Assert.AreEqual(0.0, ordinary.DamageUpRate, 1e-9);
            Assert.AreEqual(0, ordinary.BonusMultiHitCount);
            Assert.AreEqual(0, ordinary.BonusAoeExtraCount);
        }

        [Test]
        public void T89_BossTrait_Overmind_OnBattleStartAndPhaseTransitions_ViaBossSystemDispatch()
        {
            CharacterBase boss = CreateSimpleUnit("BOSS_九重齿轮主脑", TeamSide.Enemy, slot: 5, hp: 600, atk: 34, def: 12, spd: 15);
            boss.SetBossTrait(true);
            CharacterBase player = CreateSimpleUnit("T89_BOSS_PLAYER", TeamSide.Player, slot: 1, hp: 5000, atk: 10, spd: 1);
            var runtime = new CharacterPassiveRuntime();
            var registry = CreateSingleModuleRegistry(new BossTraitSpecialKeywordModule());
            var events = new List<BattleCombatEvent>();

            var battleStartContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBattleStart,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: 0,
                turnIndex: 0,
                firstMover: TeamSide.Player,
                actor: boss,
                allyTeam: new ICharacterBase[] { boss },
                enemyTeam: new ICharacterBase[] { player },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isBattleOngoing: true);

            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.BossSystem, battleStartContext));
            Assert.AreEqual(1, runtime.GetOvermindBossPhase(boss), "开战应登记【九重齿轮主脑】阶段一。");
            Assert.AreEqual(2, boss.DeathReviveStacks, "阶段一应初始化 2 层【死亡复生-50】。");
            Assert.AreEqual(FocusMode.All, boss.FocusMode, "阶段一应施加【集中-全体】。");
            Assert.IsTrue(boss.HasBossTrait);
            Assert.AreEqual(0.15, boss.DamageUpRate, 1e-9);
            Assert.AreEqual(1, boss.BonusMultiHitCount);
            Assert.AreEqual(1, boss.BonusAoeExtraCount);
            Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "集中-全体")));

            BattleCombatEvent p2Event = null;
            BattleCombatEvent p3Event = null;
            BattleCombatEvent p3DamageEvent = null;

            events.Clear();
            var p1AfterDamageContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                actor: boss,
                target: player,
                attacker: boss,
                allyTeam: new ICharacterBase[] { boss },
                enemyTeam: new ICharacterBase[] { player },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                damageAmount: 50,
                isDeathRevived: false,
                isBattleOngoing: true);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p1AfterDamageContext), "阶段一造成伤害后不应触发阶段三被动。");
            Assert.AreEqual(1, runtime.GetOvermindBossPhase(boss));

            events.Clear();
            var p1ReviveContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                actor: boss,
                target: boss,
                allyTeam: new ICharacterBase[] { boss },
                enemyTeam: new ICharacterBase[] { player },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isDeathRevived: true,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p1ReviveContext));
            Assert.AreEqual(2, runtime.GetOvermindBossPhase(boss), "第 1 次【死亡复生】应切换至阶段二。");
            Assert.AreEqual(FocusMode.None, boss.FocusMode, "阶段二应清除【集中-全体】。");
            Assert.AreEqual(1.0, boss.BattleSurgeBonusRate, 1e-9, "阶段二应获得【战役激增-100】。");
            p2Event = events.FirstOrDefault(e => e.EventKind == CombatEventKind.BossPhaseChanged);
            Assert.IsNotNull(p2Event);
            Assert.AreEqual(2, p2Event.FinalAmount);
            Assert.AreEqual(100, p2Event.RawAmount);
            Assert.IsTrue(HasTag(p2Event, "阶段二"));
            Assert.IsTrue(HasTag(p2Event, "战役激增-100"));

            events.Clear();
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p1AfterDamageContext), "阶段二造成伤害后不应触发阶段三被动。");
            Assert.AreEqual(2, runtime.GetOvermindBossPhase(boss));

            events.Clear();
            var p2ReviveContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: 2,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                actor: boss,
                target: boss,
                allyTeam: new ICharacterBase[] { boss },
                enemyTeam: new ICharacterBase[] { player },
                eventEmitter: events.Add,
                passiveRuntime: runtime,
                isDeathRevived: true,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p2ReviveContext));
            Assert.AreEqual(3, runtime.GetOvermindBossPhase(boss), "第 2 次【死亡复生】应切换至阶段三。");
            p3Event = events.FirstOrDefault(e => e.EventKind == CombatEventKind.BossPhaseChanged);
            Assert.IsNotNull(p3Event);
            Assert.AreEqual(3, p3Event.FinalAmount);
            Assert.IsTrue(HasTag(p3Event, "阶段三"));

            double damageUpBeforeP3 = boss.DamageUpRate;
            double surgeBeforeP3 = boss.BattleSurgeBonusRate;
            events.Clear();
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p1AfterDamageContext));
            Assert.AreEqual(3, runtime.GetOvermindBossPhase(boss), "阶段三不应再推进阶段。");
            Assert.AreEqual(damageUpBeforeP3 + 0.15, boss.DamageUpRate, 1e-9, "阶段三每次造成伤害后应叠加【伤害提升-15】。");
            Assert.AreEqual(surgeBeforeP3 + 0.5, boss.BattleSurgeBonusRate, 1e-9, "阶段三每次造成伤害后应叠加【战役激增-50】。");
            p3DamageEvent = events.FirstOrDefault(e => e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "阶段三") && HasTag(e, "战役激增-50"));
            Assert.IsNotNull(p3DamageEvent);
            Assert.AreEqual(50, p3DamageEvent.RawAmount);
            Assert.AreEqual(50, p3DamageEvent.FinalAmount);

            events.Clear();
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.BossSystem, p2ReviveContext), "阶段三再次【死亡复生】不应再推进阶段。");
            Assert.AreEqual(3, runtime.GetOvermindBossPhase(boss));
            Assert.AreEqual(0, events.Count(e => e.EventKind == CombatEventKind.BossPhaseChanged));
        }

        [Test]
        public void T89_VoidFuseModule_OnBattleStart_Tier4Bridge_MatchesHookBusBehavior()
        {
            var module = new VoidFuseSpecialKeywordModule();
            Assert.IsFalse(module.CanExecute(null));
            Assert.IsFalse(
                module.CanExecute(new SpecialKeywordContext(CombatTriggerTiming.OnBattleStart, applierKind: SpecialKeywordApplierKind.Self)),
                "缺少 VoidFuseRuntime 时不应执行【融合】桥接。");

            // T87/T88 既有钩子总线路径作为基准
            CharacterBase allyA = CreateSimpleUnit("T89_FUSE_ALLY_A", TeamSide.Player, slot: 1, hp: 1000, atk: 100);
            CharacterBase enemyA = CreateSimpleUnit("T89_FUSE_ENEMY_A", TeamSide.Enemy, slot: 1, hp: 1000, atk: 50);
            var eventsA = new List<BattleCombatEvent>();
            CombatEffectHookBus busA;
            IReadOnlyList<string> hookIdsA;
            VoidFuseRuntime runtimeA = CreateVoidFuseRuntimeWithHooks(ResonanceTierThreshold.Tier4, out busA, out hookIdsA);
            Assert.AreEqual(1, hookIdsA.Count);
            CollectionAssert.Contains(hookIdsA.ToArray(), "void_fuse:resonance:void_tier_4:battle_start");
            CombatEffectContext effectContextA = CreateEffectContext(
                CombatTriggerTiming.OnBattleStart, 0, allyA, allyA,
                new ICharacterBase[] { allyA }, new ICharacterBase[] { enemyA }, eventsA.Add);
            Assert.IsTrue(runtimeA.ApplyTrackedVoidDebuff(allyA, "test_void_cost", "effect_1", "【攻击降低-20】", null, effectContextA));
            Assert.AreEqual(80, allyA.Attack);
            Assert.AreEqual(1, runtimeA.GetTrackedDebuffs(allyA.InstanceId).Count);

            busA.Dispatch(CombatTriggerTiming.OnBattleStart, effectContextA);
            Assert.AreEqual(1, runtimeA.FuseRecords.Count, "T87/T88 钩子总线开战应触发 1 次【融合】。");
            VoidFuseRecord hookRecord = runtimeA.FuseRecords[0];
            Assert.AreEqual("void_tier_4", hookRecord.SourceTag);
            Assert.AreEqual("攻击降低", hookRecord.SourceDebuffKeyword);
            Assert.AreEqual(20, hookRecord.SourceDebuffValue);
            Assert.AreEqual("攻击提升", hookRecord.InvertedBuffKeyword);
            Assert.AreEqual(20, hookRecord.InvertedBuffValue);
            Assert.AreEqual(100, hookRecord.InvertRatioPercent);
            Assert.IsFalse(hookRecord.IsFallbackMapping);
            Assert.IsFalse(hookRecord.ReflectedToEnemies);
            Assert.AreEqual(120, allyA.Attack, "先移除攻击降低-20，再施加攻击提升-20：100 -> 80 -> 100 -> 120。");
            Assert.AreEqual(0, runtimeA.GetTrackedDebuffs(allyA.InstanceId).Count);

            // 模块桥接路径应与钩子总线路径行为等价
            CharacterBase allyB = CreateSimpleUnit("T89_FUSE_ALLY_B", TeamSide.Player, slot: 1, hp: 1000, atk: 100);
            CharacterBase enemyB = CreateSimpleUnit("T89_FUSE_ENEMY_B", TeamSide.Enemy, slot: 1, hp: 1000, atk: 50);
            var eventsB = new List<BattleCombatEvent>();
            CombatEffectHookBus busB;
            IReadOnlyList<string> hookIdsB;
            VoidFuseRuntime runtimeB = CreateVoidFuseRuntimeWithHooks(ResonanceTierThreshold.Tier4, out busB, out hookIdsB);
            CombatEffectContext effectContextB = CreateEffectContext(
                CombatTriggerTiming.OnBattleStart, 0, allyB, allyB,
                new ICharacterBase[] { allyB }, new ICharacterBase[] { enemyB }, eventsB.Add);
            Assert.IsTrue(runtimeB.ApplyTrackedVoidDebuff(allyB, "test_void_cost", "effect_1", "【攻击降低-20】", null, effectContextB));
            Assert.AreEqual(80, allyB.Attack);
            int hookCountBeforeModuleDispatch = busB.RegisteredHookCount;

            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(module);
            SpecialKeywordContext moduleContext = CreateVoidFuseContext(
                CombatTriggerTiming.OnBattleStart,
                SpecialKeywordApplierKind.Self,
                0,
                allyB,
                allyB,
                new ICharacterBase[] { allyB },
                new ICharacterBase[] { enemyB },
                effectContextB,
                runtimeB,
                eventsB.Add);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnBattleStart, SpecialKeywordApplierKind.Self, moduleContext));
                Assert.AreEqual(1, runtimeB.FuseRecords.Count, "模块桥接应调用 ExecuteForSpecialModule 并产生 1 条【融合】记录。");
                VoidFuseRecord moduleRecord = runtimeB.FuseRecords[0];
                Assert.AreEqual(hookRecord.RoundIndex, moduleRecord.RoundIndex);
                Assert.AreEqual(hookRecord.SourceTag, moduleRecord.SourceTag);
                Assert.AreEqual(allyB.InstanceId, moduleRecord.TargetUnitId);
                Assert.AreEqual(hookRecord.SourceDebuffKeyword, moduleRecord.SourceDebuffKeyword);
                Assert.AreEqual(hookRecord.SourceDebuffValue, moduleRecord.SourceDebuffValue);
                Assert.AreEqual(hookRecord.InvertedBuffKeyword, moduleRecord.InvertedBuffKeyword);
                Assert.AreEqual(hookRecord.InvertedBuffValue, moduleRecord.InvertedBuffValue);
                Assert.AreEqual(hookRecord.InvertRatioPercent, moduleRecord.InvertRatioPercent);
                Assert.AreEqual(hookRecord.IsFallbackMapping, moduleRecord.IsFallbackMapping);
                Assert.AreEqual(hookRecord.ReflectedToEnemies, moduleRecord.ReflectedToEnemies);
                Assert.AreEqual(hookRecord.ReflectedEnemyCount, moduleRecord.ReflectedEnemyCount);
            Assert.AreEqual(120, allyB.Attack);
            Assert.AreEqual(0, runtimeB.GetTrackedDebuffs(allyB.InstanceId).Count);
            Assert.AreEqual(hookCountBeforeModuleDispatch, busB.RegisteredHookCount, "模块分发不应破坏既有 T87/T88 钩子总线注册状态。");
            Assert.IsTrue(eventsB.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "融合") && HasTag(e, "void_tier_4") && HasTag(e, "攻击提升")));

            runtimeB.UnregisterAll(busB);
            Assert.AreEqual(0, busB.RegisteredHookCount, "既有钩子总线仍可按原路径正常注销。");
        }

        [Test]
        public void T89_VoidFuseModule_OnFullRoundStart_Tier8Bridge_FusesReflects_AndSurgeFallback()
        {
            var module = new VoidFuseSpecialKeywordModule();
            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(module);

            // 场景 A：回合开始有虚无负面 -> 逆转并反噬随机敌方
            {
                CharacterBase ally = CreateSimpleUnit("T89_FUSE_T8_ALLY", TeamSide.Player, slot: 1, hp: 1000, atk: 100);
                CharacterBase enemy = CreateSimpleUnit("T89_FUSE_T8_ENEMY", TeamSide.Enemy, slot: 1, hp: 1000, atk: 50);
                var events = new List<BattleCombatEvent>();
                CombatEffectHookBus bus;
                IReadOnlyList<string> hookIds;
                VoidFuseRuntime runtime = CreateVoidFuseRuntimeWithHooks(ResonanceTierThreshold.Tier8, out bus, out hookIds);
                Assert.AreEqual(2, hookIds.Count, "Tier8 应同时注册 Tier4 开战与 Tier8 回合开始钩子。");
                CombatEffectContext battleStartContext = CreateEffectContext(
                    CombatTriggerTiming.OnBattleStart, 0, ally, ally,
                    new ICharacterBase[] { ally }, new ICharacterBase[] { enemy }, events.Add);
                Assert.IsTrue(runtime.ApplyTrackedVoidDebuff(ally, "test_void_cost", "effect_1", "【攻击降低-10】", null, battleStartContext));
                Assert.AreEqual(90, ally.Attack);

                CombatEffectContext roundContext = CreateEffectContext(
                    CombatTriggerTiming.OnFullRoundStart, 1, ally, ally,
                    new ICharacterBase[] { ally }, new ICharacterBase[] { enemy }, events.Add);
                SpecialKeywordContext moduleContext = CreateVoidFuseContext(
                    CombatTriggerTiming.OnFullRoundStart,
                    SpecialKeywordApplierKind.Self,
                    1,
                    ally,
                    ally,
                    new ICharacterBase[] { ally },
                    new ICharacterBase[] { enemy },
                    roundContext,
                    runtime,
                    events.Add);

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnFullRoundStart, SpecialKeywordApplierKind.Self, moduleContext));
                Assert.AreEqual(1, runtime.FuseRecords.Count);
                VoidFuseRecord record = runtime.FuseRecords[0];
                Assert.AreEqual("void_tier_8", record.SourceTag);
                Assert.AreEqual(1, record.RoundIndex);
                Assert.AreEqual("攻击降低", record.SourceDebuffKeyword);
                Assert.AreEqual(10, record.SourceDebuffValue);
                Assert.AreEqual("攻击提升", record.InvertedBuffKeyword);
                Assert.AreEqual(10, record.InvertedBuffValue);
                Assert.AreEqual(100, record.InvertRatioPercent);
                Assert.IsTrue(record.ReflectedToEnemies, "Tier8【虚空反噬】应将原负面反噬给随机敌方。");
                Assert.AreEqual(1, record.ReflectedEnemyCount);
                Assert.AreEqual(110, ally.Attack, "己方 100 -> 移除攻击降低-10 回到 100 -> 攻击提升-10 达到 110。");
                Assert.AreEqual(40, enemy.Attack, "敌方 50 受到反噬【攻击降低-10】降至 40。");
                Assert.AreEqual(0, runtime.GetTrackedDebuffs(ally.InstanceId).Count);
                Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                    && HasTag(e, "融合") && HasTag(e, "void_tier_8")));
            }

            // 场景 B：无可逆转负面 -> 全队获得【战役激增-15】
            {
                CharacterBase ally = CreateSimpleUnit("T89_FUSE_T8_EMPTY_ALLY", TeamSide.Player, slot: 1, hp: 1000, atk: 100);
                CharacterBase enemy = CreateSimpleUnit("T89_FUSE_T8_EMPTY_ENEMY", TeamSide.Enemy, slot: 1, hp: 1000, atk: 50);
                var events = new List<BattleCombatEvent>();
                CombatEffectHookBus bus;
                IReadOnlyList<string> hookIds;
                VoidFuseRuntime runtime = CreateVoidFuseRuntimeWithHooks(ResonanceTierThreshold.Tier8, out bus, out hookIds);
                CombatEffectContext roundContext = CreateEffectContext(
                    CombatTriggerTiming.OnFullRoundStart, 1, ally, ally,
                    new ICharacterBase[] { ally }, new ICharacterBase[] { enemy }, events.Add);
                SpecialKeywordContext moduleContext = CreateVoidFuseContext(
                    CombatTriggerTiming.OnFullRoundStart,
                    SpecialKeywordApplierKind.Self,
                    1,
                    ally,
                    ally,
                    new ICharacterBase[] { ally },
                    new ICharacterBase[] { enemy },
                    roundContext,
                    runtime,
                    events.Add);

                Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnFullRoundStart, SpecialKeywordApplierKind.Self, moduleContext));
                Assert.AreEqual(0, runtime.FuseRecords.Count);
                Assert.AreEqual(0.15, ally.BattleSurgeBonusRate, 1e-9, "无负面可逆转时全队应获得【战役激增-15】。");
                Assert.AreEqual(100, ally.Attack);
                Assert.AreEqual(50, enemy.Attack);
                Assert.IsTrue(events.Any(e => e.EventKind == CombatEventKind.BuffTriggered
                    && HasTag(e, "融合") && HasTag(e, "void_tier_8") && HasTag(e, "战役激增")));
            }
        }

        [Test]
        public void T89_VoidFuseModule_OnAfterDamaged_Tier4Bridge_GrantsSpiritShieldOncePerRound()
        {
            CharacterBase ally = CreateSimpleUnit("T89_FUSE_T4_DAMAGED_ALLY", TeamSide.Player, slot: 1, hp: 1000, atk: 100);
            CharacterBase allyWithoutDebuff = CreateSimpleUnit("T89_FUSE_T4_CLEAN_ALLY", TeamSide.Player, slot: 2, hp: 1000, atk: 100);
            CharacterBase enemy = CreateSimpleUnit("T89_FUSE_T4_ENEMY", TeamSide.Enemy, slot: 1, hp: 1000, atk: 50);
            var events = new List<BattleCombatEvent>();
            CombatEffectHookBus bus;
            IReadOnlyList<string> hookIds;
            VoidFuseRuntime runtime = CreateVoidFuseRuntimeWithHooks(ResonanceTierThreshold.Tier4, out bus, out hookIds);

            CombatEffectContext battleStartContext = CreateEffectContext(
                CombatTriggerTiming.OnBattleStart, 0, ally, ally,
                new ICharacterBase[] { ally, allyWithoutDebuff }, new ICharacterBase[] { enemy }, events.Add);
            Assert.IsTrue(runtime.ApplyTrackedVoidDebuff(ally, "test_void_cost", "effect_1", "【攻击降低-20】", null, battleStartContext));
            Assert.AreEqual(150, ally.CurrentShield, "追踪到虚无负面时 Tier4 立即触发【灵盾-15】= 150。");

            var registry = CreateSingleModuleRegistry(new VoidFuseSpecialKeywordModule());
            CombatEffectContext roundOneContext = CreateEffectContext(
                CombatTriggerTiming.OnAfterDamaged, 1, ally, ally,
                new ICharacterBase[] { ally, allyWithoutDebuff }, new ICharacterBase[] { enemy }, events.Add);
            SpecialKeywordContext moduleContext = CreateVoidFuseContext(
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Self,
                1,
                ally,
                ally,
                new ICharacterBase[] { ally, allyWithoutDebuff },
                new ICharacterBase[] { enemy },
                roundOneContext,
                runtime,
                events.Add);

            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, moduleContext));
            Assert.AreEqual(300, ally.CurrentShield, "第 1 大回合受击后应再次触发【灵盾-15】= 150（150 -> 300）。");
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, moduleContext));
            Assert.AreEqual(300, ally.CurrentShield, "同一完整大回合内 Tier4 灵盾仅应生效 1 次。");

            CombatEffectContext roundTwoContext = CreateEffectContext(
                CombatTriggerTiming.OnAfterDamaged, 2, allyWithoutDebuff, allyWithoutDebuff,
                new ICharacterBase[] { ally, allyWithoutDebuff }, new ICharacterBase[] { enemy }, events.Add);
            SpecialKeywordContext cleanModuleContext = CreateVoidFuseContext(
                CombatTriggerTiming.OnAfterDamaged,
                SpecialKeywordApplierKind.Self,
                2,
                allyWithoutDebuff,
                allyWithoutDebuff,
                new ICharacterBase[] { ally, allyWithoutDebuff },
                new ICharacterBase[] { enemy },
                roundTwoContext,
                runtime,
                events.Add);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterDamaged, SpecialKeywordApplierKind.Self, cleanModuleContext));
            Assert.AreEqual(0, allyWithoutDebuff.CurrentShield, "无虚无负面的单位受击不应触发 Tier4 灵盾。");
        }

        [Test]
        public void T89_CutInModule_DispatchesBySelfTargetAllyTeam_WithFallbackAndNonStackable()
        {
            var registry = CreateSingleModuleRegistry(new CutInSpecialKeywordModule());
            var selfUnit = CreateSimpleUnit("T89_CUT_SELF", TeamSide.Player, slot: 1, hp: 1000);
            var source = CreateSimpleUnit("T89_CUT_SOURCE", TeamSide.Player, slot: 2, hp: 1000);
            var target = CreateSimpleUnit("T89_CUT_TARGET", TeamSide.Enemy, slot: 1, hp: 1000);
            var allyA = CreateSimpleUnit("T89_CUT_ALLY_A", TeamSide.Player, slot: 3, hp: 1000);
            var allyB = CreateSimpleUnit("T89_CUT_ALLY_B", TeamSide.Player, slot: 4, hp: 1000);
            var deadAlly = CreateSimpleUnit("T89_CUT_ALLY_DEAD", TeamSide.Player, slot: 5, hp: 10);
            deadAlly.TakeDamage(10);

            var calls = new List<string>();
            Func<ICharacterBase, ICharacterBase, bool> applyDelegate = (unit, src) =>
            {
                calls.Add((src != null ? src.InstanceId : "<null>") + "->" + unit.InstanceId);
                return unit.ApplyCutIn();
            };

            var selfContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterAction,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: selfUnit,
                applyCutIn: applyDelegate,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.Self, selfContext));
            Assert.IsTrue(selfUnit.HasCutIn);
            Assert.AreEqual(1, selfUnit.CutInStacks);
            CollectionAssert.AreEqual(new[] { "T89_CUT_SELF->T89_CUT_SELF" }, calls);

            calls.Clear();
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.Self, selfContext), "重复施加【插队】不可叠层。");
            Assert.AreEqual(1, calls.Count, "委托会被调用一次，但底层 ApplyCutIn 拒绝叠层并返回 false。");
            Assert.AreEqual(1, selfUnit.CutInStacks);

            calls.Clear();
            var targetContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBeforeAction,
                applierKind: SpecialKeywordApplierKind.Target,
                actor: source,
                target: target,
                applyCutIn: applyDelegate,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnBeforeAction, SpecialKeywordApplierKind.Target, targetContext));
            Assert.IsTrue(target.HasCutIn);
            CollectionAssert.AreEqual(new[] { "T89_CUT_SOURCE->T89_CUT_TARGET" }, calls);

            calls.Clear();
            var allyContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterAction,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                actor: source,
                allyTeam: new ICharacterBase[] { allyA, deadAlly, allyB },
                applyCutIn: applyDelegate,
                isBattleOngoing: true);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.AllyTeam, allyContext));
            Assert.IsTrue(allyA.HasCutIn);
            Assert.IsTrue(allyB.HasCutIn);
            Assert.IsFalse(deadAlly.HasCutIn, "阵亡友方应被安全跳过。");
            CollectionAssert.AreEqual(
                new[] { "T89_CUT_SOURCE->T89_CUT_ALLY_A", "T89_CUT_SOURCE->T89_CUT_ALLY_B" },
                calls);

            // 无 ApplyCutIn 委托与无 BattleContext 时回退到 unit.ApplyCutIn()
            var solo = CreateSimpleUnit("T89_CUT_SOLO", TeamSide.Player, slot: 6, hp: 1000);
            var fallbackContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterAction,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: solo);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.Self, fallbackContext));
            Assert.IsTrue(solo.HasCutIn);
            Assert.AreEqual(0, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.Self, fallbackContext));

            // 仅有 BattleContext.ApplyCutIn 时的回退路径
            var battleCtxUnit = CreateSimpleUnit("T89_CUT_BATTLE_CTX", TeamSide.Player, slot: 7, hp: 1000);
            bool battleCtxDelegateCalled = false;
            var combatContext = new CombatEffectContext(
                CombatTriggerTiming.OnAfterAction,
                applyCutIn: unit =>
                {
                    battleCtxDelegateCalled = true;
                    return unit.ApplyCutIn();
                });
            var battleContextWrapper = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterAction,
                applierKind: SpecialKeywordApplierKind.Self,
                actor: battleCtxUnit,
                battleContext: combatContext);
            Assert.AreEqual(1, registry.Dispatch(CombatTriggerTiming.OnAfterAction, SpecialKeywordApplierKind.Self, battleContextWrapper));
            Assert.IsTrue(battleCtxDelegateCalled);
            Assert.IsTrue(battleCtxUnit.HasCutIn);
        }

        [Test]
        public void T89_CutInModule_PipelineDispatch_PreservesOriginalActionQueueOrder()
        {
            CharacterBase p1 = CreateSimpleUnit("T89_CUT_P1", TeamSide.Player, slot: 1, hp: 5000, atk: 20, def: 0, spd: 20);
            CharacterBase p2 = CreateSimpleUnit("T89_CUT_P2", TeamSide.Player, slot: 2, hp: 5000, atk: 20, def: 0, spd: 18);
            CharacterBase p3 = CreateSimpleUnit("T89_CUT_P3", TeamSide.Player, slot: 3, hp: 5000, atk: 20, def: 0, spd: 12);
            CharacterBase e1 = CreateSimpleUnit("T89_CUT_E1", TeamSide.Enemy, slot: 1, hp: 5000, atk: 20, def: 0, spd: 15);
            CharacterBase e2 = CreateSimpleUnit("T89_CUT_E2", TeamSide.Enemy, slot: 2, hp: 5000, atk: 20, def: 0, spd: 10);

            var bus = new CombatEffectHookBus(strictMode: true);
            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(new CutInSpecialKeywordModule());
            BattlePipeline pipeline = null;
            bool granted = false;

            bus.Register(new TestHook(
                "t89_cutin_module_dispatch",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    if (granted || ctx.Attacker == null || ctx.Attacker.InstanceId != "T89_CUT_P1")
                    {
                        return;
                    }

                    var moduleContext = new SpecialKeywordContext(
                        timing: CombatTriggerTiming.OnAfterAction,
                        applierKind: SpecialKeywordApplierKind.Target,
                        roundIndex: ctx.RoundIndex,
                        turnIndex: 0,
                        firstMover: TeamSide.Player,
                        actor: p1,
                        target: p3,
                        allyTeam: new ICharacterBase[] { p1, p2, p3 },
                        playerUnits: new ICharacterBase[] { p1, p2, p3 },
                        enemyUnits: new ICharacterBase[] { e1, e2 },
                        applyCutIn: (unit, src) => pipeline.ApplyCutIn(unit, src),
                        isBattleOngoing: true);
                    granted = registry.Dispatch(
                        CombatTriggerTiming.OnAfterAction,
                        SpecialKeywordApplierKind.Target,
                        moduleContext) == 1;
                }));

            pipeline = CreatePipeline();
            pipeline.SetEffectHookBus(bus);
            pipeline.Initialize(
                new ICharacterBase[] { p1, p2, p3 },
                new ICharacterBase[] { e1, e2 });

            Assert.IsTrue(pipeline.StepRound());
            Assert.IsTrue(granted, "应通过【插队】模块成功分发并施加插队标记。");
            CollectionAssert.AreEqual(
                new[] { "T89_CUT_P1", "T89_CUT_P3", "T89_CUT_E1", "T89_CUT_P2", "T89_CUT_E2", "T89_CUT_P3" },
                pipeline.ActionLog.Select(r => r.ActorId).ToArray(),
                "【插队】模块施加后应保持原行动队列语义：立即置顶且不丢失常规回合。");
            Assert.AreEqual(1, pipeline.CutInTurnCount);
            Assert.IsTrue(pipeline.CombatEvents.Any(e => HasTag(e, CombatEffectExecutor.CutInKeywordDisplayName)));
            Assert.AreEqual(2, pipeline.ActionLog.Count(r => r.ActorId == "T89_CUT_P3"));
        }

        [Test]
        public void T89_ExtraTurnModule_DispatchesBySelfTargetAllyTeam_WithStackCountAndDeadSkip()
        {
            var registry = CreateSingleModuleRegistry(new ExtraTurnSpecialKeywordModule());
            var actor = CreateSimpleUnit("T89_EXTRA_ACTOR", TeamSide.Player, slot: 1, hp: 1000);
            var target = CreateSimpleUnit("T89_EXTRA_TARGET", TeamSide.Enemy, slot: 1, hp: 1000);
            var allyA = CreateSimpleUnit("T89_EXTRA_ALLY_A", TeamSide.Player, slot: 2, hp: 1000);
            var allyB = CreateSimpleUnit("T89_EXTRA_ALLY_B", TeamSide.Player, slot: 3, hp: 1000);
            var deadAlly = CreateSimpleUnit("T89_EXTRA_ALLY_DEAD", TeamSide.Player, slot: 4, hp: 10);
            deadAlly.TakeDamage(10);

            Assert.AreEqual(1, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.Self,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.Self,
                    actor: actor,
                    extraTurnCount: 2)));
            Assert.AreEqual(2, actor.ExtraTurnStacks);

            Assert.AreEqual(1, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.Target,
                    actor: actor,
                    target: target,
                    extraTurnCount: 0)));
            Assert.AreEqual(1, target.ExtraTurnStacks, "ExtraTurnCount 非正时应回退为 1 层。");

            Assert.AreEqual(1, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.AllyTeam,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.AllyTeam,
                    actor: actor,
                    allyTeam: new ICharacterBase[] { allyA, deadAlly, allyB },
                    extraTurnCount: 3)));
            Assert.AreEqual(3, allyA.ExtraTurnStacks);
            Assert.AreEqual(3, allyB.ExtraTurnStacks);
            Assert.AreEqual(0, deadAlly.ExtraTurnStacks, "阵亡友方不应获得额外回合。");

            var deadTarget = CreateSimpleUnit("T89_EXTRA_DEAD_TARGET", TeamSide.Enemy, slot: 2, hp: 10);
            deadTarget.TakeDamage(10);
            Assert.AreEqual(0, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.Target,
                    actor: actor,
                    target: deadTarget)));
            Assert.AreEqual(0, deadTarget.ExtraTurnStacks);
        }

        [Test]
        public void T89_ExtraTurnModule_PipelineApplications_PreserveExtraTurnQueueOrder()
        {
            CharacterBase p1 = CreateSimpleUnit("T89_ET_P1", TeamSide.Player, slot: 1, hp: 5000, atk: 10, def: 0, spd: 20);
            CharacterBase e1 = CreateSimpleUnit("T89_ET_E1", TeamSide.Enemy, slot: 1, hp: 5000, atk: 10, def: 0, spd: 10);
            SpecialKeywordModuleRegistry registry = CreateSingleModuleRegistry(new ExtraTurnSpecialKeywordModule());

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1 });

            Assert.AreEqual(1, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.Self,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.Self,
                    actor: p1,
                    extraTurnCount: 2)));
            Assert.AreEqual(1, registry.Dispatch(
                CombatTriggerTiming.OnAfterAction,
                SpecialKeywordApplierKind.Target,
                new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnAfterAction,
                    applierKind: SpecialKeywordApplierKind.Target,
                    actor: p1,
                    target: e1,
                    extraTurnCount: 1)));
            Assert.AreEqual(2, p1.ExtraTurnStacks);
            Assert.AreEqual(1, e1.ExtraTurnStacks);

            Assert.IsTrue(pipeline.StepRound());
            CollectionAssert.AreEqual(
                new[] { "T89_ET_P1", "T89_ET_E1", "T89_ET_P1", "T89_ET_E1", "T89_ET_P1" },
                pipeline.ActionLog.Select(r => r.ActorId).ToArray(),
                "【回合获取】额外小回合应在大回合末按本轮原行动顺序轮流执行。");
            Assert.AreEqual(0, p1.ExtraTurnStacks);
            Assert.AreEqual(0, e1.ExtraTurnStacks);
        }
    }
}
