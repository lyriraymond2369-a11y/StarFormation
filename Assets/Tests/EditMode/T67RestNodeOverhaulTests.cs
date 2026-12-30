using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T67 新版休整节点（Rest）免费整备 3 选 1 验收单测：
    /// 1. 3 选 1 免费选项生成（无金币消耗、无回血依赖、兼容 ROOM_RST_星火营地.json）；
    /// 2. 选项 1（星尘补给）固定星尘发放与单次防重复领取；
    /// 3. 选项 2（下场战备增益）注入临时 OnBattleStart 增益（含 kw_spd_up 先手翻盘与增伤）且战后自动清除；
    /// 4. 选项 3a（遗物淬炼）原地强化 1★/2★ 遗物、防二次淬炼并严格排除 3★ 特殊机制遗物；
    /// 5. 选项 3b（免费系列 Buff 抽取）无可用遗物时从常规池抽取并严格隔离 Star3Event / FusionEx；
    /// 6. 选项 3c（无目标安全兜底）无可用遗物且 Buff 池为空/满层时自动发放备选星尘补偿，不报错不卡死；
    /// 7. 角色获取硬锁（CharacterAcquisitionGuard.Rest 强制拦截，绝不修改持有池）；
    /// 8. RestPageView 3 卡渲染与点击事件交互验收。
    /// </summary>
    [TestFixture]
    public sealed class T67RestNodeOverhaulTests
    {
        private static readonly string RestRoomJsonPath =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms", "Rest", "ROOM_RST_星火营地.json"));

        private static readonly string BuffsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Buffs"));

        [Test]
        public void T67_01_GenerateOptions_ProducesThreeFreeTacticalOptionsWithoutHealing()
        {
            Assert.IsTrue(File.Exists(RestRoomJsonPath), $"Rest room JSON missing: {RestRoomJsonPath}");
            string json = File.ReadAllText(RestRoomJsonPath);
            RoomDefinition restRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(json, "ROOM_RST_星火营地.json");

            var controller = new RestRoomController(restRoom);
            IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(
                relicInventory: new RelicInventory(),
                buffSystem: new BuffSystem(Array.Empty<BuffDefinition>(), new SeededRandomSource(67)),
                random: new SeededRandomSource(67));

            Assert.AreEqual(3, options.Count);
            Assert.AreEqual(RestPreparationOptionKind.StardustSupply, options[0].Kind);
            Assert.AreEqual(RestPreparationOptionKind.NextBattlePrepBuff, options[1].Kind);
            Assert.AreEqual(RestPreparationOptionKind.RelicTemperOrBuffDraft, options[2].Kind);

            for (int i = 0; i < options.Count; i++)
            {
                Assert.AreEqual(0, options[i].GoldCost, $"Rest option {i} must be completely free.");
                Assert.IsFalse(options[i].Title.Contains("回复"), "Rest overhaul should not depend on healing.");
                Assert.IsFalse(options[i].Description.Contains("\u25B6"), "Forbidden triangle char detected.");
            }

            Assert.AreEqual(60, options[0].StardustAmount);
            Assert.IsNotNull(options[1].PrepBuff);
            Assert.GreaterOrEqual(options[1].PrepBuff.TriggerEffects.Count, 1);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, options[1].PrepBuff.TriggerEffects[0].Trigger);
        }

        [Test]
        public void T67_02_Option1_StardustSupply_GrantsFixedStardustAndPreventsDoubleClaim()
        {
            var controller = new RestRoomController();
            var prepState = new NextBattlePrepState();
            int currency = 100;

            controller.GenerateOptions(random: new SeededRandomSource(101));
            RestExecutionResult first = controller.ExecuteOption(0, ref currency, prepState);

            Assert.IsTrue(first.Success);
            Assert.AreEqual(RestPreparationOptionKind.StardustSupply, first.ChosenKind);
            Assert.AreEqual(RestRoomController.DefaultStardustSupplyAmount, first.StardustGained);
            Assert.AreEqual(100 + RestRoomController.DefaultStardustSupplyAmount, currency);
            Assert.AreEqual(currency, first.TotalStardust);
            Assert.IsTrue(controller.IsResolved);
            Assert.IsFalse(prepState.HasPendingBuffs);

            int currencyAfterFirst = currency;
            RestExecutionResult second = controller.ExecuteOption(0, ref currency, prepState);
            Assert.IsFalse(second.Success, "Second execution in the same Rest visit must be rejected.");
            Assert.AreEqual(currencyAfterFirst, currency);
        }

        [Test]
        public void T67_03_Option2_NextBattlePrepBuff_AppliesOnBattleStartAndAutoClearsAfterBattle()
        {
            var controller = new RestRoomController();
            var prepState = new NextBattlePrepState();
            int currency = 120;

            IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(random: null);
            Assert.AreEqual(RestPreparationOptionKind.NextBattlePrepBuff, options[1].Kind);

            RestExecutionResult exec = controller.ExecuteOption(1, ref currency, prepState);
            Assert.IsTrue(exec.Success);
            Assert.AreEqual(120, currency, "NextBattlePrepBuff must cost 0 stardust.");
            Assert.IsNotNull(exec.GrantedPrepBuff);
            Assert.IsTrue(prepState.HasPendingBuffs);
            Assert.AreEqual(1, prepState.Count);

            // Battle 1: 玩家基础速度 10 < 敌方 12；注入【速度提升-4】后变为 14 > 12，翻盘夺得先手且获得伤害提升
            var config = new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 4, totalStages: 3, maxRounds: 20);
            ICharacterBase player1 = CreateUnit("P1", TeamSide.Player, slotIndex: 1, hp: 120, atk: 30, def: 5, spd: 10);
            ICharacterBase enemy1 = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, hp: 60, atk: 12, def: 4, spd: 12);

            var pipeline1 = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(6703));

            IReadOnlyList<RelicDefinition> battle1Relics = prepState.BuildEffectiveRelicsForNextBattle(Array.Empty<RelicDefinition>());
            Assert.AreEqual(1, battle1Relics.Count);
            prepState.RegisterAutoClearOnBattleEnded(pipeline1);

            pipeline1.Initialize(new[] { player1 }, new[] { enemy1 }, clearResidualElementalStatuses: true, ownedRelics: battle1Relics);
            Assert.AreEqual(14, player1.Speed, "OnBattleStart 【速度提升-4】 should raise player speed from 10 to 14.");
            Assert.AreEqual(TeamSide.Player, pipeline1.FirstMover, "Speed boost at OnBattleStart must flip FirstMover to Player.");
            Assert.AreEqual(0.10, player1.DamageUpRate, 1e-9, "OnBattleStart 【伤害提升-10】 should increase DamageUpRate by 0.10.");

            BattleResult result1 = pipeline1.RunToEnd();
            Assert.AreEqual(BattleOutcome.PlayerWin, result1.Outcome);
            Assert.IsFalse(prepState.HasPendingBuffs, "Temporary next-battle prep buff must auto-clear on BattleEnded.");
            Assert.AreEqual(0, prepState.Count);

            // Battle 2: 战后已自动清除，第二场战斗不再享受临时加速与先手翻盘
            ICharacterBase player2 = CreateUnit("P2", TeamSide.Player, slotIndex: 1, hp: 120, atk: 30, def: 5, spd: 10);
            ICharacterBase enemy2 = CreateUnit("E2", TeamSide.Enemy, slotIndex: 1, hp: 60, atk: 12, def: 4, spd: 12);
            var pipeline2 = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(6704));

            IReadOnlyList<RelicDefinition> battle2Relics = prepState.BuildEffectiveRelicsForNextBattle(Array.Empty<RelicDefinition>());
            Assert.AreEqual(0, battle2Relics.Count);

            pipeline2.Initialize(new[] { player2 }, new[] { enemy2 }, clearResidualElementalStatuses: true, ownedRelics: battle2Relics);
            Assert.AreEqual(10, player2.Speed, "Second battle must not retain cleared temporary prep speed boost.");
            Assert.AreEqual(TeamSide.Enemy, pipeline2.FirstMover, "Without temporary prep buff, enemy (12 > 10) moves first.");
        }

        [Test]
        public void T67_04_Option3_RelicTemper_UpgradesOneOrTwoStarInPlaceAndExcludesThreeStar()
        {
            RelicCatalog catalog = RelicCatalog.CreateDefault();
            Assert.IsTrue(catalog.TryGetById("relic_star_compass", out RelicDefinition oneStarRelic));
            Assert.IsTrue(catalog.TryGetById("relic_void_pendulum", out RelicDefinition threeStarRelic));

            // 1) 仅持有 3★ 特殊机制遗物时，不可淬炼 3★，必须跳过 3★
            var threeStarOnlyInventory = new RelicInventory();
            Assert.IsTrue(threeStarOnlyInventory.TryAdd(threeStarRelic));
            Assert.IsFalse(RestRelicTemperService.CanTemper(threeStarRelic));
            Assert.AreEqual(0, RestRelicTemperService.GetTemperableRelics(threeStarOnlyInventory).Count);

            // 2) 同时持有 1★ 与 3★ 遗物时，仅淬炼 1★ 遗物
            var inventory = new RelicInventory();
            Assert.IsTrue(inventory.TryAdd(threeStarRelic));
            Assert.IsTrue(inventory.TryAdd(oneStarRelic));

            var controller = new RestRoomController();
            var prepState = new NextBattlePrepState();
            int currency = 80;

            IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(inventory, buffSystem: null, random: new SeededRandomSource(11));
            Assert.AreEqual(RestEnhanceResolutionMode.RelicTempered, options[2].PreviewEnhanceMode);
            Assert.AreEqual("relic_star_compass", options[2].TargetRelicId);

            RestExecutionResult exec = controller.ExecuteOption(2, ref currency, prepState, inventory, buffSystem: null, random: new SeededRandomSource(11));
            Assert.IsTrue(exec.Success);
            Assert.AreEqual(RestEnhanceResolutionMode.RelicTempered, exec.EnhanceMode);
            Assert.IsNotNull(exec.TemperedRelic);
            Assert.AreEqual("relic_star_compass", exec.TemperedRelic.RelicId);
            Assert.AreEqual("星轨罗盘+", exec.TemperedRelic.DisplayName);
            Assert.IsTrue(RestRelicTemperService.IsTempered(exec.TemperedRelic));
            Assert.IsFalse(RestRelicTemperService.CanTemper(exec.TemperedRelic), "Already-tempered relic must not be temperable again.");
            Assert.AreEqual(80, currency, "Relic tempering must cost 0 stardust.");

            // 验证原位替换且数值从 【攻击提升-4】【速度提升-2】 淬炼为 【攻击提升-6】【速度提升-3】
            Assert.AreEqual(2, inventory.Count);
            Assert.IsTrue(inventory.TryGetOwned("relic_star_compass", out RelicDefinition stored));
            Assert.AreSame(exec.TemperedRelic, stored);
            Assert.AreEqual("【攻击提升-6】", stored.TriggerEffects[0].KeywordToken);
            Assert.AreEqual(6.0, stored.TriggerEffects[0].Value.Value, 0.0001);
            Assert.AreEqual("【速度提升-3】", stored.TriggerEffects[1].KeywordToken);
            Assert.AreEqual(3.0, stored.TriggerEffects[1].Value.Value, 0.0001);
            Assert.IsTrue(stored.Description.Contains("【攻击提升-6】"));
            Assert.IsTrue(stored.Description.Contains("【速度提升-3】"));

            // 验证淬炼后的遗物可在 BattlePipeline 实际生效
            var config = new GameConfig(rows: 3, cols: 3, maxDeployedUnits: 4, totalStages: 3, maxRounds: 20);
            ICharacterBase player = CreateUnit("P1", TeamSide.Player, slotIndex: 1, hp: 100, atk: 20, def: 5, spd: 10);
            ICharacterBase enemy = CreateUnit("E1", TeamSide.Enemy, slotIndex: 1, hp: 100, atk: 10, def: 5, spd: 10);
            var pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(9));
            pipeline.Initialize(new[] { player }, new[] { enemy }, clearResidualElementalStatuses: true, ownedRelics: inventory.OwnedRelics);
            Assert.AreEqual(26, player.Attack, "Tempered relic_star_compass+ should apply 【攻击提升-6】.");
            Assert.AreEqual(13, player.Speed, "Tempered relic_star_compass+ should apply 【速度提升-3】.");
        }

        [Test]
        public void T67_05_Option3_NoTemperableRelic_GrantsFreeStandardSeriesBuffAndIsolatesNonStandard()
        {
            Assert.IsTrue(Directory.Exists(BuffsDirectory), $"Buffs directory missing: {BuffsDirectory}");
            IReadOnlyList<BuffDefinition> seriesPool = BuffDatabaseJsonLoader.LoadFromDirectory(BuffsDirectory);
            Assert.GreaterOrEqual(seriesPool.Count, 20, "Expected at least 20 v2 series buffs on disk.");

            bool hasNonStandard = false;
            for (int i = 0; i < seriesPool.Count; i++)
            {
                if (!seriesPool[i].AllowInStandardPool)
                {
                    hasNonStandard = true;
                    break;
                }
            }

            Assert.IsTrue(hasNonStandard, "Pool should include Star3Event / FusionEx entries to validate isolation.");

            var buffSystem = new BuffSystem(seriesPool, new SeededRandomSource(6705));
            var emptyRelics = new RelicInventory();
            var prepState = new NextBattlePrepState();
            int currency = 50;

            var controller = new RestRoomController();
            IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(emptyRelics, buffSystem, new SeededRandomSource(6705));
            Assert.AreEqual(RestEnhanceResolutionMode.FreeSeriesBuffGranted, options[2].PreviewEnhanceMode);

            RestExecutionResult exec = controller.ExecuteOption(2, ref currency, prepState, emptyRelics, buffSystem, new SeededRandomSource(6705));
            Assert.IsTrue(exec.Success);
            Assert.AreEqual(RestEnhanceResolutionMode.FreeSeriesBuffGranted, exec.EnhanceMode);
            Assert.IsFalse(exec.UsedFallbackCompensation);
            Assert.IsNotNull(exec.GrantedBuff);
            Assert.IsTrue(exec.GrantedBuff.IsSeriesBuff);
            Assert.IsTrue(exec.GrantedBuff.AllowInStandardPool, "Rest free buff draw must strictly enforce AllowInStandardPool.");
            Assert.AreNotEqual(BuffTier.Star3Event, exec.GrantedBuff.Tier);
            Assert.AreNotEqual(BuffTier.FusionEx, exec.GrantedBuff.Tier);
            Assert.AreEqual(1, buffSystem.ActiveBuffs.Count);
            Assert.AreEqual(50, currency, "Free series buff draw must cost 0 stardust.");
        }

        [Test]
        public void T67_06_Option3_NoRelicAndNoAvailableBuff_FallsBackToStardustCompensationSafely()
        {
            // 仅含不可入常规池的 3★ Buff（无 1★/2★ 遗物、无常规可抽 Buff）
            var nonStandardOnly = new[]
            {
                BuffDefinition.CreateSeriesBuff(
                    id: "test_star3_only",
                    seriesPoints: new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                    tier: BuffTier.Star3Event,
                    sourceChannel: BuffSourceChannel.Event,
                    allowInStandardPool: false,
                    displayName: "测试事件三星")
            };
            var buffSystem = new BuffSystem(nonStandardOnly, new SeededRandomSource(6706));
            var emptyRelics = new RelicInventory();
            var prepState = new NextBattlePrepState();
            int currency = 30;

            var controller = new RestRoomController();
            IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(emptyRelics, buffSystem, new SeededRandomSource(6706));
            Assert.AreEqual(RestEnhanceResolutionMode.FallbackStardustCompensation, options[2].PreviewEnhanceMode);
            Assert.IsTrue(options[2].UsesFallbackCompensation);

            RestExecutionResult exec = controller.ExecuteOption(2, ref currency, prepState, emptyRelics, buffSystem, new SeededRandomSource(6706));
            Assert.IsTrue(exec.Success);
            Assert.AreEqual(RestEnhanceResolutionMode.FallbackStardustCompensation, exec.EnhanceMode);
            Assert.IsTrue(exec.UsedFallbackCompensation);
            Assert.IsNull(exec.GrantedBuff, "Non-standard Star3Event buff must never be leaked by Rest fallback.");
            Assert.AreEqual(RestRoomController.DefaultFallbackStardustAmount, exec.StardustGained);
            Assert.AreEqual(30 + RestRoomController.DefaultFallbackStardustAmount, currency);
            Assert.AreEqual(0, buffSystem.ActiveBuffs.Count);
        }

        [Test]
        public void T67_07_RestChannel_HardBlocksCharacterAcquisitionViaGuard()
        {
            IReadOnlyList<UnitTemplate> allTemplates = CharacterTemplateCatalog.Default.CreateUnitTemplates();
            Assert.GreaterOrEqual(allTemplates.Count, 2);

            var roster = new SpriteDraftService(new[] { allTemplates[0] }, new SeededRandomSource(6707));
            UnitTemplate candidate = allTemplates[1];
            string capturedDiag = null;

            CharacterAcquisitionDecision evalDecision = RestRoomController.EvaluateCharacterAcquisition(
                candidate.UnitId,
                new[] { allTemplates[0].UnitId });
            Assert.IsFalse(evalDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionSource.Rest, evalDecision.Source);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedRest, evalDecision.DenialReason);

            bool acquired = RestRoomController.TryAcquireCharacterInRest(
                roster,
                candidate,
                out CharacterAcquisitionDecision tryDecision,
                msg => capturedDiag = msg);

            Assert.IsFalse(acquired, "Rest channel must never acquire characters.");
            Assert.IsFalse(tryDecision.IsAllowed);
            Assert.AreEqual(CharacterAcquisitionDenialReason.ChannelLockedRest, tryDecision.DenialReason);
            Assert.AreEqual(1, roster.Roster.Count, "Roster count must remain unchanged after blocked Rest acquisition.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(capturedDiag));
        }

        [Test]
        public void T67_08_RestPageView_RendersThreeInteractiveOptionsAndFiresOptionSelected()
        {
            var go = new GameObject("TestRestPageViewRoot", typeof(RectTransform));
            try
            {
                RestPageView view = go.AddComponent<RestPageView>();
                view.InitializeIfNeeded();

                var controller = new RestRoomController();
                IReadOnlyList<RestPreparationOption> options = controller.GenerateOptions(random: new SeededRandomSource(6708));
                var node = new MapNodeData("L3_N0", layerIndex: 2, columnIndex: 0, normalizedX: 0.5f, nodeType: MapNodeType.Rest, battleSeed: 6708);

                view.RenderRestOptions(layerNumber: 3, totalLayers: 6, node: node, options: options, currentCurrency: 120, roomTitle: "星火营地");

                Assert.IsNotNull(view.HealButton);
                Assert.IsNotNull(view.EnhanceButton);
                Assert.IsNotNull(view.ThirdOptionButton);
                Assert.IsNotNull(view.ContinueButton);
                Assert.IsTrue(view.HealButton.interactable);
                Assert.IsTrue(view.EnhanceButton.interactable);
                Assert.IsTrue(view.ThirdOptionButton.interactable);
                Assert.IsTrue(view.HeaderText.Contains("休整节点"));

                int clickedIndex = -1;
                view.OptionSelected += idx => clickedIndex = idx;
                view.ThirdOptionButton.onClick.Invoke();
                Assert.AreEqual(2, clickedIndex);

                view.SetRestFeedback("> 已完成整备强化", disableActionButtons: true);
                Assert.IsFalse(view.HealButton.interactable);
                Assert.IsFalse(view.EnhanceButton.interactable);
                Assert.IsFalse(view.ThirdOptionButton.interactable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static ICharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slotIndex,
            int hp,
            int atk,
            int def,
            int spd)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slotIndex,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                critDamageBonus: 0.0);
        }
    }
}
