using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T21 元素反应系统 + 【元素摆脱】 + 技能倍率展示 EditMode 单元测试：
    /// 覆盖方向性矩阵、全部 8 种反应分支（绽放分水/雷两档）、九宫格边界与防递归、
    /// 己方小回合状态推进、技能倍率显示与解释窗文本。
    /// </summary>
    public sealed class T21ElementReactionsAndMultiplierTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly ElementType[] AllReactiveElements =
        {
            ElementType.Hydro,
            ElementType.Pyro,
            ElementType.Anemo,
            ElementType.Electro,
            ElementType.Cryo,
            ElementType.Dendro,
            ElementType.Geo
        };

        private static readonly ElementType[] SwirlAndCrystalElements =
        {
            ElementType.Hydro,
            ElementType.Pyro,
            ElementType.Electro,
            ElementType.Cryo,
            ElementType.Dendro
        };

        // ==================================================================
        // Part 1: 方向性解析器与枚举工具
        // ==================================================================

        [Test]
        public void ElementReactionResolver_DirectionMatrix_CoversAllEightReactionsAndIrreversiblePairs()
        {
            // 可逆向：蒸发
            AssertReaction(ElementType.Hydro, ElementType.Pyro, ElementReactionType.Vaporize);
            AssertReaction(ElementType.Pyro, ElementType.Hydro, ElementReactionType.Vaporize);

            // 不可逆向：融化（仅火+冰；冰+火返回 None）
            AssertReaction(ElementType.Pyro, ElementType.Cryo, ElementReactionType.Melt);
            AssertReaction(ElementType.Cryo, ElementType.Pyro, ElementReactionType.None);

            // 可逆向：超导
            AssertReaction(ElementType.Cryo, ElementType.Electro, ElementReactionType.Superconduct);
            AssertReaction(ElementType.Electro, ElementType.Cryo, ElementReactionType.Superconduct);

            // 可逆向：超载
            AssertReaction(ElementType.Pyro, ElementType.Electro, ElementReactionType.Overload);
            AssertReaction(ElementType.Electro, ElementType.Pyro, ElementReactionType.Overload);

            // 可逆向：感电
            AssertReaction(ElementType.Hydro, ElementType.Electro, ElementReactionType.ElectroCharged);
            AssertReaction(ElementType.Electro, ElementType.Hydro, ElementReactionType.ElectroCharged);

            // 可逆向：绽放（水）
            AssertReaction(ElementType.Dendro, ElementType.Hydro, ElementReactionType.BloomHydro);
            AssertReaction(ElementType.Hydro, ElementType.Dendro, ElementReactionType.BloomHydro);

            // 可逆向：绽放（雷）
            AssertReaction(ElementType.Dendro, ElementType.Electro, ElementReactionType.BloomElectro);
            AssertReaction(ElementType.Electro, ElementType.Dendro, ElementReactionType.BloomElectro);

            // 扩散：仅风+X（水/火/雷/冰/草）；X+风不触发，风+岩/岩+风不触发
            foreach (ElementType x in SwirlAndCrystalElements)
            {
                AssertReaction(ElementType.Anemo, x, ElementReactionType.Swirl);
                AssertReaction(x, ElementType.Anemo, ElementReactionType.None);
                AssertReaction(ElementType.Geo, x, ElementReactionType.Crystallize);
                AssertReaction(x, ElementType.Geo, ElementReactionType.None);
            }

            AssertReaction(ElementType.Anemo, ElementType.Geo, ElementReactionType.None);
            AssertReaction(ElementType.Geo, ElementType.Anemo, ElementReactionType.None);

            // 同元素与任一方 None 不反应
            foreach (ElementType a in AllReactiveElements)
            {
                AssertReaction(a, a, ElementReactionType.None);
                AssertReaction(ElementType.None, a, ElementReactionType.None);
                AssertReaction(a, ElementType.None, ElementReactionType.None);
            }

            AssertReaction(ElementType.None, ElementType.None, ElementReactionType.None);

            // 实例入口与默认单例一致
            Assert.AreEqual(ElementReactionType.Vaporize, ElementReactionResolver.Default.Resolve(ElementType.Hydro, ElementType.Pyro));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementReactionResolver.ResolveReaction((ElementType)99, ElementType.Pyro));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementReactionResolver.ResolveReaction(ElementType.Hydro, (ElementType)99));
        }

        [Test]
        public void ElementReactionResolver_EnumUtility_NamesValidationAndScalingBoundaries()
        {
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined(ElementReactionType.None));
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined(ElementReactionType.Crystallize));
            Assert.IsFalse(ElementReactionTypeUtility.IsDefined((ElementReactionType)(-1)));
            Assert.IsFalse(ElementReactionTypeUtility.IsDefined((ElementReactionType)10));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementReactionTypeUtility.Validate((ElementReactionType)10, "reaction"));

            Assert.AreEqual("无", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.None));
            Assert.AreEqual("蒸发", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Vaporize));
            Assert.AreEqual("融化", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Melt));
            Assert.AreEqual("超导", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Superconduct));
            Assert.AreEqual("超载", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Overload));
            Assert.AreEqual("感电", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.ElectroCharged));
            Assert.AreEqual("绽放（水）", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.BloomHydro));
            Assert.AreEqual("绽放（雷）", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.BloomElectro));
            Assert.AreEqual("扩散", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Swirl));
            Assert.AreEqual("结晶", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Crystallize));

            Assert.AreEqual(0, ElementReactionResolver.GetAmplifyingDamageUpPercent(ElementReactionType.None));
            Assert.AreEqual(0.5, ElementReactionResolver.GetAmplifyingDamageUpPercent(ElementReactionType.Vaporize), 1e-9);
            Assert.AreEqual(1.0, ElementReactionResolver.GetAmplifyingDamageUpPercent(ElementReactionType.Melt), 1e-9);
            Assert.AreEqual(0.0, ElementReactionResolver.GetAmplifyingDamageUpPercent(ElementReactionType.Overload), 1e-9);

            // 50%/100% 比例缩放与 AwayFromZero 取整
            Assert.AreEqual(10, ElementReactionResolver.ScaleReactionAmount(20, 0.5));
            Assert.AreEqual(15, ElementReactionResolver.ScaleReactionAmount(30, 0.5));
            Assert.AreEqual(8, ElementReactionResolver.ScaleReactionAmount(15, 0.5));
            Assert.AreEqual(20, ElementReactionResolver.ScaleReactionAmount(20, 1.0));
            Assert.AreEqual(0, ElementReactionResolver.ScaleReactionAmount(0, 0.5));
            Assert.AreEqual(0, ElementReactionResolver.ScaleReactionAmount(-5, 0.5));
            Assert.AreEqual(0, ElementReactionResolver.ScaleReactionAmount(20, 0.0));
            Assert.AreEqual(0, ElementReactionResolver.ScaleReactionAmount(20, double.NaN));
            Assert.AreEqual(0, ElementReactionResolver.ScaleReactionAmount(20, double.PositiveInfinity));
        }

        // ==================================================================
        // Part 2: 【元素摆脱-3】与持续状态
        // ==================================================================

        [Test]
        public void CharacterBase_ElementClear_DefaultThreeTurns_RefreshAndPassiveOverride()
        {
            CharacterBase unit = CreateUnit("EC_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 100);
            Assert.AreEqual(3, unit.ElementClearMaxTurns);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);

            var events = new List<(ElementType Previous, ElementType Current)>();
            unit.ElementAttachmentChanged += (_, previous, current) => events.Add((previous, current));

            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(3, unit.ElementClearRemainingTurns);
            Assert.AreEqual(1, events.Count);

            // 第 1 个己方小回合：保留，剩余 2
            OwnerSmallTurnTickResult tick1 = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(tick1.ElementCleared);
            Assert.AreEqual(ElementType.None, tick1.ClearedElement);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(2, unit.ElementClearRemainingTurns);

            // 第 2 个己方小回合：保留，剩余 1
            OwnerSmallTurnTickResult tick2 = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(tick2.ElementCleared);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);

            // 同元素刷新倒计时：重置为 3
            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(3, unit.ElementClearRemainingTurns);
            Assert.AreEqual(1, events.Count, "Refreshing the same element must not raise a change event.");

            Assert.IsFalse(unit.TickOwnerSmallTurnStart().ElementCleared);
            Assert.IsFalse(unit.TickOwnerSmallTurnStart().ElementCleared);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);

            // 第 3 个己方小回合：自动清除为 None
            OwnerSmallTurnTickResult tick3 = unit.TickOwnerSmallTurnStart();
            Assert.IsTrue(tick3.ElementCleared);
            Assert.AreEqual(ElementType.Hydro, tick3.ClearedElement);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual((ElementType.Hydro, ElementType.None), events[1]);

            // 已清除后继续推进不重复触发
            OwnerSmallTurnTickResult tick4 = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(tick4.ElementCleared);
            Assert.AreEqual(2, events.Count);

            // 被动 【元素摆脱-2】 覆写全局默认 3
            CharacterProfile fastProfile = CreateProfile(persistentLayer: "拥有【元素摆脱-2】;");
            CharacterBase fastUnit = CreateUnit("EC_FAST", RoleType.DPS, TeamSide.Player, 1, maxHp: 100, profile: fastProfile);
            Assert.AreEqual(2, fastUnit.ElementClearMaxTurns);
            fastUnit.ApplyElementAttachment(ElementType.Cryo);
            Assert.AreEqual(2, fastUnit.ElementClearRemainingTurns);
            Assert.IsFalse(fastUnit.TickOwnerSmallTurnStart().ElementCleared);
            Assert.AreEqual(ElementType.Cryo, fastUnit.AttachedElement);
            Assert.AreEqual(1, fastUnit.ElementClearRemainingTurns);
            OwnerSmallTurnTickResult fastClear = fastUnit.TickOwnerSmallTurnStart();
            Assert.IsTrue(fastClear.ElementCleared);
            Assert.AreEqual(ElementType.Cryo, fastClear.ClearedElement);
            Assert.AreEqual(ElementType.None, fastUnit.AttachedElement);

            // SetElementClearTurns 校验与剩余回合夹紧
            CharacterBase clampUnit = CreateUnit("EC_CLAMP", RoleType.DPS, TeamSide.Player, 1, maxHp: 100);
            Assert.Throws<ArgumentOutOfRangeException>(() => clampUnit.SetElementClearTurns(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => clampUnit.SetElementClearTurns(-2));
            clampUnit.SetElementClearTurns(4);
            Assert.AreEqual(4, clampUnit.ElementClearMaxTurns);
            clampUnit.ApplyElementAttachment(ElementType.Electro);
            Assert.AreEqual(4, clampUnit.ElementClearRemainingTurns);
            clampUnit.SetElementClearTurns(2);
            Assert.AreEqual(2, clampUnit.ElementClearMaxTurns);
            Assert.AreEqual(2, clampUnit.ElementClearRemainingTurns, "Remaining turns must clamp to the new smaller cap.");
            clampUnit.SetElementClearTurns(5);
            Assert.AreEqual(5, clampUnit.ElementClearMaxTurns);
            Assert.AreEqual(2, clampUnit.ElementClearRemainingTurns, "Raising the cap must not increase remaining turns.");

            // 显式清空归零倒计时
            clampUnit.ClearElementAttachment();
            Assert.AreEqual(ElementType.None, clampUnit.AttachedElement);
            Assert.AreEqual(0, clampUnit.ElementClearRemainingTurns);
        }

        [Test]
        public void BattlePipeline_ElementClear_TicksOnOwnerSmallTurnsAndClearsOnThird()
        {
            CharacterBase attacker = CreateUnit("EC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 10, spd: 10);
            CharacterBase target = CreateUnit("EC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("EC_ATK", ElementType.Hydro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：命中附着水（剩余 3），敌方小回合开始推进为 2
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.Hydro, target.AttachedElement);
            Assert.AreEqual(2, target.ElementClearRemainingTurns);

            // 后续改为无元素普攻，避免同元素命中刷新倒计时
            pipeline.ClearUnitAttackElements();

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.Hydro, target.AttachedElement);
            Assert.AreEqual(1, target.ElementClearRemainingTurns);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Element must clear after the 3rd owner small turn.");
            Assert.AreEqual(0, target.ElementClearRemainingTurns);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.None, target.AttachedElement);
            Assert.AreEqual(0, target.ElementClearRemainingTurns);
        }

        [Test]
        public void CharacterBase_ParasiteTicksAndDeathCleanup_ResetAllElementalStatuses()
        {
            CharacterBase unit = CreateUnit("ST_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            Assert.IsFalse(unit.HasParasite);
            Assert.IsFalse(unit.ParasiteEffect.IsActive);

            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyParasite(-1, 3, "src"));
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyParasite(20, -1, "src"));
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyParasite(20, 3, "src", (ElementReactionType)99));

            unit.ApplyParasite(20, 3, "src-a", ElementReactionType.BloomHydro);
            Assert.IsTrue(unit.HasParasite);
            Assert.AreEqual(20, unit.ParasiteEffect.DamagePerTurn);
            Assert.AreEqual(3, unit.ParasiteEffect.RemainingTurns);
            Assert.AreEqual("src-a", unit.ParasiteEffect.SourceUnitId);
            Assert.AreEqual(ElementReactionType.BloomHydro, unit.ParasiteEffect.SourceReactionType);

            OwnerSmallTurnTickResult t1 = unit.TickOwnerSmallTurnStart();
            Assert.IsTrue(t1.ParasiteTriggered);
            Assert.AreEqual(20, t1.ParasiteDamage);
            Assert.AreEqual("src-a", t1.ParasiteSourceUnitId);
            Assert.AreEqual(ElementReactionType.BloomHydro, t1.ParasiteReactionType);
            Assert.AreEqual(2, t1.ParasiteRemainingTurnsAfterTick);
            Assert.AreEqual(2, unit.ParasiteEffect.RemainingTurns);

            OwnerSmallTurnTickResult t2 = unit.TickOwnerSmallTurnStart();
            Assert.IsTrue(t2.ParasiteTriggered);
            Assert.AreEqual(1, t2.ParasiteRemainingTurnsAfterTick);
            Assert.AreEqual(1, unit.ParasiteEffect.RemainingTurns);

            OwnerSmallTurnTickResult t3 = unit.TickOwnerSmallTurnStart();
            Assert.IsTrue(t3.ParasiteTriggered);
            Assert.AreEqual(0, t3.ParasiteRemainingTurnsAfterTick);
            Assert.IsFalse(unit.HasParasite);
            Assert.IsFalse(unit.ParasiteEffect.IsActive);

            OwnerSmallTurnTickResult t4 = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(t4.ParasiteTriggered);
            Assert.AreEqual(0, t4.ParasiteDamage);

            // 阵亡清空附着、元素摆脱剩余、超导、电流感应与寄生
            unit.ApplyElementAttachment(ElementType.Hydro);
            unit.ApplySuperconductVulnerability(4);
            unit.ApplyElectroChargedMark();
            unit.ApplyParasite(30, 2, "src-b", ElementReactionType.BloomElectro);
            Assert.AreEqual(3, unit.ElementClearRemainingTurns);
            Assert.IsTrue(unit.HasSuperconductVulnerability);
            Assert.IsTrue(unit.HasElectroChargedMark);
            Assert.IsTrue(unit.HasParasite);

            unit.TakeDamage(unit.MaxHp);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasSuperconductVulnerability);
            Assert.IsFalse(unit.HasElectroChargedMark);
            Assert.IsFalse(unit.HasParasite);
            Assert.IsFalse(unit.ParasiteEffect.IsActive);

            // 阵亡后不再接受附着/状态，状态推进返回默认结果
            unit.ApplyElementAttachment(ElementType.Pyro);
            unit.ApplyElectroChargedMark();
            unit.ApplySuperconductVulnerability(4);
            unit.ApplyParasite(20, 3, "src-c");
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.IsFalse(unit.HasElectroChargedMark);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasParasite);
            OwnerSmallTurnTickResult deadTick = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(deadTick.ParasiteTriggered);
            Assert.IsFalse(deadTick.ElementCleared);
            Assert.IsFalse(deadTick.SuperconductExpired);
        }

        // ==================================================================
        // Part 3: 增幅反应（蒸发 / 融化）
        // ==================================================================

        [Test]
        public void BattlePipeline_Vaporize_BothDirections_AddsFiftyPercentDamage_AndCanBeDisabled()
        {
            // 基线：20 攻击无元素命中无附着目标 = 20 伤害
            CharacterBase baselineAttacker = CreateUnit("VAP_BASE_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase baselineTarget = CreateUnit("VAP_BASE_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            BattlePipeline baselinePipeline = CreatePipeline();
            baselinePipeline.SetUnitAttackElement("VAP_BASE_ATK", ElementType.Hydro);
            baselinePipeline.Initialize(new ICharacterBase[] { baselineAttacker }, new ICharacterBase[] { baselineTarget });
            Assert.IsTrue(baselinePipeline.StepRound());
            BattleCombatEvent baselineEvent = baselinePipeline.CombatEvents.First(e => e.AttackerId == "VAP_BASE_ATK");
            Assert.AreEqual(20, baselineEvent.FinalAmount);
            Assert.AreEqual(ElementReactionType.None, baselineEvent.ReactionType);
            Assert.AreEqual(ElementType.Hydro, baselineTarget.AttachedElement);

            // 水 + 火 → 蒸发：+50% 伤害，消耗目标原附着
            CharacterBase attacker = CreateUnit("VAP_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("VAP_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("VAP_ATK", ElementType.Hydro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "VAP_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(30, main.FinalAmount);
            Assert.AreEqual(30, main.RawAmount);
            Assert.AreEqual(ElementReactionType.Vaporize, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("蒸发"));
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Reaction must consume the target's attached element.");
            Assert.AreEqual(470, target.CurrentHp);
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.AttackerId == "VAP_ATK"));
            BattleActionRecord record = pipeline.ActionLog.First(a => a.ActorId == "VAP_ATK");
            Assert.AreEqual(ElementReactionType.Vaporize, record.ReactionType);
            Assert.IsTrue(record.TriggerTags.Contains("蒸发"));

            // 火 + 水 → 蒸发（可逆向）
            CharacterBase reverseAttacker = CreateUnit("VAP_REV_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase reverseTarget = CreateUnit("VAP_REV_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            reverseTarget.ApplyElementAttachment(ElementType.Hydro);
            BattlePipeline reversePipeline = CreatePipeline();
            reversePipeline.SetUnitAttackElement("VAP_REV_ATK", ElementType.Pyro);
            reversePipeline.Initialize(new ICharacterBase[] { reverseAttacker }, new ICharacterBase[] { reverseTarget });
            Assert.IsTrue(reversePipeline.StepRound());
            BattleCombatEvent reverseMain = reversePipeline.CombatEvents.First(e => e.AttackerId == "VAP_REV_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(30, reverseMain.FinalAmount);
            Assert.AreEqual(ElementReactionType.Vaporize, reverseMain.ReactionType);
            Assert.AreEqual(ElementType.None, reverseTarget.AttachedElement);

            // 关闭元素反应开关后：同元素组合只按普通附着覆盖处理，无增伤
            CharacterBase offAttacker = CreateUnit("VAP_OFF_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase offTarget = CreateUnit("VAP_OFF_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            offTarget.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline offPipeline = CreatePipeline();
            offPipeline.SetElementReactionsEnabled(false);
            offPipeline.SetUnitAttackElement("VAP_OFF_ATK", ElementType.Hydro);
            offPipeline.Initialize(new ICharacterBase[] { offAttacker }, new ICharacterBase[] { offTarget });
            Assert.IsTrue(offPipeline.StepRound());
            BattleCombatEvent offMain = offPipeline.CombatEvents.First(e => e.AttackerId == "VAP_OFF_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, offMain.FinalAmount);
            Assert.AreEqual(ElementReactionType.None, offMain.ReactionType);
            Assert.IsFalse(offMain.TriggerTags.Contains("蒸发"));
            Assert.AreEqual(ElementType.Hydro, offTarget.AttachedElement);
        }

        [Test]
        public void BattlePipeline_Melt_OnlyPyroOnCryo_DealsHundredPercentBonus_ReverseOnlyOverwrites()
        {
            // 火 + 冰 → 融化：+100% 伤害，消耗冰附着
            CharacterBase attacker = CreateUnit("MELT_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("MELT_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Cryo);
            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("MELT_ATK", ElementType.Pyro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "MELT_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(40, main.FinalAmount);
            Assert.AreEqual(40, main.RawAmount);
            Assert.AreEqual(ElementReactionType.Melt, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("融化"));
            Assert.AreEqual(ElementType.None, target.AttachedElement);
            Assert.AreEqual(460, target.CurrentHp);

            // 冰 + 火 → 不触发融化：仅按普通附着覆盖为冰，伤害保持 20
            CharacterBase reverseAttacker = CreateUnit("MELT_REV_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase reverseTarget = CreateUnit("MELT_REV_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            reverseTarget.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline reversePipeline = CreatePipeline();
            reversePipeline.SetUnitAttackElement("MELT_REV_ATK", ElementType.Cryo);
            reversePipeline.Initialize(new ICharacterBase[] { reverseAttacker }, new ICharacterBase[] { reverseTarget });
            Assert.IsTrue(reversePipeline.StepRound());

            BattleCombatEvent reverseMain = reversePipeline.CombatEvents.First(e => e.AttackerId == "MELT_REV_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, reverseMain.FinalAmount);
            Assert.AreEqual(ElementReactionType.None, reverseMain.ReactionType);
            Assert.IsFalse(reverseMain.TriggerTags.Contains("融化"));
            Assert.IsTrue(reverseMain.TriggerTags.Contains("元素附着-冰"));
            Assert.AreEqual(ElementType.Cryo, reverseTarget.AttachedElement);
            Assert.AreEqual(480, reverseTarget.CurrentHp);
        }

        // ==================================================================
        // Part 4: 超导 / 超载 / 感电 / 绽放 / 扩散 / 结晶
        // ==================================================================

        [Test]
        public void BattlePipeline_Superconduct_AppliesFourTurnVulnerability_AndAmplifiesFollowingDamage()
        {
            // 基础单元：超导易伤默认 4 个己方小回合，第 4 次推进到期
            CharacterBase unit = CreateUnit("SC_TICK_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            Assert.AreEqual(4, ElementReactionResolver.SuperconductDurationTurns);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasSuperconductVulnerability);
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplySuperconductVulnerability(-1));

            unit.ApplySuperconductVulnerability();
            Assert.AreEqual(4, unit.SuperconductVulnerabilityTurns);
            Assert.IsTrue(unit.HasSuperconductVulnerability);
            for (int expectedAfter = 3; expectedAfter >= 1; expectedAfter--)
            {
                OwnerSmallTurnTickResult tick = unit.TickOwnerSmallTurnStart();
                Assert.IsFalse(tick.SuperconductExpired);
                Assert.AreEqual(expectedAfter, unit.SuperconductVulnerabilityTurns);
                Assert.IsTrue(unit.HasSuperconductVulnerability);
            }

            OwnerSmallTurnTickResult expireTick = unit.TickOwnerSmallTurnStart();
            Assert.IsTrue(expireTick.SuperconductExpired);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasSuperconductVulnerability);
            Assert.IsFalse(unit.TickOwnerSmallTurnStart().SuperconductExpired);

            // 管线：冰 + 雷 → 超导，命中后施加 4 回合【受伤提升-50】，后续命中 +50% 伤害
            CharacterBase attacker = CreateUnit("SC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 500, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("SC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 600, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Electro);

            int vulnerabilityTurnsAtApply = -1;
            BattlePipeline pipeline = CreatePipeline();
            pipeline.ActionExecuted += record =>
            {
                if (record.ReactionType == ElementReactionType.Superconduct)
                {
                    vulnerabilityTurnsAtApply = target.SuperconductVulnerabilityTurns;
                }
            };
            pipeline.SetUnitAttackElement("SC_ATK", ElementType.Cryo);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：冰+雷触发超导，本次伤害 20（易伤在命中后挂载），随后敌方小回合推进 4→3
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(4, vulnerabilityTurnsAtApply, "Superconduct must apply 4 vulnerability turns.");
            BattleCombatEvent mainRound1 = pipeline.CombatEvents.First(e => e.AttackerId == "SC_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, mainRound1.FinalAmount);
            Assert.AreEqual(ElementReactionType.Superconduct, mainRound1.ReactionType);
            Assert.IsTrue(mainRound1.TriggerTags.Contains("超导"));
            Assert.AreEqual(ElementType.None, target.AttachedElement);
            Assert.AreEqual(3, target.SuperconductVulnerabilityTurns);
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Superconduct
                && e.TargetId == "SC_TGT"
                && e.TriggerTags.Contains("超导")
                && e.TriggerTags.Contains("受伤提升-50")
                && e.FinalAmount == 4));

            // 后续无元素普攻，易伤期间 20 × 1.5 = 30，到期后恢复 20
            pipeline.ClearUnitAttackElements();
            int[] expectedDamages = { 30, 30, 30, 20 };
            int[] expectedTurnsAfterRound = { 2, 1, 0, 0 };
            for (int i = 0; i < expectedDamages.Length; i++)
            {
                Assert.IsTrue(pipeline.StepRound());
                BattleCombatEvent hit = pipeline.CombatEvents
                    .Where(e => e.AttackerId == "SC_ATK" && !e.IsReactionSecondary)
                    .Skip(1 + i)
                    .First();
                Assert.AreEqual(expectedDamages[i], hit.FinalAmount, "Unexpected damage in follow-up round " + (i + 2));
                Assert.AreEqual(expectedTurnsAfterRound[i], target.SuperconductVulnerabilityTurns);
            }

            Assert.AreEqual(130, target.MaxHp - target.CurrentHp, "Total damage across 5 rounds: 20 + 30 + 30 + 30 + 20 = 130.");
            Assert.IsTrue(pipeline.CombatEvents.Any(e => e.TriggerTags.Contains("受伤提升-50") && e.FinalAmount == 30));
        }

        [Test]
        public void BattlePipeline_Overload_SplashesFiftyPercentToAttackerTargetAndOrthogonalNeighbors_NoRecursion()
        {
            CharacterBase attacker = CreateUnit("OV_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("OV_TGT", RoleType.Tank, TeamSide.Enemy, 5, maxHp: 500, atk: 0, spd: 1);
            CharacterBase front = CreateUnit("OV_FRONT", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up = CreateUnit("OV_UP", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind = CreateUnit("OV_BEHIND", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down = CreateUnit("OV_DOWN", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase diagonal = CreateUnit("OV_DIAG", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);

            target.ApplyElementAttachment(ElementType.Electro);
            // 相邻目标预先附着水元素：超载二次溅射给火附着时不得递归触发蒸发
            behind.ApplyElementAttachment(ElementType.Hydro);

            var attachmentsAtMainResolve = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline = CreatePipeline(new FixedTargetSelector("OV_TGT"));
            pipeline.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Overload)
                {
                    return;
                }

                attachmentsAtMainResolve["OV_ATK"] = attacker.AttachedElement;
                attachmentsAtMainResolve["OV_TGT"] = target.AttachedElement;
                attachmentsAtMainResolve["OV_FRONT"] = front.AttachedElement;
                attachmentsAtMainResolve["OV_UP"] = up.AttachedElement;
                attachmentsAtMainResolve["OV_BEHIND"] = behind.AttachedElement;
                attachmentsAtMainResolve["OV_DOWN"] = down.AttachedElement;
                attachmentsAtMainResolve["OV_DIAG"] = diagonal.AttachedElement;
            };
            pipeline.SetUnitAttackElement("OV_ATK", ElementType.Pyro);
            pipeline.Initialize(
                new ICharacterBase[] { attacker },
                new ICharacterBase[] { target, front, up, behind, down, diagonal });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "OV_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Overload, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("超载"));
            Assert.AreEqual(470, target.CurrentHp, "Main target takes main hit 20 plus 50% splash 10.");
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_TGT"], "Overload secondary hit attaches Pyro to the target.");

            // 超载二次溅射：攻击方 + 受击方 + 上方(4) + 后方(8) + 下方(6) = 5 个目标，各 50% = 10 伤害
            List<BattleCombatEvent> secondary = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Overload && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(5, secondary.Count);
            CollectionAssert.AreEquivalent(
                new[] { "OV_ATK", "OV_TGT", "OV_UP", "OV_BEHIND", "OV_DOWN" },
                secondary.Select(e => e.TargetId).ToArray());
            foreach (BattleCombatEvent hit in secondary)
            {
                Assert.IsTrue(hit.IsReactionSecondary);
                Assert.AreEqual(ElementReactionType.Overload, hit.ReactionType);
                Assert.AreEqual(10, hit.RawAmount);
                Assert.AreEqual(10, hit.FinalAmount);
                Assert.IsTrue(hit.TriggerTags.Contains("超载"));
                Assert.IsTrue(hit.TriggerTags.Contains("元素附着-火"));
                Assert.AreEqual(ElementType.Pyro, hit.AttachedElement);
            }

            Assert.AreEqual(390, attacker.CurrentHp, "Attacker also takes 50% splash damage.");
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_ATK"]);
            Assert.AreEqual(290, up.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_UP"]);
            Assert.AreEqual(290, behind.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_BEHIND"], "Secondary attachment overwrites Hydro without Vaporize.");
            Assert.AreEqual(290, down.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_DOWN"]);

            // 前方与对角非相邻目标不受溅射
            Assert.AreEqual(300, front.CurrentHp);
            Assert.AreEqual(ElementType.None, attachmentsAtMainResolve["OV_FRONT"]);
            Assert.AreEqual(300, diagonal.CurrentHp);
            Assert.AreEqual(ElementType.None, attachmentsAtMainResolve["OV_DIAG"]);

            // 防递归：二次命中不产生任何蒸发/融化等连锁反应事件
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.ReactionType != ElementReactionType.None && e.ReactionType != ElementReactionType.Overload));
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.ReactionType == ElementReactionType.Overload && !e.IsReactionSecondary));
        }

        [Test]
        public void BattlePipeline_Overload_GridBoundaries_DoNotCrossEdges()
        {
            // 边界 1：受击方位于 1 号位（左前列），仅下方 2 与后方 4 在九宫格内
            CharacterBase attacker1 = CreateUnit("OVB1_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target1 = CreateUnit("OVB1_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down1 = CreateUnit("OVB1_DOWN", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind1 = CreateUnit("OVB1_BEHIND", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase far1 = CreateUnit("OVB1_FAR", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);
            target1.ApplyElementAttachment(ElementType.Electro);

            var ovb1Attachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline1 = CreatePipeline(new FixedTargetSelector("OVB1_TGT"));
            pipeline1.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Overload)
                {
                    return;
                }

                ovb1Attachments["OVB1_ATK"] = attacker1.AttachedElement;
                ovb1Attachments["OVB1_TGT"] = target1.AttachedElement;
                ovb1Attachments["OVB1_DOWN"] = down1.AttachedElement;
                ovb1Attachments["OVB1_BEHIND"] = behind1.AttachedElement;
                ovb1Attachments["OVB1_FAR"] = far1.AttachedElement;
            };
            pipeline1.SetUnitAttackElement("OVB1_ATK", ElementType.Pyro);
            pipeline1.Initialize(
                new ICharacterBase[] { attacker1 },
                new ICharacterBase[] { target1, down1, behind1, far1 });

            Assert.DoesNotThrow(() => Assert.IsTrue(pipeline1.StepRound()));
            List<BattleCombatEvent> secondary1 = pipeline1.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Overload && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(4, secondary1.Count);
            CollectionAssert.AreEquivalent(
                new[] { "OVB1_ATK", "OVB1_TGT", "OVB1_DOWN", "OVB1_BEHIND" },
                secondary1.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(270, target1.CurrentHp);
            Assert.AreEqual(290, down1.CurrentHp);
            Assert.AreEqual(290, behind1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_DOWN"]);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_BEHIND"]);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_TGT"]);
            Assert.AreEqual(300, far1.CurrentHp);
            Assert.AreEqual(ElementType.None, ovb1Attachments["OVB1_FAR"]);
            Assert.AreEqual(390, attacker1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_ATK"]);

            // 边界 2：受击方位于 9 号位（右后列），仅上方 8 在九宫格内（后方/下方越界，前方 6 不属超载受击方向）
            CharacterBase attacker2 = CreateUnit("OVB9_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target2 = CreateUnit("OVB9_TGT", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up2 = CreateUnit("OVB9_UP", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase front2 = CreateUnit("OVB9_FRONT", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase far2 = CreateUnit("OVB9_FAR", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            target2.ApplyElementAttachment(ElementType.Electro);

            var ovb9Attachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline2 = CreatePipeline(new FixedTargetSelector("OVB9_TGT"));
            pipeline2.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Overload)
                {
                    return;
                }

                ovb9Attachments["OVB9_TGT"] = target2.AttachedElement;
                ovb9Attachments["OVB9_UP"] = up2.AttachedElement;
                ovb9Attachments["OVB9_FRONT"] = front2.AttachedElement;
                ovb9Attachments["OVB9_FAR"] = far2.AttachedElement;
            };
            pipeline2.SetUnitAttackElement("OVB9_ATK", ElementType.Pyro);
            pipeline2.Initialize(
                new ICharacterBase[] { attacker2 },
                new ICharacterBase[] { target2, up2, front2, far2 });

            Assert.DoesNotThrow(() => Assert.IsTrue(pipeline2.StepRound()));
            List<BattleCombatEvent> secondary2 = pipeline2.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Overload && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(3, secondary2.Count);
            CollectionAssert.AreEquivalent(
                new[] { "OVB9_ATK", "OVB9_TGT", "OVB9_UP" },
                secondary2.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(270, target2.CurrentHp);
            Assert.AreEqual(290, up2.CurrentHp);
            Assert.AreEqual(300, front2.CurrentHp, "Front neighbor is not a target of Overload (only up/behind/down).");
            Assert.AreEqual(300, far2.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb9Attachments["OVB9_UP"]);
            Assert.AreEqual(ElementType.Pyro, ovb9Attachments["OVB9_TGT"]);
            Assert.AreEqual(ElementType.None, ovb9Attachments["OVB9_FRONT"]);
            Assert.AreEqual(ElementType.None, ovb9Attachments["OVB9_FAR"]);
            Assert.AreEqual(390, attacker2.CurrentHp);
        }

        [Test]
        public void BattlePipeline_ElectroCharged_ChainsHundredPercentToMarkedEnemies_DedupsTarget()
        {
            CharacterBase attacker = CreateUnit("ECH_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("ECH_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            CharacterBase markedA = CreateUnit("ECH_MARKED_A", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase markedB = CreateUnit("ECH_MARKED_B", RoleType.Tank, TeamSide.Enemy, 3, maxHp: 300, atk: 0, spd: 1);
            CharacterBase unmarked = CreateUnit("ECH_UNMARKED", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);

            target.ApplyElementAttachment(ElementType.Hydro);
            markedA.ApplyElectroChargedMark();
            markedB.ApplyElectroChargedMark();

            BattlePipeline pipeline = CreatePipeline(new FixedTargetSelector("ECH_TGT"));
            pipeline.SetUnitAttackElement("ECH_ATK", ElementType.Electro);
            pipeline.Initialize(
                new ICharacterBase[] { attacker },
                new ICharacterBase[] { target, markedA, markedB, unmarked });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "ECH_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.ElectroCharged, main.ReactionType);
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Electro-Charged consumes target's Hydro.");

            // 受击目标获得【电流感应】；已标记的敌方单位受到 100% 传导伤害；未标记单位不受影响
            Assert.IsTrue(target.HasElectroChargedMark);
            Assert.IsTrue(markedA.HasElectroChargedMark);
            Assert.IsTrue(markedB.HasElectroChargedMark);
            Assert.IsFalse(unmarked.HasElectroChargedMark);

            List<BattleCombatEvent> chains = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.ElectroCharged && e.IsReactionSecondary)
                .ToList();
            Assert.AreEqual(2, chains.Count);
            CollectionAssert.AreEquivalent(new[] { "ECH_MARKED_A", "ECH_MARKED_B" }, chains.Select(e => e.TargetId).ToArray());
            foreach (BattleCombatEvent chain in chains)
            {
                Assert.AreEqual(20, chain.RawAmount);
                Assert.AreEqual(20, chain.FinalAmount);
                Assert.AreEqual(ElementReactionType.ElectroCharged, chain.ReactionType);
                Assert.IsTrue(chain.IsReactionSecondary);
                Assert.IsTrue(chain.TriggerTags.Contains("感电"));
                Assert.IsTrue(chain.TriggerTags.Contains("电流感应"));
                Assert.AreEqual(ElementType.None, chain.AttachedElement);
            }

            // 本次受击目标已结算主伤害 20，不再被自身传导重复扣血
            Assert.AreEqual(280, target.CurrentHp);
            Assert.AreEqual(280, markedA.CurrentHp);
            Assert.AreEqual(280, markedB.CurrentHp);
            Assert.AreEqual(300, unmarked.CurrentHp);
            Assert.AreEqual(ElementType.None, unmarked.AttachedElement);
        }

        [Test]
        public void BattlePipeline_BloomHydro_Parasite20For3Turns_AndHealsSource()
        {
            CharacterBase attacker = CreateUnit("BH_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("BH_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            attacker.TakeDamage(150); // 250 / 400，为回血留出空间
            target.ApplyElementAttachment(ElementType.Dendro);

            int parasiteDamageAtApply = -1;
            int parasiteTurnsAtApply = -1;
            int sourceHpAtApply = -1;
            ElementReactionType parasiteReactionAtApply = ElementReactionType.None;
            string parasiteSourceAtApply = null;

            BattlePipeline pipeline = CreatePipeline();
            pipeline.ActionExecuted += record =>
            {
                if (record.ReactionType == ElementReactionType.BloomHydro)
                {
                    parasiteDamageAtApply = target.ParasiteEffect.DamagePerTurn;
                    parasiteTurnsAtApply = target.ParasiteEffect.RemainingTurns;
                    parasiteReactionAtApply = target.ParasiteEffect.SourceReactionType;
                    parasiteSourceAtApply = target.ParasiteEffect.SourceUnitId;
                    sourceHpAtApply = attacker.CurrentHp;
                }
            };
            pipeline.SetUnitAttackElement("BH_ATK", ElementType.Hydro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：水 + 草 → 绽放（水）：寄生-20 × 3 回合并立即为攻击者【生命恢复-20】
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(20, parasiteDamageAtApply);
            Assert.AreEqual(3, parasiteTurnsAtApply);
            Assert.AreEqual(ElementReactionType.BloomHydro, parasiteReactionAtApply);
            Assert.AreEqual("BH_ATK", parasiteSourceAtApply);
            Assert.AreEqual(270, sourceHpAtApply, "Immediate 【生命恢复-20】 must heal the source by 20.");

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "BH_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.BloomHydro, main.ReactionType);
            Assert.AreEqual(ElementType.None, target.AttachedElement);

            // 同回合敌方小回合开始：寄生第 1 次跳伤 20，并给存活施加者回血 20
            Assert.AreEqual(460, target.CurrentHp);
            Assert.AreEqual(290, attacker.CurrentHp);
            Assert.IsTrue(target.HasParasite);
            Assert.AreEqual(2, target.ParasiteEffect.RemainingTurns);

            pipeline.ClearUnitAttackElements();

            // 第 2 回合：寄生第 2 次跳伤
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(420, target.CurrentHp);
            Assert.AreEqual(310, attacker.CurrentHp);
            Assert.IsTrue(target.HasParasite);
            Assert.AreEqual(1, target.ParasiteEffect.RemainingTurns);

            // 第 3 回合：寄生第 3 次跳伤后到期清除
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(380, target.CurrentHp);
            Assert.AreEqual(330, attacker.CurrentHp);
            Assert.IsFalse(target.HasParasite);
            Assert.IsFalse(target.ParasiteEffect.IsActive);

            // 第 4 回合：不再触发寄生跳伤与回血
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(360, target.CurrentHp);
            Assert.AreEqual(330, attacker.CurrentHp);

            List<BattleCombatEvent> parasiteTicks = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Attack
                    && e.IsReactionSecondary
                    && e.ReactionType == ElementReactionType.BloomHydro
                    && e.TargetId == "BH_TGT"
                    && e.TriggerTags.Contains("寄生-20"))
                .ToList();
            Assert.AreEqual(3, parasiteTicks.Count);
            Assert.IsTrue(parasiteTicks.All(e => e.FinalAmount == 20 && e.RawAmount == 20));
            Assert.AreEqual(3, parasiteTicks.Max(e => e.RoundIndex));

            List<BattleCombatEvent> healEvents = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Heal && e.ReactionType == ElementReactionType.BloomHydro)
                .ToList();
            Assert.AreEqual(4, healEvents.Count, "1 immediate Bloom heal + 3 parasite tick heals.");
            Assert.IsTrue(healEvents.All(e => e.TargetId == "BH_ATK" && e.FinalAmount == 20));
        }

        [Test]
        public void BattlePipeline_BloomElectro_Parasite30For2Turns_AndHealsSource()
        {
            CharacterBase attacker = CreateUnit("BE_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("BE_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            attacker.TakeDamage(150); // 250 / 400
            target.ApplyElementAttachment(ElementType.Dendro);

            int parasiteDamageAtApply = -1;
            int parasiteTurnsAtApply = -1;
            int sourceHpAtApply = -1;
            ElementReactionType parasiteReactionAtApply = ElementReactionType.None;

            BattlePipeline pipeline = CreatePipeline();
            pipeline.ActionExecuted += record =>
            {
                if (record.ReactionType == ElementReactionType.BloomElectro)
                {
                    parasiteDamageAtApply = target.ParasiteEffect.DamagePerTurn;
                    parasiteTurnsAtApply = target.ParasiteEffect.RemainingTurns;
                    parasiteReactionAtApply = target.ParasiteEffect.SourceReactionType;
                    sourceHpAtApply = attacker.CurrentHp;
                }
            };
            pipeline.SetUnitAttackElement("BE_ATK", ElementType.Electro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：雷 + 草 → 绽放（雷）：寄生-30 × 2 回合并立即【生命恢复-30】
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(30, parasiteDamageAtApply);
            Assert.AreEqual(2, parasiteTurnsAtApply);
            Assert.AreEqual(ElementReactionType.BloomElectro, parasiteReactionAtApply);
            Assert.AreEqual(280, sourceHpAtApply, "Immediate 【生命恢复-30】 must heal the source by 30.");

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "BE_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.BloomElectro, main.ReactionType);
            Assert.AreEqual(ElementType.None, target.AttachedElement);

            // 同回合敌方小回合开始：第 1 次跳伤 30
            Assert.AreEqual(450, target.CurrentHp);
            Assert.AreEqual(310, attacker.CurrentHp);
            Assert.IsTrue(target.HasParasite);
            Assert.AreEqual(1, target.ParasiteEffect.RemainingTurns);

            pipeline.ClearUnitAttackElements();

            // 第 2 回合：第 2 次跳伤后到期清除
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(400, target.CurrentHp);
            Assert.AreEqual(340, attacker.CurrentHp);
            Assert.IsFalse(target.HasParasite);
            Assert.IsFalse(target.ParasiteEffect.IsActive);

            // 第 3 回合：无寄生跳伤
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(380, target.CurrentHp);
            Assert.AreEqual(340, attacker.CurrentHp);

            List<BattleCombatEvent> parasiteTicks = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Attack
                    && e.IsReactionSecondary
                    && e.ReactionType == ElementReactionType.BloomElectro
                    && e.TargetId == "BE_TGT"
                    && e.TriggerTags.Contains("寄生-30"))
                .ToList();
            Assert.AreEqual(2, parasiteTicks.Count);
            Assert.IsTrue(parasiteTicks.All(e => e.FinalAmount == 30 && e.RawAmount == 30));
            Assert.AreEqual(2, parasiteTicks.Max(e => e.RoundIndex));

            List<BattleCombatEvent> healEvents = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Heal && e.ReactionType == ElementReactionType.BloomElectro)
                .ToList();
            Assert.AreEqual(3, healEvents.Count, "1 immediate Bloom heal + 2 parasite tick heals.");
            Assert.IsTrue(healEvents.All(e => e.TargetId == "BE_ATK" && e.FinalAmount == 30));
        }

        [Test]
        public void BattlePipeline_BloomParasite_SkipsHealWhenSourceIsDead()
        {
            CharacterBase source = CreateUnit("BLOOM_SRC", RoleType.DPS, TeamSide.Player, 1, maxHp: 100, atk: 20, def: 0, spd: 10);
            CharacterBase ally = CreateUnit("BLOOM_ALLY", RoleType.Tank, TeamSide.Player, 2, maxHp: 500, atk: 5, def: 0, spd: 1);
            CharacterBase target = CreateUnit("BLOOM_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 100, def: 0, spd: 1);
            source.TakeDamage(30); // 70 / 100
            target.ApplyElementAttachment(ElementType.Dendro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("BLOOM_SRC", ElementType.Hydro);
            pipeline.Initialize(new ICharacterBase[] { source, ally }, new ICharacterBase[] { target });

            // 第 1 回合：施加者先手触发水绽放并获得即时回血；随后被高攻敌人击杀
            Assert.IsTrue(pipeline.StepRound());
            Assert.IsFalse(source.IsAlive);
            Assert.AreEqual(0, source.CurrentHp);
            Assert.IsTrue(ally.IsAlive);
            Assert.IsTrue(target.HasParasite);
            Assert.AreEqual(2, target.ParasiteEffect.RemainingTurns, "One parasite tick already happened in round 1.");
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.Heal
                && e.TargetId == "BLOOM_SRC"
                && e.RoundIndex == 1));

            // 第 2、3 回合：施加者已阵亡，寄生跳伤照常结算但跳过回血
            Assert.IsTrue(pipeline.StepRound());
            Assert.IsTrue(pipeline.StepRound());
            Assert.IsTrue(pipeline.StepRound());

            List<BattleCombatEvent> parasiteTicks = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.Attack
                    && e.ReactionType == ElementReactionType.BloomHydro
                    && e.TargetId == "BLOOM_TGT"
                    && e.TriggerTags.Contains("寄生-20"))
                .ToList();
            Assert.AreEqual(3, parasiteTicks.Count);

            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.Heal
                && e.TargetId == "BLOOM_SRC"
                && e.RoundIndex >= 2), "Dead source must not receive parasite heal in later rounds.");
            Assert.AreEqual(400, target.CurrentHp, "500 - 20 main - 3×20 parasite - 4×5 ally hits = 400.");
        }

        [Test]
        public void BattlePipeline_Crystallize_GrantsFiftyPercentShieldToAttacker()
        {
            CharacterBase attacker = CreateUnit("CRY_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("CRY_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Pyro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("CRY_ATK", ElementType.Geo);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "CRY_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Crystallize, main.ReactionType);
            Assert.AreEqual(ElementType.None, target.AttachedElement);
            Assert.AreEqual(480, target.CurrentHp);

            // 攻击者获得本次伤害 50% 的护盾，并反映在实时护盾字段
            Assert.AreEqual(10, attacker.CurrentShield, "Crystallize shield must equal 50% of damage dealt.");
            Assert.AreEqual(10, attacker.MaxShield);

            BattleCombatEvent shieldEvent = pipeline.CombatEvents.First(e =>
                e.EventKind == CombatEventKind.BuffTriggered && e.ReactionType == ElementReactionType.Crystallize);
            Assert.IsTrue(shieldEvent.IsReactionSecondary);
            Assert.AreEqual("CRY_ATK", shieldEvent.TargetId);
            Assert.AreEqual(10, shieldEvent.RawAmount);
            Assert.AreEqual(10, shieldEvent.FinalAmount);
            Assert.AreEqual(10, shieldEvent.ShieldAmount);
            Assert.IsTrue(shieldEvent.TriggerTags.Contains("结晶"));
            Assert.IsTrue(shieldEvent.TriggerTags.Contains("结晶护盾"));
        }

        [Test]
        public void BattlePipeline_Swirl_SplashesFiftyPercentWithOriginalElement_NoRecursion()
        {
            CharacterBase attacker = CreateUnit("SW_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("SW_TGT", RoleType.Tank, TeamSide.Enemy, 5, maxHp: 500, atk: 0, spd: 1);
            CharacterBase front = CreateUnit("SW_FRONT", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up = CreateUnit("SW_UP", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind = CreateUnit("SW_BEHIND", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down = CreateUnit("SW_DOWN", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase diagonal = CreateUnit("SW_DIAG", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);

            target.ApplyElementAttachment(ElementType.Pyro);
            // 相邻目标预先附着冰：扩散施加火附着的二次命中不得递归触发融化
            front.ApplyElementAttachment(ElementType.Cryo);

            var swirlAttachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline = CreatePipeline(new FixedTargetSelector("SW_TGT"));
            pipeline.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Swirl)
                {
                    return;
                }

                swirlAttachments["SW_TGT"] = target.AttachedElement;
                swirlAttachments["SW_FRONT"] = front.AttachedElement;
                swirlAttachments["SW_UP"] = up.AttachedElement;
                swirlAttachments["SW_BEHIND"] = behind.AttachedElement;
                swirlAttachments["SW_DOWN"] = down.AttachedElement;
                swirlAttachments["SW_DIAG"] = diagonal.AttachedElement;
            };
            pipeline.SetUnitAttackElement("SW_ATK", ElementType.Anemo);
            pipeline.Initialize(
                new ICharacterBase[] { attacker },
                new ICharacterBase[] { target, front, up, behind, down, diagonal });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "SW_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Swirl, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("扩散"));
            Assert.AreEqual(480, target.CurrentHp);
            Assert.AreEqual(ElementType.None, swirlAttachments["SW_TGT"], "Swirl consumes the target's original element.");

            // 周围前/后/上/下受到 50% 伤害并附带原元素（火）附着
            List<BattleCombatEvent> secondary = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Swirl && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(4, secondary.Count);
            CollectionAssert.AreEquivalent(
                new[] { "SW_FRONT", "SW_UP", "SW_BEHIND", "SW_DOWN" },
                secondary.Select(e => e.TargetId).ToArray());
            foreach (BattleCombatEvent hit in secondary)
            {
                Assert.IsTrue(hit.IsReactionSecondary);
                Assert.AreEqual(ElementReactionType.Swirl, hit.ReactionType);
                Assert.AreEqual(10, hit.RawAmount);
                Assert.AreEqual(10, hit.FinalAmount);
                Assert.IsTrue(hit.TriggerTags.Contains("扩散"));
                Assert.IsTrue(hit.TriggerTags.Contains("元素附着-火"));
                Assert.AreEqual(ElementType.Pyro, hit.AttachedElement);
            }

            Assert.AreEqual(290, front.CurrentHp, "Cryo neighbor takes plain 50% splash without Melt amplification.");
            Assert.AreEqual(ElementType.Pyro, swirlAttachments["SW_FRONT"]);
            Assert.AreEqual(290, up.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, swirlAttachments["SW_UP"]);
            Assert.AreEqual(290, behind.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, swirlAttachments["SW_BEHIND"]);
            Assert.AreEqual(290, down.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, swirlAttachments["SW_DOWN"]);

            // 对角非相邻目标不受影响；攻击者不受扩散伤害
            Assert.AreEqual(300, diagonal.CurrentHp);
            Assert.AreEqual(ElementType.None, swirlAttachments["SW_DIAG"]);
            Assert.AreEqual(400, attacker.CurrentHp);
            Assert.AreEqual(0, attacker.CurrentShield);

            // 防递归：仅本次扩散，不产生任何其他反应事件
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.ReactionType != ElementReactionType.None && e.ReactionType != ElementReactionType.Swirl));
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.ReactionType == ElementReactionType.Swirl && !e.IsReactionSecondary));
        }

        [Test]
        public void BattlePipeline_Swirl_GridBoundaries_DoNotCrossEdges()
        {
            // 边界 1：受击方 1 号位，仅下方 2 与后方 4 为相邻槽位
            CharacterBase attacker1 = CreateUnit("SWB1_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target1 = CreateUnit("SWB1_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down1 = CreateUnit("SWB1_DOWN", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind1 = CreateUnit("SWB1_BEHIND", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase far1 = CreateUnit("SWB1_FAR", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);
            target1.ApplyElementAttachment(ElementType.Pyro);

            var swb1Attachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline1 = CreatePipeline(new FixedTargetSelector("SWB1_TGT"));
            pipeline1.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Swirl)
                {
                    return;
                }

                swb1Attachments["SWB1_TGT"] = target1.AttachedElement;
                swb1Attachments["SWB1_DOWN"] = down1.AttachedElement;
                swb1Attachments["SWB1_BEHIND"] = behind1.AttachedElement;
                swb1Attachments["SWB1_FAR"] = far1.AttachedElement;
            };
            pipeline1.SetUnitAttackElement("SWB1_ATK", ElementType.Anemo);
            pipeline1.Initialize(
                new ICharacterBase[] { attacker1 },
                new ICharacterBase[] { target1, down1, behind1, far1 });

            Assert.DoesNotThrow(() => Assert.IsTrue(pipeline1.StepRound()));
            List<BattleCombatEvent> secondary1 = pipeline1.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Swirl && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(2, secondary1.Count);
            CollectionAssert.AreEquivalent(new[] { "SWB1_DOWN", "SWB1_BEHIND" }, secondary1.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(280, target1.CurrentHp);
            Assert.AreEqual(ElementType.None, swb1Attachments["SWB1_TGT"]);
            Assert.AreEqual(290, down1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, swb1Attachments["SWB1_DOWN"]);
            Assert.AreEqual(290, behind1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, swb1Attachments["SWB1_BEHIND"]);
            Assert.AreEqual(300, far1.CurrentHp);
            Assert.AreEqual(ElementType.None, swb1Attachments["SWB1_FAR"]);

            // 边界 2：受击方 9 号位，仅上方 8 与前方 6 为相邻槽位
            CharacterBase attacker2 = CreateUnit("SWB9_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target2 = CreateUnit("SWB9_TGT", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up2 = CreateUnit("SWB9_UP", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase front2 = CreateUnit("SWB9_FRONT", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase far2 = CreateUnit("SWB9_FAR", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            target2.ApplyElementAttachment(ElementType.Electro);

            var swb9Attachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline2 = CreatePipeline(new FixedTargetSelector("SWB9_TGT"));
            pipeline2.ActionExecuted += record =>
            {
                if (record.ReactionType != ElementReactionType.Swirl)
                {
                    return;
                }

                swb9Attachments["SWB9_TGT"] = target2.AttachedElement;
                swb9Attachments["SWB9_UP"] = up2.AttachedElement;
                swb9Attachments["SWB9_FRONT"] = front2.AttachedElement;
                swb9Attachments["SWB9_FAR"] = far2.AttachedElement;
            };
            pipeline2.SetUnitAttackElement("SWB9_ATK", ElementType.Anemo);
            pipeline2.Initialize(
                new ICharacterBase[] { attacker2 },
                new ICharacterBase[] { target2, up2, front2, far2 });

            Assert.DoesNotThrow(() => Assert.IsTrue(pipeline2.StepRound()));
            List<BattleCombatEvent> secondary2 = pipeline2.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Swirl && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(2, secondary2.Count);
            CollectionAssert.AreEquivalent(new[] { "SWB9_UP", "SWB9_FRONT" }, secondary2.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(280, target2.CurrentHp);
            Assert.AreEqual(ElementType.None, swb9Attachments["SWB9_TGT"]);
            Assert.AreEqual(290, up2.CurrentHp);
            Assert.AreEqual(ElementType.Electro, swb9Attachments["SWB9_UP"]);
            Assert.AreEqual(290, front2.CurrentHp);
            Assert.AreEqual(ElementType.Electro, swb9Attachments["SWB9_FRONT"]);
            Assert.AreEqual(300, far2.CurrentHp);
            Assert.AreEqual(ElementType.None, swb9Attachments["SWB9_FAR"]);
        }

        // ==================================================================
        // Part 5: 词条与技能倍率展示
        // ==================================================================

        [Test]
        public void KeywordCatalog_T21_RegistersFiveKeywords_AndParserExtractsElementClearTurns()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            KeywordTextParser parser = new KeywordTextParser(catalog);

            Assert.AreEqual(39, catalog.Count);
            Assert.AreEqual("kw_element_clear", KeywordEffectIds.ElementClear);
            Assert.AreEqual("kw_electro_charged", KeywordEffectIds.ElectroCharged);
            Assert.AreEqual("kw_parasite", KeywordEffectIds.Parasite);
            Assert.AreEqual("kw_crystal_shield", KeywordEffectIds.CrystalShield);
            Assert.AreEqual("kw_hp_regen", KeywordEffectIds.HpRegen);

            AssertKeyword(catalog, "kw_element_clear", "元素摆脱", KeywordCategory.Special, isStackable: false);
            AssertKeyword(catalog, "kw_electro_charged", "电流感应", KeywordCategory.Control, isStackable: false);
            AssertKeyword(catalog, "kw_parasite", "寄生", KeywordCategory.Control, isStackable: false);
            AssertKeyword(catalog, "kw_crystal_shield", "结晶护盾", KeywordCategory.Defense, isStackable: true);
            AssertKeyword(catalog, "kw_hp_regen", "生命恢复", KeywordCategory.Support, isStackable: true);

            Assert.IsTrue(catalog.TryGetById("kw_element_clear", out KeywordDefinition elementClear));
            StringAssert.Contains("{0}", elementClear.ValueDescriptionTemplate);
            Assert.AreEqual("附着元素后，经过 3 个己方小回合自动清除当前元素", elementClear.FormatDescription(3));

            Assert.IsTrue(catalog.TryGetById("kw_parasite", out KeywordDefinition parasite));
            StringAssert.Contains("{0}", parasite.ValueDescriptionTemplate);
            Assert.AreEqual("每个己方小回合开始时受到 20 点伤害，并使施加者获得【生命恢复-20】", parasite.FormatDescription(20));

            Assert.IsTrue(catalog.TryGetById("kw_hp_regen", out KeywordDefinition hpRegen));
            StringAssert.Contains("{0}", hpRegen.ValueDescriptionTemplate);
            Assert.AreEqual("恢复 20 点生命值", hpRegen.FormatDescription(20));

            Assert.IsTrue(catalog.TryGetById("kw_crystal_shield", out KeywordDefinition crystalShield));
            Assert.IsFalse(string.IsNullOrWhiteSpace(crystalShield.ShortDescription));
            StringAssert.Contains("50%", crystalShield.ShortDescription);

            // 【元素摆脱-N】提取：合法正整数
            Assert.IsTrue(parser.TryExtractElementClearTurns("拥有【元素摆脱-3】;", out int turns3));
            Assert.AreEqual(3, turns3);
            Assert.IsTrue(parser.TryExtractElementClearTurns("附着后【元素摆脱-2】", out int turns2));
            Assert.AreEqual(2, turns2);

            // 非法/缺省/无关键词不误判
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素摆脱-0】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素摆脱】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素附着-水】与【护盾-400】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns(null, out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("   ", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns(string.Empty, out _));

            // 与既有整数令牌共存的文本仍能提取
            Assert.IsTrue(parser.TryExtractElementClearTurns("获得【护盾-400】并【元素摆脱-3】，同时【元素附着-雷】", out int mixedTurns));
            Assert.AreEqual(3, mixedTurns);
        }

        [Test]
        public void SkillMultiplier_ProfileAndDefinition_DefaultsValidationAndFormatting()
        {
            // 旧构造签名默认倍率 1.0（合法向后兼容）
            CharacterProfile legacyProfile = new CharacterProfile(
                displayName: "倍率测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "测试大招",
                ultimateDescription: "终结技。");
            Assert.AreEqual(1.0, legacyProfile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.0, legacyProfile.UltimateMultiplier, 1e-9);
            Assert.AreEqual("倍率：100% 攻击力", CharacterProfile.FormatMultiplierLine(legacyProfile.BasicAttackMultiplier));
            Assert.AreEqual("倍率：100% 攻击力", CharacterProfile.FormatMultiplierLine(legacyProfile.UltimateMultiplier));

            CharacterProfile scaledProfile = new CharacterProfile(
                displayName: "倍率测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "测试大招",
                ultimateDescription: "终结技。",
                basicAttackMultiplier: 1.25,
                ultimateMultiplier: 2.0);
            Assert.AreEqual(1.25, scaledProfile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(2.0, scaledProfile.UltimateMultiplier, 1e-9);

            Assert.AreEqual("倍率：100% 攻击力", CharacterProfile.FormatMultiplierLine(1.0));
            Assert.AreEqual("倍率：150% 攻击力", CharacterProfile.FormatMultiplierLine(1.5));
            Assert.AreEqual("倍率：175% 攻击力", CharacterProfile.FormatMultiplierLine(1.75));
            Assert.AreEqual("倍率：200% 攻击力", CharacterProfile.FormatMultiplierLine(2.0));
            Assert.AreEqual("倍率：112.5% 攻击力", CharacterProfile.FormatMultiplierLine(1.125));
            Assert.AreEqual("倍率：0% 攻击力", CharacterProfile.FormatMultiplierLine(0.0));
            Assert.AreEqual("倍率：0% 攻击力", CharacterProfile.FormatMultiplierLine(-1.0));
            Assert.AreEqual("倍率：0% 攻击力", CharacterProfile.FormatMultiplierLine(double.NaN));
            Assert.AreEqual("倍率：0% 攻击力", CharacterProfile.FormatMultiplierLine(double.PositiveInfinity));

            // 非法倍率校验
            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterProfile(
                displayName: "非法倍率",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "大招",
                ultimateDescription: "终结技。",
                basicAttackMultiplier: -0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterProfile(
                displayName: "非法倍率",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "大招",
                ultimateDescription: "终结技。",
                ultimateMultiplier: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterProfile(
                displayName: "非法倍率",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "大招",
                ultimateDescription: "终结技。",
                ultimateMultiplier: double.PositiveInfinity));

            // CharacterDefinition 显式倍率、副本投影保留与校验
            CharacterDefinition definition = new CharacterDefinition(
                unitId: "T21_MULT_DEF",
                displayName: "倍率测试",
                title: "测试",
                roleType: RoleType.DPS,
                rarity: RarityTier.OneStar,
                maxHp: 120,
                attack: 20,
                defense: 5,
                speed: 10,
                basicAttackName: "测试普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "测试大招",
                ultimateDescription: "终结技。",
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty,
                basicAttackMultiplier: 1.25,
                ultimateMultiplier: 1.75);
            Assert.AreEqual(1.25, definition.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.75, definition.UltimateMultiplier, 1e-9);

            CharacterDefinition updated = definition
                .WithStats(definition.MaxHp + 10, definition.Attack + 2, definition.Defense, definition.Speed)
                .WithRarity(RarityTier.ThreeStar)
                .WithElement(ElementType.Hydro);
            Assert.AreEqual(1.25, updated.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.75, updated.UltimateMultiplier, 1e-9);

            CharacterProfile projected = updated.ToCharacterProfile();
            Assert.AreEqual(1.25, projected.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.75, projected.UltimateMultiplier, 1e-9);
            Assert.AreEqual(ElementType.Hydro, projected.Element);
            Assert.AreEqual("倍率：125% 攻击力", CharacterProfile.FormatMultiplierLine(projected.BasicAttackMultiplier));
            Assert.AreEqual("倍率：175% 攻击力", CharacterProfile.FormatMultiplierLine(projected.UltimateMultiplier));

            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterDefinition(
                unitId: "T21_BAD_DEF",
                displayName: "非法倍率",
                title: "测试",
                roleType: RoleType.DPS,
                rarity: RarityTier.OneStar,
                maxHp: 100,
                attack: 10,
                defense: 5,
                speed: 10,
                basicAttackName: "普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "大招",
                ultimateDescription: "终结技。",
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty,
                ultimateMultiplier: -1.0));

            // 默认模板目录：普攻 100%，大招设计倍率 150%–200% 且贯穿到档案目录
            CharacterTemplateCatalog templateCatalog = CharacterTemplateCatalog.Default;
            Assert.AreEqual(7, templateCatalog.All.Count);
            foreach (CharacterDefinition def in templateCatalog.All)
            {
                Assert.AreEqual(1.0, def.BasicAttackMultiplier, 1e-9, "Default basic multiplier must be 100%: " + def.UnitId);
                Assert.That(def.UltimateMultiplier, Is.InRange(1.5, 2.0), "Ultimate multiplier out of design range: " + def.UnitId);
                CharacterProfile profile = def.ToCharacterProfile();
                Assert.AreEqual(def.BasicAttackMultiplier, profile.BasicAttackMultiplier, 1e-9);
                Assert.AreEqual(def.UltimateMultiplier, profile.UltimateMultiplier, 1e-9);
                CharacterProfile resolved = CharacterProfileCatalog.Default.Resolve(def.UnitId, def.RoleType, TeamSide.Player);
                Assert.AreEqual(def.UltimateMultiplier, resolved.UltimateMultiplier, 1e-9, "Resolved profile must keep multiplier: " + def.UnitId);
            }
        }

        [Test]
        public void SkillMultiplier_CharacterInfoTooltip_IncludesMultiplierLines()
        {
            UnitTemplate unit = CharacterTemplateCatalog.Default.All[0].ToUnitTemplate();
            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            Assert.AreEqual(1.0, profile.BasicAttackMultiplier, 1e-9);
            Assert.That(profile.UltimateMultiplier, Is.InRange(1.5, 2.0));

            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI must be available in the editor.");
            PropertyInfo textProperty = tmpType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(textProperty, "TMPro.TMP_Text.text property must exist.");

            GameObject infoHost = new GameObject("T21_InfoPageHost", typeof(RectTransform));
            infoHost.SetActive(false);
            CharacterInfoPageView infoView = infoHost.AddComponent<CharacterInfoPageView>();
            GameObject tooltipHost = new GameObject("T21_TooltipHost", typeof(RectTransform));
            tooltipHost.SetActive(false);
            UnitHoverTooltipView tooltipView = tooltipHost.AddComponent<UnitHoverTooltipView>();
            GameObject descGo = new GameObject("T21_SkillDescription", typeof(RectTransform));
            Component descComponent = descGo.AddComponent(tmpType);

            try
            {
                SetPrivateField(tooltipView, "_initialized", true);
                SetPrivateField(tooltipView, "skillDescriptionText", descComponent);
                SetPrivateField(infoView, "hoverTooltipView", tooltipView);

                var roster = (IList)GetPrivateField<object>(infoView, "_roster");
                Assert.IsNotNull(roster);
                roster.Add(unit);
                SetPrivateField(infoView, "_selectedUnitId", unit.UnitId);

                // 普攻解释窗：包含倍率行
                infoView.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.BasicAttack, Vector2.zero);
                string basicText = (string)textProperty.GetValue(descComponent, null);
                string expectedBasicLine = CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier);
                Assert.AreEqual("倍率：100% 攻击力", expectedBasicLine);
                Assert.IsFalse(string.IsNullOrEmpty(basicText));
                Assert.AreEqual(0, basicText.IndexOf(expectedBasicLine, StringComparison.Ordinal),
                    "Basic attack tooltip must start with the multiplier line: " + basicText);
                Assert.IsFalse(basicText.Contains("\u25B6"));

                // 大招解释窗：包含设计倍率行与“待实装”
                infoView.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Ultimate, Vector2.zero);
                string ultimateText = (string)textProperty.GetValue(descComponent, null);
                string expectedUltimateLine = CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier);
                Assert.IsFalse(string.IsNullOrEmpty(ultimateText));
                Assert.AreEqual(0, ultimateText.IndexOf(expectedUltimateLine, StringComparison.Ordinal),
                    "Ultimate tooltip must start with the multiplier line: " + ultimateText);
                StringAssert.Contains("待实装", ultimateText);
                Assert.IsFalse(ultimateText.Contains("\u25B6"));
            }
            finally
            {
                DestroySafe(descGo);
                DestroySafe(tooltipHost);
                DestroySafe(infoHost);
            }
        }

        [Test]
        public void UnitSlotView_ElementalStatusTag_ShowsStatesWithoutForbiddenGlyph()
        {
            CharacterBase unit = CreateUnit("TAG_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            Assert.AreEqual(string.Empty, UnitSlotView.FormatElementalStatusTag(null));
            Assert.AreEqual(string.Empty, UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplyElementAttachment(ElementType.Pyro);
            Assert.AreEqual("[火]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplyElectroChargedMark();
            Assert.AreEqual("[火] [电流感应]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplyParasite(20, 3, "TAG_SRC", ElementReactionType.BloomHydro);
            Assert.AreEqual("[火] [电流感应] [寄生-20]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplySuperconductVulnerability(4);
            string fullTag = UnitSlotView.FormatElementalStatusTag(unit);
            Assert.AreEqual("[火] [电流感应] [寄生-20] [超导]", fullTag);
            Assert.IsFalse(fullTag.Contains("\u25B6"));

            // 阵亡单位返回空串
            unit.TakeDamage(unit.MaxHp);
            Assert.AreEqual(string.Empty, UnitSlotView.FormatElementalStatusTag(unit));
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        private sealed class NoProcRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max)
            {
                return max;
            }
        }

        private sealed class FixedTargetSelector : ITargetSelector
        {
            private readonly string _preferredTargetId;

            public FixedTargetSelector(string preferredTargetId)
            {
                _preferredTargetId = preferredTargetId;
            }

            public ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates)
            {
                if (candidates == null)
                {
                    return null;
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    ICharacterBase candidate = candidates[i];
                    if (IsValidCandidate(attacker, candidate)
                        && StringComparer.Ordinal.Equals(candidate.InstanceId, _preferredTargetId))
                    {
                        return candidate;
                    }
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    ICharacterBase candidate = candidates[i];
                    if (IsValidCandidate(attacker, candidate))
                    {
                        return candidate;
                    }
                }

                return null;
            }

            public bool TrySelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates, out ICharacterBase target)
            {
                target = SelectTarget(attacker, candidates);
                return target != null;
            }

            private static bool IsValidCandidate(ICharacterBase attacker, ICharacterBase candidate)
            {
                return candidate != null
                    && candidate.IsAlive
                    && candidate.CurrentHp > 0
                    && (attacker == null || candidate.TeamSide != attacker.TeamSide);
            }
        }

        private static void AssertReaction(ElementType attackElement, ElementType targetElement, ElementReactionType expected)
        {
            Assert.AreEqual(
                expected,
                ElementReactionResolver.ResolveReaction(attackElement, targetElement),
                $"ResolveReaction({attackElement}, {targetElement}) mismatch.");
        }

        private static void AssertKeyword(
            KeywordCatalog catalog,
            string id,
            string displayName,
            KeywordCategory category,
            bool isStackable)
        {
            Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "Missing keyword: " + id);
            Assert.AreEqual(displayName, def.DisplayName);
            Assert.AreEqual(category, def.Category);
            Assert.AreEqual(isStackable, def.IsStackable, "Unexpected stackability: " + id);
            Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription), "Empty description: " + id);
            Assert.IsTrue(catalog.TryGetByDisplayName(displayName, out KeywordDefinition byName));
            Assert.AreSame(def, byName);
        }

        private static BattlePipeline CreatePipeline(ITargetSelector selector = null)
        {
            return new BattlePipeline(
                config: null,
                targetSelector: selector,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new NoProcRandomSource());
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            RoleType roleType,
            TeamSide teamSide,
            int slotIndex,
            int maxHp = 200,
            int atk = 20,
            int def = 0,
            int spd = 10,
            CharacterProfile profile = null)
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
                speedOverride: spd,
                profile: profile);
        }

        private static CharacterProfile CreateProfile(
            string basicAttackDescription = "普通攻击。",
            string ultimateDescription = "终结技。",
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0,
            string persistentLayer = null)
        {
            return new CharacterProfile(
                displayName: "T21测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: basicAttackDescription,
                ultimateName: "测试大招",
                ultimateDescription: ultimateDescription,
                passivePersistentLayer: persistentLayer,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            return (T)field.GetValue(target);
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
