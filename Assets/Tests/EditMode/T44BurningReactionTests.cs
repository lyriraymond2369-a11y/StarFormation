using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T44 新增【燃烧】元素反应（火+草，可逆向）EditMode 验收测试：
    /// 1. Pyro+Dendro 与 Dendro+Pyro 双向触发校验及枚举工具；
    /// 2. 每个完整小回合结束扣除最大生命值 5%（向下取整，最低 1 点）及致死阵亡流程；
    /// 3. 受到水（Hydro）或冰（Cryo）元素附着/攻击立刻解除【燃烧】；
    /// 4. 新的完整大回合开始时（OnFullRoundStart）自动解除【燃烧】；
    /// 5. kw_burning.json 加载、KeywordCatalog 一致性与 CharacterKeywordAuditor 审计通过；
    /// 6. ElementReactionVfx / StatusEffectVfx / UnitSlotView【燃烧】视觉与状态徽标。
    /// </summary>
    [TestFixture]
    public sealed class T44BurningReactionTests
    {
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");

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

        [TearDown]
        public void TearDown()
        {
            KeywordCatalog.ResetDefault();
        }

        [Test]
        public void ElementReactionResolver_PyroAndDendro_TriggersBurningBidirectionally()
        {
            Assert.AreEqual(
                ElementReactionType.Burning,
                ElementReactionResolver.ResolveReaction(ElementType.Pyro, ElementType.Dendro));
            Assert.AreEqual(
                ElementReactionType.Burning,
                ElementReactionResolver.ResolveReaction(ElementType.Dendro, ElementType.Pyro));
            Assert.AreEqual(
                ElementReactionType.Burning,
                ElementReactionResolver.Default.Resolve(ElementType.Pyro, ElementType.Dendro));
            Assert.AreEqual(
                ElementReactionType.Burning,
                ElementReactionResolver.Default.Resolve(ElementType.Dendro, ElementType.Pyro));

            Assert.IsTrue(ElementReactionTypeUtility.IsDefined(ElementReactionType.Burning));
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined((ElementReactionType)11));
            Assert.IsFalse(ElementReactionTypeUtility.IsDefined((ElementReactionType)12));
            Assert.DoesNotThrow(() => ElementReactionTypeUtility.Validate(ElementReactionType.Burning, "reaction"));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementReactionTypeUtility.Validate((ElementReactionType)12, "reaction"));
            Assert.AreEqual("燃烧", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Burning));
        }

        [Test]
        public void CalculateBurningDamage_FloorsFivePercentMaxHp_WithMinimumOne()
        {
            Assert.AreEqual(0, ElementReactionResolver.CalculateBurningDamage(0));
            Assert.AreEqual(0, ElementReactionResolver.CalculateBurningDamage(-10));
            Assert.AreEqual(1, ElementReactionResolver.CalculateBurningDamage(1));
            Assert.AreEqual(1, ElementReactionResolver.CalculateBurningDamage(19));
            Assert.AreEqual(1, ElementReactionResolver.CalculateBurningDamage(20));
            Assert.AreEqual(1, ElementReactionResolver.CalculateBurningDamage(39));
            Assert.AreEqual(2, ElementReactionResolver.CalculateBurningDamage(40));
            Assert.AreEqual(4, ElementReactionResolver.CalculateBurningDamage(99));
            Assert.AreEqual(5, ElementReactionResolver.CalculateBurningDamage(100));
            Assert.AreEqual(10, ElementReactionResolver.CalculateBurningDamage(215));
        }

        [Test]
        public void BattlePipeline_PyroHittingDendroAndDendroHittingPyro_BothApplyNonStackableBurning()
        {
            // 1) 火打草附着 -> 触发燃烧
            CharacterBase pyroAttacker = CreateElementUnit("pyro_atk", TeamSide.Player, 1, ElementType.Pyro, maxHp: 300, attack: 10, defense: 0, speed: 30);
            CharacterBase targetA = CreateElementUnit("target_a", TeamSide.Enemy, 1, ElementType.None, maxHp: 200, attack: 1, defense: 0, speed: 10);
            targetA.ApplyElementAttachment(ElementType.Dendro);

            var pipelineA = CreateDeterministicPipeline();
            pipelineA.Initialize(new[] { pyroAttacker }, new[] { targetA });
            pipelineA.StepRound();

            Assert.IsTrue(targetA.IsBurning, "火攻击草附着目标应施加【燃烧】状态。");
            Assert.IsTrue(
                pipelineA.CombatEvents.Any(e => e.ReactionType == ElementReactionType.Burning && e.TargetId == targetA.InstanceId),
                "战斗事件流中应记录燃烧反应事件。");

            // 2) 草打火附着 -> 逆向触发燃烧
            CharacterBase dendroAttacker = CreateElementUnit("dendro_atk", TeamSide.Player, 1, ElementType.Dendro, maxHp: 300, attack: 10, defense: 0, speed: 30);
            CharacterBase targetB = CreateElementUnit("target_b", TeamSide.Enemy, 1, ElementType.None, maxHp: 200, attack: 1, defense: 0, speed: 10);
            targetB.ApplyElementAttachment(ElementType.Pyro);

            var pipelineB = CreateDeterministicPipeline();
            pipelineB.Initialize(new[] { dendroAttacker }, new[] { targetB });
            pipelineB.StepRound();

            Assert.IsTrue(targetB.IsBurning, "草攻击火附着目标应逆向施加【燃烧】状态。");

            // 不可叠加：重复调用 ApplyBurning 仅触发一次状态变化事件
            int changeCount = 0;
            CharacterBase unit = CreateElementUnit("idempotent", TeamSide.Enemy, 2, ElementType.None, maxHp: 100, attack: 1, defense: 0, speed: 10);
            unit.BurningStateChanged += (_, _) => changeCount++;
            unit.ApplyBurning();
            unit.ApplyBurning();
            Assert.IsTrue(unit.IsBurning);
            Assert.AreEqual(1, changeCount, "重复施加【燃烧】不应叠加或重复派发变更事件。");
        }

        [Test]
        public void BattlePipeline_BurningTicksFivePercentMaxHp_AtEveryFullMinorTurnEnd_AndHandlesLethal()
        {
            // maxHp = 215 -> floor(215 * 5 / 100) = 10 点/完整小回合
            // 1 个大回合有 2 次出手（己方 1 次 + 敌方 1 次）：
            // 第 1 小回合：己方火攻命中草附着敌方 -> 伤害 10 + 施加燃烧 -> 第 1 小回合结束燃烧扣 10 点；
            // 第 2 小回合：敌方普攻 -> 第 2 小回合结束燃烧再扣 10 点。
            CharacterBase pyroAttacker = CreateElementUnit("pyro_1", TeamSide.Player, 1, ElementType.Pyro, maxHp: 300, attack: 10, defense: 0, speed: 30);
            CharacterBase enemy = CreateElementUnit("enemy_1", TeamSide.Enemy, 1, ElementType.None, maxHp: 215, attack: 5, defense: 0, speed: 10);
            enemy.ApplyElementAttachment(ElementType.Dendro);

            var pipeline = CreateDeterministicPipeline();
            pipeline.Initialize(new[] { pyroAttacker }, new[] { enemy });
            pipeline.StepRound();

            List<BattleCombatEvent> burnTicks = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Attack
                    && e.ReactionType == ElementReactionType.Burning
                    && e.IsReactionSecondary
                    && e.TargetId == enemy.InstanceId)
                .ToList();

            Assert.AreEqual(2, burnTicks.Count, "1 个大回合内双方各出手 1 次，应结算 2 次完整小回合燃烧扣血。");
            Assert.AreEqual(10, burnTicks[0].FinalAmount, "215 最大生命值 5% 向下取整应为 10 点。");
            Assert.AreEqual(10, burnTicks[1].FinalAmount, "第二次完整小回合结算同样应扣除 10 点。");
            Assert.AreEqual(215 - 10 - 10 - 10, enemy.CurrentHp, "敌方剩余血量应精确扣除普攻 10 + 两次燃烧各 10。");

            // 致死与最低 1 点边界：maxHp = 15 (5% = 0.75 -> 最低 1 点)，攻击后剩 1 HP，本小回合结束燃烧扣 1 点致死
            CharacterBase lowAtkPyro = CreateElementUnit("pyro_2", TeamSide.Player, 1, ElementType.Pyro, maxHp: 200, attack: 14, defense: 0, speed: 30);
            CharacterBase fragileEnemy = CreateElementUnit("fragile_1", TeamSide.Enemy, 1, ElementType.None, maxHp: 15, attack: 1, defense: 0, speed: 10);
            fragileEnemy.ApplyElementAttachment(ElementType.Dendro);

            var lethalPipeline = CreateDeterministicPipeline();
            lethalPipeline.Initialize(new[] { lowAtkPyro }, new[] { fragileEnemy });
            lethalPipeline.StepRound();

            Assert.IsFalse(fragileEnemy.IsAlive, "燃烧扣血致死应正常走阵亡流程。");
            Assert.IsFalse(fragileEnemy.IsBurning, "阵亡后【燃烧】状态应自动清除。");
            Assert.AreEqual(BattleOutcome.PlayerWin, lethalPipeline.Outcome);
            Assert.IsTrue(
                lethalPipeline.CombatEvents.Any(e => e.EventKind == CombatEventKind.UnitDefeated
                    && e.TargetId == fragileEnemy.InstanceId
                    && e.ReactionType == ElementReactionType.Burning),
                "燃烧致死应派发带 Burning 标记的 UnitDefeated 事件。");
        }

        [Test]
        public void Burning_ExtinguishedImmediately_ByHydroOrCryoAttachment()
        {
            // 1) 直接附着水 / 冰：立刻解除燃烧；水正常写入附着，冰不写入附着（遵循 T21.1）
            CharacterBase unitHydro = CreateElementUnit("u_hydro", TeamSide.Enemy, 1, ElementType.None, maxHp: 100, attack: 1, defense: 0, speed: 10);
            unitHydro.ApplyBurning();
            Assert.IsTrue(unitHydro.IsBurning);
            unitHydro.ApplyElementAttachment(ElementType.Hydro);
            Assert.IsFalse(unitHydro.IsBurning, "受到水元素附着时应立刻解除【燃烧】。");
            Assert.AreEqual(ElementType.Hydro, unitHydro.AttachedElement);

            CharacterBase unitCryo = CreateElementUnit("u_cryo", TeamSide.Enemy, 2, ElementType.None, maxHp: 100, attack: 1, defense: 0, speed: 10);
            unitCryo.ApplyBurning();
            Assert.IsTrue(unitCryo.IsBurning);
            unitCryo.ApplyElementAttachment(ElementType.Cryo);
            Assert.IsFalse(unitCryo.IsBurning, "受到冰元素附着时应立刻解除【燃烧】。");
            Assert.AreEqual(ElementType.None, unitCryo.AttachedElement, "冰元素仍遵循 T21.1 不直接写入附着。");

            // 2) BattlePipeline 实战命中：第 1 顺位火攻触发燃烧 -> 第 2 顺位水/冰攻击立刻解除燃烧
            CharacterBase pyroStarterH = CreateElementUnit("p_pyro_h", TeamSide.Player, 1, ElementType.Pyro, maxHp: 200, attack: 5, defense: 0, speed: 40);
            CharacterBase hydroExtinguisher = CreateElementUnit("p_hydro", TeamSide.Player, 2, ElementType.Hydro, maxHp: 200, attack: 5, defense: 0, speed: 20);
            CharacterBase enemyTargetH = CreateElementUnit("e_target_h", TeamSide.Enemy, 1, ElementType.None, maxHp: 200, attack: 1, defense: 0, speed: 5);
            enemyTargetH.ApplyElementAttachment(ElementType.Dendro);

            var hydroPipe = CreateDeterministicPipeline();
            hydroPipe.Initialize(new[] { pyroStarterH, hydroExtinguisher }, new[] { enemyTargetH });
            hydroPipe.StepRound();

            Assert.IsFalse(enemyTargetH.IsBurning, "水元素攻击命中后应立刻解除【燃烧】。");
            Assert.IsTrue(
                hydroPipe.CombatEvents.Any(e => e.AttackerId == hydroExtinguisher.InstanceId && e.TriggerTags.Contains("燃烧解除")),
                "水元素命中燃烧目标应记录【燃烧解除】标签。");

            CharacterBase pyroStarter = CreateElementUnit("p_pyro", TeamSide.Player, 1, ElementType.Pyro, maxHp: 200, attack: 5, defense: 0, speed: 40);
            CharacterBase cryoExtinguisher = CreateElementUnit("p_cryo", TeamSide.Player, 2, ElementType.Cryo, maxHp: 200, attack: 5, defense: 0, speed: 20);
            CharacterBase enemyTarget = CreateElementUnit("e_target", TeamSide.Enemy, 1, ElementType.None, maxHp: 200, attack: 1, defense: 0, speed: 5);
            enemyTarget.ApplyElementAttachment(ElementType.Dendro);

            var cryoPipe = CreateDeterministicPipeline();
            cryoPipe.Initialize(new[] { pyroStarter, cryoExtinguisher }, new[] { enemyTarget });
            cryoPipe.StepRound();

            Assert.IsFalse(enemyTarget.IsBurning, "冰元素攻击命中后应立刻解除【燃烧】。");
            List<BattleCombatEvent> ticks = cryoPipe.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Attack
                    && e.ReactionType == ElementReactionType.Burning
                    && e.IsReactionSecondary)
                .ToList();
            Assert.AreEqual(2, ticks.Count, "第 1 小回合火触发燃烧并跳伤 1 次，第 2 小回合敌方出手跳伤 1 次，第 3 小回合冰命中解除燃烧后不再跳伤。");
            Assert.IsTrue(
                cryoPipe.CombatEvents.Any(e => e.AttackerId == cryoExtinguisher.InstanceId && e.TriggerTags.Contains("燃烧解除")),
                "冰元素命中燃烧目标应记录【燃烧解除】标签。");
        }

        [Test]
        public void BattlePipeline_NewFullRoundStart_AutomaticallyClearsBurning()
        {
            // 第 1 大回合：火攻命中草附着敌方 -> 敌方进入燃烧并存活至第 1 大回合结束；
            // 第 2 大回合开始（OnFullRoundStart）：敌方燃烧自动解除，且第 2 大回合（无草底）不再触发燃烧跳伤。
            CharacterBase pyroAttacker = CreateElementUnit("pyro_r1", TeamSide.Player, 1, ElementType.Pyro, maxHp: 300, attack: 10, defense: 0, speed: 30);
            CharacterBase enemy = CreateElementUnit("enemy_r1", TeamSide.Enemy, 1, ElementType.None, maxHp: 200, attack: 5, defense: 0, speed: 10);
            enemy.ApplyElementAttachment(ElementType.Dendro);

            var pipeline = CreateDeterministicPipeline();
            pipeline.Initialize(new[] { pyroAttacker }, new[] { enemy });

            pipeline.StepRound(); // Round 1
            Assert.IsTrue(enemy.IsAlive);
            Assert.IsTrue(enemy.IsBurning, "第 1 大回合结束时敌方应仍处于燃烧状态。");

            int eventsBeforeRound2 = pipeline.CombatEvents.Count;
            pipeline.StepRound(); // Round 2

            Assert.IsFalse(enemy.IsBurning, "第 2 大回合开始时应自动解除燃烧状态。");
            List<BattleCombatEvent> round2Events = pipeline.CombatEvents.Skip(eventsBeforeRound2).ToList();
            Assert.IsTrue(
                round2Events.Any(e => e.RoundIndex == 2
                    && e.EventKind == CombatEventKind.BuffTriggered
                    && e.TargetId == enemy.InstanceId
                    && e.TriggerTags.Contains("燃烧解除")),
                "第 2 大回合开始时应派发【燃烧解除】事件。");
            Assert.IsFalse(
                round2Events.Any(e => e.EventKind == CombatEventKind.Attack
                    && e.ReactionType == ElementReactionType.Burning
                    && e.IsReactionSecondary),
                "解除燃烧后第 2 大回合不应再产生燃烧扣血。");
        }

        [Test]
        public void KeywordJsonAndCatalog_KwBurning_LoadsCleanlyAndPassesAuditor()
        {
            KeywordCatalog.ResetDefault();
            KeywordCatalog loaded = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "Keywords JSON 目录加载不应产生告警。");
            Assert.IsTrue(loaded.TryGetById("kw_burning", out KeywordDefinition jsonDef), "应能从 JSON 目录加载 kw_burning。");
            Assert.IsTrue(KeywordCatalog.Default.TryGetById("kw_burning", out KeywordDefinition builtInDef), "内置 KeywordCatalog.Default 应包含 kw_burning。");

            Assert.AreEqual("燃烧", jsonDef.DisplayName);
            Assert.AreEqual(KeywordCategory.Control, jsonDef.Category);
            Assert.IsFalse(jsonDef.IsStackable);
            Assert.IsFalse(jsonDef.IsCharacterExclusive);
            Assert.IsTrue(jsonDef.ShortDescription.Contains("火+草"));
            Assert.IsTrue(jsonDef.ShortDescription.Contains("5%"));
            Assert.AreEqual(builtInDef.ShortDescription, jsonDef.ShortDescription);

            var auditor = new CharacterKeywordAuditor(loaded);
            Assert.IsTrue(auditor.IsImplementedKeyword("kw_burning"), "CharacterKeywordAuditor 应将 kw_burning 识别为已实现词条。");
            CharacterKeywordAuditReport report = auditor.AuditText("触发【燃烧】造成持续伤害。", "技能描述");
            Assert.AreEqual(0, report.UnknownCount);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.AreEqual(KeywordAuditStatus.RegisteredImplemented, report.Findings[0].Status);
        }

        [Test]
        public void UiVfxAndUnitSlotView_BurningSpecBadgeAndOverlay_WorkCleanly()
        {
            ReactionVfxSpec spec = ElementReactionVfx.GetStyleSpec(ElementReactionType.Burning);
            Assert.AreEqual(ElementReactionType.Burning, spec.ReactionType);
            Assert.AreEqual(ReactionVfxShapeKind.BurningEmber, spec.ShapeKind);
            Assert.AreEqual("FF6B2B", ColorUtility.ToHtmlStringRGB(spec.PrimaryColor));
            Assert.AreEqual("F59E0B", ColorUtility.ToHtmlStringRGB(spec.SecondaryColor));
            Assert.GreaterOrEqual(spec.BaseRadius, 70f);
            Assert.GreaterOrEqual(spec.ParticleCount, 6);

            var canvasGo = new GameObject("T44TestCanvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                var slotGo = new GameObject("Slot", typeof(RectTransform), typeof(UnitSlotView));
                slotGo.transform.SetParent(canvasGo.transform, false);
                UnitSlotView slot = slotGo.GetComponent<UnitSlotView>();

                CharacterBase unit = CreateElementUnit("ui_burn", TeamSide.Enemy, 1, ElementType.None, maxHp: 100, attack: 10, defense: 0, speed: 10);
                slot.BindUnit(unit);

                Assert.IsFalse(slot.IsStatusBurningVisible);
                Assert.IsFalse(UnitSlotView.FormatElementalStatusTag(unit).Contains("[燃烧]"));

                unit.ApplyBurning();
                Assert.IsTrue(slot.IsStatusBurningVisible, "施加【燃烧】后单位槽位应显示持续火焰微效层。");
                Assert.IsTrue(UnitSlotView.FormatElementalStatusTag(unit).Contains("[燃烧]"), "状态徽标应包含 [燃烧]。");

                unit.ClearBurning();
                Assert.IsFalse(slot.IsStatusBurningVisible, "解除【燃烧】后持续火焰微效层应隐藏。");

                // 回放快照模式验证
                slot.BeginReplay();
                slot.ApplyReplayStatusState(isFocused: false, isShackled: false, isStealthed: false, isBurning: true);
                Assert.IsTrue(slot.IsStatusBurningVisible, "回放快照推送 isBurning=true 时应显示燃烧微效。");
                slot.ApplyReplayStatusState(isFocused: false, isShackled: false, isStealthed: false, isBurning: false);
                Assert.IsFalse(slot.IsStatusBurningVisible, "回放快照推送 isBurning=false 时应隐藏燃烧微效。");
                slot.EndReplay();

                // ElementReactionVfx 与 StatusEffectVfx 播放与清理
                ElementReactionVfx reactionVfx = canvasGo.AddComponent<ElementReactionVfx>();
                reactionVfx.PlayReaction(slot, ElementReactionType.Burning, canvasGo.transform);
                Assert.AreEqual(1, reactionVfx.ActiveNodeCount);
                reactionVfx.ClearAll();
                Assert.AreEqual(0, reactionVfx.ActiveNodeCount);

                StatusEffectVfx statusVfx = canvasGo.AddComponent<StatusEffectVfx>();
                statusVfx.PlayBurningApplied(slot, canvasGo.transform);
                Assert.AreEqual(1, statusVfx.ActiveNodeCount);
                statusVfx.PlayBurningCleared(slot, canvasGo.transform);
                Assert.AreEqual(2, statusVfx.ActiveNodeCount);
                statusVfx.ClearAll();
                Assert.AreEqual(0, statusVfx.ActiveNodeCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        private static BattlePipeline CreateDeterministicPipeline()
        {
            return new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new FixedRandomSource(99)); // 避免随机暴击/格挡/破击干扰确定性数值
        }

        private static CharacterBase CreateElementUnit(
            string id,
            TeamSide team,
            int slot,
            ElementType element,
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            string attachDesc = element != ElementType.None
                ? "普通攻击并附带【元素附着】。"
                : "普通攻击。";
            var profile = new CharacterProfile(
                displayName: id,
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: attachDesc,
                ultimateName: "终极技",
                ultimateDescription: attachDesc,
                element: element);

            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: team,
                slotIndex: slot,
                randomSource: new FixedRandomSource(0),
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: 99);
        }
    }
}
