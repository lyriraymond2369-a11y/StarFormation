using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T34 元素反应程序化 UI 特效（ElementReactionVfx）EditMode 验收测试：
    /// 1. 全部 10 个非 None 元素反应的 GetStyleSpec 均返回合法非零参数，且形态与色系互不雷同；
    /// 2. None 反应安全跳过，不产生任何节点；
    /// 3. 播放有效反应时在顶层 Canvas 创建非阻挡 ReactionOverlay（CanvasGroup 与所有 Image 均不拦截射线）；
    /// 4. ClearAll() 立即清空所有活跃节点并归零 ActiveNodeCount；取消回调为 true 时直接跳过。
    /// </summary>
    [TestFixture]
    public sealed class T34ElementReactionVfxTests
    {
        private static readonly ElementReactionType[] AllNonNoneReactions =
        {
            ElementReactionType.Vaporize,
            ElementReactionType.Melt,
            ElementReactionType.Superconduct,
            ElementReactionType.Overload,
            ElementReactionType.ElectroCharged,
            ElementReactionType.BloomHydro,
            ElementReactionType.BloomElectro,
            ElementReactionType.Swirl,
            ElementReactionType.Crystallize,
            ElementReactionType.Freeze
        };

        [Test]
        public void GetStyleSpec_AllTenNonNoneReactions_ReturnValidNonZeroSpecsAndDistinctVisuals()
        {
            Assert.AreEqual(10, AllNonNoneReactions.Length, "应覆盖全部 10 个非 None 元素反应枚举值。");

            var seenShapes = new HashSet<ReactionVfxShapeKind>();
            var seenPalettes = new HashSet<string>();

            for (int i = 0; i < AllNonNoneReactions.Length; i++)
            {
                ElementReactionType reaction = AllNonNoneReactions[i];
                ReactionVfxSpec spec = default;
                Assert.DoesNotThrow(
                    () => spec = ElementReactionVfx.GetStyleSpec(reaction),
                    $"GetStyleSpec({reaction}) 不应抛出异常。");

                Assert.AreEqual(reaction, spec.ReactionType, $"{reaction} 返回的 ReactionType 应与入参一致。");
                Assert.AreNotEqual(ReactionVfxShapeKind.None, spec.ShapeKind, $"{reaction} 应配置有效的 ShapeKind。");
                Assert.GreaterOrEqual(spec.BaseRadius, 70f, $"{reaction} 的 BaseRadius 应 >= 70 以保证棋盘清晰可见。");
                Assert.GreaterOrEqual(spec.Duration, 0.55f, $"{reaction} 的 Duration 应 >= 0.55s。");
                Assert.LessOrEqual(spec.Duration, 0.80f, $"{reaction} 的 Duration 应 <= 0.80s。");
                Assert.GreaterOrEqual(spec.ParticleCount, 6, $"{reaction} 的 ParticleCount 应 >= 6。");
                Assert.GreaterOrEqual(spec.PrimaryColor.a, 0.90f, $"{reaction} 的 PrimaryColor 透明度应 >= 0.90。");
                Assert.Greater(spec.SecondaryColor.a, 0f, $"{reaction} 的 SecondaryColor 透明度必须大于 0。");

                if (spec.HasBoardShake)
                {
                    Assert.Greater(spec.BoardShakeAmplitude, 0f, $"{reaction} 启用微震时幅度必须大于 0。");
                    Assert.Greater(spec.BoardShakeDuration, 0f, $"{reaction} 启用微震时时长必须大于 0。");
                }

                Assert.IsTrue(
                    seenShapes.Add(spec.ShapeKind),
                    $"{reaction} 的动态形状 {spec.ShapeKind} 与其他反应雷同。");

                string paletteKey = $"{ColorUtility.ToHtmlStringRGBA(spec.PrimaryColor)}|{ColorUtility.ToHtmlStringRGBA(spec.SecondaryColor)}";
                Assert.IsTrue(
                    seenPalettes.Add(paletteKey),
                    $"{reaction} 的主副配色 {paletteKey} 与其他反应雷同。");
            }

            ReactionVfxSpec overloadSpec = ElementReactionVfx.GetStyleSpec(ElementReactionType.Overload);
            Assert.IsTrue(overloadSpec.HasBoardShake, "Overload 重反应应配置板面微震。");

            ReactionVfxSpec swirlSpec = ElementReactionVfx.GetStyleSpec(ElementReactionType.Swirl);
            Assert.IsTrue(swirlSpec.HasShockRing, "Swirl 扩散应启用冲击环。");
            Assert.IsTrue(swirlSpec.HasRays, "Swirl 扩散应启用中心风芒以提升辨识度。");
            Assert.GreaterOrEqual(swirlSpec.BaseRadius, 80f, "Swirl 扩散半径应足够清晰。");
        }

        [Test]
        public void GetStyleSpec_None_ReturnsZeroDefault()
        {
            ReactionVfxSpec spec = ElementReactionVfx.GetStyleSpec(ElementReactionType.None);
            Assert.AreEqual(ReactionVfxShapeKind.None, spec.ShapeKind);
            Assert.AreEqual(0f, spec.BaseRadius);
            Assert.AreEqual(0f, spec.Duration);
            Assert.AreEqual(0, spec.ParticleCount);
        }

        [Test]
        public void PlayReaction_None_SkipsWithoutSpawningNodes()
        {
            GameObject canvasGo = CreateTestCanvasWithSlot(out UnitSlotView slot, out ElementReactionVfx vfx);
            try
            {
                vfx.PlayReaction(slot, ElementReactionType.None, canvasGo.transform);
                Assert.AreEqual(0, vfx.ActiveNodeCount, "ElementReactionType.None 不应生成任何特效节点。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        [Test]
        public void PlayReaction_ValidReactions_SpawnsNonBlockingOverlay_AndClearAllResetsActiveCount()
        {
            GameObject canvasGo = CreateTestCanvasWithSlot(out UnitSlotView slot, out ElementReactionVfx vfx);
            try
            {
                for (int i = 0; i < AllNonNoneReactions.Length; i++)
                {
                    vfx.PlayReaction(
                        slot,
                        AllNonNoneReactions[i],
                        canvasGo.transform,
                        () => 2f,
                        () => false);
                }

                Assert.AreEqual(AllNonNoneReactions.Length, vfx.ActiveNodeCount, "10 种非 None 反应均应成功生成活跃节点。");
                Assert.IsNotNull(vfx.OverlayRect, "应自动创建顶层 ReactionOverlay 容器。");
                Assert.AreEqual("ReactionOverlay", vfx.OverlayRect.name);

                CanvasGroup cg = vfx.OverlayRect.GetComponent<CanvasGroup>();
                Assert.IsNotNull(cg, "ReactionOverlay 应挂载 CanvasGroup。");
                Assert.AreEqual(1f, cg.alpha, 0.001f, "ReactionOverlay 的 CanvasGroup.alpha 应为 1。");
                Assert.IsFalse(cg.blocksRaycasts, "ReactionOverlay 严禁阻挡点击射线。");
                Assert.IsFalse(cg.interactable, "ReactionOverlay 不应拦截交互。");
                Assert.IsNull(vfx.OverlayRect.GetComponent<GraphicRaycaster>(), "ReactionOverlay 不应挂载 GraphicRaycaster。");

                Canvas overlayCanvas = vfx.OverlayRect.GetComponent<Canvas>();
                Assert.IsNotNull(overlayCanvas, "ReactionOverlay 在顶层 Canvas 下应配置独立排序 Canvas 避免被卡牌遮挡。");
                Assert.IsTrue(overlayCanvas.overrideSorting, "ReactionOverlay 独立 Canvas 应启用 overrideSorting。");
                Assert.Greater(overlayCanvas.sortingOrder, 0, "ReactionOverlay 的 sortingOrder 应大于 0。");

                Image[] images = vfx.OverlayRect.GetComponentsInChildren<Image>(true);
                Assert.Greater(images.Length, 0, "特效节点下应包含程序化绘制的 Image 元素。");
                for (int i = 0; i < images.Length; i++)
                {
                    Assert.IsFalse(images[i].raycastTarget, $"特效图片 {images[i].name} 不应拦截射线。");
                    Assert.IsNotNull(images[i].sprite, $"特效图片 {images[i].name} 应绑定程序化 Sprite。");
                }

                vfx.ClearAll();
                Assert.AreEqual(0, vfx.ActiveNodeCount, "ClearAll() 后活跃节点数应归零。");
                Assert.AreEqual(0, vfx.OverlayRect.childCount, "ClearAll() 后 ReactionOverlay 下不应残留子节点。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        [Test]
        public void PlayReaction_WhenShouldCancelIsTrue_SkipsWithoutSpawningNodes()
        {
            GameObject canvasGo = CreateTestCanvasWithSlot(out UnitSlotView slot, out ElementReactionVfx vfx);
            try
            {
                vfx.PlayReaction(
                    slot,
                    ElementReactionType.Freeze,
                    canvasGo.transform,
                    () => 1f,
                    () => true);

                Assert.AreEqual(0, vfx.ActiveNodeCount, "取消回调返回 true 时不应生成特效节点。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        [Test]
        public void PlaySecondaryRipple_WhenOverlayHostHasNoCanvas_FallsBackToSlotCanvas_AndIsNonBlocking()
        {
            GameObject canvasGo = CreateTestCanvasWithSlot(out UnitSlotView slot, out ElementReactionVfx vfx);
            var orphanHost = new GameObject("OrphanHost");
            try
            {
                vfx.PlaySecondaryRipple(
                    slot,
                    ElementReactionType.Swirl,
                    orphanHost.transform,
                    () => 1f,
                    () => false);

                Assert.AreEqual(1, vfx.ActiveNodeCount, "PlaySecondaryRipple 应生成 1 个精简反应波纹节点。");
                Assert.IsNotNull(vfx.OverlayRect, "Overlay 应自动创建。");
                Assert.AreSame(canvasGo.transform, vfx.OverlayRect.parent, "当 overlayHost 无 Canvas 时应自动挂载到 targetSlot 所在顶层 Canvas 下。");

                CanvasGroup cg = vfx.OverlayRect.GetComponent<CanvasGroup>();
                Assert.IsNotNull(cg);
                Assert.IsFalse(cg.blocksRaycasts);
                Assert.IsFalse(cg.interactable);

                vfx.ClearAll();
                Assert.AreEqual(0, vfx.ActiveNodeCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(orphanHost);
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        [TestCase(ElementType.Hydro)]
        [TestCase(ElementType.Pyro)]
        [TestCase(ElementType.Electro)]
        [TestCase(ElementType.Cryo)]
        public void BattlePipeline_SwirlHit_DamagesOrthogonalAliveNeighbors_AndEmitsSecondarySwirlEvents(ElementType attachedElement)
        {
            var config = new GameConfig(rows: 3, cols: 3, maxRounds: 1);
            var rng = new FixedRollRandomSource();
            var pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: rng,
                ultimateHook: null,
                enableAutoUltimate: false);

            // 风属性我方单位（1 号格，速度 30 先手）
            var windAttacker = new CharacterBase(
                RoleType.DPS, TeamSide.Player, 1, rng, "P_Anemo",
                maxHpOverride: 200, attackOverride: 50, defenseOverride: 10, speedOverride: 30);
            pipeline.SetUnitAttackElement("P_Anemo", ElementType.Anemo);

            // 敌方 1 号格主目标（带水/火/雷/冰附着），正交相邻 2 号格(下)与 4 号格(后)，斜对角 5 号格不应受溅射
            var enemySlot1 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, rng, "E_Slot1", 200, 10, 10, 5);
            var enemySlot2 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, rng, "E_Slot2", 120, 10, 10, 5);
            var enemySlot4 = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 4, rng, "E_Slot4", 95, 10, 10, 5);
            var enemySlot5 = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 5, rng, "E_Slot5", 100, 10, 10, 5);

            if (attachedElement == ElementType.Cryo)
            {
                // T21.1 冰元素通过冻结状态提供冰底附着
                enemySlot1.ApplyFreeze();
            }
            else
            {
                enemySlot1.ApplyElementAttachment(attachedElement);
            }

            pipeline.Initialize(
                new ICharacterBase[] { windAttacker },
                new ICharacterBase[] { enemySlot1, enemySlot2, enemySlot4, enemySlot5 });

            pipeline.StepRound();

            // 主目标 1 号格应受击，正交相邻 2 号格与 4 号格均应因扩散溅射扣血，斜对角 5 号格不受波及
            Assert.Less(enemySlot1.CurrentHp, 200, "主目标 1 号格应受到主攻击伤害。");
            Assert.Less(enemySlot2.CurrentHp, 120, $"扩散({attachedElement})应令正交相邻 2 号格扣血。");
            Assert.Less(enemySlot4.CurrentHp, 95, $"扩散({attachedElement})应令正交相邻 4 号格扣血。");
            Assert.AreEqual(100, enemySlot5.CurrentHp, "斜对角 5 号格不应受到扩散溅射。");

            var secondarySwirlSlots = new HashSet<int>();
            IReadOnlyList<BattleCombatEvent> events = pipeline.CombatEvents;
            for (int i = 0; i < events.Count; i++)
            {
                BattleCombatEvent ev = events[i];
                if (ev.EventKind == CombatEventKind.Attack
                    && ev.IsReactionSecondary
                    && ev.ReactionType == ElementReactionType.Swirl
                    && ev.TargetSide == TeamSide.Enemy)
                {
                    Assert.AreEqual("扩散溅射", ev.DetailText, "扩散副目标事件应标记 DetailText 为扩散溅射。");
                    Assert.Greater(ev.FinalAmount, 0, "扩散副目标事件应造成正伤害。");
                    secondarySwirlSlots.Add(ev.TargetSlot);
                }
            }

            Assert.IsTrue(secondarySwirlSlots.Contains(2), $"扩散({attachedElement})应为 2 号格产出 isReactionSecondary=true 的 Swirl 事件。");
            Assert.IsTrue(secondarySwirlSlots.Contains(4), $"扩散({attachedElement})应为 4 号格产出 isReactionSecondary=true 的 Swirl 事件。");
            Assert.IsFalse(secondarySwirlSlots.Contains(5), "扩散不应为斜对角 5 号格产出溅射事件。");
        }

        [Test]
        public void ResolveAttackFloatingFeedback_SecondaryReactionEvents_UseExplicitReactionPrefixes()
        {
            var swirlEvt = new BattleCombatEvent(
                1, 1, TeamSide.Player, CombatEventKind.Attack,
                TeamSide.Player, "P1", 1,
                TeamSide.Enemy, "E4", 4,
                rawAmount: 12, finalAmount: 12, remainingHp: 83, maxHp: 95,
                detailText: "扩散溅射",
                reactionType: ElementReactionType.Swirl,
                isReactionSecondary: true);

            GameSessionPresenter.ResolveAttackFloatingFeedback(swirlEvt, false, out string swirlLabel, out _, out _);
            Assert.AreEqual("扩散 -12", swirlLabel);

            var overloadEvt = new BattleCombatEvent(
                1, 1, TeamSide.Player, CombatEventKind.Attack,
                TeamSide.Player, "P1", 1,
                TeamSide.Enemy, "E2", 2,
                rawAmount: 12, finalAmount: 12, remainingHp: 66, maxHp: 120,
                detailText: "超载溅射",
                reactionType: ElementReactionType.Overload,
                isReactionSecondary: true);

            GameSessionPresenter.ResolveAttackFloatingFeedback(overloadEvt, false, out string overloadLabel, out _, out _);
            Assert.AreEqual("超载 -12", overloadLabel);

            var electroEvt = new BattleCombatEvent(
                1, 1, TeamSide.Player, CombatEventKind.Attack,
                TeamSide.Player, "P1", 1,
                TeamSide.Enemy, "E3", 3,
                rawAmount: 23, finalAmount: 23, remainingHp: 77, maxHp: 100,
                detailText: "感电传导",
                reactionType: ElementReactionType.ElectroCharged,
                isReactionSecondary: true);

            GameSessionPresenter.ResolveAttackFloatingFeedback(electroEvt, false, out string electroLabel, out _, out _);
            Assert.AreEqual("感电 -23", electroLabel);
        }

        private sealed class FixedRollRandomSource : IRandomSource
        {
            public int NextInclusive(int minInclusive, int maxInclusive) => maxInclusive;
        }

        private static GameObject CreateTestCanvasWithSlot(out UnitSlotView slot, out ElementReactionVfx vfx)
        {
            var canvasGo = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas));
            RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(1920f, 1200f);

            var slotGo = new GameObject("TestUnitSlot", typeof(RectTransform), typeof(UnitSlotView));
            slotGo.transform.SetParent(canvasGo.transform, false);
            RectTransform slotRect = slotGo.GetComponent<RectTransform>();
            slotRect.sizeDelta = new Vector2(140f, 160f);
            slotRect.anchoredPosition = new Vector2(120f, 40f);

            slot = slotGo.GetComponent<UnitSlotView>();
            vfx = canvasGo.AddComponent<ElementReactionVfx>();
            return canvasGo;
        }
    }
}
