using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T27.1 EditMode 验收测试：敌人详情界面 EnemyDetailPageView 与主战斗界面入口按钮。
    /// 1) Open 默认优先选中 Boss（无 Boss 时按槽位顺位选首个存活敌人）；
    /// 2) SelectUnitById 切换右侧详情并拒绝未知/空白 UnitId；
    /// 3) SwitchTab 四页签互斥切换；
    /// 4) 切换敌人 / SwitchTab / Close 自动清理技能槽悬停浮窗与概念词条浮卡；
    /// 5) MainBattleView.ResolvedEnemyDetailButton 可用且点击会触发 EnemyDetailRequested。
    /// </summary>
    [TestFixture]
    public sealed class T271EnemyDetailPageUiTests
    {
        private static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        private static string CharactersDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        // ==================================================================
        // 1. 默认选中优先级
        // ==================================================================

        [Test]
        public void Open_DefaultSelection_PrefersAliveBoss_OverEarlierNonBoss()
        {
            GameObject host = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out host);
                CharacterProfileCatalog catalog = LoadProfileCatalog();

                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_铁盾哨兵", 1, RoleType.Tank, 145, 20, 12, 8, element: ElementType.Geo),
                    new UnitPlacementInfo("S1_星火射手", 2, RoleType.DPS, 95, 28, 8, 11, element: ElementType.Pyro),
                    new UnitPlacementInfo("BOSS_九重齿轮主脑", 5, RoleType.Balanced, 480, 32, 16, 10, isBoss: true, element: ElementType.Electro)
                };

                view.Open("第 3 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));

                Assert.IsTrue(view.IsVisible, "Open 后敌人详情页应可见。");
                Assert.AreEqual("第 3 关 · 敌方星阵详情", view.CurrentStageTitle);
                Assert.AreEqual(3, view.RenderedEnemyCount);
                Assert.AreEqual("BOSS_九重齿轮主脑", view.SelectedUnitId,
                    "存在 Boss 时必须优先选中 Boss，而不是槽位更靠前的普通敌人。");
                Assert.AreEqual(EnemyDetailPageView.DetailTab.Info, view.CurrentTab);
                StringAssert.Contains("九重齿轮主脑", ReadTextField(view, "_topEnemyNameText"));
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void Open_WithoutBoss_SelectsFirstAliveEnemyBySlotOrder_FallsBackToFirstPlacedWhenAllDead()
        {
            GameObject host = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out host);
                CharacterProfileCatalog catalog = LoadProfileCatalog();

                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_星火射手", 1, RoleType.DPS, 95, 28, 8, 11, currentHp: 0, isAlive: false, element: ElementType.Pyro),
                    new UnitPlacementInfo("S1_齿轮步兵", 4, RoleType.Balanced, 130, 22, 10, 10, element: ElementType.Anemo),
                    new UnitPlacementInfo("S2_脉冲斥候", 7, RoleType.Speedster, 100, 24, 8, 15, element: ElementType.Electro)
                };

                view.Open("第 1 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));

                Assert.AreEqual("S1_齿轮步兵", view.SelectedUnitId,
                    "无 Boss 时应跳过已阵亡的槽位 1，选中首个存活敌人（槽位 4）。");

                var allDead = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_星火射手", 1, RoleType.DPS, 95, 28, 8, 11, currentHp: 0, isAlive: false, element: ElementType.Pyro),
                    new UnitPlacementInfo("S1_齿轮步兵", 4, RoleType.Balanced, 130, 22, 10, 10, currentHp: 0, isAlive: false, element: ElementType.Anemo)
                };

                view.Open("第 1 关 · 敌方星阵详情", allDead, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));
                Assert.AreEqual("S1_星火射手", view.SelectedUnitId,
                    "全部阵亡时兜底选中槽位最靠前的在阵敌人。");
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 2. SelectUnitById 切换右侧详情
        // ==================================================================

        [Test]
        public void SelectUnitById_SwitchesRightDetail_AndRejectsUnknownOrBlankId()
        {
            GameObject host = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out host);
                CharacterProfileCatalog catalog = LoadProfileCatalog();

                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_铁盾哨兵", 1, RoleType.Tank, 145, 20, 12, 8, element: ElementType.Geo, maxUltimatePoints: 3),
                    new UnitPlacementInfo("S2_脉冲斥候", 4, RoleType.Speedster, 100, 24, 8, 15, element: ElementType.Electro, maxUltimatePoints: 5)
                };

                string lastSelected = null;
                view.EnemySelected += id => lastSelected = id;

                view.Open("第 2 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));
                Assert.AreEqual("S1_铁盾哨兵", view.SelectedUnitId);
                StringAssert.Contains("铁盾哨兵·甲", ReadTextField(view, "_topEnemyNameText"));
                StringAssert.Contains("岩", view.DisplayedSpecialElementText);
                StringAssert.Contains("3", view.DisplayedTopStarLawText);

                Assert.IsTrue(view.SelectUnitById("S2_脉冲斥候"), "切换已存在敌人应返回 true。");
                Assert.AreEqual("S2_脉冲斥候", view.SelectedUnitId);
                Assert.AreEqual("S2_脉冲斥候", lastSelected);
                StringAssert.Contains("脉冲斥候·闪", ReadTextField(view, "_topEnemyNameText"));
                StringAssert.Contains("雷", view.DisplayedSpecialElementText);
                StringAssert.Contains("5", view.DisplayedTopStarLawText);
                StringAssert.Contains("速攻被动", view.DisplayedSpecialPassiveText);

                Assert.IsFalse(view.SelectUnitById(null));
                Assert.IsFalse(view.SelectUnitById("   "));
                Assert.IsFalse(view.SelectUnitById("不存在的敌人"));
                Assert.AreEqual("S2_脉冲斥候", view.SelectedUnitId, "无效切换不得改变当前选中目标。");
                Assert.AreEqual("S2_脉冲斥候", lastSelected);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 3. SwitchTab 四页签切换
        // ==================================================================

        [Test]
        public void SwitchTab_CyclesAllFourTabs_WithSingleActiveTabRoot()
        {
            GameObject host = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out host);
                CharacterProfileCatalog catalog = LoadProfileCatalog();

                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_铁盾哨兵", 1, RoleType.Tank, 145, 20, 12, 8, element: ElementType.Geo)
                };

                view.Open("第 1 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));
                Assert.AreEqual(EnemyDetailPageView.DetailTab.Info, view.CurrentTab);
                AssertActiveTabRoot(view, EnemyDetailPageView.DetailTab.Info);

                EnemyDetailPageView.DetailTab[] sequence =
                {
                    EnemyDetailPageView.DetailTab.BaseStats,
                    EnemyDetailPageView.DetailTab.SpecialStats,
                    EnemyDetailPageView.DetailTab.Dossier,
                    EnemyDetailPageView.DetailTab.Info,
                    EnemyDetailPageView.DetailTab.SpecialStats
                };

                foreach (EnemyDetailPageView.DetailTab tab in sequence)
                {
                    view.SwitchTab(tab);
                    Assert.AreEqual(tab, view.CurrentTab);
                    AssertActiveTabRoot(view, tab);
                }
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 4. 自动清理悬停浮窗
        // ==================================================================

        [Test]
        public void SelectingAnotherEnemy_AndSwitchTab_ClearSkillTooltipAndConceptPopup()
        {
            GameObject viewHost = null;
            GameObject tooltipHost = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out viewHost);
                tooltipHost = new GameObject("T271_TooltipHost", typeof(RectTransform));
                UnitHoverTooltipView tooltip = tooltipHost.AddComponent<UnitHoverTooltipView>();
                view.SetHoverTooltipViewIfMissing(tooltip);

                CharacterProfileCatalog catalog = LoadProfileCatalog();
                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_铁盾哨兵", 1, RoleType.Tank, 145, 20, 12, 8, element: ElementType.Geo),
                    new UnitPlacementInfo("S2_脉冲斥候", 4, RoleType.Speedster, 100, 24, 8, 15, element: ElementType.Electro)
                };
                view.Open("第 2 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));

                // 切换敌人：技能槽悬停浮窗 + 概念词条浮卡必须同时被清理
                view.ShowSkillSlotTooltip(EnemyDetailPageView.SkillSlotKind.Passive, new Vector2(120f, 120f));
                view.ShowConceptKeywordTooltip("【星律】", new Vector2(220f, 120f));
                Assert.IsTrue(tooltip.IsVisible, "调用 ShowSkillSlotTooltip 后共享技能浮窗应可见。");
                Assert.IsTrue(view.IsConceptKeywordPopupVisible, "调用 ShowConceptKeywordTooltip 后概念浮卡应可见。");

                Assert.IsTrue(view.SelectUnitById("S2_脉冲斥候"));
                Assert.IsFalse(tooltip.IsVisible, "切换敌人后必须自动隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "切换敌人后必须自动隐藏概念词条浮卡。");

                // 切换页签：技能槽浮窗 + 概念词条浮卡必须同时被清理
                view.ShowSkillSlotTooltip(EnemyDetailPageView.SkillSlotKind.BasicAttack, new Vector2(140f, 140f));
                view.ShowConceptKeywordTooltip("【星御】", new Vector2(240f, 140f));
                Assert.IsTrue(tooltip.IsVisible);
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);

                view.SwitchTab(EnemyDetailPageView.DetailTab.BaseStats);
                Assert.IsFalse(tooltip.IsVisible, "SwitchTab 后必须自动隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "SwitchTab 后必须自动隐藏概念词条浮卡。");
            }
            finally
            {
                DestroySafe(viewHost);
                DestroySafe(tooltipHost);
            }
        }

        [Test]
        public void Close_ClearsSkillTooltipAndConceptPopup()
        {
            GameObject viewHost = null;
            GameObject tooltipHost = null;
            try
            {
                EnemyDetailPageView view = CreateDetailView(out viewHost);
                tooltipHost = new GameObject("T271_TooltipHost_Close", typeof(RectTransform));
                UnitHoverTooltipView tooltip = tooltipHost.AddComponent<UnitHoverTooltipView>();
                view.SetHoverTooltipViewIfMissing(tooltip);

                CharacterProfileCatalog catalog = LoadProfileCatalog();
                var placements = new List<UnitPlacementInfo>
                {
                    new UnitPlacementInfo("S1_铁盾哨兵", 1, RoleType.Tank, 145, 20, 12, 8, element: ElementType.Geo)
                };
                view.Open("第 2 关 · 敌方星阵详情", placements, id => catalog.Resolve(id, RoleType.Balanced, TeamSide.Enemy));

                view.ShowSkillSlotTooltip(EnemyDetailPageView.SkillSlotKind.Ultimate, new Vector2(160f, 160f));
                view.ShowConceptKeywordTooltip("【星频】", new Vector2(260f, 160f));
                Assert.IsTrue(tooltip.IsVisible);
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);

                view.Close();
                Assert.IsFalse(view.IsVisible, "Close 后敌人详情页应不可见。");
                Assert.IsFalse(tooltip.IsVisible, "Close 后必须自动隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "Close 后必须自动隐藏概念词条浮卡。");
            }
            finally
            {
                DestroySafe(viewHost);
                DestroySafe(tooltipHost);
            }
        }

        // ==================================================================
        // 5. MainBattleView.ResolvedEnemyDetailButton
        // ==================================================================

        [Test]
        public void MainBattleView_ResolvedEnemyDetailButton_IsAvailable_AndRaisesEnemyDetailRequested()
        {
            GameObject host = null;
            try
            {
                host = new GameObject("T271_MainBattleView_TestHost", typeof(RectTransform));
                MainBattleView mainView = host.AddComponent<MainBattleView>();
                mainView.InitializeIfNeeded();

                Button detailButton = mainView.ResolvedEnemyDetailButton;
                Assert.IsNotNull(detailButton, "MainBattleView 必须提供可用的敌方详情入口按钮。");
                Assert.IsTrue(detailButton.interactable, "敌方详情按钮应可交互。");
                Assert.IsTrue(detailButton.gameObject.activeSelf, "初始化后敌方详情按钮应处于显示态。");

                int requestCount = 0;
                mainView.EnemyDetailRequested += () => requestCount++;
                detailButton.onClick.Invoke();
                Assert.AreEqual(1, requestCount, "点击敌方详情按钮应触发 EnemyDetailRequested。");

                mainView.SetBattleSceneHudVisible(false);
                Assert.IsFalse(detailButton.gameObject.activeSelf, "战斗场景 HUD 隐藏时敌方详情按钮应同步隐藏。");
                mainView.SetBattleSceneHudVisible(true);
                Assert.IsTrue(detailButton.gameObject.activeSelf, "战斗场景 HUD 恢复时敌方详情按钮应同步显示。");
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 6. 战斗演算阶段禁用并隐藏备战专属入口（角色信息 / 敌方详情）
        // ==================================================================

        [Test]
        public void MainBattleView_CombatHudVisible_HidesAndDisablesPrepOnlyButtons_AndBlocksClickEvents()
        {
            GameObject host = null;
            try
            {
                host = new GameObject("T271_MainBattleView_CombatHudHost", typeof(RectTransform));
                MainBattleView mainView = host.AddComponent<MainBattleView>();
                Button characterButton = CreateButton("Btn_CharacterInfo_Test", host.transform);
                Button enemyButton = CreateButton("Btn_EnemyDetail_Test", host.transform);
                SetPrivateField(mainView, "characterInfoButton", characterButton);
                SetPrivateField(mainView, "enemyDetailButton", enemyButton);
                mainView.InitializeIfNeeded();

                int characterRequests = 0;
                int enemyRequests = 0;
                mainView.CharacterInfoRequested += () => characterRequests++;
                mainView.EnemyDetailRequested += () => enemyRequests++;

                // 备战期：两个入口默认显示且可点击
                Assert.IsTrue(characterButton.gameObject.activeSelf, "备战期角色信息按钮应显示。");
                Assert.IsTrue(characterButton.interactable, "备战期角色信息按钮应可交互。");
                Assert.IsTrue(enemyButton.gameObject.activeSelf, "备战期敌方详情按钮应显示。");
                Assert.IsTrue(enemyButton.interactable, "备战期敌方详情按钮应可交互。");
                characterButton.onClick.Invoke();
                enemyButton.onClick.Invoke();
                Assert.AreEqual(1, characterRequests);
                Assert.AreEqual(1, enemyRequests);

                // 进入战斗演算阶段：隐藏 + 禁用 + 点击不触发事件
                mainView.SetCombatHudVisible(true);
                Assert.IsFalse(characterButton.gameObject.activeSelf, "战斗演算阶段角色信息按钮应隐藏。");
                Assert.IsFalse(characterButton.interactable, "战斗演算阶段角色信息按钮应禁用。");
                Assert.IsFalse(enemyButton.gameObject.activeSelf, "战斗演算阶段敌方详情按钮应隐藏。");
                Assert.IsFalse(enemyButton.interactable, "战斗演算阶段敌方详情按钮应禁用。");
                characterButton.onClick.Invoke();
                enemyButton.onClick.Invoke();
                Assert.AreEqual(1, characterRequests, "战斗演算阶段点击角色信息按钮不得触发事件。");
                Assert.AreEqual(1, enemyRequests, "战斗演算阶段点击敌方详情按钮不得触发事件。");

                // 非战斗态显式禁用
                mainView.SetPrimaryButtonsInteractable(false, false);
                Assert.IsFalse(characterButton.interactable, "SetPrimaryButtonsInteractable(false, false) 后角色信息按钮应禁用。");
                Assert.IsFalse(enemyButton.interactable, "SetPrimaryButtonsInteractable(false, false) 后敌方详情按钮应禁用。");

                // 退出战斗演算并恢复主按钮：两个入口恢复显示与可点击
                mainView.SetCombatHudVisible(false);
                mainView.SetPrimaryButtonsInteractable(true, true);
                Assert.IsTrue(characterButton.gameObject.activeSelf, "退出战斗演算后角色信息按钮应恢复显示。");
                Assert.IsTrue(characterButton.interactable, "退出战斗演算后角色信息按钮应恢复可交互。");
                Assert.IsTrue(enemyButton.gameObject.activeSelf, "退出战斗演算后敌方详情按钮应恢复显示。");
                Assert.IsTrue(enemyButton.interactable, "退出战斗演算后敌方详情按钮应恢复可交互。");
                characterButton.onClick.Invoke();
                enemyButton.onClick.Invoke();
                Assert.AreEqual(2, characterRequests, "恢复备战期后点击角色信息按钮应再次触发事件。");
                Assert.AreEqual(2, enemyRequests, "恢复备战期后点击敌方详情按钮应再次触发事件。");
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void MainBattleView_RuntimeEnemyDetailButton_UnderMainPageRoot_AndFollowsCombatHudVisibility()
        {
            GameObject canvasRoot = null;
            try
            {
                canvasRoot = new GameObject("T271_MainCanvas", typeof(RectTransform), typeof(Canvas));
                GameObject mainPageRoot = new GameObject("MainPageRoot", typeof(RectTransform));
                mainPageRoot.transform.SetParent(canvasRoot.transform, false);
                GameObject combatHudRoot = new GameObject("CombatHudRoot", typeof(RectTransform));
                combatHudRoot.transform.SetParent(mainPageRoot.transform, false);

                GameObject battleHost = new GameObject("T271_MainBattleView_RuntimeHost", typeof(RectTransform));
                battleHost.transform.SetParent(mainPageRoot.transform, false);
                MainBattleView mainView = battleHost.AddComponent<MainBattleView>();
                SetPrivateField(mainView, "combatHudRoot", combatHudRoot);
                mainView.InitializeIfNeeded();

                Button runtimeButton = mainView.ResolvedEnemyDetailButton;
                Assert.IsNotNull(runtimeButton, "未配置 enemyDetailButton 时必须由 EnsureEnemyDetailButton 兜底创建运行时按钮。");
                Assert.AreEqual("Btn_EnemyDetail_Runtime", runtimeButton.gameObject.name);
                Assert.AreEqual(mainPageRoot.transform, runtimeButton.transform.parent,
                    "运行时敌方详情按钮应挂在 MainPageRoot 下，而非 combatHudRoot 下。");
                Assert.AreNotEqual(combatHudRoot.transform, runtimeButton.transform.parent);
                Assert.IsTrue(runtimeButton.gameObject.activeSelf, "备战期运行时敌方详情按钮应显示。");
                Assert.IsTrue(runtimeButton.gameObject.activeInHierarchy, "备战期运行时敌方详情按钮应在层级中处于激活态。");
                Assert.IsTrue(runtimeButton.interactable, "备战期运行时敌方详情按钮应可交互。");
                Assert.IsFalse(combatHudRoot.activeSelf, "备战期 combatHudRoot 应保持关闭，但不应影响 MainPageRoot 下的运行时按钮。");

                int requestCount = 0;
                mainView.EnemyDetailRequested += () => requestCount++;
                runtimeButton.onClick.Invoke();
                Assert.AreEqual(1, requestCount);

                mainView.SetCombatHudVisible(true);
                Assert.IsTrue(combatHudRoot.activeSelf, "战斗演算阶段 combatHudRoot 应开启。");
                Assert.IsFalse(runtimeButton.gameObject.activeSelf, "战斗演算阶段运行时敌方详情按钮应隐藏。");
                Assert.IsFalse(runtimeButton.interactable, "战斗演算阶段运行时敌方详情按钮应禁用。");
                runtimeButton.onClick.Invoke();
                Assert.AreEqual(1, requestCount, "战斗演算阶段点击运行时敌方详情按钮不得触发事件。");

                mainView.SetPrimaryButtonsInteractable(false, false);
                Assert.IsFalse(runtimeButton.interactable, "SetPrimaryButtonsInteractable(false, false) 后运行时敌方详情按钮应禁用。");

                mainView.SetCombatHudVisible(false);
                mainView.SetPrimaryButtonsInteractable(true, true);
                Assert.IsTrue(runtimeButton.gameObject.activeSelf, "退出战斗演算后运行时敌方详情按钮应恢复显示。");
                Assert.IsTrue(runtimeButton.gameObject.activeInHierarchy, "退出战斗演算后运行时敌方详情按钮应恢复层级激活。");
                Assert.IsTrue(runtimeButton.interactable, "退出战斗演算后运行时敌方详情按钮应恢复可交互。");
                runtimeButton.onClick.Invoke();
                Assert.AreEqual(2, requestCount, "退出战斗演算后点击运行时敌方详情按钮应再次触发事件。");
            }
            finally
            {
                DestroySafe(canvasRoot);
            }
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        private static Button CreateButton(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            return go.GetComponent<Button>();
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            field.SetValue(target, value);
        }

        private static EnemyDetailPageView CreateDetailView(out GameObject host)
        {
            host = new GameObject("T271_EnemyDetailPage_TestHost", typeof(RectTransform));
            return host.AddComponent<EnemyDetailPageView>();
        }

        private static CharacterProfileCatalog LoadProfileCatalog()
        {
            CharacterDatabase database = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            return CharacterProfileCatalog.FromDatabase(database);
        }

        private static void AssertActiveTabRoot(EnemyDetailPageView view, EnemyDetailPageView.DetailTab activeTab)
        {
            Assert.AreEqual(activeTab == EnemyDetailPageView.DetailTab.Info, GetPrivateField<GameObject>(view, "_infoTabRoot").activeSelf,
                "Info 页签根节点显隐不正确。");
            Assert.AreEqual(activeTab == EnemyDetailPageView.DetailTab.BaseStats, GetPrivateField<GameObject>(view, "_baseStatsTabRoot").activeSelf,
                "BaseStats 页签根节点显隐不正确。");
            Assert.AreEqual(activeTab == EnemyDetailPageView.DetailTab.SpecialStats, GetPrivateField<GameObject>(view, "_specialStatsTabRoot").activeSelf,
                "SpecialStats 页签根节点显隐不正确。");
            Assert.AreEqual(activeTab == EnemyDetailPageView.DetailTab.Dossier, GetPrivateField<GameObject>(view, "_dossierTabRoot").activeSelf,
                "Dossier 页签根节点显隐不正确。");
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            return (T)field.GetValue(target);
        }

        private static string ReadTextField(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            object textComponent = field.GetValue(target);
            Assert.IsNotNull(textComponent, "Text component is null: " + fieldName);
            PropertyInfo textProperty = textComponent.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(textProperty, "text property missing on " + textComponent.GetType().Name);
            return textProperty.GetValue(textComponent, null) as string ?? string.Empty;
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
