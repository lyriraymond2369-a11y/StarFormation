using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T59 综合回归与验收单测：
    /// 1) 设置界面全屏化（SettingsPanelView 展开旧居中弹窗为全屏不透明深海蓝黑覆盖层并保留全部交互）；
    /// 2) 商店开放购买（遗物/模组/维修三类货品真实扣费入账含 targetId==null 随机货品、中排遗物直购与刷新联动）；
    /// 3) 速度词条补齐与硬约束（kw_spd_up / kw_spd_down 仅限 OnBattleStart 参与先手计算，战斗进行中严禁动态获得）；
    /// 4) 群攻多箭头同步命中与扩散等反应特效一次性并发播完（Core ActionBatchId、CollectReplayBatch 与 VFX 同帧批量生成）。
    /// </summary>
    [TestFixture]
    public sealed class T59UiShopSpeedAndBatchVfxTests
    {
        private static readonly string KeywordsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Keywords"));

        private static readonly string ShopRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms", "Shop"));

        // ==================================================================
        // 1. 设置界面全屏化（SettingsPanelView）
        // ==================================================================

        [Test]
        public void T59_01_SettingsPanelView_AppliesFullscreenOpaqueLayout_AndPreservesAllControls()
        {
            var canvasGo = new GameObject("T59_SettingsCanvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                // 模拟 MainBattle.unity 旧居中弹窗层级：SettingsPanel(alpha 0.86) -> OuterFrame(1600x968) -> InnerCard(1596x964) -> 4 Regions
                var panelGo = new GameObject("SettingsPanel", typeof(RectTransform), typeof(Image));
                panelGo.transform.SetParent(canvasGo.transform, false);
                panelGo.GetComponent<Image>().color = new Color(0.059f, 0.090f, 0.165f, 0.86f);
                panelGo.SetActive(false);

                var outerFrameGo = new GameObject("OuterFrame", typeof(RectTransform), typeof(Image));
                outerFrameGo.transform.SetParent(panelGo.transform, false);
                RectTransform outerRect = outerFrameGo.GetComponent<RectTransform>();
                outerRect.anchorMin = new Vector2(0f, 1f);
                outerRect.anchorMax = new Vector2(0f, 1f);
                outerRect.anchoredPosition = new Vector2(160f, -116f);
                outerRect.sizeDelta = new Vector2(1600f, 968f);

                var innerCardGo = new GameObject("InnerCard", typeof(RectTransform), typeof(Image));
                innerCardGo.transform.SetParent(outerFrameGo.transform, false);
                RectTransform innerRect = innerCardGo.GetComponent<RectTransform>();
                innerRect.anchorMin = new Vector2(0f, 1f);
                innerRect.anchorMax = new Vector2(0f, 1f);
                innerRect.anchoredPosition = new Vector2(2f, -2f);
                innerRect.sizeDelta = new Vector2(1596f, 964f);

                var topBarGo = new GameObject("TopBar", typeof(RectTransform), typeof(Image));
                topBarGo.transform.SetParent(innerCardGo.transform, false);
                Button closeBtn = CreateTestButton("CloseButton", topBarGo.transform);

                var leftTabsGo = new GameObject("LeftTabs", typeof(RectTransform));
                leftTabsGo.transform.SetParent(innerCardGo.transform, false);
                Button audioTab = CreateTestButton("AudioTab", leftTabsGo.transform);
                Button displayTab = CreateTestButton("DisplayTab", leftTabsGo.transform);
                Button battleTab = CreateTestButton("BattleTab", leftTabsGo.transform);

                var contentGo = new GameObject("ContentArea", typeof(RectTransform));
                contentGo.transform.SetParent(innerCardGo.transform, false);
                var audioSection = new GameObject("AudioSection", typeof(RectTransform));
                audioSection.transform.SetParent(contentGo.transform, false);
                var displaySection = new GameObject("DisplaySection", typeof(RectTransform));
                displaySection.transform.SetParent(contentGo.transform, false);
                var battleSection = new GameObject("BattleSection", typeof(RectTransform));
                battleSection.transform.SetParent(contentGo.transform, false);

                var bottomBarGo = new GameObject("BottomBar", typeof(RectTransform), typeof(Image));
                bottomBarGo.transform.SetParent(innerCardGo.transform, false);
                Button resetBtn = CreateTestButton("ResetButton", bottomBarGo.transform);
                Button saveBtn = CreateTestButton("SaveButton", bottomBarGo.transform);

                SettingsPanelView view = panelGo.AddComponent<SettingsPanelView>();
                SetPrivateField(view, "panelRoot", panelGo);
                SetPrivateField(view, "closeButton", closeBtn);
                SetPrivateField(view, "audioTabButton", audioTab);
                SetPrivateField(view, "displayTabButton", displayTab);
                SetPrivateField(view, "battleTabButton", battleTab);
                SetPrivateField(view, "audioSectionRoot", audioSection);
                SetPrivateField(view, "displaySectionRoot", displaySection);
                SetPrivateField(view, "battleSectionRoot", battleSection);
                SetPrivateField(view, "resetDefaultButton", resetBtn);
                SetPrivateField(view, "saveAndApplyButton", saveBtn);

                GameSettings savedSettings = null;
                int closeCount = 0;
                view.SaveRequested += s => savedSettings = s;
                view.CloseRequested += () => closeCount++;

                view.Open(GameSettings.Default.WithBattleSpeed(2), SettingsTab.Display);

                Assert.IsTrue(view.IsVisible);
                Assert.IsTrue(view.IsFullscreenLayoutApplied);
                Assert.AreEqual(SettingsTab.Display, view.ActiveTab);
                Assert.IsFalse(audioSection.activeSelf);
                Assert.IsTrue(displaySection.activeSelf);
                Assert.IsFalse(battleSection.activeSelf);

                // 全屏覆盖与不透明深海蓝黑背景校验
                RectTransform panelRect = panelGo.GetComponent<RectTransform>();
                Assert.AreEqual(Vector2.zero, panelRect.anchorMin);
                Assert.AreEqual(Vector2.one, panelRect.anchorMax);
                Assert.AreEqual(Vector2.zero, panelRect.offsetMin);
                Assert.AreEqual(Vector2.zero, panelRect.offsetMax);
                Assert.GreaterOrEqual(panelGo.GetComponent<Image>().color.a, 0.99f, "全屏设置背景必须不透明，避免透出背后主界面文字。");
                Assert.IsTrue(panelGo.GetComponent<Image>().raycastTarget);

                // 外壳与内卡已展开为全屏，不再是 1600x968 居中弹窗
                Assert.AreEqual(Vector2.zero, outerRect.anchorMin);
                Assert.AreEqual(Vector2.one, outerRect.anchorMax);
                Assert.AreEqual(Vector2.zero, innerRect.anchorMin);
                Assert.AreEqual(Vector2.one, innerRect.anchorMax);

                // 左侧标签切换、恢复默认、保存并应用与关闭按钮逻辑均完好
                battleTab.onClick.Invoke();
                Assert.AreEqual(SettingsTab.Battle, view.ActiveTab);
                Assert.IsTrue(battleSection.activeSelf);

                resetBtn.onClick.Invoke();
                Assert.AreEqual(GameSettings.Default.BattleSpeedMultiplier, view.CurrentDraft.BattleSpeedMultiplier);

                saveBtn.onClick.Invoke();
                Assert.IsNotNull(savedSettings);
                Assert.AreEqual(GameSettings.Default.BattleSpeedMultiplier, savedSettings.BattleSpeedMultiplier);

                closeBtn.onClick.Invoke();
                Assert.AreEqual(1, closeCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        // ==================================================================
        // 2. 商店开放购买（遗物 / 模组 / 维修 + 中排遗物直购 + 刷新同步）
        // ==================================================================

        [Test]
        public void T59_02_ShopPurchase_AllThreeCategoriesDeductAndGrantRealEffects_AndSyncUi()
        {
            RoomDatabase roomDb = RoomDatabaseJsonLoader.LoadFromDirectory(ShopRoomsDirectory, "*.json", recursive: false);
            Assert.IsTrue(roomDb.TryGetRoom("ROOM_SHP_星尘补给市集", out RoomDefinition marketRoom));

            var controller = new ShopRoomController(marketRoom);
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(2026));
            var relicInventory = new RelicInventory();
            var rng = new SeededRandomSource(2026);

            var woundedAlly = new CharacterBase(
                RoleType.Tank,
                TeamSide.Player,
                slotIndex: 1,
                randomSource: new SeededRandomSource(7),
                instanceId: "p_shop_tank",
                maxHpOverride: 200,
                attackOverride: 20,
                defenseOverride: 10,
                speedOverride: 10);
            woundedAlly.TakeDamage(100);
            Assert.AreEqual(100, woundedAlly.CurrentHp);

            int currency = 300;
            var party = new ICharacterBase[] { woundedAlly };

            // 1) 回血/维修货品：扣 40 星尘并恢复 30% 最大生命（+60 HP）
            ShopPurchaseResult healRes = controller.TryPurchase(
                "OFFER_HEAL_PACK",
                ref currency,
                party,
                NarrativeEvaluationContext.Empty,
                buffSystem,
                relicInventory,
                RelicCatalog.Default,
                rng);
            Assert.IsTrue(healRes.Success, healRes.Message);
            Assert.AreEqual(40, healRes.CurrencySpent);
            Assert.AreEqual(260, currency);
            Assert.AreEqual(60, healRes.TotalHealed);
            Assert.AreEqual(160, woundedAlly.CurrentHp);
            Assert.AreEqual(1, controller.GetRemainingStock("OFFER_HEAL_PACK"));

            // 2) 词条/模组货品（targetId == null 随机模组）：扣 65 星尘并真实入账 BuffSystem
            ShopPurchaseResult buffRes = controller.TryPurchase(
                "OFFER_BUFF_SAMPLE",
                ref currency,
                party,
                NarrativeEvaluationContext.Empty,
                buffSystem,
                relicInventory,
                RelicCatalog.Default,
                rng);
            Assert.IsTrue(buffRes.Success, buffRes.Message);
            Assert.AreEqual(65, buffRes.CurrencySpent);
            Assert.AreEqual(195, currency);
            Assert.AreEqual(1, buffSystem.ActiveBuffs.Count, "购买随机模组必须真实入账到 BuffSystem。");
            Assert.IsFalse(string.IsNullOrWhiteSpace(buffRes.GrantedTargetId));
            Assert.AreEqual(0, controller.GetRemainingStock("OFFER_BUFF_SAMPLE"));

            // 3) 遗物货品（targetId == null 随机遗物）：扣 110 星尘并真实入账 RelicInventory（仅 1★/2★）
            ShopPurchaseResult relicRes = controller.TryPurchase(
                "OFFER_RELIC_SAMPLE",
                ref currency,
                party,
                NarrativeEvaluationContext.Empty,
                buffSystem,
                relicInventory,
                RelicCatalog.Default,
                rng);
            Assert.IsTrue(relicRes.Success, relicRes.Message);
            Assert.AreEqual(110, relicRes.CurrencySpent);
            Assert.AreEqual(85, currency);
            Assert.AreEqual(1, relicInventory.Count, "购买随机遗物必须真实入账到 RelicInventory。");
            Assert.IsFalse(string.IsNullOrWhiteSpace(relicRes.GrantedTargetId));
            Assert.AreNotEqual(RarityTier.ThreeStar, relicInventory.OwnedRelics[0].Rarity, "常规商店随机遗物严禁泄漏 3★ 遗物。");

            // 4) 中排陈列遗物直购（1★=75 星尘）
            RelicDefinition oneStarRelic = RelicCatalog.Default.GetByRarity(RarityTier.OneStar)
                .First(r => !relicInventory.Contains(r.RelicId));
            ShopPurchaseResult directRelicRes = controller.TryPurchaseDirectRelic(oneStarRelic, ref currency, relicInventory);
            Assert.IsTrue(directRelicRes.Success, directRelicRes.Message);
            Assert.AreEqual(75, directRelicRes.CurrencySpent);
            Assert.AreEqual(10, currency);
            Assert.IsTrue(relicInventory.Contains(oneStarRelic.RelicId));

            // 重复购买同一遗物拦截 + 3★ 遗物常规商店拦截
            int richCurrency = 500;
            ShopPurchaseResult dupRes = controller.TryPurchaseDirectRelic(oneStarRelic, ref richCurrency, relicInventory);
            Assert.IsFalse(dupRes.Success);
            Assert.AreEqual(ShopPurchaseFailureKind.AlreadyOwned, dupRes.FailureKind);

            RelicDefinition threeStarRelic = RelicCatalog.Default.GetByRarity(RarityTier.ThreeStar)[0];
            ShopPurchaseResult threeStarRes = controller.TryPurchaseDirectRelic(threeStarRelic, ref richCurrency, relicInventory);
            Assert.IsFalse(threeStarRes.Success);
            Assert.AreEqual(ShopPurchaseFailureKind.ConditionNotMet, threeStarRes.FailureKind);

            // 5) ShopPageView 交互事件接线（主货架点击、中排遗物直购点击、刷新点击）
            var host = new GameObject("T59_ShopViewHost", typeof(RectTransform));
            try
            {
                ShopPageView view = host.AddComponent<ShopPageView>();
                int clickedSlot = -1;
                RelicDefinition clickedFeaturedRelic = null;
                int refreshClicks = 0;
                view.ItemPurchaseRequested += idx => clickedSlot = idx;
                view.FeaturedRelicPurchaseRequested += r => clickedFeaturedRelic = r;
                view.RefreshRequested += () => refreshClicks++;

                var uiItems = new[]
                {
                    new ShopPageView.ShopItemSlotData("战地维修包", 40, "回血 30%", 2),
                    new ShopPageView.ShopItemSlotData("未解锁特供", 50, "需特定角色", 1, null, null, canPurchase: false, unpurchasableReason: "需要霜星天鹅")
                };
                var featured = new[] { oneStarRelic };
                view.RenderShop(1, 6, null, placeholderCurrency: 120, items: uiItems, featuredRelics: featured);
                view.UpdateRefreshCost(25);

                Assert.IsTrue(view.TryGetItemButton(0, out Button buyBtn0));
                Assert.IsTrue(buyBtn0.interactable);
                buyBtn0.onClick.Invoke();
                Assert.AreEqual(0, clickedSlot);

                Assert.IsTrue(view.TryGetItemButton(1, out Button lockedBtn1));
                Assert.IsFalse(lockedBtn1.interactable, "条件未满足的商品按钮应置灰不可交互。");

                Assert.IsTrue(view.TryGetFeaturedRelicButton(0, out Button featuredBtn));
                Assert.IsTrue(featuredBtn.interactable);
                featuredBtn.onClick.Invoke();
                Assert.AreEqual(oneStarRelic.RelicId, clickedFeaturedRelic?.RelicId);

                Assert.IsNotNull(view.RefreshButton);
                Assert.IsTrue(view.RefreshButton.interactable);
                view.RefreshButton.onClick.Invoke();
                Assert.AreEqual(1, refreshClicks);

                // 标记已持有后，中排遗物按钮自动禁点
                view.UpdateFeaturedRelicStates(id => id == oneStarRelic.RelicId);
                Assert.IsFalse(featuredBtn.interactable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ==================================================================
        // 3. 速度词条补齐（kw_spd_down）与仅限 OnBattleStart 硬约束
        // ==================================================================

        [Test]
        public void T59_03_SpeedKeywords_ApplyAtBattleStartOnly_AndBlockedDuringActiveCombat()
        {
            // 词条目录 / 磁盘 JSON / 效果常量 / 审计器全链路核验
            KeywordCatalog builtIn = KeywordCatalog.CreateDefault();
            KeywordCatalog disk = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(70, builtIn.Count);
            Assert.AreEqual(70, disk.Count);

            Assert.AreEqual("kw_spd_down", KeywordEffectIds.SpeedDown);
            Assert.IsTrue(builtIn.TryGetById("kw_spd_down", out KeywordDefinition builtInDef));
            Assert.IsTrue(disk.TryGetById("kw_spd_down", out KeywordDefinition diskDef));
            Assert.AreEqual("速度降低", builtInDef.DisplayName);
            Assert.AreEqual(builtInDef.DisplayName, diskDef.DisplayName);
            Assert.AreEqual(KeywordCategory.Control, builtInDef.Category);
            Assert.AreEqual("速度降低 4 点", builtInDef.FormatDescription(4));
            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword(KeywordEffectIds.SpeedDown));

            // 1) 开战阶段（OnBattleStart, round 0）施加【速度降低-6】压低敌方速度并翻转先手为 Player
            var slowEnemyRelic = new RelicDefinition(
                relicId: "test_relic_spd_down_start",
                displayName: "开战减速测试遗物",
                description: "战斗开始时，使敌方全体获得【速度降低-6】。",
                effectTag: "【速度降低-6】",
                rarity: RarityTier.OneStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "e_start_spd_down",
                        trigger: CombatTriggerTiming.OnBattleStart,
                        targetScope: CombatTargetSelector.AllAliveEnemies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【速度降低-6】",
                        value: 6)
                });

            CharacterBase ally = CreateUnit("p_spd_t59", TeamSide.Player, 1, maxHp: 150, attack: 25, defense: 8, speed: 10);
            CharacterBase enemy = CreateUnit("e_spd_t59", TeamSide.Enemy, 1, maxHp: 150, attack: 25, defense: 8, speed: 14);

            var pipeline = new BattlePipeline(GameConfig.Default);
            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { slowEnemyRelic });

            Assert.AreEqual(8, enemy.Speed, "OnBattleStart 【速度降低-6】 应将敌方速度从 14 降至 8。");
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover, "开战减速使敌方总速低于我方，应立即刷新先手为 Player。");

            // 2) 战斗进行中（非 OnBattleStart / round >= 1）直接调用 CombatEffectExecutor 施加【速度提升】/【速度降低】必须被拦截并产出告警
            var diagnostics = new List<string>();
            int appliedCallbackCount = 0;
            var midCombatContext = new CombatEffectContext(
                timing: CombatTriggerTiming.OnFullRoundStart,
                roundIndex: 1,
                sourceUnit: ally,
                attacker: ally,
                targetUnit: ally,
                primaryTarget: ally,
                playerUnits: new ICharacterBase[] { ally },
                enemyUnits: new ICharacterBase[] { enemy },
                diagnosticSink: diagnostics.Add);

            int allySpdBefore = ally.Speed;
            int enemySpdBefore = enemy.Speed;

            bool upHandled = CombatEffectExecutor.ApplyKeywordStatus(
                new ICharacterBase[] { ally },
                "【速度提升-10】",
                10,
                midCombatContext,
                (_, _, _, _) => appliedCallbackCount++);
            bool downHandled = CombatEffectExecutor.ApplyKeywordStatus(
                new ICharacterBase[] { enemy },
                "【速度降低-5】",
                5,
                midCombatContext,
                (_, _, _, _) => appliedCallbackCount++);

            Assert.IsTrue(upHandled);
            Assert.IsTrue(downHandled);
            Assert.AreEqual(0, appliedCallbackCount, "战斗进行中不得触发速度词条生效回调。");
            Assert.AreEqual(allySpdBefore, ally.Speed, "战斗进行中【速度提升】不得修改单位速度。");
            Assert.AreEqual(enemySpdBefore, enemy.Speed, "战斗进行中【速度降低】不得修改单位速度。");
            Assert.AreEqual(2, diagnostics.Count, "战斗进行中非法施加【速度提升】/【速度降低】应记录诊断告警。");

            // 3) 遗物配置为回合内/受击/行动后获得速度词条时，RelicEffectDispatcher 拦截注册并记录告警，整场战斗速度与先手不发生动态篡改
            var illegalMidBattleRelic = new RelicDefinition(
                relicId: "test_relic_illegal_mid_spd",
                displayName: "非法局内增速测试遗物",
                description: "测试约束：禁止在受击或回合开始获得速度词条。",
                effectTag: "【速度提升-8】",
                rarity: RarityTier.OneStar,
                triggerEffects: new[]
                {
                    new RelicEffectEntry(
                        effectId: "e_round_spd_up",
                        trigger: CombatTriggerTiming.OnFullRoundStart,
                        targetScope: CombatTargetSelector.AllAliveAllies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【速度提升-8】",
                        value: 8),
                    new RelicEffectEntry(
                        effectId: "e_hit_spd_down",
                        trigger: CombatTriggerTiming.OnAfterDamaged,
                        targetScope: CombatTargetSelector.AllAliveEnemies,
                        effectType: RelicEffectType.ApplyKeywordStatus,
                        keywordToken: "【速度降低-8】",
                        value: 8)
                });

            var bus = new CombatEffectHookBus();
            var dispatcher = new RelicEffectDispatcher();
            IReadOnlyList<string> registered = dispatcher.RegisterRelics(bus, new[] { illegalMidBattleRelic });
            Assert.AreEqual(0, registered.Count, "非 OnBattleStart 的速度词条遗物钩子应被拦截，不予注册。");
            Assert.AreEqual(2, dispatcher.Diagnostics.Count);

            CharacterBase ally2 = CreateUnit("p_spd2", TeamSide.Player, 1, maxHp: 200, attack: 20, defense: 8, speed: 10);
            CharacterBase enemy2 = CreateUnit("e_spd2", TeamSide.Enemy, 1, maxHp: 200, attack: 20, defense: 8, speed: 15);
            var pipeline2 = new BattlePipeline(GameConfig.Default);
            pipeline2.Initialize(
                new ICharacterBase[] { ally2 },
                new ICharacterBase[] { enemy2 },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { illegalMidBattleRelic });
            Assert.AreEqual(TeamSide.Enemy, pipeline2.FirstMover);
            pipeline2.StepRound();
            Assert.AreEqual(10, ally2.Speed, "第 1 回合结束后我方速度不得被局内速度词条篡改。");
            Assert.AreEqual(15, enemy2.Speed, "第 1 回合结束后敌方速度不得被局内速度词条篡改。");
            Assert.AreEqual(TeamSide.Enemy, pipeline2.FirstMover, "战斗进行中先手阵营不得被局内速度词条篡改。");
        }

        // ==================================================================
        // 4. 群攻多箭头同步命中 & 扩散特效一次性并发播完
        // ==================================================================

        [Test]
        public void T59_04_AoEMultiArrowAndSpreadVfx_BatchEventsAndSpawnSimultaneously()
        {
            // A) 群攻事件批处理：1 名施法者带【群攻-2】打 3 名敌方，应共享同一 ActionBatchId 且被 CollectReplayBatch 聚为单批次
            CharacterBase aoeAttacker = CreateUnit("p_aoe", TeamSide.Player, 1, maxHp: 300, attack: 35, defense: 10, speed: 30);
            CharacterBase e1 = CreateUnit("e_aoe_1", TeamSide.Enemy, 1, maxHp: 300, attack: 10, defense: 5, speed: 5);
            CharacterBase e2 = CreateUnit("e_aoe_2", TeamSide.Enemy, 2, maxHp: 300, attack: 10, defense: 5, speed: 5);
            CharacterBase e3 = CreateUnit("e_aoe_3", TeamSide.Enemy, 3, maxHp: 300, attack: 10, defense: 5, speed: 5);

            var aoePipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(99));
            aoePipeline.SetUnitAoeExtraCount(aoeAttacker.InstanceId, 2);
            aoePipeline.Initialize(new ICharacterBase[] { aoeAttacker }, new ICharacterBase[] { e1, e2, e3 });
            aoePipeline.StepRound();

            List<BattleCombatEvent> aoePrimaryHits = aoePipeline.CombatEvents
                .Where(ev => ev.RoundIndex == 1
                    && ev.AttackerSide == TeamSide.Player
                    && (ev.EventKind == CombatEventKind.Attack || ev.EventKind == CombatEventKind.ZeroDamage)
                    && !ev.IsReactionSecondary)
                .ToList();
            Assert.AreEqual(3, aoePrimaryHits.Count, "群攻-2 应对 3 名敌方各造成 1 次结算。");
            Assert.Greater(aoePrimaryHits[0].ActionBatchId, 0, "多目标群攻应分配正整数 ActionBatchId。");
            Assert.IsTrue(
                aoePrimaryHits.All(h => h.ActionBatchId == aoePrimaryHits[0].ActionBatchId),
                "同一次群攻的全部目标必须共享同一 ActionBatchId。");

            int firstAoeIndex = aoePipeline.CombatEvents.ToList().IndexOf(aoePrimaryHits[0]);
            GameSessionPresenter.BattleReplayBatch aoeBatch =
                GameSessionPresenter.CollectReplayBatch(aoePipeline.CombatEvents, firstAoeIndex);
            Assert.IsTrue(aoeBatch.IsPrimaryAoeBatch);
            Assert.AreEqual(3, aoeBatch.PrimaryAttackIndices.Count, "回放批处理器应一次收集全部 3 个群攻目标同步拉箭。");

            // B) 扩散事件批处理：风攻命中中格火底目标，向前后上下相邻 2 名敌方扩散，副目标共享同一 ActionBatchId 且一次收齐
            CharacterBase anemoActor = CreateUnit("p_swirl", TeamSide.Player, 1, maxHp: 300, attack: 40, defense: 10, speed: 30);
            CharacterBase centerEnemy = CreateUnit("e_center", TeamSide.Enemy, 2, maxHp: 300, attack: 10, defense: 5, speed: 5);
            CharacterBase topNeighbor = CreateUnit("e_top", TeamSide.Enemy, 1, maxHp: 300, attack: 10, defense: 5, speed: 5);
            CharacterBase botNeighbor = CreateUnit("e_bot", TeamSide.Enemy, 3, maxHp: 300, attack: 10, defense: 5, speed: 5);
            CharacterBase midBackNeighbor = CreateUnit("e_mid", TeamSide.Enemy, 5, maxHp: 300, attack: 10, defense: 5, speed: 5);
            // 槽位 2（中行前排）挂火，攻击者放槽位 2 确保优先锁定槽位 2 触发扩散，波及槽位 1 / 3 / 5
            CharacterBase anemoActorMid = CreateUnit("p_swirl_mid", TeamSide.Player, 2, maxHp: 300, attack: 40, defense: 10, speed: 30);
            centerEnemy.ApplyElementAttachment(ElementType.Pyro);

            var swirlPipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(123));
            swirlPipeline.SetUnitAttackElement(anemoActorMid.InstanceId, ElementType.Anemo);
            swirlPipeline.Initialize(
                new ICharacterBase[] { anemoActorMid },
                new ICharacterBase[] { topNeighbor, centerEnemy, botNeighbor, midBackNeighbor });
            swirlPipeline.StepRound();

            List<BattleCombatEvent> swirlSecondaryHits = swirlPipeline.CombatEvents
                .Where(ev => ev.RoundIndex == 1
                    && ev.IsReactionSecondary
                    && ev.ReactionType == ElementReactionType.Swirl
                    && (ev.EventKind == CombatEventKind.Attack || ev.EventKind == CombatEventKind.ZeroDamage))
                .ToList();
            Assert.AreEqual(3, swirlSecondaryHits.Count, "中格扩散应同时波及前上(1)、前下(3)、中排(5) 共 3 名相邻敌方。");
            Assert.Greater(swirlSecondaryHits[0].ActionBatchId, 0);
            Assert.IsTrue(
                swirlSecondaryHits.All(h => h.ActionBatchId == swirlSecondaryHits[0].ActionBatchId),
                "同一次扩散波及的全部副目标必须共享同一 ActionBatchId。");

            int firstSwirlIdx = swirlPipeline.CombatEvents.ToList().IndexOf(swirlSecondaryHits[0]);
            GameSessionPresenter.BattleReplayBatch swirlBatch =
                GameSessionPresenter.CollectReplayBatch(swirlPipeline.CombatEvents, firstSwirlIdx);
            Assert.IsTrue(swirlBatch.IsSecondarySpreadBatch);
            Assert.AreEqual(3, swirlBatch.SecondaryAttackIndices.Count, "扩散回放批处理器应一次收集全部 3 个扩散目标同帧播完。");

            // C) AttackTrajectoryVfx 批量多箭头同帧生成 + ElementReactionVfx 批量扩散波纹同帧生成
            var canvasGo = new GameObject("T59_VfxCanvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                UnitSlotView attackerSlot = CreateSlot(canvasGo.transform, "AttackerSlot", new Vector2(-300f, 0f));
                UnitSlotView t1 = CreateSlot(canvasGo.transform, "TargetSlot1", new Vector2(260f, 160f));
                UnitSlotView t2 = CreateSlot(canvasGo.transform, "TargetSlot2", new Vector2(260f, 0f));
                UnitSlotView t3 = CreateSlot(canvasGo.transform, "TargetSlot3", new Vector2(260f, -160f));

                AttackTrajectoryVfx trajectoryVfx = canvasGo.AddComponent<AttackTrajectoryVfx>();
                IEnumerator routine = trajectoryVfx.PlayBatchTrajectoriesRoutine(
                    attackerSlot,
                    new[] { t1, t2, t3 },
                    AttackTrajectoryStyle.UltimateOrAssist,
                    canvasGo.transform);

                // 首帧步进后，3 条箭头必须同时出现在场上而非串行等待；
                // 若单帧耗时已超过飞行时长，协程可能在首个 MoveNext 内直接完结，但只要批量节点已同帧生成即符合预期。
                routine.MoveNext();
                Assert.AreEqual(3, trajectoryVfx.ActiveNodeCount, "群攻多箭头首帧应同时拉出全部 3 条轨迹。");
                trajectoryVfx.ClearAll();
                Assert.AreEqual(0, trajectoryVfx.ActiveNodeCount);

                ElementReactionVfx reactionVfx = canvasGo.AddComponent<ElementReactionVfx>();
                int spawnedRipples = reactionVfx.PlayBatchSecondaryRipples(
                    new[] { t1, t2, t3 },
                    ElementReactionType.Swirl,
                    canvasGo.transform);
                Assert.AreEqual(3, spawnedRipples);
                Assert.AreEqual(3, reactionVfx.ActiveNodeCount, "扩散批量波纹应一次性同帧生成全部 3 个目标特效。");
                reactionVfx.ClearAll();
                Assert.AreEqual(0, reactionVfx.ActiveNodeCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
            }
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static CharacterBase CreateUnit(
            string id,
            TeamSide side,
            int slotIndex,
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            return new CharacterBase(
                RoleType.Balanced,
                side,
                slotIndex,
                new SeededRandomSource(42),
                id,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);
        }

        private static Button CreateTestButton(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Button>();
        }

        private static UnitSlotView CreateSlot(Transform parent, string name, Vector2 anchoredPos)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = new Vector2(120f, 120f);
            return go.AddComponent<UnitSlotView>();
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Missing private field '{fieldName}' on {target.GetType().Name}.");
            field.SetValue(target, value);
        }
    }
}
