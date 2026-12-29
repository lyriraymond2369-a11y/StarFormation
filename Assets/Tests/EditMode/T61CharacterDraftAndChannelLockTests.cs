using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T61 主线 4：选角色 Core 逻辑、全渠道硬收口与选角界面 EditMode 单元测试。
    /// </summary>
    [TestFixture]
    public sealed class T61CharacterDraftAndChannelLockTests
    {
        private static IReadOnlyList<UnitTemplate> BuildPool(int count)
        {
            var list = new List<UnitTemplate>(count);
            for (int i = 1; i <= count; i++)
            {
                RoleType role = (RoleType)((i - 1) % 4);
                ElementType element = (ElementType)(1 + ((i - 1) % 7));
                list.Add(new UnitTemplate(
                    unitId: $"T61_UNIT_{i:D2}",
                    roleType: role,
                    maxHp: 100 + i * 5,
                    attack: 20 + i,
                    defense: 8 + (i % 4),
                    speed: 10 + (i % 5),
                    rarity: i <= 2 ? RarityTier.ThreeStar : (i <= 5 ? RarityTier.TwoStar : RarityTier.OneStar),
                    element: element));
            }

            return list.AsReadOnly();
        }

        // =========================================================================
        // 1. 开局 4 轮「3 选 1」
        // =========================================================================

        [Test]
        public void OpeningDraft_FourRounds_ThreeUniqueCandidates_ExcludesOwnedAndCompletes()
        {
            IReadOnlyList<UnitTemplate> pool = BuildPool(9);
            var roster = new SpriteDraftService(Array.Empty<UnitTemplate>(), new SeededRandomSource(6101), GameConfig.Default);
            var draft = new CharacterDraftService(pool, seed: 6101);

            OpeningDraftState state = draft.StartOpeningDraft();
            Assert.IsFalse(state.IsCompleted);
            Assert.IsFalse(state.AllowSkip);
            Assert.AreEqual(CharacterDraftMode.Opening, state.Mode);
            Assert.AreEqual(1, state.CurrentRound);
            Assert.AreEqual(4, state.TotalRounds);
            Assert.AreEqual(3, state.CurrentCandidates.Count);

            var pickedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int round = 1; round <= 4; round++)
            {
                OpeningDraftState cur = draft.State;
                Assert.AreEqual(round, cur.CurrentRound, $"Expected round {round}.");
                Assert.AreEqual(3, cur.CurrentCandidates.Count, $"Round {round} should offer 3 candidates.");

                // 同轮 3 名候选无重复且不包含之前已选角色
                int distinctCount = cur.CurrentCandidates.Select(c => c.UnitId).Distinct(StringComparer.Ordinal).Count();
                Assert.AreEqual(3, distinctCount, $"Round {round} candidates must be distinct.");
                foreach (UnitTemplate candidate in cur.CurrentCandidates)
                {
                    Assert.IsFalse(pickedIds.Contains(candidate.UnitId), $"Round {round} offered already-owned unit {candidate.UnitId}.");
                }

                string pickId = cur.CurrentCandidates[0].UnitId;
                Assert.IsTrue(
                    draft.TrySelectCandidate(pickId, out UnitTemplate picked, out string err, targetRoster: roster),
                    $"Round {round} pick failed: {err}");
                Assert.IsNotNull(picked);
                Assert.AreEqual(pickId, picked.UnitId);
                Assert.IsTrue(pickedIds.Add(pickId));
            }

            Assert.IsFalse(draft.IsActive);
            Assert.IsTrue(draft.State.IsCompleted);
            Assert.IsFalse(draft.State.WasSkipped);
            Assert.AreEqual(0, draft.State.CurrentCandidates.Count);
            Assert.AreEqual(4, draft.State.PickedUnits.Count);
            Assert.AreEqual(4, roster.Roster.Count);

            // 同 Seed 确定性复现
            var draftReplay = new CharacterDraftService(pool, seed: 6101);
            OpeningDraftState replayRound1 = draftReplay.StartOpeningDraft();
            CollectionAssert.AreEqual(
                new CharacterDraftService(pool, seed: 6101).StartOpeningDraft().CurrentCandidates.Select(c => c.UnitId).ToArray(),
                replayRound1.CurrentCandidates.Select(c => c.UnitId).ToArray());
        }

        [Test]
        public void OpeningDraft_DisallowsSkip_AndRejectsInvalidCandidate()
        {
            IReadOnlyList<UnitTemplate> pool = BuildPool(9);
            var draft = new CharacterDraftService(pool, seed: 6102);
            OpeningDraftState initial = draft.StartOpeningDraft();

            Assert.IsFalse(initial.AllowSkip);
            Assert.IsFalse(draft.TrySkip(out string skipError));
            Assert.IsFalse(string.IsNullOrWhiteSpace(skipError));
            Assert.IsTrue(draft.IsActive);
            Assert.AreEqual(1, draft.State.CurrentRound);

            Assert.IsFalse(draft.TrySelectCandidate("NOT_IN_CANDIDATES", out UnitTemplate picked, out string pickError));
            Assert.IsNull(picked);
            Assert.IsFalse(string.IsNullOrWhiteSpace(pickError));
            Assert.AreEqual(1, draft.State.CurrentRound);
        }

        // =========================================================================
        // 2. 战后选角（正常 3 选 1 / 跳过 / 池不足 3 人 / 池空自动跳过）
        // =========================================================================

        [Test]
        public void PostBattleDraft_AllowsPickOne_AndAllowsSkip()
        {
            IReadOnlyList<UnitTemplate> pool = BuildPool(9);
            var initialOwned = pool.Take(4).ToList();
            var roster = new SpriteDraftService(initialOwned, new SeededRandomSource(6103), GameConfig.Default);

            // 分支 A：正常 3 选 1 入队
            var draftPick = new CharacterDraftService(pool, seed: 6103);
            OpeningDraftState stateA = draftPick.StartPostBattleDraft(roster.Roster.Select(u => u.UnitId));
            Assert.AreEqual(CharacterDraftMode.PostBattle, stateA.Mode);
            Assert.IsTrue(stateA.AllowSkip);
            Assert.IsFalse(stateA.IsCompleted);
            Assert.AreEqual(3, stateA.CurrentCandidates.Count);
            foreach (UnitTemplate c in stateA.CurrentCandidates)
            {
                Assert.IsFalse(initialOwned.Any(o => o.UnitId == c.UnitId));
            }

            string targetId = stateA.CurrentCandidates[1].UnitId;
            Assert.IsTrue(draftPick.TrySelectCandidate(targetId, out UnitTemplate recruited, out _, targetRoster: roster));
            Assert.AreEqual(targetId, recruited.UnitId);
            Assert.IsTrue(draftPick.State.IsCompleted);
            Assert.IsFalse(draftPick.State.WasSkipped);
            Assert.AreEqual(5, roster.Roster.Count);

            // 分支 B：主动跳过不增加角色
            var draftSkip = new CharacterDraftService(pool, seed: 6104);
            OpeningDraftState stateB = draftSkip.StartPostBattleDraft(roster.Roster.Select(u => u.UnitId));
            Assert.IsTrue(stateB.AllowSkip);
            Assert.IsTrue(draftSkip.TrySkip(out string skipErr), skipErr);
            Assert.IsTrue(draftSkip.State.IsCompleted);
            Assert.IsTrue(draftSkip.State.WasSkipped);
            Assert.AreEqual(0, draftSkip.State.PickedUnits.Count);
            Assert.AreEqual(5, roster.Roster.Count);
        }

        [Test]
        public void PostBattleDraft_HandlesFewerThanThreeAndEmptyPool_WithoutDeadlock()
        {
            IReadOnlyList<UnitTemplate> pool = BuildPool(6);

            // 仅剩 2 人未拥有
            var owned4 = pool.Take(4).Select(u => u.UnitId).ToArray();
            var draftTwo = new CharacterDraftService(pool, seed: 6105);
            OpeningDraftState stateTwo = draftTwo.StartPostBattleDraft(owned4);
            Assert.IsFalse(stateTwo.IsCompleted);
            Assert.AreEqual(2, stateTwo.CurrentCandidates.Count);
            Assert.AreEqual(2, stateTwo.CurrentCandidates.Select(c => c.UnitId).Distinct(StringComparer.Ordinal).Count());

            // 仅剩 1 人未拥有
            var owned5 = pool.Take(5).Select(u => u.UnitId).ToArray();
            var draftOne = new CharacterDraftService(pool, seed: 6106);
            OpeningDraftState stateOne = draftOne.StartPostBattleDraft(owned5);
            Assert.IsFalse(stateOne.IsCompleted);
            Assert.AreEqual(1, stateOne.CurrentCandidates.Count);

            // 池为空：自动跳过并完成，绝不卡死
            var ownedAll = pool.Select(u => u.UnitId).ToArray();
            var draftEmpty = new CharacterDraftService(pool, seed: 6107);
            OpeningDraftState stateEmpty = draftEmpty.StartPostBattleDraft(ownedAll);
            Assert.IsTrue(stateEmpty.IsCompleted);
            Assert.IsTrue(stateEmpty.WasSkipped);
            Assert.AreEqual(0, stateEmpty.CurrentCandidates.Count);
            Assert.IsFalse(draftEmpty.IsActive);
        }

        // =========================================================================
        // 3. 全渠道硬收口（Guard / Shop / Reward / Rest / Event）
        // =========================================================================

        [Test]
        public void AcquisitionGuard_BlocksUnauthorizedChannels_AndAllowsAuthorizedChannels()
        {
            // 拦截 Shop / Reward / Rest / EventPlain / 缺词条 EventSpecial / 越界开局 / 非战后
            CharacterAcquisitionDecision shopDecision = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForShop(), "U1");
            Assert.IsFalse(shopDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedShop, shopDecision.DenialReason);
            Assert.IsFalse(string.IsNullOrWhiteSpace(shopDecision.DiagnosticMessage));

            CharacterAcquisitionDecision rewardDecision = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForReward(), "U1");
            Assert.IsFalse(rewardDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedReward, rewardDecision.DenialReason);

            CharacterAcquisitionDecision restDecision = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForRest(), "U1");
            Assert.IsFalse(restDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedRest, restDecision.DenialReason);

            CharacterAcquisitionDecision plainEventDecision = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForEvent(new[] { "has_scout", "currency>=50" }), "U1");
            Assert.IsFalse(plainEventDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedPlainEvent, plainEventDecision.DenialReason);

            CharacterAcquisitionDecision specialMissingTag = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForEventSpecial(Array.Empty<string>()), "U1");
            Assert.IsFalse(specialMissingTag.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.MissingSpecialEventTag, specialMissingTag.DenialReason);

            CharacterAcquisitionDecision openingOutOfRange = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForOpeningDraft(5), "U1");
            Assert.IsFalse(openingOutOfRange.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.OpeningDraftRoundOutOfRange, openingOutOfRange.DenialReason);

            CharacterAcquisitionDecision notPostBattle = CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForPostBattleDraft(isPostBattleSettlement: false), "U1");
            Assert.IsFalse(notPostBattle.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.NotInPostBattlePhase, notPostBattle.DenialReason);

            // 放行 OpeningDraft(1..4) / PostBattleDraft(true) / EventSpecial(allow_recruit / grant_character)
            Assert.IsTrue(CharacterAcquisitionGuard.Evaluate(CharacterAcquisitionContext.ForOpeningDraft(1), "U1").IsAllowed);
            Assert.IsTrue(CharacterAcquisitionGuard.Evaluate(CharacterAcquisitionContext.ForOpeningDraft(4), "U1").IsAllowed);
            Assert.IsTrue(CharacterAcquisitionGuard.Evaluate(CharacterAcquisitionContext.ForPostBattleDraft(true), "U1").IsAllowed);
            Assert.IsTrue(CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForEvent(new[] { CharacterAcquisitionGuard.SpecialEventRecruitTag }), "U1").IsAllowed);
            Assert.IsTrue(CharacterAcquisitionGuard.Evaluate(
                CharacterAcquisitionContext.ForEvent(new[] { CharacterAcquisitionGuard.SpecialEventGrantCharacterTag }), "U1").IsAllowed);
        }

        [Test]
        public void ShopRoomController_BlocksCharacterOffers_EvenIfConfigured()
        {
            var illegalOffer = new ShopItemOfferDefinition(
                offerId: "OFFER_ILLEGAL_CHAR",
                displayName: "违规角色契约",
                itemKind: "Character",
                price: 50,
                stock: 1,
                targetId: "星灵_磐岩黄金",
                description: "测试商店硬拦截角色获取。");
            var shopRoom = new RoomDefinition(
                roomId: "ROOM_SHOP_T61_LOCK",
                displayName: "T61 商店锁测",
                nodeType: MapNodeType.Shop,
                layerMin: 1,
                layerMax: 6,
                weight: 100,
                shopPayload: new ShopRoomPayload(refreshCost: 20, offers: new[] { illegalOffer }));

            var controller = new ShopRoomController(shopRoom);
            int currency = 500;
            ShopOfferRuntimeState state = controller.EvaluateOffer("OFFER_ILLEGAL_CHAR", currency);
            Assert.IsNotNull(state);
            Assert.IsFalse(state.CanPurchase, "Shop must hard-block Character offers.");
            Assert.AreEqual(ShopPurchaseFailureKind.ConditionNotMet, state.FailureKind);
            StringAssert.Contains("商店渠道", state.UnpurchasableReason);

            ShopPurchaseResult purchase = controller.TryPurchase("OFFER_ILLEGAL_CHAR", ref currency);
            Assert.IsFalse(purchase.Success);
            Assert.AreEqual(500, currency, "Blocked shop character purchase must not deduct currency.");
        }

        [Test]
        public void RewardPoolResolver_BlocksRecruitCandidate_ForNonCombatNodes()
        {
            var resolver = new RewardPoolResolver(RelicCatalog.Default);
            var buffSystem = new BuffSystem(GameSessionPresenter.BuildSessionBuffPool(), new SeededRandomSource(6108));
            IReadOnlyList<UnitTemplate> allTemplates = CharacterTemplateCatalog.Default.CreateUnitTemplates();
            var rng = new SeededRandomSource(6108);

            // 非战斗节点（Reward / Shop / Rest / Event）一律返回 null
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Reward, allTemplates, Array.Empty<string>(), rng));
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Shop, allTemplates, Array.Empty<string>(), rng));
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Rest, allTemplates, Array.Empty<string>(), rng));
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Event, allTemplates, Array.Empty<string>(), rng));

            NodeRewardBundle rewardBundle = resolver.ResolveRewards(
                MapNodeType.Reward,
                buffSystem,
                rng,
                ownedRelicIds: Array.Empty<string>(),
                allPlayerTemplates: allTemplates,
                ownedUnitIds: Array.Empty<string>());
            Assert.IsNull(rewardBundle.RecruitCandidate, "Reward node bundle must never contain a RecruitCandidate.");

            NodeRewardBundle rewardPityBundle = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Reward,
                buffSystem,
                rng,
                ownedRelicIds: Array.Empty<string>(),
                allPlayerTemplates: allTemplates,
                ownedUnitIds: Array.Empty<string>());
            Assert.IsNull(rewardPityBundle.RecruitCandidate, "Reward node pity bundle must never contain a RecruitCandidate.");
        }

        [Test]
        public void EventOutcomeExecutor_BlocksGrantCharacterWithoutSpecialTag_AndAllowsWithSpecialTag()
        {
            CharacterTemplateCatalog catalog = CharacterTemplateCatalog.Default;
            IReadOnlyList<UnitTemplate> allTemplates = catalog.CreateUnitTemplates();
            Assert.GreaterOrEqual(allTemplates.Count, 2);

            UnitTemplate initialUnit = allTemplates[0];
            UnitTemplate targetRecruit = allTemplates[1];
            var roster = new SpriteDraftService(new[] { initialUnit }, new SeededRandomSource(6109), GameConfig.Default);
            var buffSystem = new BuffSystem(GameSessionPresenter.BuildSessionBuffPool(), new SeededRandomSource(6109));
            var relics = new RelicInventory();
            int currency = 100;

            // 1) 普通事件（无特殊词条）：GrantCharacter 被硬拦截，队伍人数不变
            var plainChoice = new EventChoiceDefinition(
                choiceId: "PLAIN_RECRUIT",
                label: "尝试招募（无特殊词条）",
                resultTexts: new[] { "普通事件尝试招募。" },
                outcomes: new[] { new EventOutcomeDefinition(EventOutcomeKind.GrantCharacter, targetRecruit.UnitId) },
                conditionTags: Array.Empty<string>());

            bool executedPlain = EventOutcomeExecutor.TryExecuteChoice(
                plainChoice,
                NarrativeEvaluationContext.Empty,
                partyUnits: Array.Empty<ICharacterBase>(),
                buffSystem: buffSystem,
                relicInventory: relics,
                currency: ref currency,
                report: out EventOutcomeExecutionReport plainReport,
                conditionResult: out NarrativeConditionResult plainCond,
                rosterService: roster,
                characterCatalog: catalog);

            Assert.IsTrue(executedPlain);
            Assert.IsTrue(plainCond.IsSatisfied);
            Assert.AreEqual(0, plainReport.GrantedCharacterIds.Count, "Plain event without special tag must not grant character.");
            Assert.AreEqual(1, roster.Roster.Count, "Roster must remain unchanged when plain event attempts GrantCharacter.");
            Assert.IsTrue(plainReport.Warnings.Any(w => w.Contains("CharacterAcquisitionGuard")), "Diagnostic warning must be recorded.");

            // 2) 特殊事件（携带 allow_recruit 词条）：正常放行并加入队伍
            var specialChoice = new DialogueChoiceNode(
                choiceId: "SPECIAL_RECRUIT",
                label: "特殊共鸣招募",
                conditionTags: new[] { CharacterAcquisitionGuard.SpecialEventRecruitTag },
                outcomes: new[] { new EventOutcomeDefinition(EventOutcomeKind.GrantCharacter, targetRecruit.UnitId) });

            bool executedSpecial = EventOutcomeExecutor.TryExecuteChoice(
                specialChoice,
                NarrativeEvaluationContext.Empty,
                partyUnits: Array.Empty<ICharacterBase>(),
                buffSystem: buffSystem,
                relicInventory: relics,
                currency: ref currency,
                report: out EventOutcomeExecutionReport specialReport,
                conditionResult: out NarrativeConditionResult specialCond,
                rosterService: roster,
                characterCatalog: catalog);

            Assert.IsTrue(executedSpecial);
            Assert.IsTrue(specialCond.IsSatisfied);
            Assert.AreEqual(1, specialReport.GrantedCharacterIds.Count);
            Assert.AreEqual(targetRecruit.UnitId, specialReport.GrantedCharacterIds[0]);
            Assert.AreEqual(2, roster.Roster.Count);
            Assert.IsTrue(roster.Roster.Any(u => u.UnitId == targetRecruit.UnitId));
        }

        // =========================================================================
        // 4. CharacterDraftView 与 GameSessionPresenter 集成测试
        // =========================================================================

        [Test]
        public void CharacterDraftView_OpeningVsPostBattleUi_AndSelectionConfirmFlow()
        {
            var host = new GameObject("T61_DraftView_Test");
            try
            {
                CharacterDraftView view = host.AddComponent<CharacterDraftView>();
                IReadOnlyList<UnitTemplate> pool = BuildPool(6);
                var draft = new CharacterDraftService(pool, seed: 6110);

                // 开局模式：显示 1/4、隐藏并禁用跳过按钮、选中后启用确认
                OpeningDraftState openingState = draft.StartOpeningDraft();
                view.RenderState(openingState);
                view.SetVisible(true);

                Assert.IsTrue(view.IsVisible);
                Assert.AreEqual("1/4", view.ProgressBadgeText);
                Assert.AreEqual(3, view.RenderedCardCount);
                Assert.IsFalse(view.IsSkipButtonVisible, "Opening mode must hide skip button.");
                Assert.IsFalse(view.IsSkipButtonInteractable, "Opening mode must disable skip button.");
                Assert.IsFalse(view.IsConfirmButtonInteractable, "Confirm button must remain disabled before selecting a card.");

                string confirmedId = null;
                view.CandidateConfirmed += id => confirmedId = id;
                string firstId = openingState.CurrentCandidates[0].UnitId;
                Assert.IsTrue(view.SelectCandidate(firstId));
                Assert.IsTrue(view.IsConfirmButtonInteractable);
                Assert.IsTrue(view.ConfirmSelected());
                Assert.AreEqual(firstId, confirmedId);

                // 战后模式：显示并启用跳过按钮
                OpeningDraftState postState = draft.StartPostBattleDraft(new[] { firstId });
                view.RenderState(postState);
                Assert.IsTrue(view.IsSkipButtonVisible, "Post-battle mode must show skip button.");
                Assert.IsTrue(view.IsSkipButtonInteractable, "Post-battle mode must enable skip button.");

                bool skipped = false;
                view.SkipRequested += () => skipped = true;
                Assert.IsTrue(view.TriggerSkip());
                Assert.IsTrue(skipped);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void Presenter_OpeningDraftFlow_AndPostBattleDraftFlow_AndRewardNodeLock()
        {
            var host = new GameObject("T61_Presenter_Flow");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                presenter.StartStepChoiceRunWithOpeningDraft(NextNodeChoiceConfig.Default.WithSeed(6111));

                Assert.IsTrue(presenter.IsCharacterDraftActive, "New run with opening draft must start in CharacterDraft.");
                Assert.IsNotNull(presenter.CharacterDraftView);
                Assert.IsTrue(presenter.CharacterDraftView.IsVisible);
                Assert.IsFalse(presenter.TrySkipPostBattleDraft(), "Opening draft must reject skipping.");
                Assert.AreEqual(0, presenter.PlayerRoster.Count);

                // 完成 4 轮开局 3 选 1
                for (int round = 1; round <= 4; round++)
                {
                    OpeningDraftState st = presenter.ActiveCharacterDraftService.State;
                    Assert.AreEqual(round, st.CurrentRound);
                    Assert.AreEqual($"{round}/4", presenter.CharacterDraftView.ProgressBadgeText);
                    Assert.IsTrue(presenter.TrySelectDraftCharacter(st.CurrentCandidates[0].UnitId));
                }

                Assert.IsFalse(presenter.IsCharacterDraftActive);
                Assert.IsFalse(presenter.CharacterDraftView.IsVisible);
                Assert.AreEqual(4, presenter.PlayerRoster.Count);
                Assert.AreEqual(4, presenter.PlayerRoster.Select(u => u.UnitId).Distinct(StringComparer.Ordinal).Count());
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);

                // 进入第 1 层 Battle 节点并模拟胜利后领 Buff -> 弹出战后选角界面（可跳过或招募 1 人）
                MapNodeData battleNode = presenter.RunStepController.CurrentChoices[0];
                Assert.AreEqual(MapNodeType.Battle, battleNode.NodeType);
                Assert.IsTrue(presenter.TrySelectNextNodeChoice(battleNode.NodeId));

                // 直接调用独立奖励页并跳过 Buff，触发战后选角界面
                MethodInfo openRewardMethod = typeof(GameSessionPresenter).GetMethod(
                    "OpenIndependentRewardPage",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(openRewardMethod);
                openRewardMethod.Invoke(presenter, new object[] { MapNodeType.Battle, 1, presenter.RunStepController.TotalLayers, "战斗奖励", battleNode });

                presenter.OnSkipBuffClicked();
                Assert.IsTrue(presenter.IsCharacterDraftActive, "Post-battle settlement must open PostBattle character draft.");
                Assert.AreEqual(CharacterDraftMode.PostBattle, presenter.ActiveCharacterDraftService.State.Mode);
                Assert.IsTrue(presenter.CharacterDraftView.IsVisible);
                Assert.IsTrue(presenter.CharacterDraftView.IsSkipButtonVisible);

                // 选择 1 名战后角色 -> 入队并回到 NextNodeChoice
                string postPickId = presenter.ActiveCharacterDraftService.State.CurrentCandidates[0].UnitId;
                Assert.IsTrue(presenter.TrySelectDraftCharacter(postPickId));
                Assert.IsFalse(presenter.IsCharacterDraftActive);
                Assert.AreEqual(5, presenter.PlayerRoster.Count);
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
