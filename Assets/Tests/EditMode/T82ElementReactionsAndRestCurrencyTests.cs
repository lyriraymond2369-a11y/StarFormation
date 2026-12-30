using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T82 元素反应与【连携】改版 + 休整页星尘角标同步专项 EditMode 测试：
    /// 1) 【结晶】不再清除目标原有附着/冻结，护盾为本次攻击伤害 100%；
    /// 2) 【融化】正/逆向（火打冰、冰打火）均触发 +100% 增伤并消耗对应附着；
    /// 3) 【感电】正/逆向（雷打水、水打雷）均触发，水/雷附着队友受 50%、【电流感应】受 100%（同目标去重），
    ///    所有受击者覆盖为雷附着；
    /// 4) 【超导】触发后攻击者同一小回合内获得 1 次【连携】且不掉 Buff；
    /// 5) 【连携】单角色每个完整大回合最多 4 次，第 5 次被拦截，下一大回合重置；
    /// 6) RestPageView 右上角 CurrencyPillText 与 currentCurrency 实时同步，无配方时底部提示正常。
    /// </summary>
    public sealed class T82ElementReactionsAndRestCurrencyTests
    {
        [Test]
        public void T82_01_Crystallize_PreservesOriginalAttachmentAndFreeze_AndGrantsHundredPercentShield()
        {
            // 1) 非冻结目标带火附着：结晶后原火附着保留
            CharacterBase attacker = CreateUnit("T82_CRY_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase target = CreateUnit("T82_CRY_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("T82_CRY_ATK", ElementType.Geo);
            ElementType attachedAfterReaction = ElementType.None;
            pipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "T82_CRY_ATK")
                {
                    attachedAfterReaction = target.AttachedElement;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            Assert.IsTrue(pipeline.StepRound());
            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "T82_CRY_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Crystallize, main.ReactionType);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.AreEqual(ElementType.Pyro, attachedAfterReaction, "【结晶】不得消耗目标原有元素附着。");
            Assert.AreEqual(20, attacker.CurrentShield, "【结晶】护盾应等于本次攻击伤害的 100%。");
            Assert.AreEqual(main.FinalAmount, attacker.CurrentShield);
            Assert.AreEqual(20, attacker.MaxShield);
            BattleCombatEvent shieldEvent = pipeline.CombatEvents.First(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.TargetId == "T82_CRY_ATK"
                && e.ReactionType == ElementReactionType.Crystallize);
            Assert.AreEqual(20, shieldEvent.FinalAmount);
            Assert.AreEqual(20, shieldEvent.ShieldAmount);

            // 2) 冻结目标：结晶后【冻结】保留
            CharacterBase frozenAttacker = CreateUnit("T82_CRYF_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase frozenTarget = CreateUnit("T82_CRYF_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            frozenTarget.ApplyFreeze();
            BattlePipeline frozenPipeline = CreatePipeline();
            frozenPipeline.SetUnitAttackElement("T82_CRYF_ATK", ElementType.Geo);
            bool frozenAfterReaction = false;
            frozenPipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "T82_CRYF_ATK")
                {
                    frozenAfterReaction = frozenTarget.IsFrozen;
                }
            };
            frozenPipeline.Initialize(new ICharacterBase[] { frozenAttacker }, new ICharacterBase[] { frozenTarget });

            Assert.IsTrue(frozenPipeline.StepRound());
            BattleCombatEvent frozenMain = frozenPipeline.CombatEvents.First(e => e.AttackerId == "T82_CRYF_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Crystallize, frozenMain.ReactionType);
            Assert.AreEqual(20, frozenMain.FinalAmount);
            Assert.IsTrue(frozenAfterReaction, "【结晶】不得解除目标原有【冻结】。");
            Assert.AreEqual(20, frozenAttacker.CurrentShield, "【结晶】护盾应等于本次攻击伤害的 100%。");
        }

        [Test]
        public void T82_02_Melt_BothDirections_TriggerAndConsumeCorrespondingAttachment()
        {
            Assert.AreEqual(ElementReactionType.Melt, ElementReactionResolver.ResolveReaction(ElementType.Pyro, ElementType.Cryo));
            Assert.AreEqual(ElementReactionType.Melt, ElementReactionResolver.ResolveReaction(ElementType.Cryo, ElementType.Pyro));

            // 火打冰（冻结视同冰）：+100% 伤害并消耗冻结
            CharacterBase pyroAttacker = CreateUnit("T82_MELT_F_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase frozenTarget = CreateUnit("T82_MELT_F_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            frozenTarget.ApplyFreeze();
            BattlePipeline forwardPipeline = CreatePipeline();
            forwardPipeline.SetUnitAttackElement("T82_MELT_F_ATK", ElementType.Pyro);
            bool frozenMid = true;
            forwardPipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "T82_MELT_F_ATK")
                {
                    frozenMid = frozenTarget.IsFrozen;
                }
            };
            forwardPipeline.Initialize(new ICharacterBase[] { pyroAttacker }, new ICharacterBase[] { frozenTarget });
            Assert.IsTrue(forwardPipeline.StepRound());
            BattleCombatEvent forwardMain = forwardPipeline.CombatEvents.First(e => e.AttackerId == "T82_MELT_F_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Melt, forwardMain.ReactionType);
            Assert.AreEqual(40, forwardMain.FinalAmount);
            Assert.IsTrue(forwardMain.TriggerTags.Contains("融化"));
            Assert.IsFalse(frozenMid, "融化应消耗并解除目标冻结。");
            Assert.AreEqual(460, frozenTarget.CurrentHp);
            Assert.AreEqual(ElementType.None, frozenTarget.AttachedElement);

            // 冰打火（逆向）：+100% 伤害并消耗目标火附着
            CharacterBase cryoAttacker = CreateUnit("T82_MELT_R_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 400, atk: 20, spd: 10);
            CharacterBase pyroTarget = CreateUnit("T82_MELT_R_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 500, atk: 0, spd: 1);
            pyroTarget.ApplyElementAttachment(ElementType.Pyro);
            BattlePipeline reversePipeline = CreatePipeline();
            reversePipeline.SetUnitAttackElement("T82_MELT_R_ATK", ElementType.Cryo);
            ElementType attachedMid = ElementType.Hydro;
            reversePipeline.ActionExecuted += record =>
            {
                if (record.ActorId == "T82_MELT_R_ATK")
                {
                    attachedMid = pyroTarget.AttachedElement;
                }
            };
            reversePipeline.Initialize(new ICharacterBase[] { cryoAttacker }, new ICharacterBase[] { pyroTarget });
            Assert.IsTrue(reversePipeline.StepRound());
            BattleCombatEvent reverseMain = reversePipeline.CombatEvents.First(e => e.AttackerId == "T82_MELT_R_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.Melt, reverseMain.ReactionType);
            Assert.AreEqual(40, reverseMain.FinalAmount);
            Assert.IsTrue(reverseMain.TriggerTags.Contains("融化"));
            Assert.AreEqual(ElementType.None, attachedMid, "逆向融化应消耗目标火附着。");
            Assert.AreEqual(460, pyroTarget.CurrentHp);
        }

        [Test]
        public void T82_03_ElectroCharged_BothDirections_AttachedTake50_MarkedTake100_DedupAndAllOverwrittenToElectro()
        {
            AssertElectroChargedScenario(ElementType.Electro, ElementType.Hydro); // 雷打水
            AssertElectroChargedScenario(ElementType.Hydro, ElementType.Electro); // 水打雷
        }

        [Test]
        public void T82_04_Superconduct_GrantsSingleAssistInSameMinorTurn_WithoutDroppingBuffs()
        {
            CharacterBase attacker = CreateUnit("T82_SC_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 500, atk: 20, spd: 20);
            CharacterBase target = CreateUnit("T82_SC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 600, atk: 0, spd: 1);
            target.ApplyElementAttachment(ElementType.Electro);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAttackElement("T82_SC_ATK", ElementType.Cryo);
            int attackerTurnEndedCount = 0;
            attacker.TurnEnded += _ => attackerTurnEndedCount++;
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            Assert.IsTrue(pipeline.StepRound());

            List<BattleActionRecord> attackerActions = pipeline.ActionLog
                .Where(r => string.Equals(r.ActorId, "T82_SC_ATK", StringComparison.Ordinal))
                .ToList();
            Assert.AreEqual(2, attackerActions.Count, "主击 + 超导赋予的 1 次【连携】。");
            BattleActionRecord main = attackerActions.Single(r => !r.TriggerTags.Contains("连携"));
            BattleActionRecord assist = attackerActions.Single(r => r.TriggerTags.Contains("连携"));
            Assert.AreEqual(ElementReactionType.Superconduct, main.ReactionType);
            Assert.AreEqual(20, main.ActualDamage);
            Assert.AreEqual(20, assist.ActualDamage);
            Assert.AreEqual(main.TurnSequenceInRound, assist.TurnSequenceInRound, "【连携】必须在同一小回合内出手。");
            Assert.AreEqual(560, target.CurrentHp, "主击 20 + 连携 20 = 40 伤害。");
            Assert.AreEqual(1, pipeline.PlayerTurnCount, "【连携】不新增己方小回合。");
            Assert.AreEqual(1, attackerTurnEndedCount, "【连携】不触发额外 TurnEnded，不掉 Buff。");
            Assert.AreEqual(1, pipeline.GetUnitAssistCountInCurrentRound("T82_SC_ATK"));
            Assert.IsFalse(target.HasSuperconductVulnerability, "T82 超导不再施加易伤。");
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.ReactionType == ElementReactionType.Superconduct
                && e.AttackerId == "T82_SC_ATK"
                && e.TargetId == "T82_SC_ATK"
                && e.TriggerTags.Contains("超导")
                && e.TriggerTags.Contains("连携")
                && e.FinalAmount == 1
                && e.DetailText == "超导 触发连携"));
        }

        [Test]
        public void T82_05_Assist_PerUnitPerRoundCapFour_BlocksFifthAndResetsNextFullRound()
        {
            Assert.AreEqual(4, BattlePipeline.MaxAssistsPerUnitPerRound);

            CharacterBase actor = CreateUnit("T82_CAP_ACT", RoleType.DPS, TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase target = CreateUnit("T82_CAP_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 100000, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });

            for (int i = 1; i <= BattlePipeline.MaxAssistsPerUnitPerRound; i++)
            {
                Assert.IsTrue(pipeline.TriggerAssistAttack(actor), "第 " + i + " 次【连携】应成功。");
                Assert.AreEqual(i, pipeline.GetUnitAssistCountInCurrentRound("T82_CAP_ACT"));
            }

            int hpBeforeFifth = target.CurrentHp;
            Assert.IsFalse(pipeline.TriggerAssistAttack(actor), "第 5 次【连携】应被单大回合每角色上限拦截。");
            Assert.AreEqual(hpBeforeFifth, target.CurrentHp, "被拦截的【连携】不得造成伤害。");
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound, pipeline.GetUnitAssistCountInCurrentRound("T82_CAP_ACT"));
            Assert.AreEqual(
                BattlePipeline.MaxAssistsPerUnitPerRound,
                pipeline.ActionLog.Count(r => string.Equals(r.ActorId, "T82_CAP_ACT", StringComparison.Ordinal) && r.TriggerTags.Contains("连携")));
            Assert.AreEqual(100000 - (BattlePipeline.MaxAssistsPerUnitPerRound * 100), target.CurrentHp);

            // 下一完整大回合开始重置计数
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(0, pipeline.GetUnitAssistCountInCurrentRound("T82_CAP_ACT"));
            Assert.IsTrue(pipeline.TriggerAssistAttack(actor), "下一大回合应正常重置并允许再次触发【连携】。");
            Assert.AreEqual(1, pipeline.GetUnitAssistCountInCurrentRound("T82_CAP_ACT"));
        }

        [Test]
        public void T82_06_RestPageView_CurrencyPillSyncsWithCurrentCurrency_AndNoRecipeHintIsNormal()
        {
            var go = new GameObject("T82_RestPageViewRoot", typeof(RectTransform));
            try
            {
                RestPageView view = go.AddComponent<RestPageView>();
                view.InitializeIfNeeded();

                var controller = new RestRoomController();
                IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(random: new SeededRandomSource(82));
                Assert.IsTrue(options.All(o => o.Kind != RestPreparationOptionKind.FreeBuffFusion),
                    "无 Buff 库存时休整页不应生成免费融合项。");
                var node = new MapNodeData("L3_N0", layerIndex: 2, columnIndex: 0, normalizedX: 0.5f, nodeType: MapNodeType.Rest, battleSeed: 82);

                view.RenderRestOptions(
                    layerNumber: 3,
                    totalLayers: 6,
                    node: node,
                    options: options,
                    currentCurrency: 120,
                    roomTitle: "星火营地");

                Assert.AreEqual("星尘 120", view.CurrencyPillText, "休整页右上角星尘角标应与 currentCurrency 同步。");
                StringAssert.Contains("当前未满足免费融合条件", view.StatusText, "无可用融合配方时底部应显示正常提示。");
                Assert.IsFalse(view.StatusText.Contains("\u25B6"));

                view.UpdateCurrencyDisplay(456);
                Assert.AreEqual("星尘 456", view.CurrencyPillText, "UpdateCurrencyDisplay 应实时刷新星尘角标。");

                view.UpdateCurrencyDisplay(-9);
                Assert.AreEqual("星尘 0", view.CurrencyPillText, "负数星尘应夹紧为 0。");

                view.RenderRestOptions(
                    layerNumber: 3,
                    totalLayers: 6,
                    node: node,
                    options: options,
                    currentCurrency: 789,
                    roomTitle: "星火营地");
                Assert.AreEqual("星尘 789", view.CurrencyPillText, "重新渲染休整页应使用最新 currentCurrency。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void AssertElectroChargedScenario(ElementType attackElement, ElementType targetElement)
        {
            string scenario = attackElement + "->" + targetElement;
            CharacterBase attacker = CreateUnit("T82_EC_ATK", RoleType.DPS, TeamSide.Player, 5, maxHp: 400, atk: 20, spd: 10);
            CharacterBase mainTarget = CreateUnit("T82_EC_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 0, spd: 1);
            CharacterBase attachedHydroAlly = CreateUnit("T82_EC_HYDRO", RoleType.Tank, TeamSide.Enemy, 2, maxHp: 300, atk: 0, spd: 1);
            CharacterBase attachedElectroAlly = CreateUnit("T82_EC_ELECTRO", RoleType.Tank, TeamSide.Enemy, 3, maxHp: 300, atk: 0, spd: 1);
            CharacterBase markedAlly = CreateUnit("T82_EC_MARKED", RoleType.Tank, TeamSide.Enemy, 4, maxHp: 300, atk: 0, spd: 1);
            CharacterBase markedWithHydroAlly = CreateUnit("T82_EC_MARKED_HYDRO", RoleType.Tank, TeamSide.Enemy, 5, maxHp: 300, atk: 0, spd: 1);
            CharacterBase plainAlly = CreateUnit("T82_EC_PLAIN", RoleType.Tank, TeamSide.Enemy, 6, maxHp: 300, atk: 0, spd: 1);

            mainTarget.ApplyElementAttachment(targetElement);
            attachedHydroAlly.ApplyElementAttachment(ElementType.Hydro);
            attachedElectroAlly.ApplyElementAttachment(ElementType.Electro);
            markedAlly.ApplyElectroChargedMark();
            markedWithHydroAlly.ApplyElectroChargedMark();
            markedWithHydroAlly.ApplyElementAttachment(ElementType.Hydro);

            var attachedAfterReaction = new Dictionary<string, ElementType>(StringComparer.Ordinal);
            BattlePipeline pipeline = CreatePipeline(new FixedTargetSelector("T82_EC_TGT"));
            pipeline.SetUnitAttackElement("T82_EC_ATK", attackElement);
            pipeline.ActionExecuted += record =>
            {
                if (record != null
                    && string.Equals(record.ActorId, "T82_EC_ATK", StringComparison.Ordinal)
                    && record.ReactionType == ElementReactionType.ElectroCharged)
                {
                    attachedAfterReaction["T82_EC_TGT"] = mainTarget.AttachedElement;
                    attachedAfterReaction["T82_EC_HYDRO"] = attachedHydroAlly.AttachedElement;
                    attachedAfterReaction["T82_EC_ELECTRO"] = attachedElectroAlly.AttachedElement;
                    attachedAfterReaction["T82_EC_MARKED"] = markedAlly.AttachedElement;
                    attachedAfterReaction["T82_EC_MARKED_HYDRO"] = markedWithHydroAlly.AttachedElement;
                    attachedAfterReaction["T82_EC_PLAIN"] = plainAlly.AttachedElement;
                }
            };
            pipeline.Initialize(
                new ICharacterBase[] { attacker },
                new ICharacterBase[] { mainTarget, attachedHydroAlly, attachedElectroAlly, markedAlly, markedWithHydroAlly, plainAlly });

            Assert.IsTrue(pipeline.StepRound(), "场景推进失败：" + scenario);
            BattleCombatEvent main = pipeline.CombatEvents.First(e => e.AttackerId == "T82_EC_ATK" && !e.IsReactionSecondary);
            Assert.AreEqual(ElementReactionType.ElectroCharged, main.ReactionType, "应触发感电：" + scenario);
            Assert.AreEqual(20, main.FinalAmount);
            Assert.IsTrue(mainTarget.HasElectroChargedMark, "主目标应挂载【电流感应】：" + scenario);

            List<BattleCombatEvent> chains = pipeline.CombatEvents
                .Where(e => e.ReactionType == ElementReactionType.ElectroCharged
                    && e.IsReactionSecondary
                    && e.EventKind == CombatEventKind.Attack)
                .ToList();
            Assert.AreEqual(4, chains.Count, "应仅 4 名合格目标受到感电传导且同目标去重：" + scenario);

            BattleCombatEvent hydroChain = chains.Single(e => e.TargetId == "T82_EC_HYDRO");
            BattleCombatEvent electroChain = chains.Single(e => e.TargetId == "T82_EC_ELECTRO");
            BattleCombatEvent markedChain = chains.Single(e => e.TargetId == "T82_EC_MARKED");
            BattleCombatEvent markedHydroChain = chains.Single(e => e.TargetId == "T82_EC_MARKED_HYDRO");
            Assert.AreEqual(10, hydroChain.FinalAmount, "水附着队友受 50% 伤害：" + scenario);
            Assert.AreEqual(10, electroChain.FinalAmount, "雷附着队友受 50% 伤害：" + scenario);
            Assert.AreEqual(20, markedChain.FinalAmount, "【电流感应】队友受 100% 伤害：" + scenario);
            Assert.AreEqual(20, markedHydroChain.FinalAmount, "同时带【电流感应】与水附着按 100% 取高去重：" + scenario);
            Assert.IsFalse(hydroChain.TriggerTags.Contains("电流感应"));
            Assert.IsTrue(markedChain.TriggerTags.Contains("电流感应"));
            Assert.IsTrue(markedHydroChain.TriggerTags.Contains("电流感应"));
            Assert.IsTrue(markedHydroChain.TriggerTags.Contains("元素附着-雷"));

            Assert.AreEqual(280, mainTarget.CurrentHp, scenario);
            Assert.AreEqual(290, attachedHydroAlly.CurrentHp, scenario);
            Assert.AreEqual(290, attachedElectroAlly.CurrentHp, scenario);
            Assert.AreEqual(280, markedAlly.CurrentHp, scenario);
            Assert.AreEqual(280, markedWithHydroAlly.CurrentHp, scenario);
            Assert.AreEqual(300, plainAlly.CurrentHp, scenario);

            Assert.AreEqual(ElementType.Electro, attachedAfterReaction["T82_EC_TGT"], "主目标感电后覆盖为雷附着：" + scenario);
            Assert.AreEqual(ElementType.Electro, attachedAfterReaction["T82_EC_HYDRO"], "水附着受击者应覆盖为雷附着：" + scenario);
            Assert.AreEqual(ElementType.Electro, attachedAfterReaction["T82_EC_ELECTRO"], "雷附着受击者应覆盖为雷附着：" + scenario);
            Assert.AreEqual(ElementType.Electro, attachedAfterReaction["T82_EC_MARKED"], "【电流感应】受击者应覆盖为雷附着：" + scenario);
            Assert.AreEqual(ElementType.Electro, attachedAfterReaction["T82_EC_MARKED_HYDRO"], "去重受击者应覆盖为雷附着：" + scenario);
            Assert.AreEqual(ElementType.None, attachedAfterReaction["T82_EC_PLAIN"], "未受感电伤害者不应被覆盖附着：" + scenario);
        }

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
    }
}
