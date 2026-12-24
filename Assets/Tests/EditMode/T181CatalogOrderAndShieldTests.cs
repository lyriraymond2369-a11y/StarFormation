using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    /// T18.1 专项 EditMode 验收测试：
    /// 1) 防 .cctor 环：先触达 CharacterTemplateCatalog / CharacterProfileCatalog 任一侧均不抛 TypeInitializationException；
    /// 2) UnitSlotView 血条/护盾条比例与无盾隐藏（0 盾隐藏/归零、有盾按比例渲染、破盾后更新）；
    /// 3) ApplyReplaySnapshot / PlayHitFeedback 开盾与破盾实时变化；
    /// 4) BattlePipeline 护盾吸伤与 BattleCombatEvent.ShieldAmount / ShieldAbsorbed / ShieldMax 透传。
    /// </summary>
    [TestFixture]
    public class T181CatalogOrderAndShieldTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

        // ==================================================================
        // Part 1: 防 .cctor 环顺序检查
        // ==================================================================

        [Test]
        public void StaticCatalogs_BothFirstTouchOrders_DoNotThrowTypeInitializationException()
        {
            // 原环触发点：CharacterDefinition 构造时取默认职业被动不得反向触发 CharacterProfileCatalog..cctor。
            CharacterDefinition standalone = CharacterDefinition.CreateTank(
                unitId: "T181_STANDALONE_TANK",
                displayName: "独立坦克",
                title: "前排",
                rarity: RarityTier.OneStar,
                maxHp: 150,
                attack: 20,
                defense: 15,
                speed: 8,
                basicAttackName: "盾击",
                basicAttackDescription: "前排承伤",
                ultimateName: "壁垒",
                ultimateDescription: "展开护盾",
                passivePersistentLayer: "拥有【受伤降低-20】;",
                passiveTriggerLayer: string.Empty);

            Assert.AreEqual("坦克被动", standalone.PassiveName);
            Assert.AreEqual("拥有【坦克被动】;", standalone.PassiveRoleLayer);
            Assert.AreEqual(standalone.PassiveName, CharacterProfileCatalog.GetRolePassiveName(RoleType.Tank));
            Assert.AreEqual(standalone.PassiveRoleLayer, CharacterProfileCatalog.GetRolePassiveLayerText(RoleType.Tank));
            Assert.DoesNotThrow(() => RuntimeHelpers.RunClassConstructor(typeof(CharacterDefinition).TypeHandle));

            // 顺序 A：先触达 CharacterTemplateCatalog，再触达 CharacterProfileCatalog。
            ResetLazyCatalogSingletons();
            Assert.DoesNotThrow(() => RuntimeHelpers.RunClassConstructor(typeof(CharacterTemplateCatalog).TypeHandle));
            CharacterTemplateCatalog templateFirst = CharacterTemplateCatalog.Default;
            Assert.Greater(templateFirst.Count, 0);
            Assert.DoesNotThrow(() => RuntimeHelpers.RunClassConstructor(typeof(CharacterProfileCatalog).TypeHandle));
            CharacterProfileCatalog profileAfterTemplate = CharacterProfileCatalog.Default;
            Assert.Greater(profileAfterTemplate.ProfilesByUnitId.Count, 0);
            foreach (string unitId in templateFirst.GetUnitIds())
            {
                Assert.IsTrue(profileAfterTemplate.TryGetProfile(unitId, out CharacterProfile profile),
                    "Every template UnitId must have a matching profile: " + unitId);
                Assert.IsNotNull(profile);
            }

            // 顺序 B：重置 Lazy 单例后先触达 CharacterProfileCatalog，再触达 CharacterTemplateCatalog。
            ResetLazyCatalogSingletons();
            Assert.DoesNotThrow(() => RuntimeHelpers.RunClassConstructor(typeof(CharacterProfileCatalog).TypeHandle));
            CharacterProfileCatalog profileFirst = CharacterProfileCatalog.Default;
            Assert.Greater(profileFirst.ProfilesByUnitId.Count, 0);
            Assert.DoesNotThrow(() => RuntimeHelpers.RunClassConstructor(typeof(CharacterTemplateCatalog).TypeHandle));
            CharacterTemplateCatalog templateAfterProfile = CharacterTemplateCatalog.Default;
            Assert.AreEqual(templateFirst.Count, templateAfterProfile.Count);
            CollectionAssert.AreEqual(templateFirst.GetUnitIds(), templateAfterProfile.GetUnitIds());

            // 直接调用两侧 CreateDefault() 的双向顺序，均不得抛 TypeInitializationException。
            Assert.DoesNotThrow(() =>
            {
                CharacterTemplateCatalog a = CharacterTemplateCatalog.CreateDefault();
                CharacterProfileCatalog b = CharacterProfileCatalog.CreateDefault();
                Assert.Greater(b.ProfilesByUnitId.Count, a.Count,
                    "Profile catalog must include enemy/Boss profiles in addition to player templates.");
                foreach (string unitId in a.GetUnitIds())
                {
                    Assert.IsTrue(b.TryGetProfile(unitId, out CharacterProfile profile));
                    Assert.IsNotNull(profile);
                }
            });
            Assert.DoesNotThrow(() =>
            {
                CharacterProfileCatalog b = CharacterProfileCatalog.CreateDefault();
                CharacterTemplateCatalog a = CharacterTemplateCatalog.CreateDefault();
                Assert.Greater(b.ProfilesByUnitId.Count, a.Count);
            });
        }

        private static void ResetLazyCatalogSingletons()
        {
            FieldInfo templateField = typeof(CharacterTemplateCatalog).GetField("DefaultInstance", PrivateStatic);
            Assert.IsNotNull(templateField, "CharacterTemplateCatalog.DefaultInstance must exist.");
            Assert.AreEqual(typeof(Lazy<CharacterTemplateCatalog>), templateField.FieldType,
                "CharacterTemplateCatalog must defer initialization via Lazy<T> to break .cctor cycles.");
            templateField.SetValue(null, new Lazy<CharacterTemplateCatalog>(CharacterTemplateCatalog.CreateDefault));

            FieldInfo profileField = typeof(CharacterProfileCatalog).GetField("DefaultInstance", PrivateStatic);
            Assert.IsNotNull(profileField, "CharacterProfileCatalog.DefaultInstance must exist.");
            Assert.AreEqual(typeof(Lazy<CharacterProfileCatalog>), profileField.FieldType,
                "CharacterProfileCatalog must defer initialization via Lazy<T> to break .cctor cycles.");
            profileField.SetValue(null, new Lazy<CharacterProfileCatalog>(CharacterProfileCatalog.CreateDefault));
        }

        // ==================================================================
        // Part 2: UnitSlotView 血条 / 护盾条比例与无盾隐藏
        // ==================================================================

        [Test]
        public void UnitSlotView_ZeroShield_HidesBar_AndShieldGainBreakUpdatesRatio()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateSlot(
                    out root,
                    out Image hpFill,
                    out Image shieldFill,
                    out GameObject shieldBarRoot);

                CharacterBase unit = CreateUnit("T181_SHIELD_UNIT", RoleType.Tank, TeamSide.Player, 1, maxHp: 100);
                slot.BindUnit(unit);

                // 0 盾：隐藏护盾条，血条满值，比例归零。
                Assert.AreEqual(0, slot.DisplayShield);
                Assert.AreEqual(0, slot.DisplayMaxShield);
                Assert.AreEqual(0f, slot.DisplayShieldRatio, 1e-5f);
                Assert.AreEqual(1f, slot.DisplayHpRatio, 1e-5f);
                Assert.IsFalse(shieldBarRoot.activeSelf, "Shield bar must be hidden when shield is 0.");
                Assert.IsFalse(slot.IsShieldBarVisible);
                Assert.AreEqual(0f, shieldFill.fillAmount, 1e-5f);
                Assert.AreEqual(0f, shieldFill.rectTransform.anchorMax.x, 1e-5f);

                // 有盾：按 max(MaxHp, MaxShield) 分母比例渲染。
                unit.GainShield(40);
                Assert.AreEqual(40, slot.DisplayShield);
                Assert.AreEqual(40, slot.DisplayMaxShield);
                Assert.AreEqual(0.4f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsTrue(shieldBarRoot.activeSelf, "Shield bar must appear when shield > 0.");
                Assert.IsTrue(slot.IsShieldBarVisible);
                Assert.AreEqual(0.4f, shieldFill.fillAmount, 1e-5f);
                Assert.AreEqual(0.4f, shieldFill.rectTransform.anchorMax.x, 1e-5f,
                    "Shield fill anchor must render proportional width without requiring a sprite.");
                Assert.AreEqual(1f, hpFill.rectTransform.anchorMax.x, 1e-5f);

                // 叠盾并部分吸伤：峰值保持 40+20=60，剩余盾按比例回落。
                unit.GainShield(20);
                Assert.AreEqual(60, slot.DisplayShield);
                Assert.AreEqual(0.6f, slot.DisplayShieldRatio, 1e-5f);
                int absorbedPartial = unit.AbsorbDamageWithShield(25);
                Assert.AreEqual(25, absorbedPartial);
                Assert.AreEqual(35, slot.DisplayShield);
                Assert.AreEqual(60, slot.DisplayMaxShield);
                Assert.AreEqual(0.35f, slot.DisplayShieldRatio, 1e-5f);
                Assert.AreEqual(0.35f, shieldFill.rectTransform.anchorMax.x, 1e-5f);

                // 破盾：归零、隐藏护盾条、峰值清零，HP 未被扣减。
                int absorbedBreak = unit.AbsorbDamageWithShield(35);
                Assert.AreEqual(35, absorbedBreak);
                Assert.AreEqual(0, unit.CurrentShield);
                Assert.AreEqual(0, unit.MaxShield);
                Assert.AreEqual(0, slot.DisplayShield);
                Assert.AreEqual(0, slot.DisplayMaxShield);
                Assert.AreEqual(0f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsFalse(shieldBarRoot.activeSelf, "Shield bar must be hidden after shield breaks.");
                Assert.AreEqual(0f, shieldFill.fillAmount, 1e-5f);
                Assert.AreEqual(0f, shieldFill.rectTransform.anchorMax.x, 1e-5f);
                Assert.AreEqual(100, unit.CurrentHp);

                // 血量下降时血条按比例渲染。
                unit.TakeDamage(30);
                Assert.AreEqual(0.7f, slot.DisplayHpRatio, 1e-5f);
                Assert.AreEqual(0.7f, hpFill.rectTransform.anchorMax.x, 1e-5f);
                Assert.IsFalse(shieldBarRoot.activeSelf);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        [Test]
        public void UnitSlotView_ApplyReplaySnapshot_AndPlayHitFeedback_OpenAndBreakShield()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateSlot(
                    out root,
                    out Image _,
                    out Image shieldFill,
                    out GameObject shieldBarRoot);
                CharacterBase unit = CreateUnit("T181_REPLAY_UNIT", RoleType.Balanced, TeamSide.Player, 2, maxHp: 100);
                slot.BindUnit(unit);

                // ApplyReplaySnapshot 开盾：50 / max(100, 50) = 0.5。
                slot.ApplyReplaySnapshot(100, 100, true, 50, 50);
                Assert.AreEqual(50, slot.DisplayShield);
                Assert.AreEqual(0.5f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsTrue(shieldBarRoot.activeSelf);
                Assert.AreEqual(0.5f, shieldFill.rectTransform.anchorMax.x, 1e-5f);

                // PlayHitFeedback 护盾部分吸收：盾 50 -> 30，血量不变。
                slot.PlayHitFeedback(0, 100, false, "护盾 -20", FloatingFeedbackKind.ZeroDamage, 30, 50);
                Assert.AreEqual(100, slot.DisplayHp);
                Assert.AreEqual(30, slot.DisplayShield);
                Assert.AreEqual(50, slot.DisplayMaxShield);
                Assert.AreEqual(0.3f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsTrue(shieldBarRoot.activeSelf);

                // PlayHitFeedback 破盾：盾 30 -> 0，隐藏并归零。
                slot.PlayHitFeedback(0, 100, false, "破盾 -30", FloatingFeedbackKind.ZeroDamage, 0, 0);
                Assert.AreEqual(0, slot.DisplayShield);
                Assert.AreEqual(0, slot.DisplayMaxShield);
                Assert.AreEqual(0f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsFalse(shieldBarRoot.activeSelf);
                Assert.AreEqual(0f, shieldFill.rectTransform.anchorMax.x, 1e-5f);

                // 先开盾，再以阵亡快照强制清盾隐藏。
                slot.ApplyReplaySnapshot(100, 100, true, 25, 25);
                Assert.IsTrue(shieldBarRoot.activeSelf);
                slot.ApplyReplaySnapshot(0, 100, false, 25, 25);
                Assert.AreEqual(0, slot.DisplayShield);
                Assert.AreEqual(0f, slot.DisplayHpRatio, 1e-5f);
                Assert.IsFalse(shieldBarRoot.activeSelf);

                // PlayHealFeedback 同样透传护盾快照。
                slot.PlayHealFeedback(10, 10, "续航", 15, 20);
                Assert.AreEqual(10, slot.DisplayHp);
                Assert.AreEqual(15, slot.DisplayShield);
                Assert.AreEqual(0.15f, slot.DisplayShieldRatio, 1e-5f);
                Assert.IsTrue(shieldBarRoot.activeSelf);
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // Part 3: BattlePipeline 护盾吸伤与事件透传
        // ==================================================================

        [Test]
        public void BattlePipeline_UnitShieldAbsorbsDamage_AndCombatEventExposesShieldFields()
        {
            CharacterBase player = CreateUnit("T181_PLAYER", RoleType.Tank, TeamSide.Player, 1, maxHp: 200, atk: 5, spd: 1);
            CharacterBase enemy = CreateUnit("T181_ENEMY", RoleType.DPS, TeamSide.Enemy, 1, maxHp: 200, atk: 20, spd: 10);
            int initialHp = player.CurrentHp;

            Assert.AreEqual(30, player.GainShield(30));
            Assert.AreEqual(30, player.CurrentShield);
            Assert.AreEqual(30, player.MaxShield);

            var pipeline = new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new NoProcRandomSource());
            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { enemy });
            Assert.IsTrue(pipeline.StepRound());

            // 敌方 SPD 10 先手攻击玩家，rawDamage=20 完全被单位护盾吸收。
            BattleCombatEvent hit = pipeline.CombatEvents.FirstOrDefault(e => e.TargetId == "T181_PLAYER");
            Assert.IsNotNull(hit, "Expected a combat event targeting the shielded player.");
            Assert.AreEqual(0, hit.FinalAmount, "Shield must absorb the full incoming damage.");
            Assert.AreEqual(initialHp, hit.RemainingHp, "HP must remain untouched while shield covers damage.");
            Assert.AreEqual(20, hit.ShieldAbsorbed, "ShieldAbsorbed must expose absorbed damage.");
            Assert.AreEqual(10, hit.ShieldAmount, "ShieldAmount must expose remaining shield.");
            Assert.AreEqual(30, hit.ShieldMax, "ShieldMax must expose shield peak.");
            Assert.AreEqual(10, player.CurrentShield);
            Assert.AreEqual(initialHp, player.CurrentHp);
            Assert.IsTrue(hit.TriggerTags.Contains("护盾"), "Shield absorption must add the 护盾 trigger tag.");

            BattleActionRecord action = pipeline.ActionLog.FirstOrDefault(a => a.TargetId == "T181_PLAYER");
            Assert.IsNotNull(action);
            Assert.AreEqual(10, action.TargetRemainingShield);
            Assert.AreEqual(20, action.TargetShieldAbsorbed);
            Assert.AreEqual(30, action.TargetMaxShield);

            // 下一轮再打 20：先扣剩余 10 盾破盾，余下 10 进 HP。
            Assert.IsTrue(pipeline.StepRound());
            BattleCombatEvent breakEvent = pipeline.CombatEvents
                .Where(e => e.TargetId == "T181_PLAYER")
                .Skip(1)
                .FirstOrDefault();
            Assert.IsNotNull(breakEvent);
            Assert.AreEqual(10, breakEvent.ShieldAbsorbed);
            Assert.AreEqual(0, breakEvent.ShieldAmount);
            Assert.AreEqual(0, breakEvent.ShieldMax);
            Assert.AreEqual(10, breakEvent.FinalAmount);
            Assert.AreEqual(initialHp - 10, breakEvent.RemainingHp);
            Assert.AreEqual(0, player.CurrentShield);
            Assert.AreEqual(0, player.MaxShield);
        }

        [Test]
        public void BattleCombatEvent_ShieldFields_ClampNegativeAndKeepMaxAtLeastCurrent()
        {
            var evt = new BattleCombatEvent(
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Enemy,
                eventKind: CombatEventKind.Attack,
                attackerSide: TeamSide.Enemy,
                attackerId: "A",
                attackerSlot: 1,
                targetSide: TeamSide.Player,
                targetId: "B",
                targetSlot: 1,
                rawAmount: 20,
                finalAmount: 0,
                remainingHp: 100,
                maxHp: 100,
                shieldAmount: -5,
                shieldAbsorbed: -3,
                shieldMax: -8);

            Assert.AreEqual(0, evt.ShieldAmount);
            Assert.AreEqual(0, evt.ShieldAbsorbed);
            Assert.AreEqual(0, evt.ShieldMax);

            var positive = new BattleCombatEvent(
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Enemy,
                eventKind: CombatEventKind.Attack,
                attackerSide: TeamSide.Enemy,
                attackerId: "A",
                attackerSlot: 1,
                targetSide: TeamSide.Player,
                targetId: "B",
                targetSlot: 1,
                rawAmount: 20,
                finalAmount: 0,
                remainingHp: 100,
                maxHp: 100,
                shieldAmount: 25,
                shieldAbsorbed: 10,
                shieldMax: 10);

            Assert.AreEqual(25, positive.ShieldAmount);
            Assert.AreEqual(10, positive.ShieldAbsorbed);
            Assert.AreEqual(25, positive.ShieldMax, "ShieldMax must never be smaller than ShieldAmount.");
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        /// <summary>
        /// 永不触发暴击/格挡/破击判定的确定性随机源：固定返回上界，
        /// 避免默认 Guid 种子在护盾数值用例中随机触发格挡导致伤害断言抖动。
        /// </summary>
        private sealed class NoProcRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max)
            {
                return max;
            }
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            RoleType roleType,
            TeamSide teamSide,
            int slotIndex,
            int maxHp = 100,
            int atk = 10,
            int def = 0,
            int spd = 10)
        {
            return new CharacterBase(
                roleType,
                teamSide,
                slotIndex,
                randomSource: null,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd);
        }

        private static UnitSlotView CreateSlot(
            out GameObject root,
            out Image hpFill,
            out Image shieldFill,
            out GameObject shieldBarRoot)
        {
            root = new GameObject("T181_UnitSlotView");
            UnitSlotView view = root.AddComponent<UnitSlotView>();

            GameObject hpBg = CreateUiObject("HpBarBg", root.transform);
            Image hpBgImage = hpBg.GetComponent<Image>();
            GameObject hpFillObj = CreateUiObject("HpFill", hpBg.transform);
            hpFill = hpFillObj.GetComponent<Image>();

            shieldBarRoot = CreateUiObject("ShieldBarRoot", root.transform);
            Image shieldBgImage = shieldBarRoot.GetComponent<Image>();
            GameObject shieldFillObj = CreateUiObject("ShieldFill", shieldBarRoot.transform);
            shieldFill = shieldFillObj.GetComponent<Image>();

            SetField(view, "hpBarBackgroundImage", hpBgImage);
            SetField(view, "hpFillImage", hpFill);
            SetField(view, "shieldBarRoot", shieldBarRoot);
            SetField(view, "shieldBarBackgroundImage", shieldBgImage);
            SetField(view, "shieldFillImage", shieldFill);
            SetField(view, "hideShieldBarWhenEmpty", true);
            // floatingFeedbackText / backgroundImage 留空，避免 EditMode 下启动飘字/闪白协程。
            return view;
        }

        private static GameObject CreateUiObject(string name, Transform parent)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            obj.transform.SetParent(parent, false);
            Image image = obj.GetComponent<Image>();
            image.raycastTarget = false;
            return obj;
        }

        private static void SetField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing field: " + fieldName);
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
