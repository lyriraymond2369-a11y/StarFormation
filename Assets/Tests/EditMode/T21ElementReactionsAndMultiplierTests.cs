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
    /// T21 / T21.1 元素反应系统 + 【元素摆脱】 + 技能倍率展示 EditMode 单元测试：
    /// 覆盖方向性矩阵（含风/岩+草不反应与冰+水冻结）、全部 10 种反应分支（绽放分水/雷两档）、
    /// 冻结与视同冰底联动、前/后/上/下 4 格超载与攻击方自伤、反应递归与深度上限、
    /// 完整大回合清空附着、【生命补给】/【生命恢复】拆分、九宫格边界、技能倍率显示与解释窗文本。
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
            ElementType.Cryo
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

            // T82：融化支持火+冰与冰+火双向触发
            AssertReaction(ElementType.Pyro, ElementType.Cryo, ElementReactionType.Melt);
            AssertReaction(ElementType.Cryo, ElementType.Pyro, ElementReactionType.Melt);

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

            // 冻结：仅冰+水（不可逆向；水+冰返回 None）
            AssertReaction(ElementType.Cryo, ElementType.Hydro, ElementReactionType.Freeze);
            AssertReaction(ElementType.Hydro, ElementType.Cryo, ElementReactionType.None);

            // 扩散/结晶：仅风/岩+X（水/火/雷/冰，不含草）；X+风/岩不触发，风+岩/岩+风不触发
            foreach (ElementType x in SwirlAndCrystalElements)
            {
                AssertReaction(ElementType.Anemo, x, ElementReactionType.Swirl);
                AssertReaction(x, ElementType.Anemo, ElementReactionType.None);
                AssertReaction(ElementType.Geo, x, ElementReactionType.Crystallize);
                AssertReaction(x, ElementType.Geo, ElementReactionType.None);
            }

            // T21.1：风+草 / 岩+草 不触发扩散/结晶；草+风 / 草+岩同样不触发
            AssertReaction(ElementType.Anemo, ElementType.Dendro, ElementReactionType.None);
            AssertReaction(ElementType.Geo, ElementType.Dendro, ElementReactionType.None);
            AssertReaction(ElementType.Dendro, ElementType.Anemo, ElementReactionType.None);
            AssertReaction(ElementType.Dendro, ElementType.Geo, ElementReactionType.None);

            Assert.IsFalse(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Dendro));
            Assert.IsFalse(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Anemo));
            Assert.IsFalse(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Geo));
            Assert.IsFalse(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.None));
            Assert.IsTrue(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Hydro));
            Assert.IsTrue(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Pyro));
            Assert.IsTrue(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Electro));
            Assert.IsTrue(ElementReactionResolver.IsSwirlOrCrystallizeTarget(ElementType.Cryo));

            // T21.1：风/岩/冰/None 不允许直接附着，仅水/火/雷/草允许
            Assert.IsTrue(ElementType.Hydro.IsDirectlyAttachable());
            Assert.IsTrue(ElementType.Pyro.IsDirectlyAttachable());
            Assert.IsTrue(ElementType.Electro.IsDirectlyAttachable());
            Assert.IsTrue(ElementType.Dendro.IsDirectlyAttachable());
            Assert.IsFalse(ElementType.Anemo.IsDirectlyAttachable());
            Assert.IsFalse(ElementType.Geo.IsDirectlyAttachable());
            Assert.IsFalse(ElementType.Cryo.IsDirectlyAttachable());
            Assert.IsFalse(ElementType.None.IsDirectlyAttachable());
            Assert.IsFalse(((ElementType)99).IsDirectlyAttachable());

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
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined(ElementReactionType.Freeze));
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined((ElementReactionType)10));
            Assert.IsFalse(ElementReactionTypeUtility.IsDefined((ElementReactionType)(-1)));
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined(ElementReactionType.Burning));
            Assert.IsTrue(ElementReactionTypeUtility.IsDefined((ElementReactionType)11));
            Assert.IsFalse(ElementReactionTypeUtility.IsDefined((ElementReactionType)12));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementReactionTypeUtility.Validate((ElementReactionType)12, "reaction"));
            Assert.DoesNotThrow(() => ElementReactionTypeUtility.Validate(ElementReactionType.Freeze, "reaction"));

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
            Assert.AreEqual("冻结", ElementReactionTypeUtility.FormatDisplayName(ElementReactionType.Freeze));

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
        // Part 2: 【元素摆脱-1】完整大回合清空与持续状态
        // ==================================================================

        [Test]
        public void CharacterBase_ElementClear_DefaultOneFullRound_RefreshAndPassiveOverride()
        {
            CharacterBase unit = CreateUnit("EC_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 100);
            Assert.AreEqual(1, ElementReactionResolver.DefaultElementClearTurns);
            Assert.AreEqual(1, unit.ElementClearMaxTurns);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);

            var events = new List<(ElementType Previous, ElementType Current)>();
            unit.ElementAttachmentChanged += (_, previous, current) => events.Add((previous, current));

            // T21.1：仅水/火/雷/草可直接附着；风/岩/冰/None 不写入也不产生事件
            unit.ApplyElementAttachment(ElementType.Anemo);
            unit.ApplyElementAttachment(ElementType.Geo);
            unit.ApplyElementAttachment(ElementType.Cryo);
            unit.ApplyElementAttachment(ElementType.None);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(0, events.Count);

            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns, "Default 【元素摆脱-1】 starts at 1 full round.");
            Assert.AreEqual(1, events.Count);

            // 已附着水后，风/岩/冰/None 仍不得覆盖或清空已有附着
            unit.ApplyElementAttachment(ElementType.Anemo);
            unit.ApplyElementAttachment(ElementType.Geo);
            unit.ApplyElementAttachment(ElementType.Cryo);
            unit.ApplyElementAttachment(ElementType.None);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);
            Assert.AreEqual(1, events.Count);

            // 己方小回合开始不再推进/清除元素附着
            OwnerSmallTurnTickResult smallTurnTick = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(smallTurnTick.ElementCleared);
            Assert.AreEqual(ElementType.None, smallTurnTick.ClearedElement);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);

            // 同元素刷新不触发事件
            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);
            Assert.AreEqual(1, events.Count, "Refreshing the same element must not raise a change event.");

            // 完整大回合结束：自动清除为 None
            Assert.IsTrue(unit.TickFullRoundEnd());
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual((ElementType.Hydro, ElementType.None), events[1]);

            // 已清除后继续推进不重复触发
            Assert.IsFalse(unit.TickFullRoundEnd());
            Assert.AreEqual(2, events.Count);

            // 完整大回合结束清空附着但不得解除【冻结】
            unit.ApplyElementAttachment(ElementType.Hydro);
            unit.ApplyFreeze();
            Assert.IsTrue(unit.IsFrozen);
            Assert.IsTrue(unit.TickFullRoundEnd());
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.IsTrue(unit.IsFrozen, "Full round end clears attachments but must not clear Freeze.");
            Assert.AreEqual(ElementType.Cryo, unit.EffectiveAttachedElement);
            unit.ClearFreeze();

            // 被动 【元素摆脱-2】 覆写全局默认 1
            CharacterProfile fastProfile = CreateProfile(persistentLayer: "拥有【元素摆脱-2】;");
            CharacterBase fastUnit = CreateUnit("EC_FAST", RoleType.DPS, TeamSide.Player, 1, maxHp: 100, profile: fastProfile);
            Assert.AreEqual(2, fastUnit.ElementClearMaxTurns);
            fastUnit.ApplyElementAttachment(ElementType.Electro);
            Assert.AreEqual(2, fastUnit.ElementClearRemainingTurns);
            Assert.IsFalse(fastUnit.TickOwnerSmallTurnStart().ElementCleared);
            Assert.IsFalse(fastUnit.TickFullRoundEnd(), "First full round only decrements 【元素摆脱-2】.");
            Assert.AreEqual(ElementType.Electro, fastUnit.AttachedElement);
            Assert.AreEqual(1, fastUnit.ElementClearRemainingTurns);
            Assert.IsTrue(fastUnit.TickFullRoundEnd());
            Assert.AreEqual(ElementType.None, fastUnit.AttachedElement);
            Assert.AreEqual(0, fastUnit.ElementClearRemainingTurns);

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
            Assert.IsFalse(clampUnit.TickFullRoundEnd());
            Assert.AreEqual(1, clampUnit.ElementClearRemainingTurns);
            Assert.IsTrue(clampUnit.TickFullRoundEnd());
            Assert.AreEqual(ElementType.None, clampUnit.AttachedElement);

            // 显式清空归零倒计时
            clampUnit.ApplyElementAttachment(ElementType.Pyro);
            Assert.AreEqual(5, clampUnit.ElementClearRemainingTurns);
            clampUnit.ClearElementAttachment();
            Assert.AreEqual(ElementType.None, clampUnit.AttachedElement);
            Assert.AreEqual(0, clampUnit.ElementClearRemainingTurns);
        }

        [Test]
        public void BattlePipeline_ElementClear_ClearsAtFullRoundEndOnlyNotMidRound()
        {
            CharacterBase attacker = CreateUnit("EC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 10, spd: 10);
            CharacterBase target = CreateUnit("EC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("EC_ATK", ElementType.Hydro);
            ElementType attachedWhenMainResolved = ElementType.None;
            pipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "EC_ATK", StringComparison.Ordinal))
                {
                    attachedWhenMainResolved = target.AttachedElement;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：命中后附加水，回合中途（主命中回调）仍保持水附着；完整大回合结束统一清空
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.Hydro, attachedWhenMainResolved, "Attachment must remain during the round.");
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Full round end must clear attachments.");
            Assert.AreEqual(0, target.ElementClearRemainingTurns);

            // 被动【元素摆脱-2】：第 1 个大回合结束仅倒计时到 1 并保留附着，第 2 个大回合结束清空
            CharacterBase attacker2 = CreateUnit("EC2_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 10, spd: 10);
            CharacterBase target2 = CreateUnit(
                "EC2_TGT",
                RoleType.Tank,
                TeamSide.Enemy,
                1,
                maxHp: 500,
                atk: 0,
                spd: 1,
                profile: CreateProfile(persistentLayer: "拥有【元素摆脱-2】;"));
            BattlePipeline pipeline2 = CreatePipeline();
            pipeline2.SetUnitAttackElement("EC2_ATK", ElementType.Pyro);
            ElementType attachedInRound2 = ElementType.None;
            pipeline2.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "EC2_ATK", StringComparison.Ordinal) && pipeline2.CurrentRound == 2)
                {
                    attachedInRound2 = target2.AttachedElement;
                }
            };
            pipeline2.Initialize(new ICharacterBase[] { attacker2 }, new ICharacterBase[] { target2 });

            Assert.IsTrue(pipeline2.StepRound());
            Assert.AreEqual(ElementType.Pyro, target2.AttachedElement, "【元素摆脱-2】 keeps attachment through round 1.");
            Assert.AreEqual(1, target2.ElementClearRemainingTurns);

            pipeline2.ClearUnitAttackElements();
            Assert.IsTrue(pipeline2.StepRound());
            Assert.AreEqual(ElementType.Pyro, attachedInRound2, "Round 2 mid-round must not clear before full round end.");
            Assert.AreEqual(ElementType.None, target2.AttachedElement, "Second full round end clears 【元素摆脱-2】.");
            Assert.AreEqual(0, target2.ElementClearRemainingTurns);

            Assert.IsTrue(pipeline2.StepRound());
            Assert.AreEqual(ElementType.None, target2.AttachedElement);
            Assert.AreEqual(0, target2.ElementClearRemainingTurns);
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

            // 阵亡清空附着、元素摆脱剩余、冻结、超导、电流感应与寄生
            unit.ApplyElementAttachment(ElementType.Hydro);
            unit.ApplyFreeze();
            unit.ApplySuperconductVulnerability(4);
            unit.ApplyElectroChargedMark();
            unit.ApplyParasite(30, 2, "src-b", ElementReactionType.BloomElectro);
            Assert.AreEqual(1, unit.ElementClearRemainingTurns);
            Assert.IsTrue(unit.IsFrozen);
            Assert.IsTrue(unit.HasSuperconductVulnerability);
            Assert.IsTrue(unit.HasElectroChargedMark);
            Assert.IsTrue(unit.HasParasite);

            unit.TakeDamage(unit.MaxHp);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(0, unit.ElementClearRemainingTurns);
            Assert.IsFalse(unit.IsFrozen, "Death must clear Freeze.");
            Assert.AreEqual(ElementType.None, unit.EffectiveAttachedElement);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasSuperconductVulnerability);
            Assert.IsFalse(unit.HasElectroChargedMark);
            Assert.IsFalse(unit.HasParasite);
            Assert.IsFalse(unit.ParasiteEffect.IsActive);

            // 阵亡后不再接受附着/状态，状态推进返回默认结果
            unit.ApplyElementAttachment(ElementType.Pyro);
            unit.ApplyFreeze();
            unit.ApplyElectroChargedMark();
            unit.ApplySuperconductVulnerability(4);
            unit.ApplyParasite(20, 3, "src-c");
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.IsFalse(unit.IsFrozen);
            Assert.IsFalse(unit.HasElectroChargedMark);
            Assert.AreEqual(0, unit.SuperconductVulnerabilityTurns);
            Assert.IsFalse(unit.HasParasite);
            OwnerSmallTurnTickResult deadTick = unit.TickOwnerSmallTurnStart();
            Assert.IsFalse(deadTick.ParasiteTriggered);
            Assert.IsFalse(deadTick.ElementCleared);
            Assert.IsFalse(deadTick.SuperconductExpired);
            Assert.IsFalse(unit.ConsumeFreezeOnTurnStart());
            Assert.IsFalse(unit.TickFullRoundEnd());
        }

        // ==================================================================
        // Part 2.5: 冻结状态、生命补给/生命恢复拆分、无直接附着与反应递归
        // ==================================================================

        [Test]
        public void CharacterBase_FreezeState_ApplyConsumeClearAndEvents()
        {
            CharacterBase unit = CreateUnit("FRZ_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            Assert.IsFalse(unit.IsFrozen);
            Assert.AreEqual(ElementType.None, unit.EffectiveAttachedElement);

            var freezeEvents = new List<bool>();
            unit.FreezeStateChanged += (_, isFrozen) => freezeEvents.Add(isFrozen);

            unit.ApplyFreeze();
            Assert.IsTrue(unit.IsFrozen);
            Assert.AreEqual(ElementType.Cryo, unit.EffectiveAttachedElement, "Frozen unit is treated as Cryo base.");
            Assert.AreEqual(ElementType.None, unit.AttachedElement, "Freeze must not rewrite AttachedElement.");
            Assert.AreEqual(1, freezeEvents.Count);
            Assert.IsTrue(freezeEvents[0]);

            // 重复施加冻结不重复触发事件
            unit.ApplyFreeze();
            Assert.AreEqual(1, freezeEvents.Count);

            // 冻结状态下即使已附着水，有效底元素仍优先视同冰
            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(ElementType.Cryo, unit.EffectiveAttachedElement);

            // 下次回合开始消耗冻结并返回 true；再次调用返回 false
            Assert.IsTrue(unit.ConsumeFreezeOnTurnStart());
            Assert.IsFalse(unit.IsFrozen);
            Assert.AreEqual(2, freezeEvents.Count);
            Assert.IsFalse(freezeEvents[1]);
            Assert.AreEqual(ElementType.Hydro, unit.EffectiveAttachedElement);
            Assert.IsFalse(unit.ConsumeFreezeOnTurnStart());
            Assert.AreEqual(2, freezeEvents.Count);

            // ClearFreeze 幂等
            unit.ApplyFreeze();
            Assert.AreEqual(3, freezeEvents.Count);
            unit.ClearFreeze();
            Assert.IsFalse(unit.IsFrozen);
            Assert.AreEqual(4, freezeEvents.Count);
            unit.ClearFreeze();
            Assert.AreEqual(4, freezeEvents.Count);

            // ClearAllElementalStatuses 同步解除冻结与附着
            unit.ApplyFreeze();
            unit.ClearAllElementalStatuses();
            Assert.IsFalse(unit.IsFrozen);
            Assert.AreEqual(ElementType.None, unit.AttachedElement);

            // 阵亡后忽略冻结且不触发事件
            unit.TakeDamage(unit.MaxHp);
            int eventCountBeforeDeath = freezeEvents.Count;
            unit.ApplyFreeze();
            Assert.IsFalse(unit.IsFrozen);
            Assert.IsFalse(unit.ConsumeFreezeOnTurnStart());
            Assert.AreEqual(eventCountBeforeDeath, freezeEvents.Count);
        }

        [Test]
        public void CharacterBase_HealSupplyFixedAmount_Vs_HpRegenMaxHpPercent()
        {
            // 【生命补给-X】：固定回复 X 点
            CharacterBase fixedUnit = CreateUnit("HEAL_SUPPLY", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            fixedUnit.TakeDamage(150);
            Assert.AreEqual(50, fixedUnit.CurrentHp);
            Assert.AreEqual(20, fixedUnit.Heal(20));
            Assert.AreEqual(70, fixedUnit.CurrentHp);
            Assert.AreEqual(130, fixedUnit.Heal(1000), "Fixed heal clamps at MaxHp.");
            Assert.AreEqual(200, fixedUnit.CurrentHp);

            // 【生命恢复-X】：按 MaxHp × X% 回复
            CharacterBase percentUnit = CreateUnit("HEAL_REGEN", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            percentUnit.TakeDamage(150);
            Assert.AreEqual(50, percentUnit.CurrentHp);
            Assert.AreEqual(40, percentUnit.HealByMaxHpPercent(0.20), "20% of 200 MaxHp = 40.");
            Assert.AreEqual(90, percentUnit.CurrentHp);
            Assert.AreEqual(0, percentUnit.HealByMaxHpPercent(0.0));
            Assert.AreEqual(110, percentUnit.HealByMaxHpPercent(1.0), "Healing clamps at MaxHp.");
            Assert.AreEqual(200, percentUnit.CurrentHp);

            // 四舍五入 AwayFromZero：333 × 20% = 66.6 -> 67
            CharacterBase roundedUnit = CreateUnit("HEAL_ROUND", RoleType.DPS, TeamSide.Player, 1, maxHp: 333);
            roundedUnit.TakeDamage(300);
            Assert.AreEqual(33, roundedUnit.CurrentHp);
            Assert.AreEqual(67, roundedUnit.HealByMaxHpPercent(0.20));
            Assert.AreEqual(100, roundedUnit.CurrentHp);

            // 非法比例与阵亡单位
            Assert.Throws<ArgumentOutOfRangeException>(() => percentUnit.HealByMaxHpPercent(-0.01));
            Assert.Throws<ArgumentOutOfRangeException>(() => percentUnit.HealByMaxHpPercent(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => percentUnit.HealByMaxHpPercent(double.PositiveInfinity));
            CharacterBase deadUnit = CreateUnit("HEAL_DEAD", RoleType.DPS, TeamSide.Player, 1, maxHp: 200);
            deadUnit.TakeDamage(deadUnit.MaxHp);
            Assert.AreEqual(0, deadUnit.HealByMaxHpPercent(0.20));
        }

        [Test]
        public void BattlePipeline_Freeze_SkipsNextActionAndClearsFreeze()
        {
            CharacterBase attacker = CreateUnit("FRZ_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, def: 0, spd: 20);
            CharacterBase target = CreateUnit("FRZ_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 30, def: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Hydro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("FRZ_ATK", ElementType.Cryo);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // 第 1 回合：冰 + 水触发冻结；随后轮到被冻结目标行动时取消本次出手并解除冻结
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "FRZ_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Freeze, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("冻结"));
            Assert.AreEqual(480, target.CurrentHp);
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Freeze
                && e.TargetId == "FRZ_TGT"
                && e.FinalAmount == 1
                && e.TriggerTags.Contains("冻结")));

            BattleCombatEvent skipEvent = pipeline.CombatEvents.Single(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Freeze
                && e.TargetId == "FRZ_TGT"
                && e.TriggerTags.Contains("跳过出手"));
            Assert.AreEqual("FRZ_TGT", skipEvent.AttackerId);
            Assert.AreEqual(0, skipEvent.RawAmount);
            Assert.AreEqual(0, skipEvent.FinalAmount);
            Assert.AreEqual("冻结跳过出手", skipEvent.DetailText);
            Assert.IsTrue(skipEvent.IsReactionSecondary);

            Assert.AreEqual(400, attacker.CurrentHp, "Frozen target must skip its attack.");
            Assert.IsFalse(target.IsFrozen, "Freeze clears after the skipped action.");
            Assert.AreEqual(1, pipeline.PlayerTurnCount);
            Assert.AreEqual(0, pipeline.EnemyTurnCount);
            Assert.IsFalse(pipeline.ActionLog.Any(a => a.ActorId == "FRZ_TGT"), "Skipped action must not produce Attack record.");
            Assert.AreEqual(1, pipeline.ActionLog.Count);

            // 第 2 回合：已解除冻结，目标正常出手造成 30 伤害
            pipeline.ClearUnitAttackElements();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(370, attacker.CurrentHp);
            Assert.AreEqual(1, pipeline.EnemyTurnCount);
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.TriggerTags.Contains("跳过出手")));
        }

        [Test]
        public void BattlePipeline_FrozenTarget_ActsAsCryoBase_ForMeltSuperconductSwirlCrystallize()
        {
            // 火打冻结 → 融化（+100%）并解除冻结
            CharacterBase meltAttacker = CreateUnit("FZ_MELT_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase meltTarget = CreateUnit("FZ_MELT_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            meltTarget.ApplyFreeze();
            BattlePipeline meltPipeline = CreatePipeline();
            meltPipeline.SetUnitAttackElement("FZ_MELT_ATK", ElementType.Pyro);
            meltPipeline.Initialize(new ICharacterBase[] { meltAttacker }, new ICharacterBase[] { meltTarget });
            Assert.IsTrue(meltPipeline.StepRound());
            BattleCombatEvent meltMain = meltPipeline.CombatEvents.First(e => e.AttackerId == "FZ_MELT_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Melt, meltMain.ReactionType);
            Assert.AreEqual(40, meltMain.FinalAmount);
            Assert.AreEqual(460, meltTarget.CurrentHp);
            Assert.IsFalse(meltTarget.IsFrozen);
            Assert.AreEqual(ElementType.None, meltTarget.AttachedElement);

            // 雷打冻结 → 超导（T82：攻击者获得【连携】，不再施加易伤；保留目标冻结）
            CharacterBase scAttacker = CreateUnit("FZ_SC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase scTarget = CreateUnit("FZ_SC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            scTarget.ApplyFreeze();
            BattlePipeline scPipeline = CreatePipeline();
            scPipeline.SetUnitAttackElement("FZ_SC_ATK", ElementType.Electro);
            bool scTargetFrozenAtHit = false;
            scPipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "FZ_SC_ATK")
                {
                    scTargetFrozenAtHit = scTarget.IsFrozen;
                }
            };
            scPipeline.Initialize(new ICharacterBase[] { scAttacker }, new ICharacterBase[] { scTarget });
            Assert.IsTrue(scPipeline.StepRound());
            BattleCombatEvent scMain = scPipeline.CombatEvents.First(e => e.AttackerId == "FZ_SC_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Superconduct, scMain.ReactionType);
            Assert.AreEqual(20, scMain.FinalAmount);
            Assert.IsTrue(scTargetFrozenAtHit, "Superconduct on frozen target must preserve Freeze.");
            Assert.IsFalse(scTarget.HasSuperconductVulnerability, "T82 Superconduct no longer applies vulnerability.");
            Assert.AreEqual(0, scTarget.SuperconductVulnerabilityTurns);
            Assert.AreEqual(ElementType.None, scTarget.AttachedElement);
            List<BattleActionRecord> scRecords = scPipeline.ActionLog
                .Where(r => r.ActorId == "FZ_SC_ATK")
                .ToList();
            Assert.AreEqual(1 + BattlePipeline.MaxAssistsPerUnitPerRound, scRecords.Count,
                "超导触发连携，且每大回合每角色连携次数受 MaxAssistsPerUnitPerRound(4) 截断。");
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound, scRecords.Count(r => r.TriggerTags.Contains("连携")));
            Assert.AreEqual(400, scTarget.CurrentHp, "主击 + 4 次连携共 5 次 20 伤害，冻结不被超导清除故连锁吃满连携上限。");

            // 风打冻结 → 扩散（冰）并解除冻结；冰附着不会直接挂给邻格
            CharacterBase swirlAttacker = CreateUnit("FZ_SW_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase swirlTarget = CreateUnit("FZ_SW_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            CharacterBase swirlNeighbor = CreateUnit("FZ_SW_NBR", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            swirlTarget.ApplyFreeze();
            BattlePipeline swirlPipeline = CreatePipeline(new FixedTargetSelector("FZ_SW_TGT"));
            swirlPipeline.SetUnitAttackElement("FZ_SW_ATK", ElementType.Anemo);
            swirlPipeline.Initialize(new ICharacterBase[] { swirlAttacker }, new ICharacterBase[] { swirlTarget, swirlNeighbor });
            Assert.IsTrue(swirlPipeline.StepRound());
            BattleCombatEvent swirlMain = swirlPipeline.CombatEvents.First(e => e.AttackerId == "FZ_SW_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Swirl, swirlMain.ReactionType);
            Assert.AreEqual(20, swirlMain.FinalAmount);
            Assert.AreEqual(480, swirlTarget.CurrentHp);
            Assert.IsFalse(swirlTarget.IsFrozen, "Swirl on frozen target must clear Freeze.");
            Assert.AreEqual(ElementType.None, swirlTarget.AttachedElement);
            BattleCombatEvent swirlSplash = swirlPipeline.CombatEvents.Single(e =>
                e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack && e.TargetId == "FZ_SW_NBR");
            Assert.AreEqual(ElementReactionType.Swirl, swirlSplash.ReactionType);
            Assert.AreEqual(10, swirlSplash.FinalAmount);
            Assert.IsTrue(swirlSplash.TriggerTags.Contains("元素附着-冰"));
            Assert.AreEqual(290, swirlNeighbor.CurrentHp);
            Assert.AreEqual(ElementType.None, swirlNeighbor.AttachedElement, "Cryo splash must not directly attach.");
            Assert.IsFalse(swirlNeighbor.IsFrozen);

            // 岩打冻结 → 结晶（冰），T82：护盾提升至 100% 且不再解除冻结
            CharacterBase cryAttacker = CreateUnit("FZ_CRY_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase cryTarget = CreateUnit("FZ_CRY_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            cryTarget.ApplyFreeze();
            BattlePipeline cryPipeline = CreatePipeline();
            cryPipeline.SetUnitAttackElement("FZ_CRY_ATK", ElementType.Geo);
            bool cryFrozenAtHit = false;
            cryPipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "FZ_CRY_ATK")
                {
                    cryFrozenAtHit = cryTarget.IsFrozen;
                }
            };
            cryPipeline.Initialize(new ICharacterBase[] { cryAttacker }, new ICharacterBase[] { cryTarget });
            Assert.IsTrue(cryPipeline.StepRound());
            BattleCombatEvent cryMain = cryPipeline.CombatEvents.First(e => e.AttackerId == "FZ_CRY_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Crystallize, cryMain.ReactionType);
            Assert.AreEqual(20, cryMain.FinalAmount);
            Assert.AreEqual(480, cryTarget.CurrentHp);
            Assert.IsTrue(cryFrozenAtHit, "Crystallize on frozen target must preserve Freeze.");
            Assert.AreEqual(ElementType.None, cryTarget.AttachedElement);
            Assert.AreEqual(20, cryAttacker.CurrentShield, "Crystallize shield must equal 100% of damage dealt.");
            Assert.AreEqual(20, cryAttacker.MaxShield);
            Assert.IsTrue(cryPipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Crystallize
                && e.TargetId == "FZ_CRY_ATK"
                && e.FinalAmount == 20));
        }

        [Test]
        public void BattlePipeline_Dendro_DoesNotSwirlOrCrystallize_AndAnemoGeoDoNotDirectlyAttach()
        {
            // 风 + 草：不触发扩散，风不直接附着，草附着保留至完整大回合结束
            CharacterBase anemoAttacker = CreateUnit("DG_SW_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase anemoTarget = CreateUnit("DG_SW_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            anemoTarget.ApplyElementAttachment(ElementType.Dendro);
            BattlePipeline anemoPipeline = CreatePipeline();
            anemoPipeline.SetUnitAttackElement("DG_SW_ATK", ElementType.Anemo);
            ElementType anemoMidAttached = ElementType.None;
            anemoPipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "DG_SW_ATK", StringComparison.Ordinal))
                {
                    anemoMidAttached = anemoTarget.AttachedElement;
                }
            };
            anemoPipeline.Initialize(new ICharacterBase[] { anemoAttacker }, new ICharacterBase[] { anemoTarget });
            Assert.IsTrue(anemoPipeline.StepRound());
            BattleCombatEvent anemoMain = anemoPipeline.CombatEvents.First(e => e.AttackerId == "DG_SW_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.None, anemoMain.ReactionType, "Anemo + Dendro must not trigger Swirl.");
            Assert.AreEqual(20, anemoMain.FinalAmount);
            Assert.IsFalse(anemoMain.TriggerTags.Contains("扩散"));
            Assert.IsFalse(anemoMain.TriggerTags.Contains("元素附着-风"));
            Assert.AreEqual(ElementType.Dendro, anemoMidAttached, "Anemo hit must not overwrite Dendro attachment.");
            Assert.AreEqual(ElementType.None, anemoTarget.AttachedElement, "Dendro clears at full round end.");
            Assert.AreEqual(480, anemoTarget.CurrentHp);
            Assert.AreEqual(1, anemoPipeline.CombatEvents.Count(e => e.AttackerId == "DG_SW_ATK"));

            // 岩 + 草：不触发结晶，岩不直接附着，攻击者不获得护盾
            CharacterBase geoAttacker = CreateUnit("DG_CRY_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase geoTarget = CreateUnit("DG_CRY_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            geoTarget.ApplyElementAttachment(ElementType.Dendro);
            BattlePipeline geoPipeline = CreatePipeline();
            geoPipeline.SetUnitAttackElement("DG_CRY_ATK", ElementType.Geo);
            ElementType geoMidAttached = ElementType.None;
            geoPipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "DG_CRY_ATK", StringComparison.Ordinal))
                {
                    geoMidAttached = geoTarget.AttachedElement;
                }
            };
            geoPipeline.Initialize(new ICharacterBase[] { geoAttacker }, new ICharacterBase[] { geoTarget });
            Assert.IsTrue(geoPipeline.StepRound());
            BattleCombatEvent geoMain = geoPipeline.CombatEvents.First(e => e.AttackerId == "DG_CRY_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.None, geoMain.ReactionType, "Geo + Dendro must not trigger Crystallize.");
            Assert.AreEqual(20, geoMain.FinalAmount);
            Assert.IsFalse(geoMain.TriggerTags.Contains("结晶"));
            Assert.IsFalse(geoMain.TriggerTags.Contains("元素附着-岩"));
            Assert.AreEqual(ElementType.Dendro, geoMidAttached, "Geo hit must not overwrite Dendro attachment.");
            Assert.AreEqual(ElementType.None, geoTarget.AttachedElement, "Dendro clears at full round end.");
            Assert.AreEqual(480, geoTarget.CurrentHp);
            Assert.AreEqual(0, geoAttacker.CurrentShield, "Geo + Dendro must not grant Crystallize shield.");
            Assert.IsFalse(geoPipeline.CombatEvents.Any(e => e.ReactionType == ElementReactionType.Crystallize));

            // 无附着目标被风/岩/冰普通命中：不得直接挂附着
            foreach (ElementType nonAttachable in new[] { ElementType.Anemo, ElementType.Geo, ElementType.Cryo })
            {
                CharacterBase attacker = CreateUnit("NA_ATK_" + nonAttachable, RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
                CharacterBase target = CreateUnit("NA_TGT_" + nonAttachable, RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
                BattlePipeline pipeline = CreatePipeline();
                ElementType targetAttachedMidRound = ElementType.Hydro;
                pipeline.ActionExecuted += record =>
                {
                    if (string.Equals(record.ActorId, attacker.InstanceId, StringComparison.Ordinal))
                    {
                        targetAttachedMidRound = target.AttachedElement;
                    }
                };
                pipeline.SetUnitAttackElement(attacker.InstanceId, nonAttachable);
                pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });
                Assert.IsTrue(pipeline.StepRound());
                BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == attacker.InstanceId && !e.IsReactionSecondary);
                Assert.AreEqual(ElementReactionType.None, main.ReactionType);
                Assert.AreEqual(20, main.FinalAmount);
                Assert.AreEqual(ElementType.None, targetAttachedMidRound, nonAttachable + " must not directly attach.");
                Assert.IsFalse(main.TriggerTags.Any(t => t.StartsWith("元素附着", StringComparison.Ordinal)),
                    nonAttachable + " hit must not add 元素附着 tag.");
                Assert.AreEqual(ElementType.None, target.AttachedElement);
                Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.AttackerId == attacker.InstanceId));
            }
        }

        [Test]
        public void BattlePipeline_SecondaryReaction_ChainsUntilMaxRecursionDepthGuard()
        {
            Assert.AreEqual(8, BattlePipeline.MaxReactionRecursionDepth);
            MethodInfo applySecondary = typeof(BattlePipeline).GetMethod(
                "ApplySecondaryReactionHit",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(applySecondary, "ApplySecondaryReactionHit must exist for recursion depth verification.");

            var tags = new[] { "超载", "元素附着-火" };

            // depth = 0：超载火伤命中水附着目标 → 递归蒸发（+50%）
            CharacterBase actor0 = CreateUnit("RD_ATK_0", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase victim0 = CreateUnit("RD_TGT_0", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            victim0.ApplyElementAttachment(ElementType.Hydro);
            BattlePipeline pipeline0 = CreatePipeline();
            pipeline0.Initialize(new ICharacterBase[] { actor0 }, new ICharacterBase[] { victim0 });
            applySecondary.Invoke(pipeline0, new object[]
            {
                actor0, victim0, 10, ElementReactionType.Overload, ElementType.Pyro, tags, "超载溅射", 1, 0
            });
            Assert.AreEqual(285, victim0.CurrentHp, "300 - 10 × 150% (15) = 285 from chained Vaporize damage.");
            Assert.AreEqual(ElementType.None, victim0.AttachedElement, "Chained reaction consumes original Hydro.");
            BattleCombatEvent chained = pipeline0.CombatEvents.Single(e => e.TargetId == "RD_TGT_0");
            Assert.AreEqual(ElementReactionType.Vaporize, chained.ReactionType);
            Assert.AreEqual(15, chained.FinalAmount);
            Assert.IsTrue(chained.IsReactionSecondary);
            Assert.IsTrue(chained.TriggerTags.Contains("蒸发"));

            // depth == MaxReactionRecursionDepth：不再递归反应，只结算本次溅射伤害并附火
            CharacterBase actorMax = CreateUnit("RD_ATK_MAX", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase victimMax = CreateUnit("RD_TGT_MAX", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            victimMax.ApplyElementAttachment(ElementType.Hydro);
            BattlePipeline pipelineMax = CreatePipeline();
            pipelineMax.Initialize(new ICharacterBase[] { actorMax }, new ICharacterBase[] { victimMax });
            applySecondary.Invoke(pipelineMax, new object[]
            {
                actorMax, victimMax, 10, ElementReactionType.Overload, ElementType.Pyro, tags, "超载溅射", 1, BattlePipeline.MaxReactionRecursionDepth
            });
            Assert.AreEqual(290, victimMax.CurrentHp, "Depth cap blocks chained Vaporize; plain 10 splash only.");
            Assert.AreEqual(ElementType.Pyro, victimMax.AttachedElement, "No chained reaction => normal Pyro attachment applies.");
            BattleCombatEvent blocked = pipelineMax.CombatEvents.Single(e => e.TargetId == "RD_TGT_MAX");
            Assert.AreEqual(ElementReactionType.Overload, blocked.ReactionType);
            Assert.AreEqual(10, blocked.FinalAmount);
            Assert.IsFalse(blocked.TriggerTags.Contains("蒸发"));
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
            Assert.AreEqual(ElementType.Hydro, baselineEvent.AttachedElement, "Baseline hit attaches Hydro.");
            Assert.AreEqual(ElementType.None, baselineTarget.AttachedElement, "Full round end clears baseline attachment.");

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
            Assert.AreEqual(ElementType.Hydro, offMain.AttachedElement);
            Assert.AreEqual(ElementType.None, offTarget.AttachedElement, "Full round end still clears attachment when reactions are disabled.");
        }

        [Test]
        public void BattlePipeline_Melt_BothDirections_DealHundredPercentBonusAndConsumeAttachment()
        {
            // 火 + 冻结（视同冰）→ 融化：+100% 伤害，消耗并解除冻结
            CharacterBase attacker = CreateUnit("MELT_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("MELT_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyFreeze();
            Assert.IsTrue(target.IsFrozen);
            Assert.AreEqual(ElementType.Cryo, target.EffectiveAttachedElement);
            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("MELT_ATK", ElementType.Pyro);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "MELT_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(40, main.FinalAmount);
            Assert.AreEqual(40, main.RawAmount);
            Assert.AreEqual(ElementReactionType.Melt, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("融化"));
            Assert.IsFalse(target.IsFrozen, "Melt on frozen target must clear Freeze.");
            Assert.AreEqual(ElementType.None, target.AttachedElement);
            Assert.AreEqual(460, target.CurrentHp);

            // T82 逆向：冰 + 火 → 融化（+100% 增伤、消耗目标火附着）
            CharacterBase reverseAttacker = CreateUnit("MELT_REV_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase reverseTarget = CreateUnit("MELT_REV_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            reverseTarget.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline reversePipeline = CreatePipeline();
            reversePipeline.SetUnitAttackElement("MELT_REV_ATK", ElementType.Cryo);
            ElementType attachedMidRound = ElementType.Hydro;
            reversePipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "MELT_REV_ATK", StringComparison.Ordinal))
                {
                    attachedMidRound = reverseTarget.AttachedElement;
                }
            };
            reversePipeline.Initialize(new ICharacterBase[] { reverseAttacker }, new ICharacterBase[] { reverseTarget });
            Assert.IsTrue(reversePipeline.StepRound());

            BattleCombatEvent reverseMain = reversePipeline.CombatEvents.First(e => e.AttackerId == "MELT_REV_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(40, reverseMain.FinalAmount);
            Assert.AreEqual(40, reverseMain.RawAmount);
            Assert.AreEqual(ElementReactionType.Melt, reverseMain.ReactionType);
            Assert.IsTrue(reverseMain.TriggerTags.Contains("融化"));
            Assert.AreEqual(ElementType.None, attachedMidRound, "Reverse Melt must consume target's Pyro attachment.");
            Assert.AreEqual(460, reverseTarget.CurrentHp);
            Assert.AreEqual(ElementType.None, reverseTarget.AttachedElement);
        }

        // ==================================================================
        // Part 4: 超导 / 超载 / 感电 / 绽放 / 扩散 / 结晶
        // ==================================================================

        [Test]
        public void BattlePipeline_Superconduct_GrantsAttackerSingleAssistInsteadOfVulnerability()
        {
            // T82：冰 + 雷 → 超导，攻击者获得 1 次【连携】（同一小回合出手、不再施加易伤）
            CharacterBase attacker = CreateUnit("SC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 500, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("SC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 600, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Electro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("SC_ATK", ElementType.Cryo);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "SC_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Superconduct, main.ReactionType);
            Assert.IsTrue(main.TriggerTags.Contains("超导"));
            Assert.IsFalse(target.HasSuperconductVulnerability, "T82 超导不再施加受伤提升易伤。");
            Assert.AreEqual(0, target.SuperconductVulnerabilityTurns);
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Superconduct consumes target's Electro.");

            List<BattleActionRecord> actions = pipeline.ActionLog
                .Where(r => string.Equals(r.ActorId, "SC_ATK", StringComparison.Ordinal))
                .ToList();
            Assert.AreEqual(2, actions.Count, "主击 1 次 + 超导赋予攻击者 1 次【连携】。");
            BattleActionRecord assist = actions.Single(r => r.TriggerTags.Contains("连携"));
            Assert.AreEqual(20, assist.ActualDamage);
            Assert.AreEqual(1, pipeline.GetUnitAssistCountInCurrentRound("SC_ATK"));
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Superconduct
                && e.AttackerId == "SC_ATK"
                && e.TargetId == "SC_ATK"
                && e.TriggerTags.Contains("超导")
                && e.TriggerTags.Contains("连携")
                && e.FinalAmount == 1));
            Assert.AreEqual(560, target.CurrentHp, "主击 20 + 连携 20 = 40 伤害。");
            Assert.AreEqual(1, pipeline.PlayerTurnCount, "连携在同一小回合内出手，不增加小回合数。");
        }

        [Test]
        public void BattlePipeline_Overload_SplashesFiftyPercentToFourNeighborsAndSelf_AndChainsVaporize()
        {
            CharacterBase attacker = CreateUnit("OV_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("OV_TGT", RoleType.Tank, TeamSide.Enemy, 5, maxHp: 500, atk: 0, spd: 1);
            CharacterBase front = CreateUnit("OV_FRONT", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up = CreateUnit("OV_UP", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind = CreateUnit("OV_BEHIND", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down = CreateUnit("OV_DOWN", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase diagonal = CreateUnit("OV_DIAG", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);

            target.ApplyElementAttachment(ElementType.Electro);
            // T21.1：相邻目标预先附着水元素，超载火附着二次溅射命中后递归触发蒸发（10 × 1.5 = 15）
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
            Assert.AreEqual(480, target.CurrentHp, "Hit target takes main hit 20 only and must not eat its own Overload splash.");
            Assert.AreEqual(ElementType.None, attachmentsAtMainResolve["OV_TGT"], "Overload consumes target Electro and does not reattach Pyro.");

            // 超载二次溅射：攻击方 + 前方(2) + 上方(4) + 下方(6) 各 50% = 10；后方(8) 预挂水触发递归蒸发 = 15
            List<BattleCombatEvent> splashEvents = pipeline.CombatEvents
                .Where(e => e.IsReactionSecondary
                    && e.EventKind == CombatEventKind.Attack
                    && e.TargetId != null
                    && new[] { "OV_ATK", "OV_FRONT", "OV_UP", "OV_BEHIND", "OV_DOWN" }.Contains(e.TargetId))
                .ToList();
            Assert.AreEqual(5, splashEvents.Count, "4 orthogonal neighbors + attacker self splash (target excluded).");
            CollectionAssert.AreEquivalent(
                new[] { "OV_ATK", "OV_FRONT", "OV_UP", "OV_BEHIND", "OV_DOWN" },
                splashEvents.Select(e => e.TargetId).ToArray());
            Assert.IsFalse(splashEvents.Any(e => e.TargetId == "OV_TGT"), "Hit target must not receive Overload splash.");

            List<BattleCombatEvent> overloadSplashes = splashEvents
                .Where(e => e.ReactionType == ElementReactionType.Overload)
                .ToList();
            Assert.AreEqual(4, overloadSplashes.Count);
            CollectionAssert.AreEquivalent(
                new[] { "OV_ATK", "OV_FRONT", "OV_UP", "OV_DOWN" },
                overloadSplashes.Select(e => e.TargetId).ToArray());
            foreach (BattleCombatEvent hit in overloadSplashes)
            {
                Assert.IsTrue(hit.IsReactionSecondary);
                Assert.AreEqual(ElementReactionType.Overload, hit.ReactionType);
                Assert.AreEqual(10, hit.RawAmount);
                Assert.AreEqual(10, hit.FinalAmount);
                Assert.IsTrue(hit.TriggerTags.Contains("超载"));
                Assert.IsTrue(hit.TriggerTags.Contains("元素附着-火"));
                Assert.AreEqual(ElementType.Pyro, hit.AttachedElement);
            }

            // 递归连锁：超载火伤命中预挂水目标 → 蒸发（+50%），消耗原水附着
            BattleCombatEvent chain = pipeline.CombatEvents.Single(e =>
                e.IsReactionSecondary
                && e.EventKind == CombatEventKind.Attack
                && e.TargetId == "OV_BEHIND");
            Assert.AreEqual(ElementReactionType.Vaporize, chain.ReactionType);
            Assert.AreEqual(15, chain.RawAmount);
            Assert.AreEqual(15, chain.FinalAmount);
            Assert.IsTrue(chain.TriggerTags.Contains("超载"));
            Assert.IsTrue(chain.TriggerTags.Contains("蒸发"));
            StringAssert.Contains("超载溅射->蒸发", chain.DetailText);
            Assert.AreEqual(ElementType.None, attachmentsAtMainResolve["OV_BEHIND"], "Chained Vaporize consumes behind's Hydro.");

            Assert.AreEqual(390, attacker.CurrentHp, "Attacker also takes 50% splash damage.");
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_ATK"]);
            Assert.AreEqual(290, front.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_FRONT"]);
            Assert.AreEqual(290, up.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_UP"]);
            Assert.AreEqual(285, behind.CurrentHp, "Recursive Vaporize deals 10 × 1.5 = 15.");
            Assert.AreEqual(290, down.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, attachmentsAtMainResolve["OV_DOWN"]);

            // 对角非相邻目标不受溅射
            Assert.AreEqual(300, diagonal.CurrentHp);
            Assert.AreEqual(ElementType.None, attachmentsAtMainResolve["OV_DIAG"]);

            // 仅允许本次超载与其递归蒸发，不再产生更深层反应
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.ReactionType != ElementReactionType.None
                && e.ReactionType != ElementReactionType.Overload
                && e.ReactionType != ElementReactionType.Vaporize));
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
            Assert.AreEqual(3, secondary1.Count);
            CollectionAssert.AreEquivalent(
                new[] { "OVB1_ATK", "OVB1_DOWN", "OVB1_BEHIND" },
                secondary1.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(280, target1.CurrentHp, "Hit target takes main hit 20 only.");
            Assert.AreEqual(290, down1.CurrentHp);
            Assert.AreEqual(290, behind1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_DOWN"]);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_BEHIND"]);
            Assert.AreEqual(ElementType.None, ovb1Attachments["OVB1_TGT"], "Overload consumes target Electro without reattach.");
            Assert.AreEqual(300, far1.CurrentHp);
            Assert.AreEqual(ElementType.None, ovb1Attachments["OVB1_FAR"]);
            Assert.AreEqual(390, attacker1.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb1Attachments["OVB1_ATK"]);

            // 边界 2：受击方位于 9 号位（右后列），仅上方 8 与前方 6 在九宫格内（后方/下方越界）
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

                ovb9Attachments["OVB9_ATK"] = attacker2.AttachedElement;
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
                new[] { "OVB9_ATK", "OVB9_UP", "OVB9_FRONT" },
                secondary2.Select(e => e.TargetId).ToArray());
            Assert.AreEqual(280, target2.CurrentHp, "Hit target takes main hit 20 only.");
            Assert.AreEqual(290, up2.CurrentHp);
            Assert.AreEqual(290, front2.CurrentHp, "Front neighbor is now a valid Overload splash target.");
            Assert.AreEqual(300, far2.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb9Attachments["OVB9_UP"]);
            Assert.AreEqual(ElementType.Pyro, ovb9Attachments["OVB9_FRONT"]);
            Assert.AreEqual(ElementType.None, ovb9Attachments["OVB9_TGT"], "Overload consumes target Electro without reattach.");
            Assert.AreEqual(ElementType.None, ovb9Attachments["OVB9_FAR"]);
            Assert.AreEqual(390, attacker2.CurrentHp);
            Assert.AreEqual(ElementType.Pyro, ovb9Attachments["OVB9_ATK"]);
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

            var attachmentsAfterReaction = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline = CreatePipeline(new FixedTargetSelector("ECH_TGT"));
            pipeline.SetUnitAttackElement("ECH_ATK", ElementType.Electro);
            pipeline.ActionExecuted += record =>
            {
                if (record != null
                    && string.Equals(record.ActorId, "ECH_ATK", StringComparison.Ordinal)
                    && record.ReactionType == ElementReactionType.ElectroCharged)
                {
                    attachmentsAfterReaction["ECH_TGT"] = target.AttachedElement;
                    attachmentsAfterReaction["ECH_MARKED_A"] = markedA.AttachedElement;
                    attachmentsAfterReaction["ECH_MARKED_B"] = markedB.AttachedElement;
                    attachmentsAfterReaction["ECH_UNMARKED"] = unmarked.AttachedElement;
                }
            };
            pipeline.Initialize(
                new ICharacterBase[] { attacker },
                new ICharacterBase[] { target, markedA, markedB, unmarked });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "ECH_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.ElectroCharged, main.ReactionType);
            Assert.AreEqual(ElementType.Electro, attachmentsAfterReaction["ECH_TGT"],
                "T82 Electro-Charged overwrites target with Electro attachment after consuming Hydro.");
            Assert.AreEqual(ElementType.Electro, attachmentsAfterReaction["ECH_MARKED_A"]);
            Assert.AreEqual(ElementType.Electro, attachmentsAfterReaction["ECH_MARKED_B"]);
            Assert.AreEqual(ElementType.None, attachmentsAfterReaction["ECH_UNMARKED"]);

            // 受击目标获得【电流感应】；已标记的敌方单位受到 100% 传导伤害；未标记单位不受影响
            Assert.IsTrue(target.HasElectroChargedMark);
            Assert.IsTrue(markedA.HasElectroChargedMark);
            Assert.IsTrue(markedB.HasElectroChargedMark);
            Assert.IsFalse(unmarked.HasElectroChargedMark);

            List<BattleCombatEvent> chains = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.ElectroCharged
                    && e.IsReactionSecondary
                    && e.EventKind == CombatEventKind.Attack)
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

            // 第 1 回合：水 + 草 → 绽放（水）：寄生-20 × 3 回合并立即为攻击者提供【生命补给-20】
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(20, parasiteDamageAtApply);
            Assert.AreEqual(3, parasiteTurnsAtApply);
            Assert.AreEqual(ElementReactionType.BloomHydro, parasiteReactionAtApply);
            Assert.AreEqual("BH_ATK", parasiteSourceAtApply);
            Assert.AreEqual(270, sourceHpAtApply, "Immediate 【生命补给-20】 must heal the source by fixed 20.");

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
            Assert.IsTrue(healEvents.All(e => e.TriggerTags.Contains("生命补给-20")), "Bloom/parasite heal must be tagged 【生命补给-20】.");
            Assert.IsTrue(healEvents.Any(e => e.DetailText == "生命补给 +20"));
            Assert.IsFalse(healEvents.Any(e => e.TriggerTags.Any(t => t.StartsWith("生命恢复", StringComparison.Ordinal))));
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

            // 第 1 回合：雷 + 草 → 绽放（雷）：寄生-30 × 2 回合并立即【生命补给-30】
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(30, parasiteDamageAtApply);
            Assert.AreEqual(2, parasiteTurnsAtApply);
            Assert.AreEqual(ElementReactionType.BloomElectro, parasiteReactionAtApply);
            Assert.AreEqual(280, sourceHpAtApply, "Immediate 【生命补给-30】 must heal the source by fixed 30.");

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
            Assert.IsTrue(healEvents.All(e => e.TriggerTags.Contains("生命补给-30")), "Bloom/parasite heal must be tagged 【生命补给-30】.");
            Assert.IsTrue(healEvents.Any(e => e.DetailText == "生命补给 +30"));
            Assert.IsFalse(healEvents.Any(e => e.TriggerTags.Any(t => t.StartsWith("生命恢复", StringComparison.Ordinal))));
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
        public void BattlePipeline_Crystallize_GrantsHundredPercentShieldAndPreservesTargetAttachment()
        {
            CharacterBase attacker = CreateUnit("CRY_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("CRY_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Pyro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("CRY_ATK", ElementType.Geo);
            ElementType attachedAfterReaction = ElementType.None;
            pipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "CRY_ATK")
                {
                    attachedAfterReaction = target.AttachedElement;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "CRY_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementReactionType.Crystallize, main.ReactionType);
            Assert.AreEqual(ElementType.Pyro, attachedAfterReaction, "T82 Crystallize must keep target's original Pyro attachment.");
            Assert.AreEqual(480, target.CurrentHp);

            // T82：攻击者获得本次伤害 100% 的护盾，并反映在实时护盾字段
            Assert.AreEqual(1.0, ElementReactionResolver.CrystallizeShieldRatio, 1e-9);
            Assert.AreEqual(20, attacker.CurrentShield, "Crystallize shield must equal 100% of damage dealt.");
            Assert.AreEqual(20, attacker.MaxShield);

            BattleCombatEvent shieldEvent = pipeline.CombatEvents.First(e =>
                e.EventKind == CombatEventKind.BuffTriggered && e.ReactionType == ElementReactionType.Crystallize);
            Assert.IsTrue(shieldEvent.IsReactionSecondary);
            Assert.AreEqual("CRY_ATK", shieldEvent.TargetId);
            Assert.AreEqual(20, shieldEvent.RawAmount);
            Assert.AreEqual(20, shieldEvent.FinalAmount);
            Assert.AreEqual(20, shieldEvent.ShieldAmount);
            Assert.IsTrue(shieldEvent.TriggerTags.Contains("结晶"));
            Assert.IsTrue(shieldEvent.TriggerTags.Contains("结晶护盾"));
        }

        [Test]
        public void BattlePipeline_Swirl_SplashesFiftyPercentWithOriginalElement_AndChainsMeltOnFrozenNeighbor()
        {
            CharacterBase attacker = CreateUnit("SW_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("SW_TGT", RoleType.Tank, TeamSide.Enemy, 5, maxHp: 500, atk: 0, spd: 1);
            CharacterBase front = CreateUnit("SW_FRONT", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase up = CreateUnit("SW_UP", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase behind = CreateUnit("SW_BEHIND", RoleType.Tank, TeamSide.Enemy, 8, maxHp: 300, atk: 0, spd: 1);
            CharacterBase down = CreateUnit("SW_DOWN", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);
            CharacterBase diagonal = CreateUnit("SW_DIAG", RoleType.Tank, TeamSide.Enemy, 9, maxHp: 300, atk: 0, spd: 1);

            target.ApplyElementAttachment(ElementType.Pyro);
            // T21.1：相邻目标处于冻结（视同冰底），扩散火溅射命中后递归触发融化（10 × 2 = 20）并解除冻结
            front.ApplyFreeze();

            var swirlAttachments = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            var frontFrozenAfterHit = true;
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
                frontFrozenAfterHit = front.IsFrozen;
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

            // 未附着/未冻结邻格受到 50% 伤害并附带原元素（火）附着：后/上/下 共 3 个
            List<BattleCombatEvent> secondary = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.Swirl && e.IsReactionSecondary && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(3, secondary.Count);
            CollectionAssert.AreEquivalent(
                new[] { "SW_UP", "SW_BEHIND", "SW_DOWN" },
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

            // 冻结邻格：扩散火伤命中触发递归融化（+100%），解除冻结并消耗冻结冰底
            BattleCombatEvent frozenHit = pipeline.CombatEvents.Single(e =>
                e.IsReactionSecondary
                && e.EventKind == CombatEventKind.Attack
                && e.TargetId == "SW_FRONT");
            Assert.AreEqual(ElementReactionType.Melt, frozenHit.ReactionType);
            Assert.AreEqual(20, frozenHit.RawAmount);
            Assert.AreEqual(20, frozenHit.FinalAmount);
            Assert.IsTrue(frozenHit.TriggerTags.Contains("扩散"));
            Assert.IsTrue(frozenHit.TriggerTags.Contains("融化"));
            StringAssert.Contains("扩散溅射->融化", frozenHit.DetailText);
            Assert.AreEqual(280, front.CurrentHp, "Frozen neighbor takes 10 × 200% = 20 from recursive Melt.");
            Assert.IsFalse(frontFrozenAfterHit, "Recursive Melt on frozen neighbor must clear Freeze.");
            Assert.AreEqual(ElementType.None, swirlAttachments["SW_FRONT"], "Frozen base is consumed after chained Melt.");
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

            // 仅本次扩散 + 递归融化，不产生更深层反应事件
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.ReactionType != ElementReactionType.None
                && e.ReactionType != ElementReactionType.Swirl
                && e.ReactionType != ElementReactionType.Melt));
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

            Assert.AreEqual(70, catalog.Count);
            Assert.AreEqual("kw_element_clear", KeywordEffectIds.ElementClear);
            Assert.AreEqual("kw_freeze", KeywordEffectIds.Freeze);
            Assert.AreEqual("kw_electro_charged", KeywordEffectIds.ElectroCharged);
            Assert.AreEqual("kw_parasite", KeywordEffectIds.Parasite);
            Assert.AreEqual("kw_crystal_shield", KeywordEffectIds.CrystalShield);
            Assert.AreEqual("kw_hp_supply", KeywordEffectIds.HpSupply);
            Assert.AreEqual("kw_hp_regen", KeywordEffectIds.HpRegen);

            AssertKeyword(catalog, "kw_element_clear", "元素摆脱", KeywordCategory.Special, isStackable: false);
            AssertKeyword(catalog, "kw_freeze", "冻结", KeywordCategory.Control, isStackable: false);
            AssertKeyword(catalog, "kw_electro_charged", "电流感应", KeywordCategory.Control, isStackable: false);
            AssertKeyword(catalog, "kw_parasite", "寄生", KeywordCategory.Control, isStackable: false);
            AssertKeyword(catalog, "kw_crystal_shield", "结晶护盾", KeywordCategory.Defense, isStackable: true);
            AssertKeyword(catalog, "kw_hp_supply", "生命补给", KeywordCategory.Support, isStackable: true);
            AssertKeyword(catalog, "kw_hp_regen", "生命恢复", KeywordCategory.Support, isStackable: true);

            Assert.IsTrue(catalog.TryGetById("kw_element_clear", out KeywordDefinition elementClear));
            StringAssert.Contains("{0}", elementClear.ValueDescriptionTemplate);
            Assert.AreEqual("附着元素后，经过 3 个完整大回合自动清除当前元素", elementClear.FormatDescription(3));
            Assert.AreEqual("附着元素后，经过 1 个完整大回合自动清除当前元素", elementClear.FormatDescription(1));
            Assert.IsTrue(catalog.TryGetById("kw_freeze", out KeywordDefinition freeze));
            StringAssert.Contains("【冻结】", freeze.ShortDescription);

            Assert.IsTrue(catalog.TryGetById("kw_parasite", out KeywordDefinition parasite));
            StringAssert.Contains("{0}", parasite.ValueDescriptionTemplate);
            Assert.AreEqual("每个己方小回合开始时受到 20 点伤害，并使施加者获得【生命补给-20】", parasite.FormatDescription(20));

            Assert.IsTrue(catalog.TryGetById("kw_hp_supply", out KeywordDefinition hpSupply));
            StringAssert.Contains("{0}", hpSupply.ValueDescriptionTemplate);
            Assert.AreEqual("恢复 20 点生命值", hpSupply.FormatDescription(20));
            StringAssert.Contains("【生命补给-20】", hpSupply.ShortDescription);

            Assert.IsTrue(catalog.TryGetById("kw_hp_regen", out KeywordDefinition hpRegen));
            StringAssert.Contains("{0}", hpRegen.ValueDescriptionTemplate);
            Assert.AreEqual("恢复最大生命值 20% 的生命值", hpRegen.FormatDescription(20));
            StringAssert.Contains("最大生命值", hpRegen.ShortDescription);

            Assert.IsTrue(catalog.TryGetById("kw_crystal_shield", out KeywordDefinition crystalShield));
            Assert.IsFalse(string.IsNullOrWhiteSpace(crystalShield.ShortDescription));
            StringAssert.Contains("50%", crystalShield.ShortDescription);

            // T21.1 词条解析：【生命补给-X】与【生命恢复-X】拆分后各自命中正确词条
            KeywordParseResult supplyParse = parser.Parse("获得【生命补给-20】");
            KeywordTextToken supplyToken = supplyParse.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual(KeywordEffectIds.HpSupply, supplyToken.Keyword.Id);
            Assert.AreEqual(20, supplyToken.NumericValue);
            KeywordParseResult regenParse = parser.Parse("获得【生命恢复-20】");
            KeywordTextToken regenToken = regenParse.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual(KeywordEffectIds.HpRegen, regenToken.Keyword.Id);
            Assert.AreEqual(20, regenToken.NumericValue);
            KeywordParseResult freezeParse = parser.Parse("陷入【冻结】");
            KeywordTextToken freezeToken = freezeParse.Tokens.Single(t => t.IsKeyword);
            Assert.AreEqual(KeywordEffectIds.Freeze, freezeToken.Keyword.Id);

            // 【元素摆脱-N】提取：合法正整数
            Assert.IsTrue(parser.TryExtractElementClearTurns("拥有【元素摆脱-3】;", out int turns3));
            Assert.AreEqual(3, turns3);
            Assert.IsTrue(parser.TryExtractElementClearTurns("附着后【元素摆脱-2】", out int turns2));
            Assert.AreEqual(2, turns2);

            // 非法/缺省/无关键词不误判
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素摆脱-0】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素摆脱】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("【元素附着】与【护盾-400】", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns(null, out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns("   ", out _));
            Assert.IsFalse(parser.TryExtractElementClearTurns(string.Empty, out _));

            // 与既有整数令牌共存的文本仍能提取
            Assert.IsTrue(parser.TryExtractElementClearTurns("获得【护盾-400】并【元素摆脱-3】，同时【元素附着】", out int mixedTurns));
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

            // 默认模板目录：T38-T41 角色倍率数据化后，普攻倍率覆盖 100%–200%、大招覆盖 100%–400%
            // T83：2★ 统一倍率（主攻 2.0/4.0、速攻 1.5/3.0、均衡 1.5/2.0、坦克 1.0/1.0），
            // 3★ 寂灭·时空（2.0/4.0）与磐岩·黄金（1.0/1.0）作为例外单独校验。
            CharacterTemplateCatalog templateCatalog = CharacterTemplateCatalog.Default;
            Assert.Greater(templateCatalog.All.Count, 0);
            Assert.AreEqual(CharacterDatabase.Default.GetTemplates().Count, templateCatalog.All.Count);
            foreach (CharacterDefinition def in templateCatalog.All)
            {
                Assert.That(def.BasicAttackMultiplier, Is.InRange(1.0, 2.0), "Basic multiplier out of data-driven design range: " + def.UnitId);
                Assert.That(def.UltimateMultiplier, Is.InRange(1.0, 4.0), "Ultimate multiplier out of data-driven design range: " + def.UnitId);

                if (def.Rarity == RarityTier.TwoStar)
                {
                    double expectedBasic;
                    double expectedUltimate;
                    switch (def.RoleType)
                    {
                        case RoleType.DPS:
                            expectedBasic = 2.0;
                            expectedUltimate = 4.0;
                            break;
                        case RoleType.Speedster:
                            expectedBasic = 1.5;
                            expectedUltimate = 3.0;
                            break;
                        case RoleType.Balanced:
                            expectedBasic = 1.5;
                            expectedUltimate = 2.0;
                            break;
                        case RoleType.Tank:
                            expectedBasic = 1.0;
                            expectedUltimate = 1.0;
                            break;
                        default:
                            expectedBasic = 1.0;
                            expectedUltimate = 1.0;
                            break;
                    }

                    Assert.AreEqual(expectedBasic, def.BasicAttackMultiplier, 1e-9, "2★ 统一普攻倍率不一致: " + def.UnitId);
                    Assert.AreEqual(expectedUltimate, def.UltimateMultiplier, 1e-9, "2★ 统一大招倍率不一致: " + def.UnitId);
                }
                else if (def.UnitId == "寂灭_时空")
                {
                    Assert.AreEqual(2.0, def.BasicAttackMultiplier, 1e-9, "3★ 寂灭·时空普攻倍率应为 2.0。");
                    Assert.AreEqual(4.0, def.UltimateMultiplier, 1e-9, "3★ 寂灭·时空大招倍率应为 4.0。");
                }
                else if (def.UnitId == "星灵_磐岩黄金")
                {
                    Assert.AreEqual(1.0, def.BasicAttackMultiplier, 1e-9, "3★ 磐岩·黄金普攻倍率应为 1.0。");
                    Assert.AreEqual(1.0, def.UltimateMultiplier, 1e-9, "3★ 磐岩·黄金大招倍率应为 1.0。");
                }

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
            // 模板目录顺序已数据化（首项为磐岩黄金，大招倍率 100%），显式选取标准 2★ 速攻角色（150%/300%）验证解释窗格式
            CharacterDefinition standardDef = CharacterTemplateCatalog.Default.All
                .FirstOrDefault(d => d.UnitId == "星灵_疾风落叶");
            Assert.IsNotNull(standardDef, "Expected standard hero 星灵_疾风落叶 in default template catalog.");
            UnitTemplate unit = standardDef.ToUnitTemplate();
            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            Assert.AreEqual(1.5, profile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(3.0, profile.UltimateMultiplier, 1e-9);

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
                Assert.AreEqual("倍率：150% 攻击力", expectedBasicLine);
                Assert.IsFalse(string.IsNullOrEmpty(basicText));
                Assert.AreEqual(0, basicText.IndexOf(expectedBasicLine, StringComparison.Ordinal),
                    "Basic attack tooltip must start with the multiplier line: " + basicText);
                Assert.IsFalse(basicText.Contains("\u25B6"));

                // 大招解释窗：包含设计倍率行，仅未配置结构化大招时显示“待实装”
                infoView.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Ultimate, Vector2.zero);
                string ultimateText = (string)textProperty.GetValue(descComponent, null);
                string expectedUltimateLine = CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier);
                Assert.IsFalse(string.IsNullOrEmpty(ultimateText));
                Assert.AreEqual(0, ultimateText.IndexOf(expectedUltimateLine, StringComparison.Ordinal),
                    "Ultimate tooltip must start with the multiplier line: " + ultimateText);
                bool hasImplementedUltimate = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
                if (hasImplementedUltimate)
                {
                    StringAssert.DoesNotContain("待实装", ultimateText);
                }
                else
                {
                    StringAssert.Contains("待实装", ultimateText);
                }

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
        public void UltimatePendingSuffix_ReflectsStructuredUltimateEffects_AcrossTooltipAndInfoPage()
        {
            CharacterDefinition implementedDef = null;
            CharacterProfile implementedProfile = null;
            CharacterDefinition pendingDef = null;
            CharacterProfile pendingProfile = null;

            foreach (CharacterDefinition def in CharacterTemplateCatalog.Default.All)
            {
                CharacterProfile resolved = CharacterProfileCatalog.Default.Resolve(def.UnitId, def.RoleType, TeamSide.Player);
                bool hasStructuredUltimate = resolved.UltimateEffects != null && resolved.UltimateEffects.Count > 0;
                bool rawHasPending = !string.IsNullOrEmpty(resolved.UltimateDescription)
                    && resolved.UltimateDescription.IndexOf("待实装", StringComparison.Ordinal) >= 0;

                if (implementedDef == null && hasStructuredUltimate && !rawHasPending)
                {
                    implementedDef = def;
                    implementedProfile = resolved;
                }
                else if (pendingDef == null && !hasStructuredUltimate)
                {
                    // 现网数据中未配置结构化大招的旧角色，原始描述本身已带“待实装”，故不再附加 rawHasPending 过滤
                    pendingDef = def;
                    pendingProfile = resolved;
                }

                if (implementedDef != null && pendingDef != null)
                {
                    break;
                }
            }

            Assert.IsNotNull(implementedDef, "Expected at least one character with structured UltimateEffects.");
            if (pendingDef == null)
            {
                // T38-T41 起默认我方 7 名角色均已实装结构化大招；使用合成旧角色夹具验证“大招·待实装”后缀契约
                pendingDef = new CharacterDefinition(
                    unitId: "T37_LEGACY_PENDING",
                    displayName: "旧版待实装角色",
                    title: "测试旧角色",
                    roleType: RoleType.Balanced,
                    rarity: RarityTier.OneStar,
                    maxHp: 100,
                    attack: 10,
                    defense: 5,
                    speed: 10,
                    basicAttackName: "旧版普攻",
                    basicAttackDescription: "普通攻击。",
                    ultimateName: "旧版终结技",
                    ultimateDescription: "旧版终结技尚未配置结构化效果。",
                    passivePersistentLayer: string.Empty,
                    passiveTriggerLayer: string.Empty);
                pendingProfile = pendingDef.ToCharacterProfile();
            }
            Assert.IsNotNull(pendingDef, "Expected a legacy character fixture without structured UltimateEffects.");
            Assert.AreEqual(0, pendingProfile.UltimateEffects.Count, "Pending fixture must not have structured UltimateEffects.");

            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI must be available in the editor.");
            PropertyInfo textProperty = tmpType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(textProperty, "TMPro.TMP_Text.text property must exist.");

            MethodInfo formatUltimateMethod = typeof(UnitHoverTooltipView).GetMethod(
                "FormatUltimateDescription",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(formatUltimateMethod, "FormatUltimateDescription method must exist.");

            GameObject infoHost = new GameObject("T37_InfoPageHost", typeof(RectTransform));
            infoHost.SetActive(false);
            CharacterInfoPageView infoView = infoHost.AddComponent<CharacterInfoPageView>();

            GameObject tooltipHost = new GameObject("T37_TooltipHost", typeof(RectTransform));
            tooltipHost.SetActive(false);
            UnitHoverTooltipView tooltipView = tooltipHost.AddComponent<UnitHoverTooltipView>();

            GameObject skillDescGo = new GameObject("T37_SkillDesc", typeof(RectTransform));
            Component skillDescComponent = skillDescGo.AddComponent(tmpType);
            GameObject ultNameGo = new GameObject("T37_UltName", typeof(RectTransform));
            Component ultNameComponent = ultNameGo.AddComponent(tmpType);
            GameObject ultDescGo = new GameObject("T37_UltDesc", typeof(RectTransform));
            Component ultDescComponent = ultDescGo.AddComponent(tmpType);

            try
            {
                SetPrivateField(tooltipView, "_initialized", true);
                SetPrivateField(tooltipView, "skillDescriptionText", skillDescComponent);
                SetPrivateField(tooltipView, "ultimateNameText", ultNameComponent);
                SetPrivateField(tooltipView, "ultimateDescriptionText", ultDescComponent);
                SetPrivateField(infoView, "hoverTooltipView", tooltipView);

                var parser = new KeywordTextParser(KeywordCatalog.Default);
                var roster = (IList)GetPrivateField<object>(infoView, "_roster");
                Assert.IsNotNull(roster);
                roster.Add(implementedDef.ToUnitTemplate());
                roster.Add(pendingDef.ToUnitTemplate());

                // 1) 已配置结构化大招：三处均不含“待实装”
                tooltipView.Show(
                    implementedProfile.DisplayName,
                    string.Empty,
                    implementedProfile,
                    Array.Empty<string>(),
                    Vector2.zero,
                    parser);
                string implUltName = (string)textProperty.GetValue(ultNameComponent, null);
                string implUltDesc = (string)textProperty.GetValue(ultDescComponent, null);
                string implFormattedDesc = (string)formatUltimateMethod.Invoke(
                    null,
                    new object[] { implementedProfile, parser.Parse(implementedProfile.UltimateDescription) });

                SetPrivateField(infoView, "_selectedUnitId", implementedDef.UnitId);
                infoView.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Ultimate, Vector2.zero);
                string implSlotDesc = (string)textProperty.GetValue(skillDescComponent, null);

                StringAssert.DoesNotContain("待实装", implUltName);
                StringAssert.DoesNotContain("待实装", implUltDesc);
                StringAssert.DoesNotContain("待实装", implFormattedDesc);
                StringAssert.DoesNotContain("待实装", implSlotDesc);
                Assert.IsFalse(implUltName.Contains("\u25B6"));
                Assert.IsFalse(implSlotDesc.Contains("\u25B6"));

                // 2) 未配置结构化大招：三处均包含“大招·待实装”
                tooltipView.Show(
                    pendingProfile.DisplayName,
                    string.Empty,
                    pendingProfile,
                    Array.Empty<string>(),
                    Vector2.zero,
                    parser);
                string pendingUltName = (string)textProperty.GetValue(ultNameComponent, null);
                string pendingUltDesc = (string)textProperty.GetValue(ultDescComponent, null);
                string pendingFormattedDesc = (string)formatUltimateMethod.Invoke(
                    null,
                    new object[] { pendingProfile, parser.Parse(pendingProfile.UltimateDescription) });

                SetPrivateField(infoView, "_selectedUnitId", pendingDef.UnitId);
                infoView.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Ultimate, Vector2.zero);
                string pendingSlotDesc = (string)textProperty.GetValue(skillDescComponent, null);

                StringAssert.Contains("大招·待实装", pendingUltName);
                StringAssert.Contains("大招·待实装", pendingUltDesc);
                StringAssert.Contains("大招·待实装", pendingFormattedDesc);
                StringAssert.Contains("大招·待实装", pendingSlotDesc);
                Assert.IsFalse(pendingUltName.Contains("\u25B6"));
                Assert.IsFalse(pendingSlotDesc.Contains("\u25B6"));
            }
            finally
            {
                DestroySafe(ultDescGo);
                DestroySafe(ultNameGo);
                DestroySafe(skillDescGo);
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

            unit.ApplyFreeze();
            Assert.AreEqual("[火] [冻结]", UnitSlotView.FormatElementalStatusTag(unit));
            Assert.IsFalse(UnitSlotView.FormatElementalStatusTag(unit).Contains("\u25B6"));
            unit.ClearFreeze();
            Assert.AreEqual("[火]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplyElectroChargedMark();
            Assert.AreEqual("[火] [电流感应]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplyParasite(20, 3, "TAG_SRC", ElementReactionType.BloomHydro);
            Assert.AreEqual("[火] [电流感应] [寄生-20]", UnitSlotView.FormatElementalStatusTag(unit));

            unit.ApplySuperconductVulnerability(4);
            string fullTag = UnitSlotView.FormatElementalStatusTag(unit);
            Assert.AreEqual("[火] [电流感应] [寄生-20] [超导]", fullTag);
            Assert.IsFalse(fullTag.Contains("\u25B6"));

            // 仅冻结状态与阵亡清理
            CharacterBase frozenOnly = CreateUnit("TAG_FROZEN", RoleType.DPS, TeamSide.Player, 2, maxHp: 200);
            frozenOnly.ApplyFreeze();
            Assert.AreEqual("[冻结]", UnitSlotView.FormatElementalStatusTag(frozenOnly));
            Assert.IsFalse(UnitSlotView.FormatElementalStatusTag(frozenOnly).Contains("\u25B6"));
            frozenOnly.TakeDamage(frozenOnly.MaxHp);
            Assert.AreEqual(string.Empty, UnitSlotView.FormatElementalStatusTag(frozenOnly));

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
