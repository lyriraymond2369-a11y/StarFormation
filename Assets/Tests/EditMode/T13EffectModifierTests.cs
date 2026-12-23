using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T13 效果模块化骨架与 4 项核心乘区词条（kw_dmg_up / kw_dmg_down / kw_dmg_taken_up / kw_dmg_taken_down）
    /// EditMode 单元测试与 BattlePipeline 集成回归验证。
    /// </summary>
    [TestFixture]
    public class T13EffectModifierTests
    {
        private static CharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slot,
            int maxHp = 200,
            int atk = 50,
            int def = 10,
            int spd = 10)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd);
        }

        [Test]
        public void CoreDamageDefinitions_MatchKeywordCatalog_AllFourCoreKeywordsPresent()
        {
            IReadOnlyDictionary<string, EffectDefinition> defs = EffectDefinition.CreateCoreDamageDefinitions();

            Assert.AreEqual(4, defs.Count);
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.DamageUp));
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.DamageDown));
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.DamageTakenUp));
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.DamageTakenDown));

            Assert.AreEqual("伤害提升", defs[KeywordEffectIds.DamageUp].DisplayName);
            Assert.AreEqual(DamageModifierChannel.OutgoingDamage, defs[KeywordEffectIds.DamageUp].Channel);
            Assert.IsTrue(defs[KeywordEffectIds.DamageUp].IsStackable);

            Assert.AreEqual("伤害降低", defs[KeywordEffectIds.DamageDown].DisplayName);
            Assert.AreEqual(DamageModifierChannel.OutgoingDamage, defs[KeywordEffectIds.DamageDown].Channel);

            Assert.AreEqual("受伤提升", defs[KeywordEffectIds.DamageTakenUp].DisplayName);
            Assert.AreEqual(DamageModifierChannel.IncomingDamage, defs[KeywordEffectIds.DamageTakenUp].Channel);

            Assert.AreEqual("受伤降低", defs[KeywordEffectIds.DamageTakenDown].DisplayName);
            Assert.AreEqual(DamageModifierChannel.IncomingDamage, defs[KeywordEffectIds.DamageTakenDown].Channel);
        }

        [Test]
        public void KeywordDamageUp_IncreasesAttackerOutgoingDamage_AndSupportsStacking()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.25, stacks: 2); // +50%
            resolver.AddModifier(KeywordDamageModifier.DamageUp("p1", 0.30, stacks: 1)); // +30% => total +80%

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.IsTrue(result.HasModifiersApplied);
            Assert.AreEqual(0.80, result.OutgoingBonusPercent, 1e-9);
            Assert.AreEqual(1.80, result.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(1.00, result.IncomingMultiplier, 1e-9);
            Assert.AreEqual(1.80, result.NetMultiplier, 1e-9);
            Assert.AreEqual(180, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "伤害提升" }, result.AppliedTags);

            // When p1 is defender, kw_dmg_up on p1 must NOT apply
            DamageResolutionResult reverse = resolver.ResolveDamage(defender, attacker, baseDamage: 100);
            Assert.IsFalse(reverse.HasModifiersApplied);
            Assert.AreEqual(100, reverse.FinalDamage);
        }

        [Test]
        public void KeywordDamageDown_DecreasesAttackerOutgoingDamage_AndSupportsStacking()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageDown, "p1", 0.15, stacks: 2); // -30%

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.IsTrue(result.HasModifiersApplied);
            Assert.AreEqual(0.30, result.OutgoingReductionPercent, 1e-9);
            Assert.AreEqual(0.70, result.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(70, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "伤害降低" }, result.AppliedTags);
        }

        [Test]
        public void KeywordDamageTakenUp_IncreasesDefenderIncomingDamage_AndSupportsStacking()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 0.40, stacks: 2); // +80%

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 50);

            Assert.IsTrue(result.HasModifiersApplied);
            Assert.AreEqual(0.80, result.IncomingBonusPercent, 1e-9);
            Assert.AreEqual(1.80, result.IncomingMultiplier, 1e-9);
            Assert.AreEqual(90, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "受伤提升" }, result.AppliedTags);

            // When e1 is attacker, kw_dmg_taken_up on e1 must NOT apply
            DamageResolutionResult reverse = resolver.ResolveDamage(defender, attacker, baseDamage: 50);
            Assert.IsFalse(reverse.HasModifiersApplied);
            Assert.AreEqual(50, reverse.FinalDamage);
        }

        [Test]
        public void KeywordDamageTakenDown_DecreasesDefenderIncomingDamage_AndSupportsStacking()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            resolver.AddModifier(KeywordDamageModifier.DamageTakenDown("e1", 0.10, stacks: 3)); // -30%

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.IsTrue(result.HasModifiersApplied);
            Assert.AreEqual(0.30, result.IncomingReductionPercent, 1e-9);
            Assert.AreEqual(0.70, result.IncomingMultiplier, 1e-9);
            Assert.AreEqual(70, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "受伤降低" }, result.AppliedTags);
        }

        [Test]
        public void SameChannelStackingAndOpposingModifiers_NetAdditively()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            // 同类正负抵消：伤害提升 +80% 与 伤害降低 -30% 同属攻击方乘区，按加法合并为 1 + 0.80 - 0.30 = 1.50
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.40, stacks: 2); // +80%
            resolver.AddKeywordEffect(KeywordEffectIds.DamageDown, "p1", 0.10, stacks: 3); // -30%

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(0.80, result.OutgoingBonusPercent, 1e-9);
            Assert.AreEqual(0.30, result.OutgoingReductionPercent, 1e-9);
            Assert.AreEqual(1.50, result.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(1.00, result.IncomingMultiplier, 1e-9);
            Assert.AreEqual(1.50, result.NetMultiplier, 1e-9);
            Assert.AreEqual(150, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "伤害提升", "伤害降低" }, result.AppliedTags);
        }

        [Test]
        public void AllFourKeywordsCombined_ComputeTwoBucketNetMultiplierCorrectly()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            // Outgoing bucket: 1 + 0.80 - 0.30 = 1.50
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.80);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageDown, "p1", 0.30);
            // Incoming bucket: 1 + 0.50 - 0.20 = 1.30
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 0.50);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenDown, "e1", 0.20);

            // Net multiplier: 1.50 * 1.30 = 1.95 => 100 * 1.95 = 195
            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(1.50, result.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(1.30, result.IncomingMultiplier, 1e-9);
            Assert.AreEqual(1.95, result.NetMultiplier, 1e-9);
            Assert.AreEqual(195, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "伤害提升", "伤害降低", "受伤提升", "受伤降低" }, result.AppliedTags);
        }

        [Test]
        public void ExcessiveDamageReduction_ClampsMultiplierToZero_NeverProducesNegativeDamage()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            // Case 1: Outgoing reduction > 100%, even with defender kw_dmg_taken_up
            var resolver1 = new EffectResolver();
            resolver1.AddKeywordEffect(KeywordEffectIds.DamageDown, "p1", 0.60, stacks: 3); // -180% -> clamped to 0.0
            resolver1.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 1.00); // +100% -> 2.0
            DamageResolutionResult res1 = resolver1.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(0.0, res1.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(2.0, res1.IncomingMultiplier, 1e-9);
            Assert.AreEqual(0.0, res1.NetMultiplier, 1e-9);
            Assert.AreEqual(0, res1.FinalDamage);

            // Case 2: Incoming reduction > 100%, even with attacker kw_dmg_up
            var resolver2 = new EffectResolver();
            resolver2.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 1.50); // +150% -> 2.5
            resolver2.AddKeywordEffect(KeywordEffectIds.DamageTakenDown, "e1", 0.50, stacks: 3); // -150% -> clamped to 0.0
            DamageResolutionResult res2 = resolver2.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(2.5, res2.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(0.0, res2.IncomingMultiplier, 1e-9);
            Assert.AreEqual(0.0, res2.NetMultiplier, 1e-9);
            Assert.AreEqual(0, res2.FinalDamage);

            // Case 3: Exact 100% reduction boundary (>= 100%) must clamp to 0, never negative
            var resolver3 = new EffectResolver();
            resolver3.AddKeywordEffect(KeywordEffectIds.DamageDown, "p1", 0.50, stacks: 2); // -100% exactly
            DamageResolutionResult res3 = resolver3.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(0.0, res3.OutgoingMultiplier, 1e-9);
            Assert.AreEqual(0.0, res3.NetMultiplier, 1e-9);
            Assert.AreEqual(0, res3.FinalDamage);
            Assert.GreaterOrEqual(res3.FinalDamage, 0);

            var resolver4 = new EffectResolver();
            resolver4.AddKeywordEffect(KeywordEffectIds.DamageTakenDown, "e1", 1.00); // -100% exactly
            DamageResolutionResult res4 = resolver4.ResolveDamage(attacker, defender, baseDamage: 100);

            Assert.AreEqual(0.0, res4.IncomingMultiplier, 1e-9);
            Assert.AreEqual(0.0, res4.NetMultiplier, 1e-9);
            Assert.AreEqual(0, res4.FinalDamage);
            Assert.GreaterOrEqual(res4.FinalDamage, 0);
        }

        [Test]
        public void ZeroBaseDamage_RemainsZero_EvenWithLargeDamageUpModifiers()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 2.00);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 2.00);

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 0);

            Assert.AreEqual(0, result.FinalDamage);
            Assert.AreEqual(9.0, result.NetMultiplier, 1e-9);
        }

        [Test]
        public void WithAddedStacks_ReturnsNewImmutableModifier_AndAccumulatesCorrectly()
        {
            var baseMod = KeywordDamageModifier.DamageUp("p1", 0.20, stacks: 1);
            var stacked = baseMod.WithAddedStacks(2);

            Assert.AreEqual(1, baseMod.Stacks);
            Assert.AreEqual(0.20, baseMod.TotalPercent, 1e-9);
            Assert.AreEqual(3, stacked.Stacks);
            Assert.AreEqual(0.60, stacked.TotalPercent, 1e-9);
        }

        [Test]
        public void EffectResolver_SupportsCustomModifierAndPriorityOrder()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);
            var executionOrder = new List<string>();

            var resolver = new EffectResolver();
            resolver.AddModifier(new RecordingModifier("late", "后置效果", priority: 10, 0.10, executionOrder));
            resolver.AddModifier(new RecordingModifier("early", "前置效果", priority: -5, 0.20, executionOrder));
            resolver.AddModifier(new RecordingModifier("mid_a", "中置A", priority: 0, 0.05, executionOrder));
            resolver.AddModifier(new RecordingModifier("mid_b", "中置B", priority: 0, 0.05, executionOrder));

            DamageResolutionResult result = resolver.ResolveDamage(attacker, defender, baseDamage: 100);

            CollectionAssert.AreEqual(new[] { "early", "mid_a", "mid_b", "late" }, executionOrder);
            Assert.AreEqual(140, result.FinalDamage);
            CollectionAssert.AreEqual(new[] { "前置效果", "中置A", "中置B", "后置效果" }, result.AppliedTags);
        }

        [Test]
        public void EffectResolver_ManagementMethods_RemoveAndClearWorkProperly()
        {
            var attacker = CreateUnit("p1", TeamSide.Player, 1);
            var defender = CreateUnit("e1", TeamSide.Enemy, 1);

            var resolver = new EffectResolver();
            var m1 = resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.50);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 0.50);

            Assert.AreEqual(2, resolver.Count);
            Assert.IsTrue(resolver.RemoveModifier(m1));
            Assert.AreEqual(1, resolver.Count);

            DamageResolutionResult afterRemoveOne = resolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(150, afterRemoveOne.FinalDamage);

            int removedForE1 = resolver.RemoveModifiersForUnit("e1");
            Assert.AreEqual(1, removedForE1);
            Assert.AreEqual(0, resolver.Count);

            DamageResolutionResult afterClear = resolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(100, afterClear.FinalDamage);
            Assert.IsFalse(afterClear.HasModifiersApplied);
        }

        [Test]
        public void BattlePipeline_EmptyEffectResolver_IsBitForBitIdenticalToNullResolver()
        {
            var p1A = CreateUnit("p1", TeamSide.Player, 1, maxHp: 120, atk: 35, def: 10, spd: 12);
            var e1A = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 120, atk: 30, def: 8, spd: 10);
            var legacyPipeline = new BattlePipeline();
            legacyPipeline.Initialize(new[] { p1A }, new[] { e1A });
            BattleResult legacyResult = legacyPipeline.RunToEnd();

            var p1B = CreateUnit("p1", TeamSide.Player, 1, maxHp: 120, atk: 35, def: 10, spd: 12);
            var e1B = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 120, atk: 30, def: 8, spd: 10);
            var emptyResolverPipeline = new BattlePipeline(
                GameConfig.Default,
                null,
                null,
                null,
                new EffectResolver());
            emptyResolverPipeline.Initialize(new[] { p1B }, new[] { e1B });
            BattleResult newResult = emptyResolverPipeline.RunToEnd();

            Assert.AreEqual(legacyResult.Outcome, newResult.Outcome);
            Assert.AreEqual(legacyResult.TotalRounds, newResult.TotalRounds);
            Assert.AreEqual(legacyResult.PlayerTurns, newResult.PlayerTurns);
            Assert.AreEqual(legacyResult.EnemyTurns, newResult.EnemyTurns);
            Assert.AreEqual(legacyResult.ActionLog.Count, newResult.ActionLog.Count);
            Assert.AreEqual(p1A.CurrentHp, p1B.CurrentHp);
            Assert.AreEqual(e1A.CurrentHp, e1B.CurrentHp);

            for (int i = 0; i < legacyResult.ActionLog.Count; i++)
            {
                Assert.AreEqual(legacyResult.ActionLog[i].RawDamage, newResult.ActionLog[i].RawDamage);
                Assert.AreEqual(legacyResult.ActionLog[i].ActualDamage, newResult.ActionLog[i].ActualDamage);
                Assert.AreEqual(legacyResult.ActionLog[i].TargetRemainingHp, newResult.ActionLog[i].TargetRemainingHp);
            }
        }

        [Test]
        public void BattlePipeline_WithFourKeywordModifiers_AppliesRealDamageAndRecordsTags()
        {
            // Base damage: p1->e1 = 50 - 10 = 40; e1->p1 = 40 - 10 = 30
            var p1 = CreateUnit("p1", TeamSide.Player, 1, maxHp: 300, atk: 50, def: 10, spd: 15);
            var e1 = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 300, atk: 40, def: 10, spd: 10);

            var resolver = new EffectResolver();
            // p1 attacks e1: outgoing 1 + 0.50 = 1.50, incoming 1 + 0.25 = 1.25 => 40 * 1.875 = 75
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.50);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenUp, "e1", 0.25);

            // e1 attacks p1: outgoing 1 - 0.20 = 0.80, incoming 1 - 0.50 = 0.50 => 30 * 0.40 = 12
            resolver.AddKeywordEffect(KeywordEffectIds.DamageDown, "e1", 0.20);
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenDown, "p1", 0.50);

            var pipeline = new BattlePipeline(GameConfig.Default, null, null, null, resolver);
            pipeline.Initialize(new[] { p1 }, new[] { e1 });

            bool stepped = pipeline.StepRound();
            Assert.IsTrue(stepped);
            Assert.AreEqual(2, pipeline.ActionLog.Count);

            // Turn 1: p1 -> e1
            BattleActionRecord playerAction = pipeline.ActionLog[0];
            Assert.AreEqual(75, playerAction.RawDamage);
            Assert.AreEqual(75, playerAction.ActualDamage);
            Assert.AreEqual(225, e1.CurrentHp);
            CollectionAssert.Contains(playerAction.TriggerTags, "伤害提升");
            CollectionAssert.Contains(playerAction.TriggerTags, "受伤提升");

            // Turn 2: e1 -> p1
            BattleActionRecord enemyAction = pipeline.ActionLog[1];
            Assert.AreEqual(12, enemyAction.RawDamage);
            Assert.AreEqual(12, enemyAction.ActualDamage);
            Assert.AreEqual(288, p1.CurrentHp);
            CollectionAssert.Contains(enemyAction.TriggerTags, "伤害降低");
            CollectionAssert.Contains(enemyAction.TriggerTags, "受伤降低");
        }

        [Test]
        public void BattlePipeline_OverStackedDamageTakenDown_ClampsToZeroAndNeverHealsTarget()
        {
            var p1 = CreateUnit("p1", TeamSide.Player, 1, maxHp: 100, atk: 50, def: 10, spd: 15);
            var e1 = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 100, atk: 20, def: 10, spd: 10);
            // Pre-damage e1 to verify it does not heal when hit by 0-clamped damage
            e1.TakeDamage(20);
            Assert.AreEqual(80, e1.CurrentHp);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageTakenDown, "e1", 0.80, stacks: 2); // -160% -> 0.0

            var pipeline = new BattlePipeline(GameConfig.Default, null, null, null, resolver);
            pipeline.Initialize(new[] { p1 }, new[] { e1 });
            pipeline.StepRound();

            BattleActionRecord hit = pipeline.ActionLog[0];
            Assert.AreEqual(0, hit.RawDamage);
            Assert.AreEqual(0, hit.ActualDamage);
            Assert.AreEqual(CombatEventKind.ZeroDamage, hit.EventKind);
            Assert.AreEqual(80, e1.CurrentHp);
        }

        [Test]
        public void BattlePipeline_CombinesBuffHookAndEffectResolver_Harmoniously()
        {
            // Base damage: 50 - 10 = 40; FirstMoverStrikeBonus (+10) => 50; kw_dmg_up (+50%) => 75
            var buffDef = new BuffDefinition(
                buffId: "test_first_strike",
                displayName: "先手突袭",
                effectType: BuffEffectType.FirstMoverStrikeBonus,
                value: 10,
                description: "test");
            var buffSystem = new BuffSystem(new[] { buffDef });
            buffSystem.RollChoices(1);
            Assert.IsTrue(buffSystem.ApplyChoice("test_first_strike"));
            var buffHook = new BattleBuffRuntime(buffSystem);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "p1", 0.50);

            var p1 = CreateUnit("p1", TeamSide.Player, 1, maxHp: 200, atk: 50, def: 10, spd: 20);
            var e1 = CreateUnit("e1", TeamSide.Enemy, 1, maxHp: 200, atk: 20, def: 10, spd: 10);

            var pipeline = new BattlePipeline(GameConfig.Default, null, null, buffHook, resolver);
            pipeline.Initialize(new[] { p1 }, new[] { e1 });
            pipeline.StepRound();

            BattleActionRecord hit = pipeline.ActionLog[0];
            Assert.AreEqual(75, hit.RawDamage);
            Assert.AreEqual(75, hit.ActualDamage);
            CollectionAssert.Contains(hit.TriggerTags, "先手突袭");
            CollectionAssert.Contains(hit.TriggerTags, "伤害提升");
        }

        [Test]
        public void GuardClauses_RejectInvalidInputs()
        {
            Assert.Throws<ArgumentException>(() => KeywordDamageModifier.FromKeywordId("kw_unknown", "p1", 0.2));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.DamageUp("p1", -0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.DamageUp("p1", double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.DamageUp("p1", double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.DamageUp("p1", 0.2, stacks: 0));
            Assert.Throws<ArgumentException>(() => KeywordDamageModifier.DamageUp(" ", 0.2));
        }

        [Test]
        public void CoreEffectsNamespace_HasNoPublicMutableFields_AndNoUnityEngineReferences()
        {
            Assembly coreAssembly = typeof(EffectResolver).Assembly;
            AssemblyName[] referenced = coreAssembly.GetReferencedAssemblies();
            Assert.IsFalse(
                referenced.Any(a => a.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)),
                "StarGrid.Core must remain free of UnityEngine references.");

            Type[] effectTypes = coreAssembly.GetTypes()
                .Where(t => t.Namespace == "StarGrid.Core.Effects" && t.IsPublic && !t.IsEnum)
                .ToArray();

            Assert.IsNotEmpty(effectTypes);
            foreach (Type type in effectTypes)
            {
                FieldInfo[] publicMutableFields = type
                    .GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .Where(f => !f.IsLiteral && !f.IsInitOnly)
                    .ToArray();

                Assert.IsEmpty(
                    publicMutableFields,
                    $"Type '{type.FullName}' should not expose public mutable fields.");
            }
        }

        private sealed class RecordingModifier : IEffectModifier
        {
            private readonly string _id;
            private readonly string _name;
            private readonly int _priority;
            private readonly double _bonus;
            private readonly List<string> _log;

            public string EffectId => _id;
            public string DisplayName => _name;
            public int Priority => _priority;

            public RecordingModifier(string id, string name, int priority, double bonus, List<string> log)
            {
                _id = id;
                _name = name;
                _priority = priority;
                _bonus = bonus;
                _log = log;
            }

            public bool AppliesTo(DamageModifierContext context)
            {
                return context != null;
            }

            public void Apply(DamageModifierContext context)
            {
                _log.Add(_id);
                context.AddDamageUpPercent(_bonus, _name);
            }
        }
    }
}
