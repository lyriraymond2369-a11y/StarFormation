using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using StarGrid.UI.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T55 通用底部立绘对话框（DialogueBoxView）与叙事钩子接线 EditMode 验收测试：
    /// 1) 空序列/空白序列零阻塞跳过并立即触发回调；
    /// 2) 打字机逐字显示、立即补全、逐句推进与回调触发；
    /// 3) 跳过按钮、自动播放开关与 Hide() 状态重置；
    /// 4) CharacterPortraitCatalog 立绘加载、无立绘降级终端占位图标与阵营名牌渲染；
    /// 5) 直接消费 DialogueTreeModels 与 T48/T49/T53 dialogueHooks（含 specificTriggers）；
    /// 6) 富文本安全切片与零 U+25B6 硬约束；
    /// 7) GameSessionPresenter 轻量接入（未挂载零阻塞、挂载后消费 Event/遭遇钩子）。
    /// </summary>
    [TestFixture]
    public sealed class T55DialogueBoxViewTests
    {
        private const char ForbiddenTriangleSymbol = '\u25B6';

        private static readonly string CharactersDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Characters"));

        private static readonly string RoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            CharacterPortraitLibrary.SetCatalogOverrideForTests(null);
            CharacterPortraitLibrary.ClearCache();
            CharacterDatabase.ResetDefault();
            RoomDatabase.ResetDefault();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        private DialogueBoxView CreateDialogueBoxView(string name = "T55_DialogueBoxView")
        {
            var go = new GameObject(name, typeof(RectTransform));
            _createdObjects.Add(go);
            DialogueBoxView view = go.AddComponent<DialogueBoxView>();
            view.InitializeIfNeeded();
            return view;
        }

        private Sprite CreateTestSprite(string name = "TestPortrait")
        {
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false) { name = name };
            tex.Apply(false, false);
            _createdObjects.Add(tex);

            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f));
            sprite.name = name;
            _createdObjects.Add(sprite);
            return sprite;
        }

        private CharacterPortraitCatalog CreateTestPortraitCatalog(params CharacterPortraitCatalog.Entry[] entries)
        {
            CharacterPortraitCatalog catalog = ScriptableObject.CreateInstance<CharacterPortraitCatalog>();
            catalog.SetEntries(entries);
            _createdObjects.Add(catalog);
            return catalog;
        }

        // ==================================================================
        // 1. 空序列/全空白序列：保持隐藏、立即跳过并触发完成回调（零阻塞）
        // ==================================================================

        [Test]
        public void EmptyOrWhitespaceSequence_SkipsImmediatelyAndInvokesCallback()
        {
            DialogueBoxView view = CreateDialogueBoxView();

            int nullCallbackCount = 0;
            view.PlaySequence((IReadOnlyList<DialogueLineData>)null, () => nullCallbackCount++);
            Assert.AreEqual(1, nullCallbackCount);
            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);
            Assert.AreEqual(DialogueTypewriterState.Idle, view.State);

            int emptyCallbackCount = 0;
            view.PlaySequence(Array.Empty<DialogueLineData>(), () => emptyCallbackCount++);
            Assert.AreEqual(1, emptyCallbackCount);
            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);

            int whitespaceCallbackCount = 0;
            view.PlaySequence(new[] { "", "   ", null }, () => whitespaceCallbackCount++);
            Assert.AreEqual(1, whitespaceCallbackCount);
            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);
        }

        // ==================================================================
        // 2. 打字机逐字状态机：Tick 逐字 -> 首次触发补全当前句 -> 再触发进入下一句 -> 末句结束回调
        // ==================================================================

        [Test]
        public void TypewriterStateMachine_RevealsCompletesAdvancesAndFiresCallbackOnce()
        {
            DialogueBoxView view = CreateDialogueBoxView();
            view.CharactersPerSecond = 20f;

            var startedIndices = new List<int>();
            view.LineStarted += (idx, _) => startedIndices.Add(idx);

            int completeCount = 0;
            int eventCompleteCount = 0;
            view.SequenceCompleted += () => eventCompleteCount++;

            var lines = new[]
            {
                new DialogueLineData("第一句星盘讯号测试文本", "沧澜·水瓶", "星灵_沧澜水瓶", "star_compass_accord"),
                new DialogueLineData("第二句校准完成", "寂灭·时空", "寂灭_时空", "oblivion_arbiter")
            };

            view.PlaySequence(lines, () => completeCount++);

            Assert.IsTrue(view.IsVisible);
            Assert.IsTrue(view.IsPlaying);
            Assert.AreEqual(DialogueTypewriterState.Typing, view.State);
            Assert.AreEqual(0, view.CurrentLineIndex);
            Assert.AreEqual(2, view.TotalLineCount);
            Assert.AreEqual(0, view.RevealedCharacterCount);
            Assert.AreEqual(string.Empty, view.DisplayedBodyText);
            Assert.AreEqual(0, completeCount);

            // 推进 0.25s @ 20 chars/s => 显示前 5 个字
            view.Tick(0.25f);
            Assert.AreEqual(DialogueTypewriterState.Typing, view.State);
            Assert.AreEqual(5, view.RevealedCharacterCount);
            Assert.AreEqual("第一句星盘", view.DisplayedBodyText);

            // 第一次触发推进：立即补全当前整句，不跳到下一句
            view.AdvanceOrComplete();
            Assert.AreEqual(DialogueTypewriterState.WaitingForAdvance, view.State);
            Assert.AreEqual(0, view.CurrentLineIndex);
            Assert.AreEqual("第一句星盘讯号测试文本", view.DisplayedBodyText);
            Assert.AreEqual(view.TotalCharacterCount, view.RevealedCharacterCount);
            Assert.IsTrue(view.ContinueHintText.Contains(">") || view.ContinueHintText.Contains("继续"));
            Assert.IsFalse(view.ContinueHintText.Contains(ForbiddenTriangleSymbol.ToString()));
            Assert.AreEqual(0, completeCount);

            // 第二次触发推进：切入第二句并重新进入 Typing
            view.AdvanceOrComplete();
            Assert.AreEqual(DialogueTypewriterState.Typing, view.State);
            Assert.AreEqual(1, view.CurrentLineIndex);
            Assert.AreEqual(0, view.RevealedCharacterCount);
            Assert.AreEqual("寂灭·时空", view.DisplayedSpeakerName);
            Assert.AreEqual("[寂灭裁决]", view.DisplayedFactionTag);
            Assert.AreEqual(0, completeCount);

            // 自然打字完毕后自动切到 WaitingForAdvance
            view.Tick(1.0f);
            Assert.AreEqual(DialogueTypewriterState.WaitingForAdvance, view.State);
            Assert.AreEqual("第二句校准完成", view.DisplayedBodyText);
            Assert.AreEqual(0, completeCount);

            // 末句等待态再触发推进：隐藏面板并仅触发一次回调
            view.AdvanceOrComplete();
            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);
            Assert.AreEqual(DialogueTypewriterState.Idle, view.State);
            Assert.AreEqual(1, completeCount);
            Assert.AreEqual(1, eventCompleteCount);
            CollectionAssert.AreEqual(new[] { 0, 1 }, startedIndices);

            // 结束后再次调用 AdvanceOrComplete 保持幂等
            view.AdvanceOrComplete();
            Assert.AreEqual(1, completeCount);
        }

        // ==================================================================
        // 3. 跳过按钮、自动播放开关与 Hide() 静默关闭
        // ==================================================================

        [Test]
        public void SkipButtonAutoPlayAndHide_WorkDeterministically()
        {
            DialogueBoxView view = CreateDialogueBoxView();
            view.CharactersPerSecond = 100f;
            view.AutoAdvanceDelay = 0.5f;

            // A) 跳过按钮在打字中途直接结束并回调
            int skipCompleteCount = 0;
            view.PlaySequence(new[] { "段落一", "段落二", "段落三" }, () => skipCompleteCount++);
            Assert.IsTrue(view.IsPlaying);
            Assert.IsNotNull(view.SkipButton);
            view.SkipButton.onClick.Invoke();

            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);
            Assert.AreEqual(1, skipCompleteCount);

            // B) 自动播放开关：开启后自动逐句推进直至完成
            int autoCompleteCount = 0;
            Assert.IsNotNull(view.AutoPlayButton);
            Assert.IsFalse(view.IsAutoPlayEnabled);
            view.AutoPlayButton.onClick.Invoke();
            Assert.IsTrue(view.IsAutoPlayEnabled);

            view.PlaySequence(new[] { "自动句一", "自动句二" }, () => autoCompleteCount++);
            view.Tick(0.2f); // 4 chars @ 100 cps => 打完第一句
            Assert.AreEqual(DialogueTypewriterState.WaitingForAdvance, view.State);
            Assert.AreEqual(0, view.CurrentLineIndex);

            view.Tick(0.55f); // 超过 AutoAdvanceDelay => 自动切入第二句
            Assert.AreEqual(1, view.CurrentLineIndex);
            Assert.AreEqual(DialogueTypewriterState.Typing, view.State);

            view.Tick(0.2f); // 打完第二句
            Assert.AreEqual(DialogueTypewriterState.WaitingForAdvance, view.State);
            Assert.AreEqual(0, autoCompleteCount);

            view.Tick(0.55f); // 超过 AutoAdvanceDelay => 自动结束并回调
            Assert.IsFalse(view.IsVisible);
            Assert.AreEqual(1, autoCompleteCount);

            // 再次点击关闭自动播放
            view.AutoPlayButton.onClick.Invoke();
            Assert.IsFalse(view.IsAutoPlayEnabled);

            // C) Hide() 静默隐藏且不触发未完成回调
            int hiddenCallbackCount = 0;
            view.PlaySequence(new[] { "待取消对话" }, () => hiddenCallbackCount++);
            Assert.IsTrue(view.IsVisible);
            view.Hide();
            Assert.IsFalse(view.IsVisible);
            Assert.IsFalse(view.IsPlaying);
            Assert.AreEqual(0, hiddenCallbackCount);
        }

        // ==================================================================
        // 4. 左侧立绘绑定（CharacterPortraitCatalog）与无立绘降级终端占位图标
        // ==================================================================

        [Test]
        public void PortraitBinding_ShowsCatalogSpriteAndFallsBackToPlaceholderWhenMissing()
        {
            Sprite oblivionPortrait = CreateTestSprite("寂灭_时空_portrait");
            Sprite scoutAvatarOnly = CreateTestSprite("星灵_疾风落叶_avatar");

            CharacterPortraitCatalog catalog = CreateTestPortraitCatalog(
                new CharacterPortraitCatalog.Entry
                {
                    unitId = "寂灭_时空",
                    portraitSprite = oblivionPortrait,
                    avatarSprite = null
                },
                new CharacterPortraitCatalog.Entry
                {
                    unitId = "星灵_疾风落叶",
                    portraitSprite = null,
                    avatarSprite = scoutAvatarOnly
                });

            DialogueBoxView view = CreateDialogueBoxView();
            view.SetPortraitCatalog(catalog);

            var lines = new[]
            {
                new DialogueLineData("时间流已锁定。", "寂灭·时空", "寂灭_时空", "oblivion_arbiter"),
                new DialogueLineData("仅有头像资源时自动回退头像。", "疾风·落叶", "星灵_疾风落叶", "star_compass_accord"),
                new DialogueLineData("未知终端讯号接入，无立绘应降级占位。", null, "UNKNOWN_NO_ART", null),
                new DialogueLineData("纯旁白无角色 ID 降级终端图标。", "星海观测信标", null, "star_track_neutrals")
            };

            view.PlaySequence(lines);

            // Line 0: 命中立绘 + 寂灭裁决阵营名牌
            Assert.IsTrue(view.IsShowingPortrait);
            Assert.IsFalse(view.IsShowingPlaceholderIcon);
            Assert.AreSame(oblivionPortrait, view.CurrentPortraitSprite);
            Assert.AreEqual("寂灭·时空", view.DisplayedSpeakerName);
            Assert.IsTrue(view.IsFactionTagVisible);
            Assert.AreEqual("[寂灭裁决]", view.DisplayedFactionTag);

            // Line 1: portraitSprite 缺失时回退 avatarSprite
            view.AdvanceOrComplete();
            view.AdvanceOrComplete();
            Assert.IsTrue(view.IsShowingPortrait);
            Assert.IsFalse(view.IsShowingPlaceholderIcon);
            Assert.AreSame(scoutAvatarOnly, view.CurrentPortraitSprite);
            Assert.AreEqual("[星盘协议]", view.DisplayedFactionTag);

            // Line 2: 未命中立绘 -> 降级为旁白/终端占位图标，默认旁白名，隐藏阵营标签
            view.AdvanceOrComplete();
            view.AdvanceOrComplete();
            Assert.IsFalse(view.IsShowingPortrait);
            Assert.IsTrue(view.IsShowingPlaceholderIcon);
            Assert.IsNull(view.CurrentPortraitSprite);
            Assert.AreEqual(DialogueBoxView.DefaultNarratorSpeakerName, view.DisplayedSpeakerName);
            Assert.IsFalse(view.IsFactionTagVisible);

            // Line 3: 无 speakerId 但有说话人与中立阵营 -> 降级终端占位图标 + 显示名牌与阵营标签
            view.AdvanceOrComplete();
            view.AdvanceOrComplete();
            Assert.IsFalse(view.IsShowingPortrait);
            Assert.IsTrue(view.IsShowingPlaceholderIcon);
            Assert.AreEqual("星海观测信标", view.DisplayedSpeakerName);
            Assert.IsTrue(view.IsFactionTagVisible);
            Assert.AreEqual("[星轨中立]", view.DisplayedFactionTag);
        }

        // ==================================================================
        // 5. 直接消费 DialogueTreeModels 与 T48/T49/T53 dialogueHooks
        // ==================================================================

        [Test]
        public void DialogueTreeAndCharacterHooks_BuildAndPlayExpectedLines()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), $"Missing directory: {CharactersDirectory}");
            CharacterDatabase charDb = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            CharacterDatabase.SetDefault(charDb);

            // A) 消费真实 JSON 的 specificTriggers（BOSS_九重齿轮主脑 x 寂灭_时空）
            IReadOnlyList<DialogueLineData> bossBattleStart = DialogueBoxView.BuildLinesFromCharacterHooks(
                playerUnitIds: new[] { "寂灭_时空" },
                enemyUnitIds: new[] { "BOSS_九重齿轮主脑" },
                timing: DialogueHookTiming.OnBattleStart,
                roomId: "ROOM_BOSS_S3_九重齿轮主脑",
                characterDatabase: charDb,
                maxLines: 2);

            Assert.AreEqual(2, bossBattleStart.Count);
            Assert.AreEqual("BOSS_九重齿轮主脑", bossBattleStart[0].SpeakerId);
            StringAssert.Contains("0 号异常样本", bossBattleStart[0].Text);
            Assert.AreEqual("clockwork_overmind", bossBattleStart[0].Faction);

            Assert.AreEqual("寂灭_时空", bossBattleStart[1].SpeakerId);
            StringAssert.Contains("主轴编号仍在跳动", bossBattleStart[1].Text);
            Assert.AreEqual("oblivion_arbiter", bossBattleStart[1].Faction);

            // B) 消费 OnRoomEnter 房间专属触发（寂灭_时空 x ROOM_EVT_主轴残片黑匣）
            IReadOnlyList<DialogueLineData> roomEnterLines = DialogueBoxView.BuildLinesFromCharacterHooks(
                playerUnitIds: new[] { "寂灭_时空" },
                enemyUnitIds: Array.Empty<string>(),
                timing: DialogueHookTiming.OnRoomEnter,
                roomId: "ROOM_EVT_主轴残片黑匣",
                characterDatabase: charDb,
                maxLines: 2);

            Assert.AreEqual(1, roomEnterLines.Count);
            Assert.AreEqual("寂灭_时空", roomEnterLines[0].SpeakerId);
            StringAssert.Contains("四十七年", roomEnterLines[0].Text);

            // C) 无 dialogueHooks 的遗留角色安全返回空集合（零阻塞）
            var legacyDb = new CharacterDatabase(new[]
            {
                new CharacterProfileDto(
                    unitId: "LEGACY_SILENT",
                    displayName: "静默单位",
                    title: "旧版",
                    roleType: RoleType.Balanced,
                    rarity: RarityTier.OneStar,
                    maxHp: 100,
                    attack: 20,
                    defense: 10,
                    speed: 10,
                    basicAttack: new BasicAttackDto("普攻", "攻击。"),
                    ultimate: new UltimateDto("大招", "强击。"),
                    dialogueHooks: null)
            });

            IReadOnlyList<DialogueLineData> emptyHooks = DialogueBoxView.BuildLinesFromCharacterHooks(
                new[] { "LEGACY_SILENT" },
                Array.Empty<string>(),
                DialogueHookTiming.OnBattleStart,
                characterDatabase: legacyDb);
            Assert.AreEqual(0, emptyHooks.Count);

            // D) 消费 DialogueTreeModels：自动保留 SpeakerName、PortraitKey 并补齐阵营
            var tree = new DialogueTreeDefinition(
                startNodeId: "intro_1",
                nodes: new[]
                {
                    new DialogueNodeDefinition("intro_1", "主轴残片发出警报。", speakerName: "星盘终端", portraitKey: null, nextNodeId: "intro_2"),
                    new DialogueNodeDefinition("intro_2", "那是旧纪元的校准信号。", speakerName: null, portraitKey: "寂灭_时空", nextNodeId: null)
                });

            DialogueBoxView view = CreateDialogueBoxView();
            int treeDoneCount = 0;
            view.PlayDialogueTree(tree, () => treeDoneCount++, characterDatabase: charDb);

            Assert.IsTrue(view.IsVisible);
            Assert.AreEqual(2, view.TotalLineCount);
            Assert.AreEqual("星盘终端", view.DisplayedSpeakerName);
            Assert.IsTrue(view.IsShowingPlaceholderIcon);

            view.AdvanceOrComplete();
            view.AdvanceOrComplete();
            Assert.AreEqual("寂灭·时空", view.DisplayedSpeakerName);
            Assert.AreEqual("[寂灭裁决]", view.DisplayedFactionTag);

            view.Skip();
            Assert.AreEqual(1, treeDoneCount);
            Assert.IsFalse(view.IsVisible);
        }

        // ==================================================================
        // 6. 富文本安全切片与全组件零 U+25B6 硬约束校验
        // ==================================================================

        [Test]
        public void RichTextTypewriterSlicing_PreservesValidTagsAndContainsNoForbiddenTriangle()
        {
            const string richSample = "赋予<color=#38BDF8>【灵盾】</color>护幕";
            Assert.AreEqual(8, DialogueBoxView.CountVisibleCharacters(richSample));
            Assert.AreEqual("赋予<color=#38BDF8>【灵</color>", DialogueBoxView.SliceVisibleText(richSample, 4));
            Assert.AreEqual(richSample, DialogueBoxView.SliceVisibleText(richSample, 8));

            string[] staticLabels =
            {
                DialogueBoxView.DefaultNarratorSpeakerName,
                DialogueBoxView.ContinuePromptText,
                DialogueBoxView.TypingPromptText,
                DialogueBoxView.FinalContinuePromptText,
                DialogueBoxView.AutoPlayWaitingPromptText,
                DialogueBoxView.SkipButtonLabel,
                DialogueBoxView.AutoPlayOffLabel,
                DialogueBoxView.AutoPlayOnLabel,
                DialogueBoxView.PlaceholderCodeLabel,
                DialogueBoxView.PlaceholderCaptionLabel
            };

            for (int i = 0; i < staticLabels.Length; i++)
            {
                Assert.IsFalse(
                    staticLabels[i].IndexOf(ForbiddenTriangleSymbol) >= 0,
                    $"DialogueBoxView static label contains forbidden U+25B6: {staticLabels[i]}");
            }
        }

        // ==================================================================
        // 7. GameSessionPresenter 轻量接入：未挂载零阻塞 + 挂载后消费战斗/事件钩子
        // ==================================================================

        [Test]
        public void GameSessionPresenter_MinimalDialogueHookWiring_ZeroBlockingAndPlaysWhenBound()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), $"Missing directory: {CharactersDirectory}");
            Assert.IsTrue(Directory.Exists(RoomsDirectory), $"Missing directory: {RoomsDirectory}");

            CharacterDatabase charDb = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            CharacterDatabase.SetDefault(charDb);
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);

            var presenterHost = new GameObject("T55_PresenterHost");
            _createdObjects.Add(presenterHost);
            GameSessionPresenter presenter = presenterHost.AddComponent<GameSessionPresenter>();
            presenter.SetRoomUiRouter(new RoomUiRouter(roomDb, RoomRegistry.CreateDefault()));

            // 未挂载 DialogueBoxView 时：所有叙事调用必须零阻塞并立即触发回调
            int unmountedCallbackCount = 0;
            Assert.IsFalse(presenter.TryPlayNarrativeDialogue(
                new[] { new DialogueLineData("测试短句", "终端") },
                () => unmountedCallbackCount++));
            Assert.AreEqual(1, unmountedCallbackCount);

            int unmountedCombatCallbackCount = 0;
            Assert.IsFalse(presenter.TryPlayCombatHookDialogue(
                DialogueHookTiming.OnBattleStart,
                () => unmountedCombatCallbackCount++));
            Assert.AreEqual(1, unmountedCombatCallbackCount);

            // 挂载 DialogueBoxView 后：进入战斗节点触发 OnEncounter 短对话
            DialogueBoxView dialogueBox = CreateDialogueBoxView("T55_MountedDialogueBox");
            presenter.SetDialogueBoxView(dialogueBox);
            Assert.AreSame(dialogueBox, presenter.DialogueBox);

            presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(5501));
            MapNodeData layer1Node = presenter.RunStepController.CurrentChoices[0];
            Assert.IsTrue(presenter.TrySelectNextNodeChoice(layer1Node.NodeId));

            Assert.IsTrue(dialogueBox.IsVisible, "Entering a combat node with character dialogueHooks should open DialogueBoxView.");
            Assert.IsTrue(dialogueBox.IsPlaying);
            Assert.GreaterOrEqual(dialogueBox.TotalLineCount, 1);

            dialogueBox.Skip();
            Assert.IsFalse(dialogueBox.IsVisible);

            // 切回 Start 页面确保不残留对话
            int customDone = 0;
            Assert.IsTrue(presenter.TryPlayNarrativeDialogue(
                new[] { new DialogueLineData("临时测试", "旁白") },
                () => customDone++));
            Assert.IsTrue(dialogueBox.IsVisible);
            presenter.EnterStartPage();
            Assert.IsFalse(dialogueBox.IsVisible);
            Assert.AreEqual(0, customDone);
        }

        [Test]
        public void GameSessionPresenter_EventRoomEntry_PlaysIntroDialogueFromDialogueTree()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), $"Missing directory: {CharactersDirectory}");
            Assert.IsTrue(Directory.Exists(RoomsDirectory), $"Missing directory: {RoomsDirectory}");

            CharacterDatabase charDb = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            CharacterDatabase.SetDefault(charDb);
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);

            var presenterHost = new GameObject("T55_EventPresenterHost");
            _createdObjects.Add(presenterHost);
            GameSessionPresenter presenter = presenterHost.AddComponent<GameSessionPresenter>();
            presenter.SetRoomUiRouter(new RoomUiRouter(roomDb, RoomRegistry.CreateDefault()));

            DialogueBoxView dialogueBox = CreateDialogueBoxView("T55_EventDialogueBox");
            presenter.SetDialogueBoxView(dialogueBox);

            // 寻找包含 Event 节点的层并进入，验证事件房间弹出短对话且可一键跳过
            presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(5502));
            MapNodeData layer1 = presenter.RunStepController.CurrentChoices[0];
            Assert.IsTrue(presenter.TrySelectNextNodeChoice(layer1.NodeId));
            dialogueBox.Skip();
            Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());

            MapNodeData eventNode = null;
            for (int step = 0; step < 5 && eventNode == null; step++)
            {
                IReadOnlyList<MapNodeData> choices = presenter.RunStepController.CurrentChoices;
                for (int i = 0; i < choices.Count; i++)
                {
                    if (choices[i].NodeType == MapNodeType.Event)
                    {
                        eventNode = choices[i];
                        break;
                    }
                }

                if (eventNode == null && choices.Count > 0)
                {
                    Assert.IsTrue(presenter.TrySelectNextNodeChoice(choices[0].NodeId));
                    dialogueBox.Skip();
                    Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
                }
            }

            Assert.IsNotNull(eventNode, "Expected an Event node before Boss under step-choice guarantee.");
            Assert.IsTrue(presenter.TrySelectNextNodeChoice(eventNode.NodeId));
            Assert.AreEqual(SessionPageType.Event, presenter.ActivePage);
            Assert.IsTrue(dialogueBox.IsVisible, "Entering an Event room with DialogueTree/IntroDialogue should trigger DialogueBoxView.");
            Assert.GreaterOrEqual(dialogueBox.TotalLineCount, 1);

            dialogueBox.Skip();
            Assert.IsFalse(dialogueBox.IsVisible);
        }
    }
}
