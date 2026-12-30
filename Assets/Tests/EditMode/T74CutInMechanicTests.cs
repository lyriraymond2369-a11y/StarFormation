using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T74【插队】机制 EditMode 单元测试：
    /// 1) 不可叠层：单单位【插队】层数上限 = 1，重复施加忽略/刷新，仅执行 1 次插队小回合；
    /// 2) 立即置顶 + 独立小回合：当前行动结束、下一待行动角色开始前立刻置顶出手且不丢失常规回合；
    /// 3) 与【连携】核心差异锁死：【连携】不触发自身回合类 Buff/持续状态衰减，【插队】正常触发掉 Buff；
    /// 4) 死亡 / 冻结 / 灵力枷锁等无法行动单位安全跳过，不卡队列且不提前解除控制；
    /// 5) 多单位同时获得【插队】按速度降序 + 先手阵营优先依次出队，不丢失任何人的回合；
    /// 6) 防自重入（自身【插队】小回合内禁止续杯）与单大回合安全上限（MaxCutInsPerRound = 16）防死循环；
    /// 7) 不影响 kw_spd_up / kw_spd_down 仅限 OnBattleStart 语义，且保留预留词条注册接口与硬约束校验。
    /// </summary>
    public sealed class T74CutInMechanicTests
    {
        private const char ForbiddenTriangleChar = (char)0x25B6;

        private sealed class ZeroRollRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max) => min;
        }

        private sealed class DelegateHook : ICombatEffectHook
        {
            private readonly Func<CombatEffectContext, bool> _canTrigger;
            private readonly Action<CombatEffectContext> _execute;

            public string HookId { get; }
            public CombatTriggerTiming TriggerTiming { get; }
            public int Priority { get; }

            public DelegateHook(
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

        private static CharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slot,
            int maxHp = 200,
            int atk = 15,
            int def = 5,
            int spd = 10)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slot,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                randomSource: new ZeroRollRandomSource());
        }

        private static BattlePipeline CreatePipeline(CombatEffectHookBus hookBus = null)
        {
            var pipeline = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: new RowPriorityTargetSelector(GameConfig.Default),
                damageCalculator: new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new ZeroRollRandomSource(),
                ultimateHook: null,
                enableAutoUltimate: false);
            if (hookBus != null)
            {
                pipeline.SetEffectHookBus(hookBus);
            }

            return pipeline;
        }

        [Test]
        public void T74_01_ApplyCutIn_NonStackable_MaxOneStack_AndSingleExecution()
        {
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slot: 1, spd: 20);
            CharacterBase p2 = CreateUnit("P2", TeamSide.Player, slot: 2, spd: 15);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, spd: 10);

            var bus = new CombatEffectHookBus(strictMode: true);
            bool appliedFirst = false;
            bool appliedSecond = true;
            bool appliedViaExecutor = true;
            bool p1HookFired = false;

            BattlePipeline pipeline = CreatePipeline(bus);
            bus.Register(new DelegateHook(
                "t74_non_stackable",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    p1HookFired = true;
                    appliedFirst = pipeline.ApplyCutIn(p2, p1);
                    appliedSecond = pipeline.ApplyCutIn(p2, p1);
                    appliedViaExecutor = false;
                    CombatEffectExecutor.ApplyKeywordStatus(
                        new ICharacterBase[] { p2 },
                        "【插队-3】",
                        context: ctx,
                        onApplied: (target, kw, raw, final) => appliedViaExecutor = true);
                    Assert.IsTrue(p2.HasCutIn);
                    Assert.AreEqual(1, p2.CutInStacks, "重复施加【插队】不可叠层，层数上限必须为 1。");
                },
                canTrigger: ctx => !p1HookFired && ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            pipeline.Initialize(new ICharacterBase[] { p1, p2 }, new ICharacterBase[] { e1 });

            // 战前验证直接调用 CharacterBase.ApplyCutIn 同样不可叠层
            Assert.IsTrue(p1.ApplyCutIn());
            Assert.AreEqual(1, p1.CutInStacks);
            Assert.IsFalse(p1.ApplyCutIn(), "重复调用 ApplyCutIn 必须返回 false。");
            Assert.AreEqual(1, p1.CutInStacks);
            p1.ClearCutIn();
            Assert.IsFalse(p1.HasCutIn);
            Assert.AreEqual(0, p1.CutInStacks);

            Assert.IsTrue(pipeline.StepRound());

            Assert.IsTrue(p1HookFired);
            Assert.IsTrue(appliedFirst, "首次施加【插队】应成功。");
            Assert.IsFalse(appliedSecond, "第二次重复施加【插队】应被忽略并返回 false。");
            Assert.IsFalse(appliedViaExecutor, "通过 CombatEffectExecutor 再次施加【插队-3】同样不应叠层或重复触发。");
            Assert.AreEqual(1, pipeline.CutInTurnCount, "即使重复施加多次【插队】，也只能执行 1 次插队小回合。");
            Assert.IsFalse(p2.HasCutIn, "【插队】触发后必须立即消耗标记。");
            Assert.AreEqual(0, p2.CutInStacks);

            // 预期顺序：P1(常规) -> P2(插队仅 1 次) -> E1(常规) -> P2(常规)
            string[] order = pipeline.ActionLog.Select(a => a.ActorId).ToArray();
            CollectionAssert.AreEqual(new[] { "P1", "P2", "E1", "P2" }, order);
        }

        [Test]
        public void T74_02_CutIn_PromotesUnitToFrontOfAllPendingActors_ImmediatelyAfterCurrentTurn()
        {
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slot: 1, spd: 20);
            CharacterBase p2 = CreateUnit("P2", TeamSide.Player, slot: 2, spd: 18);
            CharacterBase p3 = CreateUnit("P3", TeamSide.Player, slot: 3, spd: 12);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, spd: 15);
            CharacterBase e2 = CreateUnit("E2", TeamSide.Enemy, slot: 2, spd: 14);
            CharacterBase e3 = CreateUnit("E3", TeamSide.Enemy, slot: 3, spd: 10);

            var bus = new CombatEffectHookBus(strictMode: true);
            bool granted = false;
            var observedSources = new List<Tuple<string, BattleActionSource>>();

            bus.Register(new DelegateHook(
                "t74_record_source",
                CombatTriggerTiming.OnBeforeAction,
                ctx => observedSources.Add(Tuple.Create(ctx.Attacker.InstanceId, ctx.ActionSource)),
                canTrigger: ctx => ctx.Attacker != null,
                priority: 0));

            bus.Register(new DelegateHook(
                "t74_grant_p3_cutin",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    granted = true;
                    bool handled = CombatEffectExecutor.ApplyKeywordStatus(
                        new ICharacterBase[] { p3 },
                        "【插队】",
                        context: ctx);
                    Assert.IsTrue(handled, "CombatEffectExecutor 应识别并执行【插队】词条。");
                },
                canTrigger: ctx => !granted && ctx.Attacker != null && ctx.Attacker.InstanceId == "P1",
                priority: 10));

            BattlePipeline pipeline = CreatePipeline(bus);
            pipeline.Initialize(
                new ICharacterBase[] { p1, p2, p3 },
                new ICharacterBase[] { e1, e2, e3 });

            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);
            Assert.IsTrue(pipeline.StepRound());

            // 常规顺位原为 P1 -> E1 -> P2 -> E2 -> P3 -> E3；
            // P1 行动结束后为 P3 施加【插队】，P3 必须立刻提到所有待行动角色（E1/P2/E2/E3）最前面出手
            string[] actualOrder = pipeline.ActionLog.Select(r => r.ActorId).ToArray();
            CollectionAssert.AreEqual(
                new[] { "P1", "P3", "E1", "P2", "E2", "P3", "E3" },
                actualOrder,
                "【插队】单位必须被立刻提到所有其他待行动角色之前出手，且不丢失任何人的常规回合。");

            Assert.AreEqual(1, pipeline.CutInTurnCount);
            Assert.AreEqual(4, pipeline.PlayerTurnCount, "我方应包含 3 个常规小回合 + 1 个插队独立小回合。");
            Assert.AreEqual(3, pipeline.EnemyTurnCount);
            Assert.AreEqual(BattleActionSource.ActionAdvanceCutIn, observedSources[1].Item2);
            Assert.AreEqual("P3", observedSources[1].Item1);
            Assert.AreEqual(BattleActionSource.Normal, observedSources[5].Item2);

            bool hasCutInAttackTag = pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.Attack
                && e.AttackerId == "P3"
                && e.TriggerTags.Contains(CombatEffectExecutor.CutInKeywordDisplayName));
            Assert.IsTrue(hasCutInAttackTag, "【插队】独立小回合的攻击事件应携带「插队」标签。");
        }

        [Test]
        public void T74_03_CutIn_DecaysTurnBuffs_WhileAssistDoesNotDecayTurnBuffs()
        {
            // ========== 场景 A：【连携】不掉回合类 Buff / 持续状态 ==========
            CharacterBase assistP1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 300, atk: 15, def: 5, spd: 20);
            CharacterBase assistP2 = CreateUnit("P2", TeamSide.Player, slot: 2, maxHp: 300, atk: 15, def: 5, spd: 15);
            CharacterBase assistE1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 500, atk: 10, def: 5, spd: 10);

            assistP2.ApplySuperconductVulnerability(durationTurns: 4);
            assistP2.ApplyParasite(damagePerTurn: 10, durationTurns: 3, sourceUnitId: "E1");
            int assistTurnBuffRemaining = 3;
            assistP2.TurnEnded += _ => assistTurnBuffRemaining--;

            int assistSuperconductBefore = -1;
            int assistSuperconductAfter = -1;
            int assistParasiteBefore = -1;
            int assistParasiteAfter = -1;
            int assistTurnBuffBefore = -1;
            int assistTurnBuffAfter = -1;
            int assistPlayerTurnsBefore = -1;
            int assistPlayerTurnsAfter = -1;
            bool assistTriggered = false;

            var assistBus = new CombatEffectHookBus(strictMode: true);
            BattlePipeline assistPipeline = CreatePipeline(assistBus);
            assistBus.Register(new DelegateHook(
                "t74_trigger_assist_and_measure",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    assistSuperconductBefore = assistP2.SuperconductVulnerabilityTurns;
                    assistParasiteBefore = assistP2.ParasiteEffect.RemainingTurns;
                    assistTurnBuffBefore = assistTurnBuffRemaining;
                    assistPlayerTurnsBefore = assistPipeline.PlayerTurnCount;

                    assistTriggered = ctx.TriggerAssistAttack != null && ctx.TriggerAssistAttack(assistP2, assistE1);

                    assistSuperconductAfter = assistP2.SuperconductVulnerabilityTurns;
                    assistParasiteAfter = assistP2.ParasiteEffect.RemainingTurns;
                    assistTurnBuffAfter = assistTurnBuffRemaining;
                    assistPlayerTurnsAfter = assistPipeline.PlayerTurnCount;
                },
                canTrigger: ctx => !assistTriggered && ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            assistPipeline.Initialize(new ICharacterBase[] { assistP1, assistP2 }, new ICharacterBase[] { assistE1 });
            Assert.IsTrue(assistPipeline.StepRound());

            Assert.IsTrue(assistTriggered, "【连携】应成功触发。");
            Assert.AreEqual(
                assistSuperconductBefore,
                assistSuperconductAfter,
                "【连携】在当前小回合内顺带出手，超导易伤剩余回合数绝不应减少。");
            Assert.AreEqual(
                assistParasiteBefore,
                assistParasiteAfter,
                "【连携】绝不应触发寄生剩余回合衰减。");
            Assert.AreEqual(
                assistTurnBuffBefore,
                assistTurnBuffAfter,
                "【连携】绝不应触发 TurnEnded / 自身回合类 Buff 衰减。");
            Assert.AreEqual(
                assistPlayerTurnsBefore,
                assistPlayerTurnsAfter,
                "【连携】不应增加己方小回合计数。");

            // ========== 场景 B：【插队】独立小回合，正常触发掉 Buff ==========
            CharacterBase cutInP1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 300, atk: 15, def: 5, spd: 20);
            CharacterBase cutInP2 = CreateUnit("P2", TeamSide.Player, slot: 2, maxHp: 300, atk: 15, def: 5, spd: 15);
            CharacterBase cutInE1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 500, atk: 10, def: 5, spd: 10);

            cutInP2.ApplySuperconductVulnerability(durationTurns: 4);
            cutInP2.ApplyParasite(damagePerTurn: 10, durationTurns: 3, sourceUnitId: "E1");
            int cutInTurnBuffRemaining = 3;
            cutInP2.TurnEnded += _ => cutInTurnBuffRemaining--;

            int cutInSuperconductBefore = -1;
            int cutInSuperconductAfter = -1;
            int cutInParasiteBefore = -1;
            int cutInParasiteAfter = -1;
            int cutInTurnBuffBefore = -1;
            int cutInTurnBuffAfter = -1;
            int cutInPlayerTurnsBefore = -1;
            int cutInPlayerTurnsAfter = -1;
            bool cutInGranted = false;

            var cutInBus = new CombatEffectHookBus(strictMode: true);
            BattlePipeline cutInPipeline = CreatePipeline(cutInBus);
            cutInBus.Register(new DelegateHook(
                "t74_grant_cutin_and_snapshot_before",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    cutInGranted = true;
                    cutInSuperconductBefore = cutInP2.SuperconductVulnerabilityTurns;
                    cutInParasiteBefore = cutInP2.ParasiteEffect.RemainingTurns;
                    cutInTurnBuffBefore = cutInTurnBuffRemaining;
                    cutInPlayerTurnsBefore = cutInPipeline.PlayerTurnCount;
                    Assert.IsTrue(cutInPipeline.ApplyCutIn(cutInP2, cutInP1));
                },
                canTrigger: ctx => !cutInGranted && ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            cutInBus.Register(new DelegateHook(
                "t74_snapshot_after_cutin_turn",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    cutInSuperconductAfter = cutInP2.SuperconductVulnerabilityTurns;
                    cutInParasiteAfter = cutInP2.ParasiteEffect.RemainingTurns;
                    cutInTurnBuffAfter = cutInTurnBuffRemaining;
                    cutInPlayerTurnsAfter = cutInPipeline.PlayerTurnCount;
                },
                canTrigger: ctx =>
                    ctx.Attacker != null
                    && ctx.Attacker.InstanceId == "P2"
                    && ctx.ActionSource == BattleActionSource.ActionAdvanceCutIn));

            cutInPipeline.Initialize(new ICharacterBase[] { cutInP1, cutInP2 }, new ICharacterBase[] { cutInE1 });
            Assert.IsTrue(cutInPipeline.StepRound());

            Assert.AreEqual(1, cutInPipeline.CutInTurnCount);
            Assert.AreEqual(
                cutInSuperconductBefore - 1,
                cutInSuperconductAfter,
                "【插队】独立小回合必须正常衰减超导易伤剩余回合数（掉 Buff）。");
            Assert.AreEqual(
                cutInParasiteBefore - 1,
                cutInParasiteAfter,
                "【插队】独立小回合必须正常衰减寄生剩余回合数（掉 Buff）。");
            Assert.AreEqual(
                cutInTurnBuffBefore - 1,
                cutInTurnBuffAfter,
                "【插队】独立小回合必须触发 TurnEnded 使自身回合类 Buff 正常减少 1 回合。");
            Assert.AreEqual(
                cutInPlayerTurnsBefore + 1,
                cutInPlayerTurnsAfter,
                "【插队】独立小回合必须正常计入 1 个己方小回合。");
        }

        [Test]
        public void T74_04_DeadFrozenAndShackledUnits_SkipCutInSafely_WithoutStallingQueue()
        {
            // 子用例 A：死亡单位不可施加【插队】；生前获得【插队】后阵亡自动清理不卡队列
            CharacterBase deadUnit = CreateUnit("P_DEAD", TeamSide.Player, slot: 2, maxHp: 50, atk: 10, def: 0, spd: 10);
            Assert.IsTrue(deadUnit.ApplyCutIn());
            Assert.IsTrue(deadUnit.HasCutIn);
            deadUnit.TakeDamage(50);
            Assert.IsFalse(deadUnit.IsAlive);
            Assert.IsFalse(deadUnit.HasCutIn, "单位阵亡时必须自动清除【插队】标记。");
            Assert.IsFalse(deadUnit.ApplyCutIn(), "已阵亡单位严禁施加【插队】。");

            // 子用例 B：冻结单位获得【插队】后安全消耗并跳过（不攻击、不提前解除冻结、不卡死队列）
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 200, atk: 15, def: 5, spd: 20);
            CharacterBase frozenP2 = CreateUnit("P2_FROZEN", TeamSide.Player, slot: 2, maxHp: 200, atk: 15, def: 5, spd: 15);
            CharacterBase shackledP3 = CreateUnit("P3_SHACKLED", TeamSide.Player, slot: 3, maxHp: 200, atk: 15, def: 5, spd: 12);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 300, atk: 10, def: 5, spd: 10);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(
                new ICharacterBase[] { p1, frozenP2, shackledP3 },
                new ICharacterBase[] { e1 });

            frozenP2.ApplyFreeze();
            shackledP3.ApplySpiritShackle();
            Assert.IsTrue(pipeline.ApplyCutIn(frozenP2));
            Assert.IsTrue(pipeline.ApplyCutIn(shackledP3));

            Assert.IsTrue(pipeline.StepRound());

            Assert.IsFalse(frozenP2.HasCutIn, "冻结单位的【插队】标记应被安全消耗。");
            Assert.IsFalse(shackledP3.HasCutIn, "灵力枷锁单位的【插队】标记应被安全消耗。");
            Assert.AreEqual(0, pipeline.CutInTurnCount, "被冻结/灵力枷锁单位不应执行插队出手。");
            Assert.AreEqual(0, pipeline.ActionLog.Count(a => a.ActorId == "P2_FROZEN"), "冻结单位不应因插队提前解控而攻击。");
            Assert.AreEqual(0, pipeline.ActionLog.Count(a => a.ActorId == "P3_SHACKLED"), "灵力枷锁单位不应因插队提前解控而攻击。");
            CollectionAssert.AreEqual(new[] { "P1", "E1" }, pipeline.ActionLog.Select(a => a.ActorId).ToArray());

            Assert.IsTrue(
                pipeline.CombatEvents.Any(e => e.TargetId == "P2_FROZEN" && e.TriggerTags.Contains("无法行动跳过")),
                "冻结单位跳过插队应记录可读跳过事件。");
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e => e.TargetId == "P3_SHACKLED" && e.TriggerTags.Contains("无法行动跳过")),
                "灵力枷锁单位跳过插队应记录可读跳过事件。");
        }

        [Test]
        public void T74_05_MultipleSimultaneousCutIns_DequeueBySpeedAndFirstMover_NoLostTurns()
        {
            // 子用例 A：多单位同时获得【插队】，按速度降序依次出队且不丢失任何人的常规回合
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 300, atk: 12, def: 5, spd: 15);
            CharacterBase p2 = CreateUnit("P2", TeamSide.Player, slot: 2, maxHp: 300, atk: 12, def: 5, spd: 10);
            CharacterBase p3 = CreateUnit("P3", TeamSide.Player, slot: 3, maxHp: 300, atk: 12, def: 5, spd: 25);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 300, atk: 12, def: 5, spd: 12);
            CharacterBase e2 = CreateUnit("E2", TeamSide.Enemy, slot: 2, maxHp: 300, atk: 12, def: 5, spd: 30);

            var bus = new CombatEffectHookBus(strictMode: true);
            bool batchGranted = false;
            BattlePipeline pipeline = CreatePipeline(bus);
            bus.Register(new DelegateHook(
                "t74_multi_cutin",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    batchGranted = true;
                    // 故意以低速到高速顺序施加，验证出队严格按速度降序
                    Assert.IsTrue(pipeline.ApplyCutIn(p2));
                    Assert.IsTrue(pipeline.ApplyCutIn(p3));
                    Assert.IsTrue(pipeline.ApplyCutIn(e2));
                },
                canTrigger: ctx => !batchGranted && ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            pipeline.Initialize(
                new ICharacterBase[] { p1, p2, p3 },
                new ICharacterBase[] { e1, e2 });

            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover, "我方总速 50 > 敌方总速 42，应我方先手。");
            Assert.IsTrue(pipeline.StepRound());

            // P1 常规出手 -> 同时插队按速降序 E2(30) -> P3(25) -> P2(10) -> 恢复原常规队列 E1 -> P2 -> E2 -> P3
            string[] order = pipeline.ActionLog.Select(a => a.ActorId).ToArray();
            CollectionAssert.AreEqual(
                new[] { "P1", "E2", "P3", "P2", "E1", "P2", "E2", "P3" },
                order);
            Assert.AreEqual(3, pipeline.CutInTurnCount);

            // 子用例 B：速度相同时，当前先手阵营（FirstMover）优先出队
            CharacterBase tieP1 = CreateUnit("TP1", TeamSide.Player, slot: 1, maxHp: 300, atk: 12, def: 5, spd: 30);
            CharacterBase tieP2 = CreateUnit("TP2", TeamSide.Player, slot: 2, maxHp: 300, atk: 12, def: 5, spd: 20);
            CharacterBase tieE1 = CreateUnit("TE1", TeamSide.Enemy, slot: 1, maxHp: 300, atk: 12, def: 5, spd: 20);

            BattlePipeline tiePipeline = CreatePipeline();
            tiePipeline.Initialize(new ICharacterBase[] { tieP1, tieP2 }, new ICharacterBase[] { tieE1 });
            Assert.AreEqual(TeamSide.Player, tiePipeline.FirstMover);

            // 故意先施加敌方 TE1、后施加我方 TP2（两者速度均为 20）
            Assert.IsTrue(tiePipeline.ApplyCutIn(tieE1));
            Assert.IsTrue(tiePipeline.ApplyCutIn(tieP2));
            Assert.IsTrue(tiePipeline.StepRound());

            string[] tieOrder = tiePipeline.ActionLog.Select(a => a.ActorId).ToArray();
            CollectionAssert.AreEqual(
                new[] { "TP2", "TE1", "TP1", "TE1", "TP2" },
                tieOrder,
                "同速单位同时插队时，应由当前先手阵营优先出队。");
        }

        [Test]
        public void T74_06_AntiInfiniteLoop_SelfReentryBlocked_AndPerRoundCapEnforced()
        {
            // 子用例 A：防自重入 —— 单位在自身【插队】小回合内严禁再次触发自身【插队】
            CharacterBase selfP1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 500, atk: 10, def: 5, spd: 20);
            CharacterBase selfE1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 500, atk: 10, def: 5, spd: 10);

            var selfBus = new CombatEffectHookBus(strictMode: true);
            bool selfReentryRejectedByPipeline = false;
            BattlePipeline selfPipeline = CreatePipeline(selfBus);
            selfBus.Register(new DelegateHook(
                "t74_self_reentry_attempt",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    bool viaPipeline = selfPipeline.ApplyCutIn(selfP1, selfP1);
                    if (ctx.ActionSource == BattleActionSource.ActionAdvanceCutIn)
                    {
                        selfReentryRejectedByPipeline = !viaPipeline;
                        // 即使外部恶意绕过 pipeline 直接调用 CharacterBase.ApplyCutIn()，兜底防重入也必须拦截
                        selfP1.ApplyCutIn();
                    }
                },
                canTrigger: ctx => ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            selfPipeline.Initialize(new ICharacterBase[] { selfP1 }, new ICharacterBase[] { selfE1 });
            Assert.IsTrue(selfPipeline.StepRound());

            Assert.IsTrue(selfReentryRejectedByPipeline, "自身【插队】小回合内调用 pipeline.ApplyCutIn(self) 必须被拒绝。");
            Assert.AreEqual(1, selfPipeline.CutInTurnCount, "防自重入必须保证单次常规行动后最多触发 1 次自身插队，绝不无限连插。");
            Assert.IsFalse(selfP1.HasCutIn, "兜底防重入必须清空自身插队小回合内恶意写入的标记。");
            CollectionAssert.AreEqual(new[] { "P1", "P1", "E1" }, selfPipeline.ActionLog.Select(a => a.ActorId).ToArray());

            // 子用例 B：双单位互拉（A <-> B 乒乓）触发单大回合安全上限 MaxCutInsPerRound (16)
            CharacterBase pingP1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 2000, atk: 10, def: 5, spd: 20);
            CharacterBase pingP2 = CreateUnit("P2", TeamSide.Player, slot: 2, maxHp: 2000, atk: 10, def: 5, spd: 18);
            CharacterBase pingE1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 2000, atk: 10, def: 5, spd: 10);

            var pingBus = new CombatEffectHookBus(strictMode: true);
            BattlePipeline pingPipeline = CreatePipeline(pingBus);
            pingBus.Register(new DelegateHook(
                "t74_ping_pong_cutin",
                CombatTriggerTiming.OnAfterAction,
                ctx =>
                {
                    if (ctx.Attacker.InstanceId == "P1")
                    {
                        pingPipeline.ApplyCutIn(pingP2, pingP1);
                    }
                    else if (ctx.Attacker.InstanceId == "P2")
                    {
                        pingPipeline.ApplyCutIn(pingP1, pingP2);
                    }
                },
                canTrigger: ctx => ctx.Attacker != null && (ctx.Attacker.InstanceId == "P1" || ctx.Attacker.InstanceId == "P2")));

            pingPipeline.Initialize(new ICharacterBase[] { pingP1, pingP2 }, new ICharacterBase[] { pingE1 });
            Assert.IsTrue(pingPipeline.StepRound(), "双单位互拉必须在达到安全上限后正常结束当前大回合。");

            Assert.AreEqual(
                BattlePipeline.MaxCutInsPerRound,
                pingPipeline.CutInTurnCount,
                $"双单位互拉必须严格受限于单大回合安全上限 MaxCutInsPerRound={BattlePipeline.MaxCutInsPerRound}。");
            Assert.IsFalse(pingP1.HasCutIn);
            Assert.IsFalse(pingP2.HasCutIn);
            Assert.AreEqual(1, pingPipeline.EnemyTurnCount, "达到上限后其余待行动单位（E1）的常规回合仍应正常执行。");
        }

        [Test]
        public void T74_07_SpeedKeywordsRemainBattleStartOnly_ReservedDescriptorAndHardConstraintsHold()
        {
            // 1) kw_spd_up / kw_spd_down 仍严格仅限 OnBattleStart，不受【插队】影响
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slot: 1, maxHp: 300, atk: 15, def: 5, spd: 10);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1, maxHp: 300, atk: 15, def: 5, spd: 15);

            var diagnostics = new List<string>();
            var bus = new CombatEffectHookBus(strictMode: true, diagnosticSink: diagnostics.Add);
            bus.Register(new DelegateHook(
                "t74_spd_up_on_battle_start",
                CombatTriggerTiming.OnBattleStart,
                ctx => CombatEffectExecutor.ApplyKeywordStatus(new ICharacterBase[] { p1 }, "【速度提升-10】", context: ctx)));
            bus.Register(new DelegateHook(
                "t74_spd_up_mid_combat_forbidden",
                CombatTriggerTiming.OnBeforeAction,
                ctx => CombatEffectExecutor.ApplyKeywordStatus(new ICharacterBase[] { e1 }, "【速度提升-20】", context: ctx),
                canTrigger: ctx => ctx.Attacker != null && ctx.Attacker.InstanceId == "P1"));

            BattlePipeline pipeline = CreatePipeline(bus);
            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1 });

            Assert.AreEqual(20, p1.Speed, "OnBattleStart 阶段的【速度提升-10】应正常生效并刷新先手。");
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);

            // 施加【插队】给敌方 E1 不应改变 FirstMover 或 Speed
            Assert.IsTrue(pipeline.ApplyCutIn(e1));
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover, "【插队】走动态队列置顶，不应篡改开局先手阵营。");
            Assert.AreEqual(15, e1.Speed, "战斗进行中（Round >= 1）的【速度提升】仍必须被忽略。");
            CollectionAssert.AreEqual(new[] { "E1", "P1", "E1" }, pipeline.ActionLog.Select(a => a.ActorId).ToArray());

            // 2) 磁盘 Keywords 保持 70 份不变，且预留词条注册接口可用
            Assert.AreEqual(70, KeywordCatalog.Default.Count, "本次不改动磁盘 Keywords/ 数量，保持 70 份零侵入兼容。");
            KeywordDefinition reservedCutIn = CombatEffectExecutor.CreateCutInKeywordDefinition();
            Assert.AreEqual("kw_cut_in", reservedCutIn.Id);
            Assert.AreEqual("插队", reservedCutIn.DisplayName);
            Assert.IsFalse(reservedCutIn.IsStackable);
            Assert.IsFalse(reservedCutIn.ShortDescription.IndexOf(ForbiddenTriangleChar) >= 0);

            // 3) 硬约束巡检：StarGrid.Core.asmdef noEngineReferences=true、Core/CharacterBase 零 Unity 引用、零 U+25B6
            string projectRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", ".."));
            if (!File.Exists(Path.Combine(projectRoot, "Assets", "Scripts", "StarGrid.Core.asmdef")))
            {
                projectRoot = Directory.GetCurrentDirectory();
            }

            string coreAsmdefPath = Path.Combine(projectRoot, "Assets", "Scripts", "StarGrid.Core.asmdef");
            if (File.Exists(coreAsmdefPath))
            {
                string coreAsmdef = File.ReadAllText(coreAsmdefPath);
                Assert.IsTrue(coreAsmdef.Contains("\"noEngineReferences\": true"));

                string[] changedCoreFiles =
                {
                    Path.Combine(projectRoot, "Assets", "Scripts", "CharacterBase", "ICharacterBase.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "CharacterBase", "CharacterBase.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "BattleModels.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "CombatEffectHookBus.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "CombatEffectExecutor.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "BattlePipeline.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "BattlePipeline.AttackExecution.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "BattlePipeline.TargetingAndHooks.cs"),
                    Path.Combine(projectRoot, "Assets", "Scripts", "Core", "Combat", "CharacterPassiveRuntime.KeywordGranting.cs")
                };

                var unityUsingRegex = new Regex(@"^\s*using\s+Unity(Engine|Editor)\b", RegexOptions.Multiline);
                for (int i = 0; i < changedCoreFiles.Length; i++)
                {
                    string content = File.ReadAllText(changedCoreFiles[i]);
                    Assert.IsFalse(
                        unityUsingRegex.IsMatch(content),
                        $"Core file must not reference UnityEngine/UnityEditor: {changedCoreFiles[i]}");
                    Assert.IsFalse(
                        content.IndexOf(ForbiddenTriangleChar) >= 0,
                        $"File must not contain U+25B6: {changedCoreFiles[i]}");
                }
            }
        }
    }
}
