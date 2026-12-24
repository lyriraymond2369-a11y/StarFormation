using System;
using System.Reflection;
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
    /// T19 基础战斗表现反馈 EditMode 验收测试：
    /// 1) 实时掉血缓冲残影条（自动创建、停留与平滑追赶、倍速加速、治疗/Rebind/Reset/Skip 对齐无倒退残留）；
    /// 2) 战斗飘字对象池（分类配色与暴击放大、同帧错位防重叠、上浮淡出复用、Reset 统一回收）；
    /// 3) 受击闪白（>0 伤/护盾吸伤触发、连击不漂移底色、阵亡/Reset 立即复位、0 伤闪避不误触发）；
    /// 4) 轻度微震（单位槽位 + 棋盘容器基准 anchoredPosition 绝对偏移无漂移、SetFeedbackEnabled 开关）。
    /// </summary>
    [TestFixture]
    public class T19CombatFeedbackTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        // ==================================================================
        // 1. 实时掉血缓冲残影条 (HP Ghost / Delay Bar)
        // ==================================================================

        [Test]
        public void HpDelayBar_AutoCreatesBehindMainFill_HoldsThenCatchesUp_AndRespectsSpeed()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateFeedbackSlot(out root, out Image bg, out Image hpFill, out Image _);
                CharacterBase unit = CreateUnit("T19_HP_DELAY", 100);
                slot.BindUnit(unit);

                Image delayFill = slot.ResolvedHpDelayFillImage;
                Assert.IsNotNull(delayFill, "HpDelayFill must be auto-created when not wired in Inspector.");
                Assert.AreEqual(hpFill.transform.parent, delayFill.transform.parent,
                    "HpDelayFill must share the same HP bar track parent as hpFillImage.");
                Assert.Less(delayFill.transform.GetSiblingIndex(), hpFill.transform.GetSiblingIndex(),
                    "HpDelayFill must render behind hpFillImage and in front of the dark track background.");
                Assert.AreEqual(1f, slot.DisplayHpDelayRatio, 1e-5f);

                // 受击掉血 40%：主血条立即跳到 0.6，残影条维持 1.0 短暂停留
                slot.SetReplayMode(true);
                slot.PlayHitFeedback(40, 60, false);
                Assert.AreEqual(0.6f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.6f, hpFill.rectTransform.anchorMax.x, 1e-4f,
                    "Main HP fill must drop immediately on damage.");
                Assert.AreEqual(1.0f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsTrue(slot.IsHpDelayAnimating);

                // 在 0.15s 停留期内（0.10s）仍保持旧比例
                slot.StepFeedback(0.10f);
                Assert.AreEqual(1.0f, slot.DisplayHpDelayRatio, 1e-5f);

                // 越过停留期后开始平滑追赶
                slot.StepFeedback(0.10f);
                Assert.Less(slot.DisplayHpDelayRatio, 1.0f);
                Assert.Greater(slot.DisplayHpDelayRatio, 0.6f);

                // 倍速 4x 下快速追赶并完全收束
                slot.SetFeedbackSpeedMultiplier(4f);
                slot.StepFeedback(0.30f);
                Assert.AreEqual(0.6f, slot.DisplayHpDelayRatio, 1e-4f);
                Assert.IsFalse(slot.IsHpDelayAnimating);
                Assert.AreEqual(0.6f, delayFill.rectTransform.anchorMax.x, 1e-4f);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        [Test]
        public void HpDelayBar_HealRebindResetAndSkip_AlignImmediatelyWithoutBackwardsResidue()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateFeedbackSlot(out root, out Image _, out Image _, out Image _);
                CharacterBase unit = CreateUnit("T19_HP_SNAP", 100);
                slot.BindUnit(unit);
                slot.SetReplayMode(true);

                // 先掉血到 40%，残影停在 100%
                slot.PlayHitFeedback(60, 40, false);
                Assert.AreEqual(1.0f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsTrue(slot.IsHpDelayAnimating);

                // 治疗到 55%：残影条直接对齐 0.55，严禁倒退残留
                slot.PlayHealFeedback(15, 55, "续航");
                Assert.AreEqual(0.55f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.55f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsFalse(slot.IsHpDelayAnimating);

                // 再次掉血至 20% 并直接调用 ResetCombatFeedback（模拟 Skip/Reset）
                slot.PlayHitFeedback(35, 20, false);
                Assert.AreEqual(0.55f, slot.DisplayHpDelayRatio, 1e-5f);
                slot.ResetCombatFeedback();
                Assert.AreEqual(0.20f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsFalse(slot.IsHpDelayAnimating);

                // 重新 Bind 新角色：残影直接对齐新角色血量比例
                slot.PlayHitFeedback(10, 10, false);
                Assert.IsTrue(slot.IsHpDelayAnimating);
                CharacterBase freshUnit = CreateUnit("T19_HP_FRESH", 200);
                freshUnit.TakeDamage(50); // 150/200 = 0.75
                slot.BindUnit(freshUnit);
                Assert.AreEqual(0.75f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.75f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsFalse(slot.IsHpDelayAnimating);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 2. 战斗飘字对象池与文案分类 (Floating Combat Text)
        // ==================================================================

        [Test]
        public void FloatingCombatTextPool_StaggersSameFrameSpawns_ReusesPooledNodes_AndClearsOnReset()
        {
            GameObject containerGo = null;
            try
            {
                containerGo = new GameObject("T19_FloatLayer", typeof(RectTransform));
                var pool = new FloatingCombatTextPool(containerGo.GetComponent<RectTransform>(), maxPoolCapacity: 16);

                // 同帧同锚点连发 3 条飘字：必须水平 + 垂直错位防重叠
                pool.Spawn("暴击 -84", Color.yellow, Vector2.zero, anchorKey: 101, scale: 1.32f, duration: 0.6f);
                pool.Spawn("护盾 -30", Color.cyan, Vector2.zero, anchorKey: 101, scale: 1.0f, duration: 0.6f);
                pool.Spawn("+15", Color.green, Vector2.zero, anchorKey: 101, scale: 1.04f, duration: 0.6f);

                Assert.AreEqual(3, pool.ActiveCount);
                Assert.AreEqual(3, pool.TotalAllocatedCount);
                Assert.IsTrue(pool.TryGetActiveItemState(0, out Vector2 pos0, out Vector3 scale0, out Color _, out string text0));
                Assert.IsTrue(pool.TryGetActiveItemState(1, out Vector2 pos1, out Vector3 scale1, out Color _, out string text1));
                Assert.IsTrue(pool.TryGetActiveItemState(2, out Vector2 pos2, out Vector3 _, out Color _, out string text2));
                Assert.AreEqual("暴击 -84", text0);
                Assert.AreEqual("护盾 -30", text1);
                Assert.AreEqual("+15", text2);
                Assert.Greater(pos1.y, pos0.y);
                Assert.Greater(pos2.y, pos1.y);
                Assert.Greater(scale0.x, scale1.x,
                    "Crit floating text must be visibly scaled larger than normal text.");

                // 推进动画：上浮并后半段淡出
                float startY = pos0.y;
                pool.Tick(0.45f, speedMultiplier: 1f);
                Assert.IsTrue(pool.TryGetActiveItemState(0, out Vector2 midPos0, out Vector3 _, out Color midColor0, out string _));
                Assert.Greater(midPos0.y, startY);
                Assert.Less(midColor0.a, 1f);

                // 结束回收入池
                pool.Tick(0.30f, speedMultiplier: 1f);
                Assert.AreEqual(0, pool.ActiveCount);
                Assert.AreEqual(3, pool.PooledInactiveCount);

                // 再次弹出应直接复用池内节点，不增加 TotalAllocatedCount
                pool.Spawn("-42", Color.red, Vector2.zero, anchorKey: 101, duration: 0.6f);
                Assert.AreEqual(1, pool.ActiveCount);
                Assert.AreEqual(3, pool.TotalAllocatedCount, "Pool must reuse recycled nodes instead of instantiating new ones.");
                Assert.IsTrue(pool.TryGetActiveItemState(0, out Vector2 _, out Vector3 _, out Color _, out string reusedText));
                Assert.AreEqual("-42", reusedText);

                // ClearAll 立即回收全部活跃飘字
                pool.ClearAll();
                Assert.AreEqual(0, pool.ActiveCount);

                pool.Dispose();
            }
            finally
            {
                DestroySafe(containerGo);
            }
        }

        [Test]
        public void ResolveAttackFloatingFeedback_FormatsAllCombatOutcomes_WithoutForbiddenSymbols()
        {
            // 普通伤害
            var normal = MakeAttackEvent(finalAmount: 42);
            GameSessionPresenter.ResolveAttackFloatingFeedback(normal, false, out string lbl, out FloatingFeedbackKind kind, out string shieldLbl);
            Assert.AreEqual("-42", lbl);
            Assert.AreEqual(FloatingFeedbackKind.NormalDamage, kind);
            Assert.IsNull(shieldLbl);

            // 暴击
            var crit = MakeAttackEvent(finalAmount: 84, isCrit: true);
            GameSessionPresenter.ResolveAttackFloatingFeedback(crit, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("暴击 -84", lbl);
            Assert.AreEqual(FloatingFeedbackKind.CritDamage, kind);

            // 格挡
            var block = MakeAttackEvent(finalAmount: 21, isBlocked: true);
            GameSessionPresenter.ResolveAttackFloatingFeedback(block, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("格挡 -21", lbl);
            Assert.AreEqual(FloatingFeedbackKind.BlockDamage, kind);

            // 破击
            var pierce = MakeAttackEvent(finalAmount: 46, isPierced: true);
            GameSessionPresenter.ResolveAttackFloatingFeedback(pierce, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("破击 -46", lbl);
            Assert.AreEqual(FloatingFeedbackKind.PierceDamage, kind);

            // 护盾完全吸收（0 血伤）
            var fullShield = MakeAttackEvent(finalAmount: 0, shieldAbsorbed: 30, shieldAmount: 10);
            GameSessionPresenter.ResolveAttackFloatingFeedback(fullShield, false, out lbl, out kind, out shieldLbl);
            StringAssert.Contains("护盾吸收", lbl);
            StringAssert.Contains("30", lbl);
            Assert.AreEqual(FloatingFeedbackKind.ShieldAbsorb, kind);
            Assert.IsNull(shieldLbl);

            // 护盾部分吸收 + 暴击穿盾伤害（双飘字）
            var partialShieldCrit = MakeAttackEvent(finalAmount: 50, isCrit: true, shieldAbsorbed: 25, shieldAmount: 0);
            GameSessionPresenter.ResolveAttackFloatingFeedback(partialShieldCrit, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("暴击 -50", lbl);
            Assert.AreEqual(FloatingFeedbackKind.CritDamage, kind);
            Assert.AreEqual("护盾 -25", shieldLbl);

            // 大招 / 零伤格挡分支
            var ultimate = MakeAttackEvent(finalAmount: 66, isUltimate: true);
            GameSessionPresenter.ResolveAttackFloatingFeedback(ultimate, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("大招 -66", lbl);
            Assert.AreEqual(FloatingFeedbackKind.NormalDamage, kind);

            var blockedZero = MakeAttackEvent(finalAmount: 0, isBlocked: true);
            GameSessionPresenter.ResolveAttackFloatingFeedback(blockedZero, false, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("格挡 -0", lbl);
            Assert.AreEqual(FloatingFeedbackKind.BlockDamage, kind);

            // Boss 相位偏移闪避
            var bossDodge = MakeAttackEvent(finalAmount: 0);
            GameSessionPresenter.ResolveAttackFloatingFeedback(bossDodge, true, out lbl, out kind, out shieldLbl);
            Assert.AreEqual("相位偏移", lbl);
            Assert.AreEqual(FloatingFeedbackKind.ZeroDamage, kind);
            StringAssert.DoesNotContain("\u25B6", lbl);
        }

        [Test]
        public void CategorizedFloatingText_KindsUseDistinctColorsAndScales_HealFormatsText()
        {
            GameObject root = null;
            GameObject containerGo = null;
            try
            {
                UnitSlotView slot = CreateFeedbackSlot(out root, out Image _, out Image _, out Image _);
                containerGo = new GameObject("T19_SharedFloatLayer", typeof(RectTransform));
                var pool = new FloatingCombatTextPool(containerGo.GetComponent<RectTransform>(), maxPoolCapacity: 24);
                slot.AttachSharedFloatingTextPool(pool);

                CharacterBase unit = CreateUnit("T19_TEXT_KINDS", 100);
                slot.BindUnit(unit);
                slot.SetReplayMode(true);

                FloatingFeedbackKind[] kinds =
                {
                    FloatingFeedbackKind.NormalDamage,
                    FloatingFeedbackKind.CritDamage,
                    FloatingFeedbackKind.BlockDamage,
                    FloatingFeedbackKind.PierceDamage,
                    FloatingFeedbackKind.ShieldAbsorb,
                    FloatingFeedbackKind.ZeroDamage,
                    FloatingFeedbackKind.Heal,
                    FloatingFeedbackKind.BuffTag,
                    FloatingFeedbackKind.BossPhaseOrOverload
                };
                string[] labels =
                {
                    "-42",
                    "暴击 -84",
                    "格挡 -21",
                    "破击 -46",
                    "护盾吸收 -30",
                    "相位偏移",
                    "+15",
                    "攻 +2",
                    "Boss Phase2"
                };

                Color[] colorsByKind = new Color[9];
                float[] scalesByKind = new float[9];
                for (int i = 0; i < kinds.Length; i++)
                {
                    slot.PlayCategorizedFloatingText(labels[i], kinds[i]);
                    Assert.IsTrue(
                        pool.TryGetActiveItemState(i, out Vector2 _, out Vector3 scale, out Color color, out string text),
                        "Floating text item missing for kind " + kinds[i]);
                    Assert.AreEqual(labels[i], text, "Floating text label mismatch for kind " + kinds[i]);
                    colorsByKind[(int)kinds[i]] = color;
                    scalesByKind[(int)kinds[i]] = scale.x;
                }

                Assert.AreEqual(kinds.Length, pool.ActiveCount);
                for (int i = 0; i < kinds.Length; i++)
                {
                    Color color = colorsByKind[(int)kinds[i]];
                    Assert.Greater(color.a, 0.99f, "Floating text color must start opaque.");
                    for (int j = i + 1; j < kinds.Length; j++)
                    {
                        Assert.AreNotEqual(color, colorsByKind[(int)kinds[j]],
                            $"Floating text colors must be distinct: {kinds[i]} vs {kinds[j]}.");
                    }
                }

                Assert.Greater(scalesByKind[(int)FloatingFeedbackKind.CritDamage], scalesByKind[(int)FloatingFeedbackKind.NormalDamage],
                    "Crit floating text must be scaled larger than normal damage.");
                Assert.Greater(scalesByKind[(int)FloatingFeedbackKind.PierceDamage], scalesByKind[(int)FloatingFeedbackKind.NormalDamage]);
                Assert.Greater(scalesByKind[(int)FloatingFeedbackKind.Heal], scalesByKind[(int)FloatingFeedbackKind.NormalDamage]);
                Assert.Less(scalesByKind[(int)FloatingFeedbackKind.BlockDamage], scalesByKind[(int)FloatingFeedbackKind.NormalDamage]);

                // 治疗飘字文案：无标签 "+15"，带标签 "续航 +15"，颜色与 Heal 分类一致且残影条同步对齐
                int healIndex = (int)FloatingFeedbackKind.Heal;
                Color healBaseColor = colorsByKind[healIndex];
                slot.PlayHealFeedback(15, 75);
                Assert.IsTrue(pool.TryGetActiveItemState(kinds.Length, out Vector2 _, out Vector3 _, out Color healColor, out string healText));
                Assert.AreEqual("+15", healText);
                Assert.AreEqual(healBaseColor, healColor);

                slot.PlayHealFeedback(15, 90, "续航");
                Assert.IsTrue(pool.TryGetActiveItemState(kinds.Length + 1, out Vector2 _, out Vector3 _, out Color tagHealColor, out string tagHealText));
                Assert.AreEqual("续航 +15", tagHealText);
                Assert.AreEqual(healBaseColor, tagHealColor);
                StringAssert.DoesNotContain("\u25B6", tagHealText);
                Assert.AreEqual(90, slot.DisplayHp);
                Assert.AreEqual(0.90f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(slot.DisplayHpRatio, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.IsFalse(slot.IsHpDelayAnimating);

                pool.Dispose();
            }
            finally
            {
                DestroySafe(containerGo);
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 3. 受击闪白与基准底色防漂移 (Hit Flash)
        // ==================================================================

        [Test]
        public void HitFlash_RapidConsecutiveHits_PreservesBaselineColor_AndResetsOnDeathOrReset()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateFeedbackSlot(out root, out Image bg, out Image _, out Image _);
                CharacterBase unit = CreateUnit("T19_FLASH", 100);
                slot.BindUnit(unit);
                slot.SetReplayMode(true);

                Color baseline = bg.color;

                // 首次受击触发闪白
                slot.PlayHitFeedback(20, 80, false);
                Assert.IsTrue(slot.IsHitFlashing);
                Assert.AreNotEqual(baseline, bg.color);

                // 闪白未结束时连续二次受击：刷新计时器但绝不将白色误存为原始底色
                slot.StepFeedback(0.05f);
                Assert.IsTrue(slot.IsHitFlashing);
                slot.PlayHitFeedback(15, 65, false);
                Assert.IsTrue(slot.IsHitFlashing);

                // 等待闪白结束：严格还原为原始 baseline 色
                slot.StepFeedback(0.15f);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.AreEqual(baseline, bg.color);

                // 护盾吸收（0 血伤但 shieldAbsorbed > 0）同样触发闪白
                slot.PlayHitFeedback(0, 65, false, "护盾吸收 -20", FloatingFeedbackKind.ShieldAbsorb, 10, 30, shieldAbsorbed: 20);
                Assert.IsTrue(slot.IsHitFlashing);

                // 阵亡一击必须立即复位为阵亡底色，绝不卡在白色
                slot.PlayHitFeedback(65, 0, true);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.AreNotEqual(Color.white, bg.color);

                // 0 伤非护盾（如 Boss 闪避）不触发闪白或微震
                CharacterBase fresh = CreateUnit("T19_DODGE", 100);
                slot.BindUnit(fresh);
                slot.PlayHitFeedback(0, 100, false, "相位偏移", FloatingFeedbackKind.ZeroDamage, 0, 0, shieldAbsorbed: 0);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.IsFalse(slot.IsMicroShaking);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        [Test]
        public void HitFlash_ResetOrDisableMidFlash_RestoresBaselineImmediately()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateFeedbackSlot(out root, out Image bg, out Image _, out Image _);
                CharacterBase unit = CreateUnit("T19_FLASH_RESET", 100);
                slot.BindUnit(unit);
                slot.SetReplayMode(true);

                Color baseline = bg.color;
                Assert.AreNotEqual(Color.white, baseline);

                // 闪白中途 Reset：立即严格恢复原始底色
                slot.PlayHitFeedback(20, 80, false);
                Assert.IsTrue(slot.IsHitFlashing);
                Assert.AreNotEqual(baseline, bg.color);
                slot.StepFeedback(0.03f);
                Assert.IsTrue(slot.IsHitFlashing);
                slot.ResetCombatFeedback();
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.AreEqual(baseline, bg.color,
                    "ResetCombatFeedback must restore the original baseline background color.");

                // 闪白中途关闭总开关：同样立即还原 baseline，不得残留闪白态
                slot.PlayHitFeedback(20, 60, false);
                Assert.IsTrue(slot.IsHitFlashing);
                slot.SetFeedbackEnabled(false);
                Assert.IsFalse(slot.IsFeedbackEnabled);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.AreEqual(baseline, bg.color);
                slot.SetFeedbackEnabled(true);

                // 重新开启后连续两次受击结束：仍严格恢复 baseline，基线不被闪白污染
                slot.PlayHitFeedback(20, 40, false);
                Assert.IsTrue(slot.IsHitFlashing);
                slot.StepFeedback(0.05f);
                slot.PlayHitFeedback(10, 30, false);
                Assert.IsTrue(slot.IsHitFlashing);
                slot.StepFeedback(0.12f);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.AreEqual(baseline, bg.color,
                    "Consecutive flash windows must never overwrite the cached baseline color.");
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 4. 轻度微震（单位槽位 + 棋盘容器）与开关控制 (Micro Shake)
        // ==================================================================

        [Test]
        public void MicroShake_UnitSlotAndMainBattleBoard_ReturnToExactBaseline_WithoutDrift()
        {
            GameObject host = null;
            try
            {
                host = new GameObject("T19_MainBattleHost", typeof(RectTransform));
                MainBattleView mainView = host.AddComponent<MainBattleView>();

                var playerGridGo = new GameObject("PlayerGrid", typeof(RectTransform));
                playerGridGo.transform.SetParent(host.transform, false);
                RectTransform playerGridRect = playerGridGo.GetComponent<RectTransform>();
                Vector2 playerGridBasePos = new Vector2(-240f, 12f);
                playerGridRect.anchoredPosition = playerGridBasePos;

                var enemyGridGo = new GameObject("EnemyGrid", typeof(RectTransform));
                enemyGridGo.transform.SetParent(host.transform, false);
                RectTransform enemyGridRect = enemyGridGo.GetComponent<RectTransform>();
                Vector2 enemyGridBasePos = new Vector2(240f, 12f);
                enemyGridRect.anchoredPosition = enemyGridBasePos;

                UnitSlotView slot = CreateFeedbackSlot(out GameObject slotGo, out Image _, out Image _, out Image _);
                slotGo.transform.SetParent(playerGridGo.transform, false);
                RectTransform slotRect = slotGo.GetComponent<RectTransform>();
                Vector2 slotBasePos = new Vector2(36f, -48f);
                slotRect.anchoredPosition = slotBasePos;

                SetField(mainView, "playerGridRoot", playerGridGo.transform);
                SetField(mainView, "enemyGridRoot", enemyGridGo.transform);
                SetField(mainView, "playerSlots", new[] { slot });
                mainView.InitializeIfNeeded();

                CharacterBase unit = CreateUnit("T19_SHAKE", 100);
                slot.BindUnit(unit);
                slot.SetReplayMode(true);

                // 连续多次受击震动：抖动期间产生可见偏移，结束后精确回归 slotBasePos，零累积漂移
                slot.PlayHitFeedback(20, 80, false, "暴击 -20", FloatingFeedbackKind.CritDamage, isHeavyHit: true);
                Assert.IsTrue(slot.IsMicroShaking);
                Assert.AreNotEqual(slotBasePos, slotRect.anchoredPosition,
                    "Micro shake must produce a visible offset while active.");
                slot.StepFeedback(0.03f);
                Assert.IsTrue(slot.IsMicroShaking);
                slot.PlayHitFeedback(20, 60, false, "破击 -20", FloatingFeedbackKind.PierceDamage, isHeavyHit: true);
                slot.StepFeedback(0.04f);
                slot.StepFeedback(0.20f);
                Assert.IsFalse(slot.IsMicroShaking);
                Assert.AreEqual(slotBasePos.x, slotRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(slotBasePos.y, slotRect.anchoredPosition.y, 1e-4f);

                // 抖动中途 ResetCombatFeedback：立即严格归位基准坐标
                slot.PlayHitFeedback(20, 40, false, "暴击 -20", FloatingFeedbackKind.CritDamage, isHeavyHit: true);
                Assert.IsTrue(slot.IsMicroShaking);
                slot.StepFeedback(0.04f);
                Assert.AreNotEqual(slotBasePos, slotRect.anchoredPosition);
                slot.ResetCombatFeedback();
                Assert.IsFalse(slot.IsMicroShaking);
                Assert.AreEqual(slotBasePos.x, slotRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(slotBasePos.y, slotRect.anchoredPosition.y, 1e-4f);

                // 棋盘容器震动（未显式连线 boardShakeTargetRect 时自动同步震动双棋盘根节点）
                mainView.PlayBoardShake(8f, 0.18f);
                Assert.IsTrue(mainView.IsBoardShaking);
                Assert.AreNotEqual(playerGridBasePos, playerGridRect.anchoredPosition,
                    "Active board shake must offset playerGridRoot.");
                Assert.AreNotEqual(enemyGridBasePos, enemyGridRect.anchoredPosition,
                    "Active board shake must offset enemyGridRoot.");
                mainView.StepCombatFeedback(0.05f);
                // 自然结束：严格回基准坐标
                mainView.StepCombatFeedback(0.20f);
                Assert.IsFalse(mainView.IsBoardShaking);
                Assert.AreEqual(playerGridBasePos.x, playerGridRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(playerGridBasePos.y, playerGridRect.anchoredPosition.y, 1e-4f);
                Assert.AreEqual(enemyGridBasePos.x, enemyGridRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(enemyGridBasePos.y, enemyGridRect.anchoredPosition.y, 1e-4f);

                // 连续叠加二次棋盘震动后立即 ResetAllCombatFeedback：严格归零无残余
                mainView.PlayBoardShake(8f, 0.18f);
                Assert.IsTrue(mainView.IsBoardShaking);
                mainView.StepCombatFeedback(0.05f);
                mainView.PlayBoardShake(9.5f, 0.22f);
                Assert.AreNotEqual(playerGridBasePos, playerGridRect.anchoredPosition);
                mainView.ResetAllCombatFeedback();
                Assert.IsFalse(mainView.IsBoardShaking);
                Assert.AreEqual(0, mainView.ActiveFloatingTextCount);
                Assert.AreEqual(playerGridBasePos.x, playerGridRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(playerGridBasePos.y, playerGridRect.anchoredPosition.y, 1e-4f);
                Assert.AreEqual(enemyGridBasePos.x, enemyGridRect.anchoredPosition.x, 1e-4f);
                Assert.AreEqual(enemyGridBasePos.y, enemyGridRect.anchoredPosition.y, 1e-4f);

                // 共享飘字池接入后：ResetAll 回收上浮节点而非销毁，后续弹出复用同节点
                slot.PlayCategorizedFloatingText("暴击 -30", FloatingFeedbackKind.CritDamage);
                Assert.AreEqual(1, mainView.ActiveFloatingTextCount);
                int allocatedBeforeReset = mainView.PooledFloatingTextCount;
                Assert.GreaterOrEqual(allocatedBeforeReset, 1);
                mainView.ResetAllCombatFeedback();
                Assert.AreEqual(0, mainView.ActiveFloatingTextCount);
                Assert.AreEqual(allocatedBeforeReset, mainView.PooledFloatingTextCount,
                    "ResetAllCombatFeedback must recycle pooled floating nodes instead of destroying them.");
                slot.PlayCategorizedFloatingText("-12", FloatingFeedbackKind.NormalDamage);
                Assert.AreEqual(1, mainView.ActiveFloatingTextCount);
                Assert.AreEqual(allocatedBeforeReset, mainView.PooledFloatingTextCount,
                    "Shared pool must reuse recycled floating text nodes.");
                mainView.ResetAllCombatFeedback();
                Assert.AreEqual(0, mainView.ActiveFloatingTextCount);

                // SetFeedbackEnabled(false)：关闭所有反馈，受击不闪白、不震动、不留残影、不弹飘字，
                // 但 HP / 护盾数据快照仍必须正常刷新
                mainView.SetFeedbackEnabled(false);
                Assert.IsFalse(mainView.IsCombatFeedbackEnabled);
                Assert.IsFalse(slot.IsFeedbackEnabled);

                slot.PlayHitFeedback(
                    30,
                    30,
                    false,
                    "暴击 -30",
                    FloatingFeedbackKind.CritDamage,
                    remainingShield: 12,
                    maxShield: 20,
                    shieldAbsorbed: 5,
                    isHeavyHit: true);
                mainView.PlayBoardShake(8f, 0.18f);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.IsFalse(slot.IsMicroShaking);
                Assert.IsFalse(slot.IsHpDelayAnimating);
                Assert.AreEqual(slot.DisplayHpRatio, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.AreEqual(30, slot.DisplayHp);
                Assert.AreEqual(0.30f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.30f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.AreEqual(12, slot.DisplayShield);
                Assert.AreEqual(20, slot.DisplayMaxShield);
                Assert.AreEqual(0.12f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsTrue(slot.IsShieldBarVisible);
                Assert.IsFalse(mainView.IsBoardShaking);
                Assert.AreEqual(0, mainView.ActiveFloatingTextCount);

                // 关闭开关下治疗同样不弹飘字，但 HP/护盾数据刷新与残影对齐不中断
                slot.PlayHealFeedback(10, 40, "续航", remainingShield: 5, maxShield: 20);
                Assert.AreEqual(40, slot.DisplayHp);
                Assert.AreEqual(0.40f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.40f, slot.DisplayHpDelayRatio, 1e-5f);
                Assert.AreEqual(5, slot.DisplayShield);
                Assert.AreEqual(0.05f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsFalse(slot.IsHpDelayAnimating);
                Assert.IsFalse(slot.IsHitFlashing);
                Assert.IsFalse(slot.IsMicroShaking);
                Assert.AreEqual(0, mainView.ActiveFloatingTextCount);

                // 重新开启后表现反馈恢复正常触发，且不破坏已有数据
                mainView.SetFeedbackEnabled(true);
                Assert.IsTrue(mainView.IsCombatFeedbackEnabled);
                Assert.IsTrue(slot.IsFeedbackEnabled);
                slot.PlayHitFeedback(10, 30, false);
                Assert.IsTrue(slot.IsHitFlashing);
                Assert.AreEqual(30, slot.DisplayHp);
                Assert.AreEqual(0.30f, slot.DisplayHpRatio, 1e-5f);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private static UnitSlotView CreateFeedbackSlot(
            out GameObject root,
            out Image backgroundImage,
            out Image hpFill,
            out Image portraitImage)
        {
            root = new GameObject("T19_UnitSlotView", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backgroundImage = root.GetComponent<Image>();
            UnitSlotView view = root.AddComponent<UnitSlotView>();

            GameObject portraitGo = CreateImageObject("Portrait", root.transform, out portraitImage);
            GameObject hpBgGo = CreateImageObject("HpBarBg", root.transform, out Image hpBgImage);
            CreateImageObject("HpFill", hpBgGo.transform, out hpFill);

            SetField(view, "backgroundImage", backgroundImage);
            SetField(view, "portraitImage", portraitImage);
            SetField(view, "hpBarBackgroundImage", hpBgImage);
            SetField(view, "hpFillImage", hpFill);

            portraitGo.SetActive(true);
            return view;
        }

        private static GameObject CreateImageObject(string name, Transform parent, out Image image)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            image = go.GetComponent<Image>();
            image.raycastTarget = false;
            return go;
        }

        private static CharacterBase CreateUnit(string id, int maxHp)
        {
            return new CharacterBase(
                RoleType.Tank,
                TeamSide.Player,
                1,
                new SeededRandomSource(1901),
                id,
                maxHpOverride: maxHp,
                attackOverride: 20,
                defenseOverride: 10,
                speedOverride: 10);
        }

        private static BattleCombatEvent MakeAttackEvent(
            int finalAmount,
            bool isCrit = false,
            bool isBlocked = false,
            bool isPierced = false,
            bool isUltimate = false,
            int shieldAbsorbed = 0,
            int shieldAmount = 0)
        {
            return new BattleCombatEvent(
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                eventKind: finalAmount > 0 ? CombatEventKind.Attack : CombatEventKind.ZeroDamage,
                attackerSide: TeamSide.Player,
                attackerId: "P1",
                attackerSlot: 1,
                targetSide: TeamSide.Enemy,
                targetId: "E1",
                targetSlot: 1,
                rawAmount: finalAmount + shieldAbsorbed,
                finalAmount: finalAmount,
                remainingHp: Math.Max(0, 100 - finalAmount),
                maxHp: 100,
                isCrit: isCrit,
                isBlocked: isBlocked,
                isPierced: isPierced,
                isUltimate: isUltimate,
                shieldAmount: shieldAmount,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: Math.Max(shieldAmount, shieldAbsorbed));
        }

        private static void SetField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing serialized field: " + fieldName);
            field.SetValue(target, value);
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
