using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T45 Core 通用效果执行器 + 攻击信息对象化 + BattlePipeline 拆解验收测试：
    /// 1. CombatEffectExecutor 的 ApplyKeywordStatus / AddShield / ModifyPoints / HealUnit / DealDirectDamage 边界行为；
    /// 2. AttackRequest / AttackOutcome 字段完整性、默认值与防御性拷贝/校验；
    /// 3. 重构后 RoomRuleDispatcher 与 RelicEffectDispatcher 共存与行为一致性。
    /// </summary>
    [TestFixture]
    public sealed class T45CombatModularizationTests
    {
        private sealed class FixedRandomSource : IRandomSource
        {
            private readonly int _value;

            public FixedRandomSource(int value)
            {
                _value = value;
            }

            public int NextInclusive(int min, int max)
            {
                return Math.Max(min, Math.Min(max, _value));
            }
        }

        // ==================================================================
        // 1. CombatEffectExecutor 边界与行为校验
        // ==================================================================

        [Test]
        public void CombatEffectExecutor_TryParseKeywordToken_HandlesBracketsBareFallbackAndInvalid()
        {
            Assert.IsTrue(CombatEffectExecutor.TryParseKeywordToken("【护盾-30】", null, out string k1, out int v1));
            Assert.AreEqual("护盾", k1);
            Assert.AreEqual(30, v1);

            Assert.IsTrue(CombatEffectExecutor.TryParseKeywordToken("生命提升-25", null, out string k2, out int v2));
            Assert.AreEqual("生命提升", k2);
            Assert.AreEqual(25, v2);

            Assert.IsTrue(CombatEffectExecutor.TryParseKeywordToken("【暴击提升】", 15.4, out string k3, out int v3));
            Assert.AreEqual("暴击提升", k3);
            Assert.AreEqual(15, v3);

            Assert.IsTrue(CombatEffectExecutor.TryParseKeywordToken("隐身", null, out string k4, out int v4));
            Assert.AreEqual("隐身", k4);
            Assert.AreEqual(0, v4);

            Assert.IsFalse(CombatEffectExecutor.TryParseKeywordToken(null, 10, out string k5, out int v5));
            Assert.AreEqual(string.Empty, k5);
            Assert.AreEqual(0, v5);

            Assert.IsFalse(CombatEffectExecutor.TryParseKeywordToken("  【】  ", 10, out string k6, out int v6));
            Assert.AreEqual(string.Empty, k6);
            Assert.AreEqual(0, v6);
        }

        [Test]
        public void CombatEffectExecutor_ApplyKeywordStatus_AppliesKnownSkipsDeadAndRejectsUnknown()
        {
            CharacterBase alive = CreateUnit("alive_1", TeamSide.Player, 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            CharacterBase dead = CreateUnit("dead_1", TeamSide.Player, 2, maxHp: 100, attack: 20, defense: 5, speed: 10);
            dead.TakeDamage(999);
            Assert.IsFalse(dead.IsAlive);

            var targets = new ICharacterBase[] { alive, dead, null };
            var appliedLog = new List<string>();

            bool critHandled = CombatEffectExecutor.ApplyKeywordStatus(
                targets,
                "【暴击提升-15】",
                fallbackValue: null,
                context: null,
                onApplied: (u, kw, raw, final) => appliedLog.Add($"{u.InstanceId}:{kw}:{raw}:{final}"));

            Assert.IsTrue(critHandled);
            Assert.AreEqual(0.15, alive.CritRate, 1e-9);
            Assert.AreEqual(0.0, dead.CritRate, 1e-9);
            Assert.AreEqual(1, appliedLog.Count);
            Assert.AreEqual("alive_1:暴击提升:15:15", appliedLog[0]);

            // 灵盾按最大生命值百分比折算，护盾按固定值施加
            Assert.IsTrue(CombatEffectExecutor.ApplyKeywordStatus(targets, "【护盾-20】"));
            Assert.AreEqual(20, alive.CurrentShield);
            Assert.AreEqual(0, dead.CurrentShield);

            // 生命提升与隐身
            Assert.IsTrue(CombatEffectExecutor.ApplyKeywordStatus(targets, "生命提升-20"));
            Assert.AreEqual(120, alive.MaxHp);
            Assert.IsTrue(CombatEffectExecutor.ApplyKeywordStatus(targets, "【隐身】"));
            Assert.IsTrue(alive.IsStealthed);
            Assert.IsFalse(dead.IsStealthed);

            // 未知词条返回 false 且不抛异常
            Assert.IsFalse(CombatEffectExecutor.ApplyKeywordStatus(targets, "【未知未来词条-99】"));
            Assert.IsFalse(CombatEffectExecutor.ApplyKeywordStatus(targets, "   "));
        }

        [Test]
        public void CombatEffectExecutor_AddShield_FixedAndMaxHpPercentBoundaries()
        {
            CharacterBase unit = CreateUnit("shield_u", TeamSide.Player, 1, maxHp: 200, attack: 20, defense: 5, speed: 10);
            int callbackCount = 0;

            Assert.AreEqual(0, CombatEffectExecutor.AddShield((ICharacterBase)null, 30));
            Assert.AreEqual(0, CombatEffectExecutor.AddShield(unit, 0));
            Assert.AreEqual(0, CombatEffectExecutor.AddShield(unit, -10));

            int fixedGained = CombatEffectExecutor.AddShield(unit, 25, (_, raw, gained) =>
            {
                callbackCount++;
                Assert.AreEqual(25, raw);
                Assert.AreEqual(25, gained);
            });
            Assert.AreEqual(25, fixedGained);
            Assert.AreEqual(25, unit.CurrentShield);
            Assert.AreEqual(1, callbackCount);

            // 支持小数比例（0.15）与百分数（10）两种输入格式
            int ratioGained = CombatEffectExecutor.AddShieldByMaxHpPercent(unit, 0.15);
            Assert.AreEqual(30, ratioGained);
            int percentGained = CombatEffectExecutor.AddShieldByMaxHpPercent(unit, 10.0);
            Assert.AreEqual(20, percentGained);
            Assert.AreEqual(75, unit.CurrentShield);

            Assert.AreEqual(0, CombatEffectExecutor.AddShieldByMaxHpPercent(unit, double.NaN));
            Assert.AreEqual(0, CombatEffectExecutor.AddShieldByMaxHpPercent(unit, -5.0));

            unit.TakeDamage(999);
            Assert.AreEqual(0, CombatEffectExecutor.AddShield(unit, 50));
        }

        [Test]
        public void CombatEffectExecutor_ModifyPoints_GainLossClampingAndBoundaries()
        {
            CharacterBase unit = CreateUnit("pts_u", TeamSide.Player, 1, maxHp: 100, attack: 20, defense: 5, speed: 10, maxUltimatePoints: 4);

            Assert.AreEqual(0, CombatEffectExecutor.ModifyPoints((ICharacterBase)null, 2));
            Assert.AreEqual(0, CombatEffectExecutor.ModifyPoints(unit, 0));

            int gained = CombatEffectExecutor.ModifyPoints(unit, 3);
            Assert.AreEqual(3, gained);
            Assert.AreEqual(3, unit.CurrentUltimatePoints);

            // 超过上限应夹紧
            int cappedGain = CombatEffectExecutor.ModifyPoints(unit, 5);
            Assert.AreEqual(1, cappedGain);
            Assert.AreEqual(4, unit.CurrentUltimatePoints);

            // 扣除返回负实际变化量
            int lost = CombatEffectExecutor.ModifyPoints(unit, -2);
            Assert.AreEqual(-2, lost);
            Assert.AreEqual(2, unit.CurrentUltimatePoints);

            // 扣除超过当前值应夹紧到 0
            int clampedLoss = CombatEffectExecutor.ModifyPoints(unit, -10);
            Assert.AreEqual(-2, clampedLoss);
            Assert.AreEqual(0, unit.CurrentUltimatePoints);

            unit.TakeDamage(999);
            Assert.AreEqual(0, CombatEffectExecutor.ModifyPoints(unit, 2));
        }

        [Test]
        public void CombatEffectExecutor_HealUnitAndDealDirectDamage_RespectShieldBypassAndLethal()
        {
            CharacterBase unit = CreateUnit("dmg_u", TeamSide.Enemy, 1, maxHp: 100, attack: 20, defense: 5, speed: 10);
            unit.GainShield(20);

            int observedRaw = 0;
            int observedAbsorbed = 0;
            int observedActual = 0;

            // 默认先由护盾吸收
            int hpDmg1 = CombatEffectExecutor.DealDirectDamage(unit, 35, bypassShield: false, onApplied: (_, raw, abs, act) =>
            {
                observedRaw = raw;
                observedAbsorbed = abs;
                observedActual = act;
            });
            Assert.AreEqual(15, hpDmg1);
            Assert.AreEqual(35, observedRaw);
            Assert.AreEqual(20, observedAbsorbed);
            Assert.AreEqual(15, observedActual);
            Assert.AreEqual(0, unit.CurrentShield);
            Assert.AreEqual(85, unit.CurrentHp);

            // 无视护盾直伤
            unit.GainShield(50);
            int hpDmg2 = CombatEffectExecutor.DealDirectDamage(unit, 25, bypassShield: true);
            Assert.AreEqual(25, hpDmg2);
            Assert.AreEqual(50, unit.CurrentShield);
            Assert.AreEqual(60, unit.CurrentHp);

            // 固定治疗与百分比治疗（上限夹紧）
            Assert.AreEqual(10, CombatEffectExecutor.HealUnit(unit, 10));
            Assert.AreEqual(70, unit.CurrentHp);
            Assert.AreEqual(20, CombatEffectExecutor.HealUnitByMaxHpPercent(unit, 20.0));
            Assert.AreEqual(90, unit.CurrentHp);
            Assert.AreEqual(10, CombatEffectExecutor.HealUnit(unit, 50));
            Assert.AreEqual(100, unit.CurrentHp);

            // 百分比直伤与边界校验
            Assert.AreEqual(0, CombatEffectExecutor.HealUnit(unit, -5));
            Assert.AreEqual(0, CombatEffectExecutor.DealDirectDamage(unit, 0));
            Assert.AreEqual(0, CombatEffectExecutor.DealDirectDamageByMaxHpPercent(unit, double.PositiveInfinity));

            int pctDmg = CombatEffectExecutor.DealDirectDamageByMaxHpPercent(unit, 0.30, bypassShield: true);
            Assert.AreEqual(30, pctDmg);
            Assert.AreEqual(70, unit.CurrentHp);

            // 致死后不再治疗或受伤
            int lethal = CombatEffectExecutor.DealDirectDamage(unit, 500, bypassShield: true);
            Assert.AreEqual(70, lethal);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0, CombatEffectExecutor.HealUnit(unit, 50));
            Assert.AreEqual(0, CombatEffectExecutor.DealDirectDamage(unit, 10));
        }

        // ==================================================================
        // 2. AttackRequest / AttackOutcome 字段完整性与默认值校验
        // ==================================================================

        [Test]
        public void AttackRequest_DefaultsDerivationAndDefensiveValidation_AreComplete()
        {
            CharacterBase attacker = CreateUnit("atk", TeamSide.Player, 1, maxHp: 100, attack: 25, defense: 5, speed: 12);
            CharacterBase target = CreateUnit("tgt", TeamSide.Enemy, 1, maxHp: 100, attack: 15, defense: 5, speed: 10);
            CharacterBase primary = CreateUnit("pri", TeamSide.Enemy, 2, maxHp: 100, attack: 15, defense: 5, speed: 10);

            // 最小构造默认值
            var basicReq = new AttackRequest(attacker, target);
            Assert.AreSame(attacker, basicReq.Attacker);
            Assert.AreSame(target, basicReq.Target);
            Assert.AreSame(target, basicReq.PrimaryTarget, "PrimaryTarget should default to Target.");
            Assert.AreEqual(AttackSkillKind.BasicAttack, basicReq.SkillKind);
            Assert.AreEqual(ElementType.None, basicReq.Element);
            Assert.AreEqual(1.0, basicReq.SkillMultiplier, 1e-9);
            Assert.IsTrue(basicReq.IsBasicAttack);
            Assert.IsFalse(basicReq.IsUltimate);
            Assert.IsFalse(basicReq.IsAssist);
            Assert.IsFalse(basicReq.IsSplash);
            Assert.IsFalse(basicReq.IsFocusRedirected);
            Assert.IsFalse(basicReq.GrantActorAttackPoints);
            Assert.AreEqual(0, basicReq.TurnSequenceInRound);
            Assert.AreEqual(string.Empty, basicReq.SourceLabel);
            Assert.AreEqual(0, basicReq.SourceTags.Count);

            // 完整构造 + 技能类型派生 + 来源标签防御性拷贝
            var mutableTags = new List<string> { "大招", "  ", "群攻" };
            var ultReq = new AttackRequest(
                attacker: attacker,
                target: target,
                primaryTarget: primary,
                skillKind: AttackSkillKind.Ultimate,
                element: ElementType.Pyro,
                skillMultiplier: 1.8,
                isSplash: true,
                sourceLabel: "StarBurst",
                sourceTags: mutableTags,
                isFocusRedirected: true,
                grantActorAttackPoints: false,
                turnSequenceInRound: 3);

            mutableTags.Add("篡改标签");

            Assert.AreSame(primary, ultReq.PrimaryTarget);
            Assert.AreEqual(AttackSkillKind.Ultimate, ultReq.SkillKind);
            Assert.AreEqual(ElementType.Pyro, ultReq.Element);
            Assert.AreEqual(1.8, ultReq.SkillMultiplier, 1e-9);
            Assert.IsFalse(ultReq.IsBasicAttack);
            Assert.IsTrue(ultReq.IsUltimate);
            Assert.IsFalse(ultReq.IsAssist);
            Assert.IsTrue(ultReq.IsSplash);
            Assert.IsTrue(ultReq.IsFocusRedirected);
            Assert.AreEqual(3, ultReq.TurnSequenceInRound);
            Assert.AreEqual("StarBurst", ultReq.SourceLabel);
            CollectionAssert.AreEqual(new[] { "大招", "群攻" }, ultReq.SourceTags);

            // 非法参数防御校验
            Assert.Throws<ArgumentOutOfRangeException>(() => new AttackRequest(attacker, target, skillMultiplier: -0.5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AttackRequest(attacker, target, skillMultiplier: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AttackRequest(attacker, target, element: (ElementType)999));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AttackRequest(attacker, target, skillKind: (AttackSkillKind)999));
        }

        [Test]
        public void AttackOutcome_DefaultsClampingAndStatusTagSnapshots_AreComplete()
        {
            AttackOutcome empty = AttackOutcome.Empty;
            Assert.IsNull(empty.Request);
            Assert.AreEqual(0, empty.RawDamage);
            Assert.AreEqual(0, empty.FinalDamage);
            Assert.IsFalse(empty.IsCrit);
            Assert.IsFalse(empty.IsBlocked);
            Assert.IsFalse(empty.IsPierced);
            Assert.AreEqual(0, empty.ShieldAbsorbed);
            Assert.AreEqual(0, empty.ActualHpDamage);
            Assert.AreEqual(0, empty.TargetRemainingHp);
            Assert.AreEqual(0, empty.TargetRemainingShield);
            Assert.AreEqual(ElementType.None, empty.AttackElement);
            Assert.AreEqual(ElementReactionType.None, empty.TriggeredReaction);
            Assert.IsFalse(empty.TargetDefeated);
            Assert.AreEqual(0, empty.AppliedStatusTags.Count);
            Assert.AreEqual(0, empty.ClearedStatusTags.Count);
            Assert.AreEqual(0, empty.TriggerTags.Count);

            var applied = new List<string> { "元素附着-火" };
            var cleared = new List<string> { "燃烧解除" };
            var triggers = new List<string> { "蒸发", "暴击" };

            var outcome = new AttackOutcome(
                request: null,
                rawDamage: 40,
                finalDamage: 60,
                isCrit: true,
                isBlocked: false,
                isPierced: true,
                shieldAbsorbed: 15,
                actualHpDamage: 45,
                targetRemainingHp: 55,
                targetRemainingShield: 0,
                attackElement: ElementType.Hydro,
                triggeredReaction: ElementReactionType.Vaporize,
                targetDefeated: false,
                appliedStatusTags: applied,
                clearedStatusTags: cleared,
                triggerTags: triggers);

            applied.Add("mutated");
            cleared.Add("mutated");
            triggers.Add("mutated");

            Assert.AreEqual(40, outcome.RawDamage);
            Assert.AreEqual(60, outcome.FinalDamage);
            Assert.IsTrue(outcome.IsCrit);
            Assert.IsFalse(outcome.IsBlocked);
            Assert.IsTrue(outcome.IsPierced);
            Assert.AreEqual(15, outcome.ShieldAbsorbed);
            Assert.AreEqual(45, outcome.ActualHpDamage);
            Assert.AreEqual(55, outcome.TargetRemainingHp);
            Assert.AreEqual(ElementType.Hydro, outcome.AttackElement);
            Assert.AreEqual(ElementReactionType.Vaporize, outcome.TriggeredReaction);
            CollectionAssert.AreEqual(new[] { "元素附着-火" }, outcome.AppliedStatusTags);
            CollectionAssert.AreEqual(new[] { "燃烧解除" }, outcome.ClearedStatusTags);
            CollectionAssert.AreEqual(new[] { "蒸发", "暴击" }, outcome.TriggerTags);

            // 负数伤害/护盾安全夹紧到 0
            var clamped = new AttackOutcome(rawDamage: -5, finalDamage: -10, shieldAbsorbed: -3, actualHpDamage: -2);
            Assert.AreEqual(0, clamped.RawDamage);
            Assert.AreEqual(0, clamped.FinalDamage);
            Assert.AreEqual(0, clamped.ShieldAbsorbed);
            Assert.AreEqual(0, clamped.ActualHpDamage);
        }

        // ==================================================================
        // 3. 重构后 RoomRuleDispatcher 与 RelicEffectDispatcher 共存一致性
        // ==================================================================

        [Test]
        public void RefactoredDispatchers_CoexistOnSharedBusAndBattlePipeline_WithConsistentBehavior()
        {
            var diagnostics = new List<string>();
            var sharedBus = new CombatEffectHookBus(strictMode: false, diagnosticSink: diagnostics.Add);
            var roomDispatcher = new RoomRuleDispatcher(diagnostics.Add);

            var roomRules = new[]
            {
                new CombatRoomRuleDefinition(
                    ruleId: "rule_enemy_hp_shield",
                    displayName: "壁垒矩阵",
                    trigger: CombatTriggerTiming.OnBattleStart,
                    effectKind: RoomRuleEffectKind.GrantKeywords,
                    targetScope: "AllAliveEnemies",
                    keywords: new[] { "生命提升-20", "护盾-30" }),
                new CombatRoomRuleDefinition(
                    ruleId: "rule_enemy_round_dmg",
                    displayName: "脉冲灼伤",
                    trigger: CombatTriggerTiming.OnFullRoundStart,
                    effectKind: RoomRuleEffectKind.DamagePercent,
                    targetScope: "AllAliveEnemies",
                    value: 10)
            };

            IReadOnlyList<string> roomHookIds = roomDispatcher.RegisterRules(sharedBus, roomRules, basePriority: 0);
            Assert.AreEqual(2, roomHookIds.Count);
            Assert.AreEqual("room_rule:rule_enemy_hp_shield", roomHookIds[0]);

            var customRelic = new RelicDefinition(
                "relic_t45_combo",
                "星枢核心",
                "开战赋予友方暴击提升、护盾与能量点数",
                "【暴击提升-15】",
                RarityTier.ThreeStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        "crit_up",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【暴击提升-15】",
                        value: 15),
                    new RelicEffectEntry(
                        "start_shield",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.AddShield,
                        value: 25),
                    new RelicEffectEntry(
                        "start_points",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.ModifyPoints,
                        value: 2),
                    new RelicEffectEntry(
                        "future_unknown",
                        CombatTriggerTiming.OnBattleStart,
                        CombatTargetSelector.AllAliveAllies,
                        RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【未实现测试词条-5】")
                });

            var pipeline = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new FixedRandomSource(99));
            pipeline.SetEffectHookBus(sharedBus);

            CharacterBase ally = CreateUnit("p1", TeamSide.Player, 1, maxHp: 120, attack: 30, defense: 5, speed: 20);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 100, attack: 15, defense: 5, speed: 10);

            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { customRelic });

            // 战前房间规则与遗物效果均已生效且互不干扰
            Assert.AreEqual(120, enemy.MaxHp, "Room rule 生命提升-20 should raise enemy MaxHp from 100 to 120.");
            Assert.AreEqual(30, enemy.CurrentShield, "Room rule 护盾-30 should grant enemy 30 shield.");

            Assert.AreEqual(0.15, ally.CritRate, 1e-9, "Relic 暴击提升-15 should apply to ally.");
            Assert.AreEqual(25, ally.CurrentShield, "Relic AddShield should grant ally 25 shield.");
            Assert.AreEqual(2, ally.CurrentUltimatePoints, "Relic ModifyPoints should grant ally +2 points.");

            // 推进 1 个大回合，验证拆解后的 BattlePipeline 四部分（主循环/攻击执行/元素状态/目标与钩子）完整闭环
            bool stepped = pipeline.StepRound();
            Assert.IsTrue(stepped);
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.GreaterOrEqual(pipeline.ActionLog.Count, 1);
            Assert.Greater(pipeline.CombatEvents.Count, 0);
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide side,
            int slotIndex,
            int maxHp,
            int attack,
            int defense,
            int speed,
            int maxUltimatePoints = 5)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slotIndex,
                randomSource: new FixedRandomSource(0),
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                critDamageBonus: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }
    }
}
