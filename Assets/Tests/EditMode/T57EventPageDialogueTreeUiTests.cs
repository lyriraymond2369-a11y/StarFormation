using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using StarGrid.UI.Rooms;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T57 纯 dialogueTree 事件在 EventPageView / DialogueBoxView 的推进与分支渲染 EditMode 验收测试：
    /// 1) 校验磁盘全部 24 份房间 JSON 与 16 份 Event JSON（含 ROOM_EVT_退役炮台残骸）无错零告警导入，
    ///    且每一份 Event 房间经 EventRoomUiAdapter 推进后均可稳定抵达分支节点并产出可见 choices[]；
    /// 2) 未挂载 DialogueBoxView 时，进入 ROOM_EVT_退役炮台残骸 在 EventPageView 右侧渲染“继续 &gt;”按钮，
    ///    逐步推进 n_01 -&gt; n_02 -&gt; n_03 -&gt; n_04 同步刷新说话人/正文，抵达 n_04 后展开 3 条分支按钮，
    ///    选择分支后经 EventOutcomeExecutor.TryExecuteChoice 结算遗物/星尘并播放后续节点直至 LEAVE &gt; 离开；
    /// 3) 已挂载 DialogueBoxView 时，联动播放开场对话并在结束/跳过后自动同步至分支节点渲染 3 条分支，
    ///    选后同步播放后续节点并正确结算离开；
    /// 4) 带条件门控与多段选后结果的纯 dialogueTree 事件（ROOM_EVT_无声测距桩）：未满足条件分支被拦截零副作用，
    ///    满足条件分支结算后逐句推进后续节点（继续 &gt; -&gt; LEAVE &gt;）；
    /// 5) 全程零 U+25B6 禁用符号。
    /// </summary>
    [TestFixture]
    public sealed class T57EventPageDialogueTreeUiTests
    {
        private const char ForbiddenTriangle = '\u25B6';

        private static readonly string RoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        private static readonly string EventRoomsDirectory =
            Path.Combine(RoomsDirectory, "Event");

        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            RoomDatabase.ResetDefault();
            CharacterDatabase.ResetDefault();
            RelicCatalog.ResetDefault();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        private GameObject TrackObject(GameObject go)
        {
            if (go != null)
            {
                _createdObjects.Add(go);
            }

            return go;
        }

        private static int GetCurrency(GameSessionPresenter presenter)
        {
            FieldInfo field = typeof(GameSessionPresenter).GetField(
                "_shopPlaceholderCurrency",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Missing _shopPlaceholderCurrency.");
            return (int)field.GetValue(presenter);
        }

        private static void SetCurrency(GameSessionPresenter presenter, int value)
        {
            FieldInfo field = typeof(GameSessionPresenter).GetField(
                "_shopPlaceholderCurrency",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Missing _shopPlaceholderCurrency.");
            field.SetValue(presenter, value);
        }

        private GameSessionPresenter CreateSingleEventNodeMapPresenter(
            RoomDefinition targetEventRoom,
            bool attachDialogueBox,
            out NodeMapPageView mapView,
            out DialogueBoxView dialogueBox)
        {
            RoomDatabase fullDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            RoomDefinition battleRoom = fullDb.GetRoom("ROOM_BTL_S1_哨站巡逻");
            RoomDefinition bossRoom = fullDb.GetRoom("ROOM_BOSS_S3_九重齿轮主脑");

            var scopedDb = new RoomDatabase(new[] { battleRoom, targetEventRoom, bossRoom });
            var router = new RoomUiRouter(scopedDb, RoomRegistry.CreateDefault());

            GameObject canvasGo = TrackObject(new GameObject($"T57_Canvas_{targetEventRoom.RoomId}", typeof(RectTransform), typeof(Canvas)));
            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            GameObject presenterGo = new GameObject("Presenter", typeof(RectTransform));
            presenterGo.transform.SetParent(canvasGo.transform, false);
            GameSessionPresenter presenter = presenterGo.AddComponent<GameSessionPresenter>();
            presenter.SetRoomUiRouter(router);

            GameObject mapGo = new GameObject("NodeMapPage", typeof(RectTransform));
            mapGo.transform.SetParent(canvasGo.transform, false);
            mapView = mapGo.AddComponent<NodeMapPageView>();
            presenter.SetNodeMapPageView(mapView);

            dialogueBox = null;
            if (attachDialogueBox)
            {
                GameObject dlgGo = new GameObject("DialogueBoxOverlay", typeof(RectTransform));
                dlgGo.transform.SetParent(canvasGo.transform, false);
                dialogueBox = dlgGo.AddComponent<DialogueBoxView>();
                dialogueBox.InitializeIfNeeded();
                presenter.SetDialogueBoxView(dialogueBox);
            }

            var config = new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: 5701,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: 100,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);

            presenter.StartNodeMapRun(config);

            // 通关第 0 层战斗节点使第 1 层 Event 节点进入 Available
            Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
            if (dialogueBox != null && dialogueBox.IsPlaying)
            {
                dialogueBox.Skip();
            }

            MethodInfo completeCombat = typeof(GameSessionPresenter).GetMethod(
                "CompleteActiveCombatNodeAndReturnToMap",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(completeCombat, "Missing CompleteActiveCombatNodeAndReturnToMap.");
            completeCombat.Invoke(presenter, null);
            Assert.IsTrue(mapView.IsVisible);

            return presenter;
        }

        // ==================================================================
        // 1. 全量 24 份房间 JSON + 全部 Event 房间可推进至分支选项并渲染可见按钮
        // ==================================================================

        [Test]
        public void T57_01_All24DiskRoomsAndAllEventDialogueTrees_LoadAdvanceAndRenderChoices()
        {
            Assert.IsTrue(Directory.Exists(RoomsDirectory), $"Missing Rooms directory: {RoomsDirectory}");
            Assert.IsTrue(Directory.Exists(EventRoomsDirectory), $"Missing Event directory: {EventRoomsDirectory}");

            RoomDatabase allRoomsDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            Assert.GreaterOrEqual(allRoomsDb.Count, 24, "Expected at least 24 room JSON files under Resources/Data/Rooms.");
            Assert.IsTrue(allRoomsDb.Contains("ROOM_EVT_退役炮台残骸"), "Expected ROOM_EVT_退役炮台残骸 to be loaded.");

            EventRoomBatchImportResult batch = RoomDatabaseJsonLoader.ImportEventRoomsFromDirectory(
                EventRoomsDirectory,
                searchPattern: "*.json",
                recursive: false,
                relicCatalog: RelicCatalog.Default);

            Assert.IsTrue(batch.AllPassed, batch.FormatSummary());
            Assert.AreEqual(0, batch.FailedCount);
            Assert.AreEqual(0, batch.Warnings.Count, batch.FormatSummary());
            Assert.GreaterOrEqual(batch.PassedCount, 16, "Expected all 16 Event room JSONs to import cleanly.");

            GameObject viewHost = TrackObject(new GameObject("T57_AllEvents_ViewHost", typeof(RectTransform)));
            EventPageView pageView = viewHost.AddComponent<EventPageView>();
            pageView.InitializeIfNeeded();

            var router = new RoomUiRouter(batch.Database, RoomRegistry.CreateDefault());
            foreach (RoomDefinition eventRoom in batch.Database.AllRooms)
            {
                Assert.AreEqual(MapNodeType.Event, eventRoom.NodeType);
                int layer = Math.Max(1, eventRoom.LayerMin);
                Assert.IsTrue(
                    router.TryStartRoom(MapNodeType.Event, layer, 5700, eventRoom.RoomId, out RoomSession session),
                    $"Failed to start event room '{eventRoom.RoomId}' at layer {layer}.");

                var adapter = new EventRoomUiAdapter(session, router, NarrativeEvaluationContext.Empty);
                Assert.IsFalse(string.IsNullOrWhiteSpace(adapter.CurrentBodyText), $"Empty intro body in '{eventRoom.RoomId}'.");

                int safetySteps = 0;
                while (!adapter.IsWaitingForChoice && adapter.CanAdvanceDialogue && safetySteps < 20)
                {
                    pageView.RenderDialogueStep(
                        layer,
                        6,
                        null,
                        adapter.RoomTitle,
                        adapter.CurrentSpeakerName,
                        adapter.CurrentBodyText,
                        adapter.FormatDialogueProgressTag());
                    Assert.IsTrue(pageView.IsDialogueAdvanceMode);
                    Assert.IsNotNull(pageView.DialogueAdvanceButton);
                    Assert.IsTrue(pageView.DialogueAdvanceButton.interactable);
                    Assert.IsFalse(pageView.DialogueAdvanceButtonText.IndexOf(ForbiddenTriangle) >= 0);

                    Assert.IsTrue(adapter.AdvanceDialogue(), $"Expected AdvanceDialogue() to move forward in '{eventRoom.RoomId}'.");
                    safetySteps++;
                }

                Assert.IsTrue(
                    adapter.IsWaitingForChoice,
                    $"Event room '{eventRoom.RoomId}' failed to reach a choice node after {safetySteps} advances.");

                IReadOnlyList<EventChoiceViewItem> choices = adapter.GetCurrentChoices();
                Assert.GreaterOrEqual(
                    choices.Count,
                    2,
                    $"Event room '{eventRoom.RoomId}' should expose at least 2 visible choices at its branch node.");

                pageView.RenderEventChoices(
                    layer,
                    6,
                    null,
                    adapter.RoomTitle,
                    adapter.CurrentBodyText,
                    choices,
                    adapter.CurrentSpeakerName);

                Assert.IsFalse(pageView.IsDialogueAdvanceMode);
                Assert.AreEqual(
                    choices.Count,
                    pageView.OptionButtonCount,
                    $"EventPageView did not render all branch buttons for '{eventRoom.RoomId}'.");
            }
        }

        // ==================================================================
        // 2. 退役炮台残骸（无 DialogueBoxView）：EventPageView 右侧“继续 >”逐步推进至 3 分支并结算
        // ==================================================================

        [Test]
        public void T57_02_RetiredTurretWreckage_WithoutDialogueBox_AdvancesInEventPageViewThenResolvesChoice()
        {
            RoomDatabase fullDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            RoomDefinition turretRoom = fullDb.GetRoom("ROOM_EVT_退役炮台残骸");

            GameSessionPresenter presenter = CreateSingleEventNodeMapPresenter(
                turretRoom,
                attachDialogueBox: false,
                out NodeMapPageView mapView,
                out _);

            // 进入“退役炮台残骸”
            Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
            Assert.AreEqual(SessionPageType.Event, presenter.ActivePage);
            Assert.IsNotNull(presenter.EventPage);
            Assert.IsTrue(presenter.EventPage.IsVisible);
            Assert.IsNotNull(presenter.ActiveEventRoomAdapter);
            Assert.AreEqual("ROOM_EVT_退役炮台残骸", presenter.ActiveEventRoomAdapter.RoomId);

            EventPageView page = presenter.EventPage;

            // n_01：星盘观测记录 + 右侧“继续 >”推进按钮（不再空白！）
            Assert.AreEqual("退役炮台残骸", page.EventTitleText);
            StringAssert.Contains("星盘观测记录", page.EventSpeakerText);
            StringAssert.Contains("近防炮台", page.EventBodyText);
            Assert.IsTrue(page.IsDialogueAdvanceMode);
            Assert.IsNotNull(page.DialogueAdvanceButton);
            Assert.IsTrue(page.DialogueAdvanceButton.interactable);
            Assert.AreEqual("继续 >", page.DialogueAdvanceButtonText);
            Assert.AreEqual(0, page.OptionButtonCount);
            Assert.AreEqual("LEAVE >", page.ContinueButtonText);

            // 推进 1 次 -> n_02（炮台辅助核心）
            page.DialogueAdvanceButton.onClick.Invoke();
            Assert.AreEqual("n_02", presenter.ActiveEventRoomAdapter.CurrentNodeId);
            StringAssert.Contains("炮台辅助核心", page.EventSpeakerText);
            StringAssert.Contains("射界", page.EventBodyText);
            Assert.IsTrue(page.IsDialogueAdvanceMode);
            Assert.AreEqual(0, page.OptionButtonCount);

            // 推进 2 次 -> n_03（执棋人）
            page.DialogueAdvanceButton.onClick.Invoke();
            Assert.AreEqual("n_03", presenter.ActiveEventRoomAdapter.CurrentNodeId);
            StringAssert.Contains("执棋人", page.EventSpeakerText);
            StringAssert.Contains("什么都没有", page.EventBodyText);
            Assert.IsTrue(page.IsDialogueAdvanceMode);

            // 推进 3 次 -> n_04（分支节点，右侧渲染 3 条可点击选项按钮）
            page.DialogueAdvanceButton.onClick.Invoke();
            Assert.AreEqual("n_04", presenter.ActiveEventRoomAdapter.CurrentNodeId);
            Assert.IsTrue(presenter.ActiveEventRoomAdapter.IsWaitingForChoice);
            StringAssert.Contains("炮台辅助核心", page.EventSpeakerText);
            StringAssert.Contains("任务结束了", page.EventBodyText);
            Assert.IsFalse(page.IsDialogueAdvanceMode);
            Assert.IsNull(page.DialogueAdvanceButton);
            Assert.AreEqual(3, page.OptionButtonCount, "Expected 3 choice buttons on n_04 of ROOM_EVT_退役炮台残骸.");

            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(page.TryGetOptionButton(i, out Button optBtn));
                Assert.IsTrue(optBtn.interactable, $"Option {i} should be interactable.");
            }

            // 点击选项 0（take_focus：拆下机械准星 -> 获得 relic_focus_shard，播放 n_a）
            Assert.IsFalse(presenter.OwnedRelics.Any(r => r.RelicId == "relic_focus_shard"));
            Assert.IsTrue(page.TryGetOptionButton(0, out Button takeFocusBtn));
            takeFocusBtn.onClick.Invoke();

            Assert.IsTrue(
                presenter.OwnedRelics.Any(r => r.RelicId == "relic_focus_shard"),
                "Selecting take_focus should execute EventOutcomeExecutor.TryExecuteChoice and grant relic_focus_shard.");
            Assert.IsTrue(presenter.ActiveEventRoomAdapter.IsCompleted);
            Assert.IsTrue(presenter.ActiveRoomSession.IsCompleted);
            Assert.IsTrue(page.IsShowingOutcomeSequence);
            StringAssert.Contains("缺了一角的镜片", page.EventBodyText);
            StringAssert.Contains("星盘观测记录", page.EventSpeakerText);
            Assert.IsTrue(page.IsOutcomeRewardBannerVisible);
            StringAssert.Contains("碎光准星", page.OutcomeRewardBannerText);
            Assert.IsFalse(page.HasMoreOutcomeLines);
            Assert.AreEqual("LEAVE >", page.ContinueButtonText);

            // 选项全部禁用后点击 LEAVE > 完成节点并回到大地图
            Assert.IsFalse(takeFocusBtn.interactable);
            page.ContinueButton.onClick.Invoke();
            Assert.IsNull(presenter.ActiveMapNode);
            Assert.IsTrue(mapView.IsVisible);
            Assert.AreEqual(MapNodeState.Cleared, presenter.RunMapController.GetNodeState("L1_N0"));
        }

        // ==================================================================
        // 3. 退役炮台残骸（已挂载 DialogueBoxView）：联动开场播放 -> 自动展开分支 -> 选后播放与离开
        // ==================================================================

        [Test]
        public void T57_03_RetiredTurretWreckage_WithDialogueBox_SyncsToBranchChoicesAndPlaysPostChoice()
        {
            RoomDatabase fullDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            RoomDefinition turretRoom = fullDb.GetRoom("ROOM_EVT_退役炮台残骸");

            GameSessionPresenter presenter = CreateSingleEventNodeMapPresenter(
                turretRoom,
                attachDialogueBox: true,
                out NodeMapPageView mapView,
                out DialogueBoxView dialogueBox);

            int currencyBefore = GetCurrency(presenter);

            // 进入事件房间：DialogueBoxView 弹出并加载 n_01..n_04 对话序列
            Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
            Assert.AreEqual(SessionPageType.Event, presenter.ActivePage);
            Assert.IsTrue(dialogueBox.IsVisible);
            Assert.IsTrue(dialogueBox.IsPlaying);
            Assert.GreaterOrEqual(dialogueBox.TotalLineCount, 4);

            // 播放/跳过开场对话后，EventPageView 自动同步至 n_04 并显示全部 3 条分支选项
            dialogueBox.Skip();
            Assert.IsFalse(dialogueBox.IsVisible);

            EventPageView page = presenter.EventPage;
            Assert.AreEqual("n_04", presenter.ActiveEventRoomAdapter.CurrentNodeId);
            Assert.IsTrue(presenter.ActiveEventRoomAdapter.IsWaitingForChoice);
            Assert.IsFalse(page.IsDialogueAdvanceMode);
            Assert.AreEqual(3, page.OptionButtonCount);
            StringAssert.Contains("任务结束了", page.EventBodyText);

            // 选择选项 2（salvage_dust：+35 星尘，进入 n_c）
            Assert.IsTrue(page.TryGetOptionButton(2, out Button salvageBtn));
            salvageBtn.onClick.Invoke();

            Assert.AreEqual(currencyBefore + 35, GetCurrency(presenter));
            Assert.IsTrue(dialogueBox.IsVisible, "Post-choice dialogue node n_c should play in DialogueBoxView when wired.");
            StringAssert.Contains("炮台的指示灯", dialogueBox.CurrentFullText);

            dialogueBox.Skip();
            Assert.IsFalse(dialogueBox.IsVisible);
            StringAssert.Contains("炮台的指示灯", page.EventBodyText);
            Assert.IsTrue(page.IsOutcomeRewardBannerVisible);
            StringAssert.Contains("+35", page.OutcomeRewardBannerText);
            Assert.AreEqual("LEAVE >", page.ContinueButtonText);

            page.ContinueButton.onClick.Invoke();
            Assert.IsNull(presenter.ActiveMapNode);
            Assert.IsTrue(mapView.IsVisible);
        }

        // ==================================================================
        // 4. 条件校验门控 + 多段选后对话（ROOM_EVT_无声测距桩）：未解锁拒绝零副作用，解锁后逐句推进至 LEAVE >
        // ==================================================================

        [Test]
        public void T57_04_SilentRangePylon_ConditionGateViaTryExecuteChoice_AndMultiLinePostChoiceAdvance()
        {
            RoomDatabase fullDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            RoomDefinition pylonRoom = fullDb.GetRoom("ROOM_EVT_无声测距桩");

            GameSessionPresenter presenter = CreateSingleEventNodeMapPresenter(
                pylonRoom,
                attachDialogueBox: false,
                out NodeMapPageView mapView,
                out _);

            // 强制压低星尘至 10，使 currency_at_least:25 分支（索引 2）处于锁定态
            SetCurrency(presenter, 10);

            Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
            EventPageView page = presenter.EventPage;
            Assert.IsFalse(page.IsDialogueAdvanceMode);
            Assert.AreEqual(4, page.OptionButtonCount);

            // 索引 2（choice_exchange_baffle：需要 25 星尘）应灰显锁定；即便直接触发回调也被 TryExecuteChoice 拒绝且零副作用
            Assert.IsTrue(page.TryGetOptionButton(2, out Button lockedBaffleBtn));
            Assert.IsFalse(lockedBaffleBtn.interactable, "currency_at_least:25 branch should be locked when currency is 10.");

            MethodInfo handleOption = typeof(GameSessionPresenter).GetMethod(
                "HandleEventOptionSelected",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(handleOption);
            handleOption.Invoke(presenter, new object[] { 2 });

            Assert.AreEqual(10, GetCurrency(presenter), "Rejected conditional choice must not mutate currency.");
            Assert.IsFalse(presenter.OwnedRelics.Any(r => r.RelicId == "relic_baffle_sheet"));
            Assert.IsFalse(presenter.ActiveEventRoomAdapter.IsCompleted);
            StringAssert.Contains("未解锁", page.EventBodyText);

            // 选择索引 3（choice_salvage_plate：获得 relic_alloy_plate + 10 星尘，选后 2 段节点 pylon_res_plate -> pylon_epilogue）
            Assert.IsTrue(page.TryGetOptionButton(3, out Button salvagePlateBtn));
            Assert.IsTrue(salvagePlateBtn.interactable);
            salvagePlateBtn.onClick.Invoke();

            Assert.AreEqual(20, GetCurrency(presenter));
            Assert.IsTrue(presenter.OwnedRelics.Any(r => r.RelicId == "relic_alloy_plate"));
            Assert.IsTrue(page.IsShowingOutcomeSequence);
            Assert.IsTrue(page.HasMoreOutcomeLines, "Two post-choice nodes should expose a second line.");
            StringAssert.Contains("星舰蒙皮片", page.EventBodyText);
            Assert.AreEqual("继续 >", page.ContinueButtonText);

            // 点击右下“继续 >”推进到第 2 段尾声，按钮切为“LEAVE >”
            page.ContinueButton.onClick.Invoke();
            Assert.IsFalse(page.HasMoreOutcomeLines);
            StringAssert.Contains("最后一点残辉", page.EventBodyText);
            Assert.AreEqual("LEAVE >", page.ContinueButtonText);
            Assert.IsNotNull(presenter.ActiveMapNode, "Advancing post-choice text must not exit prematurely.");

            // 再次点击“LEAVE >”完成节点回到大地图
            page.ContinueButton.onClick.Invoke();
            Assert.IsNull(presenter.ActiveMapNode);
            Assert.IsTrue(mapView.IsVisible);
        }

        // ==================================================================
        // 5. 全链路文本与按钮文案零 U+25B6 禁用符号硬约束
        // ==================================================================

        [Test]
        public void T57_05_UiAndAdapterLabels_ContainZeroForbiddenTriangleCharacters()
        {
            RoomDatabase fullDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            RoomDefinition turretRoom = fullDb.GetRoom("ROOM_EVT_退役炮台残骸");

            var router = new RoomUiRouter(new RoomDatabase(new[] { turretRoom }), RoomRegistry.CreateDefault());
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 1, 5705, "ROOM_EVT_退役炮台残骸", out RoomSession session));

            var adapter = new EventRoomUiAdapter(session, router, NarrativeEvaluationContext.Empty);
            string progressTag = adapter.FormatDialogueProgressTag();
            Assert.IsFalse(progressTag.IndexOf(ForbiddenTriangle) >= 0);

            int movedSteps = adapter.AdvanceToChoiceOrEndNode();
            Assert.AreEqual(3, movedSteps);
            Assert.IsTrue(adapter.IsWaitingForChoice);

            IReadOnlyList<string> labels = adapter.GetCurrentOptionLabels();
            Assert.AreEqual(3, labels.Count);
            for (int i = 0; i < labels.Count; i++)
            {
                Assert.IsFalse(labels[i].IndexOf(ForbiddenTriangle) >= 0, $"Option label contains U+25B6: {labels[i]}");
            }

            EventRoomResolution res = adapter.SelectChoice(0);
            Assert.IsFalse(res.RewardBanner.IndexOf(ForbiddenTriangle) >= 0);
            for (int i = 0; i < res.ResultLines.Count; i++)
            {
                Assert.IsFalse(res.ResultLines[i].IndexOf(ForbiddenTriangle) >= 0);
            }
        }
    }
}
