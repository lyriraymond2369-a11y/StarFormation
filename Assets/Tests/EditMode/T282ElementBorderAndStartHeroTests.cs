using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T28.2 元素附着动态边框 + StartPage 主角动态视频背景 EditMode 验收测试：
    /// 1) ResolveElementBorderVisual 颜色与 patternMode 映射及 None 隐藏态；
    /// 2) 冻结优先级最高（isFrozen == true 时覆盖水/火/雷/草返回冰晶模式 4 与冰白 #BAE6FD）；
    /// 3) UnitSlotView 无 Shader 兜底切换（水 -> 雷 -> 冻结 -> 解除冻结 -> 清空 -> 火 -> 阵亡 -> 解绑，零异常）；
    /// 4) StartPageView 未绑定视频组件时 SetVisible(true/false) 幂等且零空引用异常。
    /// </summary>
    [TestFixture]
    public class T282ElementBorderAndStartHeroTests
    {
        private static readonly Color ExpectedFrozenColor = new Color32(0xBA, 0xE6, 0xFD, 0xFF);
        private static readonly Color ExpectedHydroColor = new Color32(0x38, 0xBD, 0xF8, 0xFF);
        private static readonly Color ExpectedElectroColor = new Color32(0xA8, 0x55, 0xF7, 0xFF);
        private static readonly Color ExpectedPyroColor = new Color32(0xF9, 0x73, 0x16, 0xFF);
        private static readonly Color ExpectedDendroColor = new Color32(0x4A, 0xDE, 0x80, 0xFF);

        // ==================================================================
        // 1. ResolveElementBorderVisual 映射
        // ==================================================================

        [Test]
        public void ResolveElementBorderVisual_MapsAttachableElementsAndHidesNone()
        {
            Assert.IsTrue(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Hydro, false, out Color hydroColor, out int hydroMode));
            AssertColorRgbEqual(ExpectedHydroColor, hydroColor, "Hydro");
            Assert.AreEqual(UnitSlotView.ElementBorderModeHydro, hydroMode);

            Assert.IsTrue(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Electro, false, out Color electroColor, out int electroMode));
            AssertColorRgbEqual(ExpectedElectroColor, electroColor, "Electro");
            Assert.AreEqual(UnitSlotView.ElementBorderModeElectro, electroMode);

            Assert.IsTrue(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Pyro, false, out Color pyroColor, out int pyroMode));
            AssertColorRgbEqual(ExpectedPyroColor, pyroColor, "Pyro");
            Assert.AreEqual(UnitSlotView.ElementBorderModePyro, pyroMode);

            Assert.IsTrue(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Dendro, false, out Color dendroColor, out int dendroMode));
            AssertColorRgbEqual(ExpectedDendroColor, dendroColor, "Dendro");
            Assert.AreEqual(UnitSlotView.ElementBorderModeBreath, dendroMode);

            Assert.IsFalse(UnitSlotView.ResolveElementBorderVisual(
                ElementType.None, false, out Color noneColor, out int noneMode));
            Assert.AreEqual(Color.clear, noneColor);
            Assert.AreEqual(UnitSlotView.ElementBorderModeBreath, noneMode);

            // 非直接附着元素（风/岩/冰且未冻结）也应返回隐藏态
            Assert.IsFalse(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Anemo, false, out _, out _));
            Assert.IsFalse(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Geo, false, out _, out _));
            Assert.IsFalse(UnitSlotView.ResolveElementBorderVisual(
                ElementType.Cryo, false, out _, out _));
        }

        // ==================================================================
        // 2. 冻结优先级最高
        // ==================================================================

        [Test]
        public void ResolveElementBorderVisual_FrozenOverridesAnyAttachedElement()
        {
            ElementType[] cases =
            {
                ElementType.None,
                ElementType.Hydro,
                ElementType.Pyro,
                ElementType.Electro,
                ElementType.Dendro
            };

            foreach (ElementType elem in cases)
            {
                bool visible = UnitSlotView.ResolveElementBorderVisual(
                    elem, isFrozen: true, out Color color, out int mode);
                Assert.IsTrue(visible, "Frozen unit must display border regardless of attached element: " + elem);
                Assert.AreEqual(UnitSlotView.ElementBorderModeCryo, mode,
                    "Frozen must always select Cryo mode (4) for element: " + elem);
                AssertColorRgbEqual(ExpectedFrozenColor, color, "Frozen+" + elem);
            }
        }

        // ==================================================================
        // 3. UnitSlotView 无 Shader 兜底切换
        // ==================================================================

        [Test]
        public void UnitSlotView_ElementBorderFallback_TracksAttachSwitchClearAndDeathWithoutErrors()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("T282_SlotRoot", typeof(RectTransform));
                UnitSlotView slot = root.AddComponent<UnitSlotView>();
                slot.SetForceElementBorderFallback(true);

                CharacterBase unit = CreateUnit("T282_UNIT", 100);
                slot.BindUnit(unit);

                // 初始无附着：隐藏
                Assert.IsFalse(slot.IsElementBorderVisible, "Border should be hidden when unit has no attachment.");

                // 附着水 -> 显示青蓝 #38BDF8 + 模式 1 + 无 Shader 兜底
                unit.ApplyElementAttachment(ElementType.Hydro);
                Assert.IsTrue(slot.IsElementBorderVisible);
                Assert.IsFalse(slot.IsUsingElementBorderShader);
                Assert.IsNotNull(slot.ResolvedElementBorderOverlay);
                Assert.IsFalse(slot.ResolvedElementBorderOverlay.raycastTarget,
                    "Element border overlay must never block pointer raycasts.");
                Assert.AreEqual(UnitSlotView.ElementBorderModeHydro, slot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedHydroColor, slot.ResolvedElementBorderOverlay.color, "Hydro fallback");

                // 步进呼吸 Alpha 动画不应抛异常且保持 RGB 不变
                float alphaBefore = slot.ResolvedElementBorderOverlay.color.a;
                slot.StepFeedback(0.25f);
                AssertColorRgbEqual(ExpectedHydroColor, slot.ResolvedElementBorderOverlay.color, "Hydro after step");
                Assert.AreNotEqual(alphaBefore, slot.ResolvedElementBorderOverlay.color.a,
                    "Fallback alpha should animate smoothly on StepFeedback.");

                // 切换为附着雷 -> 显示电紫 #A855F7 + 模式 2
                unit.ApplyElementAttachment(ElementType.Electro);
                Assert.IsTrue(slot.IsElementBorderVisible);
                Assert.AreEqual(UnitSlotView.ElementBorderModeElectro, slot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedElectroColor, slot.ResolvedElementBorderOverlay.color, "Electro fallback");

                // 冻结优先覆盖雷附着 -> 冰白 #BAE6FD + 模式 4
                unit.ApplyFreeze();
                Assert.IsTrue(slot.IsElementBorderVisible);
                Assert.AreEqual(UnitSlotView.ElementBorderModeCryo, slot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedFrozenColor, slot.ResolvedElementBorderOverlay.color, "Frozen override");

                // 解除冻结 -> 恢复为雷附着
                unit.ClearFreeze();
                Assert.IsTrue(slot.IsElementBorderVisible);
                Assert.AreEqual(UnitSlotView.ElementBorderModeElectro, slot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedElectroColor, slot.ResolvedElementBorderOverlay.color, "Restore Electro");

                // 清空附着 -> 隐藏
                unit.ClearElementAttachment();
                Assert.IsFalse(slot.IsElementBorderVisible, "Border must hide when attachment is cleared.");

                // 再次附着火后击杀单位 -> 阵亡立即隐藏
                unit.ApplyElementAttachment(ElementType.Pyro);
                Assert.IsTrue(slot.IsElementBorderVisible);
                AssertColorRgbEqual(ExpectedPyroColor, slot.ResolvedElementBorderOverlay.color, "Pyro fallback");

                unit.TakeDamage(unit.MaxHp);
                Assert.IsFalse(unit.IsAlive);
                Assert.IsFalse(slot.IsElementBorderVisible, "Border must hide when bound unit dies.");

                // 再次解绑 -> 保持隐藏且零异常
                Assert.DoesNotThrow(() => slot.UnbindUnit());
                Assert.IsFalse(slot.IsElementBorderVisible);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 4. StartPageView 未绑定视频组件时 SetVisible 幂等安全
        // ==================================================================

        [Test]
        public void StartPageView_WithoutHeroVideoComponents_SetVisibleIsIdempotentAndNullSafe()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("T282_StartPageRoot", typeof(RectTransform));
                StartPageView startPage = root.AddComponent<StartPageView>();

                Assert.IsFalse(startPage.HasHeroVideoBackground);
                Assert.IsFalse(startPage.HasHeroVideoPlayer);
                Assert.IsFalse(startPage.HasHeroLeftGradientScrim);
                Assert.IsFalse(startPage.HasHeroVideoBinding);
                Assert.IsFalse(startPage.IsHeroVideoPlaying);

                Assert.DoesNotThrow(() =>
                {
                    startPage.SetVisible(true);
                    Assert.IsTrue(startPage.IsVisible);

                    startPage.SetVisible(true);
                    Assert.IsTrue(startPage.IsVisible);

                    startPage.SetVisible(false);
                    Assert.IsFalse(startPage.IsVisible);

                    startPage.SetVisible(false);
                    Assert.IsFalse(startPage.IsVisible);

                    startPage.SetVisible(true);
                    Assert.IsTrue(startPage.IsVisible);
                });

                Assert.IsFalse(startPage.IsHeroVideoPlaying);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 5. T28.2.1 战斗回放逐帧同步敌我元素附着动态边框
        // ==================================================================

        [Test]
        public void UnitSlotView_ReplayElementState_EnemySlotShowsElectroHidesNonePrioritizesFrozenAndRestoresOnEndReplay()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("T2821_EnemySlotRoot", typeof(RectTransform));
                UnitSlotView enemySlot = root.AddComponent<UnitSlotView>();
                enemySlot.ConfigureSlot(TeamSide.Enemy, 1);
                enemySlot.SetForceElementBorderFallback(true);

                // 模拟战斗终态已清空元素附着（_boundUnit.AttachedElement == None, IsFrozen == false）
                CharacterBase enemyUnit = CreateUnit("T2821_ENEMY", 120, TeamSide.Enemy);
                enemySlot.BindUnit(enemyUnit);
                Assert.AreEqual(ElementType.None, enemyUnit.AttachedElement);
                Assert.IsFalse(enemyUnit.IsFrozen);
                Assert.IsFalse(enemySlot.IsElementBorderVisible);

                // 进入回放模式并应用雷附着快照 -> 立即显示雷属性电紫边框 (patternMode 2)
                enemySlot.BeginReplay();
                enemySlot.ApplyReplayElementState(ElementType.Electro, false);
                Assert.IsTrue(enemySlot.IsElementBorderVisible,
                    "Enemy slot must display Electro border during replay even when bound unit final state is None.");
                Assert.AreEqual(UnitSlotView.ElementBorderModeElectro, enemySlot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedElectroColor, enemySlot.ResolvedElementBorderOverlay.color, "Replay Electro");

                // 回放推送清空快照 -> 立即隐藏边框
                enemySlot.ApplyReplayElementState(ElementType.None, false);
                Assert.IsFalse(enemySlot.IsElementBorderVisible,
                    "Enemy slot must hide border immediately when replay snapshot clears element.");

                // 冻结快照优先 -> 即使附着为水也显示冰晶边框 (patternMode 4)
                enemySlot.ApplyReplayElementState(ElementType.Hydro, true);
                Assert.IsTrue(enemySlot.IsElementBorderVisible);
                Assert.AreEqual(UnitSlotView.ElementBorderModeCryo, enemySlot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedFrozenColor, enemySlot.ResolvedElementBorderOverlay.color, "Replay Frozen");

                // 离开回放前给底层单位挂上火附着（回放态仍应维持冻结快照，不被实时事件覆盖）
                enemyUnit.ApplyElementAttachment(ElementType.Pyro);
                Assert.AreEqual(UnitSlotView.ElementBorderModeCryo, enemySlot.CurrentElementBorderPatternMode,
                    "Real-time attachment event must not override replay snapshot while in replay mode.");

                // EndReplay() 清除回放快照并立即恢复读取 _boundUnit 实时状态（火属性边框）
                enemySlot.EndReplay();
                Assert.IsTrue(enemySlot.IsElementBorderVisible);
                Assert.AreEqual(UnitSlotView.ElementBorderModePyro, enemySlot.CurrentElementBorderPatternMode);
                AssertColorRgbEqual(ExpectedPyroColor, enemySlot.ResolvedElementBorderOverlay.color, "Restored Pyro");

                // 若底层单位实时清空，也应随实时状态隐藏
                enemyUnit.ClearElementAttachment();
                Assert.IsFalse(enemySlot.IsElementBorderVisible);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        [Test]
        public void BattlePipeline_DirectElementAttachAttack_EmitsElementStateSnapshotAndRoundEndClearSnapshot()
        {
            CharacterBase player = CreateUnit("T2821_PLAYER_PYRO", 200, TeamSide.Player, speed: 20);
            CharacterBase enemy = CreateUnit("T2821_ENEMY_TARGET", 200, TeamSide.Enemy, speed: 10);

            var pipeline = new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(2821));

            pipeline.SetUnitAttackElement(player.InstanceId, ElementType.Pyro);
            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { enemy });

            Assert.IsTrue(pipeline.StepRound());

            // 1) 主攻击命中敌方时应写入当刻快照 (Pyro, false)
            BattleCombatEvent attackEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                (e.EventKind == CombatEventKind.Attack || e.EventKind == CombatEventKind.ZeroDamage)
                && e.AttackerSide == TeamSide.Player
                && e.TargetSide == TeamSide.Enemy
                && e.TargetId == enemy.InstanceId);

            Assert.IsNotNull(attackEvent, "Expected a player-to-enemy attack event.");
            Assert.IsTrue(attackEvent.HasElementStateSnapshot,
                "Attack event must carry target element state snapshot.");
            Assert.AreEqual(ElementType.Pyro, attackEvent.TargetAttachedElement,
                "Attack event snapshot must capture Pyro attachment at hit moment.");
            Assert.IsFalse(attackEvent.TargetIsFrozen);

            // 2) 完整大回合结束后敌方附着被【元素摆脱】清空，终态已为 None，且应产出同步清空快照事件
            Assert.AreEqual(ElementType.None, enemy.AttachedElement,
                "Enemy attached element should be cleared at full round end.");
            BattleCombatEvent clearEvent = pipeline.CombatEvents.LastOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.TargetSide == TeamSide.Enemy
                && e.TargetId == enemy.InstanceId
                && e.HasElementStateSnapshot
                && e.TargetAttachedElement == ElementType.None
                && !e.TargetIsFrozen);

            Assert.IsNotNull(clearEvent,
                "Full round end element clear must emit a snapshot event with (None, false) for replay sync.");
        }

        // ==================================================================
        // 6. 【时空流转】回放快照防串位回归测试（新规则：事件目标为存活持有者自身）
        // ==================================================================

        [Test]
        public void BattlePipeline_SpacetimeFlowOnHit_EmitsFrontUnitHpAndShieldSnapshot()
        {
            CharacterBase frontTank = new CharacterBase(
                RoleType.Tank,
                TeamSide.Player,
                slotIndex: 1,
                randomSource: null,
                instanceId: "T282_FRONT_TANK",
                maxHpOverride: 185,
                attackOverride: 10,
                defenseOverride: 0,
                speedOverride: 5,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);

            var flowProfile = new CharacterProfile(
                displayName: "时空流转测试者",
                title: "后排测试",
                basicAttackName: "普攻",
                basicAttackDescription: "造成伤害",
                ultimateName: "大招",
                ultimateDescription: "造成伤害",
                passiveName: "时空掌控",
                passiveDescription: "获得【时空流转】",
                passiveTriggerLayer: "获得【时空流转】");

            CharacterBase behindHolder = new CharacterBase(
                RoleType.DPS,
                TeamSide.Player,
                slotIndex: 4,
                randomSource: null,
                instanceId: "T282_BEHIND_FLOW",
                maxHpOverride: 122,
                attackOverride: 10,
                defenseOverride: 0,
                speedOverride: 5,
                profile: flowProfile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);

            CharacterBase enemy = new CharacterBase(
                RoleType.DPS,
                TeamSide.Enemy,
                slotIndex: 1,
                randomSource: null,
                instanceId: "T282_ENEMY_ATTACKER",
                maxHpOverride: 500,
                attackOverride: 20,
                defenseOverride: 0,
                speedOverride: 100,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);

            var pipeline = new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(2822),
                enableAutoUltimate: false);

            pipeline.Initialize(
                new ICharacterBase[] { frontTank, behindHolder },
                new ICharacterBase[] { enemy });

            frontTank.GainUltimatePoints(2);
            frontTank.GainShield(15);
            behindHolder.GainShield(10);

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent flowEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.DetailText == "时空流转 点数获取-1");

            Assert.IsNotNull(flowEvent, "Expected BuffTriggered event for 时空流转 点数获取-1.");
            Assert.IsTrue(flowEvent.TriggerTags.Contains("时空流转"));
            Assert.IsTrue(flowEvent.TriggerTags.Contains("点数获取-1"));
            Assert.AreEqual(TeamSide.Player, flowEvent.TargetSide);
            Assert.AreEqual(behindHolder.InstanceId, flowEvent.TargetId,
                "新规则【点数获取-1】目标应为存活持有者自身。");
            Assert.AreEqual(4, flowEvent.TargetSlot, "TargetSlot should point to the alive holder.");
            Assert.AreEqual(behindHolder.InstanceId, flowEvent.AttackerId);
            Assert.AreEqual(4, flowEvent.AttackerSlot);
            Assert.AreEqual(122, flowEvent.MaxHp,
                "MaxHp snapshot must match holder (122), not the front-row victim (185).");
            Assert.AreEqual(behindHolder.CurrentHp, flowEvent.RemainingHp,
                "RemainingHp snapshot must match holder.");
            Assert.AreEqual(behindHolder.CurrentShield, flowEvent.ShieldAmount,
                "ShieldAmount snapshot must match holder.");
            Assert.AreEqual(behindHolder.MaxShield, flowEvent.ShieldMax,
                "ShieldMax snapshot must match holder.");
            Assert.AreEqual(1, flowEvent.FinalAmount, "持有者应获得 1 点大招点数。");
        }

        // ==================================================================
        // 7. 回放模式无元素快照时绝不回退读取 _boundUnit 残留/终态元素附着
        // ==================================================================

        [Test]
        public void UnitSlotView_ReplayModeWithoutElementSnapshot_KeepsBorderHiddenEvenWhenBoundUnitHasPyro()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("T282_ReplayNoSnapshotRoot", typeof(RectTransform));
                UnitSlotView slot = root.AddComponent<UnitSlotView>();
                slot.ConfigureSlot(TeamSide.Player, 1);
                slot.SetForceElementBorderFallback(true);

                CharacterBase unit = CreateUnit("T282_REPLAY_PYRO_UNIT", 150, TeamSide.Player);
                slot.BindUnit(unit);

                // 进入回放模式（_replayMode == true, _hasReplayElementState == false）
                slot.BeginReplay();

                // 模拟同步模拟跑完整场战斗后底层单位终态残留火元素附着
                unit.ApplyElementAttachment(ElementType.Pyro);
                Assert.AreEqual(ElementType.Pyro, unit.AttachedElement);

                // 回放播到无元素快照的 BuffTriggered（如破击提升-40）触发 RefreshVisualState 时，边框必须保持隐藏
                slot.ApplyReplaySnapshot(150, 150, true, 0, 0);
                Assert.IsFalse(
                    slot.IsElementBorderVisible,
                    "Replay mode without explicit element snapshot must not fall back to bound unit's Pyro attachment.");

                // 即使在回放前已有附着，调用 BeginReplay 也应立即隐藏边框直到收到快照
                slot.EndReplay();
                Assert.IsTrue(slot.IsElementBorderVisible, "After EndReplay, live Pyro attachment should be visible.");
                Assert.AreEqual(UnitSlotView.ElementBorderModePyro, slot.CurrentElementBorderPatternMode);

                slot.BeginReplay();
                Assert.IsFalse(
                    slot.IsElementBorderVisible,
                    "BeginReplay must immediately hide live border until a replay element snapshot is applied.");
            }
            finally
            {
                DestroySafe(root);
            }
        }

        [Test]
        public void BattlePipeline_InitializeWithClearResidualElementalStatuses_ClearsAllUnitsElementalStates()
        {
            CharacterBase player = CreateUnit("T282_CLR_PLAYER", 200, TeamSide.Player, speed: 12);
            CharacterBase enemy = CreateUnit("T282_CLR_ENEMY", 200, TeamSide.Enemy, speed: 10);

            player.ApplyElementAttachment(ElementType.Pyro);
            player.ApplyFreeze();
            player.ApplySuperconductVulnerability(3);
            player.ApplyElectroChargedMark();
            player.ApplyParasite(15, 2, "SRC_A");

            enemy.ApplyElementAttachment(ElementType.Hydro);
            enemy.ApplyFreeze();
            enemy.ApplySuperconductVulnerability(2);
            enemy.ApplyElectroChargedMark();
            enemy.ApplyParasite(10, 2, "SRC_B");

            var pipeline = new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(2825));

            pipeline.Initialize(
                new ICharacterBase[] { player },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true);

            Assert.AreEqual(ElementType.None, player.AttachedElement);
            Assert.IsFalse(player.IsFrozen);
            Assert.IsFalse(player.HasSuperconductVulnerability);
            Assert.IsFalse(player.HasElectroChargedMark);
            Assert.IsFalse(player.HasParasite);

            Assert.AreEqual(ElementType.None, enemy.AttachedElement);
            Assert.IsFalse(enemy.IsFrozen);
            Assert.IsFalse(enemy.HasSuperconductVulnerability);
            Assert.IsFalse(enemy.HasElectroChargedMark);
            Assert.IsFalse(enemy.HasParasite);
        }

        private static CharacterBase CreateUnit(
            string id,
            int maxHp,
            TeamSide teamSide = TeamSide.Player,
            int speed = 10)
        {
            return new CharacterBase(
                RoleType.Tank,
                teamSide,
                1,
                new SeededRandomSource(2820),
                id,
                maxHpOverride: maxHp,
                attackOverride: 20,
                defenseOverride: 10,
                speedOverride: speed);
        }

        private static void AssertColorRgbEqual(Color expected, Color actual, string context)
        {
            Assert.AreEqual(expected.r, actual.r, 0.005f, context + " R mismatch");
            Assert.AreEqual(expected.g, actual.g, 0.005f, context + " G mismatch");
            Assert.AreEqual(expected.b, actual.b, 0.005f, context + " B mismatch");
        }

        private static void DestroySafe(Object obj)
        {
            if (obj != null)
            {
                Object.DestroyImmediate(obj);
            }
        }
    }
}
