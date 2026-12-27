using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T32.3 验收测试：
    /// 1) CharacterInfoPageView 与 EnemyDetailPageView 的概念词条卡 / 技能浮窗嵌套二级词条卡均不拦截射线，
    ///    且鼠标移出关键词链接、离开技能槽与技能浮窗、切换角色/Tab、关闭页面或 OnDisable 时当帧立即隐藏；
    /// 2) GameSessionPresenter 在大地图（NodeMap）模式下进入 Event / Shop / Rest 节点时，
    ///    正确切入对应独立页面（Event 接入模块化 EventRoomUiAdapter 对话树）且不再弹出占位弹窗，
    ///    点击独立页继续后完成节点并返回刷新后的大地图。
    /// </summary>
    [TestFixture]
    public sealed class T323TooltipAndNodeMapIndependentPagesTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [TearDown]
        public void TearDown()
        {
            RoomDatabase.ResetDefault();
        }

        [Test]
        public void CharacterInfoPage_SecondaryKeywordPopup_IsNonBlocking_AndHidesOnLeaveSwitchAndDisable()
        {
            GameObject canvasGo = null;
            try
            {
                CharacterInfoPageView view = CreateCharacterInfoViewHost(
                    out canvasGo,
                    out UnitHoverTooltipView tooltipView,
                    out Component skillDescText);

                IReadOnlyList<UnitTemplate> roster = CharacterTemplateCatalog.Default.CreateUnitTemplates();
                Assert.GreaterOrEqual(roster.Count, 2, "默认角色目录至少需要 2 名角色用于切换测试。");
                view.Open(roster, roster[0].UnitId);

                // 1) 概念词条浮卡必须非拦截（即使连续多次 BindToken）
                Assert.IsTrue(view.ShowConceptKeywordTooltip("【星律】", new Vector2(180f, 180f)));
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);
                KeywordTooltipCardView conceptCard = GetPrivateField<KeywordTooltipCardView>(view, "_runtimeConceptKeywordCard");
                Assert.IsNotNull(conceptCard);
                AssertPopupIsNonBlocking(conceptCard);

                Assert.IsTrue(view.ShowConceptKeywordTooltip("【星御】", new Vector2(200f, 200f)));
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);
                AssertPopupIsNonBlocking(conceptCard);

                // 2) 通过 Relay 触发概念词条悬停，鼠标移出后 ValidateActiveTooltipsHover 当帧隐藏并静默重置 Relay
                Component starLawHost = GetPrivateField<Component>(view, "_topStarLawBadgeText");
                Assert.IsNotNull(starLawHost, "角色信息页顶部应构建 _topStarLawBadgeText。");
                MonoBehaviour relay = FindRelayByTypeName(starLawHost.gameObject, "KeywordLinkHoverRelay");
                Assert.IsNotNull(relay, "_topStarLawBadgeText 应挂载 KeywordLinkHoverRelay。");
                SetPrivateField(relay, "_currentTokenText", "【星律】");
                Action resetSilent = () => InvokePrivateMethod(relay, "ResetStateSilent");
                InvokePrivateMethod(view, "HandleConceptKeywordHovered", starLawHost, resetSilent, "【星律】", new Vector2(180f, 180f));
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);

                InvokePrivateMethod(view, "ValidateActiveTooltipsHover", (Vector2?)new Vector2(-9999f, -9999f));
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "鼠标离开关键词链接后概念词条卡应当帧立即隐藏。");
                Assert.IsNull(GetPrivateField<string>(relay, "_currentTokenText"), "隐藏时应静默重置对应 Relay 状态。");

                // 3) 技能浮窗及其嵌套二级词条卡：技能描述文本保持可悬停，二级词条卡非拦截，离开技能槽与浮窗后当帧全部隐藏
                view.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.BasicAttack, new Vector2(120f, 120f));
                Assert.IsTrue(tooltipView.IsVisible, "ShowSkillSlotTooltip 后技能浮窗应可见。");
                Assert.IsTrue(((Graphic)skillDescText).raycastTarget, "技能浮窗描述文本必须保持 raycastTarget == true 以支持嵌套词条悬停。");

                Assert.IsTrue(tooltipView.ShowHoveredKeywordToken("【护盾-100】", new Vector2(180f, 180f)));
                Assert.IsTrue(tooltipView.IsHoveredKeywordPopupVisible);
                KeywordTooltipCardView nestedCard = GetPrivateField<KeywordTooltipCardView>(tooltipView, "_runtimeHoveredKeywordCard");
                Assert.IsNotNull(nestedCard);
                AssertPopupIsNonBlocking(nestedCard);

                InvokePrivateMethod(view, "ValidateActiveTooltipsHover", (Vector2?)new Vector2(-9999f, -9999f));
                Assert.IsFalse(tooltipView.IsVisible, "鼠标既不在技能槽也不在技能浮窗矩形内时，技能浮窗应当帧立即隐藏。");
                Assert.IsFalse(tooltipView.IsHoveredKeywordPopupVisible, "技能浮窗隐藏时二级词条卡应同步隐藏。");

                // 4) 切换角色 / 切换 Tab / OnDisable 强制隐藏全部浮窗
                view.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Passive, new Vector2(120f, 120f));
                Assert.IsTrue(view.ShowConceptKeywordTooltip("【星频】", new Vector2(160f, 160f)));
                view.SelectUnit(roster[1].UnitId);
                Assert.IsFalse(tooltipView.IsVisible, "切换角色后技能浮窗应立即隐藏。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "切换角色后概念词条卡应立即隐藏。");

                view.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Ultimate, new Vector2(120f, 120f));
                Assert.IsTrue(view.ShowConceptKeywordTooltip("【共振】", new Vector2(160f, 160f)));
                view.SelectDetailTab(CharacterInfoPageView.DetailTabKind.BaseStats);
                Assert.IsFalse(tooltipView.IsVisible, "切换 Tab 后技能浮窗应立即隐藏。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "切换 Tab 后概念词条卡应立即隐藏。");

                view.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.BasicAttack, new Vector2(120f, 120f));
                Assert.IsTrue(view.ShowConceptKeywordTooltip("【星律】", new Vector2(160f, 160f)));
                InvokePrivateMethod(view, "OnDisable");
                Assert.IsFalse(tooltipView.IsVisible, "OnDisable 后技能浮窗应立即隐藏。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "OnDisable 后概念词条卡应立即隐藏。");
            }
            finally
            {
                DestroySafe(canvasGo);
            }
        }

        [Test]
        public void EnemyDetailPage_ConceptPopup_IsNonBlocking_AndHidesOnLeaveAndDisable()
        {
            GameObject canvasGo = null;
            try
            {
                canvasGo = new GameObject("T323_EnemyDetailCanvas", typeof(RectTransform), typeof(Canvas));
                Canvas canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;

                GameObject tooltipHost = new GameObject("SharedTooltip", typeof(RectTransform), typeof(Image));
                tooltipHost.transform.SetParent(canvasGo.transform, false);
                UnitHoverTooltipView tooltipView = tooltipHost.AddComponent<UnitHoverTooltipView>();
                Component titleText = CreateTmpText("Title", tooltipHost.transform);
                Component skillDescText = CreateTmpText("SkillDesc", tooltipHost.transform);
                SetPrivateField(tooltipView, "tooltipRoot", tooltipHost);
                SetPrivateField(tooltipView, "tooltipRect", tooltipHost.GetComponent<RectTransform>());
                SetPrivateField(tooltipView, "titleText", titleText);
                SetPrivateField(tooltipView, "skillDescriptionText", skillDescText);

                GameObject viewGo = new GameObject("EnemyDetailPageView", typeof(RectTransform));
                viewGo.transform.SetParent(canvasGo.transform, false);
                EnemyDetailPageView view = viewGo.AddComponent<EnemyDetailPageView>();
                view.SetHoverTooltipViewIfMissing(tooltipView);

                var placements = new[]
                {
                    new UnitPlacementInfo("S1_铁壳侦察兵", 1, RoleType.Tank, 160, 22, 12, 10),
                    new UnitPlacementInfo("S2_裂隙炮手", 5, RoleType.DPS, 120, 34, 8, 14)
                };
                view.Open("测试敌阵", placements);

                view.ShowConceptKeywordTooltip("【星律】", new Vector2(180f, 180f));
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);
                KeywordTooltipCardView conceptCard = GetPrivateField<KeywordTooltipCardView>(view, "_runtimeConceptKeywordCard");
                Assert.IsNotNull(conceptCard);
                AssertPopupIsNonBlocking(conceptCard);

                Component starLawHost = GetPrivateField<Component>(view, "_topStarLawBadgeText");
                Assert.IsNotNull(starLawHost);
                MonoBehaviour relay = FindRelayByTypeName(starLawHost.gameObject, "KeywordLinkHoverRelay");
                Assert.IsNotNull(relay);
                SetPrivateField(relay, "_currentTokenText", "【星律】");
                Action resetSilent = () => InvokePrivateMethod(relay, "ResetStateSilent");
                InvokePrivateMethod(view, "HandleConceptKeywordHovered", starLawHost, resetSilent, "【星律】", new Vector2(180f, 180f));

                InvokePrivateMethod(view, "ValidateActiveTooltipsHover", (Vector2?)new Vector2(-9999f, -9999f));
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "鼠标移出敌人详情页关键词链接后浮卡应当帧立即隐藏。");
                Assert.IsNull(GetPrivateField<string>(relay, "_currentTokenText"));

                view.ShowSkillSlotTooltip(EnemyDetailPageView.SkillSlotKind.BasicAttack, new Vector2(140f, 140f));
                Assert.IsTrue(tooltipView.IsVisible);
                InvokePrivateMethod(view, "ValidateActiveTooltipsHover", (Vector2?)new Vector2(-9999f, -9999f));
                Assert.IsFalse(tooltipView.IsVisible, "鼠标离开敌人详情页技能槽与浮窗后技能浮窗应当帧立即隐藏。");

                view.ShowConceptKeywordTooltip("【星御】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsConceptKeywordPopupVisible);
                InvokePrivateMethod(view, "OnDisable");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "EnemyDetailPageView.OnDisable 应立即隐藏词条浮卡。");
            }
            finally
            {
                DestroySafe(canvasGo);
            }
        }

        [Test]
        public void NodeMap_EventShopRestNodes_OpenIndependentPages_AndReturnToMapOnContinue()
        {
            Assert.IsTrue(
                UnityJsonRoomDatabaseProvider.TryInstallFromResources(out RoomDatabase _, out string roomDbError),
                $"EditMode 下需先显式安装房间 JSON 数据库：{roomDbError}");

            MapNodeType[] targetTypes =
            {
                MapNodeType.Event,
                MapNodeType.Shop,
                MapNodeType.Rest
            };

            for (int i = 0; i < targetTypes.Length; i++)
            {
                MapNodeType targetType = targetTypes[i];
                GameObject canvasGo = null;
                try
                {
                    canvasGo = new GameObject($"T323_NodeMapCanvas_{targetType}", typeof(RectTransform), typeof(Canvas));
                    Canvas canvas = canvasGo.GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;

                    GameObject presenterGo = new GameObject("Presenter", typeof(RectTransform));
                    presenterGo.transform.SetParent(canvasGo.transform, false);
                    GameSessionPresenter presenter = presenterGo.AddComponent<GameSessionPresenter>();

                    GameObject mapGo = new GameObject("NodeMapPage", typeof(RectTransform));
                    mapGo.transform.SetParent(canvasGo.transform, false);
                    NodeMapPageView mapView = mapGo.AddComponent<NodeMapPageView>();
                    presenter.SetNodeMapPageView(mapView);

                    MapConfig config = CreateSingleTypeLayerConfig(targetType, 3230 + i);
                    presenter.StartNodeMapRun(config);
                    Assert.IsTrue(mapView.IsVisible, "开局应显示大地图。");

                    // 先通关第 0 层战斗节点，使第 1 层目标节点进入 Available 状态
                    Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                    InvokePrivateMethod(presenter, "CompleteActiveCombatNodeAndReturnToMap");
                    Assert.IsTrue(mapView.IsVisible);

                    // 进入 Event / Shop / Rest 节点
                    Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                    Assert.IsFalse(mapView.IsPlaceholderModalVisible, $"{targetType} 不得再弹出大地图占位弹窗。");
                    Assert.IsFalse(mapView.IsVisible, $"进入 {targetType} 独立页面后应隐藏大地图。");

                    Button continueBtn;
                    switch (targetType)
                    {
                        case MapNodeType.Event:
                            Assert.AreEqual(SessionPageType.Event, presenter.ActivePage);
                            Assert.IsNotNull(presenter.EventPage);
                            Assert.IsTrue(presenter.EventPage.IsVisible, "Event 节点应显示 EventPageView。");
                            Assert.IsNotNull(presenter.ActiveEventRoomAdapter, "大地图 Event 节点应接入模块化 EventRoomUiAdapter。");
                            Assert.IsFalse(string.IsNullOrWhiteSpace(presenter.EventPage.EventTitleText));
                            Assert.IsFalse(presenter.ShopPage != null && presenter.ShopPage.IsVisible);
                            Assert.IsFalse(presenter.RestPage != null && presenter.RestPage.IsVisible);
                            continueBtn = presenter.EventPage.ContinueButton;
                            break;

                        case MapNodeType.Shop:
                            Assert.AreEqual(SessionPageType.Shop, presenter.ActivePage);
                            Assert.IsNotNull(presenter.ShopPage);
                            Assert.IsTrue(presenter.ShopPage.IsVisible, "Shop 节点应显示 ShopPageView。");
                            Assert.IsFalse(presenter.EventPage != null && presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.RestPage != null && presenter.RestPage.IsVisible);
                            continueBtn = presenter.ShopPage.ContinueButton;
                            break;

                        default:
                            Assert.AreEqual(SessionPageType.Rest, presenter.ActivePage);
                            Assert.IsNotNull(presenter.RestPage);
                            Assert.IsTrue(presenter.RestPage.IsVisible, "Rest 节点应显示 RestPageView。");
                            Assert.IsFalse(presenter.EventPage != null && presenter.EventPage.IsVisible);
                            Assert.IsFalse(presenter.ShopPage != null && presenter.ShopPage.IsVisible);
                            continueBtn = presenter.RestPage.ContinueButton;
                            break;
                    }

                    Assert.IsNotNull(continueBtn, $"{targetType} 独立页面必须存在继续/离开按钮。");
                    continueBtn.onClick.Invoke();

                    // 点击继续后：完成当前节点、隐藏全部独立页、恢复并刷新大地图
                    Assert.IsNull(presenter.ActiveMapNode, $"{targetType} 完成后 ActiveMapNode 应清空。");
                    Assert.IsFalse(presenter.RunMapController.IsCurrentNodeInProgress);
                    Assert.AreEqual(MapNodeState.Cleared, presenter.RunMapController.GetNodeState("L1_N0"));
                    Assert.AreEqual(MapNodeState.Available, presenter.RunMapController.GetNodeState("L2_BOSS"));
                    Assert.IsFalse(presenter.EventPage != null && presenter.EventPage.IsVisible);
                    Assert.IsFalse(presenter.ShopPage != null && presenter.ShopPage.IsVisible);
                    Assert.IsFalse(presenter.RestPage != null && presenter.RestPage.IsVisible);
                    Assert.IsTrue(mapView.IsVisible, $"{targetType} 完成后应重新显示大地图。");
                    Assert.IsTrue(mapView.TryGetRenderedNodeState("L1_N0", out MapNodeState clearedState));
                    Assert.AreEqual(MapNodeState.Cleared, clearedState);
                    Assert.IsTrue(mapView.TryGetRenderedNodeState("L2_BOSS", out MapNodeState bossState));
                    Assert.AreEqual(MapNodeState.Available, bossState);
                }
                finally
                {
                    DestroySafe(canvasGo);
                }
            }
        }

        private static CharacterInfoPageView CreateCharacterInfoViewHost(
            out GameObject canvasGo,
            out UnitHoverTooltipView tooltipView,
            out Component skillDescText)
        {
            canvasGo = new GameObject("T323_CharInfoCanvas", typeof(RectTransform), typeof(Canvas));
            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            GameObject tooltipHost = new GameObject("SharedTooltip", typeof(RectTransform), typeof(Image));
            tooltipHost.transform.SetParent(canvasGo.transform, false);
            RectTransform tooltipRect = tooltipHost.GetComponent<RectTransform>();
            tooltipRect.sizeDelta = new Vector2(400f, 200f);
            tooltipView = tooltipHost.AddComponent<UnitHoverTooltipView>();

            Component titleText = CreateTmpText("Title", tooltipHost.transform);
            skillDescText = CreateTmpText("SkillDesc", tooltipHost.transform);
            SetPrivateField(tooltipView, "tooltipRoot", tooltipHost);
            SetPrivateField(tooltipView, "tooltipRect", tooltipRect);
            SetPrivateField(tooltipView, "titleText", titleText);
            SetPrivateField(tooltipView, "skillDescriptionText", skillDescText);

            GameObject viewGo = new GameObject("CharacterInfoPageView", typeof(RectTransform));
            viewGo.transform.SetParent(canvasGo.transform, false);
            CharacterInfoPageView view = viewGo.AddComponent<CharacterInfoPageView>();

            GameObject infoPanel = new GameObject("InfoPanel", typeof(RectTransform));
            infoPanel.transform.SetParent(viewGo.transform, false);
            GameObject statsPanel = new GameObject("StatsPanel", typeof(RectTransform));
            statsPanel.transform.SetParent(viewGo.transform, false);

            RectTransform basicSlot = CreateSlot("BasicSlot", viewGo.transform, out Component basicLabel);
            RectTransform passiveSlot = CreateSlot("PassiveSlot", viewGo.transform, out Component passiveLabel);
            RectTransform ultimateSlot = CreateSlot("UltimateSlot", viewGo.transform, out Component ultimateLabel);

            SetPrivateField(view, "pageRoot", viewGo);
            SetPrivateField(view, "infoPanelRoot", infoPanel);
            SetPrivateField(view, "statsPanelRoot", statsPanel);
            SetPrivateField(view, "basicAttackSlot", basicSlot);
            SetPrivateField(view, "basicAttackSlotLabel", basicLabel);
            SetPrivateField(view, "passiveSlot", passiveSlot);
            SetPrivateField(view, "passiveSlotLabel", passiveLabel);
            SetPrivateField(view, "ultimateSlot", ultimateSlot);
            SetPrivateField(view, "ultimateSlotLabel", ultimateLabel);
            SetPrivateField(view, "hoverTooltipView", tooltipView);

            view.InitializeIfNeeded();
            return view;
        }

        private static RectTransform CreateSlot(string name, Transform parent, out Component label)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(120f, 60f);
            label = CreateTmpText($"{name}_Label", go.transform);
            return rect;
        }

        private static Component CreateTmpText(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI 必须在编辑器中可用。");
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent(tmpType);
        }

        private static MapConfig CreateSingleTypeLayerConfig(MapNodeType middleType, int seed)
        {
            return new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: seed,
                battleWeight: 0,
                eliteWeight: 0,
                eventWeight: middleType == MapNodeType.Event ? 100 : 0,
                restWeight: middleType == MapNodeType.Rest ? 100 : 0,
                shopWeight: middleType == MapNodeType.Shop ? 100 : 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: middleType == MapNodeType.Reward ? 100 : 0,
                guaranteeEventAndRewardOnEveryPath: false);
        }

        private static void AssertPopupIsNonBlocking(KeywordTooltipCardView popup)
        {
            CanvasGroup cg = popup.GetComponent<CanvasGroup>();
            Assert.IsNotNull(cg, "非交互词条浮窗应挂载 CanvasGroup。");
            Assert.IsFalse(cg.blocksRaycasts, "非交互词条浮窗 CanvasGroup.blocksRaycasts 必须为 false。");
            Assert.IsFalse(cg.interactable, "非交互词条浮窗 CanvasGroup.interactable 必须为 false。");

            Graphic[] graphics = popup.GetComponentsInChildren<Graphic>(true);
            Assert.Greater(graphics.Length, 0, "非交互词条浮窗应包含至少一个 Graphic。");
            for (int i = 0; i < graphics.Length; i++)
            {
                Assert.IsFalse(
                    graphics[i].raycastTarget,
                    $"非交互词条浮窗子节点 {graphics[i].name} 的 raycastTarget 必须为 false。");
            }
        }

        private static MonoBehaviour FindRelayByTypeName(GameObject target, string typeName)
        {
            MonoBehaviour[] components = target.GetComponents<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && StringComparer.Ordinal.Equals(components[i].GetType().Name, typeName))
                {
                    return components[i];
                }
            }

            return null;
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field {target.GetType().Name}.{fieldName}");
            return (T)field.GetValue(target);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field {target.GetType().Name}.{fieldName}");
            field.SetValue(target, value);
        }

        private static object InvokePrivateMethod(object target, string methodName, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"Missing private method {target.GetType().Name}.{methodName}");
            return method.Invoke(target, args);
        }

        private static void DestroySafe(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(go);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
