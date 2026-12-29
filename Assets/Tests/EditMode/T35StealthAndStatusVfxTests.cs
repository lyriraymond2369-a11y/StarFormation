using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T35 【隐身】词条、索敌优先级、集中交互与【集中/灵力枷锁/隐身】状态 UI 特效 EditMode 单元测试。
    /// </summary>
    [TestFixture]
    public sealed class T35StealthAndStatusVfxTests
    {
        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        // ==================================================================
        // 1. KeywordCatalog 与 kw_stealth.json 数据一致性
        // ==================================================================

        [Test]
        public void KeywordCatalog_ContainsStealthKeyword_Total64AndImplementedInAuditor()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            Assert.AreEqual(69, catalog.Count);
            Assert.AreEqual("kw_stealth", KeywordEffectIds.Stealth);

            Assert.IsTrue(catalog.TryGetById("kw_stealth", out KeywordDefinition def));
            Assert.AreEqual("隐身", def.DisplayName);
            Assert.AreEqual(KeywordCategory.Defense, def.Category);
            Assert.IsFalse(def.IsStackable);
            Assert.IsFalse(def.IsCharacterExclusive);
            Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription));

            Assert.IsTrue(catalog.TryGetByDisplayName("隐身", out KeywordDefinition byName));
            Assert.AreSame(def, byName);
            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword("kw_stealth"));

            string jsonPath = Path.Combine(Application.dataPath, "Resources", "Data", "Keywords", "kw_stealth.json");
            Assert.IsTrue(File.Exists(jsonPath), "应存在 Assets/Resources/Data/Keywords/kw_stealth.json");
        }

        // ==================================================================
        // 2. RowPriorityTargetSelector 【隐身】索敌优先级
        // ==================================================================

        [Test]
        public void RowPriorityTargetSelector_SameRow_PrefersNonStealthedOverStealthed()
        {
            var selector = new RowPriorityTargetSelector(GameConfig.Default);
            // 九宫格列主序：第 0 横排为槽位 1(前排)、4(中排)、7(后排)
            var attacker = CreateUnit("p_atk", TeamSide.Player, slot: 1);
            var stealthedFront = CreateUnit("e_front_stealth", TeamSide.Enemy, slot: 1);
            var visibleMid = CreateUnit("e_mid_visible", TeamSide.Enemy, slot: 4);
            stealthedFront.ApplyStealth();

            ICharacterBase target = selector.SelectTarget(attacker, new ICharacterBase[] { stealthedFront, visibleMid });

            Assert.AreSame(visibleMid, target, "同排前排隐身时，应优先攻击同排未隐身的中排目标。");
        }

        [Test]
        public void RowPriorityTargetSelector_FrontStealthed_OtherRowVisible_TargetsVisibleUnit()
        {
            var selector = new RowPriorityTargetSelector(GameConfig.Default);
            // 攻击者在 0 排（槽位 1），敌方 0 排前排（槽位 1）隐身，敌方 2 排后排（槽位 9）未隐身
            var attacker = CreateUnit("p_atk", TeamSide.Player, slot: 1);
            var stealthedFrontSameRow = CreateUnit("e_front_stealth", TeamSide.Enemy, slot: 1);
            var visibleOtherRowBack = CreateUnit("e_other_row_back", TeamSide.Enemy, slot: 9);
            stealthedFrontSameRow.ApplyStealth();

            ICharacterBase target = selector.SelectTarget(attacker, new ICharacterBase[] { stealthedFrontSameRow, visibleOtherRowBack });

            Assert.AreSame(visibleOtherRowBack, target, "前排同排隐身、他排后排未隐身时，应跨排攻击未隐身目标。");
        }

        [Test]
        public void RowPriorityTargetSelector_AllAliveEnemiesStealthed_FallsBackToNormalRowPriority()
        {
            var selector = new RowPriorityTargetSelector(GameConfig.Default);
            // 攻击者在 1 排（槽位 2）；敌方全员隐身：槽位 5（1 排中排）、槽位 1（0 排前排）、槽位 3（2 排前排）
            var attacker = CreateUnit("p_atk", TeamSide.Player, slot: 2);
            var stealthRow1Mid = CreateUnit("e_row1_mid", TeamSide.Enemy, slot: 5);
            var stealthRow0Front = CreateUnit("e_row0_front", TeamSide.Enemy, slot: 1);
            var stealthRow2Front = CreateUnit("e_row2_front", TeamSide.Enemy, slot: 3);
            stealthRow1Mid.ApplyStealth();
            stealthRow0Front.ApplyStealth();
            stealthRow2Front.ApplyStealth();

            ICharacterBase target = selector.SelectTarget(
                attacker,
                new ICharacterBase[] { stealthRow0Front, stealthRow2Front, stealthRow1Mid });

            Assert.AreSame(stealthRow1Mid, target, "全场存活敌方均隐身时，应按正常横排顺位优先攻击同横排目标。");
        }

        // ==================================================================
        // 3. BattlePipeline 【集中】转移与【隐身】阵亡清理及事件快照
        // ==================================================================

        [Test]
        public void BattlePipeline_StealthAndFocus_ShieldedWhenVisibleAllyExists_ResumesWhenAllStealthed()
        {
            // 场景 A（规则修订：隐身 > 集中）：存在未隐身队友时，隐身+集中的单位不被选中，也不替未隐身队友分摊倍率
            var attackerA = CreateUnit("p_atk_a", TeamSide.Player, slot: 1, hp: 500, atk: 80, def: 10, spd: 50);
            var visibleAlly = CreateUnit("e_visible", TeamSide.Enemy, slot: 4, hp: 300, atk: 10, def: 10, spd: 10);
            var stealthedFocusHolder = CreateUnit("e_stealth_focus", TeamSide.Enemy, slot: 1, hp: 400, atk: 10, def: 10, spd: 10);

            stealthedFocusHolder.ApplyStealth();
            stealthedFocusHolder.ApplyFocus(FocusMode.All);

            var pipelineA = new BattlePipeline(
                GameConfig.Default,
                new RowPriorityTargetSelector(GameConfig.Default),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(3501));

            pipelineA.Initialize(
                new ICharacterBase[] { attackerA },
                new ICharacterBase[] { stealthedFocusHolder, visibleAlly });
            pipelineA.StepRound();

            Assert.AreEqual(400, stealthedFocusHolder.CurrentHp, "存在未隐身队友时，隐身+集中的单位不得被选中，也不替队友分摊倍率。");
            Assert.Less(visibleAlly.CurrentHp, 300, "未隐身队友应直接承受攻击，不被隐身集中者拦截。");

            BattleCombatEvent attackEventA = pipelineA.CombatEvents.FirstOrDefault(
                e => e.EventKind == CombatEventKind.Attack && e.AttackerId == "p_atk_a");
            Assert.IsNotNull(attackEventA);
            Assert.AreEqual("e_visible", attackEventA.TargetId);
            Assert.IsFalse(attackEventA.TriggerTags.Contains("集中转移"));

            // 场景 B：敌方全员隐身时，索敌回退命中隐身单位，且集中恢复生效、正常承接倍率
            var attackerB = CreateUnit("p_atk_b", TeamSide.Player, slot: 1, hp: 500, atk: 80, def: 10, spd: 50);
            var stealthedTarget = CreateUnit("e_stealth", TeamSide.Enemy, slot: 1, hp: 300, atk: 10, def: 10, spd: 10);
            var focusHolder = CreateUnit("e_focus", TeamSide.Enemy, slot: 4, hp: 400, atk: 10, def: 10, spd: 10);

            stealthedTarget.ApplyStealth();
            focusHolder.ApplyStealth();
            focusHolder.ApplyFocus(FocusMode.All);

            var pipelineB = new BattlePipeline(
                GameConfig.Default,
                new RowPriorityTargetSelector(GameConfig.Default),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(3501));

            pipelineB.Initialize(new ICharacterBase[] { attackerB }, new ICharacterBase[] { stealthedTarget, focusHolder });
            pipelineB.StepRound();

            Assert.AreEqual(300, stealthedTarget.CurrentHp, "全员隐身时，受【集中】保护的隐身队友不应掉血。");
            Assert.Less(focusHolder.CurrentHp, 400, "全员隐身时，【集中】恢复生效，伤害应转移落到【集中】持有者身上。");

            BattleCombatEvent attackEventB = pipelineB.CombatEvents.FirstOrDefault(
                e => e.EventKind == CombatEventKind.Attack && e.AttackerId == "p_atk_b");
            Assert.IsNotNull(attackEventB);
            Assert.AreEqual("e_focus", attackEventB.TargetId);
            Assert.IsTrue(attackEventB.TriggerTags.Contains("集中转移"));
            Assert.IsTrue(attackEventB.TargetIsFocused);
            Assert.IsTrue(attackEventB.TargetIsStealthed);
        }

        [Test]
        public void BattlePipeline_StealthedUnitDefeated_ClearsIsStealthedAutomatically()
        {
            var attacker = CreateUnit("p_nuke", TeamSide.Player, slot: 1, hp: 500, atk: 999, def: 10, spd: 50);
            var stealthedEnemy = CreateUnit("e_fragile", TeamSide.Enemy, slot: 1, hp: 50, atk: 10, def: 0, spd: 10);
            stealthedEnemy.ApplyStealth();
            Assert.IsTrue(stealthedEnemy.IsStealthed);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                new RowPriorityTargetSelector(GameConfig.Default),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(3502));

            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { stealthedEnemy });
            pipeline.StepRound();

            Assert.IsFalse(stealthedEnemy.IsAlive);
            Assert.IsFalse(stealthedEnemy.IsStealthed, "隐身单位阵亡后应自动清除 IsStealthed。");

            BattleCombatEvent defeatedEvent = pipeline.CombatEvents.FirstOrDefault(e => e.EventKind == CombatEventKind.UnitDefeated);
            Assert.IsNotNull(defeatedEvent);
            Assert.IsFalse(defeatedEvent.TargetIsStealthed);
            Assert.IsFalse(defeatedEvent.TargetIsFocused);
            Assert.IsFalse(defeatedEvent.TargetIsShackled);
        }

        [Test]
        public void BattleCombatEvent_LegacyConstructorDefaultsStatusFlagsToFalse()
        {
            var legacyEvent = new BattleCombatEvent(
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                eventKind: CombatEventKind.Attack,
                attackerSide: TeamSide.Player,
                attackerId: "p1",
                attackerSlot: 1,
                targetSide: TeamSide.Enemy,
                targetId: "e1",
                targetSlot: 1,
                rawAmount: 50,
                finalAmount: 50,
                remainingHp: 150,
                maxHp: 200);

            Assert.IsFalse(legacyEvent.TargetIsStealthed);
            Assert.IsFalse(legacyEvent.TargetIsFocused);
            Assert.IsFalse(legacyEvent.TargetIsShackled);
        }

        // ==================================================================
        // 4. StatusEffectVfx 与 UnitSlotView 常驻/瞬时特效及层级/射线检查
        // ==================================================================

        [Test]
        public void StatusEffectVfx_OverlayDoesNotBlockRaycasts_AndSortingOrderBelowElementReactionVfx()
        {
            Canvas rootCanvas = CreateRootCanvas();
            UnitSlotView slotA = CreateSlotView(rootCanvas.transform, TeamSide.Player, 1, new Vector2(-120f, 0f));
            UnitSlotView slotB = CreateSlotView(rootCanvas.transform, TeamSide.Player, 4, new Vector2(120f, 0f));

            var statusVfxGo = new GameObject("StatusVfxHost");
            statusVfxGo.transform.SetParent(rootCanvas.transform, false);
            _createdObjects.Add(statusVfxGo);
            StatusEffectVfx statusVfx = statusVfxGo.AddComponent<StatusEffectVfx>();

            var reactionVfxGo = new GameObject("ReactionVfxHost");
            reactionVfxGo.transform.SetParent(rootCanvas.transform, false);
            _createdObjects.Add(reactionVfxGo);
            ElementReactionVfx reactionVfx = reactionVfxGo.AddComponent<ElementReactionVfx>();

            RectTransform statusOverlay = statusVfx.EnsureOverlay(rootCanvas.transform);
            RectTransform reactionOverlay = reactionVfx.EnsureOverlay(rootCanvas.transform);

            Assert.IsNotNull(statusOverlay);
            Assert.IsNotNull(reactionOverlay);
            Assert.IsNull(statusOverlay.GetComponent<GraphicRaycaster>(), "StatusVfxOverlay 不得挂载 GraphicRaycaster。");

            CanvasGroup statusCg = statusOverlay.GetComponent<CanvasGroup>();
            Assert.IsNotNull(statusCg);
            Assert.IsFalse(statusCg.blocksRaycasts);
            Assert.IsFalse(statusCg.interactable);

            Canvas statusCanvas = statusOverlay.GetComponent<Canvas>();
            Canvas reactionCanvas = reactionOverlay.GetComponent<Canvas>();
            Assert.IsNotNull(statusCanvas);
            Assert.IsNotNull(reactionCanvas);
            Assert.IsTrue(statusCanvas.overrideSorting);
            Assert.Less(statusCanvas.sortingOrder, reactionCanvas.sortingOrder, "StatusVfxOverlay sortingOrder 必须严格低于 ElementReactionVfx。");
            Assert.AreEqual(StatusEffectVfx.StatusOverlaySortingOrder, statusCanvas.sortingOrder);

            // 触发全部三类状态的施加/转移/解除动效
            statusVfx.PlayFocusApplied(slotA, rootCanvas.transform);
            statusVfx.PlayFocusRedirectBeam(slotA, slotB, rootCanvas.transform);
            statusVfx.PlayShackleApplied(slotB, rootCanvas.transform);
            statusVfx.PlayShackleBreak(slotB, rootCanvas.transform);
            statusVfx.PlayStealthApplied(slotA, rootCanvas.transform);
            statusVfx.PlayStealthBreak(slotA, rootCanvas.transform);

            Assert.AreEqual(6, statusVfx.ActiveNodeCount, "三类状态共 6 种动效均应成功生成活跃节点。");

            Image[] images = statusOverlay.GetComponentsInChildren<Image>(true);
            Assert.Greater(images.Length, 0);
            for (int i = 0; i < images.Length; i++)
            {
                Assert.IsFalse(images[i].raycastTarget, "状态特效生成的 Image 均不得拦截射线。");
            }

            statusVfx.ClearAll();
            Assert.AreEqual(0, statusVfx.ActiveNodeCount, "ClearAll() 后活跃节点数应立即归零。");
        }

        [Test]
        public void UnitSlotView_ApplyReplayStatusState_DrivesPersistentVisualsAndRestoresAlphaOnReset()
        {
            Canvas rootCanvas = CreateRootCanvas();
            UnitSlotView slot = CreateSlotView(rootCanvas.transform, TeamSide.Player, 1, Vector2.zero);
            CanvasGroup cg = slot.GetComponent<CanvasGroup>();
            var unit = CreateUnit("p_status", TeamSide.Player, slot: 1, hp: 300, atk: 50, def: 10, spd: 20);
            slot.BindUnit(unit);

            slot.BeginReplay();
            slot.ApplyReplayStatusState(isFocused: true, isShackled: true, isStealthed: true);

            Assert.IsTrue(slot.IsStatusFocusedVisible);
            Assert.IsTrue(slot.IsStatusShackledVisible);
            Assert.IsTrue(slot.IsStatusStealthedVisible);
            Assert.AreEqual(0.45f, cg.alpha, 0.02f, "隐身状态应将槽位淡化至约 0.45。");

            // 清除隐身/全部状态或复位回放后，alpha 必须恢复为 1.0
            slot.ApplyReplayStatusState(isFocused: false, isShackled: false, isStealthed: false);
            Assert.IsFalse(slot.IsStatusFocusedVisible);
            Assert.IsFalse(slot.IsStatusShackledVisible);
            Assert.IsFalse(slot.IsStatusStealthedVisible);
            Assert.AreEqual(1.0f, cg.alpha, 0.001f, "解除隐身后槽位 alpha 应恢复为 1.0。");

            slot.ApplyReplayStatusState(isFocused: false, isShackled: false, isStealthed: true);
            Assert.AreEqual(0.45f, cg.alpha, 0.02f);

            slot.ResetCombatFeedback();
            Assert.IsFalse(slot.IsStatusStealthedVisible);
            Assert.AreEqual(1.0f, cg.alpha, 0.001f, "ResetCombatFeedback 后槽位 alpha 应恢复为 1.0。");
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide side,
            int slot,
            int hp = 200,
            int atk = 40,
            int def = 10,
            int spd = 20)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: instanceId,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd);
        }

        private Canvas CreateRootCanvas()
        {
            var go = new GameObject("TestRootCanvas", typeof(RectTransform), typeof(Canvas));
            _createdObjects.Add(go);
            Canvas canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            return canvas;
        }

        private UnitSlotView CreateSlotView(Transform parent, TeamSide side, int slotIndex, Vector2 anchoredPos)
        {
            var go = new GameObject($"Slot_{side}_{slotIndex}", typeof(RectTransform), typeof(CanvasGroup), typeof(UnitSlotView));
            go.transform.SetParent(parent, false);
            _createdObjects.Add(go);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(120f, 140f);
            rect.anchoredPosition = anchoredPos;

            UnitSlotView view = go.GetComponent<UnitSlotView>();
            // 绑定 slotCanvasGroup（UnitSlotView 的 SerializeField）
            var cgField = typeof(UnitSlotView).GetField(
                "slotCanvasGroup",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            cgField?.SetValue(view, go.GetComponent<CanvasGroup>());

            view.ConfigureSlot(side, slotIndex);
            return view;
        }
    }
}
