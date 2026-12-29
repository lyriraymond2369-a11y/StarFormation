using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using StarGrid.UI.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T293RoomUiRouterTests
    {
        private static readonly string SampleRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        [TearDown]
        public void TearDown()
        {
            RoomDatabase.ResetDefault();
        }

        private static RoomDatabase LoadSampleDatabase()
        {
            Assert.IsTrue(
                Directory.Exists(SampleRoomsDirectory),
                $"Sample rooms directory not found: {SampleRoomsDirectory}");
            return RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory, "*.json", recursive: true);
        }

        // ==================================================================
        // 1. DialogueTreeNavigator: 线性多段节点逐步 Advance() 至结束
        // ==================================================================

        [Test]
        public void DialogueTreeNavigator_LinearNodes_AdvancesStepByStepUntilFinished()
        {
            var tree = new DialogueTreeDefinition(
                startNodeId: "n1",
                nodes: new[]
                {
                    new DialogueNodeDefinition("n1", "第一段开场白", speakerName: "终端", nextNodeId: "n2"),
                    new DialogueNodeDefinition("n2", "第二段说明", speakerName: "终端", nextNodeId: "n3"),
                    new DialogueNodeDefinition("n3", "第三段结束语", speakerName: "终端", nextNodeId: null)
                });

            var nav = new DialogueTreeNavigator();
            nav.Start(tree);

            Assert.IsTrue(nav.IsStarted);
            Assert.IsFalse(nav.IsFinished);
            Assert.IsFalse(nav.IsAtChoice);
            Assert.AreEqual("n1", nav.CurrentNode.NodeId);
            Assert.AreEqual("第一段开场白", nav.CurrentNode.Text);

            Assert.IsTrue(nav.Advance());
            Assert.AreEqual("n2", nav.CurrentNode.NodeId);
            Assert.IsFalse(nav.IsFinished);

            Assert.IsTrue(nav.Advance());
            Assert.AreEqual("n3", nav.CurrentNode.NodeId);
            Assert.IsTrue(nav.CurrentNode.IsEnd);
            Assert.IsFalse(nav.IsFinished);

            Assert.IsFalse(nav.Advance());
            Assert.IsTrue(nav.IsFinished);
            Assert.IsNull(nav.CurrentNode);

            // 结束后再次 Advance 保持幂等安全返回 false
            Assert.IsFalse(nav.Advance());
        }

        // ==================================================================
        // 2. DialogueTreeNavigator: 分支节点 Choose 返回 Outcomes[] 并校验非法 choiceId
        // ==================================================================

        [Test]
        public void DialogueTreeNavigator_BranchingNode_ChooseReturnsOutcomesAdvancesAndRejectsInvalidChoiceId()
        {
            var tree = new DialogueTreeDefinition(
                startNodeId: "branch",
                nodes: new[]
                {
                    new DialogueNodeDefinition(
                        nodeId: "branch",
                        text: "请选择操作方向。",
                        choices: new[]
                        {
                            new DialogueChoiceNode(
                                choiceId: "opt_buff",
                                label: "吸收星辉",
                                nextNodeId: "end_buff",
                                outcomes: new[]
                                {
                                    new EventOutcomeDefinition(EventOutcomeKind.GrantBuff, "BUFF_TEST", 1),
                                    new EventOutcomeDefinition(EventOutcomeKind.ModifyCurrency, null, 25)
                                }),
                            new DialogueChoiceNode(
                                choiceId: "opt_leave",
                                label: "直接离开",
                                nextNodeId: null,
                                outcomes: Array.Empty<EventOutcomeDefinition>())
                        }),
                    new DialogueNodeDefinition("end_buff", "星辉已注入星阵。", nextNodeId: null)
                });

            var nav = new DialogueTreeNavigator();
            nav.Start(tree);

            Assert.IsTrue(nav.IsAtChoice);
            Assert.Throws<InvalidOperationException>(() => nav.Advance());
            Assert.Throws<ArgumentException>(() => nav.Choose("non_existent_choice"));
            Assert.Throws<ArgumentException>(() => nav.Choose("   "));

            IReadOnlyList<EventOutcomeDefinition> outcomes = nav.Choose("opt_buff");
            Assert.AreEqual(2, outcomes.Count);
            Assert.AreEqual(EventOutcomeKind.GrantBuff, outcomes[0].Kind);
            Assert.AreEqual("BUFF_TEST", outcomes[0].TargetId);
            Assert.AreEqual(EventOutcomeKind.ModifyCurrency, outcomes[1].Kind);
            Assert.AreEqual(25.0, outcomes[1].Value, 1e-6);

            Assert.IsFalse(nav.IsFinished);
            Assert.IsFalse(nav.IsAtChoice);
            Assert.AreEqual("end_buff", nav.CurrentNode.NodeId);
            Assert.IsFalse(nav.Advance());
            Assert.IsTrue(nav.IsFinished);

            // 测试 nextNodeId 为空的分支直接结束对话
            nav.Start(tree);
            IReadOnlyList<EventOutcomeDefinition> leaveOutcomes = nav.Choose("opt_leave");
            Assert.AreEqual(0, leaveOutcomes.Count);
            Assert.IsTrue(nav.IsFinished);
            Assert.IsNull(nav.CurrentNode);
        }

        // ==================================================================
        // 3. DialogueTreeNavigator: FlattenLinearLines() 扁平化无分支对话树
        // ==================================================================

        [Test]
        public void DialogueTreeNavigator_FlattenLinearLines_ReturnsOrderedLinesForLinearTreeAndEmptyForBranching()
        {
            var linearTree = new DialogueTreeDefinition(
                startNodeId: "a",
                nodes: new[]
                {
                    new DialogueNodeDefinition("a", "第一句", nextNodeId: "b"),
                    new DialogueNodeDefinition("b", "第二句", nextNodeId: null)
                });

            var nav = new DialogueTreeNavigator();
            nav.Start(linearTree);
            IReadOnlyList<string> lines = nav.FlattenLinearLines();

            Assert.AreEqual(2, lines.Count);
            Assert.AreEqual("第一句", lines[0]);
            Assert.AreEqual("第二句", lines[1]);

            var branchingTree = new DialogueTreeDefinition(
                startNodeId: "root",
                nodes: new[]
                {
                    new DialogueNodeDefinition(
                        "root",
                        "分支起点",
                        choices: new[] { new DialogueChoiceNode("c1", "选项一", nextNodeId: null) })
                });

            IReadOnlyList<string> branchLines = DialogueTreeNavigator.FlattenLinearLines(branchingTree);
            Assert.AreEqual(0, branchLines.Count);
        }

        // ==================================================================
        // 4. RoomUiRouter: 5 类房间均可 TryStartRoom -> CompleteRoom
        // ==================================================================

        [Test]
        public void RoomUiRouter_AllFiveRoomTypes_TryStartRoomAndCompleteRoomSucceed()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            // Battle (layer 1)
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Battle, 1, 1001, out RoomSession battleSession));
            Assert.AreEqual("ROOM_BTL_S1_哨站巡逻", battleSession.Room.RoomId);
            Assert.AreEqual("bgm_battle_s1", router.ResolveBgmKey(battleSession));
            RoomOutcome battleOutcome = router.CompleteRoom(battleSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, battleOutcome.Status);
            Assert.AreEqual(MapNodeType.Battle, battleOutcome.GrantedRewardTier);

            // Elite (layer 2)
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Elite, 2, 1002, out RoomSession eliteSession));
            Assert.AreEqual("ROOM_ELT_S2_裂隙守卫", eliteSession.Room.RoomId);
            Assert.AreEqual("bgm_battle_elite", router.ResolveBgmKey(eliteSession));
            RoomOutcome eliteOutcome = router.CompleteRoom(eliteSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, eliteOutcome.Status);
            Assert.AreEqual(MapNodeType.Elite, eliteOutcome.GrantedRewardTier);

            // Boss (layer 3)
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Boss, 3, 1003, out RoomSession bossSession));
            Assert.AreEqual("ROOM_BOSS_S3_九重齿轮主脑", bossSession.Room.RoomId);
            Assert.AreEqual("bgm_boss_overmind", router.ResolveBgmKey(bossSession));
            RoomOutcome bossOutcome = router.CompleteRoom(bossSession, RoomPlayerAction.ForCombat(victory: true));
            Assert.AreEqual(RoomOutcomeStatus.Completed, bossOutcome.Status);
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", bossOutcome.BossPhaseProfileId);

            // Event (layer 1)
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 1, 1004, "ROOM_EVT_星海残响", out RoomSession eventSession));
            Assert.AreEqual("ROOM_EVT_星海残响", eventSession.Room.RoomId);
            RoomOutcome eventOutcome = router.CompleteRoom(eventSession, RoomPlayerAction.ForEventChoice("absorb_echo"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, eventOutcome.Status);

            // Reward (layer 2)
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Reward, 2, 1005, out RoomSession rewardSession));
            Assert.AreEqual("ROOM_RWD_星尘补给舱", rewardSession.Room.RoomId);
            RoomOutcome rewardOutcome = router.CompleteRoom(rewardSession, RoomPlayerAction.ForRewardClaim("BUFF_SAMPLE"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, rewardOutcome.Status);
            Assert.AreEqual(3, rewardOutcome.BuffChoiceCount);
        }

        // ==================================================================
        // 5. RoomUiRouter: 无匹配节点类型或层数越界时安全返回 false
        // ==================================================================

        [Test]
        public void RoomUiRouter_MissingNodeTypeOrLayerOutOfRange_ReturnsFalseSafely()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            // Boss 仅在 layer 3 配置，layer 1 无匹配房间
            Assert.IsFalse(router.TryStartRoom(MapNodeType.Boss, 1, 42, out RoomSession bossLayer1));
            Assert.IsNull(bossLayer1);

            // Shop / Rest 未注册处理器，安全返回 false 不抛异常
            Assert.IsFalse(router.TryStartRoom(MapNodeType.Shop, 1, 42, out RoomSession shopSession));
            Assert.IsNull(shopSession);
            Assert.IsFalse(router.TryStartRoom(MapNodeType.Rest, 1, 42, out RoomSession restSession));
            Assert.IsNull(restSession);

            // 空数据库时所有类型安全返回 false
            var emptyRouter = new RoomUiRouter(RoomDatabase.Empty, RoomRegistry.CreateDefault());
            Assert.IsFalse(emptyRouter.TryStartRoom(MapNodeType.Battle, 1, 42, out RoomSession emptyBattle));
            Assert.IsNull(emptyBattle);

            // 非法层数 <= 0 安全返回 false
            Assert.IsFalse(router.TryStartRoom(MapNodeType.Battle, 0, 42, out RoomSession invalidLayer));
            Assert.IsNull(invalidLayer);
        }

        // ==================================================================
        // 6. RoomUiRouter: ResolveIntroDialogue 优先对话树起始节点，缺失回退 IntroDialogue
        // ==================================================================

        [Test]
        public void RoomUiRouter_ResolveIntroDialogue_PrefersDialogueTreeStartNodeAndFallsBackToIntroDialogue()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            // ROOM_EVT_星海残响 同时拥有 dialogueTree 与 introDialogue -> 优先取 dialogueTree 起始节点文本
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 1, 77, "ROOM_EVT_星海残响", out RoomSession eventSession));
            string eventIntro = router.ResolveIntroDialogue(eventSession);
            Assert.IsTrue(eventIntro.Contains("破碎观测台中央的古代信标"), $"Unexpected event intro: {eventIntro}");

            // ROOM_BTL_S1_哨站巡逻 无 dialogueTree -> 回退 room.IntroDialogue
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Battle, 1, 77, out RoomSession battleSession));
            string battleIntro = router.ResolveIntroDialogue(battleSession);
            Assert.AreEqual(battleSession.Room.IntroDialogue, battleIntro);
            Assert.IsFalse(string.IsNullOrWhiteSpace(battleIntro));
        }

        // ==================================================================
        // 7. EventRoomUiAdapter: ROOM_EVT_星海残响 跑通开场 -> 分支 -> 产出与重定向
        // ==================================================================

        [Test]
        public void EventRoomUiAdapter_SampleStarSeaEcho_DrivesDialogueTreeChoicesOutcomesAndRedirect()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            // 分支 1：absorb_echo（无重定向）
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 1, 501, "ROOM_EVT_星海残响", out RoomSession session1));
            var adapter1 = new EventRoomUiAdapter(session1, router);
            Assert.IsTrue(adapter1.UsesDialogueTree);
            Assert.IsTrue(adapter1.IsWaitingForChoice);
            Assert.AreEqual("星海残响", adapter1.RoomTitle);
            Assert.AreEqual("星海观测信标", adapter1.CurrentSpeakerName);
            Assert.AreEqual(2, adapter1.GetCurrentChoices().Count);
            Assert.AreEqual(2, adapter1.GetCurrentOptionLabels().Count);

            EventRoomResolution res1 = adapter1.SelectChoice(0);
            Assert.AreEqual("absorb_echo", res1.ChoiceId);
            Assert.IsFalse(res1.HasRedirect);
            Assert.AreEqual(3, res1.Outcomes.Count);
            Assert.GreaterOrEqual(res1.ResultLines.Count, 1);
            Assert.IsTrue(res1.ResultLines[0].Contains("信标外壳在共鸣中剥落"));
            Assert.IsFalse(string.IsNullOrWhiteSpace(res1.RewardBanner));
            Assert.IsTrue(adapter1.IsCompleted);

            // 分支 2：trace_rift_signal（含 RedirectToRoom -> ROOM_ELT_S2_裂隙守卫）
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 502, "ROOM_EVT_星海残响", out RoomSession session2));
            var adapter2 = new EventRoomUiAdapter(session2, router);
            EventRoomResolution res2 = adapter2.SelectChoiceById("trace_rift_signal");
            Assert.AreEqual("trace_rift_signal", res2.ChoiceId);
            Assert.IsTrue(res2.HasRedirect);
            Assert.AreEqual("ROOM_ELT_S2_裂隙守卫", res2.RedirectTargetRoomId);
            Assert.AreEqual(RoomOutcomeStatus.Redirected, res2.RoomOutcome.Status);
            Assert.GreaterOrEqual(res2.ResultLines.Count, 1);
            Assert.IsTrue(res2.ResultLines[0].Contains("裂隙守卫"));
        }

        // ==================================================================
        // 8. EventRoomUiAdapter: 无 dialogueTree 传统事件房间无缝兼容
        // ==================================================================

        [Test]
        public void EventRoomUiAdapter_LegacyEventWithoutDialogueTree_ResolvesChoicesAndResultTexts()
        {
            var legacyRoom = new RoomDefinition(
                roomId: "ROOM_EVT_LEGACY_SAMPLE",
                displayName: "旧式星标",
                nodeType: MapNodeType.Event,
                layerMin: 1,
                layerMax: 3,
                weight: 100,
                eventPayload: new EventRoomPayload(
                    bodyText: "一座没有对话树的传统事件节点。",
                    choices: new[]
                    {
                        new EventChoiceDefinition(
                            choiceId: "collect",
                            label: "收集星尘",
                            resultTexts: new[] { "第一段传统结果。", "第二段传统结果。" },
                            outcomes: new[] { new EventOutcomeDefinition(EventOutcomeKind.ModifyCurrency, null, 40) })
                    }));

            var router = new RoomUiRouter(new RoomDatabase(new[] { legacyRoom }), RoomRegistry.CreateDefault());
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 1, 99, out RoomSession session));

            var adapter = new EventRoomUiAdapter(session, router);
            Assert.IsFalse(adapter.UsesDialogueTree);
            Assert.IsTrue(adapter.IsWaitingForChoice);
            Assert.AreEqual("一座没有对话树的传统事件节点。", adapter.CurrentBodyText);

            EventRoomResolution resolution = adapter.SelectChoice(0);
            Assert.AreEqual("collect", resolution.ChoiceId);
            Assert.AreEqual(2, resolution.ResultLines.Count);
            Assert.AreEqual("第一段传统结果。", resolution.ResultLines[0]);
            Assert.AreEqual("第二段传统结果。", resolution.ResultLines[1]);
            Assert.IsFalse(resolution.HasRedirect);
            Assert.IsTrue(adapter.IsCompleted);
        }

        // ==================================================================
        // 9. RewardRoomUiAdapter: ROOM_RWD_星尘补给舱 提取对话、ClaimReward 与 SkipReward
        // ==================================================================

        [Test]
        public void RewardRoomUiAdapter_SampleStardustCache_ExtractsIntroDialogueClaimsAndSkips()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            // 领取路径
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Reward, 1, 2026, "ROOM_RWD_星尘补给舱", out RoomSession claimSession));
            var claimAdapter = new RewardRoomUiAdapter(claimSession, router);
            Assert.IsTrue(claimAdapter.HasDialogueTree);
            Assert.AreEqual(3, claimAdapter.BuffChoiceCount);
            Assert.AreEqual(0.35, claimAdapter.RelicChance, 1e-6);
            Assert.IsTrue(claimAdapter.AllowSkip);
            Assert.GreaterOrEqual(claimAdapter.RolledCurrency, 25);
            Assert.LessOrEqual(claimAdapter.RolledCurrency, 45);

            IReadOnlyList<string> introLines = claimAdapter.ExtractIntroDialogueLines();
            Assert.AreEqual(2, introLines.Count);
            Assert.IsTrue(introLines[0].Contains("身份核验通过"));
            Assert.IsTrue(introLines[1].Contains("三枚封装完好的模组"));

            RoomOutcome claimOutcome = claimAdapter.ClaimReward("BUFF_ATK_UP");
            Assert.AreEqual(RoomOutcomeStatus.Completed, claimOutcome.Status);
            Assert.AreEqual(claimAdapter.RolledCurrency, claimOutcome.GrantedCurrency);
            Assert.AreEqual(3, claimOutcome.BuffChoiceCount);
            Assert.AreEqual("BUFF_ATK_UP", claimOutcome.SelectedRewardId);
            Assert.IsTrue(claimAdapter.IsCompleted);

            // 跳过路径
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Reward, 2, 2027, "ROOM_RWD_星尘补给舱", out RoomSession skipSession));
            var skipAdapter = new RewardRoomUiAdapter(skipSession, router);
            RoomOutcome skipOutcome = skipAdapter.SkipReward();
            Assert.AreEqual(RoomOutcomeStatus.Skipped, skipOutcome.Status);
            Assert.AreEqual(0, skipOutcome.GrantedCurrency);
            Assert.IsTrue(skipOutcome.AllowSkip);
            Assert.IsTrue(skipAdapter.IsCompleted);
        }

        // ==================================================================
        // 10. CombatRoomUiAdapter: ROOM_BOSS_S3_九重齿轮主脑 提取 enemySlots/bossProfile/rules
        // ==================================================================

        [Test]
        public void CombatRoomUiAdapter_SampleNineGearOvermind_ExtractsEnemySlotsBossProfileAndRules()
        {
            RoomDatabase db = LoadSampleDatabase();
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Boss, 3, 3030, "ROOM_BOSS_S3_九重齿轮主脑", out RoomSession bossSession));
            var combatAdapter = new CombatRoomUiAdapter(bossSession, router);

            Assert.AreEqual("ROOM_BOSS_S3_九重齿轮主脑", combatAdapter.RoomId);
            Assert.AreEqual(MapNodeType.Boss, combatAdapter.NodeType);
            Assert.AreEqual(MapNodeType.Boss, combatAdapter.RewardTier);
            Assert.IsTrue(combatAdapter.IsBossEncounter);
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", combatAdapter.BossPhaseProfileId);
            Assert.AreEqual("bgm_boss_overmind", combatAdapter.BgmKey);

            Assert.AreEqual(4, combatAdapter.EnemySlots.Count);
            Assert.AreEqual(0, combatAdapter.EnemySlots[0].SlotIndex);
            Assert.AreEqual("S3_破碎的齿轮", combatAdapter.EnemySlots[0].EnemyUnitId);
            Assert.AreEqual(1, combatAdapter.EnemySlots[1].SlotIndex);
            Assert.AreEqual("S3_生锈的齿轮", combatAdapter.EnemySlots[1].EnemyUnitId);
            Assert.AreEqual(2, combatAdapter.EnemySlots[2].SlotIndex);
            Assert.AreEqual("S3_完整的齿轮", combatAdapter.EnemySlots[2].EnemyUnitId);
            Assert.AreEqual(4, combatAdapter.EnemySlots[3].SlotIndex);
            Assert.AreEqual("BOSS_九重齿轮主脑", combatAdapter.EnemySlots[3].EnemyUnitId);

            Assert.AreEqual(4, combatAdapter.Rules.Count);
            Assert.AreEqual("RULE_OVERMIND_OPENING_FORTIFY", combatAdapter.Rules[0].RuleId);
            Assert.AreEqual(RoomRuleEffectKind.GrantKeywords, combatAdapter.Rules[0].EffectKind);
            Assert.IsTrue(combatAdapter.Rules[0].IsEnabled);

            RoomOutcome outcome = combatAdapter.CompleteCombat(victory: true);
            Assert.AreEqual(RoomOutcomeStatus.Completed, outcome.Status);
            Assert.IsTrue(combatAdapter.IsCompleted);
        }

        // ==================================================================
        // 11. GameSessionPresenter: 空 RoomDatabase 安全回退且无场景激活也不 NRE
        // ==================================================================

        [Test]
        public void GameSessionPresenter_EmptyRoomDatabase_FallsBackSafelyWithoutNreInHeadlessHost()
        {
            var host = new GameObject("T293_HeadlessPresenter_Fallback");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                presenter.SetRoomUiRouter(new RoomUiRouter(RoomDatabase.Empty, RoomRegistry.CreateDefault()));

                Assert.IsNotNull(presenter.RoomUiRouter);
                Assert.IsNull(presenter.ActiveRoomSession);
                Assert.IsEmpty(presenter.ActiveCombatRoomRules);
                Assert.IsNull(presenter.ActiveBossPhaseProfileId);

                Assert.DoesNotThrow(() => presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(777)));
                IReadOnlyList<MapNodeData> layer1Choices = presenter.RunStepController.CurrentChoices;
                Assert.AreEqual(1, layer1Choices.Count);

                // 进入第 1 层战斗节点：空数据库时 TryStartRoom 返回 false，无痛回退旧逻辑且不 NRE
                Assert.IsTrue(presenter.TrySelectNextNodeChoice(layer1Choices[0].NodeId));
                Assert.IsNull(presenter.ActiveRoomSession);
                Assert.IsNull(presenter.ActiveCombatRoomAdapter);
                Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ==================================================================
        // 12. GameSessionPresenter: 注入样本库后第 1 层战斗房间接入与结算出清
        // ==================================================================

        [Test]
        public void GameSessionPresenter_InjectedSampleRouter_StartsAndCompletesCombatRoomSession()
        {
            RoomDatabase db = LoadSampleDatabase();
            var host = new GameObject("T293_HeadlessPresenter_SampleDb");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                presenter.SetRoomUiRouter(new RoomUiRouter(db, RoomRegistry.CreateDefault()));

                presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(888));
                MapNodeData layer1Node = presenter.RunStepController.CurrentChoices[0];
                Assert.AreEqual(MapNodeType.Battle, layer1Node.NodeType);

                Assert.IsTrue(presenter.TrySelectNextNodeChoice(layer1Node.NodeId));
                Assert.IsNotNull(presenter.ActiveRoomSession);
                Assert.AreEqual("ROOM_BTL_S1_哨站巡逻", presenter.ActiveRoomSession.Room.RoomId);
                Assert.AreEqual("bgm_battle_s1", presenter.ActiveRoomBgmKey);
                Assert.IsNotNull(presenter.ActiveCombatRoomAdapter);
                Assert.AreEqual(3, presenter.ActiveCombatRoomAdapter.EnemySlots.Count);

                RoomSession capturedSession = presenter.ActiveRoomSession;
                Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
                Assert.IsTrue(capturedSession.IsCompleted);
                Assert.IsNull(presenter.ActiveRoomSession);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
