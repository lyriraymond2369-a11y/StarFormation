using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T20 EditMode 验收测试：
    /// 1) NextNodeChoiceGenerator / RunStepController：首层单 Battle、末层唯一 Boss、中间层 2–3 不重复候选、
    ///    同 seed 确定性、100 组 seed 整局模拟 Battle 权重正常且 Boss 前 100% 满足 Event/Reward 保底；
    /// 2) 独立页面基座与互斥路由：进入 NextNodeChoice / Event / Reward / Shop / Rest 时战斗 HUD 隐藏、
    ///    顶部层数与节点名正确且不残留“第 1 关 | R6”，领取/离开后正确推进到下一层选关页；
    /// 3) ElementType 中文互转与校验、KeywordTextParser 解析 7 种【元素附着-X】且兼容既有整数令牌；
    /// 4) CharacterDefinition / CharacterProfile / UnitTemplate 默认 ElementType.None 与可选元素；
    /// 5) CharacterBase.ApplyElementAttachment / ClearElementAttachment / 事件 / 阵亡清理；
    /// 6) BattlePipeline 命中附着透传事件与战报、旧构造默认 None、无元素反应额外伤害。
    /// </summary>
    [TestFixture]
    public class T20NodeChoiceAndElementTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly (string Chinese, ElementType Element)[] SevenElements =
        {
            ("水", ElementType.Hydro),
            ("火", ElementType.Pyro),
            ("风", ElementType.Anemo),
            ("雷", ElementType.Electro),
            ("冰", ElementType.Cryo),
            ("草", ElementType.Dendro),
            ("岩", ElementType.Geo)
        };

        private static readonly MapNodeType[] MiddleCandidateTypes =
        {
            MapNodeType.Battle,
            MapNodeType.Elite,
            MapNodeType.Event,
            MapNodeType.Reward,
            MapNodeType.Shop,
            MapNodeType.Rest
        };

        // ==================================================================
        // Part 1: NextNodeChoiceConfig / NextNodeChoiceGenerator / RunStepController
        // ==================================================================

        [Test]
        public void NextNodeChoiceConfig_DefaultsAndValidation_MatchContract()
        {
            NextNodeChoiceConfig cfg = NextNodeChoiceConfig.Default;
            Assert.AreEqual(6, cfg.TotalLayers);
            Assert.AreEqual(2, cfg.MinChoicesPerStep);
            Assert.AreEqual(3, cfg.MaxChoicesPerStep);
            Assert.AreEqual(35, cfg.BattleWeight);
            Assert.AreEqual(15, cfg.EliteWeight);
            Assert.AreEqual(18, cfg.EventWeight);
            Assert.AreEqual(15, cfg.RewardWeight);
            Assert.AreEqual(9, cfg.ShopWeight);
            Assert.AreEqual(8, cfg.RestWeight);
            Assert.IsTrue(cfg.GuaranteeEventAndRewardBeforeBoss);
            Assert.IsTrue(cfg.EnsureCombatOption);
            Assert.IsTrue(cfg.ForbidConsecutiveElite);
            Assert.IsTrue(cfg.ForbidConsecutiveShop);
            Assert.AreEqual(6, cfg.TypeWeights.Count);
            Assert.AreEqual(cfg.BattleWeight, cfg.TypeWeights[MapNodeType.Battle]);
            Assert.AreEqual(cfg.EliteWeight, cfg.TypeWeights[MapNodeType.Elite]);
            Assert.AreEqual(cfg.EventWeight, cfg.TypeWeights[MapNodeType.Event]);
            Assert.AreEqual(cfg.RewardWeight, cfg.TypeWeights[MapNodeType.Reward]);
            Assert.AreEqual(cfg.ShopWeight, cfg.TypeWeights[MapNodeType.Shop]);
            Assert.AreEqual(cfg.RestWeight, cfg.TypeWeights[MapNodeType.Rest]);
            Assert.IsFalse(cfg.TypeWeights.ContainsKey(MapNodeType.Boss));

            NextNodeChoiceConfig reseeded = cfg.WithSeed(987654);
            Assert.AreEqual(987654, reseeded.Seed);
            Assert.AreEqual(cfg.TotalLayers, reseeded.TotalLayers);
            Assert.AreEqual(cfg.BattleWeight, reseeded.BattleWeight);
            Assert.AreEqual(cfg.RewardWeight, reseeded.RewardWeight);
            Assert.AreEqual(cfg.GuaranteeEventAndRewardBeforeBoss, reseeded.GuaranteeEventAndRewardBeforeBoss);
            Assert.AreEqual(cfg.Seed, cfg.Seed, "WithSeed must not mutate the immutable config.");

            Assert.Throws<ArgumentOutOfRangeException>(() => new NextNodeChoiceConfig(totalLayers: 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NextNodeChoiceConfig(minChoicesPerStep: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NextNodeChoiceConfig(minChoicesPerStep: 4, maxChoicesPerStep: 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NextNodeChoiceConfig(battleWeight: -1));
            Assert.Throws<ArgumentException>(() => new NextNodeChoiceConfig(
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: 0,
                rewardWeight: 0,
                shopWeight: 0,
                restWeight: 0));

            var generator = new NextNodeChoiceGenerator();
            Assert.Throws<ArgumentNullException>(() => generator.GenerateChoices(
                1, cfg, random: null, hasVisitedEvent: false, hasVisitedReward: false, previousNodeType: null));
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.GenerateChoices(
                -1, cfg, new SeededRandomSource(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => generator.GenerateChoices(
                cfg.TotalLayers, cfg, new SeededRandomSource(1)));
        }

        [Test]
        public void NextNodeChoiceGenerator_FirstLayerSingleBattle_LastLayerSingleBoss()
        {
            var generator = new NextNodeChoiceGenerator();
            NextNodeChoiceConfig cfg = NextNodeChoiceConfig.Default.WithSeed(20260402);

            IReadOnlyList<MapNodeData> start = generator.GenerateChoices(0, cfg, new SeededRandomSource(cfg.Seed));
            Assert.AreEqual(1, start.Count, "Layer 0 must always be the single start node.");
            MapNodeData startNode = start[0];
            Assert.AreEqual("L0_N0", startNode.NodeId);
            Assert.AreEqual(0, startNode.LayerIndex);
            Assert.AreEqual(0, startNode.ColumnIndex);
            Assert.AreEqual(MapNodeType.Battle, startNode.NodeType);
            Assert.AreEqual(0.5f, startNode.NormalizedX, 1e-5f);
            Assert.GreaterOrEqual(startNode.BattleSeed, 1);

            IReadOnlyList<MapNodeData> boss = generator.GenerateChoices(cfg.TotalLayers - 1, cfg, new SeededRandomSource(cfg.Seed));
            Assert.AreEqual(1, boss.Count, "Last layer must always be the single Boss node.");
            MapNodeData bossNode = boss[0];
            Assert.AreEqual($"L{cfg.TotalLayers - 1}_BOSS", bossNode.NodeId);
            Assert.AreEqual(cfg.TotalLayers - 1, bossNode.LayerIndex);
            Assert.AreEqual(MapNodeType.Boss, bossNode.NodeType);
            Assert.AreEqual(0.5f, bossNode.NormalizedX, 1e-5f);
            Assert.GreaterOrEqual(bossNode.BattleSeed, 1);

            // 最小 2 层配置：只有首层单 Battle 与末层唯一 Boss，无中间层。
            var twoLayerConfig = new NextNodeChoiceConfig(totalLayers: 2, seed: 77);
            IReadOnlyList<MapNodeData> twoStart = generator.GenerateChoices(0, twoLayerConfig, new SeededRandomSource(77));
            Assert.AreEqual(1, twoStart.Count);
            Assert.AreEqual(MapNodeType.Battle, twoStart[0].NodeType);
            IReadOnlyList<MapNodeData> twoBoss = generator.GenerateChoices(1, twoLayerConfig, new SeededRandomSource(77));
            Assert.AreEqual(1, twoBoss.Count);
            Assert.AreEqual(MapNodeType.Boss, twoBoss[0].NodeType);
            Assert.AreEqual("L1_BOSS", twoBoss[0].NodeId);
        }

        [Test]
        public void NextNodeChoiceGenerator_MiddleLayers_TwoToThreeDistinctCandidates_DeterministicBySeed()
        {
            var generator = new NextNodeChoiceGenerator();
            var signatures = new HashSet<string>(StringComparer.Ordinal);

            for (int seed = 1; seed <= 100; seed++)
            {
                NextNodeChoiceConfig cfg = NextNodeChoiceConfig.Default.WithSeed(seed);
                for (int layer = 1; layer <= cfg.TotalLayers - 2; layer++)
                {
                    bool visitedEvent = (seed + layer) % 2 == 0;
                    bool visitedReward = (seed + layer) % 3 == 0;
                    int rngSeed = (seed * 31) + layer;

                    IReadOnlyList<MapNodeData> first = generator.GenerateChoices(
                        layer, cfg, new SeededRandomSource(rngSeed), visitedEvent, visitedReward, MapNodeType.Battle);
                    IReadOnlyList<MapNodeData> second = generator.GenerateChoices(
                        layer, cfg, new SeededRandomSource(rngSeed), visitedEvent, visitedReward, MapNodeType.Battle);

                    Assert.AreEqual(SnapshotChoices(first), SnapshotChoices(second),
                        $"Same inputs must reproduce identical choices (seed={seed}, layer={layer}).");

                    Assert.GreaterOrEqual(first.Count, cfg.MinChoicesPerStep,
                        $"Middle layer must offer at least {cfg.MinChoicesPerStep} choices.");
                    Assert.LessOrEqual(first.Count, cfg.MaxChoicesPerStep,
                        $"Middle layer must offer at most {cfg.MaxChoicesPerStep} choices.");

                    var seenTypes = new HashSet<MapNodeType>();
                    var seenSeeds = new HashSet<int>();
                    for (int col = 0; col < first.Count; col++)
                    {
                        MapNodeData node = first[col];
                        Assert.IsNotNull(node);
                        Assert.AreEqual($"L{layer}_C{col}", node.NodeId);
                        Assert.AreEqual(layer, node.LayerIndex);
                        Assert.AreEqual(col, node.ColumnIndex);
                        float expectedX = (col + 0.5f) / first.Count;
                        Assert.AreEqual(expectedX, node.NormalizedX, 1e-5f);
                        Assert.AreNotEqual(MapNodeType.Boss, node.NodeType, "Middle layer must not offer Boss.");
                        CollectionAssert.Contains(MiddleCandidateTypes, node.NodeType,
                            "Unexpected middle-layer node type: " + node.NodeType);
                        Assert.GreaterOrEqual(node.BattleSeed, 1);
                        Assert.IsTrue(seenTypes.Add(node.NodeType), $"Duplicate node type {node.NodeType} in layer choices.");
                        Assert.IsTrue(seenSeeds.Add(node.BattleSeed), "BattleSeed must be unique among sibling choices.");
                    }

                    if (!visitedEvent && layer == cfg.TotalLayers - 2)
                    {
                        Assert.IsTrue(seenTypes.Contains(MapNodeType.Event),
                            "Final middle layer must guarantee Event when never visited.");
                    }

                    if (!visitedReward && layer == cfg.TotalLayers - 2)
                    {
                        Assert.IsTrue(seenTypes.Contains(MapNodeType.Reward),
                            "Final middle layer must guarantee Reward when never visited.");
                    }

                    if (layer == 1)
                    {
                        signatures.Add(SnapshotChoices(first));
                    }
                }
            }

            Assert.GreaterOrEqual(signatures.Count, 2, "Different seeds must vary layer choices.");
        }

        [Test]
        public void RunStepController_100Seeds_FullRun_GuaranteesEventAndReward_AndKeepsBattleWeightHealthy()
        {
            NextNodeChoiceConfig baseConfig = NextNodeChoiceConfig.Default;
            var offerCounts = new Dictionary<MapNodeType, int>();
            int[] offerTotals = new int[MiddleCandidateTypes.Length];
            int totalMiddleSteps = 0;
            int runsWithBattleOffered = 0;

            for (int seed = 1; seed <= 100; seed++)
            {
                NextNodeChoiceConfig cfg = baseConfig.WithSeed(seed);
                var controller = new RunStepController(cfg, new NextNodeChoiceGenerator(), new SeededRandomSource(seed));

                Assert.AreEqual(cfg.TotalLayers, controller.TotalLayers);
                Assert.AreEqual(-1, controller.CurrentLayerIndex);
                Assert.AreEqual(0, controller.NextLayerIndex);
                Assert.IsFalse(controller.IsRunCompleted);
                Assert.IsFalse(controller.IsNodeInProgress);
                Assert.IsFalse(controller.CanSelectChoice("MISSING"));
                Assert.IsFalse(controller.TrySelectChoice("MISSING", out _));
                Assert.IsFalse(controller.CompleteCurrentNode());

                int choiceSelectedEvents = 0;
                int nodeCompletedEvents = 0;
                int stateChangedEvents = 0;
                controller.ChoiceSelected += _ => choiceSelectedEvents++;
                controller.NodeCompleted += _ => nodeCompletedEvents++;
                controller.StateChanged += _ => stateChangedEvents++;

                bool battleOfferedInRun = false;
                bool eventOfferedInRun = false;
                bool rewardOfferedInRun = false;
                int expectedEventVisited = 0;
                int expectedRewardVisited = 0;
                int guard = 0;

                while (!controller.IsRunCompleted)
                {
                    Assert.Less(guard++, 20, "RunStepController must terminate within TotalLayers steps.");
                    int layer = controller.NextLayerIndex;
                    IReadOnlyList<MapNodeData> choices = controller.CurrentChoices;

                    if (layer == 0)
                    {
                        Assert.AreEqual(1, choices.Count);
                        Assert.AreEqual(MapNodeType.Battle, choices[0].NodeType);
                    }
                    else if (layer == cfg.TotalLayers - 1)
                    {
                        Assert.AreEqual(1, choices.Count);
                        Assert.AreEqual(MapNodeType.Boss, choices[0].NodeType);
                        Assert.AreEqual($"L{layer}_BOSS", choices[0].NodeId);
                    }
                    else
                    {
                        totalMiddleSteps++;
                        Assert.GreaterOrEqual(choices.Count, cfg.MinChoicesPerStep);
                        Assert.LessOrEqual(choices.Count, cfg.MaxChoicesPerStep);
                        var types = choices.Select(c => c.NodeType).ToList();
                        Assert.AreEqual(types.Count, types.Distinct().Count(), "Middle choices must be distinct types.");
                        Assert.IsFalse(types.Contains(MapNodeType.Boss), "Middle layer must not contain Boss.");
                        Assert.IsTrue(
                            types.Contains(MapNodeType.Battle) || types.Contains(MapNodeType.Elite),
                            $"Middle layer should keep at least one combat option (seed={seed}, layer={layer}).");

                        for (int t = 0; t < MiddleCandidateTypes.Length; t++)
                        {
                            if (types.Contains(MiddleCandidateTypes[t]))
                            {
                                offerTotals[t]++;
                            }
                        }

                        foreach (MapNodeType type in types)
                        {
                            offerCounts.TryGetValue(type, out int current);
                            offerCounts[type] = current + 1;
                        }

                        if (types.Contains(MapNodeType.Battle))
                        {
                            battleOfferedInRun = true;
                        }

                        if (types.Contains(MapNodeType.Event))
                        {
                            eventOfferedInRun = true;
                        }

                        if (types.Contains(MapNodeType.Reward))
                        {
                            rewardOfferedInRun = true;
                        }

                        int remainingMiddleLayers = (cfg.TotalLayers - 1) - layer;
                        if (remainingMiddleLayers <= 2)
                        {
                            if (!controller.HasVisitedEvent)
                            {
                                Assert.IsTrue(types.Contains(MapNodeType.Event),
                                    $"Event must be offered when remaining middle layers <= 2 (seed={seed}, layer={layer}).");
                            }

                            if (!controller.HasVisitedReward)
                            {
                                Assert.IsTrue(types.Contains(MapNodeType.Reward),
                                    $"Reward must be offered when remaining middle layers <= 2 (seed={seed}, layer={layer}).");
                            }
                        }

                        if (layer == cfg.TotalLayers - 2)
                        {
                            Assert.IsTrue(controller.HasVisitedEvent || types.Contains(MapNodeType.Event),
                                "Event guarantee must be satisfied before Boss.");
                            Assert.IsTrue(controller.HasVisitedReward || types.Contains(MapNodeType.Reward),
                                "Reward guarantee must be satisfied before Boss.");
                        }
                    }

                    int pickIndex = (seed + layer) % choices.Count;
                    MapNodeData picked = choices[pickIndex];
                    string pickedId = picked.NodeId;
                    Assert.IsTrue(controller.CanSelectChoice(pickedId));
                    Assert.IsTrue(controller.TrySelectChoice(pickedId, out MapNodeData selected));
                    Assert.AreEqual(pickedId, selected.NodeId);
                    Assert.AreEqual(picked.NodeType, selected.NodeType);
                    Assert.AreEqual(pickedId, controller.CurrentNode.NodeId);
                    Assert.AreEqual(layer, controller.CurrentLayerIndex);
                    Assert.IsTrue(controller.IsNodeInProgress);
                    Assert.IsFalse(controller.CanSelectChoice(pickedId), "Cannot select another choice while node is in progress.");
                    Assert.IsFalse(controller.TrySelectChoice(pickedId, out _));

                    if (picked.NodeType == MapNodeType.Event)
                    {
                        expectedEventVisited++;
                    }
                    else if (picked.NodeType == MapNodeType.Reward)
                    {
                        expectedRewardVisited++;
                    }

                    Assert.AreEqual(expectedEventVisited, controller.EventVisitedCount,
                        "Event visited count must increment only on Event nodes.");
                    Assert.AreEqual(expectedRewardVisited, controller.RewardVisitedCount,
                        "Reward visited count must increment only on Reward nodes.");
                    Assert.AreEqual(expectedEventVisited > 0, controller.HasVisitedEvent);
                    Assert.AreEqual(expectedRewardVisited > 0, controller.HasVisitedReward);

                    Assert.IsTrue(controller.CompleteCurrentNode());
                    Assert.IsFalse(controller.IsNodeInProgress);
                    Assert.AreEqual(layer + 1, controller.NextLayerIndex);

                    RunStepState snapshot = controller.GetStateSnapshot();
                    Assert.AreEqual(layer + 1, snapshot.ClearedLayerCount);
                    Assert.AreEqual(layer, snapshot.CurrentNode.LayerIndex);
                }

                Assert.IsTrue(controller.IsRunCompleted);
                Assert.AreEqual(cfg.TotalLayers, controller.ClearedNodes.Count);
                Assert.AreEqual(0, controller.CurrentChoices.Count);
                Assert.AreEqual(cfg.TotalLayers, choiceSelectedEvents);
                Assert.AreEqual(cfg.TotalLayers, nodeCompletedEvents);
                Assert.AreEqual(cfg.TotalLayers * 2, stateChangedEvents);
                Assert.IsFalse(controller.CompleteCurrentNode());
                Assert.IsFalse(controller.CanSelectChoice("L0_N0"));

                Assert.IsTrue(battleOfferedInRun, "Battle must appear in middle layers under normal weights (seed=" + seed + ").");
                Assert.IsTrue(eventOfferedInRun, "Event must be offered before Boss (seed=" + seed + ").");
                Assert.IsTrue(rewardOfferedInRun, "Reward must be offered before Boss (seed=" + seed + ").");
                if (battleOfferedInRun)
                {
                    runsWithBattleOffered++;
                }
            }

            Assert.AreEqual(400, totalMiddleSteps, "100 seeds × 4 middle layers must be simulated.");
            int battleOffers = offerCounts[MapNodeType.Battle];
            int eliteOffers = offerCounts[MapNodeType.Elite];
            int eventOffers = offerCounts[MapNodeType.Event];
            int rewardOffers = offerCounts[MapNodeType.Reward];
            int shopOffers = offerCounts[MapNodeType.Shop];
            int restOffers = offerCounts[MapNodeType.Rest];

            Assert.GreaterOrEqual(runsWithBattleOffered, 85,
                $"Battle should be offered in most runs (got {runsWithBattleOffered}/100).");
            Assert.GreaterOrEqual(battleOffers, 150,
                $"Battle weight 35 should yield frequent Battle offers (got {battleOffers}).");
            Assert.Greater(battleOffers, eliteOffers,
                $"Battle (35) should be offered more often than Elite (15): {battleOffers} vs {eliteOffers}.");
            Assert.Greater(battleOffers, shopOffers,
                $"Battle (35) should be offered more often than Shop (9): {battleOffers} vs {shopOffers}.");
            Assert.Greater(battleOffers, restOffers,
                $"Battle (35) should be offered more often than Rest (8): {battleOffers} vs {restOffers}.");
            Assert.Greater(battleOffers, 0);
            Assert.Greater(eliteOffers, 0);
            Assert.Greater(eventOffers, 0);
            Assert.Greater(rewardOffers, 0);
            Assert.Greater(shopOffers, 0);
            Assert.Greater(restOffers, 0);
        }

        [Test]
        public void RunStepController_ThreeLayerRun_ForcesEventRewardAndCombatInSingleMiddleLayer()
        {
            var baseConfig = new NextNodeChoiceConfig(totalLayers: 3, seed: 5);
            for (int seed = 1; seed <= 30; seed++)
            {
                NextNodeChoiceConfig cfg = baseConfig.WithSeed(seed);
                var controller = new RunStepController(cfg);

                Assert.IsTrue(controller.TrySelectChoice("L0_N0", out MapNodeData startNode));
                Assert.AreEqual(MapNodeType.Battle, startNode.NodeType);
                Assert.IsTrue(controller.CompleteCurrentNode());
                Assert.AreEqual(1, controller.NextLayerIndex);

                IReadOnlyList<MapNodeData> choices = controller.CurrentChoices;
                Assert.AreEqual(3, choices.Count, "3-layer middle step must combine mandatory Event + Reward + combat.");
                var types = choices.Select(c => c.NodeType).ToList();
                Assert.AreEqual(3, types.Distinct().Count());
                Assert.IsTrue(types.Contains(MapNodeType.Event));
                Assert.IsTrue(types.Contains(MapNodeType.Reward));
                Assert.IsTrue(types.Contains(MapNodeType.Battle) || types.Contains(MapNodeType.Elite));

                MapNodeData eventNode = choices.First(c => c.NodeType == MapNodeType.Event);
                Assert.IsTrue(controller.TrySelectChoice(eventNode.NodeId, out _));
                Assert.AreEqual(1, controller.EventVisitedCount);
                Assert.AreEqual(0, controller.RewardVisitedCount);
                Assert.IsTrue(controller.CompleteCurrentNode());

                Assert.AreEqual(2, controller.NextLayerIndex);
                Assert.AreEqual(1, controller.CurrentChoices.Count);
                Assert.AreEqual(MapNodeType.Boss, controller.CurrentChoices[0].NodeType);
                Assert.IsTrue(controller.TrySelectChoice(controller.CurrentChoices[0].NodeId, out MapNodeData bossNode));
                Assert.AreEqual(MapNodeType.Boss, bossNode.NodeType);
                Assert.IsTrue(controller.CompleteCurrentNode());
                Assert.IsTrue(controller.IsRunCompleted);
                Assert.AreEqual(3, controller.ClearedNodes.Count);
            }
        }

        // ==================================================================
        // Part 2: 独立页面基座与互斥路由
        // ==================================================================

        [Test]
        public void Presenter_StartStepChoiceRun_RoutesToNextNodeChoice_HidesBattleHud_ThenBattleRestoresHud()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenterWithHeader(
                    out host, out MainBattleView mainView, out GameObject headerText);

                var enteredNodes = new List<MapNodeData>();
                presenter.StepChoiceNodeEntered += n => enteredNodes.Add(n);

                NextNodeChoiceConfig cfg = NextNodeChoiceConfig.Default.WithSeed(12345);
                presenter.StartStepChoiceRun(cfg);

                Assert.IsTrue(presenter.IsStepChoiceMode);
                Assert.IsFalse(presenter.IsNodeMapMode);
                Assert.IsNotNull(presenter.RunStepController);
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                Assert.IsNotNull(presenter.NextNodeChoicePage);
                Assert.IsTrue(presenter.NextNodeChoicePage.IsVisible);
                Assert.IsFalse(presenter.RewardPage.IsVisible);
                Assert.IsFalse(presenter.EventPage.IsVisible);
                Assert.IsFalse(presenter.ShopPage.IsVisible);
                Assert.IsFalse(presenter.RestPage.IsVisible);
                Assert.AreEqual(1, presenter.NextNodeChoicePage.RenderedChoiceCount);

                string header = presenter.NextNodeChoicePage.HeaderText;
                Assert.AreEqual("第 1 / 6 层 | 选择下一站", header);
                StringAssert.DoesNotContain("R6", header);
                StringAssert.DoesNotContain("关", header);
                Assert.IsFalse(mainView.IsBattleSceneHudVisible, "NextNodeChoice page must hide battle HUD.");
                Assert.IsFalse(headerText.activeSelf, "R6 header must be hidden on NextNodeChoice page.");

                Assert.IsFalse(presenter.TrySelectNextNodeChoice("INVALID_NODE"));
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);

                MapNodeData startNode = presenter.RunStepController.CurrentChoices[0];
                Assert.AreEqual("L0_N0", startNode.NodeId);
                Assert.IsTrue(presenter.TrySelectNextNodeChoice("L0_N0"));
                Assert.AreEqual(1, enteredNodes.Count);
                Assert.AreEqual("L0_N0", enteredNodes[0].NodeId);
                Assert.AreEqual(SessionPageType.Battle, presenter.ActivePage);
                Assert.IsTrue(mainView.IsBattleSceneHudVisible, "Battle page must restore battle HUD visibility.");
                Assert.IsTrue(headerText.activeSelf);
                Assert.IsFalse(presenter.NextNodeChoicePage.IsVisible);
                Assert.IsNotNull(presenter.ActiveMapBattleContext);
                Assert.AreEqual("L0_N0", presenter.ActiveMapBattleContext.NodeId);
                Assert.AreEqual(startNode.BattleSeed, presenter.ActiveMapBattleContext.BattleSeed);
                Assert.IsFalse(presenter.ActiveMapBattleContext.IsBoss);

                Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                Assert.AreEqual(1, presenter.RunStepController.NextLayerIndex);
                Assert.IsTrue(presenter.NextNodeChoicePage.IsVisible);
                Assert.AreEqual("第 2 / 6 层 | 选择下一站", presenter.NextNodeChoicePage.HeaderText);
                Assert.GreaterOrEqual(presenter.NextNodeChoicePage.RenderedChoiceCount, 2);
                Assert.LessOrEqual(presenter.NextNodeChoicePage.RenderedChoiceCount, 3);
                Assert.IsFalse(mainView.IsBattleSceneHudVisible);
                Assert.IsFalse(headerText.activeSelf);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void Presenter_IndependentNonCombatPages_HideBattleHud_ShowLayerAndNodeName_WithoutR6_AndAdvance()
        {
            var cases = new[]
            {
                (NodeType: MapNodeType.Event, Page: SessionPageType.Event, Title: "事件节点"),
                (NodeType: MapNodeType.Reward, Page: SessionPageType.Reward, Title: "奖励节点"),
                (NodeType: MapNodeType.Shop, Page: SessionPageType.Shop, Title: "商店节点"),
                (NodeType: MapNodeType.Rest, Page: SessionPageType.Rest, Title: "休整节点")
            };

            foreach ((MapNodeType nodeType, SessionPageType expectedPage, string expectedTitle) in cases)
            {
                GameObject host = null;
                try
                {
                    GameSessionPresenter presenter = CreatePresenterWithHeader(
                        out host, out MainBattleView mainView, out GameObject headerText);

                    presenter.StartStepChoiceRun(CreateForcedTypeConfig(77, nodeType));
                    Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);

                    Assert.IsTrue(presenter.TrySelectNextNodeChoice("L0_N0"));
                    Assert.AreEqual(SessionPageType.Battle, presenter.ActivePage);
                    Assert.IsTrue(mainView.IsBattleSceneHudVisible);

                    Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
                    Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                    Assert.AreEqual("第 2 / 6 层 | 选择下一站", presenter.NextNodeChoicePage.HeaderText);

                    MapNodeData targetNode = presenter.RunStepController.CurrentChoices
                        .FirstOrDefault(n => n.NodeType == nodeType);
                    Assert.IsNotNull(targetNode, $"Forced config must offer {nodeType} at layer 1.");
                    Assert.AreEqual(1, targetNode.LayerIndex);

                    var placeholderEntered = new List<MapNodeData>();
                    presenter.MapPlaceholderNodeEntered += n => placeholderEntered.Add(n);

                    Assert.IsTrue(presenter.TrySelectNextNodeChoice(targetNode.NodeId));
                    Assert.AreEqual(expectedPage, presenter.ActivePage);
                    Assert.AreEqual(nodeType, presenter.ActiveMapNode.NodeType);
                    Assert.AreEqual(targetNode.NodeId, presenter.ActiveMapNode.NodeId);
                    Assert.IsFalse(mainView.IsBattleSceneHudVisible,
                        $"{expectedPage} page must hide the battle HUD.");
                    Assert.IsFalse(headerText.activeSelf,
                        $"{expectedPage} page must not leave the battle title (第 1 关 | R6) visible.");
                    Assert.IsFalse(presenter.NextNodeChoicePage.IsVisible, "Only one top-level page may be visible.");

                    if (nodeType != MapNodeType.Reward)
                    {
                        Assert.AreEqual(1, placeholderEntered.Count);
                        Assert.AreEqual(targetNode.NodeId, placeholderEntered[0].NodeId);
                    }

                    string header;
                    Button continueButton = null;

                    switch (nodeType)
                    {
                        case MapNodeType.Event:
                            Assert.IsTrue(presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.RewardPage.IsVisible);
                            Assert.IsFalse(presenter.ShopPage.IsVisible);
                            Assert.IsFalse(presenter.RestPage.IsVisible);
                            header = presenter.EventPage.HeaderText;
                            Assert.AreEqual($"第 2 / 6 层 | {expectedTitle}", header);
                            StringAssert.DoesNotContain("R6", header);
                            StringAssert.DoesNotContain("关", header);
                            Assert.AreEqual(3, presenter.EventPage.OptionButtonCount);
                            Assert.IsTrue(presenter.EventPage.TryGetOptionButton(0, out Button eventOption));
                            eventOption.onClick.Invoke();
                            StringAssert.Contains("已选择事件分支 1", presenter.EventPage.EventBodyText);
                            Assert.IsFalse(eventOption.interactable, "Event options must disable after a choice.");
                            continueButton = presenter.EventPage.ContinueButton;
                            break;

                        case MapNodeType.Reward:
                            Assert.IsTrue(presenter.RewardPage.IsVisible);
                            Assert.IsFalse(presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.ShopPage.IsVisible);
                            Assert.IsFalse(presenter.RestPage.IsVisible);
                            header = presenter.RewardPage.HeaderText;
                            Assert.AreEqual($"第 2 / 6 层 | {expectedTitle}", header);
                            StringAssert.DoesNotContain("R6", header);
                            StringAssert.DoesNotContain("关", header);
                            Assert.IsNotNull(presenter.PendingRewardBundle);
                            Assert.AreEqual(MapNodeType.Reward, presenter.PendingRewardBundle.NodeType);
                            Assert.Greater(presenter.PendingRewardBundle.BuffChoices.Count, 0);
                            Assert.AreEqual(presenter.PendingRewardBundle.BuffChoices.Count, presenter.RewardPage.RenderedChoiceCount);

                            BuffSystem buffSystem = GetPrivateField<BuffSystem>(presenter, "_buffSystem");
                            int buffsBefore = buffSystem.ActiveBuffs.Count;
                            string chosenBuffId = presenter.PendingRewardBundle.BuffChoices[0].BuffId;
                            Assert.IsTrue(presenter.RewardPage.TryGetBuffButton(chosenBuffId, out Button buffButton));
                            buffButton.onClick.Invoke();
                            Assert.AreEqual(buffsBefore + 1, buffSystem.ActiveBuffs.Count,
                                "Claiming a reward buff must apply the permanent buff.");
                            continueButton = null; // 已通过 Buff 卡片领取并推进
                            break;

                        case MapNodeType.Shop:
                            Assert.IsTrue(presenter.ShopPage.IsVisible);
                            Assert.IsFalse(presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.RewardPage.IsVisible);
                            Assert.IsFalse(presenter.RestPage.IsVisible);
                            header = presenter.ShopPage.HeaderText;
                            Assert.AreEqual($"第 2 / 6 层 | {expectedTitle}", header);
                            StringAssert.DoesNotContain("R6", header);
                            StringAssert.DoesNotContain("关", header);
                            Assert.AreEqual(3, presenter.ShopPage.ItemSlotCount);
                            Assert.IsTrue(presenter.ShopPage.CurrencyText.Contains("120"));
                            Assert.IsTrue(presenter.ShopPage.TryGetItemButton(0, out Button itemButton));
                            itemButton.onClick.Invoke();
                            Assert.IsTrue(presenter.ShopPage.CurrencyText.Contains("70"),
                                "Buying the first shop slot should reduce placeholder currency by 50.");
                            continueButton = presenter.ShopPage.ContinueButton;
                            break;

                        default:
                            Assert.IsTrue(presenter.RestPage.IsVisible);
                            Assert.IsFalse(presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.RewardPage.IsVisible);
                            Assert.IsFalse(presenter.ShopPage.IsVisible);
                            header = presenter.RestPage.HeaderText;
                            Assert.AreEqual($"第 2 / 6 层 | {expectedTitle}", header);
                            StringAssert.DoesNotContain("R6", header);
                            StringAssert.DoesNotContain("关", header);
                            Assert.IsNotNull(presenter.RestPage.HealButton);
                            Assert.IsNotNull(presenter.RestPage.EnhanceButton);
                            continueButton = presenter.RestPage.ContinueButton;
                            break;
                    }

                    if (continueButton != null)
                    {
                        Assert.IsNotNull(continueButton);
                        Assert.IsTrue(continueButton.interactable);
                        continueButton.onClick.Invoke();
                    }

                    Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                    Assert.AreEqual(2, presenter.RunStepController.ClearedNodes.Count);
                    Assert.AreEqual(2, presenter.RunStepController.NextLayerIndex);
                    Assert.IsTrue(presenter.NextNodeChoicePage.IsVisible);
                    Assert.AreEqual("第 3 / 6 层 | 选择下一站", presenter.NextNodeChoicePage.HeaderText);
                    Assert.IsFalse(mainView.IsBattleSceneHudVisible);
                    Assert.IsFalse(headerText.activeSelf);
                    Assert.IsFalse(presenter.EventPage.IsVisible);
                    Assert.IsFalse(presenter.RewardPage.IsVisible);
                    Assert.IsFalse(presenter.ShopPage.IsVisible);
                    Assert.IsFalse(presenter.RestPage.IsVisible);
                }
                finally
                {
                    DestroySafe(host);
                }
            }
        }

        [Test]
        public void Presenter_RewardPage_SkipButton_AdvancesNodeWithoutBuff()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenterWithHeader(
                    out host, out MainBattleView mainView, out GameObject headerText);

                presenter.StartStepChoiceRun(CreateForcedTypeConfig(88, MapNodeType.Reward));
                Assert.IsTrue(presenter.TrySelectNextNodeChoice("L0_N0"));
                Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());

                MapNodeData rewardNode = presenter.RunStepController.CurrentChoices
                    .FirstOrDefault(n => n.NodeType == MapNodeType.Reward);
                Assert.IsNotNull(rewardNode);
                Assert.IsTrue(presenter.TrySelectNextNodeChoice(rewardNode.NodeId));
                Assert.AreEqual(SessionPageType.Reward, presenter.ActivePage);
                Assert.IsFalse(mainView.IsBattleSceneHudVisible);
                Assert.IsFalse(headerText.activeSelf);

                BuffSystem buffSystem = GetPrivateField<BuffSystem>(presenter, "_buffSystem");
                int buffsBefore = buffSystem.ActiveBuffs.Count;
                Assert.IsNotNull(presenter.RewardPage.SkipButton);
                presenter.RewardPage.SkipButton.onClick.Invoke();

                Assert.AreEqual(buffsBefore, buffSystem.ActiveBuffs.Count, "Skip reward must not add a buff.");
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                Assert.AreEqual(2, presenter.RunStepController.ClearedNodes.Count);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Part 3: 元素枚举、词条与单位附着
        // ==================================================================

        [Test]
        public void ElementType_EnumValues_ChineseMapping_AndValidation()
        {
            Assert.AreEqual(0, (int)ElementType.None);
            Assert.AreEqual(1, (int)ElementType.Hydro);
            Assert.AreEqual(2, (int)ElementType.Pyro);
            Assert.AreEqual(3, (int)ElementType.Anemo);
            Assert.AreEqual(4, (int)ElementType.Electro);
            Assert.AreEqual(5, (int)ElementType.Cryo);
            Assert.AreEqual(6, (int)ElementType.Dendro);
            Assert.AreEqual(7, (int)ElementType.Geo);

            Assert.AreEqual("无", ElementTypeUtility.FormatDisplayName(ElementType.None));
            Assert.AreEqual("无", ElementTypeUtility.FormatDisplayName((ElementType)99));

            foreach ((string chinese, ElementType element) in SevenElements)
            {
                Assert.IsTrue(ElementTypeUtility.IsDefined(element), "Element must be defined: " + element);
                Assert.IsTrue(ElementTypeUtility.IsAttachable(element), "Element must be attachable: " + element);
                Assert.AreEqual(chinese, ElementTypeUtility.FormatDisplayName(element));
                Assert.IsTrue(ElementTypeUtility.TryParseChinese(chinese, out ElementType parsed));
                Assert.AreEqual(element, parsed);
                Assert.IsTrue(ElementTypeUtility.TryParseChinese(" " + chinese + " ", out ElementType trimmedParsed));
                Assert.AreEqual(element, trimmedParsed);
                Assert.DoesNotThrow(() => ElementTypeUtility.Validate(element, nameof(element)));
            }

            Assert.IsTrue(ElementTypeUtility.IsDefined(ElementType.None));
            Assert.IsFalse(ElementTypeUtility.IsAttachable(ElementType.None));
            Assert.IsFalse(ElementTypeUtility.IsDefined((ElementType)(-1)));
            Assert.IsFalse(ElementTypeUtility.IsDefined((ElementType)8));
            Assert.IsFalse(ElementTypeUtility.IsAttachable((ElementType)8));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementTypeUtility.Validate((ElementType)8, "element"));
            Assert.Throws<ArgumentOutOfRangeException>(() => ElementTypeUtility.Validate((ElementType)(-1), "element"));

            Assert.IsFalse(ElementTypeUtility.TryParseChinese(null, out ElementType noneFromNull));
            Assert.AreEqual(ElementType.None, noneFromNull);
            Assert.IsFalse(ElementTypeUtility.TryParseChinese("   ", out ElementType noneFromWhitespace));
            Assert.AreEqual(ElementType.None, noneFromWhitespace);
            Assert.IsFalse(ElementTypeUtility.TryParseChinese("无", out ElementType noneFromChineseNone));
            Assert.AreEqual(ElementType.None, noneFromChineseNone);
            Assert.IsFalse(ElementTypeUtility.TryParseChinese("光", out ElementType noneFromUnknown));
            Assert.AreEqual(ElementType.None, noneFromUnknown);
        }

        [Test]
        public void KeywordCatalog_RegistersElementAttach_AndParserParsesSevenElementsWithoutBreakingNumericTokens()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            KeywordTextParser parser = new KeywordTextParser(catalog);

            Assert.AreEqual(68, catalog.Count);
            Assert.AreEqual("kw_element_attach", KeywordEffectIds.ElementAttach);
            Assert.IsTrue(catalog.TryGetById("kw_element_attach", out KeywordDefinition attachDef));
            Assert.AreEqual("元素附着", attachDef.DisplayName);
            Assert.AreEqual(KeywordCategory.Special, attachDef.Category);
            Assert.IsFalse(attachDef.IsStackable);
            StringAssert.Contains("元素转化", attachDef.ShortDescription);
            Assert.IsTrue(catalog.TryGetByDisplayName("元素附着", out KeywordDefinition byName));
            Assert.AreSame(attachDef, byName);

            // T28.1：无后缀【元素附着】为合法词条令牌，旧写法【元素附着-X】不再解析为词条
            const string attachSource = "攻击造成伤害并【元素附着】，随后触发其他效果。";
            KeywordParseResult attachParsed = parser.Parse(attachSource, maxExpandDepth: 0);
            Assert.AreEqual(attachSource, attachParsed.OriginalText);
            Assert.AreEqual(attachSource, string.Concat(attachParsed.Tokens.Select(t => t.Text)));
            Assert.AreEqual(1, attachParsed.Keywords.Count);
            Assert.AreEqual("kw_element_attach", attachParsed.Keywords[0].Id);
            Assert.IsTrue(parser.HasElementAttachmentKeyword(attachSource));

            foreach ((string chinese, ElementType expected) in SevenElements)
            {
                string legacyToken = $"【元素附着-{chinese}】";
                KeywordParseResult legacyParsed = parser.Parse(legacyToken, maxExpandDepth: 0);
                Assert.AreEqual(0, legacyParsed.Keywords.Count, "旧写法不应被解析为合法词条：" + legacyToken);
                Assert.IsFalse(parser.TryExtractElementAttachment(legacyToken, out _));

                string convertToken = $"【元素转化-{chinese}】";
                string convertSource = $"攻击前自身获得{convertToken}，随后触发其他效果。";
                KeywordParseResult convertParsed = parser.Parse(convertSource, maxExpandDepth: 0);
                Assert.AreEqual(convertSource, convertParsed.OriginalText);
                Assert.AreEqual(convertSource, string.Concat(convertParsed.Tokens.Select(t => t.Text)));
                Assert.AreEqual(1, convertParsed.Keywords.Count, "Expected one keyword for " + convertToken);
                Assert.AreEqual("kw_element_convert", convertParsed.Keywords[0].Id);

                KeywordTextToken keywordToken = convertParsed.Tokens.Single(t => t.IsKeyword);
                Assert.AreEqual(convertToken, keywordToken.Text);
                Assert.AreEqual("kw_element_convert", keywordToken.Keyword.Id);
                Assert.AreEqual(expected, keywordToken.ElementValue);
                Assert.IsTrue(keywordToken.HasElementValue);
                Assert.IsNull(keywordToken.NumericValue);
                Assert.AreEqual(chinese, keywordToken.RawValueSuffix);
                Assert.IsTrue(keywordToken.HasValueSuffix);

                Assert.IsTrue(parser.TryParseSingleToken(convertToken, out KeywordTextToken single));
                Assert.AreEqual(expected, single.ElementValue);
                Assert.AreEqual("kw_element_convert", single.Keyword.Id);

                Assert.IsTrue(parser.TryExtractElementConvert(convertSource, out ElementType extracted));
                Assert.AreEqual(expected, extracted);
            }

            // 既有整数/百分比令牌解析保持兼容，且可与【元素附着】/【元素转化-火】混合解析。
            const string mixed = "获得【护盾-400】并【攻击提升-16%】，同时【元素附着】与【元素转化-火】。";
            KeywordParseResult mixedResult = parser.Parse(mixed, maxExpandDepth: 0);
            Assert.AreEqual(mixed, string.Concat(mixedResult.Tokens.Select(t => t.Text)));
            Assert.AreEqual(4, mixedResult.Keywords.Count);
            KeywordTextToken shieldToken = mixedResult.Tokens.Single(t => t.IsKeyword && t.Keyword.Id == "kw_shield");
            Assert.AreEqual(400, shieldToken.NumericValue);
            Assert.AreEqual("400", shieldToken.RawValueSuffix);
            Assert.IsFalse(shieldToken.HasElementValue);
            Assert.AreEqual(ElementType.None, shieldToken.ElementValue);
            KeywordTextToken atkToken = mixedResult.Tokens.Single(t => t.IsKeyword && t.Keyword.Id == "kw_atk_up");
            Assert.AreEqual(16, atkToken.NumericValue);
            Assert.IsFalse(atkToken.HasElementValue);
            KeywordTextToken convertHitToken = mixedResult.Tokens.Single(t => t.IsKeyword && t.Keyword.Id == "kw_element_convert");
            Assert.AreEqual(ElementType.Pyro, convertHitToken.ElementValue);
            Assert.IsNull(convertHitToken.NumericValue);

            // 未知元素后缀不应被误识别为元素词条，原文保留。
            const string invalidElement = "无效令牌【元素转化-光】保持原样";
            KeywordParseResult invalidResult = parser.Parse(invalidElement, maxExpandDepth: 0);
            Assert.AreEqual(0, invalidResult.Keywords.Count);
            Assert.IsFalse(invalidResult.Tokens.Any(t => t.IsKeyword));
            Assert.AreEqual(invalidElement, string.Concat(invalidResult.Tokens.Select(t => t.Text)));
            Assert.IsFalse(parser.TryExtractElementConvert(invalidElement, out ElementType invalidExtracted));
            Assert.AreEqual(ElementType.None, invalidExtracted);
            Assert.IsFalse(parser.TryExtractElementConvert("【护盾-400】", out ElementType noElement));
            Assert.AreEqual(ElementType.None, noElement);
            Assert.IsFalse(parser.TryExtractElementConvert(null, out ElementType nullElement));
            Assert.AreEqual(ElementType.None, nullElement);
        }

        [Test]
        public void CharacterModels_DefaultElementNone_AndOptionalElementRoundTrip()
        {
            CharacterDefinition defaultDef = CharacterDefinition.CreateDps(
                unitId: "T20_DEF_DEFAULT",
                displayName: "默认元素",
                title: "测试",
                rarity: RarityTier.OneStar,
                maxHp: 100,
                attack: 20,
                defense: 5,
                speed: 10,
                basicAttackName: "射击",
                basicAttackDescription: "普通攻击",
                ultimateName: "齐射",
                ultimateDescription: "大招",
                passivePersistentLayer: "【伤害提升-10】",
                passiveTriggerLayer: "无");
            Assert.AreEqual(ElementType.None, defaultDef.Element);

            CharacterDefinition pyroDef = CharacterDefinition.CreateDps(
                unitId: "T20_DEF_PYRO",
                displayName: "火元素",
                title: "测试",
                rarity: RarityTier.TwoStar,
                maxHp: 100,
                attack: 20,
                defense: 5,
                speed: 10,
                basicAttackName: "射击",
                basicAttackDescription: "普通攻击",
                ultimateName: "齐射",
                ultimateDescription: "大招",
                passivePersistentLayer: "【伤害提升-10】",
                passiveTriggerLayer: "无",
                element: ElementType.Pyro);
            Assert.AreEqual(ElementType.Pyro, pyroDef.Element);
            Assert.AreEqual(ElementType.Pyro, pyroDef.WithRarity(RarityTier.ThreeStar).Element,
                "WithRarity must preserve element.");
            Assert.AreEqual(ElementType.Pyro, pyroDef.WithStats(110, 22, 6, 11).Element,
                "WithStats must preserve element.");
            CharacterDefinition geoDef = pyroDef.WithElement(ElementType.Geo);
            Assert.AreEqual(ElementType.Geo, geoDef.Element);
            Assert.AreEqual(ElementType.Pyro, pyroDef.Element, "WithElement must not mutate original definition.");

            UnitTemplate template = pyroDef.ToUnitTemplate();
            Assert.AreEqual(ElementType.Pyro, template.Element);
            CharacterProfile profile = pyroDef.ToCharacterProfile();
            Assert.AreEqual(ElementType.Pyro, profile.Element);

            UnitTemplate defaultTemplate = new UnitTemplate("T20_TPL_DEFAULT", RoleType.DPS, 100, 20, 5, 10);
            Assert.AreEqual(ElementType.None, defaultTemplate.Element);
            UnitTemplate cryoTemplate = new UnitTemplate("T20_TPL_CRYO", RoleType.DPS, 100, 20, 5, 10, RarityTier.TwoStar, ElementType.Cryo);
            Assert.AreEqual(ElementType.Cryo, cryoTemplate.Element);
            Assert.AreEqual(RarityTier.TwoStar, cryoTemplate.Rarity);

            CharacterProfile defaultProfile = new CharacterProfile(
                displayName: "默认档案",
                title: "测试",
                basicAttackName: "攻击",
                basicAttackDescription: "普通攻击",
                ultimateName: "大招",
                ultimateDescription: "终结技");
            Assert.AreEqual(ElementType.None, defaultProfile.Element);
            CharacterProfile anemoProfile = new CharacterProfile(
                displayName: "风档案",
                title: "测试",
                basicAttackName: "攻击",
                basicAttackDescription: "普通攻击",
                ultimateName: "大招",
                ultimateDescription: "终结技",
                rarity: RarityTier.ThreeStar,
                element: ElementType.Anemo);
            Assert.AreEqual(ElementType.Anemo, anemoProfile.Element);
            Assert.AreEqual(RarityTier.ThreeStar, anemoProfile.Rarity);

            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterProfile(
                "非法元素", "测试", "攻击", "普攻", "大招", "终结技", element: (ElementType)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnitTemplate(
                "T20_TPL_BAD", RoleType.DPS, 100, 20, 5, 10, RarityTier.OneStar, (ElementType)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => CharacterDefinition.CreateDps(
                "T20_DEF_BAD", "非法", "测试", RarityTier.OneStar, 100, 20, 5, 10,
                "攻击", "普攻", "大招", "终结技", "被动", "无", element: (ElementType)(-1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => pyroDef.WithElement((ElementType)8));
        }

        [Test]
        public void CharacterBase_ApplyAndClearElementAttachment_TracksStateAndEvents_WithoutReactions()
        {
            CharacterProfile profile = CreateProfile(element: ElementType.Pyro);
            CharacterBase unit = CreateUnit("T20_ATTACH_UNIT", RoleType.DPS, TeamSide.Player, 1, maxHp: 120, profile: profile);

            Assert.AreEqual(ElementType.Pyro, unit.Element, "Unit innate element must come from profile.");
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            int initialHp = unit.CurrentHp;
            int initialMaxHp = unit.MaxHp;

            var changes = new List<(ElementType Previous, ElementType Current)>();
            unit.ElementAttachmentChanged += (_, previous, current) => changes.Add((previous, current));

            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(ElementType.Pyro, unit.Element, "Attachment must not overwrite innate element.");
            Assert.AreEqual(1, changes.Count);
            Assert.AreEqual((ElementType.None, ElementType.Hydro), changes[0]);
            Assert.AreEqual(initialHp, unit.CurrentHp, "T20 attachment must not deal reaction damage.");
            Assert.AreEqual(initialMaxHp, unit.MaxHp);

            // 重复施加同一元素不重复触发事件。
            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(1, changes.Count);

            // None 不覆盖也不清空已有附着。
            unit.ApplyElementAttachment(ElementType.None);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(1, changes.Count);

            // 切换新元素：事件携带前后值。
            unit.ApplyElementAttachment(ElementType.Electro);
            Assert.AreEqual(ElementType.Electro, unit.AttachedElement);
            Assert.AreEqual(2, changes.Count);
            Assert.AreEqual((ElementType.Hydro, ElementType.Electro), changes[1]);

            // 非法枚举抛异常且不污染状态。
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyElementAttachment((ElementType)99));
            Assert.AreEqual(ElementType.Electro, unit.AttachedElement);
            Assert.AreEqual(2, changes.Count);

            // 显式清空：触发事件，再次清空不重复触发。
            unit.ClearElementAttachment();
            Assert.AreEqual(ElementType.None, unit.AttachedElement);
            Assert.AreEqual(3, changes.Count);
            Assert.AreEqual((ElementType.Electro, ElementType.None), changes[2]);
            unit.ClearElementAttachment();
            Assert.AreEqual(3, changes.Count);

            // 再次附着后阵亡：ClampHp 清理附着并触发事件；阵亡单位不再接受附着。
            // T21.1：冰/风/岩不再允许直接附着，改用草元素验证附着与阵亡清理。
            unit.ApplyElementAttachment(ElementType.Electro);
            Assert.AreEqual(ElementType.Electro, unit.AttachedElement);
            Assert.AreEqual(4, changes.Count);
            unit.ApplyElementAttachment(ElementType.Cryo);
            Assert.AreEqual(ElementType.Electro, unit.AttachedElement, "Cryo must not overwrite existing attachment.");
            unit.ApplyElementAttachment(ElementType.Anemo);
            unit.ApplyElementAttachment(ElementType.Geo);
            Assert.AreEqual(ElementType.Electro, unit.AttachedElement);
            Assert.AreEqual(4, changes.Count);
            unit.ApplyElementAttachment(ElementType.Dendro);
            Assert.AreEqual(ElementType.Dendro, unit.AttachedElement);
            Assert.AreEqual(5, changes.Count);
            unit.TakeDamage(unit.MaxHp);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(ElementType.None, unit.AttachedElement, "Death must clear attached element.");
            Assert.AreEqual(6, changes.Count);
            Assert.AreEqual((ElementType.Dendro, ElementType.None), changes[5]);

            unit.ApplyElementAttachment(ElementType.Hydro);
            Assert.AreEqual(ElementType.None, unit.AttachedElement, "Dead units must ignore element attachment.");
            Assert.AreEqual(6, changes.Count);

            // 默认构造（profile 无元素）时天生元素与附着均为 None。
            CharacterBase plain = CreateUnit("T20_PLAIN_UNIT", RoleType.Balanced, TeamSide.Player, 1, maxHp: 100);
            Assert.AreEqual(ElementType.None, plain.Element);
            Assert.AreEqual(ElementType.None, plain.AttachedElement);
        }

        [Test]
        public void BattlePipeline_AttackWithElement_AttachesTarget_AndPassesThroughEventAndActionLog()
        {
            // 基线：未设置任何元素标记时，事件/战报默认 AttachedElement.None 且不附加元素标签。
            CharacterBase baselineAttacker = CreateUnit("T20_BASE_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 300, atk: 20, def: 0, spd: 10);
            CharacterBase baselineTarget = CreateUnit("T20_BASE_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 5, def: 0, spd: 1);
            BattlePipeline baselinePipeline = CreateDeterministicPipeline();
            baselinePipeline.Initialize(new ICharacterBase[] { baselineAttacker }, new ICharacterBase[] { baselineTarget });
            Assert.IsTrue(baselinePipeline.StepRound());
            BattleCombatEvent baselineEvent = baselinePipeline.CombatEvents.First(e => e.AttackerId == "T20_BASE_ATK");
            Assert.AreEqual(ElementType.None, baselineEvent.AttachedElement);
            Assert.IsFalse(baselineEvent.TriggerTags.Any(t => t.StartsWith("元素附着", StringComparison.Ordinal)));
            Assert.AreEqual(ElementType.None, baselineTarget.AttachedElement);
            BattleActionRecord baselineRecord = baselinePipeline.ActionLog.First(a => a.ActorId == "T20_BASE_ATK");
            Assert.AreEqual(ElementType.None, baselineRecord.AttachedElement);

            // 设置临时攻击元素标记：命中后更新目标附着并透传事件/战报/标签，不改变伤害。
            CharacterBase attacker = CreateUnit("T20_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 300, atk: 20, def: 0, spd: 10);
            CharacterBase target = CreateUnit("T20_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 5, def: 0, spd: 1);
            BattlePipeline pipeline = CreateDeterministicPipeline();

            Assert.Throws<ArgumentException>(() => pipeline.SetUnitAttackElement("  ", ElementType.Hydro));
            Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.SetUnitAttackElement("T20_ATK", (ElementType)99));

            pipeline.SetUnitAttackElement("T20_ATK", ElementType.Hydro);
            var targetChanges = new List<(ElementType Previous, ElementType Current)>();
            var attachedWhenActed = new List<ElementType>();
            target.ElementAttachmentChanged += (_, previous, current) => targetChanges.Add((previous, current));
            pipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "T20_ATK", StringComparison.Ordinal))
                {
                    attachedWhenActed.Add(target.AttachedElement);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent hydroEvent = pipeline.CombatEvents.First(e => e.AttackerId == "T20_ATK");
            Assert.AreEqual(ElementType.Hydro, hydroEvent.AttachedElement);
            Assert.IsTrue(hydroEvent.TriggerTags.Contains("元素附着-水"));
            BattleActionRecord hydroRecord = pipeline.ActionLog.First(a => a.ActorId == "T20_ATK");
            Assert.AreEqual(ElementType.Hydro, hydroRecord.AttachedElement);
            Assert.IsTrue(hydroRecord.TriggerTags.Contains("元素附着-水"));
            Assert.AreEqual(ElementType.Hydro, attachedWhenActed[0], "Hydro is attached during the round.");
            Assert.AreEqual(ElementType.None, target.AttachedElement, "T21.1 full round end clears attachments.");
            Assert.AreEqual(2, targetChanges.Count);
            Assert.AreEqual((ElementType.None, ElementType.Hydro), targetChanges[0]);
            Assert.AreEqual((ElementType.Hydro, ElementType.None), targetChanges[1]);

            Assert.AreEqual(baselineEvent.FinalAmount, hydroEvent.FinalAmount,
                "T20 must not implement element reactions or alter damage.");
            Assert.AreEqual(1, pipeline.CombatEvents.Count(e => e.AttackerId == "T20_ATK"),
                "Attaching an element must not emit extra reaction events.");

            // 第二轮切换为火元素：显式关闭 T21 元素反应，验证纯附着覆盖（回合中途），随后大回合结束清空。
            pipeline.SetElementReactionsEnabled(false);
            Assert.IsFalse(pipeline.EnableElementReactions);
            pipeline.SetUnitAttackElement("T20_ATK", ElementType.Pyro);
            Assert.IsTrue(pipeline.StepRound());
            BattleCombatEvent pyroEvent = pipeline.CombatEvents.Where(e => e.AttackerId == "T20_ATK").Skip(1).First();
            Assert.AreEqual(ElementType.Pyro, pyroEvent.AttachedElement);
            Assert.IsTrue(pyroEvent.TriggerTags.Contains("元素附着-火"));
            Assert.AreEqual(ElementType.Pyro, attachedWhenActed[1], "Pyro overwrites during round 2.");
            Assert.AreEqual(ElementType.None, target.AttachedElement, "Full round end clears Pyro.");
            Assert.AreEqual(baselineEvent.FinalAmount, pyroEvent.FinalAmount);
            Assert.AreEqual(4, targetChanges.Count);
            Assert.AreEqual((ElementType.None, ElementType.Pyro), targetChanges[2]);
            Assert.AreEqual((ElementType.Pyro, ElementType.None), targetChanges[3]);

            // 清除临时标记后攻击不再携带元素；目标在完整大回合口径下已清空，不残留旧附着。
            pipeline.ClearUnitAttackElements();
            Assert.IsTrue(pipeline.StepRound());
            BattleCombatEvent noElementEvent = pipeline.CombatEvents.Where(e => e.AttackerId == "T20_ATK").Skip(2).First();
            Assert.AreEqual(ElementType.None, noElementEvent.AttachedElement);
            Assert.IsFalse(noElementEvent.TriggerTags.Any(t => t.StartsWith("元素附着", StringComparison.Ordinal)));
            Assert.AreEqual(ElementType.None, attachedWhenActed[2]);
            Assert.AreEqual(ElementType.None, target.AttachedElement, "No attack element and no prior attachment.");

            // 技能描述中的【元素附着】：按角色 EffectiveElement（原生雷元素）在命中时附着雷元素。
            CharacterProfile electroProfile = CreateProfile(
                basicAttackDescription: "造成伤害并【元素附着】。",
                ultimateDescription: "终结技【元素附着】。",
                element: ElementType.Electro);
            CharacterBase skillAttacker = CreateUnit("T20_SKILL_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 300, atk: 20, def: 0, spd: 10, profile: electroProfile);
            CharacterBase skillTarget = CreateUnit("T20_SKILL_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 5, def: 0, spd: 1);
            BattlePipeline skillPipeline = CreateDeterministicPipeline();
            ElementType skillAttachedMidRound = ElementType.None;
            skillPipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "T20_SKILL_ATK", StringComparison.Ordinal))
                {
                    skillAttachedMidRound = skillTarget.AttachedElement;
                }
            };
            skillPipeline.Initialize(new ICharacterBase[] { skillAttacker }, new ICharacterBase[] { skillTarget });
            Assert.IsTrue(skillPipeline.StepRound());
            BattleCombatEvent electroEvent = skillPipeline.CombatEvents.First(e => e.AttackerId == "T20_SKILL_ATK");
            Assert.AreEqual(ElementType.Electro, electroEvent.AttachedElement);
            Assert.AreEqual(ElementType.Electro, skillAttachedMidRound);
            Assert.IsTrue(electroEvent.TriggerTags.Contains("元素附着-雷"));
            Assert.AreEqual(ElementType.None, skillTarget.AttachedElement, "Full round end clears Electro.");

            // 角色天生元素兜底：无技能词条与临时标记时使用 CharacterBase.Element。
            CharacterProfile pyroProfile = CreateProfile(element: ElementType.Pyro);
            CharacterBase innateAttacker = CreateUnit("T20_INNATE_ATK", RoleType.DPS, TeamSide.Player, 1, maxHp: 300, atk: 20, def: 0, spd: 10, profile: pyroProfile);
            CharacterBase innateTarget = CreateUnit("T20_INNATE_TGT", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, atk: 5, def: 0, spd: 1);
            BattlePipeline innatePipeline = CreateDeterministicPipeline();
            ElementType innateAttachedMidRound = ElementType.None;
            innatePipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, "T20_INNATE_ATK", StringComparison.Ordinal))
                {
                    innateAttachedMidRound = innateTarget.AttachedElement;
                }
            };
            innatePipeline.Initialize(new ICharacterBase[] { innateAttacker }, new ICharacterBase[] { innateTarget });
            Assert.IsTrue(innatePipeline.StepRound());
            BattleCombatEvent innateEvent = innatePipeline.CombatEvents.First(e => e.AttackerId == "T20_INNATE_ATK");
            Assert.AreEqual(ElementType.Pyro, innateEvent.AttachedElement);
            Assert.AreEqual(ElementType.Pyro, innateAttachedMidRound);
            Assert.IsTrue(innateEvent.TriggerTags.Contains("元素附着-火"));
            Assert.AreEqual(ElementType.None, innateTarget.AttachedElement, "Full round end clears innate Pyro attachment.");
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

        private static BattlePipeline CreateDeterministicPipeline()
        {
            return new BattlePipeline(
                config: null,
                targetSelector: null,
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
            ElementType element = ElementType.None)
        {
            return new CharacterProfile(
                displayName: "T20测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: basicAttackDescription,
                ultimateName: "测试大招",
                ultimateDescription: ultimateDescription,
                element: element);
        }

        private static string SnapshotChoices(IReadOnlyList<MapNodeData> choices)
        {
            var sb = new StringBuilder();
            if (choices != null)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    MapNodeData node = choices[i];
                    if (node == null)
                    {
                        sb.Append("<null>;");
                        continue;
                    }

                    sb.Append(node.NodeId).Append('|')
                        .Append(node.LayerIndex).Append('|')
                        .Append(node.ColumnIndex).Append('|')
                        .Append(node.NormalizedX.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                        .Append((int)node.NodeType).Append('|')
                        .Append(node.BattleSeed).Append(';');
                }
            }

            return sb.ToString();
        }

        /// <summary>仅给指定节点类型权重其余为 0，确保第 2 层候选必含该类型（用于独立页面路由覆盖）。</summary>
        private static NextNodeChoiceConfig CreateForcedTypeConfig(int seed, MapNodeType targetType)
        {
            return new NextNodeChoiceConfig(
                totalLayers: 6,
                minChoicesPerStep: 2,
                maxChoicesPerStep: 3,
                seed: seed,
                battleWeight: targetType == MapNodeType.Battle ? 100 : 0,
                eliteWeight: targetType == MapNodeType.Elite ? 100 : 0,
                eventWeight: targetType == MapNodeType.Event ? 100 : 0,
                rewardWeight: targetType == MapNodeType.Reward ? 100 : 0,
                shopWeight: targetType == MapNodeType.Shop ? 100 : 0,
                restWeight: targetType == MapNodeType.Rest ? 100 : 0,
                guaranteeEventAndRewardBeforeBoss: true,
                ensureCombatOption: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true);
        }

        private static GameSessionPresenter CreatePresenterWithHeader(
            out GameObject host,
            out MainBattleView mainView,
            out GameObject headerText)
        {
            host = new GameObject("T20_GameSessionPresenter_TestHost", typeof(RectTransform));
            mainView = host.AddComponent<MainBattleView>();
            var presenter = host.AddComponent<GameSessionPresenter>();
            SetPrivateField(presenter, "mainBattleView", mainView);

            var headerGo = new GameObject("HeaderStatusText", typeof(RectTransform));
            headerGo.transform.SetParent(host.transform, false);
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI must be available in the editor.");
            Component headerComponent = headerGo.AddComponent(tmpType);
            PropertyInfo textProperty = tmpType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(textProperty, "TMPro.TMP_Text.text property must exist.");
            textProperty.SetValue(headerComponent, "第 1 关 | R6", null);
            SetPrivateField(mainView, "headerStatusText", headerComponent);
            headerText = headerGo;
            return presenter;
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
