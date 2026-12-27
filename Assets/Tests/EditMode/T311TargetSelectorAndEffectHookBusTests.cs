using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T311TargetSelectorAndEffectHookBusTests
    {
        private static CharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slotIndex,
            int maxHp = 100,
            int attack = 20,
            int defense = 0,
            int speed = 10,
            RoleType role = RoleType.Balanced)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slotIndex,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);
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
                CombatTriggerTiming timing,
                int priority,
                Action<CombatEffectContext> execute,
                Func<CombatEffectContext, bool> canTrigger = null)
            {
                HookId = hookId;
                TriggerTiming = timing;
                Priority = priority;
                _execute = execute;
                _canTrigger = canTrigger;
            }

            public bool CanTrigger(CombatEffectContext context) => _canTrigger == null || _canTrigger(context);

            public void Execute(CombatEffectContext context) => _execute?.Invoke(context);
        }

        [Test]
        public void T311_01_TargetSelectorHelper_AllEnumValues_ParseAndDisplayName()
        {
            Array values = Enum.GetValues(typeof(CombatTargetSelector));
            Assert.AreEqual(28, values.Length, "CombatTargetSelector should contain exactly 28 enum values (0..27).");

            foreach (CombatTargetSelector selector in values)
            {
                CombatTargetSelector parsed = CombatTargetSelectorHelper.ParseOrCustom(
                    selector.ToString().ToLowerInvariant(),
                    out string warning);

                Assert.AreEqual(selector, parsed);
                Assert.IsNull(warning, $"Standard enum name '{selector}' should parse without warning.");

                string displayName = CombatTargetSelectorHelper.GetDisplayName(selector);
                Assert.IsFalse(string.IsNullOrWhiteSpace(displayName));
                Assert.AreNotEqual("未知目标", displayName);
            }
        }

        [Test]
        public void T311_02_TargetSelectorHelper_AliasesAndUnknownDegradeToCustomWithWarning()
        {
            Assert.AreEqual(
                CombatTargetSelector.PrimaryTarget,
                CombatTargetSelectorHelper.ParseOrCustom("Victim", out string aliasWarn));
            Assert.IsNull(aliasWarn);

            Assert.AreEqual(
                CombatTargetSelector.PrimaryTarget,
                CombatTargetSelectorHelper.ParseOrCustom("defender", out string aliasWarn2));
            Assert.IsNull(aliasWarn2);

            Assert.AreEqual(
                CombatTargetSelector.None,
                CombatTargetSelectorHelper.ParseOrCustom("   ", out string emptyWarn));
            Assert.IsFalse(string.IsNullOrWhiteSpace(emptyWarn));

            Assert.AreEqual(
                CombatTargetSelector.Custom,
                CombatTargetSelectorHelper.ParseOrCustom("FutureDiagonalRing", out string unknownWarn));
            Assert.IsFalse(string.IsNullOrWhiteSpace(unknownWarn));
            StringAssert.Contains("FutureDiagonalRing", unknownWarn);

            // Numeric strings must not silently match enum integers
            Assert.AreEqual(
                CombatTargetSelector.Custom,
                CombatTargetSelectorHelper.ParseOrCustom("16", out string numericWarn));
            Assert.IsFalse(string.IsNullOrWhiteSpace(numericWarn));
        }

        [Test]
        public void T311_03_Resolver_SelfPrimaryTargetAndFrontBehindBoundaries()
        {
            // Column-major 3x3:
            // Row 0: slots 1 (Col 0 Front), 4 (Col 1 Mid), 7 (Col 2 Back)
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1);
            CharacterBase p4 = CreateUnit("P4", TeamSide.Player, slotIndex: 4);
            CharacterBase p7 = CreateUnit("P7", TeamSide.Player, slotIndex: 7);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1);
            CharacterBase e4 = CreateUnit("E4", TeamSide.Enemy, slotIndex: 4);

            var players = new ICharacterBase[] { p1, p4, p7 };
            var enemies = new ICharacterBase[] { e1, e4 };

            var midContext = new CombatEffectContext(
                CombatTriggerTiming.OnBeforeAction,
                sourceUnit: p4,
                attacker: p4,
                targetUnit: e1,
                primaryTarget: e1,
                playerUnits: players,
                enemyUnits: enemies);

            CollectionAssert.AreEqual(new[] { p4 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.Self, midContext));
            CollectionAssert.AreEqual(new[] { e1 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.PrimaryTarget, midContext));
            CollectionAssert.AreEqual(new[] { p1 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfFrontOne, midContext));
            CollectionAssert.AreEqual(new[] { p7 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfBehindOne, midContext));
            CollectionAssert.AreEqual(new[] { e4 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.TargetBehindOne, midContext));
            CollectionAssert.IsEmpty(CombatTargetSelectorResolver.Resolve(CombatTargetSelector.TargetFrontOne, midContext));

            // Front-row unit has no FrontOne; Back-row unit has no BehindOne
            var frontContext = new CombatEffectContext(
                CombatTriggerTiming.OnBeforeAction,
                sourceUnit: p1,
                playerUnits: players,
                enemyUnits: enemies);
            CollectionAssert.IsEmpty(CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfFrontOne, frontContext));

            var backContext = new CombatEffectContext(
                CombatTriggerTiming.OnBeforeAction,
                sourceUnit: p7,
                playerUnits: players,
                enemyUnits: enemies);
            CollectionAssert.IsEmpty(CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfBehindOne, backContext));
        }

        [Test]
        public void T311_04_Resolver_AdjacentAndSurrounding_CenterCornerAndDeadFiltering()
        {
            // Fill all 9 player slots:
            // Row 0: 1, 4, 7
            // Row 1: 2, 5, 8
            // Row 2: 3, 6, 9
            var allPlayers = new CharacterBase[9];
            for (int i = 0; i < 9; i++)
            {
                allPlayers[i] = CreateUnit($"P{i + 1}", TeamSide.Player, slotIndex: i + 1);
            }

            // Center slot 5: Adjacent = 2, 4, 6, 8; Surrounding = 1, 2, 3, 4, 6, 7, 8, 9
            var centerCtx = new CombatEffectContext(
                CombatTriggerTiming.OnFullRoundStart,
                sourceUnit: allPlayers[4],
                playerUnits: allPlayers);

            IReadOnlyList<ICharacterBase> centerAdj = CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfAdjacent, centerCtx);
            CollectionAssert.AreEqual(
                new ICharacterBase[] { allPlayers[1], allPlayers[3], allPlayers[5], allPlayers[7] },
                centerAdj);

            IReadOnlyList<ICharacterBase> centerSurr = CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfSurrounding, centerCtx);
            Assert.AreEqual(8, centerSurr.Count);
            CollectionAssert.DoesNotContain(centerSurr, allPlayers[4]);

            // Corner slot 1 (Row 0, Col 0): Adjacent = 2, 4; Surrounding = 2, 4, 5
            var cornerCtx = new CombatEffectContext(
                CombatTriggerTiming.OnFullRoundStart,
                sourceUnit: allPlayers[0],
                playerUnits: allPlayers);

            CollectionAssert.AreEqual(
                new ICharacterBase[] { allPlayers[1], allPlayers[3] },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfAdjacent, cornerCtx));

            CollectionAssert.AreEqual(
                new ICharacterBase[] { allPlayers[1], allPlayers[3], allPlayers[4] },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfSurrounding, cornerCtx));

            // Kill slot 2 -> automatically filtered out
            allPlayers[1].TakeDamage(999);
            CollectionAssert.AreEqual(
                new ICharacterBase[] { allPlayers[3] },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfAdjacent, cornerCtx));
            CollectionAssert.AreEqual(
                new ICharacterBase[] { allPlayers[3], allPlayers[4] },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfSurrounding, cornerCtx));
        }

        [Test]
        public void T311_05_Resolver_SameRowSameColumnAndRowBandsAndExtremes()
        {
            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 10);
            CharacterBase p2 = CreateUnit("P2", TeamSide.Player, slotIndex: 2, maxHp: 200, attack: 12);
            CharacterBase p4 = CreateUnit("P4", TeamSide.Player, slotIndex: 4, maxHp: 100, attack: 15);
            CharacterBase p7 = CreateUnit("P7", TeamSide.Player, slotIndex: 7, maxHp: 100, attack: 18);

            // Make P2 have lowest HP ratio (60 / 200 = 0.30) while P4 has 50 / 100 = 0.50
            p2.TakeDamage(140);
            p4.TakeDamage(50);

            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 25);
            CharacterBase e5 = CreateUnit("E5", TeamSide.Enemy, slotIndex: 5, maxHp: 100, attack: 42);
            CharacterBase e9 = CreateUnit("E9", TeamSide.Enemy, slotIndex: 9, maxHp: 100, attack: 30);

            var ctx = new CombatEffectContext(
                CombatTriggerTiming.OnFullRoundStart,
                sourceUnit: p1,
                primaryTarget: e5,
                playerUnits: new ICharacterBase[] { p7, p1, p4, p2 },
                enemyUnits: new ICharacterBase[] { e9, e1, e5 });

            // SameRow for P1 (Row 0): slots 1, 4, 7 sorted ascending
            CollectionAssert.AreEqual(
                new ICharacterBase[] { p1, p4, p7 },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfSameRow, ctx));

            // SameColumn for P1 (Col 0 Front): slots 1, 2
            CollectionAssert.AreEqual(
                new ICharacterBase[] { p1, p2 },
                CombatTargetSelectorResolver.Resolve(CombatTargetSelector.SelfSameColumn, ctx));

            // Row bands
            CollectionAssert.AreEqual(new ICharacterBase[] { p1, p2 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.FrontRowAllies, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { p4 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.MidRowAllies, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { p7 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.BackRowAllies, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { e1 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.FrontRowEnemies, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { e5 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.MidRowEnemies, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { e9 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.BackRowEnemies, ctx));

            // Extremes
            CollectionAssert.AreEqual(new ICharacterBase[] { p2 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.LowestHpAlly, ctx));
            CollectionAssert.AreEqual(new ICharacterBase[] { e5 }, CombatTargetSelectorResolver.Resolve(CombatTargetSelector.HighestAtkEnemy, ctx));
        }

        [Test]
        public void T311_06_HookBus_DispatchesByPriorityAndRegistrationOrder_AndSupportsUnregister()
        {
            var bus = new CombatEffectHookBus();
            var executed = new List<string>();

            bus.Register(new DelegateHook("h_late", CombatTriggerTiming.OnBattleStart, priority: 10, _ => executed.Add("h_late")));
            bus.Register(new DelegateHook("h_first", CombatTriggerTiming.OnBattleStart, priority: -5, _ => executed.Add("h_first")));
            bus.Register(new DelegateHook("h_mid_a", CombatTriggerTiming.OnBattleStart, priority: 0, _ => executed.Add("h_mid_a")));
            bus.Register(new DelegateHook("h_mid_b", CombatTriggerTiming.OnBattleStart, priority: 0, _ => executed.Add("h_mid_b")));

            bus.Dispatch(CombatTriggerTiming.OnBattleStart, new CombatEffectContext(CombatTriggerTiming.OnBattleStart));
            CollectionAssert.AreEqual(new[] { "h_first", "h_mid_a", "h_mid_b", "h_late" }, executed);

            // Unregister one and dispatch again
            Assert.IsTrue(bus.Unregister("h_mid_a"));
            Assert.IsFalse(bus.Unregister("non_existent"));
            executed.Clear();

            bus.Dispatch(CombatTriggerTiming.OnBattleStart, new CombatEffectContext(CombatTriggerTiming.OnBattleStart));
            CollectionAssert.AreEqual(new[] { "h_first", "h_mid_b", "h_late" }, executed);

            // Empty bucket returns safely without throwing
            Assert.DoesNotThrow(() => bus.Dispatch(CombatTriggerTiming.OnBattleEnd, new CombatEffectContext(CombatTriggerTiming.OnBattleEnd)));
        }

        [Test]
        public void T311_07_HookBus_IsolatesExceptionsInDefaultMode_AndThrowsInStrictMode()
        {
            var diagnostics = new List<string>();
            var bus = new CombatEffectHookBus(strictMode: false, diagnosticSink: diagnostics.Add);
            var executed = new List<string>();

            bus.Register(new DelegateHook("h1", CombatTriggerTiming.OnFullRoundStart, priority: 1, _ => executed.Add("h1")));
            bus.Register(new DelegateHook("h_boom", CombatTriggerTiming.OnFullRoundStart, priority: 2, _ => throw new InvalidOperationException("boom")));
            bus.Register(new DelegateHook("h3", CombatTriggerTiming.OnFullRoundStart, priority: 3, _ => executed.Add("h3")));

            Assert.DoesNotThrow(() =>
                bus.Dispatch(CombatTriggerTiming.OnFullRoundStart, new CombatEffectContext(CombatTriggerTiming.OnFullRoundStart)));

            CollectionAssert.AreEqual(new[] { "h1", "h3" }, executed);
            Assert.AreEqual(1, diagnostics.Count);
            StringAssert.Contains("h_boom", diagnostics[0]);

            var strictBus = new CombatEffectHookBus(strictMode: true);
            strictBus.Register(new DelegateHook("h_boom", CombatTriggerTiming.OnFullRoundStart, priority: 1, _ => throw new InvalidOperationException("strict boom")));
            Assert.Throws<InvalidOperationException>(() =>
                strictBus.Dispatch(CombatTriggerTiming.OnFullRoundStart, new CombatEffectContext(CombatTriggerTiming.OnFullRoundStart)));
        }

        [Test]
        public void T311_08_RoomRuleDispatcher_SkipsDisabledAndDegradesUnknownGracefully()
        {
            var bus = new CombatEffectHookBus();
            var dispatcher = new RoomRuleDispatcher();

            var disabledRule = new CombatRoomRuleDefinition(
                ruleId: "rule_disabled",
                displayName: "关闭规则",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "AllAliveAllies",
                value: 50,
                isEnabled: false);

            var customEffectRule = new CombatRoomRuleDefinition(
                ruleId: "rule_custom_effect",
                displayName: "未来扩展规则",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.Custom,
                targetScope: "AllAliveAllies",
                rawEffectKind: "FutureMeteorShower",
                value: 99,
                isEnabled: true);

            var unknownTargetRule = new CombatRoomRuleDefinition(
                ruleId: "rule_unknown_target",
                displayName: "未来目标规则",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "FutureSpiralTarget",
                value: 30,
                isEnabled: true);

            IReadOnlyList<string> registered = dispatcher.RegisterRules(bus, new[] { disabledRule, customEffectRule, unknownTargetRule });

            // Disabled rule must not be registered
            Assert.AreEqual(2, registered.Count);
            CollectionAssert.DoesNotContain(registered, "room_rule:rule_disabled");

            CharacterBase p1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 100);
            var ctx = new CombatEffectContext(
                CombatTriggerTiming.OnBattleStart,
                playerUnits: new ICharacterBase[] { p1 });

            Assert.DoesNotThrow(() => bus.Dispatch(CombatTriggerTiming.OnBattleStart, ctx));
            Assert.AreEqual(0, p1.CurrentShield, "Disabled/custom/unknown-target rules should not apply shield.");
            Assert.GreaterOrEqual(dispatcher.Diagnostics.Count, 2, "Diagnostics should record warnings for unknown target and custom effect.");
        }

        [Test]
        public void T311_09_RoomRuleDispatcher_AppliesKnownEffects_ShieldHealDamageAndElement()
        {
            var bus = new CombatEffectHookBus();
            var dispatcher = new RoomRuleDispatcher();

            var shieldRule = new CombatRoomRuleDefinition(
                ruleId: "rule_front_shield",
                displayName: "前排护盾",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "FrontRowAllies",
                value: 40);

            var healRule = new CombatRoomRuleDefinition(
                ruleId: "rule_heal_lowest",
                displayName: "低血量回血",
                trigger: CombatTriggerTiming.OnFullRoundStart,
                effectKind: RoomRuleEffectKind.HealPercent,
                targetScope: "LowestHpAlly",
                value: 0.25);

            var elementRule = new CombatRoomRuleDefinition(
                ruleId: "rule_enemy_pyro",
                displayName: "敌方灼烧附着",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyElementAttachment,
                targetScope: "AllAliveEnemies",
                element: ElementType.Pyro);

            dispatcher.RegisterRules(bus, new[] { shieldRule, healRule, elementRule });

            CharacterBase pFront = CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 200);
            CharacterBase pBack = CreateUnit("P7", TeamSide.Player, slotIndex: 7, maxHp: 200);
            CharacterBase e1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, maxHp: 200);

            pBack.TakeDamage(100); // 100/200 -> LowestHpAlly

            var startCtx = new CombatEffectContext(
                CombatTriggerTiming.OnBattleStart,
                playerUnits: new ICharacterBase[] { pFront, pBack },
                enemyUnits: new ICharacterBase[] { e1 });
            bus.Dispatch(CombatTriggerTiming.OnBattleStart, startCtx);

            Assert.AreEqual(40, pFront.CurrentShield);
            Assert.AreEqual(0, pBack.CurrentShield);
            Assert.AreEqual(ElementType.Pyro, e1.AttachedElement);

            var roundCtx = new CombatEffectContext(
                CombatTriggerTiming.OnFullRoundStart,
                roundIndex: 1,
                playerUnits: new ICharacterBase[] { pFront, pBack },
                enemyUnits: new ICharacterBase[] { e1 });
            bus.Dispatch(CombatTriggerTiming.OnFullRoundStart, roundCtx);

            Assert.AreEqual(150, pBack.CurrentHp, "LowestHpAlly should heal 25% of MaxHp (50 HP).");
        }

        [Test]
        public void T311_10_BattlePipeline_WithoutHookBus_ProducesIdenticalOutcomeAndActionLog()
        {
            BattleResult RunBattle(bool attachEmptyBus)
            {
                var config = new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 5, totalStages: 3, maxRounds: 20);
                var pipeline = new BattlePipeline(
                    config: config,
                    targetSelector: null,
                    damageCalculator: null,
                    buffHook: null,
                    effectResolver: null,
                    randomSource: new SeededRandomSource(12345));

                if (attachEmptyBus)
                {
                    pipeline.SetEffectHookBus(new CombatEffectHookBus());
                }

                var players = new ICharacterBase[]
                {
                    CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 120, attack: 35, defense: 5, speed: 20)
                };
                var enemies = new ICharacterBase[]
                {
                    CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, maxHp: 90, attack: 20, defense: 5, speed: 10)
                };

                pipeline.Initialize(players, enemies);
                return pipeline.RunToEnd();
            }

            BattleResult withoutBus = RunBattle(attachEmptyBus: false);
            BattleResult withEmptyBus = RunBattle(attachEmptyBus: true);

            Assert.AreEqual(withoutBus.Outcome, withEmptyBus.Outcome);
            Assert.AreEqual(withoutBus.TotalRounds, withEmptyBus.TotalRounds);
            Assert.AreEqual(withoutBus.ActionLog.Count, withEmptyBus.ActionLog.Count);
            for (int i = 0; i < withoutBus.ActionLog.Count; i++)
            {
                Assert.AreEqual(withoutBus.ActionLog[i].ActualDamage, withEmptyBus.ActionLog[i].ActualDamage);
                Assert.AreEqual(withoutBus.ActionLog[i].TargetRemainingHp, withEmptyBus.ActionLog[i].TargetRemainingHp);
            }
        }

        [Test]
        public void T311_11_BattlePipeline_WithHookBus_TriggersFullLifecycleTimingsInOrder()
        {
            var bus = new CombatEffectHookBus();
            var recorded = new List<CombatTriggerTiming>();

            CombatTriggerTiming[] watchedTimings =
            {
                CombatTriggerTiming.OnBattleStart,
                CombatTriggerTiming.OnFullRoundStart,
                CombatTriggerTiming.OnBeforeAction,
                CombatTriggerTiming.OnBeforeDamaged,
                CombatTriggerTiming.OnAfterDamaged,
                CombatTriggerTiming.OnBasicAttackHit,
                CombatTriggerTiming.OnAfterAction,
                CombatTriggerTiming.OnFullRoundEnd,
                CombatTriggerTiming.OnBeforeDeath,
                CombatTriggerTiming.OnUnitDefeated,
                CombatTriggerTiming.OnBattleEnd
            };

            for (int i = 0; i < watchedTimings.Length; i++)
            {
                CombatTriggerTiming t = watchedTimings[i];
                bus.Register(new DelegateHook($"watch_{t}", t, priority: 0, ctx => recorded.Add(ctx.Timing)));
            }

            var config = new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 5, totalStages: 3, maxRounds: 20);
            var pipeline = new BattlePipeline(
                config: config,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(42));
            pipeline.SetEffectHookBus(bus);

            // 2-round kill so OnFullRoundEnd fires after Round 1 and kill + OnBattleEnd fires in Round 2
            var p1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 60, defense: 0, speed: 20);
            var e1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, maxHp: 100, attack: 10, defense: 0, speed: 10);

            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1 });
            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, recorded[0]);
            Assert.AreEqual(CombatTriggerTiming.OnBattleEnd, recorded[recorded.Count - 1]);

            int idxStart = recorded.IndexOf(CombatTriggerTiming.OnBattleStart);
            int idxRoundStart = recorded.IndexOf(CombatTriggerTiming.OnFullRoundStart);
            int idxBeforeAct = recorded.IndexOf(CombatTriggerTiming.OnBeforeAction);
            int idxBeforeDmg = recorded.IndexOf(CombatTriggerTiming.OnBeforeDamaged);
            int idxAfterDmg = recorded.IndexOf(CombatTriggerTiming.OnAfterDamaged);
            int idxBasicHit = recorded.IndexOf(CombatTriggerTiming.OnBasicAttackHit);
            int idxAfterAct = recorded.IndexOf(CombatTriggerTiming.OnAfterAction);
            int idxRoundEnd = recorded.IndexOf(CombatTriggerTiming.OnFullRoundEnd);
            int idxBeforeDeath = recorded.IndexOf(CombatTriggerTiming.OnBeforeDeath);
            int idxDefeated = recorded.IndexOf(CombatTriggerTiming.OnUnitDefeated);
            int idxBattleEnd = recorded.IndexOf(CombatTriggerTiming.OnBattleEnd);

            Assert.Greater(idxRoundStart, idxStart);
            Assert.Greater(idxBeforeAct, idxRoundStart);
            Assert.Greater(idxBeforeDmg, idxBeforeAct);
            Assert.Greater(idxAfterDmg, idxBeforeDmg);
            Assert.Greater(idxBasicHit, idxAfterDmg);
            Assert.Greater(idxAfterAct, idxBasicHit);
            Assert.Greater(idxRoundEnd, idxAfterAct);
            Assert.Greater(idxBeforeDeath, idxRoundEnd);
            Assert.Greater(idxDefeated, idxBeforeDeath);
            Assert.Greater(idxBattleEnd, idxDefeated);
        }

        [Test]
        public void T311_12_BattlePipeline_WithRoomRuleDispatcher_AppliesRuleInsideRealBattle()
        {
            var bus = new CombatEffectHookBus();
            var dispatcher = new RoomRuleDispatcher();
            var shieldRule = new CombatRoomRuleDefinition(
                ruleId: "rule_battle_start_shield",
                displayName: "开局全员护盾",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "AllAliveAllies",
                value: 80);

            dispatcher.RegisterRules(bus, new[] { shieldRule });

            var pipeline = new BattlePipeline(
                config: new GameConfig(3, 3, 5, 3, 10),
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(99));
            pipeline.SetEffectHookBus(bus);

            var p1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1, maxHp: 150, attack: 30, defense: 0, speed: 10);
            var e1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, maxHp: 150, attack: 25, defense: 0, speed: 20);

            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1 });

            // OnBattleStart hook should already have granted 80 shield to P1 before Round 1
            Assert.AreEqual(80, p1.CurrentShield);

            pipeline.StepRound();
            // Enemy strikes first for 25 -> fully absorbed by the 80 shield, P1 HP remains 150
            Assert.AreEqual(150, p1.CurrentHp);
            Assert.AreEqual(55, p1.CurrentShield);
        }
    }
}
